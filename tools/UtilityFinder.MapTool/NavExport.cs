using System.Numerics;
using System.Text.Json;
using SteamDatabase.ValvePak;
using ValveResourceFormat.NavMesh;

/// <summary>Writes &lt;map&gt;.nav.json: the areas the game's bots walk on, their middle and which ones they lead to (read by the plugin's NavGraph).</summary>
internal static class NavExport
{
    public static void Run(string mapVpk, string outDir)
    {
        var map = Path.GetFileNameWithoutExtension(mapVpk);
        using var pak = new Package(); pak.Read(mapVpk);
        var entry = pak.Entries!.GetValueOrDefault("nav")?.FirstOrDefault(e => e.GetFullPath() == $"maps/{map}.nav") ?? throw new InvalidDataException($"{map}: no nav file in the map file");
        pak.ReadEntry(entry, out var bytes);
        var nav = new NavMeshFile();
        nav.Read(new MemoryStream(bytes));
        // ladders lead both ways between the areas at their foot and at their top
        var climbs = nav.Areas.Values.SelectMany(a => a.LaddersAbove.Select(l => (Ladder: l, Foot: true, a.AreaId)).Concat(a.LaddersBelow.Select(l => (Ladder: l, Foot: false, a.AreaId))))
            .ToLookup(x => (x.Ladder, x.Foot), x => x.AreaId);
        var areas = nav.Areas.Values.Select(a =>
        {
            var c = a.Corners.Aggregate(Vector3.Zero, (s, v) => s + v) / a.Corners.Length;
            return new { id = a.AreaId, center = new[] { c.X, c.Y, c.Z }, connections = a.Connections.SelectMany(e => e).Select(e => e.AreaId)
                .Concat(a.LaddersAbove.SelectMany(l => climbs[(l, false)])).Concat(a.LaddersBelow.SelectMany(l => climbs[(l, true)])).Where(i => i != a.AreaId).Distinct().ToArray() };
        }).ToList();
        if (areas.Count == 0) throw new InvalidDataException($"{map}: the nav file has no areas");
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, map + ".nav.json"), JsonSerializer.Serialize(new { areas }));
        Console.WriteLine($"{map}: {areas.Count} nav areas -> {outDir}");
    }
}
