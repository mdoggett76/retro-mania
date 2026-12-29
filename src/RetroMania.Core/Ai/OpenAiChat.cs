using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RetroMania.Core.Lists;
using RetroMania.Core.Themes;

namespace RetroMania.Core.Ai;

/// <summary>An AI service that speaks the chat format OpenAI began and most services now accept.</summary>
/// <param name="Id">What the setting stores: openai, gemini, openrouter or custom.</param>
/// <param name="BaseUrl">Where its API lives, up to but not including "/chat/completions". Empty for custom, which the user types.</param>
/// <param name="KeyPage">The page where the user makes a key.</param>
public sealed record AiService(string Id, string Name, string BaseUrl, string? KeyPage)
{
    public const string Custom = "custom";

    public static IReadOnlyList<AiService> All { get; } =
    [
        new("openai", "OpenAI", "https://api.openai.com/v1", "https://platform.openai.com/api-keys"),
        new("gemini", "Google Gemini", "https://generativelanguage.googleapis.com/v1beta/openai", "https://aistudio.google.com/apikey"),
        new("openrouter", "OpenRouter", "https://openrouter.ai/api/v1", "https://openrouter.ai/keys"),
        new(Custom, "Other service", "", null),
    ];

    public static AiService? Find(string? id) => All.FirstOrDefault(s => s.Id == id);
}

/// <summary>Why the AI service couldn't answer, in words for the user.</summary>
public sealed class AiChatException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>How far the failure reaches. Work that asks many times in a row carries on, waits or stops by this.</summary>
    public AiFailure Kind { get; init; }
}

public enum AiFailure
{
    /// <summary>Something to put right in Settings or with the service (key, model, credit, address): asking again won't help.</summary>
    Setup,

    /// <summary>The service wouldn't or couldn't do this one request (it refused the content, or took too long). The next may be fine.</summary>
    ThisRequest,

    /// <summary>Too many requests for now: asking again after a wait should work.</summary>
    Busy,
}

/// <summary>
/// Asks a question of any service with an OpenAI-compatible chat API: OpenAI, Google Gemini, OpenRouter,
/// Mistral, Groq, DeepSeek, xAI, and programs on this PC such as LM Studio. The answer is asked for as JSON
/// matching a schema; services differ in how strictly they can promise that, so the strictest form is tried
/// first and looser ones follow when a service refuses it.
/// </summary>
public sealed class OpenAiChat(HttpClient http, string serviceName, string baseUrl, string? apiKey, string model)
{
    public string Name => string.IsNullOrWhiteSpace(model) ? serviceName : $"{serviceName} ({model})";

    /// <summary>The address typed or built in, checked: https anywhere, plain http only for a program on this PC or network.</summary>
    internal static Uri? Endpoint(string baseUrl, string path)
    {
        if (!Uri.TryCreate(baseUrl.Trim().TrimEnd('/') + path, UriKind.Absolute, out var uri))
            return null;
        if (uri.Scheme == Uri.UriSchemeHttps)
            return uri;
        // A key must never cross the internet unencrypted, so http is for local programs only.
        return uri.Scheme == Uri.UriSchemeHttp && IsLocal(uri.Host) ? uri : null;
    }

