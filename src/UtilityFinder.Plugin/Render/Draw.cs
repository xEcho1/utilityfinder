using System.Drawing;
using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using UtilityFinder.Util;

namespace UtilityFinder.Render;

/// <summary>
/// Beams and world text grouped in named layers. Redrawing a layer replaces it. The shared setup is visible to everyone;
/// a layer made with <see cref="For"/> only to its player (see <see cref="HideFromOthers"/>), so friends on the server
/// each have their own lineups, rings and texts.
/// </summary>
public sealed class Draw
{
    private readonly Dictionary<string, List<(CBaseEntity E, uint Index)>> _layers = [];

    public static readonly Color Target = Color.FromArgb(255, 255, 80, 80);
    public static readonly Color Area = Color.FromArgb(255, 80, 200, 255);
    public static readonly Color AreaOpen = Color.FromArgb(255, 255, 200, 60);
    public static readonly Color Good = Color.FromArgb(255, 80, 255, 120);
    public static readonly Color Bad = Color.FromArgb(255, 255, 70, 70);
    public static readonly Color Aim = Color.FromArgb(255, 255, 255, 255);
    public static readonly Color Path = Color.FromArgb(255, 255, 160, 40);
    public static readonly Color Stop = Color.FromArgb(255, 255, 90, 230); // the end of a side-step: not the colour of the throw
    public static readonly Color View = Color.FromArgb(255, 200, 120, 255);
    public static readonly Color Team = Color.FromArgb(255, 120, 170, 255);
    public static readonly Color SpawnT = Color.FromArgb(255, 255, 205, 110);

    /// <summary>The name of a player's own layer.</summary>
    public static string For(int slot, string layer) => $"p{slot}:{layer}";

    private static int? OwnerOf(string layer)
        => layer[0] == 'p' && layer.IndexOf(':') is > 1 and var i && int.TryParse(layer.AsSpan(1, i - 1), out int slot) ? slot : null;

    /// <summary>Entities only one player sees, per player.</summary>
    private readonly Dictionary<int, HashSet<uint>> _owned = [];

    /// <summary>Only this player gets to see it.</summary>
    public void Own(int slot, CBaseEntity e)
    {
        if (!_owned.TryGetValue(slot, out var set)) _owned[slot] = set = [];
        set.Add(e.Index);
    }

    /// <summary>Call before removing it: the game uses the number again for something else.</summary>
    public void Disown(int slot, CBaseEntity e)
    {
        if (_owned.TryGetValue(slot, out var set)) set.Remove(e.Index);
    }

    /// <summary>Players who aim with the full-screen crosshair right now: they don't get the signs, which would cover its lines.</summary>
    public HashSet<int> SignsAway { get; } = [];

    /// <summary>The server is about to send the world to its players: leaves out what belongs to another one.</summary>
    public void HideFromOthers(CCheckTransmitInfoList list)
    {
        if (_owned.Count == 0 && SignsAway.Count == 0) return;
        foreach (var (info, player) in list)
        {
            if (player is null) continue;
            int slot = player.Slot;
            foreach (var (owner, set) in _owned)
                if (owner != slot)
                    foreach (uint index in set) info.TransmitEntities.Remove(index);
            if (SignsAway.Contains(slot))
                foreach (var sign in _signs.Values.SelectMany(l => l))
                    if (sign.Text.IsValid) info.TransmitEntities.Remove(sign.Text.Index);
        }
    }

    /// <summary>The player left.</summary>
    public void Forget(int slot)
    {
        ClearGroup(For(slot, ""));
        _owned.Remove(slot);
        SignsAway.Remove(slot);
        _eyes.Remove(slot);
        _widthsFor.Remove(slot);
    }

    public void Clear(string layer)
    {
        _pieces.Remove(layer);
        _signs.Remove(layer);
        if (!_layers.Remove(layer, out var list)) return;
        int? owner = OwnerOf(layer);
        foreach (var (e, index) in list)
        {
            // also when the game removed it already: its number belongs to something else by now, which would be hidden
            if (owner is { } o && _owned.TryGetValue(o, out var set)) set.Remove(index);
            if (e.IsValid) e.Remove();
        }
    }

