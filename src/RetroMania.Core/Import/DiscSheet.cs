using System.Text.RegularExpressions;

namespace RetroMania.Core.Import;

/// <summary>Reads the track files that a .cue, .gdi or .m3u sheet points at.</summary>
public static partial class DiscSheet
{
    public static readonly IReadOnlySet<string> SheetExtensions = new HashSet<string>([".cue", ".gdi", ".m3u", ".ccd"]);

    [GeneratedRegex("^\\s*FILE\\s+\"?(.+?)\"?\\s+(BINARY|MOTOROLA|AIFF|WAVE|MP3)\\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex CueFile();

    [GeneratedRegex("^\\s*\\d+\\s+\\d+\\s+\\d+\\s+\\d+\\s+(\"[^\"]+\"|\\S+)\\s+\\d+\\s*$")]
    private static partial Regex GdiTrack();

    /// <summary>Absolute paths of the files a sheet references (missing ones included).</summary>
    public static IReadOnlyList<string> ReferencedFiles(string sheetPath)
    {
        var ext = Path.GetExtension(sheetPath).ToLowerInvariant();
        var dir = Path.GetDirectoryName(sheetPath)!;
        string[] lines;
        try
        {
            lines = File.ReadAllLines(sheetPath);
        }
        catch (IOException)
        {
            return [];
        }

        var files = new List<string>();
        switch (ext)
        {
            case ".cue":
                foreach (var line in lines)
                    if (CueFile().Match(line) is { Success: true } m)
                        files.Add(Path.GetFullPath(Path.Combine(dir, m.Groups[1].Value)));
                break;
            case ".gdi":
                foreach (var line in lines.Skip(1))
                    if (GdiTrack().Match(line) is { Success: true } m)
                        files.Add(Path.GetFullPath(Path.Combine(dir, m.Groups[1].Value.Trim('"'))));
                break;
            case ".m3u":
                foreach (var line in lines)
                {
                    var t = line.Trim();
                    if (t.Length > 0 && !t.StartsWith('#'))
                        files.Add(Path.GetFullPath(Path.Combine(dir, t)));
                }
                break;
            case ".ccd":
                var stem = Path.Combine(dir, Path.GetFileNameWithoutExtension(sheetPath));
                files.Add(stem + ".img");
                files.Add(stem + ".sub");
                break;
        }
        return files;
    }
}
