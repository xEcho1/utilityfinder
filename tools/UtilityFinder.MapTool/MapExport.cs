using System.Buffers.Binary;
using System.Security.Cryptography;

/// <summary>All data files of one map, from the game's own files. Used by the map tool and by the launcher.</summary>
internal static class MapExport
{
    /// <summary>Raise this when an exporter writes something else than before: every launcher then makes the files anew.</summary>
    public const int Version = 1;

    public static string[] FilesOf(string map) => [map + ".tri", map + ".player.tri", map + ".sight.tri", map + ".nav.json", map + ".places.json", map + ".look"];

    public static void Run(string mapVpk, string gameVpk, string outDir)
    {
        Directory.CreateDirectory(outDir);
        PhysicsExport.Run(mapVpk, outDir);
        NavExport.Run(mapVpk, outDir);
        PlaceExport.Run(mapVpk, gameVpk, outDir);
        LookExport.Run(mapVpk, gameVpk, outDir);
        var missing = FilesOf(Path.GetFileNameWithoutExtension(mapVpk)).Where(f => new FileInfo(Path.Combine(outDir, f)) is not { Exists: true, Length: > 0 }).ToList();
        if (missing.Count > 0) throw new InvalidDataException("not written: " + string.Join(", ", missing));
    }

    /// <summary>
    /// Says which version of a map this is: a hash of the package's table of contents, which has every file's name, size and
    /// checksum. Reads a few hundred KB, not the whole map, and stays the same when Steam only writes the same map again.
    /// </summary>
    public static string Fingerprint(string mapVpk)
    {
        using var f = File.OpenRead(mapVpk);
        var head = new byte[12];
        f.ReadExactly(head);
        uint U(int i) => BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(i));
        if (U(0) != 0x55AA1234 || U(4) is not (1 or 2) || U(8) is 0 or > 200_000_000) throw new InvalidDataException(Path.GetFileName(mapVpk) + " is not a map package");
        if (U(4) == 2) f.Seek(16, SeekOrigin.Current);
        var toc = new byte[U(8)];
        f.ReadExactly(toc);
        return $"v{Version} {f.Length} {Convert.ToHexString(SHA256.HashData(toc))[..32]}";
    }
}
