using System.IO.Compression;
using System.Numerics;
using SkiaSharp;
using SteamDatabase.ValvePak;
using ValveKeyValue;
using ValveResourceFormat;
using ValveResourceFormat.Blocks;
using ValveResourceFormat.IO;
using ValveResourceFormat.ResourceTypes;

/// <summary>
/// Writes &lt;map&gt;.look: what the map looks like, for finding texture details to aim at (read by the plugin's MapLook).
/// The visible triangles (most detailed version of each prop) with texture coordinates, and the colour textures at the
/// size needed for about 0.3 u per texel. Lighting, reflections and animation are left out.
/// Brotli stream, little endian; see Write for the layout.
/// </summary>
internal static class LookExport
{
    private const float UnitsPerTexel = 0.3f;

    private sealed class Draw
    {
        public int Mat; public Vector3 Tint;
        public required Vector3[] Pos; public required Vector2[] Uv; public byte[]? Blend; public required int[] Idx;
    }

    private sealed class Mat
    {
        public string Name = ""; public byte Kind; // 0 solid, 1 alpha test, 2 see-through overlay
        public string? TexA, TexB, TexMod; public float AlphaRef = 0.5f; public Vector3 TintA = Vector3.One, TintB = Vector3.One;
        public double Units, Uvs; // for the texture size
        public bool Skip;
    }

    private sealed class Tex { public int W, H; public required byte[] Y, Co, Cg; public byte[]? A; }

