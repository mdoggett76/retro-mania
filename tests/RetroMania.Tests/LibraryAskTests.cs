using Mania.Common.Ai;
using RetroMania.Core.Ai;
using RetroMania.Core.Data;
using RetroMania.Core.Lists;

namespace RetroMania.Tests;

public class LibraryAskTests
{
    private sealed class FakeAi(string answer) : IAiJson
    {
        public string Name => "Fake";
        public string? Asked { get; private set; }

        public Task<string> AskAsync(string system, string user, string schemaName, string schema, CancellationToken ct)
        {
            Asked = user;
            return Task.FromResult(answer);
        }
    }

    private static readonly ListContext Context = new(
        [new ListPlatform("amiga", "Amiga", "Commodore", 3), new ListPlatform("snes", "SNES", "Nintendo", 1)], ["Platform", "Racing", "Shooter"]);

    private static LibraryDatabase Library(TempDir tmp)
    {
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        GameRecord Game(string platform, string title, string genre, int year, long played = 0) => new()
        {
            PlatformId = platform,
            Title = title,
            SortTitle = title.ToLowerInvariant(),
            Genre = genre,
            Year = year,
            PlaySeconds = played,
            PlayCount = played > 0 ? 1 : 0,
            LastPlayed = played > 0 ? "2026-12-01T10:00:00Z" : null,
        };
        var n = 0;
        foreach (var g in new[]
                 {
                     Game("amiga", "Turrican", "Platform, Shooter", 1990, played: 3600),
                     Game("amiga", "Turrican II", "Platform, Shooter", 1991),
                     Game("amiga", "Lotus Turbo Challenge", "Racing", 1990, played: 60),
                     Game("snes", "Super Mario World", "Platform", 1990),
                 })
            db.AddGames([(g, [new GameFileRecord { RootId = root.Id, RelativePath = $"g{n++}.rom", Size = 1 }])]);
        foreach (var g in db.QueryGames(new GameQuery()))
        {
            if (g.Title == "Turrican")
                db.RecordPlay(g.Id, new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc), 3600, "RetroArch");
            else if (g.Title == "Lotus Turbo Challenge")
                db.RecordPlay(g.Id, new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc), 60, "RetroArch");
        }
        return db;
    }

    private const string Rules = """
        "platforms":[],"exclude_platforms":[],"exclude_terms":[],"year_from":null,"year_to":null,"min_players":null,"favourites_only":false
        """;

    [Fact]
    public async Task A_question_is_answered_with_games_from_the_library_only()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        var ai = new FakeAi("{" + Rules + """
            ,"groups":[{"field":"genre","terms":["platform"]}],"played":"not_played",
            "reply":"Platform games you haven't played yet.","like":null,"chipset":"any","sort":"title","limit":12,"wants":"games"}
            """);

        var answer = await LibraryAsk.AskAsync(ai, db, "which platform games haven't I played?", Context, CancellationToken.None);

        Assert.Equal("which platform games haven't I played?", ai.Asked);
        Assert.Equal(["Super Mario World", "Turrican II"], answer.Games.Select(g => g.Title));
        Assert.Equal("Platform games you haven't played yet.", answer.Text);
    }

    [Fact]
    public async Task A_follow_on_question_is_asked_with_the_ones_before_it_and_keeps_what_they_were_about()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        var first = new FakeAi("{" + Rules.Replace("\"platforms\":[]", "\"platforms\":[\"amiga\"]") + """
            ,"groups":[{"field":"genre","terms":["platform"]}],"played":"any",
            "reply":"Amiga platform games.","like":null,"chipset":"any","sort":"title","limit":12,"wants":"games","follows_on":false}
            """);
        var history = new List<AskTurn>();
        var one = await LibraryAsk.AskAsync(first, db, "Amiga platform games", Context, history, CancellationToken.None);
        Assert.Equal(["Turrican", "Turrican II"], one.Games.Select(g => g.Title));
        Assert.Equal("Amiga platform games", first.Asked);
        history.Add(one.Turn!);

        // "Those" names no machine: without the thread the Amiga rule would be dropped as one the question never asked for.
        var second = new FakeAi("{" + Rules.Replace("\"platforms\":[]", "\"platforms\":[\"amiga\"]") + """
            ,"groups":[{"field":"genre","terms":["platform"]}],"played":"not_played",
            "reply":"The ones you haven't played.","like":null,"chipset":"any","sort":"title","limit":12,"wants":"games","follows_on":true}
            """);
        var two = await LibraryAsk.AskAsync(second, db, "which of those haven't I tried?", Context, history, CancellationToken.None);
        Assert.Equal(["Turrican II"], two.Games.Select(g => g.Title));
        Assert.Contains("1. \"Amiga platform games\"", second.Asked);
        Assert.Contains("(found 2 games)", second.Asked);
        Assert.EndsWith("The user now asks: which of those haven't I tried?", second.Asked);
        Assert.Equal("Amiga platform games which of those haven't I tried?", two.Turn!.Thread);
    }

    [Fact]
    public async Task A_new_subject_does_not_inherit_the_last_questions_machine()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        var history = new List<AskTurn> { new("Amiga platform games", "{}", 2, "Amiga platform games") };
        // The model wrongly keeps the Amiga but says this is a new subject: the machine goes, as the question names none.
        var ai = new FakeAi("{" + Rules.Replace("\"platforms\":[]", "\"platforms\":[\"amiga\"]") + """
            ,"groups":[{"field":"genre","terms":["platform"]}],"played":"any",
            "reply":"Platform games.","like":null,"chipset":"any","sort":"title","limit":12,"wants":"games","follows_on":false}
            """);
        var answer = await LibraryAsk.AskAsync(ai, db, "show me platform games", Context, history, CancellationToken.None);
        Assert.Equal(["Super Mario World", "Turrican", "Turrican II"], answer.Games.Select(g => g.Title));
        Assert.Equal("show me platform games", answer.Turn!.Thread);
    }

    [Fact]
    public void How_many_gives_the_number()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        var plan = LibraryAsk.Parse("{" + Rules + """
            ,"groups":[],"platforms":["Commodore Amiga","amiga"],"played":"any",
            "reply":"Amiga games in your library:","like":null,"chipset":"any","sort":"best_rated","limit":12,"wants":"count"}
            """.Replace("\"platforms\":[],", "", StringComparison.Ordinal), Context);

        var answer = LibraryAsk.Answer(db, plan);

        Assert.Equal(3, answer.Total);
        Assert.Equal("Amiga games in your library: 3.", answer.Text);
    }

    [Fact]
    public void Games_like_one_you_own_come_from_its_similar_games()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        var plan = LibraryAsk.Parse("{" + Rules + """
            ,"groups":[{"field":"genre","terms":["racing"]}],"played":"any",
            "reply":"Games like that one.","like":"Turrican","chipset":"any","sort":"best_rated","limit":5,"wants":"games"}
            """, Context);

        var answer = LibraryAsk.Answer(db, plan);

        // The user's Turrican decides, not the AI's guess at its genre; the game itself is never offered back.
        Assert.Contains(answer.Games, g => g.Title == "Turrican II");
        Assert.DoesNotContain(answer.Games, g => g.Title is "Turrican" or "Lotus Turbo Challenge");
    }

    [Fact]
    public void Most_played_leaves_out_games_never_played()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        var plan = LibraryAsk.Parse("{" + Rules + """
            ,"groups":[],"played":"any","reply":"Your most played games.","like":null,"chipset":"any","sort":"most_played","limit":10,"wants":"games"}
            """, Context);

        var answer = LibraryAsk.Answer(db, plan);

        Assert.Equal(["Turrican", "Lotus Turbo Challenge"], answer.Games.Select(g => g.Title));
    }

    [Fact]
    public void A_question_that_is_not_about_the_library_shows_no_games()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        var plan = LibraryAsk.Parse("{" + Rules + """
            ,"groups":[],"played":"any","reply":"I can only answer questions about the games in this library.","like":null,"chipset":"any","sort":"best_rated","limit":12,"wants":"games"}
            """, Context);

        var answer = LibraryAsk.Answer(db, plan);

        Assert.Empty(answer.Games);
        Assert.StartsWith("I can only answer", answer.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Slips_a_small_model_makes_are_put_right_from_the_question()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        // A machine the question never named, "unplayed" written as a search word, and a play-time order for games never played.
        var plan = LibraryAsk.Parse("""
            {"platforms":["snes"],"exclude_platforms":[],"exclude_terms":[],"year_from":null,"year_to":null,"min_players":null,"favourites_only":false,
            "groups":[{"field":"genre","terms":["platform"]},{"field":"text","terms":["unplayed","not played"]}],"played":"any",
            "reply":"Which platform games haven't I played yet?","like":null,"chipset":"any","sort":"recently_played","limit":12,"wants":"games"}
            """, Context, "Which platform games haven't I played yet?");

        Assert.Empty(plan.Rules.Platforms);
        Assert.Equal("not_played", plan.Rules.Played);
        Assert.Single(plan.Rules.Groups);
        Assert.Equal("best_rated", plan.Sort);
        Assert.Equal("Here is what I found.", plan.Reply);
        Assert.Equal(["Super Mario World", "Turrican II"], LibraryAsk.Answer(db, plan).Games.Select(g => g.Title).Order());
    }

    [Fact]
    public void Slips_about_play_are_put_right()
    {
        // "Haven't played" written as words to find in a game's details: no game has them, so nothing would match.
        var unplayed = LibraryAsk.Parse("{" + Rules + """
            ,"groups":[{"field":"genre","terms":["platform"],"weak_terms":[]},{"field":"text","terms":["not played","unplayed","haven't played","not played yet"],"weak_terms":[]}],"played":"not_played","reply":"Platform games you haven't played yet.","like":null,"chipset":"any","sort":"random","limit":12,"wants":"games"}
            """, Context, "Which platform games haven't I played yet?");
        var group = Assert.Single(unplayed.Rules.Groups);
        Assert.Equal(["platform"], group.Terms);
        Assert.Equal("not_played", unplayed.Rules.Played);

        // "What did I last play" names no time: a "today" the model added is dropped, and the order kept.
        var last = LibraryAsk.Parse("{" + Rules + """
            ,"groups":[],"played":"any","reply":"The game you last played:","like":null,"chipset":"any","sort":"recently_played","limit":1,"wants":"games","played_from":"2026-12-31","played_to":"2026-12-31"}
            """, Context, "What game did I last play");
        Assert.False(last.HasPlayPeriod);
        Assert.Equal("recently_played", last.Sort);

        // A time the question does name, in words the app doesn't read itself, is the model's to give.
        var named = LibraryAsk.Parse("{" + Rules + """
            ,"groups":[],"played":"any","reply":"What you played:","like":null,"chipset":"any","sort":"most_played","limit":12,"wants":"games","played_from":"2026-12-24","played_to":"2026-12-26"}
            """, Context, "What did I play over Christmas");
        Assert.Equal(new DateOnly(2026, 12, 24), named.PlayedFrom);
    }

    [Fact]
    public void A_question_can_be_about_what_was_played_during_a_time()
    {
        var today = new DateOnly(2026, 12, 31);
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), LibraryAsk.PlayPeriod("What are my most played games in December 2026, not including Steam", today));
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), LibraryAsk.PlayPeriod("what did I play last month", today));
        Assert.Equal((new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31)), LibraryAsk.PlayPeriod("Games I played in 2025", today));
        Assert.Equal((new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31)), LibraryAsk.PlayPeriod("most played in march", today));
        Assert.Equal((today, today), LibraryAsk.PlayPeriod("what have I played today", today));
        // Not about play, or no time named: release years stay release years.
        Assert.Null(LibraryAsk.PlayPeriod("Platform games from 1990", today));
        Assert.Null(LibraryAsk.PlayPeriod("What are my most played games", today));
        Assert.Null(LibraryAsk.PlayPeriod("Which games may I have played on the Amiga", today));

        // The library's own sessions are recent, so these are put in 2024.
        using var tmp = new TempDir();
        var db = Library(tmp);
        var games = db.QueryGames(new GameQuery());
        long Id(string title) => games.Single(g => g.Title == title).Id;
        db.RecordPlay(Id("Turrican II"), new DateTime(2024, 12, 10, 12, 0, 0, DateTimeKind.Utc), 500, "test");
        db.RecordPlay(Id("Super Mario World"), new DateTime(2024, 12, 11, 12, 0, 0, DateTimeKind.Utc), 900, "test");
        db.RecordPlay(Id("Lotus Turbo Challenge"), new DateTime(2024, 11, 5, 12, 0, 0, DateTimeKind.Utc), 9000, "test");

        // A small model writes the time played as release years and leaves the play fields empty: the question puts it right.
        var plan = LibraryAsk.Parse("{" + Rules.Replace("\"year_from\":null,\"year_to\":null", "\"year_from\":2024,\"year_to\":2024") + """
            ,"groups":[],"played":"any","reply":"Your most played games in December 2024:","like":null,"chipset":"any","sort":"best_rated","limit":12,"wants":"games"}
            """, Context, "What are my most played games in December 2024");
        Assert.Null(plan.Rules.YearFrom);
        Assert.Equal(new DateOnly(2024, 12, 1), plan.PlayedFrom);
        Assert.Equal(["Super Mario World", "Turrican II"], LibraryAsk.Answer(db, plan).Games.Select(g => g.Title));

        // The AI's own dates are used when the question's words give none away.
        var given = LibraryAsk.Parse("{" + Rules + """
            ,"groups":[],"played":"any","reply":"Played in the autumn:","like":null,"chipset":"any","sort":"most_played","limit":12,"wants":"games",
            "played_from":"2024-11-01","played_to":"2024-11-30"}
            """, Context, "What did I play in the autumn");
        Assert.Equal(["Lotus Turbo Challenge"], LibraryAsk.Answer(db, given).Games.Select(g => g.Title));
        // "Not including the SNES": a list of every other machine the model thought of becomes one machine left out.
        var without = LibraryAsk.Parse("{" + Rules.Replace("\"platforms\":[]", "\"platforms\":[\"amiga\"]") + """
            ,"groups":[],"played":"any","reply":"Most played in December 2024:","like":null,"chipset":"any","sort":"most_played","limit":12,"wants":"games"}
            """, Context, "What are my most played games in December 2024, not including the SNES");
        Assert.Empty(without.Rules.Platforms);
        Assert.Equal(["snes"], without.Rules.ExcludePlatforms);
        Assert.Equal(["Turrican II"], LibraryAsk.Answer(db, without).Games.Select(g => g.Title));
        Assert.Contains("played_from", LibraryAsk.Schema);
        Assert.StartsWith("Today is 2026-12-31.", LibraryAsk.System(Context, today));
    }

    [Fact]
    public void A_chipset_the_question_never_named_is_dropped()
    {
        const string json = """
            ,"groups":[],"played":"any","reply":"Your most played games on the Amiga:","like":null,"chipset":"aga","sort":"most_played","limit":12,"wants":"games"}
            """;
        Assert.Null(LibraryAsk.Parse("{" + Rules + json, Context, "What are my most played games on the Amiga").Chipset);
        Assert.NotNull(LibraryAsk.Parse("{" + Rules + json, Context, "What are my most played AGA games").Chipset);
        Assert.NotNull(LibraryAsk.Parse("{" + Rules + json, Context, "Most played games for the A1200").Chipset);
    }

    [Fact]
    public void Two_player_games_is_not_a_question_about_what_has_been_played()
    {
        var plan = LibraryAsk.Parse("{" + Rules + """
            ,"groups":[],"played":"any","reply":"Two player games.","like":null,"chipset":"any","sort":"most_played","limit":12,"wants":"games"}
            """, Context, "Two player games from the 90s");

        Assert.Equal("best_rated", plan.Sort);

        // A question about the last game played keeps its order, even with a slip of the finger in "play".
        foreach (var question in new[] { "What game did I last p[lay", "What was my last game", "What have I been on lately" })
        {
            var last = LibraryAsk.Parse("{" + Rules + """
                ,"groups":[],"played":"any","reply":"The last game you played:","like":null,"chipset":"any","sort":"recently_played","limit":1,"wants":"games"}
                """, Context, question);
            Assert.Equal("recently_played", last.Sort);
        }
    }

    [Fact]
    public void A_machine_the_question_names_is_kept()
    {
        var plan = LibraryAsk.Parse("{" + Rules.Replace("\"platforms\":[],", "\"platforms\":[\"amiga\"],", StringComparison.Ordinal) + """
            ,"groups":[{"field":"genre","terms":["racing"]}],"played":"any","reply":"Racing games on your Amiga.","like":null,"chipset":"any","sort":"title","limit":12,"wants":"games"}
            """, Context, "racing games on my Amiga");

        Assert.Equal(["amiga"], plan.Rules.Platforms);
    }

    [Fact]
    public void The_schema_asks_for_every_field()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(LibraryAsk.Schema);
        var required = doc.RootElement.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("reply", required);
        Assert.Contains("sort", required);
        Assert.DoesNotContain("name", required);
    }
}
