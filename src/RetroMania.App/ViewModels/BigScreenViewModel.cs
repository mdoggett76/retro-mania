using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

/// <summary>A tab along the top of Big Screen: Home, Favourites or a platform.</summary>
public sealed partial class BigScreenTab(string name, string? platformId) : ViewModelBase
{
    public string Name { get; } = name;
    public string? PlatformId { get; } = platformId;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>A horizontal row of games.</summary>
public sealed partial class Shelf(string title, IReadOnlyList<GameTileViewModel> games) : ViewModelBase
{
    public string Title { get; } = title;
    public ObservableCollection<GameTileViewModel> Games { get; } = new(games);

    /// <summary>The game this shelf remembers as selected, so moving up and down returns to it.</summary>
    public int Position { get; set; }

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }
}

/// <summary>An entry in Big Screen's Start menu or a save state in the details panel.</summary>
public sealed partial class MenuEntry(string label, Action run) : ViewModelBase
{
    public string Label { get; } = label;
    public Action Run { get; } = run;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>
/// Big Screen: the full-screen, controller-first view for playing on a TV. One game fills the top
/// of the screen; shelves of games sit below. Left and right move along a shelf, up and down between
/// shelves, the shoulder buttons change tab, A plays, X shows details and save states, Y toggles
/// favourite, Start opens the menu.
/// </summary>
public sealed partial class BigScreenViewModel : ViewModelBase
{
    private const int ShelfSize = 40;
    private readonly AppServices _services;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _detailCts;

    public BigScreenViewModel(AppServices services)
    {
        _services = services;
        Tabs.Add(new BigScreenTab("Home", null));
        Tabs.Add(new BigScreenTab("Favourites", "*favourites"));
        var counts = services.Db.GetPlatformCounts().ToDictionary(c => c.PlatformId, c => c.Games);
        foreach (var p in PlatformCatalog.All.Where(p => counts.GetValueOrDefault(p.Id) > 0))
            Tabs.Add(new BigScreenTab(p.Name, p.Id));
        MenuEntries =
        [
            new MenuEntry("Back to the desktop view", () => CloseRequested?.Invoke(this, false)),
            new MenuEntry("Quit Retro Mania", () => CloseRequested?.Invoke(this, true)),
        ];
    }

    public ObservableCollection<BigScreenTab> Tabs { get; } = [];
    public ObservableCollection<Shelf> Shelves { get; } = [];
    public IReadOnlyList<MenuEntry> MenuEntries { get; }
    public ObservableCollection<MenuEntry> StateEntries { get; } = [];

    /// <summary>Raised to leave Big Screen; true also quits the app.</summary>
    public event EventHandler<bool>? CloseRequested;

    /// <summary>Raised when the current shelf or game changes, so the view can scroll to it.</summary>
    public event EventHandler? FocusMoved;

    public event EventHandler? GameStarting;
    public event EventHandler? GameEnded;

    [ObservableProperty]
    public partial int TabIndex { get; set; }

