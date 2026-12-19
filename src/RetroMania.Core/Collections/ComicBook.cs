using SharpCompress.Archives;

namespace RetroMania.Core.Collections;

/// <summary>
/// A scanned magazine or book kept as a comic-book archive (.cbz, .cbr, .cb7): a zip, rar or 7z of page pictures.
/// Pages are read in name order, which is how these archives are made.
/// </summary>
public sealed class ComicBook : IDisposable
{
    private static readonly string[] PageExtensions = [".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp"];

    private readonly IArchive _archive;
    private readonly List<IArchiveEntry> _pages;
    private readonly object _gate = new();

    private ComicBook(IArchive archive, List<IArchiveEntry> pages)
    {
        _archive = archive;
        _pages = pages;
    }

    public static bool IsComicBook(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".cbz" or ".cbr" or ".cb7";

    /// <summary>Opens the archive. Throws <see cref="IOException"/> when it can't be read as one.</summary>
    public static ComicBook Open(string path)
    {
        try
        {
            var archive = ArchiveFactory.Open(path);
            var pages = archive.Entries
                .Where(e => !e.IsDirectory && e.Key is { } key && PageExtensions.Contains(Path.GetExtension(key).ToLowerInvariant())
                            && !Path.GetFileName(key).StartsWith('.'))
                .OrderBy(e => e.Key, NaturalOrder.Instance)
                .ToList();
            return new ComicBook(archive, pages);
        }
        catch (Exception e) when (e is InvalidOperationException or SharpCompress.Common.SharpCompressException or InvalidDataException)
        {
            throw new IOException($"{Path.GetFileName(path)} can't be opened: {e.Message}", e);
        }
    }

    public int PageCount => _pages.Count;

    /// <summary>The picture of a page (counted from 0), as the bytes of its image file.</summary>
    public byte[] ReadPage(int index)
    {
        lock (_gate)
        {
            try
            {
                using var stream = _pages[index].OpenEntryStream();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                return memory.ToArray();
            }
            catch (Exception e) when (e is InvalidOperationException or SharpCompress.Common.SharpCompressException or InvalidDataException)
            {
                throw new IOException($"Page {index + 1} can't be read: {e.Message}", e);
            }
        }
    }

    /// <summary>The first page of an archive, for its cover. Null when it has no pages or can't be read.</summary>
    public static byte[]? Cover(string path)
    {
        try
        {
            using var book = Open(path);
            return book.PageCount > 0 ? book.ReadPage(0) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public void Dispose() => _archive.Dispose();

    /// <summary>Orders names so that "2" comes before "10".</summary>
    public static IComparer<string?> ByNumber => NaturalOrder.Instance;

    /// <summary>Orders names so that "page 2" comes before "page 10".</summary>
    private sealed class NaturalOrder : IComparer<string?>
    {
        public static readonly NaturalOrder Instance = new();

        public int Compare(string? a, string? b)
        {
            a ??= "";
            b ??= "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i]))
                        i++;
                    while (j < b.Length && char.IsDigit(b[j]))
                        j++;
                    var na = a.AsSpan(si, i - si).TrimStart('0');
                    var nb = b.AsSpan(sj, j - sj).TrimStart('0');
                    if (na.Length != nb.Length)
                        return na.Length - nb.Length;
                    var c = na.CompareTo(nb, StringComparison.Ordinal);
                    if (c != 0)
                        return c;
                }
                else
                {
                    var c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                    if (c != 0)
                        return c;
                    i++;
                    j++;
                }
            }
            return (a.Length - i) - (b.Length - j);
        }
    }
}
