using System.Numerics;
using SteamDatabase.ValvePak;
using ValveKeyValue;
using ValveResourceFormat;
using ValveResourceFormat.ResourceTypes;

/// <summary>
/// The wires between the houses. They are not part of the map's meshes: the client hangs each one between its ends when the
/// map loads, as a chain of points (path_particle_cable_static). Repeated here with the numbers of that effect, which
/// reproduces two wires measured in a screenshot of Dust 2 to 0.1 u (sagging 78.5 and 88.5 u over 994 and 1074 u).
/// </summary>
internal static class Ropes
{
    public sealed record Rope(Vector3[] Points, float Radius, Vector3 Tint);

    public static List<Rope> Read(Package pak)
    {
        var list = new List<Rope>();
        if (!pak.Entries!.TryGetValue("vents_c", out var lumps)) return list;
        foreach (var e in lumps)
        {
            pak.ReadEntry(e, out var bytes);
            var r = new Resource { FileName = e.GetFullPath() };
            r.Read(new MemoryStream(bytes));
            if (r.DataBlock is not EntityLump lump) continue;
            foreach (var en in lump.GetEntities())
            {
                KVObject o = en;
                if (Text(o, "classname") != "path_particle_rope_clientside" || Text(o, "start_active") == "0" || Text(o, "effect_name").Contains("invisible")) continue;
                var nodes = Floats(o, "pathnodes").Chunk(9).Where(n => n.Length == 9).ToList(); // written as text: position, tangent in, tangent out
                if (nodes.Count < 2) continue;
                var place = Transform(Floats(o, "origin"), Floats(o, "angles"), Floats(o, "scales"));
                float Number(string key, float or) => Floats(o, key) is { Length: > 0 } f ? f[0] : or;
                var pins = System.Text.RegularExpressions.Regex.Matches(Text(o, "pathnodepinsenabled"), "true|false").Select(m => m.Value == "true").ToList();
                var tint = Floats(o, "color_tint") is { Length: >= 3 } c ? new Vector3(c[0], c[1], c[2]) / 255f : Vector3.One;
                float wide = Floats(o, "pathnoderadiusscales") is { Length: > 0 } s ? s.Average() : 1;
                list.Add(new(Hang([.. nodes.Select(n => (Vector3.Transform(new(n[0], n[1], n[2]), place),
                        Vector3.TransformNormal(new(n[3], n[4], n[5]), place), Vector3.TransformNormal(new(n[6], n[7], n[8]), place)))],
                    i => i < pins.Count ? pins[i] : i == 0 || i == nodes.Count - 1,
                    Number("particle_spacing", 30), Number("slack", 0.5f)), Number("radius", 0.5f) * wide, tint));
            }
        }
        return list;
    }

