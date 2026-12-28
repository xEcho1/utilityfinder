using System.Numerics;

namespace UtilityFinder.MapData;

/// <summary>
/// Bounding volume hierarchy over the map's collision triangles, for line-of-sight and floor traces.
/// Pure managed code: safe to build on a background thread.
/// File format (mapdata/&lt;map&gt;.tri): little-endian float32, 9 per triangle (x1 y1 z1 x2 y2 z2 x3 y3 z3).
/// </summary>
public sealed class Bvh
{
    private readonly Vector3[] _a, _b, _c;
    private readonly int[] _tri;          // triangle indices, ordered by leaf
    private Node[] _nodes = [];
    private int _nodeCount;

    private struct Node
    {
        public Vector3 Min, Max;
        public int Left;     // child index, or -1 for leaf
        public int Right;
        public int Start, Count;
    }

    public int TriangleCount => _a.Length;

    private Bvh(Vector3[] a, Vector3[] b, Vector3[] c)
    {
        _a = a; _b = b; _c = c;
        _tri = Enumerable.Range(0, a.Length).ToArray();
    }

    public static Bvh FromTriangles(Vector3[] a, Vector3[] b, Vector3[] c)
    {
        var bvh = new Bvh(a, b, c);
        bvh.Build();
        return bvh;
    }

    public static Bvh Load(string file)
    {
        var bytes = File.ReadAllBytes(file);
        int n = bytes.Length / 36;
        var a = new Vector3[n]; var b = new Vector3[n]; var c = new Vector3[n];
        var f = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(bytes.AsSpan(0, n * 36));
        for (int i = 0; i < n; i++)
        {
            int k = i * 9;
            a[i] = new Vector3(f[k], f[k + 1], f[k + 2]);
            b[i] = new Vector3(f[k + 3], f[k + 4], f[k + 5]);
            c[i] = new Vector3(f[k + 6], f[k + 7], f[k + 8]);
        }
        var bvh = new Bvh(a, b, c);
        bvh.Build();
        return bvh;
    }

    private void Build()
    {
        int n = _a.Length;
        _nodes = new Node[Math.Max(1, 2 * n)];
        var centroids = new Vector3[n];
        for (int i = 0; i < n; i++) centroids[i] = (_a[i] + _b[i] + _c[i]) / 3f;
        _nodeCount = 0;
        if (n > 0) BuildNode(0, n, centroids);
        Array.Resize(ref _nodes, Math.Max(1, _nodeCount)); // leaves hold up to 4: far fewer nodes than the worst case
    }

    private int BuildNode(int start, int count, Vector3[] cent)
    {
        int idx = _nodeCount++;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var cmin = new Vector3(float.MaxValue);
        var cmax = new Vector3(float.MinValue);
        for (int i = start; i < start + count; i++)
        {
            int t = _tri[i];
            min = Vector3.Min(min, Vector3.Min(_a[t], Vector3.Min(_b[t], _c[t])));
            max = Vector3.Max(max, Vector3.Max(_a[t], Vector3.Max(_b[t], _c[t])));
            cmin = Vector3.Min(cmin, cent[t]);
            cmax = Vector3.Max(cmax, cent[t]);
        }
        // a hair larger than what is in it: a ray along an axis, exactly on the box's side, is 0 * infinity there and would miss the box
        var hair = new Vector3(0.002f);
        _nodes[idx] = new Node { Min = min - hair, Max = max + hair, Left = -1, Right = -1, Start = start, Count = count };
        if (count <= 4) return idx;

        var ext = cmax - cmin;
        int axis = ext.X > ext.Y ? (ext.X > ext.Z ? 0 : 2) : (ext.Y > ext.Z ? 1 : 2);
        float split = axis switch { 0 => cmin.X + ext.X / 2, 1 => cmin.Y + ext.Y / 2, _ => cmin.Z + ext.Z / 2 };

        int mid = start;
        for (int i = start; i < start + count; i++)
        {
            float v = axis switch { 0 => cent[_tri[i]].X, 1 => cent[_tri[i]].Y, _ => cent[_tri[i]].Z };
            if (v < split)
            {
                (_tri[i], _tri[mid]) = (_tri[mid], _tri[i]);
                mid++;
            }
        }
        if (mid == start || mid == start + count) mid = start + count / 2; // degenerate: split in half

        int left = BuildNode(start, mid - start, cent);
        int right = BuildNode(mid, start + count - mid, cent);
        _nodes[idx].Left = left;
        _nodes[idx].Right = right;
        return idx;
    }

