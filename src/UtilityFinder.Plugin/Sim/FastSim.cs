using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Model;

namespace UtilityFinder.Sim;

/// <summary>
/// Grenade flight on the map's collision mesh, in managed code: thousands of throws per second on any thread,
/// for pre-screening. The engine stays the judge: everything the search keeps is thrown for real afterwards.
///
/// Rules, measured against the CS2 engine (98 real throws thrown again by the engine, 2026-12-17):
/// - the engine moves a grenade twice per tick, 1/128 s each. Per step the velocity takes the full gravity step
///   (800 × 0.4) and the move uses the average (exact parabola at the step's ends);
/// - the grenade collides as a box of ±2 u (its centre rests 2.03 u above the mesh floor), edges and corners included;
/// - a bounce reflects the velocity and scales it by 0.45;
/// - floors only (normal.z &gt; 0.7): an impact faster than 690 u/s loses more, × (1.5 − sin angle), never above 1
///   (head-on: 0.225 in total);
/// - after a bounce the grenade moves the rest of the step with the reflected velocity (no gravity);
/// - a floor bounce slower than 20 u/s stops the grenade (smokes pop there).
/// Result: median landing error 0.05 u, 97 of 98 within 3 u; the last one is decided by a hair at an edge.
/// </summary>
public sealed class FastSim(Bvh bvh)
{
    public const float Dt = 1f / 64f;
    public float Gravity { get; init; } = 800f * Simulator.ThrowGravity;   // 320
    public float Elasticity { get; init; } = Simulator.ThrowElasticity;    // 0.45
    public float StopSpeed { get; init; } = 20f;
    public float FloorNormalZ { get; init; } = 0.7f;
    public float HardImpactSpeed { get; init; } = 690f;
    public bool HardImpactRule { get; init; } = true;
    /// <summary>
    /// Flash: it pops on the 104th tick, not after its nominal 1.5 s (21 engine throws, one of them a copy of a real one
    /// that popped within 0.1 u of it, 2026-12-17). 8 ticks are up to 80 u of flight.
    /// </summary>
    public float FlashSeconds { get; init; } = 104f / 64f;
    public float FuseSeconds { get; init; } = 105f / 64f; // HE: fuse 1.5 s, but it only checks every 0.2 s (measured: 105 ticks)
    public float MollyAirSeconds { get; init; } = 129f / 64f; // molotov_throw_detonate_time 2 s, goes off on the next check (measured: 129 ticks)
    public float MollyMaxSlopeCos { get; init; } = 0.866f; // weapon_molotov_maxdetonateslope 30°
    public float MaxSeconds { get; init; } = 20f;
    public float Hull { get; init; } = 2f;

    /// <summary>
    /// Search shortcut: stop (as not detonated) once the grenade can no longer come within AbortMargin of this point.
    /// With s the speed it would have down at the point's height, the flight to the next floor covers at most v·s/g.
    /// After a contact (45% of the speed is left) it goes on: (0.45 s)²/g, and so on, together 0.25 s²/g when it
    /// only bounces at that height. Coming down over roofs and ledges it picks up speed again in between, so the
    /// share is AbortBounceShare instead: 0 of 1877 throws lost that end at the target's height (Dust2, Mirage;
    /// 1.82·v·s/g, used until 2026-12-16, was short for a grenade that is slow high up and lost 1). Throws that end
    /// more than 64 u below the point are stopped on purpose: they can't reach it any more.
    /// </summary>
    public Vector3? AbortTarget { get; init; }
    public float AbortMargin { get; init; } = 300f;
    /// <summary>The points Result.Closest is measured to (default: AbortTarget).</summary>
    public IReadOnlyList<Vector3>? Watch { get; init; }
    public float AbortBounceShare { get; init; } = 0.4f;

    /// <summary>
    /// Molotovs: report where the fire starts, not where it bursts. One that bursts in the air lights the ground up to
    /// <see cref="Model.Fire.MostAir"/> below; higher up it stays where it burst (and lights nothing).
    /// </summary>
    public bool FireStart { get; init; }

    private bool OutOfReach(Vector3 pos, Vector3 vel)
    {
        var t = AbortTarget!.Value;
        float dx = pos.X - t.X, dy = pos.Y - t.Y;
        float dist = MathF.Sqrt(dx * dx + dy * dy) - AbortMargin;
        if (dist <= 0) return false;
        float s2 = vel.LengthSquared();
        float under = s2 + 2f * Gravity * (pos.Z - t.Z + 64f);
        if (under <= 0) return true;
        float s = MathF.Sqrt(under);
        float reach = s / Gravity * (MathF.Sqrt(s2) + AbortBounceShare * s) + 16f;
        return dist > reach;
    }

    private static readonly Vector3[] Corners =
    [
        new(-1, -1, -1), new(1, -1, -1), new(-1, 1, -1), new(1, 1, -1),
        new(-1, -1, 1), new(1, -1, 1), new(-1, 1, 1), new(1, 1, 1),
    ];

    /// <summary>Average the floor normals of all box contacts within this distance of the first (terrain facets).</summary>
    public float SmoothFloor { get; init; } = 1f;

    /// <summary>The whole box against the mesh, edges and corners included (off: its middle and 8 corner rays only).</summary>
    public bool ExactBox { get; init; } = true;
    /// <summary>The game moves a grenade twice per tick (1/128 s each).</summary>
    public int StepsPerTick { get; init; } = 2;

