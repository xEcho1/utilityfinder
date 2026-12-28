using System.Numerics;

namespace UtilityFinder.Model;

/// <summary>Adding and deleting single corners of an outline: a throw area, a target area or line (seen from above).</summary>
public static class AreaEdit
{
    private static Vector2 Flat(V v) => new(v.X, v.Y);

    /// <summary>
    /// Puts a new corner between the two corners where the outline has to bend least to reach it, if possible without the
    /// outline crossing itself; a line can also get longer at either end. Returns its place in the list.
    /// </summary>
    public static int Add(List<V> corners, V at, bool closed = true)
    {
        int best = corners.Count;
        float least = float.MaxValue;
        int sides = closed ? corners.Count : corners.Count - 1;
        if (!closed && corners.Count > 0)
        {
            float toFirst = Vector2.Distance(Flat(corners[0]), Flat(at)), toLast = Vector2.Distance(Flat(corners[^1]), Flat(at));
            (best, least) = toFirst < toLast ? (0, toFirst) : (corners.Count, toLast);
        }
        for (int i = 0; i < sides; i++)
        {
            Vector2 a = Flat(corners[i]), b = Flat(corners[(i + 1) % corners.Count]), p = Flat(at);
            float detour = Vector2.Distance(a, p) + Vector2.Distance(p, b) - Vector2.Distance(a, b);
            for (int k = 0; k < sides; k++)
            {
                if (k == i) continue;
                Vector2 c = Flat(corners[k]), d = Flat(corners[(k + 1) % corners.Count]);
                if ((c != a && d != a && Cross(a, p, c, d)) || (c != b && d != b && Cross(p, b, c, d))) detour += 100000f;
            }
            if (detour < least) (best, least) = (i + 1, detour);
        }
        corners.Insert(best, at);
        return best;
    }

    /// <summary>The corner nearest to a place, or -1 when none is within reach.</summary>
    public static int Nearest(IReadOnlyList<V> corners, V at, float reach = 64f)
    {
        int best = -1;
        for (int i = 0; i < corners.Count; i++)
        {
            float d = Vector3.Distance(corners[i], at);
            if (d < reach) (best, reach) = (i, d);
        }
        return best;
    }

    /// <summary>The point the crosshair is on (the smallest angle from the view, at most a few degrees), or -1.</summary>
    public static int Aimed(IReadOnlyList<V> points, Vector3 eye, Vector3 view, float maxDeg = 6f)
        => Aimed(points.Select(p => (Vector3)p + new Vector3(0, 0, 4f)).ToList(), eye, view, maxDeg); // the mark stands a little above the floor

    /// <summary>The same for places that stand for points (a point, its number); the index of the place.</summary>
    public static int Aimed(IReadOnlyList<Vector3> points, Vector3 eye, Vector3 view, float maxDeg = 6f)
    {
        int best = -1;
        float least = MathF.Cos(maxDeg * MathF.PI / 180f);
        for (int i = 0; i < points.Count; i++)
        {
            var to = points[i] - eye;
            float len = to.Length();
            if (len < 1f) continue;
            float cos = Vector3.Dot(to / len, Vector3.Normalize(view));
            if (cos > least) (best, least) = (i, cos);
        }
        return best;
    }

    private static bool Cross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        static float Side(Vector2 p, Vector2 q, Vector2 r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        return Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;
    }
}
