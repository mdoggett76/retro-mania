using RetroMania.Core.Platforms;

namespace RetroMania.Tests;

public class MachineTests
{
    [Fact]
    public void Every_platform_has_machine_facts()
    {
        foreach (var p in PlatformCatalog.All)
        {
            var facts = Machines.For(p.Id);
            Assert.NotNull(facts);
            Assert.False(string.IsNullOrWhiteSpace(facts.Years));
            Assert.False(string.IsNullOrWhiteSpace(facts.CreatedBy));
            Assert.False(string.IsNullOrWhiteSpace(facts.GamesReleased));
        }
    }

    [Fact]
    public void Credits_and_extracts_are_tidied()
    {
        Assert.Equal("Evan-Amos", Machines.PlainText("<a href=\"//commons.wikimedia.org/wiki/User:Evan-Amos\">Evan-Amos</a>"));
        Assert.Equal("The Game Boy is a handheld.", Machines.Tidy("The Game Boy ( ) is  a handheld."));
    }

    [Fact]
    public async Task Live_download_of_every_machine()
    {
        if (Environment.GetEnvironmentVariable("RM_LIVE") != "1")
            return;
        var folder = Environment.GetEnvironmentVariable("RM_OUT") ?? Path.Combine(Path.GetTempPath(), "rm-machines");
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RetroMania/1.8.0 (+https://github.com/mdoggett76/retro-mania)");
        var machines = new Machines(http, folder);
        var failed = new List<string>();
        foreach (var p in PlatformCatalog.All)
        {
            if (!await machines.EnsureAsync(p.Id))
                failed.Add(p.Id);
            else
                Assert.False(string.IsNullOrWhiteSpace(machines.Details(p.Id)!.Description), p.Id);
        }
        Assert.Empty(failed);
    }
}
