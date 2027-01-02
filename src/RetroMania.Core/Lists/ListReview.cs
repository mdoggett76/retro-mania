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
public static partial class ListReview
{
    /// <summary>The most games looked at in one check: a longer list has its first ones checked and the rest left.</summary>
    public const int MostGames = 1500;

    // Few enough that a model's answer, a line for each game, is not cut short.
    private const int PerQuestion = 20;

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
                  "really_about": { "type": "string" },
                  "fits_request": { "type": "boolean", "description": "true when what the game is really about is what was asked for" }
                },
                "required": ["number", "really_about", "fits_request"]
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
        // The rules' own words, the surest first: where one stands in a description is where the game's subject is said.
        var words = rules.Groups.SelectMany(g => g.Terms).Concat(rules.Groups.SelectMany(g => g.WeakTerms))
            .Where(t => t.Length > 2).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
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
                    line.Append(": ").Append(Excerpt(text, words));
                return (g.Title, line.ToString());
            })
            .ToList();
    }

    /// <summary>
    /// What the AI reads of a description: its start, and, when the word that found the game comes later than
    /// that, the passage around the word too. (Desert Strike's description opens with its story and only says
    /// that you fly an Apache further down.)
    /// </summary>
    public static string Excerpt(string text, IReadOnlyList<string> words)
    {
        const int start = 240, around = 110;
        if (text.Length <= start)
            return text;
        var head = text[..start];
        var at = words
            .Select(w => (Word: w, At: WordAt(text, w)))
            .Where(x => x.At >= 0)
            .Select(x => x.At)
            .DefaultIfEmpty(-1)
            .First();
        if (at < start)
            return head + "…";
        var from = Math.Max(start, at - around);
        var to = Math.Min(text.Length, at + around);
        return head + "… " + (from > start ? "…" : "") + text[from..to] + (to < text.Length ? "…" : "");
    }

    /// <summary>Where a word begins in a text as a word of its own (or the start of one), or -1.</summary>
    private static int WordAt(string text, string word)
    {
        for (var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
            if (at == 0 || !char.IsLetterOrDigit(text[at - 1]))
                return at;
        return -1;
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

        var looked = new List<string>();
        var out_ = new List<string>();
        AiChatException? failed = null;
        var done = 0;
        progress?.Report((0, games.Count));
        using var gate = new SemaphoreSlim(3);
        // A part whose answer was cut short has its remaining games asked about again, in the next round.
        var waiting = games;
        for (var round = 0; round < 6 && waiting.Count > 0; round++)
        {
            var again = new List<(string Title, string Line)>();
            await Task.WhenAll(waiting.Chunk(PerQuestion).Select(async part =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                var covered = 0;
                try
                {
                    // An entry for every game, not only the ones to take out: a model asked only for those skips games it hasn't weighed.
                    var user = string.Join('\n', part.Select((g, i) => $"{i + 1}. {g.Line}"))
                        + $"\n\nGo through all {part.Length} games in order and write an entry for each one, in a few words: "
                        + "fits_request is true for a game that belongs in the list and false for one that does not.";
                    var json = await ai.AskAsync(system, user, "list_check", Schema, ct).ConfigureAwait(false);
                    (var remove, covered) = Read(json, part.Length);
                    lock (looked)
                    {
                        looked.AddRange(part.Take(covered).Select(g => g.Title));
                        out_.AddRange(remove.Select(i => part[i].Title));
                        // An answer that covered none of its games is not asked again: it would only come back the same.
                        if (covered > 0)
                            again.AddRange(part.Skip(covered));
                    }
                }
                catch (AiChatException e)
                {
                    failed = e;
                }
                finally
                {
                    gate.Release();
                    progress?.Report((Interlocked.Add(ref done, covered), games.Count));
                }
            })).ConfigureAwait(false);
            waiting = again;
        }

        if (looked.Count == 0 && failed is not null)
            throw failed;
        var result = rules with
        {
            Checked = [.. rules.Checked, .. looked],
            Dropped = [.. rules.Dropped, .. out_],
        };
        var left = all.Count - looked.Count;
        var problem = failed is not null ? failed.Message
            : all.Count > most ? $"This list is very long: its first {most:N0} games were checked. Check games again to carry on."
            : left > 0 ? $"The AI's answer couldn't be read for {left:N0} of the games. Check games again to look at those."
            : null;
        return new ListReviewResult(result, looked.Count, out_.Count, left, problem);
    }

    /// <summary>The places in the question of the games to take out. An answer that makes no sense takes out nothing.</summary>
    public static IReadOnlyList<int> Parse(string json, int count) => Read(json, count).Remove;

    /// <summary>
    /// The games to take out, and how many of the question's games the answer got through. A whole answer got
    /// through them all. One cut short (a model stops at its limit of words) is read as far as its last whole
    /// entry, and got through the games up to that one; one with nothing readable got through none.
    /// </summary>
    public static (IReadOnlyList<int> Remove, int Covered) Read(string json, int count)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return (Places(doc.RootElement, count), count);
        }
        catch (JsonException)
        {
            // The whole entries of an answer that stops part way through.
            var entries = WholeEntry().Matches(json).Select(m => m.Value).ToList();
            try
            {
                using var doc = JsonDocument.Parse("{\"remove\":[" + string.Join(',', entries) + "]}");
                var last = doc.RootElement.GetProperty("remove").EnumerateArray()
                    .Select(e => e.TryGetProperty("number", out var n) && n.TryGetInt32(out var i) ? i : 0).DefaultIfEmpty(0).Max();
                var covered = Math.Clamp(last, 0, count);
                return (Places(doc.RootElement, covered), covered);
            }
            catch (JsonException)
            {
                return ([], 0);
            }
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\{[^{}]*\}")]
    private static partial System.Text.RegularExpressions.Regex WholeEntry();

    private static IReadOnlyList<int> Places(JsonElement root, int count)
    {
        {
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("remove", out var remove) || remove.ValueKind != JsonValueKind.Array)
                return [];
            // Each is a number with what the game is about and whether that fits; a bare number is read too.
            static int? Number(JsonElement e) =>
                e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var n) ? n
                : e.ValueKind == JsonValueKind.Object && e.TryGetProperty("number", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var m) ? m
                : null;
            static bool? Fits(JsonElement e) =>
                e.ValueKind == JsonValueKind.Object && e.TryGetProperty("fits_request", out var f) && f.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? f.GetBoolean() : null;
            // A small model often writes a line for every game, the ones that belong too: those it marks as fitting stay.
            var entries = remove.EnumerateArray().Where(e => Fits(e) != true).ToList();
            var places = entries.Select(Number).OfType<int>()
                .Select(n => n - 1).Where(i => i >= 0 && i < count).Distinct().ToList();
            // An AI that would take out nearly everything without saying of each that it doesn't fit has misread the
            // question. When it says so of each, it is believed: rules with loose words can find mostly wrong games.
            var judged = entries.All(e => Fits(e) == false);
            return !judged && places.Count > count * 0.9 && count >= 10 ? [] : places;
        }
    }
}
