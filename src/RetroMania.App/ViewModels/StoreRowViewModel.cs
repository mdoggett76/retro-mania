using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Platforms;
using RetroMania.Core.Stores;

namespace RetroMania.App.ViewModels;

/// <summary>One store in Settings: a switch, whether its app is on this PC, and where to download it when it isn't.</summary>
public partial class StoreRowViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IGameStore _store;
    private readonly int _games;

    public StoreRowViewModel(AppServices services, IGameStore store, int games)
    {
        _services = services;
        _store = store;
        _games = games;
        Name = PlatformCatalog.Find(store.Id)?.Name ?? store.Name;
        IsMissing = !store.IsPresent;
        Enabled = services.StoreEnabled(store.Id);
    }

    public string Name { get; }

    /// <summary>True when the store's app isn't on this PC, so the download button shows.</summary>
    public bool IsMissing { get; }

    public string SwitchName => $"Use {Name}";

    public string DownloadText => $"Download {Name}…";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    public partial bool Enabled { get; set; }

    public string Status => IsMissing
        ? "Not installed on this PC."
        : !Enabled ? "Installed on this PC. Switched off, so its games are hidden."
        : _games == 0 ? "Installed on this PC. No games found yet."
        : $"Installed on this PC. {_games:N0} {(_games == 1 ? "game" : "games")} in your library.";

    partial void OnEnabledChanged(bool value)
    {
        if (value != _services.StoreEnabled(_store.Id))
            _services.SetStoreEnabled(_store.Id, value);
    }

    [RelayCommand]
    private void Download() => Process.Start(new ProcessStartInfo(_store.DownloadUrl) { UseShellExecute = true });
}
