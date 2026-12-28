using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Util;

namespace UtilityFinder.Search;

/// <summary>
/// Where a player can get to on their own. Starting from the walkable areas that connect to the spawns, the player box
/// is moved over the map's player collision (clips included) in all the ways a player moves: walking and stepping up,
/// crouch-jumping onto things, jumping across gaps and dropping down. Every move starts in a place that is known to be
/// free, so it can't end inside a clip or on a roof that clips keep players off.
/// </summary>
public sealed class Reach
{
    public const float Cell = 16f, Step = 18f;
    /// <summary>Highest a crouched jump gets the feet (jump 56 u, legs pulled up 9 u).</summary>
    public const float JumpUp = 65f;
    private const float Half = 15.5f, Crouched = 54f, RunSpeed = 245f;
    private static readonly Vector3[] Axes = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY];

    private readonly Bvh _bvh;
    private readonly float _minX, _maxX, _minY, _maxY;
    private readonly Dictionary<(int, int), List<Vector3>> _at = [];
    private readonly Queue<Vector3> _open = new();

    public int Count { get; private set; }

    /// <param name="starts">Places players certainly get to (floor level).</param>
    /// <param name="near">The throw areas' corners: only the surroundings of these are worked out.</param>
    public Reach(Bvh player, IEnumerable<Vector3> starts, IReadOnlyList<Vector3> near, float margin = 448f)
    {
        _bvh = player;
        _minX = near.Min(p => p.X) - margin; _maxX = near.Max(p => p.X) + margin;
        _minY = near.Min(p => p.Y) - margin; _maxY = near.Max(p => p.Y) + margin;
        foreach (var s in starts)
            if (InBox(s) && Floor(s + new Vector3(0, 0, 24), 96f) is { } z) Visit(new Vector3(s.X, s.Y, z));
        var ledges = new List<Vector3>();
        do
        {
            while (_open.TryDequeue(out var p))
            {
                bool ledge = false;
                foreach (var d in Axes) ledge |= Move(p, d);
                if (ledge) ledges.Add(p);
            }
            // what walking, climbing and dropping did not get to may be a jump away from an edge
            foreach (var p in ledges)
                for (int i = 0; i < 16; i++)
                    Leap(p, new Vector3(MathF.Cos(i * MathF.PI / 8), MathF.Sin(i * MathF.PI / 8), 0));
            ledges.Clear();
        } while (_open.Count > 0);
    }

    /// <summary>The starts for a map: the walkable areas that connect to any spawn (all of them without spawns).</summary>
    public static List<Vector3> Starts(NavGraph nav, IReadOnlyList<Vector3> spawns)
    {
        if (spawns.Count == 0) return nav.Centers.ToList();
        var fields = spawns.Select(nav.DistancesFrom).ToList();
        return nav.Centers.Where((_, i) => fields.Any(f => float.IsFinite(f[i]))).ToList();
    }

    /// <summary>Can the player stand with their feet here? From a place near it, straight or along one axis at a time.</summary>
    public bool CanStand(Vector3 feet)
    {
        foreach (var p in Around(feet, 40f))
        {
            float up = feet.Z - p.Z;
            if (up > JumpUp) continue;
            var d = new Vector3(feet.X - p.X, feet.Y - p.Y, 0);
            if (d.Length() < 1f) { if (MathF.Abs(up) < 12f) return true; continue; }
            if (Slide(p, feet)) return true;
            foreach (var corner in new[] { new Vector3(feet.X, p.Y, 0), new Vector3(p.X, feet.Y, 0) })
            {
                var mid = corner with { Z = MathF.Max(p.Z, feet.Z) };
                if (Slide(p, mid, false) && Slide(mid, feet)) return true;
            }
        }
        return false;
    }

    /// <summary>Heights of the floors players get to around a point, highest first.</summary>
    public IEnumerable<float> Levels(float x, float y, float below)
    {
        var seen = new List<float>();
        foreach (var p in Around(new Vector3(x, y, 0), 24f).OrderByDescending(p => p.Z))
        {
            if (p.Z > below || seen.Any(z => MathF.Abs(z - p.Z) < 40f)) continue;
            seen.Add(p.Z);
            yield return p.Z;
        }
    }

    private IEnumerable<Vector3> Around(Vector3 c, float r)
    {
        int n = (int)MathF.Ceiling(r / Cell);
        var (cx, cy) = Key(c);
        for (int i = -n; i <= n; i++)
            for (int j = -n; j <= n; j++)
                if (_at.TryGetValue((cx + i, cy + j), out var l))
                    foreach (var p in l)
                        if (MathUtil.Horizontal(p - c) <= r) yield return p;
    }

    private static (int, int) Key(Vector3 p) => ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell));
    private bool InBox(Vector3 p) => p.X >= _minX && p.X <= _maxX && p.Y >= _minY && p.Y <= _maxY;

    private void Visit(Vector3 p)
    {
        if (!InBox(p)) return;
        var k = Key(p);
        if (!_at.TryGetValue(k, out var l)) _at[k] = l = [];
        foreach (var q in l) if (MathF.Abs(q.Z - p.Z) < 6f) return;
        l.Add(p);
        Count++;
        _open.Enqueue(p);
    }

    /// <summary>Standable floor below a point (steep slopes are slid off).</summary>
    private float? Floor(Vector3 from, float drop)
        => _bvh.Raycast(from, -Vector3.UnitZ, drop, out float d, out var n) && n.Z > 0.7f ? from.Z - d : null;

    /// <summary>The crouched box moves sideways at this height without touching anything.</summary>
    private bool Clear(Vector3 feet, Vector3 dir, float dist)
    {
        var side = new Vector3(-dir.Y, dir.X, 0);
        for (int l = -1; l <= 1; l++)
        {
            var at = feet + side * (l * Half);
            // low down only as far as the middle goes: a slope rises under the front of the box
            if (_bvh.Raycast(at + new Vector3(0, 0, 4f), dir, dist + 2f) is not null) return false;
            if (_bvh.Raycast(at + new Vector3(0, 0, 18f), dir, dist + Half) is not null) return false;
            if (_bvh.Raycast(at + new Vector3(0, 0, 36f), dir, dist + Half) is not null) return false;
            if (_bvh.Raycast(at + new Vector3(0, 0, Crouched - 1f), dir, dist + Half) is not null) return false;
        }
        return true;
    }

    /// <summary>How far the crouched box can go up from here, at most <paramref name="want"/>.</summary>
    private float Headroom(Vector3 feet, float want)
    {
        float room = want;
        for (int i = -1; i <= 1; i++)
            for (int j = -1; j <= 1; j++)
                if (_bvh.Raycast(feet + new Vector3(i * Half, j * Half, Crouched - 2f), Vector3.UnitZ, want + 2f) is { } d)
                    room = MathF.Min(room, d - 2f);
        return room;
    }

    /// <summary>One cell in a direction. True at an edge (the floor is lower there, or nothing can be walked on).</summary>
    private bool Move(Vector3 p, Vector3 dir)
    {
        if (Clear(p + new Vector3(0, 0, Step - 4f), dir, Cell))
        {
            var q = p + dir * Cell;
            if (Floor(q + new Vector3(0, 0, Step), 2048f) is not { } z) return true;
            Visit(new Vector3(q.X, q.Y, z));
            return z < p.Z - Step;
        }
        float room = Headroom(p, JumpUp);
        for (float lift = room; lift > Step; lift -= 20f)
        {
            if (!Clear(p + new Vector3(0, 0, lift), dir, Cell)) continue;
            var q = p + dir * Cell;
            if (Floor(q + new Vector3(0, 0, lift + 1f), 2048f) is { } z) Visit(new Vector3(q.X, q.Y, z));
            return false;
        }
        return false;
    }

    /// <summary>A running crouch-jump off an edge, to where it comes down on something.</summary>
    private void Leap(Vector3 p, Vector3 dir)
    {
        const float vz = Sim.ThrowModel.JumpSpeed, g = Sim.ThrowModel.Gravity, dt = 0.05f, legs = 9f;
        var at = p + new Vector3(0, 0, 1f);
        for (int i = 1; i <= 30; i++)
        {
            float t = i * dt;
            var next = p + dir * (RunSpeed * t) + new Vector3(0, 0, MathF.Max(1f, vz * t - g * t * t / 2 + legs));
            if (i > 2 && vz * t - g * t * t / 2 < -256f || !InBox(next)) return;
            if (vz * t - g * t * t / 2 < 0) next.Z = p.Z + vz * t - g * t * t / 2 + legs;
            if (next.Z > at.Z && Headroom(at, next.Z - at.Z) < next.Z - at.Z) return;
            var level = at with { Z = MathF.Max(at.Z, next.Z) };
            if (!Clear(level, dir, RunSpeed * dt)) return;
            var over = next with { Z = level.Z };
            if (next.Z < at.Z && _bvh.Raycast(over, -Vector3.UnitZ, level.Z - next.Z + legs) is { } d)
            {
                if (Floor(over, d + 1f) is { } z) Visit(new Vector3(next.X, next.Y, z));
                return;
            }
            at = next;
        }
    }

    /// <summary>Straight from one place to another (stepping or jumping up if it is higher, the floor there must be right).</summary>
    private bool Slide(Vector3 a, Vector3 b, bool land = true)
    {
        var d = new Vector3(b.X - a.X, b.Y - a.Y, 0);
        float len = d.Length();
        if (len > 0.05f)
        {
            d /= len;
            float lift = MathF.Max(0, b.Z - a.Z);
            if (lift > Step && Headroom(a, lift) < lift - 1f) return false;
            var from = a + new Vector3(0, 0, lift > Step ? lift + 0.5f : Step - 4f);
            // the spot may touch a wall: the box is not swept on past its place
            var side = new Vector3(-d.Y, d.X, 0);
            foreach (float l in (ReadOnlySpan<float>)[-13f, 0f, 13f])
                foreach (float h in (ReadOnlySpan<float>)[4f, 22f, 36f, Crouched - 1f])
                    if (_bvh.Raycast(from + side * l + new Vector3(0, 0, h), d, len + (h > 20f ? 12f : 0f)) is not null) return false;
        }
        return !land || Floor(b + new Vector3(0, 0, 12f), 24f) is not null;
    }
}
