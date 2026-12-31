using System.Text.Json;
using System.Text.Json.Nodes;
using Mania.Common.Ai;

namespace RetroMania.Core.Lists;

/// <summary>Writes lists with a model running on this PC in Ollama (https://ollama.com), free and offline.</summary>
public sealed class OllamaListWriter(HttpClient http, string model, string baseUrl = "http://localhost:11434") : IListWriter
{
    public string Name => $"Ollama ({model})";

    public async Task<GameListRules> WriteAsync(string prompt, ListContext context, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["stream"] = false,
            ["think"] = false,
            ["format"] = JsonNode.Parse(ListPrompt.Schema),
            ["options"] = new JsonObject { ["temperature"] = 0, ["num_predict"] = 900, ["num_ctx"] = 8192 },
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = ListPrompt.System(context) },
                new JsonObject { ["role"] = "user", ["content"] = prompt },
            },
        };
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
            throw new ListWriterException("Ollama isn't running. Start Ollama, or install it from Settings > AI Engine.", e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new ListWriterException(OllamaLocal.TooSlow, e);
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                if (text.Contains("not found", StringComparison.OrdinalIgnoreCase))
                    throw new ListWriterException($"Ollama doesn't have the model {model} yet. Download it from Settings > AI Engine.");
                throw new ListWriterException($"Ollama couldn't answer ({(int)response.StatusCode}).");
            }
            AiUsage.RecordAnswer("Ollama", text);
            try
            {
                using var doc = JsonDocument.Parse(text);
                return ListPrompt.Fix(ListPrompt.Parse(doc.RootElement.GetProperty("message").GetProperty("content").GetString()), context);
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                throw new ListWriterException("Ollama's answer wasn't understood.", e);
            }
        }
    }
}
