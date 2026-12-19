using System.IO.Compression;
using RetroMania.Core.Themes;

namespace RetroMania.Tests;

public class ThemeTests
{
    [Fact]
    public void The_default_theme_gives_the_colours_the_app_always_had()
    {
        var p = ThemePalette.Resolve(BuiltInThemes.NeonArcade().Colours);
        Assert.Equal(ThemePalette.Keys.Order(), p.Keys.Order());
        Assert.Equal(("#0B0B14", "#0F0F1C", "#13132A", "#25254A", "#ECECF7", "#9A9ABD", "#FF3EA5", "#FF7CC4", "#22E4F2", "#FF5A5A", "#FFFFFF"),
            (p["Background"], p["Sidebar"], p["Panel"], p["PanelBorder"], p["TextPrimary"], p["TextSecondary"], p["Magenta"], p["MagentaSoft"], p["Cyan"], p["Danger"], p["TextStrong"]));
        Assert.Empty(ThemePalette.HardToRead(BuiltInThemes.NeonArcade().Colours));
        foreach (var theme in BuiltInThemes.All)
            Assert.Empty(ThemePalette.HardToRead(theme.Colours));
    }

    [Fact]
    public void Colours_are_worked_out_from_five_and_poor_contrast_is_reported()
    {
        Assert.Equal("#808080", ThemePalette.Mix("#000000", "#FFFFFF", 0.5));
        Assert.Equal("#AABBCC", ThemePalette.Valid("abc"));
        Assert.Null(ThemePalette.Valid("#12345"));
        Assert.Equal(21, ThemePalette.Contrast("#000000", "#FFFFFF"), 1);
        var light = new ThemeColours { Background = "#FFFFFF", Panel = "#F2F2F2", Text = "#111111", Accent = "#FFFF66", Accent2 = "#0055AA" };
        var p = ThemePalette.Resolve(light);
        Assert.Equal("#000000", p["TextStrong"]);
        Assert.Equal("#0B0B14", p["OnAccent"]);
        Assert.Contains("Magenta on Background", ThemePalette.HardToRead(light));
        var grey = new ThemeColours { Background = "#777777", Panel = "#777777", Text = "#888888" };
        Assert.Contains("TextPrimary on Background", ThemePalette.HardToRead(grey));
    }

    [Fact]
    public void A_damaged_theme_is_put_right_when_loaded()
    {
        var theme = new Theme
        {
            Name = "  ",
            Colours = new ThemeColours { Background = "red", Overrides = new() { ["panelborder"] = "#abc", ["Nonsense"] = "#000000", ["Hover"] = "nope" } },
            Fonts = new ThemeFonts { Display = "Comic Sans MS", Body = "segoe ui", Scale = 9 },
            Layout =
            [
                new() { Pane = PaneId.Info, Edge = PaneEdge.Bottom, Size = 5000 },
                new() { Pane = PaneId.Info, Edge = PaneEdge.Left },
                new() { Pane = PaneId.Games, Edge = PaneEdge.Left },
                new() { Pane = PaneId.TitleBar, Edge = PaneEdge.Left, Visible = false, Size = 300 },
                new() { Pane = PaneId.Navigation, Edge = PaneEdge.Right, Size = 10, Visible = false },
            ],
            BackgroundImage = @"..\..\secret.png",
        }.Normalise();
        Assert.Equal(("Untitled theme", "#0B0B14", "Chakra Petch", "Segoe UI", 1.3, "secret.png"),
            (theme.Name, theme.Colours.Background, theme.Fonts.Display, theme.Fonts.Body, theme.Fonts.Scale, theme.BackgroundImage));
        Assert.Equal("#AABBCC", Assert.Single(theme.Colours.Overrides).Value);
        Assert.Equal("PanelBorder", theme.Colours.Overrides.Keys.Single());
        Assert.Equal([PaneId.Info, PaneId.TitleBar, PaneId.Navigation, PaneId.Featured], theme.Layout.Select(d => d.Pane));
        Assert.Equal((PaneEdge.Bottom, 360d), (theme.Dock(PaneId.Info).Edge, theme.Dock(PaneId.Info).Size));
        Assert.Equal((PaneEdge.Top, true, 0d), (theme.Dock(PaneId.TitleBar).Edge, theme.Dock(PaneId.TitleBar).Visible, theme.Dock(PaneId.TitleBar).Size));
        Assert.Equal((PaneEdge.Right, 200d, true), (theme.Dock(PaneId.Navigation).Edge, theme.Dock(PaneId.Navigation).Size, theme.Dock(PaneId.Navigation).Visible));
    }

