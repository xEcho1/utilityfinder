using System.Globalization;
using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Util;

/// <summary>
/// fastsim shotfit &lt;map.look&gt; &lt;shot.gray&gt; x y z pitch yaw &lt;ropes.txt&gt;: where a 1920x1080 screenshot (8-bit grey) was taken, starting
/// from a rough guess, by matching it with the drawn map; then how far each rope of the list (ax ay az bx by bz slack) sags in it.
/// </summary>
static class ShotFit
{
    const int W = 1920, H = 1080;

    private readonly record struct Pose(Vector3 Eye, float Pitch, float Yaw, float Focal)
    {
        public (Vector3 f, Vector3 r, Vector3 u) Axes()
        {
            var f = MathUtil.Forward(Pitch, Yaw); var r = Vector3.Normalize(Vector3.Cross(f, Vector3.UnitZ));
            return (f, r, Vector3.Cross(r, f));
        }
        public Vector2? Project(Vector3 p)
        {
            var (f, r, u) = Axes(); var d = p - Eye; float z = Vector3.Dot(d, f);
            return z < 1 ? null : new Vector2(W / 2f + Focal * Vector3.Dot(d, r) / z, H / 2f - Focal * Vector3.Dot(d, u) / z);
        }
        public Pose Add(double[] s, int i, double v) => i switch
        {
            0 => this with { Eye = Eye + new Vector3((float)v, 0, 0) }, 1 => this with { Eye = Eye + new Vector3(0, (float)v, 0) }, 2 => this with { Eye = Eye + new Vector3(0, 0, (float)v) },
            3 => this with { Pitch = Pitch + (float)v }, 4 => this with { Yaw = Yaw + (float)v }, _ => this with { Focal = Focal + (float)v },
        };
    }

    private static float[] Edges(float[] g)
    {
        var e = new float[W * H];
        Parallel.For(1, H - 1, y =>
        {
            for (int x = 1; x < W - 1; x++)
            {
                int i = y * W + x;
                e[i] = MathF.Min(40, MathF.Sqrt(MathF.Pow(g[i + 1] - g[i - 1], 2) + MathF.Pow(g[i + W] - g[i - W], 2)));
            }
        });
        return e;
    }

