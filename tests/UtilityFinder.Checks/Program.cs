using UtilityFinder.Render;
// Self-checks for the parts of UtilityFinder that don't need a running CS2 server.
// Run: dotnet run --project tests/UtilityFinder.Checks
using System.Numerics;
using UtilityFinder;
using UtilityFinder.Export;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Search;
using UtilityFinder.Sim;
using UtilityFinder.UI;
using UtilityFinder.Util;

int failed = 0, passed = 0;
void Check(string name, bool ok, string detail = "")
{
    if (ok) passed++; else failed++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail.Length > 0 ? "  — " + detail : "")}");
}

// "part a" and "part b" together are all checks, in half the time when run side by side (the quick ones are in both)
bool Part(string p) => args is not ["part", var only] || only == p;

// the pictures as friends on the internet need them on the web (setting IconUrl): icons-web <folder>
if (args.Length > 1 && args[0] == "icons-web")
{
    using var iconsOut = new IconServer(_ => { }, 0);
    Directory.CreateDirectory(args[1]);
    foreach (var pic in iconsOut.WebFiles) File.WriteAllBytes(Path.Combine(args[1], pic.File + ".png"), pic.Body);
    return 0;
}
if (args.Length > 0 && args[0] == "fastsim")
{
    var repoDir = AppContext.BaseDirectory;
    while (repoDir is not null && !File.Exists(Path.Combine(repoDir, "UtilityFinder.sln"))) repoDir = Path.GetDirectoryName(repoDir);
    static (Bvh player, Bvh sight) Companions(Bvh grenade)
    {
        var tri = Environment.GetEnvironmentVariable("UF_TRI");
        Bvh Load(string ext) => tri is not null && File.Exists(Path.ChangeExtension(tri, ext)) ? Bvh.Load(Path.ChangeExtension(tri, ext)) : grenade;
        return (Load(".player.tri"), Load(".sight.tri"));
    }
    if (args.Length > 2 && args[1] == "corners")
    {
        // where the numbers of a session's throw area corners go: is something above or around them?
        var sightP = Bvh.Load(Path.Combine(repoDir!, "mapdata", "de_dust2.sight.tri"));
        var gP = Bvh.Load(Path.Combine(repoDir!, "mapdata", "de_dust2.tri"));
        var sesP = System.Text.Json.JsonSerializer.Deserialize<MapSession>(File.ReadAllText(args[2]))!;
        UtilityFinder.Render.Ray rs = (o, d, m) => sightP.Raycast(o, d, m);
        UtilityFinder.Render.Ray rg = (o, d, m) => gP.Raycast(o, d, m);
        int k = 0;
        foreach (var c in sesP.Current.Areas.SelectMany(ar => ar.Corners))
        {
            var p = (Vector3)c;
            string Around(UtilityFinder.Render.Ray r, float z) => string.Join(" ", Enumerable.Range(0, 8).Select(i => r(p + new Vector3(0, 0, z), new Vector3(MathF.Cos(i * MathF.PI / 4), MathF.Sin(i * MathF.PI / 4), 0), 99f) is { } d ? $"{d:0}" : "-"));
            Console.WriteLine(FormattableString.Invariant($"#{++k} {p.X:0} {p.Y:0} {p.Z:0}  up sight {rs(p + new Vector3(0, 0, 2), Vector3.UnitZ, 300)?.ToString("0") ?? "-"} nade {rg(p + new Vector3(0, 0, 2), Vector3.UnitZ, 300)?.ToString("0") ?? "-"} | sight@10: {Around(rs, 10)} | nade@10: {Around(rg, 10)} | sight@40: {Around(rs, 40)}"));
        }
        return 0;
    }
    if (args.Length > 4 && args[1] == "spotmap")
    {
        SpotMap.Run(repoDir!, args[2], args[3], float.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture));
        return 0;
    }
    if (args.Length > 5 && args[1] == "aimwhy")
    {
        // aimwhy <session.json> x y z pitch yaw [technique]: the spots listed near a thrown lineup, and the aims the search finds from that very spot
        float N(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        AimWhy.Run(repoDir!, args[2], new(N(3), N(4), N(5)), N(6), N(7), args.Length > 8 ? args[8] : "JumpThrow");
        return 0;
    }
    if (args.Length > 8 && args[1] == "path")
    {
        float N(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        PathLab.Run(repoDir!, args[2], Enumerable.Range(0, (args.Length - 3) / 3).Select(k => new Vector3(N(3 + 3 * k), N(4 + 3 * k), N(5 + 3 * k))).ToList());
        return 0;
    }
    if (args.Length > 9 && args[1] == "shotfit")
    {
        float N(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        ShotFit.Run(args[2], args[3], new(N(4), N(5), N(6)), N(7), N(8), args[9], args.Skip(10));
        return 0;
    }
    if (args.Length > 8 && args[1] == "view")
    {
        float N(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        ViewShot.Run(args[2], new(N(3), N(4), N(5)), N(6), N(7), args[8], args.Skip(9));
        return 0;
    }
    if (args.Length > 4 && args[1] == "numberwhy")
    {
        float N(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        NumberWhy.Run(repoDir!, new(N(2), N(3), N(4)), args.Length > 5 ? N(5) : 400f);
        return 0;
    }
    if (args.Length > 6 && args[1] == "spotwhy")
    {
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        SpotWhy.Run(repoDir!, new Vector3(F(2), F(3), F(4)), new Vector3(F(5), F(6), 0));
        return 0;
    }
    if (args.Length > 3 && args[1] == "spots")
    {
        SpotLab.Run(repoDir!, args[2], float.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture), args.Length > 4 ? float.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture) : float.MinValue,
            args.Length > 5 ? float.Parse(args[5], System.Globalization.CultureInfo.InvariantCulture) : 0);
        return 0;
    }
    if (args.Length > 2 && args[1] == "diverge")
    {
        DivergeLab.Run(repoDir!, args[2]);
        return 0;
    }
    if (args.Length > 6 && args[1] == "refs")
    {
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var bvhR = Bvh.Load((Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repoDir!, "mapdata", "de_mirage.tri")));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var feats = new MapFeatures(bvhR);
        Console.WriteLine($"features: {feats.Edges.Count} edges ({feats.Edges.Count(e => e.Open)} open) from {bvhR.TriangleCount} triangles in {sw.ElapsedMilliseconds} ms");
        var eye = new Vector3(F(2), F(3), F(4) + 64f);
        float pitch0 = F(5), yaw0 = F(6);
        sw.Restart();
        var refs = AimRefFinder.Find(feats, bvhR, eye, new AimCone(yaw0, 75f, -85f, 20f), 100000);
        Console.WriteLine($"{refs.Count} references in the cone in {sw.ElapsedMilliseconds} ms: {refs.Count(r => r.Kind == RefKind.Corner)} corners, " +
                          $"{refs.Count(r => r.Kind == RefKind.Crossing)} crossings, {refs.Count(r => r.Kind == RefKind.Intersection)} intersections");
        foreach (var r in refs.OrderBy(r => MathF.Sqrt((r.Pitch - pitch0) * (r.Pitch - pitch0) + (r.Yaw - yaw0) * (r.Yaw - yaw0))).Take(15))
            Console.WriteLine(FormattableString.Invariant($"  pitch {r.Pitch,7:0.00} yaw {r.Yaw,8:0.00} (off {r.Pitch - pitch0,6:0.00} {r.Yaw - yaw0,6:0.00})  score {r.Score,3:0}  {r.Note}  at ({r.Point.X:0} {r.Point.Y:0} {r.Point.Z:0})"));
        return 0;
    }
    if (args.Length > 7 && args[1] == "along")
    {
        // along <file.look> eye x y z, pitch, yaw: corners on the lines of the full-screen crosshair
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var eyeA = new Vector3(F(3), F(4), F(5));
        var finder = new DetailFinder(MapLook.Load(args[2], eyeA - new Vector3(2500), eyeA + new Vector3(2500)));
        foreach (bool level in new[] { true, false })
            foreach (var m in finder.AlongLine(eyeA, F(6), F(7), level, args.Length > 8 ? F(8) : 0.4f, 12))
                Console.WriteLine(FormattableString.Invariant($"{(level ? "level" : "upright"),-8}{m.Degrees,7:0.0} deg  q {m.Quality:0.00}  {m.Point.X:0.00} {m.Point.Y:0.00} {m.Point.Z:0.00}"));
        foreach (var m in finder.AtTicks(eyeA, F(6), F(7), 0.4f, 0.4f))
            Console.WriteLine(FormattableString.Invariant($"{m.Note,-30} q {m.Quality:0.00}  off {m.On(new BigCrosshair.View(F(6), F(7))) / MathUtil.Deg:0.00}  {m.Point.X:0.00} {m.Point.Y:0.00} {m.Point.Z:0.00}"));
        return 0;
    }
    if (args.Length > 2 && args[1] == "mkreplay")
    {
        // feet x y, pitch, yaw, tech, click: the throws the engine disagreed with
        var bvhM2 = Bvh.Load((Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repoDir!, "mapdata", "de_mirage.tri")));
        var tm = new ThrowModel();
        var specs = new (float x, float y, float p, float yw, Technique t, Click c)[]
        {
            (858, -1114, -34.45f, -135.93f, Technique.JumpThrow, Click.Left),
            (810, -1162, -40.60f, -135.79f, Technique.JumpThrow, Click.Left),
            (874, -1098, -33.17f, -135.93f, Technique.JumpThrow, Click.Left),
            (1210, -986, -18.71f, -146.66f, Technique.JumpThrow, Click.Left),
            (1130, -1066, -39.88f, -146.27f, Technique.JumpThrow, Click.Left),
        };
        var items = new List<object>();
        foreach (var sp in specs)
        {
            float z = bvhM2.FloorBelow(new Vector3(sp.x, sp.y, -200), 200f)!.Value;
            var (q0, w0) = tm.Launch(new ThrowSpec(new Vector3(sp.x, sp.y, z), sp.p, sp.yw, sp.t, sp.c));
            items.Add(new { nade = "Smoke", start = new[] { q0.X, q0.Y, q0.Z }, vel = new[] { w0.X, w0.Y, w0.Z } });
        }
        File.WriteAllText(args[2], System.Text.Json.JsonSerializer.Serialize(items));
        Console.WriteLine($"wrote {items.Count} throws to {args[2]}");
        return 0;
    }
    if (args.Length > 9 && args[1] == "detail")
    {
        // detail <file.look> x y z(feet) pitch yaw aim|floor window(deg or u) out.ppm: the details found, marked on the zoomed view
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var st = new Vector3(F(3), F(4), F(5)); var ey = st + new Vector3(0, 0, 64);
        var lk = MapLook.Load(args[2], st - new Vector3(2500), st + new Vector3(2500));
        var finder = new DetailFinder(lk);
        bool floor = args[8] == "floor";
        float R = F(9);
        var win = Enumerable.Range(0, 16).Select(k => k * MathF.Tau / 16).Select(a => floor ? st + new Vector3(MathF.Cos(a), MathF.Sin(a), 0) * R
            : ey + MathUtil.Forward(F(6) + R * MathF.Sin(a), F(7) + R * MathF.Cos(a)) * 300f).ToList();
        var swD = System.Diagnostics.Stopwatch.StartNew();
        var det = floor ? finder.OnFloor(st, 64f, win) : finder.InAimWindow(ey, F(6), F(7), win);
        double msD = swD.Elapsed.TotalMilliseconds;
        foreach (var d in det) { var (pp, yy) = MathUtil.Angles(d.Point - ey); Console.WriteLine(FormattableString.Invariant($"  quality {d.Quality:0.00} {d.Note} at ({d.Point.X:0.0} {d.Point.Y:0.0} {d.Point.Z:0.0}) pitch {pp:0.00} yaw {yy:0.00}")); }
        swD.Restart();
        var lines = floor ? [] : finder.LinesCrossed(ey, F(6), F(7), 2f, 220f);
        Console.WriteLine($"{det.Count} details in {msD:0} ms; {lines.Count} lines crossed in {swD.Elapsed.TotalMilliseconds:0.0} ms: " + string.Join(", ", lines.Take(12).Select(l => l.Dist.ToString("0.0"))));
        int W = 720; var (pit, half) = floor ? (90f, R * 1.6f / 64f) : (F(6), MathF.Tan(R * 2.2f * MathF.PI / 180));
        var fL = floor ? -Vector3.UnitZ : MathUtil.Forward(pit, F(7)); var rL = new Vector3(MathF.Sin(F(7) * MathF.PI / 180), -MathF.Cos(F(7) * MathF.PI / 180), 0); var uL = Vector3.Cross(rL, fL);
        var img = new byte[W * W * 3];
        Parallel.For(0, W, y => { for (int x = 0; x < W; x++) {
            var dir = Vector3.Normalize(fL + rL * ((x + 0.5f) / W * 2 - 1) * half - uL * ((y + 0.5f) / W * 2 - 1) * half);
            var c = lk.See(ey, dir, 8000f, 2 * half / W, out var col, out _, out _, out _) ? col : new Vector3(0.55f, 0.75f, 0.95f);
            int o = (y * W + x) * 3; img[o] = (byte)(c.X * 255); img[o + 1] = (byte)(c.Y * 255); img[o + 2] = (byte)(c.Z * 255); } });
        void Dot(Vector3 p, int rad, byte r, byte g, byte b) { var q = p - ey; float z = Vector3.Dot(q, fL); int cx = (int)((Vector3.Dot(q, rL) / z / half + 1) / 2 * W), cy = (int)((1 - Vector3.Dot(q, uL) / z / half) / 2 * W);
            for (int a = 0; a < 720; a++) { int x = cx + (int)(rad * MathF.Cos(a * MathF.Tau / 720)), y = cy + (int)(rad * MathF.Sin(a * MathF.Tau / 720)); if (x >= 0 && y >= 0 && x < W && y < W) { int o = (y * W + x) * 3; img[o] = r; img[o + 1] = g; img[o + 2] = b; } } }
        foreach (var p in win) Dot(p, 3, 0, 200, 0);
        for (int i = det.Count - 1; i >= 0; i--) { for (int t = 0; t < 2; t++) Dot(det[i].Point, (i == 0 ? 16 : 10) + t, (byte)(i == 0 ? 0 : 255), (byte)(i == 0 ? 255 : 200), (byte)(i == 0 ? 255 : 0)); }
        using var fo = File.Create(args[10]);
        fo.Write(System.Text.Encoding.ASCII.GetBytes($"P6 {W} {W} 255\n")); fo.Write(img);
        return 0;
    }
    if (args.Length > 8 && args[1] == "lines")
    {
        // lines <file.look> x y z(feet) pitch yaw out-prefix [max]: each texture line crossed, drawn on the view at that release
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var st = new Vector3(F(3), F(4), F(5)); var ey0 = st + new Vector3(0, 0, 64);
        var lk = MapLook.Load(args[2], st - new Vector3(1500), st + new Vector3(1500));
        var lines = new DetailFinder(lk).LinesCrossed(ey0, F(6), F(7), 2f, args.Length > 9 ? F(9) : 48f);
        int W = 420, shot = 0; float half = MathF.Tan(2f * MathF.PI / 180);
        foreach (var l in lines.Take(4))
        {
            var ey = ey0 + MathUtil.Forward(0, F(7)) * l.Dist;
            Console.WriteLine(FormattableString.Invariant($"  {l.Dist:0.0} u: {l.Note}, {Vector3.Distance(l.Point, ey):0} u away"));
            var fL = MathUtil.Forward(F(6), F(7)); var rL = new Vector3(MathF.Sin(F(7) * MathF.PI / 180), -MathF.Cos(F(7) * MathF.PI / 180), 0); var uL = Vector3.Cross(rL, fL);
            var img = new byte[W * W * 3];
            Parallel.For(0, W, y => { for (int x = 0; x < W; x++) {
                var dir = Vector3.Normalize(fL + rL * ((x + 0.5f) / W * 2 - 1) * half - uL * ((y + 0.5f) / W * 2 - 1) * half);
                var c = lk.See(ey, dir, 8000f, 2 * half / W, out var col, out _, out _, out _) ? col : new Vector3(0.55f, 0.75f, 0.95f);
                int o = (y * W + x) * 3; img[o] = (byte)(c.X * 255); img[o + 1] = (byte)(c.Y * 255); img[o + 2] = (byte)(c.Z * 255); } });
            (float x, float y) Pr(Vector3 p) { var q = p - ey; float z = Vector3.Dot(q, fL); return ((Vector3.Dot(q, rL) / z / half + 1) / 2 * W, (1 - Vector3.Dot(q, uL) / z / half) / 2 * W); }
            var (ax, ay) = Pr(l.A); var (bx, by) = Pr(l.B);
            // dashed, so the line under it stays visible
            for (int t = 0; t <= 300; t++) { if (t / 20 % 2 == 1) continue; int x = (int)(ax + (bx - ax) * t / 300), y = (int)(ay + (by - ay) * t / 300); if (x >= 0 && y >= 0 && x < W && y < W) { int o = (y * W + x) * 3; img[o] = 255; img[o + 1] = 140; img[o + 2] = 0; } }
            for (int t = -8; t <= 8; t++) foreach (var (x, y) in new[] { (W / 2 + t, W / 2), (W / 2, W / 2 + t) }) { int o = (y * W + x) * 3; img[o] = 0; img[o + 1] = 255; img[o + 2] = 0; }
            using var fo = File.Create($"{args[8]}{shot++}.ppm");
            fo.Write(System.Text.Encoding.ASCII.GetBytes($"P6 {W} {W} 255\n")); fo.Write(img);
        }
        return 0;
    }
    if (args.Length > 4 && args[1] == "resultreplay")
    {
        // resultreplay <session.json> <throws.jsonl> <out.json>: the saved results, the last real throw, and the first
        // result thrown a hair differently (as a player would), as a list for the replay server
        var opt = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        var rs = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(args[2]))!["Results"]!.AsArray();
        var tmR = new ThrowModel(); var items = new List<object>();
        void AddR(Vector3 q, Vector3 w) => items.Add(new { nade = "Smoke", start = new[] { q.X, q.Y, q.Z }, vel = new[] { w.X, w.Y, w.Z } });
        Vector3 V3n(System.Text.Json.Nodes.JsonNode n) => new((float)n["X"]!, (float)n["Y"]!, (float)n["Z"]!);
        ThrowSpec SpecOf(System.Text.Json.Nodes.JsonNode r) => new(V3n(r["Feet"]!), (float)r["Pitch"]!, (float)r["Yaw"]!, Enum.Parse<Technique>((string)r["Tech"]!), Enum.Parse<Click>((string)r["Click"]!)) { Speed = (float?)r["MoveSpeed"] };
        foreach (var r in rs) { var (q, w) = tmR.Launch(SpecOf(r!)); AddR(q, w); }
        Console.WriteLine($"0..{items.Count - 1}: results; {items.Count}: the real throw; after that: result 0 at pitch/yaw offsets");
        var last = System.Text.Json.Nodes.JsonNode.Parse(File.ReadLines(args[3]).Last(l => l.Length > 5))!;
        AddR(V3n(last["ActualPos"]!), V3n(last["ActualVel"]!));
        var s0 = SpecOf(rs[0]!);
        foreach (float dp in new[] { -0.1f, -0.05f, -0.02f, -0.01f, 0f, 0.01f, 0.02f, 0.05f, 0.1f })
            foreach (float dy in new[] { -0.1f, -0.05f, 0f, 0.05f, 0.1f }) { var (q, w) = tmR.Launch(s0.WithAngles(s0.Pitch + dp, s0.Yaw + dy)); AddR(q, w); }
        File.WriteAllText(args[4], System.Text.Json.JsonSerializer.Serialize(items));
        Console.WriteLine($"{items.Count} throws");
        return 0;
    }
    if (args.Length > 3 && args[1] == "cmpreplay")
    {
        // cmpreplay <map.tri> <replay.out.json>: engine landings next to FastSim's
        var tb = Bvh.Load(args[2]); var errs = new List<float>();
        int i = 0;
        foreach (var r in System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(args[3]))!.AsArray())
        {
            Vector3 A(string k) => new((float)r![k]![0]!, (float)r[k]![1]!, (float)r[k]![2]!);
            var f = new FastSim(tb).Run(NadeType.Smoke, A("Start"), A("Vel"));
            float top = r!["Path"]!.AsArray().Max(p => (float)p![2]!);
            errs.Add(Vector3.Distance(f.Position, A("Landed")));
            Console.WriteLine(FormattableString.Invariant($"  {i++,3}: {errs[^1],7:0.0} u apart, engine ({A("Landed").X:0} {A("Landed").Y:0} {A("Landed").Z:0}) {(float)r["Flight"]!:0.0} s, sim ({f.Position.X:0} {f.Position.Y:0} {f.Position.Z:0}) {f.Time:0.0} s, highest {top:0}"));
        }
        errs.Sort();
        Console.WriteLine(FormattableString.Invariant($"{errs.Count} throws: median {errs[errs.Count / 2]:0.0} u, within 24 u: {errs.Count(e => e <= 24)}"));
        return 0;
    }
    if (args.Length > 4 && args[1] == "randreplay")
    {
        // randreplay <map.nav.json> <map.player.tri> <out.json>: 80 jumpthrows from all over the map, mostly steep
        var nv = NavGraph.Load(args[2]); var pb = Bvh.Load(args[3]); var rnd = new Random(5); var tmR = new ThrowModel(); var items = new List<object>();
        while (items.Count < 80)
        {
            var c = nv.Centers[rnd.Next(nv.Count)];
            if (pb.FloorBelow(c + new Vector3(0, 0, 18), 64f) is not { } z) continue;
            var feet = new Vector3(c.X, c.Y, z);
            if (!SpotFinder.Fits(pb, feet)) continue;
            var (q, w) = tmR.Launch(new ThrowSpec(feet, -35f - 50f * rnd.NextSingle(), rnd.NextSingle() * 360f - 180f, Technique.JumpThrow, Click.Left));
            items.Add(new { nade = "Smoke", start = new[] { q.X, q.Y, q.Z }, vel = new[] { w.X, w.Y, w.Z } });
        }
        File.WriteAllText(args[4], System.Text.Json.JsonSerializer.Serialize(items));
        return 0;
    }
    if (args.Length > 1 && args[1] == "abort")
    {
        // abort: how many throws that end near a target each early-stop setting loses, and how much flight it saves
        var sets = new (string map, Vector3 tgt, Vector3[] feet)[]
        {
            ("de_dust2", new(-456, 1597, 48), [new(439.7f, -143.4f, -5f), new(311.7f, -335.4f, 0.6f), new(-456.3f, -719.4f, 106.5f), new(-72.3f, -623.4f, 64f), new(24f, -655f, 5f)]),
            ("de_mirage", new(-729, -915, -240), [new(533, 552, -261), new(352, 642, -259), new(462, 426, -261), new(1037, 590, -262)]),
            ("de_mirage", new(-1181, -677, -168), [new(677, 552, -258), new(1359, 185, -184), new(1037, 590, -262)]),
        };
        foreach (var (mapA, tgtA, feetA) in sets)
        {
            var bA = Bvh.Load(Path.Combine(repoDir!, "mapdata", mapA + ".tri")); var tmA = new ThrowModel();
            var specsA = (from f in feetA from t in new[] { Technique.Stand, Technique.JumpThrow, Technique.RunJumpThrow } from c in new[] { Click.Left, Click.Both }
                          from p in Enumerable.Range(0, 60) from y in Enumerable.Range(-20, 41)
                          let d = tgtA - f select tmA.Launch(new ThrowSpec(f, -88f + 1.6f * p, MathF.Atan2(d.Y, d.X) / MathUtil.Deg + 2f * y, t, c))).ToArray();
            var truth = new FastSim.Result[specsA.Length];
            Parallel.For(0, specsA.Length, i => truth[i] = new FastSim(bA) { Hull = 0, MaxSeconds = 12f }.Run(NadeType.Smoke, specsA[i].Item1, specsA[i].Item2));
            foreach (float share in new[] { 0.05f, 0.25f, 0.4f, 0.6f })
                foreach (float margin in new[] { 300f, 96f })
                {
                    int closeA = 0, lostA = 0; double full = 0, spent = 0; var lk = new object();
                    Parallel.For(0, specsA.Length, i =>
                    {
                        var r = new FastSim(bA) { Hull = 0, MaxSeconds = 12f, AbortTarget = tgtA, AbortMargin = margin, AbortBounceShare = share }.Run(NadeType.Smoke, specsA[i].Item1, specsA[i].Item2);
                        bool close = truth[i].Detonated && MathUtil.Horizontal(truth[i].Position - tgtA) <= margin && truth[i].Position.Z > tgtA.Z - 64f;
                        lock (lk) { full += truth[i].Time; spent += r.Time; if (close) { closeA++; if (!r.Detonated) lostA++; } }
                    });
                    Console.WriteLine(FormattableString.Invariant($"{mapA} share {share:0.00} margin {margin}: {lostA} of {closeA} lost, {100 * spent / full:0}% of the flight simulated"));
                }
        }
        return 0;
    }
    if (args.Length > 7 && args[1] == "room")
    {
        // room <map.tri> <throws.jsonl> tx ty tz r: the last real throw with its aim and spot a little off: what still lands
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var tb = Bvh.Load(args[2]); var tg = new Vector3(F(4), F(5), F(6));
        var last = System.Text.Json.Nodes.JsonNode.Parse(File.ReadLines(args[3]).Last(l => l.Length > 5))!;
        Vector3 V3n(System.Text.Json.Nodes.JsonNode n) => new((float)n["X"]!, (float)n["Y"]!, (float)n["Z"]!);
        var feet = V3n(last["Feet"]!); feet.Z -= (float)last["EyeAboveFloor"]! - 64f;
        float pitR = (float)last["Pitch"]!, yawR = (float)last["Yaw"]!;
        var click = (float)last["Strength"]! > 0.9f ? Click.Left : (float)last["Strength"]! > 0.4f ? Click.Both : Click.Right;
        var tmK = new ThrowModel(); var sim = new FastSim(tb);
        bool Lands(Vector3 f, float p, float y) { var (q, w) = tmK.Launch(new ThrowSpec(f, p, y, Technique.JumpThrow, click)); var r = sim.Run(NadeType.Smoke, q, w); return r.Detonated && Vector3.Distance(r.Position, tg) <= F(7); }
        Console.WriteLine(FormattableString.Invariant($"feet ({feet.X:0.0} {feet.Y:0.0} {feet.Z:0.0}) pitch {pitR:0.00} yaw {yawR:0.00} {click}; yaw -0.5 .. +0.5 across, pitch down"));
        for (int i = -10; i <= 10; i++) Console.WriteLine($"  {i * 0.05f,6:0.00}  " + string.Concat(Enumerable.Range(-10, 21).Select(j => Lands(feet, pitR + i * 0.05f, yawR + j * 0.05f) ? "#" : ".")));
        return 0;
    }
    if (args.Length > 15 && args[1] == "window")
    {
        // window <tri> <look> x y z pitch yaw tech eyeheight tx ty tz r fov out.ppm: a lineup's aim window and guides, drawn on the view
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var wb = Bvh.Load(args[2]); var (_, ws) = Companions(wb); var wf = new Vector3(F(4), F(5), F(6)); var we = wf + new Vector3(0, 0, F(10)); var wt = new Vector3(F(11), F(12), F(13));
        var wl = MapLook.Load(args[3], wf - new Vector3(1500), wf + new Vector3(1500)); var wd = new DetailFinder(wl);
        var wr = new RefScreen(wb, new MapFeatures(ws), new ThrowModel(), new UtilityFinderConfig(), null, ws, wd);
        var win = wr.Window(NadeType.Smoke, new ThrowSpec(wf, F(7), F(8), Enum.Parse<Technique>(args[9]), Click.Left), we, p => Vector3.Distance(p, wt) <= F(14));
        Console.WriteLine("window (yaw, pitch from the aim): " + string.Join(" ", win.Select(p => { var (pp, yy) = MathUtil.Angles(p - we); return FormattableString.Invariant($"({yy - F(8):0.00} {pp - F(7):0.00})"); })));
        var swG = System.Diagnostics.Stopwatch.StartNew();
        var pts = wd.InAimWindow(we, F(7), F(8), win); var gs = wd.Guides(we, F(7), F(8), win);
        Console.WriteLine($"{pts.Count} points, {gs.Count} guides in {swG.Elapsed.TotalMilliseconds:0} ms");
        foreach (var d in pts.Concat(gs)) { var (pp, yy) = MathUtil.Angles(d.Point - we); Console.WriteLine(FormattableString.Invariant($"  {d.Quality:0.00} {d.Note} at pitch {pp:0.00} yaw {yy:0.00}")); }
        int W = 720; float hf = MathF.Tan(F(15) * MathF.PI / 360);
        var fL = MathUtil.Forward(F(7), F(8)); var rL = new Vector3(MathF.Sin(F(8) * MathF.PI / 180), -MathF.Cos(F(8) * MathF.PI / 180), 0); var uL = Vector3.Cross(rL, fL);
        var im = new byte[W * W * 3];
        Parallel.For(0, W, y => { for (int x = 0; x < W; x++) {
            var dir = Vector3.Normalize(fL + rL * ((x + 0.5f) / W * 2 - 1) * hf - uL * ((y + 0.5f) / W * 2 - 1) * hf);
            var c = wl.See(we, dir, 8000f, 2 * hf / W, out var col, out _, out _, out _) ? col : new Vector3(0.55f, 0.75f, 0.95f);
            int o = (y * W + x) * 3; im[o] = (byte)(c.X * 255); im[o + 1] = (byte)(c.Y * 255); im[o + 2] = (byte)(c.Z * 255); } });
        void Dot(Vector3 p, int rad, byte r, byte g, byte b) { var q = p - we; float z = Vector3.Dot(q, fL); int cx = (int)((Vector3.Dot(q, rL) / z / hf + 1) / 2 * W), cy = (int)((1 - Vector3.Dot(q, uL) / z / hf) / 2 * W);
            for (int t = 0; t < 360; t++) { int x = cx + (int)(rad * MathF.Cos(t * MathF.Tau / 360)), y = cy + (int)(rad * MathF.Sin(t * MathF.Tau / 360)); if (x >= 0 && y >= 0 && x < W && y < W) { int o = (y * W + x) * 3; im[o] = r; im[o + 1] = g; im[o + 2] = b; } } }
        foreach (var p in win) Dot(p, 3, 0, 220, 0);
        foreach (var g in gs) Dot(g.Point, 12, 0, 255, 255);
        foreach (var g in pts) Dot(g.Point, 9, 255, 200, 0);
        using var fw = File.Create(args[16]);
        fw.Write(System.Text.Encoding.ASCII.GetBytes($"P6 {W} {W} 255\n")); fw.Write(im);
        return 0;
    }
    if (args.Length > 6 && args[1] == "tops")
    {
        // tops <tri> cx cy z size step: floor heights around a point, seen from z + 40
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var tb = Bvh.Load(args[2]);
        for (float dy = F(6); dy >= -F(6); dy -= F(7))
            Console.WriteLine($"{F(4) + dy,7:0} " + string.Join(" ", Enumerable.Range(0, (int)(2 * F(6) / F(7)) + 1).Select(i => tb.FloorBelow(new Vector3(F(3) - F(6) + i * F(7), F(4) + dy, F(5) + 40), 400f)?.ToString("0").PadLeft(4) ?? "   -")));
        return 0;
    }
    if (args.Length > 6 && args[1] == "spotwhy")
    {
        // spotwhy <session.json> <map.player.tri> x y z: is this a wall or corner spot, and what does the finder list near it
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var pb = Bvh.Load(args[3]); var at = new Vector3(F(4), F(5), F(6));
        var cornersW = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(args[2]))!["Current"]!["Areas"]![0]!["Corners"]!.AsArray().Select(n => new Vector3((float)n!["X"]!, (float)n["Y"]!, (float)n["Z"]!)).ToList();
        foreach (var ax in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY })
        {
            var g = SpotFinder.Gap(pb, at, ax, 48f, out int c);
            Console.WriteLine($"  towards {ax}: gap {g?.ToString("0.00") ?? "none"} contacts {c}; rays " + string.Join(" ", new[] { 2f, 10f, 20f, 36f, 54f, 70f }.Select(h => pb.Raycast(at + new Vector3(0, 0, h), ax, 80f, out float d, out var nn) ? $"{h}:{d:0.0}(n {nn.X:0.00} {nn.Y:0.00})" : $"{h}:-")));
        }
        Console.WriteLine($"  fits {SpotFinder.Fits(pb, at)} / 0.5 {SpotFinder.Fits(pb, at, 0.5f)}");
        foreach (int max in new[] { 400, 100000 })
        {
            var all = SpotFinder.Find(pb, cornersW, 16f, max);
            Console.WriteLine($"  max {max}: " + string.Join(", ", all.GroupBy(q => q.Kind).Select(q => $"{q.Count()} {q.Key}")) + "; near: " +
                string.Join(" ", all.Where(q => Vector3.Distance(q.Feet, at) < 40).Select(q => FormattableString.Invariant($"({q.Feet.X:0.0} {q.Feet.Y:0.0} {q.Feet.Z:0.0} {q.Kind})"))));
        }
        return 0;
    }
    if (args.Length > 11 && args[1] == "near")
    {
        // near <map.tri> x y z(feet) pitch yaw tx ty tz r: landing (#) or closest pass around an aim, point sim and hull sim
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var tb = Bvh.Load(args[2]); var tg = new Vector3(F(8), F(9), F(10)); var tmN = new ThrowModel();
        foreach (float hullN in new[] { 0f, 2f })
        {
            var simN = new FastSim(tb) { Hull = hullN, MaxSeconds = 12f, AbortTarget = tg, AbortMargin = 300f };
            Console.WriteLine($"hull {hullN}: pitch down, yaw across in 0.125 degrees");
            for (int i = -6; i <= 6; i++)
                Console.WriteLine($"  {F(6) + i * 0.125f,7:0.000} " + string.Join(" ", Enumerable.Range(-8, 17).Select(j =>
                {
                    var (q, w) = tmN.Launch(new ThrowSpec(new Vector3(F(3), F(4), F(5)), F(6) + i * 0.125f, F(7) + j * 0.125f, Technique.JumpThrow, Click.Left));
                    var r = simN.Run(NadeType.Smoke, q, w);
                    return r.Detonated && Vector3.Distance(r.Position, tg) <= F(11) ? "  ##" : r.Closest.ToString("0").PadLeft(4);
                })));
        }
        return 0;
    }
    if (args.Length > 7 && args[1] == "launch")
    {
        // launch x y z pitch yaw tech: start and velocity of a left-click throw, for trace
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var (q, w) = new ThrowModel().Launch(new ThrowSpec(new Vector3(F(2), F(3), F(4)), F(5), F(6), Enum.Parse<Technique>(args[7]), Click.Left));
        Console.WriteLine(FormattableString.Invariant($"{q.X} {q.Y} {q.Z} {w.X} {w.Y} {w.Z}"));
        return 0;
    }
    if (args.Length > 10 && args[1] == "landmap")
    {
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        LandMap.Run(repoDir!, args[2], args[3], new Vector3(F(4), F(5), F(6)), F(7), F(8), F(9), F(10));
        return 0;
    }
    if (args.Length > 2 && args[1] == "cuestat") { CueLab.Stat(repoDir!, args[2]); return 0; }
    if (args.Length > 3 && args[1] == "room") { RoomLab.Run(repoDir!, args[2], args[3]); return 0; }
    if (args.Length > 3 && args[1] == "cues") { CueLab.Run(repoDir!, args[2], args[3]); return 0; }
    if (args.Length > 3 && args[1] == "setup")
    {
        ScreenLab.Run(repoDir!, args[2], args[3], args.Length > 4 ? args[4] : "all");
        return 0;
    }
    if (args.Length > 7 && args[1] == "step")
    {
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        StepLab.Run(repoDir!, args[2], new Vector3(F(3), F(4), F(5)), F(6), F(7));
        return 0;
    }
    if (args.Length > 13 && args[1] == "check")
    {
        // check <map.tri> x y z pitch yaw tech click tx ty tz radius [clock step]: what the readout says about one throw
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var cb = Bvh.Load(args[2]);
        var spec = new ThrowSpec(new Vector3(F(3), F(4), F(5)), F(6), F(7), Enum.Parse<Technique>(args[8]), Enum.Parse<Click>(args[9]));
        var goal = new Vector3(F(10), F(11), F(12));
        foreach (float clock in args.Length > 14 ? [F(14)] : new[] { 0f, 1 / 4096f, 1 / 1024f })
        {
            var offs = new List<float>();
            var said = ThrowCheck.Run(cb, new ThrowModel(), NadeType.Smoke, spec, q => { offs.Add(Vector3.Distance(q, goal)); return offs[^1] <= F(13); }, 0, clock);
            Console.WriteLine(FormattableString.Invariant($"clock {clock:0.00000}: {said.Landed} of {said.Of} {said.Verdict}, off by {string.Join(" ", offs.Select(o => o.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)))}"));
        }
        return 0;
    }
    if (args.Length > 8 && args[1] == "trace")
    {
        // trace <map.tri> px py pz vx vy vz: every contact of one smoke, hull and point sim
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var tb = Bvh.Load(args[2]);
        foreach (float hull in new[] { 2f, 0f })
        {
            var ps = new List<Vector3>(); var vs = new List<Vector3>();
            var rr = new FastSim(tb) { Hull = hull }.Run(NadeType.Smoke, new Vector3(F(3), F(4), F(5)), new Vector3(F(6), F(7), F(8)), ps, vs);
            Console.WriteLine(FormattableString.Invariant($"hull {hull}: detonated {rr.Detonated} at ({rr.Position.X:0.0} {rr.Position.Y:0.0} {rr.Position.Z:0.0}) after {rr.Time:0.00} s, {rr.Bounces} contacts"));
            int shown = 0;
            for (int i = 1; i < ps.Count && shown < 40; i++)
            {
                var ve = vs[i - 1] + new Vector3(0, 0, -5f);
                if ((vs[i] - ve).Length() < 0.5f) continue;
                shown++;
                Console.WriteLine(FormattableString.Invariant($"  {(i + 1) / 64f:0.00} s ({ps[i].X:0.0} {ps[i].Y:0.0} {ps[i].Z:0.0}) speed {ve.Length():0} -> {vs[i].Length():0}  v ({vs[i].X:0} {vs[i].Y:0} {vs[i].Z:0})"));
            }
        }
        return 0;
    }
    if (args.Length > 9 && args[1] == "look")
    {
        // look <file.look> x y z(feet) pitch yaw fov(16:9 horizontal) width out.ppm: the view from a spot, from the map's textures
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var t0 = System.Diagnostics.Stopwatch.StartNew();
        var ctr = new Vector3(F(3), F(4), F(5));
        var lk = MapLook.Load(args[2], ctr - new Vector3(2500), ctr + new Vector3(2500));
        Console.WriteLine($"{lk.TriangleCount} triangles loaded in {t0.Elapsed.TotalSeconds:0.0} s, {GC.GetTotalMemory(true) / 1e6:0} MB");
        int W = int.Parse(args[9]), H = W * 9 / 16;
        var eyeL = new Vector3(F(3), F(4), F(5) + 64f);
        var (fL, half) = (MathUtil.Forward(F(6), F(7)), MathF.Tan(F(8) * MathF.PI / 360));
        var rL = new Vector3(MathF.Sin(F(7) * MathF.PI / 180), -MathF.Cos(F(7) * MathF.PI / 180), 0); var uL = Vector3.Cross(rL, fL);
        var img = new byte[W * H * 3];
        t0.Restart();
        Parallel.For(0, H, y =>
        {
            for (int x = 0; x < W; x++)
            {
                var dir = Vector3.Normalize(fL + rL * ((x + 0.5f) / W * 2 - 1) * half - uL * ((y + 0.5f) / H * 2 - 1) * half * H / W);
                var c = lk.See(eyeL, dir, 8000f, 2 * half / W, out var col, out _, out _, out _) ? col : new Vector3(0.55f, 0.75f, 0.95f);
                int o = (y * W + x) * 3;
                img[o] = (byte)(c.X * 255); img[o + 1] = (byte)(c.Y * 255); img[o + 2] = (byte)(c.Z * 255);
            }
        });
        lk.See(eyeL, fL, 8000f, 0.0014f, out _, out float dL, out _, out var mL);
        Console.WriteLine($"{W}x{H} in {t0.Elapsed.TotalSeconds:0.00} s; crosshair on {mL} at {dL:0.0} u");
        using var fo = File.Create(args[10]);
        fo.Write(System.Text.Encoding.ASCII.GetBytes($"P6 {W} {H} 255\n")); fo.Write(img);
        return 0;
    }
    if (args.Length > 2 && args[1] == "fuse")
    {
        // fuse <replay.out.json>: flashes the engine threw, against FastSim tick by tick (map: UF_TRI)
        var gU = Bvh.Load(Environment.GetEnvironmentVariable("UF_TRI")!);
        foreach (var it in System.Text.Json.JsonDocument.Parse(File.ReadAllText(args[2])).RootElement.EnumerateArray())
        {
            Vector3 P(System.Text.Json.JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());
            var eng = it.GetProperty("Path").EnumerateArray().Select(P).ToList();
            var landed = P(it.GetProperty("Landed"));
            var line = FormattableString.Invariant($"engine: {eng.Count} ticks, flight {it.GetProperty("Flight").GetSingle():0.000}");
            foreach (float hull in new[] { 2f, 0f })
            {
                var path = new List<Vector3>();
                new FastSim(gU) { Hull = hull, FlashSeconds = 3f }.Run(NadeType.Flash, P(it.GetProperty("Start")), P(it.GetProperty("Vel")), path);
                int at = Enumerable.Range(0, path.Count).MinBy(i => Vector3.Distance(path[i], landed));
                line += FormattableString.Invariant($" | hull {hull}: pop nearest to tick {at + 1} ({Vector3.Distance(path[at], landed):0.0} u), at tick 104 {Vector3.Distance(path[103], landed):0.0} u off");
            }
            Console.WriteLine(line);
        }
        return 0;
    }
    if (args.Length > 2 && args[1] == "flash")
    {
        // flash <session.json> [step]: where flashes of its current setup can pop, and the next best flash points (map files: UF_TRI)
        var setupF = System.Text.Json.JsonSerializer.Deserialize<UtilityFinder.Model.MapSession>(File.ReadAllText(args[2]))!.Current;
        var gF = Bvh.Load(Environment.GetEnvironmentVariable("UF_TRI")!);
        var (pF, sF) = Companions(gF);
        var spF = setupF.ClosedAreas.SelectMany(a => SpotFinder.FindEnough(pF, a.Corners.Select(c => c.V3()).ToList(), 16f, 400)).Where(x => x.Kind != SpotKind.Free).ToList();
        var swF = System.Diagnostics.Stopwatch.StartNew();
        var scF = new RefScreen(gF, new MapFeatures(sF), new ThrowModel(), new UtilityFinderConfig(), pF, sF);
        Console.WriteLine($"features {swF.Elapsed.TotalSeconds:0.0} s"); swF.Restart();
        var askF = setupF.Target!.Value.V3();
        var usedF = Enumerable.Range(0, Math.Min(120, spF.Count)).Select(i => spF[i * spF.Count / Math.Min(120, spF.Count)]).ToList();
        var popsF = scF.Pops(usedF, NadeType.Flash, askF, args.Length > 3 ? float.Parse(args[3]) : 5f, () => false);
        Console.WriteLine($"{popsF.Count} pops of {scF.Thrown} throws from {usedF.Count} of {spF.Count} spots in {swF.Elapsed.TotalSeconds:0.0} s; nearest {popsF.Min(p => Vector3.Distance(p.Position, askF)):0} u"); swF.Restart();
        Console.WriteLine("spots x " + spF.Min(q => q.Feet.X) + ".." + spF.Max(q => q.Feet.X) + " y " + spF.Min(q => q.Feet.Y) + ".." + spF.Max(q => q.Feet.Y) + " z " + spF.Min(q => q.Feet.Z) + ".." + spF.Max(q => q.Feet.Z) + "; pops x " + popsF.Min(q => q.Position.X) + ".." + popsF.Max(q => q.Position.X) + " y " + popsF.Min(q => q.Position.Y) + ".." + popsF.Max(q => q.Position.Y));
        Console.WriteLine("at the point: " + string.Join("; ", setupF.FlashViews.Select(v => FlashBlind.For(v, askF, sF.LineOfSight)).Select((b, i) => FormattableString.Invariant($"view {i + 1} {Vector3.Distance(setupF.FlashViews[i].Eye.V3(), askF):0} u white {b.White:0.00} total {b.Total:0.00}"))));
        foreach (var f in FlashPoints.Find(popsF, askF, setupF.FlashViews, setupF.Radius, sF.LineOfSight, 6))
            Console.WriteLine(FormattableString.Invariant($"  {f.Point}  {f.Away:0} u away, {f.Seen}/{f.Views} white, at least {f.LeastWhite:0.0} s, {f.Throws} throws from {f.Spots} spots"));
        Console.WriteLine($"chosen in {swF.Elapsed.TotalSeconds:0.0} s");
        return 0;
    }
    if (args.Length > 1 && args[1] == "screen")
    {
        var bvhQ = Bvh.Load((Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repoDir!, "mapdata", "de_mirage.tri")));
        var (playerQ, sightQ) = Companions(bvhQ);
        var featsQ = new MapFeatures(sightQ);
        var cfgQ = new UtilityFinderConfig();
        if (args.Length > 2) cfgQ.MaxSpots = int.Parse(args[2]);
        var area = new List<Vector3> { new(688, -1016.6f, -260), new(658, -1219.2f, -260), new(1256, -1234.3f, -260), new(1256, -981.8f, -260) };
        var tgt = new Vector3(-915.4f, -2397.2f, -168f);
        bool free = false;
        if (Environment.GetEnvironmentVariable("UF_SETUP") is { } setupFile)
        {
            // a saved session (data/<map>.json): its current target and first closed area, free spots included
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(setupFile));
            var cur = doc.RootElement.GetProperty("Current");
            Vector3 P(System.Text.Json.JsonElement e) => new(e.GetProperty("X").GetSingle(), e.GetProperty("Y").GetSingle(), e.GetProperty("Z").GetSingle());
            tgt = P(cur.GetProperty("Target"));
            area = cur.GetProperty("Areas")[0].GetProperty("Corners").EnumerateArray().Select(P).ToList();
            free = true;
        }
        float radQ = 24f;
        if (Environment.GetEnvironmentVariable("UF_TARGET") is { } tq)
        {
            // "x y z radius": another target than the setup's
            var t4 = tq.Split(' ').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            tgt = new Vector3(t4[0], t4[1], t4[2]); radQ = t4[3];
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var found = SpotFinder.FindEnough(playerQ, area, cfgQ.GridStep / 2f, cfgQ.MaxSpots).Where(sp => free || sp.Kind != SpotKind.Free).ToList();
        if (Environment.GetEnvironmentVariable("UF_SPOT") is { } one)
        {
            // one spot only: "x y"
            var xy = one.Split(' ').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            found = [new Spot(new Vector3(xy[0], xy[1], xy.Length > 2 ? xy[2] : playerQ.FloorBelow(new Vector3(xy[0], xy[1], 0), 400f)!.Value), SpotKind.Free)];
            Console.WriteLine($"spot only: {found[0].Feet}; grid spots near it: " + string.Join(" ", SpotFinder.Find(playerQ, area, cfgQ.GridStep / 2f, cfgQ.MaxSpots)
                .Where(sp => Vector2.Distance(new(sp.Feet.X, sp.Feet.Y), new(xy[0], xy[1])) < 40).Select(sp => $"({sp.Feet.X:0} {sp.Feet.Y:0} {sp.Feet.Z:0} {sp.Kind})")));
        }
        if (args.Length > 3) cfgQ.AimScan = args[3] != "noscan";
        DetailFinder? detQ = null;
        if (Environment.GetEnvironmentVariable("UF_LOOK") is { } lookFile)
        {
            detQ = new DetailFinder(MapLook.Load(lookFile, area.Aggregate(Vector3.Min) - new Vector3(1500), area.Aggregate(Vector3.Max) + new Vector3(1500)));
            Console.WriteLine($"textures loaded in {sw.Elapsed.TotalSeconds:0.0} s");
        }
        if (Environment.GetEnvironmentVariable("UF_KIND") is { } kindQ) found = found.Where(f => (f.Kind == SpotKind.Free) == (kindQ == "free")).ToList();
        // UF_OUTLINE="x y z;x y z;...[;closed]": a line (UF_TARGET's radius wide) or an area instead of the point
        var shapeQ = new TargetShape([tgt], false, radQ);
        if (Environment.GetEnvironmentVariable("UF_OUTLINE") is { } ol)
        {
            var partsO = ol.Split(';');
            var ptsO = partsO.Where(q => q != "closed").Select(q => q.Split(' ').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).Select(q => new Vector3(q[0], q[1], q[2])).ToList();
            shapeQ = new TargetShape(ptsO, partsO.Contains("closed"), radQ, playerQ);
            (tgt, radQ) = (shapeQ.Center, shapeQ.Radius);
            Console.WriteLine($"target {shapeQ.Describe()}, middle {shapeQ.Center}, goals " + string.Join(" ", shapeQ.Goals.Select(g => $"({g.X:0} {g.Y:0} {g.Z:0})")));
        }
        if (Environment.GetEnvironmentVariable("UF_NOCROUCH") is not null) cfgQ.CrouchAim = false;
        var nadeQ = Environment.GetEnvironmentVariable("UF_MOLLY") is not null ? NadeType.Molly : NadeType.Smoke;
        if (nadeQ == NadeType.Molly)
        {
            var mQ = TargetShape.Of(new SearchSetup { Nade = nadeQ, Side = Side.T, Target = new V(tgt.X, tgt.Y, tgt.Z) }, radQ, playerQ)!;
            shapeQ = mQ.WithLanding(TargetShape.LandingFor(mQ, bvhQ, "q").Result!);
            (tgt, radQ) = (shapeQ.Center, shapeQ.Radius);
        }
        var screen = new RefScreen(bvhQ, featsQ, new ThrowModel(), cfgQ, playerQ, sightQ, detQ) { Goals = shapeQ.Goals.Count > 1 ? shapeQ.Goals : null };
        var cands = screen.Run(found, nadeQ, tgt, shapeQ.Contains, radQ, () => false);
        Console.WriteLine($"thrown: {cands.Count} candidates after {sw.Elapsed.TotalSeconds:0.0} s");
        if (Environment.GetEnvironmentVariable("UF_CUES") is not null)
        {
            foreach (var c in cands) Console.WriteLine(FormattableString.Invariant($"  before details: {c.Spec.Tech} {c.Spec.Pitch:0.00} {c.Spec.Yaw:0.00} robust {c.Robust:0.00} {c.Release?.Mark} {c.Release?.OnLevel:0.0} at {c.Release?.Dist:0.0} {c.Release?.Point}"));
            foreach (var q in screen.LevelCues(found[0].Feet, -78.95f, -143.34f, 100f, 60f, 20)) Console.WriteLine(FormattableString.Invariant($"  corner on the horizontal line: run {q.Dist:0.0}, {q.OnLevel:0.0} deg, {q.Point}"));
            foreach (var q in screen.TickCues(found[0].Feet, -78.95f, -143.34f)) Console.WriteLine(FormattableString.Invariant($"  mark {q.Mark}: run {q.Dist:0.0}, {q.Point} {q.Note}"));
            Console.WriteLine($"cues after {sw.Elapsed.TotalSeconds:0.0} s");
        }
        if (detQ is not null)
        {
            cands = screen.UseDetails(cands, nadeQ, tgt, shapeQ.Contains, () => false);
            Console.WriteLine($"details: {cands.Count(c => c.Ref.Kind == RefKind.Surface && c.Ref.Score > 10f)} at a detail, {cands.Count(c => c.Ref.Kind == RefKind.Surface && c.Ref.Score <= 10f)} plain, " +
                              $"{cands.Count(c => c.Spot.Mark is not null)} floor marks, {cands.Count(c => c.Release?.A is not null)} texture-line releases; {sw.Elapsed.TotalSeconds:0.0} s");
        }
        Console.WriteLine($"{found.Count} spots, {screen.References} references, {screen.Thrown} throws, {cands.Count} candidates ({screen.ScanHits} from the aim scan) in {sw.Elapsed.TotalSeconds:0.0} s " +
                          $"({sw.Elapsed.TotalMilliseconds * 1000 * Environment.ProcessorCount / Math.Max(1, screen.Thrown):0} µs·core per throw); techniques {string.Join("/", cfgQ.Techniques)}");
        foreach (var c in cands.OrderByDescending(c => c.Score).Take(25))
            Console.WriteLine(FormattableString.Invariant($"  {c.Score,3:0} robust {c.Robust:0.00} miss {c.Miss,4:0.0}  {c.Spot.Kind,-7} ({c.Spot.Feet.X:0} {c.Spot.Feet.Y:0} {c.Spot.Feet.Z:0}) {c.Spec.Tech} {c.Spec.Click} pitch {c.Spec.Pitch:0.00} yaw {c.Spec.Yaw:0.00}{(c.Release is { } q ? $" release {q.Dist:0.0} u at {c.Spec.Speed:0} u/s: {q.Mark} {q.Note} {q.OnLevel:0.0} ({q.Point.X:0} {q.Point.Y:0} {q.Point.Z:0})" : "")} | {(c.Crouch ? "CROUCHED: " : "")}{c.Ref.Note} ({c.Ref.Score:0}){(c.Spot.Mark is not null ? $" | floor: {c.Spot.MarkNote} {c.Spot.MarkQuality:0.00}" : "")}"));
        return 0;
    }
    if (args.Length > 5 && args[1] == "cues")
    {
        // cues x y pitch yaw [tx ty tz]: release cues of a walking jumpthrow from a standing start, each with its landing
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var bvhC = Bvh.Load((Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repoDir!, "mapdata", "de_mirage.tri")));
        var (playerC, sightC) = Companions(bvhC);
        var m = new ThrowModel();
        var sc = new RefScreen(bvhC, new MapFeatures(sightC), m, new UtilityFinderConfig(), playerC, sightC);
        var at = new Vector3(F(2), F(3), playerC.FloorBelow(new Vector3(F(2), F(3), 0), 400f)!.Value);
        var hullC = new FastSim(bvhC) { Hull = 2 };
        Vector3? tg = args.Length > 8 ? new Vector3(F(6), F(7), F(8)) : null;
        var fwdC = MathUtil.Forward(0, F(5));
        void Show(string what, float d)
        {
            float v = m.TakeoffSpeed(Technique.WalkJumpThrow, d);
            var feetC = at + fwdC * (d + m.LatchTravel(v));
            var (p0, v0) = m.Launch(new ThrowSpec(feetC, F(4), F(5), Technique.WalkJumpThrow, Click.Left) { Speed = v });
            var r = hullC.Run(NadeType.Smoke, p0, v0);
            Console.WriteLine(FormattableString.Invariant($"  {what,-60} at {d,5:0.0} u, {v,5:0.0} u/s -> lands ({r.Position.X:0} {r.Position.Y:0} {r.Position.Z:0}){(tg is { } t ? $" {Vector3.Distance(r.Position, t):0} u from the target" : "")}"));
        }
        foreach (float d in new[] { 2f, 4f, 6f, 8f, 12f, 20f }) Show("(no cue)", d);
        foreach (var c in sc.ReleaseCues(at, F(4), F(5)).Take(8))
        {
            Show(c.Note, c.Dist);
            if (sc.EdgeLine(at, F(4), F(5), c) is { } l) Console.WriteLine($"      edge line {l.a} - {l.b} ({Vector3.Distance(l.a, l.b):0} u)");
        }
        return 0;
    }
    if (args.Length > 3 && args[1] == "probe")
    {
        // probe x y: distances to geometry around a spot at several heights, 8 directions
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var bvhP = Bvh.Load((Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repoDir!, "mapdata", "de_mirage.tri")));
        var at = new Vector3(F(2), F(3), bvhP.FloorBelow(new Vector3(F(2), F(3), -100), 400f)!.Value);
        Console.WriteLine($"floor {at.Z:0.0}");
        foreach (float h in new[] { 2f, 10f, 22f, 40f, 62f, 72f })
        {
            var sb = new System.Text.StringBuilder($"  h {h,3}: ");
            for (int k = 0; k < 8; k++)
            {
                float a = k * MathF.PI / 4;
                var d = bvhP.Raycast(at + new Vector3(0, 0, h), new Vector3(MathF.Cos(a), MathF.Sin(a), 0), 200f);
                sb.Append($"{k * 45,3}°:{(d is null ? "  -  " : d.Value.ToString("0.0").PadLeft(5))}  ");
            }
            Console.WriteLine(sb);
        }
        return 0;
    }
    if (args.Length > 5 && args[1] == "pinned")
    {
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var bvhQ2 = Bvh.Load((Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repoDir!, "mapdata", "de_mirage.tri")));
        var at = new Vector3(F(2), F(3), bvhQ2.FloorBelow(new Vector3(F(2), F(3), -100), 400f)!.Value);
        var wall = new Vector3(F(4), F(5), 0);
        var along = new Vector3(wall.Y, wall.X, 0);
        foreach (var dir in new[] { along, -along })
        {
            var q = at + dir * 3f - wall * 0.25f;
            Console.WriteLine($"dir ({dir.X} {dir.Y}): fits {SpotFinder.Fits(bvhQ2, q, 0.25f)}; head {bvhQ2.Raycast(q + new Vector3(0, 0, 20), Vector3.UnitZ, 52f)?.ToString("0.0") ?? "-"}");
            foreach (float h in new[] { 22f, 40f, 62f })
                for (int k = 0; k < 8; k++)
                {
                    float a = k * MathF.PI / 4;
                    var d = new Vector3(MathF.Cos(a), MathF.Sin(a), 0);
                    float reach = (k % 2 == 0 ? 16f : 16f * 1.414f) - 0.25f;
                    if (bvhQ2.Raycast(q + new Vector3(0, 0, h), d, reach) is { } hit) Console.WriteLine($"   h {h} dir {k * 45}°: {hit:0.00} < {reach:0.00}");
                }
        }
        return 0;
    }
    if (args.Length > 1 && args[1] == "bench")
    {
        // one thread: cost of scan throws (grid from a wall spot) with the point and the hull sim
        var bvhB = Bvh.Load((Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repoDir!, "mapdata", "de_mirage.tri")));
        var feetB = new Vector3(950, -1032, bvhB.FloorBelow(new Vector3(950, -1032, -200), 200f)!.Value);
        var tmB = new ThrowModel();
        foreach (var simB in new[] { new FastSim(bvhB) { Hull = 0, MaxSeconds = 12f }, new FastSim(bvhB) })
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int nb = 0, ticksLong = 0;
            double tSum = 0;
            for (float p = -80f; p <= 12f; p += 2f)
            for (float y = -168f; y <= -118f; y += 2f)
            {
                var (pb, vb) = tmB.Launch(new ThrowSpec(feetB, p, y, Technique.JumpThrow, Click.Left));
                var rb = simB.Run(NadeType.Smoke, pb, vb);
                nb++; tSum += rb.Time; if (rb.Time > 8) ticksLong++;
            }
            Console.WriteLine($"hull {simB.Hull}: {nb} throws, {sw.Elapsed.TotalMilliseconds * 1000 / nb:0} µs each, mean flight {tSum / nb:0.0} s, {ticksLong} over 8 s");
        }
        return 0;
    }
    if (args.Length > 5 && args[1] == "land")
    {
        // land x y pitch yaw [tech]: where one throw lands in FastSim (point and hull), with its bounces
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var bvhL = Bvh.Load((Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repoDir!, "mapdata", "de_mirage.tri")));
        var feetL = new Vector3(F(2), F(3), bvhL.FloorBelow(new Vector3(F(2), F(3), 0), 400f)!.Value);
        var techL = args.Length > 6 ? Enum.Parse<Technique>(args[6]) : Technique.JumpThrow;
        var (pl, vl) = new ThrowModel().Launch(new ThrowSpec(feetL, F(4), F(5), techL, Click.Left));
        var abortAt = args.Length > 9 ? new Vector3(F(7), F(8), F(9)) : (Vector3?)null;
        foreach (float hull in new[] { 0f, 2f })
        {
            var simL = abortAt is { } at ? new FastSim(bvhL) { Hull = hull, MaxSeconds = 12f, AbortTarget = at, AbortMargin = 96f }
                                         : new FastSim(bvhL) { Hull = hull, MaxSeconds = 12f };
            var pathL = new List<Vector3>();
            var rl = simL.Run(NadeType.Smoke, pl, vl, pathL);
            Console.WriteLine(FormattableString.Invariant($"hull {hull}: feet z {feetL.Z:0.0} -> {(rl.Detonated ? "pops" : "no pop")} at ({rl.Position.X:0.0} {rl.Position.Y:0.0} {rl.Position.Z:0.0}), {rl.Bounces} bounces, first impact ({rl.FirstImpact.X:0} {rl.FirstImpact.Y:0} {rl.FirstImpact.Z:0}) after {pathL.Count} ticks"));
        }
        return 0;
    }
    if (args.Length > 5 && args[1] == "window")
    {
        // window x y pitch yaw [tech]: walls around the spot and the aim window that lands in the mirage test target
        float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
        var bvhW = Bvh.Load((Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repoDir!, "mapdata", "de_mirage.tri")));
        var feetW = new Vector3(F(2), F(3), bvhW.FloorBelow(new Vector3(F(2), F(3), -200), 200f)!.Value);
        var techW = args.Length > 6 ? Enum.Parse<Technique>(args[6]) : Technique.JumpThrow;
        foreach (var ax in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY })
            Console.WriteLine($"  wall along ({ax.X} {ax.Y}): gap {SpotFinder.Gap(bvhW, feetW, ax, 64f, out int cw)?.ToString("0.0") ?? "-"} ({cw} contacts)");
        var tgtW = new Vector3(-915.4f, -2397.2f, -168f);
        var simW = new FastSim(bvhW);
        var tmW = new ThrowModel();
        int hits = 0;
        var rows = new List<string>();
        for (float dp = -1.5f; dp <= 1.5f; dp += 0.1f)
        {
            var sb = new System.Text.StringBuilder();
            for (float dy = -1.5f; dy <= 1.5f; dy += 0.1f)
            {
                var (pw, vw) = tmW.Launch(new ThrowSpec(feetW, F(4) + dp, F(5) + dy, techW, Click.Left));
                var rw = simW.Run(NadeType.Smoke, pw, vw);
                bool h = rw.Detonated && Vector3.Distance(rw.Position, tgtW) <= 24f;
                if (h) hits++;
                sb.Append(MathF.Abs(dp) < 0.05f && MathF.Abs(dy) < 0.05f ? (h ? '@' : 'o') : h ? '#' : '.');
            }
            rows.Add(sb.ToString());
        }
        Console.WriteLine($"feet z {feetW.Z:0.0}; aim window ±1.5° at 0.1° steps (rows pitch up→down... top = higher pitch value): {hits} hits");
        foreach (var r in rows) Console.WriteLine("  " + r);
        return 0;
    }
    if (args.Length > 1 && args[1] == "spots")
    {
        var bvhS = Bvh.Load((Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repoDir!, "mapdata", "de_mirage.tri")));
        var area = new List<Vector3> { new(688, -1016.6f, -260), new(658, -1219.2f, -260), new(1256, -1234.3f, -260), new(1256, -981.8f, -260) };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var found = SpotFinder.Find(Companions(bvhS).player, area, 16f, 400);
        Console.WriteLine($"{found.Count} spots in {sw.ElapsedMilliseconds} ms: " + string.Join(", ", found.GroupBy(s => s.Kind).Select(g => $"{g.Count()} {g.Key}")));
        foreach (var sp in found.Where(s => s.Kind != SpotKind.Free).Take(40))
            Console.WriteLine(FormattableString.Invariant($"  {sp.Kind,-8} ({sp.Feet.X:0.0} {sp.Feet.Y:0.0} {sp.Feet.Z:0.0})  facing -142: {sp.Describe(-142f)}"));
        return 0;
    }
    if (args.Length > 4 && args[1] == "floor")
    {
        var bvhF = Bvh.Load((Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repoDir!, "mapdata", "de_mirage.tri")));
        var at = new Vector3(float.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture), float.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture), float.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture));
        for (int k = 0; k < 4; k++)
        {
            var o = at + new Vector3(k * 3, 0, 0);
            bool hit = bvhF.Raycast(o, -Vector3.UnitZ, 500, out float dd, out var nn);
            Console.WriteLine($"below ({o.X} {o.Y} {o.Z}): {(hit ? $"floor {o.Z - dd:0.000} normal ({nn.X:0.000} {nn.Y:0.000} {nn.Z:0.000})" : "none")}");
        }
        return 0;
    }
    if (args.Length > 2 && args[1] == "variants")
    {
        var bvhV = Bvh.Load((Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repoDir!, "mapdata", "de_mirage.tri")));
        foreach (var f in args.Skip(2))
        foreach (float smooth in new[] { 0f, 1f, 3f, 8f })
        {
            Console.Write($"{Path.GetFileName(f)} smooth floor {smooth}: ");
            DivergeLab.Run(repoDir!, f, new FastSim(bvhV) { SmoothFloor = smooth }, quiet: true);
        }
        return 0;
    }
    if (args.Length > 1 && args[1] == "sweep")
    {
        var bvhM = Bvh.Load((Environment.GetEnvironmentVariable("UF_TRI") ?? Path.Combine(repoDir!, "mapdata", "de_mirage.tri")));
        foreach (float hull in new[] { 0f, 2f })
        foreach (float el in new[] { 0.3f, 0.45f, 0.6f })
        foreach (float tan in new[] { 0.45f, 0.6f, 0.75f, 0.85f, 0.95f })
        foreach (float stop in new[] { 30f })
        {
            var (n2, med2, p902, w242, us2) = FastSimLab.Compare(repoDir!, false, new FastSim(bvhM) { StopSpeed = stop, Elasticity = el });
            Console.WriteLine($"hull {hull} elast {el} tangential {tan} stop {stop}: median {med2:0.0}, 90% {p902:0.0}, within 24: {w242}/{n2}");
        }
        return 0;
    }
    var (n, med, p90, w24, us) = FastSimLab.Compare(repoDir!, args.Length > 1);
    Console.WriteLine($"{n} real smokes: median {med:0.0} u, 90% {p90:0.0} u, within 24 u: {w24}, {us:0} µs per throw");
    return 0;
}

