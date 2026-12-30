using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RetroMania.Core.Platforms;

/// <summary>Facts about a console or computer that Retro Mania keeps itself.</summary>
public sealed record MachineFacts(string Years, string CreatedBy, string GamesReleased, string WikipediaTitle, string ImageFile);

/// <summary>What is downloaded about a machine: its description and the credit for its picture.</summary>
public sealed record MachineDetails(string Description, string ImageCredit, string ImagePage, string ArticleUrl);

/// <summary>
/// Pictures and descriptions of the consoles and computers. Facts (years, makers, how many games)
/// are kept here; the photo comes from Wikimedia Commons (mostly Evan Amos's public-domain photos) and
/// the description from the opening of the machine's Wikipedia article. Both are fetched once and
/// kept in the library's "machines" folder, so they show offline afterwards.
/// </summary>
public sealed class Machines(HttpClient http, string cacheFolder)
{
    public static readonly IReadOnlyDictionary<string, MachineFacts> Facts = new Dictionary<string, MachineFacts>
    {
        ["arcade"] = new("1971 to today", "Many makers, including Namco, Capcom, Konami, Sega, Taito and SNK", "Thousands", "Arcade video game", "Arcade-20071020-a.jpg"),
        ["nes"] = new("1983 to 2003", "Nintendo (Masayuki Uemura, Nintendo R&D2)", "About 1,400 worldwide, Famicom included", "Nintendo Entertainment System", "NES-Console-Set.png"),
        ["snes"] = new("1990 to 2003", "Nintendo (Masayuki Uemura, Nintendo R&D2)", "About 1,750 worldwide, Super Famicom included", "Super Nintendo Entertainment System", "SNES-Mod1-Console-Set.png"),
        ["n64"] = new("1996 to 2002", "Nintendo with Silicon Graphics (Genyo Takeda)", "388", "Nintendo 64", "Nintendo-64-wController-L.jpg"),
        ["gb"] = new("1989 to 2003", "Nintendo R&D1 (Gunpei Yokoi, Satoru Okada)", "Over 1,000", "Game Boy", "Game-Boy-FL.png"),
        ["gbc"] = new("1998 to 2003", "Nintendo R&D1", "Over 500 made for colour, and it plays Game Boy games too", "Game Boy Color", "Nintendo-Game-Boy-Color-FL.png"),
        ["gba"] = new("2001 to 2010", "Nintendo R&D1", "About 1,500", "Game Boy Advance", "Nintendo-Game-Boy-Advance-Purple-FL.png"),
        ["nds"] = new("2004 to 2014", "Nintendo", "About 1,800", "Nintendo DS", "Nintendo-DS-Fat-Blue.png"),
        ["gc"] = new("2001 to 2007", "Nintendo with ArtX", "About 650", "GameCube", "GameCube-Console-Set.png"),
        ["wii"] = new("2006 to 2013", "Nintendo", "About 1,600", "Wii", "Wii-Console.png"),
        ["megadrive"] = new("1988 to 1997", "Sega (Masami Ishikawa)", "About 900", "Sega Genesis", "Sega-Mega-Drive-JP-Mk1-Console-Set.jpg"),
        ["mastersystem"] = new("1985 to 1996", "Sega (Hideki Sato)", "About 340", "Master System", "Sega-Master-System-Set.png"),
        ["gamegear"] = new("1990 to 1997", "Sega", "About 360", "Game Gear", "Sega-Game-Gear-WB.png"),
        ["32x"] = new("1994 to 1996", "Sega", "40", "32X", "Sega-Genesis-Model2-32X.jpg"),
        ["segacd"] = new("1991 to 1996", "Sega", "About 200", "Sega CD", "Sega-CD-Model1-Set.jpg"),
        ["saturn"] = new("1994 to 2000", "Sega (Hideki Sato)", "About 1,000", "Sega Saturn", "Sega-Saturn-Console-Set-Mk2.png"),
        ["dreamcast"] = new("1998 to 2001", "Sega (Hideki Sato)", "Over 600", "Dreamcast", "Dreamcast-Console-Set.png"),
        ["psx"] = new("1994 to 2006", "Sony (Ken Kutaragi)", "About 4,100", "PlayStation (console)", "PSX-Console-wController.png"),
        ["ps2"] = new("2000 to 2013", "Sony (Ken Kutaragi)", "Over 4,000", "PlayStation 2", "Sony_PlayStation_2.png"),
        ["pce"] = new("1987 to 1994", "NEC with Hudson Soft", "About 650, HuCards and CDs", "TurboGrafx-16", "PC-Engine-Console-Set.png"),
        ["psvita"] = new("2011 to 2019", "Sony Computer Entertainment", "About 1,500", "PlayStation Vita", "PlayStation-Vita-1101-FL.png"),
        ["ps3"] = new("2006 to 2017", "Sony (Ken Kutaragi)", "About 2,500", "PlayStation 3", "Sony-PlayStation-3-CECHA01-wController-L.jpg"),
        ["xboxog"] = new("2001 to 2009", "Microsoft (Seamus Blackley, Kevin Bachus, Ted Hase, Otto Berkes)", "About 1,000", "Xbox (console)", "Xbox-Console-wDuke-L.png"),
        ["xbox360"] = new("2005 to 2016", "Microsoft", "Over 2,000", "Xbox 360", "Xbox-360-Pro-wController.jpg"),
        ["wiiu"] = new("2012 to 2017", "Nintendo", "About 800", "Wii U", "Wii_U_Console_and_Gamepad.png"),
        ["3ds"] = new("2011 to 2020", "Nintendo", "About 1,800", "Nintendo 3DS", "Nintendo-3DS-AquaOpen.png"),
        ["pcecd"] = new("1988 to 1994", "NEC with Hudson Soft", "Several hundred CDs", "TurboGrafx-16", "NEC-TurboGrafx-16-CD-FL.jpg"),
        ["virtualboy"] = new("1995 to 1996", "Nintendo (Gunpei Yokoi)", "22", "Virtual Boy", "Virtual-Boy-Set.png"),
        ["pokemini"] = new("2001 to 2002", "Nintendo", "10", "Pokémon Mini", "Pokemon mini.png"),
        ["sg1000"] = new("1983 to 1985", "Sega", "About 100", "SG-1000", "Sega-SG-1000-Console-Set.jpg"),
        ["psp"] = new("2004 to 2014", "Sony", "Over 1,900", "PlayStation Portable", "PSP-1000.png"),
        ["atari5200"] = new("1982 to 1984", "Atari", "69", "Atari 5200", "Atari-5200-4-Port-wController-L.jpg"),
        ["atari7800"] = new("1986 to 1992", "General Computer Corporation, for Atari", "About 60", "Atari 7800", "Atari-7800-Console-Set.jpg"),
        ["atari800"] = new("1979 to 1992", "Atari (Jay Miner, Joe Decuir)", "Thousands", "Atari 8-bit computers", "Atari-800-Computer-FL.jpg"),
        ["atarist"] = new("1985 to 1993", "Atari Corporation (Shiraz Shivji)", "Thousands", "Atari ST", "Atari 1040STf.jpg"),
        ["vic20"] = new("1980 to 1985", "Commodore", "Several hundred", "VIC-20", "Commodore-VIC-20-FL.jpg"),
        ["ngp"] = new("1998 to 1999", "SNK", "About 10 in black and white", "Neo Geo Pocket", "Neo-Geo-Pocket-Anthra-Left.jpg"),
        ["ngpc"] = new("1999 to 2001", "SNK", "About 80", "Neo Geo Pocket", "Neo-Geo-Pocket-Color-Blue-Left.jpg"),
        ["neogeocd"] = new("1994 to 1997", "SNK", "About 100", "Neo Geo CD", "Neo-Geo-CD-TopLoader-wController-FL.png"),
        ["wonderswan"] = new("1999 to 2003", "Bandai, with Gunpei Yokoi's Koto Laboratory", "About 110", "WonderSwan", "WonderSwan-Black-Left.jpg"),
        ["wonderswancolor"] = new("2000 to 2003", "Bandai", "About 90", "WonderSwan", "WonderSwan-Color-Blue-Left.jpg"),
        ["colecovision"] = new("1982 to 1985", "Coleco", "About 140", "ColecoVision", "ColecoVision-wController-L.jpg"),
        ["intellivision"] = new("1979 to 1990", "Mattel", "About 130", "Intellivision", "Intellivision-Console-Set.png"),
        ["vectrex"] = new("1982 to 1984", "Smith Engineering, sold by GCE and Milton Bradley", "About 30", "Vectrex", "Vectrex-Console-Set.jpg"),
        ["odyssey2"] = new("1978 to 1984", "Magnavox and Philips", "About 50 in America, more as the Videopac in Europe", "Magnavox Odyssey 2", "Magnavox-Odyssey-2-Console-Set.jpg"),
        ["channelf"] = new("1976 to 1983", "Fairchild (Jerry Lawson)", "27 cartridges", "Fairchild Channel F", "Fairchild-Channel-F.jpg"),
        ["3do"] = new("1993 to 1996", "The 3DO Company (Trip Hawkins), made by Panasonic, GoldStar and Sanyo", "About 300", "3DO", "3DO-FZ1-Console-Set.jpg"),
        ["msx"] = new("1983 to 1995", "Microsoft Japan and ASCII (Kazuhiko Nishi)", "Thousands", "MSX", "Sony HitBit HB-10P (White Background).jpg"),
        ["zxspectrum"] = new("1982 to 1992", "Sinclair Research (Clive Sinclair)", "Thousands", "ZX Spectrum", "ZXSpectrum48k.jpg"),
        ["amstradcpc"] = new("1984 to 1990", "Amstrad (Alan Sugar)", "Thousands", "Amstrad CPC", "Amstrad CPC464.jpg"),
        ["x68000"] = new("1987 to 1993", "Sharp", "Hundreds, mostly in Japan", "X68000", "X68000ACE-HD.JPG"),
        ["atari2600"] = new("1977 to 1992", "Atari (Jay Miner, Joe Decuir)", "Over 500", "Atari 2600", "Atari-2600-Wood-4Sw-Set.png"),
        ["lynx"] = new("1989 to 1995", "Epyx (R. J. Mical, Dave Needle), made by Atari", "About 75", "Atari Lynx", "Atari-Lynx-I-Handheld.jpg"),
        ["jaguar"] = new("1993 to 1996", "Atari, with Flare Technology", "About 60, cartridges and CDs", "Atari Jaguar", "Atari-Jaguar-Console-Set.png"),
        ["amiga"] = new("1985 to 1996", "Amiga Corporation (Jay Miner), then Commodore", "Thousands", "Amiga", "Amiga500 system.jpg"),
        ["cd32"] = new("1993 to 1994", "Commodore", "About 140", "Amiga CD32", "Amiga-CD32-wController-L-TRSP.png"),
        ["dos"] = new("1981 to the early 2000s", "Microsoft, for the IBM PC and the many PCs compatible with it", "Thousands", "MS-DOS", "IBM_PC_5150.jpg"),
        ["steam"] = new("2003 to today", "Valve", "Over 100,000", "Steam (service)", "Steam_icon_logo.svg"),
        ["xbox"] = new("2019 to today (PC Game Pass and the Xbox app)", "Microsoft", "Hundreds on PC Game Pass, more to buy", "Xbox (app)", "Xbox_app_logo.svg"),
        ["epic"] = new("2018 to today", "Epic Games", "Thousands", "Epic Games Store", "Epic_games_store_logo.svg"),
        ["gog"] = new("2008 to today (GOG Galaxy from 2014)", "CD Projekt", "Thousands, all free of copy protection", "GOG.com", "GOG.com logo.svg"),
        ["ea"] = new("2022 to today (Origin from 2011)", "Electronic Arts", "Hundreds", "EA App", "Electronic-Arts-Logo.svg"),
        ["ubisoft"] = new("2020 to today (Uplay from 2009)", "Ubisoft", "Hundreds", "Ubisoft Connect", "Ubisoft_Connect_logo.svg"),
        ["magazines"] = new("1981 to today", "Publishers such as Newsfield, Future, EMAP and Ziff Davis", "Not games: issues to read", "Video game journalism", "Zeitschriften.JPG"),
        ["books"] = new("1980s to today", "Game publishers and guide writers", "Not games: books to read", "Strategy guide", "Old book bindings.jpg"),
        ["catalogs"] = new("1980s to today", "Game publishers and mail-order sellers", "Not games: catalogs to read", "Mail order", "Central Scientific Co catalog cover.png"),
        ["videos"] = new("1980s to today", "Documentary makers, publishers and fans", "Not games: videos to watch", "Videotape", "Assorted video tapes.JPG"),
        ["soundtracks"] = new("1980s to today", "Game composers and record labels", "Not games: albums to listen to", "Video game music", "CD autolev crop.jpg"),
        ["remakes"] = new("1985 to today", "Microsoft", "Tens of thousands", "Microsoft Windows", "Windows logo - 2021.svg"),
        ["c64"] = new("1982 to 1994", "Commodore", "Over 10,000", "Commodore 64", "Commodore-64-Computer-FL.jpg"),
    };

