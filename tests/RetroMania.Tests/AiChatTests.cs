using System.Net;
using System.Text.Json;
using Mania.Common.Ai;
using RetroMania.Core.Ai;
using RetroMania.Core.Lists;

namespace RetroMania.Tests;

public class AiChatTests
{
    /// <summary>Answers each request from a script, and keeps what was asked.</summary>
    private sealed class Script(params (HttpStatusCode Status, string Body)[] answers) : HttpMessageHandler
    {
        private int _next;

        public List<(Uri Uri, string? Key, string Body)> Asked { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add((request.RequestUri!, request.Headers.Authorization?.Parameter,
                request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
            var (status, body) = answers[Math.Min(_next++, answers.Length - 1)];
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }

    private const string Rules = """
        {"name":"Nineties platformers","summary":"Platform games from the 1990s","platforms":["snes"],"exclude_platforms":[],
         "groups":[{"field":"genre","terms":["platform"]}],"exclude_terms":[],"year_from":1990,"year_to":1999,
         "min_players":null,"favourites_only":false,"played":"any"}
        """;

    private static string Reply(string content) =>
        JsonSerializer.Serialize(new { choices = new[] { new { message = new { role = "assistant", content } } } });

    private static readonly ListContext Context = new([new ListPlatform("snes", "Super Nintendo", "Nintendo", 10)], ["Platform"]);

    [Fact]
    public async Task A_list_is_written_through_an_OpenAI_compatible_service()
    {
        var script = new Script((HttpStatusCode.OK, Reply(Rules)));
        var chat = new OpenAiChat(new HttpClient(script), "OpenAI", "https://api.example.com/v1/", " secret ", "some-model");
        var rules = await new OpenAiListWriter(chat).WriteAsync("platform games from the 1990s", Context, CancellationToken.None);

        Assert.Equal(("Nineties platformers", 1990, 1999), (rules.Name, rules.YearFrom, rules.YearTo));
        Assert.Equal(["snes"], rules.Platforms);
        var asked = Assert.Single(script.Asked);
        Assert.Equal("https://api.example.com/v1/chat/completions", asked.Uri.ToString());
        Assert.Equal("secret", asked.Key);
        using var body = JsonDocument.Parse(asked.Body);
        Assert.Equal("some-model", body.RootElement.GetProperty("model").GetString());
        Assert.Equal("json_schema", body.RootElement.GetProperty("response_format").GetProperty("type").GetString());
        // Nothing is said about temperature unless one is wanted, as some models refuse it.
        Assert.False(body.RootElement.TryGetProperty("temperature", out _));
    }

    [Fact]
    public async Task A_service_that_refuses_the_strict_form_is_asked_more_loosely()
    {
        var refused = """{"error":{"message":"response_format json_schema is not supported"}}""";
        var script = new Script((HttpStatusCode.BadRequest, refused), (HttpStatusCode.BadRequest, refused),
            (HttpStatusCode.OK, Reply("<think>hmm {not this}</think>Here you go:\n```json\n" + Rules + "\n```")));
        var chat = new OpenAiChat(new HttpClient(script), "Local", "http://localhost:1234/v1", null, "m");
        var rules = await new OpenAiListWriter(chat).WriteAsync("platform games", Context, CancellationToken.None);

        Assert.Equal("Nineties platformers", rules.Name);
        Assert.Equal(3, script.Asked.Count);
        Assert.Null(script.Asked[0].Key);
        Assert.Contains("json_object", script.Asked[1].Body);
        Assert.DoesNotContain("response_format", script.Asked[2].Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "refused the API key")]
    [InlineData(HttpStatusCode.NotFound, "doesn't know the model")]
    [InlineData(HttpStatusCode.TooManyRequests, "busy")]
    [InlineData(HttpStatusCode.PaymentRequired, "no credit")]
    public async Task What_went_wrong_is_said_plainly(HttpStatusCode status, string expected)
    {
        var chat = new OpenAiChat(new HttpClient(new Script((status, "{}"))), "OpenAI", "https://api.example.com/v1", "k", "m");
        var e = await Assert.ThrowsAsync<ListWriterException>(() => new OpenAiListWriter(chat).WriteAsync("x", Context, CancellationToken.None));
        Assert.Contains(expected, e.Message);
    }
}
