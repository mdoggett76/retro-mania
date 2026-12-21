using RetroMania.Core.Data;

namespace RetroMania.Tests;

public class AlsoOnTests
{
    [Fact]
    public void The_same_game_on_other_machines_is_found_once_for_each_machine()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        GameRecord Add(string platform, string title, string sort)
        {
            var game = new GameRecord { PlatformId = platform, Title = title, SortTitle = sort };
            db.AddGames([(game, [new GameFileRecord { RootId = root.Id, RelativePath = $"{platform}-{Guid.NewGuid():N}.bin", Size = 1 }])]);
            return game;
        }
        var nes = Add("nes", "The Legend of Zelda", "legend of zelda");
        Add("nes", "The Legend of Zelda (Rev 1)", "legend of zelda");
        var gba = Add("gba", "Legend of Zelda, The", "legend of zelda");
        Add("gba", "Legend of Zelda, The (Europe)", "legend of zelda");
        var snes = Add("snes", "The Legend of Zelda", "legend of zelda");
        Add("snes", "The Legend of Zelda - A Link to the Past", "legend of zelda - a link to the past");
        Add("megadrive", "Legend of Galahad, The", "legend of galahad");
        var alone = Add("megadrive", "Thunder Force", "thunder force");

        var others = db.GetAlsoOn(nes);
        // One for each other machine, never this machine's own copies, in the catalogue's order.
        Assert.Equal(2, others.Count);
        Assert.Equal(["snes", "gba"], others.Select(g => g.PlatformId).OrderBy(p => p == "snes" ? 0 : 1));
        Assert.Contains(others, g => g.Id == gba.Id);
        Assert.Contains(others, g => g.Id == snes.Id);
        Assert.Contains(db.GetAlsoOn(gba), g => g.Id == nes.Id);
        Assert.Empty(db.GetAlsoOn(alone));
    }

    [Fact]
    public void A_degree_sign_and_roman_numerals_still_match()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        GameRecord Add(string platform, string title)
        {
            var game = new GameRecord { PlatformId = platform, Title = title, SortTitle = title.ToLowerInvariant() };
            db.AddGames([(game, [new GameFileRecord { RootId = root.Id, RelativePath = $"{platform}-{Guid.NewGuid():N}.bin", Size = 1 }])]);
            return game;
        }
        var c64 = Add("c64", "720\u00B0");
        var nes = Add("nes", "720 Degrees");
        var arcade = Add("arcade", "720 Degrees");
        Add("c64", "CBM 720");

        Assert.Equal(["arcade", "nes"], db.GetAlsoOn(c64).Select(g => g.PlatformId));
        Assert.Equal(["arcade", "c64"], db.GetAlsoOn(nes).Select(g => g.PlatformId).Order());
        Assert.Equal(["nes", "c64"], db.GetAlsoOn(arcade).Select(g => g.PlatformId).OrderDescending());

        var snes = Add("snes", "Street Fighter II");
        var md = Add("megadrive", "Street Fighter 2");
        Assert.Equal(md.Id, db.GetAlsoOn(snes).Single().Id);
    }
}
