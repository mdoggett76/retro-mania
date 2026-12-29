using RetroMania.Core.Data;
using RetroMania.Core.Library;
using RetroMania.Core.Lists;

namespace RetroMania.Tests;

public class GameListTests
{
    private static LibraryDatabase Library(TempDir tmp)
    {
        var db = new LibraryDatabase(new AppPaths(tmp.Path).Database);
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", tmp.Path + Path.DirectorySeparatorChar, false);
        GameRecord G(string platform, string title, string genre, string description, int year, int players = 1) =>
            new() { PlatformId = platform, Title = title, SortTitle = title.ToLowerInvariant(), Genre = genre, Description = description, Year = year, Players = players };
        var games = new[]
        {
            G("megadrive", "Road Rash", "Racing", "Race motorbikes and punch rivals off the road.", 1991),
            G("snes", "Spy Hunter", "Racing, Shooter", "Drive a car armed with machine guns and missiles.", 1983, 2),
            G("megadrive", "Battle Cars", "Racing", "Car combat with guns on the track.", 1993, 2),
            G("nes", "Excitebike", "Racing", "Motocross racing with jumps.", 1984),
            G("snes", "Contra III", "Run and gun", "Shoot aliens across a ruined city.", 1992, 2),
        };
        var i = 0;
        db.AddGames(games.Select(g => (g, (IReadOnlyList<GameFileRecord>)[new GameFileRecord { RootId = root.Id, RelativePath = $"g{i++}.rom", Size = 1 }])));
        return db;
    }

    private static List<string> Titles(LibraryDatabase db, GameListRules rules) =>
        db.QueryGames(new GameQuery(Section: LibrarySection.GameLists, Rules: rules.Cleaned())).Select(g => g.Title).ToList();

    [Fact]
    public void An_ambiguous_word_alone_in_a_description_does_not_put_a_game_in_a_list()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        GameRecord G(string title, string genre, string text, string? series = null) =>
            new() { PlatformId = "dos", Title = title, SortTitle = title.ToLowerInvariant(), Genre = genre, Description = text, Series = series };
        var games = new[]
        {
            G("Sunset Riders", "Run and gun", "Bounty-hunting cowboys chase outlaws across the frontier."),
            G("Airliner", "Flight Simulator", "The flying area includes most of Western Europe."),
            G("Robin of Sherwood", "Adventure", "Gather your merry men and defeat the Sheriff."),
            G("Dust Trail", "Adventure", "A sheriff hunts an outlaw gang.", null),
            G("Tumbleweed", "Western, Adventure", "Find the lost mine."),
            G("Frontier Trader", "Strategy", "Trade between the stars."),
        };
        var i = 0;
        db.AddGames(games.Select(g => (g, (IReadOnlyList<GameFileRecord>)[new GameFileRecord { RootId = root.Id, RelativePath = $"w{i++}.zip", Size = 1 }])));
        var rules = new GameListRules
        {
            Groups = [new RuleGroup(RuleField.Text, ["wild west", "cowboy", "gunslinger"]) { WeakTerms = ["western", "sheriff", "outlaw", "frontier"] }],
        };

