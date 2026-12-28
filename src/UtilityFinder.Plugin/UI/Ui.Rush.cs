using System.Collections.Concurrent;
using System.Drawing;
using System.Numerics;
using System.Runtime.CompilerServices;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using UtilityFinder.Model;
using UtilityFinder.Render;
using UtilityFinder.Search;
using UtilityFinder.Sim;
using UtilityFinder.Util;

namespace UtilityFinder.UI;

/// <summary>
/// Spawns: their markers, going to one by pinging it, and the rush test (<see cref="RushTest"/>): the player runs from
/// one spawn while a simulated player runs from another, lines up and throws.
/// </summary>
public sealed partial class Ui
{
    // ================================================================ spawn markers

    /// <summary>The spawns a match uses, of both teams, and what the markers were drawn for.</summary>
    private List<SpawnSpot> _allSpawns = [];
    /// <summary>Those of the side that throws.</summary>
    private List<SpawnSpot> _spawns => _allSpawns.Where(p => p.Side == S.Side).ToList();
    private (string Map, float At) _spawnsRead = ("", 0);
    private string _spawnsDrawn = "";

    /// <summary>Looked up in the map again after two seconds at the earliest: drawing can happen many times a second.</summary>
    private List<SpawnSpot> ReadSpawns()
    {
        var (map, at) = _spawnsRead;
        if (map != plugin.Session.Map || Server.CurrentTime < at || Server.CurrentTime - at >= 2f)
        {
            _spawnsRead = (plugin.Session.Map, Server.CurrentTime);
            _allSpawns = [.. plugin.SpawnSpots(Side.T), .. plugin.SpawnSpots(Side.CT)];
        }
        return _spawns;
    }

    /// <summary>Marks where players start in a Premier match, both teams: a ring and its name. The ones chosen to throw from are green.</summary>
    private void DrawSpawns()
    {
        ReadSpawns();
        bool on = Cfg.SpawnMarkers || S.Spawns.Count > 0;
        var key = $"{on} {Cfg.SpawnMarkers} {plugin.Session.Map} {S.Side} {string.Join(" ", _allSpawns.Select(p => $"{p.Name}{p.Feet.Z:0}"))} " + string.Join(",", S.Spawns.Select(p => p.Name));
        if (key == _spawnsDrawn && Draw.Whole("spawns")) return;
        _spawnsDrawn = key;
        Draw.Clear("spawns");
        if (!on) return;
        foreach (var p in _allSpawns)
        {
            bool chosen = p.Side == S.Side && S.Spawns.Any(c => c.Name == p.Name);
            if (!chosen && !Cfg.SpawnMarkers) continue;
            var color = chosen ? Draw.Good : p.Side == Side.T ? Draw.SpawnT : Draw.Team;
            Draw.GroundCircle("spawns", p.Feet, 12f, color, chosen ? 0.9f : 0.6f, chosen ? 0.07f : 0.05f, 12f, 10);
            // beside the ring: above it, it would stand between the eye and the floor for whoever lines up there
            Draw.Label("spawns", p.Feet + new Vector3(20f, 0, 8f), p.Name, color, 7f, 1.6f);
        }
    }

    /// <summary>The spawn markers are always up: whatever took them out of the world, they come back within a second.</summary>
    private void KeepSpawns()
    {
        if (Server.TickCount % 64 == 0 && Draw.Has("spawns") && !Draw.Whole("spawns")) DrawSpawns();
    }

    /// <summary>Everything again that a round start took out of the world.</summary>
    public void RedrawLost()
    {
        RedrawSetup();
        foreach (var ui in _players.Values.Where(u => u.Player.IsValid))
        {
            if (ui.Explained is { } r) { ui.Explained = null; ToggleExplain(ui, r); }
            if (ui.Shown.Count > 0) DrawShown(ui);
        }
        plugin.Logger.LogInformation("[UF draw] a round started, drawn again: {Count}", Draw.Count());
    }

    /// <summary>Pinged without anything to mark: at a spawn marker that means "put me there".</summary>
    private void GoToSpawn(PlayerUi ui, Vector3 pinged)
    {
        if (!Cfg.SpawnMarkers || MatchSpawns.At(_allSpawns, pinged, MatchSpawns.PingReach * 1.5f) is not { } spawn) return;
        plugin.PlaceAt(ui.Player, spawn.Feet, 0, spawn.Yaw);
    }

