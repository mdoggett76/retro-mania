using System.Diagnostics;
using RetroMania.Core.Data;
using RetroMania.Core.Library;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Emulators;

public sealed record PlayResult(TimeSpan Duration, string Emulator);

/// <summary>Chooses the emulator for a game, starts it, waits for it to close and records play time.</summary>
public sealed class GameLauncher(LibraryDatabase db, RootResolver roots, Func<RetroArchAdapter?> retroArch)
{
    /// <summary>Real paths of a game's files, in disc order. Throws if its disk is unplugged.</summary>
    public IReadOnlyList<string> ResolveFiles(GameRecord game)
    {
        var files = db.GetFiles(game.Id);
        if (files.Count == 0)
            throw new LaunchException($"{game.Title} has no files in the library.");
        var paths = new List<string>();
        foreach (var f in files)
        {
            var p = roots.Resolve(f) ?? throw new LaunchException(
                $"The drive that holds {game.Title} is not connected. Plug it in and try again.");
            if (!File.Exists(p))
                throw new LaunchException($"{p} is missing. It may have been moved or deleted.");
            paths.Add(p);
        }
        return paths;
    }

    public LaunchPlan Plan(GameRecord game, int? stateSlot = null)
    {
        var platform = PlatformCatalog.Find(game.PlatformId)
            ?? throw new LaunchException($"Unknown platform '{game.PlatformId}'.");
        var paths = ResolveFiles(game);

        if (paths[0].EndsWith(".rp9", StringComparison.OrdinalIgnoreCase))
            return RetroPlatformAdapter.Plan(platform.Id, paths[0]);

        return platform.Emulator switch
        {
            EmulatorKind.RetroArch => (retroArch() ?? throw new LaunchException("RetroArch is not set up. Choose its folder in Settings."))
                .Plan(platform, paths, PlaylistStem(game), game.Core, stateSlot),
            EmulatorKind.Mame => throw new LaunchException("Arcade games arrive with standalone MAME in Phase 4."),
            _ => throw new LaunchException($"{platform.Emulator} support arrives in Phase 3."),
        };
    }

    /// <summary>Which emulator would run the game, without writing anything. Throws <see cref="LaunchException"/> when none can.</summary>
    public string Describe(GameRecord game)
    {
        var platform = PlatformCatalog.Find(game.PlatformId)
            ?? throw new LaunchException($"Unknown platform '{game.PlatformId}'.");
        var files = db.GetFiles(game.Id);
        if (files.Count > 0 && files[0].RelativePath.EndsWith(".rp9", StringComparison.OrdinalIgnoreCase))
            return platform.Id == "c64" ? "C64 Forever" : "Amiga Forever";
        switch (platform.Emulator)
        {
            case EmulatorKind.RetroArch:
                var ra = retroArch() ?? throw new LaunchException("RetroArch is not set up. Choose its folder in Settings.");
                var core = ra.ChooseCore(platform, game.Core)
                    ?? throw new LaunchException($"No RetroArch core for {platform.Name} is installed ({string.Join(", ", platform.Cores)}).");
                return $"{RetroArchAdapter.Name} · {ra.CoreDisplayName(core)}";
            case EmulatorKind.Mame:
                throw new LaunchException("Arcade games arrive with standalone MAME in Phase 4.");
            default:
                throw new LaunchException($"{platform.Emulator} support arrives in Phase 3.");
        }
    }

    /// <summary>Where this game's save states are, without launching it.</summary>
    public IReadOnlyList<SaveState> GetSaveStates(GameRecord game)
    {
        try
        {
            var platform = PlatformCatalog.Find(game.PlatformId);
            if (platform is null || platform.Emulator != EmulatorKind.RetroArch || retroArch() is not { } ra)
                return [];
            var files = db.GetFiles(game.Id);
            if (files.Count == 0 || files[0].RelativePath.EndsWith(".rp9", StringComparison.OrdinalIgnoreCase))
                return [];
            var core = ra.ChooseCore(platform, game.Core);
            if (core is null)
                return [];
            var stem = files.Count > 1 ? PlaylistStem(game) : Path.GetFileNameWithoutExtension(files[0].RelativePath);
            return RetroArchAdapter.ListStates(Path.Combine(StatesRoot(ra), ra.CoreDisplayName(core)), stem);
        }
        catch (IOException)
        {
            return [];
        }
    }

    private static string StatesRoot(RetroArchAdapter ra) => ra.SaveStatesFolder;

    /// <summary>Starts the game and completes when the emulator exits.</summary>
    public async Task<PlayResult> PlayAsync(GameRecord game, int? stateSlot = null, CancellationToken ct = default)
    {
        var plan = Plan(game, stateSlot);
        var started = DateTime.UtcNow;
        var clock = Stopwatch.StartNew();
        using var process = Process.Start(plan.StartInfo) ?? throw new LaunchException($"{plan.EmulatorName} did not start.");
        await process.WaitForExitAsync(ct);
        clock.Stop();

        // Ignore instant exits (a crash or a missing BIOS) so they don't count as play.
        if (clock.Elapsed > TimeSpan.FromSeconds(5))
            db.RecordPlay(game.Id, started, (int)clock.Elapsed.TotalSeconds, plan.EmulatorName);
        return new PlayResult(clock.Elapsed, plan.EmulatorName);
    }

    /// <summary>Stable, readable name for a multi-disc playlist, which also names its save states.</summary>
    public static string PlaylistStem(GameRecord game)
    {
        var safe = new string(game.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim();
        return $"{safe} [{game.Id}]";
    }
}
