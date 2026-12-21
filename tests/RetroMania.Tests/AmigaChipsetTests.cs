using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.Tests;

public class AmigaChipsetTests
{
    [Theory]
    [InlineData("Body Blows (Europe) (AGA) (Disk 1)", null, "AGA")]
    [InlineData("Lemmings (Europe)", null, "OCS")]
    [InlineData("Zool (Europe) (ECS)", null, "ECS")]
    [InlineData("Some Game (Europe) (OCS, AGA)", null, "AGA")]
    [InlineData("Saga of the Agathas (Europe)", null, "OCS")]
    [InlineData("1000% (Scoopex, 1998, Amiga)", "a-1200", "AGA")]
    [InlineData("9 Fingers (Spaceballs, 1993, Amiga)", "a-500plus", "ECS")]
    [InlineData("242 (Virtual Dreams, 1993, Amiga)", "a-500", "OCS")]
    public void The_chipset_is_read_from_the_name_or_the_package(string name, string? system, string chipset) =>
        Assert.Equal(chipset, AmigaChipset.Of([name, null], system));

    [Fact]
    public void Amiga_games_can_be_listed_by_chipset()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        foreach (var (title, chipset) in new[] { ("Old", "OCS"), ("Plus", "ECS"), ("New", "AGA") })
            db.AddGames([(new GameRecord { PlatformId = "amiga", Title = title, SortTitle = title.ToLowerInvariant(), Chipset = chipset },
                [new GameFileRecord { RootId = root.Id, RelativePath = title + ".ipf", Size = 1 }])]);
        db.AddGames([(new GameRecord { PlatformId = "amiga", Title = "Later (AGA)", SortTitle = "later", Tags = "AGA" },
            [new GameFileRecord { RootId = root.Id, RelativePath = "Later (Europe) (AGA).ipf", Size = 1 }])]);

        Assert.Equal(["New"], db.QueryGames(new GameQuery(PlatformId: "amiga", Chipset: "AGA")).Select(g => g.Title));
        Assert.Equal(["Old", "Plus"], db.QueryGames(new GameQuery(PlatformId: "amiga", Chipset: "OCS")).Select(g => g.Title).Order());
        // An older import has no chipset yet: it is listed for working out.
        var todo = Assert.Single(db.GetAmigaGamesWithoutChipset());
        db.SetChipsets([(todo.Id, AmigaChipset.Of([Path.GetFileNameWithoutExtension(todo.RelativePath), todo.DbName, todo.Tags]))]);
        Assert.Equal(2, db.QueryGames(new GameQuery(PlatformId: "amiga", Chipset: "AGA")).Count);
        Assert.Empty(db.GetAmigaGamesWithoutChipset());
    }
}