    private static bool IsLocal(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host.Trim('[', ']'), out var ip) && (IPAddress.IsLoopback(ip) || IsPrivate(ip)));

    private static bool IsPrivate(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168));
    }

    private HttpRequestMessage Request(HttpMethod method, Uri uri)
    {
        var request = new HttpRequestMessage(method, uri);
        if (!string.IsNullOrWhiteSpace(apiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        return request;
    }

    private AiChatException BadAddress() =>
        new($"The address for {serviceName} isn't one Retro Mania can use. It must start with https://, or http:// for a program on this PC.");

    /// <summary>Sends a request for speech, with the usual words for what can go wrong.</summary>
    private async Task<HttpResponseMessage> SendVoiceAsync(string path, HttpContent content, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new AiChatException($"The AI voice needs your {serviceName} API key. Add it in Settings > AI Engine.");
        var uri = Endpoint(baseUrl, path) ?? throw BadAddress();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(1));
            using var request = Request(HttpMethod.Post, uri);
            request.Content = content;
            return await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new AiChatException($"Couldn't reach {serviceName}. Check your connection.", e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new AiChatException($"{serviceName} took too long to answer.", e) { Kind = AiFailure.ThisRequest };
        }
    }

    /// <summary>Turns a recording (a WAV file) into the words spoken in it. Empty when nothing was said.</summary>
    public async Task<string> TranscribeAsync(byte[] wav, string voiceModel, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(wav);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "question.wav");
        form.Add(new StringContent(voiceModel.Trim()), "model");
        using var response = await SendVoiceAsync("/audio/transcriptions", form, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new AiChatException($"{serviceName} doesn't know the listening model {voiceModel}. Type another in Settings > AI Engine.");
        if (!response.IsSuccessStatusCode)
            throw Failure(response.StatusCode, Problem(text));
        AiUsage.RecordAnswer(serviceName, text);
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.TryGetProperty("text", out var said) ? (said.GetString() ?? "").Trim() : "";
        }
        catch (JsonException)
        {
            throw new AiChatException($"{serviceName}'s answer wasn't understood. Try again.");
        }
    }

    /// <summary>Speaks words: returns a WAV file of them being said.</summary>
    public async Task<byte[]> SpeechAsync(string words, string voiceModel, string voice, CancellationToken ct)
    {
        var body = new JsonObject { ["model"] = voiceModel.Trim(), ["voice"] = voice.Trim(), ["input"] = words, ["response_format"] = "wav" };
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await SendVoiceAsync("/audio/speech", content, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new AiChatException($"{serviceName} doesn't know the speaking model {voiceModel}. Type another in Settings > AI Engine.");
        if (!response.IsSuccessStatusCode)
            throw Failure(response.StatusCode, Problem(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)));
        AiUsage.Record(serviceName, 0, 0);
        return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Asks once and returns the JSON object in the answer, as text.</summary>
    public async Task<string> AskAsync(string system, string user, string schemaName, string schema, double temperature, CancellationToken ct,
        byte[]? png = null)
    {
        if (string.IsNullOrWhiteSpace(model))
            throw new AiChatException($"Choose a model for {serviceName} in Settings > AI Engine.");
        var uri = Endpoint(baseUrl, "/chat/completions") ?? throw BadAddress();
        // Said in words too, for services that can't be held to a schema.
        var instructions = system + "\n\nAnswer with one JSON object only, with no other text, matching this JSON schema:\n" + schema;
        var formats = new Func<JsonNode?>[]
        {
            () => new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject { ["name"] = schemaName, ["schema"] = JsonNode.Parse(schema) },
            },
            () => new JsonObject { ["type"] = "json_object" },
            () => null,
        };
        string? refusal = null;
        foreach (var format in formats)
        {
            var body = new JsonObject
            {
                ["model"] = model.Trim(),
                ["messages"] = new JsonArray
                {
                    new JsonObject { ["role"] = "system", ["content"] = instructions },
                    new JsonObject
                    {
                        ["role"] = "user",
                        // With a picture the content is in parts: the picture as a data address, then the words.
                        ["content"] = png is null ? user : new JsonArray
                        {
                            new JsonObject
                            {
                                ["type"] = "image_url",
                                ["image_url"] = new JsonObject { ["url"] = "data:image/png;base64," + Convert.ToBase64String(png) },
                            },
                            new JsonObject { ["type"] = "text", ["text"] = user },
                        },
                    },
                },
            };
            if (format() is { } wanted)
                body["response_format"] = wanted;
            // Some newer models take no temperature at all; the default is left alone unless one is wanted.
            if (temperature > 0)
                body["temperature"] = temperature;
            HttpResponseMessage response;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromMinutes(3));
                using var request = Request(HttpMethod.Post, uri);
                request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
                response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            }
            catch (HttpRequestException e)
            {
                throw new AiChatException($"Couldn't reach {serviceName}. Check the address and your connection.", e);
            }
            catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
            {
                throw new AiChatException($"{serviceName} took too long to answer.", e) { Kind = AiFailure.ThisRequest };
            }
            using (response)
            {
                var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                    AiUsage.RecordAnswer(serviceName, text);
                if (response.IsSuccessStatusCode)
                    return Answer(text) ?? throw new AiChatException($"{serviceName}'s answer wasn't understood. Try again, or try another model.");
                // A refused request may be the answer format or the temperature: try the next, looser form.
                if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
                {
                    refusal = Problem(text);
                    if (refusal?.Contains("temperature", StringComparison.OrdinalIgnoreCase) == true)
                        temperature = 0;
                    continue;
                }
                throw Failure(response.StatusCode, Problem(text));
            }
        }
        throw new AiChatException($"{serviceName} refused the request" + (refusal is null ? "." : ": " + refusal)) { Kind = AiFailure.ThisRequest };
    }

    /// <summary>
    /// Asks the service's picture model for one portrait picture and returns its bytes. Services differ in what
    /// they accept beyond the model and the prompt, so the fuller request is tried first and a plainer one after a refusal.
    /// </summary>
    public async Task<byte[]?> ImageAsync(string imageModel, string prompt, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(imageModel))
            throw new AiChatException($"Choose a picture model for {serviceName} in Settings > AI Engine.");
        var uri = Endpoint(baseUrl, "/images/generations") ?? throw BadAddress();
        var bodies = new Func<JsonObject>[]
        {
            () => new JsonObject { ["model"] = imageModel.Trim(), ["prompt"] = prompt, ["n"] = 1, ["size"] = "1024x1536", ["quality"] = "low" },
            () => new JsonObject { ["model"] = imageModel.Trim(), ["prompt"] = prompt, ["n"] = 1, ["response_format"] = "b64_json" },
            () => new JsonObject { ["model"] = imageModel.Trim(), ["prompt"] = prompt, ["n"] = 1 },
        };
        string? refusal = null;
        foreach (var body in bodies)
        {
            HttpResponseMessage response;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromMinutes(3));
                using var request = Request(HttpMethod.Post, uri);
                request.Content = new StringContent(body().ToJsonString(), Encoding.UTF8, "application/json");
                response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            }
            catch (HttpRequestException e)
            {
                throw new AiChatException($"Couldn't reach {serviceName}. Check the address and your connection.", e);
            }
            catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
            {
                throw new AiChatException($"{serviceName} took too long to make a picture.", e) { Kind = AiFailure.ThisRequest };
            }
            using (response)
            {
                var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                    AiUsage.RecordAnswer(serviceName, text, pictures: 1);
                if (response.IsSuccessStatusCode)
                    return Picture(text);
                if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
                {
                    refusal = Problem(text);
                    continue;
                }
                if (response.StatusCode == HttpStatusCode.NotFound)
                    throw new AiChatException($"{serviceName} doesn't know the picture model {imageModel}. Type another in Settings > AI Engine.");
                throw Failure(response.StatusCode, Problem(text));
            }
        }
        throw new AiChatException($"{serviceName} refused to make the picture" + (refusal is null ? "." : ": " + refusal)) { Kind = AiFailure.ThisRequest };
    }

    /// <summary>
    /// Asks with the service's own web search switched on (OpenAI's Responses API) and returns the answer's text.
    /// Null when the answer has none.
    /// </summary>
    public async Task<string?> SearchAsync(string system, string user, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(model))
            throw new AiChatException($"Choose a model for {serviceName} in Settings > AI Engine.");
        var uri = Endpoint(baseUrl, "/responses") ?? throw BadAddress();
        var body = new JsonObject
        {
            ["model"] = model.Trim(),
            ["instructions"] = system,
            ["input"] = user,
            ["tools"] = new JsonArray { new JsonObject { ["type"] = "web_search" } },
        };
        HttpResponseMessage response;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            using var request = Request(HttpMethod.Post, uri);
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new AiChatException($"Couldn't reach {serviceName}. Check the address and your connection.", e) { Kind = AiFailure.ThisRequest };
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new AiChatException($"{serviceName} took too long to search the web.", e) { Kind = AiFailure.ThisRequest };
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                AiUsage.RecordAnswer(serviceName, text);
            if (response.IsSuccessStatusCode)
                return SearchAnswer(text);
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity or HttpStatusCode.NotFound)
                throw new AiChatException($"{serviceName} couldn't search the web with the model {model}" + (Problem(text) is { } why ? ": " + why : ". Choose another in Settings > AI Engine."));
            throw Failure(response.StatusCode, Problem(text));
        }
    }

    /// <summary>The text of a Responses answer: every output_text part of its message items, joined.</summary>
    internal static string? SearchAnswer(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array)
                return null;
            var sb = new StringBuilder();
            foreach (var item in output.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("type", out var type) || type.GetString() != "message"
                    || !item.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var part in content.EnumerateArray())
                {
                    if (part.ValueKind == JsonValueKind.Object && part.TryGetProperty("type", out var kind) && kind.GetString() == "output_text"
                        && part.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
                        sb.Append(t.GetString());
                }
            }
            return sb.Length == 0 ? null : sb.ToString();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The picture in an answer: {"data":[{"b64_json":"..."}]}. Null when there is none.</summary>
    internal static byte[]? Picture(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0
                || !data[0].TryGetProperty("b64_json", out var b64) || b64.ValueKind != JsonValueKind.String)
                return null;
            var text = b64.GetString()!;
            // Some services send a data address ("data:image/png;base64,....") in place of the bare text.
            var comma = text.StartsWith("data:", StringComparison.Ordinal) ? text.IndexOf(',', StringComparison.Ordinal) : -1;
            return Convert.FromBase64String(comma >= 0 ? text[(comma + 1)..] : text);
        }
        catch (Exception e) when (e is JsonException or FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// A failed answer as an exception. "Too many requests" is a wait, unless the service says the account is out
    /// of credit (OpenAI answers both with the same code), which waiting won't cure. A fault at the service's end is this request only.
    /// </summary>
    private AiChatException Failure(HttpStatusCode status, string? problem)
    {
        var outOfCredit = problem is not null && (problem.Contains("quota", StringComparison.OrdinalIgnoreCase)
            || problem.Contains("billing", StringComparison.OrdinalIgnoreCase) || problem.Contains("credit", StringComparison.OrdinalIgnoreCase));
        if (status == HttpStatusCode.TooManyRequests && outOfCredit)
            return new AiChatException($"Your {serviceName} account has no credit left, or has reached its spending limit: {problem}");
        return new AiChatException(Explain(status, problem))
        {
            Kind = status == HttpStatusCode.TooManyRequests ? AiFailure.Busy : (int)status >= 500 ? AiFailure.ThisRequest : AiFailure.Setup,
        };
    }

    private string Explain(HttpStatusCode status, string? problem) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => $"{serviceName} refused the API key. Check it in Settings > AI Engine.",
        HttpStatusCode.NotFound => $"{serviceName} doesn't know the model {model}. Choose another in Settings > AI Engine.",
        HttpStatusCode.PaymentRequired => $"Your {serviceName} account has no credit left.",
        HttpStatusCode.TooManyRequests => $"{serviceName} is busy, or your account has reached its limit. Try again in a minute.",
        _ => $"{serviceName} couldn't answer ({(int)status})" + (problem is null ? "." : ": " + problem),
    };

    /// <summary>The service's own words for what went wrong, shortened.</summary>
    internal static string? Problem(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0 ? doc.RootElement[0] : doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error))
            {
                var message = error.ValueKind == JsonValueKind.String ? error.GetString()
                    : error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                if (!string.IsNullOrWhiteSpace(message))
                    return message.Length > 200 ? message[..200] + "…" : message;
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }

    /// <summary>The JSON object inside a chat answer, whatever the model wrapped around it.</summary>
    internal static string? Answer(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0
                || !choices[0].TryGetProperty("message", out var message) || !message.TryGetProperty("content", out var content))
                return null;
            string? text = content.ValueKind switch
            {
                JsonValueKind.String => content.GetString(),
                // Some services answer in parts.
                JsonValueKind.Array => string.Concat(content.EnumerateArray()
                    .Select(p => p.ValueKind == JsonValueKind.Object && p.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null)),
                _ => null,
            };
            if (text is null)
                return null;
            // Thinking models may put their reasoning first, in tags; the answer follows it.
            var thought = text.LastIndexOf("</think>", StringComparison.OrdinalIgnoreCase);
            if (thought >= 0)
                text = text[(thought + "</think>".Length)..];
            var start = text.IndexOf('{');
            var end = text.LastIndexOf('}');
            return start >= 0 && end > start ? text[start..(end + 1)] : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The models the service offers this key, by id, for the user to choose from.</summary>
    public async Task<IReadOnlyList<string>> ModelsAsync(CancellationToken ct) =>
        (await ModelInfosAsync(ct).ConfigureAwait(false)).Select(m => m.Id).ToList();

    /// <summary>The models the service offers this key, with what it says about each (OpenRouter gives prices).</summary>
    public async Task<IReadOnlyList<AiModelInfo>> ModelInfosAsync(CancellationToken ct)
    {
        var uri = Endpoint(baseUrl, "/models") ?? throw BadAddress();
        HttpResponseMessage response;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var request = Request(HttpMethod.Get, uri);
            response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new AiChatException($"Couldn't reach {serviceName}. Check the address and your connection.", e);
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new AiChatException(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? $"{serviceName} refused the API key."
                    : $"{serviceName} couldn't list its models ({(int)response.StatusCode}). You can still type a model's name.");
            return ModelGuide.ParseModelInfos(text);
        }
    }

    internal static IReadOnlyList<string> ParseModels(string body) =>
        ParseAllModels(body).Where(id => !NotChat.Any(word => id.Contains(word, StringComparison.OrdinalIgnoreCase))).ToList();

    /// <summary>The models the service offers this key that listen, speak or make pictures, for the user to choose from.</summary>
    public async Task<OtherModels> OtherModelsAsync(CancellationToken ct)
    {
        var uri = Endpoint(baseUrl, "/models") ?? throw BadAddress();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var request = Request(HttpMethod.Get, uri);
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new AiChatException($"{serviceName} couldn't list its models ({(int)response.StatusCode}).");
            return OtherModels.From(ParseAllModels(text));
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new AiChatException($"Couldn't reach {serviceName}. Check the address and your connection.", e);
        }
    }

    /// <summary>Every model in a service's answer to /models, whatever it is for.</summary>
    internal static IReadOnlyList<string> ParseAllModels(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var list = root.ValueKind == JsonValueKind.Array ? root
                : root.ValueKind != JsonValueKind.Object ? default
                : root.TryGetProperty("data", out var data) ? data
                : root.TryGetProperty("models", out var models) ? models : default;
            if (list.ValueKind != JsonValueKind.Array)
                return [];
            return list.EnumerateArray()
                .Select(m => m.ValueKind == JsonValueKind.Object && (m.TryGetProperty("id", out var id) || m.TryGetProperty("name", out id))
                    && id.ValueKind == JsonValueKind.String ? id.GetString() : null)
                .OfType<string>()
                // Gemini lists its models as "models/name"; the chat call takes the bare name.
                .Select(id => id.StartsWith("models/", StringComparison.Ordinal) ? id["models/".Length..] : id)
                .Where(id => id.Length > 0)
                .Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // Models that make pictures, sound or search indexes can't write a list.
    private static readonly string[] NotChat = ["embedding", "embed-", "whisper", "tts", "dall-e", "image", "imagen", "moderation", "audio", "realtime", "transcribe", "veo", "sora", "rerank", "aqa"];
}

