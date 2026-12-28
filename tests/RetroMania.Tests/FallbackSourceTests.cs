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

    internal static FakeHandler Web(Func<HttpRequestMessage, (HttpStatusCode, string)?>? first = null) => new(req =>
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
            Media = SourceOrder.DefaultMedia.Without(SourceKind.Databases),
            Info = SourceOrder.DefaultInfo.Without(SourceKind.Databases),
            MediaTypes = new HashSet<string>(),
        };
        using var service = new MetadataService(db, new AppPaths(Path.Combine(tmp.Path, "data")), () => settings, () => null, new HttpClient(web));

        await service.ProcessAsync(db.GetGame(id)!, settings, CancellationToken.None);

        Assert.Equal("Wikipedia", db.GetGame(id)!.InfoSource);
        Assert.All(asked, host => Assert.EndsWith("wikipedia.org", host, StringComparison.Ordinal));

        // And with the stand-in off as well, nothing is asked at all.
        asked.Clear();
        var none = settings with { Info = settings.Info.Without(SourceKind.Web, SourceKind.Ai), Media = settings.Media.Without(SourceKind.Web, SourceKind.Ai) };
        var again = db.GetGame(id)!;
        again.Description = null;
        await service.ProcessAsync(again, none, CancellationToken.None);
        Assert.Empty(asked);
    }

    internal sealed class FakeAssist : RetroMania.Core.Ai.IAiAssist
    {
        public List<string> Tidied { get; } = [];
        public int Covers { get; private set; }

        /// <summary>What a web search by the AI finds for a title. Titles asked for are in <see cref="Researched"/>.</summary>
        public Dictionary<string, string> Found { get; } = [];

        public List<string> Researched { get; } = [];

        public Task<string?> ResearchAsync(string title, string platform, int? year, CancellationToken ct)
        {
            Researched.Add(title);
            return Task.FromResult(Found.GetValueOrDefault(title));
        }

        /// <summary>What goes wrong for a game of this title, in turn; then the cover is made.</summary>
        public Dictionary<string, Queue<RetroMania.Core.Ai.AiFailure>> Fails { get; } = [];

        public Task<string?> TidyAsync(string title, string platform, string foundText, CancellationToken ct)
        {
            Tidied.Add(foundText);
            return Task.FromResult<string?>("A tidy description of the game, from what was found.");
        }

        public Task<byte[]?> CoverAsync(string title, string platform, int? year, string? genre, string? description, CancellationToken ct)
        {
            if (Fails.TryGetValue(title, out var fails) && fails.TryDequeue(out var kind))
                throw new RetroMania.Core.Ai.AiChatException("no") { Kind = kind };
            Covers++;
            using var bitmap = new SkiaSharp.SKBitmap(16, 24);
            bitmap.Erase(SkiaSharp.SKColors.Purple);
            using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            return Task.FromResult<byte[]?>(png.ToArray());
        }
    }

    [Fact]
    public async Task The_AI_makes_a_cover_when_nothing_has_one_and_only_tidies_text_that_was_found()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        db.AddGames([(new GameRecord { PlatformId = "cd32", Title = "Zzyzx Homebrew Unknown", SortTitle = "zzyzx homebrew unknown" },
            [new GameFileRecord { RootId = root.Id, RelativePath = "zz.cue", Size = 1 }])]);
        var id = db.QueryGames(new GameQuery()).Single().Id;
        var settings = new MetadataSettings { Media = SourceOrder.DefaultMedia.Without(SourceKind.Databases), Info = SourceOrder.DefaultInfo.Without(SourceKind.Databases), MediaTypes = new HashSet<string> { MediaType.BoxFront } };
        var assist = new FakeAssist();
        using var service = new MetadataService(db, new AppPaths(Path.Combine(tmp.Path, "data")), () => settings, () => null,
            new HttpClient(Web(req => req.RequestUri!.Host == "api.github.com" ? (HttpStatusCode.OK, """{"tree":[]}""") : null)))
        {
            Assistant = () => assist,
        };

        await service.ProcessAsync(db.GetGame(id)!, settings, CancellationToken.None);

        // Nothing was found about the game, so nothing is written about it: the AI is never asked to describe from a name.
        Assert.Empty(assist.Tidied);
        Assert.Null(db.GetGame(id)!.Description);
        Assert.Equal(1, assist.Covers);
        Assert.Equal("AI", Assert.Single(db.GetMedia(id)).Source);

        // A second look makes no second cover.
        await service.ProcessAsync(db.GetGame(id)!, settings, CancellationToken.None);
        Assert.Equal(1, assist.Covers);
    }

    [Fact]
    public async Task One_refused_cover_costs_that_game_only_a_busy_service_is_waited_for_and_a_wrong_key_stops_the_AI()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        string[] titles = ["Refused Zzyzx", "Busy Zzyzx", "Fine Zzyzx", "Key Zzyzx", "After Zzyzx"];
        db.AddGames([.. titles.Select((t, i) => (new GameRecord { PlatformId = "cd32", Title = t, SortTitle = t.ToLowerInvariant() },
            (IReadOnlyList<GameFileRecord>)[new GameFileRecord { RootId = root.Id, RelativePath = i + ".cue", Size = 1 }]))]);
        var ids = db.QueryGames(new GameQuery()).ToDictionary(g => g.Title, g => g.Id);
        var settings = new MetadataSettings { Media = SourceOrder.DefaultMedia.Without(SourceKind.Databases), Info = SourceOrder.DefaultInfo.Without(SourceKind.Databases), MediaTypes = new HashSet<string> { MediaType.BoxFront } };
        var assist = new FakeAssist();
        assist.Fails["Refused Zzyzx"] = new([RetroMania.Core.Ai.AiFailure.ThisRequest]);
        assist.Fails["Busy Zzyzx"] = new([RetroMania.Core.Ai.AiFailure.Busy, RetroMania.Core.Ai.AiFailure.Busy]);
        assist.Fails["Key Zzyzx"] = new([RetroMania.Core.Ai.AiFailure.Setup]);
        using var service = new MetadataService(db, new AppPaths(Path.Combine(tmp.Path, "data")), () => settings, () => null,
            new HttpClient(Web(req => req.RequestUri!.Host == "api.github.com" ? (HttpStatusCode.OK, """{"tree":[]}""") : null)))
        {
            Assistant = () => assist,
            AssistBusyWait = TimeSpan.FromMilliseconds(1),
        };

        foreach (var title in titles)
            await service.ProcessAsync(db.GetGame(ids[title])!, settings, CancellationToken.None);

        Assert.Empty(db.GetMedia(ids["Refused Zzyzx"]));
        Assert.Single(db.GetMedia(ids["Busy Zzyzx"]));
        Assert.Single(db.GetMedia(ids["Fine Zzyzx"]));
        Assert.Empty(db.GetMedia(ids["Key Zzyzx"]));
        Assert.Empty(db.GetMedia(ids["After Zzyzx"]));
        Assert.Equal(2, assist.Covers);
    }

    [Fact]
    public async Task A_game_nothing_knows_is_described_from_the_AIs_own_web_search_and_only_from_what_it_found()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        string[] titles = ["Known Zzyzx", "Unknown Zzyzx"];
        db.AddGames([.. titles.Select((t, i) => (new GameRecord { PlatformId = "cd32", Title = t, SortTitle = t.ToLowerInvariant() },
            (IReadOnlyList<GameFileRecord>)[new GameFileRecord { RootId = root.Id, RelativePath = i + ".cue", Size = 1 }]))]);
        var ids = db.QueryGames(new GameQuery()).ToDictionary(g => g.Title, g => g.Id);
        var settings = new MetadataSettings { Media = SourceOrder.DefaultMedia.Without(SourceKind.Databases, SourceKind.Ai), Info = SourceOrder.DefaultInfo.Without(SourceKind.Databases), MediaTypes = new HashSet<string> { MediaType.BoxFront } };
        var assist = new FakeAssist();
        assist.Found["Known Zzyzx"] = "A homebrew platform game released in 2019 for the CD32.";
        using var service = new MetadataService(db, new AppPaths(Path.Combine(tmp.Path, "data")), () => settings, () => null,
            new HttpClient(Web(req => req.RequestUri!.Host == "api.github.com" ? (HttpStatusCode.OK, """{"tree":[]}""") : null)))
        {
            Assistant = () => assist,
        };

        foreach (var title in titles)
            await service.ProcessAsync(db.GetGame(ids[title])!, settings, CancellationToken.None);

        var known = db.GetGame(ids["Known Zzyzx"])!;
        Assert.Equal("A homebrew platform game released in 2019 for the CD32.", known.Description);
        Assert.Equal("AI", known.InfoSource);
        Assert.Null(db.GetGame(ids["Unknown Zzyzx"])!.Description);
        Assert.Equal(titles, assist.Researched);
    }

    [Fact]
    public void The_description_is_read_from_a_web_search_answer_without_its_links()
    {
        Assert.Equal("A maze game for the NES made in 2021 by a small team. It has forty levels.",
            RetroMania.Core.Ai.AiResearch.Read("I searched.\n<description>A maze game for the NES made in 2021 by a small team ([itch.io](https://x.itch.io/g)). It has\nforty [levels](https://e.com).</description>"));
        Assert.Null(RetroMania.Core.Ai.AiResearch.Read("<description></description>"));
        Assert.Null(RetroMania.Core.Ai.AiResearch.Read("A maze game for the NES, with no tags around the words at all."));
        Assert.Null(RetroMania.Core.Ai.AiResearch.Read(null));
        Assert.True(RetroMania.Core.Ai.AiResearch.Supports("claude"));
        Assert.True(RetroMania.Core.Ai.AiResearch.Supports("openai"));
        Assert.False(RetroMania.Core.Ai.AiResearch.Supports("ollama"));
        Assert.False(RetroMania.Core.Ai.AiResearch.Supports("gemini"));
    }

    [Fact]
    public async Task OpenAI_is_asked_with_its_web_search_tool_and_its_answer_is_read()
    {
        string? sent = null;
        string? path = null;
        var handler = new FakeHandler(req =>
        {
            path = req.RequestUri!.AbsolutePath;
            sent = req.Content!.ReadAsStringAsync().Result;
            return (HttpStatusCode.OK, """
                {"output":[{"type":"web_search_call","status":"completed"},
                 {"type":"message","content":[{"type":"output_text","text":"<description>A puzzle game for the Game Boy released in 2020 by one author.</description>","annotations":[]}]}]}
                """);
        });
        var chat = new RetroMania.Core.Ai.OpenAiChat(new HttpClient(handler), "OpenAI", "https://api.openai.com/v1", "k", "gpt-x");

        var text = await new RetroMania.Core.Ai.OpenAiResearch(chat).ResearchAsync("Zzyzx", "Game Boy", 2020, CancellationToken.None);

        Assert.Equal("A puzzle game for the Game Boy released in 2020 by one author.", text);
        Assert.Equal("/v1/responses", path);
        using var body = System.Text.Json.JsonDocument.Parse(sent!);
        Assert.Equal("web_search", body.RootElement.GetProperty("tools")[0].GetProperty("type").GetString());
        Assert.Equal("gpt-x", body.RootElement.GetProperty("model").GetString());
        Assert.Contains("Game: Zzyzx", body.RootElement.GetProperty("input").GetString());
    }

    [Fact]
    public void A_picture_answer_is_read_with_or_without_a_data_prefix()
    {
        Assert.Equal([1, 2, 3], RetroMania.Core.Ai.OpenAiChat.Picture("""{"data":[{"b64_json":"AQID"}]}"""));
        Assert.Equal([1, 2, 3], RetroMania.Core.Ai.OpenAiChat.Picture("""{"data":[{"b64_json":"data:image/png;base64,AQID"}]}"""));
        Assert.Null(RetroMania.Core.Ai.OpenAiChat.Picture("""{"data":[]}"""));
        Assert.Null(RetroMania.Core.Ai.OpenAiChat.Picture("not json"));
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

    internal sealed class FakeHandler(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (status, body) = respond(request);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8) });
        }
    }
}

