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
    private string _picture = "auto";
    private bool _showSaves = true;
    private RetroMania.App.ViewModels.GameDetailViewModel? _detail;

    public FeaturedPane()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Fit(e.NewSize.Width);
        Parts.DataContextChanged += (_, _) =>
        {
            if (_detail is not null)
                _detail.PropertyChanged -= OnDetailChanged;
            _detail = Parts.DataContext as RetroMania.App.ViewModels.GameDetailViewModel;
            if (_detail is not null)
                _detail.PropertyChanged += OnDetailChanged;
            ShowPicture();
        };
    }

    private void OnDetailChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RetroMania.App.ViewModels.GameDetailViewModel.HasBoxArt))
            ShowPicture();
    }

    /// <summary>
    /// Takes the pane's options from the theme: which picture it shows (the usual mix, the screenshot or video
    /// alone, or the box art alone) and whether the save states are listed.
    /// </summary>
    public void ApplyOptions(RetroMania.Core.Themes.Theme theme)
    {
        var picture = theme.Option(RetroMania.Core.Themes.PaneId.Featured, RetroMania.Core.Themes.Theme.PictureOption) switch
        {
            "screenshot" => "screenshot",
            "box" => "box",
            _ => "auto",
        };
        var saves = theme.Option(RetroMania.Core.Themes.PaneId.Featured, RetroMania.Core.Themes.Theme.SavesOption) != "hide";
        if (picture == _picture && saves == _showSaves)
            return;
        (_picture, _showSaves) = (picture, saves);
        ShowPicture();
        // Lay the parts out again with or without the save states.
        _shape = null;
        Fit(Bounds.Width);
    }

    private void ShowPicture()
    {
        // Box art alone only for a game that has some; otherwise the pane shows what it has.
        var boxOnly = _picture == "box" && _detail?.HasBoxArt == true;
        ShotLayer.IsVisible = !boxOnly;
        Video.IsVisible = !boxOnly;
        BoxOverLayer.IsVisible = _picture == "auto";
        BoxAloneLayer.IsVisible = !boxOnly;
        BoxOnly.IsVisible = boxOnly;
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
            // Every shape keeps the same number of columns, so no part is ever left in a column that isn't there.
            Shape.Wide => _showSaves ? "390,28,*,24,260" : "390,28,*,0,0",
            Shape.Compact => _showSaves ? "260,24,*,20,220" : "260,24,*,0,0",
            Shape.Narrow => "260,24,*,0,0",
            _ => "*,0,0,0,0",
        });
        Parts.RowDefinitions = new RowDefinitions(upright ? "Auto,20,Auto,24,Auto" : "*");
        Grid.SetColumn(DetailsPart, upright ? 0 : 2);
        Grid.SetRow(DetailsPart, upright ? 2 : 0);
        Grid.SetColumn(SavesPart, upright ? 0 : 4);
        Grid.SetRow(SavesPart, upright ? 4 : 0);
        SavesPart.IsVisible = shape != Shape.Narrow && _showSaves;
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
