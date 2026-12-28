using System.Text;

namespace UtilityFinder.UI;

/// <summary>A line that folds out: its items are listed indented under it while one of them is selected, otherwise only the line shows.</summary>
public sealed class MenuHead(string label)
{
    public string Label { get; } = label;
    public bool On { get; init; }
    /// <summary>Shown above the list while one of its items is selected.</summary>
    public IReadOnlyList<string> Icons { get; init; } = [];
}

public sealed class MenuItem(string label, Action? onSelect = null, string? help = null)
{
    /// <summary>Pictures shown above the list while this item is selected (see <see cref="Html.Pictures"/>).</summary>
    public IReadOnlyList<string> Icons { get; init; } = [];
    /// <summary>Switched on (results shown in the world): drawn in green.</summary>
    public bool On { get; init; }
    public string Label { get; } = label;
    public Action? OnSelect { get; } = onSelect;
    public string? Help { get; } = help;
    /// <summary>The line it folds out from (items of one line follow each other), or null for an ordinary item.</summary>
    public MenuHead? Under { get; init; }
}

/// <summary>One menu screen. Built by a function so labels always reflect the current state.</summary>
public sealed class MenuPage(string title, string help, List<MenuItem> items)
{
    public string Title { get; } = title;
    public string Help { get; } = help;
    public List<MenuItem> Items { get; } = items;
    /// <summary>The item selected when the page opens.</summary>
    public int Start { get; init; }
}

/// <summary>
/// The way the player took through the menu: Back goes to the page they really came from, with the same line selected.
/// It is kept while the menu is closed, so a step reopened after a ping still knows its way back.
/// </summary>
public sealed class MenuPath<T> where T : class
{
    private readonly List<(T Page, int Selected)> _steps = [];
    private List<(T Page, int Selected)> _left = [];

    public int Count => _steps.Count;
    public T? Top => _steps.Count > 0 ? _steps[^1].Page : null;
    public bool Any(Func<T, bool> test) => _steps.Any(s => test(s.Page));

    /// <param name="selected">The line selected on the page being left.</param>
    /// <param name="again">When the page is already on the way, go back to it there (the last step of a round).</param>
    public void Push(T page, int selected, bool again = false)
    {
        if (again && _steps.FindIndex(s => s.Page.Equals(page)) is >= 0 and var i) _steps.RemoveRange(i, _steps.Count - i);
        else if (_steps.Count > 0) _steps[^1] = (_steps[^1].Page, selected);
        _steps.Add((page, 0));
    }

    /// <summary>Leaves the page. Returns the line that was selected on the one before.</summary>
    public int Pop()
    {
        _steps.RemoveAt(_steps.Count - 1);
        return _steps.Count > 0 ? _steps[^1].Selected : 0;
    }

    /// <summary>The menu closes. Keep: the way is needed when a page on it opens again.</summary>
    public void Close(int selected, bool keep)
    {
        if (_steps.Count > 0) _steps[^1] = (_steps[^1].Page, selected);
        _left = keep ? [.. _steps] : [];
        _steps.Clear();
    }

    /// <summary>
    /// Opens a page from outside the menu, with the way the player took to it, or else behind the last one they were on.
    /// Returns the line selected there before (null: it wasn't on the way).
    /// </summary>
    public int? Open(T page, T root, Func<T, bool> allowed)
    {
        var way = (_steps.Count > 0 ? _steps : _left).Where(s => allowed(s.Page)).ToList();
        _left = [];
        _steps.Clear();
        int at = way.FindLastIndex(s => s.Page.Equals(page));
        int? selected = at >= 0 ? way[at].Selected : null;
        if (page.Equals(root)) { _steps.Add((page, 0)); return selected; }
        if (at >= 0) way.RemoveRange(at, way.Count - at);
        if (way.Count == 0 || !way[0].Page.Equals(root)) way.Insert(0, (root, 0));
        _steps.AddRange(way);
        _steps.Add((page, 0));
        return selected;
    }
}

