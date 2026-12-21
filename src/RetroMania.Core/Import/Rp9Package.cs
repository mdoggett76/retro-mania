using System.IO.Compression;
using System.Xml.Linq;

namespace RetroMania.Core.Import;

/// <summary>Metadata read from a Cloanto RP9 package's rp9-manifest.xml.</summary>
public sealed record Rp9Info(string PlatformId, string? Title, int? Year, string? Publisher, string? Genre, string? Type, string? Description, string? System = null);

public static class Rp9Package
{
    public static Rp9Info? Read(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var manifest = zip.GetEntry("rp9-manifest.xml");
            if (manifest is null)
                return null;
            using var stream = manifest.Open();
            var doc = XDocument.Load(stream);
            XNamespace ns = "http://www.retroplatform.com";
            var desc = doc.Root?.Element(ns + "application")?.Element(ns + "description");
            var system = doc.Root?.Element(ns + "application")?.Element(ns + "configuration")?.Element(ns + "system")?.Value ?? "";

            var platform = system.StartsWith("c-", StringComparison.OrdinalIgnoreCase) ? "c64" : "amiga";
            var publisher = desc?.Elements(ns + "entity")
                .Where(e => (string?)e.Attribute("type") == "publisher")
                .OrderBy(e => (int?)e.Attribute("priority") ?? 99)
                .Select(e => e.Value)
                .FirstOrDefault();
            var text = desc?.Elements(ns + "text")
                .FirstOrDefault(e => ((string?)e.Attribute("language") ?? "en") == "en")?.Value;

            return new Rp9Info(
                platform,
                desc?.Element(ns + "title")?.Value,
                int.TryParse(desc?.Element(ns + "year")?.Value, out var y) ? y : null,
                publisher,
                desc?.Element(ns + "genre")?.Value,
                desc?.Element(ns + "type")?.Value,
                text,
                system.Length > 0 ? system : null);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
