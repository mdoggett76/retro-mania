namespace RetroMania.Core.Emulators;

/// <summary>Looks for an emulator's executable in the usual places on every fixed drive.</summary>
public static class EmulatorDetection
{
    /// <summary>
    /// The first folder holding <paramref name="exe"/>. <paramref name="folderNames"/> are tried at the
    /// root of each drive, under LaunchBox\Emulators, Emulators and Program Files.
    /// </summary>
    public static string? Find(string exe, IEnumerable<string> folderNames, IEnumerable<string>? extraCandidates = null)
    {
        var names = folderNames.ToList();
        var candidates = new List<string>(extraCandidates ?? []);
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            var r = drive.RootDirectory.FullName;
            foreach (var name in names)
            {
                candidates.Add(Path.Combine(r, name));
                candidates.Add(Path.Combine(r, "LaunchBox", "Emulators", name));
                candidates.Add(Path.Combine(r, "Emulators", name));
                candidates.Add(Path.Combine(r, "Program Files", name));
            }
        }
        foreach (var c in candidates)
        {
            try
            {
                if (File.Exists(Path.Combine(c, exe)))
                    return c;
                // LaunchBox and manual installs often keep a version in the folder name ("MAME 0.289").
                var parent = Path.GetDirectoryName(c);
                var leaf = Path.GetFileName(c);
                if (parent is not null && Directory.Exists(parent))
                {
                    var match = Directory.EnumerateDirectories(parent, leaf + "*")
                        .OrderDescending(StringComparer.OrdinalIgnoreCase)
                        .FirstOrDefault(d => File.Exists(Path.Combine(d, exe)));
                    if (match is not null)
                        return match;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return null;
    }

    /// <summary>True when <paramref name="folder"/> is inside <paramref name="parent"/>.</summary>
    public static bool IsInside(string folder, string parent)
    {
        var f = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        var p = Path.GetFullPath(parent).TrimEnd('\\') + "\\";
        return f.StartsWith(p, StringComparison.OrdinalIgnoreCase);
    }
}
