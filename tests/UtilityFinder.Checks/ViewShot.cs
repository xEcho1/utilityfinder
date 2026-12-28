using System.Numerics;
using UtilityFinder.MapData;
using UtilityFinder.Util;

/// <summary>fastsim view &lt;map.look&gt; x y z pitch yaw &lt;out.ppm&gt; [px,py ...]: the map as drawn from an eye point (960x540, the game's field of view at 16:9); prints the world point under each given pixel (in 1920x1080).</summary>
static class ViewShot
{
    public static void Run(string look, Vector3 eye, float pitch, float yaw, string outFile, IEnumerable<string> pixels)
    {
        var lk = MapLook.Load(look, eye - new Vector3(4500), eye + new Vector3(4500));
        var f = MathUtil.Forward(pitch, yaw);
        var right = Vector3.Normalize(Vector3.Cross(f, Vector3.UnitZ));
        var up = Vector3.Cross(right, f);
        Vector3 Dir(float x, float y) => Vector3.Normalize(f * 720 + right * (x - 960) + up * (540 - y));
        // UF_SUN="pitch yaw" (the map's light_environment): what lies in shadow is darker
        var sun = Environment.GetEnvironmentVariable("UF_SUN")?.Split(' ').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var toSun = sun is null ? default : -MathUtil.Forward(sun[0], sun[1]);
        var buf = new byte[960 * 540 * 3];
        float Light(Vector3 at, Vector3 n)
        {
            if (sun is null) return 1;
            if (Vector3.Dot(n, f) > 0 && Vector3.Dot(n, at - eye) > 0) n = -n;
            return Vector3.Dot(n, toSun) <= 0 || lk.See(at + n * 0.5f, toSun, 6000, 0.0014f, out _, out _, out _, out _) ? 0.45f : 0.6f + 0.4f * Vector3.Dot(n, toSun);
        }
        Parallel.For(0, 540, y =>
        {
            for (int x = 0; x < 960; x++)
            {
                var c = lk.See(eye, Dir(x * 2 + 1, y * 2 + 1), 9000, 0.0028f, out var col, out float far, out var nn, out _) ? col * Light(eye + Dir(x * 2 + 1, y * 2 + 1) * far, nn) : new Vector3(0.35f, 0.6f, 0.9f);
                int o = (y * 960 + x) * 3;
                buf[o] = (byte)(Math.Clamp(c.X, 0, 1) * 255); buf[o + 1] = (byte)(Math.Clamp(c.Y, 0, 1) * 255); buf[o + 2] = (byte)(Math.Clamp(c.Z, 0, 1) * 255);
            }
        });
        using var w = File.Create(outFile);
        w.Write(System.Text.Encoding.ASCII.GetBytes("P6 960 540 255\n")); w.Write(buf);
        foreach (var p in pixels)
        {
            var q = p.Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var d = Dir(q[0], q[1]);
            Console.WriteLine(lk.See(eye, d, 9000, 0.0014f, out _, out float s, out _, out var stuff) ? FormattableString.Invariant($"{p} -> {eye.X + d.X * s:0.0} {eye.Y + d.Y * s:0.0} {eye.Z + d.Z * s:0.0} {stuff}") : $"{p} -> sky");
        }
    }
}
