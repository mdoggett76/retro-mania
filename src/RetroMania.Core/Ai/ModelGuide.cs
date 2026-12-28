using System.Globalization;
using System.Text.Json;

namespace RetroMania.Core.Ai;

/// <summary>A model offered in Settings, with a line on what it is good and bad at.</summary>
/// <param name="Id">What the engine calls it.</param>
/// <param name="Note">Its pros and cons, in a sentence or two.</param>
public sealed record ModelChoice(string Id, string Note);

/// <summary>What a service says about one of its models, when it says.</summary>
/// <param name="InPrice">Dollars for a million tokens read.</param>
/// <param name="OutPrice">Dollars for a million tokens written.</param>
public sealed record AiModelInfo(string Id, string? Name = null, double? InPrice = null, double? OutPrice = null, long? Context = null);

/// <summary>
/// The models each AI engine offers in Settings and what to say about them. The local and Claude models
/// are a short chosen list; the other services list their own, and those are described from what the
/// service says about them and from what their names give away.
/// </summary>
public static class ModelGuide
{
    public const string DefaultOllama = "qwen3:8b";
    public const string DefaultClaude = "claude-opus-5-6";

    /// <summary>Models that run on this PC, smallest download first after the recommended one.</summary>
    public static IReadOnlyList<ModelChoice> Ollama { get; } =
    [
        new("qwen3:8b", "Recommended. A 5.2 GB download. Follows the rules for lists and themes well. Wants about 8 GB of memory and is much quicker with a graphics card."),
        new("llama3.2:3b", "A 2.0 GB download, the smallest here. Fastest, and runs on almost any PC, but the most likely to misread a request."),
        new("qwen3:4b", "A 2.5 GB download. Quick and light, good for PCs with 8 GB of memory. Fine with simple requests, makes more mistakes with tricky ones."),
        new("phi4-mini", "A 2.5 GB download. Microsoft's small model: light and quick, but weaker when a request names many machines or genres."),
        new("gemma3:4b", "A 3.4 GB download. Google's small model: quick, writes good names and summaries, a little looser with the rules."),
        new("gemma3:12b", "An 8.2 GB download. Google's mid-size model: better answers, but slow without a graphics card with 10 GB or more."),
        new("qwen3:14b", "A 9.3 GB download. The most careful here with tricky requests. Slow without a graphics card with 12 GB or more."),
    ];

    /// <summary>Claude's current models, best first.</summary>
    public static IReadOnlyList<ModelChoice> Claude { get; } =
    [
        new("claude-opus-5-6", "Recommended. The newest and most capable Opus, best with tricky or vague requests. The dearest, though a list still costs well under a penny."),
        new("claude-sonnet-5-6", "The newest Sonnet. Quicker, and about half the cost of Opus. Very good for lists and themes; only the trickiest requests show a difference."),
        new("claude-opus-5-5", "The Opus before 5.6, at the same price. Kept for anyone who prefers how it answers."),
        new("claude-sonnet-5-5", "The Sonnet before 5.6. Kept for anyone who prefers how it answers."),
        new("claude-haiku-5-5", "The fastest and by far the cheapest. Fine for simple requests, weaker when a request is tricky or vague."),
    ];

    /// <summary>What to say about a model that runs in Ollama, whether or not it is one of the chosen list.</summary>
    public static string DescribeOllama(string model) =>
        Ollama.FirstOrDefault(m => m.Id == model || m.Id + ":latest" == model || m.Id == model + ":latest")?.Note
        ?? "A model you added to Ollama yourself. As a rule a bigger model answers better and a smaller one answers faster; one that can't keep to JSON will fail to make lists.";

    public static string DescribeClaude(string model) =>
        Claude.FirstOrDefault(m => m.Id == model)?.Note ?? "A Claude model set by hand. Retro Mania has no notes on it.";

