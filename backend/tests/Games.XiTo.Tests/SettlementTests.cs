using System.Collections.Immutable;
using static Games.XiTo.Tests.TestCards;

namespace Games.XiTo.Tests;

public sealed class SettlementTests
{
    // Seat 0 the best hand (four sevens), then seat 1 (a full house), then seat 2 (a flush), then seat 3 (nothing).
    private static readonly ImmutableArray<ImmutableArray<Card>> Cards =
    [
        Cs("7♠ 7♥ 7♦ 7♣ A♠"),
        Cs("K♠ K♥ K♦ Q♠ Q♥"),
        Cs("8♣ 9♣ J♣ Q♣ A♣"),
        Cs("8♦ 9♦ 10♥ J♦ A♥"),
    ];

    [Fact]
    public void Bets_are_cut_at_every_level_a_seat_still_in_stopped_at_and_each_pot_goes_to_its_best_contender()
    {
        // Seat 0 all in at 300, seat 1 all in at 700, seat 2 at 1,000, seat 3 folded after 500.
        var outcome = Settlement.Settle(
            [Seat(0, 300, 300), Seat(1, 700, 700), Seat(2, 5_000, 1_000), Seat(3, 5_000, 500, folded: true)],
            rakeBasisPoints: 200,
            lastMove: null);

        Assert.Equal(
            [
                new Pot(0, 1_200, [0, 1, 2], 0, 900, 18),
                new Pot(1, 1_000, [1, 2], 1, 600, 12),
                new Pot(2, 300, [2], 2, 0, 0),
            ],
            outcome.Pots,
            new PotComparer());
        Assert.Equal(2_500, outcome.Pots.Sum(p => p.Amount));
        Assert.Equal([882L, 288L, -700L, -500L], outcome.Seats.Select(s => s.Net));
        Assert.Equal([1_182L, 988L, 4_300L, 4_500L], outcome.Seats.Select(s => s.ChipsAfter));
        Assert.Equal((1_500L, 30L), (outcome.Collected, outcome.Rake));
        Assert.Equal(0, outcome.Seats.Sum(s => s.Net) + outcome.Rake);
        Assert.Equal([0, 1, 2], outcome.Shown.Select(s => s.Seat));
    }

    [Fact]
    public void The_rake_rounds_down_and_the_winner_keeps_the_rest()
    {
        var outcome = Settlement.Settle([Seat(0, 1_000, 199), Seat(1, 1_000, 199)], rakeBasisPoints: 200, lastMove: null);
        var pot = Assert.Single(outcome.Pots);
        Assert.Equal((398L, 199L, 3L), (pot.Amount, pot.Take, pot.Rake));   // 199 × 2 % = 3.98
        Assert.Equal([196L, -199L], outcome.Seats.Select(s => s.Net));
    }

    [Fact]
    public void The_pots_while_a_round_is_played_are_the_pots_the_settlement_will_make()
    {
        // At a street's end the bets of the street are in: seat 0 all in at 300, seats 1 and 2 at 700, seat 3 folded at 200.
        ImmutableArray<SeatState> seats = [Seat(0, 300, 300), Seat(1, 5_000, 700), Seat(2, 5_000, 700), Seat(3, 5_000, 200, folded: true)];
        Assert.Equal([new PotSoFar(0, 1_100), new PotSoFar(1, 800)], Pots.SoFar(seats));

        // While a street is played its bets are not in the pots yet; in the first street there is none.
        Assert.Equal([new PotSoFar(0, 1_100), new PotSoFar(1, 800)], Pots.SoFar([.. seats.Select(s => s with { Committed = s.Committed + 50, StreetBet = 50 })]));
        Assert.Empty(Pots.SoFar([.. seats.Select(s => s with { Committed = 100, StreetBet = 100 })]));

        var settled = Settlement.Settle(seats, 0, null);
        Assert.Equal([1_100L, 800L], settled.Pots.Select(p => p.Amount));
    }

    private static SeatState Seat(int seat, long chips, long committed, bool folded = false) =>
        new(seat, Cards[seat], chips, committed, StreetBet: 0, folded, folded ? SeatAction.Fold : SeatAction.Call, HasActed: true, Revealed: Cards[seat][1], RevealedByMachine: false);

    private sealed class PotComparer : IEqualityComparer<Pot>
    {
        public bool Equals(Pot? x, Pot? y) =>
            x is not null && y is not null && (x.Index, x.Amount, x.Winner, x.Take, x.Rake) == (y.Index, y.Amount, y.Winner, y.Take, y.Rake) && x.Contenders.SequenceEqual(y.Contenders);

        public int GetHashCode(Pot obj) => obj.Index;
    }
}
