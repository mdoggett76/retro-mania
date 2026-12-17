using RetroMania.Core.Data;
using RetroMania.Core.Library;

namespace RetroMania.Tests;

public class BackupTests
{
    [Fact]
    public void Backup_and_restore_move_the_library_and_settings_to_a_new_folder()
    {
        using var tmp = new TempDir();
        var games = Directory.CreateDirectory(Path.Combine(tmp.Path, "Games")).FullName;
        var oldPaths = new AppPaths(Path.Combine(tmp.Path, "Old"));
        var db = new LibraryDatabase(oldPaths.Database);
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", tmp.Path + Path.DirectorySeparatorChar, false);
        var game = new GameRecord { PlatformId = "nes", Title = "Night Raid", SortTitle = "night raid" };
        db.AddGames([(game, [new GameFileRecord { RootId = root.Id, RelativePath = "night.nes", Size = 10 }])]);
        db.SetFavourite(game.Id, true);
        db.SetSetting("emulator.pcsx2.folder", Path.Combine(oldPaths.DataFolder, "emulators", "PCSX2"));
        db.SetSetting("metadata.ss.user", "mark");
        db.SetSetting("metadata.ss.password", "secret");
        Directory.CreateDirectory(Path.Combine(oldPaths.DataFolder, "media"));
        File.WriteAllText(Path.Combine(oldPaths.DataFolder, "media", "box.png"), "x");

        var zip = Path.Combine(tmp.Path, "backup.zip");
        var result = LibraryBackup.Create(oldPaths, db, zip, "1.4.0");
        Assert.True(File.Exists(result.InstructionsPath));
        Assert.Contains(games, result.Instructions);
        Assert.Contains("media: Downloaded artwork and videos", result.Instructions);

        var newPaths = new AppPaths(Path.Combine(tmp.Path, "New"));
        new LibraryDatabase(newPaths.Database).SetSetting("ui.listView", "true");
        Assert.Null(LibraryBackup.RunIfRequested(newPaths));
        Assert.Equal(1, LibraryBackup.RequestRestore(newPaths, zip).Games);
        var report = LibraryBackup.RunIfRequested(newPaths);

        Assert.NotNull(report);
        Assert.Empty(report.Problems);
        Assert.Empty(report.MissingGameFolders);
        Assert.Equal(["media"], report.MissingLibraryFolders.Select(f => f.Folder));
        Assert.True(report.NeedsScreenScraperPassword);
        var restored = new LibraryDatabase(newPaths.Database);
        Assert.True(restored.GetGame(game.Id)!.IsFavourite);
        Assert.Null(restored.GetSetting("ui.listView"));
        Assert.Null(restored.GetSetting("metadata.ss.password"));
        Assert.Equal("mark", restored.GetSetting("metadata.ss.user"));
        Assert.Equal(Path.Combine(newPaths.DataFolder, "emulators", "PCSX2"), restored.GetSetting("emulator.pcsx2.folder"));
        Assert.Null(LibraryBackup.RunIfRequested(newPaths));
    }

    [Fact]
    public void A_file_that_is_not_a_backup_is_refused()
    {
        using var tmp = new TempDir();
        var bad = Path.Combine(tmp.Path, "bad.zip");
        File.WriteAllText(bad, "not a zip");
        Assert.Throws<InvalidDataException>(() => LibraryBackup.ReadManifest(bad));
    }

    [Theory]
    [InlineData(@"C:\Old\emulators\PCSX2", @"D:\New\emulators\PCSX2")]
    [InlineData(@"C:\Older\emulators", @"C:\Older\emulators")]
    [InlineData(@"E:\A|C:\Old\bios", @"E:\A|D:\New\bios")]
    public void Paths_in_the_old_library_folder_move_to_the_new_one(string value, string expected) =>
        Assert.Equal(expected, LibraryBackup.ReplacePrefix(value, @"C:\Old", @"D:\New"));
}
