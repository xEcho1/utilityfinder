using System.Numerics;
using UtilityFinder.Util;

namespace UtilityFinder.Render;

/// <summary>First surface from a point along a direction (units), or null.</summary>
public delegate float? Ray(Vector3 from, Vector3 dir, float max);

/// <summary>Where lines and signs go so that they don't disappear in floors and walls.</summary>
public static class Ground
{
    private const float Lift = 1.5f;

    /// <summary>
    /// A line from a to b laid over the ground: up and down steps, boxes and slopes, just above the surface.
    /// </summary>
    /// <param name="maxDrop">Where the ground is farther below the straight line than this, the line stays straight
    /// (outlines on a narrow ledge must not hang down its sides).</param>
    public static List<Vector3> Follow(Ray ray, Vector3 a, Vector3 b, float maxDrop = 400f)
    {
        float len = new Vector2(b.X - a.X, b.Y - a.Y).Length();
        int n = Math.Clamp((int)MathF.Ceiling(len / 3f), 1, 800);
        var pts = new List<Vector3>(n + 8);
        float prev = a.Z;
        for (int i = 0; i <= n; i++)
        {
            var p = Vector3.Lerp(a, b, i / (float)n);
            float from = MathF.Max(prev, p.Z) + 2f;
            // from above, to get onto boxes, but not through a ceiling
            float up = ray(p with { Z = from }, Vector3.UnitZ, 64f) is { } c ? MathF.Max(0, c - 1f) : 64f;
            float z = ray(p with { Z = from + up }, -Vector3.UnitZ, up + 2f + maxDrop + MathF.Max(0, prev - p.Z)) is { } d ? from + up - d : p.Z;
            if (p.Z - z > maxDrop) z = p.Z;
            z += Lift;
            if (pts.Count > 0 && MathF.Abs(z - pts[^1].Z) > 3.5f)
                // over the edge of a box or a step, not through it
                pts.Add(z < pts[^1].Z ? p with { Z = pts[^1].Z } : pts[^1] with { Z = z });
            pts.Add(p with { Z = z });
            prev = z - Lift;
        }
        return Simplify(pts);
    }

    /// <summary>Leaves out points the straight line passes closely (never below them by more than a hair).</summary>
    private static List<Vector3> Simplify(List<Vector3> pts)
    {
        var kept = new List<Vector3> { pts[0] };
        int from = 0;
        while (from < pts.Count - 1)
        {
            int to = from + 1;
            while (to + 1 < pts.Count && Passes(from, to + 1)) to++;
            kept.Add(pts[to]);
            from = to;
        }
        return kept;

        bool Passes(int i, int j)
        {
            var (a, b) = (pts[i], pts[j]);
            float len = new Vector2(b.X - a.X, b.Y - a.Y).Length();
            for (int k = i + 1; k < j; k++)
            {
                float t = len < 1e-3f ? 0 : new Vector2(pts[k].X - a.X, pts[k].Y - a.Y).Length() / len;
                float over = a.Z + (b.Z - a.Z) * t - pts[k].Z;
                if (over < -0.75f || over > 2.5f) return false;
            }
            return true;
        }
    }

    /// <summary>
    /// Numbers for spots on the ground: each stands on a short pole in its own circle, so it is clear which one it means from
    /// any side. Where circles are close together the poles get taller one after the other; the same spot gets one pole
    /// with all its numbers. Being over a place where a player can stand, they have 16 u of room to any wall.
    /// </summary>
    /// <returns>For each pole: the spots it is for (indices), and how high above the ground the middle of its number is.</returns>
    public static List<(List<int> spots, float height)> Pins(IReadOnlyList<Vector3> spots, float letter = PinLetter)
    {
        const float low = 10f, same = 5f, close = 40f;
        var pins = new List<(List<int> spots, float height)>();
        for (int i = 0; i < spots.Count; i++)
        {
            if (pins.FirstOrDefault(p => Vector3.Distance(spots[p.spots[0]], spots[i]) < same) is { spots: { } there }) there.Add(i);
            else pins.Add(([i], 0));
        }
        for (int k = 0; k < pins.Count; k++)
        {
            float z = spots[pins[k].spots[0]].Z;
            // above the numbers of the neighbours, measured from this spot's own ground
            float floor = low;
            for (int j = 0; j < k; j++)
                if (Vector3.Distance(spots[pins[j].spots[0]], spots[pins[k].spots[0]]) < close)
                    floor = MathF.Max(floor, spots[pins[j].spots[0]].Z + pins[j].height + letter * 1.25f - z);
            pins[k] = (pins[k].spots, floor);
        }
        return pins;
    }

