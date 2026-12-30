using System.Text;
using System.Text.Json;
using JsonN = System.Text.Json.Nodes;

namespace RetroMania.Core.Lists;

/// <summary>A machine or store the AI may name, as the library knows it.</summary>
public sealed record ListPlatform(string Id, string Name, string Maker, int Games);

/// <summary>What the AI is told about the library: the machines in it and the genres its games use.</summary>
public sealed record ListContext(IReadOnlyList<ListPlatform> Platforms, IReadOnlyList<string> Genres);

/// <summary>Writes an intelligent list's rules from a prompt.</summary>
public interface IListWriter
{
    string Name { get; }

    Task<GameListRules> WriteAsync(string prompt, ListContext context, CancellationToken ct);
}

/// <summary>Why the AI couldn't write a list: not set up, not running, or a reply that made no sense.</summary>
public sealed class ListWriterException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The instructions and the JSON schema every AI is given, so all of them answer the same way.</summary>
public static class ListPrompt
{
    public const string Schema = """
        {
          "type": "object",
          "additionalProperties": false,
          "properties": {
            "name": { "type": "string" },
            "summary": { "type": "string" },
            "platforms": { "type": "array", "items": { "type": "string" } },
            "exclude_platforms": { "type": "array", "items": { "type": "string" } },
            "groups": {
              "type": "array",
              "maxItems": 3,
              "items": {
                "type": "object",
                "additionalProperties": false,
                "properties": {
                  "field": { "type": "string", "enum": ["genre", "title", "text"] },
                  "terms": { "type": "array", "maxItems": 14, "items": { "type": "string" } },
                  "weak_terms": { "type": "array", "maxItems": 8, "items": { "type": "string" } }
                },
                "required": ["field", "terms", "weak_terms"]
              }
            },
            "exclude_terms": { "type": "array", "items": { "type": "string" } },
            "year_from": { "type": ["integer", "null"] },
            "year_to": { "type": ["integer", "null"] },
            "min_players": { "type": ["integer", "null"] },
            "min_rating": { "type": ["integer", "null"] },
            "favourites_only": { "type": "boolean" },
            "played": { "type": "string", "enum": ["any", "played", "not_played"] }
          },
          "required": ["name", "summary", "platforms", "exclude_platforms", "groups", "exclude_terms",
                       "year_from", "year_to", "min_players", "min_rating", "favourites_only", "played"]
        }
        """;

    public static JsonElement SchemaElement { get; } = JsonDocument.Parse(Schema).RootElement.Clone();

