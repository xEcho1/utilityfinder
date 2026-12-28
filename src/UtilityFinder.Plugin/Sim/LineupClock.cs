using System.Numerics;
using UtilityFinder.Model;
using UtilityFinder.UI;
using UtilityFinder.Util;

namespace UtilityFinder.Sim;

/// <summary>
/// How long a player takes to line up: from walking into a small area around a lineup's spot until the grenade leaves
/// the hand. Only for someone who walks in: whoever is put on the spot by the menu, flies, or throws a second time
/// without leaving has no time.
/// </summary>
public sealed class LineupClock
{
    /// <summary>The small area: this far around the spot.</summary>
    public const float Area = 40f;
    /// <summary>Longer than this isn't lining up, it's looking around.</summary>
    public const float Longest = 20f;

    /// <summary>When they walked in, or NaN: inside, but without a time.</summary>
    private readonly Dictionary<LineupResult, float> _since = new(ReferenceEqualityComparer.Instance);
    private Vector3? _last;

    /// <param name="walking">On their own feet: no menu open, no noclip.</param>
    public void Tick(IReadOnlyCollection<LineupResult> shown, Vector3 feet, float now, bool walking)
    {
        bool walked = walking && _last is { } l && Vector3.Distance(l, feet) < 24f; // no teleport
        _last = feet;
        foreach (var r in _since.Keys.Where(r => !shown.Contains(r) || LineupMatch.Left(r, feet)).ToList()) _since.Remove(r);
        foreach (var r in shown)
        {
            var at = LineupMatch.Stand(r);
            if (_since.ContainsKey(r)) { if (!walked) _since[r] = float.NaN; }
            else if (MathUtil.Horizontal(feet - at) <= Area && MathF.Abs(feet.Z - at.Z) < 48f) _since[r] = walked ? now : float.NaN;
        }
    }

    /// <summary>The grenade left the hand: the times so far, per lineup. The next throw needs a new walk in.</summary>
    public Dictionary<LineupResult, float> Threw(float now)
    {
        var times = new Dictionary<LineupResult, float>(ReferenceEqualityComparer.Instance);
        foreach (var (r, t) in _since.ToList())
        {
            if (now - t is > 0 and <= Longest and var took) times[r] = took;
            _since[r] = float.NaN;
        }
        return times;
    }
}