    // ================================================================ rush test

    /// <summary>The ways to a lineup's spot from the spawns of the side that throws, by spawn name. Worked out once.</summary>
    private readonly ConditionalWeakTable<LineupResult, ConcurrentDictionary<string, RunPath?>> _ways = new();

    private RunPath? WayTo(LineupResult r, string spawn) => _ways.TryGetValue(r, out var ways) ? ways.GetValueOrDefault(spawn) : null;

    /// <summary>Starts working them out; open pages show the times as soon as they are there.</summary>
    private Task FindWays(LineupResult r)
    {
        ReadSpawns();
        if (plugin.MapStore is not { Nav: { } nav, PlayerBvh: { } solid } || _ways.TryGetValue(r, out _)) return Task.CompletedTask;
        var from = _allSpawns.Where(p => p.Side == F.Side).ToList();
        if (from.Count == 0) return Task.CompletedTask; // not read yet: the next look tries again
        var ways = new ConcurrentDictionary<string, RunPath?>();
        _ways.Add(r, ways);
        var spot = LineupMatch.Stand(r);
        return Task.Run(() => Parallel.ForEach(from, new ParallelOptions { MaxDegreeOfParallelism = 3 }, p => ways[p.Name] = RunPath.Find(nav, solid, p.Feet, spot)))
            .ContinueWith(t => Server.NextFrame(() =>
            {
                if (t.IsFaulted) plugin.Logger.LogError(t.Exception, "[UF rush] no ways to the spot");
                foreach (var ui in _players.Values.Where(u => u.MenuOpen && u.Player.IsValid)) Refresh(ui);
            }));
    }

    /// <summary>Until the spot's small area, where lining up starts.</summary>
    private float RunTime(RunPath way) => RunPath.Seconds(MathF.Max(0, way.Length - LineupClock.Area), Cfg.RunSpeed);

    /// <summary>What a player's line-up times are kept by. The host's simply by that name.</summary>
    private static string TimesOf(PlayerUi ui) => ui.Host ? "host" : ui.Key;

    /// <param name="thrower">Who throws: someone who spawns on the spot has lined up before the round starts.</param>
    private (float Seconds, string From) LineTime(PlayerUi ui, LineupResult r, SpawnSpot? thrower)
    {
        float moves = Timing.Moves(r, plugin.Model);
        if (r.SpotKind == SpotKind.Spawn && thrower is { } on && MathUtil.Horizontal(on.Feet - LineupMatch.Stand(r)) < 16f) return (moves, "they spawn on the spot and line up in freeze time; only the moves count");
        return r.LineupTime(TimesOf(ui)) is { } t
            ? (t.Seconds, t.Own ? $"measured, your last {(t.Throws == 1 ? "throw" : $"{t.Throws} throws")} here" : "measured, others' throws here")
            : ((r.AnchoredSides > 0 || r.SpotKind == SpotKind.Corner ? Cfg.SetupAnchored : Cfg.SetupFree) + moves, "a guess, not measured yet");
    }

    private SpawnSpot? SpawnNamed(string? name) => _allSpawns.FirstOrDefault(p => p.Name == name);

    /// <summary>The chosen one; without a choice the only spawn the search was for, if there is one.</summary>
    private SpawnSpot? ThrowerOf(PlayerUi ui) => SpawnNamed(ui.RushThrower ?? (F.Spawns.Count == 1 ? F.Spawns[0].Name : null)) is { } p && p.Side == F.Side ? p : null;

