using UtilityFinder.MapData;
using System.Numerics;

namespace UtilityFinder.Model;

/// <summary>
/// Who a molotov fire burns, and how likely a lineup's fire reaches a spot. Measured with bots around real fires on a
/// test server (de_nuke, 2026-12-21):
///  - a player burns when the box of their body (32 u wide) comes within 58 u of the middle of a flame for a molotov (T),
///    49 u for an incendiary (CT), and their feet are at most 48 u above it (64 u: no burn);
///  - a fire is the same every time for the same throw, but a throw 1 u/s faster spreads quite differently: the chance comes
///    from lighting the lineup's throw with the small differences of aim, spot and timing a player has (as <see cref="Sim.ThrowCheck"/>);
///  - a molotov fire reaches up to about 200 u, an incendiary's about 160 u; within 60 u of where it burst every one of
///    200 fires burned, in every direction. Fast throws spread forward and hardly back.
/// </summary>
public static class Fire
{
    public const float MollyReach = 58f, IncReach = 49f;
    public const float HalfWidth = 16f;
    public const float Above = 48f, Below = 24f;
    /// <summary>Landing this close (flat) to every spot, they burn whatever the spread.</summary>
    public const float SureLanding = 64f;

    /// <summary>
    /// A molotov that bursts in the air (2 s after the throw) still lights the ground straight below when that is no further down than
    /// this. Measured 2026-12-22 with 30 real ones, falling straight and at 500 u/s: 126 u up burned, 130 u up never did.
    /// </summary>
    public const float MostAir = 128f;

    /// <summary>Where the fire of a molotov that bursts here starts: on the ground or whatever is below; null: too high, no fire.</summary>
    public static Vector3? Start(Vector3 burst, Bvh solid)
        => solid.FloorBelow(burst + new Vector3(0, 0, 1f), MostAir + 1f) is { } z ? burst with { Z = z } : null;

    public static float Reach(bool incendiary) => incendiary ? IncReach : MollyReach;

    public static string Name(bool incendiary) => incendiary ? "incendiary" : "molotov";

    /// <param name="clear">Nothing solid between two points: a wall between flame and player keeps them from burning
    /// (Dust2, 16 u walls: nobody behind one burned, though flames were 17 u from them). Null: no walls known.</param>
    public static bool Burns(IReadOnlyList<Vector3> flames, Vector3 feet, bool incendiary, Func<Vector3, Vector3, bool>? clear = null)
    {
        float r2 = Reach(incendiary) * Reach(incendiary);
        foreach (var f in flames)
        {
            float dz = feet.Z - f.Z;
            if (dz > Above || dz < -Below) continue;
            float dx = MathF.Max(MathF.Abs(feet.X - f.X) - HalfWidth, 0), dy = MathF.Max(MathF.Abs(feet.Y - f.Y) - HalfWidth, 0);
            if (dx * dx + dy * dy > r2) continue;
            if (clear is null || Clear(f, feet, clear)) return true;
        }
        return false;
    }

    /// <summary>
    /// From the flame to the middle of the player, a little above the ground. (To the nearest point of their body instead,
    /// a flame round the corner of a wall would burn someone the game left unhurt.)
    /// </summary>
    public static bool Clear(Vector3 flame, Vector3 feet, Func<Vector3, Vector3, bool> clear)
        => clear(flame + new Vector3(0, 0, 16f), feet + new Vector3(0, 0, 16f));

    public static bool BurnsAll(IReadOnlyList<Vector3> flames, IReadOnlyList<Vector3> spots, bool incendiary, Func<Vector3, Vector3, bool>? clear = null)
    {
        foreach (var s in spots) if (!Burns(flames, s, incendiary, clear)) return false;
        return true;
    }

    /// <summary>Flames as stored with a result: x y z, one after the other.</summary>
    public static List<Vector3> Unpack(float[] xyz)
    {
        var list = new List<Vector3>(xyz.Length / 3);
        for (int i = 0; i + 2 < xyz.Length; i += 3) list.Add(new Vector3(xyz[i], xyz[i + 1], xyz[i + 2]));
        return list;
    }

    public static float[] Pack(IReadOnlyList<Vector3> flames) => flames.SelectMany(f => new[] { MathF.Round(f.X, 1), MathF.Round(f.Y, 1), MathF.Round(f.Z, 1) }).ToArray();

    /// <summary>The chance to burn, on a grid over the ground the fires covered (heights: of the nearest flame).</summary>
    public sealed class ChanceMap
    {
        public required Vector2 Min;
        public required float Cell;
        public required int W, H;
        public required float[] P, Z;
        public float At(int i, int j) => P[j * W + i];
        public Vector3 Point(float i, float j, float z) => new(Min.X + i * Cell, Min.Y + j * Cell, z);
    }

