using System.Collections.Immutable;
using Games.XiTo.CappedFourStreets;
using Games.XiTo.UncappedThreeStreets;
using static Games.XiTo.Tests.TestCards;

namespace Games.XiTo.Tests;

/// <summary>
/// Hitclub's and Go88's Xì Tố (2007, A14): the cards chosen are turned and the third card dealt in the same step, the ante going
/// into the pots with no move closing its street; three streets are bet; a raise has no cap but what anybody could answer.
/// One deal, beside Sunwin's version: seat 0 turns up the ace — the best card alone, who opens Sunwin's first street —, seat 1
/// the eight that its third card pairs — the best two cards, who opens the 2007 betting —, seat 2 the king; seat 2 ends with
/// a straight (9 to K), seat 1 with a pair of eights, seat 0 with a pair of sevens.
/// </summary>
public sealed class UncappedThreeStreetsTests
{
    private const long Stake = 100;

    private static readonly Deal ThreeSeats = DealOf(
        "A♠ 7♣ 7♦ 9♠ 10♥",
        "8♦ K♣ 8♣ 9♦ J♥",
        "K♥ Q♣ 9♣ 10♦ J♦");

    private static readonly ImmutableDictionary<int, long> Chips = new Dictionary<int, long> { [0] = 10_000, [1] = 5_000, [2] = 3_000 }.ToImmutableDictionary();

    [Fact]
    public void Each_version_has_its_game_id_its_rules_and_the_rake_of_two_percent()
    {
        Assert.Same(CappedFourStreetsRules.Rules, XiToVariants.Of(7).Rules);
        Assert.Same(UncappedThreeStreetsRules.Rules, XiToVariants.Of(2007).Rules);
        Assert.Equal((1, (int?)20), (CappedFourStreetsRules.Rules.FirstBettingStreet, CappedFourStreetsRules.Rules.MostRaiseStakes));
        Assert.Equal((2, (int?)null), (UncappedThreeStreetsRules.Rules.FirstBettingStreet, UncappedThreeStreetsRules.Rules.MostRaiseStakes));
        Assert.All(XiToVariants.All, variant => Assert.Equal(200, variant.RakeBasisPoints));
        Assert.Equal([7, 2007], XiToVariants.All.Select(variant => variant.GameId));
        Assert.Null(XiToVariants.Find(1007));
        Assert.Throws<ArgumentOutOfRangeException>(() => XiToVariants.Of(1007));
    }

    [Fact]
    public void The_cards_turned_deal_the_third_at_once_and_the_best_two_cards_open_the_betting_with_no_closing_move()
    {
        var state = Started(ThreeSeats, Stake, 0, chipsBySeat: Chips, rules: UncappedThreeStreetsRules.Rules);

        // While the cards are chosen the ante is every seat's bet, as in Sunwin's: the client draws it so after the deal.
        Assert.Equal((RoundPhase.Reveal, 1, Stake), (state.Phase, state.Street, state.MaxBet));
        Assert.All(state.Seats, seat => Assert.Equal((Stake, Stake), (seat.Committed, seat.StreetBet)));
        state = Reveal(state, 0, C("A♠"));
        state = Reveal(state, 1, C("8♦"));
        var last = Round.Reveal(state, 2, C("K♥").Code);

        Assert.True(last.Accepted);
        Assert.Equal(3, last.Events.Length);
        Assert.Equal(new RevealChosen(2), last.Events[0]);
        var turned = Assert.IsType<CardsRevealed>(last.Events[1]);
        Assert.Null(turned.FirstSeat);
        Assert.Equal([new RevealedCard(0, C("A♠"), false), new RevealedCard(1, C("8♦"), false), new RevealedCard(2, C("K♥"), false)], turned.Cards);

        var third = Assert.IsType<StreetDealt>(last.Events[2]);
        Assert.Null(third.Closing);
        Assert.Equal(2, third.Street);
        Assert.Equal(1, third.FirstSeat);
        Assert.Equal([new PotSoFar(0, 3 * Stake)], third.Pots);
        Assert.Equal([0, 1, 2], third.Seats.Select(seat => seat.Seat));
        Assert.Equal(Cs("A♠ 7♦"), third.Seats[0].UpCards);
        Assert.Equal(Cs("8♦ 8♣"), third.Seats[1].UpCards);
        Assert.Equal(Cs("K♥ 9♣"), third.Seats[2].UpCards);
        Assert.Equal([9_900L, 4_900L, 2_900L], third.Seats.Select(seat => seat.Remaining));

        var after = last.State;
        Assert.Equal((RoundPhase.Betting, 2, (int?)1, 0L), (after.Phase, after.Street, after.TurnSeat, after.MaxBet));
        Assert.All(after.Seats, seat => Assert.Equal((Stake, 0L, false, SeatAction.None), (seat.Committed, seat.StreetBet, seat.HasActed, seat.Action)));

        // A seat sees its own three cards, and of the others their two face up — never a hole card.
        var view = Round.ViewOf(after, 0);
        Assert.Equal(Cs("A♠ 7♣ 7♦"), view.Dealt);
        Assert.Equal(C("7♣"), view.Hole);
        Assert.Equal(Cs("8♦ 8♣"), view.Others[0].UpCards);
        Assert.Equal(Cs("K♥ 9♣"), view.Others[1].UpCards);
        Assert.Equal([new PotSoFar(0, 3 * Stake)], view.Pots);
    }

