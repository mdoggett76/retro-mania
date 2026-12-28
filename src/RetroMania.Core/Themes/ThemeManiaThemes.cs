namespace RetroMania.Core.Themes;

/// <summary>
/// Themes that mimic the desktop themes of Theme Mania, one for each: the same surfaces, accent, gradient end
/// and text colours as that theme's palette. They ship with the app and are shown on their own tab.
/// To add one, add a line to <see cref="All"/> with the colours from the Theme Mania theme's theme.py.
/// </summary>
public static class ThemeManiaThemes
{
    /// <summary>The tab these themes are listed under.</summary>
    public const string Group = "Theme Mania";

    /// <summary>Every other theme, the user's own included, is listed under this.</summary>
    public const string OriginalGroup = "Original";

    public static IReadOnlyList<Theme> All { get; } =
    [
        // Reactor: green to red on near-black.
        Made("Reactor", ["#0B0D10", "#12151A", "#181C22", "#22272F"], "#3A414C", "#00E676", "#40FFA0", "#DA1636", "#FF4560",
            "#F2F5F7", "#A9B1BC", "#C4FFDE", "#06140C", "#00703C", "Chakra Petch", "Inter",
            [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 34, 10), R(PaneId.Info, 34, 3, 14, 24), R(PaneId.Games, 0, 13, 34, 14)]),
        // Aqua: turquoise to deep ocean blue.
        Made("Aqua", ["#040D16", "#081522", "#0C1D2E", "#13293E"], "#284A68", "#00CEE6", "#66F0FF", "#2260E6", "#FF7060",
            "#EEF6FA", "#A0B8C8", "#C8F2FF", "#02161E", "#00608C", "Bahnschrift", "Segoe UI",
            [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 48, 11), R(PaneId.Games, 0, 14, 35, 13), R(PaneId.Info, 35, 14, 13, 13)]),
        // Aurora: northern-lights green to deep teal, with violet.
        Made("Aurora", ["#050B0C", "#091214", "#0E1A1D", "#16282C"], "#34565A", "#40F0A4", "#96FFCE", "#0A8074", "#C496FF",
            "#F0FCF6", "#A0BEB4", "#DCFAEC", "#021C12", "#0A6E56", "Trebuchet MS", "Segoe UI",
            [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 48, 10), R(PaneId.Games, 0, 13, 48, 8), R(PaneId.Info, 0, 21, 48, 6)]),
        // Flight: sky blue to cloud white on storm grey.
        Made("Flight", ["#0C1118", "#131A24", "#1B2431", "#283445"], "#546680", "#74C0FF", "#AADAFF", "#E8F0FA", "#FF6068",
            "#F2F8FF", "#ACB8C8", "#E4EEFA", "#061628", "#2864AA", "Bahnschrift", "Verdana",
            [R(PaneId.TitleBar, 0, 0, 34, 3), R(PaneId.Games, 0, 3, 34, 15), R(PaneId.Info, 0, 18, 34, 9), R(PaneId.Featured, 34, 0, 14, 27)]),
        // Frontier: hull white to signal red on gunmetal.
        Made("Frontier", ["#0A0B0D", "#141619", "#1C1F23", "#2A2E34"], "#4E545C", "#E2E6EC", "#FFFFFF", "#D62626", "#FF544E",
            "#F4F6F8", "#AAB0B8", "#E2E8EE", "#0E1014", "#96181C", "Consolas", "Segoe UI",
            [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 14, 24), R(PaneId.Games, 14, 3, 34, 14), R(PaneId.Info, 14, 17, 34, 10)]),
        // Glacial: glacier blue to polar navy, with ice white.
        Made("Glacial", ["#070B11", "#0C131D", "#121C29", "#1D2B3D"], "#405874", "#56CEF6", "#A0E8FF", "#1C4CC4", "#E8F2FC",
            "#F2F8FF", "#A6B6C8", "#D6ECFA", "#041622", "#14468C", "Georgia", "Segoe UI",
            [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 48, 10), R(PaneId.Info, 0, 13, 12, 14), R(PaneId.Games, 12, 13, 36, 14)]),
        // Jungle: sunlit leaf to deep emerald, with orchid.
        Made("Jungle", ["#070E09", "#0B150E", "#101E14", "#192C1D"], "#345236", "#8ACE3A", "#BEF070", "#147E52", "#F660C4",
            "#F0F6EA", "#A8BA9E", "#DCF4C8", "#0A1806", "#28681E", "Trebuchet MS", "Verdana",
            [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Info, 0, 3, 12, 24), R(PaneId.Featured, 12, 3, 36, 10), R(PaneId.Games, 12, 13, 36, 14)]),
        // Lava: molten orange to magma red on basalt.
        Made("Lava", ["#0C0908", "#150F0D", "#1E1613", "#2D211C"], "#583E32", "#FF7018", "#FFA854", "#AA160E", "#FF4C60",
            "#FAF2EC", "#BAA89E", "#FFE4D2", "#1C0A02", "#963008", "Chakra Petch", "Trebuchet MS",
            [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Games, 0, 3, 36, 14), R(PaneId.Info, 36, 3, 12, 14), R(PaneId.Featured, 0, 17, 48, 10)]),
        // Nightmare: spectral purple to midnight blue.
        Made("Nightmare", ["#080710", "#0E0C1A", "#151226", "#211C38"], "#483C70", "#AA6EFF", "#CEA6FF", "#2838B0", "#FF5474",
            "#F0ECFF", "#AAA2C8", "#E6E0FF", "#0E061E", "#4C2896", "Georgia", "Inter",
            [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Games, 0, 3, 24, 24), R(PaneId.Info, 24, 3, 10, 24), R(PaneId.Featured, 34, 3, 14, 24)]),
        // Shipwrecked: lagoon turquoise to sand gold on deep-sea navy.
        Made("Shipwrecked", ["#060D15", "#0A1521", "#0F1E2E", "#182D43"], "#3A5A7A", "#28CCDE", "#7CEAF6", "#E8AC28", "#FF8A76",
            "#F6F8F6", "#ACBAC4", "#E8F6FA", "#021A20", "#0E6482", "Bahnschrift", "Inter",
            [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 34, 3, 14, 24), R(PaneId.Games, 0, 3, 34, 16), R(PaneId.Info, 0, 19, 34, 8)]),
        // Carnival: big-top yellow to red on dusk maroon.
        Made("Carnival", ["#100706", "#1A0C0A", "#24110E", "#381B15"], "#7C422C", "#FFCC14", "#FFE177", "#E22424", "#FF8776",
            "#FFF8EE", "#B3A49C", "#FAE8D2", "#1F1802", "#962818", "Trebuchet MS", "Verdana",
            [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Games, 0, 3, 48, 11), R(PaneId.Featured, 0, 14, 30, 13), R(PaneId.Info, 30, 14, 18, 13)]),
        // Eclipse: corona gold to deep orange on warm black.
        Made("Eclipse", ["#080706", "#0E0C0A", "#15120F", "#221D17"], "#5E4E36", "#FFDE78", "#FFECB1", "#F07014", "#FF926B",
            "#FFFAF0", "#ABA69E", "#F6EAD4", "#1F1B0E", "#8C460C", "Georgia", "Segoe UI",
            [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Info, 0, 3, 13, 24), R(PaneId.Games, 13, 3, 35, 15), R(PaneId.Featured, 13, 18, 35, 9)]),
        // Jurassic: fern green to amber on dark olive.
        Made("Jurassic", ["#090D07", "#0F150B", "#161E10", "#222E19"], "#4E6838", "#9CE66E", "#C6F0AB", "#F0C42C", "#F2796E",
            "#F6FCF0", "#A5AE9E", "#E2F0D6", "#131C0D", "#306828", "Chakra Petch", "Verdana",
            [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Games, 0, 3, 34, 24), R(PaneId.Featured, 34, 3, 14, 12), R(PaneId.Info, 34, 15, 14, 12)]),
        // Lightning: lightning yellow to storm violet on night indigo.
        Made("Lightning", ["#070814", "#0C0E20", "#12152E", "#1D2144"], "#4A4E8C", "#FFE230", "#FFEE87", "#7046E8", "#D2A3FF",
            "#F4F4FF", "#A2A4B8", "#E0E0FA", "#1F1B06", "#3A2C96", "Bahnschrift", "Inter",
            [R(PaneId.Featured, 0, 0, 14, 27), R(PaneId.TitleBar, 14, 0, 34, 3), R(PaneId.Games, 14, 3, 34, 15), R(PaneId.Info, 14, 18, 34, 9)]),
        // Mountains: snow white to alpine blue on blue slate.
        Made("Mountains", ["#090C14", "#0F1420", "#161D2E", "#222D46"], "#4C6088", "#ECF3FC", "#F4F8FD", "#2C60D6", "#90C2FF",
            "#F4F8FF", "#A4ABB9", "#DCE8F8", "#1C1D1E", "#1E46A0", "Consolas", "Segoe UI",
            [R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 30, 11), R(PaneId.Info, 30, 3, 18, 11), R(PaneId.Games, 0, 14, 48, 13)]),
    ];

    private static PaneRect R(PaneId pane, double x, double y, double w, double h) =>
        new() { Pane = pane, X = x, Y = y, W = w, H = h };

    /// <summary>
    /// A theme from a Theme Mania palette. The names are that palette's own: the four surfaces from darkest
    /// to lightest (BG_0 to BG_3), LINE, GREEN and GREEN_HI (the accent), GRAD_END (where the gradient ends; RED
    /// when the theme has none), RED_HI (the alert), TEXT, TEXT_2, UI_TEXT, TEXT_ON_GREEN and SKIN_SELECTION.
    /// </summary>
    private static Theme Made(string name, string[] surfaces, string line, string accent, string accentHi, string gradEnd, string alert,
        string text, string text2, string uiText, string onAccent, string selection, string display, string body, List<PaneRect> placed)
    {
        var (deepest, frame, bar, raised) = (surfaces[0], surfaces[1], surfaces[2], surfaces[3]);
        return new Theme
        {
            Id = "tm-" + name.ToLowerInvariant(),
            BuiltIn = true,
            Group = Group,
            Name = name,
            Author = "Theme Mania",
            Colours = new ThemeColours
            {
                Background = deepest,
                Panel = bar,
                Text = text,
                Accent = accent,
                // The end of the gradient is often a deep shade: as a colour for words it is lifted until it reads.
                Accent2 = Readable(gradEnd, deepest),
                Overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Sidebar"] = frame,
                    ["SidebarBorder"] = ThemePalette.Mix(bar, line, 0.5),
                    ["PanelBorder"] = ThemePalette.Mix(bar, line, 0.7),
                    ["Input"] = raised,
                    ["InputBorder"] = line,
                    ["Hover"] = raised,
                    ["SelectedNav"] = ThemePalette.Mix(bar, selection, 0.55),
                    ["ChipBorder"] = line,
                    ["Outline"] = ThemePalette.Mix(line, text, 0.2),
                    ["TextBright"] = uiText,
                    ["TextNav"] = uiText,
                    ["TextSecondary"] = text2,
                    ["TextMuted"] = ThemePalette.Mix(text2, bar, 0.12),
                    ["TextLabel"] = ThemePalette.Mix(text2, bar, 0.25),
                    ["MagentaSoft"] = accentHi,
                    ["Danger"] = alert,
                    ["OnAccent"] = onAccent,
                    ["Placeholder"] = ThemePalette.Mix(deepest, selection, 0.5),
                },
            },
            Fonts = new ThemeFonts { Display = display, Body = body },
            Placed = placed,
        }.Normalise();
    }

    /// <summary>The colour, lightened towards white only as far as it takes to read against the background.</summary>
    internal static string Readable(string colour, string background)
    {
        for (var lift = 0.0; lift <= 1; lift += 0.05)
        {
            var lifted = ThemePalette.Mix(colour, "#FFFFFF", lift);
            if (ThemePalette.Contrast(lifted, background) >= 4.5)
                return lifted;
        }
        return "#FFFFFF";
    }
}
