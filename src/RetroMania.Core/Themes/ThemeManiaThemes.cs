using Mania.Common.Suite;
using Mania.Common.Themes;

namespace RetroMania.Core.Themes;

/// <summary>
/// Themes that mimic the desktop themes of Theme Mania, one for each: the same surfaces, accent, gradient end
/// and text colours. The colours come from the catalogue Theme Mania writes for the Mania programs, so a theme
/// added there needs no change here. They are shown on their own tab.
/// </summary>
public static class ThemeManiaThemes
{
    /// <summary>The tab these themes are listed under.</summary>
    public const string Group = "Theme Mania";

    /// <summary>Every other theme, the user's own included, is listed under this.</summary>
    public const string OriginalGroup = "Original";

    private static IReadOnlyList<Theme>? _all;

    /// <summary>The themes in the catalogue as it was last read.</summary>
    public static IReadOnlyList<Theme> All => _all ??= From(ThemeCatalogue.Load());

    /// <summary>Reads the catalogue again, for a theme made in Theme Mania while Retro Mania is open.</summary>
    public static void Reload() => _all = From(ThemeCatalogue.Load());

    /// <summary>
    /// The setting's value as a theme's id. A setting that follows the suite gives the theme last applied to every
    /// Mania program, or null (the default theme) when there is none yet.
    /// </summary>
    public static string? Resolve(string? setting, SharedFolder? folder = null) =>
        setting != ManiaSuite.FollowId ? setting
        : new ManiaSuite(folder ?? SharedFolder.Default).Theme is { } id ? ManiaTheme.Prefix + id : null;

    public static IReadOnlyList<Theme> From(IEnumerable<ManiaTheme> catalogue) => catalogue.Select(Made).ToList();

    /// <summary>What Retro Mania adds to a theme's colours: its fonts and how the main display is arranged.</summary>
    private sealed record Look(string Display, string Body, PaneRect[] Placed);