    public static void Run(string mapVpk, string gameVpk, string outDir)
    {
        var map = Path.GetFileNameWithoutExtension(mapVpk);
        using var pak = new Package(); pak.Read(mapVpk);
        using var main = new Package(); main.Read(gameVpk);
        Resource? Load(string path)
        {
            foreach (var p in new[] { pak, main })
            {
                if (p.FindEntry(path) is not { } en) continue;
                p.ReadEntry(en, out var b);
                var r = new Resource { FileName = path };
                r.Read(new MemoryStream(b));
                return r;
            }
            return null;
        }

        var mats = new List<Mat>(); var matIds = new Dictionary<string, int>(); var draws = new List<Draw>();
        int MatId(string name)
        {
            if (matIds.TryGetValue(name, out int id)) return id;
            matIds[name] = id = mats.Count;
            mats.Add(ReadMat(name, Load(name + "_c")?.DataBlock as Material));
            return id;
        }

        void Add(Mesh mesh, KVObject dc, Matrix4x4 tr, Vector3 tint)
        {
            int mat = MatId((string?)dc["m_material"] ?? "?");
            if (mats[mat].Skip) return;
            Vector3[]? pos = null; Vector2[]? uv = null; Vector4[]? blend = null;
            foreach (var h in dc["m_vertexBuffers"].Values)
            {
                var vb = mesh.VBIB.VertexBuffers[(int)(long)h["m_hBuffer"]];
                foreach (var f in vb.InputLayoutFields)
                {
                    if (f.SemanticName == "POSITION") pos = VBIB.GetVector3AttributeArray(vb, f);
                    else if (f.SemanticName == "TEXCOORD" && f.SemanticIndex == 0) uv = VBIB.GetVector2AttributeArray(vb, f);
                    else if (f.SemanticName == "TEXCOORD" && f.SemanticIndex == 4 && mats[mat].TexB is not null) blend = VBIB.GetVector4AttributeArray(vb, f);
                }
            }
            if (pos is null || uv is null) return;
            var ib = mesh.VBIB.IndexBuffers[(int)(long)dc["m_indexBuffer"]["m_hBuffer"]];
            var idx = GltfModelExporter.ReadIndices(ib, (int)(long)dc["m_nStartIndex"], (int)(long)dc["m_nIndexCount"], (int)(long)dc["m_nBaseVertex"]);
            // only the vertices this draw uses, in order of first use
            var remap = new Dictionary<int, int>(); var order = new List<int>(); var ni = new int[idx.Length / 3 * 3];
            for (int i = 0; i < ni.Length; i++)
            {
                if (!remap.TryGetValue(idx[i], out int k)) { remap[idx[i]] = k = order.Count; order.Add(idx[i]); }
                ni[i] = k;
            }
            var t = dc["m_vTintColor"]?.Values.Select(v => (float)(double)v).ToArray();
            if (t is { Length: >= 3 }) tint *= new Vector3(t[0], t[1], t[2]);
            var d = new Draw
            {
                Mat = mat, Tint = tint, Idx = ni,
                Pos = order.Select(i => Vector3.Transform(pos[i], tr)).ToArray(), Uv = order.Select(i => uv[i]).ToArray(),
                Blend = blend is null ? null : order.Select(i => (byte)Math.Clamp(blend[i].X * 255f + 0.5f, 0, 255)).ToArray(),
            };
            draws.Add(d);
            for (int i = 0; i < ni.Length; i += 3)
            {
                mats[mat].Units += Vector3.Cross(d.Pos[ni[i + 1]] - d.Pos[ni[i]], d.Pos[ni[i + 2]] - d.Pos[ni[i]]).Length();
                var (ua, ub) = (d.Uv[ni[i + 1]] - d.Uv[ni[i]], d.Uv[ni[i + 2]] - d.Uv[ni[i]]);
                mats[mat].Uvs += MathF.Abs(ua.X * ub.Y - ua.Y * ub.X);
            }
        }

        static Vector3 Tint(KVObject? t)
        {
            var v = t?.Values.Select(x => (float)(double)x).ToArray();
            return v is { Length: >= 3 } ? new Vector3(v[0], v[1], v[2]) : Vector3.One;
        }

        var masks = new SortedDictionary<long, int>();
        foreach (var ne in pak.Entries!["vwnod_c"])
        {
            var node = (WorldNode)Load(ne.GetFullPath())!.DataBlock!;
            foreach (var so in node.SceneObjects)
            {
                var name = (string?)so["m_renderableModel"];
                if (string.IsNullOrEmpty(name) || Load(name + "_c")?.DataBlock is not Model model) continue;
                foreach (var em in model.GetEmbeddedMeshesForLod(0))
                foreach (var s in em.Mesh.Data["m_sceneObjects"].Values)
                foreach (var dc in s["m_drawCalls"].Values) Add(em.Mesh, dc, Transform(so["m_vTransform"]), Tint(so["m_vTintColor"]));
            }
            foreach (var ag in node.AggregateSceneObjects)
            {
                if (Load((string)ag["m_renderableModel"]! + "_c")?.DataBlock is not Model model) continue;
                var mesh = model.GetEmbeddedMeshes().First().Mesh;
                var dcs = mesh.Data["m_sceneObjects"].Values.SelectMany(s => s["m_drawCalls"].Values).ToList();
                var trs = ag["m_fragmentTransforms"]?.Values.ToList() ?? [];
                int ti = 0;
                foreach (var f in ag["m_aggregateMeshes"].Values)
                {
                    var tr = (bool)f["m_bHasTransform"] ? Transform(trs[ti++]) : Matrix4x4.Identity;
                    long lod = (long)f["m_nLODGroupMask"];
                    masks[lod] = masks.GetValueOrDefault(lod) + 1;
                    if (lod != 0 && (lod & 1) == 0) continue;
                    Add(mesh, dcs[(int)(long)f["m_nDrawCallIndex"]], tr, f["m_vTintColor"] is { } ft ? Tint255(ft) : Vector3.One);
                }
            }
        }

        // the wires between the houses: thin, but against the sky some of the best lines to aim at
        var ropes = Ropes.Read(pak);
        foreach (var rope in ropes)
        {
            int mat = MatId("materials/cable/csgo_placeholder_cable.vmat");
            if (mats[mat].Skip) break;
            var (pos, idx) = Ropes.Tube(rope);
            draws.Add(new Draw { Mat = mat, Tint = rope.Tint, Pos = pos, Uv = new Vector2[pos.Length], Idx = idx });
        }
        Console.WriteLine($"{map}: {ropes.Count} wires");

        // textures, at the size their materials need
        var texIds = new Dictionary<string, int>(); var texs = new List<Tex>(); var texSize = new Dictionary<string, int>();
        foreach (var m in mats.Where(m => !m.Skip))
        {
            double perUv = m.Uvs > 1e-9 ? Math.Sqrt(m.Units / m.Uvs) : 64;
            int want = 64; while (want < 2048 && want * UnitsPerTexel < perUv) want *= 2;
            foreach (var t in new[] { m.TexA, m.TexB, m.TexMod }) if (t is not null) texSize[t] = Math.Max(texSize.GetValueOrDefault(t), want);
        }
        int failed = 0;
        int TexId(string? name, bool alpha)
        {
            if (name is null) return -1;
            var key = name + (alpha ? "|a" : "");
            if (texIds.TryGetValue(key, out int id)) return id;
            int at = -1;
            try
            {
                if (Load(name + "_c")?.DataBlock is Texture tx) { texs.Add(Decode(tx, texSize[name], alpha)); at = texs.Count - 1; }
            }
            catch (Exception ex) { failed++; Console.WriteLine($"  texture {name}: {ex.Message}"); }
            return texIds[key] = at;
        }
        var ids = mats.Select(m => m.Skip ? (-1, -1, -1) : (TexId(m.TexA, m.Kind != 0), TexId(m.TexB, false), TexId(m.TexMod, false))).ToList();

        Directory.CreateDirectory(outDir);
        var file = Path.Combine(outDir, map + ".look");
        using (var fs = File.Create(file))
        using (var br = new BrotliStream(fs, CompressionLevel.Optimal))
        using (var w = new BinaryWriter(new BufferedStream(br, 1 << 20)))
            Write(w, mats, ids, texs, draws);
        foreach (var (k, v) in Blendings.OrderBy(k => k.Key)) Console.WriteLine($"  blending {k.Item1}, second layer {k.Item2}, blend texture {k.Item3}: {v} materials");
        Console.WriteLine($"{map}: {draws.Sum(d => d.Idx.Length / 3)} triangles, {draws.Count} draws, {mats.Count(m => !m.Skip)} materials, {texs.Count} textures " +
                          $"({failed} failed), lod masks {string.Join(" ", masks.Select(m => $"{m.Key}:{m.Value}"))} -> {new FileInfo(file).Length / 1e6:0.0} MB");
    }

