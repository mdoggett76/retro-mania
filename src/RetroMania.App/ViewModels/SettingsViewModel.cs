using System.Diagnostics;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Emulators;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public SettingsViewModel(AppServices services)
    {
        _services = services;
        RetroArchFolder = services.RetroArchFolder ?? "";
        AutoResume = services.AutoResume;
        DataFolder = services.Paths.DataFolder;
        AmigaForever = RetroPlatformAdapter.FindAmigaForever() ?? "Not installed";
        C64Forever = RetroPlatformAdapter.FindC64Forever() ?? "Not installed";
        RefreshCores();
    }

    [ObservableProperty]
    public partial string RetroArchFolder { get; set; }

    [ObservableProperty]
    public partial bool AutoResume { get; set; }

    [ObservableProperty]
    public partial string CoreSummary { get; set; } = "";

    public string DataFolder { get; }
    public string AmigaForever { get; }
    public string C64Forever { get; }

    partial void OnRetroArchFolderChanged(string value)
    {
        if (File.Exists(Path.Combine(value, "retroarch.exe")))
        {
            _services.RetroArchFolder = value;
            RefreshCores();
        }
        else
        {
            CoreSummary = "retroarch.exe isn't in this folder.";
        }
    }

    partial void OnAutoResumeChanged(bool value) => _services.AutoResume = value;

    [RelayCommand]
    private void Detect()
    {
        if (RetroArchAdapter.Detect() is { } found)
            RetroArchFolder = found;
        else
            CoreSummary = "RetroArch wasn't found in the usual places. Choose its folder.";
    }

    [RelayCommand]
    private void OpenDataFolder() =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DataFolder}\"") { UseShellExecute = true });

    private void RefreshCores()
    {
        if (_services.RetroArch is not { } ra)
        {
            CoreSummary = "RetroArch not found.";
            return;
        }
        var platforms = PlatformCatalog.All.Where(p => p.Emulator == EmulatorKind.RetroArch).ToList();
        var missing = platforms.Where(p => ra.ChooseCore(p) is null).Select(p => p.Name).ToList();
        CoreSummary = missing.Count == 0
            ? $"Cores found for all {platforms.Count} RetroArch platforms."
            : $"Cores found for {platforms.Count - missing.Count} of {platforms.Count} platforms. Missing: {string.Join(", ", missing)}.";
    }
}
