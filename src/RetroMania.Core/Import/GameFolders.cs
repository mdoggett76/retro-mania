using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace RetroMania.Core.Import;

/// <summary>A game that is a whole folder of files, started from one file inside it.</summary>
public sealed record GameFolder(string Root, string LaunchFile, string PlatformId, string Title, string? Serial);

/// <summary>
/// Finds games kept as unpacked folders: a PlayStation 3 disc or download (PS3_GAME\USRDIR\EBOOT.BIN),
/// a Wii U game (code\*.rpx beside meta and content) and an Xbox 360 game (default.xex).
/// </summary>
public static partial class GameFolders
{
    public static IReadOnlyList<GameFolder> Find(IEnumerable<string> files)
    {
        var found = new List<GameFolder>();
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            var dir = Path.GetDirectoryName(file);
            if (dir is null)
                continue;
            var parent = Path.GetDirectoryName(dir);
            var dirName = Path.GetFileName(dir);

            if (name.Equals("EBOOT.BIN", StringComparison.OrdinalIgnoreCase) && dirName.Equals("USRDIR", StringComparison.OrdinalIgnoreCase) && parent is not null)
            {
                var sfo = ReadSfo(Path.Combine(parent, "PARAM.SFO"));
                if (sfo is null)
                    continue;
                // A disc keeps the game in PS3_GAME; a download is the titled folder itself.
                var root = Path.GetFileName(parent).Equals("PS3_GAME", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(parent) ?? parent : parent;
                var title = sfo.GetValueOrDefault("TITLE") is { Length: > 0 } t ? OneLine(t) : Path.GetFileName(root);
                found.Add(new GameFolder(root, file, "ps3", title, sfo.GetValueOrDefault("TITLE_ID")));
            }
            else if (name.EndsWith(".rpx", StringComparison.OrdinalIgnoreCase) && dirName.Equals("code", StringComparison.OrdinalIgnoreCase) &&
                     parent is not null && Directory.Exists(Path.Combine(parent, "meta")))
            {
                found.Add(new GameFolder(parent, file, "wiiu", WiiUTitle(Path.Combine(parent, "meta", "meta.xml")) ?? Path.GetFileName(parent), null));
            }
            else if (name.Equals("default.xex", StringComparison.OrdinalIgnoreCase))
            {
                found.Add(new GameFolder(dir, file, "xbox360", Path.GetFileName(dir), null));
            }
        }
        return found;
    }

    /// <summary>True when <paramref name="file"/> is somewhere inside <paramref name="root"/>.</summary>
    public static bool Holds(string root, string file) =>
        file.Length > root.Length + 1 && file.StartsWith(root, StringComparison.OrdinalIgnoreCase) && file[root.Length] is '\\' or '/';

    private static string OneLine(string s) => Spaces().Replace(s, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"<longname_en[^>]*>([^<]+)</longname_en>")]
    private static partial Regex LongName();

    private static string? WiiUTitle(string metaXml)
    {
        try
        {
            if (!File.Exists(metaXml))
                return null;
            var m = LongName().Match(File.ReadAllText(metaXml));
            return m.Success ? OneLine(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The text values of a PlayStation PARAM.SFO file, or null when it isn't one.</summary>
    public static Dictionary<string, string>? ReadSfo(string path)
    {
        byte[] b;
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 1 << 20)
                return null;
            b = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return ParseSfo(b);
    }

    public static Dictionary<string, string>? ParseSfo(ReadOnlySpan<byte> b)
    {
        if (b.Length < 20 || !b[..4].SequenceEqual("\0PSF"u8))
            return null;
        var keys = (int)BinaryPrimitives.ReadUInt32LittleEndian(b[8..]);
        var data = (int)BinaryPrimitives.ReadUInt32LittleEndian(b[12..]);
        var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(b[16..]);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            var e = 20 + i * 16;
            if (e + 16 > b.Length)
                break;
            var keyAt = keys + BinaryPrimitives.ReadUInt16LittleEndian(b[e..]);
            var format = BinaryPrimitives.ReadUInt16LittleEndian(b[(e + 2)..]);
            var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(b[(e + 4)..]);
            var dataAt = data + (int)BinaryPrimitives.ReadUInt32LittleEndian(b[(e + 12)..]);
            if (format == 0x0404 || keyAt < 0 || keyAt >= b.Length || dataAt < 0 || length < 0 || dataAt + length > b.Length)
                continue; // a number, or an entry that points outside the file
            var keyEnd = b[keyAt..].IndexOf((byte)0);
            if (keyEnd < 0)
                continue;
            values[Encoding.ASCII.GetString(b.Slice(keyAt, keyEnd))] = Encoding.UTF8.GetString(b.Slice(dataAt, length)).TrimEnd('\0');
        }
        return values;
    }
}