        // A sure word, two ambiguous ones together, or an ambiguous one in the genre: in. One in passing: out.
        Assert.Equal(["Dust Trail", "Sunset Riders", "Tumbleweed"], Titles(db, rules).Order());
        Assert.Contains("two of western, sheriff, outlaw, frontier", rules.Cleaned().Describe(p => p).Single());
        // Rules saved before weak terms existed read as they always did.
        var old = GameListRules.FromJson("""{"groups":[{"field":"text","terms":["western"]}]}""")!;
        Assert.Empty(old.Groups.Single().WeakTerms);
        Assert.Equal(["Airliner", "Tumbleweed"], Titles(db, old).Order());
    }

    [Fact]
    public void Rules_find_driving_games_with_shooting_but_not_on_the_mega_drive()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        var rules = new GameListRules
        {
            Name = "Shooting while driving",
            ExcludePlatforms = ["megadrive"],
            Groups =
            [
                new RuleGroup(RuleField.Text, ["racing", "driving", "drive", "car"]),
                new RuleGroup(RuleField.Text, ["shoot", "gun", "missile", "combat"]),
            ],
        };
        Assert.Equal(["Spy Hunter"], Titles(db, rules));

        // Without the platform rule, Battle Cars on the Mega Drive joins it.
        Assert.Equal(["Battle Cars", "Spy Hunter"], Titles(db, rules with { ExcludePlatforms = [] }));
    }

    [Fact]
    public void A_list_can_ask_for_well_rated_games()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        var games = db.QueryGames(new GameQuery());
        foreach (var (title, rating) in new[] { ("Spy Hunter", 85), ("Road Rash", 60) })
        {
            var game = games.Single(g => g.Title == title);
            game.Rating = rating;
            db.SaveMetadata(game, []);
        }
        // Games with no rating are left out, as are those rated lower.
        Assert.Equal(["Spy Hunter"], Titles(db, new GameListRules { Groups = [new RuleGroup(RuleField.Genre, ["racing"])], MinRating = 80 }));
        Assert.Equal(["Road Rash", "Spy Hunter"], Titles(db, new GameListRules { MinRating = 50 }));
        Assert.Null(new GameListRules { MinRating = 0 }.Cleaned().MinRating);
        Assert.Contains("Rated 80% or more", new GameListRules { MinRating = 80 }.Describe(id => id));
        Assert.Contains("\"min_rating\"", ListPrompt.Schema);
    }

    [Fact]
    public void Words_match_from_the_start_of_a_word_and_other_rules_apply()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        // "gun" must not match inside another word, "shoot" finds "Shooter", and "car" doesn't find "carrier".
        Assert.Equal(["Contra III"], Titles(db, new GameListRules { Groups = [new RuleGroup(RuleField.Text, ["alien"])] }));
        Assert.DoesNotContain("carrier", GameListRules.WordForms("car"));
        Assert.Contains("racing", GameListRules.WordForms("race"));
        Assert.Equal(["Spy Hunter"], Titles(db, new GameListRules { Groups = [new RuleGroup(RuleField.Genre, ["shoot"])] }));
        Assert.Equal(["Contra III", "Spy Hunter"], Titles(db, new GameListRules
        {
            MinPlayers = 2,
            YearFrom = 1980,
            YearTo = 1992,
            Groups = [new RuleGroup(RuleField.Text, ["gun"])]
        }));
        Assert.Equal(["Excitebike", "Road Rash"], Titles(db, new GameListRules
        {
            Groups = [new RuleGroup(RuleField.Genre, ["racing"])],
            ExcludeTerms = ["gun", "combat"]
        }));
        // A list's own page shows nothing until a list is picked.
        Assert.Empty(db.QueryGames(new GameQuery(Section: LibrarySection.GameLists)));
    }

    [Fact]
    public void Lists_are_saved_and_new_games_join_them()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        var rules = new GameListRules { Name = "Bikes", Groups = [new RuleGroup(RuleField.Text, ["motorbike", "motocross", "bike"])] };
        var id = db.AddGameList("Bikes", "motorbike games", rules.ToJson());
        var saved = Assert.Single(db.GetGameLists());
        Assert.Equal(id, saved.Id);
        Assert.Equal(["Excitebike", "Road Rash"], Titles(db, saved.ParsedRules!));

        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", tmp.Path + Path.DirectorySeparatorChar, false);
        db.AddGames([(new GameRecord { PlatformId = "snes", Title = "Biker Mice from Mars", SortTitle = "biker mice from mars",
            Description = "Race bikes and blast rivals." }, [new GameFileRecord { RootId = root.Id, RelativePath = "bm.sfc", Size = 1 }])]);
        Assert.Contains("Biker Mice from Mars", Titles(db, saved.ParsedRules!));

        db.DeleteGameList(id);
        Assert.Empty(db.GetGameLists());
    }

    [Fact]
    public void Claude_gets_a_schema_without_array_limits()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(ListPrompt.ClaudeSchema());
        Assert.DoesNotContain("maxItems", json);
        Assert.Contains("\"groups\"", json);
        Assert.Contains("maxItems", ListPrompt.Schema);
    }

    [Fact]
    public void Answers_from_the_ai_are_read_and_tidied()
    {
        var rules = ListPrompt.Parse("""
            ```json
            {"name":" Car combat ","summary":"Cars with guns.","platforms":[],"exclude_platforms":["megadrive"],
             "groups":[{"field":"TEXT","terms":["Shoot","%gun","x"]},{"field":"genre","terms":[]}],
             "exclude_terms":[],"year_from":1800,"year_to":null,"min_players":1,"favourites_only":false,"played":"sometimes"}
            ```
            """);
        Assert.Equal("Car combat", rules.Name);
        var group = Assert.Single(rules.Groups);
        Assert.Equal(RuleField.Text, group.Field);
        Assert.Equal(["shoot", "gun"], group.Terms);
        Assert.Null(rules.YearFrom);
        Assert.Null(rules.MinPlayers);
        Assert.Equal("any", rules.Played);
        Assert.Throws<ListWriterException>(() => ListPrompt.Parse("not json"));
        Assert.Throws<ListWriterException>(() => ListPrompt.Parse("""{"name":"x","groups":[]}"""));
    }
}
