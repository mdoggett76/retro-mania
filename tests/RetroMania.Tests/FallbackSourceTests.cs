using System.Net;
using System.Text;
using RetroMania.Core.Data;
using RetroMania.Core.Library;
using RetroMania.Core.Metadata;
using RetroMania.Core.Platforms;

namespace RetroMania.Tests;

public class FallbackSourceTests
{
    private const string Search = """
        {"query":{"search":[{"title":"Ghosts 'n Goblins"},{"title":"Ghosts 'n Goblins (video game)"},{"title":"Ghouls 'n Ghosts"}]}}
        """;

    private const string Summary = """
        {"type":"standard","title":"Ghosts 'n Goblins (video game)","description":"1985 video game",
         "extract":"Ghosts 'n Goblins is a 1985 platform video game developed by Capcom for arcades.",
         "originalimage":{"source":"https://example.com/not-wikimedia.png"}}
        """;

    private static FakeHandler Web(Func<HttpRequestMessage, (HttpStatusCode, string)?>? first = null) => new(req =>
    {
        if (first?.Invoke(req) is { } answer)
            return answer;
        var url = req.RequestUri!.AbsoluteUri;
        if (url.Contains("wikipedia.org/w/api.php", StringComparison.Ordinal))
            return (HttpStatusCode.OK, Search);
        if (url.Contains("page/summary/Ghosts_%27n_Goblins_(video_game)", StringComparison.Ordinal)
            || url.Contains("page/summary/Ghosts_%27n_Goblins_%28video_game%29", StringComparison.Ordinal))
            return (HttpStatusCode.OK, Summary);
        return (HttpStatusCode.NotFound, "");
    });

    [Fact]
    public async Task Wikipedia_gives_the_article_about_the_game()
    {
        var client = new WikipediaClient(new HttpClient(Web()));
        var request = new LookupRequest(new GameRecord { Title = "Ghosts and Goblins" }, PlatformCatalog.Get("cd32"), null, null, null);

        var info = (await client.LookUpAsync(request, CancellationToken.None))!;

        Assert.StartsWith("Ghosts 'n Goblins is a 1985", info.Description, StringComparison.Ordinal);
        Assert.Equal(1985, info.Year);
        // Only pictures Wikipedia itself hosts are taken.
        Assert.Empty(info.Media);
    }

    [Fact]
    public async Task Wikipedia_is_not_used_for_an_article_about_something_else()
    {
        var handler = new FakeHandler(req => req.RequestUri!.AbsoluteUri.Contains("api.php", StringComparison.Ordinal)
            ? (HttpStatusCode.OK, """{"query":{"search":[{"title":"Akira"}]}}""")
            : (HttpStatusCode.OK, """{"type":"standard","description":"1988 film by Katsuhiro Otomo","extract":"Akira is a 1988 Japanese animated cyberpunk action film directed by Katsuhiro Otomo."}"""));
        var client = new WikipediaClient(new HttpClient(handler));
        var request = new LookupRequest(new GameRecord { Title = "Akira" }, PlatformCatalog.Get("cd32"), null, null, null);

        Assert.Null(await client.LookUpAsync(request, CancellationToken.None));
    }

    [Fact]
    public async Task A_game_nothing_is_known_about_gets_its_description_from_Wikipedia_and_says_so()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        db.AddGames([(new GameRecord { PlatformId = "cd32", Title = "Ghosts and Goblins", SortTitle = "ghosts and goblins" },
            [new GameFileRecord { RootId = root.Id, RelativePath = "data.cue", Size = 1 }])]);
        var id = db.QueryGames(new GameQuery()).Single().Id;
        var settings = new MetadataSettings
        {
            ScreenScraperDevId = null,
            ScreenScraperDevPassword = null,
            IgdbClientId = null,
            IgdbClientSecret = null,
            MediaTypes = new HashSet<string>(),
        };
        using var service = new MetadataService(db, new AppPaths(Path.Combine(tmp.Path, "data")), () => settings, () => null, new HttpClient(Web()));

        await service.ProcessAsync(db.GetGame(id)!, settings, CancellationToken.None);

