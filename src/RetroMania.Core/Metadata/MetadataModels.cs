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

    /// <summary>Whether to use the games databases: ScreenScraper and IGDB. They always come first when on.</summary>
    public bool Databases { get; init; } = true;

    /// <summary>Whether to try the stand-in sources (Wikipedia) for a game the games databases have nothing on, or when they are off.</summary>
    public bool Fallbacks { get; init; } = true;

    public bool HasScreenScraper =>
        !string.IsNullOrWhiteSpace(ScreenScraperDevId) && !string.IsNullOrWhiteSpace(ScreenScraperDevPassword);

    public bool HasIgdb => !string.IsNullOrWhiteSpace(IgdbClientId) && !string.IsNullOrWhiteSpace(IgdbClientSecret);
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