    /// <summary>
    /// Where players find a point of an outline: the point itself, or, when it is inside a wall, a building or under the
    /// floor, the floor in front of the wall on the side where players walk. Judged from the nearest of the
    /// <paramref name="walked"/> places, not from a player: one who flies through the wall would see it in there.
    /// </summary>
    public static Vector3 Open(Ray ray, Vector3 at, IEnumerable<Vector3> walked)
    {
        var near = walked.Where(w => MathF.Abs(w.Z - at.Z) < 160f && MathUtil.Horizontal(w - at) < 600f)
            .OrderBy(w => MathUtil.Horizontal(w - at) + 2f * MathF.Abs(w.Z - at.Z)).Take(40).ToList();
        if (near.Any(w => Clear(w + new Vector3(0, 0, 48f), at + new Vector3(0, 0, 12f)))) return at;
        (Vector3 at, float cost) best = (at, 160f);
        foreach (var w in near)
        {
            // level with the place: the point may be far below the floor
            var eye = w + new Vector3(0, 0, 30f);
            var to = new Vector3(at.X - eye.X, at.Y - eye.Y, 0);
            float len = to.Length();
            if (len < 1f) continue;
            float free = ray(eye, to / len, len) is { } d ? MathF.Max(0, d - 8f) : len;
            var p = eye + to / len * free;
            float cost = MathUtil.Horizontal(p - at) + 0.25f * MathF.Abs(w.Z - at.Z);
            if (cost >= best.cost || ray(p, -Vector3.UnitZ, 120f) is not { } down) continue;
            cost += MathF.Abs(30f - down); // on the floor of that place, not on a box or down a hole
            if (cost < best.cost) best = (p with { Z = p.Z - down }, cost);
        }
        return best.at;

        bool Clear(Vector3 a, Vector3 b) => Vector3.Distance(a, b) is var l && (l < 1f || ray(a, (b - a) / l, l) is null);
    }

    /// <summary>
    /// A ping on a wall is a hair inside of it: the same place, but a few units back on the side it was pinged from.
    /// </summary>
    public static Vector3 Before(Ray ray, Vector3 ping, Vector3 eye)
    {
        var back = eye - ping;
        float len = back.Length();
        if (len < 8f) return ping;
        back /= len;
        for (float off = 2f; off < MathF.Min(len, 48f); off += 2f)
            if (ray(eye, -back, len - off) is null) return ping + back * (off + 1f);
        return ping;
    }

    /// <summary>
    /// Where the number of a point can be seen from an eye: the nearest place that eye sees, first straight above the point
    /// (over a box in between, out of a crate or wall the point is in), then around it, toward the eye first. Corners end
    /// up inside crates and walls (pinged on them), so being seen is what counts, not the room at the point.
    /// Null: nothing within 96 u of it can be seen.
    /// </summary>
    public static Vector3? Seen(Ray ray, Vector3 at, Vector3 eye)
    {
        var to = new Vector3(eye.X - at.X, eye.Y - at.Y, 0);
        to = to.LengthSquared() > 1f ? Vector3.Normalize(to) : Vector3.UnitX;
        var side = new Vector3(-to.Y, to.X, 0);
        var dirs = new[] { to, Vector3.Normalize(to + side), Vector3.Normalize(to - side), side, -side };
        var tries = new List<(Vector3 p, float cost)>();
        foreach (float h in (ReadOnlySpan<float>)[18f, 28f, 40f, 56f, 72f, 96f, 128f, 160f, 200f])
        {
            tries.Add((at + new Vector3(0, 0, h), (h - 18f) * 0.6f));
            foreach (float r in (ReadOnlySpan<float>)[16f, 32f, 48f, 64f, 96f])
                for (int k = 0; k < dirs.Length; k++)
                    tries.Add((at + dirs[k] * r + new Vector3(0, 0, h), r + (h - 18f) * 0.6f + k * 2f));
        }
        Vector3? tight = null;
        int looked = 0;
        foreach (var (p, _) in tries.OrderBy(x => x.cost))
        {
            if (!Visible(ray, p, eye)) continue;
            if (Room(ray, p, 5f, 8f) >= 5f) return p;
            tight ??= p; // half in a wall: only if there is nothing better close to it
            if (++looked >= 12) break;
        }
        return tight;
    }

    /// <summary>The nearer of the two: what stops either.</summary>
    public static Ray Both(Ray a, Ray b) => (from, dir, max) => a(from, dir, max) is { } d ? b(from, dir, d) ?? d : b(from, dir, max);

    public static bool Visible(Ray ray, Vector3 p, Vector3 eye)
    {
        var d = p - eye;
        float len = d.Length();
        return len < 4f || ray(eye, d / len, len - 1f) is null;
    }

    /// <summary>Height of the numbers on the poles.</summary>
    public const float PinLetter = 8f;

    /// <summary>Letters of the tags at the lines to stop and throw at, in degrees: about 24 px high at 1080p.</summary>
    public const float TagDeg = 1.6f;

