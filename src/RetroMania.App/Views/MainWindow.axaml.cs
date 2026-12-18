using System;
using Avalonia.Controls;
using Avalonia.Input;
using RetroMania.App.Services;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views;

public partial class MainWindow : Window
{
    private const double MinTileWidth = 160;
    private const double TileSpacing = 18;
    private WindowState _stateBeforeGame = WindowState.Normal;

    public MainWindow()
    {
        InitializeComponent();
        // Sidebar headings look and behave differently from the rows you pick.
        SideNav.ContainerPrepared += (_, e) => e.Container.Classes.Set("heading", e.Container.DataContext is NavHeading);
        SidebarSplitter.DragCompleted += (_, _) =>
            Services?.Db.SetSetting(SidebarWidthKey, ((int)Layout.ColumnDefinitions[0].ActualWidth).ToString(System.Globalization.CultureInfo.InvariantCulture));
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.F11)
            {
                Vm?.OpenBigScreenCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
        };
    }

    private const string SidebarWidthKey = "ui.sidebarWidth";
    private const int SidebarMin = 200;
    private const int SidebarMax = 520;

    public AppServices? Services { get; init; }

    private MainViewModel? Vm => DataContext as MainViewModel;

    /// <summary>Picks a remake the user downloaded themselves: an archive to unpack, or the game's program.</summary>
    private async void AddRemake_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (Vm?.Remakes is not { } remakes)
            return;
        var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Add a remake you downloaded",
            FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("A zip or 7z of the game, or the game's program") { Patterns = ["*.zip", "*.7z", "*.exe"] }],
        });
        if (files.Count > 0 && Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(files[0]) is { } path)
            await remakes.AddLocalAsync(path);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Services is not null)
        {
            Services.Launcher.CurrentScreen = () => MonitorNames.For(this);
            if (int.TryParse(Services.Db.GetSetting(SidebarWidthKey), out var width))
                Layout.ColumnDefinitions[0].Width = new GridLength(Math.Clamp(width, SidebarMin, SidebarMax));
        }
        if (Vm is not { } vm)
            return;
        vm.ImportRequested += async (_, _) =>
        {
            if (Services is null)
                return;
            var dialog = new ImportWindow { DataContext = new ImportViewModel(Services) };
            await dialog.ShowDialog(this);
            if (dialog.Imported)
                await vm.LibraryChangedAsync();
        };
        vm.SettingsRequested += async (_, _) =>
        {
            if (Services is null)
                return;
            await new SettingsWindow { DataContext = new SettingsViewModel(Services) }.ShowDialog(this);
            await vm.LibraryChangedAsync();
        };
        vm.RowRevealed += (_, row) => GameGrid.ScrollIntoView(row);
        vm.BigScreenRequested += (_, _) => ShowBigScreen();
        vm.TileRevealed += (_, tile) => GameList.ScrollIntoView(tile);
        vm.GameSettingsRequested += async (_, settings) =>
        {
            await new GameSettingsWindow { DataContext = settings }.ShowDialog(this);
            if (settings.Saved)
                vm.GameSettingsChanged();
        };
        if (Services is { } services)
        {
            services.Controllers.ButtonPressed += (_, button) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                // Only steer Retro Mania while it's the window in front and no dialog is open.
                if (IsActive && OwnedWindows.Count == 0)
                    vm.Navigate(button);
            });
        }
        vm.GameStarting += (_, _) =>
        {
            _stateBeforeGame = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
            WindowState = WindowState.Minimized;
            VideoSnap.Suspended = true;
        };
        vm.GameEnded += (_, _) =>
        {
            Services?.Controllers.Watch(null);
            VideoSnap.Suspended = false;
            WindowState = _stateBeforeGame;
            Activate();
        };
    }

    /// <summary>Swaps this window for Big Screen on the same monitor, and back again when it closes.</summary>
    public void ShowBigScreen()
    {
        if (Services is null || _bigScreen is not null)
            return;
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        var vm = new BigScreenViewModel(Services);
        var window = _bigScreen = new BigScreenWindow { DataContext = vm };
        window.Attach(Services);
        if (screen is not null)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = screen.Bounds.Position;
        }
        window.Closed += async (_, _) =>
        {
            _bigScreen = null;
            if (window.QuitRequested)
            {
                Close();
                return;
            }
            Show();
            Activate();
            if (Vm is { } main)
                await main.LibraryChangedAsync();
        };
        window.Show();
        Hide();
        _ = vm.StartAsync();
    }

    private BigScreenWindow? _bigScreen;

    /// <summary>
    /// Another launch of Retro Mania asked this copy to show itself. While a game runs the emulator keeps
    /// the screen; otherwise Big Screen or this window comes to the front.
    /// </summary>
    public void BringToFront()
    {
        if (Vm?.IsPlaying == true || (_bigScreen?.DataContext as BigScreenViewModel)?.IsPlaying == true)
            return;
        if (_bigScreen is { } big)
        {
            big.WindowState = WindowState.FullScreen;
            big.Activate();
            return;
        }
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        // Windows only lets a window take focus from another app this way: briefly topmost, then back.
        Topmost = true;
        Topmost = false;
    }

    private void GameGrid_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        // Leave room for the scroll bar, then fit as many 160 px tiles as possible.
        var usable = e.NewSize.Width - 16;
        var columns = (int)Math.Floor((usable + TileSpacing) / (MinTileWidth + TileSpacing));
        Vm?.SetColumns(columns);
    }

    private void Tile_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: GameTileViewModel tile })
            Vm?.PlayCommand.Execute(tile);
    }
}
