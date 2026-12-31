using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Mania.Common.Ai;
using RetroMania.Core.Ai;
using RetroMania.Core.Data;
using RetroMania.Core.Metadata;

namespace RetroMania.Core.Lists;

/// <summary>
/// What the AI makes of a question about the library: the rules that find the games, how to order them, and a
/// sentence to introduce them. The AI never names games; Retro Mania finds them in the library itself, so every
/// game in an answer is one the user owns.
/// </summary>
public sealed record AskPlan(GameListRules Rules, string Reply, string? Like, string? Chipset, string Sort, int Limit, bool CountOnly,
    bool FollowsOn = false)
{
    /// <summary>The question is about trouble with a game, or how one looks or runs: not a question about the library.</summary>
    public bool IsProblem { get; init; }

    /// <summary>The game a problem is about, as the user named it, or null when they named none.</summary>
    public string? ProblemGame { get; init; }

    /// <summary>"Played in December 2026": the first and last day of the time the question is about, or null.</summary>
    public DateOnly? PlayedFrom { get; init; }

    public DateOnly? PlayedTo { get; init; }

    public bool HasPlayPeriod => PlayedFrom is not null || PlayedTo is not null;
}

/// <summary>A question that turned out to be about a problem with a game, with the game's name when one was given.</summary>
public sealed record AskProblem(string? Game);

/// <summary>The answer to a question: what to say, the games found, and how many matched in all.</summary>
public sealed record AskAnswer(string Text, IReadOnlyList<GameRecord> Games, int Total)
{
    /// <summary>This question as the next one is told about it, when it was asked in a conversation.</summary>
    public AskTurn? Turn { get; init; }

    /// <summary>Set when the question was about a problem with a game: no games were looked for.</summary>
    public AskProblem? Problem { get; init; }
}

/// <summary>
/// A question already asked in a conversation: its words, the rules the AI wrote for it and how many games they
/// found. <paramref name="Thread"/> is this question with the ones it followed on from, so "which of those are for
/// the Amiga?" still counts as a question about whatever "those" were.
/// </summary>
public sealed record AskTurn(string Question, string Rules, int Total, string Thread);

public static partial class LibraryAsk
{
    public const int MostShown = 60;

    private static readonly string[] Sorts =
        ["best_rated", "most_played", "least_played", "recently_played", "recently_added", "newest", "oldest", "random", "title"];

    /// <summary>The list rules' schema with the extra things a question can ask for.</summary>
    public static string Schema { get; } = BuildSchema();

