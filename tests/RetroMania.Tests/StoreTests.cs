using System.Text.Json;
using RetroMania.Core.Data;
using RetroMania.Core.Stores;

namespace RetroMania.Tests;

public class StoreTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "rm-stores-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    private string Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void Vdf_reads_nested_keys_escapes_and_comments()
    {
        var vdf = Vdf.Parse("""
            // a comment
            "libraryfolders"
            {
                "0"
                {
                    "path"		"D:\\Steam"
                    "apps" { "220" "123" }
                }
            }
            """);
        var first = vdf.Child("libraryfolders")!.Child("0")!;
        Assert.Equal(@"D:\Steam", first["path"]);
        Assert.Equal("123", first.Child("apps")!["220"]);
    }

    [Fact]
    public void Steam_lists_installed_games_and_skips_tools()
    {
        var steam = Path.Combine(_root, "Steam");
        var folder = steam.Replace(@"\", @"\\");
        Write(@"Steam\steamapps\libraryfolders.vdf", $$"""
            "libraryfolders" { "0" { "path" "{{folder}}" } }
            """);
        Write(@"Steam\steamapps\appmanifest_220.acf", """
            "AppState" { "appid" "220" "name" "Half-Life 2" "installdir" "Half-Life 2" "LastPlayed" "1700000000" }
            """);
        Write(@"Steam\steamapps\appmanifest_228980.acf", """
            "AppState" { "appid" "228980" "name" "Steamworks Common Redistributables" "installdir" "Steamworks Shared" }
            """);
        Write(@"Steam\steamapps\appmanifest_400.acf", """
            "AppState" { "appid" "400" "name" "Portal" "installdir" "Portal" }
            """);
        Directory.CreateDirectory(Path.Combine(steam, "steamapps", "common", "Half-Life 2"));
        Directory.CreateDirectory(Path.Combine(steam, "steamapps", "common", "Steamworks Shared"));
        Write(@"Steam\config\loginusers.vdf", """
            "users" { "76561190000000001" { "MostRecent" "0" "timestamp" "5" } "76561190000000002" { "MostRecent" "1" "timestamp" "1" } }
            """);

        var store = new SteamStore(steam);
        var game = Assert.Single(store.Installed());
        Assert.Equal(("220", "Half-Life 2"), (game.Id, game.Title));
        Assert.True(game.Installed);
        Assert.Equal(2023, game.LastPlayed!.Value.Year);
        Assert.Equal("76561190000000002", store.SignedInAccount());
        Assert.Equal("steam://rungameid/220", store.Launch("220", game.InstallFolder).Target);
        Assert.Equal("steam://install/400", store.Launch("400", null).Target);
    }

    [Fact]
    public void Steam_reads_owned_games_and_store_details()
    {
        using var owned = JsonDocument.Parse("""
            {"response":{"game_count":2,"games":[
              {"appid":220,"name":"Half-Life 2","playtime_forever":90,"rtime_last_played":1700000000},
              {"appid":400,"name":"Portal","playtime_forever":0,"rtime_last_played":0}]}}
            """);
        var games = SteamStore.ParseOwned(owned.RootElement);
        Assert.Equal(2, games.Count);
        Assert.Equal(5400, games[0].PlaySeconds);
        Assert.False(games[0].Installed);
        Assert.Null(games[1].LastPlayed);

        using var details = JsonDocument.Parse("""
            {"220":{"success":true,"data":{"type":"game","name":"Half-Life 2",
              "short_description":"Gordon &amp; friends.","developers":["Valve"],"publishers":["Valve"],
              "genres":[{"id":"1","description":"Action"}],"release_date":{"date":"16 Nov, 2004"},
              "metacritic":{"score":96},"header_image":"https://example.com/h.jpg",
              "screenshots":[{"id":0,"path_full":"https://example.com/s.jpg"}]}}}
            """);
        var d = SteamStore.ParseDetails(details.RootElement, "220")!;
        Assert.Equal("Gordon & friends.", d.Description);
        Assert.Equal(("Valve", "Action", 2004, 96), (d.Developer, d.Genre, d.Year, d.Rating));
        Assert.Equal("https://example.com/s.jpg", Assert.Single(d.Screenshots));

        using var none = JsonDocument.Parse("""{"999":{"success":false}}""");
        Assert.Null(SteamStore.ParseDetails(none.RootElement, "999"));
    }

    [Fact]
    public void Epic_lists_finished_games_only()
    {
        var game = Directory.CreateDirectory(Path.Combine(_root, "Games", "Fortnite")).FullName.Replace(@"\", @"\\");
        Write(@"Manifests\a.item", $$"""
            {"AppName":"Fortnite","DisplayName":"Fortnite","InstallLocation":"{{game}}","CatalogNamespace":"fn","CatalogItemId":"abc","AppCategories":["public","games"],"bIsIncompleteInstall":false}
            """);
        Write(@"Manifests\b.item", $$"""
            {"AppName":"FortniteDlc","DisplayName":"Add-on","InstallLocation":"{{game}}","MainGameAppName":"Fortnite","AppCategories":["games"]}
            """);
        Write(@"Manifests\c.item", $$"""
            {"AppName":"Half","DisplayName":"Half done","InstallLocation":"{{game}}","AppCategories":["games"],"bIsIncompleteInstall":true}
            """);
        Write(@"Manifests\d.item", "not json");

        var store = new EpicStore(Path.Combine(_root, "Manifests"));
        var found = Assert.Single(store.Installed());
        Assert.Equal("fn:abc:Fortnite", found.Id);
        Assert.Contains("fn%3Aabc%3AFortnite?action=launch", store.Launch(found.Id, found.InstallFolder).Target, StringComparison.Ordinal);
    }

    [Fact]
    public void Epic_reads_the_installed_list_when_no_manifest_describes_a_game()
    {
        var game = Directory.CreateDirectory(Path.Combine(_root, "Epic Games", "Rocket League")).FullName.Replace("\\", "\\\\");
        Write("LauncherInstalled.dat", $$"""
            {"InstallationList":[
              {"InstallLocation":"{{game}}","NamespaceId":"ns","ItemId":"item","AppName":"Sugar"},
              {"InstallLocation":"{{game}}","AppName":"UE_5.4"},
              {"InstallLocation":"C:\\\\nowhere\\\\gone","AppName":"Gone"}]}
            """);

        var store = new EpicStore(Path.Combine(_root, "Manifests"));
        Assert.True(store.IsPresent);
        var found = Assert.Single(store.Installed());
        Assert.Equal("ns:item:Sugar", found.Id);
        Assert.Equal("Rocket League", found.Title);
    }

    [Fact]
    public void Epic_finds_the_program_in_a_link_handlers_command()
    {
        Assert.Equal(@"C:\Users\me\AppData\Local\Epic Games\Launcher\EpicGamesLauncher.exe",
            EpicStore.LauncherExe("\"C:\\Users\\me\\AppData\\Local\\Epic Games\\Launcher\\EpicGamesLauncher.exe\" %1"));
        Assert.Equal(@"C:\Epic\EpicGamesLauncher.exe", EpicStore.LauncherExe(@"C:\Epic\EpicGamesLauncher.exe %1"));
    }

    [Fact]
    public void Xbox_works_out_the_app_id_from_a_games_config()
    {
        // Microsoft's own publisher name gives the id every Microsoft app carries.
        Assert.Equal("8wekyb3d8bbwe", XboxStore.PublisherId("CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US"));

        Write(@"XboxGames\Halo\Content\MicrosoftGame.config", """
            <?xml version="1.0" encoding="utf-8"?>
            <Game configVersion="1">
              <Identity Name="Microsoft.Halo" Publisher="CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US" Version="1.0.0.0" />
              <ExecutableList><Executable Name="halo.exe" Id="HaloApp" /></ExecutableList>
              <ShellVisuals DefaultDisplayName="Halo Infinite" />
            </Game>
            """);
        Directory.CreateDirectory(Path.Combine(_root, "XboxGames", "GameSave"));
        var store = new XboxStore([Path.Combine(_root, "XboxGames")]);
        var game = Assert.Single(store.Installed());
        Assert.Equal(("Microsoft.Halo_8wekyb3d8bbwe!HaloApp", "Halo Infinite"), (game.Id, game.Title));
        var launch = store.Launch(game.Id, game.InstallFolder);
        Assert.Equal(("explorer.exe", @"shell:AppsFolder\Microsoft.Halo_8wekyb3d8bbwe!HaloApp"), (launch.Target, launch.Arguments));
    }

    [Fact]
    public void Ea_reads_a_games_id_and_name()
    {
        Write(@"Game\__Installer\installerdata.xml", """
            <DiPManifest><contentIDs><contentID>Origin.OFR.50.0001</contentID></contentIDs>
            <gameTitles><gameTitle locale="fr_FR">Jeu</gameTitle><gameTitle locale="en_US">The Game</gameTitle></gameTitles></DiPManifest>
            """);
        Assert.Equal(("Origin.OFR.50.0001", "The Game"), EaStore.ReadInstaller(Path.Combine(_root, "Game")));
        Assert.Null(EaStore.ReadInstaller(_root));
    }

    [Fact]
    public void Cancelled_lookups_wait_until_a_scan_asks_for_them()
    {
        var db = new LibraryDatabase(Path.Combine(_root, "library.db"));
        var library = new StoreLibrary(db, []);
        library.Apply("steam", [], [new("steam", "1", "One", null), new("steam", "2", "Two", null)], true);
        library.Apply("epic", [new("epic", "e", "Epic game", @"C:\Games\E")], [], false);

        Assert.Equal(3, db.SkipPendingMetadata());
        Assert.Empty(db.GetMetadataQueue(10));
        // A requeue because sources changed leaves cancelled games alone.
        Assert.Equal(0, db.RequeueGamesWithoutInfo());
        Assert.Equal(2, db.QueueMetadata("steam", everything: false));
        Assert.All(db.GetMetadataQueue(10), g => Assert.Equal("steam", g.PlatformId));
        Assert.Equal(1, db.QueueMetadata(null, everything: false));
    }

    [Fact]
    public void Sync_adds_owned_games_marks_what_is_installed_and_never_removes()
    {
        var db = new LibraryDatabase(Path.Combine(_root, "library.db"));
        var library = new StoreLibrary(db, []);
        var played = new DateTime(2024, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        StoreGame[] owned = [new("steam", "220", "Half-Life 2", null, 5400, played), new("steam", "400", "Portal", null, 0, null)];
        StoreGame[] installed = [new("steam", "220", "Half-Life 2", @"D:\Steam\steamapps\common\Half-Life 2")];

        Assert.Equal((2, 0), library.Apply("steam", installed, owned, true));
        var games = db.GetGamesBySerial("steam");
        Assert.Null(games["220"].Tags);
        Assert.Equal(5400, games["220"].PlaySeconds);
        Assert.StartsWith("2024-05-01", games["220"].LastPlayed, StringComparison.Ordinal);
        Assert.Equal(StoreLibrary.NotInstalled, games["400"].Tags);

        // Nothing new the second time.
        Assert.Equal((0, 0), library.Apply("steam", installed, owned, true));

        // Uninstalled, and the owned list could not be read: the game stays, marked as not installed.
        Assert.Equal((0, 1), library.Apply("steam", [], [], false));
        games = db.GetGamesBySerial("steam");
        Assert.Equal(2, games.Count);
        Assert.Equal(StoreLibrary.NotInstalled, games["220"].Tags);
        Assert.Equal(5400, games["220"].PlaySeconds);
    }

    [Theory]
    [InlineData("4", "100", "100", true, false, false, "Installed · 2 GB · updated")]
    [InlineData("6", "100", "100", true, true, false, "Update available · 2 GB")]
    [InlineData("4", "100", "120", true, true, false, "Update available")]
    [InlineData("1026", "100", "120", false, false, true, "Downloading 25%")]
    [InlineData("1048578", "100", "120", false, false, true, "Downloading 25%")]
    public void Steam_says_when_a_game_needs_an_update_or_is_downloading(string flags, string build, string target,
        bool installed, bool update, bool busy, string says)
    {
        var state = SteamStore.ReadState(Vdf.Parse($$"""
            "AppState"
            {
                "appid" "10"
                "StateFlags" "{{flags}}"
                "lastupdated" "1797009081"
                "SizeOnDisk" "2147483648"
                "buildid" "{{build}}"
                "TargetBuildID" "{{target}}"
                "BytesToDownload" "400"
                "BytesDownloaded" "100"
            }
            """).Child("AppState")!);

        Assert.Equal((installed, update, busy), (state.Installed, state.UpdateNeeded, state.Busy));
        Assert.StartsWith(says, state.Describe(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("Not installed", new StoreInstallState(false).Describe());
    }

    [Fact]
    public void Stores_offer_what_their_own_links_allow()
    {
        var steam = new SteamStore(_root);
        Assert.Equal("steam://install/10", steam.Actions("10", "Game", installed: false)[0].Target);
        var installed = steam.Actions("10", "Game", installed: true);
        Assert.Contains(installed, a => a.Target == "steam://uninstall/10" && a.Changes);
        Assert.Contains(installed, a => a.Target == "steam://validate/10");
        Assert.Contains(installed, a => a.Target == "steam://store/10" && !a.Changes);
        Assert.DoesNotContain(installed, a => a.Label == "Install");

        var xbox = new XboxStore([]).Actions("Publisher.Game_abc123!Game", "Game", installed: true);
        Assert.Contains(xbox, a => a.Target == "ms-windows-store://pdp/?PFN=Publisher.Game_abc123");
        Assert.Equal("ms-settings:appsfeatures", xbox[0].Target);
    }

    [Fact]
    public void Epic_lists_the_library_the_launcher_has_noted_on_this_PC()
    {
        const string json = """
            [
              { "id": "item1", "namespace": "ns1", "title": "Owned Game", "categories": [{"path":"games"},{"path":"applications"}],
                "releaseInfo": [{"appId":"App1","platform":["Windows"]}] },
              { "id": "item2", "namespace": "ns1", "title": "Its Add-on", "categories": [{"path":"games"},{"path":"addons"}],
                "mainGameItem": {"id":"item1"}, "releaseInfo": [{"appId":"App2","platform":["Windows"]}] },
              { "id": "item3", "namespace": "ns3", "title": "An Engine", "categories": [{"path":"engines"}],
                "releaseInfo": [{"appId":"App3","platform":["Windows"]}] },
              { "id": "item4", "namespace": "ns4", "title": "Mac Only", "categories": [{"path":"games"}],
                "releaseInfo": [{"appId":"App4","platform":["Mac"]}] }
            ]
            """;
        var cache = Path.Combine(_root, "catcache.bin");
        File.WriteAllText(cache, Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json)));
        var store = new EpicStore(Path.Combine(_root, "none")) { CatalogueCache = cache };

        var owned = Assert.Single(store.Owned());
        Assert.Equal(("ns1:item1:App1", "Owned Game", false), (owned.Id, owned.Title, owned.Installed));

        File.WriteAllText(cache, "not base64 at all !!");
        Assert.Empty(store.Owned());
    }

    [Fact]
    public void Steam_achievements_join_the_list_what_was_earned_and_how_rare_each_is()
    {
        using var schema = System.Text.Json.JsonDocument.Parse("""
            { "game": { "gameName": "Game", "availableGameStats": { "achievements": [
              { "name": "A1", "displayName": "First Steps", "description": "Start the game", "hidden": 0, "icon": "https://x/a1.jpg", "icongray": "https://x/a1g.jpg" },
              { "name": "A2", "displayName": "Secret", "hidden": 1, "icon": "https://x/a2.jpg", "icongray": "https://x/a2g.jpg" } ] } } }
            """);
        using var player = System.Text.Json.JsonDocument.Parse("""
            { "playerstats": { "achievements": [ { "apiname": "A1", "achieved": 1, "unlocktime": 1700000000 }, { "apiname": "A2", "achieved": 0, "unlocktime": 0 } ] } }
            """);
        using var rarity = System.Text.Json.JsonDocument.Parse("""
            { "achievementpercentages": { "achievements": [ { "name": "A1", "percent": "45.1" }, { "name": "A2", "percent": 3.5 } ] } }
            """);

        var set = SteamStore.ParseAchievements(schema.RootElement, player.RootElement, rarity.RootElement)!;
        Assert.True(set.ProgressKnown);
        Assert.Equal(["First Steps", "Secret"], set.Achievements.Select(a => a.Title));
        Assert.Equal((true, 2023, 45.1), (set.Achievements[0].Earned, set.Achievements[0].EarnedOn!.Value.Year, set.Achievements[0].Percent));
        Assert.Equal((false, true, 3.5), (set.Achievements[1].Earned, set.Achievements[1].Hidden, set.Achievements[1].Percent));

        // A private profile: the list still shows, with nothing known about what was earned.
        var hidden = SteamStore.ParseAchievements(schema.RootElement, null, null)!;
        Assert.False(hidden.ProgressKnown);
        Assert.All(hidden.Achievements, a => Assert.False(a.Earned));

        using var none = System.Text.Json.JsonDocument.Parse("""{ "game": { "gameName": "Game" } }""");
        Assert.Null(SteamStore.ParseAchievements(none.RootElement, null, null));
    }

    [Fact]
    public void Steam_news_keeps_titled_items_with_safe_links()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""
            { "appnews": { "newsitems": [
              { "title": "Patch 1.2", "url": "https://store.steampowered.com/news/1", "date": 1797290064, "feedlabel": "Community Announcements" },
              { "title": "Odd link", "url": "javascript:alert(1)", "date": 1 },
              { "title": "", "url": "https://store.steampowered.com/news/2" } ] } }
            """);

        var item = Assert.Single(SteamStore.ParseNews(doc.RootElement));
        Assert.Equal(("Patch 1.2", "Community Announcements", 2026), (item.Title, item.Feed, item.Date!.Value.Year));
    }

    [Fact]
    public void Game_Pass_lists_its_games_less_the_ones_already_installed()
    {
        Assert.Equal(["9P8LR42PTRGJ", "9NNM7PKZN3JF"], GamePassCatalog.ParseList("""
            [ { "siglId": "x", "title": "All PC Games" }, { "id": "9P8LR42PTRGJ" }, { "id": "9nnm7pkzn3jf" }, { "id": "bad id!" } ]
            """));

        var games = GamePassCatalog.ParseProducts("""
            { "Products": [
              { "ProductId": "9P8LR42PTRGJ",
                "LocalizedProperties": [ { "ProductTitle": "33 Immortals", "DeveloperName": "Thunder Lotus", "PublisherName": "Thunder Lotus",
                    "ShortDescription": "A co-op action-roguelike.",
                    "Images": [ { "ImagePurpose": "Logo", "Uri": "//img/logo" }, { "ImagePurpose": "Poster", "Uri": "//img/poster" }, { "ImagePurpose": "SuperHeroArt", "Uri": "//img/hero" } ] } ],
                "MarketProperties": [ { "OriginalReleaseDate": "2026-06-11T15:00:00.0000000Z" } ],
                "Properties": { "PackageFamilyName": "Thunder.33Immortals_abc", "Category": "Action & adventure" } },
              { "ProductId": "9NNM7PKZN3JF",
                "LocalizedProperties": [ { "ProductTitle": "9 Kings" } ],
                "Properties": { "PackageFamilyName": "HoodedHorse.9Kings_xyz" } },
              { "ProductId": "9NOTITLE", "LocalizedProperties": [ { } ] } ] }
            """);
        Assert.Equal(["33 Immortals", "9 Kings"], games.Select(g => g.Title));
        Assert.Equal(("Thunder Lotus", "Action & adventure", 2026, "https://img/poster", "https://img/hero"),
            (games[0].Developer, games[0].Genre, games[0].Year, games[0].Poster, games[0].Hero));

        // 9 Kings is on this PC already, so only the other is offered to install.
        var installed = new[] { new StoreGame("xbox", "HoodedHorse.9Kings_xyz!Game", "9 Kings", @"C:\XboxGames\9 Kings") };
        var offered = Assert.Single(StoreLibrary.GamePassGames(games, installed));
        Assert.Equal(("gp:9P8LR42PTRGJ", false, "Thunder Lotus"), (offered.Id, offered.Installed, offered.Developer));

        var xbox = new XboxStore([]);
        Assert.Equal("ms-windows-store://pdp/?ProductId=9P8LR42PTRGJ", xbox.Launch(offered.Id, null).Target);
        Assert.Equal("Install", xbox.Actions(offered.Id, offered.Title, installed: false)[0].Label);
    }

    [Fact]
    public void Gog_lists_the_account_from_Galaxys_library_and_reads_its_catalogue()
    {
        var file = Path.Combine(Path.GetTempPath(), "rm-gog-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            using (var c = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString()))
            {
                c.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE GamePieceTypes (id INTEGER PRIMARY KEY, type TEXT);
                    CREATE TABLE GamePieces (releaseKey TEXT, gamePieceTypeId INTEGER, value TEXT);
                    CREATE TABLE ProductPurchaseDates (gameReleaseKey TEXT, purchaseDate TEXT);
                    CREATE TABLE GameTimes (releaseKey TEXT, minutesInGame INTEGER);
                    CREATE TABLE LastPlayedDates (gameReleaseKey TEXT, lastPlayedDate TEXT);
                    CREATE TABLE UserReleaseProperties (releaseKey TEXT, isHidden INTEGER);
                    INSERT INTO GamePieceTypes VALUES (1, 'originalTitle'), (2, 'title'), (3, 'dlcs'), (4, 'meta'), (5, 'summary');
                    INSERT INTO ProductPurchaseDates VALUES ('gog_100', ''), ('gog_101', ''), ('gog_102', ''), ('steam_7', ''), ('gog_103', '');
                    INSERT INTO GamePieces VALUES
                      ('gog_100', 1, '{"title":"Deus Ex™ GOTY Edition"}'),
                      ('gog_100', 3, '{"dlcs":["gog_101"]}'),
                      ('gog_100', 4, '{"developers":["Ion Storm"],"publishers":["Eidos"],"genres":["Role-playing","Shooter"],"releaseDate":961632000}'),
                      ('gog_100', 5, '{"summary":"A <b>conspiracy</b> thriller."}'),
                      ('gog_101', 1, '{"title":"Deus Ex Soundtrack"}'),
                      ('gog_102', 1, '{"title":"Hidden Game"}'),
                      ('gog_103', 1, '{"title":"Original Name"}'),
                      ('gog_103', 2, '{"title":"My Name"}'),
                      ('steam_7', 1, '{"title":"A Steam Game"}');
                    INSERT INTO GameTimes VALUES ('gog_100', 90);
                    INSERT INTO LastPlayedDates VALUES ('gog_100', '2026-11-02 20:15:00');
                    INSERT INTO UserReleaseProperties VALUES ('gog_102', 1);
                    """;
                cmd.ExecuteNonQuery();
            }
            var store = new GogStore { DatabasePath = file };
            var owned = store.Owned().OrderBy(g => g.Id).ToList();
            // The add-on, the hidden game and the Steam game are left out.
            Assert.Equal(["100", "103"], owned.Select(g => g.Id));
            var deus = owned[0];
            Assert.Equal(("Deus Ex GOTY Edition", false, 5400L, 2000, "Ion Storm", "Role-playing, Shooter", "A conspiracy thriller."),
                (deus.Title, deus.Installed, deus.PlaySeconds, deus.Year, deus.Developer, deus.Genre, deus.Description));
            Assert.Equal(new DateTime(2026, 11, 2, 20, 15, 0, DateTimeKind.Utc), deus.LastPlayed);
            Assert.Equal("My Name", owned[1].Title);

            Assert.Equal("goggalaxy://openGameView/100", store.Launch("100", null).Target);
            Assert.Equal("goggalaxy://", store.Launch("1 & calc", null).Target);
            Assert.Contains(store.Actions("100", "Deus Ex", installed: false), a => a.Target == "https://www.gog.com/en/games?query=Deus%20Ex");
        }
        finally
        {
            File.Delete(file);
        }
        Assert.Empty(new GogStore { DatabasePath = Path.Combine(Path.GetTempPath(), "no-such-galaxy.db") }.Owned());

        var details = GogStore.ParseDetails("""
            { "overview": "<h4>Welcome</h4><p>The year is 2052 &amp; the world is dangerous.</p>",
              "_links": { "store": { "href": "https://www.gog.com/en/game/deus_ex" }, "boxArtImage": { "href": "https://images.gog-statics.com/box.jpg" },
                          "backgroundImage": { "href": "https://images.gog-statics.com/bg.jpg" }, "logo": { "href": "http://plain.example/logo.png" } },
              "_embedded": { "product": { "globalReleaseDate": "2000-06-22T00:00:00+02:00" }, "publisher": { "name": "Eidos" },
                             "developers": [ { "name": "Ion Storm Inc." } ], "tags": [ { "name": "Role-playing" }, { "name": "FPP" } ],
                             "screenshots": [ { "_links": { "self": { "href": "https://images.gog-statics.com/shot_{formatter}.jpg" } } } ] } }
            """)!;
        Assert.Equal(("Welcome\n\nThe year is 2052 & the world is dangerous.", "Ion Storm Inc.", "Eidos", "Role-playing, FPP", 2000),
            (details.Description, details.Developer, details.Publisher, details.Genre, details.Year));
        Assert.Equal(("https://images.gog-statics.com/box.jpg", "https://images.gog-statics.com/bg.jpg", "https://images.gog-statics.com/shot_ggvgl_2x.jpg"),
            (details.Cover, details.Background, details.Screenshot));
    }
}
