using System;
using Avalonia;
using Avalonia.Controls;
using RetroMania.Core.Themes;

namespace RetroMania.App.Views.Panes;

/// <summary>
/// Lays panes out freely: each child has a rectangle in grid cells (<see cref="PaneRect.Columns"/> by
/// <see cref="PaneRect.Rows"/>) and is given that share of the space, so the layout scales with the window.
/// </summary>
public sealed class PaneCanvas : Panel
{
    public static readonly AttachedProperty<Rect> CellsProperty =
        AvaloniaProperty.RegisterAttached<PaneCanvas, Control, Rect>("Cells");

    static PaneCanvas()
    {
        AffectsParentArrange<PaneCanvas>(CellsProperty);
        AffectsParentMeasure<PaneCanvas>(CellsProperty);
    }

    public static Rect GetCells(Control control) => control.GetValue(CellsProperty);

    public static void SetCells(Control control, Rect cells) => control.SetValue(CellsProperty, cells);

    private static Rect Place(Control child, Size size)
    {
        var c = GetCells(child);
        // Whole pixels, so neighbouring panes meet exactly and their edges stay sharp.
        var left = Math.Round(c.X / PaneRect.Columns * size.Width);
        var top = Math.Round(c.Y / PaneRect.Rows * size.Height);
        var right = Math.Round(c.Right / PaneRect.Columns * size.Width);
        var bottom = Math.Round(c.Bottom / PaneRect.Rows * size.Height);
        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : 0, double.IsFinite(availableSize.Height) ? availableSize.Height : 0);
        foreach (var child in Children)
            child.Measure(Place(child, size).Size);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in Children)
            child.Arrange(Place(child, finalSize));
        return finalSize;
    }
}
