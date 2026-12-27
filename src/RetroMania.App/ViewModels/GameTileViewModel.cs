using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using RetroMania.App.Services;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

/// <summary>
/// One cover in the game grid. The box art loads the first time the tile is shown (the grid is
/// virtualised, so that is just in time); until then, and for games without art, a still of the splash scene stands in.
/// </summary>
public partial class GameTileViewModel : ViewModelBase
{
    private static readonly string[] Backgrounds = ["#1B0F3A", "#0E2238", "#2A1030", "#101A2E", "#23102A", "#0F2626", "#1A1030", "#0E1E33", "#260F24", "#0F2026", "#1E1530", "#2A0F18"];
    private static readonly Dictionary<string, IBrush> BrushCache = [];
    private Bitmap? _cover;
    private bool _coverRequested;
    private bool _metadataRequested;

    /// <summary>Set once at start-up: where covers come from.</summary>
    public static ImageCache? Images { get; set; }

    /// <summary>Raised when a tile without artwork comes into view, so its artwork can be fetched first.</summary>
    public static event Action<long>? ArtworkWanted;

    public GameTileViewModel(GameRecord game, PlatformInfo? platform, bool isAvailable)
    {
        Game = game;
        Platform = platform;
        IsAvailable = isAvailable;

        var h = (uint)StableHash(game.Title);
        CoverBackground = Brush(Backgrounds[h % (uint)Backgrounds.Length]);
        _placeholder = (int)(h / 5 % PlaceholderCount) + 1;
    }

    // Games with no cover show a still of the splash scene. There are several, with the cube at different
    // turns, and a game always gets the same one.
    private const int PlaceholderCount = 6;
    private static readonly Dictionary<string, Bitmap?> Placeholders = [];
    private readonly int _placeholder;

    /// <summary>The upright stand-in for a missing cover.</summary>
    public Bitmap? Placeholder => PlaceholderPicture($"tall{_placeholder}");

    /// <summary>The wide stand-in, for the game information picture and the small side tiles.</summary>
    public Bitmap? PlaceholderWide => PlaceholderPicture($"wide{_placeholder}");

    private static Bitmap? PlaceholderPicture(string name)
    {
        if (Placeholders.TryGetValue(name, out var ready))
            return ready;
        Bitmap? picture = null;
        try
        {
            using var stream = Avalonia.Platform.AssetLoader.Open(new Uri($"avares://RetroMania/Assets/Placeholders/{name}.png"));
            picture = new Bitmap(stream);
        }
        catch (Exception)
        {
            // No picture: the tile's plain background shows instead.
        }
        return Placeholders[name] = picture;
    }

    public GameRecord Game { get; private set; }
    public PlatformInfo? Platform { get; private set; }
    public bool IsAvailable { get; private set; }
    public string Title => Game.Title;

    /// <summary>
    /// Every version of this game the tile stands for, the one on show included: the game on other machines,
    /// or more than once on this one. Empty for a game there is one of.
    /// </summary>
    public IReadOnlyList<GameRecord> Versions { get; private set; } = [];

    public bool HasVersions => Versions.Count > 1;

    /// <summary>The machines the game is on, for the list view: one name, or each version's.</summary>
    public string PlatformsText => HasVersions
        ? string.Join(", ", Versions.Select(v => PlatformCatalog.Find(v.PlatformId)?.Name ?? v.PlatformId).Distinct(StringComparer.OrdinalIgnoreCase))
        : PlatformName;

    public void SetVersions(IReadOnlyList<GameRecord> versions) => Versions = versions.Count > 1 ? versions : [];

    /// <summary>Puts another version of the game on show: its name, details, artwork and machine.</summary>
    public void Switch(GameRecord version, PlatformInfo? platform, bool isAvailable)
    {
        Platform = platform;
        IsAvailable = isAvailable;
        Refresh(version);
        OnPropertyChanged(nameof(Platform));
        OnPropertyChanged(nameof(PlatformName));
        OnPropertyChanged(nameof(IsAvailable));
    }

    /// <summary>A version that isn't on show changed (its artwork arrived, say): keep the new details for when it is picked.</summary>
    public void UpdateVersion(GameRecord updated)
    {
        if (updated.Id == Game.Id)
            Refresh(updated);
        else if (HasVersions)
            Versions = [.. Versions.Select(v => v.Id == updated.Id ? updated : v)];
    }

