using Avalonia.Controls;

namespace RetroMania.App.Views.Panes;

public partial class TitleBarPane : UserControl
{
    public TitleBarPane()
    {
        InitializeComponent();
    }

    /// <summary>Keeps the menu clear of the window's own buttons when the pane sits in the window's top right corner.</summary>
    public void SetBesideWindowButtons(bool beside) => Menu.Margin = new Avalonia.Thickness(0, 0, beside ? 150 : 16, 0);
}