    private static void Write(BinaryWriter w, List<Mat> mats, List<(int a, int b, int m)> ids, List<Tex> texs, List<Draw> draws)
    {
        w.Write(0x314C4655); // "UFL1"
        w.Write(texs.Count);
        foreach (var t in texs)
        {
            w.Write((ushort)t.W); w.Write((ushort)t.H); w.Write(t.A is not null);
            w.Write(t.Y); w.Write(t.Co); w.Write(t.Cg);
            if (t.A is not null) w.Write(t.A);
        }
        w.Write(mats.Count);
        for (int i = 0; i < mats.Count; i++)
        {
            var m = mats[i];
            w.Write(m.Kind); w.Write(ids[i].a); w.Write(ids[i].b); w.Write(ids[i].m); w.Write(m.AlphaRef);
            foreach (var v in new[] { m.TintA, m.TintB }) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
            w.Write(Path.GetFileNameWithoutExtension(m.Name));
        }
        // positions: 16 bits per axis over the map's box
        var min = new Vector3(float.MaxValue); var max = new Vector3(float.MinValue);
        foreach (var d in draws) foreach (var p in d.Pos) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        var scale = (max - min) / 65535f;
        foreach (var v in new[] { min, scale }) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
        w.Write(draws.Count);
        foreach (var d in draws)
        {
            w.Write(d.Mat); w.Write(d.Tint.X); w.Write(d.Tint.Y); w.Write(d.Tint.Z);
            w.Write(d.Pos.Length); w.Write(d.Idx.Length); w.Write(d.Blend is not null);
            for (int axis = 0; axis < 3; axis++)
            {
                ushort prev = 0;
                foreach (var p in d.Pos)
                {
                    float q = axis switch { 0 => (p.X - min.X) / scale.X, 1 => (p.Y - min.Y) / scale.Y, _ => (p.Z - min.Z) / scale.Z };
                    var u = (ushort)Math.Clamp(MathF.Round(q), 0, 65535);
                    w.Write((ushort)(u - prev)); prev = u;
                }
            }
            foreach (var t in d.Uv) w.Write(t.X);
            foreach (var t in d.Uv) w.Write(t.Y);
            if (d.Blend is not null) w.Write(d.Blend);
            int last = 0;
            foreach (int i in d.Idx) { w.Write(i - last); last = i; }
        }
    }

