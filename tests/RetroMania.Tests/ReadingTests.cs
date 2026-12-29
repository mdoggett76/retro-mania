using System.IO.Compression;
using RetroMania.Core.Collections;
using RetroMania.Core.Data;
using RetroMania.Core.Library;
using RetroMania.Core.Metadata;
using RetroMania.Core.Remakes;
using SkiaSharp;

namespace RetroMania.Tests;

public class ReadingTests
{
    private static byte[] Png(SKColor colour)
    {
        using var bitmap = new SKBitmap(32, 48);
        bitmap.Erase(colour);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private static byte[] Cbz(params (string Name, byte[] Bytes)[] pages)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in pages)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(bytes);
            }
        return memory.ToArray();
    }

    [Fact]
    public void A_comic_book_gives_its_pages_in_number_order()
    {
        using var tmp = new TempDir();
        var red = Png(SKColors.Red);
        var blue = Png(SKColors.Blue);
        var path = tmp.Write("issue.cbz", Cbz(("page 10.png", blue), ("page 2.png", blue), ("page 1.png", red), ("notes.txt", [1]), ("scans/.hidden.png", blue)));
        using var book = ComicBook.Open(path);
        Assert.Equal(3, book.PageCount);
        Assert.Equal(red, book.ReadPage(0));
        Assert.Equal(red, ComicBook.Cover(path));
        Assert.True(ComicBook.IsComicBook("a.CBZ"));
        Assert.False(ComicBook.IsComicBook("a.pdf"));
        Assert.Null(ComicBook.Cover(tmp.Write("broken.cbz", "not an archive")));
    }

    [Fact]
    public void A_download_is_searched_for_magazines_books_and_guides()
    {
        using var tmp = new TempDir();
        tmp.Write(@"dl\C64 Dreams - Magazine Module v0.60.7z", [1]);
        tmp.Write(@"dl\C64 Dreams v0.60.7z", [1]);
        var c64 = ReadingMaterial.Find(Path.Combine(tmp.Path, "dl"), "C64 Dreams", looseBooks: false);
        Assert.Equal("C64 Dreams - Magazine Module v0.60.7z", Path.GetFileName(c64.Archive));
        Assert.False(c64.IsEmpty);

        tmp.Write(@"exo\eXoDOS Manual.pdf", "%PDF");
        tmp.Write(@"exo\eXo\Magazines\PC Gamer\PC Gamer 001.pdf", "%PDF");
        tmp.Write(@"exo\eXo\Books\Hint Book.pdf", "%PDF");
        tmp.Write(@"exo\eXo\Magazines.empty\readme.txt", "x");
        tmp.Write(@"exo\Images\Magazines\cover.png", [1]); // pictures only: not a shelf
        var exo = ReadingMaterial.Find(Path.Combine(tmp.Path, "exo"), "eXoDOS", looseBooks: true);
        Assert.Null(exo.Archive);
        Assert.Equal(["eXoDOS Manual.pdf"], exo.LooseBooks.Select(Path.GetFileName));
        Assert.Equal([("Books", "books"), ("Magazines", "magazines")],
            exo.Shelves.Select(s => (Path.GetFileName(s.Folder), s.PlatformId)).Order());

        Assert.True(ReadingMaterial.Find(Path.Combine(tmp.Path, "nothing"), "eXoDOS", true).IsEmpty);
    }

    [Fact]
    public void Magazines_and_books_are_added_once_with_their_cover_and_publication()
    {
        using var tmp = new TempDir();
        var cover = Png(SKColors.Orange);
        tmp.Write(@"Magazines\Zzap!64\Zzap!64 - 001\Zzap!64 - 001.cbz", Cbz(("001.png", cover), ("002.png", Png(SKColors.Black))));
        tmp.Write(@"Magazines\Your 64\Your 64 - 003\Your 64 - 003.cbz", Cbz(("001.png", cover)));
        var guide = tmp.Write(@"Guides\eXoDOS Manual.pdf", "%PDF");
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var images = new ImageStore(new AppPaths(tmp.Path));
        var source = new ReadingMaterial.Source("C64 Dreams", null,
            [new ReadingMaterial.Shelf(Path.Combine(tmp.Path, "Magazines"), ReadingMaterial.MagazinesId)], [guide]);

        var result = ReadingMaterial.Import(db, images, source, new Progress<CollectionProgress>(), default);
        Assert.Equal((3, 0, 2), (result.Added, result.AlreadyInLibrary, result.WithArtwork));

        var games = db.QueryGames(new GameQuery()).ToDictionary(g => g.Title);
        var zzap = db.GetGame(games["Zzap!64 - 001"].Id)!;
        Assert.Equal(("magazines", "Zzap!64", "C64 Dreams", MetadataState.Done), (zzap.PlatformId, zzap.Genre, zzap.Publisher, zzap.MetaState));
        Assert.Equal(@"Zzap!64\Zzap!64 - 001\Zzap!64 - 001.cbz", Assert.Single(db.GetFiles(zzap.Id)).RelativePath);
        Assert.Equal("boxfront", Assert.Single(db.GetMedia(zzap.Id)).Type);
        Assert.Contains(db.GetGameCategories(zzap.Id), c => c.Name == "C64 Dreams");
        var manual = db.GetGame(games["eXoDOS Manual"].Id)!;
        Assert.Equal(("books", "C64 Dreams guides"), (manual.PlatformId, manual.Genre));
        Assert.Empty(db.GetMedia(manual.Id));

        var again = ReadingMaterial.Import(db, images, source, new Progress<CollectionProgress>(), default);
        Assert.Equal((0, 3), (again.Added, again.AlreadyInLibrary));
    }

    [Fact]
    public void The_exodos_media_pack_is_unpacked_and_added_from_its_lists()
    {
        using var tmp = new TempDir();
        static string Entry(string path, string title, string genre) => $"""
              <Game>
                <ApplicationPath>{System.Security.SecurityElement.Escape(path)}</ApplicationPath>
                <Notes>About {System.Security.SecurityElement.Escape(title)}.</Notes>
                <Publisher>Future</Publisher>
                <ReleaseDate>1987-10-01T00:00:00-06:00</ReleaseDate>
                <Title>{System.Security.SecurityElement.Escape(title)}</Title>
                <Genre>{System.Security.SecurityElement.Escape(genre)}</Genre>
              </Game>
            """;
        var list = "<?xml version=\"1.0\" standalone=\"yes\"?><LaunchBox>"
            + Entry(@"eXo\Magazines\ACE\ACE_01_10_1987.pdf", "ACE: Issue 01", "Magazine / ACE")
            + Entry(@"eXo\Magazines\Big Blue Disk.bat", "Big Blue Disk 004", "Magazine / Big Blue Disk")
            + Entry(@"eXo\Magazines\ACE\Lost.pdf", "ACE: Lost", "Magazine / ACE")
            + "</LaunchBox>";
        var pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 test");
        tmp.Write(@"dl\Media Pack\eXoDOS\Content\DOSMagazines.zip", Cbz(
            (@"eXo/Magazines/ACE/ACE_01_10_1987.pdf", pdf),
            (@"eXo/Magazines/BBD/BBD004/RUN.EXE", [1, 2, 3]),
            (@"eXo/Magazines/../../escape.pdf", pdf),
            (@"Data/Platforms/MS-DOS Magazines & Newsletters.xml", System.Text.Encoding.UTF8.GetBytes(list)),
            (@"Images/MS-DOS Magazines & Newsletters/Box - Front/ACE_ Issue 01-01.png", Png(SKColors.Green)),
            (@"Images/MS-DOS Magazines & Newsletters/Box - Back/ACE_ Issue 01-01.png", Png(SKColors.Green))));

        var parts = ExoMediaPack.Find(Path.Combine(tmp.Path, "dl"));
        Assert.Equal(("DOSMagazines.zip", "magazines"), (Path.GetFileName(Assert.Single(parts).Zip), parts[0].PlatformId));
        Assert.Equal(parts, ExoMediaPack.Find(Path.Combine(tmp.Path, @"dl\Media Pack")));
        Assert.Empty(ExoMediaPack.Find(tmp.Path));
        Assert.Null(ExoMediaPack.Target("eXo/Magazines/BBD/RUN.EXE"));
        Assert.Null(ExoMediaPack.Target("eXo/eXoDOS/game.pdf"));
        Assert.Equal("Programming", ExoMediaPack.Subject("Books / Programming; Books / Graphics", "Books"));
        Assert.Equal("Software Catalog", ExoMediaPack.Subject("Software Catalog", "x"));

        var pack = Path.Combine(tmp.Path, @"lib\Media Pack");
        var progress = new Progress<CollectionProgress>();
        ExoMediaPack.Install(parts, pack, progress, default);
        Assert.Equal(["ACE_ Issue 01-01.png", "ACE_01_10_1987.pdf", "MS-DOS Magazines & Newsletters.xml"],
            Directory.EnumerateFiles(pack, "*", SearchOption.AllDirectories).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.False(File.Exists(Path.Combine(tmp.Path, "escape.pdf")));
        ExoMediaPack.Install(parts, pack, progress, default); // nothing left to do

        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var images = new ImageStore(new AppPaths(tmp.Path));
        var result = ExoMediaPack.Import(db, images, pack, progress, default);
        Assert.Equal((1, 0, 1), (result.Added, result.AlreadyInLibrary, result.WithArtwork));
        Assert.Contains("ACE: Lost", Assert.Single(result.Problems));
        var ace = db.GetGame(db.QueryGames(new GameQuery()).Single().Id)!;
        Assert.Equal(("magazines", "ACE: Issue 01", "ACE", 1987, "Future", "About ACE: Issue 01."),
            (ace.PlatformId, ace.Title, ace.Genre, ace.Year, ace.Publisher, ace.Description));
        Assert.Equal(@"Magazines\ACE\ACE_01_10_1987.pdf", Assert.Single(db.GetFiles(ace.Id)).RelativePath);
        Assert.Equal("boxfront", Assert.Single(db.GetMedia(ace.Id)).Type);
        Assert.Equal((0, 1), (ExoMediaPack.Import(db, images, pack, progress, default) is var again ? (again.Added, again.AlreadyInLibrary) : default));
    }

    [Fact]
    public void The_media_packs_soundtracks_are_unpacked_as_albums_with_a_playlist()
    {
        using var tmp = new TempDir();
        var list = """
            <?xml version="1.0" standalone="yes"?><LaunchBox><Game>
              <ApplicationPath>eXo\\emulators\\audio\\foobar2000\\foobar2000.exe</ApplicationPath>
              <CommandLine>"..\\..\\..\\Soundtracks\\Dune- Spice Opera.zip"</CommandLine>
              <Publisher>Virgin Records</Publisher><ReleaseDate>1992-01-01T00:00:00-06:00</ReleaseDate>
              <Title>Dune: Spice Opera (Soundtrack)</Title><Genre>Soundtrack</Genre>
            </Game></LaunchBox>
            """.Replace(@"\\\\", @"\\");
        var album = Cbz(("10 Last.flac", [1]), ("2 Second.flac", [2]), ("cover.jpg", Png(SKColors.Red)), ("readme.exe", [3]), ("../out.flac", [4]));
        tmp.Write(@"dl\Content\DOSSoundtracks.zip", Cbz(
            ("eXo/Soundtracks/Dune- Spice Opera.zip", album),
            ("Data/Platforms/Soundtracks.xml", System.Text.Encoding.UTF8.GetBytes(list)),
            ("Images/Soundtracks/Box - Front/Dune_ Spice Opera (Soundtrack)-01.png", Png(SKColors.Blue))));
        var parts = ExoMediaPack.Find(Path.Combine(tmp.Path, "dl"));
        Assert.Equal(("Soundtracks", "soundtracks"), (Assert.Single(parts).Kind, parts[0].PlatformId));

        var pack = Path.Combine(tmp.Path, @"lib\Media Pack");
        var progress = new Progress<CollectionProgress>();
        ExoMediaPack.Install(parts, pack, progress, default);
        var folder = Path.Combine(pack, "Soundtracks", "Dune- Spice Opera");
        Assert.Equal(["2 Second.flac", "10 Last.flac"], File.ReadAllLines(Path.Combine(folder, ExoMediaPack.PlaylistName)));
        Assert.Equal(["10 Last.flac", "2 Second.flac"], ExoMediaPack.Tracks(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.True(File.Exists(Path.Combine(folder, "cover.jpg")));
        Assert.False(File.Exists(Path.Combine(folder, "readme.exe")));
        Assert.Empty(Directory.EnumerateFiles(tmp.Path, "out.flac", SearchOption.AllDirectories));
        Assert.Empty(Directory.EnumerateFiles(pack, "*.zip", SearchOption.AllDirectories));
        var stamp = File.GetLastWriteTimeUtc(Path.Combine(folder, "2 Second.flac"));
        ExoMediaPack.Install(parts, pack, progress, default); // already unpacked: left alone
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(Path.Combine(folder, "2 Second.flac")));

        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var result = ExoMediaPack.Import(db, new ImageStore(new AppPaths(tmp.Path)), pack, progress, default);
        Assert.Equal((1, 1), (result.Added, result.WithArtwork));
        var dune = db.GetGame(db.QueryGames(new GameQuery()).Single().Id)!;
        Assert.Equal(("soundtracks", "Dune: Spice Opera (Soundtrack)", "Soundtrack", 1992),
            (dune.PlatformId, dune.Title, dune.Genre, dune.Year));
        Assert.Equal(@"Soundtracks\Dune- Spice Opera\album.m3u", Assert.Single(db.GetFiles(dune.Id)).RelativePath);
        Assert.True(RetroMania.Core.Platforms.PlatformCatalog.Find("soundtracks") is { IsReading: true, IsMusic: true });
    }

    [Fact]
    public void Reading_shelves_are_left_out_of_duplicate_checks()
    {
        Assert.False(Duplicates.Applies("magazines"));
        Assert.False(Duplicates.Applies("books"));
        Assert.True(Duplicates.Applies("snes"));
    }

    [Fact]
    public void An_itch_feed_gives_its_games_and_drops_links_that_leave_itch()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8" ?><rss version="2.0"><channel><title>Top free games</title>
            <item><guid>https://pyrdacor.itch.io/ambermoon</guid><title>Ambermoon.net [Free] [Role Playing] [Windows] [macOS]</title>
              <plainTitle>Ambermoon.net</plainTitle><link>https://pyrdacor.itch.io/ambermoon</link>
              <description><![CDATA[Remake of the Amiga RPG classic &amp; more
            <img src="https://img.itch.zone/x.png" alt="Ambermoon.net"/>]]></description>
              <price>$0.00</price><pubDate>Fri, 17 Sep 2021 12:28:53 GMT</pubDate><updateDate>Wed, 16 Dec 2026 17:16:32 GMT</updateDate>
              <platforms><windows>yes</windows><osx>yes</osx></platforms></item>
            <item><title>Bad [Free] [Windows]</title><plainTitle>Bad</plainTitle><link>https://example.com/itch.io/bad</link></item>
            <item><title>Plain [Free] [Windows]</title><link>http://someone.itch.io/plain</link></item>
            <item><title>No Plain Title [Free] [Windows]</title><link>https://someone.itch.io/plain</link></item>
            </channel></rss>
            """;
        var games = ItchFeed.Parse(xml);
        Assert.Equal(["Ambermoon.net", "No Plain Title"], games.Select(g => g.Name));
        var first = games[0];
        Assert.Equal(("https://pyrdacor.itch.io/ambermoon", "Role Playing", "Remake of the Amiga RPG classic & more"), (first.Url, first.Genre, first.Description));
        Assert.Equal(2026, first.Updated!.Value.Year);
        Assert.Equal((2021, "Free", "Windows, macOS"), (first.Released!.Value.Year, first.Price, first.RunsOn));
        Assert.Equal("", games[1].Genre);

        Assert.Equal("https://itch.io/games/tag-commodore-64.xml", ItchFeed.Address("commodore-64", "", 1));
        Assert.Equal("https://itch.io/games/newest/tag-retro.xml?page=3", ItchFeed.Address("retro", "newest/", 3));
        Assert.Equal(ItchFeed.Platforms.Count, ItchFeed.Platforms.Select(p => p.Tag).Distinct().Count());
        Assert.ThrowsAny<System.Xml.XmlException>(() => ItchFeed.Parse("<!DOCTYPE x [<!ENTITY a \"b\">]><rss/>"));
    }

    [Fact]
    public void The_media_packs_videos_are_unpacked_and_added_and_catalogs_get_their_own_shelf()
    {
        using var tmp = new TempDir();
        static string Entry(string path, string title) => $"""
              <Game>
                <ApplicationPath>{System.Security.SecurityElement.Escape(path)}</ApplicationPath>
                <Developer>GVMERS</Developer>
                <ReleaseDate>2021-01-01T00:00:00-06:00</ReleaseDate>
                <Title>{System.Security.SecurityElement.Escape(title)}</Title>
                <Genre>Documentary</Genre>
              </Game>
            """;
        var videos = "<?xml version=\"1.0\" standalone=\"yes\"?><LaunchBox>"
            + Entry(@"eXo\Videos\Duke (2021)\Duke.bat", "The Rise and Fall of Duke Nukem")
            + Entry(@"eXo\Videos\Series (1990)\Series.bat", "A Series")
            + Entry(@"eXo\Videos\Disc (2005)\Disc.bat", "On Disc")
            + "</LaunchBox>";
        var catalogs = "<?xml version=\"1.0\" standalone=\"yes\"?><LaunchBox>"
            + Entry(@"eXo\Catalogs\Access (1990).pdf", "Access Software Catalog") + "</LaunchBox>";
        tmp.Write(@"dl\Content\DOSVideos.zip", Cbz(
            ("eXo/Videos/Duke (2021)/Duke.bat", [1]),
            ("eXo/Videos/Duke (2021)/Duke.mp4", [1, 2]),
            ("eXo/Videos/Duke (2021)/Duke.srt", [3]),
            ("eXo/Videos/Series (1990)/Part 10.mp4", [1]),
            ("eXo/Videos/Series (1990)/Part 2.mp4", [1]),
            ("eXo/Videos/Disc (2005)/Disc 1.cdr", [1]),
            ("Data/Platforms/MS-DOS Videos.xml", System.Text.Encoding.UTF8.GetBytes(videos)),
            ("Images/MS-DOS Videos/Box - Front/The Rise and Fall of Duke Nukem-01.png", Png(SKColors.Blue))));
        tmp.Write(@"dl\Content\DOSCatalogs.zip", Cbz(
            ("eXo/Catalogs/Access (1990).pdf", System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 test")),
            ("Data/Platforms/MS-DOS Catalogs.xml", System.Text.Encoding.UTF8.GetBytes(catalogs))));

        var parts = ExoMediaPack.Find(Path.Combine(tmp.Path, "dl"));
        Assert.Equal([("Catalogues", "catalogs"), ("Videos", "videos")], parts.Select(p => (p.Kind, p.PlatformId)));
        var pack = Path.Combine(tmp.Path, @"lib\Media Pack");
        var progress = new Progress<CollectionProgress>();
        ExoMediaPack.Install(parts, pack, progress, default);
        Assert.True(File.Exists(Path.Combine(pack, @"Videos\Duke (2021)\Duke.srt")));
        Assert.Empty(Directory.EnumerateFiles(pack, "*.bat", SearchOption.AllDirectories));
        Assert.Empty(Directory.EnumerateFiles(pack, "*.cdr", SearchOption.AllDirectories));

        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var result = ExoMediaPack.Import(db, new ImageStore(new AppPaths(tmp.Path)), pack, progress, default);
        Assert.Equal((4, 1), (result.Added, result.WithArtwork));
        Assert.Empty(result.Problems);
        var all = db.QueryGames(new GameQuery());
        Assert.Equal(
            [("catalogs", "Access Software Catalog"), ("videos", "A Series: Part 2"), ("videos", "A Series: Part 10"), ("videos", "The Rise and Fall of Duke Nukem")],
            all.Select(g => (g.PlatformId, g.Title)).OrderBy(g => g.PlatformId).ThenBy(g => g.Title.Length));
        var duke = db.GetGame(all.Single(g => g.Title.Contains("Duke")).Id)!;
        Assert.Equal(("Documentary", 2021, "GVMERS"), (duke.Genre, duke.Year, duke.Developer));
        Assert.Equal(@"Videos\Duke (2021)\Duke.mp4", Assert.Single(db.GetFiles(duke.Id)).RelativePath);
        Assert.Equal(0, ExoMediaPack.Import(db, new ImageStore(new AppPaths(tmp.Path)), pack, progress, default).Added);
        Assert.True(RetroMania.Core.Platforms.PlatformCatalog.Find("videos") is { IsReading: true, IsVideo: true, IsRead: false });
        Assert.False(Duplicates.Applies("videos"));
    }

    [Fact]
    public void A_search_looks_for_games_by_default_and_for_extras_once_they_are_turned_on()
    {
        var defaults = SearchKinds.Parse(null);
        Assert.Equal(["remakes", "roms", "stores"], defaults.Order());
        var platforms = SearchKinds.Platforms(defaults)!;
        Assert.Contains("snes", platforms);
        Assert.Contains("steam", platforms);
        Assert.Contains("remakes", platforms);
        Assert.DoesNotContain("magazines", platforms);
        Assert.DoesNotContain("videos", platforms);
        Assert.Equal(["books", "catalogs", "magazines", "soundtracks", "videos"], SearchKinds.Platforms(SearchKinds.Parse("extras|nonsense"))!.Order());
        Assert.Empty(SearchKinds.Platforms(SearchKinds.Parse(""))!);
        Assert.Null(SearchKinds.Platforms(SearchKinds.All.Select(k => k.Key).ToHashSet()));
        Assert.Equal("roms|extras", SearchKinds.Format(new HashSet<string> { "extras", "roms" }));

        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("S", "L", "p", @"C:\", true);
        foreach (var (platform, i) in new[] { "snes", "magazines" }.Select((p, i) => (p, i)))
            db.AddGames([(new GameRecord { PlatformId = platform, Title = "Zelda " + platform, SortTitle = "zelda" },
                [new GameFileRecord { RootId = root.Id, RelativePath = $"f{i}", Size = 1 }])]);
        Assert.Equal(2, db.QueryGames(new GameQuery(Search: "zelda")).Count);
        Assert.Equal("snes", Assert.Single(db.QueryGames(new GameQuery(Search: "zelda", PlatformIds: platforms))).PlatformId);
        Assert.Empty(db.QueryGames(new GameQuery(Search: "zelda", PlatformIds: [])));

        // The filter lists count only the games a search finds.
        db.AddGames([(new GameRecord { PlatformId = "snes", Title = "Mario", SortTitle = "mario" },
            [new GameFileRecord { RootId = root.Id, RelativePath = "m", Size = 1 }])]);
        foreach (var g in db.QueryGames(new GameQuery()))
            db.AddUserCategory(g.Id, CategoryKind.Genre, g.Title.StartsWith("Zelda") ? "Adventure" : "Platform");
        Assert.Equal([("Adventure", 2), ("Platform", 1)], db.GetCategories(CategoryKind.Genre, new GameQuery()).Select(c => (c.Name, c.Games)));
        Assert.Equal([("Adventure", 1)],
            db.GetCategories(CategoryKind.Genre, new GameQuery(Search: "zelda", PlatformIds: platforms)).Select(c => (c.Name, c.Games)));
        Assert.Equal([("Platform", 1)], db.GetCategories(CategoryKind.Genre, new GameQuery(Search: "mario")).Select(c => (c.Name, c.Games)));
    }

    [Fact]
    public void A_search_reads_only_the_details_that_are_turned_on()
    {
        Assert.Null(SearchFields.Columns(SearchFields.Parse(null)));
        Assert.Equal(["Title", "Series"], SearchFields.Columns(SearchFields.Parse("Series|Title|nonsense")));
        Assert.Empty(SearchFields.Columns(SearchFields.Parse(""))!);
        Assert.Equal("Title|Genre", SearchFields.Format(new HashSet<string> { "Genre", "Title" }));
        Assert.Equal("{Title Series} : (\"shinobi\"*)", LibraryDatabase.ToFtsQuery("shinobi", ["Title", "Series"]));

        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("S", "L", "p", @"C:\", true);
        db.AddGames([
            (new GameRecord { PlatformId = "megadrive", Title = "Golden Axe", SortTitle = "golden axe", Developer = "Team Shinobi" },
                [new GameFileRecord { RootId = root.Id, RelativePath = "a", Size = 1 }]),
            (new GameRecord { PlatformId = "megadrive", Title = "The Revenge of Shinobi", SortTitle = "revenge of shinobi", Developer = "Sega" },
                [new GameFileRecord { RootId = root.Id, RelativePath = "b", Size = 1 }])]);
        Assert.Equal(2, db.QueryGames(new GameQuery(Search: "shinobi")).Count);
        Assert.Equal("The Revenge of Shinobi", Assert.Single(db.QueryGames(new GameQuery(Search: "shinobi", SearchFields: ["Title", "Series"]))).Title);
        Assert.Equal("Golden Axe", Assert.Single(db.QueryGames(new GameQuery(Search: "team shinobi", SearchFields: ["Developer"]))).Title);
        Assert.Empty(db.QueryGames(new GameQuery(Search: "shinobi", SearchFields: [])));
    }

    [Fact]
    public void A_found_game_says_which_details_the_search_words_were_in()
    {
        var axe = new GameRecord { Title = "Golden Axe", Developer = "Team Shinobi", Publisher = "Sega", Genre = "Beat'em Up", Series = "Golden Axe" };
        Assert.Equal([("Developer", "Team Shinobi")], SearchMatch.Find(axe, "shinobi"));
        Assert.Equal([("Title", "Golden Axe"), ("Series", "Golden Axe")], SearchMatch.Find(axe, "gold"));
        Assert.Equal([("Title", "Golden Axe")], SearchMatch.Find(axe, "AXE", ["Title", "Genre"]));
        Assert.Empty(SearchMatch.Find(axe, "shinobi", ["Title"]));
        Assert.Empty(SearchMatch.Find(axe, "  "));
        Assert.Equal([("Title", "Pac-Man")], SearchMatch.Find(new GameRecord { Title = "Pac-Man" }, "pacman"));
    }

    [Fact]
    public void Catalogs_filed_under_books_by_an_older_version_move_to_their_own_shelf()
    {
        using var tmp = new TempDir();
        var file = Path.Combine(tmp.Path, "library.db");
        var db = new LibraryDatabase(file);
        var root = db.GetOrCreateRoot("S", "L", "p", @"C:\", true);
        db.AddGames([(new GameRecord { PlatformId = "books", Title = "Access Catalog", SortTitle = "access" },
            [new GameFileRecord { RootId = root.Id, RelativePath = @"Catalogs\Access (1990).pdf", Size = 1 }])]);
        db.AddGames([(new GameRecord { PlatformId = "books", Title = "A Book", SortTitle = "book" },
            [new GameFileRecord { RootId = root.Id, RelativePath = @"Books\Catalogs of Old.pdf", Size = 1 }])]);
        // As an older version left it: before catalogs had a shelf.
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA user_version = 7; DELETE FROM Platform WHERE Id = 'catalogs'; ALTER TABLE Game DROP COLUMN IsModern; ALTER TABLE Game DROP COLUMN IsEdited; ALTER TABLE Game DROP COLUMN Chipset; ALTER TABLE Game DROP COLUMN InfoSource;";
            cmd.ExecuteNonQuery();
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        db = new LibraryDatabase(file);
        Assert.Equal([("A Book", "books"), ("Access Catalog", "catalogs")],
            db.QueryGames(new GameQuery()).Select(g => (g.Title, g.PlatformId)).Order());
    }
}
