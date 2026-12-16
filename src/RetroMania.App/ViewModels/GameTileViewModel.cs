using System.Collections.Generic;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

/// <summary>One cover in the game grid. Real artwork arrives in Phase 2; until then the cover is drawn from colours.</summary>
public partial class GameTileViewModel : ViewModelBase
{
    private static readonly string[] Backgrounds = ["#1B0F3A", "#0E2238", "#2A1030", "#101A2E", "#23102A", "#0F2626", "#1A1030", "#0E1E33", "#260F24", "#0F2026", "#1E1530", "#2A0F18"];
    private static readonly string[] Suns = ["#FF3EA5", "#22E4F2", "#F59E0B", "#8B7CF6", "#FF7CC4", "#34D399"];
    private static readonly Dictionary<string, IBrush> BrushCache = [];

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

    public IBrush CoverBackground { get; }
    public IBrush CoverSun { get; }
    public IBrush CoverLines { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsFavourite { get; set; }

    public void Refresh(GameRecord updated)
    {
        Game = updated;
        IsFavourite = updated.IsFavourite;
        OnPropertyChanged(nameof(Meta));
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
