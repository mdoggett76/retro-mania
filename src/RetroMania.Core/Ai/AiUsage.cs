using System.Globalization;
using System.Text.Json;

namespace RetroMania.Core.Ai;

/// <summary>What one AI job has used with one engine in a month.</summary>
public sealed class AiUsageLine
{
    public string Job { get; set; } = "";
    public string Engine { get; set; } = "";
    public int Requests { get; set; }
    public long TokensIn { get; set; }
    public long TokensOut { get; set; }
    public int Pictures { get; set; }
}

/// <summary>
/// Counts what the AI is used for. Each piece of work names its job before it asks (<see cref="Begin"/>), and
/// each engine reports what a request used (<see cref="Record"/>): the tokens read and written, as the service
/// itself counted them. Retro Mania keeps the counts; what they cost is on the user's account with the service,
/// since prices differ by model and change.
/// </summary>
public static class AiUsage
{
    public const string Lists = "Game lists", Assistant = "Virtual Assistant", Journeys = "Journeys", Themes = "Theme design",
        Descriptions = "Game descriptions", Covers = "Covers", WebSearch = "Web search for game info", Companion = "Game Companion", Voice = "Voice", Other = "Other";

    private static readonly AsyncLocal<string?> Job = new();

    /// <summary>Where the counts go; set once by the app. Called from any thread.</summary>
    public static Action<AiUsageLine>? Sink { get; set; }

    /// <summary>
    /// Names the job for the requests that follow in this async method and the ones it calls. It ends with the
    /// method: the caller's own job is untouched.
    /// </summary>
    public static void Begin(string job) => Job.Value = job;

    public static void Record(string engine, long tokensIn, long tokensOut, int pictures = 0)
    {
        try
        {
            Sink?.Invoke(new AiUsageLine
            {
                Job = Job.Value ?? Other,
                Engine = engine,
                Requests = 1,
                TokensIn = Math.Max(0, tokensIn),
                TokensOut = Math.Max(0, tokensOut),
                Pictures = pictures,
            });
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            // Counting must never stop the work it counts.
        }
    }

    /// <summary>
    /// Records a request from the service's own answer: OpenAI-style "usage" (prompt_tokens and completion_tokens,
    /// or input_tokens and output_tokens), or Ollama's prompt_eval_count and eval_count. An answer with no counts
    /// is still one request.
    /// </summary>
    public static void RecordAnswer(string engine, string body, int pictures = 0)
    {
        long read = 0, written = 0;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            static long Num(JsonElement o, params string[] names)
            {
                foreach (var name in names)
                {
                    if (o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.TryGetInt64(out var n))
                        return n;
                }
                return 0;
            }
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("usage", out var usage))
                (read, written) = (Num(usage, "prompt_tokens", "input_tokens"), Num(usage, "completion_tokens", "output_tokens"));
            else
                (read, written) = (Num(root, "prompt_eval_count"), Num(root, "eval_count"));
        }
        catch (JsonException)
        {
        }
        Record(engine, read, written, pictures);
    }

    /// <summary>The setting that holds a month's counts.</summary>
    public static string Key(DateTime month) => "ai.usage." + month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>Adds a request to a month's counts, kept as JSON.</summary>
    public static string Add(string? json, AiUsageLine used)
    {
        var lines = Read(json).ToList();
        if (lines.FirstOrDefault(l => l.Job == used.Job && l.Engine == used.Engine) is not { } line)
            lines.Add(line = new AiUsageLine { Job = used.Job, Engine = used.Engine });
        line.Requests += used.Requests;
        line.TokensIn += used.TokensIn;
        line.TokensOut += used.TokensOut;
        line.Pictures += used.Pictures;
        return JsonSerializer.Serialize(lines);
    }

    public static IReadOnlyList<AiUsageLine> Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<AiUsageLine>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>A month's use in words, one line per job and engine, the busiest first.</summary>
    public static IReadOnlyList<string> Describe(IReadOnlyList<AiUsageLine> lines) =>
        lines.OrderByDescending(l => l.TokensIn + l.TokensOut).ThenByDescending(l => l.Requests).Select(l =>
        {
            var parts = new List<string> { l.Requests == 1 ? "1 request" : string.Format(CultureInfo.CurrentCulture, "{0:N0} requests", l.Requests) };
            if (l.Pictures > 0)
                parts.Add(l.Pictures == 1 ? "1 picture" : string.Format(CultureInfo.CurrentCulture, "{0:N0} pictures", l.Pictures));
            if (l.TokensIn + l.TokensOut > 0)
                parts.Add(string.Format(CultureInfo.CurrentCulture, "{0:N0} tokens read, {1:N0} written", l.TokensIn, l.TokensOut));
            return $"{l.Job} with {l.Engine}: {string.Join(", ", parts)}";
        }).ToList();
}
