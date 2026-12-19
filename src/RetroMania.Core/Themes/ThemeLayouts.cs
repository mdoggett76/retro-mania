namespace RetroMania.Core.Themes;

/// <summary>Ready-made arrangements of the five panes, to start a layout from in the theme editor.</summary>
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
        new("Navigation along the top",
        [
            R(PaneId.Navigation, 0, 0, 48, 3), R(PaneId.TitleBar, 0, 3, 48, 3), R(PaneId.Featured, 0, 6, 48, 9),
            R(PaneId.Games, 0, 15, 36, 12), R(PaneId.Info, 36, 15, 12, 12),
        ]),
        new("Navigation on the right",
        [
            R(PaneId.Navigation, 40, 0, 8, 27), R(PaneId.TitleBar, 0, 0, 40, 3), R(PaneId.Featured, 0, 3, 40, 10),
            R(PaneId.Info, 0, 13, 10, 14), R(PaneId.Games, 10, 13, 30, 14),
        ]),
        new("Featured game down the left",
        [
            R(PaneId.Navigation, 0, 0, 8, 27), R(PaneId.TitleBar, 8, 0, 40, 3), R(PaneId.Featured, 8, 3, 12, 24),
            R(PaneId.Games, 20, 3, 28, 14), R(PaneId.Info, 20, 17, 28, 10),
        ]),
        new("Machine info along the bottom",
        [
            R(PaneId.Navigation, 0, 0, 8, 27), R(PaneId.TitleBar, 8, 0, 40, 3), R(PaneId.Featured, 8, 3, 40, 9),
            R(PaneId.Games, 8, 12, 40, 8), R(PaneId.Info, 8, 20, 40, 7),
        ]),
        new("Games only",
        [
            R(PaneId.Navigation, 0, 0, 8, 27), R(PaneId.TitleBar, 8, 0, 40, 3), R(PaneId.Games, 8, 3, 40, 24),
            R(PaneId.Featured, 8, 3, 40, 10, visible: false), R(PaneId.Info, 38, 13, 10, 14, visible: false),
        ]),
    ];
}