    private static string Text(KVObject o, string key) => o.TryGetValue(key, out var v) ? v?.ToString() ?? "" : "";
    private static float[] Floats(KVObject o, string key) => o.TryGetValue(key, out var v) && v is not null ? Floats(v) : [];
    private static float[] Floats(KVObject v)
    {
        // a vector, a list or text, depending on the key
        var text = v.Children.Any() ? string.Join(" ", v.Children.Select(c => c.Value?.ToString())) : v.ToString() ?? "";
        return System.Text.RegularExpressions.Regex.Matches(text, @"-?\d+(\.\d+)?([eE][-+]?\d+)?").Select(m => float.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
    }

    private static Matrix4x4 Transform(float[] at, float[] angles, float[] scale)
    {
        var m = scale.Length >= 3 ? Matrix4x4.CreateScale(scale[0], scale[1], scale[2]) : Matrix4x4.Identity;
        const float rad = MathF.PI / 180;
        if (angles.Length >= 3) m *= Matrix4x4.CreateRotationX(angles[2] * rad) * Matrix4x4.CreateRotationY(angles[0] * rad) * Matrix4x4.CreateRotationZ(angles[1] * rad);
        return at.Length >= 3 ? m * Matrix4x4.CreateTranslation(at[0], at[1], at[2]) : m;
    }

    /// <summary>Where the points of a wire come to rest.</summary>
    /// <param name="nodes">The path it starts on: position, tangent in, tangent out.</param>
    /// <param name="pinned">Whether it is fixed at this node.</param>
    public static Vector3[] Hang((Vector3 at, Vector3 into, Vector3 outof)[] nodes, Func<int, bool> pinned, float spacing, float slack)
    {
        // evenly spaced along the path
        var fine = new List<Vector3>(); var nodeAt = new List<float>(); var length = new List<float>(); float far = 0;
        for (int s = 0; s + 1 < nodes.Length; s++)
        {
            nodeAt.Add(far);
            Vector3 a = nodes[s].at, b = a + nodes[s].outof, d = nodes[s + 1].at, c = d + nodes[s + 1].into;
            for (int k = s == 0 ? 0 : 1; k <= 64; k++)
            {
                float t = k / 64f, u = 1 - t;
                var p = a * (u * u * u) + b * (3 * u * u * t) + c * (3 * u * t * t) + d * (t * t * t);
                if (fine.Count > 0) far += Vector3.Distance(fine[^1], p);
                fine.Add(p); length.Add(far);
            }
        }
        nodeAt.Add(far);
        int n = Math.Max(1, (int)(far / Math.Max(1, spacing))) + 1;
        var x = new Vector3[n];
        for (int i = 0, k = 0; i < n; i++)
        {
            float want = far * i / (n - 1);
            while (k + 2 < fine.Count && length[k + 1] < want) k++;
            float step = length[k + 1] - length[k];
            x[i] = Vector3.Lerp(fine[k], fine[k + 1], step > 0 ? Math.Clamp((want - length[k]) / step, 0, 1) : 0);
        }
        var held = new bool[n];
        for (int s = 0; s < nodes.Length; s++) if (pinned(s)) held[(int)MathF.Round(nodeAt[s] / far * (n - 1))] = true;
        if (!held.Any(h => h)) return x;

        // the effect's steps: falls at 255 u/s², a drag of 10 % per 1/30 s, and each link is pulled to slack × the average link (±1 %)
        const float dt = 0.01f, gravity = 255, strength = 15 * dt;
        float keep = MathF.Pow(0.9f, dt * 30), link = 0;
        for (int i = 1; i < n; i++) link += Vector3.Distance(x[i], x[i - 1]);
        link *= slack / n;
        var before = (Vector3[])x.Clone();
        for (int step = 0; step < 1500; step++)
        {
            for (int i = 0; i < n; i++)
            {
                if (held[i]) continue;
                var next = x[i] + (x[i] - before[i]) * keep - new Vector3(0, 0, gravity * dt * dt);
                before[i] = x[i]; x[i] = next;
            }
            for (int i = 1; i < n; i++)
            {
                var d = x[i] - x[i - 1]; float l = d.Length();
                var move = d * ((Math.Clamp(l, link * 0.99f, link * 1.01f) - l) / Math.Max(l, 1e-7f) * strength);
                if (held[i] && held[i - 1]) continue;
                if (held[i]) x[i - 1] -= move; else if (held[i - 1]) x[i] += move; else { x[i] += move / 2; x[i - 1] -= move / 2; }
            }
        }
        return x;
    }

    /// <summary>The wire as a four-sided tube.</summary>
    public static (Vector3[] pos, int[] idx) Tube(Rope rope)
    {
        var pos = new Vector3[rope.Points.Length * 4]; var idx = new List<int>();
        for (int i = 0; i < rope.Points.Length; i++)
        {
            var along = Vector3.Normalize(rope.Points[Math.Min(i + 1, rope.Points.Length - 1)] - rope.Points[Math.Max(i - 1, 0)]);
            var side = Vector3.Cross(along, MathF.Abs(along.Z) > 0.95f ? Vector3.UnitX : Vector3.UnitZ); side = Vector3.Normalize(side);
            var up = Vector3.Cross(side, along);
            for (int k = 0; k < 4; k++) pos[i * 4 + k] = rope.Points[i] + (k % 2 == 0 ? side : up) * (k < 2 ? rope.Radius : -rope.Radius);
            if (i > 0)
                for (int k = 0; k < 4; k++)
                {
                    int a = (i - 1) * 4 + k, b = (i - 1) * 4 + (k + 1) % 4, c = a + 4, d = b + 4;
                    idx.AddRange([a, c, b, b, c, d]);
                }
        }
        return (pos, [.. idx]);
    }
}
