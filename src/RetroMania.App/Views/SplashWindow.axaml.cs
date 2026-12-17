using Avalonia.Controls;

namespace RetroMania.App.Views;

/// <summary>Shown while Retro Mania checks for updates and loads the library; the status line says which.</summary>
public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
    }

    public string Status
    {
        get => StatusText.Text ?? "";
        set => StatusText.Text = value;
    }
}
