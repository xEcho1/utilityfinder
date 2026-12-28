namespace UtilityFinder.Launcher;

/// <summary>Install and update steps. Each step is idempotent so "Play" can re-run the cheap ones every time.</summary>
public sealed class Installer(Paths paths, Settings settings, IProgress<StepProgress> progress, Action<string> log)
{
    /// <summary>Rough size of the CS2 dedicated server download, used for the disk space check.</summary>
    public const long RequiredBytes = 60L * 1024 * 1024 * 1024;

    public static readonly string[] Maps =
    [
        "de_mirage", "de_inferno", "de_nuke", "de_ancient", "de_anubis", "de_dust2",
        "de_train", "de_overpass", "de_vertigo", "de_cache",
    ];

    private IProgress<Transfer> Step(string name) => new SyncProgress<Transfer>(t => progress.Report(new StepProgress(name, t)));

    public async Task InstallAllAsync(CancellationToken ct)
    {
        CheckDiskSpace();
        Directory.CreateDirectory(paths.Root);

        progress.Report(new StepProgress("Downloading SteamCMD", new Transfer(0)));
        await SteamCmd.EnsureInstalledAsync(paths, Step("Downloading SteamCMD"), ct);
        settings.SteamCmdPath = paths.ExistingSteamCmd;
        if (paths.ExistingSteamCmd is not null) log($"Reusing SteamCMD at {paths.ExistingSteamCmd} (it updates itself).");

        progress.Report(new StepProgress("Downloading the CS2 server (this takes a while)", new Transfer(0)));
        await SteamCmd.UpdateServerAsync(paths, validate: true, Step("Downloading the CS2 server (this takes a while)"), log, ct);

        await UpdateModsAsync(force: true, ct);
        InstallPlugin();
        PrepareServerFiles();
        await UpdateMapDataAsync(ct);
        CreateDesktopShortcut();
        settings.Save();
        log("Install complete.");
    }