    /// <summary>
    /// By the theme's id. The names keep their capitals: Theme Mania 2.1.1 and older looks for them in this
    /// program's file to tell whether it has a theme.
    /// </summary>
    private static readonly Dictionary<string, Look> Looks = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Aqua"] = new("Bahnschrift", "Segoe UI", [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 48, 11), R(PaneId.Games, 0, 14, 35, 13), R(PaneId.Info, 35, 14, 13, 13)]),
        ["Aurora"] = new("Trebuchet MS", "Segoe UI", [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 48, 10), R(PaneId.Games, 0, 13, 48, 8), R(PaneId.Info, 0, 21, 48, 6)]),
        ["Carnival"] = new("Trebuchet MS", "Verdana", [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Games, 0, 3, 48, 11), R(PaneId.Featured, 0, 14, 30, 13), R(PaneId.Info, 30, 14, 18, 13)]),
        ["Eclipse"] = new("Georgia", "Segoe UI", [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Info, 0, 3, 13, 24), R(PaneId.Games, 13, 3, 35, 15), R(PaneId.Featured, 13, 18, 35, 9)]),
        ["Flight"] = new("Bahnschrift", "Verdana", [R(PaneId.TitleBar, 0, 0, 34, 3), R(PaneId.Games, 0, 3, 34, 15), R(PaneId.Info, 0, 18, 34, 9), R(PaneId.Featured, 34, 0, 14, 27)]),
        ["Frontier"] = new("Consolas", "Segoe UI", [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 14, 24), R(PaneId.Games, 14, 3, 34, 14), R(PaneId.Info, 14, 17, 34, 10)]),
        ["Glacial"] = new("Georgia", "Segoe UI", [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 48, 10), R(PaneId.Info, 0, 13, 12, 14), R(PaneId.Games, 12, 13, 36, 14)]),
        ["Jungle"] = new("Trebuchet MS", "Verdana", [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Info, 0, 3, 12, 24), R(PaneId.Featured, 12, 3, 36, 10), R(PaneId.Games, 12, 13, 36, 14)]),
        ["Jurassic"] = new("Chakra Petch", "Verdana", [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Games, 0, 3, 34, 24), R(PaneId.Featured, 34, 3, 14, 12), R(PaneId.Info, 34, 15, 14, 12)]),
        ["Lava"] = new("Chakra Petch", "Trebuchet MS", [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Games, 0, 3, 36, 14), R(PaneId.Info, 36, 3, 12, 14), R(PaneId.Featured, 0, 17, 48, 10)]),
        ["Lightning"] = new("Bahnschrift", "Inter", [R(PaneId.Featured, 0, 0, 14, 27), R(PaneId.TitleBar, 14, 0, 34, 3), R(PaneId.Games, 14, 3, 34, 15), R(PaneId.Info, 14, 18, 34, 9)]),
        ["Mountains"] = new("Consolas", "Segoe UI", [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 30, 11), R(PaneId.Info, 30, 3, 18, 11), R(PaneId.Games, 0, 14, 48, 13)]),
        ["Nightmare"] = new("Georgia", "Inter", [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Games, 0, 3, 24, 24), R(PaneId.Info, 24, 3, 10, 24), R(PaneId.Featured, 34, 3, 14, 24)]),
        ["Reactor"] = new("Chakra Petch", "Inter", [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 34, 10), R(PaneId.Info, 34, 3, 14, 24), R(PaneId.Games, 0, 13, 34, 14)]),
        ["Shipwrecked"] = new("Bahnschrift", "Inter", [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 34, 3, 14, 24), R(PaneId.Games, 0, 3, 34, 16), R(PaneId.Info, 0, 19, 34, 8)]),
    };

    /// <summary>For a theme newer than this version of Retro Mania, or made by the user.</summary>
    private static readonly Look Usual = Looks["Reactor"] with { Display = "Bahnschrift", Body = "Segoe UI" };

    private static PaneRect R(PaneId pane, double x, double y, double w, double h) =>
        new() { Pane = pane, X = x, Y = y, W = w, H = h };

    private static Theme Made(ManiaTheme from)
    {
        var c = from.Colours;
        var look = Looks.GetValueOrDefault(from.Id, Usual);
        return new Theme
        {
            Id = from.ProgramId,
            BuiltIn = true,
            Group = Group,
            Name = from.Name,
            Author = "Theme Mania",
            Colours = new ThemeColours
            {
                Background = c.Surface0,
                Panel = c.Surface2,
                Text = c.Text,
                Accent = c.Accent,
                // The end of the gradient is often a deep shade: as a colour for words it is lifted until it reads.
                Accent2 = ManiaColour.Readable(c.GradientEnd, c.Surface0),
                Overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Sidebar"] = c.Surface1,
                    ["SidebarBorder"] = ManiaColour.Mix(c.Surface2, c.Line, 0.5),
                    ["PanelBorder"] = ManiaColour.Mix(c.Surface2, c.Line, 0.7),
                    ["Input"] = c.Surface3,
                    ["InputBorder"] = c.Line,
                    ["Hover"] = c.Surface3,
                    ["SelectedNav"] = ManiaColour.Mix(c.Surface2, c.Selection, 0.55),
                    ["ChipBorder"] = c.Line,
                    ["Outline"] = ManiaColour.Mix(c.Line, c.Text, 0.2),
                    ["TextBright"] = c.TextControls,
                    ["TextNav"] = c.TextControls,
                    ["TextSecondary"] = c.TextSecondary,
                    ["TextMuted"] = ManiaColour.Mix(c.TextSecondary, c.Surface2, 0.12),
                    ["TextLabel"] = ManiaColour.Mix(c.TextSecondary, c.Surface2, 0.25),
                    ["MagentaSoft"] = c.AccentHigh,
                    ["Danger"] = c.Alert,
                    ["OnAccent"] = c.OnAccent,
                    ["Placeholder"] = ManiaColour.Mix(c.Surface0, c.Selection, 0.5),
                },
            },
            Fonts = new ThemeFonts { Display = look.Display, Body = look.Body },
            Placed = [.. look.Placed.Select(r => r.Clone())],
        }.Normalise();
    }
}
