using System.Numerics;
using System.Text.Json;

namespace UtilityFinder.MapData;

/// <summary>
/// The names the game shows under the radar ("Long Doors"), from the volumes the map's makers drew
/// (mapdata/&lt;map&gt;.places.json, written by tools/UtilityFinder.MapTool).
/// </summary>
public sealed class Places
{
    private sealed record Place(string Name, List<float[]> Volumes);
    private readonly List<Place> _places;

    private Places(List<Place> places) => _places = places;

    public static Places? Load(string file)
        => File.Exists(file) && JsonSerializer.Deserialize<List<Place>>(File.ReadAllText(file)) is { Count: > 0 } p ? new Places(p) : null;

    /// <summary>The place at a point, or the nearest one between places.</summary>
    public string At(Vector3 p)
    {
        var best = ("", Off: float.MaxValue);
        foreach (var place in _places)
            foreach (var v in place.Volumes)
            {
                float off = float.MinValue; // how far outside, at the plane it is farthest outside of
                for (int i = 0; i + 3 < v.Length; i += 4) off = MathF.Max(off, v[i] * p.X + v[i + 1] * p.Y + v[i + 2] * p.Z - v[i + 3]);
                if (off < best.Off) best = (place.Name, off);
            }
        return best.Item1;
    }
}
