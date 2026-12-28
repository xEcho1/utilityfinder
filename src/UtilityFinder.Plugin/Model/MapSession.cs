using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UtilityFinder.Model;

public sealed class ThrowArea
{
    public List<V> Corners { get; set; } = [];
    public bool Closed { get; set; }
}

public sealed class Viewpoint
{
    public V Eye { get; set; }
    public float Pitch { get; set; }
    public float Yaw { get; set; }
}

/// <summary>A flash point that can be reached, suggested when nothing pops at the one the user asked for.</summary>
public sealed class FlashPoint
{
    public V Point { get; set; }
    /// <summary>Viewpoints it makes fully white, of how many.</summary>
    public int Seen { get; set; }
    public int Views { get; set; }
    /// <summary>Seconds of fully white screen for the one of them that gets the least.</summary>
    public float LeastWhite { get; set; }
    /// <summary>Units from the point asked for.</summary>
    public float Away { get; set; }
    /// <summary>Throws of the quick scan that pop there, and from how many spots.</summary>
    public int Throws { get; set; }
    public int Spots { get; set; }
}

/// <summary>A spawn chosen to throw from.</summary>
public sealed class ThrowSpawn
{
    public string Name { get; set; } = "";
    public V At { get; set; }
}

/// <summary>Everything the user set up for one search. Saved per map so a session can be continued.</summary>
public sealed class SearchSetup
{
    /// <summary>Tells setups apart: two can have the same name, and a saved one keeps it when it is renamed.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = SetupName.Empty;
    /// <summary>The player typed the name; otherwise it follows the places (see <see cref="SetupName"/>).</summary>
    public bool Named { get; set; }
    /// <summary>
    /// How much each part of the score counts for this setup: timing, precision, simplicity, easy to recreate; 0 off,
    /// 1 low, 2 normal, 3 high (null: all normal). Mid-round utility doesn't need timing, for one.
    /// </summary>
    public int[]? Importance { get; set; }
    public NadeType Nade { get; set; } = NadeType.Smoke;
    public Side Side { get; set; } = Side.T;
    /// <summary>The middle of the target: the pinged point, or the middle of the line or area in TargetPoints.</summary>
    public V? Target { get; set; }
    /// <summary>The pinged points, when there is more than one: a line, or the corners of an area (TargetClosed).</summary>
    public List<V> TargetPoints { get; set; } = [];
    public bool TargetClosed { get; set; }
    public float Radius { get; set; }
    public List<ThrowArea> Areas { get; set; } = [];
    /// <summary>Spawns to throw from (feet). The player stands on one exactly when the round starts.</summary>
    public List<ThrowSpawn> Spawns { get; set; } = [];
    public List<Viewpoint> FlashViews { get; set; } = [];
    public List<V> TeamSpots { get; set; } = [];
    /// <summary>Results only: nothing popped at this flash point, Target is the first of FlashNext instead.</summary>
    public V? FlashAsked { get; set; }
    /// <summary>The next best flash points; the one the results are for is Target.</summary>
    public List<FlashPoint> FlashNext { get; set; } = [];
    /// <summary>Switched to a suggested flash point: the player's own one and the suggestions, to switch again later.</summary>
    public V? FlashOwn { get; set; }
    public List<FlashPoint> FlashChoices { get; set; } = [];

    /// <summary>The flash points to choose from: the suggestions of this search, else those of the one that led to this point.</summary>
    [JsonIgnore] public List<FlashPoint> Choices => FlashAsked is not null ? FlashNext : FlashChoices;
    /// <summary>The flash point the player set, when the results are (or may be) for another one.</summary>
    [JsonIgnore] public V? OwnPoint => FlashOwn ?? FlashAsked;

    public static bool Same(V? a, V? b) => a is { } x && b is { } y && Vector3.Distance(x, y) < 1f;

    /// <summary>Moves the flash point to another choice of these results and keeps the choices.</summary>
    public void SwitchFlash(SearchSetup results, V to)
    {
        (FlashOwn, FlashChoices) = (results.OwnPoint, results.Choices.ToList());
        SetTarget(to);
    }

    /// <summary>The flash point was moved by hand since: the choices belonged to the old one.</summary>
    public void DropOldChoices()
    {
        if (!Same(FlashOwn, Target) && !FlashChoices.Any(c => Same(c.Point, Target))) (FlashOwn, FlashChoices) = (null, []);
    }

    public bool HasTarget => Target is not null;

