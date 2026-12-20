using RetroMania.Core.Data;
using RetroMania.Core.Library;

namespace RetroMania.Tests;

public class LibraryMoveTests
{
    private static (AppPaths Paths, LibraryDatabase Db, GameRecord Game) Library(TempDir tmp)
    {
        var paths = new AppPaths(Path.Combine(tmp.Path, "Old"));
        var db = new LibraryDatabase(paths.Database);
        // One folder of games on the user's own drive, and one kept inside the library.
        var own = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        var inside = Path.Combine(paths.DataFolder, "Collections", "C64 Dreams");
        Directory.CreateDirectory(inside);
        var vol = Volumes.Identify(inside)!;
        var kept = db.GetOrCreateRoot(vol.Serial, vol.Label, Path.GetRelativePath(vol.DriveRoot, inside), vol.DriveRoot, false);
        var game = new GameRecord { PlatformId = "nes", Title = "Night Raid", SortTitle = "night raid" };
        db.AddGames([
            (game, [new GameFileRecord { RootId = own.Id, RelativePath = "night.nes", Size = 10 }]),
            (new GameRecord { PlatformId = "c64", Title = "Boulder", SortTitle = "boulder" }, [new GameFileRecord { RootId = kept.Id, RelativePath = "boulder.d64", Size = 3 }]),
        ]);
        db.SetSetting("emulator.pcsx2.folder", Path.Combine(paths.DataFolder, "emulators", "PCSX2"));
        db.SetSetting("ui.listView", "true");
        File.WriteAllText(Path.Combine(inside, "boulder.d64"), "d64");
        Directory.CreateDirectory(Path.Combine(paths.DataFolder, "media", "nes"));
        File.WriteAllText(Path.Combine(paths.DataFolder, "media", "nes", "box.png"), "picture");
        Directory.CreateDirectory(Path.Combine(paths.DataFolder, "states", "empty"));
        Directory.CreateDirectory(Path.Combine(paths.DataFolder, "temp"));
        File.WriteAllText(Path.Combine(paths.DataFolder, "temp", "scrap.bin"), "scrap");
        var inis = Directory.CreateDirectory(Path.Combine(paths.DataFolder, "emulators", "PCSX2", "inis")).FullName;
        File.WriteAllText(Path.Combine(inis, "PCSX2.ini"), $"[Folders]\nBios = {paths.DataFolder}\\bios\nOther = C:\\Elsewhere\n");
        File.WriteAllText(Path.Combine(inis, "paths.json"), $"{{\"saves\":\"{paths.DataFolder.Replace("\\", "\\\\")}\\\\states\"}}");
        return (paths, db, game);
    }

