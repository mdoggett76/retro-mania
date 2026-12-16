using System;
using System.Globalization;
using System.IO;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Library;

namespace RetroMania.App.Services;

/// <summary>The app's long-lived services, created once at start-up.</summary>
public sealed class AppServices
{
    private const string RetroArchFolderKey = "retroarch.folder";
    private const string AutoResumeKey = "launch.autoResume";

    private RetroArchAdapter? _retroArch;

    public AppServices(AppPaths paths, UpdateService? updates)
    {
        Paths = paths;
        Updates = updates;
        Db = new LibraryDatabase(paths.Database);
        Roots = new RootResolver(Db);
        Launcher = new GameLauncher(Db, Roots, () => RetroArch);
    }

    public AppPaths Paths { get; }
    public LibraryDatabase Db { get; }
    public RootResolver Roots { get; }
    public GameLauncher Launcher { get; }
    public UpdateService? Updates { get; }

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