    /// <summary>
    /// Each maker's logo on Wikimedia Commons, shown beside the maker's name in the sidebar.
    /// These are plain wordmarks, in the public domain as far as copyright goes; they stay the makers' trade marks
    /// and are only used to name the maker. They are downloaded once, never shipped with Retro Mania.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> MakerLogos = new Dictionary<string, string>
    {
        ["Nintendo"] = "Nintendo.svg",
        ["Sega"] = "SEGA logo.svg",
        ["Sony"] = "Sony logo.svg",
        ["NEC"] = "NEC logo.svg",
        ["Atari"] = "Atari Official 2012 Logo.svg",
        ["Commodore"] = "Commodore logo.svg",
        ["Microsoft"] = "Microsoft logo.svg",
        ["SNK"] = "SNK logo.svg",
        ["Coleco"] = "Coleco logo.svg",
        ["Mattel"] = "Mattel-brand.svg",
        ["Amstrad"] = "Amstrad logo.svg",
        ["Sharp"] = "Sharp logo.svg",
    };

    private readonly ConcurrentDictionary<string, Lazy<Task<bool>>> _fetching = new();

    public string LogoPath(string maker) =>
        Path.Combine(cacheFolder, "maker-" + Regex.Replace(maker.ToLowerInvariant(), "[^a-z0-9]+", "-") + ".png");

