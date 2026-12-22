using RetroMania.Core.Data;
using RetroMania.Core.Library;
using RetroMania.Core.Platforms;

namespace RetroMania.Tests;

public class SmartFixTests
{
    /// <summary>A library on a real folder: every game's file is written unless its name starts with "gone".</summary>
    private static LibraryDatabase Library(TempDir tmp, params (string Platform, string File, string Title)[] games)
    {
        var roms = Path.Combine(tmp.Path, "roms");
        Directory.CreateDirectory(roms);
        var db = new LibraryDatabase(new AppPaths(tmp.Path).Database);
        var split = Volumes.Split(roms)!.Value;
        var root = db.GetOrCreateRoot(split.Volume.Serial, split.Volume.Label, split.PathOnVolume, split.Volume.DriveRoot, false);
        foreach (var (platform, file, title) in games)
        {
            if (!file.StartsWith("gone", StringComparison.Ordinal))
                File.WriteAllText(Path.Combine(roms, file), "x");
            var g = new GameRecord { PlatformId = platform, Title = title, SortTitle = title.ToLowerInvariant(), Region = "Europe" };
            db.AddGames([(g, [new GameFileRecord { RootId = root.Id, RelativePath = file, Size = 1 }])]);
        }
        return db;
    }

    private static SmartFix Fix(LibraryDatabase db, Func<string, IReadOnlyList<string>>? bios = null, Func<PlatformInfo, string?>? emulator = null) =>
        new(db, new RootResolver(db), new DuplicateOptions(false), bios ?? (_ => []), emulator ?? (_ => null));

    [Fact]
    public void A_scan_finds_each_kind_of_problem_and_changes_nothing()
    {
        using var tmp = new TempDir();
        var db = Library(tmp,
            ("amiga", "Allo (Europe) (Disk 1).ipf", "Allo"),
            ("amiga", "Allo (Europe) (Disk 2).ipf", "Allo"),
            ("nes", "Contra (E).nes", "Contra"),
            ("nes", "Contra (E) [b1].nes", "Contra"),
            ("nes", "gone Zelda (E).nes", "Zelda"),
            ("cd32", "data.cue", "data"),
            ("psx", "Wipeout (Europe).chd", "Wipeout"));

        var found = Fix(db, id => id == "psx" ? ["PlayStation BIOS"] : [], p => p.Id == "cd32" ? "RetroArch has no core installed for it" : null).Scan();

        Assert.Equal(
            [SmartFix.Split, SmartFix.Copies, SmartFix.Info, SmartFix.Media, SmartFix.Gone, SmartFix.Emulators, SmartFix.Bios, SmartFix.Unnamed],
            found.Select(f => f.Id));
        Assert.Equal(1, found.Single(f => f.Id == SmartFix.Gone).Count);
        Assert.Contains("Zelda", found.Single(f => f.Id == SmartFix.Gone).Examples[0], StringComparison.Ordinal);
        Assert.Contains("PlayStation BIOS", found.Single(f => f.Id == SmartFix.Bios).Examples[0], StringComparison.Ordinal);
        Assert.False(found.Single(f => f.Id == SmartFix.Bios).CanFix);
        Assert.False(found.Single(f => f.Id == SmartFix.Unnamed).CanFix);
        Assert.True(found.Single(f => f.Id == SmartFix.Split).CanFix);
        Assert.Equal(7, db.QueryGames(new GameQuery()).Count);
    }

    [Fact]
    public void Fixes_join_disks_remove_copies_and_drop_entries_whose_files_are_gone_without_touching_files()
    {
        using var tmp = new TempDir();
        var db = Library(tmp,
            ("amiga", "Allo (Europe) (Disk 1).ipf", "Allo"),
            ("amiga", "Allo (Europe) (Disk 2).ipf", "Allo"),
            ("nes", "Contra (E).nes", "Contra"),
            ("nes", "Contra (E) [b1].nes", "Contra"),
            ("nes", "gone Zelda (E).nes", "Zelda"));
        var fix = Fix(db);
        fix.Scan();

        Assert.Contains("1", fix.Apply(SmartFix.Split), StringComparison.Ordinal);
        Assert.Contains("1 duplicate copy", fix.Apply(SmartFix.Copies), StringComparison.Ordinal);
        Assert.Contains("1 game", fix.Apply(SmartFix.Gone), StringComparison.Ordinal);

        Assert.Equal(["Allo", "Contra"], db.QueryGames(new GameQuery()).Select(g => g.Title).Order());
        Assert.Equal(4, Directory.GetFiles(Path.Combine(tmp.Path, "roms")).Length);
        Assert.DoesNotContain(fix.Scan(), f => f.Id is SmartFix.Split or SmartFix.Copies or SmartFix.Gone);
    }

    /// <summary>Marks the only game as looked up with nothing found.</summary>
    private static void NotFound(LibraryDatabase db)
    {
        var game = db.QueryGames(new GameQuery()).Single();
        game.MetaState = 2;
        db.SaveMetadata(game, []);
    }

    [Fact]
    public void A_tidy_library_has_nothing_to_fix_but_missing_info()
    {
        using var tmp = new TempDir();
        var db = Library(tmp, ("nes", "Contra (E).nes", "Contra"));

        Assert.Equal([SmartFix.Info, SmartFix.Media], Fix(db).Scan().Select(f => f.Id));
        // Not looked up yet, so there is nothing to queue again.
        Assert.Contains("already waiting", Fix(db).Apply(SmartFix.Info), StringComparison.Ordinal);
        NotFound(db);
        Assert.Contains("1 game", Fix(db).Apply(SmartFix.Info), StringComparison.Ordinal);
        NotFound(db);
        Assert.Contains("1 game", Fix(db).Apply(SmartFix.Media), StringComparison.Ordinal);
    }
}
