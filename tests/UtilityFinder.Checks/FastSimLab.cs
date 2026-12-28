using System.Numerics;
using System.Text.Json;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Sim;

/// <summary>Dev tool: compare FastSim against real CS2 throws (tests/data/realthrows_*.json). Run: dotnet run -- fastsim [verbose]</summary>
static class FastSimLab
{
    public static (int n, float median, float p90, int within24, double usPerThrow) Compare(string repo, bool verbose, FastSim? simOverride = null)
    {
        var bvh = Bvh.Load(Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repo, "mapdata", "de_mirage.tri"));
        var sim = simOverride ?? new FastSim(bvh);
        var data = JsonDocument.Parse(File.ReadAllText(Path.Combine(repo, "tests", "data", "realthrows_de_mirage.json"))).RootElement;
        var errs = new List<float>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int runs = 0;
        foreach (var e in data.EnumerateArray())
        {
            Vector3 V(string k) { var a = e.GetProperty(k); return new(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle()); }
            var start = V("start"); var vel = V("vel"); var landed = V("landed");
            var path = new List<Vector3>();
            var r = sim.Run(NadeType.Smoke, start, vel, verbose ? path : null);
            runs++;
            float err = Vector3.Distance(r.Position, landed);
            errs.Add(err);
            if (verbose)
            {
                string pathCmp = "";
                if (e.TryGetProperty("path", out var pth))
                    foreach (var pp in pth.EnumerateObject())
                    {
                        int tk = int.Parse(pp.Name);
                        var real = new Vector3(pp.Value[0].GetSingle(), pp.Value[1].GetSingle(), pp.Value[2].GetSingle());
                        // real path index tk = ticks after the first tracked tick; sim path[0] is after 1 tick
                        int si = Math.Clamp(tk + 1, 0, path.Count - 1);
                        if (path.Count > 0) pathCmp += $" t{tk}:{Vector3.Distance(path[si], real):0.0}";
                    }
                Console.WriteLine($"{err,7:0.0} u  bounces {r.Bounces,2}  t {r.Time,5:0.00}s  sim ({r.Position.X:0} {r.Position.Y:0} {r.Position.Z:0}) real ({landed.X:0} {landed.Y:0} {landed.Z:0}) |{pathCmp}");
            }
        }
        // speed
        sw.Restart();
        int reps = verbose ? 20 : 0;
        for (int k = 0; k < reps; k++)
            foreach (var e in data.EnumerateArray())
            {
                Vector3 V(string key) { var a = e.GetProperty(key); return new(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle()); }
                sim.Run(NadeType.Smoke, V("start"), V("vel"));
            }
        double us = reps == 0 ? 0 : sw.Elapsed.TotalMilliseconds * 1000 / (reps * runs);
        errs.Sort();
        return (errs.Count, errs[errs.Count / 2], errs[(int)(errs.Count * 0.9)], errs.Count(x => x <= 24), us);
    }
}

static class DivergeLab
{
    /// <summary>Per throw: first tick where FastSim and the engine path differ by more than 1 u, with context.</summary>
    public static void Run(string repo, string outFile, FastSim? simOverride = null, bool quiet = false)
    {
        var bvh = Bvh.Load(Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repo, "mapdata", "de_mirage.tri"));
        var sim = simOverride ?? new FastSim(bvh);
        var data = JsonDocument.Parse(File.ReadAllText(outFile)).RootElement;
        var land = new List<float>();
        foreach (var e in data.EnumerateArray())
        {
            Vector3 A(JsonElement a) => new(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle());
            var start = A(e.GetProperty("Start")); var vel = A(e.GetProperty("Vel"));
            var eng = e.GetProperty("Path").EnumerateArray().Select(A).ToList();
            // engine path: skip the ticks before it moved, then eng[k] = position k+1 ticks after launch
            int s0 = eng.FindIndex(p => Vector3.Distance(p, start) > 0.01f);
            if (s0 < 0) continue;
            var engMoving = eng.Skip(s0).ToList();
            var path = new List<Vector3>();
            var r = sim.Run(NadeType.Smoke, start, vel, path);
            var engLand = A(e.GetProperty("Landed"));
            land.Add(Vector3.Distance(r.Position, engLand));
            if (quiet) continue;
            int div = -1;
            for (int k = 0; k < Math.Min(path.Count, engMoving.Count); k++)
                if (Vector3.Distance(path[k], engMoving[k]) > 1f) { div = k; break; }
            Console.WriteLine($"landing off {land[^1],6:0.0} u (engine {engMoving.Count} ticks, sim {path.Count}) first divergence at tick {div}");
            if (div >= 0)
                for (int k = Math.Max(0, div - 2); k < Math.Min(div + 3, Math.Min(path.Count, engMoving.Count)); k++)
                {
                    var ev = k > 0 ? (engMoving[k] - engMoving[k - 1]) * 64f : vel;
                    var sv = k > 0 ? (path[k] - path[k - 1]) * 64f : vel;
                    Console.WriteLine($"    t{k}: engine ({engMoving[k].X:0.00} {engMoving[k].Y:0.00} {engMoving[k].Z:0.00}) v~({ev.X:0} {ev.Y:0} {ev.Z:0})   sim ({path[k].X:0.00} {path[k].Y:0.00} {path[k].Z:0.00}) v~({sv.X:0} {sv.Y:0} {sv.Z:0})");
                }
        }
        land.Sort();
        Console.WriteLine($"landing vs engine: median {land[land.Count / 2]:0.0} u, within 24 u: {land.Count(x => x <= 24)}/{land.Count}, exact (<1 u): {land.Count(x => x < 1)}");
    }
}
