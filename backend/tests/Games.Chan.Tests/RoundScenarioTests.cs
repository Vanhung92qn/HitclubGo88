namespace Games.Chan.Tests;

/// <summary>Rounds on stacked decks: each rule of docs/THIET-KE-CHAN.md §4.2–4.3 played out, never left to chance.</summary>
public sealed class RoundScenarioTests
{
    // Five same pairs, four rank pairs and Nhị Vạn loose: waits on Nhị Vạn (face 0).
    private static readonly int[] WaitsOnTwoMyriads = [24, 24, 9, 9, 10, 10, 12, 12, 14, 14, 1, 17, 2, 18, 5, 21, 15, 23, 0];

    // Another hand waiting on Nhị Vạn, from other faces.
    private static readonly int[] AlsoWaitsOnTwoMyriads = [11, 11, 13, 13, 19, 19, 20, 20, 22, 22, 1, 17, 2, 18, 15, 23, 7, 23, 0];

    // The dealer's twenty: no win (rank 5 holds three cards); discards Ngũ Vạn (face 3), which the hands above cannot pair.
    private static readonly int[] Dealer = [6, 6, 8, 8, 16, 16, 4, 4, 3, 24, 24, 7, 7, 11, 19, 20, 22, 13, 5, 21];

    private static Card CardOf(Round round, int seat, int face) => round.Seats[seat].Hand.First(card => card.Face.Value == face);

    [Fact]
    public void The_deal_gives_the_dealer_twenty_and_each_seat_its_group()
    {
        var setup = Decks.Arrange(4, 0, [Dealer, WaitsOnTwoMyriads, AlsoWaitsOnTwoMyriads, null], [0]);
        var now = 0L;
        var round = Decks.Open(setup, ref now);

        Assert.Equal(0, round.Dealer);
        Assert.Equal(Stage.Discard, round.Stage);
        Assert.Equal(20, round.Seats[0].Hand.Length);
        Assert.All(round.Seats.Skip(1), seat => Assert.Equal(19, seat.Hand.Length));
        Assert.Equal(WaitsOnTwoMyriads.Order(), round.Seats[1].Hand.Select(card => card.Face.Value).Order());
        Assert.Equal(100 - 20 - (3 * 19), round.Stock.Length);
        Assert.Equal(0, round.Stock[0].Face.Value);
        Assert.Equal(SeatOptions.Discard, round.OptionsOf(0));
        Assert.Equal(2, round.GroupOfSeat[0]);
    }

    [Fact]
    public void Two_seats_win_on_one_drawn_card_and_the_drawer_comes_first()
    {
        var now = 0L;
        var round = Decks.Open(Decks.Arrange(4, 0, [Dealer, WaitsOnTwoMyriads, AlsoWaitsOnTwoMyriads, null], [0]), ref now);

        round = Decks.Accept(Round.Apply(round, 0, new Move.Discard(CardOf(round, 0, 3)), now));
        Assert.Equal(Stage.Turn, round.Stage);
        Assert.Equal(SeatOptions.Draw, round.OptionsOf(1));

        round = Decks.Accept(Round.Apply(round, 1, new Move.Draw(), now));
        Assert.Equal(Stage.Window, round.Stage);
        Assert.Equal(SeatOptions.DeclareWin | SeatOptions.SkipWin, round.OptionsOf(1));
        Assert.Equal(SeatOptions.DeclareWin | SeatOptions.SkipWin, round.OptionsOf(2));

        round = Decks.Accept(Round.Apply(round, 2, new Move.DeclareWin(), now));
        Assert.Equal(Stage.OverWin, round.Stage);
        Assert.Equal(Refusal.AlreadyDeclared, Round.Apply(round, 2, new Move.DeclareWin(), now).Refused);

        round = Decks.Accept(Round.Apply(round, 1, new Move.DeclareWin(), now));
        Assert.Equal(Stage.Calling, round.Stage);
        Assert.Equal(1, round.Winner);

        // The first card drawn from the stock, drawn by the winner himself: Địa Ù and Trì, on a lone wait.
        Assert.True(round.Win!.Earth);
        Assert.True(round.Win.InOwnSpot);
        Assert.Equal(PatternTally.Of((Pattern.OwnSpot, 1), (Pattern.EarthWin, 1), (Pattern.LoneWait, 1)), WinPatterns.Readings(round.Win)[0]);

        Assert.Equal(Refusal.CannotCall, Round.Apply(round, 2, new Move.CallOut(PatternTally.Of((Pattern.Plain, 1))), now).Refused);
        round = Decks.Accept(Round.Apply(round, 1, new Move.CallOut(PatternTally.Of((Pattern.LoneWait, 1), (Pattern.EarthWin, 1))), now));
        Assert.Equal(Stage.Ended, round.Stage);
        Assert.Equal(CallOutcome.Right, round.Verdict!.Outcome);
        Assert.Equal(5, round.Verdict.Points);
        Assert.Equal(Refusal.AlreadyCalled, Round.Apply(round, 1, new Move.CallOut(PatternTally.Of((Pattern.LoneWait, 1))), now).Refused);
    }