    private static readonly Dictionary<(long, bool, bool), int> Blendings = [];
    private static Mat ReadMat(string name, Material? m)
    {
        var r = new Mat { Name = name };
        // missing and tool materials (light blockers, invisible brushes) are not visible in game
        if (m is null || name.Contains("/tools/") || m.ShaderName.Contains("black_unlit") || m.ShaderName.Contains("sky") || m.ShaderName.Contains("water") || m.ShaderName.Contains("effects"))
        { r.Skip = true; return r; }
        string? T(params string[] keys) => keys.Select(k => m.TextureParams.GetValueOrDefault(k)).FirstOrDefault(v => v is not null);
        Vector3 V(string key) => m.VectorParams.TryGetValue(key, out var v) ? new Vector3(v.X, v.Y, v.Z) : Vector3.One;
        long I(string key) => m.IntParams.GetValueOrDefault(key);
        r.TexA = T("g_tColor", "g_tColor1", "g_tLayer1Color", "g_tColorA") ?? m.TextureParams.FirstOrDefault(t => t.Key.Contains("Color")).Value;
        if (r.TexA is null) { r.Skip = true; return r; }
        r.TexB = T("g_tLayer2Color", "g_tColor2", "g_tColorB");
        if (r.TexB is not null) r.TexMod = T("g_tBlendModulation");
        Blendings[(I("F_FANCY_BLENDING"), r.TexB is not null, r.TexMod is not null)] = Blendings.GetValueOrDefault((I("F_FANCY_BLENDING"), r.TexB is not null, r.TexMod is not null)) + 1;
        r.TintA = V("g_vColorTint") * V("g_vLayer1Tint"); r.TintB = V("g_vColorTint") * V("g_vLayer2Tint");
        r.Kind = I("F_TRANSLUCENT") != 0 || I("F_OVERLAY") != 0 || m.ShaderName.Contains("overlay") || m.ShaderName.Contains("decal") ? (byte)2
            : I("F_ALPHA_TEST") != 0 || m.ShaderName.Contains("foliage") ? (byte)1 : (byte)0;
        // the newer way of blending: one softness for the whole material instead of the blend texture's red. Kept in AlphaRef,
        // which blended materials don't use (0.5 = the texture's red)
        if (r.Kind != 1 && r.TexMod is not null && I("F_FANCY_BLENDING") >= 2) r.AlphaRef = Math.Clamp(m.FloatParams.GetValueOrDefault("g_flBlendSoftness", 0.01f), 0.001f, 0.49f);
        if (r.Kind == 1) r.AlphaRef = Math.Clamp(m.FloatParams.GetValueOrDefault("g_flAlphaTestReference", 0.5f), 0.1f, 0.9f);
        return r;
    }

    private static Tex Decode(Texture tx, int size, bool alpha)
    {
        uint mip = 0;
        while (Math.Max(tx.Width, tx.Height) >> (int)mip > size && mip + 1 < tx.NumMipLevels) mip++;
        using var raw = tx.GenerateBitmap(mipLevel: mip);
        using var bmp = raw.Copy(SKColorType.Bgra8888);
        int w = bmp.Width, h = bmp.Height;
        var px = bmp.Bytes;
        var y = new byte[w * h]; var a = alpha ? new byte[w * h] : null;
        int cw = Math.Max(1, w / 4), ch = Math.Max(1, h / 4);
        var co = new int[cw * ch]; var cg = new int[cw * ch]; var n = new int[cw * ch];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int k = j * w + i, o = k * 4;
                int b = px[o], g = px[o + 1], r = px[o + 2];
                y[k] = (byte)(((r + 2 * g + b + 2) >> 2) & 0xFC); // 64 levels: smaller file, no visible loss for this
                if (a is not null) a[k] = (byte)(px[o + 3] & 0xF8 | (px[o + 3] >> 5));
                int c = Math.Min(ch - 1, j * ch / h) * cw + Math.Min(cw - 1, i * cw / w);
                co[c] += r - b; cg[c] += 2 * g - r - b; n[c]++;
            }
        return new Tex
        {
            W = w, H = h, Y = y, A = a,
            Co = co.Select((v, i) => (byte)Math.Clamp(128 + v / Math.Max(1, n[i]) / 2, 0, 255)).ToArray(),
            Cg = cg.Select((v, i) => (byte)Math.Clamp(128 + v / Math.Max(1, n[i]) / 4, 0, 255)).ToArray(),
        };
    }

    private static Vector3 Tint255(KVObject t)
    {
        var v = t.Values.Select(x => (float)(double)x).ToArray();
        if (v.Length < 3) return Vector3.One;
        var c = new Vector3(v[0], v[1], v[2]);
        return MathF.Max(c.X, MathF.Max(c.Y, c.Z)) > 1.001f ? c / 255f : c;
    }

    /// <summary>A 3×4 row matrix (12 numbers, flat or nested) as a System.Numerics transform.</summary>
    private static Matrix4x4 Transform(KVObject t)
    {
        var v = t.Values.SelectMany(x => x.Values.Any() ? x.Values : [x]).Select(x => (float)(double)x).ToArray();
        return new Matrix4x4(v[0], v[4], v[8], 0, v[1], v[5], v[9], 0, v[2], v[6], v[10], 0, v[3], v[7], v[11], 1);
    }
}
