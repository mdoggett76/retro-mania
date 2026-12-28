using System;
using Avalonia.Controls;
using Avalonia.Threading;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views;

/// <summary>The Virtual Assistant: a chat panel with a question box and the answers so far, each with games to click.</summary>
public partial class AssistantPanel : UserControl
{
    public AssistantPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is AskViewModel vm)
                vm.Answered += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    Scroller.ScrollToEnd();
                    QuestionBox.Focus();
                }, DispatcherPriority.Background);
        };
    }

    /// <summary>Puts the typing cursor in the question box, once the panel is on screen and can take it.</summary>
    public void FocusQuestion() => Dispatcher.UIThread.Post(() => QuestionBox.Focus(), DispatcherPriority.Loaded);
}
