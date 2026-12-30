using System.Collections.Concurrent;
using System.Diagnostics;
using RetroMania.Core.Data;
using RetroMania.Core.Library;
using RetroMania.Core.Mame;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Emulators;

/// <param name="Note">What to tell the player instead of the play time, when a store was only asked to start or install the game.</param>
public sealed record PlayResult(TimeSpan Duration, string Emulator, string? Note = null);

/// <summary>The emulators Retro Mania can use right now. Each is null when it isn't set up.</summary>
public sealed class EmulatorSet(
    Func<RetroArchAdapter?> retroArch, Func<DolphinAdapter?>? dolphin = null, Func<Pcsx2Adapter?>? pcsx2 = null, Func<MameAdapter?>? mame = null,
    Func<EmulatorKind, StandaloneAdapter?>? standalone = null)
{
    /// <summary>RPCS3, xemu, Xenia, Cemu or Azahar, when it is on this PC.</summary>
    public StandaloneAdapter? Standalone(EmulatorKind kind) => standalone?.Invoke(kind);

    public MameAdapter? Mame => mame?.Invoke();
    public RetroArchAdapter? RetroArch => retroArch();
    public DolphinAdapter? Dolphin => dolphin?.Invoke();
    public Pcsx2Adapter? Pcsx2 => pcsx2?.Invoke();
}

/// <summary>Chooses the emulator for a game, starts it, waits for it to close and records play time.</summary>
public sealed class GameLauncher(LibraryDatabase db, RootResolver roots, EmulatorSet emulators)
{
    private static readonly ConcurrentDictionary<string, string?> DiscIds = new(StringComparer.OrdinalIgnoreCase);

    public GameLauncher(LibraryDatabase db, RootResolver roots, Func<RetroArchAdapter?> retroArch)
        : this(db, roots, new EmulatorSet(retroArch))
    {
    }

    /// <summary>Required BIOS sets that are missing for a platform, by name. Launch stops when any are.</summary>
    public Func<string, IReadOnlyList<string>>? MissingBios { get; set; }

    /// <summary>Extra RetroArch config lines for every launch, such as controller assignments.</summary>
    public Func<IReadOnlyList<string>>? ExtraRetroArchConfig { get; set; }

    /// <summary>RetroArch settings the assistant changed to fix a problem, for this game: they are written last, so they win.</summary>
    public Func<GameRecord, IReadOnlyList<string>>? FixRetroArchConfig { get; set; }

    /// <summary>MAME command-line arguments from fixes the Virtual Assistant made for a game, added last.</summary>
    public Func<GameRecord, IReadOnlyList<string>>? FixMameArgs { get; set; }

    /// <summary>
    /// Extra RetroArch lines for one game, worked out just before it starts (bezels, which may need a
    /// download). Given the game, its platform and its first file's name without extension.
    /// </summary>
    public Func<GameRecord, PlatformInfo, string, CancellationToken, Task<IReadOnlyList<string>>>? GameRetroArchConfig { get; set; }

    /// <summary>
    /// Called just before a MAME game starts, with the game and its set name, so bezel artwork can be put in
    /// MAME's artwork folder first. It never stops the game: any failure is the callee's to swallow.
    /// </summary>
    public Func<GameRecord, string, CancellationToken, Task>? GameMameArtwork { get; set; }

    /// <summary>The PC game stores, for games that are started through a store's app.</summary>
    public Stores.StoreLibrary? Stores { get; set; }

    /// <summary>The monitor Retro Mania is on, as Windows names it (\\.\DISPLAY1), for emulators that take one.</summary>
    public Func<string?>? CurrentScreen { get; set; }

    /// <summary>Raised when an emulator process starts, so the app can watch for the quit combo.</summary>
    public event EventHandler<Process>? EmulatorStarted;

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

    private static PlatformInfo PlatformOf(GameRecord game) =>
        PlatformCatalog.Find(game.PlatformId) ?? throw new LaunchException($"Unknown platform '{game.PlatformId}'.");

