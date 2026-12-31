using System.Globalization;
using System.Text;
using System.Text.Json;
using Mania.Common.Ai;
using RetroMania.Core.Ai;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Lists;

/// <summary>A saved journey: a guided tour through games in the library.</summary>
public sealed class JourneyRecord
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Intro { get; set; } = "";

    /// <summary>What the user asked for, in their words.</summary>
    public string Prompt { get; set; } = "";
    public string CreatedAt { get; set; } = "";
}

/// <summary>One stop on a journey: a game, and a line on why it is on the tour.</summary>
public sealed record JourneyStop(GameRecord Game, string Note)
{
    /// <summary>A stop is visited once its game has been played at all.</summary>
    public bool Visited => Game.PlayCount > 0 || Game.PlaySeconds > 0;
}

/// <summary>A journey as planned, before it is saved.</summary>
public sealed record JourneyDraft(string Name, string Intro, IReadOnlyList<JourneyStop> Stops);

/// <summary>
/// Journeys: guided tours through the user's own games. The AI is asked twice. First it turns the request into
/// search rules, which Retro Mania runs against the library; then it is shown the games found and picks, orders
/// and annotates the stops by number. So every stop is a game the user has.
/// </summary>
public static class JourneyPlanner
{
    public const int Candidates = 40, MostStops = 10, FewestStops = 3;

    public static string Schema { get; } = """
        {"type":"object","additionalProperties":false,"required":["name","intro","stops"],"properties":{
          "name":{"type":"string"},
          "intro":{"type":"string"},
          "stops":{"type":"array","items":{"type":"object","additionalProperties":false,"required":["game","note"],"properties":{
            "game":{"type":"integer"},
            "note":{"type":"string"}}}}}}
        """;

    public const string System = """
        You plan a "journey": a guided tour through games the user owns, for a retro games library.
        You are given what the user wants and a numbered list of games from their library. Answer with JSON only:
        - name: a short name for the journey, five words at most, with no quotation marks.
        - intro: one or two sentences that say what the journey is about.
        - stops: between 5 and 10 games from the list, fewer only when the list is shorter, in the order to play them
          so the tour tells a story: usually oldest first, or simplest first. Each stop has "game", the game's number
          in the list, and "note", one sentence on why it is on the tour and what to look out for.
        Use only numbers from the list, each at most once. Prefer well-known and well-regarded games, and avoid two
        versions of the same game. Keep notes to what you are sure of; never invent release dates or people.
        """;

    /// <summary>The numbered list of games the AI chooses from.</summary>
    public static string ListFor(string prompt, IReadOnlyList<GameRecord> games)
    {
        var text = new StringBuilder("The user wants: ").AppendLine(prompt).AppendLine().AppendLine("Games in their library:");
        for (var i = 0; i < games.Count; i++)
        {
            var g = games[i];
            var facts = new[] { PlatformCatalog.Find(g.PlatformId)?.Name ?? g.PlatformId, g.Year?.ToString(CultureInfo.InvariantCulture), g.Genre }
                .Where(f => !string.IsNullOrWhiteSpace(f));
            text.Append(i + 1).Append(". ").Append(g.Title).Append(" (").AppendJoin(", ", facts).AppendLine(")");
        }
        return text.ToString();
    }

    /// <summary>
    /// Reads the AI's choice of stops. Numbers not in the list and repeats are dropped. When too few stops are
    /// left, the journey falls back to the games found, oldest first, without notes.
    /// </summary>
    public static JourneyDraft Parse(string? json, string prompt, IReadOnlyList<GameRecord> games)
    {
        var name = "";
        var intro = "";
        var stops = new List<JourneyStop>();
        try
        {
            using var doc = JsonDocument.Parse(json ?? "");
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                name = Text(root, "name");
                intro = Text(root, "intro");
                if (root.TryGetProperty("stops", out var list) && list.ValueKind == JsonValueKind.Array)
                {
                    var seen = new HashSet<int>();
                    foreach (var stop in list.EnumerateArray())
                    {
                        if (stop.ValueKind != JsonValueKind.Object || !stop.TryGetProperty("game", out var n) || !n.TryGetInt32(out var number))
                            continue;
                        if (number < 1 || number > games.Count || !seen.Add(number) || stops.Count >= MostStops)
                            continue;
                        stops.Add(new JourneyStop(games[number - 1], Text(stop, "note")));
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Unreadable: the fallback below still gives a journey.
        }
        if (stops.Count < Math.Min(FewestStops, games.Count))
        {
            stops = games.OrderBy(g => g.Year ?? int.MaxValue).ThenBy(g => g.SortTitle, StringComparer.Ordinal)
                .Take(8).Select(g => new JourneyStop(g, "")).ToList();
        }
        name = name.Trim().Trim('"', '“', '”');
        if (name.Length == 0)
            name = prompt.Length > 40 ? prompt[..40].TrimEnd() + "…" : prompt;
        return new JourneyDraft(name.Length > 60 ? name[..60] : name, intro.Trim(), stops);
    }

    private static string Text(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// <summary>Plans a journey for a request. Throws <see cref="ListWriterException"/> when the library has too few games for it.</summary>
    public static async Task<JourneyDraft> PlanAsync(IAiJson ai, LibraryDatabase db, string prompt, ListContext context,
        IProgress<string>? progress, CancellationToken ct)
    {
        progress?.Report("Finding games in your library for the journey…");
        var rules = await ai.AskAsync(LibraryAsk.System(context), prompt, "library_question", LibraryAsk.Schema, ct);
        var plan = LibraryAsk.Parse(rules, context, prompt);
        // A wide, well-regarded pick to choose from, whatever order or number the question step asked for.
        plan = plan with
        {
            Limit = Candidates,
            CountOnly = false,
            Sort = plan.Sort is "oldest" or "newest" or "random" ? plan.Sort : "best_rated",
            Rules = plan.Rules with { Played = "any" },
        };
        var games = LibraryAsk.Answer(db, plan).Games;
        if (games.Count < FewestStops)
            throw new ListWriterException("Your library doesn't have enough games for that journey. Try a wider idea.");
        progress?.Report($"Choosing the stops from {games.Count} games…");
        var json = await ai.AskAsync(System, ListFor(prompt, games), "journey", Schema, ct);
        return Parse(json, prompt, games);
    }
}
