using System.Collections.Generic;
using System.Linq;
using RetroMania.Core.Bios;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

/// <summary>One line of the BIOS checklist: a platform's BIOS set and whether it's there.</summary>
public sealed class BiosGroupViewModel(BiosGroupStatus status, int games)
{
    public string Platform { get; } = PlatformCatalog.Find(status.Group.PlatformId)?.Name ?? status.Group.PlatformId;
    public string Label { get; } = status.Group.Label;
    public string? Note { get; } = status.Group.Note;
    public bool HasNote => Note is not null;
    public bool Satisfied { get; } = status.Satisfied;

    /// <summary>Asks for the folder with this machine's files. Set by the Settings page; this row is its parameter.</summary>
    public System.Windows.Input.ICommand? AddCommand { get; init; }

    public string AddName => $"Add {Platform} BIOS files";
    public bool Required { get; } = status.Group.Required;
    public int Games { get; } = games;

    public string StateText => Satisfied ? "Found" : Required ? "Missing" : "Optional";

    /// <summary>found, missing or optional, for the badge colour.</summary>
    public string StateClass => Satisfied ? "found" : Required ? "missing" : "optional";

    public string GamesText => Games switch
    {
        0 => "No games in your library",
        1 => "1 game in your library",
        _ => $"{Games:N0} games in your library",
    };

    /// <summary>The files, marking which are present: "✓ scph5502.bin · scph5500.bin …".</summary>
    public string FilesText { get; } = string.Join("   ", Shorten(status.Files));

    private static IEnumerable<string> Shorten(IReadOnlyList<BiosFileStatus> files)
    {
        var present = files.Where(f => f.Status == BiosStatus.Present).Select(f => "✓ " + System.IO.Path.GetFileName(f.File.Name));
        var wrong = files.Where(f => f.Status == BiosStatus.WrongVersion).Select(f => "≠ " + System.IO.Path.GetFileName(f.File.Name) + " (different version)");
        var missing = files.Where(f => f.Status == BiosStatus.Missing).Select(f => System.IO.Path.GetFileName(f.File.Name)).Distinct().ToList();
        var rest = missing.Count > 6 ? missing.Take(6).Append($"and {missing.Count - 6} more") : missing;
        return present.Concat(wrong).Concat(rest);
    }
}
