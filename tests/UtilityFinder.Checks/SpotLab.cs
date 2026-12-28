using System.Numerics;
using UtilityFinder;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Search;
using UtilityFinder.Sim;

/// <summary>
/// fastsim spots &lt;session.json&gt; &lt;wall step&gt; [min y] [margin outside the outline]: the corner and wall spots in the throw areas, and which
/// of them have an aim that lands in the target. Tells whether walls are missing, or searched without finding anything.
/// </summary>
static class SpotLab
{
    public static void Run(string repo, string file, float step, float minY, float margin = 0, string map = "de_dust2")
    {
        string M(string ext) => Path.Combine(repo, "mapdata", map + ext);
        var nade = Bvh.Load(M(".tri")); var player = Bvh.Load(M(".player.tri")); var sight = Bvh.Load(M(".sight.tri"));
        var ses = System.Text.Json.JsonSerializer.Deserialize<MapSession>(File.ReadAllText(file))!;
        var s = ses.Current;
        var corners = s.ClosedAreas.First().Corners.Select(c => c.V3()).ToList();
        var reach = new Reach(player, Reach.Starts(NavGraph.Load(M(".nav.json")), []), corners);
        var cfg = new UtilityFinderConfig();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var spots = SpotFinder.Find(player, corners, cfg.GridStep / 2f, 100000, step, reach, margin).Where(x => x.Kind != SpotKind.Free && x.Feet.Y >= minY).ToList();
        Console.WriteLine($"{spots.Count} spots at {step} u ({string.Join(", ", spots.GroupBy(x => x.Kind).Select(g => $"{g.Count()} {g.Key}"))}), {sw.Elapsed.TotalSeconds:0.0} s");
        var target = s.Target!.Value.V3();
        var shape = TargetShape.Of(s, s.Radius, player)!;
        var screen = new RefScreen(nade, new MapFeatures(sight), new ThrowModel(), cfg, player, sight)
        { Inside = p => margin > 0 || UtilityFinder.Util.MathUtil.PointInPolygon(new Vector2(p.X, p.Y), corners.Select(c => new Vector2(c.X, c.Y)).ToList()) && reach.CanStand(p) };
        sw.Restart();
        var hits = screen.Run(spots, s.Nade, target, shape.Contains, s.Radius, () => false);
        Console.WriteLine($"{hits.Count} hits, {sw.Elapsed.TotalSeconds:0} s");
        foreach (var sp in spots.OrderByDescending(x => x.Feet.Y))
        {
            var mine = hits.Where(h => h.Spot.Feet == sp.Feet).ToList();
            var best = mine.MaxBy(h => h.Score);
            Console.WriteLine(FormattableString.Invariant($"{sp.Kind,-8}{sp.Feet.X,6:0}{sp.Feet.Y,7:0}{sp.Feet.Z,5:0}  wall ({sp.WallA.X:0},{sp.WallA.Y:0})  hits {mine.Count,3}  robust {mine.Select(h => h.Robust).DefaultIfEmpty(0).Max():0.00}  {string.Join("/", mine.Select(h => h.Spec.Tech).Distinct())}  {best?.Ref.Note}"));
        }
    }
}
