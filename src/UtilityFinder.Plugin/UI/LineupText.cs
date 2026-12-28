using UtilityFinder.Export;
using UtilityFinder.Model;
using UtilityFinder.Sim;

namespace UtilityFinder.UI;

/// <summary>
/// Short texts and icons for a lineup. Words between *stars* are the ones to see first: bold and coloured in the hint
/// box, capitals everywhere.
/// </summary>
public static class LineupText
{
    /// <summary>"89 u away, white for all 5 viewpoints, at least 1.2 s" for a suggested flash point.</summary>
    public static string NextBest(FlashPoint p) => $"{p.Away:0} u away" + (p.Views == 0 ? "" : $", {White(p)}");

    public static string White(FlashPoint p)
        => p.Seen == 0 ? "no viewpoint fully white" :
           $"white for {(p.Views == 1 ? "the viewpoint" : p.Seen == p.Views ? $"all {p.Views} viewpoints" : $"{p.Seen} of {p.Views} viewpoints")}, at least {Sec(p.LeastWhite)} s";

    private static string Sec(float s) => s.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Flashes: "Fully white: 1.8 / 1.2 / 0 s", in the order of the viewpoints.</summary>
    public static string Blinds(LineupResult r)
        => r.Blinds is not { Count: > 0 } b ? "" : $"Fully white: {string.Join(" / ", b.Select(t => new FlashBlind(t)).Select(t => t.White > 0 ? Sec(t.White) : "0"))} s";

    /// <summary>What it does at the target: HE damage, how sure a molotov fire reaches every spot.</summary>
    public static string Effect(LineupResult r)
        => r.Hp is { } hp ? $"*{hp:0} HP* at the target, {Blast.Armored(hp):0} with armor" + Cover(r)
            : r.FireSure >= 0 && r.Fires is { Count: > 0 } f ? $"{(r.FireSure >= 0.9f ? "*Burns every spot*" : "Burns every spot only")} in {r.FiresBurningAll} of {f.Count} throws" : "";

    private static string Cover(LineupResult r)
    {
        string low = r.HpLow is { } l && l < r.Hp - 4 ? $"; *at least {l:0}* in 9 of 10 throws" : "";
        string seen = r.HpSeen is { } s && s < 0.99f ? $"; cover shields {(1 - s) * 100:0}% of the player" : "";
        return low + seen;
    }

    /// <summary>The same in a few letters, for the result list.</summary>
    public static string EffectShort(LineupResult r)
        => r.Hp is { } hp ? (r.HpLow is { } l && l < hp - 4 ? $" · {l:0}-{hp:0} HP" : $" · {hp:0} HP") : r.FireSure >= 0 && r.Fires is { Count: > 0 } ? $" · fire {r.FireSure * 100:0}%" : "";

    /// <summary>The number on the line from a viewpoint to the flash point.</summary>
    public static string OnLine(FlashBlind b) => b.Total <= 0 ? "blocked" : $"{Sec(b.White)} s";

    /// <summary>Beside the viewpoint: "fully white 1.8 s, gone after 4.8 s".</summary>
    public static string Blind(FlashBlind b)
        => b.Total <= 0 ? "not flashed" : b.White <= 0 ? $"never fully white, gone after {Sec(b.Total)} s" : $"fully white {Sec(b.White)} s, gone after {Sec(b.Total)} s";

    /// <summary>
    /// The sign over a spot seen from away: every lineup thrown from there with how it is thrown, the one E throws next marked.
    /// </summary>
    public static string ThrowSign(IReadOnlyList<LineupResult> here, LineupResult next, Func<LineupResult, int> number)
    {
        bool many = here.Count > 7; // the sign holds 500 bytes
        string How(LineupResult r) => $"#{number(r)} {r.Tech.Label()} · {(many ? r.Click.Short() : r.Click.Label())}";
        if (here.Count < 2) return How(next) + "\nTap E: throw it from here";
        int at = Math.Max(0, here.ToList().IndexOf(next));
        // (more than fit: those around the marked one)
        const int most = 10;
        int from = Math.Clamp(at - most / 2, 0, Math.Max(0, here.Count - most));
        var lines = here.Skip(from).Take(most).Select(r => r == next ? $"> {How(r)} <" : How(r));
        return $"{here.Count} throws from this spot\n" + string.Join('\n', lines) + (here.Count > most ? $"\n({here.Count - most} more)" : "")
            + $"\nTap E: throw #{number(next)}, then #{number(here[(at + 1) % here.Count])}";
    }

