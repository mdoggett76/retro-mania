using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Mania.Common.Ai;

namespace RetroMania.Core.Lists;

/// <summary>
/// Writes lists with Claude, using the user's own API key, or with no key the Claude Console sign-in that
/// Anthropic's ant tool saved on this PC (ant auth login).
/// </summary>
public sealed class ClaudeListWriter(string? apiKey, string model = ModelGuide.DefaultClaude) : IListWriter
{
    public string Name => "Claude";

    public async Task<GameListRules> WriteAsync(string prompt, ListContext context, CancellationToken ct)
    {
        var client = string.IsNullOrWhiteSpace(apiKey) ? new AnthropicClient() : new AnthropicClient { ApiKey = apiKey };
        var schema = ListPrompt.ClaudeSchema();
        Message response;
        try
        {
            response = await client.Messages.Create(new MessageCreateParams
            {
                Model = model,
                MaxTokens = 16000,
                System = ListPrompt.System(context),
                OutputConfig = new OutputConfig { Effort = Effort.Low, Format = new JsonOutputFormat { Schema = schema } },
                Messages = [new UserMessageParam { Content = prompt }],
            }, ct).ConfigureAwait(false);
        }
        catch (AnthropicUnauthorizedException e)
        {
            throw new ListWriterException(string.IsNullOrWhiteSpace(apiKey)
                ? "Claude needs you to sign in. Use Sign in in Settings > AI Engine, or add an API key there."
                : "Claude refused the API key. Check it in Settings > AI Engine.", e);
        }
        catch (AnthropicRateLimitException e)
        {
            throw new ListWriterException("Claude is busy. Try again in a minute.", e);
        }
        catch (AnthropicApiException e) when (e.Message.Contains("credit balance", StringComparison.OrdinalIgnoreCase))
        {
            throw new ListWriterException("Your Claude Console account has no credits left. Add some under Billing in the Console.", e);
        }
        catch (AnthropicApiException e)
        {
            throw new ListWriterException("Claude couldn't answer: " + e.Message, e);
        }
        catch (AnthropicException e) when (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ListWriterException("Claude isn't set up yet. Sign in, or add an API key, in Settings > AI Engine.", e);
        }
        catch (HttpRequestException e)
        {
            throw new ListWriterException("Couldn't reach Claude: " + e.Message, e);
        }
        AiUsage.Record("Claude", response.Usage.InputTokens, response.Usage.OutputTokens);
        if (response.StopReason == "refusal")
            throw new ListWriterException("Claude wouldn't make that list. Try wording it another way.");
        var text = string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text));
        return ListPrompt.Fix(ListPrompt.Parse(text), context);
    }
}
