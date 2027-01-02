using RetroMania.Core.Data;

namespace RetroMania.Core.Metadata;

/// <summary>
/// Which of a game's pictures and videos the game display shows: one as the main picture, the first kind the
/// game has in the user's order, and the other pictures as a row of thumbnails under it, in their own order.
/// </summary>
public static class MediaDisplay
{
    /// <summary>The main picture: the video, then what the game looks like, then its box.</summary>
    public static SourceOrder DefaultMain { get; } = new(
        [MediaType.Video, MediaType.Snap, MediaType.Title, MediaType.BoxFront, MediaType.Fanart, MediaType.BoxBack, MediaType.Logo]);

    /// <summary>The thumbnails: pictures only, the box first.</summary>
    public static SourceOrder DefaultThumbs { get; } = new(
        [MediaType.BoxFront, MediaType.BoxBack, MediaType.Title, MediaType.Snap, MediaType.Fanart, MediaType.Logo]);

    public static SourceOrder ParseMain(string? text) => SourceOrder.Parse(text, DefaultMain, _ => true);

    public static SourceOrder ParseThumbs(string? text) => SourceOrder.Parse(text, DefaultThumbs, _ => true);

    /// <summary>True for the kinds that fill the picture (screenshots, fan art, video); a box or a logo is shown whole.</summary>
    public static bool Fills(string type) => type is MediaType.Snap or MediaType.Title or MediaType.Fanart or MediaType.Video;

    /// <summary>What to show for a game: the main picture or video, and the thumbnails under it.</summary>
    public sealed record Choice(MediaRecord? Main, IReadOnlyList<MediaRecord> Thumbs);

    /// <summary>
    /// The main picture is the first ticked kind in <paramref name="main"/> the game has. A game with none of
    /// those still shows something: its first thumbnail. The thumbnails are the game's other pictures of the
    /// kinds ticked in <paramref name="thumbs"/>, in that order; a video is never a thumbnail.
    /// </summary>
    public static Choice Choose(IReadOnlyList<MediaRecord> media, SourceOrder main, SourceOrder thumbs)
    {
        var pictures = media
            .Where(m => m.Type != MediaType.Video && thumbs.Uses(m.Type))
            .OrderBy(m => thumbs.Rank(m.Type))
            .ToList();
        var first = media.Where(m => main.Uses(m.Type)).OrderBy(m => main.Rank(m.Type)).FirstOrDefault() ?? pictures.FirstOrDefault();
        return new Choice(first, pictures.Where(m => !ReferenceEquals(m, first)).ToList());
    }
}
