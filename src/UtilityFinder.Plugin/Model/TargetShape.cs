using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Util;

namespace UtilityFinder.Model;

public enum TargetKind { Point, Line, Area }

/// <summary>
/// Where the grenade may land: a point with a circle around it, a line with that much room on both sides, or the
/// inside of an outline. Built from the points the user pinged.
/// </summary>
public sealed class TargetShape
{
    /// <summary>Areas: this far past the outline still counts. Pings are a few units off, and a grenade resting on a narrow
    /// ledge (a door top, 8 u deep) has its middle right at its edge; one that falls off is out by its height.</summary>
    public const float EdgeRoom = 6f;
    /// <summary>Areas: heights that count, below the lowest and above the highest corner (boxes inside the outline).</summary>
    private const float Below = 24f, Above = 64f;

    public TargetKind Kind { get; }
    public IReadOnlyList<Vector3> Points { get; }
    /// <summary>The middle: on the line, or the point inside the outline farthest from its edges.</summary>
    public Vector3 Center { get; }
    /// <summary>Room around each goal in which a landing counts: the target size, or how far Center is from the outline.</summary>
    public float Radius { get; }
    /// <summary>Points spread over the target for the search to aim at; the first is Center.</summary>
    public IReadOnlyList<Vector3> Goals { get; private init; }

    /// <summary>Molotovs: where players stand who must burn (the target the user drew is <see cref="Drawn"/>); null for other grenades.</summary>
    public IReadOnlyList<Vector3>? Spots { get; private init; }
    public TargetShape? Drawn { get; private init; }
    public bool Incendiary { get; private init; }
    /// <summary>Molotovs: which way the throws fly along the ground, from the middle of the throw places, in steps of 1/16 turn. Null: no places yet.</summary>
    public int? Way { get; private init; }
    private float _spotReach;
    /// <summary>
    /// Molotovs: for each place on the ground, how sure a fire that starts there burns every spot, guessed with
    /// <see cref="Sim.FastFire"/> in the map's walls and corridors (null: not worked out yet: then landing near every spot counts).
    /// </summary>
    public FireGuess? Landing { get; private init; }
    /// <summary>The guessed chance from which a landing counts for the search; real fires then rank the lineups.</summary>
    public float Accept { get; private init; }

    private readonly List<Vector2> _outline;
    private readonly float _minZ, _maxZ;
    private readonly Bvh? _floor;

    public TargetShape(IReadOnlyList<Vector3> points, bool closed, float size, Bvh? floor = null)
    {
        if (points.Count == 0) throw new ArgumentException("A target needs at least one point.");
        Points = points;
        _floor = floor;
        Kind = points.Count == 1 ? TargetKind.Point : closed && points.Count >= 3 ? TargetKind.Area : TargetKind.Line;
        _outline = points.Select(p => new Vector2(p.X, p.Y)).ToList();
        _minZ = points.Min(p => p.Z) - Below;
        _maxZ = points.Max(p => p.Z) + Above;
        Radius = size;
        switch (Kind)
        {
            case TargetKind.Point:
                Center = points[0];
                Goals = [Center];
                break;
            case TargetKind.Line:
            {
                float length = 0;
                for (int i = 0; i + 1 < points.Count; i++) length += Vector3.Distance(points[i], points[i + 1]);
                Center = Along(length / 2);
                int n = Math.Clamp((int)MathF.Ceiling(length / MathF.Max(2f * size, 24f)), 2, 8);
                Goals = Enumerable.Range(0, n + 1).Select(i => Along(length * i / n)).Prepend(Center).ToList();
                break;
            }
            default:
            {
                // a grid over the outline: the point with the most room is the middle, others spread the search
                var min = _outline.Aggregate(Vector2.Min); var max = _outline.Aggregate(Vector2.Max);
                const int cells = 24;
                var step = (max - min) / cells;
                var inside = new List<(Vector2 at, float room)>();
                for (int i = 0; i <= cells; i++)
                for (int j = 0; j <= cells; j++)
                {
                    var p = min + new Vector2(step.X * i, step.Y * j);
                    if (MathUtil.PointInPolygon(p, _outline)) inside.Add((p, EdgeDistance(p)));
                }
                if (inside.Count == 0) inside.Add((_outline.Aggregate(Vector2.Zero, (a, b) => a + b) / _outline.Count, 0));
                var best = inside.MaxBy(x => x.room);
                Radius = MathF.Max(8f, best.room);
                var goals = new List<Vector2> { best.at };
                while (goals.Count < 9)
                {
                    // the next goal: farthest from the others (and not right at the edge)
                    var next = inside.Where(x => x.room >= best.room * 0.35f).Select(x => (x.at, d: goals.Min(g => Vector2.Distance(g, x.at)))).MaxBy(x => x.d);
                    if (next.d < MathF.Max(Radius, 24f)) break;
                    goals.Add(next.at);
                }
                Goals = goals.Select(OnFloor).ToList();
                Center = Goals[0];
                break;
            }
        }
    }

