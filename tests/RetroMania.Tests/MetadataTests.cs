using System.Net;
using System.Text;
using RetroMania.Core.Data;
using RetroMania.Core.Library;
using RetroMania.Core.Metadata;
using RetroMania.Core.Platforms;
using RetroMania.Core.Security;
using SkiaSharp;

namespace RetroMania.Tests;

public class MetadataTests
{
    [Theory]
    [InlineData("Legend of Zelda, The - A Link to the Past (Europe)", "The Legend of Zelda: A Link to the Past")]
    [InlineData("Beavis _ Butt-Head (USA)", "Beavis and Butt-Head")]
    [InlineData("Pokemon - Red Version (USA, Europe)", "Pokémon Red Version")]
    public void Title_keys_ignore_punctuation_articles_and_regions(string thumbnailName, string libraryTitle) =>
        Assert.Equal(TitleMatch.Key(libraryTitle), TitleMatch.Key(thumbnailName));

    [Fact]
    public void Safe_names_replace_the_characters_libretro_replaces() =>
        Assert.Equal("Q_bert's Qubes (USA)", LibretroThumbnails.SafeName("Q*bert's Qubes (USA)"));

    [Fact]
    public void Thumbnail_index_prefers_the_exact_name_then_the_preferred_region()
    {
        var index = new LibretroThumbnails.SystemIndex(
        [
            "Named_Boxarts/Sonic The Hedgehog (USA, Europe).png",
            "Named_Boxarts/Sonic The Hedgehog (Japan).png",
            "Named_Boxarts/Sonic The Hedgehog (Europe) (Beta).png",
            "Named_Boxarts/Mario Bros. (World).png",
            "Named_Snaps/Mario Bros. (World).png",
        ]);

        var exact = new GameRecord { Title = "Mario Bros.", DbName = "Mario Bros. (World)" };
        Assert.Equal("Mario Bros. (World)", index.Find("Named_Boxarts", exact, "Europe"));
        Assert.Equal("Mario Bros. (World)", index.Find("Named_Snaps", exact, "Europe"));
        Assert.Null(index.Find("Named_Titles", exact, "Europe"));

        var loose = new GameRecord { Title = "Sonic the Hedgehog" };
        Assert.Equal("Sonic The Hedgehog (USA, Europe)", index.Find("Named_Boxarts", loose, "Europe"));
        Assert.Equal("Sonic The Hedgehog (Japan)", index.Find("Named_Boxarts", loose, "Japan"));
    }

    [Fact]
    public void Prototype_art_is_used_only_for_prototypes()
    {
        var index = new LibretroThumbnails.SystemIndex(["Named_Boxarts/Off the Wall (USA) (Proto).png"]);
        Assert.Null(index.Find("Named_Boxarts", new GameRecord { Title = "Off the Wall" }, "Europe"));
        Assert.NotNull(index.Find("Named_Boxarts", new GameRecord { Title = "Off the Wall", Tags = "Proto" }, "Europe"));
    }

    [Fact]
    public void Merge_keeps_library_data_and_fills_gaps()
    {
        var game = new GameRecord { Title = "Sonic", Year = 1991, Genre = "Platform" };
        var igdb = new FoundInfo { Description = "Fast blue hedgehog.", Series = "Sonic the Hedgehog", Year = 1990, Rating = 84, SourceId = 7 };
        igdb.Genres.Add("Platform");
        MetadataService.Merge(game, null, igdb);

        Assert.Equal(1991, game.Year);
        Assert.Equal("Platform", game.Genre);
        Assert.Equal("Fast blue hedgehog.", game.Description);
        Assert.Equal("Sonic the Hedgehog", game.Series);
        Assert.Equal(84, game.Rating);
        Assert.Equal(7, game.IgdbId);
    }

