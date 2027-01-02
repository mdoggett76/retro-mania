using System.Globalization;
using System.Text.Json;
using Mania.Common.Ai.Skills;
using RetroMania.Core.Ai;
using JsonN = System.Text.Json.Nodes;

namespace RetroMania.Core.Lists;

/// <summary>A machine or store the AI may name, as the library knows it.</summary>
public sealed record ListPlatform(string Id, string Name, string Maker, int Games);

/// <summary>What the AI is told about the library: the machines in it and the genres its games use.</summary>
public sealed record ListContext(IReadOnlyList<ListPlatform> Platforms, IReadOnlyList<string> Genres)
{
    /// <summary>The Library Assistant skill to go by, when it is not the one in use.</summary>
    public AiSkill? Skill { get; init; }

    /// <summary>What the AI is told for one piece of work.</summary>
    internal string Prompt(IReadOnlyCollection<string> now, DateOnly? today = null) => (Skill ?? Skills.Now(SkillLibrary.LibraryAssistant)).Prompt(new Dictionary<string, string>
    {
        ["today"] = today?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
        ["machines"] = string.Join('\n', Platforms.Select(p => $"- {p.Id}: {p.Name}, {p.Maker}")),
        ["genres"] = string.Join(", ", Genres),
    }, now);
}

/// <summary>Writes an intelligent list's rules from a prompt.</summary>
public interface IListWriter
{
    string Name { get; }

    Task<GameListRules> WriteAsync(string prompt, ListContext context, CancellationToken ct);
}

/// <summary>Why the AI couldn't write a list: not set up, not running, or a reply that made no sense.</summary>
public sealed class ListWriterException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The instructions, from the Library Assistant skill, and the JSON schema every AI is given, so all of them answer the same way.</summary>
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

    public static string System(ListContext context) => context.Prompt(["work-list", "rules"]);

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
