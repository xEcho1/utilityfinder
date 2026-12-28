using System.Numerics;

namespace UtilityFinder.MapData;

/// <summary>
/// Sharp edges of the collision mesh: the lines a player can see and line a crosshair up with (roof edges, door
/// frames, box corners, window sills). Built once per map from the triangles; pure managed code.
///
/// The mesh has no textures, so painted lines and texture details are not known: references come from geometry.
/// </summary>
public sealed class MapFeatures
{
    public readonly record struct Edge(Vector3 A, Vector3 B, int VA, int VB, float Crease, bool Open);

    /// <summary>Feature edges. Crease = angle between the two faces in degrees (180 for an open edge).</summary>
    public IReadOnlyList<Edge> Edges => _edges;
    /// <summary>Edges touching each welded vertex.</summary>
    public IReadOnlyList<int>[] ByVertex { get; }
    public IReadOnlyList<Vector3> Vertices => _verts;

    private const float Cell = 64f;
    private Dictionary<(int, int, int), List<int>>? _cells;
    private static (int, int, int) CellOf(Vector3 p) => ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell), (int)MathF.Floor(p.Z / Cell));

    /// <summary>The edges that may come this close to a point (each once), without going through all of the map's.</summary>
    public IEnumerable<Edge> Near(Vector3 point, float within)
    {
        var cells = LazyInitializer.EnsureInitialized(ref _cells, () =>
        {
            var made = new Dictionary<(int, int, int), List<int>>();
            for (int k = 0; k < _edges.Count; k++)
            {
                var (a, b) = (_edges[k].A, _edges[k].B);
                int n = (int)(Vector3.Distance(a, b) / (Cell / 2)) + 1; // a point on it is at most a quarter cell from one of these
                for (int i = 0; i <= n; i++)
                {
                    var c = CellOf(Vector3.Lerp(a, b, i / (float)n));
                    if (!made.TryGetValue(c, out var list)) made[c] = list = [];
                    if (list.Count == 0 || list[^1] != k) list.Add(k);
                }
            }
            return made;
        });
        var r = new Vector3(within + Cell / 4);
        var (lo, hi) = (CellOf(point - r), CellOf(point + r));
        var seen = new HashSet<int>();
        for (int x = lo.Item1; x <= hi.Item1; x++)
            for (int y = lo.Item2; y <= hi.Item2; y++)
                for (int z = lo.Item3; z <= hi.Item3; z++)
                    if (cells.TryGetValue((x, y, z), out var list))
                        foreach (int k in list)
                            if (seen.Add(k)) yield return _edges[k];
    }

    public const float MinCrease = 25f;
    public const float MinLength = 3f;

    private readonly List<Edge> _edges = [];
    private readonly List<Vector3> _verts = [];

    public MapFeatures(Bvh bvh)
    {
        var weld = new Dictionary<(int, int, int), int>();
        int Vid(Vector3 p)
        {
            var k = ((int)MathF.Round(p.X * 4), (int)MathF.Round(p.Y * 4), (int)MathF.Round(p.Z * 4));
            if (!weld.TryGetValue(k, out int id)) { id = _verts.Count; _verts.Add(p); weld[k] = id; }
            return id;
        }

        // edge (lo, hi) -> up to two faces: normal and whether the face runs the edge lo->hi
        var faces = new Dictionary<(int, int), (Vector3 n1, bool fwd1, Vector3 n2, bool fwd2, int count)>();
        for (int t = 0; t < bvh.TriangleCount; t++)
        {
            var (a, b, c) = bvh.Triangle(t);
            var n = Vector3.Cross(b - a, c - a);
            float area = n.Length();
            if (area < 1e-4f) continue;
            n /= area;
            int ia = Vid(a), ib = Vid(b), ic = Vid(c);
            if (ia == ib || ib == ic || ia == ic) continue;
            foreach (var (u, v) in new[] { (ia, ib), (ib, ic), (ic, ia) })
            {
                var key = u < v ? (u, v) : (v, u);
                bool fwd = u < v;
                if (!faces.TryGetValue(key, out var f)) faces[key] = (n, fwd, default, false, 1);
                else if (f.count == 1) faces[key] = (f.n1, f.fwd1, n, fwd, 2);
                else faces[key] = f with { count = f.count + 1 };
            }
        }

        foreach (var ((u, v), f) in faces)
        {
            var A = _verts[u]; var B = _verts[v];
            if (Vector3.Distance(A, B) < MinLength) continue;
            if (f.count == 1) { _edges.Add(new(A, B, u, v, 180f, true)); continue; }
            // Consistent winding runs a shared edge in opposite directions; flip the second normal if not.
            var n2 = f.fwd1 != f.fwd2 ? f.n2 : -f.n2;
            float crease = MathF.Acos(Math.Clamp(Vector3.Dot(f.n1, n2), -1f, 1f)) * 180f / MathF.PI;
            if (f.count > 2) crease = 90f; // several faces meet: a junction, always visible
            if (crease >= MinCrease) _edges.Add(new(A, B, u, v, crease, false));
        }

        var by = new List<int>[_verts.Count];
        for (int i = 0; i < _edges.Count; i++)
        {
            (by[_edges[i].VA] ??= []).Add(i);
            (by[_edges[i].VB] ??= []).Add(i);
        }
        ByVertex = by.Select(l => (IReadOnlyList<int>?)l ?? Array.Empty<int>()).ToArray();
    }
}
