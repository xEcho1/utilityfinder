using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UtilityFinder.MapData;

/// <summary>
/// Walkable areas of the map and their connections, for travel times from spawns.
/// File format (mapdata/&lt;map&gt;.nav.json):
/// { "areas": [ { "id": 1, "center": [x,y,z], "connections": [2,3] }, ... ] }
/// </summary>
public sealed class NavGraph
{
    public sealed class AreaJson
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("center")] public float[] Center { get; set; } = [0, 0, 0];
        [JsonPropertyName("connections")] public int[] Connections { get; set; } = [];
    }

    public sealed class FileJson
    {
        [JsonPropertyName("areas")] public List<AreaJson> Areas { get; set; } = [];
    }

    public Vector3[] Centers { get; }
    private readonly int[][] _adj;

    public int Count => Centers.Length;

    private NavGraph(Vector3[] centers, int[][] adj)
    {
        Centers = centers;
        _adj = adj;
    }

    public static NavGraph Load(string file)
    {
        var data = JsonSerializer.Deserialize<FileJson>(File.ReadAllText(file)) ?? new FileJson();
        var index = new Dictionary<int, int>();
        for (int i = 0; i < data.Areas.Count; i++) index[data.Areas[i].Id] = i;
        var centers = data.Areas.Select(a => new Vector3(a.Center[0], a.Center[1], a.Center[2])).ToArray();
        var adj = data.Areas.Select(a => a.Connections.Where(index.ContainsKey).Select(c => index[c]).ToArray()).ToArray();
        return new NavGraph(centers, adj);
    }

    /// <summary>Closest area to a point (height differences weigh more, to pick the right floor).</summary>
    public int Nearest(Vector3 p)
    {
        int best = -1;
        float bestD = float.MaxValue;
        for (int i = 0; i < Centers.Length; i++)
        {
            var d = Centers[i] - p;
            float dist = d.X * d.X + d.Y * d.Y + 4f * d.Z * d.Z;
            if (dist < bestD) { bestD = dist; best = i; }
        }
        return best;
    }

    /// <summary>Path distance (units) from a point to every area. Unreachable = +∞.</summary>
    public float[] DistancesFrom(Vector3 start)
    {
        var dist = new float[Centers.Length];
        Array.Fill(dist, float.PositiveInfinity);
        int s = Nearest(start);
        if (s < 0) return dist;
        dist[s] = Vector3.Distance(start, Centers[s]);
        var pq = new PriorityQueue<int, float>();
        pq.Enqueue(s, dist[s]);
        while (pq.TryDequeue(out int u, out float du))
        {
            if (du > dist[u]) continue;
            foreach (int v in _adj[u])
            {
                float nd = du + Vector3.Distance(Centers[u], Centers[v]);
                if (nd < dist[v])
                {
                    dist[v] = nd;
                    pq.Enqueue(v, nd);
                }
            }
        }
        return dist;
    }

    /// <summary>The closest areas to a point, nearest first.</summary>
    public List<int> NearestFew(Vector3 p, int count)
        => Enumerable.Range(0, Centers.Length).OrderBy(i => { var d = Centers[i] - p; return d.X * d.X + d.Y * d.Y + 4f * d.Z * d.Z; }).Take(count).ToList();

    /// <summary>The areas on the shortest way from one to another, both included; null without a way.</summary>
    public List<int>? Way(int from, int to)
    {
        if (from < 0 || to < 0) return null;
        var dist = new float[Centers.Length];
        var back = new int[Centers.Length];
        Array.Fill(dist, float.PositiveInfinity);
        dist[from] = 0; back[from] = -1;
        var pq = new PriorityQueue<int, float>();
        pq.Enqueue(from, 0);
        while (pq.TryDequeue(out int u, out float du) && u != to)
        {
            if (du > dist[u]) continue;
            foreach (int v in _adj[u])
                if (du + Vector3.Distance(Centers[u], Centers[v]) is var nd && nd < dist[v]) { dist[v] = nd; back[v] = u; pq.Enqueue(v, nd); }
        }
        if (!float.IsFinite(dist[to])) return null;
        var way = new List<int>();
        for (int i = to; i >= 0; i = back[i]) way.Add(i);
        way.Reverse();
        return way;
    }

    /// <summary>Distance from a precomputed field to a specific point (via its nearest area).</summary>
    public float DistanceTo(float[] field, Vector3 p)
    {
        int a = Nearest(p);
        return a < 0 ? float.PositiveInfinity : field[a] + Vector3.Distance(Centers[a], p);
    }
}

