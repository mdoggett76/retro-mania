using System.Net;
using System.Text.Json;
using Mania.Common.Ai;
using RetroMania.Core.Ai;
using RetroMania.Core.Companion;
using SkiaSharp;

namespace RetroMania.Tests;

public class ScreenHelpTests
{
    private static string Picture(string folder, int width, int height, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(format, 90);
        var path = Path.Combine(folder, "shot." + format.ToString().ToLowerInvariant());
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private sealed class FakeAi(string answer) : IAiJson
    {
        public string Name => "Fake";
        public (string System, string User, int Bytes)? Seen { get; private set; }

        public Task<string> AskAsync(string system, string user, string schemaName, string schema, CancellationToken ct) => Task.FromResult(answer);

        public Task<string> AskAsync(string system, string user, byte[] png, string schemaName, string schema, CancellationToken ct)
        {
            Seen = (system, user, png.Length);
            return Task.FromResult(answer);
        }
    }

    private sealed class WordsOnly : IAiJson
    {
        public string Name => "Words";

        public Task<string> AskAsync(string system, string user, string schemaName, string schema, CancellationToken ct) => Task.FromResult("{}");
    }

    private sealed class Web(string reply) : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply) };
        }
    }

    [Fact]
    public void A_big_picture_is_made_smaller_and_any_kind_becomes_a_png()
    {
        using var tmp = new TempDir();
        var png = ScreenHelp.Prepare(Picture(tmp.Path, 3840, 2160, SKEncodedImageFormat.Jpeg))!;
        using var read = SKBitmap.Decode(png);

        Assert.Equal((1280, 720), (read.Width, read.Height));
        Assert.Equal(0x89, png[0]);
        using var small = SKBitmap.Decode(ScreenHelp.Prepare(Picture(tmp.Path, 320, 240, SKEncodedImageFormat.Png))!);
        Assert.Equal((320, 240), (small.Width, small.Height));
        File.WriteAllText(Path.Combine(tmp.Path, "not.png"), "words");
        Assert.Null(ScreenHelp.Prepare(Path.Combine(tmp.Path, "not.png")));
    }

    [Fact]
    public async Task The_ai_is_shown_the_picture_and_told_the_game()
    {
        var ai = new FakeAi("""{"answer":" Push the block onto the switch. "}""");

        var text = await ScreenHelp.AskAsync(ai, "Jump Kid", "Mega Drive", "  ", [1, 2, 3], CancellationToken.None);

        Assert.Equal("Push the block onto the switch.", text);
        Assert.Contains("\"Jump Kid\" on the Mega Drive", ai.Seen!.Value.System, StringComparison.Ordinal);
        Assert.Equal((ScreenHelp.DefaultQuestion, 3), (ai.Seen.Value.User, ai.Seen.Value.Bytes));
        await Assert.ThrowsAsync<AiChatException>(() => ScreenHelp.AskAsync(new FakeAi("{}"), "Jump Kid", "Mega Drive", "?", [1], CancellationToken.None));
    }

    [Fact]
    public async Task An_engine_that_cannot_take_pictures_says_so()
    {
        var e = await Assert.ThrowsAsync<AiChatException>(() => ScreenHelp.AskAsync(new WordsOnly(), "Jump Kid", "Mega Drive", "?", [1], CancellationToken.None));
        Assert.Contains("can't look at pictures", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenAi_style_services_get_the_picture_as_a_part_of_the_message()
    {
        var web = new Web("""{"choices":[{"message":{"content":"{\"answer\":\"ok\"}"}}],"usage":{"prompt_tokens":5,"completion_tokens":2}}""");
        var chat = new OpenAiChat(new HttpClient(web), "OpenAI", "https://api.openai.com/v1", "k", "gpt");

        await new OpenAiJson(chat).AskAsync("sys", "what now?", [1, 2, 3], "screen_help", """{"type":"object"}""", CancellationToken.None);

        using var doc = JsonDocument.Parse(web.Body!);
        var parts = doc.RootElement.GetProperty("messages")[1].GetProperty("content");
        Assert.Equal("data:image/png;base64,AQID", parts[0].GetProperty("image_url").GetProperty("url").GetString());
        Assert.Equal("what now?", parts[1].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Ollama_gets_the_picture_in_the_users_message()
    {
        var web = new Web("""{"message":{"content":"{\"answer\":\"ok\"}"},"prompt_eval_count":5,"eval_count":2}""");

        await new OllamaJson(new HttpClient(web), "gemma3:4b").AskAsync("sys", "what now?", [1, 2, 3], "screen_help", """{"type":"object"}""", CancellationToken.None);

        using var doc = JsonDocument.Parse(web.Body!);
        Assert.Equal("AQID", doc.RootElement.GetProperty("messages")[1].GetProperty("images")[0].GetString());
    }
}
