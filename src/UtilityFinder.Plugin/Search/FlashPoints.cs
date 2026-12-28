using System.Numerics;
using UtilityFinder.Model;
using UtilityFinder.Sim;
using UtilityFinder.Util;

namespace UtilityFinder.Search;

/// <summary>A place in the air where flashes from the throw areas can pop.</summary>
/// <param name="Spot">The spot it was thrown from (index into the scanned spots).</param>
public readonly record struct Pop(Vector3 Position, int Spot, Technique Tech = Technique.Stand, Click Click = Click.Left, float Pitch = 0, float Yaw = 0);

/// <summary>
/// The next best flash points when nothing pops at the one asked for. A flash pops 1.6 s after the throw wherever it is
/// then, so many points can't be reached from a throw area at all. Out of the places where flashes do pop, the best blind
/// the enemy viewpoints as long as the point asked for would, are near it, and are easy to reach. The closest one is always
/// among them.
/// </summary>
public static class FlashPoints
{
    private const float Cell = 48f;
    /// <summary>What a lost second of white screen (a fading one: a quarter) and reach count for, in units of distance.</summary>
    private const float PerLost = 80f, PerDoubling = 25f;
    /// <summary>Seconds of blindness below which a flash does nothing for the thrower.</summary>
    private const float Useful = 2f;

    /// <param name="sees">Is there a free line between two points? (null: no map data, everything is in view)</param>
    public static List<FlashPoint> Find(IReadOnlyList<Pop> pops, Vector3 asked, IReadOnlyList<Viewpoint> views, float radius,
        Func<Vector3, Vector3, bool>? sees, int max = 3)
    {
        static (int, int, int) Of(Vector3 p) => ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell), (int)MathF.Floor(p.Z / Cell));
        var cells = pops.GroupBy(p => Of(p.Position)).ToDictionary(g => g.Key, g => g.ToList());
        var found = new List<(FlashPoint p, float cost)>();
        FlashBlind[] Blinds(Vector3 at) => views.Select(v => FlashBlind.For(v, at, sees)).ToArray();
        var wanted = Blinds(asked); // the point asked for may not flash all of them either
        foreach (var (key, own) in cells)
        {
            var at = own.Aggregate(Vector3.Zero, (a, p) => a + p.Position) / own.Count;
            // the middle of pops on both sides of a wall may lie inside it: take the pop nearest to it
            at = own.MinBy(p => Vector3.DistanceSquared(p.Position, at)).Position;
            var blinds = Blinds(at);
            if (views.Count > 0 ? blinds.All(b => b.Total < Useful) : sees?.Invoke(asked, at) == false) continue; // flashes nobody
            var white = blinds.Where(b => b.White > 0).Select(b => b.White).ToList();
            float lost = blinds.Select((b, i) => MathF.Max(0f, wanted[i].Worth - b.Worth)).Sum();
            int near = 0;
            var from = new HashSet<int>();
            int r = (int)MathF.Ceiling(radius / Cell);
            for (int x = -r; x <= r; x++)
                for (int y = -r; y <= r; y++)
                    for (int z = -r; z <= r; z++)
                        if (cells.TryGetValue((key.Item1 + x, key.Item2 + y, key.Item3 + z), out var c))
                            foreach (var p in c)
                                if (Vector3.Distance(p.Position, at) <= radius) { near++; from.Add(p.Spot); }
            if (near < 3) continue; // a lucky bounce
            float away = Vector3.Distance(at, asked);
            found.Add((new FlashPoint { Point = at, Seen = white.Count, Views = views.Count, LeastWhite = white.Count > 0 ? white.Min() : 0, Away = away, Throws = near, Spots = from.Count },
                away + PerLost * lost - PerDoubling * MathF.Log2(MathF.Min(near, 256))));
        }
        var res = new List<FlashPoint>();
        float apart = MathF.Max(128f, radius * 2f); // others worth showing are somewhere else
        foreach (var (p, _) in found.OrderBy(f => f.cost))
        {
            if (res.Count >= max) break;
            if (res.All(o => Vector3.Distance(o.Point.V3(), p.Point.V3()) >= apart)) res.Add(p);
        }
        if (res.Count > 0 && found.MinBy(f => f.p.Away).p is var closest && closest.Away < res.Min(p => p.Away) - 32f)
        {
            if (res.Count >= max) res.RemoveAt(res.Count - 1);
            res.RemoveAll(o => res.IndexOf(o) > 0 && Vector3.Distance(o.Point.V3(), closest.Point.V3()) < apart);
            res.Add(closest);
        }
        return res;
    }
}
