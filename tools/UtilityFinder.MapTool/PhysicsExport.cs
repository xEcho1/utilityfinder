using System.Numerics;
using SteamDatabase.ValvePak;
using ValveKeyValue;
using ValveResourceFormat;
using ValveResourceFormat.ResourceTypes;

/// <summary>Writes the collision files (&lt;map&gt;.tri, .player.tri, .sight.tri): what grenades hit, what players hit, what blocks the view.</summary>
internal static class PhysicsExport
{
    public static void Run(string mapVpk, string outDir)
    {
        var phys = LoadPhysics(mapVpk, out var map);
        var layers = phys.CollisionAttributes.Select(Layer.From).ToList();
        Directory.CreateDirectory(outDir);
        var grenade = Triangles(phys, layers.Select(l => l.Grenades).ToArray());
        var player = Triangles(phys, layers.Select(l => l.Players).ToArray());
        var sight = Triangles(phys, layers.Select(l => l.Sight).ToArray());
        if (grenade.Count == 0 || player.Count == 0 || sight.Count == 0) throw new InvalidDataException($"{map}: no collision found in the map file");
        Write(Path.Combine(outDir, map + ".tri"), grenade);
        Write(Path.Combine(outDir, map + ".player.tri"), player);
        Write(Path.Combine(outDir, map + ".sight.tri"), sight);
        Console.WriteLine($"{map}: {grenade.Count / 3} grenade, {player.Count / 3} player, {sight.Count / 3} sight triangles -> {outDir}");
    }

    public static PhysAggregateData LoadPhysics(string vpkPath, out string mapName)
    {
        mapName = Path.GetFileNameWithoutExtension(vpkPath);
        using var pak = new Package();
        pak.Read(vpkPath);
        var entry = pak.Entries!["vmdl_c"].First(e => e.GetFullPath().EndsWith("/world_physics.vmdl_c"));
        pak.ReadEntry(entry, out var bytes);
        var res = new Resource { FileName = entry.GetFullPath() };
        res.Read(new MemoryStream(bytes));
        return res.Blocks.OfType<PhysAggregateData>().First();
    }

    public static List<Vector3> Triangles(PhysAggregateData phys, bool[] use)
    {
        var tris = new List<Vector3>();
        foreach (var part in phys.Parts)
        {
            foreach (var m in part.Shape.Meshes)
            {
                if (!use[m.CollisionAttributeIndex]) continue;
                var v = m.Shape.GetVertices();
                foreach (var t in m.Shape.GetTriangles())
                {
                    tris.Add(v[t.X]); tris.Add(v[t.Y]); tris.Add(v[t.Z]);
                }
            }
            foreach (var h in part.Shape.Hulls)
            {
                if (!use[h.CollisionAttributeIndex]) continue;
                var pos = h.Shape.GetVertexPositions();
                var edges = h.Shape.GetEdges();
                foreach (var f in h.Shape.GetFaces())
                {
                    // walk the face's half-edges; fan-triangulate the convex polygon
                    var poly = new List<Vector3>();
                    int e = f.Edge;
                    do { poly.Add(pos[edges[e].Origin]); e = edges[e].Next; } while (e != f.Edge && poly.Count < 256);
                    for (int i = 1; i + 1 < poly.Count; i++) { tris.Add(poly[0]); tris.Add(poly[i]); tris.Add(poly[i + 1]); }
                }
            }
        }
        return tris;
    }

    private static void Write(string path, List<Vector3> tris)
    {
        using var w = new BinaryWriter(File.Create(path));
        foreach (var p in tris) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); }
    }
}

/// <summary>A collision layer: who it blocks, from its collision group and "interact as" tags.</summary>
internal sealed record Layer(string Group, string[] As, string[] Exclude)
{
    public static Layer From(KVObject kv)
    {
        static string[] Strings(KVObject kv, string key) => kv[key] is { } a ? a.Values.Select(c => c.ToString() ?? "").ToArray() : [];
        return new Layer(kv["m_CollisionGroupString"]?.ToString() ?? "", Strings(kv, "m_InteractAsStrings"), Strings(kv, "m_InteractExcludeStrings"));
    }

    bool Is(string tag) => As.Contains(tag, StringComparer.OrdinalIgnoreCase);
    bool PlayerClip => Is("playerclip");
    bool GrenadeClip => Is("csgo_grenadeclip");
    bool Sky => Is("sky");

    /// <summary>Players: everything solid except grenade clips and the sky; plus player clips.</summary>
    public bool Players => !GrenadeClip && !Sky && !Excludes("player");
    bool Excludes(string tag) => Exclude.Contains(tag, StringComparer.OrdinalIgnoreCase);

    /// <summary>Grenades: everything solid except player clips and what thrown grenades pass through (foliage, detail);
    /// grenade clips and glass included. Not the sky: grenades fly through it (engine replay, 2026-12-16); counting it as
    /// a ceiling cut off every high arc on maps with a low one (Dust2: 712).</summary>
    public bool Grenades => !PlayerClip && !Sky && !Excludes("csgo_thrown_grenade");
    /// <summary>Sight: what you see; clips are invisible and the sky is the backdrop.</summary>
    public bool Sight => !PlayerClip && !GrenadeClip && !Sky;

    public override string ToString() => $"{Group} as [{string.Join(",", As)}] exclude [{string.Join(",", Exclude)}]";
}
