using System;
using Avalonia.Controls;
using Avalonia.Threading;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views;

/// <summary>Ask the Library: a question box and the answers so far, each with games to click.</summary>
public partial class AskWindow : Window
{
    public AskWindow()
    {
        InitializeComponent();
        Opened += (_, _) => QuestionBox.Focus();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is AskViewModel vm)
                vm.Answered += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    Scroller.ScrollToEnd();
                    QuestionBox.Focus();
                }, DispatcherPriority.Background);
        };
        Closed += (_, _) => (DataContext as AskViewModel)?.Cancel();
    }
}
