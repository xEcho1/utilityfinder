using System.Globalization;
using System.Numerics;
using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Render;
using UtilityFinder.Search;
using UtilityFinder.Sim;
using UtilityFinder.UI;
using UtilityFinder.Util;

namespace UtilityFinder;

public sealed class UtilityFinderPlugin : BasePlugin, IPluginConfig<UtilityFinderConfig>
{
    public override string ModuleName => "UtilityFinder";
    public override string ModuleVersion => "0.1.0";
    public override string ModuleAuthor => "UtilityFinder";
    public override string ModuleDescription => "Finds and ranks grenade lineups on a local practice server.";

    public UtilityFinderConfig Config { get; set; } = new();
    /// <summary>Our own pictures for the hint box, or null.</summary>
    internal UI.IconServer? Icons { get; private set; }
    public MapSession Session { get; internal set; } = new();
    public Draw Draw { get; } = new();
    public MapStore MapStore { get; } = new();
    public ThrowModel Model { get; } = new();
    public Simulator Simulator { get; private set; } = null!;
    public Searcher? Searcher { get; private set; }
    public Ui Ui { get; private set; } = null!;

    private UserThrows _userThrows = null!;
    private readonly GameThreadContext _ctx = new();
    private bool _searching;

    public string DataDir => Path.Combine(ModuleDirectory, "data");
    public string MapDataDir => Path.Combine(ModuleDirectory, "mapdata");

    public void OnConfigParsed(UtilityFinderConfig config) => Config = config;

