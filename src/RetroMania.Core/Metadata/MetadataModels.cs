using System.Globalization;
using System.Text;
using RetroMania.Core.Data;
using RetroMania.Core.Import;

namespace RetroMania.Core.Metadata;

/// <summary>What the scraper may use: the user's choices and login from Settings, plus the app's built-in API credentials.</summary>
public sealed record MetadataSettings
{
    public bool Enabled { get; init; } = true;

    /// <summary>Preferred region for names and box art: Europe, USA, Japan or World.</summary>
    public string Region { get; init; } = "Europe";

    /// <summary>Two-letter language code for descriptions and genres.</summary>
    public string Language { get; init; } = "en";

    /// <summary>The user's own ScreenScraper login, from Settings. It raises their thread count and daily quota.</summary>
    public string? ScreenScraperUser { get; init; }
    public string? ScreenScraperPassword { get; init; }

    // The app's own credentials, the same on every PC. They default to the values built into the app
    // and are only set directly by tests.
    public string? ScreenScraperDevId { get; init; } = AppCredentials.ScreenScraperDevId;
    public string? ScreenScraperDevPassword { get; init; } = AppCredentials.ScreenScraperDevPassword;
    public string? IgdbClientId { get; init; } = AppCredentials.IgdbClientId;
    public string? IgdbClientSecret { get; init; } = AppCredentials.IgdbClientSecret;

    /// <summary>The kinds of media to fetch; others are skipped everywhere, the user's own folders included.</summary>
    public IReadOnlySet<string> MediaTypes { get; init; } = new HashSet<string>(MediaType.All, StringComparer.Ordinal);

    /// <summary>The user's own collections of artwork and videos, searched before any website.</summary>
    public IReadOnlyList<string> LocalFolders { get; init; } = [];

    /// <summary>Where artwork and videos are looked for, in the user's order.</summary>
    public SourceOrder Media { get; init; } = SourceOrder.DefaultMedia;

    /// <summary>Where game info is looked for, in the user's order.</summary>
    public SourceOrder Info { get; init; } = SourceOrder.DefaultInfo;

    public bool HasScreenScraper =>
        !string.IsNullOrWhiteSpace(ScreenScraperDevId) && !string.IsNullOrWhiteSpace(ScreenScraperDevPassword);

    public bool HasIgdb => !string.IsNullOrWhiteSpace(IgdbClientId) && !string.IsNullOrWhiteSpace(IgdbClientSecret);
}

/// <summary>The kinds of source artwork and game info can come from. The user ticks the ones to use and puts them in order.</summary>
public static class SourceKind
{
    /// <summary>The user's own folders of artwork and videos. For media only.</summary>
    public const string Local = "local";

    /// <summary>The games databases: ScreenScraper and IGDB, and for pictures libretro-thumbnails too.</summary>
    public const string Databases = "databases";

    /// <summary>A search of the web: Wikipedia.</summary>
    public const string Web = "web";

    /// <summary>The AI: a cover it paints, or a description it tidies from what a web search found.</summary>
    public const string Ai = "ai";

    public static string NameOf(string kind) => kind switch
    {
        Local => "Local library",
        Databases => "ScreenScraper / IGDB",
        Web => "Web search",
        _ => "AI",
    };
}

/// <summary>
/// The sources for media or for info, in the order they are tried, and which of them are ticked. A source
/// higher in the order wins: what it has replaces what a lower one gave.
/// </summary>
public sealed class SourceOrder
{
    /// <summary>Media: the user's own folders, then the games databases, then a web search, then the AI.</summary>
    public static SourceOrder DefaultMedia { get; } = new([SourceKind.Local, SourceKind.Databases, SourceKind.Web, SourceKind.Ai]);

    /// <summary>Info: the games databases, then the AI's tidied version of what a web search found, then that find as it is.</summary>
    public static SourceOrder DefaultInfo { get; } = new([SourceKind.Databases, SourceKind.Ai, SourceKind.Web]);