    public SearchSetup Clone() => JsonSerializer.Deserialize<SearchSetup>(JsonSerializer.Serialize(this))!;

    /// <summary>Flashes pop at one point in the air: a drawn line or area doesn't carry over.</summary>
    public void SetNade(NadeType n)
    {
        Nade = n;
        if (n != NadeType.Flash) return;
        TargetPoints = [];
        TargetClosed = false;
    }

    public void SetTarget(V? at)
    {
        Target = at;
        TargetPoints = [];
        TargetClosed = false;
    }
    /// <summary>There is somewhere to throw from: a closed area or a spawn.</summary>
    [JsonIgnore] public bool HasPlaces => ClosedAreas.Any() || Spawns.Count > 0;
    public IEnumerable<ThrowArea> ClosedAreas => Areas.Where(a => a.Closed && a.Corners.Count >= 3);
}

/// <summary>One found lineup with all its measurements. (Times that aren't known are NaN, which plain JSON refuses.)</summary>
[JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)]
public sealed class LineupResult
{
    public V Feet { get; set; }
    public float Pitch { get; set; }
    public float Yaw { get; set; }
    public Technique Tech { get; set; }
    public Click Click { get; set; }
    public V Detonation { get; set; }
    public V? RunStart { get; set; }
    /// <summary>
    /// The player lines up here (a corner, a spawn) and steps to the side with the view fixed until the crosshair crosses
    /// the edge at StepPoint; from there they throw, or run. Null: no such step.
    /// </summary>
    public V? StepFrom { get; set; }
    /// <summary>How far to the left (A), negative to the right (D).</summary>
    public float StepLeft { get; set; }
    public string StepNote { get; set; } = "";
    public V? StepPoint { get; set; }
    public V? StepLineA { get; set; }
    public V? StepLineB { get; set; }
    /// <summary>Where the side-step ends: the run starts there, or the throw.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public V StepEnd => RunStart ?? Feet;
    public float Flight { get; set; }
    public float MissDistance { get; set; }

    // Precision
    public float AimTol { get; set; }
    public float PosTol { get; set; }
    public int AnchoredSides { get; set; }
    public float AimScore { get; set; }
    public float PosScore { get; set; }
    /// <summary>Moving throws: the milliseconds within which the jump may come (<see cref="UtilityFinder.Search.JumpRoom"/>). Null: not moving, or from before 2026-12-18, 18:00.</summary>
    public float? JumpMs { get; set; }
    /// <summary>Nobody can time this jump: it lands by luck.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool ByLuck => JumpMs < UtilityFinder.Search.JumpRoom.Luck;
    public float Precision { get; set; }
    /// <summary>Lands only when aim and spot are (nearly) perfect: no room for error was measured.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool PixelPerfect => Precision <= 0f;
    public string Critical { get; set; } = "";

