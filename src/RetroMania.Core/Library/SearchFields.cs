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
