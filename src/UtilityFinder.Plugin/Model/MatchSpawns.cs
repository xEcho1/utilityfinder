using System.Numerics;

namespace UtilityFinder.Model;

/// <summary>A spawn the game uses in a 5 against 5 match, with the name of its marker ("T4").</summary>
public sealed record SpawnSpot(string Name, Side Side, Vector3 Feet)
{
    /// <summary>Where the player looks when the round starts.</summary>
    public float Yaw { get; init; }
}

/// <summary>
/// Which spawns Premier uses. The map's makers mark them: every spawn has a priority, and the game fills the lowest
/// number first. Premier and Competitive run the same mode on the same maps, so they use the same ones. Read from the maps
/// on 2026-12-18 (enabled, priority 0): Dust2 15 T and 5 CT, Mirage 10/5, Inferno 5/6, Nuke 8/5, Overpass 11/5, Anubis 11/5,
/// Ancient 5/5, Train 6/8, Vertigo 5/5, Cache 10/5. The others are for bigger servers and other modes (2 against 2 switches its own on).
/// </summary>
public static class MatchSpawns
{
    public const int TeamSize = 5;
    /// <summary>A ping this close to a spawn chooses it.</summary>
    public const float PingReach = 24f;

    /// <summary>The spawns in use: switched on, lowest priority number first until a team of five has room.</summary>
    public static List<T> InUse<T>(IEnumerable<T> all, Func<T, bool> enabled, Func<T, int> priority)
    {
        var used = new List<T>();
        foreach (var g in all.Where(enabled).GroupBy(priority).OrderBy(g => g.Key))
        {
            if (used.Count >= TeamSize) break;
            used.AddRange(g);
        }
        return used;
    }

    /// <summary>Numbers them from west to east, so a spawn keeps its name from one map load to the next.</summary>
    public static List<SpawnSpot> Named(Side side, IEnumerable<Vector3> feet)
        => Named(side, feet.Select(p => (p, 0f)));

    public static List<SpawnSpot> Named(Side side, IEnumerable<(Vector3 Feet, float Yaw)> places)
        => places.OrderBy(p => MathF.Round(p.Feet.X)).ThenBy(p => p.Feet.Y).Select((p, i) => new SpawnSpot($"{side}{i + 1}", side, p.Feet) { Yaw = p.Yaw }).ToList();

    public static SpawnSpot? At(IEnumerable<SpawnSpot> spawns, Vector3 at, float reach = PingReach)
        => spawns.Where(s => MathF.Abs(s.Feet.Z - at.Z) < 72f && Vector2.Distance(new(s.Feet.X, s.Feet.Y), new(at.X, at.Y)) <= reach)
            .MinBy(s => Vector3.DistanceSquared(s.Feet, at));
}
