using System.Security.Cryptography;
using System.Text.Json;

namespace UtilityFinder.Launcher;

/// <summary>Launcher settings, stored per Windows user in %LOCALAPPDATA%\UtilityFinder\settings.json.</summary>
public sealed class Settings
{
    public string? InstallRoot { get; set; }
    public string Map { get; set; } = "de_mirage";
    public bool AllowFriends { get; set; }
    /// <summary>Friends may join over the internet, through Steam's relay network and with the password.</summary>
    public bool AllowInternet { get; set; }
    public string ServerPassword { get; set; } = "";
    public bool ShowServerConsole { get; set; }
    public bool UpdateOnPlay { get; set; } = true;
    public string? SteamCmdPath { get; set; }
    public int Port { get; set; } = 27015;

    // Versions of the components installed into the server (to know when to update).
    public string? MetamodFile { get; set; }
    public string? CssTag { get; set; }
    public string? PluginVersion { get; set; }

    /// <summary>A password that is easy to read out: no letters or digits that look alike.</summary>
    public static string NewPassword() => RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 10);

    private static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UtilityFinder");
    private static string FilePath => Path.Combine(Dir, "settings.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
            // First start after the rename: keep the old launcher's install folder and options.
            if (Legacy.OldSettingsJson() is { } old && JsonSerializer.Deserialize<Settings>(old) is { } migrated)
            {
                migrated.PluginVersion = null; // forces the plugin under its new name to be installed
                migrated.Save();
                return migrated;
            }
        }
        catch
        {
            // Corrupt settings: start fresh rather than refusing to open.
        }
        return new Settings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }
}
