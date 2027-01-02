using System.Text.RegularExpressions;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Mania.Common.Ai;
using Mania.Common.Ai.Skills;

namespace RetroMania.Core.Ai;

/// <summary>
/// An AI engine that can search the web itself, for a game no other source knows: it looks the game up and
/// writes a short description from the pages it found. Null when it found nothing it could trust.
/// </summary>
public interface IAiResearch
{
    Task<string?> ResearchAsync(string title, string platform, int? year, CancellationToken ct);
}

public static partial class AiResearch
{
    /// <summary>The engines whose service runs web searches for the model: Claude and OpenAI.</summary>
    public static bool Supports(string? engine) => engine is "claude" or "openai";

    /// <param name="skill">The Game Details skill to go by, when it is not the one in use.</param>
    public static string System(AiSkill? skill = null) => (skill ?? Skills.Now(SkillLibrary.GameDetails)).Prompt(now: ["work-research"]);

    public static string User(string title, string platform, int? year) =>
        $"Game: {title}\nMachine: {platform}" + (year is { } y ? $"\nYear: {y}" : "");

    [GeneratedRegex(@"<description>(.*?)</description>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Tagged();

    // "([site](https://...))" and "[text](https://...)", which some services add although asked not to.
    [GeneratedRegex(@"\s*\(\[[^\]]*\]\([^)]*\)\)|\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Space();

    /// <summary>The description in an answer, without links; null when there is none worth showing.</summary>
    public static string? Read(string? answer)
    {
        if (answer is null || Tagged().Matches(answer) is not { Count: > 0 } found)
            return null;
        var text = Link().Replace(found[^1].Groups[1].Value, m => m.Groups[1].Value);
        text = Space().Replace(text, " ").Replace(" .", ".", StringComparison.Ordinal).Trim();
        return text.Length > 40 ? text : null;
    }
}

/// <summary>Claude with its web search tool, which Anthropic runs.</summary>
public sealed class ClaudeResearch(string? apiKey, string model, AiSkill? skill = null) : IAiResearch
{
    public async Task<string?> ResearchAsync(string title, string platform, int? year, CancellationToken ct)
    {
        var client = string.IsNullOrWhiteSpace(apiKey) ? new AnthropicClient() : new AnthropicClient { ApiKey = apiKey };
        Message response;
        try
        {
            response = await client.Messages.Create(new MessageCreateParams
            {
                Model = model,
                MaxTokens = 4096,
                System = AiResearch.System(skill),
                OutputConfig = new OutputConfig { Effort = Effort.Low },
                Messages = [new UserMessageParam { Content = AiResearch.User(title, platform, year) }],
                Tools = [new ToolUnion(new WebSearchTool20250305() { MaxUses = 3 })],
            }, ct).ConfigureAwait(false);
        }
        catch (AnthropicUnauthorizedException e)
        {
            throw new AiChatException(string.IsNullOrWhiteSpace(apiKey)
                ? "Claude needs you to sign in. Use Sign in in Settings > AI Engine, or add an API key there."
                : "Claude refused the API key. Check it in Settings > AI Engine.", e);
        }
        catch (AnthropicRateLimitException e)
        {
            throw new AiChatException("Claude is busy. Try again in a minute.", e) { Kind = AiFailure.Busy };
        }
        catch (AnthropicApiException e) when (e.Message.Contains("credit balance", StringComparison.OrdinalIgnoreCase))
        {
            throw new AiChatException("Your Claude Console account has no credits left. Add some under Billing in the Console.", e);
        }
        catch (AnthropicApiException e)
        {
            throw new AiChatException("Claude couldn't search the web: " + e.Message, e);
        }
        catch (AnthropicException e) when (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new AiChatException("Claude isn't set up yet. Sign in, or add an API key, in Settings > AI Engine.", e);
        }
        catch (HttpRequestException e)
        {
            throw new AiChatException("Couldn't reach Claude: " + e.Message, e) { Kind = AiFailure.ThisRequest };
        }
        // A refusal, or a turn paused part-way through its searches, has no finished answer: nothing is written.
        AiUsage.Record("Claude", response.Usage.InputTokens, response.Usage.OutputTokens);
        if (response.StopReason != "end_turn")
            return null;
        return AiResearch.Read(string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text)));
    }
}

/// <summary>OpenAI with its web search tool, through the Responses API.</summary>
public sealed class OpenAiResearch(OpenAiChat chat, AiSkill? skill = null) : IAiResearch
{
    public async Task<string?> ResearchAsync(string title, string platform, int? year, CancellationToken ct) =>
        AiResearch.Read(await chat.SearchAsync(AiResearch.System(skill), AiResearch.User(title, platform, year), ct).ConfigureAwait(false));
}
