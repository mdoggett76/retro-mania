using System.Diagnostics;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Emulators;

/// <summary>
/// One emulator that runs on its own, outside RetroArch, and needs no more from Retro Mania than
/// "start this game full screen": where to get it, how to recognise it, and its command line.
/// </summary>
/// <param name="Folder">Its folder name inside Retro Mania's emulators folder.</param>
/// <param name="DetectNames">Folder names to look for when finding a copy the user installed.</param>
/// <param name="Repository">The GitHub repository whose latest release holds the Windows build.</param>
/// <param name="Setup">What the user must do inside the emulator before games run; null when nothing.</param>
/// <param name="PortableMarker">A file or folder (ends with a slash) that keeps its settings beside it.</param>
public sealed record StandaloneSpec(
    EmulatorKind Kind, string Name, string Folder, string ExeName, IReadOnlyList<string> DetectNames,
    string Repository, string Website, string? Setup, string? PortableMarker)
{
    /// <summary>Picks this emulator's Windows download out of a release's file names.</summary>
    public string? PickAsset(IEnumerable<string> names) => names.FirstOrDefault(n => Kind switch
    {
        EmulatorKind.Rpcs3 => n.EndsWith("_win64_msvc.7z", StringComparison.OrdinalIgnoreCase),
        EmulatorKind.Xemu => n.EndsWith("-windows-x86_64.zip", StringComparison.OrdinalIgnoreCase) && !n.Contains("-dbg-", StringComparison.OrdinalIgnoreCase),
        EmulatorKind.Xenia => n.StartsWith("xenia_canary_windows", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase),
        EmulatorKind.Cemu => n.EndsWith("-windows-x64.zip", StringComparison.OrdinalIgnoreCase),
        EmulatorKind.Azahar => n.Contains("windows-msvc", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase),
        EmulatorKind.Vita3K => n.Equals("windows-latest.zip", StringComparison.OrdinalIgnoreCase),
        _ => false,
    });

    /// <summary>The arguments that start <paramref name="content"/> full screen.</summary>
    public IReadOnlyList<string> Arguments(string content) => Kind switch
    {
        // --no-gui shows only the game window, and RPCS3 closes when that window does.
        EmulatorKind.Rpcs3 => ["--no-gui", "--fullscreen", content],
        EmulatorKind.Xemu => ["-full-screen", "-dvd_path", content],
        EmulatorKind.Xenia => [content, "--fullscreen=true"],
        EmulatorKind.Cemu => ["-f", "-g", content],
        EmulatorKind.Azahar => ["-f", content],
        // The plain window that closes with the game; given a game's archive, Vita3K installs it and starts it.
        EmulatorKind.Vita3K => ["--frontend", "sdl", "--fullscreen", content],
        _ => [content],
    };
}

public static class StandaloneEmulators
{
    public static readonly IReadOnlyList<StandaloneSpec> All =
    [
        new(EmulatorKind.Rpcs3, "RPCS3", "RPCS3", "rpcs3.exe", ["RPCS3", "rpcs3"], "RPCS3/rpcs3-binaries-win", "https://rpcs3.net/download",
            "Before the first game, RPCS3 needs the PlayStation 3 system software: download PS3UPDAT.PUP from playstation.com, press Open, then choose File, Install Firmware.", null),
        new(EmulatorKind.Xemu, "xemu", "xemu", "xemu.exe", ["xemu"], "xemu-project/xemu", "https://xemu.app/#download",
            "Before the first game, xemu needs three files from an Xbox (the MCPX boot ROM, a BIOS and a hard disk image): press Open, then set them under Machine, System.", "xemu.toml"),
        new(EmulatorKind.Xenia, "Xenia Canary", "Xenia", "xenia_canary.exe", ["Xenia", "Xenia Canary", "xenia_canary"], "xenia-canary/xenia-canary-releases", "https://xenia.jp/download/",
            null, "portable.txt"),
        new(EmulatorKind.Cemu, "Cemu", "Cemu", "Cemu.exe", ["Cemu"], "cemu-project/Cemu", "https://cemu.info/#download",
            "Disc dumps (.wud and .wux) need your console's keys in Cemu's keys.txt; .wua files and unpacked games don't.", "portable/"),
        new(EmulatorKind.Azahar, "Azahar", "Azahar", "azahar.exe", ["Azahar"], "azahar-emu/azahar", "https://azahar-emu.org/pages/download/",
            "Azahar runs decrypted game dumps only.", "user/"),
        new(EmulatorKind.Vita3K, "Vita3K", "Vita3K", "Vita3K.exe", ["Vita3K"], "Vita3K/Vita3K", "https://vita3k.org/",
            "A game is installed into Vita3K the first time it is played, which takes about as much disk space again.", "portable/"),
    ];

    public static StandaloneSpec? For(EmulatorKind kind) => All.FirstOrDefault(s => s.Kind == kind);

    public static bool Is(EmulatorKind kind) => For(kind) is not null;
}

/// <summary>A standalone emulator at a folder on this PC.</summary>
public sealed class StandaloneAdapter(StandaloneSpec spec, string installFolder)
{
    public StandaloneSpec Spec => spec;
    public string Name => spec.Name;
    public string InstallFolder => installFolder;
    public string Executable => Path.Combine(installFolder, spec.ExeName);
    public bool IsInstalled => File.Exists(Executable);

    public static string? Detect(StandaloneSpec spec) => EmulatorDetection.Find(spec.ExeName, spec.DetectNames);

    public LaunchPlan Plan(string content)
    {
        if (!IsInstalled)
            throw new LaunchException($"{spec.Name} was not found at {installFolder}. Set its folder in Settings → Emulators.");
        return Plan(spec.Arguments(content));
    }

    /// <summary>A launch with arguments worked out elsewhere.</summary>
    public LaunchPlan Plan(IEnumerable<string> arguments)
    {
        if (!IsInstalled)
            throw new LaunchException($"{spec.Name} was not found at {installFolder}. Set its folder in Settings → Emulators.");
        var psi = Run(arguments);
        return new LaunchPlan(spec.Name, psi, null, null);
    }

    /// <summary>The emulator with these arguments, for a job it does and then closes (installing firmware, removing a game).</summary>
    public ProcessStartInfo Run(IEnumerable<string> arguments)
    {
        var psi = new ProcessStartInfo(Executable) { WorkingDirectory = installFolder, UseShellExecute = false };
        foreach (var a in arguments)
            psi.ArgumentList.Add(a);
        return psi;
    }

    /// <summary>The emulator's own window with no game, for its first-time set-up.</summary>
    public ProcessStartInfo Open() => new(Executable) { WorkingDirectory = installFolder, UseShellExecute = false };
}
