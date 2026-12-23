using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using SharpCompress.Archives.SevenZip;

namespace RetroMania.Core.Achievements;

/// <summary>
/// Works out the fingerprint RetroAchievements uses to recognise a game file, following the rules in its own
/// rcheevos library: an MD5 of the ROM, with copier headers left out and Nintendo 64 ROMs put in one byte order.
/// Disc-based machines and computer collections use rules that need the whole disc, so they are matched by name instead.
/// </summary>
public static class RaHash
{
    /// <summary>RetroAchievements hashes at most this much of a file.</summary>
    private const int MaxBytes = 64 * 1024 * 1024;

    private static readonly HashSet<string> RomExtensionsToSkip = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".nfo", ".jpg", ".png", ".pdf", ".diz", ".xml", ".sav", ".srm",
    };

    /// <summary>The hash for a game file, or null when this machine's games can only be matched by name.</summary>
    public static string? Compute(string platformId, string path)
    {
        if (!RaConsoles.HashesByFile(platformId))
            return null;
        // An arcade game is known by its set name, which is the zip's name.
        if (platformId == "arcade")
            return Md5(Encoding.ASCII.GetBytes(Path.GetFileNameWithoutExtension(path)));
        // RetroAchievements looks at no more than the first 64 MB, except of a DS game, whose parts can be anywhere.
        var bytes = ReadRom(path, platformId == "nds" ? MaxFile : MaxBytes);
        return bytes is null ? null : ForBytes(platformId, bytes);
    }

    /// <summary>The hash of a ROM already in memory, with the machine's rules applied.</summary>
    public static string? ForBytes(string platformId, byte[] data)
    {
        ReadOnlySpan<byte> rom = data.Length > MaxBytes && platformId != "nds" ? data.AsSpan(0, MaxBytes) : data;
        switch (platformId)
        {
            case "nes":
                if (rom.Length > 16 && (rom.StartsWith("NES\x1a"u8) || rom.StartsWith("FDS\x1a"u8)))
                    rom = rom[16..];
                break;
            case "snes":
                if (rom.Length % 0x2000 == 512)
                    rom = rom[512..];
                break;
            case "atari7800":
                // A 128-byte header with "ATARI7800" from its second byte is left out.
                if (rom.Length > 128 && rom[1..].StartsWith("ATARI7800"u8))
                    rom = rom[128..];
                break;
            case "lynx":
                if (rom.Length > 64 && rom.StartsWith("LYNX\0"u8))
                    rom = rom[64..];
                break;
            case "pce":
                if ((rom.Length & 512) != 0)
                    rom = rom[512..];
                break;
            case "n64":
                return N64(rom);
            case "nds":
                return Nds(rom);
        }
        return Md5(rom);
    }

    private static string? N64(ReadOnlySpan<byte> rom)
    {
        if (rom.Length == 0)
            return null;
        var copy = rom.ToArray();
        switch (copy[0])
        {
            case 0x80: // .z64, already the native order
            case 0xE8 or 0x22: // 64DD disk
                break;
            case 0x37: // .v64, pairs of bytes swapped
                for (var i = 0; i + 1 < copy.Length; i += 2)
                    (copy[i], copy[i + 1]) = (copy[i + 1], copy[i]);
                break;
            case 0x40: // .n64, little-endian words
                for (var i = 0; i + 3 < copy.Length; i += 4)
                {
                    (copy[i], copy[i + 3]) = (copy[i + 3], copy[i]);
                    (copy[i + 1], copy[i + 2]) = (copy[i + 2], copy[i + 1]);
                }
                break;
            default:
                return null; // not a Nintendo 64 ROM
        }
        return Md5(copy);
    }

    /// <summary>A DS game is hashed on its header, its two programs and its icon, so trimmed and full dumps match.</summary>
    private static string? Nds(ReadOnlySpan<byte> rom)
    {
        if (rom.Length < 512)
            return null;
        var offset = 0;
        if (rom[0] == 0x2E && rom[1] == 0 && rom[2] == 0 && rom[3] == 0xEA && rom[0xB0] == 0x44 && rom[0xB1] == 0x46 && rom[0xB2] == 0x96 && rom[0xB3] == 0)
            offset = 512; // SuperCard header
        var header = rom.Slice(offset, Math.Min(512, rom.Length - offset));
        if (header.Length < 0x70)
            return null;
        static uint U32(ReadOnlySpan<byte> b, int at) => (uint)(b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24));
        var arm9Addr = U32(header, 0x20);
        var arm9Size = U32(header, 0x2C);
        var arm7Addr = U32(header, 0x30);
        var arm7Size = U32(header, 0x3C);
        var iconAddr = U32(header, 0x68);
        if ((long)arm9Size + arm7Size > 16 * 1024 * 1024)
            return null;

        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        md5.AppendData(header[..0x160]);
        Append(md5, rom, offset + (long)arm9Addr, (int)arm9Size);
        Append(md5, rom, offset + (long)arm7Addr, (int)arm7Size);
        Append(md5, rom, offset + (long)iconAddr, 0xA00);
        return Convert.ToHexStringLower(md5.GetHashAndReset());
    }

    /// <summary>Adds a block of the ROM, padding with zeros past the end as rcheevos does.</summary>
    private static void Append(IncrementalHash md5, ReadOnlySpan<byte> rom, long at, int size)
    {
        var block = new byte[size];
        if (at < rom.Length)
            rom.Slice((int)at, (int)Math.Min(size, rom.Length - at)).CopyTo(block);
        md5.AppendData(block);
    }

    private static string Md5(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(MD5.HashData(data));

    /// <summary>The ROM itself: the file, or the largest ROM inside a zip or 7z, as RetroArch would load it.</summary>
    private const long MaxFile = 512L * 1024 * 1024;

    private static byte[]? ReadRom(string path, long limit)
    {
        try
        {
            var ext = Path.GetExtension(path);
            if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = ZipFile.OpenRead(path);
                var entry = zip.Entries.Where(e => e.Length > 0 && !RomExtensionsToSkip.Contains(Path.GetExtension(e.Name)))
                    .OrderByDescending(e => e.Length).FirstOrDefault();
                if (entry is null || entry.Length > MaxFile)
                    return null;
                using var s = entry.Open();
                return ReadUpTo(s, Math.Min(entry.Length, limit));
            }
            if (ext.Equals(".7z", StringComparison.OrdinalIgnoreCase))
            {
                using var archive = SevenZipArchive.Open(path);
                var entry = archive.Entries.Where(e => !e.IsDirectory && e.Key is not null && !RomExtensionsToSkip.Contains(Path.GetExtension(e.Key)))
                    .OrderByDescending(e => e.Size).FirstOrDefault();
                if (entry is null || entry.Size > MaxFile)
                    return null;
                using var s = entry.OpenEntryStream();
                return ReadUpTo(s, Math.Min(entry.Size, limit));
            }
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxFile)
                return null;
            using var file = File.OpenRead(path);
            return ReadUpTo(file, Math.Min(info.Length, limit));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException
                                   or SharpCompress.Common.SharpCompressException)
        {
            return null;
        }
    }

    private static byte[] ReadUpTo(Stream s, long length)
    {
        var buffer = new byte[length];
        var read = 0;
        while (read < buffer.Length && s.Read(buffer, read, buffer.Length - read) is > 0 and var n)
            read += n;
        return read == buffer.Length ? buffer : buffer[..read];
    }
}
