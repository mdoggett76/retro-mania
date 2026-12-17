using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace RetroMania.App.Views;

/// <summary>A simple message or yes/no question in the app's own style.</summary>
public partial class MessageWindow : Window
{
    public MessageWindow()
    {
        InitializeComponent();
    }

    public bool Confirmed { get; private set; }

    /// <summary>Asks a question; returns true only when the user presses <paramref name="yes"/>.</summary>
    public static async Task<bool> AskAsync(Window owner, string title, string heading, string body, string yes, string no = "Cancel")
    {
        var w = new MessageWindow { Title = title };
        w.Heading.Text = heading;
        w.Body.Text = body;
        w.OkButton.Content = yes;
        w.CancelButton.Content = no;
        await w.ShowDialog(owner);
        return w.Confirmed;
    }

    public static Task ShowAsync(Window owner, string title, string heading, string body)
    {
        var w = new MessageWindow { Title = title };
        w.Heading.Text = heading;
        w.Body.Text = body;
        w.CancelButton.IsVisible = false;
        w.OkButton.IsDefault = true;
        return w.ShowDialog(owner);
    }

    private void Ok_Click(object? sender, RoutedEventArgs e)
    {
        Confirmed = true;
        Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}
