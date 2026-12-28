using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Util;

namespace UtilityFinder.Search;

/// <summary>A clear point in the map's textures: the middle of a spot, or a corner where texture lines meet.</summary>
/// <param name="Quality">0..1: contrast, how unlike its surroundings it is, and room around it in the allowed area.</param>
public sealed record Detail(Vector3 Point, float Quality, string Note)
{
    /// <summary>Which way a line runs, seen from the eye (zero for points).</summary>
    public Vector3 Line { get; init; }
}

/// <summary>A clear corner on (or close to) one of the full-screen crosshair's lines, so many degrees from the middle (right and up: positive).</summary>
public sealed record LineMark(Vector3 Point, float Degrees, float Quality)
{
    /// <summary>A line about a pixel wide (a scratch, a crack, a cable), not an edge.</summary>
    public bool Thin { get; init; }
}

/// <summary>An edge the crosshair, looking straight down, reaches when the player has moved Slide units along a wall.</summary>
public sealed record EdgeUnder(float Slide, Vector3 Point, Vector3 A, Vector3 B, float Quality, string Note);

/// <summary>
/// Looks at the map's textures (MapLook) the way a player does and finds a point that is easy to put the crosshair on:
/// it must stand out in both directions (a straight line only fixes one), and not be one of many alike nearby (the
/// seventh of twenty identical bricks is no help).
/// </summary>
public sealed class DetailFinder(MapLook look)
{
    /// <summary>One screen pixel at 1080p, in degrees, at the middle of the screen.</summary>
    public const float Pixel = 0.079f;
    /// <summary>Weakest contrast that counts, and the contrast that counts as fully clear (colour steps of 0..1).</summary>
    private const float MinContrast = 0.030f, FullContrast = 0.12f;
    /// <summary>Below this a detail is too faint or too alike its surroundings to be worth pointing at.</summary>
    public const float MinQuality = 0.4f;
    private const string PatternNote = "clear corner";
    private const string AgainstSky = " against the sky";
    private const float SkyBonus = 1.25f;
    private const int Patch = 6;       // half size of the compared patch, in samples
    private const int Crowd = 24;      // how far around marks of the same kind count as a crowd, in samples
    private const int Rival = 16;      // how far around to look for lookalikes, in samples

    /// <summary>What the player sees along a ray, things without collision included (hanging lamps, cables, signs).</summary>
    public bool See(Vector3 eye, Vector3 dir, float max, out float dist, out Vector3 normal)
        => look.See(eye, dir, max, Pixel * MathUtil.Deg, out _, out dist, out normal, out _);

    /// <summary>The best detail inside a lineup's aim window (outline points on the surfaces, seen from the eye).</summary>
    public List<Detail> InAimWindow(Vector3 eye, float pitch, float yaw, IReadOnlyList<Vector3> window, int max = 4)
    {
        var f = MathUtil.Forward(pitch, yaw);
        var right = new Vector3(MathF.Sin(yaw * MathUtil.Deg), -MathF.Cos(yaw * MathUtil.Deg), 0);
        var up = Vector3.Cross(right, f);
        const float step = Pixel * MathUtil.Deg;
        // the window on the view plane, in samples
        var poly = window.Select(p => { var d = p - eye; float z = Vector3.Dot(d, f); return new Vector2(Vector3.Dot(d, right) / z / step, Vector3.Dot(d, up) / z / step); }).ToList();
        int half = (int)Math.Min(24, MathF.Ceiling(poly.Max(p => MathF.Max(MathF.Abs(p.X), MathF.Abs(p.Y))))) + Rival + Patch + 2;
        return Find(half, (x, y) => (eye, Vector3.Normalize(f + right * (x * step) + up * (y * step))), step, poly, 3f, _ => true, max);
    }

    /// <summary>
    /// Aims with little room in one direction only (narrow left and right, roomy up and down, or the other way round)
    /// need just one line to go by, along the roomy direction: an edge to put the crosshair on, or a bar to centre it
    /// on (a post, a beam: both its edges are in view, the crosshair goes halfway between them). The line may also end
    /// short of the aim point: the arms of the crosshair point along it ("in line with the bar above").
    /// </summary>
    /// <param name="alone">The line is all there is to go by; false: something else (the full-screen crosshair) fixes the aim
    /// along the line, so it may run any way through the window.</param>
    public List<Detail> Guides(Vector3 eye, float pitch, float yaw, IReadOnlyList<Vector3> window, int max = 3, bool alone = true)
    {
        var f = MathUtil.Forward(pitch, yaw);
        var right = new Vector3(MathF.Sin(yaw * MathUtil.Deg), -MathF.Cos(yaw * MathUtil.Deg), 0);
        var up = Vector3.Cross(right, f);
        const float step = Pixel * MathUtil.Deg;
        var poly = window.Select(p => { var d = p - eye; float z = Vector3.Dot(d, f); return new Vector2(Vector3.Dot(d, right) / z / step, Vector3.Dot(d, up) / z / step); }).ToList();
        var mid = poly.Aggregate(Vector2.Zero, (a, b) => a + b) / poly.Count;
        const int reach = 14, along = 5;           // samples: how far a bar's edges may be from its middle, half the length compared
        const int beyond = 20;                     // samples: how far from the aim point a line may end (1.2°)
        // an outline may be faint; a change of colour alone must be clearer (below)
        const float faint = 0.018f, clear = 0.07f;
        const float MinRoom = -0.6f;               // the window is measured in 16 directions only; every aim is thrown again from there
        const float minQuality = 0.3f;             // a guide fixes the direction that matters; the ring shows the other
        const int half = 30;
        const int size = half * 2 + 1;
        var img = new Vector3[size * size];
        var seen = new (Vector3 at, Vector3 n)[size * size];
        Vector3 Dir(Vector2 p) => Vector3.Normalize(f + right * (p.X * step) + up * (p.Y * step));
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int k = y * size + x;
                var ray = Dir(mid + new Vector2(x - half, y - half));
                if (look.See(eye, ray, 6000f, step, out img[k], out float d, out var nn, out _)) { seen[k] = (eye + ray * d, nn); continue; }
                img[k] = new Vector3(0.6f, 0.75f, 0.95f);
            }
        Blur(img, size);
        Vector3 At(Vector2 p) // around mid
        {
            float x = Math.Clamp(p.X + half, 0, size - 1.001f), y = Math.Clamp(p.Y + half, 0, size - 1.001f);
            int x0 = (int)x, y0 = (int)y; float fx = x - x0, fy = y - y0; int k = y0 * size + x0;
            return Vector3.Lerp(Vector3.Lerp(img[k], img[k + 1], fx), Vector3.Lerp(img[k + size], img[k + size + 1], fx), fy);
        }

        // does one surface end and another begin between two samples: one isn't on the other's plane, or faces another way
        bool Other((Vector3 at, Vector3 n) a, (Vector3 at, Vector3 n) b)
        {
            if (a.n == default || b.n == default) return a.n != b.n; // the sky
            if (Vector3.Dot(a.n, b.n) < 0.8f) return true;
            float tol = 0.25f + 0.002f * Vector3.Distance(eye, a.at);
            var ab = b.at - a.at;
            return MathF.Abs(Vector3.Dot(a.n, ab)) > tol && MathF.Abs(Vector3.Dot(b.n, ab)) > tol;
        }
        bool Parts(Vector2 p, Vector2 q) => Other(seen[Index(p)], seen[Index(q)]);
        static int Index(Vector2 p) => Math.Clamp((int)MathF.Round(p.Y) + half, 0, size - 1) * size + Math.Clamp((int)MathF.Round(p.X) + half, 0, size - 1);