    [Fact]
    public void A_win_let_go_by_the_drawer_goes_to_the_other_and_is_remembered()
    {
        var now = 0L;
        var round = Decks.Open(Decks.Arrange(4, 0, [Dealer, WaitsOnTwoMyriads, AlsoWaitsOnTwoMyriads, null], [0]), ref now);
        round = Decks.Accept(Round.Apply(round, 0, new Move.Discard(CardOf(round, 0, 3)), now));
        round = Decks.Accept(Round.Apply(round, 1, new Move.Draw(), now));

        round = Decks.Accept(Round.Apply(round, 1, new Move.SkipWin(), now));
        Assert.True(round.Seats[1].SkippedWin);
        round = Decks.Accept(Round.Apply(round, 2, new Move.DeclareWin(), now));
        Assert.Equal(2, round.Winner);
        Assert.False(round.Win!.InOwnSpot);
    }

    [Fact]
    public void A_clock_run_out_on_a_win_lets_it_go_and_the_drawer_then_eats_or_passes()
    {
        var now = 0L;
        var round = Decks.Open(Decks.Arrange(4, 0, [Dealer, WaitsOnTwoMyriads, AlsoWaitsOnTwoMyriads, null], [0]), ref now);
        round = Decks.Accept(Round.Apply(round, 0, new Move.Discard(CardOf(round, 0, 3)), now));
        round = Decks.Accept(Round.Apply(round, 1, new Move.Draw(), now));

        now = round.NextDeadline!.Value;
        var elapsed = Round.Elapse(round, now);
        round = elapsed.Round;
        Assert.True(round.Seats[1].SkippedWin);
        Assert.True(round.Seats[2].SkippedWin);
        Assert.Equal(Stage.Drawn, round.Stage);
        Assert.Equal(SeatOptions.Eat | SeatOptions.Pass, round.OptionsOf(1));
        Assert.Equal(2, elapsed.Events.Count(e => e is RoundEvent.MachinePlayed));
    }

    [Fact]
    public void A_heaven_win_is_declared_on_the_dealt_twenty()
    {
        var now = 0L;
        var round = Decks.Open(Decks.Arrange(3, 1, [null, [.. WaitsOnTwoMyriads, 0], null], []), ref now);
        Assert.Equal(Stage.Opening, round.Stage);
        Assert.Equal(SeatOptions.DeclareWin | SeatOptions.SkipWin, round.OptionsOf(1));

        round = Decks.Accept(Round.Apply(round, 1, new Move.DeclareWin(), now));
        Assert.Equal(WinWay.AtDeal, round.Win!.Way);
        round = Decks.Accept(Round.Apply(round, 1, new Move.CallOut(PatternTally.Of((Pattern.HeavenWin, 1))), now));
        Assert.Equal(CallOutcome.Right, round.Verdict!.Outcome);
        Assert.Equal(4, round.Verdict.Points);
    }

    [Fact]
    public void A_heaven_win_let_go_leaves_the_dealer_to_discard()
    {
        var now = 0L;
        var round = Decks.Open(Decks.Arrange(3, 1, [null, [.. WaitsOnTwoMyriads, 0], null], []), ref now);
        round = Decks.Accept(Round.Apply(round, 1, new Move.SkipWin(), now));
        Assert.Equal(Stage.Discard, round.Stage);
        Assert.True(round.Seats[1].SkippedWin);
    }