    public SourceOrder(IReadOnlyList<string> order, IEnumerable<string>? on = null)
    {
        Order = order;
        On = new HashSet<string>((on ?? order).Where(order.Contains), StringComparer.Ordinal);
    }

    /// <summary>Every source, ticked or not, best first.</summary>
    public IReadOnlyList<string> Order { get; }

    /// <summary>The sources that are ticked.</summary>
    public IReadOnlySet<string> On { get; }

    /// <summary>The ticked sources, best first.</summary>
    public IEnumerable<string> Enabled => Order.Where(On.Contains);

    public bool Uses(string kind) => On.Contains(kind);

    /// <summary>A source's place in the order, 0 being the best. A source not in the order comes last.</summary>
    public int Rank(string kind)
    {
        for (var i = 0; i < Order.Count; i++)
            if (Order[i] == kind)
                return i;
        return int.MaxValue - 1;
    }

    /// <summary>The same order with these sources unticked.</summary>
    public SourceOrder Without(params string[] kinds) => new(Order, On.Except(kinds));

    /// <summary>
    /// The place in the order of the source a saved picture came from. A picture from outside the order (a
    /// store's own, one the user chose) is better than any: -1.
    /// </summary>
    public int RankOfMedia(string? source) => source switch
    {
        LocalMedia.SourceName => Rank(SourceKind.Local),
        ScreenScraperClient.SourceName or IgdbClient.SourceName or LibretroThumbnails.SourceName => Rank(SourceKind.Databases),
        FallbackSources.Wikipedia => Rank(SourceKind.Web),
        FallbackSources.Ai => Rank(SourceKind.Ai),
        // Behind every source in the order, so any of them replaces it later.
        FallbackSources.GameFile => int.MaxValue - 1,
        _ => -1,
    };

    /// <summary>The place in the order of the source a saved description came from; -1 when it is from outside the order.</summary>
    public int RankOfInfo(string? source) => source switch
    {
        ScreenScraperClient.SourceName or IgdbClient.SourceName => Rank(SourceKind.Databases),
        FallbackSources.Wikipedia => Rank(SourceKind.Web),
        FallbackSources.Ai => Rank(SourceKind.Ai),
        _ => -1,
    };

    /// <summary>The order as it is stored: the sources best first, separated by commas, an unticked one with a minus sign.</summary>
    public string Text => string.Join(',', Order.Select(k => On.Contains(k) ? k : "-" + k));

    /// <summary>
    /// Reads a stored order. Sources it leaves out are added at the end, ticked or not as <paramref name="missingOn"/>
    /// says; ones that don't belong are dropped. With nothing stored, the usual order with <paramref name="missingOn"/> deciding the ticks.
    /// </summary>
    public static SourceOrder Parse(string? text, SourceOrder usual, Func<string, bool> missingOn)
    {
        var order = new List<string>();
        var on = new List<string>();
        foreach (var part in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var off = part.StartsWith('-');
            var kind = off ? part[1..] : part;
            if (!usual.Order.Contains(kind) || order.Contains(kind))
                continue;
            order.Add(kind);
            if (!off)
                on.Add(kind);
        }
        foreach (var kind in usual.Order)
        {
            if (order.Contains(kind))
                continue;
            order.Add(kind);
            if (missingOn(kind))
                on.Add(kind);
        }
        return new SourceOrder(order, on);
    }
}

/// <summary>A picture one source offers for a game.</summary>
public sealed record MediaCandidate(string Type, string Url, string Source);

/// <summary>Information one source found for a game. Null means "not known here".</summary>
public sealed class FoundInfo
{
    public string? Description { get; set; }
    public List<string> Genres { get; } = [];
    public string? Series { get; set; }
    public int? Year { get; set; }
    public string? Publisher { get; set; }
    public string? Developer { get; set; }
    public int? Players { get; set; }
    public int? Rating { get; set; }
    public long? SourceId { get; set; }
    public List<MediaCandidate> Media { get; } = [];
}

