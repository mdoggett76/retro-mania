using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Achievements;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;

namespace RetroMania.App.ViewModels;

public sealed class SaveStateViewModel(SaveState state)
{
    private Bitmap? _thumb;
    private bool _thumbLoaded;

    public SaveState State { get; } = state;
    public int Slot => State.Slot;
    public string Label => State.Label;
    public string When => State.SavedAt.ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture);

    /// <summary>Loaded on first use, decoded at thumbnail size.</summary>
    public Bitmap? Thumbnail
    {
        get
        {
            if (!_thumbLoaded)
            {
                _thumbLoaded = true;
                try
                {
                    if (State.ScreenshotPath is { } p)
                    {
                        using var fs = File.OpenRead(p);
                        _thumb = Bitmap.DecodeToWidth(fs, 160);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    _thumb = null;
                }
            }
            return _thumb;
        }
    }
}

/// <summary>A category chip on the featured panel, such as a genre or one of the user's own tags.</summary>
public sealed record CategoryChip(long Id, string Name, string Kind, bool IsUser);

/// <summary>The featured panel's content for the selected game.</summary>
public sealed partial class GameDetailViewModel : ViewModelBase
{
    private readonly AppServices? _services;

    /// <summary>While searching: which details of the game the search's words were found in, such as "Developer: Team Shinobi".</summary>
    public string SearchMatched { get; init; } = "";

    public bool HasSearchMatched => SearchMatched.Length > 0;

