using Avalonia.Controls;
using Avalonia.Interactivity;

namespace RetroMania.App.Views;

/// <summary>The Summary screen: play statistics with charts, for all time, a year or a month.</summary>
public partial class SummaryWindow : Window
{
    public SummaryWindow()
    {
        InitializeComponent();
    }

    private void Done_Click(object? sender, RoutedEventArgs e) => Close();
}
