using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Render;
using UtilityFinder.Search;
using UtilityFinder.Util;

/// <summary>fastsim cues &lt;session.json&gt; &lt;map&gt;: the lines to stop and throw at of every result, saved and traced, where they and their tags are in the view, and how far the edge one sees is off.</summary>
static class CueLab
{
    /// <summary>fastsim cuestat &lt;map&gt;: lines for the crossings of random runs and side-steps all over a map: how many have one, and does the crosshair really meet it.</summary>
    public static (int n, int none, int off, int hidden, int nothing) Stat(string repo, string map, int runs = 4000)
    {
        string M(string ext) => Path.Combine(repo, "mapdata", map + ext);
        var (sight, player, nade) = (Bvh.Load(M(".sight.tri")), Bvh.Load(M(".player.tri")), Bvh.Load(M(".tri")));
        var edges = new MapFeatures(sight);
        var screen = new RefScreen(nade, edges, new UtilityFinder.Sim.ThrowModel(), new UtilityFinder.UtilityFinderConfig(), player, sight, null);
        var centers = NavGraph.Load(M(".nav.json")).Centers;
        int n = 0, none = 0, off = 0, hidden = 0, nothing = 0; var worst = new List<string>(); var gate = new object();
        Parallel.For(0, runs, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
        {
            var rnd = new Random(i);
            var at = centers[rnd.Next(centers.Length)];
            if (SpotFinder.StandZ(player, at) is not { } z) return;
            at.Z = z;
            float pitch = -5 - rnd.NextSingle() * 35, yaw = rnd.NextSingle() * 360 - 180;
            var dir = MathUtil.Forward(pitch, yaw); var fwd = MathUtil.Forward(0, yaw);
            foreach (var cue in screen.ReleaseCues(at, pitch, yaw).Take(3))
            {
                if (!RefScreen.PathClear(player, at, fwd, cue.Dist)) break; // nobody runs through walls
                var line = screen.EdgeLine(at, pitch, yaw, cue);
                // the eye: back along the view from the crossing, over the run so far
                var flatWay = MathUtil.Horizontal(cue.Point - at) - cue.Dist; var eye = cue.Point - dir * (flatWay / MathF.Cos(pitch * MathUtil.Deg));
                lock (gate)
                {
                    n++;
                    if (line is not { } l) { none++; if (worst.Count < 6) worst.Add(FormattableString.Invariant($"none: {at:0} {pitch:0.0} {yaw:0.0} {cue.Note} at {cue.Point:0}")); continue; }
                    var ab = l.b - l.a; float t = Math.Clamp(Vector3.Dot(cue.Point - l.a, ab) / ab.LengthSquared(), 0, 1);
                    float deg = MathUtil.AngleBetween(dir, Vector3.Normalize(l.a + ab * t - eye));
                    if (deg > 0.35f) { off++; if (worst.Count < 12) worst.Add(FormattableString.Invariant($"{deg:0.00}° off: {at:0} {pitch:0.0} {yaw:0.0} {cue.Note} {cue.Point:0} {l.a:0} {l.b:0}")); }
                    if (new[] { 0.15f, 0.5f, 0.85f }.Count(f => !sight.LineOfSight(eye, l.a + ab * f + Vector3.Normalize(eye - l.a - ab * f) * 4f)) > 1) hidden++;
                    // an edge parts two surfaces: what is seen on either side of it is not the same
                    (bool, float, Vector3) See(Vector3 p) { var d = Vector3.Normalize(p - eye); return sight.Raycast(eye, d, 4000f, out float dd, out var nn) ? (true, dd, nn) : (false, 0, default); }
                    bool Parts(float f, float beside)
                    {
                        var p = l.a + ab * f; var side = Vector3.Normalize(Vector3.Cross(ab, p - eye)) * (Vector3.Distance(p, eye) * beside);
                        var (x, y) = (See(p + side), See(p - side));
                        return x.Item1 != y.Item1 || x.Item1 && (MathF.Abs(x.Item2 - y.Item2) > 12f || Vector3.Dot(x.Item3, y.Item3) < 0.9f);
                    }
                    if (!new[] { 0.3f, 0.5f, 0.7f }.Any(f => Parts(f, 0.006f) || Parts(f, 0.001f) || Parts(f, 0.0004f))) { nothing++; if (nothing < 5) worst.Add(FormattableString.Invariant($"parts nothing: {at:0} {pitch:0.0} {yaw:0.0} {cue.Note} {cue.Point:0} {l.a:0} {l.b:0}")); }
                }
            }
        });
        Console.WriteLine($"{map}: {n} crossings, {none} without a line, {off} more than 0.35° off, {hidden} mostly hidden, {nothing} with the same surface on both sides");
        if (runs >= 4000) foreach (var w in worst) Console.WriteLine("   " + w);
        return (n, none, off, hidden, nothing);
    }