public static class Html
{
    public static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    public static string Font(string text, string color, string size = "")
        => size.Length > 0
            ? $"<font class='fontSize-{size}' color='{color}'>{text}</font>"
            : $"<font color='{color}'>{text}</font>";

    /// <summary>Escapes text and makes the words between *stars* bold and yellow.</summary>
    public static string Rich(string s)
    {
        var parts = Esc(s).Split('*');
        var sb = new StringBuilder();
        for (int i = 0; i < parts.Length; i++)
            sb.Append(i % 2 == 1 && i < parts.Length - 1 ? $"<b>{Font(parts[i], "#FFD24D")}</b>" : i % 2 == 1 ? "*" + parts[i] : parts[i]);
        return sb.ToString();
    }

    /// <summary>Off: no pictures in the hint box (setting HintIcons).</summary>
    public static bool ShowPictures { get; set; } = true;

    /// <summary>Ends a row of pictures with an empty line: they reach below their own line and would touch the text.</summary>
    private static readonly string Space = "<br>" + Font("\u00A0", "#FFFFFF", "m") + "<br>";

    /// <summary>
    /// The same for the menu. Its small letters begin higher up in their line, so it takes a taller one: under pictures 36 px
    /// high, "s" (12 px letters) left the text 3 px inside them, "ml" (20 px) leaves 5 px between (screenshot of 2026-12-27; the box had 18 px to spare).
    /// </summary>
    private static readonly string MenuSpace = "<br>" + Font("\u00A0", "#FFFFFF", "ml") + "<br>";

    /// <summary>
    /// A row of pictures: the game's own, named by their path below panorama/images without the ending, or
    /// "uf:name=a,b": the plugin's own picture, and the game's pictures to show while the client doesn't load ours.
    /// </summary>
    /// <param name="own">Where this player's game gets our pictures (null: only the game's own).</param>
    public static string Pictures(IEnumerable<string> names, IconServer.Client? own = null)
    {
        if (!ShowPictures) return "";
        var tags = new List<string>();
        foreach (var n in names)
        {
            var parts = n.StartsWith("uf:") ? n[3..].Split('=') : ["", n];
            if (parts[0].Length > 0 && own is { Works: true } && own.Has(parts[0])) tags.Add($"<img src='{own.Url(parts[0])}'>");
            else tags.AddRange(parts[1].Split(',').Select(g => $"<img src='file://{{images}}/{g}.svg'>"));
        }
        return string.Join(' ', tags) + own?.ProbeTag();
    }

    /// <summary>
    /// Center-screen menu: title, a window of lines around the selection, key help. The game's box doesn't grow, so the
    /// window is measured in lines of the small letter size, lines that wrap counting twice: 6.5 of them, 5.5 under a row
    /// of pictures. A line that folds out is shown whole. The selected line is only a little larger, and only its name:
    /// what follows the first " · " stays small, so it doesn't wrap where the small line didn't. A line that is open stays
    /// small too (bright, with ▾); the choice selected under it is the larger one. ▲ and ▼ share the title
    /// and the key line instead of taking lines of their own.
    /// </summary>
    public static string RenderMenu(MenuPage page, int selected, int window = 6, IconServer.Client? icons = null)
    {
        var chosen = selected >= 0 && selected < page.Items.Count ? page.Items[selected] : null;
        string pictures = (chosen?.Icons is { Count: > 0 } own ? own : chosen?.Under?.Icons) is { Count: > 0 } names ? Pictures(names, icons) : "";
        // the lines to draw: what folds out of a line only while the selection is in there
        const string indent = "\u00A0\u00A0\u00A0\u00A0\u00A0";
        var lines = new List<(string html, float height)>();
        int at = 0, from = -1, to = -1;
        for (int i = 0; i < page.Items.Count; i++)
        {
            var item = page.Items[i];
            if (item.Under is { } head)
            {
                bool open = chosen?.Under == head;
                if (i == 0 || page.Items[i - 1].Under != head)
                {
                    if (open) from = lines.Count;
                    // open: bright, but small, so a long result line doesn't wrap; the choice under it is the larger one
                    lines.Add(Small((open ? "▾ " : "  ") + head.Label, open ? (head.On ? "#7CFC9A" : "#FFFFFF") : head.On ? "#5FC77A" : "#9AA4B2"));
                }
                if (!open) continue;
                if (i == selected) at = lines.Count;
                // the indent inside the line's own letter size: bare spaces get the box's large default size, and make the line as tall
                lines.Add(i == selected ? Selected(indent + "▸ ", item.Label, "#FFD24D") : Small(indent + "\u00A0\u00A0" + item.Label, "#9AA4B2"));
                to = lines.Count - 1;
                continue;
            }
            if (i == selected) at = lines.Count;
            lines.Add(i == selected ? Selected("▸ ", item.Label, item.On ? "#7CFC9A" : "#FFFFFF") : Small("  " + item.Label, item.On ? "#5FC77A" : "#9AA4B2"));
        }
        var heights = lines.Select(l => l.height).ToList();
        float room = window + 0.5f - (pictures.Length > 0 ? 1f : 0f);
        var (lo, hi) = Window(heights, at, from >= 0 ? from : at, to >= 0 ? to : at, room);
        // too much folds out of it: its choices scroll, the line itself always stays
        bool pinned = from >= 0 && lo > from;
        if (pinned)
        {
            var (a, b) = Window(heights.GetRange(from + 1, to - from), at - from - 1, 0, to - from - 1, room - heights[from]);
            (lo, hi) = (a + from + 1, b + from + 1);
        }

        var sb = new StringBuilder();
        sb.Append(Font("UtilityFinder", "#FFD24D", "m")).Append(' ').Append(Font("· " + Esc(page.Title), "#BBBBBB", "s"));
        if (lo > (pinned ? from + 1 : 0) || from > 0 && pinned) sb.Append(' ').Append(Font("▲", "#777777", "s"));
        sb.Append("<br>");
        if (pictures.Length > 0) sb.Append(pictures).Append(MenuSpace);
        if (pinned) sb.Append(lines[from].html).Append("<br>");
        for (int k = lo; k <= hi && k < lines.Count; k++) sb.Append(lines[k].html).Append("<br>");
        sb.Append(Font((hi < lines.Count - 1 ? "▼ " : "") + "W/S move · M1 select · M2 back · R close", "#6E7681", "s"));
        return sb.ToString();
    }

    /// <summary>
    /// One line up. Coming up into a line that folds out from below, the selection lands on its first choice (Show), the
    /// same one it lands on coming down.
    /// </summary>
    public static int Up(IReadOnlyList<MenuItem> items, int selected)
    {
        int n = items.Count;
        if (n == 0) return 0;
        int to = (selected - 1 + n) % n;
        if (items[to].Under is { } head && items[Math.Clamp(selected, 0, n - 1)].Under != head)
            while (to > 0 && items[to - 1].Under == head) to--;
        return to;
    }

    /// <summary>
    /// The lines to show: all of [from, to] (the open line and what folds out of it) if they fit, else as much of it around
    /// the selection as fits; then one more below and one more above in turn while there is room.
    /// </summary>
    public static (int lo, int hi) Window(IReadOnlyList<float> heights, int at, int from, int to, float room)
    {
        if (heights.Count == 0) return (0, -1);
        int lo = Math.Min(from, at), hi = Math.Max(to, at);
        float used = 0;
        for (int k = lo; k <= hi; k++) used += heights[k];
        while (used > room && lo < at) used -= heights[lo++];
        while (used > room && hi > at) used -= heights[hi--];
        for (bool grew = true; grew;)
        {
            grew = false;
            if (hi + 1 < heights.Count && used + heights[hi + 1] <= room) { used += heights[++hi]; grew = true; }
            if (lo > 0 && used + heights[lo - 1] <= room) { used += heights[--lo]; grew = true; }
        }
        return (lo, hi);
    }

    private static (string html, float height) Small(string label, string color)
        => (Font(Rich(label), color, "s"), Rows(label, 0.86f));

    /// <summary>The selected line: its name a little larger, what follows the first " · " small.</summary>
    private static (string html, float height) Selected(string mark, string label, string color)
    {
        int dot = label.IndexOf(" · ", StringComparison.Ordinal);
        var (name, rest) = dot < 0 ? (label, "") : (label[..dot], label[dot..]);
        var html = Font(mark + Rich(name), color, "sm") + (rest.Length > 0 ? Font(Rich(rest), "#C9D1D9", "s") : "");
        float rows = MathF.Max(1, MathF.Ceiling((Width(mark + name) + Width(rest) * 0.86f) / MenuWidth));
        return (html, rows * 1.12f);
    }

    /// <summary>
    /// Width of the box for text, in pixels at 1080p (letters measured at the "sm" size): a result line fits small and
    /// wraps a size larger (seen in the game, 2026-12-17).
    /// </summary>
    private const float MenuWidth = 290f;

    private static float Width(string text)
        => text.Replace("*", "").Sum(c => char.IsUpper(c) || c is '●' or '○' or '▸' or '▾' or '⚠' or 'm' or 'w' ? 8.8f : c == ' ' || c == '\u00A0' ? 3.4f : 6.2f);

    private static float Rows(string label, float scale) => MathF.Max(1, MathF.Ceiling(Width(label) * scale / MenuWidth));

    /// <summary>
    /// The game's box doesn't grow: under a row of pictures there is room for five lines of text (measured on screenshots),
    /// or four and the small line about the menu. Longer texts give up that line first, then the gap under the pictures.
    /// </summary>
    public static string RenderHint(string title, string body, IReadOnlyList<string>? icons = null, IconServer.Client? own = null)
    {
        int lines = icons is null ? 0 : HintLines(body);
        return Font(Rich(title), "#FFD24D", "m") + "<br>" + (icons is { Count: > 0 } && Pictures(icons, own) is { Length: > 0 } row ? row + (lines > 5 ? "<br>" : Space) : "")
           + Font(Rich(body).Replace("\n", "<br>"), "#E6EDF3", icons is null ? "s" : "sm")
           + (lines > 4 ? "" : "<br>" + Font("Hold E for the menu", "#6E7681", "s"));
    }

    /// <summary>How many lines a text takes in the hint box at the size used under pictures (bold capitals are wider).</summary>
    public static int HintLines(string body)
    {
        const float width = 240f, capital = 8.8f, small = 6.2f; // pixels at 1080p
        int lines = 0;
        foreach (var para in body.Replace("*", "").Split('\n'))
        {
            lines++;
            float x = 0;
            foreach (var word in para.Split(' '))
            {
                float w = word.Sum(c => char.IsUpper(c) ? capital : small);
                if (x > 0 && x + small + w > width) { lines++; x = 0; }
                x += (x > 0 ? small : 0) + w;
            }
        }
        return lines;
    }

    /// <summary>
    /// Wraps the menu's floating text so it stays below the top of the screen: long texts get longer, smaller lines.
    /// Returns the text and the part of the normal letter size it needs.
    /// </summary>
    public static (string text, float scale) FitPanel(string text, int maxLines = 6)
    {
        foreach (int width in new[] { 46, 54, 62, 72, 84 })
        {
            float scale = 46f / width;
            var t = Wrap(text, width);
            if (t.Count(c => c == '\n') + 1 <= maxLines / scale || width == 84) return (t, scale);
        }
        return (text, 1f); // not reached
    }

    /// <summary>Wrap text for the in-world explanation panel.</summary>
    public static string Wrap(string text, int width = 46)
    {
        var sb = new StringBuilder();
        foreach (var para in text.Split('\n'))
        {
            int col = 0;
            foreach (var word in para.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (col > 0 && col + word.Length + 1 > width) { sb.Append('\n'); col = 0; }
                else if (col > 0) { sb.Append(' '); col++; }
                sb.Append(word);
                col += word.Length;
            }
            sb.Append('\n');
        }
        return sb.ToString().TrimEnd('\n');
    }
}