        var found = new List<(Detail d, Vector2 at)>();
        const int n = reach * 4 + 1; // half-sample steps across
        var edge = new float[n]; var outlined = new bool[n]; var pieces = new float[3, n];
        for (int ang = 0; ang < 24; ang++)
        {
            float a = ang * MathF.PI / 24;
            var v = new Vector2(MathF.Cos(a), MathF.Sin(a)); // the line runs this way
            var u = new Vector2(-v.Y, v.X);
            var (ulo, uhi) = Chord(mid, u); var (vlo, vhi) = Chord(mid, v);
            float roomAlong = (vhi - vlo) / 2, roomAcross = (uhi - ulo) / 2;
            // only along the roomy direction, and the crosshair must be able to drift 0.2° along the line
            if (alone && (roomAlong < 2.5f || roomAlong < roomAcross * 1.2f || roomAcross < 0.4f)) continue;
            float free = alone ? MathF.Min(1f, roomAlong / 4f) : 1f;
            string lean = MathF.Abs(v.Y) > 0.94f ? "vertical" : MathF.Abs(v.X) > 0.94f ? "horizontal" : "slanted";
            // the crosshair's arms point straight up, down, left and right: only such lines can be continued by eye
            bool arm = MathF.Max(MathF.Abs(v.X), MathF.Abs(v.Y)) > 0.995f;
            foreach (int off in arm ? new[] { 0, 7, -7, 14, -14, beyond, -beyond } : [0])
            {
                // steps in colour across the line, averaged along a piece of it: straight edges add up, texture cancels out
                for (int i = 0; i < n; i++)
                {
                    float s = (i - reach * 2) * 0.5f;
                    var sum = Vector3.Zero; int parts = 0;
                    for (int third = 0, t = -along; third < 3; third++)
                    {
                        var part = Vector3.Zero; int count = third == 1 ? 3 : 4;
                        for (int c = 0; c < count; c++, t++)
                        {
                            Vector2 p = u * (s + 1f) + v * (off + t), q = u * (s - 1f) + v * (off + t);
                            part += At(p) - At(q);
                            if (Parts(p, q)) parts++;
                        }
                        sum += part;
                        pieces[third, i] = part.Length() / count / 1.732f;
                    }
                    edge[i] = sum.Length() / (2 * along + 1) / 1.732f;
                    // the outline of an object is clear to see even where its colour is close to what is behind it
                    float outline = parts / (2f * along + 1);
                    outlined[i] = outline >= 0.6f && edge[i] > 0.006f;
                    if (outlined[i]) edge[i] = MathF.Max(edge[i], 0.055f * outline + 0.2f * edge[i]);
                }
                var peaks = new List<(float s, float e, int i, bool exact)>();
                for (int i = 2; i < n - 2; i++)
                    if (edge[i] > faint && edge[i] >= edge[i - 1] && edge[i] > edge[i + 1] && edge[i] >= edge[i - 2] && edge[i] > edge[i + 2])
                    {
                        // an edge responds over a few steps: its middle is the edge
                        float sw = 0, ss = 0;
                        for (int k = Math.Max(0, i - 4); k <= Math.Min(n - 1, i + 4); k++)
                            if (edge[k] > edge[i] * 0.7f) { sw += edge[k]; ss += edge[k] * (k - reach * 2) * 0.5f; }
                        var cut = Outline(ss / sw, u, v, off);
                        if (cut is null && (outlined[i] || edge[i] < MinContrast * 1.2f || !Straight(i))) continue;
                        float at = cut ?? ss / sw;
                        // two responses of one edge (its outline and its colour): one
                        if (peaks.Count > 0 && at - peaks[^1].s < 2.5f)
                        {
                            var o = peaks[^1];
                            float both = o.exact == cut is not null ? (o.s * o.e + at * edge[i]) / (o.e + edge[i]) : o.exact ? o.s : at;
                            peaks[^1] = (both, MathF.Max(o.e, edge[i]), i, o.exact || cut is not null);
                        }
                        else peaks.Add((at, edge[i], i, cut is not null));
                    }
                float near = 0.85f * free * (1f - 0.007f * Math.Abs(off));
                string side = off == 0 ? "" : lean == "horizontal" ? (off * v.X > 0 ? " to its right" : " to its left") : off * v.Y > 0 ? " above" : " below";
                foreach (var p in peaks)
                    if (Room(p.s) is >= MinRoom and var room)
                    {
                        // another edge right beside it: which one was it?
                        float other = peaks.Where(o => o.i != p.i && MathF.Abs(o.s - p.s) < 6f).Select(o => o.e / p.e).DefaultIfEmpty(0).Max();
                        Add(p.s, near * Contrast(p.e) * Roomy(room) * (1f - 0.4f * MathF.Min(1f, other)), off == 0 ? $"{lean} edge" : $"point in line with the {lean} edge{side}");
                    }
                for (int i = 0; i + 1 < peaks.Count; i++)
                    for (int j = i + 1; j < peaks.Count; j++)
                    {
                        var (p, q) = (peaks[i], peaks[j]);
                        float width = q.s - p.s, m = (p.s + q.s) / 2, weak = MathF.Min(p.e, q.e);
                        if (peaks.Skip(i + 1).Take(j - i - 1).Any(o => o.e > weak * 0.6f)) break; // something else in between: not one bar
                        if (width < 4f || Room(m) is not (>= MinRoom and var room)) continue;
                        Add(m, near * Contrast(weak) * Roomy(room) * (1f - width / 90f), off == 0 ? $"middle of the {lean} bar" : $"point in line with the middle of the {lean} bar{side}");
                    }
            }
            // a change of colour: the three pieces of the line must show it at the same place, or it leans another way
            bool Straight(int i)
            {
                int lo = int.MaxValue, hi = int.MinValue;
                for (int third = 0; third < 3; third++)
                {
                    int at = i; float most = 0;
                    for (int k = Math.Max(0, i - 4); k <= Math.Min(n - 1, i + 4); k++)
                        if (pieces[third, k] > most) { most = pieces[third, k]; at = k; }
                    if (most < edge[i] * 0.5f) return false;
                    lo = Math.Min(lo, at); hi = Math.Max(hi, at);
                }
                return hi - lo <= 2;
            }
            float Contrast(float e) => MathF.Sqrt(Math.Clamp((e - faint) / (clear - faint), 0, 1));
            float Room(float s) => MathF.Min(s - ulo, uhi - s);
            static float Roomy(float room) => 0.6f + 0.4f * Math.Clamp(room / 1.5f, 0f, 1f); // how forgiving the aim is counts elsewhere

            void Add(float s, float q, string note)
            {
                if (q < minQuality) return;
                // halfway along what is left of the window there: most room in the direction the line doesn't fix
                var (lo, hi) = Chord(mid + u * s, v);
                var at = mid + u * s + v * ((lo + hi) / 2);
                var dir = Dir(at);
                if (lo == 0 && hi == 0) at = mid + u * s + v * ((vlo + vhi) / 2); // just outside the outline
                // a wire is hardly wider than a pixel: on it, not beside it
                string stuff = ""; float d = 0; bool on = false;
                foreach (float beside in (ReadOnlySpan<float>)[0f, 0.4f, -0.4f, 0.8f, -0.8f, 1.2f, -1.2f])
                    if (on = look.See(eye, Dir(at + u * beside), 6000f, step, out _, out d, out _, out stuff)) { dir = Dir(at + u * beside); break; }
                if (!on) return;
                if (stuff.Contains("cable")) note = note.Replace("edge", "wire");
                // one line is less to go by than a point
                found.Add((new Detail(eye + dir * d, q * 0.8f, note) { Line = Vector3.Normalize(right * v.X + up * v.Y) }, at));
            }
        }
        var best = new List<(Detail d, Vector2 at)>();
        foreach (var c in found.OrderByDescending(c => c.d.Quality))
        {
            if (best.Count >= max) break;
            if (best.All(b => Vector2.Distance(b.at, c.at) > 1.5f)) best.Add(c);
        }
        return best.Select(b => b.d).ToList();

        // exactly where an object's outline runs near an edge that was found: halved down between the two surfaces at
        // several places along the line (null: no outline there, only a change of colour)
        float? Outline(float s, Vector2 u, Vector2 v, int off)
        {
            var cuts = new List<float>();
            for (int t = -along; t <= along; t += 2)
            {
                (Vector3 at, Vector3 n) Cast(float x)
                {
                    var ray = Dir(mid + u * x + v * (off + t));
                    return look.See(eye, ray, 6000f, step, out _, out float d, out var n, out _) ? (eye + ray * d, n) : default;
                }
                float lo = s - 1.8f, hi = s + 1.8f;
                var left = Cast(lo); var right2 = Cast(hi);
                if (!Other(left, right2)) continue;
                for (int k = 0; k < 6; k++)
                {
                    float m = (lo + hi) / 2;
                    if (Other(left, Cast(m))) hi = m; else lo = m;
                }
                cuts.Add((lo + hi) / 2);
            }
            if (cuts.Count < 4) return null;
            cuts.Sort();
            if (cuts[^1] - cuts[0] > 1.2f) return null; // it leans another way than this line
            return cuts[cuts.Count / 2];
        }