var tmp = Path.Combine(Path.GetTempPath(), "utilityfinder-checks-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(tmp);

// ---------------------------------------------------------------- BVH: floor at z=0, wall at x=500
var tris = new List<Vector3[]>();
void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { tris.Add([a, b, c]); tris.Add([a, c, d]); }
Quad(new(-2000, -2000, 0), new(2000, -2000, 0), new(2000, 2000, 0), new(-2000, 2000, 0));   // floor
Quad(new(500, -2000, 0), new(500, 2000, 0), new(500, 2000, 200), new(500, -2000, 200));     // wall, 200 high
var triFile = Path.Combine(tmp, "test.tri");
using (var w = new BinaryWriter(File.Create(triFile)))
    foreach (var t in tris) foreach (var v in t) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
var bvh = Bvh.Load(triFile);
Check("bvh floor below", MathF.Abs((bvh.FloorBelow(new Vector3(10, 20, 100)) ?? -999) - 0) < 0.01f);
Check("bvh wall blocks LOS", !bvh.LineOfSight(new Vector3(0, 0, 64), new Vector3(1000, 0, 64)));
Check("bvh LOS over the wall", bvh.LineOfSight(new Vector3(0, 0, 300), new Vector3(1000, 0, 300)));
Check("bvh raycast distance", MathF.Abs((bvh.Raycast(new Vector3(0, 0, 64), Vector3.UnitX, 2000) ?? 0) - 500) < 0.01f);

// ---------------------------------------------------------------- throw model
var model = new ThrowModel();
var (p0, v0) = model.Launch(new ThrowSpec(Vector3.Zero, 0, 0, Technique.Stand, Click.Left));
var (pitch, _) = MathUtil.Angles(v0);
Check("standing throw leaves 10° above the crosshair", MathF.Abs(pitch - (-10f)) < 0.01f, $"pitch {pitch:0.00}");
Check("left click speed = 675", MathF.Abs(v0.Length() - 675f) < 0.1f, $"{v0.Length():0.0}");
var (_, vr) = model.Launch(new ThrowSpec(Vector3.Zero, 0, 0, Technique.Stand, Click.Right));
Check("right click speed = 30%", MathF.Abs(vr.Length() - 202.5f) < 0.1f, $"{vr.Length():0.0}");
var (_, vj) = model.Launch(new ThrowSpec(Vector3.Zero, 0, 0, Technique.JumpThrow, Click.Left));
Check("jumpthrow adds the jump speed", MathF.Abs(vj.Z - v0.Z - 218.86f * 1.25f) < 0.1f);

// ---------------------------------------------------------------- the hard-coded formula reproduces real CS2 throws
// Recorded on 2026-12-13 (de_mirage): eye, pitch, yaw, strength, player velocity, on ground, ducking → actual launch.
var realThrows = new (Vector3 Eye, float Pitch, float Yaw, float Str, Vector3 PV, bool Ground, bool Duck, Vector3 Pos, Vector3 Vel, string Name)[]
{
    (new(1316.1431f, -788.63403f, -104f), -44.694767f, -149.29852f, 1f, new(-208.15654f, -128.10626f, 0f), true, false,
     new(1307.2501f, -793.91455f, -91.79213f), new(-635.36523f, -382.9053f, 515.0196f), "running throw"),
    (new(1180.3538f, -976.4648f, -162.25f), -11.052873f, -147.01888f, 1f, new(-25.1719f, -16.32814f, 176.40744f), false, false,
     new(1169.0635f, -983.7919f, -167.30806f), new(-564.13086f, -366.07806f, 502.50208f), "jumpthrow, late release"),
    (new(876.20264f, -1056.7161f, -168.53125f), -38.3738f, -141.1461f, 1f, new(0f, 0f, 129.72775f), false, true,
     new(867.25635f, -1063.923f, -177.67589f), new(-377.4226f, -304.04053f, 747.31177f), "crouched jumpthrow"),
};
{
    // Released 0.238 s after the jumpthrow point (20:50:04 log): the game used the real velocity, no rewind.
    var (_, late) = model.Predict(Vector3.Zero, 0, 0, 1f, new Vector3(0, 0, 28.8f), onGround: false);
    var (_, level) = model.Predict(Vector3.Zero, 0, 0, 1f, Vector3.Zero);
    Check("late jumpthrow is not rewound", MathF.Abs(late.Z - level.Z - 28.8f * 1.25f) < 0.01f);
}
foreach (var t in realThrows)
{
    var (pp, pv) = model.Predict(t.Eye, t.Pitch, t.Yaw, t.Str, t.PV, t.Ground, t.Duck);
    float dv = Vector3.Distance(pv, t.Vel), dp = Vector3.Distance(pp, t.Pos);
    Check($"real throw reproduced: {t.Name}", dv < 0.1f && dp < 0.1f, $"off by {dv:0.00} u/s, {dp:0.00} u");
}

// ---------------------------------------------------------------- ballistic aiming hits the target (no bounces)
var cfg = new UtilityFinderConfig();
var store = new MapStore();
var searcher = new Searcher(cfg, null!, model, store);
var target = new Vector3(900, 300, 40);
foreach (var tech in new[] { Technique.Stand, Technique.RunJumpThrow })
{
    var baseSpec = new ThrowSpec(Vector3.Zero, 0, 0, tech, Click.Left);
    var aims = searcher.BallisticAims(baseSpec, target).ToList();
    float best = float.MaxValue;
    foreach (var (ap, ay) in aims)
    {
        var (pos, vel) = model.Launch(baseSpec.WithAngles(ap, ay));
        // integrate to the target's horizontal distance
        float dt = 1f / 512f, tt = 0;
        var p = pos; var v = vel;
        while (MathUtil.Horizontal(p - pos) < MathUtil.Horizontal(target - pos) && tt < 8)
        {
            v.Z -= 320f * dt; p += v * dt; tt += dt;
        }
        best = MathF.Min(best, Vector3.Distance(p, target));
    }
    Check($"ballistic aim ({tech}) reaches target", aims.Count >= 1 && best < 6f, $"{aims.Count} solutions, closest {best:0.0} u");
}

// ---------------------------------------------------------------- spot sampling inside a polygon
var setup = new SearchSetup { Nade = NadeType.Smoke, Target = target };
setup.Areas.Add(new ThrowArea { Closed = true, Corners = [new V(0, 0, 0), new V(200, 0, 0), new V(200, 200, 0), new V(0, 200, 0)] });
var spots = searcher.SampleSpots(setup);
Check("spots sampled inside the area", spots.Count > 0 && spots.All(s => s.X >= 0 && s.X <= 200 && s.Y >= 0 && s.Y <= 200), $"{spots.Count} spots");

// ---------------------------------------------------------------- ranking
Check("log score floor/ceil", Ranker.LogScore(0.05f, 0.05f, 1f) == 0 && Ranker.LogScore(1f, 0.05f, 1f) == 100);
Check("log score middle", MathF.Abs(Ranker.LogScore(MathF.Sqrt(0.05f), 0.05f, 1f) - 50f) < 0.1f);
var r1 = new LineupResult { Tech = Technique.Stand, Click = Click.Left, Precision = 80, TimingScore = 90, TimingKnown = true, Feet = new V(0, 0, 0) };
var r2 = new LineupResult { Tech = Technique.Stand, Click = Click.Left, Precision = 79, TimingScore = 90, TimingKnown = true, Feet = new V(2, 0, 0) };
var r3 = new LineupResult { Tech = Technique.WalkJumpThrow, Click = Click.Right, Precision = 30, TimingScore = 0, TimingKnown = true };
var ranked = Ranker.Rank([r2, r3, r1], cfg);
Check("rank keeps late lineups last, drops duplicates", ranked.Count == 2 && ranked[0] == r1 && ranked[1] == r3, $"{ranked.Count} left");
var easy = new LineupResult { Tech = Technique.JumpThrow, Click = Click.Left, Precision = 60, TimingScore = 50, TimingKnown = true,
    RefType = RefKind.Corner, RefScore = 100, SpotKind = SpotKind.Corner, Feet = new V(500, 0, 0) };
var pixel = new LineupResult { Tech = Technique.JumpThrow, Click = Click.Left, Precision = 60, TimingScore = 50, TimingKnown = true, Feet = new V(900, 0, 0) };
var rim = new LineupResult { Tech = Technique.JumpThrow, Click = Click.Left, Precision = 0, TimingScore = 50, TimingKnown = true,
    RefType = RefKind.Corner, RefScore = 100, SpotKind = SpotKind.Corner, Feet = new V(1300, 0, 0) };
var rankedEase = Ranker.Rank([pixel, rim, easy], cfg);
Check("rank prefers a corner from a corner spot over a pixel aim", rankedEase[0] == easy && Ranker.EaseScore(easy) == 100f && Ranker.EaseScore(pixel) == 0f);
Check("rank pushes zero-precision lineups down", rankedEase[^1] == rim);

// ---------------------------------------------------------------- nav + timing
var navFile = Path.Combine(tmp, "test.nav.json");
File.WriteAllText(navFile, """
{ "areas": [
  { "id": 1, "center": [0, 0, 0],    "connections": [2] },
  { "id": 2, "center": [1000, 0, 0], "connections": [1, 3] },
  { "id": 3, "center": [2000, 0, 0], "connections": [2] }
] }
""");
var nav = NavGraph.Load(navFile);
var field = nav.DistancesFrom(new Vector3(0, 0, 0));
Check("nav path distance", MathF.Abs(field[2] - 2000f) < 0.01f, $"{field[2]}");

File.Copy(triFile, Path.Combine(tmp, "map1.tri"));
File.Copy(navFile, Path.Combine(tmp, "map1.nav.json"));
store.LoadAsync(tmp, "map1");
for (int i = 0; i < 100 && store.Nav is null; i++) Thread.Sleep(20);
var smokeSetup = new SearchSetup { Nade = NadeType.Smoke, Side = Side.T, Target = new Vector3(1000, 0, 0) };
var timing = Timing.Build(smokeSetup, store, [new Vector3(0, 0, 0)], [new Vector3(2000, 0, 0)], cfg);
Check("timing built", timing.Known, timing.Note);
var res = new LineupResult { Tech = Technique.Stand, Flight = 2f, AnchoredSides = 0 };
timing.Apply(res, model);
Check("smoke deploy time = setup + flight + bloom", MathF.Abs(res.DeployBest - (cfg.SetupFree + 2f + cfg.SmokeBloom)) < 0.01f, $"{res.DeployBest:0.00}s, ref {res.RefBest:0.00}s");

// ---------------------------------------------------------------- annotation export
var gameDir = Path.Combine(tmp, "game");
var lineup = new LineupResult { Feet = new V(1, 2, 3), Pitch = -20, Yaw = 45, Tech = Technique.JumpThrow, Click = Click.Left, Detonation = new V(900, 300, 40) };
var file = Exporter.WriteAnnotations(gameDir, "de_test", [(setup, lineup)], bvh);
var text = File.ReadAllText(file);
Check("annotation file has the 3 nodes", text.Contains("SubType = \"main\"") && text.Contains("SubType = \"aim_target\"") && text.Contains("SubType = \"destination\""));
Check("annotation braces balanced", text.Count(c => c == '{') == text.Count(c => c == '}'));
Check("guides: the console command names the map, the menu the guide", Exporter.HowToLoad("de_test") is [var pickIt, var loadIt] && pickIt.EndsWith("Local Storage: uf_de_test") && loadIt.EndsWith("annotation_load de_test"));
Check("annotation path", file.EndsWith(Path.Combine("annotations", "local", "uf_de_test", "uf_de_test.txt")));
{
    // the game's own folder: found through Steam's list of libraries, never the server's
    var steam = Path.Combine(tmp, "steam"); var lib = Path.Combine(tmp, "my library"); var own = Path.Combine(lib, "steamapps", "common", "Counter-Strike Global Offensive", "game");
    Directory.CreateDirectory(Path.Combine(steam, "steamapps")); Directory.CreateDirectory(Path.Combine(own, "csgo")); File.WriteAllText(Path.Combine(own, "csgo", "gameinfo.gi"), "");
    File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), $"\"libraryfolders\"\n{{\n\t\"0\"\n\t{{\n\t\t\"path\"\t\t\"{steam.Replace("\\", "\\\\")}\"\n\t}}\n\t\"1\"\n\t{{\n\t\t\"path\"\t\t\"{lib.Replace("\\", "\\\\")}\"\n\t}}\n}}");
    var libs = GameFolder.Libraries(steam);
    Check("guides: Steam's libraries are read", libs.Count == 2 && libs[0] == steam && libs[1] == lib && GameFolder.IsGame(own) && !GameFolder.IsGame(steam), string.Join(" | ", libs));
    var put = GameFolder.Put(file, own, "de_test"); GameFolder.Put(file, own, "de_test");
    Check("guides: copied to where the game loads them", put == Path.Combine(own, "csgo", "annotations", "local", "uf_de_test", "uf_de_test.txt") && File.ReadAllText(put) == text, put);
    var mine = GameFolder.Find(gameDir);
    Check("guides: the CS2 on this PC is not the server", mine is null || GameFolder.IsGame(mine) && mine.Contains("Counter-Strike Global Offensive") , mine ?? "no CS2 here");
}
Check("annotation jumpthrow flag", text.Contains("JumpThrow = true"));
{
    // the guide shows what the plugin shows: read it back and put it together as the game does
    var run = new LineupResult { StepFrom = new V(0, 0, 0), StepLeft = 40, RunStart = new V(0, 40, 0), Feet = new V(60, 40, 0), Pitch = -18, Yaw = 0, Tech = Technique.RunJumpThrow, Click = Click.Left,
        Detonation = new V(900, 300, 40), RefType = RefKind.Corner, RefNote = "corner of the roof", RefPoint = new V(600, 0, 259), SpotKind = SpotKind.Corner, SpotNote = "corner of the garage door",
        StepNote = "edge", StepPoint = new V(600, 40, 259), StepLineA = new V(600, 40, 220), StepLineB = new V(600, 40, 300), ReleaseNote = "edge", ReleaseDist = 50, ReleasePoint = new V(600, 40, 240),
        ReleaseLineA = new V(600, 0, 240), ReleaseLineB = new V(600, 90, 240), EdgesTraced = true };
    Ray open = (_, dir, max) => null, floor = (p, dir, max) => dir.Z < -1e-4f && p.Z / -dir.Z is var d && d >= 0 && d <= max ? d : null;
    List<(string type, string sub, Vector3 pos, Vector3 ang, Vector3 off, Vector3? turn, bool face, string title, string desc, int size, float seen)> Read(Guide g)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return g.ToString().Split("MapAnnotationNode").Skip(1).Select(n =>
        {
            string One(string key, int skip = 0) => System.Text.RegularExpressions.Regex.Matches(n, $@"\b{key} = (.*)")[skip].Groups[1].Value.Trim().Trim('"');
            Vector3 Vec(string key) => One(key).Trim('[', ']', ' ').Split(',').Select(v => float.Parse(v, inv)).ToArray() is var a ? new(a[0], a[1], a[2]) : default;
            return (One("Type"), One("SubType"), Vec("Position"), Vec("Angles"), Vec("TextPositionOffset"), n.Contains("TextAngleOverride") ? Vec("TextAngleOverride") : (Vector3?)null,
                One("TextFacePlayer") == "true", One("Text"), One("Text", 1), int.Parse(One("FontSize", 1)), float.Parse(One("FadeInDist", 1), inv));
        }).ToList();
    }
    (Vector3 x, Vector3 y, Vector3 z) Axes(float p, float y, float r)
    {
        var f = MathUtil.Forward(p, y); var left = Guide.TextUp((p, y, r));
        return (f, left, Vector3.Cross(f, left));
    }
    var g1 = new Guide("de_test", floor); g1.Add(setup, run, 0);
    var nodes = Read(g1);
    var aimNode = nodes.Single(n => n.sub == "aim_target");
    var eye1 = new Vector3(0, 0, run.AimEyeHeight); var look = MathUtil.Forward(run.Pitch, run.Yaw);
    Check("guide: the aim marker is 100 u in front of the eye, where its size is meant for", Vector3.Distance(aimNode.pos, eye1 + look * 100f) < 0.01f, $"{aimNode.pos}");
    Check("guide: the steps are the plugin's, one a line", aimNode.desc.StartsWith("STAND: corner of the garage door\\nAIM: ") && aimNode.desc.Contains("\\n→ STEP LEFT (A), mouse still, stop at line 1\\n→ RUN (W) straight ahead\\n→ JUMPTHROW at line 2\\n→ LEFT CLICK"), aimNode.desc);
    Check("guide: lines of 44 letters at most", aimNode.desc.Split("\\n").All(l => l.Length <= 44) && aimNode.size == 75);
    // the steps hang down from their point: their lower edge stays clear of the crosshair
    float low = aimNode.off.Z - Guide.Height(aimNode.desc.Replace("\\n", "\n"), aimNode.size);
    Check("guide: the steps are over the crosshair, never on it", low is > 7f and < 12f && MathF.Abs(aimNode.off.X) < 0.01f, $"{low:0.0}");
    // full strength within "seen" of their Position, gone 50 u on
    var texts = nodes.Where(n => n.type == "text").ToList();
    Vector3[] way = [new(0, 0, 0), new(0, 40, 0), new(50, 40, 0)];
    Check("guide: the lines show all along the way of the lineup", way.All(p => texts.All(n => n.pos == default && Vector3.Distance(p, n.pos) < n.seen)), $"{texts[0].seen:0}");
    {
        var raw = g1.ToString().Split("MapAnnotationNode").Skip(1).ToList();
        string Of(string n, string key) => System.Text.RegularExpressions.Regex.Match(n, $@"\b{key} = ""(.*)""").Groups[1].Value;
        var aimId = Of(raw.Single(n => Of(n, "SubType") == "aim_target"), "Id");
        Check("guide: texts and lines hide with the grenade's own markers", aimId.Length == 36 && raw.Where(n => Of(n, "Type") == "text").All(n => Of(n, "MasterNodeId") == aimId));
        Check("guide: every marker knows its grenade", raw.Where(n => Of(n, "Type") == "grenade").All(n => Of(n, "GrenadeType") == "smoke"));
    }
    foreach (var say in new[] { "1: STOP", "2: THROW", "STOP here, 40 u left", "JUMPTHROW here, 50 u in" }) Check($"guide: {say}", nodes.Count(n => n.desc == say && n.face) == 1);
    Check("guide: no letters larger than the game's own guides have", nodes.Where(n => n.desc.Length > 0 && n.face).All(n => n.size <= 125), $"{nodes.Where(n => n.face).Max(n => n.size)}");
    // the throw line, put together as the game does it: angles (180 - z, y + 90, -x - 90) of the override, half a line down from its point
    var bars = nodes.Where(n => n.turn is not null).Select(n =>
    {
        var o = n.turn!.Value; var (x, y, _) = Axes(180f - o.Z, o.Y + 90f, -o.X - 90f);
        float len = n.desc.Length * Draw.BlockWidth * n.size * Guide.Px, high = Draw.BlockHeight * n.size * Guide.Px;
        var c = n.pos + n.off - y * high / 2;
        return (a: c - x * len / 2, b: c + x * len / 2, high, n.desc);
    }).ToList();
    bool Has(Vector3 a, Vector3 b, float off) => bars.Any(l => l.high < 4f && (Vector3.Distance(l.a, a) < off && Vector3.Distance(l.b, b) < off || Vector3.Distance(l.a, b) < off && Vector3.Distance(l.b, a) < off));
    Check("guide: the line to throw at is on its edge", Has(new(600, 0, 240), new(600, 90, 240), 5.5f), string.Join(" | ", bars.Select(b => $"{b.a:0} {b.b:0}")));
    Check("guide: the line to stop at is on its edge", Has(new(600, 40, 220), new(600, 40, 300), 5.5f));
    Check("guide: the way is on the floor", Has(new(0, 0, 1.5f), new(0, 40, 1.5f), 1.5f) && Has(new(0, 40, 1.5f), new(50, 40, 1.5f), 1.5f));
    Check("guide: a bar is no longer than a text may be", bars.All(b => b.desc.Length <= 160));
    foreach (var t in new[] { (10f, 20f, 90f), (-35f, 200f, 60f), (0f, -70f, 100f) })
    {
        var o = Guide.Override(t); var (a, b) = (Axes(t.Item1, t.Item2, t.Item3), Axes(180f - o.Z, o.Y + 90f, -o.X - 90f));
        Check($"guide: the game turns a text the way the plugin does {t}", Vector3.Distance(a.x, b.x) < 1e-3f && Vector3.Distance(a.y, b.y) < 1e-3f && Vector3.Distance(a.z, b.z) < 1e-3f);
    }
    // a wall 50 u ahead: marker and steps stay in front of it
    Ray wall = (p, dir, max) => dir.X > 1e-4f && (50f - p.X) / dir.X is var d && d >= 0 && d <= max ? d : null;
    var g2 = new Guide("de_test", wall); g2.Add(setup, run, 0);
    var tight = Read(g2).Single(n => n.sub == "aim_target");
    var corner = tight.pos + MathUtil.Forward(run.Pitch, 0) * tight.off.X + Vector3.Cross(MathUtil.Forward(run.Pitch, 0), Vector3.UnitY) * tight.off.Z;
    Check("guide: in front of a near wall, not in it", tight.pos.X < 50f && corner.X < 50f && tight.size is > 15 and < 60, $"{tight.pos} {corner} {tight.size}");
    // many lineups: all of them are in it, the lines only where there is room for them
    var g3 = new Guide("de_test", open); for (int i = 0; i < 40; i++) g3.Add(setup, run, 39 - i);
    Check("guide: 40 lineups fit", g3.Count <= Guide.MaxNodes && Read(g3) is var many && many.Take(120).All(n => n.type == "grenade") && many.Count(n => n.sub == "aim_target") == 40 && many.Count > 120, $"{g3.Count}");
}