    public override void Load(bool hotReload)
    {
        _ctx.Install();
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; // "0.5" in chat and console, whatever the server locale
        Simulator = new Simulator(this);
        Throws = new ThrowRecorder(Path.Combine(DataDir, "throws.jsonl"));
        Ui = new Ui(this);
        _userThrows = new UserThrows(() => Simulator.Spawning);
        _userThrows.Thrown += t => Ui.OnUserThrown(t);
        _userThrows.Detonated += (t, pos) => Ui.OnUserDetonated(t, pos);

        RegisterListener<Listeners.OnTick>(OnTick);
        RegisterListener<Listeners.OnMapStart>(OnMapStart);
        RegisterListener<Listeners.OnEntitySpawned>(entity =>
        {
            Simulator.OnEntitySpawned(entity);
            _userThrows.OnEntitySpawned(entity);
        });
        RegisterListener<Listeners.OnClientDisconnect>(slot => { _greeted.Remove(slot); Ui.Forget(slot); });
        RegisterListener<Listeners.CheckTransmit>(list => { Draw.HideFromOthers(list); Simulator.HideFires(list); });

        RegisterEventHandler<EventPlayerPing>((ev, _) =>
        {
            if (ev.Userid is { IsValid: true } p)
            {
                Ui.OnPing(p, new Vector3(ev.X, ev.Y, ev.Z));
                if (FreePings) Server.NextFrame(() => { if (p is { IsValid: true, PlayerPawn.Value: { IsValid: true } pawn }) new PingTokens(pawn).Free(); });
            }
            return HookResult.Continue;
        });
        // a round start (mp_restartgame, the end of the warmup) takes every line and text out of the world
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            AddTimer(0.2f, () => Ui.RedrawLost());
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerBlind>((ev, _) =>
        {
            if (!Simulator.Busy && ev.Userid is { IsValid: true, IsBot: false } blinded) Ui.OnBlind(blinded, ev.BlindDuration);
            // Simulated flashes must not blind anyone.
            if (Simulator.Busy && ev.Userid?.PlayerPawn.Value is { IsValid: true } pawn)
            {
                pawn.FlashDuration = 0;
                pawn.FlashMaxAlpha = 0;
                pawn.BlindUntilTime = Server.CurrentTime;
                Utilities.SetStateChanged(pawn, "CCSPlayerPawnBase", "m_flFlashDuration");
                Utilities.SetStateChanged(pawn, "CCSPlayerPawnBase", "m_flFlashMaxAlpha");
            }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerSpawn>((ev, _) =>
        {
            var p = ev.Userid;
            if (p is { IsValid: true, IsBot: false } && Config.GiveNadesOnSpawn)
                AddTimer(0.2f, () => GiveAllNades(p));
            if (p is { IsValid: true, IsBot: false } && Config.OpenMenuOnJoin && !_greeted.Contains(p.Slot))
            {
                _greeted.Add(p.Slot);
                AddTimer(1.0f, () => { if (p.IsValid && p.PawnIsAlive) Ui.OpenMenu(Ui.For(p)); });
            }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerConnectFull>((ev, _) =>
        {
            var p = ev.Userid;
            if (p is { IsValid: true, IsBot: false })
                AddTimer(1.0f, () =>
                {
                    EnsureCheats("player joined");
                    if (!p.IsValid || p.Team is CsTeam.Terrorist or CsTeam.CounterTerrorist) return;
                    p.ChangeTeam(CsTeam.Terrorist);
                    AddTimer(0.2f, () => { if (p.IsValid) p.Respawn(); });
                });
            return HookResult.Continue;
        });

        // a setup's name is typed in chat: that line isn't sent to the others
        HookResult Said(CCSPlayerController? p, CommandInfo info)
            => p is { IsValid: true, IsBot: false } && Ui.ChatTyped(p, info.ArgString.Trim().Trim('"')) ? HookResult.Handled : HookResult.Continue;
        AddCommandListener("say", Said);
        AddCommandListener("say_team", Said);

        AddCommand("css_uf", "UtilityFinder: open the menu, or a sub-command (css_uf help)", OnCommand);

        if (Config is { HintIcons: true, OwnIcons: true })
            try
            {
                // as open as the game server: the launcher starts it with "+ip 127.0.0.1" unless friends are allowed
                var args = Environment.GetCommandLineArgs();
                int at = Array.IndexOf(args, "+ip");
                bool friends = !(at >= 0 && at + 1 < args.Length && args[at + 1] == "127.0.0.1") && Dev.SearchRun.RequestedFile() is null;
                Icons = new UI.IconServer(m => Logger.LogInformation("[UF icons] {Message}", m), friends: friends, web: Config.IconUrl);
                Logger.LogInformation("[UF icons] offered on port {Port} to {Who}", Icons.Port, friends ? "players on the server" : "this PC only");
            }
            catch (Exception ex) { Logger.LogWarning("[UF icons] own pictures are off: {Reason}", ex.Message); }

        if (hotReload)
        {
            OnMapStart(Server.MapName);
            // texts and panels left by the previous version (a panel that failed half-way stays as a white box)
            foreach (var t in Utilities.FindAllEntitiesByDesignerName<CPointWorldText>("point_worldtext"))
                if (t.IsValid) t.Remove();
            // a pawn left tilted by an older version's teleport stands up again
            foreach (var p in Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false, PawnIsAlive: true }))
                if (p.PlayerPawn.Value is { IsValid: true } pw && pw.AbsRotation is { } rot && MathF.Abs(rot.X) > 0.01f)
                    pw.Teleport(null, new QAngle(0, rot.Y, 0), null);
        }
    }

    public override void Unload(bool hotReload)
    {
        Icons?.Dispose();
        Icons = null;
        CancelSearch();
        Ui.LetGo();
        Draw.ClearAll();
        SetTimescale(1);
    }

    private readonly HashSet<int> _greeted = [];

    private void OnMapStart(string map)
    {
        CancelSearch(); // one that ran when the map was changed from the console: its spots mean nothing here
        Draw.Reset();
        Ui.ResetAll();
        _userThrows.Clear();
        _greeted.Clear();
        Session = MapSession.Load(DataDir, map);
        Draw.Solid = (from, dir, max) => MapStore.SightBvh?.Raycast(from, dir, max);
        UI.Html.ShowPictures = Config.HintIcons;
        MapStore.LoadAsync(MapDataDir, map, () => Server.NextFrame(() => { Ui.NameSetups(); Ui.FixAims(); Ui.RedrawSetup(); })); // lines follow the ground once it is known
        Server.NextFrame(() => Server.ExecuteCommand("exec utilityfinder"));
        // The game mode's own config runs on map load and sets a 15 s freezetime and the team-intro cinematic.
        // Apply the practice values again once everything has loaded, so they always win.
        AddTimer(1.0f, ApplyPracticeCvars);
        AddTimer(5.0f, ApplyPracticeCvars);
        if (Dev.SearchRun.RequestedFile() is { } searchFile)
            AddTimer(8.0f, () => { Server.ExecuteCommand("sv_hibernate_when_empty 0"); _ = Dev.SearchRun.RunAsync(this, searchFile); });
        if (Dev.Replay.RequestedFile() is { } replay)
            AddTimer(8.0f, () => { Server.ExecuteCommand("sv_hibernate_when_empty 0"); _ = Dev.Replay.RunAsync(this, replay); });
        if (Dev.RushRun.RequestedFile() is { } rush) AddTimer(8.0f, () => Dev.RushRun.Start(this, rush));
        if (Dev.PingRun.Requested) AddTimer(8.0f, () => Dev.PingRun.Start(this));
        if (Dev.NoclipRun.Requested) AddTimer(8.0f, () => Dev.NoclipRun.Start(this));
        if (Dev.StandRun.RequestedFile() is { } stand) AddTimer(8.0f, () => Dev.StandRun.Start(this, stand));
        if (Dev.FlashRun.RequestedFile() is { } flashes) AddTimer(8.0f, () => Dev.FlashRun.Start(this, flashes));
        if (Dev.FireRun.RequestedFile() is { } fires) AddTimer(8.0f, () => Dev.FireRun.Start(this, fires));
        AddTimer(2.0f, () => Ui.RedrawSetup());
    }

    /// <summary>Nobody waits for a ping here: areas and targets are drawn with them.</summary>
    internal bool FreePings = true;

    private void ApplyPracticeCvars()
    {
        Server.ExecuteCommand("mp_warmup_end; " + PracticeSettings);
        EnsureCheats("map start");
    }

    /// <summary>The settings of utilityfinder.cfg that don't disturb a running round.</summary>
    internal const string PracticeSettings = "player_ping_token_cooldown 0; sv_allow_annotations_access_level 2; mp_team_intro_time 0; mp_freezetime 0; mp_roundtime 60; mp_roundtime_defuse 60; "
        + "mp_ignore_round_win_conditions 1; mp_respawn_on_death_t 1; mp_respawn_on_death_ct 1; mp_startmoney 60000; mp_maxmoney 60000; mp_buytime 9999; mp_buy_anywhere 1; "
        + "sv_infinite_ammo 1; ammo_grenade_limit_total 5; sv_grenade_trajectory_prac_pipreview 1; sv_showimpacts 0";

    /// <summary>
    /// Practice needs sv_cheats 1 (setang, noclip, host_timescale for the search). The config sets it, but a map
    /// change or another config can turn it off again: set it back and say so in the log.
    /// </summary>
    internal void EnsureCheats(string when)
    {
        var cv = ConVar.Find("sv_cheats");
        if (cv is null || cv.GetPrimitiveValue<bool>()) return;
        Logger.LogInformation("[UF] sv_cheats was 0 ({When}); setting it and the practice settings again", when);
        Server.ExecuteCommand("sv_cheats 1");
        // the game puts every setting that needs cheats back to its default when they go off (the server does that once it is empty)
        Server.NextFrame(() => Server.ExecuteCommand(PracticeSettings));
    }

    /// <summary>
    /// Put a player on a spot, looking along pitch/yaw. The pawn itself only turns in yaw: a pawn teleported with a
    /// pitch stays tilted (legs in front of the camera, eyes moved by 64·sin(pitch)), which also moves where the
    /// grenade starts. The view pitch is set with setang, the same as the console lines in the exports.
    /// </summary>
    internal void PlaceAt(CCSPlayerController player, Vector3 feet, float pitch, float yaw)
    {
        if (player.PlayerPawn.Value is not { IsValid: true } pawn) return;
        EnsureCheats("teleport");
        pawn.Teleport(feet.ToVector(), new QAngle(0, yaw, 0), new Vector(0, 0, 0));
        Server.NextFrame(() =>
        {
            if (player.IsValid)
                player.ExecuteClientCommandFromServer(string.Create(CultureInfo.InvariantCulture, $"setang {pitch:0.00} {yaw:0.00} 0"));
        });
        // Where the player really ends up and looks: markers are drawn for feet + 64 at exactly these angles.
        AddTimer(0.6f, () =>
        {
            if (!player.IsValid || player.PlayerPawn.Value is not { IsValid: true } pw || pw.AbsOrigin is not { } o) return;
            var ang = pw.EyeAngles;
            Logger.LogInformation(string.Create(CultureInfo.InvariantCulture,
                $"[UF place] asked feet ({feet.X:0.0} {feet.Y:0.0} {feet.Z:0.0}) pitch {pitch:0.00} yaw {yaw:0.00} | got ({o.X:0.0} {o.Y:0.0} {o.Z:0.0}) pitch {ang.X:0.00} yaw {ang.Y:0.00} | off {o.X - feet.X:0.0} {o.Y - feet.Y:0.0} {o.Z - feet.Z:0.0} u, view {ang.X - pitch:0.00} {MathUtil.NormalizeYaw(ang.Y - yaw):0.00}°"));
        });
    }

    /// <summary>Every utility type, so practice never needs the buy menu (respects the grenade limits).</summary>
    private void GiveAllNades(CCSPlayerController p)
    {
        if (!p.IsValid || !p.PawnIsAlive) return;
        p.GiveNamedItem("weapon_smokegrenade");
        p.GiveNamedItem("weapon_flashbang");
        p.GiveNamedItem("weapon_flashbang");
        p.GiveNamedItem("weapon_hegrenade");
        p.GiveNamedItem(p.TeamNum == 3 ? "weapon_incgrenade" : "weapon_molotov");
    }

    private void OnTick()
    {
        _ctx.Drain(ex => Logger.LogError(ex, "UtilityFinder continuation failed"));
        try
        {
            Simulator.OnTick();
            _userThrows.OnTick();
            Ui.OnTick();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "UtilityFinder tick failed");
        }
    }

    // ================================================================ persistence

    public void SaveSession()
    {
        try { Session.Save(DataDir); }
        catch (Exception ex) { Logger.LogWarning(ex, "Could not save the session"); }
    }


    /// <summary>Background recording of real throws (see ThrowRecorder).</summary>
    public ThrowRecorder Throws { get; private set; } = null!;

    public void SaveConfig()
    {
        try
        {
            var dir = Path.Combine(Server.GameDirectory, "csgo", "addons", "counterstrikesharp", "configs", "plugins", ModuleName);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, $"{ModuleName}.json"),
                JsonSerializer.Serialize(Config, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Could not save the config");
        }
    }

    /// <summary>Remove all live utility (smokes, fires, flying nades). Needed before searching: smoke and fire interact.</summary>
    public void ClearUtility()
    {
        foreach (var name in new[]
                 {
                     "smokegrenade_projectile", "flashbang_projectile", "hegrenade_projectile", "molotov_projectile",
                     "decoy_projectile", "inferno",
                 })
        foreach (var e in Utilities.FindAllEntitiesByDesignerName<CBaseEntity>(name))
            if (e.IsValid) e.Remove();
    }

    internal static void SetTimescale(float scale)
        => Server.ExecuteCommand(string.Create(CultureInfo.InvariantCulture, $"host_timescale {scale:0.##}"));

    // ================================================================ search

    public Searcher EnsureSearcher() => Searcher ??= new Searcher(Config, Simulator, Model, MapStore, m => Logger.LogInformation("{Msg}", m))
    {
        Spawns = () => [.. Spawns("info_player_terrorist"), .. Spawns("info_player_counterterrorist")],
        SetTimescale = SetTimescale,
    };

    /// <summary>A lineup search is running.</summary>
    public bool Searching => _searching;

    public void StartSearch(PlayerUi ui)
    {
        if (!Ui.MayChange(ui)) return;
        if (_searching)
        {
            ui.Player.PrintToChat(" UtilityFinder: a search is already running.");
            return;
        }
        _ = RunSearchAsync(ui);
    }

    private DateTime _searchStarted = DateTime.UtcNow;
    public double SearchSeconds => (DateTime.UtcNow - _searchStarted).TotalSeconds;

    private async Task RunSearchAsync(PlayerUi ui)
    {
        _searching = true;
        var searcher = EnsureSearcher();
        var player = ui.Player;
        try
        {
            Ui.StopRushes();
            ClearUtility();
            Ui.ForgetShown();
            if (Utilities.GetPlayers().Count(p => p is { IsValid: true, IsBot: false }) > 1)
                Server.PrintToChatAll($" {ChatColors.Green}UtilityFinder:{ChatColors.Default} {player.PlayerName} started a search. Shown lineups are gone, new ones come in about a minute.");
            Simulator.ThrowerPawn = player.PlayerPawn.Value;
            var tSpawns = Spawns("info_player_terrorist");
            var ctSpawns = Spawns("info_player_counterterrorist");
            Session.EnsureIds();
            var session = Session;
            var setup = session.Current.Clone(); // it may be changed while the search runs
            // beside the search, which needs it only at the end
            var timing = Task.Run(() =>
            {
                try { return Timing.Build(setup, MapStore, tSpawns, ctSpawns, Config); }
                catch (Exception ex) { Logger.LogError(ex, "[UF timing] failed"); return Timing.Unknown("The round timing could not be worked out."); } // the lineups are worth more than their times
            });
            _ = timing.ContinueWith(t => Server.NextFrame(() =>
            {
                if (!t.Result.Known && player.IsValid) player.PrintToChat($" UtilityFinder: {t.Result.Note}");
            }));

            var started = _searchStarted = DateTime.UtcNow;
            var results = await searcher.RunAsync(setup, timing);

            if (session != Session) throw new OperationCanceledException("another map");
            Ui.ForgetShown(); // someone may have switched an old one on meanwhile
            Session.Results = results;
            Session.Found = setup;
            Session.KeepResults();
            SaveSession();
            var secs = (DateTime.UtcNow - started).TotalSeconds;
            Server.PrintToChatAll($" {ChatColors.Green}UtilityFinder:{ChatColors.Default} found {results.Count} lineups in {secs:0} s.");
            Server.PrintToChatAll($" Tried: {searcher.Status.Sum}.");
            if (setup.FlashAsked is not null && setup.FlashNext.FirstOrDefault(p => p.Point.ToString() == setup.Target?.ToString()) is { } next)
                Server.PrintToChatAll($" {ChatColors.Gold}Nothing pops at your flash point.{ChatColors.Default} These are for the next best one, {LineupText.NextBest(next)}. To switch: the first line of the results.");
            Ui.RedrawSetup();
            _searching = false;
            Ui.SearchEnded();
            // the lead may have changed or left while it ran
            if ((Ui.Leader ?? ui) is { Player.IsValid: true } to)
            {
                if (results.Count(r => r.Outside) is > 0 and var near)
                    to.Player.PrintToChat($" UtilityFinder: {near} of them stand at a wall just outside your throw area; inside there were too few places.");
                if (results.Count > 0) Ui.OpenResults(to);
                else if (setup.Nade == NadeType.Flash) to.Player.PrintToChat(" UtilityFinder: from these throw areas no flash pops at your point or anywhere near it where your viewpoints would see it. Try other or bigger throw areas.");
                else if (searcher.Status is { Tested: >= 10, Confirmed: 0 } odd)
                    to.Player.PrintToChat($" UtilityFinder: {odd.Hits} calculated lineups hit, but none of the {odd.Tested} tested with real grenades did. That points to the server, not your setup: reconnect and search again.");
                else to.Player.PrintToChat(" UtilityFinder: nothing landed on the target. Try a bigger target, bigger throw areas, or more techniques in Settings.");
            }
        }
        catch (OperationCanceledException)
        {
            Server.PrintToChatAll(" UtilityFinder: search cancelled.");
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Search failed");
            Server.PrintToChatAll($" UtilityFinder: search failed — {ex.Message}");
        }
        finally
        {
            _searching = false;
            Ui.SearchEnded();
            ClearUtility();
        }
    }

    public void CancelSearch()
    {
        Searcher?.Cancel();
        Simulator.CancelAll();
    }

    /// <summary>The spawns a Premier match uses (see <see cref="MatchSpawns"/>).</summary>
    internal static List<Vector3> Spawns(string designer) => SpawnPlaces(designer).Select(s => s.Feet).ToList();

    private static List<(Vector3 Feet, float Yaw)> SpawnPlaces(string designer)
        => MatchSpawns.InUse(Utilities.FindAllEntitiesByDesignerName<SpawnPoint>(designer).Where(s => s.IsValid && s.AbsOrigin is not null),
                s => s.Enabled, s => s.Priority)
            .Select(s => (s.AbsOrigin!.ToV3(), s.AbsRotation?.Y ?? 0f))
            .ToList();

    /// <summary>The same for a side, named, with the feet where the player comes to stand.</summary>
    internal List<SpawnSpot> SpawnSpots(Side side)
        => MatchSpawns.Named(side, SpawnPlaces(side == Side.T ? "info_player_terrorist" : "info_player_counterterrorist")
            .Select(p => MapStore.PlayerBvh is { } b && SpotFinder.StandZ(b, p.Feet) is { } z ? (p.Feet with { Z = z }, p.Yaw) : p));

    // ================================================================ console fallback

    private void OnCommand(CCSPlayerController? player, CommandInfo info)
    {
        if (player is null || !player.IsValid)
        {
            // the server console: whoever hosts can choose the lead without playing
            info.ReplyToCommand("UtilityFinder: " + (info.ArgCount > 1 && info.GetArg(1).Equals("lead", StringComparison.OrdinalIgnoreCase)
                ? Ui.ChooseByName(string.Join(' ', Enumerable.Range(2, info.ArgCount - 2).Select(info.GetArg)))
                : "run this in-game. From here only: css_uf lead <name>."));
            return;
        }
        var ui = Ui.For(player);
        var args = Enumerable.Range(1, info.ArgCount - 1).Select(info.GetArg).ToArray();
        var sub = args.Length > 0 ? args[0].ToLowerInvariant() : "menu";
        var s = Session.Current;
        float Num(int i, float def) => args.Length > i && float.TryParse(args[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && float.IsFinite(v) ? v : def;

        if (sub is "type" or "side" or "target" or "radius" or "clear" or "area" or "flash" or "find" or "cancel" or "name" && !Ui.MayChange(ui)) return;

        switch (sub)
        {
            case "menu": Ui.OpenMenu(ui); return;
            case "lead":
                player.PrintToChat(" UtilityFinder: " + (ui.Host || args.Length < 2 ? Ui.ChooseByName(string.Join(' ', args.Skip(1))) : "only the host can choose who leads."));
                return;
            // Bindable menu actions, e.g.  bind uparrow "css_uf up"; bind enter "css_uf select"
            case "up": Ui.MenuInput(ui, MenuKey.Up); return;
            case "down": Ui.MenuInput(ui, MenuKey.Down); return;
            case "select": Ui.MenuInput(ui, MenuKey.Select); return;
            case "back": Ui.MenuInput(ui, MenuKey.Back); return;
            case "type" when args.Length > 1:
                s.SetNade(args[1].ToLowerInvariant() switch { "flash" => NadeType.Flash, "he" => NadeType.HE, "molly" or "molotov" or "inc" => NadeType.Molly, _ => NadeType.Smoke });
                s.Radius = EnsureSearcher().DefaultRadius(s.Nade);
                break;
            case "side" when args.Length > 1:
                var side = args[1].ToLowerInvariant() == "ct" ? Side.CT : Side.T;
                if (s.Side != side) s.Spawns = []; // the other team's
                s.Side = side;
                break;
            case "target":
                if (args.Length > 1 && args[1] == "throw") player.GiveNamedItem(s.Nade.WeaponName(s.Side));
                ui.NewTarget = !(args.Length > 1 && args[1] == "add");
                Ui.Do(ui, Mode.PingTarget);
                break;
            case "radius": s.Radius = Math.Clamp(Num(1, s.Radius > 0 ? s.Radius : EnsureSearcher().DefaultRadius(s.Nade)), 8f, 512f); break;
            case "test": Ui.Do(ui, Mode.PingTest); break;
            case "clear": if (Ui.NoSearch(ui)) ClearUtility(); return;
            case "area":
                switch (args.Length > 1 ? args[1] : "")
                {
                    case "close": if (s.Areas.LastOrDefault(a => !a.Closed) is { Corners.Count: >= 3 } open) open.Closed = true; ui.Mode = Mode.None; break;
                    case "undo": if (s.Areas.LastOrDefault(a => !a.Closed) is { Corners.Count: > 0 } u) u.Corners.RemoveAt(u.Corners.Count - 1); break;
                    case "del": int n = (int)Num(2, s.Areas.Count) - 1; if (n >= 0 && n < s.Areas.Count) s.Areas.RemoveAt(n); break;
                    default: Ui.Do(ui, Mode.PingArea); break;
                }
                break;
            case "flash":
                switch (args.Length > 1 ? args[1] : "view")
                {
                    case "view": s.SetNade(NadeType.Flash); Ui.Do(ui, Mode.FlashViews); break;
                    case "team": Ui.Do(ui, Mode.TeamSpots); break;
                    case "dist" when s.FlashViews.Count > 0:
                        Config.FlashDefaultDistance = Num(2, Config.FlashDefaultDistance); Ui.SuggestFlashPoint(); break;
                    case "up" when s.Target is { } t: s.Target = t.V3() + new Vector3(0, 0, Num(2, 64)); break;
                }
                break;
            case "name": Ui.SetName(string.Join(' ', args.Skip(1))); return;
            case "find":
                if (!s.HasTarget || !s.HasPlaces) { player.PrintToChat(" UtilityFinder: set a target and a closed throw area or a spawn first."); return; }
                if (!_searching) Ui.Do(ui, Mode.Searching);
                StartSearch(ui);
                break;
            case "cancel": CancelSearch(); break;
            case "list":
                for (int i = 0; i < Session.Results.Count; i++)
                {
                    var r = Session.Results[i];
                    player.PrintToChat($" #{i + 1} {r.Tech.Label()} ({r.Click.Short()}) score {r.Score:0} · P{r.Precision:0} · {r.TimingNote}");
                }
                return;
            case "show":
                int idx = (int)Num(1, 1) - 1;
                if (idx >= 0 && idx < Session.Results.Count) { ui.ResultIndex = idx; Ui.GoTo(ui, Session.Results[idx]); }
                return;
            case "help":
                player.PrintToChat(" UtilityFinder: hold E for the menu. Commands: css_uf [menu|up|down|select|back|type|side|target|radius|test|clear|area|flash|find|cancel|list|show|name|lead]");
                return;
        }
        Ui.NameSetups();
        SaveSession();
        Ui.RedrawSetup();
    }
}
