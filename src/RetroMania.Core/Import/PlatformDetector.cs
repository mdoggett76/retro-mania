using System.Buffers.Binary;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Import;

public enum DetectionMethod
{
    None,
    Hash,
    Extension,
    Header,
    Package,
    Folder,
}

/// <summary>Decides which platform a file belongs to, from its extension, header bytes and folder names.</summary>
public static class PlatformDetector
{
    /// <summary>The platform whose alias best matches any folder in <paramref name="path"/> (longest alias wins).</summary>
    public static PlatformInfo? FromFolders(string path)
    {
        PlatformInfo? best = null;
        var bestLength = 0;
        var dir = Path.GetDirectoryName(path);
        while (!string.IsNullOrEmpty(dir))
        {
            var name = Normalise(Path.GetFileName(dir));
            if (name.Length > 0)
            {
                foreach (var p in PlatformCatalog.All)
                {
                    foreach (var alias in p.FolderAliases)
                    {
                        if (alias.Length > bestLength && ContainsWord(name, alias))
                        {
                            best = p;
                            bestLength = alias.Length;
                        }
                    }
                }
                if (best is not null)
                    return best; // nearest folder that names a platform wins
            }
            dir = Path.GetDirectoryName(dir);
        }
        return null;
    }

    /// <summary>
    /// Picks a platform for a file whose effective extension is <paramref name="ext"/> (for archives,
    /// the extension of the file inside). <paramref name="headerPath"/> is a readable path for header sniffing, if any.
    /// </summary>
    public static (PlatformInfo? Platform, DetectionMethod Method) Detect(string path, string ext, string? headerPath, bool fromArchive = false)
    {
        ext = ext.ToLowerInvariant();
        var exclusive = PlatformCatalog.All.Where(p => p.Extensions.Contains(ext)).ToList();
        var folder = FromFolders(path);
        // An extension that is one machine's own decides it, unless the folder names another machine that also
        // uses it: a .tap in a "ZX Spectrum" folder is a Spectrum tape, though .tap alone means the Commodore 64.
        if (exclusive.Count == 1)
            return folder is not null && folder != exclusive[0] && folder.Claims(ext) ? (folder, DetectionMethod.Folder) : (exclusive[0], DetectionMethod.Extension);

        var candidates = PlatformCatalog.All.Where(p => p.Claims(ext)).ToList();

        // A folder name beats the weak "small .bin means Atari 2600" guess, but not a real header signature.
        if (headerPath is not null && SniffHeader(headerPath, ext) is { } fromHeader &&
            !(fromHeader == "atari2600" && folder is not null && candidates.Contains(folder)))
            return (PlatformCatalog.Get(fromHeader), DetectionMethod.Header);

        // A folder name only settles files the platform could actually run, so program files and
        // documents that sit inside an "Amiga" folder are not mistaken for games.
        if (folder is not null && (candidates.Contains(folder) || (ext.Length == 0 && fromArchive)))
            return (folder, DetectionMethod.Folder);

        return candidates.Count == 1 ? (candidates[0], DetectionMethod.Extension) : (null, DetectionMethod.None);
    }

    /// <summary>Recognises a few systems from magic bytes. Returns a platform id or null.</summary>
    internal static string? SniffHeader(string path, string ext)
    {
        if (ext is not (".bin" or ".iso" or ".md" or ".xex"))
            return null;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096);
            Span<byte> buf = stackalloc byte[0x110];
            var read = fs.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
            if (read < 0x20)
                return null;

            if (ext == ".xex")
            {
                // An Xbox 360 program starts "XEX2"; an Atari 8-bit one starts with two FF bytes.
                if (buf[0] == 'X' && buf[1] == 'E' && buf[2] == 'X')
                    return "xbox360";
                return buf[0] == 0xFF && buf[1] == 0xFF ? "atari800" : null;
            }

            if (ext == ".iso")
            {
                if (BinaryPrimitives.ReadUInt32BigEndian(buf[0x1C..]) == 0xC2339F3D)
                    return "gc";
                if (BinaryPrimitives.ReadUInt32BigEndian(buf[0x18..]) == 0x5D1C9EA3)
                    return "wii";
                return null;
            }

            // Mega Drive cartridges carry "SEGA" at 0x100.
            if (read >= 0x104 && buf[0x100] == 'S' && buf[0x101] == 'E' && buf[0x102] == 'G' && buf[0x103] == 'A')
                return "megadrive";
            if (ext == ".bin" && fs.Length is > 0 and <= 64 * 1024 && fs.Length % 2048 == 0)
                return "atari2600";
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        return null;
    }

    private static string Normalise(string name) =>
        new string(name.ToLowerInvariant().Select(ch => ch is '_' or '.' ? ' ' : ch).ToArray()).Trim();

    private static bool ContainsWord(string haystack, string word)
    {
        var idx = 0;
        while ((idx = haystack.IndexOf(word, idx, StringComparison.Ordinal)) >= 0)
        {
            var before = idx == 0 || !char.IsLetterOrDigit(haystack[idx - 1]);
            var end = idx + word.Length;
            var after = end == haystack.Length || !char.IsLetterOrDigit(haystack[end]);
            if (before && after)
                return true;
            idx++;
        }
        return false;
    }
}