    /// <summary>Downloads a maker's logo once. True when it is on disk.</summary>
    public Task<bool> EnsureLogoAsync(string maker, CancellationToken ct = default)
    {
        if (File.Exists(LogoPath(maker)))
            return Task.FromResult(true);
        if (!MakerLogos.TryGetValue(maker, out var file))
            return Task.FromResult(false);
        var key = "maker:" + maker;
        var task = _fetching.GetOrAdd(key, _ => new Lazy<Task<bool>>(() => FetchLogoAsync(maker, file, ct))).Value;
        _ = task.ContinueWith(t => { if (!t.IsCompletedSuccessfully || !t.Result) _fetching.TryRemove(key, out _); }, TaskScheduler.Default);
        return task;
    }

    private async Task<bool> FetchLogoAsync(string maker, string file, CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(cacheFolder);
            var query = "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2&prop=imageinfo"
                + "&iiprop=url&iiurlwidth=250&titles=" + Uri.EscapeDataString("File:" + file);
            using var doc = await GetJsonAsync(query, ct).ConfigureAwait(false);
            var url = doc.RootElement.GetProperty("query").GetProperty("pages")[0].GetProperty("imageinfo")[0].GetProperty("thumburl").GetString()!;
            var bytes = await http.GetByteArrayAsync(url, ct).ConfigureAwait(false);
            await File.WriteAllBytesAsync(LogoPath(maker) + ".part", bytes, ct).ConfigureAwait(false);
            File.Move(LogoPath(maker) + ".part", LogoPath(maker), overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or KeyNotFoundException
                                       or InvalidOperationException or IndexOutOfRangeException or TaskCanceledException)
        {
            return false; // offline: tried again next time
        }
    }

