using System.IO.Compression;
using System.Numerics;

namespace UtilityFinder.MapData;

/// <summary>
/// What the map looks like: its visible surfaces with their colour textures (mapdata/&lt;map&gt;.look, written by
/// tools/UtilityFinder.MapTool). Gives the colour seen along a ray, so the search can look for texture details the way
/// a player does. No lighting or shadows: a detail in a dark corner looks as clear here as one in the sun.
/// Thread safe after loading.
/// </summary>
public sealed class MapLook
{
    private sealed class Texture
    {
        public int W, H;
        public required byte[][] Y;         // mip chain, each half the size of the one before
        public byte[][]? A;
        public required byte[] Co, Cg;      // a quarter of the size, one level
    }

    private readonly record struct Material(byte Kind, int TexA, int TexB, int TexMod, float AlphaRef, Vector3 TintA, Vector3 TintB, string Name);

    private Texture[] _tex = [];
    private Material[] _mat = [];
    private (int Mat, Vector3 Tint)[] _draws = [];
    private Surface _solid = null!, _overlay = null!;

    /// <summary>Triangles with texture coordinates and their ray structure.</summary>
    private sealed class Surface(List<Vector3> pos, List<Vector2> uv, List<byte> blend, List<int> draw)
    {
        public readonly Vector2[] Uv = [.. uv];
        public readonly byte[] Blend = [.. blend];
        public readonly int[] Draw = [.. draw]; // per triangle: index into _draws
        public readonly Bvh Bvh = MakeBvh(pos);

        private static Bvh MakeBvh(List<Vector3> p)
        {
            int n = p.Count / 3;
            var a = new Vector3[n]; var b = new Vector3[n]; var c = new Vector3[n];
            for (int i = 0; i < n; i++) { a[i] = p[i * 3]; b[i] = p[i * 3 + 1]; c[i] = p[i * 3 + 2]; }
            return Bvh.FromTriangles(a, b, c);
        }
    }

    public int TriangleCount => _solid.Draw.Length + _overlay.Draw.Length;

    /// <summary>
    /// Loads the surfaces in a box (some maps have 9 million triangles: only what is near the throw areas is worth the
    /// memory). Beyond the box nothing is seen, like the sky.
    /// </summary>
    public static MapLook Load(string file, Vector3 boxMin, Vector3 boxMax)
    {
        using var fs = File.OpenRead(file);
        using var r = new BinaryReader(new BufferedStream(new BrotliStream(fs, CompressionMode.Decompress), 1 << 20));
        if (r.ReadInt32() != 0x314C4655) throw new InvalidDataException("not a .look file");
        var look = new MapLook { _tex = new Texture[r.ReadInt32()] };
        for (int i = 0; i < look._tex.Length; i++)
        {
            int w = r.ReadUInt16(), h = r.ReadUInt16();
            bool alpha = r.ReadBoolean();
            int cw = Math.Max(1, w / 4), ch = Math.Max(1, h / 4);
            var y = r.ReadBytes(w * h); var co = r.ReadBytes(cw * ch); var cg = r.ReadBytes(cw * ch);
            look._tex[i] = new Texture { W = w, H = h, Y = Mips(y, w, h), Co = co, Cg = cg, A = alpha ? Mips(r.ReadBytes(w * h), w, h) : null };
        }
        Vector3 V3() => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        look._mat = new Material[r.ReadInt32()];
        for (int i = 0; i < look._mat.Length; i++)
            look._mat[i] = new Material(r.ReadByte(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadSingle(), V3(), V3(), r.ReadString());

        var min = V3(); var scale = V3();
        var sets = new[] { NewSet(), NewSet() };
        int draws = r.ReadInt32();
        look._draws = new (int, Vector3)[draws];
        for (int d = 0; d < draws; d++)
        {
            int mat = r.ReadInt32(); var tint = V3();
            look._draws[d] = (mat, tint);
            int nv = r.ReadInt32(), ni = r.ReadInt32();
            bool hasBlend = r.ReadBoolean();
            var pos = new Vector3[nv]; var uv = new Vector2[nv];
            for (int axis = 0; axis < 3; axis++)
            {
                ushort u = 0;
                for (int i = 0; i < nv; i++)
                {
                    u += r.ReadUInt16();
                    if (axis == 0) pos[i].X = min.X + u * scale.X; else if (axis == 1) pos[i].Y = min.Y + u * scale.Y; else pos[i].Z = min.Z + u * scale.Z;
                }
            }
            for (int i = 0; i < nv; i++) uv[i].X = r.ReadSingle();
            for (int i = 0; i < nv; i++) uv[i].Y = r.ReadSingle();
            var blend = hasBlend ? r.ReadBytes(nv) : null;
            var (sp, su, sb, sd) = sets[look._mat[mat].Kind == 2 ? 1 : 0];
            int last = 0;
            for (int i = 0; i + 2 < ni; i += 3)
            {
                int a = last + r.ReadInt32(), b = a + r.ReadInt32(), c = last = b + r.ReadInt32();
                var lo = Vector3.Min(pos[a], Vector3.Min(pos[b], pos[c])); var hi = Vector3.Max(pos[a], Vector3.Max(pos[b], pos[c]));
                if (lo.X > boxMax.X || lo.Y > boxMax.Y || lo.Z > boxMax.Z || hi.X < boxMin.X || hi.Y < boxMin.Y || hi.Z < boxMin.Z) continue;
                sp.Add(pos[a]); sp.Add(pos[b]); sp.Add(pos[c]);
                su.Add(uv[a]); su.Add(uv[b]); su.Add(uv[c]);
                sb.Add(blend?[a] ?? 0); sb.Add(blend?[b] ?? 0); sb.Add(blend?[c] ?? 0);
                sd.Add(d);
            }
        }
        Surface Make((List<Vector3> p, List<Vector2> u, List<byte> b, List<int> d) s) => new(s.p, s.u, s.b, s.d);
        look._solid = Make(sets[0]);
        look._overlay = Make(sets[1]);
        return look;

        static (List<Vector3>, List<Vector2>, List<byte>, List<int>) NewSet() => ([], [], [], []);
    }

    private static byte[][] Mips(byte[] top, int w, int h)
    {
        var list = new List<byte[]> { top };
        while (w > 4 && h > 4)
        {
            int nw = w / 2, nh = h / 2;
            var src = list[^1]; var dst = new byte[nw * nh];
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    int k = y * 2 * w + x * 2;
                    dst[y * nw + x] = (byte)((src[k] + src[k + 1] + src[k + w] + src[k + w + 1] + 2) >> 2);
                }
            list.Add(dst); w = nw; h = nh;
        }
        return [.. list];
    }