    private static string BuildSchema()
    {
        var schema = JsonNode.Parse(ListPrompt.Schema)!.AsObject();
        var props = schema["properties"]!.AsObject();
        props.Remove("name");
        props.Remove("summary");
        props["reply"] = new JsonObject { ["type"] = "string" };
        props["like"] = new JsonObject { ["type"] = new JsonArray("string", "null") };
        props["chipset"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("any", "ocs", "aga") };
        props["sort"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. Sorts.Select(s => (JsonNode)s)]) };
        props["limit"] = new JsonObject { ["type"] = "integer" };
        props["wants"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("games", "count") };
        props["played_from"] = new JsonObject { ["type"] = new JsonArray("string", "null") };
        props["played_to"] = new JsonObject { ["type"] = new JsonArray("string", "null") };
        props["follows_on"] = new JsonObject { ["type"] = "boolean" };
        props["about"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("library", "game_problem") };
        props["problem_game"] = new JsonObject { ["type"] = new JsonArray("string", "null") };
        schema["required"] = new JsonArray([.. props.Select(p => (JsonNode)p.Key)]);
        return schema.ToJsonString();
    }

    public static string System(ListContext context) => System(context, DateOnly.FromDateTime(DateTime.Now));

    public static string System(ListContext context, DateOnly today)
    {
        var sb = new StringBuilder();
        sb.Append("Today is ").Append(today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).AppendLine(".");
        sb.AppendLine("""
            You answer questions about the user's own retro game library. You cannot see the games. You write search
            rules, and the app runs them against the library and shows the games it finds under your reply.
            Reply with JSON only, matching the schema. Never name a game in "reply": the app lists the games.

            Extra fields for questions:
            - reply: one short friendly sentence that introduces the games the rules will find, such as
              "Here are puzzle games you haven't played yet." For a "how many" question write the
              sentence so that a number can follow it, such as "Racing games in your library:".
            - like: when the user wants games like a named game ("something like Turrican"), that game's title,
              otherwise null. Also write groups that describe that kind of game, in case the named game isn't in the library.
            - chipset: "aga" or "ocs" only when the question is about Amiga chipsets (AGA, or OCS/ECS); otherwise "any".
            - sort: how to order the answer. "most_played", "least_played" and "recently_played" for questions about
              the user's own play; "recently_added" for new arrivals; "newest" and "oldest" by release year;
              "random" for "pick me something" or "what should I play"; "best_rated" when nothing else fits.
            - limit: how many games to show, 1 to 60. One game for "pick me a game"; about 12 for an open question.
            - wants: "count" for "how many" questions, otherwise "games".
            - follows_on: true when earlier questions are given and the new one continues the last of them: it says
              "those", "them", "of these", "only the", "and which", "what about", "how many of them", or makes no sense
              alone. Then write complete rules: the rules you wrote for the last question with the change the new
              question asks for, keeping its machines, genres, years and played setting unless the new question
              changes them. false for a new subject, and whenever no earlier questions are given.
            - played: "not_played" when the user asks for games they haven't played, "played" for ones they have.
              Never put words such as "played", "unplayed", "favourite", "best" or "fun" in groups: they are not in
              a game's text. Never name a machine in platforms unless the question names one.
            - played_from, played_to: when the question is about what the user played during a time ("in December
              2026", "this month", "last week", "in 2025", "yesterday"), the first and last day of that time as
              YYYY-MM-DD, worked out from today's date; otherwise null. This is when the user PLAYED, so never
              write it as year_from or year_to, which are the years games were released.
            - about: "game_problem" when the user describes trouble running or playing a game, or wants how a game
              looks, sounds or feels changed: no sound, too fast, slow, stutter, crashes, a black screen, blurry,
              stretched, "change the filter", "make it sharper", "the controls lag". Then leave the rules empty and
              set problem_game. For every other question "library".
            - problem_game: with "game_problem", the game's title when the user names one, otherwise null (as in
              "a game I played recently"). null for "library".
            A question about time, mood or quality ("something quick", "a relaxing game") has no rule for it: choose
            genres that fit, for example arcade, puzzle and sports games for something quick.
            If the question is not about games in the library, set reply to a sentence saying you can only answer
            questions about the games in this library, and leave the rules empty.

            The rules themselves work as follows.
            """);
        sb.AppendLine(ListPrompt.System(context));
        return sb.ToString();
    }

    /// <summary>Reads the AI's JSON. Unusable answers throw <see cref="AiChatException"/>.</summary>
    public static AskPlan Parse(string? json, ListContext context) => Parse(json, context, null);

    private static readonly HashSet<string> PlayWords = new(StringComparer.Ordinal)
    {
        "played", "unplayed", "not played", "not yet played", "never played", "most played", "least played", "recently played",
        "favourite", "favourites", "favorite", "favorites", "recent", "play", "library", "my games",
    };

    private static readonly HashSet<string> MoodWords = new(StringComparer.Ordinal)
    {
        "quick", "short", "easy", "fun", "light", "relaxing", "casual", "simple", "entertaining", "good", "best", "great", "tonight", "enjoyable",
    };

    private static readonly Regex Generations =
        new(@"\b(8|16|32|64)[- ]?bit\b|handheld|console|computer|store|\bpc\b", RegexOptions.IgnoreCase);

    private static readonly Regex Unplayed =
        new(@"(have|has)(n't|n’t| not| never) (yet )?(been )?played|never played|not played|unplayed", RegexOptions.IgnoreCase);

    /// <summary>Whether a question names a machine, a maker or a kind of machine at all.</summary>
    private static readonly string[] Months =
        ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    [GeneratedRegex(@"\b(jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)\b(?:\s+(?:of\s+)?((?:19|20)\d\d))?", RegexOptions.IgnoreCase)]
    private static partial Regex MonthNamed();

    [GeneratedRegex(@"\b(?:in|during|for|of)\s+((?:19|20)\d\d)\b", RegexOptions.IgnoreCase)]
    private static partial Regex YearNamed();

    /// <summary>
    /// The time a question about play names, read from its own words: "in December 2026", "this month", "last
    /// week", "in 2025". A small model often writes such a time as the years games were released, or leaves it out.
    /// </summary>
    public static (DateOnly From, DateOnly To)? PlayPeriod(string question, DateOnly today)
    {
        var q = question.ToLowerInvariant();
        if (!Regex.IsMatch(q, @"\bp\W?lay(ed|ing)?\b|\bplay ?time\b|\bhours\b"))
            return null;
        static (DateOnly, DateOnly) Month(int year, int month) => (new DateOnly(year, month, 1), new DateOnly(year, month, DateTime.DaysInMonth(year, month)));
        if (q.Contains("yesterday", StringComparison.Ordinal))
            return (today.AddDays(-1), today.AddDays(-1));
        if (q.Contains("today", StringComparison.Ordinal))
            return (today, today);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        if (q.Contains("this week", StringComparison.Ordinal))
            return (monday, today);
        if (q.Contains("last week", StringComparison.Ordinal))
            return (monday.AddDays(-7), monday.AddDays(-1));
        if (q.Contains("this month", StringComparison.Ordinal))
            return Month(today.Year, today.Month);
        if (q.Contains("last month", StringComparison.Ordinal))
            return Month(today.AddMonths(-1).Year, today.AddMonths(-1).Month);
        if (q.Contains("this year", StringComparison.Ordinal))
            return (new DateOnly(today.Year, 1, 1), new DateOnly(today.Year, 12, 31));
        if (q.Contains("last year", StringComparison.Ordinal))
            return (new DateOnly(today.Year - 1, 1, 1), new DateOnly(today.Year - 1, 12, 31));
        foreach (Match m in MonthNamed().Matches(q))
        {
            // "May" is also a plain word: it counts as a month only with a year after it.
            if (m.Groups[1].Value == "may" && !m.Groups[2].Success)
                continue;
            var month = Array.FindIndex(Months, name => name.StartsWith(m.Groups[1].Value[..3], StringComparison.Ordinal)) + 1;
            // A month with no year is the last one that has begun.
            var year = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : month <= today.Month ? today.Year : today.Year - 1;
            return Month(year, month);
        }
        if (YearNamed().Match(q) is { Success: true } y)
        {
            var year = int.Parse(y.Groups[1].Value, CultureInfo.InvariantCulture);
            return (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        }
        return null;
    }

    [GeneratedRegex(@"\b(yesterday|today|tonight|week(end)?s?|months?|years?|days?|ago|since|between|before|after|during|christmas|easter|summer|winter|spring|autumn|(19|20)\d\d|jan(uary)?|feb(ruary)?|mar(ch)?|apr(il)?|june?|july?|aug(ust)?|sep(t(ember)?)?|oct(ober)?|nov(ember)?|dec(ember)?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NamesATime();

    /// <summary>"Haven't played", "not played yet", "never play": about what has been played, never words in a game's details.</summary>
    [GeneratedRegex(@"\b(un)?played\b|\b(not|never|haven'?t|didn'?t|yet to|still to)\b.*\bplay|\bplay(ed)?\s+(yet|before)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PlayWording();

    /// <summary>Settles the time a question about play covers, and takes that time back out of the release years.</summary>
    private static AskPlan WithPlayPeriod(AskPlan plan, string about, DateOnly today)
    {
        if (PlayPeriod(about, today) is { } named)
            plan = plan with { PlayedFrom = named.From, PlayedTo = named.To };
        // A time the question never named: asked "what did I last play", a small model is apt to answer "today",
        // which finds nothing unless something was played today.
        else if (plan.HasPlayPeriod && !NamesATime().IsMatch(about))
            plan = plan with { PlayedFrom = null, PlayedTo = null };
        if (!plan.HasPlayPeriod)
            return plan;
        if (plan.PlayedFrom is { } from && plan.PlayedTo is { } to && to < from)
            plan = plan with { PlayedFrom = to, PlayedTo = from };
        // The years of the time played, written as release years, would leave only games released then.
        var first = (plan.PlayedFrom ?? plan.PlayedTo)!.Value.Year;
        var last = (plan.PlayedTo ?? plan.PlayedFrom)!.Value.Year;
        bool Inside(int? year) => year is null || (year >= first && year <= last);
        var rules = plan.Rules;
        if ((rules.YearFrom is not null || rules.YearTo is not null) && Inside(rules.YearFrom) && Inside(rules.YearTo))
            rules = rules with { YearFrom = null, YearTo = null };
        return plan with
        {
            Rules = rules with { Played = rules.Played == "not_played" ? "any" : rules.Played },
            Sort = plan.Sort is "least_played" or "recently_played" ? plan.Sort : "most_played",
        };
    }

    private static bool NamesAMachine(string question, ListContext context)
    {
        var q = " " + new string(question.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray()) + " ";
        bool Has(string word) => word.Length > 1 && q.Contains(" " + word.ToLowerInvariant() + " ", StringComparison.Ordinal);
        return Generations.IsMatch(question)
            || context.Platforms.Any(p => Has(p.Id) || Has(p.Name) || p.Maker.Split(' ').Any(Has))
            || ListPrompt.Aliases.Keys.Any(Has);
    }

    /// <summary>
    /// Puts right the mistakes small models make with a question: words about playing or mood written as search
    /// terms, a machine the question never named, a play-time order for a question that isn't about play.
    /// </summary>
    private static AskPlan Tidy(AskPlan plan, string question, ListContext context, string? thread = null)
    {
        // What the conversation has been about: a follow-on question rarely repeats the machine or "not played".
        var about = thread ?? question;
        plan = WithPlayPeriod(plan, about, DateOnly.FromDateTime(DateTime.Now));
        // A chipset the question never asked for: a small model, seeing "Amiga", is apt to pick one, which hides
        // every game made for the other.
        if (plan.Chipset is not null && !Regex.IsMatch(about, @"\b(aga|ocs|ecs|chip ?sets?|a?1200|a?4000|a?500|a?600|a?1000|a?2000|a?3000)\b", RegexOptions.IgnoreCase))
            plan = plan with { Chipset = null };
        var rules = plan.Rules;
        var terms = rules.Groups.SelectMany(g => g.Terms).ToList();
        var played = rules.Played;
        if (played == "any" && terms.Any(t => t is "unplayed" or "not played" or "not yet played" or "never played" || (PlayWording().IsMatch(t) && Unplayed.IsMatch(t))))
            played = "not_played";
        if (played == "any" && Unplayed.IsMatch(about))
            played = "not_played";
        var like = plan.Like is null ? null : TitleMatch.Key(plan.Like, numerals: true);
        var groups = rules.Groups
            .Select(g => g with
            {
                Terms = g.Terms.Where(t => !PlayWords.Contains(t) && !PlayWording().IsMatch(t) && !(g.Field == RuleField.Text && MoodWords.Contains(t))
                    && !(plan.Chipset is not null && (t.StartsWith("aga", StringComparison.Ordinal) || t is "ocs" or "ecs" or "chipset"))).ToList(),
            })
            .Where(g => g.Terms.Count + g.WeakTerms.Count > 0)
            // The game the user wants others like is found by the app: a title rule for it would find only itself.
            .Where(g => !(like is not null && g.Field == RuleField.Title && g.Terms.Any(t => TitleMatch.Key(t, numerals: true) == like)))
            .ToList();
        var machines = NamesAMachine(about, context);
        // "Not including Steam": a small model lists every other machine it can think of, and misses some. The
        // machines the question names are the ones to leave out, and nothing else is narrowed.
        if (Regex.IsMatch(about, @"\b(not including|excluding|except|apart from|other than|but not|not on|not counting|without|ignoring)\b", RegexOptions.IgnoreCase))
        {
            var q = " " + new string(about.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray()) + " ";
            var named = context.Platforms.Where(p => q.Contains(" " + p.Id.ToLowerInvariant() + " ", StringComparison.Ordinal)
                || q.Contains(" " + p.Name.ToLowerInvariant() + " ", StringComparison.Ordinal)).Select(p => p.Id).ToList();
            if (named.Count > 0 && rules.Platforms.Count > 0 && !rules.Platforms.Intersect(named).Any())
                rules = rules with { Platforms = [], ExcludePlatforms = [.. rules.ExcludePlatforms.Union(named)] };
        }
        // "Two player games" is not a question about what has been played.
        // "Last", "lately" and "often" are about play too, and a slip of the finger ("p[lay") must not hide the word.
        var aboutPlay = Regex.IsMatch(about, @"\bp\W?lay(ed|ing)?\b|\bplay ?time\b|\bhours\b|\brecent|\blast\b|\blately\b|\boften\b", RegexOptions.IgnoreCase);
        return plan with
        {
            Rules = rules with
            {
                Groups = groups,
                Played = played,
                Platforms = machines || plan.Chipset is not null ? rules.Platforms : [],
                ExcludePlatforms = machines ? rules.ExcludePlatforms : [],
            },
            // Ordering by play time makes no sense for a question that isn't about play, or one about games never played.
            Sort = !plan.HasPlayPeriod && plan.Sort is "most_played" or "least_played" or "recently_played" && (!aboutPlay || played == "not_played") ? "best_rated" : plan.Sort,
            // A reply that only repeats the question says nothing.
            Reply = plan.Reply.EndsWith('?') || plan.Reply.Equals(question.Trim(), StringComparison.OrdinalIgnoreCase) ? "Here is what I found." : plan.Reply,
        };
    }

    /// <summary>Reads the AI's JSON for a question, putting right what the question shows to be a slip.</summary>
    public static AskPlan Parse(string? json, ListContext context, string? question) => Parse(json, context, question, null);

    /// <summary>
    /// Reads the AI's JSON for a question asked after others. When the AI says it follows on from the last one,
    /// the slips are judged against the whole thread of questions, not the new one alone.
    /// </summary>
    public static AskPlan Parse(string? json, ListContext context, string? question, AskTurn? before)
    {
        var text = (json ?? "").Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var first = text.IndexOf('\n', StringComparison.Ordinal);
            var last = text.LastIndexOf("```", StringComparison.Ordinal);
            if (first > 0 && last > first)
                text = text[(first + 1)..last];
        }
        var rules = GameListRules.FromJson(text) ?? throw new AiChatException("The AI's answer wasn't one Retro Mania could read. Try wording the question another way.");
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
        var sort = Str("sort");
        var chipset = Str("chipset");
        var limit = root.TryGetProperty("limit", out var l) && l.TryGetInt32(out var n) ? n : 12;
        var plan = new AskPlan(
            ListPrompt.Fix(rules, context),
            Str("reply") is { Length: > 0 } reply ? reply : "Here is what I found.",
            Str("like") is { Length: > 1 } like ? like : null,
            chipset is "aga" ? Platforms.AmigaChipset.Aga : chipset is "ocs" ? Platforms.AmigaChipset.Ocs : null,
            Sorts.Contains(sort) ? sort! : "best_rated",
            Math.Clamp(limit, 1, MostShown),
            Str("wants") == "count",
            before is not null && root.TryGetProperty("follows_on", out var f) && f.ValueKind == JsonValueKind.True);
        // Small models often leave "about" alone: a question that reads as trouble and found no rules is one.
        DateOnly? Day(string name) => DateOnly.TryParseExact(Str(name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        plan = plan with { PlayedFrom = Day("played_from"), PlayedTo = Day("played_to") };
        var noRules = plan.Rules.Groups.Count == 0 && plan.Rules.Platforms.Count == 0 && plan.Like is null;
        if (Str("about") == "game_problem" || (question is not null && noRules && Doctor.GameDoctor.LooksLikeProblem(question)))
            return plan with { IsProblem = true, ProblemGame = Str("problem_game") is { Length: > 1 } named ? named : null };
        return question is null ? plan : Tidy(plan, question, context, plan.FollowsOn ? before!.Thread + " " + question : null);
    }

    /// <summary>How many earlier questions the AI is shown.</summary>
    public const int Remembered = 4;

    /// <summary>The new question as the AI is given it: on its own, or after the questions before it and the rules each got.</summary>
    public static string UserText(string question, IReadOnlyList<AskTurn> history)
    {
        if (history.Count == 0)
            return question;
        var sb = new StringBuilder("Earlier questions in this conversation, oldest first, with the rules you wrote for each:").AppendLine();
        var shown = history.Skip(Math.Max(0, history.Count - Remembered)).ToList();
        for (var i = 0; i < shown.Count; i++)
        {
            var t = shown[i];
            sb.Append(i + 1).Append(". \"").Append(t.Question).Append("\" -> ").Append(t.Rules)
                .Append(" (found ").Append(t.Total.ToString("N0", global::System.Globalization.CultureInfo.InvariantCulture)).AppendLine(" games)");
        }
        return sb.AppendLine().Append("The user now asks: ").Append(question).ToString();
    }

    /// <summary>
    /// Asks a question in a conversation: the AI sees the earlier questions, so "and which of those are two player?"
    /// narrows the last answer. The answer's <see cref="AskAnswer.Turn"/> is added to the history for the next.
    /// </summary>
    public static async Task<AskAnswer> AskAsync(IAiJson ai, LibraryDatabase db, string question, ListContext context,
        IReadOnlyList<AskTurn> history, CancellationToken ct)
    {
        var json = await ai.AskAsync(LibraryAsk.System(context), UserText(question, history), "library_question", Schema, ct).ConfigureAwait(false);
        var last = history.Count > 0 ? history[^1] : null;
        var plan = Parse(json, context, question, last);
        if (plan.IsProblem)
            return new AskAnswer("", [], 0) { Problem = new AskProblem(plan.ProblemGame) };
        var answer = await Task.Run(() => Answer(db, plan), ct).ConfigureAwait(false);
        var rules = (json ?? "").Trim();
        return answer with
        {
            Turn = new AskTurn(question, rules.Length > 2000 ? rules[..2000] : rules, answer.Total,
                plan.FollowsOn ? last!.Thread + " " + question : question),
        };
    }

    /// <summary>Asks the AI what the question means, then finds the games in the library.</summary>
    public static async Task<AskAnswer> AskAsync(IAiJson ai, LibraryDatabase db, string question, ListContext context, CancellationToken ct)
    {
        var json = await ai.AskAsync(System(context), question, "library_question", Schema, ct).ConfigureAwait(false);
        var plan = Parse(json, context, question);
        return await Task.Run(() => Answer(db, plan), ct).ConfigureAwait(false);
    }

    /// <summary>Runs a plan against the library.</summary>
    public static AskAnswer Answer(LibraryDatabase db, AskPlan plan, Random? random = null)
    {
        var rules = plan.Rules;
        // Magazines, books, soundtracks and videos aren't games: left out unless the question named them.
        if (rules.Platforms.Count == 0)
            rules = rules with { ExcludePlatforms = [.. rules.ExcludePlatforms.Union(Platforms.PlatformCatalog.All.Where(p => p.IsReading).Select(p => p.Id))] };
        var empty = rules.Groups.Count == 0 && rules.Platforms.Count == 0 && plan.Rules.ExcludePlatforms.Count == 0 && rules.YearFrom is null
            && rules.YearTo is null && rules.MinPlayers is null && rules.MinRating is null && !rules.FavouritesOnly && rules.Played == "any" && plan.Chipset is null;
        // No rules and nothing to order by: the question wasn't one about the library.
        if (empty && plan.Like is null && plan.Sort is "best_rated" or "title" && !plan.CountOnly)
            return new AskAnswer(plan.Reply, [], 0);

        // "Like Turrican": the games most like the user's own copy, when they have one.
        if (plan.Like is { } like && Find(db, like) is { } seed)
        {
            var keep = rules with { Groups = [], ExcludeTerms = [] };
            var allowed = db.QueryGames(new GameQuery(Rules: keep, Chipset: plan.Chipset, Limit: 100_000)).Select(g => g.Id).ToHashSet();
            var similar = db.GetSimilarGames(seed, MostShown);
            var alike = similar.Where(g => allowed.Contains(g.Id)).Take(plan.Limit).ToList();
            if (alike.Count == 0)
                alike = [.. similar.Take(plan.Limit)];
            if (alike.Count > 0)
                return new AskAnswer(plan.Reply, alike, alike.Count);
        }

        var query = new GameQuery(Rules: rules, Chipset: plan.Chipset, Limit: 100_000, Sort: GameSort.Rating);
        if (plan.HasPlayPeriod)
            return AnswerForPeriod(db, plan, query);
        var total = db.CountGames(query);
        if (plan.CountOnly)
            return new AskAnswer($"{plan.Reply.TrimEnd('.', ':', ' ')}: {total:N0}.", db.QueryGames(query with { Limit = Math.Min(plan.Limit, 12) }), total);
        if (total == 0)
            return new AskAnswer("Nothing in your library matches that. Try asking another way.", [], 0);
        var games = db.QueryGames(query);
        IEnumerable<GameRecord> ordered = plan.Sort switch
        {
            "most_played" => games.Where(g => g.PlaySeconds > 0).OrderByDescending(g => g.PlaySeconds),
            "least_played" => games.OrderBy(g => g.PlaySeconds).ThenBy(g => g.SortTitle, StringComparer.Ordinal),
            "recently_played" => games.Where(g => g.LastPlayed is not null).OrderByDescending(g => g.LastPlayed, StringComparer.Ordinal),
            "recently_added" => games.OrderByDescending(g => g.Id),
            "newest" => games.Where(g => g.Year is not null).OrderByDescending(g => g.Year),
            "oldest" => games.Where(g => g.Year is not null).OrderBy(g => g.Year),
            "random" => Shuffled(games, random ?? Random.Shared),
            "title" => games.OrderBy(g => g.SortTitle, StringComparer.Ordinal),
            _ => games,
        };
        // Two copies of a game on one machine are one answer.
        var all = ordered.DistinctBy(g => (g.PlatformId, TitleMatch.Key(g.Title))).ToList();
        var shown = all.Take(plan.Limit).ToList();
        // "Showing 12 of" counts the games that have been played, for a question about play.
        if (plan.Sort is "most_played" or "recently_played" && all.Count > 0)
            total = all.Count;
        if (shown.Count == 0)
            return new AskAnswer(plan.Sort is "most_played" or "recently_played"
                ? "You haven't played any of the games that match yet." : "Nothing in your library matches that.", [], total);
        var text = total > shown.Count && plan.Sort != "random" ? $"{plan.Reply.TrimEnd(':', ' ')}{(plan.Reply.TrimEnd().EndsWith('.') ? "" : ".")} Showing {shown.Count:N0} of {total:N0}." : plan.Reply;
        return new AskAnswer(text, shown, total);
    }

    /// <summary>"What did I play most in December": the games that match, played in that time, by the time spent on them then.</summary>
    private static AskAnswer AnswerForPeriod(LibraryDatabase db, AskPlan plan, GameQuery query)
    {
        // The days are the user's own: a session late on the 31st belongs to that day, whatever the hour is in UTC.
        DateTime? Utc(DateOnly? day, bool end) => day is { } d
            ? DateTime.SpecifyKind(d.AddDays(end ? 1 : 0).ToDateTime(TimeOnly.MinValue), DateTimeKind.Local).ToUniversalTime() : null;
        var played = db.GetPlayBetween(Utc(plan.PlayedFrom, false), Utc(plan.PlayedTo, true));
        var games = played.Count == 0 ? [] : db.QueryGames(query).Where(g => played.ContainsKey(g.Id)).ToList();
        if (plan.CountOnly)
            return new AskAnswer($"{plan.Reply.TrimEnd('.', ':', ' ')}: {games.Count:N0}.", [.. games.Take(Math.Min(plan.Limit, 12))], games.Count);
        if (games.Count == 0)
            return new AskAnswer("You didn't play any games that match in that time.", [], 0);
        IEnumerable<GameRecord> ordered = plan.Sort switch
        {
            "least_played" => games.OrderBy(g => played[g.Id].Seconds),
            "recently_played" => games.OrderByDescending(g => played[g.Id].Last, StringComparer.Ordinal),
            _ => games.OrderByDescending(g => played[g.Id].Seconds),
        };
        var shown = ordered.DistinctBy(g => (g.PlatformId, TitleMatch.Key(g.Title))).Take(plan.Limit).ToList();
        // A sentence that says nothing of playing was written for some other question.
        var reply = plan.Reply.Contains("play", StringComparison.OrdinalIgnoreCase) ? plan.Reply : "Here is what you played in that time:";
        return new AskAnswer(reply, shown, games.Count);
    }

    private static IEnumerable<GameRecord> Shuffled(IReadOnlyList<GameRecord> games, Random random)
    {
        var copy = games.ToArray();
        random.Shuffle(copy);
        return copy;
    }

    /// <summary>
    /// The user's copies of a game named in a question, most recently played first: one for each machine it is
    /// on. The exact title when there is one, otherwise titles that hold the words.
    /// </summary>
    public static IReadOnlyList<GameRecord> FindNamed(LibraryDatabase db, string title)
    {
        var key = TitleMatch.Key(title, numerals: true);
        var found = db.QueryGames(new GameQuery(Search: title, SearchFields: ["Title"], Limit: 200))
            .Where(g => Platforms.PlatformCatalog.Find(g.PlatformId) is { IsReading: false }).ToList();
        var exact = found.Where(g => TitleMatch.Key(g.Title, numerals: true) == key).ToList();
        return [.. (exact.Count > 0 ? exact : found)
            .OrderByDescending(g => g.LastPlayed ?? "", StringComparer.Ordinal).ThenByDescending(g => g.PlaySeconds)
            .DistinctBy(g => (g.PlatformId, TitleMatch.Key(g.Title, numerals: true))).Take(8)];
    }

    /// <summary>The user's copy of a game named in a question, the most played one when there are several.</summary>
    private static GameRecord? Find(LibraryDatabase db, string title)
    {
        var key = TitleMatch.Key(title, numerals: true);
        return db.QueryGames(new GameQuery(Search: title, Limit: 200))
            .Where(g => TitleMatch.Key(g.Title, numerals: true) == key)
            .OrderByDescending(g => g.PlaySeconds).ThenByDescending(g => g.Genre is not null)
            .FirstOrDefault();
    }
}
