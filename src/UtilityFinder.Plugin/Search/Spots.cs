using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Util;

namespace UtilityFinder.Search;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum SpotKind { Corner, WallEnd, Wall, Free, Spawn }

/// <summary>
/// A place to stand. Anchored spots can be found again by walking into geometry. WallA is the direction of the wall
/// the player touches; WallB the second wall of a corner, or for a wall end the direction in which the wall ends.
/// </summary>
public readonly record struct Spot(Vector3 Feet, SpotKind Kind, Vector3 WallA = default, Vector3 WallB = default)
{
    public float Score => Findable(Kind, Mark is not null, MarkQuality);

    /// <summary>
    /// How surely the player finds the spot, 0..100. It must be fixed both ways: a corner does that, and so does a wall
    /// (one way) with an edge underfoot (the other way). A wall alone leaves the place along it open, and a few units
    /// there decide whether a throw at a narrow target lands.
    /// </summary>
    public static float Findable(SpotKind kind, bool marked, float quality) => kind switch
    {
        SpotKind.Corner => 100f,
        SpotKind.Spawn => 100f, // the round starts there: nothing to line up but the crosshair
        SpotKind.WallEnd => 80f,
        SpotKind.Wall => marked ? 65f + 35f * quality : 25f,
        _ => marked ? MarkScore(quality) : 0f,
    };

    /// <summary>
    /// What the crosshair rests on when the player stands right and looks straight down. Open spots: a floor detail.
    /// Wall spots: an edge that crosses the wall's direction (MarkA to MarkB), so it fixes the place along the wall.
    /// </summary>
    public Vector3? Mark { get; init; }
    public string MarkNote { get; init; } = "";
    public float MarkQuality { get; init; }
    public Vector3? MarkA { get; init; }
    public Vector3? MarkB { get; init; }

    /// <summary>How easy an open spot is to find by its floor detail, next to the 25 of a wall and 80 of a wall's end.</summary>
    public static float MarkScore(float quality) => 60f * quality;

    /// <summary>Looking straight down stops at 89°: the crosshair rests this far in front of the player's middle.</summary>
    public const float LookDownAhead = 1.12f;

    /// <summary>How to find the spot, relative to the way the player faces for the throw.</summary>
    public string Describe(float yaw) => Kind switch
    {
        SpotKind.Spawn => $"your spawn {MarkNote}, line up in freeze time",
        SpotKind.Corner => $"walk into the corner: wall {Rel(WallA, yaw)} and {Rel(WallB, yaw)}",
        SpotKind.WallEnd => $"touch the wall {Rel(WallA, yaw)}, at the end of it {Rel(WallB, yaw)}",
        SpotKind.Wall when Mark is not null => $"touch the wall {Rel(WallA, yaw)} and slide along it until the crosshair, looking straight down, is {MarkNote}",
        SpotKind.Wall => $"touch the wall {Rel(WallA, yaw)}",
        _ => Mark is null ? "free spot (use the position marker)" : $"open spot: look straight down, crosshair on the {MarkNote} on the floor",
    };

    public static string Rel(Vector3 axis, float yaw)
    {
        float a = Util.MathUtil.NormalizeYaw(MathF.Atan2(axis.Y, axis.X) / Util.MathUtil.Deg - yaw);
        return MathF.Abs(a) <= 45f ? "in front of you" : MathF.Abs(a) >= 135f ? "behind you" : a > 0 ? "on your left" : "on your right";
    }
}

