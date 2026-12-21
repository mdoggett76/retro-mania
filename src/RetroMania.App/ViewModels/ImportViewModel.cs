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

/// <summary>What an import screen is for; each one does that job only.</summary>
public enum ImportKind
{
    /// <summary>ROM files for the emulated machines, and remakes downloaded by hand.</summary>
    Roms,
    Mame,
    C64Dreams,
    ExoDos,
}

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

    public ImportViewModel(AppServices services, ImportKind kind = ImportKind.Roms)
    {
        _services = services;
        Kind = kind;
        if (kind == ImportKind.Mame)
            Arcade = new ArcadeSettingsViewModel(services);
        ManagedFolder = services.Paths.ManagedRoms;
        foreach (var f in (services.Db.GetSetting(LastFoldersKey) ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries))
            if (Directory.Exists(f))
                Folders.Add(f);
        AssignablePlatforms = PlatformCatalog.All.Where(p => p.ImportSupported).ToList();
        MediaTypes = new MediaTypeChoices(services);
    }

    public ImportKind Kind { get; }

    /// <summary>The MAME sets screen, when this is Import MAME.</summary>
    public ArcadeSettingsViewModel? Arcade { get; }

    public bool IsRoms => Kind == ImportKind.Roms;
    public bool IsMame => Kind == ImportKind.Mame;
    public bool IsC64Dreams => Kind == ImportKind.C64Dreams;
    public bool IsExoDos => Kind == ImportKind.ExoDos;

    public string Title => Kind switch
    {
        ImportKind.Mame => "Import MAME",
        ImportKind.C64Dreams => "Import C64 Dreams",
        ImportKind.ExoDos => "Import eXoDOS",
        _ => "Import ROMs",
    };

    public string Intro => Kind switch
    {
        ImportKind.Mame => "Arcade games come from your MAME sets. Say where the sets are and which games to show, then check them: complete sets are added to Arcade.",
        ImportKind.C64Dreams => "C64 Dreams is a ready-made Commodore 64 collection. Choose the folder you downloaded it to (its .7z files are fine) and Retro Mania sets it up in your library with its info, artwork and per-game settings.",
        ImportKind.ExoDos => "eXoDOS is a ready-made MS-DOS collection. Choose the folder the download went to, the one with Content and eXo in it. The full collection and eXoDOS Lite both work; with Lite, each game is downloaded the first time you play it.",
        _ => "Retro Mania checks every file, works out its platform from its contents, extension and folder, and names it from RetroArch's libretro database. Nothing changes on disk until you press Import.",
    };

    // What the first step shows: only the options for this screen's job.
    public bool ChoosingRoms => IsChoosing && IsRoms;
    public bool ChoosingC64Dreams => IsChoosing && IsC64Dreams;
    public bool ChoosingExoDos => IsChoosing && IsExoDos;
    public bool ChoosingArtwork => IsChoosing && !IsMame;
    public bool CanCancel => !IsDone && !IsMame;

    /// <summary>Shown under the result once games were added.</summary>
    public string DoneHint => Imported && !IsMame ? "Your games are ready to play." : "";

    /// <summary>The kinds of artwork and video to fetch for the imported games.</summary>
    public MediaTypeChoices MediaTypes { get; }

    public ObservableCollection<string> Folders { get; } = [];
    public ObservableCollection<PlatformSummary> Summary { get; } = [];
    public ObservableCollection<UnknownFileViewModel> Unknown { get; } = [];
    public IReadOnlyList<PlatformInfo> AssignablePlatforms { get; }
    public string ManagedFolder { get; }

    /// <summary>Set when the window closes after an import, so the library refreshes. Checking MAME sets always refreshes it.</summary>
    public bool Imported
    {
        get => field || IsMame;
        private set;
    }

    public event EventHandler? CloseRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChoosing), nameof(IsBusy), nameof(IsReview), nameof(IsDone), nameof(ChoosingRoms),
        nameof(ChoosingC64Dreams), nameof(ChoosingExoDos), nameof(ChoosingArtwork), nameof(CanCancel), nameof(DoneHint))]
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

    private bool CanScan() => Stage == ImportStage.Choose && IsRoms && Folders.Count > 0;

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
            var started = DateTime.UtcNow.AddSeconds(-2);
            var result = await Task.Run(() => importer.ImportAsync(games, mode, progress, _cts.Token));
            Imported = result.Added > 0;
            // The new games' bezels are fetched now, in the background, ready for when they are played.
            if (result.Added > 0)
                _ = _services.PrefetchBezelsAsync(started, CancellationToken.None);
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

    /// <summary>Adds a remake the user downloaded: a zip or 7z is unpacked into the library, a program stays where it is.</summary>
    public async Task ImportRemakeAsync(string path)
    {
        Stage = ImportStage.Importing;
        ProgressMax = 1;
        ProgressValue = 0;
        ProgressText = "Adding " + Path.GetFileName(path);
        try
        {
            var remake = await Task.Run(() => _services.Remakes.AddLocal(path));
            Imported = true;
            ResultText = $"{remake.Title} was added under Microsoft, Windows. It starts with {remake.Program}.";
        }
        catch (Exception e) when (e is RetroMania.Core.Remakes.RemakeException or IOException or UnauthorizedAccessException)
        {
            ResultText = e is RetroMania.Core.Remakes.RemakeException ? e.Message : "That couldn't be added: " + e.Message;
        }
        Stage = ImportStage.Done;
    }

    /// <summary>Unpacks a downloaded game collection into the library and adds its games.</summary>
    // ---------- Games, the magazines and books that come with them, or both ----------

    [ObservableProperty]
    public partial bool ImportGames { get; set; } = true;

    [ObservableProperty]
    public partial bool ImportReading { get; set; }

    public bool ShowReadingChoice => IsC64Dreams || IsExoDos;

    public string ReadingLabel => IsExoDos ? "The extras from its Media Pack, and its own guides" : "The magazines that come with them";

    // Which parts of eXoDOS's Media Pack to unpack.
    [ObservableProperty]
    public partial bool PackMagazines { get; set; } = true;

    [ObservableProperty]
    public partial bool PackBooks { get; set; } = true;

    [ObservableProperty]
    public partial bool PackCatalogs { get; set; } = true;

    [ObservableProperty]
    public partial bool PackSoundtracks { get; set; } = true;

    // The videos are big and few, so they are left unless asked for.
    [ObservableProperty]
    public partial bool PackVideos { get; set; }

    private bool PackWanted(ExoMediaPack.Part part) => part.Kind switch
    {
        "Magazines" => PackMagazines,
        "Books" => PackBooks,
        "Catalogues" => PackCatalogs,
        "Soundtracks" => PackSoundtracks,
        "Videos" => PackVideos,
        _ => false,
    };

    public string ReadingHint => IsExoDos
        ? "eXoDOS's own catalogue and manual are added as books. The Media Pack is a separate download of zip files: keep them in eXoDOS's Content folder, or choose the folder that holds them. The parts you tick are unpacked into your library, which takes a while; running it again carries on where it stopped, and adds any part you left out before. Videos open in your PC's video player. The pack's disk magazines, and the few videos that come as disc images, are not imported. Everything appears under Extras in the sidebar."
        : "The magazines (Zzap!64, Commodore Format, Commodore Force, Your 64 and Commodore Power-Play) come in the separate \"C64 Dreams - Magazine Module\" download, about 11 GB. Keep it in the same folder as C64 Dreams. They are unpacked into your library and appear under Extras in the sidebar.";

    private bool NothingTicked()
    {
        if (ImportGames || ImportReading)
            return false;
        Stage = ImportStage.Done;
        ResultText = "Nothing was ticked. Go back and tick the games, the magazines and books, or both.";
        return true;
    }

    /// <summary>Adds a collection's magazines and books. Returns a sentence saying what happened.</summary>
    private async Task<string> ImportReadingAsync(string folder, string collection, bool looseBooks,
        IProgress<CollectionProgress> progress, CancellationToken ct)
    {
        var source = ReadingMaterial.Find(folder, collection, looseBooks);
        // eXoDOS's Media Pack comes as zips, wherever it was downloaded to: beside eXoDOS or on its own.
        var found = looseBooks ? ExoMediaPack.Find(folder) : [];
        var pack = found.Where(PackWanted).ToList();
        var packText = "";
        if (pack.Count > 0)
        {
            var packFolder = System.IO.Path.Combine(_services.CollectionFolder(collection), ExoMediaPack.FolderName);
            ExoMediaPack.Install(pack, packFolder, progress, ct);
            var packed = ExoMediaPack.Import(_services.Db, new RetroMania.Core.Metadata.ImageStore(_services.Paths), packFolder, progress, ct);
            var missing = new[] { (PackMagazines, "Magazines"), (PackBooks, "Books"), (PackCatalogs, "Catalogues"), (PackSoundtracks, "Soundtracks"), (PackVideos, "Videos") }
                .Where(w => w.Item1 && found.All(p => p.Kind != w.Item2)).Select(w => w.Item2.ToLowerInvariant()).ToList();
            packText = $" Added {packed.Added:N0} from the Media Pack"
                + (packed.AlreadyInLibrary > 0 ? $" ({packed.AlreadyInLibrary:N0} were already there)" : "")
                + ". They are under Extras in the sidebar."
                + (missing.Count > 0 ? $" The zip for the {string.Join(" and the ", missing)} wasn't in that folder." : "")
                + (packed.Problems.Count > 0 ? $" {packed.Problems.Count} could not be added: {packed.Problems[0]}." : "");
            if (source.IsEmpty)
                return packText;
        }
        if (source.IsEmpty)
            return looseBooks
                ? " No magazines or books were found there. eXoDOS's come in its separate Media Pack download: choose the folder that holds it, or the eXoDOS folder with the Media Pack folder inside."
                : " No magazines were found there. They come in the separate \"C64 Dreams - Magazine Module\" download: put it in the same folder and run the import again.";
        var destination = _services.CollectionFolder(collection);
        var sevenZip = SevenZip.Find(System.IO.Path.Combine(_services.Paths.Emulators, "7-Zip"));
        source = await ReadingMaterial.InstallAsync(source, destination, sevenZip, progress, ct);
        if (source.LooseBooks.Count > 0)
        {
            // The collection's own guides are small: keep a copy in the library so they outlive the download.
            var guides = System.IO.Path.Combine(destination, "Guides");
            Directory.CreateDirectory(guides);
            var copies = new List<string>();
            foreach (var file in source.LooseBooks)
            {
                var copy = System.IO.Path.Combine(guides, System.IO.Path.GetFileName(file));
                if (!File.Exists(copy))
                    File.Copy(file, copy);
                copies.Add(copy);
            }
            source = source with { LooseBooks = copies };
        }
        var result = ReadingMaterial.Import(_services.Db, new RetroMania.Core.Metadata.ImageStore(_services.Paths), source, progress, ct);
        return packText + $" Added {result.Added:N0} {(pack.Count > 0 ? "of eXoDOS's own guides" : "magazines and books")}"
            + (result.AlreadyInLibrary > 0 ? $" ({result.AlreadyInLibrary:N0} were already there)" : "")
            + (pack.Count > 0 ? "." : ". They are under Extras in the sidebar.")
            + (result.Problems.Count > 0 ? $" {result.Problems.Count} could not be added: {result.Problems[0]}." : "");
    }

    public async Task ImportCollectionAsync(string folder)
    {
        if (NothingTicked())
            return;
        var source = ImportGames ? C64Dreams.Find(folder) : null;
        if (ImportGames && source is null)
        {
            Stage = ImportStage.Done;
            ResultText = "That folder doesn't hold C64 Dreams. Choose the folder with \"C64 Dreams v0.60.7z\" in it, or the unpacked C64 Dreams folder.";
            return;
        }
        var sevenZip = SevenZip.Find(System.IO.Path.Combine(_services.Paths.Emulators, "7-Zip"));
        if (source?.Archive is not null && sevenZip is null)
        {
            Stage = ImportStage.Done;
            ResultText = "C64 Dreams comes as .7z archives, and 7-Zip is needed to unpack them. Install 7-Zip (free, from 7-zip.org) and try again, or unpack the archive yourself and choose the unpacked folder.";
            return;
        }
        Stage = ImportStage.Importing;
        ProgressMax = 1;
        ProgressValue = 0;
        ProgressText = source is null ? "Looking for the magazines" : $"Preparing {source.Describe}";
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
            var wantReading = ImportReading;
            var (result, reading) = await Task.Run(async () =>
            {
                CollectionResult? games = null;
                if (source is not null)
                {
                    await C64Dreams.InstallAsync(source, destination, sevenZip, progress, ct);
                    games = C64Dreams.Import(_services.Db, new RetroMania.Core.Metadata.ImageStore(_services.Paths), destination, mediaTypes, progress, ct);
                }
                var extras = wantReading ? await ImportReadingAsync(folder, C64Dreams.Name, false, progress, ct) : "";
                return (games, extras);
            });
            Imported = result?.Added > 0 || wantReading;
            ResultText = ((result is null ? "" : $"Added {result.Added:N0} C64 Dreams games to your library"
                + (result.AlreadyInLibrary > 0 ? $" ({result.AlreadyInLibrary:N0} were already there)" : "")
                + $". {result.WithArtwork:N0} have the collection's artwork."
                + (result.Problems.Count > 0 ? $" {result.Problems.Count} could not be added: {result.Problems[0]}." : "")) + reading).Trim();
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
        if (NothingTicked())
            return;
        var source = ImportGames ? ExoDos.Find(folder) : null;
        if (ImportGames && source is null)
        {
            Stage = ImportStage.Done;
            ResultText = "That folder doesn't hold eXoDOS. Choose the folder the torrent downloaded to, the one with the Content and eXo folders in it.";
            return;
        }
        var games = (ExoDosGames)Math.Clamp(ExoDosChoice, 0, 2);
        var destination = source is null ? "" : games == ExoDosGames.Leave ? source.Folder : _services.CollectionFolder(ExoDos.Name);
        if (source is not null && games != ExoDosGames.Leave)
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
        ProgressText = source is null ? "Looking for magazines and books" : $"Preparing eXoDOS from {source.Folder}";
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
            var wantReading = ImportReading;
            var (result, reading) = await Task.Run(async () =>
            {
                CollectionResult? added = null;
                if (source is not null)
                {
                    await ExoDos.InstallAsync(source, destination, games, progress, ct);
                    added = ExoDos.Import(_services.Db, new RetroMania.Core.Metadata.ImageStore(_services.Paths), destination, mediaTypes, progress, ct);
                }
                var extras = wantReading ? await ImportReadingAsync(folder, ExoDos.Name, true, progress, ct) : "";
                return (added, extras);
            });
            Imported = result?.Added > 0 || wantReading;
            ResultText = ((result is null ? "" : $"Added {result.Added:N0} eXoDOS games to your library under MS-DOS"
                + (result.AlreadyInLibrary > 0 ? $" ({result.AlreadyInLibrary:N0} were already there)" : "")
                + $". {result.WithArtwork:N0} have the collection's artwork or video. Each game is unpacked the first time you play it."
                + (result.Problems.Count > 0 ? $" {result.Problems.Count} could not be added: {result.Problems[0]}." : "")) + reading).Trim();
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
