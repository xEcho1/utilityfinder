using System.Text.RegularExpressions;
using SteamDatabase.ValvePak;
using ValveResourceFormat;

/// <summary>find &lt;pak_dir.vpk&gt; &lt;regex&gt; [print]: files in a package; with print, materials as text.</summary>
static class PakFind
{
    public static void Run(string vpk, string pattern, bool print)
    {
        using var pak = new Package();
        pak.Read(vpk);
        foreach (var e in pak.Entries!.Values.SelectMany(l => l).Where(e => Regex.IsMatch(e.GetFullPath(), pattern, RegexOptions.IgnoreCase)).Take(200))
        {
            Console.WriteLine(e.GetFullPath());
            if (!print) continue;
            pak.ReadEntry(e, out var bytes);
            var r = new Resource { FileName = e.GetFullPath() };
            r.Read(new MemoryStream(bytes));
            Console.WriteLine(r.DataBlock?.ToString());
        }
    }
}
