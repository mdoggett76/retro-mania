using RetroMania.Core.Data;

namespace RetroMania.Tests;

public class GameEditTests
{
    private static (LibraryDatabase Db, GameRecord Game) Library(TempDir tmp)
    {
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("S", "L", "p", @"C:\", true);
        db.AddGames([(new GameRecord { PlatformId = "c64", Title = "Unknwon Game", SortTitle = "unknwon game" },
            [new GameFileRecord { RootId = root.Id, RelativePath = "game.d64", Size = 1 }])]);
        return (db, db.QueryGames(new GameQuery()).Single());
    }

    private static MediaRecord Picture(string file, string source) =>
        new() { Type = MediaType.BoxFront, File = file, Thumb = file, Source = source, Width = 10, Height = 10 };

    [Fact]
    public void Details_edited_by_hand_survive_a_later_look_up()
    {
        using var tmp = new TempDir();
        var (db, game) = Library(tmp);
        (game.Title, game.Year, game.Publisher, game.Genre, game.Description) = ("Unknown Game", 1987, "Me", "Platform", "Mine.");
        db.SaveEdits(game);

        var looked = db.GetGame(game.Id)!;
        (looked.Year, looked.Publisher, looked.Genre, looked.Description, looked.IgdbId) = (1999, "Wrong", "Sports", "Theirs.", 42);
        looked.MetaState = MetadataState.Done;
        db.SaveMetadata(looked, []);

        var now = db.GetGame(game.Id)!;
        Assert.Equal(("Unknown Game", 1987, "Me", "Platform", "Mine."), (now.Title, now.Year, now.Publisher, now.Genre, now.Description));
        Assert.True(now.IsEdited);
        Assert.Equal(42, now.IgdbId);
    }

    [Fact]
    public void A_picture_the_user_chose_is_not_replaced_by_a_look_up()
    {
        using var tmp = new TempDir();
        var (db, game) = Library(tmp);
        db.SaveMedia(game.Id, [Picture("found.webp", "IGDB")]);
        db.SaveMedia(game.Id, [Picture("mine.webp", MediaRecord.Yours)]);
        db.SaveMedia(game.Id, [Picture("found-again.webp", "ScreenScraper")]);
        Assert.Equal("mine.webp", db.GetMedia(game.Id).Single().File);

        // The user can still swap their own picture for another.
        db.SaveMedia(game.Id, [Picture("mine2.webp", MediaRecord.Yours)]);
        Assert.Equal("mine2.webp", db.GetMedia(game.Id).Single().File);

        db.DeleteMedia(game.Id, MediaType.BoxFront);
        Assert.Empty(db.GetMedia(game.Id));
    }

    [Fact]
    public void Undoing_edits_drops_the_users_media_and_queues_a_look_up()
    {
        using var tmp = new TempDir();
        var (db, game) = Library(tmp);
        db.SaveMedia(game.Id, [Picture("mine.webp", MediaRecord.Yours)]);
        db.SaveEdits(game);

        db.ClearEdits(game.Id);

        var now = db.GetGame(game.Id)!;
        Assert.False(now.IsEdited);
        Assert.Equal(MetadataState.Pending, now.MetaState);
        Assert.Empty(db.GetMedia(game.Id));
    }
}
