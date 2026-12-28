using System.Globalization;

namespace RetroMania.Core.Themes;

/// <summary>The five panes of the main window. The game list is never docked: it fills what the others leave.</summary>
public enum PaneId
{
    Navigation,
    Featured,
    Games,
    Info,
    TitleBar,
}

/// <summary>The window edge a pane is docked to.</summary>
public enum PaneEdge
{
    Left,
    Right,
    Top,
    Bottom,
}

/// <summary>
/// One docked pane. The layout is an ordered list of these: a pane earlier in the list takes the whole of its
/// edge, later ones fit in the space that is left, and the game list fills the remainder.
/// </summary>
public sealed class PaneDock
{
    public PaneId Pane { get; set; }
    public PaneEdge Edge { get; set; }

    /// <summary>Width (docked left or right) or height (top or bottom) in pixels; 0 means the pane's natural size.</summary>
    public double Size { get; set; }

    public bool Visible { get; set; } = true;

    /// <summary>True when the pane runs along the top or bottom, so its contents are laid out in a row.</summary>
    public bool IsHorizontal => Edge is PaneEdge.Top or PaneEdge.Bottom;

    public PaneDock Clone() => (PaneDock)MemberwiseClone();
}

/// <summary>
/// Where one pane sits in a freely placed layout: a rectangle on a grid of <see cref="Columns"/> by
/// <see cref="Rows"/> cells laid over the window (above the status line), so the layout scales with the window.
/// Half cells are allowed. Panes are drawn in the order they are listed.
/// </summary>
public sealed class PaneRect
{
    public const double Columns = 48;
    public const double Rows = 27;

    public PaneId Pane { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }
    public bool Visible { get; set; } = true;

    public double Right => X + W;
    public double Bottom => Y + H;

    /// <summary>True when the pane is wider than it is tall on a 16:9 window, so its contents run in a row.</summary>
    public bool IsHorizontal => W / Columns * 16 > H / Rows * 9;

    public bool Overlaps(PaneRect other) =>
        X < other.Right - 0.01 && other.X < Right - 0.01 && Y < other.Bottom - 0.01 && other.Y < Bottom - 0.01;

    public PaneRect Clone() => (PaneRect)MemberwiseClone();

    /// <summary>
    /// The side of the window the pane lies along, or null when it touches none. A pane in a corner belongs
    /// to the side it covers more of: a tall pane in the top left corner is on the left, a wide one on the top.
    /// </summary>
    public PaneEdge? EdgeTouched()
    {
        (PaneEdge Edge, double Share)[] sides =
        [
            (PaneEdge.Left, X <= 0.01 ? H / Rows : 0), (PaneEdge.Right, Right >= Columns - 0.01 ? H / Rows : 0),
            (PaneEdge.Top, Y <= 0.01 ? W / Columns : 0), (PaneEdge.Bottom, Bottom >= Rows - 0.01 ? W / Columns : 0),
        ];
        var best = sides.MaxBy(s => s.Share);
        return best.Share > 0 ? best.Edge : null;
    }

    /// <summary>True when this pane's sides lie within the other's, left to right.</summary>
    public bool WithinColumnsOf(PaneRect other) => X >= other.X - 0.01 && Right <= other.Right + 0.01;

    /// <summary>The smallest a pane may be, in cells.</summary>
    public static (double W, double H) Smallest(PaneId pane) => pane switch
    {
        PaneId.Navigation => (7, 2),
        PaneId.Featured => (10, 7),
        PaneId.Games => (14, 8),
        PaneId.Info => (8, 5),
        _ => (16, 3), // the title bar: room for the menu and the page's name
    };
}

/// <summary>
/// The colours of a theme: five that the user picks, from which every other shade is worked out, and any
/// single shade set by hand (keyed by its name in <see cref="ThemePalette.Keys"/>).
/// </summary>
public sealed class ThemeColours
{
    public string Background { get; set; } = "#0B0B14";
    public string Panel { get; set; } = "#13132A";
    public string Text { get; set; } = "#ECECF7";
    public string Accent { get; set; } = "#FF3EA5";
    public string Accent2 { get; set; } = "#22E4F2";
    public Dictionary<string, string> Overrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Puts right anything that isn't a colour, and drops shades that don't exist.</summary>
    public ThemeColours Normalise()
    {
        var defaults = new ThemeColours();
        Background = ThemePalette.Valid(Background) ?? defaults.Background;
        Panel = ThemePalette.Valid(Panel) ?? defaults.Panel;
        Text = ThemePalette.Valid(Text) ?? defaults.Text;
        Accent = ThemePalette.Valid(Accent) ?? defaults.Accent;
        Accent2 = ThemePalette.Valid(Accent2) ?? defaults.Accent2;
        Overrides = (Overrides ?? [])
            .Where(o => ThemePalette.Keys.Contains(o.Key, StringComparer.OrdinalIgnoreCase) && ThemePalette.Valid(o.Value) is not null)
            .ToDictionary(o => ThemePalette.Keys.First(k => k.Equals(o.Key, StringComparison.OrdinalIgnoreCase)), o => ThemePalette.Valid(o.Value)!,
                StringComparer.OrdinalIgnoreCase);
        return this;
    }