    public static MachineFacts? For(string platformId) => Facts.GetValueOrDefault(platformId);

    public string ImagePath(string platformId) => Path.Combine(cacheFolder, platformId + ".png");

    private string DetailsPath(string platformId) => Path.Combine(cacheFolder, platformId + ".json");

    /// <summary>The downloaded description and credit, if they have been fetched.</summary>
    public MachineDetails? Details(string platformId)
    {
        try
        {
            return File.Exists(DetailsPath(platformId))
                ? JsonSerializer.Deserialize<MachineDetails>(File.ReadAllText(DetailsPath(platformId)))
                : null;
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Downloads the picture and description once. True when both are now on disk.</summary>
    public Task<bool> EnsureAsync(string platformId, CancellationToken ct = default)
    {
        // Windows games were once a section of remakes, with that article and picture: fetch Windows' own.
        if (platformId == "remakes" && Details(platformId) is { } old && old.ArticleUrl.EndsWith("Video_game_remake", StringComparison.Ordinal))
        {
            try
            {
                File.Delete(DetailsPath(platformId));
                File.Delete(ImagePath(platformId));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Task.FromResult(true);
            }
        }
        if (File.Exists(ImagePath(platformId)) && File.Exists(DetailsPath(platformId)))
            return Task.FromResult(true);
        if (!Facts.TryGetValue(platformId, out var facts))
            return Task.FromResult(false);
        var task = _fetching.GetOrAdd(platformId, id => new Lazy<Task<bool>>(() => FetchAsync(id, facts, ct))).Value;
        _ = task.ContinueWith(t => { if (!t.IsCompletedSuccessfully || !t.Result) _fetching.TryRemove(platformId, out _); }, TaskScheduler.Default);
        return task;
    }

    private async Task<bool> FetchAsync(string platformId, MachineFacts facts, CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(cacheFolder);
            // The photo: a 512-pixel copy, with its author and licence for the credit line.
            var file = "File:" + facts.ImageFile;
            var imageQuery = "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2&prop=imageinfo"
                + "&iiprop=url|extmetadata&iiurlwidth=512&iiextmetadatafilter=LicenseShortName|Artist&titles=" + Uri.EscapeDataString(file);
            using var imageDoc = await GetJsonAsync(imageQuery, ct).ConfigureAwait(false);
            var info = imageDoc.RootElement.GetProperty("query").GetProperty("pages")[0].GetProperty("imageinfo")[0];
            var thumbUrl = info.GetProperty("thumburl").GetString()!;
            var meta = info.GetProperty("extmetadata");
            var artist = PlainText(Meta(meta, "Artist")) is { Length: > 0 } a ? a : "Unknown";
            var licence = Meta(meta, "LicenseShortName") is { Length: > 0 } l ? l : "see Wikimedia Commons";
            var imagePage = info.GetProperty("descriptionurl").GetString() ?? "https://commons.wikimedia.org/wiki/" + Uri.EscapeDataString(file);

            // The description: the first few sentences of the Wikipedia article.
            var articleQuery = "https://en.wikipedia.org/w/api.php?action=query&format=json&formatversion=2&redirects=1"
                + "&prop=extracts&exintro=1&explaintext=1&exsentences=4&titles=" + Uri.EscapeDataString(facts.WikipediaTitle);
            using var articleDoc = await GetJsonAsync(articleQuery, ct).ConfigureAwait(false);
            var page = articleDoc.RootElement.GetProperty("query").GetProperty("pages")[0];
            var extract = page.TryGetProperty("extract", out var e) ? e.GetString() ?? "" : "";
            var title = page.GetProperty("title").GetString() ?? facts.WikipediaTitle;

            var bytes = await http.GetByteArrayAsync(thumbUrl, ct).ConfigureAwait(false);
            await File.WriteAllBytesAsync(ImagePath(platformId) + ".part", bytes, ct).ConfigureAwait(false);
            File.Move(ImagePath(platformId) + ".part", ImagePath(platformId), overwrite: true);

            var details = new MachineDetails(
                Tidy(extract),
                $"Photo: {artist}, {licence}, via Wikimedia Commons. Text: Wikipedia, CC BY-SA 4.0.",
                imagePage,
                "https://en.wikipedia.org/wiki/" + Uri.EscapeDataString(title.Replace(' ', '_')));
            await File.WriteAllTextAsync(DetailsPath(platformId), JsonSerializer.Serialize(details), new UTF8Encoding(false), ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or KeyNotFoundException
                                       or InvalidOperationException or IndexOutOfRangeException or TaskCanceledException)
        {
            return false; // offline: tried again next time the machine is shown
        }
    }

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        await using var stream = await http.GetStreamAsync(url, ct).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
    }

    private static string Meta(JsonElement meta, string name) =>
        meta.TryGetProperty(name, out var p) && p.TryGetProperty("value", out var v) ? v.GetString() ?? "" : "";

    /// <summary>Commons credits are HTML: keep the text only.</summary>
    internal static string PlainText(string html) =>
        System.Net.WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", "")).Trim();

    /// <summary>Wikipedia extracts keep pronunciation brackets and double spaces; tidy them for a short panel.</summary>
    internal static string Tidy(string extract)
    {
        var text = Regex.Replace(extract, @"\s*\(\s*[;,]?\s*\)", "");
        text = Regex.Replace(text, @"\s{2,}", " ");
        return text.Trim();
    }

    public void Clear()
    {
        _fetching.Clear();
        if (Directory.Exists(cacheFolder))
            Directory.Delete(cacheFolder, recursive: true);
    }
}
