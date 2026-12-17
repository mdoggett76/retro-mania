using System.Diagnostics;
using RetroMania.Core.Data;
using RetroMania.Core.Metadata;
using RetroMania.Core.Platforms;
using Xunit.Abstractions;

namespace RetroMania.Tests;

/// <summary>Measures how much of a real library a real media folder covers. Only runs with RM_LOCAL_DIR and RM_DB set. Reads only.</summary>
public class LocalMediaLiveTests(ITestOutputHelper output)
{
    [Fact]
    public void Coverage_of_a_real_library()
    {
        var dir = Environment.GetEnvironmentVariable("RM_LOCAL_DIR");
        var dbPath = Environment.GetEnvironmentVariable("RM_DB");
        if (dir is null || dbPath is null)
            return;
        var copy = Path.Combine(Path.GetTempPath(), "rm-coverage.db");
        File.Copy(dbPath, copy, true);
        var db = new LibraryDatabase(copy);
        var local = new LocalMedia();
        var clock = Stopwatch.StartNew();
        var counts = local.Counts(dir);
        output.WriteLine($"Indexed in {clock.Elapsed.TotalSeconds:N0} s: " + string.Join(", ", counts.Select(c => $"{c.Key} {c.Value:N0}")));
        clock.Restart();
        var byPlatform = new Dictionary<string, (int Games, int Any, Dictionary<string, int> Types)>();
        foreach (var (id, platformId) in db.GetGameIds())
        {
            if (PlatformCatalog.Find(platformId) is not { } platform || db.GetGame(id) is not { } game)
                continue;
            var first = db.GetFiles(id).FirstOrDefault();
            var file = platform.Id == "arcade" && game.Serial is { } set ? set + ".zip" : first is null ? null : Path.GetFileName(first.RelativePath);
            var found = local.Find([dir], new LookupRequest(game, platform, file, null, null), "Europe");
            var row = byPlatform.TryGetValue(platformId, out var r0) ? r0 : (Games: 0, Any: 0, Types: new Dictionary<string, int>());
            row.Games++;
            if (found.Count > 0)
                row.Any++;
            foreach (var m in found)
                row.Types[m.Type] = row.Types.GetValueOrDefault(m.Type) + 1;
            byPlatform[platformId] = row;
        }
        output.WriteLine($"Matched in {clock.Elapsed.TotalSeconds:N0} s");
        foreach (var (p, r) in byPlatform.OrderByDescending(x => x.Value.Games))
            output.WriteLine($"{p}: {r.Any:N0} of {r.Games:N0} games; " + string.Join(", ", r.Types.Select(t => $"{t.Key} {t.Value:N0}")));
        SqliteCleanup(copy);
    }

    private static void SqliteCleanup(string file)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var f in new[] { file, file + "-wal", file + "-shm" })
            if (File.Exists(f))
                File.Delete(f);
    }
}