    private MenuPage RushPage(PlayerUi ui)
    {
        var res = plugin.Session.Results;
        if (res.Count == 0) return new MenuPage("Rush test", "No results.", []);
        ui.ResultIndex = Math.Clamp(ui.ResultIndex, 0, res.Count - 1);
        var r = res[ui.ResultIndex];
        if (plugin.MapStore.Nav is null) return new MenuPage("Rush test", "There is no walking data for this map.", []);
        _ = FindWays(r);
        var (thrower, runner) = (ThrowerOf(ui), SpawnNamed(ui.RushRunner));
        var way = thrower is null ? null : WayTo(r, thrower.Name);
        var (line, from) = LineTime(ui, r, thrower);
        var sum = thrower is null ? "You rush from one spawn; a simulated player runs from another to this lineup, lines up and throws. Is it in time?"
            : way is null ? $"Looking for the way from {thrower.Name}…"
            : FormattableString.Invariant($"{thrower.Name}: {RunTime(way):0.0} s run + {line:0.0} s line-up + {r.Flight:0.0} s flight = pops after {RunTime(way) + line + r.Flight:0.0} s.");
        var items = new List<MenuItem>
        {
            new(thrower is null || runner is null ? "Start (choose both spawns first)" : $"Start: go to {runner.Name}", () =>
            {
                if (ThrowerOf(ui) is null) Push(ui, RushThrowerPage);
                else if (SpawnNamed(ui.RushRunner) is null) Push(ui, RushRunnerPage);
                else StartRush(ui, r);
            }, "Puts you on your spawn. The clock starts with your first step, and the thrower runs off at the same moment. A real grenade flies.\nAfterwards: R = again."),
            new($"Thrower's spawn: {thrower?.Name ?? "choose"}", () => Push(ui, RushThrowerPage), "Where the simulated player starts. They take the shortest way with the knife out."),
            new($"Your spawn: {runner?.Name ?? "choose"}", () => Push(ui, RushRunnerPage), "Where you start, on either team."),
        };
        if (r.RushRuns is { Count: > 0 } runs)
            items.Add(new($"Past tests ({runs.Count}): last {runs[0].Short()}", () => Push(ui, RushRunsPage), $"{runs[0].Thrower} throws, rushing from {runs[0].Runner}. {LineupText.Plain(runs[0].Outcome())}"));
        var head = new MenuHead(FormattableString.Invariant($"Line-up time: {line:0.0} s"));
        items.Add(new("Measure it: walk to the spot", () => Practise(ui, r),
            $"Now: {from}.\nPuts you a few steps before the spot. The time runs from when you walk into the spot's area until the grenade leaves your hand. Every throw that lands counts; the middle one of your last ten is used.") { Under = head });
        if (r.LineupTimes?.GetValueOrDefault(TimesOf(ui)) is { Count: > 0 } mine)
            items.Add(new("Forget my times", () => { r.LineupTimes!.Remove(TimesOf(ui)); plugin.SaveSession(); },
                $"Your times: {string.Join(", ", mine.Select(t => FormattableString.Invariant($"{t:0.0}")))} s.") { Under = head });
        return new MenuPage($"Rush test #{ui.ResultIndex + 1}", sum, items);
    }

    /// <summary>The kept tests of this lineup.</summary>
    private MenuPage RushRunsPage(PlayerUi ui)
    {
        var res = plugin.Session.Results;
        if (res.Count == 0) return new MenuPage("Past tests", "No results.", []);
        var r = res[Math.Clamp(ui.ResultIndex, 0, res.Count - 1)];
        if (r.RushRuns is not { Count: > 0 } runs) return new MenuPage("Past tests", "None yet.", []);
        var items = runs.Select(t => new MenuItem($"{t.Thrower} throws, {t.Runner} rushes: {t.Short()}", () =>
        {
            // the same two spawns again
            if (SpawnNamed(t.Thrower) is null || SpawnNamed(t.Runner) is null) return;
            (ui.RushThrower, ui.RushRunner) = (t.Thrower, t.Runner);
            Back(ui);
        }, $"{LineupText.Plain(t.Outcome())}\n{t.At:d MMM, HH:mm}{(t.Player.Length > 0 ? $", {t.Player}" : "")}. Select = the same two spawns again.")).ToList();
        items.Add(new("Delete these tests", () => { r.RushRuns = null; plugin.SaveSession(); Back(ui); }, "Only those of this lineup."));
        return new MenuPage($"Past tests #{ui.ResultIndex + 1}", "The latest first. They are kept with the lineup.", items);
    }

    private MenuPage RushThrowerPage(PlayerUi ui)
    {
        var res = plugin.Session.Results;
        if (res.Count == 0) return new MenuPage("Thrower's spawn", "No results.", []);
        var r = res[Math.Clamp(ui.ResultIndex, 0, res.Count - 1)];
        _ = FindWays(r);
        var now = ThrowerOf(ui)?.Name;
        var items = _allSpawns.Where(p => p.Side == F.Side).Select(p => (Spot: p, Run: WayTo(r, p.Name) is { } w ? RunTime(w) : float.NaN))
            .OrderBy(p => float.IsNaN(p.Run) ? float.MaxValue : p.Run)
            .Select(p => new MenuItem($"{p.Spot.Name}{(float.IsNaN(p.Run) ? "" : FormattableString.Invariant($" · {p.Run:0.0} s to the spot"))}{(p.Spot.Name == now ? "  ✓" : "")}",
                () => { ui.RushThrower = p.Spot.Name; Back(ui); })).ToList();
        items.Insert(0, new("Choose by ping", () => PickByPing(ui, thrower: true), "Ping its marker."));
        return new MenuPage("Thrower's spawn", "The nearest to the lineup comes first.", items);
    }