    /// <summary>Clears every layer whose name starts like this.</summary>
    public void ClearGroup(string prefix)
    {
        foreach (var key in _layers.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList()) Clear(key);
    }

    public void ClearAll()
    {
        foreach (var key in _layers.Keys.ToList()) Clear(key);
    }

    /// <summary>Forget all entity references (they're gone after a map change).</summary>
    public void Reset() { _layers.Clear(); _pieces.Clear(); _signs.Clear(); _owned.Clear(); _eyes.Clear(); _widthsFor.Clear(); }

    /// <summary>How many lines and texts are up, per layer.</summary>
    public string Count() => string.Join(", ", _layers.Select(l => $"{l.Key} {l.Value.Count(e => e.E.IsValid)}"));

    public bool Has(string layer) => _layers.ContainsKey(layer);

    /// <summary>Drawn, and all of it is still there: a round restart removes every line and text from the world.</summary>
    public bool Whole(string layer) => _layers.TryGetValue(layer, out var list) && list.All(e => e.E.IsValid);

    private void Add(string layer, CBaseEntity e)
    {
        if (!_layers.TryGetValue(layer, out var list)) _layers[layer] = list = [];
        list.Add((e, e.Index));
        if (OwnerOf(layer) is { } owner) Own(owner, e);
    }

    /// <summary>Thinnest line drawn.</summary>
    public const float MinWidth = 0.06f;
    /// <summary>How wide lines look, whatever their distance (degrees; the game draws them about half as wide again).</summary>
    public const float LineDeg = 0.07f;
    /// <summary>Longest straight beam: longer lines are split, so a part close to the eye can be thin and the rest not.</summary>
    private const float MaxPiece = 96f;

    /// <summary>Line width that covers this angle at this distance from the eye.</summary>
    public static float WidthAt(float dist, float deg, float max = float.MaxValue)
        => Math.Clamp(dist * MathF.Tan(deg * MathF.PI / 180f), MinWidth, MathF.Max(MinWidth, max));

    /// <summary>Each player's eye; lines are drawn for it and follow it (see <see cref="FollowEye"/>).</summary>
    private readonly Dictionary<int, Vector3> _eyes = [], _widthsFor = [];

    /// <summary>The eyes a layer is drawn for: its player's, or everyone's for a shared one.</summary>
    private IEnumerable<Vector3> Viewers(string layer)
        => OwnerOf(layer) is not { } owner ? _eyes.Values : _eyes.TryGetValue(owner, out var eye) ? [eye] : [];

    private sealed record Piece(CBeam Beam, Vector3 A, Vector3 B, float Max, float Deg) { public float W0, W1; }
    private readonly Dictionary<string, List<Piece>> _pieces = [];

    /// <summary>
    /// Keeps every line as thin as it should look when the player walks up to it: a 2 u line is right across the map and
    /// a wide band at the player's feet. Shared lines go by whoever is closest.
    /// </summary>
    public void FollowEye(int slot, Vector3 eye)
    {
        _eyes[slot] = eye;
        if (_widthsFor.TryGetValue(slot, out var last) && Vector3.Distance(eye, last) < 4f) return;
        _widthsFor[slot] = eye;
        bool Mine(string layer) => OwnerOf(layer) is not { } owner || owner == slot;
        foreach (var (layer, s) in _signs.Where(l => Mine(l.Key)).SelectMany(l => l.Value.Select(s => (l.Key, s))))
        {
            if (!s.Text.IsValid) continue;
            float size = Viewers(layer).Min(s.SizeFrom);
            if (MathF.Abs(size - s.Size) < 0.08f * s.Size) continue;
            s.Size = size;
            s.Text.WorldUnitsPerPx = size / SignFont;
            Utilities.SetStateChanged(s.Text, "CPointWorldText", "m_flWorldUnitsPerPx");
        }
        foreach (var (layer, p) in _pieces.Where(l => Mine(l.Key)).SelectMany(l => l.Value.Select(p => (l.Key, p))))
        {
            if (!p.Beam.IsValid) continue;
            var (w0, w1) = Widths(layer, p.A, p.B, p.Max, p.Deg);
            if (MathF.Abs(w0 - p.W0) < 0.15f * p.W0 && MathF.Abs(w1 - p.W1) < 0.15f * p.W1) continue;
            (p.W0, p.W1) = (w0, w1);
            p.Beam.Width = w0; p.Beam.EndWidth = w1;
            Utilities.SetStateChanged(p.Beam, "CBeam", "m_fWidth");
            Utilities.SetStateChanged(p.Beam, "CBeam", "m_fEndWidth");
        }
    }

