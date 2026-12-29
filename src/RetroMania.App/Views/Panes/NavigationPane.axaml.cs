using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using RetroMania.App.ViewModels;
using RetroMania.Core.Themes;

namespace RetroMania.App.Views.Panes;

public partial class NavigationPane : UserControl
{
    private readonly Flyout _browse;
    private readonly Border _browseHost = new() { Width = 300, MaxHeight = 560 };
    private MainViewModel? _vm;

    public NavigationPane()
    {
        InitializeComponent();
        // Headings look and behave differently from the rows you pick.
        SideNav.ContainerPrepared += (_, e) => e.Container.Classes.Set("heading", e.Container.DataContext is NavRow { IsHeading: true });
        Resizer.DragDelta += (_, e) => ResizeDragged?.Invoke(this, _edge == PaneEdge.Right ? -e.Vector.X : e.Vector.X);
        Resizer.DragCompleted += (_, _) => ResizeCompleted?.Invoke(this, EventArgs.Empty);

        SideNav.AddHandler(ContextRequestedEvent, OnNavContextRequested);
        // A click on the row that is already picked changes nothing in the list, so a search would stay on
        // screen: the click leaves the search and shows that row's own games again.
        SideNav.AddHandler(TappedEvent, (_, e) =>
        {
            var source = e.Source as StyledElement;
            while (source is not null && source.DataContext is not NavRow)
                source = source.Parent;
            if (_vm is { } vm && source?.DataContext is NavRow row && ReferenceEquals(row, vm.SelectedNav))
                vm.LeaveSearchFor(row);
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        _browse = new Flyout { Content = _browseHost, Placement = PlacementMode.BottomEdgeAlignedRight };
        _browse.FlyoutPresenterClasses.Add("nav");
        BrowseButton.Flyout = _browse;
        // Picking a place from the drop-down closes it; folding a group away does not.
        SideNav.SelectionChanged += (_, e) =>
        {
            if (IsHorizontal && e.AddedItems.Count > 0)
                _browse.Hide();
        };
    }

    /// <summary>Right-click on a sidebar row: what can be done for that row's games.</summary>
    private void OnNavContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        var source = e.Source as StyledElement;
        while (source is not null && source.DataContext is not NavRow)
            source = source.Parent;
        if (_vm is not { } vm || source is not Control { DataContext: NavRow row } control)
            return;
        var actions = vm.GroupActions(row);
        if (actions.Count == 0)
            return;
        var menu = new MenuFlyout();
        foreach (var action in actions)
        {
            var item = new MenuItem { Header = action.Label };
            item.Click += async (_, _) =>
            {
                if (action.Confirm is { } question && TopLevel.GetTopLevel(this) is Window owner
                    && !await MessageWindow.AskAsync(owner, "Look up again", action.Label + "?", question, "Look them up"))
                    return;
                await action.Run();
            };
            menu.Items.Add(item);
        }
        menu.ShowAt(control, true);
        e.Handled = true;
    }

    private PaneEdge _edge = PaneEdge.Left;

    /// <summary>The inner edge was dragged by this many pixels: positive makes the pane wider.</summary>
    public event EventHandler<double>? ResizeDragged;

    public event EventHandler? ResizeCompleted;

    /// <summary>True while the pane is in its row shape, along the top or bottom of the window.</summary>
    public bool IsHorizontal { get; private set; }

    /// <summary>
    /// Fits the pane to the side it is docked to: the border line and the resize edge go on the side that
    /// faces the rest of the window, and a pane that reaches the top of the window leaves room for the title strip.
    /// Along the top or bottom the pane takes its row shape.
    /// </summary>
    public void SetEdge(PaneEdge edge, bool reachesTop, bool resizable)
    {
        _edge = edge;
        var horizontal = edge is PaneEdge.Top or PaneEdge.Bottom;
        Chrome.BorderThickness = edge switch
        {
            PaneEdge.Left => new Thickness(0, 0, 1, 0),
            PaneEdge.Right => new Thickness(1, 0, 0, 0),
            PaneEdge.Top => new Thickness(0, 0, 0, 1),
            _ => new Thickness(0, 1, 0, 0),
        };
        Chrome.Padding = horizontal
            ? new Thickness(16, reachesTop ? 40 : 10, 16, 10)
            : new Thickness(16, reachesTop ? 44 : 16, 16, 24);
        CaptionStrip.IsVisible = reachesTop;
        Resizer.IsVisible = resizable && !horizontal;
        Resizer.HorizontalAlignment = edge == PaneEdge.Right ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        SetShape(horizontal);
    }

    /// <summary>Moves the logo, the search box and the list between the stacked shape and the row shape.</summary>
    private void SetShape(bool horizontal)
    {
        if (horizontal == IsHorizontal)
            return;
        IsHorizontal = horizontal;
        _browse.Hide();
        Column.Children.Remove(LogoHost);
        Column.Children.Remove(SearchBox);
        Column.Children.Remove(SideNav);
        Bar.Children.Remove(LogoHost);
        Bar.Children.Remove(SearchBox);
        _browseHost.Child = null;
        if (horizontal)
        {
            DockPanel.SetDock(LogoHost, Dock.Left);
            LogoHost.Margin = new Thickness(8, 0, 24, 0);
            LogoHost.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(SearchBox, Dock.Left);
            SearchBox.Margin = new Thickness(0, 0, 16, 0);
            SearchBox.Width = 260;
            SearchBox.VerticalAlignment = VerticalAlignment.Center;
            Bar.Children.Insert(0, LogoHost);
            Bar.Children.Insert(1, SearchBox);
            _browseHost.Child = SideNav;
        }
        else
        {
            DockPanel.SetDock(LogoHost, Dock.Top);
            LogoHost.Margin = new Thickness(8, 0, 0, 20);
            LogoHost.VerticalAlignment = VerticalAlignment.Stretch;
            DockPanel.SetDock(SearchBox, Dock.Top);
            SearchBox.Margin = new Thickness(0, 0, 0, 20);
            SearchBox.Width = double.NaN;
            SearchBox.VerticalAlignment = VerticalAlignment.Stretch;
            Column.Children.Add(LogoHost);
            Column.Children.Add(SearchBox);
            Column.Children.Add(SideNav);
        }
        Column.IsVisible = !horizontal;
        Bar.IsVisible = horizontal;
        ShowQuickLinks();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.Nav.CollectionChanged -= OnNavChanged;
            _vm.PropertyChanged -= OnVmChanged;
        }
        _vm = DataContext as MainViewModel;
        if (_vm is not null)
        {
            _vm.Nav.CollectionChanged += OnNavChanged;
            _vm.PropertyChanged += OnVmChanged;
        }
        ShowQuickLinks();
    }