    /// <summary>What to say about a model a service lists: its price where the service gives one, then what its name suggests.</summary>
    public static string Describe(AiModelInfo model)
    {
        var parts = new List<string>();
        var id = model.Id;
        bool Has(params string[] words) => words.Any(w => id.Contains(w, StringComparison.OrdinalIgnoreCase));
        if (model is { InPrice: 0, OutPrice: 0 } || id.EndsWith(":free", StringComparison.OrdinalIgnoreCase))
            parts.Add("Free to use, so expect limits on how often it answers and slower replies at busy times.");
        else if (model is { InPrice: { } read, OutPrice: { } written })
            parts.Add(string.Format(CultureInfo.InvariantCulture, "Costs ${0:0.##} for a million tokens read and ${1:0.##} written; a list uses a few thousand, so {2}.",
                read, written, written >= 30 ? "it is one of the dearer choices" : written >= 3 ? "a list costs a fraction of a penny" : "a list costs next to nothing"));
        if (Has("nano", "mini", "lite", "flash", "haiku", "small", "tiny", "instant", "-8b", "-3b", "-4b", "-1b"))
            parts.Add("A small, fast model: quick and cheap, good for simple requests, more likely to misread tricky ones.");
        else if (Has("opus", "ultra", "large", "-pro", "max", "heavy", "-70b", "-120b", "405b"))
            parts.Add("A large model: best with tricky or vague requests, but slower and dearer.");
        else if (Has("reason", "think", "-r1", "o1", "o3", "o4"))
            parts.Add("A reasoning model: careful, but slow, and it uses more tokens than the task needs.");
        else if (Has("code", "coder", "codex", "devstral"))
            parts.Add("Made for writing code. It keeps to the JSON format well, but isn't the best judge of games.");
        else
            parts.Add("A general-purpose model. It should suit lists and themes; press Test it to be sure.");
        if (Has("preview", "exp", "beta", "latest", "nightly"))
            parts.Add("Its name marks it as a preview or a moving version, so it may change or be withdrawn.");
        if (Has("vision", "embed", "guard", "tts", "audio", "image"))
            parts.Add("Its name suggests it is not meant for this kind of task.");
        return string.Join(" ", parts);
    }

    /// <summary>The models in a service's answer to /models, with what the service says about each.</summary>
    public static IReadOnlyList<AiModelInfo> ParseModelInfos(string body)
    {
        var ids = OpenAiChat.ParseModels(body).ToHashSet(StringComparer.Ordinal);
        var found = new Dictionary<string, AiModelInfo>(StringComparer.Ordinal);
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var list = root.ValueKind == JsonValueKind.Array ? root
                : root.ValueKind != JsonValueKind.Object ? default
                : root.TryGetProperty("data", out var data) ? data
                : root.TryGetProperty("models", out var models) ? models : default;
            if (list.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in list.EnumerateArray())
                {
                    if (m.ValueKind != JsonValueKind.Object || !(m.TryGetProperty("id", out var idElement) || m.TryGetProperty("name", out idElement))
                        || idElement.ValueKind != JsonValueKind.String)
                        continue;
                    var id = idElement.GetString()!;
                    if (id.StartsWith("models/", StringComparison.Ordinal))
                        id = id["models/".Length..];
                    if (!ids.Contains(id))
                        continue;
                    // OpenRouter gives prices as dollars for one token, in text.
                    double? Price(string name) => m.TryGetProperty("pricing", out var pricing) && pricing.ValueKind == JsonValueKind.Object
                        && pricing.TryGetProperty(name, out var p)
                        && (p.ValueKind == JsonValueKind.String ? double.TryParse(p.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var each)
                            : p.TryGetDouble(out each))
                        && each >= 0 ? each * 1_000_000 : null;
                    found[id] = new AiModelInfo(id,
                        m.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null,
                        Price("prompt"), Price("completion"),
                        m.TryGetProperty("context_length", out var c) && c.TryGetInt64(out var context) ? context : null);
                }
            }
        }
        catch (JsonException)
        {
        }
        return ids.OrderBy(i => i, StringComparer.OrdinalIgnoreCase).Select(i => found.GetValueOrDefault(i) ?? new AiModelInfo(i)).ToList();
    }
}
