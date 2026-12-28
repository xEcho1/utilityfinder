using System.Globalization;
using System.Numerics;
using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using UtilityFinder.Util;

namespace UtilityFinder.Dev;

/// <summary>
/// Developer oracle: a separate server started with "-uf_stand &lt;file.json&gt;" puts a bot on every listed place ([x, y, z] or [x, y, z, yaw]),
/// lets it settle, and writes where its feet and its eye end up, standing and crouched, to &lt;file&gt;.out.json.
/// Never active on a normal server.
/// </summary>
public static class StandRun
{
    public static string? RequestedFile()
    {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, "-uf_stand");
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    private const int Settle = 24; // ticks on each place

    public static void Start(UtilityFinderPlugin plugin, string file)
    {
        var places = JsonSerializer.Deserialize<List<float[]>>(File.ReadAllText(file)) ?? [];
        Server.ExecuteCommand("sv_cheats 1; bot_quota_mode normal; bot_join_after_player 0; bot_quota 1; bot_add_t; bot_stop 1; bot_dont_shoot 1; bot_crouch 0; mp_warmup_end; mp_roundtime 60; mp_freezetime 0; mp_ignore_round_win_conditions 1");
        var found = new List<object>();
        int at = -1, tick = 0, wait = 0;
        bool crouch = false;
        var trace = new List<float>();
        plugin.RegisterListener<Listeners.OnTick>(() =>
        {
            if (at >= places.Count) return;
            var bot = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: true, IsHLTV: false });
            if (bot?.PlayerPawn.Value is not { IsValid: true, AbsOrigin: { } o } pawn || !bot.PawnIsAlive)
            {
                if (++wait % 64 == 0)
                {
                    plugin.Logger.LogInformation("[UF stand] waiting: {Bot}, team {Team}, alive {Alive}", bot?.PlayerName ?? "no bot", bot?.TeamNum, bot?.PawnIsAlive);
                    if (bot is null) Server.ExecuteCommand("bot_quota 1; bot_add_t");
                    else if (bot.TeamNum != (int)CsTeam.Terrorist) bot.SwitchTeam(CsTeam.Terrorist);
                    else bot.Respawn();
                }
                if (wait > 64 * 40) { plugin.Logger.LogError("[UF stand] no bot"); at = places.Count; Server.ExecuteCommand("quit"); }
                return;
            }
            if (at >= 0)
            {
                trace.Add(pawn.ViewOffset.Z);
                if (++tick < Settle) return;
                var v = o.ToV3();
                found.Add(new
                {
                    Asked = places[at], Crouch = crouch, Feet = new[] { v.X, v.Y, v.Z }, Eye = pawn.ViewOffset.Z,
                    Ground = (pawn.Flags & 1) != 0, Trace = trace.ToArray(),
                });
            }
            tick = 0;
            trace.Clear();
            if (++at >= places.Count)
            {
                if (!crouch && places.All(q => q.Length == 3)) { crouch = true; at = 0; Server.ExecuteCommand("bot_crouch 1"); }
                else
                {
                    File.WriteAllText(file + ".out.json", JsonSerializer.Serialize(found));
                    plugin.Logger.LogInformation("[UF stand] wrote {N} places", found.Count);
                    Server.ExecuteCommand("quit");
                    return;
                }
            }
            var p = places[at];
            pawn.Teleport(new Vector(p[0], p[1], p[2]), new QAngle(0, p.Length > 3 ? p[3] : 0, 0), new Vector(0, 0, 0));
        });
    }
}
