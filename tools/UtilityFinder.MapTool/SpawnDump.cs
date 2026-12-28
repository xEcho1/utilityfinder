using SteamDatabase.ValvePak;
using ValveKeyValue;
using ValveResourceFormat;
using ValveResourceFormat.ResourceTypes;

/// <summary>Lists a map's spawn points with everything that decides which of them a game mode uses.</summary>
static class SpawnDump
{
    public static void Run(string mapVpk)
    {
        using var pak = new Package();
        pak.Read(mapVpk);
        foreach (var e in pak.Entries!["vents_c"])
        {
            pak.ReadEntry(e, out var bytes);
            var r = new Resource { FileName = e.GetFullPath() };
            r.Read(new MemoryStream(bytes));
            if (r.DataBlock is not EntityLump lump) continue;
            foreach (var en in lump.GetEntities())
            {
                KVObject o = en;
                string P(string key) => o.TryGetValue(key, out var v) ? v?.ToString() ?? "" : "";
                var cls = P("classname");
                if (!cls.StartsWith("info_player") && !cls.Contains("spawn")) continue;
                Console.WriteLine($"{Path.GetFileName(mapVpk)} | {Path.GetFileNameWithoutExtension(e.GetFullPath())} | {cls} | prio {P("priority")} | en {P("enabled")} | {P("targetname")} | {(o.TryGetValue("origin", out var og) ? string.Join(" ", og.Children.Select(c => c.Value?.ToString() ?? "")) : "")} | {P("angles")} | " +
                    string.Join(" ", o.Keys.Where(k => k is not ("classname" or "priority" or "enabled" or "targetname" or "origin" or "angles" or "hammeruniqueid" or "scales")).Select(k => $"{k}={P(k)}")));
            }
        }
    }
}