    // How to recreate it: the aim reference and the spot (empty for lineups without one)
    public UtilityFinder.Search.RefKind? RefType { get; set; }
    public string RefNote { get; set; } = "";
    /// <summary>Line up the aim while crouching, then stand up (the angles stay) and throw.</summary>
    public bool CrouchAim { get; set; }
    /// <summary>Lined up crouched, but thrown standing.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool StandUpToThrow => CrouchAim && !Tech.Crouched();
    [System.Text.Json.Serialization.JsonIgnore]
    public float FullEyeHeight => CrouchAim ? UtilityFinder.Sim.ThrowModel.CrouchEyeHeight : UtilityFinder.Sim.ThrowModel.StandEyeHeight;
    /// <summary>How far the game lowers the eye on this spot's ground (<see cref="UtilityFinder.Sim.Camera"/>); null in results from before 2026-12-17, 19:00.</summary>
    public float? EyeLow { get; set; }
    /// <summary>Moving throws without a jump: the same where the grenade leaves the hand.</summary>
    public float? ReleaseLow { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public float AimEyeHeight => FullEyeHeight - (EyeLow ?? 0);
    public float RefScore { get; set; }
    public V? RefPoint { get; set; }
    /// <summary>The full-screen crosshair: what its level and its upright line go through when the aim is right.</summary>
    public V? LevelMark { get; set; }
    public V? UprightMark { get; set; }
    /// <summary>What its ticks are on, and their names ("1y, -2x").</summary>
    public List<V>? TickMarks { get; set; }
    public string TickNames { get; set; } = "";
    public V? RefL1A { get; set; }
    public V? RefL1B { get; set; }
    public V? RefL2A { get; set; }
    public V? RefL2B { get; set; }
    /// <summary>At a wall just outside the drawn throw areas (they gave too few places).</summary>
    public bool Outside { get; set; }
    public UtilityFinder.Search.SpotKind SpotKind { get; set; } = UtilityFinder.Search.SpotKind.Free;
    public string SpotNote { get; set; } = "";
    /// <summary>Two walls hold the player at one exact place (not for running throws: the release is further on).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool SpotFixed => StepFrom is null && SpotKind is UtilityFinder.Search.SpotKind.Corner or UtilityFinder.Search.SpotKind.Spawn && RunStart is null;
    /// <summary>The floor detail (open spots) or edge (wall spots) the crosshair rests on when standing right and looking straight down.</summary>
    public V? FloorPoint { get; set; }
    public float FloorQuality { get; set; }
    /// <summary>Wall spots: the piece of that edge to draw.</summary>
    public V? FloorLineA { get; set; }
    public V? FloorLineB { get; set; }
    /// <summary>Outline of the crosshair positions that still land, on the surfaces they rest on (drawn in game).</summary>
    public List<V>? AimWindow { get; set; }
    /// <summary>Where the player can stand and still land it, crosshair on the marked point: floor points around the spot.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("StandArea")] public List<V>? PosWindow { get; set; }
    /// <summary>Moving throws: throw the moment the crosshair crosses this edge (ReleasePoint marks it).</summary>
    public string ReleaseNote { get; set; } = "";
    /// <summary>The mark of the full-screen crosshair that crosses it ("-2y"), or its whole horizontal line (<see cref="Search.BigCrosshair.LevelLine"/>), which reaches a corner; empty: the middle of the crosshair.</summary>
    public string ReleaseMark { get; set; } = "";
    public V? ReleasePoint { get; set; }
    /// <summary>The way one looks at the throw line, from where it is crossed.</summary>
    private Vector3 ReleaseDir()
        => string.IsNullOrEmpty(ReleaseMark) || ReleasePoint is not { } at ? Util.MathUtil.Forward(Pitch, Yaw)
            : Vector3.Normalize(at.V3() - (StepEnd.V3() + new Vector3(0, 0, AimEyeHeight) + Util.MathUtil.Forward(0, Yaw) * (ReleaseDist ?? 0)));
    /// <summary>Moving throws: how far into the run the crosshair crosses that edge (jump and throw there).</summary>
    public float? ReleaseDist { get; set; }
    /// <summary>The edge the crosshair crosses, as seen from the release: a short line through ReleasePoint.</summary>
    public V? ReleaseLineA { get; set; }
    public V? ReleaseLineB { get; set; }
    /// <summary>Both lines are edges of the map. Results from before 2026-12-18, 16:00 get them when they are first drawn.</summary>
    public bool EdgesTraced { get; set; }

    /// <summary>Finds the lines anew from what is known of a saved result. Lines in the textures are right as they are.</summary>
    public void TraceEdges(MapData.MapFeatures map, MapData.Bvh sight)
    {
        var fwd = Util.MathUtil.Forward(0, Yaw); var dir = Util.MathUtil.Forward(Pitch, Yaw);
        var eye = StepEnd.V3() + new Vector3(0, 0, AimEyeHeight);
        if (StepPoint is { } sp && !StepNote.Contains("texture"))
        {
            var line = Search.EdgeTrace.Find(map, sight, sp.V3(), dir, Vector3.Distance(eye, sp.V3()), new Vector3(-fwd.Y, fwd.X, 0) * MathF.Sign(StepLeft));
            (StepLineA, StepLineB) = (line?.A, line?.B);
        }
        // at a corner the line drawn is the crosshair's own, as it lies when it gets there: no edge of the map to look for
        if (ReleasePoint is { } rp && ReleaseMark != Search.BigCrosshair.LevelLine && !(ReleaseNote ?? "").Contains("texture"))
        {
            var line = Search.EdgeTrace.Find(map, sight, rp.V3(), ReleaseDir(), Vector3.Distance(eye + fwd * (ReleaseDist ?? 0), rp.V3()), fwd);
            (ReleaseLineA, ReleaseLineB) = (line?.A, line?.B);
        }
        EdgesTraced = true;
        DropSlidAlong();
    }

    /// <summary>
    /// Takes out lines that run the way the crosshair moves (a house's upright edge to throw at while running): it slides along them, so
    /// they don't tell when. Only results from before 2026-12-18, 19:00 have such; the search no longer gives them. True if one went.
    /// </summary>
    public bool DropSlidAlong()
    {
        var dir = Util.MathUtil.Forward(Pitch, Yaw);
        bool any = false;
        if (StepLineA is { } sa && StepLineB is { } sb && Search.EdgeTrace.Along(sa.V3(), sb.V3(), dir, Util.MathUtil.Forward(0, Yaw + 90f)) > Search.EdgeTrace.MostAlong) { (StepLineA, StepLineB) = (null, null); any = true; }
        if (ReleaseLineA is { } ra && ReleaseLineB is { } rb && Search.EdgeTrace.Along(ra.V3(), rb.V3(), ReleaseDir(), Util.MathUtil.Forward(0, Yaw)) > Search.EdgeTrace.MostAlong) { (ReleaseLineA, ReleaseLineB) = (null, null); any = true; }
        return any;
    }

    /// <summary>A throw on the run without a line that says when: only a cross on the point is drawn.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool NoThrowLine => RunStart is not null && EdgesTraced && ReleasePoint is not null && ReleaseLineA is null;
    [System.Text.Json.Serialization.JsonIgnore] public bool NoStopLine => StepFrom is not null && EdgesTraced && StepPoint is not null && StepLineA is null;
    public float EaseScore { get; set; }
    /// <summary>Flashes: seconds each viewpoint is blinded in all (the last 3 of them fading, see FlashBlind). Null in older results.</summary>
    public List<float>? Blinds { get; set; }
    /// <summary>Flashes: how much of the blinding that the flash point itself would give is left where it really pops, 0..100.</summary>
    public float FlashScore { get; set; } = 100f;

    // Timing (seconds from end of freeze time)
    public bool TimingKnown { get; set; }
    public float DeployBest { get; set; }
    public float DeployWorst { get; set; }
    public float RefBest { get; set; }
    public float RefWorst { get; set; }
    public float RefOtherBest { get; set; } = float.NaN;
    public float RefOtherWorst { get; set; } = float.NaN;
    public float MarginBest { get; set; }
    public float MarginWorst { get; set; }
    public string TimingNote { get; set; } = "";
    public bool WorstCaseFails { get; set; }
    public float TimingScore { get; set; }
    public float ComplexityScore { get; set; }
    public float Score { get; set; }

    /// <summary>How long players took to line this one up (<see cref="UtilityFinder.Sim.LineupClock"/>), the last ten throws that landed, by player.</summary>
    public Dictionary<string, List<float>>? LineupTimes { get; set; }

    /// <summary>The rush tests made with this lineup, the latest first.</summary>
    public List<RushRun>? RushRuns { get; set; }

    public void AddRush(RushRun run)
    {
        (RushRuns ??= []).Insert(0, run);
        if (RushRuns.Count > 12) RushRuns.RemoveAt(12);
    }

    public void AddLineupTime(string player, float seconds)
    {
        var times = (LineupTimes ??= []).TryGetValue(player, out var had) ? had : LineupTimes[player] = [];
        times.Add(MathF.Round(seconds, 2));
        if (times.Count > 10) times.RemoveAt(0);
    }

    /// <summary>The middle one of the player's times, or of everyone's if they have none; null: nobody has thrown it yet.</summary>
    public (float Seconds, int Throws, bool Own)? LineupTime(string player)
    {
        bool own = LineupTimes?.GetValueOrDefault(player) is { Count: > 0 };
        var times = own ? LineupTimes![player] : LineupTimes?.Values.SelectMany(t => t).ToList() ?? [];
        if (times.Count == 0) return null;
        var sorted = times.Order().ToList();
        return ((sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2, sorted.Count, own);
    }

    /// <summary>Moving throws: ground speed at the jump (null = full walk/run speed, older results).</summary>
    public float? MoveSpeed { get; set; }

    /// <summary>HE: health a player loses who stands at the middle of the target, without armor (nothing in between).</summary>
    public float? Hp { get; set; }
    /// <summary>HE: the damage at the target that 9 of 10 throws reach at least, with the small differences of aim, spot and timing.</summary>
    public float? HpLow { get; set; }
    /// <summary>HE: how much of a player at the target the explosion reaches past walls and ledges (1: all of them).</summary>
    public float? HpSeen { get; set; }

    /// <summary>
    /// Molotovs: real fires of this throw and of throws a little off, as a player makes them (flames: x y z one after the
    /// other), and the share of them that set every target spot on fire (-1: not lit yet).
    /// </summary>
    public List<float[]>? Fires { get; set; }
    public float FireSure { get; set; } = -1;
    public bool Incendiary { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public int FiresBurningAll => Fires is null ? 0 : (int)MathF.Round(FireSure * Fires.Count);

    public ThrowSpec Spec => new(Feet, Pitch, Yaw, Tech, Click) { Speed = MoveSpeed, Lowered = Tech.Jumps() ? 0 : (Tech.Moves() ? ReleaseLow : EyeLow) ?? 0 };
}

/// <summary>The results of a saved setup, and the setup as it was searched.</summary>
public sealed class KeptResults
{
    public SearchSetup Found { get; set; } = new();
    public List<LineupResult> Results { get; set; } = [];
}

public sealed class MapSession
{
    public string Map { get; set; } = "";
    public SearchSetup Current { get; set; } = new();
    public List<SearchSetup> Saved { get; set; } = [];
    public List<LineupResult> Results { get; set; } = [];
    /// <summary>The setup the results were found with: they stay usable while the next one is being prepared. (Null in older files.)</summary>
    public SearchSetup? Found { get; set; }
    /// <summary>The results of the saved setups, by setup id.</summary>
    public Dictionary<string, KeptResults> Kept { get; set; } = [];
    public HashSet<string> TipsShown { get; set; } = [];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    public static string FileFor(string dataDir, string map) => Path.Combine(dataDir, $"{map}.json");

    public static MapSession Load(string dataDir, string map)
    {
        try
        {
            var f = FileFor(dataDir, map);
            if (File.Exists(f))
            {
                var s = JsonSerializer.Deserialize<MapSession>(File.ReadAllText(f), Json);
                if (s is not null) { s.Map = map; s.EnsureIds(); s.KeepResults(); return s; }
            }
        }
        catch
        {
            // Unreadable file: start fresh, keep the old one aside.
            var f = FileFor(dataDir, map);
            if (File.Exists(f)) File.Move(f, f + ".broken", true);
        }
        return new MapSession { Map = map };
    }

    /// <summary>Setups from before they had ids: the current one is the saved one with the same name.</summary>
    public void EnsureIds()
    {
        foreach (var s in Saved.Where(s => s.Id.Length == 0)) s.Id = Guid.NewGuid().ToString("N");
        if (Current.Id.Length == 0)
            Current.Id = Saved.FirstOrDefault(s => s.Name == Current.Name && s.Name != SetupName.Empty)?.Id ?? Guid.NewGuid().ToString("N");
    }

    /// <summary>Puts a copy of the current setup under the saved ones, in the place of its older version.</summary>
    public void KeepCurrent()
    {
        EnsureIds();
        var copy = Current.Clone();
        int at = Saved.FindIndex(s => s.Id == Current.Id);
        if (at >= 0) Saved[at] = copy; else Saved.Add(copy);
        KeepResults();
    }

    /// <summary>Stores the results with their setup, when that one is saved: after a search, and when it is saved later.</summary>
    public void KeepResults()
    {
        if (Found is { Id.Length: > 0 } f && Results.Count > 0 && Saved.Any(s => s.Id == f.Id))
            Kept[f.Id] = new KeptResults { Found = f, Results = Results };
    }

    /// <summary>Deletes a saved setup and its lineups (the current setup stays, also when it was that one).</summary>
    public void Delete(string id)
    {
        Saved.RemoveAll(s => s.Id == id);
        Kept.Remove(id);
    }

    /// <summary>Makes a saved setup the current one, with its results if it has any. True: the results changed.</summary>
    public bool Load(SearchSetup saved)
    {
        // the results on the table belong to a setup that isn't saved: keep both, they would be gone
        if (Found is { } f && f.Id == Current.Id && Results.Count > 0 && Saved.All(s => s.Id != f.Id)) KeepCurrent();
        Current = saved.Clone();
        if (!Kept.TryGetValue(saved.Id, out var kept)) return false;
        (Found, Results) = (kept.Found, kept.Results);
        return true;
    }

    /// <summary>Written beside the old file and then put in its place: a crash meanwhile must not cost the map's setups.</summary>
    public void Save(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        var file = FileFor(dataDir, Map);
        File.WriteAllText(file + ".new", JsonSerializer.Serialize(this, Json));
        File.Move(file + ".new", file, true);
    }
}

public static class VecExt
{
    public static Vector3 V3(this V v) => v;
}
