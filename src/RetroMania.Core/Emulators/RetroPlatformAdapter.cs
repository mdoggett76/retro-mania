using System.Diagnostics;
using Microsoft.Win32;

namespace RetroMania.Core.Emulators;

/// <summary>
/// Launches Cloanto RP9 packages in Amiga Forever or C64 Forever. Passing the package to
/// AmigaForever.exe / C64Forever.exe starts the RetroPlatform player, and that process stays
/// running until the emulator window closes (confirmed on Amiga Forever 11.3), so waiting on it
/// gives play time and tells us when to come back.
/// </summary>
public static class RetroPlatformAdapter
{
    public static string? FindAmigaForever() => Find("Amiga Forever", "AmigaForever.exe");

    public static string? FindC64Forever() => Find("C64 Forever", "C64Forever.exe");

    private static string? Find(string product, string exe)
    {
        if (OperatingSystem.IsWindows())
        {
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                foreach (var key in new[] { @"Software\Microsoft\Windows\CurrentVersion\Uninstall", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    using var root = hive.OpenSubKey(key);
                    if (root is null)
                        continue;
                    foreach (var name in root.GetSubKeyNames())
                    {
                        using var app = root.OpenSubKey(name);
                        if ((app?.GetValue("DisplayName") as string)?.StartsWith(product, StringComparison.OrdinalIgnoreCase) == true &&
                            app?.GetValue("InstallLocation") is string loc && File.Exists(Path.Combine(loc, exe)))
                            return Path.Combine(loc, exe);
                    }
                }
            }
        }

        foreach (var baseDir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
        {
            var p = Path.Combine(baseDir, "Cloanto", product, exe);
            if (File.Exists(p))
                return p;
        }
        return null;
    }

    public static LaunchPlan Plan(string platformId, string rp9Path)
    {
        var (exe, product) = platformId == "c64"
            ? (FindC64Forever(), "C64 Forever")
            : (FindAmigaForever(), "Amiga Forever");
        if (exe is null)
            throw new LaunchException($"{product} is not installed. Retro Mania needs it to play RP9 packages.");

        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        psi.ArgumentList.Add(rp9Path);
        return new LaunchPlan(product, psi, null, null);
    }
}
