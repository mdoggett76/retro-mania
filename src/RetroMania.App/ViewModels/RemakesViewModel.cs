using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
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
/// The Modern Retro Games page: search the catalogue of free remakes, install the ones with a Windows download,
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

    /// <summary>Enter in the filter box: the list already follows the typing, so there is nothing to do but keep the key from playing a game.</summary>
    [RelayCommand]
    private static void KeepEnter()
    {
    }

    public string SearchHint => IsItch
        ? "Filter the games listed by name or description"
        : "Filter by the game or the original it remakes, for example Transport Tycoon";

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

    public IReadOnlyList<string> ItchOrders { get; } = ItchFeed.Orders.Select(o => o.Label).ToList();

    [ObservableProperty]
    public partial string SelectedItchOrder { get; set; } = ItchFeed.Orders[0].Label;

    partial void OnSelectedItchOrderChanged(string value)
    {
        if (value is null)
            SelectedItchOrder = ItchFeed.Orders[0].Label;
        else if (IsItch)
            _ = LoadItchAsync(more: false);
    }

    /// <summary>The machines to list itch.io's games for. None ticked lists itch.io's "retro" tag.</summary>
    public PickList ItchPlatforms => field ??= MakeList("All platforms", "platforms", ItchFeed.Platforms.Select(p => p.Label), () => _ = ReloadItchSoonAsync());

    /// <summary>The years a listed itch.io game may have been released in.</summary>
    public PickList ItchYears => field ??= MakeList("Any year", "years",
        Enumerable.Range(ItchFeed.FirstYear, Math.Max(1, DateTime.Now.Year - ItchFeed.FirstYear + 1)).Reverse().Select(y => y.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        () => _ = YearsChangedAsync());

    /// <summary>The years the catalogue first listed a game in.</summary>
    public PickList CatalogueYears => field ??= MakeList("Any year", "years", [], ShowResults);

    private static PickList MakeList(string all, string many, IEnumerable<string> names, Action changed)
    {
        var list = new PickList(all, many, changed);
        list.SetItems(names);
        return list;
    }

    private CancellationTokenSource? _itchSoon;

    /// <summary>Several machines are often ticked one after another: wait for the ticking to stop before asking itch.io.</summary>
    private async Task ReloadItchSoonAsync()
    {
        _itchSoon?.Cancel();
        var cts = _itchSoon = new CancellationTokenSource();
        try
        {
            await Task.Delay(700, cts.Token);
            if (IsItch)
                await LoadItchAsync(more: false);
            else
                _itch.Clear();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task YearsChangedAsync()
    {
        ShowItch();
        // Few of the games listed so far may be from the years ticked: look further straight away.
        if (IsItch && !Busy && ItchYears.HasChoice && ItchHasMore && ItchResults.Count < FewItchMatches)
            await LoadItchAsync(more: true);
    }

    /// <summary>With years ticked, itch.io is asked for further pages until this many games match (or a few pages have been read).</summary>
    private const int FewItchMatches = 12;
    private const int ItchPagesAtOnce = 4;

    private readonly List<ItchGame> _itch = [];
    private readonly Dictionary<string, SortedSet<string>> _itchMachines = new(StringComparer.OrdinalIgnoreCase);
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
        var chosen = ItchPlatforms.Chosen;
        var tags = chosen.Count == 0
            ? [(Label: "", Tag: ItchFeed.AnyPlatformTag)]
            : ItchFeed.Platforms.Where(p => chosen.Contains(p.Label)).ToList();
        var order = ItchFeed.Orders.First(o => o.Label == SelectedItchOrder).Path;
        Busy = true;
        StatusIsError = false;
        Status = "Fetching games from itch.io…";
        try
        {
            if (!more)
            {
                _itch.Clear();
                _itchMachines.Clear();
                _itchPage = 0;
                ItchHasMore = true;
            }
            for (var read = 0; read < ItchPagesAtOnce && ItchHasMore; read++)
            {
                var page = _itchPage + 1;
                var full = false;
                foreach (var (label, tag) in tags)
                {
                    var games = await Task.Run(() => services.Itch.GetAsync(tag, order, page, CancellationToken.None));
                    if (request != _itchRequest)
                        return;
                    full |= games.Count >= ItchFeed.PageSize;
                    foreach (var game in games)
                    {
                        if (!_itchMachines.TryGetValue(game.Url, out var machines))
                        {
                            _itchMachines[game.Url] = machines = [];
                            _itch.Add(game);
                        }
                        if (label.Length > 0)
                            machines.Add(label);
                    }
                }
                _itchPage = page;
                ItchHasMore = full;
                // One page is enough unless years are ticked and few of the games read so far are from them.
                if (!ItchYears.HasChoice || _itch.Count(InItchYears) >= FewItchMatches * (more ? 2 : 1))
                    break;
            }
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

    private bool InItchYears(ItchGame game)
    {
        var years = ItchYears.Chosen;
        return years.Count == 0
               || (game.Released is { } when && years.Contains(when.Year.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    // The itch.io list's columns: a press on a heading orders the games listed by it, and a second press turns it round.
    private string _itchColumn = "";
    private bool _itchDescending;

    public string ItchNameHeading => Heading("Name");
    public string ItchPlatformHeading => Heading("Platform");
    public string ItchReleasedHeading => Heading("Released");
    public string ItchUpdatedHeading => Heading("Updated");
    public string ItchPriceHeading => Heading("Price");

    private string Heading(string column) => column + (_itchColumn != column ? "" : _itchDescending ? " ▼" : " ▲");

    [RelayCommand]
    private void SortItch(string column)
    {
        if (_itchColumn == column && _itchDescending == StartsDescending(column))
            _itchDescending = !_itchDescending;
        else if (_itchColumn == column)
            _itchColumn = ""; // third press: back to itch.io's own order
        else
        {
            _itchColumn = column;
            _itchDescending = StartsDescending(column);
        }
        foreach (var name in new[] { nameof(ItchNameHeading), nameof(ItchPlatformHeading), nameof(ItchReleasedHeading), nameof(ItchUpdatedHeading), nameof(ItchPriceHeading) })
            OnPropertyChanged(name);
        ShowItch();
    }

    /// <summary>Dates start with the newest first; names, machines and prices start from the low end.</summary>
    private static bool StartsDescending(string column) => column is "Released" or "Updated";

    private static decimal PriceOf(ItchGame game) =>
        decimal.TryParse(new string(game.Price.Where(c => char.IsDigit(c) || c == '.').ToArray()),
            System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var price) ? price : 0;

    private void ShowItch()
    {
        var words = SearchText.Trim();
        IEnumerable<ItchGame> found = _itch
            .Where(g => words.Length == 0 || g.Name.Contains(words, StringComparison.OrdinalIgnoreCase)
                        || g.Description.Contains(words, StringComparison.OrdinalIgnoreCase))
            .Where(InItchYears);
        string Machines(ItchGame g) => string.Join(", ", _itchMachines.GetValueOrDefault(g.Url) ?? []);
        IOrderedEnumerable<ItchGame>? ordered = _itchColumn switch
        {
            "Name" => found.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase),
            "Platform" => found.OrderBy(Machines, StringComparer.OrdinalIgnoreCase),
            "Released" => found.OrderBy(g => g.Released ?? DateTimeOffset.MinValue),
            "Updated" => found.OrderBy(g => g.Updated ?? DateTimeOffset.MinValue),
            "Price" => found.OrderBy(PriceOf),
            _ => null,
        };
        if (ordered is not null)
            found = _itchDescending ? ordered.Reverse() : ordered;
        var rows = found.Select(g => new ItchRowViewModel(g, Machines(g))).ToList();
        var narrowed = words.Length > 0 || ItchYears.HasChoice;
        ResultNote = _itch.Count == 0 ? ""
            : !narrowed ? $"{rows.Count:N0} games listed"
            : $"{rows.Count:N0} of the {_itch.Count:N0} listed match";
        if (!Busy && !StatusIsError)
            Status = rows.Count > 0 || _itch.Count == 0 ? ""
                : ItchHasMore ? "None of the games listed so far match. Press \"Load more games\" to look further, or change the text or years."
                : "None of the games itch.io lists here match. Change the text, platforms or years.";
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

    /// <summary>The machines a downloaded game can be filed under, after "Work it out".</summary>
    public IReadOnlyList<string> ImportMachines { get; } =
        [WorkItOut, .. RetroMania.Core.Platforms.PlatformCatalog.All.Where(p => p.ImportSupported).Select(p => p.Name).Order()];

    private const string WorkItOut = "Work out the machine";

    [ObservableProperty]
    public partial string ImportMachine { get; set; } = WorkItOut;

    /// <summary>
    /// Adds games downloaded for old machines: each is copied into the library, filed under its machine (so it
    /// starts in that machine's emulator) and marked as a modern retro game.
    /// </summary>
    public async Task<bool> ImportRetroAsync(IReadOnlyList<string> files)
    {
        if (Busy || files.Count == 0)
            return false;
        var unknown = false;
        Busy = true;
        StatusIsError = false;
        Status = files.Count == 1 ? "Adding " + Path.GetFileName(files[0]) + "…" : $"Adding {files.Count:N0} files…";
        try
        {
            var assume = ImportMachine == WorkItOut ? null
                : RetroMania.Core.Platforms.PlatformCatalog.All.FirstOrDefault(p => p.ImportSupported && p.Name == ImportMachine);
            var import = new RetroMania.Core.Import.ModernImport(
                services.Db, services.Paths.ManagedRoms, services.Paths.Temp, services.RetroArch?.RdbFolder);
            var started = DateTime.UtcNow.AddSeconds(-2);
            var result = await Task.Run(() => import.AddAsync(files, assume));
            var parts = new List<string>();
            if (result.Added.Count > 0)
                parts.Add(result.Added.Count <= 3
                    ? string.Join("; ", result.Added.Select(g => $"{g.Title} was added under {g.Platform}")) + "."
                    : $"{result.Added.Count:N0} games were added: " + string.Join(", ",
                        result.Added.GroupBy(g => g.Platform).Select(g => $"{g.Count():N0} under {g.Key}")) + ".");
            if (result.AlreadyThere.Count > 0)
                parts.Add((result.AlreadyThere.Count == 1 ? result.AlreadyThere[0] + " was" : $"{result.AlreadyThere.Count:N0} games were")
                    + " already in your library, and now counted as modern retro.");
            if (result.Unknown.Count > 0)
                parts.Add($"Retro Mania couldn't tell which machine {string.Join(", ", result.Unknown.Take(3))} "
                    + $"{(result.Unknown.Count == 1 ? "is" : "are")} for.");
            unknown = result.Unknown.Count > 0;
            if (result.Errors.Count > 0)
                parts.Add(result.Errors[0]);
            if (parts.Count == 0)
                parts.Add("No game was found in what you chose.");
            StatusIsError = result.Added.Count == 0 && result.AlreadyThere.Count == 0;
            Status = string.Join(" ", parts);
            ImportMachine = WorkItOut;
            if (result.Added.Count > 0)
            {
                _ = services.PrefetchBezelsAsync(started, CancellationToken.None);
            }
            if (result.Added.Count > 0 || result.AlreadyThere.Count > 0)
                await libraryChanged();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            StatusIsError = true;
            Status = "The import didn't finish: " + e.Message;
        }
        finally
        {
            Busy = false;
        }
        return unknown;
    }

    /// <summary>Adds a Windows game the user has: a zip or 7z is unpacked into the library, a program stays where it is.</summary>
    public async Task ImportWindowsAsync(string path)
    {
        if (Busy)
            return;
        Busy = true;
        StatusIsError = false;
        Status = "Adding " + Path.GetFileName(path) + "…";
        try
        {
            var game = await Task.Run(() => services.Remakes.AddLocal(path));
            Status = $"{game.Title} was added under Microsoft, Windows. It starts with {game.Program}.";
            await libraryChanged();
        }
        catch (Exception e) when (e is RetroMania.Core.Remakes.RemakeException or IOException or UnauthorizedAccessException)
        {
            StatusIsError = true;
            Status = e.Message;
        }
        finally
        {
            Busy = false;
        }
    }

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
            CatalogueYears.SetItems(_catalogue.Entries.Where(e => e.Added is not null).Select(e => e.Added!.Value.Year).Distinct()
                .OrderByDescending(y => y).Select(y => y.ToString(System.Globalization.CultureInfo.InvariantCulture)));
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
        var years = CatalogueYears.Chosen.Select(y => int.Parse(y, System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
        var filtering = filter != new RemakeFilter() || years.Count > 0;
        var found = RemakeCatalog.Arrange(entries, SearchText, sort, filter);
        foreach (var e in found)
            if (StartsWith(e.Name, letter) && (years.Count == 0 || (e.Added is { } added && years.Contains(added.Year))))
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
public sealed partial class ItchRowViewModel(ItchGame game, string machines) : ViewModelBase
{
    public string Name { get; } = game.Name;
    public string Description { get; } = game.Description;
    public bool HasDescription => Description.Length > 0;

    /// <summary>The machines whose lists the game was found in.</summary>
    public string Platform { get; } = machines;

    public string Released { get; } = Day(game.Released);
    public string Updated { get; } = Day(game.Updated);
    public string Price { get; } = game.Price;

    public string Facts { get; } = string.Join(" · ", new[]
    {
        game.Genre,
        game.RunsOn.Length > 0 ? "Runs on " + game.RunsOn : "",
        new Uri(game.Url).Host,
    }.Where(f => f.Length > 0));

    private static string Day(DateTimeOffset? when) =>
        when is { } day ? day.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture) : "";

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
                Status = "This project has no ready-made Windows download Retro Mania can unpack. Open its page to get the game, then choose Import Games, Import a Windows Game.";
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
