using RetroMania.Core.Data;
using RetroMania.Core.Library;

namespace RetroMania.Tests;

public class GameVersionsTests
{
    private static GameRecord Game(long id, string platform, string title, string? region = null, string? lastPlayed = null) =>
        new() { Id = id, PlatformId = platform, Title = title, SortTitle = title.ToLowerInvariant(), Region = region, LastPlayed = lastPlayed };

    [Fact]
    public void A_game_on_several_machines_or_twice_on_one_is_listed_once()
    {
        var games = new[]
        {
            Game(1, "dos", "'Nam 1965-1975"),
            Game(2, "amiga", "'Nam 1965-1975", "Europe"),
            Game(3, "nes", "10-Yard Fight", "USA"),
            Game(4, "amiga", "Nam 1965-1975", "Europe", "2026-01-02T00:00:00Z"),
            Game(5, "nes", "10-Yard Fight", "Japan"),
            Game(6, "snes", "Thunder Spirits"),
        };

        var groups = GameVersions.Group(games);

        // In the order the games came, by each game's first version.
        Assert.Equal(3, groups.Count);
        // The version played last comes first; the others keep their order.
        Assert.Equal([4L, 1L, 2L], groups[0].Select(g => g.Id));
        Assert.Equal([3L, 5L], groups[1].Select(g => g.Id));
        Assert.Equal([6L], groups[2].Select(g => g.Id));
    }

    [Fact]
    public void Magazines_and_books_with_one_name_stay_apart()
    {
        var reading = RetroMania.Core.Platforms.PlatformCatalog.All.First(p => p.IsReading).Id;
        var groups = GameVersions.Group([Game(1, reading, "Zzap 64"), Game(2, reading, "Zzap 64")]);
        Assert.Equal(2, groups.Count);
    }

    [Fact]
    public void Versions_are_named_by_machine_region_and_source_and_by_file_when_those_match()
    {
        var labels = GameVersions.Labels(
        [
            (Game(1, "amiga", "Lemmings", "Europe"), "Lemmings.rp9"),
            (Game(2, "amiga", "Lemmings", "Europe"), "Games/Lemmings.adf"),
            (Game(3, "snes", "Lemmings", "USA"), "Lemmings (USA).sfc"),
            (Game(4, "snes", "Lemmings", "USA"), "Lemmings (USA) (Rev 1).sfc"),
        ]);

        Assert.Contains("Amiga Forever", labels[0]);
        Assert.DoesNotContain("Amiga Forever", labels[1]);
        Assert.NotEqual(labels[2], labels[3]);
        Assert.EndsWith("Lemmings (USA) (Rev 1).sfc", labels[3]);
    }

    private static GameRecord Tagged(long id, string platform, string? region, string tags, string? chipset) =>
        new() { Id = id, PlatformId = platform, Title = "Super Stardust", SortTitle = "super stardust", Region = region, Tags = tags, Chipset = chipset };

    [Fact]
    public void A_version_name_leaves_out_a_tag_that_says_nothing_new()
    {
        var labels = GameVersions.Labels(
        [
            (Tagged(1, "amiga", "Europe", "AGA", "AGA"), "Super Stardust (Europe) (AGA).ipf"),
            (Tagged(2, "cd32", null, "!", null), "Super Stardust [!].zip"),
            (Tagged(3, "amiga", "Europe", "Alt", null), "Super Stardust (Alt).ipf"),
        ]);

        Assert.Equal(1, labels[0].Split("AGA").Length - 1);
        Assert.DoesNotContain("!", labels[1]);
        Assert.EndsWith("Alt", labels[2]);
    }

    [Fact]
    public void A_name_that_opens_with_a_mark_is_still_found_on_other_machines()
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
        var dos = Add("dos", "'Nam 1965-1975");
        var amiga = Add("amiga", "'Nam 1965-1975 (Europe)");
        var plain = Add("c64", "Nam 1965-1975");

        var others = db.GetAlsoOn(dos);
        Assert.Contains(others, g => g.Id == amiga.Id);
        Assert.Contains(others, g => g.Id == plain.Id);
        Assert.Contains(db.GetAlsoOn(plain), g => g.Id == dos.Id);
    }
}