// ---------------------------------------------------------------- real map data vs awpy's own visibility checker
var repo = AppContext.BaseDirectory;
while (repo is not null && !File.Exists(Path.Combine(repo, "UtilityFinder.sln"))) repo = Path.GetDirectoryName(repo);
foreach (var refFile in repo is null ? [] : Directory.GetFiles(Path.Combine(repo, "tests"), "los_reference_*.json"))
{
    var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(refFile)).RootElement;
    var mapName = doc.GetProperty("map").GetString()!;
    var triPath = Path.Combine(repo!, "mapdata", mapName + ".tri");
    var navPath = Path.Combine(repo!, "mapdata", mapName + ".nav.json");
    if (!File.Exists(triPath)) { Console.WriteLine($"SKIP  {mapName}: no mapdata"); continue; }
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var mapBvh = Bvh.Load(triPath);
    var loadMs = sw.ElapsedMilliseconds;
    Vector3 P(System.Text.Json.JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());
    int agree = 0, total = 0;
    sw.Restart();
    foreach (var pair in doc.GetProperty("pairs").EnumerateArray())
    {
        total++;
        if (mapBvh.LineOfSight(P(pair.GetProperty("a")), P(pair.GetProperty("b"))) == pair.GetProperty("visible").GetBoolean()) agree++;
    }
    var rayMs = sw.Elapsed.TotalMilliseconds / Math.Max(1, total);
    Check($"{mapName}: LOS agrees with awpy", agree >= total * 0.98, $"{agree}/{total} agree, {mapBvh.TriangleCount:N0} tris, BVH build {loadMs} ms, {rayMs:0.000} ms/ray");

    var mapNav = NavGraph.Load(navPath);
    var reach = mapNav.DistancesFrom(mapNav.Centers[0]);
    int reachable = reach.Count(float.IsFinite);
    Check($"{mapName}: nav mostly connected", reachable > mapNav.Count * 0.8, $"{reachable}/{mapNav.Count} areas reachable from area 0");
    // Every nav area should have a floor just below it.
    int floored = mapNav.Centers.Count(c => mapBvh.FloorBelow(c + new Vector3(0, 0, 16), 64) is { } z && MathF.Abs(z - c.Z) < 24);
    Check($"{mapName}: collision floor under nav areas", floored > mapNav.Count * 0.9, $"{floored}/{mapNav.Count}");
}

// ---------------------------------------------------------------- reference search on de_mirage (FastSim, edges, spots)
var repoRoot = AppContext.BaseDirectory;
while (repoRoot is not null && !File.Exists(Path.Combine(repoRoot, "UtilityFinder.sln"))) repoRoot = Path.GetDirectoryName(repoRoot);
if (repoRoot is { } root && File.Exists(Path.Combine(root, "mapdata", "de_mirage.tri")))
{
    var (n, median, _, within, us) = FastSimLab.Compare(root, false);
    Check("FastSim lands real smokes like the engine", median < 6f && within >= 22, $"median {median:0.0} u, {within}/{n} within 24 u, {us:0} µs per throw");

    var mBvh = Bvh.Load(Path.Combine(root, "mapdata", "de_mirage.tri"));
    // the game's own collision, split by who hits it (tools/UtilityFinder.MapTool); older data has only the one mesh
    Bvh Companion(string ext) => File.Exists(Path.Combine(root, "mapdata", "de_mirage" + ext)) ? Bvh.Load(Path.Combine(root, "mapdata", "de_mirage" + ext)) : mBvh;
    var pBvh = Companion(".player.tri");
    var sBvh = Companion(".sight.tri");
    var feats = new MapFeatures(sBvh);
    Check("map edges extracted", feats.Edges.Count > 10000, $"{feats.Edges.Count} edges");
    // The user's own working jumpthrow spot on T spawn: a sky corner within 2.5° of the aim they used.
    var refs = AimRefFinder.Find(feats, sBvh, new Vector3(870.2f, -1036f, -260.7f + 64f), new AimCone(-142.19f, 20f, -60f, 0f), 1000);
    // the game's mesh leaves a hairline gap at that roof corner: a corner, or two sky edges that meet within 0.5°
    var near = refs.Where(r => r.Note.Contains("sky") && (r.Kind == RefKind.Corner && r.Score >= 80 ||
                               r.Kind == RefKind.Intersection && r.Score >= 60 && r.Note.Contains("extended 0.")) &&
                               MathF.Abs(r.Pitch + 33.93f) < 2.5f && MathF.Abs(MathUtil.NormalizeYaw(r.Yaw + 142.19f)) < 2.5f).ToList();
    Check("aim references: sky corner near a known lineup", near.Count > 0, $"{refs.Count} references, {near.Count} sky corners nearby");
    var area = new List<Vector3> { new(688, -1016.6f, -260), new(658, -1219.2f, -260), new(1256, -1234.3f, -260), new(1256, -981.8f, -260) };
    var spotList = SpotFinder.Find(pBvh, area, 16f, 400);
    Check("spots: corners and walls found, player fits on every spot",
        spotList.Any(x => x.Kind == SpotKind.Corner) && spotList.Count(x => x.Kind == SpotKind.Wall) > 10 &&
        spotList.Where(x => x.Kind == SpotKind.Free).All(x => SpotFinder.Fits(pBvh, x.Feet)),
        string.Join(", ", spotList.GroupBy(x => x.Kind).Select(g => $"{g.Count()} {g.Key}")));

    // Aim scan from the wall the user lines up on: finds a forgiving texture aim (no geometry reference needed).
    var tgtS = new Vector3(-915.4f, -2397.2f, -168f);
    var wallSpot = spotList.Where(x => x.Kind == SpotKind.Wall).OrderBy(x => Vector2.Distance(new(x.Feet.X, x.Feet.Y), new(974, -1032))).First();
    var cfgS = new UtilityFinderConfig { Techniques = [Technique.JumpThrow] };
    var scr = new RefScreen(mBvh, feats, new ThrowModel(), cfgS, pBvh, sBvh);
    var scanC = scr.Run([wallSpot], NadeType.Smoke, tgtS, q => Vector3.Distance(q, tgtS) <= 24f, 24f, () => false);
    var best = scanC.Where(c => c.Ref.Kind == RefKind.Surface).OrderByDescending(c => c.Robust).FirstOrDefault();
    Check("aim scan: forgiving texture aim from a wall spot", best is { Robust: >= 0.8f },
        best is null ? $"{scanC.Count} candidates" : FormattableString.Invariant($"({wallSpot.Feet.X:0} {wallSpot.Feet.Y:0}) pitch {best.Spec.Pitch:0.00} yaw {best.Spec.Yaw:0.00} robust {best.Robust:0.00}, {best.Ref.Note}"));

    // Standing area: where the player can stand with the same aim and still land it; walls cut it off.
    if (best is not null)
    {
        var standArea = scr.PosWindow(NadeType.Smoke, best.Spec, best.Spot.Feet, best.Ref.Point, q => Vector3.Distance(q, tgtS) <= 24f, crouch: best.Crouch);
        var reach = standArea.Select(v => MathUtil.Horizontal(v - best.Spot.Feet)).ToList();
        Check("standing area: an outline around the spot, cut off by the wall", standArea.Count == 16 && reach.Max() >= 2f && reach.Min() <= 1f,
            FormattableString.Invariant($"reach {reach.Min():0}..{reach.Max():0} u: {string.Join(" ", reach.Select(x => x.ToString("0")))}"));
    }

    // The early stop never cuts a throw that comes down within its margin: same landings with and without it.
    var tmS = new ThrowModel();
    var plain = new FastSim(mBvh) { Hull = 0, MaxSeconds = 12f };
    var cut = new FastSim(mBvh) { Hull = 0, MaxSeconds = 12f, AbortTarget = tgtS, AbortMargin = 300f };
    int near300 = 0, lost = 0, aborted = 0;
    for (float p = -80f; p <= 12f; p += 2f)
    for (float y = -170f; y <= -115f; y += 2f)
    {
        var (pa, va) = tmS.Launch(new ThrowSpec(wallSpot.Feet, p, y, Technique.JumpThrow, Click.Left));
        var a = plain.Run(NadeType.Smoke, pa, va);
        var b = cut.Run(NadeType.Smoke, pa, va);
        if (!b.Detonated && a.Detonated) aborted++;
        if (a.Detonated && Vector2.Distance(new(a.Position.X, a.Position.Y), new(tgtS.X, tgtS.Y)) <= 300f)
        {
            near300++;
            if (!b.Detonated || b.Position != a.Position) lost++;
        }
    }
    Check("FastSim early stop keeps every landing near the target", lost == 0 && near300 > 0, $"{near300} near, {lost} lost, {aborted} stopped early");
}

