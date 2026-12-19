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
        {
            _sidebarWidth = Layout.ColumnDefinitions[0].ActualWidth;
            Services?.Db.SetSetting(SidebarWidthKey, ((int)_sidebarWidth).ToString(System.Globalization.CultureInfo.InvariantCulture));
        };
        // Unpinned, the sidebar comes back when the pointer reaches the left edge and goes when it leaves.
        SidebarEdge.PointerEntered += (_, _) => SlideSidebar(true);
        SidebarHandle.PointerEntered += (_, _) => SlideSidebar(true);
        Sidebar.PointerEntered += (_, _) => _hideSidebar.Stop();
        Sidebar.PointerExited += (_, _) =>
        {
            if (Vm?.SidebarPinned == false)
                _hideSidebar.Start();
        };
        _hideSidebar.Tick += (_, _) =>
        {
            _hideSidebar.Stop();
            // Stay while the pointer is back over it, or the search box is being typed in.
            if (Vm?.SidebarPinned == false && !Sidebar.IsPointerOver && !SearchBox.IsFocused)
                SlideSidebar(false);
        };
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

    private double _sidebarWidth = 248;
    private readonly Avalonia.Threading.DispatcherTimer _hideSidebar = new() { Interval = TimeSpan.FromMilliseconds(350) };

    /// <summary>Lays the sidebar out as a fixed column (pinned) or as a panel over the games that slides in from the left.</summary>
    private void ApplySidebarPin()
    {
        var pinned = Vm?.SidebarPinned != false;
        var column = Layout.ColumnDefinitions[0];
        _hideSidebar.Stop();
        SidebarSplitter.IsVisible = pinned;
        SidebarEdge.IsVisible = !pinned;
        if (pinned)
        {
            column.MinWidth = SidebarMin;
            column.Width = new GridLength(_sidebarWidth);
            Grid.SetColumnSpan(Sidebar, 1);
            Sidebar.Width = double.NaN;
            Sidebar.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            Sidebar.ZIndex = 0;
            Sidebar.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("translateX(0px)");
        }
        else
        {
            column.MinWidth = 0;
            column.Width = new GridLength(0);
            Grid.SetColumnSpan(Sidebar, 2);
            Sidebar.Width = _sidebarWidth;
            Sidebar.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            Sidebar.ZIndex = 10;
            // It was just unpinned with the pointer on it: leave it in view until the pointer moves away.
            SlideSidebar(Sidebar.IsPointerOver);
            if (!Sidebar.IsPointerOver)
                return;
            _hideSidebar.Start();
        }
    }

    private void SlideSidebar(bool show)
    {
        if (Vm?.SidebarPinned != false)
            return;
        _hideSidebar.Stop();
        var x = show ? 0 : -(_sidebarWidth + 4);
        Sidebar.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse(
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"translateX({x}px)"));
    }

    private const string SidebarWidthKey = "ui.sidebarWidth";
    private const int SidebarMin = 200;
    private const int SidebarMax = 520;

    public AppServices? Services { get; init; }

    private MainViewModel? Vm => DataContext as MainViewModel;

    /// <summary>Picks a remake the user downloaded themselves: an archive to unpack, or the game's program.</summary>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Services is not null)
        {
            Services.Launcher.CurrentScreen = () => MonitorNames.For(this);
            Services.Launcher.PlayAlbum = async (game, path) =>
                await new SoundtrackWindow(path, game.Title).ShowDialog(_bigScreen is { IsVisible: true } big ? big : this);
            // Scanned magazines and books open in Retro Mania's own reader, at the page they were left on.
            Services.Launcher.ReadDocument = async (game, path) =>
            {
                var key = "reader.page." + game.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                _ = int.TryParse(Services.Db.GetSetting(key), out var page);
                var reader = new ReaderWindow(path, game.Title, page);
                await reader.ShowDialog(_bigScreen is { IsVisible: true } big ? big : this);
                Services.Db.SetSetting(key, reader.Page.ToString(System.Globalization.CultureInfo.InvariantCulture));
            };
            if (int.TryParse(Services.Db.GetSetting(SidebarWidthKey), out var width))
                _sidebarWidth = Math.Clamp(width, SidebarMin, SidebarMax);
        }
        if (Vm is not { } vm)
            return;
        ApplySidebarPin();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SidebarPinned))
                ApplySidebarPin();
        };
        vm.ImportRequested += async (_, kind) =>
        {
            if (Services is null)
                return;
            var dialog = new ImportWindow { DataContext = new ImportViewModel(Services, kind) };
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