    [ObservableProperty]
    public partial int ShelfIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHero))]
    public partial GameDetailViewModel? Hero { get; set; }

    public bool HasHero => Hero is not null;

    [ObservableProperty]
    public partial bool IsMenuOpen { get; set; }

    [ObservableProperty]
    public partial bool IsDetailsOpen { get; set; }

    [ObservableProperty]
    public partial bool IsPlaying { get; set; }

    [ObservableProperty]
    public partial string Message { get; set; } = "";

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    private int _menuIndex;
    private int _stateIndex;

    public Shelf? CurrentShelf => ShelfIndex >= 0 && ShelfIndex < Shelves.Count ? Shelves[ShelfIndex] : null;
    public GameTileViewModel? CurrentGame => CurrentShelf is { } s && s.Position < s.Games.Count ? s.Games[s.Position] : null;

    public string PadStatus => _services.Controllers.Pads.Count switch
    {
        0 => "No controller",
        1 => "Player 1 ready",
        var n => $"{n} players ready",
    };

    public void RefreshPadStatus() => OnPropertyChanged(nameof(PadStatus));

    public Task StartAsync() => ShowTabAsync(0);

    private async Task ShowTabAsync(int index)
    {
        index = Math.Clamp(index, 0, Tabs.Count - 1);
        for (var i = 0; i < Tabs.Count; i++)
            Tabs[i].IsSelected = i == index;
        TabIndex = index;
        var tab = Tabs[index];

        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        var db = _services.Db;
        var specs = await Task.Run(() => BuildShelves(db, tab), cts.Token);
        if (cts.IsCancellationRequested)
            return;

        Shelves.Clear();
        foreach (var (title, games) in specs)
        {
            var tiles = games.Select(g => new GameTileViewModel(g, PlatformCatalog.Find(g.PlatformId), _services.IsAvailable(g))
            {
                IsFavourite = g.IsFavourite,
            }).ToList();
            Shelves.Add(new Shelf(title, tiles));
        }
        IsEmpty = Shelves.Count == 0;
        ShelfIndex = 0;
        Focus();
    }

    /// <summary>Which shelves a tab shows. Runs off the UI thread.</summary>
    private static List<(string Title, IReadOnlyList<GameRecord> Games)> BuildShelves(LibraryDatabase db, BigScreenTab tab)
    {
        var shelves = new List<(string, IReadOnlyList<GameRecord>)>();
        void Add(string title, GameQuery q)
        {
            // A library often holds the same game from several regions: show each title once.
            IReadOnlyList<GameRecord> games = db.QueryGames(q.Limit < 1000 ? q with { Limit = q.Limit * 3 } : q)
                .DistinctBy(g => (g.PlatformId, g.Title))
                .Take(q.Limit)
                .ToList();
            if (games.Count > 0)
                shelves.Add((title, games));
        }

        if (tab.PlatformId == "*favourites")
        {
            Add("Favourites", new GameQuery(Section: LibrarySection.Favourites, Limit: 2000));
            return shelves;
        }
        var platform = tab.PlatformId;
        Add("Continue playing", new GameQuery(PlatformId: platform, Section: LibrarySection.RecentlyPlayed, Limit: 20));
        Add("Favourites", new GameQuery(PlatformId: platform, Section: LibrarySection.Favourites, Limit: ShelfSize));
        Add("Best rated", new GameQuery(PlatformId: platform, Sort: GameSort.Rating, Limit: ShelfSize));
        if (platform is null)
        {
            Add("Recently added", new GameQuery(Sort: GameSort.RecentlyAdded, Limit: ShelfSize));
            // One shelf per platform, best rated first.
            var counts = db.GetPlatformCounts().ToDictionary(c => c.PlatformId, c => c.Games);
            foreach (var p in PlatformCatalog.All.Where(p => counts.GetValueOrDefault(p.Id) > 0))
                Add(p.Name, new GameQuery(PlatformId: p.Id, Sort: GameSort.Rating, Limit: ShelfSize));
        }
        else
        {
            // The platform's biggest genres, then everything A to Z.
            foreach (var genre in db.GetCategories("genre", platform).OrderByDescending(c => c.Games).Take(8))
                Add(genre.Name, new GameQuery(PlatformId: platform, Sort: GameSort.Rating, Limit: ShelfSize, CategoryIds: [genre.Id]));
            Add("All games A to Z", new GameQuery(PlatformId: platform, Limit: 200_000));
        }
        return shelves;
    }

    private void Focus()
    {
        for (var i = 0; i < Shelves.Count; i++)
        {
            var shelf = Shelves[i];
            shelf.IsCurrent = i == ShelfIndex;
            for (var j = 0; j < shelf.Games.Count; j++)
                shelf.Games[j].IsSelected = i == ShelfIndex && j == shelf.Position;
        }
        OnPropertyChanged(nameof(CurrentShelf));
        OnPropertyChanged(nameof(CurrentGame));
        FocusMoved?.Invoke(this, EventArgs.Empty);
        _ = ShowHeroAsync(CurrentGame);
    }

    /// <summary>Shows the game's art and details once the selection has rested for a moment, so fast scrolling stays smooth.</summary>
    private async Task ShowHeroAsync(GameTileViewModel? tile)
    {
        _detailCts?.Cancel();
        var cts = _detailCts = new CancellationTokenSource();
        if (tile is null)
        {
            Hero = null;
            return;
        }
        try
        {
            await Task.Delay(120, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        string? emulator = null;
        try
        {
            emulator = await Task.Run(() => _services.Launcher.Describe(tile.Game), cts.Token);
        }
        catch (LaunchException ex)
        {
            emulator = ex.Message;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (cts.IsCancellationRequested)
            return;
        if (tile.Game.MetaState == MetadataState.Pending && _services.MetadataSettings.Enabled)
            _services.Metadata.Prioritise(tile.Game.Id);
        Hero = new GameDetailViewModel(tile, [], emulator, null, _services);
    }

    public void Navigate(PadButton button)
    {
        if (IsPlaying)
            return;
        Message = "";
        if (IsMenuOpen)
        {
            NavigateList(button, MenuEntries, ref _menuIndex, () => IsMenuOpen = false);
            return;
        }
        if (IsDetailsOpen)
        {
            if (StateEntries.Count > 0)
                NavigateList(button, StateEntries, ref _stateIndex, () => IsDetailsOpen = false);
            else if (button is PadButton.B or PadButton.X)
                IsDetailsOpen = false;
            else if (button is PadButton.A)
                _ = PlayAsync(null);
            return;
        }

        switch (button)
        {
            case PadButton.Left:
            case PadButton.Right:
                if (CurrentShelf is { } shelf && shelf.Games.Count > 0)
                {
                    var next = Math.Clamp(shelf.Position + (button == PadButton.Left ? -1 : 1), 0, shelf.Games.Count - 1);
                    if (next != shelf.Position)
                    {
                        shelf.Position = next;
                        Focus();
                    }
                }
                break;
            case PadButton.Up:
            case PadButton.Down:
                var target = Math.Clamp(ShelfIndex + (button == PadButton.Up ? -1 : 1), 0, Math.Max(0, Shelves.Count - 1));
                if (target != ShelfIndex)
                {
                    ShelfIndex = target;
                    Focus();
                }
                break;
            case PadButton.LeftShoulder:
            case PadButton.RightShoulder:
                var tab = Math.Clamp(TabIndex + (button == PadButton.LeftShoulder ? -1 : 1), 0, Tabs.Count - 1);
                if (tab != TabIndex)
                    _ = ShowTabAsync(tab);
                break;
            case PadButton.A:
                _ = PlayAsync(null);
                break;
            case PadButton.X:
                OpenDetails();
                break;
            case PadButton.Y:
                ToggleFavourite();
                break;
            case PadButton.Start:
            case PadButton.B when TabIndex == 0 && ShelfIndex == 0:
                _menuIndex = 0;
                Select(MenuEntries, 0);
                IsMenuOpen = true;
                break;
            case PadButton.B:
                // Back to the top: the first shelf, then Home.
                if (ShelfIndex > 0)
                {
                    ShelfIndex = 0;
                    Focus();
                }
                else if (TabIndex != 0)
                {
                    _ = ShowTabAsync(0);
                }
                break;
        }
    }

    private static void NavigateList(PadButton button, IReadOnlyList<MenuEntry> list, ref int index, Action close)
    {
        switch (button)
        {
            case PadButton.Up:
            case PadButton.Down:
                index = Math.Clamp(index + (button == PadButton.Up ? -1 : 1), 0, list.Count - 1);
                Select(list, index);
                break;
            case PadButton.A:
                list[index].Run();
                break;
            case PadButton.B:
            case PadButton.Start:
            case PadButton.X:
                close();
                break;
        }
    }

    private static void Select(IReadOnlyList<MenuEntry> list, int index)
    {
        for (var i = 0; i < list.Count; i++)
            list[i].IsSelected = i == index;
    }

    /// <summary>Picks a game with the mouse: makes it current, or plays it when it already is.</summary>
    [RelayCommand]
    private void Pick(GameTileViewModel? tile)
    {
        if (tile is null)
            return;
        for (var i = 0; i < Shelves.Count; i++)
        {
            var j = Shelves[i].Games.IndexOf(tile);
            if (j < 0)
                continue;
            if (i == ShelfIndex && j == Shelves[i].Position)
            {
                _ = PlayAsync(null);
                return;
            }
            ShelfIndex = i;
            Shelves[i].Position = j;
            Focus();
            return;
        }
    }

    [RelayCommand]
    private void SelectTab(BigScreenTab? tab)
    {
        if (tab is not null)
            _ = ShowTabAsync(Tabs.IndexOf(tab));
    }

    [RelayCommand]
    private void OpenMenu()
    {
        _menuIndex = 0;
        Select(MenuEntries, 0);
        IsMenuOpen = true;
    }

    [RelayCommand]
    private void RunEntry(MenuEntry? entry) => entry?.Run();

    [RelayCommand]
    private void Play() => _ = PlayAsync(null);

    [RelayCommand]
    private void OpenDetails()
    {
        if (CurrentGame is not { } tile)
            return;
        StateEntries.Clear();
        var states = _services.Launcher.GetSaveStates(tile.Game);
        foreach (var s in states.Take(8))
        {
            var state = s;
            StateEntries.Add(new MenuEntry($"{state.Label} · {state.SavedAt:d MMM, HH:mm}", () => _ = PlayAsync(state)));
        }
        if (StateEntries.Count > 0)
            StateEntries.Insert(0, new MenuEntry("Play from the start", () => _ = PlayAsync(null)));
        _stateIndex = 0;
        Select(StateEntries, 0);
        IsDetailsOpen = true;
    }

    [RelayCommand]
    private void ToggleFavourite()
    {
        if (CurrentGame is not { } tile)
            return;
        var fav = !tile.IsFavourite;
        _services.Db.SetFavourite(tile.Game.Id, fav);
        if (_services.Db.GetGame(tile.Game.Id) is { } updated)
            tile.Refresh(updated);
        Message = fav ? $"Added {tile.Title} to Favourites" : $"Removed {tile.Title} from Favourites";
    }

    private async Task PlayAsync(SaveState? state)
    {
        if (CurrentGame is not { } tile || IsPlaying)
            return;
        IsDetailsOpen = false;
        if (!tile.IsAvailable)
        {
            Message = $"The drive that holds {tile.Title} is not connected.";
            return;
        }
        IsPlaying = true;
        _services.Metadata.IsPaused = true;
        // A magazine or book opens in a window over this one.
        var reading = tile.Platform is { IsReading: true };
        if (!reading)
            GameStarting?.Invoke(this, EventArgs.Empty);
        try
        {
            var result = await _services.Launcher.PlayAsync(tile.Game, state, default, new Progress<string>(s => Message = s));
            Message = result.Note ?? (result.Duration.TotalSeconds > 5
                ? $"Played {tile.Title} for {AppServices.FormatPlayTime((long)result.Duration.TotalSeconds)}"
                : $"{result.Emulator} closed straight away. Check its setup in the desktop view.");
        }
        catch (LaunchException ex)
        {
            Message = ex.Message;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.IO.IOException or InvalidOperationException)
        {
            Message = $"Couldn't start the emulator: {ex.Message}";
        }
        finally
        {
            IsPlaying = false;
            _services.Metadata.IsPaused = false;
            if (!reading)
                GameEnded?.Invoke(this, EventArgs.Empty);
        }
        if (_services.Db.GetGame(tile.Game.Id) is { } updated)
            tile.Refresh(updated);
        Dispatcher.UIThread.Post(Focus);
    }
}
