using System.Numerics;
using UtilityFinder;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Search;
using UtilityFinder.Sim;
using UtilityFinder.Util;

/// <summary>
/// fastsim setup &lt;session.json&gt; &lt;map&gt; [corners|spawns|all|open]: the fast half of the search for a saved setup, without the game.
/// UF_NEAR="x y z pitch yaw": what was found closest to a throw made by hand (the place where its run or throw starts).
/// </summary>
static class ScreenLab
{
    public static void Run(string repo, string file, string map, string which)
    {
        string M(string ext) => Path.Combine(repo, "mapdata", map + ext);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var nade = Bvh.Load(M(".tri")); var player = Bvh.Load(M(".player.tri")); var sight = Bvh.Load(M(".sight.tri"));
        var s = System.Text.Json.JsonSerializer.Deserialize<MapSession>(File.ReadAllText(file))!.Current;
        var cfg = new UtilityFinderConfig();
        if (Environment.GetEnvironmentVariable("UF_TECH") is { } t) { cfg.Techniques = t.Split(',').Select(Enum.Parse<Technique>).ToList(); cfg.CrouchJumpThrows = cfg.CrouchThrows = cfg.WalkThrows = cfg.RunThrows = false; }
        if (Environment.GetEnvironmentVariable("UF_NOSTEP") is not null) cfg.SideSteps = false;
        var starts = s.ClosedAreas.SelectMany(a => a.Corners).Concat(s.Spawns.Select(p => p.At)).Select(c => c.V3()).ToList();
        var reach = new Reach(player, Reach.Starts(NavGraph.Load(M(".nav.json")), []), starts);
        var spots = s.Spawns.Select(p => new Spot(p.At.V3(), SpotKind.Spawn) { MarkNote = p.Name }).ToList();
        foreach (var a in s.ClosedAreas) spots.AddRange(SpotFinder.FindEnough(player, a.Corners.Select(c => c.V3()).ToList(), cfg.GridStep / 2f, cfg.MaxSpots, reach: reach));
        var corners = spots.Where(x => x.Kind is SpotKind.Corner or SpotKind.Spawn).ToList();
        Console.WriteLine($"{spots.Count} spots: {string.Join(", ", spots.GroupBy(x => x.Kind).Select(g => $"{g.Count()} {g.Key}"))}; corners " + string.Join(" ", corners.Take(30).Select(c => FormattableString.Invariant($"({c.Feet.X:0.0} {c.Feet.Y:0.0} {c.Feet.Z:0.0})"))));
        spots = which switch
        {
            "corners" => spots.Where(x => x.Kind == SpotKind.Corner).ToList(), "spawns" => spots.Where(x => x.Kind == SpotKind.Spawn).ToList(),
            "open" => spots.Where(x => x.Kind == SpotKind.Free).ToList(), "walls" => spots.Where(x => x.Kind != SpotKind.Free).ToList(), _ => spots,
        };
        var shape = TargetShape.Of(s, s.Radius > 0 ? s.Radius : cfg.RadiusSmoke, player)!;
        var min = starts.Aggregate(Vector3.Min) - new Vector3(2000); var max = starts.Aggregate(Vector3.Max) + new Vector3(2000);
        var details = new DetailFinder(MapLook.Load(M(".look"), min, max));
        var fate = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        var screen = new RefScreen(nade, new MapFeatures(sight), new ThrowModel(), cfg, player, sight, details) { Trace = w => fate.AddOrUpdate(w, 1, (_, n) => n + 1), StepFrom = corners, Goals = shape.Goals.Count > 1 ? shape.Goals : null };
        Console.WriteLine($"{clock.Elapsed.TotalSeconds:0.0} s: {spots.Count} spots to throw from");
        var hits = screen.Run(spots, s.Nade, shape.Center, shape.Contains, shape.Radius, () => false);
        Console.WriteLine($"{clock.Elapsed.TotalSeconds:0.0} s: {screen.Thrown} throws, {hits.Count} land, {screen.StepHits} after a side-step");
        Console.WriteLine($"{screen.Places} places to step to, {screen.Known.Count()} landing throws known"); if (Environment.GetEnvironmentVariable("UF_RAW") is not null) foreach (var k in screen.Known.Order()) Console.WriteLine("   " + k);
        Console.WriteLine("side-steps tried: " + string.Join(", ", fate.OrderByDescending(f => f.Value).Select(f => $"{f.Value}x {f.Key}")));
        Vector3? near = null; float np = 0, ny = 0;
        if (Environment.GetEnvironmentVariable("UF_NEAR") is { } n && n.Split(' ').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray() is var f) { near = new(f[0], f[1], f[2]); (np, ny) = (f[3], f[4]); }
        float Off(RefScreen.Candidate h) => MathUtil.AngleBetween(MathUtil.Forward(h.Spec.Pitch, h.Spec.Yaw), MathUtil.Forward(np, ny));
        string Say(RefScreen.Candidate h) => FormattableString.Invariant($"  score {h.Score:0} robust {h.Robust:0.00} {h.Spot.Kind} {h.Spot.MarkNote} ({h.Spot.Feet.X:0.0} {h.Spot.Feet.Y:0.0}) {h.Spec.Tech} {h.Spec.Click} {h.Spec.Pitch:0.00} {h.Spec.Yaw:0.00}")
            + (h.Step is { } st ? FormattableString.Invariant($", step {(st.Left > 0 ? "left" : "right")} {MathF.Abs(st.Left):0.0} to ({st.Start.X:0.0} {st.Start.Y:0.0}) until {st.Cue.Note}") : "") + (h.Release is { } c ? FormattableString.Invariant($", release {c.Dist:0.0} ({screen.Room(new FastSim(nade), s.Nade, h.Spec, h.Start, c.Dist, shape.Contains).Ms:0} ms room) at {c.Note}") : "") + $" | {h.Ref.Note}";
        void Closest(string what, List<RefScreen.Candidate> list)
        {
            if (near is not { } at) return;
            Console.WriteLine($"{what}, closest to the throw:");
            foreach (var h in list.OrderBy(h => Vector3.Distance(h.Start, at) + 8 * Off(h)).Take(8)) Console.WriteLine(FormattableString.Invariant($"  {Vector3.Distance(h.Start, at):0.0} u, {Off(h):0.00}°") + Say(h));
        }
        Closest("landing", hits);
        var done = screen.UseDetails(hits, s.Nade, shape.Center, shape.Contains, () => false);
        Console.WriteLine($"{clock.Elapsed.TotalSeconds:0.0} s: {done.Count} after the details, {done.Count(h => h.Step is not null)} with a side-step");
        Closest("with details", done);
        Console.WriteLine("best side-steps:"); foreach (var h in done.Where(h => h.Step is not null).OrderByDescending(h => h.Score).Take(10)) Console.WriteLine(Say(h));
        Console.WriteLine("best others:"); foreach (var h in done.Where(h => h.Step is null).OrderByDescending(h => h.Score).Take(10)) Console.WriteLine(Say(h));
    }
}
