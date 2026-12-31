using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mania.Common.Ai;
using RetroMania.App.Services;
using RetroMania.Core.Ai;
using RetroMania.Core.Data;
using RetroMania.Core.Doctor;
using RetroMania.Core.Lists;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

/// <summary>One question and its answer: what was said, and the games from the library that answer it.</summary>
public partial class AskEntry(string question, string answer, IReadOnlyList<GameTileViewModel> games, bool isError) : ObservableObject
{
    public string Question { get; } = question;
    public string Answer { get; } = answer;
    public IReadOnlyList<GameTileViewModel> Games { get; } = games;
    public bool HasGames => Games.Count > 0;
    public bool IsError { get; } = isError;

    // ---------- A fix for a problem with a game ----------

    /// <summary>The fix this entry proposes, when it answers a problem with a game.</summary>
    public DoctorPlan? Plan { get; init; }

    public DoctorTarget? Target { get; init; }

    /// <summary>The changes in words, one to a line.</summary>
    public IReadOnlyList<string> Changes => Plan?.Changes.Select(c => c.Text).ToList() ?? [];

    public bool HasChanges => Changes.Count > 0;

    /// <summary>Things the user must do by hand.</summary>
    public IReadOnlyList<string> Steps => Plan?.Steps ?? [];

    public bool HasSteps => Steps.Count > 0;

    public string GameButton => "This game only";

    /// <summary>A question about a whole machine has no "this game": only the machine's button shows.</summary>
    public bool ShowGameButton => Target?.AllGames != true;

    public bool ShowMachineButton => CanWiden || Target?.AllGames == true;

    public string MachineButton => $"All {Target?.Platform.Name} games";

    public string EmulatorButton => "All RetroArch games";

    /// <summary>The fix can be given to the machine's other games: it changes more than which core the game uses.</summary>
    public bool CanWiden => Plan?.CanWiden == true;

    /// <summary>The fix is only RetroArch settings, so every game RetroArch runs can have it.</summary>
    public bool CanAllRetroArch => Plan?.OnlyRetroArch == true;

    /// <summary>The AI thought the cause wider than this one game.</summary>
    public string WideNote => Plan is { Wide: true, CanWiden: true }
        ? $"This looks like something that affects other {Target?.Platform.Name} games too."
        : "";

    public bool HasWideNote => WideNote.Length > 0;

    /// <summary>What applying or undoing came to.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutcome))]
    public partial string Outcome { get; set; } = "";

    public bool HasOutcome => Outcome.Length > 0;

    /// <summary>The buttons that apply the fix show until it is applied.</summary>
    [ObservableProperty]
    public partial bool CanApply { get; set; }

    [ObservableProperty]
    public partial bool CanUndo { get; set; }

    /// <summary>Earlier fixes reach this game and can be taken away.</summary>
    [ObservableProperty]
    public partial bool CanRemoveEarlier { get; set; }

    public DoctorUndo? Undo { get; set; }

    /// <summary>This entry as the next question about the same game is told about it.</summary>
    public DoctorTurn? Turn { get; set; }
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

    /// <summary>The game on the card in the main window, offered first when a problem names no game.</summary>
    public Func<GameRecord?>? Current { get; init; }

    /// <summary>Names the AI engine in use; called each time the panel opens, as Settings may have changed it.</summary>
    public void RefreshEngine()
    {
        Engine = "Answered by " + _services.AiJson().Name + ". Change it in Settings, AI Engine.";
        OnPropertyChanged(nameof(VoiceOn));
    }

    // ---------- Voice ----------

