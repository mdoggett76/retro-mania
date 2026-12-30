using System.Text.RegularExpressions;

namespace RetroMania.Core.Emulators;

/// <summary>
/// What is particular to Vita3K: a Vita game cannot run from its archive, so Vita3K unpacks it into its
/// own memory-card folder the first time, and after that the game is started by its id.
/// </summary>
public static partial class Vita3K
{
    /// <summary>Where to read about, and download, the PS Vita system software Vita3K asks for.</summary>
    public const string FirmwareHelp = "https://vita3k.org/quickstart";

    /// <summary>
    /// Vita3K's emulated memory card. A "portable" folder beside the program keeps it there; otherwise it is
    /// where Vita3K's own settings say, or in the Windows user's app data.
    /// </summary>
    public static string FsFolder(string installFolder)
    {
        var portable = Path.Combine(installFolder, "portable");
        if (Directory.Exists(portable))
            return Path.Combine(portable, "fs");
        try
        {
            var config = Path.Combine(installFolder, "config.yml");
            if (File.Exists(config) && PrefPath().Match(File.ReadAllText(config)) is { Success: true } m && m.Groups[1].Value.Trim().Trim('"', '\'') is { Length: > 0 } set)
                return set;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vita3K", "Vita3K");
    }

    public static string GameFolder(string installFolder, string titleId) => Path.Combine(FsFolder(installFolder), "ux0", "app", titleId);

    /// <summary>True once Vita3K has unpacked the game.</summary>
    public static bool HasGame(string installFolder, string? titleId) =>
        !string.IsNullOrWhiteSpace(titleId) && File.Exists(Path.Combine(GameFolder(installFolder, titleId), "eboot.bin"));

    /// <summary>
    /// Starts a game full screen in a plain window that closes with it: by its id when Vita3K already holds
    /// it, and from its archive when not, which makes Vita3K install it and then start it.
    /// </summary>
    public static IReadOnlyList<string> Arguments(string installFolder, string? titleId, string package) =>
        HasGame(installFolder, titleId) ? ["--frontend", "sdl", "--fullscreen", "-r", titleId!] : ["--frontend", "sdl", "--fullscreen", package];

    /// <summary>Installs one system software file (.PUP); Vita3K does it and closes.</summary>
    public static IReadOnlyList<string> FirmwareArguments(string pup) => ["--firmware", pup];

    /// <summary>Takes an installed game out again; saved games are kept.</summary>
    public static IReadOnlyList<string> RemoveArguments(string titleId) => ["--deleted-id", titleId];

    /// <summary>True when the PS Vita system software has been installed into Vita3K.</summary>
    public static bool HasFirmware(string installFolder) => Directory.Exists(Path.Combine(FsFolder(installFolder), "vs0", "vsh"));

    /// <summary>True when the system font package has been installed into Vita3K.</summary>
    public static bool HasFonts(string installFolder) => Directory.Exists(Path.Combine(FsFolder(installFolder), "sa0", "data", "font"));

    /// <summary>The size on disk of a game Vita3K has unpacked, in bytes.</summary>
    public static long InstalledSize(string installFolder, string titleId)
    {
        try
        {
            var folder = new DirectoryInfo(GameFolder(installFolder, titleId));
            return folder.Exists ? folder.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>Runs Vita3K for a job it does without a window and then closes; true when it ended cleanly.</summary>
    public static async Task<bool> RunAsync(System.Diagnostics.ProcessStartInfo start, CancellationToken ct = default)
    {
        start.CreateNoWindow = true;
        using var process = System.Diagnostics.Process.Start(start);
        if (process is null)
            return false;
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
            throw;
        }
        return process.ExitCode == 0;
    }

    /// <summary>"Vita3K Build: 4830" in the notes of Vita3K's rolling release.</summary>
    public static string? BuildOf(string? releaseNotes) =>
        releaseNotes is not null && Build().Match(releaseNotes) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"^pref-path:\s*(.+)$", RegexOptions.Multiline)]
    private static partial Regex PrefPath();

    [GeneratedRegex(@"Vita3K Build:\s*(\d+)")]
    private static partial Regex Build();
}
