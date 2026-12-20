using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace RetroMania.Core.Stores;

/// <summary>
/// Xbox app games, PC Game Pass included. Installed games are found the way the Xbox app lays them out: each
/// drive's games folder (named in the drive's .GamingRoot file, usually XboxGames) holds one folder per game
/// with a MicrosoftGame.config that names it. Games are started through Windows by their app id, as the Start
/// menu does, so Game Pass licensing and cloud saves work as usual.
/// </summary>
public sealed class XboxStore(IReadOnlyList<string>? gameFolders = null) : IGameStore
{
    public const string StoreId = "xbox";

    public string Id => StoreId;

    public string Name => "Xbox";

    public string DownloadUrl => "https://apps.microsoft.com/detail/9mv0b5hzvk9z";

    public bool IsPresent => GameFolders().Count > 0 || (OperatingSystem.IsWindows() && HasApp());

    /// <summary>True when the Xbox app's package is registered for this Windows user.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool HasApp()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
            @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
        return key?.GetSubKeyNames().Any(n => n.StartsWith("Microsoft.GamingApp_", StringComparison.OrdinalIgnoreCase)) == true;
    }

    /// <summary>Each drive's Xbox games folder.</summary>
    public IReadOnlyList<string> GameFolders()
    {
        if (gameFolders is not null)
            return gameFolders.Where(Directory.Exists).ToList();
        var result = new List<string>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady)
                    continue;
                var named = GamingRoot(Path.Combine(drive.RootDirectory.FullName, ".GamingRoot"));
                var folder = Path.Combine(drive.RootDirectory.FullName, named ?? "XboxGames");
                if (Directory.Exists(folder))
                    result.Add(folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return result;
    }

    /// <summary>The folder name in a drive's .GamingRoot file: "RGBX", a count, then the name as UTF-16.</summary>
    internal static string? GamingRoot(string file)
    {
        try
        {
            if (!File.Exists(file))
                return null;
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 10 || Encoding.ASCII.GetString(bytes, 0, 4) != "RGBX")
                return null;
            var name = Encoding.Unicode.GetString(bytes, 8, bytes.Length - 8).TrimEnd('\0');
            return name.Length > 0 && name.IndexOfAny(Path.GetInvalidPathChars()) < 0 ? name : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public IReadOnlyList<StoreGame> Installed()
    {
        var games = new List<StoreGame>();
        foreach (var root in GameFolders())
        {
            foreach (var folder in Directory.EnumerateDirectories(root))
            {
                var content = Path.Combine(folder, "Content");
                if (ReadConfig(Path.Combine(content, "MicrosoftGame.config"), Path.GetFileName(folder)) is { } game)
                    games.Add(new StoreGame(StoreId, game.AppId, game.Title, content));
            }
        }
        return games.GroupBy(g => g.Id).Select(g => g.First()).ToList();
    }

    /// <summary>The game's Windows app id (package family name ! application id) and name from its MicrosoftGame.config.</summary>
    internal static (string AppId, string Title)? ReadConfig(string file, string folderName)
    {
        if (!File.Exists(file))
            return null;
        try
        {
            var doc = XDocument.Load(file);
            var identity = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Identity");
            if ((string?)identity?.Attribute("Name") is not { Length: > 0 } name || (string?)identity.Attribute("Publisher") is not { Length: > 0 } publisher)
                return null;
            var executables = doc.Descendants().Where(e => e.Name.LocalName == "Executable").ToList();
            var app = (string?)executables.FirstOrDefault(e => (string?)e.Attribute("Id") is { Length: > 0 })?.Attribute("Id") ?? "Game";
            var title = (string?)doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "ShellVisuals")?.Attribute("DefaultDisplayName");
            if (string.IsNullOrWhiteSpace(title) || title.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                title = folderName;
            return ($"{name}_{PublisherId(publisher)}!{app}", title!);
        }
        catch (Exception e) when (e is IOException or System.Xml.XmlException)
        {
            return null;
        }
    }

    /// <summary>
    /// The 13-character publisher id Windows puts in a package family name: the first 8 bytes of the SHA-256
    /// of the publisher (as UTF-16), written five bits at a time in Windows' own base-32 alphabet.
    /// </summary>
    internal static string PublisherId(string publisher)
    {
        const string alphabet = "0123456789abcdefghjkmnpqrstvwxyz";
        var hash = SHA256.HashData(Encoding.Unicode.GetBytes(publisher));
        var bits = new StringBuilder();
        foreach (var b in hash.AsSpan(0, 8))
            bits.Append(Convert.ToString(b, 2).PadLeft(8, '0'));
        bits.Append('0');
        var id = new StringBuilder();
        for (var i = 0; i < 65; i += 5)
            id.Append(alphabet[Convert.ToInt32(bits.ToString(i, 5), 2)]);
        return id.ToString();
    }

    public IReadOnlyList<StoreAction> Actions(string id, string title, bool installed)
    {
        // A Game Pass game not on this PC is known by the Store's id for it.
        if (id.StartsWith(GamePassCatalog.Prefix, StringComparison.Ordinal))
        {
            var product = Uri.EscapeDataString(id[GamePassCatalog.Prefix.Length..]);
            return
            [
                new("Install", "ms-windows-store://pdp/?ProductId=" + product, null, "Opens the game's page in the Microsoft Store. Press Install there; it is included with PC Game Pass.", true),
                new("Open in the Xbox app", "msxbox://game/?productId=" + product, null, "The game's page in the Xbox app."),
                new("Page on xbox.com", "https://www.xbox.com/games/store/game/" + product, null, "The game's page on xbox.com, in your browser."),
            ];
        }
        // The id is the app's name for Windows: package family, "!", app. The Store finds its page by the family.
        var family = id.Split('!')[0];
        var actions = new List<StoreAction>
        {
            new("Updates in Microsoft Store", "ms-windows-store://downloadsandupdates", null, "The Store's list of updates, with a button to get them all.", true),
            new("Store page", "ms-windows-store://pdp/?PFN=" + Uri.EscapeDataString(family), null, "The game's page in the Microsoft Store, where it is installed from."),
            new("Open the Xbox app", "msxbox://", null, "Your Xbox library, with Game Pass."),
        };
        if (installed)
            actions.Insert(0, StoreLibrary.WindowsUninstall(Name));
        return actions;
    }

    public StoreLaunch Launch(string id, string? installFolder) => installFolder is not null
        ? new(Name, "explorer.exe", $"shell:AppsFolder\\{id}", installFolder)
        : id.StartsWith(GamePassCatalog.Prefix, StringComparison.Ordinal)
            ? new(Name, "ms-windows-store://pdp/?ProductId=" + Uri.EscapeDataString(id[GamePassCatalog.Prefix.Length..]), null, null)
            : new(Name, "msxbox://", null, null);
}
