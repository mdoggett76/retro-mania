using RetroMania.App.ViewModels;

namespace RetroMania.Tests;

public class MainViewModelTests
{
    [Fact]
    public void Starts_on_all_sorted_by_name()
    {
        var vm = new MainViewModel();

        Assert.Equal("SHOW ALL INSTALLED GAMES", vm.SelectedSection?.Name);
        Assert.Equal("All Installed Games", vm.SelectedSection?.Title);
        Assert.Equal("A–Z", vm.SelectedSort?.Name);
        Assert.Null(vm.SelectedPlatform);
        Assert.Equal("dev build", vm.VersionText);
    }

    [Fact]
    public void Column_count_is_clamped()
    {
        var vm = new MainViewModel();

        vm.SetColumns(1);
        Assert.Equal(2, vm.Columns);
        vm.SetColumns(40);
        Assert.Equal(12, vm.Columns);
    }
}