/// <summary>Name matching shared by the sources.</summary>
public static class TitleMatch
{
    private static readonly string[] Unwanted = ["beta", "proto", "demo", "sample", "hack", "pirate", "unl", "aftermarket", "program"];

    /// <summary>A loose key for comparing titles: "The Legend of Zelda: A Link..." and "Legend of Zelda, The - A Link..." match.</summary>
    /// <param name="title">The game's name.</param>
    /// <param name="numerals">Also read II to IX as 2 to 9, so "Street Fighter II" and "Street Fighter 2" match.</param>
    public static string Key(string title, bool numerals = false)
    {
        // A degree sign is the word: "720\u00B0" is "720 Degrees".
        var t = GameName.Parse(title).Title.Replace("\u00B0", " degrees ").Replace("\u00BA", " degrees ")
            .ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(t.Length);
        var words = new List<string>();
        foreach (var ch in t)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (sb.Length > 0)
            {
                words.Add(sb.ToString());
                sb.Clear();
            }
        }
        if (sb.Length > 0)
            words.Add(sb.ToString());
        if (words.Count > 1 && words[0] == "the")
            words.RemoveAt(0);
        // "Ghosts 'n Goblins" and "Ghosts and Goblins" are one name.
        words.RemoveAll(w => w is "and" or "n");
        if (numerals)
            for (var i = 0; i < words.Count; i++)
                words[i] = words[i] switch
                {
                    "ii" => "2",
                    "iii" => "3",
                    "iv" => "4",
                    "v" => "5",
                    "vi" => "6",
                    "vii" => "7",
                    "viii" => "8",
                    "ix" => "9",
                    var w => w,
                };
        return string.Concat(words);
    }

    /// <summary>
    /// Scores a candidate name against the preferred region: higher is better, below zero means "don't use".
    /// </summary>
    public static int Score(string candidateName, string? gameRegion, string preferredRegion, string? gameTags = null)
    {
        var parsed = GameName.Parse(candidateName);
        var tags = (parsed.Tags ?? "").ToLowerInvariant();
        var own = (gameTags ?? "").ToLowerInvariant();
        if (Unwanted.Any(u => tags.Contains(u, StringComparison.Ordinal) && !own.Contains(u, StringComparison.Ordinal)))
            return -1;

        var region = parsed.Region ?? "";
        var score = 0;
        if (gameRegion is not null && region.Equals(gameRegion, StringComparison.OrdinalIgnoreCase))
            score += 100;
        score += RegionRank(region, preferredRegion);
        score -= tags.Length == 0 ? 0 : 5 + tags.Count(c => c == ',');
        return score;
    }

    /// <summary>Order of regions to fall back through, starting with the preferred one.</summary>
    public static IReadOnlyList<string> RegionOrder(string preferred) => preferred switch
    {
        "USA" => ["USA", "World", "Europe", "UK", "Japan"],
        "Japan" => ["Japan", "World", "USA", "Europe", "UK"],
        "World" => ["World", "Europe", "UK", "USA", "Japan"],
        _ => ["UK", "Europe", "World", "USA", "Japan"],
    };

    private static int RegionRank(string region, string preferred)
    {
        var order = RegionOrder(preferred);
        var parts = region.Split(',', StringSplitOptions.TrimEntries);
        var best = 0;
        for (var i = 0; i < order.Count; i++)
        {
            if (parts.Contains(order[i], StringComparer.OrdinalIgnoreCase))
                best = Math.Max(best, 50 - i * 10);
        }
        return best;
    }
}

/// <summary>Turns a <see cref="GameRecord"/> plus files into what a source needs to look it up.</summary>
public sealed record LookupRequest(GameRecord Game, Platforms.PlatformInfo Platform, string? FileName, long? FileSize, string? Crc32);
