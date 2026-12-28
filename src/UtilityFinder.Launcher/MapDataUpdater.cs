using System.Diagnostics;

namespace UtilityFinder.Launcher;

/// <summary>
/// Makes the plugin's map data (walls, textures, place names, walking routes) from the map files of the installed server, and
/// makes a map's data anew when a CS2 update has changed that map. &lt;map&gt;.source next to the data says which version of the
/// map it was made from. The work runs in this program started a second time (--mapdata): it needs up to 1 GB of memory for a
/// few seconds, and can be stopped at any time.
/// </summary>
public sealed class MapDataUpdater(Paths paths, IProgress<StepProgress> progress, Action<string> log)
{
    public const string Command = "--mapdata";
    private const string StepName = "Preparing map data";
    private const int AtOnce = 2;

    private string VpkOf(string map) => Path.Combine(paths.CsgoDir, "maps", map + ".vpk");
    private string StampOf(string map) => Path.Combine(paths.MapDataDir, map + ".source");

    /// <summary>The data of this map is there and made from the map as it is now.</summary>
    public bool UpToDate(string map, string fingerprint)
        => File.Exists(StampOf(map)) && File.ReadAllText(StampOf(map)).Trim() == fingerprint
           && MapExport.FilesOf(map).All(f => File.Exists(Path.Combine(paths.MapDataDir, f)));

    /// <summary>Brings the data of these maps up to date. A map that can't be read keeps the data it has.</summary>
    public async Task UpdateAsync(IEnumerable<string> maps, CancellationToken ct)
    {
        var todo = new List<(string Map, string Fingerprint)>();
        foreach (var map in maps)
        {
            try
            {
                var fp = MapExport.Fingerprint(VpkOf(map));
                if (!UpToDate(map, fp)) todo.Add((map, fp));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { log($"Map data for {map} not checked: {ex.Message}"); }
        }
        var work = Path.Combine(paths.MapDataDir, ".new");
        try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); } catch (IOException) { } // left by a stopped run
        if (todo.Count == 0) return;

        log($"Making the map data for {string.Join(", ", todo.Select(t => t.Map))} from the server's map files.");
        int done = 0;
        void Show() => progress.Report(new StepProgress(StepName, new Transfer((double)done / todo.Count, Phase: $"{done} of {todo.Count} maps")));
        Show();
        try
        {
            await Parallel.ForEachAsync(todo, new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = ct }, async (t, stop) =>
            {
                try
                {
                    await MakeAsync(t.Map, t.Fingerprint, Path.Combine(work, t.Map), stop);
                    log($"Map data for {t.Map} is up to date.");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    log($"Map data for {t.Map} could not be made ({ex.Message}). " + (File.Exists(Path.Combine(paths.MapDataDir, t.Map + ".tri"))
                        ? "The data from before stays in use." : "The search won't work on this map."));
                }
                Interlocked.Increment(ref done);
                Show();
            });
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private async Task MakeAsync(string map, string fingerprint, string outDir, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var a in new[] { Command, VpkOf(map), Path.Combine(paths.CsgoDir, "pak01_dir.vpk"), outDir }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("the export did not start");
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        try
        {
            var errors = p.StandardError.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            if (p.ExitCode != 0) throw new InvalidOperationException((await errors).Trim() is { Length: > 0 } why ? why : $"exit code {p.ExitCode}");
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(); p.WaitForExit(5000); } catch (InvalidOperationException) { }
            throw;
        }
        // the stamp goes first and comes back last: stopped in between, the map is simply done again
        File.Delete(StampOf(map));
        foreach (var f in MapExport.FilesOf(map)) File.Move(Path.Combine(outDir, f), Path.Combine(paths.MapDataDir, f), overwrite: true);
        File.WriteAllText(StampOf(map), fingerprint);
    }

    /// <summary>The second start of this program: makes one map's files. Returns the exit code.</summary>
    public static int RunCommand(string[] args)
    {
        try { MapExport.Run(args[0], args[1], args[2]); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
