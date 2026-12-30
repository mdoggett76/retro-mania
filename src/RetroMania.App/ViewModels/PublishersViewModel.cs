using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;
using RetroMania.Core.Publishers;

namespace RetroMania.App.ViewModels;

/// <summary>A publisher in the list on the left: its logo, or its name where there is no logo to show.</summary>
public partial class PublisherRow(Spotlight spotlight) : ObservableObject
{
    public Spotlight Spotlight { get; } = spotlight;
    public string Name => Spotlight.Publisher.Name;
    public string Owned => Spotlight.Owned == 0 ? "None in your library"
        : $"{Spotlight.Owned} of {Spotlight.Games.Count} in your library";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLogo))]
    public partial Bitmap? Logo { get; set; }

    public bool HasLogo => Logo is not null;
}

/// <summary>One of the publisher's games: what it scored at the time, and the copy of it in the library if there is one.</summary>
public sealed class SpotlightGameRow(SpotlightGame game, GameTileViewModel? tile, string? alsoOn)
{
    public string Title => game.Game.Title;
    public string Year => game.Game.Year?.ToString(CultureInfo.InvariantCulture) ?? "";
    public IReadOnlyList<PublisherReview> Reviews => game.Game.Reviews;
    public bool HasReviews => game.Game.Reviews.Count > 0;

    /// <summary>The library's copy that Play starts: the one played most, else the best rated. Null when not imported.</summary>
    public GameTileViewModel? Tile { get; } = tile;
    public bool InLibrary => Tile is not null;
    public string Where => Tile is null ? "Not in your library" : alsoOn is null ? Tile.PlatformName : $"{Tile.PlatformName}  ·  also on {alsoOn}";
}

/// <summary>Publisher Spotlight: the famous publishers, who they were, the games they are remembered for and what those scored.</summary>
public partial class PublishersViewModel : ObservableObject
{
    private readonly AppServices _services;

    public PublishersViewModel(AppServices services)
    {
        _services = services;
        var games = PublisherLibrary.Playable(services.Db);
        var byTitle = PublisherLibrary.ByTitle(games);
        foreach (var publisher in PublisherCatalog.All)
            Publishers.Add(new PublisherRow(PublisherLibrary.For(publisher, byTitle, games)));
        Selected = Publishers.FirstOrDefault(p => p.Spotlight.Owned > 0) ?? Publishers.FirstOrDefault();
        _ = LoadLogosAsync();
    }

    public ObservableCollection<PublisherRow> Publishers { get; } = [];
    public ObservableCollection<SpotlightGameRow> Games { get; } = [];
    public ObservableCollection<GameTileViewModel> More { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected))]
    public partial PublisherRow? Selected { get; set; }

    public bool HasSelected => Selected is not null;

    [ObservableProperty]
    public partial string Facts { get; set; } = "";

    [ObservableProperty]
    public partial string Bio { get; set; } = "";

    [ObservableProperty]
    public partial bool HasMore { get; set; }

    /// <summary>The game the user chose, and whether to start it or only go to it; the window closes when it is set.</summary>
    public GameTileViewModel? Chosen { get; private set; }
    public bool PlayChosen { get; private set; }

    public event EventHandler? CloseRequested;

    partial void OnSelectedChanged(PublisherRow? value)
    {
        Games.Clear();
        More.Clear();
        if (value is null)
            return;
        var p = value.Spotlight.Publisher;
        Facts = $"Founded {p.Founded.ToString(CultureInfo.InvariantCulture)}  ·  {p.Country}";
        Bio = p.Bio;
        foreach (var game in value.Spotlight.Games)
        {
            var copy = game.Copies.FirstOrDefault(_services.IsAvailable) ?? game.Copies.FirstOrDefault();
            var others = game.Copies.Where(c => c != copy).Select(c => PlatformCatalog.Find(c.PlatformId)?.Name ?? c.PlatformId)
                .Distinct().Take(4).ToList();
            Games.Add(new SpotlightGameRow(game, copy is null ? null : Tile(copy), others.Count == 0 ? null : string.Join(", ", others)));
        }
        foreach (var game in value.Spotlight.More)
            More.Add(Tile(game));
        HasMore = More.Count > 0;
    }

    private GameTileViewModel Tile(GameRecord g) => new(g, PlatformCatalog.Find(g.PlatformId), _services.IsAvailable(g));

    private async Task LoadLogosAsync()
    {
        // A few at a time: the pictures come from Wikimedia the first time and from the library after that.
        using var gate = new System.Threading.SemaphoreSlim(3);
        await Task.WhenAll(Publishers.Select(async row =>
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var publisher = row.Spotlight.Publisher;
                if (!await _services.PublisherLogos.EnsureAsync(publisher).ConfigureAwait(false))
                    return;
                var picture = await Task.Run(() =>
                {
                    try
                    {
                        using var fs = File.OpenRead(_services.PublisherLogos.PathOf(publisher));
                        return (Bitmap?)Bitmap.DecodeToWidth(fs, 320, BitmapInterpolationMode.HighQuality);
                    }
                    catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or NullReferenceException)
                    {
                        return null;
                    }
                }).ConfigureAwait(false);
                if (picture is not null)
                    Dispatcher.UIThread.Post(() => row.Logo = picture);
            }
            finally
            {
                gate.Release();
            }
        })).ConfigureAwait(false);
    }

    /// <summary>Starts a game that is in the library.</summary>
    [RelayCommand]
    private void Play(GameTileViewModel? tile) => Choose(tile, play: true);

    /// <summary>Goes to a game's own entry in the library.</summary>
    [RelayCommand]
    private void Open(GameTileViewModel? tile) => Choose(tile, play: false);

    private void Choose(GameTileViewModel? tile, bool play)
    {
        if (tile is null)
            return;
        Chosen = tile;
        PlayChosen = play;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
