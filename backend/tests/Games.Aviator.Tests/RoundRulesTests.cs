using Games.Aviator.Classic;
using Games.Aviator.SunPhung;

namespace Games.Aviator.Tests;

public sealed class RoundRulesTests
{
    [Fact]
    public void A_worked_crash_balances_to_the_coin()
    {
        OpenBet[] open =
        [
            new(1, 10, 1_000, null),     // no automatic rate: lost.
            new(2, 10, 5_001, 150),      // reached: 7,501.5 rounded down.
            new(3, 20, 20_000, 250),     // on the crash point: paid.
            new(4, 30, 7_000, 251),      // above it: lost.
        ];

        var outcome = RoundRules.Crash(open, 250, SunPhungRules.Version);

        Assert.Equal([null, 150, 250, null], outcome.Bets.Select(b => b.Rate));
        Assert.Equal([0L, 7_501L, 50_000L, 0L], outcome.Bets.Select(b => b.Returned));
        Assert.Equal(33_001, outcome.Escrow);
        Assert.Equal(57_501, outcome.Returned);
        Assert.Equal(-24_500, outcome.HouseNet);
    }

    [Fact]
    public void A_crash_past_its_versions_curve_pays_nobody_there()
    {
        // ×100.01, reached by an automatic rate: no Sun Phung round flies there, so none is paid there; a Classic round is.
        OpenBet[] open = [new(1, 10, 1_000, 10_001)];
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundRules.Crash(open, 10_001, SunPhungRules.Version));
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundRules.Crash([new OpenBet(1, 10, 1_000, null)], 10_001, SunPhungRules.Version, jackpot: true));
        Assert.Equal(100_010, Assert.Single(RoundRules.Crash(open, 10_001, ClassicRules.Version).Bets).Returned);
    }

    [Fact]
    public void Nobody_left_is_nothing_to_settle()
    {
        var outcome = RoundRules.Crash([], 100, SunPhungRules.Version);
        Assert.Empty(outcome.Bets);
        Assert.Equal(0, outcome.Escrow + outcome.Returned + outcome.HouseNet);
    }

    [Fact]
    public void A_hundred_thousand_rounds_of_every_kind_of_bet_balance()
    {
        var source = new Seeded(1);
        for (var round = 0; round < 100_000; round++)
        {
            var crash = CrashPoint.Draw(source, CrashPoint.DefaultEdgeBp, Caps.SunPhung);
            var open = Enumerable.Range(0, source.NextBelow(6))
                .Select(i => new OpenBet(i, i, 1_000 + source.NextBelow(1_000_000), source.NextBelow(2) == 0 ? null : 101 + source.NextBelow(9_899)))
                .ToArray();
            var outcome = RoundRules.Crash(open, crash, SunPhungRules.Version);
            Assert.Equal(outcome.Escrow, outcome.Returned + outcome.HouseNet);
            Assert.All(outcome.Bets, b => Assert.True(b.Rate is null ? b.Returned == 0 : b.Rate <= crash && b.Returned >= b.Stake));
        }
    }
}