    /// <summary>Everything "Play" does before starting the server.</summary>
    public async Task PrepareForPlayAsync(CancellationToken ct)
    {
        if (settings.UpdateOnPlay)
        {
            progress.Report(new StepProgress("Checking for CS2 updates", new Transfer(0)));
            await SteamCmd.UpdateServerAsync(paths, validate: false, Step("Updating the CS2 server"), log, ct);
        }
        try
        {
            await UpdateModsAsync(force: false, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException { InnerException: TimeoutException })
        {
            log($"Could not check Metamod/CounterStrikeSharp updates ({ex.Message}). Continuing with the installed versions.");
        }
        InstallPlugin();
        PrepareServerFiles();
        await UpdateMapDataAsync(ct);
    }

    /// <summary>The map data, made from the server's map files where a map is new or was changed by a CS2 update.</summary>
    public Task UpdateMapDataAsync(CancellationToken ct) => new MapDataUpdater(paths, progress, log).UpdateAsync(Maps, ct);

    private void CheckDiskSpace()
    {
        var root = Path.GetPathRoot(Path.GetFullPath(paths.Root))!;
        var drive = new DriveInfo(root);
        if (!paths.ServerInstalled && drive.AvailableFreeSpace < RequiredBytes)
            throw new InvalidOperationException(
                $"Not enough disk space on {root}: {drive.AvailableFreeSpace / 1_073_741_824} GB free, " +
                $"about {RequiredBytes / 1_073_741_824} GB needed. Choose another install folder.");
    }

    /// <summary>Metamod and CounterStrikeSharp: fetch the newest builds when they changed.</summary>
    public async Task UpdateModsAsync(bool force, CancellationToken ct)
    {
        progress.Report(new StepProgress("Checking Metamod", new Transfer(0)));
        var mmFile = await Downloader.GetStringAsync(Downloader.MetamodLatestUrl, ct);
        if (force || mmFile != settings.MetamodFile || !Directory.Exists(paths.MetamodDir))
        {
            log($"Installing Metamod {mmFile}");
            var zip = Path.Combine(paths.DownloadsDir, mmFile);
            await Downloader.DownloadFileAsync(Downloader.MetamodDropUrl + mmFile, zip, Step("Downloading Metamod"), ct);
            Downloader.ExtractZip(zip, paths.CsgoDir);
            settings.MetamodFile = mmFile;
        }

        progress.Report(new StepProgress("Checking CounterStrikeSharp", new Transfer(0)));
        var css = await Downloader.GetLatestCssAsync(ct);
        if (force || css.Tag != settings.CssTag || !Directory.Exists(paths.CssDir))
        {
            log($"Installing CounterStrikeSharp {css.Tag}");
            var zip = Path.Combine(paths.DownloadsDir, css.Name);
            await Downloader.DownloadFileAsync(css.Url, zip, Step("Downloading CounterStrikeSharp"), ct, css.Sha256);
            // Keep the user's CounterStrikeSharp config files on updates.
            bool hasConfigs = Directory.Exists(Path.Combine(paths.CssDir, "configs"));
            Downloader.ExtractZip(zip, paths.CsgoDir,
                skip: name => hasConfigs && name.Replace('\\', '/').Contains("counterstrikesharp/configs/", StringComparison.OrdinalIgnoreCase)
                              && !force);
            settings.CssTag = css.Tag;
        }
        settings.Save();
    }

    /// <summary>
    /// Copy the bundled plugin into the server. Saved lineups in data/ are kept, and mapdata/ is made here (MapDataUpdater). A file already on the
    /// server that is as new or newer than the bundled one stays: a launcher from an older build must not put an old
    /// plugin back over a newer one (copies keep the bundled file's time, so an unchanged file counts as the same age).
    /// </summary>
    public void InstallPlugin()
    {
        var src = Paths.BundledPluginDir;
        if (!Directory.Exists(src))
        {
            if (!File.Exists(Path.Combine(paths.PluginDir, "UtilityFinder.dll")))
                throw new InvalidOperationException($"The UtilityFinder plugin files are missing next to the launcher ({src}).");
            return;
        }
        var newer = new List<string>();
        foreach (var file in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(src, file);
            if (rel.Split(Path.DirectorySeparatorChar)[0].ToLowerInvariant() is "data" or "mapdata") continue;
            var dest = Path.Combine(paths.PluginDir, rel);
            if (File.Exists(dest))
            {
                var have = File.GetLastWriteTimeUtc(dest);
                var bundled = File.GetLastWriteTimeUtc(file);
                if (have > bundled) { newer.Add(rel); continue; }
                if (have == bundled && new FileInfo(dest).Length == new FileInfo(file).Length) continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
        if (newer.Count > 0)
            log($"Kept {newer.Count} plugin file(s) on the server that are newer than this launcher's ({string.Join(", ", newer.Take(4))}{(newer.Count > 4 ? ", …" : "")}).");
        Directory.CreateDirectory(paths.PluginDataDir);
    }

    /// <summary>gameinfo.gi patch (lost on every CS2 update) and the practice server config.</summary>
    public void PrepareServerFiles()
    {
        if (!paths.ServerInstalled) throw new InvalidOperationException("The CS2 server is not installed yet.");
        GameInfoPatcher.Patch(paths.GameInfo);
        GameInfoPatcher.RemoveRelayBlock(Path.Combine(paths.CsgoDir, "gameinfo_branchspecific.gi"));
        Directory.CreateDirectory(paths.CfgDir);
        var cfg = ServerConfig.Cfg(settings);
        File.WriteAllText(Path.Combine(paths.CfgDir, "utilityfinder.cfg"), cfg);
        // CS2 runs gamemode_competitive.cfg (which adds bots) after our +exec on every map load; this file is
        // CS2's official override hook and runs right after it, so the practice settings win.
        File.WriteAllText(Path.Combine(paths.CfgDir, "gamemode_competitive_server.cfg"), cfg);
        Directory.CreateDirectory(paths.AnnotationsDir);
    }

    public void CreateDesktopShortcut()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null) return;
            var lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "UtilityFinder.lnk");
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return;
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic sc = shell.CreateShortcut(lnk);
            sc.TargetPath = exe;
            sc.WorkingDirectory = Path.GetDirectoryName(exe);
            sc.Description = "UtilityFinder — CS2 lineup finder";
            sc.Save();
        }
        catch (Exception ex)
        {
            log($"Could not create the desktop shortcut: {ex.Message}");
        }
    }

    /// <summary>Delete the install. Optionally keeps saved lineups/guides in Documents\UtilityFinder-guides.</summary>
    public string? Uninstall(bool keepGuides)
    {
        string? kept = null;
        if (keepGuides)
        {
            kept = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "UtilityFinder-guides");
            CopyDir(paths.PluginDataDir, Path.Combine(kept, "lineups"));
            CopyDir(paths.AnnotationsDir, Path.Combine(kept, "annotations"));
        }
        if (Directory.Exists(paths.Root)) Directory.Delete(paths.Root, recursive: true);
        var lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "UtilityFinder.lnk");
        if (File.Exists(lnk)) File.Delete(lnk);
        settings.InstallRoot = null;
        settings.MetamodFile = settings.CssTag = settings.PluginVersion = null;
        settings.Save();
        return kept;
    }

    private static void CopyDir(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest, overwrite: true);
        }
    }
}
