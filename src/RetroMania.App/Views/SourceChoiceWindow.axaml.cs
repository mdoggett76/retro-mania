using Avalonia.Controls;
using Avalonia.Interactivity;

namespace RetroMania.App.Views;

/// <summary>Asks which copy of a game to keep when it is in the library from more than one source.</summary>
public partial class SourceChoiceWindow : Window
{
    public SourceChoiceWindow()
    {
        InitializeComponent();
        RetroMania.App.Services.PadNavigation.Attach(this);
    }

    /// <summary>True when the user answered; false when they stopped the questions.</summary>
    public bool Continue { get; private set; }

    private void Continue_Click(object? sender, RoutedEventArgs e)
    {
        Continue = true;
        Close();
    }

    private void Stop_Click(object? sender, RoutedEventArgs e) => Close();
}
