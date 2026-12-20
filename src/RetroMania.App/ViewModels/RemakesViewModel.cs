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

    // ---------- Where to look: the remakes catalogue, or itch.io ----------

    public IReadOnlyList<string> Sources { get; } = ["Remakes catalogue", "itch.io"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCatalogue), nameof(IsItch), nameof(SearchHint))]
    public partial string SelectedSource { get; set; } = "Remakes catalogue";

    public bool IsItch => SelectedSource == "itch.io";
    public bool IsCatalogue => !IsItch;

    public string SearchHint => IsItch
        ? "Filter the itch.io games listed below"
        : "Search by the remake or the original game, for example Transport Tycoon";

    partial void OnSelectedSourceChanged(string value)
    {
        if (value is null)
        {
            SelectedSource = "Remakes catalogue";
            return;
        }
        if (IsItch && _itch.Count == 0)
            _ = LoadItchAsync(more: false);
        else if (IsItch)
            ShowItch();
        else
            ShowResults();
    }

    public IReadOnlyList<string> ItchTags { get; } = ItchFeed.Tags.Select(t => t.Label).ToList();
    public IReadOnlyList<string> ItchOrders { get; } = ItchFeed.Orders.Select(o => o.Label).ToList();

    [ObservableProperty]
    public partial string SelectedItchTag { get; set; } = ItchFeed.Tags[0].Label;

    [ObservableProperty]
    public partial string SelectedItchOrder { get; set; } = ItchFeed.Orders[0].Label;

    partial void OnSelectedItchTagChanged(string value)
    {
        if (value is null)
            SelectedItchTag = ItchFeed.Tags[0].Label;
        else if (IsItch)
            _ = LoadItchAsync(more: false);
    }

    partial void OnSelectedItchOrderChanged(string value)
    {
        if (value is null)
            SelectedItchOrder = ItchFeed.Orders[0].Label;
        else if (IsItch)
            _ = LoadItchAsync(more: false);
    }

    private readonly List<ItchGame> _itch = [];
    private int _itchPage;
    private int _itchRequest;

    [ObservableProperty]
    public partial IReadOnlyList<ItchRowViewModel> ItchResults { get; set; } = [];

    /// <summary>True while itch.io may have another page of games to list.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoreItchCommand))]
    public partial bool ItchHasMore { get; set; }

    [RelayCommand(CanExecute = nameof(CanMoreItch))]
    private Task MoreItchAsync() => LoadItchAsync(more: true);

    private bool CanMoreItch() => ItchHasMore && !Busy;

    private async Task LoadItchAsync(bool more)
    {
        var request = ++_itchRequest;
        var tag = ItchFeed.Tags.First(t => t.Label == SelectedItchTag).Tag;
        var order = ItchFeed.Orders.First(o => o.Label == SelectedItchOrder).Path;
        var page = more ? _itchPage + 1 : 1;
        Busy = true;
        StatusIsError = false;
        Status = "Fetching games from itch.io…";
        try
        {
            var games = await Task.Run(() => services.Itch.GetAsync(tag, order, page, CancellationToken.None));
            if (request != _itchRequest)
                return;
            if (!more)
                _itch.Clear();
            var known = _itch.Select(g => g.Url).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _itch.AddRange(games.Where(g => known.Add(g.Url)));
            _itchPage = page;
            ItchHasMore = games.Count >= ItchFeed.PageSize;
            Status = "";
        }
        catch (RemakeException e)
        {
            if (request != _itchRequest)
                return;
            Status = e.Message;
            StatusIsError = true;
        }
        finally
        {
            if (request == _itchRequest)
                Busy = false;
        }
        MoreItchCommand.NotifyCanExecuteChanged();
        if (IsItch)
            ShowItch();
    }

    private void ShowItch()
    {
        var words = SearchText.Trim();
        var rows = _itch
            .Where(g => words.Length == 0 || g.Name.Contains(words, StringComparison.OrdinalIgnoreCase)
                        || g.Description.Contains(words, StringComparison.OrdinalIgnoreCase))
            .Select(g => new ItchRowViewModel(g)).ToList();
        ResultNote = _itch.Count == 0 ? ""
            : words.Length == 0 ? $"{rows.Count:N0} games listed"
            : $"{rows.Count:N0} of {_itch.Count:N0} match";
        if (!Busy && !StatusIsError)
            Status = rows.Count == 0 && _itch.Count > 0 ? $"None of the games listed match \"{words}\". Load more, or clear the filter." : "";
        ItchResults = rows;
    }

    // ---------- Order and filters for the catalogue ----------

    private const string SortName = "A to Z";
    private const string SortNewest = "Newest";
    private const string SortUpdated = "Recently updated";

    public IReadOnlyList<string> SortOptions { get; } = [SortName, SortNewest, SortUpdated];

    [ObservableProperty]
    public partial string SelectedSort { get; set; } = SortName;

    public IReadOnlyList<string> KindOptions { get; } = ["All kinds", "Remakes", "Clones", "Official releases", "Inspired by"];

    [ObservableProperty]
    public partial string SelectedKind { get; set; } = "All kinds";

    public IReadOnlyList<string> NeedsOptions { get; } = ["Any game files", "Plays on its own", "Needs the original game"];

    [ObservableProperty]
    public partial string SelectedNeeds { get; set; } = "Any game files";

    public IReadOnlyList<string> DevelopmentOptions { get; } = ["Any state", "Finished", "Still being worked on", "No longer worked on"];

    [ObservableProperty]
    public partial string SelectedDevelopment { get; set; } = "Any state";

    public IReadOnlyList<string> PlayersOptions { get; } = ["Any players", "Multiplayer", "Single player"];

    [ObservableProperty]
    public partial string SelectedPlayers { get; set; } = "Any players";

    /// <summary>Only remakes Retro Mania can download and install itself.</summary>
    [ObservableProperty]
    public partial bool OnlyInstallable { get; set; }

    // A chip list or drop-down briefly reports nothing picked while it is rebuilt: put the first choice back.
    partial void OnSelectedSortChanged(string value) => Rearrange(value, SortName, v => SelectedSort = v);

    partial void OnSelectedKindChanged(string value) => Rearrange(value, KindOptions[0], v => SelectedKind = v);

    partial void OnSelectedNeedsChanged(string value) => Rearrange(value, NeedsOptions[0], v => SelectedNeeds = v);

    partial void OnSelectedDevelopmentChanged(string value) => Rearrange(value, DevelopmentOptions[0], v => SelectedDevelopment = v);

    partial void OnSelectedPlayersChanged(string value) => Rearrange(value, PlayersOptions[0], v => SelectedPlayers = v);

    partial void OnOnlyInstallableChanged(bool value) => ShowResults();

    private void Rearrange(string? value, string first, Action<string> reset)
    {
        if (value is null)
            reset(first);
        else
            ShowResults();
    }

    private RemakeFilter Filter() => new(
        Type: SelectedKind switch { "Remakes" => "remake", "Clones" => "clone", "Official releases" => "official", "Inspired by" => "similar", _ => null },
        NeedsOriginal: SelectedNeeds switch { "Plays on its own" => false, "Needs the original game" => true, _ => null },
        Development: SelectedDevelopment switch { "Finished" => "complete", "Still being worked on" => "active", "No longer worked on" => "halted", _ => null },
        Multiplayer: SelectedPlayers switch { "Multiplayer" => true, "Single player" => false, _ => null },
        CanInstall: OnlyInstallable);

    /// <summary>How many remakes are showing, such as "86 remakes starting with B".</summary>
    [ObservableProperty]
    public partial string ResultNote { get; set; } = "";

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(MoreItchCommand))]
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
        else if (IsCatalogue)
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
        if (IsCatalogue)
            ShowResults();
    }

    private async Task SearchSoonAsync()
    {
        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(200, cts.Token);
            if (IsItch)
                ShowItch();
            else
                ShowResults();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void ShowResults()
    {
        if (IsItch)
            return;
        var installed = services.Remakes.List().ToDictionary(r => r.Id, StringComparer.Ordinal);
        var entries = _catalogue?.Entries ?? [];
        var searching = !string.IsNullOrWhiteSpace(SearchText);
        var letter = SelectedLetter;
        var rows = new List<RemakeRowViewModel>();
        // By name a search keeps its best matches first and browsing runs from A to Z; by date the latest come first.
        var sort = SelectedSort == SortNewest ? RemakeSort.Newest : SelectedSort == SortUpdated ? RemakeSort.Updated : RemakeSort.Name;
        var filter = Filter();
        var filtering = filter != new RemakeFilter();
        var found = RemakeCatalog.Arrange(entries, SearchText, sort, filter);
        foreach (var e in found)
            if (StartsWith(e.Name, letter))
                rows.Add(new RemakeRowViewModel(this, e, installed.GetValueOrDefault(e.Id)));
        // Remakes added by hand aren't in the catalogue: list them too, so they can be removed here.
        var known = entries.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var words = SearchText.Trim();
        // They carry none of the catalogue's details, so a filter leaves them out.
        var own = installed.Values
            .Where(r => !filtering && !known.Contains(r.Id) && StartsWith(r.Title, letter)
                        && (!searching || r.Title.Contains(words, StringComparison.OrdinalIgnoreCase)))
            .Select(r => new RemakeRowViewModel(this, null, r));
        rows.AddRange(own);
        if (!searching && sort == RemakeSort.Name)
            rows.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        HasResults = rows.Count > 0;
        ResultNote = rows.Count == 0 ? ""
            : (rows.Count == 1 ? "1 remake" : $"{rows.Count:N0} remakes")
              + (letter == "All" ? "" : letter == "0-9" ? " starting with a number or symbol" : $" starting with {letter}")
              + (searching ? $" for \"{words}\"" : "")
              + (filtering ? ", filtered" : "");
        if (_catalogue is not null)
        {
            CatalogueNote = $"{entries.Count:N0} remakes and clones for Windows · list fetched {_catalogue.Downloaded.ToLocalTime():d MMM yyyy}";
            if (rows.Count == 0 && !StatusIsError && !Busy)
                Status = filtering ? "No remakes match these filters. Set one back to its first choice to see more."
                    : searching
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

/// <summary>One itch.io game in the list: what it is, and opening its page.</summary>
public sealed partial class ItchRowViewModel(ItchGame game) : ViewModelBase
{
    public string Name { get; } = game.Name;
    public string Description { get; } = game.Description;
    public bool HasDescription => Description.Length > 0;

    public string Facts { get; } = string.Join(" · ", new[]
    {
        game.Genre,
        game.Updated is { } when ? "Updated " + when.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture) : "",
        new Uri(game.Url).Host,
    }.Where(f => f.Length > 0));

    [RelayCommand]
    private void Open() => RemakesViewModel.Open(game.Url);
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
        _installedVersion = installed?.Version;
        var kind = entry?.Type is "clone" ? "Clone" : entry?.Type is "similar" ? "Inspired by" : entry?.Type is "official" ? "Official release" : "Remake";
        Original = entry is { Originals.Count: > 0 }
            ? $"{kind}{(kind == "Inspired by" ? "" : " of")} {string.Join(", ", entry.Originals)}"
            : installed?.Source is { } source ? "Added from " + source : "";
        // Some entries carry web markup in their notes; show the words only.
        Info = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(entry?.Info ?? "", "<[^>]+>", "")).Trim();
        var facts = new System.Collections.Generic.List<string>();
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var dates = new System.Collections.Generic.List<string>();
        if (entry?.Added is { } added)
            dates.Add("Added " + added.ToString("d MMM yyyy", culture));
        if (entry?.Updated is { } updated && updated != entry.Added)
            dates.Add("Updated " + updated.ToString("d MMM yyyy", culture));
        Dates = string.Join(" · ", dates);
        if (entry?.Development is { } development)
            facts.Add(development switch
            {
                "complete" => "Finished",
                "very active" or "active" => "Being worked on",
                "sporadic" => "Worked on now and then",
                "halted" => "No longer worked on",
                _ => development,
            });
        if (entry is { Multiplayer.Count: > 0 })
            facts.Add("Multiplayer: " + string.Join(", ", entry.Multiplayer));
        if (entry is { Licenses.Count: > 0 })
            facts.Add("Licence: " + string.Join(", ", entry.Licenses));
        if (entry?.Recipe is { } recipe && installed?.Version is { } have && !SameVersion(have, recipe.Version))
            facts.Add($"Installed {have} · version {recipe.Version} is available");
        else if (entry?.Recipe is { } listed)
            facts.Add($"Version {listed.Version}, fingerprint checked");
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

    private string? _installedVersion;

    private static bool SameVersion(string? a, string? b) =>
        string.Equals(a?.Trim().TrimStart('v', 'V'), b?.Trim().TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase);

    /// <summary>An installed remake from the catalogue can be checked for a newer version.</summary>
    public bool ShowUpdate => IsInstalled && _entry is not null && (_entry.Recipe is not null || _entry.GitHub is not null) && !Working && !Confirming;

    /// <summary>Looks for a newer version than the one installed; nothing is fetched until the user confirms.</summary>
    [RelayCommand]
    private async Task CheckUpdateAsync()
    {
        if (_entry is null)
            return;
        Working = true;
        Status = "Looking for a newer version…";
        try
        {
            _download = await _owner.Library.FindDownloadAsync(_entry, CancellationToken.None);
            if (_download is null)
            {
                Status = "The project has no Windows download to compare with any more. Open its page to look for a newer version.";
                return;
            }
            if (_download.Version is null || SameVersion(_download.Version, _installedVersion))
            {
                Status = _installedVersion is null ? "The project doesn't number its versions, so it can't be compared." : $"You have the newest version ({_installedVersion}).";
                return;
            }
            var check = _download.Sha256 is null
                ? "The project publishes no fingerprint for this file, so it can't be checked."
                : "The file is checked against its published fingerprint.";
            Status = $"Version {_download.Version} is available{(_installedVersion is null ? "" : $" (you have {_installedVersion})")}. It will be downloaded from {new Uri(_download.Url).Host} "
                     + $"and put over the one installed; saves kept in the game's folder stay. {check}";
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

    public string Id { get; }
    public string Name { get; }
    public string Original { get; }
    public string Info { get; }

    [ObservableProperty]
    public partial string Facts { get; set; }

    public string Notes { get; }
    public bool HasInfo => Info.Length > 0;
    public bool HasFacts => Facts.Length > 0;

    /// <summary>When the catalogue first listed the game and last changed its entry.</summary>
    public string Dates { get; }

    public bool HasDates => Dates.Length > 0;
    public bool HasNotes => Notes.Length > 0;
    public bool NeedsOriginal { get; }
    public string? PageUrl { get; }
    public bool HasPage => PageUrl is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstall), nameof(ShowUpdate))]
    public partial bool IsInstalled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstall))]
    public partial bool CanInstall { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstall), nameof(ShowUpdate))]
    public partial bool Working { get; set; }

    /// <summary>True once a download has been found and the user is asked to go ahead.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstall), nameof(ShowUpdate))]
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
            var updating = IsInstalled;
            var before = _installedVersion;
            var remake = await Task.Run(() => _owner.Library.InstallAsync(entry, download, progress, cts.Token));
            _installedVersion = remake.Version;
            IsInstalled = true;
            Working = false;
            if (updating)
                Facts = Facts.Replace($"Installed {before} · version {entry.Recipe?.Version} is available", $"Version {remake.Version}, fingerprint checked", StringComparison.Ordinal)
                    .Replace($"Installed {before}", $"Installed {remake.Version}", StringComparison.Ordinal);
            Status = updating ? $"Updated to version {remake.Version}." : "";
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
