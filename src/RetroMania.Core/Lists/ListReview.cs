using System.Globalization;
using System.Text;
using System.Text.Json;
using Mania.Common.Ai;
using Mania.Common.Ai.Skills;
using RetroMania.Core.Ai;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Lists;

/// <summary>What a check of a list's games came to.</summary>
/// <param name="Rules">The rules, with the games taken out and the games looked at added to them.</param>
/// <param name="Looked">How many games were looked at this time.</param>
/// <param name="TakenOut">How many of those were taken out.</param>
/// <param name="Left">How many are still not looked at: a part of the check failed, or the list is very long.</param>
/// <param name="Problem">Why some were left, in words for the user; null when none were.</param>
public sealed record ListReviewResult(GameListRules Rules, int Looked, int TakenOut, int Left, string? Problem);

/// <summary>
/// The AI's look over a list's games. Rules made of words let a few games in for the wrong reason ("Western
/// Frontier" in a science-fiction game's description, for a Wild West list). Here the AI reads each game's name
/// and the start of its description once and names the ones that don't belong; those are kept in the rules, so the
/// list stays free of them with no AI needed again. Games added to the library later are not looked at until the
/// check is run again, which then reads only those.
/// </summary>
public static class ListReview
{
    /// <summary>The most games looked at in one check: a longer list has its first ones checked and the rest left.</summary>
    public const int MostGames = 1500;

    private const int PerQuestion = 40;

    public const string Schema = """
        {
          "type": "object",
          "additionalProperties": false,
          "properties": {
            "remove": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "properties": {
                  "number": { "type": "integer" },
                  "really_about": { "type": "string" }
                },
                "required": ["number", "really_about"]
              }
            }
          },
          "required": ["remove"]
        }
        """;

    /// <param name="skill">The Library Assistant skill to go by, when it is not the one in use.</param>
    public static string System(string prompt, AiSkill? skill = null) =>
        (skill ?? Skills.Now(SkillLibrary.LibraryAssistant)).Prompt(new Dictionary<string, string> { ["request"] = prompt }, ["work-check"]);

    /// <summary>The list's games not yet looked at, one line each, a game on several machines only once.</summary>
    public static IReadOnlyList<(string Title, string Line)> NotLookedAt(LibraryDatabase db, GameListRules rules)
    {
        var seen = rules.Checked.ToHashSet(StringComparer.Ordinal);
        return db.QueryGames(new GameQuery(Rules: rules, Limit: 200_000))
            .Where(g => !seen.Contains(g.Title))
            .GroupBy(g => g.Title, StringComparer.Ordinal)
            .Select(versions =>
            {
                // The version with the most written about it says most about the game.
                var g = versions.OrderByDescending(v => v.Description?.Length ?? 0).First();
                var line = new StringBuilder(g.Title);
                line.Append(CultureInfo.InvariantCulture, $" ({PlatformCatalog.Find(g.PlatformId)?.Name ?? g.PlatformId}{(g.Year is { } y ? ", " + y : "")})");
                if (!string.IsNullOrWhiteSpace(g.Genre))
                    line.Append(CultureInfo.InvariantCulture, $" [{g.Genre}]");
                var text = string.Join(' ', (g.Description ?? "").Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries));
                if (text.Length > 0)
                    line.Append(": ").Append(text.Length > 240 ? text[..240] + "…" : text);
                return (g.Title, line.ToString());
            })
            .ToList();
    }

    /// <summary>
    /// Has the AI look at the list's games that it hasn't looked at before, and returns the rules with what it found.
    /// A part that fails leaves its games for next time; when every part fails, the reason is thrown.
    /// </summary>
    /// <param name="skill">The skill to go by, when it is not the one in use.</param>
    /// <param name="most">The most games to look at.</param>
    public static async Task<ListReviewResult> RunAsync(IAiJson ai, LibraryDatabase db, string prompt, GameListRules rules,
        IProgress<(int Done, int Total)>? progress, CancellationToken ct, AiSkill? skill = null, int most = MostGames)
    {
        var all = NotLookedAt(db, rules);
        var games = all.Take(most).ToList();
        var system = System(prompt, skill);
        if (games.Count == 0)
            return new ListReviewResult(rules, 0, 0, 0, null);

        var parts = games.Chunk(PerQuestion).ToList();
        var looked = new List<string>();
        var out_ = new List<string>();
        AiChatException? failed = null;
        var done = 0;
        progress?.Report((0, games.Count));
        using var gate = new SemaphoreSlim(3);
        await Task.WhenAll(parts.Select(async part =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var user = string.Join('\n', part.Select((g, i) => $"{i + 1}. {g.Line}"));
                var json = await ai.AskAsync(system, user, "list_check", Schema, ct).ConfigureAwait(false);
                var remove = Parse(json, part.Length);
                lock (looked)
                {
                    looked.AddRange(part.Select(g => g.Title));
                    out_.AddRange(remove.Select(i => part[i].Title));
                }
            }
            catch (AiChatException e)
            {
                failed = e;
            }
            finally
            {
                gate.Release();
                progress?.Report((Interlocked.Add(ref done, part.Length), games.Count));
            }
        })).ConfigureAwait(false);

        if (looked.Count == 0 && failed is not null)
            throw failed;
        var result = rules with
        {
            Checked = [.. rules.Checked, .. looked],
            Dropped = [.. rules.Dropped, .. out_],
        };
        var left = all.Count - looked.Count;
        var problem = failed is not null ? failed.Message
            : left > 0 ? $"This list is very long: its first {most:N0} games were checked. Check games again to carry on."
            : null;
        return new ListReviewResult(result, looked.Count, out_.Count, left, problem);
    }

    /// <summary>The places in the question of the games to take out. An answer that makes no sense takes out nothing.</summary>
    public static IReadOnlyList<int> Parse(string json, int count)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("remove", out var remove) || remove.ValueKind != JsonValueKind.Array)
                return [];
            // Each is a number with what the game is about; a bare number is read too.
            static int? Number(JsonElement e) =>
                e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var n) ? n
                : e.ValueKind == JsonValueKind.Object && e.TryGetProperty("number", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var m) ? m
                : null;
            var places = remove.EnumerateArray().Select(Number).OfType<int>()
                .Select(n => n - 1).Where(i => i >= 0 && i < count).Distinct().ToList();
            // An AI that would take out nearly everything has misread the question: the rules found these games for a reason.
            return places.Count > count * 0.9 && count >= 10 ? [] : places;
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