    public static ChanceMap? Chance(IReadOnlyList<IReadOnlyList<Vector3>> fires, bool incendiary, float cell = 8f, Func<Vector3, Vector3, bool>? clear = null)
    {
        var all = fires.SelectMany(f => f).ToList();
        if (all.Count == 0) return null;
        float pad = Reach(incendiary) + HalfWidth + cell * 2;
        var min = new Vector2(all.Min(f => f.X) - pad, all.Min(f => f.Y) - pad);
        var max = new Vector2(all.Max(f => f.X) + pad, all.Max(f => f.Y) + pad);
        int w = (int)MathF.Ceiling((max.X - min.X) / cell) + 1, h = (int)MathF.Ceiling((max.Y - min.Y) / cell) + 1;
        var p = new float[w * h];
        var z = new float[w * h];
        for (int j = 0; j < h; j++)
        for (int i = 0; i < w; i++)
        {
            var c = new Vector2(min.X + i * cell, min.Y + j * cell);
            float bestD = float.MaxValue, at = all[0].Z;
            foreach (var f in all)
            {
                float d = Vector2.DistanceSquared(c, new Vector2(f.X, f.Y));
                if (d < bestD) (bestD, at) = (d, f.Z);
            }
            var feet = new Vector3(c, at);
            int burned = 0;
            foreach (var fire in fires) if (Burns(fire, feet, incendiary, clear)) burned++;
            p[j * w + i] = burned / (float)fires.Count;
            z[j * w + i] = at;
        }
        return new ChanceMap { Min = min, Cell = cell, W = w, H = h, P = p, Z = z };
    }

    /// <summary>
    /// The lines where the chance is this level (marching squares), joined and thinned out: each a list of ground points.
    /// </summary>
    public static List<List<Vector3>> Contours(ChanceMap m, float level, float simplify = 3f)
    {
        var segs = new List<(Vector2 a, Vector2 b)>();
        Vector2 Edge(int i0, int j0, int i1, int j1)
        {
            float a = m.At(i0, j0), b = m.At(i1, j1);
            float t = MathF.Abs(b - a) < 1e-6f ? 0.5f : Math.Clamp((level - a) / (b - a), 0f, 1f);
            return new Vector2(i0 + (i1 - i0) * t, j0 + (j1 - j0) * t);
        }
        for (int j = 0; j + 1 < m.H; j++)
        for (int i = 0; i + 1 < m.W; i++)
        {
            int k = (m.At(i, j) >= level ? 1 : 0) | (m.At(i + 1, j) >= level ? 2 : 0) | (m.At(i + 1, j + 1) >= level ? 4 : 0) | (m.At(i, j + 1) >= level ? 8 : 0);
            if (k is 0 or 15) continue;
            Vector2 bottom = Edge(i, j, i + 1, j), right = Edge(i + 1, j, i + 1, j + 1), top = Edge(i, j + 1, i + 1, j + 1), left = Edge(i, j, i, j + 1);
            switch (k)
            {
                case 1: case 14: segs.Add((left, bottom)); break;
                case 2: case 13: segs.Add((bottom, right)); break;
                case 3: case 12: segs.Add((left, right)); break;
                case 4: case 11: segs.Add((right, top)); break;
                case 6: case 9: segs.Add((bottom, top)); break;
                case 7: case 8: segs.Add((left, top)); break;
                case 5: segs.Add((left, top)); segs.Add((bottom, right)); break;
                case 10: segs.Add((left, bottom)); segs.Add((right, top)); break;
            }
        }
        // join the pieces into lines
        static (int, int) Key(Vector2 p) => ((int)MathF.Round(p.X * 64), (int)MathF.Round(p.Y * 64));
        var ends = new Dictionary<(int, int), List<int>>();
        for (int s = 0; s < segs.Count; s++)
        {
            foreach (var p in new[] { segs[s].a, segs[s].b })
            {
                if (!ends.TryGetValue(Key(p), out var l)) ends[Key(p)] = l = [];
                l.Add(s);
            }
        }
        var used = new bool[segs.Count];
        var lines = new List<List<Vector2>>();
        for (int s = 0; s < segs.Count; s++)
        {
            if (used[s]) continue;
            used[s] = true;
            var line = new LinkedList<Vector2>([segs[s].a, segs[s].b]);
            foreach (bool forward in new[] { true, false })
                while (true)
                {
                    var tip = forward ? line.Last!.Value : line.First!.Value;
                    int next = ends[Key(tip)].FirstOrDefault(n => !used[n], -1);
                    if (next < 0) break;
                    used[next] = true;
                    var other = Key(segs[next].a) == Key(tip) ? segs[next].b : segs[next].a;
                    if (forward) line.AddLast(other); else line.AddFirst(other);
                }
            lines.Add(line.ToList());
        }
        return lines.Where(l => l.Count >= 3).Select(l => Thin(l, simplify / m.Cell).Select(p =>
        {
            int i = Math.Clamp((int)MathF.Round(p.X), 0, m.W - 1), j = Math.Clamp((int)MathF.Round(p.Y), 0, m.H - 1);
            return m.Point(p.X, p.Y, m.Z[j * m.W + i]);
        }).ToList()).ToList();
    }

