using System.Globalization;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace RetroMania.Core.Emulators;

/// <summary>
/// Playing a game with a friend over the network, through RetroArch's netplay: one player hosts, the other
/// joins at the host's address. Both need the same game file and the same RetroArch core.
/// </summary>
public sealed partial record Netplay(bool Host, string? Address = null, int Port = Netplay.DefaultPort, string? Nickname = null)
{
    public const int DefaultPort = 55435;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.\-:]{0,252}$")]
    private static partial Regex AddressShape();

    /// <summary>
    /// What is wrong with an address typed to join at, or null when it will do: a host name or an IP address,
    /// with nothing that could be read as another option.
    /// </summary>
    public static string? Problem(string? address, int port)
    {
        if (string.IsNullOrWhiteSpace(address))
            return "Type the address your friend gave you.";
        if (!AddressShape().IsMatch(address.Trim()))
            return "That doesn't look like an address. It is a name such as my-pc, or numbers such as 192.168.1.20.";
        return port is < 1024 or > 65535 ? "The port is a number from 1024 to 65535. Leave it at 55435 unless your friend changed it." : null;
    }

    /// <summary>
    /// Splits "192.168.1.20:55440" into its address and port; the usual port when none is given. An IPv6
    /// address (more than one colon) is left whole.
    /// </summary>
    public static (string Address, int Port) Split(string typed)
    {
        typed = typed.Trim();
        var colon = typed.LastIndexOf(':');
        if (colon > 0 && typed.IndexOf(':') == colon && int.TryParse(typed[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var port))
            return (typed[..colon], port);
        return (typed, DefaultPort);
    }

    /// <summary>RetroArch's options for this, to go before the game's file.</summary>
    public IReadOnlyList<string> Arguments()
    {
        var args = new List<string>();
        if (Host)
        {
            args.Add("--host");
        }
        else
        {
            args.Add("--connect");
            args.Add((Address ?? "").Trim());
        }
        args.Add("--port");
        args.Add(Port.ToString(CultureInfo.InvariantCulture));
        var nick = new string((Nickname ?? "").Where(c => char.IsLetterOrDigit(c) || c is ' ' or '_' or '-').Take(24).ToArray()).Trim().TrimStart('-').Trim();
        if (nick.Length > 0)
        {
            args.Add("--nick");
            args.Add(nick);
        }
        return args;
    }

    /// <summary>
    /// Settings for the session: the game is not announced on RetroArch's public lobby, and the router is
    /// asked to let a friend outside the house in (UPnP), which works where the router allows it.
    /// </summary>
    public static IReadOnlyList<string> ConfigLines { get; } =
    [
        "netplay_public_announce = \"false\"",
        "netplay_nat_traversal = \"true\"",
    ];

    /// <summary>This PC's addresses on the networks it is connected to, for a friend on the same network to join at.</summary>
    public static IReadOnlyList<string> LocalAddresses()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                .Select(a => a.Address.ToString()).Distinct()];
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }
}