public class SplitAssistTests
{
    private sealed class Writer(string answer) : RetroMania.Core.Ai.IAiJson
    {
        public string Name => "Fake";
        public string? Asked { get; private set; }

        public Task<string> AskAsync(string system, string user, string schemaName, string schema, CancellationToken ct)
        {
            Asked = user;
            return Task.FromResult(answer);
        }
    }

    [Fact]
    public async Task An_engine_that_only_writes_tidies_info_and_makes_no_cover()
    {
        var writer = new Writer("""{"description":"A fast platform game across six worlds, from what was found."}""");
        var assist = new RetroMania.Core.Ai.SplitAssist(writer, null);

        Assert.Equal("A fast platform game across six worlds, from what was found.", await assist.TidyAsync("Zool", "Amiga", "Zool is a platform game.", CancellationToken.None));
        Assert.Contains("Zool is a platform game.", writer.Asked, StringComparison.Ordinal);
        Assert.Null(await assist.CoverAsync("Zool", "Amiga", 1992, "Platform", null, CancellationToken.None));
    }

    [Fact]
    public async Task With_info_off_nothing_is_tidied_and_an_unreadable_answer_gives_none()
    {
        Assert.Null(await new RetroMania.Core.Ai.SplitAssist(null, null).TidyAsync("Zool", "Amiga", "text", CancellationToken.None));
        Assert.Null(await new RetroMania.Core.Ai.SplitAssist(new Writer("Sure! Zool is great."), null).TidyAsync("Zool", "Amiga", "text", CancellationToken.None));
    }