/// <summary>A service's models that aren't for chat, sorted by what they do from their names.</summary>
public sealed record OtherModels(IReadOnlyList<string> Listen, IReadOnlyList<string> Speak, IReadOnlyList<string> Picture)
{
    /// <summary>OpenAI's voices. The service has no call that lists them.</summary>
    public static IReadOnlyList<string> Voices { get; } =
        ["alloy", "ash", "ballad", "cedar", "coral", "echo", "fable", "marin", "nova", "onyx", "sage", "shimmer", "verse"];

    public static OtherModels From(IEnumerable<string> ids)
    {
        var all = ids.ToList();
        bool Has(string id, params string[] words) => words.Any(w => id.Contains(w, StringComparison.OrdinalIgnoreCase));
        return new OtherModels(
            all.Where(id => Has(id, "transcribe", "whisper")).ToList(),
            all.Where(id => Has(id, "tts")).ToList(),
            all.Where(id => Has(id, "image", "dall-e", "imagen") && !Has(id, "embed")).ToList());
    }

    /// <summary>What a drop-down offers: the service's list, or the usual names when it gave none, always with what is chosen now.</summary>
    public static IReadOnlyList<string> Choices(IReadOnlyList<string>? found, string? chosen, params string[] usual)
    {
        var list = (found is { Count: > 0 } ? found : usual).ToList();
        if (!string.IsNullOrWhiteSpace(chosen) && !list.Contains(chosen.Trim(), StringComparer.Ordinal))
            list.Insert(0, chosen.Trim());
        return list;
    }
}

