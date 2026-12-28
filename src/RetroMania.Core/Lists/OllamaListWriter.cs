using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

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
            throw new ListWriterException(Ai.OllamaLocal.TooSlow, e);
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
            Ai.AiUsage.RecordAnswer("Ollama", text);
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

    /// <summary>Downloads a model into Ollama, reporting how far it has got (0 to 1, or -1 while it isn't known).</summary>
    public static async Task PullAsync(HttpClient http, string model, IProgress<(string Status, double Fraction)> progress, CancellationToken ct,
                                       string baseUrl = "http://localhost:11434")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/api/pull")
        {
            Content = JsonContent.Create(new { model, stream = true }),
        };
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new ListWriterException("Ollama isn't running. Install it, or start it from the Start menu.", e);
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new ListWriterException($"Ollama couldn't download {model} ({(int)response.StatusCode}).");
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false));
            while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                if (line.Length == 0)
                    continue;
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.TryGetProperty("error", out var error))
                    throw new ListWriterException("Ollama couldn't download the model: " + error.GetString());
                var status = root.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
                var fraction = root.TryGetProperty("total", out var t) && t.TryGetInt64(out var total) && total > 0
                               && root.TryGetProperty("completed", out var c) && c.TryGetInt64(out var done)
                    ? (double)done / total
                    : -1;
                progress.Report((status, fraction));
            }
        }
    }

    /// <summary>The models Ollama has downloaded, or null when Ollama isn't running.</summary>
    public static async Task<IReadOnlyList<string>?> ModelsAsync(HttpClient http, CancellationToken ct, string baseUrl = "http://localhost:11434")
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            using var doc = JsonDocument.Parse(await http.GetStringAsync(baseUrl.TrimEnd('/') + "/api/tags", timeout.Token).ConfigureAwait(false));
            return doc.RootElement.GetProperty("models").EnumerateArray()
                .Select(m => m.GetProperty("name").GetString()).OfType<string>().ToList();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            return null;
        }
    }
}
