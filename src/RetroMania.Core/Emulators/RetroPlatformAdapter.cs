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

    /// <summary>
    /// The folders of games that came with Amiga Forever and C64 Forever (their Titles\Games folders), from where
    /// each says it keeps its files, else beside the program or in the shared documents.
    /// </summary>
    public static IReadOnlyList<string> GameFolders()
    {
        var found = new List<string>();
        void Add(string? files)
        {
            if (string.IsNullOrWhiteSpace(files))
                return;
            var games = Path.Combine(files, "Titles", "Games");
            if (Directory.Exists(games) && !found.Contains(games, StringComparer.OrdinalIgnoreCase))
                found.Add(games);
        }

        var products = new[] { ("Amiga Forever", "AmigaFiles", "Amiga Files", FindAmigaForever()), ("C64 Forever", "CBMFiles", "CBM Files", FindC64Forever()) };
        foreach (var (product, value, folder, exe) in products)
        {
            if (exe is null)
                continue;
            if (OperatingSystem.IsWindows())
            {
                foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
                {
                    using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                    using var key = machine.OpenSubKey($@"Software\Cloanto\{product}");
                    foreach (var version in key?.GetSubKeyNames() ?? [])
                    {
                        using var sub = key!.OpenSubKey(version);
                        Add(sub?.GetValue(value) as string);
                    }
                }
            }
            Add(Path.Combine(Path.GetDirectoryName(exe)!, folder));
            Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), folder));
        }
        return found;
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
