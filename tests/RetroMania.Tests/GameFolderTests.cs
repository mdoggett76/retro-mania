using RetroMania.Core.Data;
using RetroMania.Core.Library;

namespace RetroMania.Tests;

public class GameFolderTests
{
    [Fact]
    public void A_moved_games_folder_is_found_again_and_its_games_keep_everything()
    {
        using var tmp = new TempDir();
        var old = Path.Combine(tmp.Path, "old drive", "MAME ROMs");
        Directory.CreateDirectory(Path.Combine(old, "chd"));
        File.WriteAllText(Path.Combine(old, "pacman.zip"), "a");
        File.WriteAllText(Path.Combine(old, "chd", "area51.zip"), "b");
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var split = Volumes.Split(old)!.Value;
        var root = db.GetOrCreateRoot(split.Volume.Serial, split.Volume.Label, split.PathOnVolume, split.Volume.DriveRoot, false);
        db.AddGames(
        [
            (new GameRecord { PlatformId = "arcade", Title = "Pac-Man", SortTitle = "pac-man" }, [new GameFileRecord { RootId = root.Id, RelativePath = "pacman.zip", Size = 1 }]),
            (new GameRecord { PlatformId = "arcade", Title = "Area 51", SortTitle = "area 51" }, [new GameFileRecord { RootId = root.Id, RelativePath = Path.Combine("chd", "area51.zip"), Size = 1 }]),
        ]);
        var game = db.QueryGames(new GameQuery(Search: "pac")).Single();
        db.SetFavourite(game.Id, true);
        db.SetSetting("mame.romfolders", old + "\n" + Path.Combine(tmp.Path, "other"));
        db.SetSetting("import.lastFolders", Path.Combine(old, "chd") + "|" + Path.Combine(tmp.Path, "other"));

        var folder = Assert.Single(GameFolders.List(db));
        Assert.Equal((old, 2, true, "Arcade"), (folder.Path, folder.Files, folder.Connected, folder.Machines));

        // Nothing copied yet: the new place is refused, and so is the place the games already are.
        var fresh = Path.Combine(tmp.Path, "new drive");
        Directory.CreateDirectory(fresh);
        Assert.Contains("None of this folder's 2 game files", GameFolders.Check(db, root.Id, fresh).Problem);
        Assert.Contains("already looks", GameFolders.Check(db, root.Id, old).Problem);

        // Copied across with one file left behind. The folder it was copied into can be picked as well as the folder itself.
        var now = Path.Combine(fresh, "MAME ROMs");
        Directory.CreateDirectory(now);
        File.Copy(Path.Combine(old, "pacman.zip"), Path.Combine(now, "pacman.zip"));
        var check = GameFolders.Check(db, root.Id, fresh);
        Assert.Equal((now, 1, 2, null), (check.Folder, check.Found, check.Total, check.Problem));
        Assert.Equal(now, GameFolders.Check(db, root.Id, now).Folder);

        Assert.Equal(old, GameFolders.Move(db, root.Id, check.Folder));

        // The same games, by the same ids, are now looked for in the new place.
        var after = db.QueryGames(new GameQuery(Search: "pac")).Single();
        Assert.Equal((game.Id, true), (after.Id, after.IsFavourite));
        var file = db.GetFiles(after.Id).Single();
        Assert.Equal(Path.Combine(now, "pacman.zip"), new RootResolver(db).Resolve(file));
        Assert.Equal(now, Assert.Single(GameFolders.List(db)).Path);
        // MAME's folders and the import window's follow; folders that weren't moved are left alone.
        Assert.Equal(now + "\n" + Path.Combine(tmp.Path, "other"), db.GetSetting("mame.romfolders"));
        Assert.Equal(Path.Combine(now, "chd") + "|" + Path.Combine(tmp.Path, "other"), db.GetSetting("import.lastFolders"));
    }
}
