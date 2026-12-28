using RetroMania.Core.Data;
using RetroMania.Core.Library;

namespace RetroMania.Tests;

public class SaveSyncTests
{
    private static string Write(string folder, string name, string text, DateTime writtenUtc)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, writtenUtc);
        return path;
    }

    private static LibraryDatabase Library(string folder, string drive)
    {
        Directory.CreateDirectory(folder);
        var db = new LibraryDatabase(Path.Combine(folder, "library.db"));
        var root = db.GetOrCreateRoot("ABCD" + drive, "ROMS", "Games", drive + ":\\", false);
        db.AddGames([(new GameRecord { PlatformId = "snes", Title = "Jump Kid", SortTitle = "jump kid" },
            [new GameFileRecord { RootId = root.Id, RelativePath = Path.Combine("Any Folder " + drive, "Jump Kid (Europe).sfc"), Size = 1 }])]);
        return db;
    }

    [Fact]
    public void The_newer_copy_of_a_save_wins_and_nothing_is_deleted()
    {
        using var tmp = new TempDir();
        string local = Path.Combine(tmp.Path, "local"), shared = Path.Combine(tmp.Path, "shared");
        var t = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
        Write(local, Path.Combine("snes9x", "Jump Kid.state"), "newer here", t.AddHours(2));
        Write(shared, Path.Combine("snes9x", "Jump Kid.state"), "older there", t);
        Write(local, "only-here.state", "a", t);
        Write(shared, Path.Combine("deep", "only-there.state"), "b", t);
        Write(shared, "newer-there.state", "newer there", t.AddHours(5));
        Write(local, "newer-there.state", "older here", t);
        Write(shared, "half.part", "x", t);

        var (sent, received) = SaveSync.Mirror(local, shared);

        Assert.Equal((2, 2), (sent, received));
        Assert.Equal("newer here", File.ReadAllText(Path.Combine(shared, "snes9x", "Jump Kid.state")));
        Assert.Equal("newer there", File.ReadAllText(Path.Combine(local, "newer-there.state")));
        Assert.True(File.Exists(Path.Combine(shared, "only-here.state")));
        Assert.True(File.Exists(Path.Combine(local, "deep", "only-there.state")));
        Assert.False(File.Exists(Path.Combine(local, "half.part")));
        // A second sync has nothing to do.
        Assert.Equal((0, 0), SaveSync.Mirror(local, shared));
    }

    [Fact]
    public void Play_history_reaches_the_other_pc_once_matched_by_machine_and_file_name()
    {
        using var tmp = new TempDir();
        var shared = Path.Combine(tmp.Path, "shared");
        Directory.CreateDirectory(shared);
        LibraryDatabase desk = Library(Path.Combine(tmp.Path, "desk"), "D"), laptop = Library(Path.Combine(tmp.Path, "laptop"), "E");
        var game = desk.QueryGames(new GameQuery())[0];
        desk.RecordPlay(game.Id, new DateTime(2026, 12, 20, 19, 0, 0, DateTimeKind.Utc), 1800, "RetroArch");
        desk.RecordPlay(game.Id, new DateTime(2026, 12, 21, 19, 0, 0, DateTimeKind.Utc), 600, "RetroArch");

        Assert.Equal(0, SaveSync.Run(desk, shared, "DESK-PC", []).SessionsAdded);
        Assert.Equal(2, SaveSync.Run(laptop, shared, "LAP TOP", []).SessionsAdded);
        // Again, and back the other way: nothing is counted twice.
        Assert.Equal(0, SaveSync.Run(laptop, shared, "LAP TOP", []).SessionsAdded);
        Assert.Equal(0, SaveSync.Run(desk, shared, "DESK-PC", []).SessionsAdded);

        var there = laptop.QueryGames(new GameQuery())[0];
        Assert.Equal((2, 2400L), (there.PlayCount, there.PlaySeconds));
        Assert.StartsWith("2026-12-21", there.LastPlayed, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(shared, "history", "LAP_TOP.json")));
        Assert.Throws<DirectoryNotFoundException>(() => SaveSync.Run(desk, Path.Combine(tmp.Path, "gone"), "DESK-PC", []));
    }
}
