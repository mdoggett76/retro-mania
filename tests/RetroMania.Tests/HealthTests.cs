using RetroMania.Core.Data;
using RetroMania.Core.Library;

namespace RetroMania.Tests;

public class HealthTests
{
    [Fact]
    public void A_healthy_library_passes_and_gets_a_safety_copy()
    {
        using var tmp = new TempDir();
        var paths = new AppPaths(tmp.Path);
        Assert.True(LibraryHealth.Check(paths).Healthy); // no database yet: a new library
        var db = new LibraryDatabase(paths.Database);
        db.SetSetting("ui.listView", "true");
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var health = LibraryHealth.Check(paths);
        Assert.True(health.Healthy, health.Detail);
        Assert.True(LibraryHealth.RefreshSafetyCopy(paths));
        Assert.True(File.Exists(LibraryHealth.SafetyCopy(paths)));
        Assert.False(LibraryHealth.RefreshSafetyCopy(paths)); // once a day is enough
    }

    [Fact]
    public void A_damaged_library_is_caught_and_replaced_by_the_safety_copy()
    {
        using var tmp = new TempDir();
        var paths = new AppPaths(tmp.Path);
        var db = new LibraryDatabase(paths.Database);
        db.SetSetting("ui.listView", "true");
        for (var i = 0; i < 300; i++)
            db.SetSetting($"filler.{i}", new string('x', 500));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        LibraryHealth.RefreshSafetyCopy(paths);

        // Scribble over the middle of the file, as a failing disk might.
        using (var f = new FileStream(paths.Database, FileMode.Open, FileAccess.ReadWrite))
        {
            f.Position = f.Length / 2;
            f.Write(Enumerable.Repeat((byte)0x5A, 8192).ToArray());
        }
        Assert.False(LibraryHealth.Check(paths).Healthy);

        var aside = LibraryHealth.ReplaceDamaged(paths, useSafetyCopy: true);
        Assert.True(File.Exists(aside));
        Assert.True(LibraryHealth.Check(paths).Healthy);
        Assert.Equal("true", new LibraryDatabase(paths.Database).GetSetting("ui.listView"));
    }
}