    /// <summary>Widths at both ends of a piece: by the distance of each end, but not more than its nearest point allows.</summary>
    public static (float w0, float w1) Widths(Vector3 eye, Vector3 a, Vector3 b, float max, float deg)
    {
        var ab = b - a;
        float t = ab.LengthSquared() < 1e-6f ? 0f : Math.Clamp(Vector3.Dot(eye - a, ab) / ab.LengthSquared(), 0f, 1f);
        float near = Vector3.Distance(eye, a + ab * t) * 1.5f;
        return (WidthAt(MathF.Min(Vector3.Distance(eye, a), near), deg, max), WidthAt(MathF.Min(Vector3.Distance(eye, b), near), deg, max));
    }

    private (float, float) Widths(string layer, Vector3 a, Vector3 b, float max, float deg)
    {
        var (w0, w1) = (max, max);
        foreach (var e in Viewers(layer))
        {
            var (u0, u1) = Widths(e, a, b, max, deg);
            (w0, w1) = (MathF.Min(w0, u0), MathF.Min(w1, u1));
        }
        return (w0, w1);
    }

    /// <param name="width">The most the line may be wide (units); closer to the eye it is drawn thinner.</param>
    public void Line(string layer, Vector3 a, Vector3 b, Color color, float width = 1.5f, float deg = LineDeg)
    {
        int n = Math.Clamp((int)MathF.Ceiling(Vector3.Distance(a, b) / MaxPiece), 1, 12);
        for (int i = 0; i < n; i++) Piece1(layer, Vector3.Lerp(a, b, i / (float)n), Vector3.Lerp(a, b, (i + 1f) / n), color, width, deg);
    }

    private void Piece1(string layer, Vector3 a, Vector3 b, Color color, float max, float deg)
    {
        var beam = Utilities.CreateEntityByName<CBeam>("beam");
        if (beam is null) return;
        var (w0, w1) = Widths(layer, a, b, max, deg);
        beam.Render = color;
        beam.Width = w0;
        beam.EndWidth = w1;
        beam.Teleport(a.ToVector(), new QAngle(0, 0, 0), new Vector(0, 0, 0));
        beam.EndPos.X = b.X;
        beam.EndPos.Y = b.Y;
        beam.EndPos.Z = b.Z;
        beam.DispatchSpawn();
        Add(layer, beam);
        if (!_pieces.TryGetValue(layer, out var list)) _pieces[layer] = list = [];
        list.Add(new Piece(beam, a, b, max, deg) { W0 = w0, W1 = w1 });
    }

    public void Polyline(string layer, IReadOnlyList<Vector3> pts, Color color, bool closed, float width = 1.5f, float deg = LineDeg)
    {
        if (closed && pts.Count > 2) width = MathF.Min(width, ShapeWidth(pts));
        for (int i = 0; i + 1 < pts.Count; i++) Line(layer, pts[i], pts[i + 1], color, width, deg);
        if (closed && pts.Count > 2) Line(layer, pts[^1], pts[0], color, width, deg);
    }

    /// <summary>Widest line for a closed shape: a small part of its narrow side, so a small one stays an outline.</summary>
    public static float ShapeWidth(IReadOnlyList<Vector3> pts)
    {
        // narrow side: the least extent over directions in the shape's own plane
        var mid = pts.Aggregate(Vector3.Zero, (s, p) => s + p) / pts.Count;
        var far = pts.MaxBy(p => Vector3.DistanceSquared(p, mid)) - mid;
        if (far.Length() < 1e-3f) return MinWidth;
        var along = Vector3.Normalize(far);
        float across = 0;
        foreach (var p in pts) { var d = p - mid; across = MathF.Max(across, (d - along * Vector3.Dot(d, along)).Length()); }
        return MathF.Max(MinWidth, across * 2f * 0.06f);
    }

