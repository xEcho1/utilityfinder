using System.Numerics;
using UtilityFinder;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Search;
using UtilityFinder.Sim;
using UtilityFinder.Util;

/// <summary>fastsim step &lt;map&gt; x y z pitch yaw: from a place in the open, where a step left or right ends, what is there, and what the crosshair passes on the way back.</summary>
static class StepLab
{
    public static void Run(string repo, string map, Vector3 at, float pitch, float yaw)
    {
        string M(string ext) => Path.Combine(repo, "mapdata", map + ext);
        var player = Bvh.Load(M(".player.tri")); var sight = Bvh.Load(M(".sight.tri")); var nade = Bvh.Load(M(".tri"));
        var details = new DetailFinder(MapLook.Load(M(".look"), at - new Vector3(1200), at + new Vector3(1200)));
        var screen = new RefScreen(nade, new MapFeatures(sight), new ThrowModel(), new UtilityFinderConfig(), player, sight, details);
        at.Z = SpotFinder.StandZ(player, at) ?? at.Z;
        Console.WriteLine(FormattableString.Invariant($"at {at:0.0}: fits {SpotFinder.Fits(player, at)}"));
        Console.WriteLine("release cues: " + string.Join(" | ", screen.ReleaseCues(at, pitch, yaw).Take(8).Select(c => FormattableString.Invariant($"{c.Dist:0.0} {c.Note}"))));
        Console.WriteLine("with objects: " + string.Join(" | ", screen.ReleaseCues(at, pitch, yaw, true).Take(12).Select(c => FormattableString.Invariant($"{c.Dist:0.0} {c.Note} {c.Point:0}"))));
        var corner = new Spot(new Vector3(-982, -638, 128.6f), SpotKind.Corner);
        Console.WriteLine("step from the corner: " + string.Join(" | ", screen.Steps(corner, pitch, yaw, 167f, 60f).Select(c => FormattableString.Invariant($"{c.Left:0.0} {c.Cue.Note} {c.Cue.Point:0}"))));
        foreach (var (name, turn) in new[] { ("left", 90f), ("right", -90f), ("ahead", 0f), ("back", 180f) })
        {
            var dir = MathUtil.Forward(0, yaw + turn); var p = at; float far = 0;
            for (; far < 400f; far += 0.5f)
            {
                var q = p + dir * 0.5f;
                if (SpotFinder.StandZ(player, q) is not { } z || MathF.Abs(z - p.Z) > 18f || !SpotFinder.Fits(player, q with { Z = z }, 0f)) break;
                p = q with { Z = z };
            }
            var gaps = string.Join(" ", Enumerable.Range(0, 4).Select(k => { var a = MathUtil.Forward(0, k * 90f); return FormattableString.Invariant($"{k * 90}°:{SpotFinder.Gap(player, p, new Vector3(MathF.Round(a.X), MathF.Round(a.Y), 0), 24f, out _)?.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) ?? "-"}"); }));
            Console.WriteLine(FormattableString.Invariant($"{name}: {far:0.0} u to {p:0.0}; walls within 24 u: {gaps}"));
        }
    }
}

/// <summary>fastsim landmap &lt;session.json&gt; &lt;map&gt; x y z pitch yaw span cell: from a corner, how many aims around this one land after a step of so much (columns, left) and a run-up of so much (rows).</summary>
static class LandMap
{
    public static void Run(string repo, string file, string map, Vector3 at, float pitch, float yaw, float span, float cell)
    {
        string M(string ext) => Path.Combine(repo, "mapdata", map + ext);
        var player = Bvh.Load(M(".player.tri")); var nade = Bvh.Load(M(".tri"));
        var s = System.Text.Json.JsonSerializer.Deserialize<MapSession>(File.ReadAllText(file))!.Current;
        var shape = TargetShape.Of(s, s.Radius > 0 ? s.Radius : 24f, player)!;
        var model = new ThrowModel();
        at.Z = SpotFinder.StandZ(player, at) ?? at.Z;
        var lefts = Enumerable.Range(-6, 18).Select(i => i * 16f).ToArray(); var runs = new[] { 8f, 16, 24, 32, 40, 48, 56, 64, 80, 100, 130, 160, 200 };
        Console.WriteLine("run\\left " + string.Join("", lefts.Select(l => $"{l,5:0}")));
        var rows = new string[runs.Length];
        Parallel.For(0, runs.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount - 4) }, ri =>
        {
            var sim = new FastSim(nade) { MaxSeconds = 12f, AbortTarget = shape.Center, AbortMargin = 80f };
            var row = new System.Text.StringBuilder($"{runs[ri],8:0} ");
            foreach (float l in lefts)
            {
                int n = 0;
                for (float p = pitch - span; p <= pitch + span; p += cell)
                    for (float y = yaw - span; y <= yaw + span; y += cell)
                    {
                        var f = MathUtil.Forward(0, y); var q = at + new Vector3(-f.Y, f.X, 0) * l;
                        if (SpotFinder.StandZ(player, q) is not { } z || RefScreen.From(player, model, q with { Z = z }, Technique.RunJumpThrow, Click.Left, p, y, runs[ri], _ => 0) is not { } spec) continue;
                        var (p0, v0) = model.Launch(spec);
                        var r = sim.Run(s.Nade, p0, v0);
                        if (r.Detonated && shape.Contains(r.Position)) n++;
                    }
                row.Append($"{(n == 0 ? "." : n.ToString()),5}");
            }
            rows[ri] = row.ToString();
        });
        foreach (var r in rows) Console.WriteLine(r);
    }
}
