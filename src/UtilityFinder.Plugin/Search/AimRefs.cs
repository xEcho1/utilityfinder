using System.Numerics;
using UtilityFinder.MapData;

namespace UtilityFinder.Search;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum RefKind { Corner, Crossing, Intersection, Surface }

/// <summary>
/// A point a player can put the crosshair on without pixel hunting: a corner of the geometry, a visible crossing of two
/// edges, or the intersection of two edges extended as straight lines. Dir is the exact view direction from the eye.
/// </summary>
public sealed record AimRef(
    RefKind Kind,
    Vector3 Dir,
    float Pitch,
    float Yaw,
    Vector3 Point,         // 3D point to mark (corner vertex, or a point along Dir at the edges' depth)
    float Score,           // 0..100, how easy it is to find and hit
    string Note,
    Vector3 L1A, Vector3 L1B, Vector3 L2A, Vector3 L2B, // the two visible edge pieces that form it
    float Extension)       // degrees the lines are extended beyond their visible ends (intersections)
{
    /// <summary>The full-screen crosshair (shown while a grenade is held): what its level and its upright line go through.</summary>
    public Vector3? LevelMark { get; init; }
    public Vector3? UprightMark { get; init; }
    /// <summary>What its ticks are on, and their names ("1y, -2x").</summary>
    public List<Vector3>? TickMarks { get; init; }
    public string TickNames { get; init; } = "";
    /// <summary>The crosshair points at the open sky: only good with marks on the full-screen crosshair.</summary>
    public bool Sky { get; init; }
}

/// <summary>Which aim directions to look at: yaw around a centre, pitch range (Source: negative = up).</summary>
public readonly record struct AimCone(float YawCentre, float YawHalfWidth, float PitchMin, float PitchMax)
{
    public bool Contains(float pitch, float yaw)
    {
        float dy = MathF.Abs(Util.MathUtil.NormalizeYaw(yaw - YawCentre));
        return dy <= YawHalfWidth && pitch >= PitchMin && pitch <= PitchMax;
    }
}

public static class AimRefFinder
{
    private const float Deg = MathF.PI / 180f;
    public const float MaxDistance = 6000f;
    public const float MinAngularLength = 0.4f;   // degrees: shorter edges are too small to use
    public const float MinScreenAngle = 30f;      // two lines closer to parallel than this make a vague point
    public const float MaxExtension = 6f;         // degrees a line may be extended by eye
    public const float SkyDistance = 12000f;

    private sealed class Seen
    {
        public int Edge;
        public Vector3 A, B;          // visible piece
        public Vector3 DA, DB, DMid;  // unit directions from the eye
        public Vector3 N;             // normal of the plane through the eye and the line (its great circle)
        public float AngLen;          // degrees
        public bool HasVA, HasVB;     // visible piece reaches the edge's end vertex
        public float Quality;         // 0..1
        public string What = "";
    }

    public static (float pitch, float yaw) Angles(Vector3 dir)
    {
        float pitch = -MathF.Asin(Math.Clamp(dir.Z, -1f, 1f)) / Deg;
        float yaw = MathF.Atan2(dir.Y, dir.X) / Deg;
        return (pitch, yaw);
    }

    public static List<AimRef> Find(MapFeatures f, Bvh bvh, Vector3 eye, AimCone cone, int maxRefs = 300)
    {
        var seen = VisibleEdges(f, bvh, eye, cone);
        var refs = new List<AimRef>();
        Corners(f, eye, cone, seen, refs);
        Intersections(eye, cone, seen, refs);

        // One reference per 0.15° cell: the best.
        var best = new Dictionary<(int, int), AimRef>();
        foreach (var r in refs)
        {
            var k = ((int)MathF.Round(r.Pitch / 0.15f), (int)MathF.Round(r.Yaw / 0.15f));
            if (!best.TryGetValue(k, out var o) || o.Score < r.Score) best[k] = r;
        }
        return best.Values.OrderByDescending(r => r.Score).Take(maxRefs).ToList();
    }

    private static bool InCone(AimCone cone, Vector3 dir)
    {
        var (p, y) = Angles(dir);
        return cone.Contains(p, y);
    }

