using System.Security.Cryptography;
using RetroMania.Core.Data;
using RetroMania.Core.Library;
using SkiaSharp;

namespace RetroMania.Core.Metadata;

/// <summary>
/// Saves downloaded artwork as WebP: full size under media\&lt;platform&gt;\&lt;type&gt;\ and a 300 px
/// thumbnail under thumbs\ for the grid. Paths are stored relative to the data folder.
/// </summary>
public sealed class ImageStore(AppPaths paths)
{
    public const int ThumbWidth = 300;
    private const int MaxSide = 1600;

    /// <summary>Decodes and stores an image. Returns null when the bytes aren't a picture.</summary>
    public MediaRecord? Save(byte[] bytes, string platformId, string type, string source)
    {
        // SKBitmap.Decode throws rather than returning null for bytes that aren't a picture (an HTML error page, say).
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null)
            return null;
        using var original = SKBitmap.Decode(codec);
        if (original is null || original.Width < 8 || original.Height < 8)
            return null;

        var hash = Convert.ToHexStringLower(SHA1.HashData(bytes))[..20];
        var fileRel = Path.Combine("media", platformId, type, hash + ".webp");
        var thumbRel = Path.Combine("thumbs", hash + ".webp");

        var file = Path.Combine(paths.DataFolder, fileRel);
        if (!File.Exists(file))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var full = Fit(original, MaxSide, MaxSide);
            WriteWebp(full ?? original, file, 88);
        }

        var thumb = Path.Combine(paths.DataFolder, thumbRel);
        if (!File.Exists(thumb))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(thumb)!);
            using var small = Fit(original, ThumbWidth, ThumbWidth * 3);
            WriteWebp(small ?? original, thumb, 82);
        }

        return new MediaRecord
        {
            Type = type,
            File = fileRel,
            Thumb = thumbRel,
            Source = source,
            Width = original.Width,
            Height = original.Height,
        };
    }

    /// <summary>The kinds of video a game can be given by hand: the ones the player shows.</summary>
    public static readonly IReadOnlyList<string> VideoExtensions = [".mp4", ".m4v", ".mkv", ".webm", ".avi", ".mov", ".mpg", ".wmv"];

    /// <summary>Copies a video the user chose into media\&lt;platform&gt;\video\. Returns null when it isn't a video file.</summary>
    public MediaRecord? SaveVideo(string path, string platformId, string source)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (!VideoExtensions.Contains(ext) || !File.Exists(path))
            return null;
        string hash;
        using (var stream = File.OpenRead(path))
            hash = Convert.ToHexStringLower(SHA1.HashData(stream))[..20];
        var relative = Path.Combine("media", platformId, MediaType.Video, hash + ext);
        var file = Path.Combine(paths.DataFolder, relative);
        if (!File.Exists(file))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.Copy(path, file);
        }
        return new MediaRecord { Type = MediaType.Video, File = relative, Source = source };
    }

    public string FullPath(string relative) => Path.Combine(paths.DataFolder, relative);

    /// <summary>A smaller copy that fits the box, or null when the image already fits.</summary>
    private static SKBitmap? Fit(SKBitmap source, int maxWidth, int maxHeight)
    {
        var scale = Math.Min((double)maxWidth / source.Width, (double)maxHeight / source.Height);
        if (scale >= 1)
            return null;
        var info = new SKImageInfo(Math.Max(1, (int)Math.Round(source.Width * scale)), Math.Max(1, (int)Math.Round(source.Height * scale)));
        return source.Resize(info, new SKSamplingOptions(SKCubicResampler.Mitchell));
    }

    private static void WriteWebp(SKBitmap bitmap, string path, int quality)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Webp, quality);
        // Two games can share a picture, so write to a private temp file and keep whichever copy lands first.
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        using (var fs = File.Create(temp))
            data.SaveTo(fs);
        try
        {
            File.Move(temp, path, overwrite: false);
        }
        catch (IOException) when (File.Exists(path))
        {
            File.Delete(temp);
        }
    }
}
