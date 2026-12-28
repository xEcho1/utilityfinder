using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Util;

namespace UtilityFinder.Search;

/// <summary>
/// The edge of the map the crosshair crosses when it is time to stop or to throw, as the line to draw: the edge itself, not
/// something fitted to what is seen around the crosshair (near a roof's corner that joined points of different houses).
/// </summary>
public static class EdgeTrace
{
    /// <summary>Degrees of it drawn to either side of the crossing.</summary>
    public const float Reach = 4f;

    /// <param name="point">Where the view meets the edge; <paramref name="dir"/> is the view, <paramref name="dist"/> the way from the eye.</param>
    /// <param name="move">Where the eye moves: an edge along the crosshair's way is not one it crosses.</param>
    public static (Vector3 A, Vector3 B)? Find(MapFeatures map, Bvh sight, Vector3 point, Vector3 dir, float dist, Vector3 move)
    {
        var eye = point - dir * dist;
        var sweep = move - dir * Vector3.Dot(move, dir);
        sweep = sweep.Length() > 1e-3f ? Vector3.Normalize(sweep) : default;
        float near = MathF.Max(3f, dist * 0.01f), reach = dist * MathF.Tan(Reach * MathUtil.Deg);

        var found = new List<(float score, MapFeatures.Edge e)>();
        foreach (var e in map.Near(point, near))
        {
            var ab = e.B - e.A;
            float off = Off(e.A, e.B, point);
            if (off > near) continue;
            var seen = ab - dir * Vector3.Dot(ab, dir); // as it looks from the eye
            if (seen.Length() < 1f) continue;
            float along = MathF.Abs(Vector3.Dot(Vector3.Normalize(seen), sweep));
            found.Add((off + (along > 0.94f ? 2f * near : along), e));
        }
        (Vector3, Vector3)? shorter = null;
        foreach (var (_, e) in found.OrderBy(f => f.score).Take(6))
        {
            var (a, b) = Whole(map, e, reach);
            var line = Vector3.Normalize(b - a);
            float len = Vector3.Distance(a, b), at = Math.Clamp(Vector3.Dot(point - a, line), 0f, len);
            bool Open(float s)
            {
                var d = a + line * s - eye; float l = d.Length();
                return sight.Raycast(eye, d / l, l - MathF.Max(2f, l * 0.006f)) is null;
            }
            float Go(float sign)
            {
                float s = at;
                while (MathF.Abs(s + sign * 1.5f - at) <= reach && s + sign * 1.5f is var n && n >= 0 && n <= len && Open(n)) s = n;
                return s;
            }
            float lo = Go(-1), hi = Go(1);
            var cut = (a + line * lo, a + line * hi);
            if (hi - lo >= dist * 0.02f) return cut; // a bit over one degree: enough to see which edge it is
            if (hi - lo >= 2f) shorter ??= cut;
        }
        return shorter;
    }

    /// <summary>A quick look, without what hides what: are there edges here, and all of them run the way the crosshair moves?</summary>
    public static bool OnlyAlong(MapFeatures map, Vector3 point, Vector3 dir, float dist, Vector3 move)
    {
        float near = MathF.Max(3f, dist * 0.01f);
        bool any = false;
        foreach (var e in map.Near(point, near))
        {
            if (Off(e.A, e.B, point) > near) continue;
            if (Along(e.A, e.B, dir, move) <= MostAlong) return false;
            any = true;
        }
        return any;
    }

    /// <summary>More than this (within 41°) and the crosshair slides along an edge rather than crossing it: lines to throw at are level, lines to stop at upright.</summary>
    public const float MostAlong = 0.75f;

    /// <summary>How much an edge runs the way the crosshair moves, as it looks from the eye: 1 along it, 0 across.</summary>
    public static float Along(Vector3 a, Vector3 b, Vector3 dir, Vector3 move)
    {
        static Vector3 Flat(Vector3 v, Vector3 dir) => v - dir * Vector3.Dot(v, dir);
        var (seen, sweep) = (Flat(b - a, dir), Flat(move, dir));
        return seen.Length() < 1e-3f || sweep.Length() < 1e-3f ? 1f : MathF.Abs(Vector3.Dot(Vector3.Normalize(seen), Vector3.Normalize(sweep)));
    }

    /// <summary>How far a point is from a line between two others.</summary>
    public static float Off(Vector3 a, Vector3 b, Vector3 point)
    {
        var ab = b - a;
        return Vector3.Distance(a + ab * Math.Clamp(Vector3.Dot(point - a, ab) / ab.LengthSquared(), 0f, 1f), point);
    }

    /// <summary>The edge with the pieces that go on straight from it: the mesh cuts long edges up.</summary>
    private static (Vector3, Vector3) Whole(MapFeatures map, MapFeatures.Edge e, float reach)
    {
        Vector3 Far(int v, Vector3 at, Vector3 along)
        {
            for (float gone = 0; gone < reach * 2;)
            {
                int next = -1; Vector3 to = default;
                foreach (int k in map.ByVertex[v])
                {
                    var n = map.Edges[k];
                    var (w, q) = n.VA == v ? (n.VB, n.B) : (n.VA, n.A);
                    if (Vector3.Dot(Vector3.Normalize(q - at), along) > 0.999f) (next, to) = (w, q);
                }
                if (next < 0) break;
                gone += Vector3.Distance(at, to);
                (v, at) = (next, to);
            }
            return at;
        }
        var d = Vector3.Normalize(e.B - e.A);
        return (Far(e.VA, e.A, -d), Far(e.VB, e.B, d));
    }
}
