// UtilityFinder map tool: reads a map straight from the installed game files (ValveResourceFormat) and writes
// the collision the plugin uses, split by who collides with it:
//   <map>.tri         what grenades hit (world, grenade clips, glass, ...; no player clips, no sky)
//   <map>.player.tri  what players hit (world and player clips; no grenade clips)
//   <map>.sight.tri   what blocks the view (no clips of any kind, no sky)
// Same format as before: little-endian float32, 9 per triangle.
//
// Usage: UtilityFinder.MapTool export <map.vpk> <out dir>
//        UtilityFinder.MapTool look <map.vpk> <pak01_dir.vpk> <out dir>   <map>.look: visible surfaces and textures
//        UtilityFinder.MapTool places <map.vpk> <pak01_dir.vpk> <out dir> <map>.places.json: the names under the radar
//        UtilityFinder.MapTool layers <map.vpk>
//        UtilityFinder.MapTool ray <map.vpk> x y z dx dy dz          what a ray crosses, per layer
using System.Numerics;
using SteamDatabase.ValvePak;
using ValveKeyValue;
using ValveResourceFormat;
using ValveResourceFormat.ResourceTypes;

if (args.Length < 2) { Console.WriteLine("usage: export <map.vpk> <out dir> | look <map.vpk> <pak01_dir.vpk> <out dir> | layers <map.vpk>"); return 1; }
if (args[0] == "places" && args.Length > 3) { PlaceExport.Run(args[1], args[2], args[3]); return 0; }
if (args[0] == "find" && args.Length > 2) { PakFind.Run(args[1], args[2], args.Length > 3); return 0; }
if (args[0] == "ents") { EntDump.Run(args[1], args.Length > 2 ? args[2] : null); return 0; }
if (args[0] == "mat" && args.Length > 3) { MatDump.Run(args[1], args[2], args[3], args.Length > 4 ? args[4] : null); return 0; }
if (args[0] == "solids") { MatFind.Run(args.Skip(1)); return 0; }
if (args[0] == "spawns") { foreach (var m in args.Skip(1)) SpawnDump.Run(m); return 0; }
if (args[0] == "look" && args.Length > 3) { LookExport.Run(args[1], args[2], args[3]); return 0; }
var phys = LoadPhysics(args[1], out var mapName);
var layers = phys.CollisionAttributes.Select(Layer.From).ToList();

if (args[0] == "layers")
{
    var shape = phys.Parts[0].Shape;
    for (int i = 0; i < layers.Count; i++)
        Console.WriteLine($"[{i}] {layers[i]}: {shape.Meshes.Where(m => m.CollisionAttributeIndex == i).Sum(m => m.Shape.GetTriangles().Length)} mesh triangles, " +
                          $"{shape.Hulls.Count(h => h.CollisionAttributeIndex == i)} hulls -> grenades {layers[i].Grenades}, players {layers[i].Players}");
    return 0;
}
if (args[0] == "ray" && args.Length > 7)
{
    // ray <map.vpk> x y z dx dy dz: what a ray crosses, per collision layer
    float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
    var o = new Vector3(F(2), F(3), F(4)); var dir = new Vector3(F(5), F(6), F(7)); float len = dir.Length(); dir /= len;
    for (int i = 0; i < layers.Count; i++)
    {
        var t = Triangles(phys, layers.Select((_, k) => k == i).ToArray());
        for (int k = 0; k < t.Count; k += 3)
        {
            var (e1, e2) = (t[k + 1] - t[k], t[k + 2] - t[k]);
            var pv = Vector3.Cross(dir, e2); float det = Vector3.Dot(e1, pv);
            if (MathF.Abs(det) < 1e-9f) continue;
            var tv = o - t[k]; float u = Vector3.Dot(tv, pv) / det; if (u < 0 || u > 1) continue;
            var qv = Vector3.Cross(tv, e1); float v = Vector3.Dot(dir, qv) / det; if (v < 0 || u + v > 1) continue;
            float d = Vector3.Dot(e2, qv) / det;
            if (d >= 0 && d <= len) Console.WriteLine(FormattableString.Invariant($"{d:0.0} u: ({o + dir * d}) normal {Vector3.Normalize(Vector3.Cross(e1, e2))} layer [{i}] {layers[i]}"));
        }
    }
    return 0;
}
if (args[0] == "export" && args.Length > 2)
{
    Directory.CreateDirectory(args[2]);
    var grenade = Triangles(phys, layers.Select(l => l.Grenades).ToArray());
    var player = Triangles(phys, layers.Select(l => l.Players).ToArray());
    var sight = Triangles(phys, layers.Select(l => l.Sight).ToArray());
    Write(Path.Combine(args[2], mapName + ".tri"), grenade);
    Write(Path.Combine(args[2], mapName + ".player.tri"), player);
    Write(Path.Combine(args[2], mapName + ".sight.tri"), sight);
    Console.WriteLine($"{mapName}: {grenade.Count / 3} grenade, {player.Count / 3} player, {sight.Count / 3} sight triangles -> {args[2]}");
    return 0;
}
Console.WriteLine("unknown command");
return 1;

static PhysAggregateData LoadPhysics(string vpkPath, out string mapName)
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

static List<Vector3> Triangles(PhysAggregateData phys, bool[] use)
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

static void Write(string path, List<Vector3> tris)
{
    using var w = new BinaryWriter(File.Create(path));
    foreach (var p in tris) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); }
}

/// <summary>A collision layer: who it blocks, from its collision group and "interact as" tags.</summary>
sealed record Layer(string Group, string[] As, string[] Exclude)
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