// FastSim against the engine: the same start, the same resting place.
{
    var rootE = AppContext.BaseDirectory;
    while (rootE is not null && !File.Exists(Path.Combine(rootE, "UtilityFinder.sln"))) rootE = Path.GetDirectoryName(rootE);
    var landingsE = rootE is null ? "" : Path.Combine(rootE, "tests", "UtilityFinder.Checks", "engine-landings.txt");
    if (File.Exists(landingsE))
    {
        var offsE = new List<float>(); var worstE = "";
        foreach (var mapE in File.ReadLines(landingsE).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(' ')).GroupBy(l => l[0]))
        {
            var simE = new FastSim(Bvh.Load(Path.Combine(rootE!, "mapdata", mapE.Key + ".tri")));
            foreach (var l in mapE)
            {
                Vector3 At(int i) => new(float.Parse(l[i], System.Globalization.CultureInfo.InvariantCulture), float.Parse(l[i + 1], System.Globalization.CultureInfo.InvariantCulture), float.Parse(l[i + 2], System.Globalization.CultureInfo.InvariantCulture));
                float off = Vector3.Distance(simE.Run(NadeType.Smoke, At(1), At(4)).Position, At(7));
                if (offsE.Count == 0 || off > offsE.Max()) worstE = FormattableString.Invariant($"{off:0.0} u");
                offsE.Add(off);
            }
        }
        offsE.Sort();
        Check("FastSim lands where the engine does: half within 0.2 u, 9 of 10 within 3 u", offsE[offsE.Count / 2] < 0.2f && offsE.Count(o => o < 3f) >= offsE.Count * 0.9f,
            FormattableString.Invariant($"{offsE.Count} throws, median {offsE[offsE.Count / 2]:0.00} u, {offsE.Count(o => o < 3f)} within 3 u, worst {worstE}"));
    }
    // HE and molotovs made by the game's own factories (2026-12-21): where and when they go off
    var nadesE = rootE is null ? "" : Path.Combine(rootE, "tests", "UtilityFinder.Checks", "engine-nades.txt");
    if (File.Exists(nadesE))
        foreach (var kind in new[] { NadeType.HE, NadeType.Molly })
        {
            var offs = new List<float>(); var times = new List<float>(); var worst = "";
            foreach (var mapE in File.ReadLines(nadesE).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(' ')).Where(l => l[1] == kind.ToString()).GroupBy(l => l[0]))
            {
                var simE = new FastSim(Bvh.Load(Path.Combine(rootE!, "mapdata", mapE.Key + ".tri")));
                foreach (var l in mapE)
                {
                    float F(int i) => float.Parse(l[i], System.Globalization.CultureInfo.InvariantCulture);
                    Vector3 At(int i) => new(F(i), F(i + 1), F(i + 2));
                    var r = simE.Run(kind, At(2), At(5));
                    float off = Vector3.Distance(r.Position, At(8));
                    if (offs.Count == 0 || off > offs.Max()) worst = FormattableString.Invariant($"{off:0.0} u ({r.Time:0.00} s, engine {F(11):0.00} s)");
                    offs.Add(off); times.Add(MathF.Abs(r.Time - F(11)));
                }
            }
            offs.Sort(); times.Sort();
            Check($"FastSim sets off a {kind.Label()} where and when the engine does: half within 1 u and 1 tick, 9 of 10 within 8 u",
                offs[offs.Count / 2] < 1f && times[times.Count / 2] <= 1.01f / 64f && offs.Count(o => o < 8f) >= offs.Count * 0.9f,
                FormattableString.Invariant($"{offs.Count} throws, median {offs[offs.Count / 2]:0.00} u and {times[times.Count / 2] * 64f:0.0} ticks, {offs.Count(o => o < 8f)} within 8 u, worst {worst}"));
        }
}

// HE damage and molotov fires (de_nuke test server, 2026-12-21)
if (Part("a"))
{
    // HE 40 u above the ground, players without armor on the ground 24..216 u away: health they lost
    int[] lost = [95, 83, 81, 68, 56, 45, 34, 25, 17];
    var errs = lost.Select((hp, i) => Blast.Damage(new Vector3(0, 0, 40), new Vector3(24 * (i + 1), 0, 0)) - hp).ToList();
    Check("HE damage: as measured, 8 of 9 within 2 HP, all within 6", errs.Count(e => MathF.Abs(e) <= 2f) >= 8 && errs.All(e => MathF.Abs(e) <= 6f),
        string.Join(" ", errs.Select(e => e.ToString("+0.0;-0.0", System.Globalization.CultureInfo.InvariantCulture))));
    Check("HE damage spheres: 80/60/40/20 HP at 74/116/156/208 u from the chest",
        MathF.Abs(Blast.Radius(80) - 74) < 2 && MathF.Abs(Blast.Radius(60) - 116) < 2 && MathF.Abs(Blast.Radius(40) - 156) < 2 && MathF.Abs(Blast.Radius(20) - 208) < 2,
        FormattableString.Invariant($"{Blast.Radius(80):0} {Blast.Radius(60):0} {Blast.Radius(40):0} {Blast.Radius(20):0}"));

    var rootF = AppContext.BaseDirectory;
    while (rootF is not null && !File.Exists(Path.Combine(rootF, "UtilityFinder.sln"))) rootF = Path.GetDirectoryName(rootF);
    var burnsF = rootF is null ? "" : Path.Combine(rootF, "tests", "UtilityFinder.Checks", "fire-burns.txt");
    if (File.Exists(burnsF))
    {
        int wrongBurn = 0, missed = 0, n = 0, farMiss = 0;
        foreach (var l in File.ReadLines(burnsF).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(' ')))
        {
            float F(int i) => float.Parse(l[i], System.Globalization.CultureInfo.InvariantCulture);
            bool inc = l[0] == "inc";
            var feet = new Vector3(F(1), F(2), F(3));
            bool hurt = l[4] == "1";
            var flames = Enumerable.Range(0, (l.Length - 5) / 3).Select(k => new Vector3(F(5 + 3 * k), F(6 + 3 * k), F(7 + 3 * k))).ToList();
            bool says = Fire.Burns(flames, feet, inc);
            n++;
            if (says && !hurt) wrongBurn++;
            if (!says && hurt)
            {
                missed++;
                // how far the body was from the nearest flame: the rule keeps a little room, so only right at its edge
                float box = flames.Min(f => new Vector2(MathF.Max(MathF.Abs(feet.X - f.X) - Fire.HalfWidth, 0), MathF.Max(MathF.Abs(feet.Y - f.Y) - Fire.HalfWidth, 0)).Length());
                if (box > Fire.Reach(inc) + 2f) farMiss++;
            }
        }
        Check("fire: nobody the rule sets on fire stayed unhurt; it leaves out only some burned within 2 u of its edge", n > 150 && wrongBurn == 0 && missed <= 6 && farMiss == 0,
            $"{n} players by real fires: {wrongBurn} said to burn but unhurt, {missed} burned but not said to");
    }

    // HE behind cover: 1480 players round real HEs, many partly behind ledges and walls
    var coverF = rootF is null ? "" : Path.Combine(rootF, "tests", "UtilityFinder.Checks", "he-cover.txt");
    if (File.Exists(coverF))
    {
        var maps = new Dictionary<string, Bvh>();
        double errWalls = 0, errOpen = 0;
        int n = 0, tooMuch = 0, hidden = 0, hiddenOk = 0;
        foreach (var l in File.ReadLines(coverF).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(' ')))
        {
            float F(int i) => float.Parse(l[i], System.Globalization.CultureInfo.InvariantCulture);
            var triF = Path.Combine(rootF!, "mapdata", l[0] + ".tri");
            if (!File.Exists(triF)) continue;
            if (!maps.TryGetValue(l[0], out var mb)) maps[l[0]] = mb = Bvh.Load(triF);
            var e = new Vector3(F(1), F(2), F(3));
            var feet = new Vector3(F(4), F(5), F(6));
            float hurt = F(7), open = Blast.Damage(e, feet);
            if (open < 8) continue;
            float said = Blast.Damage(e, feet, mb.LineOfSight);
            n++;
            errWalls += MathF.Abs(hurt - said); errOpen += MathF.Abs(hurt - open);
            if (said > hurt + 10) tooMuch++;
            if (Blast.Seen(e, feet, mb.LineOfSight) == 0) { hidden++; if (hurt <= open * 0.3f) hiddenOk++; }
        }
        Check("HE: cover (five points of the body) fits real damage behind ledges and walls, far better than open ground", n > 1000 && errWalls / n <= 3 && errOpen / n >= 3 * errWalls / n && tooMuch <= n / 50,
            FormattableString.Invariant($"{n} players: {errWalls / n:0.0} HP off on average with cover, {errOpen / n:0.0} without; {tooMuch} said 10+ HP too much; of {hidden} said to be wholly hidden {hiddenOk} lost under a third"));
        // a ledge to the waist: the feet are hidden, so a fifth less
        var sh = Blast.Seen(new Vector3(0, 0, 0), new Vector3(100, 0, 0), (a, b) => b.Z - a.Z > 20);
        Check("HE: a player whose feet alone are hidden takes 80 %", MathF.Abs(sh - 0.8f) < 1e-4f, $"{sh:0.00}");
    }

    // walls: players behind a 16 u wall from the fire (Dust2): the rule with the map's walls
    var wallsF = rootF is null ? "" : Path.Combine(rootF, "tests", "UtilityFinder.Checks", "fire-walls.txt");
    if (File.Exists(wallsF) && File.Exists(Path.Combine(rootF!, "mapdata", "de_dust2.tri")))
    {
        var dust = Bvh.Load(Path.Combine(rootF!, "mapdata", "de_dust2.tri"));
        int n = 0, wrongWall = 0, wrongFlat = 0, missedWall = 0;
        foreach (var l in File.ReadLines(wallsF).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(' ')))
        {
            float F(int i) => float.Parse(l[i], System.Globalization.CultureInfo.InvariantCulture);
            bool inc = l[0] == "inc", hurt = l[4] == "1";
            var feet = new Vector3(F(1), F(2), F(3));
            var flames = Enumerable.Range(0, (l.Length - 5) / 3).Select(k => new Vector3(F(5 + 3 * k), F(6 + 3 * k), F(7 + 3 * k))).ToList();
            n++;
            if (Fire.Burns(flames, feet, inc) && !hurt) wrongFlat++;
            bool says = Fire.Burns(flames, feet, inc, dust.LineOfSight);
            if (says && !hurt) wrongWall++;
            if (!says && hurt) missedWall++;
        }
        // (the misses: at some walls (by (45 2302), (674 777), (1135 2459)) the game burned players behind them anyway;
        // the rule stays on the safe side there: it never says a spot burns when it does not)
        Check("fire: nobody burns through a wall (with the walls the rule is right, without them it is not)", n > 80 && wrongWall == 0 && missedWall <= 12 && wrongFlat >= 30,
            $"{n} players by fires at walls: with walls {wrongWall} wrongly burning, {missedWall} missed; without walls {wrongFlat} wrongly burning");

        // corridors keep the fire together: along a 128 u corridor it reaches as far for sure as in the open only ahead of a fast throw
        var ff = new FastFire(dust);
        var rng = new Random(9);
        var corr = new Vector3(-448, -4, -0.9f);
        corr.Z = dust.FloorBelow(corr + new Vector3(0, 0, 30), 80) ?? corr.Z;
        int along = 0, across = 0;
        for (int k = 0; k < 60; k++)
        {
            var fl = ff.Spread(corr, Vector2.Zero, false, rng);
            if (Fire.Burns(fl, corr + new Vector3(0, -160, 0), false, dust.LineOfSight) && Fire.Burns(fl, corr + new Vector3(0, 160, 0), false, dust.LineOfSight)) along++;
        }
        var nukeF = Path.Combine(rootF!, "mapdata", "de_nuke.tri");
        if (File.Exists(nukeF))
        {
            var nuke = Bvh.Load(nukeF);
            var ffo = new FastFire(nuke);
            var open = new Vector3(704, 44, -415.97f);
            for (int k = 0; k < 60; k++)
            {
                var fl = ffo.Spread(open, Vector2.Zero, false, rng);
                if (Fire.Burns(fl, open + new Vector3(0, -160, 0), false) && Fire.Burns(fl, open + new Vector3(0, 160, 0), false)) across++;
            }
        }
        Check("fire spread: in a corridor both ways 160 u burn nearly always (real: 19 of 20), in the open far less", along >= 51 && across <= 42,
            $"corridor {along}/60, open {across}/60");

        // the guess where to land: two spots 340 u apart along that corridor (beside the crate half across it) can both burn for sure; in the open less so
        var inCorr = TargetShape.Of(new SearchSetup { Nade = NadeType.Molly, Target = new V(corr.X, corr.Y, corr.Z), TargetPoints = [new V(-410, corr.Y + 170, corr.Z), new V(-410, corr.Y - 170, corr.Z)] }, 64, dust)!;
        var landC = TargetShape.LandingFor(inCorr, dust, "de_dust2").Result!;
        var aimedC = inCorr.WithLanding(landC);
        string openText = "";
        float openBest = 1;
        if (File.Exists(nukeF))
        {
            var nuke = Bvh.Load(nukeF);
            var o = new Vector3(704, 44, -415.97f);
            var inOpen = TargetShape.Of(new SearchSetup { Nade = NadeType.Molly, Target = new V(o.X, o.Y, o.Z), TargetPoints = [new V(o.X, o.Y + 170, o.Z), new V(o.X, o.Y - 170, o.Z)] }, 64, nuke)!;
            openBest = TargetShape.LandingFor(inOpen, nuke, "de_nuke").Result!.Best;
            openText = FormattableString.Invariant($", open ground at best {openBest * 100:0}%");
        }
        Check("molotov guess: in a corridor two spots 340 u apart burn for sure from the middle, in the open far less",
            landC.Best >= 0.85f && openBest < landC.Best - 0.2f && MathF.Abs(aimedC.Center.Y - corr.Y) < 48 && aimedC.Contains(aimedC.Center) && !aimedC.Contains(corr + new Vector3(0, 300, 0)),
            FormattableString.Invariant($"corridor at best {landC.Best * 100:0}% at ({aimedC.Center.X:0} {aimedC.Center.Y:0}), counts from {aimedC.Accept * 100:0}%{openText}"));
    }

    // the lines of a fire's chance: one flame, burned by all fires: a loop at about the reach of the player box around it
    var one = new List<IReadOnlyList<Vector3>> { new List<Vector3> { Vector3.Zero }, new List<Vector3> { Vector3.Zero } };
    var map = Fire.Chance(one, incendiary: false)!;
    var loops = Fire.Contours(map, 0.9f);
    var ds = loops.SelectMany(c => c).Select(p => new Vector2(p.X, p.Y).Length()).ToList();
    Check("fire chance: one flame gives one closed line around it, at its reach", loops.Count == 1 && ds.Min() > Fire.MollyReach + Fire.HalfWidth - 10 && ds.Max() < (Fire.MollyReach + Fire.HalfWidth * 1.42f) + 10 &&
        Vector3.Distance(loops[0][0], loops[0][^1]) < 9f, FormattableString.Invariant($"{loops.Count} lines, {loops.Sum(c => c.Count)} points, {ds.Min():0}..{ds.Max():0} u"));
    var half = Fire.Chance([new List<Vector3> { Vector3.Zero }, new List<Vector3> { new(200, 0, 0) }], false)!;
    Check("fire chance: two fires 200 u apart are each burned half the time", Fire.Contours(half, 0.9f).Count == 0 && Fire.Contours(half, 0.5f).Count == 2);

    // a molotov's target: the spots to burn, and where landing burns them all
    var mset = new SearchSetup { Nade = NadeType.Molly, Side = Side.T, Target = new V(0, 0, 0), TargetPoints = [new V(-60, 0, 0), new V(60, 0, 0)] };
    var fire = TargetShape.Of(mset, 64)!;
    Check("molotov target: spots along the line, it lands between them", fire.Spots is { Count: >= 4 } && !fire.Incendiary && fire.Contains(new Vector3(0, 10, 0)) &&
        !fire.Contains(new Vector3(0, 80, 0)) && !fire.Contains(new Vector3(-150, 0, 0)) && !fire.Contains(new Vector3(0, 0, -100)),
        FormattableString.Invariant($"{fire.Spots?.Count} spots, middle ({fire.Center.X:0} {fire.Center.Y:0}), room {fire.Radius:0} u"));
    mset.Side = Side.CT;
    Check("molotov target: CT throws an incendiary", TargetShape.Of(mset, 64)!.Incendiary);
    var area = TargetShape.Of(new SearchSetup { Nade = NadeType.Molly, Target = new V(0, 0, 0), TargetClosed = true,
        TargetPoints = [new V(0, 0, 0), new V(120, 0, 0), new V(120, 120, 0), new V(0, 120, 0)] }, 64)!;
    Check("molotov target: an area is covered with spots, inside too", area.Spots is { Count: >= 12 } sp && sp.Any(p => MathF.Abs(p.X - 60) < 25 && MathF.Abs(p.Y - 60) < 25),
        $"{area.Spots?.Count} spots");
}

// Dust2, the top edge of the mid doors (2026-12-16): high arcs fly through the sky layer (it sits at 712 there), and the
// early stop keeps every throw that ends near the target, bounces included.
var rootD = AppContext.BaseDirectory;
while (rootD is not null && !File.Exists(Path.Combine(rootD, "UtilityFinder.sln"))) rootD = Path.GetDirectoryName(rootD);
if (rootD is not null && Part("c") && File.Exists(Path.Combine(rootD, "mapdata", "de_dust2.tri")))
{
    var dust = Bvh.Load(Path.Combine(rootD, "mapdata", "de_dust2.tri"));
    var real = new FastSim(dust).Run(NadeType.Smoke, new Vector3(435.9484f, -135.7692f, 98.67547f), new Vector3(-166.02441f, 327.51578f, 839.8749f));
    Check("dust2: a high arc passes the sky, 9 s and 8 contacts like the engine", real.Detonated && real.Time > 5f && Vector3.Distance(real.FirstImpact, new Vector3(-441, 1594, 72)) < 24f,
        FormattableString.Invariant($"first contact ({real.FirstImpact.X:0} {real.FirstImpact.Y:0} {real.FirstImpact.Z:0}), {real.Bounces} contacts, {real.Time:0.0} s"));
    var doorTop = new Vector3(-456.45f, 1597.19f, 48.29f); var tmD = new ThrowModel();
    int all = 0, close = 0, gone = 0, stopped = 0, most = 0; float longest = 0;
    var gate = new object();
    Parallel.ForEach(new Vector3[] { new(439.7f, -143.4f, -5f), new(311.7f, -335.4f, 0.6f), new(-456.3f, -719.4f, 106.5f), new(-72.3f, -623.4f, 64f), new(24f, -655f, 5f) }, feet =>
    {
        var full = new FastSim(dust) { Hull = 0, MaxSeconds = 20f };
        var early = new FastSim(dust) { Hull = 0, MaxSeconds = 12f, AbortTarget = doorTop, AbortMargin = 300f };
        foreach (var tech in new[] { Technique.JumpThrow, Technique.RunJumpThrow })
        for (float p = -88f; p <= 0f; p += 1f)
        for (float y = 80f; y <= 128f; y += 1f)
        {
            var (q, w) = tmD.Launch(new ThrowSpec(feet, p, y, tech, Click.Left));
            var a = full.Run(NadeType.Smoke, q, w); var b = early.Run(NadeType.Smoke, q, w);
            lock (gate)
            {
                all++;
                if (a.Detonated && !b.Detonated) stopped++;
                // at the door's height: what lies on the ground below can't reach it any more and is stopped on purpose
                if (!a.Detonated || a.Time > 12f || MathUtil.Horizontal(a.Position - doorTop) > 300f || a.Position.Z < doorTop.Z - 64f) continue;
                close++; most = Math.Max(most, a.Bounces); longest = MathF.Max(longest, a.Time);
                if (!b.Detonated || b.Position != a.Position) gone++;
            }
        }
    });
    Check("dust2: the early stop and the 12 s limit lose no throw that ends near the target", gone == 0 && close > 200, FormattableString.Invariant($"{all} throws, {stopped} stopped early, {close} end within 300 u (up to {most} contacts, {longest:0.0} s), {gone} lost"));
}

// The user's own smoke on those doors (2026-12-16): from a box, against its wall, crosshair on a hanging lamp without
// collision; a window 0.2° wide that only the hull sim sees. The search must find the spot and the aim.
if (rootD is not null && Part("d") && File.Exists(Path.Combine(rootD, "mapdata", "de_dust2.look")))
{
    Bvh Mesh(string ext) => Bvh.Load(Path.Combine(rootD, "mapdata", "de_dust2" + ext));
    var playerD = Mesh(".player.tri"); var sightD = Mesh(".sight.tri");
    var areaD = new List<Vector3> { new(-664, -646, 129), new(-661, -1083, 153), new(-301, -1183, 123), new(461, -1168, 0), new(510, 256, 9), new(128, 203, 40), new(-76, -448, 28), new(-333, -419, 27) };
    var his = new Vector3(364f, -627.5f, 49.6f);
    var spotD = SpotFinder.Find(playerD, areaD, 16f, 400).Where(q => Vector3.Distance(q.Feet, his) < 12f).ToList();
    Check("dust2: the wall spot on the box is searched", spotD.Any(q => q.Kind == SpotKind.Wall), string.Join(" ", spotD.Select(q => $"{q.Kind} {q.Feet}")));
    var cfgD = new UtilityFinderConfig { Techniques = [Technique.JumpThrow] };
    var lookD = new DetailFinder(MapLook.Load(Path.Combine(rootD, "mapdata", "de_dust2.look"), his - new Vector3(300), his + new Vector3(300)));
    var door = new Vector3(-456.45f, 1597.19f, 48.29f);
    var foundD = new RefScreen(Mesh(".tri"), new MapFeatures(sightD), new ThrowModel(), cfgD, playerD, sightD, lookD)
        .Run([new Spot(new Vector3(364f, -627.5f, 49.55f), SpotKind.Wall, Vector3.UnitX)], NadeType.Smoke, door, q => Vector3.Distance(q, door) <= 12f, 12f, () => false); // the real one came to rest 8.2 u from this point
    Check("dust2: finds the user's door smoke, aimed at the lamp", foundD.Any(c => MathF.Abs(c.Spec.Pitch + 25.53f) < 1f && MathF.Abs(c.Spec.Yaw - 109.94f) < 0.3f && c.Ref.Note.Contains("object")),
        string.Join("; ", foundD.Select(c => FormattableString.Invariant($"pitch {c.Spec.Pitch:0.00} yaw {c.Spec.Yaw:0.00} {c.Ref.Note}"))));
}

// long throws into the open sky, on the run (the user's Cache search of 2026-12-18, 18:43: 9 million throws, not one with an aim):
// the marks of the big crosshair are on the garage, for the aim as well as for the moment to throw
if (rootD is not null && Part("c") && File.Exists(Path.Combine(rootD, "mapdata", "de_cache.look")))
{
    string C(string ext) => Path.Combine(rootD, "mapdata", "de_cache" + ext);
    Bvh nadeC = null!, solidC = null!, sightC = null!; DetailFinder lookC = null!;
    var by = new Vector3(2042.75f, 702.19f, 1608.03f);
    Parallel.Invoke(() => nadeC = Bvh.Load(C(".tri")), () => solidC = Bvh.Load(C(".player.tri")), () => sightC = Bvh.Load(C(".sight.tri")),
        () => lookC = new DetailFinder(MapLook.Load(C(".look"), by - new Vector3(2000), by + new Vector3(2000))));
    // result #2 of 2026-12-18 23:21: flush with an invisible wall on the left, aimed 9 degrees into it. The user slid along it
    var clipC = new Vector3(2716f, -397.96875f, 1638.0312f);
    LineupResult intoC = new() { Tech = Technique.RunJumpThrow, RunStart = clipC, Feet = new Vector3(2598.154f, -416.65286f, 1639.4225f), Pitch = -57.04f, Yaw = -170.99f };
    ThrowSpec? AlongC(float yaw) => RefScreen.From(solidC, new ThrowModel(), clipC, Technique.RunJumpThrow, Click.Left, -57.04f, yaw, 93f, _ => 0f);
    Check("run-up beside a wall: no throw that runs into it", AlongC(-170.99f) is null && AlongC(-178f) is null && !RunPath.Walk(solidC, clipC, intoC.Feet.V3()));
    Check("run-up beside a wall: along it and away from it is fine", AlongC(180f) is not null && AlongC(177f) is not null && AlongC(171f) is not null);
    Check("run-up beside a wall: the live readout says so", ThrowCheck.RunBlocked(intoC, clipC, intoC.Yaw, solidC) && !ThrowCheck.RunBlocked(intoC, clipC, 177f, solidC)
        && new ThrowCheck.Result(37, 37, default, true).Verdict == ThrowCheck.Verdict.Misses);

    // results of 2026-12-27: #1 passes the corner of a concrete block with 0.03 u to spare (the user got stuck on it), #9 starts touching
    // that corner, so it can't be off towards it; #10 passes it 8 u away, #11 ends before it, #12 starts in a corner and leaves it
    ThrowSpec? PastC(float x, float y, float yaw, float dist) => RefScreen.From(solidC, new ThrowModel(), new Vector3(x, y, 1612.0312f), Technique.WalkJumpThrow, Click.Left, -0.7f, yaw, dist, _ => 0f);
    string roomC = string.Join(" ", new[] { PastC(1650, 957.96875f, -146.76277f, 139.4f), PastC(1562, 900, -143.79f, 39.9f), PastC(1626, 957.96875f, -145.21f, 109.9f), PastC(1530, 957.96875f, -141.57f, 61.9f), PastC(1737.9f, 899.9f, -149.27f, 149.9f) }.Select(q => q is null ? "no" : "yes"));
    Check("run-up past a corner: only with room to spare", roomC == "no yes yes yes yes", roomC);

    var setC = new SearchSetup { Nade = NadeType.Smoke, Radius = 8 };
    setC.SetTarget(new Vector3(-533.9f, -820.4f, 1618.3f));
    setC.TargetPoints = new[] { new Vector3(-446.6f, -1000, 1616.4f), new(-451.2f, -820, 1616.3f), new(-619.8f, -820.8f, 1620.3f), new(-637.4f, -1000, 1614.4f) }.Select(v => (V)v).ToList();
    var shapeC = TargetShape.Of(setC, 8, solidC)!;
    var featC = new MapFeatures(sightC); var modelC = new ThrowModel();
    var cfgC = new UtilityFinderConfig { Techniques = [Technique.WalkJumpThrow], CrouchJumpThrows = false, CrouchThrows = false, WalkThrows = false, RunThrows = false };
    var screenC = new RefScreen(nadeC, featC, modelC, cfgC, solidC, sightC, lookC) { Goals = shapeC.Goals };
    var gotC = screenC.UseDetails(screenC.Run([new Spot(by, SpotKind.Free)], NadeType.Smoke, shapeC.Center, shapeC.Contains, 8, () => false), NadeType.Smoke, shapeC.Center, shapeC.Contains, () => false);
    var bestC = gotC.OrderByDescending(c => c.Score).FirstOrDefault();
    Check("throws into the sky on the run: aimed and timed with the marks of the big crosshair", bestC is { Robust: > 0.5f, Ref: { Sky: true, Point: var _ }, Release.Big: true } && bestC.Ref.Note.StartsWith("the big crosshair") && bestC.Ref.TickMarks is { Count: > 0 },
        bestC is null ? "none" : FormattableString.Invariant($"{bestC.Spec.Pitch:0.00} {bestC.Spec.Yaw:0.00} robust {bestC.Robust:0.00}, {bestC.Ref.Note}, {bestC.Release?.Mark} after {bestC.Release?.Dist:0} u at {bestC.Release?.Note}"));
    var simC = new FastSim(nadeC);
    Check("throws into the sky on the run: all of them land when thrown at the mark", gotC.Count > 0 && gotC.All(c => RefScreen.From(solidC, modelC, c.Start, c.Spec.Tech, c.Spec.Click, c.Spec.Pitch, c.Spec.Yaw, c.Release!.Dist, _ => 0f) is { } sp
        && modelC.Launch(sp) is var (p0, v0) && simC.Run(NadeType.Smoke, p0, v0) is { Detonated: true } end && shapeC.Contains(end.Position)));
    if (bestC is { Release: { } cueC } && screenC.EdgeLine(bestC.Start, bestC.Spec.Pitch, bestC.Spec.Yaw, cueC) is { } lineC)
    {
        var rC = new LineupResult
        {
            Feet = bestC.Spec.Feet, RunStart = bestC.Start, Pitch = bestC.Spec.Pitch, Yaw = bestC.Spec.Yaw, Tech = bestC.Spec.Tech, Click = bestC.Spec.Click, EyeLow = 0, RefType = bestC.Ref.Kind, RefNote = bestC.Ref.Note,
            ReleaseNote = cueC.Note, ReleaseMark = cueC.Mark, ReleaseDist = cueC.Dist, ReleasePoint = cueC.Point, ReleaseLineA = lineC.a, ReleaseLineB = lineC.b, EdgesTraced = true,
        };
        var eyeC = rC.RunStart!.Value.V3() + new Vector3(0, 0, 64) + MathUtil.Forward(0, rC.Yaw) * cueC.Dist;
        var (lp, ly) = cueC.Look(rC.Pitch, rC.Yaw);
        float offC = Enumerable.Range(0, 201).Min(i => MathUtil.AngleBetween(Vector3.Lerp(lineC.a, lineC.b, i / 200f) - eyeC, MathUtil.Forward(lp, ly)));
        Check("throws into the sky on the run: the mark is on the line when it is time to throw", offC < 0.4f, $"{offC:0.00} degrees off");
        rC = System.Text.Json.JsonSerializer.Deserialize<LineupResult>(System.Text.Json.JsonSerializer.Serialize(rC))!;
        bool droppedC = rC.DropSlidAlong();
        rC.TraceEdges(featC, sightC);
        Check("throws into the sky on the run: the line stays when the map is loaded again", !droppedC && !rC.NoThrowLine && EdgeTrace.Off(rC.ReleaseLineA!.Value.V3(), rC.ReleaseLineB!.Value.V3(), cueC.Point) < 4f);
        Check("throws into the sky on the run: the texts name the mark", cueC.OnLevel is not null ? LineupText.Steps(rC).Contains("*horizontal line*") : LineupText.Steps(rC).Contains($"*{cueC.Mark}*") && LineupText.ThrowTag(rC) == $"THROW AT {cueC.Mark}" && Exporter.HowTo(rC).Contains($"the {cueC.Mark} mark of the big crosshair crosses"),
            LineupText.Steps(rC));
    }
    // the user's molotovs of 2026-12-22, 14:14: they burst in the air over a roof, its fire fell over the edge and burned the target.
    // The search asked for a burst at most 40 u over the target's own floor and found nothing in 9.9 million throws
    {
        var openM = new Vector3(-1988, 752, 2048);
        Check("molotov in the air: lights the ground up to 128 u below (real: 126 u did, 130 u did not)", new[] { 30f, 60, 90, 110, 120, 126 }.All(h => Fire.Start(openM + new Vector3(0, 0, h), nadeC) is { } st && MathF.Abs(st.Z - openM.Z) < 1f)
            && new[] { 130f, 136, 160, 220, 400 }.All(h => Fire.Start(openM + new Vector3(0, 0, h), nadeC) is null));
        var overM = new FastFire(nadeC); var rngM = new Random(5);
        // edges with their real flames below: 138 u: 6 of 9, 154 u: 5 of 16, 208 u and 240 u: none
        int Below(Vector3 at, float drop) => Enumerable.Range(0, 40).Count(_ => overM.Spread(at, Vector2.Zero, false, rngM).Any(f => f.Z < at.Z - drop + 8));
        var (b138, b154, b208, b240) = (Below(new(1406, 960, 1750), 138), Below(new(3076, -538, 1770), 154), Below(new(-1707, 717, 1822), 208), Below(new(991, 1378, 1944), 240));
        Check("fire spread: flames fall over an edge up to about 190 u down, not further", b138 > 30 && b154 > 30 && b208 <= 2 && b240 <= 2, // (in two falls, over a ledge on the way: rare)
             $"138 u: {b138}/40, 154 u: {b154}/40, 208 u: {b208}/40, 240 u: {b240}/40");

        var askM = new SearchSetup { Nade = NadeType.Molly, Side = Side.T, Target = new V(116.780136f, -156.72327f, 1611.9996f) };
        askM.Areas.Add(new ThrowArea { Closed = true, Corners = [new(1180, 800, 1608), new(1250, 800, 1608), new(1250, 880, 1608), new(1180, 880, 1608)] }); // where they stood
        var burnM = TargetShape.Of(askM, 48)!; var guessM = TargetShape.LandingFor(burnM, nadeC, "de_cache").Result!; var aimM = burnM.WithLanding(guessM);
        var fireSim = new FastSim(nadeC) { FireStart = true };
        var realM = new[] { (new Vector3(1202.3693f, 830.17535f, 1700.4974f), new Vector3(-525.35345f, -409.48672f, 382.92307f)), (new Vector3(1201.597f, 830.87976f, 1700.6454f), new Vector3(-524.02716f, -409.4724f, 389.16467f)) };
        var litM = realM.Select(q => fireSim.Run(NadeType.Molly, q.Item1, q.Item2)).ToList();
        Check("molotov in the air: the user's two count as hits, their fire starts on the roof", litM.All(q => q.Detonated && MathF.Abs(q.Position.Z - 1759) < 3 && aimM.Contains(q.Position)) && aimM.Contains(new(145.4f, 5.5f, 1835f)) && !aimM.Contains(new(145.4f, 5.5f, 1900f)),
            string.Join(" ", litM.Select(q => FormattableString.Invariant($"{q.Position:0} {guessM.At(q.Position) * 100:0}%"))));
        Check("molotov guess: the roof above the target and the ground beside it are both places to land", aimM.Goals.Any(g => g.Z > 1740) && aimM.Goals.Any(g => g.Z < 1640), string.Join(" ", aimM.Goals.Select(g => $"{g:0}")));
        var screenM = new RefScreen(nadeC, featC, modelC, new UtilityFinderConfig { Techniques = [Technique.JumpThrow], CrouchJumpThrows = false, CrouchThrows = false, WalkThrows = false, RunThrows = false }, solidC, sightC, lookC) { Goals = aimM.Goals };
        var gotM = screenM.UseDetails(screenM.Run([new Spot(new(1214.8f, 839.9f, 1608.03f), SpotKind.Free)], NadeType.Molly, aimM.Center, aimM.Contains, aimM.Radius, () => false), NadeType.Molly, aimM.Center, aimM.Contains, () => false);
        Check("molotov in the air: the search finds the user's throw from where it was made", gotM.Any(c => MathF.Abs(c.Spec.Pitch - 0.61f) < 1.5f && MathF.Abs(c.Spec.Yaw + 142.07f) < 1f && c.Robust > 0.7f),
            string.Join(" | ", gotM.OrderByDescending(c => c.Score).Take(4).Select(c => FormattableString.Invariant($"{c.Spec.Pitch:0.00} {c.Spec.Yaw:0.00} robust {c.Robust:0.00}"))));
    }
    // result #1 of 2026-12-22 on the truck: timed with a 12 u piece of a sheet's edge that was below the screen until 0.2 s before the throw
    {
        var truck = new Vector3(1895f, 871.96875f, 1726.03125f); const float pT = -78.95241f, yT = -143.34166f;
        var ticksT = screenC.TickCues(truck, pT, yT);
        Check("throws on the run: no line that is off the screen until just before the throw", !ticksT.Any(q => q.Mark == "3x" && MathF.Abs(q.Dist - 104.5f) < 4f),
            string.Join(" ", ticksT.Select(q => FormattableString.Invariant($"{q.Mark}@{q.Dist:0}"))));
        var levelT = screenC.LevelCues(truck, pT, yT, 104.5f, 60f, 8);
        var sheet = levelT.FirstOrDefault(q => Vector3.Distance(q.Point, new(1765.6f, 841.5f, 1916f)) < 2f);
        Check("throws on the run: the horizontal line of the big crosshair at the joint of the metal sheet", sheet is not null && MathF.Abs(sheet.Dist - 97.4f) < 1f,
            string.Join(" ", levelT.Select(q => FormattableString.Invariant($"{q.Dist:0.0}u at {q.Point:0}"))));
        if (sheet is not null)
        {
            var fwdT = MathUtil.Forward(0, yT); var eyeT = truck + new Vector3(0, 0, 64) + fwdT * sheet.Dist; var viewT = new BigCrosshair.View(pT, yT);
            float Height(Vector3 q) { var o = Vector3.Normalize(q - eyeT); return MathF.Abs(MathF.Asin(Vector3.Dot(o, viewT.Up))) / MathUtil.Deg; }
            Check("throws on the run: the corner and the whole line drawn there lie on the horizontal line at that moment", Height(sheet.Point) < 0.5f && Height(sheet.A!.Value) < 0.5f && Height(sheet.B!.Value) < 0.5f,
                $"{Height(sheet.Point):0.00} {Height(sheet.A!.Value):0.00} {Height(sheet.B!.Value):0.00}");
            var rT = new LineupResult { Feet = truck + fwdT * 125, RunStart = truck, Pitch = pT, Yaw = yT, Tech = Technique.RunJumpThrow, Click = Click.Left, ReleaseNote = sheet.Note, ReleaseMark = sheet.Mark, ReleaseDist = sheet.Dist,
                ReleasePoint = sheet.Point, ReleaseLineA = sheet.A!.Value, ReleaseLineB = sheet.B!.Value };
            var keptT = rT.ReleaseLineA;
            rT = System.Text.Json.JsonSerializer.Deserialize<LineupResult>(System.Text.Json.JsonSerializer.Serialize(rT))!;
            rT.TraceEdges(featC, sightC);
            Check("throws on the run: that line stays as it is when loaded again", !rT.NoThrowLine && Vector3.Distance(rT.ReleaseLineA!.Value.V3(), keptT!.Value.V3()) < 0.01f);
            Check("throws on the run: the texts say horizontal line", LineupText.Steps(rT).Contains("*horizontal line*") && LineupText.ThrowTag(rT) == "THROW AT HORIZONTAL" && Exporter.HowTo(rT).Contains("the horizontal line of the big crosshair"),
                LineupText.Steps(rT) + " | " + Exporter.HowTo(rT));
        }
    }
}

