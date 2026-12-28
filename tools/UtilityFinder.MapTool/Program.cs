// UtilityFinder map tool: reads a map straight from the installed game files (ValveResourceFormat) and writes
// the collision the plugin uses, split by who collides with it:
//   <map>.tri         what grenades hit (world, grenade clips, glass, ...; no player clips, no sky)
//   <map>.player.tri  what players hit (world and player clips; no grenade clips)
//   <map>.sight.tri   what blocks the view (no clips of any kind, no sky)
// Same format as before: little-endian float32, 9 per triangle.
//
// Usage: UtilityFinder.MapTool all <game>/csgo <out dir> [map...]         every file below, for all maps
//        UtilityFinder.MapTool export <map.vpk> <out dir>
//        UtilityFinder.MapTool look <map.vpk> <pak01_dir.vpk> <out dir>   <map>.look: visible surfaces and textures
//        UtilityFinder.MapTool places <map.vpk> <pak01_dir.vpk> <out dir> <map>.places.json: the names under the radar
//        UtilityFinder.MapTool nav <map.vpk> <out dir>                    <map>.nav.json: where players walk
//        UtilityFinder.MapTool layers <map.vpk>
// The launcher does export, look, places and nav itself (Launcher/MapDataUpdater.cs), with the same code.
//        UtilityFinder.MapTool ray <map.vpk> x y z dx dy dz          what a ray crosses, per layer
using System.Numerics;
using SteamDatabase.ValvePak;
using ValveKeyValue;
using ValveResourceFormat;
using ValveResourceFormat.ResourceTypes;

if (args.Length < 2) { Console.WriteLine("usage: export <map.vpk> <out dir> | look <map.vpk> <pak01_dir.vpk> <out dir> | layers <map.vpk>"); return 1; }
if (args[0] == "all" && args.Length > 2)
{
    // all <game>/csgo <out dir> [map...]: every file of these maps (all ten without a name)
    string[] maps = args.Length > 3 ? args[3..] : ["de_mirage", "de_inferno", "de_nuke", "de_ancient", "de_anubis", "de_dust2", "de_train", "de_overpass", "de_vertigo", "de_cache"];
    foreach (var m in maps) MapExport.Run(Path.Combine(args[1], "maps", m + ".vpk"), Path.Combine(args[1], "pak01_dir.vpk"), args[2]);
    return 0;
}
if (args[0] == "places" && args.Length > 3) { PlaceExport.Run(args[1], args[2], args[3]); return 0; }
if (args[0] == "find" && args.Length > 2) { PakFind.Run(args[1], args[2], args.Length > 3); return 0; }
if (args[0] == "ents") { EntDump.Run(args[1], args.Length > 2 ? args[2] : null); return 0; }
if (args[0] == "mat" && args.Length > 3) { MatDump.Run(args[1], args[2], args[3], args.Length > 4 ? args[4] : null); return 0; }
if (args[0] == "solids") { MatFind.Run(args.Skip(1)); return 0; }
if (args[0] == "spawns") { foreach (var m in args.Skip(1)) SpawnDump.Run(m); return 0; }
if (args[0] == "look" && args.Length > 3) { LookExport.Run(args[1], args[2], args[3]); return 0; }
if (args[0] == "export" && args.Length > 2) { PhysicsExport.Run(args[1], args[2]); return 0; }
if (args[0] == "nav" && args.Length > 2) { NavExport.Run(args[1], args[2]); return 0; }
var phys = PhysicsExport.LoadPhysics(args[1], out var mapName);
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
        var t = PhysicsExport.Triangles(phys, layers.Select((_, k) => k == i).ToArray());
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
Console.WriteLine("unknown command");
return 1;
