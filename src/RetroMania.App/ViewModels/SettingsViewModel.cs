using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Emulators;
using RetroMania.Core.Metadata;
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

        var m = services.MetadataSettings;
        MetadataEnabled = m.Enabled;
        Region = Regions.FirstOrDefault(r => r.Value == m.Region) ?? Regions[0];
        ScreenScraperUser = m.ScreenScraperUser ?? "";
        ScreenScraperPassword = m.ScreenScraperPassword ?? "";
        ScreenScraperDevId = m.ScreenScraperDevId ?? "";
        ScreenScraperDevPassword = m.ScreenScraperDevPassword ?? "";
        IgdbClientId = m.IgdbClientId ?? "";
        IgdbClientSecret = m.IgdbClientSecret ?? "";
        RefreshMetadataProgress();
    }

    public sealed record RegionOption(string Name, string Value)
    {
        public override string ToString() => Name;
    }

    public IReadOnlyList<RegionOption> Regions { get; } =
    [
        new("UK and Europe", "Europe"),
        new("USA", "USA"),
        new("Japan", "Japan"),
        new("World", "World"),
    ];

    [ObservableProperty]
    public partial bool MetadataEnabled { get; set; }

    [ObservableProperty]
    public partial RegionOption Region { get; set; }

    [ObservableProperty]
    public partial string ScreenScraperUser { get; set; }

    [ObservableProperty]
    public partial string ScreenScraperPassword { get; set; }

    [ObservableProperty]
    public partial string ScreenScraperDevId { get; set; }

    [ObservableProperty]
    public partial string ScreenScraperDevPassword { get; set; }

    [ObservableProperty]
    public partial string IgdbClientId { get; set; }

    [ObservableProperty]
    public partial string IgdbClientSecret { get; set; }

    [ObservableProperty]
    public partial string IgdbTestResult { get; set; } = "";

    [ObservableProperty]
    public partial string MetadataProgress { get; set; } = "";

    /// <summary>Saves the artwork and account settings. Called when the window closes.</summary>
    public void SaveMetadataSettings()
    {
        _services.MetadataSettings = BuildSettings();
    }

    private MetadataSettings BuildSettings() => new()
    {
        Enabled = MetadataEnabled,
        Region = Region.Value,
        ScreenScraperUser = ScreenScraperUser,
        ScreenScraperPassword = ScreenScraperPassword,
        ScreenScraperDevId = ScreenScraperDevId,
        ScreenScraperDevPassword = ScreenScraperDevPassword,
        IgdbClientId = IgdbClientId,
        IgdbClientSecret = IgdbClientSecret,
    };

    [RelayCommand]
    private async Task TestIgdb()
    {
        var settings = BuildSettings();
        if (!settings.HasIgdb)
        {
            IgdbTestResult = "Enter both the client ID and the client secret first.";
            return;
        }
        IgdbTestResult = "Checking…";
        using var cts = new CancellationTokenSource(System.TimeSpan.FromSeconds(20));
        var error = await _services.Metadata.Igdb.TestAsync(settings, cts.Token);
        IgdbTestResult = error ?? "Connected. IGDB details will be used for descriptions, genres and series.";
    }

    [RelayCommand]
    private void RetryNotFound()
    {
        var n = _services.Db.ResetMetadata();
        _services.Metadata.Wake();
        RefreshMetadataProgress();
        MetadataProgress += n > 0 ? string.Format(CultureInfo.CurrentCulture, " Looking again for {0:N0} games.", n) : "";
    }

    private void RefreshMetadataProgress()
    {
        var (pending, done, notFound) = _services.Db.GetMetadataCounts();
        MetadataProgress = string.Format(CultureInfo.CurrentCulture,
            "{0:N0} games have artwork or info, {1:N0} still to look up, {2:N0} not found.", done, pending, notFound);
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
