using Microsoft.Extensions.Logging;
using System.Drawing;
using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using UtilityFinder.Export;
using UtilityFinder.Model;
using UtilityFinder.Render;
using UtilityFinder.Search;
using UtilityFinder.Sim;
using UtilityFinder.Util;

namespace UtilityFinder.UI;

/// <summary>What a ping (and E taps) do right now.</summary>
public enum MenuKey { Up, Down, Select, Back }

public enum Mode { None, PingTarget, PingArea, PingTest, FlashViews, FlashMove, TeamSpots, Searching, Naming, EditPoints, PingSize, PingSpawns, RushPick, Rush }

public sealed class PlayerUi
{
    public required CCSPlayerController Player;
    /// <summary>The open page and the way to it.</summary>
    public readonly MenuPath<Func<PlayerUi, MenuPage>> Path = new();
    /// <summary>The guided step or result page the menu was on when it closed: holding E comes back here.</summary>
    public Func<PlayerUi, MenuPage>? LastPage;
    public string SearchHint = "";
    /// <summary>R while a search runs: the live numbers in the floating text.</summary>
    public bool ShowProgress;
    /// <summary>Copies behind the menu's floating text, so less of the world shines through.</summary>
    public CPointWorldText?[] PanelBack = [];
    public MenuPage? Page;
    public int Selected;
    public bool MenuOpen;
    public Mode Mode;
    public PlayerButtons Prev;
    public float UseDownSince = -1;
    /// <summary>When W or S held down moves the selection on by itself next.</summary>
    public float RepeatAt;
    /// <summary>The key that repeats: only one pressed while the menu is open (W held while walking up to it doesn't scroll).</summary>
    public PlayerButtons RepeatKey;
    /// <summary>The saved setup "Delete it" was selected for once: the second time deletes it.</summary>
    public string? DeleteSetup;
    /// <summary>The target sizes before each ping that set it (R undoes).</summary>
    public readonly Stack<float> Sizes = new();
    /// <summary>This player's last grenade as the game launched it (or one the menu threw for them): what "Rethrow" throws.</summary>
    public (NadeType Nade, Vector3 Pos, Vector3 Vel, bool Incendiary)? LastThrow;
    public bool UseConsumed;
    public CPointWorldText? Panel;
    public string PanelText = "";
    /// <summary>The panel's text before and after fitting it to the screen, and the letter size that needs.</summary>
    public string PanelSource = "", PanelFitted = "";
    public float PanelScale = 1f;
    /// <summary>Result markers, aim and floor together: 0 rings + green areas, 1 green areas only, 2 off.</summary>
    public int AimMarker;
    /// <summary>The spot where the markers were switched off: they come back when the player leaves it.</summary>
    public LineupResult? MarkersOffAt;
    /// <summary>The eye the rings were last drawn from (they are redrawn as the player moves).</summary>
    public Vector3 MarkerEye;
    public float MarkerYaw;
    /// <summary>The results switched on: all of them are drawn in the world.</summary>
    public readonly List<LineupResult> Shown = [];
    /// <summary>The shown lineup the player is on (by place, aim and crouching), or null.</summary>
    public LineupResult? Active;
    /// <summary>The one last switched on or gone to: its aim is drawn until the player walks up to another one.</summary>
    public LineupResult? Picked;
    /// <summary>The one whose aim and floor markers are drawn.</summary>
    public LineupResult? Marked;
    /// <summary>The explanation sign is up for this one.</summary>
    public LineupResult? Explained;
    /// <summary>How far the eye may move before the markers are redrawn: less for aim points close by.</summary>
    public float MarkerStep = 1f;
    /// <summary>Where the guide lines start, degrees from the middle: just past the ends of the player's crosshair.</summary>
    public float GuideGap = 0.5f;
    public string HintTitle = "";
    public string HintBody = "";
    public IReadOnlyList<string>? HintIcons;
    public IconServer.Client? Icons;
    public bool IconsKnown;
    /// <summary>Plays on the PC the server runs on.</summary>
    public bool Host;
    /// <summary>What the host's choice of lead is remembered by.</summary>
    public string Key = "";
    /// <summary>Where the player connects from; null while (or if) the server doesn't say.</summary>
    public string? Address;
    public int Slot;
    public float FlashDist = 300f;
    public float FlashHeight;
    public V? FlashBackup;
    /// <summary>The next target ping starts over; otherwise it adds a point to the line or area.</summary>
    public bool NewTarget = true;
    public int ResultIndex;
    /// <summary>The throw area whose corners are being added or deleted, and what it looked like before each change.</summary>
    public ThrowArea? Editing;
    /// <summary>The points of the target are being added or deleted (not those of a throw area).</summary>
    public bool EditTarget;
    /// <summary>Where the numbers of the points being edited were placed to be seen from.</summary>
    public Vector3? NumbersFrom;
    /// <summary>Where those numbers are, by point: aiming at a number is aiming at its point.</summary>
    public List<Vector3> NumberSpots = [];
    /// <summary>The viewpoints before each change while they are edited (R undoes).</summary>
    public readonly Stack<List<Viewpoint>> ViewsBefore = new();
    public readonly Stack<List<V>> Corners = new();
    /// <summary>Live "would it land" readout above the crosshair at a shown lineup.</summary>
    public CPointWorldText? Readout;
    public string ReadoutText = "";
    /// <summary>The shown lineup whose spot the crosshair is on from farther away: its sign is up, and E throws it from there.</summary>
    public LineupResult? ThrowAt;
    public ThrowCheck.Verdict ReadoutVerdict;
    /// <summary>The last simulated answer, what it was for, and whether the next one is being worked out.</summary>
    public (LineupResult R, Vector3 Feet, float Pitch, float Yaw)? CheckedFor;
    public ThrowCheck.Result Check;
    public bool Checking;
    /// <summary>Told once (per map) that a long-running map makes jumpthrows vary.</summary>
    public bool ToldClock;
    public (Vector3 Feet, float By)? LoweredAt;
    /// <summary>The pin is out since this tick: the game shows its full-screen crosshair (after the player's own delay).</summary>
    public int PinOut = -1;
    /// <summary>Leave the full-screen crosshair free: no hint box, the readout beside its lines.</summary>
    public bool BigCrosshair => PinOut >= 0 && Server.TickCount - PinOut >= 8;
    public bool HintAway;
    /// <summary>Where the player last stood on the ground, and when: the readout goes on through the jump of a jumpthrow.</summary>
    public (Vector3 Feet, int Tick)? Stood;
    /// <summary>How long this player takes to line up.</summary>
    public readonly LineupClock Clock = new();
    /// <summary>The rush test: the spawns chosen for it (they stay for the next lineup), the running one and its grenade.</summary>
    public string? RushThrower, RushRunner;
    public bool RushPicksThrower;
    public RushTest? Rush;
    public int RushPlaced;
    public CBaseCSGrenadeProjectile? RushNade;
    public bool RushThrown;
    public Vector3 RushLast;
    /// <summary>Held in place while the menu is open.</summary>
    public MoveHold? Hold;
}

/// <summary>All in-game UI: screen menu, guided steps, hints, ping modes and the result browser.</summary>
public sealed partial class Ui(UtilityFinderPlugin plugin)
{
    private readonly Dictionary<int, PlayerUi> _players = [];

    private SearchSetup S => plugin.Session.Current;
    /// <summary>What the results were found for. Not the current setup: the lead may be preparing the next search meanwhile.</summary>
    private SearchSetup F => plugin.Session.Found ?? S;
    private UtilityFinderConfig Cfg => plugin.Config;
    private Draw Draw => plugin.Draw;

    public PlayerUi For(CCSPlayerController p)
    {
        if (!_players.TryGetValue(p.Slot, out var ui) || ui.Player.Handle != p.Handle)
            _players[p.Slot] = ui = new PlayerUi
            {
                Player = p, Slot = p.Slot, GuideGap = Cfg.GuideGap,
            };
        return ui;
    }

    public void Forget(int slot)
    {
        if (_players.Remove(slot, out var ui))
        {
            EndRush(ui);
            // what they were in the middle of is everyone's: the numbers of the points, the flash point on the move
            if (ui is { Mode: Mode.FlashMove, FlashBackup: { } back }) { S.Target = back; RedrawSetup(); }
            else if (EditsCorners(ui)) DrawEditNumbers();
            RemovePanel(ui);
            RemoveReadout(ui);
        }
        Draw.Forget(slot); // their lineups leave with them
    }

    public void ResetAll()
    {
        _players.Clear(); // entities are gone after a map change
    }

    // ================================================================ tick

    public void OnTick()
    {
        UpdateLead();
        KeepSpawns();
        foreach (var p in Utilities.GetPlayers())
        {
            if (!p.IsValid || p.IsBot) continue;
            var ui = For(p);
            var pawn = p.PlayerPawn.Value;
            if (pawn is null || !pawn.IsValid || !p.PawnIsAlive)
            {
                if (ui.Mode == Mode.Rush) { ui.Mode = Mode.None; EndRush(ui); }
                Died(ui, pawn);
                continue;
            }
            HandleInput(ui, pawn);
            ui.PinOut = !HoldsPin(pawn) ? -1 : ui.PinOut >= 0 ? ui.PinOut : Server.TickCount;
            if (ui.BigCrosshair) Draw.SignsAway.Add(ui.Slot); else Draw.SignsAway.Remove(ui.Slot);
            if (ui.Mode == Mode.FlashMove) UpdateFlashMove(ui, pawn);
            Render(ui, pawn);
            // not mid-jump: the rings would jump with the eye right at the throw
            if ((pawn.Flags & (uint)PlayerFlags.FL_ONGROUND) != 0 && Server.TickCount % 16 == 0 && LiveEye(ui) is { } le)
            {
                Draw.FollowEye(ui.Slot, le);
                // crouching down or walking on changes what the rings should look like
                if (ui.AimMarker < 2 && ui.Marked is { } marked && Draw.Has(Own(ui, "marker")) && (Vector3.Distance(le, ui.MarkerEye) > ui.MarkerStep
                        || (pawn.EyeAngles.X > 60f && marked.FloorPoint is null && MathF.Abs(MathUtil.NormalizeYaw(pawn.EyeAngles.Y - ui.MarkerYaw)) > 8f)))
                    DrawMarkers(ui, marked, le);
            }
            if (ui.Shown.Count > 0 && Server.TickCount % 8 == 0) UpdateActive(ui, pawn);
            if (pawn.AbsOrigin is { } feet)
                ui.Clock.Tick(ui.Shown, feet.ToV3(), Server.CurrentTime, walking: !ui.MenuOpen && ui.Mode == Mode.None && pawn.ActualMoveType == MoveType_t.MOVETYPE_WALK);
            if (ui.Rush is not null && (ui.Mode != Mode.Rush || ui.MenuOpen)) EndRush(ui);
            bool aims = ui is { Mode: Mode.None, MenuOpen: false, Active: null, BigCrosshair: false, Shown.Count: > 0 } && !plugin.Searching;
            if (!aims && ui.ThrowAt is not null) { ui.ThrowAt = null; RemoveReadout(ui); }
            if (aims) UpdateThrowSign(ui, pawn);
            else if (ui.Mode == Mode.Rush) UpdateRush(ui, pawn);
            else if (ui.Mode == Mode.None && !ui.MenuOpen && ui.Active is { } active) UpdateReadout(ui, pawn, active);
            else RemoveReadout(ui);
        }
    }

    /// <summary>Dead: the menu and everything in front of their eyes go away, and nothing holds them where they died.</summary>
    private void Died(PlayerUi ui, CCSPlayerPawn? pawn)
    {
        ui.Hold?.Drop(pawn);
        ui.Hold = null;
        if (ui.Mode == Mode.FlashMove)
        {
            if (ui.FlashBackup is { } back) S.Target = back;
            ui.FlashBackup = null;
            ui.Mode = Mode.None;
            RedrawSetup();
        }
        if (ui.MenuOpen) CloseMenu(ui);
        RemovePanel(ui);
        RemoveReadout(ui);
        ui.ThrowAt = null;
    }

    // ================================================================ lead

    /// <summary>The player the host chose to lead (null: the host). Stays over map changes.</summary>
    private string? _chosen;
    private PlayerUi? _lead;

    /// <summary>The one player who may change the target, the throw areas and everything else that is shared.</summary>
    public PlayerUi? Leader => _lead;

    public bool Leads(PlayerUi ui) => ui == _lead;

