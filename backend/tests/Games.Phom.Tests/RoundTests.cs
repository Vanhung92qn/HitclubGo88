using Games.Phom.FlatEats;
using static Games.Phom.Tests.TestCards;

namespace Games.Phom.Tests;

/// <summary>The owner's rules (2026-10-26, docs/HOP-DONG-PHOM.md §8), one by one, on rounds dealt by hand.</summary>
public sealed class RoundTests
{
    // Seat 0 plays first with ten cards; seat 1 holds K♠ K♣, 10♠ J♠ and 5♦ 6♦. The stock is drawn in this order.
    private static readonly Deal TwoSeats = DealOf(
        firstSeat: 0,
        new Dictionary<int, string>
        {
            [0] = "As 2s 3s 7h 8c 9d Jc Qh Kd 5c",
            [1] = "Ks Kc 4h 6d 10s Js 2h 9c 5d",
        },
        stockStart: "10h 6c 4d Jh Qs 8s 7d");

    [Fact]
    public void The_first_seat_holds_ten_cards_and_starts_by_throwing()
    {
        var start = Round.Start(TwoSeats, FlatEatsRules.Rules);
        var state = start.State;
        var started = Assert.IsType<RoundStarted>(Assert.Single(start.Events));
        Assert.Equal(0, started.FirstSeat);
        Assert.Equal(7, started.StockLeft);
        Assert.Empty(started.MayDeclare);
        Assert.Equal(((int?)0, TurnStep.Act, false), (state.TurnSeat, state.Step, state.IsLayingTurn));
        Assert.Equal(10, state.HandOf(0).Count);

        state.Refuses(0, Move.Draw, MoveRefusal.AlreadyTook);
        state.Refuses(0, Move.Eat, MoveRefusal.AlreadyTook);
        state.Refuses(1, Move.Discard(C("Ks")), MoveRefusal.NotYourTurn);
        state.Refuses(7, Move.Draw, MoveRefusal.NotInRound);
        state.Refuses(0, Move.Discard(C("Ks")), MoveRefusal.CardNotHeld);
        state.Refuses(0, Move.Send(S("Kd")), MoveRefusal.CannotSend);
        state.Refuses(0, Move.Lay(S("As 2s 3s")), MoveRefusal.NotLayingTurn);
        state.Refuses(0, Move.Declare, MoveRefusal.CannotDeclare);

        var thrown = Round.Apply(state, 0, Move.Discard(C("Kd")));
        Assert.Equal(new CardDiscarded(0, C("Kd"), 1), Assert.Single(thrown.Events));
        Assert.Equal(((int?)1, TurnStep.Take), (thrown.State.TurnSeat, thrown.State.Step));
        Assert.Equal((0, C("Kd")), thrown.State.LastDiscard);
    }

