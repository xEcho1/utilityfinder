using System.Diagnostics;
using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Search;
using UtilityFinder.Util;

/// <summary>fastsim path &lt;map&gt; x y z x y z [x y z ...]: the running path from the first place to each other one, next to a plain grid search (its own way of finding the route).</summary>
static class PathLab
{
    public static void Run(string repo, string map, List<Vector3> at)
    {
        string M(string ext) => Path.Combine(repo, "mapdata", map + ext);
        var b = Bvh.Load(M(".player.tri")); var nav = NavGraph.Load(M(".nav.json"));
        Parallel.ForEach(at.Skip(1), new ParallelOptions { MaxDegreeOfParallelism = 4 }, to =>
        {
            var w = Stopwatch.StartNew();
            var p = RunPath.Find(nav, b, at[0], to);
            float ms = w.ElapsedMilliseconds;
            float areas = nav.DistanceTo(nav.DistancesFrom(at[0]), to);
            var blocked = p is null ? 0 : Enumerable.Range(1, p.Points.Count - 1).Where(i => !RunPath.Walk(b, p.Points[i - 1], p.Points[i])).Sum(i => MathUtil.Horizontal(p.Points[i] - p.Points[i - 1]));
            float grid = Environment.GetEnvironmentVariable("UF_GRID") is null ? float.NaN : Grid(b, at[0], to);
            Console.WriteLine(FormattableString.Invariant($"to {to:0}: straight {MathUtil.Horizontal(to - at[0]):0}, tight {p?.Length:0} ({p?.Points.Count} points, {blocked:0} u need a jump), over areas {areas:0}, grid {grid:0}; {ms} ms; {RunPath.Seconds(p?.Length ?? 0, 250):0.00} s"));
            if (Environment.GetEnvironmentVariable("UF_POINTS") is not null && p is not null) Console.WriteLine("  " + string.Join(" ", p.Points.Select(q => FormattableString.Invariant($"({q.X:0} {q.Y:0} {q.Z:0})"))));
        });
    }

    /// <summary>Shortest way over a 24 u grid with 16 headings: at most 2.8% longer than the real one, plus half a cell at corners.</summary>
    private static float Grid(Bvh b, Vector3 from, Vector3 to)
    {
        const float cell = 24f;
        (int, int)[] dirs = [(1, 0), (0, 1), (-1, 0), (0, -1), (1, 1), (-1, 1), (1, -1), (-1, -1), (2, 1), (1, 2), (-2, 1), (-1, 2), (2, -1), (1, -2), (-2, -1), (-1, -2)];
        var best = new Dictionary<(int, int, int), float>();
        var pq = new PriorityQueue<(Vector3 p, float d, int i, int j), float>();
        pq.Enqueue((from, 0, 0, 0), 0);
        while (pq.TryDequeue(out var u, out _))
        {
            var key = (u.i, u.j, (int)MathF.Round(u.p.Z / 40));
            if (best.TryGetValue(key, out float had) && had <= u.d) continue;
            best[key] = u.d;
            if (MathUtil.Horizontal(to - u.p) < 48f && MathF.Abs(to.Z - u.p.Z) < 40f) return u.d + MathUtil.Horizontal(to - u.p);
            foreach (var (i, j) in dirs)
            {
                var q = from + new Vector3((u.i + i) * cell, (u.j + j) * cell, 0);
                float? z = null;
                foreach (float h in (ReadOnlySpan<float>)[18f, 0f])
                    if (b.Raycast(q with { Z = u.p.Z + 40f }, -Vector3.UnitZ, 260f) is { } d) { z = u.p.Z + 40f - d; break; }
                if (z is not { } floor) continue;
                q.Z = floor;
                if (!RunPath.Walk(b, u.p, q)) continue;
                float nd = u.d + cell * MathF.Sqrt(i * i + j * j);
                pq.Enqueue((q, nd, u.i + i, u.j + j), nd + MathUtil.Horizontal(to - q));
            }
        }
        return float.PositiveInfinity;
    }
}
