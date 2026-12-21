using System.Text.RegularExpressions;

namespace RetroMania.Core.Import;

/// <summary>A file or database name split into title, region and disc number.</summary>
public sealed record GameName(string Title, string SortTitle, string? Region, int? Disc, string? Tags, int? Year = null, string? Publisher = null)
{
    private static readonly Regex DiscTag = new(@"^(?:disc|disk|cd|side)\s*(\d+)(?:\s*of\s*\d+)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // "Disk 1 - Intro Disk", "Disk A", and disks with a name and no number: "Boot Disk", "Hi-Res Disk", "HD Installer and Hints".
    private static readonly Regex DiscLabelled = new(@"^(?:disc|disk|cd|side)\s*(\d+)\s*-\s*.+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex DiscLetter = new(@"^(?:disc|disk|side)\s*([A-H])$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex DiscNamed = new(@"^(.+?)\s+dis[ck]$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex DiscInstaller = new(@"^(?:HD\s+|hard\s*(?:disk|drive)\s+)?install(?:er|ation)?\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex NotAGameDisk = new(@"\b(demo|cover|coverdisk|preview|bonus|extras?)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Which disk of a game a bracketed tag names, or null when it isn't a disk tag. Numbered disks keep their
    /// number; named ones get a place in the order a game is loaded: boot and intro first, then the game disk,
    /// then data disks, with an installer last.
    /// </summary>
    public static int? DiscOf(string tag)
    {
        if (DiscTag.Match(tag) is { Success: true } d)
            return int.Parse(d.Groups[1].Value);
        if (DiscLabelled.Match(tag) is { Success: true } l)
            return int.Parse(l.Groups[1].Value);
        if (DiscLetter.Match(tag) is { Success: true } a)
            return char.ToUpperInvariant(a.Groups[1].Value[0]) - 'A' + 1;
        if (DiscInstaller.IsMatch(tag))
            return 90;
        if (DiscNamed.Match(tag) is { Success: true } n && !NotAGameDisk.IsMatch(tag))
        {
            var label = n.Groups[1].Value.ToLowerInvariant();
            return label is "boot" or "intro" or "start" or "program" or "install" or "startup" ? 1
                : label is "game" or "main" or "hi-res" or "play" ? 2
                : 50;
        }
        return null;
    }

    private static readonly Regex YearTag = new(@"^((?:19|20)\d\d)(?:-\d\d){0,2}$", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s{2,}", RegexOptions.Compiled);

    private static readonly string[] Regions =
    [
        "Europe", "USA", "Japan", "World", "UK", "Germany", "France", "Spain", "Italy", "Australia",
        "Korea", "Brazil", "Asia", "Netherlands", "Sweden", "Canada", "China", "Taiwan", "Russia",
        "E", "U", "J", "W", "EU", "US", "JP", "PAL", "NTSC",
    ];

    /// <summary>GoodTools and other short region codes, written out as No-Intro does.</summary>
    private static readonly Dictionary<string, string> Codes = new(StringComparer.Ordinal)
    {
        ["U"] = "USA",
        ["US"] = "USA",
        ["E"] = "Europe",
        ["EU"] = "Europe",
        ["J"] = "Japan",
        ["JP"] = "Japan",
        ["W"] = "World",
        ["A"] = "Australia",
        ["B"] = "Brazil",
        ["C"] = "China",
        ["F"] = "France",
        ["G"] = "Germany",
        ["K"] = "Korea",
        ["S"] = "Spain",
        ["I"] = "Italy",
        ["Sw"] = "Sweden",
        ["Nl"] = "Netherlands",
        ["UK"] = "UK",
        ["PAL"] = "Europe",
        ["NTSC"] = "USA",
    };

    /// <summary>A region written out in full: "U" is USA, "UE" is "USA, Europe", "Europe" stays as it is.</summary>
    public static string? NormalizeRegion(string? region)
    {
        if (string.IsNullOrWhiteSpace(region))
            return null;
        var parts = new List<string>();
        foreach (var raw in region.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (Codes.TryGetValue(raw, out var full))
                parts.Add(full);
            else if (raw.Length is 2 or 3 && raw.All(ch => ch is 'U' or 'E' or 'J' or 'W'))
                parts.AddRange(raw.Select(ch => Codes[ch.ToString()]));
            else
                parts.Add(char.ToUpperInvariant(raw[0]) + raw[1..]);
        }
        return string.Join(", ", parts.Distinct());
    }

    /// <summary>
    /// The bracketed parts of a name, in order, with nested brackets kept inside their group:
    /// "DuckTales (U) [Hack angrylion (06.09.2009)]" gives "U" and "Hack angrylion (06.09.2009)".
    /// </summary>
    private static List<(string Inner, bool Square, int Start)> Groups(string name)
    {
        var groups = new List<(string, bool, int)>();
        var i = 0;
        while (i < name.Length)
        {
            if (name[i] is '(' or '[')
            {
                var start = i;
                var depth = 0;
                var j = i;
                for (; j < name.Length; j++)
                {
                    if (name[j] is '(' or '[')
                        depth++;
                    else if (name[j] is ')' or ']' && --depth == 0)
                        break;
                }
                // An unclosed bracket runs to the end of the name.
                groups.Add((name[(start + 1)..Math.Min(j, name.Length)].Trim(), name[start] == '[', start));
                i = j + 1;
                continue;
            }
            i++;
        }
        return groups;
    }

    /// <summary>The name with every bracketed group taken out.</summary>
    private static string Strip(string name)
    {
        var sb = new System.Text.StringBuilder();
        var depth = 0;
        foreach (var ch in name)
        {
            if (ch is '(' or '[')
                depth++;
            else if (ch is ')' or ']')
                depth = Math.Max(0, depth - 1);
            else if (depth == 0)
                sb.Append(ch);
        }
        return sb.ToString();
    }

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
        foreach (var (inner, square, _) in Groups(name))
        {
            if (!square && year is null && YearTag.Match(inner) is { Success: true } y)
            {
                // TOSEC: "Title (1993)(Publisher)(...)"
                year = int.Parse(y.Groups[1].Value);
                afterYear = true;
                continue;
            }
            if (afterYear && !square && publisher is null && !IsRegion(inner) && DiscOf(inner) is null)
            {
                publisher = inner;
                afterYear = false;
                continue;
            }
            afterYear = false;
            if (DiscOf(inner) is { } d)
                disc ??= d;
            else if (region is null && !square && IsRegion(inner))
                region = NormalizeRegion(inner);
            else if (inner.Length > 0)
                tags.Add(inner);
        }

        var title = Spaces.Replace(Strip(name), " ").Trim().TrimEnd('-', ',').Trim();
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
        inner.Length > 0 && inner.Split(',', StringSplitOptions.TrimEntries)
             .All(part => Regions.Contains(part, StringComparer.OrdinalIgnoreCase) || Codes.ContainsKey(part)
                          || (part.Length is 2 or 3 && part.All(ch => ch is 'U' or 'E' or 'J' or 'W')));
}
