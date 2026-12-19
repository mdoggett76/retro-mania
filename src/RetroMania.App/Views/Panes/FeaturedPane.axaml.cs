using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace RetroMania.App.Views.Panes;

public partial class FeaturedPane : UserControl
{
    /// <summary>How the pane's three parts (picture, details, save states) are set out.</summary>
    public enum Shape
    {
        /// <summary>Side by side at full size: the look the pane has always had.</summary>
        Wide,

        /// <summary>Side by side with a smaller picture and narrower save states.</summary>
        Compact,

        /// <summary>Picture and details side by side; no room for the save states.</summary>
        Narrow,

        /// <summary>One under another, with a scroll bar: for a pane at the left or right.</summary>
        Upright,
    }

    private Shape? _shape;

    public FeaturedPane()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Fit(e.NewSize.Width);
    }

    /// <summary>The shape in use, for tests and the theme editor.</summary>
    public Shape CurrentShape => _shape ?? Shape.Wide;

    public static Shape ShapeFor(double width) => width switch
    {
        >= 1000 => Shape.Wide,
        >= 860 => Shape.Compact,
        >= 620 => Shape.Narrow,
        _ => Shape.Upright,
    };

    private void Fit(double width)
    {
        if (width <= 0)
            return;
        var shape = ShapeFor(width);
        if (shape == Shape.Upright)
            // The picture keeps its proportions as the pane is made wider or narrower.
            PicturePart.Height = Math.Clamp(Math.Round((width - 50) * 0.62), 150, 320);
        if (shape == _shape)
            return;
        _shape = shape;
        var upright = shape == Shape.Upright;
        Parts.ColumnDefinitions = new ColumnDefinitions(shape switch
        {
            Shape.Wide => "390,28,*,24,260",
            Shape.Compact => "260,24,*,20,220",
            Shape.Narrow => "260,24,*",
            _ => "*",
        });
        Parts.RowDefinitions = new RowDefinitions(upright ? "Auto,20,Auto,24,Auto" : "*");
        Grid.SetColumn(DetailsPart, upright ? 0 : 2);
        Grid.SetRow(DetailsPart, upright ? 2 : 0);
        Grid.SetColumn(SavesPart, upright ? 0 : 4);
        Grid.SetRow(SavesPart, upright ? 4 : 0);
        SavesPart.IsVisible = shape != Shape.Narrow;
        if (!upright)
            PicturePart.Height = double.NaN;
        Scroller.VerticalScrollBarVisibility = upright ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;

        // Stacked, the name may run to two lines and the description to more; the buttons follow the text.
        TitleText.FontSize = upright ? 26 : shape == Shape.Wide ? 36 : 30;
        TitleText.TextWrapping = upright ? TextWrapping.Wrap : TextWrapping.NoWrap;
        TitleText.MaxLines = upright ? 2 : 1;
        DescriptionText.MaxLines = upright ? 5 : 2;
        ButtonsRow.Margin = new Thickness(0, upright ? 16 : 0, 0, 0);
        ButtonsRow.Orientation = upright ? Avalonia.Layout.Orientation.Vertical : Avalonia.Layout.Orientation.Horizontal;
        SummaryPart.Margin = new Thickness(upright ? 0 : 8, 0, 0, 0);
        // Room for the scroll bar beside the stacked parts.
        Parts.Margin = new Thickness(0, 0, upright ? 14 : 0, 0);
    }
}