    [Fact]
    public void Under_Sunwins_rules_the_same_deal_opens_its_first_street_on_the_cards_turned_with_the_ante_as_its_bet()
    {
        var state = RevealFirst(Started(ThreeSeats, Stake, 0, chipsBySeat: Chips));
        Assert.Equal((RoundPhase.Betting, 1, (int?)0, Stake), (state.Phase, state.Street, state.TurnSeat, state.MaxBet));
        Assert.All(state.Seats, seat => Assert.Equal(Stake, seat.StreetBet));
    }

    [Fact]
    public void The_time_to_choose_running_out_turns_the_cards_and_deals_the_third_in_the_same_step()
    {
        var state = Reveal(Started(ThreeSeats, Stake, 0, chipsBySeat: Chips, rules: UncappedThreeStreetsRules.Rules), 0, C("A♠"));

        var timedOut = Round.RevealTimeout(state);

        // The machine turns up the lower card: 8♦ for seat 1, Q♣ for seat 2. The eights still open.
        Assert.Equal(
            [typeof(RevealChosen), typeof(RevealChosen), typeof(CardsRevealed), typeof(StreetDealt)],
            timedOut.Events.Select(e => e.GetType()));
        var turned = (CardsRevealed)timedOut.Events[2];
        Assert.Equal([new RevealedCard(0, C("A♠"), false), new RevealedCard(1, C("8♦"), true), new RevealedCard(2, C("Q♣"), true)], turned.Cards);
        Assert.Null(turned.FirstSeat);
        var third = (StreetDealt)timedOut.Events[3];
        Assert.Equal((null, 2, 1), (third.Closing, third.Street, third.FirstSeat));
        Assert.Equal(Cs("Q♣ 9♣"), third.Seats[2].UpCards);
    }

    [Fact]
    public void When_fewer_than_two_seats_can_bet_after_the_ante_the_cards_turned_end_the_round_as_in_Sunwins()
    {
        var two = DealOf("A♠ 7♣ 7♦ 9♠ 10♥", "8♦ K♣ 8♣ 9♦ J♥");
        Dictionary<int, long> chips = new() { [0] = 10_000, [1] = Stake };
        RoundOutcome Played(XiToRuleSet rules, out ImmutableArray<RoundEvent> events)
        {
            var state = Reveal(Started(two, Stake, 0, chipsBySeat: chips, rules: rules), 0, C("A♠"));
            var last = Round.Reveal(state, 1, C("8♦").Code);
            events = last.Events;
            return last.State.Outcome!;
        }

        var outcome = Played(UncappedThreeStreetsRules.Rules, out var events);
        Assert.Equal([typeof(RevealChosen), typeof(CardsRevealed), typeof(RoundFinished)], events.Select(e => e.GetType()));
        Assert.Null(((CardsRevealed)events[1]).FirstSeat);
        Assert.Null(outcome.LastMove);
        Assert.True(outcome.Showdown);
        Assert.Equal(1, Assert.Single(outcome.Pots).Winner);
        Assert.Equal(Played(CappedFourStreetsRules.Rules, out _).Seats, outcome.Seats);
    }

    [Fact]
    public void A_raise_of_twenty_one_stakes_is_the_rules_under_2007_and_out_of_range_under_Sunwins()
    {
        var uncapped = RevealFirst(Started(ThreeSeats, Stake, 0, chipsBySeat: Chips, rules: UncappedThreeStreetsRules.Rules));

        // Seat 1 has 4,900 left and the richest other could answer 9,900: everything it has, and no cap below it.
        Assert.Equal(new RaiseRange(Stake, 4_900, 4_900), Round.RaiseRange(uncapped, 1));
        var raised = Round.Apply(uncapped, 1, Move.Raise(21 * Stake));
        Assert.True(raised.Accepted, $"{raised.Refusal}");
        var acted = Assert.IsType<SeatActed>(Assert.Single(raised.Events));
        Assert.Equal((new LastMove(1, SeatAction.Raise, 2_100, 2_800, false), 2_100L, 2), (acted.Move, acted.MaxBet, acted.NextSeat));
        Assert.Equal(MoveRefusal.RaiseOutOfRange, Round.Apply(uncapped, 1, Move.Raise(4_901)).Refusal);

        // Sunwin's: seat 0 opens on its ace, 1 to 20 stakes above the call, or everything seat 1 could answer.
        var capped = RevealFirst(Started(ThreeSeats, Stake, 0, chipsBySeat: Chips));
        Assert.Equal(new RaiseRange(Stake, 20 * Stake, 4_900), Round.RaiseRange(capped, 0));
        Assert.Equal(MoveRefusal.RaiseOutOfRange, Round.Apply(capped, 0, Move.Raise(21 * Stake)).Refusal);
        Assert.True(Round.Apply(capped, 0, Move.Raise(20 * Stake)).Accepted);
        Assert.True(Round.Apply(capped, 0, Move.Raise(4_900)).Accepted);
    }

