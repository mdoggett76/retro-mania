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
        foreach (var edge in Enum.GetValues<PaneEdge>())
            MakeDrawer(edge);
        SidebarHandle.PointerEntered += (_, _) => OpenDrawerOf(PaneId.Navigation);
        SidebarHandle.PointerExited += (_, _) => _hideDrawers.Start();
        HoverPin.PointerExited += (_, _) => _hideDrawers.Start();
        HoverPin.Click += (_, _) =>
        {
            if (_hoverPane is { } pane)
                Vm?.TogglePanePin(pane);
        };
        _hideDrawers.Tick += (_, _) => HideDrawers();
        Layout.AddHandler(PointerMovedEvent, OnPointerOverPanes, Avalonia.Interactivity.RoutingStrategies.Tunnel);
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

    /// <summary>
    /// One side of the window that unpinned panes slide in from: the box they sit in, over the other panes,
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

    /// <summary>The panes that can be pinned in the layout on screen, and the side of the window each is on.</summary>
    private readonly Dictionary<PaneId, PaneEdge> _pinEdges = [];

    /// <summary>The pane the corner pin is showing for.</summary>
    private PaneId? _hoverPane;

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

    /// <summary>True when the user has unpinned a pane. While a theme is being edited every pane stays in view.</summary>
    private bool Unpinned(PaneId pane) => !ThemeService.IsDraft && Vm?.IsPaneUnpinned(pane) == true;

    private void MakeDrawer(PaneEdge edge)
    {
        var upright = edge is PaneEdge.Left or PaneEdge.Right;
        var stack = new StackPanel { Orientation = upright ? Avalonia.Layout.Orientation.Horizontal : Avalonia.Layout.Orientation.Vertical };
        var box = new Border
        {
            Child = stack,
            IsVisible = false,
            ZIndex = 10,
            HorizontalAlignment = edge switch
            {
                PaneEdge.Left => Avalonia.Layout.HorizontalAlignment.Left,
                PaneEdge.Right => Avalonia.Layout.HorizontalAlignment.Right,
                _ => Avalonia.Layout.HorizontalAlignment.Stretch,
            },
            VerticalAlignment = edge switch
            {
                PaneEdge.Top => Avalonia.Layout.VerticalAlignment.Top,
                PaneEdge.Bottom => Avalonia.Layout.VerticalAlignment.Bottom,
                _ => Avalonia.Layout.VerticalAlignment.Stretch,
            },
            BorderThickness = edge switch
            {
                PaneEdge.Left => new Thickness(0, 0, 1, 0),
                PaneEdge.Right => new Thickness(1, 0, 0, 0),
                PaneEdge.Top => new Thickness(0, 0, 0, 1),
                _ => new Thickness(0, 1, 0, 0),
            },
            BoxShadow = Avalonia.Media.BoxShadows.Parse("0 0 28 0 #90000000"),
            Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(120) }],
        };
        box.Bind(Border.BackgroundProperty, box.GetResourceObservable("BackgroundBrush"));
        box.Bind(Border.BorderBrushProperty, box.GetResourceObservable("SidebarBorderBrush"));
        var strip = new Border { Background = Avalonia.Media.Brushes.Transparent, IsVisible = false, ZIndex = 5 };
        switch (edge)
        {
            case PaneEdge.Left:
                (strip.Width, strip.HorizontalAlignment, strip.Margin) = (8, Avalonia.Layout.HorizontalAlignment.Left, new Thickness(0, CaptionHeight, 0, 0));
                break;
            case PaneEdge.Right:
                (strip.Width, strip.HorizontalAlignment, strip.Margin) = (8, Avalonia.Layout.HorizontalAlignment.Right, new Thickness(0, CaptionHeight, 0, 0));
                break;
            case PaneEdge.Top:
                // Clear of the pin at the left and the window's own buttons at the right.
                (strip.Height, strip.VerticalAlignment, strip.Margin) = (12, Avalonia.Layout.VerticalAlignment.Top, new Thickness(60, 0, 150, 0));
                break;
            default:
                (strip.Height, strip.VerticalAlignment) = (8, Avalonia.Layout.VerticalAlignment.Bottom);
                break;
        }
        strip.PointerEntered += (_, _) => OpenDrawer(edge);
        strip.PointerExited += (_, _) => _hideDrawers.Start();
        box.PointerEntered += (_, _) => _hideDrawers.Stop();
        box.PointerExited += (_, _) => _hideDrawers.Start();
        Floating.Children.Add(strip);
        Floating.Children.Add(box);
        _drawers[edge] = new Drawer { Box = box, Stack = stack, Strip = strip };
    }

    private void OpenDrawer(PaneEdge edge)
    {
        var drawer = _drawers[edge];
        if (drawer.Panes.Count == 0)
            return;
        _hideDrawers.Stop();
        if (drawer.Box.IsVisible)
            return;
        drawer.Box.Opacity = 0;
        drawer.Box.IsVisible = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => drawer.Box.Opacity = 1, Avalonia.Threading.DispatcherPriority.Background);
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

    /// <summary>Puts away each drawer the pointer has left, unless something in it is still in use.</summary>
    private void HideDrawers()
    {
        _hideDrawers.Stop();
        foreach (var drawer in _drawers.Values.Where(d => d.Box.IsVisible))
        {
            if (drawer.Box.IsPointerOver || drawer.Strip.IsPointerOver || HoverPin.IsPointerOver
                || drawer.Panes.Contains(PaneId.Navigation) && SidebarHandle.IsPointerOver)
                continue;
            // The search box being typed in, or a menu opened from the drawer: look again shortly.
            var busy = drawer.Panes.Contains(PaneId.Navigation) && _navigation.IsSearchFocused
                || drawer.Box.GetVisualDescendantsOfType<Button>().Any(b => b.Flyout?.IsOpen == true);
            if (busy)
                _hideDrawers.Start();
            else
                drawer.Box.IsVisible = false;
        }
    }

    /// <summary>Shows the corner pin of the pane under the pointer, when that pane is at an edge of the window.</summary>
    private void OnPointerOverPanes(object? sender, PointerEventArgs e)
    {
        if (ThemeService.IsDraft || HoverPin.IsPointerOver)
            return;
        var at = e.GetPosition(Layout);
        // Drawers lie over the docked panes, so their panes are looked at first.
        foreach (var pane in _pinEdges.Keys.OrderByDescending(p => _drawers.Values.Any(d => d.Panes.Contains(p))))
        {
            var control = ControlOf(pane);
            if (pane == PaneId.Navigation && SidebarHandle.IsVisible || !control.IsEffectivelyVisible
                || control.TranslatePoint(default, Layout) is not { } origin)
                continue;
            var bounds = new Rect(origin, control.Bounds.Size);
            if (!bounds.Contains(at))
                continue;
            var spot = pane switch
            {
                PaneId.Navigation => new Point(bounds.X + 14, bounds.Y + 6),
                PaneId.TitleBar => new Point(bounds.X + 52, bounds.Y + 6),
                _ => new Point(bounds.Right - 28, bounds.Y + 4),
            };
            _hoverPane = pane;
            HoverPin.Margin = new Thickness(spot.X, spot.Y, 0, 0);
            var pinned = !Unpinned(pane);
            HoverPin.Classes.Set("on", pinned);
            ToolTip.SetTip(HoverPin, pinned
                ? $"Unpin: let the {RetroMania.Core.Themes.Theme.NameOf(pane).ToLowerInvariant()} slide away. It comes back when the pointer reaches this side of the window."
                : $"Pin: keep the {RetroMania.Core.Themes.Theme.NameOf(pane).ToLowerInvariant()} in view");
            HoverPin.IsVisible = true;
            return;
        }
        HoverPin.IsVisible = false;
        _hoverPane = null;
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
        foreach (var pane in Enum.GetValues<PaneId>())
            s.Append(Unpinned(pane) ? '1' : '0');
        return s.ToString();
    }

    /// <summary>
    /// Lays the window out from the theme, in one of two ways: panes docked to the edges in the theme's order,
    /// or panes placed freely on the grid. Panes the user has unpinned go into the drawer of their side instead.
    /// </summary>
    private void BuildLayout()
    {
        var theme = ThemeService.Current;
        var signature = Signature(theme);
        if (signature == _layoutSignature)
            return;
        _layoutSignature = signature;

        _hideDrawers.Stop();
        ClearHost();
        _pinEdges.Clear();
        _hoverPane = null;
        HoverPin.IsVisible = false;
        _featured.ApplyOptions(theme);
        ShowBackdrop(theme);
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
    /// Docks the panes in the theme's order, each taking the whole of its edge of the space that is left; the
    /// games fill the remainder. The status line runs under everything except a navigation pane that comes
    /// first on the left or right, which keeps the window's full height.
    /// </summary>
    private void BuildDockedLayout(Theme theme)
    {
        var all = theme.Layout.Where(d => d.Visible).ToList();
        foreach (var dock in all)
            _pinEdges[dock.Pane] = dock.Edge;
        var away = all.Where(d => Unpinned(d.Pane)).ToList();
        var docks = all.Except(away).ToList();
        var navigationLeads = docks.Count > 0 && docks[0].Pane == PaneId.Navigation && !docks[0].IsHorizontal;
        // The pin in the window's top left corner belongs to a navigation pane on the left, in place or slid away.
        var navigation = all.FirstOrDefault(d => d.Pane == PaneId.Navigation);
        SidebarHandle.IsVisible = !ThemeService.IsDraft && navigation is { Edge: PaneEdge.Left }
            && (away.Contains(navigation) || navigationLeads);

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

        if (!navigationLeads)
            AddStatusLine();
        foreach (var dock in docks)
        {
            var reachesTop = beside[PaneEdge.Top] == Beside.WindowEdge && dock.Edge != PaneEdge.Bottom;
            switch (dock.Pane)
            {
                case PaneId.Navigation:
                    var width = _sidebarWidthChosen || dock.Size <= 0 ? _sidebarWidth : dock.Size;
                    _sidebarWidth = width;
                    ResetPane(_navigation);
                    // The row shape is as tall as its contents need.
                    _navigation.Width = dock.IsHorizontal ? double.NaN : width;
                    _navigation.SetEdge(dock.Edge, reachesTop, resizable: true);
                    Add(_navigation, dock.Edge, Beside.Frame);
                    if (navigationLeads)
                        AddStatusLine();
                    break;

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
                    pane.Margin = ContentMargin(dock.Edge, reachesTop);
                    Add(pane, dock.Edge, Beside.Content);
                    break;
            }
        }
        // The lists panel goes in the menu bar pane when the game info comes straight under it along the top,
        // so the panel sits above the game info; in any other layout it stays with the games.
        var bar = docks.FindIndex(d => d.Pane == PaneId.TitleBar);
        ShowListsAboveInfo(bar >= 0 && bar + 1 < docks.Count && docks[bar].Edge == PaneEdge.Top
            && docks[bar + 1] is { Pane: PaneId.Featured, Edge: PaneEdge.Top });
        ResetPane(_games);
        _games.Margin = new Thickness(SideMargin, beside[PaneEdge.Top] == Beside.WindowEdge ? CaptionHeight + 4 : 0, SideMargin, 0);
        Host.Children.Add(_games);

        foreach (var dock in away)
        {
            var size = dock.Pane == PaneId.Navigation ? _sidebarWidth : dock.IsHorizontal ? dock.Size : UprightWidth(dock);
            AddToDrawer(dock.Pane, dock.Edge, dock.Pane == PaneId.Navigation && dock.IsHorizontal ? 0 : size);
        }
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

    /// <summary>
    /// Puts an unpinned pane into the drawer of its side. At the left or right it keeps its width and takes the
    /// window's height; along the top or bottom it keeps its height (0 leaves that to the pane) and takes the width.
    /// </summary>
    private void AddToDrawer(PaneId pane, PaneEdge edge, double size)
    {
        var drawer = _drawers[edge];
        var upright = edge is PaneEdge.Left or PaneEdge.Right;
        var first = drawer.Panes.Count == 0;
        var control = ControlOf(pane);
        ResetPane(control);
        if (upright)
            control.Width = Math.Max(size, pane == PaneId.TitleBar ? 440 : 200);
        else if (size > 0)
            control.Height = size;
        switch (pane)
        {
            case PaneId.Navigation:
                _navigation.SetEdge(edge, reachesTop: edge != PaneEdge.Bottom && first, resizable: false);
                break;
            case PaneId.TitleBar:
                _titleBar.SetBesideWindowButtons(edge is PaneEdge.Top or PaneEdge.Right && first);
                break;
            default:
                // Clear of the window's title strip when the pane is the first thing below it.
                var top = edge != PaneEdge.Bottom && (upright || first) ? CaptionHeight + 4 : 12;
                control.Margin = upright ? new Thickness(16, top, 16, 16) : new Thickness(SideMargin, top, SideMargin, 16);
                break;
        }
        drawer.Panes.Add(pane);
        // The first pane added is the one nearest the window's edge.
        if (edge is PaneEdge.Right or PaneEdge.Bottom)
            drawer.Stack.Children.Insert(0, control);
        else
            drawer.Stack.Children.Add(control);
    }

    /// <summary>Takes every pane out of the window, including out of a free layout's grid and the drawers, ready to be laid out again.</summary>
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
    }

    /// <summary>The size of the space the panes share, above the status line: what a free layout's grid is laid over.</summary>
    public Size CanvasSize
    {
        get
        {
            var size = Host.Bounds.Size;
            var status = _status.Bounds.Height > 0 ? _status.Bounds.Height : 33;
            return size.Width > 0 && size.Height > status ? new Size(size.Width, size.Height - status) : new Size(1456, 868);
        }
    }

    /// <summary>
    /// Lays the window out from a theme's free layout: the status line along the bottom, and above it each pane
    /// in its own rectangle of the grid. Content panes keep half a gap inside their rectangle, so two that
    /// touch are one gap apart; a pane against the top of the window leaves the title strip clear. A pane that
    /// is away (hidden by the theme, unpinned, or with nothing to show) gives its space to its neighbours.
    /// </summary>
    private void BuildPlacedLayout(IReadOnlyList<PaneRect> placed)
    {
        DockPanel.SetDock(_status, Dock.Bottom);
        Host.Children.Add(_status);

        foreach (var rect in placed.Where(r => r.Visible && r.Pane != PaneId.Games))
        {
            if (RetroMania.Core.Themes.Theme.EdgeIn(placed, rect) is { } side)
                _pinEdges[rect.Pane] = side;
        }
        IReadOnlyList<PaneRect> shown;
        if (ThemeService.IsDraft)
        {
            // The editor shows the canvas as it stands, holes and all.
            shown = placed.Where(r => r.Visible).ToList();
        }
        else
        {
            bool Slid(PaneRect r) => _pinEdges.ContainsKey(r.Pane) && Unpinned(r.Pane);
            shown = RetroMania.Core.Themes.Theme.Reflow(placed, r => Slid(r)
                || r.Pane == PaneId.Featured && Vm is { Detail: null } || r.Pane == PaneId.Info && Vm is { ShowSidePanel: false });
            var canvasSize = CanvasSize;
            foreach (var rect in placed.Where(r => r.Visible && Slid(r)))
            {
                var edge = _pinEdges[rect.Pane];
                AddToDrawer(rect.Pane, edge, edge is PaneEdge.Left or PaneEdge.Right
                    ? Math.Round(rect.W / PaneRect.Columns * canvasSize.Width)
                    : rect.Pane == PaneId.Navigation ? 0 : Math.Round(rect.H / PaneRect.Rows * canvasSize.Height));
            }
        }
        var navigation = placed.FirstOrDefault(r => r.Pane == PaneId.Navigation);
        SidebarHandle.IsVisible = !ThemeService.IsDraft && navigation is { Visible: true, X: <= 0 }
            && _pinEdges.GetValueOrDefault(PaneId.Navigation, PaneEdge.Top) == PaneEdge.Left
            && (Unpinned(PaneId.Navigation) || navigation.Y <= 0);

        var canvas = new PaneCanvas();
        foreach (var rect in shown)
        {
            var reachesTop = rect.Y <= 0;
            var reachesRight = rect.Right >= PaneRect.Columns;
            var pane = ControlOf(rect.Pane);
            ResetPane(pane);
            switch (rect.Pane)
            {
                case PaneId.Navigation:
                    // The border line goes on the side with more of the window beyond it.
                    var edge = rect.IsHorizontal
                        ? rect.Y + rect.H / 2 <= PaneRect.Rows / 2 ? PaneEdge.Top : PaneEdge.Bottom
                        : rect.X + rect.W / 2 <= PaneRect.Columns / 2 ? PaneEdge.Left : PaneEdge.Right;
                    _navigation.SetEdge(edge, reachesTop, resizable: false);
                    break;
                case PaneId.TitleBar:
                    _titleBar.SetBesideWindowButtons(reachesTop && reachesRight);
                    break;
                default:
                    var half = Gap / 2;
                    pane.Margin = new Thickness(
                        rect.X <= 0 ? SideMargin : half,
                        reachesTop ? CaptionHeight + 4 : half,
                        reachesRight ? SideMargin : half,
                        // The games run down to the status line, as they always have.
                        rect.Pane == PaneId.Games && rect.Bottom >= PaneRect.Rows ? 0 : rect.Bottom >= PaneRect.Rows ? Gap : half);
                    break;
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
                return;
            }
            if (_assistant is null)
            {
                _assistant = new AssistantPanel { DataContext = new AskViewModel(Services, game => vm.OpenGameCommand.Execute(game)) };
                AssistantPop.Child = _assistant;
            }
            (_assistant.DataContext as AskViewModel)?.RefreshEngine();
            FitAssistant();
            AssistantPop.IsVisible = true;
            _assistant.FocusQuestion();
        };
        Layout.SizeChanged += (_, _) => FitAssistant();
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