    public static void Run(string look, string shot, Vector3 eye, float pitch, float yaw, string ropeFile, IEnumerable<string> pairs)
    {
        var lk = MapLook.Load(look, eye - new Vector3(4500), eye + new Vector3(4500));
        var grey = File.ReadAllBytes(shot).Select(b => (float)b).ToArray(); var edges = Edges(grey);
        var pose = new Pose(eye, pitch, yaw, 720);
        Pose Solve(List<(Vector3 p, Vector2 at, float c)> pts, double wide)
        {
            // robust least squares: points far off the common solution lose their weight
            for (int it = 0; it < 80; it++)
            {
                var ata = new double[6, 7]; double scale = Math.Max(1.5, wide * Math.Pow(0.93, it));
                foreach (var (p, at, _) in pts)
                {
                    if (pose.Project(p) is not { } q) continue;
                    var e = at - q; double w = 1 / (1 + Math.Pow(e.Length() / scale, 4));
                    var jx = new double[6]; var jy = new double[6];
                    for (int k = 0; k < 5; k++) { double h = k < 3 ? 0.5 : 0.05; var q2 = pose.Add([], k, h).Project(p) ?? q; jx[k] = (q2.X - q.X) / h; jy[k] = (q2.Y - q.Y) / h; }
                    for (int a = 0; a < 5; a++) { for (int b = 0; b < 5; b++) ata[a, b] += w * (jx[a] * jx[b] + jy[a] * jy[b]); ata[a, 6] += w * (jx[a] * e.X + jy[a] * e.Y); }
                }
                for (int a = 0; a < 5; a++) ata[a, a] += 1e-3 + ata[a, a] * 1e-3;
                for (int a = 0; a < 5; a++) for (int b = 0; b < 5; b++) if (b != a) { double m = ata[b, a] / ata[a, a]; for (int c = 0; c < 7; c++) ata[b, c] -= m * ata[a, c]; }
                for (int a = 0; a < 5; a++) pose = pose.Add([], a, ata[a, 6] / ata[a, a]);
            }
            return pose;
        }
        // landmarks read off both pictures: pixel in the drawn view from the guess : pixel in the screenshot
        var marks = new List<(Vector3 p, Vector2 at, float c)>();
        foreach (var pair in pairs)
        {
            var q = pair.Split(',', ':').Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();
            var (f, r, u) = pose.Axes(); var d = Vector3.Normalize(f * pose.Focal + r * (q[0] - W / 2f) + u * (H / 2f - q[1]));
            if (lk.See(pose.Eye, d, 9000, 0.0014f, out _, out float s, out _, out _)) marks.Add((pose.Eye + d * s, new(q[2], q[3]), 1)); else Console.WriteLine(pair + ": sky");
        }
        if (marks.Count > 3)
        {
            pose = Solve(marks, 400);
            Console.WriteLine(FormattableString.Invariant($"landmarks: eye {pose.Eye.X:0.0} {pose.Eye.Y:0.0} {pose.Eye.Z:0.0} pitch {pose.Pitch:0.00} yaw {pose.Yaw:0.00}; off by ") + string.Join(" ", marks.Select(m => FormattableString.Invariant($"{(pose.Project(m.p)! - m.at).Value.Length():0}"))));
        }
        // the parts of the screen without anything drawn over the world
        bool Free(int x, int y) => !(x < 545 && y < 335) && !(x > 910 && x < 1065 && y < 110) && !(x > 1700 && y < 50) && y < 640 && x > 20 && x < 1900;
        for (int round = 0; round < 9; round++)
        {
            var (f, r, u) = pose.Axes(); var dist = new float[W * H]; var img = new float[W * H];
            Parallel.For(0, H, y =>
            {
                for (int x = 0; x < W; x++)
                {
                    var d = Vector3.Normalize(f * pose.Focal + r * (x - W / 2f) + u * (H / 2f - y));
                    if (lk.See(pose.Eye, d, 9000, 0.0014f, out var c, out float s, out _, out _)) { img[y * W + x] = 255 * (c.X * .3f + c.Y * .6f + c.Z * .1f); dist[y * W + x] = s; }
                    else img[y * W + x] = 150;
                }
            });
            var re = Edges(img); int reach = round == 0 ? marks.Count > 3 ? 20 : 44 : round < 4 ? 14 : 7; const int half = 18;
            var found = new System.Collections.Concurrent.ConcurrentBag<(Vector3 p, Vector2 at, float c)>();
            Parallel.For(0, 60 * 110, k =>
            {
                int x = 30 + k % 110 * 17, y = 30 + k / 110 * 10;
                if (!Free(x, y) || x + half + reach >= W || y + half + reach >= H || x - half - reach < 0 || y - half - reach < 0 || dist[y * W + x] <= 0) return;
                double m = 0, v = 0; int n = 0;
                for (int j = -half; j <= half; j += 2) for (int i = -half; i <= half; i += 2) { m += re[(y + j) * W + x + i]; n++; }
                m /= n; for (int j = -half; j <= half; j += 2) for (int i = -half; i <= half; i += 2) v += Math.Pow(re[(y + j) * W + x + i] - m, 2);
                if (v / n < 25) return;
                double best = 0, second = 0; int bx = 0, by = 0;
                for (int oy = -reach; oy <= reach; oy++)
                    for (int ox = -reach; ox <= reach; ox++)
                    {
                        double a = 0, aa = 0, ab = 0;
                        for (int j = -half; j <= half; j += 2) for (int i = -half; i <= half; i += 2) { float q = edges[(y + oy + j) * W + x + ox + i]; a += q; aa += q * q; ab += q * (re[(y + j) * W + x + i] - m); }
                        double c = ab / Math.Sqrt(v * Math.Max(1, aa - a * a / n));
                        if (c > best) { if (Math.Abs(ox - bx) + Math.Abs(oy - by) > 6) second = best; best = c; bx = ox; by = oy; }
                        else if (c > second && Math.Abs(ox - bx) + Math.Abs(oy - by) > 6) second = c;
                    }
                if (best < 0.45 || best - second < 0.05) return;
                var d = Vector3.Normalize(f * pose.Focal + r * (x - W / 2f) + u * (H / 2f - y));
                found.Add((pose.Eye + d * dist[y * W + x], new Vector2(x + bx, y + by), (float)best));
            });
            var pts = found.ToList();
            pose = Solve(pts, round == 0 ? 12 : 6);
            var errs = pts.Select(t => pose.Project(t.p) is { } q ? (t.at - q).Length() : 999).OrderBy(v => v).ToList();
            Console.WriteLine(FormattableString.Invariant($"round {round}: {pts.Count} patches, {errs.Count(e => e < 3)} within 3 px, median {errs[errs.Count / 2]:0.0} px; eye {pose.Eye.X:0.0} {pose.Eye.Y:0.0} {pose.Eye.Z:0.0} pitch {pose.Pitch:0.00} yaw {pose.Yaw:0.00}"));
        }

        // the screenshot with the drawn map's edges over it (red), and the ropes: straight (blue), sagging 5 % of the span (green)
        {
            var (f, r, u) = pose.Axes(); var img = new float[W * H]; var o = new byte[W * H * 3];
            Parallel.For(0, H, y => { for (int x = 0; x < W; x++) img[y * W + x] = lk.See(pose.Eye, Vector3.Normalize(f * pose.Focal + r * (x - W / 2f) + u * (H / 2f - y)), 9000, 0.0014f, out var c, out _, out _, out _) ? 255 * (c.X * .3f + c.Y * .6f + c.Z * .1f) : 150; });
            var e = Edges(img);
            for (int i = 0; i < W * H; i++) { float k = e[i] / 40; o[i * 3] = (byte)(grey[i] * (1 - k) + 255 * k); o[i * 3 + 1] = o[i * 3 + 2] = (byte)(grey[i] * (1 - k)); }
            foreach (var line in File.ReadLines(ropeFile))
            {
                var v = line.Split(' ').Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();
                Vector3 a = new(v[0], v[1], v[2]), b = new(v[3], v[4], v[5]);
                for (int k = 0; k <= 4000; k++)
                    for (int way = 0; way < 2; way++)
                        if (pose.Project(Vector3.Lerp(a, b, k / 4000f) - new Vector3(0, 0, way * 0.2f * Vector3.Distance(a, b) * (k / 4000f) * (1 - k / 4000f))) is { } q && q.X >= 0 && q.Y >= 0 && q.X < W && q.Y < H)
                        { int i = ((int)q.Y * W + (int)q.X) * 3; o[i] = 0; o[i + 1] = (byte)(way * 255); o[i + 2] = (byte)((1 - way) * 255); }
            }
            using var w = File.Create(shot + ".ppm"); w.Write(System.Text.Encoding.ASCII.GetBytes("P6 1920 1080 255\n")); w.Write(o);
        }

        // a wire is a dark line on the sky: how much darker than the pixels beside it, for every sag (middle, in units)
        float G(float x, float y) { int i = (int)x, j = (int)y; float a = x - i, b = y - j; return (grey[j * W + i] * (1 - a) + grey[j * W + i + 1] * a) * (1 - b) + (grey[(j + 1) * W + i] * (1 - a) + grey[(j + 1) * W + i + 1] * a) * b; }
        foreach (var (line, nr) in File.ReadLines(ropeFile).Select((l, i) => (l, i)))
        {
            var v = line.Split(' ').Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();
            Vector3 a = new(v[0], v[1], v[2]), b = new(v[3], v[4], v[5]); float span = Vector3.Distance(a, b);
            var tries = new List<(float sag, float dark, int n)>();
            for (float sag = -10; sag <= span * 0.2f; sag += 0.5f)
            {
                float sum = 0; int n = 0;
                for (int k = 1; k < 400; k++)
                {
                    float t = k / 400f; var p = Vector3.Lerp(a, b, t) - new Vector3(0, 0, 4 * sag * t * (1 - t));
                    if (pose.Project(p) is not { } q || q.X < 10 || q.Y < 10 || q.X > W - 12 || q.Y > H - 12 || !Free((int)q.X, (int)q.Y)) continue;
                    var d = p - pose.Eye; if (lk.See(pose.Eye, Vector3.Normalize(d), d.Length(), 0.0014f, out _, out _, out _, out _)) continue;
                    float side = (G(q.X, q.Y - 5) + G(q.X, q.Y + 5)) / 2; sum += Math.Clamp(side - G(q.X, q.Y), -5, 40); n++;
                }
                if (n >= 25) tries.Add((sag, sum / n, n));
            }
            if (tries.Count == 0) continue;
            var top = tries.MaxBy(t => t.dark); var mean = tries.Average(t => t.dark);
            Console.WriteLine(FormattableString.Invariant($"rope {nr}: slack {v[6]} span {span:0}: best sag {top.sag:0.0} ({top.sag / span * 100:0.00} % of span) darkness {top.dark:0.0} (average {mean:0.0}), seen at {top.n} points"));
        }
    }
}
