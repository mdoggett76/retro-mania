using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using RetroMania.App.Services;
using RetroMania.App.ViewModels;
using RetroMania.App.Views.Panes;
using RetroMania.Core.Themes;

namespace RetroMania.App.Views;

public partial class MainWindow : Window
{
    private WindowState _stateBeforeGame = WindowState.Normal;

    // The five panes and the status line. They are made once and docked again whenever the theme changes.
    private readonly NavigationPane _navigation = new();
    private readonly FeaturedPane _featured = new();
    private readonly GamesPane _games = new();
    private readonly InfoPane _info = new();
    private readonly TitleBarPane _titleBar = new();
    private readonly StatusBarPane _status = new();

    /// <summary>The height of the strip along the top of the window that moves it and holds its own buttons.</summary>
    private const double CaptionHeight = 36;

    /// <summary>The space between the panes that hold content, and between them and the window's sides.</summary>
    private const double Gap = 24;
    private const double SideMargin = 32;

    public MainWindow()
    {
        InitializeComponent();
        _navigation.ResizeDragged += (_, delta) =>
        {
            _sidebarWidth = Math.Clamp(_navigation.Width + delta, SidebarMin, SidebarMax);
            _navigation.Width = _sidebarWidth;
        };
        _navigation.ResizeCompleted += (_, _) =>
            Services?.Db.SetSetting(SidebarWidthKey, ((int)_sidebarWidth).ToString(System.Globalization.CultureInfo.InvariantCulture));
        // Unpinned, the sidebar comes back when the pointer reaches the left edge and goes when it leaves.
        SidebarEdge.PointerEntered += (_, _) => SlideSidebar(true);
        SidebarHandle.PointerEntered += (_, _) => SlideSidebar(true);
        _navigation.PointerEntered += (_, _) => _hideSidebar.Stop();
        _navigation.PointerExited += (_, _) =>
        {
            if (IsSidebarFloating)
                _hideSidebar.Start();
        };
        _hideSidebar.Tick += (_, _) =>
        {
            _hideSidebar.Stop();
            // Stay while the pointer is back over it, or the search box is being typed in.
            if (IsSidebarFloating && !_navigation.IsPointerOver && !_navigation.IsSearchFocused)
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
                SlideSidebar(true);
                _navigation.FocusSearch();
                e.Handled = true;
            }
        };
        ThemeService.Changed += BuildLayout;
        Closed += (_, _) => ThemeService.Changed -= BuildLayout;
        BuildLayout();
    }

    private double _sidebarWidth = 248;
    private bool _sidebarWidthChosen;
    private readonly Avalonia.Threading.DispatcherTimer _hideSidebar = new() { Interval = TimeSpan.FromMilliseconds(350) };

    /// <summary>The pin is offered while the navigation pane is the first pane and on the left: only there can it slide away.</summary>
    private bool _canUnpin;

    /// <summary>True while the navigation pane is unpinned: it lies over the other panes and slides in from the left.</summary>
    private bool IsSidebarFloating => _canUnpin && Vm?.SidebarPinned == false;

    /// <summary>What lies on one side of the space still to be filled, as panes are docked one after another.</summary>
    private enum Beside
    {
        WindowEdge,
        Frame,   // navigation, the title bar or the status line
        Content, // the featured game or the info pane
    }

    /// <summary>
    /// Lays the window out from the theme. Panes are docked in the theme's order, each taking the whole of its
    /// edge of the space that is left, and the games fill the remainder. The status line runs under everything
    /// except a navigation pane that comes first on the left or right, which keeps the window's full height.
    /// </summary>
    private void BuildLayout()
    {
        var theme = ThemeService.Current;
        if (theme.Placed is { } placed)
        {
            BuildPlacedLayout(placed);
            return;
        }
        var docks = theme.Layout.Where(d => d.Visible).ToList();
        var navigationLeads = docks.Count > 0 && docks[0].Pane == PaneId.Navigation && !docks[0].IsHorizontal;
        _canUnpin = navigationLeads && docks[0].Edge == PaneEdge.Left;
        var floating = IsSidebarFloating;

        _hideSidebar.Stop();
        ClearHost();
        Floating.Children.Clear();
        SidebarHandle.IsVisible = _canUnpin;
        SidebarEdge.IsVisible = floating;

        var beside = new Dictionary<PaneEdge, Beside>
        {
            [PaneEdge.Left] = Beside.WindowEdge,
            [PaneEdge.Right] = Beside.WindowEdge,
            [PaneEdge.Top] = Beside.WindowEdge,
            [PaneEdge.Bottom] = Beside.WindowEdge,
        };
        void Add(Control pane, PaneEdge edge, Beside kind)
        {
            DockPanel.SetDock(pane, edge switch
            {
                PaneEdge.Left => Dock.Left,
                PaneEdge.Right => Dock.Right,
                PaneEdge.Top => Dock.Top,
                _ => Dock.Bottom,
            });
            Host.Children.Add(pane);
            beside[edge] = kind;
        }
        void AddStatusLine() => Add(_status, PaneEdge.Bottom, Beside.Frame);

        if (!navigationLeads || floating)
            AddStatusLine();
        foreach (var dock in docks)
        {
            var reachesTop = beside[PaneEdge.Top] == Beside.WindowEdge && dock.Edge != PaneEdge.Bottom;
            switch (dock.Pane)
            {
                case PaneId.Navigation:
                    var width = _sidebarWidthChosen || dock.Size <= 0 ? _sidebarWidth : dock.Size;
                    _sidebarWidth = width;
                    _navigation.Margin = default;
                    _navigation.ZIndex = 0;
                    _navigation.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
                    _navigation.RenderTransform = null;
                    if (dock.IsHorizontal)
                    {
                        // The row shape is as tall as its contents need.
                        _navigation.Width = double.NaN;
                        _navigation.Height = double.NaN;
                    }
                    else
                    {
                        _navigation.Width = width;
                        _navigation.Height = double.NaN;
                    }
                    if (floating)
                    {
                        // Over the other panes, the full height of the window, sliding in from the left edge.
                        _navigation.SetEdge(PaneEdge.Left, reachesTop: true, resizable: false);
                        _navigation.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
                        _navigation.ZIndex = 10;
                        Floating.Children.Add(_navigation);
                        SlideSidebar(_navigation.IsPointerOver);
                        if (_navigation.IsPointerOver)
                            _hideSidebar.Start();
                        continue;
                    }
                    _navigation.SetEdge(dock.Edge, reachesTop, resizable: true);
                    Add(_navigation, dock.Edge, Beside.Frame);
                    if (navigationLeads)
                        AddStatusLine();
                    break;

                case PaneId.TitleBar:
                    _titleBar.SetBesideWindowButtons(dock.Edge == PaneEdge.Top && reachesTop && beside[PaneEdge.Right] == Beside.WindowEdge);
                    Add(_titleBar, dock.Edge, Beside.Frame);
                    break;

                case PaneId.Featured:
                case PaneId.Info:
                    Control pane = dock.Pane == PaneId.Featured ? _featured : _info;
                    // Along the top or bottom a pane keeps its natural height unless the theme gives one; at a side it needs a width.
                    pane.Width = dock.IsHorizontal ? double.NaN : dock.Size > 0 ? dock.Size : dock.Pane == PaneId.Featured ? 380 : 320;
                    pane.Height = dock.IsHorizontal && dock.Size > 0 ? dock.Size : double.NaN;
                    pane.Margin = ContentMargin(dock.Edge, reachesTop);
                    Add(pane, dock.Edge, Beside.Content);
                    break;
            }
        }
        _games.Margin = new Thickness(SideMargin, beside[PaneEdge.Top] == Beside.WindowEdge ? CaptionHeight + 4 : 0, SideMargin, 0);
        _games.Width = double.NaN;
        _games.Height = double.NaN;
        Host.Children.Add(_games);
    }

    /// <summary>Takes every pane out of the window, including out of a free layout's grid, ready to be laid out again.</summary>
    private void ClearHost()
    {
        foreach (var canvas in Host.Children.OfType<PaneCanvas>())
            canvas.Children.Clear();
        Host.Children.Clear();
    }

    /// <summary>
    /// Lays the window out from a theme's free layout: the status line along the bottom, and above it each pane
    /// in its own rectangle of the grid. Content panes keep half a gap inside their rectangle, so two that
    /// touch are one gap apart; a pane against the top of the window leaves the title strip clear.
    /// </summary>
    private void BuildPlacedLayout(IReadOnlyList<PaneRect> placed)
    {
        _canUnpin = false;
        _hideSidebar.Stop();
        ClearHost();
        Floating.Children.Clear();
        SidebarHandle.IsVisible = false;
        SidebarEdge.IsVisible = false;
        DockPanel.SetDock(_status, Dock.Bottom);
        Host.Children.Add(_status);

        var canvas = new PaneCanvas();
        foreach (var rect in placed.Where(r => r.Visible))
        {
            var reachesTop = rect.Y <= 0;
            var reachesRight = rect.Right >= PaneRect.Columns;
            Control pane;
            switch (rect.Pane)
            {
                case PaneId.Navigation:
                    // The border line goes on the side with more of the window beyond it.
                    var edge = rect.IsHorizontal
                        ? rect.Y + rect.H / 2 <= PaneRect.Rows / 2 ? PaneEdge.Top : PaneEdge.Bottom
                        : rect.X + rect.W / 2 <= PaneRect.Columns / 2 ? PaneEdge.Left : PaneEdge.Right;
                    _navigation.SetEdge(edge, reachesTop, resizable: false);
                    _navigation.RenderTransform = null;
                    _navigation.ZIndex = 0;
                    _navigation.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
                    _navigation.Margin = default;
                    pane = _navigation;
                    break;
                case PaneId.TitleBar:
                    _titleBar.SetBesideWindowButtons(reachesTop && reachesRight);
                    _titleBar.Margin = default;
                    pane = _titleBar;
                    break;
                default:
                    pane = rect.Pane switch
                    {
                        PaneId.Featured => _featured,
                        PaneId.Info => _info,
                        _ => _games,
                    };
                    var half = Gap / 2;
                    pane.Margin = new Thickness(
                        rect.X <= 0 ? SideMargin : half,
                        reachesTop ? CaptionHeight + 4 : half,
                        reachesRight ? SideMargin : half,
                        // The games run down to the status line, as they always have.
                        rect.Pane == PaneId.Games && rect.Bottom >= PaneRect.Rows ? 0 : rect.Bottom >= PaneRect.Rows ? Gap : half);
                    break;
            }
            pane.Width = double.NaN;
            pane.Height = double.NaN;
            PaneCanvas.SetCells(pane, new Rect(rect.X, rect.Y, rect.W, rect.H));
            canvas.Children.Add(pane);
        }
        Host.Children.Add(canvas);
    }

    /// <summary>
    /// The space around a docked content pane. Every content pane, and the games, keeps the window's side margin;
    /// a pane at the left or right pulls its inner side in so that the space between it and its neighbour is one
    /// gap. That way the neighbour's own margin is right whether the pane is showing or not.
    /// </summary>
    private static Thickness ContentMargin(PaneEdge edge, bool reachesTop)
    {
        var top = reachesTop ? CaptionHeight + 4 : 0;
        return edge switch
        {
            PaneEdge.Top => new Thickness(SideMargin, top, SideMargin, Gap),
            PaneEdge.Bottom => new Thickness(SideMargin, Gap, SideMargin, Gap),
            PaneEdge.Left => new Thickness(SideMargin, top, Gap - SideMargin, Gap),
            _ => new Thickness(Gap - SideMargin, top, SideMargin, Gap),
        };
    }

    private void SlideSidebar(bool show)
    {
        if (!IsSidebarFloating)
            return;
        _hideSidebar.Stop();
        var x = show ? 0 : -(_sidebarWidth + 4);
        _navigation.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse(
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
            {
                _sidebarWidth = Math.Clamp(width, SidebarMin, SidebarMax);
                _sidebarWidthChosen = true;
            }
        }
        if (Vm is not { } vm)
            return;
        BuildLayout();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SidebarPinned))
                BuildLayout();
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
        vm.RowRevealed += (_, row) => _games.Reveal(row);
        vm.BigScreenRequested += (_, _) => ShowBigScreen();
        vm.TileRevealed += (_, tile) => _games.Reveal(tile);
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
}