    private bool Sweep(Vector3 pos, Vector3 dir, float len, out float dist, out Vector3 normal)
    {
        if (ExactBox && Hull > 0) return bvh.SweepBox(pos, Hull, dir, len, out dist, out normal);
        bool hit = bvh.Raycast(pos, dir, len, out dist, out normal);
        if (Hull <= 0) return hit;
        Span<float> ds = stackalloc float[9];
        Span<Vector3> ns = stackalloc Vector3[9];
        int k = 0;
        if (hit) { ds[k] = dist; ns[k++] = normal; }
        foreach (var c in Corners)
            if (bvh.Raycast(pos + c * Hull, dir, len, out float d, out var n))
            {
                ds[k] = d; ns[k++] = n;
                if (!hit || d < dist) { hit = true; dist = d; normal = n; }
            }
        if (hit && SmoothFloor > 0 && normal.Z > FloorNormalZ)
        {
            var sum = Vector3.Zero;
            for (int i = 0; i < k; i++)
                if (ds[i] <= dist + SmoothFloor && ns[i].Z > FloorNormalZ) sum += ns[i];
            if (sum.LengthSquared() > 1e-6f) normal = Vector3.Normalize(sum);
        }
        return hit;
    }

    public readonly record struct Result(bool Detonated, Vector3 Position, float Time, int Bounces, Vector3 FirstImpact)
    {
        /// <summary>How close the grenade came to AbortTarget (or the Watch points) on its way (only when set).</summary>
        public float Closest { get; init; } = float.PositiveInfinity;
    }

    private Vector3 Bounce(Vector3 v, Vector3 n)
    {
        float vn = Vector3.Dot(v, n);
        var r = (v - n * (vn * 2f)) * Elasticity;
        if (HardImpactRule && n.Z > FloorNormalZ)
        {
            float speed = v.Length();
            if (speed > HardImpactSpeed) r *= MathF.Min(1f, 1.5f - MathF.Abs(vn) / speed);
        }
        return r;
    }

    public Result Run(NadeType nade, Vector3 pos, Vector3 vel, List<Vector3>? path = null, List<Vector3>? vels = null)
    {
        float closest2 = float.PositiveInfinity;
        var r = Fly(nade, pos, vel, path, vels, ref closest2);
        if (FireStart && nade == NadeType.Molly && r.Detonated && Model.Fire.Start(r.Position, bvh) is { } lit) r = r with { Position = lit };
        return r with { Closest = MathF.Sqrt(closest2) };
    }

    private Result Fly(NadeType nade, Vector3 pos, Vector3 vel, List<Vector3>? path, List<Vector3>? vels, ref float closest2)
    {
        int bounces = 0;
        Vector3 firstImpact = default;
        int per = StepsPerTick;
        float dt = Dt / per;
        int maxSteps = (int)(MaxSeconds / Dt) * per;
        var g = new Vector3(0, 0, -Gravity);
        for (int step = 1; step <= maxSteps; step++)
        {
            float t = step * dt;
            var v1 = vel + g * dt;
            var move = (vel + v1) * 0.5f * dt;
            vel = v1;

            float len = move.Length();
            if (len > 1e-6f && Sweep(pos, move / len, len, out float d, out var n))
            {
                float frac = d / len;
                pos += move * frac + n * 0.03125f;
                if (bounces++ == 0) firstImpact = pos;
                if (nade == NadeType.Molly && n.Z >= MollyMaxSlopeCos) return new(true, pos, t, bounces, firstImpact);

                vel = Bounce(v1, n);
                if (n.Z > FloorNormalZ && vel.LengthSquared() < StopSpeed * StopSpeed) vel = Vector3.Zero;
                else
                {
                    // the rest of the step, from the impact point
                    var push = vel * ((1f - frac) * dt);
                    float pl = push.Length();
                    if (pl > 1e-6f)
                    {
                        if (Sweep(pos, push / pl, pl, out float d2, out var n2)) pos += push * (d2 / pl) + n2 * 0.03125f;
                        else pos += push;
                    }
                }
            }
            else pos += move;
            if (step % per != 0 && vel != Vector3.Zero) continue;
            int tick = step / per;

            path?.Add(pos);
            vels?.Add(vel);
            if (Watch is { } many)
                for (int i = 0; i < many.Count; i++) closest2 = MathF.Min(closest2, Vector3.DistanceSquared(pos, many[i]));
            else if (AbortTarget is { } watch) closest2 = MathF.Min(closest2, Vector3.DistanceSquared(pos, watch));
            if (AbortTarget is not null && (tick & 7) == 0 && OutOfReach(pos, vel)) return new(false, pos, t, bounces, firstImpact);
            if (nade == NadeType.Flash && t >= FlashSeconds) return new(true, pos, t, bounces, firstImpact);
            // HE and a molotov still in the air go off in their think, which comes before that tick's move: where they were a tick earlier
            if (nade == NadeType.HE && t + Dt >= FuseSeconds - 1e-4f) return new(true, pos, t + Dt, bounces, firstImpact);
            if (nade == NadeType.Molly && t + Dt >= MollyAirSeconds - 1e-4f) return new(true, pos, t + Dt, bounces, firstImpact);
            if (vel == Vector3.Zero && nade == NadeType.Smoke) return new(true, pos, t, bounces, firstImpact);
            if (pos.Z < -10000) break; // fell out of the map
        }
        return new(false, pos, MaxSeconds, bounces, firstImpact);
    }
}
