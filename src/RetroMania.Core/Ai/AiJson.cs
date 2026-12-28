using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;

namespace RetroMania.Core.Ai;

/// <summary>Any of the AI engines, asked one question whose answer is JSON matching a schema.</summary>
public interface IAiJson
{
    string Name { get; }

    /// <summary>Asks once and returns the JSON object in the answer, as text. Throws <see cref="AiChatException"/> in words for the user.</summary>
    Task<string> AskAsync(string system, string user, string schemaName, string schema, CancellationToken ct);

    /// <summary>
    /// The same, with a picture (a PNG) for the AI to look at beside the words. An engine that can't take
    /// pictures says so in words for the user.
    /// </summary>
    Task<string> AskAsync(string system, string user, byte[] png, string schemaName, string schema, CancellationToken ct) =>
        throw new AiChatException($"{Name} can't look at pictures. Choose another AI in Settings > AI Engine.");
}

/// <summary>An OpenAI-compatible service: OpenAI, Google Gemini, OpenRouter or the user's own.</summary>
public sealed class OpenAiJson(OpenAiChat chat) : IAiJson
{
    public string Name => chat.Name;

    public Task<string> AskAsync(string system, string user, string schemaName, string schema, CancellationToken ct) =>
        chat.AskAsync(system, user, schemaName, schema, 0, ct);

    public Task<string> AskAsync(string system, string user, byte[] png, string schemaName, string schema, CancellationToken ct) =>
        chat.AskAsync(system, user, schemaName, schema, 0, ct, png);
}

/// <summary>Claude, with the user's own API key or the Console sign-in saved on this PC.</summary>
public sealed class ClaudeJson(string? apiKey, string model) : IAiJson
{
    public string Name => "Claude";

    /// <summary>The schema as Claude's structured output accepts it: without array length limits, which Claude refuses.</summary>
    private static Dictionary<string, JsonElement> ClaudeSchema(string schema)
    {
        var node = JsonNode.Parse(schema)!;
        static void Strip(JsonNode? n)
        {
            if (n is JsonObject o)
            {
                o.Remove("maxItems");
                o.Remove("minimum");
                o.Remove("maximum");
                foreach (var child in o.Select(p => p.Value).ToList())
                    Strip(child);
            }
            else if (n is JsonArray a)
            {
                foreach (var child in a)
                    Strip(child);
            }
        }
        Strip(node);
        using var doc = JsonDocument.Parse(node.ToJsonString());
        return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    public Task<string> AskAsync(string system, string user, string schemaName, string schema, CancellationToken ct) =>
        AskCoreAsync(system, user, null, schemaName, schema, ct);

    public Task<string> AskAsync(string system, string user, byte[] png, string schemaName, string schema, CancellationToken ct) =>
        AskCoreAsync(system, user, png, schemaName, schema, ct);

    private async Task<string> AskCoreAsync(string system, string user, byte[]? png, string schemaName, string schema, CancellationToken ct)
    {
        // The picture comes before the words, which is how Claude reads it best.
        var message = png is null
            ? new UserMessageParam { Content = user }
            : new UserMessageParam
            {
                Content = new List<ContentBlockParam>
                {
                    new ContentBlockParam(new ImageBlockParam(new ImageBlockParamSource(new Base64ImageSource
                    {
                        Data = Convert.ToBase64String(png),
                        MediaType = MediaType.ImagePng,
                    }))),
                    new ContentBlockParam(new TextBlockParam(user)),
                },
            };
        var client = string.IsNullOrWhiteSpace(apiKey) ? new AnthropicClient() : new AnthropicClient { ApiKey = apiKey };
        Message response;
        try
        {
            response = await client.Messages.Create(new MessageCreateParams
            {
                Model = model,
                MaxTokens = 16000,
                System = system,
                OutputConfig = new OutputConfig { Effort = Effort.Low, Format = new JsonOutputFormat { Schema = ClaudeSchema(schema) } },
                Messages = [message],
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
            throw new AiChatException("Claude couldn't answer: " + e.Message, e);
        }
        catch (AnthropicException e) when (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new AiChatException("Claude isn't set up yet. Sign in, or add an API key, in Settings > AI Engine.", e);
        }
        catch (HttpRequestException e)
        {
            throw new AiChatException("Couldn't reach Claude: " + e.Message, e);
        }
        AiUsage.Record("Claude", response.Usage.InputTokens, response.Usage.OutputTokens);
        if (response.StopReason == "refusal")
            throw new AiChatException("Claude wouldn't answer that. Try wording it another way.");
        return string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text));
    }
}

/// <summary>A model running on this PC in Ollama. <paramref name="start"/> makes sure Ollama is running first.</summary>
public sealed class OllamaJson(HttpClient http, string model, Func<CancellationToken, Task>? start = null, string baseUrl = "http://localhost:11434") : IAiJson
{
    public string Name => $"Ollama ({model})";

    public Task<string> AskAsync(string system, string user, string schemaName, string schema, CancellationToken ct) =>
        AskCoreAsync(system, user, null, schemaName, schema, ct);

    public Task<string> AskAsync(string system, string user, byte[] png, string schemaName, string schema, CancellationToken ct) =>
        AskCoreAsync(system, user, png, schemaName, schema, ct);

    private async Task<string> AskCoreAsync(string system, string user, byte[]? png, string schemaName, string schema, CancellationToken ct)
    {
        if (start is not null)
        {
            try
            {
                await start(ct).ConfigureAwait(false);
            }
            catch (Lists.ListWriterException e)
            {
                throw new AiChatException(e.Message, e);
            }
        }
        var body = new JsonObject
        {
            ["model"] = model,
            ["stream"] = false,
            ["think"] = false,
            ["format"] = JsonNode.Parse(schema),
            ["options"] = new JsonObject { ["temperature"] = 0, ["num_predict"] = 900, ["num_ctx"] = 8192 },
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = user },
            },
        };
        if (png is not null)
            body["messages"]![1]!["images"] = new JsonArray(Convert.ToBase64String(png));
        HttpResponseMessage response;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            using var content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
            response = await http.PostAsync(baseUrl.TrimEnd('/') + "/api/chat", content, timeout.Token).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new AiChatException("Ollama isn't running. Start Ollama, or install it from Settings > AI Engine.", e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new AiChatException(OllamaLocal.TooSlow, e);
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new AiChatException(text.Contains("not found", StringComparison.OrdinalIgnoreCase)
                    ? $"Ollama doesn't have the model {model} yet. Download it from Settings > AI Engine."
                    : png is not null
                        ? $"The Ollama model {model} can't look at pictures. Choose one that can, such as gemma3:4b, in Settings > AI Engine."
                        : $"Ollama couldn't answer ({(int)response.StatusCode}).");
            }
            AiUsage.RecordAnswer("Ollama", text);
            try
            {
                using var doc = JsonDocument.Parse(text);
                return doc.RootElement.GetProperty("message").GetProperty("content").GetString() ?? "";
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                throw new AiChatException("Ollama's answer wasn't understood.", e);
            }
        }
    }
}
