using System.Numerics;
using UtilityFinder.Model;
using UtilityFinder.Util;

namespace UtilityFinder.UI;

/// <summary>
/// Which of the shown lineups the player is on. The game can't tell, but the player gives it away: where they stand,
/// where they look, and whether they crouch. Several lineups can share a spot, so all three count.
/// </summary>
public static class LineupMatch
{
    /// <summary>Where the player lines up: before any step to the side and before the run.</summary>
    public static Vector3 Stand(LineupResult r) => (r.StepFrom ?? r.StepEnd).V3();

    /// <summary>Where its number stands, a little above the floor of the spot.</summary>
    public static Vector3 Sign(LineupResult r) => Stand(r) + new Vector3(0, 0, 10f);

    /// <summary>
    /// The lineup whose spot the crosshair is on from farther away (walls don't matter), or null. Of several on one spot the
    /// current one stays, else the one picked last, else the first.
    /// </summary>
    public static LineupResult? AimedAt(IReadOnlyList<LineupResult> shown, Vector3 eye, Vector3 view, Func<LineupResult, int> number, LineupResult? now, LineupResult? picked)
    {
        LineupResult? best = null;
        float least = 4f;
        foreach (var r in shown.OrderBy(number))
        {
            float off = MathUtil.AngleBetween(view, Sign(r) - eye);
            if (now is not null && SameSpot(r, now)) off -= 0.3f; // two spots side by side: no flicker between them
            if (off < least - 1e-3f) (best, least) = (r, off);
        }
        if (best is null) return null;
        return new[] { now, picked }.FirstOrDefault(r => r is not null && shown.Contains(r) && SameSpot(r, best)) ?? best;
    }

    /// <summary>The next lineup on the same spot, by number, round and round; the same one when it is alone there.</summary>
    public static LineupResult NextHere(IReadOnlyList<LineupResult> shown, LineupResult r, Func<LineupResult, int> number)
    {
        var here = Here(shown, r, number);
        return here.Count == 0 ? r : here[(here.IndexOf(r) + 1) % here.Count];
    }

    /// <summary>All lineups on the spot of this one, by number.</summary>
    public static List<LineupResult> Here(IReadOnlyList<LineupResult> shown, LineupResult r, Func<LineupResult, int> number)
        => shown.Where(o => SameSpot(o, r)).OrderBy(number).ToList();

    /// <summary>They share one pole with their numbers (<see cref="Render.Ground.Pins"/>).</summary>
    private static bool SameSpot(LineupResult a, LineupResult b) => Vector3.Distance(Stand(a), Stand(b)) < 5f;

    /// <summary>How far from it, seen from above; on the way of the side-step counts as on the spot.</summary>
    private static float Away(LineupResult r, Vector3 feet)
        => r.StepFrom is null ? MathUtil.Horizontal(feet - Stand(r)) : FromLine(feet, Stand(r), r.StepEnd.V3());

    /// <summary>How far from the whole way of the throw, seen from above: the side-step, the run-up and a little past the release.</summary>
    private static float FromWay(LineupResult r, Vector3 feet)
        => r.RunStart is null ? Away(r, feet) : MathF.Min(Away(r, feet), FromLine(feet, r.StepEnd.V3(), r.Feet.V3() + MathUtil.Forward(0, r.Yaw) * 32f));

    private static float FromLine(Vector3 feet, Vector3 a, Vector3 b)
    {
        var ab = b - a; ab.Z = 0;
        var to = feet - a; to.Z = 0;
        return MathUtil.Horizontal(to - ab * Math.Clamp(Vector3.Dot(to, ab) / MathF.Max(1f, ab.LengthSquared()), 0f, 1f));
    }

    /// <summary>
    /// Moving throws, on the run-up: the same place beside the run, back where the run begins. The line says when to
    /// throw, so it doesn't matter how far along the run the player is now. Null: not on the run-up.
    /// </summary>
    public static Vector3? RunFrom(LineupResult r, Vector3 feet)
    {
        if (r.RunStart is not { } start || BeforeStep(r, feet)) return null;
        var fwd = MathUtil.Forward(0, r.Yaw);
        float along = Vector3.Dot(feet - start.V3(), fwd);
        if (along < 8f || FromWay(r, feet) > 24f) return null;
        return (feet - fwd * along) with { Z = start.Z };
    }