    public ThemeColours Clone() => new()
    {
        Background = Background,
        Panel = Panel,
        Text = Text,
        Accent = Accent,
        Accent2 = Accent2,
        Overrides = new Dictionary<string, string>(Overrides, StringComparer.OrdinalIgnoreCase),
    };
}

/// <summary>A theme's fonts, by the names in <see cref="ThemeFonts.Choices"/>, and the text size.</summary>
public sealed class ThemeFonts
{
    /// <summary>Fonts a theme may use: the two shipped with the app, then ones every Windows PC has.</summary>
    public static IReadOnlyList<string> Choices { get; } =
    [
        "Chakra Petch", "Inter", "Segoe UI", "Bahnschrift", "Trebuchet MS", "Verdana", "Georgia", "Consolas",
    ];

    public const string DefaultDisplay = "Chakra Petch";
    public const string DefaultBody = "Inter";

    public string Display { get; set; } = DefaultDisplay;
    public string Body { get; set; } = DefaultBody;

    /// <summary>Text size as a multiple of the normal size, between 0.85 and 1.3.</summary>
    public double Scale { get; set; } = 1;

    public ThemeFonts Normalise()
    {
        Display = Pick(Display, DefaultDisplay);
        Body = Pick(Body, DefaultBody);
        Scale = double.IsFinite(Scale) ? Math.Clamp(Scale, 0.85, 1.3) : 1;
        return this;
    }

    public ThemeFonts Clone() => new() { Display = Display, Body = Body, Scale = Scale };