    private MenuPage RushRunnerPage(PlayerUi ui)
    {
        ReadSpawns();
        var items = _allSpawns.OrderBy(p => p.Side == F.Side).Select(p => new MenuItem($"{p.Name}{(p.Name == ui.RushRunner ? "  ✓" : "")}", () => { ui.RushRunner = p.Name; Back(ui); })).ToList();
        items.Insert(0, new("Choose by ping", () => PickByPing(ui, thrower: false), "Ping its marker."));
        return new MenuPage("Your spawn", "Where you rush from. The other team's come first.", items);
    }

    private void PickByPing(PlayerUi ui, bool thrower)
    {
        ui.RushPicksThrower = thrower;
        Back(ui); // off the spawn list: afterwards the menu is on the rush page again
        Do(ui, Mode.RushPick);
    }

    private void RushPicked(PlayerUi ui, Vector3 pos)
    {
        var from = _allSpawns.Where(p => !ui.RushPicksThrower || p.Side == F.Side);
        if (MatchSpawns.At(from, pos, MatchSpawns.PingReach * 2f) is not { } p)
        {
            ui.Player.PrintToChat($" UtilityFinder: ping one of the {(ui.RushPicksThrower ? $"{F.Side} " : "")}spawn markers.");
            return;
        }
        if (ui.RushPicksThrower) ui.RushThrower = p.Name; else ui.RushRunner = p.Name;
        ui.Mode = Mode.None;
        Resume(ui, RushPage);
    }

    /// <summary>A few steps before the spot, on the way there, knife out: for a line-up time like in a round.</summary>
    private void Practise(PlayerUi ui, LineupResult r)
    {
        if ((ThrowerOf(ui) is { } p ? WayTo(r, p.Name) : null) is not { } way || plugin.MapStore.PlayerBvh is not { } solid) { ui.Player.PrintToChat(" UtilityFinder: choose the thrower's spawn first, you come from there."); return; }
        if (!ui.Shown.Contains(r)) SetShown(ui, r, true);
        Do(ui, Mode.None);
        if (ui.Player.PlayerPawn.Value is { IsValid: true } pawn) MoveHold.Land(ui.Player, pawn);
        var at = way.At(way.Length - 250f, solid);
        var ahead = way.At(way.Length - 200f, solid) - at;
        ui.Player.GiveNamedItem(F.Nade.WeaponName(F.Side));
        ui.Player.ExecuteClientCommand("slot3");
        plugin.PlaceAt(ui.Player, at, 0, MathF.Atan2(ahead.Y, ahead.X) / MathUtil.Deg);
    }

    private void StartRush(PlayerUi ui, LineupResult r)
    {
        if (plugin.Searching) { ui.Player.PrintToChat(" UtilityFinder: wait until the search is done, a real grenade would disturb it."); return; }
        if (ThrowerOf(ui) is not { } thrower || SpawnNamed(ui.RushRunner) is not { } runner) return;
        if (WayTo(r, thrower.Name) is not { } way)
        {
            bool known = _ways.TryGetValue(r, out var w) && w.ContainsKey(thrower.Name);
            ui.Player.PrintToChat($" UtilityFinder: {(known ? $"there is no way from {thrower.Name} to the spot." : "still looking for the way, a moment.")}");
            return;
        }
        Do(ui, Mode.Rush);
        BeginRush(ui, new RushTest(r, F.Nade, thrower, runner, way, RunTime(way), LineTime(ui, r, thrower).Seconds, Cfg.SmokeBloom));
    }

