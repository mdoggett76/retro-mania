using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using RetroMania.App.ViewModels;
using RetroMania.Core.Themes;

namespace RetroMania.App.Views.Panes;

public partial class NavigationPane : UserControl
{
    public NavigationPane()
    {
        InitializeComponent();
        // Headings look and behave differently from the rows you pick.
        SideNav.ContainerPrepared += (_, e) => e.Container.Classes.Set("heading", e.Container.DataContext is NavHeading);
        Resizer.DragDelta += (_, e) => ResizeDragged?.Invoke(this, _edge == PaneEdge.Right ? -e.Vector.X : e.Vector.X);
        Resizer.DragCompleted += (_, _) => ResizeCompleted?.Invoke(this, EventArgs.Empty);
    }

    private PaneEdge _edge = PaneEdge.Left;

    /// <summary>The inner edge was dragged by this many pixels: positive makes the pane wider.</summary>
    public event EventHandler<double>? ResizeDragged;

    public event EventHandler? ResizeCompleted;

    /// <summary>
    /// Fits the pane to the side it is docked to: the border line and the resize edge go on the side that
    /// faces the rest of the window, and a pane that reaches the top of the window leaves room for the title strip.
    /// </summary>
    public void SetEdge(PaneEdge edge, bool reachesTop, bool resizable)
    {
        _edge = edge;
        Chrome.BorderThickness = edge switch
        {
            PaneEdge.Left => new Thickness(0, 0, 1, 0),
            PaneEdge.Right => new Thickness(1, 0, 0, 0),
            PaneEdge.Top => new Thickness(0, 0, 0, 1),
            _ => new Thickness(0, 1, 0, 0),
        };
        Chrome.Padding = new Thickness(16, reachesTop ? 44 : 16, 16, 24);
        CaptionStrip.IsVisible = reachesTop;
        Resizer.IsVisible = resizable && edge is PaneEdge.Left or PaneEdge.Right;
        Resizer.HorizontalAlignment = edge == PaneEdge.Right ? HorizontalAlignment.Left : HorizontalAlignment.Right;
    }

    public bool IsSearchFocused => SearchBox.IsFocused;

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }
}
