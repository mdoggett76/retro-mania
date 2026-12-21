using RetroMania.Core.Data;
using RetroMania.Core.Library;

namespace RetroMania.Tests;

public class DuplicateTests
{
    private static (LibraryDatabase Db, long Root) Library(TempDir tmp, params (string Platform, string File, string Title, string? Region, bool Favourite)[] games)
    {
        var db = new LibraryDatabase(new AppPaths(tmp.Path).Database);
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", tmp.Path + Path.DirectorySeparatorChar, false);
        foreach (var (platform, file, title, region, favourite) in games)
        {
            var g = new GameRecord { PlatformId = platform, Title = title, SortTitle = title.ToLowerInvariant(), Region = region };
            db.AddGames([(g, [new GameFileRecord { RootId = root.Id, RelativePath = file, Size = 1 }])]);
            if (favourite)
                db.SetFavourite(g.Id, true);
        }
        return (db, root.Id);
    }

    private static readonly (string, string, string, string?, bool)[] DuckTales =
    [
        ("nes", "DuckTales (U) [!].nes", "DuckTales", "USA", false),
        ("nes", "DuckTales (E) [!].nes", "DuckTales", "Europe", false),
        ("nes", "DuckTales (U) (Beta-1989.05.25) [!].nes", "DuckTales", "USA", false),
        ("nes", "DuckTales (U) [Hack angrylion (06.11.2008)] (POGOv1).nes", "DuckTales]", "U", false),
        ("nes", "DuckTales (E) [Hack angrylion (06.09.2009)] (POGOv1).nes", "DuckTales]", "E", false),
        ("snes", "DuckTales (U).sfc", "DuckTales", "USA", false),
        ("nes", "Contra (U) [!].nes", "Contra", "USA", false),
    ];

    [Fact]
    public void Keeps_the_best_copy_for_each_region()
    {
        using var tmp = new TempDir();
        var (db, _) = Library(tmp, DuckTales);
        var groups = Duplicates.Find(db, new DuplicateOptions(KeepRegions: true));

        Assert.Equal(2, groups.Count);
        var usa = Assert.Single(groups, g => g.Keep.Region == "USA");
        Assert.Equal(2, usa.Remove.Count); // the beta and the hack
        var europe = Assert.Single(groups, g => g.Keep.Region == "Europe");
        Assert.Equal("E", Assert.Single(europe.Remove).Region);
    }

    [Fact]
    public void Keeps_one_copy_in_the_preferred_region_and_never_a_favourite()
    {
        using var tmp = new TempDir();
        var (db, _) = Library(tmp, DuckTales);
        var group = Assert.Single(Duplicates.Find(db, new DuplicateOptions(KeepRegions: false, PreferredRegion: "USA")));
        Assert.Equal("USA", group.Keep.Region);
        Assert.Equal(4, group.Remove.Count);
        Assert.Equal("Europe", Assert.Single(Duplicates.Find(db, new DuplicateOptions(false, "Europe"))).Keep.Region);

        // A favourite hack stays, beside the best copy.
        var hack = db.GetGamesForDuplicates("nes").First(g => g.FirstFile!.Contains("Hack angrylion (06.11"));
        db.SetFavourite(hack.Game.Id, true);
        var withFavourite = Assert.Single(Duplicates.Find(db, new DuplicateOptions(false, "USA")));
        Assert.DoesNotContain(withFavourite.Remove, r => r.Id == hack.Game.Id);
    }

    [Fact]
    public void Removed_copies_are_skipped_by_imports_and_can_come_back()
    {
        using var tmp = new TempDir();
        var (db, root) = Library(tmp, DuckTales);
        Assert.Equal(3, Duplicates.Run(db, new DuplicateOptions(KeepRegions: true)));
        Assert.Equal(4, db.CountGames(new GameQuery()));
        Assert.Equal(3, db.CountRemovedGames());
        Assert.Contains(LibraryDatabase.FileKey(root, "DuckTales (U) (Beta-1989.05.25) [!].nes"), db.GetKnownFileKeys());
        Assert.Empty(Duplicates.Find(db, new DuplicateOptions(true)));

        Assert.Equal(3, db.RestoreRemovedGames());
        Assert.Equal(7, db.CountGames(new GameQuery()));
        Assert.Equal(0, db.CountRemovedGames());
    }

    [Fact]
    public void Disks_and_different_games_with_one_title_are_not_duplicates()
    {
        using var tmp = new TempDir();
        var (db, _) = Library(tmp,
            ("amiga", "King's Quest V (Europe) (Game Disk 1).ipf", "King's Quest V", "Europe", false),
            ("amiga", "King's Quest V (Europe) (Game Disk 2).ipf", "King's Quest V", "Europe", false),
            ("c64", "Pac-Mania (Grandslam, 1988, C64).rp9", "Pac-Mania", null, false),
            ("c64", "Pacmania (Mr. Chip, 1983, C64).rp9", "Pacmania", null, false),
            ("arcade", "sf2.zip", "Street Fighter II", null, false),
            ("arcade", "sf2ua.zip", "Street Fighter II", null, false));
        Assert.Empty(Duplicates.Find(db, new DuplicateOptions(false)));
    }