    public GameDetailViewModel(GameTileViewModel tile, IReadOnlyList<SaveState> states, string? emulator, string? location,
                               AppServices? services = null, bool fetching = false)
    {
        _services = services;
        Tile = tile;
        var g = tile.Game;
        Title = g.Title;

        var line = new List<string>();
        if (g.Year is { } y)
            line.Add(y.ToString(CultureInfo.InvariantCulture));
        line.Add(g.Chipset is { } chipset ? $"{tile.PlatformName} ({RetroMania.Core.Platforms.AmigaChipset.Label(chipset)})" : tile.PlatformName);
        if (!string.IsNullOrEmpty(g.Publisher))
            line.Add(g.Publisher!);
        if (!string.IsNullOrEmpty(g.Genre))
            line.Add(string.Join(", ", LibraryDatabase.SplitList(g.Genre).Take(2)));
        if (g.Players is { } p and > 0)
            line.Add(p == 1 ? "1 player" : $"1–{p} players");
        if (!string.IsNullOrEmpty(g.Region))
            line.Add(g.Region!);
        if (g.Rating is { } rating and > 0)
            line.Add($"Rated {rating}%");
        Details = string.Join(" · ", line);
        Tags = g.Tags ?? "";

        Description = !string.IsNullOrWhiteSpace(g.Description) ? g.Description!.ReplaceLineEndings(" ")
            : tile.Platform is { IsMusic: true } ? "Press Play to listen."
            : tile.Platform is { IsVideo: true } ? "Press Play to watch."
            : tile.Platform is { IsReading: true } ? "Press Read to open it."
            : g.MetaState == MetadataState.Pending && fetching ? "Looking up artwork and game info…"
            : g.MetaState == MetadataState.Skipped ? "Artwork downloads were cancelled before this game was looked up. It is looked up the next time Retro Mania starts, or now with the \"Look up media and game info\" button."
            : g.MetaState == MetadataState.NotFound ? "Retro Mania couldn't find this game online. Add your own tags with the + button."
            : g.MetaState == MetadataState.Pending ? "Artwork and game info will be fetched when \"Fetch artwork and game info\" is on in Settings."
            : services is { MetadataSettings.HasIgdb: false, MetadataSettings.HasScreenScraper: false }
                ? "No description yet. Add your IGDB or ScreenScraper details in Settings to fetch descriptions."
                : "No description found for this game.";

        Kicker = g.LastPlayed is { } lp && DateTime.TryParse(lp, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when)
            ? tile.Platform is { IsRead: true } ? $"LAST READ {Ago(when)}"
                : $"LAST PLAYED {Ago(when)} · {AppServices.FormatPlayTime(g.PlaySeconds).ToUpperInvariant()} IN TOTAL"
            : tile.Platform is { IsRead: true } ? "NOT READ YET" : "NOT PLAYED YET";

        EmulatorSummary = emulator ?? "No emulator set up";
        var notInstalled = tile.Platform is { IsStore: true } && g.Tags == RetroMania.Core.Stores.StoreLibrary.NotInstalled;
        PlayLabel = tile.Platform is { IsRead: true } ? "Read" : notInstalled ? "Install" : "Play";
        if (services is not null && tile.Platform is { IsStore: true })
        {
            StoreName = tile.Platform.Name;
            StoreActions = services.Stores.Actions(g);
            _storeState = services.Stores.State(g);
            // A download already under way is followed, so its progress shows without asking.
            if (_storeState is { Busy: true })
                _ = WatchStoreAsync(services, _cancel.Token);
        }
        SaveStateHint = emulator is null
            ? "Set up an emulator in Settings to play this game."
            : emulator switch
            {
                _ when emulator.StartsWith("RetroArch", StringComparison.Ordinal) =>
                    "None yet. While playing, press F2 to save and F4 to load. Saves show here with a screenshot.",
                "Dolphin" => "None yet. While playing, press Shift+F1 to save to slot 1 and F1 to load it. Saves show here.",
                "PCSX2" => "None yet. While playing, press F1 to save and F3 to load. Saves show here.",
                "MAME" => "None yet. While playing, press Shift+F7 then a number to save, and F7 then the number to load. Saves show here.",
                _ when tile.Platform is { Id: RetroMania.Core.Remakes.RemakeLibrary.PlatformId } =>
                    "This game keeps its own saves, in its folder or your Windows profile.",
                _ when tile.Platform is { IsMusic: true } or { IsVideo: true } => "Nothing to save here.",
                _ when tile.Platform is { IsReading: true } =>
                    "Nothing to save here. Retro Mania's reader opens at the page you were on.",
                _ when tile.Platform is { IsStore: true } =>
                    $"This game saves in its own way, and {tile.Platform.Name} keeps cloud saves where the game supports them.",
                _ => $"{emulator} keeps its own save states inside the game's package.",
            };
        Location = _storeState?.Describe(CultureInfo.CurrentCulture) ?? location ?? "Drive not connected";
        IsAvailable = tile.IsAvailable;
        SaveStates = new ObservableCollection<SaveStateViewModel>(states.ConvertAll(s => new SaveStateViewModel(s)));
        LoadCategories();
        if (services is not null)
        {
            _ = LoadArtAsync(services);
            _ = LoadSimilarAsync(services, _cancel.Token);
            if (services.HasRetroAchievements && RaConsoles.Id(g.PlatformId) is not null)
                _ = LoadAchievementsAsync(services, _cancel.Token);
            else if (g.PlatformId == RetroMania.Core.Stores.SteamStore.StoreId && g.Serial is { Length: > 0 })
                _ = LoadSteamAsync(services, _cancel.Token);
        }
    }

    // ---------- What the store's app can do ----------

    /// <summary>The store the game is from, for the store button's tooltip.</summary>
    public string StoreName { get; } = "";

    /// <summary>Install, uninstall, store page and the rest: whatever the store's own links allow for this game.</summary>
    public IReadOnlyList<RetroMania.Core.Stores.StoreAction> StoreActions { get; } = [];

    public bool HasStoreActions => StoreActions.Count > 0;

    public string StoreActionsTip => $"More from {StoreName}";

    private RetroMania.Core.Stores.StoreInstallState? _storeState;
    private bool _watching;

    /// <summary>Raised when the store has finished installing or removing the game, so the library is read again.</summary>
    public event EventHandler? StoreChanged;

