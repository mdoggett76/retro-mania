using System.Diagnostics;
using RetroMania.Core.Collections;
using RetroMania.Core.Data;
using RetroMania.Core.Library;
using RetroMania.Core.Metadata;
using Xunit.Abstractions;

namespace RetroMania.Tests;

/// <summary>Unpacks a real C64 Dreams download and imports it into a copy of a library. Only runs with RM_C64D_SRC and RM_C64D_DEST set.</summary>
public class C64DreamsLiveTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Real_download_unpacks_and_imports()
    {
        var src = Environment.GetEnvironmentVariable("RM_C64D_SRC");
        var dest = Environment.GetEnvironmentVariable("RM_C64D_DEST");
        if (src is null || dest is null)
            return;
        var source = C64Dreams.Find(src) ?? throw new InvalidOperationException("not found");
        var clock = Stopwatch.StartNew();
        var last = "";
        var progress = new SyncProgress(p =>
        {
            if (p.Text != last)
                Console.WriteLine($"{clock.Elapsed:hh\\:mm\\:ss} {p.Text}");
            last = p.Text;
        });
        await C64Dreams.InstallAsync(source, dest, SevenZip.Find(null), progress, default);
        output.WriteLine($"Unpacked in {clock.Elapsed}");

        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        clock.Restart();
        var result = C64Dreams.Import(db, new ImageStore(new AppPaths(tmp.Path)), dest, MediaType.All, progress, default);
        output.WriteLine($"Imported in {clock.Elapsed}: added {result.Added}, with artwork {result.WithArtwork}, problems {result.Problems.Count}");
        foreach (var p in result.Problems.Take(20))
            output.WriteLine("  " + p);
        var types = db.GetMediaTypesByGame().Values.SelectMany(t => t).GroupBy(t => t).Select(g => $"{g.Key} {g.Count()}");
        output.WriteLine(string.Join(", ", types));
    }

    private sealed class SyncProgress(Action<CollectionProgress> report) : IProgress<CollectionProgress>
    {
        public void Report(CollectionProgress value) => report(value);
    }
}
