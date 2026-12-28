using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Sim;
using UtilityFinder.Util;

namespace UtilityFinder.Search;

/// <summary>
/// The fast half of the reference search, in FastSim (managed physics, all bounces) on worker threads; the engine
/// confirms the best afterwards. From every spot:
///  1. throw at every geometry aim reference (corners, crossings, extended edges) with every technique and click;
///  2. aim scan: throw a coarse grid of aims, refine the ones that come down near the target into exact hits, and give
///     each the surface under the crosshair as its aim point (a texture detail the player picks there).
/// Every hit is re-thrown with the aim a little off to measure how forgiving it is.
/// </summary>
public sealed class RefScreen(Bvh bvh, MapFeatures features, ThrowModel model, UtilityFinderConfig cfg, Bvh? playerBvh = null, Bvh? sightBvh = null,
    DetailFinder? details = null)
{
    // bvh: what grenades hit; player: where players can stand and run; sight: what the eye sees
    private readonly Bvh _player = playerBvh ?? bvh;
    private readonly Bvh _sight = sightBvh ?? bvh;

    public sealed record Candidate(Spot Spot, AimRef Ref, ThrowSpec Spec, float Miss, float Robust, float Score, Cue? Release = null)
    {
        /// <summary>The aim point is the one seen crouching: line up crouched, stand up, throw.</summary>
        public bool Crouch { get; init; }
        /// <summary>From the spot a step to the side first, with the view fixed: the throw (or its run-up) starts there.</summary>
        public SideStep? Step { get; init; }
        public Vector3 Start => Step?.Start ?? Spot.Feet;
    }

    /// <summary>
    /// One key held from a corner (or a spawn), the mouse untouched, until the crosshair crosses an edge. The corner fixes
    /// the line the player moves on, the edge fixes where they stop: so a place in the open can be found again exactly.
    /// </summary>
    /// <param name="Left">How far to the left (A); negative: to the right (D).</param>
    /// <param name="Start">Where the player stops.</param>
    public sealed record SideStep(float Left, Vector3 Start, Cue Cue);

    private static float EyeOf(bool crouch) => crouch ? ThrowModel.CrouchEyeHeight : ThrowModel.StandEyeHeight;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<Vector3, float> _lowered = new();
    /// <summary>How far the game lowers the eye of a player standing here.</summary>
    public float Lowered(Vector3 feet) => _lowered.GetOrAdd(feet, f => Camera.Lowered(_player, f));
    /// <summary>The eye of a player standing (or crouching) here: what they aim with.</summary>
    private Vector3 EyeAt(Vector3 feet, bool crouch) => feet + new Vector3(0, 0, EyeOf(crouch) - Lowered(feet));
    public Vector3 AimEye(Candidate c) => EyeAt(c.Spot.Feet, c.Crouch);
    /// <summary>The eye at the start of a run-up, at the height it has in the middle of the run.</summary>
    private Vector3 RunEye(Vector3 feet, Vector3 fwd)
    {
        var on = feet + fwd * 48f;
        return feet + new Vector3(0, 0, model.EyeHeight - (SpotFinder.StandZ(_player, on) is { } z ? Lowered(on with { Z = z }) : 0f));
    }

    /// <summary>Points spread over a target line or area; landings near any of them are followed (default: just the target).</summary>
    public IReadOnlyList<Vector3>? Goals { get; init; }
    /// <summary>Throws known to come close, by spot (from <see cref="Pops"/>): followed as well, and with SeedsOnly nothing else.</summary>
    public IReadOnlyDictionary<Vector3, List<Pop>>? Seeds { get; init; }
    public bool SeedsOnly { get; init; }
    /// <summary>Is a place inside the drawn throw areas? Spots moved along a wall must stay in them.</summary>
    public Func<Vector3, bool>? Inside { get; init; }

    private float Miss(Vector3 pos, Vector3 target)
    {
        if (Goals is null) return Vector3.Distance(pos, target);
        float d = float.MaxValue;
        foreach (var g in Goals) d = MathF.Min(d, Vector3.Distance(pos, g));
        return d;
    }

    /// <summary>
    /// When to let go of a moving throw: the player lines up on the spot, moves straight without touching the mouse,
    /// and throws the moment the crosshair crosses an edge (Dist: how far they have moved by then).
    /// </summary>
    /// <param name="A">Texture lines: the two ends of the line to draw (edges of the map are traced by EdgeLine).</param>
    public sealed record Cue(float Dist, Vector3 Point, string Note, Vector3? A = null, Vector3? B = null)
    {
        /// <summary>The mark of the full-screen crosshair that crosses the edge; null: the middle of the crosshair.</summary>
        public (bool Level, int N)? Tick { get; init; }
        /// <summary>A corner that the horizontal line of the full-screen crosshair reaches, this many degrees to the right of the middle.</summary>
        public float? OnLevel { get; init; }
        /// <summary>Watched on the full-screen crosshair, not at its middle.</summary>
        public bool Big => Tick is not null || OnLevel is not null;
        public string Mark => OnLevel is not null ? BigCrosshair.LevelLine : Tick is { } t ? BigCrosshair.Name(t.Level, t.N) : "";
        /// <summary>Where what crosses the edge points, for an aim.</summary>
        public (float pitch, float yaw) Look(float pitch, float yaw)
            => OnLevel is { } deg ? MathUtil.Angles(new BigCrosshair.View(pitch, yaw).Along(true, deg)) : Tick is { } t ? MathUtil.Angles(new BigCrosshair.View(pitch, yaw).Along(t.Level, t.N * BigCrosshair.Tick)) : (pitch, yaw);
    }

    /// <summary>Aim scan: starting points followed per spot, technique and click, for flat arcs and for high ones (aimed up more than 35°).</summary>
    private const int SeedsPerArc = 10;
    private const float HighArc = -35f;
    /// <summary>Fine look: throws that pass this close to the target (coarse grid, then 0.5° grid), so many per flat and high arcs.</summary>
    private const float PassCoarse = 130f, PassFine = 48f, PassHull = 12f;
    private const int FinePerArc = 8;
    public const float MinRunUp = 2f, MaxRunUp = 220f, TextureCueMax = 48f;
    private const float LongRunUp = 170f;
    /// <summary>Side-steps: at least this far (less is a nudge), at most this far; so many corners, and throws followed from each, per technique and click.</summary>
    private const float MinStep = 8f, MaxStep = 260f;
    private const int StepCorners = 24, StepSeeds = 80, StepKept = 24, StepPlacesMax = 64;
    private static readonly float[] StepRunUps = [40f, 75f];
    /// <summary>Spawns are few and the run from them may be as long as it takes: more run-ups are tried.</summary>
    private static readonly float[] SpawnRunUps = [10f, 24f, 48f, 100f, 150f, 200f];

    /// <summary>Corners and spawns from where a step to the side is tried, towards the throws that land from the searched spots.</summary>
    public IReadOnlyList<Spot> StepFrom { get; init; } = [];
    /// <summary>A throw that lands, from whatever place, with or without anything to line it up with.</summary>
    private sealed record Raw(Vector3 Start, Technique Tech, Click Click, float Pitch, float Yaw, float Run);
    private readonly System.Collections.Concurrent.ConcurrentBag<Raw> _raw = [];
    private long _stepHits;
    /// <summary>For the developer tools: the throws that land, without anything to line them up with.</summary>
    public IEnumerable<string> Known => _raw.Select(r => FormattableString.Invariant($"{r.Tech} {r.Click} from ({r.Start.X:0} {r.Start.Y:0}) run {r.Run:0} aim {r.Pitch:0.00} {r.Yaw:0.00}"));
    public int Places { get; private set; }
    /// <summary>For the developer tools: what becomes of every side-step tried.</summary>
    public Action<string>? Trace { get; init; }
    public long StepHits => Interlocked.Read(ref _stepHits);

    private long _thrown, _refs, _scanHits;
    public long Thrown => Interlocked.Read(ref _thrown);
    public long References => Interlocked.Read(ref _refs);
    public long ScanHits => Interlocked.Read(ref _scanHits);

    private static readonly Click[] Clicks = [Click.Left, Click.Both, Click.Right];

    /// <summary>
    /// Where flashes thrown from these spots pop: a coarse look all around (many only get there off the wall behind the
    /// player), every technique and click. Tells
    /// in seconds what can't be reached, and what can instead.
    /// </summary>
    public List<Pop> Pops(IReadOnlyList<Spot> spots, NadeType nade, Vector3 towards, float step, Func<bool> cancelled)
    {
        var all = new System.Collections.Concurrent.ConcurrentBag<List<Pop>>();
        Parallel.For(0, spots.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount - 2) }, i =>
        {
            if (cancelled()) return;
            var prio = Thread.CurrentThread.Priority;
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            try
            {
                var sp = spots[i];
                var sim = new FastSim(bvh) { FireStart = true, Hull = 0 };
                var flat = towards - sp.Feet;
                float bearing = MathF.Atan2(flat.Y, flat.X) / MathUtil.Deg;
                var mine = new List<Pop>();
                long thrown = 0;
                foreach (var tech in cfg.ActiveTechniques)
                {
                    if (tech.Jumps() && model.MoveSpeed(tech) <= 0 && !SpotFinder.JumpClear(_player, sp.Feet, default, tech.Crouched())) continue;
                    for (float dy = -180f; dy < 179.9f; dy += step / MathF.Cos(30f * MathUtil.Deg))
                        for (float p = -85f; p <= 15f; p += step)
                            foreach (var click in Clicks)
                            {
                                if (Spec(sp, tech, click, p, MathUtil.NormalizeYaw(bearing + dy)) is not { } spec) break;
                                var (p0, v0) = model.Launch(spec);
                                thrown++;
                                var r = sim.Run(nade, p0, v0);
                                if (r.Detonated) mine.Add(new Pop(r.Position, i, tech, click, p, MathUtil.NormalizeYaw(bearing + dy)));
                            }
                }
                Interlocked.Add(ref _thrown, thrown);
                all.Add(mine);
            }
            finally { Thread.CurrentThread.Priority = prio; }
        });
        return all.SelectMany(l => l).ToList();
    }

    public List<Candidate> Run(IReadOnlyList<Spot> spots, NadeType nade, Vector3 target, Func<Vector3, bool> hit, float radius,
        Func<bool> cancelled, Action<int, int>? progress = null)
    {
        var bag = new System.Collections.Concurrent.ConcurrentBag<Candidate>();
        var allTechs = cfg.ActiveTechniques;
        int done = 0;
        float prescreen = MathF.Max(MathF.Min(radius * 4f, radius + 240f), 96f);
        bool Hit(FastSim.Result r) => r.Detonated && hit(r.Position);
        IReadOnlyList<Vector3> goals = Goals ?? [target];
        // more goals, more throws that pass close to one of them: with a fixed number the good ones are crowded out
        int finePerArc = goals.Count > 1 ? FinePerArc * 5 : FinePerArc;
        float spread = goals.Max(g => Vector3.Distance(g, target)); // the early stop measures from the middle
        static Vector2 Flat(Vector3 v) => new(v.X, v.Y);
        Vector3 Nearest(Vector3 pos) => goals.MinBy(g => Vector2.DistanceSquared(Flat(g), Flat(pos)));

        Parallel.ForEach(spots, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount - 2) }, spot =>
        {
            if (cancelled()) return;
            // Worker threads yield to the game (client and server share this PC).
            var prio = Thread.CurrentThread.Priority;
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            try { Screen(spot); }
            finally { Thread.CurrentThread.Priority = prio; }
        });
        if (cfg.SideSteps && StepFrom.Count > 0 && !SeedsOnly)
        {
            var places = StepPlaces();
            Places = places.Count;
            Parallel.ForEach(places, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount - 2) }, place =>
            {
                if (cancelled()) return;
                var prio = Thread.CurrentThread.Priority;
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                try { Screen(place, StepRunUps); }
                finally { Thread.CurrentThread.Priority = prio; }
            });
            Parallel.ForEach(StepFrom.Take(StepCorners), new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount - 2) }, corner =>
            {
                if (cancelled()) return;
                var prio = Thread.CurrentThread.Priority;
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                try { StepAside(corner); }
                finally { Thread.CurrentThread.Priority = prio; }
            });
        }
        return bag.ToList();

        // Places a step away from the corners, for the short run-ups the spots themselves are not searched with.
        List<Spot> StepPlaces()
        {
            float bearing(Vector3 from) => MathUtil.Angles(target - from).yaw;
            var corners = StepFrom.Take(StepCorners).ToList();
            float every = MathF.Max(24f, 2 * 252f * corners.Count / StepPlacesMax);
            var places = new List<Spot>();
            foreach (var c in corners)
                foreach (int side in (ReadOnlySpan<int>)[1, -1])
                    for (float left = every; left <= MaxStep; left += every)
                    {
                        if (Stepped(c, bearing(c.Feet), side * left) is not { } at || !SpotFinder.Fits(_player, at.Feet) || !RunPath.Walk(_player, c.Feet, at.Feet)) break;
                        if (Inside?.Invoke(at.Feet) != false && !places.Any(p => Vector3.Distance(p.Feet, at.Feet) < 12f)) places.Add(new Spot(at.Feet, SpotKind.Free));
                    }
            return places;
        }

        // From a corner one step left or right with the aim fixed, then throw or run: for every aim near one that is known to land
        // from about there, the edges the crosshair crosses on the way say where the step can end, and the edges crossed after that
        // where to let go. Each of those is thrown.
        void StepAside(Spot corner)
        {
            var hull = new FastSim(bvh) { FireStart = true };
            long thrown = 0, edges = 0;
            var mine = new List<Candidate>();
            var known = new List<(float left, float run, float change, Raw raw)>();
            foreach (var r in _raw)
            {
                // what counts is where the grenade leaves the hand: the corner needs another step and another run-up to get there
                bool moves = model.MoveSpeed(r.Tech) > 0;
                var fwd = MathUtil.Forward(0, r.Yaw);
                var to = r.Start + fwd * r.Run - corner.Feet;
                if (MathF.Abs(to.Z) > 48f) continue;
                float left = -fwd.Y * to.X + fwd.X * to.Y, run = fwd.X * to.X + fwd.Y * to.Y;
                if (MathF.Abs(left) > MaxStep || (moves ? run is < -16f or > MaxRunUp : MathF.Abs(run) > 32f)) continue;
                known.Add((left, MathF.Max(run, 0), MathF.Abs(run - r.Run), r));
            }
            const float cell = 0.5f;
            var aims = new Dictionary<(int p, int y), List<(float left, float run, Raw raw)>>();
            var kept = new List<(float left, float run, float change, Raw raw)>();
            foreach (var k in known.OrderBy(k => k.change))
            {
                if (kept.Count >= StepSeeds) break;
                if (kept.Any(u => u.raw.Tech == k.raw.Tech && u.raw.Click == k.raw.Click && MathF.Abs(u.left - k.left) < 16f && MathF.Abs(u.run - k.run) < 16f
                        && MathF.Abs(u.raw.Pitch - k.raw.Pitch) < 1f && MathF.Abs(MathUtil.NormalizeYaw(u.raw.Yaw - k.raw.Yaw)) < 1f)) continue;
                kept.Add(k);
                // another run-up needs another pitch: between two that are known lie those for the run-ups between
                int up = model.MoveSpeed(k.raw.Tech) > 0 ? 8 : 2;
                for (int i = -up; i <= up; i++)
                    for (int j = -2; j <= 2; j++)
                    {
                        var at = ((int)MathF.Round(k.raw.Pitch / cell) + i, (int)MathF.Round(k.raw.Yaw / cell) + j);
                        (aims.TryGetValue(at, out var list) ? list : aims[at] = []).Add((k.left, k.run, k.raw));
                    }
            }
            const float near = 32f;
            foreach (var ((ip, iy), list) in aims)
            {
                if (cancelled()) return;
                float p = ip * cell, y = MathUtil.NormalizeYaw(iy * cell);
                // straight on from the corner or the spawn, without a step
                if (list.Any(k => MathF.Abs(k.left) < near && model.MoveSpeed(k.raw.Tech) > 0))
                    foreach (var cue in ReleaseCues(corner.Feet, p, y, objects: true))
                        foreach (var group in list.Where(k => MathF.Abs(k.left) < near && MathF.Abs(k.run - cue.Dist) < 40f && model.MoveSpeed(k.raw.Tech) > 0).GroupBy(k => (k.raw.Tech, k.raw.Click)))
                            Throw(null, group.Key, cue);
                foreach (int side in (ReadOnlySpan<int>)[1, -1])
                {
                    var here = list.Where(k => k.left * side > -near).ToList();
                    if (here.Count == 0) continue;
                    float lo = MathF.Max(MinStep, here.Min(k => k.left * side) - near), hi = MathF.Min(MaxStep, here.Max(k => k.left * side) + near);
                    if (hi - lo < 2f) continue;
                    foreach (var step in Steps(corner, p, y, side * (lo + hi) / 2, (hi - lo) / 2))
                    {
                        List<Cue>? cues = null;
                        edges++;
                        foreach (var group in here.Where(k => MathF.Abs(k.left - step.Left) < near).GroupBy(k => (k.raw.Tech, k.raw.Click)))
                        {
                            if (model.MoveSpeed(group.Key.Tech) <= 0) { Throw(step, group.Key, null); continue; }
                            foreach (var cue in cues ??= ReleaseCues(step.Start, p, y, objects: true))
                                if (group.Any(k => MathF.Abs(k.run - cue.Dist) < 40f)) Throw(step, group.Key, cue);
                        }
                    }
                }

                void Throw(SideStep? step, (Technique Tech, Click Click) how, Cue? cue)
                {
                    if (!Lands(step, cue, out var r, out _)) return;
                    // the ground may slope: look at the edge again from the height the eye really has there
                    var exact = step is null ? null : Stepping(corner, p, y, step.Left, 6f);
                    if (step is not null && exact is null || !Lands(exact, cue, out r, out var spec)) return;
                    if (exact is not null && (!RunPath.Walk(_player, corner.Feet, exact.Start) || NoLine(exact, p, y)) || SurfaceRef(EyeAt(corner.Feet, false), p, y, sky: details is not null) is not { } aim) return;
                    if (cue is not null && NoLine(exact?.Start ?? corner.Feet, p, y, cue)) return;
                    float robust = Robustness(hull, nade, spec, hit, exact?.Start ?? corner.Feet, cue, exact);
                    thrown += 32;
                    mine.Add(Scored(corner, aim, spec, Miss(r.Position, target), robust, cue, false, exact));

                    bool Lands(SideStep? s, Cue? c, out FastSim.Result res, out ThrowSpec made)
                    {
                        (res, made) = (default, default!);
                        if (Spec(s is null ? corner : corner with { Feet = s.Start }, how.Tech, how.Click, p, y, c?.Dist) is not { } spec) return false;
                        var (p0, v0) = model.Launch(made = spec);
                        thrown++;
                        res = hull.Run(nade, p0, v0);
                        return Hit(res);
                    }
                }
            }
            var keptHits = new List<Candidate>();
            // neighbouring aims on the same two edges are one lineup: the most forgiving of them
            foreach (var c in mine.OrderByDescending(c => c.Score))
                if (!keptHits.Any(o => o.Spec.Tech == c.Spec.Tech && o.Spec.Click == c.Spec.Click && MathF.Abs((o.Step?.Left ?? 0) - (c.Step?.Left ?? 0)) < 12f && MathF.Abs((o.Release?.Dist ?? 0) - (c.Release?.Dist ?? 0)) < 12f
                        && MathF.Abs(o.Spec.Pitch - c.Spec.Pitch) < 1.1f && MathF.Abs(MathUtil.NormalizeYaw(o.Spec.Yaw - c.Spec.Yaw)) < 1.1f)) keptHits.Add(c);
            Trace?.Invoke($"({corner.Feet.X:0} {corner.Feet.Y:0}): {known.Count} known throws near, {kept.Count} followed, {aims.Count} aims, {edges} ends of a step, {thrown} thrown, {mine.Count} land, {keptHits.Count} kept");
            foreach (var c in keptHits.Take(StepKept)) bag.Add(c);
            Interlocked.Add(ref _stepHits, Math.Min(StepKept, keptHits.Count));
            Interlocked.Add(ref _thrown, thrown);
        }

        // runUps: only which aims land from here with these run-ups, for a side-step to this place
        void Screen(Spot spot, float[]? runUps = null)
        {
            var point = new FastSim(bvh) { FireStart = true, Hull = 0, MaxSeconds = 12f };
            // (what ends far below this point is given up: the lowest goal counts)
            var lowest = target with { Z = MathF.Min(target.Z, goals.Min(g => g.Z)) };
            float seedWithin = MathF.Max(300f, MathF.Min(radius * 10f, radius + 720f));
            var scan = new FastSim(bvh) { FireStart = true, Hull = 0, MaxSeconds = 12f, AbortTarget = lowest, AbortMargin = seedWithin + spread, Watch = Goals };
            var refSim = new FastSim(bvh) { FireStart = true, Hull = 0, MaxSeconds = 12f, AbortTarget = lowest, AbortMargin = prescreen + spread, Watch = Goals };
            var hull = new FastSim(bvh) { FireStart = true };
            var hullNear = new FastSim(bvh) { FireStart = true, MaxSeconds = 12f, AbortTarget = lowest, AbortMargin = MathF.Max(radius * 1.5f, 24f) + spread, Watch = Goals };
            // no jumpthrows where something overhead stops the jump (moving ones are checked where they jump, in Spec)
            var techs = allTechs.Where(t => !t.Jumps() || model.MoveSpeed(t) > 0 || SpotFinder.JumpClear(_player, spot.Feet, default, t.Crouched())).ToList();
            if (techs.Count == 0) { Interlocked.Increment(ref done); return; }
            var eye = EyeAt(spot.Feet, false);
            var flat = target - spot.Feet;
            float bearing = MathF.Atan2(flat.Y, flat.X) / MathUtil.Deg;
            long thrown = 0;
            var mine = new List<Candidate>();

            if (runUps is not null)
            {
                foreach (var tech in techs.Where(t => t.Runs()))
                foreach (float run in runUps)
                foreach (var click in Clicks)
                    if (!cancelled()) Scan(spot, eye, bearing, tech, click, run);
                Interlocked.Add(ref _thrown, thrown);
                return;
            }

            // 1. Geometry references.
            var refs = SeedsOnly ? [] : AimRefFinder.Find(features, _sight, eye, new AimCone(bearing, cfg.AimConeYaw, -85f, 25f), cfg.MaxRefsPerSpot);
            Interlocked.Add(ref _refs, refs.Count);
            foreach (var aim in refs)
            {
            List<Cue?>? moving = null; // the same for running and walking
            foreach (var tech in techs.Where(t => !t.Crouched())) // crouched ones see other things: step 3
            {
                var cues = model.MoveSpeed(tech) > 0 ? moving ??= Moments(ReleaseCues(spot.Feet, aim.Pitch, aim.Yaw), spot.Kind == SpotKind.Spawn ? 16 : 5).ToList<Cue?>() : [null];
                foreach (var cue in cues)
                foreach (var click in Clicks)
                {
                    if (cancelled()) return;
                    if (Spec(spot, tech, click, aim.Pitch, aim.Yaw, cue?.Dist) is not { } spec) break;
                    var (p0, v0) = model.Launch(spec);
                    thrown++;
                    var r = refSim.Run(nade, p0, v0);
                    // passing very close counts too: on a ledge the point slips off where the real grenade (4 u wide) stays
                    if (r.Closest > PassHull && (!r.Detonated || Miss(r.Position, target) > prescreen)) continue;
                    var rh = hull.Run(nade, p0, v0);
                    thrown++;
                    if (!Hit(rh)) continue;
                    Add(spot, aim, spec, rh, cue);
                }
            }
            }

            // 2. Aim scan.
            if (cfg.AimScan)
                foreach (var tech in techs)
                foreach (var click in Clicks)
                {
                    if (cancelled()) return;
                    if (spot.Kind == SpotKind.Spawn && model.MoveSpeed(tech) > 0)
                        foreach (float run in SpawnRunUps) Scan(spot, eye, bearing, tech, click, run);
                    else Scan(spot, eye, bearing, tech, click);
                }

            // 3. The same references seen crouching (line up, stand up, throw): the aims that land are known by now, so only
            // those near them are thrown.
            if (mine.Where(c => c.Spec.Tech.Crouched() || (cfg.CrouchAim && model.MoveSpeed(c.Spec.Tech) <= 0)).Select(c => c.Spec).ToList() is { Count: > 0 } lands)
            {
                var low = AimRefFinder.Find(features, _sight, EyeAt(spot.Feet, true), new AimCone(bearing, cfg.AimConeYaw, -85f, 25f), cfg.MaxRefsPerSpot);
                Interlocked.Add(ref _refs, low.Count);
                foreach (var aim in low)
                foreach (var (tech, click) in lands.Where(l => MathF.Abs(l.Pitch - aim.Pitch) < 1.5f && MathF.Abs(MathUtil.NormalizeYaw(l.Yaw - aim.Yaw)) < 1.5f).Select(l => (l.Tech, l.Click)).Distinct().ToList())
                {
                    if (Spec(spot, tech, click, aim.Pitch, aim.Yaw) is not { } spec) continue;
                    var (p0, v0) = model.Launch(spec);
                    thrown++;
                    var r = hull.Run(nade, p0, v0);
                    if (Hit(r)) Add(spot, aim, spec, r, null, crouch: true);
                }
            }

            foreach (var c in mine) bag.Add(c);
            Interlocked.Add(ref _thrown, thrown);
            int d = Interlocked.Increment(ref done);
            if (d % 10 == 0) progress?.Invoke(d, bag.Count);

            void Add(Spot sp, AimRef aim, ThrowSpec spec, FastSim.Result rh, Cue? cue = null, bool crouch = false)
            {
                if (cue is not null && NoLine(sp.Feet, spec.Pitch, spec.Yaw, cue)) return;
                float robust = Robustness(hull, nade, spec, hit, sp.Feet, cue);
                thrown += 24;
                if (!crouch && !spec.Tech.Crouched()) _raw.Add(new(sp.Feet, spec.Tech, spec.Click, spec.Pitch, spec.Yaw, cue?.Dist ?? 0));
                mine.Add(Scored(sp, aim, spec, Miss(rh.Position, target), robust, cue, crouch));
            }

            void Scan(Spot sp, Vector3 eyePos, float bear, Technique tech, Click click, float? runUp = null)
            {
                // Coarse grid; keep the samples that come down near the target, best first, one per neighbourhood.
                float step = cfg.ScanStep;
                var seeds = new List<(float miss, float p, float y)>();
                var passing = new List<(float closest, float p, float y)>();
                if (Seeds?.GetValueOrDefault(sp.Feet) is { } known)
                {
                    int tried = 0;
                    foreach (var s in known.Where(k => k.Tech == tech && k.Click == click).OrderBy(k => Vector3.Distance(k.Position, target)))
                    {
                        if (tried++ >= 8) break;
                        if (Spec(sp, tech, click, s.Pitch, s.Yaw) is { } at && Land(at, true) is { } r && Hit(r)) Follow((at, r));
                        else if (Solve(sp, tech, click, s.Pitch, s.Yaw, null) is { } sol) Follow(sol);
                    }
                }
                if (SeedsOnly) return;
                for (float p = -80f; p <= 12f; p += step)
                for (float dy = -cfg.ScanYaw; dy <= cfg.ScanYaw; dy += step)
                {
                    float y = MathUtil.NormalizeYaw(bear + dy);
                    if (Spec(sp, tech, click, p, y, runUp) is not { } spec) continue;
                    var (p0, v0) = model.Launch(spec);
                    thrown++;
                    var r = scan.Run(nade, p0, v0);
                    if (r.Closest <= PassCoarse) passing.Add((r.Closest, p, y));
                    if (!r.Detonated) continue;
                    float m = Vector2.Distance(Flat(r.Position), Flat(Nearest(r.Position)));
                    if (m <= seedWithin) seeds.Add((m, p, y));
                }
                // Flat and high arcs have their own share: high ones are many and land anywhere near by chance, and
                // would crowd out the few flat ones, which are the forgiving lineups.
                var used = new List<(float p, float y)>();
                foreach (bool high in new[] { false, true })
                foreach (var s in seeds.Where(s => s.p < HighArc == high).OrderBy(s => s.miss))
                {
                    if (used.Count(u => u.p < HighArc == high) >= SeedsPerArc) break;
                    if (used.Any(u => MathF.Abs(u.p - s.p) < step * 2.5f && MathF.Abs(MathUtil.NormalizeYaw(u.y - s.y)) < step * 2.5f)) continue;
                    used.Add((s.p, s.y));
                    if (Solve(sp, tech, click, s.p, s.y, runUp) is { } sol) Follow(sol);
                }
                foreach (var sol in Fine(sp, tech, click, passing, runUp)) Follow(sol);

                void Follow((ThrowSpec spec, FastSim.Result res) sol)
                {
                    Cue? cue = null;
                    if (!tech.Crouched()) _raw.Add(new(sp.Feet, tech, click, sol.spec.Pitch, sol.spec.Yaw, model.MoveSpeed(tech) > 0 ? runUp ?? cfg.RunUpDistance : 0f));
                    if (runUps is not null) return;
                    if (model.MoveSpeed(tech) > 0)
                    {
                        // Let go where the crosshair crosses an edge: solve again with that run-up until the two agree.
                        // Two starts: the first edge after setting off (an early release, still speeding up) and
                        // the edge nearest the usual run-up.
                        (ThrowSpec spec, FastSim.Result res, Cue cue)? Converge(float d0)
                        {
                            float d = d0;
                            Cue? cq = null;
                            (ThrowSpec spec, FastSim.Result res)? cur = sol;
                            for (int k = 0; k < 4 && cur is { } c; k++)
                            {
                                var near = ReleaseCues(sp.Feet, c.spec.Pitch, c.spec.Yaw).OrderBy(q => MathF.Abs(q.Dist - d))
                                    .FirstOrDefault(q => q.A is not null || !EdgeTrace.OnlyAlong(features, q.Point, MathUtil.Forward(c.spec.Pitch, c.spec.Yaw), Vector3.Distance(sp.Feet, q.Point), MathUtil.Forward(0, c.spec.Yaw)));
                                if (near is null) return null;
                                if (cq is not null && MathF.Abs(near.Dist - d) < 1.5f) return (c.spec, c.res, near);
                                cq = near;
                                d = near.Dist;
                                cur = Solve(sp, tech, click, c.spec.Pitch, c.spec.Yaw, d);
                            }
                            return null;
                        }
                        var early = runUp is null ? Converge(MinRunUp) : null;
                        var usual = Converge(runUp ?? cfg.RunUpDistance);
                        // a long run: at full speed the jump may come a little early or late
                        if (runUp is null && Converge(LongRunUp) is { } far && (usual is not { } near || MathF.Abs(far.cue.Dist - near.cue.Dist) > 8f))
                            AddSeedExtra(sp, eyePos, far, tech, click);
                        if (early is { } e && usual is { } u && MathF.Abs(e.cue.Dist - u.cue.Dist) > 4f)
                            AddSeedExtra(sp, eyePos, u, tech, click);
                        if ((early ?? usual) is not { } got)
                        {
                            // long throws point into the open sky, where the middle of the crosshair crosses nothing: the marks of the big one do
                            if (details is not null) foreach (var t in AtMarks(sp, tech, click, sol.spec, runUp ?? cfg.RunUpDistance)) AddSeedExtra(sp, eyePos, t, tech, click);
                            return;
                        }
                        sol = (got.spec, got.res);
                        cue = got.cue;
                    }
                    AddSeed(sp, eyePos, sol.spec, sol.res, cue);
                }
            }

            // Narrow targets (a ledge, the top of a door): the aims that land are a fraction of a degree wide, and a hair
            // beside them the grenade falls off and ends far away, so neither the coarse grid nor the solver sees them.
            // But it still passes close by. Look finer around every throw that does: 0.5°, then 0.125° with the hull sim
            // (the point sim slips off ledges where the real grenade stays).
            List<(ThrowSpec spec, FastSim.Result res)> Fine(Spot sp, Technique tech, Click click, List<(float closest, float p, float y)> passing, float? runUp = null)
            {
                const float cell = 0.125f;
                var found = new List<(ThrowSpec spec, FastSim.Result res)>();
                var seen = new Dictionary<(int, int, bool), FastSim.Result?>();
                FastSim.Result? At(int ip, int iy, bool exact)
                {
                    if (seen.TryGetValue((ip, iy, exact), out var known)) return known;
                    FastSim.Result? r = null;
                    if (ip * cell is >= -88f and <= 88f && Spec(sp, tech, click, ip * cell, MathUtil.NormalizeYaw(iy * cell), runUp) is { } spec)
                    {
                        var (p0, v0) = model.Launch(spec);
                        thrown++;
                        r = (exact ? hullNear : refSim).Run(nade, p0, v0);
                    }
                    return seen[(ip, iy, exact)] = r;
                }
                (int, int) Cell(float p, float y) => ((int)MathF.Round(p / cell), (int)MathF.Round(y / cell));

                var mid = new List<(float closest, int p, int y)>();
                foreach (bool high in new[] { false, true })
                foreach (var s in passing.Where(s => s.p < HighArc == high).OrderBy(s => s.closest).Take(finePerArc))
                {
                    var (cp, cy) = Cell(s.p, s.y);
                    for (int i = -8; i <= 8; i += 4)
                    for (int j = -8; j <= 8; j += 4)
                        if (!seen.ContainsKey((cp + i, cy + j, false)) && At(cp + i, cy + j, false) is { } r && r.Closest <= PassFine) mid.Add((r.Closest, cp + i, cy + j));
                }
                var lands = new HashSet<(int p, int y)>();
                foreach (bool high in new[] { false, true })
                foreach (var s in mid.Where(s => s.p * cell < HighArc == high).OrderBy(s => s.closest).Take(finePerArc))
                    for (int i = -2; i <= 2; i++)
                    for (int j = -2; j <= 2; j++)
                        if (At(s.p + i, s.y + j, true) is { } r && Hit(r)) lands.Add((s.p + i, s.y + j));
                // one per patch of landing aims: where the most neighbours land too
                foreach (var c in lands.OrderByDescending(c => Neighbours(c)).Take(24))
                {
                    if (found.Count >= 4) break;
                    if (found.Any(f => MathF.Abs(f.spec.Pitch - c.p * cell) < 1f && MathF.Abs(MathUtil.NormalizeYaw(f.spec.Yaw - c.y * cell)) < 1f)) continue;
                    if (Spec(sp, tech, click, c.p * cell, MathUtil.NormalizeYaw(c.y * cell), runUp) is { } spec && Land(spec, true) is { } r && Hit(r)) found.Add((spec, r));
                }
                return found;

                int Neighbours((int p, int y) c)
                {
                    int n = 0;
                    for (int i = -2; i <= 2; i++) for (int j = -2; j <= 2; j++) if (lands.Contains((c.p + i, c.y + j))) n++;
                    return n;
                }
            }

            // Near an aim that lands, for every aim around it and every edge a mark of the big crosshair crosses on the way: the edge says when
            // to throw, and that throw is simulated. After several bounces the landing jumps about too much to be solved for.
            List<(ThrowSpec spec, FastSim.Result res, Cue cue)> AtMarks(Spot sp, Technique tech, Click click, ThrowSpec known, float run)
            {
                const float cell = 0.125f; const int half = 8;
                var found = new List<(ThrowSpec spec, FastSim.Result res, Cue cue)>();
                var edges = TickCues(sp.Feet, known.Pitch, known.Yaw).Where(q => MathF.Abs(q.Dist - run) <= MarkReach)
                    .OrderBy(q => MathF.Abs(q.Dist - run) + 6f * MathF.Abs(q.Tick!.Value.N)).Take(MarksTried);
                int level = 0;
                foreach (var q in LevelCues(sp.Feet, known.Pitch, known.Yaw, run, MarkReach, MarksTried).Concat(edges))
                {
                    if (cancelled()) break;
                    if (q.OnLevel is null ? found.Count - level >= MarksKept : level >= MarksKept) continue;
                    if (EdgeLine(sp.Feet, known.Pitch, known.Yaw, q) is not { } edge) continue;
                    var lands = new Dictionary<(int i, int j), float>();
                    for (int i = -half; i <= half; i++)
                        for (int j = -half; j <= half; j++)
                        {
                            float p = known.Pitch + i * cell, y = MathUtil.NormalizeYaw(known.Yaw + j * cell);
                            // where the plane through the edge and the mark's direction meets the eye's way
                            var (lp, ly) = q.Look(p, y);
                            var ahead = MathUtil.Forward(0, y);
                            var plane = Vector3.Cross(edge.b - edge.a, MathUtil.Forward(lp, ly));
                            float d = q.OnLevel is not null ? LevelAt(RunEye(sp.Feet, ahead), ahead, p, y, q.Point)
                                : Vector3.Dot(plane, edge.a - RunEye(sp.Feet, ahead)) / Vector3.Dot(plane, ahead);
                            if (!(d >= MinRunUp && d <= MaxRunUp) || Spec(sp, tech, click, p, y, d) is not { } spec) continue;
                            var (p0, v0) = model.Launch(spec);
                            thrown++;
                            if (Hit(hullNear.Run(nade, p0, v0))) lands[(i, j)] = d;
                        }
                    // the one with the most landing aims around it, seen again exactly
                    foreach (var ((i, j), d) in lands.OrderByDescending(l => lands.Keys.Count(o => Math.Abs(o.i - l.Key.i) <= 1 && Math.Abs(o.j - l.Key.j) <= 1)).Take(6))
                    {
                        float p = known.Pitch + i * cell, y = MathUtil.NormalizeYaw(known.Yaw + j * cell);
                        if ((q.OnLevel is not null ? LevelCue(sp.Feet, p, y, q.Point, q.Note) : TickCues(sp.Feet, p, y, q.Tick).MinBy(o => MathF.Abs(o.Dist - d))) is not { } cue
                            || MathF.Abs(cue.Dist - d) > 3f) continue;
                        if (Spec(sp, tech, click, p, y, cue.Dist) is not { } spec || Land(spec, true) is not { } r || !Hit(r)) continue;
                        found.Add((spec, r, cue));
                        if (cue.OnLevel is not null) level++;
                        break;
                    }
                }
                return found;
            }

            void AddSeedExtra(Spot sp, Vector3 eyePos, (ThrowSpec spec, FastSim.Result res, Cue cue) s, Technique tech, Click click)
                => AddSeed(sp, eyePos, s.spec, s.res, s.cue);

            void AddSeed(Spot sp, Vector3 eyePos, ThrowSpec spec, FastSim.Result res, Cue? cue)
            {
                if (!spec.Tech.Crouched()) AddSeen(false);
                if (spec.Tech.Crouched() || (cfg.CrouchAim && cue is null && model.MoveSpeed(spec.Tech) <= 0)) AddSeen(true);

                void AddSeen(bool crouch)
                {
                // Already found on a geometry reference (or by another seed)?
                if (mine.Any(c => c.Crouch == crouch && c.Spot.Feet == sp.Feet && c.Spec.Tech == spec.Tech && c.Spec.Click == spec.Click
                                  && MathF.Abs(c.Spec.Pitch - spec.Pitch) < 0.3f && MathF.Abs(MathUtil.NormalizeYaw(c.Spec.Yaw - spec.Yaw)) < 0.3f
                                  && MathF.Abs((c.Release?.Dist ?? 0) - (cue?.Dist ?? 0)) < 4f))
                    return;
                var from = crouch ? EyeAt(sp.Feet, true) : eyePos;
                if (SurfaceRef(from, spec.Pitch, spec.Yaw, sky: details is not null) is not { } aim) return;
                Interlocked.Increment(ref _scanHits);
                Add(sp, aim, spec, res, cue, crouch);
                }
            }

            (ThrowSpec spec, FastSim.Result res)? Solve(Spot sp, Technique tech, Click click, float p, float y, float? rel)
                => SolveAim(point, hull, (a, b) => Spec(sp, tech, click, a, b, rel), nade, goals, radius, Hit, p, y, ref thrown);

            FastSim.Result? Land(ThrowSpec spec, bool useHull)
            {
                var (p0, v0) = model.Launch(spec);
                thrown++;
                var r = (useHull ? hull : point).Run(nade, p0, v0);
                return r.Detonated ? r : null;
            }
        }
    }

    private (ThrowSpec spec, FastSim.Result res)? SolveAim(FastSim point, FastSim hull, Func<float, float, ThrowSpec?> make, NadeType nade,
        IReadOnlyList<Vector3> goals, float radius, Func<FastSim.Result, bool> hits, float p, float y, ref long thrown)
    {
                static Vector2 Flat(Vector3 v) => new(v.X, v.Y);
                Vector3 Nearest(Vector3 pos) => goals.MinBy(g => Vector2.DistanceSquared(Flat(g), Flat(pos)));
                long n = 0;
                FastSim.Result? Land(ThrowSpec spec, bool useHull)
                {
                    var (p0, v0) = model.Launch(spec);
                    n++;
                    var r = (useHull ? hull : point).Run(nade, p0, v0);
                    return r.Detonated ? r : null;
                }
                // a molotov just out of range of the best place may still burn the target from the near side: what landed on the way counts
                (ThrowSpec spec, FastSim.Result res)? passed = null;
                var found = Solve() ?? passed;
                thrown += n;
                return found;

            (ThrowSpec spec, FastSim.Result res)? Solve()
            {
                // Gauss-Newton on the landing point (x, y) as a function of (pitch, yaw), finite differences. The point
                // sim (8x cheaper) gets close; the hull sim (the accurate one) finishes and decides.
                const float h = 0.05f;
                bool useHull = false;
                Vector3? goal = null; // the one nearest to where it lands first
                for (int it = 0, hullIts = 0; it < 14 && hullIts < 4; it++)
                {
                    if (useHull) hullIts++;
                    if (make(p, y) is not { } spec) return null;
                    var r = Land(spec, useHull);
                    if (r is null) return null;
                    goal ??= Nearest(r.Value.Position);
                    if (nade == NadeType.Molly && !useHull && hits(r.Value) && Land(spec, true) is { } near && hits(near)) passed = (spec, near);
                    if (!useHull && Vector2.Distance(Flat(r.Value.Position), Flat(goal.Value)) < radius * 0.6f)
                    {
                        useHull = true;
                        r = Land(spec, true);
                        if (r is null) return null;
                    }
                    if (useHull && hits(r.Value)) return (spec, r.Value);
                    var e = Flat(r.Value.Position) - Flat(goal.Value);
                    if (make(p + h, y) is not { } sp1 || make(p, y + h) is not { } sp2) return null;
                    var r1 = Land(sp1, useHull);
                    var r2 = Land(sp2, useHull);
                    if (r1 is null || r2 is null) return null;
                    var jp = new Vector2(r1.Value.Position.X - r.Value.Position.X, r1.Value.Position.Y - r.Value.Position.Y) / h;
                    var jy = new Vector2(r2.Value.Position.X - r.Value.Position.X, r2.Value.Position.Y - r.Value.Position.Y) / h;
                    float det = jp.X * jy.Y - jy.X * jp.Y;
                    if (MathF.Abs(det) < 1e-3f) return null;
                    float dp = -(jy.Y * e.X - jy.X * e.Y) / det;
                    float dyaw = -(-jp.Y * e.X + jp.X * e.Y) / det;
                    float len = MathF.Sqrt(dp * dp + dyaw * dyaw);
                    if (len > 1.5f) { dp *= 1.5f / len; dyaw *= 1.5f / len; }
                    p += dp;
                    y = MathUtil.NormalizeYaw(y + dyaw);
                    if (p < -89f || p > 89f) return null;
                }
                return null;
            }
    }

    /// <summary>The same spot after a step to the left (right: negative) as seen when looking along the yaw. Null: no floor there, or no room to stand.</summary>
    private Spot? Stepped(Spot spot, float yaw, float left)
    {
        var fwd = MathUtil.Forward(0, yaw);
        var at = spot.Feet + new Vector3(-fwd.Y, fwd.X, 0) * left;
        return SpotFinder.StandZ(_player, at) is { } z && MathF.Abs(z - spot.Feet.Z) < 48f ? spot with { Feet = at with { Z = z } } : null;
    }

    /// <summary>The edge the crosshair crosses nearest to the end of a side-step about this long, and where the player stands then.</summary>
    private SideStep? Stepping(Spot spot, float pitch, float yaw, float left, float within)
        => Steps(spot, pitch, yaw, left, within).MinBy(s => MathF.Abs(s.Left - left));

    public List<SideStep> Steps(Spot spot, float pitch, float yaw, float left, float within)
    {
        if (Stepped(spot, yaw, left) is not { } at || !SpotFinder.Fits(_player, at.Feet, 0.5f)) return [];
        var fwd = MathUtil.Forward(0, yaw);
        float far = MathF.Abs(left), from = MathF.Max(MinStep, far - within), to = far + within;
        var dir = new Vector3(-fwd.Y, fwd.X, 0) * MathF.Sign(left);
        // the eye is as high as where the step ends: the ground may slope
        var eye0 = EyeAt(at.Feet, false) - dir * far;
        return CrossedCues(eye0, dir, pitch, yaw, from, to, to, objects: true).Select(cue => Stepped(spot, yaw, MathF.Sign(left) * cue.Dist) is { } end && SpotFinder.Fits(_player, end.Feet, 0.5f)
            ? new SideStep(MathF.Sign(left) * cue.Dist, end.Feet, cue) : null).OfType<SideStep>().ToList();
    }

    /// <summary>The throw from a spot: moving techniques aim on the spot and release further along the aim (null if blocked).</summary>
    private static Candidate Scored(Spot sp, AimRef aim, ThrowSpec spec, float miss, float robust, Cue? cue, bool crouch = false, SideStep? step = null)
        => new(sp, aim, spec, miss, robust,
            45f * robust + 0.3f * aim.Score + 0.15f * (step is null ? sp.Score : MathF.Min(sp.Score, Ranker.SteppedSpot)) + 0.1f * Ranker.ComplexityScore(spec.Tech, crouch, step is not null), cue) { Crouch = crouch, Step = step };

    /// <summary>
    /// Share of throws that still land with the aim a little off (0.06°, 0.12° and 0.25°), as a player would throw it. Jumpthrows
    /// also vary by themselves (<see cref="ThrowModel.ClockStep"/>), here as on a server that runs for one to two hours.
    /// </summary>
    /// <param name="step">After a side-step the player doesn't stop, or jump, to the unit: up to 2 u off both ways counts as well.</param>
    /// <param name="start">Where the run starts, and <paramref name="cue"/> where it ends: nobody jumps to the hundredth of a second, so a throw that only lands from one exact moment counts for little.</param>
    private float Robustness(FastSim hull, NadeType nade, ThrowSpec spec, Func<Vector3, bool> hit, Vector3 start, Cue? cue, SideStep? step = null)
    {
        float moment = 1f;
        if (cue is not null && model.MoveSpeed(spec.Tech) > 0)
            moment = 0.2f + 0.8f * MathF.Min(1f, Room(hull, nade, spec, start, cue.Dist, hit, 8f).Ms / JumpRoom.Easy);
        int ok = 0, ring = 0;
        if (step is not null)
        {
            var fwd = MathUtil.Forward(0, spec.Yaw);
            foreach (var dir in new[] { new Vector3(-fwd.Y, fwd.X, 0), fwd })
                foreach (float off in (ReadOnlySpan<float>)[-2f, -1f, 1f, 2f])
                {
                    var (pj, vj) = model.Launch(spec.WithFeet(spec.Feet + dir * off));
                    var r = hull.Run(nade, pj, vj);
                    if (r.Detonated && hit(r.Position)) ok++;
                }
        }
        foreach (float rad in (ReadOnlySpan<float>)[0.06f, 0.12f, 0.25f])
        {
            for (int k = 0; k < 8; k++)
            {
                float a = k * MathF.Tau / 8;
                var (pj, vj) = model.Launch(spec.WithAngles(spec.Pitch + rad * MathF.Sin(a), spec.Yaw + rad * MathF.Cos(a)), ThrowModel.Jitter(k + ring) * ThrowModel.ClockStep(5000f));
                var r = hull.Run(nade, pj, vj);
                if (r.Detonated && hit(r.Position)) ok++;
            }
            ring++;
        }
        return moment * ok / (step is null ? 24f : 32f);
    }

    /// <summary>How early or late the jump of a moving throw may come.</summary>
    public JumpRoom Room(FastSim hull, NadeType nade, ThrowSpec spec, Vector3 start, float dist, Func<Vector3, bool> hit, float most = JumpRoom.Most)
        => JumpRoom.Of(hull, model, nade, spec.Tech, dist, d => From(_player, model, start, spec.Tech, spec.Click, spec.Pitch, spec.Yaw, d, Lowered), hit, most);

    /// <summary>How far a wall spot is moved along the wall to line up with something underfoot.</summary>
    private const float SlideReach = 8f;
    /// <summary>Lineups whose aim is looked at for texture details, best first.</summary>
    private const int DetailCandidates = 240, DetailPerSpot = 12, DetailsTried = 20;

    /// <summary>
    /// Texture details. A lineup aimed at a bare surface gets its aim moved onto the clearest detail inside its aim
    /// window (the throw is simulated again from there); without one it is marked as plain and ranks low. Open spots
    /// also get a floor detail to stand by. Spots at a wall are moved along it to where a clear corner can be aimed at, or
    /// where an edge underfoot fixes their place (FitToWall).
    /// </summary>
    public List<Candidate> UseDetails(List<Candidate> all, NadeType nade, Vector3 target, Func<Vector3, bool> hit, Func<bool> cancelled,
        Action<int, int>? progress = null)
    {
        if (details is null) return all;
        var perSpot = new Dictionary<Vector3, int>();
        var chosen = new HashSet<Candidate>(ReferenceEqualityComparer.Instance);
        foreach (var c in all.OrderByDescending(c => c.Score))
        {
            if (chosen.Count >= DetailCandidates) break;
            if (c.Ref.Kind != RefKind.Surface && c.Spot.Kind is not (SpotKind.Free or SpotKind.Wall)) continue;
            if (perSpot.GetValueOrDefault(c.Spot.Feet) >= DetailPerSpot) continue;
            perSpot[c.Spot.Feet] = perSpot.GetValueOrDefault(c.Spot.Feet) + 1;
            chosen.Add(c);
        }
        var res = new System.Collections.Concurrent.ConcurrentBag<Candidate>();
        foreach (var c in all.Where(c => !chosen.Contains(c) && !c.Ref.Sky)) res.Add(c.Ref.Kind == RefKind.Surface ? Plain(c) : c);
        int done = 0;
        Parallel.ForEach(chosen, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount - 2) }, c =>
        {
            if (cancelled()) return;
            var prio = Thread.CurrentThread.Priority;
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            try
            {
                var hull = new FastSim(bvh) { FireStart = true };
                foreach (var f in FitToWall(hull, c)) res.Add(f);
                if (c.Ref.Kind == RefKind.Surface)
                {
                    if (AimAtDetail(hull, c) is not { } aimed) return; // into the open sky with nothing to go by
                    c = aimed;
                }
                if (c.Spot.Kind == SpotKind.Free && c.Step is null) c = StandOnDetail(hull, c);
                res.Add(c);
            }
            finally { Thread.CurrentThread.Priority = prio; }
            progress?.Invoke(Interlocked.Increment(ref done), chosen.Count);
        });
        var done2 = res.ToList();
        // several aims can end on the same detail, and crouching only helps with something clearer to aim at: keep the best
        return done2.GroupBy(c => (c.Spot.Feet, c.Spec.Tech, c.Spec.Click, MathF.Round(c.Spec.Pitch, 2), MathF.Round(c.Spec.Yaw, 2), MathF.Round(c.Release?.Dist ?? 0), MathF.Round(c.Step?.Left ?? 0)))
            .Select(g => g.MaxBy(c => c.Score)!)
            .Where(c => !c.Crouch || c.Ref.Score > 10f || !done2.Any(o => !o.Crouch && SameThrow(o, c)))
            .ToList();

        static Candidate Plain(Candidate c)
        {
            string what = c.Ref.Note.Contains("floor") ? "floor" : c.Ref.Note.Contains("ceiling") ? "ceiling" : c.Ref.Note.Contains("object") ? "object" : "wall";
            return Scored(c.Spot, c.Ref with { Score = 10f, Note = $"plain {what}, no clear detail" }, c.Spec, c.Miss, c.Robust, c.Release, c.Crouch, c.Step);
        }

        // the same throw from this spot with the crosshair on another point; null when it doesn't land
        Candidate? Try(FastSim hull, Candidate c, Spot spot, Vector3 aimAt, Func<float, float, AimRef?> reference)
        {
            var (pitch, yaw) = MathUtil.Angles(aimAt - EyeAt(spot.Feet, c.Crouch));
            Cue? cue = null;
            SideStep? step = null;
            var start = spot;
            if (c.Step is { } stepped)
            {
                if ((step = Stepping(spot, pitch, yaw, stepped.Left, 8f)) is null) return null;
                start = spot with { Feet = step.Start };
            }
            if (c.Release is { Big: true } was)
            {
                // the marks fix the aim; of the edges they cross on the way, the one to throw at is the one that lands it best
                Candidate? best = null;
                foreach (var q in TickCues(start.Feet, pitch, yaw).Concat(LevelCues(start.Feet, pitch, yaw, was.Dist, TickSlack, MarksTried)).Where(q => MathF.Abs(q.Dist - was.Dist) <= TickSlack))
                    if (Thrown(q) is { } t && (best is null || Eased(t) > Eased(best))) best = t;
                return best;

                // the whole horizontal line reaching a corner is easier to watch than one tick out at the side
                static float Eased(Candidate t) => t.Score + (t.Release?.OnLevel is null ? 0f : 6f);
            }
            if (c.Release is { } old)
            {
                cue = ReleaseCues(start.Feet, pitch, yaw, objects: step is not null).MinBy(q => MathF.Abs(q.Dist - old.Dist));
                if (cue is null || MathF.Abs(cue.Dist - old.Dist) > 8f) return null;
            }
            return Thrown(cue);

            Candidate? Thrown(Cue? cue)
            {
                if (Spec(start, c.Spec.Tech, c.Spec.Click, pitch, yaw, cue?.Dist) is not { } spec) return null;
                var (p0, v0) = model.Launch(spec);
                var r = hull.Run(nade, p0, v0);
                if (!r.Detonated || !hit(r.Position) || reference(pitch, yaw) is not { } aim) return null;
                if (cue is not null && NoLine(start.Feet, pitch, yaw, cue) || step is not null && NoLine(step, pitch, yaw)) return null;
                float robust = Robustness(hull, nade, spec, hit, start.Feet, cue, step);
                return robust < c.Robust * 0.6f ? null : Scored(spot, aim, spec, Miss(r.Position, target), robust, cue, c.Crouch, step);
            }
        }

        Candidate? AimAtDetail(FastSim hull, Candidate c)
        {
            var eye = AimEye(c);
            AimRef? On(float p, float y) => SurfaceRef(eye, p, y, sky: true);
            var found = c;
            var window = Window(nade, c.Spec, eye, hit);
            // the scan often ends at the rim of the window: look from its middle, with the most room on every side
            if (c.Robust < 0.7f && Middle(hull, c.Spec) is { } mid && On(mid.Pitch, mid.Yaw) is { } m
                && Try(hull, found, c.Spot, m.Point, On) is { } middle && middle.Robust >= c.Robust)
            {
                c = middle;
                window = Window(nade, c.Spec, eye, hit);
            }
            // corners of outlines: only those inside the window (the throw from there is checked again)
            float span = MathF.Min(1f, window.Max(p => MathUtil.AngleBetween(p - eye, MathUtil.Forward(c.Spec.Pitch, c.Spec.Yaw))));
            // clear to see and room around it: the best of both, not the first that lands
            Candidate? best = null;
            var points = details.InAimWindow(eye, c.Spec.Pitch, c.Spec.Yaw, window);
            // which of two close corners is reported depends on how far is looked: a few views, so none is missed
            foreach (float far in new[] { span, 0.15f, 0.3f }.Where(f => f <= span).Distinct()) points.AddRange(details.OutlineCorners(eye, c.Spec.Pitch, c.Spec.Yaw, far, 8));
            if (!ReferenceEquals(c, found)) points.AddRange(details.OutlineCorners(eye, found.Spec.Pitch, found.Spec.Yaw, span, 8));
            // one of many alike (a battlement's teeth) is no help, however clear it is
            points = points.Where(d => d.Quality >= 0.3f).Select(d => d.Note.Contains("outlines") ? d with { Quality = d.Quality * details.Unique(eye, d.Point) } : d).Where(d => d.Quality >= 0.3f).ToList();
            foreach (var d in points.OrderByDescending(d => d.Quality).Take(DetailsTried))
                if (Aimed(d) is { } t && (best is null || t.Score > best.Score)) best = t;
            if (best is not null) return best;
            var marks = new Lazy<(List<BigCrosshair.Mark> high, List<BigCrosshair.Mark> sideways, List<BigCrosshair.Mark> full)>(BigMarks);
            best = ByFullCrosshair();
            var guides = details.Guides(eye, c.Spec.Pitch, c.Spec.Yaw, window); // only when no point will do
            foreach (var d in guides.Concat(marks.Value is var (h, w, _) && h.Count + w.Count > 0 ? details.Guides(eye, c.Spec.Pitch, c.Spec.Yaw, window, 4, alone: false) : []))
                if (WithLine(d) is { } t && (best is null || t.Score > best.Score)) best = t;
            if (best is not null) return best;
            foreach (var d in guides)
                if (Aimed(d) is { } t) return t;
            return !c.Ref.Sky ? Plain(c) : !found.Ref.Sky ? Plain(found) : null;

            // What the full-screen crosshair can be lined up with near this aim: marks that say how high (a corner on its level
            // line, an edge at a tick of its upright line), marks that say left and right, and corners at a tick, which say both.
            (List<BigCrosshair.Mark>, List<BigCrosshair.Mark>, List<BigCrosshair.Mark>) BigMarks()
            {
                var view = new BigCrosshair.View(c.Spec.Pitch, c.Spec.Yaw);
                float Room(Vector3 axis) => Math.Clamp(window.Max(p => MathF.Abs(Vector3.Dot(Vector3.Normalize(p - eye), axis))) / MathUtil.Deg, 0.1f, 0.4f);
                float Far(Vector3 axis) => Math.Clamp(window.Max(p => MathF.Abs(Vector3.Dot(Vector3.Normalize(p - eye), axis))) / MathUtil.Deg, 0.1f, 0.7f);
                var (across, up) = (Room(view.Right), Room(view.Up));
                var high = details.AlongLine(eye, c.Spec.Pitch, c.Spec.Yaw, true, up).Select(m => new BigCrosshair.Mark(
                    BigCrosshair.LevelThrough(Vector3.Normalize(m.Point - eye)), null, true, null, m.Point, m.Quality,
                    FormattableString.Invariant($"horizontal line on the corner {MathF.Abs(m.Degrees) / 10:0.0}x {(m.Degrees > 0 ? "right" : "left")}"))).ToList();
                var sideways = details.AlongLine(eye, c.Spec.Pitch, c.Spec.Yaw, false, across).Select(m => new BigCrosshair.Mark(
                    BigCrosshair.UprightThrough(Vector3.Normalize(m.Point - eye)), null, false, null, m.Point, m.Quality,
                    FormattableString.Invariant($"vertical line on the corner {MathF.Abs(m.Degrees) / 10:0.0}y {(m.Degrees > 0 ? "up" : "down")}"))).ToList();
                // a long upright line under or over the aim: the crosshair's upright line is laid on it
                float wide = Math.Clamp(window.Max(p => MathF.Abs(Vector3.Dot(Vector3.Normalize(p - eye), view.Right))) / MathUtil.Deg, 0.1f, 0.8f);
                sideways.AddRange(details.Uprights(eye, c.Spec.Pitch, c.Spec.Yaw, wide).Select(m => new BigCrosshair.Mark(
                    BigCrosshair.UprightThrough(Vector3.Normalize(m.Point - eye)), null, false, null, m.Point, m.Quality,
                    $"vertical line on the {(m.Thin ? "thin" : "long")} vertical line {(m.Degrees > 0 ? "above" : "below")}")));
                var ticks = details.AtTicks(eye, c.Spec.Pitch, c.Spec.Yaw, Far(view.Right), Far(view.Up));
                // the aim it was found with sees other corners at its ticks than the middle of the window does
                if (!ReferenceEquals(c, found) && c.Release is { Big: true })
                    ticks.AddRange(details.AtTicks(eye, found.Spec.Pitch, found.Spec.Yaw, Far(view.Right), Far(view.Up)));
                high.AddRange(ticks.Where(t => t.Also is null && !t.Level));
                sideways.AddRange(ticks.Where(t => t.Also is null && t.Level));
                return (high, sideways, ticks.Where(t => t.Also is not null).ToList());
            }

            // the aim that puts all marks where they belong, when it still lands
            Candidate? Lined(Func<BigCrosshair.View, float> a, Func<BigCrosshair.View, float> b, float score, Func<string, string> note, params BigCrosshair.Mark[] on)
            {
                if (BigCrosshair.Solve(c.Spec.Pitch, c.Spec.Yaw, a, b) is not { } aim || On(aim.pitch, aim.yaw) is not { } at) return null;
                return Try(hull, found, c.Spot, at.Point, (p, y) => On(p, y) is { } s ? s with
                {
                    Score = score, Note = note(s.Note),
                    // in the sky the ring hangs as far away as the mark: seen from a step aside both shift alike
                    Point = s.Sky ? eye + s.Dir * on.Min(m => Vector3.Distance(m.Point, eye)) : s.Point,
                    LevelMark = on.FirstOrDefault(m => m.AtTick is null && m.Level)?.Point,
                    UprightMark = on.FirstOrDefault(m => m.AtTick is null && !m.Level)?.Point,
                    TickMarks = on.Where(m => m.AtTick is not null).Select(m => m.Point).ToList() is { Count: > 0 } t ? t : null,
                    TickNames = string.Join(", ", on.Where(m => m.AtTick is not null).Select(m => BigCrosshair.Name(m.Level, m.AtTick!.Value, m.Tip))),
                } : null);
            }

            // An edge at the aim fixes one direction; the full-screen crosshair gives the other one.
            Candidate? WithLine(Detail d)
            {
                if (d.Line == default) return null;
                bool upright = MathF.Abs(d.Line.Z) > 0.7f * MathF.Cos(c.Spec.Pitch * MathUtil.Deg); // a steep edge says left and right
                var dir = Vector3.Normalize(d.Point - eye);
                // in line with the end of one: the crosshair's arm points at it; else the crosshair goes anywhere on the line, as it slants
                var on = !d.Note.Contains("in line") ? BigCrosshair.TickOn(true, 0, Vector3.Normalize(Vector3.Cross(dir, d.Line)))
                    : upright ? BigCrosshair.UprightThrough(dir) : BigCrosshair.LevelThrough(dir);
                foreach (var m in (upright ? marks.Value.high : marks.Value.sideways).OrderByDescending(m => m.Quality).Take(6))
                    if (Lined(on, m.On, 30f + 65f * d.Quality + 10f * m.Quality,
                        s => s.Replace("a texture detail", Article(d.Note)) + "; big crosshair (hold the nade): " + m.Note, m) is { } t) return t;
                return null;
            }

            // Nothing at the aim itself: a corner at one tick (one place to watch, so it counts for more), or one mark for how high and one for left and right.
            Candidate? ByFullCrosshair()
            {
                var (high, sideways, full) = marks.Value;
                var ways = full.Select(m => (score: 26f + 70f * m.Quality, a: m.On, b: m.Also!, on: new[] { m }))
                    .Concat(high.SelectMany(h => sideways.Select(w => (score: 30f + 30f * MathF.Min(h.Quality, w.Quality), a: h.On, b: w.On, on: new[] { h, w }))));
                foreach (var (score, a, b, on) in ways.OrderByDescending(w => w.score).Take(c.Release is not { Big: true } ? 14 : 40))
                    if (Lined(a, b, score, _ => "the big crosshair (hold the nade): " + string.Join(", ", on.Select(m => m.Note)), on) is { } t) return t;
                return null;
            }

            Candidate? Aimed(Detail d)
            {
                return Try(hull, found, c.Spot, d.Point, (p, y) => On(p, y) is { } s
                    ? s with { Point = d.Point, Score = 30f + 65f * d.Quality, Note = s.Note.Replace("a texture detail", Article(d.Note)) } : null);
            }
        }

        // the aim nearby (0.3°) with the most landing aims around it, for narrow targets
        ThrowSpec? Middle(FastSim hull, ThrowSpec spec)
        {
            const int half = 6; const float cell = 0.05f;
            var lands = new bool[2 * half + 1, 2 * half + 1];
            ThrowSpec At(int i, int j) => spec.WithAngles(spec.Pitch + i * cell, spec.Yaw + j * cell);
            for (int i = -half; i <= half; i++)
                for (int j = -half; j <= half; j++)
                {
                    var (p0, v0) = model.Launch(At(i, j));
                    var r = hull.Run(nade, p0, v0);
                    lands[i + half, j + half] = r.Detonated && hit(r.Position);
                }
            (int n, float off, int i, int j) best = (0, 0, 0, 0);
            for (int i = -half; i <= half; i++)
                for (int j = -half; j <= half; j++)
                {
                    if (!lands[i + half, j + half]) continue;
                    int n = 0;
                    for (int a = Math.Max(-half, i - 3); a <= Math.Min(half, i + 3); a++)
                        for (int b = Math.Max(-half, j - 3); b <= Math.Min(half, j + 3); b++)
                            if (lands[a + half, b + half]) n += (a - i) * (a - i) + (b - j) * (b - j) <= 4 ? 3 : 1; // close ones count most
                    float off = i * i + j * j;
                    if (n > best.n || (n == best.n && off < best.off)) best = (n, off, i, j);
                }
            return best.n == 0 ? null : At(best.i, best.j);
        }

        static string Article(string note) => (note.StartsWith("middle") ? "the " : note[0] is 'u' or 'a' or 'e' ? "an " : "a ") + note;

        // A spot at a wall is fixed one way only. Moved along the wall by a few units, the same throw may (1) have its
        // crosshair on a clear corner nearby, and (2) be where an edge underfoot fixes the place along the wall.
        List<Candidate> FitToWall(FastSim hull, Candidate c)
        {
            var made = new List<Candidate>();
            if (c.Spot.Kind != SpotKind.Wall) return made;
            var wall = c.Spot.WallA;
            var facing = SpotFinder.Facing(_player, c.Spot.Feet, wall); // along the wall itself, also an angled one
            var along = new Vector3(-facing.Y, facing.X, 0);
            var (h0, hv) = model.Launch(c.Spec);
            var home = hull.Run(nade, h0, hv).Position; // where it lands now: in the target

            // places with an edge right under the crosshair; a hair to either side of it is as easy to find
            var places = new List<(Spot spot, float at)>();
            // (edges are measured along the side of the box: only at walls nearly square to it)
            foreach (var e in -Vector3.Dot(facing, wall) > 0.96f ? details.EdgesUnderfoot(c.Spot.Feet, wall, c.Spec.Yaw, SlideReach) : [])
                foreach (float off in new[] { 0f, 0.5f, -0.5f })
                    if (SlideTo(e.Slide + off) is { } p)
                        places.Add((p with { Mark = e.Point, MarkA = e.A, MarkB = e.B, MarkQuality = off == 0 ? e.Quality : e.Quality * 0.85f,
                            MarkNote = off == 0 ? e.Note : e.Note.Replace("on the", "just past the").Replace("just past", Vector3.Dot(along * off, MathUtil.Forward(0, c.Spec.Yaw)) > 0 ? "just past" : "just short of") }, e.Slide + off));

            if (c.Release is not null)
            {
                // moving throws: the same aim point, where it still lands from the marked place
                if (places.Select(p => Try(hull, c, p.spot, c.Ref.Point, (pt, y) => c.Ref with { Pitch = pt, Yaw = y, Dir = MathUtil.Forward(pt, y) }))
                        .OfType<Candidate>().MaxBy(x => x.Score) is { } m) made.Add(m);
                return made;
            }

            // 1. corners near the aim
            var eye = AimEye(c);
            float dist = Vector3.Distance(eye, c.Ref.Point);
            float wide = Math.Clamp(MathF.Atan2(4f, dist) / MathUtil.Deg, 0.6f, 2f);
            var marks = details.InAimWindow(eye, c.Spec.Pitch, c.Spec.Yaw, Circle(eye, c.Spec.Pitch, c.Spec.Yaw, wide), 4)
                .Concat(details.OutlineCorners(eye, c.Spec.Pitch, c.Spec.Yaw, wide, 8)).ToList();
            var slides = Enumerable.Range(-12, 25).Select(i => i * 0.5f).Select(s => (spot: SlideTo(s), at: s)).Where(x => x.spot is not null)
                .Select(x => (spot: x.spot!.Value, x.at)).ToList();
            foreach (var mark in marks)
            {
                Candidate? plain = null, marked = null;
                foreach (var (spot, _) in slides.Concat(places))
                {
                    if (cancelled()) return made;
                    var from = EyeAt(spot.Feet, c.Crouch);
                    var (p, y) = MathUtil.Angles(mark.Point - from);
                    if (Spec(spot, c.Spec.Tech, c.Spec.Click, p, y) is not { } spec || !Lands(spec)) continue;
                    // where two things overlap, the corner between them moves with the eye: look again from here
                    var seen = mark.Note.Contains("outlines") ? details.OutlineCorners(from, p, y, 0.2f).MinBy(Off)
                        : details.InAimWindow(from, p, y, Circle(from, p, y, 0.35f)).MinBy(Off);
                    float Off(Detail d) => MathUtil.AngleBetween(d.Point - from, mark.Point - from); // the same corner, not a better one beside it
                    if (seen is null) continue;
                    if (Try(hull, c, spot, seen.Point, (pt, yw) => SurfaceRef(from, pt, yw) is { } s
                            ? s with { Point = seen.Point, Score = 30f + 65f * seen.Quality, Note = s.Note.Replace("a texture detail", Article(seen.Note)) } : null) is not { } t) continue;
                    if (spot.Mark is null) { if (plain is null || t.Score > plain.Score) plain = t; }
                    else if (marked is null || t.Score > marked.Score) marked = t;
                }
                if (plain is not null) made.Add(plain);
                if (marked is not null) made.Add(marked);
            }

            // 2. edges underfoot: the aim is solved again from each, then looks for something to rest on
            // (each place next to an edge stays a candidate of its own: the engine has the last word on which of them lands)
            foreach (var (spot, _) in places)
            {
                if (cancelled()) return made;
                if (Again(spot) is not { } spec) continue;
                float robust = Robustness(hull, nade, spec, hit, spot.Feet, null);
                var from = EyeAt(spot.Feet, c.Crouch);
                if (robust < c.Robust * 0.6f || SurfaceRef(from, spec.Pitch, spec.Yaw) is not { } aim) continue;
                var (p0, v0) = model.Launch(spec);
                var solved = Scored(spot, aim, spec, Miss(hull.Run(nade, p0, v0).Position, target), robust, null, c.Crouch);
                if (AimAtDetail(hull, solved) is { } better) made.Add(better);
                if (details.OutlineCorners(from, spec.Pitch, spec.Yaw, 0.5f, 6).Select(d => Try(hull, solved, spot, d.Point, (pt, yw) => SurfaceRef(from, pt, yw) is { } s
                        ? s with { Point = d.Point, Score = 30f + 65f * d.Quality, Note = s.Note.Replace("a texture detail", Article(d.Note)) } : null))
                        .OfType<Candidate>().MaxBy(t => t.Score) is { } atCorner) made.Add(atCorner);
            }
            return made;

            bool Lands(ThrowSpec spec)
            {
                var (p0, v0) = model.Launch(spec);
                var r = hull.Run(nade, p0, v0);
                return r.Detonated && hit(r.Position);
            }

            Spot? SlideTo(float s)
            {
                var at = c.Spot.Feet + along * s;
                if (SpotFinder.StandZ(_player, at) is not { } z || MathF.Abs(z - c.Spot.Feet.Z) > 12f) return null;
                var feet = new Vector3(at.X, at.Y, z);
                if (Inside?.Invoke(feet) == false || !SpotFinder.Fits(_player, feet, 0.5f)) return null;
                if (SpotFinder.Gap(_player, feet, wall, 1.5f, out int touch) is not { } gap || touch < 2) return null;
                if (c.Spec.Tech.Jumps() && !SpotFinder.JumpClear(_player, feet, default, c.Spec.Tech.Crouched())) return null;
                var held = SpotFinder.Touch(_player, feet + wall * gap, wall);
                return new Spot(held with { Z = SpotFinder.StandZ(_player, held) ?? z }, SpotKind.Wall, wall);
            }

            // the aim that lands where the throw lands now, from a spot a few units away
            ThrowSpec? Again(Spot spot)
            {
                float p = c.Spec.Pitch, y = c.Spec.Yaw;
                const float h = 0.05f;
                for (int it = 0; it < 6; it++)
                {
                    if (Spec(spot, c.Spec.Tech, c.Spec.Click, p, y) is not { } spec || Fly(spec) is not { } at) return null;
                    if (hit(at)) return Middle(spec);
                    if (Fly(spec.WithAngles(p + h, y)) is not { } ap || Fly(spec.WithAngles(p, y + h)) is not { } ay) return null;
                    Vector2 e = Flat(at - home), jp = Flat(ap - at) / h, jy = Flat(ay - at) / h;
                    float det = jp.X * jy.Y - jy.X * jp.Y;
                    if (MathF.Abs(det) < 1e-3f) return null;
                    var step = new Vector2(-(jy.Y * e.X - jy.X * e.Y) / det, -(-jp.Y * e.X + jp.X * e.Y) / det);
                    if (step.Length() > 1f) step *= 1f / step.Length();
                    p += step.X; y = MathUtil.NormalizeYaw(y + step.Y);
                }
                return null;

                static Vector2 Flat(Vector3 q) => new(q.X, q.Y);
                Vector3? Fly(ThrowSpec s) { var (p0, v0) = model.Launch(s); var r = hull.Run(nade, p0, v0); return r.Detonated ? r.Position : null; }
            }

            // the solved aim is the first that lands, often at the rim of what lands: take the middle instead
            ThrowSpec Middle(ThrowSpec spec)
            {
                var from = EyeAt(spec.Feet, c.Crouch);
                var (p, y) = MathUtil.Angles(Window(nade, spec, from, hit).Aggregate(Vector3.Zero, (sum, q) => sum + Vector3.Normalize(q - from)));
                var m = spec.WithAngles(p, y);
                return Lands(m) ? m : spec;
            }
        }

        static List<Vector3> Circle(Vector3 eye, float pitch, float yaw, float deg)
            => Enumerable.Range(0, 16).Select(k => k * MathF.Tau / 16).Select(a => eye + MathUtil.Forward(pitch + deg * MathF.Sin(a), yaw + deg * MathF.Cos(a)) * 100f).ToList();

        Candidate StandOnDetail(FastSim hull, Candidate c)
        {
            // an aim that only exists from this exact spot (lines crossing in the view) can't move with the player
            if (c.Ref.Kind is RefKind.Crossing or RefKind.Intersection) return c;
            if (!SpotFinder.Fits(_player, c.Spot.Feet, -3f)) return c; // against something after all: not in the open
            var area = PosWindow(nade, c.Spec, c.Spot.Feet, c.Ref.Point, hit, crouch: c.Crouch);
            foreach (var d in details.OnFloor(c.Spot.Feet, model.EyeHeight, area))
            {
                var at = d.Point - MathUtil.Forward(0, c.Spec.Yaw) * Spot.LookDownAhead;
                if (SpotFinder.StandZ(_player, at) is not { } z) continue;
                var feet = new Vector3(at.X, at.Y, z);
                if (!SpotFinder.Fits(_player, feet)) continue;
                var spot = new Spot(feet, SpotKind.Free) { Mark = d.Point, MarkNote = d.Note, MarkQuality = d.Quality };
                if (Try(hull, c, spot, c.Ref.Point, (p, y) => c.Ref with { Pitch = p, Yaw = y, Dir = MathUtil.Forward(p, y) }) is { } moved) return moved;
            }
            return c;
        }
    }

    /// <summary>The aim that puts the crosshair's level line through one point and its upright line through another.</summary>
    public static (float pitch, float yaw) CrossAim(Vector3 eye, Vector3 level, Vector3 upright)
    {
        float yaw = MathUtil.Angles(upright - eye).yaw;
        var d = level - eye;
        var (sin, cos) = MathF.SinCos(yaw * MathUtil.Deg);
        return (MathF.Atan2(-d.Z, d.X * cos + d.Y * sin) / MathUtil.Deg, yaw);
    }

    /// <summary>Two candidates that are the same throw from the same spot, give or take a hair of aim.</summary>
    public static bool SameThrow(Candidate a, Candidate b)
        => a.Spot.Feet == b.Spot.Feet && a.Spec.Tech == b.Spec.Tech && a.Spec.Click == b.Spec.Click
           && MathF.Abs(a.Spec.Pitch - b.Spec.Pitch) < 0.2f && MathF.Abs(MathUtil.NormalizeYaw(a.Spec.Yaw - b.Spec.Yaw)) < 0.2f
           && MathF.Abs((a.Release?.Dist ?? 0) - (b.Release?.Dist ?? 0)) < 4f && MathF.Abs((a.Step?.Left ?? 0) - (b.Step?.Left ?? 0)) < 4f;

    private ThrowSpec? Spec(Spot spot, Technique tech, Click click, float pitch, float yaw, float? release = null)
        => From(_player, model, spot.Feet, tech, click, pitch, yaw, release ?? cfg.RunUpDistance, Lowered);

    /// <summary>
    /// The throw of a player who starts at these feet. Moving ones run straight ahead from there and jump, or let go, after
    /// <paramref name="dist"/>; null when something is in the way.
    /// </summary>
    public static ThrowSpec? From(Bvh _player, ThrowModel model, Vector3 start, Technique tech, Click click, float pitch, float yaw, float dist, Func<Vector3, float> lowered)
    {
        var feet = start;
        float? speed = null;
        if (model.MoveSpeed(tech) > 0)
        {
            // jump (and release) where the cue is crossed, at the speed reached by then; the throw uses the state
            // 0.1 s later, that much further along
            var fwd = MathUtil.Forward(0, yaw);
            var (v, latch) = model.Release(tech, dist);
            if (!PathClear(_player, start, fwd, latch) || !PathRoom(_player, start, yaw, latch)) return null;
            var jumpAt = start + fwd * dist;
            if (SpotFinder.StandZ(_player, jumpAt) is not { } z || MathF.Abs(z - start.Z) > 18f) return null;
            var rel = start + fwd * latch;
            if (!tech.Jumps()) // still on the ground
            {
                if (SpotFinder.StandZ(_player, rel) is not { } on || MathF.Abs(on - z) > 18f) return null;
                z = on;
            }
            feet = new Vector3(rel.X, rel.Y, z); // in the air at the latch; the eye rise is in the launch
            speed = v;
            if (tech.Jumps() && !SpotFinder.JumpClear(_player, new Vector3(jumpAt.X, jumpAt.Y, z), fwd * v, false)) return null;
        }
        return new ThrowSpec(feet, pitch, yaw, tech, click) { Speed = speed, Lowered = tech.Jumps() ? 0 : lowered(feet) };
    }

    /// <summary>
    /// The first surface the player sees along a ray: the collision mesh, or something in front of it that only the
    /// textures know (loose: a hanging lamp, a sign; no collision, but as good to aim at).
    /// </summary>
    private bool Seen(Vector3 eye, Vector3 dir, out float dist, out Vector3 normal, out bool loose)
    {
        loose = false;
        bool solid = _sight.Raycast(eye, dir, AimRefFinder.MaxDistance, out dist, out normal);
        if (details is null || !details.See(eye, dir, solid ? dist : AimRefFinder.MaxDistance, out float d, out var n) || (solid && d > dist - 4f)) return solid;
        dist = d; normal = n; loose = true;
        return true;
    }

    /// <summary>
    /// The surface the crosshair rests on, as an aim point: the player puts the crosshair on a texture detail there
    /// (null when the crosshair points at the sky: nothing to line up on, unless <paramref name="sky"/> asks for those
    /// too, for the marks on the full-screen crosshair).
    /// </summary>
    public AimRef? SurfaceRef(Vector3 eye, float pitch, float yaw, bool sky = false)
    {
        var dir = MathUtil.Forward(pitch, yaw);
        if (!Seen(eye, dir, out float d, out var n, out bool loose))
            return !sky ? null : new AimRef(RefKind.Surface, dir, pitch, yaw, eye + dir * 1000f, 5f, "a texture detail in the sky", default, default, default, default, 0f) { Sky = true };
        var at = eye + dir * d;
        string what = loose ? "object" : MathF.Abs(n.Z) < 0.5f ? "wall" : n.Z > 0 ? "floor" : "ceiling";
        // walls face the player and are textured with large bricks, stones and panels; near ones show detail best
        float score = what switch { "wall" or "object" => 55f, "floor" => 40f, _ => 30f } - MathF.Min(20f, d / 200f);
        float facing = MathF.Abs(Vector3.Dot(n, dir)); // grazing surfaces smear texture details
        score *= 0.5f + 0.5f * facing;
        return new AimRef(RefKind.Surface, dir, pitch, yaw, at, MathF.Max(5f, score),
            $"a texture detail on the {what} {d:0} u away", default, default, default, default, 0f);
    }

    /// <summary>
    /// Outline of the aims that still land in the target, around a lineup's aim: 16 directions, each walked outward
    /// at 0.05° until the first miss (max 1.5°). Returned as points on the surfaces the crosshair rests on.
    /// </summary>
    public List<Vector3> Window(NadeType nade, ThrowSpec spec, Vector3 eye, Func<Vector3, bool> hit)
    {
        var sim = new FastSim(bvh) { FireStart = true };
        var pts = new List<Vector3>();
        var centre = MathUtil.Forward(spec.Pitch, spec.Yaw);
        float depth = Seen(eye, centre, out float d0, out _, out _) ? d0 : 2000f;
        for (int k = 0; k < 16; k++)
        {
            float a = k * MathF.Tau / 16, r = 0f;
            for (float t = 0.05f; t <= 1.5f; t += 0.05f)
            {
                var (p0, v0) = model.Launch(spec.WithAngles(spec.Pitch + t * MathF.Sin(a), spec.Yaw + t * MathF.Cos(a)));
                var res = sim.Run(nade, p0, v0);
                if (!res.Detonated || !hit(res.Position)) break;
                r = t;
            }
            r = MathF.Max(r, 0.02f);
            var dir = MathUtil.Forward(spec.Pitch + r * MathF.Sin(a), spec.Yaw + r * MathF.Cos(a));
            float d = Seen(eye, dir, out float seen, out _, out _) ? seen : depth;
            pts.Add(eye + dir * MathF.Min(d, depth * 1.5f));
        }
        return pts;
    }

    /// <summary>
    /// Outline of where the player can stand and still land it while aiming at the marked point (a texture detail
    /// stays where it is; from a shifted spot the crosshair on it means other angles). 16 directions around the
    /// standing spot, walked outward 0.5 u at a time until the first miss, a wall, or <paramref name="max"/>. A moving
    /// throw keeps its run-up, straight ahead along the new aim. Returned as floor points around <paramref name="stand"/>.
    /// </summary>
    public List<Vector3> PosWindow(NadeType nade, ThrowSpec spec, Vector3 stand, Vector3 aimPoint, Func<Vector3, bool> hit,
        float max = 24f, bool crouch = false)
        => PosWindow(bvh, _player, model, nade, spec, stand, aimPoint, hit, max, crouch);

    public static List<Vector3> PosWindow(Bvh bvh, Bvh player, ThrowModel model, NadeType nade, ThrowSpec spec, Vector3 stand,
        Vector3 aimPoint, Func<Vector3, bool> hit, float max = 24f, bool crouch = false)
    {
        var sim = new FastSim(bvh) { FireStart = true };
        var pts = new List<Vector3>();
        float run = MathUtil.Horizontal(spec.Feet - stand);
        float StandFloor(Vector3 at) => SpotFinder.StandZ(player, at) ?? float.NaN;
        float baseFloor = StandFloor(stand);
        if (float.IsNaN(baseFloor)) baseFloor = stand.Z;
        float releaseDz = spec.Feet.Z - baseFloor;

        bool Lands(Vector3 feet)
        {
            float low = Camera.Lowered(player, feet);
            var (pitch, yaw) = MathUtil.Angles(aimPoint - (feet + new Vector3(0, 0, EyeOf(crouch) - low)));
            var release = feet;
            if (run > 0)
            {
                if (PathCaught(player, feet, MathUtil.Forward(0, yaw), run)) return false;
                release = feet + MathUtil.Forward(0, yaw) * run;
                float rf = StandFloor(release);
                release.Z = float.IsNaN(rf) ? feet.Z : rf;
                if (!spec.Tech.Jumps()) low = Camera.Lowered(player, release);
            }
            release.Z += releaseDz;
            var (p0, v0) = model.Launch(new ThrowSpec(release, pitch, yaw, spec.Tech, spec.Click) { Speed = spec.Speed, Lowered = spec.Tech.Jumps() ? 0 : low });
            var res = sim.Run(nade, p0, v0);
            return res.Detonated && hit(res.Position);
        }

        for (int k = 0; k < 16; k++)
        {
            float a = k * MathF.Tau / 16, r = 0f;
            var dir = new Vector3(MathF.Cos(a), MathF.Sin(a), 0);
            for (float t = 0.5f; t <= max; t += 0.5f)
            {
                var at = stand + dir * t;
                float floor = StandFloor(at);
                if (float.IsNaN(floor)) break;
                var feet = new Vector3(at.X, at.Y, floor);
                if (!SpotFinder.Fits(player, feet, 0.02f)) break; // a wall: you can't stand there
                if (!Lands(feet)) break;
                r = t;
            }
            var edge = stand + dir * MathF.Max(r, 0.25f);
            if (r == 0f && !SpotFinder.Fits(player, edge, 0.02f)) edge = stand + dir * 0.03f; // flush with a wall: the outline ends there
            pts.Add(new Vector3(edge.X, edge.Y, player.FloorBelow(edge + new Vector3(0, 0, 18), 64f) ?? stand.Z)); // drawn on the ground itself
        }
        return pts;
    }

    /// <summary>
    /// Room to run: the whole player box, from just above a step to the head, moves along the run-up without touching
    /// anything. The box itself is moved, not rays along its sides: next to a wall the outer ray of a slanted run starts
    /// behind that wall and never meets it. Half a unit of slack: over a run-up that is a slide nobody notices.
    /// </summary>
    public static bool PathClear(Bvh bvh, Vector3 feet, Vector3 fwd, float dist)
    {
        const float low = SpotFinder.StepHeight + 0.25f, high = 71.5f, half = SpotFinder.HalfWidth - 0.5f;
        return !bvh.SweepBox(feet + new Vector3(0, 0, (low + high) / 2), new Vector3(half, half, (high - low) / 2), fwd, dist + 0.5f, out _, out _);
    }

    /// <summary>
    /// Does something ahead catch the player on the way? Without the slack of <see cref="PathClear"/>: a corner that sticks out
    /// a hair into the way stops them or pushes them aside. Walls they go along or away from don't count.
    /// </summary>
    public static bool PathCaught(Bvh bvh, Vector3 feet, Vector3 fwd, float dist, Vector3 ahead = default)
    {
        const float low = SpotFinder.StepHeight + 0.25f, high = 71.5f, half = SpotFinder.HalfWidth - 0.02f;
        return bvh.SweepBox(feet + new Vector3(0, 0, (low + high) / 2), new Vector3(half, half, (high - low) / 2), fwd, dist, out _, out _, ahead == default ? fwd : ahead);
    }

    private const float RoomYaw = 1.5f, RoomShift = 2f;

    /// <summary>
    /// Room for a run-up as people make it: a little askew, and from a little further along the wall, nothing catches them either.
    /// Cache, 2026-12-27: a run that passed the corner of a concrete block with 0.03 u to spare; the user got stuck on it.
    /// Where the player touches something, they are held in that direction and can't be off.
    /// </summary>
    public static bool PathRoom(Bvh bvh, Vector3 start, float yaw, float dist)
    {
        var ahead = MathUtil.Forward(0, yaw);
        Vector3 right = MathUtil.Forward(0, yaw - RoomYaw), left = MathUtil.Forward(0, yaw + RoomYaw), beside = new(-ahead.Y, ahead.X, 0);
        // along a wall they can't drift into it
        bool leftFree = SpotFinder.Fits(bvh, start + beside * 0.5f, 0.05f), rightFree = SpotFinder.Fits(bvh, start - beside * 0.5f, 0.05f);
        bool Caught(Vector3 from) => rightFree && PathCaught(bvh, from, right, dist, ahead) || leftFree && PathCaught(bvh, from, left, dist, ahead);
        if (Caught(start)) return false;
        foreach (var axis in (ReadOnlySpan<Vector3>)[Vector3.UnitX, Vector3.UnitY])
        {
            Vector3 a = start + axis * RoomShift, b = start - axis * RoomShift;
            bool blockedA = Caught(a), blockedB = Caught(b);
            if ((blockedA || blockedB) && SpotFinder.Fits(bvh, a, 0.05f) && SpotFinder.Fits(bvh, b, 0.05f)) return false;
        }
        return true;
    }

    /// <summary>
    /// Release cues for a moving throw lined up on a spot: the run-up distances where the crosshair (fixed view
    /// direction, eye moving forward) crosses an edge: onto or off the sky, over the edge of a nearer surface, or
    /// across a crease between two surfaces. Nearer edges sweep past faster, so they give sharper timing.
    /// </summary>
    /// <summary>The line to draw for a release cue: the map's edge there, or for something only drawn (an air conditioner) what is seen around the crosshair.</summary>
    public (Vector3 a, Vector3 b)? EdgeLine(Vector3 spotFeet, float pitch, float yaw, Cue cue)
        => cue.A is { } a && cue.B is { } b ? (a, b) : MathUtil.Forward(0, yaw) is var ahead && cue.Look(pitch, yaw) is var (p, y) ? EdgeLine(RunEye(spotFeet, ahead), ahead, p, y, cue.Dist, cue.Point) : null;

    /// <summary>The same for the end of a side-step.</summary>
    public (Vector3 a, Vector3 b)? EdgeLine(SideStep step, float pitch, float yaw)
    {
        var fwd = MathUtil.Forward(0, yaw);
        var dir = new Vector3(-fwd.Y, fwd.X, 0) * MathF.Sign(step.Left);
        return EdgeLine(EyeAt(step.Start, false) - dir * MathF.Abs(step.Left), dir, pitch, yaw, MathF.Abs(step.Left), step.Cue.Point);
    }

    private (Vector3 a, Vector3 b)? EdgeLine(Vector3 eye0, Vector3 fwd, float pitch, float yaw, float dist, Vector3 point)
    {
        var far = Vector3.Distance(eye0 + fwd * dist, point);
        var line = EdgeTrace.Find(features, _sight, point, MathUtil.Forward(pitch, yaw), far, fwd);
        // an edge beside the crossing is a second choice
        if (line is { } l && EdgeTrace.Off(l.A, l.B, point) < far * MathF.Tan(0.4f * MathUtil.Deg)) return line;
        return SeenEdge(eye0, fwd, pitch, yaw, dist, point) ?? line;
    }

    /// <summary>
    /// Probes a small circle of view directions around the crosshair and finds where the view changes from "before" to
    /// "after": two crossings about opposite each other, both as far away as the cue, give the line.
    /// </summary>
    private (Vector3 a, Vector3 b)? SeenEdge(Vector3 eye0, Vector3 fwd, float pitch, float yaw, float dist, Vector3 point)
    {
        var dir = MathUtil.Forward(pitch, yaw);
        (bool hit, float d, Vector3 n) Probe(Vector3 e, Vector3 v)
            => Seen(e, v, out float dd, out var nn, out _) && dd < 4000f ? (true, dd, nn) : (false, 0, default);
        static bool Change((bool hit, float d, Vector3 n) a, (bool hit, float d, Vector3 n) b)
            => a.hit != b.hit || (a.hit && (MathF.Abs(a.d - b.d) > 24f || Vector3.Dot(a.n, b.n) < 0.8f));
        // "before": just short of the release; the eye stays at the release for the circle
        var before = Probe(eye0 + fwd * (dist - 1f), dir);
        var eye = eye0 + fwd * dist;
        var centre = Probe(eye, dir);
        if (!before.hit && !centre.hit) return null;
        float range = MathF.Min(before.hit ? before.d : 1500f, centre.hit ? centre.d : 1500f);
        float rad = Math.Clamp(MathF.Atan2(12f, range) * 180f / MathF.PI, 0.4f, 3f);
        const int N = 48;
        var side = new bool[N];
        var dirs = new Vector3[N];
        for (int i = 0; i < N; i++)
        {
            float a = i * MathF.Tau / N;
            dirs[i] = MathUtil.Forward(pitch + rad * MathF.Sin(a), yaw + rad * MathF.Cos(a));
            side[i] = Change(before, Probe(eye, dirs[i]));
        }
        var hits = new List<Vector3>();
        for (int i = 0; i < N; i++)
        {
            int j = (i + 1) % N;
            if (side[i] == side[j]) continue;
            Vector3 lo = dirs[i], hi = dirs[j];
            bool loSide = side[i];
            for (int k = 0; k < 10; k++)
            {
                var mid = Vector3.Normalize(lo + hi);
                if (Change(before, Probe(eye, mid)) == loSide) lo = mid; else hi = mid;
            }
            var pa = Probe(eye, lo); var pb = Probe(eye, hi);
            float dd = !pa.hit ? pb.d : !pb.hit ? pa.d : MathF.Min(pa.d, pb.d);
            if (MathF.Abs(dd - Vector3.Distance(eye, point)) < 24f) hits.Add(eye + Vector3.Normalize(lo + hi) * dd);
        }
        (Vector3 a, Vector3 b)? best = null;
        float straight = -0.8f;
        for (int i = 0; i < hits.Count; i++)
            for (int j = i + 1; j < hits.Count; j++)
                if (Vector3.Dot(Vector3.Normalize(hits[i] - point), Vector3.Normalize(hits[j] - point)) is var c && c < straight) { straight = c; best = (hits[i], hits[j]); }
        return best;
    }

    public List<Cue> ReleaseCues(Vector3 spotFeet, float pitch, float yaw, bool objects = false)
    {
        var ahead = MathUtil.Forward(0, yaw);
        var eye0 = RunEye(spotFeet, ahead);
        return CrossedCues(eye0, ahead, pitch, yaw, MinRunUp, MaxRunUp, TextureCueMax, objects).Where(c => InTime(eye0, ahead, pitch, yaw, c, LeadMiddle)).ToList();
    }

    /// <summary>
    /// How long before the throw the edge has to be on the screen and in sight, in units of the run (running: 245 u/s): 80 u for one that is
    /// watched out on the full-screen crosshair, 40 u for one that comes to the middle, where the player looks anyway.
    /// Until 2026-12-22 only the moment itself counted: looking almost straight up, a line came into view from below 0.2 s before the throw.
    /// </summary>
    private const float LeadBig = 80f, LeadMiddle = 40f;
    /// <summary>The part of a 16:9 screen where something can be watched, as shares of the distance to it (half of it is 1.33 wide and 0.75 high).</summary>
    private const float ScreenX = 1.2f, ScreenY = 0.68f;

    private bool InTime(Vector3 eye0, Vector3 ahead, float pitch, float yaw, Cue cue, float lead)
    {
        var view = new BigCrosshair.View(pitch, yaw);
        for (float back = 20f; back <= lead; back += 20f)
        {
            float s = MathF.Max(0, cue.Dist - back);
            if (!OnScreen(view, eye0 + ahead * s, cue.Point) || !InSight(eye0 + ahead * s, cue.Point)) return false;
            if (s == 0) break;
        }
        return true;
    }

    private static bool OnScreen(BigCrosshair.View view, Vector3 eye, Vector3 at)
    {
        var o = at - eye;
        float z = Vector3.Dot(o, view.F);
        return z > 1f && MathF.Abs(Vector3.Dot(o, view.Right)) < ScreenX * z && MathF.Abs(Vector3.Dot(o, view.Up)) < ScreenY * z;
    }

    /// <summary>Nothing in front of a point on an edge, neither solid nor only drawn.</summary>
    private bool InSight(Vector3 eye, Vector3 at)
    {
        var o = at - eye;
        float l = o.Length(), slack = MathF.Max(3f, l * 0.01f);
        if (l <= slack) return true;
        return _sight.Raycast(eye, o / l, l - slack) is null && (details is null || !details.See(eye, o / l, l - slack, out _, out _));
    }

    /// <summary>How far the eye has moved when the horizontal line of the full-screen crosshair reaches a point.</summary>
    private static float LevelAt(Vector3 eye0, Vector3 ahead, float pitch, float yaw, Vector3 point)
    {
        var up = new BigCrosshair.View(pitch, yaw).Up;
        float per = Vector3.Dot(ahead, up);
        return MathF.Abs(per) < 0.05f ? -1f : Vector3.Dot(point - eye0, up) / per;
    }

    /// <summary>The corner as something to throw at: when the horizontal line of the full-screen crosshair reaches it. The line drawn lies as that one does then.</summary>
    private Cue? LevelCue(Vector3 spotFeet, float pitch, float yaw, Vector3 corner, string note)
    {
        var ahead = MathUtil.Forward(0, yaw);
        var eye0 = RunEye(spotFeet, ahead);
        float d = LevelAt(eye0, ahead, pitch, yaw, corner);
        if (d is < MinRunUp or > MaxRunUp) return null;
        var view = new BigCrosshair.View(pitch, yaw);
        var o = corner - (eye0 + ahead * d);
        float z = Vector3.Dot(o, view.F), far = o.Length();
        if (z < 20f) return null;
        float deg = MathF.Atan2(Vector3.Dot(o, view.Right), z) / MathUtil.Deg;
        // how fast it comes to the line: only what moves up or down on the screen counts
        if (MathF.Abs(deg) > LevelReach || MathF.Abs(Vector3.Dot(ahead, view.Up)) / far / MathUtil.Deg < TickSweep) return null;
        var half = view.Right * (far * MathF.Tan(LevelBar * MathUtil.Deg));
        var cue = new Cue(d, corner, note, corner - half, corner + half) { OnLevel = deg };
        return InTime(eye0, ahead, pitch, yaw, cue, LeadBig) && InSight(eye0 + ahead * d, corner) ? cue : null;
    }

    /// <summary>How far out on the horizontal line a corner may be, how much of the line is drawn to each side of it (degrees), and how far away corners are looked for.</summary>
    private const float LevelReach = 32f, LevelBar = 1.5f, CornerFar = 1000f;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Vector3, List<int>> _cornersSeen = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(Vector3, int), Vector3?> _cornerDrawn = new();

    /// <summary>
    /// Corners of the map that the horizontal line of the full-screen crosshair reaches on the run, clear to see from the spot on: the player
    /// can pick them out before setting off. Only corners that stand out in the picture, nearest to the wanted run-up first.
    /// </summary>
    public List<Cue> LevelCues(Vector3 spotFeet, float pitch, float yaw, float run, float reach, int max)
    {
        if (details is null) return [];
        var ahead = MathUtil.Forward(0, yaw);
        var eye0 = RunEye(spotFeet, ahead);
        var near = _cornersSeen.GetOrAdd(spotFeet, _ => Enumerable.Range(0, features.Vertices.Count)
            .Where(v => features.ByVertex[v].Count >= 2 && Vector3.DistanceSquared(features.Vertices[v], eye0) < CornerFar * CornerFar && InSight(eye0, features.Vertices[v])).ToList());
        var res = new List<Cue>();
        foreach (var (v, cue) in near.Select(v => (v, cue: MathF.Abs(LevelAt(eye0, ahead, pitch, yaw, features.Vertices[v]) - run) <= reach
                     ? LevelCue(spotFeet, pitch, yaw, features.Vertices[v], CornerNote) : null)).Where(c => c.cue is not null)
                     .OrderBy(c => MathF.Abs(c.cue!.Dist - run) + 0.6f * MathF.Abs(c.cue.OnLevel!.Value)))
        {
            var drawn = _cornerDrawn.GetOrAdd((spotFeet, v), _ =>
            {
                var eye = eye0 + ahead * cue!.Dist;
                var (p, y) = MathUtil.Angles(cue.Point - eye);
                var best = details.OutlineCorners(eye, p, y, 0.5f, 3, plain: true).Where(c => Vector3.Distance(c.Point, cue.Point) < MathF.Max(3f, cue.Dist * 0.03f))
                    .OrderByDescending(c => c.Quality).FirstOrDefault();
                if (best is not null && best.Quality * details.Unique(eye, best.Point) >= CornerClear) return best.Point;
                return AtOutline(eye, cue.Point) ? cue.Point : null;
            });
            if (drawn is not { } at || res.Any(r => Vector3.Distance(r.Point, at) < 4f)) continue;
            if (LevelCue(spotFeet, pitch, yaw, at, CornerNote) is not { } exact) continue;
            res.Add(exact);
            if (res.Count >= max) break;
        }
        return res;
    }

    /// <summary>
    /// A joint in an outline (two panels of a metal sheet one above the other, seen against what is behind them): no corner of its own, but
    /// the outline is clear to see and the line drawn there shows the height.
    /// </summary>
    private bool AtOutline(Vector3 eye, Vector3 at)
    {
        var (pitch, yaw) = MathUtil.Angles(at - eye);
        var right = new BigCrosshair.View(pitch, yaw).Right;
        float far = Vector3.Distance(eye, at);
        // -1: on the thing itself, 1: well behind it
        int Side(float deg)
        {
            var dir = Vector3.Normalize(at - eye + right * (far * MathF.Tan(deg * MathUtil.Deg)));
            if (!details!.See(eye, dir, 8000f, out float d, out _)) return 1;
            return d > far * 1.15f + 8f ? 1 : MathF.Abs(d - far) < far * 0.06f + 3f ? -1 : 0;
        }
        return Side(0.4f) * Side(-0.4f) < 0 && Side(1f) * Side(-1f) < 0;
    }

    private const string CornerNote = "the marked corner";
    private const float CornerClear = 0.3f;

    /// <summary>A mark has to sweep past the edge at least this fast (degrees per unit run), or the moment is a guess.</summary>
    private const float TickSweep = 0.03f;
    /// <summary>How much longer or shorter the run may get when the aim moves onto a mark.</summary>
    private const float TickSlack = 40f;
    /// <summary>Looking for a mark that says when to throw: edges crossed this close to the run-up of a throw that lands, so many of them, so many kept.</summary>
    private const float MarkReach = 60f;
    private const int MarksTried = 8, MarksKept = 4;

    /// <summary>
    /// The same for the marks of the full-screen crosshair (1x to 3x and 1y to 3y both ways, or only one of them): where they cross an edge of the map.
    /// For aims into the open sky, where the middle of the crosshair crosses nothing.
    /// </summary>
    public List<Cue> TickCues(Vector3 spotFeet, float pitch, float yaw, (bool Level, int N)? only = null)
    {
        var ahead = MathUtil.Forward(0, yaw);
        var eye0 = RunEye(spotFeet, ahead);
        var res = new List<Cue>();
        foreach (var tick in BigCrosshair.Ticks)
        {
            if (only is { } o && o != tick) continue;
            var (p, y) = new Cue(0, default, "") { Tick = tick }.Look(pitch, yaw);
            var dir = MathUtil.Forward(p, y);
            float sweep = Vector3.Cross(dir, ahead).Length() / MathUtil.Deg;
            foreach (var cue in CrossedCues(eye0, ahead, p, y, MinRunUp, MaxRunUp, 0f))
            {
                float far = Vector3.Distance(eye0 + ahead * cue.Dist, cue.Point);
                if (sweep / far < TickSweep || !InTime(eye0, ahead, pitch, yaw, cue, LeadBig) || EdgeTrace.OnlyAlong(features, cue.Point, dir, far, ahead)) continue;
                res.Add(cue with { Tick = tick, Note = cue.Note.Replace("(crosshair", "(the mark") });
            }
        }
        return res;
    }

    /// <summary>The edges the crosshair crosses while the eye moves along <paramref name="fwd"/>, the view fixed.</summary>
    private List<Cue> CrossedCues(Vector3 eye0, Vector3 fwd, float pitch, float yaw, float from, float to, float texturesTo, bool objects = false)
    {
        var dir = MathUtil.Forward(pitch, yaw);
        (bool hit, float d, Vector3 n) Probe(float s)
        {
            // objects: also what is only drawn, without collision (an air conditioner, a lamp)
            if (objects) return Seen(eye0 + fwd * s, dir, out float od, out var on, out _) && od < 4000f ? (true, od, on) : (false, 0, default);
            bool h = _sight.Raycast(eye0 + fwd * s, dir, 1500f, out float dd, out var nn);
            return (h, dd, nn);
        }
        bool Change((bool hit, float d, Vector3 n) a, (bool hit, float d, Vector3 n) b)
            => a.hit != b.hit || (a.hit && (MathF.Abs(a.d - b.d) > 24f || Vector3.Dot(a.n, b.n) < 0.8f));
        static string What(Vector3 n) => MathF.Abs(n.Z) < 0.5f ? "wall" : n.Z > 0 ? "floor" : "ceiling";

        var cues = new List<Cue>();
        var prev = Probe(from);
        // 1 u steps while still speeding up (the speed, and so the landing, changes fast there), then 2 u
        static float Step(float s) => s < 32f ? 1f : 2f;
        for (float s = from + Step(from); s <= to; s += Step(s))
        {
            var cur = Probe(s);
            if (Change(prev, cur))
            {
                float lo = s - Step(s - 1f), hi = s;
                var a = prev;
                for (int i = 0; i < 8; i++)
                {
                    float mid = (lo + hi) / 2;
                    var m = Probe(mid);
                    if (Change(a, m)) hi = mid; else { lo = mid; a = m; }
                }
                var b = Probe(hi);
                // the edge itself: the nearer of the two surfaces, at the moment of crossing
                var near = !a.hit ? b : !b.hit ? a : a.d <= b.d ? a : b;
                var at = eye0 + fwd * hi + dir * near.d;
                string note = !a.hit ? $"the edge of the {What(b.n)} against the sky (crosshair leaves the sky)"
                    : !b.hit ? $"the edge of the {What(a.n)} against the sky (crosshair reaches the sky)"
                    : MathF.Abs(a.d - b.d) > 24f ? $"the edge of the nearer {What(near.n)}"
                    : $"the edge between the {What(a.n)} and the {What(b.n)}";
                if (near.d <= 1200f) cues.Add(new Cue(hi, at, note));
                s += 6f; // one cue per edge
                cur = Probe(s);
            }
            prev = cur;
        }
        // lines in the textures, early in the run (later the speed no longer changes and the map's edges do)
        if (details is not null)
            foreach (var l in details.LinesCrossed(eye0, pitch, yaw, from, texturesTo, fwd))
                if (cues.All(c => MathF.Abs(c.Dist - l.Dist) > 3f)) cues.Add(new Cue(l.Dist, l.Point, l.Note, l.A, l.B));
        cues.Sort((a, b) => a.Dist.CompareTo(b.Dist));
        return cues;
    }

    /// <summary>
    /// An edge that runs the way the crosshair moves is slid along, not crossed: a hair to the side it comes much earlier or never,
    /// and its line runs away from the player. No good for telling when to jump, and neither is a crossing without any line to show.
    /// Judged by the line that will be drawn.
    /// </summary>
    private bool NoLine(Vector3 start, float pitch, float yaw, Cue cue)
        => cue.A is null && cue.Look(pitch, yaw) is var (p, y) && !Across(EdgeLine(start, pitch, yaw, cue), p, y, MathUtil.Forward(0, yaw)); // lines in the textures are only taken when they lie across

    /// <summary>The same for the line that ends a side-step.</summary>
    private bool NoLine(SideStep step, float pitch, float yaw)
        => step.Cue.A is null && !Across(EdgeLine(step, pitch, yaw), pitch, yaw, MathUtil.Forward(0, yaw + 90f));

    private static bool Across((Vector3 a, Vector3 b)? line, float pitch, float yaw, Vector3 move)
        => line is { } l && EdgeTrace.Along(l.a, l.b, MathUtil.Forward(pitch, yaw), move) <= EdgeTrace.MostAlong;

    /// <summary>A few of the crossings, spread over the run: the first ones all come while still speeding up.</summary>
    private static IEnumerable<Cue> Moments(List<Cue> cues, int max)
        => cues.Count <= max ? cues : Enumerable.Range(0, max).Select(i => cues[i * (cues.Count - 1) / (max - 1)]).Distinct();
}