    [Fact]
    public void A_round_played_out_eats_lays_and_gives_the_seat_eaten_its_turns_back()
    {
        var state = Round.Start(TwoSeats, FlatEatsRules.Rules).State.Do(0, Move.Discard(C("Kd")));

        // Seat 1 eats K♦ into K♠ K♣ K♦: one stake, and the card is locked in its hand with the two that meld it.
        state.Refuses(1, Move.Discard(C("Ks")), MoveRefusal.MustTakeFirst);
        Assert.True(Round.ViewOf(state, 1).MayEat);
        var eaten = Round.Apply(state, 1, Move.Eat);
        Assert.Equal(new CardEaten(new Eat(1, 0, C("Kd"), IsFinal: false, PriceInStakes: 1)), Assert.Single(eaten.Events));
        state = eaten.State;
        Assert.Empty(state.SeatOf(0).Discards);
        Assert.Equal(S("Kd"), state.SeatOf(1).Eaten);
        state.Refuses(1, Move.Draw, MoveRefusal.AlreadyTook);
        state.Refuses(1, Move.Discard(C("Kd")), MoveRefusal.CannotDiscard);
        state.Refuses(1, Move.Discard(C("Ks")), MoveRefusal.CannotDiscard);
        state = state.Do(1, Move.Discard(C("4h")));

        // 4♥ makes no meld in seat 0's hand.
        Assert.False(Round.ViewOf(state, 0).MayEat);
        state.Refuses(0, Move.Eat, MoveRefusal.CannotEat);
        state = state.Do(0, Move.Draw).Do(0, Move.Discard(C("10h")))
            .Do(1, Move.Draw).Do(1, Move.Discard(C("6c")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("4d")))
            .Do(1, Move.Draw).Do(1, Move.Discard(C("Jh")));

        // Seat 0 has two discards on the table — its K♦ was eaten — so this is not its laying turn.
        Assert.False(state.IsLayingTurn);
        state = state.Do(0, Move.Draw).Do(0, Move.Discard(C("Qs")));

        // Seat 1's fourth turn: it lays in it, and Q♠ eaten now is the final card — four stakes.
        Assert.True(state.IsLayingTurn);
        var final = Round.Apply(state, 1, Move.Eat);
        Assert.Equal(new Eat(1, 0, C("Qs"), IsFinal: true, PriceInStakes: 4), Assert.IsType<CardEaten>(Assert.Single(final.Events)).Eat);
        state = final.State;
        state.Refuses(1, Move.Discard(C("9c")), MoveRefusal.MustLayFirst);
        state.Refuses(1, Move.Lay(S("Ks Kc 9c")), MoveRefusal.CannotLay);
        state.Refuses(1, Move.Lay(S("2h")), MoveRefusal.CannotLay);

        // No cards: the server lays the melds that leave the fewest points, each eaten card in one of its own.
        var laid = Assert.IsType<MeldsLaid>(Assert.Single(Round.Apply(state, 1, Move.Lay(CardSet.Empty)).Events));
        Assert.Equal([new LaidMeld(1, 1, Meld.Classify(S("10s Js Qs"))!), new LaidMeld(2, 1, Meld.Classify(S("Ks Kc Kd"))!)], laid.Melds);
        state = state.Do(1, Move.Lay(CardSet.Empty));
        Assert.Equal(S("6d 2h 9c 5d"), state.HandOf(1));
        state.Refuses(1, Move.Lay(S("6d 5d")), MoveRefusal.NotLayingTurn);
        state.Refuses(1, Move.Eat, MoveRefusal.AlreadyTook);
        state.Refuses(1, Move.Send(S("9c")), MoveRefusal.CannotSend);
        state = state.Do(1, Move.Discard(C("9c")));
        Assert.True(state.SeatOf(1).IsDone);

        // Seat 0 had two cards eaten, so it plays twice more — the second time right after itself: no discard of its
        // own to eat, and its laying turn.
        Assert.Equal(((int?)0, false), (state.TurnSeat, state.IsLayingTurn));
        state = state.Do(0, Move.Draw).Do(0, Move.Discard(C("8s")));
        Assert.Equal(((int?)0, true), (state.TurnSeat, state.IsLayingTurn));
        state.Refuses(0, Move.Eat, MoveRefusal.NothingToEat);
        state = state.Do(0, Move.Draw);
        state.Refuses(0, Move.Send(S("Qh")), MoveRefusal.CannotSend);
        state.Refuses(0, Move.Discard(C("Qh")), MoveRefusal.MustLayFirst);
        state = state.Do(0, Move.Lay(S("As 2s 3s")));
        state.Refuses(0, Move.Send(S("Qh")), MoveRefusal.CannotSend);
        var last = Round.Apply(state, 0, Move.Discard(C("Qh")));

        // Every seat has four discards on the table, and the stock — 4 × 2 − 1 cards — is used up.
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(last.Events)).Outcome;
        Assert.True(last.State.Stock.IsEmpty && last.State.Seats.All(s => s.Discards.Length == 4));
        Assert.Equal((RoundEnding.Played, 1, (Card?)C("Qh")), (outcome.Ending, outcome.WinnerSeat, outcome.LastDiscard));
        Assert.Equal(new SeatResult(0, S("7h 7d 8c 9d Jc 5c"), 47, ResultPlace.Second, HasLaid: true), outcome.SeatOf(0));
        Assert.Equal(new SeatResult(1, S("6d 2h 5d"), 13, ResultPlace.First, HasLaid: true), outcome.SeatOf(1));