    [Fact]
    public async Task A_library_with_games_moves_whole_and_its_saved_paths_follow()
    {
        using var tmp = new TempDir();
        var (paths, db, game) = Library(tmp);
        var target = Path.Combine(tmp.Path, "Bigger drive", "Library");
        var seen = new List<MoveProgress>();

        var result = await LibraryMove.CopyAsync(paths, db, target, new Progress<MoveProgress>(seen.Add), CancellationToken.None);

        Assert.Equal(target, result.Target);
        Assert.Empty(result.Skipped);
        Assert.Equal("picture", File.ReadAllText(Path.Combine(target, "media", "nes", "box.png")));
        Assert.Equal("d64", File.ReadAllText(Path.Combine(target, "Collections", "C64 Dreams", "boulder.d64")));
        Assert.True(Directory.Exists(Path.Combine(target, "states", "empty")));
        Assert.False(Directory.Exists(Path.Combine(target, "temp")));

        // The old library is untouched and still opens.
        Assert.True(File.Exists(Path.Combine(paths.DataFolder, "media", "nes", "box.png")));
        Assert.Equal(Path.Combine(paths.DataFolder, "emulators", "PCSX2"), db.GetSetting("emulator.pcsx2.folder"));
        Assert.Null(db.GetSetting(LibraryMove.MovedFromSetting));

        var moved = new LibraryDatabase(Path.Combine(target, "library.db"));
        Assert.Equal(2, moved.CountGames(new GameQuery()));
        Assert.Equal(Path.Combine(target, "emulators", "PCSX2"), moved.GetSetting("emulator.pcsx2.folder"));
        Assert.Equal("true", moved.GetSetting("ui.listView"));
        Assert.Equal(paths.DataFolder, moved.GetSetting(LibraryMove.MovedFromSetting));
        var roots = moved.GetRoots();
        // Games on the user's own drive stay where they are; the folder inside the library follows it.
        Assert.Contains(roots, r => r.VolumeSerial == "ABCD1234" && r.PathOnVolume == "Games");
        Assert.Contains(roots, r => string.Equals(Path.Combine(r.LastDriveRoot, r.PathOnVolume), Path.Combine(target, "Collections", "C64 Dreams"), StringComparison.OrdinalIgnoreCase));
        var resolver = new RootResolver(moved);
        Assert.Contains(moved.QueryGames(new GameQuery(PlatformId: "c64")).SelectMany(g => moved.GetFiles(g.Id)),
            f => string.Equals(resolver.Resolve(f), Path.Combine(target, "Collections", "C64 Dreams", "boulder.d64"), StringComparison.OrdinalIgnoreCase));

        var ini = File.ReadAllText(Path.Combine(target, "emulators", "PCSX2", "inis", "PCSX2.ini"));
        Assert.Contains($"Bios = {target}\\bios", ini);
        Assert.Contains("Other = C:\\Elsewhere", ini);
        Assert.Contains(target.Replace("\\", "\\\\") + "\\\\states", File.ReadAllText(Path.Combine(target, "emulators", "PCSX2", "inis", "paths.json")));

        // Once the user is happy, the old copy can go; the one in use can't.
        Assert.Throws<IOException>(() => LibraryMove.DeleteOld(target, target));
        Assert.Throws<IOException>(() => LibraryMove.DeleteOld(tmp.Path, target));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        LibraryMove.DeleteOld(paths.DataFolder, target);
        Assert.False(Directory.Exists(paths.DataFolder));
        Assert.True(File.Exists(Path.Combine(target, "library.db")));
    }

    [Fact]
    public async Task A_move_that_cannot_happen_or_is_stopped_changes_nothing()
    {
        using var tmp = new TempDir();
        var (paths, db, _) = Library(tmp);

        Assert.NotNull(LibraryMove.Problem(paths.DataFolder, paths.DataFolder));
        Assert.NotNull(LibraryMove.Problem(paths.DataFolder, Path.Combine(paths.DataFolder, "media", "New")));
        Assert.NotNull(LibraryMove.Problem(paths.DataFolder, tmp.Path));
        var full = Directory.CreateDirectory(Path.Combine(tmp.Path, "Full")).FullName;
        File.WriteAllText(Path.Combine(full, "mine.txt"), "keep me");
        Assert.NotNull(LibraryMove.Problem(paths.DataFolder, full));
        await Assert.ThrowsAsync<IOException>(() => LibraryMove.CopyAsync(paths, db, full, null, CancellationToken.None));
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(full, "mine.txt")));

        var target = Path.Combine(tmp.Path, "New");
        using var stop = new CancellationTokenSource();
        var progress = new SyncProgress(p =>
        {
            if (p.Stage.StartsWith("Copying the catalogue", StringComparison.Ordinal))
                stop.Cancel();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => LibraryMove.CopyAsync(paths, db, target, progress, stop.Token));
        Assert.False(Directory.Exists(target));
        Assert.True(File.Exists(paths.Database));
        Assert.Equal(2, db.CountGames(new GameQuery()));
    }

    private sealed class SyncProgress(Action<MoveProgress> act) : IProgress<MoveProgress>
    {
        public void Report(MoveProgress value) => act(value);
    }
}
