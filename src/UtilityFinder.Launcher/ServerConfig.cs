namespace UtilityFinder.Launcher;

public static class ServerConfig
{
    /// <summary>The settings file: practice, and who may join. The plugin also runs "exec utilityfinder" on every map start.</summary>
    public static string Cfg(Settings s) => PracticeCfg.Replace("sv_lan 1", s.AllowInternet
        // friends come in over Steam's relay; the server never hands them this PC's own addresses
        ? $"sv_lan 0\nsv_password \"{s.ServerPassword}\"\nnet_option P2P_Transport_ICE_Enable 0\n"
          + "net_option LogLevel_P2PRendezvous 5" // who tries to come in over the relay, for the log
        : "sv_lan 1\nsv_password \"\"");

    private const string PracticeCfg = """
        // Written by the UtilityFinder launcher. Changes are overwritten on the next start.
        sv_lan 1
        sv_cheats 1
        player_ping_token_cooldown 0
        sv_allow_annotations_access_level 2
        bot_kick
        bot_quota 0
        mp_autoteambalance 0
        mp_limitteams 0
        mp_warmup_end
        mp_freezetime 0
        mp_team_intro_time 0
        mp_warmuptime 0
        mp_roundtime 60
        mp_roundtime_defuse 60
        mp_round_restart_delay 0
        mp_ignore_round_win_conditions 1
        mp_respawn_on_death_t 1
        mp_respawn_on_death_ct 1
        mp_startmoney 60000
        mp_maxmoney 60000
        mp_buytime 9999
        mp_buy_anywhere 1
        sv_infinite_ammo 1
        ammo_grenade_limit_total 5
        sv_grenade_trajectory_prac_pipreview 1
        sv_showimpacts 0
        mp_restartgame 1
        """;

    public static string BuildArgs(Settings s)
    {
        // the password has to be there before the map is up, and the home network can reach the port in any case
        var door = !s.AllowInternet ? "" : $" -con_logfile uf_connections.log +sv_lan 0 +sv_password {s.ServerPassword} +net_option P2P_Transport_ICE_Enable 0 +net_p2p_listen_dedicated 1";
        var args = $"-dedicated -usercon -port {s.Port} +game_type 0 +game_mode 1{door} +map {s.Map} +exec utilityfinder";
        if (!s.AllowFriends) args += " +ip 127.0.0.1";
        if (!s.ShowServerConsole) args += " -nocrashdialog";
        return args;
    }
}
