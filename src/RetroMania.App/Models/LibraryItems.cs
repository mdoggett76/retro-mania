using Avalonia.Media;

namespace RetroMania.App.Models;

/// <summary>A platform shown in the sidebar.</summary>
public sealed record PlatformItem(string Name, IBrush Accent);

/// <summary>
/// A game tile. Until artwork scraping lands (Phase 2) each tile draws a placeholder
/// cover from three colours.
/// </summary>
public sealed record GameItem(
    string Title,
    string Meta,
    IBrush CoverBackground,
    IBrush CoverSun,
    IBrush CoverLines);

public sealed record FeaturedGame(
    string Title,
    string LastPlayed,
    string Details,
    string Description,
    string Badge,
    string EmulatorSummary);
