using Avalonia.Controls;
using Avalonia.Interactivity;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views;

public partial class GameSettingsWindow : Window
{
    public GameSettingsWindow()
    {
        InitializeComponent();
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        (DataContext as GameSettingsViewModel)?.SaveCommand.Execute(null);
        Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}