/// <summary>
/// Spots inside the throw areas. The player is an axis-aligned box of ±16 u, so walking into a corner puts the
/// player at one exact spot; against a wall the player is pinned on one axis.
/// </summary>
public static class SpotFinder
{
    public const float HalfWidth = 16f;
    /// <summary>Cosine of the most a wall may be turned from the side of the box (50°; at 45° it counts for both sides).</summary>
    private const float MaxSlant = 0.64f;
    /// <summary>The game's sv_stepsize: a player walks over anything up to this high, anything higher stops them.</summary>
    public const float StepHeight = 18f;
    /// <summary>Where the side of the box is tested: from just above a step up to the head (72 u).</summary>
    private static readonly float[] Heights = [StepHeight + 0.25f, 28f, 40f, 53f, 62f, 71.5f];
    /// <summary>The first this many of them are below the head of a crouching player (54 u) too.</summary>
    private const int CrouchedHeights = 4;
    private static readonly Vector3[] Axes = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY];

    /// <summary>
    /// Free distance the box can move along an axis before a wall stops it (null if more than max, or if the box
    /// already overlaps something). A wall is anything vertical that is higher than a step, so the player can't walk over
    /// it, and that stops them crouching too: walls, but also crates, cars and ledges. Any direction counts: the box never
    /// turns, a wall is at most 45° off one of its sides, touches it with one edge, and the rest of the side stands off by
    /// the slope. Stairs do count here when measured from below them; from the height the player really stands at
    /// (<see cref="StandZ"/>) the next step is always low enough.
    /// </summary>
    public static float? Gap(Bvh bvh, Vector3 feet, Vector3 axis, float max, out int contacts)
    {
        var side = new Vector3(axis.Y, axis.X, 0); // the other horizontal axis
        const float slant = 37f; // how far the other edge of the box stands off a wall 50° off
        Span<float> gaps = stackalloc float[18];
        Span<float> slopes = stackalloc float[18];
        Span<int> level = stackalloc int[18];
        Span<int> lateral = stackalloc int[18];
        int n = 0;
        contacts = 0;
        for (int hi = 0; hi < Heights.Length; hi++)
            for (int li = 0; li < 3; li++)
            {
                float o = (li - 1) * (HalfWidth - 0.5f);
                if (bvh.Raycast(feet + new Vector3(0, 0, Heights[hi]) + side * o, axis, HalfWidth + max + slant, out float d, out var nrm)
                    && MathF.Abs(nrm.Z) < 0.2f && -Vector3.Dot(nrm, axis) > MaxSlant)
                {
                    gaps[n] = d - HalfWidth;
                    float cos = MathF.Min(1f, -Vector3.Dot(nrm, axis));
                    slopes[n] = MathF.Sqrt(1f - cos * cos) / cos;
                    lateral[n] = li;
                    level[n++] = hi;
                }
            }
        if (n == 0) return null;
        float best = float.MaxValue;
        for (int i = 0; i < n; i++) best = MathF.Min(best, gaps[i]);
        if (best < -0.5f || best > max) return null;
        bool stops = false;
        int lat = 0;
        for (int i = 0; i < n; i++)
            if (gaps[i] <= best + 1f + slopes[i] * 2f * (HalfWidth - 0.5f))
            {
                contacts++;
                stops |= level[i] < CrouchedHeights;
                lat |= 1 << lateral[i];
            }
        // The wall must cover the middle of the box side and one edge: a wall the box only grazes with a corner
        // can't be felt when walking in.
        bool covered = (lat & 2) != 0 && (lat & 5) != 0;
        if (!stops || !covered) { contacts = 0; return null; }
        return MathF.Max(0, best);
    }

    /// <param name="wallStep">Distance between spots along a wall (small throw areas can afford close ones).</param>
    /// <param name="reach">Where players get to: spots outside of it (roofs, wall tops) are left out, and floors under a roof are found.</param>
    /// <param name="margin">More than 0: the corner and wall spots up to this far outside the outline instead, in plain view of it.</param>
    public static List<Spot> Find(Bvh bvh, IReadOnlyList<Vector3> corners, float gridStep, int maxSpots, float wallStep = 24f, Reach? reach = null, float margin = 0)
    {
        var poly = corners.Select(c => new Vector2(c.X, c.Y)).ToList();
        float minX = poly.Min(p => p.X) - margin, maxX = poly.Max(p => p.X) + margin;
        float minY = poly.Min(p => p.Y) - margin, maxY = poly.Max(p => p.Y) + margin;
        float topZ = corners.Max(c => c.Z);
        bool In(float x, float y, float more = 0) => margin > 0 ? Outside(new Vector2(x, y), poly, margin + more) is not null : MathUtil.PointInPolygon(new Vector2(x, y), poly);
        bool Inside(Vector3 p) => margin <= 0 ? MathUtil.PointInPolygon(new Vector2(p.X, p.Y), poly)
            : Outside(new Vector2(p.X, p.Y), poly, margin) is { } edge
              && new Vector3(edge.X - p.X, edge.Y - p.Y, 0) is var to && (to.Length() < 1f || bvh.Raycast(p + new Vector3(0, 0, 40), Vector3.Normalize(to), to.Length()) is null);
        Vector3? Floor(float x, float y, float fromZ)
        {
            var z = bvh.FloorBelow(new Vector3(x, y, fromZ), 400f);
            return z is null ? null : new Vector3(x, y, z.Value);
        }

        // the floors at a place: those players get to, or the first one down from above the area
        IEnumerable<Vector3> Floors(float x, float y)
            => reach is null ? Floor(x, y, topZ + 72f) is { } f ? [f] : []
             : reach.Levels(x, y, topZ + 72f).Select(z => Floor(x, y, z + 20f)).OfType<Vector3>();

        var anchored = new List<Spot>();
        var free = new List<Spot>();
        void Add(List<Spot> list, Spot s, float minDist)
        {
            s = s with { Feet = s.Feet with { Z = StandZ(bvh, s.Feet) ?? s.Feet.Z } };
            // what stops the box depends on how high it stands
            if (s.Kind == SpotKind.Corner && Axes.Contains(s.WallB)) s = s with { Feet = TouchBoth(bvh, s.Feet, s.WallA, s.WallB) };
            else if (s.Kind != SpotKind.Free) s = s with { Feet = Touch(bvh, s.Feet, s.WallA) };
            foreach (var o in anchored.Concat(list))
                if (Vector3.DistanceSquared(o.Feet, s.Feet) < minDist * minDist) return;
            if (reach?.CanStand(s.Feet) == false) return;
            // stairs: from where the box really stands they go on, nothing stops it
            if (s.Kind != SpotKind.Free && !Holds(bvh, s.Feet, s.WallA)) return;
            if (s.Kind == SpotKind.Corner && Axes.Contains(s.WallB) && Gap(bvh, s.Feet, s.WallB, 1f, out _) is null && Fits(bvh, s.Feet + s.WallB * 3f + s.WallA * -0.25f)) return;
            list.Add(s);
        }

        // Sample at 8 u (closer when the wall spots are closer); snap every sample into walls along both axes.
        float sample = Math.Clamp(wallStep, 2f, 8f);
        for (float x = minX + sample / 2; x < maxX; x += sample)
        for (float y = minY + sample / 2; y < maxY; y += sample)
        {
            if (!In(x, y, 48f)) continue;
            foreach (var p in Floors(x, y))
            foreach (var ax in Axes)
            {
                if (Gap(bvh, p, ax, 48f, out int c1) is not { } g1 || c1 < 2) continue;
                var q = p + ax * g1;
                if (Floor(q.X, q.Y, q.Z + 40f) is not { } qf || MathF.Abs(qf.Z - p.Z) > 18f) continue;
                bool corner = false;
                foreach (var ay in Axes)
                {
                    if (MathF.Abs(Vector3.Dot(ay, ax)) > 0.5f) continue;
                    if (Gap(bvh, qf, ay, 48f, out int c2) is not { } g2 || c2 < 2) continue;
                    var r = qf + ay * g2;
                    if (Floor(r.X, r.Y, r.Z + 40f) is not { } rf || MathF.Abs(rf.Z - qf.Z) > 18f || !Inside(rf)) continue;
                    // Still touching the first wall after sliding along the second?
                    if (Gap(bvh, rf, ax, 1f, out _) is null) continue;
                    // a diagonal wall stops the box both ways, but it is one wall: the player slides along it
                    if (Vector3.Dot(Facing(bvh, qf, ax), Facing(bvh, rf, ay)) > 0.8f) continue;
                    var cs = TouchBoth(bvh, Round(rf), ax, ay);
                    if (!Fits(bvh, cs, 0.5f) || !Holds(bvh, cs, ax) || !Holds(bvh, cs, ay)) continue;
                    corner = true;
                    Add(anchored, new Spot(cs, SpotKind.Corner, ax, ay), 4f);
                }
                if (corner || !Inside(qf)) continue;
                var at = Touch(bvh, Round(qf), ax);
                // stopped short of the wall by a slanted one: pushed on, the player slides along that, so it is no place to find
                if (!Fits(bvh, at, 0.5f) || !Holds(bvh, at, ax)) continue;
                // slide along the wall as far as the next sample: stopped by something (a slanted wall, the edge of a crate that only
                // catches a part of the box) is a corner, wherever between two samples it is
                foreach (var (held, stop) in Stops(bvh, at, ax, sample + 1f))
                    if (Inside(held) && Fits(bvh, held, 0.5f) && Holds(bvh, held, ax)) Add(anchored, new Spot(held, SpotKind.Corner, ax, stop), 4f);
                if (Pinned(bvh, at, ax) is null)
                {
                    Add(anchored, new Spot(at, SpotKind.Wall, ax), wallStep - 0.6f);
                    WallEnds(bvh, qf, ax, Inside, anchored, Add);
                }
            }
        }

        if (margin > 0) return Thin(anchored.OrderByDescending(s => s.Score).ToList(), maxSpots);

        // Free grid for everything else.
        float step = MathF.Max(8f, gridStep);
        for (float x = minX + step / 2; x < maxX; x += step)
        for (float y = minY + step / 2; y < maxY; y += step)
        {
            if (!MathUtil.PointInPolygon(new Vector2(x, y), poly)) continue;
            foreach (var p in Floors(x, y))
                if (Fits(bvh, p)) Add(free, new Spot(p, SpotKind.Free), step * 0.6f);
        }

        // Anchored first (corners, wall ends, walls), then free; thin evenly when there are too many.
        var ordered = anchored.OrderByDescending(s => s.Score).ToList();
        // Open spots are only searched when the others give nothing: they get what is left, but at least 40%, on top.
        var result = Thin(ordered.Where(s => s.Kind != SpotKind.Wall).ToList(), maxSpots * 6 / 10);
        result.AddRange(Thin(ordered.Where(s => s.Kind == SpotKind.Wall).ToList(), maxSpots - result.Count));
        result.AddRange(Thin(free, Math.Max(maxSpots - result.Count, maxSpots * 4 / 10)));
        return result;
    }

    /// <summary>Outside the outline but within the margin of it: the nearest point on it. Null inside, or farther away.</summary>
    private static Vector2? Outside(Vector2 p, List<Vector2> poly, float margin)
    {
        if (MathUtil.PointInPolygon(p, poly)) return null;
        Vector2 best = default;
        float dist = margin;
        bool any = false;
        for (int i = 0; i < poly.Count; i++)
        {
            var (a, ab) = (poly[i], poly[(i + 1) % poly.Count] - poly[i]);
            var q = a + ab * (ab.LengthSquared() < 1e-6f ? 0f : Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f));
            if (Vector2.Distance(p, q) <= dist) (best, dist, any) = (q, Vector2.Distance(p, q), true);
        }
        return any ? best : null;
    }

    /// <summary>The box stands at a wall square to it on this side, not only at a slanted one it would slide along.</summary>
    private static bool Holds(Bvh bvh, Vector3 at, Vector3 wall) => Gap(bvh, at, wall, 0.5f, out _) is not null;

    /// <summary>
    /// Where the box stops when it slides along the wall it stands at, up to <paramref name="far"/> both ways, and the
    /// direction it slid. What stops it must face it (50°): anything flatter pushes the player off the wall and past.
    /// </summary>
    private static IEnumerable<(Vector3 at, Vector3 stop)> Stops(Bvh bvh, Vector3 at, Vector3 wall, float far)
    {
        const float low = StepHeight + 0.25f, high = 71.5f;
        var off = Facing(bvh, at, wall);
        var along = new Vector3(-off.Y, off.X, 0);
        float z = StandZ(bvh, at) ?? at.Z;
        foreach (var dir in new[] { along, -along })
        {
            // a hair off the wall, so that the wall itself does not count
            var from = at with { Z = z + (low + high) / 2 };
            var half = new Vector3(HalfWidth - WallGap, HalfWidth - WallGap, (high - low) / 2);
            if (!bvh.SweepBox(from + off * 0.25f, half, dir, far, out float d, out var n)) continue;
            // a slanted one stops it earlier right at the wall
            if (bvh.SweepBox(from + off * 0.02f, half, dir, far, out float d2, out var n2) && d2 < d && d2 > d - 1f && Vector3.Dot(n2, dir) <= -MaxSlant) d = d2;
            if (Vector3.Dot(n, dir) > -MaxSlant || MathF.Abs(n.Z) > 0.2f) continue;
            // pushed into both until it stays: along a slanted one it moves off the wall again
            yield return (TouchBoth(bvh, at + dir * MathF.Max(0, d - WallGap), wall, MathF.Abs(dir.X) > MathF.Abs(dir.Y) ? new Vector3(MathF.Sign(dir.X), 0, 0) : new Vector3(0, MathF.Sign(dir.Y), 0)), dir);
        }
    }

    /// <summary>
    /// Against a wall, is the box also stopped along it (within 1 u) by anything, slanted walls included? Rays from the
    /// leading side of the box at three points across it. Returns the blocked direction.
    /// </summary>
    public static Vector3? Pinned(Bvh bvh, Vector3 at, Vector3 wall)
    {
        // along the wall itself: next to one that is a few degrees off, going straight would run into it
        var off = Facing(bvh, at, wall);
        var along = new Vector3(-off.Y, off.X, 0);
        foreach (var dir in new[] { along, -along })
        {
            // slide 3 u along the wall (and off it by 0.25 u, so the wall itself does not count): blocked?
            var q = at + dir * 3f + off * 0.25f;
            if (!Fits(bvh, q, 0.25f)) return dir;
        }
        return null;
    }

    /// <summary>The direction the wall the box stands at faces, flat (it may be a few degrees off square).</summary>
    public static Vector3 Facing(Bvh bvh, Vector3 at, Vector3 wall)
    {
        var side = new Vector3(wall.Y, wall.X, 0);
        float near = HalfWidth + 2f;
        var facing = -wall;
        foreach (float h in Heights)
            foreach (float o in (ReadOnlySpan<float>)[0f, -15.5f, 15.5f])
                if (bvh.Raycast(at + side * o + new Vector3(0, 0, h), wall, near, out float d, out var n) && MathF.Abs(n.Z) < 0.2f && -Vector3.Dot(n, wall) > MaxSlant)
                    (near, facing) = (d, Vector3.Normalize(new Vector3(n.X, n.Y, 0)));
        return facing;
    }

    /// <summary>Pushed into both walls of a corner until it stays: with walls off square, sliding along one moves it off the other.</summary>
    private static Vector3 TouchBoth(Bvh bvh, Vector3 at, Vector3 a, Vector3 b, float reach = 1.5f)
    {
        at = Touch(bvh, Touch(bvh, at, a), b, reach);
        for (int i = 0; i < 6; i++) at = Touch(bvh, Touch(bvh, at, a), b);
        return at;
    }

    /// <summary>Slide along the wall both ways to where it ends; standing flush with the end is a findable spot.</summary>
    private static void WallEnds(Bvh bvh, Vector3 at, Vector3 wall, Func<Vector3, bool> inside, List<Spot> into, Action<List<Spot>, Spot, float> add)
    {
        var along = new Vector3(wall.Y, wall.X, 0);
        foreach (var dir in new[] { along, -along })
        {
            // the leading edge of the box: is the wall still there?
            for (float s = 1; s <= 64; s += 1)
            {
                var p = at + dir * s;
                var lead = p + dir * (HalfWidth - 0.5f);
                bool wallThere = false;
                foreach (float h in Heights)
                    if (bvh.Raycast(lead + new Vector3(0, 0, h), wall, 8f, out _, out _)) { wallThere = true; break; }
                if (wallThere) continue;
                if (s < 4) break; // the wall ends right at the sample: found from a sample further along
                // blocked sideways instead (an inside corner): not a wall end
                if (bvh.Raycast(p + new Vector3(0, 0, 40), dir, HalfWidth + 1, out _, out _)) break;
                var spot = p - dir * 0.5f; // box edge flush with the end of the wall
                if (bvh.FloorBelow(spot + new Vector3(0, 0, 40), 80f) is { } z && MathF.Abs(z - at.Z) <= 18f && inside(spot)
                    && Touch(bvh, Round(new Vector3(spot.X, spot.Y, z)), wall) is var end && Fits(bvh, end, 0.5f))
                    add(into, new Spot(end, SpotKind.WallEnd, wall, dir), 4f);
                break;
            }
        }
    }

    /// <summary>
    /// The player box (±16 u, up to head height) is free of geometry: a player can actually stand here. Slack lets
    /// the box touch a wall (anchored spots stand flush), but nothing may cut into it, corners included.
    /// </summary>
    public static bool Fits(Bvh bvh, Vector3 feet, float slack = 0.25f)
    {
        foreach (float h in Heights)
            for (int k = 0; k < 8; k++)
            {
                float a = k * MathF.PI / 4;
                var dir = new Vector3(MathF.Cos(a), MathF.Sin(a), 0);
                float reach = (k % 2 == 0 ? HalfWidth : HalfWidth * 1.414f) - slack;
                if (bvh.Raycast(feet + new Vector3(0, 0, h), dir, reach) is not null) return false;
            }
        return bvh.Raycast(feet + new Vector3(0, 0, 20), Vector3.UnitZ, 52f) is null;
    }

    /// <summary>Wall spots closer together until there are enough of them: a small throw area is searched thoroughly.</summary>
    public static List<Spot> FindEnough(Bvh bvh, IReadOnlyList<Vector3> corners, float gridStep, int maxSpots, int enough = 120, Reach? reach = null)
    {
        List<Spot> found = [];
        foreach (float step in new[] { 24f, 16f, 8f, 4f })
        {
            found = Find(bvh, corners, gridStep, maxSpots, step, reach);
            int n = found.Count(s => s.Kind != SpotKind.Free);
            if (n == 0 || n >= enough) break;
        }
        return found;
    }

    /// <summary>Highest the feet get by the time the grenade has left the hand (0.2 s after takeoff).</summary>
    public const float JumpRise = 46f;

    /// <summary>
    /// Can the player jump from here without hitting anything until the grenade is gone? A lamp, a ledge or an invisible
    /// clip overhead stops the jump, and the grenade then flies with another speed from another height.
    /// </summary>
    public static bool JumpClear(Bvh bvh, Vector3 feet, Vector3 move, bool crouched)
    {
        const float vz = Sim.ThrowModel.JumpSpeed, g = Sim.ThrowModel.Gravity;
        float top = crouched ? 54f : 72f;
        int steps = move.LengthSquared() < 1f ? 1 : 5;
        float z0 = 0;
        for (int i = 1; i <= steps; i++)
        {
            float t = 0.2f * i / steps;
            float z1 = i == steps ? JumpRise : vz * t - g * t * t / 2;
            var at = feet + move * t;
            for (int a = -2; a <= 2; a++)
                for (int b = -2; b <= 2; b++)
                    if (bvh.Raycast(at + new Vector3(a * 7.75f, b * 7.75f, z0 + top - 2f), Vector3.UnitZ, z1 - z0 + 2f) is not null) return false;
            z0 = z1;
        }
        return true;
    }

    private static List<Spot> Thin(List<Spot> spots, int max)
    {
        if (max <= 0) return [];
        if (spots.Count <= max) return spots;
        double stride = (double)spots.Count / max;
        return Enumerable.Range(0, max).Select(i => spots[(int)(i * stride)]).ToList();
    }

    /// <summary>
    /// How high a player stands here: their box (32 u wide) rests on the highest ground under it, not on what is under its
    /// middle. On slopes, rubble and tires that is up to 6 u higher, and the grenade leaves the hand that much higher.
    /// Agrees with all recorded throws to 0.01 u.
    /// </summary>
    public static float? StandZ(Bvh bvh, Vector3 at, float up = 18f, float down = 64f)
        => bvh.SweepBox(at + new Vector3(0, 0, up + 0.5f), new Vector3(HalfWidth - 0.02f, HalfWidth - 0.02f, 0.5f), -Vector3.UnitZ, up + down, out float d, out _)
            ? at.Z + up - d + WallGap : null;

    /// <summary>The game stops a player this far in front of a wall.</summary>
    public const float WallGap = 1f / 32f;

    /// <summary>
    /// Where the player really ends up when they walk into the wall from (about) here: the side of the box is held at its
    /// first contact, at any height a step can't clear and anywhere across its width. A spot even a quarter unit farther in
    /// can't be reached. Unchanged when there is nothing within <paramref name="reach"/>.
    /// </summary>
    public static Vector3 Touch(Bvh bvh, Vector3 feet, Vector3 wall, float reach = 1.5f)
    {
        var side = new Vector3(wall.Y, wall.X, 0);
        float near = HalfWidth + reach;
        foreach (float h in Heights)
            for (int i = -4; i <= 4; i++)
                if (bvh.Raycast(feet + side * (i * (HalfWidth - WallGap) / 4f) + new Vector3(0, 0, h), wall, near) is { } d) near = d;
        return near >= HalfWidth + reach ? feet : feet + wall * (near - HalfWidth - WallGap);
    }

    private static Vector3 Round(Vector3 v) => new(MathF.Round(v.X * 2) / 2, MathF.Round(v.Y * 2) / 2, v.Z);
}
