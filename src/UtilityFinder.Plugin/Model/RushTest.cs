using System.Numerics;
using System.Text.Json.Serialization;
using UtilityFinder.Search;
using UtilityFinder.Sim;
using UtilityFinder.Util;

namespace UtilityFinder.Model;

public enum RushStage { Ready, Running, LiningUp, Flying, Popped, Over }

/// <summary>
/// Is a lineup in time? One player rushes from a spawn, for real. With their first step a simulated teammate (or enemy)
/// starts from another one: runs to the lineup with the knife out, lines up, throws. Then a real grenade flies.
/// </summary>
public sealed class RushTest(LineupResult lineup, NadeType nade, SpawnSpot thrower, SpawnSpot runner, RunPath path, float runTime, float lineTime, float bloom = 0)
{
    public LineupResult Lineup { get; } = lineup;
    public NadeType Nade { get; } = nade;
    public SpawnSpot Thrower { get; } = thrower;
    public SpawnSpot Runner { get; } = runner;
    public RunPath Path { get; } = path;
    public float RunTime { get; } = runTime;
    public float LineTime { get; } = lineTime;

    public RushStage Stage { get; private set; }
    /// <summary>Seconds since the first step.</summary>
    public float Time { get; private set; }
    /// <summary>When it popped, where, and how far the runner was from it.</summary>
    public float PopTime { get; private set; } = float.NaN;
    public Vector3 PopAt { get; private set; } = lineup.Detonation;
    public float AwayAtPop { get; private set; } = float.NaN;
    /// <summary>When the runner got to where the grenade works (a smoke: into its cloud). NaN: not (yet).</summary>
    public float There { get; private set; } = float.NaN;
    /// <summary>When the runner could first look through the place the smoke is meant for: by then it has to be up. NaN: not (yet).</summary>
    public float Saw { get; private set; } = float.NaN;
    /// <summary>Flashes: how long the runner was blind.</summary>
    public float Blind { get; set; }

    private float _start = float.NaN;

    /// <summary>How close counts as being there. A flash has no such place.</summary>
    public static float Room(NadeType n) => n switch { NadeType.Smoke => 144f, NadeType.Molly => 150f, NadeType.HE => 128f, _ => 0f };
    /// <summary>How long the runner is followed after the pop.</summary>
    private float After => Nade == NadeType.Flash ? 0.5f : 8f;
    /// <summary>Nothing popped this long after the throw: give up.</summary>
    private const float Lost = 15f;

    /// <summary>One tick. True: the thrower lets go of the grenade now.</summary>
    /// <param name="popped">Where the grenade popped, once it has.</param>
    /// <param name="sees">The runner has the place the grenade is meant for in sight.</param>
    public bool Tick(float now, Vector3 feet, bool moving, Vector3? popped, bool sees = false)
    {
        if (Stage == RushStage.Over) return false;
        if (Stage == RushStage.Ready)
        {
            if (!moving) return false;
            _start = now;
            Stage = RushStage.Running;
        }
        Time = now - _start;
        if (sees && float.IsNaN(Saw)) Saw = Time;
        if (float.IsNaN(There) && Room(Nade) is > 0 and var room && MathUtil.Horizontal(feet - PopAt) <= room && MathF.Abs(feet.Z - PopAt.Z) < 100f) There = Time;
        if (Stage == RushStage.Running && Time >= RunTime) Stage = RushStage.LiningUp;
        if (Stage == RushStage.LiningUp && Time >= RunTime + LineTime) { Stage = RushStage.Flying; return true; }
        if (Stage == RushStage.Flying)
        {
            if (popped is { } at) (Stage, PopTime, PopAt, AwayAtPop) = (RushStage.Popped, Time, at, Vector3.Distance(feet, at));
            else if (Time > RunTime + LineTime + Lost) Stage = RushStage.Over;
        }
        else if (Stage == RushStage.Popped && (float.IsFinite(Nade == NadeType.Smoke ? Saw : There) && Time > PopTime + bloom + 1f || Time > PopTime + After)) Stage = RushStage.Over;
        return false;
    }

