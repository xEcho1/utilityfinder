using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SteamDatabase.ValvePak;
using ValveKeyValue;
using ValveResourceFormat;
using ValveResourceFormat.ResourceTypes;
using ValveResourceFormat.Utils;

/// <summary>
/// The map's place names (the ones under the radar): volumes drawn by the map's makers (env_cs_place), with the name the
/// game shows for them in English. Written as &lt;map&gt;.places.json: per place its convex volumes as planes
/// (nx ny nz d, inside where n·p &lt;= d).
/// </summary>
static class PlaceExport
{
    private sealed record Place(string Name, List<float[]> Volumes);

    public static void Run(string mapVpk, string pakVpk, string outDir)
    {
        var map = Path.GetFileNameWithoutExtension(mapVpk);
        var names = Names(pakVpk);
        using var pak = new Package();
        pak.Read(mapVpk);
        var places = new Dictionary<string, Place>();
        int volumes = 0, skipped = 0;
        foreach (var e in pak.Entries!["vents_c"])
        {
            if (Load(pak, e).DataBlock is not EntityLump lump) continue;
            foreach (var en in lump.GetEntities())
            {
                KVObject o = en;
                string P(string key) => o.TryGetValue(key, out var v) ? v?.ToString() ?? "" : "";
                if (P("classname") != "env_cs_place") continue;
                var token = P("place_name");
                var model = pak.FindEntry(P("model") + "_c");
                if (token.Length == 0 || model is null || Load(pak, model).Blocks.OfType<PhysAggregateData>().FirstOrDefault() is not { } phys) { skipped++; continue; }
                var at = EntityTransformHelper.ToTransformationMatrix(en);
                if (!places.TryGetValue(token, out var place))
                    places[token] = place = new Place(names.GetValueOrDefault(token.ToLowerInvariant()) ?? Regex.Replace(token, "(?<=[a-z])(?=[A-Z])", " "), []);
                foreach (var part in phys.Parts)
                {
                    foreach (var h in part.Shape.Hulls)
                    {
                        var pos = h.Shape.GetVertexPositions().ToArray().Select(v => Vector3.Transform(v, at)).ToArray();
                        var edges = h.Shape.GetEdges();
                        var mid = pos.Aggregate(Vector3.Zero, (a, b) => a + b) / pos.Length;
                        var planes = new List<float>();
                        foreach (var f in h.Shape.GetFaces())
                        {
                            int i = f.Edge;
                            var (a, b, c) = (pos[edges[i].Origin], pos[edges[edges[i].Next].Origin], pos[edges[edges[edges[i].Next].Next].Origin]);
                            var n = Vector3.Normalize(Vector3.Cross(b - a, c - a));
                            if (Vector3.Dot(n, mid - a) > 0) n = -n;
                            planes.AddRange([n.X, n.Y, n.Z, Vector3.Dot(n, a)]);
                        }
                        place.Volumes.Add(planes.Select(x => MathF.Round(x, 4)).ToArray());
                        volumes++;
                    }
                    if (part.Shape.Meshes.Length > 0) skipped += part.Shape.Meshes.Length; // not convex: none seen so far
                }
            }
        }
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, map + ".places.json"), JsonSerializer.Serialize(places.Values.Where(p => p.Volumes.Count > 0)));
        Console.WriteLine($"{map}: {places.Count} places, {volumes} volumes, {skipped} skipped: {string.Join(", ", places.Values.Select(p => p.Name))}");
    }

    private static Resource Load(Package pak, PackageEntry e)
    {
        pak.ReadEntry(e, out var bytes);
        var r = new Resource { FileName = e.GetFullPath() };
        r.Read(new MemoryStream(bytes));
        return r;
    }

    /// <summary>The game's English texts, by token in small letters.</summary>
    private static Dictionary<string, string> Names(string pakVpk)
    {
        using var pak = new Package();
        pak.Read(pakVpk);
        pak.ReadEntry(pak.FindEntry("resource/csgo_english.txt")!, out var bytes);
        var text = bytes is [0xFF, 0xFE, ..] ? Encoding.Unicode.GetString(bytes) : Encoding.UTF8.GetString(bytes);
        var names = new Dictionary<string, string>();
        foreach (Match m in Regex.Matches(text, "^\\s*\"([A-Za-z0-9_]+)\"\\s+\"([^\"\\r\\n]+)\"", RegexOptions.Multiline))
            names.TryAdd(m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value);
        return names;
    }
}
