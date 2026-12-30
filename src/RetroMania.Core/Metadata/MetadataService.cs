using System.Collections.Concurrent;
using System.Globalization;
using RetroMania.Core.Data;
using RetroMania.Core.Import;
using RetroMania.Core.Library;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Metadata;

/// <summary>
/// Fetches artwork and game info in the background. Games are taken from the library a batch at a
/// time (recently played and favourites first); a game the user is looking at jumps the queue. Each
/// web source has its own rate limit, and nothing here ever blocks the interface or play.
/// </summary>
public sealed class MetadataService : IDisposable
{
    private const int BatchSize = 24;
    private const int Parallelism = 4;

    private readonly LibraryDatabase _db;
    private readonly ImageStore _images;
    private readonly Func<MetadataSettings> _settings;
    private readonly Func<string?> _rdbFolder;
    private readonly HttpClient _http;
    private readonly LibretroThumbnails _libretro;
    private readonly ScreenScraperClient _screenScraper;
    private readonly IgdbClient _igdb;
    private readonly WikipediaClient _wikipedia;
    private readonly AppPaths _paths;
    private readonly LocalMedia _local = new();
    private readonly ConcurrentQueue<long> _priority = new();
    private readonly ConcurrentDictionary<string, Lazy<Dictionary<uint, RdbEntry>?>> _rdb = new();
    private readonly HashSet<long> _failedThisSession = [];
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;
    private DateTime _screenScraperOffUntil = DateTime.MinValue;
    private string? _screenScraperOffFor;
    private string? _igdbOffFor;
    private volatile bool _paused;

    public MetadataService(LibraryDatabase db, AppPaths paths, Func<MetadataSettings> settings, Func<string?> rdbFolder, HttpClient? http = null)
    {
        _db = db;
        _paths = paths;
        _images = new ImageStore(paths);
        _settings = settings;
        _rdbFolder = rdbFolder;
        _http = http ?? CreateHttpClient();
        _libretro = new LibretroThumbnails(_http, Path.Combine(paths.DataFolder, "cache", "libretro-thumbnails"));
        _screenScraper = new ScreenScraperClient(_http);
        _igdb = new IgdbClient(_http);
        _wikipedia = new WikipediaClient(_http);
    }

    /// <summary>A game's info or artwork changed. Raised on a background thread.</summary>
    public event Action<long>? GameUpdated;

    /// <summary>Progress or a problem to show in the status bar. Raised on a background thread.</summary>
    public event Action<string>? StatusChanged;

    public string Status { get; private set; } = "";

    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, string> _working = new();

    /// <summary>The games being looked up at this moment, by title.</summary>
    public IReadOnlyList<string> WorkingOn => [.. _working.Values.Order(StringComparer.CurrentCultureIgnoreCase)];
    public IgdbClient Igdb => _igdb;

    /// <summary>The user's own artwork and video folders.</summary>
    public LocalMedia Local => _local;
    public ScreenScraperClient ScreenScraper => _screenScraper;

    /// <summary>Paused while a game is running, so downloads never compete with an emulator.</summary>
    public bool IsPaused
    {
        get => _paused;
        set
        {
            _paused = value;
            if (!value)
                Wake();
        }
    }

    public void Start()
    {
        _loop ??= Task.Run(() => RunAsync(_stop.Token));
    }

    /// <summary>New games were imported or settings changed: look at the queue again.</summary>
    public void Wake()
    {
        if (_wake.CurrentCount == 0)
            _wake.Release();
    }

    private CancellationTokenSource? _batchCts;

    /// <summary>
    /// Stops the downloads: every game still waiting is set aside, and the games being looked up now are stopped.
    /// Nothing more is fetched until a game is asked for again, a platform is scanned, or new games are imported.
    /// Returns how many games were set aside.
    /// </summary>
    public int CancelAll()
    {
        while (_priority.TryDequeue(out _))
        {
        }
        var n = _db.SkipPendingMetadata();
        try
        {
            _batchCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        SetStatus("");
        return n;
    }

    /// <summary>Fetch this game next, for example because the user selected it.</summary>
    public void Prioritise(long gameId)
    {
        _priority.Enqueue(gameId);
        Wake();
    }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // Stopping.
        }
        _stop.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var settings = _settings();
                if (!settings.Enabled || _paused)
                {
                    SetStatus("");
                    await _wake.WaitAsync(ct).ConfigureAwait(false);
                    continue;
                }

