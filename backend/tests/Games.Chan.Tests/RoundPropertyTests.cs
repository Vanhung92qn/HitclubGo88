namespace Games.Chan.Tests;

/// <summary>
/// 10,000 seeded rounds with random legal moves and run-out clocks (3,000 with two seats, 3,000 with three, 4,000 with four):
/// every card is kept, every seat holds 19 or 20, every round ends, a replay of the calls rebuilds the same round, and the
/// run saw every kind of ending (a check that saw no win would pass a broken win).
/// </summary>
public sealed class RoundPropertyTests
{
    [Fact]
    public void Ten_thousand_random_rounds_keep_every_card_end_and_replay()
    {
        var wins = 0;
        var draws = 0;
        var claims = 0;
        var flagged = 0;
        var overWins = 0;
        var heaven = 0;
        var rightCalls = 0;
        var machine = 0;
        foreach (var (seats, rounds) in new[] { (2, 3_000), (3, 3_000), (4, 4_000) })
        {
            for (var i = 0; i < rounds; i++)
            {
                var random = new Random((seats * 100_000) + i);
                var setup = RandomRounds.Setup(random, seats, i % 7 == 0 ? WinRule.Plain : WinRule.Free);
                var (round, calls, events) = RandomRounds.Play(random, setup, RandomRounds.AssertCardsKept);

                Assert.Equal(Stage.Ended, round.Stage);
                Assert.True(round.Winner is not null ^ round.DrawnBy is not null);
                Assert.Equal(RandomRounds.Fingerprint(round), RandomRounds.Fingerprint(RandomRounds.Replay(setup, calls)));

                if (round.Winner is { } winner)
                {
                    wins++;
                    Assert.NotNull(round.Verdict);
                    Assert.NotEmpty(WinPatterns.Readings(round.Win!));
                    Assert.False(round.Seats[winner].Flagged);
                    rightCalls += round.Verdict!.Outcome == CallOutcome.Right ? 1 : 0;
                    heaven += round.Win!.Way == WinWay.AtDeal ? 1 : 0;
                }
                else
                {
                    draws++;
                }

                claims += events.Count(e => e is RoundEvent.Claimed);
                flagged += round.Seats.Count(seat => seat.Flagged);
                overWins += events.OfType<RoundEvent.WinDeclared>().Count() > 1 ? 1 : 0;
                machine += events.Count(e => e is RoundEvent.MachinePlayed);
            }
        }

        var seen = $"{wins} wins, {draws} draws, {claims} claims, {flagged} flagged, {overWins} over-wins, {heaven} heaven, {rightCalls} right calls, {machine} machine moves";
        TestContext.Current.TestOutputHelper?.WriteLine(seen);
        Assert.True(wins > 2_000, seen);
        Assert.True(draws > 3_000, seen);
        Assert.True(claims > 1_000, seen);
        Assert.True(flagged > 10_000, seen);
        Assert.True(overWins > 5, seen);
        Assert.True(rightCalls > 1_000, seen);
        Assert.True(machine > 50_000, seen);
        Assert.True(heaven > 0, seen);
    }
}