    /// <summary>Distance to the first hit along the ray, or null.</summary>
    public float? Raycast(Vector3 origin, Vector3 dir, float maxDist)
    {
        if (_nodeCount == 0) return null;
        dir = Vector3.Normalize(dir);
        var inv = new Vector3(1f / dir.X, 1f / dir.Y, 1f / dir.Z);
        float best = maxDist;
        bool hit = false;
        Span<int> stack = stackalloc int[128];
        int sp = 0;
        stack[sp++] = 0;
        while (sp > 0)
        {
            ref var node = ref _nodes[stack[--sp]];
            if (!RayBox(origin, inv, node.Min, node.Max, best)) continue;
            if (node.Left < 0)
            {
                for (int i = node.Start; i < node.Start + node.Count; i++)
                {
                    int t = _tri[i];
                    if (RayTri(origin, dir, _a[t], _b[t], _c[t], out float d) && d < best)
                    {
                        best = d;
                        hit = true;
                    }
                }
            }
            else if (sp < stack.Length - 2)
            {
                stack[sp++] = node.Left;
                stack[sp++] = node.Right;
            }
        }
        return hit ? best : null;
    }

    /// <summary>First hit along a normalized direction: distance and the surface normal facing the ray.</summary>
    public bool Raycast(Vector3 origin, Vector3 dir, float maxDist, out float dist, out Vector3 normal)
        => Raycast(origin, dir, maxDist, out dist, out normal, out _);

    /// <summary>Same, with the triangle that was hit.</summary>
    public bool Raycast(Vector3 origin, Vector3 dir, float maxDist, out float dist, out Vector3 normal, out int hitTri)
    {
        dist = maxDist; normal = default; hitTri = -1;
        if (_nodeCount == 0) return false;
        var inv = new Vector3(1f / dir.X, 1f / dir.Y, 1f / dir.Z);
        Span<int> stack = stackalloc int[128];
        int sp = 0;
        stack[sp++] = 0;
        while (sp > 0)
        {
            ref var node = ref _nodes[stack[--sp]];
            if (!RayBox(origin, inv, node.Min, node.Max, dist)) continue;
            if (node.Left < 0)
            {
                for (int i = node.Start; i < node.Start + node.Count; i++)
                {
                    int t = _tri[i];
                    if (RayTri(origin, dir, _a[t], _b[t], _c[t], out float d) && d < dist) { dist = d; hitTri = t; }
                }
            }
            else if (sp < stack.Length - 2)
            {
                stack[sp++] = node.Left;
                stack[sp++] = node.Right;
            }
        }
        if (hitTri < 0) return false;
        normal = Vector3.Normalize(Vector3.Cross(_b[hitTri] - _a[hitTri], _c[hitTri] - _a[hitTri]));
        if (Vector3.Dot(normal, dir) > 0) normal = -normal;
        return true;
    }

    /// <summary>
    /// A box of ± <paramref name="half"/> moved along a normalized direction: how far until it touches the mesh, and the
    /// direction it is pushed back in. Exact for faces, edges and corners (separating axes of the moving box and each
    /// triangle; the axis that closes last is the contact). Dipped into a triangle by a hair (0.1 u, rounding) and moving
    /// further in counts as touching it; deeper overlaps are left out.
    /// </summary>
    public bool SweepBox(Vector3 center, float half, Vector3 dir, float maxDist, out float dist, out Vector3 normal)
        => SweepBox(center, new Vector3(half), dir, maxDist, out dist, out normal);

    /// <inheritdoc cref="SweepBox(Vector3, float, Vector3, float, out float, out Vector3)"/>
    /// <param name="ahead">Only surfaces that stand in the way of someone going this way count: not the ones they go along or away from.</param>
    public bool SweepBox(Vector3 center, Vector3 half, Vector3 dir, float maxDist, out float dist, out Vector3 normal, Vector3 ahead = default)
    {
        dist = maxDist; normal = default;
        if (_nodeCount == 0) return false;
        bool hit = false;
        var inv = new Vector3(1f / dir.X, 1f / dir.Y, 1f / dir.Z);
        var grow = half + new Vector3(0.01f);
        Span<int> stack = stackalloc int[128];
        int sp = 0;
        stack[sp++] = 0;
        while (sp > 0)
        {
            ref var node = ref _nodes[stack[--sp]];
            if (!RayBox(center, inv, node.Min - grow, node.Max + grow, dist)) continue;
            if (node.Left < 0)
            {
                for (int i = node.Start; i < node.Start + node.Count; i++)
                {
                    int t = _tri[i];
                    if (ahead != default && !InTheWay(t, center, ahead)) continue;
                    if (BoxTri(_a[t] - center, _b[t] - center, _c[t] - center, half, dir, dist, out float d, out var n)) { dist = d; normal = n; hit = true; }
                }
            }
            else if (sp < stack.Length - 2)
            {
                stack[sp++] = node.Left;
                stack[sp++] = node.Right;
            }
        }
        return hit;
    }

    /// <summary>Does this triangle, seen from here, face someone who goes this way (by more than 3°)?</summary>
    private bool InTheWay(int t, Vector3 from, Vector3 ahead)
    {
        var n = Vector3.Cross(_b[t] - _a[t], _c[t] - _a[t]);
        float into = Vector3.Dot(n, ahead);
        if (Vector3.Dot(n, from - _a[t]) < 0) into = -into;
        return into < -0.05f * n.Length();
    }

