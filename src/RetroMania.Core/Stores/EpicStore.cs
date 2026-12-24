using System.Text.Json;

namespace RetroMania.Core.Stores;

/// <summary>
/// Epic Games Store. Epic publishes no way to read an account's library, so only installed games are listed,
/// from the manifest (.item, JSON) the Epic Games Launcher writes for each one. Games are started with the
/// launcher's com.epicgames.launcher:// links, so sign-in and cloud saves work as usual.
/// </summary>
public sealed class EpicStore(string? manifests = null) : IGameStore
{
    public const string StoreId = "epic";

    public string Id => StoreId;

    public string Name => "Epic Games";

    public string DownloadUrl => "https://store.epicgames.com/download";

    public string Manifests { get; } = manifests
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");

    /// <summary>The launcher's list of what it has installed, kept by the old launcher and the new one alike.</summary>
    public string InstalledList { get; init; } = manifests is null
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "UnrealEngineLauncher", "LauncherInstalled.dat")
        : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(manifests)) ?? manifests, "LauncherInstalled.dat");

    private readonly bool _thisPc = manifests is null;

    /// <summary>
    /// The old launcher makes its manifests folder when it is installed. The new one (installed per user, under
    /// AppData) makes nothing there until a game is installed, so its link handler is looked for as well.
    /// </summary>
    public bool IsPresent => Directory.Exists(Manifests) || File.Exists(InstalledList) || (_thisPc && LauncherRegistered());

    private static bool LauncherRegistered()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        foreach (var hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
        {
            try
            {
                using var key = hive.OpenSubKey(@"Software\Classes\com.epicgames.launcher\shell\open\command");
                if (key?.GetValue(null) is string command && LauncherExe(command) is { } exe && File.Exists(exe))
                    return true;
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
            }
        }
        return false;
    }

    /// <summary>The program in a link handler's command: "C:\…\EpicGamesLauncher.exe" %1 → the path.</summary>
    public static string? LauncherExe(string command)
    {
        command = command.Trim();
        if (command.StartsWith('"'))
            return command.IndexOf('"', 1) is > 1 and var end ? command[1..end] : null;
        var exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? command[..(exe + 4)] : null;
    }

    public IReadOnlyList<StoreGame> Installed()
    {
        var games = new List<StoreGame>();
        foreach (var file in Directory.Exists(Manifests) ? Directory.EnumerateFiles(Manifests, "*.item") : [])
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var m = doc.RootElement;
                string? Text(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
                if (Text("AppName") is not { } app || Text("DisplayName") is not { } title || Text("InstallLocation") is not { } folder)
                    continue;
                // Add-ons have their own manifest that points at the main game; unfinished installs can't be played yet.
                if (Text("MainGameAppName") is { } main && main != app)
                    continue;
                if (m.TryGetProperty("bIsIncompleteInstall", out var incomplete) && incomplete.ValueKind == JsonValueKind.True)
                    continue;
                if (m.TryGetProperty("AppCategories", out var cats) && cats.ValueKind == JsonValueKind.Array
                    && !cats.EnumerateArray().Any(c => c.GetString() == "games"))
                    continue;
                if (!Directory.Exists(folder))
                    continue;
                // The launcher's link wants namespace:item:app when it has them.
                var id = Text("CatalogNamespace") is { } ns && Text("CatalogItemId") is { } item ? $"{ns}:{item}:{app}" : app;
                games.Add(new StoreGame(StoreId, id, title, folder));
            }
            catch (Exception e) when (e is IOException or JsonException)
            {
            }
        }
        AddFromInstalledList(games);
        return games;
    }

    /// <summary>
    /// Games in the launcher's installed list that no manifest described. The list has no titles, so the
    /// install folder's name stands in. Unreal Engine itself (UE_…) is left out.
    /// </summary>
    private void AddFromInstalledList(List<StoreGame> games)
    {
        try
        {
            if (!File.Exists(InstalledList))
                return;
            using var doc = JsonDocument.Parse(File.ReadAllText(InstalledList));
            if (!doc.RootElement.TryGetProperty("InstallationList", out var list) || list.ValueKind != JsonValueKind.Array)
                return;
            foreach (var m in list.EnumerateArray())
            {
                string? Text(string name) => m.ValueKind == JsonValueKind.Object && m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
                if (Text("AppName") is not { } app || Text("InstallLocation") is not { } folder || app.StartsWith("UE_", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!Directory.Exists(folder) || games.Any(g => g.Id == app || g.Id.EndsWith(":" + app, StringComparison.Ordinal)))
                    continue;
                var id = Text("NamespaceId") is { } ns && Text("ItemId") is { } item ? $"{ns}:{item}:{app}" : app;
                games.Add(new StoreGame(StoreId, id, Path.GetFileName(folder.TrimEnd('\\', '/')), folder));
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The launcher's own note of the account's library: one file, written as base64 over a JSON list.</summary>
    public string CatalogueCache { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Catalog", "catcache.bin");

    /// <summary>
    /// The games in the account's library, from the list the launcher keeps on this PC. Add-ons, tools and
    /// anything not for Windows are left out. Empty when the launcher hasn't written the list.
    /// </summary>
    public IReadOnlyList<StoreGame> Owned()
    {
        var games = new List<StoreGame>();
        try
        {
            if (!File.Exists(CatalogueCache))
                return games;
            using var doc = JsonDocument.Parse(Convert.FromBase64String(File.ReadAllText(CatalogueCache).Trim()));
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return games;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
                    && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
                if (Text(item, "id") is not { } id || Text(item, "namespace") is not { } ns || Text(item, "title") is not { } title)
                    continue;
                // An add-on names the game it belongs to.
                if (item.TryGetProperty("mainGameItem", out var main) && main.ValueKind == JsonValueKind.Object)
                    continue;
                if (!item.TryGetProperty("categories", out var cats) || cats.ValueKind != JsonValueKind.Array
                    || !cats.EnumerateArray().Any(c => Text(c, "path") == "games")
                    || cats.EnumerateArray().Any(c => Text(c, "path") is "addons" or "digitalextras" or "engines" or "plugins"))
                    continue;
                if (!item.TryGetProperty("releaseInfo", out var releases) || releases.ValueKind != JsonValueKind.Array)
                    continue;
                var release = releases.EnumerateArray().FirstOrDefault(r => Text(r, "appId") is not null
                    && (!r.TryGetProperty("platform", out var p) || p.ValueKind != JsonValueKind.Array
                        || p.EnumerateArray().Any(x => x.GetString() is "Windows" or "Win32")));
                if (Text(release, "appId") is { } app)
                    games.Add(new StoreGame(StoreId, $"{ns}:{id}:{app}", title, null));
            }
        }
        catch (Exception e) when (e is IOException or JsonException or FormatException or UnauthorizedAccessException)
        {
            return [];
        }
        return games.GroupBy(g => g.Id).Select(g => g.First()).ToList();
    }

    public IReadOnlyList<StoreAction> Actions(string id, string title, bool installed)
    {
        var actions = new List<StoreAction>();
        if (installed)
            actions.Add(StoreLibrary.WindowsUninstall(Name));
        else
            actions.Add(new("Install", $"com.epicgames.launcher://apps/{Uri.EscapeDataString(id)}?action=install", null, "The Epic Games launcher asks where to install the game, then downloads it.", true));
        actions.Add(new("Epic Games library", "com.epicgames.launcher://library", null, "Opens the launcher on your library, where updates are shown and started."));
        actions.Add(new("Store page", "https://store.epicgames.com/browse?q=" + Uri.EscapeDataString(title), null, "Looks the game up in the Epic Games Store, in your browser."));
        return actions;
    }

    public StoreLaunch Launch(string id, string? installFolder) => installFolder is not null
        ? new(Name, $"com.epicgames.launcher://apps/{Uri.EscapeDataString(id)}?action=launch&silent=true", null, installFolder)
        : new(Name, $"com.epicgames.launcher://apps/{Uri.EscapeDataString(id)}?action=install", null, null);
}
