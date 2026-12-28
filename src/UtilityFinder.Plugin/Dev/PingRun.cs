using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;

namespace UtilityFinder.Dev;

/// <summary>
/// Developer check: a separate server started with "-uf_ping" lets a bot ping every other tick for three seconds, with the game's own limit
/// and without it, and logs how many come through. Never active on a normal server.
/// </summary>
public static class PingRun
{
    public static bool Requested => Environment.GetCommandLineArgs().Contains("-uf_ping");

    public static void Start(UtilityFinderPlugin plugin)
    {
        Server.ExecuteCommand("sv_cheats 1; bot_quota_mode normal; bot_join_after_player 0; bot_quota 1; bot_add_t; bot_stop 1; bot_dont_shoot 1; mp_warmup_end; mp_freezetime 0; mp_ignore_round_win_conditions 1");
        int tick = -1, wait = 0, pings = 0, phase = 0, asked = 0;
        string[] names = ["limit 0, plugin off", "limit 0, plugin on", "limit 10, plugin on", "limit 10, plugin off"];
        var at = new List<int>();
        var looks = new List<string>();
        plugin.RegisterEventHandler<EventPlayerPing>((_, _) => { pings++; at.Add((tick - 100) % 300); return HookResult.Continue; });
        plugin.RegisterListener<Listeners.OnTick>(() =>
        {
            var bot = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: true, IsHLTV: false });
            if (bot?.PlayerPawn.Value is not { IsValid: true } pawn || !bot.PawnIsAlive)
            {
                if (++wait % 64 == 0) { if (bot is null) Server.ExecuteCommand("bot_quota 1; bot_add_t"); else if (bot.TeamNum != (int)CsTeam.Terrorist) bot.SwitchTeam(CsTeam.Terrorist); else bot.Respawn(); }
                if (wait > 64 * 40) { plugin.Logger.LogError("[UF ping] no bot"); Server.ExecuteCommand("quit"); }
                return;
            }
            tick++;
            void Settings(string when) => plugin.Logger.LogInformation("[UF ping] {When}: ping limit {P}, cheats {C}, infinite ammo {A}, guides {G}", when, ConVar.Find("player_ping_token_cooldown")?.GetPrimitiveValue<float>(),
                ConVar.Find("sv_cheats")?.GetPrimitiveValue<bool>(), ConVar.Find("sv_infinite_ammo")?.GetPrimitiveValue<int>(), ConVar.Find("sv_allow_annotations_access_level")?.GetPrimitiveValue<int>());
            if (tick == 40) { Settings("as the config left it"); Server.ExecuteCommand("sv_cheats 0"); }
            if (tick == 50) { Settings("cheats off, as on an empty server"); plugin.EnsureCheats("test"); }
            if (tick == 60) Settings("after a player joined");
            if (tick < 100) return;
            int t = (tick - 100) % 300;
            if (t == 0)
            {
                if (phase == names.Length) { Server.ExecuteCommand("quit"); phase++; return; }
                if (phase > names.Length) return;
                Server.ExecuteCommand($"player_ping_token_cooldown {(phase >= 2 ? 10 : 0)}");
                plugin.FreePings = phase is 1 or 2;
                (pings, asked) = (0, 0); at.Clear(); looks.Clear();
            }
            if (t is >= 20 and < 220 && t % 20 == 0) looks.Add(FormattableString.Invariant($"{pawn.EyeAngles.X:0}/{pawn.EyeAngles.Y:0}"));
            if (t is >= 20 and < 220 && t % 2 == 0) { asked++; bot.ExecuteClientCommandFromServer("player_ping"); }
            if (t == 280)
            {
                var tokens = new PingTokens(pawn).All;
                plugin.Logger.LogInformation("[UF ping] {Name}: {N} of {A} pings came through; limit {V}, now {Now:0.0}, tokens {T}, at ticks {At}, looking {Looks}", names[phase], pings, asked,
                    ConVar.Find("player_ping_token_cooldown")?.GetPrimitiveValue<float>(), Server.CurrentTime, string.Join(" ", tokens.Select(v => v.ToString("0.0"))), string.Join(" ", at), string.Join(" ", looks));
                phase++;
            }
        });
    }
}
