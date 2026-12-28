using System.Numerics;
using UtilityFinder.Util;

namespace UtilityFinder.Search;

/// <summary>
/// The full-screen crosshair CS2 shows while a grenade is held: a level and an upright line through the middle of the
/// view, with ticks 10 degrees apart (1x, 2x to the right, -1x to the left, 1y up, -1y down).
/// </summary>
public static class BigCrosshair
{
    public const float Tick = 10f;
    /// <summary>What to watch when all of the horizontal line counts, not one of its ticks.</summary>
    public const string LevelLine = "horizontal line";
    /// <summary>The ticks that are easy to watch: not at the rim of the screen, nor behind the score or the health bar.</summary>
    public static readonly (bool level, int n)[] Ticks = [(true, 1), (true, -1), (true, 2), (true, -2), (true, 3), (true, -3), (false, 1), (false, 2), (false, 3), (false, -1), (false, -2), (false, -3)];
    /// <summary>As the game writes it next to the tick; a tip of it by its side.</summary>
    public static string Name(bool level, int n, int tip = 0) => $"{n}{(level ? "x" : "y")}" + (tip == 0 ? "" : level ? tip > 0 ? " top tip" : " bottom tip" : tip > 0 ? " right tip" : " left tip");
    /// <summary>How far a tick reaches to each side of its line, as a share of the distance to the screen (11 px of 1080; the middle of the view is 720 px away).</summary>
    public const float TickReach = 11f / 720f;

    /// <summary>The view for one aim.</summary>
    public readonly struct View
    {
        public readonly Vector3 F, Right, Up;
        public View(float pitch, float yaw)
        {
            F = MathUtil.Forward(pitch, yaw);
            Right = new Vector3(MathF.Sin(yaw * MathUtil.Deg), -MathF.Cos(yaw * MathUtil.Deg), 0);
            Up = Vector3.Cross(Right, F);
        }
        /// <summary>The direction so many degrees along the level line (right) or the upright line (up).</summary>
        public Vector3 Along(bool level, float degrees)
        {
            var (sin, cos) = MathF.SinCos(degrees * MathUtil.Deg);
            return F * cos + (level ? Right : Up) * sin;
        }
        /// <summary>A tick (tip 0: where it crosses the line; 1: its right or upper end, -1: the other one). Sizes are as drawn on the flat screen.</summary>
        public Vector3 At(bool level, int n, int tip)
        {
            var on = Along(level, n * Tick);
            return tip == 0 ? on : Vector3.Normalize(on + (level ? Up : Right) * (tip * TickReach * MathF.Cos(n * Tick * MathUtil.Deg)));
        }
        /// <summary>Which way that point of the line runs along it.</summary>
        public Vector3 Course(bool level, float degrees)
        {
            var (sin, cos) = MathF.SinCos(degrees * MathUtil.Deg);
            return (level ? Right : Up) * cos - F * sin;
        }
    }

    /// <summary>
    /// Something to line up: conditions that are zero when the aim is right. One condition fixes one direction of the
    /// aim, two fix it fully.
    /// </summary>
    public sealed record Mark(Func<View, float> On, Func<View, float>? Also, bool Level, int? AtTick, Vector3 Point, float Quality, string Note)
    {
        /// <summary>Which end of the tick (0: its middle).</summary>
        public int Tip { get; init; }
    }

    public static Func<View, float> LevelThrough(Vector3 dir) => v => Vector3.Dot(dir, v.Up);
    public static Func<View, float> UprightThrough(Vector3 dir) => v => Vector3.Dot(dir, v.Right);
    /// <summary>A point of a line lies on an edge; <paramref name="plane"/> is the normal of the plane through the eye and the edge.</summary>
    public static Func<View, float> TickOn(bool level, int n, Vector3 plane, int tip = 0) => v => Vector3.Dot(v.At(level, n, tip), plane);

    /// <summary>The aim that meets two conditions, near a first guess; null when they say (nearly) the same or it lies elsewhere.</summary>
    public static (float pitch, float yaw)? Solve(float pitch, float yaw, Func<View, float> a, Func<View, float> b, float within = 0.8f)
    {
        const float h = 0.05f;
        var (p, y) = (pitch, yaw);
        for (int k = 0; k < 6; k++)
        {
            float Slope(Func<View, float> f, float dp, float dy) => (f(new View(p + dp, y + dy)) - f(new View(p - dp, y - dy))) / (2 * h);
            var now = new View(p, y);
            float ra = a(now), rb = b(now);
            float ap = Slope(a, h, 0), ay = Slope(a, 0, h), bp = Slope(b, h, 0), by = Slope(b, 0, h);
            float det = ap * by - ay * bp, size = MathF.Sqrt((ap * ap + ay * ay) * (bp * bp + by * by));
            if (size == 0 || MathF.Abs(det) < 0.5f * size) return null; // less than 30 degrees between them
            p -= (ra * by - rb * ay) / det;
            y -= (rb * ap - ra * bp) / det;
            if (MathUtil.AngleBetween(MathUtil.Forward(p, y), MathUtil.Forward(pitch, yaw)) > within) return null;
        }
        return (p, y);
    }
}
