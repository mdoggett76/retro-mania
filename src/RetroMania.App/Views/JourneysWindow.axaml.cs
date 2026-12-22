using Avalonia.Controls;
using Avalonia.Interactivity;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views;

/// <summary>Journeys: the tours made so far, the one picked with its stops, and a box to plan a new one.</summary>
public partial class JourneysWindow : Window
{
    public JourneysWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is JourneysViewModel vm)
                vm.CloseRequested += (_, _) => Close();
        };
        Closed += (_, _) => (DataContext as JourneysViewModel)?.Cancel();
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