    public string Meta
    {
        get
        {
            var parts = new List<string>(3);
            if (Game.Year is { } y)
                parts.Add(y.ToString(System.Globalization.CultureInfo.InvariantCulture));
            // Several versions: the region and chipset differ from one to the next, so the count is shown instead.
            if (HasVersions)
            {
                parts.Add($"{Versions.Count} versions");
                return string.Join(" · ", parts);
            }
            if (!string.IsNullOrEmpty(Game.Region))
                parts.Add(Game.Region!);
            if (Game.Chipset is { } chipset)
                parts.Add(AmigaChipset.Label(chipset));
            if (parts.Count == 0 && Platform is not null)
                parts.Add(Platform.Name);
            return string.Join(" · ", parts);
        }
    }

    public string PlatformName => Platform?.Name ?? Game.PlatformId;

    // Columns of the list view.
    public string YearText => Game.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
    public string PublisherText => Game.Publisher ?? "";
    public string GenreText => string.Join(", ", LibraryDatabase.SplitList(Game.Genre).Take(2));
    public string PlayersText => Game.Players is { } p and > 0 ? (p == 1 ? "1" : $"1–{p}") : "";
    public string PlayTimeText => Game.PlaySeconds > 0 ? AppServices.FormatPlayTime(Game.PlaySeconds) : "";
    public string LastPlayedText =>
        Game.LastPlayed is { } lp && DateTime.TryParse(lp, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var when)
            ? when.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture)
            : "";

    /// <summary>The box art thumbnail, or null while it loads or when there is none.</summary>
    public Bitmap? Cover
    {
        get
        {
            if (!_coverRequested)
            {
                _coverRequested = true;
                RequestCover();
            }
            return _cover;
        }
    }

    // Asked through Cover, so a picture already in memory counts from the first look: otherwise the drawn
    // placeholder stayed on show behind covers narrower than the tile.
    public bool HasCover => Cover is not null;

    private void RequestCover()
    {
        if (Game.BoxThumb is not { } thumb || Images is null)
        {
            if (!_metadataRequested && Game.MetaState == MetadataState.Pending)
            {
                _metadataRequested = true;
                ArtworkWanted?.Invoke(Game.Id);
            }
            return;
        }
        if (Images.Peek(thumb) is { } ready)
        {
            _cover = ready;
            return;
        }
        _ = LoadCoverAsync(thumb);
    }

    private async System.Threading.Tasks.Task LoadCoverAsync(string thumb)
    {
        var image = await Images!.LoadAsync(thumb);
        Dispatcher.UIThread.Post(() =>
        {
            if (Game.BoxThumb != thumb)
                return;
            _cover = image;
            OnPropertyChanged(nameof(Cover));
            OnPropertyChanged(nameof(HasCover));
        });
    }

    public IBrush CoverBackground { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavouriteTip))]
    public partial bool IsFavourite { get; set; }

    public string FavouriteTip => IsFavourite ? "Remove from favourites" : "Add to favourites";

    public void Refresh(GameRecord updated)
    {
        var newCover = updated.BoxThumb != Game.BoxThumb;
        Game = updated;
        if (HasVersions)
            Versions = [.. Versions.Select(v => v.Id == updated.Id ? updated : v)];
        IsFavourite = updated.IsFavourite;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Meta));
        OnPropertyChanged(nameof(PlayTimeText));
        OnPropertyChanged(nameof(LastPlayedText));
        OnPropertyChanged(nameof(PublisherText));
        OnPropertyChanged(nameof(GenreText));
        OnPropertyChanged(nameof(YearText));
        OnPropertyChanged(nameof(PlayersText));
        if (newCover && _coverRequested)
        {
            _cover = null;
            RequestCover();
            OnPropertyChanged(nameof(Cover));
            OnPropertyChanged(nameof(HasCover));
        }
    }

    private static int StableHash(string s)
    {
        unchecked
        {
            var h = 23;
            foreach (var ch in s)
                h = (h * 31) + ch;
            return h & 0x7fffffff;
        }
    }

    private static IBrush Brush(string hex)
    {
        if (!BrushCache.TryGetValue(hex, out var b))
            BrushCache[hex] = b = new SolidColorBrush(Color.Parse(hex)).ToImmutable();
        return b;
    }
}

/// <summary>A row of tiles: the grid is a virtualised list of rows, so 10,000+ games scroll smoothly.</summary>
public sealed record GameRowViewModel(IReadOnlyList<GameTileViewModel> Tiles);