// How the user aims it: crouching, crosshair under the middle of a scaffold post (no collision), then up and throw.
if (rootD is not null && Part("d") && File.Exists(Path.Combine(rootD, "mapdata", "de_dust2.look")))
{
    Bvh MeshC(string ext) => Bvh.Load(Path.Combine(rootD, "mapdata", "de_dust2" + ext));
    var sightC2 = MeshC(".sight.tri"); var at = new Vector3(363.97f, -627.5f, 49.55f); // 2 u along the wall: from the recorded spot the post is right at the edge of what lands
    var lookC = new DetailFinder(MapLook.Load(Path.Combine(rootD, "mapdata", "de_dust2.look"), at - new Vector3(300), at + new Vector3(300)));
    var scrC = new RefScreen(MeshC(".tri"), new MapFeatures(sightC2), new ThrowModel(), new UtilityFinderConfig { Techniques = [Technique.JumpThrow] }, MeshC(".player.tri"), sightC2, lookC);
    var doorC = new Vector3(-456.45f, 1597.19f, 48.29f);
    bool HitC(Vector3 q) => Vector3.Distance(q, doorC) <= 24f;
    var candC = scrC.UseDetails(scrC.Run([new Spot(at, SpotKind.Wall, Vector3.UnitX)], NadeType.Smoke, doorC, HitC, 24f, () => false), NadeType.Smoke, doorC, HitC, () => false);
    Check("dust2: crouched aim in line with the scaffold post", candC.Any(c => c.Crouch && c.Ref.Score > 10f && (c.Ref.Note.Contains("upright") || c.Ref.Note.Contains("outlines")) && MathF.Abs(c.Spec.Yaw - 109.94f) < 0.25f && MathF.Abs(c.Spec.Pitch + 25.53f) < 0.6f),
        string.Join("; ", candC.Select(c => FormattableString.Invariant($"pitch {c.Spec.Pitch:0.00} yaw {c.Spec.Yaw:0.00} {(c.Crouch ? "crouched: " : "")}{c.Ref.Note}"))));
}

// The same from an area drawn over the door top instead of a circle: several goals must not crowd it out.
if (rootD is not null && Part("c") && File.Exists(Path.Combine(rootD, "mapdata", "de_dust2.tri")))
{
    Bvh MeshA(string ext) => Bvh.Load(Path.Combine(rootD, "mapdata", "de_dust2" + ext));
    var doorA = new TargetShape([new(-480, 1590, 48.3f), new(-425, 1578, 48.3f), new(-420, 1625, 48.3f), new(-480, 1632, 48.3f)], true, 24f, MeshA(".player.tri"));
    var sightA = MeshA(".sight.tri");
    var scrA = new RefScreen(MeshA(".tri"), new MapFeatures(sightA), new ThrowModel(), new UtilityFinderConfig { Techniques = [Technique.JumpThrow] }, MeshA(".player.tri"), sightA) { Goals = doorA.Goals };
    var candA = scrA.Run([new Spot(new Vector3(363.97f, -627.5f, 49.55f), SpotKind.Wall, Vector3.UnitX)], NadeType.Smoke, doorA.Center, doorA.Contains, doorA.Radius, () => false);
    Check("dust2: door smoke found for an area too", candA.Any(c => MathF.Abs(c.Spec.Yaw - 110f) < 0.3f && MathF.Abs(c.Spec.Pitch + 25.6f) < 0.6f), $"{candA.Count} candidates, middle {doorA.Center}");
}

// Jumps: the clip box around the lamp stops a jump from the tires right below it, not 18 u beside it.
if (rootD is not null && Part("d") && File.Exists(Path.Combine(rootD, "mapdata", "de_dust2.player.tri")))
{
    var solidJ = Bvh.Load(Path.Combine(rootD, "mapdata", "de_dust2.player.tri"));
    bool J(float x, float y, float z, bool crouched = false) => SpotFinder.JumpClear(solidJ, new Vector3(x, y, z), default, crouched);
    Check("jump: blocked under the lamp, free where the user jumped", !J(364, -607, 48.1f) && !J(364, -607, 48.1f, true) && J(363.97f, -625.48f, 49.55f) && J(376, -464, 1.1f) && J(376, -464, 1.1f, true));
    List<Vector3> small = [new(383.97f, -382.73f, 9), new(254.87f, -400.23f, 0), new(278.75f, -655.54f, 2.1f), new(443.23f, -659.22f, 1.9f)];
    var (wide, enough) = (SpotFinder.Find(solidJ, small, 16f, 400), SpotFinder.FindEnough(solidJ, small, 16f, 400));
    float Near(List<Spot> l, Vector3 p) => l.Where(s => s.Kind != SpotKind.Free).Min(s => Vector3.Distance(s.Feet, p));
    Check("spots: close together in a small throw area", Near(enough, new(376, -464, 0)) <= 3f && Near(enough, new(364, -625.5f, 49.6f)) <= 3f,
        FormattableString.Invariant($"{wide.Count(s => s.Kind != SpotKind.Free)} -> {enough.Count(s => s.Kind != SpotKind.Free)} wall spots; {Near(wide, new(376, -464, 0)):0.0} -> {Near(enough, new(376, -464, 0)):0.0} u from the user's"));
}

// A jumpthrow crouched from start to end, recorded 2026-12-17; the floor height is the one the standing throw from there gives.
{
    var (pC, vC) = new ThrowModel().Launch(new ThrowSpec(new Vector3(375.95547f, -464.0115f, 1.097f), -17.667633f, 111.563f, Technique.CrouchJumpThrow, Click.Left));
    var (pN, vN) = (new Vector3(370.65698f, -450.6038f, 80.23657f), new Vector3(-223.52953f, 565.6379f, 570.2539f));
    Check("real throw reproduced: jumpthrow crouched throughout", Vector3.Distance(pC, pN) < 0.1f && Vector3.Distance(vC, vN) < 0.1f, FormattableString.Invariant($"off by {Vector3.Distance(pC, pN):0.00} u, {Vector3.Distance(vC, vN):0.00} u/s"));
}

// Lines: thin near the eye and for small shapes, a full line far away.
{
    Vector3 eyeL = new(0, 0, 64);
    var close = Draw.Widths(eyeL, new(-48, 10, 0), new(48, 10, 0), 2f, Draw.LineDeg);
    var away = Draw.Widths(eyeL, new(2000, 0, 0), new(2000, 96, 0), 2f, Draw.LineDeg);
    List<Vector3> Sq(float r) => [new(-r, -r, 0), new(r, -r, 0), new(r, r, 0), new(-r, r, 0)];
    Check("lines: scaled to distance and shape", close.w0 < 0.15f && close.w1 < 0.15f && away.w0 == 2f && Draw.ShapeWidth(Sq(1)) < 0.2f && Draw.ShapeWidth(Sq(40)) > 2f,
        FormattableString.Invariant($"at the feet {close.w0:0.00}, 2000 u away {away.w0:0.00}, 2 u shape {Draw.ShapeWidth(Sq(1)):0.00}"));
}

// The user's own lineup of 2026-12-17: against the wall on the tire stack, the crosshair on the tire's inner edge when
// looking straight down, and the aim at the corner where the tarp meets the beam. Both ways fixed, and a clear aim.
if (rootD is not null && Part("a") && File.Exists(Path.Combine(rootD, "mapdata", "de_dust2.look")))
{
    Bvh MeshW(string e) => Bvh.Load(Path.Combine(rootD, "mapdata", "de_dust2" + e));
    var (grenW, solidW, sightW) = (MeshW(".tri"), MeshW(".player.tri"), MeshW(".sight.tri"));
    var lookW = new DetailFinder(MapLook.Load(Path.Combine(rootD, "mapdata", "de_dust2.look"), new(-900, -1900, -300), new(1600, 700, 500)));
    Vector3 StandW(float y) => new(364f, y, solidW.FloorBelow(new Vector3(364f, y, 70), 90f) ?? 0);
    var rimW = lookW.EdgesUnderfoot(StandW(-634f), Vector3.UnitX, 110f, 8f);
    Check("edges underfoot: the tire's inner edge", rimW.Count > 0 && rimW[0].Note.Contains("tire") && MathF.Abs(-634f + rimW[0].Slide + 635.3f) < 0.4f, string.Join("; ", rimW.Select(e => FormattableString.Invariant($"slide {e.Slide:0.00} quality {e.Quality:0.00} {e.Note}"))));
    Check("edges underfoot: none on bare ground", lookW.EdgesUnderfoot(new Vector3(364, -414, 0.6f), Vector3.UnitX, 110f, 8f).Count == 0);
    var tip = new Vector3(338.59f, -565.02f, 132.76f); // the tarp's corner as seen from there
    var eyeW = StandW(-634.75f) + new Vector3(0, 0, ThrowModel.CrouchEyeHeight);
    var (tp, ty) = MathUtil.Angles(tip - eyeW);
    Check("outline corners: the blunt corner of the tarp", lookW.OutlineCorners(eyeW, tp, ty, 0.35f).Any(d => MathUtil.AngleBetween(d.Point - eyeW, tip - eyeW) < 0.16f));
    var doorW = new TargetShape([new(-480.99213f, 1614.7172f, 40.10871f), new(-484.6484f, 1607.9565f, 39.79531f), new(-427.1081f, 1580.4741f, 46.980392f), new(-424.59036f, 1585.6661f, 50.970695f)], true, 24f, grenW);
    var screenW = new RefScreen(grenW, new MapFeatures(sightW), new ThrowModel(), new UtilityFinderConfig { Techniques = [Technique.JumpThrow] }, solidW, sightW, lookW) { Goals = doorW.Goals };
    var lineW = screenW.Run([new Spot(StandW(-634f), SpotKind.Wall, Vector3.UnitX)], NadeType.Smoke, doorW.Center, doorW.Contains, doorW.Radius, () => false);
    var fitW = screenW.UseDetails(lineW, NadeType.Smoke, doorW.Center, doorW.Contains, () => false);
    var both = fitW.Where(c => c.Spot.Mark is not null && c.Ref.Note.Contains("corner")).ToList();
    Check("wall spots: fitted to the tire's edge and a corner at once", both.Count > 0 && both.All(c => c.Spot.Kind == SpotKind.Wall && c.Spot.Score > 85f),
        string.Join("; ", fitW.OrderByDescending(c => c.Score).Take(8).Select(c => FormattableString.Invariant($"{c.Score:0} y {c.Spot.Feet.Y:0.0} {c.Spec.Tech} {c.Spec.Pitch:0.00} {c.Spec.Yaw:0.00} {c.Ref.Note} | {c.Spot.MarkNote}"))));
    Check("ranking: a wall with an edge underfoot beats a bare wall", Spot.Findable(SpotKind.Wall, true, 0.5f) > 3 * Spot.Findable(SpotKind.Wall, false, 0));
}

// The aim readout: on the marked point it says 0, also beside the spot and with an aim point close by (a lamp 37 u away).
{
    var eyeM = new Vector3(364, -627.5f, 113.55f); var lampM = new Vector3(353.49f, -598.61f, 134.09f);
    var (pM, yM) = MathUtil.Angles(lampM - eyeM);
    var besideEye = eyeM + new Vector3(0.6f, 0.2f, 0);
    var (pB, yB) = MathUtil.Angles(lampM - besideEye);
    float on = AimCheck.Off(eyeM, pM, yM, lampM), beside = AimCheck.Off(besideEye, pB, yB, lampM), off = AimCheck.Off(eyeM, pM, yM + 0.6f, lampM);
    Check("aim readout: on the marked point is the middle, wherever you stand", on < 0.01f && beside < 0.01f && off is > 0.4f and < 0.55f,
        FormattableString.Invariant($"on the spot {on:0.00}, beside it {beside:0.00} (angles turned {MathF.Abs(yB - yM):0.00}), aim 0.6 off {off:0.00}"));
}

// "Would it land now" against throws the user really made on Dust2 (2026-12-17): feet, aim, technique, did it land on the door.
// spawns: a part of its own, the longest single search
if (rootD is not null && Part("e") && File.Exists(Path.Combine(rootD, "mapdata", "de_dust2.look")))
{
    Bvh MeshH(string e) => Bvh.Load(Path.Combine(rootD, "mapdata", "de_dust2" + e));
    var solidH = MeshH(".player.tri");
    var nadeB = MeshH(".tri"); var sightB = MeshH(".sight.tri");
    var bDoors = new Vector3(-1253.7f, 2249.4f, 3.2f);
    var car = new Spot(new(-982, -638, 128.6f), SpotKind.Corner, Vector3.UnitX, Vector3.UnitY);
    var lookB = new DetailFinder(MapLook.Load(Path.Combine(rootD, "mapdata", "de_dust2.look"), car.Feet - new Vector3(1500), car.Feet + new Vector3(1500)));
    bool InB(Vector3 p) => Vector3.Distance(p, bDoors) <= 24f;
    var cfgB = new UtilityFinderConfig { Techniques = [Technique.RunJumpThrow], CrouchJumpThrows = false, CrouchThrows = false, WalkThrows = false, RunThrows = false };
    // spawns: every throw starts on the spawn, also the running ones
    var spawnsB = new[] { (-1181f, -754f, 120.2f), (-1015f, -808f, 116.1f) }.Select((p, i) => new Spot(new(p.Item1, p.Item2, p.Item3), SpotKind.Spawn) { MarkNote = $"T{i}" }).ToList();
    var fromSpawn = new RefScreen(nadeB, new MapFeatures(sightB), model, cfgB, solidH, sightB, lookB) { StepFrom = spawnsB }.Run(spawnsB, NadeType.Smoke, bDoors, InB, 24f, () => false);
    Check("spawns: lineups start on the spawn and run from there", fromSpawn.Any(c => c.Step is null) && fromSpawn.All(c => spawnsB.Any(p => p.Feet == c.Spot.Feet)
        && Vector3.Dot(c.Spec.Feet - c.Start, MathUtil.Forward(0, c.Spec.Yaw)) is var ahead && ahead > c.Release!.Dist && ahead < c.Release.Dist + 40 && (c.Step is not null || c.Start == c.Spot.Feet)),
        $"{fromSpawn.Count} lineups, {fromSpawn.Count(c => c.Step is null)} without a side-step");
    var plain = RefScreen.From(solidH, model, spawnsB[0].Feet, Technique.RunJumpThrow, Click.Left, -15.2f, 91f, 100f, _ => 0f)!;
    Check("spawns: a run-up begins at the feet", MathF.Abs(MathUtil.Horizontal(plain.Feet - spawnsB[0].Feet) - 100f - model.LatchTravel(model.TakeoffSpeed(Technique.RunJumpThrow, 100f))) < 0.01f && Vector3.Dot(plain.Feet - spawnsB[0].Feet, MathUtil.Forward(0, 91f)) > 0);
}

