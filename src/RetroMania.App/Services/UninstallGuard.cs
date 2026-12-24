using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using RetroMania.Core.Library;

namespace RetroMania.App.Services;

/// <summary>
/// Runs when Windows uninstalls Retro Mania. The uninstaller deletes everything in the install folder, so the
/// library and any other folder kept there are moved out first. If one cannot be moved, the uninstaller is
/// stopped before it deletes anything, and a message says what to close.
/// </summary>
public static class UninstallGuard
{
    public static void Run()
    {
        AppPaths.KeepResult result;
        try
        {
            result = AppPaths.KeepUserFilesOnUninstall();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            result = new AppPaths.KeepResult(false, null, "the install folder");
        }
        if (result.Ok || AppPaths.InstallRoot is not { } root)
            return;

        StopUninstaller(root);
        if (OperatingSystem.IsWindows())
        {
            MessageBoxW(IntPtr.Zero,
                $"Retro Mania was not uninstalled, and nothing has been deleted.\n\n\"{result.Blocked}\" in {root} is in use, so it could not be moved to safety first. " +
                "Close any window or program that has it open, then uninstall again.",
                "Retro Mania", 0x30 | 0x10000);
        }
    }

    /// <summary>Stops the copy of Update.exe that belongs to this install: it is the one about to delete the folder.</summary>
    private static void StopUninstaller(string root)
    {
        var updater = Path.Combine(root, "Update.exe");
        foreach (var process in Process.GetProcessesByName("Update"))
        {
            try
            {
                if (string.Equals(process.MainModule?.FileName, updater, StringComparison.OrdinalIgnoreCase))
                    process.Kill();
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
                // Not ours to read or already gone.
            }
            finally
            {
                process.Dispose();
            }
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
