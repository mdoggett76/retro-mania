using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Lists;
using RetroMania.Core.Platforms;
using RetroMania.Core.Themes;

namespace RetroMania.App.ViewModels;

public sealed partial class PlatformNavItem(PlatformInfo info, int count) : NavRow
{
    public PlatformInfo Info { get; } = info;
    public int Count { get; } = count;
    /// <summary>What the sidebar row says, when that isn't the platform's own name.</summary>
    public string? Label { get; init; }

    public string Name => Label ?? Info.Name;

    /// <summary>A store's two pages: true for the games on this PC, false for the ones still to install. Null for every other row.</summary>
    public bool? InstalledOnly { get; init; }

    /// <summary>What the page is called above its games: "Steam: Installed" for a store's page, else the row's own name.</summary>
    public string Title => InstalledOnly is null ? Info.Name : $"{Info.Name}: {Label}";
    public IBrush Accent { get; } = new SolidColorBrush(Color.Parse(info.Accent)).ToImmutable();
    public string CountText => Count.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>A small picture of the machine, once downloaded; the accent dot shows until then.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIcon))]
    public partial Avalonia.Media.Imaging.Bitmap? Icon { get; set; }

    public bool HasIcon => Icon is not null;
}

public sealed record SortItem(string Name, GameSort Sort);

/// <summary>One choice in a filter drop-down; a null category means "any".</summary>
public sealed record FilterOption(string Name, long? CategoryId)
{
    public override string ToString() => Name;
}

/// <summary>The main window: sidebar, featured game, and a virtualised grid over the whole library.</summary>
public partial class MainViewModel : ViewModelBase
{
    private readonly AppServices? _services;
    private List<GameTileViewModel> _tiles = [];
    private Dictionary<long, GameTileViewModel> _tileById = [];
    private CancellationTokenSource? _reloadCts;
    private bool _suppressReload;
    private readonly HashSet<long> _updatedGames = [];
    private DispatcherTimer? _updateTimer;
    private int _updatesSinceFilterRefresh;

    /// <summary>Design-time and test constructor: no library behind it.</summary>
    public MainViewModel() : this(null) { }

    public MainViewModel(AppServices? services)
    {
        _services = services;
        MachineInfoHidden = services?.Db.GetSetting("ui.machineInfoHidden") == "1";
        SidebarPinned = services?.Db.GetSetting("ui.sidebarPinned") != "0";
        LoadSearchKinds();
        SideTab = services?.Db.GetSetting("ui.sideTab") == "machine" ? "machine" : "achievements";
        VersionText = services?.Updates?.CurrentVersion is { } v ? $"v{v}" : "dev build";
        if (services?.Updates is { } updates)
            updates.Ready += version => Dispatcher.UIThread.Post(() => UpdateVersion = version);

        Sections =
        [
            new("SHOW ALL INSTALLED GAMES", LibrarySection.All) { IsCaption = true, Title = "All Installed Games" },
            new("Favourites", LibrarySection.Favourites),
            new("Recently played", LibrarySection.RecentlyPlayed),
            new("Intelligent Game Lists", LibrarySection.GameLists),
            new("Find Modern Retro Games", LibrarySection.Remakes),
        ];
        if (services is not null)
            Remakes = new RemakesViewModel(services, LibraryChangedAsync);
        SortOptions =
        [
            new("A–Z", GameSort.Name),
            new("Year", GameSort.Year),
            new("Recently added", GameSort.RecentlyAdded),
            new("Most played", GameSort.MostPlayed),
        ];
        _collapsed = [.. (services?.Db.GetSetting(CollapsedKey) ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries)];
        RebuildNav();
        _suppressReload = true;
        SelectedSection = Sections[0];
        SelectedSort = SortOptions[0];
        SelectedGenre = Genres[0];
        SelectedDecade = Decades[0];
        SelectedPlayers = PlayerCounts[0];
        _suppressReload = false;

        if (services is not null)
        {
            _isListView = services.Db.GetSetting(ListViewKey) == "1";
            services.Metadata.GameUpdated += id => Dispatcher.UIThread.Post(() => QueueUpdate(id));
            services.Metadata.StatusChanged += text => Dispatcher.UIThread.Post(() => MetadataStatus = text);
            GameTileViewModel.Images = services.Images;
            GameTileViewModel.ArtworkWanted += services.Metadata.Prioritise;
        }
    }

    public ObservableCollection<SectionItem> Sections { get; }

    // ---------- Intelligent game lists ----------

