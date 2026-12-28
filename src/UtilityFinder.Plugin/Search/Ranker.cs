using System.Numerics;
using UtilityFinder.Model;

namespace UtilityFinder.Search;

public static class Ranker
{
    /// <summary>Lining up while crouching is one more step: crouch, aim, stand up.</summary>
    public static float ComplexityScore(Technique t, bool crouchAim, bool step = false) => ComplexityScore(t) - (crouchAim && !t.Crouched() ? 15f : 0f) - (step ? 15f : 0f);

    /// <summary>A place reached by a step to the side from a corner: the corner fixes one way, the player's stop the other. About as sure as a wall with an edge underfoot.</summary>
    public const float SteppedSpot = 75f;

    public static float ComplexityScore(Technique t) => t switch
    {
        Technique.Stand => 100f,
        Technique.CrouchThrow => 90f,
        Technique.JumpThrow => 70f,
        Technique.CrouchJumpThrow => 60f,
        Technique.RunThrow => 50f,
        Technique.RunJumpThrow => 40f,
        Technique.WalkThrow => 30f,
        Technique.WalkJumpThrow => 20f,
        _ => 0f,
    };

    /// <summary>Easy to recreate: a distinct aim reference (60%) and a spot fixed both ways by walls, edges underfoot or a floor detail (40%).</summary>
    public static float EaseScore(LineupResult r)
    {
        float spot = Spot.Findable(r.SpotKind, r.FloorPoint is not null, r.FloorQuality);
        if (r.SpotKind == SpotKind.Free && r.AnchoredSides >= 3) spot = 100f;
        else if (r.SpotKind == SpotKind.Free && r.AnchoredSides > 0) spot = 40f;
        if (r.StepFrom is not null) spot = MathF.Min(spot, SteppedSpot);
        return 0.6f * r.RefScore + 0.4f * spot;
    }

    /// <summary>The moment of the jump: 0 when only luck hits it, 100 when it needs no care.</summary>
    public static float JumpScore(float ms) => LogScore(ms, JumpRoom.Luck, 2f * JumpRoom.Easy);

    /// <summary>Log-scale 0..100 between a "pixel-perfect" floor and a "forgiving" ceiling.</summary>
    public static float LogScore(float tol, float floor, float ceil)
    {
        if (tol <= floor) return 0f;
        if (tol >= ceil) return 100f;
        return 100f * MathF.Log(tol / floor) / MathF.Log(ceil / floor);
    }

    /// <summary>Versions of one lineup: same throw, a few units and about a degree apart.</summary>
    public static bool SameLineup(ThrowSpec u, ThrowSpec r) =>
        u.Tech == r.Tech && u.Click == r.Click && Vector3.Distance(u.Feet, r.Feet) < 12f &&
        MathF.Abs(u.Pitch - r.Pitch) < 1.5f && MathF.Abs(Util.MathUtil.NormalizeYaw(u.Yaw - r.Yaw)) < 1.5f;

    /// <summary>
    /// A harder way to throw the same lineup: from the same place, with nearly the same aim, but with more to do (crouching, running).
    /// </summary>
    public static bool HarderWay(LineupResult r, LineupResult than) =>
        ComplexityScore(r.Tech, r.CrouchAim, r.StepFrom is not null) < ComplexityScore(than.Tech, than.CrouchAim, than.StepFrom is not null) && r.Click == than.Click &&
        Vector3.Distance(r.Feet.V3(), than.Feet.V3()) < 12f && MathF.Abs(r.Pitch - than.Pitch) < 2f && MathF.Abs(Util.MathUtil.NormalizeYaw(r.Yaw - than.Yaw)) < 2f;

    /// <summary>The harder way must be this much better to be worth it: in points of the score, or of precision (room for error).</summary>
    public const float WorthIt = 5f, WorthItPrecision = 15f;

    /// <summary>The parts of the score, in the order of <see cref="SearchSetup.Importance"/>.</summary>
    public static readonly string[] Parts = ["timing", "precision", "simplicity", "easy to recreate"];
    public static readonly string[] Levels = ["off", "low", "normal", "high"];

    /// <summary>The weights for a setup: the settings' weights, each off, halved, as set or doubled.</summary>
    public static UtilityFinderConfig Weighted(UtilityFinderConfig cfg, int[]? importance)
    {
        if (importance is not { Length: 4 }) return cfg;
        static float F(int level) => level switch { <= 0 => 0f, 1 => 0.5f, 2 => 1f, _ => 2f };
        var c = cfg.Copy();
        c.WeightTiming = cfg.WeightTiming * F(importance[0]);
        c.WeightPrecision = cfg.WeightPrecision * F(importance[1]);
        c.WeightComplexity = cfg.WeightComplexity * F(importance[2]);
        c.WeightEase = cfg.WeightEase * F(importance[3]);
        return c;
    }

