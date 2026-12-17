using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using RetroMania.Core.Library;

namespace RetroMania.App.Services;

/// <summary>
/// Keeps the Desktop and Start menu shortcuts working across updates. Before an update the shortcuts
/// that exist are noted; at the next start any of those that went missing is put back, and a shortcut
/// pointing at a file that no longer exists is pointed at the current one. A shortcut the user deleted
/// while no update ran is left deleted.
/// </summary>
public static class Shortcuts
{
    private const string LinkName = "Retro Mania.lnk";
    private const string LauncherName = "Retro Mania.exe";

    private static string Desktop => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), LinkName);
    private static string StartMenu => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), LinkName);

    private static string MarkerFile => Path.Combine(AppPaths.Load().DataFolder, "shortcuts-before-update.json");

    /// <summary>The install folder (the parent of <c>current</c>) when running an installed copy, else null.</summary>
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

    /// <summary>What a shortcut should open: the launcher in the install folder, which never moves between versions.</summary>
    private static string? Target(string root)
    {
        var launcher = Path.Combine(root, LauncherName);
        if (File.Exists(launcher))
            return launcher;
        var exe = Path.Combine(root, "current", "RetroMania.exe");
        return File.Exists(exe) ? exe : null;
    }

    /// <summary>Called by Velopack just before an update is applied: remember which shortcuts exist.</summary>
    public static void RememberBeforeUpdate()
    {
        try
        {
            var present = new[] { Desktop, StartMenu }.Where(File.Exists).ToList();
            File.WriteAllText(MarkerFile, JsonSerializer.Serialize(present));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Called at start-up of an installed copy: put back and repair shortcuts.</summary>
    public static void Repair()
    {
        if (InstallRoot is not { } root || Target(root) is not { } target)
            return;
        try
        {
            var wanted = new List<string>();
            if (File.Exists(MarkerFile))
            {
                wanted.AddRange(JsonSerializer.Deserialize<List<string>>(File.ReadAllText(MarkerFile)) ?? []);
                File.Delete(MarkerFile);
            }
            foreach (var link in new[] { Desktop, StartMenu })
            {
                if (File.Exists(link))
                {
                    if (TargetOf(link) is { } existing && !File.Exists(existing))
                        Write(link, target, root);
                }
                else if (wanted.Contains(link, StringComparer.OrdinalIgnoreCase))
                {
                    Write(link, target, root);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or COMException)
        {
            // A shortcut we can't fix is not worth stopping the app for.
        }
    }

    private static string? TargetOf(string link)
    {
        dynamic? shell = Shell();
        if (shell is null)
            return null;
        try
        {
            return (string?)shell.CreateShortcut(link).TargetPath;
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    private static void Write(string link, string target, string root)
    {
        dynamic? shell = Shell();
        if (shell is null)
            return;
        try
        {
            var shortcut = shell.CreateShortcut(link);
            shortcut.TargetPath = target;
            shortcut.WorkingDirectory = root;
            shortcut.IconLocation = Path.Combine(root, "current", "RetroMania.exe") + ",0";
            shortcut.Description = "Retro Mania";
            shortcut.Save();
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    private static object? Shell() =>
        OperatingSystem.IsWindows() && Type.GetTypeFromProgID("WScript.Shell") is { } type ? Activator.CreateInstance(type) : null;
}
