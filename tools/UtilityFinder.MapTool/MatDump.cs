using SteamDatabase.ValvePak;
using ValveResourceFormat;
using ValveResourceFormat.ResourceTypes;

/// <summary>mat &lt;map.vpk&gt; &lt;pak01_dir.vpk&gt; &lt;material.vmat&gt; [out dir]: a material's shader, numbers and textures (with their sizes; as pictures in the folder).</summary>
internal static class MatDump
{
    public static void Run(string mapVpk, string gameVpk, string name, string? outDir)
    {
        using var pak = new Package(); pak.Read(mapVpk);
        using var main = new Package(); main.Read(gameVpk);
        Resource? Load(string path)
        {
            foreach (var p in new[] { pak, main })
                if (p.FindEntry(path) is { } en) { p.ReadEntry(en, out var b); var r = new Resource { FileName = path }; r.Read(new MemoryStream(b)); return r; }
            return null;
        }
        if (Load(name + "_c")?.DataBlock is not Material m) { Console.WriteLine("no such material"); return; }
        Console.WriteLine(m.ShaderName);
        foreach (var (k, v) in m.IntParams.OrderBy(p => p.Key)) Console.WriteLine($"  {k} = {v}");
        foreach (var (k, v) in m.FloatParams.OrderBy(p => p.Key)) Console.WriteLine(FormattableString.Invariant($"  {k} = {v}"));
        foreach (var (k, v) in m.VectorParams.OrderBy(p => p.Key)) Console.WriteLine(FormattableString.Invariant($"  {k} = {v}"));
        foreach (var (k, v) in m.TextureParams.OrderBy(p => p.Key))
        {
            var t = Load(v + "_c")?.DataBlock as Texture;
            Console.WriteLine($"  {k} = {v} {t?.Width}x{t?.Height} {t?.Format}");
            if (outDir is null || t is null) continue;
            Directory.CreateDirectory(outDir);
            using var bmp = t.GenerateBitmap(mipLevel: (uint)Math.Max(0, Math.Min(t.NumMipLevels - 1, (int)Math.Log2(Math.Max(1, t.Width / 1024)))));
            using var f = File.Create(Path.Combine(outDir, k + ".png"));
            bmp.Encode(f, SkiaSharp.SKEncodedImageFormat.Png, 90);
        }
    }
}