if (rootD is not null && Part("b") && File.Exists(Path.Combine(rootD, "mapdata", "de_dust2.tri")))
{
    Bvh MeshH(string e) => Bvh.Load(Path.Combine(rootD, "mapdata", "de_dust2" + e));
    var (grenH, solidH) = (MeshH(".tri"), MeshH(".player.tri"));
    var doorH = new TargetShape([new(-480.99213f, 1614.7172f, 40.10871f), new(-484.6484f, 1607.9565f, 39.79531f), new(-427.1081f, 1580.4741f, 46.980392f), new(-424.59036f, 1585.6661f, 50.970695f)], true, 24f, grenH);
    const Technique cj = Technique.CrouchJumpThrow, jt = Technique.JumpThrow;
    (float x, float y, float p, float w, Technique t, bool hit)[] thrown =
    [
        (363.960f, -635.198f, -26.813f, 109.911f, cj, true), (363.939f, -635.192f, -26.916f, 109.911f, cj, true), // the readout said "misses"
        (363.90f, -633.76f, -27.30f, 109.94f, cj, true), (363.41f, -635.12f, -27.30f, 110.04f, cj, true), (363.93f, -625.94f, -25.85f, 109.98f, jt, true),
        (363.41f, -635.12f, -26.92f, 109.18f, cj, false), (363.95f, -635.15f, -27.26f, 110.42f, cj, false), (363.82f, -635.20f, -26.57f, 109.56f, jt, false), (363.93f, -625.94f, -25.47f, 109.84f, jt, false),
        (375.969f, -478.177f, -18.316f, 111.333f, cj, false), // the readout let it through: the old simulation had it land
    ];
    var said = thrown.Select(q => ThrowCheck.Run(grenH, new ThrowModel(), NadeType.Smoke,
        new ThrowSpec(new Vector3(q.x, q.y, SpotFinder.StandZ(solidH, new Vector3(q.x, q.y, 50), 18, 90) ?? 0), q.p, q.w, q.t, Click.Left), doorH.Contains)).ToList();
    Check("prediction: agrees with the user's real throws", said.Zip(thrown).All(z => (z.First.Verdict != ThrowCheck.Verdict.Misses) == z.Second.hit),
        string.Join(", ", said.Zip(thrown).Select(z => $"{z.First.Landed}/{z.First.Of} {z.First.Verdict} ({(z.Second.hit ? "hit" : "missed")})")));

{
    // the full-screen crosshair: an aim with known marks on its two lines is found again from the marks alone
    var eyeX = new Vector3(100, -200, 64);
    var worst = 0f;
    foreach (var (pitchX, yawX) in new[] { (-41.3f, 107.8f), (-5f, -170f), (12f, 30f) })
    {
        var fx = MathUtil.Forward(pitchX, yawX);
        var rx = new Vector3(MathF.Sin(yawX * MathUtil.Deg), -MathF.Cos(yawX * MathUtil.Deg), 0);
        var ux = Vector3.Cross(rx, fx);
        foreach (float a in new[] { -35f, -8f, 20f, 44f })
            foreach (float b in new[] { -11f, 6f, 28f })
            {
                var (p, y) = RefScreen.CrossAim(eyeX, eyeX + (fx + rx * MathF.Tan(a * MathUtil.Deg)) * 700, eyeX + (fx + ux * MathF.Tan(b * MathUtil.Deg)) * 300);
                worst = MathF.Max(worst, (MathUtil.Forward(p, y) - fx).Length() / MathUtil.Deg);
            }
    }
    var off = 0f;
    foreach (var (px, yx) in new[] { (-41.3f, 107.8f), (-5f, -170f), (12f, 30f) })
        foreach (var (lv, n) in BigCrosshair.Ticks)
        {
            // an edge across one line at a tick and a corner on the other line, from a first guess 0.3 degrees off
            var v = new BigCrosshair.View(px, yx);
            var slope = Vector3.Normalize(Vector3.Cross(v.Along(lv, n * 10), v.Course(lv, n * 10)) + v.Course(lv, n * 10) * 0.25f); // leaning edge
            var edge = BigCrosshair.TickOn(lv, n, Vector3.Normalize(Vector3.Cross(v.Along(lv, n * 10), slope)));
            var other = lv ? BigCrosshair.LevelThrough(v.Along(true, 23)) : BigCrosshair.UprightThrough(v.Along(false, 14));
            off = MathF.Max(off, BigCrosshair.Solve(px + 0.2f, yx - 0.3f, edge, other) is { } sol ? (MathUtil.Forward(sol.pitch, sol.yaw) - v.F).Length() / MathUtil.Deg : 99);
        }
    Check("full-screen crosshair: an edge at a tick and a corner on the other line give the aim back", off < 0.01f, $"off by at most {off:0.0000}°");
    Check("full-screen crosshair: the marks on its lines give the aim back", worst < 0.01f, $"off by at most {worst:0.0000}°");
}

    // the game lowers the eye on uneven ground (measured with a bot, 2026-12-17)
    var lowH = new (float x, float y, float z, float low)[] { (439.72f, -723.5f, 0.03f, 4.391f), (439.72f, -728.5f, -1.96f, 3.734f), (-1110.7f, 2441.7f, 25.98f, 6.078f), (-997.18f, 2538.65f, 1.70f, 7.938f), (-1412.8f, 2610.37f, 119.03f, 4.4375f), (-1427.5f, 2610.37f, 119.03f, 9.484f), (924.25f, 1933.5f, 256.03f, 14.156f), (912.25f, 1933.5f, 256.03f, 10.75f), (931f, 1933.5f, 240.03f, 0.031f) };
    Check("camera: lowered on slopes and steps as the game does", lowH.All(h => MathF.Abs(Camera.Lowered(solidH, new Vector3(h.x, h.y, h.z)) - h.low) < 0.06f),
        string.Join(" ", lowH.Select(h => FormattableString.Invariant($"{Camera.Lowered(solidH, new Vector3(h.x, h.y, h.z)):0.00}/{h.low:0.00}"))));
    // a player rests on the highest ground under their box (recorded standing heights: eye at the throw minus the jump)
    var heightsH = new (float x, float y, float from, float z)[] { (375.97f, -464f, 0, 1.08f), (363.95f, -635.15f, 49, 49.73f), (439.67f, -725.46f, -7, -0.75f), (360.72f, -396.54f, 1, 4.18f), (744.74f, -67.18f, 9, 9.03f) };
    Check("standing height: the box rests on the highest ground under it", heightsH.All(h => SpotFinder.StandZ(solidH, new Vector3(h.x, h.y, h.from)) is { } z && MathF.Abs(z - h.z) < 0.05f),
        string.Join(" ", heightsH.Select(h => FormattableString.Invariant($"{SpotFinder.StandZ(solidH, new Vector3(h.x, h.y, h.from)):0.00}/{h.z:0.00}"))));
    // four hours after the map was loaded (2026-12-17, 18:01 to 18:05): the same throw landed one time and missed the next
    var late = new (float x, float y, float p, float w)[] { (375.969f, -477.92f, -18.247f, 111.436f), (375.96f, -476.77f, -18.212f, 111.540f), (375.96f, -477.35f, -18.178f, 111.471f), (375.97f, -477.43f, -18.281f, 111.505f) }
        .Select(q => (spec: new ThrowSpec(new Vector3(q.x, q.y, 1.08f), q.p, q.w, cj, Click.Left), q)).ToList();
    var lateSaid = late.Select(l => ThrowCheck.Run(grenH, new ThrowModel(), NadeType.Smoke, l.spec, doorH.Contains, 0, ThrowModel.ClockStep(14800f)).Verdict).ToList();
    Check("prediction: on a server that ran for hours, throws that went both ways are risky", lateSaid.All(v => v == ThrowCheck.Verdict.Risky), string.Join(" ", lateSaid));

    // the corner at the garage door (2026-12-17): a wall and a slanted one hold the player at (375.97, -464). Places that
    // only touch the slanted wall are none, a player slides along it.
    var garage = SpotFinder.Find(solidH, [new(330, -500, 30), new(400, -500, 30), new(400, -400, 30), new(330, -400, 30)], 16f, 400, 4f);
    var cornersG = garage.Where(q => q.Kind == SpotKind.Corner).ToList();
    Check("spots: the corner at the garage door, and no false ones on its slanted wall", cornersG.Count == 1 && Vector3.Distance(cornersG[0].Feet, new Vector3(375.97f, -464f, 1.08f)) < 0.3f,
        string.Join(" ", cornersG.Select(q => FormattableString.Invariant($"{q.Feet:0.00}"))));
    var screenG = new RefScreen(grenH, new MapFeatures(MeshH(".sight.tri")), new ThrowModel(), new UtilityFinderConfig { Techniques = [jt] }, solidH, MeshH(".sight.tri"),
        new DetailFinder(MapLook.Load(Path.Combine(rootD, "mapdata", "de_dust2.look"), new(-900, -1900, -300), new(1600, 700, 500)))) { Goals = doorH.Goals };
    var fromG = screenG.UseDetails(screenG.Run([cornersG.FirstOrDefault()], NadeType.Smoke, doorH.Center, doorH.Contains, doorH.Radius, () => false), NadeType.Smoke, doorH.Center, doorH.Contains, () => false);
    Check("dust2: the door smoke from the garage door corner, aimed at a clear detail", fromG.Any(c => c.Ref.Score > 30f && MathF.Abs(c.Spec.Yaw - 111.6f) < 0.3f),
        string.Join("; ", fromG.Select(c => FormattableString.Invariant($"{c.Score:0} {c.Spec.Tech} {c.Spec.Pitch:0.00} {c.Spec.Yaw:0.00} robust {c.Robust:0.00} {c.Ref.Note}"))));

    // the user's own lineup (2026-12-17): crouched beside the garage, -3y where the right support meets the bar of a roof antenna
    var crouchedG = new Vector3(375.97f, -527.94f, 1.08f + 46f - Camera.Lowered(solidH, new(375.97f, -527.94f, 1.08f)));
    var antenna = new DetailFinder(MapLook.Load(Path.Combine(rootD, "mapdata", "de_dust2.look"), new(-400, -1200, -300), new(1100, 900, 700))).AtTicks(crouchedG, -49.505f, 107.615f, 0.3f, 0.3f)
        .Where(m => m is { Level: false, AtTick: -3, Also: not null } && Vector3.Distance(m.Point, crouchedG) > 1000f).ToList();
    Check("full-screen crosshair: the joint of the roof antenna at -3y", antenna.Any(m => m.Note.EndsWith("against the sky") && MathUtil.AngleBetween(Vector3.Normalize(m.Point - crouchedG), new BigCrosshair.View(-49.505f, 107.615f).Along(false, -30f)) < 0.2f),
        string.Join("; ", antenna.Select(m => FormattableString.Invariant($"{m.Note} {m.Quality:0.00} {m.Point:0}"))));
    Check("aims into the open sky only when asked for", screenG.SurfaceRef(new(0, 0, 1500), -80f, -90f) is null && screenG.SurfaceRef(new(0, 0, 1500), -80f, -90f, sky: true) is { Sky: true, Score: < 10f });

    // the user's own lineup (2026-12-18): along the pallet until the edge of the tall crate catches the left end of the box,
    // aimed at a wire across the sky that only the client hangs up (a screenshot shows it sagging 78.5 u over 994 u)
    var crates = SpotFinder.Find(solidH, [new(190, -130, 40), new(260, -130, 40), new(260, -50, 40), new(190, -50, 40)], 16f, 400, 8f);
    Check("spots: where the edge of a crate stops the player at a pallet", crates.Any(q => q.Kind == SpotKind.Corner && MathUtil.Horizontal(q.Feet - new Vector3(222.665f, -87.991f, 0)) < 0.4f),
        string.Join(" ", crates.Where(q => q.Kind == SpotKind.Corner).Select(q => FormattableString.Invariant($"{q.Feet:0.00}"))));
    var wireEye = new Vector3(222.665f, -87.991f, 9.03f + 64f - Camera.Lowered(solidH, new(222.665f, -87.991f, 9.03f)));
    var wires = new DetailFinder(MapLook.Load(Path.Combine(rootD!, "mapdata", "de_dust2.look"), new(-600, -500, -100), new(700, 1200, 700)));
    var wirePitch = Enumerable.Range(0, 200).Select(i => -41f + i * 0.01f).Where(p => wires.See(wireEye, MathUtil.Forward(p, 68.219f), 3000f, out _, out _)).DefaultIfEmpty(0).Average();
    Check("wires: one crosses the sky where the user aimed", MathF.Abs(wirePitch + 40.04f) < 0.15f, FormattableString.Invariant($"pitch {wirePitch:0.00}"));

    // left and right the user went by a white scratch on the wall below (marked in a screenshot): one pixel wide, 2 degrees long, at 67.73
    var strips = wires.Uprights(wireEye, -40.1f, 67.65f, 0.5f);
    Check("big crosshair: the user's scratch on the wall below is an upright line", strips.Any(m => m.Degrees < -15 && MathF.Abs(MathUtil.Angles(m.Point - wireEye).yaw - 67.73f) < 0.06f),
        string.Join("; ", strips.Select(m => FormattableString.Invariant($"{MathUtil.Angles(m.Point - wireEye).yaw:0.00} {m.Degrees:0}° {m.Quality:0.00}"))));
    Check("big crosshair: no upright lines in the empty sky", wires.Uprights(wireEye, -80f, 68f, 0.5f).All(m => m.Degrees < -10));
    // the user on result #12 (2026-12-18): a tooth of the gate's battlement is one of many, the end of a groove at the right tip of -2y is not
    var gateEye = new Vector3(200f, -179.4f, 8.03f + 46f - Camera.Lowered(solidH, new(200f, -179.4f, 8.03f)));
    var (teeth, _) = wires.Lookalikes(gateEye, new(641.5f, 249f, 449.5f)); var (grooves, calm) = wires.Lookalikes(gateEye, new(479f, 480f, 257f)); var (_, bars) = wires.Lookalikes(gateEye, new(145f, 51f, 187f));
    Check("marks: teeth have lookalikes, a roof of bars is busy, the groove has neither", teeth > 4 && grooves < 2.5f && calm < 0.35f && bars > 0.55f, FormattableString.Invariant($"{teeth:0.0} {grooves:0.0} {calm:0.00} {bars:0.00}"));
    var tips = wires.AtTicks(gateEye, -36.06f, 67.92f, 0.4f, 0.4f);
    Check("big crosshair: the right tip of -2y on the end of the groove", tips.Any(m => m is { Level: false, AtTick: -2, Tip: 1, Also: not null } && Vector3.Distance(m.Point, new(479f, 480f, 257f)) < 4f),
        string.Join("; ", tips.Select(m => $"{m.Note} {m.Quality:0.00}")));
    var across = wires.Guides(wireEye, -40.04f, 68.219f, Enumerable.Range(0, 24).Select(i => MathF.SinCos(i * MathF.PI / 12)).Select(a => wireEye + MathUtil.Forward(-40.04f + a.Cos * 0.4f, 68.219f + a.Sin * 0.3f) * 400).ToList(), alone: false);
    Check("wires: with a second line to go by it may cross a tall window", across.Any(d => d.Note.EndsWith("wire")));

    var wireWindow = Enumerable.Range(0, 24).Select(i => MathF.SinCos(i * MathF.PI / 12)).Select(a => wireEye + MathUtil.Forward(-40.04f + a.Cos * 0.2f, 68.219f + a.Sin * 0.6f) * 400).ToList();
    var wireLine = wires.Guides(wireEye, -40.04f, 68.219f, wireWindow);
    Check("wires: one is a line to put the crosshair on", wireLine.Any(d => d.Note.EndsWith("wire") && !d.Note.Contains("in line") && d.Line != default),
        string.Join("; ", wireLine.Select(d => FormattableString.Invariant($"{d.Note} {d.Quality:0.00}"))));

    // a flash of the user's, thrown again by the engine: it popped on tick 104
    {
        var popU = new FastSim(Bvh.Load(Path.Combine(rootD!, "mapdata", "de_dust2.tri"))).Run(NadeType.Flash, new Vector3(429.2154f, 1848.299f, 196.00868f), new Vector3(-688.28625f, 438.48795f, 638.5512f));
        Check("flash: pops where the real one did", popU.Detonated && Vector3.Distance(popU.Position, new Vector3(716.6f, 2218.4f, 378.3f)) < 1f, FormattableString.Invariant($"{popU.Position}"));
    }
    var unknownT = System.Text.Json.JsonSerializer.Deserialize<LineupResult>(System.Text.Json.JsonSerializer.Serialize(new LineupResult { Flight = 1.6f }))!;
    Check("results: unknown times survive saving", float.IsNaN(unknownT.RefOtherBest) && unknownT.Flight == 1.6f);
    // the number of a point behind a box (64 u high, 40 u in front of the point) is put where the eye sees it
    UtilityFinder.Render.Ray boxRay = (o, d, max) =>
    {
        Vector3 lo = new(-60, -50, 0), hi = new(-20, 50, 64);
        float t0 = 0, t1 = max;
        for (int ax = 0; ax < 3; ax++)
        {
            float oo = ax == 0 ? o.X : ax == 1 ? o.Y : o.Z, dd = ax == 0 ? d.X : ax == 1 ? d.Y : d.Z;
            float l = ax == 0 ? lo.X : ax == 1 ? lo.Y : lo.Z, h = ax == 0 ? hi.X : ax == 1 ? hi.Y : hi.Z;
            if (MathF.Abs(dd) < 1e-6f) { if (oo < l || oo > h) return null; continue; }
            float a = (l - oo) / dd, b = (h - oo) / dd;
            if (a > b) (a, b) = (b, a);
            t0 = MathF.Max(t0, a); t1 = MathF.Min(t1, b);
            if (t0 > t1) return null;
        }
        return t0;
    };
    var seenB = Ground.Seen(boxRay, new Vector3(0, 0, 0), new Vector3(-300, 0, 64));
    Check("edit numbers: over the box, seen from the player", seenB is { } sb && sb.Z > 64f && sb.Z <= 96f && boxRay(new(-300, 0, 64), Vector3.Normalize(sb - new Vector3(-300, 0, 64)), Vector3.Distance(sb, new(-300, 0, 64)) - 3f) is null,
        seenB?.ToString() ?? "none");
    Check("edit numbers: low where nothing is in between", Ground.Seen(boxRay, new Vector3(0, 0, 0), new Vector3(300, 0, 64)) is { Z: 18f });
    var inBox = Ground.Seen(boxRay, new Vector3(-40, 0, 0), new Vector3(-300, 0, 64)); // a corner pinged into the crate
    Check("edit numbers: out of a crate the corner is in", inBox is { } ib && boxRay(new(-300, 0, 64), Vector3.Normalize(ib - new Vector3(-300, 0, 64)), Vector3.Distance(ib, new(-300, 0, 64)) - 1f) is null, inBox?.ToString() ?? "none");
    // results from different places, not a dozen from one wall
    var wallS = new[] { new Vector3(748, -59, 9), new(748, -56, 9), new(748, -40, 9), new(748, -72, 9), new(136, 100, 9), new(748, -50, 9), new(400, 0, 9) };
    var spreadS = Ranker.Spread(wallS, v => v);
    Check("results: the engine gets places in turns", spreadS.Take(3).SequenceEqual([wallS[0], wallS[4], wallS[6]]) && Ranker.Places(wallS) == 3, string.Join(" ", spreadS.Select(v => $"{v.X:0},{v.Y:0}")));
    var rankS = Ranker.Rank(wallS.Select((v, i) => new LineupResult { Feet = v, Pitch = -40 - i * 3, Yaw = 80, TimingScore = 100 - i, Precision = 90, Tech = Technique.JumpThrow }), new UtilityFinderConfig());
    Check("results: at most two from one place before the others", rankS.Count == 7 && rankS.Take(4).Count(r => r.Feet.X == 748) == 2, string.Join(" ", rankS.Select(r => $"{r.Feet.X:0},{r.Feet.Y:0}")));
    // the same lineup standing and from a crouch (the user, 2026-12-18): the simple one, unless the crouch makes it clearly better
    List<LineupResult> Ways(float crouchPrecision, UtilityFinderConfig c) => Ranker.Rank([
        new LineupResult { Feet = new(223, -88, 9), Pitch = -41.59f, Yaw = 67.68f, Precision = 45, RefScore = 60, Tech = Technique.JumpThrow },
        new LineupResult { Feet = new(223, -88, 9), Pitch = -40.28f, Yaw = 67.71f, Precision = crouchPrecision, RefScore = 65, Tech = Technique.CrouchJumpThrow, CrouchAim = true }], c);
    Check("results: standing instead of crouched when about as good", Ways(54, new()) is [{ Tech: Technique.JumpThrow }]);
    Check("results: both when only the crouched one leaves room for error", Ways(65, new()).Count == 2);
    Check("results: crouched stays when clearly better, or when simplicity is off", Ways(90, new()).Count == 2 && Ways(54, new() { WeightComplexity = 0 }).Count == 2,
        $"{Ways(90, new()).Count} {Ways(54, new() { WeightComplexity = 0 }).Count}");
    // what matters for a setup: timing off for mid-round utility
    var latePunctual = new[] { new LineupResult { Feet = new(0, 0, 0), Pitch = -40, Yaw = 0, TimingScore = 100, Precision = 20, Tech = Technique.JumpThrow },
                              new LineupResult { Feet = new(500, 0, 0), Pitch = -30, Yaw = 0, TimingScore = 0, Precision = 90, Tech = Technique.JumpThrow } };
    var cfgW = new UtilityFinderConfig();
    var withTiming = Ranker.Rank(latePunctual, cfgW)[0].TimingScore;
    var noTiming = Ranker.Rank(latePunctual, Ranker.Weighted(cfgW, [0, 2, 2, 2]))[0].TimingScore;
    Check("weights: timing off puts the precise one first, the settings stay", withTiming == 100 && noTiming == 0 && cfgW.WeightTiming > 0);
    // corners of an existing area
    var boxA = new List<V> { new(0, 0, 0), new(100, 0, 0), new(100, 100, 0), new(0, 100, 0) };
    Check("area: a new corner goes into the nearest side", AreaEdit.Add(boxA, new V(130, 50, 0)) == 2 && boxA.Count == 5 && boxA[2].X == 130 && AreaEdit.Add(boxA, new V(-20, 50, 0)) == 5);
    var lineA = new List<V> { new(0, 0, 0), new(100, 0, 0), new(200, 0, 0) };
    Check("area: a line gets longer at its ends, or a point between", AreaEdit.Add(lineA, new V(300, 10, 0), closed: false) == 3 && AreaEdit.Add(lineA, new V(-80, 0, 0), closed: false) == 0
        && AreaEdit.Add(lineA, new V(150, 20, 0), closed: false) == 3, string.Join(" ", lineA.Select(v => v.X)));
    Check("area: right click deletes the point the crosshair is on", AreaEdit.Aimed(boxA, new Vector3(50, 50, 64), new Vector3(0, 0, -1)) == -1
        && AreaEdit.Aimed(boxA, new Vector3(-100, 100, 64), new Vector3(100, 0, -60)) == boxA.FindIndex(v => v.X == 0 && v.Y == 100));
    Check("area: the corner at the ping, none far away", AreaEdit.Nearest(boxA, new V(125, 55, 0)) == 2 && AreaEdit.Nearest(boxA, new V(400, 400, 0)) == -1);
    // saving a setup keeps its results, loading brings them back
    var sesA = new MapSession { Map = "x" };
    sesA.Current.Target = new V(1, 2, 3); sesA.EnsureIds(); sesA.KeepCurrent();
    var firstA = sesA.Current.Id;
    sesA.Found = sesA.Current.Clone(); sesA.Results = [new LineupResult { Score = 42 }]; sesA.KeepResults();
    sesA.Current = new SearchSetup { Target = new V(9, 9, 9) }; sesA.EnsureIds();
    sesA.Found = sesA.Current.Clone(); sesA.Results = [new LineupResult { Score = 7 }, new LineupResult { Score = 6 }];
    var dirA = Path.Combine(Path.GetTempPath(), "uf-check-" + Guid.NewGuid().ToString("N")); sesA.Save(dirA); sesA = MapSession.Load(dirA, "x"); Directory.Delete(dirA, true);
    var secondA = sesA.Current.Id;
    bool backA = sesA.Load(sesA.Saved.Single(s => s.Id == firstA));
    Check("saved setups: loaded with their results", backA && sesA.Results.Count == 1 && sesA.Results[0].Score == 42 && sesA.Found!.Id == firstA);
    sesA.Delete(firstA);
    Check("saved setups: deleted with their lineups", sesA.Saved.All(s => s.Id != firstA) && !sesA.Kept.ContainsKey(firstA));
    Check("saved setups: unsaved results aren't lost when another is loaded", sesA.Load(sesA.Saved.Single(s => s.Id == secondA)) && sesA.Results.Count == 2);
    // numbers at the spots: one pole per spot, neighbours clear of each other
    var pinsP = Ground.Pins([new(0, 0, 0), new(12, 0, 0), new(1, 1, 0), new(0, 20, 8), new(200, 0, 0)]);
    Check("pins: in their own circle, the same spot shares one, neighbours are not at the same height", pinsP.Count == 4 && pinsP[0].spots.SequenceEqual([0, 2]) && pinsP[0].height == 10f && pinsP[3].height == 10f
        && pinsP[1].height >= 10f + Ground.PinLetter && pinsP[2].height + 8 >= pinsP[1].height + Ground.PinLetter, string.Join(" ", pinsP.Select(p => FormattableString.Invariant($"{string.Join(",", p.spots)}@{p.height:0}"))));
    // Back goes the way the player came
    var way = new MenuPath<string>();
    way.Open("main", "main", _ => true); way.Push("review", 1); int backTo = way.Pop();
    Check("menu: continue and back is the main menu, on the same line", way.Top == "main" && backTo == 1);
    way.Push("type", 2); way.Push("side", 0); way.Push("target", 0); way.Close(1, keep: true);
    way.Open("target", "main", _ => true); way.Pop();
    Check("menu: after a ping, back is the step before", way.Top == "side");
    way.Push("target", 0); way.Push("areas", 0); way.Push("review", 0, again: true); way.Push("areas", 2); way.Push("review", 0, again: true); way.Pop();
    Check("menu: changing a step from the review is a round trip", way.Top == "areas" && way.Count == 5, $"{way.Top} {way.Count}");
    way.Close(0, keep: false); way.Open("results", "main", _ => true); way.Pop();
    Check("menu: back from fresh results is the main menu", way.Top == "main" && way.Count == 1);
    way.Close(0, keep: false); way.Open("main", "main", _ => true); way.Push("results", 0); way.Push("detail", 7); way.Close(3, keep: true);
    Check("menu: reopened where it was", way.Open("detail", "main", _ => true) == 3 && way.Pop() == 7);
    // lines that fold out
    MenuHead h1 = new("#1 A"), h2 = new("#2 B");
    var fold = new MenuPage("Results", "", [new("Flash point: yours"), new("Show") { Under = h1 }, new("Go to the spot") { Under = h1 }, new("More about it") { Under = h1 }, new("Show") { Under = h2 }, new("Go to the spot") { Under = h2 }, new("Show all")]);
    string f0 = Html.RenderMenu(fold, 0), f2 = Html.RenderMenu(fold, 2), f4 = Html.RenderMenu(fold, 4);
    Check("menu: a line folds out while it is selected", !f0.Contains("Go to") && f0.Contains("#1 A") && f0.Contains("#2 B") && f2.Contains("▸ Go to the spot") && f2.Contains("▾ #1 A") && f2.Contains("More about it")
        && f2.Split("Show").Length == 2 && f4.Contains("▾ #2 B") && !f4.Contains("More about it"));
    // results with pictures: the open result and all three of its choices are in the window, wherever it is
    var resItems = new List<MenuItem> { new("Flash point: next best #2, 180 u from yours") };
    for (int n = 1; n <= 9; n++)
    {
        var hd = new MenuHead($"○ #{n} *Crouched jumpthrow* (L) · P82 · +1.4s · 44") { Icons = ["icons/ui/crouch"] };
        resItems.AddRange([new("Show") { Under = hd }, new("Go to the spot") { Under = hd }, new("More about it") { Under = hd }]);
    }
    resItems.AddRange([new("Show all"), new("Hide all")]);
    var resPage = new MenuPage("Results", "", resItems);
    bool allIn = true;
    for (int s = 0; s < resItems.Count; s++)
    {
        var html = Html.RenderMenu(resPage, s);
        if (resItems[s].Under is { } u && !(html.Contains("Show") && html.Contains("Go to the spot") && html.Contains("More about it") && System.Text.RegularExpressions.Regex.IsMatch(html, u.Label.Split(' ')[1] + @"\D")))
        { allIn = false; Console.WriteLine($"  menu window misses at {s}: {html}"); break; }
    }
    Check("menu: W into a result from below lands on Show, within it goes up one", Html.Up(resItems, 4) == 1 && Html.Up(resItems, 3) == 2 && Html.Up(resItems, resItems.Count - 2) == resItems.Count - 5
        && Html.Up(resItems, 1) == 0 && Html.Up(resItems, 0) == resItems.Count - 1);
    // the longest names wrap: with the three choices they still fit, and with more choices than fit the name stays
    bool nameIn = true;
    foreach (var name in new[] { "● #12 *Running jumpthrow* (L+R) · fire 95% · P82 · +1.4s · 44", "● #12 *Crouched jumpthrow* (L+R) · 41-57 HP · ⚠ no line · ⚠ -11.4s · 144" })
        foreach (int choices in new[] { 3, 4, 8 })
        {
            var hd = new MenuHead(name) { Icons = ["icons/ui/crouch"] };
            var foldP = new MenuPage("Results", "", [new("Rethrow my last grenade"), .. Enumerable.Range(1, choices).Select(c => new MenuItem($"Choice{c}") { Under = hd }), new("Show all")]);
            for (int s = 1; s <= choices; s++)
            {
                var html = Html.RenderMenu(foldP, s);
                if (!html.Contains("#12") || !html.Contains($"▸ Choice{s}") || choices == 3 && !(html.Contains("Choice1") && html.Contains("Choice3"))) { nameIn = false; Console.WriteLine($"  name cut off: {choices} choices, at {s}: {html}"); }
            }
        }
    Check("menu: room between the picture and the text", Html.RenderMenu(resPage, 2).Contains(".svg'><br><font class='fontSize-ml' color='#FFFFFF'>\u00A0</font><br>"), Html.RenderMenu(resPage, 2));
    Check("menu: the name of the open result is always there, also when it wraps", nameIn);
    var hs = Enumerable.Repeat(1f, 12).ToList();
    var (wlo, whi) = Html.Window(hs, 5, 4, 7, 4.5f);
    Check("menu: an open result shows all its choices, also under pictures", allIn && wlo == 4 && whi == 7, $"{wlo}..{whi}");
    // blind times the game gave a bot (Dev/FlashRun, 2026-12-17): distance, degrees off the crosshair, seconds
    var blindG = new (float d, float off, float s)[] { (31, 14.7f, 5.303f), (300, 51.8f, 4.821f), (300, 54.6f, 3.375f), (300, 71.6f, 3.375f), (300, 76.6f, 1.929f), (300, 98.5f, 1.929f),
        (300, 106.6f, 0.964f), (300, 171.7f, 0.964f), (800, 21.6f, 3.929f), (1500, 76.8f, 1.071f), (1500, 141.8f, 0.536f), (2900, 8.3f, 0.179f), (3100, 8.3f, 0f) };
    Check("flash: blind times as measured in the game", blindG.All(b => MathF.Abs(FlashBlind.At(b.d, b.off).Total - b.s) < 0.003f),
        string.Join(" ", blindG.Select(b => FormattableString.Invariant($"{FlashBlind.At(b.d, b.off).Total:0.000}/{b.s:0.000}"))));
    Check("flash: fully white until 3 s are left, never from 1320 u on", MathF.Abs(FlashBlind.At(300, 0).White - 1.821f) < 0.002f && FlashBlind.At(1310, 0).White > 0 && FlashBlind.At(1325, 0).White == 0 && FlashBlind.At(10, 90).White == 0);
    // next best flash points: seen by all and near beats nearest; one lucky pop and one nobody sees are none
    var rndF = new Random(5);
    IEnumerable<Pop> Cloud(Vector3 c, int n) => Enumerable.Range(0, n).Select(i => new Pop(c + new Vector3(rndF.NextSingle() * 30, rndF.NextSingle() * 30, rndF.NextSingle() * 30), i));
    var viewsF = new List<Viewpoint> { new() { Eye = new V(0, 0, 64), Yaw = 0 }, new() { Eye = new V(0, 200, 64), Yaw = 0 } };
    Vector3 askF = new(600, 100, 100), allSee = new(800, 100, 80), oneSees = new(600, 900, 80), hidden = new(560, 100, 100), lucky = new(640, 100, 100), behind = new(-300, 100, 80);
    var popsF = Cloud(allSee, 40).Concat(Cloud(oneSees, 40)).Concat(Cloud(hidden, 40)).Concat(Cloud(lucky + new Vector3(0, 0, 200), 1)).Concat(Cloud(behind, 40)).ToList();
    var nextF = FlashPoints.Find(popsF, askF, viewsF, 48f, (_, p) => Vector3.Distance(p, hidden) > 60f);
    Check("flash: the next best point is the near one that every viewpoint sees", nextF.Count == 2 && Vector3.Distance(nextF[0].Point.V3(), allSee) < 60f && nextF[0].Seen == 2 && nextF[1].Seen == 1,
        string.Join("; ", nextF.Select(p => FormattableString.Invariant($"{p.Point} {p.Seen}/{p.Views} {p.Away:0} u"))));
    Check("flash: without viewpoints, the nearest that is in the open from the point", FlashPoints.Find(popsF, askF, [], 48f, (_, p) => Vector3.Distance(p, hidden) > 60f) is { Count: > 0 } openF && Vector3.Distance(openF[0].Point.V3(), allSee) < 60f);
    Check("flash: nothing pops, nothing suggested", FlashPoints.Find([], askF, viewsF, 48f, null).Count == 0);

    // only places players get to: the metal roof and the wall tops next to it are none, the tire stack is
    Vector3[] cornersH = [new(768, -36, 36), new(129, 145, 9), new(-412, -1072, 107), new(-315, -1183, 86), new(166, -1115, 36), new(199, -1019, 9), new(443, -1023, 0), new(462, -640, 6)];
    var navH = NavGraph.Load(Path.Combine(rootD, "mapdata", "de_dust2.nav.json"));
    var reachH = new Reach(solidH, Reach.Starts(navH, [new(-700, -800, 130)]), cornersH);
    Vector3[] yes = [new(364, -634.9f, 48.9f), new(364, -626, 49.6f), new(364, -434.5f, -0.2f), new(376, -479, 0), new(440, -724, -6.6f), new(748, -59, 9)];
    Vector3[] no = [new(148, 101, 189.2f), new(216, 101, 189.2f), new(148, 53, 189.2f), new(120, -296, 143.4f)];
    Check("spots: where players get to, not the roof", yes.All(reachH.CanStand) && !no.Any(reachH.CanStand), $"{reachH.Count} places");
    var spotsH = SpotFinder.FindEnough(solidH, cornersH, 8f, 400, reach: reachH);
    var underRoof = spotsH.Count(q => q.Feet.X is > 120 and < 240 && q.Feet.Y is > -200 and < 130 && q.Feet.Z < 100);
    Check("spots: none on roofs, some below them", spotsH.Count > 100 && spotsH.All(q => q.Feet.Z < 130) && underRoof > 0, $"{spotsH.Count} spots, {underRoof} under the roof");

    // walls that aren't square to the map, and things lower than the player, hold them just as well (2026-12-18: the east wall of
    // T Spawn leans 2°, the car beside it 14°, both had no spots)
    bool SpotAt(IEnumerable<Spot> l, float x0, float x1, float y0, float y1) => l.Any(q => q.Kind == SpotKind.Wall && q.Feet.X > x0 && q.Feet.X < x1 && q.Feet.Y > y0 && q.Feet.Y < y1);
    Check("spots: along the car standing at an angle", SpotAt(spotsH, 575, 640, -170, 20) && SpotAt(spotsH, 700, 745, -100, 0));
    var nearH = SpotFinder.Find(solidH, cornersH, 8f, 400, 24f, reachH, margin: 128f);
    Check("spots: the leaning wall just outside the outline", Enumerable.Range(0, 5).All(i => SpotAt(nearH, 745, 760, -150 - i * 40, -110 - i * 40)) && nearH.All(q => q.Kind != SpotKind.Free), $"{nearH.Count} spots outside");
    Check("spots: those outside are outside, and near", nearH.All(q => !MathUtil.PointInPolygon(new Vector2(q.Feet.X, q.Feet.Y), cornersH.Select(c => new Vector2(c.X, c.Y)).ToList())));
    // an angled wall alone is no corner
    Check("spots: no corner at an angled wall alone", !spotsH.Any(q => q.Kind == SpotKind.Corner && q.Feet.X is > 575 and < 745 && q.Feet.Y is > -190 and < 20));

    // what stops a player: anything higher than the 18 u the game lets them step up (2026-12-18: it had to be 40 u high)
    Bvh Boxes(params (Vector3 lo, Vector3 hi, float turn)[] boxes)
    {
        List<Vector3> ba = [], bb = [], bc = [];
        void Quad(Vector3 p, Vector3 q, Vector3 r, Vector3 s) { ba.Add(p); bb.Add(q); bc.Add(r); ba.Add(p); bb.Add(r); bc.Add(s); }
        foreach (var (lo, hi, turn) in boxes)
        {
            var mid = (lo + hi) / 2;
            Vector3 V3(bool x, bool y, bool z)
            {
                var o = new Vector3(x ? hi.X : lo.X, y ? hi.Y : lo.Y, z ? hi.Z : lo.Z) - mid;
                var (sn, cs) = MathF.SinCos(turn * MathF.PI / 180f);
                return mid + new Vector3(o.X * cs - o.Y * sn, o.X * sn + o.Y * cs, o.Z);
            }
            Quad(V3(false, false, true), V3(true, false, true), V3(true, true, true), V3(false, true, true));
            Quad(V3(false, false, false), V3(false, true, false), V3(true, true, false), V3(true, false, false));
            Quad(V3(false, false, false), V3(true, false, false), V3(true, false, true), V3(false, false, true));
            Quad(V3(true, true, false), V3(false, true, false), V3(false, true, true), V3(true, true, true));
            Quad(V3(false, true, false), V3(false, false, false), V3(false, false, true), V3(false, true, true));
            Quad(V3(true, false, false), V3(true, true, false), V3(true, true, true), V3(true, false, true));
        }
        return Bvh.FromTriangles([.. ba], [.. bb], [.. bc]);
    }
    var ground = (new Vector3(-400, -400, -10), new Vector3(400, 400, 0), 0f);
    Vector3[] round100 = [new(-160, -160, 0), new(160, -160, 0), new(160, 160, 0), new(-160, 160, 0)];
    int Held(params (Vector3, Vector3, float)[] things) => SpotFinder.Find(Boxes([ground, .. things]), round100, 32f, 1000, 16f).Count(q => q.Kind != SpotKind.Free);
    int Ledge(float height, float turn = 0, float from = 0) => Held((new Vector3(-60, -60, from), new Vector3(60, 60, height), turn));
    (Vector3, Vector3, float)[] Stairs(float rise, float tread) => Enumerable.Range(0, 8).Select(i => (new Vector3(-100 + i * tread, -90, 0), new Vector3(-100 + (i + 1) * tread, 90, (i + 1) * rise), 0f)).ToArray();
    int OnStairs(float rise, float tread) => SpotFinder.Find(Boxes([ground, .. Stairs(rise, tread)]), [new(-150, -60, 0), new(-100 + 5 * tread, -60, 0), new(-100 + 5 * tread, 60, 0), new(-150, 60, 0)], 32f, 1000, 16f).Count(q => q.Kind != SpotKind.Free);
    var (l17, l18, l30) = (Ledge(17.5f), Ledge(18.5f), Ledge(30f));
    Check("spots: a ledge you can walk over is no wall, a higher one is", l17 == 0 && l18 >= 20 && l30 >= 20, $"17.5 u high: {l17} spots, 18.5 u: {l18}, 30 u: {l30}");
    var turned = new[] { 0f, 10f, 22.5f, 30f, 45f, 60f, 80f }.Select(t => (t, n: Ledge(30f, t))).ToList();
    Check("spots: at a wall in any direction", turned.All(t => t.n >= 15), string.Join(" ", turned.Select(t => $"{t.t}°: {t.n}")));
    var (s8, s16) = (OnStairs(8, 12), OnStairs(16, 16));
    Check("spots: stairs are no walls", s8 == 0 && s16 == 0, $"8 u steps: {s8} spots, 16 u steps: {s16}");
    var (over, under) = (Ledge(120f, 0, 50f), Ledge(120f, 0, 58f));
    Check("spots: something overhead counts when it stops a crouching player too", over >= 20 && under == 0, $"from 50 u up: {over} spots, from 58 u: {under}");

    // a client that must draw a material the map did not announce shuts down: never unless announced, never by default

    // spawns: the lowest priority number first, until a team has room; switched off ones never
    var spE = new (bool on, int prio, string id)[] { (true, 1, "late"), (true, 0, "a"), (true, 0, "b"), (false, 0, "2v2"), (true, 0, "c"), (true, 0, "d"), (true, 0, "e") };
    var few = new (bool on, int prio, string id)[] { (true, 1, "a"), (true, 1, "b"), (true, 2, "c"), (true, 3, "d"), (true, 3, "e"), (true, 3, "f"), (true, 4, "g") };
    Check("spawns: the ones a match uses", string.Join("", MatchSpawns.InUse(spE, s => s.on, s => s.prio).Select(s => s.id)) == "abcde"
        && string.Join("", MatchSpawns.InUse(few, s => s.on, s => s.prio).Select(s => s.id)) == "abcdef");
    var named = MatchSpawns.Named(UtilityFinder.Model.Side.T, new Vector3[] { new(50, 0, 0), new(-50, 0, 0), new(0, 0, 0) });
    Check("spawns: named west to east, chosen by a ping beside them", named[0].Name == "T1" && named[0].Feet.X == -50 && MatchSpawns.At(named, new(45, 10, 3))?.Name == "T3" && MatchSpawns.At(named, new(28, 0, 0))?.Name == "T3" && MatchSpawns.At(named, new(90, 0, 0)) is null);
    var withSpawn = new SearchSetup { Spawns = [new ThrowSpawn { Name = "T3", At = new V(1, 2, 3) }] }.Clone();
    Check("spawns: saved with the setup, enough to search from", withSpawn.HasPlaces && withSpawn.Spawns[0].Name == "T3" && withSpawn.Spawns[0].At.Y == 2 && new Spot(default, SpotKind.Spawn).Score == 100f);

    // the running path: pulled tight (a grid search of its own found 1594 and 1695 u for these two; over the areas' middles it was 2081 and 2248)
    var navRun = NavGraph.Load(Path.Combine(rootD!, "mapdata", "de_dust2.nav.json"));
    var t4 = new Vector3(-1015, -808, 116.1f);
    var runs = new[] { new Vector3(200, -179.4f, 8), new Vector3(222.7f, -88, 9) }.Select(p => RunPath.Find(navRun, solidH, t4, p)!).ToList();
    Check("run path: as short as a player runs it", runs[0].Length is > 1400 and < 1594 && runs[1].Length is > 1500 and < 1695, string.Join(" ", runs.Select(p => FormattableString.Invariant($"{p.Length:0}"))));
    Check("run path: where the runner is on the way", Vector3.Distance(runs[0].At(0, solidH), t4) < 2f && Vector3.Distance(runs[0].At(99999, solidH), new(200, -179.4f, 8)) < 2f && RunPath.Walk(solidH, t4, runs[0].At(400, solidH)),
        string.Join(" ", new[] { 0f, 400f, 1e5f }.Select(d => $"{runs[0].At(d, solidH):0.0}")));
    Check("run path: time with a standing start", RunPath.Seconds(0, 250) == 0 && RunPath.Seconds(1000, 250) is > 4.05f and < 4.3f && MathF.Abs(RunPath.Seconds(2000, 250) - RunPath.Seconds(1000, 250) - 4f) < 0.01f, $"{RunPath.Seconds(1000, 250):0.00}");

    // lining up: from walking in until the throw; not after a teleport, not a second time without leaving
    var lr = new LineupResult { Feet = new V(0, 0, 0), Detonation = new V(1000, 0, 0), Tech = Technique.JumpThrow, Flight = 2f };
    var lrs = new[] { lr };
    var lc = new LineupClock();
    float now = 100;
    void WalkTo(float from, float to) { for (float x = from; x > to; x -= 4) lc.Tick(lrs, new(x, 0, 0), now += 1 / 64f, true); }
    void Stay(float x, float seconds, bool walking = true) { for (float t = 0; t < seconds; t += 1 / 64f) lc.Tick(lrs, new(x, 0, 0), now += 1 / 64f, walking); }
    WalkTo(200, 0); Stay(0, 2);
    var took1 = lc.Threw(now).GetValueOrDefault(lr, -1);
    Stay(0, 2);
    bool again = lc.Threw(now).Count > 0;
    WalkTo(400, 100); Stay(0, 1);
    bool afterTeleport = lc.Threw(now).Count > 0;
    WalkTo(400, 0); Stay(0, 1, walking: false); Stay(0, 1);
    bool afterMenu = lc.Threw(now).Count > 0;
    Check("line-up time: from walking in until the throw", took1 is > 2.1f and < 2.25f && !again && !afterTeleport && !afterMenu, $"{took1:0.00} s, again {again}, after a teleport {afterTeleport}, after a menu {afterMenu}");
    foreach (float t in (float[])[9, 3, 2, 4]) lr.AddLineupTime("a", t);
    Check("line-up time: the middle one, one's own first", lr.LineupTime("a") == (3.5f, 4, true) && lr.LineupTime("b") == (3.5f, 4, false) && new LineupResult().LineupTime("a") is null);

    // the rush test: 5 s run, 2 s line-up, 2 s flight; the runner is at the smoke's edge after 4 s, or after 12 s
    (RushTest test, float threw) Rush(float speed)
    {
        var rt = new RushTest(lr, NadeType.Smoke, new("T4", UtilityFinder.Model.Side.T, default), new("T1", UtilityFinder.Model.Side.T, default), new RunPath([default, new(1250, 0, 0)]), 5, 2);
        float clock = 50, threwAt = float.NaN;
        for (int i = 0; i < 64; i++) rt.Tick(clock += 1 / 64f, default, false, null); // waits for the first step
        float x = 0;
        while (rt.Stage != RushStage.Over && clock < 200)
        {
            x = MathF.Min(1000, x + speed / 64f);
            if (rt.Tick(clock += 1 / 64f, new(x, 0, 0), true, rt.Time >= 9 ? new Vector3(1000, 0, 0) : null)) threwAt = rt.Time;
        }
        return (rt, threwAt);
    }
    var (early, threw1) = Rush(856f / 4); var (lateRush, _) = Rush(856f / 12);
    Check("rush test: thrown after run and line-up, popped after the flight", MathF.Abs(threw1 - 7) < 0.05f && MathF.Abs(early.PopTime - 9) < 0.05f);
    // a smoke is judged by the first look at its spot, not by getting there
    RushTest Looks(float from, NadeType nade = NadeType.Smoke)
    {
        var rt = new RushTest(lr, nade, new("T4", UtilityFinder.Model.Side.T, default), new("CT1", UtilityFinder.Model.Side.CT, default), new RunPath([default, new(1250, 0, 0)]), 5, 2, 1);
        for (float clock = 0; rt.Stage != RushStage.Over && clock < 60; clock += 1 / 64f) rt.Tick(clock, new(-2000, 0, 0), true, rt.Time >= 9 ? new Vector3(1000, 0, 0) : null, rt.Time >= from);
        return rt;
    }
    var (inTime, tooLate, unseen) = (Looks(12.3f).Run("me"), Looks(6).Run(), Looks(1000).Run());
    Check("rush test: a smoke must be up before the first look", MathF.Abs(inTime.Margin - 2.3f) < 0.05f && inTime.Outcome().Contains("*in time* by 2.3 s") && MathF.Abs(tooLate.Margin + 4) < 0.05f && tooLate.Short() == "4.0 s too late" && unseen.Short() == "never in sight",
        inTime.Outcome() + " | " + tooLate.Outcome() + " | " + unseen.Outcome());
    var keptRush = new LineupResult();
    for (int i = 0; i < 15; i++) keptRush.AddRush(Looks(6 + i).Run($"{i}"));
    var rushBack = System.Text.Json.JsonSerializer.Deserialize<LineupResult>(System.Text.Json.JsonSerializer.Serialize(keptRush))!;
    Check("rush test: kept with the lineup, the latest first", rushBack.RushRuns is { Count: 12 } rr && rr[0].Player == "14" && rr[^1].Player == "3" && rr[0].Outcome() == keptRush.RushRuns![0].Outcome() && float.IsNaN(rr[0].There));

    Check("rush test: says who was first", MathF.Abs(early.There - 4) < 0.05f && early.Run() is var er && lateRush.Run() is var lrr && (er.Nade = NadeType.HE) == NadeType.HE && (lrr.Nade = NadeType.HE) == NadeType.HE
        && er.Outcome().Contains("5.0 s too early") && MathF.Abs(lateRush.There - 12) < 0.05f && lrr.Outcome().Contains("3.0 s before you"));

    // side-steps: the user's smoke of 2026-12-18, 11:58: from the corner by the car to the left until an edge, then a run
    {
        var nadeB = MeshH(".tri"); var sightB = MeshH(".sight.tri");
        var bDoors = new Vector3(-1253.7f, 2249.4f, 3.2f);
        var car = new Spot(new(-982, -638, 128.6f), SpotKind.Corner, Vector3.UnitX, Vector3.UnitY);
        var lookB = new DetailFinder(MapLook.Load(Path.Combine(rootD, "mapdata", "de_dust2.look"), car.Feet - new Vector3(1500), car.Feet + new Vector3(1500)));
        bool InB(Vector3 p) => Vector3.Distance(p, bDoors) <= 24f;
        var cfgB = new UtilityFinderConfig { Techniques = [Technique.RunJumpThrow], CrouchJumpThrows = false, CrouchThrows = false, WalkThrows = false, RunThrows = false };
        var screenB = new RefScreen(nadeB, new MapFeatures(sightB), model, cfgB, solidH, sightB, lookB) { StepFrom = [car] };
        var fromCar = screenB.Run([car], NadeType.Smoke, bDoors, InB, 24f, () => false);
        var stepped = fromCar.Where(c => c.Step is not null).ToList();
        var simB = new FastSim(nadeB);
        Check("side-step: from the corner by the car to where the user threw", stepped.Any(c => c.Step!.Left is > 130 and < 185 && MathF.Abs(c.Spec.Yaw - 91.5f) < 1.5f && MathF.Abs(c.Spec.Pitch + 20.8f) < 2f && c.Release is { Dist: > 30 and < 65 }),
            string.Join(" | ", stepped.Select(c => FormattableString.Invariant($"left {c.Step!.Left:0} run {c.Release?.Dist:0} aim {c.Spec.Pitch:0.0} {c.Spec.Yaw:0.0} robust {c.Robust:0.00}"))));
        Check("side-step: starts in the corner, moves square to the aim, lands", stepped.Count > 0 && stepped.All(c => c.Spot.Feet == car.Feet && c.Spec.Speed > 100
            && MathF.Abs(Vector3.Dot(c.Step!.Start - car.Feet, MathUtil.Forward(0, c.Spec.Yaw))) < 0.1f && MathF.Abs(MathUtil.Horizontal(c.Step.Start - car.Feet) - MathF.Abs(c.Step.Left)) < 0.1f
            && RunPath.Walk(solidH, car.Feet, c.Step.Start) && model.Launch(c.Spec) is var (p0, v0) && InB(simB.Run(NadeType.Smoke, p0, v0).Position)));

        // what the player is told, and where they are while they step
        var best = stepped.MaxBy(c => c.Score)!;
        var told = new LineupResult
        {
            Feet = best.Spec.Feet, Pitch = best.Spec.Pitch, Yaw = best.Spec.Yaw, Tech = best.Spec.Tech, Click = best.Spec.Click, MoveSpeed = best.Spec.Speed, SpotKind = SpotKind.Corner, Detonation = bDoors, Flight = 8f,
            RunStart = best.Start, StepFrom = best.Spot.Feet, StepLeft = best.Step!.Left, StepNote = best.Step.Cue.Note, ReleaseNote = best.Release!.Note, ReleaseDist = best.Release.Dist,
        };
        var steps = UtilityFinder.UI.LineupText.Steps(told);
        Check("side-step: told in the order it is done", steps.StartsWith("*STEP LEFT* (A)") && steps.IndexOf("line 1") < steps.IndexOf("*RUN*") && steps.IndexOf("*RUN*") < steps.IndexOf("line 2") && !told.SpotFixed && UtilityFinder.UI.LineupMatch.Stand(told) == car.Feet, steps);
        var half = (car.Feet + best.Start) / 2;
        Check("side-step: on the way the player is still on the lineup", UtilityFinder.UI.LineupMatch.Pick([told], half, told.Pitch, told.Yaw, false, null) == told && !UtilityFinder.UI.LineupMatch.Left(told, best.Start)
            && UtilityFinder.UI.LineupMatch.BeforeStep(told, car.Feet) && !UtilityFinder.UI.LineupMatch.BeforeStep(told, half) && UtilityFinder.UI.LineupMatch.Left(told, car.Feet - new Vector3(0, 400, 0)));
        var asStepped = ThrowCheck.From(told, ThrowCheck.AfterStep(told, car.Feet, told.Yaw, solidH), told.Pitch, told.Yaw, solidH);
        Check("side-step: the readout judges the throw after it", Vector3.Distance(asStepped.Feet, told.Feet.V3()) < 0.6f && ThrowCheck.Run(nadeB, model, NadeType.Smoke, asStepped, InB, 2f).Verdict != ThrowCheck.Verdict.Misses, $"{asStepped.Feet} {told.Feet.V3()}");

        // the lines to stop and throw at: the map's own edges (they once joined points of two houses, and a level roof was drawn slanted)
        {
            var edgesB = new MapFeatures(sightB);
            var old = new LineupResult
            {
                Feet = new V(-1138.2263f, -576.3486f, 130.4982f), RunStart = new V(-1135.9424f, -643.283f, 127.05207f), StepFrom = new V(-982.03125f, -638.03125f, 128.5988f), StepLeft = 154f,
                Pitch = -21.437738f, Yaw = 91.9543f, Tech = Technique.RunJumpThrow, ReleaseDist = 45.320312f, StepNote = "edge", ReleaseNote = "edge",
                StepPoint = new V(-1152.433f, -160.00116f, 380.03207f), ReleasePoint = new V(-1149.0552f, -258.99362f, 323f),
            };
            old.TraceEdges(edgesB, sightB);
            var (s1, s2, t1, t2) = (old.StepLineA!.Value.V3(), old.StepLineB!.Value.V3(), old.ReleaseLineA!.Value.V3(), old.ReleaseLineB!.Value.V3());
            Check("lines: the house's upright edge to stop at, the level roof edge to throw at", MathUtil.Horizontal(s1 - s2) < 0.5f && MathF.Abs(s1.Z - s2.Z) > 30 && MathF.Abs(t1.Z - t2.Z) < 0.5f && MathUtil.Horizontal(t1 - t2) > 8
                && MathUtil.Horizontal(s1 - old.StepPoint!.Value.V3()) < 1.5f && MathF.Abs(t1.Z - 323) < 1f, $"{s1:0} {s2:0} | {t1:0} {t2:0}");

            // #5 of 2026-12-18: to be thrown at the same house edge it stops at, which the crosshair only slides along while running
            var fifth = new LineupResult
            {
                Feet = old.Feet, RunStart = old.RunStart, StepFrom = old.StepFrom, StepLeft = old.StepLeft, Pitch = old.Pitch, Yaw = old.Yaw, Tech = old.Tech, ReleaseDist = 98.7f, ReleaseNote = "edge", StepNote = "edge",
                StepPoint = old.StepPoint, ReleasePoint = new V(-1152, -160, 400), StepLineA = new V(-1152, -160, 427), StepLineB = new V(-1152, -160, 357), ReleaseLineA = new V(-1152, -160, 427), ReleaseLineB = new V(-1152, -160, 357), EdgesTraced = true,
            };
            bool dropped = fifth.DropSlidAlong(); var say = UtilityFinder.UI.LineupText.Steps(fifth);
            Check("lines: an upright line to throw at is taken out of old results, the stop line and level ones stay", dropped && fifth.NoThrowLine && !fifth.NoStopLine && !old.DropSlidAlong() && !old.NoThrowLine
                && say.Contains("line 1") && say.Contains("cross 2") && UtilityFinder.UI.LineupText.Sign(fifth, 5, true).Contains("search again"), say);

            RoomLab.Checks(rootD!, Check);
            var all = CueLab.Stat(rootD!, "de_dust2", 1000);
            Check("lines: all over the map they are on the edge that is crossed", all.n > 300 && all.none < all.n * 0.03f && all.off < all.n * 0.04f && all.hidden < all.n * 0.01f && all.nothing < all.n * 0.03f, $"{all}");

            // the bars they are drawn with: along the line, facing the eye, whole blocks from end to end
            bool facesEye = true; string badTurn = "";
            foreach (var (line, eye) in new (Vector3, Vector3)[] { (s2 - s1, new(-1136, -643, 191)), (t2 - t1, new(-1137, -598, 191)), (new(0, 0, 5), new(3, 4, 0)), (new(0, 0, -5), new(-3, 1, 2)), (new(1, 2, 3), new(-5, 1, 1)), (new(3, -1, 0), new(0, 0, 9)) })
            {
                var (p, y, rl) = UtilityFinder.Render.Draw.Along(line, eye);
                float sp = MathF.Sin(p * MathUtil.Deg), cp = MathF.Cos(p * MathUtil.Deg), sy = MathF.Sin(y * MathUtil.Deg), cy = MathF.Cos(y * MathUtil.Deg), sr = MathF.Sin(rl * MathUtil.Deg), cr = MathF.Cos(rl * MathUtil.Deg);
                var ahead = new Vector3(cp * cy, cp * sy, -sp); var up = new Vector3(cr * sp * cy + sr * sy, cr * sp * sy - sr * cy, cr * cp); // the engine's AngleVectors
                var along = Vector3.Normalize(line); var want = Vector3.Normalize(eye - along * Vector3.Dot(eye, along));
                if (Vector3.Distance(ahead, along) > 0.02f || Vector3.Distance(up, want) > 0.02f) { facesEye = false; badTurn += $" {line}: {ahead} {up} wanted {want}"; }
            }
            var (blocks, letter) = UtilityFinder.Render.Draw.Blocks(55, 1.6f);
            Check("lines: the bars run along them and face the eye", facesEye && MathF.Abs(blocks * letter * 0.708f - 55) < 0.01f && blocks * 3 < 500 && MathF.Abs(letter * 1.213f - 1.6f) < 0.05f, $"{blocks} blocks{badTurn}");

            // their tags: beside the crosshair, large enough to read, not over each other, from where one stops and where one throws
            var stopEye = old.RunStart!.Value.V3() + new Vector3(0, 0, 64); var throwEye = stopEye + MathUtil.Forward(0, old.Yaw) * 45.3f;
            UtilityFinder.Render.Ray seeB = (a, d, m) => sightB.Raycast(a, d, m);
            var tag1 = UtilityFinder.Render.Ground.Beside(seeB, stopEye, old.StepPoint!.Value.V3(), 1, 7); var tag2 = UtilityFinder.Render.Ground.Beside(seeB, throwEye, old.ReleasePoint!.Value.V3(), -1, 8);
            (float l, float r, float lo, float hi, float deg) Box(Vector3 eye, (Vector3 at, float letter) tag, int letters)
            {
                var (p, y) = MathUtil.Angles(tag.at - eye); float dist = Vector3.Distance(eye, tag.at), deg = tag.letter / dist / MathUtil.Deg, half = letters * 0.56f * deg / 2, x = -MathUtil.NormalizeYaw(y - old.Yaw);
                return (x - half, x + half, old.Pitch - p, old.Pitch - p + 1.2f * deg, deg);
            }
            var told2 = new List<string>(); bool fine = true;
            foreach (var eyeT in new[] { stopEye, throwEye })
            {
                var (b1, b2) = (Box(eyeT, tag1, 7), Box(eyeT, tag2, 8));
                bool clear = new[] { b1, b2 }.All(b => b.l > 1f || b.r < -1f || b.lo > 1f || b.hi < -1f), apart = b1.r < b2.l || b2.r < b1.l || b1.hi < b2.lo || b2.hi < b1.lo;
                bool open = new[] { (tag1, b1), (tag2, b2) }.All(q => sightB.LineOfSight(eyeT, q.Item1.at));
                fine &= clear && apart && open && b1.deg > 1.3f && b2.deg > 1.3f;
                told2.Add(FormattableString.Invariant($"1 at {b1.l:0.0}..{b1.r:0.0} ({b1.deg:0.0}°), 2 at {b2.l:0.0}..{b2.r:0.0} ({b2.deg:0.0}°), clear {clear}, apart {apart}, in sight {open}"));
            }
            Check("lines: their tags are beside the crosshair, readable and apart", fine, string.Join(" | ", told2));
        }

        // timing: the ways players really run (from T4 it was 37% too long over the areas' middles)
        var mapT = new MapStore(); mapT.LoadAsync(Path.Combine(rootD, "mapdata"), "de_dust2");
        for (int i = 0; i < 1500 && (mapT.Nav is null || mapT.SightBvh is null || mapT.PlayerBvh is null); i++) Thread.Sleep(20);
        var setupT = new SearchSetup { Nade = NadeType.Smoke, Side = UtilityFinder.Model.Side.T, Target = (V)new Vector3(1146, 2156, 2) };
        var timeT = Timing.Build(setupT, mapT, [t4, new(-1181, -754, 120.2f)], [new(351, 2353, -120.5f), new(160, 2370, -119.9f)], cfg);
        var there = new LineupResult { Feet = new V(222.7f, -88, 9), SpotKind = SpotKind.Corner, Tech = Technique.JumpThrow, Flight = 5f };
        timeT.Apply(there, model);
        float ran = there.DeployBest - 5f - cfg.SmokeBloom - cfg.SetupAnchored;
        Check("timing: the way to the lineup as it is really run", MathF.Abs(ran - RunPath.Seconds(runs[1].Length, cfg.RunSpeed)) < 0.02f && ran < 0.75f * navRun.DistanceTo(navRun.DistancesFrom(t4), new(222.7f, -88, 9)) / cfg.RunSpeed, $"{ran:0.00} s; own side sees it at {timeT.RefEarliest:0.0}-{timeT.RefLatest:0.0} s, the others at {timeT.OtherEarliest:0.0}-{timeT.OtherLatest:0.0} s");
        var atSpawn = new LineupResult { Feet = told.Feet, RunStart = told.RunStart, StepFrom = told.StepFrom, StepLeft = told.StepLeft, SpotKind = SpotKind.Spawn, Tech = Technique.RunJumpThrow, Flight = 8f };
        timeT.Apply(atSpawn, model);
        Check("timing: from a spawn only the moves count", MathF.Abs(atSpawn.DeployWorst - 8f - cfg.SmokeBloom - Timing.Moves(atSpawn, model)) < 0.01f && atSpawn.DeployBest == atSpawn.DeployWorst && Timing.Moves(atSpawn, model) is > 1f and < 2.2f, $"{Timing.Moves(atSpawn, model):0.00} s");
    }


    // at a wall the spot is where the player really stops (recorded standing there), not inside it
    float fence = SpotFinder.Touch(solidH, new(439.5f, -724, -6.6f), Vector3.UnitX).X, tire = SpotFinder.Touch(solidH, new(364, -634.9f, 48.86f), Vector3.UnitX).X;
    Check("spots: at a wall, exactly where the player stops", MathF.Abs(fence - 439.71875f) < 0.01f && MathF.Abs(tire - 363.96875f) < 0.01f, FormattableString.Invariant($"fence {fence:0.000}, tire stack {tire:0.000}"));
    var insideH = spotsH.Where(q => q.Kind is SpotKind.Wall or SpotKind.WallEnd or SpotKind.Corner && MathF.Abs(MathUtil.Horizontal(SpotFinder.Touch(solidH, q.Feet, q.WallA) - q.Feet)) > 0.01f).ToList();
    Check("spots: none inside a wall or off it", insideH.Count == 0, string.Join(" ", insideH.Take(8).Select(q => $"{q.Kind} {q.Feet} {Vector3.Distance(SpotFinder.Touch(solidH, q.Feet, q.WallA), q.Feet):0.00}")));

    // outlines on the ground: never below it
    var sightH = MeshH(".sight.tri");
    UtilityFinder.Render.Ray rayH = (a, d, m) => sightH.Raycast(a, d, m);
    // the user's throw area of 2026-12-18: its points are in walls, the last one even under the floor behind the garage wall, which
    // only stops players: its number was inside that wall
    var wallsH = Ground.Both(rayH, (a, d, m) => solidH.Raycast(a, d, m));
    Vector3[] ownPts = [new(767.6f, -35.6f, 35.8f), new(129.1f, 144.9f, 8.5f), new(-412.1f, -1072f, 106.8f), new(-314.6f, -1183.1f, 86.1f), new(165.3f, -1176.7f, 0), new(198.7f, -1018.8f, 9), new(443.5f, -1023.4f, 0), new(461.6f, -640f, 6.4f), new(781.5f, -416f, -32)];
    var openPts = ownPts.Select(q => Ground.Open(wallsH, q, navH.Centers)).ToList();
    bool SeenFromPaths(Vector3 q) => navH.Centers.Where(w => Vector3.Distance(w, q) < 400).Any(w => Ground.Visible(wallsH, q + new Vector3(0, 0, 12), w + new Vector3(0, 0, 64)));
    Check("edit numbers: a point in a wall is marked in front of it", openPts.Zip(ownPts).All(q => SeenFromPaths(q.First) && MathUtil.Horizontal(q.First - q.Second) < 70f) && !SeenFromPaths(ownPts[8]) && openPts[8].Z > 0,
        string.Join(" ", openPts.Zip(ownPts).Select(q => FormattableString.Invariant($"{MathUtil.Horizontal(q.First - q.Second):0}"))) + " u away");
    var garageEye = new Vector3(735, -330, 72);
    Check("edit numbers: seen from in front of the garage", Ground.Seen(wallsH, openPts[8], garageEye) is { } n9 && Ground.Visible(wallsH, n9, garageEye) && Vector3.Distance(n9, openPts[8]) < 40f);
    // a ping on that wall, a hair inside: stays on the side of the one who pinged
    var wallHit = garageEye + Vector3.UnitX * (wallsH(garageEye, Vector3.UnitX, 200f) ?? 0);
    var pinged = Ground.Before(wallsH, wallHit + Vector3.UnitX * 1f, garageEye);
    Check("pings: on a wall, the point stays on this side of it", pinged.X < wallHit.X - 0.5f && pinged.X > wallHit.X - 6f && Ground.Visible(wallsH, pinged, garageEye), FormattableString.Invariant($"{wallHit.X - pinged.X:0.0} u in front"));
    var lineG = Ground.Follow(rayH, new(364, -640, 49), new(440, -300, 3));
    float deepest = 0;
    for (int i = 0; i + 1 < lineG.Count; i++)
        for (int k = 0; k <= 8; k++)
        {
            var q = Vector3.Lerp(lineG[i], lineG[i + 1], k / 8f);
            if (sightH.Raycast(q + new Vector3(0, 0, 0.02f), Vector3.UnitZ, 6f) is { } up && sightH.FloorBelow(q + new Vector3(0, 0, up + 1f), 8f) is { } f) deepest = MathF.Max(deepest, f - q.Z);
        }
    Check("outlines: on the ground, not in it", lineG.Count is > 3 and < 80 && deepest < 1f, FormattableString.Invariant($"{lineG.Count} points, {deepest:0.0} u under a surface at most"));
    var ledge = Ground.Follow(rayH, doorH.Points[0], doorH.Points[^1], 12f);
    Check("outlines: straight on a narrow ledge", ledge.All(q => q.Z > 36f), $"lowest {ledge.Min(q => q.Z):0}");
    // signs: room all around, at a spot in a corner too
    var wantH = new Vector3(364, -634.9f, 48.9f + 84f);
    var (atH, roomH) = Ground.Place(rayH, wantH, 40f, 8f);
    Check("signs: moved to where they can turn freely", roomH > 8f && Ground.Room(rayH, atH, 40f, 8f) >= roomH - 0.01f, FormattableString.Invariant($"at the spot {Ground.Room(rayH, wantH, 40f, 8f):0} u, moved {Vector3.Distance(atH, wantH):0} u to {roomH:0} u"));
    var eyeS = new Vector3(364, -634.9f, 48.9f + 46f);
    var (atS, roomS) = Ground.Beside(rayH, eyeS, 110f, 45f, 25f);
    Check("explanation sign: in sight of the spot, beside the aim", sightH.LineOfSight(eyeS, atS) && roomS > 10f && MathF.Abs(MathUtil.NormalizeYaw(MathUtil.Angles(atS - eyeS).Item2 - 110f)) > 40f,
        FormattableString.Invariant($"{Vector3.Distance(eyeS, atS):0} u away, {roomS:0} u room"));
}