                var batch = NextBatch();
                if (batch.Count == 0)
                {
                    SetStatus("");
                    await _wake.WaitAsync(TimeSpan.FromMinutes(10), ct).ConfigureAwait(false);
                    continue;
                }

                var (pending, _, _) = _db.GetMetadataCounts();
                SetStatus(string.Format(CultureInfo.CurrentCulture, "Fetching artwork and game info · {0:N0} to go", pending));

                var networkFailures = 0;
                using var batchCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                _batchCts = batchCts;
                try
                {
                    await Parallel.ForEachAsync(batch, new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = batchCts.Token },
                        async (game, token) =>
                        {
                            if (_paused)
                                return;
                            _working[game.Id] = game.Title;
                            try
                            {
                                await ProcessAsync(game, settings, token).ConfigureAwait(false);
                            }
                            catch (Exception ex) when (ex is HttpRequestException or IOException ||
                                                       (ex is TaskCanceledException && !token.IsCancellationRequested))
                            {
                                Interlocked.Increment(ref networkFailures);
                                lock (_failedThisSession)
                                    _failedThisSession.Add(game.Id);
                            }
                            finally
                            {
                                _working.TryRemove(game.Id, out _);
                                var (left, _, _) = _db.GetMetadataCounts();
                                if (left > 0 && !batchCts.IsCancellationRequested)
                                    SetStatus(string.Format(CultureInfo.CurrentCulture, "Fetching artwork and game info · {0:N0} to go", left));
                            }
                        }).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    // Cancelled by the user: the games that were being looked up are set aside with the rest.
                    _db.SkipPendingMetadata();
                    SetStatus("");
                    continue;
                }
                finally
                {
                    _batchCts = null;
                    _working.Clear();
                }

                if (networkFailures == batch.Count)
                {
                    // Probably offline: wait a while before trying again.
                    SetStatus("Can't reach the artwork sites. Retrying in a few minutes.");
                    lock (_failedThisSession)
                        _failedThisSession.Clear();
                    await _wake.WaitAsync(TimeSpan.FromMinutes(3), ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // The loop must survive anything a single batch throws.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                SetStatus("Artwork paused: " + ex.Message);
                await Task.Delay(TimeSpan.FromMinutes(1), ct).ConfigureAwait(false);
            }
        }
    }

    private List<GameRecord> NextBatch()
    {
        var batch = new List<GameRecord>();
        var ids = new HashSet<long>();
        while (batch.Count < Parallelism && _priority.TryDequeue(out var id))
        {
            if (ids.Add(id) && _db.GetGame(id) is { MetaState: MetadataState.Pending } g)
                batch.Add(g);
        }
        List<long> skip;
        lock (_failedThisSession)
            skip = [.. _failedThisSession, .. ids];
        foreach (var g in _db.GetMetadataQueue(BatchSize - batch.Count, skip))
            batch.Add(g);
        return batch;
    }

    /// <summary>
    /// Looks one game up in the sources the user ticked, in the order they set, downloads its artwork and saves
    /// the result. A picture or description the game already has is kept unless a source higher in the order
    /// has one; what came from outside the order (a store's own pictures, the user's own edits) is always kept.
    /// </summary>
    public async Task ProcessAsync(GameRecord game, MetadataSettings settings, CancellationToken ct)
    {
        if (PlatformCatalog.Find(game.PlatformId) is not { } platform)
            return;
        if (platform.IsReading)
        {
            // A magazine or book: the websites have nothing on it, and its cover came from its own first page.
            game.MetaState = MetadataState.Done;
            _db.SaveMetadata(game, []);
            return;
        }
        if (platform.Id == Stores.SteamStore.StoreId)
        {
            await ProcessSteamAsync(game, settings, ct).ConfigureAwait(false);
            return;
        }
        var files = _db.GetFiles(game.Id);
        var first = files.FirstOrDefault();
        if (game.DbName is null && first?.Crc32 is { } crcText && LookUpRdb(platform, crcText) is { } entry)
            game.DbName = entry.Name;

        // Arcade games are known by their MAME set name (a clone in a merged set lives in its parent's zip).
        var fileName = platform.Id == "arcade" && game.Serial is { } set ? set + ".zip"
            : first is null ? null : Path.GetFileName(first.RelativePath);
        var request = new LookupRequest(game, platform, fileName, platform.Id == "arcade" ? null : first?.Size, first?.Crc32);
        var (mediaOrder, infoOrder) = (settings.Media, settings.Info);

        // How good each picture the game already has is: the place of its source in the order.
        var existing = _db.GetMedia(game.Id);
        var hadRank = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var m in existing)
            hadRank[m.Type] = Math.Min(hadRank.GetValueOrDefault(m.Type, int.MaxValue), mediaOrder.RankOfMedia(m.Source));
        var candidates = new Dictionary<string, MediaCandidate>(StringComparer.Ordinal);
        // A kind of picture is wanted from a source when no better source has offered one and the game has none as good.
        bool Wanted(string type, string kind) => settings.MediaTypes.Contains(type) && !candidates.ContainsKey(type)
            && mediaOrder.Rank(kind) < hadRank.GetValueOrDefault(type, int.MaxValue);

        // Each website is asked at most once for a game, whichever of the pictures and the info needs it first.
        FoundInfo? ss = null, igdb = null, wiki = null;
        bool ssAsked = false, igdbAsked = false, wikiAsked = false;
        async Task<FoundInfo?> ScreenScraperAsync()
        {
            if (ssAsked)
                return ss;
            ssAsked = true;
            if (!settings.HasScreenScraper || !ScreenScraperAllowed(settings))
                return null;
            try
            {
                ss = await _screenScraper.LookUpAsync(request, settings, ct).ConfigureAwait(false);
            }
            catch (ScreenScraperUnavailableException ex)
            {
                _screenScraperOffFor = Key(settings);
                _screenScraperOffUntil = ex.UntilTomorrow ? DateTime.Today.AddDays(1) : DateTime.MaxValue;
                SetStatus(ex.Message);
            }
            return ss;
        }
        async Task<FoundInfo?> IgdbAsync()
        {
            if (igdbAsked)
                return igdb;
            igdbAsked = true;
            if (!settings.HasIgdb || _igdbOffFor == Key(settings))
                return null;
            try
            {
                igdb = await _igdb.LookUpAsync(request, settings, ct).ConfigureAwait(false);
            }
            catch (IgdbUnavailableException ex)
            {
                _igdbOffFor = Key(settings);
                SetStatus(ex.Message);
            }
            return igdb;
        }
        async Task<FoundInfo?> WikipediaAsync()
        {
            if (wikiAsked)
                return wiki;
            wikiAsked = true;
            try
            {
                wiki = await _wikipedia.LookUpAsync(request, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException)
            {
                // Wikipedia can't be reached just now: the game keeps what the other sources gave.
            }
            return wiki;
        }

        // The pictures, source by source in the user's order. The AI's turn comes later, once the game's info
        // is known, since a cover is painted from it.
        foreach (var kind in mediaOrder.Enabled)
        {
            switch (kind)
            {
                case SourceKind.Local:
                    // The user's own collection costs nothing and needs no internet.
                    foreach (var m in _local.Find(settings.LocalFolders, request, settings.Region))
                        if (Wanted(m.Type, kind))
                            candidates[m.Type] = m;
                    break;
                case SourceKind.Databases:
                    // ScreenScraper counts every lookup against a daily quota: it is asked only when a picture is still wanted.
                    if (settings.MediaTypes.Any(t => Wanted(t, kind)))
                        foreach (var m in (await ScreenScraperAsync().ConfigureAwait(false))?.Media ?? [])
                            if (Wanted(m.Type, kind))
                                candidates[m.Type] = m;
                    if (new[] { MediaType.BoxFront, MediaType.Title, MediaType.Snap }.Any(t => Wanted(t, kind)))
                        foreach (var m in await _libretro.FindAsync(request, settings.Region, ct).ConfigureAwait(false))
                            if (Wanted(m.Type, kind))
                                candidates[m.Type] = m;
                    break;
                case SourceKind.Web:
                    if (Wanted(MediaType.BoxFront, kind))
                        foreach (var m in (await WikipediaAsync().ConfigureAwait(false))?.Media ?? [])
                            if (Wanted(m.Type, kind))
                                candidates[m.Type] = m;
                    break;
            }
        }

        // GOG's own catalogue describes its games best, and needs no key.
        Stores.GogDetails? gog = null;
        if (platform.Id == Stores.GogStore.StoreId && game.Serial is { } gogId)
        {
            try
            {
                gog = await Stores.GogStore.DetailsAsync(_http, gogId, ct).ConfigureAwait(false);
                if (gog is not null)
                {
                    if (game.Description is null && gog.Description is not null)
                        game.InfoSource = "GOG";
                    game.Description ??= gog.Description;
                    game.Developer ??= gog.Developer;
                    game.Publisher ??= gog.Publisher;
                    game.Genre ??= gog.Genre;
                    game.Year ??= gog.Year;
                }
            }
            catch (HttpRequestException)
            {
                // GOG can't be reached just now: the other sources still get their turn.
            }
        }

        // The info. A description the user wrote is never replaced; one from a source lower in the order is.
        var infoRank = game.Description is null ? int.MaxValue : game.IsEdited ? -1 : infoOrder.RankOfInfo(game.InfoSource);
        var databasesForInfo = infoOrder.Uses(SourceKind.Databases);
        if (databasesForInfo && (infoOrder.Rank(SourceKind.Databases) < infoRank || game.Genre is null || game.Series is null))
        {
            // With IGDB to hand, ScreenScraper's quota is spent on info only when it was asked for pictures anyway.
            if (!settings.HasIgdb)
                await ScreenScraperAsync().ConfigureAwait(false);
            await IgdbAsync().ConfigureAwait(false);
        }
        foreach (var kind in infoOrder.Enabled)
        {
            var rank = infoOrder.Rank(kind);
            if (rank >= infoRank)
                break;
            string? text = null;
            var source = "";
            switch (kind)
            {
                case SourceKind.Databases:
                    text = ss?.Description ?? igdb?.Description;
                    source = ss?.Description is not null ? ScreenScraperClient.SourceName : IgdbClient.SourceName;
                    break;
                case SourceKind.Web:
                    text = (await WikipediaAsync().ConfigureAwait(false))?.Description;
                    source = FallbackSources.Wikipedia;
                    break;
                case SourceKind.Ai:
                    // The AI rewrites what a search found. With nothing found, an engine that can search the web
                    // itself (and is allowed to) looks the game up; it is never asked to describe a game from its name.
                    if ((await WikipediaAsync().ConfigureAwait(false))?.Description is { } article)
                        text = await TidyAsync(game, platform, article, ct).ConfigureAwait(false);
                    else if (ss?.Description is null && igdb?.Description is null)
                        text = await ResearchAsync(game, platform, ct).ConfigureAwait(false);
                    source = FallbackSources.Ai;
                    break;
            }
            if (text is null)
                continue;
            (game.Description, game.InfoSource, infoRank) = (text, source, rank);
            break;
        }
        if (databasesForInfo)
            Merge(game, ss, igdb);
        game.Year ??= wiki?.Year;

        // Pictures from outside the order fill what is still empty, and take the place of one found on the web.
        void Offer(string type, string? url, string source)
        {
            if (url is null || !settings.MediaTypes.Contains(type))
                return;
            if (existing.Any(m => m.Type == type && !FallbackSources.Is(m.Source)))
                return;
            if (!candidates.TryGetValue(type, out var had) || FallbackSources.Is(had.Source))
                candidates[type] = new MediaCandidate(type, url, source);
        }
        if (gog is not null)
            foreach (var (type, url) in new[] { (MediaType.BoxFront, gog.Cover), (MediaType.Fanart, gog.Background), (MediaType.Snap, gog.Screenshot) })
                Offer(type, url, "GOG");
        // A store's own pictures of its game.
        if (platform.IsStore && StoreImages?.Invoke(game) is { } own)
            foreach (var (type, url) in own)
                Offer(type, url, platform.Name);
        // IGDB's pictures are for store games, which the retro sources don't cover.
        if (platform.IsStore)
            foreach (var m in igdb?.Media ?? [])
                Offer(m.Type, m.Url, m.Source);
        // A remake IGDB has no picture for: the screenshot its catalogue entry gives stands in as its cover.
        if (platform.Id == Remakes.RemakeLibrary.PlatformId)
            Offer(MediaType.BoxFront, RemakeImage?.Invoke(game), "Open Source Game Clones");

        // The AI's cover, when the AI is ticked and the game has no cover as good. When the AI is above the
        // source that offered a cover, it paints first; otherwise it paints only if no cover could be had.
        var aiRank = mediaOrder.Rank(SourceKind.Ai);
        var aiCover = mediaOrder.Uses(SourceKind.Ai) && settings.MediaTypes.Contains(MediaType.BoxFront)
            && aiRank < hadRank.GetValueOrDefault(MediaType.BoxFront, int.MaxValue);
        MediaRecord? painted = null;
        var aiTried = false;
        if (aiCover && candidates.TryGetValue(MediaType.BoxFront, out var offered) && mediaOrder.RankOfMedia(offered.Source) > aiRank)
        {
            aiTried = true;
            painted = await CoverAsync(game, platform, ct).ConfigureAwait(false);
            if (painted is not null)
                candidates.Remove(MediaType.BoxFront);
        }

        var media = new List<MediaRecord>();
        foreach (var candidate in candidates.Values)
        {
            if (candidate.Source == LocalMedia.SourceName)
            {
                if (LocalRecord(candidate, platform.Id) is { } local)
                    media.Add(local);
                continue;
            }
            if (candidate.Type == MediaType.Video)
            {
                if (candidate.Source == ScreenScraperClient.SourceName
                    && await _screenScraper.DownloadAsync(candidate.Url, ct).ConfigureAwait(false) is { } video
                    && SaveVideo(video, platform.Id) is { } savedVideo)
                    media.Add(savedVideo);
                continue;
            }
            var bytes = candidate.Source == ScreenScraperClient.SourceName
                ? await _screenScraper.DownloadAsync(candidate.Url, ct).ConfigureAwait(false)
                : await _libretro.DownloadAsync(candidate.Url, ct).ConfigureAwait(false);
            if (bytes is not null && _images.Save(bytes, platform.Id, candidate.Type, candidate.Source) is { } saved)
                media.Add(saved);
        }

        if (aiCover && !aiTried && media.All(m => m.Type != MediaType.BoxFront))
            painted = await CoverAsync(game, platform, ct).ConfigureAwait(false);
        if (painted is not null)
            media.Add(painted);

        // A PS Vita game carries its own icon and background: they stand in when nothing better was found.
        if (platform.Id == "psvita" && GameFile?.Invoke(game) is { } package && Import.VitaPackage.Read(package) is { } vita)
        {
            foreach (var (type, name) in new[] { (MediaType.BoxFront, "icon0.png"), (MediaType.Fanart, "pic0.png") })
            {
                if (settings.MediaTypes.Contains(type) && media.All(m => m.Type != type) && existing.All(m => m.Type != type)
                    && Import.VitaPackage.Picture(package, vita, name) is { } picture
                    && _images.Save(picture, platform.Id, type, FallbackSources.GameFile) is { } carried)
                    media.Add(carried);
            }
        }

        var found = media.Count > 0 || existing.Count > 0 || ss is not null || igdb is not null || wiki is not null;
        game.MetaState = found ? MetadataState.Done : MetadataState.NotFound;
        _db.SaveMetadata(game, media);
        GameUpdated?.Invoke(game.Id);
    }

    /// <summary>
    /// AI assistance, when the user ticked it and their AI service can do it: null otherwise. Asked for each
    /// game, so a change in Settings takes effect at once.
    /// </summary>
    public Func<Ai.IAiAssist?>? Assistant { get; set; }

    private bool _assistOff;

    /// <summary>The AI tidies a description that a search found. Null when it can't, or isn't set up.</summary>
    private async Task<string?> TidyAsync(GameRecord game, PlatformInfo platform, string found, CancellationToken ct)
    {
        Ai.AiUsage.Begin(Ai.AiUsage.Descriptions);
        if (_assistOff || Assistant?.Invoke() is not { } assist)
            return null;
        return await AskAssistAsync(game, () => assist.TidyAsync(game.Title, platform.Name, found, ct), ct).ConfigureAwait(false);
    }

    private bool _researchOff;

    /// <summary>The AI searches the web for the game and describes it from what it found. Null when it can't or found nothing.</summary>
    private async Task<string?> ResearchAsync(GameRecord game, PlatformInfo platform, CancellationToken ct)
    {
        Ai.AiUsage.Begin(Ai.AiUsage.WebSearch);
        if (_assistOff || _researchOff || Assistant?.Invoke() is not { } assist)
            return null;
        // A fault here (a model that can't search, say) stops the searching only: tidying and covers carry on.
        return await AskAssistAsync(game, () => assist.ResearchAsync(game.Title, platform.Name, game.Year, ct), ct, e =>
        {
            _researchOff = true;
            SetStatus("AI web search paused: " + e.Message);
        }).ConfigureAwait(false);
    }

    /// <summary>The AI paints a cover for the game. Null when it can't, or isn't set up.</summary>
    private async Task<MediaRecord?> CoverAsync(GameRecord game, PlatformInfo platform, CancellationToken ct)
    {
        Ai.AiUsage.Begin(Ai.AiUsage.Covers);
        if (_assistOff || Assistant?.Invoke() is not { } assist)
            return null;
        var bytes = await AskAssistAsync(game, () => assist.CoverAsync(game.Title, platform.Name, game.Year, game.Genre, game.Description, ct), ct).ConfigureAwait(false);
        return bytes is null ? null : _images.Save(bytes, platform.Id, MediaType.BoxFront, FallbackSources.Ai);
    }

    /// <summary>How long to wait when the AI service says it is busy, before asking once more.</summary>
    public TimeSpan AssistBusyWait { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Asks the AI for one game. A request the service refuses or is too slow for (a title it won't paint, say)
    /// costs that game only; a busy service is waited for and asked twice more; anything else, which needs
    /// putting right in Settings, stops the AI until the next start.
    /// </summary>
    private async Task<T?> AskAssistAsync<T>(GameRecord game, Func<Task<T?>> ask, CancellationToken ct, Action<Ai.AiChatException>? stop = null)
        where T : class
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await ask().ConfigureAwait(false);
            }
            catch (Ai.AiChatException e) when (e.Kind == Ai.AiFailure.ThisRequest)
            {
                SetStatus($"AI skipped {game.Title}: {e.Message}");
                return null;
            }
            catch (Ai.AiChatException e) when (e.Kind == Ai.AiFailure.Busy && attempt < 2)
            {
                SetStatus($"The AI service is busy; waiting {AssistBusyWait.TotalSeconds:N0} seconds before carrying on");
                await Task.Delay(AssistBusyWait, ct).ConfigureAwait(false);
            }
            catch (Ai.AiChatException e)
            {
                (stop ?? PauseAssist)(e);
                return null;
            }
        }
    }

    /// <summary>A wrong key, no credit or an unknown model: say so once and leave the AI alone until the next start.</summary>
    private void PauseAssist(Ai.AiChatException e)
    {
        _assistOff = true;
        SetStatus("AI assistance paused: " + e.Message);
    }

    /// <summary>A screenshot's address for a remake, from the remakes catalogue when it has one.</summary>
    public Func<GameRecord, string?>? RemakeImage { get; set; }

    /// <summary>Where a game's first file is on this PC now; null when its drive is away.</summary>
    public Func<GameRecord, string?>? GameFile { get; set; }

    /// <summary>A store's own pictures for a game, by media type, when it publishes them (Game Pass does).</summary>
    public Func<GameRecord, IReadOnlyDictionary<string, string>?>? StoreImages { get; set; }

    /// <summary>Steam, for its own pictures of each game, which it keeps on this PC.</summary>
    public Stores.SteamStore? Steam { get; set; }

    private DateTime _steamNext = DateTime.MinValue;
    private readonly SemaphoreSlim _steamGate = new(1, 1);

    /// <summary>
    /// A Steam game: its details from the store page and Steam's own artwork, from Steam's cache on this PC
    /// first and Steam's servers otherwise. The store page allows about 200 lookups in five minutes, so they are spaced out.
    /// </summary>
    private async Task ProcessSteamAsync(GameRecord game, MetadataSettings settings, CancellationToken ct)
    {
        if (game.Serial is not { } id)
            return;
        Stores.SteamDetails? details;
        await _steamGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var wait = _steamNext - DateTime.UtcNow;
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, ct).ConfigureAwait(false);
            _steamNext = DateTime.UtcNow.AddSeconds(1.6);
            details = await Stores.SteamStore.DetailsAsync(_http, id, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e) when (e.StatusCode is System.Net.HttpStatusCode.TooManyRequests or System.Net.HttpStatusCode.Forbidden)
        {
            // Asked too often: leave the game waiting and ease off for a few minutes.
            _steamNext = DateTime.UtcNow.AddMinutes(5);
            throw;
        }
        finally
        {
            _steamGate.Release();
        }
        if (details is not null)
        {
            if (game.Description is null && details.Description is not null)
                game.InfoSource = "Steam";
            game.Description ??= details.Description;
            game.Developer ??= details.Developer;
            game.Publisher ??= details.Publisher;
            game.Genre ??= details.Genre;
            game.Year ??= details.Year;
            game.Rating ??= details.Rating;
        }

        var have = _db.GetMedia(game.Id).Select(m => m.Type).ToHashSet(StringComparer.Ordinal);
        var cached = Steam?.CachedArtwork(id) ?? new Dictionary<string, string>();
        var urls = Stores.SteamStore.ArtworkUrls(id);
        var media = new List<MediaRecord>();
        async Task AddAsync(string type, string? file, string? url, string? fallbackUrl = null)
        {
            if (have.Contains(type) || !settings.MediaTypes.Contains(type))
                return;
            byte[]? bytes = null;
            try
            {
                if (file is not null)
                    bytes = await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false);
            }
            catch (IOException)
            {
            }
            foreach (var address in new[] { url, fallbackUrl })
            {
                if (bytes is not null || address is null)
                    continue;
                try
                {
                    bytes = await _libretro.DownloadAsync(address, ct).ConfigureAwait(false);
                }
                catch (HttpRequestException)
                {
                }
            }
            if (bytes is not null && _images.Save(bytes, game.PlatformId, type, "Steam") is { } saved)
            {
                media.Add(saved);
                have.Add(type);
            }
        }
        // Older games have no tall cover, so the store page's banner stands in for it.
        await AddAsync(MediaType.BoxFront, cached.GetValueOrDefault(MediaType.BoxFront), urls[MediaType.BoxFront], details?.HeaderImage).ConfigureAwait(false);
        await AddAsync(MediaType.Fanart, cached.GetValueOrDefault(MediaType.Fanart), urls[MediaType.Fanart]).ConfigureAwait(false);
        await AddAsync(MediaType.Logo, cached.GetValueOrDefault(MediaType.Logo), urls[MediaType.Logo]).ConfigureAwait(false);
        await AddAsync(MediaType.Snap, null, details?.Screenshots.FirstOrDefault()).ConfigureAwait(false);

        game.MetaState = details is not null || have.Count > 0 ? MetadataState.Done : MetadataState.NotFound;
        _db.SaveMetadata(game, media);
        GameUpdated?.Invoke(game.Id);
    }

    /// <summary>
    /// Fills in missing artwork and videos for the whole library from the user's own folders, without
    /// going online. Returns how many games gained something.
    /// </summary>
    public int ApplyLocalMedia(IProgress<string>? progress, CancellationToken ct)
    {
        var settings = _settings();
        _local.Refresh();
        var have = _db.GetMediaTypesByGame();
        var ids = _db.GetGameIds();
        var updated = 0;
        for (var i = 0; i < ids.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (i % 200 == 0)
                progress?.Report(string.Format(CultureInfo.CurrentCulture, "Checking your folders · {0:N0} of {1:N0} games", i, ids.Count));
            var (id, platformId) = ids[i];
            var owned = have.GetValueOrDefault(id) ?? [];
            if (settings.MediaTypes.All(owned.Contains) || PlatformCatalog.Find(platformId) is not { } platform || _db.GetGame(id) is not { } game)
                continue;
            var first = _db.GetFiles(id).FirstOrDefault();
            var fileName = platform.Id == "arcade" && game.Serial is { } set ? set + ".zip"
                : first is null ? null : Path.GetFileName(first.RelativePath);
            var request = new LookupRequest(game, platform, fileName, null, null);
            var media = _local.Find(settings.LocalFolders, request, settings.Region)
                .Where(m => settings.MediaTypes.Contains(m.Type) && !owned.Contains(m.Type))
                .Select(m => LocalRecord(m, platform.Id))
                .OfType<MediaRecord>()
                .ToList();
            if (media.Count == 0)
                continue;
            _db.SaveMedia(id, media);
            updated++;
            GameUpdated?.Invoke(id);
        }
        return updated;
    }

    /// <summary>Keeps a downloaded video snap under media\&lt;platform&gt;\video\. Null when the bytes aren't a video.</summary>
    private MediaRecord? SaveVideo(byte[] bytes, string platformId)
    {
        // MP4 files carry "ftyp" at byte 4; anything else is an error message.
        if (bytes.Length < 1024 || bytes[4] != (byte)'f' || bytes[5] != (byte)'t' || bytes[6] != (byte)'y' || bytes[7] != (byte)'p')
            return null;
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(bytes))[..20];
        var relative = Path.Combine("media", platformId, MediaType.Video, hash + ".mp4");
        var full = Path.Combine(_paths.DataFolder, relative);
        if (!File.Exists(full))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full + ".part", bytes);
            File.Move(full + ".part", full, overwrite: true);
        }
        return new MediaRecord { Type = MediaType.Video, File = relative, Source = ScreenScraperClient.SourceName };
    }

    /// <summary>
    /// A file from the user's own collection. Pictures are copied in like downloads (so the grid gets
    /// its thumbnails); videos stay where they are and are played from there.
    /// </summary>
    private MediaRecord? LocalRecord(MediaCandidate candidate, string platformId)
    {
        try
        {
            if (candidate.Type == MediaType.Video)
            {
                var full = Path.GetFullPath(candidate.Url);
                var underData = Path.GetRelativePath(_paths.DataFolder, full);
                return new MediaRecord
                {
                    Type = MediaType.Video,
                    File = underData.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(underData) ? full : underData,
                    Source = LocalMedia.SourceName,
                };
            }
            return _images.Save(File.ReadAllBytes(candidate.Url), platformId, candidate.Type, LocalMedia.SourceName);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Fills gaps in a game's info. Library data from the libretro database is kept unless a source knows better.</summary>
    public static void Merge(GameRecord game, FoundInfo? ss, FoundInfo? igdb)
    {
        game.Description ??= ss?.Description ?? igdb?.Description;
        if (ss is { Genres.Count: > 0 })
            game.Genre = string.Join(", ", ss.Genres.Distinct(StringComparer.OrdinalIgnoreCase));
        else if (game.Genre is null && igdb is { Genres.Count: > 0 })
            game.Genre = string.Join(", ", igdb.Genres.Distinct(StringComparer.OrdinalIgnoreCase).Take(3));
        game.Series ??= igdb?.Series ?? ss?.Series;
        game.Year ??= ss?.Year ?? igdb?.Year;
        game.Publisher ??= ss?.Publisher ?? igdb?.Publisher;
        game.Developer ??= ss?.Developer ?? igdb?.Developer;
        game.Players ??= ss?.Players ?? igdb?.Players;
        game.Rating ??= igdb?.Rating ?? ss?.Rating;
        game.IgdbId ??= igdb?.SourceId;
        game.ScreenScraperId ??= ss?.SourceId;
    }

    private bool ScreenScraperAllowed(MetadataSettings settings) =>
        _screenScraperOffFor != Key(settings) || DateTime.Now >= _screenScraperOffUntil;

    private static string Key(MetadataSettings s) =>
        string.Join('|', s.ScreenScraperUser, s.ScreenScraperPassword, s.ScreenScraperDevId, s.ScreenScraperDevPassword, s.IgdbClientId, s.IgdbClientSecret);

    private RdbEntry? LookUpRdb(PlatformInfo platform, string crcText)
    {
        if (_rdbFolder() is not { } folder || platform.LibretroSystem is null ||
            !uint.TryParse(crcText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var crc))
            return null;
        var index = _rdb.GetOrAdd(platform.Id, _ => new Lazy<Dictionary<uint, RdbEntry>?>(() =>
        {
            var file = Path.Combine(folder, platform.LibretroSystem + ".rdb");
            return File.Exists(file) ? LibretroRdb.BuildCrcIndex(file) : null;
        })).Value;
        return index is not null && index.TryGetValue(crc, out var hit) ? hit : null;
    }

    private void SetStatus(string text)
    {
        if (text == Status)
            return;
        Status = text;
        StatusChanged?.Invoke(text);
    }

    private static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var version = typeof(MetadataService).Assembly.GetName().Version?.ToString(3) ?? "0";
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"RetroMania/{version} (+https://github.com/mdoggett76/retro-mania)");
        return http;
    }
}
