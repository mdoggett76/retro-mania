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

    public bool IsPresent => Directory.Exists(Manifests);

    public IReadOnlyList<StoreGame> Installed()
    {
        var games = new List<StoreGame>();
        if (!IsPresent)
            return games;
        foreach (var file in Directory.EnumerateFiles(Manifests, "*.item"))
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
        return games;
    }

    public StoreLaunch Launch(string id, string? installFolder) => installFolder is not null
        ? new(Name, $"com.epicgames.launcher://apps/{Uri.EscapeDataString(id)}?action=launch&silent=true", null, installFolder)
        : new(Name, $"com.epicgames.launcher://apps/{Uri.EscapeDataString(id)}?action=install", null, null);
}
