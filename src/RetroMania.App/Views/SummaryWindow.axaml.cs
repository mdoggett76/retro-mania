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

    private async void Review_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not RetroMania.App.ViewModels.SummaryViewModel vm)
            return;
        var (png, name) = await System.Threading.Tasks.Task.Run(vm.ReviewPicture);
        await new ReviewWindow(png, name).ShowDialog(this);
    }

    private void Done_Click(object? sender, RoutedEventArgs e) => Close();
}
