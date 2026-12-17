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
}
