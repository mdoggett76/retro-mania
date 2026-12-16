using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using Avalonia.Media.Imaging;
using RetroMania.App.Services;
using RetroMania.Core.Emulators;

namespace RetroMania.App.ViewModels;

public sealed class SaveStateViewModel(SaveState state)
{
    private Bitmap? _thumb;
    private bool _thumbLoaded;

    public SaveState State { get; } = state;
    public int Slot => State.Slot;
    public string Label => State.Label;
    public string When => State.SavedAt.ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture);

    /// <summary>Loaded on first use, decoded at thumbnail size.</summary>
    public Bitmap? Thumbnail
    {
        get
        {
            if (!_thumbLoaded)
            {
                _thumbLoaded = true;
                try
                {
                    if (State.ScreenshotPath is { } p)
                    {
                        using var fs = File.OpenRead(p);
                        _thumb = Bitmap.DecodeToWidth(fs, 160);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    _thumb = null;
                }
            }
            return _thumb;
        }
    }
}

/// <summary>The featured panel's content for the selected game.</summary>
public sealed class GameDetailViewModel
{
    public GameDetailViewModel(GameTileViewModel tile, IReadOnlyList<SaveState> states, string? emulator, string? location)
    {
        Tile = tile;
        var g = tile.Game;
        Title = g.Title;

        var line = new List<string>();
        if (g.Year is { } y)
            line.Add(y.ToString(CultureInfo.InvariantCulture));
        line.Add(tile.PlatformName);
        if (!string.IsNullOrEmpty(g.Publisher))
            line.Add(g.Publisher!);
        if (!string.IsNullOrEmpty(g.Genre))
            line.Add(g.Genre!);
        if (g.Players is { } p and > 0)
            line.Add(p == 1 ? "1 player" : $"1–{p} players");
        Details = string.Join(" · ", line);

        var tags = new List<string>();
        if (!string.IsNullOrEmpty(g.Region))
            tags.Add(g.Region!);
        if (!string.IsNullOrEmpty(g.Tags))
            tags.Add(g.Tags!);
        Tags = string.Join(" · ", tags);

        Description = string.IsNullOrWhiteSpace(g.Description)
            ? "Artwork, descriptions and genres will be fetched from ScreenScraper and IGDB in a later update."
            : g.Description!;

        Kicker = g.LastPlayed is { } lp && DateTime.TryParse(lp, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when)
            ? $"LAST PLAYED {Ago(when)} · {AppServices.FormatPlayTime(g.PlaySeconds).ToUpperInvariant()} IN TOTAL"
            : "NOT PLAYED YET";

        EmulatorSummary = emulator ?? "No emulator set up";
        SaveStateHint = emulator is null
            ? "Set up an emulator in Settings to play this game."
            : emulator.StartsWith("RetroArch", StringComparison.Ordinal)
                ? "None yet. While playing, press F2 to save and F4 to load. Saves show here with a screenshot."
                : $"{emulator} keeps its own save states inside the game's package.";
        Location = location ?? "Drive not connected";
        IsAvailable = tile.IsAvailable;
        SaveStates = new ObservableCollection<SaveStateViewModel>(states.ConvertAll(s => new SaveStateViewModel(s)));
    }

    public GameTileViewModel Tile { get; }
    public string Title { get; }
    public string Kicker { get; }
    public string Details { get; }
    public string Tags { get; }
    public string Description { get; }
    public string EmulatorSummary { get; }
    public string SaveStateHint { get; }
    public string Location { get; }
    public bool IsAvailable { get; }
    public ObservableCollection<SaveStateViewModel> SaveStates { get; }
    public bool HasSaveStates => SaveStates.Count > 0;

    private static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc.ToUniversalTime();
        if (d.TotalMinutes < 2)
            return "JUST NOW";
        if (d.TotalHours < 1)
            return $"{(int)d.TotalMinutes} MINUTES AGO";
        if (d.TotalDays < 1)
            return $"{(int)d.TotalHours} HOURS AGO";
        if (d.TotalDays < 2)
            return "YESTERDAY";
        return $"{(int)d.TotalDays} DAYS AGO";
    }
}

file static class ListExtensions
{
    public static List<TOut> ConvertAll<TIn, TOut>(this IReadOnlyList<TIn> list, Func<TIn, TOut> f)
    {
        var result = new List<TOut>(list.Count);
        foreach (var item in list)
            result.Add(f(item));
        return result;
    }
}
