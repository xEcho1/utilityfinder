using System.Numerics;
using System.Text.RegularExpressions;

namespace UtilityFinder.Model;

/// <summary>Names for setups: "Outside Long → Mid Doors", from the map's own place names, unless the player typed one.</summary>
public static class SetupName
{
    public const string Empty = "New search";
    public const int MaxLength = 40;

    /// <summary>From where to where, as far as it is marked yet.</summary>
    public static string Auto(SearchSetup s, Func<Vector3, string> place)
    {
        var from = s.Areas.Where(a => a.Corners.Count > 0)
            .Select(a => place(a.Corners.Aggregate(Vector3.Zero, (sum, c) => sum + c.V3()) / a.Corners.Count + new Vector3(0, 0, 32)))
            .Concat(s.Spawns.Select(p => place(p.At.V3() + new Vector3(0, 0, 32))))
            .Distinct().ToList();
        var to = s.Target is { } t ? place(t.V3() + new Vector3(0, 0, s.Nade == NadeType.Flash ? 0 : 16)) : null;
        var start = from.Count switch { 0 => "", <= 2 => string.Join(" + ", from), _ => $"{from[0]} + {from.Count - 1} more" };
        return (start, to) switch
        {
            ("", null) => Empty,
            ("", _) => $"to {to}",
            (_, null) => $"from {start}",
            _ => $"{start} → {to}",
        };
    }

    /// <summary>Gives every setup without a typed name its automatic one. Setups with the same places are numbered.</summary>
    public static void Refresh(MapSession session, Func<Vector3, string> place)
    {
        session.EnsureIds();
        foreach (var s in session.Saved) Name(s, session.Saved.Where(o => o != s));
        Name(session.Current, session.Saved.Where(o => o.Id != session.Current.Id));

        void Name(SearchSetup s, IEnumerable<SearchSetup> others)
        {
            if (s.Named) return;
            var auto = Auto(s, place);
            var taken = others.Select(o => o.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (Regex.Replace(s.Name, @" \(\d+\)$", "") == auto && !taken.Contains(s.Name)) return; // keeps its number
            s.Name = Unique(auto, taken);
        }
    }

    public static string Unique(string name, IReadOnlySet<string> taken)
    {
        if (name == Empty || !taken.Contains(name)) return name;
        for (int n = 2; ; n++)
            if (!taken.Contains($"{name} ({n})")) return $"{name} ({n})";
    }

    /// <summary>A name as typed in chat: one line, not too long, without characters the hint box or files trip over.</summary>
    public static string Clean(string typed)
    {
        var t = Regex.Replace(typed, @"\s+", " ");
        t = Regex.Replace(t, @"[\p{C}*""]", "").Trim();
        if (t.Length <= MaxLength) return t;
        int cut = char.IsHighSurrogate(t[MaxLength - 1]) ? MaxLength - 1 : MaxLength;
        return t[..cut].TrimEnd();
    }
}
