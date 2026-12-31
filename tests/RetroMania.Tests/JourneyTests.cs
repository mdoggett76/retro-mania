using Mania.Common.Ai;
using RetroMania.Core.Ai;
using RetroMania.Core.Data;
using RetroMania.Core.Library;
using RetroMania.Core.Lists;

namespace RetroMania.Tests;

public class JourneyTests
{
    private static readonly ListContext Context = new([new ListPlatform("amiga", "Amiga", "Commodore", 4), new ListPlatform("snes", "SNES", "Nintendo", 2)], ["Platform", "Shooter"]);

    private static LibraryDatabase Library(TempDir tmp)
    {
        var db = new LibraryDatabase(new AppPaths(tmp.Path).Database);
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", tmp.Path + Path.DirectorySeparatorChar, false);
        (string Platform, string Title, int Year)[] games =
        [
            ("amiga", "Turrican", 1990), ("amiga", "Turrican II", 1991), ("amiga", "Superfrog", 1993),
            ("amiga", "Zool", 1992), ("snes", "Super Mario World", 1990), ("snes", "Donkey Kong Country", 1994),
        ];
        foreach (var (platform, title, year) in games)
        {
            var g = new GameRecord { PlatformId = platform, Title = title, SortTitle = title.ToLowerInvariant(), Year = year, Genre = "Platform" };
            db.AddGames([(g, [new GameFileRecord { RootId = root.Id, RelativePath = title + ".rom", Size = 1 }])]);
        }
        return db;
    }

    /// <summary>Answers the first question with search rules and the second with whatever the test gives.</summary>
    private sealed class FakeAi(string stops) : IAiJson
    {
        public List<string> Asked { get; } = [];
        public string Name => "Fake";

        public Task<string> AskAsync(string system, string user, string schemaName, string schema, CancellationToken ct)
        {
            Asked.Add(user);
            return Task.FromResult(schemaName == "journey" ? stops : """
                {"platforms":[],"exclude_platforms":[],"exclude_terms":[],"year_from":null,"year_to":null,"min_players":null,"favourites_only":false,
                "groups":[{"field":"genre","terms":["platform"]}],"played":"played","reply":"Platform games.","like":null,"chipset":"any","sort":"most_played","limit":3,"wants":"count"}
                """);
        }
    }

    [Fact]
    public async Task A_journey_is_planned_from_owned_games_saved_and_shows_progress()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        var ai = new FakeAi("""
            {"name":"\"Jump Through the 90s\"","intro":"Platform games year by year.","stops":[
              {"game":1,"note":"Where it starts."},{"game":99,"note":"Not in the list."},{"game":1,"note":"A repeat."},
              {"game":3,"note":"Third."},{"game":2,"note":"Second."}]}
            """);

        var draft = await JourneyPlanner.PlanAsync(ai, db, "platform games through the 90s", Context, null, CancellationToken.None);
        var id = db.AddJourney(draft, "platform games through the 90s");

        Assert.Equal("Jump Through the 90s", draft.Name);
        Assert.Equal(3, draft.Stops.Count);
        // The AI was shown all six games, though the question step asked for three it had played.
        Assert.Contains("6. ", ai.Asked[1], StringComparison.Ordinal);
        var journey = Assert.Single(db.GetJourneys());
        Assert.Equal("Platform games year by year.", journey.Intro);
        var stops = db.GetJourneyStops(id);
        Assert.Equal(draft.Stops.Select(s => s.Game.Title), stops.Select(s => s.Game.Title));
        Assert.Equal("Where it starts.", stops[0].Note);
        Assert.DoesNotContain(stops, s => s.Visited);

        db.RecordPlay(stops[1].Game.Id, DateTime.UtcNow.AddMinutes(-5), 300, "RetroArch");
        Assert.Equal([false, true, false], db.GetJourneyStops(id).Select(s => s.Visited));

        // A stop goes when its game leaves the library, and the journey goes with its stops.
        db.DeleteGames([stops[0].Game.Id]);
        Assert.Equal(2, db.GetJourneyStops(id).Count);
        db.DeleteJourney(id);
        Assert.Empty(db.GetJourneys());
    }

    [Fact]
    public async Task An_answer_that_cannot_be_read_still_gives_a_journey_oldest_first()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);

        var draft = await JourneyPlanner.PlanAsync(new FakeAi("I'd suggest Turrican!"), db, "platform games", Context, null, CancellationToken.None);

        Assert.Equal("platform games", draft.Name);
        Assert.Equal(6, draft.Stops.Count);
        Assert.Equal(1990, draft.Stops[0].Game.Year);
        Assert.Equal(1994, draft.Stops[^1].Game.Year);
    }
}
