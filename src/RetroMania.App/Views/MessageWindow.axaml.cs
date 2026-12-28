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
        // A question asked during set-up can be answered with the controller too.
        RetroMania.App.Services.PadNavigation.Attach(this);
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

    /// <summary>Asks a question with two ways to go ahead. Returns 1 for <paramref name="first"/>, 2 for <paramref name="second"/>, 0 for Cancel.</summary>
    public static async Task<int> ChooseAsync(Window owner, string title, string heading, string body, string first, string second)
    {
        var w = new MessageWindow { Title = title };
        w.Heading.Text = heading;
        w.Body.Text = body;
        w.OkButton.Content = first;
        w.OtherButton.Content = second;
        w.OtherButton.IsVisible = true;
        await w.ShowDialog(owner);
        return w._other ? 2 : w.Confirmed ? 1 : 0;
    }

    private bool _other;

    private void Other_Click(object? sender, RoutedEventArgs e)
    {
        _other = true;
        Close();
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
