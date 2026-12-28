using System.Text.Json;
using RetroMania.Core.Data;

namespace RetroMania.Core.Library;

/// <summary>One time a game was played, in a form another PC can match to its own copy of the game.</summary>
public sealed class SyncedSession
{
    public string PlatformId { get; set; } = "";

    /// <summary>The name of the game's first file, which is the same on both PCs whatever folder it is in.</summary>
    public string File { get; set; } = "";
    public string StartedAt { get; set; } = "";
    public int Seconds { get; set; }
    public string? Emulator { get; set; }
}

public sealed record SyncResult(int Sent, int Received, int SessionsAdded)
{
    public string Text => Sent + Received + SessionsAdded == 0
        ? "Everything was already up to date."
        : $"Sent {Sent:N0} save file{(Sent == 1 ? "" : "s")}, received {Received:N0}, and added {SessionsAdded:N0} play session{(SessionsAdded == 1 ? "" : "s")} from your other PCs.";
}

/// <summary>
/// Keeps saves and play history the same on several PCs through a folder they all see: one inside OneDrive,
/// Dropbox, Google Drive or on a network share. Retro Mania needs no account of its own; the cloud service
/// carries the folder. Save files go both ways and the newer copy wins; nothing is ever deleted. Each PC
/// writes its play history to its own file, and reads the others'.
/// </summary>
public static class SaveSync
{
    /// <summary>Clocks and file systems differ a little: a copy must be this much newer to replace the other.</summary>
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Makes two folders hold the same files: each file missing or older on one side is copied from the other.
    /// Returns how many went to <paramref name="shared"/> and how many came from it.
    /// </summary>
    public static (int Sent, int Received) Mirror(string local, string shared, CancellationToken ct = default)
    {
        Directory.CreateDirectory(local);
        Directory.CreateDirectory(shared);
        return (CopyNewer(local, shared, ct), CopyNewer(shared, local, ct));
    }

    private static int CopyNewer(string from, string to, CancellationToken ct)
    {
        var copied = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var source in Directory.EnumerateFiles(from, "*", options))
        {
            ct.ThrowIfCancellationRequested();
            // A copy still being made, here or by the cloud service, is not a save.
            if (source.EndsWith(".part", StringComparison.OrdinalIgnoreCase) || source.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                continue;
            var target = Path.Combine(to, Path.GetRelativePath(from, source));
            try
            {
                var written = File.GetLastWriteTimeUtc(source);
                if (File.Exists(target) && File.GetLastWriteTimeUtc(target) >= written - Slack)
                    continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target + ".part", overwrite: true);
                File.Move(target + ".part", target, overwrite: true);
                File.SetLastWriteTimeUtc(target, written);
                copied++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // In use by an emulator or the cloud service: it is tried again at the next sync.
            }
        }
        return copied;
    }

    /// <summary>The file a PC writes its play history to: named after the PC, with only safe characters.</summary>
    public static string HistoryFile(string shared, string computer) =>
        Path.Combine(shared, "history", new string(computer.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray()) + ".json");

    /// <summary>Writes this PC's play history to the shared folder, and adds what the other PCs have written. Returns the sessions added.</summary>
    public static int SyncHistory(LibraryDatabase db, string shared, string computer, CancellationToken ct = default)
    {
        var mine = HistoryFile(shared, computer);
        Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
        var added = 0;
        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(mine)!, "*.json"))
        {
            ct.ThrowIfCancellationRequested();
            if (string.Equals(file, mine, StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                if (JsonSerializer.Deserialize<List<SyncedSession>>(File.ReadAllText(file)) is { } theirs)
                    added += db.AddSyncedSessions(theirs);
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                // Half-written by the cloud service: read at the next sync.
            }
        }
        // Written after reading, so it carries what was just learned to a third PC too.
        var text = JsonSerializer.Serialize(db.GetSyncSessions());
        if (!File.Exists(mine) || File.ReadAllText(mine) != text)
        {
            File.WriteAllText(mine + ".part", text);
            File.Move(mine + ".part", mine, overwrite: true);
        }
        return added;
    }

    /// <summary>
    /// A whole sync: each of <paramref name="saveFolders"/> (a name in the shared folder, and the folder on
    /// this PC) is mirrored, then the play history is exchanged.
    /// </summary>
    public static SyncResult Run(LibraryDatabase db, string shared, string computer, IReadOnlyList<(string Name, string Local)> saveFolders, CancellationToken ct = default)
    {
        if (!Directory.Exists(shared))
            throw new DirectoryNotFoundException($"The sync folder {shared} isn't there. Check the drive or cloud service that holds it.");
        int sent = 0, received = 0;
        foreach (var (name, local) in saveFolders)
        {
            var (s, r) = Mirror(local, Path.Combine(shared, name), ct);
            sent += s;
            received += r;
        }
        return new SyncResult(sent, received, SyncHistory(db, shared, computer, ct));
    }
}