    [RelayCommand]
    private void RunStoreAction(RetroMania.Core.Stores.StoreAction? action)
    {
        if (action is null || _services is null)
            return;
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo(action.Target) { UseShellExecute = true };
            if (action.Arguments is not null)
                start.Arguments = action.Arguments;
            System.Diagnostics.Process.Start(start)?.Dispose();
            StoreNote = "";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            StoreNote = $"{StoreName} didn't answer. Is its app installed?";
            return;
        }
        if (action.Changes)
            _ = WatchStoreAsync(_services, _cancel.Token);
    }

    /// <summary>Said under the buttons when the store's app couldn't be reached.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStoreNote))]
    public partial string StoreNote { get; set; } = "";

    public bool HasStoreNote => StoreNote.Length > 0;

    /// <summary>
    /// Follows the store's work on the game for up to two hours: shows how far a download has got, and says
    /// when the game has been installed or removed. Stops when another game is picked.
    /// </summary>
    private async Task WatchStoreAsync(AppServices services, CancellationToken ct)
    {
        if (_watching)
            return;
        _watching = true;
        try
        {
            var game = Tile.Game;
            var was = _storeState;
            var listed = game.Tags != RetroMania.Core.Stores.StoreLibrary.NotInstalled;
            for (var i = 0; i < 1800 && !ct.IsCancellationRequested; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(4), ct);
                var now = await Task.Run(() => services.Stores.State(game), ct);
                if (now is not null && now != was)
                {
                    was = now;
                    Location = now.Describe(CultureInfo.CurrentCulture);
                }
                // Stores that keep no state file are asked what is installed instead.
                var installed = now is not null ? now.Installed && !now.Busy
                    : i % 4 == 3 ? await Task.Run(() => services.Stores.Launch(game)?.Installed ?? listed, ct) : listed;
                if (installed != listed && now is not { Busy: true })
                {
                    StoreChanged?.Invoke(this, EventArgs.Empty);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _watching = false;
        }
    }

    // ---------- Similar games ----------

    /// <summary>Up to three games in the library most like this one, each shown with its box art and name.</summary>
    public ObservableCollection<GameTileViewModel> Similar { get; } = [];

    public bool HasSimilar => Similar.Count > 0;

    /// <summary>The same game on other machines in the library, each shown with its artwork and its machine's name.</summary>
    public ObservableCollection<GameTileViewModel> AlsoOn { get; } = [];

    public bool HasAlsoOn => AlsoOn.Count > 0;

    /// <summary>The versions joined into this game's tile, to pick the one on show and played. Empty for a game there is one of.</summary>
    public ObservableCollection<GameVersionChoice> Versions { get; } = [];

    public bool HasVersions => Versions.Count > 1;

    public string VersionsTip => $"Switch version: you have {Versions.Count} versions of this game";

    /// <summary>True when the side column has games to show: other versions of this one, or ones like it.</summary>
    public bool HasSideGames => HasSimilar || HasAlsoOn;

    private async Task LoadSimilarAsync(AppServices services, CancellationToken ct)
    {
        try
        {
            var game = Tile.Game;
            var joined = Tile.Versions;
            var (games, versions, labels) = await Task.Run(() =>
            {
                var files = joined.Select(v => (v, services.Db.GetFiles(v.Id).FirstOrDefault()?.RelativePath)).ToList();
                return (services.Db.GetSimilarGames(game), services.Db.GetAlsoOn(game), RetroMania.Core.Library.GameVersions.Labels(files));
            }, ct);
            if (ct.IsCancellationRequested)
                return;
            for (var i = 0; i < joined.Count; i++)
                Versions.Add(new GameVersionChoice(joined[i], labels[i], joined[i].Id == game.Id));
            OnPropertyChanged(nameof(HasVersions));
            OnPropertyChanged(nameof(VersionsTip));
            foreach (var g in versions)
                AlsoOn.Add(new GameTileViewModel(g, RetroMania.Core.Platforms.PlatformCatalog.Find(g.PlatformId), services.IsAvailable(g)));
            foreach (var g in games)
                Similar.Add(new GameTileViewModel(g, RetroMania.Core.Platforms.PlatformCatalog.Find(g.PlatformId), services.IsAvailable(g)));
            OnPropertyChanged(nameof(HasSimilar));
            OnPropertyChanged(nameof(HasAlsoOn));
            OnPropertyChanged(nameof(HasSideGames));
        }
        catch (Exception e) when (e is OperationCanceledException or Microsoft.Data.Sqlite.SqliteException)
        {
        }
    }

    // ---------- Steam's achievements and news ----------

    private static readonly Dictionary<string, (DateTime At, RetroMania.Core.Stores.SteamAchievements? Set, IReadOnlyList<RetroMania.Core.Stores.SteamNews> News, string? Note)> SteamAnswers = [];

    /// <summary>
    /// Fills the achievements box for a Steam game: the news needs nothing, the achievements need the user's
    /// Web API key from Settings. Answers are kept for ten minutes so going back to a game doesn't ask again.
    /// </summary>
    private async Task LoadSteamAsync(AppServices services, CancellationToken ct)
    {
        var game = Tile.Game;
        var app = game.Serial!;
        try
        {
            if (!SteamAnswers.TryGetValue(app, out var answer) || DateTime.UtcNow - answer.At > TimeSpan.FromMinutes(10))
            {
                // Wait a moment so running through the list doesn't ask Steam about every game passed.
                await Task.Delay(600, ct);
                IReadOnlyList<RetroMania.Core.Stores.SteamNews> news = [];
                try
                {
                    news = await RetroMania.Core.Stores.SteamStore.NewsAsync(services.Http, app, 3, ct);
                }
                catch (System.Net.Http.HttpRequestException)
                {
                }
                RetroMania.Core.Stores.SteamAchievements? set = null;
                string? note = null;
                var key = services.SteamApiKey;
                var account = services.Stores.Steam?.SignedInAccount();
                if (string.IsNullOrWhiteSpace(key))
                    note = "Add your Steam Web API key in Settings to see your achievements here.";
                else if (account is null)
                    note = "Sign in to Steam on this PC once, so Retro Mania knows whose achievements to show.";
                else
                {
                    try
                    {
                        set = await RetroMania.Core.Stores.SteamStore.AchievementsAsync(services.Http, key.Trim(), account, app, ct);
                    }
                    catch (System.Net.Http.HttpRequestException e)
                    {
                        note = "Steam's achievements could not be read: " + e.Message;
                    }
                }
                answer = (DateTime.UtcNow, set, news, note);
                SteamAnswers[app] = answer;
            }
            if (ct.IsCancellationRequested || (answer.Set is null && answer.News.Count == 0))
                return;
            var panel = new AchievementsViewModel(game.Title, app, answer.Set, answer.News, answer.Note, services.RetroAchievements);
            Achievements = panel;
            _ = panel.LoadPicturesAsync(ct);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or System.Text.Json.JsonException)
        {
        }
    }

    // ---------- RetroAchievements ----------

    private readonly CancellationTokenSource _cancel = new();
    private static readonly Dictionary<int, (DateTime At, RaGameInfo Info)> RaCache = [];

    /// <summary>The RetroAchievements box, once the game is found there.</summary>
    [ObservableProperty]
    public partial AchievementsViewModel? Achievements { get; set; }

    /// <summary>Stops loading anything more for this game; called when another game is picked.</summary>
    public void Leave() => _cancel.Cancel();

    private async Task LoadAchievementsAsync(AppServices services, CancellationToken ct)
    {
        try
        {
            // Wait a moment so running through the list doesn't ask RetroAchievements about every game passed.
            await Task.Delay(400, ct);
            var game = Tile.Game;
            var files = await Task.Run(() =>
            {
                try
                {
                    return services.Launcher.ResolveFiles(game);
                }
                catch (LaunchException)
                {
                    return (IReadOnlyList<string>)[];
                }
            }, ct);
            var key = services.RaKey!;
            var match = await Task.Run(() => services.RaMatcher.MatchAsync(game, files, key, ct), ct);
            if (match is null)
                return;
            RaGameInfo? info;
            lock (RaCache)
                info = RaCache.TryGetValue(match.GameId, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(10) ? hit.Info : null;
            info ??= await services.RetroAchievements.GameAsync(match.GameId, services.RaUser!, key, ct);
            if (info is null)
                return;
            lock (RaCache)
                RaCache[match.GameId] = (DateTime.UtcNow, info);

            // Fill in details the library doesn't have yet.
            var year = AchievementsViewModel.Year(info.Released);
            if (string.IsNullOrEmpty(game.Developer) || string.IsNullOrEmpty(game.Publisher) || string.IsNullOrEmpty(game.Genre) || game.Year is null)
            {
                services.Db.FillMissingInfo(game.Id, info.Developer, info.Publisher, info.Genre, year);
                game.Developer = string.IsNullOrEmpty(game.Developer) ? info.Developer : game.Developer;
                game.Publisher = string.IsNullOrEmpty(game.Publisher) ? info.Publisher : game.Publisher;
                game.Genre = string.IsNullOrEmpty(game.Genre) ? info.Genre : game.Genre;
                game.Year ??= year;
            }

            var panel = new AchievementsViewModel(info, match.ByFile, RaConsoles.HashesByFile(game.PlatformId), services.RetroAchievements);
            Dispatcher.UIThread.Post(() =>
            {
                if (!ct.IsCancellationRequested)
                    Achievements = panel;
            });
            await panel.LoadPicturesAsync(ct);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e) when (e is RaUnavailableException or System.Net.Http.HttpRequestException or IOException or System.Text.Json.JsonException)
        {
            Dispatcher.UIThread.Post(() => AchievementsError = e.Message);
        }
    }

    /// <summary>Why RetroAchievements couldn't be asked, such as a wrong key. Shown in the box.</summary>
    [ObservableProperty]
    public partial string? AchievementsError { get; set; }

    public ObservableCollection<CategoryChip> Categories { get; } = [];

    [ObservableProperty]
    public partial Bitmap? BoxArt { get; set; }

    [ObservableProperty]
    public partial Bitmap? Screenshot { get; set; }

    [ObservableProperty]
    public partial string NewTag { get; set; } = "";

    /// <summary>The main picture when it is a kind shown whole (a box, a logo); <see cref="Screenshot"/> is the kind that fills.</summary>
    [ObservableProperty]
    public partial Bitmap? MainFit { get; set; }

    /// <summary>The game's other pictures, as a row of small pictures under the main one.</summary>
    public ObservableCollection<MediaThumb> Thumbs { get; } = [];

    public bool HasThumbs => Thumbs.Count > 0;

    public bool HasBoxArt => BoxArt is not null;
    public bool HasScreenshot => Screenshot is not null;
    public bool HasMainFit => MainFit is not null;
    public bool HasArt => BoxArt is not null || Screenshot is not null || MainFit is not null;

    partial void OnBoxArtChanged(Bitmap? value) => ArtChanged();

    partial void OnScreenshotChanged(Bitmap? value) => ArtChanged();

    partial void OnMainFitChanged(Bitmap? value) => ArtChanged();

    private void ArtChanged()
    {
        OnPropertyChanged(nameof(HasBoxArt));
        OnPropertyChanged(nameof(HasScreenshot));
        OnPropertyChanged(nameof(HasMainFit));
        OnPropertyChanged(nameof(HasArt));
    }

    /// <summary>Where the description and the pictures came from, so stand-ins can be told from the games databases.</summary>
    [ObservableProperty]
    public partial string Sources { get; set; } = "";

    /// <summary>"Info: Wikipedia" and "Artwork: ScreenScraper, Wikipedia", on a line each. Empty when nothing is known.</summary>
    public static string SourcesLine(string? infoSource, IEnumerable<string> mediaSources)
    {
        static string Label(string source) => source switch
        {
            MediaRecord.Yours => "you",
            RetroMania.Core.Metadata.LocalMedia.SourceName => "your folders",
            RetroMania.Core.Metadata.LibretroThumbnails.SourceName => "libretro",
            _ => source,
        };
        var parts = new List<string>(2);
        if (!string.IsNullOrEmpty(infoSource))
            parts.Add("Info: " + Label(infoSource));
        var art = mediaSources.Where(s => s.Length > 0).Select(Label).Distinct(StringComparer.Ordinal).ToList();
        if (art.Count > 0)
            parts.Add("Artwork: " + string.Join(", ", art));
        return string.Join(" · ", parts);
    }

    private async Task LoadArtAsync(AppServices services)
    {
        var media = await Task.Run(() => services.Db.GetMedia(Tile.Game.Id));
        var sources = SourcesLine(Tile.Game.InfoSource, media.Select(m => m.Source));
        Dispatcher.UIThread.Post(() => Sources = sources);
        // A video whose file has gone (a drive not connected) is passed over for the next kind.
        var usable = await Task.Run(() => media
            .Where(m => m.Type != MediaType.Video || System.IO.File.Exists(Path.Combine(services.Paths.DataFolder, m.File)))
            .ToList());
        var choice = RetroMania.Core.Metadata.MediaDisplay.Choose(usable, services.MainDisplay, services.ThumbDisplay);
        _main = choice.Main;
        // The box art is kept as well, for a theme that shows the box alone.
        var box = media.FirstOrDefault(m => m.Type == MediaType.BoxFront);
        var boxTask = box is null ? Task.FromResult<Bitmap?>(null) : services.Images.LoadAsync(box.File, 360);
        var mainTask = LoadPictureAsync(services, choice.Main);
        var thumbTasks = choice.Thumbs.Select(m => services.Images.LoadAsync(m.Thumb ?? m.File, 160)).ToList();
        var (b, picture) = (await boxTask, await mainTask);
        var small = await Task.WhenAll(thumbTasks);
        Dispatcher.UIThread.Post(() =>
        {
            BoxArt = b;
            ShowMain(services, choice.Main, picture);
            Thumbs.Clear();
            for (var i = 0; i < small.Length; i++)
                if (small[i] is { } image)
                    Thumbs.Add(new MediaThumb(choice.Thumbs[i], image));
            OnPropertyChanged(nameof(HasThumbs));
        });
    }

    /// <summary>The picture or video the game shows until a thumbnail is clicked.</summary>
    private MediaRecord? _main;

    private static Task<Bitmap?> LoadPictureAsync(AppServices services, MediaRecord? media) =>
        media is null || media.Type == MediaType.Video ? Task.FromResult<Bitmap?>(null) : services.Images.LoadAsync(media.File, 780);

    /// <summary>Puts a picture or a video in the main picture: a video plays, a screenshot fills it, a box is shown whole.</summary>
    private void ShowMain(AppServices services, MediaRecord? media, Bitmap? picture)
    {
        var fills = media is not null && RetroMania.Core.Metadata.MediaDisplay.Fills(media.Type);
        VideoPath = media?.Type == MediaType.Video ? Path.Combine(services.Paths.DataFolder, media.File) : null;
        Screenshot = fills ? picture : null;
        MainFit = fills ? null : picture;
    }

    /// <summary>A thumbnail was clicked: it takes the main picture. Clicked again, the usual picture or video comes back.</summary>
    [RelayCommand]
    private async Task ShowThumbAsync(MediaThumb thumb)
    {
        if (_services is null)
            return;
        var show = thumb.IsSelected ? _main : thumb.Media;
        foreach (var t in Thumbs)
            t.IsSelected = !thumb.IsSelected && ReferenceEquals(t, thumb);
        var picture = await LoadPictureAsync(_services, show);
        // Another thumbnail may have been clicked while this one loaded.
        var current = Thumbs.FirstOrDefault(t => t.IsSelected)?.Media ?? _main;
        if (ReferenceEquals(current, show))
            ShowMain(_services, show, picture);
    }

    private void LoadCategories()
    {
        Categories.Clear();
        if (_services is null)
            return;
        foreach (var c in _services.Db.GetGameCategories(Tile.Game.Id))
        {
            // Decade and player count are already in the details line.
            if (c.Kind is CategoryKind.Decade or CategoryKind.Players)
                continue;
            Categories.Add(new CategoryChip(c.Id, c.Name, c.Kind, c.IsUser));
        }
    }

    /// <summary>Raised when the user adds or removes a category, so filter lists can refresh.</summary>
    public event EventHandler? CategoriesEdited;

    /// <summary>The game's video snap from the user's own folders, if it has one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVideo))]
    public partial string? VideoPath { get; set; }

    public bool HasVideo => VideoPath is not null;

    /// <summary>Video snaps play muted unless the user turns the sound on; the choice carries to the next game.</summary>
    private static bool _soundOn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VideoSoundText))]
    public partial bool VideoMuted { get; set; } = !_soundOn;

    public string VideoSoundText => VideoMuted ? "Turn the video's sound on" : "Turn the video's sound off";

    /// <summary>What plays the game and the game's file, shown along the top of the picture.</summary>
    public string PlaysWith => LocationSaysMore ? $"{EmulatorSummary} · {Location}" : EmulatorSummary;

    public string PlaysWithTip => LocationSaysMore ? $"{EmulatorSummary}\n{Location}" : EmulatorSummary;

    // "Xbox · not installed" already says what "Not installed" would add.
    private bool LocationSaysMore => !string.IsNullOrEmpty(Location) && Location != EmulatorSummary
        && !EmulatorSummary.EndsWith(Location, StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private void ToggleVideoSound()
    {
        _soundOn = VideoMuted;
        VideoMuted = !_soundOn;
    }

    [RelayCommand]
    private void AddTag()
    {
        if (_services is null || string.IsNullOrWhiteSpace(NewTag))
            return;
        _services.Db.AddUserCategory(Tile.Game.Id, CategoryKind.Tag, NewTag);
        NewTag = "";
        LoadCategories();
        CategoriesEdited?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void RemoveCategory(CategoryChip? chip)
    {
        if (_services is null || chip is null)
            return;
        _services.Db.RemoveCategory(Tile.Game.Id, chip.Id);
        LoadCategories();
        CategoriesEdited?.Invoke(this, EventArgs.Empty);
    }

    public GameTileViewModel Tile { get; }
    public string Title { get; }
    public string Kicker { get; }
    public string Details { get; }
    public string Tags { get; }
    public string Description { get; }
    public string EmulatorSummary { get; }

    /// <summary>What the main button says: Play, or Read for a magazine or book.</summary>
    public string PlayLabel { get; }
    public string SaveStateHint { get; }

    /// <summary>The game's file, or for a store game whether it is installed, its size, and any update or download.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaysWith), nameof(PlaysWithTip))]
    public partial string Location { get; set; } = "";
    public bool IsAvailable { get; }
    public ObservableCollection<SaveStateViewModel> SaveStates { get; }
    public bool HasSaveStates => SaveStates.Count > 0;

    /// <summary>Takes a deleted save state off the list.</summary>
    public void RemoveState(SaveStateViewModel state)
    {
        SaveStates.Remove(state);
        OnPropertyChanged(nameof(HasSaveStates));
    }

    private static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc.ToUniversalTime();
        if (d.TotalMinutes < 2)
            return "JUST NOW";
        if (d.TotalHours < 1)
            return $"{(int)d.TotalMinutes} MINUTES AGO";
        if (d.TotalHours < 2)
            return "AN HOUR AGO";
        if (d.TotalDays < 1)
            return $"{(int)d.TotalHours} HOURS AGO";
        if (d.TotalDays < 2)
            return "YESTERDAY";
        return $"{(int)d.TotalDays} DAYS AGO";
    }
}

file static class ListExtensions
{
    public static List<TOut> ConvertAll<TIn, TOut>(this IReadOnlyList<TIn> list, Func<TIn, TOut> f)
    {
        var result = new List<TOut>(list.Count);
        foreach (var item in list)
            result.Add(f(item));
        return result;
    }
}

/// <summary>One version of a game, where the user picks which is on show.</summary>
public sealed record GameVersionChoice(RetroMania.Core.Data.GameRecord Game, string Label, bool IsActive);

/// <summary>One of a game's pictures, small, in the row under the main picture.</summary>
public sealed partial class MediaThumb(MediaRecord media, Bitmap image) : ObservableObject
{
    public MediaRecord Media { get; } = media;

    public Bitmap Image { get; } = image;

    public string Name { get; } = MediaType.Describe(media.Type);

    public string Tip => IsSelected ? $"{Name}. Click to go back to the usual picture." : $"{Name}. Click to see it in the main picture.";

    /// <summary>True while this picture is the one in the main picture.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tip))]
    public partial bool IsSelected { get; set; }
}
