using System.Text;
using RetroMania.Core.Import;

namespace RetroMania.Tests;

public class RdbTests
{
    [Fact]
    public void Reads_libretro_rdb_records()
    {
        // RARCHDB header, offset, then one map {name, crc, releaseyear}, then nil.
        var ms = new MemoryStream();
        ms.Write("RARCHDB\0"u8);
        ms.Write(new byte[8]);
        ms.WriteByte(0x83);
        WriteStr(ms, "name");
        WriteStr(ms, "Mega Game (Europe)");
        WriteStr(ms, "crc");
        ms.WriteByte(0xc4);
        ms.WriteByte(4);
        ms.Write([0xDE, 0xAD, 0xBE, 0xEF]);
        WriteStr(ms, "releaseyear");
        ms.WriteByte(0xcd);
        ms.Write([0x07, 0xC7]); // 1991
        ms.WriteByte(0xc0);

        using var tmp = new TempDir();
        var path = tmp.Write("test.rdb", ms.ToArray());
        var entry = Assert.Single(LibretroRdb.Read(path));

        Assert.Equal("Mega Game (Europe)", entry.Name);
        Assert.Equal(0xDEADBEEFu, entry.Crc32);
        Assert.Equal(1991, entry.Year);
    }

    private static void WriteStr(Stream s, string text)
    {
        var b = Encoding.UTF8.GetBytes(text);
        s.WriteByte((byte)(0xa0 | b.Length));
        s.Write(b);
    }
}
