using System.Numerics;
using UtilityFinder;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Search;

/// <summary>fastsim spotmap &lt;session.json&gt; &lt;out.ppm&gt; &lt;wall step&gt;: the throw area from above, what stops a player at which height, and the spots.</summary>
static class SpotMap
{
    public static void Run(string repo, string file, string outFile, float step, string map = "de_dust2")
    {
        string M(string ext) => Path.Combine(repo, "mapdata", map + ext);
        var player = Bvh.Load(M(".player.tri"));
        var s = System.Text.Json.JsonSerializer.Deserialize<MapSession>(File.ReadAllText(file))!.Current;
        var corners = s.ClosedAreas.First().Corners.Select(c => c.V3()).ToList();
        var reach = new Reach(player, Reach.Starts(NavGraph.Load(M(".nav.json")), []), corners);
        var spots = SpotFinder.Find(player, corners, 16, 100000, step, reach).Where(x => x.Kind != SpotKind.Free).ToList();
        float x0 = corners.Min(c => c.X) - 80, x1 = corners.Max(c => c.X) + 80, y0 = corners.Min(c => c.Y) - 80, y1 = corners.Max(c => c.Y) + 80;
        int w = (int)((x1 - x0) / 1.5f), h = (int)((y1 - y0) / 1.5f);
        var px = new byte[w * h * 3];
        void Set(int x, int y, byte r, byte g, byte b) { if (x < 0 || y < 0 || x >= w || y >= h) return; int i = ((h - 1 - y) * w + x) * 3; px[i] = r; px[i + 1] = g; px[i + 2] = b; }
        Parallel.For(0, h, j =>
        {
            for (int i = 0; i < w; i++)
            {
                var p = new Vector3(x0 + i * 1.5f, y0 + j * 1.5f, 0);
                var z = reach.Levels(p.X, p.Y, 400).Select(v => (float?)v).Min();
                float f = z ?? 0;
                // something solid at this height over the floor within 2 u
                bool At(float hh) => new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY }.Any(d => player.Raycast(p with { Z = f + hh } - d * 2f, d, 4f) is not null);
                bool lo = At(SpotFinder.StepHeight + 0.25f), mid = At(40), hi = At(62);
                var (r, g, b) = z is null ? (20, 20, 24) : (70, 70, 78);
                if (lo && mid && hi) (r, g, b) = (230, 230, 230);
                else if (lo && mid) (r, g, b) = (255, 170, 40);
                else if (lo) (r, g, b) = (255, 90, 40);
                else if (mid || hi) (r, g, b) = (90, 120, 255);
                Set(i, j, (byte)r, (byte)g, (byte)b);
            }
        });
        for (int k = 0; k < corners.Count; k++)
            for (float t = 0; t < 1; t += 0.001f) { var q = Vector3.Lerp(corners[k], corners[(k + 1) % corners.Count], t); Set((int)((q.X - x0) / 1.5f), (int)((q.Y - y0) / 1.5f), 0, 200, 255); }
        foreach (var sp in spots)
            for (int a = -2; a <= 2; a++) for (int b = -2; b <= 2; b++)
                Set((int)((sp.Feet.X - x0) / 1.5f) + a, (int)((sp.Feet.Y - y0) / 1.5f) + b, sp.Kind == SpotKind.Corner ? (byte)255 : (byte)40, sp.Kind == SpotKind.Corner ? (byte)0 : (byte)230, sp.Kind == SpotKind.Corner ? (byte)200 : (byte)80);
        using var fo = File.Create(outFile);
        fo.Write(System.Text.Encoding.ASCII.GetBytes($"P6 {w} {h} 255\n")); fo.Write(px);
        Console.WriteLine($"{spots.Count} spots ({string.Join(", ", spots.GroupBy(x => x.Kind).Select(g => $"{g.Count()} {g.Key}"))}); x {x0:0}..{x1:0} y {y0:0}..{y1:0}, {w}x{h}");
    }
}
