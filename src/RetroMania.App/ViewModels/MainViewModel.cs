using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Models;
using RetroMania.App.Services;

namespace RetroMania.App.ViewModels;

/// <summary>
/// Main window state. Phase 0 uses sample data so the Neon Arcade layout can be
/// reviewed; Phase 1 replaces it with the SQLite library.
/// </summary>
public partial class MainViewModel : ViewModelBase
{
    private readonly UpdateService? _updates;

    public MainViewModel() : this(null) { }

    public MainViewModel(UpdateService? updates)
    {
        _updates = updates;
        VersionText = updates?.CurrentVersion is { } v ? $"v{v}" : "dev build";

        Sections = ["Home", "All games", "Favourites", "Recently played", "Collections"];
        SelectedSection = Sections[0];

        Platforms = new ObservableCollection<PlatformItem>(new (string Name, string Hex)[]
        {
            ("Arcade", "#FF3EA5"), ("NES", "#E84A4A"), ("SNES", "#8B7CF6"),
            ("Mega Drive", "#3B82F6"), ("Amiga", "#F59E0B"), ("Commodore 64", "#A3A3FF"),
            ("PlayStation", "#22E4F2"), ("GameCube", "#A78BFA"),
        }.Select(p => new PlatformItem(p.Name, Brush(p.Hex))));
        SelectedPlatform = Platforms[0];

        Filters = ["All", "Shooters", "Fighting", "Vertical", "2 players", "Working only"];
        SelectedFilter = Filters[0];

        Featured = new FeaturedGame(
            "Star Courier",
            "LAST PLAYED 2 DAYS AGO",
            "1987 · [Publisher] · Vertical shooter · 1–2 players",
            "Game descriptions come from ScreenScraper or IGDB and appear here, trimmed to three lines, with the full text on the details page.",
            "VERTICAL · 3:4",
            "MAME 0.289 · CRT shader · rotated");

        Games = new ObservableCollection<GameItem>(new (string T, string M, string Bg, string Fg, string Line)[]
        {
            ("Star Courier", "1987 · 2P", "#1B0F3A", "#FF3EA5", "#22E4F2"),
            ("Night Raid", "1984", "#0E2238", "#22E4F2", "#FF3EA5"),
            ("Iron Comet", "1991 · 2P", "#2A1030", "#F59E0B", "#FF3EA5"),
            ("Void Lancer", "1989", "#101A2E", "#8B7CF6", "#22E4F2"),
            ("Delta Swarm", "1982", "#23102A", "#FF7CC4", "#8B7CF6"),
            ("Orbit Patrol", "1990 · 2P", "#0F2626", "#34D399", "#22E4F2"),
            ("Neon Ronin", "1993", "#1A1030", "#22E4F2", "#FF7CC4"),
            ("Sky Bastion", "1986 · 2P", "#0E1E33", "#F59E0B", "#22E4F2"),
            ("Hyper Lance", "1992", "#260F24", "#8B7CF6", "#FF3EA5"),
            ("Pulse Wing", "1988", "#0F2026", "#FF3EA5", "#34D399"),
            ("Gamma Fleet", "1985 · 2P", "#1E1530", "#34D399", "#8B7CF6"),
            ("Red Horizon", "1994", "#2A0F18", "#FF7CC4", "#F59E0B"),
        }.Select(g => new GameItem(g.T, g.M, Brush(g.Bg), Brush(g.Fg), Brush(g.Line))));
    }

    public ObservableCollection<string> Sections { get; }
    public ObservableCollection<PlatformItem> Platforms { get; }
    public ObservableCollection<string> Filters { get; }
    public ObservableCollection<GameItem> Games { get; }
    public FeaturedGame Featured { get; }

    [ObservableProperty]
    public partial string SelectedSection { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageTitle))]
    public partial PlatformItem? SelectedPlatform { get; set; }

    [ObservableProperty]
    public partial string SelectedFilter { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = "Phase 0 preview · sample data";

    public string VersionText { get; }

    [ObservableProperty]
    public partial string? UpdateVersion { get; set; }

    public string PageTitle => SelectedPlatform?.Name ?? "Library";

    [RelayCommand]
    private void Play(string? title) =>
        StatusText = $"Launching \"{title ?? Featured.Title}\" arrives in Phase 1.";

    [RelayCommand]
    private void ImportRoms() => StatusText = "The import wizard arrives in Phase 1.";

    [RelayCommand]
    private void RestartToUpdate() => _updates?.ApplyAndRestart();

    /// <summary>Called once the window is visible; failures are non-fatal.</summary>
    public async Task CheckForUpdatesAsync()
    {
        if (_updates is null || !_updates.IsInstalled)
            return;
        try
        {
            UpdateVersion = await _updates.CheckAndDownloadAsync();
        }
        catch (Exception ex)
        {
            StatusText = $"Update check failed: {ex.Message}";
        }
    }

    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex)).ToImmutable();
}
