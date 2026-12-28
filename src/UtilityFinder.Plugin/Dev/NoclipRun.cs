using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using UtilityFinder.UI;
using UtilityFinder.Util;

namespace UtilityFinder.Dev;

/// <summary>
/// Developer check: a separate server started with "-uf_noclip" lets a bot walk about in noclip and logs what the game
/// does with its move type and place when they are changed the way the menu does it. Never active on a normal server.
/// </summary>
public static class NoclipRun
{
    public static bool Requested => Environment.GetCommandLineArgs().Contains("-uf_noclip");

    public static void Start(UtilityFinderPlugin plugin)
    {
        Server.ExecuteCommand("sv_cheats 1; bot_quota_mode normal; bot_join_after_player 0; bot_quota 1; bot_add_t; bot_dont_shoot 1; mp_warmup_end; mp_roundtime 60; mp_freezetime 0; mp_ignore_round_win_conditions 1");
        int tick = -1, wait = 0;
        MoveHold? hold = null;
        plugin.RegisterListener<Listeners.OnTick>(() =>
        {
            var bot = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: true, IsHLTV: false });
            if (bot?.PlayerPawn.Value is not { IsValid: true, AbsOrigin: { } o } pawn || !bot.PawnIsAlive)
            {
                if (++wait % 64 == 0)
                {
                    if (bot is null) Server.ExecuteCommand("bot_quota 1; bot_add_t");
                    else if (bot.TeamNum != (int)CsTeam.Terrorist) bot.SwitchTeam(CsTeam.Terrorist);
                    else bot.Respawn();
                }
                if (wait > 64 * 40) Server.ExecuteCommand("quit");
                return;
            }
            void Say(string what) => plugin.Logger.LogInformation("[UF noclip] {Tick} {What}: type {T}/{A} enabled {E} at {X:0.0} {Y:0.0} {Z:0.0} vel {V:0.0} gravity {G} buttons {B}",
                tick, what, pawn.MoveType, pawn.ActualMoveType, bot.NoClipEnabled, o.X, o.Y, o.Z, pawn.AbsVelocity.ToV3().Length(), pawn.ActualGravityScale, bot.Buttons);
            void Type(MoveType_t t) { pawn.MoveType = t; pawn.ActualMoveType = t; Utilities.SetStateChanged(pawn, "CBaseEntity", "m_MoveType"); }
            tick++;
            switch (tick)
            {
                case 200: Say("walking"); bot.ExecuteClientCommandFromServer("noclip"); break;
                case 201: Say("after the noclip command"); if (!bot.NoClipEnabled) { bot.NoClipEnabled = true; Type(MoveType_t.MOVETYPE_NOCLIP); } break;
                case 300: Say("before the old freeze"); Type(MoveType_t.MOVETYPE_NONE); break;
                case 301: Say("just frozen, old way"); break;
                case 400: Say("before the old unfreeze"); Type(MoveType_t.MOVETYPE_WALK); break;
                case 401: Say("just unfrozen, old way"); break;
                case 500: Say("later"); bot.NoClipEnabled = true; pawn.ActualMoveType = MoveType_t.MOVETYPE_NOCLIP; break;
                case 600: Say("before the new hold"); hold = MoveHold.Start(bot, pawn); break;
                case 601: case 602: case 603: case 604: Say("just held"); break;
                case 700: Say("before release"); hold!.End(bot, pawn); hold = null; break;
                case 701: Say("just released"); break;
                case 760: Say("noclip off"); bot.ExecuteClientCommandFromServer("noclip"); break;
                case 800: Say("end"); Server.ExecuteCommand("quit"); break;
                default: if (tick >= 200 && tick % 20 == 0) Say("…"); break;
            }
            hold?.Keep(bot, pawn);
        });
    }
}
