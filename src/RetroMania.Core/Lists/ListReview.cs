using System.Globalization;
using System.Text;
using System.Text.Json;
using Mania.Common.Ai;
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

    public static string System(string prompt) => $"""
        You are checking a list of games in a person's retro game library. They asked for this list:

        "{prompt}"

        Keyword rules found the games below. Each line is a number, the game's title, its machine and year, its
        genres, and the start of its description. Some were found for the wrong reason: a word in the description
        that has another meaning here, or that is said only in passing.

        Reply with "remove": the games that clearly do not belong in a list of what was asked for. For each, give
        its number and, in "really_about", a few words on what the game is really about; if those words fit what
        was asked for, the game belongs and must not be removed.

        Most of the games do belong. Keep a game whose title, genres or description show the subject asked for,
        even when the game is also something else (a pinball table, a card game or a comedy with that theme still
        has the theme). Keep a game that partly fits, and a game with too little written about it to tell. Remove
        a game only when you can say what it is about and that is plainly something else. Use what you know of a
        well-known game as well as what is written. If every game belongs, reply with an empty list.
        """;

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
    public static async Task<ListReviewResult> RunAsync(IAiJson ai, LibraryDatabase db, string prompt, GameListRules rules,
        IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        var all = NotLookedAt(db, rules);
        var games = all.Take(MostGames).ToList();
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
                var json = await ai.AskAsync(System(prompt), user, "list_check", Schema, ct).ConfigureAwait(false);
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
            : left > 0 ? $"This list is very long: its first {MostGames:N0} games were checked. Check games again to carry on."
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
