using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Model;
using UtilityFinder.Sim;
using UtilityFinder.Util;

namespace UtilityFinder.Search;

/// <summary>
/// Round-start timing. Time 0 = end of freeze time. Spawns are random, so every time is a range
/// (earliest .. latest over the side's spawn points). The walkable areas only tell which places are near; the times are
/// those of the way a player really runs (<see cref="RunPath"/>): over the middles of the areas it is 30 to 37% longer.
/// </summary>
public sealed class Timing
{
    public bool Known { get; private init; }
    public string Note { get; private init; } = "";

    /// <summary>Reference time the nade is judged against (smoke: own team first sees the smoke point;
    /// others: enemy arrival).</summary>
    public float RefEarliest { get; private init; }
    public float RefLatest { get; private init; }

    /// <summary>Extra info shown on the HUD (smoke: enemy first LOS to the smoke point).</summary>
    public float OtherEarliest { get; private init; } = float.NaN;
    public float OtherLatest { get; private init; } = float.NaN;

    private List<float[]> _ownFields = [];
    private List<Vector3> _own = [];
    private Bvh? _solid;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, Vector3), float> _ways = new();
    private NavGraph? _nav;
    private UtilityFinderConfig _cfg = new();
    private NadeType _nade;

    public static Timing Unknown(string why) => new() { Known = false, Note = why };

    public static Timing Build(SearchSetup s, MapStore map, List<Vector3> tSpawns, List<Vector3> ctSpawns, UtilityFinderConfig cfg)
    {
        var nav = map.Nav;
        if (nav is null) return Unknown("No nav data for this map — spawn timing unavailable.");
        var own = s.Side == Side.T ? tSpawns : ctSpawns;
        var enemy = s.Side == Side.T ? ctSpawns : tSpawns;
        if (own.Count == 0 || enemy.Count == 0) return Unknown("No spawn points found on this map.");
        if (s.Target is null) return Unknown("No target.");

        var ownFields = own.Select(nav.DistancesFrom).ToList();
        var enemyFields = enemy.Select(nav.DistancesFrom).ToList();
        float speed = cfg.RunSpeed;
        var target = s.Target.Value.V3();

        // per spawn the ways to the few nearest of these areas, not two beside each other; on the way there, until `there` says so
        (float, float) Range(List<float[]> fields, List<Vector3> spawns, IReadOnlyList<int> areas, Func<Vector3, bool>? there = null)
        {
            if (areas.Count == 0) return (float.NaN, float.NaN);
            var tasks = new List<(int spawn, int area)>();
            for (int i = 0; i < fields.Count; i++)
            {
                var few = new List<int>();
                foreach (int a in areas.Where(a => float.IsFinite(fields[i][a])).OrderBy(a => fields[i][a]))
                {
                    if (few.Count == 3) break;
                    if (few.All(b => Vector3.Distance(nav.Centers[a], nav.Centers[b]) > 200f)) few.Add(a);
                }
                tasks.AddRange(few.Select(a => (i, a)));
            }
            var took = new (int spawn, float time)[tasks.Count];
            Parallel.For(0, tasks.Count, Few, k =>
            {
                var (i, a) = tasks[k];
                var way = map.PlayerBvh is { } solid ? RunPath.Find(nav, solid, spawns[i], nav.Centers[a]) : null;
                float dist = way is null ? fields[i][a] : there is null ? way.Length : way.Until(map.PlayerBvh!, there);
                took[k] = (i, RunPath.Seconds(dist, speed));
            });
            var perSpawn = took.GroupBy(t => t.spawn).Select(g => g.Min(t => t.time)).ToList();
            return perSpawn.Count == 0 ? (float.NaN, float.NaN) : (perSpawn.Min(), perSpawn.Max());
        }

        List<int> LosAreas(Vector3 point)
        {
            var list = new List<int>();
            var bvh = map.SightBvh;
            for (int i = 0; i < nav.Count; i++)
            {
                var eye = nav.Centers[i] + new Vector3(0, 0, 64f);
                if (bvh is null) { if (Vector3.Distance(eye, point) < 600) list.Add(i); }
                else if (Sees(bvh, eye, point)) list.Add(i);
            }
            return list;
        }

        float re, rl, oe = float.NaN, ol = float.NaN;
        string note;
        switch (s.Nade)
        {
            case NadeType.Smoke:
            {
                var los = LosAreas(target);
                Func<Vector3, bool>? seen = map.SightBvh is { } sight ? at => Sees(sight, at + new Vector3(0, 0, 64f), target) : null;
                (re, rl) = Range(ownFields, own, los, seen);
                (oe, ol) = Range(enemyFields, enemy, los, seen);
                note = map.Bvh is null ? "No collision data: sightlines approximated by distance." : "";
                break;
            }
            case NadeType.Flash when s.FlashViews.Count > 0:
            {
                var areas = s.FlashViews.Select(v => nav.Nearest(v.Eye.V3() - new Vector3(0, 0, 64))).Where(a => a >= 0).Distinct().ToList();
                (re, rl) = Range(enemyFields, enemy, areas);
                note = "";
                break;
            }
            default:
            {
                var near = Enumerable.Range(0, nav.Count).Where(i =>
                {
                    var d = nav.Centers[i] - target;
                    return MathUtil.Horizontal(d) <= cfg.EnemyAreaRadius && MathF.Abs(d.Z) < 120f;
                }).ToList();
                if (near.Count == 0) near = [nav.Nearest(target)];
                (re, rl) = Range(enemyFields, enemy, near);
                note = "";
                break;
            }
        }

        if (!float.IsFinite(re)) return Unknown("Could not compute a reference time (target not reachable on the nav mesh).");
        return new Timing
        {
            Known = true, Note = note, RefEarliest = re, RefLatest = rl, OtherEarliest = oe, OtherLatest = ol,
            _ownFields = ownFields, _own = own, _solid = map.PlayerBvh, _nav = nav, _cfg = cfg, _nade = s.Nade,
        };
    }

    /// <summary>Worker threads leave room for the game.</summary>
    private static readonly ParallelOptions Few = new() { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) };

    /// <summary>
    /// Can a player look through the place a smoke is meant for: onto the spot itself, or at somebody's head there.
    /// </summary>
    public static bool Sees(Bvh sight, Vector3 eye, Vector3 target)
        => sight.LineOfSight(eye, target + new Vector3(0, 0, 8f)) || sight.LineOfSight(eye, target + new Vector3(0, 0, 64f));

    /// <summary>Seconds the lineup's own moves take, with the grenade in hand: the step to the side, the run to the jump.</summary>
    public static float Moves(LineupResult r, ThrowModel model)
    {
        float t = r.StepFrom is null ? 0 : RunPath.Seconds(MathF.Abs(r.StepLeft), model.MoveSpeed(Technique.RunJumpThrow)) + 0.3f; // and to stop
        if (r.RunStart is { } from && model.MoveSpeed(r.Tech) is > 0 and var speed) t += RunPath.Seconds(MathUtil.Horizontal(r.Feet.V3() - from.V3()), speed);
        return t;
    }

    /// <summary>The same for all results of a search, the ways there worked out side by side.</summary>
    public void Apply(IEnumerable<LineupResult> results, ThrowModel model) => Parallel.ForEach(results, Few, r => Apply(r, model));

    private float WayTo(int spawn, Vector3 to) => _ways.GetOrAdd((spawn, to), _ =>
        (_solid is null ? null : RunPath.Find(_nav!, _solid, _own[spawn], to))?.Length ?? _nav!.DistanceTo(_ownFields[spawn], to));

    /// <summary>Fills in the timing of a result.</summary>
    public void Apply(LineupResult r, ThrowModel model)
    {
        var lineupStart = UI.LineupMatch.Stand(r);
        r.RefOtherBest = OtherEarliest;
        r.RefOtherWorst = OtherLatest;
        if (!Known || _nav is null)
        {
            r.TimingKnown = false;
            r.TimingNote = Note;
            r.TimingScore = 50f; // neutral when unknown
            return;
        }

        // a spawn: the player is there already, and lines up before the round starts
        bool spawned = r.SpotKind == SpotKind.Spawn;
        float setup = spawned ? 0f : r.AnchoredSides > 0 || r.SpotKind == SpotKind.Corner ? _cfg.SetupAnchored : _cfg.SetupFree;
        float bloom = _nade == NadeType.Smoke ? _cfg.SmokeBloom : 0f;
        float fixedPart = setup + Moves(r, model) + r.Flight + bloom;
        // the nearest and the farthest spawn say it all
        var near = Enumerable.Range(0, _own.Count).Where(i => float.IsFinite(_nav.DistanceTo(_ownFields[i], lineupStart))).OrderBy(i => _nav.DistanceTo(_ownFields[i], lineupStart)).ToList();
        List<float> travel = spawned ? [0f] : near.Count == 0 ? [] : new[] { near[0], near[^1] }.Distinct().Select(i => RunPath.Seconds(WayTo(i, lineupStart), _cfg.RunSpeed)).ToList();
        if (travel.Count == 0)
        {
            r.TimingKnown = false;
            r.TimingNote = "Lineup spot is not reachable from spawn on the nav mesh.";
            r.TimingScore = 50f;
            return;
        }

        r.TimingKnown = true;
        r.DeployBest = travel.Min() + fixedPart;
        r.DeployWorst = travel.Max() + fixedPart;
        r.RefBest = RefEarliest;
        r.RefWorst = RefLatest;

        // Offsets = reference − deploy, for every combination of extremes.
        float[] offsets =
        [
            RefEarliest - r.DeployBest, RefEarliest - r.DeployWorst,
            RefLatest - r.DeployBest, RefLatest - r.DeployWorst,
        ];
        float sat = MathF.Max(0.1f, _cfg.TimingSaturation);

        if (_nade == NadeType.Smoke)
        {
            // Smoke must be up before the line opens: offset >= 0.
            r.MarginWorst = offsets.Min();
            r.MarginBest = offsets.Max();
            r.WorstCaseFails = r.MarginWorst < 0;
            r.TimingScore = r.MarginBest < 0 ? 0 : 100f * Math.Clamp((r.MarginWorst + sat) / (2 * sat), 0f, 1f);
            r.TimingNote = r.MarginBest < 0 ? "Too late in every case."
                : r.WorstCaseFails ? "Late from the farthest spawn." : "On time.";
        }
        else
        {
            // HE / molly / flash: detonate slightly before or right when the enemy arrives:
            // −slack ≤ (arrive − detonate) ≤ window.
            float Outside(float o) => o < -_cfg.ArriveSlack ? -_cfg.ArriveSlack - o : o > _cfg.ArriveWindow ? o - _cfg.ArriveWindow : 0f;
            var outs = offsets.Select(Outside).ToArray();
            r.MarginWorst = offsets.Min();
            r.MarginBest = offsets.Max();
            r.WorstCaseFails = outs.Max() > 0;
            r.TimingScore = outs.Min() > 0 ? 0 : 100f * Math.Clamp(1f - outs.Max() / sat, 0f, 1f);
            r.TimingNote = outs.Min() > 0
                ? (offsets.Max() < -_cfg.ArriveSlack ? "Arrives after the enemy is already there." : "Arrives far too early.")
                : r.WorstCaseFails ? "On time only for some spawns." : "On time.";
        }
    }
}
