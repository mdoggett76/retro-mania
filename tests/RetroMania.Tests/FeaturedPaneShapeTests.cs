using RetroMania.App.Views.Panes;

namespace RetroMania.Tests;

public class FeaturedPaneShapeTests
{
    [Theory]
    // Play and five icon buttons need 392 across.
    [InlineData(1164, 392, true, FeaturedPane.Shape.Wide)]
    // At this width the full-size shape would leave the buttons 312: the smaller picture and side column make room.
    [InlineData(1064, 392, true, FeaturedPane.Shape.Compact)]
    // One more button (a game with several versions) needs the smaller shape sooner.
    [InlineData(1164, 448, true, FeaturedPane.Shape.Compact)]
    // Too narrow for the side column at all: it is dropped rather than drawn over.
    [InlineData(940, 392, true, FeaturedPane.Shape.Narrow)]
    // Without a side column the full-size shape has room.
    [InlineData(1064, 392, false, FeaturedPane.Shape.Wide)]
    [InlineData(700, 392, true, FeaturedPane.Shape.Upright)]
    public void The_shape_leaves_room_for_the_buttons(double width, double details, bool side, FeaturedPane.Shape expected) =>
        Assert.Equal(expected, FeaturedPane.ShapeFor(width, details, side));
}
