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
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

public sealed record SectionItem(string Name, LibrarySection Section);

public sealed record PlatformNavItem(PlatformInfo Info, int Count)
{
    public string Name => Info.Name;
    public IBrush Accent { get; } = new SolidColorBrush(Color.Parse(Info.Accent)).ToImmutable();
    public string CountText => Count.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
}

public sealed record SortItem(string Name, GameSort Sort);

/// <summary>The main window: sidebar, featured game, and a virtualised grid over the whole library.</summary>
public partial class MainViewModel : ViewModelBase
{
    private readonly AppServices? _services;
    private List<GameTileViewModel> _tiles = [];
    private CancellationTokenSource? _reloadCts;
    private bool _suppressReload;

    /// <summary>Design-time and test constructor: no library behind it.</summary>
    public MainViewModel() : this(null) { }

    public MainViewModel(AppServices? services)
    {
        _services = services;
        VersionText = services?.Updates?.CurrentVersion is { } v ? $"v{v}" : "dev build";

        Sections =
        [
            new("Home", LibrarySection.All),
            new("Favourites", LibrarySection.Favourites),
            new("Recently played", LibrarySection.RecentlyPlayed),
        ];
        SortOptions =
        [
            new("A–Z", GameSort.Name),
            new("Year", GameSort.Year),
            new("Recently added", GameSort.RecentlyAdded),
            new("Most played", GameSort.MostPlayed),
        ];
        _suppressReload = true;
        SelectedSection = Sections[0];
        SelectedSort = SortOptions[0];
        _suppressReload = false;
    }

    public ObservableCollection<SectionItem> Sections { get; }
    public ObservableCollection<PlatformNavItem> Platforms { get; } = [];
    public ObservableCollection<SortItem> SortOptions { get; }
    public ObservableCollection<GameRowViewModel> Rows { get; } = [];
    public string VersionText { get; }

    /// <summary>Raised when the import wizard or settings should open; the view owns the windows.</summary>
    public event EventHandler? ImportRequested;
    public event EventHandler? SettingsRequested;

    /// <summary>Raised before a game starts and after it closes, so the view can hide and restore the window.</summary>
    public event EventHandler? GameStarting;
    public event EventHandler? GameEnded;

    [ObservableProperty]
    public partial SectionItem? SelectedSection { get; set; }

    [ObservableProperty]
    public partial PlatformNavItem? SelectedPlatform { get; set; }