// Several lineups shown: which one is the player on
{
    LineupResult L(float x, float yaw, Technique t, bool crouchAim = false) => new() { Feet = new Vector3(x, 0, 0), Pitch = -20, Yaw = yaw, Tech = t, CrouchAim = crouchAim, Detonation = new Vector3(0, 900, 0) };
    var (a, b, c) = (L(0, 90, Technique.CrouchJumpThrow, true), L(0, 90, Technique.Stand), L(60, 90, Technique.JumpThrow));
    LineupResult[] all = [a, b, c];
    var at = new Vector3(1, 0, 0);
    var run = L(0, 90, Technique.RunJumpThrow); run.RunStart = new Vector3(0, -100, 0);
    Check("markers switched off come back on leaving the spot, not while correcting it, jumping or running up", !LineupMatch.Left(b, new(20, 0, 0)) && !LineupMatch.Left(b, new(0, 10, 55)) &&
        LineupMatch.Left(b, new(60, 0, 0)) && LineupMatch.Left(b, new(0, 0, 100)) && !LineupMatch.Left(run, new(0, 150, 0)) && LineupMatch.Left(run, new(0, 400, 0)));
    Check("shown lineups: the nearest, then by crouching", LineupMatch.Pick(all, at, -20, 90, true, null) == a && LineupMatch.Pick(all, at, -20, 90, false, null) == b &&
        LineupMatch.Pick(all, new(50, 0, 0), -20, 90, false, b) == c && LineupMatch.Pick(all, new(500, 0, 0), -20, 90, false, null) is null);
    Check("shown lineups: a throw is matched by how it was made", LineupMatch.Thrown(all, at, -20, 90, true, true, null) == a && LineupMatch.Thrown(all, at, -20, 90, false, false, null) == b &&
        LineupMatch.Thrown(all, new(58, 0, 0), -20, 90, true, false, null) == c && LineupMatch.Thrown(all, at, -20, 130, false, false, null) is null);
    {
        // #3 and #1 of 2026-12-18 17:49: the run-up of #3 leads over the place where the side-step of #1 ends, and their lines swapped on the way
        LineupResult Run(Vector3 from, Vector3 start, Vector3 feet, float pitch, float yaw, float left) => new()
            { StepFrom = from, StepLeft = left, RunStart = start, Feet = feet, Pitch = pitch, Yaw = yaw, Tech = Technique.RunJumpThrow, Detonation = new Vector3(-1254, 2249, 3) };
        var one = Run(new(-980, -754, 120.2f), new(-1132.9f, -759.1f, 120.1f), new(-1136.7f, -643.4f, 126.4f), -19.22f, 91.9f, 152.9f);
        var three = Run(new(-1076, -843, 116.8f), new(-1129.1f, -844.8f, 116.6f), new(-1135.1f, -669.1f, 128.3f), -19.85f, 91.95f, 53f);
        LineupResult[] two = [one, three];
        // as in UpdateActive: what was picked last is handed on
        string Walk(LineupResult own, float aimPitch, float aimYaw, bool moving)
        {
            LineupResult? on = own; int swaps = 0; var fwd = MathUtil.Forward(0, aimYaw);
            foreach (var (p, q) in new[] { (own.StepFrom!.Value.V3(), own.RunStart!.Value.V3()), (own.RunStart!.Value.V3(), own.Feet.V3() + fwd * 60f) })
                for (float k = 0; k <= 1f; k += 0.02f)
                {
                    var next = LineupMatch.Pick(two, Vector3.Lerp(p, q, k), aimPitch, aimYaw, false, on, on: on, moving: moving);
                    if (next != on) swaps++;
                    on = next;
                }
            return $"{swaps} swaps, ends on {(on == own ? "its own" : "another")}";
        }
        var walks = new[] { Walk(three, -19.653f, 91.879f, true), Walk(three, -19.653f, 91.879f, false), Walk(three, -19.2f, 91.9f, true), Walk(one, -19.22f, 91.9f, true), Walk(one, -19.85f, 91.95f, false) };
        Check("shown lineups: the one begun stays, lines and all, until the throw", walks.All(w => w == "0 swaps, ends on its own"), string.Join(" | ", walks));
        Check("shown lineups: another takes over for who goes to its start, none far from the way", LineupMatch.Pick(two, new(-982, -752, 120), -19.8f, 91.9f, false, three, on: three) == one &&
            LineupMatch.Pick(two, new(-1129, -1100, 120), -19.8f, 91.9f, false, three, on: three) is null && LineupMatch.Pick(two, new(-1076, -843, 117), -19.2f, 91.9f, false, one, on: one) == three);
        var late = new Vector3(-1135.1f, -632.5f, 163.9f); // thrown at 17:50:36, on #3 and 37 u past its line
        Check("shown lineups: a throw let go late still counts for the one begun", LineupMatch.Thrown(two, late, -19.653f, 91.879f, true, false, three) == three);
        var mid = new Vector3(-1133.7f, -674.6f, 127.1f);
        Check("readout: on the run only the place beside it counts", LineupMatch.RunFrom(three, mid) is { } back && MathUtil.Horizontal(back - three.RunStart!.Value.V3()) < 3f && LineupMatch.RunFrom(three, three.StepFrom!.Value.V3()) is null
            && LineupMatch.RunFrom(three, three.RunStart!.Value.V3()) is null && LineupMatch.RunFrom(three, new(-1180, -700, 120)) is null, $"{LineupMatch.RunFrom(three, mid)}");
    }
    a.SpotNote = "touch the wall on your right and slide along it until the crosshair, looking straight down, is just past the edge of the tire under you";
    a.RefType = RefKind.Surface; a.RefNote = "a corner where two outlines meet on the ceiling 83 u away"; a.TimingKnown = true;
    var sign = Html.Wrap(LineupText.Sign(a, 1, true), 52);
    Check("explanation: fits on a sign", System.Text.Encoding.UTF8.GetByteCount(sign) < 500 && !sign.Contains('*'), $"{System.Text.Encoding.UTF8.GetByteCount(sign)} bytes, {sign.Split('\n').Length} lines");
    var hintH = Html.RenderHint("#1", LineupText.Steps(a), LineupText.Icons(a, NadeType.Smoke, Side.T));
    using (var iconsH = new IconServer(_ => { }, 0))
    using (var http = new HttpClient())
    {
        bool strangers = false;
        try { _ = http.GetByteArrayAsync($"http://127.0.0.1:{iconsH.Port}/crouch.png").Result; } catch (AggregateException) { strangers = true; }
        var meH = iconsH.For("127.0.0.1:27005")!;
        string before = Html.Pictures(LineupText.Icons(a, NadeType.Smoke, Side.T), meH);
        bool pngs = new[] { "crouch_aim", "probe" }.Concat(from m in new[] { "standing", "crouched", "walking", "running", "jumpthrow", "crouched_jumpthrow", "walking_jumpthrow", "running_jumpthrow" } from k in new[] { "left", "right", "both" } select $"{m}_{k}").All(n => http.GetByteArrayAsync(meH.Url(n)).Result is [0x89, 0x50, 0x4E, 0x47, ..]);
        int missing = (int)http.GetAsync(meH.Url("..%2Fsecret")).Result.StatusCode;
        string after = Html.Pictures(LineupText.Icons(a, NadeType.Smoke, Side.T), meH);
        var stL = L(0, 90, Technique.Stand); stL.Click = Click.Left;
        var stR = L(0, 90, Technique.Stand); stR.Click = Click.Right;
        string own = Html.Pictures(LineupText.Icons(stL, NadeType.Smoke, Side.T), meH), plain = Html.Pictures(LineupText.Icons(stL, NadeType.Smoke, Side.T));
        LineupResult With(Technique t, Click k) { var r = L(0, 90, t); r.Click = k; return r; }
        var unlike = (from t in Enum.GetValues<Technique>() from k in Enum.GetValues<Click>() let r = With(t, k)
            let want = (t switch { Technique.Stand => "standing", Technique.JumpThrow => "jumpthrow", Technique.RunJumpThrow => "running_jumpthrow", Technique.WalkJumpThrow => "walking_jumpthrow", Technique.CrouchThrow => "crouched", Technique.WalkThrow => "walking", Technique.RunThrow => "running", _ => "crouched_jumpthrow" }) + (k == Click.Left ? "_left" : k == Click.Right ? "_right" : "_both")
            where Html.Pictures(LineupText.Icons(r, NadeType.Smoke, Side.T), meH) != $"<img src='{meH.Url(want)}'>" select want).ToList();
        var up = L(0, 90, Technique.JumpThrow, true); up.Click = Click.Both;
        Check("hint: aimed crouched, thrown standing: the crouching figure comes first", Html.Pictures(LineupText.Icons(up, NadeType.Smoke, Side.T), meH) == $"<img src='{meH.Url("crouch_aim")}'> <img src='{meH.Url("jumpthrow_both")}'>");
        Check("hint: every throw has its own picture", unlike.Count == 0, string.Join(", ", unlike));
        Check("hint: a standing left click is one picture, or the game's own three", own == $"<img src='{meH.Url("standing_left")}'>" && plain.Split("<img").Length == 4 && plain.Contains("customplayer.svg") && plain.Contains("smokegrenade.svg") && plain.Contains("mouse_left.svg")
            && !Html.Pictures(LineupText.Icons(stR, NadeType.Smoke, Side.T), meH).Contains("standing_left"), own + " | " + plain);
        // this PC's own network address stands in for a friend's
        var lanH = System.Net.Dns.GetHostAddresses("").FirstOrDefault(i => i.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(i));
        using var openH = new IconServer(_ => { }, 0, friends: true);
        bool friendOk = lanH is null;
        if (openH.For(lanH + ":27005") is { } friendH)
        {
            bool ownOnly = !openH.For("127.0.0.1:27005")!.Works && !friendH.Works;
            friendOk = http.GetByteArrayAsync(friendH.Url("probe")).Result.Length > 0 && ownOnly && friendH.Works && !openH.For("127.0.0.1:27005")!.Works && !friendH.Url("crouch").Contains("127.0.0.1");
        }
        Check("hint: a friend's game gets the pictures from this PC's network address, only with friends allowed", friendOk && iconsH.For("192.168.1.20:27005") is null && strangers);
        {
            // friends over Steam's relay ("[U:1:x]:0"): from a folder on the web, only if every file there is ours
            using var web = new System.Net.HttpListener();
            int webPort = 20000 + Environment.ProcessId % 20000; string baseW = $"http://127.0.0.1:{webPort}/";
            web.Prefixes.Add(baseW); web.Start();
            var filesW = openH.WebFiles.ToDictionary(f => f.File, f => f.Body);
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    var ctx = await web.GetContextAsync();
                    var parts = ctx.Request.Url!.AbsolutePath.Trim('/').Split('/');
                    if (parts[0] == "bad" && parts[1].StartsWith("walking_left-") || !filesW.TryGetValue(parts[^1].Replace(".png", ""), out var body)) ctx.Response.StatusCode = 404;
                    else ctx.Response.OutputStream.Write(body);
                    ctx.Response.Close();
                }
            });
            IconServer Web(string url) { var s = new IconServer(_ => { }, 0, web: url); SpinWait.SpinUntil(() => s.WebChecked, 15000); return s; }
            const string relay = "[U:1:12345]:0";
            using var goodW = Web(baseW + "good/"); using var namedW = Web(baseW + "good/{name}.png"); using var badW = Web(baseW + "bad/");
            Check("hint: friends over the relay get the pictures from the web, if all are there", goodW.For(relay) is { Works: true } gw && gw.Url("standing_left").StartsWith(baseW + "good/standing_left-") && gw.ProbeTag() == ""
                && http.GetByteArrayAsync(gw.Url("standing_left")).Result.Length > 100 && namedW.For(relay)?.Url("standing_left") == gw.Url("standing_left") && badW.For(relay) is null && openH.For(relay) is null
                && goodW.For("127.0.0.1:27005") is { Works: false });
        }
        using (var again = new IconServer(_ => { }, 0))
        {
            // the plugin loaded anew while the game keeps the pictures it has: a new test picture, the same address for the same content
            string Path(IconServer.Client c, string n) => new Uri(c.Url(n)).AbsolutePath;
            var meAgain = again.For("127.0.0.1:27005")!;
            Check("hint: a reload is noticed by the client, unchanged pictures keep their address", Path(meH, "probe") != Path(meAgain, "probe") && Path(meH, "standing_left") == Path(meAgain, "standing_left")
                && Path(meH, "standing_left") is { Length: > 22 } && http.GetByteArrayAsync(meAgain.Url("probe")).Result.Length > 0 && meAgain.Works, meAgain.Url("probe") + " " + meAgain.Url("standing_left"));
        }
        Check("hint: own pictures only once the client has loaded the test picture", before.Contains("inairkill.svg") && before.Contains("probe-") && pngs && missing == 404
            && after.Contains(meH.Url("crouched_jumpthrow_right")) && !after.Contains("inairkill") && !after.Contains("probe"), after);
    }
    {
        (string Key, bool Host)[] here = [("friend", false), ("me", true), ("other", false)];
        string? Who(string? chosen, params (string Key, bool Host)[] ps) => Lead.Of(ps.Select(p => Tuple.Create(p.Key, p.Host)), p => p.Item1, p => p.Item2, chosen)?.Item1;
        Check("lead: the host, or the one they chose while they are here", Who(null, here) == "me" && Who("other", here) == "other" && Who("gone", here) == "me"
            && Who("gone", ("friend", false)) is null && Who(null, ("friend", false)) is null);
        Check("lead: the host is whoever plays on this PC", Lead.IsThisPc("127.0.0.1:27005") && Lead.IsThisPc("loopback") && !Lead.IsThisPc("203.0.113.7:27005") && !Lead.IsThisPc(null) && !Lead.IsThisPc("")
            && (System.Net.Dns.GetHostAddresses("").FirstOrDefault(i => i.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) is not { } own || Lead.IsThisPc($"{own}:27005"))
            && Lead.Key(0, "192.168.1.20:27005", "Al") == Lead.Key(0, "192.168.1.20:40000", "Al") && Lead.Key(5, "a", "x") == Lead.Key(5, "b", "y"));
    }
    {
        var radar = Places.Load(Path.Combine(rootD, "mapdata", "de_dust2.places.json"))!;
        SearchSetup Make(string name, Vector3 from, Vector3 to) => new() { Name = name, Target = to, Areas = [new ThrowArea { Closed = true, Corners = [from, from + new Vector3(60, 0, 0), from + new Vector3(0, 60, 0)] }] };
        Vector3 longH = new(330, -560, 0), midH = new(-470, 1605, 53), topH = new(1146, 2156, 2);
        var two = new MapSession { Current = Make("Smoke (T) #4", longH, midH), Saved = [Make("Smoke (T) #2", longH, midH), Make("Smoke (T) #3", longH, topH)] };
        SetupName.Refresh(two, radar.At);
        string first = two.Current.Name, saved = two.Saved[0].Name;
        two.KeepCurrent(); two.KeepCurrent();
        SetupName.Refresh(two, radar.At);
        Check("names: from place to place, the same places numbered, saving never replaces another setup",
            saved == "Outside Long → Mid Doors" && first == "Outside Long → Mid Doors (2)" && two.Saved.Count == 3 && two.Saved[0].Name == saved && two.Saved[2].Name == first && two.Current.Name == first,
            string.Join(" | ", two.Saved.Select(x => x.Name)));
        two.Saved[0].Named = true; two.Saved[0].Name = "my smoke";
        SetupName.Refresh(two, radar.At);
        Check("names: a typed one stays, and is cleaned", two.Saved[0].Name == "my smoke" && SetupName.Clean("\"  A *long*\tdoors\nsmoke \"") == "A long doors smoke" && SetupName.Clean(new string('x', 90)).Length == 40
            && SetupName.Auto(new SearchSetup(), radar.At) == "New search" && SetupName.Auto(new SearchSetup { Target = topH }, radar.At).StartsWith("to "), SetupName.Clean("\"  A *long*\tdoors\nsmoke \""));
    }
    {
        // aiming at a shown spot from far away: E throws it from there; several on one spot take turns
        LineupResult At(float x, float y) { var r = L(0, 90, Technique.JumpThrow, false); r.Feet = new Vector3(x, y, 0); r.RunStart = null; return r; }
        var far = new List<LineupResult> { At(1000, 0), At(1000, 300), At(1001, 1), At(2000, 0) };
        int Num(LineupResult r) => far.IndexOf(r) + 1;
        Vector3 eyeS = new(0, 0, 64), toA = new(1000, 0, -54);
        LineupResult? Aim(Vector3 view, LineupResult? now = null, LineupResult? picked = null) => LineupMatch.AimedAt(far, eyeS, view, Num, now, picked);
        Check("spot sign: the spot under the crosshair, none beside it", Aim(toA) == far[0] && Aim(new(1000, 300, -54)) == far[1] && Aim(new(1000, 150, -54)) is null && Aim(new(-1, 0, 0)) is null);
        Check("spot sign: lineups on one spot take turns, the one shown stays", Aim(toA, picked: far[2]) == far[2] && Aim(toA, now: far[2]) == far[2] && LineupMatch.NextHere(far, far[0], Num) == far[2]
            && LineupMatch.NextHere(far, far[2], Num) == far[0] && LineupMatch.NextHere(far, far[1], Num) == far[1]);
        far[0].Click = far[1].Click = Click.Left; far[2].Tech = Technique.RunJumpThrow; far[2].Click = Click.Both;
        string both = LineupText.ThrowSign(LineupMatch.Here(far, far[2], Num), far[2], Num), alone = LineupText.ThrowSign(LineupMatch.Here(far, far[1], Num), far[1], Num);
        Check("spot sign: every throw of the spot with its type, the next one marked", both == "2 throws from this spot\n#1 Jumpthrow · left click\n> #3 Running jumpthrow · left+right click <\nTap E: throw #3, then #1"
            && alone == "#2 Jumpthrow · left click\nTap E: throw it from here", both + " | " + alone);
        var crowd = Enumerable.Range(0, 15).Select(_ => { var r = At(0, 0); r.Tech = Technique.CrouchJumpThrow; r.Click = Click.Both; return r; }).ToList();
        Check("spot sign: fits however many there are", crowd.All(n => LineupText.ThrowSign(crowd, n, r => crowd.IndexOf(r) + 1) is var t && System.Text.Encoding.UTF8.GetByteCount(t) <= 500 && t.Contains($"> #{crowd.IndexOf(n) + 1} ")));
    }
    {
        long calc = 0, real = 0;
        var st = new SearchStatus { Real = () => real, Step = "Trying throws" };
        st.StartRound("corners", [new(1, 0, 0), new(2, 0, 0), new(3, 0, 0), new(4, 0, 0)], () => calc);
        calc = 1_000_000; st.Done = 2; st.Hits = 7;
        bool half = st.Spots == 2 && st.Calculated == 1_000_000 && st.Full.Contains("CALCULATING") && st.Full.Contains("2 of 4 spots") && st.Full.Contains("Round 1: corners") && st.Full.Contains("1,000,000 throws calculated, 7 lineups hit");
        st.EndRound();
        long second = 5;
        st.StartRound("open", [new(4, 0, 0), new(5, 0, 0)], () => second);
        st.EndRound(); st.EndRound();
        st.Throwing = true; st.Speed = 8f; real = 60; st.Tested = 60; st.Confirmed = 58;
        Check("search status: calculating or throwing, spots counted once, throws added up", half && st.Spots == 5 && st.Calculated == 1_000_005 && st.Full.Contains("THROWING real grenades in the game (8x speed)")
            && st.Full.Contains("Real grenades: 60 · 58 of 60 lineups confirmed") && st.Sum == "5 different spots, 1,000,005 throws calculated, 60 real grenades thrown" && !st.Hint.Any(c => char.IsDigit(c) && c != '8'), st.Full);
        var (fit, size) = Html.FitPanel("SEARCHING  ·  300 s\n" + st.Full);
        Check("search status: fits the floating text", System.Text.Encoding.UTF8.GetByteCount(fit) < 470 && size > 0.6f && Html.HintLines(st.Hint + "\n*R* = hide the numbers") <= 5, FormattableString.Invariant($"scale {size:0.00}, {fit.Split('\n').Length} lines"));
    }
    var tall = new List<string>();
    foreach (var t in Enum.GetValues<Technique>())
        foreach (var k in Enum.GetValues<Click>())
            foreach (bool low in new[] { false, true })
            {
                var r = L(0, 90, t, low && !t.Crouched()); r.Click = k; r.LevelMark = new Vector3(1, 2, 3); r.TickMarks = [new Vector3(1, 2, 3)]; r.TickNames = "-1y, -2x";
                if (t.Moves()) { r.RunStart = new Vector3(0, -100, 0); r.ReleaseNote = "x"; r.ReleaseMark = BigCrosshair.LevelLine; }
                int n = Html.HintLines(LineupText.Hint(r) + "\n" + LineupText.Keys(false, true, 1));
                if (!LineupText.Hint(r).StartsWith("*BIG CROSSHAIR*") || !LineupText.Hint(r).EndsWith("\n" + LineupText.Steps(r))) tall.Add($"{t} {k}: aim not first");
                if (n > 5) tall.Add($"{t} {k}: {n}");
            }
    {
        var m = new ThrowModel();
        // let go at full speed: 7 ticks further on; let go early: still speeding up
        var (vFar, atFar) = m.Release(Technique.RunThrow, 200f);
        var (vNear, atNear) = m.Release(Technique.RunThrow, 10f);
        var (vWalk, atWalk) = m.Release(Technique.WalkThrow, 60f);
        var (vJump, atJump) = m.Release(Technique.RunJumpThrow, 10f);
        Check("throws on the ground: the player runs on until the grenade is made", MathF.Abs(vFar - 245f) < 1f && MathF.Abs(atFar - 200f - 245f * 7 / 64f) < 0.5f && MathF.Abs(vWalk - 127.4f) < 1f && MathF.Abs(atWalk - 60f - 127.4f * 7 / 64f) < 0.3f
            && vNear > m.TakeoffSpeed(Technique.RunThrow, 10f) + 30f && atNear > 10f + 7 / 64f * m.TakeoffSpeed(Technique.RunThrow, 10f) && vJump == m.TakeoffSpeed(Technique.RunJumpThrow, 10f) && MathF.Abs(atJump - 10f - vJump * 0.1f) < 0.01f,
            FormattableString.Invariant($"{vFar:0.0} at {atFar:0.0}, {vNear:0.0} at {atNear:0.0}, {vWalk:0.0} at {atWalk:0.0}"));
        // the launch is the formula that recorded throws confirm, from the state on the ground
        bool same = true;
        foreach (var (t, eye, speed, duck) in new[] { (Technique.CrouchThrow, 46f, 0f, true), (Technique.WalkThrow, 64f, 127.4f, false), (Technique.RunThrow, 64f, 245f, false) })
            foreach (var k in Enum.GetValues<Click>())
            {
                var (p1, v1) = m.Launch(new ThrowSpec(new(10, 20, 30), -25f, 40f, t, k) { Speed = speed > 0 ? speed : null });
                var (p2, v2) = m.Predict(new(10, 20, 30 + eye), -25f, 40f, k.Strength(), MathUtil.Forward(0, 40f) * speed, true, duck);
                same &= Vector3.Distance(p1, p2) < 0.01f && Vector3.Distance(v1, v2) < 0.01f;
            }
        Check("throws on the ground: launched from the eye and speed the player has there", same);
        var old = System.Text.Json.JsonSerializer.Deserialize<UtilityFinderConfig>("{\"Techniques\":[\"Stand\",\"JumpThrow\"],\"CrouchJumpThrows\":false}", new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } })!;
        Check("techniques: settings saved before the new throws get them too", old.ActiveTechniques.SequenceEqual([Technique.Stand, Technique.JumpThrow, Technique.CrouchThrow, Technique.WalkThrow, Technique.RunThrow]), string.Join("/", old.ActiveTechniques));
        var gr = L(0, 90, Technique.RunThrow); gr.Click = Click.Left; gr.RunStart = new Vector3(0, -100, 0); gr.ReleaseNote = "x"; gr.ReleaseDist = 75;
        Check("throws on the ground: the texts say throw, not jump", !LineupText.Sign(gr, 1, true).Contains("jump", StringComparison.OrdinalIgnoreCase) && !Exporter.HowTo(gr).Contains("jump", StringComparison.OrdinalIgnoreCase)
            && LineupText.Steps(gr) == "*RUN* (W) straight ahead → *THROW* at the orange line, keep moving → *LEFT CLICK*" && LineupMatch.Thrown([gr], gr.Feet.V3(), gr.Pitch, gr.Yaw, false, false, null) == gr, LineupText.Sign(gr, 1, true) + " | " + Exporter.HowTo(gr));
    }
    Check("hint: every throw's text fits the box", tall.Count == 0 && Html.HintLines("*STAND* still → *JUMPTHROW* → *LEFT CLICK*") == 2 && Html.HintLines("R: markers (rings + areas)") == 1, string.Join(", ", tall));
    Check("hint: bold keywords and pictures", hintH.Contains("<b><font color='#FFD24D'>CROUCH</font></b>") && hintH.Contains("<b><font color='#FFD24D'>JUMPTHROW</font></b>") && hintH.Contains("hud/deathnotice/inairkill.svg") && !hintH.Contains('*'), hintH);
    var longText = string.Join(' ', Enumerable.Repeat("a longer explanation", 22));
    var (fitted, scale) = Html.FitPanel(longText);
    Check("menu text: long ones get smaller, not higher", (fitted.Split('\n').Length) * scale <= 6.5f && scale < 1f && Html.FitPanel("short").scale == 1f, FormattableString.Invariant($"{fitted.Split('\n').Length} lines at {scale:0.00}"));
}

