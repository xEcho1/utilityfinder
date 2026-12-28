using System.Numerics;
using UtilityFinder;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Search;
using UtilityFinder.Sim;
using UtilityFinder.Util;

/// <summary>fastsim aimwhy &lt;session.json&gt; x y z pitch yaw [technique]: why a thrown lineup is or isn't in the results: the spots near it, and the aims found from that very spot.</summary>
static class AimWhy
{
    public static void Run(string repo, string file, Vector3 feet, float pitch, float yaw, string tech, string map = "de_dust2")
    {
        string M(string ext) => Path.Combine(repo, "mapdata", map + ext);
        var nade = Bvh.Load(M(".tri")); var player = Bvh.Load(M(".player.tri")); var sight = Bvh.Load(M(".sight.tri"));
        var s = System.Text.Json.JsonSerializer.Deserialize<MapSession>(File.ReadAllText(file))!.Current;
        var corners = s.ClosedAreas.First().Corners.Select(c => c.V3()).ToList();
        var reach = new Reach(player, Reach.Starts(NavGraph.Load(M(".nav.json")), []), corners);
        var cfg = new UtilityFinderConfig();
        Console.WriteLine($"inside the area: {MathUtil.PointInPolygon(new Vector2(feet.X, feet.Y), corners.Select(c => new Vector2(c.X, c.Y)).ToList())}; a player gets there: {reach.CanStand(feet)}");
        var spots = SpotFinder.FindEnough(player, corners, cfg.GridStep, cfg.MaxSpots, reach: reach).Where(x => x.Kind != SpotKind.Free).ToList();
        Console.WriteLine($"{spots.Count} spots as searched; near it: " + string.Join("  ", spots.Where(q => MathUtil.Horizontal(q.Feet - feet) < 60).OrderBy(q => MathUtil.Horizontal(q.Feet - feet)).Select(q => FormattableString.Invariant($"{q.Kind} ({q.Feet.X:0.00} {q.Feet.Y:0.00} {q.Feet.Z:0.00})"))));
        var spot = spots.Where(q => MathUtil.Horizontal(q.Feet - feet) < 1f).Select(q => (Spot?)q).FirstOrDefault() ?? new Spot(feet with { Z = SpotFinder.StandZ(player, feet) ?? feet.Z }, SpotKind.Corner, -Vector3.UnitX, Vector3.UnitY);
        var target = s.Target!.Value.V3();
        var shape = TargetShape.Of(s, s.Radius, player)!;
        var details = new DetailFinder(MapLook.Load(Environment.GetEnvironmentVariable("UF_LOOK") ?? M(".look"), feet - new Vector3(2500), feet + new Vector3(2500)));
        var screen = new RefScreen(nade, new MapFeatures(sight), new ThrowModel(), cfg, player, sight, details);
        if (Environment.GetEnvironmentVariable("UF_VIEW") is not null)
        {
            // what is drawn around the crosshair, 0.1° per sign: . sky, # collision mesh, letters: drawn things without collision by distance
            var eye = screen.AimEye(new(spot, default!, default!, 0, 0, 0));
            for (float dp = -2f; dp <= 2.01f; dp += 0.1f)
            {
                var line = new System.Text.StringBuilder();
                for (float dy = 4f; dy >= -4f; dy -= 0.1f)
                {
                    var dir = MathUtil.Forward(pitch + dp, yaw + dy);
                    char c = sight.Raycast(eye, dir, 8000) is not null ? '#' : details.See(eye, dir, 8000, out float d, out _) ? (char)('a' + Math.Min(25, (int)(d / 200))) : '.';
                    line.Append(MathF.Abs(dp) < 0.05f && MathF.Abs(dy) < 0.05f ? '+' : c);
                }
                Console.WriteLine(line);
            }
        }
        var hits = screen.Run([spot], s.Nade, target, shape.Contains, s.Radius, () => false);
        var eyeG = screen.AimEye(new(spot, default!, default!, 0, 0, 0));
        Vector3 Win(float a, float w, float t) { var (sn, cs) = MathF.SinCos(a); return eyeG + MathUtil.Forward(pitch + cs * 0.2f, yaw + sn * 0.6f) * 400; }
        foreach (var g in details.Guides(eyeG, pitch, yaw, Enumerable.Range(0, 24).Select(i => Win(i * MathF.PI / 12, 1, -2)).ToList()))
            Console.WriteLine(FormattableString.Invariant($"  line at the thrown aim: {g.Note} quality {g.Quality:0.00} at {g.Point:0}"));
        foreach (var h in screen.UseDetails(hits, s.Nade, target, shape.Contains, () => false).OrderByDescending(h => h.Score).Take(24))
            Console.WriteLine(FormattableString.Invariant($"  aimed: {MathUtil.AngleBetween(MathUtil.Forward(h.Spec.Pitch, h.Spec.Yaw), MathUtil.Forward(pitch, yaw)),5:0.00}° off  {h.Spec.Tech} {h.Spec.Pitch:0.00} {h.Spec.Yaw:0.00}  score {h.Score:0} robust {h.Robust:0.00}  {(h.Crouch ? "crouched: " : "")}{h.Ref.Note}"));
        var eyeA = tech.Contains("Crouch") ? feet with { Z = spot.Feet.Z + 46f - screen.Lowered(spot.Feet) } : eyeG;
        if (Environment.GetEnvironmentVariable("UF_COLS") is { } cols)
        {
            // UF_COLS="pixel step top bottom": brightness by bearing (left to right) and height (0.5°), seen with samples so many degrees wide
            var a = cols.Split(' ').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var lk = MapLook.Load(Environment.GetEnvironmentVariable("UF_LOOK") ?? M(".look"), feet - new Vector3(2500), feet + new Vector3(2500));
            Console.WriteLine("COLS   " + string.Join(" ", Enumerable.Range(-15, 31).Select(i => FormattableString.Invariant($"{yaw - i * a[1],5:0.00}"))));
            for (float p = a[2]; p < a[3]; p += 0.5f)
                Console.WriteLine(FormattableString.Invariant($"COLS {p,6:0.0}") + string.Join(" ", Enumerable.Range(-15, 31).Select(i =>
                {
                    float sum = 0;
                    for (int k = 0; k < 8; k++) if (lk.See(eyeG, MathUtil.Forward(p + k * 0.0625f, yaw - i * a[1]), 6000, a[0] * MathUtil.Deg, out var col, out _, out _, out _)) sum += (col.X + col.Y + col.Z) / 3;
                    return FormattableString.Invariant($"{sum / 8 * 255,5:0.0}");
                })));
        }
        if (Environment.GetEnvironmentVariable("UF_TICKS") is not null)
            foreach (var m in details.AtTicks(eyeA, pitch, yaw, 0.4f, 0.4f))
                Console.WriteLine(FormattableString.Invariant($"TICK {m.Note} q{m.Quality:0.00} alike {details.Lookalikes(eyeA, m.Point)} {(m.Also is null ? "one way" : "both")} {m.Point:0}"));
        if (Environment.GetEnvironmentVariable("UF_AT") is { } spec)
            foreach (var one in spec.Split(';'))
            {
                // UF_AT="pitch yaw;...": what there is to see in these directions, and how many places near look the same
                var a = one.Split(' ').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                var ring = Enumerable.Range(0, 16).Select(i => MathF.SinCos(i * MathF.PI / 8)).Select(q => eyeA + MathUtil.Forward(a[0] + q.Cos * 0.5f, a[1] + q.Sin * 0.6f) * 400).ToList();
                foreach (var (what, list) in new[] { ("texture", details.InAimWindow(eyeA, a[0], a[1], ring)), ("outline", details.OutlineCorners(eyeA, a[0], a[1], 0.5f, 4)) })
                    foreach (var d in list)
                    {
                        var (dp, dy) = MathUtil.Angles(d.Point - eyeA);
                        Console.WriteLine(FormattableString.Invariant($"AT {one} {what}: {dp:0.00} {dy:0.00} q{d.Quality:0.00} alike {details.Lookalikes(eyeA, d.Point)} {d.Note} {d.Point:0}"));
                    }
            }
        foreach (float off in new[] { 0f, 0.8f, -0.8f })
            Console.WriteLine($"  upright lines near yaw {yaw + off:0.00}: " + string.Join("  ", details.Uprights(eyeG, pitch, yaw + off, 0.8f, 12).Select(m => FormattableString.Invariant($"{MathUtil.Angles(m.Point - eyeG).yaw:0.00} q{m.Quality:0.00} at {m.Degrees:0}° {m.Point:0}"))));
        Console.WriteLine($"{hits.Count} aims land from {spot.Kind} {spot.Feet}; the closest to the thrown one:");
        float Off(RefScreen.Candidate h) => MathUtil.AngleBetween(MathUtil.Forward(h.Spec.Pitch, h.Spec.Yaw), MathUtil.Forward(pitch, yaw));
        foreach (var h in hits.OrderBy(Off).Take(12).Concat(hits.OrderByDescending(h => h.Score).Take(12)))
            Console.WriteLine(FormattableString.Invariant($"  {Off(h),5:0.00}° off  {h.Spec.Tech} {h.Spec.Click} {h.Spec.Pitch:0.00} {h.Spec.Yaw:0.00}  score {h.Score:0} robust {h.Robust:0.00} miss {h.Miss:0}  {(h.Crouch ? "crouched: " : "")}{h.Ref.Note}"));
        var all = AimRefFinder.Find(new MapFeatures(sight), sight, screen.AimEye(new(spot, default!, default!, 0, 0, 0)), new AimCone(yaw, 8, pitch - 8, pitch + 8), 400);
        Console.WriteLine("collision-mesh references within 1.5°: " + string.Join("; ", all.Select(a => (a, o: MathUtil.AngleBetween(MathUtil.Forward(a.Pitch, a.Yaw), MathUtil.Forward(pitch, yaw)))).Where(a => a.o < 1.5f).OrderBy(a => a.o).Take(8).Select(a => FormattableString.Invariant($"{a.o:0.00}° {a.a.Note}"))));
    }
}
