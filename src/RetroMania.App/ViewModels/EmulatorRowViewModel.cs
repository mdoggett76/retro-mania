using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Emulators;
using RetroMania.Core.Mame;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

/// <summary>One emulator on the Emulators page: where it is, what it runs, and install or find buttons.</summary>
public sealed partial class EmulatorRowViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private CancellationTokenSource? _cts;

    public EmulatorRowViewModel(AppServices services, EmulatorKind kind)
    {
        _services = services;
        Kind = kind;
        Name = GameLauncher.DisplayName(kind);
        Platforms = string.Join(", ", PlatformCatalog.All
            .Where(p => p.Emulator == kind || (kind == EmulatorKind.RetroArch && p.Cores.Count > 0 && p.Emulator != EmulatorKind.Mame))
            .Select(p => p.Name));
        if (kind == EmulatorKind.RetroArch)
            Platforms = "Most consoles, handhelds and computers, and the fallback for GameCube, Wii and PS2";
        if (kind == EmulatorKind.Mame)
            Platforms = "Arcade games";
        Refresh();
    }

    public EmulatorKind Kind { get; }
    public string Name { get; }
    public string Platforms { get; }
    public bool IsRetroArch => Kind == EmulatorKind.RetroArch;

    /// <summary>Asks the window for a folder. Set by the view.</summary>
    public Func<string, Task<string?>>? PickFolder { get; set; }

    /// <summary>Asks the window for PS Vita system software files (.PUP). Set by the view.</summary>
    public Func<Task<System.Collections.Generic.IReadOnlyList<string>>>? PickFirmware { get; set; }

    [ObservableProperty]
    public partial string Folder { get; set; } = "";

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial bool IsInstalled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstall), nameof(InstallLabel), nameof(ShowInstall))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial double Progress { get; set; }

    public bool CanInstall => !IsBusy;

    public string InstallLabel => IsBusy ? "Cancel" : IsInstalled ? "Update" : "Install";

    /// <summary>Installed by Retro Mania into its own emulators folder, so it can update it.</summary>
    public bool IsManaged => IsInstalled && EmulatorDetection.IsInside(Folder, _services.Paths.Emulators);

    /// <summary>Install when missing; update only a copy Retro Mania installed, never the user's own.</summary>
    public bool ShowInstall => IsBusy || !IsInstalled || IsManaged;

    public bool HasMissingCores { get; private set; }

    public void Refresh()
    {
        string? folder = Kind switch
        {
            EmulatorKind.RetroArch => _services.RetroArch?.InstallFolder,
            EmulatorKind.Dolphin => _services.Dolphin?.InstallFolder,
            EmulatorKind.Pcsx2 => _services.Pcsx2?.InstallFolder,
            EmulatorKind.Mame => _services.Mame?.InstallFolder,
            _ => _services.Standalone(Kind)?.InstallFolder,
        };
        IsInstalled = folder is not null;
        Folder = folder ?? "";
        OnPropertyChanged(nameof(InstallLabel));
        OnPropertyChanged(nameof(IsManaged));
        OnPropertyChanged(nameof(ShowInstall));
        OnPropertyChanged(nameof(CanCheckMame));
        OnPropertyChanged(nameof(CanOpen));
        OnPropertyChanged(nameof(IsVita3K));
        HasMissingCores = Kind == EmulatorKind.RetroArch && _services.RetroArch is { } r &&
            PlatformCatalog.All.Any(p => p.Emulator == EmulatorKind.RetroArch && p.Cores.Count > 0 && r.ChooseCore(p) is null);
        OnPropertyChanged(nameof(HasMissingCores));
        if (IsBusy)
            return;
        Status = folder is null
            ? $"Not found. Install downloads it into {_services.Installer.FolderFor(Kind)}. If you would rather install it yourself, use its download page, then press Find or Browse."
            : Kind switch
            {
                EmulatorKind.RetroArch => CoreSummary(),
                EmulatorKind.Pcsx2 when _services.Pcsx2 is { Managed: true } => "Installed by Retro Mania. Its BIOS and save states live in your library data folder.",
                EmulatorKind.Mame => MameSummary(folder),
                _ when StandaloneEmulators.For(Kind) is { } spec =>
                    (EmulatorDetection.IsInside(folder, _services.Paths.Emulators) ? "Installed by Retro Mania." : "Found on this PC. Retro Mania only launches it and never changes its settings.")
                    + (spec.Setup is null ? "" : " " + spec.Setup) + (Kind == EmulatorKind.Vita3K ? " " + VitaFirmwareSummary(folder) : ""),
                _ => EmulatorDetection.IsInside(folder, _services.Paths.Emulators) ? "Installed by Retro Mania." : "Found on this PC. Retro Mania only launches it and never changes its settings.",
            };
    }

    private string MameSummary(string folder)
    {
        var version = _services.Mame?.Version;
        var own = EmulatorDetection.IsInside(folder, _services.Paths.Emulators)
            ? "Installed by Retro Mania."
            : "Found on this PC. Retro Mania only launches it and never changes its settings.";
        var text = version is null ? own : $"MAME {version}. {own}";
        if (_services.LatestMame is { } latest && MameAdapter.VersionNumber(latest) > MameAdapter.VersionNumber(version))
            text += IsManaged
                ? $" MAME {latest} is out: press Update, then check your arcade sets again."
                : $" MAME {latest} is out. Update it from mamedev.org, then check your arcade sets again from Import Games, Import MAME.";
        return text;
    }

    public bool CanCheckMame => Kind == EmulatorKind.Mame && IsInstalled;

    /// <summary>Vita3K has two extra buttons: where to get the PS Vita system software, and installing it.</summary>
    public bool IsVita3K => Kind == EmulatorKind.Vita3K && IsInstalled;

    private static string VitaFirmwareSummary(string folder)
    {
        var firmware = Vita3K.HasFirmware(folder);
        var fonts = Vita3K.HasFonts(folder);
        return firmware && fonts
            ? "The PS Vita system software and fonts are installed."
            : $"Some games also need the PS Vita system software ({(firmware ? "installed" : "not installed")}) and its font package ({(fonts ? "installed" : "not installed")}): "
              + "Get system software shows where Sony offers them, and Install system software puts the downloaded files in.";
    }

    [RelayCommand]
    private static void VitaFirmwareHelp() =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Vita3K.FirmwareHelp) { UseShellExecute = true })?.Dispose();

    /// <summary>Installs the system software files the user downloaded from Sony, one after another.</summary>
    [RelayCommand]
    private async Task InstallVitaFirmware()
    {
        if (IsBusy || PickFirmware is null || _services.Standalone(Kind) is not { IsInstalled: true } vita)
            return;
        var files = await PickFirmware();
        if (files.Count == 0)
            return;
        IsBusy = true;
        var failed = new System.Collections.Generic.List<string>();
        try
        {
            for (var i = 0; i < files.Count; i++)
            {
                Status = $"Installing {Path.GetFileName(files[i])} into Vita3K ({i + 1} of {files.Count}). This can take a minute…";
                try
                {
                    if (!await Vita3K.RunAsync(vita.Run(Vita3K.FirmwareArguments(files[i]))))
                        failed.Add(Path.GetFileName(files[i]));
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    failed.Add($"{Path.GetFileName(files[i])} ({e.Message})");
                }
            }
        }
        finally
        {
            IsBusy = false;
        }
        Refresh();
        if (failed.Count > 0)
            Status = $"Vita3K could not install {string.Join(", ", failed)}. " + Status;
    }

    /// <summary>An emulator with its own set-up screens (firmware, BIOS, keys) can be opened from here.</summary>
    public bool CanOpen => IsInstalled && StandaloneEmulators.Is(Kind);

    [RelayCommand]
    private void Open()
    {
        if (_services.Standalone(Kind) is not { IsInstalled: true } emulator)
            return;
        try
        {
            System.Diagnostics.Process.Start(emulator.Open())?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Status = $"Couldn't open {Name}: {e.Message}";
        }
    }

    /// <summary>Asks mamedev for its newest release now, rather than waiting for the daily check.</summary>
    [RelayCommand]
    private async Task CheckMame()
    {
        Status = "Checking mamedev for the newest MAME…";
        try
        {
            var latest = await _services.CheckLatestMameAsync(now: true);
            Refresh();
            var version = _services.Mame?.Version;
            if (latest is not null && MameAdapter.VersionNumber(latest) <= MameAdapter.VersionNumber(version))
                Status = "You have the newest MAME. " + Status;
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or System.Text.Json.JsonException or TaskCanceledException or InstallException)
        {
            Status = $"Couldn't reach mamedev to check: {ex.Message}";
        }
    }

    private string CoreSummary()
    {
        if (_services.RetroArch is not { } ra)
            return "";
        var platforms = PlatformCatalog.All.Where(p => p.Emulator == EmulatorKind.RetroArch && p.Cores.Count > 0).ToList();
        var missing = platforms.Where(p => ra.ChooseCore(p) is null).Select(p => p.Name).ToList();
        return missing.Count == 0
            ? $"Cores found for all {platforms.Count} RetroArch platforms."
            : $"Cores found for {platforms.Count - missing.Count} of {platforms.Count} platforms. Missing: {string.Join(", ", missing)}.";
    }

    [RelayCommand]
    private async Task Browse()
    {
        if (PickFolder is null || await PickFolder($"Choose the {Name} folder") is not { } path)
            return;
        var exe = Kind switch
        {
            EmulatorKind.RetroArch => "retroarch.exe",
            EmulatorKind.Dolphin => DolphinAdapter.ExeName,
            EmulatorKind.Mame => MameAdapter.ExeName,
            _ => StandaloneEmulators.For(Kind)?.ExeName ?? Pcsx2Adapter.ExeName,
        };
        if (!File.Exists(Path.Combine(path, exe)))
        {
            Status = $"{exe} isn't in that folder.";
            return;
        }
        _services.SetEmulatorFolder(Kind, path);
        Refresh();
    }

    /// <summary>The emulator's own download page, for installing it by hand.</summary>
    [RelayCommand]
    private void OpenWebsite() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Kind switch
    {
        EmulatorKind.RetroArch => "https://www.retroarch.com/?page=platforms",
        EmulatorKind.Dolphin => "https://dolphin-emu.org/download/",
        EmulatorKind.Mame => "https://www.mamedev.org/release.html",
        _ => StandaloneEmulators.For(Kind)?.Website ?? "https://pcsx2.net/downloads",
    })
    { UseShellExecute = true });

    [RelayCommand]
    private void Find()
    {
        var found = Kind switch
        {
            EmulatorKind.RetroArch => RetroArchAdapter.Detect(),
            EmulatorKind.Dolphin => DolphinAdapter.Detect(),
            EmulatorKind.Mame => MameAdapter.Detect(),
            _ => StandaloneEmulators.For(Kind) is { } spec ? StandaloneAdapter.Detect(spec) : Pcsx2Adapter.Detect(),
        };
        if (found is null)
        {
            Status = $"{Name} wasn't found in the usual places.";
            return;
        }
        _services.SetEmulatorFolder(Kind, found);
        Refresh();
    }

    [RelayCommand]
    private async Task Install()
    {
        if (IsBusy)
        {
            _cts?.Cancel();
            return;
        }
        IsBusy = true;
        _cts = new CancellationTokenSource();
        var progress = new Progress<InstallProgress>(p => Dispatcher.UIThread.Post(() =>
        {
            Status = p.Stage;
            Progress = p.Fraction;
        }));
        try
        {
            var result = await _services.Installer.InstallAsync(Kind, progress, _cts.Token);
            _services.SetEmulatorFolder(Kind, result.Folder);
            if (Kind == EmulatorKind.Pcsx2)
                _services.Pcsx2?.WriteManagedSettings();
            if (Kind == EmulatorKind.RetroArch)
                await InstallCoresCore(progress);
            _services.Bios.Deploy(null);
            IsBusy = false;
            Refresh();
            Status = $"{Name} {result.Version} installed. " + Status;
        }
        catch (OperationCanceledException)
        {
            IsBusy = false;
            Refresh();
            Status = "Install cancelled.";
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or IOException or InstallException
                                   or SharpCompress.Common.SharpCompressException or InvalidOperationException or System.Text.Json.JsonException)
        {
            IsBusy = false;
            Status = $"Couldn't install {Name}: {ex.Message}";
        }
        finally
        {
            Progress = 0;
        }
    }

    /// <summary>Downloads the preferred core for every platform that has none installed.</summary>
    [RelayCommand]
    private async Task InstallCores()
    {
        if (IsBusy || _services.RetroArch is null)
            return;
        IsBusy = true;
        try
        {
            await InstallCoresCore(new Progress<InstallProgress>(p => Dispatcher.UIThread.Post(() =>
            {
                Status = p.Stage;
                Progress = p.Fraction;
            })));
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or IOException)
        {
            Status = $"Couldn't download cores: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            Progress = 0;
            Refresh();
        }
    }

    private async Task InstallCoresCore(IProgress<InstallProgress> progress)
    {
        if (_services.RetroArch is not { } ra)
            return;
        var wanted = PlatformCatalog.All
            .Where(p => p.Cores.Count > 0 && ra.ChooseCore(p) is null)
            .Select(p => p.Cores[0])
            .Distinct()
            .ToList();
        if (wanted.Count > 0)
            await _services.Installer.InstallCoresAsync(ra.InstallFolder, wanted, progress);
    }
}
