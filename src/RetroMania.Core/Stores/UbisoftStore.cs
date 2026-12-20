using System.Runtime.Versioning;
using Microsoft.Win32;

namespace RetroMania.Core.Stores;

/// <summary>
/// Ubisoft Connect. Ubisoft publishes no way to read an account's library, so only installed games are listed,
/// from the registry entries Ubisoft Connect writes for each one. Games are started with its uplay:// links.
/// </summary>
public sealed class UbisoftStore : IGameStore
{
    public const string StoreId = "ubisoft";

    private const string Installs = @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs";
    private const string Uninstall = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Uplay Install ";

    public string Id => StoreId;

    public string Name => "Ubisoft Connect";

    public string DownloadUrl => "https://www.ubisoft.com/ubisoft-connect/download";

    public bool IsPresent => OperatingSystem.IsWindows() && HasKey();

    [SupportedOSPlatform("windows")]
    private static bool HasKey()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher");
        return key is not null;
    }

    public IReadOnlyList<StoreGame> Installed() => OperatingSystem.IsWindows() ? Read() : [];

    [SupportedOSPlatform("windows")]
    private static List<StoreGame> Read()
    {
        var games = new List<StoreGame>();
        try
        {
            using var installs = Registry.LocalMachine.OpenSubKey(Installs);
            foreach (var id in installs?.GetSubKeyNames() ?? [])
            {
                using var game = installs!.OpenSubKey(id);
                if (game?.GetValue("InstallDir") is not string dir || !Directory.Exists(dir))
                    continue;
                using var entry = Registry.LocalMachine.OpenSubKey(Uninstall + id);
                var title = entry?.GetValue("DisplayName") as string;
                if (string.IsNullOrWhiteSpace(title))
                    title = Path.GetFileName(Path.TrimEndingDirectorySeparator(dir.Replace('/', '\\')));
                games.Add(new StoreGame(StoreId, id, title!, Path.GetFullPath(dir)));
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
        }
        return games;
    }

    public IReadOnlyList<StoreAction> Actions(string id, string title, bool installed)
    {
        var actions = new List<StoreAction>();
        if (installed)
            actions.Add(StoreLibrary.WindowsUninstall(Name));
        else
            actions.Add(new("Install", $"uplay://launch/{id}/0", null, "Ubisoft Connect offers to download the game.", true));
        actions.Add(new("Open Ubisoft Connect", "uplay://", null, "Your Ubisoft library, where updates are shown and started."));
        return actions;
    }

    public StoreLaunch Launch(string id, string? installFolder) => new(Name, $"uplay://launch/{id}/0", null, installFolder);
}