    private static (LibraryDatabase Db, long Id, MetadataService Service, FallbackSourceTests.FakeAssist Assist) Library(TempDir tmp)
    {
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        db.AddGames([(new GameRecord { PlatformId = "cd32", Title = "Ghosts and Goblins", SortTitle = "ghosts and goblins" },
            [new GameFileRecord { RootId = root.Id, RelativePath = "data.cue", Size = 1 }])]);
        var assist = new FallbackSourceTests.FakeAssist();
        var service = new MetadataService(db, new AppPaths(Path.Combine(tmp.Path, "data")), () => new MetadataSettings(), () => null, new HttpClient(FallbackSourceTests.Web()))
        {
            Assistant = () => assist,
        };
        return (db, db.QueryGames(new GameQuery()).Single().Id, service, assist);
    }

    private static MetadataSettings NoDatabases(params string[] info) => new()
    {
        Media = new SourceOrder(SourceOrder.DefaultMedia.Order, []),
        Info = new SourceOrder(info),
        MediaTypes = new HashSet<string>(),
    };

    [Fact]
    public async Task The_source_higher_in_the_info_order_gives_the_description()
    {
        using var tmp = new TempDir();
        var (db, id, service, assist) = Library(tmp);
        using var _ = service;

        // The AI above the web search: what the search found is tidied by the AI.
        await service.ProcessAsync(db.GetGame(id)!, NoDatabases(SourceKind.Ai, SourceKind.Web), CancellationToken.None);
        Assert.Equal("AI", db.GetGame(id)!.InfoSource);
        Assert.Single(assist.Tidied);

        // The web search moved above the AI: at the next look its own words take the AI's place, and the AI isn't asked.
        await service.ProcessAsync(db.GetGame(id)!, NoDatabases(SourceKind.Web, SourceKind.Ai), CancellationToken.None);
        Assert.Equal("Wikipedia", db.GetGame(id)!.InfoSource);
        Assert.StartsWith("Ghosts 'n Goblins is a 1985", db.GetGame(id)!.Description, StringComparison.Ordinal);
        Assert.Single(assist.Tidied);

        // And back again: the AI, now higher, replaces the web search's words.
        await service.ProcessAsync(db.GetGame(id)!, NoDatabases(SourceKind.Ai, SourceKind.Web), CancellationToken.None);
        Assert.Equal("AI", db.GetGame(id)!.InfoSource);
        Assert.Equal(2, assist.Tidied.Count);
    }

