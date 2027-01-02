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

    private sealed class CheckingAi(Func<string, string> answer) : Mania.Common.Ai.IAiJson
    {
        public List<string> Asked { get; } = [];

        public string Name => "Test AI";

        public Task<string> AskAsync(string system, string user, string schemaName, string schema, CancellationToken ct)
        {
            Asked.Add(user);
            return Task.FromResult(answer(user));
        }
    }

    [Fact]
    public async Task The_ai_check_takes_games_out_of_a_list_and_reads_each_game_once()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        var rules = new GameListRules { Groups = [new RuleGroup(RuleField.Genre, ["racing"])] }.Cleaned();
        Assert.Equal(4, Titles(db, rules).Count);

        // The AI is shown every game with its machine, genre and description, and names the one that doesn't belong.
        var ai = new CheckingAi(user =>
        {
            var line = user.Split('\n').Single(l => l.Contains("Excitebike", StringComparison.Ordinal));
            return "{\"remove\":[" + line[..line.IndexOf('.')] + "]}";
        });
        var result = await ListReview.RunAsync(ai, db, "racing with fighting", rules, null, CancellationToken.None);
        Assert.Equal((4, 1, 0), (result.Looked, result.TakenOut, result.Left));
        Assert.Contains("Spy Hunter (", ai.Asked.Single());
        Assert.Contains("[Racing, Shooter]: Drive a car armed with machine guns", ai.Asked.Single());
        Assert.Equal(["Excitebike"], result.Rules.Dropped);

        // What it found is kept with the rules, so the list stays free of the game with no AI.
        var saved = GameListRules.FromJson(result.Rules.ToJson())!;
        Assert.DoesNotContain("Excitebike", Titles(db, saved));
        Assert.Equal(3, Titles(db, saved).Count);
        Assert.Contains(saved.Describe(p => p), l => l == "Taken out by the AI check: Excitebike");

        // A second check has nothing new to read and asks nothing.
        var again = await ListReview.RunAsync(ai, db, "racing with fighting", saved, null, CancellationToken.None);
        Assert.Equal(0, again.Looked);
        Assert.Single(ai.Asked);

        // An answer that makes no sense, or that would empty the list, takes nothing out.
        Assert.Empty(ListReview.Parse("not json", 5));
        Assert.Empty(ListReview.Parse("{\"remove\":[0,6,\"x\"]}", 5));
        Assert.Empty(ListReview.Parse("{\"remove\":[1,2,3,4,5,6,7,8,9,10]}", 10));
        Assert.Equal([1, 3], ListReview.Parse("{\"remove\":[2,4,2]}", 5));

        // A model that writes an entry for every game: the ones it says fit stay, and the rest go, even when that is nearly all.
        static string Entry(int n, bool fits) => $"{{\"number\":{n},\"really_about\":\"x\",\"fits_request\":{(fits ? "true" : "false")}}}";
        var every = "{\"remove\":[" + string.Join(',', Enumerable.Range(1, 10).Select(n => Entry(n, n == 4))) + "]}";
        Assert.Equal([0, 1, 2, 4, 5, 6, 7, 8, 9], ListReview.Parse(every, 10));

        // An answer cut short is read as far as its last whole entry; the games after it were not got through.
        var cut = "{\"remove\":[" + Entry(1, false) + "," + Entry(2, true) + "," + Entry(3, false) + ",{\"number\":4,\"really_ab";
        var (remove, covered) = ListReview.Read(cut, 10);
        Assert.Equal([0, 2], remove);
        Assert.Equal(3, covered);
        Assert.Equal(0, ListReview.Read("not json", 5).Covered);
        Assert.Equal(5, ListReview.Read("{\"remove\":[]}", 5).Covered);

        // What the AI reads of a long description: its start and, when the word that found the game comes later, the passage around it.
        var story = string.Join(' ', Enumerable.Repeat("A general threatens the world.", 12)) + " You must fly an Apache on a series of missions. " + new string('z', 300);
        var excerpt = ListReview.Excerpt(story, ["helicopter", "fly"]);
        Assert.StartsWith("A general threatens the world.", excerpt);
        Assert.Contains("fly an Apache", excerpt);
        Assert.True(excerpt.Length < 500);
        Assert.Equal("short", ListReview.Excerpt("short", ["fly"]));
        Assert.DoesNotContain("zzz", ListReview.Excerpt(story, ["butterfly"]));
    }

    [Fact]
    public async Task A_failed_ai_check_leaves_the_list_as_it_was()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        var rules = new GameListRules { Groups = [new RuleGroup(RuleField.Genre, ["racing"])] }.Cleaned();
        var ai = new CheckingAi(_ => throw new Mania.Common.Ai.AiChatException("The AI is not answering."));
        var e = await Assert.ThrowsAsync<Mania.Common.Ai.AiChatException>(() => ListReview.RunAsync(ai, db, "racing", rules, null, CancellationToken.None));
        Assert.Equal("The AI is not answering.", e.Message);
    }

    [Fact]
    public void Punctuation_in_a_lists_words_and_in_a_games_text_is_read_the_same_way()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        GameRecord G(string title, string genre, string text) =>
            new() { PlatformId = "dos", Title = title, SortTitle = title.ToLowerInvariant(), Genre = genre, Description = text };
        var games = new[]
        {
            G("R-Type", "Shoot-'Em-Up", "A side-scrolling shooter.\nPilot the R-9."),
            G("Star Quest", "Adventure", "A sci-fi adventure\nwith robots."),
            G("Final Fight", "Beat 'em up", "Clean up the streets."),
            G("Prototype", "Puzzle", "Type the words."),
        };
        var i = 0;
        db.AddGames(games.Select(g => (g, (IReadOnlyList<GameFileRecord>)[new GameFileRecord { RootId = root.Id, RelativePath = $"p{i++}.zip", Size = 1 }])));
        List<string> With(string field, string term) => Titles(db, new GameListRules { Groups = [new RuleGroup(field, [term])] });

        Assert.Equal(["R-Type"], With(RuleField.Text, "shoot 'em up"));
        Assert.Equal(["R-Type"], With(RuleField.Text, "shoot-em-up"));
        Assert.Equal(["R-Type"], With(RuleField.Title, "r-type"));
        Assert.Equal(["Star Quest"], With(RuleField.Text, "sci-fi"));
        Assert.Equal(["Final Fight"], With(RuleField.Genre, "beat em up"));
        // A word at the end of a line is still a whole word.
        Assert.Equal(["Star Quest"], With(RuleField.Text, "adventure").Where(t => t == "Star Quest"));
        Assert.Equal(["R-Type"], With(RuleField.Text, "shooter"));
    }

    [Fact]
    public void A_search_finds_a_name_however_its_punctuation_is_typed()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        var titles = new[] { "R-Type", "R-Type Leo", "Pac-Man 2", "Pacman Plus", "Super Type", "Ghosts'n Goblins" };
        var i = 0;
        db.AddGames(titles.Select(t => (new GameRecord { PlatformId = "dos", Title = t, SortTitle = t.ToLowerInvariant() },
            (IReadOnlyList<GameFileRecord>)[new GameFileRecord { RootId = root.Id, RelativePath = $"s{i++}.zip", Size = 1 }])));
        List<string> Find(string text, IReadOnlyList<string>? fields = null) =>
            db.QueryGames(new GameQuery(Search: text, SearchFields: fields)).Select(g => g.Title).Order().ToList();

        Assert.Equal(["R-Type", "R-Type Leo"], Find("R-Type"));
        Assert.Equal(["R-Type", "R-Type Leo"], Find("rtype"));
        Assert.Equal(["R-Type", "R-Type Leo"], Find("r type"));
        Assert.Equal(["R-Type", "R-Type Leo"], Find("r.type"));
        // A word with punctuation in it, followed by another word: this found nothing before.
        Assert.Equal(["R-Type Leo"], Find("r-type leo"));
        Assert.Equal(["Pac-Man 2"], Find("pac-man 2"));
        Assert.Equal(["Pac-Man 2", "Pacman Plus"], Find("pacman"));
        Assert.Equal(["Pac-Man 2", "Pacman Plus"], Find("pac man"));
        Assert.Equal(["Ghosts'n Goblins"], Find("ghosts n goblins"));
        Assert.Equal(["Ghosts'n Goblins"], Find("ghostsn goblins"));
        // A search kept to another detail doesn't read titles, run together or not.
        Assert.Empty(Find("rtype", ["Publisher"]));
    }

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
    public void A_list_cut_to_a_number_keeps_its_best_rated_games_when_it_asks_for_a_rating()
    {
        static IReadOnlyList<GameRecord> One(string title, int? rating, int copies = 1) =>
            [.. Enumerable.Range(0, copies).Select(_ => new GameRecord { Title = title, SortTitle = title.ToLowerInvariant(), PlatformId = "amiga", Rating = rating })];
        IReadOnlyList<IReadOnlyList<GameRecord>> games = [One("Anarchy", 100), One("Banshee", 80, copies: 2), One("Commando", 80), One("Stardust", 85), One("Uridium 2", 95, copies: 3)];
        static string[] Titles(IReadOnlyList<IReadOnlyList<GameRecord>> kept) => [.. kept.Select(g => g[0].Title)];

        // A "best of" list: the three best rated, still in the order they came in; copies of a game count once.
        Assert.Equal(["Anarchy", "Stardust", "Uridium 2"], Titles(ListCut.Take(games, 3, bestRated: true)));
        Assert.Equal(3, ListCut.Take(games, 3, bestRated: true)[2].Count);
        // Games that tie keep the earlier one.
        Assert.Equal(["Anarchy", "Banshee", "Stardust", "Uridium 2"], Titles(ListCut.Take(games, 4, bestRated: true)));
        // Any other list keeps the first so many; no number, or one too big, keeps them all.
        Assert.Equal(["Anarchy", "Banshee", "Commando"], Titles(ListCut.Take(games, 3, bestRated: false)));
        Assert.Same(games, ListCut.Take(games, 0, bestRated: true));
        Assert.Same(games, ListCut.Take(games, 9, bestRated: true));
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
        // The games left out only for having no rating can be named, so the list can say how many there are.
        var unrated = db.GetUnratedListTitles(new GameListRules { Groups = [new RuleGroup(RuleField.Genre, ["racing"])], MinRating = 80 });
        Assert.DoesNotContain("Spy Hunter", unrated);
        Assert.DoesNotContain("Road Rash", unrated);
        Assert.Equal(Titles(db, new GameListRules { Groups = [new RuleGroup(RuleField.Genre, ["racing"])] }).Except(["Spy Hunter", "Road Rash"]).Order(), unrated.Order());
        Assert.Empty(db.GetUnratedListTitles(new GameListRules { Groups = [new RuleGroup(RuleField.Genre, ["racing"])] }));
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