    public static readonly Color AimSoft = Color.FromArgb(255, 0, 255, 255);   // cyan: stands out on sand, stone and sky

    /// <summary>
    /// Aim marker in the style of Valve's map guides. Four guide lines continue the player's own crosshair outwards,
    /// from gapDeg (just past the ends of the crosshair) to the ring that encloses them, so the player lines up the
    /// ends. The middle stays empty so the texture detail under it shows. Sizes are angles from the eye
    /// (1° ≈ 15 px at 1080p and 90° FOV).
    /// The whole marker lies on one plane facing the eye, just in front of the nearest surface any of its sight lines
    /// hits (rayDist), so no part goes behind a wall or a corner; from the eye it looks exactly the same.
    /// </summary>
    public void AimRing(string layer, Vector3 eye, Vector3 point, float gapDeg, Color color, Func<Vector3, Vector3, float?> rayDist,
        float widthDeg = LineDeg, float? ringDeg = null)
    {
        var fwd = point - eye;
        float dist = fwd.Length();
        if (dist < 1f) return;
        fwd /= dist;
        var upRef = MathF.Abs(fwd.Z) > 0.99f ? Vector3.UnitX : Vector3.UnitZ;
        var right = Vector3.Normalize(Vector3.Cross(fwd, upRef));
        var upv = Vector3.Cross(right, fwd);
        float ring = ringDeg ?? gapDeg + 0.6f; // with a ring size of its own: just the ring, no guide lines
        float Tan(float deg) => MathF.Tan(deg * MathF.PI / 180f);

        // nearest surface over the marker's area (sight lines through the ring and across the middle)
        // (the marked point itself may be on something without collision, a lamp or a scaffold: never behind it)
        float near = MathF.Min(dist, rayDist(eye, fwd) ?? dist);
        for (int i = 0; i < 24; i++)
            foreach (float deg in new[] { ring * 0.5f, ring + 0.2f })
            {
                float t = i * MathF.Tau / 24, k = Tan(deg);
                var d = Vector3.Normalize(fwd + right * (k * MathF.Cos(t)) + upv * (k * MathF.Sin(t)));
                if (rayDist(eye, d) is { } h) near = MathF.Min(near, h * Vector3.Dot(d, fwd));
            }

        float depth = MathF.Max(4f, near * 0.92f - 0.5f);
        var c = eye + fwd * depth;
        float R(float deg) => depth * Tan(deg);
        var pts = new List<Vector3>(40);
        for (int i = 0; i < 40; i++)
        {
            float a = i * MathF.Tau / 40;
            pts.Add(c + right * (MathF.Cos(a) * R(ring)) + upv * (MathF.Sin(a) * R(ring)));
        }
        float w = WidthAt(depth, widthDeg);
        for (int i = 0; i < pts.Count; i++) Line(layer, pts[i], pts[(i + 1) % pts.Count], color, w, widthDeg);
        if (ringDeg is null) foreach (var d in new[] { right, -right, upv, -upv })
            Line(layer, c + d * R(gapDeg), c + d * R(ring), color, w, widthDeg); // from just past the crosshair to the ring
    }

    /// <summary>The map as lines and signs see it (set once the map is loaded).</summary>
    public Ray? Solid { get; set; }

    /// <summary>A line laid over the ground.</summary>
    public void GroundLine(string layer, Vector3 a, Vector3 b, Color color, float width, float deg = LineDeg, float maxDrop = 400f)
    {
        if (Solid is not { } ray) { Line(layer, a + new Vector3(0, 0, 2), b + new Vector3(0, 0, 2), color, width, deg); return; }
        var pts = Ground.Follow(ray, a, b, maxDrop);
        for (int i = 0; i + 1 < pts.Count; i++) Line(layer, pts[i], pts[i + 1], color, width, deg);
    }

