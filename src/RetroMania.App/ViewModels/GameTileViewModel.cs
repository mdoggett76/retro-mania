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
/// virtualised, so that is just in time); until then, and for games without art, a cover is drawn from colours.
/// </summary>
public partial class GameTileViewModel : ViewModelBase
{
    private static readonly string[] Backgrounds = ["#1B0F3A", "#0E2238", "#2A1030", "#101A2E", "#23102A", "#0F2626", "#1A1030", "#0E1E33", "#260F24", "#0F2026", "#1E1530", "#2A0F18"];
    private static readonly string[] Suns = ["#FF3EA5", "#22E4F2", "#F59E0B", "#8B7CF6", "#FF7CC4", "#34D399"];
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
        CoverSun = Brush(platform?.Accent ?? Suns[(h / 7) % (uint)Suns.Length]);
        CoverLines = Brush(Suns[(h / 13) % (uint)Suns.Length]);
    }

    public GameRecord Game { get; private set; }
    public PlatformInfo? Platform { get; }
    public bool IsAvailable { get; }
    public string Title => Game.Title;

    public string Meta
    {
        get
        {
            var parts = new List<string>(3);
            if (Game.Year is { } y)
                parts.Add(y.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(Game.Region))
                parts.Add(Game.Region!);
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
    public IBrush CoverSun { get; }
    public IBrush CoverLines { get; }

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
        IsFavourite = updated.IsFavourite;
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
