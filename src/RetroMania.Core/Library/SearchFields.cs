namespace RetroMania.Core.Library;

/// <summary>
/// The details of a game that a library search reads. All of them are read unless some are turned off, so a
/// search for "Shinobi" can be kept to titles and leave out games made by "Team Shinobi".
/// </summary>
public static class SearchFields
{
    /// <summary>The setting that holds the details turned on, as keys joined with "|". Unset means all of them.</summary>
    public const string SettingKey = "search.fields";

    /// <summary>Key (the column of the search index) and the name shown.</summary>
    public static readonly IReadOnlyList<SearchKind> All =
    [
        new("Title", "Title", true),
        new("Series", "Series", true),
        new("Developer", "Developer", true),
        new("Publisher", "Publisher", true),
        new("Genre", "Genre", true),
    ];

    /// <summary>The details a setting's value turns on: all of them when it was never saved.</summary>
    public static IReadOnlySet<string> Parse(string? setting) =>
        setting is null
            ? All.Select(k => k.Key).ToHashSet()
            : setting.Split('|', StringSplitOptions.RemoveEmptyEntries).Where(k => All.Any(a => a.Key == k)).ToHashSet();

    public static string Format(IEnumerable<string> fields) => string.Join("|", All.Select(k => k.Key).Where(fields.Contains));

    /// <summary>The columns a search reads, or null when every detail is on and nothing is left out.</summary>
    public static IReadOnlyList<string>? Columns(IReadOnlySet<string> fields) =>
        All.All(k => fields.Contains(k.Key)) ? null : All.Select(k => k.Key).Where(fields.Contains).ToList();
}

/// <summary>Says which details of a game a search's words were found in, so the game card can show why it was found.</summary>
public static class SearchMatch
{
    /// <summary>
    /// The details of <paramref name="game"/> that hold a word starting with one of the search's words, as the
    /// name shown and the detail's text. Only <paramref name="fields"/> are read; null reads them all.
    /// </summary>
    public static IReadOnlyList<(string Name, string Value)> Find(RetroMania.Core.Data.GameRecord game, string? text, IReadOnlyList<string>? fields = null)
    {
        var wanted = Words(text);
        if (wanted.Count == 0)
            return [];
        var found = new List<(string, string)>();
        foreach (var field in SearchFields.All)
        {
            if (fields is not null && !fields.Contains(field.Key))
                continue;
            var value = field.Key switch
            {
                "Title" => game.Title,
                "Series" => game.Series,
                "Developer" => game.Developer,
                "Publisher" => game.Publisher,
                _ => game.Genre,
            };
            if (string.IsNullOrWhiteSpace(value))
                continue;
            var words = Words(value);
            // "pacman" is found in "Pac-Man": the words run together are read as well.
            var joined = string.Concat(words);
            if (wanted.Any(w => words.Any(v => v.StartsWith(w, StringComparison.Ordinal)) || joined.Contains(w, StringComparison.Ordinal)))
                found.Add((field.Name, value.Trim()));
        }
        return found;
    }

    private static List<string> Words(string? text)
    {
        var words = new List<string>();
        var sb = new System.Text.StringBuilder();
        foreach (var ch in (text ?? "") + " ")
        {
            if (char.IsLetterOrDigit(ch))
                sb.Append(char.ToLowerInvariant(ch));
            else if (sb.Length > 0)
            {
                words.Add(sb.ToString());
                sb.Clear();
            }
        }
        return words;
    }
}
