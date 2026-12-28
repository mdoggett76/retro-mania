using System.Globalization;
using RetroMania.Core.Library;

namespace RetroMania.Tests;

public class ChallengesTests
{
    // Wednesday 16 December 2026; its week starts on Monday the 14th.
    private static readonly DateTime Now = new(2026, 12, 16, 20, 0, 0);

    private static PlayedSession Played(long game, DateTime local, int minutes, string platform = "snes") => new()
    {
        GameId = game,
        Title = "Game " + game,
        PlatformId = platform,
        StartedAt = local.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
        Seconds = minutes * 60,
    };

    [Fact]
    public void The_week_starts_on_monday()
    {
        Assert.Equal(new DateTime(2026, 12, 14), Challenges.WeekStart(Now));
        Assert.Equal(new DateTime(2026, 12, 14), Challenges.WeekStart(new DateTime(2026, 12, 20, 23, 59, 0)));
        Assert.Equal(new DateTime(2026, 12, 14), Challenges.WeekStart(new DateTime(2026, 12, 14)));
    }

    [Fact]
    public void A_new_player_gets_an_easy_week_and_nothing_is_done_yet()
    {
        var challenges = Challenges.ForWeek([], [("snes", "Super Nintendo")], Now);

        Assert.Equal(4, challenges.Count);
        Assert.Equal(1, challenges[0].Target);
        Assert.All(challenges, c => Assert.False(c.IsMet));
        Assert.Equal("Play a game on Super Nintendo", challenges[3].Name);
        Assert.Equal("0 of 4 challenges done this week", Challenges.Summary(challenges));
    }

    [Fact]
    public void Play_this_week_counts_and_last_weeks_sets_the_target()
    {
        var monday = new DateTime(2026, 12, 14, 19, 0, 0);
        PlayedSession[] sessions =
        [
            // Eight hours over the four weeks before: two a week, so the target is two and a half.
            Played(1, monday.AddDays(-7), 240), Played(1, monday.AddDays(-20), 240),
            Played(1, monday, 90), Played(2, monday.AddDays(1), 60, "megadrive"), Played(3, monday.AddDays(2), 30),
            // Half a minute isn't playing.
            Played(4, monday.AddDays(2), 0),
        ];

        var challenges = Challenges.ForWeek(sessions, [("megadrive", "Mega Drive")], Now);

        Assert.Equal(2.5, challenges[0].Target);
        Assert.Equal(3, challenges[0].Done);
        Assert.True(challenges[0].IsMet);
        Assert.True(challenges[1].IsMet);                 // three different games
        Assert.True(challenges[2].IsMet);                 // games 2 and 3 are new
        Assert.Equal("Play a game on Mega Drive", challenges[3].Name);
        Assert.True(challenges[3].IsMet);
        Assert.Equal("All 4 of this week's challenges are done", Challenges.Summary(challenges));
    }

    [Fact]
    public void Some_weeks_ask_for_a_game_left_alone_for_a_month()
    {
        var old = Played(9, Now.AddDays(-90), 60);
        var names = Enumerable.Range(0, 2).Select(w => Challenges.ForWeek([old], [("snes", "Super Nintendo")], Now.AddDays(7 * w))[3].Name).ToList();

        Assert.Contains("Go back to a game you left a month ago or more", names);
        Assert.Contains("Play a game on Super Nintendo", names);
        // Going back to it this week meets the challenge.
        var week = names[0].StartsWith("Go back", StringComparison.Ordinal) ? Now : Now.AddDays(7);
        Assert.True(Challenges.ForWeek([old, Played(9, Challenges.WeekStart(week).AddHours(10), 20)], [("snes", "Super Nintendo")], week)[3].IsMet);
    }
}
