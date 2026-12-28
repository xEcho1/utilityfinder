using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using UtilityFinder.Model;
using UtilityFinder.Search;
using UtilityFinder.UI;
using UtilityFinder.Util;

namespace UtilityFinder.Dev;

/// <summary>
/// Developer check: a separate server started with "-uf_rush &lt;session.json&gt;" restarts the round (are the spawn markers
/// still there?), then runs the rush test of the session's first result with a bot as the rushing player.
/// Never active on a normal server.
/// </summary>
public static class RushRun
{
    public static string? RequestedFile()
    {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, "-uf_rush");
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    public static void Start(UtilityFinderPlugin plugin, string file)
    {
        var log = plugin.Logger;
        var session = JsonSerializer.Deserialize<MapSession>(File.ReadAllText(file))!;
        if (Environment.GetEnvironmentVariable("UF_NADE") is { } nade && Enum.TryParse<NadeType>(nade, out var type)) (session.Found ?? session.Current).Nade = type;
        Server.ExecuteCommand("sv_cheats 1; bot_quota_mode normal; bot_join_after_player 0; bot_quota 1; bot_add_ct; bot_stop 1; bot_dont_shoot 1; mp_warmup_end; mp_roundtime 60; mp_freezetime 0; mp_ignore_round_win_conditions 1; mp_respawn_on_death_ct 1");
        int tick = 0, done = -1;
        PlayerUi? ui = null;
        RushStage? stage = null;
        RunPath? way = null; // the bot runs the way a player would to where the grenade lands
        float along = 0;
        plugin.RegisterListener<Listeners.OnTick>(() =>
        {
            tick++;
            if (done >= 0) { if (tick - done == 64) Server.ExecuteCommand("quit"); return; }
            if (tick > 64 * 70) { log.LogError("[UF rush-run] took too long"); done = tick; return; }
            if (tick == 64) { plugin.Session = session; plugin.Ui.RedrawSetup(); log.LogInformation("[UF rush-run] before the restart: {Count}", plugin.Draw.Count()); }
            if (tick == 128) Server.ExecuteCommand("mp_restartgame 1");
            if (tick == 128 + 64 * 3) log.LogInformation("[UF rush-run] after the restart: {Count}", plugin.Draw.Count());
            if (tick < 128 + 64 * 4) return;
            var bot = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: true, IsHLTV: false });
            if (bot?.PlayerPawn.Value is not { IsValid: true, AbsOrigin: { } o } pawn || !bot.PawnIsAlive)
            {
                if (tick % 64 == 0) { if (bot is null) Server.ExecuteCommand("bot_quota 1; bot_add_ct"); else bot.Respawn(); }
                return;
            }
            if (ui is null)
            {
                if (tick % 32 == 0 && (ui = plugin.Ui.RushForBot(bot, session.Results[0], "T4", "CT2")) is not null) { tick = 400; log.LogInformation("[UF rush-run] started"); }
                return;
            }
            // a second on the spot, then off to the landing until there
            var feet = o.ToV3();
            var goal = session.Results[0].Detonation.V3();
            if (way is null && plugin.MapStore is { Nav: { } nav, PlayerBvh: { } solid })
            {
                way = RunPath.Find(nav, solid, feet, goal);
                log.LogInformation("[UF rush-run] the bot's way: {Way:0} u", way?.Length ?? -1);
            }
            if (way is not null && plugin.MapStore.PlayerBvh is { } floor)
                while (along < way.Length && MathUtil.Horizontal(way.At(along, floor) - feet) < 30f) along += 6f;
            var to = (way is not null && plugin.MapStore.PlayerBvh is { } ground ? way.At(MathF.Min(along, way.Length), ground) : goal) - feet;
            to.Z = 0;
            if (MathUtil.Horizontal(goal - feet) <= 100f) to = default;
            if (tick > 464) pawn.Teleport(null, null, (to.Length() > 5f ? System.Numerics.Vector3.Normalize(to) * 250f : default).ToVector());
            var test = plugin.Ui.RushTick(ui, pawn);
            if (test is null) return;
            if (test.Stage != stage) { stage = test.Stage; log.LogInformation("[UF rush-run] {Stage} at {Time:0.00} s; {Live}", stage, test.Time, test.Live().Replace('\n', ' ')); }
            if (test.Stage != RushStage.Over) return;
            log.LogInformation("[UF rush-run] {Outcome} | {Count}", test.Outcome().Replace('\n', ' '), plugin.Draw.Count());
            plugin.Ui.RushStop(ui);
            log.LogInformation("[UF rush-run] afterwards: {Count}", plugin.Draw.Count());
            done = tick;
        });
    }
}