    [Fact]
    public void A_free_layout_keeps_every_pane_inside_the_grid_and_reports_overlaps()
    {
        Assert.Null(BuiltInThemes.NeonArcade().Placed);
        var start = new Theme { Placed = Theme.DefaultPlacement() }.Normalise();
        Assert.Empty(start.Overlaps());
        Assert.Equal(48 * 27, start.Placed!.Sum(r => r.W * r.H));
        Assert.Equal((false, true), (start.Rect(PaneId.Navigation)!.IsHorizontal, start.Rect(PaneId.TitleBar)!.IsHorizontal));

        var theme = new Theme
        {
            Placed =
            [
                new() { Pane = PaneId.Info, X = 45, Y = -3, W = 20.26, H = 1 },
                new() { Pane = PaneId.Info, X = 0, Y = 0, W = 10, H = 10 },
                new() { Pane = PaneId.Games, X = 40, Y = 20, W = 30, H = 14, Visible = false },
                new() { Pane = PaneId.Featured, X = double.NaN, Y = 0, W = 10, H = 10 },
            ],
        }.Normalise();
        Assert.Equal([PaneId.Info, PaneId.Games, PaneId.Navigation, PaneId.TitleBar, PaneId.Featured], theme.Placed!.Select(r => r.Pane));
        var info = theme.Rect(PaneId.Info)!;
        Assert.Equal((27.5, 0d, 20.5, 5d), (info.X, info.Y, info.W, info.H));
        var games = theme.Rect(PaneId.Games)!;
        Assert.Equal((18d, 13d, 30d, 14d, true), (games.X, games.Y, games.W, games.H, games.Visible));
        Assert.Contains((PaneId.Info, PaneId.TitleBar), theme.Overlaps());

        using var tmp = new TempDir();
        var store = new ThemeStore(Path.Combine(tmp.Path, "Themes"));
        var saved = store.Copy(start, "Free");
        saved.Rect(PaneId.Navigation)!.X = 40;
        store.Save(saved);
        Assert.Equal(40, store.Load(saved.Id).Rect(PaneId.Navigation)!.X);
    }

    [Fact]
    public void A_docked_layout_can_be_read_as_rectangles_for_a_preview()
    {
        var cells = BuiltInThemes.NeonArcade().AsPlaced(1456, 868);
        Assert.Equal(5, cells.Count);
        var nav = cells.First(r => r.Pane == PaneId.Navigation);
        Assert.Equal((0d, 0d, 27d), (nav.X, nav.Y, nav.H));
        Assert.Equal(248d / 1456 * 48, nav.W, 6);
        var games = cells.First(r => r.Pane == PaneId.Games);
        var info = cells.First(r => r.Pane == PaneId.Info);
        // The games fill what the others leave: beside the navigation, under the featured pane, left of the info pane.
        Assert.Equal(nav.W, games.X, 6);
        Assert.Equal(info.X, games.Right, 6);
        Assert.Equal(27d, games.Bottom, 6);
        Assert.Equal(48 * 27, cells.Sum(r => r.W * r.H), 6);

        var hidden = BuiltInThemes.NeonArcade();
        hidden.Dock(PaneId.Info).Visible = false;
        var without = hidden.AsPlaced();
        Assert.False(without.First(r => r.Pane == PaneId.Info).Visible);
        Assert.Equal(48d, without.First(r => r.Pane == PaneId.Games).Right, 6);

        var free = new Theme { Placed = Theme.DefaultPlacement() }.Normalise();
        Assert.Equal(free.Placed!.Select(r => (r.Pane, r.X, r.W)), free.AsPlaced().Select(r => (r.Pane, r.X, r.W)));
    }

    [Fact]
    public void Hard_to_read_colours_are_named_in_plain_words()
    {
        Assert.Empty(ThemePalette.HardToReadText(BuiltInThemes.DeepSea().Colours));
        var bad = new ThemeColours { Background = "#101010", Panel = "#181818", Text = "#202020", Accent = "#FF7A2F", Accent2 = "#FFD166" };
        var problems = ThemePalette.HardToReadText(bad);
        Assert.Contains("text on the background", problems);
        Assert.DoesNotContain(problems, p => p.Contains(" on Background") || p.Contains("TextPrimary"));
    }