        // how far the window reaches from a point, backwards and forwards along a direction
        (float lo, float hi) Chord(Vector2 from, Vector2 dir)
        {
            if (!MathUtil.PointInPolygon(from, poly)) return (0, 0);
            float lo = 0, hi = 0;
            while (hi < 24f && MathUtil.PointInPolygon(from + dir * (hi + 0.25f), poly)) hi += 0.25f;
            while (lo > -24f && MathUtil.PointInPolygon(from + dir * (lo - 0.25f), poly)) lo -= 0.25f;
            return (lo, hi);
        }
    }

    /// <summary>
    /// The best floor detail inside a standing area, as seen looking straight down from each place: where the crosshair
    /// rests when the player stands right.
    /// </summary>
    public List<Detail> OnFloor(Vector3 stand, float eyeHeight, IReadOnlyList<Vector3> area, int max = 4)
    {
        const float step = 0.25f; // units
        var eye = stand + new Vector3(0, 0, eyeHeight);
        var poly = area.Select(p => new Vector2((p.X - stand.X) / step, (p.Y - stand.Y) / step)).ToList();
        int half = (int)MathF.Ceiling(poly.Max(p => MathF.Max(MathF.Abs(p.X), MathF.Abs(p.Y)))) + Rival + Patch + 2;
        return Find(half, (x, y) => (eye + new Vector3(x * step, y * step, 0), -Vector3.UnitZ), step / eyeHeight, poly, 4f,
            h => h.n.Z > 0.7f && h.at.Z - stand.Z is > -12f and < 6f, max); // the player stands on the highest ground around
    }

    /// <summary>
    /// Corners along a line of the full-screen crosshair that the game shows while a grenade is held: for aims with nothing
    /// clear at the middle. Level: 45 degrees to both sides; upright: 32 down (the health bar is below) to 30 up (the
    /// score is above). A strip of <paramref name="slack"/> degrees on both sides of the line is looked at.
    /// </summary>
    public List<LineMark> AlongLine(Vector3 eye, float pitch, float yaw, bool level, float slack, int max = 5)
    {
        const float fine = 0.07f, across = 0.1f;
        var f = MathUtil.Forward(pitch, yaw);
        var right = new Vector3(MathF.Sin(yaw * MathUtil.Deg), -MathF.Cos(yaw * MathUtil.Deg), 0);
        var up = Vector3.Cross(right, f);
        var (axis, side) = level ? (right, up) : (up, right);
        var (from, to) = level ? (-45f, 45f) : (-32f, 30f);
        int n = (int)((to - from) / fine), rows = 2 * (int)MathF.Ceiling(slack / across) + 1;
        Vector3 Dir(float s, float o)
        {
            var (sin, cos) = MathF.SinCos(s * MathUtil.Deg);
            return Vector3.Normalize(f * cos + axis * sin + side * (o * MathUtil.Deg));
        }
        var seen = new (Vector3 at, Vector3 n)[n * rows];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < rows; j++)
            {
                var d = Dir(from + i * fine, (j - rows / 2) * across);
                if (look.See(eye, d, 6000f, Pixel * MathUtil.Deg, out _, out float dist, out var nn, out _)) seen[i * rows + j] = (eye + d * dist, nn);
            }
        bool Parts((Vector3 at, Vector3 n) a, (Vector3 at, Vector3 n) b)
        {
            if (a.n == default || b.n == default) return a.n != b.n;
            if (Vector3.Dot(a.n, b.n) < 0.8f) return true;
            float tol = 0.3f + 0.003f * Vector3.Distance(eye, a.at);
            var ab = b.at - a.at;
            return MathF.Abs(Vector3.Dot(a.n, ab)) > tol && MathF.Abs(Vector3.Dot(b.n, ab)) > tol;
        }
        // a corner: outlines crossing the strip and outlines running along it, close together
        const int near = 4;
        bool Along(int i) { for (int j = 0; j < rows; j++) if (Parts(seen[i * rows + j], seen[(i + 1) * rows + j])) return true; return false; }
        bool Across(int i) { for (int j = 0; j + 1 < rows; j++) if (Parts(seen[i * rows + j], seen[i * rows + j + 1])) return true; return false; }
        var places = new List<float>();
        float last = -999;
        for (int i = near; i < n - near - 1; i++)
        {
            float s = from + i * fine;
            if (MathF.Abs(s) < 1.5f || s - last < 0.45f || !Across(i)) continue;
            bool both = false;
            for (int k = -near; k <= near && !both; k++) both = Along(i + k);
            if (both) { places.Add(s); last = s; }
        }
        var res = new List<LineMark>();
        foreach (float s in places.OrderBy(MathF.Abs).Take(14))
        {
            var (p, y) = MathUtil.Angles(Dir(s, 0));
            foreach (var c in OutlineCorners(eye, p, y, 0.35f, 3, plain: true))
            {
                var d = Vector3.Normalize(c.Point - eye);
                if (MathF.Abs(MathF.Asin(Math.Clamp(Vector3.Dot(d, side), -1, 1))) / MathUtil.Deg > slack) continue;
                float at = MathF.Atan2(Vector3.Dot(d, axis), Vector3.Dot(d, f)) / MathUtil.Deg;
                if (res.Any(r => MathF.Abs(r.Degrees - at) < 0.1f)) continue;
                res.Add(new LineMark(c.Point, at, c.Quality * Unique(eye, c.Point) * (1f - MathF.Abs(at) / 120f))); // far out it is harder to watch
            }
        }
        // one of many alike close together (the knots of a wire fence) is easily mixed up
        return res.Select(r => r with { Quality = r.Quality / (1f + 0.12f * res.Count(o => o != r && MathF.Abs(o.Degrees - r.Degrees) < 2f)) })
            .OrderByDescending(r => r.Quality).Take(max).ToList();
    }

    /// <summary>
    /// Long upright lines the upright line of the full-screen crosshair can be laid on: the edge of a wall, a pipe, a crack, a
    /// strip of plaster. They say how far left or right to aim. What stands upright in the world is seen at one bearing at every
    /// height, so each bearing is followed up and down. <paramref name="slack"/>: how far to look sideways, in degrees.
    /// </summary>
    public List<LineMark> Uprights(Vector3 eye, float pitch, float yaw, float slack, int max = 4)
    {
        const float row = 0.125f, piece = 0.5f, shortest = 3f, full = 9f; // degrees along the line: sample, piece compared, shortest line, long enough
        // calibrated on a user's throw (2026-12-18, Dust2; screenshot): a white scratch one pixel wide and 2 degrees long, 19 degrees
        // below the aim, 0.04 brighter than the wall here and 0.06 in the game (light and finer layers add to it), was plain enough
        const float faint = 0.02f, clear = 0.06f, thinLoss = 1.6f, shortestThin = 1.5f, fullThin = 3.5f, thinEnough = 0.032f;
        float top = MathF.Max(-65f, pitch - 30f), bottom = MathF.Min(60f, pitch + 32f); // the score is above, the health bar below
        float col = Pixel / MathF.Cos(pitch * MathUtil.Deg); // a pixel at the aim, as a change of bearing
        int perPiece = (int)(piece / row), pieces = (int)((bottom - top) / piece), reach = (int)MathF.Ceiling(slack / Pixel), half = reach + 5, w = 2 * half + 1;
        if (pieces * piece < shortest) return [];
        // each piece of each bearing: its mean colour, and where it is when all of it lies on one surface
        var mean = new Vector3[pieces * w]; var halves = new float[pieces * w * 2];
        var hit = new (Vector3 at, Vector3 n)[pieces * perPiece * w];
        for (int r = 0; r < pieces * perPiece; r++)
            for (int x = 0; x < w; x++)
                for (int side = 0; side < 2; side++) // two samples half a pixel wide: one a pixel wide blurs a thin line away
                {
                    var ray = MathUtil.Forward(top + (r + 0.5f) * row, yaw - (x - half + (side - 0.5f) * 0.5f) * col);
                    bool on = look.See(eye, ray, 6000f, 0.5f * Pixel * MathUtil.Deg, out var c, out float d, out var n, out _);
                    if (on && side == 0) hit[r * w + x] = (eye + ray * d, n);
                    if (!on) c = new Vector3(0.6f, 0.75f, 0.95f);
                    mean[r / perPiece * w + x] += c / (2 * perPiece);
                    halves[(r / perPiece * w + x) * 2 + side] += (c.X + c.Y + c.Z) / (3 * perPiece);
                }
        bool Other(int a, int b)
        {
            var (p, q) = (hit[a], hit[b]);
            if (p.n == default || q.n == default) return p.n != q.n;
            if (Vector3.Dot(p.n, q.n) < 0.8f) return true;
            float tol = 0.3f + 0.003f * Vector3.Distance(eye, p.at);
            return MathF.Abs(Vector3.Dot(p.n, q.at - p.at)) > tol && MathF.Abs(Vector3.Dot(q.n, q.at - p.at)) > tol;
        }
        var outline = new bool[pieces * w];
        // how clearly a piece changes at a bearing: an edge between two shades or an outline; a thin line on one shade
        // (followed on its own: a scratch may run right beside an edge)
        (float edge, float line) Step(int i, int x)
        {
            Vector3 Of(int k) => mean[i * w + k];
            float edge = ((Of(x - 3) + Of(x - 2)) / 2 - (Of(x + 2) + Of(x + 3)) / 2).Length() / 1.732f;
            // one pixel lighter (or darker) than what is right beside it: further out the wall changes anyway
            float line = 0;
            for (int h = (i * w + x) * 2, s = 0; s < 2; s++, h++)
            {
                float m = (halves[h] + halves[h + 1]) / 2, l = (halves[h - 2] + halves[h - 3]) / 2, r = (halves[h + 3] + halves[h + 4]) / 2;
                line = MathF.Max(line, MathF.Max(m - MathF.Max(l, r), MathF.Min(l, r) - m));
            }
            int parts = 0;
            for (int k = 0; k < perPiece; k++) if (Other((i * perPiece + k) * w + x - 1, (i * perPiece + k) * w + x + 1)) parts++;
            outline[i * w + x] = parts >= perPiece * 0.8f;
            return (MathF.Max(edge, outline[i * w + x] ? 0.06f : 0f), line);
        }
        var (edges, lines) = (new float[pieces * w], new float[pieces * w]);
        for (int i = 0; i < pieces; i++) for (int x = 4; x < w - 4; x++) (edges[i * w + x], lines[i * w + x]) = Step(i, x);
        var found = new List<(LineMark m, int x, bool thin)>();
        foreach (var step in new[] { edges, lines })
        for (int x = half - reach; x <= half + reach; x++)
            for (int i = 0; i < pieces; i++)
            {
                // it goes on as long as the pieces show it; a few may be missing
                int last = i - 1, missing = 0, shown = 0; float sum = 0;
                if (!Clear(i)) continue;
                for (int k = i; k < pieces && missing < 3; k++)
                    if (Clear(k)) { last = k; missing = 0; shown++; sum += step[k * w + x]; } else missing++;
                float length = (last - i + 1) * piece, strong = sum / shown;
                bool thin = step == lines;
                if (length >= (thin && strong >= thinEnough ? shortestThin : shortest) && shown * piece >= 0.6f * length)
                {
                    // sampled once or twice across, a line a pixel wide shows weaker than in the game (the scratch: 8-12 of 255 here, 14-20 there)
                    float contrast = MathF.Sqrt(Math.Clamp((strong * (thin ? thinLoss : 1f) - faint) / (clear - faint), 0, 1));
                    // the point to show: on the line, nearest to the aim, but clear of the small crosshair
                    float at = Math.Clamp(pitch + 3f, top + i * piece + 0.25f, top + (last + 1) * piece - 0.25f), away = MathF.Abs(at - pitch);
                    // a soft edge shows over a few bearings: its middle. A ragged one wanders from piece to piece
                    float weight = 0, middle = 0, wander = 0; int outlined = 0;
                    for (int k = i; k <= last; k++)
                    {
                        float of = 0, where = 0;
                        if (outline[k * w + x - 1] || outline[k * w + x] || outline[k * w + x + 1]) outlined++;
                        for (int b = -2; b <= 2; b++) { float s = MathF.Max(0, step[k * w + x + b] - 0.5f * step[k * w + x]); of += s; where += s * b; }
                        if (of <= 0) continue;
                        weight += of; middle += where; wander += MathF.Abs(where / of);
                    }
                    float straight = 1f - 0.35f * MathF.Min(1f, wander / (last - i + 1));
                    if (!thin && 2 * outlined < last - i + 1) straight *= 0.8f; // only a change of shade: vague to lay a line on
                    float quality = contrast * straight * (0.5f + 0.5f * MathF.Min(1f, length / (thin ? fullThin : full))) * (1f - away / 120f);
                    var ray = MathUtil.Forward(at, yaw - (x - half + (weight > 0 ? middle / weight : 0)) * col);
                    if (quality >= 0.3f && away >= 1f && look.See(eye, ray, 6000f, Pixel * MathUtil.Deg, out _, out float d, out _, out _))
                        found.Add((new LineMark(eye + ray * d, pitch - at, quality) { Thin = thin }, x, thin));
                }
                i = last;
                bool Clear(int k)
                {
                    float s = step[k * w + x];
                    return s > faint && s >= 0.999f * MathF.Max(MathF.Max(step[k * w + x - 1], step[k * w + x + 1]), 0.9f * MathF.Max(step[k * w + x - 2], step[k * w + x + 2]));
                }
            }
        var best = new List<(LineMark m, int x, bool thin)>();
        foreach (var f in found.OrderByDescending(f => f.m.Quality))
            if (best.All(b => Math.Abs(b.x - f.x) > (b.thin == f.thin ? 2 : 1))) best.Add(f); // a scratch beside an edge is another line
        // several alike side by side (the bars of a gate) are easily mixed up
        return best.Select(b => b.m with { Quality = b.m.Quality / (1f + 0.15f * best.Count(o => o.x != b.x && o.m.Quality > 0.7f * b.m.Quality)) })
            .OrderByDescending(m => m.Quality).Take(max).ToList();
    }

    /// <summary>What lookalikes near a mark and busy surroundings (a corrugated roof full of bars) leave of its worth.</summary>
    public float Unique(Vector3 eye, Vector3 mark)
    {
        var (alike, busy) = Lookalikes(eye, mark);
        return 1f / ((1f + 0.35f * MathF.Max(0, alike - 1f)) * (1f + 3f * MathF.Max(0, busy - 0.35f)));
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int, int, int, int, int), (float alike, float busy)> _alike = new();

    /// <summary>Brightness seen around a direction, NaN where not looked yet. Each thread keeps its last few: one lineup's marks are looked at one after the other.</summary>
    /// <remarks>It knows its finder by a key only: the threads live on, and the map's textures must not stay in memory with them.</remarks>
    private sealed record Around(object Of, Vector3 Eye, float Pitch, float Yaw, Vector3 F, Vector3 Right, Vector3 Up, float[] Seen);
    [ThreadStatic] private static List<Around>? _around;
    private readonly object _key = new();

    private static Around ViewAround(object of, Vector3 eye, float pitch, float yaw, int wide)
    {
        var kept = _around ??= [];
        int i = kept.FindIndex(a => a.Of == of && a.Pitch == pitch && a.Yaw == yaw && Vector3.DistanceSquared(a.Eye, eye) < 1f);
        Around view;
        if (i >= 0) { view = kept[i]; kept.RemoveAt(i); }
        else
        {
            var f = MathUtil.Forward(pitch, yaw);
            var right = new Vector3(MathF.Sin(yaw * MathUtil.Deg), -MathF.Cos(yaw * MathUtil.Deg), 0);
            view = new(of, eye, pitch, yaw, f, right, Vector3.Cross(right, f), new float[wide * wide]);
            Array.Fill(view.Seen, float.NaN);
        }
        kept.Add(view);
        if (kept.Count > 12) kept.RemoveAt(0);
        return view;
    }

    /// <summary>
    /// How many places within 4 degrees look like this one (the teeth of a battlement, the bars of a roof): which of them was
    /// it? Nearer ones are mixed up more easily and count more. The view around the mark is compared with itself, shifted.
    /// And how much of what is 2 to 4 degrees around it changes about as much as the mark itself (0..1).
    /// </summary>
    public (float alike, float busy) Lookalikes(Vector3 eye, Vector3 mark)
    {
        var at = mark - eye; // seen from a few units away it looks the same
        var key = ((int)MathF.Round(eye.X / 8), (int)MathF.Round(eye.Y / 8), (int)MathF.Round(eye.Z / 8), (int)MathF.Round(mark.X / 2), (int)MathF.Round(mark.Y / 2), (int)MathF.Round(mark.Z / 2));
        if (_alike.TryGetValue(key, out var known)) return known;
        const float step = 0.1f; const int patch = 8, far = 40, half = patch + far, size = 2 * half + 1, close = 5;
        // marks close together share what is seen around them: the view belongs to the 2 degree cell the mark is in
        var (pitch, yaw) = MathUtil.Angles(at);
        const int play = 16, wide = 2 * (half + play) + 1;
        var view = ViewAround(_key, eye, MathF.Round(pitch / 2f) * 2f, MathF.Round(yaw / 2f) * 2f, wide);
        var f = Vector3.Normalize(at); float depth = Vector3.Dot(f, view.F) * step * MathUtil.Deg;
        int mx = (int)MathF.Round(Vector3.Dot(f, view.Right) / depth) + play, my = (int)MathF.Round(Vector3.Dot(f, view.Up) / depth) + play;
        if (mx < 0 || my < 0 || mx > 2 * play || my > 2 * play) return _alike[key] = (0, 0); // can't be: a cell is 1 degree to each side
        var v = new float[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int k = (y + my) * wide + x + mx;
                if (float.IsNaN(view.Seen[k]))
                    view.Seen[k] = look.See(view.Eye, Vector3.Normalize(view.F + view.Right * ((x + mx - half - play) * step * MathUtil.Deg) + view.Up * ((y + my - half - play) * step * MathUtil.Deg)), 6000f, step * MathUtil.Deg, out var c, out _, out _, out _)
                        ? (c.X + c.Y + c.Z) / 3 : 1.1f; // the sky is brighter than all else
                v[y * size + x] = view.Seen[k];
            }
        const int n = (2 * patch + 1) * (2 * patch + 1);
        // sums of everything up and left of a place: those of a patch are four look-ups
        var sums = new double[(size + 1) * (size + 1)]; var squares = new double[(size + 1) * (size + 1)];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int k = (y + 1) * (size + 1) + x + 1; double a = v[y * size + x];
                sums[k] = a + sums[k - 1] + sums[k - size - 1] - sums[k - size - 2];
                squares[k] = a * a + squares[k - 1] + squares[k - size - 1] - squares[k - size - 2];
            }
        (float mean, float dev) Of(int cx, int cy)
        {
            int a = (cy - patch) * (size + 1) + cx - patch, b = a + 2 * patch + 1, c = a + (2 * patch + 1) * (size + 1), d = c + 2 * patch + 1;
            float s = (float)(sums[d] - sums[b] - sums[c] + sums[a]), ss = (float)(squares[d] - squares[b] - squares[c] + squares[a]);
            return (s / n, MathF.Sqrt(MathF.Max(0, ss / n - s / n * (s / n))));
        }
        var own = Of(half, half);
        float alike = 0; int busy = 0, looked = 0;
        if (own.dev > 0.004f)
        {
            const int w = 2 * far + 1;
            var same = new float[w * w];
            for (int dy = -far; dy <= far; dy++)
                for (int dx = -far; dx <= far; dx++)
                {
                    if (dx * dx + dy * dy > far * far) continue;
                    var other = Of(half + dx, half + dy);
                    if (dx * dx + dy * dy > 18 * 18) { looked++; if (other.dev > 0.7f * own.dev) busy++; }
                    if (other.dev < 0.4f * own.dev || other.dev > 2.5f * own.dev) continue;
                    float sum = 0;
                    for (int y = -patch; y <= patch; y++)
                        for (int x = -patch; x <= patch; x++)
                            sum += (v[(half + y) * size + half + x] - own.mean) * (v[(half + dy + y) * size + half + dx + x] - other.mean);
                    same[(dy + far) * w + dx + far] = sum / n / (own.dev * other.dev);
                }
            for (int dy = -far + 2; dy <= far - 2; dy++)
                for (int dx = -far + 2; dx <= far - 2; dx++)
                {
                    float s = same[(dy + far) * w + dx + far], away = MathF.Sqrt(dx * dx + dy * dy);
                    if (s < 0.7f || away < close) continue;
                    bool top = true;
                    for (int y = -2; y <= 2 && top; y++) for (int x = -2; x <= 2 && top; x++) if ((x != 0 || y != 0) && same[(dy + y + far) * w + dx + x + far] >= s) top = false;
                    if (top) alike += (s - 0.6f) / 0.3f * (1f - 0.5f * away / far);
                }
        }
        return _alike[key] = (alike, looked == 0 ? 0 : busy / (float)looked);
    }

    /// <summary>A mark at a tick less clear than this isn't used.</summary>
    private const float Worth = 0.35f;

    /// <summary>
    /// What the ticks of the full-screen crosshair are on: a corner fixes the aim fully, an edge across the line fixes the
    /// direction along it (a ledge at 1y says how high to aim). <paramref name="across"/> and <paramref name="high"/>: how
    /// far the aim may still move sideways and up or down, in degrees.
    /// </summary>
    public List<BigCrosshair.Mark> AtTicks(Vector3 eye, float pitch, float yaw, float across, float high)
    {
        var view = new BigCrosshair.View(pitch, yaw);
        var res = new List<BigCrosshair.Mark>();
        float most = 0;
        foreach (var (level, n) in BigCrosshair.Ticks) Look(level, n, false);
        // the tips only when no tick has something good at its middle: they take twice as long to look at as the middles
        if (most < 0.5f) foreach (var (level, n) in BigCrosshair.Ticks) Look(level, n, true);
        return res.Where(r => r.Quality >= Worth).OrderByDescending(r => r.Quality).ToList();

        void Look(bool level, int n, bool tips)
        {
            float at = n * BigCrosshair.Tick, easy = 1f - MathF.Abs(at) / 120f;
            string name = BigCrosshair.Name(level, n);
            var tick = view.Along(level, at);
            var course = view.Course(level, at);
            var side = Vector3.Cross(tick, course);
            float along = level ? across : high, aside = level ? high : across;
            var (p, y) = MathUtil.Angles(tick);
            var lines = new List<Straight>();
            float wide = Math.Clamp(MathF.Max(along, aside), 0.4f, 0.7f);
            // a corner, or a mark on a surface (where a groove ends, a chip), at the middle of the tick; with nothing good there, at its tips
            foreach (int tip in tips ? (ReadOnlySpan<int>)[1, -1] : [0])
            {
                var to = view.At(level, n, tip);
                var (tp, ty) = MathUtil.Angles(to);
                var marks = tip == 0 ? Outlines(eye, p, y, wide, 4, true, lines) : Outlines(eye, tp, ty, wide, 4, true, null);
                if (marks.All(m => m.Quality < 0.5f))
                    marks.AddRange(InAimWindow(eye, tp, ty, Enumerable.Range(0, 16).Select(i => MathF.SinCos(i * MathF.PI / 8))
                        .Select(a => eye + Vector3.Normalize(to + (course * a.Cos + side * a.Sin) * ((wide + 0.3f) * MathUtil.Deg)) * 100f).ToList(), 4).Where(m => !m.Note.Contains("outlines")));
                foreach (var c in marks)
                {
                    var d = Vector3.Normalize(c.Point - eye);
                    if (MathF.Abs(Vector3.Dot(d - to, course)) > along * MathUtil.Deg || MathF.Abs(Vector3.Dot(d - to, side)) > aside * MathUtil.Deg) continue;
                    float quality = c.Quality * easy * (tip == 0 ? 1f : 0.95f);
                    if (quality < Worth) continue;
                    quality *= Unique(eye, c.Point);
                    most = MathF.Max(most, quality);
                    // two planes through the corner: along the line and across it
                    res.Add(new(BigCrosshair.TickOn(level, n, Vector3.Normalize(Vector3.Cross(d, side)), tip), BigCrosshair.TickOn(level, n, Vector3.Normalize(Vector3.Cross(d, course)), tip),
                        level, n, c.Point, quality, $"{BigCrosshair.Name(level, n)} mark{(tip == 0 ? "" : $"'s {BigCrosshair.Name(level, n, tip)[(BigCrosshair.Name(level, n).Length + 1)..]}")} on the {(c.Note.Contains("outlines") ? "corner" + (c.Note.EndsWith(AgainstSky) ? AgainstSky : "") : c.Note)}") { Tip = tip });
                }
            }
            if (tips) return;
            var kept = new List<(Straight s, float off)>();
            foreach (var s in lines.OrderByDescending(s => s.Quality))
            {
                float steep = Vector3.Dot(s.Plane, course);
                if (MathF.Abs(steep) < 0.8f) continue; // it must cross the line, not run along it
                float off = -Vector3.Dot(s.Plane, tick) / steep / MathUtil.Deg;
                if (MathF.Abs(off) <= 0.5f && kept.All(k => MathF.Abs(k.off - off) > 0.1f)) kept.Add((s, off));
            }
            foreach (var (s, off) in kept.Where(k => MathF.Abs(k.off) <= along))
            {
                // the nearer of the two surfaces is the one whose outline it is
                var to = Vector3.Normalize(tick + course * (off * MathUtil.Deg));
                float dist = new[] { -0.1f, 0f, 0.1f }.Min(t => look.See(eye, Vector3.Normalize(to + course * (t * MathUtil.Deg)), 6000f, Pixel * MathUtil.Deg, out _, out float d, out _, out _) ? d : 6000f);
                if (dist >= 6000f) continue;
                res.Add(new(BigCrosshair.TickOn(level, n, s.Plane), null, level, n, eye + to * dist,
                    0.9f * s.Quality * easy / (1f + 0.25f * (kept.Count - 1)), $"{name} mark on the {(level ? "vertical" : "horizontal")} edge"));
            }
        }
    }

    /// <summary>
    /// Corners where the outlines of things meet, within <paramref name="radius"/> degrees of an aim: the tip of a tarp,
    /// the end of a beam, a ledge running into a post. InAimWindow looks for change in both directions and misses blunt
    /// ones. Around such a corner, the same edges leave in the same directions at every distance.
    /// </summary>
    /// <param name="plain">Only corners one sees from the corner of the eye: long edges that differ clearly in colour and
    /// meet at a clear angle (for the far ends of the full-screen crosshair).</param>
    /// <remarks>Corners against the sky (antennas, roof edges) are the easiest to see and count for more.</remarks>
    public List<Detail> OutlineCorners(Vector3 eye, float pitch, float yaw, float radius, int max = 4, bool plain = false)
        => Outlines(eye, pitch, yaw, radius, max, plain, null);

    /// <summary>A straight piece of outline seen from the eye: the normal of the plane through the eye and the edge, and a direction on it.</summary>
    private readonly record struct Straight(Vector3 Plane, Vector3 On, float Quality);

    private List<Detail> Outlines(Vector3 eye, float pitch, float yaw, float radius, int max, bool plain, List<Straight>? straights)
    {
        const float fine = Pixel / 2;                         // degrees per sample
        float near = plain ? 0.3f : 0.14f, far = plain ? 0.75f : 0.3f; // degrees: the two rings an edge must cross
        float leastBend = plain ? 0.6f : 0.45f, leastEdge = plain ? 0.08f : 0.04f;
        const int around = 40;                                // steps along a ring
        var f = MathUtil.Forward(pitch, yaw);
        var right = new Vector3(MathF.Sin(yaw * MathUtil.Deg), -MathF.Cos(yaw * MathUtil.Deg), 0);
        var up = Vector3.Cross(right, f);
        int half = (int)MathF.Ceiling((radius + far) / fine) + 2, size = half * 2 + 1;
        (Vector3 at, Vector3 n, Vector3 c) Cast(Vector2 p) // degrees right and up of the aim
        {
            var ray = Vector3.Normalize(f + right * (p.X * MathUtil.Deg) + up * (p.Y * MathUtil.Deg));
            return look.See(eye, ray, 6000f, Pixel * MathUtil.Deg, out var c, out float d, out var n, out _) ? (eye + ray * d, n, c) : (default, default, new Vector3(0.6f, 0.75f, 0.95f));
        }
        // looked at only where needed: the rings reach far beyond the part searched, but matter only around outlines
        var seen = new (Vector3 at, Vector3 n, Vector3 c)[size * size]; var known = new bool[size * size];
        ref readonly (Vector3 at, Vector3 n, Vector3 c) Seen(int k)
        {
            if (!known[k]) { seen[k] = Cast(new Vector2(k % size - half, k / size - half) * fine); known[k] = true; }
            return ref seen[k];
        }
        (Vector3 at, Vector3 n, Vector3 c) At(Vector2 p)
            => Seen(Math.Clamp((int)MathF.Round(p.Y / fine) + half, 0, size - 1) * size + Math.Clamp((int)MathF.Round(p.X / fine) + half, 0, size - 1));
        // another surface, and one that looks different: an outline between equal colours can't be seen
        bool Parts((Vector3 at, Vector3 n, Vector3 c) a, (Vector3 at, Vector3 n, Vector3 c) b)
        {
            if (a.n == default || b.n == default) return a.n != b.n;
            if (Vector3.Dot(a.n, b.n) < 0.8f) return true;
            float tol = 0.25f + 0.002f * Vector3.Distance(eye, a.at);
            var ab = b.at - a.at;
            return MathF.Abs(Vector3.Dot(a.n, ab)) > tol && MathF.Abs(Vector3.Dot(b.n, ab)) > tol;
        }
        static Vector2 On(float a) => new(MathF.Cos(a), MathF.Sin(a));
        static float Turn(float a, float b) => MathF.Abs(MathF.IEEERemainder(a - b, MathF.Tau));

        // directions in which outlines cross a ring, with how clearly the two sides differ
        List<(float a, float e)> Crossings(Vector2 mid, float r)
        {
            var res = new List<(float a, float e)>();
            for (int k = 0; k < around; k++)
            {
                float a0 = k * MathF.Tau / around, a1 = (k + 1) * MathF.Tau / around, a = (a0 + a1) / 2;
                if (!Parts(At(mid + On(a0) * r), At(mid + On(a1) * r))) continue;
                float e = (At(mid + On(a - 0.3f) * r).c - At(mid + On(a + 0.3f) * r).c).Length() / 1.732f;
                if (res.Count > 0 && a - res[^1].a < 0.35f) { if (e > res[^1].e) res[^1] = (a, e); } // a thin strip is one line
                else res.Add((a, e));
            }
            if (res.Count > 1 && Turn(res[0].a, res[^1].a) < 0.35f) res.RemoveAt(res[0].e > res[^1].e ? res.Count - 1 : 0);
            return res;
        }
        // the same crossing, found exactly
        Vector2? Exact(Vector2 mid, float r, float a)
        {
            float lo = a - 0.2f, hi = a + 0.2f;
            var one = Cast(mid + On(lo) * r); var two = Cast(mid + On(hi) * r);
            if (!Parts(one, two)) return null;
            for (int k = 0; k < 6; k++) { float m = (lo + hi) / 2; if (Parts(one, Cast(mid + On(m) * r))) hi = m; else lo = m; }
            return mid + On((lo + hi) / 2) * r;
        }

        var found = new List<(Vector2 p, float q)>();
        for (int y = 2; y < size - 2; y++)
            for (int x = 2; x < size - 2; x++)
            {
                var p = new Vector2(x - half, y - half) * fine;
                if (p.Length() > radius) continue;
                int k = y * size + x;
                if (!Parts(Seen(k), Seen(k + 1)) && !Parts(Seen(k), Seen(k + size))) continue;
                var inner = Crossings(p, near);
                if (inner.Count < 2) continue;
                var outer = Crossings(p, far);
                var edges = outer.Select(o => (o.a, o.e, i: inner.Where(i => Turn(i.a, o.a) < 0.45f).Select(i => (float?)i.a).FirstOrDefault()))
                    .Where(o => o.i is not null && o.e > leastEdge).ToList();
                if (straights is not null && edges.Count == 2 && MathF.PI - Turn(edges[0].a, edges[1].a) < 0.2f
                    && Exact(p, far, edges[0].a) is { } e0 && Exact(p, far, edges[1].a) is { } e1)
                {
                    Vector3 Ray(Vector2 s) => Vector3.Normalize(f + right * (s.X * MathUtil.Deg) + up * (s.Y * MathUtil.Deg));
                    float clear = MathF.Sqrt(Math.Clamp((MathF.Min(edges[0].e, edges[1].e) - 0.02f) / 0.14f, 0, 1));
                    straights.Add(new Straight(Vector3.Normalize(Vector3.Cross(Ray(e0), Ray(e1))), Ray((e0 + e1) / 2), clear));
                }
                Vector2? spot = null; float q = 0;
                for (int i = 0; i < edges.Count; i++)
                    for (int j = i + 1; j < edges.Count; j++)
                    {
                        float bend = MathF.PI - Turn(edges[i].a, edges[j].a); // 0: one straight line
                        if (bend < leastBend || bend > 2.6f) continue;        // under 26° (34°), or folded back on itself
                        float rate = MathF.Min(1f, 0.55f + bend / 1.6f) * MathF.Sqrt(Math.Clamp((MathF.Min(edges[i].e, edges[j].e) - 0.02f) / 0.1f, 0, 1));
                        if (rate <= q) continue;
                        if (Exact(p, near, edges[i].i!.Value) is not { } i0 || Exact(p, far, edges[i].a) is not { } i1 ||
                            Exact(p, near, edges[j].i!.Value) is not { } j0 || Exact(p, far, edges[j].a) is not { } j1) continue;
                        Vector2 u = i1 - i0, v = j1 - j0, w = j0 - i0;
                        float det = u.X * v.Y - u.Y * v.X;
                        if (MathF.Abs(det) < 0.2f * u.Length() * v.Length()) continue;
                        var meet = i0 + u * ((w.X * v.Y - w.Y * v.X) / det);
                        if (Vector2.Distance(meet, p) > 0.09f) continue;
                        (spot, q) = (meet, rate);
                    }
                if (spot is { } s && s.Length() <= radius) found.Add((s, q));
            }

        var best = new List<(Vector2 p, float q)>();
        foreach (var c in found.OrderByDescending(c => c.q))
            if (best.All(b => Vector2.Distance(b.p, c.p) > 0.16f)) best.Add(c);
        return best.Select(b =>
            {
                // other corners right beside it: easier to mix up
                float q = 0.9f * b.q / (1f + 0.15f * best.Count(o => o != b && Vector2.Distance(o.p, b.p) < 0.5f));
                var hit = Cast(b.p);
                if (hit.n == default) // the crossing lies a hair beside a thin bar
                    for (int k = 0; k < 8 && hit.n == default; k++) hit = Cast(b.p + On(k * MathF.Tau / 8) * fine);
                int open = 0;
                for (int k = 0; k < around; k++) if (At(b.p + On(k * MathF.Tau / around) * far).n == default) open++;
                bool sky = open >= around / 4;
                return hit.n == default ? null : new Detail(hit.at, sky ? MathF.Min(0.95f, q * SkyBonus) : q, "corner where two outlines meet" + (sky ? AgainstSky : ""));
            })
            .OfType<Detail>().Where(d => d.Quality >= MinQuality).OrderByDescending(d => d.Quality).Take(max).ToList();
    }

    /// <summary>
    /// Edges underfoot that fix the player's place along a wall: the rim of a tire, a curb, a joint between slabs, a
    /// painted line. Looking straight down while sliding along the wall, the crosshair crosses them; they must run
    /// across the wall's direction and be straight for 8 u. Loose marks (a pebble, a stain) are not edges.
    /// </summary>
    public List<EdgeUnder> EdgesUnderfoot(Vector3 stand, Vector3 wall, float yaw, float reach, int max = 3)
    {
        const float step = 0.25f, rowStep = 0.5f, drop = 2.5f; // units
        const int rows = 17, mid = rows / 2, arm = 3;          // 8 u across; colours compared 0.75 u to each side
        const float faint = 0.045f, clear = 0.14f;
        var along = new Vector3(wall.Y, wall.X, 0);
        var eye = stand + new Vector3(0, 0, Sim.ThrowModel.StandEyeHeight);
        var down = MathUtil.Forward(89f, yaw);
        int half = (int)MathF.Ceiling((reach + 6f) / step), n = half * 2 + 1;
        var col = new Vector3[rows, n]; var top = new float[rows, n]; var mat = new string[n];
        bool Cast(float a, float b, out Vector3 at, out Vector3 c, out string m)
        {
            var from = eye + along * a + wall * b;
            if (!look.See(from, down, 400f, step / Sim.ThrowModel.StandEyeHeight, out c, out float d, out _, out m)) { at = from + down * 400f; return false; }
            at = from + down * d;
            return true;
        }
        for (int r = 0; r < rows; r++)
            for (int i = 0; i < n; i++)
            {
                Cast((i - half) * step, (r - mid) * rowStep, out var at, out col[r, i], out var m);
                top[r, i] = at.Z;
                if (r == mid) mat[i] = m;
            }

        // at every place: the clearest line through it, at any slant up to 45 degrees
        int lo = half - (int)(reach / step), hi = half + (int)(reach / step);
        var best = new (float e, float slant, bool outline)[n];
        Span<Vector3> part = stackalloc Vector3[4];
        for (int i = lo; i <= hi; i++)
            foreach (float slant in (ReadOnlySpan<float>)[0f, 0.15f, -0.15f, 0.3f, -0.3f, 0.5f, -0.5f, 0.75f, -0.75f, 1f, -1f])
            {
                var sum = Vector3.Zero; part.Clear(); int up = 0, dn = 0;
                for (int r = 0; r < rows; r++)
                {
                    int k = i + (int)MathF.Round((r - mid) * rowStep * slant / step);
                    if (k - arm < 0 || k + arm >= n) continue;
                    var d = col[r, k + arm] - col[r, k - arm];
                    sum += d; part[Math.Min(3, r * 4 / rows)] += d;
                    float dz = top[r, k + arm] - top[r, k - arm];
                    if (dz > drop) up++; else if (dz < -drop) dn++;
                }
                float e = sum.Length() / rows / 1.732f;
                bool outline = Math.Max(up, dn) >= rows * 0.8f;
                if (!outline)
                {
                    if (e < faint) continue;
                    var dir = Vector3.Normalize(sum); // every part of the line shows the same change
                    bool even = true;
                    foreach (var p in part) if (Vector3.Dot(p, dir) / (rows / 4f) / 1.732f < e * 0.5f) even = false;
                    if (!even) continue;
                }
                else e = MathF.Max(e, clear);
                e *= 1f - 0.25f * MathF.Abs(slant);
                if (e > best[i].e) best[i] = (e, slant, outline);
            }

        var peaks = new List<(float a, float e, float slant, bool outline)>();
        var left = Enumerable.Range(lo, hi - lo + 1).Where(i => best[i].e > 0).OrderByDescending(i => best[i].e).ToList();
        var used = new bool[n];
        foreach (int i in left)
        {
            if (used[i]) continue;
            // one edge answers over a few samples: its middle, or where the upper surface ends
            int a = i, b = i;
            while (a > lo && best[a - 1].e > best[i].e * 0.7f && i - a < 6) a--;
            while (b < hi && best[b + 1].e > best[i].e * 0.7f && b - i < 6) b++;
            for (int k = Math.Max(lo, a - 6); k <= Math.Min(hi, b + 6); k++) used[k] = true; // nothing else within 1.5 u
            float at = ((a + b) / 2f - half) * step;
            if (best[i].outline)
            {
                if (Rim(at, 0, 2.5f) is not { } rim) continue;
                at = rim;
            }
            if (MathF.Abs(at) <= reach) peaks.Add((at, best[i].e, best[i].slant, best[i].outline));
        }

        var res = new List<EdgeUnder>();
        foreach (var p in peaks)
        {
            // another edge close by that looks as clear: which one was it?
            int alike = peaks.Count(o => o.a != p.a && MathF.Abs(o.a - p.a) < 8f && o.e > p.e * 0.6f);
            float q = MathF.Sqrt(Math.Clamp((p.e - faint) / (clear - faint), 0, 1)) * (p.outline ? 1f : 0.8f) / (1f + 0.3f * alike);
            // stairs: each step looks like the next, the player has to count them
            float height = p.outline ? Height(p.a) : 0;
            bool step2 = MathF.Abs(height) is > 4f and < 20f;
            if (step2)
            {
                int more = 0;
                for (float x = p.a - 30f; x <= p.a + 30f; x += 2f)
                    if (MathF.Abs(x - p.a) > 5f && MathF.Sign(Height(x)) == MathF.Sign(height) && MathF.Abs(Height(x) - height) < 3f) { more++; x += 4f; }
                q /= 1f + 0.2f * more;
            }
            if (q < MinQuality) continue;
            Vector3 On(float a, float b)
            {
                if (p.outline) a = Rim(a, b, 3f) ?? a;
                // on the upper side of the rim, where the player sees it
                Cast(a - 0.1f, b, out var x, out _, out _); Cast(a + 0.1f, b, out var y, out _, out _);
                return p.outline ? (x.Z > y.Z ? x : y) : (x + y) / 2;
            }
            var point = On(p.a, 0);
            int side = Math.Clamp((int)MathF.Round(p.a / step) + half, arm, n - 1 - arm);
            string over = top[mid, side - arm] > top[mid, side + arm] ? mat[side - arm] : mat[side + arm];
            string thing = Thing(over) is var known && known == "object" && step2 ? "step" : Thing(over);
            string note = p.outline ? $"on the edge of the {thing} under you" : "on the line across the floor";
            res.Add(new EdgeUnder(p.a, point, On(p.a - 4f * p.slant, -4f), On(p.a + 4f * p.slant, 4f), q, note));
        }
        return res.OrderByDescending(e => e.Quality).Take(max).ToList();

        // how far the surface rises within 3 u along the wall
        float Height(float a) { Cast(a - 1.5f, 0, out var lowSide, out _, out _); Cast(a + 1.5f, 0, out var highSide, out _, out _); return highSide.Z - lowSide.Z; }

        // where the upper surface ends, near a place along the wall
        float? Rim(float a, float b, float room)
        {
            float z(float x) { Cast(x, b, out var p, out _, out _); return p.Z; }
            float high = float.MinValue, best2 = float.MaxValue; float? found = null;
            for (float x = a - room; x <= a + room; x += step) high = MathF.Max(high, z(x));
            for (float x = a - room; x < a + room; x += step)
            {
                bool one = z(x) > high - drop, two = z(x + step) > high - drop;
                if (one == two || MathF.Abs(x - a) >= best2) continue;
                float l = x, h = x + step;
                for (int k = 0; k < 5; k++) { float m = (l + h) / 2; if (z(m) > high - drop == one) l = m; else h = m; }
                best2 = MathF.Abs(x - a); found = (l + h) / 2;
            }
            return found;
        }

        static string Thing(string material)
        {
            string m = material.ToLowerInvariant();
            foreach (var (key, name) in new[] { ("tire", "tire"), ("tyre", "tire"), ("crate", "crate"), ("barrel", "barrel"), ("pallet", "pallet"), ("curb", "curb"), ("rug", "rug"), ("carpet", "carpet"), ("stair", "step") })
                if (m.Contains(key)) return name;
            return "object";
        }
    }

    private List<Detail> Find(int half, Func<int, int, (Vector3 from, Vector3 dir)> ray, float pixel, List<Vector2> poly, float fullMargin,
        Func<(Vector3 at, Vector3 n), bool> usable, int max)
    {
        int size = half * 2 + 1;
        var img = new Vector3[size * size]; var pos = new Vector3[size * size]; var nrm = new Vector3[size * size]; var ok = new bool[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var (from, dir) = ray(x - half, y - half);
                int k = y * size + x;
                if (!look.See(from, dir, 6000f, pixel, out img[k], out float d, out nrm[k], out _)) { img[k] = new Vector3(0.6f, 0.75f, 0.95f); continue; }
                pos[k] = from + dir * d;
                ok[k] = usable((pos[k], nrm[k]));
            }
        Blur(img, size);

        // structure tensor over the three colour channels: the smaller eigenvalue is large only where the picture
        // changes in both directions
        var xx = new float[size * size]; var xy = new float[size * size]; var yy = new float[size * size];
        for (int y = 1; y < size - 1; y++)
            for (int x = 1; x < size - 1; x++)
            {
                int k = y * size + x;
                var gx = img[k + 1] - img[k - 1]; var gy = img[k + size] - img[k - size];
                xx[k] = Vector3.Dot(gx, gx) / 3; xy[k] = Vector3.Dot(gx, gy) / 3; yy[k] = Vector3.Dot(gy, gy) / 3;
            }
        for (int i = 0; i < 2; i++) { Blur(xx, size); Blur(xy, size); Blur(yy, size); }
        var strength = new float[size * size];
        var line = new float[size * size]; // 0 = only a line passes here, 1 = changes as much in both directions
        for (int k = 0; k < strength.Length; k++)
        {
            float t = (xx[k] + yy[k]) / 2, d = MathF.Sqrt((xx[k] - yy[k]) * (xx[k] - yy[k]) / 4 + xy[k] * xy[k]);
            strength[k] = MathF.Sqrt(MathF.Max(0, t - d)) * 2f;
            line[k] = t + d > 1e-9f ? MathF.Sqrt(MathF.Max(0, t - d) / (t + d)) : 0;
        }

        var found = new List<(Detail d, int x, int y)>();
        var peaks = new List<(int x, int y, float s, string note)>(); // every standing-out point, inside the area or not
        int edge = Patch + Rival + 1;
        for (int y = edge; y < size - edge; y++)
            for (int x = edge; x < size - edge; x++)
            {
                int k = y * size + x;
                float s = strength[k];
                if (s < MinContrast || !ok[k]) continue;
                var p = new Vector2(x - half, y - half);
                bool peak = true;
                for (int j = -2; j <= 2 && peak; j++)
                    for (int i = -2; i <= 2; i++)
                        if (strength[k + j * size + i] > s) { peak = false; break; }
                if (!peak) continue;
                var (note, around) = Describe(img, size, x, y);
                peaks.Add((x, y, s, note));
                if (!MathUtil.PointInPolygon(p, poly)) continue;
                float room = MathF.Min(1f, Margin(p, poly) / fullMargin);
                float alone = Distinct(img, size, x, y);
                float contrast = Math.Clamp((s - MinContrast) / (FullContrast - MinContrast), 0, 1);
                float q = Math.Clamp(line[k] * 1.5f, 0.2f, 1f) * MathF.Sqrt(contrast) * (0.2f + 0.8f * alone) * (0.35f + 0.65f * room);
                if (q < MinQuality) continue;
                // a spot: put the mark on its middle, where it differs most from what is around it
                int bx = x, by = y;
                if (note == PatternNote) (bx, by) = Crossing(img, size, x, y);
                else (bx, by) = Middle(img, size, x, y, around);
                if (!ok[by * size + bx] || !MathUtil.PointInPolygon(new Vector2(bx - half, by - half), poly)) (bx, by) = (x, y);
                found.Add((new Detail(pos[by * size + bx], q, note), bx, by));
            }
        // one dark pebble among many is hard to tell apart even if its exact shape is its own: count the marks of the
        // same kind around it that stand out about as much
        for (int i = 0; i < found.Count; i++)
        {
            var (d, x, y) = found[i];
            float own = peaks.Where(q => Math.Abs(q.x - x) <= 4 && Math.Abs(q.y - y) <= 4).Select(q => q.s).DefaultIfEmpty(0).Max();
            int alike = peaks.Count(q => q.note == d.Note && q.s > own * 0.6f && Math.Max(Math.Abs(q.x - x), Math.Abs(q.y - y)) is > 5 and <= Crowd);
            found[i] = (d with { Quality = d.Quality / (1f + 0.3f * alike) }, x, y);
        }
        found.RemoveAll(c => c.d.Quality < MinQuality);
        var best = new List<(Detail d, int x, int y)>();
        foreach (var c in found.OrderByDescending(c => c.d.Quality))
        {
            if (best.Count >= max) break;
            if (best.All(b => Math.Abs(b.x - c.x) + Math.Abs(b.y - c.y) > 5)) best.Add(c);
        }
        return best.Select(b => b.d).ToList();
    }

    /// <summary>The middle of a mark: the centre of what differs clearly from its surroundings near the point.</summary>
    private static (int x, int y) Middle(Vector3[] img, int size, int x, int y, Vector3 around)
    {
        const int R = 5;
        float most = 0;
        for (int j = -2; j <= 2; j++) for (int i = -2; i <= 2; i++) most = MathF.Max(most, (img[(y + j) * size + x + i] - around).Length());
        float sx = 0, sy = 0, sum = 0;
        for (int j = -R; j <= R; j++)
            for (int i = -R; i <= R; i++)
            {
                float w = (img[(y + j) * size + x + i] - around).Length() - most * 0.5f;
                if (w > 0) { sx += w * i; sy += w * j; sum += w; }
            }
        return sum <= 0 ? (x, y) : (x + (int)MathF.Round(sx / sum), y + (int)MathF.Round(sy / sum));
    }

    /// <summary>
    /// Where the edges around a point meet: the point nearest to all of them (least squares). The strongest response of
    /// a corner lies a little inside it; the player needs the corner itself.
    /// </summary>
    private static (int x, int y) Crossing(Vector3[] img, int size, int x0, int y0)
    {
        double px = 0, py = 0;
        for (int round = 0; round < 4; round++) // re-centred each time: edges farther out may belong to something else
        {
            double a = 0, b = 0, c = 0, u = 0, v = 0;
            int cx = x0 + (int)Math.Round(px), cy = y0 + (int)Math.Round(py);
            for (int j = -4; j <= 4; j++)
                for (int i = -4; i <= 4; i++)
                {
                    int k = (cy + j) * size + cx + i;
                    var gx = img[k + 1] - img[k - 1]; var gy = img[k + size] - img[k - size];
                    double w = Math.Exp(-(i * i + j * j) / 8.0);
                    double xx = w * Vector3.Dot(gx, gx), xy = w * Vector3.Dot(gx, gy), yy = w * Vector3.Dot(gy, gy);
                    int dx = cx + i - x0, dy = cy + j - y0;
                    a += xx; b += xy; c += yy; u += xx * dx + xy * dy; v += xy * dx + yy * dy;
                }
            double det = a * c - b * b;
            if (det < 1e-4 * (a + c) * (a + c)) return (x0, y0);
            px = (c * u - b * v) / det; py = (a * v - b * u) / det;
            if (Math.Abs(px) > 4 || Math.Abs(py) > 4) return (x0, y0);
        }
        return (x0 + (int)Math.Round(px), y0 + (int)Math.Round(py));
    }

    /// <summary>0 = there is an identical-looking place nearby, 1 = nothing like it around.</summary>
    private static float Distinct(Vector3[] img, int size, int x, int y)
    {
        float variance = 0; var mean = Vector3.Zero; int n = 0;
        for (int j = -Patch; j <= Patch; j += 2) for (int i = -Patch; i <= Patch; i += 2) { mean += img[(y + j) * size + x + i]; n++; }
        mean /= n;
        for (int j = -Patch; j <= Patch; j += 2) for (int i = -Patch; i <= Patch; i += 2) variance += (img[(y + j) * size + x + i] - mean).LengthSquared();
        if (variance <= 1e-6f) return 0;
        float least = float.MaxValue;
        for (int dy = -Rival; dy <= Rival; dy++)
            for (int dx = -Rival; dx <= Rival; dx++)
            {
                if (dx * dx + dy * dy < Patch * Patch) continue;
                float sum = 0;
                for (int j = -Patch; j <= Patch && sum < least; j += 2)
                    for (int i = -Patch; i <= Patch; i += 2)
                        sum += (img[(y + j) * size + x + i] - img[(y + dy + j) * size + x + dx + i]).LengthSquared();
                least = MathF.Min(least, sum);
            }
        return Math.Clamp(least / variance, 0, 1);
    }

    private static (string note, Vector3 around) Describe(Vector3[] img, int size, int x, int y)
    {
        static float Luma(Vector3 c) => 0.3f * c.X + 0.59f * c.Y + 0.11f * c.Z;
        var mid = Vector3.Zero; var ring = Vector3.Zero; int nm = 0, nr = 0;
        for (int j = -6; j <= 6; j++)
            for (int i = -6; i <= 6; i++)
            {
                int r2 = i * i + j * j;
                if (r2 <= 2) { mid += img[(y + j) * size + x + i]; nm++; }
                else if (r2 is >= 25 and <= 40) { ring += img[(y + j) * size + x + i]; nr++; }
            }
        mid /= nm; ring /= nr;
        float dl = Luma(mid) - Luma(ring);
        float red = (mid.X - (mid.Y + mid.Z) / 2) - (ring.X - (ring.Y + ring.Z) / 2);
        return (red > 0.08f ? "red mark" : dl < -0.045f ? "dark mark" : dl > 0.045f ? "light mark" : PatternNote, ring);
    }

    private static float Margin(Vector2 p, List<Vector2> poly)
    {
        float best = float.MaxValue;
        for (int i = 0; i < poly.Count; i++)
        {
            var a = poly[i]; var ab = poly[(i + 1) % poly.Count] - a;
            float t = Math.Clamp(Vector2.Dot(p - a, ab) / MathF.Max(1e-6f, ab.LengthSquared()), 0, 1);
            best = MathF.Min(best, Vector2.Distance(p, a + ab * t));
        }
        return best;
    }

    private static void Blur(Vector3[] v, int size)
    {
        var t = new Vector3[v.Length];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                t[y * size + x] = (v[y * size + Math.Max(0, x - 1)] + 2 * v[y * size + x] + v[y * size + Math.Min(size - 1, x + 1)]) / 4;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                v[y * size + x] = (t[Math.Max(0, y - 1) * size + x] + 2 * t[y * size + x] + t[Math.Min(size - 1, y + 1) * size + x]) / 4;
    }

    private static void Blur(float[] v, int size)
    {
        var t = new float[v.Length];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                t[y * size + x] = (v[y * size + Math.Max(0, x - 1)] + 2 * v[y * size + x] + v[y * size + Math.Min(size - 1, x + 1)]) / 4;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                v[y * size + x] = (t[Math.Max(0, y - 1) * size + x] + 2 * t[y * size + x] + t[Math.Min(size - 1, y + 1) * size + x]) / 4;
    }

    /// <summary>
    /// Painted or mortar lines the crosshair crosses while the player moves straight ahead (view fixed): distance into
    /// the run, the point, and the line's direction along the surface. Only lines that run across the crosshair's path
    /// for at least half a degree either side and stand out clearly.
    /// </summary>
    public List<(float Dist, Vector3 Point, Vector3 A, Vector3 B, string Note)> LinesCrossed(Vector3 eye0, float pitch, float yaw, float from, float to, Vector3? along = null)
    {
        var res = new List<(float, Vector3, Vector3, Vector3, string)>();
        var fwd = along ?? MathUtil.Forward(0, yaw);
        var dir = MathUtil.Forward(pitch, yaw);
        const float step = Pixel * MathUtil.Deg;
        int n = (int)(to - from) * 2 + 1;
        if (n < 6) return res;
        var col = new Vector3[n]; var at = new Vector3[n]; var nr = new Vector3[n]; var hit = new bool[n];
        for (int i = 0; i < n; i++)
        {
            var e = eye0 + fwd * (from + i * 0.5f);
            hit[i] = look.See(e, dir, 1200f, step, out col[i], out float d, out nr[i], out _);
            at[i] = e + dir * d;
        }
        for (int i = 2; i < n - 3; i++)
        {
            if (!hit[i - 2] || !hit[i + 2] || Vector3.Dot(nr[i - 2], nr[i + 2]) < 0.95f) continue; // the map's own edges are handled elsewhere
            float move = Vector3.Distance(at[i - 2], at[i + 2]);
            // the crosshair must sweep: under 0.1° in 2 u the moment is a guess; and no jump in depth
            if (move < 0.0017f * Vector3.Distance(eye0, at[i]) || move > 24f) continue;
            float c = (col[i + 2] - col[i - 2]).Length() / 1.732f;
            if (c < 0.13f) continue;
            if ((col[i + 1] - col[i - 3 < 0 ? 0 : i - 3]).Length() / 1.732f > c || (col[i + 3] - col[i - 1]).Length() / 1.732f > c) continue; // not the strongest here
            // does the line continue to both sides? sample the same step beside the crosshair's path and follow it
            var sweep = Vector3.Normalize(at[i + 2] - at[i - 2]);
            var across = Vector3.Normalize(Vector3.Cross(nr[i], sweep));
            float dist = from + i * 0.5f;
            var eye = eye0 + fwd * dist;
            float reach = Vector3.Distance(eye, at[i]) * 0.5f * MathUtil.Deg; // half a degree
            float span = MathF.Max(move / 2, 0.5f);
            Vector3? Follow(float sign)
            {
                float shift = 0; var last = at[i];
                for (int k = 1; k <= 4; k++)
                {
                    float bestC = 0, bestS = 0;
                    for (int j = -2; j <= 2; j++)
                    {
                        var q = at[i] + across * (sign * reach * k / 2) + sweep * (shift + j * span * 0.5f);
                        if (!Look(eye, q - sweep * span, out var a) || !Look(eye, q + sweep * span, out var b)) continue;
                        float cc = Vector3.Dot(b - a, col[i + 2] - col[i - 2]) / MathF.Max(1e-3f, (col[i + 2] - col[i - 2]).Length()) / 1.732f;
                        if (cc > bestC) { bestC = cc; bestS = shift + j * span * 0.5f; }
                    }
                    if (bestC < c * 0.55f) return null;
                    shift = bestS; last = at[i] + across * (sign * reach * k / 2) + sweep * shift;
                }
                return last;
            }
            if (Follow(-1) is not { } p0 || Follow(1) is not { } p1) continue;
            string what = MathF.Abs(nr[i].Z) < 0.5f ? "wall" : "floor";
            res.Add((dist, at[i], p0, p1, $"the line in the {what}'s texture"));
            i += 6;
        }
        return res;

        bool Look(Vector3 e, Vector3 q, out Vector3 c)
        {
            var v = q - e; float l = v.Length();
            return look.See(e, v / l, l + 8f, step, out c, out float d, out _, out _) && MathF.Abs(d - l) < 4f;
        }
    }
}
