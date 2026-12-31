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
using RetroMania.Core.Lists;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

/// <summary>A journey in the list on the left, with how far along it is.</summary>
public sealed class JourneyRow(JourneyRecord record, int visited, int stops)
{
    public JourneyRecord Record { get; } = record;
    public string Name => Record.Name;
    public string Progress => stops == 0 ? "No stops left" : visited == stops ? $"Finished: all {stops} played" : $"{visited} of {stops} played";
}

/// <summary>One stop of the journey showing.</summary>
public sealed class StopRow(int number, JourneyStop stop, GameTileViewModel tile, bool isNext)
{
    public string Number { get; } = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public GameTileViewModel Tile { get; } = tile;
    public string Title => stop.Game.Title;
    public string Meta { get; } = string.Join(" · ", new[] { tile.PlatformName, stop.Game.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture) }
        .Where(s => !string.IsNullOrWhiteSpace(s)));
    public string Note => stop.Note;
    public bool HasNote => stop.Note.Length > 0;
    public bool Visited => stop.Visited;

    /// <summary>The first stop not played yet: where the journey goes next.</summary>
    public bool IsNext { get; } = isNext;
    public string State => Visited ? "Played" : IsNext ? "Next stop" : "";
}

/// <summary>Journeys: guided tours through the user's own games, planned by the AI engine, with progress as they are played.</summary>
public partial class JourneysViewModel : ObservableObject
{
    private readonly AppServices _services;
    private CancellationTokenSource? _planning;

    public JourneysViewModel(AppServices services)
    {
        _services = services;
        Engine = "Planned by " + services.AiJson().Name + ". The notes are the AI's own words and can be wrong. Change the AI in Settings, AI Engine.";
        Load(null);
    }

    public ObservableCollection<JourneyRow> Journeys { get; } = [];
    public ObservableCollection<StopRow> Stops { get; } = [];

    public IReadOnlyList<string> Suggestions { get; } =
    [
        "The story of platform games",
        "The best of my Amiga",
        "Shoot 'em ups from the arcades to home",
        "Two player games for an evening",
        "Hidden gems I haven't played",
        "From 8-bit to 32-bit, one game each",
    ];

    public string Engine { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    public partial JourneyRow? Selected { get; set; }

    public bool HasSelected => Selected is not null;
    public bool HasJourneys => Journeys.Count > 0;

    [ObservableProperty]
    public partial string Intro { get; set; } = "";

    [ObservableProperty]
    public partial string ProgressText { get; set; } = "";

    [ObservableProperty]
    public partial double Fraction { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlanCommand))]
    public partial string Prompt { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlanCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    public partial bool Busy { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>The game the user chose to go to; the window closes when it is set.</summary>
    public GameTileViewModel? Chosen { get; private set; }

    public event EventHandler? CloseRequested;

    private void Load(long? select)
    {
        Journeys.Clear();
        foreach (var record in _services.Db.GetJourneys())
        {
            var stops = _services.Db.GetJourneyStops(record.Id);
            Journeys.Add(new JourneyRow(record, stops.Count(s => s.Visited), stops.Count));
        }
        OnPropertyChanged(nameof(HasJourneys));
        Selected = Journeys.FirstOrDefault(j => j.Record.Id == select) ?? Journeys.FirstOrDefault();
    }

    partial void OnSelectedChanged(JourneyRow? value)
    {
        Stops.Clear();
        Intro = value?.Record.Intro ?? "";
        if (value is null)
            return;
        var stops = _services.Db.GetJourneyStops(value.Record.Id);
        var next = stops.ToList().FindIndex(s => !s.Visited);
        for (var i = 0; i < stops.Count; i++)
        {
            var g = stops[i].Game;
            Stops.Add(new StopRow(i + 1, stops[i], new GameTileViewModel(g, PlatformCatalog.Find(g.PlatformId), _services.IsAvailable(g)), i == next));
        }
        var visited = stops.Count(s => s.Visited);
        Fraction = stops.Count == 0 ? 0 : (double)visited / stops.Count;
        ProgressText = stops.Count == 0 ? "The games on this journey are no longer in your library."
            : visited == stops.Count ? $"Journey finished: you have played all {stops.Count} games."
            : $"{visited} of {stops.Count} played. A stop is ticked once you have played its game.";
    }

    private bool CanPlan() => !Busy && !string.IsNullOrWhiteSpace(Prompt);

    [RelayCommand]
    private Task Suggest(string? idea)
    {
        if (Busy || string.IsNullOrWhiteSpace(idea))
            return Task.CompletedTask;
        Prompt = idea;
        return PlanAsync();
    }

    [RelayCommand(CanExecute = nameof(CanPlan))]
    private async Task PlanAsync()
    {
        var prompt = Prompt.Trim();
        Busy = true;
        _planning = new CancellationTokenSource();
        try
        {
            Mania.Common.Ai.AiUsage.Begin(Mania.Common.Ai.AiUsage.Journeys);
            var context = await Task.Run(_services.ListContext);
            var progress = new Progress<string>(s => Status = s);
            var draft = await JourneyPlanner.PlanAsync(_services.AiJson(), _services.Db, prompt, context, progress, _planning.Token);
            var id = _services.Db.AddJourney(draft, prompt);
            Prompt = "";
            Load(id);
            Avalonia.Threading.Dispatcher.UIThread.Post(() => Status = $"\"{draft.Name}\" is ready: {draft.Stops.Count} stops.",
                Avalonia.Threading.DispatcherPriority.Background);
        }
        catch (Exception e) when (e is AiChatException or ListWriterException)
        {
            var message = e.Message;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => Status = message, Avalonia.Threading.DispatcherPriority.Background);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            Busy = false;
        }
    }

    private bool CanDelete() => !Busy && Selected is not null;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        if (Selected is not { } row)
            return;
        _services.Db.DeleteJourney(row.Record.Id);
        Status = $"Deleted \"{row.Name}\". Your games are untouched.";
        Load(null);
    }

    [RelayCommand]
    private void Open(StopRow? stop)
    {
        if (stop is null)
            return;
        Chosen = stop.Tile;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Cancel() => _planning?.Cancel();
}
