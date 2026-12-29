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
    public void Games_set_aside_by_a_cancelled_download_go_back_in_the_queue()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        foreach (var title in new[] { "One", "Two" })
            db.AddGames([(new GameRecord { PlatformId = "snes", Title = title, SortTitle = title }, [new GameFileRecord { RootId = root.Id, RelativePath = title + ".sfc", Size = 1 }])]);

        Assert.Equal(2, db.SkipPendingMetadata());
        Assert.Equal((0, 2), (db.GetMetadataCountsWithSkipped().Pending, db.GetMetadataCountsWithSkipped().Skipped));
        Assert.Equal(2, db.ResumeSkippedMetadata());
        Assert.Equal((2, 0), (db.GetMetadataCountsWithSkipped().Pending, db.GetMetadataCountsWithSkipped().Skipped));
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
    [InlineData("sonic", "\"sonic\"*")]
    [InlineData("sonic hedge", "(\"sonic\"* AND \"hedge\"*) OR (\"sonichedge\"*)")]
    [InlineData("  ", null)]
    [InlineData("r-type", "(\"rtype\"* OR (\"r\"* AND \"type\"*))")]
    public void Search_text_becomes_a_prefix_query(string input, string? expected)
    {
        Assert.Equal(expected, LibraryDatabase.ToFtsQuery(input));
    }

    [Fact]
    public void Games_missing_chosen_media_are_queued_again()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "games", "Z:\\", false);
        var full = new GameRecord { PlatformId = "nes", Title = "Full", SortTitle = "full" };
        var partial = new GameRecord { PlatformId = "nes", Title = "Partial", SortTitle = "partial" };
        db.AddGames([(full, [new GameFileRecord { RootId = root.Id, RelativePath = "a.nes", Size = 1 }]),
                     (partial, [new GameFileRecord { RootId = root.Id, RelativePath = "b.nes", Size = 1 }])]);
        var ids = db.GetGameIds().Select(g => g.Id).ToList();
        foreach (var id in ids)
        {
            var g = db.GetGame(id)!;
            g.MetaState = MetadataState.Done;
            db.SaveMetadata(g, [new MediaRecord { Type = MediaType.BoxFront, File = "x", Source = "t" }]);
        }
        db.SaveMedia(ids[0], [new MediaRecord { Type = MediaType.Video, File = "v", Source = "t" }]);

        Assert.Equal(1, db.RequeueGamesMissingMedia([MediaType.BoxFront, MediaType.Video]));
        Assert.Equal(MetadataState.Pending, db.GetGame(ids[1])!.MetaState);
        Assert.Equal(MetadataState.Done, db.GetGame(ids[0])!.MetaState);
    }
}
