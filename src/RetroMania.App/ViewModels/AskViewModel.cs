using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Ai;
using RetroMania.Core.Lists;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

/// <summary>One question and its answer: what was said, and the games from the library that answer it.</summary>
public sealed class AskEntry(string question, string answer, IReadOnlyList<GameTileViewModel> games, bool isError)
{
    public string Question { get; } = question;
    public string Answer { get; } = answer;
    public IReadOnlyList<GameTileViewModel> Games { get; } = games;
    public bool HasGames => Games.Count > 0;
    public bool IsError { get; } = isError;
}

/// <summary>
/// The Virtual Assistant: questions about the user's own collection in plain words. The AI turns a question into
/// search rules and Retro Mania finds the games, so every game in an answer is one the user has.
/// </summary>
public partial class AskViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly Action<GameTileViewModel> _open;
    private CancellationTokenSource? _asking;

    /// <summary>The questions answered so far, so the next can follow on from them ("and which of those...").</summary>
    private readonly List<AskTurn> _history = [];

    public AskViewModel(AppServices services, Action<GameTileViewModel> open)
    {
        _services = services;
        _open = open;
        RefreshEngine();
    }

    /// <summary>Names the AI engine in use; called each time the panel opens, as Settings may have changed it.</summary>
    public void RefreshEngine() => Engine = "Answered by " + _services.AiJson().Name + ". Change it in Settings, AI Engine.";

    public ObservableCollection<AskEntry> Entries { get; } = [];

    public IReadOnlyList<string> Suggestions => Ideas;

    /// <summary>Questions to start from, here and in Big Screen where there may be no keyboard to type one.</summary>
    public static IReadOnlyList<string> Ideas { get; } =
    [
        "What should I play tonight?",
        "What are my most played games?",
        "Which platform games haven't I played yet?",
        "How many racing games do I have?",
        "Two player games from the 90s",
        "Which of my Amiga games need AGA?",
    ];

    [ObservableProperty]
    public partial string Engine { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskCommand))]
    public partial string Question { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskCommand))]
    [NotifyPropertyChangedFor(nameof(ShowSuggestions))]
    public partial bool Busy { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    public bool ShowSuggestions => Entries.Count == 0 && !Busy;

    /// <summary>Raised after an answer is added, so the view can scroll to it.</summary>
    public event EventHandler? Answered;

    private bool CanAsk() => !Busy && !string.IsNullOrWhiteSpace(Question);

    [RelayCommand]
    private Task Suggest(string? question)
    {
        if (Busy || string.IsNullOrWhiteSpace(question))
            return Task.CompletedTask;
        Question = question;
        return AskAsync();
    }

    [RelayCommand(CanExecute = nameof(CanAsk))]
    private async Task AskAsync()
    {
        var question = Question.Trim();
        Busy = true;
        Status = "Thinking…";
        _asking = new CancellationTokenSource();
        try
        {
            var ai = _services.AiJson();
            AiUsage.Begin(AiUsage.Assistant);
            var context = await Task.Run(_services.ListContext);
            var answer = await LibraryAsk.AskAsync(ai, _services.Db, question, context, _history, _asking.Token);
            if (answer.Turn is { } turn)
                _history.Add(turn);
            var tiles = answer.Games.Select(g => new GameTileViewModel(g, PlatformCatalog.Find(g.PlatformId), _services.IsAvailable(g))).ToList();
            Entries.Add(new AskEntry(question, answer.Text, tiles, false));
            Question = "";
        }
        catch (AiChatException e)
        {
            Entries.Add(new AskEntry(question, e.Message, [], true));
        }
        catch (ListWriterException e)
        {
            Entries.Add(new AskEntry(question, e.Message, [], true));
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            Busy = false;
            Status = "";
            OnPropertyChanged(nameof(ShowSuggestions));
            OnPropertyChanged(nameof(HasEntries));
            Answered?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool HasEntries => Entries.Count > 0;

    /// <summary>Forgets the conversation: the next question starts afresh.</summary>
    [RelayCommand]
    private void StartAgain()
    {
        if (Busy)
            return;
        _history.Clear();
        Entries.Clear();
        OnPropertyChanged(nameof(ShowSuggestions));
        OnPropertyChanged(nameof(HasEntries));
    }

    [RelayCommand]
    private void Open(GameTileViewModel? game)
    {
        if (game is not null)
            _open(game);
    }

    public void Cancel() => _asking?.Cancel();
}