    /// <summary>What to do, in the order it is done.</summary>
    public static string Steps(LineupResult r)
    {
        var click = r.Click switch { Click.Left => "*LEFT CLICK*", Click.Right => "*RIGHT CLICK*", _ => "*LEFT + RIGHT CLICK*" };
        // two lines to watch: they carry the numbers
        var step = r.StepFrom is null ? "" : $"*STEP {(r.StepLeft > 0 ? "LEFT* (A)" : "RIGHT* (D)")}, mouse still, stop at {(r.NoStopLine ? "cross" : "line")} 1 → ";
        if (r.RunStart is not null)
        {
            var go = r.Tech.Walks() ? "*WALK* (shift+W)" : "*RUN* (W)";
            var when = r.ReleaseNote.Length > 0 ? (r.NoThrowLine ? (step.Length > 0 ? "at cross 2" : "at the orange cross") : step.Length > 0 ? "at line 2" : "at the orange line") : r.ReleaseDist is { } d ? $"after {d:0} u" : "at full speed";
            if (r.ReleaseMark == Search.BigCrosshair.LevelLine) when = $"when the *horizontal line* is {when}";
            else if (r.ReleaseMark.Length > 0) when = $"when the *{r.ReleaseMark}* mark is {when}";
            return $"{step}{go}{(r.ReleaseMark != Search.BigCrosshair.LevelLine ? " straight ahead" : r.Tech.Jumps() ? " ahead" : "")} → {(r.Tech.Jumps() ? $"*JUMPTHROW* {when}" : $"*THROW* {when}, keep moving")} → {click}";
        }
        var act = r.Tech.Jumps() ? "*JUMPTHROW*" : "*THROW*";
        if (step.Length > 0) return $"{step}{act} → {click}";
        if (r.Tech.Crouched()) return $"*CROUCH* and stay down → {act} → {click}";
        return r.CrouchAim
            ? $"*CROUCH* to aim → *STAND UP*, mouse still → {act} → {click}"
            : $"*STAND* still → {act} → {click}";
    }

    /// <summary>The hint at the spot: first where to aim, then how to move and throw.</summary>
    public static string Hint(LineupResult r) => (BigCrosshair(r) is { Length: > 0 } aim ? aim + "\n" : "") + Steps(r);

    /// <summary>One more line for lineups aimed with the full-screen crosshair.</summary>
    public static string BigCrosshair(LineupResult r)
        => r.TickNames.Length > 0 ? $"*BIG CROSSHAIR*: {r.TickNames} on {(r.TickMarks is { Count: > 1 } || r.LevelMark is not null || r.UprightMark is not null ? "rings" : "ring")}"
            : r.LevelMark is null && r.UprightMark is null ? ""
            : $"*BIG CROSSHAIR* on the small {(r.LevelMark is null || r.UprightMark is null ? "ring" : "rings")}";

    /// <summary>The tag at the line to throw at: "THROW", "2: THROW", "THROW AT -2y" when a mark of the big crosshair crosses it.</summary>
    public static string ThrowTag(LineupResult r) => (r.StepFrom is null ? "THROW" : "2: THROW") + (r.ReleaseMark == Search.BigCrosshair.LevelLine ? " AT HORIZONTAL" : r.ReleaseMark.Length > 0 ? $" AT {r.ReleaseMark}" : "");

    /// <summary>The keys at a spot, on one line.</summary>
    public static string Keys(bool buyZone, bool explained, int markers)
        => (buyZone ? "" : $"Tap E: {(explained ? "hide sign" : "explain")} · ") + $"R: markers {markers switch { 0 => "on", 1 => "areas", _ => "off" }}";

    /// <summary>The name in capitals, for signs in the world: "CROUCHED JUMPTHROW · left click".</summary>
    public static string Name(LineupResult r)
        => (r.Tech == Technique.Stand ? "STANDING THROW" : r.Tech.Label().ToUpperInvariant()) + " · " + r.Click.Label();