    [Fact]
    public void A_table_that_only_checks_bets_three_streets_and_shows_its_hands()
    {
        var state = RevealFirst(Started(ThreeSeats, Stake, 0, chipsBySeat: Chips, rules: UncappedThreeStreetsRules.Rules));
        var streets = new List<StreetDealt>();
        var checks = 0;
        while (!state.IsFinished)
        {
            var result = Round.Apply(state, state.TurnSeat!.Value, Move.Check);
            Assert.True(result.Accepted, $"{result.Refusal}");
            checks++;
            streets.AddRange(result.Events.OfType<StreetDealt>());
            state = result.State;
        }

        Assert.Equal(9, checks);
        Assert.Equal([3, 4], streets.Select(street => street.Street));
        Assert.All(streets, street => Assert.NotNull(street.Closing));
        Assert.All(streets, street => Assert.Equal(1, street.FirstSeat));
        var outcome = state.Outcome!;
        Assert.True(outcome.Showdown);
        var pot = Assert.Single(outcome.Pots);
        Assert.Equal((3 * Stake, 2), (pot.Amount, pot.Winner));
        Assert.Equal([-Stake, -Stake, 2 * Stake], outcome.Seats.Select(seat => seat.Net));
    }

    [Fact]
    public void A_record_plays_again_under_its_versions_rules_only()
    {
        var state = RevealFirst(Started(ThreeSeats, Stake, 0, chipsBySeat: Chips, rules: UncappedThreeStreetsRules.Rules));
        var transcript = new XiToRoundTranscript(state.Setup);
        foreach (var seat in state.Seats)
        {
            transcript = transcript.With(RecordedStep.Revealing(seat.Seat, seat.Revealed!.Value));
        }

        while (!state.IsFinished)
        {
            var turn = state.TurnSeat!.Value;
            var move = state.Street == 3 && turn == 1 ? Move.Raise(30 * Stake) : state.SeatOf(turn).StreetBet < state.MaxBet ? Move.Call : Move.Check;
            var result = Round.Apply(state, turn, move);
            Assert.True(result.Accepted, $"seat {turn} {move}: {result.Refusal}");
            state = result.State;
            transcript = transcript.With(RecordedStep.Of(turn, move, byMachine: false));
        }

        var bytes = transcript.Encode();
        var replayed = XiToRoundTranscript.Decode(bytes, UncappedThreeStreetsRules.Rules).Replay();
        Assert.Equal(state.Outcome!.Seats, replayed.Outcome!.Seats);
        Assert.Equal(4, replayed.Street);

        // Under Sunwin's rules seat 0 opens on its ace, in the first street: the record's first move is seat 1's.
        var crossed = Assert.Throws<FormatException>(() => XiToRoundTranscript.Decode(bytes, CappedFourStreetsRules.Rules).Replay());
        Assert.Equal("Step 3 (Check of seat 1) is refused by the rules: NotYourTurn.", crossed.Message);
    }

    [Fact]
    public void A_bots_reckoning_of_a_raise_is_its_tables_version()
    {
        // Seat with 5,000 left, the street's bet 0, an opponent with 9,000: everything it has is 5,000.
        SeatMemory Memory(XiToRuleSet rules) =>
            new(C("7♣"), Cs("A♠ 7♦"), 5_000, 0, Stake, 0, 3 * Stake, [new Opponent(7, 9_000, 0, Folded: false, Cs("8♦ 8♣"))], 0, rules);

        var uncapped = Memory(UncappedThreeStreetsRules.Rules).RaiseRange!.Value;
        Assert.Equal(new RaiseRange(Stake, 5_000, 5_000), uncapped);
        Assert.True(uncapped.Allows(21 * Stake));

        var capped = Memory(CappedFourStreetsRules.Rules).RaiseRange!.Value;
        Assert.Equal(new RaiseRange(Stake, 20 * Stake, 5_000), capped);
        Assert.False(capped.Allows(21 * Stake));
        Assert.True(capped.Allows(5_000));
    }
}