    private static List<Seen> VisibleEdges(MapFeatures f, Bvh bvh, Vector3 eye, AimCone cone)
    {
        var list = new List<Seen>();
        var edges = f.Edges;
        for (int i = 0; i < edges.Count; i++)
        {
            var e = edges[i];
            var va = e.A - eye; var vb = e.B - eye;
            float la = va.Length(), lb = vb.Length();
            if (la > MaxDistance && lb > MaxDistance) continue;
            if (la < 24f || lb < 24f) continue;
            var da = va / la; var db = vb / lb;
            float ang = MathF.Acos(Math.Clamp(Vector3.Dot(da, db), -1f, 1f)) / Deg;
            if (ang < MinAngularLength) continue;
            var mid = Vector3.Normalize(da + db);
            if (!InCone(cone, da) && !InCone(cone, db) && !InCone(cone, mid)) continue;

            // Visibility along the edge: keep the longest visible run.
            int n = Math.Clamp((int)MathF.Ceiling(ang / 0.5f) + 1, 2, 16);
            int bestStart = -1, bestLen = 0, runStart = -1;
            for (int s = 0; s <= n; s++)
            {
                bool vis = false;
                if (s < n)
                {
                    float t = n == 1 ? 0.5f : s / (float)(n - 1);
                    var p = Vector3.Lerp(e.A, e.B, t);
                    vis = bvh.LineOfSight(eye, p);
                }
                if (vis) { if (runStart < 0) runStart = s; }
                else if (runStart >= 0)
                {
                    if (s - runStart > bestLen) { bestLen = s - runStart; bestStart = runStart; }
                    runStart = -1;
                }
            }
            if (bestLen < 2) continue;
            float t0 = bestStart / (float)(n - 1), t1 = (bestStart + bestLen - 1) / (float)(n - 1);
            var A = Vector3.Lerp(e.A, e.B, t0); var B = Vector3.Lerp(e.A, e.B, t1);
            var dA = Vector3.Normalize(A - eye); var dB = Vector3.Normalize(B - eye);
            float visAng = MathF.Acos(Math.Clamp(Vector3.Dot(dA, dB), -1f, 1f)) / Deg;
            if (visAng < MinAngularLength) continue;
            var nrm = Vector3.Cross(dA, dB);
            if (nrm.LengthSquared() < 1e-12f) continue;

            var sn = new Seen
            {
                Edge = i, A = A, B = B, DA = dA, DB = dB, DMid = Vector3.Normalize(dA + dB),
                N = Vector3.Normalize(nrm), AngLen = visAng, HasVA = t0 < 1e-4f, HasVB = t1 > 1 - 1e-4f,
            };
            Classify(bvh, eye, e, sn);
            if (sn.Quality > 0) list.Add(sn);
        }
        return list;
    }

    /// <summary>Silhouette against the sky, against a far background, or a crease on a surface.</summary>
    private static void Classify(Bvh bvh, Vector3 eye, MapFeatures.Edge e, Seen s)
    {
        var mid = (s.A + s.B) * 0.5f;
        float depth = Vector3.Distance(eye, mid);
        var dir = Vector3.Normalize(mid - eye);
        var side = s.N; // perpendicular to the line on screen
        float off = MathF.Max(0.25f * Deg, 3f / depth);
        float Far(Vector3 d) => bvh.Raycast(eye, Vector3.Normalize(d), SkyDistance, out float dist, out _) ? dist : float.PositiveInfinity;
        float d1 = Far(dir + side * off), d2 = Far(dir - side * off);
        float near = MathF.Min(d1, d2), far = MathF.Max(d1, d2);
        if (float.IsPositiveInfinity(far) && near < depth * 1.2f + 32f) { s.Quality = 1.0f; s.What = "sky edge"; return; }
        if (far > depth * 1.3f + 96f && near < depth * 1.2f + 32f) { s.Quality = 0.8f; s.What = "outline"; return; }
        if (e.Open) { s.Quality = 0.2f; s.What = "seam"; return; }
        s.Quality = e.Crease >= 60f ? 0.6f : 0.4f;
        s.What = "edge";
    }

    private static float ScreenAngle(Vector3 n1, Vector3 n2) =>
        MathF.Acos(Math.Clamp(MathF.Abs(Vector3.Dot(n1, n2)), 0f, 1f)) / Deg;

