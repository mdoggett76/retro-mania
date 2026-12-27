using System;
using Avalonia.Controls;
using Avalonia.Threading;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views.Panes;

public partial class StatusBarPane : UserControl
{
    // While the small window is open its figures are read again every couple of seconds.
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(2) };

    public StatusBarPane()
    {
        InitializeComponent();
        _refresh.Tick += (_, _) => Refresh();
        if (WorkButton.Flyout is { } flyout)
        {
            flyout.Opened += (_, _) =>
            {
                Refresh();
                _refresh.Start();
            };
            flyout.Closed += (_, _) => _refresh.Stop();
        }
    }

    private async void Refresh()
    {
        if (DataContext is MainViewModel vm)
            await vm.RefreshWorkAsync();
    }
}