    /// <summary>Douglas-Peucker: leaves out points the line passes within this distance.</summary>
    private static List<Vector2> Thin(List<Vector2> pts, float tol)
    {
        if (pts.Count < 3) return pts;
        var keep = new bool[pts.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, pts.Count - 1));
        while (stack.Count > 0)
        {
            var (a, b) = stack.Pop();
            float worst = 0; int at = -1;
            for (int i = a + 1; i < b; i++)
            {
                float d = SegDist(pts[i], pts[a], pts[b]);
                if (d > worst) (worst, at) = (d, i);
            }
            if (at >= 0 && worst > tol) { keep[at] = true; stack.Push((a, at)); stack.Push((at, b)); }
        }
        return pts.Where((_, i) => keep[i]).ToList();
    }

    private static float SegDist(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float t = ab.LengthSquared() < 1e-9f ? 0 : Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
        return Vector2.Distance(p, a + ab * t);
    }
}

/// <summary>
/// HE damage, measured with bots on a test server (de_nuke, 2026-12-21): close to 98·exp(−d²/(2·117²)) for a player
/// without armor, d the distance from the explosion to their chest (feet + 62 u); with armor they lose about 0.6 of it in
/// health. Walls in between were not measured: the game stops the damage behind them.
/// </summary>
public static class Blast
{
    public const float Peak = 98f, Sigma = 350f / 3f, Chest = 62f, ArmoredShare = 0.6f;

    /// <param name="clear">Nothing solid between two points (the grenade map); null: open ground.</param>
    public static float Damage(Vector3 explosion, Vector3 feet, Func<Vector3, Vector3, bool>? clear = null)
    {
        float d2 = Vector3.DistanceSquared(explosion, feet + new Vector3(0, 0, Chest));
        float open = Peak * MathF.Exp(-d2 / (2 * Sigma * Sigma));
        return clear is null ? open : open * Seen(explosion, feet, clear);
    }

    /// <summary>
    /// How much of a standing player the explosion reaches, 0..1. The game looks at five points of the body and adds a share
    /// for each it sees: feet (4 u up) 0.2, 64 u up 0.4, 72 u up 0.2, and 8 u to either side of that 0.1 each, from 4 u above
    /// the grenade. Fitted to 1480 players round real HEs on Dust2 and Mirage (2026-12-21): 2.4 HP off on average (the open
    /// formula alone: 11). A low ledge that hides the feet takes a fifth; one up to the head takes nearly all.
    /// </summary>
    public static float Seen(Vector3 explosion, Vector3 feet, Func<Vector3, Vector3, bool> clear)
    {
        var from = explosion + new Vector3(0, 0, SourceUp);
        var flat = new Vector2(feet.X - explosion.X, feet.Y - explosion.Y);
        var side = flat.LengthSquared() < 1e-4f ? new Vector3(1, 0, 0) : Vector3.Normalize(new Vector3(-flat.Y, flat.X, 0));
        float seen = 0;
        foreach (var (at, share) in Points(feet, side))
            if (clear(from, at)) seen += share;
        return MathF.Min(seen, 1f);
    }

    public const float SourceUp = 4f;

    private static IEnumerable<(Vector3 at, float share)> Points(Vector3 feet, Vector3 side)
    {
        yield return (feet + new Vector3(0, 0, 4f), 0.2f);
        yield return (feet + new Vector3(0, 0, 64f), 0.4f);
        var top = feet + new Vector3(0, 0, 72f);
        yield return (top, 0.2f);
        yield return (top + side * 8f, 0.1f);
        yield return (top - side * 8f, 0.1f);
    }

    /// <summary>
    /// On the ground round an explosion, the damage a player standing there takes with the walls (0..1 of 100 HP), for lines
    /// of equal damage; the floor of each place is the first one below 60 u over the explosion.
    /// </summary>
    public static Fire.ChanceMap Ground(Vector3 explosion, Bvh solid, float cell = 8f)
    {
        float reach = Radius(15f);
        var min = new Vector2(explosion.X - reach, explosion.Y - reach);
        int w = (int)MathF.Ceiling(2 * reach / cell) + 1;
        var p = new float[w * w];
        var z = new float[w * w];
        Parallel.For(0, w * w, k =>
        {
            var c = new Vector2(min.X + k % w * cell, min.Y + k / w * cell);
            z[k] = explosion.Z;
            if (solid.FloorBelow(new Vector3(c, explosion.Z + 60f), 60f + reach) is not { } floor) return;
            z[k] = floor;
            p[k] = Damage(explosion, new Vector3(c, floor), solid.LineOfSight) / 100f;
        });
        return new Fire.ChanceMap { Min = min, Cell = cell, W = w, H = w, P = p, Z = z };
    }

    /// <summary>How far from the explosion a chest takes this much damage.</summary>
    public static float Radius(float hp) => Sigma * MathF.Sqrt(2 * MathF.Log(Peak / hp));

    public static float Armored(float hp) => hp * ArmoredShare;
}
