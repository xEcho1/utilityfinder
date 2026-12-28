namespace UtilityFinder.Launcher;

/// <summary>
/// Carries an install made under the project's old name ("NadeFinder") over to UtilityFinder,
/// so nobody downloads the 60 GB server again or loses saved setups.
/// </summary>
public static class Legacy
{
    private const string OldName = "NadeFinder";

    private static string OldSettingsFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), OldName, "settings.json");

    /// <summary>Old launcher settings (install folder, options), if there are no new ones yet.</summary>
    public static string? OldSettingsJson() => File.Exists(OldSettingsFile) ? File.ReadAllText(OldSettingsFile) : null;

    /// <summary>Moves the old plugin's data, config and desktop shortcut over. Safe to run every start.</summary>
    public static void MigrateInstall(Paths p, Action<string> log)
    {
        try
        {
            var oldPlugin = Path.Combine(p.CssDir, "plugins", OldName);
            if (Directory.Exists(oldPlugin))
            {
                var oldData = Path.Combine(oldPlugin, "data");
                if (Directory.Exists(oldData) && !Directory.Exists(p.PluginDataDir))
                {
                    Directory.CreateDirectory(p.PluginDir);
                    Directory.Move(oldData, p.PluginDataDir);
                }
                // Both plugins must never load at once.
                Directory.Delete(oldPlugin, recursive: true);
                log("Moved your saved setups from NadeFinder to UtilityFinder.");
            }

            var oldCfg = Path.Combine(p.CssDir, "configs", "plugins", OldName);
            var newCfg = Path.Combine(p.CssDir, "configs", "plugins", "UtilityFinder");
            if (Directory.Exists(oldCfg))
            {
                if (!Directory.Exists(newCfg))
                {
                    Directory.CreateDirectory(newCfg);
                    foreach (var f in Directory.GetFiles(oldCfg))
                        File.Move(f, Path.Combine(newCfg, Path.GetFileName(f).Replace(OldName, "UtilityFinder")));
                }
                Directory.Delete(oldCfg, recursive: true);
            }

            var oldServerCfg = Path.Combine(p.CfgDir, "nadefinder.cfg");
            if (File.Exists(oldServerCfg)) File.Delete(oldServerCfg);

            var oldLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), OldName + ".lnk");
            if (File.Exists(oldLnk)) File.Delete(oldLnk);
        }
        catch (Exception ex)
        {
            log($"Could not fully move the old NadeFinder files ({ex.Message}). Nothing is lost; they stay where they were.");
        }
    }
}