    private void BeginRush(PlayerUi ui, RushTest test)
    {
        EndRush(ui);
        ui.Rush = test;
        ui.RushThrown = false;
        if (ui.Player.PlayerPawn.Value is { IsValid: true } pawn) MoveHold.Land(ui.Player, pawn);
        if (!ui.Player.IsBot) ui.Player.ExecuteClientCommand("slot3"); // knife out, as everyone runs
        plugin.PlaceAt(ui.Player, test.Runner.Feet, 0, test.Runner.Yaw);
        ui.RushPlaced = Server.TickCount;
        var layer = Own(ui, "rush");
        for (int i = 1; i < test.Path.Points.Count; i++) Draw.GroundLine(layer, test.Path.Points[i - 1], test.Path.Points[i], Draw.Path, 0.6f, 0.05f);
        Draw.GroundCircle(layer, LineupMatch.Stand(test.Lineup), 12f, Draw.Path, 0.6f, 0.05f, 12f, 12);
    }

    /// <summary>The same again, from the start.</summary>
    private void RushAgain(PlayerUi ui)
    {
        if (ui.Rush is { } t) BeginRush(ui, new RushTest(t.Lineup, t.Nade, t.Thrower, t.Runner, t.Path, t.RunTime, t.LineTime, Cfg.SmokeBloom));
    }

    /// <summary>Takes away what the test put into the world, its grenade too.</summary>
    private void EndRush(PlayerUi ui)
    {
        if (ui.Rush is not { } test) return;
        ui.Rush = null;
        Draw.Clear(Own(ui, "rush"));
        Draw.Clear(Own(ui, "rusher"));
        RemoveReadout(ui);
        if (ui.RushNade is { IsValid: true } nade) nade.Remove(); // a smoke's cloud goes with it
        ui.RushNade = null;
        if (test.Nade == NadeType.Molly && float.IsFinite(test.PopTime))
            foreach (var fire in Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("inferno"))
                if (fire.IsValid && fire.AbsOrigin is { } o && Vector3.Distance(o.ToV3(), test.PopAt) < 150f) fire.Remove();
    }

    /// <summary>A search begins: the tests that run are over.</summary>
    public void StopRushes()
    {
        foreach (var ui in _players.Values.Where(u => u.Player.IsValid && u.Mode is Mode.Rush or Mode.RushPick))
        {
            ui.Mode = Mode.None;
            EndRush(ui);
            ui.Player.PrintToChat(" UtilityFinder: the rush test was stopped.");
        }
    }

    /// <summary>One tick of a running test.</summary>
    private void UpdateRush(PlayerUi ui, CCSPlayerPawn pawn)
    {
        if (ui.Rush is not { } test) return;
        var feet = pawn.AbsOrigin!.ToV3();
        bool moving = Server.TickCount - ui.RushPlaced > 2 && (MathUtil.Horizontal(pawn.AbsVelocity.ToV3()) > 5f || MathUtil.Horizontal(feet - test.Runner.Feet) > 2f);
        var before = test.Stage;
        Vector3? popped = null;
        if (test.Stage == RushStage.Flying && ui.RushThrown)
        {
            if (ui.RushNade is not { IsValid: true } nade) popped = ui.RushLast;
            else
            {
                ui.RushLast = nade.AbsOrigin!.ToV3();
                if (test.Nade == NadeType.Smoke ? new CSmokeGrenadeProjectile(nade.Handle).DidSmokeEffect : nade.DetonationRecorded || nade.ExplodeEffectTickBegin > 0) popped = ui.RushLast;
                // HE and molotovs made by a plugin can fly on without going off: the search knows when and where a thrown one does
                else if (test.Nade != NadeType.Smoke && test.Time > test.RunTime + test.LineTime + test.Lineup.Flight + 0.25f) { popped = test.Lineup.Detonation; nade.Remove(); }
            }
        }
        bool sees = plugin.MapStore.SightBvh is { } sight && Timing.Sees(sight, feet + new Vector3(0, 0, pawn.ViewOffset.Z), test.Lineup.Detonation.V3());
        if (test.Tick(Server.CurrentTime, feet, moving, popped, sees))
        {
            var (pos, vel) = plugin.Model.Launch(test.Lineup.Spec);
            ui.RushLast = pos;
            ui.RushNade = LaunchReal(test.Nade, pos, vel, pawn, F.Side == Side.CT);
            ui.RushThrown = ui.RushNade is not null;
        }
        if (test.Stage != before && test.Stage == RushStage.Over)
        {
            RemoveReadout(ui);
            Draw.Clear(Own(ui, "rusher"));
            ui.Player.PrintToChat($" {ChatColors.Green}UtilityFinder:{ChatColors.Default} {test.Thrower.Name} throws #{Number(test.Lineup)}, you rush from {test.Runner.Name}. {LineupText.Plain(test.Outcome()).Replace('\n', ' ')}");
            if (!ui.Player.IsBot) { test.Lineup.AddRush(test.Run(ui.Player.PlayerName)); plugin.SaveSession(); }
            plugin.Logger.LogInformation("[UF rush] #{N} {Nade}: {Thrower} {Way:0} u, {Run:0.00} s, line-up {Line:0.00} s, popped {Pop:0.00} s at {At}; runner {Runner}: in sight {Saw:0.00} s, there {There:0.00} s, {Away:0} u away at the pop",
                Number(test.Lineup), test.Nade, test.Thrower.Name, test.Path.Length, test.RunTime, test.LineTime, test.PopTime, Fmt(test.PopAt), test.Runner.Name, test.Saw, test.There, test.AwayAtPop);
        }
        if (test.Stage is RushStage.Ready or RushStage.Over) return;
        // the thrower: a name that moves along the line on the ground
        if (plugin.MapStore.PlayerBvh is { } solid && test.Stage is RushStage.Running or RushStage.LiningUp && (Server.TickCount % 8 == 0 || test.Stage != before))
        {
            Draw.Clear(Own(ui, "rusher"));
            float far = MathF.Max(0, test.Path.Length - LineupClock.Area);
            var at = test.Stage == RushStage.Running ? test.Path.At(far * MathF.Min(1f, test.Time / MathF.Max(0.01f, test.RunTime)), solid) : LineupMatch.Stand(test.Lineup);
            Draw.Label(Own(ui, "rusher"), at + new Vector3(0, 0, 40f), test.Thrower.Name, Draw.Path, 12f, 1.6f);
        }
        else if (test.Stage == RushStage.Flying && before != test.Stage) Draw.Clear(Own(ui, "rusher"));
        if (Server.TickCount % 6 == 0 || ui.ReadoutText.Length == 0) ui.ReadoutText = test.Live();
        ShowReadout(ui, pawn, test.Stage == RushStage.Popped ? Color.FromArgb(255, 120, 255, 150) : Color.White);
    }