    /// <summary>
    /// The schema as Claude's structured output accepts it: without array length limits ("maxItems"),
    /// which Claude refuses. Ollama keeps them, as they stop small models running on.
    /// </summary>
    public static Dictionary<string, JsonElement> ClaudeSchema()
    {
        var node = JsonN.JsonNode.Parse(Schema)!;
        void Strip(JsonN.JsonNode? n)
        {
            if (n is JsonN.JsonObject o)
            {
                o.Remove("maxItems");
                foreach (var child in o.Select(p => p.Value).ToList())
                    Strip(child);
            }
            else if (n is JsonN.JsonArray a)
            {
                foreach (var child in a)
                    Strip(child);
            }
        }
        Strip(node);
        using var doc = JsonDocument.Parse(node.ToJsonString());
        return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    public static string System(ListContext context)
    {
        var sb = new StringBuilder();
        sb.AppendLine("""
            You turn a request for a list of video games into search rules for a retro game library.
            The rules are checked against each game's title, series, genres and description (plain English, usually a short paragraph).
            Reply with JSON only, matching the schema.

            How the rules work:
            - platforms: machine ids to keep. Leave it EMPTY unless the request names machines, makers or kinds of machine
              (such as "handhelds"); empty means every machine. exclude_platforms: machine ids to leave out.
              Use only ids from the list below. "Sega Genesis" is the Mega Drive; a maker such as "Nintendo" means all of that maker's machines listed.
            - groups: every group must match; within a group any one term is enough. Use as FEW groups as possible:
              one group for each separate idea in the request, and none for ideas that other rules already cover
              (years, decades, player counts, machines, makers, played or favourites). Never write the same idea twice,
              for example once as a genre group and again as a text group: put it in one "text" group instead.
              A plain genre request ("puzzle games") is one group. A series or character ("Mario games") is one "title" group. Terms match whole words and their
              plural, -er and -ing forms, so "shoot" also finds "shooter" and "shooting", but "car" doesn't find "carrier". Write terms in lower case, one or two words each.
              field "genre" looks only at genres; "title" at title and series; "text" at title, series, genres and description.
              Give each idea its own group, with plenty of synonyms and the words a description would use.
              Example: "racing games where you shoot people" ->
              [{"field":"text","terms":["racing","racer","driving","car","kart","road","rally","vehicle"],"weak_terms":[]},
               {"field":"text","terms":["shoot","gun","weapon","combat","missile","guns","machine gun","armed","battle"],"weak_terms":[]}]
            - weak_terms: in a "text" group about a theme or setting, put here every word that fits the subject but is
              also common in descriptions of unrelated games, and keep "terms" for words that could hardly mean anything
              else. A weak term counts on its own only in a game's series or genres; in a title or description two
              different weak terms are needed. Example: "wild west games" ->
              [{"field":"text","terms":["wild west","old west","cowboy","gunslinger","gunfighter","saloon","stagecoach","bounty hunter"],
                "weak_terms":["western","frontier","outlaw","sheriff","bandit","ranch","revolver","desperado"]}]
              ("western" alone would bring in every game set in Western Europe, and "sheriff" every Robin Hood game.)
              Leave weak_terms empty for genre and title groups, and when no term is ambiguous.
            - exclude_terms: words that rule a game out anywhere in its text. Use sparingly.
            - year_from / year_to: release years, or null. min_players: at least this many players, or null.
            - min_rating: the lowest review score to keep, out of 100, or null. Requests for quality ("high rated", "best",
              "top", "acclaimed", "classics", "great") mean min_rating 80; "well rated" or "good" means 70. NEVER write a group
              for quality or acclaim: descriptions don't say how well a game was reviewed, so such a group finds nothing.
            - Write no group for a quality a description rarely states in so many words, such as "fast-paced", "fun",
              "addictive" or "hard". Leave it out and let the genre, the machines and the rating do the work.
            - favourites_only and played: leave false and "any" unless the request plainly mentions favourites or what
              the user has or hasn't played.
            - "90s" means year_from 1990 and year_to 1999. "two player" means min_players 2.
            - Console generations are machines, not years: "8-bit" means nes, mastersystem, gb, gbc, gamegear, atari7800,
              c64, zxspectrum, msx, amstradcpc; "16-bit" means snes, megadrive, pce, segacd, neogeo, amiga, atarist;
              "32-bit" or "64-bit" means psx, saturn, n64, 32x, jaguar, 3do. Put them in platforms and set no years.
            - name: a short title for the list, 2 to 5 words. summary: one sentence saying what the list holds.
            Prefer genre groups when a genre from the list below fits; use "text" when the idea is about content, setting or story.
            """);
        sb.AppendLine();
        sb.AppendLine("Machines in the library (id: name, maker):");
        foreach (var p in context.Platforms)
            sb.AppendLine($"- {p.Id}: {p.Name}, {p.Maker}");
        sb.AppendLine();
        sb.AppendLine("Genres used in the library: " + string.Join(", ", context.Genres));
        return sb.ToString();
    }

    internal static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["genesis"] = "megadrive",
        ["sega genesis"] = "megadrive",
        ["mega drive"] = "megadrive",
        ["sega mega drive"] = "megadrive",
        ["super nintendo"] = "snes",
        ["super nes"] = "snes",
        ["nintendo entertainment system"] = "nes",
        ["famicom"] = "nes",
        ["playstation 1"] = "psx",
        ["ps1"] = "psx",
        ["sega cd"] = "segacd",
        ["mega cd"] = "segacd",
        ["turbografx"] = "pce",
        ["turbografx-16"] = "pce",
        ["pc engine"] = "pce",
        ["pc engine cd"] = "pcecd",
        ["ps3"] = "ps3",
        ["vita"] = "psvita",
        ["ps vita"] = "psvita",
        ["original xbox"] = "xboxog",
        ["x360"] = "xbox360",
        ["xbox360"] = "xbox360",
        ["wiiu"] = "wiiu",
        ["nintendo 3ds"] = "3ds",
        ["turbografx-cd"] = "pcecd",
        ["turbografx cd"] = "pcecd",
        ["psp"] = "psp",
        ["spectrum"] = "zxspectrum",
        ["speccy"] = "zxspectrum",
        ["sinclair spectrum"] = "zxspectrum",
        ["amstrad"] = "amstradcpc",
        ["cpc"] = "amstradcpc",
        ["coleco"] = "colecovision",
        ["videopac"] = "odyssey2",
        ["odyssey2"] = "odyssey2",
        ["vic 20"] = "vic20",
        ["vic20"] = "vic20",
        ["atari xl"] = "atari800",
        ["atari 800"] = "atari800",
        ["neo geo pocket colour"] = "ngpc",
        ["wonderswan colour"] = "wonderswancolor",
        ["sg1000"] = "sg1000",
        ["amiga 500"] = "amiga",
        ["mame"] = "arcade",
    };