    /// <summary>An outline laid over the ground: thin lines between marked corners.</summary>
    /// <param name="ends">For an outline that isn't closed: the colour that marks its two open ends.</param>
    public void GroundOutline(string layer, IReadOnlyList<Vector3> corners, Color color, bool closed, float width, float deg, float maxDrop = 400f,
        float cornerSize = 3.5f, Color? ends = null)
    {
        for (int i = 0; i + 1 < corners.Count; i++) GroundLine(layer, corners[i], corners[i + 1], color, width, deg, maxDrop);
        if (closed && corners.Count > 2) GroundLine(layer, corners[^1], corners[0], color, width, deg, maxDrop);
        for (int i = 0; i < corners.Count; i++)
        {
            bool end = !closed && ends is not null && (i == 0 || i == corners.Count - 1);
            if (!end) { Corner(layer, corners[i], color, cornerSize); continue; }
            var at = Corner(layer, corners[i], ends!.Value, cornerSize * 1.8f);
            Corner(layer, corners[i], ends.Value, cornerSize * 1.1f);
            Label(layer, at + new Vector3(0, 0, cornerSize * 1.8f * 2f + 8f), "open end", ends.Value, 6f, 2f);
        }
    }

    /// <summary>Where the mark of a corner stands: at it, or beside it when it is in a wall or under a box.</summary>
    public Vector3 MarkAt(Vector3 at, float size = 3.5f)
    {
        if (Solid is not { } ray) return at;
        float lift = size * 1.25f + 1f;
        return Ground.Place(ray, at + new Vector3(0, 0, lift), size + 1f, size * 2.5f).at - new Vector3(0, 0, lift);
    }

    /// <summary>
    /// A corner or end of a line: a small ring on the ground with a short post in it. Where it would be in a wall or under
    /// a box it stands beside it, with a line to the real place. Returns where it stands.
    /// </summary>
    public Vector3 Corner(string layer, Vector3 at, Color color, float size = 3.5f)
    {
        var mark = MarkAt(at, size);
        if (Vector3.Distance(mark, at) > 1.5f) Line(layer, at + new Vector3(0, 0, 1f), mark + new Vector3(0, 0, 1.5f), color, 0.6f, 0.06f);
        const int n = 8;
        for (int i = 0; i < n; i++)
        {
            Vector3 P(int k) => mark + new Vector3(MathF.Cos(k * MathF.Tau / n) * size, MathF.Sin(k * MathF.Tau / n) * size, 1.5f);
            Line(layer, P(i), P(i + 1), color, 0.6f, 0.06f);
        }
        Line(layer, mark + new Vector3(0, 0, 1f), mark + new Vector3(0, 0, 1f + size * 2f), color, 0.6f, 0.06f);
        return mark;
    }

    /// <summary>A circle laid over the ground.</summary>
    public void GroundCircle(string layer, Vector3 c, float radius, Color color, float width, float deg = LineDeg, float maxDrop = 400f, int segments = 24)
    {
        Vector3 P(int k) => c + new Vector3(MathF.Cos(k * MathF.Tau / segments) * radius, MathF.Sin(k * MathF.Tau / segments) * radius, 0);
        for (int i = 0; i < segments; i++) GroundLine(layer, P(i), P(i + 1), color, width, deg, maxDrop);
    }

    private const float SignFont = 72f;
    /// <summary>Width of a letter and height of a line, as parts of the letter size (Arial, capitals and small letters mixed).</summary>
    private const float LetterWidth = 0.56f, LineHeight = 1.2f;

    private sealed record Sign(CPointWorldText Text, Vector3 At, float Deg, float Min, float Max)
    {
        public float Size;
        public float SizeFrom(Vector3 eye) => Math.Clamp(Vector3.Distance(eye, At) * MathF.Tan(Deg * MathF.PI / 180f), MathF.Min(Min, Max), Max);
    }
    private readonly Dictionary<string, List<Sign>> _signs = [];

    private static (int cols, int rows) Extent(string text)
    {
        var lines = text.Split('\n');
        return (Math.Max(1, lines.Max(l => l.Length)), lines.Length);
    }

    /// <summary>
    /// A sign in the world. It turns to the viewer, looks the same size from near and far, and is moved or made smaller so
    /// that it fits between the walls around it, whichever way it faces.
    /// </summary>
    /// <param name="letter">Largest letter size (units); <paramref name="deg"/> is the size it should look.</param>
    public void Label(string layer, Vector3 pos, string text, Color color, float letter = 6f, float deg = 1.1f)
    {
        var (cols, rows) = Extent(text);
        float half = cols * LetterWidth * letter / 2, room = half;
        if (Solid is { } ray) (pos, room) = Ground.Place(ray, pos, half, rows * LineHeight * letter);
        AddSign(layer, pos, text, color, MathF.Max(0.8f, letter * room / half), deg);
    }

