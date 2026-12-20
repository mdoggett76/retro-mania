using System.Text.Json;
using RetroMania.Core.Ai;

namespace RetroMania.Tests;

public class ModelGuideTests
{
    [Fact]
    public void Every_offered_model_has_its_pros_and_cons()
    {
        Assert.Equal(ModelGuide.DefaultOllama, ModelGuide.Ollama[0].Id);
        Assert.Equal(ModelGuide.DefaultClaude, ModelGuide.Claude[0].Id);
        Assert.All(ModelGuide.Ollama.Concat(ModelGuide.Claude), m => Assert.False(string.IsNullOrWhiteSpace(m.Note)));
        Assert.Contains("5.2 GB", ModelGuide.DescribeOllama("qwen3:8b"));
        Assert.Contains("2.5 GB", ModelGuide.DescribeOllama("phi4-mini:latest"));
        Assert.Contains("added to Ollama yourself", ModelGuide.DescribeOllama("somebody/else:1b"));
    }

    [Fact]
    public void A_services_models_are_described_from_its_prices_and_their_names()
    {
        var infos = ModelGuide.ParseModelInfos("""
            {"data":[
              {"id":"maker/big-pro","name":"Big Pro","context_length":200000,"pricing":{"prompt":"0.000005","completion":"0.00004"}},
              {"id":"maker/tiny-mini:free","pricing":{"prompt":"0","completion":"0"}},
              {"id":"plain-model"}]}
            """);
        Assert.Equal(["maker/big-pro", "maker/tiny-mini:free", "plain-model"], infos.Select(i => i.Id));
        Assert.Equal(5, infos[0].InPrice!.Value, 3);
        Assert.Equal(40, infos[0].OutPrice!.Value, 3);

        var big = ModelGuide.Describe(infos[0]);
        Assert.Contains("$5 for a million tokens read and $40 written", big);
        Assert.Contains("large model", big);
        var free = ModelGuide.Describe(infos[1]);
        Assert.Contains("Free to use", free);
        Assert.Contains("small, fast model", free);
        Assert.Contains("general-purpose", ModelGuide.Describe(infos[2]));
        Assert.Contains("preview", ModelGuide.Describe(new AiModelInfo("thing-2-preview")));
    }

    [Fact]
    public void Only_Ollamas_own_release_download_is_taken()
    {
        using var good = JsonDocument.Parse("""
            {"tag_name":"v1.2.3","assets":[
              {"name":"OllamaSetup.exe","size":5,"browser_download_url":"https://github.com/ollama/ollama/releases/download/v1.2.3/OllamaSetup.exe"},
              {"name":"ollama-windows-amd64.zip","size":1800000000,"browser_download_url":"https://github.com/ollama/ollama/releases/download/v1.2.3/ollama-windows-amd64.zip"}]}
            """);
        var found = OllamaLocal.ParseRelease(good.RootElement);
        Assert.NotNull(found);
        Assert.Equal("1.2.3", found.Value.Version);
        Assert.Equal(1_800_000_000, found.Value.Size);
        Assert.EndsWith("/ollama-windows-amd64.zip", found.Value.Url);

        using var elsewhere = JsonDocument.Parse("""
            {"tag_name":"v1","assets":[{"name":"ollama-windows-amd64.zip","size":1,"browser_download_url":"https://example.com/ollama-windows-amd64.zip"}]}
            """);
        Assert.Null(OllamaLocal.ParseRelease(elsewhere.RootElement));
    }

    [Fact]
    public async Task With_no_copy_of_its_own_and_nothing_answering_there_is_nothing_to_start()
    {
        var folder = Path.Combine(Path.GetTempPath(), "rm-ollama-" + Guid.NewGuid().ToString("N"));
        using var http = new HttpClient();
        // A port nothing listens on.
        using var ollama = new OllamaLocal(http, folder, folder, "http://127.0.0.1:9");
        Assert.False(ollama.IsInstalled);
        Assert.Equal(0, ollama.UsedBytes());
        Assert.False(await ollama.EnsureRunningAsync(CancellationToken.None));
        Assert.False(Directory.Exists(folder));
    }
}
