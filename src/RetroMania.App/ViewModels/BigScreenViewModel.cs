using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mania.Common.Ai;
using RetroMania.App.Services;
using RetroMania.Core.Ai;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Library;
using RetroMania.Core.Lists;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

/// <summary>A tab along the top of Big Screen: Home, Favourites, Game Lists, Journeys, or a machine or store.</summary>
public sealed partial class BigScreenTab(string name, string? platformId) : ViewModelBase
{
    public string Name { get; } = name;
    public string? PlatformId { get; } = platformId;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>A horizontal row of games.</summary>
public sealed partial class Shelf(string title, IReadOnlyList<GameTileViewModel> games, string? note = null) : ViewModelBase
{
    public string Title { get; } = title;

    /// <summary>A line about the row: how far through a journey the user is, or what Gaming Ideas goes by.</summary>
    public string? Note { get; } = note;
    public bool HasNote => !string.IsNullOrEmpty(Note);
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

    /// <summary>The save state this entry carries on from, when it is one: Y deletes it.</summary>
    public SaveState? State { get; init; }

    /// <summary>Y was pressed once: the entry asks for it again before the save is deleted.</summary>
    public bool Armed { get; init; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>
/// Big Screen: the full-screen, controller-first view for playing on a TV. One game fills the top
/// of the screen; shelves of games sit below. Left and right move along a shelf, up and down between
/// shelves, the shoulder buttons change tab, A plays, X shows details and save states, Y toggles
/// favourite, Start opens the menu. It follows the desktop view: store games not on this PC are left out, a
/// game on several machines is one tile whose versions are switched in its details, and game lists, journeys
/// and the Virtual Assistant are here too.
/// </summary>
public sealed partial class BigScreenViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _detailCts;

    public BigScreenViewModel(AppServices services)
    {
        _services = services;
        foreach (var tab in BigScreenShelves.Tabs(services.Db))
            Tabs.Add(new BigScreenTab(tab.Name, tab.Id));
        BuildMenu();
    }

    /// <summary>The menu, with the game played last first so one press carries on with it.</summary>
    private void BuildMenu()
    {
        MenuEntries.Clear();
        ContinueOffer? offer = null;
        try
        {
            offer = ContinuePlaying.Find(_services.Db, _services.Launcher.GetSaveStates);
        }
        catch (Exception e) when (e is System.IO.IOException or Microsoft.Data.Sqlite.SqliteException)
        {
        }
        if (offer is not null)
        {
            var from = offer.State is { } s ? $" · from {s.Label}, {s.SavedAt:d MMM, HH:mm}" : "";
            MenuEntries.Add(new MenuEntry(offer.Label + from, () =>
            {
                IsMenuOpen = false;
                var tile = new GameTileViewModel(offer.Game, PlatformCatalog.Find(offer.Game.PlatformId), _services.IsAvailable(offer.Game));
                _ = PlayAsync(tile, offer.State);
            }));
        }
        MenuEntries.Add(new MenuEntry("Virtual Assistant: ask about your games", OpenAsk));
        try
        {
            var challenges = _services.WeeklyChallenges();
            if (challenges.Count > 0)
            {
                MenuEntries.Add(new MenuEntry(Challenges.Summary(challenges), () =>
                {
                    IsMenuOpen = false;
                    Message = string.Join("   ·   ", challenges.Select(c => (c.IsMet ? "✓ " : "") + c.Name + (c.IsMet ? "" : $" ({c.Progress})")));
                }));
            }
        }
        catch (Exception e) when (e is System.IO.IOException or Microsoft.Data.Sqlite.SqliteException)
        {
        }
        MenuEntries.Add(new MenuEntry("Back to the desktop view", () => CloseRequested?.Invoke(this, false)));
        MenuEntries.Add(new MenuEntry("Quit Retro Mania", () => CloseRequested?.Invoke(this, true)));
    }

    public ObservableCollection<BigScreenTab> Tabs { get; } = [];
    public ObservableCollection<Shelf> Shelves { get; } = [];
    public ObservableCollection<MenuEntry> MenuEntries { get; } = [];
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
        var specs = await Task.Run(() => BigScreenShelves.Build(db, tab.PlatformId), cts.Token);
        if (cts.IsCancellationRequested)
            return;

        Shelves.Clear();
        _extraShelf = null;
        foreach (var spec in specs)
            Shelves.Add(new Shelf(spec.Title, spec.Games.Select(Tile).ToList(), spec.Note));
        IsEmpty = Shelves.Count == 0;
        ShelfIndex = 0;
        Focus();
    }

