using Avalonia.Controls;
using Avalonia.Interactivity;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views;

/// <summary>Publisher Spotlight: the publishers on the left, the one picked with its story, games and review scores.</summary>
public partial class PublishersWindow : Window
{
    public PublishersWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is PublishersViewModel vm)
                vm.CloseRequested += (_, _) => Close();
        };
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
