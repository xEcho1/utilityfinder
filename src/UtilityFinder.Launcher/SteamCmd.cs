using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace UtilityFinder.Launcher;

/// <summary>Runs SteamCMD to install or update the CS2 dedicated server (app 730, anonymous login).</summary>
public static partial class SteamCmd
{
    [GeneratedRegex(@"Update state \(0x[0-9a-fA-F]+\)\s*([a-zA-Z ]+?),", RegexOptions.IgnoreCase)]
    private static partial Regex StateRx();

    [GeneratedRegex(@"progress:\s*([\d.]+)(?:\s*\((\d+)\s*/\s*(\d+)\))?", RegexOptions.IgnoreCase)]
    private static partial Regex ProgressRx();

    /// <summary>Common places people put SteamCMD. It updates itself on every run, so an old copy is fine.</summary>
    public static string? FindExisting()
    {
        var candidates = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "steamcmd", "steamcmd.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam", "steamcmd", "steamcmd.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "steamcmd", "steamcmd.exe"),
        };
        foreach (var d in DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true }))
        {
            candidates.Add(Path.Combine(d.RootDirectory.FullName, "steamcmd", "steamcmd.exe"));
            candidates.Add(Path.Combine(d.RootDirectory.FullName, "SteamCMD", "steamcmd.exe"));
            candidates.Add(Path.Combine(d.RootDirectory.FullName, "Games", "steamcmd", "steamcmd.exe"));
        }
        return candidates.FirstOrDefault(File.Exists);
    }

    public static async Task EnsureInstalledAsync(Paths p, IProgress<Transfer> progress, CancellationToken ct)
    {
        if (File.Exists(p.SteamCmdExe)) return;
        if (FindExisting() is { } existing)
        {
            p.ExistingSteamCmd = existing;
            return;
        }
        var zip = Path.Combine(p.DownloadsDir, "steamcmd.zip");
        await Downloader.DownloadFileAsync(Downloader.SteamCmdUrl, zip, progress, ct);
        Downloader.ExtractZip(zip, p.SteamCmdDir);
    }

    /// <summary>
    /// Installs or updates the server. SteamCMD updates itself on first run and sometimes exits early;
    /// we retry a couple of times until the app reports success.
    /// </summary>
    public static async Task UpdateServerAsync(Paths p, bool validate, IProgress<Transfer> progress,
        Action<string> log, CancellationToken ct)
    {
        Directory.CreateDirectory(p.ServerDir);
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            var args = $"+force_install_dir \"{p.ServerDir}\" +login anonymous +app_update 730{(validate ? " validate" : "")} +quit";
            var (ok, lastLine) = await RunAsync(p.SteamCmdExe, args, progress, log, ct);
            if (ok && p.ServerInstalled) return;
            log($"SteamCMD attempt {attempt} did not finish ({lastLine}). Retrying…");
        }
        throw new InvalidOperationException("SteamCMD could not install the CS2 server. Check your internet connection and free disk space.");
    }

    private static async Task<(bool ok, string lastLine)> RunAsync(string exe, string args,
        IProgress<Transfer> progress, Action<string> log, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start SteamCMD.");
        using var reg = ct.Register(() => { try { proc.Kill(true); } catch { /* already gone */ } });

        bool success = false;
        string last = "";
        // SteamCMD uses \r for progress lines, so split on both \r and \n ourselves.
        var reader = proc.StandardOutput;
        var sb = new StringBuilder();
        var buf = new char[4096];
        int n;
        while ((n = await reader.ReadAsync(buf.AsMemory(), ct)) > 0)
        {
            for (int i = 0; i < n; i++)
            {
                char c = buf[i];
                if (c is '\r' or '\n')
                {
                    if (sb.Length > 0) HandleLine(sb.ToString());
                    sb.Clear();
                }
                else sb.Append(c);
            }
        }
        if (sb.Length > 0) HandleLine(sb.ToString());
        await proc.WaitForExitAsync(ct);
        return (success, last);

        void HandleLine(string line)
        {
            line = line.Trim();
            if (line.Length == 0) return;
            last = line;
            var m = ProgressRx().Match(line);
            if (m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var pct))
            {
                long? done = long.TryParse(m.Groups[2].Value, out var d) ? d : null;
                long? total = long.TryParse(m.Groups[3].Value, out var t) && t > 0 ? t : null;
                var state = StateRx().Match(line);
                progress.Report(new Transfer(Math.Clamp(pct / 100.0, 0, 1), done, total, state.Success ? state.Groups[1].Value.Trim() : null));
            }
            else
                log(line);
            if (line.Contains("Success! App '730'", StringComparison.OrdinalIgnoreCase)) success = true;
        }
    }
}