    /// <summary>Whether a voice is chosen in Settings: the microphone button shows.</summary>
    public bool VoiceOn => _services.Voice.Mode != VoiceMode.Off;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MicText))]
    public partial bool Listening { get; set; }

    public string MicText => Listening ? "Listening…" : "Speak";

    /// <summary>What listening came to when it wasn't a question: nothing heard, or why the microphone couldn't be used.</summary>
    [ObservableProperty]
    public partial string VoiceNote { get; set; } = "";

    /// <summary>Hears a question from the microphone and asks it. Pressed again while listening, it stops.</summary>
    [RelayCommand]
    private async Task Listen()
    {
        if (Listening)
        {
            _listening?.Cancel();
            return;
        }
        if (Busy || !VoiceOn)
            return;
        Listening = true;
        VoiceNote = "";
        var cts = _listening = new CancellationTokenSource();
        var words = "";
        try
        {
            words = await Task.Run(() => _services.Voice.ListenAsync(cts.Token), cts.Token);
            if (words.Length == 0)
                VoiceNote = "I didn't hear anything. Press Speak and ask again.";
        }
        catch (VoiceException e)
        {
            VoiceNote = e.Message;
        }
        catch (AiChatException e)
        {
            VoiceNote = e.Message;
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            Listening = false;
        }
        if (words.Length > 0)
        {
            Question = words;
            await AskAsync();
        }
    }

    private CancellationTokenSource? _listening;

    /// <summary>Stops listening and reading aloud: the panel has closed.</summary>
    public void Hush()
    {
        _listening?.Cancel();
        _services.Voice.StopSpeaking();
    }

    public ObservableCollection<AskEntry> Entries { get; } = [];

    public IReadOnlyList<string> Suggestions { get; } = [.. Ideas, "I'm having a problem with a game I played recently"];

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
        _services.Voice.StopSpeaking();
        Busy = true;
        Status = "Thinking…";
        _asking = new CancellationTokenSource();
        try
        {
            var ai = _services.AiJson();
            AiUsage.Begin(AiUsage.Assistant);
            var context = await Task.Run(_services.ListContext);
            if (_fixing is not null)
            {
                await DiagnoseAsync(ai, question, _asking.Token);
                return;
            }
            // Asked which game a problem is about, the user may type its name in place of clicking it.
            if (_pendingProblem is { } waiting && await Task.Run(() => LibraryAsk.FindNamed(_services.Db, question)) is { Count: > 0 } named)
            {
                if (named.Count == 1)
                {
                    _choices.Clear();
                    _pendingProblem = null;
                    SetFixing(_services.Launcher.Target(named[0]));
                    await DiagnoseAsync(ai, waiting, _asking.Token);
                    return;
                }
                await StartFixAsync(ai, waiting, question, _asking.Token);
                return;
            }
            var answer = await LibraryAsk.AskAsync(ai, _services.Db, question, context, _history, _asking.Token);
            if (answer.Problem is { } problem)
            {
                await StartFixAsync(ai, question, problem.Game, _asking.Token);
                return;
            }
            if (answer.Turn is { } turn)
                _history.Add(turn);
            var tiles = answer.Games.Select(g => new GameTileViewModel(g, PlatformCatalog.Find(g.PlatformId), _services.IsAvailable(g))).ToList();
            Entries.Add(new AskEntry(question, answer.Text, tiles, false));
            Question = "";
            _ = _services.Voice.SpeakAsync(answer.Text);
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

    // ---------- Problems with a game ----------

    /// <summary>The game whose problem is being worked on: questions go to the troubleshooter until it is put away.</summary>
    private DoctorTarget? _fixing;

    /// <summary>What has been said and tried about that game so far.</summary>
    private readonly List<DoctorTurn> _fixHistory = [];

    /// <summary>The problem as first described, waiting for the user to pick which game it is about.</summary>
    private string? _pendingProblem;

    /// <summary>The tiles shown to pick the game from: clicking one chooses it and does not go to it.</summary>
    private readonly HashSet<GameTileViewModel> _choices = [];

    public bool IsFixing => _fixing is not null;

    public string FixingText => _fixing is not { } t ? "" : t.AllGames ? $"Fixing: all {t.Platform.Name} games" : $"Fixing: {t.Game.Title} ({t.Platform.Name})";

    public string QuestionHint => IsFixing ? "Say what is wrong, or how you'd like it to look" : "Ask a question about your games";

    private void SetFixing(DoctorTarget? target)
    {
        _fixing = target;
        if (target is null)
        {
            _fixHistory.Clear();
            _pendingProblem = null;
            _choices.Clear();
        }
        OnPropertyChanged(nameof(IsFixing));
        OnPropertyChanged(nameof(FixingText));
        OnPropertyChanged(nameof(QuestionHint));
    }

    /// <summary>Stops working on the game's problem: the next question is about the library again.</summary>
    [RelayCommand]
    private void StopFixing()
    {
        if (!Busy)
            SetFixing(null);
    }

    private GameTileViewModel Tile(GameRecord g) => new(g, PlatformCatalog.Find(g.PlatformId), _services.IsAvailable(g));

    /// <summary>
    /// A question turned out to be a problem with a game. With one game named and owned, it is looked into at
    /// once; otherwise the user picks from the copies of the named game, or from the games they played last.
    /// </summary>
    private async Task StartFixAsync(IAiJson ai, string question, string? named, CancellationToken ct)
    {
        var db = _services.Db;
        var found = named is null ? [] : await Task.Run(() => LibraryAsk.FindNamed(db, named), ct);
        if (found.Count == 1)
        {
            SetFixing(_services.Launcher.Target(found[0]));
            await DiagnoseAsync(ai, question, ct);
            return;
        }
        // A question about a machine as a whole ("make Vita games look clearer") needs no game picked: one of
        // the machine's games stands for the rest, and the fix is offered for all of them.
        if (named is null && GameDoctor.MachineNamed(question) is { } machine
            && await Task.Run(() => db.QueryGames(new GameQuery(PlatformId: machine.Id, Limit: 1)), ct) is { Count: > 0 } any)
        {
            var played = await Task.Run(() => db.GetRecentlyPlayed(40).FirstOrDefault(g => g.PlatformId == machine.Id), ct);
            SetFixing(_services.Launcher.Target(played ?? any[0]) with { AllGames = true });
            await DiagnoseAsync(ai, question, ct);
            return;
        }
        var recent = found.Count > 1 ? found : await Task.Run(() => db.GetRecentlyPlayed(8), ct);
        // The game on the card is the likeliest "this game": it goes first, once.
        if (found.Count == 0 && Current?.Invoke() is { } shown && PlatformCatalog.Find(shown.PlatformId) is { IsReading: false })
            recent = [shown, .. recent.Where(g => g.Id != shown.Id).Take(7)];
        var tiles = recent.Select(Tile).ToList();
        _choices.Clear();
        foreach (var tile in tiles)
            _choices.Add(tile);
        _pendingProblem = question;
        var text = found.Count > 1 ? "Which one is it? Click the game and I'll look into it."
            : tiles.Count == 0 ? "I can look into a problem with a game, but I need to know which one. Tell me its name."
            : named is not null ? $"I couldn't find \"{named}\" in your library. Is it one of the games you played most recently? Click it, or tell me the game's name."
            : "Which game is it? Here are the one you are looking at and the ones you played most recently: click the game, or tell me its name.";
        Entries.Add(new AskEntry(question, text, tiles, false));
        Question = "";
        _ = _services.Voice.SpeakAsync(text);
    }

    /// <summary>Asks the AI about the problem with the game being fixed and shows what it would change.</summary>
    private async Task DiagnoseAsync(IAiJson ai, string problem, CancellationToken ct)
    {
        var target = _fixing!;
        Status = target.AllGames ? $"Checking how {target.Platform.Name} games are set up…" : $"Checking how {target.Game.Title} is set up…";
        var ra = target.IsRetroArch ? _services.RetroArch : null;
        var tweaks = _services.Tweaks;
        var missing = _services.Launcher.MissingBios?.Invoke(target.Platform.Id) ?? [];
        var pc = await Task.Run(PcInfo.Now, ct);
        var plan = await GameDoctor.AskAsync(ai, target, ra, tweaks, pc, missing, problem, _fixHistory, ct);
        var entry = new AskEntry(problem, plan.Reply, [], false)
        {
            Plan = plan,
            Target = target,
            CanApply = plan.Changes.Count > 0,
            CanRemoveEarlier = tweaks.HasAny(target.Game),
            Turn = new DoctorTurn(problem, plan.Reply, [.. plan.Changes.Select(c => c.Text)], false),
        };
        _fixHistory.Add(entry.Turn);
        Entries.Add(entry);
        Question = "";
        _ = _services.Voice.SpeakAsync(plan.Reply);
    }

    private void ApplyFix(AskEntry? entry, FixScope scope)
    {
        if (entry is not { Plan: { } plan, Target: { } target, CanApply: true } || Busy)
            return;
        try
        {
            entry.Undo = GameDoctor.Apply(_services.Db, _services.Tweaks, target.IsRetroArch ? _services.RetroArch : null, target, plan.Changes, scope);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            entry.Outcome = "The change couldn't be saved: " + e.Message;
            return;
        }
        entry.CanApply = false;
        entry.CanUndo = true;
        entry.Outcome = scope switch
        {
            FixScope.Game => $"Done, for {target.Game.Title} only. Start the game to try it, then tell me how it went.",
            FixScope.Machine => $"Done, for all {target.Platform.Name} games. Start {(target.AllGames ? "one" : "the game")} to try it, then tell me how it went.",
            _ => "Done, for every game RetroArch runs. Start the game to try it, then tell me how it went.",
        };
        if (entry.Turn is { } turn)
        {
            var at = _fixHistory.IndexOf(turn);
            entry.Turn = turn with { Applied = true };
            if (at >= 0)
                _fixHistory[at] = entry.Turn;
        }
        FixChanged?.Invoke(this, target.Game);
    }

    /// <summary>Raised when a fix changed a game's settings, so a card showing that game can read them again.</summary>
    public event EventHandler<GameRecord>? FixChanged;

    [RelayCommand]
    private void ApplyToGame(AskEntry? entry) => ApplyFix(entry, entry?.Target?.AllGames == true ? FixScope.Machine : FixScope.Game);

    [RelayCommand]
    private void ApplyToMachine(AskEntry? entry) => ApplyFix(entry, FixScope.Machine);

    [RelayCommand]
    private void ApplyToEmulator(AskEntry? entry) => ApplyFix(entry, FixScope.Emulator);

    /// <summary>Puts back what the entry's fix changed, or what "remove earlier fixes" took away.</summary>
    [RelayCommand]
    private void UndoFix(AskEntry? entry)
    {
        if (entry is not { Undo: { } undo, Target: { } target } || Busy)
            return;
        try
        {
            GameDoctor.Undo(_services.Db, target.Game, undo);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            entry.Outcome = "It couldn't be put back: " + e.Message;
            return;
        }
        entry.Undo = null;
        entry.CanUndo = false;
        entry.CanApply = entry.Plan is { Changes.Count: > 0 };
        entry.CanRemoveEarlier = _services.Tweaks.HasAny(target.Game);
        entry.Outcome = "Put back as it was.";
        if (entry.Turn is { } turn)
        {
            var at = _fixHistory.IndexOf(turn);
            entry.Turn = turn with { Applied = false };
            if (at >= 0)
                _fixHistory[at] = entry.Turn;
        }
        FixChanged?.Invoke(this, target.Game);
    }

    /// <summary>Takes away the fixes made before that reach this game, so it starts as it would without them.</summary>
    [RelayCommand]
    private void RemoveEarlier(AskEntry? entry)
    {
        if (entry is not { Target: { } target } || Busy || entry.CanUndo)
            return;
        entry.Undo = GameDoctor.RemoveEarlier(_services.Db, target.Game);
        entry.CanRemoveEarlier = false;
        entry.CanApply = false;
        entry.CanUndo = true;
        entry.Outcome = $"Earlier fixes for this game, for {target.Platform.Name} games and for RetroArch have been taken away. Changes made to a core's own options stay.";
        FixChanged?.Invoke(this, target.Game);
    }

    public bool HasEntries => Entries.Count > 0;

    /// <summary>Forgets the conversation: the next question starts afresh.</summary>
    [RelayCommand]
    private void StartAgain()
    {
        if (Busy)
            return;
        _history.Clear();
        SetFixing(null);
        Entries.Clear();
        OnPropertyChanged(nameof(ShowSuggestions));
        OnPropertyChanged(nameof(HasEntries));
    }

    [RelayCommand]
    private async Task Open(GameTileViewModel? game)
    {
        if (game is null)
            return;
        // A tile offered as "which game is it?" chooses the game for the troubleshooter.
        if (_choices.Contains(game) && _pendingProblem is { } problem)
        {
            if (Busy)
                return;
            _choices.Clear();
            _pendingProblem = null;
            SetFixing(_services.Launcher.Target(game.Game));
            Question = problem;
            await AskAsync();
            return;
        }
        _open(game);
    }

    public void Cancel() => _asking?.Cancel();
}
