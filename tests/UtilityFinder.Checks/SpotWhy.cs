using System.Numerics;
using UtilityFinder;
using UtilityFinder.MapData;
using UtilityFinder.Search;

/// <summary>fastsim spotwhy x y z dx dy: step by step, why a player box pushed against a wall there is or isn't a spot.</summary>
static class SpotWhy
{
    public static void Run(string repo, Vector3 p, Vector3 ax, string map = "de_dust2")
    {
        string M(string ext) => Path.Combine(repo, "mapdata", map + ext);
        var b = Bvh.Load(M(".player.tri"));
        var reach = new Reach(b, Reach.Starts(NavGraph.Load(M(".nav.json")), []), [p - new Vector3(100), p + new Vector3(100)]);
        var side = new Vector3(ax.Y, ax.X, 0);
        Console.WriteLine($"levels {string.Join(" ", reach.Levels(p.X, p.Y, p.Z + 100).Select(z => $"{z:0.0}"))}; floor {b.FloorBelow(p + new Vector3(0, 0, 40), 200):0.0}");
        foreach (float h in new[] { 10f, 17.5f, 18.25f, 19f, 22f, 28f, 40f, 62f })
            Console.WriteLine($"  at {h}: " + string.Join("  ", new[] { -15.5f, 0f, 15.5f }.Select(o => b.Raycast(p + new Vector3(0, 0, h) + side * o, ax, 120f, out float d, out var n) ? FormattableString.Invariant($"{d - 16:0.00} (n {-Vector3.Dot(n, ax):0.000})") : "-")));
        var g = SpotFinder.Gap(b, p, ax, 100f, out int c);
        Console.WriteLine($"gap {g} contacts {c}");
        if (g is not { } g1) return;
        var q = p + ax * g1;
        Console.WriteLine(FormattableString.Invariant($"at {q}: fits 0.25 {SpotFinder.Fits(b, q)}, 0.5 {SpotFinder.Fits(b, q, 0.5f)}, 1 {SpotFinder.Fits(b, q, 1f)}, pinned {SpotFinder.Pinned(b, q, ax)}, gap there {SpotFinder.Gap(b, q, ax, 0.5f, out _)}, stand {reach.CanStand(q)}"));
    }
}
