using System.Numerics;
using UtilityFinder;
using UtilityFinder.MapData;
using UtilityFinder.Render;
using UtilityFinder.Search;
using UtilityFinder.Util;

/// <summary>fastsim numberwhy x y z [reach]: from everywhere players get to around an outline's point, where its number goes and whether it is seen there.</summary>
static class NumberWhy
{
    public static void Run(string repo, Vector3 at, float around, string map = "de_dust2")
    {
        string M(string ext) => Path.Combine(repo, "mapdata", map + ext);
        var b = Bvh.Load(M(".tri")); var sight = Bvh.Load(M(".sight.tri")); var player = Bvh.Load(M(".player.tri"));
        var reach = new Reach(player, Reach.Starts(NavGraph.Load(M(".nav.json")), []), [at - new Vector3(around), at + new Vector3(around)]);
        var nav = NavGraph.Load(M(".nav.json"));
        var inWall = at;
        if (Environment.GetEnvironmentVariable("UF_WHY") is not null)
            foreach (var w in nav.Centers.Where(w => MathUtil.Horizontal(w - at) < 350f && MathF.Abs(w.Z - at.Z) < 160).OrderBy(w => MathUtil.Horizontal(w - at)).Take(30))
            {
                var eye = w + new Vector3(0, 0, 30); var to = new Vector3(at.X - eye.X, at.Y - eye.Y, 0); float len = to.Length(); to /= len;
                string H(Bvh v) => v.Raycast(eye, to, len + 100f) is { } d ? $"{d - len:0}" : "-";
                Console.WriteLine(FormattableString.Invariant($"  from ({w.X:0} {w.Y:0} {w.Z:0}) {len:0} u: hits (past the point) solid {H(b)}, sight {H(sight)}, player {H(player)}; reached {reach.Levels(w.X, w.Y, w.Z + 40).Any(z => MathF.Abs(z - w.Z) < 24)}"));
            }
        Ray walls = Ground.Both((o, d, max) => sight.Raycast(o, d, max), (o, d, max) => player.Raycast(o, d, max));
        at = Ground.Open(walls, at, nav.Centers);
        Console.WriteLine(FormattableString.Invariant($"point {inWall} is shown at {at}, {Vector3.Distance(at, inWall):0} u away"));
        foreach (var (name, bvh) in new[] { ("sight and player", sight) })
        {
            Ray ray = walls;
            int n = 0, none = 0, hidden = 0;
            var far = new List<float>(); var bad = new List<string>();
            for (float x = -around; x <= around; x += 24)
                for (float y = -around; y <= around; y += 24)
                    foreach (var z in reach.Levels(at.X + x, at.Y + y, at.Z + 200))
                    {
                        var eye = new Vector3(at.X + x, at.Y + y, z + 64);
                        n++;
                        if (Ground.Seen(ray, at, eye) is not { } p) { none++; if (bad.Count < 8) bad.Add($"none from ({eye.X:0} {eye.Y:0} {eye.Z:0})"); continue; }
                        far.Add(Vector3.Distance(p, at));
                        var dir = Vector3.Normalize(p - eye);
                        // the whole number, against what is really drawn and what is solid
                        if (new[] { b, sight, player }.Any(v => v.Raycast(eye, dir, Vector3.Distance(p, eye) - 1f) is not null)) { hidden++; if (bad.Count < 8) bad.Add($"hidden at ({p.X:0} {p.Y:0} {p.Z:0}) from ({eye.X:0} {eye.Y:0} {eye.Z:0})"); }
                    }
            Console.WriteLine($"{name}: {n} eyes, {none} without a place, {hidden} where it is hidden, {far.DefaultIfEmpty().Average():0} u from the point on average | {string.Join("; ", bad)}");
        }
    }
}
