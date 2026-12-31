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
        DescriptionHost.SizeChanged += (_, _) => FitDescription();
        SizeChanged += (_, e) => Fit(e.NewSize.Width);
        Parts.DataContextChanged += (_, _) =>
        {
            if (_detail is not null)
                _detail.PropertyChanged -= OnDetailChanged;
            _detail = Parts.DataContext as RetroMania.App.ViewModels.GameDetailViewModel;
            if (_detail is not null)
                _detail.PropertyChanged += OnDetailChanged;
            ShowPicture();
            // The row of buttons differs from game to game (a store game has one more).
            Refit();
        };
    }

    private void Refit()
    {
        _shape = null;
        Fit(Bounds.Width);
    }

    private void OnDetailChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RetroMania.App.ViewModels.GameDetailViewModel.HasBoxArt))
            ShowPicture();
        // The side column is there for the similar games even where the theme hides the save states.
        if (e.PropertyName == nameof(RetroMania.App.ViewModels.GameDetailViewModel.HasSideGames) && !_showSaves)
            Refit();
        // One more button in the row: the parts may need a smaller shape to keep it clear of the side column.
        if (e.PropertyName is nameof(RetroMania.App.ViewModels.GameDetailViewModel.HasVersions))
            Refit();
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
        SoundLayer.IsVisible = !boxOnly;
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

    // What the parts beside the details take of the pane's width in each shape: the padding, the picture, the
    // gaps and (with a side column) the save states.
    private const double WideSide = 752, WideAlone = 468, CompactSide = 574, CompactAlone = 334;

    /// <summary>
    /// The shape for a pane this wide whose details need <paramref name="details"/> across (the row of buttons
    /// is the widest thing there): a shape that would leave the details less is passed over for a smaller one,
    /// so the buttons never run under the save states and similar games.
    /// </summary>
    public static Shape ShapeFor(double width, double details, bool side)
    {
        var shape = ShapeFor(width);
        if (shape == Shape.Wide && width - (side ? WideSide : WideAlone) < details)
            shape = Shape.Compact;
        if (shape == Shape.Compact && width - (side ? CompactSide : CompactAlone) < details)
            shape = Shape.Narrow;
        if (shape == Shape.Narrow && width - CompactAlone < details)
            shape = Shape.Upright;
        return shape;
    }

    /// <summary>How wide the row of Play and the icon buttons is for the game on show.</summary>
    private double ButtonsWidth()
    {
        // Play, then favourite, settings, companion, edit and look up; a gap of 10 between each.
        const double play = 104, icon = 56;
        var icons = 5 + (_detail?.HasVersions == true ? 1 : 0) + (_detail?.HasStoreActions == true ? 1 : 0);
        return play + (icons * icon) + 8;
    }

    /// <summary>
    /// Side by side, the description runs to as many lines as fit between the tags and the buttons; stacked, where
    /// the pane scrolls and has no height of its own, it keeps to five.
    /// </summary>
    private void FitDescription()
    {
        const double lineHeight = 21;
        var lines = _shape == Shape.Upright ? 5 : Math.Max(2, (int)Math.Floor(DescriptionHost.Bounds.Height / lineHeight));
        if (DescriptionText.MaxLines != lines)
            DescriptionText.MaxLines = lines;
    }

    private void Fit(double width)
    {
        if (width <= 0)
            return;
        var shape = ShapeFor(width, ButtonsWidth(), _showSaves || _detail?.HasSideGames == true);
        if (shape == Shape.Upright)
            // The picture keeps its proportions as the pane is made wider or narrower.
            PicturePart.Height = Math.Clamp(Math.Round((width - 50) * 0.62), 150, 320);
        if (shape == _shape)
            return;
        _shape = shape;
        var upright = shape == Shape.Upright;
        // The side column holds the save states and, under them, the similar games.
        var side = _showSaves || _detail?.HasSideGames == true;
        Parts.ColumnDefinitions = new ColumnDefinitions(shape switch
        {
            // Every shape keeps the same number of columns, so no part is ever left in a column that isn't there.
            Shape.Wide => side ? "390,28,*,24,260" : "390,28,*,0,0",
            Shape.Compact => side ? "260,24,*,20,220" : "260,24,*,0,0",
            Shape.Narrow => "260,24,*,0,0",
            _ => "*,0,0,0,0",
        });
        Parts.RowDefinitions = new RowDefinitions(upright ? "Auto,20,Auto,24,Auto" : "*");
        Grid.SetColumn(DetailsPart, upright ? 0 : 2);
        Grid.SetRow(DetailsPart, upright ? 2 : 0);
        Grid.SetColumn(SidePart, upright ? 0 : 4);
        Grid.SetRow(SidePart, upright ? 4 : 0);
        SidePart.IsVisible = shape != Shape.Narrow && side;
        SavesPart.IsVisible = _showSaves;
        // Without the save states above them, the similar games sit at the top of the column.
        DockPanel.SetDock(SimilarPart, _showSaves && !upright ? Dock.Bottom : Dock.Top);
        SimilarPart.Margin = new Thickness(0, _showSaves && !upright ? 12 : 0, 0, upright && _showSaves ? 16 : 0);
        if (!upright)
            PicturePart.Height = double.NaN;
        Scroller.VerticalScrollBarVisibility = upright ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;

        // Stacked, the name may run to two lines and the description to more; the buttons follow the text.
        TitleText.FontSize = upright ? 26 : shape == Shape.Wide ? 36 : 30;
        TitleText.TextWrapping = upright ? TextWrapping.Wrap : TextWrapping.NoWrap;
        TitleText.MaxLines = upright ? 2 : 1;
        FitDescription();
        ButtonsRow.Margin = new Thickness(0, upright ? 16 : 0, 0, 0);
        // Room for the scroll bar beside the stacked parts.
        Parts.Margin = new Thickness(0, 0, upright ? 14 : 0, 0);
    }

    /// <summary>A store action was picked from the list: run it and put the list away.</summary>
    private void StoreAction_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RetroMania.Core.Stores.StoreAction action }
            && DataContext is ViewModels.MainViewModel { Detail: { } detail })
            detail.RunStoreActionCommand.Execute(action);
        StoreButton.Flyout?.Hide();
    }

    /// <summary>A version was picked from the list: put the list away, then show that version.</summary>
    private void Version_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        // The choice is read before the list is put away: closing the list empties it, and the button with it.
        var choice = (sender as Button)?.DataContext as ViewModels.GameVersionChoice;
        VersionButton.Flyout?.Hide();
        if (choice is not null && DataContext is ViewModels.MainViewModel vm)
            vm.SwitchVersionCommand.Execute(choice);
    }
}