    /// <summary>The lists the user has made, as tabs above the games.</summary>
    public ObservableCollection<GameListViewModel> GameLists { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedGameList))]
    public partial GameListViewModel? SelectedGameList { get; set; }

    public bool HasSelectedGameList => SelectedGameList is not null;

    public bool IsListsPage => SelectedSection?.Section == LibrarySection.GameLists;

    /// <summary>Modern Retro Games: the catalogue to search and install from, shown above the remakes installed.</summary>
    public RemakesViewModel? Remakes { get; }

    public bool IsRemakesPage => SelectedSection?.Section == LibrarySection.Remakes;

    /// <summary>The games and their controls show everywhere except on the page for finding remakes.</summary>
    public bool ShowGames => !IsRemakesPage;

    public bool ShowFilters => !IsLibraryEmpty && !IsRemakesPage;

    /// <summary>The installed remakes, as one row under their own sidebar heading. Null while there are none.</summary>
    private PlatformNavItem? _remakesItem;

    /// <summary>The shelves of things to read (magazines, books) that have something on them.</summary>
    private readonly List<PlatformNavItem> _reading = [];

    /// <summary>
    /// Pinned, the game list down the left stays in view. Unpinned, it slides away and a bar with the logo
    /// stands in its place; the pointer over the bar slides it out. It is the only pane that can be unpinned.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PinTip))]
    public partial bool SidebarPinned { get; set; } = true;

    public string PinTip => SidebarPinned ? "Unpin: let the game list slide away" : "Pin: keep the game list in view";

    partial void OnSidebarPinnedChanged(bool value) => PinsChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Raised when the game list is pinned or unpinned.</summary>
    public event EventHandler? PinsChanged;

    [RelayCommand]
    private void TogglePinSidebar()
    {
        SidebarPinned = !SidebarPinned;
        _services?.Db.SetSetting("ui.sidebarPinned", SidebarPinned ? "1" : "0");
    }

    public bool HasGameLists => GameLists.Count > 0;

    /// <summary>What the user types to describe a list.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MakeGameListCommand))]
    public partial string ListPrompt { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MakeGameListCommand))]
    [NotifyCanExecuteChangedFor(nameof(CheckGameListCommand))]
    public partial bool ListBusy { get; set; }

    [ObservableProperty]
    public partial string ListStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool ListStatusIsError { get; set; }

    /// <summary>The list being changed, when the prompt box is editing one rather than making a new one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MakeListText), nameof(IsEditingList))]
    public partial GameListViewModel? EditingList { get; set; }

    public bool IsEditingList => EditingList is not null;

    public string MakeListText => EditingList is null ? "Make list" : "Update list";

    private CancellationTokenSource? _listCts;

    private void LoadGameLists(long? select = null)
    {
        if (_services is null)
            return;
        var picked = _services.Db.GetSetting("ui.gameList");
        var wanted = select ?? SelectedGameList?.Id
            ?? (long.TryParse(picked, out var saved) ? saved : null);
        var ideas = select is null && (IsIdeas || picked == IdeasPicked);
        GameLists.Clear();
        foreach (var r in _services.Db.GetGameLists())
            GameLists.Add(new GameListViewModel(r));
        OnPropertyChanged(nameof(HasGameLists));
        _suppressListReload = true;
        SelectedGameList = ideas ? null : GameLists.FirstOrDefault(l => l.Id == wanted) ?? GameLists.FirstOrDefault();
        // With no list made yet, the page opens on Gaming Ideas.
        IsIdeas = ideas || SelectedGameList is null;
        IsBuildTab = !IsIdeas;
        if (int.TryParse(_services.Db.GetSetting(RetroMania.Core.Library.GamingIdeas.CountSetting), out var count)
            && (count == 0 || RetroMania.Core.Library.GamingIdeas.Counts.Contains(count)))
            IdeaCount = count;
        IdeaCountChoice = IdeaCount == 0 ? AllGames : IdeaCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _suppressListReload = false;
    }

    private bool _suppressListReload;

    partial void OnSelectedGameListChanged(GameListViewModel? value)
    {
        if (value is not null)
        {
            _services?.Db.SetSetting("ui.gameList", value.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            IsIdeas = false;
            IsBuildTab = true;
        }
        _ = CountUnratedAsync(value);
        if (!_suppressListReload && IsListsPage)
            _ = ReloadAsync();
    }

    /// <summary>For a list that asks for a rating: how many games it leaves out only because they have none.</summary>
    [ObservableProperty]
    public partial string ListUnratedLine { get; set; } = "";

    /// <summary>The names of those games, for the line's tooltip.</summary>
    [ObservableProperty]
    public partial string ListUnratedTip { get; set; } = "";

    private async Task CountUnratedAsync(GameListViewModel? list)
    {
        ListUnratedLine = "";
        ListUnratedTip = "";
        if (list is null || _services is not { } services || list.Rules.MinRating is not { } rating)
            return;
        IReadOnlyList<string> titles;
        try
        {
            titles = await Task.Run(() => services.Db.GetUnratedListTitles(list.Rules));
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            return;
        }
        if (SelectedGameList != list || titles.Count == 0)
            return;
        ListUnratedLine = titles.Count == 1
            ? $"1 more game fits but has no rating, so it is left out of this list (it asks for {rating}% or more)."
            : $"{titles.Count:N0} more games fit but have no rating, so they are left out of this list (it asks for {rating}% or more).";
        ListUnratedTip = "No rating: " + string.Join(", ", titles.Take(60)) + (titles.Count > 60 ? "…" : "")
            + "\nGive a game a rating with Edit and it joins the list.";
    }

    // ---------- Gaming Ideas ----------

    private const string IdeasPicked = "ideas";

    /// <summary>Gaming Ideas is showing in place of a list: games not played yet that fit how the user plays.</summary>
    [ObservableProperty]
    public partial bool IsIdeas { get; set; }

    /// <summary>In words, what the ideas go by: the genres and machines played most.</summary>
    [ObservableProperty]
    public partial string IdeasBasis { get; set; } = "";

    private const string AllGames = "All";

    /// <summary>The choices for the number of games: each count, then All.</summary>
    public IReadOnlyList<string> IdeaCountChoices { get; } =
        [.. RetroMania.Core.Library.GamingIdeas.Counts.Select(c => c.ToString(System.Globalization.CultureInfo.InvariantCulture)), AllGames];

    /// <summary>The choice picked in the Number of games box.</summary>
    [ObservableProperty]
    public partial string IdeaCountChoice { get; set; } =
        RetroMania.Core.Library.GamingIdeas.DefaultCount.ToString(System.Globalization.CultureInfo.InvariantCulture);

    partial void OnIdeaCountChoiceChanged(string value)
    {
        if (value == AllGames)
            IdeaCount = 0;
        else if (int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count))
            IdeaCount = count;
    }

    /// <summary>
    /// How many games Gaming Ideas suggests and a saved list shows; 0 is All, which shows every game in a
    /// list and as many ideas as Gaming Ideas ever gives.
    /// </summary>
    [ObservableProperty]
    public partial int IdeaCount { get; set; } = RetroMania.Core.Library.GamingIdeas.DefaultCount;

    partial void OnIdeaCountChanged(int value)
    {
        if (_services is null || _suppressListReload)
            return;
        _services.Db.SetSetting(RetroMania.Core.Library.GamingIdeas.CountSetting, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (IsListsPage)
            _ = ReloadAsync();
    }

    /// <summary>
    /// Which of the two choices on Intelligent Game Lists is open: Build a List (true) or Gaming Ideas. With no
    /// list made yet, Build a List can be open while the games shown are still the ideas.
    /// </summary>
    [ObservableProperty]
    public partial bool IsBuildTab { get; set; }

    private long? _lastList;

    /// <summary>Opens Build a List, showing the list last looked at, or the first one.</summary>
    [RelayCommand]
    private void ShowBuild()
    {
        IsBuildTab = true;
        if (SelectedGameList is null && GameLists.Count > 0)
            SelectedGameList = GameLists.FirstOrDefault(l => l.Id == _lastList) ?? GameLists[0];
    }

    /// <summary>Shows Gaming Ideas in place of the picked list.</summary>
    [RelayCommand]
    private void ShowIdeas()
    {
        IsBuildTab = false;
        if (_services is null || IsIdeas)
            return;
        _lastList = SelectedGameList?.Id;
        _suppressListReload = true;
        SelectedGameList = null;
        _suppressListReload = false;
        IsIdeas = true;
        _services.Db.SetSetting("ui.gameList", IdeasPicked);
        _ = ReloadAsync();
    }

    /// <summary>
    /// The describe-a-list panel sits above the game info: set by the window when the layout has the game info
    /// pane along the top. Otherwise the panel stays with the games.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowListsAboveInfo))]
    [NotifyPropertyChangedFor(nameof(ShowListsWithGames))]
    public partial bool ListsAboveInfo { get; set; }

    public bool ShowListsAboveInfo => IsListsPage && ListsAboveInfo;

    public bool ShowListsWithGames => IsListsPage && !ListsAboveInfo;

    private bool CanMakeGameList() => !ListBusy && !string.IsNullOrWhiteSpace(ListPrompt);

    /// <summary>
    /// After a list is made, the AI looks over its games and takes out the ones that don't belong. On unless turned
    /// off: it asks the AI once for every 40 games, which costs a little with a paid AI.
    /// </summary>
    public bool CheckNewLists
    {
        get => _services?.Db.GetSetting("lists.check") != "0";
        set
        {
            _services?.Db.SetSetting("lists.check", value ? "1" : "0");
            OnPropertyChanged();
        }
    }

    private bool CanCheckGameList() => !ListBusy && SelectedGameList is not null;

    /// <summary>Has the AI look over the picked list's games that it hasn't looked at yet.</summary>
    [RelayCommand(CanExecute = nameof(CanCheckGameList))]
    private async Task CheckGameList()
    {
        if (_services is null || SelectedGameList is not { } list)
            return;
        ListBusy = true;
        ListStatusIsError = false;
        _listCts?.Cancel();
        var cts = _listCts = new CancellationTokenSource();
        try
        {
            Mania.Common.Ai.AiUsage.Begin(Mania.Common.Ai.AiUsage.Lists);
            await CheckListAsync(list.Id, list.Name, list.Prompt, list.Rules, cts.Token);
            LoadGameLists(list.Id);
            await ReloadAsync();
        }
        catch (OperationCanceledException)
        {
            ListStatus = "";
        }
        finally
        {
            ListBusy = false;
        }
    }

    /// <summary>Puts back the games the AI's check took out of the picked list, and forgets what it looked at.</summary>
    [RelayCommand]
    private async Task UndoListCheck()
    {
        if (_services is null || SelectedGameList is not { } list || ListBusy)
            return;
        _services.Db.UpdateGameList(list.Id, list.Name, list.Prompt, (list.Rules with { Dropped = [], Checked = [] }).ToJson());
        ListStatus = "";
        LoadGameLists(list.Id);
        await ReloadAsync();
    }

    /// <summary>Runs the AI's check and saves what it found. A failure leaves the list as it was and says why.</summary>
    private async Task CheckListAsync(long id, string name, string prompt, RetroMania.Core.Lists.GameListRules rules, CancellationToken ct)
    {
        var services = _services!;
        var ai = services.AiJson();
        ListStatus = $"{ai.Name} is checking the games…";
        var progress = new Progress<(int Done, int Total)>(p => ListStatus = $"{ai.Name} is checking the games: {p.Done:N0} of {p.Total:N0}…");
        try
        {
            var result = await Task.Run(() => RetroMania.Core.Lists.ListReview.RunAsync(ai, services.Db, prompt, rules, progress, ct), ct);
            if (result.Looked > 0)
                services.Db.UpdateGameList(id, name, prompt, result.Rules.ToJson());
            ListStatus = result.Problem is { } problem ? $"The check didn't finish: {problem}"
                : result.Looked == 0 ? "Every game in this list has already been checked."
                : "";
            ListStatusIsError = ListStatus.Length > 0;
        }
        catch (Mania.Common.Ai.AiChatException e)
        {
            ListStatus = $"The list is made, but its games couldn't be checked: {e.Message}";
            ListStatusIsError = true;
        }
    }

    /// <summary>Asks the AI to turn the prompt into rules, saves the list and shows its games.</summary>
    [RelayCommand(CanExecute = nameof(CanMakeGameList))]
    private async Task MakeGameList()
    {
        if (_services is null)
            return;
        var prompt = ListPrompt.Trim();
        var editing = EditingList;
        ListBusy = true;
        ListStatusIsError = false;
        _listCts?.Cancel();
        var cts = _listCts = new CancellationTokenSource();
        try
        {
            var writer = _services.ListWriter();
            Mania.Common.Ai.AiUsage.Begin(Mania.Common.Ai.AiUsage.Lists);
            ListStatus = $"Asking {writer.Name} to make the list…";
            var services = _services;
            var rules = await Task.Run(() => writer.WriteAsync(prompt, services.ListContext(), cts.Token), cts.Token);
            var name = rules.Name.Length > 0 ? rules.Name : prompt.Length > 40 ? prompt[..40] + "…" : prompt;
            long id;
            if (editing is not null)
            {
                _services.Db.UpdateGameList(editing.Id, name, prompt, rules.ToJson());
                id = editing.Id;
            }
            else
            {
                id = _services.Db.AddGameList(name, prompt, rules.ToJson());
            }
            ListPrompt = "";
            EditingList = null;
            ListStatus = "";
            // The list is shown as the rules found it, and again once the AI has looked over its games.
            LoadGameLists(id);
            await ReloadAsync();
            if (CheckNewLists)
            {
                await CheckListAsync(id, name, prompt, rules, cts.Token);
                LoadGameLists(id);
                await ReloadAsync();
            }
        }
        catch (OperationCanceledException)
        {
            ListStatus = "";
        }
        catch (ListWriterException e)
        {
            ListStatus = e.Message;
            ListStatusIsError = true;
        }
        finally
        {
            ListBusy = false;
        }
    }

    /// <summary>Puts a list's prompt back in the box so it can be reworded and made again.</summary>
    [RelayCommand]
    private void EditGameList(GameListViewModel? list)
    {
        list ??= SelectedGameList;
        if (list is null)
            return;
        EditingList = list;
        ListPrompt = list.Prompt;
        ListStatus = "";
    }

    [RelayCommand]
    private void CancelEditGameList()
    {
        _listCts?.Cancel();
        EditingList = null;
        ListPrompt = "";
        ListStatus = "";
    }

    [RelayCommand]
    private async Task DeleteGameList(GameListViewModel? list)
    {
        list ??= SelectedGameList;
        if (_services is null || list is null)
            return;
        _services.Db.DeleteGameList(list.Id);
        if (EditingList?.Id == list.Id)
            CancelEditGameList();
        SelectedGameList = null;
        LoadGameLists();
        await ReloadAsync();
    }

    // ---------- The sidebar list ----------

    private const string CollapsedKey = "ui.sidebarCollapsed";
    private readonly HashSet<string> _collapsed;
    private readonly Dictionary<string, NavHeading> _headings = [];
    private bool _syncingNav;
    private readonly NavRule _rule = new();

    /// <summary>
    /// Everything in the sidebar as one list: favourites and recently played, then the Platforms heading with All
    /// and each maker's machines, then the Stores heading with the stores. Folded groups leave their rows out.
    /// </summary>
    public ObservableCollection<NavRow> Nav { get; } = [];

    /// <summary>The row picked in the sidebar; kept in step with the section, platform and store picked.</summary>
    [ObservableProperty]
    public partial NavRow? SelectedNav { get; set; }

    /// <summary>
    /// What the right-click menu of a sidebar row offers: only what fits the row. A machine, a maker, a store
    /// or a whole category can have its games looked up again; a row with its own page can be opened on the games
    /// missing something; stores can be read again; extras, favourites and lists have nothing to offer.
    /// </summary>
    public IReadOnlyList<GroupAction> GroupActions(NavRow? row)
    {
        var actions = new List<GroupAction>();
        if (_services is null || row is null)
            return actions;
        if (row is SectionItem { Section: LibrarySection.Remakes })
        {
            if (Remakes is { } remakes)
                actions.Add(new("Refresh the catalogue", () =>
                {
                    SelectedNav = row;
                    return remakes.RefreshCommand.ExecuteAsync(null);
                }));
            return actions;
        }

        // The machines and stores the row stands for, and what to call them.
        IReadOnlyList<PlatformNavItem> items;
        string what;
        switch (row)
        {
            case SectionItem { Section: LibrarySection.All }:
                (items, what) = (Platforms.Concat(Stores).ToList(), "your whole library");
                break;
            case NavHeading { Key: "cat:platforms" }:
                (items, what) = (Platforms.ToList(), "every platform");
                break;
            case NavHeading { Key: "cat:stores" }:
                (items, what) = (Stores.ToList(), "every store");
                break;
            case NavHeading { IsMaker: true } storeHeading when storeHeading.Key.StartsWith("store:", StringComparison.Ordinal):
                (items, what) = (Stores.Where(p => "store:" + p.Info.Id == storeHeading.Key).ToList(), storeHeading.Name);
                break;
            case PlatformNavItem page when _storePages.Contains(page):
                (items, what) = ([page], page.Title);
                break;
            case NavHeading { IsMaker: true } maker:
                (items, what) = (Platforms.Where(p => p.Info.Maker == maker.Name).ToList(), maker.Name);
                break;
            case PlatformNavItem item when Platforms.Contains(item) || Stores.Contains(item):
                (items, what) = ([item], item.Name);
                break;
            default:
                return actions;
        }
        if (items.Count == 0)
            return actions;
        var ids = items.Select(p => p.Info.Id).ToList();
        var total = items.Sum(p => p.Count);

        actions.Add(new("Lookup Missing Media and Game Info", () => RequeueGroupAsync(ids, what, missingOnly: true)));
        actions.Add(new("Lookup Media and Game Info for all games", () => RequeueGroupAsync(ids, what, missingOnly: false),
            total > 25
                ? $"This looks up all {total:N0} games in {what} again, which can take a long time. Details and media you edited by hand are kept."
                : null));

        // Rows with a page of their own can open it on the games that need attention.
        if (row is not NavHeading)
        {
            actions.Add(new("Show games missing media", () => ShowGroupFiltered(row, media: true)));
            actions.Add(new("Show games missing info", () => ShowGroupFiltered(row, media: false)));
        }
        // Duplicates are a matter for machines with ROM sets: All, a maker or one machine.
        var dupeIds = ids.Where(RetroMania.Core.Library.Duplicates.Applies).ToList();
        if (dupeIds.Count > 0 && row is not NavHeading { IsCategory: true })
            actions.Add(new("Remove duplicates…", () => RemoveGroupDuplicatesAsync(dupeIds, what)));
        var isStore = (row is PlatformNavItem storeItem && _storePages.Contains(storeItem))
            || row is NavHeading { IsMaker: true } aStore && aStore.Key.StartsWith("store:", StringComparison.Ordinal);
        if (row is PlatformNavItem && !isStore && row != _remakesItem)
            actions.Add(new("Import ROMs…", () =>
            {
                ImportRoms();
                return Task.CompletedTask;
            }));
        if (isStore || row is NavHeading { Key: "cat:stores" })
            actions.Add(new(isStore ? "Read the stores again for new and removed games" : "Read every store again for new and removed games", SyncStoresAsync));
        return actions;
    }

    private async Task RequeueGroupAsync(IReadOnlyList<string> platformIds, string what, bool missingOnly)
    {
        if (_services is not { } services)
            return;
        var queued = await Task.Run(() => services.Db.RequeueGames(platformIds, missingOnly));
        services.Metadata.Wake();
        StatusText = queued == 0
            ? (missingOnly ? $"No games in {what} are missing media or info." : $"Every game in {what} is already waiting to be looked up.")
            : $"Looking up {queued:N0} {(queued == 1 ? "game" : "games")} in {what}…";
        // The games on screen show as waiting, and pick up what is found.
        if (queued > 0)
            await LibraryChangedAsync();
    }

    /// <summary>Asks a yes or no question: title, heading, body and the word on the yes button. Set by the window.</summary>
    public Func<string, string, string, string, Task<bool>>? Ask { get; set; }

    /// <summary>Asks which source's copy of a game to keep, given how many more games share its sources. Null stops asking. Set by the window.</summary>
    public Func<RetroMania.Core.Library.SourceConflict, int, Task<SourceAnswer?>>? AskSource { get; set; }

    /// <summary>
    /// Removes duplicates in these machines the way Settings does, with the choices saved there: says what was
    /// found and asks before removing, then asks which copy to keep for games that came from two sources.
    /// </summary>
    private async Task RemoveGroupDuplicatesAsync(IReadOnlyList<string> platformIds, string what)
    {
        if (_services is not { } services || Ask is not { } ask)
            return;
        var options = services.DuplicateOptions;
        StatusText = $"Looking for duplicates in {what}…";
        var split = await Task.Run(() => platformIds.SelectMany(p => RetroMania.Core.Library.Duplicates.FindSplitDisks(services.Db, p)).ToList());
        var found = await Task.Run(() => platformIds.SelectMany(p => RetroMania.Core.Library.Duplicates.Find(services.Db, options, p)).ToList());
        var conflicts = await Task.Run(() => platformIds.SelectMany(p => RetroMania.Core.Library.Duplicates.FindAcrossSources(services.Db, p)).ToList());
        var copies = found.Sum(g => g.Remove.Count);
        if (copies == 0 && conflicts.Count == 0 && split.Count == 0)
        {
            StatusText = $"No duplicates found in {what}.";
            return;
        }

        var removed = 0;
        // Games with an entry for each disk are joined into one: nothing is lost, so it is asked plainly.
        if (split.Count > 0)
        {
            var examples = string.Join("; ", split.Take(5).Select(g => g.Title)) + (split.Count > 5 ? "…" : "");
            if (await ask("Remove duplicates", $"Join {split.Count:N0} {(split.Count == 1 ? "game that is" : "games that are")} listed once for each disk?",
                    $"{examples}. Each becomes one entry with all its disks. No files are removed.", "Join them"))
            {
                removed += await Task.Run(() => RetroMania.Core.Library.Duplicates.JoinSplitDisks(services.Db, split));
                // Joined games are no longer taken for copies of each other.
                found = await Task.Run(() => platformIds.SelectMany(p => RetroMania.Core.Library.Duplicates.Find(services.Db, options, p)).ToList());
                copies = found.Sum(g => g.Remove.Count);
            }
        }
        if (copies > 0)
        {
            var examples = string.Join("; ", found.Take(5).Select(g => $"{g.Title} ({g.Remove.Count + 1} copies)")) + (found.Count > 5 ? "…" : "");
            var regions = options.KeepRegions ? "One copy of each region is kept." : $"One copy of each game is kept, {options.PreferredRegion} where there is one.";
            if (await ask("Remove duplicates", $"Remove {copies:N0} {(copies == 1 ? "duplicate" : "duplicates")} from {what}?",
                    $"Found {copies:N0} extra {(copies == 1 ? "copy" : "copies")} of {found.Count:N0} {(found.Count == 1 ? "game" : "games")}: {examples}. "
                    + $"The best copy of each stays, and so do favourites and games you have played. {regions} "
                    + "The files stay on your drive, and the games can be brought back from Settings.",
                    "Remove them"))
                removed += await Task.Run(() => RetroMania.Core.Library.Duplicates.Remove(services.Db, found));
        }

        // Games from two sources (C64 Dreams and C64 Forever, say): which copy stays is asked.
        if (conflicts.Count > 0 && AskSource is { } askSource)
        {
            var remembered = new Dictionary<string, string?>();
            for (var i = 0; i < conflicts.Count; i++)
            {
                var conflict = conflicts[i];
                if (!remembered.TryGetValue(conflict.SourcesKey, out var keep))
                {
                    var others = conflicts.Skip(i + 1).Count(c => c.SourcesKey == conflict.SourcesKey);
                    if (await askSource(conflict, others) is not { } answer)
                        break;
                    keep = answer.KeepSource;
                    if (answer.ForTheRest)
                        remembered[conflict.SourcesKey] = keep;
                }
                if (keep is not null)
                    removed += await Task.Run(() => RetroMania.Core.Library.Duplicates.KeepSource(services.Db, conflict, keep));
            }
        }

        if (removed > 0)
            await LibraryChangedAsync();
        StatusText = removed == 0
            ? $"No duplicates were removed from {what}."
            : $"Removed {removed:N0} {(removed == 1 ? "duplicate" : "duplicates")} from {what}. The files are still on your drive.";
    }

    private Task ShowGroupFiltered(NavRow row, bool media)
    {
        SelectedNav = row;
        ClearFilters();
        if (media)
            MissingMediaOnly = true;
        else
            MissingInfoOnly = true;
        return Task.CompletedTask;
    }

    private NavHeading Heading(string key, string name, bool isCategory)
    {
        if (!_headings.TryGetValue(key, out var h))
        {
            h = new NavHeading(key, name, isCategory)
            {
                IsExpanded = !_collapsed.Contains(key),
                Indent = isCategory ? new Avalonia.Thickness(0, 14, 0, 0) : new Avalonia.Thickness(6, 0, 0, 0),
            };
            _headings[key] = h;
        }
        return h;
    }

    /// <summary>Works out the rows the sidebar should show and brings the list in step without rebuilding it.</summary>
    private void RebuildNav()
    {
        var rows = new List<NavRow>();
        foreach (var s in Sections.Skip(1))
            rows.Add(s);

        // Everything that can be played now: every machine's games, the extras, and the store games on this PC.
        Sections[0].CountText = Platforms.Concat(_reading).Concat(_storePages.Where(p => p.InstalledOnly == true)).Sum(p => p.Count)
            .ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
        // The line that sets the lists of games apart comes first, so this row belongs with them.
        rows.Add(_rule);
        rows.Add(Sections[0]);

        if (Platforms.Count > 0)
        {
            var platforms = Heading("cat:platforms", "PLATFORMS", true);
            platforms.NoRule = true;
            platforms.Indent = default;
            rows.Add(platforms);
            if (platforms.IsExpanded)
            {
                // Makers in the order their first machine comes in the catalogue.
                foreach (var group in Platforms.GroupBy(p => p.Info.Maker))
                {
                    // Arcade machines come from many makers, so Arcade sits on its own.
                    if (group.Key == "Various")
                    {
                        foreach (var p in group)
                        {
                            p.Indent = new Avalonia.Thickness(6, 0, 0, 0);
                            rows.Add(p);
                        }
                        continue;
                    }
                    var maker = Heading("maker:" + group.Key, group.Key, false);
                    maker.CountText = group.Sum(p => p.Count).ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
                    rows.Add(maker);
                    if (!maker.IsExpanded)
                        continue;
                    foreach (var p in group)
                    {
                        p.Indent = new Avalonia.Thickness(20, 0, 0, 0);
                        rows.Add(p);
                    }
                }
            }
        }

        if (_reading.Count > 0)
        {
            var reading = Heading("cat:reading", "EXTRAS", true);
            rows.Add(reading);
            if (reading.IsExpanded)
                foreach (var r in _reading)
                {
                    r.Indent = new Avalonia.Thickness(6, 0, 0, 0);
                    rows.Add(r);
                }
        }

        if (Stores.Count > 0)
        {
            var stores = Heading("cat:stores", "STORES", true);
            rows.Add(stores);
            if (stores.IsExpanded)
                // Each store folds like a maker, over its two pages: the games on this PC and the ones still to install.
                foreach (var s in Stores)
                {
                    var store = Heading("store:" + s.Info.Id, s.Info.Name, false);
                    store.Icon ??= s.Icon;
                    rows.Add(store);
                    if (!store.IsExpanded)
                        continue;
                    foreach (var page in _storePages.Where(p => p.Info.Id == s.Info.Id))
                    {
                        page.Indent = new Avalonia.Thickness(20, 0, 0, 0);
                        rows.Add(page);
                    }
                }
        }

        _syncingNav = true;
        try
        {
            // The highlighted row may be about to go (a machine's row is made anew when the library is read
            // again). Let go of it first, or the list moves its highlight to a neighbour and opens that page.
            SelectedNav = null;
            // Remove what has gone, then put each row in place, so the list keeps its scroll position.
            var wanted = rows.ToHashSet();
            for (var i = Nav.Count - 1; i >= 0; i--)
                if (!wanted.Contains(Nav[i]))
                    Nav.RemoveAt(i);
            for (var i = 0; i < rows.Count; i++)
            {
                if (i < Nav.Count && ReferenceEquals(Nav[i], rows[i]))
                    continue;
                var at = Nav.IndexOf(rows[i]);
                if (at >= 0)
                    Nav.Move(at, i);
                else
                    Nav.Insert(i, rows[i]);
            }
        }
        finally
        {
            _syncingNav = false;
        }
        SyncNavSelection();
    }

    /// <summary>Highlights the row for what is picked, when that row is showing.</summary>
    private void SyncNavSelection()
    {
        // A machine with a theme of its own wears it while its page is open.
        _services?.ApplyThemeFor(ActivePlatform?.Info.Id);
        NavRow? active = (NavRow?)SelectedSection ?? SelectedPlatform ?? SelectedStore;
        var row = active is not null && Nav.Contains(active) ? active : null;
        if (ReferenceEquals(SelectedNav, row))
            return;
        _syncingNav = true;
        SelectedNav = row;
        _syncingNav = false;
    }

    partial void OnSelectedNavChanged(NavRow? oldValue, NavRow? newValue)
    {
        if (_syncingNav || newValue is null)
            return;
        if (newValue.IsHeading)
        {
            // Reached with the arrow keys: step over the heading to the next row in the same direction.
            var from = oldValue is null ? -1 : Nav.IndexOf(oldValue);
            var at = Nav.IndexOf(newValue);
            var step = at >= from ? 1 : -1;
            var next = at + step;
            while (next >= 0 && next < Nav.Count && Nav[next].IsHeading)
                next += step;
            var target = next >= 0 && next < Nav.Count ? Nav[next] : oldValue;
            Dispatcher.UIThread.Post(() =>
            {
                if (target is not null)
                    SelectedNav = target;
                else
                    SyncNavSelection();
            });
            return;
        }
        switch (newValue)
        {
            case SectionItem s:
                SelectedSection = s;
                break;
            case PlatformNavItem { Info.IsStore: true } store:
                SelectedStore = store;
                break;
            case PlatformNavItem { Info.IsReading: true } shelf:
                SelectedStore = shelf;
                break;
            case PlatformNavItem platform:
                SelectedPlatform = platform;
                break;
        }
    }

    /// <summary>Folds a group in the sidebar away, or opens it again, and remembers that.</summary>
    [RelayCommand]
    private void ToggleGroup(NavHeading? heading)
    {
        if (heading is null)
            return;
        heading.IsExpanded = !heading.IsExpanded;
        if (heading.IsExpanded)
            _collapsed.Remove(heading.Key);
        else
            _collapsed.Add(heading.Key);
        _services?.Db.SetSetting(CollapsedKey, string.Join('|', _collapsed));
        RebuildNav();
    }
    public ObservableCollection<PlatformNavItem> Platforms { get; } = [];
    public ObservableCollection<SortItem> SortOptions { get; }
    public ObservableCollection<GameRowViewModel> Rows { get; } = [];
    public ObservableCollection<FilterOption> Genres { get; } = [new("All genres", null)];
    public ObservableCollection<FilterOption> Decades { get; } = [new("Any decade", null)];
    public ObservableCollection<FilterOption> PlayerCounts { get; } = [new("Any players", null)];
    public string VersionText { get; }

    /// <summary>Raised when the import wizard or settings should open; the view owns the windows.</summary>
    public event EventHandler<ImportKind>? ImportRequested;
    public event EventHandler? SettingsRequested;

    /// <summary>Raised to switch to the full-screen controller view.</summary>
    public event EventHandler? BigScreenRequested;

    /// <summary>Asks the view to show a game's own settings.</summary>
    public event EventHandler<GameSettingsViewModel>? GameSettingsRequested;

    /// <summary>The edit window for the game on the card is wanted.</summary>
    public event EventHandler<GameEditViewModel>? GameEditRequested;

    /// <summary>Raised before a game starts and after it closes, so the view can hide and restore the window.</summary>
    public event EventHandler? GameStarting;
    public event EventHandler? GameEnded;

    [ObservableProperty]
    public partial SectionItem? SelectedSection { get; set; }

    [ObservableProperty]
    public partial PlatformNavItem? SelectedPlatform { get; set; }

    /// <summary>The store picked under Stores in the sidebar. Only one of section, platform and store is picked at a time.</summary>
    [ObservableProperty]
    public partial PlatformNavItem? SelectedStore { get; set; }

    /// <summary>The machine or store whose games are showing, if one is picked.</summary>
    private PlatformNavItem? ActivePlatform => SelectedStore ?? SelectedPlatform;

    /// <summary>PC game stores with games in the library.</summary>
    public ObservableCollection<PlatformNavItem> Stores { get; } = [];

    /// <summary>The rows under each store in the sidebar: Installed, then Available.</summary>
    private readonly List<PlatformNavItem> _storePages = [];

    /// <summary>
    /// Whether the open page wants only installed games (true), only games still to install (false) or does not mind (null).
    /// A store's page says which; the page of all games leaves out store games that are not on this PC.
    /// </summary>
    private bool? InstalledWanted() =>
        ActivePlatform is { } page ? page.InstalledOnly
        : SelectedSection?.Section == LibrarySection.All ? true
        : null;

    [ObservableProperty]
    public partial bool HasStores { get; set; }

    [ObservableProperty]
    public partial SortItem? SelectedSort { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching))]
    public partial string SearchText { get; set; } = string.Empty;

    /// <summary>True while search results are on screen, so the sidebar shows no row as the page being viewed.</summary>
    public bool IsSearching => !string.IsNullOrWhiteSpace(SearchText);

    [ObservableProperty]
    public partial string PageTitle { get; set; } = "Home";

    [ObservableProperty]
    public partial string CountText { get; set; } = "";

    [ObservableProperty]
    public partial GameDetailViewModel? Detail { get; set; }

    partial void OnDetailChanged(GameDetailViewModel? oldValue, GameDetailViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.Leave();
            oldValue.PropertyChanged -= DetailPropertyChanged;
        }
        if (newValue is not null)
            newValue.PropertyChanged += DetailPropertyChanged;
        SidePanelChanged();
    }

    private void DetailPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(GameDetailViewModel.Achievements) or nameof(GameDetailViewModel.AchievementsError))
            SidePanelChanged();
    }

    // ---------- The right-hand column: the game's achievements, or the machine ----------

    /// <summary>"achievements" or "machine": the tab the user last picked when both are there.</summary>
    [ObservableProperty]
    public partial string SideTab { get; set; } = "achievements";

    partial void OnSideTabChanged(string value)
    {
        _services?.Db.SetSetting("ui.sideTab", value);
        SidePanelChanged();
    }

    public bool HasAchievements => Detail is { Achievements: not null } or { AchievementsError: not null };

    public bool ShowAchievementsTab => HasAchievements && (SideTab == "achievements" || !ShowMachine);

    public bool ShowMachineTab => ShowMachine && !ShowAchievementsTab;

    public bool ShowSidePanel => ShowAchievementsTab || ShowMachineTab;

    public bool ShowSideTabs => HasAchievements && ShowMachine;

    [RelayCommand]
    private void ShowSide(string tab) => SideTab = tab;

    private void SidePanelChanged()
    {
        OnPropertyChanged(nameof(HasAchievements));
        OnPropertyChanged(nameof(ShowAchievementsTab));
        OnPropertyChanged(nameof(ShowMachineTab));
        OnPropertyChanged(nameof(ShowSidePanel));
        OnPropertyChanged(nameof(ShowSideTabs));
    }

    partial void OnMachineChanged(MachineViewModel? value) => SidePanelChanged();

    partial void OnMachineInfoHiddenChanged(bool value) => SidePanelChanged();

    /// <summary>The console or computer picked in the sidebar, shown above its games.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMachine))]
    public partial MachineViewModel? Machine { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMachine), nameof(MachineToggleText))]
    public partial bool MachineInfoHidden { get; set; }

    public string MachineToggleText => MachineInfoHidden ? "Show machine info" : "Hide machine info";

    public bool ShowMachine => Machine is not null && !MachineInfoHidden;

    [RelayCommand]
    private void ToggleMachineInfo()
    {
        MachineInfoHidden = !MachineInfoHidden;
        _services?.Db.SetSetting("ui.machineInfoHidden", MachineInfoHidden ? "1" : "0");
    }

    [RelayCommand]
    private void OpenMachineArticle()
    {
        if (Machine?.ArticleUrl is { } url)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
    }

    private string? _machineId;

    /// <summary>
    /// On a page with no machine picked (all installed games, favourites, a game list, a search) the machine box
    /// follows the game that is: it shows the machine (or store) the highlighted game belongs to.
    /// </summary>
    private void ShowMachineOf(GameTileViewModel? tile)
    {
        if (ActivePlatform is not null)
            return;
        var id = tile?.Game.PlatformId;
        var item = id is null ? null
            : id == RetroMania.Core.Remakes.RemakeLibrary.PlatformId ? _remakesItem
            : Platforms.Concat(Stores).Concat(_reading).FirstOrDefault(p => p.Info.Id == id);
        if (item is null ? Machine is not null : item.Info.Id != _machineId || Machine is null)
            _ = ShowMachineAsync(item);
    }

    private async Task ShowMachineAsync(PlatformNavItem? item)
    {
        if (item is null || _services is null || Machines.For(item.Info.Id) is not { } facts)
        {
            _machineId = null;
            Machine = null;
            return;
        }
        var machine = new MachineViewModel(item.Info, facts, item.Count);
        _machineId = item.Info.Id;
        Machine = machine;
        var id = item.Info.Id;
        var machines = _services.Machines;
        await machines.EnsureAsync(id);
        var picture = await MachineViewModel.LoadPictureAsync(machines.ImagePath(id), 520);
        if (Machine == machine)
            machine.Show(machines.Details(id), picture);
        if (item.Icon is null)
            item.Icon = await MachineViewModel.LoadPictureAsync(machines.ImagePath(id), 64);
    }

    /// <summary>Fills in the sidebar pictures, downloading any that are missing one at a time.</summary>
    private async Task LoadPlatformIconsAsync()
    {
        if (_services is null)
            return;
        foreach (var maker in Platforms.Select(p => p.Info.Maker).Distinct().ToList())
        {
            if (!_headings.TryGetValue("maker:" + maker, out var heading) || heading.Icon is not null)
                continue;
            if (await _services.Machines.EnsureLogoAsync(maker))
                heading.Icon = await MachineViewModel.LoadPictureAsync(_services.Machines.LogoPath(maker), 160);
        }
        foreach (var item in Platforms.Concat(Stores).Concat(_reading).ToList())
        {
            if (item.Icon is not null || Machines.For(item.Info.Id) is null)
                continue;
            if (await _services.Machines.EnsureAsync(item.Info.Id))
                item.Icon = await MachineViewModel.LoadPictureAsync(_services.Machines.ImagePath(item.Info.Id), 64);
        }
        foreach (var store in Stores)
            if (store.Icon is not null && _headings.TryGetValue("store:" + store.Info.Id, out var heading))
                heading.Icon ??= store.Icon;
    }

    [ObservableProperty]
    public partial bool IsLibraryEmpty { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>
    /// An intelligent list or Gaming Ideas is being worked out: the games on show belong to the page before, so
    /// they are faded and can't be clicked until the new ones arrive.
    /// </summary>
    [ObservableProperty]
    public partial bool IsFindingGames { get; set; }

    [ObservableProperty]
    public partial bool IsPlaying { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "Ready";

    [ObservableProperty]
    public partial string? UpdateVersion { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMetadataStatus))]
    public partial string MetadataStatus { get; set; } = "";

    public bool HasMetadataStatus => MetadataStatus.Length > 0;

    /// <summary>The lines of the small window that opens from the artwork status: what is under way and what is left.</summary>
    [ObservableProperty]
    public partial BackgroundWork? Work { get; set; }

    /// <summary>Reads the state of the background work again, for the window that shows it.</summary>
    public async Task RefreshWorkAsync()
    {
        if (_services is not { } services)
            return;
        var status = MetadataStatus;
        Work = await Task.Run(() => BackgroundWork.Read(services, status));
    }

    [ObservableProperty]
    public partial FilterOption? SelectedGenre { get; set; }

    [ObservableProperty]
    public partial FilterOption? SelectedDecade { get; set; }

    [ObservableProperty]
    public partial FilterOption? SelectedPlayers { get; set; }

    public bool HasActiveFilter =>
        ModernOnly || MissingInfoOnly || MissingMediaOnly || SelectedGenre?.CategoryId is not null || SelectedDecade?.CategoryId is not null || SelectedPlayers?.CategoryId is not null
        || (ShowChipsetFilter && SelectedChipset != ChipsetOptions[0]) || (ShowChdFilter && NeedsChdOnly);

    /// <summary>Only modern retro games: new games for old machines, and remakes for Windows.</summary>
    [ObservableProperty]
    public partial bool ModernOnly { get; set; }

    partial void OnModernOnlyChanged(bool value)
    {
        if (!_suppressReload)
            FilterChanged();
    }

    /// <summary>Only games with no description: the ones to look up again or edit.</summary>
    [ObservableProperty]
    public partial bool MissingInfoOnly { get; set; }

    /// <summary>Only games with no picture or video at all. With <see cref="MissingInfoOnly"/> too: games missing both.</summary>
    [ObservableProperty]
    public partial bool MissingMediaOnly { get; set; }

    partial void OnMissingMediaOnlyChanged(bool value)
    {
        if (!_suppressReload)
            FilterChanged();
    }

    partial void OnMissingInfoOnlyChanged(bool value)
    {
        if (!_suppressReload)
            FilterChanged();
    }

    // On the Amiga's page: every game, the ones for the original machines, or the ones that need an A1200 or better.
    public IReadOnlyList<string> ChipsetOptions { get; } = ["Any chipset", "OCS/ECS", "AGA"];

    [ObservableProperty]
    public partial string SelectedChipset { get; set; } = "Any chipset";

    // A search looks across every machine, so the filters that belong to one machine are put away while it shows.
    public bool ShowChipsetFilter => string.IsNullOrWhiteSpace(SearchText) && ActivePlatform is { Info.Id: "amiga" };

    /// <summary>On the Arcade page: only games that load a CHD.</summary>
    [ObservableProperty]
    public partial bool NeedsChdOnly { get; set; }

    public bool ShowChdFilter => string.IsNullOrWhiteSpace(SearchText) && ActivePlatform is { Info.Id: RetroMania.Core.Mame.MameLibrary.PlatformId };

    partial void OnNeedsChdOnlyChanged(bool value)
    {
        if (!_suppressReload)
            FilterChanged();
    }

    partial void OnSelectedChipsetChanged(string value)
    {
        if (value is null)
            SelectedChipset = ChipsetOptions[0];
        else if (!_suppressReload)
            FilterChanged();
    }

    partial void OnSelectedGenreChanged(FilterOption? value) => FilterChanged();

    partial void OnSelectedDecadeChanged(FilterOption? value) => FilterChanged();

    partial void OnSelectedPlayersChanged(FilterOption? value) => FilterChanged();

    private void FilterChanged()
    {
        OnPropertyChanged(nameof(HasActiveFilter));
        _ = ReloadAsync();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        _suppressReload = true;
        SelectedGenre = Genres[0];
        SelectedDecade = Decades[0];
        SelectedPlayers = PlayerCounts[0];
        SelectedChipset = ChipsetOptions[0];
        ModernOnly = false;
        MissingInfoOnly = false;
        MissingMediaOnly = false;
        NeedsChdOnly = false;
        _suppressReload = false;
        OnPropertyChanged(nameof(HasActiveFilter));
        _ = ReloadAsync();
    }

    public int Columns { get; private set; } = 6;

    private const string ListViewKey = "ui.listView";
    private bool _isListView;

    /// <summary>Shows the library as a table with sortable columns, handy for big arcade libraries.</summary>
    public bool IsListView
    {
        get => _isListView;
        set
        {
            if (!SetProperty(ref _isListView, value))
                return;
            OnPropertyChanged(nameof(IsGridView));
            _services?.Db.SetSetting(ListViewKey, value ? "1" : "0");
            BuildRows();
        }
    }

    public bool IsGridView => !_isListView;

    [RelayCommand]
    private void ShowList() => IsListView = true;

    [RelayCommand]
    private void ShowGrid() => IsListView = false;

    /// <summary>The games in list order, for the list view.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<GameTileViewModel> ListTiles { get; set; } = [];

    private string? _listColumn;
    private bool _listDescending;

    /// <summary>The arrow shown on each list column header.</summary>
    public string ListArrow(string column) => _listColumn == column ? (_listDescending ? " ▼" : " ▲") : "";

    public string TitleHeader => "Title" + ListArrow("title");
    public string PlatformHeader => "Platform(s)" + ListArrow("platform");
    public string YearHeader => "Year" + ListArrow("year");
    public string PublisherHeader => "Publisher" + ListArrow("publisher");
    public string GenreHeader => "Genre" + ListArrow("genre");
    public string PlayersHeader => "Players" + ListArrow("players");
    public string PlayTimeHeader => "Played" + ListArrow("played");
    public string LastPlayedHeader => "Last played" + ListArrow("last");

    /// <summary>Sorts the list by a column; a second click reverses it.</summary>
    [RelayCommand]
    private void SortList(string column)
    {
        if (_listColumn == column)
            _listDescending = !_listDescending;
        else
        {
            _listColumn = column;
            // Numbers and dates read best biggest or newest first.
            _listDescending = column is "played" or "last" or "players";
        }
        foreach (var h in new[] { nameof(TitleHeader), nameof(PlatformHeader), nameof(YearHeader), nameof(PublisherHeader),
                                  nameof(GenreHeader), nameof(PlayersHeader), nameof(PlayTimeHeader), nameof(LastPlayedHeader) })
            OnPropertyChanged(h);
        BuildRows();
    }

    private List<GameTileViewModel> SortedForList()
    {
        if (_listColumn is null)
            return _tiles;
        static int Blank(string? s) => string.IsNullOrEmpty(s) ? 1 : 0;
        IOrderedEnumerable<GameTileViewModel> ordered = _listColumn switch
        {
            "platform" => Order(t => t.PlatformsText, StringComparer.CurrentCultureIgnoreCase),
            "year" => _tiles.OrderBy(t => t.Game.Year is null ? 1 : 0).ThenBy(t => t.Game.Year ?? 0, Direction),
            "publisher" => _tiles.OrderBy(t => Blank(t.Game.Publisher)).ThenBy(t => t.Game.Publisher ?? "", Flip(StringComparer.CurrentCultureIgnoreCase)),
            "genre" => _tiles.OrderBy(t => Blank(t.GenreText)).ThenBy(t => t.GenreText, Flip(StringComparer.CurrentCultureIgnoreCase)),
            "players" => _tiles.OrderBy(t => t.Game.Players is null ? 1 : 0).ThenBy(t => t.Game.Players ?? 0, Direction),
            "played" => _tiles.OrderBy(t => t.Game.PlaySeconds, DirectionLong),
            "last" => _tiles.OrderBy(t => t.Game.LastPlayed is null ? 1 : 0).ThenBy(t => t.Game.LastPlayed ?? "", Flip(StringComparer.Ordinal)),
            _ => Order(t => t.Game.SortTitle ?? t.Title, StringComparer.CurrentCultureIgnoreCase),
        };
        return ordered.ThenBy(t => t.Game.SortTitle ?? t.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

        IOrderedEnumerable<GameTileViewModel> Order(Func<GameTileViewModel, string> key, IComparer<string> c) =>
            _tiles.OrderBy(key, Flip(c));
        IComparer<T> Flip<T>(IComparer<T> c) => _listDescending ? System.Collections.Generic.Comparer<T>.Create((a, b) => c.Compare(b, a)) : c;
    }

    private IComparer<int> Direction => _listDescending ? Comparer<int>.Create((a, b) => b.CompareTo(a)) : Comparer<int>.Default;
    private IComparer<long> DirectionLong => _listDescending ? Comparer<long>.Create((a, b) => b.CompareTo(a)) : Comparer<long>.Default;

    /// <summary>Raised when controller navigation moves in the list view, so it can scroll.</summary>
    public event EventHandler<GameTileViewModel>? TileRevealed;

    partial void OnSelectedSectionChanged(SectionItem? value)
    {
        OnPropertyChanged(nameof(IsListsPage));
        OnPropertyChanged(nameof(ShowListsAboveInfo));
        OnPropertyChanged(nameof(ShowListsWithGames));
        OnPropertyChanged(nameof(IsRemakesPage));
        OnPropertyChanged(nameof(ShowChipsetFilter));
        OnPropertyChanged(nameof(ShowChdFilter));
        OnPropertyChanged(nameof(ShowGames));
        OnPropertyChanged(nameof(ShowFilters));
        if (value is null)
            return;
        LeaveSearch();
        if (value.Section == LibrarySection.Remakes)
            _ = Remakes?.OpenAsync();
        if (value.Section == LibrarySection.GameLists && GameLists.Count == 0)
            LoadGameLists();
        var hadPlatform = ActivePlatform is not null;
        _suppressReload = true;
        SelectedPlatform = null;
        SelectedStore = null;
        _suppressReload = false;
        // The machine box shown for a game on a page with no machine picked goes when another page opens.
        if (!hadPlatform && Machine is not null)
            _ = ShowMachineAsync(null);
        _ = hadPlatform ? RefreshFiltersThenReloadAsync() : ReloadAsync();
        SyncNavSelection();
    }

    partial void OnSelectedPlatformChanged(PlatformNavItem? value)
    {
        OnPropertyChanged(nameof(ShowChipsetFilter));
        OnPropertyChanged(nameof(ShowChdFilter));
        if (value is null && SelectedStore is not null)
            return;
        _ = ShowMachineAsync(value);
        if (value is null)
            return;
        LeaveSearch();
        var wasSuppressed = _suppressReload;
        _suppressReload = true;
        SelectedSection = null;
        SelectedStore = null;
        _suppressReload = wasSuppressed;
        _ = RefreshFiltersThenReloadAsync();
        SyncNavSelection();
    }

    partial void OnSelectedStoreChanged(PlatformNavItem? value)
    {
        OnPropertyChanged(nameof(ShowChipsetFilter));
        OnPropertyChanged(nameof(ShowChdFilter));
        OnPropertyChanged(nameof(HasActiveFilter));
        if (value is null && SelectedPlatform is not null)
            return;
        _ = ShowMachineAsync(value);
        if (value is null)
            return;
        LeaveSearch();
        var wasSuppressed = _suppressReload;
        _suppressReload = true;
        SelectedSection = null;
        SelectedPlatform = null;
        _suppressReload = wasSuppressed;
        _ = RefreshFiltersThenReloadAsync();
        SyncNavSelection();
    }

    private async Task RefreshFiltersThenReloadAsync()
    {
        await RefreshFiltersAsync();
        await ReloadAsync();
    }

    partial void OnSelectedSortChanged(SortItem? value) => _ = ReloadAsync();

    private bool _keepSearch;

    /// <summary>What a search looks for: games of each kind, and the extras that come with collections.</summary>
    public ObservableCollection<SearchKindItem> SearchKinds { get; } = [];

    /// <summary>Says which kinds a search looks for, for the button beside the search box.</summary>
    [ObservableProperty]
    public partial string SearchKindsTip { get; set; } = "";

    /// <summary>True when a search leaves something out that it looks for when the app is first installed, or looks for more.</summary>
    [ObservableProperty]
    public partial bool SearchKindsChanged { get; set; }

    private void LoadSearchKinds()
    {
        var on = RetroMania.Core.Library.SearchKinds.Parse(_services?.Db.GetSetting(RetroMania.Core.Library.SearchKinds.SettingKey));
        foreach (var kind in RetroMania.Core.Library.SearchKinds.All)
        {
            var item = new SearchKindItem(kind.Key, kind.Name, on.Contains(kind.Key));
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(SearchKindItem.IsOn))
                    return;
                _services?.Db.SetSetting(RetroMania.Core.Library.SearchKinds.SettingKey,
                    RetroMania.Core.Library.SearchKinds.Format(SearchKinds.Where(k => k.IsOn).Select(k => k.Key).ToHashSet()));
                DescribeSearchKinds();
                if (!string.IsNullOrWhiteSpace(SearchText))
                    _ = ReloadAsync();
            };
            SearchKinds.Add(item);
        }
        var fields = RetroMania.Core.Library.SearchFields.Parse(_services?.Db.GetSetting(RetroMania.Core.Library.SearchFields.SettingKey));
        foreach (var field in RetroMania.Core.Library.SearchFields.All)
        {
            var item = new SearchKindItem(field.Key, field.Name, fields.Contains(field.Key));
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(SearchKindItem.IsOn))
                    return;
                _services?.Db.SetSetting(RetroMania.Core.Library.SearchFields.SettingKey,
                    RetroMania.Core.Library.SearchFields.Format(SearchFields.Where(k => k.IsOn).Select(k => k.Key).ToHashSet()));
                DescribeSearchKinds();
                if (!string.IsNullOrWhiteSpace(SearchText))
                    _ = ReloadAsync();
            };
            SearchFields.Add(item);
        }
        DescribeSearchKinds();
    }

    /// <summary>The details of a game a search reads: its title, series, developer, publisher and genre.</summary>
    public ObservableCollection<SearchKindItem> SearchFields { get; } = [];

    private IReadOnlyList<string>? SearchColumns() =>
        RetroMania.Core.Library.SearchFields.Columns(SearchFields.Where(k => k.IsOn).Select(k => k.Key).ToHashSet());

    private void DescribeSearchKinds()
    {
        var on = SearchKinds.Where(k => k.IsOn).Select(k => k.Name).ToList();
        SearchKindsTip = on.Count == 0 ? "A search looks for nothing: tick what to look for"
            : on.Count == SearchKinds.Count ? "A search looks for everything"
            : "A search looks for: " + string.Join(", ", on);
        var read = SearchFields.Where(k => k.IsOn).Select(k => k.Name).ToList();
        if (SearchFields.Count > 0 && read.Count < SearchFields.Count)
            SearchKindsTip += read.Count == 0 ? "\nIt reads nothing: tick what to search in" : "\nIt reads only: " + string.Join(", ", read);
        SearchKindsChanged = RetroMania.Core.Library.SearchKinds.All.Any(k => k.OnByDefault != SearchKinds.First(i => i.Key == k.Key).IsOn)
            || SearchFields.Any(k => !k.IsOn);
    }

    /// <summary>Picking a machine, a store or a section by hand leaves a search: the box is cleared so the pick shows.</summary>
    private void LeaveSearch()
    {
        if (!_suppressReload && !_keepSearch && SearchText.Length > 0)
            SearchText = string.Empty;
    }

    /// <summary>The row already picked was clicked while a search shows: the search is left, and the row's games come back.</summary>
    public void LeaveSearchFor(NavRow row)
    {
        if (ReferenceEquals(row, SelectedNav) && SearchText.Length > 0)
            SearchText = string.Empty;
    }

    /// <summary>Enter in the search box: searches for what was typed at once, without waiting for the typing to pause.</summary>
    [RelayCommand]
    private Task SearchNow() => ReloadAsync();

    partial void OnSearchTextChanged(string value)
    {
        // The page for finding remakes shows no games, so a library search from there opens the whole library.
        if (!string.IsNullOrWhiteSpace(value) && IsRemakesPage)
        {
            _keepSearch = true;
            SelectedSection = Sections[0];
            _keepSearch = false;
            return;
        }
        OnPropertyChanged(nameof(ShowChipsetFilter));
        OnPropertyChanged(nameof(ShowChdFilter));
        _ = ReloadAsync(debounce: true);
    }

    /// <summary>Called by the view when the grid width changes.</summary>
    public void SetColumns(int columns)
    {
        columns = Math.Clamp(columns, 2, 12);
        if (columns == Columns)
            return;
        Columns = columns;
        OnPropertyChanged(nameof(Columns));
        BuildRows();
    }

    /// <summary>First load after the window shows: platform counts, then the first page of games.</summary>
    public async Task InitialiseAsync(IProgress<string>? progress = null)
    {
        if (_services is null)
            return;
        progress?.Report("Loading platforms…");
        await RefreshPlatformsAsync();
        // Carry on from the page that was open when Retro Mania last closed, on the game that was picked there.
        if (RestorePlace())
        {
        }
        // Otherwise open on the first machine, with its details beside the games.
        else if (Platforms.Count > 0 && SelectedPlatform is null)
        {
            _suppressReload = true;
            SelectedPlatform = Platforms[0];
            _suppressReload = false;
        }
        else if (Platforms.Count == 0 && Stores.Count > 0)
        {
            _suppressReload = true;
            SelectedStore = _storePages.FirstOrDefault();
            _suppressReload = false;
        }
        progress?.Report("Loading games…");
        await ReloadAsync();
        _placeReady = true;
        progress?.Report("Sorting games into categories…");
        await Task.Run(_services.Db.EnsureCategoriesBuilt);
        progress?.Report("Loading filters…");
        await RefreshFiltersAsync();
        _ = RefreshContinueAsync();
        _services.SyncInBackground();
        // A machine given a theme in Settings wears it at once when its page is the one open.
        _services.MachineThemesChanged += () => _services.ApplyThemeFor(ActivePlatform?.Info.Id);
        // Downloads cancelled last time carry on now: cancelling stops them for that session only.
        if (_services.MetadataSettings.Enabled)
            await Task.Run(_services.Db.ResumeSkippedMetadata);
        _services.Metadata.Start();
        _ = SyncStoresAsync();
    }

    // ---------- Carrying on where the last session ended ----------

    private const string LastPageKey = "ui.lastPage";
    private const string LastGameKey = "ui.lastGame";
    private bool _placeReady;

    /// <summary>The open page as saved text: "section:Favourites" for a sidebar section, "platform:nes" for a machine, store or extras row.</summary>
    private string? CurrentPlace() =>
        ActivePlatform is { } platform ? "platform:" + platform.Info.Id + (platform.InstalledOnly == false ? ":available" : "")
        : SelectedSection is { } section ? "section:" + section.Section
        : null;

    /// <summary>
    /// Saves the page that is open and the game picked on it, so the next start opens there. Called as the
    /// window closes; a search isn't kept, so the page under it is what comes back.
    /// </summary>
    public void RememberPlace()
    {
        if (_services is null || !_placeReady || CurrentPlace() is not { } place)
            return;
        _services.Db.SetSetting(LastPageKey, place);
        _services.Db.SetSetting(LastGameKey, Detail?.Tile.Game.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "");
    }

    /// <summary>Opens the page saved by <see cref="RememberPlace"/>. False when there is none, or it has gone (its last game was removed).</summary>
    private bool RestorePlace()
    {
        var place = _services?.Db.GetSetting(LastPageKey);
        if (string.IsNullOrEmpty(place))
            return false;
        var at = place.IndexOf(':');
        if (at < 0)
            return false;
        var (kind, value) = (place[..at], place[(at + 1)..]);
        PlatformNavItem? machine = null, other = null;
        SectionItem? section = null;
        if (kind == "platform")
        {
            // A store's page of games still to install is saved as "steam:available".
            var available = value.EndsWith(":available", StringComparison.Ordinal);
            if (available)
                value = value[..^":available".Length];
            machine = Platforms.FirstOrDefault(p => p.Info.Id == value);
            other = machine is not null ? null
                : value == RetroMania.Core.Remakes.RemakeLibrary.PlatformId ? _remakesItem
                : _storePages.Concat(_reading).FirstOrDefault(p => p.Info.Id == value && (p.InstalledOnly ?? true) == !available);
        }
        else if (kind == "section" && Enum.TryParse<LibrarySection>(value, out var wanted))
            section = Sections.FirstOrDefault(s => s.Section == wanted);
        if (machine is null && other is null && section is null)
            return false;
        if (long.TryParse(_services!.Db.GetSetting(LastGameKey), out var game))
            _wantedGame = game;
        _suppressReload = true;
        if (machine is not null)
            SelectedPlatform = machine;
        else if (other is not null)
            SelectedStore = other;
        else
            SelectedSection = section;
        _suppressReload = false;
        return true;
    }

    /// <summary>Looks at the PC game stores in the background and shows what changed.</summary>
    public async Task SyncStoresAsync()
    {
        if (_services is null)
            return;
        try
        {
            var result = await _services.SyncStoresAsync();
            if (result.Added > 0 || result.Changed > 0)
            {
                await RefreshPlatformsAsync();
                await ReloadAsync();
            }
            if (result.Added > 0)
                StatusText = $"Added {result.Added:N0} store games to your library.";
            else if (result.Notes.Count > 0)
                StatusText = result.Notes[0];
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            StatusText = "The game stores could not be read: " + e.Message;
        }
    }

    /// <summary>Fills the genre, decade and player drop-downs for the current platform, keeping the selections.</summary>
    public async Task RefreshFiltersAsync()
    {
        if (_services is null)
            return;
        // While searching, the lists and their numbers are for the games the search finds.
        var searching = !string.IsNullOrWhiteSpace(SearchText);
        var among = searching
            ? new GameQuery(Search: SearchText, PlatformIds: SearchPlatforms(), SearchFields: SearchColumns())
            : new GameQuery(PlatformId: ActivePlatform?.Info.Id, Installed: InstalledWanted());
        _filtersFor = FiltersKey();
        var db = _services.Db;
        var (genres, decades, players) = await Task.Run(() => (
            db.GetCategories(CategoryKind.Genre, among),
            db.GetCategories(CategoryKind.Decade, among),
            db.GetCategories(CategoryKind.Players, among)));

        _suppressReload = true;
        Fill(Genres, genres.Where(c => c.Games >= (searching ? 1 : 2)).OrderByDescending(c => c.Games).Take(40).OrderBy(c => c.Name), SelectedGenre, v => SelectedGenre = v);
        Fill(Decades, decades, SelectedDecade, v => SelectedDecade = v);
        Fill(PlayerCounts, players.OrderBy(c => c.Name == "Single player" ? 0 : c.Name == "2+ players" ? 1 : 2), SelectedPlayers, v => SelectedPlayers = v);
        _suppressReload = false;
        _updatesSinceFilterRefresh = 0;
        OnPropertyChanged(nameof(HasActiveFilter));
    }

    /// <summary>What the filter lists were last filled for: the search and what it looks for, or nothing when not searching.</summary>
    private string? _filtersFor;

    private string? FiltersKey() => string.IsNullOrWhiteSpace(SearchText)
        ? null
        : SearchText.Trim() + "|" + string.Join(",", SearchKinds.Where(k => k.IsOn).Select(k => k.Key))
            + "|" + string.Join(",", SearchFields.Where(k => k.IsOn).Select(k => k.Key));

    private IReadOnlyList<string>? SearchPlatforms() =>
        RetroMania.Core.Library.SearchKinds.Platforms(SearchKinds.Where(k => k.IsOn).Select(k => k.Key).ToHashSet());

    private static void Fill(ObservableCollection<FilterOption> list, IEnumerable<CategoryRecord> cats, FilterOption? selected, Action<FilterOption> select)
    {
        var keep = selected?.CategoryId;
        while (list.Count > 1)
            list.RemoveAt(list.Count - 1);
        foreach (var c in cats)
            list.Add(new FilterOption($"{c.Name} ({c.Games:N0})", c.Id));
        select(list.FirstOrDefault(o => o.CategoryId == keep) ?? list[0]);
    }

    /// <summary>Artwork or info arrived for a game: refresh its tile (and the panel) in batches, twice a second.</summary>
    private void QueueUpdate(long gameId)
    {
        _updatedGames.Add(gameId);
        if (_updateTimer is null)
        {
            _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _updateTimer.Tick += (_, _) => ApplyUpdates();
        }
        _updateTimer.Start();
    }

    private void ApplyUpdates()
    {
        _updateTimer?.Stop();
        if (_services is null || _updatedGames.Count == 0)
            return;
        var ids = _updatedGames.ToList();
        _updatedGames.Clear();
        foreach (var id in ids)
        {
            if (!_tileById.TryGetValue(id, out var tile) || _services.Db.GetGame(id) is not { } updated)
                continue;
            // A version that isn't the one on show keeps its new details for when it is picked.
            if (tile.Game.Id != id)
            {
                tile.UpdateVersion(updated);
                continue;
            }
            tile.Refresh(updated);
            if (Detail?.Tile == tile)
                Select(tile);
        }
        _updatesSinceFilterRefresh += ids.Count;
        if (_updatesSinceFilterRefresh >= 400)
            _ = RefreshFiltersAsync();
    }

    public async Task RefreshPlatformsAsync()
    {
        if (_services is null)
            return;
        var counts = await Task.Run(() =>
        {
            _services.Roots.Refresh();
            return (_services.Db.GetPlatformCounts(), _services.Db.GetNotInstalledCounts());
        });
        var byId = counts.Item1.ToDictionary(c => c.PlatformId, c => c.Games);
        var toInstall = counts.Item2.ToDictionary(c => c.PlatformId, c => c.Games);
        var selectedId = SelectedPlatform?.Info.Id;
        var selectedStoreId = SelectedStore?.Info.Id;
        var selectedStoreInstalled = SelectedStore?.InstalledOnly;

        _suppressReload = true;
        var icons = Platforms.Concat(Stores).Concat(_reading).Where(p => p.Icon is not null).ToDictionary(p => p.Info.Id, p => p.Icon);
        Platforms.Clear();
        Stores.Clear();
        _storePages.Clear();
        _reading.Clear();
        const string remakesId = RetroMania.Core.Remakes.RemakeLibrary.PlatformId;
        _remakesItem = null;
        foreach (var p in PlatformCatalog.All)
            if (byId.TryGetValue(p.Id, out var n) && n > 0 && (p.Id == remakesId || !p.IsStore || _services!.StoreEnabled(p.Id)))
            {
                var item = new PlatformNavItem(p, n) { Icon = icons.GetValueOrDefault(p.Id) };
                // Windows games (remakes, and games the user added) are a platform of Microsoft's, not a store.
                if (p.Id == remakesId)
                    Platforms.Add(_remakesItem = item);
                else if (p.IsReading)
                    _reading.Add(item);
                else if (p.IsStore)
                {
                    Stores.Add(item);
                    var waiting = toInstall.GetValueOrDefault(p.Id);
                    _storePages.Add(new PlatformNavItem(p, n - waiting) { Label = "Installed", InstalledOnly = true });
                    _storePages.Add(new PlatformNavItem(p, waiting) { Label = "Available", InstalledOnly = false });
                }
                else
                    Platforms.Add(item);
            }
        HasStores = Stores.Count > 0;
        if (selectedId is not null)
            SelectedPlatform = Platforms.FirstOrDefault(p => p.Info.Id == selectedId);
        if (selectedStoreId is not null)
            SelectedStore = _storePages.Concat(_reading).FirstOrDefault(p => p.Info.Id == selectedStoreId && p.InstalledOnly == selectedStoreInstalled);
        // The last game of the open page was removed: fall back to the whole library.
        if ((selectedStoreId ?? selectedId) is not null && SelectedStore is null && SelectedPlatform is null && SelectedSection is null)
            SelectedSection = Sections[0];
        _suppressReload = false;
        RebuildNav();
        // After the list is built, so the maker headings exist to take their logos.
        _ = LoadPlatformIconsAsync();

        IsLibraryEmpty = Platforms.Count == 0 && Stores.Count == 0 && _remakesItem is null && _reading.Count == 0;
        OnPropertyChanged(nameof(ShowFilters));
    }

    private async Task ReloadAsync(bool debounce = false)
    {
        if (_services is null || _suppressReload)
            return;

        _reloadCts?.Cancel();
        var cts = _reloadCts = new CancellationTokenSource();
        try
        {
            if (debounce)
                await Task.Delay(150, cts.Token);

            // A search looks through the whole library: every machine, the store fronts and installed remakes,
            // whichever of them is open. Clearing the box goes back to what was open.
            var searching = !string.IsNullOrWhiteSpace(SearchText);
            if (FiltersKey() != _filtersFor)
            {
                await RefreshFiltersAsync();
                cts.Token.ThrowIfCancellationRequested();
            }
            var query = new GameQuery(
                PlatformId: searching ? null : ActivePlatform?.Info.Id,
                Section: searching ? LibrarySection.All : SelectedSection?.Section ?? LibrarySection.All,
                Search: SearchText,
                Limit: 200_000,
                Sort: SelectedSort?.Sort ?? GameSort.Name,
                CategoryIds: new[] { SelectedGenre, SelectedDecade, SelectedPlayers }
                    .Select(f => f?.CategoryId).OfType<long>().ToList(),
                Rules: !searching && SelectedSection?.Section == LibrarySection.GameLists ? SelectedGameList?.Rules : null,
                PlatformIds: searching ? SearchPlatforms() : null,
                SearchFields: searching ? SearchColumns() : null,
                Installed: searching ? null : InstalledWanted(),
                Modern: ModernOnly,
                MissingInfo: MissingInfoOnly,
                MissingMedia: MissingMediaOnly,
                Chipset: searching ? null
                    : ShowChdFilter && NeedsChdOnly ? RetroMania.Core.Mame.MameLibrary.NeedsChd
                    : ShowChipsetFilter && SelectedChipset != ChipsetOptions[0]
                        ? (SelectedChipset == ChipsetOptions[2] ? AmigaChipset.Aga : AmigaChipset.Ocs) : null);

            PageTitle = string.IsNullOrWhiteSpace(SearchText)
                ? ActivePlatform?.Title ?? (IsListsPage && IsIdeas ? "Gaming Ideas" : IsListsPage && SelectedGameList is { } gl ? gl.Name : SelectedSection?.Title) ?? "Library"
                : "Search results";
            IsLoading = true;
            var services = _services;
            var ideas = !searching && IsListsPage && IsIdeas ? (IdeaCount > 0 ? IdeaCount : RetroMania.Core.Library.GamingIdeas.Counts[^1]) : 0;
            // A saved list shows so many of its games, in the order chosen: see ListCut.
            var most = !searching && IsListsPage && !IsIdeas && SelectedGameList is not null ? IdeaCount : 0;
            var inList = 0;
            string? basis = null;
            // A list can take a moment to work out on a large library: the count says so, rather than keep the last page's.
            if (!searching && IsListsPage && (ideas > 0 || SelectedGameList is not null))
            {
                CountText = "Finding games…";
                IsFindingGames = true;
            }
            else
            {
                IsFindingGames = false;
            }
            var (games, featured) = await Task.Run(() =>
            {
                IReadOnlyList<GameRecord> list;
                if (ideas > 0)
                    // The ideas keep their own order, best first; the filters narrow what may be offered.
                    (list, basis) = services.Db.GetGamingIdeas(ideas, query.CategoryIds is { Count: > 0 } ? query with { Rules = null } : null);
                else
                    list = services.Db.QueryGames(query);
                // A game on several machines, or more than once on one, is shown once: its versions are joined.
                var joined = RetroMania.Core.Library.GameVersions.Group(list);
                inList = most > 0 ? joined.Count : list.Count;
                // The count is of games, not copies; a list that asks for a rating keeps its best-rated ones.
                if (most > 0)
                    joined = RetroMania.Core.Lists.ListCut.Take(joined, most, query.Rules?.MinRating is not null);
                var last = query.Section == LibrarySection.All && query.PlatformId is null && string.IsNullOrWhiteSpace(query.Search) &&
                           query.CategoryIds is not { Count: > 0 }
                    ? services.Db.GetLastPlayed()
                    : null;
                return (joined, last);
            }, cts.Token);
            if (cts.IsCancellationRequested)
                return;

            if (basis is not null)
                IdeasBasis = basis;
            var previous = Detail?.Tile.Game.Id;
            _tileById = [];
            _tiles = new List<GameTileViewModel>(games.Count);
            foreach (var versions in games)
            {
                // The version on show: the one the user switched to, else the first (the one played last).
                var g = versions.Count > 1 ? versions.FirstOrDefault(v => _pickedVersions.Contains(v.Id)) ?? versions[0] : versions[0];
                var tile = new GameTileViewModel(g, PlatformCatalog.Find(g.PlatformId), services.IsAvailable(g)) { IsFavourite = g.IsFavourite };
                tile.SetVersions(versions);
                _tiles.Add(tile);
                foreach (var v in versions)
                    _tileById[v.Id] = tile;
            }
            BuildRows();
            CountText = searching && _tiles.Count == 0 && (SearchKinds.Any(k => !k.IsOn) || SearchFields.Any(k => !k.IsOn))
                ? SearchFields.Any(k => !k.IsOn)
                    // Said in full: a search kept to, say, publishers finds no game by its name, which looks like a fault.
                    ? $"Nothing found. This search only looks in: {string.Join(", ", SearchFields.Where(k => k.IsOn).Select(k => k.Name).DefaultIfEmpty("nothing"))}. The button in the search box changes that."
                    : "Nothing found. The button in the search box chooses what a search looks for."
                : searching ? (_tiles.Count == 1 ? "1 found in your library" : $"{_tiles.Count:N0} found in your library")
                : IsRemakesPage ? ""
                // A store page with nothing left to install says why, rather than only "0 games".
                : _tiles.Count == 0 && ActivePlatform?.InstalledOnly == false
                    ? ActivePlatform is { Info.Id: "steam" } && string.IsNullOrWhiteSpace(services.SteamApiKey)
                        ? "Nothing to install is listed. Steam shows only installed games until your free Steam Web API key is added in Settings > Stores."
                        : "Nothing to install: every game listed for this store is on this PC."
                : ActivePlatform is { Info.IsMusic: true } ? (_tiles.Count == 1 ? "1 album" : $"{_tiles.Count:N0} albums")
                : ActivePlatform is { Info.IsVideo: true } ? (_tiles.Count == 1 ? "1 video" : $"{_tiles.Count:N0} videos")
                : ActivePlatform is { Info.IsReading: true } ? (_tiles.Count == 1 ? "1 to read" : $"{_tiles.Count:N0} to read")
                : most > 0 && inList > _tiles.Count ? $"{_tiles.Count:N0} of {inList:N0} games"
                : _tiles.Count == 1 ? "1 game" : $"{_tiles.Count:N0} games";

            // A game asked for by name (from Similar Games) comes first, and is brought into view.
            var wanted = _wantedGame is { } want ? _tileById.GetValueOrDefault(want) : null;
            if (wanted is not null && _wantedGame is { } version)
                ShowVersion(wanted, version);
            var select = wanted
                ?? (previous is { } before ? _tileById.GetValueOrDefault(before) : null)
                ?? (featured is not null ? _tileById.GetValueOrDefault(featured.Id) : null)
                ?? _tiles.FirstOrDefault();
            Select(select);
            // Asked for once: a game that isn't on this page isn't looked for on the next.
            _wantedGame = null;
            if (wanted is not null)
            {
                Dispatcher.UIThread.Post(() => Reveal(wanted), DispatcherPriority.Background);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (_reloadCts == cts)
            {
                IsLoading = false;
                IsFindingGames = false;
            }
        }
    }

    private void BuildRows()
    {
        Rows.Clear();
        if (IsListView)
        {
            ListTiles = SortedForList();
            return;
        }
        ListTiles = [];
        for (var i = 0; i < _tiles.Count; i += Columns)
            Rows.Add(new GameRowViewModel(_tiles.GetRange(i, Math.Min(Columns, _tiles.Count - i))));
    }

    /// <summary>Raised when controller navigation moves to a row the grid may need to scroll to.</summary>
    public event EventHandler<GameRowViewModel>? RowRevealed;

    /// <summary>
    /// Moves around the library with a controller: the d-pad moves through the grid, A or Start
    /// plays, Y toggles favourite, the shoulder buttons change platform and B clears the search.
    /// </summary>
    public void Navigate(Services.PadButton button)
    {
        if (IsPlaying)
            return;
        switch (button)
        {
            case Services.PadButton.Left:
            case Services.PadButton.Right:
            case Services.PadButton.Up:
            case Services.PadButton.Down:
                var tiles = IsListView ? ListTiles.ToList() : Rows.SelectMany(r => r.Tiles).ToList();
                var columns = IsListView ? 1 : Columns;
                if (tiles.Count == 0)
                    return;
                var at = Detail?.Tile is { } current ? tiles.IndexOf(current) : -1;
                var step = button switch
                {
                    Services.PadButton.Left => -1,
                    Services.PadButton.Right => 1,
                    Services.PadButton.Up => -columns,
                    _ => columns,
                };
                var next = at < 0 ? 0 : Math.Clamp(at + step, 0, tiles.Count - 1);
                Select(tiles[next]);
                if (IsListView)
                    TileRevealed?.Invoke(this, tiles[next]);
                else if (Rows.FirstOrDefault(r => r.Tiles.Contains(tiles[next])) is { } row)
                    RowRevealed?.Invoke(this, row);
                break;
            case Services.PadButton.A:
            case Services.PadButton.Start:
                if (Detail?.Tile is { } tile)
                    _ = LaunchAsync(tile, null);
                break;
            case Services.PadButton.Y:
                ToggleFavourite();
                break;
            case Services.PadButton.Back:
                OpenBigScreen();
                break;
            case Services.PadButton.B:
                if (SearchText.Length > 0)
                    SearchText = string.Empty;
                break;
            case Services.PadButton.LeftShoulder:
            case Services.PadButton.RightShoulder:
                var list = new List<PlatformNavItem?> { null };
                list.AddRange(Platforms);
                list.AddRange(_reading);
                list.AddRange(_storePages);
                var i = list.IndexOf(ActivePlatform);
                var j = Math.Clamp(i + (button == Services.PadButton.RightShoulder ? 1 : -1), 0, list.Count - 1);
                if (j != i)
                {
                    if (list[j] is null)
                        SelectedSection = Sections[0];
                    else if (list[j]!.Info.IsStore || list[j]!.Info.IsReading)
                        SelectedStore = list[j];
                    else
                        SelectedPlatform = list[j];
                }
                break;
        }
    }

    /// <summary>How the next click on a game adds to the selection: set by the view from the Ctrl and Shift keys.</summary>
    public SelectMode NextSelect { get; set; }

    private readonly List<GameTileViewModel> _selection = [];
    private GameTileViewModel? _anchor;

    /// <summary>The games picked: one, or several with Ctrl and Shift.</summary>
    public IReadOnlyList<GameTileViewModel> Selection => _selection;

    /// <summary>The games in the order they are shown, for picking a range with Shift.</summary>
    private IReadOnlyList<GameTileViewModel> ShownTiles => IsListView ? ListTiles : _tiles;

    [RelayCommand]
    private void Select(GameTileViewModel? tile)
    {
        var mode = tile is null ? SelectMode.One : NextSelect;
        NextSelect = SelectMode.One;
        if (mode == SelectMode.Toggle && tile is not null && _selection.Count > 0)
        {
            // Ctrl: add this game to the ones picked, or take it out.
            if (tile.IsSelected && _selection.Count > 1)
            {
                tile.IsSelected = false;
                _selection.Remove(tile);
                if (Detail?.Tile == tile)
                    ShowDetail(_selection[^1]);
                return;
            }
            if (!tile.IsSelected)
                _selection.Add(tile);
            _anchor = tile;
        }
        else if (mode == SelectMode.Range && tile is not null && _anchor is not null
                 && ShownTiles is var shown && IndexIn(shown, _anchor) is var from and >= 0 && IndexIn(shown, tile) is var to and >= 0)
        {
            // Shift: everything from the game last picked to this one.
            foreach (var t in _selection)
                t.IsSelected = false;
            _selection.Clear();
            for (var i = Math.Min(from, to); i <= Math.Max(from, to); i++)
                _selection.Add(shown[i]);
            foreach (var t in _selection)
                t.IsSelected = true;
        }
        else
        {
            foreach (var t in _selection)
                t.IsSelected = false;
            _selection.Clear();
            if (Detail?.Tile is { } old)
                old.IsSelected = false;
            if (tile is not null)
                _selection.Add(tile);
            _anchor = tile;
        }
        ShowDetail(tile);
    }

    private static int IndexIn(IReadOnlyList<GameTileViewModel> tiles, GameTileViewModel tile)
    {
        for (var i = 0; i < tiles.Count; i++)
            if (ReferenceEquals(tiles[i], tile))
                return i;
        return -1;
    }

    /// <summary>For a right-click: the game joins what is picked, or becomes the only one picked when it wasn't.</summary>
    public void SelectForMenu(GameTileViewModel tile)
    {
        if (tile.IsSelected && _selection.Contains(tile))
            ShowDetail(tile);
        else
            Select(tile);
    }

    /// <summary>The delete question is wanted for these games.</summary>
    public event EventHandler<IReadOnlyList<GameTileViewModel>>? DeleteRequested;

    [RelayCommand]
    private void DeleteSelected()
    {
        if (!IsRemakesPage && _selection.Count > 0)
            DeleteRequested?.Invoke(this, _selection.ToList());
    }

    /// <summary>Deletes the games: their library entries, and with <paramref name="deleteFiles"/> their files, pictures and video.</summary>
    public async Task DeleteGamesAsync(IReadOnlyList<GameTileViewModel> tiles, bool deleteFiles)
    {
        if (_services is not { } services || tiles.Count == 0)
            return;
        var games = tiles.Select(t => t.Game).ToList();
        var remover = new RetroMania.Core.Library.GameRemover(services.Db, services.Roots, services.Paths.DataFolder,
            // To the Recycle Bin, so a game deleted by mistake can be put back.
            path => Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin));
        var result = await Task.Run(() => remover.Remove(games, deleteFiles));
        _selection.Clear();
        _anchor = null;
        Detail = null;
        await LibraryChangedAsync();
        var parts = new List<string>
        {
            result.Removed == 1 ? $"{games[0].Title} was removed from your library" : $"{result.Removed:N0} games were removed from your library",
        };
        if (deleteFiles)
            parts.Add(result.FilesDeleted == 1 ? "1 file went to the Recycle Bin" : $"{result.FilesDeleted:N0} files went to the Recycle Bin");
        if (result.Skipped.Count > 0)
            parts.Add($"{result.Skipped.Count:N0} store or Windows {(result.Skipped.Count == 1 ? "game was" : "games were")} left: remove those from the store or with Uninstall");
        if (result.Errors.Count > 0)
            parts.Add($"{result.Errors.Count:N0} {(result.Errors.Count == 1 ? "file" : "files")} couldn't be deleted ({result.Errors[0]})");
        StatusText = string.Join("; ", parts) + ".";
    }

    private void ShowDetail(GameTileViewModel? tile)
    {
        ShowMachineOf(tile);
        if (tile is null || _services is null)
        {
            Detail = null;
            return;
        }
        tile.IsSelected = true;

        var states = _services.Launcher.GetSaveStates(tile.Game);
        string? emulator = null;
        string? location = null;
        try
        {
            emulator = _services.Launcher.Describe(tile.Game);
            if (tile.Platform is { IsStore: true })
                location = tile.Game.Tags == RetroMania.Core.Stores.StoreLibrary.NotInstalled ? RetroMania.Core.Stores.StoreLibrary.NotInstalled : "Installed";
            else if (tile.IsAvailable)
                location = string.Join(", ", _services.Launcher.ResolveFiles(tile.Game).Select(System.IO.Path.GetFileName));
        }
        catch (LaunchException ex)
        {
            emulator ??= ex.Message;
            location ??= tile.IsAvailable ? "File missing" : null;
        }
        var fetching = _services.MetadataSettings.Enabled && tile.Game.MetaState == MetadataState.Pending;
        if (fetching)
            _services.Metadata.Prioritise(tile.Game.Id);
        var detail = new GameDetailViewModel(tile, states, emulator, location, _services, fetching)
        {
            SearchMatched = string.Join("  ·  ", RetroMania.Core.Library.SearchMatch.Find(tile.Game, SearchText, SearchColumns())
                .Select(m => $"{m.Name}: {m.Value}")),
        };
        detail.CategoriesEdited += (_, _) => _ = RefreshFiltersAsync();
        // The store finished installing or removing the game: read the stores again, which reloads the page.
        detail.StoreChanged += (_, _) => _ = SyncStoresAsync();
        Detail = detail;
    }

    private long? _wantedGame;

    /// <summary>
    /// Goes to a game's own entry: picks it where it is already listed, and otherwise opens its machine (or
    /// store) with no search or filters in the way, then picks it there and brings it into view.
    /// </summary>
    [RelayCommand]
    private void OpenGame(GameTileViewModel? game)
    {
        if (game is null || _services is null)
            return;
        var id = game.Game.Id;
        if (_tileById.TryGetValue(id, out var listed))
        {
            // One of the versions joined into a tile: that version goes on show.
            ShowVersion(listed, id);
            Select(listed);
            Reveal(listed);
            return;
        }
        var platformId = game.Game.PlatformId;
        var machine = Platforms.FirstOrDefault(p => p.Info.Id == platformId);
        var other = machine is not null ? null
            : platformId == RetroMania.Core.Remakes.RemakeLibrary.PlatformId ? _remakesItem
            : _storePages.Concat(_reading).FirstOrDefault(p => p.Info.Id == platformId
                && (p.InstalledOnly is null || p.InstalledOnly == (game.Game.Tags != RetroMania.Core.Stores.StoreLibrary.NotInstalled)));
        if (machine is null && other is null)
            return;
        _wantedGame = id;
        _suppressReload = true;
        SearchText = string.Empty;
        SelectedGenre = Genres[0];
        SelectedDecade = Decades[0];
        SelectedPlayers = PlayerCounts[0];
        _suppressReload = false;
        OnPropertyChanged(nameof(HasActiveFilter));
        if (machine is not null)
            SelectedPlatform = machine;
        else
            SelectedStore = other;
        // Picking the machine loads its games; this covers the machine that was already open.
        _ = RefreshFiltersThenReloadAsync();
    }

    // The versions the user switched to, so each stays on show when the page is loaded again.
    private readonly HashSet<long> _pickedVersions = [];

    /// <summary>Puts one of a tile's versions on show, without changing what is selected.</summary>
    private void ShowVersion(GameTileViewModel tile, long gameId)
    {
        if (_services is null || tile.Game.Id == gameId || tile.Versions.All(v => v.Id != gameId) || _services.Db.GetGame(gameId) is not { } version)
            return;
        foreach (var v in tile.Versions)
            _pickedVersions.Remove(v.Id);
        _pickedVersions.Add(gameId);
        tile.Switch(version, PlatformCatalog.Find(version.PlatformId), _services.IsAvailable(version));
    }

    /// <summary>The switch-version button: the game information, and Play, change to the version picked.</summary>
    [RelayCommand]
    private void SwitchVersion(GameVersionChoice? choice)
    {
        if (choice is null || Detail?.Tile is not { } tile || tile.Game.Id == choice.Game.Id)
            return;
        ShowVersion(tile, choice.Game.Id);
        ShowDetail(tile);
    }

    private void Reveal(GameTileViewModel tile)
    {
        if (IsListView)
            TileRevealed?.Invoke(this, tile);
        else if (Rows.FirstOrDefault(r => r.Tiles.Contains(tile)) is { } row)
            RowRevealed?.Invoke(this, row);
    }

    [RelayCommand]
    private void RefreshInfo()
    {
        if (_services is null || Detail?.Tile is not { } tile)
            return;
        // Every game picked is looked up again; the one on the card first.
        var others = _selection.Where(t => t != tile).ToList();
        foreach (var t in others.Append(tile))
        {
            _services.Db.ResetMetadata(t.Game.Id);
            _services.Metadata.Prioritise(t.Game.Id);
            if (_services.Db.GetGame(t.Game.Id) is { } updated)
                t.Refresh(updated);
        }
        ShowDetail(tile);
        StatusText = others.Count == 0 ? $"Looking up {tile.Title} again…" : $"Looking up {others.Count + 1:N0} games again…";
    }

    [RelayCommand]
    private Task Play(GameTileViewModel? tile) => LaunchAsync(tile ?? Detail?.Tile, null);

    // ---------- Continue where I left off ----------

    private RetroMania.Core.Library.ContinueOffer? _continue;

    /// <summary>"Continue Sonic the Hedgehog": the game played last. Empty when nothing has been played.</summary>
    [ObservableProperty]
    public partial string ContinueText { get; set; } = "";

    /// <summary>Which save it carries on from.</summary>
    [ObservableProperty]
    public partial string ContinueDetail { get; set; } = "";

    [ObservableProperty]
    public partial bool HasContinue { get; set; }

    /// <summary>The box art of the game Continue offers, small, beside its name. Null when it has none.</summary>
    [ObservableProperty]
    public partial Avalonia.Media.Imaging.Bitmap? ContinueThumb { get; set; }

    /// <summary>Works out again which game Continue offers: at the start, and after each game.</summary>
    private async Task RefreshContinueAsync()
    {
        if (_services is not { } services)
            return;
        try
        {
            _continue = await Task.Run(() => RetroMania.Core.Library.ContinuePlaying.Find(services.Db, services.Launcher.GetSaveStates));
        }
        catch (Exception e) when (e is System.IO.IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            _continue = null;
        }
        // A long name is cut short: the button sits in the menu row.
        var label = _continue?.Label ?? "";
        ContinueText = label.Length > 34 ? label[..33].TrimEnd() + "…" : label;
        ContinueDetail = _continue?.Detail ?? "";
        HasContinue = _continue is not null;
        var offered = _continue;
        var thumb = offered?.Game.BoxThumb is { Length: > 0 } file ? await services.Images.LoadAsync(file) : null;
        if (ReferenceEquals(offered, _continue))
            ContinueThumb = thumb;
    }

    /// <summary>Starts the game played last, from its newest save state when it has one.</summary>
    [RelayCommand]
    private Task Continue()
    {
        if (_services is null || _continue is not { } offer)
            return Task.CompletedTask;
        var tile = _tileById.GetValueOrDefault(offer.Game.Id);
        if (tile is null || tile.Game.Id != offer.Game.Id)
            tile = new GameTileViewModel(offer.Game, PlatformCatalog.Find(offer.Game.PlatformId), _services.IsAvailable(offer.Game));
        return LaunchAsync(tile, offer.State);
    }

    [RelayCommand]
    private Task PlayState(SaveStateViewModel? state) =>
        state is null ? Task.CompletedTask : LaunchAsync(Detail?.Tile, state.State);

    /// <summary>Deletes a save state of the selected game: its file and picture go to the Recycle Bin.</summary>
    [RelayCommand]
    private void DeleteState(SaveStateViewModel? state)
    {
        if (state is null || Detail is not { } detail)
            return;
        try
        {
            foreach (var file in GameLauncher.FilesOf(state.State))
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            detail.RemoveState(state);
            StatusText = $"{state.Label} of {detail.Tile.Game.Title} went to the Recycle Bin.";
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            StatusText = $"That save state could not be deleted: {e.Message}";
        }
    }

    /// <summary>Shows the Host or Join choice for a game and gives back what was picked, or null. Set by the view.</summary>
    public Func<GameTileViewModel, Task<Netplay?>>? AskNetplay { get; set; }

    /// <summary>True when the selected game is a PS Vita game that Vita3K has unpacked, so its space can be freed.</summary>
    public bool CanRemoveFromVita3K =>
        _services is not null && Detail?.Tile is { } t && t.Game.PlatformId == "psvita" && !string.IsNullOrWhiteSpace(t.Game.Serial) &&
        _services.Standalone(EmulatorKind.Vita3K) is { IsInstalled: true } vita && Vita3K.HasGame(vita.InstallFolder, t.Game.Serial);

    /// <summary>Takes the selected game's unpacked copy out of Vita3K. The game stays in the library and installs again when next played.</summary>
    [RelayCommand]
    private async Task RemoveFromVita3K()
    {
        if (_services is null || Detail?.Tile is not { } tile || IsPlaying || tile.Game.Serial is not { Length: > 0 } id ||
            _services.Standalone(EmulatorKind.Vita3K) is not { IsInstalled: true } vita)
            return;
        var size = Vita3K.InstalledSize(vita.InstallFolder, id);
        StatusText = $"Removing {tile.Game.Title} from Vita3K…";
        try
        {
            await Vita3K.RunAsync(vita.Run(Vita3K.RemoveArguments(id)));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            StatusText = $"Couldn't remove {tile.Game.Title} from Vita3K: {e.Message}";
            return;
        }
        StatusText = Vita3K.HasGame(vita.InstallFolder, id)
            ? $"Vita3K did not remove {tile.Game.Title}."
            : $"Removed {tile.Game.Title} from Vita3K and freed {size / 1048576.0:N0} MB. It stays in your library and installs again when you next play it.";
    }

    /// <summary>True when the selected game can be played with a friend over the network.</summary>
    public bool CanPlayWithFriend => _services is not null && Detail?.Tile is { } t && _services.Launcher.CanNetplay(t.Game);

    /// <summary>Play with a friend: hosts the selected game, or joins a friend who is hosting it.</summary>
    [RelayCommand]
    private async Task PlayWithFriend()
    {
        if (_services is null || Detail?.Tile is not { } tile || AskNetplay is null || IsPlaying)
            return;
        if (!_services.Launcher.CanNetplay(tile.Game))
        {
            StatusText = "Playing with a friend works with games that run in RetroArch.";
            return;
        }
        if (await AskNetplay(tile) is { } netplay)
            await LaunchAsync(tile, null, netplay);
    }

    private async Task LaunchAsync(GameTileViewModel? tile, SaveState? state, Netplay? netplay = null)
    {
        if (_services is null || tile is null || IsPlaying)
            return;
        if (!tile.IsAvailable)
        {
            StatusText = $"The drive that holds {tile.Title} is not connected.";
            return;
        }

        try
        {
            IsPlaying = true;
            _services.Metadata.IsPaused = true;
            // A magazine or book opens in a window over this one, so the library stays where it is.
            var reading = tile.Platform is { IsReading: true };
            StatusText = tile.Platform is { IsRead: true } ? $"Reading {tile.Title}…" : $"Playing {tile.Title}…";
            if (!reading)
                GameStarting?.Invoke(this, EventArgs.Empty);
            var result = await _services.Launcher.PlayAsync(tile.Game, state, default, new Progress<string>(s => StatusText = s), netplay);
            StatusText = result.Note ?? (result.Duration.TotalSeconds > 5
                ? $"Played {tile.Title} for {AppServices.FormatPlayTime((long)result.Duration.TotalSeconds)} in {result.Emulator}."
                : $"{result.Emulator} closed straight away. Check the core and any BIOS files it needs.");
        }
        catch (MissingPartsException ex)
        {
            StatusText = ex.Message;
            if (AskToGetMissingParts is { } ask)
                await ask(ex);
        }
        catch (LaunchException ex)
        {
            StatusText = ex.Message;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.IO.IOException or InvalidOperationException)
        {
            StatusText = $"Couldn't start the emulator: {ex.Message}";
        }
        finally
        {
            IsPlaying = false;
            _services.Metadata.IsPaused = false;
            if (tile.Platform is not { IsReading: true })
                GameEnded?.Invoke(this, EventArgs.Empty);
        }

        if (_services.Db.GetGame(tile.Game.Id) is { } updated)
            tile.Refresh(updated);
        // A game started with Continue may not be on the page that is open.
        if (ReferenceEquals(_tileById.GetValueOrDefault(tile.Game.Id), tile))
            Select(tile);
        _services.SyncInBackground();
        await RefreshContinueAsync();
    }

    [RelayCommand]
    private void ToggleFavourite()
    {
        if (_services is null || Detail?.Tile is not { } tile)
            return;
        var fav = !tile.IsFavourite;
        _services.Db.SetFavourite(tile.Game.Id, fav);
        if (_services.Db.GetGame(tile.Game.Id) is { } updated)
            tile.Refresh(updated);
        StatusText = fav ? $"Added {tile.Title} to Favourites." : $"Removed {tile.Title} from Favourites.";
    }

    [RelayCommand]
    private void ImportRoms() => ImportRequested?.Invoke(this, ImportKind.Roms);

    [RelayCommand]
    private void ImportMame() => ImportRequested?.Invoke(this, ImportKind.Mame);

    [RelayCommand]
    private void ImportC64Dreams() => ImportRequested?.Invoke(this, ImportKind.C64Dreams);

    [RelayCommand]
    private void ImportExoDos() => ImportRequested?.Invoke(this, ImportKind.ExoDos);

    [RelayCommand]
    private void OpenSettings() => SettingsRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Tells the user what a game's program needs that isn't on this PC, and offers the page to get it from.</summary>
    public Func<MissingPartsException, Task>? AskToGetMissingParts { get; set; }

    /// <summary>Asks the window to show the Summary screen of play statistics.</summary>
    public event EventHandler? SummaryRequested;

    [RelayCommand]
    private void OpenSummary() => SummaryRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Asks the window to show Version Compare for a game and its other versions.</summary>
    public event EventHandler<(GameRecord Game, IReadOnlyList<GameRecord> Others)>? CompareRequested;

    /// <summary>Opens Version Compare for the game showing: every version of it in the library, side by side.</summary>
    [RelayCommand]
    private void CompareVersions()
    {
        if (Detail is { HasAlsoOn: true } detail)
            CompareRequested?.Invoke(this, (detail.Tile.Game, detail.AlsoOn.Select(t => t.Game).ToList()));
    }

    public event EventHandler? JourneysRequested;

    /// <summary>Opens Journeys: guided tours through the user's own games.</summary>
    [RelayCommand]
    private void OpenJourneys() => JourneysRequested?.Invoke(this, EventArgs.Empty);

    public event EventHandler? PublishersRequested;

    /// <summary>Opens Publisher Spotlight: the famous publishers, their best-known games and what they scored.</summary>
    [RelayCommand]
    private void OpenPublishers() => PublishersRequested?.Invoke(this, EventArgs.Empty);

    public event EventHandler? SmartFixRequested;

    /// <summary>Opens Smart Fix: the library's problems, and the ones that can be fixed in a batch.</summary>
    [RelayCommand]
    private void OpenSmartFix() => SmartFixRequested?.Invoke(this, EventArgs.Empty);

    public event EventHandler? AskRequested;

    /// <summary>Opens or closes the Virtual Assistant: questions about the collection in plain words.</summary>
    [RelayCommand]
    private void OpenAsk() => AskRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void OpenBigScreen() => BigScreenRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void OpenGameSettings()
    {
        if (_services is not null && Detail?.Tile is { } tile)
            GameSettingsRequested?.Invoke(this, new GameSettingsViewModel(_services, tile.Game));
    }

    public event EventHandler<GameRecord>? CompanionRequested;

    /// <summary>Opens the Game Companion for the game on the card: its controls, how it starts, the user's notes and manual.</summary>
    [RelayCommand]
    private void OpenCompanion()
    {
        if (_services is not null && Detail?.Tile is { } tile && tile.Platform is not { IsReading: true })
            CompanionRequested?.Invoke(this, tile.Game);
    }

    [RelayCommand]
    private void EditGame()
    {
        if (_services is not null && Detail?.Tile is { } tile)
            GameEditRequested?.Invoke(this, new GameEditViewModel(_services, tile.Game));
    }

    /// <summary>After a game was edited by hand: its tile and card show the new details and pictures.</summary>
    public async Task GameEditedAsync()
    {
        if (_services is null || Detail?.Tile is not { } tile)
            return;
        if (_services.Db.GetGame(tile.Game.Id) is { } updated)
            tile.Refresh(updated);
        Select(tile);
        StatusText = $"{tile.Title} was updated.";
        // The genre, decade and player lists count the game under what it says now.
        await RefreshFiltersAsync();
    }

    /// <summary>After a game's settings change, show the emulator and states it now uses.</summary>
    public void GameSettingsChanged()
    {
        if (Detail?.Tile is { } tile)
            Select(tile);
    }

    /// <summary>After an import or a settings change.</summary>
    public async Task LibraryChangedAsync()
    {
        await RefreshPlatformsAsync();
        await RefreshFiltersAsync();
        await ReloadAsync();
        _services?.Metadata.Wake();
    }

    [RelayCommand]
    private async Task InstallUpdateAsync()
    {
        if (_services?.Updates is not { } updates)
            return;
        UpdateVersion = null;
        await Program.InstallUpdateAsync(updates);
    }

    /// <summary>Called once the window is visible; failures are non-fatal.</summary>
    public async Task CheckForUpdatesAsync()
    {
        if (_services is { } services)
        {
            // A newer MAME, or a MAME updated since the arcade sets were checked, gets one line in the status bar.
            await Task.Run(() => services.CheckLatestMameAsync());
            if (await Task.Run(services.MameNotice) is { } notice)
                Dispatcher.UIThread.Post(() => StatusText = notice);
        }
    }
}

/// <summary>What a click on a game does to the games already picked.</summary>
public enum SelectMode
{
    /// <summary>This game alone.</summary>
    One,

    /// <summary>Ctrl: add this game, or take it out.</summary>
    Toggle,

    /// <summary>Shift: every game from the last one picked to this one.</summary>
    Range,
}
