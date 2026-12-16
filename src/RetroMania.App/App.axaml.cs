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
            var window = new MainWindow { DataContext = viewModel, Services = services };
            // Load the library and check for updates once the window is on screen, so start-up never waits.
            window.Opened += async (_, _) =>
            {
                await viewModel.InitialiseAsync();
                await viewModel.CheckForUpdatesAsync();
            };
            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, _) => services.Metadata.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