/// <summary>Writes intelligent lists with an OpenAI-compatible service.</summary>
public sealed class OpenAiListWriter(OpenAiChat chat) : IListWriter
{
    public string Name => chat.Name;

    public async Task<GameListRules> WriteAsync(string prompt, ListContext context, CancellationToken ct)
    {
        try
        {
            var json = await chat.AskAsync(ListPrompt.System(context), prompt, "game_list", ListPrompt.Schema, 0, ct).ConfigureAwait(false);
            return ListPrompt.Fix(ListPrompt.Parse(json), context);
        }
        catch (AiChatException e)
        {
            throw new ListWriterException(e.Message, e);
        }
    }
}

/// <summary>Designs themes with an OpenAI-compatible service.</summary>
public sealed class OpenAiThemeDesigner(OpenAiChat chat) : IThemeDesigner
{
    public string Name => chat.Name;

    public async Task<ThemeDesign> DesignAsync(string request, Theme theme, bool bigScreen, IReadOnlyList<DesignTurn> earlier, CancellationToken ct)
    {
        try
        {
            return ThemeDesignPrompt.Parse(await chat.AskAsync(ThemeDesignPrompt.System(theme, bigScreen, earlier), request, "theme_design",
                ThemeDesignPrompt.Schema, 0.4, ct).ConfigureAwait(false));
        }
        catch (AiChatException e)
        {
            throw new ThemeDesignException(e.Message, e);
        }
    }
}