    [Fact]
    public void The_same_game_from_two_sources_is_left_for_the_user_to_choose()
    {
        using var tmp = new TempDir();
        var (db, _) = Library(tmp,
            ("c64", "Paradroid (Hewson, 1985, C64).rp9", "Paradroid", null, false),
            ("c64", "Paradroid (1985)(Hewson).d64", "Paradroid", null, false),
            ("c64", "Uridium (Hewson, 1986, C64).rp9", "Uridium", null, false),
            ("c64", "Uridium.d64", "Uridium", null, false),
            ("amiga", "Lemmings (Psygnosis, 1991, Amiga).rp9", "Lemmings", null, false),
            ("amiga", "Lemmings (1991)(Psygnosis).adf", "Lemmings", null, true),
            ("c64", "Elite.d64", "Elite", null, false));

        // The automatic pass never chooses between sources.
        Assert.Empty(Duplicates.Find(db, new DuplicateOptions(false)));

        var conflicts = Duplicates.FindAcrossSources(db);
        Assert.Equal(["Lemmings", "Paradroid", "Uridium"], conflicts.Select(c => c.Title));
        var paradroid = conflicts[1];
        Assert.Equal(["C64 Forever", Duplicates.OrdinarySource], paradroid.Sources.Select(s => s.Source));
        Assert.Equal(paradroid.SourcesKey, conflicts[2].SourcesKey);
        Assert.NotEqual(paradroid.SourcesKey, conflicts[0].SourcesKey);

        Assert.Equal(1, Duplicates.KeepSource(db, paradroid, "C64 Forever"));
        Assert.EndsWith(".rp9", db.GetFiles(db.QueryGames(new GameQuery(PlatformId: "c64", Search: "Paradroid")).Single().Id)[0].RelativePath);
        // A favourite stays even when the other source is kept.
        Assert.Equal(0, Duplicates.KeepSource(db, conflicts[0], "Amiga Forever"));
        Assert.Equal(2, db.QueryGames(new GameQuery(PlatformId: "amiga")).Count);
        Assert.Equal(["Uridium"], Duplicates.FindAcrossSources(db, "c64").Select(c => c.Title));
    }

    [Fact]
    public void Games_filed_once_for_each_disk_are_joined_and_copies_are_not()
    {
        using var tmp = new TempDir();
        var (db, _) = Library(tmp,
            ("amiga", "A-Train (Europe) (v1.01) (Hi-Res Disk).ipf", "A-Train", "Europe", false),
            ("amiga", "A-Train (Europe) (v1.01) (Lo-Res Disk).ipf", "A-Train", "Europe", false),
            ("amiga", "Allo (Europe) (Alt 1) (Disk 1).ipf", "Allo", "Europe", false),
            ("amiga", "Allo (Europe) (Alt 1) (Disk 2).ipf", "Allo", "Europe", true),
            // The same disk twice is a copy, not a split game.
            ("amiga", "Zool (Europe) (Disk 1).ipf", "Zool", "Europe", false),
            ("amiga", "Zool (Europe) (Disk 1).adf", "Zool", "Europe", false),
            ("amiga", "Lemmings (Europe).ipf", "Lemmings", "Europe", false));

        var split = Duplicates.FindSplitDisks(db, "amiga");

        Assert.Equal(["A-Train", "Allo"], split.Select(g => g.Title));
        Assert.Equal(2, Duplicates.JoinSplitDisks(db, split));
        var games = db.QueryGames(new GameQuery(PlatformId: "amiga"));
        Assert.Equal(5, games.Count);
        var allo = Assert.Single(games, g => g.Title == "Allo");
        Assert.True(allo.IsFavourite);
        Assert.Equal(["Allo (Europe) (Alt 1) (Disk 1).ipf", "Allo (Europe) (Alt 1) (Disk 2).ipf"], db.GetFiles(allo.Id).Select(f => f.RelativePath));
        Assert.Equal([2, 50], db.GetFiles(Assert.Single(games, g => g.Title == "A-Train").Id).Select(f => f.DiscNumber ?? 0));
        Assert.Empty(Duplicates.FindSplitDisks(db, "amiga"));
    }

    [Theory]
    [InlineData("Disk 2", 2)]
    [InlineData("Disk 1 - Intro Disk", 1)]
    [InlineData("Disk B", 2)]
    [InlineData("Boot Disk", 1)]
    [InlineData("Levels Disk", 50)]
    [InlineData("HD Installer and AP2 Hints", 90)]
    [InlineData("Demo Disk", null)]
    [InlineData("Europe", null)]
    public void Disk_tags_are_read_with_or_without_a_number(string tag, int? disc) =>
        Assert.Equal(disc, RetroMania.Core.Import.GameName.DiscOf(tag));
}
