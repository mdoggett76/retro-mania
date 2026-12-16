using System.Buffers.Binary;
using System.Text;

namespace RetroMania.Core.Import;

/// <summary>One title from a libretro-database .rdb file.</summary>
public sealed record RdbEntry(
    string Name,
    uint Crc32,
    long? Size,
    string? Serial,
    string? Region,
    int? Year,
    string? Publisher,
    string? Developer,
    string? Genre,
    int? Players);

/// <summary>
/// Reads libretro-database .rdb files (shipped with RetroArch in database\rdb). The format is
/// "RARCHDB\0", an 8-byte metadata offset, then one MessagePack map per title.
/// </summary>
public static class LibretroRdb
{
    public static IEnumerable<RdbEntry> Read(string path)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length < 16 || Encoding.ASCII.GetString(data, 0, 7) != "RARCHDB")
            yield break;

        var reader = new MsgPackReader(data, 16);
        while (reader.Position < data.Length)
        {
            var value = reader.Read();
            if (value is not Dictionary<string, object?> map)
                yield break; // a nil terminates the record list

            var entry = ToEntry(map);
            if (entry is not null)
                yield return entry;
        }
    }

    /// <summary>Builds a CRC32 lookup, keeping the first entry for each CRC.</summary>
    public static Dictionary<uint, RdbEntry> BuildCrcIndex(string path)
    {
        var index = new Dictionary<uint, RdbEntry>();
        foreach (var e in Read(path))
            index.TryAdd(e.Crc32, e);
        return index;
    }

    private static RdbEntry? ToEntry(Dictionary<string, object?> m)
    {
        if (m.GetValueOrDefault("crc") is not byte[] { Length: 4 } crcBytes)
            return null;
        var name = AsString(m.GetValueOrDefault("name"));
        if (string.IsNullOrWhiteSpace(name))
            return null;

        return new RdbEntry(
            name,
            BinaryPrimitives.ReadUInt32BigEndian(crcBytes),
            AsLong(m.GetValueOrDefault("size")),
            AsString(m.GetValueOrDefault("serial")),
            AsString(m.GetValueOrDefault("region")),
            (int?)AsLong(m.GetValueOrDefault("releaseyear")),
            AsString(m.GetValueOrDefault("publisher")),
            AsString(m.GetValueOrDefault("developer")),
            AsString(m.GetValueOrDefault("genre")),
            (int?)AsLong(m.GetValueOrDefault("users")));
    }

    private static string? AsString(object? v) => v switch
    {
        string s => s,
        byte[] b => Encoding.UTF8.GetString(b).TrimEnd('\0'),
        _ => null,
    };

    private static long? AsLong(object? v) => v switch
    {
        long l => l,
        ulong u => (long)u,
        _ => null,
    };

    /// <summary>Minimal MessagePack decoder covering the types libretro-db writes.</summary>
    private sealed class MsgPackReader(byte[] data, int start)
    {
        public int Position { get; private set; } = start;

        public object? Read()
        {
            var b = data[Position++];
            switch (b)
            {
                case <= 0x7f: return (long)b;
                case >= 0x80 and <= 0x8f: return ReadMap(b & 0x0f);
                case >= 0x90 and <= 0x9f: return ReadArray(b & 0x0f);
                case >= 0xa0 and <= 0xbf: return ReadString(b & 0x1f);
                case >= 0xe0: return (long)(sbyte)b;
            }

            return b switch
            {
                0xc0 => null,
                0xc2 => false,
                0xc3 => true,
                0xc4 => ReadBytes(U8()),
                0xc5 => ReadBytes(U16()),
                0xc6 => ReadBytes((int)U32()),
                0xcc => (long)U8(),
                0xcd => (long)U16(),
                0xce => (long)U32(),
                0xcf => U64(),
                0xd0 => (long)(sbyte)U8(),
                0xd1 => (long)(short)U16(),
                0xd2 => (long)(int)U32(),
                0xd3 => (long)U64(),
                0xd9 => ReadString(U8()),
                0xda => ReadString(U16()),
                0xdb => ReadString((int)U32()),
                0xdc => ReadArray(U16()),
                0xdd => ReadArray((int)U32()),
                0xde => ReadMap(U16()),
                0xdf => ReadMap((int)U32()),
                _ => throw new InvalidDataException($"Unsupported MessagePack type 0x{b:x2} at {Position - 1}"),
            };
        }

        private Dictionary<string, object?> ReadMap(int count)
        {
            var map = new Dictionary<string, object?>(count);
            for (var i = 0; i < count; i++)
            {
                var key = Read();
                var keyText = key as string ?? (key is byte[] kb ? Encoding.UTF8.GetString(kb) : key?.ToString() ?? "");
                map[keyText] = Read();
            }
            return map;
        }

        private object?[] ReadArray(int count)
        {
            var items = new object?[count];
            for (var i = 0; i < count; i++)
                items[i] = Read();
            return items;
        }

        private string ReadString(int length)
        {
            var s = Encoding.UTF8.GetString(data, Position, length);
            Position += length;
            return s;
        }

        private byte[] ReadBytes(int length)
        {
            var bytes = data.AsSpan(Position, length).ToArray();
            Position += length;
            return bytes;
        }

        private int U8() => data[Position++];

        private int U16()
        {
            var v = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(Position));
            Position += 2;
            return v;
        }

        private uint U32()
        {
            var v = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(Position));
            Position += 4;
            return v;
        }

        private ulong U64()
        {
            var v = BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(Position));
            Position += 8;
            return v;
        }
    }
}
