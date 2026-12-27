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
        // The game list always comes first, down the left, whatever the file said.
        Assert.Equal([PaneId.Navigation, PaneId.Info, PaneId.TitleBar, PaneId.Featured], theme.Layout.Select(d => d.Pane));
        Assert.Equal((PaneEdge.Bottom, 360d), (theme.Dock(PaneId.Info).Edge, theme.Dock(PaneId.Info).Size));
        Assert.Equal((PaneEdge.Top, true, 0d), (theme.Dock(PaneId.TitleBar).Edge, theme.Dock(PaneId.TitleBar).Visible, theme.Dock(PaneId.TitleBar).Size));
        Assert.Equal((PaneEdge.Left, 200d, true), (theme.Dock(PaneId.Navigation).Edge, theme.Dock(PaneId.Navigation).Size, theme.Dock(PaneId.Navigation).Visible));
    }

    [Fact]
    public void A_free_layout_keeps_every_pane_inside_the_grid_and_reports_overlaps()
    {
        Assert.Null(BuiltInThemes.NeonArcade().Placed);
        var start = new Theme { Placed = Theme.DefaultPlacement() }.Normalise();
        Assert.Empty(start.Overlaps());
        Assert.Equal(48 * 27, start.Placed!.Sum(r => r.W * r.H));
        // The game list is not on the canvas: it is always down the left of the window.
        Assert.Null(start.Rect(PaneId.Navigation));
        Assert.True(start.Rect(PaneId.TitleBar)!.IsHorizontal);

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
        Assert.Equal([PaneId.Info, PaneId.Games, PaneId.TitleBar, PaneId.Featured], theme.Placed!.Select(r => r.Pane));
        var info = theme.Rect(PaneId.Info)!;
        Assert.Equal((27.5, 0d, 20.5, 5d), (info.X, info.Y, info.W, info.H));
        var games = theme.Rect(PaneId.Games)!;
        Assert.Equal((18d, 13d, 30d, 14d, true), (games.X, games.Y, games.W, games.H, games.Visible));
        Assert.Contains((PaneId.Info, PaneId.TitleBar), theme.Overlaps());

        using var tmp = new TempDir();
        var store = new ThemeStore(Path.Combine(tmp.Path, "Themes"));
        var saved = store.Copy(start, "Free");
        saved.Rect(PaneId.Info)!.X = 30;
        store.Save(saved);
        Assert.Equal(30, store.Load(saved.Id).Rect(PaneId.Info)!.X);
    }

    [Fact]
    public void A_docked_layout_can_be_read_as_rectangles_for_a_preview()
    {
        // The rectangles are those of the main display: the game list, down the left, is not among them.
        var cells = BuiltInThemes.NeonArcade().AsPlaced(1208, 868);
        Assert.Equal(4, cells.Count);
        Assert.DoesNotContain(cells, r => r.Pane == PaneId.Navigation);
        var games = cells.First(r => r.Pane == PaneId.Games);
        var info = cells.First(r => r.Pane == PaneId.Info);
        // The games fill what the others leave: under the featured pane, left of the info pane.
        Assert.Equal(0d, games.X, 6);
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
    public void A_pane_that_is_away_gives_its_space_to_its_neighbours()
    {
        var classic = Theme.DefaultPlacement();
        PaneRect Of(List<PaneRect> rects, PaneId pane) => rects.First(r => r.Pane == pane);

        // A layout from before the game list was fixed down the left: the others are stretched over the room it leaves.
        List<PaneRect> old =
        [
            new() { Pane = PaneId.Navigation, X = 0, Y = 0, W = 8, H = 27 }, new() { Pane = PaneId.TitleBar, X = 8, Y = 0, W = 40, H = 3 },
            new() { Pane = PaneId.Featured, X = 8, Y = 3, W = 40, H = 10 }, new() { Pane = PaneId.Games, X = 8, Y = 13, W = 30, H = 14 },
            new() { Pane = PaneId.Info, X = 38, Y = 13, W = 10, H = 14 },
        ];
        var noNav = Theme.WithoutNavigation(old);
        Assert.Equal(classic.Select(r => (r.Pane, r.X, r.Y, r.W, r.H)), noNav.Select(r => (r.Pane, r.X, r.Y, r.W, r.H)));
        // One that ran along the top: the others are stretched upwards, and still fill the grid without overlapping.
        List<PaneRect> top =
        [
            new() { Pane = PaneId.Navigation, X = 0, Y = 0, W = 48, H = 3 }, new() { Pane = PaneId.TitleBar, X = 0, Y = 3, W = 48, H = 3 },
            new() { Pane = PaneId.Featured, X = 0, Y = 6, W = 48, H = 9 }, new() { Pane = PaneId.Games, X = 0, Y = 15, W = 36, H = 12 },
            new() { Pane = PaneId.Info, X = 36, Y = 15, W = 12, H = 12 },
        ];
        var fromTop = new Theme { Placed = top }.Normalise();
        Assert.Null(fromTop.Rect(PaneId.Navigation));
        Assert.Empty(fromTop.Problems());
        Assert.Equal(48 * 27, fromTop.Placed!.Sum(r => r.W * r.H));
        // One that was neither: its neighbours take its space.
        List<PaneRect> corner =
        [
            new() { Pane = PaneId.Featured, X = 0, Y = 0, W = 12, H = 27 }, new() { Pane = PaneId.TitleBar, X = 12, Y = 0, W = 36, H = 3 },
            new() { Pane = PaneId.Navigation, X = 40, Y = 3, W = 8, H = 24 }, new() { Pane = PaneId.Games, X = 12, Y = 3, W = 28, H = 15 },
            new() { Pane = PaneId.Info, X = 12, Y = 18, W = 28, H = 9 },
        ];
        var fromCorner = new Theme { Placed = corner }.Normalise();
        Assert.Empty(fromCorner.Problems());
        Assert.Equal(48 * 27, fromCorner.Placed!.Sum(r => r.W * r.H));

        // Machine info away: the games take its place. The featured game away: the two below move up.
        var noInfo = Theme.Reflow(classic, r => r.Pane == PaneId.Info);
        Assert.Equal(48, Of(noInfo, PaneId.Games).W);
        var noFeatured = Theme.Reflow(classic, r => r.Pane == PaneId.Featured);
        Assert.Equal((3d, 24d), (Of(noFeatured, PaneId.Games).Y, Of(noFeatured, PaneId.Games).H));
        Assert.Equal((3d, 24d), (Of(noFeatured, PaneId.Info).Y, Of(noFeatured, PaneId.Info).H));

        // A pane the theme hides is treated the same way, and nothing ends up overlapping.
        var hidden = ThemeLayouts.All.First(a => a.Name == "Games only").Copy();
        var shown = Theme.Reflow(hidden, _ => false);
        Assert.Equal(2, shown.Count);
        Assert.Empty(new Theme { Placed = shown }.Overlaps());
        Assert.Equal(classic.Select(r => (r.X, r.W)), Theme.DefaultPlacement().Select(r => (r.X, r.W)));

        // Two panes away at once: the games take the info pane's place first, and can then take all the
        // space the featured game left. The menu bar never grows thicker to fill a space.
        var two = Theme.Reflow(classic, r => r.Pane is PaneId.Featured or PaneId.Info);
        Assert.Equal((0d, 3d, 48d, 24d), (Of(two, PaneId.Games).X, Of(two, PaneId.Games).Y, Of(two, PaneId.Games).W, Of(two, PaneId.Games).H));
        Assert.Equal(3, Of(two, PaneId.TitleBar).H);
    }

    [Fact]
    public void Panes_know_which_side_of_the_window_they_are_on()
    {
        var theme = new Theme { Placed = Theme.DefaultPlacement() }.Normalise();
        Assert.Equal(PaneEdge.Left, theme.EdgeOf(PaneId.Navigation));
        Assert.Equal(PaneEdge.Top, theme.EdgeOf(PaneId.TitleBar));
        Assert.Equal(PaneEdge.Right, theme.EdgeOf(PaneId.Info));
        Assert.Null(theme.EdgeOf(PaneId.Games));
        Assert.Null(new PaneRect { X = 10, Y = 5, W = 10, H = 10 }.EdgeTouched());
        // A wide pane straight under the menu bar counts as at the top, as the menu bar is part of the frame;
        // touching the right edge with its short end does not put it on the right.
        Assert.Equal(PaneEdge.Top, theme.EdgeOf(PaneId.Featured));
        var docked = BuiltInThemes.NeonArcade();
        Assert.Equal(PaneEdge.Top, docked.EdgeOf(PaneId.Featured));
        Assert.Equal(PaneEdge.Right, docked.EdgeOf(PaneId.Info));
    }

    [Fact]
    public void A_blank_theme_and_the_ready_made_arrangements_are_sound()
    {
        var blank = Theme.Blank("Mine");
        Assert.All(blank.Placed!, r => Assert.False(r.Visible));
        Assert.Contains("Still to be placed", blank.Problems()[0]);
        foreach (var arrangement in ThemeLayouts.All)
        {
            var theme = new Theme { Placed = arrangement.Copy() };
            Assert.Empty(theme.Problems());
            var before = arrangement.Copy();
            theme.Normalise();
            // Nothing in an arrangement needs putting right.
            Assert.Equal(before.Select(r => (r.Pane, r.X, r.Y, r.W, r.H)), theme.Placed!.Select(r => (r.Pane, r.X, r.Y, r.W, r.H)));
        }
        var overlapping = new Theme { Placed = Theme.DefaultPlacement() };
        overlapping.Rect(PaneId.Info)!.X = 30;
        Assert.Contains("lie over each other", overlapping.Problems()[0]);

        // The classic docked layout turns into the same rectangles on the grid.
        var snapped = BuiltInThemes.NeonArcade().AsSnapped(1208, 868);
        Assert.Empty(new Theme { Placed = snapped }.Overlaps());
        Assert.Equal(48 * 27, snapped.Sum(r => r.W * r.H));
    }

    [Fact]
    public void Pane_options_and_a_background_picture_are_kept()
    {
        using var tmp = new TempDir();
        var store = new ThemeStore(Path.Combine(tmp.Path, "Themes"));
        var id = store.Reserve("With options");
        Assert.DoesNotContain(store.List(), t => t.Id == id);
        var picture = Path.Combine(tmp.Path, "stars.PNG");
        File.WriteAllBytes(picture, [1, 2, 3]);
        var theme = new Theme { Id = id, Name = "With options" };
        theme.Panes[PaneId.Featured] = new() { [Theme.PictureOption] = "box", [Theme.SavesOption] = "hide" };
        theme.BackgroundImage = store.AddPicture(id, picture);
        var unused = store.AddPicture(id, picture);
        store.Save(theme);
        store.TidyPictures(theme);

        var loaded = store.Load(id);
        Assert.Equal("box", loaded.Option(PaneId.Featured, Theme.PictureOption));
        Assert.Equal("hide", loaded.Option(PaneId.Featured, Theme.SavesOption));
        Assert.True(File.Exists(Path.Combine(store.FolderOf(id), loaded.BackgroundImage)));
        Assert.False(File.Exists(Path.Combine(store.FolderOf(id), unused)));
        Assert.Throws<ThemeException>(() => store.AddPicture(id, Path.Combine(tmp.Path, "notes.txt")));
    }

    [Fact]
    public void An_AI_design_is_checked_before_it_changes_a_theme()
    {
        // The schema names every font and arrangement the AI may answer with.
        Assert.Contains("Featured game down the left", ThemeDesignPrompt.Schema);
        Assert.DoesNotContain("Navigation", ThemeDesignPrompt.Schema);
        Assert.Contains("Georgia", ThemeDesignPrompt.Schema);
        var theme = new Theme { Placed = Theme.DefaultPlacement() };
        Assert.Contains("background " + theme.Colours.Background, ThemeDesignPrompt.System(theme, false, [new DesignTurn("darker", "Made it darker.")]));
        Assert.DoesNotContain("LAYOUT", ThemeDesignPrompt.System(theme, true, []));

        // A reply wrapped in a code fence is still read; "keep" and null leave things alone.
        var design = ThemeDesignPrompt.Parse("""
            ```json
            {"summary":"Warm colours.","background":"#201008","panel":null,"text":"not a colour","accent":"ff8800","accent2":null,
             "display_font":"georgia","body_font":"keep","arrangement":"Machine info on the left","panes":[],
             "featured_picture":"box","save_states":"hide"}
            ```
            """);
        theme.Colours.Overrides["Hover"] = "#123456";
        var text = theme.Colours.Text;
        var (changed, notes) = ThemeDesignPrompt.Apply(design, theme, theme.Colours, theme.Fonts, layout: true);
        Assert.True(changed);
        Assert.Empty(notes);
        Assert.Equal(("#201008", "#FF8800", text), (theme.Colours.Background, theme.Colours.Accent, theme.Colours.Text));
        Assert.Empty(theme.Colours.Overrides);
        Assert.Equal(("Georgia", ThemeFonts.DefaultBody), (theme.Fonts.Display, theme.Fonts.Body));
        Assert.Equal(PaneEdge.Left, theme.EdgeOf(PaneId.Info));
        Assert.Equal(("box", "hide"), (theme.Option(PaneId.Featured, Theme.PictureOption), theme.Option(PaneId.Featured, Theme.SavesOption)));
        Assert.Empty(theme.Problems());

        // The same answer again changes nothing.
        Assert.False(ThemeDesignPrompt.Apply(design, theme, theme.Colours, theme.Fonts, layout: true).Changed);

        // A layout of its own with panes over each other is refused, and the panes stay put.
        var kept = theme.Placed!.Select(r => (r.X, r.Y, r.W, r.H)).ToList();
        var bad = ThemeDesignPrompt.Parse("""
            {"summary":"x","arrangement":"custom","panes":[
              {"pane":"Info","x":0,"y":0,"w":10,"h":27,"visible":true},
              {"pane":"TitleBar","x":10,"y":0,"w":38,"h":3,"visible":true},
              {"pane":"Games","x":4,"y":3,"w":44,"h":24,"visible":true}]}
            """);
        (changed, notes) = ThemeDesignPrompt.Apply(bad, theme, theme.Colours, theme.Fonts, layout: true);
        Assert.False(changed);
        Assert.Single(notes);
        Assert.Equal(kept, theme.Placed!.Select(r => (r.X, r.Y, r.W, r.H)).ToList());

        // A sound one is used: off-grid numbers are snapped, and panes left out are hidden.
        var good = ThemeDesignPrompt.Parse("""
            {"summary":"x","arrangement":"custom","panes":[
              {"pane":"TitleBar","x":0,"y":0,"w":48,"h":3,"visible":true},
              {"pane":"Info","x":0,"y":3,"w":8.2,"h":24,"visible":true},
              {"pane":"Games","x":8,"y":3,"w":40,"h":24,"visible":true}]}
            """);
        (changed, notes) = ThemeDesignPrompt.Apply(good, theme, theme.Colours, theme.Fonts, layout: true);
        Assert.True(changed);
        Assert.Equal(8, theme.Rect(PaneId.Info)!.W);
        Assert.False(theme.Rect(PaneId.Featured)!.Visible);
        Assert.Empty(theme.Problems());

        // On Big Screen only colours and fonts are taken.
        var big = new Theme { Placed = Theme.DefaultPlacement() };
        var own = big.Colours.Clone();
        ThemeDesignPrompt.Apply(design, big, own, big.Fonts.Clone(), layout: false);
        Assert.Equal("#201008", own.Background);
        Assert.Equal(PaneEdge.Left, big.EdgeOf(PaneId.Navigation));
        Assert.Throws<ThemeDesignException>(() => ThemeDesignPrompt.Parse("sorry, no"));
    }

    [Fact]
    public void Themes_are_saved_copied_listed_and_deleted()
    {
        using var tmp = new TempDir();
        var store = new ThemeStore(Path.Combine(tmp.Path, "Themes"));
        Assert.Equal(BuiltInThemes.All.Select(t => t.Id), store.List().Select(t => t.Id));
        Assert.Equal(["neon-arcade", "deep-sea", "ember"], store.List().Take(3).Select(t => t.Id));
        Assert.Throws<ThemeException>(() => store.Save(store.Load("ember")));
        Assert.Throws<ThemeException>(() => store.Delete("neon-arcade"));

        var mine = store.Copy(store.Load("ember"), "My Ember!");
        Assert.Equal(("my-ember", false, "My Ember!"), (mine.Id, mine.BuiltIn, mine.Name));
        mine.Colours.Accent = "#00FF00";
        mine.Dock(PaneId.Info).Edge = PaneEdge.Bottom;
        mine.Panes[PaneId.Featured] = new() { ["image"] = "screenshot" };
        store.Save(mine);
        var again = store.Load("my-ember");
        Assert.Equal(("#00FF00", PaneEdge.Bottom, "screenshot"), (again.Colours.Accent, again.Dock(PaneId.Info).Edge, again.Option(PaneId.Featured, "image")));
        Assert.Equal("my-ember-2", store.Copy(again, "My Ember").Id);
        Assert.Equal(BuiltInThemes.All.Count + 2, store.List().Count);

        // A file from a newer version, or a broken one, is refused and the default is used instead.
        File.WriteAllText(Path.Combine(store.FolderOf("my-ember-2"), ThemeStore.FileName), """{ "format": 99, "name": "Future" }""");
        var (fallback, problem) = store.LoadOrDefault("my-ember-2");
        Assert.Equal(Theme.DefaultId, fallback.Id);
        Assert.Contains("newer", problem);
        Assert.Equal(BuiltInThemes.All.Count + 1, store.List().Count);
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
