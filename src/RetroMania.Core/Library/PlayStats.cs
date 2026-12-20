using System.Globalization;

namespace RetroMania.Core.Library;

/// <summary>One time a game was played, with what the summary needs to know about the game.</summary>
public sealed class PlayedSession
{
    public long GameId { get; set; }
    public string Title { get; set; } = "";
    public string PlatformId { get; set; } = "";
    public string? Genre { get; set; }
    public int? Year { get; set; }

    /// <summary>When it started, as saved: UTC in round-trip form.</summary>
    public string StartedAt { get; set; } = "";
    public int Seconds { get; set; }

    /// <summary>When it started, on this PC's clock.</summary>
    public DateTime Started => DateTime.TryParse(StartedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d)
        ? d.ToLocalTime()
        : DateTime.MinValue;
}

/// <summary>The time the summary covers: everything, one year, or one month of a year.</summary>
public sealed record StatsPeriod(int? Year = null, int? Month = null)
{
    public bool Holds(DateTime local) =>
        (Year is null || local.Year == Year) && (Year is null || Month is null || local.Month == Month);

    /// <summary>The first moment of the period on this PC's clock, or null for all time.</summary>
    public DateTime? Start => Year is null ? null : new DateTime(Year.Value, Month ?? 1, 1, 0, 0, 0, DateTimeKind.Local);

    /// <summary>The first moment after the period, or null for all time.</summary>
    public DateTime? End => Start is not { } s ? null : Month is null ? s.AddYears(1) : s.AddMonths(1);

    public string Name => Year is null ? "all time"
        : Month is null ? Year.Value.ToString(CultureInfo.CurrentCulture)
        : new DateTime(Year.Value, Month.Value, 1).ToString("MMMM yyyy", CultureInfo.CurrentCulture);
}

/// <summary>A named amount of play: a genre, a machine, a month, an hour of the day.</summary>
public sealed record PlayAmount(string Name, long Seconds, int Sessions);

/// <summary>One game's play in the period.</summary>
public sealed record GamePlay(long GameId, string Title, string PlatformId, long Seconds, int Sessions, DateTime LastPlayed);

