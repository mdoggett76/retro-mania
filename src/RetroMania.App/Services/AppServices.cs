using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using RetroMania.Core.Achievements;
using RetroMania.Core.Bios;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Library;
using RetroMania.Core.Lists;
using RetroMania.Core.Mame;
using RetroMania.Core.Metadata;
using RetroMania.Core.Platforms;
using RetroMania.Core.Remakes;
using RetroMania.Core.Security;
using RetroMania.Core.Stores;

namespace RetroMania.App.Services;

/// <summary>The app's long-lived services, created once at start-up.</summary>
public sealed class AppServices
{
    private const string RetroArchFolderKey = "retroarch.folder";
    private const string AutoResumeKey = "launch.autoResume";
    private const string StartBigScreenKey = "ui.startBigScreen";

    private const string MetaPrefix = "metadata.";

    private RetroArchAdapter? _retroArch;
    private DolphinAdapter? _dolphin;
    private Pcsx2Adapter? _pcsx2;
    private MameAdapter? _mame;
    private MetadataSettings? _metadataSettings;

    public AppServices(AppPaths paths, Mania.Common.Updates.ProgramUpdates? updates)
    {
        Paths = paths;
        Updates = updates;
        Db = new LibraryDatabase(paths.Database);
        LibraryBackup.RelinkMovedFolders(Db);
        if (Db.GetSetting("repair.names") != "1")
        {
            Db.RepairNames();
            Db.SetSetting("repair.names", "1");
        }
        Roots = new RootResolver(Db);
        Http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"RetroMania/{AppVersion} (+https://github.com/mdoggett76/retro-mania)");
        Launcher = new GameLauncher(Db, Roots, new EmulatorSet(() => RetroArch, () => Dolphin, () => Pcsx2, () => Mame, Standalone));
        Arcade = new MameLibrary(Db, paths, Http);
        Installer = new EmulatorInstaller(Http, paths.Emulators, paths.Downloads);
        Bios = new BiosService(Db, paths, Http)
        {
            SystemFolders = () => RetroArch is { } ra ? [ra.SystemFolder] : [],
            Ps2BiosFolder = () => Pcsx2 is { Managed: true } ? Ps2BiosFolder : null,
        };
        Controllers = new ControllerService();
        QuitKey = new QuitKey(Controllers.Close);
        Launcher.EmulatorStarted += (_, process) =>
        {
            Controllers.Watch(process);
            QuitKey.Watch(process);
            _ = process.WaitForExitAsync().ContinueWith(_ => GameClosed?.Invoke(this, EventArgs.Empty), TaskScheduler.Default);
        };
        Controllers.CompanionRequested += (_, _) => CompanionRequested?.Invoke(this, EventArgs.Empty);
        QuitKey.CompanionRequested += (_, _) => CompanionRequested?.Invoke(this, EventArgs.Empty);
        Launcher.ExtraRetroArchConfig = () => [.. RetroArchControllerLines(), .. RetroAchievementsLines()];
        Tweaks = new RetroMania.Core.Doctor.GameTweaks(Db);
        Launcher.FixRetroArchConfig = Tweaks.RetroArchLines;
        Launcher.FixMameArgs = Tweaks.MameArgs;
        Launcher.FixEmulatorSettings = (game, kind, folder) =>
        {
            if (RetroMania.Core.Doctor.EmulatorSettings.For(kind) is { } options)
                RetroMania.Core.Doctor.EmulatorSettings.ApplyForLaunch(Db, Tweaks, options, folder, game);
        };
        DisplaySettings.MachineChoice = Tweaks.MachineDisplay;
        Bezels = new BezelProject(Http, Path.Combine(paths.DataFolder, "bezels"));
        // The AI settings and Ollama are shared with the other Mania programs.
        var suite = Mania.Common.Suite.SharedFolder.Default;
        _sharedAi = new Mania.Common.Ai.AiSettings(suite, RetroMania.Core.Ai.AiSetup.Program);
        AiSetup = new RetroMania.Core.Ai.AiSetup(Db, _sharedAi);
        Ollama = new Mania.Common.Ai.OllamaLocal(Http,
            Mania.Common.Ai.OllamaHome.Settle(_sharedAi, Path.Combine(paths.DataFolder, "ollama"), suite.OllamaFolder), paths.Downloads);
        Machines = new Machines(Http, Path.Combine(paths.DataFolder, "machines"));
        PublisherLogos = new RetroMania.Core.Publishers.PublisherLogos(Http, Path.Combine(paths.DataFolder, "publishers"));
        PrepareMediaLibrary();
        Launcher.GameRetroArchConfig = BezelLinesAsync;
        MameBezels = new RetroMania.Core.Mame.MameBezels(Http, Path.Combine(paths.DataFolder, "bezels"))
        {
            // The games with more than one screen, as the last check of the MAME sets found them.
            Screens = set =>
            {
                var json = Db.GetSetting(RetroMania.Core.Mame.MameBezels.ScreensSetting);
                if (!ReferenceEquals(json, _screensJson) && json != _screensJson)
                    (_screensJson, _screens) = (json, RetroMania.Core.Mame.MameBezels.ReadScreens(json));
                return _screens.GetValueOrDefault(set, 1);
            },
        };
        Launcher.GameMameArtwork = MameBezelAsync;
        Launcher.MissingBios = platformId => Bios.MissingBlocking(platformId).Select(m => m.Group.Label).ToList();
        Images = new ImageCache(paths.DataFolder);
        Metadata = new MetadataService(Db, paths, () => MetadataSettings, () => RetroArch?.RdbFolder) { Assistant = Assistant };
        var remakesFolder = Path.Combine(paths.DataFolder, "Remakes");
        Remakes = new RemakeLibrary(Db, Http, remakesFolder, paths.Downloads);
        RemakeCatalog = new RemakeCatalog(Http, remakesFolder);
        Itch = new RetroMania.Core.Remakes.ItchFeed(Http);
        Stores = new StoreLibrary(Db, [.. StoreLibrary.Default(), Remakes]);
        RetroAchievements = new RaClient(Http, Path.Combine(paths.DataFolder, "retroachievements"));
        RaMatcher = new RaMatcher(Db, RetroAchievements);
        Launcher.Stores = Stores;
        Metadata.Steam = Stores.Steam;
        GamePass = new GamePassCatalog(Http, Path.Combine(paths.DataFolder, "gamepass"));
        Metadata.StoreImages = game =>
        {
            if (game.PlatformId != XboxStore.StoreId || game.Serial is not { } serial || !serial.StartsWith(GamePassCatalog.Prefix, StringComparison.Ordinal)
                || GamePass.Find(serial[GamePassCatalog.Prefix.Length..]) is not { } pass)
                return null;
            var images = new Dictionary<string, string>();
            if (pass.Poster is { } poster)
                images[MediaType.BoxFront] = poster;
            if (pass.Hero is { } hero)
                images[MediaType.Fanart] = hero;
            return images;
        };
        Metadata.RemakeImage = game => game.Serial is { } id ? RemakeCatalog.ImageFor(id) : null;
        Metadata.GameFile = game =>
        {
            try
            {
                return Launcher.ResolveFiles(game).FirstOrDefault();
            }
            catch (LaunchException)
            {
                return null;
            }
        };
        ForgetUserApiKeys();
        // Every AI request is counted against its job, a month at a time (see Settings, AI Engine).
        Mania.Common.Ai.AiUsage.Sink = used =>
        {
            lock (_usageLock)
            {
                var key = Mania.Common.Ai.AiUsage.Key(DateTime.Now);
                Db.SetSetting(key, Mania.Common.Ai.AiUsage.Add(Db.GetSetting(key), used));
            }
        };
        RequeueWhenSourcesChange();
        _ = Task.Run(FillAmigaChipsets);
    }

    /// <summary>Works out OCS, ECS or AGA for Amiga games imported before Retro Mania recorded it.</summary>
    private void FillAmigaChipsets()
    {
        try
        {
            var found = new List<(long, string)>();
            foreach (var (id, tags, dbName, rootId, relativePath) in Db.GetAmigaGamesWithoutChipset())
            {
                string? system = null;
                if (relativePath.EndsWith(".rp9", StringComparison.OrdinalIgnoreCase))
                {
                    // The package names its machine; a drive that isn't plugged in is tried again another time.
                    if (Roots.RootPath(rootId) is not { } root || !File.Exists(Path.Combine(root, relativePath)))
                        continue;
                    system = RetroMania.Core.Import.Rp9Package.Read(Path.Combine(root, relativePath))?.System;
                }
                found.Add((id, AmigaChipset.Of([Path.GetFileNameWithoutExtension(relativePath), dbName, tags], system)));
            }
            Db.SetChipsets(found);
        }
        catch (Exception e) when (e is IOException or Microsoft.Data.Sqlite.SqliteException or UnauthorizedAccessException)
        {
            // Tried again at the next start.
        }
    }

    /// <summary>
    /// When an update adds a source (IGDB or ScreenScraper built in), games looked up before it have
    /// art but no description: look those up again, once.
    /// </summary>
    private void RequeueWhenSourcesChange()
    {
        // Wikipedia joined as a stand-in source: games nothing was found for get one more look.
        var sources = (BuildHasIgdb ? "igdb" : "") + (BuildHasScreenScraper ? ",ss" : "") + ",wiki";
        if (Db.GetSetting(MetaPrefix + "sources") == sources)
            return;
        Db.RequeueGamesWithoutInfo();
        // ScreenScraper has kinds the free sources don't (box backs, logos, fan art, videos).
        // Your own folders are still searched first, so only what they lack is asked for.
        if (BuildHasScreenScraper && !(Db.GetSetting(MetaPrefix + "sources") ?? "").Contains("ss", StringComparison.Ordinal))
            Db.RequeueGamesMissingMedia([.. MediaTypes]);
        Db.SetSetting(MetaPrefix + "sources", sources);
    }

    /// <summary>
    /// Version 0.2.0 asked each user for the IGDB keys and ScreenScraper developer login. They are now
    /// built into release builds, so once one runs, the copies typed into Settings are removed.
    /// </summary>
    private void ForgetUserApiKeys()
    {
        if (!BuildHasIgdb)
            return; // a developer build without the keys: keep them until a release build takes over
        foreach (var key in new[] { "ss.devid", "ss.devpassword", "igdb.clientid", "igdb.secret" })
        {
            if (Db.GetSetting(MetaPrefix + key) is not null)
                Db.SetSetting(MetaPrefix + key, null);
        }
    }

    /// <summary>Whether this build has the app's own credentials for each source.</summary>
    public static bool BuildHasIgdb => new MetadataSettings().HasIgdb;
    public static bool BuildHasScreenScraper => new MetadataSettings().HasScreenScraper;

    public static string AppVersion =>
        typeof(AppServices).Assembly.GetName().Version?.ToString(3) ?? "0";

    /// <summary>The pad or keyboard shortcut for the Game Companion was pressed during a game. Raised off the UI thread.</summary>
    public event EventHandler? CompanionRequested;

    /// <summary>The emulator or game that was running has closed. Raised off the UI thread.</summary>
    public event EventHandler? GameClosed;

    public HttpClient Http { get; }
    public ControllerService Controllers { get; }

    /// <summary>Ctrl+Shift+Q closes the running game from the keyboard.</summary>
    public QuitKey QuitKey { get; }

    private const string PlayersKey = "controllers.players";

    /// <summary>The controller chosen for each player slot, by SDL GUID. Empty means "whichever comes first".</summary>
    public IReadOnlyList<string> PlayerPads
    {
        get => (Db.GetSetting(PlayersKey) ?? "").Split(',').ToList() is var l && l.Count == 4 ? l : ["", "", "", ""];
        set => Db.SetSetting(PlayersKey, string.Join(',', value.Take(4).Concat(Enumerable.Repeat("", 4)).Take(4)));
    }

    /// <summary>
    /// Assigns RetroArch's players to the chosen pads. With RetroArch's XInput driver a pad's index is
    /// its XInput slot, which SDL reports as the player index. Other drivers number pads differently,
    /// so RetroArch's own assignment is left alone for them.
    /// </summary>
    private IReadOnlyList<string> RetroArchControllerLines()
    {
        if (RetroArch?.ReadConfig("input_joypad_driver") != "xinput")
            return [];
        var lines = new List<string>();
        var slots = PlayerPads;
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i].Length == 0)
                continue;
            var pad = Controllers.Pads.FirstOrDefault(p => p.Guid == slots[i] && p.PlayerIndex >= 0);
            if (pad is not null)
                lines.Add($"input_player{i + 1}_joypad_index = \"{pad.PlayerIndex}\"");
        }
        return lines;
    }
    public EmulatorInstaller Installer { get; }
    public BiosService Bios { get; }
    public MameLibrary Arcade { get; }
    public string Ps2BiosFolder => Path.Combine(Paths.Bios, "ps2");

    public AppPaths Paths { get; }
    public LibraryDatabase Db { get; }
    public RootResolver Roots { get; }
    public GameLauncher Launcher { get; }

    /// <summary>Settings the Virtual Assistant changed to fix problems with games.</summary>
    public RetroMania.Core.Doctor.GameTweaks Tweaks { get; }

    /// <summary>Retro Mania's own updates, and the settings for when it looks for them.</summary>
    public Mania.Common.Updates.ProgramUpdates? Updates { get; }
    public ImageCache Images { get; }
    public MetadataService Metadata { get; }

    /// <summary>Scraper settings. Passwords and secrets are stored encrypted for this Windows user.</summary>
    public MetadataSettings MetadataSettings
    {
        get => _metadataSettings ??= new MetadataSettings
        {
            Enabled = Db.GetSetting(MetaPrefix + "enabled") != "0",
            Media = SourceOrder.Parse(Db.GetSetting(MediaOrderSetting), SourceOrder.DefaultMedia, kind => UsedBefore(kind, media: true)),
            Info = SourceOrder.Parse(Db.GetSetting(InfoOrderSetting), SourceOrder.DefaultInfo, kind => UsedBefore(kind, media: false)),
            Region = Db.GetSetting(MetaPrefix + "region") ?? "Europe",
            ScreenScraperUser = Db.GetSetting(MetaPrefix + "ss.user"),
            ScreenScraperPassword = SecretStore.Unprotect(Db.GetSetting(MetaPrefix + "ss.password")),
            MediaTypes = MediaTypes,
            LocalFolders = [MediaLibraryFolder, .. ExtraMediaFolders],
        };
        set
        {
            var old = MetadataSettings;
            Db.SetSetting(MetaPrefix + "enabled", value.Enabled ? "1" : "0");
            Db.SetSetting(MediaOrderSetting, value.Media.Text);
            Db.SetSetting(InfoOrderSetting, value.Info.Text);
            Db.SetSetting(MetaPrefix + "region", value.Region);
            Db.SetSetting(MetaPrefix + "ss.user", Blank(value.ScreenScraperUser));
            Db.SetSetting(MetaPrefix + "ss.password", SecretStore.Protect(Blank(value.ScreenScraperPassword)));
            _metadataSettings = null;

            // A new ScreenScraper login can find games the free sources missed: give those another go.
            if (value.HasScreenScraper && value.ScreenScraperUser != old.ScreenScraperUser)
                Db.ResetMetadata();
            // A source newly ticked can fill games the others left empty.
            if (value.Info.Enabled.Any(k => !old.Info.Uses(k)))
                Db.RequeueGamesWithoutInfo();
            var newMedia = value.Media.Enabled.Where(k => !old.Media.Uses(k)).ToList();
            if (newMedia.Any(k => k != SourceKind.Ai))
                Db.RequeueGamesMissingMedia([.. MediaTypes]);
            else if (newMedia.Count > 0)
                Db.RequeueGamesMissingMedia([RetroMania.Core.Data.MediaType.BoxFront]);
            Metadata.Wake();
        }
    }

    private const string MediaOrderSetting = MetaPrefix + "media.order";
    private const string InfoOrderSetting = MetaPrefix + "info.order";

    /// <summary>
    /// Whether a source was in use before the sources had an order, from the switches there were then: one for
    /// the games databases, one for the web search, and one each for the AI's covers and descriptions.
    /// </summary>
    private bool UsedBefore(string kind, bool media)
    {
        var web = Db.GetSetting(MetaPrefix + "fallbacks") != "0";
        return kind switch
        {
            SourceKind.Databases => Db.GetSetting(MetaPrefix + "databases") != "0",
            SourceKind.Web => web,
            SourceKind.Ai => web && (media ? Db.GetSetting("ai.assist") : Db.GetSetting("ai.assist.info") ?? Db.GetSetting("ai.assist")) == "1",
            _ => true,
        };
    }

    // ---------- PC game stores ----------

    /// <summary>Steam, the Xbox app, Epic, GOG, the EA app and Ubisoft Connect.</summary>
    public StoreLibrary Stores { get; }

    /// <summary>The user's own Steam Web API key, stored encrypted for this Windows user. Lists every game they own.</summary>
    public string? SteamApiKey
    {
        get => SecretStore.Unprotect(Db.GetSetting("stores.steam.key"));
        set => Db.SetSetting("stores.steam.key", SecretStore.Protect(Blank(value)));
    }

    // ---------- Duplicate games ----------

    /// <summary>How duplicates are found, as chosen in Settings > Library.</summary>
    public DuplicateOptions DuplicateOptions
    {
        get => new(Db.GetSetting("dupes.keepRegions") != "0", Blank(Db.GetSetting("dupes.region")) ?? "Europe");
        set
        {
            Db.SetSetting("dupes.keepRegions", value.KeepRegions ? "1" : "0");
            Db.SetSetting("dupes.region", value.PreferredRegion);
        }
    }

    /// <summary>Whether duplicates are taken out after every import.</summary>
    public bool RemoveDuplicatesOnImport
    {
        get => Db.GetSetting("dupes.auto") == "1";
        set => Db.SetSetting("dupes.auto", value ? "1" : "0");
    }

    // ---------- Intelligent game lists ----------

    /// <summary>
    /// The Retro Mania AI engine, used for everything but making media and info: intelligent lists, the theme
    /// designer, the Virtual Assistant and the rest. "ollama" (on this PC, free), "claude", or one of the
    /// OpenAI-compatible services in <see cref="Mania.Common.Ai.AiService.All"/>, each with the user's own key.
    /// </summary>
    public string ListAi
    {
        get => AiSetup.Engine;
        set => AiSetup.Engine = value;
    }

    public static bool IsAiEngine(string? id) => RetroMania.Core.Ai.AiSetup.IsEngine(id);

    /// <summary>The AI engine that tidies game info. Any engine can; until one is chosen it is the Retro Mania AI engine.</summary>
    public string InfoAi => InfoAiChoice ?? ListAi;

    /// <summary>The engine chosen for game info, or null while it follows the Retro Mania AI engine.</summary>
    public string? InfoAiChoice
    {
        get => Db.GetSetting("ai.info.engine") is { } ai && IsAiEngine(ai) ? ai : null;
        set => Db.SetSetting("ai.info.engine", Blank(value));
    }

    /// <summary>
    /// The AI engine that makes media (covers), or null for none. Only a service that makes pictures can; until
    /// one is chosen it is the Retro Mania AI engine when that makes pictures.
    /// </summary>
    public string? MediaAi
    {
        get
        {
            var ai = Db.GetSetting("ai.media.engine");
            return ai == "none" ? null : RetroMania.Core.Ai.OpenAiAssist.Supports(ai) ? ai
                : RetroMania.Core.Ai.OpenAiAssist.Supports(ListAi) ? ListAi : null;
        }
        set => Db.SetSetting("ai.media.engine", value ?? "none");
    }

    /// <summary>The user's key for one of the OpenAI-compatible services, stored encrypted for this Windows user.</summary>
    public string? AiKey(string service) => AiSetup.Key(service);

    public void SetAiKey(string service, string? key) => AiSetup.SetKey(service, key);

    /// <summary>The model chosen for one of the OpenAI-compatible services.</summary>
    public string AiModel(string service) => AiSetup.Model(service) ?? "";

    public void SetAiModel(string service, string? model) => AiSetup.SetModel(service, model);

    /// <summary>The address of the user's own choice of service, such as http://localhost:1234/v1 for LM Studio.</summary>
    public string CustomAiUrl
    {
        get => AiSetup.CustomUrl ?? "";
        set => AiSetup.CustomUrl = value;
    }

    /// <summary>A chat with one of the OpenAI-compatible services, as set up in Settings or as given.</summary>
    public Mania.Common.Ai.OpenAiChat AiChat(Mania.Common.Ai.AiService service, string? url = null, string? key = null, string? model = null) =>
        new(Http, service.Id == Mania.Common.Ai.AiService.Custom ? "The AI service" : service.Name,
            service.Id == Mania.Common.Ai.AiService.Custom ? url ?? CustomAiUrl : service.BaseUrl, key ?? AiKey(service.Id), model ?? AiModel(service.Id));

    public const string DefaultOllamaModel = Mania.Common.Ai.ModelGuide.DefaultOllama;

    // ---------- AI assisted image and info generation ----------

    /// <summary>Whether the AI may make covers: it is ticked in the order of media sources. Needs a service that makes pictures.</summary>
    public bool AiAssistPictures => MetadataSettings.Media.Uses(SourceKind.Ai);

    /// <summary>Whether the AI may tidy descriptions a search found: it is ticked in the order of info sources. Any AI engine can.</summary>
    public bool AiAssistInfo => MetadataSettings.Info.Uses(SourceKind.Ai);

    /// <summary>The picture model asked for on a service; the service's usual one unless the user typed another.</summary>
    public string AiImageModel(string service) => AiSetup.ImageModel(service)
        ?? RetroMania.Core.Ai.OpenAiAssist.ImageModels.GetValueOrDefault(service, "");

    public void SetAiImageModel(string service, string? model) => AiSetup.SetImageModel(service,
        Blank(model) is { } m && m != RetroMania.Core.Ai.OpenAiAssist.ImageModels.GetValueOrDefault(service) ? m : null);

    /// <summary>The most covers the AI may make in all, since each one is paid for. The user raises it when they want more.</summary>
    public int AiCoverLimit
    {
        get => int.TryParse(Db.GetSetting("ai.assist.limit"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 0 ? n : 25;
        set => Db.SetSetting("ai.assist.limit", Math.Max(0, value).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>How many covers the AI has made so far.</summary>
    public int AiCoversMade
    {
        get => int.TryParse(Db.GetSetting("ai.assist.made"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        private set => Db.SetSetting("ai.assist.made", value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Whether the engine for game info may search the web itself for a game nothing else knows. Off until the
    /// user asks, since each search is paid for. Turning it on sends games without a description for another look.
    /// </summary>
    public bool AiInfoWebSearch
    {
        get => Db.GetSetting("ai.info.websearch") == "1";
        set
        {
            var was = AiInfoWebSearch;
            Db.SetSetting("ai.info.websearch", value ? "1" : "0");
            if (value && !was && AiAssistInfo)
            {
                Db.RequeueGamesWithoutInfo();
                Metadata.Wake();
            }
        }
    }

    /// <summary>The most games the AI may search the web for in all, since each search is paid for.</summary>
    public int AiSearchLimit
    {
        get => int.TryParse(Db.GetSetting("ai.info.websearch.limit"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 0 ? n : 100;
        set => Db.SetSetting("ai.info.websearch.limit", Math.Max(0, value).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>How many games the AI has searched the web for so far, whether or not it found anything.</summary>
    public int AiSearchesMade
    {
        get => int.TryParse(Db.GetSetting("ai.info.websearch.made"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        private set => Db.SetSetting("ai.info.websearch.made", value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Stops searching once the user's limit is reached, and counts each game searched for.</summary>
    private sealed class LimitedResearch(RetroMania.Core.Ai.IAiResearch inner, AppServices services) : RetroMania.Core.Ai.IAiResearch
    {
        public async Task<string?> ResearchAsync(string title, string platform, int? year, CancellationToken ct)
        {
            if (services.AiSearchesMade >= services.AiSearchLimit)
                return null;
            services.AiSearchesMade++;
            return await inner.ResearchAsync(title, platform, year, ct).ConfigureAwait(false);
        }
    }

    /// <summary>The engine for game info as a searcher of the web; null when it can't search.</summary>
    /// <param name="skill">The Game Details skill to go by, when it is not the one in use.</param>
    internal RetroMania.Core.Ai.IAiResearch? Researcher(Mania.Common.Ai.Skills.AiSkill? skill = null) =>
        InfoAi == "claude" ? new RetroMania.Core.Ai.ClaudeResearch(ClaudeApiKey, ClaudeModel, skill)
        : InfoAi == "openai" && Mania.Common.Ai.AiService.Find(InfoAi) is { } openAi ? new RetroMania.Core.Ai.OpenAiResearch(AiChat(openAi), skill)
        : null;

    /// <summary>
    /// The AI helper for look-ups: the engine chosen for info tidies descriptions when the AI is ticked for info,
    /// and the engine chosen for media paints covers when the AI is ticked for media. Null when neither applies.
    /// </summary>
    private RetroMania.Core.Ai.IAiAssist? Assistant()
    {
        var writer = AiAssistInfo ? AiJson(InfoAi) : null;
        RetroMania.Core.Ai.IAiAssist? painter =
            AiAssistPictures && Mania.Common.Ai.AiService.Find(MediaAi) is { } service
                ? new LimitedAssist(new RetroMania.Core.Ai.OpenAiAssist(AiChat(service), AiImageModel(service.Id)), this)
                : null;
        var researcher = !AiAssistInfo || !AiInfoWebSearch ? null : Researcher();
        if (researcher is not null)
            researcher = new LimitedResearch(researcher, this);
        return writer is null && painter is null ? null : new RetroMania.Core.Ai.SplitAssist(writer, painter, researcher);
    }

    /// <summary>Stops making covers once the user's limit is reached, and counts each one made.</summary>
    private sealed class LimitedAssist(RetroMania.Core.Ai.IAiAssist inner, AppServices services) : RetroMania.Core.Ai.IAiAssist
    {
        public Task<string?> TidyAsync(string title, string platform, string foundText, CancellationToken ct) =>
            inner.TidyAsync(title, platform, foundText, ct);

        public async Task<byte[]?> CoverAsync(string title, string platform, int? year, string? genre, string? description, CancellationToken ct)
        {
            if (services.AiCoversMade >= services.AiCoverLimit)
                return null;
            var bytes = await inner.CoverAsync(title, platform, year, genre, description, ct).ConfigureAwait(false);
            if (bytes is not null)
                services.AiCoversMade++;
            return bytes;
        }
    }

    /// <summary>"1" once the setup wizard has been shown, or wasn't needed because the library already had games.</summary>
    public const string SetupDoneSetting = "setup.done";

    /// <summary>"1" when the wizard should open once more at the next start, because the library moved during it.</summary>
    public const string SetupResumeSetting = "setup.resume";

    /// <summary>The games in the library that are the user's own files, not ones listed from a store.</summary>
    public int OwnGames() => Db.GetPlatformCounts()
        .Where(c => PlatformCatalog.All.FirstOrDefault(p => p.Id == c.PlatformId) is not { IsStore: true })
        .Sum(c => c.Games);

    /// <summary>
    /// True when the setup wizard should open by itself: it never has, and there are no games yet. A library
    /// that already has games (an update from an earlier version, or a restored backup) is past needing it.
    /// </summary>
    public bool NeedsSetupWizard()
    {
        // The library was moved from inside the wizard: it carries on in the new place.
        if (Db.GetSetting(SetupResumeSetting) == "1")
        {
            Db.SetSetting(SetupResumeSetting, null);
            return true;
        }
        if (Db.GetSetting(SetupDoneSetting) == "1")
            return false;
        if (OwnGames() == 0)
            return true;
        Db.SetSetting(SetupDoneSetting, "1");
        return false;
    }

    private readonly Mania.Common.Ai.AiSettings _sharedAi;

    /// <summary>The AI engine, models and keys, shared with the other Mania programs.</summary>
    private RetroMania.Core.Ai.AiSetup AiSetup { get; }

    /// <summary>Installs the Ollama the Mania programs share, and notes where it is for the others.</summary>
    public async Task InstallOllamaAsync(IProgress<(string Status, double Fraction)> progress, CancellationToken ct)
    {
        await Ollama.InstallAsync(progress, ct).ConfigureAwait(false);
        _sharedAi.SetOllamaFolder(Ollama.Folder);
    }

    /// <summary>The Ollama the Mania programs share, when the user had one of them install it.</summary>
    public Mania.Common.Ai.OllamaLocal Ollama { get; }

    private Mania.Common.Ai.OllamaKeeper? _ollamaKeeper;

    /// <summary>
    /// Keeps the shared Ollama running while Retro Mania is open and it is the engine for one of the jobs, whatever the
    /// other Mania programs do.
    /// </summary>
    public void KeepOllama() => _ollamaKeeper ??= new(() => Ollama.IsInstalled && (ListAi == "ollama" || InfoAi == "ollama") ? Ollama : null);

    /// <summary>As Retro Mania closes: the last Mania program to do this stops the shared Ollama.</summary>
    public void LetGoOfOllama()
    {
        _ollamaKeeper?.Dispose();
        Ollama.Dispose();
    }

    /// <summary>The Claude model that writes lists and designs themes.</summary>
    public string ClaudeModel
    {
        get => AiSetup.Model("claude") ?? Mania.Common.Ai.ModelGuide.DefaultClaude;
        set => AiSetup.SetModel("claude", value);
    }

    /// <summary>The Ollama model that writes lists.</summary>
    public string OllamaModel
    {
        get => AiSetup.Model("ollama") ?? DefaultOllamaModel;
        set => AiSetup.SetModel("ollama", value);
    }

    /// <summary>The user's own Anthropic API key, stored encrypted for this Windows user.</summary>
    public string? ClaudeApiKey
    {
        get => AiSetup.Key("claude");
        set => AiSetup.SetKey("claude", value);
    }

    /// <summary>The AI chosen in Settings, or why it can't be used yet.</summary>
    public IListWriter ListWriter() => ListAi == "claude" ? new ClaudeListWriter(ClaudeApiKey, ClaudeModel)
        : Mania.Common.Ai.AiService.Find(ListAi) is { } service ? new RetroMania.Core.Ai.OpenAiListWriter(AiChat(service))
        // The shared Ollama is started when it is needed and not already answering.
        : new RetroMania.Core.Ai.StartedListWriter(new OllamaListWriter(Http, OllamaModel), ct => Ollama.EnsureRunningAsync(ct));

    /// <summary>Game manuals from the retrokit library on the Internet Archive, kept in the library's Manuals folder.</summary>
    public RetroMania.Core.Companion.ManualLibrary Manuals => field ??= new(Http,
        Path.Combine(Paths.DataFolder, "cache", "manuals"), Path.Combine(Paths.DataFolder, "Manuals"));

    /// <summary>Smart Fix, set up with the user's duplicate rules and artwork choices.</summary>
    public RetroMania.Core.Library.SmartFix SmartFix() => new(Db, Roots, DuplicateOptions,
        platformId => Bios.Groups.Count == 0 ? [] : Bios.MissingBlocking(platformId).Select(m => m.Group.Label).ToList(),
        Launcher.EmulatorProblem);

    /// <summary>
    /// An AI engine, for any question whose answer is JSON. Without a name it is the Retro Mania AI engine, which
    /// the Virtual Assistant uses; game info names the engine chosen for it.
    /// </summary>
    public Mania.Common.Ai.IAiJson AiJson(string? engine = null) => (engine ??= ListAi) == "claude" ? new Mania.Common.Ai.ClaudeJson(ClaudeApiKey, ClaudeModel)
        : Mania.Common.Ai.AiService.Find(engine) is { } service ? new Mania.Common.Ai.OpenAiJson(AiChat(service))
        : new Mania.Common.Ai.OllamaJson(Http, OllamaModel, ct => Ollama.EnsureRunningAsync(ct));

    /// <summary>The AI chosen in Settings, for designing themes from a description in the theme editor.</summary>
    public RetroMania.Core.Themes.IThemeDesigner ThemeDesigner() => ListAi == "claude" ? new RetroMania.Core.Themes.ClaudeThemeDesigner(ClaudeApiKey, ClaudeModel)
        : Mania.Common.Ai.AiService.Find(ListAi) is { } service ? new RetroMania.Core.Ai.OpenAiThemeDesigner(AiChat(service))
        : new RetroMania.Core.Ai.StartedThemeDesigner(new RetroMania.Core.Themes.OllamaThemeDesigner(Http, OllamaModel), ct => Ollama.EnsureRunningAsync(ct));

    /// <summary>What the AI is told about the library: its machines and the genres its games use.</summary>
    public ListContext ListContext()
    {
        var platforms = Db.GetPlatformCounts()
            .Select(c => (Count: c, Info: PlatformCatalog.Find(c.PlatformId)))
            .Where(x => x.Info is not null)
            .Select(x => new ListPlatform(x.Info!.Id, x.Info.Name, x.Info.Maker, x.Count.Games))
            .ToList();
        var genres = Db.GetGenreCounts().Select(g => g.Genre).ToList();
        return new ListContext(platforms, genres);
    }

    // ---------- RetroAchievements ----------

    public RaClient RetroAchievements { get; }
    public RaMatcher RaMatcher { get; }

    /// <summary>The user's RetroAchievements username.</summary>
    public string? RaUser
    {
        get => Blank(Db.GetSetting("ra.user"));
        set => Db.SetSetting("ra.user", Blank(value));
    }

    /// <summary>The user's own RetroAchievements web API key, stored encrypted for this Windows user.</summary>
    public string? RaKey
    {
        get => SecretStore.Unprotect(Db.GetSetting("ra.key"));
        set => Db.SetSetting("ra.key", SecretStore.Protect(Blank(value)));
    }

    /// <summary>The user's RetroAchievements password, only for signing RetroArch in. Stored encrypted.</summary>
    public string? RaPassword
    {
        get => SecretStore.Unprotect(Db.GetSetting("ra.password"));
        set => Db.SetSetting("ra.password", SecretStore.Protect(Blank(value)));
    }

    /// <summary>Whether RetroArch is signed in to RetroAchievements when Retro Mania starts a game.</summary>
    public bool RaInRetroArch
    {
        get => Db.GetSetting("ra.retroarch") == "1";
        set => Db.SetSetting("ra.retroarch", value ? "1" : "0");
    }

    /// <summary>Hardcore mode: no save states or slow motion, and achievements count double on the site.</summary>
    public bool RaHardcore
    {
        get => Db.GetSetting("ra.hardcore") == "1";
        set => Db.SetSetting("ra.hardcore", value ? "1" : "0");
    }

    public bool HasRetroAchievements => RaUser is not null && RaKey is not null;

    /// <summary>RetroArch's own achievement settings for this game, so the user earns achievements as they play.</summary>
    private IReadOnlyList<string> RetroAchievementsLines()
    {
        if (!RaInRetroArch || RaUser is not { } user || user.Contains('"', StringComparison.Ordinal))
            return [];
        var lines = new List<string>
        {
            "cheevos_enable = \"true\"",
            $"cheevos_username = \"{user}\"",
            $"cheevos_hardcore_mode_enable = \"{(RaHardcore ? "true" : "false")}\"",
        };
        // RetroArch swaps the password for a token after its first sign-in, and keeps the token itself.
        if (RaPassword is { } password && !password.Contains('"', StringComparison.Ordinal))
            lines.Add($"cheevos_password = \"{password}\"");
        return lines;
    }

    /// <summary>Whether a store's games are shown and kept up to date. Every store is on until switched off.</summary>
    /// <summary>Free remakes of old games: the ones installed, and how to install more.</summary>
    public RemakeLibrary Remakes { get; }

    /// <summary>The list of remakes that can be found and installed.</summary>
    public RemakeCatalog RemakeCatalog { get; }

    /// <summary>itch.io's public lists of free Windows games, for browsing.</summary>
    public RetroMania.Core.Remakes.ItchFeed Itch { get; }

    /// <summary>The PC Game Pass catalogue, for subscribers who want its games listed under Xbox.</summary>
    public GamePassCatalog GamePass { get; }

    /// <summary>True when the user has said they have Game Pass and want its games listed, ready to install.</summary>
    public bool ShowGamePass
    {
        get => Db.GetSetting(GamePassCatalog.Setting) == "1";
        set => Db.SetSetting(GamePassCatalog.Setting, value ? "1" : "0");
    }

    /// <summary>
    /// Whether a store's games are shown. A store whose app isn't on this PC is switched off, and stays off
    /// after it is installed until the user switches it on in Settings.
    /// </summary>
    public bool StoreEnabled(string storeId)
    {
        var key = $"stores.{storeId}.enabled";
        if (Db.GetSetting(key) == "0")
            return false;
        if (Stores.Apps.FirstOrDefault(s => s.Id == storeId) is { IsPresent: false })
        {
            Db.SetSetting(key, "0");
            return false;
        }
        return true;
    }

    public void SetStoreEnabled(string storeId, bool enabled) => Db.SetSetting($"stores.{storeId}.enabled", enabled ? "1" : "0");

    /// <summary>Reads every store and updates the library, then lets the info lookups run for anything new.</summary>
    public async Task<StoreSyncResult> SyncStoresAsync(CancellationToken ct = default)
    {
        var result = await Stores.SyncAsync(Http, SteamApiKey, null, ct, StoreEnabled,
            ShowGamePass ? token => GamePass.GetAsync(token) : null);
        if (result.Added > 0)
            Metadata.Wake();
        return result;
    }

    /// <summary>A store game is always there to play or install; other games need the drive their files are on.</summary>
    public bool IsAvailable(GameRecord game) =>
        PlatformCatalog.Find(game.PlatformId) is { IsStore: true } || Roots.IsAvailable(game.PrimaryRootId);

    // ---------- The user's own artwork and videos ----------

    /// <summary>The media library folder inside the library, searched before any website.</summary>
    public string MediaLibraryFolder => Path.Combine(Paths.DataFolder, "Media Library");

    /// <summary>Where an imported game collection (C64 Dreams, eXoDOS) lives inside the library.</summary>
    public string CollectionFolder(string name) => Path.Combine(Paths.DataFolder, "Collections", name);

    /// <summary>The setting that names the theme in use (a theme's id).</summary>
    public const string ThemeSetting = "theme.id";

    /// <summary>The built-in themes and the user's own, kept in the library's Themes folder.</summary>
    public RetroMania.Core.Themes.ThemeStore Themes => field ??= new(Path.Combine(Paths.DataFolder, "Themes"));

    /// <summary>True when Retro Mania wears whichever theme Theme Mania last applied to the Mania programs.</summary>
    public bool FollowsSuiteTheme => Db.GetSetting(ThemeSetting) == Mania.Common.Suite.ManiaSuite.FollowId;

    private string? MainThemeId => RetroMania.Core.Themes.ThemeManiaThemes.Resolve(Db.GetSetting(ThemeSetting));

    /// <summary>Wears the suite's theme from now on. Returns what went wrong, if anything.</summary>
    public string? FollowSuiteTheme()
    {
        Db.SetSetting(ThemeSetting, Mania.Common.Suite.ManiaSuite.FollowId);
        return ApplySavedTheme();
    }

    /// <summary>
    /// Puts the theme named in the settings on screen, or the default when it can't be used.
    /// Returns what went wrong, if anything. Call on the UI thread.
    /// </summary>
    public string? ApplySavedTheme()
    {
        var (theme, problem) = Themes.LoadOrDefault(MainThemeId);
        ThemeService.Apply(theme, theme.BuiltIn ? null : Themes.FolderOf(theme.Id));
        return problem is null ? null : problem + " The default theme is being used.";
    }

    /// <summary>Changes the theme in use and remembers it.</summary>
    public void UseTheme(RetroMania.Core.Themes.Theme theme)
    {
        Db.SetSetting(ThemeSetting, theme.Id);
        ThemeService.Apply(theme, theme.BuiltIn ? null : Themes.FolderOf(theme.Id));
    }

    /// <summary>This week's challenges, from the play history and the machines with games to play.</summary>
    public IReadOnlyList<RetroMania.Core.Library.Challenge> WeeklyChallenges()
    {
        var machines = Db.GetPlatformCounts().Where(c => c.Games > 0).Select(c => PlatformCatalog.Find(c.PlatformId))
            .Where(p => p is { IsStore: false, IsReading: false }).Select(p => (p!.Id, p.Name)).ToList();
        return RetroMania.Core.Library.Challenges.ForWeek(Db.GetPlayedSessions(), machines, DateTime.Now);
    }

    // ---------- Saves and play history shared between PCs ----------

    private const string SyncFolderSetting = "sync.folder";
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    /// <summary>The folder every PC shares (inside OneDrive, Dropbox and the like), or null when syncing is off.</summary>
    public string? SyncFolder
    {
        get => Blank(Db.GetSetting(SyncFolderSetting));
        set => Db.SetSetting(SyncFolderSetting, value ?? "");
    }

    /// <summary>What the last sync did, or why it couldn't; empty before the first.</summary>
    public string SyncStatus { get; private set; } = "";

    /// <summary>The folders of saves that are shared: Retro Mania's save states, and RetroArch's in-game saves.</summary>
    private List<(string Name, string Local)> SyncedFolders()
    {
        var folders = new List<(string, string)> { ("states", Paths.SaveStates) };
        if (RetroArch is { IsInstalled: true } ra)
            folders.Add(("retroarch-saves", Path.Combine(Path.GetDirectoryName(ra.Executable)!, "saves")));
        return folders;
    }

    /// <summary>Syncs now. Does nothing when no folder is set or a game is running; one sync at a time.</summary>
    public async Task<string> SyncNowAsync(CancellationToken ct = default)
    {
        if (SyncFolder is not { } shared)
            return "";
        if (Launcher.Playing is not null)
            return SyncStatus;
        await _syncGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var folders = SyncedFolders();
            var result = await Task.Run(() => RetroMania.Core.Library.SaveSync.Run(Db, shared, Environment.MachineName, folders, ct), ct).ConfigureAwait(false);
            SyncStatus = $"Synced at {DateTime.Now:HH:mm}. {result.Text}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            SyncStatus = "Couldn't sync: " + e.Message;
        }
        finally
        {
            _syncGate.Release();
        }
        return SyncStatus;
    }

    /// <summary>Syncs without holding anything up: at the start, and after each game.</summary>
    public void SyncInBackground()
    {
        if (SyncFolder is not null)
            _ = Task.Run(async () =>
            {
                try
                {
                    await SyncNowAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            });
    }

    /// <summary>The Virtual Assistant's voice: listening and reading aloud.</summary>
    public VoiceService Voice => field ??= new VoiceService(this);

    private readonly object _usageLock = new();
    private string? _screensJson;
    private IReadOnlyDictionary<string, int> _screens = new Dictionary<string, int>();

    /// <summary>What the AI has been used for this month, one line per job and engine; empty when it hasn't been.</summary>
    public IReadOnlyList<string> AiUsageThisMonth() =>
        Mania.Common.Ai.AiUsage.Describe(Mania.Common.Ai.AiUsage.Read(Db.GetSetting(Mania.Common.Ai.AiUsage.Key(DateTime.Now))));

    // ---------- A theme of its own for a machine ----------

    private const string MachineThemePrefix = "theme.platform.";

    /// <summary>Raised when a machine is given a theme of its own, or loses it.</summary>
    public event Action? MachineThemesChanged;

    /// <summary>The theme a machine or store has of its own, or null when it uses the main one.</summary>
    public string? MachineThemeId(string platformId) => Blank(Db.GetSetting(MachineThemePrefix + platformId));

    /// <summary>Gives a machine or store a theme of its own; null goes back to the main theme.</summary>
    public void SetMachineTheme(string platformId, string? themeId)
    {
        Db.SetSetting(MachineThemePrefix + platformId, themeId ?? "");
        MachineThemesChanged?.Invoke();
    }

    /// <summary>
    /// Puts on screen the theme for the page that is showing: the machine's own when it has one, the main theme
    /// otherwise. Does nothing while a theme is being edited, or when that theme is already showing.
    /// Call on the UI thread.
    /// </summary>
    public void ApplyThemeFor(string? platformId)
    {
        if (ThemeService.IsDraft)
            return;
        var id = (platformId is null ? null : MachineThemeId(platformId)) ?? MainThemeId;
        var (theme, _) = Themes.LoadOrDefault(id);
        if (theme.Id != ThemeService.Current.Id)
            ThemeService.Apply(theme, theme.BuiltIn ? null : Themes.FolderOf(theme.Id));
    }

    /// <summary>Other folders that hold the user's artwork and videos, left where they are.</summary>
    public IReadOnlyList<string> ExtraMediaFolders
    {
        get => (Db.GetSetting(MetaPrefix + "localFolders") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);
        set
        {
            Db.SetSetting(MetaPrefix + "localFolders", value.Count == 0 ? null : string.Join('|', value));
            _metadataSettings = null;
            Metadata.Local.Refresh();
        }
    }

    /// <summary>The kinds of artwork and video to fetch. All of them unless the user has chosen.</summary>
    public IReadOnlySet<string> MediaTypes
    {
        get => Db.GetSetting(MetaPrefix + "mediaTypes") is { } saved
            ? saved.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(MediaType.All.Contains).ToHashSet(StringComparer.Ordinal)
            : MediaType.All.ToHashSet(StringComparer.Ordinal);
        set
        {
            Db.SetSetting(MetaPrefix + "mediaTypes", string.Join(',', MediaType.All.Where(value.Contains)));
            _metadataSettings = null;
        }
    }

    /// <summary>The kinds shown as a game's main picture, best first: the first one a game has is used.</summary>
    public SourceOrder MainDisplay
    {
        get => MediaDisplay.ParseMain(Db.GetSetting("display.media.main"));
        set => Db.SetSetting("display.media.main", value.Text);
    }

    /// <summary>The kinds of picture shown as thumbnails under a game's main picture, in the order they are shown.</summary>
    public SourceOrder ThumbDisplay
    {
        get => MediaDisplay.ParseThumbs(Db.GetSetting("display.media.thumbs"));
        set => Db.SetSetting("display.media.thumbs", value.Text);
    }

    /// <summary>Makes the media library folder, with a note on how to lay it out.</summary>
    private void PrepareMediaLibrary()
    {
        try
        {
            Directory.CreateDirectory(MediaLibraryFolder);
            var note = Path.Combine(MediaLibraryFolder, "How to arrange this folder.txt");
            if (!File.Exists(note))
                File.WriteAllText(note, MediaLibraryNote);
        }
        catch (IOException)
        {
            // A read-only or missing drive: the folder is simply not searched.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private const string MediaLibraryNote =
        """
        Retro Mania looks in this folder for artwork and videos before it goes online.
        Copy your own collection in here, one folder per machine, with a folder per kind of picture:

            Media Library\SNES\Box - Front\Super Metroid (Europe).png
            Media Library\SNES\Screenshots\Super Metroid (Europe).png
            Media Library\SNES\Videos\Super Metroid (Europe).mp4

        Machine folders can be named the usual ways ("SNES", "Super Nintendo Entertainment System",
        "Nintendo - Super Nintendo Entertainment System", "snes"), and the order can be swapped
        ("Videos\SNES\..."). Kinds it understands: box art front and back, title screens, screenshots
        or snaps, logos, wheels and marquees, fan art and backgrounds, and videos.

        Files are matched by the game's No-Intro or Redump name, then by the ROM's file name, then by title.
        Pictures are copied into Retro Mania's artwork; videos are played from here.

        Collections kept somewhere else can be added in Settings > Artwork and info instead of copied.
        """;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public string? RetroArchFolder
    {
        get => Db.GetSetting(RetroArchFolderKey);
        set
        {
            Db.SetSetting(RetroArchFolderKey, value);
            ForgetEmulators();
        }
    }

    /// <summary>Open straight into Big Screen, for a PC under the TV.</summary>
    public bool StartInBigScreen
    {
        get => Db.GetSetting(StartBigScreenKey) == "1";
        set => Db.SetSetting(StartBigScreenKey, value ? "1" : "0");
    }

    // ---------- Bezels ----------

    public BezelProject Bezels { get; }

    /// <summary>Pictures and descriptions of the consoles and computers.</summary>
    public Machines Machines { get; }

    /// <summary>Publisher Spotlight's logos, kept in the library once downloaded.</summary>
    public RetroMania.Core.Publishers.PublisherLogos PublisherLogos { get; }

    /// <summary>Show The Bezel Project's bezels around RetroArch games. On unless turned off.</summary>
    public bool BezelsEnabled
    {
        get => Db.GetSetting("bezels.enabled") != "0";
        set => Db.SetSetting("bezels.enabled", value ? "1" : "0");
    }

    public BezelStyle BezelStyle
    {
        get => Db.GetSetting("bezels.style") == "system" ? BezelStyle.System : BezelStyle.Game;
        set => Db.SetSetting("bezels.style", value == BezelStyle.System ? "system" : "game");
    }

    /// <summary>Use the console's general bezel for a game that has none of its own.</summary>
    public bool BezelSystemFallback
    {
        get => Db.GetSetting("bezels.fallback") != "0";
        set => Db.SetSetting("bezels.fallback", value ? "1" : "0");
    }

    /// <summary>
    /// Downloads the bezels for games added since a time, by the bezel settings, so they are there before a
    /// game is first played. Quiet: a bezel that can't be had now is fetched when the game is played instead.
    /// </summary>
    public async Task PrefetchBezelsAsync(DateTime sinceUtc, CancellationToken ct)
    {
        if (!BezelsEnabled)
            return;
        try
        {
            var region = MetadataSettings.Region;
            var style = BezelStyle;
            var fallback = BezelSystemFallback;
            foreach (var platform in PlatformCatalog.All.Where(p => BezelProject.Supports(p.Id)))
            {
                var games = await Task.Run(() => Db.QueryGames(new GameQuery(PlatformId: platform.Id, Limit: int.MaxValue)), ct).ConfigureAwait(false);
                foreach (var game in games)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!DateTime.TryParse(game.AddedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var added)
                        || added.ToUniversalTime() < sinceUtc || DisplaySettings.FromJson(game.Display) is { Bezel: false }
                        || Db.GetFiles(game.Id).FirstOrDefault() is not { } first)
                        continue;
                    await Bezels.OverlayForAsync(game, platform.Id, Path.GetFileNameWithoutExtension(first.RelativePath), region, style, fallback, ct).ConfigureAwait(false);
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
        }
    }

    /// <summary>The Bezel Project's arcade bezels, for standalone MAME.</summary>
    public RetroMania.Core.Mame.MameBezels MameBezels { get; }

    /// <summary>Before an arcade game starts: fetches its bezel if MAME has no artwork for it. Never holds the game up for long.</summary>
    private async Task MameBezelAsync(GameRecord game, string set, CancellationToken ct)
    {
        if (!BezelsEnabled || DisplaySettings.FromJson(game.Display) is { Bezel: false } || Mame is not { IsInstalled: true } mame)
            return;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            await MameBezels.EnsureAsync(mame.InstallFolder, set, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            // No bezel this time; it is tried again the next time the game is played.
        }
    }

    /// <summary>
    /// Adds the games that came with Amiga Forever and C64 Forever to the library, where they are, leaving out the
    /// ones already there. Returns how many were added; nothing when neither program is installed.
    /// </summary>
    public async Task<int> ImportRetroPlatformGamesAsync(CancellationToken ct = default)
    {
        var folders = await Task.Run(RetroMania.Core.Emulators.RetroPlatformAdapter.GameFolders, ct).ConfigureAwait(false);
        if (folders.Count == 0)
            return 0;
        var started = DateTime.UtcNow.AddSeconds(-2);
        var scanner = new RetroMania.Core.Import.RomScanner(Db, new RetroMania.Core.Import.ScanOptions { RdbFolder = RetroArch?.RdbFolder });
        var games = await Task.Run(() => scanner.ScanAsync(folders, null, ct), ct).ConfigureAwait(false);
        var importer = new RetroMania.Core.Import.LibraryImporter(Db, Paths.ManagedRoms);
        var result = await Task.Run(() => importer.ImportAsync(games, RetroMania.Core.Import.ImportMode.LeaveInPlace, null, ct), ct).ConfigureAwait(false);
        if (result.Added > 0)
        {
            _ = PrefetchBezelsAsync(started, CancellationToken.None);
            if (RemoveDuplicatesOnImport)
            {
                var options = DuplicateOptions;
                foreach (var platform in games.Select(g => g.Platform?.Id).OfType<string>().Distinct().ToList())
                    await Task.Run(() => RetroMania.Core.Library.Duplicates.Run(Db, options, platform), ct).ConfigureAwait(false);
            }
            Metadata.Wake();
        }
        return result.Added;
    }

    private Task? _mameBezelRun;

    /// <summary>What the background arcade bezel download is doing, or empty when it isn't running.</summary>
    public string MameBezelStatus { get; private set; } = "";

    private sealed class Report(Action<string> to) : IProgress<string>
    {
        void IProgress<string>.Report(string value) => to(value);
    }

    /// <summary>
    /// Fetches the arcade bezels in the background, as Settings, Bezels does, unless that is already under way or
    /// bezels are switched off. Used after MAME games are imported; failures are left for the button in Settings.
    /// </summary>
    public bool StartMameBezelDownload()
    {
        if (!BezelsEnabled || Mame is not { IsInstalled: true } || _mameBezelRun is { IsCompleted: false })
            return false;
        _mameBezelRun = Task.Run(async () =>
        {
            try
            {
                MameBezelStatus = "Fetching the list of arcade bezels…";
                await DownloadMameBezelsAsync(new Report(s => MameBezelStatus = s), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException or TaskCanceledException or UnauthorizedAccessException)
            {
            }
            finally
            {
                MameBezelStatus = "";
            }
        });
        return true;
    }

    /// <summary>
    /// Downloads the bezel of every arcade game in the library that MAME has no artwork for. Returns how many
    /// were added, how many games The Bezel Project has none for, and how many already had artwork.
    /// </summary>
    public async Task<(int Added, int None, int Had)> DownloadMameBezelsAsync(IProgress<string>? progress, CancellationToken ct)
    {
        if (Mame is not { IsInstalled: true } mame)
            throw new InvalidOperationException("MAME isn't set up yet. Set it up in Import Games, Import MAME.");
        var names = await MameBezels.NamesAsync(ct).ConfigureAwait(false);
        var games = await Task.Run(() => Db.QueryGames(new GameQuery(PlatformId: "arcade", Limit: int.MaxValue)), ct).ConfigureAwait(false);
        int added = 0, none = 0, had = 0, done = 0;
        foreach (var game in games)
        {
            ct.ThrowIfCancellationRequested();
            done++;
            var set = game.Serial ?? (Db.GetFiles(game.Id).FirstOrDefault() is { } f ? Path.GetFileNameWithoutExtension(f.RelativePath) : null);
            if (set is null)
                continue;
            if (RetroMania.Core.Mame.MameBezels.HasArtwork(mame.InstallFolder, set))
            {
                had++;
                // A bezel made before games with two screens were catered for is put right.
                RetroMania.Core.Mame.MameBezels.Refit(mame.InstallFolder, set, MameBezels.Screens?.Invoke(set) ?? 1);
            }
            else if (!names.Contains(set))
                none++;
            else if (await MameBezels.EnsureAsync(mame.InstallFolder, set, ct).ConfigureAwait(false))
            {
                added++;
                progress?.Report($"Downloading arcade bezels: {added:N0} so far, game {done:N0} of {games.Count:N0}…");
            }
            else
            {
                none++;
            }
        }
        return (added, none, had);
    }

    private async Task<IReadOnlyList<string>> BezelLinesAsync(GameRecord game, PlatformInfo platform, string fileStem, CancellationToken ct)
    {
        if (!BezelsEnabled || !DisplaySettings.For(platform.Id, game.Display).Bezel)
            return BezelProject.RetroArchLines(null);
        // A slow connection never holds a game up for long: no bezel this time, it is tried again next time.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        var cfg = await Bezels.OverlayForAsync(game, platform.Id, fileStem, MetadataSettings.Region, BezelStyle, BezelSystemFallback, timeout.Token).ConfigureAwait(false);
        return BezelProject.RetroArchLines(cfg);
    }

    public bool AutoResume
    {
        get => Db.GetSetting(AutoResumeKey) == "1";
        set
        {
            Db.SetSetting(AutoResumeKey, value ? "1" : "0");
            ForgetEmulators();
        }
    }

    private void ForgetEmulators()
    {
        _retroArch = null;
        _dolphin = null;
        _pcsx2 = null;
        _mame = null;
        _standalone.Clear();
    }

    private readonly Dictionary<EmulatorKind, StandaloneAdapter?> _standalone = [];

    /// <summary>RPCS3, xemu, Xenia, Cemu or Azahar: null when it isn't on this PC.</summary>
    public StandaloneAdapter? Standalone(EmulatorKind kind)
    {
        if (_standalone.TryGetValue(kind, out var known))
            return known;
        // "Not here" is remembered too, so the drives aren't searched again until a folder is set.
        if (StandaloneEmulators.For(kind) is not { } spec)
            return null;
        return _standalone[kind] = ResolveFolder(kind, spec.ExeName, () => StandaloneAdapter.Detect(spec)) is { } folder ? new StandaloneAdapter(spec, folder) : null;
    }

    /// <summary>The folder set for a standalone emulator, or null to detect it.</summary>
    public string? GetEmulatorFolder(EmulatorKind kind) => kind == EmulatorKind.RetroArch
        ? RetroArchFolder
        : Db.GetSetting($"emulator.{kind.ToString().ToLowerInvariant()}.folder");

    public void SetEmulatorFolder(EmulatorKind kind, string? folder)
    {
        if (kind == EmulatorKind.RetroArch)
            RetroArchFolder = folder;
        else
            Db.SetSetting($"emulator.{kind.ToString().ToLowerInvariant()}.folder", folder);
        ForgetEmulators();
    }

    /// <summary>Uses the folder setting when it holds the exe, otherwise looks in the usual places and remembers what it finds.</summary>
    private string? ResolveFolder(EmulatorKind kind, string exe, Func<string?> detect)
    {
        var folder = GetEmulatorFolder(kind);
        if (!string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, exe)))
            return folder;
        var managed = Installer.FolderFor(kind);
        folder = File.Exists(Path.Combine(managed, exe)) ? managed : detect();
        if (folder is not null)
            Db.SetSetting(kind == EmulatorKind.RetroArch ? RetroArchFolderKey : $"emulator.{kind.ToString().ToLowerInvariant()}.folder", folder);
        return folder;
    }

    public DolphinAdapter? Dolphin
    {
        get
        {
            if (_dolphin is not null)
                return _dolphin;
            var folder = ResolveFolder(EmulatorKind.Dolphin, DolphinAdapter.ExeName, DolphinAdapter.Detect);
            return folder is null ? null : _dolphin = new DolphinAdapter(folder, Paths.Playlists);
        }
    }

    public Pcsx2Adapter? Pcsx2
    {
        get
        {
            if (_pcsx2 is not null)
                return _pcsx2;
            var folder = ResolveFolder(EmulatorKind.Pcsx2, Pcsx2Adapter.ExeName, Pcsx2Adapter.Detect);
            if (folder is null)
                return null;
            return _pcsx2 = new Pcsx2Adapter(new Pcsx2Options
            {
                InstallFolder = folder,
                BiosFolder = Ps2BiosFolder,
                SaveStateFolder = Path.Combine(Paths.SaveStates, "pcsx2"),
                Managed = EmulatorDetection.IsInside(folder, Paths.Emulators),
                AutoSaveAndResume = AutoResume,
            });
        }
    }

    public MameAdapter? Mame
    {
        get
        {
            if (_mame is not null)
                return _mame;
            var folder = ResolveFolder(EmulatorKind.Mame, MameAdapter.ExeName, MameAdapter.Detect);
            if (folder is null)
                return null;
            return _mame = new MameAdapter(folder) { RomFolders = MameRomFolders, AutoSaveAndResume = AutoResume };
        }
    }

    /// <summary>The newest MAME release, checked at most once a day. Null until known.</summary>
    public string? LatestMame => Db.GetSetting("mame.latest");

    public async System.Threading.Tasks.Task<string?> CheckLatestMameAsync(bool now = false, System.Threading.CancellationToken ct = default)
    {
        if (!now && Db.GetSetting("mame.latestcheckedat") is { } at &&
            DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when) &&
            when > DateTime.UtcNow.AddDays(-1))
            return LatestMame;
        try
        {
            var (_, version) = await Installer.FindLatestAsync(EmulatorKind.Mame, ct);
            Db.SetSetting("mame.latest", version);
            Db.SetSetting("mame.latestcheckedat", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or System.Threading.Tasks.TaskCanceledException or InstallException)
        {
            if (now)
                throw;
        }
        return LatestMame;
    }

    /// <summary>
    /// A line for the status bar when MAME needs attention: a newer release, or a MAME updated since
    /// the arcade sets were last checked.
    /// </summary>
    public string? MameNotice()
    {
        if (Mame is not { } mame || mame.Version is not { } version)
            return null;
        if (Arcade.ImportedVersion is { } imported && MameAdapter.VersionNumber(version) > MameAdapter.VersionNumber(imported))
            return $"MAME is now {version}. Check your arcade sets again from Import Games, Import MAME.";
        if (LatestMame is { } latest && MameAdapter.VersionNumber(latest) > MameAdapter.VersionNumber(version))
            return $"MAME {latest} is out (you have {version}). Update it in Settings → Emulators.";
        return null;
    }

    /// <summary>Folders of MAME sets besides MAME's own roms folder. Found on first use, then remembered.</summary>
    public IReadOnlyList<string> MameRomFolders
    {
        get
        {
            if (Db.GetSetting("mame.romfolders") is { } saved)
                return saved.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var found = MameLibrary.DetectRomFolders(GetEmulatorFolder(EmulatorKind.Mame));
            Db.SetSetting("mame.romfolders", string.Join('\n', found));
            return found;
        }
        set
        {
            Db.SetSetting("mame.romfolders", string.Join('\n', value));
            _mame = null;
        }
    }

    /// <summary>The RetroArch adapter, detecting RetroArch on first use if no folder is set.</summary>
    public RetroArchAdapter? RetroArch
    {
        get
        {
            if (_retroArch is not null)
                return _retroArch;
            var folder = ResolveFolder(EmulatorKind.RetroArch, "retroarch.exe", () => RetroArchAdapter.Detect());
            if (folder is null)
                return null;
            _retroArch = new RetroArchAdapter(new RetroArchOptions
            {
                InstallFolder = folder,
                SaveStateFolder = Path.Combine(Paths.SaveStates, "retroarch"),
                WorkFolder = Paths.Playlists,
                AutoSaveAndResume = AutoResume,
            });
            return _retroArch;
        }
    }

    public static string FormatPlayTime(long seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1
            ? string.Format(CultureInfo.CurrentCulture, "{0:0}h {1:00}m", Math.Floor(t.TotalHours), t.Minutes)
            : string.Format(CultureInfo.CurrentCulture, "{0}m", Math.Max(1, (int)Math.Round(t.TotalMinutes)));
    }
}