    private Vector3 Along(float s)
    {
        var points = Points;
        for (int i = 0; i + 1 < points.Count; i++)
        {
            float d = Vector3.Distance(points[i], points[i + 1]);
            if (s <= d || i + 2 == points.Count) return d < 1e-3f ? points[i] : Vector3.Lerp(points[i], points[i + 1], MathF.Min(1f, s / d));
            s -= d;
        }
        return points[^1];
    }

    private Vector3 OnFloor(Vector2 p)
    {
        float w = 0, z = 0;
        foreach (var c in Points)
        {
            float k = 1f / MathF.Max(1f, Vector2.Distance(p, new Vector2(c.X, c.Y)));
            w += k; z += k * c.Z;
        }
        z /= w;
        // of the floors there, the one closest to the height of the corners (not a lintel just above)
        float best = float.MaxValue, at = z;
        foreach (float up in (ReadOnlySpan<float>)[24f, 12f, 3f])
            if (_floor?.FloorBelow(new Vector3(p, z + up), up + Below) is { } f && MathF.Abs(f - z) < best) { best = MathF.Abs(f - z); at = f; }
        return new Vector3(p, at);
    }

    /// <summary>Points all over the target, about this far apart: the pinged point, along the line, the outline and inside the area.</summary>
    public List<Vector3> Cover(float step)
    {
        switch (Kind)
        {
            case TargetKind.Point:
                return [Points[0]];
            case TargetKind.Line:
            {
                float length = 0;
                for (int i = 0; i + 1 < Points.Count; i++) length += Vector3.Distance(Points[i], Points[i + 1]);
                int n = Math.Max(1, (int)MathF.Ceiling(length / step));
                return Enumerable.Range(0, n + 1).Select(i => Along(length * i / n)).ToList();
            }
            default:
            {
                var list = new List<Vector3>();
                for (int i = 0, j = Points.Count - 1; i < Points.Count; j = i++)
                {
                    float d = Vector3.Distance(Points[j], Points[i]);
                    int n = Math.Max(1, (int)MathF.Ceiling(d / step));
                    for (int k = 0; k < n; k++) list.Add(OnFloor(Vector2.Lerp(new Vector2(Points[j].X, Points[j].Y), new Vector2(Points[i].X, Points[i].Y), k / (float)n)));
                }
                var min = _outline.Aggregate(Vector2.Min); var max = _outline.Aggregate(Vector2.Max);
                for (float x = min.X + step / 2; x < max.X; x += step)
                for (float y = min.Y + step / 2; y < max.Y; y += step)
                {
                    var p = new Vector2(x, y);
                    if (MathUtil.PointInPolygon(p, _outline) && EdgeDistance(p) > step * 0.4f) list.Add(OnFloor(p));
                }
                return list;
            }
        }
    }

    /// <summary>
    /// A molotov's target: the spots of the drawn target must all burn. The search aims at the middle of them, where landing
    /// sets every spot on fire for sure (<see cref="Fire.SureLanding"/>); how sure each lineup really is, real fires tell.
    /// </summary>
    public static TargetShape ForFire(TargetShape drawn, bool incendiary, IReadOnlyList<Vector3>? from = null)
    {
        var spots = drawn.Cover(40f);
        if (spots.Count > 48) spots = drawn.Cover(40f * MathF.Sqrt(spots.Count / 48f));
        var lo = new Vector2(spots.Min(s => s.X), spots.Min(s => s.Y));
        var hi = new Vector2(spots.Max(s => s.X), spots.Max(s => s.Y));
        var mid = (lo + hi) / 2;
        float spread = spots.Max(s => Vector2.Distance(mid, new Vector2(s.X, s.Y)));
        var near = spots.MinBy(s => Vector2.Distance(mid, new Vector2(s.X, s.Y)));
        var center = new Vector3(mid, drawn.Kind == TargetKind.Area ? drawn.OnFloor(mid).Z : near.Z);
        float room = MathF.Max(24f, Fire.SureLanding - spread);
        return new TargetShape([center], false, room)
        {
            Spots = spots, Drawn = drawn, Incendiary = incendiary, Way = WayFrom(from, mid),
            _spotReach = spread + room,
        };
    }

