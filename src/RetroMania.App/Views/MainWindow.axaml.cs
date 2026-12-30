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
    private CompanionWindow? _companion;
    private AssistantPanel? _assistant;

    private static bool Inside(Avalonia.Visual visual, Avalonia.Visual container) =>
        ReferenceEquals(visual, container) || Avalonia.VisualTree.VisualExtensions.IsVisualAncestorOf(container, visual);

    /// <summary>Keeps the Virtual Assistant's panel inside a small window.</summary>
    private void FitAssistant()
    {
        AssistantPop.Height = Math.Clamp(Layout.Bounds.Height - 170, 320, 640);
        AssistantPop.Width = Math.Clamp(Layout.Bounds.Width - 44, 320, 430);
    }

    private WindowState _stateBeforeGame = WindowState.Normal;

    // The five panes and the status line. They are made once and docked again whenever the theme changes.
    private readonly NavigationPane _navigation = new();
    private readonly FeaturedPane _featured = new();
    private readonly GamesPane _games = new();
    private readonly InfoPane _info = new();
    private readonly TitleBarPane _titleBar = new();
    private readonly StatusBarPane _status = new();

    /// <summary>The Intelligent Game Lists panel, docked above the game info when that runs along the top.</summary>
    private readonly Border _lists = new()
    {
        Child = new ListsPanel
        {
            Margin = new Thickness(0, 0, 0, 20),
            [!IsVisibleProperty] = new Avalonia.Data.Binding(nameof(MainViewModel.ShowListsAboveInfo)),
        },
    };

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
            PlacePin();
        };
        _navigation.ResizeCompleted += (_, _) =>
            Services?.Db.SetSetting(SidebarWidthKey, ((int)_sidebarWidth).ToString(System.Globalization.CultureInfo.InvariantCulture));
        MakeDrawer(PaneEdge.Left);
        _navStrip = MakeNavigationStrip();
        SidebarHandle.PointerEntered += (_, _) => OpenDrawerOf(PaneId.Navigation);
        SidebarHandle.PointerExited += (_, _) => _hideDrawers.Start();
        _hideDrawers.Tick += (_, _) => HideDrawers();
        _closeDrawer.Tick += (_, _) => DrawerClosed();
        SidebarHandle.Transitions = [Slide()];
        // Where the pointer is, so the list stays out for as long as the pointer is anywhere over it.
        AddHandler(PointerMovedEvent, (_, e) => _pointer = e.GetPosition(this), Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        PointerExited += (_, _) => _pointer = null;
        KeyDown += (_, e) =>
        {
            if (IsEditingTheme)
                return;
            if (e.Key == Key.F11)
            {
                Vm?.OpenBigScreenCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Delete && e.Source is not TextBox)
            {
                Vm?.DeleteSelectedCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                OpenDrawerOf(PaneId.Navigation);
                _navigation.FocusSearch();
                e.Handled = true;
            }
        };
        ThemeService.Changed += BuildLayout;
        Closed += (_, _) => ThemeService.Changed -= BuildLayout;
        // Remember the open page and game, so the next start carries on from there.
        Closing += (_, _) => Vm?.RememberPlace();
        BuildLayout();
    }

    private double _sidebarWidth = 248;
    private bool _sidebarWidthChosen;
    private readonly Avalonia.Threading.DispatcherTimer _hideDrawers = new() { Interval = TimeSpan.FromMilliseconds(350) };

    /// <summary>How long the game list takes to slide out or away.</summary>
    private static readonly TimeSpan SlideTime = TimeSpan.FromMilliseconds(220);

    /// <summary>Hides the drawer once it has slid away.</summary>
    private readonly Avalonia.Threading.DispatcherTimer _closeDrawer = new() { Interval = SlideTime + TimeSpan.FromMilliseconds(30) };

    /// <summary>True while the unpinned game list is out, or on its way out.</summary>
    private bool _drawerOut;

    /// <summary>Where the pointer last was in the window; null once it has left.</summary>
    private Point? _pointer;

    private static Avalonia.Animation.TransformOperationsTransition Slide() => new()
    {
        Property = RenderTransformProperty,
        Duration = SlideTime,
        Easing = new Avalonia.Animation.Easings.CubicEaseOut(),
    };

    private static readonly Avalonia.Media.Transformation.TransformOperations Home = Avalonia.Media.Transformation.TransformOperations.Parse("translateX(0px)");

    /// <summary>Off the left of the window: where the unpinned game list waits, shadow and all.</summary>
    private Avalonia.Media.Transformation.TransformOperations Away() => Avalonia.Media.Transformation.TransformOperations.Parse(
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"translateX({-(_sidebarWidth + 40):0}px)"));

    /// <summary>The width of the bar that stands in for the game list while it is unpinned and slid away.</summary>
    private const double NavStripWidth = 36;

    /// <summary>The bar down the left while the game list is unpinned: the logo on its side. The pointer over it slides the list out.</summary>
    private readonly Border _navStrip;

    /// <summary>
    /// The side of the window the unpinned game list slides in from: the box it sits in, over the other panes,
    /// and the strip along the window's edge that brings the box out when the pointer reaches it.
    /// </summary>
    private sealed class Drawer
    {
        public required Border Box { get; init; }
        public required StackPanel Stack { get; init; }
        public required Border Strip { get; init; }
        public List<PaneId> Panes { get; } = [];
    }

    private readonly Dictionary<PaneEdge, Drawer> _drawers = [];

    /// <summary>What the layout on screen was built from. Building again from the same is skipped, so a change of colour alone doesn't move a pane.</summary>
    private string _layoutSignature = "";

    private string? _backdropPath;

    /// <summary>Raised after the panes have been laid out again.</summary>
    public event Action? LayoutBuilt;

    private Control ControlOf(PaneId pane) => pane switch
    {
        PaneId.Navigation => _navigation,
        PaneId.Featured => _featured,
        PaneId.Info => _info,
        PaneId.TitleBar => _titleBar,
        _ => _games,
    };

    /// <summary>
    /// True when the user has unpinned the game list, the one pane that can be: it slides away and a bar with
    /// the logo stands in its place. While a theme is being edited it stays in view.
    /// </summary>
    private bool NavigationUnpinned => !ThemeService.IsDraft && Vm is { SidebarPinned: false };

    private Border MakeNavigationStrip()
    {
        var logo = new Image { Height = 20, Stretch = Avalonia.Media.Stretch.Uniform };
        Avalonia.Media.RenderOptions.SetBitmapInterpolationMode(logo, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        try
        {
            using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://RetroMania/Assets/logo.png"));
            logo.Source = new Avalonia.Media.Imaging.Bitmap(stream);
        }
        catch (Exception e) when (e is System.IO.IOException or InvalidOperationException or ArgumentException)
        {
            // No logo: the bar alone still brings the list out.
        }
        var strip = new Border
        {
            Width = NavStripWidth,
            BorderThickness = new Thickness(0, 0, 1, 0),
            // The logo on its side, reading upwards, below the pin.
            Child = new LayoutTransformControl
            {
                LayoutTransform = new Avalonia.Media.RotateTransform(-90),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                Margin = new Thickness(0, 18, 0, 0),
                Child = logo,
            },
        };
        strip.Bind(Border.BackgroundProperty, strip.GetResourceObservable("SidebarBrush"));
        strip.Bind(Border.BorderBrushProperty, strip.GetResourceObservable("SidebarBorderBrush"));
        ToolTip.SetTip(strip, "Game list: move the pointer here to slide it out");
        Avalonia.Automation.AutomationProperties.SetName(strip, "Show the game list");
        strip.PointerEntered += (_, _) => OpenDrawer(PaneEdge.Left);
        strip.PointerExited += (_, _) => _hideDrawers.Start();
        return strip;
    }

    private void MakeDrawer(PaneEdge edge)
    {
        var stack = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal };
        var box = new Border
        {
            Child = stack,
            IsVisible = false,
            ZIndex = 10,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
            BorderThickness = new Thickness(0, 0, 1, 0),
            BoxShadow = Avalonia.Media.BoxShadows.Parse("0 0 28 0 #90000000"),
            RenderTransform = Away(),
        };
        box.Transitions = [Slide()];
        box.Bind(Border.BackgroundProperty, box.GetResourceObservable("BackgroundBrush"));
        box.Bind(Border.BorderBrushProperty, box.GetResourceObservable("SidebarBorderBrush"));
        var strip = new Border
        {
            Background = Avalonia.Media.Brushes.Transparent,
            IsVisible = false,
            ZIndex = 5,
            Width = 8,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            Margin = new Thickness(0, CaptionHeight, 0, 0),
        };
        strip.PointerEntered += (_, _) => OpenDrawer(edge);
        strip.PointerExited += (_, _) => _hideDrawers.Start();
        box.PointerEntered += (_, _) => _hideDrawers.Stop();
        box.PointerExited += (_, _) => _hideDrawers.Start();
        Floating.Children.Add(strip);
        Floating.Children.Add(box);
        _drawers[edge] = new Drawer { Box = box, Stack = stack, Strip = strip };
    }

    /// <summary>Slides the unpinned game list out from the left.</summary>
    private void OpenDrawer(PaneEdge edge)
    {
        var drawer = _drawers[edge];
        if (drawer.Panes.Count == 0)
            return;
        _hideDrawers.Stop();
        if (_drawerOut)
            return;
        _drawerOut = true;
        _closeDrawer.Stop();
        drawer.Box.IsVisible = true;
        PlacePin();
        // Once it is in the window, off to the left, it is sent home: the transition slides it there.
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!_drawerOut)
                return;
            drawer.Box.RenderTransform = Home;
            SidebarHandle.RenderTransform = Home;
        }, Avalonia.Threading.DispatcherPriority.Render);
    }

    /// <summary>Brings out the drawer a pane is in, if it is unpinned.</summary>
    private void OpenDrawerOf(PaneId pane)
    {
        foreach (var (edge, drawer) in _drawers)
        {
            if (drawer.Panes.Contains(pane))
                OpenDrawer(edge);
        }
    }

    /// <summary>
    /// Slides the game list away once the pointer has left it. For as long as the pointer is anywhere over the
    /// list, its pin included, or something in it is in use, it stays and this looks again shortly.
    /// </summary>
    private void HideDrawers()
    {
        _hideDrawers.Stop();
        if (!_drawerOut)
            return;
        var drawer = _drawers[PaneEdge.Left];
        var over = _pointer is { } p && p.X <= _sidebarWidth + 10 || SidebarHandle.IsPointerOver;
        // The search box being typed in, or a menu opened from the list.
        var busy = _navigation.IsSearchFocused
            || drawer.Box.GetVisualDescendantsOfType<Button>().Any(b => b.Flyout?.IsOpen == true);
        if (over || busy)
        {
            _hideDrawers.Start();
            return;
        }
        _drawerOut = false;
        drawer.Box.RenderTransform = Away();
        SidebarHandle.RenderTransform = Away();
        _closeDrawer.Start();
    }

    /// <summary>The list has slid away: takes it, and its pin, out of the window.</summary>
    private void DrawerClosed()
    {
        _closeDrawer.Stop();
        if (_drawerOut)
            return;
        _drawers[PaneEdge.Left].Box.IsVisible = false;
        PlacePin();
    }

    /// <summary>
    /// Keeps the pin at the top right of the game list. It is always in the same place on the list, so it never
    /// moves from under the pointer; while the unpinned list is away the pin is away with it.
    /// </summary>
    private void PlacePin()
    {
        SidebarHandle.Margin = new Thickness(_sidebarWidth - 40, 6, 0, 0);
        SidebarHandle.IsVisible = !ThemeService.IsDraft && (!NavigationUnpinned || _drawers[PaneEdge.Left].Box.IsVisible);
    }

    /// <summary>What lies on one side of the space still to be filled, as panes are docked one after another.</summary>
    private enum Beside
    {
        WindowEdge,
        Frame,   // navigation, the title bar or the status line
        Content, // the featured game or the info pane
    }

    private string Signature(Theme theme)
    {
        var s = new System.Text.StringBuilder();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        s.Append(inv, $"{ThemeService.IsDraft}|{theme.BackgroundImage}|{ThemeService.CurrentFolder}|{Vm is null}|{_sidebarWidth}|");
        foreach (var d in theme.Layout)
            s.Append(inv, $"{d.Pane},{d.Edge},{d.Size},{d.Visible};");
        if (theme.Placed is { } placed)
        {
            foreach (var r in placed)
                s.Append(inv, $"{r.Pane},{r.X},{r.Y},{r.W},{r.H},{r.Visible};");
            // A free layout closes up around a pane that has nothing to show.
            s.Append(Vm is { Detail: null } ? 'n' : 'd').Append(Vm is { ShowSidePanel: false } ? 'n' : 'i');
        }
        foreach (var (pane, options) in theme.Panes)
            s.Append(inv, $"{pane}:{string.Join(',', options.Select(o => o.Key + "=" + o.Value))};");
        s.Append(NavigationUnpinned ? '1' : '0');
        return s.ToString();
    }

    /// <summary>
    /// Lays the window out. The game list is always down the left, the window's whole height (or, unpinned, a
    /// bar in its place with the list in a drawer), and the status line runs under the rest. That rest is the
    /// main display, which the theme lays out in one of two ways: panes docked to its edges in the theme's
    /// order, or panes placed freely on the grid.
    /// </summary>
    private void BuildLayout()
    {
        var theme = ThemeService.Current;
        var signature = Signature(theme);
        if (signature == _layoutSignature)
            return;
        _layoutSignature = signature;

        // Laying the panes out again takes them off the window for a moment, which drops the keyboard focus. A box
        // being typed in gets it back, with the cursor where it was: a search that stops finding games (the game
        // card goes, so the layout closes up) must not stop the typing.
        var typing = FocusManager?.GetFocusedElement() as TextBox;
        var caret = typing?.CaretIndex ?? 0;
        var atEnd = caret >= (typing?.Text?.Length ?? 0);
        if (typing is not null)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (typing.IsFocused || !typing.IsEffectivelyVisible || FocusManager?.GetFocusedElement() is TextBox)
                    return;
                typing.Focus();
                var length = typing.Text?.Length ?? 0;
                typing.SelectionStart = typing.SelectionEnd = typing.CaretIndex = atEnd ? length : Math.Min(caret, length);
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        }

        _hideDrawers.Stop();
        ClearHost();
        _featured.ApplyOptions(theme);
        ShowBackdrop(theme);
        AddNavigation(theme);
        if (theme.Placed is { } placed)
        {
            // Free-floating panes keep the sizes the theme gives them, so the lists panel stays with the games.
            ShowListsAboveInfo(false);
            BuildPlacedLayout(placed);
        }
        else
            BuildDockedLayout(theme);
        foreach (var drawer in _drawers.Values)
            drawer.Strip.IsVisible = drawer.Panes.Count > 0;
        LayoutBuilt?.Invoke();
    }

    /// <summary>
    /// Docks the game list down the left, then the status line along the bottom of what is left. Unpinned, the
    /// list goes into the drawer and the bar with the logo is docked in its place.
    /// </summary>
    private void AddNavigation(Theme theme)
    {
        if (!_sidebarWidthChosen && theme.Layout.FirstOrDefault(d => d.Pane == PaneId.Navigation) is { Size: > 0 } dock)
            _sidebarWidth = Math.Clamp(dock.Size, SidebarMin, SidebarMax);
        ResetPane(_navigation);
        _navigation.Width = _sidebarWidth;
        if (NavigationUnpinned)
        {
            DockPanel.SetDock(_navStrip, Dock.Left);
            Host.Children.Add(_navStrip);
            _navigation.SetEdge(PaneEdge.Left, reachesTop: true, resizable: false);
            var drawer = _drawers[PaneEdge.Left];
            drawer.Panes.Add(PaneId.Navigation);
            drawer.Stack.Children.Add(_navigation);
        }
        else
        {
            // Not resized while a theme is edited, so the editor's frames stay on the panes.
            _navigation.SetEdge(PaneEdge.Left, reachesTop: true, resizable: !ThemeService.IsDraft);
            DockPanel.SetDock(_navigation, Dock.Left);
            Host.Children.Add(_navigation);
        }
        DockPanel.SetDock(_status, Dock.Bottom);
        Host.Children.Add(_status);
        _drawers[PaneEdge.Left].Box.RenderTransform = Away();
        SidebarHandle.RenderTransform = NavigationUnpinned ? Away() : Home;
        PlacePin();
    }

    /// <summary>Shows the theme's background picture behind the panes, or none.</summary>
    private void ShowBackdrop(Theme theme)
    {
        var path = theme.BackgroundImage.Length > 0 && ThemeService.CurrentFolder is { } folder
            ? System.IO.Path.Combine(folder, System.IO.Path.GetFileName(theme.BackgroundImage))
            : null;
        if (path == _backdropPath)
            return;
        _backdropPath = path;
        (Backdrop.Source as IDisposable)?.Dispose();
        Backdrop.Source = null;
        if (path is not null && System.IO.File.Exists(path))
        {
            try
            {
                using var file = System.IO.File.OpenRead(path);
                Backdrop.Source = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(file, 1920);
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
            }
        }
        Backdrop.IsVisible = Backdrop.Source is not null;
    }

    private bool _listsAboveInfo;

    private void ShowListsAboveInfo(bool above)
    {
        _listsAboveInfo = above;
        if (DataContext is MainViewModel vm)
            vm.ListsAboveInfo = above;
    }

    /// <summary>
    /// Docks the main display's panes in the theme's order, each taking the whole of its edge of the space
    /// that is left; the games fill the remainder.
    /// </summary>
    private void BuildDockedLayout(Theme theme)
    {
        var docks = theme.Layout.Where(d => d.Visible && d.Pane != PaneId.Navigation).ToList();
        var beside = new Dictionary<PaneEdge, Beside>
        {
            // The game list, or the bar that stands in for it, is down the left; the status line along the bottom.
            [PaneEdge.Left] = Beside.Frame,
            [PaneEdge.Right] = Beside.WindowEdge,
            [PaneEdge.Top] = Beside.WindowEdge,
            [PaneEdge.Bottom] = Beside.Frame,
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

        foreach (var dock in docks)
        {
            var reachesTop = beside[PaneEdge.Top] == Beside.WindowEdge && dock.Edge != PaneEdge.Bottom;
            switch (dock.Pane)
            {
                case PaneId.TitleBar:
                    ResetPane(_titleBar);
                    _titleBar.SetBesideWindowButtons(dock.Edge == PaneEdge.Top && reachesTop && beside[PaneEdge.Right] == Beside.WindowEdge);
                    Add(_titleBar, dock.Edge, Beside.Frame);
                    break;

                case PaneId.Featured:
                case PaneId.Info:
                    var pane = ControlOf(dock.Pane);
                    ResetPane(pane);
                    // Along the top or bottom a pane keeps its natural height unless the theme gives one; at a side it needs a width.
                    pane.Width = dock.IsHorizontal ? double.NaN : UprightWidth(dock);
                    pane.Height = dock.IsHorizontal && dock.Size > 0 ? dock.Size : double.NaN;
                    if (dock is { Pane: PaneId.Featured, Edge: PaneEdge.Top })
                    {
                        // The lists panel goes straight above the game info. Its holder keeps the space under the
                        // window's own buttons, so the game info sits the same with the panel shown or not.
                        _lists.Margin = new Thickness(SideMargin, reachesTop ? CaptionHeight + 4 : 0, SideMargin, 0);
                        Add(_lists, PaneEdge.Top, Beside.Content);
                        reachesTop = false;
                    }
                    pane.Margin = ContentMargin(dock.Edge, reachesTop);
                    Add(pane, dock.Edge, Beside.Content);
                    break;
            }
        }
        // With the game info along the top the lists panel sits above it; in any other layout it stays with the games.
        ShowListsAboveInfo(docks.Any(d => d is { Pane: PaneId.Featured, Edge: PaneEdge.Top }));
        ResetPane(_games);
        _games.Margin = new Thickness(SideMargin, beside[PaneEdge.Top] == Beside.WindowEdge ? CaptionHeight + 4 : 0, SideMargin, 0);
        Host.Children.Add(_games);
    }

    private static double UprightWidth(PaneDock dock) => dock.Size > 0 ? dock.Size : dock.Pane == PaneId.Featured ? 380 : 320;

    /// <summary>Clears what an earlier layout set on a pane, ready for it to be placed again.</summary>
    private static void ResetPane(Control pane)
    {
        pane.Width = double.NaN;
        pane.Height = double.NaN;
        pane.Margin = default;
        pane.ZIndex = 0;
        pane.RenderTransform = null;
        pane.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
    }

    /// <summary>Takes every pane out of the window, including out of a free layout's grid and the drawer, ready to be laid out again.</summary>
    private void ClearHost()
    {
        foreach (var canvas in Host.Children.OfType<PaneCanvas>())
            canvas.Children.Clear();
        Host.Children.Clear();
        foreach (var drawer in _drawers.Values)
        {
            drawer.Stack.Children.Clear();
            drawer.Panes.Clear();
            drawer.Box.IsVisible = false;
        }
        _drawerOut = false;
        _closeDrawer.Stop();
    }

    /// <summary>The width the game list takes of the window: its own, or the bar's while it is unpinned.</summary>
    private double NavigationSpace => NavigationUnpinned ? NavStripWidth : _sidebarWidth;

    /// <summary>
    /// The size of the main display: the space the theme's panes share, beside the game list and above the
    /// status line. A free layout's grid is laid over it.
    /// </summary>
    public Size CanvasSize
    {
        get
        {
            var size = Host.Bounds.Size;
            var status = _status.Bounds.Height > 0 ? _status.Bounds.Height : 33;
            return size.Width > NavigationSpace && size.Height > status
                ? new Size(size.Width - NavigationSpace, size.Height - status)
                : new Size(1208, 868);
        }
    }

    /// <summary>
    /// Lays the main display out from a theme's free layout: each pane in its own rectangle of the grid.
    /// Content panes keep half a gap inside their rectangle, so two that touch are one gap apart; a pane
    /// against the top of the window leaves the title strip clear. A pane that is away (hidden by the theme,
    /// or with nothing to show) gives its space to its neighbours.
    /// </summary>
    private void BuildPlacedLayout(IReadOnlyList<PaneRect> placed)
    {
        // The editor shows the canvas as it stands, holes and all.
        IReadOnlyList<PaneRect> shown = ThemeService.IsDraft
            ? placed.Where(r => r.Visible).ToList()
            : RetroMania.Core.Themes.Theme.Reflow(placed,
                r => r.Pane == PaneId.Featured && Vm is { Detail: null } || r.Pane == PaneId.Info && Vm is { ShowSidePanel: false });

        var canvas = new PaneCanvas();
        foreach (var rect in shown.Where(r => r.Pane != PaneId.Navigation))
        {
            var reachesTop = rect.Y <= 0;
            var reachesRight = rect.Right >= PaneRect.Columns;
            var pane = ControlOf(rect.Pane);
            ResetPane(pane);
            if (rect.Pane == PaneId.TitleBar)
            {
                _titleBar.SetBesideWindowButtons(reachesTop && reachesRight);
            }
            else
            {
                var half = Gap / 2;
                pane.Margin = new Thickness(
                    rect.X <= 0 ? SideMargin : half,
                    reachesTop ? CaptionHeight + 4 : half,
                    reachesRight ? SideMargin : half,
                    // The games run down to the status line, as they always have.
                    rect.Pane == PaneId.Games && rect.Bottom >= PaneRect.Rows ? 0 : rect.Bottom >= PaneRect.Rows ? Gap : half);
            }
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

    /// <summary>True while the theme editor is open over this window.</summary>
    public bool IsEditingTheme { get; private set; }

    private const string SidebarWidthKey = "ui.sidebarWidth";
    private const int SidebarMin = 200;
    private const int SidebarMax = 520;

    public AppServices? Services { get; init; }

    private MainViewModel? Vm => DataContext as MainViewModel;

    /// <summary>Picks a remake the user downloaded themselves: an archive to unpack, or the game's program.</summary>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        ShowListsAboveInfo(_listsAboveInfo);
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
        vm.PinsChanged += (_, _) => BuildLayout();
        vm.PropertyChanged += (_, e) =>
        {
            // A free layout closes up around the featured game or the info pane while it has nothing to show.
            if (e.PropertyName is nameof(MainViewModel.Detail) or nameof(MainViewModel.ShowSidePanel))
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
            await ShowSettingsAsync();
        };
        vm.AskNetplay = tile => NetplayWindow.AskAsync(this, tile.Title);
        vm.AskToGetMissingParts = async problem =>
        {
            var lines = problem.Parts.Select(p => p.DownloadUrl is null
                ? $"• {string.Join(", ", p.Files)}: {(p.Files.Count == 1 ? "this file" : "these files")} should have come with the game, so its download is incomplete. The game's own page may have a fuller download."
                : $"• {p.Name} ({string.Join(", ", p.Files)}).");
            var heading = $"{problem.Title} needs something that isn't on this PC";
            if (problem.Fixable is not { DownloadUrl: { } url } part)
            {
                await MessageWindow.ShowAsync(this, "Something is missing", heading, string.Join("\n\n", lines));
                return;
            }
            var body = string.Join("\n\n", lines) + $"\n\n{part.Name} is free. Install it, then press Play again.";
            if (await MessageWindow.AskAsync(this, "Something is missing", heading, body, "Get it"))
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    vm.StatusText = "Couldn't open " + url;
                }
            }
        };
        vm.SummaryRequested += async (_, _) =>
        {
            if (Services is not null)
                await new SummaryWindow { DataContext = new SummaryViewModel(Services) }.ShowDialog(this);
        };
        vm.CompareRequested += async (_, versions) =>
        {
            if (Services is null)
                return;
            var compare = new CompareWindow(Services, versions.Game, versions.Others);
            await compare.ShowDialog(this);
            if (compare.Chosen is { } chosen)
                vm.OpenGameCommand.Execute(new GameTileViewModel(chosen, RetroMania.Core.Platforms.PlatformCatalog.Find(chosen.PlatformId), Services.IsAvailable(chosen)));
        };
        vm.JourneysRequested += async (_, _) =>
        {
            if (Services is null)
                return;
            var journeys = new JourneysViewModel(Services);
            await new JourneysWindow { DataContext = journeys }.ShowDialog(this);
            if (journeys.Chosen is { } game)
                vm.OpenGameCommand.Execute(game);
        };
        vm.PublishersRequested += async (_, _) =>
        {
            if (Services is null)
                return;
            var publishers = new PublishersViewModel(Services);
            await new PublishersWindow { DataContext = publishers }.ShowDialog(this);
            if (publishers.Chosen is not { } game)
                return;
            vm.OpenGameCommand.Execute(game);
            if (publishers.PlayChosen)
                vm.PlayCommand.Execute(game);
        };
        vm.SmartFixRequested += async (_, _) =>
        {
            if (Services is null)
                return;
            var fix = new SmartFixViewModel(Services);
            await new SmartFixWindow { DataContext = fix }.ShowDialog(this);
            if (fix.Changed)
                await vm.LibraryChangedAsync();
        };
        vm.AskRequested += (_, _) =>
        {
            if (Services is null)
                return;
            // The button opens the panel and closes it again.
            if (AssistantPop.IsVisible)
            {
                AssistantPop.IsVisible = false;
                (_assistant?.DataContext as AskViewModel)?.Hush();
                return;
            }
            if (_assistant is null)
            {
                var ask = new AskViewModel(Services, game => vm.OpenGameCommand.Execute(game)) { Current = () => vm.Detail?.Tile.Game };
                // A fix may have changed the settings of the game on the card: its copy is brought up to date.
                ask.FixChanged += (_, fixedGame) =>
                {
                    if (vm.Detail?.Tile.Game is { } shown && shown.Id == fixedGame.Id && !ReferenceEquals(shown, fixedGame))
                    {
                        shown.Core = fixedGame.Core;
                        shown.Display = fixedGame.Display;
                    }
                };
                _assistant = new AssistantPanel { DataContext = ask };
                AssistantPop.Child = _assistant;
            }
            (_assistant.DataContext as AskViewModel)?.RefreshEngine();
            FitAssistant();
            AssistantPop.IsVisible = true;
            _assistant.FocusQuestion();
        };
        Layout.SizeChanged += (_, _) => FitAssistant();
        // Enter pressed inside the Virtual Assistant stays there: it never reaches the window's Enter, which plays a game.
        AssistantPop.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter)
                e.Handled = true;
        };
        // A click anywhere outside the Virtual Assistant closes it: in this window, or by going to another one.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!AssistantPop.IsVisible || e.Source is not Avalonia.Visual pressed)
                return;
            if (!Inside(pressed, AssistantPop) && !Inside(pressed, AssistantButton))
                AssistantPop.IsVisible = false;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Deactivated += (_, _) => AssistantPop.IsVisible = false;
        vm.RowRevealed += (_, row) => _games.Reveal(row);
        vm.BigScreenRequested += (_, _) => ShowBigScreen();
        vm.TileRevealed += (_, tile) => _games.Reveal(tile);
        vm.Ask = (title, heading, body, yes) => MessageWindow.AskAsync(this, title, heading, body, yes);
        vm.AskSource = async (conflict, others) =>
        {
            var choice = new SourceChoiceViewModel(conflict, others);
            var window = new SourceChoiceWindow { DataContext = choice };
            await window.ShowDialog(this);
            return window.Continue ? choice.Answer : null;
        };
        vm.DeleteRequested += async (_, tiles) =>
        {
            var one = tiles.Count == 1;
            var choice = await MessageWindow.ChooseAsync(this, "Delete",
                one ? $"Delete {tiles[0].Title}?" : $"Delete {tiles.Count:N0} games?",
                (one ? "You can remove this game from your library and leave its file where it is, or delete its file, pictures and video as well."
                     : "You can remove these games from your library and leave their files where they are, or delete their files, pictures and videos as well.")
                + " Deleted game files go to the Recycle Bin. A game removed from the library only comes back if its folder is imported again."
                + " Games from C64 Dreams and eXoDOS only ever leave the library, and store and Windows games are not touched.",
                "Remove from library only", "Delete the files and media too");
            if (choice != 0)
                await vm.DeleteGamesAsync(tiles, deleteFiles: choice == 2);
        };
        vm.GameEditRequested += async (_, edit) =>
        {
            await new GameEditWindow { DataContext = edit }.ShowDialog(this);
            if (edit.Saved)
                await vm.GameEditedAsync();
        };
        vm.CompanionRequested += async (_, game) =>
        {
            if (Services is { } s)
                await new CompanionWindow(s, game, inGame: false).ShowDialog(this);
        };
        if (Services is { } app)
        {
            // During a game: the shortcut opens the companion over it, and pressing it again, or the game ending, closes it.
            app.CompanionRequested += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_companion is { } open)
                {
                    _companion = null;
                    open.Close();
                }
                else if (app.Launcher.Playing is { } playing)
                {
                    _companion = new CompanionWindow(app, playing, inGame: true);
                    _companion.Closed += (_, _) => _companion = null;
                    _companion.Show();
                }
            });
            app.GameClosed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => _companion?.Close());
        }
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
