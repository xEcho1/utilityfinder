using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Search;
using UtilityFinder.Sim;
using UtilityFinder.Util;

/// <summary>fastsim room &lt;session.json&gt; &lt;map&gt;: how exact the jump of every moving lineup of a session has to be.</summary>
static class RoomLab
{
    /// <summary>The two lineups of 2026-12-18 that nobody could throw, and one that is easy.</summary>
    public static void Checks(string repo, Action<string, bool, string> check)
    {
        string M(string ext) => Path.Combine(repo, "mapdata", "de_dust2" + ext);
        var (player, nade, sight) = (Bvh.Load(M(".player.tri")), Bvh.Load(M(".tri")), Bvh.Load(M(".sight.tri")));
        var model = new ThrowModel(); var sim = new FastSim(nade); var map = new MapFeatures(sight);
        var target = new Vector3(-1253.7251f, 2249.3774f, 3.1945229f); // of that search
        JumpRoom Room(Vector3 start, float pitch, float yaw, float dist)
            => JumpRoom.Of(sim, model, NadeType.Smoke, Technique.RunJumpThrow, dist, d => RefScreen.From(player, model, start, Technique.RunJumpThrow, Click.Left, pitch, yaw, d, _ => 0f), q => Vector3.Distance(q, target) <= 24f);
        var (two, slope) = (Room(new(-1144.5917f, -413.63715f, 131.28221f), -45.356747f, 91.90623f, 2.1289062f), Room(new(-1128.5917f, -669.63715f, 126.74696f), -26.814573f, 92.74738f, 34.265625f));
        check("a jump after 2 u, and one in the middle of speeding up, only land by luck", two.Ms < JumpRoom.Luck && slope.Ms < JumpRoom.Luck, FormattableString.Invariant($"{two.Ms:0.0} and {slope.Ms:0.0} ms"));
        // at full speed the landing only moves along with the player
        var spec = RefScreen.From(player, model, new(-1128.5917f, -669.63715f, 126.74696f), Technique.RunJumpThrow, Click.Left, -26.8f, 92.7f, 160f, _ => 0f);
        if (spec is not null)
        {
            var (p, v) = model.Launch(spec); var lands = sim.Run(NadeType.Smoke, p, v).Position;
            var far = JumpRoom.Of(sim, model, NadeType.Smoke, Technique.RunJumpThrow, 160f, d => RefScreen.From(player, model, new(-1128.5917f, -669.63715f, 126.74696f), Technique.RunJumpThrow, Click.Left, -26.8f, 92.7f, d, _ => 0f), q => Vector3.Distance(q, lands) <= 24f);
            check("the same jump at full speed has much more room", far.Ms > 3 * MathF.Max(slope.Ms, 5f), FormattableString.Invariant($"{far.Ms:0.0} ms"));
        }
        else check("the same jump at full speed has much more room", false, "no room to run");
        check("seconds to a distance agree with the run", MathF.Abs(JumpRoom.Seconds(model, Technique.RunJumpThrow, 100f) - RunPath.Seconds(100f, model.MoveSpeed(Technique.RunJumpThrow))) < 0.03f,
            FormattableString.Invariant($"{JumpRoom.Seconds(model, Technique.RunJumpThrow, 100f):0.000} and {RunPath.Seconds(100f, model.MoveSpeed(Technique.RunJumpThrow)):0.000} s"));

        Vector3 dir = MathUtil.Forward(-26.814573f, 92.74738f), ahead = MathUtil.Forward(0, 92.74738f), at = new(-1155.0002f, -119.318665f, 451f);
        check("a roof edge running away from the player is slid along, not crossed", EdgeTrace.Along(new(-1155, -148, 451), new(-1155, -107, 451), dir, ahead) > EdgeTrace.MostAlong
            && EdgeTrace.OnlyAlong(map, at, dir, 579f, ahead) && EdgeTrace.Along(new(-1153, -161, 447), new(-1139, -161, 447), dir, ahead) < 0.3f, "");

        var rnd = new Random(5); int off = 0;
        for (int i = 0; i < 300; i++)
        {
            var e = map.Edges[rnd.Next(map.Edges.Count)];
            var q = Vector3.Lerp(e.A, e.B, rnd.NextSingle()) + new Vector3(rnd.NextSingle(), rnd.NextSingle(), rnd.NextSingle()) * 8f;
            if (!map.Near(q, 12f).Where(n => EdgeTrace.Off(n.A, n.B, q) <= 12f).ToHashSet().SetEquals(map.Edges.Where(n => EdgeTrace.Off(n.A, n.B, q) <= 12f))) off++;
        }
        check("edges near a point are found like by going through all", off == 0, $"{off} of 300 differ");

        LineupResult R(float? ms, float x) => new() { Feet = new Vector3(x, 0, 0), Pitch = -30, Yaw = x / 10, Tech = Technique.RunJumpThrow, Precision = ms is null ? 40 : Ranker.JumpScore(ms.Value), JumpMs = ms, TimingScore = 80 };
        var cfg = new UtilityFinder.UtilityFinderConfig();
        check("lineups that land by luck stay out of the results", Ranker.Rank([R(5, 0), R(40, 300), R(null, 600)], cfg) is { Count: 2 } good && good.All(r => !r.ByLuck), "");
        check("also when another pass had nothing else", Ranker.WithoutLuck([R(40, 0), R(0, 300)]).Count == 1, "");
        check("without any other the best of them are shown", Ranker.Rank(Enumerable.Range(0, 6).Select(i => R(5, i * 300)), cfg).Count == 3, "");
    }

