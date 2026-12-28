using System.Globalization;
using System.Xml;

namespace RetroMania.Core.Mame;

/// <summary>Streams the machine list from <c>mame -listxml</c> (300 MB for MAME 0.289) without loading it all.</summary>
public static class MameXml
{
    public static IEnumerable<MameMachine> Read(Stream xml)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreWhitespace = true, IgnoreComments = true };
        using var r = XmlReader.Create(xml, settings);
        MameMachine? m = null;
        // ReadElementContentAsString leaves the reader on the next node, which must not be skipped.
        var positioned = false;
        while (positioned || r.Read())
        {
            positioned = false;
            if (r.NodeType == XmlNodeType.EndElement && r.Name == "machine" && m is not null)
            {
                yield return m;
                m = null;
                continue;
            }
            if (r.NodeType != XmlNodeType.Element)
                continue;
            switch (r.Name)
            {
                case "machine":
                    m = new MameMachine
                    {
                        Name = r.GetAttribute("name") ?? "",
                        CloneOf = r.GetAttribute("cloneof"),
                        RomOf = r.GetAttribute("romof"),
                        SourceFile = r.GetAttribute("sourcefile"),
                        SampleOf = r.GetAttribute("sampleof"),
                        IsBios = r.GetAttribute("isbios") == "yes",
                        IsDevice = r.GetAttribute("isdevice") == "yes",
                        IsMechanical = r.GetAttribute("ismechanical") == "yes",
                        Runnable = r.GetAttribute("runnable") != "no",
                    };
                    if (r.IsEmptyElement)
                    {
                        yield return m;
                        m = null;
                    }
                    break;
                case "description" when m is not null:
                    m.Description = r.ReadElementContentAsString();
                    positioned = true;
                    break;
                case "year" when m is not null:
                    m.Year = r.ReadElementContentAsString();
                    positioned = true;
                    break;
                case "manufacturer" when m is not null:
                    m.Manufacturer = r.ReadElementContentAsString();
                    positioned = true;
                    break;
                case "rom" when m is not null:
                    m.Roms.Add(new MameRom(
                        r.GetAttribute("name") ?? "",
                        long.TryParse(r.GetAttribute("size"), NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size : 0,
                        r.GetAttribute("crc")?.ToLowerInvariant(),
                        r.GetAttribute("merge"),
                        r.GetAttribute("status") == "nodump"));
                    break;
                case "disk" when m is not null:
                    m.Disks.Add(new MameDisk(r.GetAttribute("name") ?? "", r.GetAttribute("sha1"), r.GetAttribute("merge"), r.GetAttribute("status") == "nodump"));
                    break;
                case "sample" when m is not null:
                    if (r.GetAttribute("name") is { Length: > 0 } sample)
                        m.Samples.Add(sample);
                    break;
                case "device_ref" when m is not null:
                    if (r.GetAttribute("name") is { } dev)
                        m.DeviceRefs.Add(dev);
                    break;
                case "display" when m is not null:
                    if (r.GetAttribute("rotate") is "90" or "270")
                        m.IsVertical = true;
                    if (r.GetAttribute("type") is "raster" or "vector")
                        m.Screens++;
                    break;
                case "input" when m is not null:
                    if (int.TryParse(r.GetAttribute("players"), NumberStyles.None, CultureInfo.InvariantCulture, out var players))
                        m.Players = players;
                    break;
                case "control" when m is not null:
                    if (r.GetAttribute("type") is { } type && r.GetAttribute("player") is null or "1")
                        m.Controls = m.Controls is null ? type : m.Controls.Split(',').Contains(type) ? m.Controls : m.Controls + "," + type;
                    break;
                case "driver" when m is not null:
                    m.Status = r.GetAttribute("status");
                    break;
            }
        }
    }

    /// <summary>catver.ini's [Category] section: set name → category.</summary>
    public static Dictionary<string, string> ReadCatver(TextReader ini)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var inCategory = false;
        while (ini.ReadLine() is { } line)
        {
            if (line.StartsWith('['))
            {
                inCategory = line.Trim() == "[Category]";
                continue;
            }
            if (!inCategory)
                continue;
            var eq = line.IndexOf('=');
            if (eq > 0)
                result[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return result;
    }
}