    /// <summary>Full blocks (Arial) in a row are a solid bar: this wide and high each, as parts of the letter size.</summary>
    public const float BlockWidth = 0.708f, BlockHeight = 1.213f;

    /// <summary>
    /// A line that keeps its colour on any background, with a black edge. Beams (<see cref="Line"/>) are added to what is behind them:
    /// on a bright wall every colour becomes white. Texts are not, so this is one, made of full blocks, turned along the line and to the eye.
    /// </summary>
    public void Bar(string layer, Vector3 a, Vector3 b, Vector3 eye, Color color, float width)
    {
        var mid = (a + b) / 2;
        var away = Vector3.Normalize(mid - eye);
        One(mid + away * MathF.Max(0.3f, width * 0.3f), Vector3.Distance(a, b) + width * 0.9f, width * 1.9f, Color.Black);
        One(mid, Vector3.Distance(a, b), width, color);

        void One(Vector3 at, float length, float high, Color c)
        {
            var (blocks, letter) = Blocks(length, high);
            if (Text(layer, at, new string('\u2588', blocks), c, SignFont, facePlayer: false, unitsPerPx: letter / SignFont) is not { } t) return;
            var (pitch, yaw, roll) = Along(b - a, eye - mid);
            t.Teleport(at.ToVector(), new QAngle(pitch, yaw, roll), new Vector(0, 0, 0));
        }
    }

    /// <summary>How many blocks, and how large, for a bar of this length and about this width.</summary>
    public static (int blocks, float letter) Blocks(float length, float width)
    {
        int n = Math.Clamp((int)MathF.Round(length / (width / BlockHeight * BlockWidth)), 1, 160);
        return (n, length / (n * BlockWidth));
    }