    /// <summary>A moving box around the origin against one triangle: closer than <paramref name="max"/>?</summary>
    private static bool BoxTri(Vector3 a, Vector3 b, Vector3 c, Vector3 h, Vector3 dir, float max, out float dist, out Vector3 normal)
    {
        dist = 0; normal = default;
        float enter = float.MinValue, exit = max, dip = float.MaxValue;
        Vector3 axis = Vector3.Zero, dipAxis = Vector3.Zero;

        bool Axis(Vector3 l)
        {
            float l2 = l.LengthSquared();
            if (l2 < 1e-8f) return true; // parallel edges: covered by the others
            float pa = Vector3.Dot(a, l), pb = Vector3.Dot(b, l), pc = Vector3.Dot(c, l);
            float r = h.X * MathF.Abs(l.X) + h.Y * MathF.Abs(l.Y) + h.Z * MathF.Abs(l.Z);
            float lo = MathF.Min(pa, MathF.Min(pb, pc)) - r, hi = MathF.Max(pa, MathF.Max(pb, pc)) + r; // the origin is between them while they overlap
            float len = MathF.Sqrt(l2);
            if (-lo < dip * len) { dip = -lo / len; dipAxis = -l; }
            if (hi < dip * len) { dip = hi / len; dipAxis = l; }
            float v = Vector3.Dot(dir, l);
            if (MathF.Abs(v) < 1e-7f * len) return lo < 0 && hi > 0;
            float t0 = lo / v, t1 = hi / v;
            if (t0 > t1) (t0, t1) = (t1, t0);
            if (t0 > enter) { enter = t0; axis = v > 0 ? -l : l; }
            if (t1 < exit) exit = t1;
            return enter <= exit;
        }

        var (e0, e1, e2) = (b - a, c - b, a - c);
        if (!Axis(Vector3.UnitX) || !Axis(Vector3.UnitY) || !Axis(Vector3.UnitZ) || !Axis(Vector3.Cross(e0, e1))) return false;
        foreach (var e in (ReadOnlySpan<Vector3>)[e0, e1, e2])
            if (!Axis(new Vector3(0, e.Z, -e.Y)) || !Axis(new Vector3(-e.Z, 0, e.X)) || !Axis(new Vector3(e.Y, -e.X, 0))) return false;
        if (enter >= max) return false;
        if (enter < 0)
        {
            if (dip > 0.1f || Vector3.Dot(dir, dipAxis) >= 0) return false;
            axis = dipAxis;
        }
        dist = MathF.Max(0, enter);
        normal = Vector3.Normalize(axis);
        return true;
    }

    /// <summary>Triangle corners, for feature extraction.</summary>
    public (Vector3 A, Vector3 B, Vector3 C) Triangle(int i) => (_a[i], _b[i], _c[i]);

    public bool LineOfSight(Vector3 a, Vector3 b)
    {
        var d = b - a;
        float len = d.Length();
        if (len < 1e-3f) return true;
        return Raycast(a, d, len - 1f) is null;
    }

    /// <summary>Floor height below a point (first surface hit going down), or null.</summary>
    public float? FloorBelow(Vector3 p, float maxDrop = 512f)
    {
        var d = Raycast(p, -Vector3.UnitZ, maxDrop);
        return d is null ? null : p.Z - d.Value;
    }

    private static bool RayBox(Vector3 o, Vector3 inv, Vector3 min, Vector3 max, float maxT)
    {
        float t1 = (min.X - o.X) * inv.X, t2 = (max.X - o.X) * inv.X;
        float tmin = MathF.Min(t1, t2), tmax = MathF.Max(t1, t2);
        t1 = (min.Y - o.Y) * inv.Y; t2 = (max.Y - o.Y) * inv.Y;
        tmin = MathF.Max(tmin, MathF.Min(t1, t2)); tmax = MathF.Min(tmax, MathF.Max(t1, t2));
        t1 = (min.Z - o.Z) * inv.Z; t2 = (max.Z - o.Z) * inv.Z;
        tmin = MathF.Max(tmin, MathF.Min(t1, t2)); tmax = MathF.Min(tmax, MathF.Max(t1, t2));
        return tmax >= MathF.Max(tmin, 0) && tmin <= maxT;
    }

    // Möller–Trumbore, two-sided.
    private static bool RayTri(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c, out float t)
    {
        t = 0;
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(d, e2);
        float det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-7f) return false;
        float invDet = 1f / det;
        var s = o - a;
        float u = Vector3.Dot(s, p) * invDet;
        if (u < 0 || u > 1) return false;
        var q = Vector3.Cross(s, e1);
        float v = Vector3.Dot(d, q) * invDet;
        if (v < 0 || u + v > 1) return false;
        t = Vector3.Dot(e2, q) * invDet;
        return t > 1e-3f;
    }
}
