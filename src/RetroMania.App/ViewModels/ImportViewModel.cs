using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Collections;
using RetroMania.Core.Import;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

public enum ImportStage
{
    Choose,
    Scanning,
    Review,
    Importing,
    Done,
}

public sealed record PlatformSummary(string Name, int Found, int New, int AlreadyInLibrary, int Duplicates, string Note);

/// <summary>A file the scan couldn't place; the user picks its platform or leaves it out.</summary>
public partial class UnknownFileViewModel(ScannedGame game) : ObservableObject
{
    public ScannedGame Game { get; } = game;
    public string FileName { get; } = Path.GetFileName(game.Files[0].Path);
    public string Folder { get; } = Path.GetDirectoryName(game.Files[0].Path) ?? "";

    [ObservableProperty]
    public partial PlatformInfo? Platform { get; set; }

    partial void OnPlatformChanged(PlatformInfo? value) => Game.Platform = value;
}

/// <summary>The import wizard: choose folders, scan, review what was found, then import.</summary>
public partial class ImportViewModel : ViewModelBase
{
    private const string LastFoldersKey = "import.lastFolders";
    private readonly AppServices _services;
    private IReadOnlyList<ScannedGame> _scanned = [];
    private CancellationTokenSource? _cts;

    public ImportViewModel(AppServices services)
    {
        _services = services;
        ManagedFolder = services.Paths.ManagedRoms;
        foreach (var f in (services.Db.GetSetting(LastFoldersKey) ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries))
            if (Directory.Exists(f))
                Folders.Add(f);
        AssignablePlatforms = PlatformCatalog.All.Where(p => p.ImportSupported).ToList();
        MediaTypes = new MediaTypeChoices(services);
    }

    /// <summary>The kinds of artwork and video to fetch for the imported games.</summary>
    public MediaTypeChoices MediaTypes { get; }

    public ObservableCollection<string> Folders { get; } = [];
    public ObservableCollection<PlatformSummary> Summary { get; } = [];
    public ObservableCollection<UnknownFileViewModel> Unknown { get; } = [];
    public IReadOnlyList<PlatformInfo> AssignablePlatforms { get; }
    public string ManagedFolder { get; }

    /// <summary>Set when the window closes after an import, so the library refreshes.</summary>
    public bool Imported { get; private set; }

