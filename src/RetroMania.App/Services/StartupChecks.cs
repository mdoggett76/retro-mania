using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using RetroMania.Core.Emulators;
using RetroMania.Core.Library;
using RetroMania.Core.Platforms;

namespace RetroMania.App.Services;

public enum CheckLevel { Ok, Fixed, Warning }

public sealed record CheckItem(CheckLevel Level, string Area, string Message);

/// <summary>
/// Start-up checks on the installed components the library needs: Retro Mania's own updater, the
/// emulators and RetroArch cores for each platform that has games, required BIOS files, the game
/// folders' drives and free space for the library. Only things that matter for this library are
/// flagged, so a platform with no games never raises a warning.
/// </summary>
public static class StartupChecks
{
    private const string LastResultsSetting = "startup.lastChecks";

    public static List<CheckItem> Components(AppServices services, Action<string> status)
    {
        var items = new List<CheckItem>();

        status("Checking Retro Mania's own files…");
        if (services.Updates is { IsInstalled: true } && AppPaths.InstallRoot is { } root && !File.Exists(Path.Combine(root, "Update.exe")))
            items.Add(new(CheckLevel.Warning, "Retro Mania", $"The updater is missing from {root}. Install Retro Mania again to get updates."));
        else if (services.Updates is { IsInstalled: true })
            items.Add(new(CheckLevel.Ok, "Retro Mania", "Program files and updater present"));
        else
            items.Add(new(CheckLevel.Ok, "Retro Mania", "Running a development copy, which doesn't update itself"));

        var platforms = services.Db.GetPlatformCounts()
            .Where(c => c.Games > 0)
            .Select(c => (Info: PlatformCatalog.Find(c.PlatformId), c.Games))
            .Where(c => c.Info is not null)
            .Select(c => (Info: c.Info!, c.Games))
            .ToList();

        status("Checking emulators and cores…");
        var ra = services.RetroArch;
        var emulatorProblems = 0;
        foreach (var (p, games) in platforms)
        {
            if (EmulatorProblem(services, ra, p) is { } problem)
            {
                emulatorProblems++;
                items.Add(new(CheckLevel.Warning, "Emulators", $"{p.Name} ({games:N0} games): {problem}"));
            }
        }
        if (emulatorProblems == 0)
            items.Add(new(CheckLevel.Ok, "Emulators", $"Every platform in the library ({platforms.Count}) has an emulator ready"));

        status("Checking BIOS files…");
        var biosProblems = 0;
        foreach (var (p, games) in platforms)
        {
            IReadOnlyList<string> missing;
            try { missing = services.Bios.MissingBlocking(p.Id).Select(m => m.Group.Label).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var m in missing)
            {
                biosProblems++;
                items.Add(new(CheckLevel.Warning, "BIOS", $"{p.Name} ({games:N0} games) needs {m}. Add it in Settings > BIOS."));
            }
        }
        if (biosProblems == 0)
            items.Add(new(CheckLevel.Ok, "BIOS", "Every required BIOS file is present"));

        status("Checking game folders…");
        var roots = services.Db.GetRoots();
        services.Roots.Refresh();
        var offline = roots.Where(r => !services.Roots.IsAvailable(r.Id)).ToList();
        foreach (var r in offline)
            items.Add(new(CheckLevel.Warning, "Game folders",
                $"{Path.Combine(r.LastDriveRoot, r.PathOnVolume)} can't be found{(r.VolumeLabel is { } l ? $" (drive \"{l}\")" : "")}. Connect the drive to play its games."));
        if (offline.Count == 0)
            items.Add(new(CheckLevel.Ok, "Game folders", $"All {roots.Count} game folders are available"));

        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(services.Paths.DataFolder)!);
            const long low = 2L << 30;
            items.Add(drive.AvailableFreeSpace < low
                ? new(CheckLevel.Warning, "Disk space", $"Only {LibraryBackup.Size(drive.AvailableFreeSpace)} free on {drive.Name}, where the library is kept.")
                : new(CheckLevel.Ok, "Disk space", $"{LibraryBackup.Size(drive.AvailableFreeSpace)} free on {drive.Name}"));
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
        }
        return items;
    }

    private static string? EmulatorProblem(AppServices services, RetroArchAdapter? ra, PlatformInfo p)
    {
        bool HasCore() => ra is { IsInstalled: true } && ra.ChooseCore(p) is not null;
        string NoCore() => ra is not { IsInstalled: true }
            ? "RetroArch isn't installed. Install it in Settings > Emulators."
            : $"no RetroArch core for it ({string.Join(", ", p.Cores)}). Install one in Settings > Emulators.";
        return p.Emulator switch
        {
            EmulatorKind.RetroArch => p.Cores.Count == 0 || HasCore() ? null : NoCore(),
            EmulatorKind.Dolphin => services.Dolphin is { IsInstalled: true } || HasCore() ? null : "Dolphin isn't installed. Install it in Settings > Emulators.",
            EmulatorKind.Pcsx2 => services.Pcsx2 is { IsInstalled: true } || HasCore() ? null : "PCSX2 isn't installed. Install it in Settings > Emulators.",
            EmulatorKind.Mame => services.Mame is { IsInstalled: true } ? null : "MAME isn't installed. Install it in Settings > Emulators.",
            var k when StandaloneEmulators.For(k) is { } spec => services.Standalone(k) is { IsInstalled: true } ? null : $"{spec.Name} isn't installed. Install it in Settings > Emulators.",
            EmulatorKind.AmigaForever => RetroPlatformAdapter.FindAmigaForever() is not null ? null : "Amiga Forever isn't installed.",
            EmulatorKind.C64Forever => RetroPlatformAdapter.FindC64Forever() is not null ? null : "C64 Forever isn't installed.",
            _ => null,
        };
    }

    public static void Save(AppServices services, IReadOnlyList<CheckItem> items) =>
        services.Db.SetSetting(LastResultsSetting, JsonSerializer.Serialize(new SavedChecks(DateTimeOffset.Now, items.ToList())));

    public static SavedChecks? Load(AppServices services)
    {
        try
        {
            return services.Db.GetSetting(LastResultsSetting) is { } json ? JsonSerializer.Deserialize<SavedChecks>(json) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public sealed record SavedChecks(DateTimeOffset At, List<CheckItem> Items);
