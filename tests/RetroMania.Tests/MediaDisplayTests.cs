using RetroMania.Core.Data;
using RetroMania.Core.Metadata;

namespace RetroMania.Tests;

public class MediaDisplayTests
{
    private static MediaRecord M(string type) => new() { Type = type, File = type + ".png" };

    [Fact]
    public void The_main_picture_is_the_first_kind_in_the_order_the_game_has_and_the_rest_are_thumbnails()
    {
        var media = new[] { M(MediaType.BoxFront), M(MediaType.Snap), M(MediaType.Video), M(MediaType.Logo) };

        var usual = MediaDisplay.Choose(media, MediaDisplay.DefaultMain, MediaDisplay.DefaultThumbs);
        Assert.Equal(MediaType.Video, usual.Main!.Type);
        Assert.Equal([MediaType.BoxFront, MediaType.Snap, MediaType.Logo], usual.Thumbs.Select(m => m.Type));

        // Box art first and the video unticked: the box is the main picture and is not repeated underneath.
        var boxFirst = MediaDisplay.ParseMain("boxfront,-video");
        var thumbs = MediaDisplay.ParseThumbs("logo,snap,-boxback");
        var chosen = MediaDisplay.Choose(media, boxFirst, thumbs);
        Assert.Equal(MediaType.BoxFront, chosen.Main!.Type);
        Assert.Equal([MediaType.Logo, MediaType.Snap], chosen.Thumbs.Select(m => m.Type));
        Assert.DoesNotContain(chosen.Thumbs, m => m.Type == MediaType.Video);
    }

    [Fact]
    public void A_game_with_none_of_the_ticked_main_kinds_still_shows_a_picture()
    {
        var main = MediaDisplay.ParseMain("video,-snap,-title,-boxfront,-fanart,-boxback,-logo");
        var chosen = MediaDisplay.Choose([M(MediaType.Snap), M(MediaType.BoxFront)], main, MediaDisplay.DefaultThumbs);
        Assert.Equal(MediaType.BoxFront, chosen.Main!.Type);
        Assert.Equal([MediaType.Snap], chosen.Thumbs.Select(m => m.Type));

        var none = MediaDisplay.Choose([], MediaDisplay.DefaultMain, MediaDisplay.DefaultThumbs);
        Assert.Null(none.Main);
        Assert.Empty(none.Thumbs);
    }

    [Fact]
    public void A_saved_order_keeps_its_ticks_and_gains_kinds_it_left_out()
    {
        var order = MediaDisplay.ParseThumbs("snap,-logo");
        Assert.Equal([MediaType.Snap, MediaType.Logo, MediaType.BoxFront, MediaType.BoxBack, MediaType.Title, MediaType.Fanart], order.Order);
        Assert.False(order.Uses(MediaType.Logo));
        Assert.DoesNotContain(MediaType.Video, order.Order);
        Assert.Equal(order.Text, MediaDisplay.ParseThumbs(order.Text).Text);
    }
}
