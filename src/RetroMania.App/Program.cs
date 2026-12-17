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
            velopack.OnBeforeUninstallFastCallback(_ => Core.Library.AppPaths.KeepLibraryOnUninstall());
        }
        velopack.Run();

        // One copy at a time: a second launch brings the open copy to the front and closes.
        using var instance = Services.SingleInstance.Claim();
        if (instance is null)
            return;
        Instance = instance;
        Services.Shortcuts.Repair();

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>The single-copy lock, so the app can listen for later launches.</summary>
    public static Services.SingleInstance? Instance { get; private set; }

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
