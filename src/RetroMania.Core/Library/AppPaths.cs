using System.Text.Json;

namespace RetroMania.Core.Library;

/// <summary>
/// Where Retro Mania keeps its data, in this order: a folder named in the pointer file
/// %APPDATA%\RetroMania\location.json; a <c>Library</c> folder inside the install folder (so the app
/// and everything it keeps live in one place); otherwise %LOCALAPPDATA%\RetroMania Library.
/// Whatever is kept inside the install folder is moved out before an uninstall (see <see cref="KeepUserFilesOnUninstall()"/>).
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

    /// <summary>What <see cref="KeepUserFilesOnUninstall(string, TimeSpan)"/> did: where the files went, or what could not be moved.</summary>
    public sealed record KeepResult(bool Ok, string? KeptIn, string? Blocked);

    private static readonly string[] InstallFolders = ["current", "packages"];
    private static readonly string[] InstallFiles = [".portable", "sq.version"];

    private static bool IsInstallFile(string name) =>
        InstallFiles.Contains(name, StringComparer.OrdinalIgnoreCase) ||
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".log", StringComparison.OrdinalIgnoreCase);

    /// <summary>The uninstall hook of an installed copy: see <see cref="KeepUserFilesOnUninstall(string, TimeSpan)"/>.</summary>
    public static KeepResult KeepUserFilesOnUninstall() =>
        InstallRoot is { } root ? KeepUserFilesOnUninstall(root, TimeSpan.FromSeconds(20)) : new KeepResult(true, null, null);

    /// <summary>
    /// Velopack deletes everything in the install folder on uninstall. Before it does, whatever in there is not
    /// part of the program (the library, and any folder the user put there) is moved to a folder beside it,
    /// "&lt;install folder&gt; kept files": a rename on the same drive, so it is instant. A folder in use is tried
    /// again until the time is up; if one still cannot be moved, everything is put back and the result names it,
    /// so the caller can stop the uninstall rather than lose the files. The pointer file follows a moved library.
    /// </summary>
    public static KeepResult KeepUserFilesOnUninstall(string root, TimeSpan retryFor)
    {
        root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        if (Directory.GetParent(root) is not { } parent || !Directory.Exists(root))
            return new KeepResult(true, null, null);
        var items = Directory.GetDirectories(root).Where(d => !InstallFolders.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
            .Concat(Directory.GetFiles(root).Where(f => !IsInstallFile(Path.GetFileName(f)))).ToList();
        if (items.Count == 0)
            return new KeepResult(true, null, null);

        var kept = Path.Combine(parent.FullName, Path.GetFileName(root) + " kept files");
        for (var n = 2; Directory.Exists(kept); n++)
            kept = Path.Combine(parent.FullName, $"{Path.GetFileName(root)} kept files ({n})");
        Directory.CreateDirectory(kept);

        var deadline = DateTime.UtcNow + retryFor;
        var moved = new List<(string From, string To)>();
        foreach (var item in items)
        {
            var to = Path.Combine(kept, Path.GetFileName(item));
            while (true)
            {
                try
                {
                    Move(item, to);
                    moved.Add((item, to));
                    break;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    if (DateTime.UtcNow < deadline)
                    {
                        Thread.Sleep(500);
                        continue;
                    }
                    foreach (var (from, at) in moved)
                    {
                        try
                        {
                            Move(at, from);
                        }
                        catch (Exception back) when (back is IOException or UnauthorizedAccessException)
                        {
                            // It stays in the kept folder, which is then left in place below.
                        }
                    }
                    if (!Directory.EnumerateFileSystemEntries(kept).Any())
                        Directory.Delete(kept);
                    return new KeepResult(false, null, Path.GetFileName(item));
                }
            }
        }

        try
        {
            if (PointerFolder() is { } data && Path.GetFullPath(data) is var full &&
                full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                SaveLocation(Path.Combine(kept, full[(root.Length + 1)..]));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The files are safe; the next install asks where the library is.
        }
        return new KeepResult(true, kept, null);
    }

    private static void Move(string from, string to)
    {
        if (Directory.Exists(from))
            Directory.Move(from, to);
        else
            File.Move(from, to);
    }

    private static string? PointerFolder()
    {
        try
        {
            return File.Exists(PointerFile) && JsonSerializer.Deserialize<Pointer>(File.ReadAllText(PointerFile)) is { DataFolder: { Length: > 0 } folder }
                ? folder
                : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static AppPaths Load()
    {
        if (PointerFolder() is { } folder)
        {
            try
            {
                return new AppPaths(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Fall back to the default below.
            }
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
