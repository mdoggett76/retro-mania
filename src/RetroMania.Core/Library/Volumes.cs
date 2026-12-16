using System.Runtime.InteropServices;
using System.Text;

namespace RetroMania.Core.Library;

/// <summary>A mounted drive and the serial number that identifies it whatever its letter.</summary>
public sealed record VolumeIdentity(string DriveRoot, string Serial, string? Label);

/// <summary>
/// Maps volume serial numbers to drive letters, so a library on an external disk is still found
/// when Windows gives the disk a different letter.
/// </summary>
public static partial class Volumes
{
    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetVolumeInformation(
        string rootPathName, [Out] char[]? volumeNameBuffer, int volumeNameSize,
        out uint volumeSerialNumber, out uint maximumComponentLength, out uint fileSystemFlags,
        [Out] char[]? fileSystemNameBuffer, int fileSystemNameSize);

    /// <summary>Reads the serial of the volume that holds <paramref name="path"/>.</summary>
    public static VolumeIdentity? Identify(string path)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(path));
        if (string.IsNullOrEmpty(root))
            return null;
        if (!root.EndsWith('\\'))
            root += "\\";

        if (OperatingSystem.IsWindows())
        {
            var label = new char[261];
            if (GetVolumeInformation(root, label, label.Length, out var serial, out _, out _, null, 0))
            {
                var text = new string(label).TrimEnd('\0');
                return new VolumeIdentity(root, serial.ToString("X8"), text.Length > 0 ? text : null);
            }
            return null;
        }

        // Non-Windows (tests, CI on Linux): treat the root itself as the identity.
        return new VolumeIdentity(root, Convert.ToHexString(Encoding.UTF8.GetBytes(root)), null);
    }

    /// <summary>Serial -> current drive root for every ready drive.</summary>
    public static Dictionary<string, VolumeIdentity> Snapshot()
    {
        var map = new Dictionary<string, VolumeIdentity>(StringComparer.OrdinalIgnoreCase);
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady)
                    continue;
                if (Identify(drive.RootDirectory.FullName) is { } id)
                    map.TryAdd(id.Serial, id);
            }
            catch (IOException)
            {
                // Drive vanished while we looked: treat as unplugged.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        return map;
    }

    /// <summary>Splits an absolute path into its volume identity and the path below the volume root.</summary>
    public static (VolumeIdentity Volume, string PathOnVolume)? Split(string absolutePath)
    {
        var full = Path.GetFullPath(absolutePath);
        if (Identify(full) is not { } id)
            return null;
        var rest = full[id.DriveRoot.Length..].TrimStart('\\', '/');
        return (id, rest);
    }
}