    [Fact]
    public void A_claim_takes_the_discard_and_the_returned_card_goes_on_from_the_victims_spot()
    {
        int[] threeFiveMyriads = [3, 3, 3, 9, 9, 10, 10, 12, 12, 14, 14, 1, 17, 2, 18, 15, 23, 0, 6];
        var now = 0L;
        var round = Decks.Open(Decks.Arrange(3, 0, [Dealer, null, threeFiveMyriads], []), ref now);

        var fiveMyriads = CardOf(round, 0, 3);
        round = Decks.Accept(Round.Apply(round, 0, new Move.Discard(fiveMyriads), now));
        Assert.Equal(Stage.Window, round.Stage);
        Assert.Equal(SeatOptions.Claim | SeatOptions.SkipClaim, round.OptionsOf(2));
        Assert.Equal(SeatOptions.None, round.OptionsOf(1));
        Assert.Equal(Refusal.CannotClaim, Round.Apply(round, 1, new Move.Claim(), now).Refused);

        round = Decks.Accept(Round.Apply(round, 2, new Move.Claim(), now));
        Assert.Equal(Stage.Return, round.Stage);
        Assert.Equal(1, round.Seats[2].Claims);
        var claimed = Assert.Single(round.Seats[2].Laid);
        Assert.Equal(LaidKind.Claimed, claimed.Kind);
        Assert.Equal(fiveMyriads, claimed.Taken);
        Assert.Empty(round.Seats[0].Spot);

        var returned = CardOf(round, 2, 0);
        round = Decks.Accept(Round.Apply(round, 2, new Move.ReturnCard(returned), now));
        Assert.Equal(Stage.Turn, round.Stage);
        Assert.Equal(1, round.Actor);
        Assert.Equal(returned, round.Offered);
        Assert.Equal([returned], round.Seats[0].Spot);
    }

    [Fact]
    public void A_round_the_machine_plays_alone_ends_when_the_stock_is_down_to_one()
    {
        var random = new Random(408);
        var round = Round.Start(RandomRounds.Setup(random, 4), 0).Round;
        while (round.Stage != Stage.Ended)
        {
            round = Round.Elapse(round, round.NextDeadline!.Value).Round;
        }

        Assert.Equal(DrawReason.StockOut, round.DrawnBy);
        Assert.Single(round.Stock);
        Assert.Null(round.Winner);
        Assert.All(round.Seats, seat => Assert.Empty(seat.Faults));
    }

    [Fact]
    public void Moves_out_of_turn_or_with_wrong_cards_are_refused_and_change_nothing()
    {
        var now = 0L;
        var round = Decks.Open(Decks.Arrange(4, 0, [Dealer, WaitsOnTwoMyriads, AlsoWaitsOnTwoMyriads, null], [0]), ref now);

        Assert.Equal(Refusal.NotYourTurn, Round.Apply(round, 1, new Move.Draw(), now).Refused);
        Assert.Equal(Refusal.BadCard, Round.Apply(round, 0, new Move.Discard(CardOf(round, 1, 9)), now).Refused);
        Assert.Equal(Refusal.CannotClaim, Round.Apply(round, 1, new Move.Claim(), now).Refused);
        Assert.Equal(Refusal.CannotWin, Round.Apply(round, 1, new Move.DeclareWin(), now).Refused);
        Assert.Equal(Refusal.CannotCall, Round.Apply(round, 3, new Move.CallOut(PatternTally.Empty), now).Refused);
        Assert.Equal(Refusal.NotYourTurn, Round.Apply(round, 9, new Move.Draw(), now).Refused);

        var refused = Round.Apply(round, 1, new Move.Draw(), now);
        Assert.Same(round, refused.Round);
        Assert.Empty(refused.Events);

        round = Decks.Accept(Round.Apply(round, 0, new Move.Discard(CardOf(round, 0, 3)), now));
        Assert.Equal(Refusal.BadCard, Round.Apply(round, 1, new Move.Eat(CardOf(round, 1, 9)), now).Refused);
    }

    [Fact]
    public void A_flagged_seat_is_refused_and_played_by_the_machine()
    {
        for (var seed = 0; ; seed++)
        {
            var random = new Random(seed);
            var setup = RandomRounds.Setup(random, 4);
            Round? flaggedRound = null;
            RandomRounds.Play(random, setup, round => flaggedRound ??= round.Stage != Stage.Ended && round.Seats.Any(seat => seat.Flagged) ? round : null);
            if (flaggedRound is null)
            {
                continue;
            }

            var flagged = flaggedRound.Seats.Select((seat, index) => (seat, index)).First(pair => pair.seat.Flagged).index;
            Assert.Equal(Refusal.Flagged, Round.Apply(flaggedRound, flagged, new Move.Draw(), 0).Refused);
            Assert.DoesNotContain(flaggedRound.Awaited, entry => entry.Seat == flagged);
            return;
        }
    }
}