    /// <summary>A tile for a game and its other versions; the first is the one on show.</summary>
    private GameTileViewModel Tile(IReadOnlyList<GameRecord> versions)
    {
        var g = versions[0];
        var tile = new GameTileViewModel(g, PlatformCatalog.Find(g.PlatformId), _services.IsAvailable(g)) { IsFavourite = g.IsFavourite };
        tile.SetVersions(versions);
        return tile;
    }

    /// <summary>The shelf put at the top by the Virtual Assistant or by "games like this"; a new one replaces it.</summary>
    private Shelf? _extraShelf;

    private void ShowExtraShelf(string title, IReadOnlyList<GameRecord> games)
    {
        if (_extraShelf is not null)
            Shelves.Remove(_extraShelf);
        _extraShelf = new Shelf(title, GameVersions.Group(games).Select(Tile).ToList());
        Shelves.Insert(0, _extraShelf);
        IsEmpty = false;
        ShelfIndex = 0;
        Focus();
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
        if (IsAskOpen)
        {
            // While the AI is answering only Back does anything: it gives up waiting.
            if (!AskBusy)
                NavigateList(button, AskEntries, ref _askIndex, CloseAsk);
            else if (button is PadButton.B)
                CloseAsk();
            return;
        }
        if (IsDetailsOpen)
        {
            if (button is PadButton.Y)
                DeleteSelectedState();
            else
            {
                Disarm();
                NavigateList(button, StateEntries, ref _stateIndex, () => IsDetailsOpen = false);
            }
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
        BuildMenu();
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
        HasSaveStates = states.Count > 0;
        StateEntries.Add(new MenuEntry(states.Count > 0 ? "Play from the start" : "Play", () => _ = PlayAsync(null)));
        // Few enough choices to fit the panel: a game with other versions shows fewer of its saves.
        foreach (var s in states.Take(tile.HasVersions ? 4 : 7))
        {
            var state = s;
            StateEntries.Add(StateEntry(state, false));
        }
        // The game's other versions: the same game on another machine, or another copy on this one.
        if (tile.HasVersions)
        {
            var versions = tile.Versions;
            var labels = GameVersions.Labels(versions.Select(v => (v, _services.Db.GetFiles(v.Id).FirstOrDefault()?.RelativePath)).ToList());
            for (var i = 0; i < versions.Count; i++)
            {
                var version = versions[i];
                if (version.Id != tile.Game.Id && StateEntries.Count < 9)
                    StateEntries.Add(new MenuEntry($"Switch to {labels[i]}", () => SwitchVersion(tile, version)));
            }
        }
        if (_services.Launcher.CanNetplay(tile.Game))
        {
            // Hosting needs no typing, so it works from a pad; joining is done in the desktop view.
            var at = Netplay.LocalAddresses().FirstOrDefault();
            StateEntries.Add(new MenuEntry("Host for a friend" + (at is null ? "" : $" · your address is {at}"), () => _ = PlayAsync(tile, null, new Netplay(true))));
        }
        StateEntries.Add(new MenuEntry("Show games like this", () => ShowSimilar(tile)));
        _stateIndex = 0;
        Select(StateEntries, 0);
        IsDetailsOpen = true;
    }

    [ObservableProperty]
    public partial bool HasSaveStates { get; set; }

    private MenuEntry StateEntry(SaveState state, bool armed) =>
        new(armed ? $"Press Y again to delete {state.Label} · {state.SavedAt:d MMM, HH:mm}" : $"Continue from {state.Label} · {state.SavedAt:d MMM, HH:mm}",
            () => _ = PlayAsync(state))
        { State = state, Armed = armed, IsSelected = armed };

    /// <summary>Takes back a first press of Y, when anything else is pressed.</summary>
    private void Disarm()
    {
        for (var i = 0; i < StateEntries.Count; i++)
        {
            if (StateEntries[i] is { Armed: true, State: { } state })
            {
                StateEntries[i] = StateEntry(state, false);
                StateEntries[i].IsSelected = i == _stateIndex;
            }
        }
    }

    /// <summary>
    /// Y on a save state: the first press asks for a second, the second sends the save and its picture to the
    /// Recycle Bin and takes it off the list.
    /// </summary>
    private void DeleteSelectedState()
    {
        if (_stateIndex < 0 || _stateIndex >= StateEntries.Count || StateEntries[_stateIndex] is not { State: { } state } entry)
            return;
        if (!entry.Armed)
        {
            StateEntries[_stateIndex] = StateEntry(state, true);
            return;
        }
        try
        {
            foreach (var file in GameLauncher.FilesOf(state))
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Disarm();
            return;
        }
        // The list is built again without it; the highlight stays where it was.
        var at = _stateIndex;
        OpenDetails();
        _stateIndex = Math.Clamp(at, 0, StateEntries.Count - 1);
        Select(StateEntries, _stateIndex);
    }

    /// <summary>Puts another version of the game on show, so Play starts that one, and shows its details.</summary>
    private void SwitchVersion(GameTileViewModel tile, GameRecord version)
    {
        if (_services.Db.GetGame(version.Id) is not { } fresh)
            return;
        tile.Switch(fresh, PlatformCatalog.Find(fresh.PlatformId), _services.IsAvailable(fresh));
        Message = $"Now showing {tile.Title} for {tile.PlatformName}";
        // The new version's art and details replace the old one's at once, then its own choices are listed.
        Hero = new GameDetailViewModel(tile, [], null, null, _services);
        Focus();
        OpenDetails();
    }

    /// <summary>A shelf of games like this one, at the top of the tab.</summary>
    private void ShowSimilar(GameTileViewModel tile)
    {
        IsDetailsOpen = false;
        var alike = _services.Db.GetSimilarGames(tile.Game, 20).Where(g => g.Tags != RetroMania.Core.Stores.StoreLibrary.NotInstalled).ToList();
        if (alike.Count == 0)
        {
            Message = $"Nothing else in your library is much like {tile.Title}.";
            return;
        }
        ShowExtraShelf($"Games like {tile.Title}", alike);
    }

    // ---------- The Virtual Assistant ----------

    private readonly List<AskTurn> _askHistory = [];
    private CancellationTokenSource? _asking;
    private int _askIndex;

    /// <summary>Questions to pick with the pad; with a keyboard any question can be typed.</summary>
    public ObservableCollection<MenuEntry> AskEntries { get; } = [];

    [ObservableProperty]
    public partial bool IsAskOpen { get; set; }

    [ObservableProperty]
    public partial bool AskBusy { get; set; }

    /// <summary>A question typed on a keyboard.</summary>
    [ObservableProperty]
    public partial string AskText { get; set; } = "";

    /// <summary>What the assistant said last when it had no games to show, or why it couldn't answer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAskReply))]
    public partial string AskReply { get; set; } = "";

    public bool HasAskReply => AskReply.Length > 0;

    private void OpenAsk()
    {
        IsMenuOpen = false;
        AskReply = "";
        AskText = "";
        BuildAskEntries();
        IsAskOpen = true;
    }

    private void CloseAsk()
    {
        _asking?.Cancel();
        _services.Voice.StopSpeaking();
        IsAskOpen = false;
    }

    private void BuildAskEntries()
    {
        AskEntries.Clear();
        void Add(string question) => AskEntries.Add(new MenuEntry(question, () => _ = AskAsync(question)));
        // With a voice chosen in Settings, a question can be spoken: no keyboard needed.
        if (_services.Voice.Mode != VoiceMode.Off)
            AskEntries.Add(new MenuEntry("Speak a question", () => _ = AskAloudAsync()));
        // After an answer, the quickest follow-ups come first.
        if (_askHistory.Count > 0)
        {
            Add("Which of those haven't I played?");
            Add("Which of those are for two players?");
            AskEntries.Add(new MenuEntry("Start a new conversation", () =>
            {
                _askHistory.Clear();
                AskReply = "";
                BuildAskEntries();
            }));
        }
        foreach (var question in AskViewModel.Ideas)
            Add(question);
        _askIndex = 0;
        Select(AskEntries, 0);
    }

    /// <summary>Enter on a keyboard: asks what was typed, or the question picked when nothing was.</summary>
    public void AskTyped()
    {
        if (AskBusy)
            return;
        if (!string.IsNullOrWhiteSpace(AskText))
            _ = AskAsync(AskText.Trim());
        else if (_askIndex < AskEntries.Count)
            AskEntries[_askIndex].Run();
    }

    /// <summary>Hears a question from the microphone and asks it.</summary>
    private async Task AskAloudAsync()
    {
        if (AskBusy)
            return;
        AskBusy = true;
        AskReply = "Listening… ask your question, then stop talking.";
        var cts = _asking = new CancellationTokenSource();
        var words = "";
        try
        {
            words = await Task.Run(() => _services.Voice.ListenAsync(cts.Token), cts.Token);
            AskReply = words.Length == 0 ? "I didn't hear anything. Choose Speak a question to try again." : "";
        }
        catch (Exception e) when (e is VoiceException or AiChatException)
        {
            AskReply = e.Message;
        }
        catch (OperationCanceledException)
        {
            AskReply = "";
        }
        finally
        {
            AskBusy = false;
        }
        if (words.Length > 0)
            await AskAsync(words);
    }

    private async Task AskAsync(string question)
    {
        if (AskBusy)
            return;
        _services.Voice.StopSpeaking();
        AskBusy = true;
        AskReply = "";
        var cts = _asking = new CancellationTokenSource();
        try
        {
            var ai = _services.AiJson();
            AiUsage.Begin(AiUsage.Assistant);
            var context = await Task.Run(_services.ListContext, cts.Token);
            var answer = await LibraryAsk.AskAsync(ai, _services.Db, question, context, _askHistory, cts.Token);
            if (answer.Problem is not null)
            {
                // Looking into a problem means reading and choosing changes: that is done at the desk.
                AskText = "";
                AskReply = "I can look into a problem with a game from the Virtual Assistant in the desktop view: leave Big Screen and ask me there.";
                _ = _services.Voice.SpeakAsync(AskReply);
                BuildAskEntries();
                return;
            }
            if (answer.Turn is { } turn)
                _askHistory.Add(turn);
            AskText = "";
            _ = _services.Voice.SpeakAsync(answer.Text);
            var games = answer.Games.Where(g => g.Tags != RetroMania.Core.Stores.StoreLibrary.NotInstalled).ToList();
            if (games.Count == 0)
            {
                // Nothing to show on a shelf: the answer stays in the panel, with the follow-ups to pick from.
                AskReply = answer.Text;
                BuildAskEntries();
                return;
            }
            IsAskOpen = false;
            ShowExtraShelf(answer.Text, games);
        }
        catch (Exception e) when (e is AiChatException or ListWriterException)
        {
            AskReply = e.Message;
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            AskBusy = false;
        }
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

    private Task PlayAsync(SaveState? state) => CurrentGame is { } tile ? PlayAsync(tile, state) : Task.CompletedTask;

    private async Task PlayAsync(GameTileViewModel tile, SaveState? state, Netplay? netplay = null)
    {
        if (IsPlaying)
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
            var result = await _services.Launcher.PlayAsync(tile.Game, state, default, new Progress<string>(s => Message = s), netplay);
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
        _services.SyncInBackground();
        Dispatcher.UIThread.Post(Focus);
    }
}
