using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Mania.Common.Updates;
using RetroMania.App.Services;
using RetroMania.App.ViewModels;
using RetroMania.App.Views;
using RetroMania.Core.Library;

namespace RetroMania.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Every window gets the app's dark title bar in place of the Windows accent colour.
        Avalonia.Controls.Window.WindowOpenedEvent.AddClassHandler<Avalonia.Controls.Window>((w, _) => Services.TitleBar.Apply(w));
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The splash stays up while updates are checked and the library loads; the main window replaces it.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var splash = new SplashWindow();
            desktop.MainWindow = splash;
            splash.Show();
            _ = StartAsync(desktop, splash);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Shortest time the splash shows, so its animation is seen rather than flashed.</summary>
    private static readonly TimeSpan MinimumSplash = TimeSpan.FromSeconds(1.5);

    private static async Task StartAsync(IClassicDesktopStyleApplicationLifetime desktop, SplashWindow splash)
    {
        var shown = System.Diagnostics.Stopwatch.StartNew();
        // The repository is public, so no token is needed; one can still be supplied for testing forks.
        // RETROMANIA_UPDATE_URL names a folder or address holding a Velopack feed instead, to try an update without publishing it.
        var updates = new ProgramUpdates(
            new GitHubUpdates("https://github.com/mdoggett76/retro-mania", Environment.GetEnvironmentVariable("RETROMANIA_GITHUB_TOKEN"),
                Environment.GetEnvironmentVariable("RETROMANIA_UPDATE_URL")),
            new UpdateSettings(Mania.Common.Suite.SharedFolder.Default, "retro-mania"));
        var current = $"Version {Program.Version}";
        if (await CheckForAppUpdateAsync(updates, splash, current))
            return; // restarting into the new version

        var paths = AppPaths.Load();
        var checks = new List<CheckItem>();
        var databaseHealthy = await CheckDatabaseAsync(paths, splash, checks);

        splash.Status = "Loading library…";
        var services = await Task.Run(() => new AppServices(paths, updates));
        checks.AddRange(await Task.Run(() => StartupChecks.Components(services,
            s => Avalonia.Threading.Dispatcher.UIThread.Post(() => splash.Status = s))));
        StartupChecks.Save(services, checks);
        // A way back when a theme has made the screen unreadable.
        if ((desktop.Args ?? []).Contains("--default-theme", StringComparer.OrdinalIgnoreCase))
            services.Db.SetSetting(AppServices.ThemeSetting, RetroMania.Core.Themes.Theme.DefaultId);
        var themeProblem = services.ApplySavedTheme();
        // The other Mania programs can see that Retro Mania is here. It is no trouble when this can't be written.
        _ = Task.Run(() => new Mania.Common.Suite.ManiaSuite(Mania.Common.Suite.SharedFolder.Default)
            .Register("retro-mania", "Retro Mania", Program.Version, Environment.ProcessPath ?? ""));
        // The video player takes several seconds to start the first time: it starts now, behind the splash screen.
        Views.VideoSnap.Warm();
        var viewModel = new MainViewModel(services);
        var window = new MainWindow { Services = services, DataContext = viewModel };
        await viewModel.InitialiseAsync(new Progress<string>(s => splash.Status = s));
        var attention = checks.Count(c => c.Level == CheckLevel.Warning);
        if (themeProblem is not null)
            viewModel.StatusText = themeProblem;
        else if (attention > 0)
            viewModel.StatusText = $"Start-up checks: {attention} {(attention == 1 ? "thing needs" : "things need")} attention. See Settings > Administration.";
        splash.Status = "Ready";
        // For making a video of the splash: RETROMANIA_SPLASH_FRAMES names a folder to draw its frames into.
        if (Environment.GetEnvironmentVariable("RETROMANIA_SPLASH_FRAMES") is { Length: > 0 } frames)
            splash.SaveFrames(frames, seconds: 14, perSecond: 30);
        // For remaking the placeholder pictures: RETROMANIA_SPLASH_STILLS names a folder to draw stills into.
        if (Environment.GetEnvironmentVariable("RETROMANIA_SPLASH_STILLS") is { Length: > 0 } stills)
            SplashScene.SaveStills(stills);
        if (shown.Elapsed < MinimumSplash)
            await Task.Delay(MinimumSplash - shown.Elapsed);

        window.Opened += async (_, _) =>
        {
            var args = desktop.Args ?? [];
            if (services.StartInBigScreen || args.Contains("--bigscreen", StringComparer.OrdinalIgnoreCase))
                window.ShowBigScreen();
            if (Program.ResetReport is { } report)
                await MessageWindow.ShowAsync(window, "Reset complete", "Retro Mania has been reset", DescribeReset(report));
            if (Program.RestoreReport is { } restored)
                await MessageWindow.ShowAsync(window, "Restore complete",
                    restored.Manifest is null ? "The backup could not be restored" : "Your library has been restored",
                    DescribeRestore(restored));
            if (services.Db.GetSetting(LibraryMove.MovedFromSetting) is { Length: > 0 } movedFrom)
                await OfferToDeleteOldLibraryAsync(window, services, movedFrom);
            // The first run after installing: the setup wizard. --setup shows it whatever the library holds.
            if (args.Contains("--setup", StringComparer.OrdinalIgnoreCase) || services.NeedsSetupWizard())
                await window.ShowSetupWizardAsync();
            // From here on the schedule looks for updates; one it finds is offered in the status bar.
            updates.Watch();
            await viewModel.CheckForUpdatesAsync();
            // A daily safety copy of a library that passed its check, for putting right a damaged one.
            if (databaseHealthy)
                _ = Task.Run(() =>
                {
                    try { LibraryHealth.RefreshSafetyCopy(paths); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException) { }
                });
        };
        desktop.MainWindow = window;
        window.Show();
        desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        splash.Close();

        if (Program.Instance is { } instance)
            instance.Woken += () => Avalonia.Threading.Dispatcher.UIThread.Post(window.BringToFront);
        PadNavigation.Controllers = services.Controllers;
        services.Controllers.Start();
        services.KeepOllama();
        desktop.ShutdownRequested += (_, _) =>
        {
            services.Metadata.Dispose();
            services.Controllers.Dispose();
        };
        // The shared Ollama stops only when no other Mania program is using it; one the user runs themselves is left alone.
        // Done on leaving for certain: a request to close can still be refused.
        desktop.Exit += (_, _) => services.LetGoOfOllama();
    }

    /// <summary>After a library move: says where the library is now, and offers to delete the copy left behind.</summary>
    private static async Task OfferToDeleteOldLibraryAsync(Window window, AppServices services, string movedFrom)
    {
        services.Db.SetSetting(LibraryMove.MovedFromSetting, null);
        var now = services.Paths.DataFolder;
        if (!Directory.Exists(movedFrom))
            return;
        var delete = await MessageWindow.AskAsync(window, "Library moved", "Your library has moved",
            $"Retro Mania is now using the library in:\n{now}\n\nThe old copy is still in:\n{movedFrom}\n\n"
            + "Look through your games to check everything is there. The old copy can be deleted now to free its disk space, or kept until you are sure and deleted in File Explorer later.",
            "Delete the old copy", "Keep it for now");
        if (!delete)
            return;
        try
        {
            await Task.Run(() => LibraryMove.DeleteOld(movedFrom, now));
            await MessageWindow.ShowAsync(window, "Library moved", "The old copy is deleted", $"{movedFrom} has been removed.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await MessageWindow.ShowAsync(window, "Library moved", "The old copy could not all be deleted",
                $"{e.Message}\n\nWhat is left is in {movedFrom}. It can be deleted in File Explorer once nothing is using it.");
        }
    }

    /// <summary>
    /// Checks the database before anything opens it. If it is damaged, offers the daily safety copy
    /// (or an empty library); the damaged file is always kept, renamed, never deleted.
    /// </summary>
    private static async Task<bool> CheckDatabaseAsync(AppPaths paths, SplashWindow splash, List<CheckItem> checks)
    {
        splash.Status = "Checking the library database…";
        var health = await Task.Run(() => LibraryHealth.Check(paths));
        if (health.Healthy)
        {
            checks.Add(new(CheckLevel.Ok, "Database", "The library database passed its integrity check"));
            checks.AddRange(health.Fixes.Select(f => new CheckItem(CheckLevel.Fixed, "Database", f)));
            return true;
        }

        var safety = LibraryHealth.SafetyCopy(paths);
        var hasSafety = File.Exists(safety);
        var body = $"Retro Mania's check found a problem with the library database ({health.Detail}).\n\n"
            + (hasSafety
                ? $"A safety copy from {File.GetLastWriteTime(safety):d MMMM yyyy, HH:mm} passed its check. Using it brings back your library as it was then."
                : "There is no safety copy yet, so the choice is an empty library (import your games again) or carrying on with the damaged one.")
            + "\n\nThe damaged file is kept beside the library, renamed with today's date. Your game files, artwork and save states are not affected.";
        var replace = await MessageWindow.AskAsync(splash, "Library database problem", "The library database is damaged", body,
            hasSafety ? "Use the safety copy" : "Start an empty library", "Carry on with the damaged library");
        if (!replace)
        {
            checks.Add(new(CheckLevel.Warning, "Database", $"The library database is damaged ({health.Detail}). Restart Retro Mania to be offered a repair."));
            return false;
        }
        var aside = LibraryHealth.ReplaceDamaged(paths, hasSafety);
        checks.Add(new(CheckLevel.Fixed, "Database",
            (hasSafety ? "Replaced the damaged database with the safety copy" : "Started an empty library in place of the damaged database") + $"; the damaged file is kept as {aside}"));
        return true;
    }

    /// <summary>
    /// Shows the version and, when the settings want a look now, checks GitHub for a newer one. Returns true when an update is downloaded
    /// and Retro Mania is restarting into it. Never holds start-up for long: no answer within 10 seconds
    /// (no internet, say) and loading carries on.
    /// </summary>
    private static async Task<bool> CheckForAppUpdateAsync(ProgramUpdates updates, SplashWindow splash, string current)
    {
        if (!updates.IsInstalled)
        {
            splash.Status = $"{current} · Development copy, not checking for updates";
            return false;
        }
        if (!updates.WantedAtStart)
        {
            splash.Status = current;
            return false;
        }
        splash.Status = $"{current} · Checking for updates…";
        try
        {
            if (await updates.FindAsync(TimeSpan.FromSeconds(10)) is not { } newer)
            {
                splash.Status = $"{current} · Latest version already installed";
                await Task.Delay(600);
                return false;
            }
            splash.Status = $"{current} · Updating to version {newer}…";
            await updates.DownloadAsync(p => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                splash.Status = $"{current} · Updating to version {newer}… {p}%"));
            splash.Status = $"{current} · Installing version {newer} and restarting…";
            await Task.Delay(300);
            Program.Instance?.Dispose(); // let the new version claim the single-copy lock
            updates.ApplyAndRestart();
            return true;
        }
        catch (TimeoutException)
        {
            splash.Status = $"{current} · No answer from the update server, carrying on";
            await Task.Delay(800);
            return false;
        }
        catch (Exception ex)
        {
            splash.Status = $"{current} · Couldn't check for updates ({ex.Message})";
            await Task.Delay(1200);
            return false;
        }
    }

    private static string DescribeReset(ResetReport report)
    {
        var text = new System.Text.StringBuilder();
        text.AppendLine("Your library is empty and every setting is back to its default.");
        if (report.Problems.Count > 0)
        {
            text.AppendLine().AppendLine("Some items could not be removed (close any program using them and reset again):");
            foreach (var p in report.Problems)
                text.AppendLine("  • " + p);
        }
        text.AppendLine().AppendLine("These files are still on your PC:");
        if (report.Kept.Count == 0)
            text.AppendLine("  • Nothing in the library folder.");
        foreach (var k in report.Kept)
            text.AppendLine($"  • {k.What} ({k.Files:N0} files, {Size(k.Bytes)})").AppendLine($"     {k.Path}");
        if (report.GameFolders.Count > 0)
        {
            text.AppendLine().AppendLine("Your own game folders were never changed:");
            foreach (var f in report.GameFolders)
                text.AppendLine("  • " + f);
        }
        text.AppendLine().Append("Delete any of these yourself if you no longer want them. Use Import to add games again.");
        return text.ToString();
    }

    private static string DescribeRestore(RestoreReport r)
    {
        var text = new System.Text.StringBuilder();
        if (r.Manifest is { } m)
            text.AppendLine($"Restored from the backup made on {m.CreatedAt:d MMMM yyyy, HH:mm} on \"{m.Computer}\": {m.Games:N0} games, with your favourites, play history, categories and settings.");
        foreach (var p in r.Problems)
            text.AppendLine().Append("Problem: ").AppendLine(p);
        var todo = r.MissingGameFolders.Count > 0 || r.MissingLibraryFolders.Count > 0 || r.NeedsScreenScraperPassword;
        if (!todo)
            return text.AppendLine().Append("Everything the backup lists is on this PC. Nothing else to do.").ToString();

        text.AppendLine().AppendLine("To finish the move:");
        if (r.MissingGameFolders.Count > 0)
        {
            text.AppendLine().AppendLine("Copy these game folders from the old PC, to the same paths if you can. Their games show as unavailable until then:");
            foreach (var f in r.MissingGameFolders)
                text.AppendLine("  • " + f);
        }
        if (r.MissingLibraryFolders.Count > 0 && r.Manifest is { } man)
        {
            text.AppendLine().AppendLine($"Copy these folders from the old library folder ({man.DataFolder}) into this one ({Core.Library.AppPaths.Load().DataFolder}):");
            foreach (var f in r.MissingLibraryFolders)
                text.AppendLine($"  • {f.Folder}: {f.What} ({f.Files:N0} files, {Core.Library.LibraryBackup.Size(f.Bytes)})");
        }
        if (r.NeedsScreenScraperPassword)
            text.AppendLine().AppendLine("Enter your ScreenScraper password again in Settings > Artwork and info. Passwords are not kept in backups.");
        text.AppendLine().Append("Restart Retro Mania after copying, and it picks the files up.");
        return text.ToString();
    }

    private static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        _ => $"{bytes / 1024.0:0} KB",
    };
}
