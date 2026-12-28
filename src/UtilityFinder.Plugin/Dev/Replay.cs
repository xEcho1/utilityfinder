using System.Numerics;
using System.Text.Json;
using CounterStrikeSharp.API;
using Microsoft.Extensions.Logging;
using UtilityFinder.Model;

namespace UtilityFinder.Dev;

/// <summary>
/// Developer oracle: a separate server started with "-uf_replay &lt;file.json&gt;" throws every listed grenade
/// (nade, start, vel) with the engine, records its position every tick, writes &lt;file&gt;.out.json and quits.
/// Used offline to fit FastSim against exact engine trajectories. Never active on a normal server.
/// </summary>
public static class Replay
{
    public static string? RequestedFile()
    {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, "-uf_replay");
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    private sealed record Item(string Nade, float[] Start, float[] Vel);

    public static async Task RunAsync(UtilityFinderPlugin plugin, string file)
    {
        try
        {
            var items = JsonSerializer.Deserialize<List<Item>>(File.ReadAllText(file),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
            plugin.Logger.LogInformation("[UF replay] {N} throws from {File}", items.Count, file);
            var tasks = items.Select(it => plugin.Simulator.Run(Enum.Parse<NadeType>(it.Nade),
                new Vector3(it.Start[0], it.Start[1], it.Start[2]), new Vector3(it.Vel[0], it.Vel[1], it.Vel[2]), keepPath: true)).ToList();
            var res = await Task.WhenAll(tasks);
            var outItems = items.Zip(res, (it, r) => new
            {
                it.Nade, it.Start, it.Vel, r.Detonated,
                Landed = new[] { r.Position.X, r.Position.Y, r.Position.Z }, r.Flight, r.Physics,
                Path = r.Path?.Select(p => new[] { p.X, p.Y, p.Z }).ToList(),
                Vels = r.Vels?.Select(p => new[] { p.X, p.Y, p.Z }).ToList(),
            });
            File.WriteAllText(file + ".out.json", JsonSerializer.Serialize(outItems));
            plugin.Logger.LogInformation("[UF replay] wrote {File}", file + ".out.json");
        }
        catch (Exception ex) { plugin.Logger.LogError(ex, "[UF replay] failed"); }
        Server.NextFrame(() => Server.ExecuteCommand("quit"));
    }
}
