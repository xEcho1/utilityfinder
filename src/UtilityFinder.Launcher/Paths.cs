namespace UtilityFinder.Launcher;

/// <summary>All folders of one UtilityFinder install, derived from its root.</summary>
public sealed class Paths(string root)
{
    public string Root { get; } = root;
    public string SteamCmdDir => Path.Combine(Root, "steamcmd");
    /// <summary>An existing SteamCMD found elsewhere on the PC (reused instead of downloading a new one).</summary>
    public string? ExistingSteamCmd { get; set; }
    public string SteamCmdExe => ExistingSteamCmd is { } e && File.Exists(e) ? e : Path.Combine(SteamCmdDir, "steamcmd.exe");
    public string ServerDir => Path.Combine(Root, "server");
    public string GameDir => Path.Combine(ServerDir, "game");
    public string CsgoDir => Path.Combine(GameDir, "csgo");
    public string Cs2Exe => Path.Combine(GameDir, "bin", "win64", "cs2.exe");
    public string GameInfo => Path.Combine(CsgoDir, "gameinfo.gi");
    public string CfgDir => Path.Combine(CsgoDir, "cfg");
    public string AddonsDir => Path.Combine(CsgoDir, "addons");
    public string MetamodDir => Path.Combine(AddonsDir, "metamod");
    /// <summary>What CS2 says about friends coming in over the internet (it puts the file there itself).</summary>
    public string ConnectionLog => Path.Combine(MetamodDir, "uf_connections.log");
    public string CssDir => Path.Combine(AddonsDir, "counterstrikesharp");
    public string PluginDir => Path.Combine(CssDir, "plugins", "UtilityFinder");
    public string PluginDataDir => Path.Combine(PluginDir, "data");
    public string MapDataDir => Path.Combine(PluginDir, "mapdata");
    public string AnnotationsDir => Path.Combine(CsgoDir, "annotations", "local");
    public string DownloadsDir => Path.Combine(Root, "downloads");

    public bool ServerInstalled => File.Exists(Cs2Exe) && File.Exists(GameInfo);
    public bool FullyInstalled => ServerInstalled && Directory.Exists(MetamodDir) && Directory.Exists(CssDir)
                                  && File.Exists(Path.Combine(PluginDir, "UtilityFinder.dll"));

    /// <summary>The plugin files shipped next to the launcher exe (release zip layout).</summary>
    public static string BundledPluginDir => Path.Combine(AppContext.BaseDirectory, "plugin", "UtilityFinder");
}
