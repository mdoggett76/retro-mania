using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mania.Common.Updates;
using RetroMania.App.Services;
using RetroMania.Core.Emulators;
using RetroMania.Core.Metadata;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public SettingsViewModel(AppServices services)
    {
        _services = services;
        LoadUpdateChoices();
        LoadGameFolders();
        AutoResume = services.AutoResume;
        StartInBigScreen = services.StartInBigScreen;
        Emulators = [
            new EmulatorRowViewModel(services, EmulatorKind.RetroArch),
            new EmulatorRowViewModel(services, EmulatorKind.Dolphin),
            new EmulatorRowViewModel(services, EmulatorKind.Pcsx2),
            new EmulatorRowViewModel(services, EmulatorKind.Mame),
            .. StandaloneEmulators.All.Select(s => new EmulatorRowViewModel(services, s.Kind)),
        ];
        Themes = new ThemesViewModel(services);
        DataFolder = services.Paths.DataFolder;
        FindRetroPlatform();
        RetroPlatformStatus = "";

        var m = services.MetadataSettings;
        MetadataEnabled = m.Enabled;
        MediaSources = new SourceListViewModel(m.Media);
        InfoSources = new SourceListViewModel(m.Info);
        MainDisplay = new SourceListViewModel(services.MainDisplay, RetroMania.Core.Data.MediaType.Describe);
        ThumbDisplay = new SourceListViewModel(services.ThumbDisplay, RetroMania.Core.Data.MediaType.Describe);
        Region = Regions.FirstOrDefault(r => r.Value == m.Region) ?? Regions[0];
        ScreenScraperUser = m.ScreenScraperUser ?? "";
        ScreenScraperPassword = m.ScreenScraperPassword ?? "";
        RefreshMetadataProgress();
        LoadScanScopes();
        var dupes = services.DuplicateOptions;
        DupesKeepRegions = dupes.KeepRegions;
        DupesOneCopy = !dupes.KeepRegions;
        DupesRegion = DupesRegions.Contains(dupes.PreferredRegion) ? dupes.PreferredRegion : "Europe";
        DupesOnImport = services.RemoveDuplicatesOnImport;
        DupesScope = ScanScopes.FirstOrDefault(s => s.PlatformId is null || RetroMania.Core.Library.Duplicates.Applies(s.PlatformId));
        RemovedCount = services.Db.CountRemovedGames();
        SteamApiKey = services.SteamApiKey ?? "";
        RefreshStoreList();
        foreach (var service in Mania.Common.Ai.AiService.All)
            _ai[service.Id] = (services.AiKey(service.Id) ?? "", services.AiModel(service.Id));
        CustomAiUrl = services.CustomAiUrl;
        ListAiOllama = services.ListAi == "ollama";
        ListAiClaude = services.ListAi == "claude";
        ListAiOpenAi = services.ListAi == "openai";
        ListAiGemini = services.ListAi == "gemini";
        ListAiOpenRouter = services.ListAi == "openrouter";
        ListAiCustom = services.ListAi == Mania.Common.Ai.AiService.Custom;
        foreach (var id in RetroMania.Core.Ai.OpenAiAssist.ImageModels.Keys)
            _aiImage[id] = services.AiImageModel(id);
        InfoEngine = InfoEngines.FirstOrDefault(e => e.Id == services.InfoAiChoice) ?? InfoEngines[0];
        MediaEngine = MediaEngines.FirstOrDefault(e => e.Id == services.MediaAi) ?? MediaEngines[0];
        AiCoverLimit = services.AiCoverLimit.ToString(CultureInfo.CurrentCulture);
        AiCoversMade = $"{services.AiCoversMade:N0} made so far.";
        AiWebSearch = services.AiInfoWebSearch;
        AiSearchLimit = services.AiSearchLimit.ToString(CultureInfo.CurrentCulture);
        AiSearchesMade = $"{services.AiSearchesMade:N0} searched for so far.";
        RefreshAiUsage();
        LoadVoice();
        SyncFolder = services.SyncFolder ?? "";
        SyncStatus = services.SyncStatus;
        _enginesLoaded = true;
        RefreshEngines();
        foreach (var choice in Mania.Common.Ai.ModelGuide.Ollama)
            OllamaModels.Add(choice.Id);
        if (!OllamaModels.Contains(services.OllamaModel))
            OllamaModels.Add(services.OllamaModel);
        OllamaModel = services.OllamaModel;
        ClaudeModels = Mania.Common.Ai.ModelGuide.Claude.Select(m => m.Id).Append(services.ClaudeModel).Distinct().ToList();
        ClaudeModel = services.ClaudeModel;
        ClaudeApiKey = services.ClaudeApiKey ?? "";
        _ = CheckOllamaAsync();
        RaUser = services.RaUser ?? "";
        RaKey = services.RaKey ?? "";
        RaPassword = services.RaPassword ?? "";
        RaInRetroArch = services.RaInRetroArch;
        RaHardcore = services.RaHardcore;
        MediaTypes = new MediaTypeChoices(services);
        MediaLibraryFolder = services.MediaLibraryFolder;
        foreach (var f in services.ExtraMediaFolders)
            ExtraMediaFolders.Add(f);

        services.Controllers.PadsChanged += OnPadsChanged;
        RefreshPads();
        _ = LoadBiosAsync();
        ShowChecks(StartupChecks.Load(services));
        BezelsEnabled = services.BezelsEnabled;
        BezelSystemStyle = services.BezelStyle == BezelStyle.System;
        BezelGameStyle = !BezelSystemStyle;
        BezelSystemFallback = services.BezelSystemFallback;
        var counts = services.Db.GetPlatformCounts().Where(c => c.Games > 0).Select(c => c.PlatformId).ToHashSet();
        var withBezels = PlatformCatalog.All.Where(p => counts.Contains(p.Id) && RetroMania.Core.Emulators.BezelProject.Supports(p.Id)).Select(p => p.Name).ToList();
        BezelPlatforms = withBezels.Count == 0 ? "None of the platforms in your library yet." : string.Join(", ", withBezels) + ".";
    }

    // ---------- Retro Mania's own updates ----------

    private UpdateChoices _updateChoicesAtOpen = UpdateChoices.Usual;

    public string UpdateOnStartupText { get; } = UpdateWords.OnStartup("Retro Mania");

    public string UpdateScheduleText => UpdateWords.WhileRunning;

    public string UpdateAbout { get; } = UpdateWords.About("Retro Mania");

    public IReadOnlyList<ScheduleChoice> UpdateSchedules => UpdateWords.Schedules;

    [ObservableProperty]
    public partial bool UpdateOnStartup { get; set; }

    [ObservableProperty]
    public partial ScheduleChoice UpdateScheduleChoice { get; set; } = UpdateWords.Schedules[0];

    [ObservableProperty]
    public partial string UpdateStatus { get; set; } = "";

    private UpdateSettings UpdateSettings => _services.Updates?.Settings ?? new(Mania.Common.Suite.SharedFolder.Default, "retro-mania");

    private void LoadUpdateChoices()
    {
        _updateChoicesAtOpen = UpdateSettings.Choices;
        UpdateOnStartup = _updateChoicesAtOpen.OnStartup;
        UpdateScheduleChoice = UpdateWords.For(_updateChoicesAtOpen.Schedule);
        UpdateStatus = UpdateWords.LastChecked(UpdateSettings.LastChecked);
    }

    private void SaveUpdateChoices()
    {
        var choices = new UpdateChoices(UpdateOnStartup, UpdateScheduleChoice.Schedule);
        if (choices != _updateChoicesAtOpen && UpdateSettings.Save(choices))
            _updateChoicesAtOpen = choices;
    }

    [RelayCommand]
    private async Task CheckForUpdateAsync()
    {
        UpdateStatus = "Checking…";
        InstallUpdateText = null;
        var answer = _services.Updates is { } updates ? await updates.CheckNowAsync() : UpdateAnswer.NotInstalled;
        UpdateStatus = UpdateWords.Answer("Retro Mania", answer, _services.Updates?.AvailableVersion);
        if (answer is UpdateAnswer.Available or UpdateAnswer.Ready)
            InstallUpdateText = UpdateWords.Install(answer);
    }

    /// <summary>The words of the button that installs what "Check now" found; null hides it.</summary>
    [ObservableProperty]
    public partial string? InstallUpdateText { get; set; }

    /// <summary>Set by the window: keeps the settings, and has the downloaded update installed.</summary>
    public Action<ProgramUpdates>? InstallNow { get; set; }

    [RelayCommand]
    private async Task InstallUpdateAsync()
    {
        if (_services.Updates is not { } updates)
            return;
        var button = InstallUpdateText;
        InstallUpdateText = null;
        var answer = await updates.GetAsync(percent => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (InstallUpdateText is null)
                UpdateStatus = UpdateWords.Downloading(updates.AvailableVersion, percent);
        }));
        if (answer == UpdateAnswer.Ready)
        {
            UpdateStatus = UpdateWords.Installing("Retro Mania", updates.AvailableVersion);
            InstallNow?.Invoke(updates);
            return;
        }
        InstallUpdateText = button;
        UpdateStatus = UpdateWords.NotDownloaded;
    }

    // ---------- Bezels ----------

    [ObservableProperty]
    public partial bool BezelsEnabled { get; set; }

    [ObservableProperty]
    public partial bool BezelGameStyle { get; set; }

    [ObservableProperty]
    public partial bool BezelSystemStyle { get; set; }

    [ObservableProperty]
    public partial bool BezelSystemFallback { get; set; }

    public string BezelPlatforms { get; }

    partial void OnBezelsEnabledChanged(bool value) => _services.BezelsEnabled = value;

    partial void OnBezelSystemStyleChanged(bool value)
    {
        if (value)
            _services.BezelStyle = BezelStyle.System;
    }

    partial void OnBezelGameStyleChanged(bool value)
    {
        if (value)
            _services.BezelStyle = BezelStyle.Game;
    }

    partial void OnBezelSystemFallbackChanged(bool value) => _services.BezelSystemFallback = value;


    // ---------- Arcade bezels ----------

    private CancellationTokenSource? _arcadeBezels;

    [ObservableProperty]
    public partial string ArcadeBezelStatus { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArcadeBezelButton))]
    public partial bool ArcadeBezelsBusy { get; set; }

    public string ArcadeBezelButton => ArcadeBezelsBusy ? "Stop" : "Download arcade bezels now";

    /// <summary>Downloads the bezels for every arcade game in the library; pressed again while running, it stops.</summary>
    [RelayCommand]
    private async Task DownloadArcadeBezelsAsync()
    {
        if (ArcadeBezelsBusy)
        {
            _arcadeBezels?.Cancel();
            return;
        }
        ArcadeBezelsBusy = true;
        _arcadeBezels = new CancellationTokenSource();
        ArcadeBezelStatus = "Fetching the list of arcade bezels…";
        try
        {
            var progress = new Progress<string>(s => ArcadeBezelStatus = s);
            var (added, none, had) = await Task.Run(() => _services.DownloadMameBezelsAsync(progress, _arcadeBezels.Token));
            var text = string.Format(CultureInfo.CurrentCulture, "Done. {0:N0} bezels added; {1:N0} games already had artwork; The Bezel Project has none for {2:N0}.", added, had, none);
            Avalonia.Threading.Dispatcher.UIThread.Post(() => ArcadeBezelStatus = text, Avalonia.Threading.DispatcherPriority.Background);
        }
        catch (OperationCanceledException)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => ArcadeBezelStatus = "Stopped. The bezels downloaded so far are kept; press the button to carry on.", Avalonia.Threading.DispatcherPriority.Background);
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            var message = e.Message;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => ArcadeBezelStatus = message, Avalonia.Threading.DispatcherPriority.Background);
        }
        finally
        {
            ArcadeBezelsBusy = false;
        }
    }

    // ---------- Start-up checks ----------

    public ObservableCollection<CheckRow> Checks { get; } = [];

    [ObservableProperty]
    public partial string ChecksSummary { get; set; } = "";

    private void ShowChecks(SavedChecks? saved)
    {
        Checks.Clear();
        if (saved is null)
        {
            ChecksSummary = "No checks have run yet.";
            return;
        }
        var warnings = saved.Items.Count(i => i.Level == CheckLevel.Warning);
        ChecksSummary = string.Format(CultureInfo.CurrentCulture, "Checked {0:d MMMM yyyy, HH:mm}. {1}", saved.At,
            warnings == 0 ? "Everything is in order." : warnings == 1 ? "1 thing needs attention." : $"{warnings} things need attention.");
        foreach (var i in saved.Items.OrderBy(i => i.Level switch { CheckLevel.Warning => 0, CheckLevel.Fixed => 1, _ => 2 }))
            Checks.Add(new CheckRow(i));
    }

    [RelayCommand]
    private async Task RunChecksAsync()
    {
        ChecksSummary = "Checking…";
        var db = await Task.Run(() => RetroMania.Core.Library.LibraryHealth.Check(_services.Paths));
        var items = new List<CheckItem>
        {
            db.Healthy
                ? new(CheckLevel.Ok, "Database", "The library database passed its integrity check")
                : new(CheckLevel.Warning, "Database", $"The library database is damaged ({db.Detail}). Restart Retro Mania to be offered a repair."),
        };
        items.AddRange(db.Fixes.Select(f => new CheckItem(CheckLevel.Fixed, "Database", f)));
        items.AddRange(await Task.Run(() => StartupChecks.Components(_services, _ => { })));
        StartupChecks.Save(_services, items);
        ShowChecks(StartupChecks.Load(_services));
    }


    public ThemesViewModel Themes { get; }

    // ---------- Emulators ----------

    public IReadOnlyList<EmulatorRowViewModel> Emulators { get; }

    // ---------- BIOS ----------

    public ObservableCollection<BiosGroupViewModel> BiosGroups { get; } = [];

    [ObservableProperty]
    public partial string BiosStatus { get; set; } = "Loading the BIOS list…";

    [ObservableProperty]
    public partial bool BiosBusy { get; set; }

    /// <summary>Asks the window for a folder. Set by the view.</summary>
    public Func<string, Task<string?>>? PickFolder { get; set; }

    /// <summary>Asks a yes or no question (title, heading, body, the yes button). Set by the view.</summary>
    public Func<string, string, string, string, Task<bool>>? Confirm { get; set; }

    // ---------- Where the library is kept ----------

    /// <summary>True when this is the setup wizard, so a move of the library carries on with the wizard afterwards.</summary>
    public bool InWizard { get; init; }

    [ObservableProperty]
    public partial string LibraryLocationNote { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChangeLibraryLocationCommand))]
    public partial bool LibraryMoving { get; set; }

    [ObservableProperty]
    public partial double LibraryMoveProgress { get; set; }

    private CancellationTokenSource? _moveCancel;

    private bool CanChangeLibraryLocation() => !LibraryMoving;

    /// <summary>
    /// Moves the library to another folder or drive. Everything is copied across, games and all, the saved
    /// paths are pointed at the new folder, and Retro Mania restarts there. The old folder is left whole.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanChangeLibraryLocation))]
    private async Task ChangeLibraryLocation()
    {
        if (PickFolder is null || Confirm is null || await PickFolder("Choose the folder for Retro Mania's library") is not { } folder)
            return;
        var wasPaused = false;
        try
        {
            folder = Path.GetFullPath(folder);
            var existing = File.Exists(Path.Combine(folder, "library.db"));
            // A folder with other things in it gets a folder of the library's own inside it.
            if (!existing && Directory.EnumerateFileSystemEntries(folder).Any())
            {
                folder = Path.Combine(folder, "Retro Mania Library");
                existing = File.Exists(Path.Combine(folder, "library.db"));
            }
            if (existing)
            {
                if (string.Equals(folder.TrimEnd('\\'), DataFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    LibraryLocationNote = "The library is already in that folder.";
                    return;
                }
                // Another library is already there: it is opened, and this one is left where it is.
                if (!await Confirm("Library location", "Open the library in this folder?",
                        $"{folder}\n\nThat folder already holds a Retro Mania library. Retro Mania restarts and opens it. Nothing is copied into it.\n\nThe library used until now ({DataFolder}) is left as it is.",
                        "Yes, open that library"))
                    return;
                RetroMania.Core.Library.AppPaths.SaveLocation(folder);
                Program.Restart();
                return;
            }
            if (RetroMania.Core.Library.LibraryMove.Problem(DataFolder, folder) is { } problem)
            {
                LibraryLocationNote = problem;
                return;
            }
            if (!await Confirm("Move the library", "Move the library to this folder?",
                    $"{folder}\n\nEverything in the library is copied there: the games list, artwork, save states, BIOS files, games copied into Retro Mania, collections and the emulators Retro Mania installed. A big library can take a long time, and the new drive needs room for all of it.\n\n"
                    + $"When the copy is finished Retro Mania restarts in the new folder. The old folder ({DataFolder}) is left whole until you choose to delete it, so nothing is lost if the move is stopped.\n\nDon't play a game or import while it runs.",
                    "Yes, move the library"))
                return;

            LibraryMoving = true;
            LibraryMoveProgress = 0;
            _moveCancel = new CancellationTokenSource();
            var progress = new Progress<RetroMania.Core.Library.MoveProgress>(p =>
            {
                LibraryMoveProgress = p.TotalBytes > 0 ? 100.0 * p.DoneBytes / p.TotalBytes : 0;
                LibraryLocationNote = p.TotalBytes > 0
                    ? $"{p.Stage}: {RetroMania.Core.Library.LibraryBackup.Size(p.DoneBytes)} of {RetroMania.Core.Library.LibraryBackup.Size(p.TotalBytes)}"
                    : p.Stage;
            });
            // Nothing new is fetched into the old folder while it is being copied.
            wasPaused = _services.Metadata.IsPaused;
            _services.Metadata.IsPaused = true;
            // Typed but unsaved settings go with the library.
            SaveMetadataSettings();
            var result = await RetroMania.Core.Library.LibraryMove.CopyAsync(_services.Paths, _services.Db, folder, progress, _moveCancel.Token);
            if (InWizard)
            {
                // The wizard carries on in the new place after the restart.
                using var moved = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                { DataSource = Path.Combine(result.Target, "library.db"), Pooling = false }.ToString());
                moved.Open();
                using var command = moved.CreateCommand();
                command.CommandText = "INSERT OR REPLACE INTO Setting (Key, Value) VALUES ($key, '1')";
                command.Parameters.AddWithValue("$key", AppServices.SetupResumeSetting);
                command.ExecuteNonQuery();
            }
            RetroMania.Core.Library.AppPaths.SaveLocation(result.Target);
            if (result.Skipped.Count > 0)
                await Confirm("Move the library", "Some linked folders were not copied",
                    "These folders in the library are links to somewhere else, so they were left where they are:\n\n"
                    + string.Join("\n", result.Skipped.Take(12)) + "\n\nRetro Mania restarts in the new folder now.", "Continue");
            Program.Restart();
        }
        catch (OperationCanceledException)
        {
            LibraryLocationNote = "The move was stopped. Nothing has changed, and what had been copied was removed.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            LibraryLocationNote = $"The library wasn't moved: {e.Message}";
        }
        finally
        {
            if (LibraryMoving)
                _services.Metadata.IsPaused = wasPaused;
            LibraryMoving = false;
            _moveCancel?.Dispose();
            _moveCancel = null;
        }
    }

    [RelayCommand]
    private void StopLibraryMove() => _moveCancel?.Cancel();

    private async Task LoadBiosAsync()
    {
        var groups = await _services.Bios.LoadAsync();
        if (groups.Count == 0)
        {
            BiosStatus = "Couldn't load the BIOS list. Check your internet connection and open Settings again.";
            return;
        }
        RefreshBios();
    }

    private void RefreshBios()
    {
        var counts = _services.Db.GetPlatformCounts().ToDictionary(c => c.PlatformId, c => c.Games);
        var order = PlatformCatalog.All.Select((p, i) => (p.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var rows = _services.Bios.Check()
            .Select(s => new BiosGroupViewModel(s, counts.GetValueOrDefault(s.Group.PlatformId)) { AddCommand = AddBiosCommand })
            .OrderByDescending(r => r.Games > 0)
            .ThenBy(r => r.Satisfied)
            .ThenByDescending(r => r.Required)
            .ThenBy(r => order.GetValueOrDefault(PlatformCatalog.All.FirstOrDefault(p => p.Name == r.Platform)?.Id ?? "", 99))
            .ToList();
        BiosGroups.Clear();
        foreach (var r in rows)
            BiosGroups.Add(r);
        var missing = rows.Where(r => r.Games > 0 && r.Required && !r.Satisfied).Select(r => r.Platform).ToList();
        BiosStatus = missing.Count == 0
            ? "Every platform in your library has the BIOS files it needs."
            : $"Missing for {string.Join(", ", missing)}. Press Add on a machine and choose the folder with its files: Retro Mania finds them by checksum, whatever they're called.";
    }

    /// <summary>
    /// Adds BIOS files from a folder the user picks, for the machine whose Add button was pressed. Every known
    /// file in the folder is taken, whatever it is called, and copied to where each emulator looks for it.
    /// </summary>
    [RelayCommand]
    private async Task AddBios(BiosGroupViewModel? group)
    {
        var what = group is null ? "your BIOS files" : $"the {group.Platform} BIOS files";
        if (BiosBusy || PickFolder is null || await PickFolder($"Choose the folder with {what}") is not { } folder)
            return;
        BiosBusy = true;
        try
        {
            var progress = new Progress<string>(name => BiosStatus = $"Checking {name}…");
            var result = await _services.Bios.ImportFolderAsync(folder, progress);
            RefreshBios();
            var now = group is null ? null : BiosGroups.FirstOrDefault(g => g.Platform == group.Platform && g.Label == group.Label);
            var forGroup = now is null ? "" : now.Satisfied
                ? $"✓ {now.Platform} now has what it needs, copied to its emulator's folder. "
                : $"The {now.Platform} files weren't in that folder. ";
            BiosStatus = forGroup + (result.Added.Count == 0
                ? $"No known BIOS files were found there ({result.Scanned:N0} files of the right size checked). "
                : $"Added {result.Added.Count}: {string.Join(", ", result.Added.Take(8))}{(result.Added.Count > 8 ? "…" : "")}. ") + BiosStatus;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            BiosStatus = $"Couldn't read that folder: {ex.Message}";
        }
        finally
        {
            BiosBusy = false;
        }
    }

    [RelayCommand]
    private void OpenBiosFolder()
    {
        if (_services.RetroArch is { } ra && Directory.Exists(ra.SystemFolder))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{ra.SystemFolder}\"") { UseShellExecute = true });
    }

    // ---------- Controllers ----------

    public ObservableCollection<string> Pads { get; } = [];
    public ObservableCollection<ControllerSlotViewModel> PlayerSlots { get; } = [];

    [ObservableProperty]
    public partial string ControllerStatus { get; set; } = "";

    private void OnPadsChanged(object? sender, EventArgs e) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(RefreshPads);

    private void RefreshPads()
    {
        var pads = _services.Controllers.Pads;
        Pads.Clear();
        foreach (var p in pads)
            Pads.Add(p.PlayerIndex >= 0 ? $"{p.Name}  ·  {p.Kind}, slot {p.PlayerIndex + 1}" : $"{p.Name}  ·  {p.Kind}");
        ControllerStatus = !_services.Controllers.Available
            ? "Controller support couldn't start on this PC."
            : pads.Count == 0
                ? "No controllers connected. Plug one in or turn it on and it appears here."
                : "In Retro Mania: the d-pad moves, A plays, Y adds a favourite, the shoulder buttons change platform. In any game: hold Select and Start for a second, or press Ctrl+Shift+Q on the keyboard, to quit back here.";

        var auto = new PadChoice("", "First available");
        var choices = new List<PadChoice> { auto };
        var saved = _services.PlayerPads;
        choices.AddRange(pads.Select(p => new PadChoice(p.Guid, p.Name)).DistinctBy(c => c.Guid));
        foreach (var guid in saved.Where(g => g.Length > 0 && choices.All(c => c.Guid != g)))
            choices.Add(new PadChoice(guid, "A controller that isn't connected"));
        foreach (var slot in PlayerSlots)
            slot.PropertyChanged -= OnSlotChanged;
        PlayerSlots.Clear();
        for (var i = 0; i < 4; i++)
        {
            var slot = new ControllerSlotViewModel(i + 1, choices, choices.FirstOrDefault(c => c.Guid == saved[i]) ?? auto);
            slot.PropertyChanged += OnSlotChanged;
            PlayerSlots.Add(slot);
        }
    }

    private void OnSlotChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) =>
        _services.PlayerPads = PlayerSlots.Select(s => s.Selected?.Guid ?? "").ToList();

    /// <summary>Stops listening for controllers when the window closes.</summary>
    public void Detach()
    {
        _services.Controllers.PadsChanged -= OnPadsChanged;
        // Closing the window stops a library move; what it had copied is removed.
        _moveCancel?.Cancel();
    }

    public sealed record RegionOption(string Name, string Value)
    {
        public override string ToString() => Name;
    }

    public IReadOnlyList<RegionOption> Regions { get; } =
    [
        new("UK and Europe", "Europe"),
        new("USA", "USA"),
        new("Japan", "Japan"),
        new("World", "World"),
    ];

    [ObservableProperty]
    public partial bool MetadataEnabled { get; set; }

    /// <summary>Where artwork and videos are looked for: ticked, and dragged into order, best first.</summary>
    public SourceListViewModel MediaSources { get; }

    /// <summary>Where game info is looked for: ticked, and dragged into order, best first.</summary>
    public SourceListViewModel InfoSources { get; }

    /// <summary>The kinds shown as a game's main picture: the first ticked one a game has is used.</summary>
    public SourceListViewModel MainDisplay { get; }

    /// <summary>The kinds of picture shown as thumbnails under the main picture, in the order they are shown.</summary>
    public SourceListViewModel ThumbDisplay { get; }

    partial void OnScreenScraperUserChanged(string value) => RefreshSources();

    partial void OnScreenScraperPasswordChanged(string value) => RefreshSources();

    /// <summary>
    /// Says what each source is, and unticks and greys the ones that can't be used as things are set up: the
    /// games databases without a login, the AI without an engine that can do the job.
    /// </summary>
    private void RefreshSources()
    {
        if (!_enginesLoaded)
            return;
        var login = AppServices.BuildHasScreenScraper && !string.IsNullOrWhiteSpace(ScreenScraperUser) && !string.IsNullOrEmpty(ScreenScraperPassword);
        void Set(SourceListViewModel list, string kind, bool available, string hint)
        {
            if (list.Row(kind) is not { } row)
                return;
            row.Available = available;
            row.Hint = hint;
        }
        Set(MediaSources, SourceKind.Local, true, "Your own folders of artwork and videos, listed further down. Free, and needs no internet.");
        Set(MediaSources, SourceKind.Databases, true, login
            ? "ScreenScraper with your login, IGDB for store games, and libretro thumbnails."
            : "ScreenScraper is not used until your login is entered below. Until then only libretro thumbnails are: box art, title screens and screenshots.");
        Set(MediaSources, SourceKind.Web, true, "Wikipedia: the picture on the game's article, as its cover.");
        var painter = MediaEngine?.Id is null ? null : MediaEngine.Name;
        Set(MediaSources, SourceKind.Ai, painter is not null, painter is not null
            ? $"{painter} paints a cover. Each cover is paid for from your account with it."
            : "Needs an AI engine that makes pictures: choose OpenAI or Google Gemini for media on the AI Engine tab.");
        var databases = AppServices.BuildHasIgdb || login;
        Set(InfoSources, SourceKind.Databases, databases, databases
            ? login ? "ScreenScraper with your login, and IGDB." : "IGDB. ScreenScraper joins in once your login is entered below."
            : "Enter your ScreenScraper login below to use this.");
        Set(InfoSources, SourceKind.Web, true, "Wikipedia: the opening of the game's article.");
        Set(InfoSources, SourceKind.Ai, true,
            $"{EngineName(InfoEngineId)} tidies what the web search found into a short description, using only what it says. It never describes a game from its name alone.");
    }

    [ObservableProperty]
    public partial RegionOption Region { get; set; }

    [ObservableProperty]
    public partial string ScreenScraperUser { get; set; }

    [ObservableProperty]
    public partial string ScreenScraperPassword { get; set; }

    public string ScreenScraperStatus { get; } = AppServices.BuildHasScreenScraper
        ? "Retro Mania's ScreenScraper developer access is built in."
        : "Retro Mania's ScreenScraper developer access isn't in this build yet, so ScreenScraper isn't used. Your login is kept for when it is.";

    [ObservableProperty]
    public partial string MetadataProgress { get; set; } = "";

    /// <summary>Saves the artwork and account settings. Called when the window closes.</summary>
    /// <summary>The choices that take effect as they are ticked, as they stood when Settings opened.</summary>
    private (bool Bezels, BezelStyle Style, bool Fallback, bool Resume, bool BigScreen, bool DupesOnImport,
        RetroMania.Core.Ai.VoiceMode Voice, bool Speaks, RetroMania.Core.Ai.VoiceModels Models)? _atOpen;

    /// <summary>Notes how things stand, so that Cancel can put them back.</summary>
    public void Remember() => _atOpen = (_services.BezelsEnabled, _services.BezelStyle, _services.BezelSystemFallback, _services.AutoResume,
        _services.StartInBigScreen, _services.RemoveDuplicatesOnImport, _services.Voice.Mode, _services.Voice.SpeakAnswers, _services.Voice.Models);

    /// <summary>
    /// Cancel: nothing typed or ticked is saved, and the few choices that take effect at once are put back.
    /// What a button has already done (a theme applied, an emulator installed, a folder chosen) stays done.
    /// </summary>
    public void CancelChanges()
    {
        if (_atOpen is not { } was)
            return;
        _services.BezelsEnabled = was.Bezels;
        _services.BezelStyle = was.Style;
        _services.BezelSystemFallback = was.Fallback;
        _services.AutoResume = was.Resume;
        _services.StartInBigScreen = was.BigScreen;
        _services.RemoveDuplicatesOnImport = was.DupesOnImport;
        _services.Voice.Mode = was.Voice;
        _services.Voice.SpeakAnswers = was.Speaks;
        _services.Voice.Models = was.Models;
    }

    public void SaveMetadataSettings()
    {
        // The engines first: the sources saved next may send games for another look, which uses them.
        SaveListAi();
        SaveAssist();
        _services.MetadataSettings = BuildSettings();
        _services.MainDisplay = MainDisplay.Order;
        _services.ThumbDisplay = ThumbDisplay.Order;
        // After the source lists, so that turning it on with the AI newly ticked for info sends games for another look.
        _services.AiInfoWebSearch = _pendingWebSearch;
        SaveSteamKey();
        SaveRetroAchievements();
        SaveDuplicates();
        SaveUpdateChoices();
    }

    // ---------- Intelligent game lists ----------

    [ObservableProperty]
    public partial bool ListAiOllama { get; set; }

    [ObservableProperty]
    public partial bool ListAiClaude { get; set; }

    /// <summary>The models offered for Ollama: the chosen list, and any others already downloaded.</summary>
    public ObservableCollection<string> OllamaModels { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OllamaModelNote))]
    public partial string? OllamaModel { get; set; } = "";

    /// <summary>The pros and cons of the model picked.</summary>
    public string OllamaModelNote => Mania.Common.Ai.ModelGuide.DescribeOllama(PickedOllamaModel);

    private string PickedOllamaModel => string.IsNullOrWhiteSpace(OllamaModel) ? AppServices.DefaultOllamaModel : OllamaModel.Trim();

    /// <summary>True when no Ollama answers and the Mania programs have no copy, so one can be installed.</summary>
    [ObservableProperty]
    public partial bool OllamaCanInstall { get; set; }

    /// <summary>What the shared Ollama takes up, or would.</summary>
    [ObservableProperty]
    public partial string OllamaStorage { get; set; } = "";

    public IReadOnlyList<string> ClaudeModels { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClaudeModelNote))]
    public partial string? ClaudeModel { get; set; }

    public string ClaudeModelNote => Mania.Common.Ai.ModelGuide.DescribeClaude(ClaudeModel ?? Mania.Common.Ai.ModelGuide.DefaultClaude);

    /// <summary>The pros and cons of the model picked for one of the other services.</summary>
    [ObservableProperty]
    public partial string AiModelNote { get; set; } = "";

    private readonly Dictionary<string, Mania.Common.Ai.AiModelInfo> _aiInfos = new(StringComparer.Ordinal);

    partial void OnAiModelTextChanged(string? value) =>
        AiModelNote = string.IsNullOrWhiteSpace(value) ? ""
            : Mania.Common.Ai.ModelGuide.Describe(_aiInfos.GetValueOrDefault(value) ?? new Mania.Common.Ai.AiModelInfo(value));

    [ObservableProperty]
    public partial string ClaudeApiKey { get; set; } = "";

    [ObservableProperty]
    public partial string OllamaStatus { get; set; } = "Checking for Ollama…";

    [ObservableProperty]
    public partial bool OllamaReady { get; set; }

    [ObservableProperty]
    public partial bool OllamaMissingModel { get; set; }

    [ObservableProperty]
    public partial bool OllamaNotRunning { get; set; }

    [ObservableProperty]
    public partial double OllamaProgress { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadOllamaModelCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallOllamaCommand))]
    public partial bool OllamaDownloading { get; set; }

    // ---------- The OpenAI-compatible services: one card, showing whichever is picked ----------

    /// <summary>The key and model typed for each service, kept while the window is open so switching between them loses nothing.</summary>
    private readonly Dictionary<string, (string Key, string Model)> _ai = [];
    private string? _aiShown;

    [ObservableProperty]
    public partial bool ListAiOpenAi { get; set; }

    [ObservableProperty]
    public partial bool ListAiGemini { get; set; }

    [ObservableProperty]
    public partial bool ListAiOpenRouter { get; set; }

    [ObservableProperty]
    public partial bool ListAiCustom { get; set; }

    partial void OnListAiOllamaChanged(bool value) => RefreshEngines();

    partial void OnListAiClaudeChanged(bool value) => RefreshEngines();

    partial void OnListAiOpenAiChanged(bool value) => RefreshEngines();

    partial void OnListAiGeminiChanged(bool value) => RefreshEngines();

    // ---------- An engine for each job: Retro Mania's own, one for game info, one for media ----------

    private bool _enginesLoaded;

    /// <summary>The engines that can tidy game info: all of them. The first follows the Retro Mania AI engine.</summary>
    public IReadOnlyList<EngineChoice> InfoEngines { get; } =
    [
        new("", "The same as the Retro Mania AI engine"),
        new("ollama", "Ollama on this PC"),
        new("claude", "Claude"),
        new("openai", "OpenAI"),
        new("gemini", "Google Gemini"),
        new("openrouter", "OpenRouter"),
        new(Mania.Common.Ai.AiService.Custom, "Another service or program"),
    ];

    /// <summary>The engines that can make media: only the ones that make pictures.</summary>
    public IReadOnlyList<EngineChoice> MediaEngines { get; } =
    [
        new(null, "None"),
        new("openai", "OpenAI"),
        new("gemini", "Google Gemini"),
    ];

    [ObservableProperty]
    public partial EngineChoice? InfoEngine { get; set; }

    [ObservableProperty]
    public partial EngineChoice? MediaEngine { get; set; }

    partial void OnInfoEngineChanged(EngineChoice? value) => RefreshEngines();

    partial void OnMediaEngineChanged(EngineChoice? value) => RefreshEngines();

    /// <summary>The Retro Mania AI engine: the one picked at the top of the tab.</summary>
    private string MainEngineId => ListAiClaude ? "claude" : ListAiOpenAi ? "openai" : ListAiGemini ? "gemini" : ListAiOpenRouter ? "openrouter"
        : ListAiCustom ? Mania.Common.Ai.AiService.Custom : "ollama";

    private string InfoEngineId => InfoEngine?.Id is { Length: > 0 } id ? id : MainEngineId;

    private string EngineName(string id) => InfoEngines.FirstOrDefault(e => e.Id == id)?.Name ?? id;

    /// <summary>True when Ollama is the engine for one of the jobs, so its card shows.</summary>
    [ObservableProperty]
    public partial bool ShowOllamaCard { get; set; }

    /// <summary>True when Claude is the engine for one of the jobs, so its card shows.</summary>
    [ObservableProperty]
    public partial bool ShowClaudeCard { get; set; }

    /// <summary>The OpenAI-compatible services that are the engine for one of the jobs: each needs its key entered.</summary>
    public ObservableCollection<EngineChoice> SetupServices { get; } = [];

    /// <summary>The service whose key and model the card is showing.</summary>
    [ObservableProperty]
    public partial EngineChoice? SetupService { get; set; }

    /// <summary>True when more than one service needs setting up, so the card offers a choice between them.</summary>
    [ObservableProperty]
    public partial bool SetupHasChoice { get; set; }

    /// <summary>True when the card is showing the user's own choice of service, which has an address to type.</summary>
    [ObservableProperty]
    public partial bool SetupIsCustom { get; set; }

    /// <summary>Which jobs the service on the card does, in words.</summary>
    [ObservableProperty]
    public partial string SetupUsedFor { get; set; } = "";

    partial void OnSetupServiceChanged(EngineChoice? value)
    {
        if (_enginesLoaded && !_refreshingEngines)
            ShowAiService();
    }

    private bool _refreshingEngines;

    /// <summary>
    /// Shows a card for every engine that does one of the jobs, so its login details can be entered, and says
    /// on the source lists whether the AI can be used.
    /// </summary>
    private void RefreshEngines()
    {
        if (!_enginesLoaded)
            return;
        var (main, info, media) = (MainEngineId, InfoEngineId, MediaEngine?.Id);
        AiWebSearchAvailable = RetroMania.Core.Ai.AiResearch.Supports(info);
        AiWebSearchHint = AiWebSearchAvailable
            ? $"For a game no other source has a description for, {EngineName(info)} searches the web and writes a few sentences from the pages it finds; "
              + "it writes nothing when it finds no page clearly about the game. Each search is paid for from your account, on top of the usual cost, "
              + "so there is a limit. The AI must be ticked for game info on the Artwork and info tab."
            : $"{EngineName(info)} can't search the web. Choose Claude or OpenAI as the game info engine to use this.";
        ShowOllamaCard = main == "ollama" || info == "ollama";
        ShowClaudeCard = main == "claude" || info == "claude";
        var inUse = new[] { main, info, media }.Where(id => Mania.Common.Ai.AiService.Find(id) is not null).Distinct().ToList();
        _refreshingEngines = true;
        if (!SetupServices.Select(s => s.Id).SequenceEqual(inUse))
        {
            var shown = SetupService?.Id;
            var added = inUse.FirstOrDefault(id => SetupServices.All(s => s.Id != id));
            SetupServices.Clear();
            foreach (var id in inUse)
                SetupServices.Add(new EngineChoice(id, EngineName(id!)));
            // A service just chosen for a job is the one to set up; otherwise the one that was showing stays.
            SetupService = SetupServices.FirstOrDefault(s => s.Id == added) ?? SetupServices.FirstOrDefault(s => s.Id == shown) ?? SetupServices.FirstOrDefault();
        }
        _refreshingEngines = false;
        SetupHasChoice = SetupServices.Count > 1;
        ShowAiService();
        ShowAssist();
        RefreshSources();
    }

    private void DescribeSetup()
    {
        var id = SetupService?.Id;
        var jobs = new List<string>();
        if (id == MainEngineId)
            jobs.Add("the Retro Mania AI engine");
        if (id == InfoEngineId)
            jobs.Add("game info");
        if (id == MediaEngine?.Id)
            jobs.Add("media");
        SetupUsedFor = jobs.Count == 0 ? "" : "Chosen above for " + string.Join(" and ", jobs) + ".";
        SetupIsCustom = id == Mania.Common.Ai.AiService.Custom;
    }

    // ---------- AI assisted image and info generation ----------

    private readonly Dictionary<string, string> _aiImage = [];
    private string? _aiImageShown;

    /// <summary>True when an engine that makes pictures is chosen for media.</summary>
    public bool AiAssistAvailable => MediaEngine?.Id is not null;

    [ObservableProperty]
    public partial string AiImageModel { get; set; } = "";

    /// <summary>The most covers to make in all, as typed.</summary>
    [ObservableProperty]
    public partial string AiCoverLimit { get; set; } = "";

    [ObservableProperty]
    public partial string AiCoversMade { get; set; } = "";

    private void ShowAssist()
    {
        // A drop-down with nothing picked for a moment must not wipe the choice.
        if (_aiImageShown is not null && !string.IsNullOrWhiteSpace(AiImageModel))
            _aiImage[_aiImageShown] = AiImageModel;
        var before = _aiImageShown;
        _aiImageShown = MediaEngine?.Id;
        var model = _aiImageShown is null ? "" : _aiImage.GetValueOrDefault(_aiImageShown, "") ?? "";
        // Another engine has other models: its list is filled before its choice is shown, so the choice is in it.
        if (before != _aiImageShown)
            AiImageModels.Clear();
        OfferImageModels(model);
        AiImageModel = model;
        OnPropertyChanged(nameof(AiAssistAvailable));
        if (_aiImageShown is { } shown)
            _ = FindOtherModels(shown);
    }

    /// <summary>Let the engine for game info search the web itself for a game nothing else knows.</summary>
    [ObservableProperty]
    public partial bool AiWebSearch { get; set; }

    /// <summary>Only Claude and OpenAI run web searches for the model.</summary>
    [ObservableProperty]
    public partial bool AiWebSearchAvailable { get; set; }

    [ObservableProperty]
    public partial string AiWebSearchHint { get; set; } = "";

    [ObservableProperty]
    public partial string AiSearchLimit { get; set; } = "";

    [ObservableProperty]
    public partial string AiSearchesMade { get; set; } = "";

    // ---------- Saves and play history shared between PCs ----------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSyncing))]
    public partial string SyncFolder { get; set; } = "";

    [ObservableProperty]
    public partial string SyncStatus { get; set; } = "";

    public bool IsSyncing => SyncFolder.Length > 0;

    [RelayCommand]
    private async Task ChooseSyncFolder()
    {
        if (PickFolder is null || await PickFolder("Choose a folder inside OneDrive, Dropbox or another service all your PCs share") is not { } folder)
            return;
        _services.SyncFolder = folder;
        SyncFolder = folder;
        await SyncNow();
    }

    [RelayCommand]
    private async Task SyncNow()
    {
        if (!IsSyncing)
            return;
        SyncStatus = "Syncing…";
        SyncStatus = await _services.SyncNowAsync();
    }

    [RelayCommand]
    private void StopSyncing()
    {
        _services.SyncFolder = null;
        SyncFolder = "";
        SyncStatus = "Syncing is off. What is in the shared folder stays there.";
    }

    // ---------- The Virtual Assistant's voice ----------

    public IReadOnlyList<string> VoiceChoices { get; } =
    [
        "Off",
        "Windows speech: free, and nothing leaves this PC",
        "AI voice (OpenAI): more accurate, costs a little",
    ];

    private bool _voiceLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VoiceIsOn), nameof(VoiceIsAi), nameof(VoiceNote))]
    public partial int VoiceChoice { get; set; }

    [ObservableProperty]
    public partial bool VoiceSpeaks { get; set; } = true;

    [ObservableProperty]
    public partial string VoiceListenModel { get; set; } = "";

    [ObservableProperty]
    public partial string VoiceSpeakModel { get; set; } = "";

    [ObservableProperty]
    public partial string VoiceName { get; set; } = "";

    public bool VoiceIsOn => VoiceChoice != 0;

    public bool VoiceIsAi => VoiceChoice == 2;

    public string VoiceNote => VoiceChoice switch
    {
        1 => "Uses the speech recognition and voice that come with Windows, for the language Windows is set to. It needs a microphone.",
        2 => string.IsNullOrWhiteSpace(_services.AiKey("openai"))
            ? "Needs your OpenAI API key: choose OpenAI as an AI above and add the key there. Your recorded question is sent to OpenAI."
            : "Uses your OpenAI API key, whichever AI answers the question. Your recorded question is sent to OpenAI, and each question and spoken answer costs a fraction of a cent.",
        _ => "With a voice chosen, the Virtual Assistant has a Speak button, and Big Screen's assistant a \"Speak a question\" entry.",
    };

    public ObservableCollection<string> VoiceListenModels { get; } = [];

    public ObservableCollection<string> VoiceSpeakModels { get; } = [];

    public ObservableCollection<string> VoiceNames { get; } = [];

    public ObservableCollection<string> AiImageModels { get; } = [];

    /// <summary>What each service said it offers, kept while Settings is open so it is asked once.</summary>
    private readonly Dictionary<string, Mania.Common.Ai.OtherModels> _otherModels = [];

    /// <summary>Makes a drop-down offer <paramref name="items"/> without ever taking away what is chosen in it.</summary>
    private static void Offer(ObservableCollection<string> list, IReadOnlyList<string> items)
    {
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (!items.Contains(list[i]))
                list.RemoveAt(i);
        }
        for (var i = 0; i < items.Count; i++)
        {
            if (!list.Contains(items[i]))
                list.Insert(Math.Min(i, list.Count), items[i]);
        }
    }

    private void OfferVoiceModels()
    {
        var found = _otherModels.GetValueOrDefault("openai");
        Offer(VoiceListenModels, Mania.Common.Ai.OtherModels.Choices(found?.Listen, VoiceListenModel, "gpt-4o-transcribe", "gpt-4o-mini-transcribe", "whisper-1"));
        Offer(VoiceSpeakModels, Mania.Common.Ai.OtherModels.Choices(found?.Speak, VoiceSpeakModel, "gpt-4o-mini-tts", "tts-1", "tts-1-hd"));
        Offer(VoiceNames, Mania.Common.Ai.OtherModels.Choices(Mania.Common.Ai.OtherModels.Voices, VoiceName));
    }

    private void OfferImageModels(string? chosen = null)
    {
        if (_aiImageShown is not { } id)
            return;
        chosen ??= AiImageModel;
        var usual = RetroMania.Core.Ai.OpenAiAssist.ImageModels.GetValueOrDefault(id, "");
        Offer(AiImageModels, Mania.Common.Ai.OtherModels.Choices(_otherModels.GetValueOrDefault(id)?.Picture, chosen, usual));
    }

    /// <summary>Asks a service, once, which listening, speaking and picture models the saved key can use, and fills the drop-downs.</summary>
    private async Task FindOtherModels(string serviceId)
    {
        if (_otherModels.ContainsKey(serviceId) || string.IsNullOrWhiteSpace(_services.AiKey(serviceId))
            || Mania.Common.Ai.AiService.Find(serviceId) is not { } service)
            return;
        try
        {
            _otherModels[serviceId] = await _services.AiChat(service).OtherModelsAsync(CancellationToken.None);
        }
        catch (Mania.Common.Ai.AiChatException)
        {
            // The usual names stay on offer.
            return;
        }
        if (serviceId == "openai")
            OfferVoiceModels();
        if (serviceId == _aiImageShown)
            OfferImageModels();
    }

    private void LoadVoice()
    {
        _voiceLoading = true;
        var models = _services.Voice.Models;
        (VoiceListenModel, VoiceSpeakModel, VoiceName) = (models.Listen, models.Speak, models.Voice);
        OfferVoiceModels();
        VoiceChoice = (int)_services.Voice.Mode;
        VoiceSpeaks = _services.Voice.SpeakAnswers;
        _voiceLoading = false;
        if (VoiceIsAi)
            _ = FindOtherModels("openai");
    }

    private void SaveVoice()
    {
        if (_voiceLoading)
            return;
        _services.Voice.Mode = (RetroMania.Core.Ai.VoiceMode)Math.Clamp(VoiceChoice, 0, 2);
        _services.Voice.SpeakAnswers = VoiceSpeaks;
        // A drop-down with nothing picked for a moment keeps what was saved.
        var saved = _services.Voice.Models;
        static string Or(string? picked, string saved) => string.IsNullOrWhiteSpace(picked) ? saved : picked;
        _services.Voice.Models = new(Or(VoiceListenModel, saved.Listen), Or(VoiceSpeakModel, saved.Speak), Or(VoiceName, saved.Voice));
    }

    partial void OnVoiceChoiceChanged(int value)
    {
        SaveVoice();
        if (value == 2 && !_voiceLoading)
            _ = FindOtherModels("openai");
    }

    partial void OnVoiceSpeaksChanged(bool value) => SaveVoice();

    partial void OnVoiceListenModelChanged(string value) => SaveVoice();

    partial void OnVoiceSpeakModelChanged(string value) => SaveVoice();

    partial void OnVoiceNameChanged(string value) => SaveVoice();

    /// <summary>What the AI has been used for this month, a line for each job and engine.</summary>
    [ObservableProperty]
    public partial string AiUsageText { get; set; } = "";

    public string AiUsageHeading => "AI USE IN " + DateTime.Now.ToString("MMMM yyyy", CultureInfo.CurrentCulture).ToUpper(CultureInfo.CurrentCulture);

    [RelayCommand]
    private void RefreshAiUsage()
    {
        var lines = _services.AiUsageThisMonth();
        AiUsageText = lines.Count == 0 ? "The AI hasn't been used yet this month." : string.Join("\n", lines);
    }

    private bool _pendingWebSearch;

    private void SaveAssist()
    {
        if (int.TryParse(AiSearchLimit, NumberStyles.Integer, CultureInfo.CurrentCulture, out var searches))
            _services.AiSearchLimit = searches;
        // A drop-down with nothing picked for a moment must not wipe the choice.
        if (_aiImageShown is not null && !string.IsNullOrWhiteSpace(AiImageModel))
            _aiImage[_aiImageShown] = AiImageModel;
        foreach (var (id, model) in _aiImage)
            _services.SetAiImageModel(id, model);
        if (int.TryParse(AiCoverLimit, NumberStyles.Integer, CultureInfo.CurrentCulture, out var limit))
            _services.AiCoverLimit = limit;
        // Whether the AI is used for info and media is ticked in the source lists, and saved with them.
        _services.InfoAiChoice = InfoEngine?.Id is { Length: > 0 } info ? info : null;
        _services.MediaAi = MediaEngine?.Id;
        _pendingWebSearch = AiWebSearch && AiWebSearchAvailable;
    }

    partial void OnListAiOpenRouterChanged(bool value) => RefreshEngines();

    partial void OnListAiCustomChanged(bool value) => RefreshEngines();

    /// <summary>The OpenAI-compatible service whose card is showing.</summary>
    private string? PickedAiService => SetupService?.Id;

    /// <summary>True when one of the OpenAI-compatible services is picked, so its card shows.</summary>
    [ObservableProperty]
    public partial bool ListAiOther { get; set; }

    [ObservableProperty]
    public partial string AiServiceHeading { get; set; } = "";

    [ObservableProperty]
    public partial string AiServiceHint { get; set; } = "";

    [ObservableProperty]
    public partial bool AiHasKeyPage { get; set; }

    [ObservableProperty]
    public partial string AiKeyText { get; set; } = "";

    [ObservableProperty]
    public partial string? AiModelText { get; set; } = "";

    [ObservableProperty]
    public partial string CustomAiUrl { get; set; } = "";

    [ObservableProperty]
    public partial string AiStatus { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FindAiModelsCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestAiCommand))]
    [NotifyCanExecuteChangedFor(nameof(CheckClaudeCommand))]
    public partial bool AiBusy { get; set; }

    [ObservableProperty]
    public partial string ClaudeCheckStatus { get; set; } = "";

    /// <summary>Asks Claude for one small list with the sign-in or key and the model shown, to prove they are valid.</summary>
    [RelayCommand(CanExecute = nameof(AiIdle))]
    private async Task CheckClaude()
    {
        AiBusy = true;
        ClaudeCheckStatus = "Asking Claude for a test list…";
        try
        {
            var key = string.IsNullOrWhiteSpace(ClaudeApiKey) ? null : ClaudeApiKey.Trim();
            var model = ClaudeModel ?? Mania.Common.Ai.ModelGuide.DefaultClaude;
            var rules = await new RetroMania.Core.Lists.ClaudeListWriter(key, model)
                .WriteAsync("platform games from the 1990s", _services.ListContext(), CancellationToken.None);
            ClaudeCheckStatus = $"✓ The login details are valid. Claude answered with a list called \u201c{rules.Name}\u201d.";
        }
        catch (RetroMania.Core.Lists.ListWriterException e)
        {
            ClaudeCheckStatus = e.Message;
        }
        finally
        {
            AiBusy = false;
        }
    }

    public ObservableCollection<string> AiModels { get; } = [];

    /// <summary>Keeps what was typed for the service that was showing, then shows the one now picked.</summary>
    private void ShowAiService()
    {
        var picked = PickedAiService;
        DescribeSetup();
        if (picked == _aiShown)
            return;
        if (_aiShown is not null)
            _ai[_aiShown] = (AiKeyText, AiModelText ?? "");
        _aiShown = picked;
        ListAiOther = picked is not null;
        if (picked is null || Mania.Common.Ai.AiService.Find(picked) is not { } service)
            return;
        AiModels.Clear();
        _aiInfos.Clear();
        AiStatus = "";
        var (savedKey, savedModel) = _ai[picked];
        // The model chosen before is in the list from the start, so the box is never empty for it.
        if (savedModel.Length > 0)
            AiModels.Add(savedModel);
        AiKeyText = savedKey;
        AiModelText = savedModel.Length > 0 ? savedModel : null;
        AiHasKeyPage = service.KeyPage is not null;
        AiServiceHeading = service.Id == Mania.Common.Ai.AiService.Custom ? "ANOTHER SERVICE" : service.Name.ToUpperInvariant();
        AiServiceHint = service.Id switch
        {
            "openai" => "Uses an OpenAI API account, which is separate from a ChatGPT subscription and is billed by use. Make a key, paste it here, then press Find models and pick one.",
            "gemini" => "Uses a Gemini API key from Google AI Studio. Make a key, paste it here, then press Find models and pick one.",
            "openrouter" => "One OpenRouter account and key reaches models from many makers, some of them free. Make a key, paste it here, then press Find models and pick one.",
            _ => "For any service or program with an OpenAI-compatible API: Mistral, Groq, DeepSeek, xAI, or a program on this PC such as LM Studio (http://localhost:1234/v1). Type its address, which usually ends in /v1, and its key if it needs one, then press Find models.",
        };
        // With a key (or an address) already there, the list of models is fetched straight away.
        if (savedKey.Length > 0 || (service.Id == Mania.Common.Ai.AiService.Custom && CustomAiUrl.Trim().Length > 0))
            _ = FindAiModels();
    }

    private Mania.Common.Ai.OpenAiChat? PickedAiChat() =>
        PickedAiService is { } id && Mania.Common.Ai.AiService.Find(id) is { } service
            ? _services.AiChat(service, CustomAiUrl.Trim(), AiKeyText.Trim(), (AiModelText ?? "").Trim()) : null;

    private bool AiIdle() => !AiBusy;

    /// <summary>Asks the service which models this key can use, to choose from.</summary>
    [RelayCommand(CanExecute = nameof(AiIdle))]
    private async Task FindAiModels()
    {
        if (PickedAiChat() is not { } chat)
            return;
        AiBusy = true;
        AiStatus = "Asking for its models…";
        try
        {
            var infos = await chat.ModelInfosAsync(CancellationToken.None);
            var models = infos.Select(i => i.Id).ToList();
            var chosen = AiModelText;
            _aiInfos.Clear();
            foreach (var info in infos)
                _aiInfos[info.Id] = info;
            AiModels.Clear();
            // The model chosen before stays offered even if the service no longer lists it.
            if (!string.IsNullOrWhiteSpace(chosen) && !models.Contains(chosen))
                AiModels.Add(chosen);
            foreach (var model in models)
                AiModels.Add(model);
            // Refilling the list must not wipe what was chosen; a service with one model needs no choosing.
            AiModelText = string.IsNullOrWhiteSpace(chosen) ? (models.Count == 1 ? models[0] : null) : chosen;
            OnAiModelTextChanged(AiModelText);
            AiStatus = models.Count == 0 ? "It listed no models, so there is nothing to choose from here."
                : models.Count == 1 ? $"✓ One model found: {models[0]}."
                : $"✓ {models.Count:N0} models found. Pick one from the Model box.";
        }
        catch (Mania.Common.Ai.AiChatException e)
        {
            AiStatus = e.Message;
        }
        finally
        {
            AiBusy = false;
        }
    }

    /// <summary>Makes one small list with what is typed, to show the key and model work before saving.</summary>
    [RelayCommand(CanExecute = nameof(AiIdle))]
    private async Task TestAi()
    {
        if (PickedAiChat() is not { } chat)
            return;
        AiBusy = true;
        AiStatus = "Asking it for a test list…";
        try
        {
            var rules = await new RetroMania.Core.Ai.OpenAiListWriter(chat).WriteAsync("platform games from the 1990s", _services.ListContext(), CancellationToken.None);
            AiStatus = $"✓ The login details are valid. It answered with a list called \u201c{rules.Name}\u201d.";
        }
        catch (RetroMania.Core.Lists.ListWriterException e)
        {
            AiStatus = e.Message;
        }
        finally
        {
            AiBusy = false;
        }
    }

    [RelayCommand]
    private void OpenAiKeyPage()
    {
        if (PickedAiService is { } id && Mania.Common.Ai.AiService.Find(id)?.KeyPage is { } page)
            Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
    }

    private void SaveListAi()
    {
        if (_aiShown is not null)
            _ai[_aiShown] = (AiKeyText, AiModelText ?? "");
        foreach (var (id, (aiKey, aiModel)) in _ai)
        {
            var trimmed = string.IsNullOrWhiteSpace(aiKey) ? null : aiKey.Trim();
            if (trimmed != _services.AiKey(id))
                _services.SetAiKey(id, trimmed);
            _services.SetAiModel(id, aiModel.Trim());
        }
        _services.CustomAiUrl = CustomAiUrl.Trim();
        _services.ListAi = MainEngineId;
        _services.OllamaModel = PickedOllamaModel;
        _services.ClaudeModel = ClaudeModel ?? Mania.Common.Ai.ModelGuide.DefaultClaude;
        var key = string.IsNullOrWhiteSpace(ClaudeApiKey) ? null : ClaudeApiKey.Trim();
        if (key != _services.ClaudeApiKey)
            _services.ClaudeApiKey = key;
    }

    partial void OnOllamaModelChanged(string? value) => _ = CheckOllamaAsync();

    /// <summary>Looks for Ollama on this PC and the model, and says what is missing.</summary>
    [RelayCommand]
    private async Task CheckOllamaAsync()
    {
        if (OllamaDownloading)
            return;
        var model = PickedOllamaModel;
        // The shared copy is started here when nothing is answering.
        var own = _services.Ollama;
        if (own.IsInstalled)
            await own.EnsureRunningAsync(CancellationToken.None);
        var models = await Mania.Common.Ai.OllamaLocal.ModelsAsync(_services.Http, CancellationToken.None);
        OllamaNotRunning = models is null;
        OllamaCanInstall = models is null && !own.IsInstalled;
        var has = models is not null && models.Any(m => m == model || m == model + ":latest");
        OllamaMissingModel = models is not null && !has;
        OllamaReady = has;
        // Models downloaded already are offered too, whatever they are.
        foreach (var m in models ?? [])
        {
            var name = m.EndsWith(":latest", StringComparison.Ordinal) ? m[..^":latest".Length] : m;
            if (!OllamaModels.Contains(name) && !OllamaModels.Contains(m))
                OllamaModels.Add(m);
        }
        OllamaStatus = models is null
            ? own.IsInstalled ? "The Mania programs' Ollama didn't start. Press Check again."
                : "Ollama isn't on this PC yet. Retro Mania can install it for all the Mania programs, or you can install it yourself and press Check again."
            : has ? $"✓ Ollama is running and has {model}."
            : $"Ollama is running but doesn't have {model} yet. Press Download the model.";
        var folder = own.Folder;
        var used = own.IsInstalled ? await Task.Run(own.UsedBytes) : 0;
        OllamaStorage = own.IsInstalled
            ? $"The Mania programs' Ollama and its models are using {RetroMania.Core.Library.LibraryBackup.Size(used)} in {folder}."
            : OllamaCanInstall
                ? $"Installing downloads {Mania.Common.Ai.OllamaLocal.DownloadSize} and takes {Mania.Common.Ai.OllamaLocal.InstalledSize} in {folder}. The model is on top of that: its size is in the note above. Nothing is installed into Windows."
                : "This is an Ollama you installed yourself, so its models are kept where it keeps them, not in the Mania programs' folder.";
    }

    /// <summary>Downloads Ollama into the shared folder, starts it, then downloads the model picked.</summary>
    [RelayCommand(CanExecute = nameof(CanDownloadOllamaModel))]
    private async Task InstallOllama()
    {
        OllamaDownloading = true;
        var ok = false;
        try
        {
            var progress = new Progress<(string Status, double Fraction)>(p =>
            {
                OllamaProgress = p.Fraction * 100;
                OllamaStatus = p.Status;
            });
            await _services.InstallOllamaAsync(progress, CancellationToken.None);
            ok = true;
        }
        catch (Mania.Common.Ai.AiChatException e)
        {
            OllamaStatus = e.Message;
        }
        finally
        {
            OllamaDownloading = false;
        }
        if (!ok)
            return;
        await CheckOllamaAsync();
        if (OllamaMissingModel)
            await DownloadOllamaModel();
    }

    [RelayCommand(CanExecute = nameof(CanDownloadOllamaModel))]
    private async Task DownloadOllamaModel()
    {
        var model = PickedOllamaModel;
        OllamaDownloading = true;
        try
        {
            var progress = new Progress<(string Status, double Fraction)>(p =>
            {
                OllamaProgress = p.Fraction < 0 ? 0 : p.Fraction * 100;
                OllamaStatus = p.Fraction >= 0 ? $"Downloading {model}: {p.Fraction:P0}" : $"{model}: {p.Status}";
            });
            await Mania.Common.Ai.OllamaLocal.PullAsync(_services.Http, model, progress, CancellationToken.None);
            await CheckOllamaAsync();
        }
        catch (Mania.Common.Ai.AiChatException e)
        {
            OllamaStatus = e.Message;
        }
        finally
        {
            OllamaDownloading = false;
        }
    }

    private bool CanDownloadOllamaModel() => !OllamaDownloading;

    [RelayCommand]
    private void OpenOllamaSite() =>
        Process.Start(new ProcessStartInfo("https://ollama.com/download/windows") { UseShellExecute = true });

    [ObservableProperty]
    public partial string ClaudeSignInStatus { get; set; } = "";

    // ---------- Duplicate games ----------

    public string[] DupesRegions { get; } = ["Europe", "USA", "Japan", "World"];

    [ObservableProperty]
    public partial bool DupesKeepRegions { get; set; }

    [ObservableProperty]
    public partial bool DupesOneCopy { get; set; }

    [ObservableProperty]
    public partial string DupesRegion { get; set; } = "Europe";

    [ObservableProperty]
    public partial bool DupesOnImport { get; set; }

    /// <summary>The machines duplicates can be looked for on: the whole library, or one ROM machine.</summary>
    public IEnumerable<ScanScope> DupesScopes => ScanScopes.Where(s => s.PlatformId is null || RetroMania.Core.Library.Duplicates.Applies(s.PlatformId));

    [ObservableProperty]
    public partial ScanScope? DupesScope { get; set; }

    [ObservableProperty]
    public partial string DupesStatus { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDupesFound))]
    [NotifyCanExecuteChangedFor(nameof(RemoveDuplicatesCommand))]
    public partial IReadOnlyList<RetroMania.Core.Library.DuplicateGroup> DupesFound { get; set; } = [];

    public bool HasDupesFound => DupesFound.Count > 0 || SplitFound.Count > 0;

    /// <summary>Games filed as one entry per disk, which are joined into one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDupesFound))]
    [NotifyCanExecuteChangedFor(nameof(RemoveDuplicatesCommand))]
    public partial IReadOnlyList<RetroMania.Core.Library.SplitGame> SplitFound { get; set; } = [];

    /// <summary>Games that are in the library from more than one source: the user chooses which copy stays.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSourceConflicts), nameof(SourceConflictsText))]
    public partial IReadOnlyList<RetroMania.Core.Library.SourceConflict> SourceConflicts { get; set; } = [];

    public bool HasSourceConflicts => SourceConflicts.Count > 0;

    public string SourceConflictsText => SourceConflicts.Count == 0 ? ""
        : $"{SourceConflicts.Count:N0} {(SourceConflicts.Count == 1 ? "game is" : "games are")} in your library from more than one source ("
          + string.Join("; ", SourceConflicts.Select(c => string.Join(" and ", c.Sources.Select(s => s.Source))).Distinct().Take(3))
          + "). These are never removed automatically: you choose which copy to keep.";

    /// <summary>
    /// Goes through the games found from more than one source, asking which copy to keep. An answer given
    /// "for the rest" is used for the other games from the same sources; a game from other sources is asked about.
    /// </summary>
    /// <param name="ask">Shows the question: the game, and how many more share its sources. Null stops asking.</param>
    public async Task ChooseSourcesAsync(Func<RetroMania.Core.Library.SourceConflict, int, Task<SourceAnswer?>> ask)
    {
        if (DupesBusy || SourceConflicts.Count == 0)
            return;
        DupesBusy = true;
        try
        {
            var all = SourceConflicts;
            var remembered = new Dictionary<string, string?>();
            var removed = 0;
            var decided = 0;
            for (var i = 0; i < all.Count; i++)
            {
                var conflict = all[i];
                string? keep;
                if (remembered.TryGetValue(conflict.SourcesKey, out var same))
                {
                    keep = same;
                }
                else
                {
                    var others = all.Skip(i + 1).Count(c => c.SourcesKey == conflict.SourcesKey);
                    if (await ask(conflict, others) is not { } answer)
                        break;
                    keep = answer.KeepSource;
                    if (answer.ForTheRest)
                        remembered[conflict.SourcesKey] = keep;
                }
                decided++;
                if (keep is not null)
                    removed += await Task.Run(() => RetroMania.Core.Library.Duplicates.KeepSource(_services.Db, conflict, keep));
            }
            SourceConflicts = all.Skip(decided).ToList();
            DupesStatus = removed == 0
                ? "No copies were removed."
                : $"Removed {removed:N0} {(removed == 1 ? "copy" : "copies")} from your library. The files are still on your drive.";
            RemovedCount = _services.Db.CountRemovedGames();
        }
        finally
        {
            DupesBusy = false;
        }
    }

    /// <summary>The first games found, in words, so the user can see what would go before removing anything.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> DupesPreview { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestoreText), nameof(HasRemoved))]
    [NotifyCanExecuteChangedFor(nameof(RestoreDuplicatesCommand))]
    public partial int RemovedCount { get; set; }

    public bool HasRemoved => RemovedCount > 0;

    public string RestoreText => RemovedCount == 1 ? "Bring back 1 removed duplicate" : $"Bring back {RemovedCount:N0} removed duplicates";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FindDuplicatesCommand), nameof(RemoveDuplicatesCommand), nameof(RestoreDuplicatesCommand))]
    public partial bool DupesBusy { get; set; }

    private RetroMania.Core.Library.DuplicateOptions DupesOptions => new(DupesKeepRegions, DupesRegion);

    private void SaveDuplicates()
    {
        _services.DuplicateOptions = DupesOptions;
        _services.RemoveDuplicatesOnImport = DupesOnImport;
    }

    partial void OnDupesKeepRegionsChanged(bool value) => ClearDupes();
    partial void OnDupesRegionChanged(string value) => ClearDupes();
    partial void OnDupesScopeChanged(ScanScope? value) => ClearDupes();
    partial void OnDupesOnImportChanged(bool value) => _services.RemoveDuplicatesOnImport = value;

    private void ClearDupes()
    {
        DupesFound = [];
        SplitFound = [];
        DupesPreview = [];
        SourceConflicts = [];
        DupesStatus = "";
    }

    private bool CanUseDupes() => !DupesBusy;

    /// <summary>Looks for duplicates and shows what would be removed, without removing anything yet.</summary>
    [RelayCommand(CanExecute = nameof(CanUseDupes))]
    private async Task FindDuplicates()
    {
        DupesBusy = true;
        try
        {
            SaveDuplicates();
            var options = DupesOptions;
            var platform = DupesScope?.PlatformId;
            // Split games first: once joined they are no longer taken for copies of each other.
            var split = await Task.Run(() => RetroMania.Core.Library.Duplicates.FindSplitDisks(_services.Db, platform));
            SplitFound = split;
            var found = await Task.Run(() => RetroMania.Core.Library.Duplicates.Find(_services.Db, options, platform));
            DupesFound = found;
            SourceConflicts = await Task.Run(() => RetroMania.Core.Library.Duplicates.FindAcrossSources(_services.Db, platform));
            var copies = found.Sum(g => g.Remove.Count);
            DupesStatus = copies == 0
                ? SourceConflicts.Count > 0 ? "No duplicates to remove automatically." : "No duplicates found."
                : $"Found {copies:N0} {(copies == 1 ? "copy" : "copies")} to remove, from {found.Count:N0} {(found.Count == 1 ? "game" : "games")}. The best copy of each stays. Favourites and games you've played always stay.";
            if (split.Count > 0)
                DupesStatus = (copies == 0 ? "" : DupesStatus + " ")
                    + $"{split.Count:N0} {(split.Count == 1 ? "game is" : "games are")} listed once for each disk and will be joined into one entry; no files are removed.";
            DupesPreview = split.Take(100).Select(g => $"{g.Title} ({PlatformCatalog.Find(g.PlatformId)?.Name ?? g.PlatformId}): joining {g.Join.Count + 1} entries into one game")
                .Concat(found.Take(300).Select(g =>
                $"{g.Title} ({PlatformCatalog.Find(g.PlatformId)?.Name ?? g.PlatformId}): keeping {Describe(g.Keep)}; removing {g.Remove.Count}: "
                + string.Join("; ", g.Remove.Take(4).Select(Describe)) + (g.Remove.Count > 4 ? "…" : ""))).ToList();
        }
        finally
        {
            DupesBusy = false;
        }
    }

    private string Describe(RetroMania.Core.Data.GameRecord g)
    {
        var file = _services.Db.GetFiles(g.Id).FirstOrDefault()?.RelativePath;
        return file is null ? g.Title : Path.GetFileNameWithoutExtension(file);
    }

    private bool CanRemoveDuplicates() => !DupesBusy && HasDupesFound;

    [RelayCommand(CanExecute = nameof(CanRemoveDuplicates))]
    private async Task RemoveDuplicates()
    {
        DupesBusy = true;
        try
        {
            var found = DupesFound;
            var split = SplitFound;
            var joined = await Task.Run(() => RetroMania.Core.Library.Duplicates.JoinSplitDisks(_services.Db, split));
            var removed = await Task.Run(() => RetroMania.Core.Library.Duplicates.Remove(_services.Db, found));
            DupesFound = [];
            SplitFound = [];
            DupesPreview = [];
            DupesStatus = $"Removed {removed:N0} {(removed == 1 ? "duplicate" : "duplicates")} from your library. The files are still on your drive."
                + (joined == 0 ? "" : $" Joined {split.Count:N0} {(split.Count == 1 ? "game" : "games")} that had an entry for each disk.");
            RemovedCount = _services.Db.CountRemovedGames();
        }
        finally
        {
            DupesBusy = false;
        }
    }

    private bool CanRestoreDuplicates() => !DupesBusy && RemovedCount > 0;

    [RelayCommand(CanExecute = nameof(CanRestoreDuplicates))]
    private async Task RestoreDuplicates()
    {
        DupesBusy = true;
        try
        {
            var restored = await Task.Run(() => _services.Db.RestoreRemovedGames());
            ClearDupes();
            DupesStatus = $"Brought back {restored:N0} {(restored == 1 ? "game" : "games")}. Their artwork and info will be looked up again.";
            RemovedCount = _services.Db.CountRemovedGames();
            _services.Metadata.Start();
        }
        finally
        {
            DupesBusy = false;
        }
    }

    /// <summary>
    /// Signs in to a Claude Console account in the browser with Anthropic's ant tool, so no key is needed.
    /// Without ant on this PC, opens the page that explains how to get it.
    /// </summary>
    [RelayCommand]
    private void SignInToClaude()
    {
        var ant = FindOnPath("ant.exe");
        if (ant is null)
        {
            ClaudeSignInStatus = "Anthropic's ant tool isn't on this PC. The page that opened shows how to install it; then press Sign in again.";
            Process.Start(new ProcessStartInfo("https://platform.claude.com/docs/en/cli-sdks-libraries/cli/quickstart") { UseShellExecute = true });
            return;
        }
        Process.Start(new ProcessStartInfo("cmd.exe", $"/k \"\"{ant}\" auth login\"") { UseShellExecute = true });
        ClaudeSignInStatus = "Finish signing in in your browser. Leave the API key empty to use this sign-in.";
    }

    private static string? FindOnPath(string file) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir.Trim('"'), file)).FirstOrDefault(File.Exists);

    [RelayCommand]
    private void OpenClaudeKeyPage() =>
        Process.Start(new ProcessStartInfo("https://platform.claude.com/settings/keys") { UseShellExecute = true });

    // ---------- RetroAchievements ----------

    [ObservableProperty]
    public partial string RaUser { get; set; }

    [ObservableProperty]
    public partial string RaKey { get; set; }

    [ObservableProperty]
    public partial string RaPassword { get; set; }

    [ObservableProperty]
    public partial bool RaInRetroArch { get; set; }

    [ObservableProperty]
    public partial bool RaHardcore { get; set; }

    [ObservableProperty]
    public partial string RaTestResult { get; set; } = "";

    [ObservableProperty]
    public partial bool RaTestOk { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestRetroAchievementsCommand))]
    public partial bool RaTesting { get; set; }

    private void SaveRetroAchievements()
    {
        static string? Clean(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        if (Clean(RaUser) != _services.RaUser)
            _services.RaUser = RaUser;
        if (Clean(RaKey) != _services.RaKey)
            _services.RaKey = RaKey;
        if (Clean(RaPassword) != _services.RaPassword)
            _services.RaPassword = RaPassword;
        _services.RaInRetroArch = RaInRetroArch;
        _services.RaHardcore = RaHardcore;
    }

    [RelayCommand(CanExecute = nameof(CanTestRetroAchievements))]
    private async Task TestRetroAchievements()
    {
        RaTesting = true;
        RaTestOk = false;
        RaTestResult = "Checking with RetroAchievements…";
        try
        {
            var (ok, message) = await _services.RetroAchievements.TestAsync(RaUser, RaKey, CancellationToken.None);
            if (ok)
                SaveRetroAchievements();
            RaTestOk = ok;
            RaTestResult = (ok ? "✓ " : "✗ ") + message;
        }
        finally
        {
            RaTesting = false;
        }
    }

    private bool CanTestRetroAchievements() => !RaTesting;

    [RelayCommand]
    private void OpenRaKeyPage() =>
        Process.Start(new ProcessStartInfo("https://retroachievements.org/settings") { UseShellExecute = true });

    [RelayCommand]
    private void OpenRaSignUp() =>
        Process.Start(new ProcessStartInfo("https://retroachievements.org/createaccount.php") { UseShellExecute = true });

    // ---------- PC game stores ----------

    /// <summary>Each store: a switch, whether its app is on this PC, and a download link when it isn't.</summary>
    public ObservableCollection<StoreRowViewModel> StoreList { get; } = [];

    [ObservableProperty]
    public partial string SteamApiKey { get; set; }

    [ObservableProperty]
    public partial string StoreStatus { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshStoresCommand))]
    public partial bool StoresBusy { get; set; }

    private void RefreshStoreList()
    {
        var counts = _services.Db.GetPlatformCounts().ToDictionary(c => c.PlatformId, c => c.Games);
        StoreList.Clear();
        foreach (var store in _services.Stores.Apps)
        {
            StoreList.Add(new StoreRowViewModel(_services, store, counts.GetValueOrDefault(store.Id)));
        }
    }

    private void SaveSteamKey()
    {
        var key = string.IsNullOrWhiteSpace(SteamApiKey) ? null : SteamApiKey.Trim();
        if (key != _services.SteamApiKey)
            _services.SteamApiKey = key;
    }

    [RelayCommand]
    private void OpenSteamKeyPage() =>
        Process.Start(new ProcessStartInfo("https://steamcommunity.com/dev/apikey") { UseShellExecute = true });

    [RelayCommand(CanExecute = nameof(CanRefreshStores))]
    private async Task RefreshStores()
    {
        StoresBusy = true;
        StoreStatus = "Looking at your stores…";
        try
        {
            SaveSteamKey();
            var result = await _services.SyncStoresAsync();
            RefreshStoreList();
            StoreStatus = (result.Added > 0 ? $"Added {result.Added:N0} games. " : result.Changed > 0 ? $"Updated {result.Changed:N0} games. " : "Everything is up to date. ")
                + string.Join(" ", result.Notes);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            StoreStatus = "The stores could not be read: " + e.Message;
        }
        StoresBusy = false;
    }

    private bool CanRefreshStores() => !StoresBusy;

    private MetadataSettings BuildSettings() => new()
    {
        Enabled = MetadataEnabled,
        Media = MediaSources.Order,
        Info = InfoSources.Order,
        Region = Region.Value,
        ScreenScraperUser = ScreenScraperUser,
        ScreenScraperPassword = ScreenScraperPassword,
    };

    // ---------- The user's own artwork and videos ----------

    public MediaTypeChoices MediaTypes { get; }

    public string MediaLibraryFolder { get; }

    public ObservableCollection<string> ExtraMediaFolders { get; } = [];

    [ObservableProperty]
    public partial string LocalMediaStatus { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseLocalMediaCommand))]
    public partial bool LocalMediaBusy { get; set; }

    public void AddMediaFolder(string path)
    {
        if (ExtraMediaFolders.Contains(path, StringComparer.OrdinalIgnoreCase)
            || string.Equals(path.TrimEnd('\\'), MediaLibraryFolder, StringComparison.OrdinalIgnoreCase))
            return;
        ExtraMediaFolders.Add(path);
        _services.ExtraMediaFolders = [.. ExtraMediaFolders];
    }

    [RelayCommand]
    private void RemoveMediaFolder(string? path)
    {
        if (path is null)
            return;
        ExtraMediaFolders.Remove(path);
        _services.ExtraMediaFolders = [.. ExtraMediaFolders];
    }

    [RelayCommand]
    private void OpenMediaLibrary() =>
        Process.Start(new ProcessStartInfo(MediaLibraryFolder) { UseShellExecute = true });

    /// <summary>Goes through the whole library now and adds anything the user's folders have for it.</summary>
    [RelayCommand(CanExecute = nameof(CanUseLocalMedia))]
    private async Task UseLocalMediaAsync()
    {
        LocalMediaBusy = true;
        try
        {
            var progress = new Progress<string>(s => LocalMediaStatus = s);
            var n = await Task.Run(() => _services.Metadata.ApplyLocalMedia(progress, CancellationToken.None));
            LocalMediaStatus = n == 0
                ? "Nothing new found in your folders for the games in your library."
                : string.Format(CultureInfo.CurrentCulture, "Added artwork or videos from your folders to {0:N0} games.", n);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LocalMediaStatus = "Couldn't read your folders: " + e.Message;
        }
        finally
        {
            LocalMediaBusy = false;
        }
    }

    private bool CanUseLocalMedia() => !LocalMediaBusy;

    // ---------- Scanning for artwork, and stopping it ----------

    /// <summary>What a scan covers: the whole library, or one machine or store.</summary>
    public sealed record ScanScope(string Name, string? PlatformId)
    {
        public override string ToString() => Name;
    }

    public ObservableCollection<ScanScope> ScanScopes { get; } = [];

    [ObservableProperty]
    public partial ScanScope? SelectedScanScope { get; set; }

    /// <summary>Also look again at games that already have artwork, to fill in kinds they're missing.</summary>
    [ObservableProperty]
    public partial bool ScanEverything { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelDownloadsCommand))]
    public partial bool HasPendingDownloads { get; set; }

    private void LoadScanScopes()
    {
        var counts = _services.Db.GetPlatformCounts().Where(c => c.Games > 0).ToDictionary(c => c.PlatformId, c => c.Games);
        ScanScopes.Add(new ScanScope("Whole library", null));
        foreach (var p in PlatformCatalog.All.Where(p => counts.ContainsKey(p.Id)).OrderBy(p => p.IsStore))
            ScanScopes.Add(new ScanScope(p.IsStore ? $"{p.Name} (store)" : p.Name, p.Id));
        SelectedScanScope = ScanScopes[0];
    }

    [RelayCommand]
    private void ScanForArtwork()
    {
        var scope = SelectedScanScope ?? ScanScopes[0];
        var n = _services.Db.QueueMetadata(scope.PlatformId, ScanEverything);
        _services.Metadata.Wake();
        RefreshMetadataProgress();
        var where = scope.PlatformId is null ? "" : $" for {scope.Name}";
        MetadataProgress += n > 0
            ? string.Format(CultureInfo.CurrentCulture, " Looking up {0:N0} games{1}.", n, where)
            : $" Nothing to look up{where}.";
        if (n > 0 && !MetadataEnabled)
            MetadataProgress += " Switch on \"Fetch artwork and game info automatically\" above for this to run.";
    }

    [RelayCommand(CanExecute = nameof(HasPendingDownloads))]
    private void CancelDownloads()
    {
        var n = _services.Metadata.CancelAll();
        RefreshMetadataProgress();
        MetadataProgress += string.Format(CultureInfo.CurrentCulture,
            " Cancelled: {0:N0} games set aside. They are looked up the next time Retro Mania starts, or sooner if you scan, look up a game again or import new games.", n);
    }

    private void RefreshMetadataProgress()
    {
        var (pending, done, notFound, skipped) = _services.Db.GetMetadataCountsWithSkipped();
        HasPendingDownloads = pending > 0;
        MetadataProgress = string.Format(CultureInfo.CurrentCulture,
            "{0:N0} games have artwork or info, {1:N0} still to look up, {2:N0} not found", done, pending, notFound)
            + (skipped > 0 ? string.Format(CultureInfo.CurrentCulture, ", {0:N0} set aside.", skipped) : ".");
    }

    // ---------- Checking the ScreenScraper login ----------

    [ObservableProperty]
    public partial string ScreenScraperTestResult { get; set; } = "";

    [ObservableProperty]
    public partial bool ScreenScraperTestOk { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestScreenScraperCommand))]
    public partial bool ScreenScraperTesting { get; set; }

    [RelayCommand(CanExecute = nameof(CanTestScreenScraper))]
    private async Task TestScreenScraper()
    {
        ScreenScraperTesting = true;
        ScreenScraperTestOk = false;
        ScreenScraperTestResult = "Checking with ScreenScraper…";
        try
        {
            var (ok, message) = await _services.Metadata.ScreenScraper.TestAsync(BuildSettings(), CancellationToken.None);
            ScreenScraperTestOk = ok;
            ScreenScraperTestResult = (ok ? "✓ " : "✗ ") + message;
        }
        finally
        {
            ScreenScraperTesting = false;
        }
    }

    private bool CanTestScreenScraper() => !ScreenScraperTesting;

    [ObservableProperty]
    public partial bool AutoResume { get; set; }


    public string DataFolder { get; }

    // ---------- Amiga Forever and C64 Forever ----------

    [ObservableProperty]
    public partial string AmigaForever { get; set; } = "";

    [ObservableProperty]
    public partial string C64Forever { get; set; } = "";

    [ObservableProperty]
    public partial bool AmigaForeverMissing { get; set; }

    [ObservableProperty]
    public partial bool C64ForeverMissing { get; set; }

    [ObservableProperty]
    public partial string RetroPlatformStatus { get; set; } = "";

    /// <summary>Looks for Amiga Forever and C64 Forever again, for when they were installed after Retro Mania, and adds their games.</summary>
    [RelayCommand]
    private async Task ScanRetroPlatformAsync()
    {
        FindRetroPlatform();
        await ImportRetroPlatformAsync();
    }

    /// <summary>True once games were added here, so the main window reads the library again.</summary>
    public bool RetroPlatformImported { get; private set; }

    /// <summary>Adds the games that came with Amiga Forever and C64 Forever, when either is installed, and says how many.</summary>
    public async Task ImportRetroPlatformAsync()
    {
        if (AmigaForeverMissing && C64ForeverMissing)
            return;
        var found = RetroPlatformStatus;
        RetroPlatformStatus = (found.Length > 0 ? found + " " : "") + "Looking for their games…";
        try
        {
            var added = await _services.ImportRetroPlatformGamesAsync();
            RetroPlatformImported |= added > 0;
            RetroPlatformStatus = (found.Length > 0 ? found + " " : "") + (added > 0
                ? $"{added:N0} of their games were added to your library."
                : "Their games are already in your library.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            RetroPlatformStatus = "Their games could not be added: " + e.Message;
        }
    }

    private void FindRetroPlatform()
    {
        var amiga = RetroPlatformAdapter.FindAmigaForever();
        var c64 = RetroPlatformAdapter.FindC64Forever();
        AmigaForever = amiga ?? "Not installed";
        C64Forever = c64 ?? "Not installed";
        AmigaForeverMissing = amiga is null;
        C64ForeverMissing = c64 is null;
        RetroPlatformStatus = (amiga, c64) switch
        {
            (not null, not null) => "✓ Both found. Their RP9 games can be played and imported.",
            (null, null) => "Neither was found. Install one from the links, then press Scan again.",
            (not null, null) => "✓ Amiga Forever found. C64 Forever wasn't.",
            _ => "✓ C64 Forever found. Amiga Forever wasn't.",
        };
    }

    [RelayCommand]
    private static void GetAmigaForever() => Process.Start(new ProcessStartInfo("https://www.amigaforever.com/") { UseShellExecute = true });

    [RelayCommand]
    private static void GetC64Forever() => Process.Start(new ProcessStartInfo("https://www.c64forever.com/") { UseShellExecute = true });

    partial void OnAutoResumeChanged(bool value) => _services.AutoResume = value;

    [ObservableProperty]
    public partial bool StartInBigScreen { get; set; }

    partial void OnStartInBigScreenChanged(bool value) => _services.StartInBigScreen = value;

    /// <summary>Records the reset, then restarts Retro Mania so it is carried out before anything is opened.</summary>
    public void ResetEverything()
    {
        RetroMania.Core.Library.LibraryReset.Request(_services.Paths, _services.Db);
        Program.Restart();
    }

    public RetroMania.Core.Library.BackupResult Backup(string zipPath) =>
        RetroMania.Core.Library.LibraryBackup.Create(_services.Paths, _services.Db, zipPath, Program.Version);

    /// <summary>Parks the backup, then restarts Retro Mania so it is restored before anything is opened.</summary>
    public void Restore(string zipPath)
    {
        RetroMania.Core.Library.LibraryBackup.RequestRestore(_services.Paths, zipPath);
        Program.Restart();
    }

    /// <summary>The user's own folders of games, each of which can be pointed at a new place after it is moved.</summary>
    public ObservableCollection<RetroMania.Core.Library.GameFolder> GameFolders { get; } = [];

    public bool HasGameFolders => GameFolders.Count > 0;

    [ObservableProperty]
    public partial string GameFoldersNote { get; set; } = "";

    /// <summary>A games folder was pointed somewhere else: the main window re-reads where the games are.</summary>
    public bool GameFolderMoved { get; private set; }

    private void LoadGameFolders()
    {
        GameFolders.Clear();
        foreach (var f in RetroMania.Core.Library.GameFolders.List(_services.Db))
            GameFolders.Add(f);
        OnPropertyChanged(nameof(HasGameFolders));
    }

    /// <summary>The user has moved a folder of games: asks where it is now, checks the games are there and repoints it.</summary>
    [RelayCommand]
    private async Task GameFolderMovedTo(RetroMania.Core.Library.GameFolder? folder)
    {
        if (folder is null || PickFolder is null || Confirm is null
            || await PickFolder($"Choose where the games from {folder.Path} are now") is not { } picked)
            return;
        try
        {
            var db = _services.Db;
            var check = await Task.Run(() => RetroMania.Core.Library.GameFolders.Check(db, folder.RootId, picked));
            if (check.Problem is { } problem)
            {
                GameFoldersNote = problem;
                return;
            }
            var missing = check.Total - check.Found;
            var found = missing == 0
                ? $"All {check.Total:N0} game files from the old folder are there."
                : $"{check.Found:N0} of the {check.Total:N0} game files from the old folder are there. The other {missing:N0} will show as missing until they are copied across too.";
            if (!await Confirm("Games folder moved", "Move these games to this folder?",
                    $"{check.Folder}\n\n{found}\n\nRetro Mania will look here for these games from now on. Their play history, favourites, settings, artwork and info stay as they are. Nothing is copied or deleted: the old folder ({folder.Path}) is left for you to remove when you are happy.",
                    "Yes, use this folder"))
                return;
            var old = RetroMania.Core.Library.GameFolders.Move(db, folder.RootId, check.Folder);
            _services.Roots.Refresh();
            // MAME is given its folders afresh.
            _services.MameRomFolders = _services.MameRomFolders;
            GameFolderMoved = true;
            LoadGameFolders();
            GameFoldersNote = $"Done. The games that were in {old} are now looked for in {check.Folder}.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GameFoldersNote = $"That folder couldn't be used: {e.Message}";
        }
    }

    [RelayCommand]
    private void OpenDataFolder() =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DataFolder}\"") { UseShellExecute = true });
}

