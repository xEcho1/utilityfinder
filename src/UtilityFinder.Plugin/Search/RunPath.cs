using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Sim;
using UtilityFinder.Util;

namespace UtilityFinder.Search;

/// <summary>
/// The shortest way a player runs from one place to another, and how long that takes with the knife out. The walkable
/// areas give the route; going from the middle of one to the middle of the next it zigzags, so it is pulled tight like a
/// string, as far as the player's box gets around the corners (clips included).
/// </summary>
public sealed class RunPath
{
    /// <summary>Highest step that is walked up without a jump.</summary>
    private const float Step = 18f;
    private const float Half = 15.5f, Pace = 12f;

    public IReadOnlyList<Vector3> Points { get; }
    /// <summary>Seen from above: going up or down a ramp doesn't change how fast a player gets on.</summary>
    public float Length { get; }

    public RunPath(IReadOnlyList<Vector3> points)
    {
        Points = points;
        for (int i = 1; i < points.Count; i++) Length += MathUtil.Horizontal(points[i] - points[i - 1]);
    }

    /// <summary>Null: no way there.</summary>
    public static RunPath? Find(NavGraph nav, Bvh player, Vector3 from, Vector3 to)
    {
        if (Walk(player, from, to)) return new([from, to]);
        // an area right beside the place may be behind a wall: one of the nearest that can be walked to
        int Entry(Vector3 p, bool outward)
        {
            var near = nav.NearestFew(p, 8);
            foreach (int i in near)
                if (outward ? Walk(player, p, nav.Centers[i]) : Walk(player, nav.Centers[i], p)) return i;
            return near.Count > 0 ? near[0] : -1;
        }
        if (nav.Way(Entry(from, true), Entry(to, false)) is not { } way) return null;
        var pts = way.Select(i => nav.Centers[i]).Prepend(from).Append(to).ToList();
        Shortcut(player, pts);
        foreach (float piece in (ReadOnlySpan<float>)[float.MaxValue, 160f, 64f])
        {
            Split(player, pts, piece);
            Tighten(player, pts);
            Shortcut(player, pts);
        }
        return new(pts);
    }

    /// <summary>From each point straight on to the farthest one that can be walked to.</summary>
    private static void Shortcut(Bvh b, List<Vector3> pts)
    {
        for (int i = 0; i + 2 < pts.Count; i++)
            for (int j = pts.Count - 1; j > i + 1; j--)
                if (Walk(b, pts[i], pts[j])) { pts.RemoveRange(i + 1, j - i - 1); break; }
    }

    private static void Split(Bvh b, List<Vector3> pts, float piece)
    {
        for (int i = pts.Count - 2; i >= 0; i--)
        {
            int n = (int)(MathUtil.Horizontal(pts[i + 1] - pts[i]) / piece);
            var (a, z) = (pts[i], pts[i + 1]);
            for (int k = n; k >= 1; k--)
            {
                var p = Vector3.Lerp(a, z, k / (n + 1f)) with { Z = MathF.Max(a.Z, z.Z) };
                pts.Insert(i + 1, p with { Z = Floor(b, p, 220f) ?? p.Z }); // on the ground, not half-way down a drop
            }
        }
    }

    /// <summary>Moves each point towards the line between its neighbours while both pieces stay walkable.</summary>
    private static void Tighten(Bvh b, List<Vector3> pts)
    {
        for (int pass = 0; pass < 24; pass++)
        {
            float won = 0;
            for (int i = 1; i + 1 < pts.Count; i++)
            {
                var (p, q, r) = (pts[i - 1], pts[i], pts[i + 1]);
                var pr = new Vector2(r.X - p.X, r.Y - p.Y);
                float l2 = pr.LengthSquared();
                if (l2 < 1f) continue;
                float t = Math.Clamp(Vector2.Dot(new Vector2(q.X - p.X, q.Y - p.Y), pr) / l2, 0.02f, 0.98f);
                var goal = new Vector3(p.X + pr.X * t, p.Y + pr.Y * t, q.Z);
                float was = MathUtil.Horizontal(q - p) + MathUtil.Horizontal(r - q);
                if (MathUtil.Horizontal(goal - q) < 0.5f) continue;
                foreach (float part in (ReadOnlySpan<float>)[1f, 0.5f, 0.2f, 0.05f])
                {
                    var m = Vector3.Lerp(q, goal, part);
                    if (Floor(b, m with { Z = q.Z }, 200f) is not { } z) continue;
                    m.Z = z;
                    if (!Walk(b, p, m) || !Walk(b, m, r)) continue;
                    pts[i] = m;
                    won += was - MathUtil.Horizontal(m - p) - MathUtil.Horizontal(r - m);
                    break;
                }
            }
            if (won < 1f) return;
        }
    }