    [Fact]
    public async Task A_source_that_is_not_ticked_is_never_asked()
    {
        using var tmp = new TempDir();
        var (db, id, service, assist) = Library(tmp);
        using var _ = service;

        // Only the web search is ticked for info, and nothing for media: the AI tidies nothing and paints nothing.
        var settings = NoDatabases(SourceKind.Web, SourceKind.Ai) with { MediaTypes = new HashSet<string> { MediaType.BoxFront } };
        settings = settings with { Info = settings.Info.Without(SourceKind.Ai) };
        await service.ProcessAsync(db.GetGame(id)!, settings, CancellationToken.None);

        Assert.Equal("Wikipedia", db.GetGame(id)!.InfoSource);
        Assert.Empty(assist.Tidied);
        Assert.Equal(0, assist.Covers);
        Assert.Empty(db.GetMedia(id));

        // Ticked for media, the AI paints the cover nothing else has.
        await service.ProcessAsync(db.GetGame(id)!, settings with { Media = new SourceOrder(SourceOrder.DefaultMedia.Order, [SourceKind.Ai]) }, CancellationToken.None);
        Assert.Equal(1, assist.Covers);
        Assert.Equal("AI", Assert.Single(db.GetMedia(id)).Source);
    }

    [Fact]
    public async Task A_description_the_user_wrote_is_never_replaced()
    {
        using var tmp = new TempDir();
        var (db, id, service, assist) = Library(tmp);
        using var _ = service;
        var game = db.GetGame(id)!;
        game.Description = "My own words.";
        game.IsEdited = true;

        await service.ProcessAsync(game, NoDatabases(SourceKind.Ai, SourceKind.Web), CancellationToken.None);

        Assert.Equal("My own words.", game.Description);
        Assert.Empty(assist.Tidied);
    }
}