    private static string Pick(string? name, string fallback) =>
        Choices.FirstOrDefault(c => c.Equals((name ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) ?? fallback;
}

/// <summary>The parts of the Big Screen view that a theme can place.</summary>
public enum BigPaneId
{
    /// <summary>The selected game: its artwork or video, name, description and buttons.</summary>
    Game,

    /// <summary>The logo, the tabs and the controller's status.</summary>
    Tabs,

    /// <summary>The rows of covers.</summary>
    Shelves,

    /// <summary>The button hints and messages.</summary>
    Hints,
}

/// <summary>
/// Where one part of Big Screen sits: a rectangle on the same grid as the main window's panes, laid over the
/// whole screen. Big Screen is drawn at 1600 by 900 and scaled to the screen, so a cell is a third of a hundred
/// pixels each way. Parts are drawn in the order listed and may lie over each other, as the tabs lie over the artwork.
/// </summary>
public sealed class BigPaneRect
{
    public BigPaneId Pane { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }
    public bool Visible { get; set; } = true;

    public BigPaneRect Clone() => (BigPaneRect)MemberwiseClone();

    /// <summary>The smallest a part may be, in cells.</summary>
    public static (double W, double H) Smallest(BigPaneId pane) => pane switch
    {
        BigPaneId.Game => (24, 10),
        BigPaneId.Tabs => (24, 1.5),
        BigPaneId.Shelves => (16, 9.5),
        _ => (24, 1.5),
    };
}

/// <summary>
/// A theme's Big Screen section. Each part is optional: without colours or fonts Big Screen uses the theme's
/// own, and without rectangles it keeps the layout it has always had.
/// </summary>
public sealed class BigScreenTheme
{
    public ThemeColours? Colours { get; set; }
    public ThemeFonts? Fonts { get; set; }
    public List<BigPaneRect>? Panes { get; set; }

    /// <summary>The layout Big Screen has always had, as rectangles: where a changed layout starts from.</summary>
    public static List<BigPaneRect> DefaultPanes() =>
    [
        new() { Pane = BigPaneId.Game, X = 0, Y = 0, W = 48, H = 17 },
        new() { Pane = BigPaneId.Shelves, X = 0, Y = 15.5, W = 48, H = 10 },
        new() { Pane = BigPaneId.Tabs, X = 0, Y = 0.5, W = 48, H = 2 },
        new() { Pane = BigPaneId.Hints, X = 0, Y = 25.5, W = 48, H = 1.5 },
    ];

    public BigScreenTheme Normalise()
    {
        Colours?.Normalise();
        Fonts?.Normalise();
        if (Panes is null)
            return this;
        var panes = new List<BigPaneRect>();
        foreach (var rect in Panes)
        {
            if (rect is null || !Enum.IsDefined(rect.Pane) || panes.Any(r => r.Pane == rect.Pane)
                || !double.IsFinite(rect.X) || !double.IsFinite(rect.Y) || !double.IsFinite(rect.W) || !double.IsFinite(rect.H))
                continue;
            panes.Add(rect);
        }
        foreach (var rect in DefaultPanes())
        {
            if (panes.All(r => r.Pane != rect.Pane))
                panes.Add(rect);
        }
        foreach (var rect in panes)
        {
            static double Half(double v) => Math.Round(v * 2) / 2;
            var (minW, minH) = BigPaneRect.Smallest(rect.Pane);
            rect.W = Math.Clamp(Half(rect.W), minW, PaneRect.Columns);
            rect.H = Math.Clamp(Half(rect.H), minH, PaneRect.Rows);
            rect.X = Math.Clamp(Half(rect.X), 0, PaneRect.Columns - rect.W);
            rect.Y = Math.Clamp(Half(rect.Y), 0, PaneRect.Rows - rect.H);
            // Without the covers there is nothing to pick a game from.
            if (rect.Pane == BigPaneId.Shelves)
                rect.Visible = true;
        }
        Panes = panes;
        return this;
    }

    public BigScreenTheme Clone() => new()
    {
        Colours = Colours?.Clone(),
        Fonts = Fonts?.Clone(),
        Panes = Panes?.Select(r => r.Clone()).ToList(),
    };
}

/// <summary>
/// A theme: colours, fonts, where each pane sits, and each pane's options. Data only, never code, so a theme
/// made by someone else is safe to load. Kept as theme.json in the theme's folder beside any pictures it uses.
/// </summary>
public sealed class Theme
{
    /// <summary>The version of the file format this app writes. Older files are read; missing values take the default.</summary>
    public const int CurrentFormat = 1;

    public const string DefaultId = "neon-arcade";

    public int Format { get; set; } = CurrentFormat;

    /// <summary>The theme's folder name (or a built-in theme's fixed id). Not stored in the file.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Id { get; set; } = "";

    /// <summary>True for a theme that ships with the app. It can be copied but not changed or deleted.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool BuiltIn { get; set; }

    /// <summary>The tab of the themes list this theme is shown on: Original, or Theme Mania. Not stored in the file.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Group { get; set; } = ThemeManiaThemes.OriginalGroup;

    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public ThemeColours Colours { get; set; } = new();
    public ThemeFonts Fonts { get; set; } = new();
    public List<PaneDock> Layout { get; set; } = DefaultLayout();

    /// <summary>
    /// The free layout: a rectangle for each of the five panes, placed anywhere in the window. When this is
    /// set it is used in place of <see cref="Layout"/>, which keeps each pane against an edge at a fixed size.
    /// </summary>
    public List<PaneRect>? Placed { get; set; }

    /// <summary>
    /// How Big Screen looks under this theme, where that differs from the desktop view: its own colours, its
    /// own fonts, and where its parts sit. Without it Big Screen follows the theme's colours and fonts and keeps
    /// its usual layout.
    /// </summary>
    public BigScreenTheme? BigScreen { get; set; }

    /// <summary>Each pane's options, such as the picture the featured pane shows: pane, then option name, then value.</summary>
    public Dictionary<PaneId, Dictionary<string, string>> Panes { get; set; } = [];

    /// <summary>A picture drawn behind the panes: a file name inside the theme's folder, or empty.</summary>
    public string BackgroundImage { get; set; } = "";

    /// <summary>The layout Retro Mania has always had: navigation down the left, the menu bar across the top of the rest, the featured game above the list, info on the right.</summary>
    public static List<PaneDock> DefaultLayout() =>
    [
        new() { Pane = PaneId.Navigation, Edge = PaneEdge.Left, Size = 248 },
        new() { Pane = PaneId.TitleBar, Edge = PaneEdge.Top },
        new() { Pane = PaneId.Featured, Edge = PaneEdge.Top, Size = 300 },
        new() { Pane = PaneId.Info, Edge = PaneEdge.Right, Size = 320 },
    ];

    /// <summary>Option names, and the values each can take. The first value is what a theme without the option gets.</summary>
    public const string PictureOption = "picture";      // on the featured pane: auto, screenshot, box
    public const string SavesOption = "saves";          // on the featured pane: show, hide

    /// <summary>What each pane is called on screen.</summary>
    public static string NameOf(PaneId pane) => pane switch
    {
        PaneId.Navigation => "Navigation",
        PaneId.Featured => "Featured game",
        PaneId.Games => "Games list",
        PaneId.Info => "Machine info",
        _ => "Menu bar",
    };

    public static string NameOf(BigPaneId pane) => pane switch
    {
        BigPaneId.Game => "Selected game",
        BigPaneId.Tabs => "Tabs",
        BigPaneId.Shelves => "Shelves of covers",
        _ => "Button hints",
    };

    /// <summary>
    /// The panes a theme can't do without on its canvas: the games, and the menu that opens Settings. The
    /// navigation is not on the canvas: it is always down the left of the window, outside what a theme lays out.
    /// </summary>
    public static bool IsRequired(PaneId pane) => pane is PaneId.Games or PaneId.TitleBar;

    /// <summary>A new theme with nothing on its canvas yet: every pane waits to be placed, at the spot it has in the classic layout.</summary>
    public static Theme Blank(string name)
    {
        var theme = new Theme { Name = name, Placed = DefaultPlacement() };
        foreach (var rect in theme.Placed)
            rect.Visible = false;
        return theme;
    }

    /// <summary>
    /// What stops a freely laid out theme from being saved, in words fit to show: a pane it can't do without
    /// that hasn't been placed, or panes lying over each other. Empty when the theme is fine.
    /// </summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (Placed is null)
            return problems;
        var missing = Placed.Where(r => !r.Visible && IsRequired(r.Pane)).Select(r => NameOf(r.Pane)).ToList();
        if (missing.Count > 0)
            problems.Add("Still to be placed: " + string.Join(", ", missing) + ".");
        foreach (var (a, b) in Overlaps())
            problems.Add($"{NameOf(a)} and {NameOf(b)} lie over each other.");
        return problems;
    }

    /// <summary>The side of the window a pane is on, or null: the edge it is docked to, or the side its rectangle lies along.</summary>
    public PaneEdge? EdgeOf(PaneId pane)
    {
        if (pane == PaneId.Games)
            return null;
        if (pane == PaneId.Navigation)
            return PaneEdge.Left;
        if (Placed is null)
            return Layout.FirstOrDefault(d => d.Pane == pane) is { Visible: true } dock ? dock.Edge : null;
        return Rect(pane) is { Visible: true } rect ? EdgeIn(Placed, rect) : null;
    }

    /// <summary>
    /// The side of the window a placed pane counts as lying along, or null. A pane counts when it touches the
    /// side and lies along it (it is at least as long that way as it is deep, or covers half the side). The
    /// menu bar is part of the window's frame, so a wide pane straight under a menu bar at the top counts as
    /// at the top too, and likewise at the bottom.
    /// </summary>
    public static PaneEdge? EdgeIn(IEnumerable<PaneRect> placed, PaneRect rect)
    {
        if (rect.EdgeTouched() is { } edge)
        {
            var sideways = edge is PaneEdge.Left or PaneEdge.Right;
            var along = sideways ? rect.H : rect.W;
            var deep = sideways ? rect.W : rect.H;
            if (along >= deep || along >= (sideways ? PaneRect.Rows : PaneRect.Columns) / 2.0)
                return edge;
        }
        if (rect.Pane == PaneId.TitleBar || rect.W < rect.H)
            return null;
        foreach (var bar in placed.Where(p => p is { Pane: PaneId.TitleBar, Visible: true }))
        {
            if (!rect.WithinColumnsOf(bar))
                continue;
            if (bar.Y <= 0.01 && Math.Abs(rect.Y - bar.Bottom) < 0.01)
                return PaneEdge.Top;
            if (bar.Bottom >= PaneRect.Rows - 0.01 && Math.Abs(rect.Bottom - bar.Y) < 0.01)
                return PaneEdge.Bottom;
        }
        return null;
    }

    /// <summary>
    /// The rectangles of the panes that stay on screen when some are away (hidden by the theme, or unpinned
    /// and slid off). The space an absent pane leaves is given to its neighbours, so no hole is left: first to
    /// the panes on the side facing into the window, when they line up with it exactly; failing that to
    /// whichever side has neighbours that fit.
    /// </summary>
    public static List<PaneRect> Reflow(IEnumerable<PaneRect> placed, Func<PaneRect, bool> away)
    {
        var all = placed.Select(r => r.Clone()).ToList();
        var stay = all.Where(r => r.Visible && !away(r)).ToList();
        const double eps = 0.01;
        // Nothing to hand out when other panes already use the space, as when a hidden pane was never moved aside.
        var gones = all.Where(r => r.Visible && away(r) || !r.Visible).Where(r => r.W > eps && r.H > eps)
            .Where(g => !stay.Any(p => p.Overlaps(g))).ToList();

        bool Grow(PaneRect gone, bool wholeSideOnly)
        {
            PaneEdge[] order = EdgeIn(all, gone) switch
            {
                PaneEdge.Left => [PaneEdge.Right, PaneEdge.Bottom, PaneEdge.Top, PaneEdge.Left],
                PaneEdge.Right => [PaneEdge.Left, PaneEdge.Bottom, PaneEdge.Top, PaneEdge.Right],
                PaneEdge.Top => [PaneEdge.Bottom, PaneEdge.Right, PaneEdge.Left, PaneEdge.Top],
                PaneEdge.Bottom => [PaneEdge.Top, PaneEdge.Right, PaneEdge.Left, PaneEdge.Bottom],
                _ => [PaneEdge.Right, PaneEdge.Left, PaneEdge.Bottom, PaneEdge.Top],
            };
            // The menu bar and the navigation only ever grow longer, never thicker.
            bool MayGrow(PaneRect p, PaneEdge side)
            {
                var sideways = side is PaneEdge.Left or PaneEdge.Right;
                return p.Pane switch
                {
                    PaneId.TitleBar => sideways,
                    PaneId.Navigation => p.IsHorizontal == sideways,
                    _ => true,
                };
            }
            // The neighbours on one side that fit within the absent pane's length of that side.
            List<PaneRect> Neighbours(PaneEdge side) => stay.Where(p => MayGrow(p, side) && side switch
            {
                PaneEdge.Right => Math.Abs(p.X - gone.Right) < eps && p.Y >= gone.Y - eps && p.Bottom <= gone.Bottom + eps,
                PaneEdge.Left => Math.Abs(p.Right - gone.X) < eps && p.Y >= gone.Y - eps && p.Bottom <= gone.Bottom + eps,
                PaneEdge.Bottom => Math.Abs(p.Y - gone.Bottom) < eps && p.X >= gone.X - eps && p.Right <= gone.Right + eps,
                _ => Math.Abs(p.Bottom - gone.Y) < eps && p.X >= gone.X - eps && p.Right <= gone.Right + eps,
            }).ToList();
            bool Covers(PaneEdge side, List<PaneRect> found) =>
                Math.Abs(found.Sum(p => side is PaneEdge.Left or PaneEdge.Right ? p.H : p.W) - (side is PaneEdge.Left or PaneEdge.Right ? gone.H : gone.W)) < eps;
            var sides = order.Select(side => (Side: side, Found: Neighbours(side))).Where(x => x.Found.Count > 0)
                .Where(x => !wholeSideOnly || Covers(x.Side, x.Found)).ToList();
            if (sides.Count == 0)
                return false;
            var (grow, panes) = sides[0];
            foreach (var p in panes)
            {
                switch (grow)
                {
                    case PaneEdge.Right:
                        (p.X, p.W) = (gone.X, p.W + gone.W);
                        break;
                    case PaneEdge.Left:
                        p.W += gone.W;
                        break;
                    case PaneEdge.Bottom:
                        (p.Y, p.H) = (gone.Y, p.H + gone.H);
                        break;
                    default:
                        p.H += gone.H;
                        break;
                }
            }
            return true;
        }

        // A space that neighbours can fill exactly is filled first, as that can make the next one fit too:
        // with the info pane gone the games reach the window's edge, and can then take the whole space above.
        while (gones.Count > 0)
        {
            var filled = gones.FirstOrDefault(g => Grow(g, wholeSideOnly: true)) ?? gones.FirstOrDefault(g => Grow(g, wholeSideOnly: false));
            if (filled is null)
                break;
            gones.Remove(filled);
        }
        return stay;
    }

    /// <summary>
    /// A docked layout as it looks in a window of this size, turned into a free layout on half cells. Edges
    /// are rounded one by one, so panes that touched still touch.
    /// </summary>
    public List<PaneRect> AsSnapped(double width, double height)
    {
        static double Half(double v) => Math.Round(v * 2) / 2;
        var rects = AsPlaced(width, height);
        foreach (var r in rects)
        {
            var (right, bottom) = (Half(r.Right), Half(r.Bottom));
            (r.X, r.Y) = (Half(r.X), Half(r.Y));
            (r.W, r.H) = (right - r.X, bottom - r.Y);
            if (!r.Visible)
            {
                // A pane the theme hides has no size of its own: give it the classic one, ready to be placed.
                var classic = DefaultPlacement().First(d => d.Pane == r.Pane);
                (r.X, r.Y, r.W, r.H) = (classic.X, classic.Y, classic.W, classic.H);
            }
        }
        return rects;
    }

    public string? Option(PaneId pane, string name) =>
        Panes.TryGetValue(pane, out var options) && options.TryGetValue(name, out var value) ? value : null;

    public PaneDock Dock(PaneId pane) => Layout.First(d => d.Pane == pane);

    public PaneRect? Rect(PaneId pane) => Placed?.FirstOrDefault(r => r.Pane == pane);

    /// <summary>
    /// The classic layout as rectangles: where a free layout starts from. The grid covers the main display,
    /// which is everything to the right of the navigation.
    /// </summary>
    public static List<PaneRect> DefaultPlacement() =>
    [
        new() { Pane = PaneId.TitleBar, X = 0, Y = 0, W = 48, H = 3 },
        new() { Pane = PaneId.Featured, X = 0, Y = 3, W = 48, H = 10 },
        new() { Pane = PaneId.Games, X = 0, Y = 13, W = 36, H = 14 },
        new() { Pane = PaneId.Info, X = 36, Y = 13, W = 12, H = 14 },
    ];

    /// <summary>
    /// A free layout from before the navigation was fixed down the left, as it is now: the navigation's
    /// rectangle is taken out and the other panes take the whole grid. Where the navigation ran the length of
    /// one side, the others are stretched across the room it leaves, so they keep their proportions; anywhere
    /// else its space goes to its neighbours. A layout without a navigation rectangle is returned as it is.
    /// </summary>
    public static List<PaneRect> WithoutNavigation(IReadOnlyList<PaneRect> placed)
    {
        if (placed.FirstOrDefault(r => r.Pane == PaneId.Navigation) is not { } nav)
            return placed.Select(r => r.Clone()).ToList();
        const double eps = 0.01;
        static double Half(double v) => Math.Round(v * 2) / 2;
        var others = placed.Where(r => r.Pane != PaneId.Navigation).Select(r => r.Clone()).ToList();
        var shown = others.Where(r => r.Visible).ToList();
        var fullHeight = nav.Y <= eps && nav.Bottom >= PaneRect.Rows - eps;
        var fullWidth = nav.X <= eps && nav.Right >= PaneRect.Columns - eps;
        if (!nav.Visible || nav.W <= eps || nav.H <= eps)
            return others;
        if (fullHeight && (nav.X <= eps || nav.Right >= PaneRect.Columns - eps) && nav.W < PaneRect.Columns && !shown.Any(nav.Overlaps))
        {
            // Down the left or right: the rest is stretched sideways. Edges are rounded one by one, so panes that touched still touch.
            var from = nav.X <= eps ? nav.W : 0;
            var scale = PaneRect.Columns / (PaneRect.Columns - nav.W);
            foreach (var r in others)
            {
                var (left, right) = (Half((r.X - from) * scale), Half((r.Right - from) * scale));
                (r.X, r.W) = (Math.Max(0, left), Math.Max(0.5, right - Math.Max(0, left)));
            }
            return others;
        }
        if (fullWidth && (nav.Y <= eps || nav.Bottom >= PaneRect.Rows - eps) && nav.H < PaneRect.Rows && !shown.Any(nav.Overlaps))
        {
            // Along the top or bottom: the rest is stretched up and down.
            var from = nav.Y <= eps ? nav.H : 0;
            var scale = PaneRect.Rows / (PaneRect.Rows - nav.H);
            foreach (var r in others)
            {
                var (top, bottom) = (Half((r.Y - from) * scale), Half((r.Bottom - from) * scale));
                (r.Y, r.H) = (Math.Max(0, top), Math.Max(0.5, bottom - Math.Max(0, top)));
            }
            return others;
        }
        // Anywhere else: its neighbours take its space.
        var hidden = others.Where(r => !r.Visible).ToList();
        var reflowed = Reflow(placed.Where(r => r.Visible), r => r.Pane == PaneId.Navigation);
        return [.. reflowed, .. hidden];
    }

    /// <summary>
    /// Where every pane sits, as rectangles on the grid, whichever kind of layout the theme has. A docked
    /// layout is worked out for a window of the given size (the space above the status line), so the result
    /// is what that window shows; a free layout is returned as it is.
    /// </summary>
    public List<PaneRect> AsPlaced(double width = 1208, double height = 868)
    {
        if (Placed is not null)
            return Placed.Select(r => r.Clone()).ToList();
        var result = new List<PaneRect>();
        double left = 0, top = 0, right = width, bottom = height;
        PaneRect Cells(PaneId pane, double x, double y, double w, double h, bool visible) => new()
        {
            Pane = pane,
            X = x / width * PaneRect.Columns,
            Y = y / height * PaneRect.Rows,
            W = Math.Max(0, w) / width * PaneRect.Columns,
            H = Math.Max(0, h) / height * PaneRect.Rows,
            Visible = visible,
        };
        // The navigation is outside the grid: the size given is that of the main display beside it.
        foreach (var dock in Layout.Where(d => d.Pane is not (PaneId.Games or PaneId.Navigation)))
        {
            if (!dock.Visible)
            {
                result.Add(Cells(dock.Pane, left, top, 0, 0, false));
                continue;
            }
            var size = dock.Size > 0 ? dock.Size : NaturalSize(dock.Pane, dock.IsHorizontal);
            size = Math.Min(size, dock.IsHorizontal ? bottom - top : right - left);
            switch (dock.Edge)
            {
                case PaneEdge.Left:
                    result.Add(Cells(dock.Pane, left, top, size, bottom - top, true));
                    left += size;
                    break;
                case PaneEdge.Right:
                    result.Add(Cells(dock.Pane, right - size, top, size, bottom - top, true));
                    right -= size;
                    break;
                case PaneEdge.Top:
                    result.Add(Cells(dock.Pane, left, top, right - left, size, true));
                    top += size;
                    break;
                default:
                    result.Add(Cells(dock.Pane, left, bottom - size, right - left, size, true));
                    bottom -= size;
                    break;
            }
        }
        result.Add(Cells(PaneId.Games, left, top, right - left, bottom - top, true));
        return result;
    }

    /// <summary>The size a docked pane takes when the theme leaves it to the pane, in pixels.</summary>
    private static double NaturalSize(PaneId pane, bool horizontal) => (pane, horizontal) switch
    {
        (PaneId.TitleBar, _) => 104,
        (PaneId.Navigation, false) => 248,
        (PaneId.Navigation, true) => 64,
        (PaneId.Featured, false) => 380,
        (PaneId.Featured, true) => 300,
        (PaneId.Info, false) => 320,
        _ => 220,
    };

    /// <summary>Pairs of visible panes in the free layout that lie over each other. A theme is saved from the editor only when there are none.</summary>
    public IReadOnlyList<(PaneId, PaneId)> Overlaps()
    {
        var shown = (Placed ?? []).Where(r => r.Visible).ToList();
        return shown.SelectMany((a, i) => shown.Skip(i + 1).Where(a.Overlaps).Select(b => (a.Pane, b.Pane))).ToList();
    }

    /// <summary>
    /// Puts right anything a hand-edited or damaged file got wrong, so that any theme that loads can be shown:
    /// bad colours and unknown fonts go back to the default, every movable pane appears exactly once, the menu
    /// bar stays on the top or bottom, and sizes stay within what each pane can work at.
    /// </summary>
    public Theme Normalise()
    {
        Colours = (Colours ?? new ThemeColours()).Normalise();
        Fonts = (Fonts ?? new ThemeFonts()).Normalise();
        BigScreen?.Normalise();

        var layout = new List<PaneDock>();
        foreach (var dock in Layout ?? [])
        {
            if (dock is null || dock.Pane == PaneId.Games || !Enum.IsDefined(dock.Pane) || !Enum.IsDefined(dock.Edge) || layout.Any(d => d.Pane == dock.Pane))
                continue;
            layout.Add(dock);
        }
        foreach (var dock in DefaultLayout())
        {
            if (layout.All(d => d.Pane != dock.Pane))
                layout.Add(dock);
        }
        foreach (var dock in layout)
        {
            if (dock.Pane == PaneId.TitleBar)
            {
                // The menu bar holds the window's own buttons: it is always shown, along the top or the bottom.
                dock.Edge = dock.Edge == PaneEdge.Bottom ? PaneEdge.Bottom : PaneEdge.Top;
                dock.Visible = true;
                dock.Size = 0;
                continue;
            }
            if (dock.Pane == PaneId.Navigation)
            {
                // The navigation is always down the left of the window.
                dock.Visible = true;
                dock.Edge = PaneEdge.Left;
            }
            var (min, max) = Limits(dock.Pane, dock.IsHorizontal);
            dock.Size = !double.IsFinite(dock.Size) || dock.Size <= 0 ? 0 : Math.Clamp(dock.Size, min, max);
        }
        // The navigation comes first, so it keeps the window's whole height.
        layout = [.. layout.Where(d => d.Pane == PaneId.Navigation), .. layout.Where(d => d.Pane != PaneId.Navigation)];
        Layout = layout;

        if (Placed is not null)
        {
            // Every pane once, inside the grid, on half cells, and no smaller than it can work at.
            var placed = new List<PaneRect>();
            // A theme from before the navigation was fixed down the left gives its space to the other panes.
            var known = Placed.Where(r => r is not null && double.IsFinite(r.X) && double.IsFinite(r.Y) && double.IsFinite(r.W) && double.IsFinite(r.H)).ToList();
            foreach (var rect in known.Any(r => r.Pane == PaneId.Navigation) ? WithoutNavigation(known) : Placed)
            {
                if (rect is null || !Enum.IsDefined(rect.Pane) || placed.Any(r => r.Pane == rect.Pane)
                    || !double.IsFinite(rect.X) || !double.IsFinite(rect.Y) || !double.IsFinite(rect.W) || !double.IsFinite(rect.H))
                    continue;
                placed.Add(rect);
            }
            foreach (var rect in DefaultPlacement())
            {
                if (placed.All(r => r.Pane != rect.Pane))
                    placed.Add(rect);
            }
            foreach (var rect in placed)
            {
                static double Half(double v) => Math.Round(v * 2) / 2;
                var (minW, minH) = PaneRect.Smallest(rect.Pane);
                rect.W = Math.Clamp(Half(rect.W), minW, PaneRect.Columns);
                rect.H = Math.Clamp(Half(rect.H), minH, PaneRect.Rows);
                rect.X = Math.Clamp(Half(rect.X), 0, PaneRect.Columns - rect.W);
                rect.Y = Math.Clamp(Half(rect.Y), 0, PaneRect.Rows - rect.H);
                // The games and the menu bar can't be hidden.
                if (rect.Pane is PaneId.Games or PaneId.TitleBar)
                    rect.Visible = true;
            }
            Placed = placed;
        }

        Panes ??= [];
        Name = string.IsNullOrWhiteSpace(Name) ? "Untitled theme" : Name.Trim();
        Author = (Author ?? "").Trim();
        BackgroundImage = Path.GetFileName((BackgroundImage ?? "").Trim());
        Format = CurrentFormat;
        return this;
    }

    /// <summary>The smallest and largest size a docked pane may have, in pixels.</summary>
    public static (double Min, double Max) Limits(PaneId pane, bool horizontal) => (pane, horizontal) switch
    {
        (PaneId.Navigation, false) => (200, 480),
        (PaneId.Navigation, true) => (48, 120),
        (PaneId.Featured, false) => (300, 560),
        (PaneId.Featured, true) => (200, 420),
        (PaneId.Info, false) => (240, 520),
        (PaneId.Info, true) => (140, 360),
        _ => (0, 0),
    };

    public Theme Clone()
    {
        var copy = (Theme)MemberwiseClone();
        copy.Colours = Colours.Clone();
        copy.Fonts = Fonts.Clone();
        copy.BigScreen = BigScreen?.Clone();
        copy.Layout = Layout.Select(d => d.Clone()).ToList();
        copy.Placed = Placed?.Select(r => r.Clone()).ToList();
        copy.Panes = Panes.ToDictionary(p => p.Key, p => new Dictionary<string, string>(p.Value));
        return copy;
    }
}

/// <summary>
/// Works out every colour the app draws with from a theme's five. The names are the app's resource names
/// without "Brush": a theme may set any of them by hand in <see cref="ThemeColours.Overrides"/>.
/// </summary>
public static class ThemePalette
{
    public static IReadOnlyList<string> Keys { get; } =
    [
        "Background", "Sidebar", "SidebarBorder", "Panel", "PanelBorder", "Input", "InputBorder", "Hover", "SelectedNav",
        "ChipBorder", "Outline", "TextStrong", "TextPrimary", "TextBright", "TextNav", "TextSecondary", "TextMuted", "TextLabel",
        "Magenta", "MagentaSoft", "Cyan", "Danger", "OnAccent", "OnAccentSoft", "OnDanger", "Placeholder",
    ];

