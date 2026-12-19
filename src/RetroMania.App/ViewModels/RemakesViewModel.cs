using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Remakes;

namespace RetroMania.App.ViewModels;

/// <summary>
/// The Retro Remakes page: search the catalogue of free remakes, install the ones with a Windows download,
/// open the project's page for the rest, and add a remake downloaded by hand.
/// </summary>
public sealed partial class RemakesViewModel(AppServices services, Func<Task> libraryChanged) : ViewModelBase
{
    private RemakeCatalogFile? _catalogue;
    private CancellationTokenSource? _searchCts;

    /// <summary>The remakes showing. Replaced whole on each search, so a long list fills in one step.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<RemakeRowViewModel> Results { get; set; } = [];

    /// <summary>All, each letter, and 0-9 for names that start with a digit or a symbol.</summary>
    public IReadOnlyList<string> Letters { get; } =
        ["All", .. Enumerable.Range('A', 26).Select(c => ((char)c).ToString()), "0-9"];

    [ObservableProperty]
    public partial string SelectedLetter { get; set; } = "All";

    partial void OnSelectedLetterChanged(string value)
    {
        // Avalonia clears the selection for a moment when the list is rebuilt; treat that as All.
        if (value is null)
            SelectedLetter = "All";
        else
            ShowResults();
    }

    /// <summary>How many remakes are showing, such as "86 remakes starting with B".</summary>
    [ObservableProperty]
    public partial string ResultNote { get; set; } = "";

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyPropertyChangedFor(nameof(ShowStatus))]
    public partial bool Busy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStatus))]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial bool StatusIsError { get; set; }

    /// <summary>True when there is something to say and the busy line isn't already saying it.</summary>
    public bool ShowStatus => Status.Length > 0 && !Busy;

    /// <summary>How many remakes the catalogue has and when it was fetched.</summary>
    [ObservableProperty]
    public partial string CatalogueNote { get; set; } = "";

    [ObservableProperty]
    public partial bool HasResults { get; set; }

    partial void OnSearchTextChanged(string value) => _ = SearchSoonAsync();

    /// <summary>Called when the page is shown: loads the catalogue the first time.</summary>
    public async Task OpenAsync()
    {
        if (_catalogue is null)
            await LoadAsync(refresh: false);
        else
            ShowResults();
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task RefreshAsync() => LoadAsync(refresh: true);

    private bool NotBusy() => !Busy;

    private async Task LoadAsync(bool refresh)
    {
        Busy = true;
        StatusIsError = false;
        Status = "Fetching the list of remakes…";
        try
        {
            _catalogue = await Task.Run(() => services.RemakeCatalog.GetAsync(refresh, CancellationToken.None));
            Status = "";
        }
        catch (RemakeException e)
        {
            Status = e.Message;
            StatusIsError = true;
        }
        finally
        {
            Busy = false;
        }
        ShowResults();
    }

    private async Task SearchSoonAsync()
    {
        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(200, cts.Token);
            ShowResults();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void ShowResults()
    {
        var installed = services.Remakes.List().ToDictionary(r => r.Id, StringComparer.Ordinal);
        var entries = _catalogue?.Entries ?? [];
        var searching = !string.IsNullOrWhiteSpace(SearchText);
        var letter = SelectedLetter;
        var rows = new List<RemakeRowViewModel>();
        // A search keeps its best matches first; browsing is the whole list from A to Z.
        var found = searching
            ? RemakeCatalog.Search(entries, SearchText, int.MaxValue)
            : entries.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var e in found)
            if (StartsWith(e.Name, letter))
                rows.Add(new RemakeRowViewModel(this, e, installed.GetValueOrDefault(e.Id)));
        // Remakes added by hand aren't in the catalogue: list them too, so they can be removed here.
        var known = entries.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var words = SearchText.Trim();
        var own = installed.Values
            .Where(r => !known.Contains(r.Id) && StartsWith(r.Title, letter)
                        && (!searching || r.Title.Contains(words, StringComparison.OrdinalIgnoreCase)))
            .Select(r => new RemakeRowViewModel(this, null, r));
        rows.AddRange(own);
        if (!searching)
            rows.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        HasResults = rows.Count > 0;
        ResultNote = rows.Count == 0 ? ""
            : (rows.Count == 1 ? "1 remake" : $"{rows.Count:N0} remakes")
              + (letter == "All" ? "" : letter == "0-9" ? " starting with a number or symbol" : $" starting with {letter}")
              + (searching ? $" for \"{words}\"" : "");
        if (_catalogue is not null)
        {
            CatalogueNote = $"{entries.Count:N0} remakes and clones for Windows · list fetched {_catalogue.Downloaded.ToLocalTime():d MMM yyyy}";
            if (rows.Count == 0 && !StatusIsError && !Busy)
                Status = searching
                    ? $"Nothing found for \"{SearchText.Trim()}\"{(letter == "All" ? "" : " under " + letter)}. Try the name of the original game."
                    : $"No remakes start with {letter}.";
            else if (!StatusIsError && !Busy)
                Status = "";
        }
        Results = rows;
    }

    /// <summary>True when a name belongs under a letter filter; 0-9 takes everything that doesn't start with a letter.</summary>
    internal static bool StartsWith(string name, string letter)
    {
        if (letter == "All")
            return true;
        var first = name.TrimStart().FirstOrDefault();
        var isLetter = first is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z');
        return letter == "0-9" ? !isLetter : isLetter && char.ToUpperInvariant(first) == letter[0];
    }

    /// <summary>Adds a remake from a file the user picked: a zip or 7z to unpack, or the game's own program.</summary>
    public async Task AddLocalAsync(string path)
    {
        Busy = true;
        StatusIsError = false;
        Status = "Adding " + System.IO.Path.GetFileName(path) + "…";
        try
        {
            var remake = await Task.Run(() => services.Remakes.AddLocal(path));
            Status = $"{remake.Title} was added. It starts with {remake.Program}.";
            await ChangedAsync();
        }
        catch (Exception e) when (e is RemakeException or System.IO.IOException or UnauthorizedAccessException)
        {
            Status = e is RemakeException ? e.Message : "That couldn't be added: " + e.Message;
            StatusIsError = true;
        }
        finally
        {
            Busy = false;
        }
    }

    internal RemakeLibrary Library => services.Remakes;

    /// <summary>Tells the library a remake came or went. The list is only rebuilt when a row has to leave it.</summary>
    internal async Task ChangedAsync(bool rebuild = true)
    {
        if (rebuild)
            ShowResults();
        await libraryChanged();
    }

    [RelayCommand]
    private static void OpenCatalogueSite() => Open("https://osgameclones.com");

    internal static void Open(string url)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }
}

