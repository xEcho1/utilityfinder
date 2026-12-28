using System.Drawing;
using System.Globalization;
using System.Numerics;
using System.Text;
using UtilityFinder.Model;
using UtilityFinder.Render;
using UtilityFinder.UI;
using UtilityFinder.Util;

namespace UtilityFinder.Export;

/// <summary>
/// One map guide (annotation file): what the plugin shows at a lineup, made of what the game's guides can draw. These are the game's own
/// three nodes of a grenade (where to stand, where to aim, where it lands) and texts, one for each step, tag and line.
///
/// How the game treats them (read from client.dll, 2026-12-18):
/// - a text is at Position + TextPositionOffset turned by Angles. It fades with the distance from Position, not from the text, and the
///   text of an aim node with the distance from its main node. So everything here has its Position on the spot, and only shows there.
/// - Desc hangs down from that point, Title stands on it (8 units higher for grenades). A letter is 0.05 units per FontSize.
/// - grenade nodes only show with that grenade in the hand, and within 50 units of one main node all others hide. Hiding a node hides all
///   that name it as their MasterNodeId. So the texts hang on the aim node: they go with the grenade, but not because the way of this lineup
///   passes the spot of another.
/// - the aim marker has a fixed size and is meant for 100 units in front of the eye, where the game's own guides have it.
/// - at most 300 nodes are loaded (30 in a match).
/// </summary>
public sealed class Guide(string map, Ray ray)
{
    public const int MaxNodes = 300;
    /// <summary>Units per FontSize; the sizes the game's own guides use for a heading and a text.</summary>
    public const float Px = 0.05f;
    private const int Big = 125, Normal = 75;
    /// <summary>How far from the eye the game's own guides have the aim marker.</summary>
    public const float AimDist = 100f;
    /// <summary>The steps start this far above the crosshair (units, at <see cref="AimDist"/>): the marker stays free.</summary>
    private const float Clear = 9f;
    private const float LetterWidth = 0.56f, LineHeight = 1.2f;
    private const int Columns = 44;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    /// <summary>The grenades' own nodes come first: where fewer are loaded (30 in a match), the lines go before a lineup does.</summary>
    private readonly List<string> _grenades = [], _lines = [];
    /// <summary>The node whose hiding hides the lines (the aim node of the lineup being written).</summary>
    private string? _master;
    public int Count => _grenades.Count + _lines.Count;

    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!-- kv3 encoding:text:version{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d} format:generic:version{7412167c-06e9-4698-aff2-e63eb59037e7} -->");
        sb.AppendLine("{");
        sb.AppendLine($"\tMapName = \"{map}\"");
        sb.AppendLine("\tScreenText = \n\t{\n\t}");
        int n = 0;
        foreach (var node in _grenades.Concat(_lines)) sb.AppendLine($"\tMapAnnotationNode{n++} = \n\t{{\n{node}\t}}");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <param name="after">Lineups still to come: each keeps room for its three grenade nodes, the lines are what is left out.</param>
    public void Add(SearchSetup setup, LineupResult r, int after)
    {
        if (Count + 3 > MaxNodes) return;
        var stand = (r.StepFrom ?? r.StepEnd).V3();
        var eye = stand + new Vector3(0, 0, r.AimEyeHeight); // the player aims before moving
        var dir = MathUtil.Forward(r.Pitch, r.Yaw);
        var (main, aim) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var grenade = $"GrenadeType = \"{GrenadeType(setup.Nade, setup.Side)}\""; // on each node: each looks for itself what is in the hand

        // where to stand: what it is from afar, gone when the player is there
        var name = $"{setup.Nade.Label()} {setup.Name}\n{LineupText.Name(r)}";
        var spot = Html.Wrap(Stand(r), Columns).TrimEnd();
        float half = MathF.Max(Width(name, Big), Width(spot, Normal)) / 2, high = Height(name, Big) + Height(spot, Normal) + 8f;
        var (at, room) = Ground.Place(ray, stand + new Vector3(0, 0, 60f + high / 2), half, high);
        float fit = Math.Clamp(room / half, 0.4f, 1f);
        var line = at + new Vector3(0, 0, (Height(spot, Normal) - Height(name, Big) - 8f) / 2 * fit); // between the two texts
        Node("grenade", "main", main, null, stand, 0, r.Yaw, Local(line - stand, 0, r.Yaw), true, null, GrenadeColor(setup.Nade),
            (name, (int)(Big * fit), 600f, 40f, true), (spot, (int)(Normal * fit), 300f, 40f, true),
            $"StreakLimitGuidesOn = 2\n\t\tStreakLimitGuidesOff = 2\n\t\tJumpThrow = {(r.Tech.Jumps() ? "true" : "false")}\n\t\t{grenade}");

        // where to aim, with all the steps over it
        var steps = Draw.Fit(Steps(r));
        float wall = ray(eye, dir, 3000f) ?? 3000f, marker = MathF.Min(AimDist, wall * 0.95f - 1f);
        var (textDist, side, up) = PlaceSteps(eye, r.Pitch, r.Yaw, Width(steps, Normal), Height(steps, Normal));
        float scale = textDist / AimDist;
        Node("grenade", "aim_target", aim, main, eye + dir * marker, r.Pitch, r.Yaw,
            new Vector3(textDist - marker, side * scale, up * scale), false, null, null,
            ("", Normal, 40f, -1f, false), (steps, Math.Max(8, (int)(Normal * scale)), 40f, -1f, true), grenade);
        Node("grenade", "destination", Guid.NewGuid().ToString(), main, r.Detonation.V3(), r.Pitch, r.Yaw, default, false, null, null,
            ("", Normal, 0f, -1f, false), ("", Normal, 0f, -1f, false), $"DistanceThreshold = 80.0\n\t\t{grenade}");

        int before = _lines.Count;
        _master = aim;
        Extras(r, stand, eye, dir);
        if (Count + 3 * after > MaxNodes) _lines.RemoveRange(before, _lines.Count - before);
    }