    /// <summary>A colour as #RRGGBB in capitals, or null when the text isn't one. #RGB is accepted too.</summary>
    public static string? Valid(string? colour)
    {
        var c = (colour ?? "").Trim().TrimStart('#');
        if (c.Length == 3)
            c = string.Concat(c.Select(ch => $"{ch}{ch}"));
        return c.Length == 6 && c.All(Uri.IsHexDigit) ? "#" + c.ToUpperInvariant() : null;
    }

    public static (byte R, byte G, byte B) Rgb(string colour)
    {
        var c = Valid(colour) ?? "#000000";
        return (byte.Parse(c.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(c.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(c.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    /// <summary>A colour part of the way from one to another: 0 gives the first, 1 the second.</summary>
    public static string Mix(string from, string to, double amount)
    {
        var (r1, g1, b1) = Rgb(from);
        var (r2, g2, b2) = Rgb(to);
        static int Part(byte a, byte b, double t) => (int)Math.Round(a + (b - a) * Math.Clamp(t, 0, 1));
        return $"#{Part(r1, r2, amount):X2}{Part(g1, g2, amount):X2}{Part(b1, b2, amount):X2}";
    }

    /// <summary>How bright a colour looks, from 0 (black) to 1 (white), as WCAG measures it.</summary>
    public static double Luminance(string colour)
    {
        var (r, g, b) = Rgb(colour);
        static double Linear(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b);
    }

    /// <summary>The WCAG contrast between two colours, from 1 (the same) to 21. Body text wants 4.5 or more.</summary>
    public static double Contrast(string a, string b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Every colour of a theme by name: worked out from its five, then any set by hand.</summary>
    public static IReadOnlyDictionary<string, string> Resolve(ThemeColours c)
    {
        var bg = Valid(c.Background) ?? "#0B0B14";
        var panel = Valid(c.Panel) ?? "#13132A";
        var text = Valid(c.Text) ?? "#ECECF7";
        var accent = Valid(c.Accent) ?? "#FF3EA5";
        var accent2 = Valid(c.Accent2) ?? "#22E4F2";
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Background"] = bg,
            ["Sidebar"] = Mix(bg, panel, 0.35),
            ["SidebarBorder"] = Mix(panel, text, 0.07),
            ["Panel"] = panel,
            ["PanelBorder"] = Mix(panel, text, 0.13),
            ["Input"] = Mix(panel, text, 0.02),
            ["InputBorder"] = Mix(panel, text, 0.09),
            ["Hover"] = Mix(panel, text, 0.04),
            ["SelectedNav"] = Mix(panel, accent, 0.06),
            ["ChipBorder"] = Mix(panel, text, 0.13),
            ["Outline"] = Mix(panel, text, 0.22),
            // Text under the pointer or on the selected row: as far from the background as it can go.
            ["TextStrong"] = Luminance(text) >= Luminance(bg) ? "#FFFFFF" : "#000000",
            ["TextPrimary"] = text,
            ["TextBright"] = Mix(text, bg, 0.15),
            ["TextNav"] = Mix(text, bg, 0.22),
            ["TextSecondary"] = Mix(text, bg, 0.36),
            ["TextMuted"] = Mix(text, bg, 0.42),
            ["TextLabel"] = Mix(text, bg, 0.5),
            ["Magenta"] = accent,
            ["MagentaSoft"] = Mix(accent, "#FFFFFF", 0.32),
            ["Cyan"] = accent2,
            ["Danger"] = "#FF5A5A",
            // Text on an accent-coloured button: whichever of near-black and white reads better.
            ["OnAccent"] = On(accent),
            ["OnAccentSoft"] = "",
            ["OnDanger"] = "",
            ["Placeholder"] = Mix(bg, accent, 0.12),
        };
        foreach (var (key, value) in c.Overrides ?? [])
        {
            if (all.ContainsKey(key) && Valid(value) is { } colour)
                all[key] = colour;
        }
        // Words on the soft accent and on the warning colour follow those colours as they ended up, set by hand or not.
        if (all["OnAccentSoft"].Length == 0)
            all["OnAccentSoft"] = On(all["MagentaSoft"]);
        if (all["OnDanger"].Length == 0)
            all["OnDanger"] = On(all["Danger"]);
        return all;
    }

    /// <summary>The colour for words on a filled colour: near-black on a light one, white on a dark one, whichever reads better.</summary>
    public static string On(string fill) => Contrast(fill, "#0B0B14") >= Contrast(fill, "#FFFFFF") ? "#0B0B14" : "#FFFFFF";

    /// <summary>Pairs of text and background in a theme that are hard to read, as "text on background", worst first.</summary>
    /// <summary>The same as <see cref="HardToRead"/>, in words fit to show: "text on panels", "labels on panels".</summary>
    public static IReadOnlyList<string> HardToReadText(ThemeColours c) => HardToRead(c).Select(pair => pair switch
    {
        "TextPrimary on Background" => "text on the background",
        "TextPrimary on Panel" => "text on panels",
        "TextNav on Sidebar" => "text in the navigation",
        "TextSecondary on Background" => "dimmer text on the background",
        "TextSecondary on Panel" => "dimmer text on panels",
        "TextLabel on Panel" => "labels on panels",
        "Magenta on Background" => "the main accent on the background",
        "Cyan on Background" => "the second accent on the background",
        "OnAccent on Magenta" => "the words on buttons",
        "OnAccentSoft on MagentaSoft" => "the words on the soft accent",
        "OnDanger on Danger" => "the words on warnings",
        _ => pair,
    }).ToList();

    public static IReadOnlyList<string> HardToRead(ThemeColours c)
    {
        var p = Resolve(c);
        (string Text, string On, double Needs)[] pairs =
        [
            ("TextPrimary", "Background", 4.5), ("TextPrimary", "Panel", 4.5), ("TextNav", "Sidebar", 4.5),
            ("TextSecondary", "Background", 3), ("TextSecondary", "Panel", 3), ("TextLabel", "Panel", 3),
            ("Magenta", "Background", 3), ("Cyan", "Background", 3), ("OnAccent", "Magenta", 3),
            ("OnAccentSoft", "MagentaSoft", 3), ("OnDanger", "Danger", 3),
        ];
        return pairs.Select(x => (x, Ratio: Contrast(p[x.Text], p[x.On]))).Where(x => x.Ratio < x.x.Needs)
            .OrderBy(x => x.Ratio / x.x.Needs).Select(x => $"{x.x.Text} on {x.x.On}").ToList();
    }
}
