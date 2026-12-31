using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mania.Common.Ai;

namespace RetroMania.Core.Ai;

/// <summary>
/// AI help for games the databases know nothing about: tidying a description a search found, and making a
/// cover when no source has one. What it makes is labelled <see cref="SourceName"/> and never outranks a database.
/// </summary>
public interface IAiAssist
{
    /// <summary>
    /// Rewrites text a search found as a short description of the game, using only what the text says. Null when it can't.
    /// </summary>
    Task<string?> TidyAsync(string title, string platform, string foundText, CancellationToken ct);

    /// <summary>A cover picture for the game, as image bytes. Null when none could be made.</summary>
    Task<byte[]?> CoverAsync(string title, string platform, int? year, string? genre, string? description, CancellationToken ct);

    /// <summary>
    /// Searches the web for a game no source knows and describes it from the pages found. Null when the engine
    /// can't search, the user hasn't asked for it, or nothing clearly about the game was found.
    /// </summary>
    Task<string?> ResearchAsync(string title, string platform, int? year, CancellationToken ct) => Task.FromResult<string?>(null);
}

/// <summary>
/// AI help split by what each engine can do: any engine that writes (Claude, Ollama and the rest) tidies
/// descriptions, and only a service that makes pictures paints covers. Either half may be missing.
/// </summary>
public sealed class SplitAssist(IAiJson? writer, IAiAssist? painter, IAiResearch? researcher = null) : IAiAssist
{
    public Task<string?> ResearchAsync(string title, string platform, int? year, CancellationToken ct) =>
        researcher is null ? Task.FromResult<string?>(null) : researcher.ResearchAsync(title, platform, year, ct);

    public async Task<string?> TidyAsync(string title, string platform, string foundText, CancellationToken ct)
    {
        if (writer is null)
            return null;
        var json = await writer.AskAsync(OpenAiAssist.TidySystem, OpenAiAssist.TidyUser(title, platform, foundText),
            "game_description", OpenAiAssist.TidySchema, ct).ConfigureAwait(false);
        return OpenAiAssist.ReadTidy(json);
    }

    public Task<byte[]?> CoverAsync(string title, string platform, int? year, string? genre, string? description, CancellationToken ct) =>
        painter is null ? Task.FromResult<byte[]?>(null) : painter.CoverAsync(title, platform, year, genre, description, ct);
}

/// <summary>AI assistance through a service with OpenAI's chat and picture calls: OpenAI itself and Google Gemini.</summary>
public sealed class OpenAiAssist(OpenAiChat chat, string imageModel) : IAiAssist
{
    public const string SourceName = "AI";

    /// <summary>The services that can make pictures, and the picture model each is asked for unless the user names another.</summary>
    public static IReadOnlyDictionary<string, string> ImageModels { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["openai"] = "gpt-image-2.6-flare",
        ["gemini"] = "gemini-2.5-flash-image",
    };

    public static bool Supports(string? serviceId) => serviceId is not null && ImageModels.ContainsKey(serviceId);

    internal const string TidySchema = """
        {"type":"object","properties":{"description":{"type":"string"}},"required":["description"],"additionalProperties":false}
        """;

    internal const string TidySystem = """
        You write the description shown on a game's card in a retro games library. You are given a game's name, the
        machine the user's copy runs on, and text found about the game. Write two to four plain sentences describing
        the game. Use only facts stated in the text: never add a fact, a date, a name or a claim that is not there.
        If the text is about a different machine's version, describe the game itself and do not claim details for
        this machine. If the text is not about this game, answer with an empty description.
        """;

    internal static string TidyUser(string title, string platform, string foundText) => $"Game: {title}\nMachine: {platform}\nText found:\n{foundText}";

    public async Task<string?> TidyAsync(string title, string platform, string foundText, CancellationToken ct) =>
        ReadTidy(await chat.AskAsync(TidySystem, TidyUser(title, platform, foundText), "game_description", TidySchema, 0, ct).ConfigureAwait(false));

    /// <summary>The description in the AI's answer; null when there is none worth showing or it can't be read.</summary>
    internal static string? ReadTidy(string? json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json ?? "");
            var text = doc.RootElement.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString()?.Trim() : null;
            return text is { Length: > 20 } ? text : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public Task<byte[]?> CoverAsync(string title, string platform, int? year, string? genre, string? description, CancellationToken ct) =>
        chat.ImageAsync(imageModel, CoverPrompt(title, platform, year, genre, description), ct);

    /// <summary>What the picture model is asked to paint.</summary>
    public static string CoverPrompt(string title, string platform, int? year, string? genre, string? description)
    {
        var sb = new StringBuilder();
        sb.Append("Front cover box art for the ").Append(platform).Append(" video game \"").Append(title).Append('"');
        if (year is { } y)
            sb.Append(" (").Append(y).Append(')');
        sb.Append(". ");
        if (!string.IsNullOrWhiteSpace(genre))
            sb.Append("Genre: ").Append(genre).Append(". ");
        if (!string.IsNullOrWhiteSpace(description))
            sb.Append("About the game: ").Append(description.Length > 400 ? description[..400] : description).Append(' ');
        sb.Append("A painted illustration in the style of game boxes of its era, portrait format, filling the frame. ")
          .Append("The only text is the game's title. No company logos, ratings badges, barcodes or platform markings.");
        return sb.ToString();
    }
}
