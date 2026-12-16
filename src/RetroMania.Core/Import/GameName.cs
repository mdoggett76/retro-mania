using System.Text.RegularExpressions;

namespace RetroMania.Core.Import;

/// <summary>A file or database name split into title, region and disc number.</summary>
public sealed record GameName(string Title, string SortTitle, string? Region, int? Disc, string? Tags, int? Year = null, string? Publisher = null)
{
    private static readonly Regex Brackets = new(@"\s*[\(\[]([^\)\]]*)[\)\]]", RegexOptions.Compiled);
    private static readonly Regex DiscTag = new(@"^(?:disc|disk|cd|side)\s*(\d+)(?:\s*of\s*\d+)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex YearTag = new(@"^((?:19|20)\d\d)(?:-\d\d){0,2}$", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s{2,}", RegexOptions.Compiled);

    private static readonly string[] Regions =
    [
        "Europe", "USA", "Japan", "World", "UK", "Germany", "France", "Spain", "Italy", "Australia",
        "Korea", "Brazil", "Asia", "Netherlands", "Sweden", "Canada", "China", "Taiwan", "Russia",
        "E", "U", "J", "W", "EU", "US", "JP", "PAL", "NTSC",
    ];

    /// <summary>Parses No-Intro, Redump, TOSEC and Cloanto style names ("Title (Europe) (Disc 1)").</summary>
    public static GameName Parse(string rawName)
    {
        var name = rawName.Replace('_', ' ').Trim();
        string? region = null;
        int? disc = null;
        var tags = new List<string>();

        int? year = null;
        string? publisher = null;
        var afterYear = false;
        foreach (Match m in Brackets.Matches(name))
        {
            var inner = m.Groups[1].Value.Trim();
            var square = m.Value.TrimStart().StartsWith('[');
            if (!square && year is null && YearTag.Match(inner) is { Success: true } y)
            {
                // TOSEC: "Title (1993)(Publisher)(...)"
                year = int.Parse(y.Groups[1].Value);
                afterYear = true;
                continue;
            }
            if (afterYear && !square && publisher is null && !IsRegion(inner) && !DiscTag.IsMatch(inner))
            {
                publisher = inner;
                afterYear = false;
                continue;
            }
            afterYear = false;
            if (DiscTag.Match(inner) is { Success: true } d)
                disc = int.Parse(d.Groups[1].Value);
            else if (region is null && IsRegion(inner))
                region = inner;
            else if (inner.Length > 0)
                tags.Add(inner);
        }

        var title = Spaces.Replace(Brackets.Replace(name, ""), " ").Trim();
        if (title.Length == 0)
            title = name;

        // "Legend of Zelda, The" -> "The Legend of Zelda"
        foreach (var article in new[] { "The", "A", "An" })
        {
            var suffix = ", " + article;
            var idx = title.IndexOf(suffix, StringComparison.Ordinal);
            if (idx > 0 && (idx + suffix.Length == title.Length || title[idx + suffix.Length] is ' ' or '-' or ':'))
            {
                title = article + " " + title.Remove(idx, suffix.Length);
                break;
            }
        }

        return new GameName(title, MakeSortTitle(title), region, disc, tags.Count > 0 ? string.Join(", ", tags) : null, year, publisher);
    }

    public static string MakeSortTitle(string title)
    {
        var t = title.Trim();
        foreach (var article in new[] { "The ", "A ", "An " })
        {
            if (t.StartsWith(article, StringComparison.OrdinalIgnoreCase) && t.Length > article.Length)
            {
                t = t[article.Length..];
                break;
            }
        }
        return t.ToLowerInvariant();
    }

    private static bool IsRegion(string inner) =>
        inner.Split(',', StringSplitOptions.TrimEntries)
             .All(part => Regions.Contains(part, StringComparer.OrdinalIgnoreCase));
}