    private static int? WayFrom(IReadOnlyList<Vector3>? from, Vector2 to)
    {
        if (from is not { Count: > 0 }) return null;
        var way = to - new Vector2(from.Average(p => p.X), from.Average(p => p.Y));
        return way.Length() < 64f ? null : ((int)MathF.Round(MathF.Atan2(way.Y, way.X) / MathF.Tau * 16f) + 16) % 16;
    }

    /// <summary>The same molotov target, now aiming where fires are guessed surest to burn every spot.</summary>
    public TargetShape WithLanding(FireGuess land)
    {
        if (Spots is not { } spots) return this;
        float best = land.Best;
        if (best <= 0) return this;
        var mid = new Vector2(spots.Average(s => s.X), spots.Average(s => s.Y));
        var cells = land.Levels.SelectMany(l => Enumerable.Range(0, l.P.Length).Where(k => l.P[k] > 0)
            .Select(k => (p: l.P[k], at: l.Point(k % l.W, k / l.W, l.Z[k])))).ToList();
        // (a guess for a lob and for a flat, fast throw, the better of the two; real fires decide)
        float accept = best >= 0.875f ? 0.5f : 0.6f * best;
        var order = cells.OrderByDescending(c => MathF.Round(c.p * 50)).ThenBy(c => Vector2.Distance(new(c.at.X, c.at.Y), mid)).ToList();
        var goals = new List<Vector3> { order[0].at };
        foreach (var c in order)
        {
            if (goals.Count >= 4 || c.p < accept) break;
            if (goals.All(g => Vector3.Distance(g, c.at) >= 64f)) goals.Add(c.at);
        }
        int sure = cells.Count(c => c.p >= best * 0.9f);
        float room = Math.Clamp(MathF.Sqrt(sure * FireGuess.Cell * FireGuess.Cell / MathF.PI), 16f, 96f);
        return new TargetShape([goals[0]], false, room)
        {
            Spots = spots, Drawn = Drawn, Incendiary = Incendiary, Way = Way, _spotReach = _spotReach,
            Landing = land, Accept = accept, Goals = goals,
        };
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task<FireGuess?>> Landings = new();

    /// <summary>
    /// The guess for a molotov target, worked out once per map and spots (about a second, on other threads): fires lit
    /// with <see cref="Sim.FastFire"/> every 16 u around the spots, 16 at each place, thrown straight down, on every surface
    /// from which flames can get there: also on boxes and roofs above, where they fall over the edge. The fire of a fast throw goes
    /// on its way: 32 more are lit like that where the throw places are known. (The user's of 2026-12-22 over a roof on Cache
    /// burn their target in 34 % when dropped, in 64 % at their real speed.) The better of the two counts.
    /// </summary>
    public static Task<FireGuess?> LandingFor(TargetShape fire, Bvh solid, string map)
    {
        if (fire.Spots is not { } spots) return Task.FromResult<FireGuess?>(null);
        bool inc = fire.Incendiary;
        var ahead = fire.Way is { } way ? new Vector2(MathF.Cos(way / 16f * MathF.Tau), MathF.Sin(way / 16f * MathF.Tau)) * FastThrow : Vector2.Zero;
        string key = FormattableString.Invariant($"{map}|{inc}|{fire.Way}|{string.Join(";", spots.Select(s => $"{s.X:0} {s.Y:0} {s.Z:0}"))}");
        if (Landings.Count > 64) Landings.Clear();
        return Landings.GetOrAdd(key, _ => Task.Run(() => BuildLanding(spots, inc, solid, ahead)));
    }

    /// <summary>How fast a flat molotov throw still is along the ground when it bursts, u/s (the user's: 666).</summary>
    private const float FastThrow = 600f;

    private static FireGuess? BuildLanding(IReadOnlyList<Vector3> spots, bool inc, Bvh solid, Vector2 ahead)
    {
        const float cell = FireGuess.Cell;
        const int fires = 16;
        float reach = Sim.FastFire.Range(inc) + Fire.Reach(inc) + Fire.HalfWidth;
        var min = new Vector2(spots.Min(s => s.X) - reach, spots.Min(s => s.Y) - reach);
        var max = new Vector2(spots.Max(s => s.X) + reach, spots.Max(s => s.Y) + reach);
        int w = (int)MathF.Ceiling((max.X - min.X) / cell) + 1, h = (int)MathF.Ceiling((max.Y - min.Y) / cell) + 1;
        float zLo = spots.Min(s => s.Z), zHi = spots.Max(s => s.Z);
        var at = new List<(float z, float p)>[w * h];
        Parallel.For(0, w * h, k =>
        {
            var c = new Vector2(min.X + k % w * cell, min.Y + k / w * cell);
            var here = at[k] = [];
            foreach (var s in spots) if (Vector2.Distance(c, new Vector2(s.X, s.Y)) > reach) return;
            var ff = new Sim.FastFire(solid);
            // every surface on the way down (inside something solid no flame gets out: 0 %)
            for (float from = zHi + Sim.FastFire.Fall + Fire.Above + 8f; here.Count < 8 && from > zLo - 72f;)
            {
                if (solid.FloorBelow(new Vector3(c, from), from - zLo + 72f) is not { } floor) return;
                from = floor - 4f;
                if (solid.Raycast(new Vector3(c, floor + 1f), Vector3.UnitZ, 16f) is not null) continue;
                var rng = new Random(k * 7919 + 17);
                float Burns(Vector2 going, int lit)
                {
                    int ok = 0;
                    for (int i = 0; i < lit; i++)
                    {
                        if (Fire.BurnsAll(ff.Spread(new Vector3(c, floor), going, inc, rng), spots, inc, solid.LineOfSight)) ok++;
                        else if (i == 3 && ok == 0) return 0; // none of the first four: hopeless here
                    }
                    return ok / (float)lit;
                }
                float p = Burns(Vector2.Zero, fires);
                if (p < 1f && ahead != Vector2.Zero) p = MathF.Max(p, Burns(ahead, 2 * fires));
                here.Add((floor, p));
            }
        });
        return new FireGuess(Connected(), solid);

        // neighbours at about the same height are one level: the ground, the top of a box, a roof
        List<Fire.ChanceMap> Connected()
        {
            var levels = new List<Fire.ChanceMap>();
            var taken = at.Select(l => new bool[l.Count]).ToArray();
            for (int k0 = 0; k0 < at.Length; k0++)
            for (int n0 = 0; n0 < at[k0].Count; n0++)
            {
                if (taken[k0][n0] || at[k0][n0].p <= 0) continue;
                var level = new Fire.ChanceMap { Min = min, Cell = cell, W = w, H = h, P = new float[w * h], Z = Enumerable.Repeat(at[k0][n0].z, w * h).ToArray() };
                var filled = new bool[w * h];
                var open = new Queue<(int k, int n)>();
                open.Enqueue((k0, n0)); taken[k0][n0] = filled[k0] = true;
                while (open.Count > 0)
                {
                    var (k, n) = open.Dequeue();
                    var (z, p) = at[k][n];
                    level.P[k] = p; level.Z[k] = z;
                    foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    {
                        int x = k % w + dx, y = k / w + dy;
                        if (x < 0 || y < 0 || x >= w || y >= h || filled[y * w + x]) continue;
                        int k2 = y * w + x, n2 = at[k2].FindIndex(q => MathF.Abs(q.z - z) <= 20f);
                        if (n2 < 0 || taken[k2][n2]) continue;
                        taken[k2][n2] = filled[k2] = true;
                        open.Enqueue((k2, n2));
                    }
                }
                levels.Add(level);
            }
            return levels.OrderByDescending(l => l.P.Max()).ToList();
        }
    }

    /// <summary>The target of a setup. Flashes always pop at one point; molotovs burn the players on the drawn target.</summary>
    public static TargetShape? Of(SearchSetup s, float size, Bvh? floor = null)
    {
        if (s.Target is not { } t) return null;
        var drawn = s.Nade == NadeType.Flash || s.TargetPoints.Count < 2
            ? new TargetShape([t.V3()], false, size)
            : new TargetShape(s.TargetPoints.Select(p => p.V3()).ToList(), s.TargetClosed, size, floor);
        return s.Nade == NadeType.Molly ? ForFire(drawn, s.Side == Side.CT, [.. s.ClosedAreas.SelectMany(a => a.Corners).Select(c => c.V3()), .. s.Spawns.Select(p => p.At.V3())]) : drawn;
    }

    public bool Contains(Vector3 pos)
    {
        if (Landing is { } land)
        {
            // a molotov, with the guess: where its fire surely burns every spot, on whatever is below it
            return Fire.Start(pos, land.Walls) is { } start && land.At(start) >= Accept;
        }
        if (Spots is { } spots)
        {
            // a molotov: close enough to every spot (flat), and not on another floor
            foreach (var s in spots)
                if (MathUtil.Horizontal(s - pos) > _spotReach || s.Z - pos.Z > Fire.Above || pos.Z - s.Z > Fire.Above) return false;
            return true;
        }
        if (Kind != TargetKind.Area) return Distance(pos) <= Radius;
        if (pos.Z < _minZ || pos.Z > _maxZ) return false;
        var p = new Vector2(pos.X, pos.Y);
        return MathUtil.PointInPolygon(p, _outline) || EdgeDistance(p) <= EdgeRoom;
    }

    /// <summary>How far a landing is from the pinged point or line; for an area from its outline (0 inside).</summary>
    public float Distance(Vector3 pos)
    {
        if (Kind == TargetKind.Point) return Vector3.Distance(pos, Center);
        if (Kind == TargetKind.Area)
        {
            float dz = MathF.Max(0f, MathF.Max(_minZ - pos.Z, pos.Z - _maxZ));
            var p = new Vector2(pos.X, pos.Y);
            float dxy = MathUtil.PointInPolygon(p, _outline) ? 0f : EdgeDistance(p);
            return MathF.Sqrt(dxy * dxy + dz * dz);
        }
        float best = float.MaxValue;
        for (int i = 0; i + 1 < Points.Count; i++)
        {
            var ab = Points[i + 1] - Points[i];
            float t = ab.LengthSquared() < 1e-6f ? 0f : Math.Clamp(Vector3.Dot(pos - Points[i], ab) / ab.LengthSquared(), 0f, 1f);
            best = MathF.Min(best, Vector3.Distance(pos, Points[i] + ab * t));
        }
        return best;
    }

    /// <summary>3D distance to the nearest goal: what the search drives down.</summary>
    public float Miss(Vector3 pos)
    {
        // a molotov: from where its fire starts
        if (Landing is { } land && Fire.Start(pos, land.Walls) is { } start) pos = start;
        float d = float.MaxValue;
        foreach (var g in Goals) d = MathF.Min(d, Vector3.Distance(pos, g));
        return d;
    }

    private float EdgeDistance(Vector2 p)
    {
        float best = float.MaxValue;
        for (int i = 0, j = _outline.Count - 1; i < _outline.Count; j = i++)
        {
            var ab = _outline[i] - _outline[j];
            float t = ab.LengthSquared() < 1e-6f ? 0f : Math.Clamp(Vector2.Dot(p - _outline[j], ab) / ab.LengthSquared(), 0f, 1f);
            best = MathF.Min(best, Vector2.Distance(p, _outline[j] + ab * t));
        }
        return best;
    }

    public string Describe() => Spots is { } spots ? $"{spots.Count} {(spots.Count == 1 ? "spot" : "spots")} to set on fire ({Fire.Name(Incendiary)})" : Kind switch
    {
        TargetKind.Point => $"point, {Radius:0} u around it",
        TargetKind.Line => $"line, {Radius:0} u either side",
        _ => $"area with {Points.Count} corners",
    };
}

/// <summary>How sure a fire burns every spot, for each place it may start at, on each surface around them.</summary>
public sealed class FireGuess(IReadOnlyList<Fire.ChanceMap> levels, Bvh walls)
{
    public const float Cell = 16f;
    /// <summary>The surest first; empty: no place is any good.</summary>
    public IReadOnlyList<Fire.ChanceMap> Levels { get; } = levels;
    public Bvh Walls { get; } = walls;
    public float Best { get; } = levels.Count == 0 ? 0f : levels.Max(l => l.P.Max());

    public float At(Vector3 start)
    {
        float p = 0, off = 40f;
        foreach (var l in Levels)
        {
            int i = (int)MathF.Round((start.X - l.Min.X) / l.Cell), j = (int)MathF.Round((start.Y - l.Min.Y) / l.Cell);
            if (i < 0 || j < 0 || i >= l.W || j >= l.H) continue;
            float d = MathF.Abs(start.Z - l.Z[j * l.W + i]);
            if (d <= off && l.At(i, j) > 0) (p, off) = (l.At(i, j), d);
        }
        return p;
    }
}
