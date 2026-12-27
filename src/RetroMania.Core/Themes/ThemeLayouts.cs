namespace RetroMania.Core.Themes;

/// <summary>Ready-made arrangements of the main display's four panes (the navigation is always down the left, outside them), to start a layout from in the theme editor.</summary>
public static class ThemeLayouts
{
    public sealed record Arrangement(string Name, IReadOnlyList<PaneRect> Panes)
    {
        public List<PaneRect> Copy() => Panes.Select(p => p.Clone()).ToList();

        public override string ToString() => Name;
    }

    private static PaneRect R(PaneId pane, double x, double y, double w, double h, bool visible = true) =>
        new() { Pane = pane, X = x, Y = y, W = w, H = h, Visible = visible };

    public static IReadOnlyList<Arrangement> All { get; } =
    [
        new("Classic", Theme.DefaultPlacement()),
        new("Featured game down the left",
        [
            R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 14, 24),
            R(PaneId.Games, 14, 3, 34, 14), R(PaneId.Info, 14, 17, 34, 10),
        ]),
        new("Featured game down the right",
        [
            R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Games, 0, 3, 34, 14),
            R(PaneId.Info, 0, 17, 34, 10), R(PaneId.Featured, 34, 3, 14, 24),
        ]),
        new("Machine info on the left",
        [
            R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 48, 10),
            R(PaneId.Info, 0, 13, 12, 14), R(PaneId.Games, 12, 13, 36, 14),
        ]),
        new("Machine info along the bottom",
        [
            R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 48, 9),
            R(PaneId.Games, 0, 12, 48, 8), R(PaneId.Info, 0, 20, 48, 7),
        ]),
        new("Games first, featured game along the bottom",
        [
            R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Games, 0, 3, 36, 14),
            R(PaneId.Info, 36, 3, 12, 14), R(PaneId.Featured, 0, 17, 48, 10),
        ]),
        new("Games only",
        [
            R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Games, 0, 3, 48, 24),
            R(PaneId.Featured, 0, 3, 48, 10, visible: false), R(PaneId.Info, 36, 13, 12, 14, visible: false),
        ]),
    ];
}
