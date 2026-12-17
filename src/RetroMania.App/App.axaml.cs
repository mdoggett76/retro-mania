using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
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
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = new AppServices(AppPaths.Load(), new UpdateService());
            var viewModel = new MainViewModel(services);
            var window = new MainWindow { Services = services, DataContext = viewModel };
            // Load the library and check for updates once the window is on screen, so start-up never waits.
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
                await viewModel.InitialiseAsync();
                await viewModel.CheckForUpdatesAsync();
            };
            desktop.MainWindow = window;
            if (Program.Instance is { } instance)
                instance.Woken += () => Avalonia.Threading.Dispatcher.UIThread.Post(window.BringToFront);
            services.Controllers.Start();
            desktop.ShutdownRequested += (_, _) =>
            {
                services.Metadata.Dispose();
                services.Controllers.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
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