        var game = db.GetGame(id)!;
        Assert.StartsWith("Ghosts 'n Goblins is a 1985", game.Description, StringComparison.Ordinal);
        Assert.Equal("Wikipedia", game.InfoSource);
        Assert.Equal(1985, game.Year);
        Assert.Equal(MetadataState.Done, game.MetaState);
    }

    [Fact]
    public async Task The_games_databases_replace_a_description_that_came_from_Wikipedia()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        db.AddGames([(new GameRecord { PlatformId = "megadrive", Title = "Sonic the Hedgehog", SortTitle = "sonic the hedgehog" },
            [new GameFileRecord { RootId = root.Id, RelativePath = "Sonic.md", Size = 1 }])]);
        var id = db.QueryGames(new GameQuery()).Single().Id;
        var first = db.GetGame(id)!;
        first.Description = "From the encyclopedia.";
        first.InfoSource = "Wikipedia";
        first.MetaState = MetadataState.Done;
        db.SaveMetadata(first, []);

        var web = Web(req => req.RequestUri!.Host == "id.twitch.tv"
            ? (HttpStatusCode.OK, """{"access_token":"tok","expires_in":5000000,"token_type":"bearer"}""")
            : req.RequestUri.Host.Contains("igdb", StringComparison.Ordinal)
                ? (HttpStatusCode.OK, """[{"id":2,"name":"Sonic the Hedgehog","summary":"Fast."}]""")
                : null);
        var settings = new MetadataSettings
        {
            ScreenScraperDevId = null,
            ScreenScraperDevPassword = null,
            IgdbClientId = "id",
            IgdbClientSecret = "secret",
            MediaTypes = new HashSet<string>(),
        };
        using var service = new MetadataService(db, new AppPaths(Path.Combine(tmp.Path, "data")), () => settings, () => null, new HttpClient(web));

        await service.ProcessAsync(db.GetGame(id)!, settings, CancellationToken.None);

        var game = db.GetGame(id)!;
        Assert.Equal("Fast.", game.Description);
        Assert.Equal("IGDB", game.InfoSource);
    }

    [Fact]
    public async Task With_the_games_databases_switched_off_only_the_stand_in_is_used()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        db.AddGames([(new GameRecord { PlatformId = "cd32", Title = "Ghosts and Goblins", SortTitle = "ghosts and goblins" },
            [new GameFileRecord { RootId = root.Id, RelativePath = "data.cue", Size = 1 }])]);
        var id = db.QueryGames(new GameQuery()).Single().Id;
        var asked = new List<string>();
        var web = Web(req =>
        {
            asked.Add(req.RequestUri!.Host);
            return null;
        });
        var settings = new MetadataSettings
        {
            ScreenScraperDevId = "dev",
            ScreenScraperDevPassword = "pw",
            IgdbClientId = "id",
            IgdbClientSecret = "secret",
            Databases = false,
            MediaTypes = new HashSet<string>(),
        };
        using var service = new MetadataService(db, new AppPaths(Path.Combine(tmp.Path, "data")), () => settings, () => null, new HttpClient(web));

        await service.ProcessAsync(db.GetGame(id)!, settings, CancellationToken.None);

        Assert.Equal("Wikipedia", db.GetGame(id)!.InfoSource);
        Assert.All(asked, host => Assert.EndsWith("wikipedia.org", host, StringComparison.Ordinal));

        // And with the stand-in off as well, nothing is asked at all.
        asked.Clear();
        var none = settings with { Fallbacks = false };
        var again = db.GetGame(id)!;
        again.Description = null;
        await service.ProcessAsync(again, none, CancellationToken.None);
        Assert.Empty(asked);
    }

    [Fact]
    public void Editing_a_description_marks_it_as_yours()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        db.AddGames([(new GameRecord { PlatformId = "cd32", Title = "Data", SortTitle = "data" },
            [new GameFileRecord { RootId = root.Id, RelativePath = "data.cue", Size = 1 }])]);
        var id = db.QueryGames(new GameQuery()).Single().Id;
        var game = db.GetGame(id)!;
        game.Title = "Ghosts and Goblins";
        db.SaveEdits(game);
        // Renaming alone leaves the description, and its source, open for a look-up to fill.
        Assert.Null(db.GetGame(id)!.InfoSource);

        game.Description = "My own words.";
        db.SaveEdits(game);
        Assert.Equal("you", db.GetGame(id)!.InfoSource);
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (status, body) = respond(request);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8) });
        }
    }
}
