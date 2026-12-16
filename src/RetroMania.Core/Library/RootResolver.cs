using RetroMania.Core.Data;

namespace RetroMania.Core.Library;

/// <summary>
/// Turns stored (root, relative path) pairs into real paths using the drives mounted right now.
/// Refresh it when drives change; it never touches a disk that isn't connected.
/// </summary>
public sealed class RootResolver
{
    private readonly LibraryDatabase _db;
    private Dictionary<long, string?> _rootPaths = [];

    public RootResolver(LibraryDatabase db)
    {
        _db = db;
        Refresh();
    }

    /// <summary>Re-reads mounted volumes and records any new drive letters.</summary>
    public void Refresh()
    {
        var volumes = Volumes.Snapshot();
        var map = new Dictionary<long, string?>();
        foreach (var root in _db.GetRoots())
        {
            if (volumes.TryGetValue(root.VolumeSerial, out var vol))
            {
                map[root.Id] = Path.Combine(vol.DriveRoot, root.PathOnVolume);
                if (!string.Equals(vol.DriveRoot, root.LastDriveRoot, StringComparison.OrdinalIgnoreCase))
                    _db.UpdateRootDrive(root.Id, vol.DriveRoot);
            }
            else
            {
                map[root.Id] = null; // disk not connected
            }
        }
        _rootPaths = map;
    }

    public bool IsAvailable(long? rootId) => rootId is { } id && _rootPaths.GetValueOrDefault(id) is not null;

    public string? RootPath(long rootId) => _rootPaths.GetValueOrDefault(rootId);

    public string? Resolve(GameFileRecord file) =>
        RootPath(file.RootId) is { } root ? Path.Combine(root, file.RelativePath) : null;
}
