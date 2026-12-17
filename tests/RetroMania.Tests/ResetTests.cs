using RetroMania.Core.Data;
using RetroMania.Core.Library;

namespace RetroMania.Tests;

public class ResetTests
{
    [Fact]
    public void Reset_clears_the_library_and_settings_but_keeps_games_artwork_and_saves()
    {
        using var tmp = new TempDir();
        var games = Directory.CreateDirectory(Path.Combine(tmp.Path, "My Games")).FullName;
        var paths = new AppPaths(Path.Combine(tmp.Path, "Library"));
        var db = new LibraryDatabase(paths.Database);
        db.GetOrCreateRoot("ABCD1234", "ROMS", "My Games", tmp.Path + Path.DirectorySeparatorChar, false);
        db.SetSetting("ui.listView", "true");
        foreach (var (folder, file) in new[] { ("media", "box.png"), ("states", "s1.state"), ("cache", "c.dat"), ("playlists", "p.lpl") })
        {
            Directory.CreateDirectory(Path.Combine(paths.DataFolder, folder));
            File.WriteAllText(Path.Combine(paths.DataFolder, folder, file), "x");
        }

        Assert.Null(LibraryReset.RunIfRequested(paths));
        LibraryReset.Request(paths, db);
        var report = LibraryReset.RunIfRequested(paths);

        Assert.NotNull(report);
        Assert.Empty(report.Problems);
        Assert.False(File.Exists(paths.Database));
        Assert.False(Directory.Exists(Path.Combine(paths.DataFolder, "cache")));
        Assert.False(Directory.Exists(Path.Combine(paths.DataFolder, "playlists")));
        Assert.True(File.Exists(Path.Combine(paths.DataFolder, "media", "box.png")));
        Assert.True(File.Exists(Path.Combine(paths.DataFolder, "states", "s1.state")));
        Assert.Equal(["Downloaded artwork and videos", "Save states"], report.Kept.Select(k => k.What));
        Assert.Equal([games], report.GameFolders);

        // A fresh library has no games and default settings, and the reset is not repeated.
        var fresh = new LibraryDatabase(paths.Database);
        Assert.Null(fresh.GetSetting("ui.listView"));
        Assert.Empty(fresh.GetRoots());
        Assert.Null(LibraryReset.RunIfRequested(paths));
    }
}