/// <summary>The answer to "which copy do you want to keep?": a source, or null to keep them all.</summary>
public sealed record SourceAnswer(string? KeepSource, bool ForTheRest);

/// <summary>An AI engine offered for a job. A null id means none; an empty one means the same as the Retro Mania AI engine.</summary>
public sealed record EngineChoice(string? Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>One choice in the question: a source's copy, or keeping them all.</summary>
public sealed partial class SourceOptionViewModel(string? source, string label, string detail) : ViewModelBase
{
    public string? Source { get; } = source;
    public string Label { get; } = label;
    public string Detail { get; } = detail;

    [ObservableProperty]
    public partial bool IsChosen { get; set; }
}

/// <summary>The question asked for one game that is in the library from more than one source.</summary>
public sealed partial class SourceChoiceViewModel : ViewModelBase
{
    public SourceChoiceViewModel(RetroMania.Core.Library.SourceConflict conflict, int others)
    {
        Title = conflict.Title;
        Machine = PlatformCatalog.Find(conflict.PlatformId)?.Name ?? conflict.PlatformId;
        var sources = string.Join(" and ", conflict.Sources.Select(s => s.Source));
        Question = $"This {Machine} game is in your library from {sources}. Which copy do you want to keep? "
            + "The others leave your library, not your drive, and can be brought back. Favourites and games you have played always stay.";
        Options =
        [
            .. conflict.Sources.Select(s => new SourceOptionViewModel(s.Source,
                s.Source == RetroMania.Core.Library.Duplicates.OrdinarySource ? "Keep the copy you imported yourself" : "Keep the " + s.Source + " copy",
                (s.Games.Count > 1 ? $"{s.Games.Count:N0} copies · " : "") + (s.FirstFile ?? s.Games[0].Title))),
            new SourceOptionViewModel(null, "Keep them all", "Nothing is removed for this game"),
        ];
        Options[0].IsChosen = true;
        HasOthers = others > 0;
        ForTheRestText = others == 1
            ? $"Do the same for the 1 other game found from {sources}"
            : $"Do the same for the {others:N0} other games found from {sources}";
    }

    public string Title { get; }
    public string Machine { get; }
    public string Question { get; }
    public IReadOnlyList<SourceOptionViewModel> Options { get; }
    public bool HasOthers { get; }
    public string ForTheRestText { get; }

    [ObservableProperty]
    public partial bool ForTheRest { get; set; }

    public SourceAnswer Answer => new(Options.FirstOrDefault(o => o.IsChosen)?.Source, ForTheRest && HasOthers);
}