    private static void Corners(MapFeatures f, Vector3 eye, AimCone cone, List<Seen> seen, List<AimRef> refs)
    {
        var atVertex = new Dictionary<int, List<Seen>>();
        foreach (var s in seen)
        {
            var e = f.Edges[s.Edge];
            if (s.HasVA) (atVertex.TryGetValue(e.VA, out var l) ? l : atVertex[e.VA] = []).Add(s);
            if (s.HasVB) (atVertex.TryGetValue(e.VB, out var l2) ? l2 : atVertex[e.VB] = []).Add(s);
        }
        foreach (var (v, list) in atVertex)
        {
            if (list.Count < 2) continue;
            var p = f.Vertices[v];
            var dir = Vector3.Normalize(p - eye);
            if (!InCone(cone, dir)) continue;
            float bestScore = 0; Seen? b1 = null, b2 = null; float bestAng = 0;
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                {
                    float a = ScreenAngle(list[i].N, list[j].N);
                    if (a < MinScreenAngle) continue;
                    float q = MathF.Min(list[i].Quality, list[j].Quality) * (0.75f + 0.25f * a / 90f);
                    if (q > bestScore) { bestScore = q; b1 = list[i]; b2 = list[j]; bestAng = a; }
                }
            if (b1 is null || b2 is null) continue;
            var (pitch, yaw) = Angles(dir);
            string what = b1.What == b2.What ? "two " + b1.What + "s" : $"{Article(b1.What)} and {Article(b2.What)}";
            refs.Add(new AimRef(RefKind.Corner, dir, pitch, yaw, p, 100f * bestScore,
                FormattableString.Invariant($"corner of {what} ({bestAng:0}°)"),
                b1.A, b1.B, b2.A, b2.B, 0f));
        }
    }

    private static void Intersections(Vector3 eye, AimCone cone, List<Seen> seen, List<AimRef> refs)
    {
        var lines = seen.Where(s => s.Quality >= 0.4f && s.AngLen >= 1f).OrderByDescending(s => s.Quality * s.AngLen).Take(400).ToList();
        for (int i = 0; i < lines.Count; i++)
            for (int j = i + 1; j < lines.Count; j++)
            {
                var a = lines[i]; var b = lines[j];
                if (a.Edge == b.Edge) continue;
                float ang = ScreenAngle(a.N, b.N);
                if (ang < MinScreenAngle) continue;
                var d = Vector3.Cross(a.N, b.N);
                if (d.LengthSquared() < 1e-12f) continue;
                d = Vector3.Normalize(d);
                if (Vector3.Dot(d, a.DMid) < 0) d = -d;
                if (Vector3.Dot(d, b.DMid) < 0.5f) continue;
                float ea = Extension(a, d), eb = Extension(b, d);
                if (ea > MathF.Min(MaxExtension, 1.5f * a.AngLen) || eb > MathF.Min(MaxExtension, 1.5f * b.AngLen)) continue;
                // A shared end point is a corner, found above.
                if (ea < 0.05f && eb < 0.05f && (Vector3.Distance(a.A, b.A) < 1 || Vector3.Distance(a.A, b.B) < 1 ||
                                                 Vector3.Distance(a.B, b.A) < 1 || Vector3.Distance(a.B, b.B) < 1)) continue;
                if (!InCone(cone, d)) continue;
                bool crossing = ea < 0.05f && eb < 0.05f;
                float ext = MathF.Max(ea, eb);
                float q = MathF.Min(a.Quality, b.Quality) * (0.75f + 0.25f * ang / 90f)
                          * (crossing ? 0.85f : 0.8f * (1f - 0.5f * ext / MaxExtension));
                float depth = 0.5f * (Vector3.Distance(eye, (a.A + a.B) * 0.5f) + Vector3.Distance(eye, (b.A + b.B) * 0.5f));
                var (pitch, yaw) = Angles(d);
                string what = a.What == b.What ? "two " + a.What + "s" : $"{Article(a.What)} and {Article(b.What)}";
                refs.Add(new AimRef(crossing ? RefKind.Crossing : RefKind.Intersection, d, pitch, yaw, eye + d * depth, 100f * q,
                    crossing
                        ? FormattableString.Invariant($"where {what} cross ({ang:0}°)")
                        : FormattableString.Invariant($"where {what} meet when extended {ext:0.0}° ({ang:0}°)"),
                    a.A, a.B, b.A, b.B, ext));
            }
    }

    private static string Article(string w) => (w[0] is 'a' or 'e' or 'i' or 'o' or 'u' ? "an " : "a ") + w;

    /// <summary>Angle from d to the visible piece of the line (0 if d lies on it).</summary>
    private static float Extension(Seen s, Vector3 d)
    {
        float ab = MathF.Acos(Math.Clamp(Vector3.Dot(s.DA, s.DB), -1f, 1f));
        float ad = MathF.Acos(Math.Clamp(Vector3.Dot(s.DA, d), -1f, 1f));
        float db = MathF.Acos(Math.Clamp(Vector3.Dot(d, s.DB), -1f, 1f));
        if (ad + db <= ab + 1e-4f) return 0f;
        return MathF.Min(ad, db) / Deg;
    }
}