    /// <summary>The floor a player's box rests on here, or null over a pit.</summary>
    private static float? Floor(Bvh b, Vector3 at, float drop)
    {
        float? best = null;
        foreach (var (x, y) in (ReadOnlySpan<(float, float)>)[(0, 0), (-Half, -Half), (-Half, Half), (Half, -Half), (Half, Half)])
            if (b.Raycast(at + new Vector3(x, y, Step + 0.5f), -Vector3.UnitZ, Step + drop) is { } d && at.Z + Step + 0.5f - d is var z && (best is null || z > best)) best = z;
        return best;
    }

    /// <summary>Can a player run straight from one to the other: stepping up what is low enough, dropping off ledges, no jumps.</summary>
    public static bool Walk(Bvh b, Vector3 from, Vector3 to)
    {
        var d = new Vector3(to.X - from.X, to.Y - from.Y, 0);
        float len = d.Length();
        if (len < 0.5f) return MathF.Abs(to.Z - from.Z) < Step + 6f;
        d /= len;
        var half = new Vector3(Half, Half, (72f - Step) / 2 - 0.5f);
        float z = from.Z;
        for (float s = 0; s < len; s += Pace)
        {
            float go = MathF.Min(Pace, len - s);
            var at = new Vector3(from.X, from.Y, z) + d * s;
            if (b.SweepBox(at + new Vector3(0, 0, Step + 0.5f + half.Z), half, d, go, out _, out _)) return false;
            if (Floor(b, at + d * go, 220f) is not { } floor) return false;
            z = floor;
        }
        return MathF.Abs(z - to.Z) < Step + 6f;
    }

    /// <summary>Seconds to run this far from standing still.</summary>
    public static float Seconds(float dist, float speed)
    {
        const float dt = 1f / ThrowModel.TickRate;
        float v = 0, x = 0, t = 0;
        while (x < dist && v < speed - 0.01f)
        {
            v = MathF.Max(0, v - MathF.Max(v, ThrowModel.SvStopSpeed) * ThrowModel.SvFriction * dt);
            v += MathF.Min(ThrowModel.SvAccelerate * dt * speed, speed - v);
            if (x + v * dt >= dist) return t + (dist - x) / v;
            x += v * dt;
            t += dt;
        }
        return t + MathF.Max(0, dist - x) / speed;
    }

    /// <summary>How far until a place on the way is like this (its feet are asked for, every 12 u); the whole way if none is.</summary>
    public float Until(Bvh player, Func<Vector3, bool> there)
    {
        for (float d = 0; d < Length; d += Pace) if (there(At(d, player))) return d;
        return Length;
    }

    /// <summary>Where the runner is after this distance, on the ground.</summary>
    public Vector3 At(float dist, Bvh player)
    {
        var p = Between(dist);
        return p with { Z = Floor(player, p, 300f) ?? p.Z };
    }

    private Vector3 Between(float dist)
    {
        for (int i = 1; i < Points.Count; i++)
        {
            float l = MathUtil.Horizontal(Points[i] - Points[i - 1]);
            if (dist <= l && l > 0) return Vector3.Lerp(Points[i - 1], Points[i], MathF.Max(0, dist) / l) with { Z = dist < 1f ? Points[i - 1].Z : MathF.Max(Points[i - 1].Z, Points[i].Z) };
            dist -= l;
        }
        return Points[^1];
    }
}
