using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Library;
using RetroMania.Core.Platforms;

namespace RetroMania.Tests;

public class ContinuePlayingTests
{
    private static GameRecord Add(LibraryDatabase db, long root, string platform, string title)
    {
        var game = new GameRecord { PlatformId = platform, Title = title, SortTitle = title };
        db.AddGames([(game, [new GameFileRecord { RootId = root, RelativePath = title + ".bin", Size = 1 }])]);
        return game;
    }

    [Fact]
    public void Continue_offers_the_game_played_last_from_its_newest_save()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false).Id;
        Assert.Null(ContinuePlaying.Find(db, _ => []));

        var old = Add(db, root, "snes", "Old Quest");
        var last = Add(db, root, "megadrive", "Jump Kid");
        var reading = PlatformCatalog.All.First(p => p.IsReading);
        var magazine = Add(db, root, reading.Id, "A Magazine");
        db.RecordPlay(old.Id, DateTime.UtcNow.AddDays(-2), 600, "RetroArch");
        db.RecordPlay(last.Id, DateTime.UtcNow.AddDays(-1), 600, "RetroArch");
        // Something read after the game doesn't take its place.
        db.RecordPlay(magazine.Id, DateTime.UtcNow, 60, "Reader");
        SaveState[] states =
        [
            new(1, "slot1", new DateTime(2026, 12, 20, 9, 0, 0), null),
            new(-1, "auto", new DateTime(2026, 12, 27, 21, 14, 0), null),
        ];

        var offer = ContinuePlaying.Find(db, g => g.Id == last.Id ? states : [])!;

        Assert.Equal(last.Id, offer.Game.Id);
        Assert.True(offer.State!.IsAuto);
        Assert.Equal("Continue Jump Kid", offer.Label);
        Assert.Contains("automatic save", offer.Detail, StringComparison.Ordinal);
        // With no save state it starts the game again, and says so.
        Assert.Contains("no save state", ContinuePlaying.Find(db, _ => [])!.Detail, StringComparison.Ordinal);
    }
}
