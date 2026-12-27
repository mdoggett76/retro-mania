using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Mame;

namespace RetroMania.App.ViewModels;

/// <summary>A set that's in the collection but won't run as it is.</summary>
public sealed record ArcadeProblem(string Title, string Set, string Detail);

/// <summary>The Import MAME screen: where the MAME sets are, which games to show, and checking the sets.</summary>
public sealed partial class ArcadeSettingsViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private CancellationTokenSource? _cts;

    public ArcadeSettingsViewModel(AppServices services)
    {
        _services = services;
        RomFolders = new ObservableCollection<string>(services.MameRomFolders);
        var f = services.Arcade.LoadFilters();
        HideNotWorking = f.HideNotWorking;
        HideImperfect = f.HideImperfect;
        HideClones = f.HideClones;
        HideIncomplete = f.HideIncomplete;
        HideMechanical = f.HideMechanical;
        HideCasino = f.HideCasino;
        HideMahjong = f.HideMahjong;
        HideQuiz = f.HideQuiz;
        HideMature = f.HideMature;
        HideNonArcade = f.HideNonArcade;
        RefreshStatus();
    }

    /// <summary>Asks the window for a folder. Set by the view.</summary>
    public Func<string, Task<IReadOnlyList<string>>>? PickFolders { get; set; }

    public ObservableCollection<string> RomFolders { get; }

    public ObservableCollection<ArcadeProblem> Problems { get; } = [];

    [ObservableProperty]
    public partial bool HideNotWorking { get; set; }

    [ObservableProperty]
    public partial bool HideImperfect { get; set; }

    [ObservableProperty]
    public partial bool HideClones { get; set; }

    [ObservableProperty]
    public partial bool HideIncomplete { get; set; }

    [ObservableProperty]
    public partial bool HideMechanical { get; set; }

    [ObservableProperty]
    public partial bool HideCasino { get; set; }

    [ObservableProperty]
    public partial bool HideMahjong { get; set; }

    [ObservableProperty]
    public partial bool HideQuiz { get; set; }

    [ObservableProperty]
    public partial bool HideMature { get; set; }

    [ObservableProperty]
    public partial bool HideNonArcade { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    [ObservableProperty]
    public partial string HiddenSummary { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CheckLabel))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    public partial bool HasProblems { get; set; }

    public string CheckLabel => IsBusy ? "Cancel" : "Check sets and update library";

    public string FoldersHint =>
        "MAME's own roms folder is always included. Add the folders that hold your sets (zips, with CHDs in a folder named after each set).";

    private MameFilters Filters() => new()
    {
        HideNotWorking = HideNotWorking,
        HideImperfect = HideImperfect,
        HideClones = HideClones,
        HideIncomplete = HideIncomplete,
        HideMechanical = HideMechanical,
        HideCasino = HideCasino,
        HideMahjong = HideMahjong,
        HideQuiz = HideQuiz,
        HideMature = HideMature,
        HideNonArcade = HideNonArcade,
    };

    private void RefreshStatus()
    {
        var mame = _services.Mame;
        var imported = _services.Arcade.ImportedVersion;
        var count = _services.Db.GetPlatformCounts().FirstOrDefault(p => p.PlatformId == MameLibrary.PlatformId)?.Games ?? 0;
        Status = mame is null
            ? "Set up MAME on the Emulators tab first."
            : imported is null
                ? $"MAME {mame.Version} is ready. Check your sets to add your arcade games."
                : _services.MameNotice() ?? $"{count.ToString("N0", CultureInfo.CurrentCulture)} arcade games, last checked with MAME {imported}.";
    }

    [RelayCommand]
    private async Task AddFolder()
    {
        if (PickFolders is null)
            return;
        var picked = await PickFolders("Choose folders of MAME sets");
        if (picked.Count == 0)
            return;
        foreach (var path in picked.Where(p => !RomFolders.Contains(p, StringComparer.OrdinalIgnoreCase)))
            RomFolders.Add(path);
        _services.MameRomFolders = [.. RomFolders];
    }

    [RelayCommand]
    private void RemoveFolder(string folder)
    {
        RomFolders.Remove(folder);
        _services.MameRomFolders = [.. RomFolders];
    }

    [RelayCommand]
    private void FindFolders()
    {
        var found = MameLibrary.DetectRomFolders(_services.Mame?.InstallFolder);
        foreach (var f in found.Where(f => !RomFolders.Contains(f, StringComparer.OrdinalIgnoreCase)))
            RomFolders.Add(f);
        _services.MameRomFolders = [.. RomFolders];
        Status = found.Count == 0 ? "No folders of MAME sets were found. Add one with Add folder." : $"Found {found.Count} folder{(found.Count == 1 ? "" : "s")} of MAME sets.";
    }

    [RelayCommand]
    private async Task Check()
    {
        if (IsBusy)
        {
            _cts?.Cancel();
            return;
        }
        if (_services.Mame is not { } mame)
        {
            Status = "Set up MAME on the Emulators tab first.";
            return;
        }
        IsBusy = true;
        _cts = new CancellationTokenSource();
        var progress = new Progress<MameScanProgress>(p => Dispatcher.UIThread.Post(() =>
        {
            Status = p.Total > 0 ? $"{p.Stage}… {p.Done:N0} of {p.Total:N0}" : p.Stage + "…";
            Progress = p.Total > 0 ? (double)p.Done / p.Total : 0;
        }));
        try
        {
            var filters = Filters();
            var scan = await _services.Arcade.ScanAsync(mame, filters, progress, _cts.Token);
            Status = "Updating your library…";
            var result = await Task.Run(() => _services.Arcade.Import(scan, filters));
            ShowScan(scan);
            Status = $"Done: {result.Added:N0} games added, {result.Removed:N0} removed, {result.Kept:N0} already in your library.";
            // The new games' bezels are fetched now, in the background, as Settings, Bezels would.
            if (result.Added > 0 && _services.StartMameBezelDownload())
                Status += " Their arcade bezels are downloading in the background.";
        }
        catch (OperationCanceledException)
        {
            Status = "Check cancelled. Your library hasn't changed.";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception
                                   or RetroMania.Core.Emulators.LaunchException or System.Xml.XmlException)
        {
            Status = $"Couldn't check your sets: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            Progress = 0;
        }
    }

    private void ShowScan(MameScanResult scan)
    {
        var shown = scan.Games.Count;
        var incomplete = scan.Problems.Count;
        Summary = $"MAME {scan.MameVersion} knows {scan.Machines:N0} machines. With these filters you have {shown:N0} arcade games"
            + (incomplete > 0 ? $"; {incomplete:N0} more sets are incomplete." : ".");
        var names = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["mechanical"] = "mechanical",
            ["not arcade"] = "consoles and computers",
            ["casino"] = "fruit machines and casino",
            ["mahjong"] = "mahjong",
            ["quiz"] = "quiz",
            ["adult"] = "adult",
            ["not working"] = "not working",
            ["imperfect"] = "imperfect",
            ["clone"] = "other versions of the same game",
            ["incomplete"] = "incomplete",
        };
        HiddenSummary = scan.Hidden.Count == 0
            ? ""
            : "Hidden from sets you have: " + string.Join(", ", scan.Hidden.OrderByDescending(h => h.Value)
                .Select(h => $"{h.Value:N0} {names.GetValueOrDefault(h.Key, h.Key)}")) + ".";
        Problems.Clear();
        foreach (var (m, set) in scan.Problems.Take(500))
        {
            var parts = new List<string>();
            if (set.MissingRoms > 0)
                parts.Add($"{set.MissingRoms} ROM{(set.MissingRoms == 1 ? "" : "s")} missing or wrong");
            if (set.MissingDisks > 0)
                parts.Add($"{set.MissingDisks} CHD{(set.MissingDisks == 1 ? "" : "s")} missing");
            Problems.Add(new ArcadeProblem(m.Description, m.Name, string.Join(", ", parts)));
        }
        HasProblems = Problems.Count > 0;
    }
}