    private List<PlayerUi> Here() => Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false, IsHLTV: false }).Select(p =>
    {
        var ui = For(p);
        if (ui.Address is null && p.IpAddress is { Length: > 0 } address) // not known in the first moment
            (ui.Address, ui.Host, ui.Key) = (address, UI.Lead.IsThisPc(address), UI.Lead.Key(p.SteamID, address, p.PlayerName));
        else if (ui.Key.Length == 0 && p.SteamID != 0) ui.Key = UI.Lead.Key(p.SteamID, null, p.PlayerName); // over Steam's relay there may never be one
        return ui;
    }).ToList();

    /// <summary>Follows joins, leaves and the host's choice. Whoever stops leading is taken out of what only the lead may do.</summary>
    private void UpdateLead()
    {
        var now = UI.Lead.Of(Here(), u => u.Key, u => u.Host, _chosen);
        if (now == _lead) return;
        var before = _lead;
        _lead = now;
        plugin.Logger.LogInformation("[UF lead] {Who}", now is null ? "nobody" : now.Host ? "the host" : "a player the host chose");
        foreach (var ui in _players.Values.Where(u => u != now && u.Player.IsValid)) StopShared(ui);
        if (now is not null && plugin.Searching && now.Mode == Mode.None) now.Mode = Mode.Searching; // a running search goes on
        foreach (var ui in _players.Values.Where(u => u.MenuOpen && u.Player.IsValid)) Refresh(ui);
        // nothing to say to a host who is alone
        if (now is not null && (_players.Count > 1 || !now.Host || before is { Host: false }))
            Server.PrintToChatAll($" {ChatColors.Green}UtilityFinder:{ChatColors.Default} {now.Player.PlayerName} leads now: target, throw areas, searches and map.");
    }

    private void StopShared(PlayerUi ui)
    {
        if (IsShared(ui.Mode))
        {
            if (ui.Mode == Mode.FlashMove && ui.FlashBackup is { } back) { S.Target = back; ui.FlashBackup = null; RedrawSetup(); }
            bool corners = EditsCorners(ui);
            ui.Mode = Mode.None;
            if (corners) RedrawSetup();
            if (!ui.MenuOpen) SetFrozen(ui, false);
        }
        if (ui.MenuOpen && ui.Path.Any(IsShared)) CloseMenu(ui);
        if (ui.LastPage is { } last && IsShared(last)) ui.LastPage = null;
    }

    private static bool IsShared(Mode m) => m is Mode.PingTarget or Mode.PingSize or Mode.PingSpawns or Mode.PingArea or Mode.EditPoints or Mode.FlashViews or Mode.FlashMove or Mode.TeamSpots or Mode.Searching or Mode.Naming;

    private bool IsShared(Func<PlayerUi, MenuPage> p) => IsWizard(p) || p == SavedPage || p == ChangeMapPage || p == SettingsPage;

    /// <summary>True for the lead; tells everyone else who it is.</summary>
    public bool MayChange(PlayerUi ui)
    {
        UpdateLead();
        if (Leads(ui)) return true;
        ui.Player.PrintToChat(_lead is { } l
            ? $" UtilityFinder: only {l.Player.PlayerName} can do that, they lead. {(ui.Host ? "You can change that in the menu: Who leads." : "The host can hand it over.")}"
            : " UtilityFinder: nobody leads right now, the host has to join or choose someone.");
        return false;
    }

    /// <summary>The host's choice.</summary>
    private void Choose(PlayerUi next)
    {
        _chosen = next.Host ? null : next.Key;
        UpdateLead();
    }

    /// <summary>"css_uf lead name", by the host in the game or from the server console. Returns the answer.</summary>
    public string ChooseByName(string name)
    {
        var here = Here();
        var names = string.Join(", ", here.Select(u => u.Player.PlayerName));
        if (name.Length == 0) return $"{_lead?.Player.PlayerName ?? "Nobody"} leads. To change it: css_uf lead <name>. On the server: {names}";
        var found = here.Where(u => u.Player.PlayerName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (found.Count == 0) found = here.Where(u => u.Player.PlayerName.Contains(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (found.Count != 1) return $"{(found.Count == 0 ? "Nobody" : "More than one player")} is called \"{name}\". On the server: {names}";
        Choose(found[0]);
        return $"{found[0].Player.PlayerName} leads.";
    }

    private MenuPage LeadPage(PlayerUi ui) => new("Who leads",
        "Only the lead can set the target and throw areas, search, change the map and settings, and save guides. Everyone picks their own lineups from the results.",
        Here().Select(u => new MenuItem(u.Player.PlayerName + (u.Host ? " (host)" : "") + (Leads(u) ? "  ✓" : ""), () => { if (ui.Host) Choose(u); },
            Leads(u) ? "Leads now." : u.Host ? "Take it back." : "Hand it over. You can take it back here at any time.")).ToList());

    private void HandleInput(PlayerUi ui, CCSPlayerPawn pawn)
    {
        ui.Hold?.Keep(ui.Player, pawn);
        var now = ui.Player.Buttons;
        var pressed = now & ~ui.Prev;
        var released = ui.Prev & ~now;
        ui.Prev = now;
        float t = Server.CurrentTime;

        // E: hold opens the menu, tap is an action in some modes.
        if ((pressed & PlayerButtons.Use) != 0) { ui.UseDownSince = t; ui.UseConsumed = false; }
        if ((now & PlayerButtons.Use) != 0 && ui.UseDownSince >= 0 && !ui.UseConsumed && !ui.MenuOpen &&
            t - ui.UseDownSince >= Cfg.HoldUseSeconds && ui.Mode != Mode.FlashMove)
        {
            ui.UseConsumed = true;
            CloseBuyMenu(ui, pawn); // in a buy zone, pressing E also opened the game's buy menu
            if (ui.Mode == Mode.PingTarget && S.Nade != NadeType.Flash) { ui.Mode = Mode.None; SizeTarget(ui); }
            else if (ui.Mode == Mode.Searching) OpenMenu(ui);
            else
            {
                // done with whatever the menu was closed for (viewpoints, corners, an area, a test): back where it was left
                bool corners = EditsCorners(ui);
                ui.Mode = Mode.None;
                if (corners) RedrawSetup();
                Resume(ui, MainPage);
            }
            return;
        }
        bool useTap = (released & PlayerButtons.Use) != 0 && !ui.UseConsumed;
        if ((released & PlayerButtons.Use) != 0) ui.UseDownSince = -1;

        if (ui.MenuOpen)
        {
            if (ui.Page is null) return;
            BlockWeapon(pawn); // mouse clicks drive the menu, so they must not fire or throw
            // a press moves one line; held, it goes on after 0.35 s, ten lines a second
            var move = pressed & (PlayerButtons.Forward | PlayerButtons.Back);
            if (move != 0) { ui.RepeatKey = move; ui.RepeatAt = t + 0.35f; }
            else if ((now & ui.RepeatKey) == 0) ui.RepeatKey = 0;
            else if (t >= ui.RepeatAt) { move = ui.RepeatKey; ui.RepeatAt = t + 0.1f; }
            if ((move & PlayerButtons.Forward) != 0) MenuInput(ui, MenuKey.Up);
            else if ((move & PlayerButtons.Back) != 0) MenuInput(ui, MenuKey.Down);
            if ((pressed & PlayerButtons.Attack) != 0) MenuInput(ui, MenuKey.Select);
            if ((pressed & PlayerButtons.Attack2) != 0) MenuInput(ui, MenuKey.Back);
            if ((pressed & PlayerButtons.Reload) != 0) CloseMenu(ui);
            return;
        }

        if (ui.Mode == Mode.EditPoints)
        {
            BlockWeapon(pawn); // right click deletes points: it must not also stab, scope or throw
            if (LiveEye(ui) is { } e && (ui.NumbersFrom is not { } from || Vector3.Distance(e, from) > 40f || NumberHidden(ui, e, from))) DrawEditNumbers();
        }
        if (ui.Mode == Mode.FlashViews) BlockWeapon(pawn); // right click deletes viewpoints
        switch (ui.Mode)
        {
            case Mode.FlashViews when useTap:
                AddFlashView(ui, pawn);
                break;
            case Mode.FlashViews when (pressed & PlayerButtons.Attack2) != 0:
                DeleteAimedView(ui, pawn);
                break;
            case Mode.FlashViews when (pressed & PlayerButtons.Reload) != 0 && ui.ViewsBefore.Count > 0:
                S.FlashViews = ui.ViewsBefore.Pop();
                SuggestFlashPoint();
                Changed();
                break;
            case Mode.TeamSpots when useTap:
                S.TeamSpots.Add(pawn.AbsOrigin!.ToV3());
                Changed($"Team spot {S.TeamSpots.Count} added.");
                break;
            case Mode.None when (pressed & PlayerButtons.Reload) != 0 && ui.Active is not null:
                NextMarkers(ui);
                break;
            case Mode.None when useTap && ui.Active is { } at && !pawn.InBuyZone: // in a buy zone E is the buy menu's
                ToggleExplain(ui, at);
                break;
            case Mode.None when useTap && ui.Active is null && ui.ThrowAt is { } far && ui.Shown.Contains(far):
                ThrowLineup(ui, far);
                ui.ThrowAt = LineupMatch.NextHere(ui.Shown, far, Number);
                if (pawn.InBuyZone) plugin.AddTimer(0.1f, () => { if (pawn.IsValid) CloseBuyMenu(ui, pawn); }); // the same key opened it
                break;
            case Mode.Rush when (pressed & PlayerButtons.Reload) != 0:
                RushAgain(ui);
                break;
            case Mode.Searching when (pressed & PlayerButtons.Reload) != 0:
                ui.ShowProgress = !ui.ShowProgress;
                break;
            case Mode.Naming when (pressed & PlayerButtons.Reload) != 0:
                ui.Mode = Mode.None;
                Resume(ui, WizardReview);
                break;
            case Mode.PingSize when (pressed & PlayerButtons.Reload) != 0 && ui.Sizes.Count > 0:
                S.Radius = ui.Sizes.Pop();
                Changed();
                break;
            case Mode.PingTarget when (pressed & PlayerButtons.Reload) != 0 && !ui.NewTarget:
                UndoTargetPoint(ui);
                break;
            case Mode.EditPoints when (pressed & PlayerButtons.Attack2) != 0:
                DeleteAimed(ui, pawn);
                break;
            case Mode.EditPoints when (pressed & PlayerButtons.Reload) != 0 && ui.Corners.Count > 0:
                if (ui.EditTarget) { S.TargetPoints = ui.Corners.Pop(); UpdateTargetMiddle(); }
                else if (ui.Editing is { } edited) edited.Corners = ui.Corners.Pop();
                Changed();
                break;
            case Mode.PingArea when (pressed & PlayerButtons.Reload) != 0:
                UndoCorner(ui);
                break;
            case Mode.FlashMove:
                if (useTap) { ui.Mode = Mode.None; ui.FlashBackup = null; SetFrozen(ui, false); Changed("Flash point placed."); Resume(ui, WizardFlash); }
                if ((pressed & PlayerButtons.Reload) != 0)
                {
                    S.Target = ui.FlashBackup; ui.FlashBackup = null; ui.Mode = Mode.None; SetFrozen(ui, false);
                    Changed("Flash point move cancelled."); Resume(ui, WizardFlash);
                }
                break;
        }
    }

    /// <summary>Where this player's game gets our pictures (asked once: the address doesn't change).</summary>
    private IconServer.Client? IconsOf(PlayerUi ui)
    {
        if (ui.IconsKnown) return ui.Icons;
        if (plugin.Icons is { WebChecked: false }) return null; // for a moment after the start
        ui.IconsKnown = true;
        return ui.Icons = plugin.Icons?.For(ui.Player.IpAddress);
    }

    private void Render(PlayerUi ui, CCSPlayerPawn pawn)
    {
        if (ui.MenuOpen && ui.Page is not null)
        {
            // the main menu shows live search progress: rebuild it about once a second (the panel doesn't flash)
            if (plugin.Searching && Server.TickCount % 64 == 0) Refresh(ui);
            ui.Player.PrintToCenterHtml(Html.RenderMenu(ui.Page, ui.Selected, icons: IconsOf(ui)));
            var item = ui.Page.Items.Count > 0 ? ui.Page.Items[Math.Clamp(ui.Selected, 0, ui.Page.Items.Count - 1)] : null;
            var text = ui.Page.Help + (item?.Help is { Length: > 0 } h ? "\n\n" + h : "");
            // the sign holds 500 bytes: what the selected line does matters more than the page's own text
            if (item?.Help is { Length: > 0 } only && System.Text.Encoding.UTF8.GetByteCount(text) > 470) text = only;
            if (text.Length > 0) UpdatePanel(ui, pawn, text); else RemovePanel(ui);
            return;
        }
        if (ui.Mode == Mode.Searching && ui.ShowProgress && plugin.Searching) UpdatePanel(ui, pawn, ProgressText());
        else RemovePanel(ui);
        UpdateHint(ui, pawn);
        if (ui.HintTitle.Length == 0) return;
        bool away = ui.BigCrosshair && ui.Mode != Mode.Searching;
        if (away && ui.HintAway) return;
        // a last time, with the same text (another one would flash white) and the shortest life, then no more
        var hint = Html.RenderHint(ui.HintTitle, ui.HintBody, ui.HintIcons, IconsOf(ui));
        if (away) ui.Player.PrintToCenterHtml(hint, 1); else ui.Player.PrintToCenterHtml(hint);
        ui.HintAway = away;
    }

    /// <summary>A grenade is held ready to throw (a mouse button is down).</summary>
    private static bool HoldsPin(CCSPlayerPawn pawn)
        => pawn.WeaponServices?.ActiveWeapon.Value is { IsValid: true } w
           && w.DesignerName is "weapon_smokegrenade" or "weapon_flashbang" or "weapon_hegrenade" or "weapon_molotov" or "weapon_incgrenade"
           && new CBaseCSGrenade(w.Handle).PinPulled;

    private void UpdateHint(PlayerUi ui, CCSPlayerPawn pawn)
    {
        var nade = S.Nade.Label().ToLowerInvariant();
        ui.HintIcons = ui.Mode == Mode.None && ui.Active is { } on ? LineupText.Icons(on, F.Nade, F.Side) : null;
        (ui.HintTitle, ui.HintBody) = ui.Mode switch
        {
            Mode.PingTarget when ui.NewTarget || !S.HasTarget => ("Mark the target",
                $"Ping (middle mouse) where the {nade} should land,\nor throw a {nade} there. More pings draw a line or an area."),
            Mode.PingTarget when S.TargetPoints.Count < 2 => ("Target: one point",
                "Ping again to draw a line from here.\nHold E = done, set its size · R = undo"),
            Mode.PingTarget => ($"Target: line with {S.TargetPoints.Count} points",
                (S.TargetPoints.Count < 3 ? "Keep pinging to go around an area." : "Ping the first point again to make it an area.") +
                "\nHold E = done · R = undo last point"),
            Mode.PingArea => ($"Throw area {(CurrentArea() is null ? S.Areas.Count + 1 : S.Areas.Count)} — {CurrentArea()?.Corners.Count ?? 0} corners",
                "Ping the corners of a spot you'd throw from,\nthe first one again to close it. R = undo corner." + (_spawns.Count > 0 ? "\n*Ping a spawn* to throw from that instead." : "")),
            Mode.PingSpawns => ($"Spawns to throw from: {S.Spawns.Count}",
                "*Ping* a spawn marker = choose it, again = take it out\nHold E = done"),
            Mode.RushPick => (ui.RushPicksThrower ? "Thrower's spawn" : "Your spawn", $"*Ping* a {(ui.RushPicksThrower ? $"{F.Side} " : "")}spawn marker.\nHold E = back"),
            Mode.Rush => RushHint(ui),
            Mode.PingSize => ($"{SizeName()}: {CurrentRadius():0} u",
                "*Ping* where its edge should be\nHold E = done · R = undo"),
            Mode.EditPoints => ($"{EditName(ui)}: edit points",
                "*Ping* = add a point (into the nearest side)\n*Right click* = delete the point you aim at" +
                (EditedPoints(ui)?.Count <= MinPoints(ui) ? $"\n*It needs {MinPoints(ui)} points.*" : "") + "\nHold E = done · R = undo"),
            Mode.Naming => ("Name this setup", $"Now: {S.Name}\nOpen the chat (Y), type the name, press Enter.\nR = leave it as it is"),
            Mode.PingTest => ("Test utility", $"Ping a spot: a {nade} pops right there."),
            Mode.FlashViews => ($"Enemy viewpoints: {S.FlashViews.Count}",
                "Stand where an enemy holds, aim where they look:\n*Tap E* = add a viewpoint\n*Right click* = delete the one you aim at\nHold E = done · R = undo"),
            Mode.FlashMove => ("Move the flash point",
                "Aim to move it · W/S farther/closer · Space/Ctrl up/down\nE = done · R = cancel"),
            Mode.TeamSpots => ($"Your team's spots: {S.TeamSpots.Count}", "Stand where a teammate would be and tap E."),
            Mode.None when ui.Active is { } r => ($"#{Number(r)} {r.Tech.Label()}", LineupText.Hint(r) +
                "\n" + LineupText.Keys(pawn.InBuyZone, ui.Explained == r, ui.AimMarker)),
            Mode.Searching => ("Searching", SearchProgress(ui)),
            Mode.None when ui.LastPage is { } lp && IsWizard(lp) => ("Setup paused", "Your setup waits at the step you left."),
            _ => ("", ""),
        };
    }

    /// <summary>
    /// Search progress for the center hint: only whether it calculates or throws, and the step (a handful of changes per search), never the counters.
    /// CS2 replays the hint box's fade-in each time its text changes, so changing text keeps the box stuck white.
    /// The live counters are in the menu (hold E).
    /// </summary>
    private string SearchProgress(PlayerUi ui)
    {
        var phase = plugin.Searcher?.Status.Hint ?? "";
        if (phase != ui.SearchHint) ui.SearchHint = phase;
        return ui.SearchHint + $"\n*R* = {(ui.ShowProgress ? "hide" : "show")} the numbers";
    }

    private string _progress = "";
    private float _progressAt = -1;

    /// <summary>The live numbers of the running search, new twice a second.</summary>
    private string ProgressText()
    {
        if (Server.CurrentTime is var now && MathF.Abs(now - _progressAt) < 0.5f && _progress.Length > 0) return _progress;
        _progressAt = now;
        return _progress = $"SEARCHING  ·  {plugin.SearchSeconds:0} s\n{plugin.Searcher?.Status.Full}";
    }


    private bool IsWizard(Func<PlayerUi, MenuPage> p)
        => p == WizardType || p == WizardSide || p == WizardTarget || p == WizardFlash || p == WizardAreas || p == WizardReview;

    private bool Resumable(Func<PlayerUi, MenuPage> p) => IsWizard(p) || p == ResultDetail || p == ResultsPage || p == RushPage;

    /// <summary>One menu action, from keys/mouse or from a bound console command ("css_uf up|down|select|back").</summary>
    public void MenuInput(PlayerUi ui, MenuKey key)
    {
        if (!ui.MenuOpen || ui.Page is null)
        {
            if (key == MenuKey.Select) OpenMenu(ui);
            return;
        }
        int n = ui.Page.Items.Count;
        switch (key)
        {
            case MenuKey.Up when n > 0: ui.Selected = Html.Up(ui.Page.Items, ui.Selected); ui.DeleteSetup = null; break;
            case MenuKey.Down when n > 0: ui.Selected = (ui.Selected + 1) % n; ui.DeleteSetup = null; break;
            case MenuKey.Select when n > 0:
                ui.Page.Items[Math.Clamp(ui.Selected, 0, n - 1)].OnSelect?.Invoke();
                if (ui.MenuOpen) Refresh(ui);
                break;
            case MenuKey.Back: Back(ui); break;
        }
    }

    /// <summary>
    /// The game opens its buy menu on E in a buy zone; holding E opens ours, so close the game's. There is no server
    /// command for that: the game closes the buy menu when you leave the buy zone, so the pawn is out of it for a
    /// moment (the zone puts it back on the next tick). If the client still reports the menu open, try its toggle.
    /// </summary>
    private void CloseBuyMenu(PlayerUi ui, CCSPlayerPawn pawn)
    {
        if (!pawn.IsBuyMenuOpen) return;
        plugin.Logger.LogInformation("[UF buymenu] open when the menu opened; closing it");
        pawn.InBuyZone = false;
        Utilities.SetStateChanged(pawn, "CCSPlayerPawn", "m_bInBuyZone");
        plugin.AddTimer(0.3f, () =>
        {
            if (!pawn.IsValid) return;
            if (!pawn.IsBuyMenuOpen) { plugin.Logger.LogInformation("[UF buymenu] closed by leaving the buy zone for a tick"); return; }
            ui.Player.ExecuteClientCommand("buymenu");
            plugin.AddTimer(0.3f, () =>
            {
                if (pawn.IsValid)
                    plugin.Logger.LogInformation("[UF buymenu] {State} after the buymenu toggle", pawn.IsBuyMenuOpen ? "still open" : "closed");
            });
        });
    }

    /// <summary>Keeps the held weapon from firing or throwing while the menu uses the mouse buttons.</summary>
    private static void BlockWeapon(CCSPlayerPawn pawn)
    {
        var w = pawn.WeaponServices?.ActiveWeapon.Value;
        if (w is null || !w.IsValid) return;
        int until = Server.TickCount + 8;
        if (w.NextPrimaryAttackTick < until)
        {
            w.NextPrimaryAttackTick = until;
            Utilities.SetStateChanged(w, "CBasePlayerWeapon", "m_nNextPrimaryAttackTick");
        }
        if (w.NextSecondaryAttackTick < until)
        {
            w.NextSecondaryAttackTick = until;
            Utilities.SetStateChanged(w, "CBasePlayerWeapon", "m_nNextSecondaryAttackTick");
        }
    }

    // ================================================================ panel (in-world explanation text)

    private void UpdatePanel(PlayerUi ui, CCSPlayerPawn pawn, string full)
    {
        if (full != ui.PanelSource)
        {
            ui.PanelSource = full;
            (ui.PanelFitted, ui.PanelScale) = Html.FitPanel(full);
        }
        var text = ui.PanelFitted;
        float perPx = Cfg.PanelDistance * Cfg.PanelTextScale * ui.PanelScale / PanelFont;
        var eye = pawn.AbsOrigin!.ToV3() + new Vector3(0, 0, pawn.ViewOffset.Z);
        float pitch = pawn.EyeAngles.X, yaw = pawn.EyeAngles.Y;
        var fwd = MathUtil.Forward(pitch, yaw);
        var up = MathUtil.Forward(pitch - 90f, yaw);
        // Close to the eye and rendered from a large font scaled down, so it stays sharp and readable.
        var pos = eye + fwd * Cfg.PanelDistance + up * (Cfg.PanelDistance * 0.16f);
        var ang = new QAngle(0, yaw + 270f, 90f - pitch);

        if (ui.Panel is null || !ui.Panel.IsValid)
        {
            RemovePanel(ui);
            ui.Panel = Make(0f);
            ui.PanelBack = [.. PanelBehind.Select(Make)];
            ui.PanelText = text;
            return;
        }
        Place(ui.Panel, 0f);
        for (int i = 0; i < ui.PanelBack.Length; i++) Place(ui.PanelBack[i], PanelBehind[i]);
        if (text == ui.PanelText) return;
        ui.PanelText = text;
        foreach (var t in ui.PanelBack.Prepend(ui.Panel))
        {
            if (t is not { IsValid: true }) continue;
            Draw.SetText(t, text);
            if (t.WorldUnitsPerPx == perPx) continue;
            t.WorldUnitsPerPx = perPx;
            Utilities.SetStateChanged(t, "CPointWorldText", "m_flWorldUnitsPerPx");
        }

        void Place(CPointWorldText? t, float behind)
        {
            if (t is { IsValid: true }) t.Teleport((pos + fwd * behind).ToVector(), ang, new Vector(0, 0, 0));
        }

        CPointWorldText? Make(float behind)
        {
            var t = Utilities.CreateEntityByName<CPointWorldText>("point_worldtext");
            if (t is null) return null;
            Draw.Own(ui.Slot, t);
            t.MessageText = Draw.Fit(text);
            t.Enabled = true;
            t.FontSize = PanelFont;
            t.FontName = "Arial";
            t.Fullbright = true;
            t.Color = behind == 0f ? Color.White : Color.FromArgb(255, 8, 10, 40); // the copies' letters are covered
            t.WorldUnitsPerPx = perPx;
            t.DrawBackground = true;
            t.BackgroundBorderWidth = 1.5f;
            t.BackgroundBorderHeight = 1f;
            t.JustifyHorizontal = PointWorldTextJustifyHorizontal_t.POINT_WORLD_TEXT_JUSTIFY_HORIZONTAL_CENTER;
            t.JustifyVertical = PointWorldTextJustifyVertical_t.POINT_WORLD_TEXT_JUSTIFY_VERTICAL_BOTTOM;
            t.ReorientMode = PointWorldTextReorientMode_t.POINT_WORLD_TEXT_REORIENT_NONE;
            Place(t, behind);
            t.DispatchSpawn();
            return t;
        }
    }

    /// <summary>Letters are drawn this large and shown smaller: sharper edges.</summary>
    private const float PanelFont = 96f;

    /// <summary>
    /// How far behind the text its copies stand. The text's own background is grey and lets a third of the world through: with two copies of the text behind it, 4% is
    /// left. (Materials of our own are not worth it: a client that has to draw one it wasn't told about at map load shuts down.)
    /// </summary>
    private static readonly float[] PanelBehind = [0.06f, 0.12f];

    // ================================================================ live readout at a shown lineup

    /// <summary>Does this landing count for a lineup: in the target, or, if that was changed since the search, where it lands.</summary>
    private Func<Vector3, bool> LandsFor(LineupResult r)
    {
        var lands = r.Detonation.V3();
        if (Shape(F) is { } goal && goal.Contains(lands)) return goal.Contains;
        float room = RadiusOf(F);
        return p => Vector3.Distance(p, lands) <= room;
    }

    /// <summary>
    /// Above the crosshair: would the throw land if the player threw now. The throw is simulated from where they stand and
    /// aim, with small variations of both (<see cref="ThrowCheck"/>), each time they moved; off the game's thread.
    /// In-world text, not the center hint: the hint box flashes white when its text changes this often.
    /// </summary>
    private void UpdateReadout(PlayerUi ui, CCSPlayerPawn pawn, LineupResult r)
    {
        var feet = pawn.AbsOrigin!.ToV3();
        float pitch = pawn.EyeAngles.X, yaw = pawn.EyeAngles.Y;
        bool onGround = (pawn.Flags & (uint)PlayerFlags.FL_ONGROUND) != 0;
        if (!ui.ToldClock && ClockIsCoarse && r.Tech.Jumps())
        {
            ui.ToldClock = true;
            ui.Player.PrintToChat($" {ChatColors.Green}UtilityFinder:{ChatColors.Default} this map has been running for {Server.CurrentTime / 3600f:0.0} h. That makes jumpthrows vary. {ChatColors.Gold}Menu > Reload the map{ChatColors.Default} makes them steady again.");
        }
        if (onGround) ui.Stood = (feet, Server.TickCount);
        // in the jump of a jumpthrow the aim still counts, until the release: go on with the place it started from
        bool jumping = !onGround && r.Tech.Jumps() && r.RunStart is null && ui.Stood is { } st && Server.TickCount - st.Tick < 32;
        if (jumping) feet = ui.Stood!.Value.Feet;
        if ((onGround || jumping) && Server.TickCount % 4 == 0 && plugin.MapStore.Bvh is { } bvh)
        {
            bool lookingDown = pitch > 60f; // no lineup aims this far down: the player is checking the spot
            var aim = AimPointOf(r);
            var aimEye = feet + new Vector3(0, 0, r.FullEyeHeight - Lowered(ui, feet)); // the camera, not the feet plus 64
            // looking down: is the spot good, with the crosshair on the marked point from here
            var (p, y) = lookingDown ? MathUtil.Angles(aim - aimEye) : (pitch, yaw);

            if (!ui.Checking && !(ui.CheckedFor is { } c && c.R == r && Vector3.Distance(c.Feet, feet) < 0.03f &&
                                  MathF.Abs(c.Pitch - p) < 0.01f && MathF.Abs(MathUtil.NormalizeYaw(c.Yaw - y)) < 0.01f))
            {
                ui.Checking = true;
                // still in the corner: what counts is whether it lands after the step from here
                // already running: whether it lands when they jump on the line
                var from = LineupMatch.BeforeStep(r, feet) ? ThrowCheck.AfterStep(r, feet, y, plugin.MapStore.PlayerBvh) : LineupMatch.RunFrom(r, feet) ?? feet;
                var spec = ThrowCheck.From(r, from, p, y, plugin.MapStore.PlayerBvh);
                var lands = LandsFor(r);
                var (nade, model) = (F.Nade, plugin.Model);
                float clock = ThrowModel.ClockStep(Server.CurrentTime);
                var solid = plugin.MapStore.PlayerBvh;
                _ = Task.Run(() => ThrowCheck.Run(bvh, model, nade, spec, lands, r.RunStart is null ? 0f : 4f, clock) with { Wall = ThrowCheck.RunBlocked(r, from, y, solid) })
                    .ContinueWith(t => Server.NextFrame(() =>
                    {
                        ui.Checking = false;
                        if (t.IsFaulted) return;
                        ui.Check = t.Result;
                        ui.CheckedFor = (r, feet, p, y);
                    }));
            }
            if (ui.CheckedFor?.R == r)
            {
                bool crouched = IsCrouched(ui, pawn); // also on the way up: the throw needs the full height
                bool before = LineupMatch.BeforeStep(r, feet), stepping = r.StepFrom is not null && !before;
                var running = LineupMatch.RunFrom(r, feet);
                float posOff = MathUtil.Horizontal((running ?? feet) - (stepping || running is not null ? r.StepEnd.V3() : LineupMatch.Stand(r)));
                // after the step the marked point has moved in the view; the aim itself must not have
                float aimOff = stepping || running is not null ? MathUtil.AngleBetween(MathUtil.Forward(pitch, yaw), MathUtil.Forward(r.Pitch, r.Yaw)) : AimCheck.Off(aimEye, pitch, yaw, aim);
                var v = ui.Check.Verdict;
                string say = lookingDown
                    ? v switch { ThrowCheck.Verdict.Lands => "Spot: GOOD", ThrowCheck.Verdict.Risky => "Spot: RISKY", _ => "Spot: MOVE" }
                    : v switch
                    {
                        ThrowCheck.Verdict.Lands => "LANDS",
                        ThrowCheck.Verdict.Risky => $"RISKY: {ui.Check.Landed} of {ui.Check.Of} land",
                        _ => "MISSES",
                    };
                string first = lookingDown ? ""
                    : ui.Check.Wall ? " · A WALL STOPS THE RUN"
                    : before ? $" · after the step {(r.StepLeft > 0 ? "left" : "right")}"
                    : r.Tech.Crouched() && !crouched ? " · CROUCH first"
                    : r.StandUpToThrow && crouched && v != ThrowCheck.Verdict.Misses ? " · STAND UP, then throw"
                    : r.ReleaseDist is not null && v != ThrowCheck.Verdict.Misses ? $" if you {(r.Tech.Jumps() ? "jump" : "let go")} ON THE LINE" // the aim and the spot are all that is checked here
                    : "";
                ui.ReadoutText = $"#{Number(r)} {say}{first}\n" +
                                 (lookingDown ? $"{posOff:0.0} u from the mark" : $"aim {aimOff:0.00}° · {(running is null ? $"spot {posOff:0.0} u from the marks" : $"{posOff:0.0} u beside the run")}");
                ui.ReadoutVerdict = v;
            }
            else ui.ReadoutText = "";
        }
        ShowReadout(ui, pawn, ui.ReadoutVerdict switch
        {
            ThrowCheck.Verdict.Lands => Color.FromArgb(255, 120, 255, 150),
            ThrowCheck.Verdict.Risky => Color.FromArgb(255, 255, 210, 90),
            _ => Color.FromArgb(255, 255, 130, 110),
        });
    }

    /// <summary>
    /// Away from the spots: the crosshair on one of them (also through walls) puts a sign over it, and a tap on E throws
    /// that lineup from there. The sign hangs on the line to the spot but close to the eye, so no wall hides it.
    /// </summary>
    private void UpdateThrowSign(PlayerUi ui, CCSPlayerPawn pawn)
    {
        if (LiveEye(ui) is not { } eye) return;
        if (Server.TickCount % 4 == 0) ui.ThrowAt = LineupMatch.AimedAt(ui.Shown, eye, MathUtil.Forward(pawn.EyeAngles.X, pawn.EyeAngles.Y), Number, ui.ThrowAt, ui.Picked);
        if (ui.ThrowAt is not { } r || !ui.Shown.Contains(r)) { ui.ThrowAt = null; RemoveReadout(ui); return; }
        ui.ReadoutText = LineupText.ThrowSign(LineupMatch.Here(ui.Shown, r, Number), r, Number);
        ShowReadout(ui, pawn, Draw.Aim, Vector3.Normalize(LineupMatch.Sign(r) - eye));
    }

    /// <summary>Puts the live text above the player's crosshair, or above what is in that direction.</summary>
    private void ShowReadout(PlayerUi ui, CCSPlayerPawn pawn, Color color, Vector3? toward = null)
    {
        if (ui.ReadoutText.Length == 0) { RemoveReadout(ui); return; }

        float pitch = pawn.EyeAngles.X, yaw = pawn.EyeAngles.Y;
        var eye = pawn.AbsOrigin!.ToV3() + new Vector3(0, 0, pawn.ViewOffset.Z);
        var fwd = MathUtil.Forward(pitch, yaw);
        var up = MathUtil.Forward(pitch - 90f, yaw);
        float dist = Cfg.PanelDistance;
        var pos = toward is { } there ? eye + there * dist + up * (dist * 0.03f) : eye + fwd * dist + up * (dist * 0.09f); // above the crosshair and its ring; the hint box is below
        if (ui.BigCrosshair) pos += new Vector3(MathF.Sin(yaw * MathUtil.Deg), -MathF.Cos(yaw * MathUtil.Deg), 0) * (dist * 0.36f); // right of its upright line
        var ang = new QAngle(0, yaw + 270f, 90f - pitch);
        if (ui.Readout is null || !ui.Readout.IsValid)
        {
            var t = Utilities.CreateEntityByName<CPointWorldText>("point_worldtext");
            if (t is null) return;
            t.MessageText = Draw.Fit(ui.ReadoutText);
            t.Enabled = true;
            t.FontSize = 72;
            t.FontName = "Arial";
            t.Fullbright = true;
            t.Color = color;
            t.WorldUnitsPerPx = dist * Cfg.PanelTextScale * 0.7f / 72f;
            t.DrawBackground = true;
            t.BackgroundBorderWidth = 1f;
            t.BackgroundBorderHeight = 0.5f;
            t.JustifyHorizontal = PointWorldTextJustifyHorizontal_t.POINT_WORLD_TEXT_JUSTIFY_HORIZONTAL_CENTER;
            t.JustifyVertical = PointWorldTextJustifyVertical_t.POINT_WORLD_TEXT_JUSTIFY_VERTICAL_BOTTOM;
            t.ReorientMode = PointWorldTextReorientMode_t.POINT_WORLD_TEXT_REORIENT_NONE;
            t.Teleport(pos.ToVector(), ang, new Vector(0, 0, 0));
            t.DispatchSpawn();
            ui.Readout = t;
            Draw.Own(ui.Slot, t);
            return;
        }
        ui.Readout.Teleport(pos.ToVector(), ang, new Vector(0, 0, 0));
        if (ui.Readout.MessageText != Draw.Fit(ui.ReadoutText)) Draw.SetText(ui.Readout, ui.ReadoutText);
        if (ui.Readout.Color != color)
        {
            ui.Readout.Color = color;
            Utilities.SetStateChanged(ui.Readout, "CPointWorldText", "m_Color");
        }
    }

    private void RemoveReadout(PlayerUi ui)
    {
        if (ui.Readout is null) return;
        if (ui.Readout.IsValid) { Draw.Disown(ui.Slot, ui.Readout); ui.Readout.Remove(); }
        ui.Readout = null;
        ui.ReadoutText = "";
        ui.CheckedFor = null; // no longer shown: a throw made now isn't one it spoke about
    }

    private void RemovePanel(PlayerUi ui)
    {
        foreach (var t in ui.PanelBack.Prepend(ui.Panel))
            if (t is { IsValid: true }) { Draw.Disown(ui.Slot, t); t.Remove(); }
        ui.Panel = null;
        ui.PanelBack = [];
        ui.PanelText = "";
    }

    // ================================================================ menu plumbing

    public void OpenMenu(PlayerUi ui) => OpenMenuAt(ui, MainPage);

    public void OpenResults(PlayerUi ui)
    {
        ui.Path.Close(0, keep: false); // from here back is the main menu, not the step that started the search
        OpenMenuAt(ui, ResultsPage);
    }

    /// <summary>Opens the menu on a page. Back goes the way the player came, also when the menu was closed in between (to ping, to walk).</summary>
    /// <param name="resume">Select the line they left it on.</param>
    public void OpenMenuAt(PlayerUi ui, Func<PlayerUi, MenuPage> page, bool resume = false)
    {
        if (IsShared(page) && !MayChange(ui)) { CloseMenu(ui); ui.LastPage = null; return; }
        bool lead = Leads(ui);
        int? before = ui.Path.Open(page, MainPage, p => lead || !IsShared(p));
        Show(ui, resume ? before : null);
    }

    /// <summary>
    /// Back to the page the menu was left on (to ping, to edit, to type a name), on the line it was left on, with the way
    /// there for Back; a page it can't be left on (the main menu) leaves none, then the fallback.
    /// </summary>
    private void Resume(PlayerUi ui, Func<PlayerUi, MenuPage> fallback) => OpenMenuAt(ui, ui.LastPage ?? fallback, resume: true);

    private void Push(PlayerUi ui, Func<PlayerUi, MenuPage> page)
    {
        if (IsShared(page) && !MayChange(ui)) { CloseMenu(ui); ui.LastPage = null; return; }
        ui.Path.Push(page, ui.Selected, again: page == WizardReview); // the guided steps end there: changing one is a round trip
        Show(ui, null);
    }

    /// <summary>Puts the page on top of the path on the screen.</summary>
    private void Show(PlayerUi ui, int? selected)
    {
        ui.MenuOpen = true;
        ui.RepeatKey = 0;
        SetFrozen(ui, true);
        ui.Selected = 0;
        Refresh(ui);
        ui.Selected = Math.Clamp(selected ?? ui.Page!.Start, 0, Math.Max(0, ui.Page!.Items.Count - 1));
        ShowTipOnce(ui, ui.Page!.Title.Split(':')[0]);
    }

    private void Refresh(PlayerUi ui)
    {
        if (ui.Path.Top is not { } top) { CloseMenu(ui); return; }
        ui.Page = top(ui);
        ui.Selected = Math.Clamp(ui.Selected, 0, Math.Max(0, ui.Page.Items.Count - 1));
    }

    private void Back(PlayerUi ui)
    {
        if (ui.Path.Count <= 1) { CloseMenu(ui); return; }
        ui.Selected = ui.Path.Pop();
        Refresh(ui);
    }

    public void CloseMenu(PlayerUi ui)
    {
        // closing on a guided step or a result: holding E comes back to it; closing on the main menu forgets it
        if (ui.MenuOpen && ui.Path.Top is { } top)
        {
            ui.LastPage = Resumable(top) ? top : null;
            ui.Path.Close(ui.Selected, keep: ui.LastPage is not null);
        }
        ui.MenuOpen = false;
        ui.Page = null;
        RemovePanel(ui);
        if (ui.Mode != Mode.FlashMove) SetFrozen(ui, false);
    }

    /// <summary>Close the menu and switch to a hands-on mode (ping, throw, walk around).</summary>
    public void Do(PlayerUi ui, Mode mode)
    {
        if (ui is { Mode: Mode.FlashMove, FlashBackup: { } back }) { S.Target = back; ui.FlashBackup = null; } // by a command, half-way
        ui.Mode = mode;
        CloseMenu(ui);
    }

    private void SetFrozen(PlayerUi ui, bool frozen)
    {
        var pawn = ui.Player.PlayerPawn.Value;
        if (pawn is null || !pawn.IsValid || ui.Hold is not null == frozen) return;
        if (frozen) { ui.Hold = MoveHold.Start(ui.Player, pawn); return; }
        ui.Hold!.End(ui.Player, pawn);
        ui.Hold = null;
    }

    /// <summary>Nobody stays stuck in place when the plugin is reloaded with a menu open.</summary>
    public void LetGo()
    {
        foreach (var ui in _players.Values) if (ui.Player.IsValid) SetFrozen(ui, false);
    }

    private void ShowTipOnce(PlayerUi ui, string key)
    {
        if (!Cfg.ShowTips || !Tips.TryGetValue(key, out var tip) || !plugin.Session.TipsShown.Add(key)) return;
        ui.Player.PrintToChat($" {ChatColors.Gold}Tip:{ChatColors.Default} {tip}");
        plugin.SaveSession();
    }

    private static readonly Dictionary<string, string> Tips = new()
    {
        ["Main menu"] = "Hold E anywhere to open this menu. Your movement is frozen while it's open.",
        ["Results"] = "Each lineup folds out: show or hide it, go to its spot, more about it. Show as many as you like. Walk to a green sign and UtilityFinder follows the one you stand at. There: tap E for the explanation, R for the markers. From farther away: aim at a spot and tap E, and its grenade is thrown.",
    };

    /// <summary>Names the setups after their places (once the map's are known).</summary>
    public void NameSetups()
    {
        if (plugin.MapStore.Places is { } places) SetupName.Refresh(plugin.Session, places.At);
    }

    private void Changed(string? chat = null)
    {
        NameSetups();
        plugin.SaveSession();
        RedrawSetup();
        if (chat is not null) Server.PrintToChatAll($" {ChatColors.Green}UtilityFinder:{ChatColors.Default} {chat}");
    }

    // ================================================================ pages

    private MenuPage MainPage(PlayerUi ui)
    {
        var items = new List<MenuItem>();
        bool lead = Leads(ui), searching = plugin.Searching;
        if (plugin.Session.Results.Count > 0 && !searching)
            items.Add(new($"Results ({plugin.Session.Results.Count})", () => Push(ui, ResultsPage), "Browse the ranked lineups of the last search."));
        if (lead && (S.HasTarget || S.Areas.Count > 0 || S.Spawns.Count > 0))
            items.Add(new($"Continue: {S.Name}", () => Push(ui, ui.LastPage is { } lp && IsWizard(lp) ? lp : WizardReview),
                "Back to the step you were on."));
        if (lead) items.Add(new("New lineup search (guided)", () => { NewSearch(); ui.LastPage = null; Push(ui, WizardType); },
            "Step by step: pick the nade, mark where it should land and where you'd throw from, then let UtilityFinder find and rank throws. " +
            "The current setup is kept under Saved setups."));
        if (lead && plugin.Session.Saved.Count > 0)
            items.Add(new($"Saved setups ({plugin.Session.Saved.Count})", () => Push(ui, SavedPage), "Load a setup you saved earlier on this map."));
        if (lead && ClockIsCoarse)
            items.Add(new($"Reload the map: *steadier jumpthrows*", () => GoToMap(ui, plugin.Session.Map),
                $"The map has been running for {Server.CurrentTime / 3600f:0.0} hours. The longer it runs, the more jumpthrows vary, even with the same spot and aim. Reloading takes a few seconds; setups and results stay."));
        if (lead) items.Add(new("Change map", () => Push(ui, ChangeMapPage),
            "Switch the server to another map. Your setups and results are saved per map and come back when you return."));
        items.Add(lead ? new("Settings", () => Push(ui, SettingsPage), "Ranking weights, guide gap, techniques, tips.") : new("Settings", () => Push(ui, OwnSettingsPage), "Guide gap."));
        if (ui.Host && (_players.Count > 1 || !lead))
            items.Add(new($"Who leads: {_lead?.Player.PlayerName ?? "nobody"}", () => Push(ui, LeadPage),
                "One player sets the target and the throw areas and starts searches: you, or a friend you choose."));
        items.Add(new("Help / how it works", () => Push(ui, HelpPage), "Short explanations of every part of UtilityFinder."));
        if (ui.Mode != Mode.None || (lead && searching))
            items.Add(new($"Stop: {ModeName(searching && lead ? Mode.Searching : ui.Mode)}", () =>
            {
                if (plugin.Searching && Leads(ui)) plugin.CancelSearch();
                ui.Mode = Mode.None;
                RedrawSetup();
                Refresh(ui);
            }, "Leave the current ping/throw mode."));
        items.Add(new("Close", () => CloseMenu(ui)));
        var head = searching
            ? $"SEARCHING  ·  {plugin.SearchSeconds:0} s\n{plugin.Searcher?.Status.Full}"
            : $"Map {plugin.Session.Map}. {plugin.MapStore.Status}" + (lead ? "" : _lead is { } l
                ? $"\n{l.Player.PlayerName} leads: they set the target and search. You pick your own lineups from the results."
                : "\nNobody leads: the host has to join or choose someone.");
        return new MenuPage("Main menu", head, items);
    }

    public static readonly string[] Maps =
    [
        "de_mirage", "de_inferno", "de_nuke", "de_ancient", "de_anubis", "de_dust2",
        "de_train", "de_overpass", "de_vertigo", "de_cache",
    ];

    private MenuPage ChangeMapPage(PlayerUi ui)
    {
        var items = Maps.Select(m => new MenuItem(m == plugin.Session.Map ? $"{m}  (current: reload)" : m, () => GoToMap(ui, m),
            $"Loads {m}. Takes a few seconds; everyone on the server moves with you.")).ToList();
        return new MenuPage("Change map", "Pick a map. Your saved setups stay with each map.", items);
    }

    private void GoToMap(PlayerUi ui, string m)
    {
        if (plugin.Searching) plugin.CancelSearch();
        plugin.SaveSession();
        CloseMenu(ui);
        Server.PrintToChatAll($" {ChatColors.Green}UtilityFinder:{ChatColors.Default} {(m == plugin.Session.Map ? "reloading" : "changing map to")} {m}…");
        Server.NextFrame(() => Server.ExecuteCommand($"changelevel {m}"));
    }

    /// <summary>The map has been running for over 68 minutes: jumpthrows vary by 0.5 u/s and more (<see cref="ThrowModel.ClockStep"/>).</summary>
    private static bool ClockIsCoarse => Server.CurrentTime >= 4096f;

    private static string ModeName(Mode m) => m switch
    {
        Mode.PingTarget => "marking target",
        Mode.PingArea => "drawing areas",
        Mode.EditPoints => "editing points",
        Mode.PingSize => "setting the target size",
        Mode.PingSpawns => "choosing spawns",
        Mode.PingTest => "test utility",
        Mode.Rush => "rush test",
        Mode.RushPick => "choosing a spawn",
        Mode.FlashViews => "editing viewpoints",
        Mode.TeamSpots => "adding team spots",
        Mode.Searching => "search",
        Mode.Naming => "naming the setup",
        _ => m.ToString(),
    };

    private void NewSearch()
    {
        // keep the setup being replaced (a new search used to drop it)
        if (S.HasTarget || S.HasPlaces)
            plugin.Session.KeepCurrent();
        plugin.Session.Current = new SearchSetup { Nade = S.Nade, Side = S.Side };
        Changed();
    }

    private MenuPage WizardType(PlayerUi ui)
    {
        MenuItem Pick(NadeType n, string help) => new(n.Label() + (S.Nade == n ? "  ✓" : ""), () =>
        {
            S.SetNade(n);
            S.Radius = plugin.EnsureSearcher().DefaultRadius(n);
            Changed();
            Push(ui, WizardSide);
        }, help);
        return new MenuPage("Step 1/4 · Which utility?", "Pick the grenade you want lineups for.",
        [
            Pick(NadeType.Smoke, "Smokes count as on time when they're fully up before your team can be seen through the spot."),
            Pick(NadeType.Flash, "Flashes are placed in mid-air in front of where enemies look. You mark the enemy viewpoints."),
            Pick(NadeType.HE, "HE grenades should explode right when enemies arrive at the spot. Rings around it show the damage."),
            Pick(NadeType.Molly, "You mark where players stand who must burn; lineups whose fire surely reaches them come first, tested with real fires. T: molotov, CT: incendiary (it spreads less)."),
        ]);
    }

    private MenuPage WizardSide(PlayerUi ui)
    {
        MenuItem Pick(Side side, string label) => new(label + (S.Side == side ? "  ✓" : ""), () =>
        {
            if (S.Side != side) S.Spawns = []; // the other team's
            S.Side = side;
            if (!S.Named && plugin.MapStore.Places is null) S.Name = $"{S.Nade.Label()} ({side}) #{plugin.Session.Saved.Count + 1}"; // no place names for this map
            Changed();
            Push(ui, S.Nade == NadeType.Flash ? WizardFlash : WizardTarget);
        });
        return new MenuPage("Step 2/4 · Who throws it?",
            "This decides which spawns start the clock. The times are measured from the end of freeze time.",
            [Pick(Side.T, "Terrorists"), Pick(Side.CT, "Counter-Terrorists")]);
    }

    /// <summary>
    /// Step 3: what is marked first (its points, its size, a test pop), then marking another, then Next, which is where the
    /// selection starts once there is a target.
    /// </summary>
    private MenuPage WizardTarget(PlayerUi ui)
    {
        var items = new List<MenuItem>();
        string nade = S.Nade.Label().ToLowerInvariant();
        if (S.HasTarget)
        {
            var head = new MenuHead(S.TargetPoints.Count >= 2 ? $"{(S.TargetClosed ? "Target area" : "Target line")}: {S.TargetPoints.Count} points" : "Target: one point");
            items.Add(new("Edit points", () => EditPoints(ui, null),
                "Ping to add a point (into the nearest side, or at an end of a line); right click deletes the point you aim at.") { Under = head });
            if (S.TargetPoints.Count >= 3)
                items.Add(S.TargetClosed
                    ? new("Open the area (line again)", () => { S.TargetClosed = false; UpdateTargetMiddle(); Changed(); }, "Back to a line.") { Under = head }
                    : new("Close the line into an area", () => { S.TargetClosed = true; UpdateTargetMiddle(); Changed(); }, "Joins the last point to the first: anywhere inside counts.") { Under = head });
            items.Add(new("Delete the target", () => { S.SetTarget(null); ui.NewTarget = true; Changed(); }) { Under = head });
            if (!S.TargetClosed && S.Nade != NadeType.Molly)
                items.Add(new($"{SizeName()}: {CurrentRadius():0} u · set by ping", () => { ui.Sizes.Clear(); Do(ui, Mode.PingSize); },
                    "Ping where the edge should be: how close the nade must land to count. Smaller = more exact lineups, fewer results. R undoes, hold E is done."));
            items.AddRange(TestItems(ui));
        }
        items.Add(new(S.HasTarget ? "Ping a new target" : "Ping the target", () => { ui.NewTarget = true; Do(ui, Mode.PingTarget); },
            "Ping once (middle mouse) for a point with a circle around it. Keep pinging to draw a line; ping the first point again " +
            "to make it an area. Pings reach far, so you don't have to walk there."));
        items.Add(new($"Throw a {nade} there", () =>
        {
            ui.Player.GiveNamedItem(S.Nade.WeaponName(S.Side));
            ui.NewTarget = true;
            Do(ui, Mode.PingTarget);
        }, "You get a nade. Throw it by hand; where it lands becomes the target."));
        items.Add(new(S.HasTarget ? "Next: throw areas →" : "Next (mark a target first)", () =>
        {
            if (S.HasTarget) Push(ui, WizardAreas);
        }));
        return new MenuPage(S.Nade switch { NadeType.Molly => "Step 3/4 · Who must burn?", NadeType.HE => "Step 3/4 · Where should it explode?", _ => "Step 3/4 · Where should it land?" },
            S.Nade == NadeType.Molly
                ? S.HasTarget
                    ? $"Marked in red: {TargetText()}. Landing inside the yellow line burns all of it (a guess that knows the walls); real fires decide which lineups are sure."
                    : $"Ping where players stand who must burn: one spot, a line, or an area. Your side is {S.Side}: {(S.Side == Side.CT ? "*incendiary*, its fire spreads less" : "*molotov*")}."
                : S.HasTarget
                    ? $"Target marked in red: {TargetText()}.{(S.Nade == NadeType.HE ? " The rings show the damage of an explosion there." : "")} Pop one on it to see the coverage."
                    : $"Mark the spot where the {nade} should {(S.Nade == NadeType.HE ? "explode" : "land")}.",
            items) { Start = S.HasTarget ? items.Count - 1 : 0 };
    }

    private string SizeName() => S.TargetPoints.Count >= 2 ? "Line width" : "Target size";

    /// <summary>A ping while the size is set: the target reaches to there (from its point, or from its line, flat).</summary>
    private void SizeAt(PlayerUi ui, Vector3 pos)
    {
        if (!S.HasTarget || S.TargetClosed) { ui.Mode = Mode.None; return; }
        var p = new Vector2(pos.X, pos.Y);
        var pts = S.TargetPoints.Count >= 2 ? S.TargetPoints.Select(v => new Vector2(v.X, v.Y)).ToList() : [new Vector2(S.Target!.Value.X, S.Target.Value.Y)];
        float d = pts.Count == 1 ? Vector2.Distance(p, pts[0]) : Enumerable.Range(0, pts.Count - 1).Min(i => SegmentDistance(p, pts[i], pts[i + 1]));
        ui.Sizes.Push(CurrentRadius());
        S.Radius = Math.Clamp(MathF.Round(d), 8f, 512f);
        Changed();
    }

    private static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float t = ab.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f);
        return Vector2.Distance(p, a + ab * t);
    }

    /// <summary>False, with a word about it, while a search runs: its grenades fly in the same world.</summary>
    public bool NoSearch(PlayerUi ui)
    {
        if (plugin.Searching) ui.Player.PrintToChat(" UtilityFinder: wait until the search is done, that would disturb its grenades.");
        return !plugin.Searching;
    }

    /// <summary>Pop a real nade on the target to see it before searching (was its own step).</summary>
    private IEnumerable<MenuItem> TestItems(PlayerUi ui)
    {
        yield return new($"Pop a {S.Nade.Label().ToLowerInvariant()} on the target", () =>
        {
            if (S.Target is not { } t || !NoSearch(ui)) return;
            TestDetonate(ui, t.V3());
            CloseMenu(ui); // out of the way to look at it; holding E comes back to this step
            ui.Player.PrintToChat(" UtilityFinder: look at it, then hold E to come back to this step.");
        }, "Pops a real one on the target and closes the menu so you can look at it. Hold E to come back here.");
        yield return new("Clear test utility", () => { if (NoSearch(ui)) plugin.ClearUtility(); });
    }

    private float CurrentRadius() => RadiusOf(S);
    private float RadiusOf(SearchSetup s) => s.Radius > 0 ? s.Radius : plugin.EnsureSearcher().DefaultRadius(s.Nade);

    private TargetShape? Shape() => Shape(S);
    private TargetShape? Shape(SearchSetup s)
    {
        var shape = TargetShape.Of(s, RadiusOf(s), plugin.MapStore.PlayerBvh);
        if (shape?.Spots is null || plugin.MapStore.Bvh is not { } walls) return shape;
        // molotovs: the guess where fires burn every spot is worked out in the background; drawn again once it is there
        var task = TargetShape.LandingFor(shape, walls, plugin.MapStore.Map);
        if (task.IsCompleted) return task is { IsCompletedSuccessfully: true, Result: { } land } ? shape.WithLanding(land) : shape;
        if (_landingWait.Add(task)) task.ContinueWith(_ => Server.NextFrame(() =>
        {
            _landingWait.Remove(task);
            if (task.IsFaulted) plugin.Logger.LogError(task.Exception, "[UF] no landing guess for this molotov target");
            RedrawSetup();
        }));
        return shape;
    }

    private readonly HashSet<Task> _landingWait = [];

    private string TargetText() => S.Nade == NadeType.Flash || Shape() is not { } t ? $"size {CurrentRadius():0} u" : t.Describe();

    private MenuPage WizardFlash(PlayerUi ui)
    {
        var items = new List<MenuItem>();
        const string how = "Walk to where an enemy holds, aim where they'd look, tap E. Right click deletes the viewpoint you aim at (or its sign), R undoes.";
        if (S.FlashViews.Count == 0) items.Add(new("Add enemy viewpoints", () => EditViews(ui), how));
        else
        {
            var head = new MenuHead($"Enemy viewpoints: {S.FlashViews.Count}");
            items.Add(new("Edit viewpoints", () => EditViews(ui), how) { Under = head });
            items.Add(new("Delete all viewpoints", () => { S.FlashViews.Clear(); SuggestFlashPoint(); Changed(); }) { Under = head });
            items.Add(new("Move the flash point", () => StartFlashMove(ui),
                "The point follows your aim. W/S = farther/closer, Space/Ctrl = up/down, E = done, R = cancel. Beams turn red if a viewpoint can't see it."));
        }
        items.Add(new($"Your team's spots ({S.TeamSpots.Count}) — optional", () => Do(ui, Mode.TeamSpots),
            "Mark where your teammates stand. You'll be warned if the flash would blind them too."));
        if (S.HasTarget) items.AddRange(TestItems(ui));
        items.Add(new(S.HasTarget ? "Next: throw areas →" : "Next (add a viewpoint first)", () =>
        {
            if (S.HasTarget) Push(ui, WizardAreas);
        }));
        return new MenuPage("Step 3/4 · Who should be flashed?", FlashSummary(), items);
    }

    private FlashBlind BlindAt(Viewpoint v, Vector3 flash)
        => FlashBlind.For(v, flash, plugin.MapStore.SightBvh is { } bvh ? bvh.LineOfSight : null);

    /// <summary>Green: a second or more fully white. Yellow: less. Orange: only a fading flash. Red: nothing.</summary>
    private static Color BlindColor(FlashBlind b) => b.White >= 1f ? Draw.Good : b.White > 0 ? Draw.AreaOpen : b.Total > 0 ? Draw.Path : Draw.Bad;

    /// <summary>A viewpoint by the place it is in, as under the minimap, and a number among those in the same place: "Long Doors 2".</summary>
    private string ViewName(int i)
    {
        string PlaceOf(int k) => plugin.MapStore.Places?.At(S.FlashViews[k].Eye.V3()) is { Length: > 0 } p ? p : "view";
        var place = PlaceOf(i);
        return $"{place} {Enumerable.Range(0, i + 1).Count(k => PlaceOf(k) == place)}";
    }

    private string FlashSummary()
    {
        if (S.Target is null || S.FlashViews.Count == 0) return "A flash works best right in front of where enemies look. Mark their viewpoints.";
        var p = S.Target.Value.V3();
        var parts = S.FlashViews.Select((v, i) =>
        {
            return $"{ViewName(i)}: {LineupText.Blind(BlindAt(v, p))}";
        });
        return string.Join("\n", parts);
    }

    /// <summary>After marking the target: back to step 3 with the size control selected (an area has none: Next), the target drawn.</summary>
    private void SizeTarget(PlayerUi ui)
    {
        if (S.Nade == NadeType.Flash) { Resume(ui, WizardFlash); return; } // a flash point has no size
        OpenMenuAt(ui, WizardTarget);
        if (!S.HasTarget) return;
        int size = ui.Page!.Items.FindIndex(i => i.Label.Contains("set by ping"));
        ui.Selected = size >= 0 ? size : ui.Page.Items.Count - 1;
        Refresh(ui);
        ui.Player.PrintToChat($" UtilityFinder: target marked ({TargetText()}). {(S.TargetClosed || S.Nade == NadeType.Molly ? "Next" : "Set its size by ping, then Next")}.");
    }

    private MenuPage WizardAreas(PlayerUi ui)
    {
        var items = new List<MenuItem>
        {
            new(CurrentArea() is null ? "Draw a throw area" : "Go on drawing the open area", () =>
            {
                S.Areas.RemoveAll(a => a.Corners.Count == 0);
                Changed();
                Do(ui, Mode.PingArea);
            }, "Ping the corners of a spot you'd be happy to throw from. Ping the first corner again to close it. Pinging a spawn marker chooses that spawn instead."),
        };
        if (ReadSpawns() is { Count: > 0 } spawns)
        {
            var from = new MenuHead($"Spawns: {(S.Spawns.Count == 0 ? "none" : $"{S.Spawns.Count} of {spawns.Count}")}") { On = S.Spawns.Count > 0 };
            items.Add(new("Choose by ping", () => Do(ui, Mode.PingSpawns),
                "The marked places are the spawns a Premier match uses. You stand on yours exactly when the round starts, so only the crosshair has to be lined up, already in freeze time: throw at once, jump, or set off and throw.") { Under = from });
            items.Add(new($"All {spawns.Count} spawns", () => { S.Spawns = spawns.Select(p => new ThrowSpawn { Name = p.Name, At = p.Feet }).ToList(); Changed(); },
                "You can't choose where you spawn: search a throw for every one.") { Under = from });
            if (S.Spawns.Count > 0) items.Add(new("None", () => { S.Spawns = []; Changed(); }) { Under = from });
        }
        for (int n = 0; n < S.Areas.Count; n++)
        {
            var area = S.Areas[n];
            var head = new MenuHead($"Throw area {n + 1}: {area.Corners.Count} corners{(area.Closed ? "" : ", not closed")}");
            if (area.Closed)
            {
                items.Add(new("Edit corners", () => EditPoints(ui, area), "Ping to add a corner (into the nearest side); right click deletes the corner you aim at.") { Under = head });
            }
            items.Add(new("Delete this area", () => { S.Areas.Remove(area); Changed(); }) { Under = head });
        }
        items.Add(new(S.HasPlaces ? "Next: review →" : "Next (draw a closed area or choose a spawn first)", () =>
        {
            if (S.HasPlaces) Push(ui, WizardReview);
        }));
        return new MenuPage($"Step 4/4 · Where can you throw from? ({S.ClosedAreas.Count()} areas)",
            "UtilityFinder searches the spawns you choose and the areas you draw. Smaller areas = faster search.", items);
    }

    private static string ImportanceText(SearchSetup s)
    {
        var imp = s.Importance ?? [2, 2, 2, 2];
        var on = Enumerable.Range(0, 4).Where(i => imp[i] > 0).OrderByDescending(i => imp[i]).Select(i => imp[i] == 2 ? Ranker.Parts[i] : $"{Ranker.Parts[i]} {Ranker.Levels[imp[i]]}");
        var off = Enumerable.Range(0, 4).Where(i => imp[i] == 0).Select(i => Ranker.Parts[i]).ToList();
        return string.Join(", ", on) + (off.Count > 0 ? $" ({string.Join(", ", off)} off)" : "");
    }

    /// <summary>
    /// What matters for this lineup: each part of the score high, normal, low or off (selecting goes round). At least one
    /// stays on. Results of this setup are ranked again right away.
    /// </summary>
    private IEnumerable<MenuItem> ImportanceItems()
    {
        var imp = S.Importance ?? [2, 2, 2, 2];
        var head = new MenuHead($"What matters: {ImportanceText(S)}");
        string[] why =
        [
            "Ready before the enemy gets there. Off for mid-round utility.",
            "Room for error in aim and spot: a forgiving lineup.",
            "Standing throws before jumpthrows, before running ones.",
            "A spot and an aim you find again: corners, edges, texture details.",
        ];
        for (int i = 0; i < 4; i++)
        {
            int k = i;
            yield return new MenuItem($"{Ranker.Parts[k]}: *{Ranker.Levels[imp[k]]}*", () =>
            {
                var now = (int[])(S.Importance ?? [2, 2, 2, 2]).Clone();
                now[k] = now[k] == 0 ? 3 : now[k] - 1; // high → normal → low → off → high
                if (now.All(v => v == 0)) now[k] = 1;  // something has to count
                S.Importance = now.All(v => v == 2) ? null : now;
                if (HasResults)
                {
                    plugin.Session.Found!.Importance = S.Importance;
                    RankAgain();
                }
                Changed();
            }, $"{why[k]} Select to go round: high, normal, low, off.") { Under = head };
        }
    }

    /// <summary>The results in the order of the weights as they are now. Each player's chosen result stays the same one.</summary>
    private void RankAgain()
    {
        if (plugin.Searching || plugin.Session is not { Results: { Count: > 0 } old } session) return;
        session.Results = Ranker.Rank(old, Ranker.Weighted(Cfg, F.Importance), keepAll: true);
        session.KeepResults();
        foreach (var u in _players.Values)
        {
            if (u.ResultIndex >= 0 && u.ResultIndex < old.Count) u.ResultIndex = session.Results.IndexOf(old[u.ResultIndex]);
            DrawShown(u);
        }
    }

    /// <summary>The results belong to the current setup.</summary>
    private bool HasResults => !plugin.Searching && plugin.Session.Results.Count > 0 && plugin.Session.Found?.Id == S.Id;

    private MenuPage WizardReview(PlayerUi ui)
    {
        var problems = new List<string>();
        if (!S.HasTarget) problems.Add(S.Nade == NadeType.Flash ? "no flash point" : "no target");
        if (!S.HasPlaces) problems.Add("no throw area or spawn");
        var spotText = Cfg.ReferenceSearch && plugin.MapStore.Bvh is not null
            ? $"up to {Cfg.MaxSpots} spots each (corners and walls first)"
            : $"~{plugin.EnsureSearcher().SampleSpots(S).Count} throw spots";
        var summary = $"{S.Name}\n{S.Nade.Label()} for {S.Side}. Target: {TargetText()}. {(S.Spawns.Count > 0 ? $"{S.Spawns.Count} spawns, " : "")}{S.ClosedAreas.Count()} areas{(S.ClosedAreas.Any() ? $", {spotText}" : "")}. " +
                      $"Techniques: {string.Join(", ", Cfg.ActiveTechniques.Select(t => t.Label()))}. Counts: {ImportanceText(S)}." +
                      (problems.Count > 0 ? $"\nMissing: {string.Join(", ", problems)}." : "\nReady.");
        var items = new List<MenuItem>
        {
            new("Start search", () =>
            {
                if (!S.HasTarget || !S.HasPlaces) { ui.Player.PrintToChat(" UtilityFinder: set a target and a closed throw area or a spawn first."); return; }
                Do(ui, Mode.Searching);
                plugin.StartSearch(ui);
            }, "Throws at corners and edge intersections from spots you can find again (fast physics, all bounces), then confirms the best with real game physics. Takes about a minute."),
            new(S.Nade == NadeType.Flash ? "Edit viewpoints / flash point" : "Change target", () => Push(ui, S.Nade == NadeType.Flash ? WizardFlash : WizardTarget)),
            new("Edit throw areas and spawns", () => Push(ui, WizardAreas)),
            new($"Change utility or side ({S.Nade.Label()}, {S.Side})", () => Push(ui, WizardType)),
            new("Save this setup", () =>
            {
                plugin.Session.KeepCurrent();
                Changed($"Saved \"{S.Name}\"{(HasResults ? $" with its {plugin.Session.Results.Count} lineups" : "")}.");
            }, "Keeps the target, the areas and the results. Results of later searches with it are kept too."),
            new("Rename it", () => Do(ui, Mode.Naming), $"Now: {S.Name}\nType your own name in chat."),
        };
        items.InsertRange(items.FindIndex(i => i.Label.StartsWith("Change utility or side")) + 1, ImportanceItems());
        if (HasResults) items.Insert(1, new($"Results ({plugin.Session.Results.Count})", () => Push(ui, ResultsPage), "The lineups found with this setup."));
        if (S.Named)
            items.Add(new("Name it after its places", () => SetName(""), "Back to the automatic name: from where to where."));
        return new MenuPage("Review", summary, items);
    }

    /// <summary>Names the current setup, and its saved copy. Empty: after its places again.</summary>
    public void SetName(string typed)
    {
        var name = SetupName.Clean(typed);
        plugin.Session.EnsureIds();
        foreach (var s in plugin.Session.Saved.Where(s => s.Id == S.Id).Append(S))
        {
            s.Named = name.Length > 0;
            if (s.Named) s.Name = name;
        }
        Changed();
        Changed($"This setup is called \"{S.Name}\".");
    }

    /// <summary>A chat line from a player who was asked for a name. False: an ordinary chat line.</summary>
    public bool ChatTyped(CCSPlayerController player, string text)
    {
        var ui = For(player);
        if (ui.Mode != Mode.Naming || text.StartsWith('!') || text.StartsWith('/')) return false;
        ui.Mode = Mode.None;
        if (SetupName.Clean(text).Length > 0) SetName(text);
        Resume(ui, WizardReview);
        return true;
    }

    private MenuPage SavedPage(PlayerUi ui)
    {
        var items = new List<MenuItem>();
        foreach (var s in plugin.Session.Saved.ToList())
        {
            var head = new MenuHead($"{s.Name} · {s.Nade.Label()} {s.Side}{(plugin.Session.Kept.TryGetValue(s.Id, out var kept) ? $" · {kept.Results.Count} lineups" : "")}");
            items.Add(new("Load it", () =>
            {
                if (plugin.Searching) { ui.Player.PrintToChat(" UtilityFinder: wait until the search is done, or stop it."); return; }
                if (plugin.Session.Load(s)) { ForgetShown(); ResetResults(); RankAgain(); }
                Changed();
                Push(ui, WizardReview);
            }, "Its target, areas and lineups. Search again, change or rename it.") { Under = head });
            bool sure = ui.DeleteSetup == s.Id;
            items.Add(new(sure ? "*Delete it: select again to confirm*" : "Delete it", () =>
            {
                if (ui.DeleteSetup != s.Id) { ui.DeleteSetup = s.Id; return; } // asks once: it can't be undone
                ui.DeleteSetup = null;
                plugin.Session.Delete(s.Id);
                plugin.SaveSession();
                Server.PrintToChatAll($" {ChatColors.Green}UtilityFinder:{ChatColors.Default} deleted the saved setup \"{s.Name}\".");
                if (plugin.Session.Saved.Count == 0) Back(ui);
            }, "Deletes the setup and its lineups for good. The setup you are working on stays.") { Under = head });
        }
        return new MenuPage("Saved setups", "Move onto one: load it or delete it.", items);
    }

    // ---------------------------------------------------------------- results

    /// <summary>
    /// Every lineup is a line that folds out to what can be done with it, while the selection is in there. Flashes: the
    /// first line says which flash point the lineups are for, and folds out to the others.
    /// </summary>
    private MenuPage ResultsPage(PlayerUi ui)
    {
        var res = plugin.Session.Results;
        var items = F.Nade == NadeType.Flash ? FlashItems(ui) : [];
        items.Add(new("Rethrow my last grenade", () => Rethrow(ui),
            "Throws your last grenade again, exactly as the game launched it, from where it was thrown. You stay where you are."));
        int start = items.Count;
        for (int n = 0; n < res.Count; n++)
        {
            var (i, r) = (n, res[n]);
            bool on = ui.Shown.Contains(r);
            var head = new MenuHead(ResultLine(i, r, on)) { On = on, Icons = LineupText.Icons(r, F.Nade, F.Side) };
            items.Add(new(on ? "Hide" : "Show", () => { ui.ResultIndex = i; SetShown(ui, r, !on); },
                Summary(r) + (on ? "\nFrom anywhere: aim at its spot, tap E, and it is thrown from there." : "")) { Under = head });
            items.Add(new("Go to the spot", () => { ui.ResultIndex = i; GoTo(ui, r); }, "Puts you there with the grenade in hand.") { Under = head });
            items.Add(new("More about it", () => { ui.ResultIndex = i; Push(ui, ResultDetail); }, "Rush test, why this rank, save it to the guides.") { Under = head });
        }
        if (res.Count > 0)
        {
            if (ui.Shown.Count < res.Count) items.Add(new("Show all", () => { ui.Shown.Clear(); ui.Shown.AddRange(res); ui.Picked ??= res[0]; MarkersBack(ui); DrawShown(ui); }));
            if (ui.Shown.Count > 0) items.Add(new("Hide all", () => HideAll(ui)));
            if (Leads(ui)) items.Add(new("Save all to guides", () => SaveGuides(ui, res)));
        }
        return new MenuPage($"Results: {ui.Shown.Count} of {res.Count} shown", "", items) { Start = res.Count > 0 ? start : 0 };
    }

    private static bool Same(V? a, V? b) => SearchSetup.Same(a, b);
    /// <summary>The suggested flash point that the results are for.</summary>
    private bool IsFound(FlashPoint p) => Same(p.Point, F.Target);
    /// <summary>The lead, still on the setup the suggestions belong to.</summary>
    private bool OwnsFlash(PlayerUi ui) => Leads(ui) && S.Nade == NadeType.Flash && S.Id == F.Id;

    /// <summary>Which flash point the results are for, and the others to switch to.</summary>
    private List<MenuItem> FlashItems(PlayerUi ui)
    {
        int used = F.Choices.FindIndex(IsFound);
        var now = used >= 0 ? $"Flash point: *next best #{used + 1}*, {F.Choices[used].Away:0} u from yours" : "Flash point: *yours*";
        var about = used >= 0 && F.FlashAsked is not null && !Same(F.FlashAsked, F.Target) ? $"Nothing pops at your own point. These lineups pop {LineupText.NextBest(F.Choices[used])}."
            : used >= 0 ? $"These lineups pop {LineupText.NextBest(F.Choices[used])}." : "These lineups are for the flash point you set.";
        var others = new List<MenuItem>();
        if (OwnsFlash(ui))
        {
            var head = new MenuHead(now);
            MenuItem To(string label, V point, string what, string help) => new(label, () =>
            {
                if (!OwnsFlash(ui)) return;
                S.SwitchFlash(F, point);
                Changed($"Flash point switched to {what}. Searching it now.");
                Do(ui, Mode.Searching);
                plugin.StartSearch(ui);
            }, $"{help} It gets searched now: a minute or two.\n{about}") { Under = head };
            for (int i = 0; i < F.Choices.Count; i++)
                if (i != used)
                {
                    var p = F.Choices[i];
                    others.Add(To($"Switch to #{i + 1}: {p.Away:0} u away{(p.Views > 0 ? $", white for {p.Seen}/{p.Views}" : "")}", p.Point, $"next best #{i + 1}", $"Pops {LineupText.NextBest(p)}."));
                }
            if (F.OwnPoint is { } own && !Same(own, F.Target))
                others.Add(To("Switch to your own point", own, "your own point", "The flash point you set yourself. Nothing popped there so far."));
        }
        return others.Count > 0 ? others : [new(now, null, about)];
    }

    /// <summary>The result's place in the list, counted from 1.</summary>
    private int Number(LineupResult r) => plugin.Session.Results.IndexOf(r) + 1;

    /// <summary>Two lines about a result for the menu, on Show/Hide only; the whole explanation is on the sign at its spot.</summary>
    private static string Summary(LineupResult r)
        => $"{LineupText.Plain(LineupText.Steps(r))}\nSpot: {r.SpotNote}{(LineupText.Blinds(r) is { Length: > 0 } b ? "\n" + b : "")}{(LineupText.Effect(r) is { Length: > 0 } e ? "\n" + e : "")}";

    private static string ResultLine(int i, LineupResult r, bool shown)
    {
        var timing = !r.TimingKnown ? "" : $" · {(r.WorstCaseFails ? "⚠ " : "")}{r.MarginWorst:+0.0;-0.0}s";
        return $"{(shown ? "●" : "○")} #{i + 1} *{r.Tech.Label()}* ({r.Click.Short()}){LineupText.EffectShort(r)} · {(r.ByLuck ? "⚠ luck" : r.NoThrowLine ? "⚠ no line" : r.PixelPerfect ? "⚠ exact" : $"P{r.Precision:0}")}{timing} · {r.Score:0}";
    }

    private MenuPage ResultDetail(PlayerUi ui)
    {
        var res = plugin.Session.Results;
        if (res.Count == 0) return new MenuPage("Result", "No results.", []);
        ui.ResultIndex = Math.Clamp(ui.ResultIndex, 0, res.Count - 1);
        var r = res[ui.ResultIndex];
        // what the results list has under each result (show, go to) isn't repeated here; Back is the list
        var items = new List<MenuItem>
        {
            new(r.RushRuns is { Count: > 0 } runs ? $"Rush test: last {runs[0].Short()}" : "Rush test: is it in time?", () => Push(ui, RushPage),
                "You rush from a spawn you choose, a simulated player runs to this lineup from another one and throws."),
            new("Why this rank?", () => { }, RankBreakdown(r)),
        };
        if (Leads(ui)) items.Add(new("Save to guides", () => SaveGuides(ui, [r])));
        return new MenuPage($"#{ui.ResultIndex + 1} {r.Tech.Label()}", "", items);
    }

    private string RankBreakdown(LineupResult r)
        => $"Score {r.Score:0}: timing {r.TimingScore:0} (weight {Cfg.WeightTiming:0.0}), precision {r.Precision:0} ({Cfg.WeightPrecision:0.0}), " +
           $"simplicity {r.ComplexityScore:0} ({Cfg.WeightComplexity:0.0}), easy to recreate {r.EaseScore:0} ({Cfg.WeightEase:0.0}).\n" +
           $"Easy to recreate: aim point {r.RefScore:0}, spot {Search.Spot.Findable(r.SpotKind, r.FloorPoint is not null, r.FloorQuality):0}. " +
           $"Precision: aim {r.AimScore:0}, spot {r.PosScore:0}; the weaker one counts.";

    private void SaveGuides(PlayerUi ui, IReadOnlyList<LineupResult> list)
    {
        var pairs = list.Select(r => (F, r)).ToList();
        var (map, player, here, sight, data) = (plugin.Session.Map, ui.Player, Server.GameDirectory, plugin.MapStore.SightBvh, plugin.DataDir);
        var file = Exporter.AnnotationFile(here, map);
        bool fresh = true;
        _ = Task.Run(() =>
            {
                // the lines to stop and throw at, for results that were never drawn
                if (sight is not null) foreach (var r in list) if (!r.EdgesTraced && (r.ReleasePoint is not null || r.StepPoint is not null)) r.TraceEdges(Searcher.Features(sight), sight);
                Exporter.WriteAnnotations(here, map, pairs, sight);
                var txt = Exporter.WriteSetposList(data, map, pairs);
                plugin.Logger.LogInformation("Guides written to {File} and {List}", file, txt);
                // the game loads guides from its own folder, not from the server's
                if (GameFolder.Find(here) is not { } game) return null;
                fresh = !File.Exists(Exporter.AnnotationFile(game, map));
                return GameFolder.Put(file, game, map);
            })
            .ContinueWith(t => Server.NextFrame(() =>
            {
                if (t.IsFaulted) plugin.Logger.LogWarning(t.Exception, "The guide could not be copied to the game's folder");
                else plugin.Logger.LogInformation("Guide for the game: {File}", t.Result ?? "CS2 not found");
                if (!player.IsValid) return;
                if (t.IsFaulted || t.Result is null)
                {
                    player.PrintToChat($" UtilityFinder: saved {list.Count} guide(s), but not in your CS2 folder. Copy {file} to csgo/annotations/local/{Exporter.AnnotationName(map)} of your game.");
                    return;
                }
                player.PrintToChat($" UtilityFinder: saved {list.Count} guide(s) in your CS2.{(fresh ? " Restart CS2 once: it looks for new guides when it starts." : "")}");
                foreach (var line in Exporter.HowToLoad(map)) player.PrintToChat($" {line}");
            }));
    }

    /// <summary>Switches a lineup on or off in the world.</summary>
    public void SetShown(PlayerUi ui, LineupResult r, bool on)
    {
        ui.Shown.Remove(r);
        if (on) { ui.Shown.Add(r); ui.Picked = r; MarkersBack(ui); }
        DrawShown(ui);
    }

    public void HideAll(PlayerUi ui)
    {
        ui.Shown.Clear();
        DrawShown(ui);
    }

    /// <summary>The search is over: nobody is in it any more, open menus show the new results.</summary>
    public void SearchEnded()
    {
        foreach (var ui in _players.Values.Where(u => u.Player.IsValid))
        {
            if (ui.Mode == Mode.Searching) ui.Mode = Mode.None;
            ui.ResultIndex = 0;
            if (ui.MenuOpen) Refresh(ui);
        }
    }

    private void ResetResults()
    {
        foreach (var u in _players.Values) u.ResultIndex = 0;
    }

    /// <summary>The results are about to be replaced: nothing is shown to anyone any more.</summary>
    public void ForgetShown()
    {
        foreach (var ui in _players.Values)
        {
            ui.Shown.Clear(); ui.Active = ui.Picked = ui.Marked = ui.Explained = ui.ThrowAt = null; ui.CheckedFor = null;
            MarkersBack(ui);
            Draw.ClearGroup(Own(ui, ""));
            Draw.Clear(Own(ui, "pins"));
        }
    }

    /// <summary>Puts the player on a lineup's spot, aimed, with the grenade in hand.</summary>
    public void GoTo(PlayerUi ui, LineupResult r)
    {
        if (!ui.Shown.Contains(r)) { ui.Shown.Add(r); MarkersBack(ui); }
        ui.Picked = ui.Active = r;
        DrawShown(ui);
        plugin.PlaceAt(ui.Player, LineupMatch.Stand(r), r.Pitch, r.Yaw);
        ui.Player.GiveNamedItem(F.Nade.WeaponName(F.Side));
        Do(ui, Mode.None);
    }

    private void NextMarkers(PlayerUi ui)
    {
        ui.AimMarker = (ui.AimMarker + 1) % 3;
        ui.MarkersOffAt = ui.AimMarker == 2 ? ui.Active : null;
        DrawShown(ui);
    }

    /// <summary>Off is for one spot only: a spot the player goes to next, or switches on, must be seen. Returns true when they were off.</summary>
    private static bool MarkersBack(PlayerUi ui)
    {
        ui.MarkersOffAt = null;
        if (ui.AimMarker != 2) return false;
        ui.AimMarker = 0;
        return true;
    }

    private void ToggleExplain(PlayerUi ui, LineupResult r)
    {
        Draw.Clear(Own(ui, "explain"));
        if (ui.Explained == r) { ui.Explained = null; return; }
        ui.Explained = r;
        var eye = LineupMatch.Stand(r) + new Vector3(0, 0, r.AimEyeHeight);
        Draw.Board(Own(ui, "explain"), eye, r.Yaw, Html.Wrap(LineupText.Sign(r, Number(r), F.Nade == NadeType.Smoke), 52), Color.FromArgb(255, 230, 237, 243));
    }

    /// <summary>Which shown lineup the player is on: follows them from one spot to the next.</summary>
    private void UpdateActive(PlayerUi ui, CCSPlayerPawn pawn)
    {
        if (pawn.AbsOrigin is not { } o || (pawn.Flags & (uint)PlayerFlags.FL_ONGROUND) == 0) return; // not while jumping
        bool crouched = IsCrouched(ui, pawn);
        var r = LineupMatch.Pick(ui.Shown, o.ToV3(), pawn.EyeAngles.X, pawn.EyeAngles.Y, crouched, ui.Active ?? ui.Picked,
            on: ui.Active, moving: MathUtil.Horizontal(pawn.AbsVelocity.ToV3()) > 15f);
        if (ui.AimMarker == 2) ui.MarkersOffAt ??= r;
        bool back = ui.MarkersOffAt is { } off && LineupMatch.Left(off, o.ToV3()) && MarkersBack(ui);
        if (r == ui.Active) { if (back) DrawShown(ui); return; }
        ui.Active = r;
        if (r is not null) ui.Picked = r;
        DrawShown(ui); // on a spot only its own flight path is up, away from it those of all shown ones
    }

    /// <summary>
    /// The numbers in the circles of the shown lineups (how each is thrown is in the menu and the hint). Not around the spot
    /// the player is on: there they would stand between the eye and the floor mark.
    /// </summary>
    private void DrawPins(PlayerUi ui)
    {
        var layer = Own(ui, "pins");
        Draw.Clear(layer);
        var on = ui.Active is { } a ? LineupMatch.Stand(a) : (Vector3?)null;
        var shown = ui.Shown.Where(r => on is not { } at || Vector3.Distance(LineupMatch.Stand(r), at) > 24f).OrderBy(Number).ToList();
        var spots = shown.Select(LineupMatch.Stand).ToList();
        foreach (var (who, height) in Ground.Pins(spots))
        {
            var foot = spots[who[0]];
            var top = foot + new Vector3(0, 0, height);
            bool marked = who.Any(i => shown[i] == ui.Marked);
            Draw.Line(layer, foot + new Vector3(0, 0, 1f), top - new Vector3(0, 0, Ground.PinLetter * 0.5f), Draw.Good, 0.4f);
            Draw.Label(layer, top, string.Join(" ", who.Select(i => $"#{Number(shown[i])}")), marked ? Draw.Aim : Draw.Good, Ground.PinLetter, 2.2f);
        }
    }

    /// <summary>
    /// Draws the shown lineups: for each its spot, name, flight path and landing; aim and floor markers only for the one
    /// the player is on (or chose last), so several can be on without hiding each other.
    /// </summary>
    private void DrawShown(PlayerUi ui)
    {
        Draw.ClearGroup(Own(ui, "result"));
        Draw.Clear(Own(ui, "marker"));
        if (ui.Active is { } a && !ui.Shown.Contains(a)) ui.Active = null;
        if (ui.Picked is { } k && !ui.Shown.Contains(k)) ui.Picked = null;
        if (ui.Explained is { } x && !ui.Shown.Contains(x)) { ui.Explained = null; Draw.Clear(Own(ui, "explain")); }
        ui.Marked = ui.Active ?? ui.Picked ?? ui.Shown.LastOrDefault();
        DrawPins(ui);
        foreach (var r in ui.Shown)
        {
            var layer = LayerOf(ui, r);
            var stand = LineupMatch.Stand(r);
            bool marked = r == ui.Marked;
            if (ui.AimMarker < 2 && !marked) Draw.GroundCircle(layer, stand, 10f, Draw.Good, 0.6f, 0.05f, 12f, 12);
            if (marked) DrawRun(ui, r, layer);
            Draw.GroundCircle(layer, r.Detonation.V3(), 24f, Draw.Target, 0.5f, 0.04f, 12f);
            if (PathIsUp(ui, r)) _ = DrawPathAsync(ui, r); // flown once per result, then remembered; goes with the areas
        }
        if (ui.Marked is { } m)
        {
            if (F.Nade == NadeType.HE) DrawBlast(LayerOf(ui, m), m.Detonation.V3());
            if (F.Nade == NadeType.Molly) DrawFireChance(LayerOf(ui, m), m);
            MeasureStand(ui, m);
            var spotEye = LineupMatch.Stand(m) + new Vector3(0, 0, m.AimEyeHeight); // the player aims before moving (and before standing up)
            DrawMarkers(ui, m, m == ui.Active ? LiveEye(ui) ?? spotEye : spotEye);
        }
    }

    /// <summary>On a lineup's spot only its own flight path is drawn: the others would be in the way.</summary>
    private static bool PathIsUp(PlayerUi ui, LineupResult r) => ui.AimMarker < 2 && ui.Shown.Contains(r) && (ui.Active is null || ui.Active == r);

    /// <summary>Developer check (no player needed): draws all results, every marker setting and the explanation signs.</summary>
    internal string DrawAllOnce()
    {
        var ui = new PlayerUi { Player = null! };
        ui.Shown.AddRange(plugin.Session.Results);
        for (int i = 0; i < 3; i++) NextMarkers(ui);
        foreach (var r in ui.Shown.ToList()) ToggleExplain(ui, r);
        RedrawSetup();
        Draw.FollowEye(ui.Slot, S.Target?.V3() ?? default);
        string panel = "none";
        if (Utilities.CreateEntityByName<CPointWorldText>("point_worldtext") is { } t)
        {
            t.MessageText = "test"; t.DrawBackground = true; t.DispatchSpawn();
            panel = $"{t.MessageText} on {t.BackgroundMaterialName}";
            t.Remove();
        }
        return $"{Draw.Count()}; spawns {string.Join(" ", _spawns.Select(p => FormattableString.Invariant($"{p.Name} ({p.Feet.X:0} {p.Feet.Y:0} {p.Feet.Z:0.0})")))}; panel {panel}";
    }

    private string LayerOf(PlayerUi ui, LineupResult r) => Own(ui, $"result{Number(r)}");

    /// <summary>A layer only this player sees.</summary>
    private static string Own(PlayerUi ui, string layer) => Draw.For(ui.Slot, layer);

    /// <summary>Results from before the standing area existed: measure it now, then redraw.</summary>
    private void MeasureStand(PlayerUi ui, LineupResult r)
    {
        if (r.PosWindow is not null || plugin.MapStore.Bvh is not { } gb || Shape(F) is not { } shape) return;
        var pb = plugin.MapStore.PlayerBvh ?? gb;
        var (nade, crouch, stand, aim) = (F.Nade, r.CrouchAim, LineupMatch.Stand(r), AimPointOf(r));
        r.PosWindow = [];
        _ = Task.Run(() => RefScreen.PosWindow(gb, pb, plugin.Model, nade, r.Spec, stand, aim, shape.Contains, crouch: crouch))
            .ContinueWith(t =>
            {
                if (t.IsFaulted) return;
                Server.NextFrame(() =>
                {
                    r.PosWindow = t.Result.Select(v => (V)v).ToList();
                    plugin.SaveSession();
                    foreach (var u in _players.Values.Append(ui).Distinct().Where(u => u.Marked == r).ToList()) DrawShown(u);
                });
            });
    }

    /// <summary>Moving throws: the run direction to where the jump (and throw) happens, and the line that times the release.</summary>
    private void DrawRun(PlayerUi ui, LineupResult r, string layer)
    {
        TraceEdges(r);
        if (r.StepFrom is { } corner)
        {
            var (a, b) = (corner.V3(), r.StepEnd.V3());
            Draw.GroundLine(layer, a, b, Draw.Stop, 0.5f);
            var across = Vector3.Normalize(new Vector3(a.Y - b.Y, b.X - a.X, 0)) * 12f;
            FloorMark(layer, b, across, Draw.Stop);
            Draw.Label(layer, b + new Vector3(0, 0, 10), $"STOP here, {MathF.Abs(r.StepLeft):0} u {(r.StepLeft > 0 ? "left" : "right")}", Draw.Stop, 4f, 1.2f);
            // the crosshair comes from the other side: the tag is not in its way
            if (r.StepPoint is { } sp)
                DrawCue(ui, layer, b + new Vector3(0, 0, r.AimEyeHeight), sp.V3(), r.StepLineA, r.StepLineB, "1: STOP", Draw.Stop, MathF.Sign(r.StepLeft));
        }
        if (r.RunStart is null) return;
        var stand = r.StepEnd.V3();
        var fwd = MathUtil.Forward(0, r.Yaw);
        var jumpAt = r.ReleaseDist is { } rd ? stand + fwd * rd : r.Feet.V3();
        jumpAt.Z = stand.Z;
        Draw.GroundLine(layer, stand, jumpAt, Draw.Path, 0.5f);
        var side = new Vector3(-fwd.Y, fwd.X, 0) * 12f;
        FloorMark(layer, jumpAt, side, Draw.Path);
        Draw.Label(layer, jumpAt + new Vector3(0, 0, 10), $"{(r.Tech.Jumps() ? "JUMPTHROW" : "THROW")} here, {Vector3.Distance(stand, jumpAt):0} u in", Draw.Path, 4f, 1.2f);
        if (r.ReleasePoint is not { } rp) return;
        DrawCue(ui, layer, jumpAt + new Vector3(0, 0, 64f), rp.V3(), r.ReleaseLineA, r.ReleaseLineB, LineupText.ThrowTag(r), Draw.Path, r.StepLeft > 0 ? -1 : 1,
            (stand + jumpAt) / 2 + new Vector3(0, 0, 64f));
    }

    /// <summary>A bar across the way on the floor, where to stop or to jump.</summary>
    private void FloorMark(string layer, Vector3 at, Vector3 half, Color color)
    {
        float Z(Vector3 p) => (plugin.MapStore.PlayerBvh is { } floor ? SpotFinder.StandZ(floor, p) : null) ?? at.Z;
        Vector3 a = at - half, b = at + half;
        a.Z = Z(a) + 1f; b.Z = Z(b) + 1f;
        Draw.Bar(layer, a, b, (a + b) / 2 + new Vector3(0, 0, 64f), color, 1.2f);
    }

    /// <summary>An edge the crosshair crosses on the move, as seen from where that happens, and what to do then.</summary>
    private void DrawCue(PlayerUi ui, string layer, Vector3 releaseEye, Vector3 at, V? lineA, V? lineB, string say, Color color, float side, Vector3? watched = null)
    {
        // it is watched on the way there: turned to the middle of the run, and thick enough for the farther of the two
        var from0 = watched ?? releaseEye;
        float dist = Vector3.Distance(releaseEye, at), wide = MathF.Max(0.3f, MathF.Max(dist, Vector3.Distance(from0, at)) * 0.0032f); // 3 px at 1080p
        if (lineA is { } la && lineB is { } lb)
        {
            // the edge itself, just in front of the wall it is on: it stays on it wherever the player looks from
            Vector3 Pull(Vector3 q) => q + Vector3.Normalize(releaseEye - q) * Math.Clamp(dist * 0.008f, 1.5f, 4f);
            Draw.Bar(layer, Pull(la.V3()), Pull(lb.V3()), from0, color, wide);
        }
        else
        {
            // no edge to show: a small cross on the point
            var view = Vector3.Normalize(at - releaseEye);
            var right = Vector3.Normalize(Vector3.Cross(view, Vector3.UnitZ)) * (dist * 0.012f); var up = Vector3.Cross(right, view);
            var on = at - view * Math.Clamp(dist * 0.008f, 1.5f, 4f);
            foreach (var half in new[] { right, up }) Draw.Bar(layer, on - half, on + half, from0, color, wide);
        }
        var (pos, letter) = Ground.Beside((from, dir, max) => plugin.MapStore.SightBvh?.Raycast(from, dir, max), releaseEye, at, side, say.Length);
        Draw.Tag(layer, pos, say, color, letter);
    }

    /// <summary>Results from before the lines were the map's own edges: find them now, then redraw.</summary>
    private void TraceEdges(LineupResult r)
    {
        if (r.EdgesTraced || (r.ReleasePoint is null && r.StepPoint is null) || plugin.MapStore.SightBvh is not { } sight) return;
        r.EdgesTraced = true;
        _ = Task.Run(() => r.TraceEdges(Searcher.Features(sight), sight)).ContinueWith(done => Server.NextFrame(() =>
        {
            if (done.IsFaulted) { plugin.Logger.LogError(done.Exception, "[UF] tracing the lines failed"); return; }
            plugin.SaveSession();
            foreach (var u in _players.Values.Where(u => u.Shown.Contains(r)).ToList()) DrawShown(u);
        }));
    }

    /// <summary>How far the game lowers the eye of a player standing here (remembered while they stay).</summary>
    private float Lowered(PlayerUi ui, Vector3 feet)
    {
        if (plugin.MapStore.PlayerBvh is not { } floor) return 0f;
        if (ui.LoweredAt is not { } l || Vector3.DistanceSquared(l.Feet, feet) > 0.01f * 0.01f) ui.LoweredAt = l = (feet, Camera.Lowered(floor, feet));
        return l.By;
    }

    /// <summary>Crouched, or on the way down or up. On uneven ground the eye is lower without crouching.</summary>
    private bool IsCrouched(PlayerUi ui, CCSPlayerPawn pawn)
    {
        float eye = pawn.ViewOffset.Z, full = ThrowModel.StandEyeHeight - 2f;
        return eye < full && pawn.AbsOrigin is { } o && eye < full - Lowered(ui, o.ToV3());
    }

    /// <summary>
    /// Results from before the lowered eye was known: the throw is right (its angles count), but the marked point was taken
    /// from too high. Look along the same angles from where the eye really is.
    /// </summary>
    public void FixAims()
    {
        if (plugin.MapStore is not { PlayerBvh: { } floor, SightBvh: { } sight }) return;
        bool any = false;
        foreach (var r in plugin.Session.Results.Concat(plugin.Session.Kept.Values.SelectMany(k => k.Results))) any |= r.DropSlidAlong();
        foreach (var r in plugin.Session.Results.Where(r => r.EyeLow is null))
        {
            any = true;
            var stand = LineupMatch.Stand(r);
            var was = stand + new Vector3(0, 0, r.FullEyeHeight);
            r.EyeLow = Camera.Lowered(floor, stand);
            if (r.EyeLow < 0.1f) continue;
            var eye = stand + new Vector3(0, 0, r.AimEyeHeight);
            V Seen(V p) => Vector3.Normalize(p.V3() - was) is var dir && sight.Raycast(eye, dir, 8000f) is { } d ? (V)(eye + dir * d) : (V)(eye + dir * Vector3.Distance(p.V3(), was));
            if (r.RefPoint is { } at) { r.RefPoint = Seen(at); r.RefNote = "plain spot, aim taken over from an older search"; }
            r.AimWindow = r.AimWindow?.Select(Seen).ToList();
            r.PosWindow = null; // measured again when it is drawn
        }
        if (!any) return;
        plugin.SaveSession();
        foreach (var ui in _players.Values.Where(u => u.Shown.Count > 0)) DrawShown(ui);
    }

    private float? RayDist(Vector3 from, Vector3 dir) => plugin.MapStore.SightBvh?.Raycast(from, dir, 8000f);

    private static Vector3? LiveEye(PlayerUi ui)
        => ui.Player.PlayerPawn.Value is { IsValid: true, AbsOrigin: { } o } pw ? o.ToV3() + new Vector3(0, 0, pw.ViewOffset.Z) : null;

    /// <summary>
    /// The outline of the aims that land, the aim ring on the marked point and the floor ring on the spot, all drawn from
    /// <paramref name="eye"/>: their size and place are angles seen from where the player is, so they are redrawn as the
    /// player moves.
    /// </summary>
    private void DrawMarkers(PlayerUi ui, LineupResult r, Vector3 eye)
    {
        var layer = Own(ui, "marker");
        Draw.Clear(layer);
        ui.MarkerEye = eye;
        if (ui.AimMarker >= 2) return;
        var stand = LineupMatch.Stand(r);
        // on the way of the side-step the point lined up in the corner has moved out of the crosshair: only the lines count now
        bool stepping = r.StepFrom is not null && MathUtil.Horizontal(eye - stand) < 300f && !LineupMatch.BeforeStep(r, eye);
        var aim = AimPointOf(r);
        float aimDist = Vector3.Distance(eye, aim);
        ui.MarkerStep = Math.Clamp(aimDist * 0.01f, 0.2f, 1f);
        if (!stepping && r.AimWindow is { Count: > 2 } win)
            // pulled 7% towards the eye: same outline from here, but in front of the surface instead of half inside it
            Draw.Polyline(layer, win.Select(v => eye + (v.V3() - eye) * 0.93f).ToList(), Draw.Good, closed: true, 1f, 0.06f);
        // where you can stand with the crosshair on the marked point; look straight down: the crosshair is where your feet are
        // "straight down" ends at 89 degrees: the crosshair is a little ahead of the feet
        var onFloor = new Vector3(stand.X, stand.Y, plugin.MapStore.PlayerBvh?.FloorBelow(stand + new Vector3(0, 0, 18), 64f) ?? stand.Z);
        bool near = MathUtil.Horizontal(eye - onFloor) < 48f;
        float above = near ? eye.Z - onFloor.Z : stand.Z + r.AimEyeHeight - onFloor.Z;
        // whichever way the player faces on the spot; a detail on the floor is meant for facing the throw
        float facing = near && r.FloorPoint is null && ui.Player?.PlayerPawn.Value is { IsValid: true } me ? me.EyeAngles.Y : r.Yaw;
        ui.MarkerYaw = facing;
        var ahead = MathUtil.Forward(0, facing) * (Math.Clamp(above, 20f, 90f) * MathF.Tan(MathUtil.Deg));
        if (r.PosWindow is { Count: > 2 } area)
            Draw.Polyline(layer, area.Select(v => v.V3() + ahead + new Vector3(0, 0, 1.5f)).ToList(), Draw.Good, closed: true, 0.6f);
        else Draw.GroundCircle(layer, stand, 16f, Draw.Good, 0.6f, maxDrop: 12f);
        if (ui.AimMarker != 0 || stepping) return;
        Draw.AimRing(layer, eye, aim, ui.GuideGap, Draw.AimSoft, RayDist);
        // small rings where the lines of the full-screen crosshair go through
        foreach (var m in new[] { r.LevelMark, r.UprightMark }.Concat((r.TickMarks ?? []).Select(t => (V?)t)))
            if (m is { } at) Draw.AimRing(layer, eye, at.V3(), 0f, Draw.AimSoft, RayDist, ringDeg: 0.45f);
        // the middle of the spot, ring style: the floor texture under it stays visible; seen from straight above
        // when you stand on it and look down
        var floorAt = onFloor + ahead;
        // the floor detail or edge the crosshair rests on when you stand right and look straight down
        if (r.FloorPoint is { } mark) floorAt = mark.V3();
        // near the spot: from your eye (sized for looking down from where you are); farther: as seen from the spot
        var floorEye = near ? eye : floorAt + new Vector3(0, 0, plugin.Model.EyeHeight);
        Draw.AimRing(layer, floorEye, floorAt, ui.GuideGap, Draw.AimSoft, RayDist);
    }

    /// <summary>The marked aim point in the world.</summary>
    private Vector3 AimPointOf(LineupResult r)
        => r.RefPoint?.V3() ?? Exporter.AimPoint(LineupMatch.Stand(r) + new Vector3(0, 0, r.AimEyeHeight), r.Pitch, r.Yaw, plugin.MapStore.SightBvh);

    /// <summary>Flight paths already thrown, per result: redrawing (markers, R) must not throw a grenade again.</summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<LineupResult, List<Vector3>> _paths = new();

    private readonly HashSet<LineupResult> _pathPending = new(ReferenceEqualityComparer.Instance);

    private async Task DrawPathAsync(PlayerUi ui, LineupResult r)
    {
        try
        {
            if (!_paths.TryGetValue(r, out var pts))
            {
                // one engine throw per result, the first time it is shown (a redraw while it flies draws nothing)
                if (!_pathPending.Add(r)) return;
                try
                {
                    var res = await plugin.Simulator.Run(F.Nade, plugin.Model, r.Spec, keepPath: true);
                    if (res.Path is not { Count: > 1 } path) return;
                    pts = path.Where((_, i) => i % 3 == 0).Append(path[^1]).ToList();
                    _paths.AddOrUpdate(r, pts);
                }
                finally { _pathPending.Remove(r); }
                foreach (var u in _players.Values.Append(ui).Distinct().Where(u => PathIsUp(u, r))) Path(u); // friends may have it on too
                return;
            }
            Path(ui);

            // it starts right at the player's eye: without the first piece it is no wedge across the view
            void Path(PlayerUi u)
            {
                if (!PathIsUp(u, r)) return; // switched off while the grenade flew
                for (int i = Vector3.Distance(pts[0], pts[1]) < 48f ? 1 : 0; i + 1 < pts.Count; i++)
                    Draw.Line(LayerOf(u, r), pts[i], pts[i + 1], Draw.Path, 0.8f, 0.05f);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException) { }
    }

    // ---------------------------------------------------------------- settings & help

    /// <summary>Each player's own; the next one to join, and the next start, begin with the lead's.</summary>
    private MenuItem GuideGapItem(PlayerUi ui) => new($"Guide gap: {ui.GuideGap:0.0}°", () =>
    {
        ui.GuideGap = ui.GuideGap >= 1.5f ? 0.2f : MathF.Round(ui.GuideGap + 0.1f, 1);
        DrawShown(ui);
        if (Leads(ui)) { Cfg.GuideGap = ui.GuideGap; plugin.SaveConfig(); }
    }, "Where the guide lines of the aim ring start. Set it so they begin just past the ends of your crosshair; then line up the ends.");

    /// <summary>For those who don't lead.</summary>
    private MenuPage OwnSettingsPage(PlayerUi ui) => new("Settings", "These are yours alone; the rest is up to whoever leads.", [GuideGapItem(ui)]);

    private MenuPage SettingsPage(PlayerUi ui)
    {
        void Weights(float t, float p, float c) { Cfg.WeightTiming = t; Cfg.WeightPrecision = p; Cfg.WeightComplexity = c; plugin.SaveConfig(); RankAgain(); plugin.SaveSession(); }
        MenuItem Tech(Technique t) => new($"{t.Label()}: {(Cfg.Techniques.Contains(t) ? "on" : "off")}", () =>
        {
            if (!Cfg.Techniques.Remove(t)) Cfg.Techniques.Add(t);
            if (Cfg.Techniques.Count == 0) Cfg.Techniques.Add(Technique.Stand);
            plugin.SaveConfig();
        }, "Which throw techniques the search tries. Fewer = faster.");
        (string name, float t, float p, float c)[] presets =
            [("balanced", 0.4f, 0.4f, 0.2f), ("timing first", 0.6f, 0.3f, 0.1f), ("precision first", 0.25f, 0.6f, 0.15f), ("simplest first", 0.3f, 0.3f, 0.4f)];
        static bool Near(float a, float b) => MathF.Abs(a - b) < 0.005f;
        var now = presets.FirstOrDefault(w => Near(w.t, Cfg.WeightTiming) && Near(w.p, Cfg.WeightPrecision) && Near(w.c, Cfg.WeightComplexity)).name ?? "your own";
        var weights = new MenuHead($"Ranking weights: {now}");
        return new MenuPage("Settings",
            $"Ranking weights: timing {Cfg.WeightTiming:0.0}, precision {Cfg.WeightPrecision:0.0}, simplicity {Cfg.WeightComplexity:0.0}.",
        [
            .. presets.Select(w => new MenuItem($"{(w.name == now ? "● " : "○ ")}{w.name}", () => Weights(w.t, w.p, w.c),
                FormattableString.Invariant($"Timing {w.t:0.00}, precision {w.p:0.00}, simplicity {w.c:0.00}.{(w.name == now ? " In use." : "")}")) { Under = weights }),
            GuideGapItem(ui),
            Tech(Technique.Stand), Tech(Technique.JumpThrow), Tech(Technique.RunJumpThrow), Tech(Technique.WalkJumpThrow),
            new($"{Technique.CrouchJumpThrow.Label()}: {(Cfg.CrouchJumpThrows ? "on" : "off")}", () => { Cfg.CrouchJumpThrows = !Cfg.CrouchJumpThrows; plugin.SaveConfig(); },
                "Jumpthrows crouched from start to end: the grenade starts 18 u lower."),
            new($"{Technique.CrouchThrow.Label()}: {(Cfg.CrouchThrows ? "on" : "off")}", () => { Cfg.CrouchThrows = !Cfg.CrouchThrows; plugin.SaveConfig(); },
                "Thrown crouched, no jump: 18 u lower than standing. Fewer techniques = faster."),
            new($"{Technique.WalkThrow.Label()}: {(Cfg.WalkThrows ? "on" : "off")}", () => { Cfg.WalkThrows = !Cfg.WalkThrows; plugin.SaveConfig(); },
                "Let go while walking (shift), no jump: a little farther than standing. Fewer techniques = faster."),
            new($"{Technique.RunThrow.Label()}: {(Cfg.RunThrows ? "on" : "off")}", () => { Cfg.RunThrows = !Cfg.RunThrows; plugin.SaveConfig(); },
                "Let go while running, no jump: farther and flatter than standing. Fewer techniques = faster."),
            new($"Flash hit test: {Cfg.FlashHitMode}", () =>
            {
                Cfg.FlashHitMode = Cfg.FlashHitMode == FlashHitMode.Effect ? FlashHitMode.Radius : FlashHitMode.Effect;
                plugin.SaveConfig();
            }, $"Effect: pops where every viewpoint is fully white for {Cfg.FlashMinWhite:0.0} s, or as long as from the flash point. Radius: within the target size of the flash point."),
            new($"Spawn markers: {(Cfg.SpawnMarkers ? "on" : "off")}", () => { Cfg.SpawnMarkers = !Cfg.SpawnMarkers; plugin.SaveConfig(); RedrawSetup(); },
                "The spawns a Premier match uses, T and CT. *Ping one* and you are put there."),
            new($"Tips: {(Cfg.ShowTips ? "on" : "off")}", () => { Cfg.ShowTips = !Cfg.ShowTips; plugin.SaveConfig(); }),
            new($"Search speed (timescale): {Cfg.SearchTimescale:0}×", () =>
            {
                Cfg.SearchTimescale = Cfg.SearchTimescale >= 8 ? 1 : Cfg.SearchTimescale * 2;
                plugin.SaveConfig();
            }, "How fast the server runs while the search throws its grenades, the last few seconds. Higher is faster but the game looks choppy meanwhile."),
        ]);
    }

    private MenuPage HelpPage(PlayerUi ui) => new("Help", "Pick a topic.",
    [
        new("What does UtilityFinder do?", null,
            "You mark where a nade should land and where you'd throw from. UtilityFinder throws thousands of simulated nades with the real game physics, keeps the ones that land, and ranks them."),
        new("Timing", null,
            "Time 0 is the end of freeze time. UtilityFinder walks the nav mesh from every spawn. Smokes must be up before your team can be seen through the smoke spot; HE, molly and flashes should pop just before or when enemies arrive."),
        new("Precision", null,
            "For each throw UtilityFinder nudges the aim and the standing spot until the nade misses. Big room = forgiving lineup. If a wall is right next to the spot you can lean into it, so that side counts as exact."),
        new("Simplicity", null,
            "Standing throw (best) → crouched throw → jumpthrow → crouched jumpthrow → running → walking (both with or without a jump). Each with left, right or both mouse buttons."),
        new("Guides", null,
            "Save to guides writes the lineups as CS2 annotations (like Valve's lineup guides). They are put into the CS2 folder of the PC this server runs on. CS2 finds a new guide when it starts. Pick it once per start: Esc, Play, Practice, the map, Enable Map Guides, \"Local Storage: uf_<map>\". After that it shows here and in your own practice match. Saved again? Console: annotation_load <map>, for example annotation_load de_dust2."),
        new("Friends", null,
            "Everyone on the server sees the same target, throw areas and results, and switches their own lineups on and off. One player leads: only they set the target and areas, search, change the map and save guides. That is the host, until the host hands it over in the main menu (Who leads)."),
        new("Keys", null, "Hold E: menu. At a shown lineup: tap E explanation, R markers. Away from it: aim at its spot, tap E, and a grenade is thrown from there. In the menu: W/S move, left click select, right click back (one step), R close. Ping: middle mouse. Optional binds: css_uf up / down / select / back."),
    ]);

    // ================================================================ hands-on actions

    public void OnPing(CCSPlayerController player, Vector3 pos)
    {
        var ui = For(player);
        switch (ui.Mode)
        {
            case Mode.PingTarget:
                AddTargetPoint(ui, pos);
                break;
            case Mode.PingArea when MatchSpawns.At(_spawns, pos) is { } spawn:
                ToggleSpawn(spawn);
                break;
            case Mode.PingArea:
                AddCorner(ui, pos);
                break;
            case Mode.PingSpawns:
                if (MatchSpawns.At(_spawns, pos, MatchSpawns.PingReach * 2f) is { } near) ToggleSpawn(near);
                else player.PrintToChat(" UtilityFinder: ping one of the spawn markers.");
                break;
            case Mode.EditPoints:
                EditCorner(ui, pos);
                break;
            case Mode.PingSize:
                SizeAt(ui, pos);
                break;
            case Mode.RushPick:
                RushPicked(ui, pos);
                break;
            case Mode.None or Mode.Searching when !ui.MenuOpen:
                GoToSpawn(ui, pos);
                break;
            case Mode.PingTest when plugin.Searching:
                player.PrintToChat(" UtilityFinder: wait until the search is done, a real grenade would disturb it.");
                break;
            case Mode.PingTest:
                TestDetonate(ui, pos);
                break;
        }
    }

    /// <summary>
    /// First ping: a point. Every further one continues a line, and pinging the first point again closes it into an
    /// area. The mode stays on until the area is closed or the player holds E.
    /// </summary>
    private void AddTargetPoint(PlayerUi ui, Vector3 pos)
    {
        if (S.Radius <= 0) S.Radius = CurrentRadius();
        if (S.Nade == NadeType.Flash)
        {
            S.SetTarget(pos);
            ui.Mode = Mode.None;
            Changed("Target set.");
            Resume(ui, WizardFlash);
            return;
        }
        if (ui.NewTarget || !S.HasTarget)
        {
            S.SetTarget(pos);
            ui.NewTarget = false;
            Changed(S.Nade == NadeType.Molly ? "Spot to burn set. Ping more to draw a line or an area of players, or hold E for the next step."
                : "Target set. Ping again to draw a line, or hold E for its size and the next step.");
            return;
        }
        if (S.TargetPoints.Count == 0) S.TargetPoints = [S.Target!.Value];
        var pts = S.TargetPoints;
        if (pts.Count >= 3)
        {
            // small targets (a ledge) need their corners close together: "the first point again" scales with the outline
            var first = pts[0].V3();
            float near = Math.Clamp(pts.Max(p => Vector3.Distance(p.V3(), first)) * 0.2f, 10f, 32f);
            if (Vector3.Distance(first, pos) < near)
            {
                S.TargetClosed = true;
                UpdateTargetMiddle();
                ui.Mode = Mode.None;
                Changed($"Target area closed ({pts.Count} corners).");
                SizeTarget(ui);
                return;
            }
        }
        if (Vector3.Distance(pts[^1].V3(), pos) < 4f) return; // the same ping twice
        pts.Add(pos);
        S.TargetClosed = false;
        UpdateTargetMiddle();
        Changed();
    }

    private void UndoTargetPoint(PlayerUi ui)
    {
        if (S.TargetPoints.Count > 2)
        {
            S.TargetPoints.RemoveAt(S.TargetPoints.Count - 1);
            S.TargetClosed = false;
            UpdateTargetMiddle();
        }
        else if (S.TargetPoints.Count == 2) S.SetTarget(S.TargetPoints[0]);
        else { S.SetTarget(null); ui.NewTarget = true; }
        Changed();
    }

    /// <summary>Target (timing, test pops) is the middle of the drawn line or area.</summary>
    private void UpdateTargetMiddle()
    {
        if (S.TargetPoints.Count == 1) S.Target = S.TargetPoints[0]; // a line edited down to one point
        if (S.TargetPoints.Count >= 2 && Shape() is { } t) S.Target = t.Center;
    }

    private void ToggleSpawn(SpawnSpot spawn)
    {
        bool had = S.Spawns.RemoveAll(p => p.Name == spawn.Name) > 0;
        if (!had) S.Spawns.Add(new ThrowSpawn { Name = spawn.Name, At = spawn.Feet });
        Changed($"Spawn {spawn.Name} {(had ? "taken out" : "chosen")}. {S.Spawns.Count} chosen.");
    }

    private ThrowArea? CurrentArea() => S.Areas.LastOrDefault(a => !a.Closed);

    private void AddCorner(PlayerUi ui, Vector3 pos)
    {
        var area = CurrentArea();
        if (area is null) { area = new ThrowArea(); S.Areas.Add(area); }
        // Pings on walls: on the floor below.
        pos = FloorSpot(pos, LiveEye(ui));
        if (area.Corners.Count >= 3 && Vector3.Distance(area.Corners[0].V3(), pos) < 32f)
        {
            area.Closed = true;
            ui.Mode = Mode.None;
            Changed($"Throw area {S.Areas.Count} closed ({area.Corners.Count} corners).");
            Resume(ui, WizardAreas);
            return;
        }
        area.Corners.Add(pos);
        Changed();
    }

    private static bool EditsCorners(PlayerUi ui) => ui.Mode is Mode.EditPoints;

    /// <summary>Starts adding or deleting points of a throw area, or of the target (area null).</summary>
    private void EditPoints(PlayerUi ui, ThrowArea? area)
    {
        ui.Editing = area;
        ui.EditTarget = area is null;
        // a target that is one point: its point is the first of a line
        if (area is null && S.TargetPoints.Count == 0 && S.Target is { } t) S.TargetPoints = [t];
        ui.Corners.Clear();
        Do(ui, Mode.EditPoints);
        RedrawSetup(); // numbers on its points
    }

    /// <summary>The points being edited; null when they are gone (the setup was replaced meanwhile).</summary>
    private List<V>? EditedPoints(PlayerUi ui)
        => ui.EditTarget ? (S.TargetPoints.Count >= 1 ? S.TargetPoints : null) : ui.Editing is { } a && S.Areas.Contains(a) ? a.Corners : null;

    private int MinPoints(PlayerUi ui) => ui.EditTarget && !S.TargetClosed ? 1 : 3;

    private string EditName(PlayerUi ui)
        => ui.EditTarget ? (S.TargetClosed ? "Target area" : "Target line") : $"Throw area {S.Areas.IndexOf(ui.Editing!) + 1}";

    /// <summary>A ping while the points of an outline are edited: a new point there. The mode stays on for more.</summary>
    private void EditCorner(PlayerUi ui, Vector3 pos)
    {
        if (EditedPoints(ui) is not { } pts) { ui.Mode = Mode.None; RedrawSetup(); return; }
        // throw areas lie on the floor; the target is where the ping is (a ledge, a wall)
        if (!ui.EditTarget) pos = FloorSpot(pos, LiveEye(ui));
        var before = pts.ToList();
        AreaEdit.Add(pts, pos, closed: !ui.EditTarget || S.TargetClosed);
        PointsChanged(ui, before);
    }

    /// <summary>Right click while the points of an outline are edited: deletes the one the crosshair is on (also one in a wall).</summary>
    private void DeleteAimed(PlayerUi ui, CCSPlayerPawn pawn)
    {
        if (EditedPoints(ui) is not { } pts) { ui.Mode = Mode.None; RedrawSetup(); return; }
        if (LiveEye(ui) is not { } eye) return;
        // the point or its number, whichever the crosshair is closer to
        var spots = pts.Select(p => (Vector3)p + new Vector3(0, 0, 4f)).Concat(ui.NumberSpots.Count == pts.Count ? ui.NumberSpots : []).ToList();
        int at = AreaEdit.Aimed(spots, eye, MathUtil.Forward(pawn.EyeAngles.X, pawn.EyeAngles.Y));
        if (at >= 0) at %= pts.Count;
        if (at < 0) { ui.Player.PrintToChat(" UtilityFinder: aim at a point (its number) and right click to delete it."); return; }
        if (pts.Count <= MinPoints(ui))
        {
            ui.Player.PrintToChat($" UtilityFinder: it needs {MinPoints(ui)} points." + (ui.EditTarget ? "" : " To remove all of it: hold E, Delete this area."));
            return;
        }
        var before = pts.ToList();
        pts.RemoveAt(at);
        PointsChanged(ui, before);
    }

    private void PointsChanged(PlayerUi ui, List<V> before)
    {
        ui.Corners.Push(before);
        if (ui.EditTarget) UpdateTargetMiddle();
        Changed();
    }

    /// <summary>A ping on the floor, or on a wall: on the floor below it, a little away from the wall so its mark can be seen.</summary>
    private Vector3 FloorSpot(Vector3 pos, Vector3? eye)
    {
        if (eye is { } e && Walls is { } view) pos = Ground.Before(view, pos, e);
        var bvh = plugin.MapStore.PlayerBvh;
        if (bvh?.FloorBelow(pos + new Vector3(0, 0, 4), 300) is { } z) pos.Z = z;
        if (Draw.Solid is { } ray && bvh is not null)
        {
            var moved = Ground.Place(ray, pos + new Vector3(0, 0, 10f), 4f, 12f).at;
            if (bvh.FloorBelow(moved, 40) is { } z2 && MathF.Abs(z2 - pos.Z) < 18f) pos = moved with { Z = z2 };
        }
        return pos;
    }

    private void UndoCorner(PlayerUi ui)
    {
        var area = CurrentArea();
        if (area is null || area.Corners.Count == 0) return;
        area.Corners.RemoveAt(area.Corners.Count - 1);
        Changed();
    }

    private void EditViews(PlayerUi ui)
    {
        ui.ViewsBefore.Clear();
        Do(ui, Mode.FlashViews);
    }

    /// <summary>Right click while viewpoints are edited: deletes the one the crosshair is on (its eye or its sign).</summary>
    private void DeleteAimedView(PlayerUi ui, CCSPlayerPawn pawn)
    {
        if (LiveEye(ui) is not { } eye || S.FlashViews.Count == 0) return;
        var spots = S.FlashViews.Select(v => v.Eye.V3()).Concat(S.FlashViews.Select(v => v.Eye.V3() + new Vector3(0, 0, 12f))).ToList();
        int at = AreaEdit.Aimed(spots, eye, MathUtil.Forward(pawn.EyeAngles.X, pawn.EyeAngles.Y));
        if (at < 0) { ui.Player.PrintToChat(" UtilityFinder: aim at a viewpoint (its line or sign) and right click to delete it."); return; }
        at %= S.FlashViews.Count;
        var name = ViewName(at);
        ui.ViewsBefore.Push(S.FlashViews.ToList());
        S.FlashViews.RemoveAt(at);
        SuggestFlashPoint();
        Changed($"Viewpoint {name} deleted.");
    }

    private void AddFlashView(PlayerUi ui, CCSPlayerPawn pawn)
    {
        ui.ViewsBefore.Push(S.FlashViews.ToList());
        var eye = pawn.AbsOrigin!.ToV3() + new Vector3(0, 0, pawn.ViewOffset.Z);
        S.FlashViews.Add(new Viewpoint { Eye = eye, Pitch = pawn.EyeAngles.X, Yaw = pawn.EyeAngles.Y });
        SuggestFlashPoint();
        Changed($"Viewpoint {ViewName(S.FlashViews.Count - 1)} added. Flash point updated.");
    }

    /// <summary>
    /// Place the flash point: one viewpoint → on its crosshair line (pulled in front of walls);
    /// several → the point that every viewpoint can see and that blinds the least blinded one the longest.
    /// </summary>
    public void SuggestFlashPoint()
    {
        if (S.FlashViews.Count == 0) { S.Target = null; return; }
        var bvh = plugin.MapStore.SightBvh;
        Vector3 OnLine(Viewpoint v, float dist)
        {
            var dir = MathUtil.Forward(v.Pitch, v.Yaw);
            if (bvh?.Raycast(v.Eye.V3(), dir, dist) is { } hit) dist = MathF.Max(32f, hit - 24f);
            return v.Eye.V3() + dir * dist;
        }

        if (S.FlashViews.Count == 1)
        {
            S.Target = OnLine(S.FlashViews[0], Cfg.FlashDefaultDistance);
            return;
        }

        var seeds = S.FlashViews.Select(v => OnLine(v, Cfg.FlashDefaultDistance)).ToList();
        var center = seeds.Aggregate(Vector3.Zero, (a, b) => a + b) / seeds.Count;
        Vector3 best = center;
        float bestCost = float.MaxValue;
        for (int ix = -3; ix <= 3; ix++)
        for (int iy = -3; iy <= 3; iy++)
        for (int iz = -2; iz <= 2; iz++)
        {
            var p = center + new Vector3(ix * 48, iy * 48, iz * 48);
            float cost = 0;
            bool ok = true;
            foreach (var v in S.FlashViews)
            {
                if (bvh is not null && !bvh.LineOfSight(v.Eye.V3(), p)) { ok = false; break; }
                // the one blinded the shortest counts; the angle only matters in steps, so a little for staying away from the next one
                cost = MathF.Max(cost, 10f - BlindAt(v, p).Total + 0.01f * MathUtil.AngleBetween(MathUtil.Forward(v.Pitch, v.Yaw), p - v.Eye.V3()));
            }
            if (ok && cost < bestCost) { bestCost = cost; best = p; }
        }
        S.Target = best;
    }

    private void StartFlashMove(PlayerUi ui)
    {
        var pawn = ui.Player.PlayerPawn.Value;
        if (pawn is null || S.Target is null) return;
        var eye = pawn.AbsOrigin!.ToV3() + new Vector3(0, 0, pawn.ViewOffset.Z);
        ui.FlashBackup = S.Target;
        ui.FlashDist = Vector3.Distance(eye, S.Target.Value.V3());
        ui.FlashHeight = 0;
        ui.Mode = Mode.FlashMove;
        ui.Path.Close(ui.Selected, keep: true);
        ui.MenuOpen = false;
        RemovePanel(ui);
        SetFrozen(ui, true);
    }

    private int _moveRedraw;

    private void UpdateFlashMove(PlayerUi ui, CCSPlayerPawn pawn)
    {
        var b = ui.Player.Buttons;
        if ((b & PlayerButtons.Forward) != 0) ui.FlashDist += 4f;
        if ((b & PlayerButtons.Back) != 0) ui.FlashDist = MathF.Max(32f, ui.FlashDist - 4f);
        var eye = pawn.AbsOrigin!.ToV3() + new Vector3(0, 0, pawn.ViewOffset.Z);
        var p = eye + MathUtil.Forward(pawn.EyeAngles.X, pawn.EyeAngles.Y) * ui.FlashDist;
        if ((b & PlayerButtons.Jump) != 0) ui.FlashHeight += 3f;
        if ((b & PlayerButtons.Duck) != 0) ui.FlashHeight -= 3f;
        p.Z += ui.FlashHeight;
        S.Target = p;
        if (++_moveRedraw % 4 == 0) RedrawSetup();
    }

    public void TestDetonate(PlayerUi ui, Vector3 pos)
    {
        var pawn = ui.Player.PlayerPawn.Value;
        var (start, vel) = S.Nade switch
        {
            NadeType.Smoke => (pos + new Vector3(0, 0, 8), new Vector3(0, 0, -50)), // must move to get throw physics
            NadeType.Molly => (pos + new Vector3(0, 0, 24), new Vector3(0, 0, -300)),
            _ => (S.Nade == NadeType.Flash && S.Target is { } t && Vector3.Distance(t.V3(), pos) < 1 ? pos : pos + new Vector3(0, 0, 8), Vector3.Zero),
        };
        CBaseCSGrenadeProjectile? proj = null;
        if (S.Nade == NadeType.Smoke)
        {
            proj = NativeGrenades.Smoke(start, vel, pawn); // the only kind of smoke that actually pops
            if (proj is not null) { proj.Globalname = "utilityfinder_test"; return; }
            plugin.Logger.LogWarning("Native smoke factory unavailable (CS2 update?); test smoke will not pop.");
        }
        proj = Simulator.SpawnProjectile(S.Nade, start, vel, pawn, "utilityfinder_test", S.Side == Side.CT);
        if (proj is null) return;
        if (S.Nade is NadeType.HE or NadeType.Flash) proj.DetonateTime = Server.CurrentTime + 0.1f;
        else plugin.Simulator.UseThrowPhysics(proj, start);
    }

    // ================================================================ throwing for the player

    /// <summary>A real grenade of this lineup, launched from its spot as the throw model says the throw goes.</summary>
    private void ThrowLineup(PlayerUi ui, LineupResult r)
    {
        var (pos, vel) = plugin.Model.Launch(r.Spec);
        if (ThrowReal(ui, F.Nade, pos, vel, F.Side == Side.CT)) ui.Player.PrintToChat($" UtilityFinder: #{Number(r)} thrown from its spot.");
    }

    /// <summary>
    /// The player's last grenade again. Each player has their own (friends on the server too), so it is thrown from the
    /// recorded launch; only when there is none yet (after a reload) does the game's sv_rethrow_last_grenade do it, which
    /// throws the last grenade of anyone on the server.
    /// </summary>
    private void Rethrow(PlayerUi ui)
    {
        if (ui.LastThrow is { } last) { ThrowReal(ui, last.Nade, last.Pos, last.Vel, last.Incendiary); return; }
        if (plugin.Searching) { ui.Player.PrintToChat(" UtilityFinder: wait until the search is done, a real grenade would disturb it."); return; }
        Server.ExecuteCommand("sv_rethrow_last_grenade");
        ui.Player.PrintToChat(" UtilityFinder: no throw of yours recorded yet: the game rethrew the server's last grenade.");
    }

    /// <summary>A real grenade with the game's physics that pops as usual. False: not now (a search is running).</summary>
    private bool ThrowReal(PlayerUi ui, NadeType nade, Vector3 pos, Vector3 vel, bool incendiary)
    {
        if (plugin.Searching) { ui.Player.PrintToChat(" UtilityFinder: wait until the search is done, a real grenade would disturb it."); return false; }
        ui.LastThrow = (nade, pos, vel, incendiary);
        return LaunchReal(nade, pos, vel, ui.Player.PlayerPawn.Value, incendiary) is not null;
    }

    private CBaseCSGrenadeProjectile? LaunchReal(NadeType nade, Vector3 pos, Vector3 vel, CCSPlayerPawn? pawn, bool incendiary)
    {
        if (nade == NadeType.Smoke && NativeGrenades.Smoke(pos, vel, pawn) is { } smoke) { smoke.Globalname = "utilityfinder_test"; return smoke; }
        if (Simulator.SpawnProjectile(nade, pos, vel, pawn, "utilityfinder_test", incendiary) is not { } proj) return null;
        plugin.Simulator.UseThrowPhysics(proj, pos);
        return proj;
    }

    // ================================================================ user throws

    /// <summary>How long the player had taken to line up, per shown lineup: which one it was is known when it lands.</summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<UserThrow, Dictionary<LineupResult, float>> _lineTimes = new();

    /// <summary>The lineup the player was on when they threw: when it lands they may be on another.</summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<UserThrow, LineupResult> _threwOn = new();

    public void OnUserThrown(UserThrow t)
    {
        if (For(t.Player).Active is { } threwOn) _threwOn.AddOrUpdate(t, threwOn);
        For(t.Player).LastThrow = (t.Nade, t.StartPos, t.StartVel, t.Incendiary);
        _lineTimes.AddOrUpdate(t, For(t.Player).Clock.Threw(Server.CurrentTime));
        // Every real throw is recorded with what the throw model predicted (replaces manual calibration).
        var s = t.Snap;
        float eyeAboveFloor = plugin.MapStore.PlayerBvh?.FloorBelow(s.Feet + new Vector3(0, 0, 4), 200) is { } floor ? s.Eye.Z - floor : float.NaN;
        var e = plugin.Throws.Record(plugin.Session.Map, t, plugin.Model, eyeAboveFloor);
        plugin.Logger.LogInformation(
            "[UF throw] {Nade} {Stance} strength {Str:0.00} player vel {PV} | launch vel {AV} predicted {PrV} | off by {VE:0.0} u/s, start off by {PE:0.0} u",
            t.Nade, s.OnGround ? (s.Velocity.Length() > 1 ? "moving" : "standing")
                : float.IsFinite(e.SinceJumpPoint) ? $"rising, {e.SinceJumpPoint:0.000} s after the jumpthrow point" : "in air",
            s.Strength, Fmt(s.Velocity),
            Fmt(t.StartVel), Fmt((Vector3)e.PredictedVel), e.VelError, e.PosError);
        if (For(t.Player) is { CheckedFor: { } c } ui)
            plugin.Logger.LogInformation("[UF throw] the readout for #{N} {Tech} {Click} said {Verdict}, {Hit} of {Of}, at {At}, for feet {F} pitch {P:0.000} yaw {Y:0.000}; thrown at feet {F2} pitch {P2:0.000} yaw {Y2:0.000}",
                Number(c.R), c.R.Tech, c.R.Click, ui.Check.Verdict, ui.Check.Landed, ui.Check.Of, Fmt(ui.Check.At), Fmt(c.Feet), c.Pitch, c.Yaw, Fmt(s.Feet), s.Pitch, s.Yaw);
        LogSpeedUp(s);
        // Optional developer check of the simulator (verified exact on 2026-12-13): throw a copy with the same start.
        if (Cfg.TwinCheck) _ = TwinAsync(t);
    }

    /// <summary>
    /// A moving jumpthrow from standing still: the real speed-up (ground speed per tick from the last standstill to the
    /// jump) next to the model's (ThrowModel.TakeoffSpeed), to check it.
    /// </summary>
    private void LogSpeedUp(PlayerSnap s)
    {
        if (s.History is not { Count: > 3 } h) return;
        static float Hz(Vector3 v) => MathF.Sqrt(v.X * v.X + v.Y * v.Y);
        int jump = -1;
        for (int i = 1; i < h.Count; i++)
            if (h[i].Vel.Z > 100f && h[i - 1].Vel.Z <= 100f) { jump = i; break; }
        if (jump < 1) return;
        int still = -1;
        for (int i = jump - 1; i >= 0; i--)
            if (Hz(h[i].Vel) < 2f) { still = i; break; }
        if (still < 0 || jump - still < 2) return;
        float dist = MathUtil.Horizontal(h[jump - 1].Eye - h[still].Eye);
        float vReal = Hz(h[jump - 1].Vel);
        var speeds = string.Join(" ", Enumerable.Range(still, jump - still).Select(i => Hz(h[i].Vel).ToString("0")));
        var tech = vReal > ThrowModelWalkLimit ? Technique.RunJumpThrow : Technique.WalkJumpThrow;
        plugin.Logger.LogInformation(
            "[UF speedup] {Ticks} ticks, {Dist:0.0} u from standing to the jump, speed at the jump {V:0.0} u/s (model {Tech}: {M:0.0}) | per tick: {Speeds}",
            jump - still, dist, vReal, tech == Technique.WalkJumpThrow ? "walk" : "run", plugin.Model.TakeoffSpeed(tech, dist), speeds);
    }

    private const float ThrowModelWalkLimit = 130f;

    private readonly Dictionary<UserThrow, TaskCompletionSource<Vector3>> _realLanding = [];

    private async Task TwinAsync(UserThrow t)
    {
        var real = new TaskCompletionSource<Vector3>();
        _realLanding[t] = real;
        try
        {
            var twin = plugin.Simulator.Run(t.Nade, t.StartPos, t.StartVel, keepPath: true, owner: t.Player.PlayerPawn.Value);
            var a = await twin;
            var b = await real.Task;
            // Diagnostics for the simulator check (read with the launcher's "Copy server log").
            plugin.Logger.LogInformation(
                "[UF twin] {Nade} start {P} vel {V} | real landed {B} | twin {State} at {A} | off by {D:0.0} u\n" +
                "    physics real: {RP} | twin: {TP}\n    path (ticks after spawn) {Paths}",
                t.Nade, Fmt(t.StartPos), Fmt(t.StartVel), Fmt(b), a.Detonated ? "landed" : "timed out", Fmt(a.Position),
                Vector3.Distance(a.Position, b), t.Physics, a.Physics, ComparePaths(t.Path, a.Path));
        }
        catch (OperationCanceledException) { }
        finally { _realLanding.Remove(t); }
    }

    /// <summary>Real vs simulated position at a few moments, to see where the two flights split.</summary>
    private static string ComparePaths(IReadOnlyList<Vector3> real, IReadOnlyList<Vector3>? sim)
    {
        if (sim is null || real.Count == 0 || sim.Count == 0) return "(no path)";
        int wait = 0;
        while (wait + 1 < sim.Count && Vector3.Distance(sim[wait + 1], sim[0]) < 0.5f) wait++;
        // The two recordings start at different moments after their spawns: align them on the copy sample
        // closest to the first real sample, then compare at equal flight times.
        int shift = 0;
        float best = float.MaxValue;
        for (int j = 0; j < Math.Min(sim.Count, 8); j++)
        {
            float d = Vector3.Distance(sim[j], real[0]);
            if (d < best) { best = d; shift = j; }
        }
        var parts = new List<string> { $"copy waited {wait} tick(s) before moving; aligned by {shift} tick(s)" };
        foreach (int i in new[] { 0, 1, 2, 4, 8, 16, 32, 64, 128, 256 })
        {
            if (i >= real.Count || i + shift >= sim.Count) break;
            parts.Add(FormattableString.Invariant(
                $"t{i}: real {Fmt(real[i])} sim {Fmt(sim[i + shift])} gap {Vector3.Distance(real[i], sim[i + shift]):0.0}"));
        }
        return string.Join("\n      ", parts);
    }

    private static string Fmt(Vector3 v) => FormattableString.Invariant($"({v.X:0.0} {v.Y:0.0} {v.Z:0.0})");

    public void OnUserDetonated(UserThrow t, Vector3 pos)
    {
        if (_realLanding.TryGetValue(t, out var tcs)) tcs.TrySetResult(pos);
        var ui = For(t.Player);
        if (t.Nade == S.Nade && Shape() is { } shape)
        {
            var feet2 = new Vector2(t.Snap.Feet.X, t.Snap.Feet.Y);
            bool inArea = S.ClosedAreas.Any(a => MathUtil.PointInPolygon(feet2, a.Corners.Select(c => new Vector2(c.X, c.Y)).ToList()));
            plugin.Logger.LogInformation(
                "[UF throw] {Nade} landed at {Pos}: {Miss:0.0} u from the target ({R}), thrown from ({X:0} {Y:0}) {Area}",
                t.Nade, Fmt(pos), shape.Distance(pos), shape.Describe(), t.Snap.Feet.X, t.Snap.Feet.Y,
                inArea ? "inside a throw area" : "outside the throw areas");
        }
        switch (ui.Mode)
        {
            case Mode.PingTarget when t.Nade == S.Nade && !ui.NewTarget && S.HasTarget:
                AddTargetPoint(ui, pos);
                break;
            case Mode.PingTarget when t.Nade == S.Nade:
                S.SetTarget(pos);
                ui.NewTarget = false;
                if (S.Radius <= 0) S.Radius = CurrentRadius();
                ui.Mode = Mode.None;
                Changed("Target set where your nade landed.");
                SizeTarget(ui);
                break;
            case Mode.None when t.Nade == F.Nade && LineupMatch.Thrown(ui.Shown, t.Snap.Feet, t.Snap.Pitch, t.Snap.Yaw,
                !t.Snap.OnGround, t.Snap.Ducking, _threwOn.TryGetValue(t, out var meant) ? meant : ui.Active ?? ui.Picked) is { } r:
            {
                bool hit = LandsFor(r)(pos);
                float aimOff = MathUtil.AngleBetween(MathUtil.Forward(t.Snap.Pitch, t.Snap.Yaw), MathUtil.Forward(r.Pitch, r.Yaw));
                float posOff = MathUtil.Horizontal(t.Snap.Feet - r.Feet.V3());
                var took = "";
                if (_lineTimes.TryGetValue(t, out var times) && times.TryGetValue(r, out float seconds))
                {
                    took = FormattableString.Invariant($" Lined up in {ChatColors.Gold}{seconds:0.0} s{ChatColors.Default}{(hit ? "" : " (a miss doesn't count)")}.");
                    if (hit) { r.AddLineupTime(TimesOf(ui), seconds); plugin.SaveSession(); }
                }
                ui.Player.PrintToChat($" UtilityFinder: #{Number(r)} {(hit ? $"{ChatColors.Green}Hit" : $"{ChatColors.Red}Miss")}{ChatColors.Default}, " +
                                      $"{Vector3.Distance(pos, r.Detonation.V3()):0} u from where it lands. Your aim was {aimOff:0.00}° and your spot {posOff:0.0} u from the lineup's.{took}");
                ui.Player.GiveNamedItem(F.Nade.WeaponName(F.Side));
                break;
            }
        }
    }

    // ================================================================ drawing the setup

    /// <summary>A number the player editing saw is behind something by now.</summary>
    private bool NumberHidden(PlayerUi ui, Vector3 eye, Vector3 from)
        => Server.TickCount % 8 == 0 && Vector3.Distance(eye, from) > 6f && Walls is { } ray && ui.NumberSpots.Any(p => !Ground.Visible(ray, p, eye));

    /// <summary>
    /// What hides a number: what stops bullets, and what stops players. Some walls that are drawn are only in the second
    /// (Dust2, beside the garage at T Spawn), so a number behind them counted as seen.
    /// </summary>
    private Ray? Walls => Draw.Solid is { } s ? plugin.MapStore.PlayerBvh is { } b ? Ground.Both(s, (o, d, max) => b.Raycast(o, d, max)) : s : null;

    /// <summary>A point of an outline where players find it, in front of the wall when it is inside one.</summary>
    private Vector3 OpenPoint(Vector3 at) => Walls is { } ray && plugin.MapStore.Nav is { } nav ? Ground.Open(ray, at, nav.Centers) : at;

    /// <summary>
    /// Numbers on the points of the outlines being edited, where the player editing it sees them: above a box in between,
    /// beside a wall, on a pole down to the point. Placed again when the player has moved 40 u.
    /// </summary>
    private void DrawEditNumbers()
    {
        Draw.Clear("editnums");
        foreach (var u in _players.Values.Where(EditsCorners).ToList())
        {
            if (EditedPoints(u) is not { } pts) continue;
            var eye = LiveEye(u);
            u.NumbersFrom = eye;
            u.NumberSpots = [];
            for (int k = 0; k < pts.Count; k++)
            {
                var mark = Draw.MarkAt(OpenPoint(pts[k].V3()));
                var at = Walls is { } ray && eye is { } e ? Ground.Seen(ray, mark, e) ?? Ground.Seen(Draw.Solid!, mark, e) : null;
                var label = at ?? mark + new Vector3(0, 0, 18f);
                u.NumberSpots.Add(label);
                Draw.Line("editnums", mark + new Vector3(0, 0, 1f), label - new Vector3(0, 0, 5f), Draw.AreaOpen, 0.5f);
                Draw.Label("editnums", label, $"{k + 1}", Draw.AreaOpen, 9f, 2.2f);
            }
        }
    }

    /// <summary>The target in red: a circle, a line with its width, or an outline.</summary>
    private void DrawTarget(Vector3 middle)
    {
        const float width = 0.5f, deg = 0.035f, drop = 12f; // thin, and flat where the target is a ledge
        if (Shape() is { Spots: { } spots, Drawn: { } drawn } fire)
        {
            // a molotov: the players to burn, and where it should land
            if (drawn.Kind != TargetKind.Point)
                Draw.GroundOutline("setup", drawn.Points, Draw.Target, drawn.Kind == TargetKind.Area, width, deg, drop, 2f,
                    _players.Values.Any(u => (EditsCorners(u) && u.EditTarget) || u.Mode == Mode.PingTarget) ? Draw.AreaOpen : null);
            if (drawn.Kind != TargetKind.Area || spots.Count <= 12)
                foreach (var s in spots) PlayerBox("setup", s, Draw.Target, width, deg);
            if (fire.Landing is { } land)
            {
                // where a fire that starts there burns every spot, in this map's walls and corridors
                float level = land.Best >= 0.9f ? 0.9f : fire.Accept;
                foreach (var c in land.Levels.Where(l => l.P.Max() >= level).Take(6).SelectMany(l => Fire.Contours(l, level, 4f)))
                    for (int i = 0; i + 1 < c.Count; i++) Draw.GroundLine("setup", c[i], c[i + 1], Draw.AreaOpen, width, deg, drop);
                Draw.Label("setup", fire.Center + new Vector3(0, 0, 14), $"land here: {level * 100:0}%+", Draw.AreaOpen, 9f, 1.4f);
            }
            else Draw.GroundCircle("setup", fire.Center, fire.Radius, Draw.AreaOpen, width, deg, drop);
            Draw.Label("setup", middle + new Vector3(0, 0, 40), $"must burn ({Fire.Name(fire.Incendiary)})", Draw.Target, 14f);
            return;
        }
        if (S.Nade == NadeType.HE) DrawBlast("setup", middle);
        if (Shape() is not { Kind: not TargetKind.Point } shape)
        {
            Draw.GroundCircle("setup", middle, CurrentRadius(), Draw.Target, width, deg, drop);
            Draw.Corner("setup", middle, Draw.Target, 2f);
            Draw.Label("setup", middle + new Vector3(0, 0, 24), "target", Draw.Target, 14f);
            return;
        }
        var pts = shape.Points;
        bool area = shape.Kind == TargetKind.Area;
        // corner marks in proportion to the outline: a target on a ledge can be 8 u wide
        float shortest = Enumerable.Range(0, pts.Count - 1).Min(i => Vector3.Distance(pts[i], pts[i + 1]));
        bool editing = _players.Values.Any(u => (EditsCorners(u) && u.EditTarget) || u.Mode == Mode.PingTarget);
        Draw.GroundOutline("setup", pts, Draw.Target, area, width, deg, drop, Math.Clamp(shortest * 0.2f, 0.8f, 2.5f), editing ? Draw.AreaOpen : null);
        if (!area)
        {
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                var along = new Vector3(pts[i + 1].X - pts[i].X, pts[i + 1].Y - pts[i].Y, 0);
                if (along.LengthSquared() < 1f) continue;
                along = Vector3.Normalize(along);
                var side = new Vector3(-along.Y, along.X, 0) * shape.Radius;
                Draw.GroundLine("setup", pts[i] + side, pts[i + 1] + side, Draw.Target, width, deg, drop);
                Draw.GroundLine("setup", pts[i] - side, pts[i + 1] - side, Draw.Target, width, deg, drop);
            }
            foreach (var p in pts) Draw.GroundCircle("setup", p, shape.Radius, Draw.Target, width, deg, drop, 16);
        }
        Draw.Label("setup", middle + new Vector3(0, 0, 24), area ? "target area" : "target line", Draw.Target, 14f);
    }

    /// <summary>Where a player stands: the square of their body on the ground.</summary>
    private void PlayerBox(string layer, Vector3 feet, System.Drawing.Color color, float width, float deg)
    {
        const float h = Fire.HalfWidth;
        var c = new[] { new Vector3(-h, -h, 0), new Vector3(h, -h, 0), new Vector3(h, h, 0), new Vector3(-h, h, 0) }.Select(o => feet + o).ToList();
        for (int i = 0; i < 4; i++) Draw.GroundLine(layer, c[i], c[(i + 1) % 4], color, width, deg, 12f);
    }

    /// <summary>The damage levels of an HE, without armor; with armor the health lost is about 0.6 of it.</summary>
    private static readonly (float Hp, System.Drawing.Color Color)[] BlastLevels =
        [(80f, Draw.Bad), (60f, Draw.Path), (40f, Draw.AreaOpen), (20f, Draw.Good)];

    /// <summary>
    /// Spheres around an explosion, one per damage level: a player whose chest is inside loses at least that much health.
    /// Each is a ring around it and two upright rings; its numbers stand on top.
    /// </summary>
    private void DrawBlast(string layer, Vector3 at)
    {
        foreach (var (hp, color) in BlastLevels)
        {
            float r = Blast.Radius(hp);
            void Ring(Func<float, Vector3> p, int n)
            {
                for (int k = 0; k < n; k++) Draw.Line(layer, at + p(k * MathF.Tau / n) * r, at + p((k + 1) * MathF.Tau / n) * r, color, 0.6f, 0.045f);
            }
            Ring(a => new Vector3(MathF.Cos(a), MathF.Sin(a), 0), 28);
            Ring(a => new Vector3(MathF.Cos(a), 0, MathF.Sin(a)), 18);
            Ring(a => new Vector3(0, MathF.Cos(a), MathF.Sin(a)), 18);
            Draw.Label(layer, at + new Vector3(0, 0, r + 6f), $"{hp:0} HP · {Blast.Armored(hp):0} armored", color, 9f, 1.4f);
        }
        DrawBlastGround(layer, at);
    }

    /// <summary>
    /// On the ground, where a standing player really takes each level of damage: walls and ledges cut the lines in where
    /// the spheres (open ground) would promise more.
    /// </summary>
    private void DrawBlastGround(string layer, Vector3 at)
    {
        if (plugin.MapStore.Bvh is not { } walls) return;
        string key = FormattableString.Invariant($"{plugin.MapStore.Map} {at.X:0} {at.Y:0} {at.Z:0}");
        if (!_blastLines.TryGetValue(key, out var lines))
        {
            var ground = Blast.Ground(at, walls);
            // only where cover takes something within the 20 HP sphere: in the open the lines would just repeat the spheres
            bool covered = Enumerable.Range(0, ground.P.Length).Any(k =>
            {
                var feet = ground.Point(k % ground.W, k / ground.W, ground.Z[k]);
                float open = Blast.Damage(at, feet);
                return open >= 20f && ground.P[k] * 100f < open - 3f;
            });
            lines = covered ? BlastLevels.Select(l => (l.Hp, l.Color, Fire.Contours(ground, l.Hp / 100f, 8f))).ToList() : [];
            if (_blastLines.Count > 32) _blastLines.Clear();
            _blastLines[key] = lines;
        }
        foreach (var (_, color, contours) in lines)
            foreach (var c in contours)
                for (int i = 0; i + 1 < c.Count; i++) Draw.GroundLine(layer, c[i], c[i + 1], color, 0.4f, 0.035f, 24f);
    }

    private readonly Dictionary<string, List<(float Hp, System.Drawing.Color Color, List<List<Vector3>> Lines)>> _blastLines = [];

    /// <summary>
    /// A molotov lineup's fires: on the ground, where nine of ten of them burn (red) and where half of them do (yellow);
    /// each spot to burn in green when the fire reached it nine times of ten, else in red.
    /// </summary>
    private void DrawFireChance(string layer, LineupResult r)
    {
        if (r.Fires is not { Count: > 0 } packed) return;
        var fires = packed.Select(f => (IReadOnlyList<Vector3>)Fire.Unpack(f)).ToList();
        if (!_fireLines.TryGetValue(r, out var lines))
        {
            var map = Fire.Chance(fires, r.Incendiary, clear: plugin.MapStore.Bvh is { } walls ? walls.LineOfSight : null);
            lines = map is null ? [] : [(0.9f, Fire.Contours(map, 0.9f)), (0.5f, Fire.Contours(map, 0.5f))];
            _fireLines.AddOrUpdate(r, lines);
        }
        foreach (var (level, contours) in lines)
        {
            var color = level >= 0.9f ? Draw.Bad : Draw.AreaOpen;
            foreach (var c in contours)
                for (int i = 0; i + 1 < c.Count; i++) Draw.GroundLine(layer, c[i], c[i + 1], color, 0.5f, 0.04f, 24f);
            if (contours.OrderByDescending(c => c.Count).FirstOrDefault() is { } longest)
                Draw.Label(layer, longest[longest.Count / 2] + new Vector3(0, 0, 10f), $"burns {level * 100:0}%", color, 8f, 1.4f);
        }
        if (Shape(F) is { Spots: { } spots, Drawn: { } drawn } && (drawn.Kind != TargetKind.Area || spots.Count <= 12))
            foreach (var s in spots)
                PlayerBox(layer, s, fires.Count(f => Fire.Burns(f, s, r.Incendiary, plugin.MapStore.Bvh is { } walls ? walls.LineOfSight : null)) >= fires.Count * 0.9f ? Draw.Good : Draw.Bad, 0.5f, 0.04f);
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<LineupResult, List<(float, List<List<Vector3>>)>> _fireLines = new();

    public void RedrawSetup()
    {
        Draw.Clear("setup");
        DrawSpawns();
        DrawEditNumbers();
        if (S.Target is { } tv)
        {
            var t = tv.V3();
            if (S.Nade == NadeType.Flash)
            {
                Draw.Cross("setup", t, 10f, Draw.Target, 2f);
                bool none = F.FlashNext.Count > 0 && Same(F.FlashAsked, S.Target);
                bool choosing = S.Id == F.Id && (none || Same(F.OwnPoint, S.Target) || F.Choices.Any(c => Same(c.Point, S.Target)));
                Draw.Label("setup", t + new Vector3(0, 0, 16), none ? "nothing pops here" : "flash point", Draw.Target);
                if (choosing)
                    foreach (var (p, i) in F.Choices.Select((p, i) => (p, i)))
                    {
                        if (Same(p.Point, S.Target)) continue;
                        Draw.Cross("setup", p.Point.V3(), 10f, Draw.Good, 2f);
                        Draw.Label("setup", p.Point.V3() + new Vector3(0, 0, 16), $"next best #{i + 1}{(IsFound(p) ? " (your results)" : "")}: {p.Away:0} u", Draw.Good);
                    }
                var bvh = plugin.MapStore.SightBvh;
                for (int i = 0; i < S.FlashViews.Count; i++)
                {
                    var v = S.FlashViews[i];
                    var blind = BlindAt(v, t);
                    var color = BlindColor(blind);
                    Draw.Line("setup", v.Eye.V3(), t, color, 0.8f);
                    Draw.Label("setup", Vector3.Lerp(v.Eye.V3(), t, 0.4f) + new Vector3(0, 0, 6), LineupText.OnLine(blind), color, 9f); // nearer the eye: at the flash the lines meet
                    Draw.Label("setup", v.Eye.V3() + new Vector3(0, 0, 12), $"{ViewName(i)}: {LineupText.Blind(blind)}", color);
                }
                foreach (var team in S.TeamSpots)
                {
                    var eye = team.V3() + new Vector3(0, 0, 64);
                    bool sees = (bvh?.LineOfSight(eye, t) ?? true);
                    Draw.GroundCircle("setup", team.V3(), 16f, sees ? Draw.Bad : Draw.Team, 0.7f, 0.04f);
                    if (sees) Draw.Label("setup", eye + new Vector3(0, 0, 10), $"teammate: up to {LineupText.OnLine(FlashBlind.At(Vector3.Distance(eye, t), 0))} fully white", Draw.Bad);
                }
            }
            else
            {
                DrawTarget(t);
            }
        }
        foreach (var v in S.FlashViews)
            Draw.Line("setup", v.Eye.V3(), v.Eye.V3() + MathUtil.Forward(v.Pitch, v.Yaw) * 64f, Draw.View, 1f);

        for (int i = 0; i < S.Areas.Count; i++)
        {
            var a = S.Areas[i];
            var pts = a.Corners.Select(c => OpenPoint(c.V3())).ToList();
            Draw.GroundOutline("setup", pts, a.Closed ? Draw.Area : Draw.AreaOpen, a.Closed, 0.7f, 0.04f, ends: Draw.Bad);
            if (pts.Count > 0)
            {
                var c = pts.Aggregate(Vector3.Zero, (x, y) => x + y) / pts.Count;
                Draw.Label("setup", c + new Vector3(0, 0, 30), $"throw area {i + 1}", a.Closed ? Draw.Area : Draw.AreaOpen, 9f);
            }
        }
    }
}
