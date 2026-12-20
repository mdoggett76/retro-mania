using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace RetroMania.App.Views;

/// <summary>One column of a <see cref="ColumnChart"/>: its label, its size, and what hovering over it says.</summary>
public sealed record ChartColumn(string Label, double Value, string Tip);

/// <summary>
/// A chart of upright columns for one measure through time or across a few named groups. The columns share one
/// colour, since their length says everything; the axis and labels are drawn quietly in the text colours.
/// Hovering over a column brightens it and says what it holds.
/// </summary>
public sealed class ColumnChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<ChartColumn>?> ColumnsProperty =
        AvaloniaProperty.Register<ColumnChart, IReadOnlyList<ChartColumn>?>(nameof(Columns));

    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<ColumnChart, IBrush?>(nameof(Fill));

    public static readonly StyledProperty<IBrush?> HoverFillProperty = AvaloniaProperty.Register<ColumnChart, IBrush?>(nameof(HoverFill));

    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<ColumnChart, IBrush?>(nameof(Ink));

    public static readonly StyledProperty<IBrush?> LineProperty = AvaloniaProperty.Register<ColumnChart, IBrush?>(nameof(Line));

    /// <summary>Writes a value on the axis: seconds as "2h", for example.</summary>
    public static readonly StyledProperty<Func<double, string>?> AxisTextProperty =
        AvaloniaProperty.Register<ColumnChart, Func<double, string>?>(nameof(AxisText));

    static ColumnChart()
    {
        AffectsRender<ColumnChart>(ColumnsProperty, FillProperty, HoverFillProperty, InkProperty, LineProperty, AxisTextProperty);
    }

    public IReadOnlyList<ChartColumn>? Columns
    {
        get => GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public IBrush? HoverFill
    {
        get => GetValue(HoverFillProperty);
        set => SetValue(HoverFillProperty, value);
    }

    public IBrush? Ink
    {
        get => GetValue(InkProperty);
        set => SetValue(InkProperty, value);
    }

    public IBrush? Line
    {
        get => GetValue(LineProperty);
        set => SetValue(LineProperty, value);
    }

    public Func<double, string>? AxisText
    {
        get => GetValue(AxisTextProperty);
        set => SetValue(AxisTextProperty, value);
    }

    private const double AxisWidth = 46;
    private const double LabelHeight = 20;
    private const double Top = 8;
    private int _hover = -1;

    private Rect Plot => new(AxisWidth, Top, Math.Max(0, Bounds.Width - AxisWidth), Math.Max(0, Bounds.Height - Top - LabelHeight));

    /// <summary>A round number at or above the largest value, so the axis reads cleanly.</summary>
    internal static double NiceTop(double max, bool time)
    {
        if (max <= 0)
            return time ? 600 : 4;
        double[] steps = time
            ? [300, 600, 900, 1800, 3600, 7200, 14400, 21600, 43200, 86400, 172800, 360000, 720000, 1800000, 3600000]
            : [1, 2, 4, 5, 10, 20, 40, 50, 100, 200, 400, 500, 1000, 2000, 5000, 10000];
        foreach (var step in steps)
        {
            if (max <= step * 4)
                return Math.Ceiling(max / step) * step;
        }
        return max;
    }

    public override void Render(DrawingContext context)
    {
        var columns = Columns;
        var plot = Plot;
        if (columns is null || columns.Count == 0 || plot.Width < 20 || plot.Height < 20)
            return;
        var ink = Ink ?? Brushes.Gray;
        var face = new Typeface(FontFamily.Default);
        var time = AxisText is not null;
        var top = NiceTop(columns.Max(c => c.Value), time);

        // Three quiet lines across, each named on the left; the baseline is a little stronger.
        var line = new Pen(Line ?? Brushes.Gray, 1);
        for (var i = 0; i <= 2; i++)
        {
            var value = top * i / 2;
            var y = Math.Round(plot.Bottom - plot.Height * i / 2) + 0.5;
            context.DrawLine(line, new Point(plot.X, y), new Point(plot.Right, y));
            var text = new FormattedText(AxisText?.Invoke(value) ?? value.ToString("N0", CultureInfo.CurrentCulture),
                CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 11, ink);
            context.DrawText(text, new Point(plot.X - text.Width - 8, y - text.Height / 2));
        }

        var slot = plot.Width / columns.Count;
        var width = Math.Clamp(slot - 2, 2, 28);
        // Name as many columns as fit without touching: every one, every second, every fifth and so on.
        var widest = columns.Max(c => new FormattedText(c.Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 11, ink).Width);
        var every = new[] { 1, 2, 3, 5, 6, 10, 12 }.FirstOrDefault(n => slot * n >= widest + 8, 12);
        for (var i = 0; i < columns.Count; i++)
        {
            var c = columns[i];
            var x = plot.X + slot * i + (slot - width) / 2;
            if (c.Value > 0)
            {
                var height = Math.Max(2, plot.Height * c.Value / top);
                var radius = Math.Min(4, width / 2);
                // Rounded at the top only: the foot sits square on the baseline.
                var rect = new Rect(x, plot.Bottom - height, width, height);
                using (context.PushClip(rect))
                    context.DrawRectangle(i == _hover ? HoverFill ?? Fill : Fill, null, rect.WithHeight(height + radius), radius, radius);
            }
            if (i % every == 0)
            {
                var text = new FormattedText(c.Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 11, ink);
                context.DrawText(text, new Point(x + width / 2 - text.Width / 2, plot.Bottom + 5));
            }
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var columns = Columns;
        var plot = Plot;
        var p = e.GetPosition(this);
        var index = columns is null || columns.Count == 0 || !plot.Inflate(new Thickness(0, 0, 0, LabelHeight)).Contains(p)
            ? -1
            : Math.Clamp((int)((p.X - plot.X) / (plot.Width / columns.Count)), 0, columns.Count - 1);
        if (index == _hover)
            return;
        _hover = index;
        // The whole slot answers, not only the column, so thin and empty columns can be read too.
        ToolTip.SetTip(this, index < 0 ? null : columns![index].Tip);
        ToolTip.SetIsOpen(this, false);
        if (index >= 0)
            ToolTip.SetIsOpen(this, true);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = -1;
        ToolTip.SetIsOpen(this, false);
        InvalidateVisual();
    }
}

/// <summary>A bar lying on its side, as long as its share of the longest in its list.</summary>
public sealed class ShareBar : Control
{
    public static readonly StyledProperty<double> ShareProperty = AvaloniaProperty.Register<ShareBar, double>(nameof(Share));

    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<ShareBar, IBrush?>(nameof(Fill));

    public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<ShareBar, IBrush?>(nameof(Track));

    static ShareBar()
    {
        AffectsRender<ShareBar>(ShareProperty, FillProperty, TrackProperty);
    }

    /// <summary>From 0 to 1.</summary>
    public double Share
    {
        get => GetValue(ShareProperty);
        set => SetValue(ShareProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public IBrush? Track
    {
        get => GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var r = new Rect(Bounds.Size);
        if (r.Width <= 0 || r.Height <= 0)
            return;
        var radius = Math.Min(4, r.Height / 2);
        if (Track is { } track)
            context.DrawRectangle(track, null, r, radius, radius);
        var share = Math.Clamp(Share, 0, 1);
        if (share > 0)
            context.DrawRectangle(Fill, null, r.WithWidth(Math.Max(r.Height, r.Width * share)), radius, radius);
    }
}