    /// <summary>Spots closer than this are one place: a player sees them as the same spot.</summary>
    public const float PlaceSize = 64f;

    /// <summary>
    /// Takes turns between places: the best of every place (in the order of their best), then the second best of every
    /// place, and so on. A long wall with a dozen good aims must not take all the room in a short list.
    /// </summary>
    public static List<T> Spread<T>(IEnumerable<T> ordered, Func<T, Vector3> feet)
    {
        var places = new List<(Vector3 at, List<T> items)>();
        foreach (var x in ordered)
        {
            var f = feet(x);
            var place = places.FirstOrDefault(p => Vector3.Distance(p.at, f) < PlaceSize);
            if (place.items is null) places.Add((f, [x])); else place.items.Add(x);
        }
        var spread = new List<T>();
        for (int round = 0; spread.Count < places.Sum(p => p.items.Count); round++)
            foreach (var (_, items) in places)
                if (round < items.Count) spread.Add(items[round]);
        return spread;
    }

    /// <summary>How many places a list of spots is spread over.</summary>
    public static int Places(IEnumerable<Vector3> feet)
    {
        var places = new List<Vector3>();
        foreach (var f in feet)
            if (!places.Any(p => Vector3.Distance(p, f) < PlaceSize)) places.Add(f);
        return places.Count;
    }

    /// <summary>A jump nobody can time is no lineup; only when there is nothing else the best three of them are shown, marked.</summary>
    public static List<LineupResult> WithoutLuck(List<LineupResult> ranked)
        => ranked.All(r => r.ByLuck) ? ranked.Take(3).ToList() : ranked.Where(r => !r.ByLuck).ToList();

    /// <summary>Score, collapse near-duplicates, best first, with at most two of one place before every other place had its best.</summary>
    /// <param name="keepAll">Results that are ranked again with other weights: none is dropped, going back to the old weights must bring back the old list.</param>
    public static List<LineupResult> Rank(IEnumerable<LineupResult> results, UtilityFinderConfig cfg, bool keepAll = false)
    {
        float wsum = MathF.Max(1e-3f, cfg.WeightTiming + cfg.WeightPrecision + cfg.WeightComplexity + cfg.WeightEase);
        var kept = new List<LineupResult>();
        foreach (var r in results)
        {
            // Late lineups stay (marked late, timing score 0): dropping them hid every hit when the timing reference
            // is early, e.g. a smoke on a spot your own team sees seconds after the round starts.
            r.ComplexityScore = ComplexityScore(r.Tech, r.CrouchAim, r.StepFrom is not null);
            r.EaseScore = EaseScore(r);
            r.Score = (cfg.WeightTiming * r.TimingScore + cfg.WeightPrecision * r.Precision +
                       cfg.WeightComplexity * r.ComplexityScore + cfg.WeightEase * r.EaseScore) / wsum;
            // No room for error at all (lands on the target's rim): a perfect reference doesn't make it repeatable.
            // A hair of room (the smallest step of both tests still lands) can be repeated with care.
            if (r.Precision <= 0) r.Score *= r.AimTol > 0 && (r.PosTol > 0 || r.SpotFixed) ? 0.7f : 0.4f;
            r.Score *= 0.5f + 0.5f * r.FlashScore / 100f; // a flash that pops where a wall hides it from a viewpoint
            kept.Add(r);
        }

        // luck last, so that it doesn't push out a throwable one that is nearly the same
        var ordered = kept.OrderBy(r => r.ByLuck).ThenByDescending(r => r.Score).ToList();
        var unique = new List<LineupResult>();
        foreach (var r in ordered)
        {
            bool dup = !keepAll && unique.Any(u => SameLineup(u.Spec, r.Spec));
            if (!dup) unique.Add(r);
        }
        // the same lineup done the hard way (crouched, say) goes when the simple way is about as good
        if (!keepAll && cfg.WeightComplexity > 0)
            unique.RemoveAll(r => ordered.Any(o => o.Precision > 0 && HarderWay(r, o) && r.Score < o.Score + WorthIt && r.Precision < o.Precision + WorthItPrecision && unique.Contains(o)));
        // the list's top shows different places: a third lineup from the same spot waits behind the best of the others
        var top = new List<LineupResult>();
        var later = new List<LineupResult>();
        foreach (var r in unique)
            (top.Count(u => Vector3.Distance(UI.LineupMatch.Stand(u), UI.LineupMatch.Stand(r)) < PlaceSize) < 2 ? top : later).Add(r);
        return keepAll ? [.. top, .. later] : WithoutLuck([.. top, .. later]);
    }
}