    /// <summary>
    /// Puts the AI's machines in terms of the library's own: names and nicknames become ids, machines the library
    /// doesn't have are dropped, and a machine both kept and left out is left out.
    /// </summary>
    public static GameListRules Fix(GameListRules rules, ListContext context)
    {
        string? Id(string value)
        {
            var v = value.Trim();
            var hit = context.Platforms.FirstOrDefault(p => p.Id.Equals(v, StringComparison.OrdinalIgnoreCase)
                                                          || p.Name.Equals(v, StringComparison.OrdinalIgnoreCase));
            if (hit is null && Aliases.TryGetValue(v, out var alias))
                hit = context.Platforms.FirstOrDefault(p => p.Id == alias);
            return hit?.Id;
        }
        List<string> Ids(IEnumerable<string> values) => values.Select(Id).OfType<string>().Distinct().ToList();
        var exclude = Ids(rules.ExcludePlatforms);
        var keep = Ids(rules.Platforms).Except(exclude).ToList();
        // Keeping every machine but some is the same as leaving those out.
        if (keep.Count > 0 && exclude.Count > 0)
            exclude = [];
        return rules with { Platforms = keep, ExcludePlatforms = exclude };
    }

    /// <summary>Reads the AI's JSON, or explains that it wasn't usable.</summary>
    public static GameListRules Parse(string? json)
    {
        var text = (json ?? "").Trim();
        // Some local models wrap JSON in a code fence even when asked not to.
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var first = text.IndexOf('\n');
            var last = text.LastIndexOf("```", StringComparison.Ordinal);
            if (first > 0 && last > first)
                text = text[(first + 1)..last];
        }
        var rules = GameListRules.FromJson(text)
            ?? throw new ListWriterException("The AI's answer wasn't a list Retro Mania could read. Try wording the request another way.");
        if (rules.Groups.Count == 0 && rules.Platforms.Count == 0 && rules.ExcludePlatforms.Count == 0 && rules.YearFrom is null
            && rules.YearTo is null && rules.MinPlayers is null && !rules.FavouritesOnly && rules.Played == "any")
            throw new ListWriterException("The AI couldn't turn that into rules. Try saying more about the games you want.");
        return rules;
    }
}
