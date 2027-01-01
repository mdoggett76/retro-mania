using System;
using Avalonia;
using Velopack;

namespace RetroMania.App;

sealed class Program
{
    // Don't use any Avalonia, third-party APIs or any SynchronizationContext-reliant
    // code before AppMain is called: things aren't initialized yet.
    [STAThread]
    public static void Main(string[] args)
    {
        // Velopack must run first: it handles install, update and uninstall hooks and exits early when needed.
        var velopack = VelopackApp.Build();
        if (OperatingSystem.IsWindows())
        {
            velopack.OnBeforeUpdateFastCallback(_ => Services.Shortcuts.RememberBeforeUpdate());
            velopack.OnBeforeUninstallFastCallback(_ => Services.UninstallGuard.Run());
        }
        velopack.Run();

        // One copy at a time: a second launch brings the open copy to the front and closes.
        using var instance = Services.SingleInstance.Claim();
        if (instance is null)
            return;
        Instance = instance;
        Services.Shortcuts.Repair();
        ResetReport = Core.Library.LibraryReset.RunIfRequested(Core.Library.AppPaths.Load());
        RestoreReport = Core.Library.LibraryBackup.RunIfRequested(Core.Library.AppPaths.Load());

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>The single-copy lock, so the app can listen for later launches.</summary>
    public static Services.SingleInstance? Instance { get; private set; }

    /// <summary>Set when this start carried out a reset, so the window can say what was kept.</summary>
    public static Core.Library.ResetReport? ResetReport { get; private set; }

    /// <summary>Set when this start restored a backup, so the window can say what is still to copy.</summary>
    public static Core.Library.RestoreReport? RestoreReport { get; private set; }

    /// <summary>This copy's version, such as 1.4.0.</summary>
    public static string Version =>
        (System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(Program).Assembly)?.InformationalVersion ?? "")
        .Split('+')[0];

    /// <summary>Closes this copy and starts a new one. The single-copy lock is let go first so the new one can start.</summary>
    public static void Restart()
    {
        Instance?.Dispose();
        Instance = null;
        if (Environment.ProcessPath is { } exe)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false });
        if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    }

    /// <summary>
    /// Closes this copy and opens the update that has been downloaded. Nothing happens when a window refuses to close,
    /// as the theme editor may: the update waits for the next start.
    /// </summary>
    public static void RestartToUpdate(Mania.Common.Updates.ProgramUpdates updates)
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            return;
        void Apply(object? sender, Avalonia.Controls.ApplicationLifetimes.ControlledApplicationLifetimeExitEventArgs e) => updates.ApplyAfterExit();
        desktop.Exit += Apply;
        if (!desktop.TryShutdown())
            desktop.Exit -= Apply;
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