    /// <summary>The surface seen along a ray: colour (0..1), distance, normal, material. False when it is the sky.</summary>
    /// <param name="pixel">Width of one sample in radians, to pick the texture detail visible at that distance.</param>
    public bool See(Vector3 eye, Vector3 dir, float maxDist, float pixel, out Vector3 color, out float dist, out Vector3 normal, out string material)
    {
        color = default; material = ""; normal = default; dist = 0;
        var from = eye; float gone = 0;
        bool found = false;
        for (int step = 0; step < 24; step++)
        {
            if (!_solid.Bvh.Raycast(from, dir, maxDist - gone, out float d, out normal, out int tri)) return false;
            dist = gone + d;
            var m = _mat[_draws[_solid.Draw[tri]].Mat];
            var at = from + dir * d;
            if (Shade(_solid, tri, at, pixel * dist, MathF.Abs(Vector3.Dot(normal, dir)), out color, out float alpha) && alpha < m.AlphaRef)
            {
                gone = dist + 0.05f; from = eye + dir * gone; // through the hole of a fence or leaf
                continue;
            }
            material = m.Name;
            found = true;
            break;
        }
        if (!found) return false;

        // see-through overlays (graffiti, sand, dirt) from the surface towards the eye
        if (_overlay.Draw.Length == 0) return true;
        Span<(float d, int tri)> over = stackalloc (float, int)[6];
        int n = 0; gone = 0; from = eye;
        while (n < over.Length && _overlay.Bvh.Raycast(from, dir, dist + 0.75f - gone, out float d, out _, out int tri))
        {
            over[n++] = (gone + d, tri);
            gone += d + 0.01f; from = eye + dir * gone;
        }
        for (int i = n - 1; i >= 0; i--)
        {
            var (d, tri) = over[i];
            if (!Shade(_overlay, tri, eye + dir * d, pixel * d, MathF.Abs(Vector3.Dot(normal, dir)), out var c, out float alpha)) continue;
            color = Vector3.Lerp(color, c, alpha);
            if (alpha > 0.5f) material = _mat[_draws[_overlay.Draw[tri]].Mat].Name;
        }
        return true;
    }

