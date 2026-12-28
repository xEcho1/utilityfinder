using System.Globalization;
using System.Numerics;

namespace UtilityFinder.Search;

/// <summary>
/// What a running search is doing, for the texts players read: whether it only calculates or throws real grenades, from
/// which spots, and how much it has tried. Written by the search (its worker threads too), read on the game thread.
/// </summary>
public sealed class SearchStatus
{
    /// <summary>What happens now, in a few words without numbers: the hint box shows it, and flashes with every change.</summary>
    public string Step { get; set; } = "";
    /// <summary>Real grenades fly in the game; otherwise everything is calculated and nothing is to be seen.</summary>
    public bool Throwing { get; set; }
    /// <summary>How much faster the server runs while they fly.</summary>
    public float Speed { get; set; } = 1f;
    /// <summary>Each round throws from other spots; 0 before the first.</summary>
    public int Round { get; private set; }
    public string RoundSpots { get; private set; } = "";
    /// <summary>Of the round's spots, how many are done.</summary>
    public int Done { get; set; }
    public int Of { get; private set; }

    private readonly HashSet<Vector3> _spots = [];
    private int _before;
    private long _calculated;
    private Func<long>? _live;

    /// <summary>Different places tried so far.</summary>
    public int Spots => Of == 0 ? _spots.Count : _before + (int)((long)(_spots.Count - _before) * Math.Min(Done, Of) / Of);
    /// <summary>Throws worked out without the game.</summary>
    public long Calculated => _calculated + (_live?.Invoke() ?? 0);
    /// <summary>Of those, the lineups that reach the target.</summary>
    public int Hits { get; set; }
    /// <summary>Grenades that really flew in this search.</summary>
    public Func<long> Real { get; init; } = () => 0;
    /// <summary>Lineups thrown once for real, and how many of them did hit.</summary>
    public int Tested { get; set; }
    public int Confirmed { get; set; }

    /// <summary>A new round from these spots; <paramref name="calculated"/> counts its throws while it runs.</summary>
    public void StartRound(string from, IEnumerable<Vector3> spots, Func<long>? calculated)
    {
        Round++;
        RoundSpots = from;
        EndRound();
        _before = _spots.Count;
        int n = 0;
        foreach (var p in spots) { _spots.Add(p); n++; }
        (Of, Done, _live) = (n, 0, calculated);
    }

    /// <summary>The round's spots are through: its throws are added up.</summary>
    public void EndRound()
    {
        _calculated += _live?.Invoke() ?? 0;
        (_live, Of, Done) = (null, 0, 0);
    }

    private static string N(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
    private static string Many(long n, string one, string more) => $"{N(n)} {(n == 1 ? one : more)}";

    /// <summary>"CALCULATING: no grenades fly now": the difference players can see.</summary>
    public string What => Throwing
        ? $"*THROWING* real grenades in the game{(Speed > 1f ? string.Create(CultureInfo.InvariantCulture, $" ({Speed:0.#}x speed)") : "")}"
        : "*CALCULATING*: no grenades fly now";

    /// <summary>For the hint box: no numbers that change.</summary>
    public string Hint => $"{What}\n{Step}";

    /// <summary>Everything, for the floating text and the menu.</summary>
    public string Full
    {
        get
        {
            var lines = new List<string> { What.Replace("*", ""), Step + (Of > 0 && !Throwing ? $": {N(Math.Min(Done, Of))} of {N(Of)} spots" : "") };
            if (Round > 0) lines.Add($"Round {Round}: {RoundSpots}");
            lines.Add($"So far: {Many(Spots, "spot", "different spots")}, {Many(Calculated, "throw", "throws")} calculated, {Many(Hits, "lineup hits", "lineups hit")}");
            lines.Add($"Real grenades: {N(Real())}" + (Tested > 0 ? $" · {N(Confirmed)} of {Many(Tested, "lineup", "lineups")} confirmed" : ""));
            return string.Join('\n', lines);
        }
    }

    /// <summary>When it is over: "383 spots, 9,217,631 throws calculated, 1,619 real grenades thrown".</summary>
    public string Sum => $"{Many(Spots, "spot", "different spots")}, {Many(Calculated, "throw", "throws")} calculated, {Many(Real(), "real grenade", "real grenades")} thrown";
}