    private void OnNavChanged(object? sender, NotifyCollectionChangedEventArgs e) => ShowQuickLinks();

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SelectedNav))
            ShowQuickLinks();
    }

    /// <summary>
    /// The row shape's buttons: the places listed before the first heading (favourites, recently played and so
    /// on). Everything under a heading is in the drop-down, whose button names the place when one of those is picked.
    /// </summary>
    private void ShowQuickLinks()
    {
        if (!IsHorizontal || _vm is null)
            return;
        var quick = _vm.Nav.TakeWhile(row => !row.IsHeading).OfType<SectionItem>().ToList();
        // The buttons are kept while the same places are listed, so a press isn't lost to a rebuild.
        if (!QuickLinks.Children.Select(c => c.Tag).SequenceEqual(quick))
        {
            QuickLinks.Children.Clear();
            foreach (var item in quick)
            {
                var button = new Button { Classes = { "sidetab" }, Content = item.Name, Tag = item, FontSize = 14, Padding = new Thickness(12, 8) };
                AutomationProperties.SetName(button, item.Name);
                button.Click += (_, _) => _vm?.SelectedNav = item;
                QuickLinks.Children.Add(button);
            }
        }
        foreach (var button in QuickLinks.Children)
            button.Classes.Set("on", ReferenceEquals(button.Tag, _vm.SelectedNav));
        BrowseText.Text = _vm.SelectedNav switch
        {
            PlatformNavItem platform => platform.Name,
            SectionItem section when !quick.Contains(section) => section.Name,
            _ => "Browse",
        };
    }

    public bool IsSearchFocused => SearchBox.IsFocused;

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }
}
