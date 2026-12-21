using RetroMania.Core.Data;
using RetroMania.Core.Library;

namespace RetroMania.Tests;

public class GameRemoverTests
{
    private static GameRemover Remover(LibraryDatabase db, string data) => new(db, new RootResolver(db), data, File.Delete);

    private static (LibraryDatabase Db, GameRemover Unused, string Roms, string Data) Library(TempDir tmp)
    {
        var data = Path.Combine(tmp.Path, "data");
        var roms = Path.Combine(tmp.Path, "roms");
        Directory.CreateDirectory(Path.Combine(data, "media"));
        Directory.CreateDirectory(roms);
        var db = new LibraryDatabase(Path.Combine(data, "library.db"));
        Volumes.Split(roms);
        return (db, null!, roms, data);
    }

    private static GameRecord Add(LibraryDatabase db, string roms, string platform, string title, string file, string? emulator = null)
    {
        File.WriteAllText(Path.Combine(roms, file), "rom");
        var split = Volumes.Split(roms)!.Value;
        var root = db.GetOrCreateRoot(split.Volume.Serial, split.Volume.Label, split.PathOnVolume, split.Volume.DriveRoot, false);
        var game = new GameRecord { PlatformId = platform, Title = title, SortTitle = title.ToLowerInvariant(), Emulator = emulator };
        db.AddGames([(game, [new GameFileRecord { RootId = root.Id, RelativePath = file, Size = 3 }])]);
        return game;
    }

    [Fact]
    public void Removing_from_the_library_only_leaves_the_files()
    {
        using var tmp = new TempDir();
        var (db, _, roms, data) = Library(tmp);
        var game = Add(db, roms, "nes", "Contra", "Contra.nes");

        var result = Remover(db, data).Remove([game], deleteFiles: false);

        Assert.Equal((1, 0), (result.Removed, result.FilesDeleted));
        Assert.True(File.Exists(Path.Combine(roms, "Contra.nes")));
        Assert.Empty(db.QueryGames(new GameQuery()));
    }

    [Fact]
    public void Deleting_files_takes_the_rom_and_media_no_other_game_uses()
    {
        using var tmp = new TempDir();
        var (db, _, roms, data) = Library(tmp);
        var contra = Add(db, roms, "nes", "Contra", "Contra.nes");
        var other = Add(db, roms, "nes", "Contra (Rev 1)", "Contra1.nes");
        var dreams = Add(db, roms, "c64", "Paradroid", "Game.bat", "C64Dreams");
        var steam = Add(db, roms, "steam", "Portal", "portal.url");
        foreach (var name in new[] { "own.webp", "shared.webp" })
            File.WriteAllText(Path.Combine(data, "media", name), "picture");
        db.SaveMedia(contra.Id, [new MediaRecord { Type = MediaType.BoxFront, File = @"media\own.webp", Source = "IGDB" },
            new MediaRecord { Type = MediaType.Snap, File = @"media\shared.webp", Source = "IGDB" }]);
        db.SaveMedia(other.Id, [new MediaRecord { Type = MediaType.Snap, File = @"media\shared.webp", Source = "IGDB" }]);

        var result = Remover(db, data).Remove([contra, dreams, steam], deleteFiles: true);

        Assert.Equal(2, result.Removed);
        Assert.Equal(1, result.FilesDeleted);
        Assert.Equal(["Portal"], result.Skipped);
        Assert.False(File.Exists(Path.Combine(roms, "Contra.nes")));
        // A collection's own files stay, and so does a store game.
        Assert.True(File.Exists(Path.Combine(roms, "Game.bat")));
        Assert.False(File.Exists(Path.Combine(data, "media", "own.webp")));
        Assert.True(File.Exists(Path.Combine(data, "media", "shared.webp")));
        Assert.Equal(["Contra (Rev 1)", "Portal"], db.QueryGames(new GameQuery()).Select(g => g.Title).Order());
    }

    [Fact]
    public void The_missing_filters_find_games_with_no_media_no_description_or_neither()
    {
        using var tmp = new TempDir();
        var (db, _, roms, _) = Library(tmp);
        var bare = Add(db, roms, "nes", "Bare", "a.nes");
        var noText = Add(db, roms, "nes", "No Text", "b.nes");
        var full = Add(db, roms, "nes", "Full", "c.nes");
        db.SaveMedia(noText.Id, [new MediaRecord { Type = MediaType.BoxFront, File = "x.webp", Source = "IGDB" }]);
        db.SaveMedia(full.Id, [new MediaRecord { Type = MediaType.BoxFront, File = "y.webp", Source = "IGDB" }]);
        full.Description = "A game.";
        db.SaveEdits(full);

        var bareMedia = Add(db, roms, "nes", "Text Only", "d.nes");
        bareMedia.Description = "Words but no picture.";
        db.SaveEdits(bareMedia);

        Assert.Equal(["Bare", "No Text"], db.QueryGames(new GameQuery(MissingInfo: true)).Select(g => g.Title).Order());
        Assert.Equal(["Bare", "Text Only"], db.QueryGames(new GameQuery(MissingMedia: true)).Select(g => g.Title).Order());
        Assert.Equal(["Bare"], db.QueryGames(new GameQuery(MissingInfo: true, MissingMedia: true)).Select(g => g.Title));
        db.DeleteGames([bareMedia.Id]);
        Assert.Equal(3, db.QueryGames(new GameQuery()).Count);
    }

    [Fact]
    public void A_group_of_machines_can_be_queued_for_another_look_up()
    {
        using var tmp = new TempDir();
        var (db, _, roms, _) = Library(tmp);
        var bare = Add(db, roms, "nes", "Bare", "a.nes");
        var full = Add(db, roms, "nes", "Full", "b.nes");
        var other = Add(db, roms, "snes", "Other", "c.sfc");
        db.SaveMedia(full.Id, [new MediaRecord { Type = MediaType.BoxFront, File = "y.webp", Source = "IGDB" }]);
        full.Description = "A game.";
        foreach (var g in new[] { bare, full, other })
            db.SaveEdits(g);

        Assert.Equal(1, db.RequeueGames(["nes"], missingOnly: true));
        Assert.Equal(MetadataState.Pending, db.GetGame(bare.Id)!.MetaState);
        Assert.Equal(MetadataState.Done, db.GetGame(full.Id)!.MetaState);
        Assert.Equal(1, db.RequeueGames(["nes"], missingOnly: false));
        Assert.Equal(MetadataState.Done, db.GetGame(other.Id)!.MetaState);
        Assert.Equal(0, db.RequeueGames([], missingOnly: false));
    }
}
