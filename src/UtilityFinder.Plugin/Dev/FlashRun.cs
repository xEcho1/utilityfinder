using System.Numerics;
using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using UtilityFinder.Model;
using UtilityFinder.Sim;
using UtilityFinder.Util;

namespace UtilityFinder.Dev;

/// <summary>
/// Developer oracle: a separate server started with "-uf_flash &lt;file.json&gt;" holds a bot in the air at a place and pops real
/// flashes around its head: { "At": [x, y, z], "Pops": [[distance, angle off the crosshair sideways, same upwards], ...] }.
/// Writes what the game gives the bot (duration, strongest alpha, blind until) to &lt;file&gt;.out.json. Never active on a normal server.
/// </summary>
public static class FlashRun
{
    public static string? RequestedFile()
    {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, "-uf_flash");
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    private sealed record Job(float[] At, float[][] Pops);

    public static void Start(UtilityFinderPlugin plugin, string file)
    {
        var job = JsonSerializer.Deserialize<Job>(File.ReadAllText(file))!;
        Server.ExecuteCommand("sv_cheats 1; bot_quota_mode normal; bot_join_after_player 0; bot_quota 1; bot_add_t; bot_stop 1; bot_dont_shoot 1; mp_warmup_end; mp_roundtime 60; mp_freezetime 0; mp_ignore_round_win_conditions 1");
        var found = new List<object>();
        int at = 0, tick = 0, wait = 0;
        CBaseCSGrenadeProjectile? proj = null;
        Vector3 popped = default;
        var place = new Vector3(job.At[0], job.At[1], job.At[2]);
        plugin.RegisterListener<Listeners.OnTick>(() =>
        {
            if (at > job.Pops.Length) return;
            var bot = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: true, IsHLTV: false });
            if (bot?.PlayerPawn.Value is not { IsValid: true, AbsOrigin: { } o } pawn || !bot.PawnIsAlive)
            {
                if (++wait % 64 == 0)
                {
                    if (bot is null) Server.ExecuteCommand("bot_quota 1; bot_add_t");
                    else if (bot.TeamNum != (int)CsTeam.Terrorist) bot.SwitchTeam(CsTeam.Terrorist);
                    else bot.Respawn();
                }
                if (wait > 64 * 40) { plugin.Logger.LogError("[UF flash] no bot"); at = job.Pops.Length + 1; Server.ExecuteCommand("quit"); }
                return;
            }
            if (at == job.Pops.Length)
            {
                File.WriteAllText(file + ".out.json", JsonSerializer.Serialize(found));
                plugin.Logger.LogInformation("[UF flash] wrote {N} flashes", found.Count);
                at++;
                Server.ExecuteCommand("quit");
                return;
            }
            pawn.Teleport(place.ToVector(), new QAngle(0, 0, 0), new Vector(0, 0, 0));
            var eye = place + new Vector3(0, 0, pawn.ViewOffset.Z);
            var pop = job.Pops[at];
            if (tick == 0) { pawn.FlashDuration = 0; pawn.FlashMaxAlpha = 0; pawn.BlindStartTime = 0; pawn.BlindUntilTime = 0; }
            if (tick == 6)
            {
                popped = eye + MathUtil.Forward(-pop[2], pop[1]) * pop[0];
                proj = Simulator.SpawnProjectile(NadeType.Flash, popped, default, pawn, "utilityfinder_test");
                if (proj is not null) proj.DetonateTime = Server.CurrentTime + 0.02f;
            }
            if (tick > 6 && proj is { IsValid: true, AbsOrigin: { } q }) popped = q.ToV3();
            if (++tick > 30 || (tick > 7 && pawn.FlashDuration > 0))
            {
                var ang = pawn.EyeAngles;
                found.Add(new
                {
                    Distance = Vector3.Distance(popped, eye), Off = MathUtil.AngleBetween(MathUtil.Forward(ang.X, ang.Y), popped - eye), Asked = pop,
                    Eye = new[] { ang.X, ang.Y }, Duration = pawn.FlashDuration, Alpha = pawn.FlashMaxAlpha,
                    Until = pawn.BlindUntilTime - Server.CurrentTime, Since = pawn.BlindStartTime - Server.CurrentTime, Ticks = tick,
                    Clear = plugin.MapStore.SightBvh?.LineOfSight(eye, popped) ?? true,
                });
                if (proj is { IsValid: true }) proj.Remove();
                proj = null;
                tick = 0;
                at++;
            }
        });
    }
}
