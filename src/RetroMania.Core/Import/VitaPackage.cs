using System.IO.Compression;
using System.Text.RegularExpressions;

namespace RetroMania.Core.Import;

/// <summary>
/// A PlayStation Vita game as it is kept on a PC: a .zip or .vpk holding the game's folder
/// (app\PCSE00965\…, PCSE00965\… or the files themselves) with its details in sce_sys\param.sfo.
/// </summary>
/// <param name="Category">"gd" for a game, "gp" for an update, "ac" for add-on content.</param>
/// <param name="Folder">Where the game's files start inside the archive, ending with a slash, or empty.</param>
public sealed partial record VitaPackage(string TitleId, string Title, string Category, string Folder)
{
    /// <summary>A game Vita3K can start; updates and add-ons are not.</summary>
    public bool IsGame => Category.Length == 0 || Category.StartsWith("gd", StringComparison.OrdinalIgnoreCase);

    /// <summary>The region a game was sold in, from the first letters of its id.</summary>
    public string? Region => TitleId.Length < 4 ? null : TitleId[..4].ToUpperInvariant() switch
    {
        "PCSA" or "PCSE" => "USA",
        "PCSB" or "PCSF" => "Europe",
        "PCSC" or "PCSG" => "Japan",
        "PCSD" or "PCSH" => "Asia",
        _ => null,
    };

    /// <summary>Reads the details from an archive; null when it is not a Vita package.</summary>
    public static VitaPackage? Read(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            // The game's own param.sfo sits nearest the top; add-ons keep theirs deeper.
            var entry = zip.Entries
                .Where(e => e.Length is > 0 and < 1 << 20 && Sfo().IsMatch(e.FullName.Replace('\\', '/')))
                .OrderBy(e => e.FullName.Length)
                .FirstOrDefault();
            if (entry is null)
                return null;
            using var s = entry.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            if (GameFolders.ParseSfo(ms.ToArray()) is not { } sfo || sfo.GetValueOrDefault("TITLE_ID") is not { Length: > 0 } id || !TitleIdShape().IsMatch(id))
                return null;
            var full = entry.FullName.Replace('\\', '/');
            var folder = full[..^"sce_sys/param.sfo".Length];
            var title = sfo.GetValueOrDefault("TITLE") is { Length: > 0 } t ? t : sfo.GetValueOrDefault("STITLE") ?? "";
            title = Spaces().Replace(title.Replace("®", "").Replace("™", "").Replace("©", ""), " ").Trim();
            return new VitaPackage(id, title, sfo.GetValueOrDefault("CATEGORY") ?? "", folder);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>A picture the game carries (icon0.png is its icon, pic0.png its background); null when it has none.</summary>
    public static byte[]? Picture(string path, VitaPackage package, string name)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var wanted = package.Folder + "sce_sys/" + name;
            var entry = zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/').Equals(wanted, StringComparison.OrdinalIgnoreCase));
            if (entry is null || entry.Length is 0 or > 16 << 20)
                return null;
            using var s = entry.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    // param.sfo at the top, or up to three folders down: "app/PCSE00965/sce_sys/param.sfo", "addcont/PCSE00965/NAME/sce_sys/param.sfo".
    [GeneratedRegex(@"^(?:[^/]+/){0,3}sce_sys/param\.sfo$", RegexOptions.IgnoreCase)]
    private static partial Regex Sfo();

    [GeneratedRegex(@"^[A-Z]{4}\d{5}$")]
    private static partial Regex TitleIdShape();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
