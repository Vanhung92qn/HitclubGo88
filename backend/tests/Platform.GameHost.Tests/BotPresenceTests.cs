using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Tests;

/// <summary>
/// The roaming layer (P7 shared bot layer): a pure function placing each bot in one game at a time. One game ⇒ everyone in
/// it (a single-game world is unchanged); two games ⇒ a steady, coordination-free, roughly even split that a bot holds for
/// a session and then roams.
/// </summary>
public sealed class BotPresenceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 12, 13, 0, 0, TimeSpan.Zero);
    private static readonly long[] One = [100];
    private static readonly long[] Two = [100, 407];

    [Fact]
    public void No_games_means_nobody_is_anywhere()
    {
        Assert.Null(BotPresence.CurrentGame(1, T0, []));
    }

    [Fact]
    public void With_one_game_every_bot_is_in_it_at_any_time()
    {
        for (long bot = 1; bot <= 2_000; bot++)
        {
            Assert.Equal(100, BotPresence.CurrentGame(bot, T0, One));
            Assert.Equal(100, BotPresence.CurrentGame(bot, T0.AddHours(7), One));
        }
    }

    [Fact]
    public void Two_games_partition_the_roster_into_roughly_even_halves()
    {
        var roster = Enumerable.Range(1, 2_000).Select(i => (long)i).ToList();

        var inTaiXiu = BotPresence.InGame(roster, 100, T0, Two);
        var inSicbo = BotPresence.InGame(roster, 407, T0, Two);

        // Every bot is in exactly one of the two (a partition), and both get a healthy share.
        Assert.Equal(roster.Count, inTaiXiu.Count + inSicbo.Count);
        Assert.Empty(inTaiXiu.Intersect(inSicbo));
        Assert.InRange(inTaiXiu.Count, 800, 1_200);
        Assert.InRange(inSicbo.Count, 800, 1_200);
    }

    [Fact]
    public void A_bots_game_holds_for_a_session_not_flipping_every_second()
    {
        const long bot = 12_345;
        var changes = 0;
        var previous = BotPresence.CurrentGame(bot, T0, Two);
        // Over a span shorter than a session there is at most one boundary: the game barely moves.
        for (var second = 1; second <= 19 * 60; second++)
        {
            var current = BotPresence.CurrentGame(bot, T0.AddSeconds(second), Two);
            if (current != previous)
            {
                changes++;
                previous = current;
            }
        }

        Assert.True(changes <= 1, $"a bot's game changed {changes} times in 19 minutes");
    }

    [Fact]
    public void Over_hours_a_meaningful_share_of_bots_roam_between_the_games()
    {
        var roamed = 0;
        for (long bot = 1; bot <= 500; bot++)
        {
            if (BotPresence.CurrentGame(bot, T0, Two) != BotPresence.CurrentGame(bot, T0.AddHours(3), Two))
            {
                roamed++;
            }
        }

        // Three hours is nine sessions apart: about half of the bots are in a different game by then.
        Assert.InRange(roamed, 150, 400);
    }

    [Fact]
    public void It_is_deterministic()
    {
        for (long bot = 1; bot <= 500; bot++)
        {
            Assert.Equal(BotPresence.CurrentGame(bot, T0, Two), BotPresence.CurrentGame(bot, T0, Two));
        }
    }
}