    /// <summary>
    /// A place for the tag of a line the crosshair is on at that moment: beside it, never over the crosshair, in front of whatever is
    /// there, and as far away as the line where there is room (nearer it drifts off the line when the player moves).
    /// </summary>
    /// <param name="side">1: to the left, -1: to the right.</param>
    /// <returns>The middle of its lower edge, and the size of its letters there.</returns>
    public static (Vector3 at, float letter) Beside(Ray ray, Vector3 eye, Vector3 line, float side, int letters)
    {
        var (pitch, yaw) = MathUtil.Angles(line - eye);
        float far = Vector3.Distance(line, eye), half = letters * 0.6f * TagDeg / 2 + 0.6f;
        (float d, Vector3 v) best = (0, default);
        foreach (float gap in (ReadOnlySpan<float>)[2f, 4f])
            foreach (float down in (ReadOnlySpan<float>)[0.8f, 2.5f, -1.5f, 4f])
            {
                float y = yaw + side * (gap + half), p = pitch + down, d = far;
                for (int i = -1; i <= 1; i++)
                    for (int k = 0; k <= 2; k++)
                        if (ray(eye, MathUtil.Forward(p - k * TagDeg * 0.8f, y + i * half), far) is { } hit) d = MathF.Min(d, hit);
                if (d > best.d + 0.1f * far) best = (d, MathUtil.Forward(p, y));
            }
        float at = MathF.Max(20f, best.d * 0.96f - 2f);
        return (eye + best.v * at, at * MathF.Tan(TagDeg * MathUtil.Deg));
    }

    /// <summary>Half the width a sign can have here: it turns to the viewer, so it needs the room all around.</summary>
    public static float Room(Ray ray, Vector3 at, float want, float height)
    {
        float room = want;
        for (int l = -1; l <= 1; l++)
            for (int i = 0; i < 16; i++)
            {
                float a = i * MathF.PI / 8;
                if (ray(at + new Vector3(0, 0, l * height / 2), new Vector3(MathF.Cos(a), MathF.Sin(a), 0), room + 1f) is { } d)
                    room = MathF.Max(0, MathF.Min(room, d - 1f));
            }
        return room;
    }

    /// <summary>A place for a sign at or near a point, with as much room as it wants, or the most there is.</summary>
    public static (Vector3 at, float room) Place(Ray ray, Vector3 want, float half, float height)
    {
        var best = (at: want, room: Room(ray, want, half, height));
        if (best.room >= half) return best;
        float bestScore = best.room;
        foreach (float up in (ReadOnlySpan<float>)[0f, 14f, 28f, -14f])
            foreach (float r in (ReadOnlySpan<float>)[0f, 10f, 20f, 32f])
                for (int i = 0; i < (r == 0 ? 1 : 8); i++)
                {
                    var off = new Vector3(MathF.Cos(i * MathF.PI / 4) * r, MathF.Sin(i * MathF.PI / 4) * r, up);
                    float len = off.Length();
                    if (len < 1f) continue;
                    float score = half - 0.2f * len;
                    if (score <= bestScore || ray(want, off / len, len + height / 2) is not null) continue;
                    var p = want + off;
                    if (ray(p, Vector3.UnitZ, height / 2 + 1f) is not null || ray(p, -Vector3.UnitZ, height / 2 + 1f) is not null) continue;
                    float room = Room(ray, p, half, height);
                    score = room - 0.2f * len;
                    if (score > bestScore) (best, bestScore) = ((p, room), score);
                }
        return best;
    }

    /// <summary>
    /// A place for the explanation: seen from the spot, beside the direction of the throw so it never covers the aim, with
    /// free sight to it and room to turn.
    /// </summary>
    public static (Vector3 at, float room) Beside(Ray ray, Vector3 eye, float yaw, float half, float height)
    {
        (Vector3 at, float room) best = default;
        float bestScore = float.MinValue;
        foreach (float turn in (ReadOnlySpan<float>)[45f, -45f, 65f, -65f, 90f, -90f, 120f, -120f, 150f, -150f, 180f])
            foreach (float dist in (ReadOnlySpan<float>)[80f, 64f, 48f, 100f])
                foreach (float up in (ReadOnlySpan<float>)[4f, 24f, -8f])
                {
                    float a = (yaw + turn) * MathF.PI / 180f;
                    var off = new Vector3(MathF.Cos(a) * dist, MathF.Sin(a) * dist, up);
                    float len = off.Length();
                    if (ray(eye, off / len, len) is not null) continue;
                    var p = eye + off;
                    if (ray(p, Vector3.UnitZ, height / 2) is not null || ray(p, -Vector3.UnitZ, height / 2) is not null) continue;
                    float room = Room(ray, p, half, height);
                    // how large it looks from the spot counts, then how little the head has to turn
                    float score = room / dist * 100f - MathF.Abs(turn) * 0.1f;
                    if (score > bestScore) (best, bestScore) = ((p, room), score);
                }
        return bestScore > float.MinValue ? best : Place(ray, eye + new Vector3(0, 0, 24f), half, height);
    }
}
