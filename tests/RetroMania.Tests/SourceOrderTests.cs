using RetroMania.App.ViewModels;
using RetroMania.App.Views;
using RetroMania.Core.Metadata;

namespace RetroMania.Tests;

public class SourceOrderTests
{
    [Fact]
    public void The_usual_orders_put_the_users_folders_first_for_media_and_the_databases_first_for_info()
    {
        Assert.Equal(["local", "databases", "web", "ai"], SourceOrder.DefaultMedia.Enabled);
        Assert.Equal(["databases", "ai", "web"], SourceOrder.DefaultInfo.Enabled);
        Assert.DoesNotContain(SourceKind.Local, SourceOrder.DefaultInfo.Order);
        Assert.Equal(["Local library", "ScreenScraper / IGDB", "Web search", "AI"], SourceOrder.DefaultMedia.Order.Select(SourceKind.NameOf));
    }

    [Fact]
    public void An_order_is_stored_as_text_and_read_back_with_its_ticks()
    {
        var order = new SourceOrder([SourceKind.Web, SourceKind.Local, SourceKind.Ai, SourceKind.Databases], [SourceKind.Web, SourceKind.Databases]);
        Assert.Equal("web,-local,-ai,databases", order.Text);

        var back = SourceOrder.Parse(order.Text, SourceOrder.DefaultMedia, _ => true);
        Assert.Equal(order.Order, back.Order);
        Assert.Equal(["web", "databases"], back.Enabled);
        Assert.Equal((0, 3, 1), (back.Rank(SourceKind.Web), back.Rank(SourceKind.Databases), back.Rank(SourceKind.Local)));
    }

    [Fact]
    public void With_nothing_stored_the_usual_order_takes_its_ticks_from_the_old_switches()
    {
        // As it was before the order: the databases on, the web search on, the AI's covers off.
        var media = SourceOrder.Parse(null, SourceOrder.DefaultMedia, kind => kind != SourceKind.Ai);
        Assert.Equal(SourceOrder.DefaultMedia.Order, media.Order);
        Assert.Equal(["local", "databases", "web"], media.Enabled);
    }

    [Fact]
    public void A_stored_order_that_is_damaged_or_from_an_older_version_is_put_right()
    {
        // A source that doesn't belong is dropped, one named twice counts once, and one left out joins at the end.
        var info = SourceOrder.Parse("web,local,web,nonsense,-databases", SourceOrder.DefaultInfo, kind => kind == SourceKind.Ai);
        Assert.Equal(["web", "databases", "ai"], info.Order);
        Assert.Equal(["web", "ai"], info.Enabled);
    }

    [Fact]
    public void A_saved_picture_or_description_ranks_by_the_source_it_came_from()
    {
        var media = SourceOrder.DefaultMedia;
        Assert.Equal(0, media.RankOfMedia(LocalMedia.SourceName));
        Assert.Equal(1, media.RankOfMedia(ScreenScraperClient.SourceName));
        Assert.Equal(1, media.RankOfMedia(LibretroThumbnails.SourceName));
        Assert.Equal(2, media.RankOfMedia(FallbackSources.Wikipedia));
        Assert.Equal(3, media.RankOfMedia(FallbackSources.Ai));
        // A store's own picture, or one the user chose, is from outside the order and beats them all.
        Assert.Equal(-1, media.RankOfMedia("GOG"));
        Assert.Equal(-1, media.RankOfMedia("you"));
        Assert.Equal(-1, SourceOrder.DefaultInfo.RankOfInfo(null));
        Assert.Equal(1, SourceOrder.DefaultInfo.RankOfInfo(FallbackSources.Ai));
    }

    [Fact]
    public void A_dragged_row_changes_places_as_the_pointer_passes_the_middle_of_its_neighbours()
    {
        double[] middles = [20, 60, 100, 140];
        Assert.Equal(3, SourceOrderList.PlaceFor(120, 3, middles));
        Assert.Equal(2, SourceOrderList.PlaceFor(90, 3, middles));
        Assert.Equal(1, SourceOrderList.PlaceFor(50, 3, middles));
        Assert.Equal(0, SourceOrderList.PlaceFor(-30, 3, middles));
        Assert.Equal(0, SourceOrderList.PlaceFor(55, 0, middles));
        Assert.Equal(2, SourceOrderList.PlaceFor(110, 0, middles));
        Assert.Equal(3, SourceOrderList.PlaceFor(900, 0, middles));
    }

    [Fact]
    public void The_list_in_settings_moves_rows_and_never_shows_a_source_ticked_that_cant_be_used()
    {
        var list = new SourceListViewModel(SourceOrder.DefaultMedia);
        var ai = list.Row(SourceKind.Ai)!;
        list.MoveUpCommand.Execute(ai);
        list.MoveUpCommand.Execute(ai);
        list.MoveUpCommand.Execute(ai);
        list.MoveUpCommand.Execute(ai);
        list.MoveDownCommand.Execute(list.Row(SourceKind.Local));
        Assert.Equal(["ai", "databases", "local", "web"], list.Order.Order);

        // No engine that makes pictures: the row is shown unticked and can't be ticked, but the wish is kept.
        ai.Available = false;
        Assert.False(ai.Ticked);
        ai.Ticked = true;
        Assert.True(ai.On);
        ai.Available = true;
        Assert.True(ai.Ticked);
        ai.Ticked = false;
        Assert.Equal(["databases", "local", "web"], list.Order.Enabled);
    }
}