        // Seat 0 pays the second place's stake and its two eaten cards; the rake is 2% of the place money alone.
        var settlement = Settlement.Settle(outcome, 1_000, Settlement.DefaultRakeBasisPoints);
        Assert.Equal((-6_000L, 5_980L, 20L), (settlement.Seats[0].Net, settlement.Seats[1].Net, settlement.Rake));
    }

    [Fact]
    public void A_seat_that_never_lays_is_told_it_has_no_meld_and_pays_four()
    {
        var deal = DealOf(
            0,
            new Dictionary<int, string> { [0] = "As 2s 3s 4c 4d 4h 7h 8h 10d Qs", [1] = "Ac 3c 5c 7c 9c Jc Kc 2d 6d" },
            "Kh 8d 10s Qh 9s Js 5h");
        var state = Round.Start(deal, FlatEatsRules.Rules).State;
        foreach (var (seat, card) in new[] { (0, "Qs"), (1, "Kh"), (0, "8d"), (1, "10s"), (0, "Qh"), (1, "9s") })
        {
            state = state.Step == TurnStep.Act ? state.Do(seat, Move.Discard(C(card))) : state.Do(seat, Move.Draw).Do(seat, Move.Discard(C(card)));
        }

        Assert.Equal(((int?)0, true), (state.TurnSeat, state.IsLayingTurn));
        state = state.Do(0, Move.Draw).Do(0, Move.Lay(CardSet.Empty)).Do(0, Move.Discard(C("Js")));

        // Seat 1 never has a meld: its laying turn's draw tells the table it is "móm", and it throws without laying.
        Assert.Equal(((int?)1, true), (state.TurnSeat, state.IsLayingTurn));
        var drawn = Assert.IsType<CardDrawn>(Assert.Single(Round.Apply(state, 1, Move.Draw).Events));
        Assert.True(drawn.NoMeld);
        var outcome = state.Do(1, Move.Draw).Do(1, Move.Discard(C("Kc"))).Outcome!;
        Assert.Equal(ResultPlace.First, outcome.SeatOf(0).Place);
        Assert.Equal(ResultPlace.NoMeld, outcome.SeatOf(1).Place);
        Assert.Equal(-4L, Settlement.Settle(outcome, 1, 0).Seats[1].Net);
    }

    [Fact]
    public void A_winning_hand_is_declared_and_a_hand_all_in_melds_is_a_full_win()
    {
        var win = DealOf(0, new Dictionary<int, string> { [0] = "As 2s 3s 4c 4d 4h 7h 8h 9h Kd", [1] = "Ks Kc 5h 6d 10s Js 2h 9c 5d" });
        var start = Round.Start(win, FlatEatsRules.Rules);
        Assert.Equal([0], Assert.IsType<RoundStarted>(Assert.Single(start.Events)).MayDeclare);
        Assert.Equal(9, Round.ViewOf(start.State, 0).ToLay.Count);
        var declared = Round.Apply(start.State, 0, Move.Declare);
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(declared.Events)).Outcome;
        Assert.Equal((RoundEnding.Win, 0, ResultPlace.Win, (int?)null), (outcome.Ending, outcome.WinnerSeat, outcome.SeatOf(0).Place, outcome.CoveringSeat));
        Assert.Equal(3, outcome.WinningMelds.Length);
        Assert.Equal(-5L, Settlement.Settle(outcome, 1, 0).Seats[1].Net);

        var full = DealOf(0, new Dictionary<int, string> { [0] = "As 2s 3s 4c 4d 4h 7h 8h 9h 10h", [1] = "Ks Kc 5h 6d 10s Js 2h 9c 5d" });
        var fullWin = Round.Start(full, FlatEatsRules.Rules).State.Do(0, Move.Declare).Outcome!;
        Assert.Equal(ResultPlace.FullWin, fullWin.SeatOf(0).Place);
        Assert.Equal(10, fullWin.WinningMelds.Sum(m => m.Cards.Count));
    }

    [Fact]
    public void Two_cards_out_of_a_meld_are_no_win()
    {
        // Eight cards in melds, K♦ and Q♣ over: one card too many.
        var deal = DealOf(0, new Dictionary<int, string> { [0] = "As 2s 3s 4s 7s 7c 7d 7h Kd Qc", [1] = "Ks Kc 5h 6d 10s Js 2h 9c 5d" });
        var start = Round.Start(deal, FlatEatsRules.Rules);
        Assert.Empty(Assert.IsType<RoundStarted>(Assert.Single(start.Events)).MayDeclare);
        Assert.True(Round.ViewOf(start.State, 0).ToLay.IsEmpty);
        start.State.Refuses(0, Move.Declare, MoveRefusal.CannotDeclare);
    }

    [Fact]
    public void A_dry_hand_wins_out_of_turn_until_the_seat_moves()
    {
        var deal = DealOf(0, new Dictionary<int, string> { [0] = "2h 3h 4h 7h 8c 9c Jc Qh Kd 5c", [1] = "As 4s 7s 10s Kc 3c 6d 9d Qd" });
        var start = Round.Start(deal, FlatEatsRules.Rules);
        Assert.Equal([1], Assert.IsType<RoundStarted>(Assert.Single(start.Events)).MayDeclare);
        Assert.True(Round.ViewOf(start.State, 1).MayDeclareDry);

        // Not its turn — the client offers it the moment the cards are dealt.
        var dry = start.State.Do(1, Move.Declare).Outcome!;
        Assert.Equal((RoundEnding.DryWin, 1, ResultPlace.DryWin), (dry.Ending, dry.WinnerSeat, dry.SeatOf(1).Place));
        Assert.Empty(dry.WinningMelds);

        // Once it has drawn, the dealt hand is gone.
        var moved = start.State.Do(0, Move.Discard(C("Kd"))).Do(1, Move.Draw);
        Assert.False(Round.ViewOf(moved, 1).MayDeclareDry);
        moved.Refuses(1, Move.Declare, MoveRefusal.CannotDeclare);
    }

    [Fact]
    public void A_send_goes_onto_another_seats_meld()
    {
        // Seat 1 plays first, so it lays 2-3-4♥ before seat 0's laying turn; seat 0 lays A-2-3♠ and sends 5♥ onto that run.
        var deal = DealOf(
            1,
            new Dictionary<int, string> { [0] = "As 2s 3s 5h Kc Qd Jc 9s 7d", [1] = "2h 3h 4h Ks Qc Jd 10c 8s 6d 9c" },
            "Kd Qs Jh 10d 8c 7c 5d");
        var state = Round.Start(deal, FlatEatsRules.Rules).State;
        foreach (var (seat, card) in new[] { (1, "Ks"), (0, "Kc"), (1, "Qc"), (0, "Qd"), (1, "Jd"), (0, "Jc") })
        {
            state = state.Step == TurnStep.Act ? state.Do(seat, Move.Discard(C(card))) : state.Do(seat, Move.Draw).Do(seat, Move.Discard(C(card)));
        }

        state = state.Do(1, Move.Draw).Do(1, Move.Lay(S("2h 3h 4h"))).Do(1, Move.Discard(C("10c")));
        state = state.Do(0, Move.Draw);
        state.Refuses(0, Move.Send(S("5h")), MoveRefusal.CannotSend);
        state = state.Do(0, Move.Lay(S("As 2s 3s")));
        state.Refuses(0, Move.Send(S("7d")), MoveRefusal.CannotSend);
        Assert.Equal(S("5h"), Round.ViewOf(state, 0).Sendable);
        var sent = Round.Apply(state, 0, Move.Send(S("5h")));
        var told = Assert.IsType<CardsSent>(Assert.Single(sent.Events));
        Assert.Equal((0, new SentCard(1, C("5h"))), (told.Seat, Assert.Single(told.Cards)));
        Assert.Equal(S("2h 3h 4h 5h"), sent.State.Table.Single(m => m.Id == 1).Meld.Cards);
        Assert.Equal(6, sent.State.HandOf(0).Count);
    }
}
