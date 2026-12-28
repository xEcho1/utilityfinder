using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Sim;
using UtilityFinder.Util;

namespace UtilityFinder.Search;

/// <summary>
/// Finds lineups for one SearchSetup. First the reference search (ReferenceSearch below: anchored spots, aims on
/// corners and edge intersections, any number of bounces). If that finds nothing, the direct-arc search:
///  1. sample standing spots inside the throw areas;
///  2. per spot/technique/click, aim at the ballistic solutions toward the target (coarse pass);
///  3. refine the closest ones with a pattern search on pitch/yaw (engine simulation);
///  4. measure aim and position tolerance of the hits;
///  5. add round timing and rank.
/// Everything runs as awaits on simulator results, resumed on the game thread.
/// </summary>
public sealed class Searcher(UtilityFinderConfig cfg, Simulator sim, ThrowModel model, MapStore map, Action<string>? log = null)
{
    private void Log(string msg) => log?.Invoke("[UF search] " + msg);
    private System.Diagnostics.Stopwatch _clock = new();
    private string T => $"{_clock.Elapsed.TotalSeconds,6:0.0}s";
    private static string D(Cand c) => FormattableString.Invariant(
        $"feet ({c.Spec.Feet.X:0} {c.Spec.Feet.Y:0} {c.Spec.Feet.Z:0}) {c.Spec.Tech} {c.Spec.Click} pitch {c.Spec.Pitch:0.00} yaw {c.Spec.Yaw:0.00} -> ") +
        (c.Res is null ? "not run" : !c.Res.Detonated ? "no detonation" :
            FormattableString.Invariant($"landed ({c.Res.Position.X:0} {c.Res.Position.Y:0} {c.Res.Position.Z:0}) miss {c.Miss:0.0} u"));

    private const float Gravity = 320f; // sv_gravity 800 * grenade gravity 0.4

    /// <summary>Sets the server's speed (nothing outside the game).</summary>
    public Action<float>? SetTimescale { get; set; }

