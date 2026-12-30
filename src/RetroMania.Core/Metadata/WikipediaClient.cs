using System.Text.Json;
using System.Text.RegularExpressions;

namespace RetroMania.Core.Metadata;

/// <summary>
/// The sources that stand in when the games databases have nothing. What they give is kept apart by its
/// source, and a later find from the games databases replaces it.
/// </summary>
public static class FallbackSources
{
    public const string Wikipedia = WikipediaClient.SourceName;

    /// <summary>A description the AI tidied from found text, or a cover it made.</summary>
    public const string Ai = RetroMania.Core.Ai.OpenAiAssist.SourceName;

    /// <summary>A picture the game's own file carries (a PS Vita game's icon and background): used when nothing better is found.</summary>
    public const string GameFile = "Game file";

    public static bool Is(string? source) => source is Wikipedia or Ai;
}

/// <summary>
/// Looks a game up on Wikipedia when the games databases don't know it: the opening of its article as the
/// description, and the article's picture (usually the box or a screenshot) as the cover.
/// </summary>
public sealed partial class WikipediaClient(HttpClient http)
{
    public const string SourceName = "Wikipedia";

    private readonly RateGate _gate = new(2, TimeSpan.FromMilliseconds(300));

    [GeneratedRegex(@"\b(19[6-9]\d|20[0-3]\d)\b")]
    private static partial Regex YearIn();

    [GeneratedRegex(@"\bgames?\b", RegexOptions.IgnoreCase)]
    private static partial Regex GameWord();

    /// <summary>Null when Wikipedia has no article that is plainly about this game.</summary>
    public async Task<FoundInfo?> LookUpAsync(LookupRequest request, CancellationToken ct)
    {
        var title = request.Game.Title;
        var wanted = TitleMatch.Key(title, numerals: true);
        if (wanted.Length < 3)
            return null;
        var search = "https://en.wikipedia.org/w/api.php?action=query&format=json&list=search&srlimit=8&srsearch="
            + Uri.EscapeDataString(title + " video game");
        var pages = new List<string>();
        using (var found = JsonDocument.Parse(await GetAsync(search, ct).ConfigureAwait(false) ?? "{}"))
        {
            if (found.RootElement.TryGetProperty("query", out var query) && query.TryGetProperty("search", out var hits)
                && hits.ValueKind == JsonValueKind.Array)
                foreach (var hit in hits.EnumerateArray())
                    if (hit.TryGetProperty("title", out var t) && t.GetString() is { } name && TitleMatch.Key(name, numerals: true) == wanted)
                        pages.Add(name);
        }
        // "Turrican (video game)" before plain "Turrican", which may be about something else.
        foreach (var page in pages.OrderByDescending(p => p.Contains("game", StringComparison.OrdinalIgnoreCase)).Take(3))
        {
            var address = "https://en.wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(page.Replace(' ', '_'));
            if (await GetAsync(address, ct).ConfigureAwait(false) is not { } json)
                continue;
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (Text(root, "type") != "standard" || Text(root, "extract") is not { Length: > 40 } extract)
                continue;
            var kind = Text(root, "description") ?? "";
            // The article must be about a game: "Akira" alone is a film.
            if (!GameWord().IsMatch(kind) && !GameWord().IsMatch(extract))
                continue;
            var info = new FoundInfo { Description = extract.Trim() };
            if (YearIn().Match(kind) is { Success: true } year)
                info.Year = int.Parse(year.Value, System.Globalization.CultureInfo.InvariantCulture);
            var picture = (root.TryGetProperty("originalimage", out var original) ? Text(original, "source") : null)
                ?? (root.TryGetProperty("thumbnail", out var thumb) ? Text(thumb, "source") : null);
            if (picture is not null && picture.StartsWith("https://upload.wikimedia.org/", StringComparison.Ordinal)
                && !picture.Contains(".svg", StringComparison.OrdinalIgnoreCase))
                info.Media.Add(new MediaCandidate(Data.MediaType.BoxFront, picture, SourceName));
            return info;
        }
        return null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private Task<string?> GetAsync(string address, CancellationToken ct) => _gate.RunAsync(async token =>
    {
        using var response = await http.GetAsync(address, token).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return (string?)await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
    }, ct);
}
