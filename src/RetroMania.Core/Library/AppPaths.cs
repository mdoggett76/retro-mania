using System.Text.Json;

namespace RetroMania.Core.Library;

/// <summary>
/// Where Retro Mania keeps its data, in this order: a folder named in the pointer file
/// %APPDATA%\RetroMania\location.json; a <c>Library</c> folder inside the install folder (so the app
/// and everything it keeps live in one place); otherwise %LOCALAPPDATA%\RetroMania Library.
/// An in-folder library is moved out before an uninstall (see <see cref="KeepLibraryOnUninstall"/>).
/// </summary>
public sealed class AppPaths
{
    // RETROMANIA_LOCATION_FILE names another pointer file, so a test copy can be moved about without
    // touching the installed copy's.
    private static readonly string PointerFile = Environment.GetEnvironmentVariable("RETROMANIA_LOCATION_FILE") is { Length: > 0 } named
        ? named
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RetroMania", "location.json");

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

    /// <summary>The name of the data folder when it lives inside the install folder.</summary>
    public const string InFolderName = "Library";

    /// <summary>The Velopack install folder (the parent of <c>current</c>) when running an installed copy.</summary>
    public static string? InstallRoot
    {
        get
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
            return current.Name.Equals("current", StringComparison.OrdinalIgnoreCase) && current.Parent is { } root &&
                   File.Exists(Path.Combine(root.FullName, "Update.exe"))
                ? root.FullName
                : null;
        }
    }

    /// <summary>
    /// Velopack deletes the whole install folder on uninstall. Before it does, a library kept inside
    /// it is moved beside it (a rename on the same drive, so it is instant) as "Retro Mania Library".
    /// </summary>
    public static void KeepLibraryOnUninstall()
    {
        if (InstallRoot is not { } root || Directory.GetParent(root) is not { } parent)
            return;
        var library = Path.Combine(root, InFolderName);
        if (!Directory.Exists(library))
            return;
        var target = Path.Combine(parent.FullName, "Retro Mania Library");
        for (var n = 2; Directory.Exists(target); n++)
            target = Path.Combine(parent.FullName, $"Retro Mania Library ({n})");
        Directory.Move(library, target);
    }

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
        if (InstallRoot is { } root && Directory.Exists(Path.Combine(root, InFolderName)))
            return new AppPaths(Path.Combine(root, InFolderName));
        return new AppPaths(DefaultDataFolder);
    }

    public static void SaveLocation(string dataFolder)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PointerFile)!);
        File.WriteAllText(PointerFile, JsonSerializer.Serialize(new Pointer(dataFolder)));
    }

    private sealed record Pointer(string DataFolder);
}
