using System.Text.Json;

namespace RetroMania.Core.Library;

/// <summary>
/// Where Retro Mania keeps its data. The data folder is configurable; a tiny pointer file in
/// %APPDATA%\RetroMania remembers it. The default sits beside, not inside, the Velopack install
/// folder so that uninstalling the app never deletes the library.
/// </summary>
public sealed class AppPaths
{
    private static readonly string PointerFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RetroMania", "location.json");

    public static string DefaultDataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RetroMania Library");

    public AppPaths(string dataFolder)
    {
        DataFolder = Path.GetFullPath(dataFolder);
        Directory.CreateDirectory(DataFolder);
    }

    public string DataFolder { get; }
    public string Database => Path.Combine(DataFolder, "library.db");
    public string ManagedRoms => Path.Combine(DataFolder, "roms");
    public string Media => Path.Combine(DataFolder, "media");
    public string Thumbs => Path.Combine(DataFolder, "thumbs");
    public string Bios => Path.Combine(DataFolder, "bios");
    public string Playlists => Path.Combine(DataFolder, "playlists");
    public string SaveStates => Path.Combine(DataFolder, "states");
    public string Logs => Path.Combine(DataFolder, "logs");
    public string Temp => Path.Combine(DataFolder, "temp");
    public string Emulators => Path.Combine(DataFolder, "emulators");
    public string Downloads => Path.Combine(DataFolder, "downloads");

    public static AppPaths Load()
    {
        try
        {
            if (File.Exists(PointerFile) &&
                JsonSerializer.Deserialize<Pointer>(File.ReadAllText(PointerFile)) is { DataFolder: { Length: > 0 } folder })
                return new AppPaths(folder);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Fall back to the default below.
        }
        return new AppPaths(DefaultDataFolder);
    }

    public static void SaveLocation(string dataFolder)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PointerFile)!);
        File.WriteAllText(PointerFile, JsonSerializer.Serialize(new Pointer(dataFolder)));
    }

    private sealed record Pointer(string DataFolder);
}