    [Fact]
    public void A_theme_can_carry_a_Big_Screen_section_of_its_own()
    {
        Assert.Null(BuiltInThemes.NeonArcade().BigScreen);
        var theme = new Theme
        {
            Name = "Sofa",
            BigScreen = new BigScreenTheme
            {
                Colours = new ThemeColours { Background = "nope", Accent = "#ffaa00" },
                Fonts = new ThemeFonts { Display = "georgia", Body = "Wingdings" },
                Panes =
                [
                    new() { Pane = BigPaneId.Shelves, X = 30, Y = 2, W = 40, H = 3, Visible = false },
                    new() { Pane = BigPaneId.Hints, X = 0, Y = 30, W = 48, H = 1.5 },
                ],
            },
        }.Normalise();
        var big = theme.BigScreen!;
        Assert.Equal((new ThemeColours().Background, "#FFAA00"), (big.Colours!.Background, big.Colours.Accent));
        Assert.Equal(("Georgia", ThemeFonts.DefaultBody), (big.Fonts!.Display, big.Fonts.Body));
        Assert.Equal([BigPaneId.Shelves, BigPaneId.Hints, BigPaneId.Game, BigPaneId.Tabs], big.Panes!.Select(r => r.Pane));
        var shelves = big.Panes![0];
        Assert.Equal((8d, 2d, 40d, 9.5, true), (shelves.X, shelves.Y, shelves.W, shelves.H, shelves.Visible));
        Assert.Equal(25.5, big.Panes[1].Y);

        using var tmp = new TempDir();
        var store = new ThemeStore(Path.Combine(tmp.Path, "Themes"));
        var saved = store.Copy(theme, "Sofa two");
        var loaded = store.Load(saved.Id);
        Assert.Equal("#FFAA00", loaded.BigScreen!.Colours!.Accent);
        Assert.Equal(4, loaded.BigScreen.Panes!.Count);
        // A copy is its own: changing it leaves the theme it came from alone.
        loaded.BigScreen.Panes[0].X = 0;
        Assert.Equal(8d, theme.BigScreen!.Panes![0].X);
    }

    [Fact]
    public void Themes_are_saved_copied_listed_and_deleted()
    {
        using var tmp = new TempDir();
        var store = new ThemeStore(Path.Combine(tmp.Path, "Themes"));
        Assert.Equal(["neon-arcade", "deep-sea", "ember"], store.List().Select(t => t.Id));
        Assert.Throws<ThemeException>(() => store.Save(store.Load("ember")));
        Assert.Throws<ThemeException>(() => store.Delete("neon-arcade"));

        var mine = store.Copy(store.Load("ember"), "My Ember!");
        Assert.Equal(("my-ember", false, "My Ember!"), (mine.Id, mine.BuiltIn, mine.Name));
        mine.Colours.Accent = "#00FF00";
        mine.Dock(PaneId.Navigation).Edge = PaneEdge.Right;
        mine.Panes[PaneId.Featured] = new() { ["image"] = "screenshot" };
        store.Save(mine);
        var again = store.Load("my-ember");
        Assert.Equal(("#00FF00", PaneEdge.Right, "screenshot"), (again.Colours.Accent, again.Dock(PaneId.Navigation).Edge, again.Option(PaneId.Featured, "image")));
        Assert.Equal("my-ember-2", store.Copy(again, "My Ember").Id);
        Assert.Equal(5, store.List().Count);

        // A file from a newer version, or a broken one, is refused and the default is used instead.
        File.WriteAllText(Path.Combine(store.FolderOf("my-ember-2"), ThemeStore.FileName), """{ "format": 99, "name": "Future" }""");
        var (fallback, problem) = store.LoadOrDefault("my-ember-2");
        Assert.Equal(Theme.DefaultId, fallback.Id);
        Assert.Contains("newer", problem);
        Assert.Equal(4, store.List().Count);
        Assert.NotNull(store.LoadOrDefault(@"..\..\windows").Problem);
        Assert.Null(store.LoadOrDefault(null).Problem);

        store.Delete("my-ember");
        Assert.False(Directory.Exists(store.FolderOf("my-ember")));
    }

    [Fact]
    public void A_theme_travels_as_one_file_and_only_its_pictures_come_in()
    {
        using var tmp = new TempDir();
        var store = new ThemeStore(Path.Combine(tmp.Path, "Themes"));
        var mine = store.Copy(store.Load("deep-sea"), "Sea");
        File.WriteAllBytes(Path.Combine(store.FolderOf(mine.Id), "back.png"), [1, 2, 3]);
        File.WriteAllText(Path.Combine(store.FolderOf(mine.Id), "notes.exe"), "x");
        mine.BackgroundImage = "back.png";
        store.Save(mine);
        var file = Path.Combine(tmp.Path, "sea" + ThemeStore.PackageExtension);
        store.Export(mine, file);
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
        {
            Assert.Equal(["back.png", "theme.json"], zip.Entries.Select(e => e.FullName).Order());
            using (var w = new StreamWriter(zip.CreateEntry("../../escape.png").Open()))
                w.Write("x");
            using (var w = new StreamWriter(zip.CreateEntry("run.bat").Open()))
                w.Write("x");
        }
        var other = new ThemeStore(Path.Combine(tmp.Path, "Other"));
        var brought = other.Import(file);
        Assert.Equal(("sea", "Sea", "back.png", "#2DD4BF"), (brought.Id, brought.Name, brought.BackgroundImage, brought.Colours.Accent));
        Assert.Equal(["back.png", "theme.json"], Directory.EnumerateFiles(other.FolderOf("sea")).Select(Path.GetFileName).Order());
        Assert.Empty(Directory.EnumerateFiles(tmp.Path, "escape.png", SearchOption.AllDirectories));
        File.WriteAllText(file, "not a zip");
        Assert.Throws<ThemeException>(() => other.Import(file));
    }
}
