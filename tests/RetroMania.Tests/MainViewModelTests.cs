using RetroMania.App.ViewModels;

namespace RetroMania.Tests;

public class MainViewModelTests
{
    [Fact]
    public void Starts_on_first_platform_and_home_section()
    {
        var vm = new MainViewModel();

        Assert.Equal("Arcade", vm.PageTitle);
        Assert.Equal("Home", vm.SelectedSection);
        Assert.Equal("All", vm.SelectedFilter);
        Assert.NotEmpty(vm.Games);
    }

    [Fact]
    public void Page_title_follows_selected_platform()
    {
        var vm = new MainViewModel();
        var raised = false;
        vm.PropertyChanged += (_, e) => raised |= e.PropertyName == nameof(MainViewModel.PageTitle);

        vm.SelectedPlatform = vm.Platforms[3];

        Assert.True(raised);
        Assert.Equal("Mega Drive", vm.PageTitle);
    }

    [Fact]
    public void Dev_build_has_no_update_service()
    {
        var vm = new MainViewModel();

        Assert.Equal("dev build", vm.VersionText);
        Assert.Null(vm.UpdateVersion);
    }
}
