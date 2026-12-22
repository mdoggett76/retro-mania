using Avalonia.Controls;
using Avalonia.Interactivity;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views;

/// <summary>Smart Fix: the library's problems, with a tick box beside each one that can be fixed.</summary>
public partial class SmartFixWindow : Window
{
    public SmartFixWindow()
    {
        InitializeComponent();
        Opened += (_, _) => (DataContext as SmartFixViewModel)?.ScanCommand.Execute(null);
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
