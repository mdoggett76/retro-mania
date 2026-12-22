using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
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

    /// <summary>Raised by the panel's own close button.</summary>
    public event EventHandler? CloseRequested;

    public void FocusQuestion() => QuestionBox.Focus();

    private void Close_Click(object? sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
}