    [ObservableProperty]
    public partial SortItem? SelectedSort { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PageTitle { get; set; } = "Home";

    [ObservableProperty]
    public partial string CountText { get; set; } = "";

    [ObservableProperty]
    public partial GameDetailViewModel? Detail { get; set; }

    [ObservableProperty]
    public partial bool IsLibraryEmpty { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool IsPlaying { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "Ready";

    [ObservableProperty]
    public partial string? UpdateVersion { get; set; }

    public int Columns { get; private set; } = 6;

    partial void OnSelectedSectionChanged(SectionItem? value)
    {
        if (value is null)
            return;
        _suppressReload = true;
        SelectedPlatform = null;
        _suppressReload = false;
        _ = ReloadAsync();
    }

    partial void OnSelectedPlatformChanged(PlatformNavItem? value)
    {
        if (value is null)
            return;
        _suppressReload = true;
        SelectedSection = null;
        _suppressReload = false;
        _ = ReloadAsync();
    }

    partial void OnSelectedSortChanged(SortItem? value) => _ = ReloadAsync();

    partial void OnSearchTextChanged(string value) => _ = ReloadAsync(debounce: true);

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
    public async Task InitialiseAsync()
    {
        if (_services is null)
            return;
        await RefreshPlatformsAsync();
        await ReloadAsync();
    }

    public async Task RefreshPlatformsAsync()
    {
        if (_services is null)
            return;
        var counts = await Task.Run(() =>
        {
            _services.Roots.Refresh();
            return _services.Db.GetPlatformCounts();
        });
        var byId = counts.ToDictionary(c => c.PlatformId, c => c.Games);
        var selectedId = SelectedPlatform?.Info.Id;

        _suppressReload = true;
        Platforms.Clear();
        foreach (var p in PlatformCatalog.All)
            if (byId.TryGetValue(p.Id, out var n) && n > 0)
                Platforms.Add(new PlatformNavItem(p, n));
        if (selectedId is not null)
            SelectedPlatform = Platforms.FirstOrDefault(p => p.Info.Id == selectedId);
        _suppressReload = false;

        IsLibraryEmpty = Platforms.Count == 0;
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

            var query = new GameQuery(
                PlatformId: SelectedPlatform?.Info.Id,
                Section: SelectedSection?.Section ?? LibrarySection.All,
                Search: SearchText,
                Limit: 200_000,
                Sort: SelectedSort?.Sort ?? GameSort.Name);

            PageTitle = string.IsNullOrWhiteSpace(SearchText)
                ? SelectedPlatform?.Name ?? SelectedSection?.Name ?? "Library"
                : "Search results";
            IsLoading = true;
            var services = _services;
            var (games, featured) = await Task.Run(() =>
            {
                var list = services.Db.QueryGames(query);
                var last = query.Section == LibrarySection.All && query.PlatformId is null && string.IsNullOrWhiteSpace(query.Search)
                    ? services.Db.GetLastPlayed()
                    : null;
                return (list, last);
            }, cts.Token);
            if (cts.IsCancellationRequested)
                return;

            var previous = Detail?.Tile.Game.Id;
            _tiles = games.Select(g => new GameTileViewModel(g, PlatformCatalog.Find(g.PlatformId), services.Roots.IsAvailable(g.PrimaryRootId))
            {
                IsFavourite = g.IsFavourite,
            }).ToList();
            BuildRows();
            CountText = _tiles.Count == 1 ? "1 game" : $"{_tiles.Count:N0} games";

            var select = _tiles.FirstOrDefault(t => t.Game.Id == previous)
                ?? (featured is not null ? _tiles.FirstOrDefault(t => t.Game.Id == featured.Id) : null)
                ?? _tiles.FirstOrDefault();
            Select(select);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (_reloadCts == cts)
                IsLoading = false;
        }
    }

    private void BuildRows()
    {
        Rows.Clear();
        for (var i = 0; i < _tiles.Count; i += Columns)
            Rows.Add(new GameRowViewModel(_tiles.GetRange(i, Math.Min(Columns, _tiles.Count - i))));
    }

    [RelayCommand]
    private void Select(GameTileViewModel? tile)
    {
        if (Detail?.Tile is { } old)
            old.IsSelected = false;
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
            if (tile.IsAvailable)
                location = string.Join(", ", _services.Launcher.ResolveFiles(tile.Game).Select(System.IO.Path.GetFileName));
        }
        catch (LaunchException ex)
        {
            emulator ??= ex.Message;
            location ??= tile.IsAvailable ? "File missing" : null;
        }
        Detail = new GameDetailViewModel(tile, states, emulator, location);
    }

    [RelayCommand]
    private Task Play(GameTileViewModel? tile) => LaunchAsync(tile ?? Detail?.Tile, null);

    [RelayCommand]
    private Task PlayState(SaveStateViewModel? state) =>
        state is null ? Task.CompletedTask : LaunchAsync(Detail?.Tile, state.Slot < 0 ? null : state.Slot);

    private async Task LaunchAsync(GameTileViewModel? tile, int? slot)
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
            StatusText = $"Playing {tile.Title}…";
            GameStarting?.Invoke(this, EventArgs.Empty);
            var result = await _services.Launcher.PlayAsync(tile.Game, slot);
            StatusText = result.Duration.TotalSeconds > 5
                ? $"Played {tile.Title} for {AppServices.FormatPlayTime((long)result.Duration.TotalSeconds)} in {result.Emulator}."
                : $"{result.Emulator} closed straight away. Check the core and any BIOS files it needs.";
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
            GameEnded?.Invoke(this, EventArgs.Empty);
        }

        if (_services.Db.GetGame(tile.Game.Id) is { } updated)
            tile.Refresh(updated);
        Select(tile);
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
    private void ImportRoms() => ImportRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void OpenSettings() => SettingsRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>After an import or a settings change.</summary>
    public async Task LibraryChangedAsync()
    {
        await RefreshPlatformsAsync();
        await ReloadAsync();
    }

    [RelayCommand]
    private void RestartToUpdate() => _services?.Updates?.ApplyAndRestart();

    /// <summary>Called once the window is visible; failures are non-fatal.</summary>
    public async Task CheckForUpdatesAsync()
    {
        if (_services?.Updates is not { IsInstalled: true } updates)
            return;
        try
        {
            var version = await updates.CheckAndDownloadAsync();
            Dispatcher.UIThread.Post(() => UpdateVersion = version);
        }
        catch (Exception ex)
        {
            Dispatcher.UIThread.Post(() => StatusText = $"Update check failed: {ex.Message}");
        }
    }
}
