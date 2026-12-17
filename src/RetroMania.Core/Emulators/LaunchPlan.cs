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

public sealed class LaunchException(string message) : Exception(message);
