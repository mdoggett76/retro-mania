using RetroMania.Core.Ai;

namespace RetroMania.Tests;

/// <summary>The sink is shared by the whole process, so these tests run one at a time.</summary>
[Collection("AiUsage")]
public class AiUsageTests
{
    private static async Task<List<AiUsageLine>> Collect(Func<Task> work)
    {
        var seen = new List<AiUsageLine>();
        var before = AiUsage.Sink;
        // Other tests' requests are counted too while this sink is in place: only this test's marker engine is kept.
        AiUsage.Sink = l =>
        {
            lock (seen)
                seen.Add(l);
        };
        try
        {
            await work();
        }
        finally
        {
            AiUsage.Sink = before;
        }
        return seen.Where(l => l.Engine.StartsWith("Test", StringComparison.Ordinal)).ToList();
    }

    [Fact]
    public async Task A_request_is_counted_against_the_job_named_before_it()
    {
        static async Task Journey()
        {
            AiUsage.Begin(AiUsage.Journeys);
            await Task.Yield();
            AiUsage.Record("Test Claude", 1200, 300);
        }
        var seen = await Collect(async () =>
        {
            await Journey();
            // The job ended with the method that named it.
            AiUsage.Record("Test Claude", 5, 5);
        });

        Assert.Equal([(AiUsage.Journeys, 1200L, 300L), (AiUsage.Other, 5L, 5L)], seen.Select(l => (l.Job, l.TokensIn, l.TokensOut)));
    }

    [Fact]
    public async Task Token_counts_are_read_from_each_services_own_answer()
    {
        var seen = await Collect(() =>
        {
            AiUsage.RecordAnswer("Test OpenAI", """{"choices":[],"usage":{"prompt_tokens":900,"completion_tokens":120}}""");
            AiUsage.RecordAnswer("Test Responses", """{"output":[],"usage":{"input_tokens":4000,"output_tokens":250}}""");
            AiUsage.RecordAnswer("Test Ollama", """{"message":{"content":"{}"},"prompt_eval_count":700,"eval_count":80}""");
            AiUsage.RecordAnswer("Test Picture", """{"data":[{"b64_json":"AA=="}]}""", pictures: 1);
            return Task.CompletedTask;
        });

        Assert.Equal([(900L, 120L, 0), (4000L, 250L, 0), (700L, 80L, 0), (0L, 0L, 1)], seen.Select(l => (l.TokensIn, l.TokensOut, l.Pictures)));
    }

    [Fact]
    public void A_months_counts_add_up_and_read_in_words()
    {
        var json = AiUsage.Add(null, new AiUsageLine { Job = AiUsage.Covers, Engine = "OpenAI", Requests = 1, Pictures = 1 });
        json = AiUsage.Add(json, new AiUsageLine { Job = AiUsage.Covers, Engine = "OpenAI", Requests = 1, Pictures = 1 });
        json = AiUsage.Add(json, new AiUsageLine { Job = AiUsage.Assistant, Engine = "Claude", Requests = 1, TokensIn = 2500, TokensOut = 400 });

        var lines = AiUsage.Describe(AiUsage.Read(json));

        Assert.Equal(2, lines.Count);
        Assert.Equal($"Virtual Assistant with Claude: 1 request, {2500:N0} tokens read, {400:N0} written", lines[0]);
        Assert.Equal("Covers with OpenAI: 2 requests, 2 pictures", lines[1]);
        Assert.Equal("ai.usage.2026-12", AiUsage.Key(new DateTime(2026, 12, 28)));
        Assert.Empty(AiUsage.Read("not json"));
    }
}
