using System.Text.RegularExpressions;
using SteamDatabase.ValvePak;
using ValveKeyValue;
using ValveResourceFormat;
using ValveResourceFormat.ResourceTypes;

/// <summary>ents &lt;map.vpk&gt; [regex]: how many entities of each class a map has; with a pattern, those whose class matches in full.</summary>
static class EntDump
{
    public static void Run(string mapVpk, string? pattern)
    {
        using var pak = new Package();
        pak.Read(mapVpk);
        var counts = new SortedDictionary<string, int>();
        foreach (var e in pak.Entries!["vents_c"])
        {
            pak.ReadEntry(e, out var bytes);
            var r = new Resource { FileName = e.GetFullPath() };
            r.Read(new MemoryStream(bytes));
            if (r.DataBlock is not EntityLump lump) continue;
            foreach (var en in lump.GetEntities())
            {
                KVObject o = en;
                string P(KVObject v) => v.Children.Any() ? string.Join(" ", v.Children.Select(c => c.Value?.ToString())) : v.ToString() ?? "";
                var cls = o.TryGetValue("classname", out var cn) ? cn?.ToString() ?? "" : "";
                counts[cls] = counts.GetValueOrDefault(cls) + 1;
                if (pattern is not null && Regex.IsMatch(cls, pattern, RegexOptions.IgnoreCase))
                    Console.WriteLine(cls + " | " + string.Join(" ", o.Keys.Where(k => k != "classname").Select(k => $"{k}={(o.TryGetValue(k, out var v) && v is not null ? P(v) : "")}")));
            }
        }
        if (pattern is null) foreach (var (k, v) in counts) Console.WriteLine($"{v,5} {k}");
    }
}