    /// <summary>The steps as the plugin's sign at the spot has them, one a line.</summary>
    public static string Steps(LineupResult r)
    {
        var all = new List<string> { Stand(r), "AIM: " + (r.RefType is null ? "middle of the marker (nothing to aim at)" : LineupText.Aim(r)) };
        all.AddRange(LineupText.Plain(LineupText.Steps(r)).Split(" → ").Select(s => "→ " + s));
        return string.Join("\n", all.Select(s => Html.Wrap(s, Columns).TrimEnd()));
    }

    private static string Stand(LineupResult r) => "STAND: " + (LineupText.Spot(r) is var s && s.StartsWith("stand ") ? s["stand ".Length..] : s);

    /// <summary>The lines and tags the plugin draws: the exact aim point on the wall, the way on the floor, where to stop and to throw.</summary>
    private void Extras(LineupResult r, Vector3 stand, Vector3 eye, Vector3 dir)
    {
        float seen = 120f + Vector3.Distance(stand, r.Feet.V3());
        Vector3 turn = r.StepEnd.V3(), jump = r.RunStart is null ? turn : r.ReleaseDist is { } rd ? turn + MathUtil.Forward(0, r.Yaw) * rd : r.Feet.V3();
        jump.Z = turn.Z;

        // the point itself: the marker in front of the eye is only right for who stands exactly right
        var aim = r.RefPoint?.V3() ?? Exporter.AimPoint(eye, r.Pitch, r.Yaw, (f, d, m) => ray(f, d, m));
        float far = Vector3.Distance(eye, aim);
        if (far > AimDist * 1.3f)
        {
            var right = Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitZ)); var over = Vector3.Cross(right, dir);
            float Deg(float d) => far * MathF.Tan(d * MathUtil.Deg);
            foreach (var d in new[] { right, -right, over, -over }) Bar(stand, aim + d * Deg(0.35f), aim + d * Deg(0.9f), eye, Draw.AimSoft, far * 0.0025f, seen, edge: false);
        }
        if (r.FloorLineA is { } fa && r.FloorLineB is { } fb)
            Bar(stand, fa.V3() + new Vector3(0, 0, 1f), fb.V3() + new Vector3(0, 0, 1f), eye, Draw.AimSoft, 0.6f, seen, edge: false);

        if (r.StepFrom is not null)
        {
            var b = r.StepEnd.V3();
            Way(stand, stand, b, Draw.Stop, seen, $"STOP here, {MathF.Abs(r.StepLeft):0} u {(r.StepLeft > 0 ? "left" : "right")}");
            if (r.StepPoint is { } sp)
                Cue(stand, b + new Vector3(0, 0, r.AimEyeHeight), sp.V3(), r.StepLineA?.V3(), r.StepLineB?.V3(), "1: STOP", Draw.Stop, MathF.Sign(r.StepLeft), seen);
        }
        if (r.RunStart is null) return;
        var start = r.StepEnd.V3();
        Way(stand, start, jump, Draw.Path, seen, $"{(r.Tech.Jumps() ? "JUMPTHROW" : "THROW")} here, {Vector3.Distance(start, jump):0} u in");
        if (r.ReleasePoint is { } rp)
            Cue(stand, jump + new Vector3(0, 0, 64f), rp.V3(), r.ReleaseLineA?.V3(), r.ReleaseLineB?.V3(), LineupText.ThrowTag(r), Draw.Path, r.StepLeft > 0 ? -1 : 1, seen);
    }

    /// <summary>A line on the floor, a bar across its end and what to do there.</summary>
    private void Way(Vector3 spot, Vector3 a, Vector3 b, Color color, float seen, string say)
    {
        var up = new Vector3(0, 0, 64f);
        var pts = Ground.Follow(ray, a, b);
        for (int i = 0; i + 1 < pts.Count; i++) Bar(spot, pts[i], pts[i + 1], (a + b) / 2 + up, color, 0.8f, seen, edge: false);
        var along = new Vector3(b.X - a.X, b.Y - a.Y, 0);
        if (along.Length() < 0.1f) return;
        var end = pts[^1];
        var across = Vector3.Normalize(new Vector3(-along.Y, along.X, 0)) * 12f;
        Bar(spot, end - across, end + across, end + up, color, 1.4f, seen, edge: true);
        Sign(spot, b + new Vector3(0, 0, 12f), say, color, Normal, seen);
    }

    /// <summary>An edge the crosshair crosses on the move, as seen from where that happens, and what to do then.</summary>
    private void Cue(Vector3 spot, Vector3 eye, Vector3 at, Vector3? lineA, Vector3? lineB, string say, Color color, float side, float seen)
    {
        float dist = Vector3.Distance(eye, at), width = MathF.Max(0.5f, dist * 0.0036f);
        Vector3 Pull(Vector3 q) => q + Vector3.Normalize(eye - q) * Math.Clamp(dist * 0.008f, 1.5f, 4f);
        if (lineA is { } la && lineB is { } lb) Bar(spot, Pull(la), Pull(lb), eye, color, width, seen, edge: true);
        else
        {
            var view = Vector3.Normalize(at - eye);
            var right = Vector3.Normalize(Vector3.Cross(view, Vector3.UnitZ)) * (dist * 0.012f); var up = Vector3.Cross(right, view);
            foreach (var half in new[] { right, up }) Bar(spot, Pull(at - half), Pull(at + half), eye, color, width, seen, edge: true);
        }
        var (pos, _) = Ground.Beside(ray, eye, at, side, say.Length);
        // the game's own guides have no letters over 125: nearer instead of larger. It is beside the line from where that counts.
        var to = pos - eye;
        float near = MathF.Min(to.Length(), 200f);
        pos = eye + Vector3.Normalize(to) * near;
        int size = Math.Max(10, (int)(near * MathF.Tan(Ground.TagDeg * MathUtil.Deg) / Px));
        Text(spot, pos + new Vector3(0, 0, Height(say, size)), true, null, color, say, size, seen, true);
    }

    /// <summary>A short text that turns to the player, with its middle here or where it has room.</summary>
    private void Sign(Vector3 spot, Vector3 at, string say, Color color, int size, float seen)
    {
        float half = Width(say, size) / 2, high = Height(say, size);
        var (to, room) = Ground.Place(ray, at, half, high);
        float fit = Math.Clamp(room / half, 0.4f, 1f);
        Text(spot, to + new Vector3(0, 0, high * fit / 2), true, null, color, say, (int)(size * fit), seen, true);
    }

    /// <summary>A line made of full blocks, like <see cref="Draw.Bar"/>: the guides' own lines shine and turn white on bright walls.</summary>
    private void Bar(Vector3 spot, Vector3 a, Vector3 b, Vector3 eye, Color color, float width, float seen, bool edge)
    {
        var mid = (a + b) / 2;
        float len = Vector3.Distance(a, b);
        if (len < 0.3f) return;
        if (edge) One(mid + Vector3.Normalize(mid - eye) * MathF.Max(0.3f, width * 0.3f), len + width * 0.9f, width * 1.9f, Color.Black);
        One(mid, len, width, color);

        void One(Vector3 at, float length, float high, Color c)
        {
            var (blocks, size) = Blocks(length, high);
            var angles = Draw.Along(b - a, eye - mid);
            // it hangs down from its point: half its height up puts the middle on the line
            var up = TextUp(angles) * (size * Px * Draw.BlockHeight / 2);
            Text(spot, at + up, false, Override(angles), c, new string('\u2588', blocks), size, seen, false);
        }
    }

    /// <summary>How many blocks of which FontSize (whole numbers) make a bar of this length and about this width.</summary>
    public static (int blocks, int size) Blocks(float length, float width)
    {
        int least = (int)MathF.Ceiling(length / (160 * Draw.BlockWidth * Px)); // a text holds no more
        int size = Math.Max(least, (int)MathF.Round(width / Draw.BlockHeight / Px));
        // sizes at which a block is (almost) a whole number of pixels wide: the length is right even if the game rounds it
        foreach (int s in (ReadOnlySpan<int>)[7, 10, 14, 17, 24, 31, 34, 41, 48]) if (s >= size) { size = s; break; }
        return (Math.Clamp((int)MathF.Round(length / (size * Px * Draw.BlockWidth)), 1, 160), size);
    }

    /// <summary>The TextAngleOverride that turns a text like these angles of a point_worldtext: the game makes (180 - roll, yaw + 90, -pitch - 90) of it.</summary>
    public static Vector3 Override((float pitch, float yaw, float roll) t) => new(90f - t.roll, t.yaw + 90f, t.pitch);

    /// <summary>Up in a text with these angles.</summary>
    public static Vector3 TextUp((float pitch, float yaw, float roll) t)
    {
        var (sp, cp) = MathF.SinCos(t.pitch * MathUtil.Deg); var (sy, cy) = MathF.SinCos(t.yaw * MathUtil.Deg); var (sr, cr) = MathF.SinCos(t.roll * MathUtil.Deg);
        return new(sr * sp * cy - cr * sy, sr * sp * sy + cr * cy, sr * cp); // the left of the angles
    }

    /// <summary>
    /// Where the steps have room: over the crosshair, else beside it, as far out as the walls let them, 100 units at most.
    /// Returns that distance along the view, and where they hang from at 100 units: to the left and up from the crosshair.
    /// </summary>
    public (float dist, float side, float up) PlaceSteps(Vector3 eye, float pitch, float yaw, float width, float height)
    {
        var fwd = MathUtil.Forward(pitch, yaw); var left = MathUtil.Forward(0, yaw + 90f); var up = Vector3.Cross(fwd, left);
        (float dist, float side, float up) best = default;
        foreach (var (side, top) in new[] { (0f, Clear + height), (width / 2 + Clear, height / 2), (-width / 2 - Clear, height / 2) })
        {
            float free = AimDist;
            for (int i = -2; i <= 2; i++)
                for (int k = 0; k <= 3; k++)
                {
                    var to = fwd * AimDist + left * (side + i * width / 4) + up * (top - k * height / 3);
                    float len = to.Length();
                    if (ray(eye, to / len, len) is { } hit) free = MathF.Min(free, (hit - 1.5f) / len * AimDist);
                }
            if (free > best.dist * 1.25f) best = (MathF.Max(12f, free), side, top);
        }
        return best;
    }

    private static int Cols(string s) => Math.Max(1, s.Split('\n').Max(l => l.Length));
    public static float Width(string s, int size) => Cols(s) * LetterWidth * size * Px;
    public static float Height(string s, int size) => s.Split('\n').Length * LineHeight * size * Px;

    /// <summary>A direction in the axes of a node with these angles: forward, left, up.</summary>
    private static Vector3 Local(Vector3 v, float pitch, float yaw)
    {
        var fwd = MathUtil.Forward(pitch, yaw); var left = MathUtil.Forward(0, yaw + 90f);
        return new(Vector3.Dot(v, fwd), Vector3.Dot(v, left), Vector3.Dot(v, Vector3.Cross(fwd, left)));
    }

    private void Text(Vector3 spot, Vector3 at, bool facePlayer, Vector3? angles, Color color, string text, int size, float seen, bool background)
        => Node("text", "main", Guid.NewGuid().ToString(), _master, spot, 0, 0, at - spot, facePlayer, angles, $"[ {color.R}, {color.G}, {color.B} ]",
            ("", size, seen, -1f, false), (text, size, seen, -1f, background));

    private void Node(string type, string subType, string id, string? master, Vector3 pos, float pitch, float yaw, Vector3 offset, bool facePlayer, Vector3? angles, string? color,
        (string text, int size, float fadeIn, float fadeOut, bool background) title, (string text, int size, float fadeIn, float fadeOut, bool background) desc, string more = "")
    {
        static string F(float v) => v.ToString("0.0#####", Inv);
        static string V(Vector3 v) => $"[ {F(v.X)}, {F(v.Y)}, {F(v.Z)} ]";
        var sb = new StringBuilder();
        void L(string s) => sb.Append("\t\t").Append(s).Append('\n');
        L("Enabled = true");
        L($"Type = \"{type}\"");
        L($"Id = \"{id}\"");
        L($"SubType = \"{subType}\"");
        L($"Position = {V(pos)}");
        L($"Angles = {V(new(pitch, yaw, 0))}");
        L($"VisiblePfx = {(type == "text" ? "false" : "true")}");
        L($"TextPositionOffset = {V(offset)}");
        L($"TextFacePlayer = {(facePlayer ? "true" : "false")}");
        if (angles is { } o) L($"TextAngleOverride = {V(o)}");
        L("TextHorizontalAlign = \"center\"");
        L("RevealOnSuccess = false");
        if (color is not null) L($"Color = {color}");
        foreach (var (key, t) in new[] { ("Title", title), ("Desc", desc) })
        {
            L($"{key} = \n\t\t{{");
            L($"\tText = \"{Escape(t.text)}\"");
            L($"\tFontSize = {t.size}");
            L($"\tFadeInDist = {F(t.fadeIn)}");
            L($"\tFadeOutDist = {F(t.fadeOut)}");
            L($"\tShowBackground = {(t.background ? "true" : "false")}");
            L("}");
        }
        if (master is not null) L($"MasterNodeId = \"{master}\"");
        if (more.Length > 0) L(more);
        (type == "grenade" ? _grenades : _lines).Add(sb.ToString());
    }

    /// <summary>A # at the start would be the name of a translated text.</summary>
    private static string Escape(string s) => s.Replace('\\', '/').Replace('"', '\'').Replace("\r", "").Replace("\n", "\\n").TrimStart('#');

    private static string GrenadeType(NadeType n, Side side) => n switch
    {
        NadeType.Smoke => "smoke",
        NadeType.Flash => "flash",
        NadeType.HE => "he",
        _ => side == Side.CT ? "incendiary" : "molotov",
    };

    private static string GrenadeColor(NadeType n) => n switch
    {
        NadeType.Smoke => "[ 255, 239, 111 ]",
        NadeType.Flash => "[ 255, 255, 255 ]",
        NadeType.HE => "[ 255, 120, 90 ]",
        _ => "[ 151, 201, 250 ]",
    };
}
