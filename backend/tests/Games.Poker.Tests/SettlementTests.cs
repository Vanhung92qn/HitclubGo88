using static Games.Poker.Tests.TestCards;

namespace Games.Poker.Tests;

/// <summary>The pots, the split, the odd chip and the rake of a finished round, from seats set up directly — including states the betting cannot reach.</summary>
public sealed class SettlementTests
{
    [Fact]
    public void Tied_hands_split_a_pot_and_the_chip_left_over_goes_to_the_first_winner_after_the_button()
    {
        // The board plays a straight for everybody: seats 0 and 1 tie; seat 2 folded one chip in. 203 / 2 = 101, one left.
        var outcome = Settle(
            "A♠ K♦ Q♣ J♥ 10♠",
            button: 0,
            rakeBasisPoints: 0,
            Seat(0, "2♣ 3♦", 101),
            Seat(1, "4♣ 5♦", 101),
            Seat(2, "6♣ 7♦", 1, folded: true));

        var pot = Assert.Single(outcome.Pots);
        Assert.Equal([1, 0], pot.Winners); // the order of the table after the button: seat 1 first
        Assert.Equal([102L, 101L], pot.Shares.Select(s => s.Share));
        Assert.Equal([0L, 1L, -1L], outcome.Seats.Select(s => s.Net));
    }

    [Fact]
    public void Each_pot_goes_to_the_best_hand_among_the_seats_that_put_in_up_to_it_and_a_bet_nobody_called_comes_back()
    {
        var outcome = Settle(
            "2♣ 7♦ 9♥ J♠ 4♣",
            button: 3,
            rakeBasisPoints: 200,
            Seat(0, "A♠ A♦", 100),
            Seat(1, "K♠ K♦", 300),
            Seat(2, "Q♠ Q♦", 500),
            Seat(3, "3♥ 5♦", 200, folded: true));

        Assert.Equal([400L, 500L, 200L], outcome.Pots.Select(p => p.Amount));
        Assert.Equal([0, 1, 2], outcome.Pots.Select(p => p.Winners.Single()));
        Assert.Equal(["0 1 2", "1 2", "2"], outcome.Pots.Select(p => string.Join(' ', p.Contenders)));

        // Takes from the others: 300, 300, 0 — the third pot is seat 2's own bet coming back, and pays no rake.
        Assert.Equal([300L, 300L, 0L], outcome.Pots.Select(p => p.Shares.Single().Take));
        Assert.Equal((600L, 12L), (outcome.Collected, outcome.Rake));
        Assert.Equal([294L, 194L, -300L, -200L], outcome.Seats.Select(s => s.Net));
        Assert.Equal([0, 1, 2], outcome.Shown.Select(s => s.Seat));
    }

    [Fact]
    public void A_split_pays_the_rake_on_what_each_winner_takes_from_the_others()
    {
        // 600 split two ways: each puts in 200 and takes 300 — 100 from the seat that lost. 2 % of 100 = 2 each.
        var outcome = Settle(
            "A♠ K♦ Q♣ J♥ 10♠",
            button: 2,
            rakeBasisPoints: 200,
            Seat(0, "2♣ 3♦", 200),
            Seat(1, "4♣ 5♦", 200),
            Seat(2, "6♣ 6♦", 200));

        Assert.Equal([0, 1, 2], outcome.Pots.Single().Winners); // three straights on the board: everybody ties
        Assert.Equal((0L, 0L), (outcome.Collected, outcome.Rake));

        var two = Settle(
            "A♠ K♦ Q♣ 3♥ 3♠",
            button: 2,
            rakeBasisPoints: 200,
            Seat(0, "A♣ 2♦", 200),
            Seat(1, "A♦ 2♣", 200),
            Seat(2, "K♣ 4♦", 200));
        Assert.Equal([0, 1], two.Pots.Single().Winners);
        Assert.Equal([100L, 100L], two.Pots.Single().Shares.Select(s => s.Take));
        Assert.Equal((200L, 4L), (two.Collected, two.Rake));
        Assert.Equal([98L, 98L, -200L], two.Seats.Select(s => s.Net));
    }

    [Fact]
    public void Every_chip_of_a_seat_that_folded_above_the_seats_still_in_goes_to_the_top_pot()
    {
        var outcome = Settle(
            "2♣ 7♦ 9♥ J♠ 4♣",
            button: 0,
            rakeBasisPoints: 0,
            Seat(0, "A♠ A♦", 1_000, folded: true),
            Seat(1, "3♠ 5♣", 300),
            Seat(2, "K♠ K♦", 300));

        var pot = Assert.Single(outcome.Pots);
        Assert.Equal((1_600L, 2), (pot.Amount, pot.Winners.Single()));
        Assert.Equal([-1_000L, -300L, 1_300L], outcome.Seats.Select(s => s.Net));
    }

    [Fact]
    public void The_rake_is_rounded_down_and_the_rest_stays_with_the_winner()
    {
        var outcome = Settle("2♣ 7♦ 9♥ J♠ 4♣", button: 0, rakeBasisPoints: 200, Seat(0, "A♠ A♦", 149), Seat(1, "3♠ 5♣", 149));

        Assert.Equal((149L, 2L), (outcome.Collected, outcome.Rake));
        Assert.Equal([147L, -149L], outcome.Seats.Select(s => s.Net));
        Assert.Equal(2L, outcome.Seats[0].RakePaid);
    }

    [Fact]
    public void The_rake_never_overflows_on_the_largest_amounts_the_client_can_read()
    {
        const long most = 9_007_199_254_740_991;
        var outcome = Settle("2♣ 7♦ 9♥ J♠ 4♣", button: 0, rakeBasisPoints: RoundSetup.BasisPointsWhole, Seat(0, "A♠ A♦", most), Seat(1, "3♠ 5♣", most));

        Assert.Equal((most, most), (outcome.Collected, outcome.Rake));
        Assert.Equal([0L, -most], outcome.Seats.Select(s => s.Net));
    }

    [Fact]
    public void The_pots_shown_during_a_round_are_cut_as_the_settlement_cuts_them()
    {
        Assert.Equal([400L, 500L, 200L], Settlement.PotAmounts([(100, false), (300, false), (500, false), (200, true)]));
        Assert.Equal([1_600L], Settlement.PotAmounts([(1_000, true), (300, false), (300, false)]));
        Assert.Empty(Settlement.PotAmounts([(0, false), (0, false)]));
    }

    private static RoundOutcome Settle(string board, int button, int rakeBasisPoints, params SeatState[] seats)
    {
        var deal = new Deal(seats.Select(s => new SeatHole(s.Seat, s.Hole)), Cs(board));
        var setup = new RoundSetup(deal, seats.ToDictionary(s => s.Seat, s => s.Chips), stake: 1, rakeBasisPoints, button);
        return Settlement.Settle(setup, [.. seats], deal.Board, lastMove: null);
    }

    private static SeatState Seat(int seat, string hole, long committed, bool folded = false) =>
        new(seat, Hole(hole), Chips: committed, committed, StreetBet: 0, folded, folded ? SeatAction.Fold : SeatAction.AllIn, HasActed: true);
}
