using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace UtilityFinder.Export;

/// <summary>
/// The "game" folder of the CS2 that is played, not of this server: guides (map annotations) are loaded by the game itself, from
/// its own files. Nothing but guides, plain text, is ever written there.
/// </summary>
public static class GameFolder
{
    private const string InLibrary = "steamapps/common/Counter-Strike Global Offensive/game";

    /// <param name="server">This server's own game folder, which is never the answer.</param>
    public static string? Find(string server) => Running(server) ?? Libraries(SteamDir()).Select(l => Path.GetFullPath(Path.Combine(l, InLibrary)))
        .FirstOrDefault(d => IsGame(d) && !Same(d, server));

    /// <summary>Copies a guide to where that game looks for it. Returns the new file.</summary>
    public static string Put(string guide, string game, string map)
    {
        var to = Exporter.AnnotationFile(game, map);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(guide, to, true);
        return to;
    }

    /// <summary>The Steam libraries named in libraryfolders.vdf, Steam's own folder first.</summary>
    public static List<string> Libraries(string? steam)
    {
        if (steam is null) return [];
        var all = new List<string> { steam };
        var list = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(list))
            foreach (Match m in Regex.Matches(File.ReadAllText(list), "\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\""))
                if (m.Groups[1].Value.Replace(@"\\", @"\") is var p && !all.Any(a => Same(a, p))) all.Add(p);
        return all;
    }

    /// <summary>A CS2 to play with: a server with plugins is none.</summary>
    public static bool IsGame(string dir) => File.Exists(Path.Combine(dir, "csgo", "gameinfo.gi")) && !Directory.Exists(Path.Combine(dir, "csgo", "addons", "counterstrikesharp"));

    private static bool Same(string a, string b)
        => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>The game that is open right now is surely the right one.</summary>
    private static string? Running(string server)
    {
        foreach (var p in Process.GetProcessesByName("cs2"))
            using (p)
                try
                {
                    // game/bin/win64/cs2.exe
                    if (p.Id != Environment.ProcessId && p.MainModule?.FileName is { } exe && Path.GetFullPath(Path.Combine(exe, "..", "..", "..")) is var dir
                        && IsGame(dir) && !Same(dir, server)) return dir;
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { } // ended, or not ours to look at
        return null;
    }

    private static string? SteamDir()
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string s && Directory.Exists(s)) return s;
        var usual = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        return Directory.Exists(usual) ? usual : null;
    }
}
