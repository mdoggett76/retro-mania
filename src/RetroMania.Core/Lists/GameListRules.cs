using System.Text.Json;
using System.Text.Json.Serialization;

namespace RetroMania.Core.Lists;

/// <summary>Where a group's words are looked for.</summary>
public static class RuleField
{
    /// <summary>The game's genres only.</summary>
    public const string Genre = "genre";

    /// <summary>The title (and series) only.</summary>
    public const string Title = "title";

    /// <summary>Title, series, genres and description.</summary>
    public const string Text = "text";
}

/// <summary>A set of words, any one of which is enough. Every group in a list must be met.</summary>
public sealed record RuleGroup(
    [property: JsonPropertyName("field")] string Field,
    [property: JsonPropertyName("terms")] IReadOnlyList<string> Terms)
{
    /// <summary>
    /// Words that fit the subject but are common in other senses too ("western" for the Wild West is also
    /// "Western Europe"). One of them is enough in a game's series or genres, which say what the game is; in its
    /// title and description it takes two different ones. This keeps a stray word from putting a game in the list.
    /// </summary>
    [JsonPropertyName("weak_terms")]
    public IReadOnlyList<string> WeakTerms { get; init; } = [];
}

/// <summary>
/// What an intelligent list keeps: rules the AI wrote from the user's prompt once. Retro Mania checks them against
/// the library itself, so the list stays up to date as games are added, with no AI needed.
/// </summary>
public sealed record GameListRules
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";

    [JsonPropertyName("summary")]
    public string Summary { get; init; } = "";

    /// <summary>Only these machines or stores, by id; empty for all.</summary>
    [JsonPropertyName("platforms")]
    public IReadOnlyList<string> Platforms { get; init; } = [];

    [JsonPropertyName("exclude_platforms")]
    public IReadOnlyList<string> ExcludePlatforms { get; init; } = [];

    [JsonPropertyName("groups")]
    public IReadOnlyList<RuleGroup> Groups { get; init; } = [];

    /// <summary>Words that rule a game out when they are anywhere in its title, genres or description.</summary>
    [JsonPropertyName("exclude_terms")]
    public IReadOnlyList<string> ExcludeTerms { get; init; } = [];

    [JsonPropertyName("year_from")]
    public int? YearFrom { get; init; }

    [JsonPropertyName("year_to")]
    public int? YearTo { get; init; }

    [JsonPropertyName("min_players")]
    public int? MinPlayers { get; init; }

    /// <summary>Only games rated at least this much, out of 100; games with no rating are left out.</summary>
    [JsonPropertyName("min_rating")]
    public int? MinRating { get; init; }

    [JsonPropertyName("favourites_only")]
    public bool FavouritesOnly { get; init; }

    /// <summary>"any", "played" or "not_played".</summary>
    [JsonPropertyName("played")]
    public string Played { get; init; } = "any";

    /// <summary>
    /// Games the AI's check took out of the list, by title: found by the words above, but not what was asked for.
    /// </summary>
    [JsonPropertyName("dropped")]
    public IReadOnlyList<string> Dropped { get; init; } = [];

    /// <summary>Every game the AI's check has looked at, by title, so a later check reads only the new ones.</summary>
    [JsonPropertyName("checked")]
    public IReadOnlyList<string> Checked { get; init; } = [];

    /// <summary>
    /// The forms of a word a rule matches as whole words: "shoot" also finds shoots, shooter, shooters and shooting;
    /// "race" finds races, racer and racing. "car" doesn't find "carrier".
    /// </summary>
    public static IReadOnlyList<string> WordForms(string term)
    {
        var forms = new List<string> { term };
        if (term.Contains(' ', StringComparison.Ordinal) || term.Length < 3)
        {
            forms.Add(term + "s");
            return forms;
        }
        var stem = term.EndsWith('e') ? term[..^1] : term;
        forms.AddRange([term + "s", term + "es", stem + "er", stem + "ers", stem + "ing", stem + "ed"]);
        if (term.EndsWith('y'))
            forms.Add(term[..^1] + "ies");
        return forms.Distinct().ToList();
    }

    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public static GameListRules? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return JsonSerializer.Deserialize<GameListRules>(json, Options)?.Cleaned();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Trims and lower-cases the words, drops empty groups and unknown fields, and keeps years sensible.</summary>
    public GameListRules Cleaned()
    {
        static IReadOnlyList<string> Words(IEnumerable<string>? terms) =>
            (terms ?? []).Select(t => (t ?? "").Replace("%", "", StringComparison.Ordinal).Replace('_', ' ').Trim().ToLowerInvariant()).Where(t => t.Length is > 1 and < 60).Distinct().ToList();

        var groups = (Groups ?? [])
            .Where(g => g is not null)
            .Select(g =>
            {
                var field = g.Field is RuleField.Genre or RuleField.Title ? g.Field : RuleField.Text;
                var strong = Words(g.Terms);
                var weak = Words(g.WeakTerms).Except(strong).ToList();
                // Outside a description there is no second word to wait for, and one weak word alone could never be met twice.
                if (field != RuleField.Text || (strong.Count == 0 && weak.Count == 1))
                    return new RuleGroup(field, [.. strong, .. weak]);
                return new RuleGroup(field, strong) { WeakTerms = weak };
            })
            .Where(g => g.Terms.Count + g.WeakTerms.Count > 0)
            .ToList();
        int? Year(int? y) => y is >= 1950 and <= 2100 ? y : null;
        return this with
        {
            Name = (Name ?? "").Trim(),
            Summary = (Summary ?? "").Trim(),
            Platforms = (Platforms ?? []).Select(p => p.Trim()).Where(p => p.Length > 0).Distinct().ToList(),
            ExcludePlatforms = (ExcludePlatforms ?? []).Select(p => p.Trim()).Where(p => p.Length > 0).Distinct().ToList(),
            Groups = groups,
            ExcludeTerms = Words(ExcludeTerms),
            Dropped = (Dropped ?? []).Where(t => !string.IsNullOrEmpty(t)).Distinct().ToList(),
            Checked = (Checked ?? []).Where(t => !string.IsNullOrEmpty(t)).Distinct().ToList(),
            YearFrom = Year(YearFrom),
            YearTo = Year(YearTo),
            MinPlayers = MinPlayers is >= 2 and <= 16 ? MinPlayers : null,
            MinRating = MinRating is >= 1 and <= 100 ? MinRating : null,
            Played = Played is "played" or "not_played" ? Played : "any",
        };
    }

    /// <summary>The rules in words, for the list's header.</summary>
    public IReadOnlyList<string> Describe(Func<string, string> platformName)
    {
        var lines = new List<string>();
        if (Platforms.Count > 0)
            lines.Add("On " + string.Join(", ", Platforms.Select(platformName)));
        if (ExcludePlatforms.Count > 0)
            lines.Add("Not on " + string.Join(", ", ExcludePlatforms.Select(platformName)));
        foreach (var g in Groups)
        {
            var where = g.Field switch { RuleField.Genre => "Genre", RuleField.Title => "Title", _ => "Mentions" };
            var strong = string.Join(" or ", g.Terms);
            var weak = g.WeakTerms.Count == 0 ? "" : $"two of {string.Join(", ", g.WeakTerms)} (one is enough in the genre or series)";
            lines.Add($"{where}: {strong}{(strong.Length > 0 && weak.Length > 0 ? ", or " : "")}{weak}");
        }
        if (ExcludeTerms.Count > 0)
            lines.Add("Without: " + string.Join(", ", ExcludeTerms));
        if (YearFrom is { } from && YearTo is { } to)
            lines.Add($"From {from} to {to}");
        else if (YearFrom is { } f)
            lines.Add($"From {f} on");
        else if (YearTo is { } t)
            lines.Add($"Up to {t}");
        if (MinPlayers is { } p)
            lines.Add($"{p} or more players");
        if (MinRating is { } rating)
            lines.Add($"Rated {rating}% or more");
        if (FavouritesOnly)
            lines.Add("Favourites only");
        if (Dropped.Count > 0)
            lines.Add($"Taken out by the AI check: {string.Join(", ", Dropped.Order().Take(8))}{(Dropped.Count > 8 ? $" and {Dropped.Count - 8:N0} more" : "")}");
        if (Played == "played")
            lines.Add("Games you've played");
        else if (Played == "not_played")
            lines.Add("Games you haven't played");
        return lines;
    }
}
