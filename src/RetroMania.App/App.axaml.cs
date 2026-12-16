using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using RetroMania.App.Services;
using RetroMania.App.ViewModels;
using RetroMania.App.Views;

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
            var viewModel = new MainViewModel(new UpdateService());
            var window = new MainWindow { DataContext = viewModel };
            // Check for updates only after the window is on screen, so start-up never waits on the network.
            window.Opened += async (_, _) => await viewModel.CheckForUpdatesAsync();
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