    /// <summary>Is the player still where they line up, before the side-step (and not further along it).</summary>
    public static bool BeforeStep(LineupResult r, Vector3 feet)
        => r.StepFrom is { } from && MathUtil.Horizontal(feet - from.V3()) < MathF.Min(12f, MathF.Abs(r.StepLeft) / 2);

    /// <param name="keep">The lineup picked last: another one must fit clearly better, so the choice doesn't flicker.</param>
    /// <param name="on">
    /// The lineup the player is on. It stays theirs all the way to the release, though the way may lead over the spots of
    /// others (its lines are what they throw by): another one takes over only for who stands where that one starts.
    /// </param>
    public static LineupResult? Pick(IEnumerable<LineupResult> shown, Vector3 feet, float pitch, float yaw, bool crouched, LineupResult? keep, float reach = 96f,
        LineupResult? on = null, bool moving = false)
    {
        LineupResult? best = null;
        float bestCost = float.MaxValue;
        bool held = on is not null && shown.Contains(on) && FromWay(on, feet) <= reach && MathF.Abs(feet.Z - Stand(on).Z) <= 80f;
        if (held && moving && FromWay(on!, feet) <= 24f) return on;
        foreach (var r in shown)
        {
            var at = Stand(r);
            float dist = Away(r, feet);
            if (held ? r != on && (MathUtil.Horizontal(feet - at) > 16f || MathF.Abs(feet.Z - at.Z) > 48f) : dist > reach || MathF.Abs(feet.Z - at.Z) > 48f) continue;
            float cost = dist + 3f * MathF.Min(Off(r, pitch, yaw), 20f);
            if (crouched && !r.CrouchAim && !r.Tech.Crouched()) cost += 4f;
            if (!crouched && r.Tech.Crouched()) cost += 1f;
            if (ReferenceEquals(r, keep)) cost -= 3f;
            if (cost < bestCost) (best, bestCost) = (r, cost);
        }
        return best;
    }

    /// <summary>Has the player left a lineup's spot: not by a step to correct the place, nor by the run-up of a running throw.</summary>
    public static bool Left(LineupResult r, Vector3 feet)
    {
        var at = Stand(r);
        float room = r.RunStart is null ? 48f : 200f + MathUtil.Horizontal(r.Feet.V3() - r.StepEnd.V3());
        return Away(r, feet) > room || MathF.Abs(feet.Z - at.Z) > 80f;
    }

    /// <summary>The lineup a finished throw was meant to be, or null when it was something else.</summary>
    public static LineupResult? Thrown(IEnumerable<LineupResult> shown, Vector3 feet, float pitch, float yaw, bool inAir, bool ducking, LineupResult? keep)
    {
        LineupResult? best = null;
        float bestCost = float.MaxValue;
        foreach (var r in shown)
        {
            float dist = MathUtil.Horizontal(feet - r.Feet.V3()), off = Off(r, pitch, yaw);
            bool ran = ReferenceEquals(r, keep) && r.RunStart is not null; // they were on this one's run-up: it was meant, also when let go early or late
            if (dist > (ran ? 128f : 64f) || off > 10f) continue;
            float cost = dist + 3f * off;
            if (inAir != r.Tech.Jumps()) cost += 15f;
            if (ducking != r.Tech.Crouched()) cost += 10f;
            if (ReferenceEquals(r, keep)) cost -= ran ? 128f : 1f;
            if (cost < bestCost) (best, bestCost) = (r, cost);
        }
        return best;
    }

    private static float Off(LineupResult r, float pitch, float yaw)
        => MathUtil.AngleBetween(MathUtil.Forward(pitch, yaw), MathUtil.Forward(r.Pitch, r.Yaw));
}
