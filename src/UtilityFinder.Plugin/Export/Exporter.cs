using System.Globalization;
using System.Numerics;
using System.Text;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Util;

namespace UtilityFinder.Export;

/// <summary>
/// Writes lineups as CS2 map annotations (KV3 text, the format the game's own grenade guides use, see <see cref="Guide"/>),
/// plus a plain setpos/setang list.
/// Annotations go to csgo/annotations/local/uf_&lt;map&gt;/uf_&lt;map&gt;.txt . See <see cref="HowToLoad"/>.
/// </summary>
public static class Exporter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string AnnotationName(string map) => $"uf_{map}";

    /// <summary>
    /// The game has no command that takes a file: annotation_load wants the map's name and loads the guide that was picked for that map in
    /// the Play menu. Until then it says "Error loading file  : Missing file ''". The list there is read once, when the game starts.
    /// </summary>
    public static string[] HowToLoad(string map) =>
    [
        $"Pick it: Esc > Play > Practice > the map > Enable Map Guides > Local Storage: {AnnotationName(map)}",
        $"Picked already? Load it again in the console: annotation_load {map}",
    ];

    public static string AnnotationFile(string gameDir, string map)
    {
        var name = AnnotationName(map);
        return Path.Combine(gameDir, "csgo", "annotations", "local", name, name + ".txt");
    }

    public static string WriteAnnotations(string gameDir, string map, IReadOnlyList<(SearchSetup setup, LineupResult r)> lineups, Bvh? bvh)
    {
        var guide = new Guide(map, (from, dir, max) => bvh?.Raycast(from, dir, max));
        for (int i = 0; i < lineups.Count; i++) guide.Add(lineups[i].setup, lineups[i].r, lineups.Count - 1 - i);
        var file = AnnotationFile(gameDir, map);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, guide.ToString());
        return file;
    }

    /// <summary>The aimed-at point where none was marked: the first surface along the aim, else 500 u out.</summary>
    public static Vector3 AimPoint(Vector3 eye, float pitch, float yaw, Bvh? bvh) => AimPoint(eye, pitch, yaw, (from, dir, max) => bvh?.Raycast(from, dir, max));

    public static Vector3 AimPoint(Vector3 eye, float pitch, float yaw, Render.Ray ray)
    {
        var dir = MathUtil.Forward(pitch, yaw);
        return eye + dir * (ray(eye, dir, 3000f) is { } d ? d - 2f : 500f);
    }

    /// <summary>"the corner of ..." for geometry references; for texture aims the detail at the marked point.</summary>
    public static string RefText(LineupResult r) => r.RefType == UtilityFinder.Search.RefKind.Surface
        ? r.RefNote.StartsWith("a texture detail") ? $"the texture detail at the marked point ({r.RefNote.Replace("a texture detail ", "")})"
            : r.RefNote.StartsWith("the big crosshair") ? r.RefNote
            : r.RefNote.StartsWith("plain") ? $"the marked point ({r.RefNote})"
            : "the " + r.RefNote[(r.RefNote.StartsWith("a ") ? 2 : r.RefNote.StartsWith("an ") ? 3 : r.RefNote.StartsWith("the ") ? 4 : 0)..]
        : $"the {r.RefNote}";

    public static string HowTo(LineupResult r)
    {
        var parts = new List<string>();
        if (r.StepFrom is not null)
            parts.Add($"Step to the {(r.StepLeft > 0 ? "left (A" : "right (D")}, about {MathF.Abs(r.StepLeft):0} u) without moving the mouse and stop when the crosshair reaches {r.StepNote}");
        if (r.RunStart is not null)
        {
            parts.Add((r.Tech.Walks() ? "Walk (shift+W)" : "Run (W)") + " straight forward without moving the mouse"
                + (r.ReleaseDist is { } rd ? $" (about {rd:0} u{(rd < 12f ? ", almost at once" : "")})" : ""));
            parts.Add(r.ReleaseNote.Length > 0
                ? $"{r.Tech.Label()} with {r.Click.Label()} the moment {(r.ReleaseMark == Search.BigCrosshair.LevelLine ? "the horizontal line of the big crosshair" : r.ReleaseMark.Length > 0 ? $"the {r.ReleaseMark} mark of the big crosshair" : "the crosshair")} crosses {r.ReleaseNote}"
                : $"{r.Tech.Label()} with {r.Click.Label()}");
            return string.Join(", ", parts);
        }
        if (r.StepFrom is null) parts.Add(r.Tech.Crouched() ? "Crouch and stay crouched" : r.CrouchAim ? "Crouch to line up the crosshair, stand up again without moving the mouse" : "Stand still");
        parts.Add($"{r.Tech.Label()} with {r.Click.Label()}");
        return string.Join(", then ", parts);
    }

    /// <summary>What is left to do once the crosshair is on the aim point.</summary>
    public static string AfterAim(LineupResult r) => r.StandUpToThrow
        ? $"stand up fully without moving the mouse, then {r.Tech.Label().ToLowerInvariant()} with {r.Click.Label().ToLowerInvariant()}"
        : HowTo(r).ToLowerInvariant();

    public static string WriteSetposList(string dataDir, string map, IReadOnlyList<(SearchSetup setup, LineupResult r)> lineups)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"// UtilityFinder lineups for {map} — paste a line into the console (sv_cheats 1) to stand on the spot.");
        foreach (var (setup, r) in lineups)
        {
            var stand = (r.StepFrom ?? r.StepEnd).V3();
            sb.AppendLine($"// {setup.Nade.Label()} {setup.Name}: {r.Tech.Label()} ({r.Click.Label()}) · score {r.Score:0} · {r.Critical}" +
                          (r.RefType is null ? "" : $" · {(r.CrouchAim ? "crouch, " : "")}crosshair on {RefText(r)}{(r.StandUpToThrow ? ", stand up" : "")}") +
                          (r.SpotKind == UtilityFinder.Search.SpotKind.Free && r.FloorPoint is null ? "" : $" · {r.SpotNote}"));
            sb.AppendLine(string.Create(Inv, $"setpos {stand.X:0.00} {stand.Y:0.00} {stand.Z:0.00}; setang {r.Pitch:0.00} {r.Yaw:0.00} 0"));
        }
        var dir = Path.Combine(dataDir, "exports");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"{map}_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        File.WriteAllText(file, sb.ToString());
        return file;
    }
}