    /// <summary>The live line above the crosshair.</summary>
    public string Live() => FormattableString.Invariant($"{Time:0.0} s\n") + Stage switch
    {
        RushStage.Running => FormattableString.Invariant($"{Thrower.Name} runs to the spot, throws in {RunTime + LineTime - Time:0.0} s"),
        RushStage.LiningUp => FormattableString.Invariant($"{Thrower.Name} lines up, throws in {RunTime + LineTime - Time:0.0} s"),
        RushStage.Flying => "thrown!",
        _ => FormattableString.Invariant($"popped at {PopTime:0.0} s"),
    } + (Nade == NadeType.Smoke && float.IsFinite(Saw) ? FormattableString.Invariant($"\nin sight since {Saw:0.0} s") : "");

    public RushRun Run(string player = "") => new()
    {
        Player = player, At = DateTime.Now, Nade = Nade, Thrower = Thrower.Name, Runner = Runner.Name, RunTime = RunTime, LineTime = LineTime,
        PopTime = PopTime, Bloom = bloom, Saw = Saw, There = There, Away = AwayAtPop, Blind = Blind,
    };

    public string Outcome() => Run().Outcome();
}

/// <summary>What came out of one rush test; kept with the lineup.</summary>
[JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)]
public sealed class RushRun
{
    public string Player { get; set; } = "";
    public DateTime At { get; set; }
    public NadeType Nade { get; set; }
    public string Thrower { get; set; } = "";
    public string Runner { get; set; } = "";
    public float RunTime { get; set; }
    public float LineTime { get; set; }
    public float PopTime { get; set; } = float.NaN;
    public float Bloom { get; set; }
    public float Saw { get; set; } = float.NaN;
    public float There { get; set; } = float.NaN;
    public float Away { get; set; } = float.NaN;
    public float Blind { get; set; }

    /// <summary>A smoke blocks the view a moment after it pops, when it has spread.</summary>
    [JsonIgnore] public float Up => PopTime + (Nade == NadeType.Smoke ? Bloom : 0);
    /// <summary>Seconds it was early (or late, below zero): smokes against the first look, the others against getting there. NaN: nothing to compare with.</summary>
    [JsonIgnore] public float Margin => (Nade == NadeType.Smoke ? Saw : There) - Up;

    /// <summary>"in time by 1.3 s", for a line in the menu.</summary>
    public string Short() => float.IsNaN(PopTime) ? "didn't pop"
        : Nade == NadeType.Flash ? (Blind > 0 ? FormattableString.Invariant($"blind for {Blind:0.0} s") : "not blind")
        : float.IsNaN(Margin) ? (Nade == NadeType.Smoke ? "never in sight" : "never there")
        : Margin >= 0 ? FormattableString.Invariant($"in time by {Margin:0.0} s") : FormattableString.Invariant($"{-Margin:0.0} s too late");

    /// <summary>What came out, for the box and the chat.</summary>
    public string Outcome()
    {
        if (float.IsNaN(PopTime)) return "The grenade didn't pop. Try again.";
        if (Nade == NadeType.Smoke)
            return (float.IsNaN(Saw) ? "You never had the smoke's spot in sight."
                    : FormattableString.Invariant($"In sight at *{Saw:0.0} s*, smoke up at *{Up:0.0} s*: {(Margin >= 0 ? $"*in time* by {FormattableString.Invariant($"{Margin:0.0}")} s" : $"*{FormattableString.Invariant($"{-Margin:0.0}")} s too late*")}."))
                + FormattableString.Invariant($"\nRun {RunTime:0.0}, line up {LineTime:0.0}, flight {PopTime - RunTime - LineTime:0.0}, spreading {Bloom:0.0} s.");
        var what = Nade == NadeType.Flash ? (Blind > 0 ? FormattableString.Invariant($"It blinded you for *{Blind:0.0} s*.") : "It *didn't blind* you.") + FormattableString.Invariant($" You were {Away:0} u away.")
            : float.IsNaN(There) ? FormattableString.Invariant($"You were *{Away:0} u away* then.")
            : There < PopTime ? FormattableString.Invariant($"You were there at {There:0.0} s: *{PopTime - There:0.0} s too early* for it.")
            : FormattableString.Invariant($"You got there at {There:0.0} s: it was up *{There - PopTime:0.0} s before you*.");
        return FormattableString.Invariant($"Popped at *{PopTime:0.0} s* (run {RunTime:0.0}, line up {LineTime:0.0}, flight {PopTime - RunTime - LineTime:0.0}).\n{what}");
    }
}
