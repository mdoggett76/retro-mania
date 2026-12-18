using RetroMania.Core.Collections;
using RetroMania.Core.Data;
using RetroMania.Core.Library;
using RetroMania.Core.Metadata;
using Xunit.Abstractions;

namespace RetroMania.Tests;

/// <summary>A run against a real eXoDOS download. Skipped unless RM_EXO_SRC and RM_EXO_DEST are set.</summary>
public class ExoDosLiveTests(ITestOutputHelper output)
{
    [Fact]
    public async Task A_real_download_is_set_up_and_imported()
    {
        if (Environment.GetEnvironmentVariable("RM_EXO_SRC") is not { } src || Environment.GetEnvironmentVariable("RM_EXO_DEST") is not { } dest)
            return;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var progress = new Progress<CollectionProgress>(p => { });
        await ExoDos.InstallAsync(ExoDos.Find(src)!, dest, ExoDosGames.Copy, progress, default);
        output.WriteLine($"installed in {clock.Elapsed}");
        var data = Path.GetDirectoryName(dest)!;
        var db = new LibraryDatabase(Path.Combine(data, "trial.db"));
        var result = ExoDos.Import(db, new ImageStore(new AppPaths(data)), dest, MediaType.All, progress, default);
        output.WriteLine($"added {result.Added}, art {result.WithArtwork}, problems {result.Problems.Count}, in {clock.Elapsed}");
        foreach (var p in result.Problems.Take(5))
            output.WriteLine(p);
        var counts = db.QueryGames(new GameQuery()).SelectMany(g => db.GetMedia(g.Id)).GroupBy(m => m.Type).Select(g => $"{g.Key} {g.Count()}");
        output.WriteLine(string.Join(", ", counts));
    }

    [Fact]
    public async Task A_game_is_fetched_and_unpacked_the_first_time()
    {
        if (Environment.GetEnvironmentVariable("RM_EXO_DEST") is not { } dest || Environment.GetEnvironmentVariable("RM_EXO_PLAY") is not { } script)
            return;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var last = "";
        await ExoDos.EnsureInstalledAsync(Path.Combine(dest, script), default, new Progress<string>(s => last = s));
        output.WriteLine($"ready in {clock.Elapsed}; last status: {last}");
    }
}