    public event EventHandler? CloseRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChoosing), nameof(IsBusy), nameof(IsReview), nameof(IsDone))]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(ImportCommand))]
    public partial ImportStage Stage { get; set; } = ImportStage.Choose;

    [ObservableProperty]
    public partial bool LeaveInPlace { get; set; } = true;

    [ObservableProperty]
    public partial bool CopyFiles { get; set; }

    [ObservableProperty]
    public partial bool MoveFiles { get; set; }

    [ObservableProperty]
    public partial double ProgressValue { get; set; }

    [ObservableProperty]
    public partial double ProgressMax { get; set; } = 1;

    [ObservableProperty]
    public partial string ProgressText { get; set; } = "";

    [ObservableProperty]
    public partial string ResultText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    public partial string? SelectedFolder { get; set; }

    public bool IsChoosing => Stage == ImportStage.Choose;
    public bool IsBusy => Stage is ImportStage.Scanning or ImportStage.Importing;
    public bool IsReview => Stage == ImportStage.Review;
    public bool IsDone => Stage == ImportStage.Done;
    public bool HasUnknown => Unknown.Count > 0;

    public void AddFolder(string path)
    {
        if (!Folders.Contains(path, StringComparer.OrdinalIgnoreCase))
            Folders.Add(path);
        ScanCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void RemoveFolder(string? path)
    {
        if (path is not null)
            Folders.Remove(path);
        ScanCommand.NotifyCanExecuteChanged();
    }

    private bool CanScan() => Stage == ImportStage.Choose && Folders.Count > 0;

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task ScanAsync()
    {
        _services.Db.SetSetting(LastFoldersKey, string.Join('|', Folders));
        Stage = ImportStage.Scanning;
        ProgressText = "Looking for games…";
        ProgressValue = 0;
        _cts = new CancellationTokenSource();
        var scanner = new RomScanner(_services.Db, new ScanOptions { RdbFolder = _services.RetroArch?.RdbFolder });
        var progress = new Progress<ScanProgress>(p =>
        {
            ProgressMax = Math.Max(1, p.FilesTotal);
            ProgressValue = p.FilesSeen;
            ProgressText = $"Checked {p.FilesSeen:N0} of {p.FilesTotal:N0} files";
        });

        try
        {
            var folders = Folders.ToList();
            _scanned = await Task.Run(() => scanner.ScanAsync(folders, progress, _cts.Token));
        }
        catch (OperationCanceledException)
        {
            Stage = ImportStage.Choose;
            return;
        }

        Summary.Clear();
        foreach (var group in _scanned.Where(g => g.Platform is not null).GroupBy(g => g.Platform!).OrderBy(g => g.Key.SortOrder).ThenBy(g => g.Key.Name))
        {
            var known = group.Count(g => g.IsKnown);
            var dups = group.Count(g => g.IsDuplicate && !g.IsKnown);
            var fresh = group.Count(g => !g.IsKnown && !g.IsDuplicate);
            var note = group.Key.ImportSupported ? $"{group.Count(g => g.MatchedDatabase):N0} named from the libretro database" : "Arcade sets are imported in Phase 4";
            Summary.Add(new PlatformSummary(group.Key.Name, group.Count(), group.Key.ImportSupported ? fresh : 0, known, dups, note));
        }

        Unknown.Clear();
        foreach (var g in _scanned.Where(g => g.Platform is null).Take(500))
            Unknown.Add(new UnknownFileViewModel(g));
        OnPropertyChanged(nameof(HasUnknown));

        var total = Summary.Sum(s => s.New);
        ResultText = total == 0
            ? "No new games found in these folders."
            : $"{total:N0} new games across {Summary.Count(s => s.New > 0)} platforms are ready to import.";
        Stage = ImportStage.Review;
    }

    private bool CanImport() => Stage == ImportStage.Review;

    [RelayCommand(CanExecute = nameof(CanImport))]
    private async Task ImportAsync()
    {
        var mode = MoveFiles ? ImportMode.Move : CopyFiles ? ImportMode.Copy : ImportMode.LeaveInPlace;
        Stage = ImportStage.Importing;
        _cts = new CancellationTokenSource();
        var importer = new LibraryImporter(_services.Db, _services.Paths.ManagedRoms);
        var progress = new Progress<ImportProgress>(p =>
        {
            ProgressMax = Math.Max(1, p.Total);
            ProgressValue = p.Done;
            ProgressText = mode == ImportMode.LeaveInPlace
                ? $"Adding {p.Done:N0} of {p.Total:N0}"
                : $"{(mode == ImportMode.Move ? "Moving" : "Copying")} {p.Done:N0} of {p.Total:N0}: {p.Current}";
        });

        try
        {
            var games = _scanned;
            var result = await Task.Run(() => importer.ImportAsync(games, mode, progress, _cts.Token));
            Imported = result.Added > 0;
            ResultText = $"Added {result.Added:N0} games to your library."
                + (result.Errors.Count > 0 ? $" {result.Errors.Count} could not be imported: {result.Errors[0]}" : "");
            if (result.Added > 0 && _services.RemoveDuplicatesOnImport)
            {
                ProgressText = "Looking for duplicates";
                var options = _services.DuplicateOptions;
                var platforms = games.Select(g => g.Platform?.Id).OfType<string>().Distinct().ToList();
                var removed = await Task.Run(() => platforms.Sum(p => RetroMania.Core.Library.Duplicates.Run(_services.Db, options, p)));
                if (removed > 0)
                    ResultText += $" Removed {removed:N0} {(removed == 1 ? "duplicate" : "duplicates")}, keeping the best copy of each game (Settings > Library).";
            }
        }
        catch (OperationCanceledException)
        {
            Imported = true;
            ResultText = "Import cancelled. Games added before you cancelled are in your library.";
        }
        Stage = ImportStage.Done;
    }

    /// <summary>Unpacks a downloaded game collection into the library and adds its games.</summary>
    public async Task ImportCollectionAsync(string folder)
    {
        if (C64Dreams.Find(folder) is not { } source)
        {
            Stage = ImportStage.Done;
            ResultText = "That folder doesn't hold C64 Dreams. Choose the folder with \"C64 Dreams v0.60.7z\" in it, or the unpacked C64 Dreams folder.";
            return;
        }
        var sevenZip = SevenZip.Find(System.IO.Path.Combine(_services.Paths.Emulators, "7-Zip"));
        if (source.Archive is not null && sevenZip is null)
        {
            Stage = ImportStage.Done;
            ResultText = "C64 Dreams comes as .7z archives, and 7-Zip is needed to unpack them. Install 7-Zip (free, from 7-zip.org) and try again, or unpack the archive yourself and choose the unpacked folder.";
            return;
        }
        Stage = ImportStage.Importing;
        ProgressMax = 1;
        ProgressValue = 0;
        ProgressText = $"Preparing {source.Describe}";
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var progress = new Progress<CollectionProgress>(p =>
        {
            ProgressText = p.Text;
            if (p.Fraction is { } f)
                ProgressValue = f;
        });
        var destination = _services.CollectionFolder(C64Dreams.Name);
        var mediaTypes = _services.MediaTypes;
        try
        {
            var result = await Task.Run(async () =>
            {
                await C64Dreams.InstallAsync(source, destination, sevenZip, progress, ct);
                return C64Dreams.Import(_services.Db, new RetroMania.Core.Metadata.ImageStore(_services.Paths), destination, mediaTypes, progress, ct);
            });
            Imported = result.Added > 0;
            ResultText = $"Added {result.Added:N0} C64 Dreams games to your library"
                + (result.AlreadyInLibrary > 0 ? $" ({result.AlreadyInLibrary:N0} were already there)" : "")
                + $". {result.WithArtwork:N0} have the collection's artwork."
                + (result.Problems.Count > 0 ? $" {result.Problems.Count} could not be added: {result.Problems[0]}." : "");
        }
        catch (OperationCanceledException)
        {
            Imported = true;
            ResultText = "Import cancelled. Run it again to finish: games already added are kept.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            ResultText = "C64 Dreams could not be imported: " + e.Message;
        }
        Stage = ImportStage.Done;
    }

    /// <summary>What to do with eXoDOS's game zips, in <see cref="ExoDosGames"/> order.</summary>
    public IReadOnlyList<string> ExoDosChoices { get; } =
    [
        "Copy into the library (keep the download)",
        "Move into the library (empty the download)",
        "Leave them in the download folder",
    ];

    [ObservableProperty]
    private int _exoDosChoice;

    /// <summary>Sets eXoDOS up (copying or moving its games into the library, or where it is) and adds its games.</summary>
    public async Task ImportExoDosAsync(string folder)
    {
        if (ExoDos.Find(folder) is not { } source)
        {
            Stage = ImportStage.Done;
            ResultText = "That folder doesn't hold eXoDOS. Choose the folder the torrent downloaded to, the one with the Content and eXo folders in it.";
            return;
        }
        var games = (ExoDosGames)Math.Clamp(ExoDosChoice, 0, 2);
        var destination = games == ExoDosGames.Leave ? source.Folder : _services.CollectionFolder(ExoDos.Name);
        if (games != ExoDosGames.Leave)
        {
            var root = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(destination))!;
            var sameDrive = string.Equals(root, System.IO.Path.GetPathRoot(source.Folder), StringComparison.OrdinalIgnoreCase);
            var needed = ExoDos.GamesSize(source) + (30L << 30);
            var free = new System.IO.DriveInfo(root).AvailableFreeSpace;
            if (!sameDrive && free < needed)
            {
                Stage = ImportStage.Done;
                ResultText = $"There isn't room for eXoDOS on {root}: it needs about {needed / 1e9:N0} GB and {free / 1e9:N0} GB is free. Free some space, or choose \"Leave them in the download folder\".";
                return;
            }
        }
        Stage = ImportStage.Importing;
        ProgressMax = 1;
        ProgressValue = 0;
        ProgressText = $"Preparing eXoDOS from {source.Folder}";
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var progress = new Progress<CollectionProgress>(p =>
        {
            ProgressText = p.Text;
            if (p.Fraction is { } f)
                ProgressValue = f;
        });
        var mediaTypes = _services.MediaTypes;
        try
        {
            var result = await Task.Run(async () =>
            {
                await ExoDos.InstallAsync(source, destination, games, progress, ct);
                return ExoDos.Import(_services.Db, new RetroMania.Core.Metadata.ImageStore(_services.Paths), destination, mediaTypes, progress, ct);
            });
            Imported = result.Added > 0;
            ResultText = $"Added {result.Added:N0} eXoDOS games to your library under MS-DOS"
                + (result.AlreadyInLibrary > 0 ? $" ({result.AlreadyInLibrary:N0} were already there)" : "")
                + $". {result.WithArtwork:N0} have the collection's artwork or video. Each game is unpacked the first time you play it."
                + (result.Problems.Count > 0 ? $" {result.Problems.Count} could not be added: {result.Problems[0]}." : "");
        }
        catch (OperationCanceledException)
        {
            Imported = true;
            ResultText = "Import stopped. Run it again to carry on: what was already copied is kept.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException or InvalidDataException)
        {
            ResultText = "eXoDOS could not be imported: " + e.Message;
        }
        Stage = ImportStage.Done;
    }

    [RelayCommand]
    private void Cancel()
    {
        if (IsBusy)
        {
            _cts?.Cancel();
            return;
        }
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Back()
    {
        Stage = ImportStage.Choose;
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);
}
