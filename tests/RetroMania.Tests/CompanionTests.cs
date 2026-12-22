using RetroMania.Core.Companion;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.Tests;

public class CompanionTests
{
    [Fact]
    public void Every_machine_has_a_guide_that_says_how_to_open_the_panel()
    {
        foreach (var platform in PlatformCatalog.All.Where(p => !p.IsReading))
        {
            var guide = CompanionGuide.For(platform);
            Assert.Contains(guide.Shortcuts, s => s.Contains(CompanionGuide.PadShortcut, StringComparison.Ordinal));
            // A machine Retro Mania emulates always has something to say about its controls.
            if (platform.Emulator != EmulatorKind.Store)
                Assert.True(guide.Controls.Count > 0 || guide.ControlsNote is not null, platform.Id);
        }
    }

    [Fact]
    public void The_CD32_guide_says_which_button_is_play_and_how_arcade_ports_start()
    {
        var guide = CompanionGuide.For(PlatformCatalog.Get("cd32"));

        Assert.Contains(guide.Controls, c => c.Pad == "Menu" && c.Does.StartsWith("Play", StringComparison.Ordinal));
        Assert.Contains(guide.Starting, s => s.Contains("coin", StringComparison.Ordinal));
    }

    [Fact]
    public void A_store_game_is_not_told_about_emulator_shortcuts()
    {
        var guide = CompanionGuide.For(PlatformCatalog.Get("steam"));

        Assert.Empty(guide.Controls);
        Assert.DoesNotContain(guide.Shortcuts, s => s.Contains("RetroArch", StringComparison.Ordinal));
    }

    [Fact]
    public void Notes_and_a_manual_are_kept_per_game_and_go_when_the_game_does()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        db.AddGames([(new GameRecord { PlatformId = "cd32", Title = "Ghosts and Goblins", SortTitle = "ghosts and goblins" },
            [new GameFileRecord { RootId = root.Id, RelativePath = "data.cue", Size = 1 }])]);
        var id = db.QueryGames(new GameQuery()).Single().Id;

        Assert.Equal((null, null), db.GetGameNote(id));

        db.SaveGameNote(id, "  Fire for a coin, then up to start.  ", "C:\\Manuals\\gng.pdf");
        Assert.Equal(("Fire for a coin, then up to start.", "C:\\Manuals\\gng.pdf"), db.GetGameNote(id));

        db.SaveGameNote(id, "", null);
        Assert.Equal((null, null), db.GetGameNote(id));
    }
}