    public static void Run(string repo, string file, string map)
    {
        string M(string ext) => Path.Combine(repo, "mapdata", map + ext);
        var (player, nade) = (Bvh.Load(M(".player.tri")), Bvh.Load(M(".tri"))); var model = new ThrowModel(); var sim = new FastSim(nade);
        var session = System.Text.Json.JsonSerializer.Deserialize<MapSession>(File.ReadAllText(file))!;
        var s = session.Found ?? session.Current; var shape = TargetShape.Of(s, s.Radius > 0 ? s.Radius : 24f, player)!;
        int n = 0;
        var screen = new RefScreen(nade, new MapFeatures(Bvh.Load(M(".sight.tri"))), model, new UtilityFinder.UtilityFinderConfig(), player, Bvh.Load(M(".sight.tri")));
        foreach (var r in session.Results)
        {
            n++;
            if (r.RunStart is not { } start || r.ReleaseDist is not { } dist) continue;
            var room = JumpRoom.Of(sim, model, s.Nade, r.Tech, dist, d => RefScreen.From(player, model, start.V3(), r.Tech, r.Click, r.Pitch, r.Yaw, d, _ => 0f), shape.Contains);
            Console.WriteLine(FormattableString.Invariant($"#{n} {r.Tech} from {r.SpotKind}: jump after {dist:0.0} u ({JumpRoom.Seconds(model, r.Tech, dist) * 1000:0} ms), {room.Early:0} u early to {room.Late:0} u late lands = {room.Ms:0} ms; aim ±{r.AimTol:0.00}° spot ±{r.PosTol:0} u, precision {r.Precision:0}, score {r.Score:0}"));
            Console.WriteLine("   crossings: " + string.Join(" ", screen.ReleaseCues(start.V3(), r.Pitch, r.Yaw).Select(c => FormattableString.Invariant($"{c.Dist:0.0}{(screen.EdgeLine(start.V3(), r.Pitch, r.Yaw, c) is { } l && EdgeTrace.Along(l.a, l.b, MathUtil.Forward(r.Pitch, r.Yaw), MathUtil.Forward(0, r.Yaw)) is var al && al > 0.9f ? "(slid along)" : "")}"))));
        }
    }
}
