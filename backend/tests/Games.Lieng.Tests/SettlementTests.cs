using System.Collections.Immutable;
using static Games.Lieng.Tests.TestCards;

namespace Games.Lieng.Tests;

/// <summary>The pots and the rake of a finished round, from seats set up directly — including states the betting cannot reach.</summary>
public sealed class SettlementTests
{
    [Fact]
    public void Every_chip_of_a_seat_that_folded_above_the_seats_still_in_goes_to_the_top_pot()
    {
        var outcome = Settlement.Settle(
            [Seat(0, "A♦ A♥ A♣", 1_000, folded: true), Seat(1, "2♠ 3♣ 7♦", 300), Seat(2, "Q♠ K♠ A♠", 300)],
            rakeBasisPoints: 0,
            lastMove: null);

        var pot = Assert.Single(outcome.Pots);
        Assert.Equal((1_600L, 2), (pot.Amount, pot.Winner));
        Assert.Equal([1, 2], pot.Contenders);
        Assert.Equal([-1_000L, -300L, 1_300L], outcome.Seats.Select(s => s.Net));
    }

    [Fact]
    public void The_rake_is_rounded_down_and_the_rest_stays_with_the_winner()
    {
        // What the winner takes from the others: 149. 2 % of it is 2.98: the house keeps 2, nothing disappears.
        var outcome = Settlement.Settle([Seat(0, "A♦ A♥ A♣", 149), Seat(1, "2♠ 3♣ 7♦", 149)], rakeBasisPoints: 200, lastMove: null);

        Assert.Equal((149L, 2L), (outcome.Collected, outcome.Rake));
        Assert.Equal([147L, -149L], outcome.Seats.Select(s => s.Net));
        Assert.Equal(2L, outcome.Seats[0].RakePaid);
    }

    [Fact]
    public void The_rake_never_overflows_on_the_largest_amounts_the_client_can_read()
    {
        const long most = 9_007_199_254_740_991;
        var outcome = Settlement.Settle([Seat(0, "A♦ A♥ A♣", most), Seat(1, "2♠ 3♣ 7♦", most)], rakeBasisPoints: RoundSetup.BasisPointsWhole, lastMove: null);

        Assert.Equal((most, most), (outcome.Collected, outcome.Rake));
        Assert.Equal([0L, -most], outcome.Seats.Select(s => s.Net));
    }

    private static SeatState Seat(int seat, string hand, long bet, bool folded = false) =>
        new(seat, H(hand), Chips: bet, bet, folded, folded ? SeatAction.Fold : SeatAction.AllIn, HasActed: true, ImmutableArray<Card>.Empty);
}