    public static string Plain(string marked) => marked.Replace("*", "");

    // Pictures that come with the game, as its own texts use them: file://{images}/...svg
    // uf:...: the plugin's own picture, with what to show instead if the client doesn't load it
    private const string Down = "icons/ui/expand", Crouch = "uf:crouch_aim=" + Down, Stand = "icons/equipment/customplayer", Wing = "hud/deathnotice/inairkill",
        Run = "icons/ui/fast", Walk = "icons/ui/play";

    /// <summary>
    /// The throw as one picture drawn by the user (UI/Icons: how the player moves, keys, mouse buttons), after a crouching
    /// figure if it is aimed crouched but thrown standing. Until the client loads ours, the game's own: posture (figure, one
    /// or two arrows = walk or run), a grenade with a wing for a jumpthrow or the grenade, the mouse buttons.
    /// </summary>
    public static List<string> Icons(LineupResult r, NadeType nade, Side side)
    {
        var grenade = "icons/equipment/" + nade switch
        {
            NadeType.Smoke => "smokegrenade",
            NadeType.Flash => "flashbang",
            NadeType.HE => "hegrenade",
            _ => side == Side.CT ? "incgrenade" : "molotov",
        };
        var (move, posture) = r.Tech switch
        {
            Technique.WalkJumpThrow => ("walking_jumpthrow", Walk),
            Technique.RunJumpThrow => ("running_jumpthrow", Run),
            Technique.CrouchJumpThrow => ("crouched_jumpthrow", Down),
            Technique.JumpThrow => ("jumpthrow", Stand),
            Technique.CrouchThrow => ("crouched", Down),
            Technique.WalkThrow => ("walking", Walk),
            Technique.RunThrow => ("running", Run),
            _ => ("standing", Stand),
        };
        var game = new List<string> { posture };
        if (r.Tech.Jumps()) game.Add(Wing);
        game.Add(grenade);
        if (r.Click != Click.Right) game.Add("icons/ui/mouse_left");
        if (r.Click != Click.Left) game.Add("icons/ui/mouse_right");
        var throwing = $"uf:{move}_{r.Click.ToString().ToLowerInvariant()}={string.Join(',', game)}";
        return r.StandUpToThrow && r.RunStart is null ? [Crouch, throwing] : [throwing];
    }

    public static string Spot(LineupResult r) => r.SpotKind == Search.SpotKind.Free && r.FloorPoint is null || r.SpotNote.Length == 0 ? "stand in the middle of the floor ring" : r.SpotNote;
    public static string Aim(LineupResult r) => r.RefType is null ? "middle of the cyan ring (nothing to aim at)" : Exporter.RefText(r);

    /// <summary>The full explanation for the sign next to the spot (the game cuts signs at 511 bytes).</summary>
    public static string Sign(LineupResult r, int number, bool smoke)
    {
        var time = !r.TimingKnown ? "unknown"
            : smoke ? $"smoke up at {r.DeployBest:0.0}-{r.DeployWorst:0.0}s, your team sees the spot at {r.RefBest:0.0}-{r.RefWorst:0.0}s"
            : $"pops at {r.DeployBest:0.0}-{r.DeployWorst:0.0}s, enemies arrive at {r.RefBest:0.0}-{r.RefWorst:0.0}s";
        return $"#{number}  {Name(r)}\nSPOT: {Spot(r)}\nAIM: {Aim(r)}\nTHROW: {Plain(Steps(r))}\nTIME: {time}\n" +
               (Effect(r) is { Length: > 0 } e ? $"EFFECT: {Plain(e)}\n" : "") +
               (r.NoThrowLine ? "OLD RESULT: no line crosses here, search again\n" : "") +
               (r.ByLuck ? "ROOM: none, only luck hits the moment to throw" : r.PixelPerfect ? "ROOM: none, it must be exact" : $"ROOM: {(r.JumpMs is { } ms ? $"{(r.Tech.Jumps() ? "jump" : "release")} {ms:0} ms, " : "")}aim {r.AimTol:0.00}°, {(r.SpotFixed ? (r.SpotKind == Search.SpotKind.Spawn ? "you spawn on the spot" : "the corner holds you in place") : $"spot {r.PosTol:0} u")}");
    }
}