/// <summary>Loads mapdata for the current map in the background. Missing data = features degrade gracefully.</summary>
public sealed class MapStore
{
    public string Map { get; private set; } = "";
    /// <summary>What grenades hit (grenade physics).</summary>
    public Bvh? Bvh { get; private set; }
    /// <summary>What players hit, player clips included (spots, floors, run-ups). Falls back to Bvh.</summary>
    public Bvh? PlayerBvh { get; private set; }
    /// <summary>What blocks the view, no clips (aim points, sightlines, markers). Falls back to Bvh.</summary>
    public Bvh? SightBvh { get; private set; }
    public NavGraph? Nav { get; private set; }
    /// <summary>The names under the radar, or null.</summary>
    public Places? Places { get; private set; }
    /// <summary>The map's visible surfaces and textures (loaded per search: they take a lot of memory), or null.</summary>
    public string? LookFile { get; private set; }
    public string Status { get; private set; } = "No map data.";
    private int _generation;

    public void LoadAsync(string dir, string map, Action? loaded = null)
    {
        int gen = ++_generation;
        Map = map;
        Bvh = null;
        PlayerBvh = null;
        SightBvh = null;
        Nav = null;
        Places = null;
        LookFile = Path.Combine(dir, $"{map}.look") is var look && File.Exists(look) ? look : null;
        Status = "Loading map data…";
        var tri = Path.Combine(dir, $"{map}.tri");
        var nav = Path.Combine(dir, $"{map}.nav.json");
        Task.Run(() =>
        {
            Bvh? bvh = null, player = null, sight = null;
            NavGraph? graph = null;
            Places? places = null;
            var notes = new List<string>();
            try { if (File.Exists(tri)) bvh = Bvh.Load(tri); else notes.Add("no collision data"); }
            catch (Exception ex) { notes.Add($"collision data unreadable ({ex.Message})"); }
            try
            {
                var pt = Path.Combine(dir, $"{map}.player.tri");
                var st = Path.Combine(dir, $"{map}.sight.tri");
                if (File.Exists(pt)) player = Bvh.Load(pt);
                if (File.Exists(st)) sight = Bvh.Load(st);
            }
            catch (Exception ex) { notes.Add($"player/sight collision unreadable ({ex.Message})"); }
            try { if (File.Exists(nav)) graph = NavGraph.Load(nav); else notes.Add("no nav data"); }
            catch (Exception ex) { notes.Add($"nav data unreadable ({ex.Message})"); }
            try { places = Places.Load(Path.Combine(dir, $"{map}.places.json")); }
            catch (Exception ex) { notes.Add($"place names unreadable ({ex.Message})"); }
            if (gen != _generation) return;
            Bvh = bvh;
            PlayerBvh = player ?? bvh;
            SightBvh = sight ?? bvh;
            Nav = graph;
            Places = places;
            Status = notes.Count == 0
                ? $"Map data loaded ({bvh!.TriangleCount:N0} triangles{(player is null ? ", no player clips" : "")}, {graph!.Count:N0} nav areas)."
                : $"Map data incomplete: {string.Join(", ", notes)}. Sightline checks, wall anchoring and spawn timing are limited.";
            loaded?.Invoke();
        });
    }
}