// Target shapes: a point with a circle, a line with a width, an outline
{
    var pointT = new TargetShape([new(0, 0, 10)], false, 24f);
    var lineT = new TargetShape([new(0, 0, 10), new(200, 0, 10), new(200, 100, 10)], false, 10f);
    var areaT = new TargetShape([new(0, 0, 10), new(200, 0, 10), new(200, 60, 10), new(60, 60, 10), new(60, 200, 10), new(0, 200, 10)], true, 10f); // an L
    Check("target: point", pointT.Contains(new(20, 0, 10)) && !pointT.Contains(new(30, 0, 10)) && pointT.Goals.Count == 1);
    Check("target: line counts along its whole length, both sides", lineT.Contains(new(100, 8, 10)) && lineT.Contains(new(205, 90, 12)) && !lineT.Contains(new(100, 30, 10)) && !lineT.Contains(new(-15, 0, 10))
        && lineT.Contains(lineT.Center) && lineT.Goals.All(lineT.Contains), $"middle {lineT.Center}, {lineT.Goals.Count} goals");
    Check("target: area counts inside its outline only", areaT.Contains(new(30, 180, 12)) && areaT.Contains(new(190, 30, 50)) && areaT.Contains(new(100, -5, 12)) && !areaT.Contains(new(100, -8, 12)) && !areaT.Contains(new(120, 120, 10)) && !areaT.Contains(new(30, 30, -60)) && !areaT.Contains(new(30, 30, 200))
        && areaT.Contains(areaT.Center) && areaT.Goals.All(areaT.Contains) && areaT.Goals.Any(g => g.Y > 120) && areaT.Goals.Any(g => g.X > 120), $"middle {areaT.Center}, {areaT.Goals.Count} goals, room {areaT.Radius:0}");
    var setupT = new SearchSetup { Nade = NadeType.Smoke, Target = new Vector3(1, 2, 3) };
    var oldT = System.Text.Json.JsonSerializer.Deserialize<SearchSetup>("{\"Nade\":\"Smoke\",\"Target\":{\"X\":1,\"Y\":2,\"Z\":3},\"Radius\":8}")!;
    setupT.TargetPoints = [new Vector3(0, 0, 0), new Vector3(100, 0, 0), new Vector3(0, 100, 0)]; setupT.TargetClosed = true;
    var backT = System.Text.Json.JsonSerializer.Deserialize<SearchSetup>(System.Text.Json.JsonSerializer.Serialize(setupT))!;
    Check("target: saved setups, old and new", TargetShape.Of(oldT, 8f)!.Kind == TargetKind.Point && TargetShape.Of(backT, 8f)!.Kind == TargetKind.Area);
}

// Texture details on a made-up map: four 64×64 u walls at x = 300 (0.25 u per texel) and a floor with one mark.
{
    const int N = 256;
    byte[] Tex(Func<int, int, byte> f) { var t = new byte[N * N]; for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) t[y * N + x] = f(x, y); return t; }
    var texs = new[]
    {
        Tex((_, _) => 190),                                                                      // 0 plain
        Tex((x, y) => (byte)(Math.Abs(x - 140) <= 3 && Math.Abs(y - 120) <= 3 ? 40 : 190)),      // 1 one dark dot
        Tex((x, y) => (byte)(x % 16 < 6 && y % 16 < 6 ? 40 : 190)),                              // 2 the same dot over and over
        Tex((_, y) => (byte)(y < 128 ? 70 : 190)),                                               // 3 painted band, edge at half height
    };
    string lookPath = Path.Combine(tmp, "test.look");
    using (var w = new BinaryWriter(new System.IO.Compression.BrotliStream(File.Create(lookPath), System.IO.Compression.CompressionLevel.Fastest)))
    {
        void V(float x, float y, float z) { w.Write(x); w.Write(y); w.Write(z); }
        w.Write(0x314C4655); w.Write(texs.Length);
        foreach (var t in texs) { w.Write((ushort)N); w.Write((ushort)N); w.Write(false); w.Write(t); var mid = new byte[N / 4 * (N / 4)]; Array.Fill(mid, (byte)128); w.Write(mid); w.Write(mid); }
        w.Write(texs.Length);
        for (int i = 0; i < texs.Length; i++) { w.Write((byte)0); w.Write(i); w.Write(-1); w.Write(-1); w.Write(0f); V(1, 1, 1); V(1, 1, 1); w.Write($"test{i}"); }
        V(0, 0, 0); V(1, 1, 1); // positions are whole units from 0
        w.Write(5);
        void LookQuad(int mat, (int x, int y, int z)[] p, (float u, float v)[] uv)
        {
            w.Write(mat); V(1, 1, 1); w.Write(4); w.Write(6); w.Write(false);
            foreach (var axis in new Func<(int x, int y, int z), int>[] { q => q.x, q => q.y, q => q.z }) { int last = 0; foreach (var q in p) { w.Write((ushort)(axis(q) - last)); last = axis(q); } }
            foreach (var t in uv) w.Write(t.u);
            foreach (var t in uv) w.Write(t.v);
            foreach (int d in new[] { 0, 1, 1, -2, 2, 1 }) w.Write(d); // 0 1 2, 0 2 3
        }
        for (int i = 0; i < 4; i++)
            LookQuad(i, [(300, 100 + i * 100, 0), (300, 164 + i * 100, 0), (300, 164 + i * 100, 64), (300, 100 + i * 100, 64)], [(0, 1), (1, 1), (1, 0), (0, 0)]);
        LookQuad(1, [(0, 100, 0), (64, 100, 0), (64, 164, 0), (0, 164, 0)], [(0, 1), (1, 1), (1, 0), (0, 0)]);
    }
    var finder = new DetailFinder(MapLook.Load(lookPath, new Vector3(-10), new Vector3(1000)));
    List<Detail> Aim(int wall)
    {
        var eye = new Vector3(0, 132 + wall * 100, 32);
        return finder.InAimWindow(eye, 0, 0, Enumerable.Range(0, 16).Select(k => k * MathF.Tau / 16).Select(a => eye + MathUtil.Forward(MathF.Sin(a), MathF.Cos(a)) * 300).ToList());
    }
    var dot = new Vector3(300, 235, 34); // texel (140, 120) of wall 1
    var one = Aim(1);
    Check("texture details: the one dot on a wall is found, to half a unit", one.Count > 0 && Vector3.Distance(one[0].Point, dot) < 0.5f && one[0].Note == "dark mark",
        one.Count == 0 ? "none" : FormattableString.Invariant($"{one[0].Note} {one[0].Quality:0.00}, {Vector3.Distance(one[0].Point, dot):0.00} u off"));
    var none = Aim(0); var many = Aim(2); var band = Aim(3);
    Check("texture details: none on a plain wall, among identical dots, or on a straight line", none.Count == 0 && many.Count == 0 && band.Count == 0, $"{none.Count}/{many.Count}/{band.Count}");
    var floorMark = new Vector3(35, 134, 0);
    var onFloor = finder.OnFloor(new Vector3(32, 132, 0), 64f, Enumerable.Range(0, 16).Select(k => k * MathF.Tau / 16).Select(a => new Vector3(32 + 8 * MathF.Cos(a), 132 + 8 * MathF.Sin(a), 0)).ToList());
    Check("texture details: the mark on an open floor", onFloor.Count > 0 && Vector3.Distance(onFloor[0].Point, floorMark) < 0.5f, $"{onFloor.Count} found: {string.Join(", ", onFloor.Select(d => d.Point))}");
    // looking 20° up from 200 u away, running at the wall: the crosshair comes down across the painted edge (z = 32)
    var lineEye = new Vector3(100, 432, -26);
    var crossed = finder.LinesCrossed(lineEye, -20f, 0f, 2f, 120f);
    float expect = 200f - (32f + 26f) / MathF.Tan(20f * MathUtil.Deg);
    Check("texture lines: the painted edge is crossed where it should be", crossed.Count == 1 && MathF.Abs(crossed[0].Dist - expect) < 2f && MathF.Abs(crossed[0].A.Z - 32) < 0.6f && MathF.Abs(crossed[0].B.Z - 32) < 0.6f,
        FormattableString.Invariant($"{crossed.Count} lines: {string.Join(", ", crossed.Select(l => l.Dist.ToString("0.0")))}, expected {expect:0.0}"));
    Check("texture lines: none on a plain wall", finder.LinesCrossed(new Vector3(100, 132, -26), -20f, 0f, 2f, 120f).Count == 0);
}

// Mistakes found by reading through the plugin (2026-12-22)
{
    // two floors that meet at x = 64 and two walls that meet at y = 64: a ray exactly along the seam must not slip through
    var (sa, sb, sc) = (new List<Vector3>(), new List<Vector3>(), new List<Vector3>());
    void Face(Vector3 p, Vector3 q, Vector3 r, Vector3 s) { sa.AddRange([p, p]); sb.AddRange([q, r]); sc.AddRange([r, s]); }
    for (int i = 0; i < 8; i++)
    {
        Face(new(i * 64, 0, 0), new(i * 64 + 64, 0, 0), new(i * 64 + 64, 256, 0), new(i * 64, 256, 0));
        Face(new(600, i * 64, 0), new(600, i * 64 + 64, 0), new(600, i * 64 + 64, 128), new(600, i * 64, 128));
    }
    var seams = Bvh.FromTriangles([.. sa], [.. sb], [.. sc]);
    var through = new List<string>();
    for (int i = 0; i <= 8; i++)
        foreach (float y in new[] { 0f, 100f, 256f })
            if (seams.FloorBelow(new Vector3(i * 64, y, 50), 200) is not { } z || MathF.Abs(z) > 0.01f) through.Add($"floor x={i * 64} y={y}");
    for (int i = 0; i <= 8; i++)
        foreach (float z in new[] { 0f, 50f, 128f })
            if (seams.Raycast(new Vector3(520, i * 64, z), Vector3.UnitX, 200) is not { } d || MathF.Abs(d - 80) > 0.01f) through.Add($"wall y={i * 64} z={z}");
    Check("rays exactly on the seam of two surfaces, or on a rim, hit them", through.Count == 0, $"{through.Count} slip through: {string.Join(", ", through.Take(5))}");

    // a throw from the ground has no time since the jump (NaN): it is recorded all the same
    var throwsFile = Path.Combine(tmp, "throws.jsonl");
    var recorder = new ThrowRecorder(throwsFile);
    var standing = new UserThrow { Player = null!, Nade = NadeType.Smoke, Snap = new PlayerSnap(Vector3.Zero, new(0, 0, 64), -20, 45, Vector3.Zero, 1f), StartPos = new(10, 10, 60), StartVel = new(400, 400, 300) };
    string? error = null;
    try { recorder.Record("test", standing, new ThrowModel(), float.NaN); } catch (Exception ex) { error = ex.GetType().Name; }
    Check("a throw from the ground is recorded", error is null && recorder.Count == 1 && File.ReadAllLines(throwsFile).Length == 1, error ?? $"{recorder.Count}");

    // ranked again with other weights and back: the same list, nothing lost on the way
    var weightsA = new UtilityFinderConfig { WeightTiming = 0.4f, WeightPrecision = 0.4f, WeightComplexity = 0.2f };
    var weightsB = new UtilityFinderConfig { WeightTiming = 0.05f, WeightPrecision = 0.05f, WeightComplexity = 0.9f };
    LineupResult Way(Technique tech, bool crouch, float precision, float pitch) => new() { Feet = new Vector3(0, 0, 0), Pitch = pitch, Yaw = 80, Tech = tech, CrouchAim = crouch, Precision = precision, TimingScore = 80, AimTol = 1, PosTol = 1 };
    var first = Ranker.Rank([Way(Technique.JumpThrow, true, 95, -30), Way(Technique.JumpThrow, false, 70, -30.2f), Way(Technique.RunJumpThrow, false, 90, -10), Way(Technique.Stand, false, 40, -50)], weightsA);
    var other = Ranker.Rank(first, weightsB, keepAll: true);
    var again = Ranker.Rank(other, weightsA, keepAll: true);
    Check("other ranking weights drop no result, and the old ones bring the old order back", first.Count >= 3 && other.Count == first.Count && again.SequenceEqual(first),
        $"{first.Count}, {other.Count}, {again.Count}; without keepAll {Ranker.Rank(first, weightsB).Count}");

    // saving leaves only the finished file
    var kept = new MapSession { Map = "de_test" };
    kept.Save(tmp); kept.Current.Name = "second"; kept.Save(tmp);
    Check("a session is saved over the old one, no half-written file stays", MapSession.Load(tmp, "de_test").Current.Name == "second" && !File.Exists(Path.Combine(tmp, "de_test.json.new")));
}

Directory.Delete(tmp, true);
Console.WriteLine($"\n{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
