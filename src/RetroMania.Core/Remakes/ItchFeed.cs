using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace RetroMania.Core.Remakes;

/// <summary>A free Windows game listed on itch.io.</summary>
public sealed record ItchGame(string Name, string Url, string Description, string Genre, DateTimeOffset? Updated);

/// <summary>
/// Browses itch.io's free Windows games by tag, from the public feeds itch.io publishes for each of its
/// browse pages. itch.io asks programs not to use its search or its download links (robots.txt), and has no
/// download service for other apps, so a game is opened on its own page for the user to download.
/// </summary>
public sealed class ItchFeed(HttpClient http)
{
    /// <summary>The tags on offer: what the button says, and itch.io's name for the tag.</summary>
    public static readonly IReadOnlyList<(string Label, string Tag)> Tags =
        [("Remakes", "remake"), ("Demakes", "demake"), ("Fan games", "fangame"), ("Retro", "retro")];

    /// <summary>The orders on offer: what the button says, and the part of the address that asks for it.</summary>
    public static readonly IReadOnlyList<(string Label, string Path)> Orders =
        [("Popular", ""), ("Top rated", "top-rated/"), ("Newest", "newest/")];

    public const int PageSize = 36;

    public static string Address(string tag, string order, int page) =>
        $"https://itch.io/games/{order}free/platform-windows/tag-{tag}.xml" + (page > 1 ? "?page=" + page : "");

    public async Task<IReadOnlyList<ItchGame>> GetAsync(string tag, string order, int page, CancellationToken ct)
    {
        if (Tags.All(t => t.Tag != tag) || Orders.All(o => o.Path != order))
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
                .FirstOrDefault(t => !NotGenre.Contains(t, StringComparer.OrdinalIgnoreCase)) ?? "";
            var description = System.Net.WebUtility.HtmlDecode(Regex.Replace((string?)item.Element("description") ?? "", "<[^>]+>", "")).Trim();
            var updated = DateTimeOffset.TryParse((string?)item.Element("updateDate") ?? (string?)item.Element("pubDate"),
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var when) ? when : (DateTimeOffset?)null;
            games.Add(new ItchGame(name, uri.AbsoluteUri, description, genre, updated));
        }
        return games;
    }

    private static readonly string[] NotGenre = ["Free", "Windows", "macOS", "Linux", "Android", "HTML5", "Web", "iOS"];
}
