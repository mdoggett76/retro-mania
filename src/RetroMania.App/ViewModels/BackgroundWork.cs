using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RetroMania.App.Services;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

/// <summary>One line of what is left: a platform and how many of its games still wait.</summary>
public sealed record WorkLine(string Name, string Count);

/// <summary>A snapshot of the work going on behind the scenes, shown when the artwork status is clicked.</summary>
public sealed class BackgroundWork
{
    private const int MostPlatforms = 8;

    public required string Status { get; init; }
    public required IReadOnlyList<string> Now { get; init; }
    public required IReadOnlyList<WorkLine> Remaining { get; init; }
    public string? MoreRemaining { get; init; }
    public required string Totals { get; init; }
    public string? Bezels { get; init; }

    public bool HasNow => Now.Count > 0;
    public bool HasRemaining => Remaining.Count > 0;

    public static BackgroundWork Read(AppServices services, string status)
    {
        var culture = CultureInfo.CurrentCulture;
        var (pending, done, notFound, skipped) = services.Db.GetMetadataCountsWithSkipped();
        var byPlatform = services.Db.GetPendingMetadataByPlatform();
        var lines = byPlatform.Take(MostPlatforms)
            .Select(p => new WorkLine(PlatformCatalog.Find(p.PlatformId)?.Name ?? p.PlatformId, p.Games.ToString("N0", culture)))
            .ToList();
        var rest = byPlatform.Skip(MostPlatforms).ToList();
        var totals = string.Format(culture, "Done {0:N0} · Nothing found {1:N0}", done, notFound);
        if (skipped > 0)
            totals += string.Format(culture, " · Set aside {0:N0}", skipped);
        var bezels = services.MameBezelStatus;
        return new BackgroundWork
        {
            Status = status.Length > 0 ? status
                : pending > 0 ? string.Format(culture, "Waiting · {0:N0} games to go", pending)
                : "Finished. Nothing is waiting.",
            Now = services.Metadata.WorkingOn,
            Remaining = lines,
            MoreRemaining = rest.Count == 0 ? null
                : string.Format(culture, "and {0:N0} more on {1:N0} other {2}", rest.Sum(p => p.Games), rest.Count, rest.Count == 1 ? "platform" : "platforms"),
            Totals = totals,
            Bezels = bezels.Length > 0 ? bezels : null,
        };
    }
}