    [Fact]
    public void Categories_are_built_filtered_and_user_edits_survive_a_refresh()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "", "Z:\\", false);
        var racer = new GameRecord { PlatformId = "snes", Title = "Racer", SortTitle = "racer", Genre = "Driving, Race", Year = 1993, Players = 2 };
        var quest = new GameRecord { PlatformId = "snes", Title = "Quest", SortTitle = "quest", Genre = "Role-playing", Year = 1995, Players = 1 };
        db.AddGames([
            (racer, [new GameFileRecord { RootId = root.Id, RelativePath = "racer.sfc", Size = 1 }]),
            (quest, [new GameFileRecord { RootId = root.Id, RelativePath = "quest.sfc", Size = 1 }]),
        ]);

        var driving = db.GetCategories(CategoryKind.Genre).Single(c => c.Name == "Driving");
        Assert.Equal("Racer", Assert.Single(db.QueryGames(new GameQuery(CategoryIds: [driving.Id]))).Title);
        Assert.Equal(["1990s"], db.GetCategories(CategoryKind.Decade).Select(c => c.Name));
        Assert.Equal(2, db.GetCategories(CategoryKind.Decade).Single().Games);
        Assert.Contains(db.GetCategories(CategoryKind.Players), c => c.Name == "2+ players");

        db.AddUserCategory(racer.Id, CategoryKind.Tag, "Party night");
        db.RemoveCategory(racer.Id, db.GetCategories(CategoryKind.Genre).Single(c => c.Name == "Race").Id);

        racer.Description = "Vroom.";
        racer.MetaState = MetadataState.Done;
        db.SaveMetadata(racer, []);

        var names = db.GetGameCategories(racer.Id).Select(c => c.Name).ToList();
        Assert.Contains("Party night", names);
        Assert.Contains("Driving", names);
        Assert.DoesNotContain("Race", names);
        Assert.Single(db.QueryGames(new GameQuery(Search: "driving")));
    }

    [Fact]
    public void Images_are_stored_as_webp_with_a_300px_thumbnail()
    {
        using var tmp = new TempDir();
        var store = new ImageStore(new AppPaths(tmp.Path));
        using var bitmap = new SKBitmap(600, 800);
        using (var canvas = new SKCanvas(bitmap))
            canvas.Clear(SKColors.Magenta);
        using var png = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);

        var media = store.Save(png.ToArray(), "nes", MediaType.BoxFront, "test")!;

        Assert.Equal(600, media.Width);
        using var thumb = SKBitmap.Decode(store.FullPath(media.Thumb!));
        Assert.Equal(300, thumb.Width);
        Assert.Equal(400, thumb.Height);
        Assert.EndsWith(".webp", media.File, StringComparison.Ordinal);
        Assert.Null(store.Save(Encoding.UTF8.GetBytes("not an image"), "nes", MediaType.Snap, "test"));
    }

    [Fact]
    public void Secrets_round_trip_and_are_not_stored_in_plain_text()
    {
        var stored = SecretStore.Protect("hunter2");
        Assert.NotNull(stored);
        Assert.DoesNotContain("hunter2", stored, StringComparison.Ordinal);
        Assert.Equal("hunter2", SecretStore.Unprotect(stored));
        Assert.Null(SecretStore.Protect(""));
    }

    [Fact]
    public async Task ScreenScraper_answers_are_read_with_region_and_language_preferences()
    {
        const string json = """
            {"header":{},"response":{
              "ssuser":{"maxthreads":"2","requeststoday":"10","maxrequestsperday":"20000"},
              "jeu":{"id":"3","noms":[{"region":"eu","text":"Sonic The Hedgehog"}],
                "editeur":{"id":"1","text":"SEGA"},"developpeur":{"id":"2","text":"Sonic Team"},
                "joueurs":{"text":"1-2"},"note":{"text":"17"},
                "synopsis":[{"langue":"fr","text":"Un hérisson."},{"langue":"en","text":"A hedgehog."}],
                "dates":[{"region":"us","text":"1991-06-23"},{"region":"eu","text":"1991-06-21"}],
                "genres":[{"id":"7","parentid":"0","noms":[{"langue":"en","text":"Platform"}]},
                          {"id":"8","parentid":"7","noms":[{"langue":"en","text":"Platform / Run"}]}],
                "medias":[{"type":"box-2D","region":"us","url":"https://x/us.png"},
                          {"type":"box-2D","region":"eu","url":"https://x/eu.png"},
                          {"type":"ss","region":"wor","url":"https://x/ss.png"}]}}}
            """;
        var client = new ScreenScraperClient(new HttpClient(new FakeHandler(_ => (HttpStatusCode.OK, json))));
        var request = new LookupRequest(new GameRecord { Title = "Sonic" }, PlatformCatalog.Get("megadrive"), "sonic.md", 524288, "F9394E97");
        var settings = new MetadataSettings { ScreenScraperDevId = "d", ScreenScraperDevPassword = "p" };

        var info = (await client.LookUpAsync(request, settings, CancellationToken.None))!;

        Assert.Equal("A hedgehog.", info.Description);
        Assert.Equal(["Platform"], info.Genres);
        Assert.Equal(2, info.Players);
        Assert.Equal(85, info.Rating);
        Assert.Equal(1991, info.Year);
        Assert.Equal("SEGA", info.Publisher);
        Assert.Equal("https://x/eu.png", info.Media.Single(m => m.Type == MediaType.BoxFront).Url);
        Assert.Contains(info.Media, m => m.Type == MediaType.Snap);
        Assert.Equal((10, 20000), client.Quota);
    }

    [Fact]
    public async Task ScreenScraper_login_errors_stop_the_source()
    {
        var client = new ScreenScraperClient(new HttpClient(new FakeHandler(_ => (HttpStatusCode.OK, "Erreur de login : Vérifier vos identifiants développeur !"))));
        var request = new LookupRequest(new GameRecord { Title = "Sonic" }, PlatformCatalog.Get("megadrive"), "sonic.md", 1, "00000000");
        var settings = new MetadataSettings { ScreenScraperDevId = "d", ScreenScraperDevPassword = "p" };
        await Assert.ThrowsAsync<ScreenScraperUnavailableException>(() => client.LookUpAsync(request, settings, CancellationToken.None));
    }

    [Fact]
    public async Task Igdb_matches_by_title_and_reads_genres_series_and_companies()
    {
        const string games = """
            [{"id":1,"name":"Sonic the Hedgehog 2","summary":"Sequel."},
             {"id":2,"name":"Sonic the Hedgehog","summary":"Fast.","first_release_date":677721600,"aggregated_rating":86.4,
              "genres":[{"id":8,"name":"Platform"}],"collections":[{"id":3,"name":"Sonic the Hedgehog"}],
              "game_modes":[{"id":1,"name":"Single player"}],
              "involved_companies":[{"company":{"name":"Sonic Team"},"developer":true,"publisher":false},
                                    {"company":{"name":"Sega"},"developer":false,"publisher":true}]}]
            """;
        string? sentBody = null;
        var handler = new FakeHandler(req =>
        {
            if (req.RequestUri!.Host == "id.twitch.tv")
                return (HttpStatusCode.OK, """{"access_token":"tok","expires_in":5000000,"token_type":"bearer"}""");
            sentBody = req.Content!.ReadAsStringAsync().Result;
            return (HttpStatusCode.OK, games);
        });
        var client = new IgdbClient(new HttpClient(handler));
        var request = new LookupRequest(new GameRecord { Title = "Sonic the Hedgehog" }, PlatformCatalog.Get("megadrive"), null, null, null);
        var settings = new MetadataSettings { IgdbClientId = "id", IgdbClientSecret = "secret" };

        var info = (await client.LookUpAsync(request, settings, CancellationToken.None))!;

        Assert.Contains("where platforms = (29)", sentBody, StringComparison.Ordinal);
        Assert.Equal(2, info.SourceId);
        Assert.Equal("Fast.", info.Description);
        Assert.Equal(1991, info.Year);
        Assert.Equal(86, info.Rating);
        Assert.Equal(["Platform"], info.Genres);
        Assert.Equal("Sonic the Hedgehog", info.Series);
        Assert.Equal(1, info.Players);
        Assert.Equal("Sega", info.Publisher);
        Assert.Equal("Sonic Team", info.Developer);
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
