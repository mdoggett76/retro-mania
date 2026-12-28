using System.Globalization;

namespace RetroMania.Core.Library;

/// <summary>One of the week's challenges and how far along it is.</summary>
public sealed record Challenge(string Name, string Detail, double Done, double Target, string Progress)
{
    public bool IsMet => Done >= Target;

    /// <summary>How much of it is done, from 0 to 1.</summary>
    public double Share => Target <= 0 ? 0 : Math.Clamp(Done / Target, 0, 1);
}

/// <summary>
/// Four challenges a week, Monday to Sunday, worked out from the play history alone so nothing has to be
/// saved: time to play (a little more than a usual week), different games, a game never played before, and
/// one that changes each week: a named machine, or going back to a game left alone for a month or more.
/// A visit of under a minute doesn't count as playing.
/// </summary>
public static class Challenges
{
    private const int ShortVisit = 60;

    /// <summary>The Monday the week of <paramref name="day"/> starts on.</summary>
    public static DateTime WeekStart(DateTime day) => day.Date.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    /// <summary>
    /// The challenges for the week <paramref name="now"/> is in. <paramref name="machines"/> are the machines
    /// with games to play (id and name), from which the week's machine is picked.
    /// </summary>
    public static IReadOnlyList<Challenge> ForWeek(IReadOnlyList<PlayedSession> all, IReadOnlyList<(string Id, string Name)> machines, DateTime now)
    {
        var start = WeekStart(now);
        var end = start.AddDays(7);
        var played = all.Where(s => s.Seconds >= ShortVisit && s.Started.Year > 1).ToList();
        var week = played.Where(s => s.Started >= start && s.Started < end).ToList();
        var before = played.Where(s => s.Started < start).ToList();
        var result = new List<Challenge>();

        // Time: a quarter more than the average of the last four weeks, in half hours, between one hour and ten.
        var usual = before.Where(s => s.Started >= start.AddDays(-28)).Sum(s => (long)s.Seconds) / 4.0 / 3600;
        var hours = Math.Clamp(Math.Ceiling(usual * 1.25 * 2) / 2, 1, 10);
        var done = week.Sum(s => (long)s.Seconds) / 3600.0;
        result.Add(new Challenge($"Play for {Hours(hours)} this week", usual >= 0.4 ? "A little more than your usual week." : "An easy start.",
            done, hours, $"{Hours(Math.Floor(done * 10) / 10)} of {Hours(hours)}"));

        var different = week.Select(s => s.GameId).Distinct().Count();
        result.Add(new Challenge("Play 3 different games", "Any three, on any machine.", different, 3, $"{Math.Min(different, 3)} of 3"));

        var known = before.Select(s => s.GameId).ToHashSet();
        var fresh = week.Select(s => s.GameId).Distinct().Count(id => !known.Contains(id));
        result.Add(new Challenge("Try a game you have never played", "Something in your library you haven't started yet.", fresh, 1, fresh > 0 ? "Done" : "Not yet"));

        // The fourth changes with the week: back to an old game on odd weeks when there is one to go back to.
        var number = (int)((start - new DateTime(2024, 1, 1)).TotalDays / 7);
        var lastBefore = before.GroupBy(s => s.GameId).ToDictionary(g => g.Key, g => g.Max(s => s.Started));
        var rested = lastBefore.Where(p => p.Value < start.AddDays(-30)).Select(p => p.Key).ToHashSet();
        if ((number % 2 != 0 || machines.Count == 0) && rested.Count > 0)
        {
            var back = week.Any(s => rested.Contains(s.GameId));
            result.Add(new Challenge("Go back to a game you left a month ago or more", "An old favourite deserves another go.", back ? 1 : 0, 1, back ? "Done" : "Not yet"));
        }
        else if (machines.Count > 0)
        {
            var ordered = machines.OrderBy(m => m.Id, StringComparer.Ordinal).ToList();
            var (id, name) = ordered[(int)((uint)number * 2654435761u % (uint)ordered.Count)];
            var on = week.Any(s => s.PlatformId == id);
            result.Add(new Challenge($"Play a game on {name}", "This week's machine.", on ? 1 : 0, 1, on ? "Done" : "Not yet"));
        }
        return result;
    }

    /// <summary>"2 of 4 challenges done this week".</summary>
    public static string Summary(IReadOnlyList<Challenge> challenges) =>
        challenges.Count == 0 ? "" : challenges.All(c => c.IsMet)
            ? $"All {challenges.Count} of this week's challenges are done"
            : $"{challenges.Count(c => c.IsMet)} of {challenges.Count} challenges done this week";

    private static string Hours(double hours) =>
        hours.ToString("0.#", CultureInfo.CurrentCulture) + (Math.Abs(hours - 1) < 0.001 ? " hour" : " hours");
}
