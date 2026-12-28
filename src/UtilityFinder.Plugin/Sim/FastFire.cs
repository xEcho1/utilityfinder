using System.Numerics;
using UtilityFinder.MapData;

namespace UtilityFinder.Sim;

/// <summary>
/// A molotov fire's spread, offline, in the map's geometry: fast enough to judge thousands of landing places, but only a
/// likeness of the game's (whose exact fire depends on the throw to a hair). Its rules, read from 640 real fires
/// (de_nuke, de_dust2, 2026-12-21):
///  - every new flame grows from an earlier one, 45–75 u from it (incendiary 28–55 u), outward: within about 100° of the
///    way from the first flame to its parent; the first flame's own go anywhere, ahead when the throw was fast;
///  - no flame is further than 150 u from the first (incendiary 110 u): one that would be stands on that circle;
///  - a wall stops a flame where it is (in corridors flames stand 15 u from their parents);
///  - over an edge a flame falls up to about 190 u (28 edges of 36 to 408 u on Cache, 2026-12-22: down to 187 u flames went over,
///    from 192 u on none did);
///  - at most 16 flames.
/// What this misses, real fires measure: the search lights its lineups in the engine.
/// </summary>
public sealed class FastFire(Bvh solid)
{
    public const int MaxFlames = 16;
    /// <summary>How far down a flame falls from the one it grew from.</summary>
    public const float Fall = 188f;
    public static float Range(bool incendiary) => incendiary ? 110f : 150f;
    private static (float near, float far) Step(bool incendiary) => incendiary ? (28f, 55f) : (45f, 75f);

    /// <summary>Where the flames of one fire stand. <paramref name="ahead"/>: the throw's way and speed along the ground.</summary>
    public List<Vector3> Spread(Vector3 start, Vector2 ahead, bool incendiary, Random rng)
    {
        var flames = new List<Vector3>(MaxFlames) { start };
        var (near, far) = Step(incendiary);
        float range = Range(incendiary), speed = ahead.Length();
        float throwAngle = MathF.Atan2(ahead.Y, ahead.X);
        float apart = near * Apart;
        for (int tries = 0; flames.Count < MaxFlames && tries < 240; tries++)
        {
            // mostly from one of the newest: the fire grows outward in chains (the first ones always from the first flame)
            int n = flames.Count;
            int pi = n <= 2 ? 0 : rng.NextDouble() < Chain ? n - 1 - rng.Next(Math.Min(Newest, n)) : rng.Next(n);
            var p = flames[pi];
            float angle;
            if (pi == 0)
                angle = speed < 130f ? (float)(rng.NextDouble() * MathF.Tau) : throwAngle + Normal(rng) * (speed < 400f ? 1.2f : 0.85f);
            else
                angle = MathF.Atan2(p.Y - start.Y, p.X - start.X) + (float)(rng.NextDouble() + rng.NextDouble() - 1) * Spread2;
            var dir = new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0);
            float d = near + (float)rng.NextDouble() * (far - near);
            var from = p + new Vector3(0, 0, 16f);
            if (solid.Raycast(from, dir, d) is { } hit)
            {
                if (hit < near * Retry) continue; // into a wall: try another way
                d = hit - 4f;
                if (d < 8f) continue;
            }
            var q = p + dir * d;
            var off = new Vector2(q.X - start.X, q.Y - start.Y);
            if (off.Length() > range) { off *= range / off.Length(); q = new Vector3(start.X + off.X, start.Y + off.Y, q.Z); }
            bool crowded = false;
            foreach (var f in flames) if (Vector2.DistanceSquared(new(f.X, f.Y), new(q.X, q.Y)) < apart * apart) { crowded = true; break; }
            if (crowded) continue;
            if (solid.FloorBelow(new Vector3(q.X, q.Y, p.Z + 20f), 20f + Fall) is not { } floor) continue;
            flames.Add(new Vector3(q.X, q.Y, floor));
        }
        return flames;
    }

    // fitted to the real fires (FastFire against 640 of them: 5 % off on average where a spot burns)
    public static double Chain = 0.3; public static int Newest = 3; public static float Retry = 1f, Spread2 = 2.2f, Apart = 0.95f;

    private static float Normal(Random rng)
    {
        double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
        return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2));
    }
}
