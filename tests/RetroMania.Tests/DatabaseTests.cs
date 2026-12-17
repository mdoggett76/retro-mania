using RetroMania.Core.Data;

namespace RetroMania.Tests;

public class DatabaseTests
{
    [Fact]
    public void Records_play_time_and_favourites()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "games", "Z:\\", false);
        var game = new GameRecord { PlatformId = "nes", Title = "Night Raid", SortTitle = "night raid" };
        db.AddGames([(game, [new GameFileRecord { RootId = root.Id, RelativePath = "night.nes", Size = 10 }])]);

        db.RecordPlay(game.Id, DateTime.UtcNow, 125, "RetroArch");
        db.SetFavourite(game.Id, true);

        var g = db.GetGame(game.Id)!;
        Assert.Equal(1, g.PlayCount);
        Assert.Equal(125, g.PlaySeconds);
        Assert.True(g.IsFavourite);
        Assert.Equal(game.Id, db.GetLastPlayed()?.Id);
        Assert.Single(db.QueryGames(new GameQuery(Section: LibrarySection.Favourites)));
        Assert.Equal(root.Id, g.PrimaryRootId);
    }

    [Fact]
    public void An_empty_library_can_be_queried()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));

        Assert.Empty(db.GetPlatformCounts());
        Assert.Empty(db.QueryGames(new GameQuery()));
        Assert.Empty(db.GetRoots());
        Assert.Null(db.GetLastPlayed());
        Assert.Equal(0, db.CountGames(new GameQuery()));
    }

    [Fact]
    public void Root_is_found_again_by_volume_serial_after_a_drive_letter_change()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var first = db.GetOrCreateRoot("ABCD1234", "ROMS", "", "E:\\", false);
        var second = db.GetOrCreateRoot("ABCD1234", "ROMS", "", "G:\\", false);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal("G:\\", Assert.Single(db.GetRoots()).LastDriveRoot);
    }

    [Theory]
    [InlineData("sonic hedge", "\"sonic\"* \"hedge\"*")]
    [InlineData("  ", null)]
    [InlineData("r-type", "(\"rtype\"* OR (\"r\"* AND \"type\"*))")]
    public void Search_text_becomes_a_prefix_query(string input, string? expected)
    {
        Assert.Equal(expected, LibraryDatabase.ToFtsQuery(input));
    }
}