    /// <summary>The angles of a text that runs along a direction and faces the viewer as well as it can.</summary>
    public static (float pitch, float yaw, float roll) Along(Vector3 line, Vector3 toEye)
    {
        var x = Vector3.Normalize(line);
        var z = toEye - x * Vector3.Dot(toEye, x);
        z = z.Length() > 1e-3f ? Vector3.Normalize(z) : Vector3.Normalize(Vector3.Cross(x, MathF.Abs(x.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX));
        var y = Vector3.Cross(z, x); // up in the text
        float pitch = -MathF.Asin(Math.Clamp(x.Z, -1f, 1f)) / MathUtil.Deg;
        // straight up or down: turning and rolling are the same then, so only turn
        return MathF.Abs(x.Z) > 0.9999f ? (x.Z > 0 ? -90f : 90f, MathF.Atan2(-y.X, y.Y) / MathUtil.Deg, 0f)
            : (pitch, MathF.Atan2(x.Y, x.X) / MathUtil.Deg, MathF.Atan2(y.Z, z.Z) / MathUtil.Deg);
    }

    /// <summary>A short tag at a line for the crosshair, placed by <see cref="Ground.Beside(Ray, Vector3, Vector3, float, int)"/>.</summary>
    public void Tag(string layer, Vector3 pos, string text, Color color, float letter) => AddSign(layer, pos, text, color, letter * 1.5f, Ground.TagDeg);

    /// <summary>A longer explanation beside the throw direction, read from the spot.</summary>
    public void Board(string layer, Vector3 eye, float yaw, string text, Color color, float letter = 3f)
    {
        var (cols, rows) = Extent(text);
        float half = cols * LetterWidth * letter / 2, room = half;
        var pos = eye + MathUtil.Forward(0, yaw + 60f) * 80f;
        if (Solid is { } ray) (pos, room) = Ground.Beside(ray, eye, yaw, half, rows * LineHeight * letter);
        AddSign(layer, pos, text, color, MathF.Max(0.5f, letter * room / half), 1.5f);
    }

    private void AddSign(string layer, Vector3 pos, string text, Color color, float max, float deg)
    {
        if (Text(layer, pos, text, color, SignFont, background: true, unitsPerPx: max / SignFont) is not { } t) return;
        var sign = new Sign(t, pos, deg, 0.8f, max) { Size = max };
        if (Viewers(layer).Select(sign.SizeFrom).DefaultIfEmpty(max).Min() is var size && size < max * 0.92f)
        {
            sign.Size = size;
            t.WorldUnitsPerPx = size / SignFont;
            Utilities.SetStateChanged(t, "CPointWorldText", "m_flWorldUnitsPerPx");
        }
        if (!_signs.TryGetValue(layer, out var list)) _signs[layer] = list = [];
        list.Add(sign);
    }

    public void Circle(string layer, Vector3 c, float radius, Color color, int segments = 20, float width = 1.5f)
    {
        var pts = new List<Vector3>(segments);
        for (int i = 0; i < segments; i++)
        {
            float a = i * MathF.Tau / segments;
            pts.Add(c + new Vector3(MathF.Cos(a) * radius, MathF.Sin(a) * radius, 2f));
        }
        Polyline(layer, pts, color, closed: true, width);
    }

    /// <summary>A small 3D cross, useful for points in mid-air (flash points, aim points).</summary>
    public void Cross(string layer, Vector3 c, float size, Color color, float width = 1.5f)
    {
        Line(layer, c - new Vector3(size, 0, 0), c + new Vector3(size, 0, 0), color, width);
        Line(layer, c - new Vector3(0, size, 0), c + new Vector3(0, size, 0), color, width);
        Line(layer, c - new Vector3(0, 0, size), c + new Vector3(0, 0, size), color, width);
    }

    public CPointWorldText? Text(string layer, Vector3 pos, string text, Color color, float size = 40f,
        bool facePlayer = true, float yaw = 0, bool background = false, float unitsPerPx = 0.25f)
    {
        var t = Utilities.CreateEntityByName<CPointWorldText>("point_worldtext");
        if (t is null) return null;
        t.MessageText = Fit(text);
        t.Enabled = true;
        t.FontSize = size;
        t.FontName = "Arial";
        t.Fullbright = true;
        t.Color = color;
        t.WorldUnitsPerPx = unitsPerPx; // text height in units ≈ size * unitsPerPx
        t.DepthOffset = 0f;
        t.DrawBackground = background;
        t.BackgroundBorderWidth = 2f;
        t.BackgroundBorderHeight = 1f;
        t.JustifyHorizontal = PointWorldTextJustifyHorizontal_t.POINT_WORLD_TEXT_JUSTIFY_HORIZONTAL_CENTER; // turns around its middle
        t.JustifyVertical = PointWorldTextJustifyVertical_t.POINT_WORLD_TEXT_JUSTIFY_VERTICAL_CENTER;
        t.ReorientMode = facePlayer
            ? PointWorldTextReorientMode_t.POINT_WORLD_TEXT_REORIENT_AROUND_UP
            : PointWorldTextReorientMode_t.POINT_WORLD_TEXT_REORIENT_NONE;
        // point_worldtext faces along +X of its angles; rotate so it faces back toward the viewer.
        t.Teleport(pos.ToVector(), new QAngle(0, yaw + 270f, 90f), new Vector(0, 0, 0));
        t.DispatchSpawn();
        Add(layer, t);
        return t;
    }

    /// <summary>point_worldtext holds at most 511 bytes: cut longer text at a line break.</summary>
    public static string Fit(string text, int maxBytes = 500)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(text) <= maxBytes) return text;
        int n = text.Length;
        while (n > 0 && System.Text.Encoding.UTF8.GetByteCount(text.AsSpan(0, n)) > maxBytes - 4) n--;
        int nl = text.LastIndexOf('\n', Math.Max(0, n - 1));
        return text[..(nl > n / 2 ? nl : n)] + "\n...";
    }

    /// <summary>Update a text entity's message in place.</summary>
    public static void SetText(CPointWorldText t, string text)
    {
        if (!t.IsValid) return;
        t.MessageText = Fit(text);
        Utilities.SetStateChanged(t, "CPointWorldText", "m_messageText");
    }
}
