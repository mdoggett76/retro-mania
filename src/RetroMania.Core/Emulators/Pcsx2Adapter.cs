using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RetroMania.Core.Emulators;

public sealed class Pcsx2Options
{
    public required string InstallFolder { get; init; }

    /// <summary>Retro Mania's BIOS folder for PS2 (bios\ps2).</summary>
    public required string BiosFolder { get; init; }

    /// <summary>Retro Mania's save-state folder for PCSX2.</summary>
    public required string SaveStateFolder { get; init; }

    /// <summary>
    /// True when Retro Mania installed this copy. Then it owns PCSX2's settings file and points the
    /// BIOS and save-state folders at its own data folder. A copy the user installed is only launched.
    /// </summary>
    public bool Managed { get; init; }

    public bool AutoSaveAndResume { get; init; }
}

/// <summary>
/// Standalone PCSX2 for PS2: pcsx2-qt.exe -batch -fullscreen -- "game". Batch mode exits PCSX2
/// when the game shuts down.
/// </summary>
public sealed partial class Pcsx2Adapter(Pcsx2Options options)
{
    public const string Name = "PCSX2";
    public const string ExeName = "pcsx2-qt.exe";

    public string InstallFolder => options.InstallFolder;
    public string Executable => Path.Combine(options.InstallFolder, ExeName);
    public bool IsInstalled => File.Exists(Executable);
    public bool Managed => options.Managed;
    public bool AutoSaveAndResume => options.AutoSaveAndResume;

    public static string? Detect() => EmulatorDetection.Find(ExeName, ["PCSX2", "pcsx2-qt", "PCSX2 Nightly"]);

    private bool IsPortable =>
        File.Exists(Path.Combine(options.InstallFolder, "portable.ini")) || File.Exists(Path.Combine(options.InstallFolder, "portable.txt"));

    /// <summary>PCSX2's data folder: beside the exe when portable, otherwise Documents\PCSX2.</summary>
    public string DataFolder => IsPortable
        ? options.InstallFolder
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2");

    public string StatesFolder => options.Managed ? options.SaveStateFolder : Path.Combine(DataFolder, "sstates");

    public string SettingsFile => Path.Combine(DataFolder, "inis", "PCSX2.ini");

    public LaunchPlan Plan(string content, string? stateFile)
    {
        if (!IsInstalled)
            throw new LaunchException($"PCSX2 was not found at {options.InstallFolder}. Set its folder in Settings → Emulators.");
        if (options.Managed)
            WriteManagedSettings();

        var psi = new ProcessStartInfo(Executable) { WorkingDirectory = options.InstallFolder, UseShellExecute = false };
        psi.ArgumentList.Add("-batch");
        psi.ArgumentList.Add("-fullscreen");
        if (stateFile is not null)
        {
            psi.ArgumentList.Add("-statefile");
            psi.ArgumentList.Add(stateFile);
        }
        psi.ArgumentList.Add("--");
        psi.ArgumentList.Add(content);
        return new LaunchPlan(Name, psi, StatesFolder, null);
    }

    /// <summary>
    /// For a copy Retro Mania installed: skip the first-run wizard, use Retro Mania's BIOS and
    /// save-state folders, and save on exit when auto-resume is on. Other settings are left alone.
    /// </summary>
    public void WriteManagedSettings()
    {
        Directory.CreateDirectory(options.BiosFolder);
        Directory.CreateDirectory(options.SaveStateFolder);
        var ini = IniFile.Load(SettingsFile);
        ini.Set("UI", "SetupWizardIncomplete", "false");
        ini.Set("UI", "ConfirmShutdown", "false");
        ini.Set("Folders", "Bios", options.BiosFolder);
        ini.Set("Folders", "Savestates", options.SaveStateFolder);
        ini.Set("EmuCore", "SaveStateOnShutdown", options.AutoSaveAndResume ? "true" : "false");
        ini.Set("InputSources", "SDL", "true");
        ini.Save(SettingsFile);
    }

    [GeneratedRegex(@"BOOT2\s*=\s*cdrom0:\\?\\?([A-Z]{4})_(\d{3})\.(\d{2})", RegexOptions.IgnoreCase)]
    private static partial Regex Boot2Line();

    /// <summary>
    /// The disc serial (for example SLES-50330) from SYSTEM.CNF, which starts PCSX2's save-state names.
    /// Read from plain ISO images only.
    /// </summary>
    public static string? Serial(string path)
    {
        if (!path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))
            return null;
        try
        {
            using var fs = File.OpenRead(path);
            var cnf = Iso9660.ReadRootFile(fs, "SYSTEM.CNF;1", 4096);
            if (cnf is null)
                return null;
            var m = Boot2Line().Match(Encoding.ASCII.GetString(cnf));
            return m.Success ? $"{m.Groups[1].Value.ToUpperInvariant()}-{m.Groups[2].Value}{m.Groups[3].Value}" : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>PCSX2's states for a disc: "SLES-50330 (A1B2C3D4).01.p2s", and ".resume.p2s" for the exit save.</summary>
    public static IReadOnlyList<SaveState> ListStates(string folder, string? serial)
    {
        if (serial is null || !Directory.Exists(folder))
            return [];
        var states = new List<SaveState>();
        foreach (var file in Directory.EnumerateFiles(folder, serial + " (*").Where(f => f.EndsWith(".p2s", StringComparison.OrdinalIgnoreCase)))
        {
            var parts = Path.GetFileNameWithoutExtension(file).Split('.');
            var tag = parts[^1];
            if (tag == "resume")
                states.Add(new SaveState(-1, file, File.GetLastWriteTime(file), null));
            else if (int.TryParse(tag, NumberStyles.None, CultureInfo.InvariantCulture, out var slot))
                states.Add(new SaveState(slot, file, File.GetLastWriteTime(file), null));
        }
        return states.OrderByDescending(s => s.SavedAt).ToList();
    }
}
