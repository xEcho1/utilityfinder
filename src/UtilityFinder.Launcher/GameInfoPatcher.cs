namespace UtilityFinder.Launcher;

/// <summary>
/// Adds the Metamod search path to the SERVER's gameinfo.gi. Every CS2 update overwrites this file,
/// so the launcher re-applies the patch before each start. The game client's own files are never touched.
/// </summary>
public static class GameInfoPatcher
{
    private const string MetamodLine = "\t\t\tGame\tcsgo/addons/metamod";

    public static bool IsPatched(string gameInfoPath)
        => File.ReadAllText(gameInfoPath).Contains("csgo/addons/metamod", StringComparison.OrdinalIgnoreCase);

    public static void Patch(string gameInfoPath)
    {
        if (IsPatched(gameInfoPath)) return;
        var lines = File.ReadAllLines(gameInfoPath).ToList();

        // Metamod's instructions: add the line right after "Game_LowViolence csgo_lv".
        int idx = lines.FindIndex(l => l.Contains("Game_LowViolence", StringComparison.OrdinalIgnoreCase));
        if (idx < 0)
        {
            // Fallback: before the first "Game csgo" entry inside SearchPaths.
            int sp = lines.FindIndex(l => l.Contains("SearchPaths", StringComparison.OrdinalIgnoreCase));
            int game = sp < 0 ? -1 : lines.FindIndex(sp, l => l.TrimStart().StartsWith("Game", StringComparison.OrdinalIgnoreCase)
                                                             && l.Contains("csgo"));
            if (game < 0) throw new InvalidOperationException("gameinfo.gi has an unexpected layout; cannot add Metamod.");
            idx = game - 1;
        }
        lines.Insert(idx + 1, MetamodLine);
        File.WriteAllLines(gameInfoPath, lines);
    }

    private const string RelayMark = "// UtilityFinder: friends over Steam's relay";

    /// <summary>
    /// The launcher of 2026-12-28 added a block to the server's gameinfo_branchspecific.gi (CreateListenSocketP2P, from a guide).
    /// Friends reach the server just as well without it: takes it out again, so Valve's file is as it was.
    /// </summary>
    public static void RemoveRelayBlock(string branchInfoPath)
    {
        if (!File.Exists(branchInfoPath)) return;
        var lines = File.ReadAllLines(branchInfoPath).ToList();
        int at = lines.FindIndex(l => l.Contains(RelayMark));
        if (at < 0) return;
        lines.RemoveRange(at, 4);
        File.WriteAllLines(branchInfoPath, lines);
    }
}
