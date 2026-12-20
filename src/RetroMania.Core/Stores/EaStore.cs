using System.Runtime.Versioning;
using System.Xml.Linq;
using Microsoft.Win32;

namespace RetroMania.Core.Stores;

/// <summary>
/// EA app (which replaced Origin). EA publishes no way to read an account's library, so only installed games
/// are listed, from the registry entry each game's installer writes and the installerdata.xml inside its
/// folder. Games are started with the origin2:// link the EA app registers.
/// </summary>
public sealed class EaStore : IGameStore
{
    public const string StoreId = "ea";

    private static readonly string[] Keys = [@"SOFTWARE\WOW6432Node\EA Games", @"SOFTWARE\EA Games", @"SOFTWARE\WOW6432Node\Origin Games", @"SOFTWARE\Origin Games"];

    public string Id => StoreId;

    public string Name => "EA app";

    public string DownloadUrl => "https://www.ea.com/ea-app";

    public bool IsPresent => OperatingSystem.IsWindows() && HasApp();

    [SupportedOSPlatform("windows")]
    private static bool HasApp()
    {
        foreach (var path in new[] { @"SOFTWARE\Electronic Arts\EA Desktop", @"SOFTWARE\WOW6432Node\Electronic Arts\EA Desktop", @"SOFTWARE\WOW6432Node\Origin" })
        {
            using var key = Registry.LocalMachine.OpenSubKey(path);
            if (key is not null)
                return true;
        }
        return false;
    }

    public IReadOnlyList<StoreGame> Installed() => OperatingSystem.IsWindows() ? Read() : [];

    [SupportedOSPlatform("windows")]
    private static List<StoreGame> Read()
    {
        var games = new List<StoreGame>();
        foreach (var path in Keys)
        {
            try
            {
                using var root = Registry.LocalMachine.OpenSubKey(path);
                foreach (var name in root?.GetSubKeyNames() ?? [])
                {
                    using var game = root!.OpenSubKey(name);
                    if (game?.GetValue("Install Dir") is not string dir || !Directory.Exists(dir))
                        continue;
                    if (ReadInstaller(dir) is not { } info)
                        continue;
                    var title = game.GetValue("DisplayName") as string;
                    games.Add(new StoreGame(StoreId, info.Id, string.IsNullOrWhiteSpace(title) ? info.Title ?? name : title!, Path.GetFullPath(dir)));
                }
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
            }
        }
        return games.GroupBy(g => g.Id).Select(g => g.First()).ToList();
    }

    /// <summary>The game's EA id and name from the installerdata.xml in its __Installer folder.</summary>
    internal static (string Id, string? Title)? ReadInstaller(string installFolder)
    {
        var file = Path.Combine(installFolder, "__Installer", "installerdata.xml");
        if (!File.Exists(file))
            return null;
        try
        {
            var doc = XDocument.Load(file);
            var id = doc.Descendants("contentID").Select(e => e.Value.Trim()).FirstOrDefault(v => v.Length > 0);
            if (id is null)
                return null;
            var title = doc.Descendants("gameTitle").FirstOrDefault(e => (string?)e.Attribute("locale") is null or "en_US")?.Value.Trim();
            return (id, string.IsNullOrEmpty(title) ? null : title);
        }
        catch (Exception e) when (e is IOException or System.Xml.XmlException)
        {
            return null;
        }
    }

    public IReadOnlyList<StoreAction> Actions(string id, string title, bool installed)
    {
        var actions = new List<StoreAction>();
        if (installed)
            actions.Add(StoreLibrary.WindowsUninstall(Name));
        else
            actions.Add(new("Install", $"origin2://game/launch?offerIds={Uri.EscapeDataString(id)}&autoDownload=1", null, "The EA app downloads the game.", true));
        actions.Add(new("EA app library", "origin2://library/open", null, "Opens the EA app on your library, where updates are shown and started."));
        return actions;
    }

    public StoreLaunch Launch(string id, string? installFolder) =>
        new(Name, $"origin2://game/launch?offerIds={Uri.EscapeDataString(id)}&autoDownload=1", null, installFolder);
}