    private bool Shade(Surface s, int tri, Vector3 at, float footprint, float facing, out Vector3 color, out float alpha)
    {
        var (a, b, c) = s.Bvh.Triangle(tri);
        var (e1, e2, q) = (b - a, c - a, at - a);
        float d11 = Vector3.Dot(e1, e1), d12 = Vector3.Dot(e1, e2), d22 = Vector3.Dot(e2, e2), q1 = Vector3.Dot(q, e1), q2 = Vector3.Dot(q, e2);
        float det = d11 * d22 - d12 * d12;
        color = new Vector3(0.5f); alpha = 1f;
        if (det < 1e-12f) return false;
        float v = (d22 * q1 - d12 * q2) / det, w = (d11 * q2 - d12 * q1) / det, u = 1 - v - w;
        int k = tri * 3;
        var uv = s.Uv[k] * u + s.Uv[k + 1] * v + s.Uv[k + 2] * w;
        // texture size of one sample: how much texture space the triangle covers per unit of surface
        var (t1, t2) = (s.Uv[k + 1] - s.Uv[k], s.Uv[k + 2] - s.Uv[k]);
        float perUnit = MathF.Sqrt(MathF.Abs(t1.X * t2.Y - t1.Y * t2.X) / MathF.Sqrt(det));
        float span = footprint * perUnit / MathF.Sqrt(MathF.Max(0.15f, facing)); // grazing surfaces are seen squashed
        var (mat, tint) = _draws[s.Draw[tri]];
        var m = _mat[mat];
        if (m.TexA < 0) return false;
        color = Sample(_tex[m.TexA], uv, span, out alpha) * m.TintA;
        if (m.TexB >= 0)
        {
            float blend = (s.Blend[k] * u + s.Blend[k + 1] * v + s.Blend[k + 2] * w) / 255f;
            if (m.TexMod >= 0)
            {
                // the game's blend texture: green = where the second layer comes in first, red = how soft the border is, unless
                // the material has one softness for all (stored as the alpha reference, below 0.5)
                var mod = Sample(_tex[m.TexMod], uv, span, out _);
                float soft = m.Kind != 1 && m.AlphaRef < 0.5f ? m.AlphaRef : mod.X;
                float lo = MathF.Max(0, mod.Y - soft), hi = MathF.Min(1, mod.Y + soft);
                float t = hi > lo ? Math.Clamp((blend - lo) / (hi - lo), 0, 1) : blend >= mod.Y ? 1 : 0;
                blend = t * t * (3 - 2 * t);
            }
            if (blend > 0) color = Vector3.Lerp(color, Sample(_tex[m.TexB], uv, span, out _) * m.TintB, blend);
        }
        color *= tint;
        return true;
    }

    private static Vector3 Sample(Texture t, Vector2 uv, float span, out float alpha)
    {
        float fu = uv.X - MathF.Floor(uv.X), fv = uv.Y - MathF.Floor(uv.Y);
        int mip = Math.Clamp((int)MathF.Round(MathF.Log2(MathF.Max(1f, span * MathF.Max(t.W, t.H)))), 0, t.Y.Length - 1);
        int w = t.W >> mip, h = t.H >> mip;
        float y = Bilinear(t.Y[mip], w, h, fu, fv);
        alpha = t.A is null ? 1f : Bilinear(t.A[mip], w, h, fu, fv) / 255f;
        int cw = Math.Max(1, t.W / 4), ch = Math.Max(1, t.H / 4);
        float co = (Bilinear(t.Co, cw, ch, fu, fv) - 128) * 2, cg = (Bilinear(t.Cg, cw, ch, fu, fv) - 128) * 4;
        // y = (r + 2g + b)/4, co = r − b, cg = 2g − r − b
        float g = y + cg / 4, rb = 2 * y - cg / 2;
        return Vector3.Clamp(new Vector3((rb + co) / 2, g, (rb - co) / 2) / 255f, Vector3.Zero, Vector3.One);
    }

    private static float Bilinear(byte[] p, int w, int h, float u, float v)
    {
        float x = u * w - 0.5f, y = v * h - 0.5f;
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        int x1 = (x0 + 1) % w, y1 = (y0 + 1) % h;
        x0 = (x0 + w) % w; y0 = (y0 + h) % h;
        float a = p[y0 * w + x0] * (1 - fx) + p[y0 * w + x1] * fx, b = p[y1 * w + x0] * (1 - fx) + p[y1 * w + x1] * fx;
        return a * (1 - fy) + b * fy;
    }
}