/// <summary>Everything the Summary screen shows about play in a period.</summary>
public sealed record PlayStats(
    StatsPeriod Period,
    long TotalSeconds,
    int Sessions,
    int DaysPlayed,
    int LongestStreak,
    int NewGames,
    (string Title, int Seconds)? LongestSession,
    (DateTime Day, long Seconds)? BusiestDay,
    IReadOnlyList<GamePlay> Games,
    IReadOnlyList<PlayAmount> Genres,
    IReadOnlyList<PlayAmount> Machines,
    IReadOnlyList<PlayAmount> Decades,
    IReadOnlyList<PlayAmount> Timeline,
    string TimelineUnit,
    IReadOnlyList<PlayAmount> Weekdays,
    IReadOnlyList<PlayAmount> Hours)
{
    public long AverageSession => Sessions == 0 ? 0 : TotalSeconds / Sessions;

    /// <summary>The years that have any play in them, newest first.</summary>
    public static IReadOnlyList<int> Years(IEnumerable<PlayedSession> sessions) =>
        sessions.Select(s => s.Started.Year).Where(y => y > 1).Distinct().OrderDescending().ToList();

    /// <summary>The months of a year that have any play in them.</summary>
    public static IReadOnlyList<int> Months(IEnumerable<PlayedSession> sessions, int year) =>
        sessions.Select(s => s.Started).Where(d => d.Year == year).Select(d => d.Month).Distinct().Order().ToList();

    /// <summary>
    /// Works out the summary for a period from every play session. <paramref name="machineName"/> gives a
    /// platform's name. Time is counted on the day a session started.
    /// </summary>
    public static PlayStats Build(IReadOnlyList<PlayedSession> all, StatsPeriod period, Func<string, string> machineName)
    {
        var culture = CultureInfo.CurrentCulture;
        var sessions = all.Where(s => s.Started.Year > 1 && period.Holds(s.Started)).OrderBy(s => s.Started).ToList();
        var total = sessions.Sum(s => (long)s.Seconds);

        var games = sessions.GroupBy(s => s.GameId)
            .Select(g => new GamePlay(g.Key, g.First().Title, g.First().PlatformId, g.Sum(s => (long)s.Seconds), g.Count(), g.Max(s => s.Started)))
            .OrderByDescending(g => g.Seconds).ThenByDescending(g => g.Sessions).ThenBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        // A game counts as new when the first time it was ever played falls in the period.
        var firstPlayed = all.Where(s => s.Started.Year > 1).GroupBy(s => s.GameId).ToDictionary(g => g.Key, g => g.Min(s => s.Started));
        var newGames = period.Year is null ? games.Count : games.Count(g => period.Holds(firstPlayed[g.GameId]));

        var days = sessions.GroupBy(s => s.Started.Date).ToDictionary(g => g.Key, g => g.Sum(s => (long)s.Seconds));
        var streak = 0;
        var run = 0;
        DateTime? previous = null;
        foreach (var day in days.Keys.Order())
        {
            run = previous is { } p && day == p.AddDays(1) ? run + 1 : 1;
            streak = Math.Max(streak, run);
            previous = day;
        }

        var longest = sessions.Where(s => s.Seconds > 0).OrderByDescending(s => s.Seconds).FirstOrDefault();
        var busiest = days.Where(d => d.Value > 0).OrderByDescending(d => d.Value).ThenBy(d => d.Key).Select(d => ((DateTime, long)?)(d.Key, d.Value)).FirstOrDefault();

        static IReadOnlyList<PlayAmount> By(IEnumerable<PlayedSession> sessions, Func<PlayedSession, string?> key) =>
            sessions.Select(s => (Key: key(s), Session: s)).Where(x => !string.IsNullOrWhiteSpace(x.Key))
                .GroupBy(x => x.Key!, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => new PlayAmount(g.First().Key!, g.Sum(x => (long)x.Session.Seconds), g.Count()))
                .OrderByDescending(a => a.Seconds).ThenByDescending(a => a.Sessions).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

        var genres = By(sessions, s => MainGenre(s.Genre));
        var machines = By(sessions, s => machineName(s.PlatformId));
        var decades = sessions.Where(s => s.Year is > 1950)
            .GroupBy(s => s.Year!.Value / 10 * 10).OrderBy(g => g.Key)
            .Select(g => new PlayAmount(g.Key.ToString(CultureInfo.InvariantCulture) + "s", g.Sum(s => (long)s.Seconds), g.Count())).ToList();

        // Through time: the days of a month, the months of a year, or every month from the first play to the last.
        var timeline = new List<PlayAmount>();
        string unit;
        PlayAmount Span(string name, Func<DateTime, bool> holds)
        {
            var inside = sessions.Where(s => holds(s.Started)).ToList();
            return new PlayAmount(name, inside.Sum(s => (long)s.Seconds), inside.Count);
        }
        if (period is { Year: { } year, Month: { } month })
        {
            unit = "day";
            for (var d = 1; d <= DateTime.DaysInMonth(year, month); d++)
            {
                var day = d;
                timeline.Add(Span(day.ToString(culture), t => t.Day == day));
            }
        }
        else if (period.Year is { } only)
        {
            unit = "month";
            for (var m = 1; m <= 12; m++)
            {
                var mm = m;
                timeline.Add(Span(culture.DateTimeFormat.GetAbbreviatedMonthName(mm), t => t.Month == mm));
            }
        }
        else if (sessions.Count > 0)
        {
            var first = sessions[0].Started;
            var last = sessions[^1].Started;
            var months = (last.Year - first.Year) * 12 + last.Month - first.Month + 1;
            if (months > 36)
            {
                unit = "year";
                for (var y = first.Year; y <= last.Year; y++)
                {
                    var yy = y;
                    timeline.Add(Span(yy.ToString(culture), t => t.Year == yy));
                }
            }
            else
            {
                unit = "month";
                for (var at = new DateTime(first.Year, first.Month, 1); at <= last; at = at.AddMonths(1))
                {
                    var start = at;
                    timeline.Add(Span(start.ToString("MMM yy", culture), t => t.Year == start.Year && t.Month == start.Month));
                }
            }
        }
        else
        {
            unit = "month";
        }

        // Monday first.
        var weekdays = Enumerable.Range(1, 7).Select(i => (DayOfWeek)(i % 7))
            .Select(d => Span(culture.DateTimeFormat.GetAbbreviatedDayName(d), t => t.DayOfWeek == d)).ToList();
        var hours = Enumerable.Range(0, 24).Select(h => Span(h.ToString("00", CultureInfo.InvariantCulture), t => t.Hour == h)).ToList();

        return new PlayStats(period, total, sessions.Count, days.Count, streak, newGames,
            longest is null ? null : (longest.Title, longest.Seconds), busiest,
            games, genres, machines, decades, timeline, unit, weekdays, hours);
    }

    /// <summary>"Racing, Shooter" and "Action / Platform" give the first genre named.</summary>
    internal static string? MainGenre(string? genre) =>
        (genre ?? "").Split([',', ';', '/', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
}
