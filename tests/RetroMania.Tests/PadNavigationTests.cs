using RetroMania.App.Services;

namespace RetroMania.Tests;

public class PadNavigationTests
{
    [Theory]
    [InlineData(PadButton.Up, PadAction.Previous)]
    [InlineData(PadButton.Down, PadAction.Next)]
    [InlineData(PadButton.Left, PadAction.Left)]
    [InlineData(PadButton.Right, PadAction.Right)]
    [InlineData(PadButton.A, PadAction.Activate)]
    [InlineData(PadButton.B, PadAction.Cancel)]
    [InlineData(PadButton.Back, PadAction.Cancel)]
    [InlineData(PadButton.LeftShoulder, PadAction.PagePrevious)]
    [InlineData(PadButton.RightShoulder, PadAction.PageNext)]
    [InlineData(PadButton.Start, PadAction.PageNext)]
    [InlineData(PadButton.X, PadAction.None)]
    public void Each_pad_button_has_one_job_in_a_window(PadButton button, PadAction action) =>
        Assert.Equal(action, PadNavigation.ActionFor(button));

    [Fact]
    public void Without_controllers_no_pad_is_reported() => Assert.False(PadNavigation.AnyPad && PadNavigation.Controllers is null);
}