/// <summary>One remake in the results: what it is, and installing or removing it.</summary>
public sealed partial class RemakeRowViewModel : ViewModelBase
{
    private readonly RemakesViewModel _owner;
    private readonly RemakeEntry? _entry;
    private RemakeDownload? _download;
    private CancellationTokenSource? _cts;

    public RemakeRowViewModel(RemakesViewModel owner, RemakeEntry? entry, InstalledRemake? installed)
    {
        _owner = owner;
        _entry = entry;
        Id = entry?.Id ?? installed!.Id;
        Name = entry?.Name ?? installed!.Title;
        IsInstalled = installed is not null;
        var kind = entry?.Type is "clone" ? "Clone" : entry?.Type is "similar" ? "Inspired by" : "Remake";
        Original = entry is { Originals.Count: > 0 }
            ? $"{kind}{(kind == "Inspired by" ? "" : " of")} {string.Join(", ", entry.Originals)}"
            : installed?.Source is { } source ? "Added from " + source : "";
        // Some entries carry web markup in their notes; show the words only.
        Info = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(entry?.Info ?? "", "<[^>]+>", "")).Trim();
        var facts = new System.Collections.Generic.List<string>();
        if (entry is { Licenses.Count: > 0 })
            facts.Add("Licence: " + string.Join(", ", entry.Licenses));
        if (entry?.Recipe is { } recipe)
            facts.Add($"Version {recipe.Version}, fingerprint checked");
        else if (entry?.GitHub is not null)
            facts.Add("From the project's GitHub releases");
        if (installed?.Version is { } version && entry?.Recipe is null)
            facts.Add("Installed " + version);
        Facts = string.Join(" · ", facts);
        NeedsOriginal = entry?.NeedsOriginal == true;
        Notes = entry?.Notes ?? "";
        PageUrl = entry?.Page;
        CanInstall = !IsInstalled && (entry?.Recipe is not null || entry?.GitHub is not null);
    }

    public string Id { get; }
    public string Name { get; }
    public string Original { get; }
    public string Info { get; }
    public string Facts { get; }
    public string Notes { get; }
    public bool HasInfo => Info.Length > 0;
    public bool HasFacts => Facts.Length > 0;
    public bool HasNotes => Notes.Length > 0;
    public bool NeedsOriginal { get; }
    public string? PageUrl { get; }
    public bool HasPage => PageUrl is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstall))]
    public partial bool IsInstalled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstall))]
    public partial bool CanInstall { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstall))]
    public partial bool Working { get; set; }

    /// <summary>True once a download has been found and the user is asked to go ahead.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstall))]
    public partial bool Confirming { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    public partial bool ProgressKnown { get; set; }

    public bool HasStatus => Status.Length > 0;

    public bool ShowInstall => CanInstall && !IsInstalled && !Working && !Confirming;

    /// <summary>Finds the download and says where it comes from; nothing is fetched until the user confirms.</summary>
    [RelayCommand]
    private async Task InstallAsync()
    {
        if (_entry is null)
            return;
        Working = true;
        Status = "Looking for a Windows download…";
        try
        {
            _download = await _owner.Library.FindDownloadAsync(_entry, CancellationToken.None);
            if (_download is null)
            {
                CanInstall = false;
                Status = "This project has no ready-made Windows download Retro Mania can unpack. Open its page to get the game, then use \"Add a remake I downloaded\".";
                return;
            }
            var host = new Uri(_download.Url).Host;
            var check = _download.Sha256 is null
                ? "The project publishes no fingerprint for this file, so it can't be checked."
                : "The file is checked against its published fingerprint.";
            Status = $"{_entry.Name} {_download.Version} will be downloaded from {host} and unpacked into your library. {check} "
                     + "Retro Mania didn't make this game and can't vouch for it.";
            Confirming = true;
        }
        catch (RemakeException e)
        {
            Status = e.Message;
        }
        finally
        {
            Working = false;
        }
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        if (_entry is null || _download is null)
            return;
        Confirming = false;
        Working = true;
        ProgressKnown = false;
        var cts = _cts = new CancellationTokenSource();
        var progress = new Progress<RemakeProgress>(p =>
        {
            Status = p.Text + "…";
            ProgressKnown = p.Fraction is not null;
            Progress = (p.Fraction ?? 0) * 100;
        });
        try
        {
            var entry = _entry;
            var download = _download;
            var remake = await Task.Run(() => _owner.Library.InstallAsync(entry, download, progress, cts.Token));
            IsInstalled = true;
            Working = false;
            Status = "";
            await _owner.ChangedAsync(rebuild: false);
        }
        catch (OperationCanceledException)
        {
            Status = "Cancelled.";
        }
        catch (Exception e) when (e is RemakeException or System.IO.IOException or UnauthorizedAccessException)
        {
            Status = e is RemakeException ? e.Message : $"{Name} couldn't be installed: {e.Message}";
        }
        finally
        {
            Working = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
        if (Confirming)
        {
            Confirming = false;
            Status = "";
        }
    }

    [RelayCommand]
    private async Task UninstallAsync()
    {
        Working = true;
        Status = "Removing…";
        try
        {
            await Task.Run(() => _owner.Library.Uninstall(Id));
            Status = "";
            // A catalogue row stays where it is, ready to install again; one added by hand leaves the list.
            if (_entry is not null)
            {
                IsInstalled = false;
                CanInstall = _entry.Recipe is not null || _entry.GitHub is not null;
            }
            await _owner.ChangedAsync(rebuild: _entry is null);
        }
        catch (RemakeException e)
        {
            Status = e.Message;
        }
        finally
        {
            Working = false;
        }
    }

    [RelayCommand]
    private void OpenPage()
    {
        if (PageUrl is not null)
            RemakesViewModel.Open(PageUrl);
    }
}
