using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace UtilityFinder.Launcher;

/// <summary>Downloads only from the fixed official sources listed here.</summary>
public static class Downloader
{
    public const string SteamCmdUrl = "https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip";
    public const string MetamodLatestUrl = "https://mms.alliedmods.net/mmsdrop/2.0/mmsource-latest-windows";
    public const string MetamodDropUrl = "https://mms.alliedmods.net/mmsdrop/2.0/";
    public const string CssLatestReleaseUrl = "https://api.github.com/repos/roflmuffin/CounterStrikeSharp/releases/latest";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("UtilityFinder-Launcher", "0.1"));
        return c;
    }

    public static async Task<string> GetStringAsync(string url, CancellationToken ct)
        => (await Http.GetStringAsync(url, ct)).Trim();

    /// <summary>Download to a file, reporting 0..1 progress. Verifies sha256 when one is given.</summary>
    public static async Task DownloadFileAsync(string url, string target, IProgress<Transfer>? progress,
        CancellationToken ct, string? expectedSha256 = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        long? total = resp.Content.Headers.ContentLength;
        var tmp = target + ".part";
        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(tmp))
        {
            var buf = new byte[81920];
            long done = 0;
            int n;
            var tick = System.Diagnostics.Stopwatch.StartNew();
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (tick.ElapsedMilliseconds >= 150 || done == total)
                {
                    tick.Restart();
                    progress?.Report(new Transfer(total is > 0 ? (double)done / total.Value : 0, done, total));
                }
            }
        }

        if (!string.IsNullOrEmpty(expectedSha256))
        {
            await using var fs = File.OpenRead(tmp);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
            if (!hash.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(tmp);
                throw new InvalidOperationException($"Checksum mismatch for {Path.GetFileName(target)}. The download was discarded.");
            }
        }

        File.Move(tmp, target, overwrite: true);
    }

    /// <summary>Extract a zip into a folder, overwriting existing files (zip-slip safe).</summary>
    public static void ExtractZip(string zipPath, string targetDir, Func<string, bool>? skip = null)
    {
        var root = Path.GetFullPath(targetDir);
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            var dest = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Unsafe path in archive: {entry.FullName}");
            if (skip?.Invoke(entry.FullName) == true) continue;
            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(dest);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, overwrite: true);
        }
    }

    public sealed record ReleaseAsset(string Tag, string Name, string Url, string? Sha256);

    /// <summary>Latest CounterStrikeSharp "with-runtime" Windows build from GitHub releases.</summary>
    public static async Task<ReleaseAsset> GetLatestCssAsync(CancellationToken ct)
    {
        var json = await Http.GetStringAsync(CssLatestReleaseUrl, ct);
        using var doc = JsonDocument.Parse(json);
        var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "unknown";
        foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            if (!name.Contains("with-runtime", StringComparison.OrdinalIgnoreCase)) continue;
            if (!name.Contains("windows", StringComparison.OrdinalIgnoreCase)) continue;
            string? sha = null;
            if (a.TryGetProperty("digest", out var d) && d.GetString() is { } digest &&
                digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                sha = digest["sha256:".Length..];
            return new ReleaseAsset(tag, name, a.GetProperty("browser_download_url").GetString()!, sha);
        }
        throw new InvalidOperationException($"CounterStrikeSharp release {tag} has no Windows with-runtime build.");
    }
}