    /// <summary>A real flash went off near a player.</summary>
    public void OnBlind(CCSPlayerController player, float seconds)
    {
        if (For(player).Rush is { Nade: NadeType.Flash, Stage: RushStage.Flying or RushStage.Popped } test) test.Blind = MathF.Max(test.Blind, seconds);
    }

    private (string, string) RushHint(PlayerUi ui) => ui.Rush switch
    {
        { Stage: RushStage.Ready } t => ($"Rush test: you are {t.Runner.Name}", FormattableString.Invariant($"*Run*: the clock starts with your first step.\n{t.Thrower.Name} throws #{Number(t.Lineup)} after {t.RunTime + t.LineTime:0.0} s.")),
        { Stage: RushStage.Over } t => ($"Rush test: {t.Thrower.Name} throws, you are {t.Runner.Name}", t.Outcome() + "\n*R* = again · Hold E = menu"),
        // while running the box would flash with every change: only the moment that counts is in it, the rest is in the live line
        { Nade: NadeType.Smoke } t when float.IsFinite(t.Saw) => (FormattableString.Invariant($"The smoke's spot is in sight: {t.Saw:0.0} s"),
            float.IsNaN(t.PopTime) ? "The smoke *isn't up yet*." : FormattableString.Invariant($"The smoke popped at *{t.PopTime:0.0} s*.")),
        _ => ("", ""),
    };

    // ================================================================ developer check

    /// <summary>Runs one rush test with a bot as the rushing player (see Dev/RushRun). Null until the ways are known.</summary>
    internal PlayerUi? RushForBot(CCSPlayerController bot, LineupResult r, string thrower, string runner)
    {
        if (WayTo(r, thrower) is not { } way) { _ = FindWays(r); return null; }
        var ui = new PlayerUi { Player = bot, Slot = bot.Slot, Mode = Mode.Rush };
        BeginRush(ui, new RushTest(r, F.Nade, SpawnNamed(thrower)!, SpawnNamed(runner)!, way, RunTime(way), LineTime(ui, r, SpawnNamed(thrower)).Seconds, Cfg.SmokeBloom));
        return ui;
    }

    internal RushTest? RushTick(PlayerUi ui, CCSPlayerPawn pawn) { UpdateRush(ui, pawn); return ui.Rush; }
    internal void RushStop(PlayerUi ui) => EndRush(ui);
}
