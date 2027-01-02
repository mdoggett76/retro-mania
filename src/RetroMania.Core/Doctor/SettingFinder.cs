using System.Diagnostics;
using System.Globalization;
using Mania.Common.Ai.Skills;
using RetroMania.Core.Emulators;
using RetroMania.Core.Mame;

namespace RetroMania.Core.Doctor;

/// <summary>A setting an emulator on this PC has.</summary>
public sealed record EmulatorSetting(string Key, string Now, string File = "", string Section = "", string Meaning = "");

/// <summary>
/// The settings an emulator really has, for a user who wants the assistant to be able to change another one. They come from
/// the emulator's own settings files, or from MAME itself, never from what someone types.
/// </summary>
public static class SettingFinder
{
    // ------------------------------------------------------------------ RetroArch
    public static IReadOnlyList<EmulatorSetting> InRetroArch(RetroArchAdapter ra) =>
        [.. CoreOptionsFile.Load(ra.ConfigFile).Lines.DistinctBy(l => l.Key).Select(l => new EmulatorSetting(l.Key, l.Value))];

    // ------------------------------------------------------------------ an emulator that runs on its own
    public static IReadOnlyList<EmulatorSetting> In(EmulatorOptions options, string installFolder) =>
    [
        .. options.Files.SelectMany(file => ConfigText.All(EmulatorSettings.ReadText(options.Locate(installFolder, file)), options.Format)
            .Select(s => new EmulatorSetting(s.Name, s.Value, file, s.Section))),
    ];

    /// <summary>What is wrong with a setting that was found in one of these ways; null when the emulator has it and its value now fits.</summary>
    public static string? Problem(SkillSetting setting, IReadOnlyList<EmulatorSetting> has, string emulator)
    {
        if (has.FirstOrDefault(s => s.Key == setting.Key && s.File == setting.File && s.Section == setting.Section) is not { } found)
            return $"{emulator} has no setting called {setting.Key} now.";
        return setting.Spelt(found.Now) is null ? $"It is {found.Now} now, and that isn't one of the values you gave. Look again at what it can be." : null;
    }

    // ------------------------------------------------------------------ MAME
    /// <summary>MAME's options with what each does, as MAME tells it.</summary>
    public static IReadOnlyList<EmulatorSetting> InMame(MameAdapter mame)
    {
        var meanings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in Ask(mame, ["-showusage"]).Split('\n'))
        {
            var cut = line.IndexOf(' ', StringComparison.Ordinal);
            if (line.StartsWith('-') && cut > 1)
                meanings[line[1..cut]] = line[cut..].Trim();
        }
        return [.. Options(Ask(mame, ["-showconfig"])).Select(o => new EmulatorSetting(o.Key, o.Value, Meaning: meanings.GetValueOrDefault(o.Key, "")))];
    }

    /// <summary>
    /// Whether MAME takes a setting as it would be given to it. MAME won't start at all with an option it doesn't know, and keeps
    /// its own value without a word when one is out of range, so each is tried and MAME is asked what it made of it.
    /// </summary>
    public static string? MameProblem(MameAdapter mame, SkillSetting setting)
    {
        var inv = CultureInfo.InvariantCulture;
        var values = setting.Choices.Count > 0 ? setting.Choices : [setting.Least.ToString(inv), setting.Most.ToString(inv)];
        foreach (var value in values)
        {
            var now = Options(Ask(mame, [.. setting.Args(value), "-showconfig"])).GetValueOrDefault(setting.Key);
            if (now == value || (decimal.TryParse(now, NumberStyles.Number, inv, out var a) && decimal.TryParse(value, NumberStyles.Number, inv, out var b) && a == b))
                continue;
            return setting.IsOnOff() ? $"MAME doesn't take {setting.Key} as on or off. Choose “A number” instead."
                : now is null ? $"MAME has no option called {setting.Key} now." : $"MAME doesn't take {value} for {setting.Key}.";
        }
        return null;
    }

    private static Dictionary<string, string> Options(string config)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in config.Split('\n').Select(l => l.TrimEnd()))
        {
            var cut = line.IndexOf(' ', StringComparison.Ordinal);
            if (cut > 0 && line[0] != '#')
                options[line[..cut]] = line[cut..].Trim().Trim('"');
        }
        return options;
    }

    private static string Ask(MameAdapter mame, IReadOnlyList<string> args)
    {
        var start = new ProcessStartInfo(mame.Executable) { WorkingDirectory = mame.InstallFolder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        try
        {
            using var p = Process.Start(start) ?? throw new IOException("MAME did not start.");
            p.ErrorDataReceived += (_, _) => { };
            p.BeginErrorReadLine();
            var text = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(20_000))
            {
                p.Kill(entireProcessTree: true);
                throw new IOException("MAME took too long to answer.");
            }
            return text.GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new IOException("MAME did not start.", e);
        }
    }
}