    public static void Run(string repo, string file, string map)
    {
        string M(string ext) => Path.Combine(repo, "mapdata", map + ext);
        var sight = Bvh.Load(M(".sight.tri")); var edges = new MapFeatures(sight);
        var all = System.Text.Json.JsonSerializer.Deserialize<MapSession>(File.ReadAllText(file))!.Results;
        int n = 0;
        var (player, nade) = (Bvh.Load(M(".player.tri")), Bvh.Load(M(".tri")));
        foreach (var r in all)
        {
            n++;
            var was = (r.StepLineA, r.StepLineB, r.ReleaseLineA, r.ReleaseLineB);
            r.TraceEdges(edges, sight);
            var stop = r.StepEnd.V3() + new Vector3(0, 0, r.AimEyeHeight); var fwd = MathUtil.Forward(0, r.Yaw);
            if (r.StepPoint is { } sp) Show("stop ", stop, sp.V3(), r.StepNote, was.StepLineA, was.StepLineB, r.StepLineA, r.StepLineB, MathF.Sign(r.StepLeft), "1: STOP");
            if (r.ReleasePoint is { } rp) Show("throw", stop + fwd * (r.ReleaseDist ?? 0), rp.V3(), r.ReleaseNote, was.ReleaseLineA, was.ReleaseLineB, r.ReleaseLineA, r.ReleaseLineB, r.StepLeft > 0 ? -1 : 1, "2: THROW");

            void Show(string what, Vector3 eye, Vector3 at, string note, V? a0, V? b0, V? a, V? b, float side, string tag)
            {
                var look = new DetailFinder(MapLook.Load(M(".look"), eye - new Vector3(1200), eye + new Vector3(1200)));
                string In(Vector3 p) { var (pi, y) = MathUtil.Angles(p - eye); return FormattableString.Invariant($"({-MathUtil.NormalizeYaw(y - r.Yaw):0.0} {r.Pitch - pi:0.0})"); }
                string L(V? p, V? q) => p is { } x && q is { } z ? FormattableString.Invariant($"{x.V3():0} - {z.V3():0} seen {In(x.V3())} - {In(z.V3())}") : "none";
                Console.WriteLine($"#{n} {what} {note}");
                Console.WriteLine($"   saved  {L(a0, b0)}");
                Console.WriteLine($"   traced {L(a, b)}");
                var (pos, letter) = Ground.Beside((f, d, m) => sight.Raycast(f, d, m), eye, at, side, tag.Length);
                Console.WriteLine(FormattableString.Invariant($"   tag at {In(pos)}, {Vector3.Distance(pos, eye):0} of {Vector3.Distance(at, eye):0} u away, letters {letter:0.0} u"));
                if (a is null && what == "throw")
                {
                    var sc = new RefScreen(nade, edges, new UtilityFinder.Sim.ThrowModel(), new UtilityFinder.UtilityFinderConfig(), player, sight, look);
                    if (sc.EdgeLine(r.StepEnd.V3(), r.Pitch, r.Yaw, new RefScreen.Cue(r.ReleaseDist ?? 0, at, note)) is { } se) (a, b) = (se.a, se.b);
                    Console.WriteLine($"   in a search {L(a, b)}");
                }
                if (a is not { } la || b is not { } lb) return;
                // where the drawn map changes across the line, in degrees from it
                var line = Vector3.Normalize(lb.V3() - la.V3()); var dir = Vector3.Normalize(at - eye);
                var across = Vector3.Normalize(Vector3.Cross(dir, line));
                string res = "";
                (bool, float, Vector3)? last = null;
                for (float t = -1.5f; t <= 1.5f; t += 0.02f)
                {
                    bool hit = look.See(eye, Vector3.Normalize(dir + across * MathF.Tan(t * MathUtil.Deg)), 4000f, out float d, out var nn);
                    if (last is { } o && (o.Item1 != hit || hit && (MathF.Abs(o.Item2 - d) > 10f || Vector3.Dot(o.Item3, nn) < 0.8f))) res += FormattableString.Invariant($" {t:0.00}");
                    last = (hit, d, nn);
                }
                Console.WriteLine($"   edges one sees, degrees off it:{(res == "" ? " none" : res)}");
            }
        }
    }
}
