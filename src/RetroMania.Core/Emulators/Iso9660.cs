using System.Buffers.Binary;
using System.Text;

namespace RetroMania.Core.Emulators;

/// <summary>Just enough ISO 9660 to read a small file from a disc image's root directory.</summary>
public static class Iso9660
{
    private const int Sector = 2048;

    public static byte[]? ReadRootFile(Stream disc, string name, int maxBytes)
    {
        var pvd = new byte[Sector];
        disc.Position = 16L * Sector;
        if (disc.Read(pvd) != Sector || pvd[0] != 1 || Encoding.ASCII.GetString(pvd, 1, 5) != "CD001")
            return null;
        // The root directory record sits at offset 156 of the primary volume descriptor.
        var rootLba = BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(156 + 2));
        var rootSize = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(156 + 10)), 64 * Sector);
        var dir = new byte[rootSize];
        disc.Position = rootLba * (long)Sector;
        if (disc.Read(dir) != rootSize)
            return null;
        var pos = 0;
        while (pos < rootSize)
        {
            int len = dir[pos];
            if (len == 0)
            {
                pos = (pos / Sector + 1) * Sector; // records never cross a sector boundary
                continue;
            }
            var nameLen = dir[pos + 32];
            var entry = Encoding.ASCII.GetString(dir, pos + 33, nameLen);
            if (entry.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                var lba = BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(pos + 2));
                var size = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(pos + 10)), (uint)maxBytes);
                var data = new byte[size];
                disc.Position = lba * (long)Sector;
                return disc.Read(data) == size ? data : null;
            }
            pos += len;
        }
        return null;
    }
}