    private static bool IsRp9(string path) => path.EndsWith(".rp9", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Which emulator runs the game: the game's own choice, then the platform's default, falling back
    /// to RetroArch when a standalone emulator isn't installed but a core is.
    /// </summary>
    public EmulatorKind ChooseEmulator(GameRecord game)
    {
        var platform = PlatformOf(game);
        var wanted = game.Emulator is { } e && Enum.TryParse<EmulatorKind>(e, true, out var k) ? k : platform.Emulator;
        var ra = emulators.RetroArch;
        bool HasCore() => ra is not null && ra.ChooseCore(platform, game.Core) is not null;
        return wanted switch
        {
            EmulatorKind.Dolphin when emulators.Dolphin is not { IsInstalled: true } && HasCore() => EmulatorKind.RetroArch,
            EmulatorKind.Pcsx2 when emulators.Pcsx2 is not { IsInstalled: true } && HasCore() => EmulatorKind.RetroArch,
            _ => wanted,
        };
    }

    /// <summary>Why a machine's games can't start for want of an emulator, in words; null when they can.</summary>
    public string? EmulatorProblem(PlatformInfo platform)
    {
        var ra = emulators.RetroArch;
        var core = ra is not null && ra.ChooseCore(platform) is not null;
        return platform.Emulator switch
        {
            EmulatorKind.RetroArch when ra is null => "RetroArch isn't set up",
            EmulatorKind.RetroArch when !core => "RetroArch has no core installed for it",
            EmulatorKind.Dolphin when emulators.Dolphin is not { IsInstalled: true } && !core => "Dolphin isn't set up",
            EmulatorKind.Pcsx2 when emulators.Pcsx2 is not { IsInstalled: true } && !core => "PCSX2 isn't set up",
            EmulatorKind.Mame when emulators.Mame is null => "MAME isn't set up",
            var k when StandaloneEmulators.For(k) is { } spec && emulators.Standalone(k) is not { IsInstalled: true } => $"{spec.Name} isn't set up",
            _ => null,
        };
    }

    /// <summary>The emulators that could run this platform, for the per-game choice.</summary>
    public static IReadOnlyList<EmulatorKind> EmulatorsFor(PlatformInfo platform)
    {
        var list = new List<EmulatorKind> { platform.Emulator };
        if (platform.Emulator != EmulatorKind.RetroArch && platform.Cores.Count > 0)
            list.Add(EmulatorKind.RetroArch);
        return list;
    }

    public static string DisplayName(EmulatorKind kind) => kind switch
    {
        EmulatorKind.RetroArch => RetroArchAdapter.Name,
        EmulatorKind.Dolphin => DolphinAdapter.Name,
        EmulatorKind.Pcsx2 => Pcsx2Adapter.Name,
        EmulatorKind.Mame => "MAME",
        EmulatorKind.Rpcs3 or EmulatorKind.Xemu or EmulatorKind.Xenia or EmulatorKind.Cemu or EmulatorKind.Azahar or EmulatorKind.Vita3K => StandaloneEmulators.For(kind)!.Name,
        EmulatorKind.AmigaForever => "Amiga Forever",
        EmulatorKind.C64Forever => "C64 Forever",
        EmulatorKind.C64Dreams => Collections.C64Dreams.EmulatorName,
        EmulatorKind.ExoDos => Collections.ExoDos.EmulatorName,
        EmulatorKind.Store => "The store's app",
        EmulatorKind.Reader => "Retro Mania's reader",
        _ => kind.ToString(),
    };

    /// <summary>A Vita game's id (PCSE00965): kept at import, or read from its archive.</summary>
    public static string? VitaTitleId(GameRecord game, string path) =>
        !string.IsNullOrWhiteSpace(game.Serial) ? game.Serial : Import.VitaPackage.Read(path)?.TitleId;

    /// <summary>True when playing this game will first install it into Vita3K.</summary>
    public bool WillInstallIntoVita3K(GameRecord game)
    {
        try
        {
            if (ChooseEmulator(game) != EmulatorKind.Vita3K || emulators.Standalone(EmulatorKind.Vita3K) is not { IsInstalled: true } vita)
                return false;
            var path = ResolveFiles(game)[0];
            return !Vita3K.HasGame(vita.InstallFolder, VitaTitleId(game, path));
        }
        catch (LaunchException)
        {
            return false;
        }
    }

    public LaunchPlan Plan(GameRecord game, SaveState? state = null, IReadOnlyList<string>? gameLines = null)
    {
        var platform = PlatformOf(game);
        var paths = ResolveFiles(game);

        if (IsRp9(paths[0]))
            return RetroPlatformAdapter.Plan(platform.Id, paths[0]);

        var kind = ChooseEmulator(game);
        if (kind is EmulatorKind.RetroArch or EmulatorKind.Pcsx2 && MissingBios?.Invoke(platform.Id) is { Count: > 0 } missing)
            throw new LaunchException($"{platform.Name} games need the {missing[0]}. Add your BIOS files in Settings → BIOS.");

        switch (kind)
        {
            case EmulatorKind.RetroArch:
                var ra = emulators.RetroArch ?? throw new LaunchException("RetroArch is not set up. Choose its folder in Settings → Emulators.");
                string[] machineLines = [];
                if (platform.Id == "cd32")
                {
                    // The Amiga core has no MP3 decoder, so a disc with MP3 music tracks gets WAV ones.
                    paths = paths.Select(CueAudio.Playable).ToList();
                    // The core only gives a CD32 pad (with its Play button on Start) to games in a folder with
                    // "CD32" in its name, so the pad is asked for outright: 517 is the core's CD32 pad.
                    machineLines = ["input_libretro_device_p1 = \"517\"", "input_libretro_device_p2 = \"517\""];
                }
                return ra.Plan(platform, paths, PlaylistStem(game), game.Core, state is { IsAuto: false } s ? s.Slot : null,
                    DisplaySettings.For(platform.Id, game.Display), [.. machineLines, .. ExtraRetroArchConfig?.Invoke() ?? [], .. gameLines ?? [], .. FixRetroArchConfig?.Invoke(game) ?? []],
                    state is { IsAuto: true });
            case EmulatorKind.Dolphin:
                var dolphin = emulators.Dolphin ?? throw new LaunchException("Dolphin is not set up. Install it or choose its folder in Settings → Emulators.");
                return dolphin.Plan(paths, PlaylistStem(game), state?.Path);
            case EmulatorKind.Pcsx2:
                var pcsx2 = emulators.Pcsx2 ?? throw new LaunchException("PCSX2 is not set up. Install it or choose its folder in Settings → Emulators.");
                return pcsx2.Plan(paths[0], state?.Path);
            case EmulatorKind.C64Dreams:
                return CollectionPlan(paths[0], Collections.C64Dreams.EmulatorName, Collections.C64Dreams.CollectionFolderOf(paths[0]), hidden: true);
            case EmulatorKind.ExoDos:
                // Shown, because a few games ask a question first (multiplayer games ask for an address); eXoDOS minimises it.
                return CollectionPlan(paths[0], Collections.ExoDos.EmulatorName, Collections.ExoDos.ExoFolderOf(paths[0]), hidden: false);
            case EmulatorKind.Mame:
                var mame = emulators.Mame ?? throw new LaunchException("MAME is not set up. Install it or choose its folder in Settings → Emulators.");
                var set = game.Serial ?? Path.GetFileNameWithoutExtension(paths[0]);
                var plan = mame.Plan(set, Path.GetDirectoryName(paths[0]), DisplaySettings.For(platform.Id, game.Display), state is { IsAuto: false } ms ? ms.Slot : null, CurrentScreen?.Invoke());
                // After everything else: MAME takes the last value given for an option.
                foreach (var arg in FixMameArgs?.Invoke(game) ?? [])
                    plan.StartInfo.ArgumentList.Add(arg);
                return plan;
            case EmulatorKind.Vita3K:
                var vita = emulators.Standalone(kind) ?? throw new LaunchException("Vita3K is not set up. Install it or choose its folder in Settings → Emulators.");
                // By its id once Vita3K holds the game; from the archive the first time, which installs it.
                return vita.Plan(Vita3K.Arguments(vita.InstallFolder, VitaTitleId(game, paths[0]), paths[0]));
            case var k when StandaloneEmulators.For(k) is { } spec:
                var own = emulators.Standalone(k) ?? throw new LaunchException($"{spec.Name} is not set up. Install it or choose its folder in Settings → Emulators.");
                return own.Plan(paths[0]);
            default:
                throw new LaunchException($"{platform.Name} games can't be launched yet.");
        }
    }

    /// <summary>A collection game: its own script, run hidden from the game's folder, as LaunchBox would.</summary>
    private static LaunchPlan CollectionPlan(string script, string emulatorName, string helpers, bool hidden)
    {
        var start = new ProcessStartInfo("cmd.exe")
        {
            WorkingDirectory = Path.GetDirectoryName(script)!,
            UseShellExecute = false,
            CreateNoWindow = hidden,
            WindowStyle = hidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Minimized,
        };
        // ".\" so the script is found even where Windows is set not to run programs from the current folder.
        start.Environment.Remove("NoDefaultCurrentDirectoryInExePath");
        start.ArgumentList.Add("/c");
        start.ArgumentList.Add(".\\" + Path.GetFileName(script));
        return new LaunchPlan(emulatorName, start, null, null, helpers);
    }


    /// <summary>
    /// How a game is run, for the assistant's troubleshooting: its emulator and, with RetroArch, its core, the
    /// other cores installed for its machine and the name RetroArch knows its content by. Writes nothing.
    /// </summary>
    public Doctor.DoctorTarget Target(GameRecord game)
    {
        var platform = PlatformOf(game);
        string name;
        try
        {
            name = Describe(game);
        }
        catch (LaunchException)
        {
            name = DisplayName(platform.Emulator);
        }
        var files = db.GetFiles(game.Id);
        var packaged = files.Count > 0 && IsRp9(files[0].RelativePath);
        var kind = platform.Emulator is EmulatorKind.Reader or EmulatorKind.Store || packaged ? platform.Emulator : ChooseEmulator(game);
        if (kind == EmulatorKind.RetroArch && !packaged && emulators.RetroArch is { } ra && ra.ChooseCore(platform, game.Core) is { } core)
        {
            var stem = files.Count > 1 ? PlaylistStem(game) : files.Count == 1 ? Path.GetFileNameWithoutExtension(files[0].RelativePath) : null;
            return new Doctor.DoctorTarget(game, platform, name, true, false, core, ra.CoreDisplayName(core), stem,
                [.. platform.Cores.Where(c => c != core && ra.HasCore(c))]);
        }
        return new Doctor.DoctorTarget(game, platform, name, false, kind == EmulatorKind.Mame && !packaged, null, null, null, [])
        {
            Standalone = !packaged && Doctor.EmulatorSettings.For(kind) is not null ? kind : null,
            EmulatorFolder = packaged ? null : InstallFolderOf(kind),
        };
    }

    /// <summary>Where an emulator that runs on its own is installed; null when it is not on this PC.</summary>
    public string? InstallFolderOf(EmulatorKind kind) => kind switch
    {
        EmulatorKind.Dolphin => emulators.Dolphin is { IsInstalled: true } d ? d.InstallFolder : null,
        EmulatorKind.Pcsx2 => emulators.Pcsx2 is { IsInstalled: true } p ? p.InstallFolder : null,
        _ when StandaloneEmulators.Is(kind) => emulators.Standalone(kind) is { IsInstalled: true } s ? s.InstallFolder : null,
        _ => null,
    };

    /// <summary>Settings the assistant changed for an emulator that runs on its own: written into its file just before the game starts.</summary>
    public Action<GameRecord, EmulatorKind, string>? FixEmulatorSettings { get; set; }

    /// <summary>Which emulator would run the game, without writing anything. Throws <see cref="LaunchException"/> when none can.</summary>
    public string Describe(GameRecord game)
    {
        var platform = PlatformOf(game);
        if (platform.Emulator == EmulatorKind.Reader)
            return ReaderName(ResolveFiles(game)[0]);
        if (platform.Emulator == EmulatorKind.Store)
        {
            var launch = Stores?.Launch(game) ?? throw new LaunchException($"{platform.Name} games can't be started on this PC.");
            return launch.Installed ? launch.StoreName : $"{launch.StoreName} · not installed";
        }
        var files = db.GetFiles(game.Id);
        if (files.Count > 0 && IsRp9(files[0].RelativePath))
            return platform.Id == "c64" ? "C64 Forever" : "Amiga Forever";
        switch (ChooseEmulator(game))
        {
            case EmulatorKind.RetroArch:
                var ra = emulators.RetroArch ?? throw new LaunchException("RetroArch is not set up. Choose its folder in Settings → Emulators.");
                var core = ra.ChooseCore(platform, game.Core)
                    ?? throw new LaunchException($"No RetroArch core for {platform.Name} is installed ({string.Join(", ", platform.Cores)}).");
                return $"{RetroArchAdapter.Name} · {ra.CoreDisplayName(core)}";
            case EmulatorKind.Dolphin:
                return emulators.Dolphin is { IsInstalled: true }
                    ? DolphinAdapter.Name
                    : throw new LaunchException("Dolphin isn't installed. Install it from Settings → Emulators.");
            case EmulatorKind.Pcsx2:
                return emulators.Pcsx2 is { IsInstalled: true }
                    ? Pcsx2Adapter.Name
                    : throw new LaunchException("PCSX2 isn't installed. Install it from Settings → Emulators.");
            case var k when StandaloneEmulators.For(k) is { } spec:
                return emulators.Standalone(k) is { IsInstalled: true }
                    ? spec.Name
                    : throw new LaunchException($"{spec.Name} isn't installed. Install it from Settings → Emulators.");
            case EmulatorKind.C64Dreams:
                return "C64 Dreams · RetroArch VICE";
            case EmulatorKind.ExoDos:
                return "eXoDOS · DOSBox";
            case EmulatorKind.Mame:
                return emulators.Mame is { IsInstalled: true }
                    ? MameAdapter.Name
                    : throw new LaunchException("MAME isn't set up. Install it or choose its folder in Settings → Emulators.");
            default:
                throw new LaunchException($"{platform.Name} games can't be launched yet.");
        }
    }

    /// <summary>
    /// Before MAME starts a game from the beginning: its automatic save is moved aside, because MAME loads that
    /// save whenever it is asked to write one on exit. The game still saves on exit as usual.
    /// </summary>
    private void SetAsideMameAutoSave(GameRecord game)
    {
        if (emulators.Mame is not { IsInstalled: true, AutoSaveAndResume: true } mame)
            return;
        try
        {
            var set = game.Serial ?? Path.GetFileNameWithoutExtension(ResolveFiles(game)[0]);
            var auto = Path.Combine(mame.StatesFolder, set, "auto.sta");
            if (File.Exists(auto))
                File.Move(auto, auto + ".old", overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or LaunchException)
        {
        }
    }

    /// <summary>The files a save state is made of: the state and the picture beside it.</summary>
    public static IReadOnlyList<string> FilesOf(SaveState state) =>
        [.. new[] { state.Path, state.ScreenshotPath, state.Path + ".png" }.Where(p => p is not null && File.Exists(p)).Select(p => p!).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Where this game's save states are, without launching it.</summary>
    public IReadOnlyList<SaveState> GetSaveStates(GameRecord game)
    {
        try
        {
            var platform = PlatformCatalog.Find(game.PlatformId);
            var files = db.GetFiles(game.Id);
            if (platform is null || files.Count == 0 || IsRp9(files[0].RelativePath))
                return [];
            switch (ChooseEmulator(game))
            {
                case EmulatorKind.RetroArch when emulators.RetroArch is { } ra:
                    var core = ra.ChooseCore(platform, game.Core);
                    if (core is null)
                        return [];
                    var stem = files.Count > 1 ? PlaylistStem(game) : Path.GetFileNameWithoutExtension(files[0].RelativePath);
                    return RetroArchAdapter.ListStates(Path.Combine(ra.SaveStatesFolder, ra.CoreDisplayName(core)), stem);
                case EmulatorKind.Dolphin when emulators.Dolphin is { IsInstalled: true } dolphin:
                    return roots.Resolve(files[0]) is { } dp && File.Exists(dp)
                        ? DolphinAdapter.ListStates(dolphin.StatesFolder, DiscId(dp, dolphin.GameId))
                        : [];
                case EmulatorKind.Pcsx2 when emulators.Pcsx2 is { IsInstalled: true } pcsx2:
                    return roots.Resolve(files[0]) is { } pp && File.Exists(pp)
                        ? Pcsx2Adapter.ListStates(pcsx2.StatesFolder, DiscId(pp, Pcsx2Adapter.Serial))
                        : [];
                case EmulatorKind.Mame when emulators.Mame is { IsInstalled: true } mame:
                    return MameAdapter.ListStates(mame.StatesFolder, game.Serial ?? Path.GetFileNameWithoutExtension(files[0].RelativePath));
                default:
                    return [];
            }
        }
        catch (IOException)
        {
            return [];
        }
    }

    private static string? DiscId(string path, Func<string, string?> read) => DiscIds.GetOrAdd(path, read);

    /// <summary>Starts the game and completes when the emulator exits.</summary>
    /// <summary>The game being played right now, for the Game Companion. Null between games.</summary>
    public GameRecord? Playing { get; private set; }

    /// <summary>Whether a game can be played with a friend over the network: it must run in RetroArch.</summary>
    public bool CanNetplay(GameRecord game)
    {
        try
        {
            var platform = PlatformOf(game);
            return platform.Emulator is not (EmulatorKind.Reader or EmulatorKind.Store) && ChooseEmulator(game) == EmulatorKind.RetroArch
                && db.GetFiles(game.Id) is { Count: > 0 } files && !IsRp9(files[0].RelativePath);
        }
        catch (LaunchException)
        {
            return false;
        }
    }

    public async Task<PlayResult> PlayAsync(GameRecord game, SaveState? state = null, CancellationToken ct = default, IProgress<string>? status = null,
        Netplay? netplay = null)
    {
        Playing = game;
        try
        {
            if (netplay is not null && !CanNetplay(game))
                throw new LaunchException("Playing with a friend works with games that run in RetroArch.");
            return await PlayGameAsync(game, state, ct, status, netplay);
        }
        finally
        {
            Playing = null;
        }
    }

    private async Task<PlayResult> PlayGameAsync(GameRecord game, SaveState? state, CancellationToken ct, IProgress<string>? status, Netplay? netplay = null)
    {
        if (PlatformOf(game).Emulator == EmulatorKind.Reader)
            return await ReadAsync(game);
        if (PlatformOf(game).Emulator == EmulatorKind.Store)
            return await PlayStoreGameAsync(game, status, ct);
        IReadOnlyList<string>? gameLines = null;
        if (GameRetroArchConfig is { } extra && ChooseEmulator(game) == EmulatorKind.RetroArch)
        {
            var files = ResolveFiles(game);
            if (!IsRp9(files[0]))
                gameLines = await extra(game, PlatformOf(game), Path.GetFileNameWithoutExtension(files[0]), ct);
        }
        if (state is null && ChooseEmulator(game) == EmulatorKind.Mame)
            SetAsideMameAutoSave(game);
        if (GameMameArtwork is { } artwork && ChooseEmulator(game) == EmulatorKind.Mame)
            await artwork(game, game.Serial ?? Path.GetFileNameWithoutExtension(ResolveFiles(game)[0]), ct);
        if (ChooseEmulator(game) == EmulatorKind.ExoDos)
        {
            // eXoDOS games are unzipped the first time they are played.
            try
            {
                await Collections.ExoDos.EnsureInstalledAsync(ResolveFiles(game)[0], ct, status);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                throw new LaunchException($"{game.Title} could not be unpacked: {e.Message}");
            }
        }
        if (FixEmulatorSettings is { } fix && ChooseEmulator(game) is var runs && InstallFolderOf(runs) is { } installed)
        {
            try
            {
                fix(game, runs, installed);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                status?.Report($"A fix for {game.Title} could not be written into {DisplayName(runs)}'s settings: {e.Message}");
            }
        }
        if (WillInstallIntoVita3K(game))
            status?.Report($"Installing {game.Title} into Vita3K. This happens once, then the game starts…");
        var plan = Plan(game, netplay is null ? state : null, netplay is null ? gameLines : [.. gameLines ?? [], .. Netplay.ConfigLines]);
        if (netplay is not null)
        {
            // RetroArch's options go before the game's file, which is last.
            var at = plan.StartInfo.ArgumentList.Count - 1;
            foreach (var arg in netplay.Arguments())
                plan.StartInfo.ArgumentList.Insert(at++, arg);
        }
        var started = DateTime.UtcNow;
        var clock = Stopwatch.StartNew();
        using var process = Process.Start(plan.StartInfo) ?? throw new LaunchException($"{plan.EmulatorName} did not start.");
        EmulatorStarted?.Invoke(this, process);
        if (plan.HelpersFolder is { } folder)
            _ = BringToFrontAsync(folder, process, ct);
        await process.WaitForExitAsync(ct);
        clock.Stop();
        if (plan.HelpersFolder is { } helpers)
            CloseHelpers(helpers);

        // Ignore instant exits (a crash or a missing BIOS) so they don't count as play.
        if (clock.Elapsed > TimeSpan.FromSeconds(5))
            db.RecordPlay(game.Id, started, (int)clock.Elapsed.TotalSeconds, plan.EmulatorName);
        return new PlayResult(clock.Elapsed, plan.EmulatorName);
    }

    /// <summary>Shows a comic-book archive (a scanned magazine or book) and completes when the reader is closed. Set by the app.</summary>
    public Func<GameRecord, string, Task>? ReadDocument { get; set; }

    /// <summary>Plays a soundtrack album (its playlist file) and completes when the player is closed. Set by the app.</summary>
    public Func<GameRecord, string, Task>? PlayAlbum { get; set; }

    private static bool IsPlaylist(string path) => Path.GetExtension(path).Equals(".m3u", StringComparison.OrdinalIgnoreCase);

    private static string ReaderName(string path) =>
        Collections.ComicBook.IsComicBook(path) ? "Retro Mania's reader"
        : IsPlaylist(path) ? "Retro Mania's music player"
        : Collections.ExoMediaPack.IsVideo(path) ? "Your PC's video player" : "Your PC's PDF reader";

    /// <summary>Opens a magazine or book: a comic-book archive in Retro Mania's reader, anything else in the PC's own app for it.</summary>
    private async Task<PlayResult> ReadAsync(GameRecord game)
    {
        var path = ResolveFiles(game)[0];
        var name = ReaderName(path);
        var started = DateTime.UtcNow;
        var show = Collections.ComicBook.IsComicBook(path) ? ReadDocument : IsPlaylist(path) ? PlayAlbum : null;
        if (show is { } read)
        {
            var clock = Stopwatch.StartNew();
            await read(game, path);
            clock.Stop();
            db.RecordPlay(game.Id, started, (int)clock.Elapsed.TotalSeconds, name);
            return new PlayResult(clock.Elapsed, name, $"Closed {game.Title}.");
        }
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new LaunchException($"Windows has no app set to open {Path.GetExtension(path)} files. Install an app for them, then try again.");
        }
        db.RecordPlay(game.Id, started, 0, name);
        return new PlayResult(TimeSpan.Zero, name, IsPlaylist(path) ? $"Opened {game.Title} in your PC's music player."
            : Collections.ExoMediaPack.IsVideo(path) ? $"Opened {game.Title} in your PC's video player." : $"Opened {game.Title} in your PC's reader.");
    }

    /// <summary>
    /// Asks the store's app to start the game (or to install it), then watches for the game's own program so
    /// the play can be timed and the quit keys work. The store handles sign-in, updates and cloud saves.
    /// </summary>
    private async Task<PlayResult> PlayStoreGameAsync(GameRecord game, IProgress<string>? status, CancellationToken ct)
    {
        var launch = Stores?.Launch(game) ?? throw new LaunchException($"{game.Title} can't be started: its store isn't known on this PC.");
        if (game.PlatformId == Remakes.RemakeLibrary.PlatformId && !launch.Installed)
            throw new LaunchException($"{game.Title} is no longer installed. Install it again from Find Modern Retro Games.");
        var start = new ProcessStartInfo(launch.Target) { UseShellExecute = true };
        if (launch.Arguments is not null)
            start.Arguments = launch.Arguments;
        // A game started by its own program (a remake) expects to run from its own folder, and is watched directly.
        var ownProgram = File.Exists(launch.Target);
        if (ownProgram)
        {
            start.WorkingDirectory = Path.GetDirectoryName(launch.Target)!;
            // Old games often leave out a runtime they need. Say so here, where Windows would show an error box for each missing file.
            var program = launch.Target;
            var missing = await Task.Run(() => ProgramNeeds.MissingFiles(program), ct);
            if (missing.Count > 0)
            {
                // Name what the libraries beside it lack as well, so everything can be put right in one go.
                var all = missing.Concat(ProgramNeeds.MissingForLibrariesBeside(program)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                throw new MissingPartsException(game.Title, ProgramNeeds.Explain(all, ProgramNeeds.Read(program)?.Is64Bit ?? true));
            }
        }
        Process? own;
        try
        {
            own = Process.Start(start);
            if (!ownProgram)
            {
                own?.Dispose();
                own = null;
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new LaunchException($"{launch.StoreName} didn't answer. Check that it is installed, then try again.");
        }
        if (launch.InstallFolder is not { } folder)
            return new PlayResult(TimeSpan.Zero, launch.StoreName, $"{game.Title} isn't installed, so {launch.StoreName} was opened to install it.");

        status?.Report($"Starting {game.Title} in {launch.StoreName}…");
        // The store may update the game or ask something first, so give the game a while to appear.
        var running = new List<Process>();
        if (own is not null)
            running.Add(own);
        for (var i = 0; i < 180 && running.Count == 0 && !ct.IsCancellationRequested; i++)
        {
            await Task.Delay(1000, CancellationToken.None);
            running = RetroMania.Core.Stores.RunningGames.Under(folder);
        }
        if (running.Count == 0)
            return new PlayResult(TimeSpan.Zero, launch.StoreName, $"{launch.StoreName} was asked to start {game.Title}, but the game didn't appear. Look at {launch.StoreName}'s window.");

        var started = DateTime.UtcNow;
        var clock = Stopwatch.StartNew();
        status?.Report($"Playing {game.Title}…");
        EmulatorStarted?.Invoke(this, running[0]);
        // Some games start through a small launcher that hands over to the game, so look again when everything seen has closed.
        while (running.Count > 0)
        {
            foreach (var p in running)
            {
                try
                {
                    await p.WaitForExitAsync(ct);
                }
                catch (InvalidOperationException)
                {
                }
                p.Dispose();
            }
            await Task.Delay(1500, CancellationToken.None);
            running = RetroMania.Core.Stores.RunningGames.Under(folder);
            if (running.Count > 0)
                EmulatorStarted?.Invoke(this, running[0]);
        }
        clock.Stop();
        if (clock.Elapsed > TimeSpan.FromSeconds(5))
            db.RecordPlay(game.Id, started, (int)clock.Elapsed.TotalSeconds, launch.StoreName);
        return new PlayResult(clock.Elapsed, launch.StoreName,
            clock.Elapsed > TimeSpan.FromSeconds(5) ? null
                : ownProgram ? $"{game.Title} closed straight away. It may need files from the original game: see its project page."
                : $"{game.Title} closed straight away. Try starting it from {launch.StoreName} to see why.");
    }

    /// <summary>
    /// A collection's script starts the emulator hidden and LaunchBox then brings it forward; its RetroArch
    /// pauses while in the background, so Retro Mania does the same once the game's window appears.
    /// </summary>
    private static async Task BringToFrontAsync(string folder, Process script, CancellationToken ct)
    {
        var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        for (var i = 0; i < 60 && !script.HasExited && !ct.IsCancellationRequested; i++)
        {
            await Task.Delay(250, CancellationToken.None);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero && !ConsoleTools.Contains(p.ProcessName)
                        && p.MainModule?.FileName is { } exe && exe.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        ForegroundWindow.Bring(p.MainWindowHandle);
                        return;
                    }
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                }
                finally
                {
                    p.Dispose();
                }
            }
        }
    }

    /// <summary>A collection's own small console tools, which are never the game's window.</summary>
    private static readonly HashSet<string> ConsoleTools = new(["setconsole", "choice", "ssr", "unzip", "cmd", "conhost"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Closes programs a collection's script started that are still running once the game has ended.</summary>
    private static void CloseHelpers(string folder)
    {
        var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.MainModule?.FileName is { } exe && exe.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    p.Kill(entireProcessTree: true);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
            {
            }
            finally
            {
                p.Dispose();
            }
        }
    }

    /// <summary>Stable, readable name for a multi-disc playlist, which also names its save states.</summary>
    public static string PlaylistStem(GameRecord game)
    {
        var safe = new string(game.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim();
        return $"{safe} [{game.Id}]";
    }
}

internal static partial class ForegroundWindow
{
    public static void Bring(IntPtr window)
    {
        if (!OperatingSystem.IsWindows())
            return;
        // A tap of Alt lets a program that isn't in front hand the foreground to another window.
        keybd_event(0x12, 0, 0, UIntPtr.Zero);
        keybd_event(0x12, 0, 2, UIntPtr.Zero);
        SetForegroundWindow(window);
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr window);

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    private static partial void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
}
