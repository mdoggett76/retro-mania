using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using RetroMania.App.Services;
using RetroMania.App.Views;
using RetroMania.Core.Achievements;
using RetroMania.Core.Library;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

/// <summary>A year or a month to show the summary for; null means all of them.</summary>
public sealed record PeriodChoice(string Name, int? Value)
{
    public override string ToString() => Name;
}

/// <summary>A headline number: what it is, the number, and a line of detail.</summary>
public sealed record StatTile(string Label, string Value, string Note);

/// <summary>A row of a list with a bar: a name, a line of detail, how long its bar is, and its amount.</summary>
public sealed record ShareRow(int Rank, string Name, string Detail, double Share, string Amount, string Tip);

/// <summary>A row of the table of every game played.</summary>
public sealed record PlayedGameRow(string Title, string Machine, string Time, string Sessions, string LastPlayed);

/// <summary>An achievement in the list of the latest ones earned.</summary>
public sealed record UnlockRow(string Title, string Game, string Points, string When);

/// <summary>The Summary screen: what was played, when and for how long, for all time, a year or a month.</summary>
public partial class SummaryViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly IReadOnlyList<PlayedSession> _sessions;
    private bool _loading;
    private CancellationTokenSource? _raCts;

    public SummaryViewModel(AppServices services)
    {
        _services = services;
        _sessions = services.Db.GetPlayedSessions();
        var challenges = services.WeeklyChallenges();
        var n = 0;
        foreach (var c in challenges)
            Challenges.Add(new ShareRow(++n, (c.IsMet ? "✓ " : "") + c.Name, c.Detail, c.Share, c.Progress, c.IsMet ? "Done this week" : "Monday to Sunday"));
        ChallengesTitle = "THIS WEEK'S CHALLENGES · " + RetroMania.Core.Library.Challenges.Summary(challenges).ToUpper(CultureInfo.CurrentCulture);
        _loading = true;
        Years.Add(new PeriodChoice("All time", null));
        foreach (var year in PlayStats.Years(_sessions))
            Years.Add(new PeriodChoice(year.ToString(CultureInfo.CurrentCulture), year));
        SelectedYear = Years[0];
        FillMonths();
        _loading = false;
        Rebuild();
    }

    /// <summary>This week's challenges, whatever period the rest of the screen shows.</summary>
    public ObservableCollection<ShareRow> Challenges { get; } = [];

    public string ChallengesTitle { get; } = "";

    public ObservableCollection<PeriodChoice> Years { get; } = [];

    public ObservableCollection<PeriodChoice> Months { get; } = [];

    [ObservableProperty]
    public partial PeriodChoice? SelectedYear { get; set; }

    [ObservableProperty]
    public partial PeriodChoice? SelectedMonth { get; set; }

    [ObservableProperty]
    public partial bool CanPickMonth { get; set; }

    [ObservableProperty]
    public partial string Heading { get; set; } = "";

    [ObservableProperty]
    public partial bool HasPlay { get; set; }

    [ObservableProperty]
    public partial string EmptyText { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<StatTile> Tiles { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ShareRow> TopGames { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ShareRow> Genres { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ShareRow> Machines { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartColumn> Timeline { get; set; } = [];

    [ObservableProperty]
    public partial string TimelineTitle { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<ChartColumn> Weekdays { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartColumn> Hours { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartColumn> Decades { get; set; } = [];

    [ObservableProperty]
    public partial bool HasDecades { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<PlayedGameRow> AllGames { get; set; } = [];

    [ObservableProperty]
    public partial string AllGamesTitle { get; set; } = "";

    // RetroAchievements
    [ObservableProperty]
    public partial bool ShowAchievements { get; set; }

    [ObservableProperty]
    public partial string AchievementsStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool HasUnlocks { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<StatTile> AchievementTiles { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ShareRow> AchievementGames { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartColumn> AchievementTimeline { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<UnlockRow> LatestUnlocks { get; set; } = [];

    /// <summary>Writes seconds on a chart's axis: "30m", "2h".</summary>
    public Func<double, string> TimeAxis { get; } = seconds =>
        seconds <= 0 ? "0"
        : seconds < 3600 ? string.Format(CultureInfo.CurrentCulture, "{0:0}m", seconds / 60)
        : string.Format(CultureInfo.CurrentCulture, "{0:0.#}h", seconds / 3600);

    partial void OnSelectedYearChanged(PeriodChoice? value)
    {
        if (_loading)
            return;
        _loading = true;
        FillMonths();
        _loading = false;
        Rebuild();
    }

    partial void OnSelectedMonthChanged(PeriodChoice? value)
    {
        if (!_loading)
            Rebuild();
    }

    private void FillMonths()
    {
        Months.Clear();
        Months.Add(new PeriodChoice("Whole year", null));
        if (SelectedYear?.Value is { } year)
        {
            foreach (var month in PlayStats.Months(_sessions, year))
                Months.Add(new PeriodChoice(CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(month), month));
        }
        SelectedMonth = Months[0];
        CanPickMonth = SelectedYear?.Value is not null;
    }

    private static string Time(long seconds) => seconds <= 0 ? "0m" : AppServices.FormatPlayTime(seconds);

    private static string Count(int n, string one, string many) =>
        n == 1 ? "1 " + one : string.Format(CultureInfo.CurrentCulture, "{0:N0} {1}", n, many);

    private static string MachineName(string platformId) => PlatformCatalog.Find(platformId)?.Name ?? platformId;

    private static IReadOnlyList<ShareRow> Rows(IEnumerable<PlayAmount> amounts, int take)
    {
        var list = amounts.Take(take).ToList();
        // Where nothing was timed (things opened in another app), the bars show how often instead.
        var byTime = list.Any(a => a.Seconds > 0);
        var max = list.Count == 0 ? 0 : list.Max(a => byTime ? a.Seconds : a.Sessions);
        return list.Select((a, i) => new ShareRow(i + 1, a.Name, "",
            max == 0 ? 0 : (byTime ? a.Seconds : a.Sessions) / (double)max,
            byTime ? Time(a.Seconds) : Count(a.Sessions, "time", "times"),
            $"{a.Name}: {Time(a.Seconds)} over {Count(a.Sessions, "session", "sessions")}")).ToList();
    }

    private static IReadOnlyList<ChartColumn> Columns(IEnumerable<PlayAmount> amounts, Func<PlayAmount, string> name) =>
        amounts.Select(a => new ChartColumn(a.Name, a.Seconds,
            $"{name(a)}: {Time(a.Seconds)} over {Count(a.Sessions, "session", "sessions")}")).ToList();

    /// <summary>Year in Review: the period showing, drawn as one picture to share, and a file name for it.</summary>
    public (byte[] Png, string Name) ReviewPicture()
    {
        var period = new StatsPeriod(SelectedYear?.Value, SelectedYear?.Value is null ? null : SelectedMonth?.Value);
        // Games only: magazines, books, soundtracks and videos stay on the Summary screen.
        var games = _sessions.Where(x => PlatformCatalog.Find(x.PlatformId) is not { IsReading: true }).ToList();
        var stats = PlayStats.Build(games, period, MachineName);
        var top = stats.Games.Take(5).Select(g =>
        {
            var thumb = _services.Db.GetGame(g.GameId)?.BoxThumb;
            return new ReviewGame(g.Title, MachineName(g.PlatformId), g.Seconds,
                thumb is null ? null : System.IO.Path.Combine(_services.Paths.DataFolder, thumb));
        }).ToList();
        return (YearInReview.Render(stats, top), "Retro Mania " + (period.Year is null ? "so far" : period.Name));
    }

    private void Rebuild()
    {
        var period = new StatsPeriod(SelectedYear?.Value, SelectedYear?.Value is null ? null : SelectedMonth?.Value);
        var stats = PlayStats.Build(_sessions, period, MachineName);
        Heading = period.Year is null ? "Everything you have played" : $"What you played in {period.Name}";
        HasPlay = stats.Sessions > 0;
        EmptyText = _sessions.Count == 0
            ? "Nothing has been played yet. Play a game and its time shows up here."
            : $"Nothing was played in {period.Name}.";

        var top = stats.Games.FirstOrDefault();
        var tiles = new List<StatTile>
        {
            new("TIME PLAYED", Time(stats.TotalSeconds), Count(stats.Sessions, "session", "sessions")),
            new("GAMES PLAYED", stats.Games.Count.ToString("N0", CultureInfo.CurrentCulture),
                period.Year is null ? "different games" : Count(stats.NewGames, "played for the first time", "played for the first time")),
            new("DAYS PLAYED", stats.DaysPlayed.ToString("N0", CultureInfo.CurrentCulture),
                stats.LongestStreak > 1 ? $"best run {stats.LongestStreak} days in a row" : "days with a game started"),
            new("MOST PLAYED", top?.Title ?? "None", top is null ? "" : $"{Time(top.Seconds)} · {MachineName(top.PlatformId)}"),
            new("LONGEST SESSION", stats.LongestSession is { } longest ? Time(longest.Seconds) : "None", stats.LongestSession?.Title ?? ""),
            new("AVERAGE SESSION", Time(stats.AverageSession),
                stats.BusiestDay is { } busiest ? $"busiest day {busiest.Day.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}, {Time(busiest.Seconds)}" : ""),
        };
        Tiles = tiles;

        var maxGame = stats.Games.Count == 0 ? 0 : stats.Games.Max(g => g.Seconds);
        TopGames = stats.Games.Take(12).Select((g, i) => new ShareRow(i + 1, g.Title, MachineName(g.PlatformId),
            maxGame == 0 ? 0 : g.Seconds / (double)maxGame, Time(g.Seconds),
            $"{g.Title}: {Time(g.Seconds)} over {Count(g.Sessions, "session", "sessions")}")).ToList();
        Genres = Rows(stats.Genres, 5);
        Machines = Rows(stats.Machines, 5);

        TimelineTitle = stats.TimelineUnit switch
        {
            "day" => "TIME PLAYED EACH DAY",
            "year" => "TIME PLAYED EACH YEAR",
            _ => "TIME PLAYED EACH MONTH",
        };
        Timeline = Columns(stats.Timeline, a => stats.TimelineUnit == "day" ? $"{a.Name} {period.Name}" : a.Name);
        Weekdays = Columns(stats.Weekdays, a => a.Name);
        Hours = Columns(stats.Hours, a => $"{a.Name}:00 to {a.Name}:59");
        Decades = Columns(stats.Decades, a => $"Games from the {a.Name}");
        HasDecades = stats.Decades.Count > 0;

        AllGamesTitle = $"EVERY GAME PLAYED ({stats.Games.Count:N0})";
        AllGames = stats.Games.Select(g => new PlayedGameRow(g.Title, MachineName(g.PlatformId), Time(g.Seconds),
            g.Sessions.ToString("N0", CultureInfo.CurrentCulture), g.LastPlayed.ToString("d MMM yyyy", CultureInfo.CurrentCulture))).ToList();

        _ = LoadAchievementsAsync(period);
    }

    /// <summary>Asks RetroAchievements what was earned in the period, when an account is linked.</summary>
    private async Task LoadAchievementsAsync(StatsPeriod period)
    {
        _raCts?.Cancel();
        var cts = _raCts = new CancellationTokenSource();
        ShowAchievements = _services.HasRetroAchievements;
        if (!ShowAchievements)
            return;
        HasUnlocks = false;
        AchievementsStatus = "Asking RetroAchievements what you earned…";
        try
        {
            var from = period.Start?.ToUniversalTime() ?? new DateTime(2012, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var to = period.End?.ToUniversalTime() ?? DateTime.UtcNow.AddDays(1);
            var unlocks = await _services.RetroAchievements.EarnedBetweenAsync(_services.RaUser!, _services.RaKey!, from, to, cts.Token);
            if (cts.IsCancellationRequested)
                return;
            if (unlocks.Count == 0)
            {
                AchievementsStatus = $"No achievements earned in {period.Name}.";
                return;
            }
            var points = unlocks.Sum(u => u.Points);
            var hardcore = unlocks.Count(u => u.Hardcore);
            var games = unlocks.GroupBy(u => u.GameId).Select(g => (Title: g.First().GameTitle, Console: g.First().ConsoleName ?? "", Count: g.Count(), Points: g.Sum(u => u.Points)))
                .OrderByDescending(g => g.Count).ThenByDescending(g => g.Points).ToList();
            AchievementTiles =
            [
                new("ACHIEVEMENTS EARNED", unlocks.Count.ToString("N0", CultureInfo.CurrentCulture), Count(games.Count, "game", "games")),
                new("POINTS", points.ToString("N0", CultureInfo.CurrentCulture), "from achievements earned"),
                new("HARDCORE", hardcore.ToString("N0", CultureInfo.CurrentCulture), unlocks.Count == hardcore ? "all of them" : "earned without save states or cheats"),
            ];
            var most = games[0].Count;
            AchievementGames = games.Take(8).Select((g, i) => new ShareRow(i + 1, g.Title, g.Console, g.Count / (double)most,
                g.Count.ToString("N0", CultureInfo.CurrentCulture), $"{g.Title}: {Count(g.Count, "achievement", "achievements")}, {g.Points:N0} points")).ToList();

            // Through time, in the same steps as the play chart.
            var culture = CultureInfo.CurrentCulture;
            var local = unlocks.Select(u => u.Earned.ToLocalTime()).ToList();
            var columns = new List<ChartColumn>();
            void Add(string label, string name, Func<DateTime, bool> holds)
            {
                var n = local.Count(holds);
                columns.Add(new ChartColumn(label, n, $"{name}: {Count(n, "achievement", "achievements")}"));
            }
            if (period is { Year: { } y, Month: { } m })
            {
                for (var d = 1; d <= DateTime.DaysInMonth(y, m); d++)
                {
                    var day = d;
                    Add(day.ToString(culture), $"{day} {period.Name}", t => t.Day == day);
                }
            }
            else if (period.Year is not null)
            {
                for (var month = 1; month <= 12; month++)
                {
                    var mm = month;
                    Add(culture.DateTimeFormat.GetAbbreviatedMonthName(mm), culture.DateTimeFormat.GetMonthName(mm), t => t.Month == mm);
                }
            }
            else
            {
                for (var year = local.Min().Year; year <= local.Max().Year; year++)
                {
                    var yy = year;
                    Add(yy.ToString(culture), yy.ToString(culture), t => t.Year == yy);
                }
            }
            AchievementTimeline = columns;
            LatestUnlocks = unlocks.OrderByDescending(u => u.Earned).Take(8).Select(u => new UnlockRow(u.Title, u.GameTitle,
                u.Points.ToString("N0", culture) + (u.Points == 1 ? " point" : " points"), u.Earned.ToLocalTime().ToString("d MMM yyyy", culture))).ToList();
            AchievementsStatus = "";
            HasUnlocks = true;
        }
        catch (RaUnavailableException e)
        {
            AchievementsStatus = e.Message;
        }
        catch (HttpRequestException e)
        {
            AchievementsStatus = "Couldn't reach RetroAchievements: " + e.Message;
        }
        catch (OperationCanceledException)
        {
        }
    }
}