    /// <summary>
    /// The server runs faster only while grenades really fly. The rest, most of a search, is calculation on other
    /// threads: it gets no faster by that, and players can move normally meanwhile.
    /// </summary>
    private async Task<TR> Thrown<TR>(Func<Task<TR>> engineWork)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        float game = CounterStrikeSharp.API.Server.CurrentTime;
        Log(FormattableString.Invariant($"{T} {game - _gameStart:0.0} s of game time so far, grenades next"));
        SetTimescale?.Invoke(cfg.SearchTimescale);
        (Status.Throwing, Status.Speed) = (true, cfg.SearchTimescale);
        try { return await engineWork(); }
        finally
        {
            SetTimescale?.Invoke(1);
            Status.Throwing = false;
            Log(FormattableString.Invariant($"{T} server at {cfg.SearchTimescale:0.#}x for {clock.Elapsed.TotalSeconds:0.0} s, {CounterStrikeSharp.API.Server.CurrentTime - game:0.0} s of game time"));
        }
    }

    private float _gameStart;
    /// <summary>What the running (or last) search does and has done, for the players.</summary>
    public SearchStatus Status { get; private set; } = new();
    private string Phase { set => Status.Step = value; }
    public int Found { get; private set; }
    private bool _cancel;
    private TargetShape? _shape;

    public void Cancel()
    {
        _cancel = true;
        sim.CancelAll();
    }

    private sealed class Cand
    {
        public required ThrowSpec Spec;
        public SimResult? Res;
        public float Miss = float.MaxValue;
        /// <summary>Moving throws without a reference: where the player starts to run, and how far it is to the jump.</summary>
        public Vector3? Start;
        public float Run;
    }

    /// <summary>
    /// Finds lineups for a setup. Flashes: when nothing pops at the flash point, the setup gets the next best one
    /// (FlashAsked, FlashNext) and the results are for that.
    /// </summary>
    public async Task<List<LineupResult>> RunAsync(SearchSetup s, Task<Timing> timing)
    {
        _clock = System.Diagnostics.Stopwatch.StartNew();
        long flown = sim.Completed;
        Status = new SearchStatus { Real = () => sim.Completed - flown };
        _gameStart = CounterStrikeSharp.API.Server.CurrentTime;
        _cancel = false;
        _reach = null;
        _anywhere = false;
        (_only, _seeds) = (null, null);
        (_details, _detailsLoaded) = (null, false);
        (s.FlashAsked, s.FlashNext) = (null, []);
        s.DropOldChoices();
        _weights = Ranker.Weighted(cfg, s.Importance);
        if (s.Target is null) throw new InvalidOperationException("Set a target first.");
        try
        {
            return s.Nade != NadeType.Flash || !cfg.ReferenceSearch || map.Bvh is not { } bvh
                ? await Effects(await SearchTarget(s, timing), s) : await SearchFlash(s, timing, bvh);
        }
        finally { (_anywhere, _only, _seeds, _details) = (false, null, null, null); }
    }

    /// <summary>Results count when they pop at the (suggested) flash point, whatever the flash hit test says.</summary>
    private bool _anywhere;
    /// <summary>Search only these spots.</summary>
    private List<Spot>? _only;
    /// <summary>Throws of the flash scan that pop near the point, by spot.</summary>
    private Dictionary<Vector3, List<Pop>>? _seeds;
    private DetailFinder? _details;
    private bool _detailsLoaded;

    private async Task<List<LineupResult>> SearchFlash(SearchSetup s, Task<Timing> timing, Bvh bvh)
    {
        var asked = s.Target!.Value.V3();
        float radius = s.Radius > 0 ? s.Radius : DefaultRadius(s.Nade);
        Phase = "Finding where flashes can pop";
        _reach = await BuildReach(s);
        var features = FeatureCache.GetValue(map.SightBvh ?? bvh, b => new MapFeatures(b));
        var all = AllSpots(s, bvh);
        if (all.Count == 0) throw new InvalidOperationException(NoSpots(s));
        // mostly corners and walls, some open ground; spread over the areas
        var fixedSpots = Spread(all.Where(x => x.Kind != SpotKind.Free).ToList(), 90);
        var spots = fixedSpots.Concat(Spread(all.Where(x => x.Kind == SpotKind.Free).ToList(), 120 - fixedSpots.Count)).ToList();
        var screen = new RefScreen(bvh, features, model, cfg, map.PlayerBvh, map.SightBvh);
        Status.StartRound("all around, for where flashes pop", spots.Select(x => x.Feet), () => screen.Thrown);
        var pops = await Task.Run(() => screen.Pops(spots, s.Nade, asked, 6f, () => _cancel));
        Status.EndRound();
        Check();
        _shape = TargetShape.Of(s, radius, map.PlayerBvh)!;
        float nearest = pops.Count > 0 ? pops.Min(p => Vector3.Distance(p.Position, asked)) : float.MaxValue;
        Log(FormattableString.Invariant($"{T} flash scan: {pops.Count} pops from {spots.Count} of {all.Count} spots, the nearest {nearest:0} u from the flash point"));

        // far from everything that pops: no need to look closely
        Dictionary<Vector3, List<Pop>> Near(Vector3 at) => pops.Where(q => Vector3.Distance(q.Position, at) <= radius + 128f)
            .GroupBy(q => q.Spot).ToDictionary(g => spots[g.Key].Feet, g => g.ToList());
        _seeds = Near(asked);
        if (nearest <= radius + 128f || pops.Any(p => IsHitAt(p.Position, s, asked, radius)))
        {
            var found = await SearchTarget(s, timing);
            if (found.Count > 0) return found;
        }
        else Log($"{T} the flash point is out of reach from the throw areas");

        Phase = "Finding the next best flash point";
        var sight = map.SightBvh;
        var next = await Task.Run(() => FlashPoints.Find(pops, asked, s.FlashViews, radius, sight is null ? null : sight.LineOfSight));
        Check();
        foreach (var p in next)
            Log(FormattableString.Invariant($"  next best ({p.Point.X:0} {p.Point.Y:0} {p.Point.Z:0}): {p.Away:0} u away, {p.Seen} of {p.Views} viewpoints white for at least {p.LeastWhite:0.0} s, {p.Throws} pops from {p.Spots} spots"));
        var trial = s.Clone();
        _anywhere = true;
        foreach (var p in next)
        {
            var at = p.Point.V3();
            trial.SetTarget(p.Point);
            // only from where it can be reached, the spots with the most throws first
            _seeds = Near(at);
            _only = spots.Where(q => _seeds.ContainsKey(q.Feet)).OrderByDescending(q => _seeds[q.Feet].Count(o => Vector3.Distance(o.Position, at) <= radius)).Take(40).ToList();
            var found = await SearchTarget(trial, timing);
            if (found.Count == 0) continue;
            s.SetTarget(p.Point);
            (s.FlashAsked, s.FlashNext) = (asked, next);
            return found;
        }
        return [];
    }

    /// <summary>At most so many, evenly out of the list.</summary>
    private static List<Spot> Spread(List<Spot> spots, int max)
        => max <= 0 ? [] : spots.Count <= max ? spots : Enumerable.Range(0, max).Select(i => spots[(int)((long)i * spots.Count / max)]).ToList();

    /// <summary>The chosen spawns: exact places, like a corner, but without anything to line up.</summary>
    private static List<Spot> SpawnSpots(SearchSetup s)
        => s.Spawns.Select(p => new Spot(p.At.V3(), SpotKind.Spawn) { MarkNote = p.Name }).ToList();

    /// <summary>The corners of the throw areas and the spawns.</summary>
    private static List<Vector3> Starts(SearchSetup s) => s.ClosedAreas.SelectMany(a => a.Corners).Concat(s.Spawns.Select(p => p.At)).Select(c => c.V3()).ToList();

    private List<Spot> AllSpots(SearchSetup s, Bvh bvh)
    {
        var all = SpawnSpots(s);
        foreach (var area in s.ClosedAreas)
            all.AddRange(SpotFinder.FindEnough(map.PlayerBvh ?? bvh, area.Corners.Select(c => c.V3()).ToList(), cfg.GridStep / 2f, cfg.MaxSpots, reach: _reach));
        return all;
    }

    private async Task<List<LineupResult>> SearchTarget(SearchSetup s, Task<Timing> timing)
    {
        Found = 0;
        var shape = _shape = TargetShape.Of(s, s.Radius > 0 ? s.Radius : DefaultRadius(s.Nade), map.PlayerBvh)!;
        if (shape.Spots is not null && map.Bvh is { } walls)
        {
            // molotovs: where in this map's walls and corridors a fire surely burns every spot
            Phase = "Working out where a fire burns every spot";
            var guess = System.Diagnostics.Stopwatch.StartNew();
            if (await TargetShape.LandingFor(shape, walls, map.Map) is { } land)
            {
                shape = _shape = shape.WithLanding(land);
                Log(FormattableString.Invariant($"{T} fire guess in {guess.Elapsed.TotalSeconds:0.0} s: best {land.Best * 100:0}% at ({shape.Center.X:0} {shape.Center.Y:0} {shape.Center.Z:0}), counts from {shape.Accept * 100:0}%, {shape.Goals.Count} goals: {string.Join(" ", shape.Goals.Select(g => $"({g.X:0} {g.Y:0} {g.Z:0})"))}"));
            }
        }
        var target = shape.Center;
        float radius = shape.Radius;

        long simsAtStart = sim.Completed;
        Log(FormattableString.Invariant($"start: {s.Nade} target ({target.X:0} {target.Y:0} {target.Z:0}) {shape.Describe()}, techniques {string.Join("/", cfg.ActiveTechniques)}, timescale {cfg.SearchTimescale}"));

        Phase = "Finding where players can get to";
        _reach ??= await BuildReach(s);
        if (cfg.ReferenceSearch && map.Bvh is { } bvh)
        {
            var found = await ReferenceSearch(s, timing, bvh, target, radius);
            if (found.Count > 0 || _seeds is not null) return found; // (a flash scan has tried the direct ones)
            Log($"{T} no lineup on an aim reference; trying direct arcs (aim without a reference)");
        }

        // 1. Standing spots
        Phase = "Choosing spots for direct throws";
        var spots = SampleSpots(s);
        Log($"{T} {spots.Count} spots (grid {cfg.GridStep} u, max {cfg.MaxPositions})");
        if (spots.Count == 0) throw new InvalidOperationException(NoSpots(s));

        // 2. Coarse pass
        Phase = "Trying direct throws, without anything to aim at";
        Status.StartRound("a grid over your area, direct throws", spots, null);
        Status.EndRound();
        var coarse = new List<Cand>();
        var spawned = s.Spawns.Select(p => p.At.V3()).ToHashSet();
        foreach (var feet in spots)
        foreach (var tech in cfg.ActiveTechniques)
        foreach (var click in new[] { Click.Left, Click.Both, Click.Right })
        {
            if (model.MoveSpeed(tech) > 0)
            {
                // the player starts on the spot and runs towards the target: the throw leaves further on
                foreach (float run in spawned.Contains(feet) ? [24f, cfg.RunUpDistance, 180f] : new[] { cfg.RunUpDistance })
                foreach (var goal in shape.Goals.Take(3))
                {
                    float bearing = MathUtil.Angles(goal - feet).yaw;
                    if (Running(feet, tech, click, 0, bearing, run) is not { } off) continue;
                    foreach (var (pitch, yaw) in BallisticAims(off, goal))
                        if (Running(feet, tech, click, pitch, yaw, run) is { } spec) coarse.Add(new Cand { Spec = spec, Start = feet, Run = run });
                }
                continue;
            }
            if (tech.Jumps() && map.PlayerBvh is { } solid && !SpotFinder.JumpClear(solid, feet, default, tech.Crouched())) continue;
            var baseSpec = new ThrowSpec(feet, 0, 0, tech, click) { Lowered = !tech.Jumps() && map.PlayerBvh is { } under ? Camera.Lowered(under, feet) : 0 };
            foreach (var goal in shape.Goals.Take(3))
            foreach (var (pitch, yaw) in BallisticAims(baseSpec, goal))
                coarse.Add(new Cand { Spec = baseSpec.WithAngles(pitch, yaw) });
        }
        if (coarse.Count == 0) throw new InvalidOperationException("The target is out of throwing range from every spot.");
        Log($"{T} coarse pass: {coarse.Count} direct-arc throws");
        await Thrown(() => Evaluate(coarse, s, target));
        Check();
        Log($"{T} coarse done: {coarse.Count(c => c.Res is { Detonated: true })} detonated, " +
            $"{coarse.Count(c => c.Miss <= radius)} within {radius:0} u, {coarse.Count(c => c.Miss <= MathF.Max(radius * 8f, 250f))} within {MathF.Max(radius * 8f, 250f):0} u");
        foreach (var c in coarse.OrderBy(c => c.Miss).Take(10)) Log("  closest: " + D(c));

        // 3. Refine the closest, keeping variety (one per spot/technique/click).
        Phase = "Correcting the closest throws";
        float keepWithin = MathF.Max(radius * 8f, 250f);
        var seeds = coarse.Where(c => c.Res is { Detonated: true } && c.Miss < keepWithin)
            .OrderBy(c => c.Miss)
            .DistinctBy(c => (c.Start ?? c.Spec.Feet, c.Run, c.Spec.Tech, c.Spec.Click))
            .Take(cfg.RefineCandidates)
            .ToList();
        Log($"{T} refining {seeds.Count} seeds");
        var refined = await Thrown(() => Task.WhenAll(seeds.Select(c => Refine(c, s, target))));
        Check();
        for (int i = 0; i < seeds.Count; i++)
            Log(FormattableString.Invariant($"  refine {seeds[i].Miss,7:0.0} -> {refined[i].Miss,7:0.0} u  ") + D(refined[i]));

        var hits = refined.Where(c => IsHit(c.Res!, s, target, radius)).ToList();
        Found = hits.Count;
        Log($"{T} {hits.Count} hits after refining");
        if (hits.Count == 0) { Log($"{T} done: nothing found, {sim.Completed - simsAtStart} throws simulated"); return []; }

        // It can be reached after all: the same throws once more, this time lined up with something. Without that nobody can repeat them.
        if (cfg.ReferenceSearch && map.Bvh is { } mesh)
        {
            var features = Features(map.SightBvh ?? mesh);
            Vector3 From(Cand c) => c.Start ?? c.Spec.Feet;
            var places = hits.Select(From).Distinct().Select(p => new Spot(p, spawned.Contains(p) ? SpotKind.Spawn : SpotKind.Free)).ToList();
            var details = await LoadDetails(s);
            var aimed = new List<LineupResult>();
            _seeds = hits.GroupBy(From).ToDictionary(g => g.Key, g => g.Select(c => new Pop(c.Res!.Position, 0, c.Spec.Tech, c.Spec.Click, c.Spec.Pitch, c.Spec.Yaw)).ToList());
            try { aimed = await ReferencePass(s, timing, mesh, features, places, target, radius, details, "where a direct throw hit"); }
            finally { _seeds = null; }
            Log($"{T} {aimed.Count} of these throws can be lined up with something");
            if (aimed.Count > 0) { Found = aimed.Count; return aimed; }
        }

        // 4. Tolerance for the most promising hits (simplest technique first, then closest).
        Phase = "Measuring how exact you have to be";
        var top = Ranker.Spread(hits.OrderByDescending(c => Ranker.ComplexityScore(c.Spec.Tech)).ThenBy(c => c.Miss), c => c.Spec.Feet).Take(cfg.ToleranceCandidates).ToList();
        var results = await Thrown(() => Task.WhenAll(top.Select(c => Measure(c, s, target, radius))));
        Check();
        Log($"{T} tolerances measured");

        // 5. Timing and ranking
        Phase = "Ranking the lineups";
        foreach (var r in results)
        {
            var start = r.StepEnd.V3();
            if (SpawnSpots(s).Where(p => Vector3.Distance(p.Feet, start) < 1f).Select(p => (Spot?)p).FirstOrDefault() is { } spawn)
                (r.SpotKind, r.SpotNote) = (SpotKind.Spawn, spawn.Describe(r.Yaw));
        }
        await Task.Run(async () => (await timing).Apply(results, model));
        var ranked = Ranker.Rank(results, _weights);
        Log($"{T} done: {ranked.Count} lineups, {sim.Completed - simsAtStart} throws simulated");
        return ranked;
    }

    /// <summary>
    /// What the grenade does at the target. HE: the damage to a player at its middle. Molotovs: each lineup's throw is lit
    /// for real, with the small differences of aim, spot and timing a player has, and ranked by how many of these fires set
    /// every target spot on fire.
    /// </summary>
    private async Task<List<LineupResult>> Effects(List<LineupResult> results, SearchSetup s)
    {
        if (s.Nade == NadeType.HE && _shape is { } he)
        {
            // the damage to a player at the target, past walls and ledges; and what 9 of 10 throws do at least
            var walls = map.Bvh;
            Func<Vector3, Vector3, bool>? clear = walls is null ? null : walls.LineOfSight;
            float heClock = ThrowModel.ClockStep(CounterStrikeSharp.API.Server.CurrentTime);
            await Task.Run(() => Parallel.ForEach(results, r =>
            {
                var at = r.Detonation.V3();
                r.Hp = MathF.Round(Blast.Damage(at, he.Center, clear));
                if (walls is null) return;
                r.HpSeen = Blast.Seen(at, he.Center, clear!);
                var sim = new FastSim(walls);
                var hp = ThrowCheck.Launches(model, r.Spec, r.RunStart is null ? 0f : 4f, heClock)
                    .Select(l => sim.Run(NadeType.HE, l.pos, l.vel)).Select(f => f.Detonated ? Blast.Damage(f.Position, he.Center, clear) : 0f)
                    .OrderBy(x => x).ToList();
                r.HpLow = MathF.Round(hp[(int)MathF.Floor(hp.Count * 0.1f)]);
            }));
            if (walls is not null)
            {
                // by the damage most throws do, in steps of 10 HP; the search's order within a step
                var byHp = results.Select((r, i) => (r, i)).OrderByDescending(x => MathF.Floor((x.r.HpLow ?? 0) / 10f)).ThenBy(x => x.i).Select(x => x.r).ToList();
                results.Clear(); results.AddRange(byHp);
                Log($"{T} HE damage at the target: " + string.Join(" ", results.Select(r => FormattableString.Invariant($"{r.Hp:0}/{r.HpLow:0}{(r.HpSeen < 0.99f ? $" ({r.HpSeen * 100:0}% seen)" : "")}"))));
            }
            return results;
        }
        if (s.Nade != NadeType.Molly || _shape?.Spots is not { Count: > 0 } spots || results.Count == 0) return results;
        bool inc = _shape.Incendiary;
        // the ones the guess is surer of first
        if (_shape.Landing is { } guess)
        {
            var sorted = results.Select((r, i) => (r, i, sure: Fire.Start(r.Detonation.V3(), guess.Walls) is { } at && guess.At(at) >= 0.7f)).OrderByDescending(x => x.sure).ThenBy(x => x.i).Select(x => x.r).ToList();
            results.Clear(); results.AddRange(sorted);
        }
        var top = results.Take(cfg.FireCheckLineups).ToList();
        float clock = ThrowModel.ClockStep(CounterStrikeSharp.API.Server.CurrentTime);
        int each = ThrowCheck.Launches(model, top[0].Spec).Count();
        Phase = "Lighting fires to see how surely each lineup burns the target";
        Log($"{T} lighting {each} fires for each of {top.Count} lineups ({Fire.Name(inc)}, {spots.Count} spots to burn)");
        var lit = await Thrown(() => Task.WhenAll(top.Select(async r =>
        {
            var launches = ThrowCheck.Launches(model, r.Spec, r.RunStart is null ? 0f : 4f, clock).ToList();
            var fires = await Task.WhenAll(launches.Select(l => sim.RunFire(l.pos, l.vel, inc)));
            return (r, fires);
        })));
        Check();
        foreach (var (r, fires) in lit)
        {
            var flames = fires.Select(f => f.Flames ?? []).ToList();
            r.Fires = flames.Select(f => Fire.Pack(f)).ToList();
            r.FireSure = flames.Count == 0 ? 0 : flames.Count(f => Fire.BurnsAll(f, spots, inc, map.Bvh is { } walls ? walls.LineOfSight : null)) / (float)flames.Count;
            r.Incendiary = inc;
            Log(FormattableString.Invariant($"  fire {r.FiresBurningAll}/{flames.Count} burn all spots, {flames.Count(f => f.Count == 0)} without fire: ") +
                FormattableString.Invariant($"lands ({r.Detonation.X:0} {r.Detonation.Y:0} {r.Detonation.Z:0}) {r.Tech}"));
        }
        // surest first (in steps of a tenth, so the ranking still counts within a step); the rest were not lit
        var order = results.Select((r, i) => (r, i)).ToDictionary(x => x.r, x => x.i);
        return top.OrderByDescending(r => MathF.Floor(r.FireSure * 10 + 1e-4f)).ThenBy(r => order[r]).Concat(results.Skip(top.Count)).ToList();
    }

    // ---------------------------------------------------------------- reference search

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Bvh, MapFeatures> FeatureCache = new();
    /// <summary>A map's edges; worked out once (takes a moment: not on the game thread).</summary>
    public static MapFeatures Features(Bvh sight) => FeatureCache.GetValue(sight, b => new MapFeatures(b));


    /// <summary>
    /// Lineups a player can recreate: stand on an anchored spot (corner, wall end, wall; then a free grid), put the
    /// crosshair on a corner or an edge intersection, throw. Every such aim is thrown in FastSim (managed physics on
    /// the collision mesh, all bounces), the robust ones in the engine, the confirmed ones measured like any lineup.
    /// </summary>
    private async Task<List<LineupResult>> ReferenceSearch(SearchSetup s, Task<Timing> timing, Bvh bvh, Vector3 target, float radius)
    {
        Phase = "Finding spots and things to aim at";
        // edges you can see (no invisible clips) for aim references; player collision (clips included) for spots
        var features = FeatureCache.GetValue(map.SightBvh ?? bvh, b => new MapFeatures(b));
        var all = _only ?? AllSpots(s, bvh);
        _corners = StepCorners(all);
        Log($"{T} reference search: {all.Count} spots (" + string.Join(", ", all.GroupBy(x => x.Kind).Select(g => $"{g.Count()} {g.Key}")) +
            $"), {features.Edges.Count} map edges");
        if (all.Count == 0) throw new InvalidOperationException(NoSpots(s));

        // Spots a player can walk into first; free spots (no wall to find them by) only if those give nothing.
        var anchoredSpots = all.Where(x => x.Kind != SpotKind.Free).ToList();
        var freeSpots = all.Where(x => x.Kind == SpotKind.Free).ToList();
        var details = await LoadDetails(s);
        if (cfg.AlwaysUseFreeSpots || _only is not null || (anchoredSpots.Count == 0 && _seeds is not null))
            return await ReferencePass(s, timing, bvh, features, all, target, radius, details, _only is not null ? "where flashes get near the point" : "all spots in your area");
        // no wall in the areas: those just outside come before the open floor
        if (anchoredSpots.Count == 0) return await MorePlaces(s, timing, bvh, features, [], freeSpots, [], target, radius, details);
        var found = await ReferencePass(s, timing, bvh, features, anchoredSpots, target, radius, details, "corners and walls in your area");
        if (_seeds is null) return await MorePlaces(s, timing, bvh, features, anchoredSpots, freeSpots, found, target, radius, details);
        if (found.Count > 0 || freeSpots.Count == 0) return found;
        // flashes: the scan knows from which open spots anything pops near the point
        freeSpots = freeSpots.Where(x => _seeds.ContainsKey(x.Feet)).ToList();
        if (freeSpots.Count == 0) return found;
        Log($"{T} nothing from the {anchoredSpots.Count} corner/wall spots; trying the {freeSpots.Count} free spots");
        return await ReferencePass(s, timing, bvh, features, freeSpots, target, radius, details, "open spots in your area");
    }

    /// <summary>
    /// The lineups stand at only a few places (or there are none): the search goes on away from those places, in steps,
    /// until they are spread over enough: corner and wall spots in the areas the first pass had no room for (more than
    /// MaxSpots), then those just outside the outlines (one drawn from corner to corner easily cuts off the wall beside it),
    /// then open spots. Corner and wall spots are ranked together; open ones follow after all of them.
    /// </summary>
    private async Task<List<LineupResult>> MorePlaces(SearchSetup s, Task<Timing> timing, Bvh bvh, MapFeatures features, List<Spot> searched,
        List<Spot> open, List<LineupResult> walls, Vector3 target, float radius, DetailFinder? details)
    {
        int enough = walls.Count == 0 ? Math.Max(1, cfg.MinPlaces) : cfg.MinPlaces;
        int Places() => Ranker.Places(walls.Where(r => !r.ByLuck).Select(UI.LineupMatch.Stand)); // where one lines up, not where a run or a step ends
        if (Places() >= enough || !s.ClosedAreas.Any()) return walls;
        Phase = "Too few places so far, looking for more spots";
        var solid = map.PlayerBvh ?? bvh;
        int cap = Math.Max(1, cfg.MaxSpots * 6 / 10);
        var tried = searched.ToList();

        List<Spot> New(IEnumerable<Spot> spots)
        {
            var at = walls.Select(UI.LineupMatch.Stand).ToList();
            return Spread(spots.Where(x => !at.Any(p => Vector3.Distance(p, x.Feet) < Ranker.PlaceSize)
                                           && !tried.Any(o => Vector3.DistanceSquared(o.Feet, x.Feet) < 4f * 4f)).ToList(), cap);
        }
        async Task<List<LineupResult>> Pass(List<Spot> spots, string what, bool outside = false)
        {
            if (spots.Count == 0) return [];
            Log($"{T} the lineups stand at {Places()} places, {enough} wanted; throwing from {spots.Count} more: {what}");
            tried.AddRange(spots);
            _corners = StepCorners(spots);
            return await ReferencePass(s, timing, bvh, features, spots, target, radius, details, what, outside);
        }

        if (searched.Count >= cfg.MaxSpots)
        {
            var closer = s.ClosedAreas.SelectMany(a => SpotFinder.FindEnough(solid, a.Corners.Select(c => c.V3()).ToList(), cfg.GridStep / 2f, cfg.MaxSpots * 3, reach: _reach));
            walls = Ranker.Rank(walls.Concat(await Pass(New(closer.Where(x => x.Kind != SpotKind.Free)), "more corners and walls in your area")), _weights);
        }
        if (Places() < enough && cfg.NearOutline > 0)
        {
            var near = await Task.Run(() => s.ClosedAreas.SelectMany(a => SpotFinder.Find(solid, a.Corners.Select(c => c.V3()).ToList(), cfg.GridStep / 2f, cfg.MaxSpots, 8f, _reach, cfg.NearOutline)).ToList());
            var extra = await Pass(New(near), FormattableString.Invariant($"corners and walls up to {cfg.NearOutline:0} u outside your area"), outside: true);
            foreach (var r in extra) { r.Outside = true; r.SpotNote = "just outside your area: " + r.SpotNote; }
            walls = Ranker.Rank(walls.Concat(extra), _weights);
        }
        var all = walls;
        if (Places() < enough) all = walls.Concat(Ranker.Rank(await Pass(New(open), "open spots in your area"), _weights)).ToList();
        all = Ranker.WithoutLuck(all); // every pass kept its own best when it had nothing else
        Found = all.Count;
        Log($"{T} in all {all.Count} lineups at {Ranker.Places(all.Select(UI.LineupMatch.Stand))} places");
        return all;
    }

    /// <summary>The map's textures around the throw areas, for this search only. Null (no detail aims) when there are none.</summary>
    private async Task<DetailFinder?> LoadDetails(SearchSetup s)
    {
        if (_detailsLoaded) return _details;
        _detailsLoaded = true;
        if (!cfg.TextureDetails || map.LookFile is not { } file) return null;
        const float reach = 2000f; // farther away a texture detail is too small to aim at (antennas on far roofs still are not)
        var pts = Starts(s);
        var min = pts.Aggregate(Vector3.Min) - new Vector3(reach); var max = pts.Aggregate(Vector3.Max) + new Vector3(reach);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var look = await Task.Run(() => MapLook.Load(file, min, max));
            Log(FormattableString.Invariant($"{T} map textures: {look.TriangleCount} visible triangles near the throw areas, {sw.Elapsed.TotalSeconds:0.0} s"));
            return _details = new DetailFinder(look);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or EndOfStreamException)
        {
            Log($"{T} map textures unreadable, searching without them: {ex.Message}");
            return null;
        }
    }

    private async Task<List<LineupResult>> ReferencePass(SearchSetup s, Task<Timing> timing, Bvh bvh, MapFeatures features, List<Spot> spots,
        Vector3 target, float radius, DetailFinder? details, string from, bool outside = false)
    {
        Phase = "Preparing the spots";
        var corners = _corners;
        _corners = [];
        var areas = s.ClosedAreas.Select(a => a.Corners.Select(c => new Vector2(c.V3().X, c.V3().Y)).ToList()).ToList();
        var screen = new RefScreen(bvh, features, model, cfg, map.PlayerBvh, map.SightBvh, details)
        {
            Goals = _shape is { Goals.Count: > 1 } wide ? wide.Goals : null,
            Seeds = _seeds, SeedsOnly = _only is not null || (_seeds is not null && spots.All(x => x.Kind == SpotKind.Free)),
            StepFrom = corners,
            Inside = p => (outside || areas.Any(a => MathUtil.PointInPolygon(new Vector2(p.X, p.Y), a))) && _reach?.CanStand(p) != false,
        };
        var nade = s.Nade;
        int before = Status.Hits;
        Status.StartRound(from, spots.Select(x => x.Feet), () => screen.Thrown);
        Phase = "Trying throws at corners, edges and marks to aim at";
        var list = await Task.Run(() => screen.Run(spots, nade, target, p => IsHitAt(p, s, target, radius), radius,
            () => _cancel, (d, n) => (Status.Done, Status.Hits) = (d, before + n)));
        Status.EndRound();
        Status.Hits = before + list.Count;
        long refsTotal = screen.References, thrown = screen.Thrown;
        var pre = list;
        Check();
        if (details is not null && pre.Count > 0)
        {
            Phase = "Looking for clearer marks to aim at";
            pre = await Task.Run(() => screen.UseDetails(pre, nade, target, p => IsHitAt(p, s, target, radius), () => _cancel));
            Check();
            Log($"{T} texture details: {pre.Count(c => c.Ref.Kind == RefKind.Surface && c.Ref.Score > 10f)} lineups aim at one, " +
                $"{pre.Count(c => c.Ref.Kind == RefKind.Surface && c.Ref.Score <= 10f)} on plain surfaces, {pre.Count(c => c.Spot.Mark is not null && c.Spot.Kind == SpotKind.Wall)} at a wall with an edge underfoot, {pre.Count(c => c.Spot.Mark is not null && c.Spot.Kind == SpotKind.Free)} open spots with a floor mark");
        }
        Log($"{T} {spots.Count} spots: {refsTotal} aim references, {thrown} FastSim throws, {pre.Count} land in the target ({screen.ScanHits} from the aim scan, {screen.StepHits} after a side-step from one of {corners.Count} corners and spawns)");
        foreach (var c in pre.OrderByDescending(c => c.Score).Take(10))
            Log(FormattableString.Invariant($"  candidate score {c.Score:0} robust {c.Robust:0.00} miss {c.Miss:0.0} u: {c.Spot.Kind} ({c.Spot.Feet.X:0} {c.Spot.Feet.Y:0}) {c.Spec.Tech} {c.Spec.Click} pitch {c.Spec.Pitch:0.00} yaw {c.Spec.Yaw:0.00}, {(c.Crouch ? "crouched: " : "")}{c.Ref.Note}"));
        if (pre.Count == 0) return [];

        // Engine confirmation: best first, at most 3 per spot and one per reference.
        var picked = new List<RefScreen.Candidate>();
        var perSpot = new Dictionary<Vector3, int>();
        int eachSpot = Math.Clamp(cfg.ConfirmCandidates / pre.Select(c => c.Spot.Feet).Distinct().Count(), 3, 12); // a spawn alone gets more tries
        Log($"{T} they stand at {Ranker.Places(pre.Select(c => c.Spot.Feet))} places ({Ranker.PlaceSize:0} u apart); the engine gets them in turns");
        foreach (var c in Ranker.Spread(CornersFirst(pre, c => c, c => (c.Spot.Feet, c.Spec.Tech, c.Crouch), cfg.ConfirmCandidates / 3), c => c.Spot.Feet))
        {
            if (picked.Count >= cfg.ConfirmCandidates) break;
            if (picked.Any(o => o.Spot.Feet == c.Spot.Feet && (RefScreen.SameThrow(o, c)
                    || (MathF.Abs(o.Ref.Pitch - c.Ref.Pitch) < 0.01f && MathF.Abs(o.Ref.Yaw - c.Ref.Yaw) < 0.01f)))) continue;
            if (perSpot.GetValueOrDefault(c.Spot.Feet) >= eachSpot) continue;
            perSpot[c.Spot.Feet] = perSpot.GetValueOrDefault(c.Spot.Feet) + 1;
            picked.Add(c);
        }
        Phase = "Testing the best lineups with one throw each";
        var cands = picked.Select(c => new Cand { Spec = c.Spec }).ToList();
        await Thrown(() => Evaluate(cands, s, target));
        Check();
        var confirmed = new List<(RefScreen.Candidate pre, Cand cand)>();
        for (int i = 0; i < picked.Count; i++)
        {
            bool hit = IsHit(cands[i].Res!, s, target, radius);
            if (hit) confirmed.Add((picked[i], cands[i]));
            else Log(FormattableString.Invariant($"  engine miss {cands[i].Miss:0.0} u (FastSim {picked[i].Miss:0.0} u): ") + D(cands[i]));
        }
        Found = confirmed.Count;
        Status.Tested += picked.Count; Status.Confirmed += confirmed.Count;
        Log($"{T} engine confirmed {confirmed.Count}/{picked.Count}");
        if (confirmed.Count == 0) return [];
        if (_shape is { Spots: { Count: > 0 } burn } molly && confirmed.Count > cfg.ToleranceCandidates) confirmed = await BySureFire(confirmed, burn, molly.Incendiary);

        Phase = "Measuring how exact you have to be";
        // at most 3 versions of one lineup (the ranking keeps the best of them), so others get measured too
        var top = new List<(RefScreen.Candidate pre, Cand cand)>();
        foreach (var c in Ranker.Spread(CornersFirst(confirmed, c => c.pre, c => c.pre.Spot.Feet, cfg.ToleranceCandidates / 3), c => c.pre.Spot.Feet))
        {
            if (top.Count >= cfg.ToleranceCandidates) break;
            if (top.Count(o => Ranker.SameLineup(o.pre.Spec, c.pre.Spec)) < 3) top.Add(c);
        }
        // a corner's best may need a crouch where standing does nearly as well: the simplest way is measured too, the ranking decides
        static float Simple(RefScreen.Candidate c) => Ranker.ComplexityScore(c.Spec.Tech, c.Crouch, c.Step is not null);
        foreach (var best in top.Where(c => c.pre.Spot.Kind == SpotKind.Corner).DistinctBy(c => c.pre.Spot.Feet).Take(cfg.ToleranceCandidates / 3).ToList())
            if (confirmed.Where(c => c.pre.Spot.Feet == best.pre.Spot.Feet && Simple(c.pre) > Simple(best.pre) && c.pre.Robust >= 0.25f && !top.Contains(c))
                    .OrderByDescending(c => Simple(c.pre)).ThenByDescending(c => c.pre.Score).Select(c => ((RefScreen.Candidate, Cand)?)c).FirstOrDefault() is { } simple) top.Add(simple);
        var results = await Thrown(() => Task.WhenAll(top.Select(c => Measure(c.cand, s, target, radius))));
        Check();
        for (int i = 0; i < results.Length; i++)
        {
            var (p, _) = top[i];
            var r = results[i];
            r.RefType = p.Ref.Kind;
            r.RefNote = p.Ref.Note;
            r.RefScore = p.Ref.Score;
            r.RefPoint = p.Ref.Point;
            r.LevelMark = p.Ref.LevelMark is { } lm ? (V)lm : null; r.UprightMark = p.Ref.UprightMark is { } um ? (V)um : null;
            r.TickMarks = p.Ref.TickMarks?.Select(t => (V)t).ToList(); r.TickNames = p.Ref.TickNames;
            r.RefL1A = p.Ref.L1A; r.RefL1B = p.Ref.L1B; r.RefL2A = p.Ref.L2A; r.RefL2B = p.Ref.L2B;
            r.SpotKind = p.Spot.Kind;
            r.SpotNote = p.Spot.Describe(p.Spec.Yaw);
            if (p.Step is { } step)
            {
                r.StepFrom = p.Spot.Feet; r.StepLeft = step.Left;
                (r.StepNote, r.StepPoint) = (step.Cue.Note, step.Cue.Point);
                if (step.Cue.A is { } sa && step.Cue.B is { } sb) { r.StepLineA = sa; r.StepLineB = sb; }
                else if (screen.EdgeLine(step, p.Spec.Pitch, p.Spec.Yaw) is { } line) { r.StepLineA = line.a; r.StepLineB = line.b; }
            }
            if (r.SpotFixed)
            {
                // the walls hold the player at one exact place: only the aim is left to get right
                r.PosScore = 100f;
                r.Precision = r.AimScore;
                r.Critical = r.SpotKind == SpotKind.Spawn ? "aim critical, you spawn on the spot" : "aim critical, the corner holds the position";
            }
            if (p.Spot.Mark is { } mark) { r.FloorPoint = mark; r.FloorQuality = p.Spot.MarkQuality; r.FloorLineA = p.Spot.MarkA is { } fa ? (V)fa : null; r.FloorLineB = p.Spot.MarkB is { } fb ? (V)fb : null; }
            var aimSpec = p.Spec;
            r.CrouchAim = p.Crouch;
            r.EyeLow = screen.Lowered(p.Spot.Feet);
            if (r.Tech.Moves()) r.ReleaseLow = p.Spec.Lowered;
            var eye = screen.AimEye(p);
            r.AimWindow = (await Task.Run(() => screen.Window(s.Nade, aimSpec, eye, q => IsHitAt(q, s, target, radius))))
                .Select(v => (V)v).ToList();
            if (model.MoveSpeed(r.Tech) > 0) r.RunStart = p.Start;
            var stand = p.Start;
            // after a side-step the view is what it was in the corner: the same direction from every place
            var aimPoint = p.Step is null ? p.Ref.Point : stand + MathUtil.Forward(p.Spec.Pitch, p.Spec.Yaw) * 1e5f;
            r.PosWindow = (await Task.Run(() => screen.PosWindow(s.Nade, aimSpec, stand, aimPoint, q => IsHitAt(q, s, target, radius), crouch: r.CrouchAim)))
                .Select(v => (V)v).ToList();
            r.EdgesTraced = true;
            if (p.Release is { } cue)
            {
                r.ReleaseNote = cue.Note; r.ReleaseMark = cue.Mark; r.ReleasePoint = cue.Point; r.ReleaseDist = cue.Dist;
                if (map.Bvh is { } solid)
                {
                    r.JumpMs = await Task.Run(() => screen.Room(new FastSim(solid) { FireStart = true }, s.Nade, aimSpec, stand, cue.Dist, q => IsHitAt(q, s, target, radius)).Ms);
                    float jump = Ranker.JumpScore(r.JumpMs.Value);
                    if (jump < r.Precision - 10f) r.Critical = $"the moment of the {(r.Tech.Jumps() ? "jump" : "throw")} is critical";
                    r.Precision = MathF.Min(r.Precision, jump);
                }
                if (cue.A is { } la && cue.B is { } lb) { r.ReleaseLineA = la; r.ReleaseLineB = lb; }
                else if (screen.EdgeLine(p.Start, p.Spec.Pitch, p.Spec.Yaw, cue) is { } line) { r.ReleaseLineA = line.a; r.ReleaseLineB = line.b; }
            }
        }
        await Task.Run(async () => (await timing).Apply(results, model));
        var ranked = Ranker.Rank(results, _weights);
        Log($"{T} done: {ranked.Count} lineups, {results.Count(r => r.ByLuck)} of {results.Length} measured could only land by luck (jump or release within {JumpRoom.Luck:0} ms)");
        return ranked;
    }

    /// <summary>The ranking weights of the running search: the settings' with the setup's importance.</summary>
    private UtilityFinderConfig _weights = null!;

    /// <summary>
    /// Best first, but the best lineup of every corner before the others: a corner is the easiest place to find again, and
    /// the list for the engine is short enough for a dozen aims from one long wall to crowd it out.
    /// </summary>
    /// <summary>
    /// Molotovs: a lineup counts as much as its fires burn the target: six real ones each, from throws a little different.
    /// The guess can't tell (over a roof on Cache, 2026-12-22: guessed near 100 %, 7 of 37 real ones did), and only a few lineups
    /// are measured further: without this, forgiving ones that rarely burn it crowd out the sure ones.
    /// </summary>
    private async Task<List<(RefScreen.Candidate pre, Cand cand)>> BySureFire(List<(RefScreen.Candidate pre, Cand cand)> all, IReadOnlyList<Vector3> spots, bool inc)
    {
        const int each = 6;
        Phase = "Lighting fires to find the surest lineups";
        float clock = ThrowModel.ClockStep(CounterStrikeSharp.API.Server.CurrentTime);
        var sure = await Thrown(() => Task.WhenAll(all.Select(async c =>
        {
            var launches = ThrowCheck.Launches(model, c.pre.Spec, c.pre.Release is null ? 0f : 4f, clock).ToList();
            var fires = await Task.WhenAll(Enumerable.Range(0, each).Select(i => launches[i * launches.Count / each]).Select(l => sim.RunFire(l.pos, l.vel, inc)));
            return (fires.Count(f => Fire.BurnsAll(f.Flames ?? [], spots, inc, map.Bvh is { } walls ? walls.LineOfSight : null)) + 0.5f) / (each + 1f);
        })));
        Check();
        Log($"{T} {each} fires each: {sure.Count(p => p > 0.75f)} of {all.Count} lineups nearly always burn the target, {sure.Count(p => p < 0.25f)} hardly ever");
        return all.Select((c, i) => (c.pre with { Score = c.pre.Score * sure[i] }, c.cand)).ToList();
    }

    private static List<T> CornersFirst<T, TKey>(IEnumerable<T> all, Func<T, RefScreen.Candidate> of, Func<T, TKey> per, int max)
    {
        var ordered = all.OrderByDescending(x => of(x).Score).ToList();
        var first = ordered.Where(x => of(x).Spot.Kind == SpotKind.Corner && of(x).Robust >= 0.25f).DistinctBy(per).Take(max).ToList();
        var taken = new HashSet<RefScreen.Candidate>(first.Select(of), ReferenceEqualityComparer.Instance);
        first.AddRange(ordered.Where(x => !taken.Contains(of(x))));
        return first;
    }

    private void Check()
    {
        if (_cancel) throw new OperationCanceledException();
    }

    public float DefaultRadius(NadeType n) => n switch
    {
        NadeType.Smoke => cfg.RadiusSmoke,
        NadeType.HE => cfg.RadiusHE,
        NadeType.Molly => cfg.RadiusMolly,
        _ => cfg.RadiusFlash,
    };

    // ---------------------------------------------------------------- spots

    /// <summary>The spawns of the running map, to know which parts of it players get to (none outside the game).</summary>
    public Func<IReadOnlyList<Vector3>>? Spawns { get; set; }

    private Reach? _reach;
    /// <summary>Known places the next pass tries side-steps from, whichever spots it searches. Each is used once.</summary>
    private List<Spot> _corners = [];
    private static List<Spot> StepCorners(List<Spot> spots) => Spread(spots.Where(x => x.Kind is SpotKind.Corner or SpotKind.Spawn).ToList(), 24);

    private async Task<Reach?> BuildReach(SearchSetup s)
    {
        if (map.PlayerBvh is not { } solid || map.Nav is not { } nav) return null;
        var near = Starts(s);
        if (near.Count == 0) return null;
        var spawns = Spawns?.Invoke() ?? []; // before leaving the game thread
        var reach = await Task.Run(() => new Reach(solid, Reach.Starts(nav, spawns), near));
        Log($"{T} players get to {reach.Count} places in and around the throw areas");
        return reach.Count > 0 ? reach : null; // no walkable data there: search everything rather than nothing
    }

    private static string NoSpots(SearchSetup s) => s.HasPlaces
        ? "No place in the throw areas where a player can get to and stand."
        : "No throw spots: choose a spawn or draw a closed throw area.";

    public List<Vector3> SampleSpots(SearchSetup s)
    {
        var spots = new List<Vector3>();
        float step = MathF.Max(8f, cfg.GridStep);
        foreach (var area in s.ClosedAreas)
        {
            var corners = area.Corners.Select(c => c.V3()).ToList();
            var poly = corners.Select(c => new Vector2(c.X, c.Y)).ToList();
            float minX = poly.Min(p => p.X), maxX = poly.Max(p => p.X);
            float minY = poly.Min(p => p.Y), maxY = poly.Max(p => p.Y);
            float topZ = corners.Max(c => c.Z);

            for (float x = minX + step / 2; x < maxX; x += step)
            for (float y = minY + step / 2; y < maxY; y += step)
            {
                if (!MathUtil.PointInPolygon(new Vector2(x, y), poly)) continue;
                if (FloorAt(x, y, topZ, corners) is { } z && (map.PlayerBvh is null || SpotFinder.Fits(map.PlayerBvh, new Vector3(x, y, z))))
                    spots.Add(new Vector3(x, y, z));
            }

            // Corners pulled 16 units inward: likely spots against walls, easy to find again.
            var centroid = new Vector3(corners.Average(c => c.X), corners.Average(c => c.Y), corners.Average(c => c.Z));
            foreach (var c in corners)
            {
                var dir = centroid - c;
                dir.Z = 0;
                if (dir.LengthSquared() < 1) continue;
                var p = c + Vector3.Normalize(dir) * 16.5f;
                if (FloorAt(p.X, p.Y, topZ, corners) is { } z) spots.Add(new Vector3(p.X, p.Y, z));
            }
        }

        if (_reach is { } reach) spots.RemoveAll(p => !reach.CanStand(p));
        if (spots.Count > cfg.MaxPositions)
        {
            double stride = (double)spots.Count / cfg.MaxPositions;
            spots = Enumerable.Range(0, cfg.MaxPositions).Select(i => spots[(int)(i * stride)]).ToList();
        }
        spots.InsertRange(0, s.Spawns.Select(p => p.At.V3()));
        return spots;
    }

    /// <summary>Floor height: collision trace when available, else inverse-distance weighting of the corners.</summary>
    private float? FloorAt(float x, float y, float topZ, List<Vector3> corners)
    {
        if (map.PlayerBvh is { } bvh)
            return bvh.FloorBelow(new Vector3(x, y, topZ + 72f), 400f) is { } f ? SpotFinder.StandZ(bvh, new Vector3(x, y, f)) ?? f : null;
        double wsum = 0, zsum = 0;
        foreach (var c in corners)
        {
            double d = Math.Max(1, Math.Sqrt((c.X - x) * (c.X - x) + (c.Y - y) * (c.Y - y)));
            wsum += 1 / d;
            zsum += c.Z / d;
        }
        return (float)(zsum / wsum);
    }

    // ---------------------------------------------------------------- aiming

    /// <summary>Pitches whose no-bounce arc passes through the target (usually a low and a high one).</summary>
    public IEnumerable<(float pitch, float yaw)> BallisticAims(ThrowSpec spec, Vector3 target)
    {
        var flat = target - spec.Feet;
        float yaw = MathF.Atan2(flat.Y, flat.X) / MathUtil.Deg;
        float? prevErr = null;
        float prevPitch = 0;
        for (float pitch = -89f; pitch <= 89f; pitch += 1f)
        {
            var (p0, v0) = model.Launch(spec.WithAngles(pitch, yaw));
            float d = MathUtil.Horizontal(target - p0);
            float vh = MathUtil.Horizontal(v0);
            if (vh < 1f) { prevErr = null; continue; }
            float t = d / vh;
            if (t > 6f) { prevErr = null; continue; }
            float z = p0.Z + v0.Z * t - 0.5f * Gravity * t * t;
            float err = z - target.Z;
            if (prevErr is { } pe && MathF.Sign(pe) != MathF.Sign(err))
            {
                float root = prevPitch + (pitch - prevPitch) * pe / (pe - err);
                yield return (root, yaw);
            }
            prevErr = err;
            prevPitch = pitch;
        }
    }

    // ---------------------------------------------------------------- simulation helpers

    private async Task<int> Evaluate(List<Cand> cands, SearchSetup s, Vector3 target)
    {
        var tasks = cands.Select(c => sim.Run(s.Nade, model, c.Spec)).ToList();
        var res = await Task.WhenAll(tasks);
        for (int i = 0; i < cands.Count; i++)
        {
            cands[i].Res = res[i];
            cands[i].Miss = res[i].Detonated ? _shape!.Miss(res[i].Position) : float.MaxValue;
        }
        return cands.Count;
    }

    private ThrowSpec? Running(Vector3 start, Technique tech, Click click, float pitch, float yaw, float run)
        => map.PlayerBvh is { } solid ? RefScreen.From(solid, model, start, tech, click, pitch, yaw, run, _ => 0f)
            : model.Release(tech, run) is var (v, along) ? new ThrowSpec(start + MathUtil.Forward(0, yaw) * along, pitch, yaw, tech, click) { Speed = v } : null;

    /// <summary>The same throw with another aim. One with a run-up still starts where it did, and runs where the player looks now.</summary>
    private Cand? Turned(Cand c, float pitch, float yaw)
        => c.Start is not { } start ? new Cand { Spec = c.Spec.WithAngles(pitch, yaw) }
            : Running(start, c.Spec.Tech, c.Spec.Click, pitch, yaw, c.Run) is { } spec ? new Cand { Spec = spec, Start = start, Run = c.Run } : null;

    private async Task<Cand> Refine(Cand seed, SearchSetup s, Vector3 target)
    {
        var best = seed;
        foreach (float step in new[] { 1.0f, 0.5f, 0.25f, 0.1f, 0.05f, 0.02f })
        {
            for (int iter = 0; iter < 3; iter++)
            {
                if (_cancel) return best;
                var spec = best.Spec;
                var around = new[] { (step, 0f), (-step, 0f), (0f, step), (0f, -step) }.Select(d => Turned(best, spec.Pitch + d.Item1, spec.Yaw + d.Item2)).OfType<Cand>().ToList();
                if (around.Count == 0) break;
                await Evaluate(around, s, target);
                var better = around.MinBy(c => c.Miss)!;
                if (better.Miss < best.Miss - 0.01f) best = better;
                else break;
            }
            if (best.Miss < 2f) break;
        }
        return best;
    }

    public bool IsHit(SimResult r, SearchSetup s, Vector3 target, float radius) =>
        r.Detonated && IsHitAt(r.Position, s, target, radius);

    public bool IsHitAt(Vector3 pos, SearchSetup s, Vector3 target, float radius)
    {
        if (s.Nade == NadeType.Flash && !_anywhere && cfg.FlashHitMode == FlashHitMode.Effect && s.FlashViews.Count > 0)
            return FlashesAll(pos, s);
        return _shape!.Contains(pos);
    }

    private Func<Vector3, Vector3, bool>? Sees => map.SightBvh is { } bvh ? bvh.LineOfSight : null;

    /// <summary>
    /// Every viewpoint gets at least FlashMinWhite seconds of fully white screen, or about as much as the flash point itself
    /// gives it when that is less (far away, off to the side, hidden).
    /// </summary>
    public bool FlashesAll(Vector3 pop, SearchSetup s)
    {
        var sees = Sees;
        var wanted = s.FlashViews.Select(v => FlashBlind.For(v, s.Target!.Value.V3(), sees).Total).ToList();
        if (wanted.All(w => w <= 0)) return false;
        for (int i = 0; i < s.FlashViews.Count; i++)
        {
            float need = MathF.Min(FlashBlind.FadeSeconds + cfg.FlashMinWhite, wanted[i] - 0.25f);
            if (need > 0 && FlashBlind.For(s.FlashViews[i], pop, sees).Total < need) return false;
        }
        return true;
    }

    /// <summary>How long a flash result blinds each viewpoint, against what the flash point itself would do.</summary>
    private void AddBlinds(LineupResult r, SearchSetup s)
    {
        if (s.Nade != NadeType.Flash || s.FlashViews.Count == 0) return;
        var sees = Sees;
        var got = s.FlashViews.Select(v => FlashBlind.For(v, r.Detonation.V3(), sees)).ToList();
        var wanted = s.FlashViews.Select(v => FlashBlind.For(v, s.Target!.Value.V3(), sees).Worth).ToList();
        r.Blinds = got.Select(b => b.Total).ToList();
        float all = wanted.Sum();
        if (all > 0) r.FlashScore = 100f * got.Select((b, i) => MathF.Min(b.Worth, wanted[i])).Sum() / all;
    }

    // ---------------------------------------------------------------- tolerance

    private static readonly float[] AimRadii = [0.05f, 0.1f, 0.15f, 0.25f, 0.35f, 0.5f, 0.75f, 1.0f, 1.5f, 2.0f];
    private static readonly float[] PosOffsets = [1f, 2f, 4f, 8f, 16f];

    private async Task<LineupResult> Measure(Cand c, SearchSetup s, Vector3 target, float radius)
    {
        var spec = c.Spec;

        // Aim: rings of 8 directions around the nominal angles.
        var aimSpecs = new List<(int ring, ThrowSpec spec)>();
        for (int i = 0; i < AimRadii.Length; i++)
            for (int k = 0; k < 8; k++)
            {
                float a = k * MathF.Tau / 8;
                aimSpecs.Add((i, spec.WithAngles(spec.Pitch + AimRadii[i] * MathF.Sin(a), spec.Yaw + AimRadii[i] * MathF.Cos(a))));
            }

        // Position: 8 directions, increasing offsets. Directions into a wall are "anchored" (can't drift that way).
        var dirs = Enumerable.Range(0, 8).Select(k =>
        {
            float a = k * MathF.Tau / 8;
            return new Vector3(MathF.Cos(a), MathF.Sin(a), 0);
        }).ToList();
        var anchored = dirs.Select(d => IsAnchored(spec.Feet, d)).ToArray();
        var posSpecs = new List<(int dir, int step, ThrowSpec spec)>();
        for (int k = 0; k < 8; k++)
        {
            if (anchored[k]) continue;
            for (int j = 0; j < PosOffsets.Length; j++)
                posSpecs.Add((k, j, spec.WithFeet(spec.Feet + dirs[k] * PosOffsets[j])));
        }

        float aimTol = 0, posTol = cfg.PosTolCeil;
        if (map.Bvh is { } bvh)
        {
            // Walk the rings in FastSim (cheap), then throw only the measured edge in the engine; step back until the
            // engine agrees. About 16 engine throws per lineup instead of 120.
            var fs = new FastSim(bvh);
            bool FastHit(ThrowSpec sp)
            {
                var (p0, v0) = model.Launch(sp);
                var r = fs.Run(s.Nade, p0, v0);
                return r.Detonated && IsHitAt(r.Position, s, target, radius);
            }
            int aimRing = -1;
            var posStep = new int[8];
            await Task.Run(() =>
            {
                for (int i = 0; i < AimRadii.Length; i++)
                {
                    if (!aimSpecs.Where(x => x.ring == i).All(x => FastHit(x.spec))) break;
                    aimRing = i;
                }
                for (int k = 0; k < 8; k++)
                {
                    posStep[k] = -1;
                    if (anchored[k]) continue;
                    for (int j = 0; j < PosOffsets.Length; j++)
                    {
                        if (!FastHit(posSpecs.First(x => x.dir == k && x.step == j).spec)) break;
                        posStep[k] = j;
                    }
                }
            });
            for (int round = 0; round < 4; round++)
            {
                var checks = new List<(int kind, int idx, ThrowSpec spec)>();
                if (aimRing >= 0) checks.AddRange(aimSpecs.Where(x => x.ring == aimRing).Select(x => (0, 0, x.spec)));
                for (int k = 0; k < 8; k++)
                    if (posStep[k] >= 0) checks.Add((1, k, posSpecs.First(x => x.dir == k && x.step == posStep[k]).spec));
                if (checks.Count == 0) break;
                var res = await Task.WhenAll(checks.Select(x => sim.Run(s.Nade, model, x.spec)));
                bool aimFail = false, ok = true;
                for (int i = 0; i < checks.Count; i++)
                {
                    if (IsHit(res[i], s, target, radius)) continue;
                    ok = false;
                    if (checks[i].kind == 0) aimFail = true;
                    else posStep[checks[i].idx] -= 1;
                }
                if (aimFail) aimRing -= 1;
                if (ok) break;
            }
            aimTol = aimRing >= 0 ? AimRadii[aimRing] : 0;
            for (int k = 0; k < 8; k++)
                if (!anchored[k]) posTol = MathF.Min(posTol, posStep[k] >= 0 ? PosOffsets[posStep[k]] : 0);
        }
        else
        {
            var aimTasks = aimSpecs.Select(x => sim.Run(s.Nade, model, x.spec)).ToList();
            var posTasks = posSpecs.Select(x => sim.Run(s.Nade, model, x.spec)).ToList();
            var aimRes = await Task.WhenAll(aimTasks);
            var posRes = await Task.WhenAll(posTasks);
            for (int i = 0; i < AimRadii.Length; i++)
            {
                bool all = true;
                for (int k = 0; k < 8; k++) all &= IsHit(aimRes[i * 8 + k], s, target, radius);
                if (!all) break;
                aimTol = AimRadii[i];
            }
            for (int k = 0; k < 8; k++)
            {
                if (anchored[k]) continue;
                float tolDir = 0;
                for (int j = 0; j < PosOffsets.Length; j++)
                {
                    int idx = posSpecs.FindIndex(x => x.dir == k && x.step == j);
                    if (!IsHit(posRes[idx], s, target, radius)) break;
                    tolDir = PosOffsets[j];
                }
                posTol = MathF.Min(posTol, tolDir);
            }
        }

        var r = new LineupResult
        {
            Feet = spec.Feet, Pitch = spec.Pitch, Yaw = spec.Yaw, Tech = spec.Tech, Click = spec.Click, MoveSpeed = spec.Speed,
            Detonation = c.Res!.Position, Flight = c.Res.Flight, MissDistance = c.Miss,
            AimTol = aimTol, PosTol = posTol, AnchoredSides = anchored.Count(a => a), CrouchAim = spec.Tech.Crouched(),
        };
        if (c.Start is { } start) { r.RunStart = start; r.ReleaseDist = c.Run; }
        AddBlinds(r, s);
        r.AimScore = Ranker.LogScore(aimTol, cfg.AimTolFloor, cfg.AimTolCeil);
        r.PosScore = r.AnchoredSides >= 8 ? 100f : Ranker.LogScore(posTol, cfg.PosTolFloor, cfg.PosTolCeil);
        r.Precision = MathF.Min(r.AimScore, r.PosScore);
        r.Critical = MathF.Abs(r.AimScore - r.PosScore) < 10 ? "aim and position equally"
            : r.AimScore < r.PosScore ? "aim critical, position forgiving" : "position critical, aim forgiving";
        if (r.AnchoredSides > 0) r.Critical += r.AnchoredSides >= 3 ? " · corner-anchored" : " · wall-anchored";
        return r;
    }

    /// <summary>A wall within the player's half-width (16 u) + 1 u in this direction, at knee and chest height.</summary>
    private bool IsAnchored(Vector3 feet, Vector3 dir)
    {
        if (map.PlayerBvh is not { } bvh) return false;
        foreach (float h in new[] { 20f, 48f })
            if (bvh.Raycast(feet + new Vector3(0, 0, h), dir, 17f) is not null) return true;
        return false;
    }
}
