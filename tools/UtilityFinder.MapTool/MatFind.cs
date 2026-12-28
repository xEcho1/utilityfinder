using System.Text.RegularExpressions;
using SteamDatabase.ValvePak;
using ValveResourceFormat;
using ValveResourceFormat.ResourceTypes;

/// <summary>solids &lt;pak_dir.vpk&gt;...: solid materials without light and without a pattern, with their colour (for text panels).</summary>
static class MatFind
{
    public static void Run(IEnumerable<string> vpks)
    {
        foreach (var vpk in vpks)
        {
            using var pak = new Package();
            pak.Read(vpk);
            if (!pak.Entries!.TryGetValue("vmat_c", out var all)) continue;
            var lines = new List<string>();
            int bad = 0;
            foreach (var e in all)
                try
                {
                    pak.ReadEntry(e, out var bytes);
                    using var r = new Resource { FileName = e.GetFullPath() };
                    r.Read(new MemoryStream(bytes));
                    if (r.DataBlock is not Material m) continue;
                    bool both = m.IntParams.GetValueOrDefault("F_RENDER_BACKFACES") == 1;
                    bool unlit = m.ShaderName.Contains("unlit") || m.IntParams.GetValueOrDefault("F_UNLIT") == 1 || m.IntParams.GetValueOrDefault("F_FULLBRIGHT") == 1;
                    if (!unlit || m.IntParams.GetValueOrDefault("F_TRANSLUCENT") == 1 || m.IntParams.GetValueOrDefault("F_ADDITIVE") == 1 || m.IntParams.GetValueOrDefault("F_ALPHA_TEST") == 1) continue;
                    string look = "no texture";
                    if (m.TextureParams.FirstOrDefault(p => p.Key.Contains("olor")).Value is { } tex)
                    {
                        if (pak.FindEntry(tex + "_c") is not { } te) look = "texture elsewhere";
                        else
                        {
                            pak.ReadEntry(te, out var tb);
                            using var tr = new Resource { FileName = tex };
                            tr.Read(new MemoryStream(tb));
                            using var bmp = ((Texture)tr.DataBlock!).GenerateBitmap();
                            var px = bmp.Pixels;
                            int Span(Func<SkiaSharp.SKColor, int> f) => px.Max(f) - px.Min(f);
                            if (Math.Max(Span(c => c.Red), Math.Max(Span(c => c.Green), Span(c => c.Blue))) > 12) continue;
                            look = $"rgb {px[0].Red} {px[0].Green} {px[0].Blue}";
                        }
                    }
                    lines.Add($"{e.GetFullPath()} | {look} | both sides {both} | {m.ShaderName} | " + string.Join(" ", m.IntParams.Where(p => p.Key.StartsWith("F_")).Select(p => $"{p.Key[2..]}={p.Value}")) +
                              " | " + string.Join(" ", m.VectorParams.Where(p => p.Key.Contains("olor")).Select(p => $"{p.Key}={p.Value}")) +
                              " | " + string.Join(" ", m.TextureParams.Where(p => p.Key.Contains("olor")).Select(p => p.Value)));
                }
                catch (Exception) { bad++; }
            Console.WriteLine($"{vpk}: {all.Count} materials, {lines.Count} match, {bad} unreadable");
            foreach (var l in lines.Order()) Console.WriteLine(l);
        }
    }
}
