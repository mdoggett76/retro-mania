using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RetroMania.Core.Stores;

/// <summary>Finds the programs running from a game's install folder, so a game a store started can be timed and closed.</summary>
public static partial class RunningGames
{
    private const uint QueryLimitedInformation = 0x1000;

    /// <summary>Processes whose program file is inside <paramref name="folder"/>. The caller disposes them.</summary>
    public static List<Process> Under(string folder)
    {
        var found = new List<Process>();
        if (!OperatingSystem.IsWindows())
            return found;
        var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        foreach (var p in Process.GetProcesses())
        {
            if (PathOf(p.Id) is { } exe && exe.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                found.Add(p);
            else
                p.Dispose();
        }
        return found;
    }

    /// <summary>A process's program file, asked for in the way that works without special rights.</summary>
    private static unsafe string? PathOf(int pid)
    {
        var handle = OpenProcess(QueryLimitedInformation, false, (uint)pid);
        if (handle == IntPtr.Zero)
            return null;
        try
        {
            var buffer = stackalloc char[1024];
            var size = 1024u;
            return QueryFullProcessImageNameW(handle, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageNameW(IntPtr process, uint flags, char* name, ref uint size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}
