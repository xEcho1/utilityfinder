using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Util;

namespace UtilityFinder.Sim;

/// <summary>
/// "Would it land if you threw now?" The throw is simulated from where the player really stands and aims, together with
/// throws varied a little in aim and position, and the share that lands is the answer. A single simulated throw is
/// wrong about one time in ten, where a hair decides at an edge; judging aim and spot by two separate outlines is worse, because a shifted
/// spot can be made up for by a shifted aim.
/// </summary>
public static class ThrowCheck
{
    public enum Verdict { Misses, Risky, Lands }

    /// <param name="Wall">The player can't run that way: something solid, often an invisible clip, is beside or in front of them.</param>
    public readonly record struct Result(int Landed, int Of, Vector3 At, bool Wall = false)
    {
        public float Share => Of == 0 ? 0 : Landed / (float)Of;
        public Verdict Verdict => Wall ? Verdict.Misses : Share >= 0.9f ? Verdict.Lands : Share >= 0.35f ? Verdict.Risky : Verdict.Misses;
    }

    /// <param name="spec">The throw as the player stands and aims now (feet where the grenade is thrown from).</param>
    /// <param name="runSpread">Moving throws: how far the place of the release may be off along the run.</param>
    /// <param name="clockStep">How exact the server's clock is now (<see cref="ThrowModel.ClockStep"/>): jumpthrows vary by it.</param>
    public static Result Run(Bvh bvh, ThrowModel model, NadeType nade, ThrowSpec spec, Func<Vector3, bool> lands, float runSpread = 0, float clockStep = 1 / 4096f)
    {
        var sim = new FastSim(bvh);
        int hit = 0, n = 0;
        Vector3 at = default;
        foreach (var (pos, vel) in Launches(model, spec, runSpread, clockStep))
        {
            var r = sim.Run(nade, pos, vel);
            if (n++ == 0) at = r.Position;
            if (r.Detonated && lands(r.Position)) hit++;
        }
        return new Result(hit, n, at);
    }

    /// <summary>The throw itself first, then the same throw a little off in aim, spot and timing, as players make it.</summary>
    public static IEnumerable<(Vector3 pos, Vector3 vel)> Launches(ThrowModel model, ThrowSpec spec, float runSpread = 0, float clockStep = 1 / 4096f)
    {
        int n = 0;
        (Vector3, Vector3) Fly(Vector3 shift, float pitch, float yaw)
        {
            float early = n == 0 ? 0 : ThrowModel.Jitter(n / 3 + n % 3) * clockStep; // each of the three kinds gets all of them
            n++;
            return model.Launch(spec with { Feet = spec.Feet + shift, Pitch = spec.Pitch + pitch, Yaw = spec.Yaw + yaw }, early);
        }
        yield return Fly(default, 0, 0);
        for (int k = 0; k < 8; k++)
        {
            var (s, c) = MathF.SinCos(k * MathF.Tau / 8);
            yield return Fly(default, 0.03f * s, 0.03f * c);
            yield return Fly(default, 0.06f * s, 0.06f * c);
            yield return Fly(new Vector3(0.12f * c, 0.12f * s, 0), 0, 0);
        }
        if (runSpread > 0)
        {
            var fwd = MathUtil.Forward(0, spec.Yaw);
            foreach (float d in new[] { -1f, -0.5f, 0.5f, 1f })
                for (int k = -1; k <= 1; k++) yield return Fly(fwd * (runSpread * d), 0.04f * k, 0);
        }
    }

    /// <summary>Where a player who looks along this yaw ends up after the lineup's side-step from these feet.</summary>
    public static Vector3 AfterStep(LineupResult r, Vector3 feet, float yaw, Bvh? floor)
    {
        var fwd = MathUtil.Forward(0, yaw);
        var at = feet + new Vector3(-fwd.Y, fwd.X, 0) * r.StepLeft;
        return at with { Z = (floor is null ? null : Search.SpotFinder.StandZ(floor, at)) ?? r.StepEnd.Z };
    }

    /// <summary>
    /// Does something stop the run-up of a player who starts at these feet and looks along this yaw? Running at a wall even
    /// slightly, they slide along it: slower, and somewhere else when they throw (Cache, 2026-12-18: 732 u off).
    /// </summary>
    public static bool RunBlocked(LineupResult r, Vector3 feet, float yaw, Bvh? solid)
        => r.RunStart is { } start && solid is not null && MathUtil.Forward(0, yaw) is var fwd && MathUtil.Horizontal(r.Feet.V3() - start.V3()) is var run
           && (!Search.RefScreen.PathClear(solid, feet, fwd, run) || Search.RefScreen.PathCaught(solid, feet, fwd, run));

    /// <summary>The lineup's throw, made by a player who stands at these feet and aims like this.</summary>
    public static ThrowSpec From(LineupResult r, Vector3 feet, float pitch, float yaw, Bvh? floor)
    {
        if (r.RunStart is { } start)
        {
            // the run to the release goes where the player looks
            float run = MathUtil.Horizontal(r.Feet.V3() - start.V3());
            var at = feet + MathUtil.Forward(0, yaw) * run;
            at.Z = (floor is null ? null : Search.SpotFinder.StandZ(floor, at)) ?? feet.Z + r.Feet.Z - start.Z;
            feet = at;
        }
        return r.Spec with { Feet = feet, Pitch = pitch, Yaw = yaw, Lowered = !r.Tech.Jumps() && floor is not null ? Camera.Lowered(floor, feet) : 0 };
    }
}
