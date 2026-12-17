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

    private static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        _ => $"{bytes / 1024.0:0} KB",
    };
}
