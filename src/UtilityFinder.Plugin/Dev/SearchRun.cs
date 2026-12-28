using System.Text.Json;
using CounterStrikeSharp.API;
using Microsoft.Extensions.Logging;
using UtilityFinder.Model;
using UtilityFinder.Search;

namespace UtilityFinder.Dev;

/// <summary>
/// Developer check: a separate server started with "-uf_search &lt;session.json&gt;" runs the search of that saved
/// session's current setup with nobody connected, writes the results to &lt;file&gt;.out.json and quits.
/// Never active on a normal server.
/// </summary>
public static class SearchRun
{
    public static string? RequestedFile()
    {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, "-uf_search");
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    public static async Task RunAsync(UtilityFinderPlugin plugin, string file)
    {
        try
        {
            for (int i = 0; i < 60 && plugin.MapStore.Bvh is null; i++) await Task.Delay(500);
            var session = JsonSerializer.Deserialize<MapSession>(File.ReadAllText(file))!;
            var setup = session.Current;
            var (t, ct) = (UtilityFinderPlugin.Spawns("info_player_terrorist"), UtilityFinderPlugin.Spawns("info_player_counterterrorist"));
            var timing = Task.Run(() =>
            {
                var w = System.Diagnostics.Stopwatch.StartNew();
                var made = Timing.Build(setup, plugin.MapStore, t, ct, plugin.Config);
                plugin.Logger.LogInformation("[UF search-run] timing in {S:0.0} s: own side {A:0.0}-{B:0.0} s, others {C:0.0}-{D:0.0} s", w.Elapsed.TotalSeconds, made.RefEarliest, made.RefLatest, made.OtherEarliest, made.OtherLatest);
                return made;
            });
            plugin.Logger.LogInformation("[UF search-run] {Name}: {Nade} from {File}", setup.Name, setup.Nade, file);
            // "-uf_tech RunThrow,WalkThrow": only these, for this run (the settings file is left alone)
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-uf_tech") is >= 0 and var ti && ti + 1 < Environment.GetCommandLineArgs().Length)
            {
                plugin.Config.Techniques = Environment.GetCommandLineArgs()[ti + 1].Split(',').Select(Enum.Parse<Technique>).ToList();
                plugin.Config.CrouchJumpThrows = plugin.Config.CrouchThrows = plugin.Config.WalkThrows = plugin.Config.RunThrows = false;
            }
            var started = DateTime.UtcNow;
            var searcher = plugin.EnsureSearcher();
            // what a player would read meanwhile
            using var watch = new System.Threading.Timer(_ => plugin.Logger.LogInformation("[UF search-run] shown: {Text}", searcher.Status.Full.Replace("\n", " | ")), null, 2000, 6000);
            var results = await searcher.RunAsync(setup, timing);
            plugin.Logger.LogInformation("[UF search-run] in all: {Sum}", searcher.Status.Sum);
            plugin.Logger.LogInformation("[UF search-run] {N} lineups in {S:0} s", results.Count, (DateTime.UtcNow - started).TotalSeconds);
            File.WriteAllText(file + ".out.json", JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
            // draw them once as the results page would, with every marker and sign (the map's own session stays as it is)
            var done = new TaskCompletionSource();
            Server.NextFrame(() =>
            {
                var own = plugin.Session;
                plugin.Session = session;
                session.Results = results;
                session.Found = setup;
                session.Current = setup.Clone();
                if (setup.FlashAsked is { } asked) session.Current.SetTarget(asked); // marks the next best points, as after a real search
                try { plugin.Logger.LogInformation("[UF search-run] drawn: {Count}", plugin.Ui.DrawAllOnce()); }
                catch (Exception ex) { plugin.Logger.LogError(ex, "[UF search-run] drawing failed"); }
                finally { plugin.Session = own; done.SetResult(); }
            });
            await done.Task;
        }
        catch (Exception ex) { plugin.Logger.LogError(ex, "[UF search-run] failed"); }
        Server.NextFrame(() => Server.ExecuteCommand("quit"));
    }
}
