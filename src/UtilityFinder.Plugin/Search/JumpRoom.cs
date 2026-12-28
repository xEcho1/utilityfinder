using System.Numerics;
using UtilityFinder.Model;
using UtilityFinder.Sim;

namespace UtilityFinder.Search;

/// <summary>
/// How exact the moment of the jump has to be in a moving jumpthrow: the stretch of the run on which a jump still lands.
/// A player who sees the crosshair cross a line jumps some hundredths of a second early or late.
/// </summary>
/// <param name="Early">Units before the intended place, <paramref name="Late"/> after it.</param>
/// <param name="Ms">The time it takes to run through all of it.</param>
public readonly record struct JumpRoom(float Early, float Late, float Ms)
{
    public const float Most = 24f;
    /// <summary>Milliseconds: below the first nobody times it, two players' throws of the same lineup differ by more; from the second on it is easy.</summary>
    public const float Luck = 10f, Easy = 60f;
    private const float Step = 1f;

    /// <param name="throwAt">The throw after running this far, null when it can't be made.</param>
    public static JumpRoom Of(FastSim sim, ThrowModel model, NadeType nade, Technique tech, float dist, Func<float, ThrowSpec?> throwAt, Func<Vector3, bool> hit, float most = Most)
    {
        bool Lands(float d)
        {
            if (throwAt(d) is not { } spec) return false;
            var (p, v) = model.Launch(spec);
            var r = sim.Run(nade, p, v);
            return r.Detonated && hit(r.Position);
        }
        float Go(int sign)
        {
            float far = 0;
            while (far < most && dist + sign * (far + Step) >= 0 && Lands(dist + sign * (far + Step))) far += Step;
            return far;
        }
        float early = Go(-1), late = Go(1);
        return new(early, late, (Seconds(model, tech, dist + late) - Seconds(model, tech, dist - early)) * 1000f);
    }

    /// <summary>Seconds from standing until this far.</summary>
    public static float Seconds(ThrowModel model, Technique tech, float dist)
    {
        if (dist <= 0) return 0;
        // the speeds at every unit on the way; the first one takes about 1/20 s
        float t = 0, last = 0;
        for (float d = MathF.Min(1f, dist); ; d = MathF.Min(d + 1f, dist))
        {
            float v = model.TakeoffSpeed(tech, d), before = last == 0 ? 0 : model.TakeoffSpeed(tech, last);
            t += 2f * (d - last) / MathF.Max(20f, v + before);
            last = d;
            if (d >= dist) return t;
        }
    }
}
