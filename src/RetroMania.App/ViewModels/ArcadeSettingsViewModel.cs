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

/// <summary>A CHD a game needs: where MAME expects it under a ROM folder, and the game it is for.</summary>
public sealed record MissingChdRow(string Path, string Title);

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

    /// <summary>Puts text on the clipboard. Set by the view.</summary>
    public Func<string, Task>? CopyText { get; set; }

    /// <summary>Asks where to save a text file (suggested name, then the text). Set by the view.</summary>
    public Func<string, string, Task<bool>>? SaveText { get; set; }

    /// <summary>Every missing CHD the last check found.</summary>
    private IReadOnlyList<MissingChd> _allMissingChds = [];

    /// <summary>The ones listed: all of them, or without those for other versions of games already shown.</summary>
    private IReadOnlyList<MissingChd> _missingChds = [];

    /// <summary>Also list CHDs for other versions of games the library already has a working version of.</summary>
    [ObservableProperty]
    public partial bool IncludeOtherVersions { get; set; }

    [ObservableProperty]
    public partial bool HasOtherVersionChds { get; set; }

    partial void OnIncludeOtherVersionsChanged(bool value) => ShowMissingChds();

    public ObservableCollection<MissingChdRow> MissingChds { get; } = [];

    [ObservableProperty]
    public partial bool HasMissingChds { get; set; }

    [ObservableProperty]
    public partial string MissingChdSummary { get; set; } = "";

    [ObservableProperty]
    public partial string ChdStatus { get; set; } = "";

    // ---------- Missing sound samples ----------

    private IReadOnlyList<MissingSamples> _missingSamples = [];

    public ObservableCollection<MissingChdRow> MissingSamples { get; } = [];

    [ObservableProperty]
    public partial bool HasMissingSamples { get; set; }

    [ObservableProperty]
    public partial string MissingSamplesSummary { get; set; } = "";

    [ObservableProperty]
    public partial string SamplesStatus { get; set; } = "";

    private void ShowMissingSamples(IReadOnlyList<MissingSamples> missing)
    {
        _missingSamples = missing;
        MissingSamples.Clear();
        foreach (var s in missing.Take(500))
            MissingSamples.Add(new MissingChdRow(s.FileName + (s.Partial ? "  (incomplete)" : ""), s.Title));
        HasMissingSamples = missing.Count > 0;
        MissingSamplesSummary = SamplesListSummary(missing.Count, missing.Sum(s => s.Games.Count), missing.Count(s => s.Partial));
    }

    public static string SamplesListSummary(int sets, int games, int partial) =>
        $"{games:N0} game{(games == 1 ? "" : "s")} in your library use{(games == 1 ? "s" : "")} recorded sounds from "
        + $"{sets:N0} sample set{(sets == 1 ? "" : "s")} that MAME's samples folder doesn't have"
        + (partial == 0 ? "." : $" in full ({partial:N0} {(partial == 1 ? "is" : "are")} there with sounds missing).")
        + " The games still play, but some of their sound is silent. Each line is the file MAME expects in its samples folder.";

    [RelayCommand]
    private async Task CopySamplesList()
    {
        if (CopyText is null || _missingSamples.Count == 0)
            return;
        await CopyText(MameSamples.ListText(_missingSamples));
        SamplesStatus = $"Copied {_missingSamples.Count:N0} lines.";
    }

    [RelayCommand]
    private async Task SaveSamplesList()
    {
        if (SaveText is null || _missingSamples.Count == 0)
            return;
        if (await SaveText("Missing samples.txt", MameSamples.ListText(_missingSamples) + Environment.NewLine))
            SamplesStatus = "List saved.";
    }

    /// <summary>Takes the missing sample sets from folders the user picks, copies them into MAME's samples folder and checks again.</summary>
    [RelayCommand]
    private async Task AddSamples()
    {
        if (PickFolders is null || IsBusy || _missingSamples.Count == 0 || _services.Mame is not { } mame)
            return;
        var picked = await PickFolders("Choose a folder that has MAME samples in it");
        if (picked.Count == 0)
            return;
        var target = RetroMania.Core.Mame.MameSamples.Folders(mame.InstallFolder).FirstOrDefault() ?? Path.Combine(mame.InstallFolder, "samples");
        IsBusy = true;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        SamplesStatus = "Looking for samples…";
        var added = 0;
        try
        {
            var left = _missingSamples;
            var incomplete = new List<string>();
            foreach (var folder in picked)
            {
                var result = await Task.Run(() => MameSamples.AddFrom(folder, left, target, token), token);
                added += result.Added;
                incomplete.AddRange(result.Incomplete);
                // What is still wanted is worked out again from the folder itself.
                left = [.. left.Where(s => !File.Exists(Path.Combine(target, s.FileName)) || s.Partial)];
            }
            SamplesStatus = SamplesSummary(added, incomplete, _missingSamples.Count - added);
        }
        catch (OperationCanceledException)
        {
            SamplesStatus = "Cancelled. Samples already copied stay where they are.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SamplesStatus = $"Couldn't copy the samples: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
        if (added > 0)
        {
            var summary = SamplesStatus;
            await Check();
            SamplesStatus = summary;
        }
    }

    public static string SamplesSummary(int added, IReadOnlyList<string> incomplete, int stillMissing)
    {
        var text = added == 0 ? "None of the missing sample sets were found there." : $"Added {added:N0} sample set{(added == 1 ? "" : "s")}.";
        if (incomplete.Count > 0)
            text += $" {incomplete.Count:N0} found there {(incomplete.Count == 1 ? "doesn't" : "don't")} have every sound this MAME names, so "
                + $"{(incomplete.Count == 1 ? "it was" : "they were")} left: {string.Join(", ", incomplete.Take(3))}{(incomplete.Count > 3 ? ", …" : "")}.";
        if (added > 0 && stillMissing > 0)
            text += $" {stillMissing:N0} still missing.";
        return text;
    }

    [RelayCommand]
    private async Task CopyChdList()
    {
        if (CopyText is null || _missingChds.Count == 0)
            return;
        await CopyText(MameChds.ListText(_missingChds));
        ChdStatus = $"Copied {_missingChds.Count:N0} lines.";
    }

    [RelayCommand]
    private async Task SaveChdList()
    {
        if (SaveText is null || _missingChds.Count == 0)
            return;
        if (await SaveText("Missing CHDs.txt", MameChds.ListText(_missingChds) + Environment.NewLine))
            ChdStatus = "List saved.";
    }

    /// <summary>
    /// Takes the missing CHDs from folders the user picks (a download folder, another drive, a full
    /// set), copies the right ones into place and checks the sets again.
    /// </summary>
    [RelayCommand]
    private async Task AddChds()
    {
        if (PickFolders is null || IsBusy || _missingChds.Count == 0 || _services.Mame is not { } mame)
            return;
        var picked = await PickFolders("Choose a folder that has CHDs in it");
        if (picked.Count == 0)
            return;
        var fallback = RomFolders.FirstOrDefault(Directory.Exists) ?? mame.AllRomFolders.FirstOrDefault();
        if (fallback is null)
        {
            ChdStatus = "Add a folder of MAME sets first, so there is somewhere to put them.";
            return;
        }
        IsBusy = true;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var progress = new Progress<(int Done, int Total, string Name)>(p => Dispatcher.UIThread.Post(() =>
        {
            if (p.Name.Length > 0)
                ChdStatus = $"Looking for {p.Name}… {p.Done + 1:N0} of {p.Total:N0}";
            Progress = p.Total > 0 ? (double)p.Done / p.Total : 0;
        }));
        var added = 0;
        try
        {
            var left = _missingChds;
            var notes = new List<ChdAddResult>();
            foreach (var folder in picked)
            {
                var results = await Task.Run(() => MameChds.AddFrom(folder, left, fallback, progress, token), token);
                added += results.Count(r => r.State == ChdAddState.Added);
                notes.RemoveAll(n => results.Any(r => r.Chd == n.Chd && r.State != ChdAddState.NotFound));
                notes.AddRange(results.Where(r => r.State is ChdAddState.WrongVersion or ChdAddState.Failed));
                left = [.. results.Where(r => r.State != ChdAddState.Added).Select(r => r.Chd)];
            }
            ChdStatus = ChdSummary(added, notes, left.Count);
        }
        catch (OperationCanceledException)
        {
            ChdStatus = "Cancelled. CHDs already copied stay where they are.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ChdStatus = $"Couldn't read that folder: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            Progress = 0;
        }
        if (added > 0)
        {
            var summary = ChdStatus;
            await Check();
            ChdStatus = summary;
        }
    }

    public static string ChdSummary(int added, IReadOnlyList<ChdAddResult> notes, int stillMissing)
    {
        var parts = new List<string> { added == 0 ? "None of the missing CHDs were in that folder" : $"{added:N0} CHD{(added == 1 ? "" : "s")} added" };
        var wrong = notes.Where(n => n.State == ChdAddState.WrongVersion).ToList();
        var failed = notes.Where(n => n.State == ChdAddState.Failed).ToList();
        if (wrong.Count > 0)
            parts.Add($"{wrong.Count:N0} left out because they are a different version from the one this MAME needs ({Names(wrong)})");
        if (failed.Count > 0)
            parts.Add($"{failed.Count:N0} couldn't be copied ({Names(failed)}: {failed[0].Detail})");
        if (added > 0 && stillMissing > 0)
            parts.Add($"{stillMissing:N0} still missing");
        return string.Join("; ", parts) + ".";

        static string Names(List<ChdAddResult> list) =>
            string.Join(", ", list.Take(3).Select(n => n.Chd.RelativePath)) + (list.Count > 3 ? ", …" : "");
    }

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

        _allMissingChds = scan.MissingChds;
        ShowMissingChds();
        ChdStatus = "";
        ShowMissingSamples(scan.MissingSamples);
        SamplesStatus = "";
    }

    private void ShowMissingChds()
    {
        var others = _allMissingChds.Count(c => c.OtherVersion);
        HasOtherVersionChds = others > 0;
        _missingChds = IncludeOtherVersions ? _allMissingChds : [.. _allMissingChds.Where(c => !c.OtherVersion)];
        MissingChds.Clear();
        foreach (var chd in _missingChds.Take(500))
            MissingChds.Add(new MissingChdRow(chd.RelativePath, chd.Title));
        HasMissingChds = _allMissingChds.Count > 0;
        MissingChdSummary = ChdListSummary(_allMissingChds.Count - others, others, IncludeOtherVersions)
            + " Each line is the folder and file MAME expects inside your sets folder."
            + (_missingChds.Count > 500 ? " The first 500 are listed; copying or saving gives them all." : "");
    }

    public static string ChdListSummary(int wanted, int others, bool includeOthers)
    {
        static string Files(int n) => $"{n:N0} CHD file{(n == 1 ? "" : "s")}";
        var text = wanted == 0
            ? "No CHDs are missing for games that would be added to your library."
            : $"{Files(wanted)} {(wanted == 1 ? "is" : "are")} missing for games that would be added to your library.";
        if (others > 0)
            text += $" {Files(others)} more {(others == 1 ? "is" : "are")} for other versions of games you already have"
                + (includeOthers ? ", and listed too." : ": tick the box to list them too.");
        return text;
    }
}
