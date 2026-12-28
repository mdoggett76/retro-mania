using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using RetroMania.Core.Emulators;

namespace RetroMania.App.Views;

/// <summary>
/// Play with a friend: host the game on this PC, or join a friend who is hosting it. Closes with what was
/// chosen, or null.
/// </summary>
public sealed class NetplayWindow : Window
{
    private readonly TextBox _address = new() { PlaceholderText = "Your friend's address, such as 192.168.1.20", MinWidth = 320 };
    private readonly TextBox _name = new() { PlaceholderText = "Your name in the game (optional)", MaxLength = 24, MinWidth = 320 };
    private readonly TextBlock _problem = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13 };

    public NetplayWindow() : this("this game")
    {
    }

    public NetplayWindow(string game)
    {
        Title = "Play with a friend";
        Width = 600;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        TextBlock Hint(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20, Classes = { "hint" } };
        TextBlock Label(string text) => new() { Text = text, Classes = { "label" } };

        var addresses = Netplay.LocalAddresses();
        var host = new Button { Content = "Host the game", Classes = { "primary" } };
        host.Click += (_, _) => Close(new Netplay(true, Nickname: _name.Text));
        var join = new Button { Content = "Join", Classes = { "primary" }, IsDefault = true };
        join.Click += (_, _) => Join();
        var cancel = new Button { Content = "Cancel", Classes = { "outline" }, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        cancel.Click += (_, _) => Close(null);

        Content = new StackPanel
        {
            Margin = new Thickness(28, 24),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "Play " + game + " with a friend", FontSize = 22, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap },
                Hint("One of you hosts and the other joins. You both need the same game file and the same RetroArch core. "
                     + "The game starts from the beginning: save states are not loaded."),
                _name,
                Label("HOST"),
                Hint(addresses.Count == 0
                    ? "Start the game here and give your friend this PC's address."
                    : "Start the game here and give your friend this PC's address: " + string.Join(" or ", addresses)
                      + ". That works for a friend on the same network. For a friend elsewhere, give them your internet address instead; "
                      + "your router must let port 55435 through, which RetroArch asks it to do."),
                host,
                Label("JOIN"),
                Hint("Type the address your friend gave you, after they have started hosting."),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _address, join } },
                _problem,
                cancel,
            },
        };
    }

    private void Join()
    {
        var (address, port) = Netplay.Split(_address.Text ?? "");
        if (Netplay.Problem(address, port) is { } problem)
        {
            _problem.Text = problem;
            return;
        }
        Close(new Netplay(false, address, port, _name.Text));
    }

    public static Task<Netplay?> AskAsync(Window owner, string game) => new NetplayWindow(game).ShowDialog<Netplay?>(owner);
}
