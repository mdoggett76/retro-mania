using System.Diagnostics;

namespace RetroMania.Core.Emulators;

/// <summary>
/// Everything needed to start one game: the process and where its save states live. Programs still running
/// from <see cref="HelpersFolder"/> when the game ends are closed (a collection's helper tools).
/// </summary>
public sealed record LaunchPlan(
    string EmulatorName,
    ProcessStartInfo StartInfo,
    string? SaveStateFolder,
    string? ContentStem,
    string? HelpersFolder = null);

/// <summary>A save state on disk, with the screenshot the emulator wrote beside it.</summary>
public sealed record SaveState(int Slot, string Path, DateTime SavedAt, string? ScreenshotPath)
{
    /// <summary>-1 is the automatic state written on exit.</summary>
    public bool IsAuto => Slot < 0;

    public string Label => IsAuto ? "Auto save" : $"Slot {Slot}";
}

public class LaunchException(string message) : Exception(message);

/// <summary>A game's own program can't start because parts it needs aren't on this PC.</summary>
public sealed class MissingPartsException(string title, IReadOnlyList<MissingPart> parts)
    : LaunchException(MissingPartsException.Describe(title, parts))
{
    public string Title { get; } = title;

    public IReadOnlyList<MissingPart> Parts { get; } = parts;

    /// <summary>The first part that has somewhere to get it from.</summary>
    public MissingPart? Fixable => Parts.FirstOrDefault(p => p.DownloadUrl is not null);

    private static string Describe(string title, IReadOnlyList<MissingPart> parts) =>
        $"{title} can't start: it needs " + string.Join(", and ", parts.Select(p =>
            p.DownloadUrl is null
                ? $"{string.Join(", ", p.Files)} ({(p.Files.Count == 1 ? "a file" : "files")} that should have come with the game)"
                : $"{p.Name}, which isn't on this PC")) + ".";
}
