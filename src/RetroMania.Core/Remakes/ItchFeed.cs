using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace RetroMania.Core.Remakes;

/// <summary>A game listed on itch.io.</summary>
/// <param name="Released">When the game's page was published.</param>
/// <param name="Price">"Free", or the price as itch.io gives it.</param>
/// <param name="RunsOn">What the download runs on as it comes: Windows, macOS, Linux, Android, Browser. Empty when it is for the old machine or an emulator.</param>
public sealed record ItchGame(string Name, string Url, string Description, string Genre, DateTimeOffset? Updated,
    DateTimeOffset? Released = null, string Price = "", string RunsOn = "");

/// <summary>
/// Browses itch.io's games by the tag of the machine they are for, from the public feeds itch.io publishes for each of its
/// browse pages. itch.io asks programs not to use its search or its download links (robots.txt), and has no
/// download service for other apps, so a game is opened on its own page for the user to download.
/// </summary>
public sealed class ItchFeed(HttpClient http)
{
    /// <summary>The machines on offer: what the list says, and itch.io's tag for games made for that machine.</summary>
    public static readonly IReadOnlyList<(string Label, string Tag)> Platforms =
    [
        ("Amiga", "amiga"), ("Amstrad CPC", "amstrad-cpc"), ("Apple II", "apple-ii"), ("Atari 2600", "atari-2600"),
        ("Atari 7800", "atari-7800"), ("Atari Jaguar", "atari-jaguar"), ("Atari Lynx", "atari-lynx"), ("Atari ST", "atari-st"),
        ("BBC Micro", "bbc-micro"), ("ColecoVision", "colecovision"), ("Commodore 64", "commodore-64"),
        ("Commodore Plus/4 and C16", "plus4"), ("Commodore VIC-20", "vic-20"), ("DOS", "ms-dos"), ("Dreamcast", "dreamcast"),
        ("Game Boy", "gameboy"), ("Game Boy Advance", "gameboy-advance"), ("Game Boy Color", "game-boy-color"),
        ("Game Gear", "game-gear"), ("Master System", "sega-master-system"), ("MEGA65", "mega65"),
        ("Mega Drive / Genesis", "sega-genesis"), ("MSX", "msx"), ("Neo Geo", "neo-geo"), ("NES", "nes"),
        ("Nintendo 64", "nintendo-64"), ("PC Engine", "pc-engine"), ("PICO-8", "pico-8"), ("PlayStation", "ps1"),
        ("Saturn", "sega-saturn"), ("SNES", "snes"), ("Vectrex", "vectrex"), ("Virtual Boy", "virtual-boy"),
        ("ZX Spectrum", "zx-spectrum"), ("ZX Spectrum Next", "zx-spectrum-next"),
    ];

    /// <summary>The tag listed when no machine is picked: itch.io's own "retro" tag.</summary>
    public const string AnyPlatformTag = "retro";

    /// <summary>The first year itch.io has games from.</summary>
    public const int FirstYear = 2013;

    /// <summary>The orders on offer: what the button says, and the part of the address that asks for it.</summary>
    public static readonly IReadOnlyList<(string Label, string Path)> Orders =
        [("Popular", ""), ("Top rated", "top-rated/"), ("Newest", "newest/")];

    public const int PageSize = 36;

    public static string Address(string tag, string order, int page) =>
        $"https://itch.io/games/{order}tag-{tag}.xml" + (page > 1 ? "?page=" + page : "");

    public async Task<IReadOnlyList<ItchGame>> GetAsync(string tag, string order, int page, CancellationToken ct)
    {
        if ((tag != AnyPlatformTag && Platforms.All(t => t.Tag != tag)) || Orders.All(o => o.Path != order))
            throw new ArgumentException("Unknown tag or order.");
        try
        {
            var xml = await http.GetStringAsync(Address(tag, order, page), ct).ConfigureAwait(false);
            return Parse(xml);
        }
        catch (Exception e) when (e is HttpRequestException or XmlException)
        {
            throw new RemakeException("itch.io couldn't be reached: " + e.Message, e);
        }
    }

    /// <summary>Reads a feed. Entries whose link isn't an https itch.io page are left out.</summary>
    public static IReadOnlyList<ItchGame> Parse(string xml)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(xml), settings);
        var doc = XDocument.Load(reader);
        var games = new List<ItchGame>();
        foreach (var item in doc.Descendants("item"))
        {
            var link = (string?)item.Element("link") ?? "";
            if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
                || !(uri.Host == "itch.io" || uri.Host.EndsWith(".itch.io", StringComparison.OrdinalIgnoreCase)))
                continue;
            var title = (string?)item.Element("title") ?? "";
            var name = ((string?)item.Element("plainTitle") ?? Regex.Replace(title, @"\s*\[[^\]]*\]", "")).Trim();
            if (name.Length == 0)
                continue;
            // The title ends with tags in brackets: [Free] [Genre] [Windows]…; the genre is the one that is neither price nor platform.
            var genre = Regex.Matches(title, @"\[([^\]]+)\]").Select(m => m.Groups[1].Value)
                .FirstOrDefault(t => !NotGenre.Contains(t, StringComparer.OrdinalIgnoreCase)
                                     && !t.EndsWith("% Off", StringComparison.OrdinalIgnoreCase) && !t.Any(char.IsDigit)) ?? "";
            var description = System.Net.WebUtility.HtmlDecode(Regex.Replace((string?)item.Element("description") ?? "", "<[^>]+>", "")).Trim();
            var updated = DateTimeOffset.TryParse((string?)item.Element("updateDate") ?? (string?)item.Element("pubDate"),
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var when) ? when : (DateTimeOffset?)null;
            var released = DateTimeOffset.TryParse((string?)item.Element("pubDate"),
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var first) ? first : (DateTimeOffset?)null;
            var price = ((string?)item.Element("price") ?? "").Trim();
            if (price.Length > 0 && price.Trim('$', '0', '.', ',').Length == 0)
                price = "Free";
            else if (price.Length > 24)
                price = "";
            var runsOn = string.Join(", ", (item.Element("platforms")?.Elements() ?? [])
                .Select(p => p.Name.LocalName switch { "windows" => "Windows", "osx" => "macOS", "linux" => "Linux", "android" => "Android", "html" => "Browser", _ => "" })
                .Where(p => p.Length > 0));
            games.Add(new ItchGame(name, uri.AbsoluteUri, description, genre, updated, released, price, runsOn));
        }
        return games;
    }

    private static readonly string[] NotGenre = ["Free", "Windows", "macOS", "Linux", "Android", "HTML5", "Web", "iOS"];
}
