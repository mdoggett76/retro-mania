using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views;

/// <summary>
/// A list of sources the user ticks and drags into order. A row is dragged by its grip: as the pointer passes
/// the middle of the row above or below, the two change places.
/// </summary>
public partial class SourceOrderList : UserControl
{
    private SourceRow? _dragging;

    public SourceOrderList()
    {
        InitializeComponent();
        // The pointer is held by the whole list, not the row: the row's own controls are remade as it moves.
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        PointerCaptureLost += (_, _) => _dragging = null;
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Source is not Visual source)
            return;
        var grip = source.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("grip"));
        if (grip?.DataContext is not SourceRow row)
            return;
        _dragging = row;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_dragging is null || DataContext is not SourceListViewModel list)
            return;
        list.Move(_dragging, PlaceAt(e.GetPosition(List).Y, list.Rows.IndexOf(_dragging)));
        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragging is null)
            return;
        _dragging = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    /// <summary>The place in the list the dragged row belongs at, for a pointer this far down the list.</summary>
    private int PlaceAt(double y, int from)
    {
        var middles = Enumerable.Range(0, List.ItemCount)
            .Select(i => List.ContainerFromIndex(i) is { } c && c.TranslatePoint(new Point(0, c.Bounds.Height / 2), List) is { } p ? p.Y : double.NaN)
            .ToList();
        return PlaceFor(y, from, middles);
    }

    /// <summary>
    /// Where a row dragged from one place belongs, given how far down the list the pointer is and the middle
    /// of each row: it moves up past every row whose middle the pointer is above, and down likewise.
    /// </summary>
    public static int PlaceFor(double y, int from, System.Collections.Generic.IReadOnlyList<double> middles)
    {
        var to = from;
        while (to > 0 && y < middles[to - 1])
            to--;
        while (to < middles.Count - 1 && y > middles[to + 1])
            to++;
        return to;
    }
}
