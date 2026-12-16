using System;
using System.Globalization;
using System.IO;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Library;
using RetroMania.Core.Metadata;
using RetroMania.Core.Security;

namespace RetroMania.App.Services;

/// <summary>The app's long-lived services, created once at start-up.</summary>
public sealed class AppServices
{
    private const string RetroArchFolderKey = "retroarch.folder";
    private const string AutoResumeKey = "launch.autoResume";

    private const string MetaPrefix = "metadata.";

    private RetroArchAdapter? _retroArch;
    private MetadataSettings? _metadataSettings;

    public AppServices(AppPaths paths, UpdateService? updates)
    {
        Paths = paths;
        Updates = updates;
        Db = new LibraryDatabase(paths.Database);
        Roots = new RootResolver(Db);
        Launcher = new GameLauncher(Db, Roots, () => RetroArch);
        Images = new ImageCache(paths.DataFolder);
        Metadata = new MetadataService(Db, paths, () => MetadataSettings, () => RetroArch?.RdbFolder);
        ForgetUserApiKeys();
        RequeueWhenSourcesChange();
    }

    /// <summary>
    /// When an update adds a source (IGDB or ScreenScraper built in), games looked up before it have
    /// art but no description: look those up again, once.
    /// </summary>
    private void RequeueWhenSourcesChange()
    {
        var sources = (BuildHasIgdb ? "igdb" : "") + (BuildHasScreenScraper ? ",ss" : "");
        if (sources.Length == 0 || Db.GetSetting(MetaPrefix + "sources") == sources)
            return;
        Db.RequeueGamesWithoutInfo();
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

    public AppPaths Paths { get; }
    public LibraryDatabase Db { get; }
    public RootResolver Roots { get; }
    public GameLauncher Launcher { get; }
    public UpdateService? Updates { get; }
    public ImageCache Images { get; }
    public MetadataService Metadata { get; }

    /// <summary>Scraper settings. Passwords and secrets are stored encrypted for this Windows user.</summary>
    public MetadataSettings MetadataSettings
    {
        get => _metadataSettings ??= new MetadataSettings
        {
            Enabled = Db.GetSetting(MetaPrefix + "enabled") != "0",
            Region = Db.GetSetting(MetaPrefix + "region") ?? "Europe",
            ScreenScraperUser = Db.GetSetting(MetaPrefix + "ss.user"),
            ScreenScraperPassword = SecretStore.Unprotect(Db.GetSetting(MetaPrefix + "ss.password")),
        };
        set
        {
            var old = MetadataSettings;
            Db.SetSetting(MetaPrefix + "enabled", value.Enabled ? "1" : "0");
            Db.SetSetting(MetaPrefix + "region", value.Region);
            Db.SetSetting(MetaPrefix + "ss.user", Blank(value.ScreenScraperUser));
            Db.SetSetting(MetaPrefix + "ss.password", SecretStore.Protect(Blank(value.ScreenScraperPassword)));
            _metadataSettings = null;

            // A new ScreenScraper login can find games the free sources missed: give those another go.
            if (value.HasScreenScraper && value.ScreenScraperUser != old.ScreenScraperUser)
                Db.ResetMetadata();
            Metadata.Wake();
        }
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public string? RetroArchFolder
    {
        get => Db.GetSetting(RetroArchFolderKey);
        set
        {
            Db.SetSetting(RetroArchFolderKey, value);
            _retroArch = null;
        }
    }

    public bool AutoResume
    {
        get => Db.GetSetting(AutoResumeKey) == "1";
        set
        {
            Db.SetSetting(AutoResumeKey, value ? "1" : "0");
            _retroArch = null;
        }
    }

    /// <summary>The RetroArch adapter, detecting RetroArch on first use if no folder is set.</summary>
    public RetroArchAdapter? RetroArch
    {
        get
        {
            if (_retroArch is not null)
                return _retroArch;
            var folder = RetroArchFolder;
            if (string.IsNullOrEmpty(folder) || !File.Exists(Path.Combine(folder, "retroarch.exe")))
            {
                folder = RetroArchAdapter.Detect();
                if (folder is null)
                    return null;
                RetroArchFolder = folder;
            }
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
