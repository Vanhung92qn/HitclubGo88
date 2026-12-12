using System.Collections.Immutable;
using static Games.TienLen.Tests.TestCards;
using static Games.TienLen.Tests.TestRounds;

namespace Games.TienLen.Tests;

/// <summary>
/// Chop money in the round's one settlement — the owner's decision of 2026-10-10, "chặt nào tính chặt đó"
/// (docs/soat/p6/tien-chat.md §4.1): every chop is its own bill, owed by the seat that was chopped to the seat that chopped,
/// whoever wins; nothing moves at the chop, and at the end every seat has ONE net, of either sign, with
/// <c>Σ nets + rake = 0</c>. The two worked examples of the note (§4.4, option A) are played from a deal, move by move,
/// and settled to the coin; the rules follow one by one.
/// </summary>
public sealed class ChopMoneyTests
{
    private const long Stake = 1_000;
    private const int TwoPercent = LightBombsRules.DefaultRakeBasisPoints;

    private const int An = 0;
    private const int Binh = 1;
    private const int Chi = 2;
    private const int Dung = 3;

    private static SettlementLine Line(SettlementReason reason, int count, int cards) => new(reason, count, cards, cards * Stake);

    private static SeatSettlement SeatOf(RoundSettlement settlement, int seat) => settlement.Seats.Single(s => s.Seat == seat);

    // A round that was played: the winner holds nothing, every other seat what the test gives it.
    private static RoundOutcome Played(int winner, string finishingPlay, string[] hands, params Chop[] chops) =>
        new(winner, instantWin: null, Combo(finishingPlay), [.. hands.Select((cards, seat) => new SeatHand(seat, Cards(cards)))], LightBombsRules.OtherRounds) { Chops = [.. chops] };

    /// <summary>
    /// The note's worked example, table 1,000, four seats: "An plays 2♥. Bình chops with ba đôi thông. Chi chops Bình with
    /// tứ quý. Later Dũng goes out first; An holds 3 cards, Bình 2, Chi 4 (no 2, no hàng left)." Option A: An → Bình 6,000
    /// (a red two), Bình → Chi 6,000 (three pair-straights); end bills 3,000 + 2,000 + 4,000 to Dũng, rake 180.
    /// An −9,000 · Bình −2,000 · Chi +2,000 (not the winner) · Dũng +8,820 · house 180 · sum 0.
    /// </summary>
    [Fact]
    public void The_chain_of_the_note_An_chopped_by_Binh_chopped_by_Chi_is_settled_to_the_coin()
    {
        var start = Round.Start(
            DealOf(
                firstSeat: An,
                "3s 4s 5s 6s 7s 8s 9s 10s Js 2h 5h 6c Jd",
                "3c 3d 4c 4d 5c 5d 2s 6h 7h 8h 9h Qs Ks",
                "As Ac Ad Ah 6d 7d 8d 9d 10d Qc Qd Kc Kd",
                "7c 8c 9c 10c Jc 3h 10h Jh Qh Kh 4h 2c 2d"),
            LightBombsRules.OtherRounds);
        Assert.IsType<RoundStarted>(Assert.Single(start.Events));

        var beforeTheChops = start.State.After((An, "3s 4s 5s 6s 7s 8s 9s 10s Js"), (Binh, Pass), (Chi, Pass), (Dung, Pass), (An, "2h"));
        var binhChops = beforeTheChops.Move(Binh, "3c 3d 4c 4d 5c 5d");
        var chiChops = binhChops.State.Move(Chi, "As Ac Ad Ah");
        var state = chiChops.State.After(
            (Dung, Pass), (An, Pass), (Binh, Pass),
            (Chi, "6d 7d 8d 9d 10d"), (Dung, "7c 8c 9c 10c Jc"), (An, Pass), (Binh, Pass), (Chi, Pass),
            (Dung, "3h"), (An, Pass), (Binh, "2s"), (Chi, Pass), (Dung, Pass),
            (Binh, "6h 7h 8h 9h"), (Chi, Pass), (Dung, "10h Jh Qh Kh"), (An, Pass), (Binh, Pass),
            (Dung, "4h"), (An, Pass), (Binh, Pass), (Chi, Pass),
            (Dung, "2c 2d"));

        // On the table: each chop is told on its own play, with its price - 6 cards, 6,000 at this table.
        Assert.Equal(new Chop(Binh, An, Combo("2h"), 6), binhChops.Chop);
        Assert.Equal(new Chop(Chi, Binh, Combo("3c 3d 4c 4d 5c 5d"), 6) { ChopsAChop = true }, chiChops.Chop);

        var outcome = state.Outcome!;
        Assert.Equal(Dung, outcome.WinnerSeat);
        Assert.Equal([binhChops.Chop!, chiChops.Chop!], outcome.Chops);
        Assert.Equal((3, 2, 4), (state.HandOf(An).Count, state.HandOf(Binh).Count, state.HandOf(Chi).Count));

        var settlement = CardCountSettlement.Settle(outcome, Stake, TwoPercent);

        Assert.Equal([-9_000, -2_000, 2_000, 8_820], settlement.Seats.Select(seat => seat.Net));
        Assert.Equal(9_000, settlement.Collected);
        Assert.Equal(180, settlement.Rake);
        Assert.Equal(0, settlement.Seats.Sum(seat => seat.Net) + settlement.Rake);
        Assert.Equal(outcome.Chops, settlement.Chops);

        // Every seat's sum, by its parts.
        Assert.Equal([Line(SettlementReason.CardsLeft, 3, 3), Line(SettlementReason.ChopPaid, 1, 6)], SeatOf(settlement, An).Owes);
        Assert.Empty(SeatOf(settlement, An).Receives);
        Assert.Equal([Line(SettlementReason.CardsLeft, 2, 2), Line(SettlementReason.ChopPaid, 1, 6)], SeatOf(settlement, Binh).Owes);
        Assert.Equal([Line(SettlementReason.ChopReceived, 1, 6)], SeatOf(settlement, Binh).Receives);
        Assert.Equal([Line(SettlementReason.CardsLeft, 4, 4)], SeatOf(settlement, Chi).Owes);
        Assert.Equal([Line(SettlementReason.ChopReceived, 1, 6)], SeatOf(settlement, Chi).Receives);
        Assert.Empty(SeatOf(settlement, Dung).Owes);
        Assert.Equal([Line(SettlementReason.Collected, 3, 9)], SeatOf(settlement, Dung).Receives);
        Assert.Equal([0, 0, 0, 180], settlement.Seats.Select(seat => seat.RakePaid));
    }

    /// <summary>
    /// The note's simple case, table 1,000: "An's 2♥ chopped by Bình's tứ quý; Chi wins; An 3 cards, Bình 5, Dũng 7."
    /// An −9,000 · Bình +1,000 · Dũng −7,000 · Chi +14,700 · house 300.
    /// </summary>
    [Fact]
    public void The_simple_case_of_the_note_a_red_two_chopped_by_a_four_of_a_kind_is_settled_to_the_coin()
    {
        var start = Round.Start(
            DealOf(
                firstSeat: An,
                "3s 4s 5s 6s 7s 8s 9s 10s Js 2h Qs 7c 3d",
                "Ks Kc Kd Kh 3c 4c 5c 6c As Ac 9c 10d Jd",
                "2s 2c 2d 3h 4h 5h 6h 7h 8h 9h 10h Jh Qh",
                "4d 5d 6d 7d 8c 8d 9d 10c Jc Qc Qd Ad Ah"),
            LightBombsRules.OtherRounds);
        Assert.IsType<RoundStarted>(Assert.Single(start.Events));

        var chop = start.State
            .After((An, "3s 4s 5s 6s 7s 8s 9s 10s Js"), (Binh, Pass), (Chi, Pass), (Dung, Pass), (An, "2h"))
            .Move(Binh, "Ks Kc Kd Kh");
        var state = chop.State.After(
            (Chi, Pass), (Dung, Pass), (An, Pass),
            (Binh, "3c 4c 5c 6c"), (Chi, Pass), (Dung, "4d 5d 6d 7d"), (An, Pass), (Binh, Pass),
            (Dung, "8c 8d"), (An, Pass), (Binh, Pass), (Chi, "2s 2c"), (Dung, Pass),
            (Chi, "3h 4h 5h 6h 7h"), (Dung, Pass), (An, Pass), (Binh, Pass),
            (Chi, "8h 9h 10h Jh Qh"), (Dung, Pass), (An, Pass), (Binh, Pass),
            (Chi, "2d"));

        Assert.Equal(new Chop(Binh, An, Combo("2h"), 6), chop.Chop);
        Assert.Equal((3, 5, 7), (state.HandOf(An).Count, state.HandOf(Binh).Count, state.HandOf(Dung).Count));

        var settlement = CardCountSettlement.Settle(state.Outcome!, Stake, TwoPercent);

        Assert.Equal([-9_000, 1_000, 14_700, -7_000], settlement.Seats.Select(seat => seat.Net));
        Assert.Equal(15_000, settlement.Collected);
        Assert.Equal(300, settlement.Rake);
        Assert.Equal(0, settlement.Seats.Sum(seat => seat.Net) + settlement.Rake);
    }

    /// <summary>"Owed whoever wins the game" — and "the winner can be negative": a winner that was chopped pays like anybody.</summary>
    [Fact]
    public void A_chop_is_owed_whoever_wins_so_the_winner_itself_can_end_below_zero()
    {
        // Seat 0 goes out; earlier its pair of red twos was chopped by seat 1, which still holds one card.
        var settlement = CardCountSettlement.Settle(
            Played(winner: 0, "9h", [string.Empty, "4s"], new Chop(ChopperSeat: 1, ChoppedSeat: 0, Combo("2d 2h"), 12)), Stake, TwoPercent);

        var winner = SeatOf(settlement, 0);
        Assert.Equal([Line(SettlementReason.ChopPaid, 1, 12)], winner.Owes);
        Assert.Equal([Line(SettlementReason.Collected, 1, 1)], winner.Receives);
        Assert.Equal(20, winner.RakePaid);
        Assert.Equal(-11_020, winner.Net);          // 1,000 collected − 20 rake − 12,000 chopped
        Assert.Equal(11_000, SeatOf(settlement, 1).Net);   // 12,000 for its chop − 1,000 for its card
        Assert.Equal(0, settlement.Seats.Sum(seat => seat.Net) + settlement.Rake);
    }

    /// <summary>"A net can be exactly 0."</summary>
    [Fact]
    public void A_seat_that_owes_as_much_as_it_is_owed_ends_at_exactly_zero()
    {
        // Seat 1 holds three cards (3,000) and chopped a black two of seat 2 (3,000).
        var settlement = CardCountSettlement.Settle(
            Played(winner: 0, "9h", [string.Empty, "4s 6c 9d", "5s"], new Chop(1, 2, Combo("2s"), 3)), Stake, TwoPercent);

        Assert.Equal(0, SeatOf(settlement, 1).Net);
        Assert.Equal(-4_000, SeatOf(settlement, 2).Net);
        Assert.Equal(3_920, SeatOf(settlement, 0).Net);   // 4,000 collected − 2%
        Assert.Equal(0, settlement.Seats.Sum(seat => seat.Net) + settlement.Rake);
    }

    /// <summary>
    /// "NO rake on chop money: the rake stays on what the winner collects from the end-of-game bills, rounded down, exactly
    /// as today." A hundred coins of chop money for every coin of cards left: the rake is 2% of the cards left.
    /// </summary>
    [Fact]
    public void No_rake_is_taken_from_chop_money()
    {
        var chops = new[] { new Chop(1, 2, Combo("7s 7c 7d 7h"), 10), new Chop(2, 1, Combo("8s 8c 8d 8h"), 10), new Chop(0, 1, Combo("2d 2h"), 12) };
        var outcome = Played(winner: 0, "9h", [string.Empty, "4s", "5s"], chops);

        var settlement = CardCountSettlement.Settle(outcome, Stake, TwoPercent);
        var without = CardCountSettlement.Settle(outcome with { Chops = [] }, Stake, TwoPercent);

        Assert.Equal(2_000, settlement.Collected);
        Assert.Equal(40, settlement.Rake);
        Assert.Equal((without.Collected, without.Rake), (settlement.Collected, settlement.Rake));
        // The winner's own chop income is not raked either: 2,000 − 40 collected, 12,000 for its chop.
        Assert.Equal(13_960, SeatOf(settlement, 0).Net);
        Assert.Equal(40, settlement.Seats.Sum(seat => seat.RakePaid));
    }

    /// <summary>"If C chops B's hàng, B owes C the price of B's hàng, and what A owes B stands. Nothing is ever cancelled or refunded."</summary>
    [Fact]
    public void A_chop_that_is_chopped_in_turn_is_still_owed_and_each_seat_has_one_line_for_what_it_pays_and_one_for_what_it_receives()
    {
        // Seat 1 chopped seat 0's red two with a four of a kind, twice; seat 2 chopped both of seat 1's fours of a kind.
        var chops = new[]
        {
            new Chop(1, 0, Combo("2d"), 6), new Chop(2, 1, Combo("7s 7c 7d 7h"), 10),
            new Chop(1, 0, Combo("2h"), 6), new Chop(2, 1, Combo("8s 8c 8d 8h"), 10),
        };

        var settlement = CardCountSettlement.Settle(Played(winner: 3, "9h", ["4s", "5s", "6s", string.Empty], chops), Stake, TwoPercent);

        Assert.Equal([Line(SettlementReason.CardsLeft, 1, 1), Line(SettlementReason.ChopPaid, 2, 12)], SeatOf(settlement, 0).Owes);
        Assert.Equal([Line(SettlementReason.CardsLeft, 1, 1), Line(SettlementReason.ChopPaid, 2, 20)], SeatOf(settlement, 1).Owes);
        Assert.Equal([Line(SettlementReason.ChopReceived, 2, 12)], SeatOf(settlement, 1).Receives);
        Assert.Equal([Line(SettlementReason.ChopReceived, 2, 20)], SeatOf(settlement, 2).Receives);
        Assert.Equal([-13_000, -9_000, 19_000, 2_940], settlement.Seats.Select(seat => seat.Net));
        Assert.Equal(60, settlement.Rake);
    }

    /// <summary>"The play that ENDS the game can be a chop and still pays."</summary>
    [Fact]
    public void A_chop_made_by_the_play_that_ends_the_round_is_paid()
    {
        var state = Started(DealWith(
                firstSeat: 0,
                "3c 4c 5c 6c 7c 8c 9c 10c Jc",
                "3h 4h 5h 6h 7h 8h 9h 10h Jh Ks Kc Kd Kh",
                "4d 5d 6d 7d 8d 9d 10d Jd Qd 2h"))
            .After(
                (0, "3c 4c 5c 6c 7c 8c 9c 10c Jc"), (1, "3h 4h 5h 6h 7h 8h 9h 10h Jh"), (2, "4d 5d 6d 7d 8d 9d 10d Jd Qd"),
                (0, Pass), (1, Pass), (2, "2h"), (0, Pass), (1, "Ks Kc Kd Kh"));

        var settlement = CardCountSettlement.Settle(state.Outcome!, Stake, rakeBasisPoints: 0);

        // Seat 2 holds three cards and owes the red two the winner's last play chopped; seat 0 holds four cards.
        Assert.Equal([Line(SettlementReason.CardsLeft, 3, 3), Line(SettlementReason.ChopPaid, 1, 6)], SeatOf(settlement, 2).Owes);
        Assert.Equal([Line(SettlementReason.Collected, 2, 7), Line(SettlementReason.ChopReceived, 1, 6)], SeatOf(settlement, 1).Receives);
        Assert.Equal([-4_000, 13_000, -9_000], settlement.Seats.Select(seat => seat.Net));
    }

    /// <summary>"'Đút 3 bích' does not double chop money."</summary>
    [Fact]
    public void Going_out_on_the_three_of_spades_doubles_the_cards_left_and_not_the_chop_money()
    {
        var chop = new Chop(0, 1, Combo("2d"), 6);

        var doubled = CardCountSettlement.Settle(Played(winner: 0, "3s", [string.Empty, "4s 6c 9d Jh Kd"], chop), Stake, TwoPercent);
        var plain = CardCountSettlement.Settle(Played(winner: 0, "9h", [string.Empty, "4s 6c 9d Jh Kd"], chop), Stake, TwoPercent);

        Assert.Equal(
            [Line(SettlementReason.CardsLeft, 5, 5), Line(SettlementReason.ThreeOfSpadesFinish, 1, 5), Line(SettlementReason.ChopPaid, 1, 6)],
            SeatOf(doubled, 1).Owes);
        Assert.Equal(-16_000, SeatOf(doubled, 1).Net);   // 5 cards twice, the chop once
        Assert.Equal(-11_000, SeatOf(plain, 1).Net);
    }

    /// <summary>
    /// "A chopped 2 or hàng has left the hand, so it is not charged again as 'thối'": the seat pays for the two that was
    /// chopped, and for the two it still holds — each once. An outcome in which chopped cards are still held is refused.
    /// </summary>
    [Fact]
    public void What_was_chopped_has_left_the_hand_and_is_not_charged_again_as_held()
    {
        var chopped = new Chop(0, 1, Combo("2h"), 6);

        var settlement = CardCountSettlement.Settle(Played(winner: 0, "9h", [string.Empty, "4s 2d"], chopped), Stake, TwoPercent);

        // Two cards (2), the red two still held (6), the red two that was chopped (6).
        Assert.Equal(
            [Line(SettlementReason.CardsLeft, 2, 2), Line(SettlementReason.HeldRedTwo, 1, 6), Line(SettlementReason.ChopPaid, 1, 6)],
            SeatOf(settlement, 1).Owes);
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(Played(winner: 0, "9h", [string.Empty, "4s 2h"], chopped), Stake, TwoPercent));
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(Played(winner: 0, "9h", [string.Empty, "4s", "2h"], chopped), Stake, TwoPercent));
    }

    /// <summary>"An instant win has no chop."</summary>
    [Fact]
    public void A_round_won_at_the_deal_is_settled_without_chops_and_refuses_one()
    {
        var instant = new RoundOutcome(
            winnerSeat: 0,
            InstantWinKind.SixPairs,
            finishingPlay: null,
            [new SeatHand(0, Cards("3s 3d 4s 4c 5s 5c 8s 8c 9s 9d Jd Jc Kd")), new SeatHand(1, Cards("3h 4h 5h 6h 8h 9h 10h Jh Qh Kh Ah Qd Ks"))], LightBombsRules.OtherRounds);

        var settlement = CardCountSettlement.Settle(instant, Stake, TwoPercent);

        Assert.Empty(settlement.Chops);
        Assert.Equal([25_480, -26_000], settlement.Seats.Select(seat => seat.Net));
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(instant with { Chops = [new Chop(0, 1, Combo("2h"), 6)] }, Stake, TwoPercent));

        // Not because its seats still hold thirteen cards: an outcome that says "won at the deal" has no chop, whatever
        // hands it is given.
        var claimed = new RoundOutcome(0, InstantWinKind.SixPairs, finishingPlay: null, [new SeatHand(0, Cards("3s")), new SeatHand(1, Cards("4s"))], LightBombsRules.OtherRounds);
        Assert.Equal([25_480, -26_000], CardCountSettlement.Settle(claimed, Stake, TwoPercent).Seats.Select(seat => seat.Net));
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(claimed with { Chops = [new Chop(0, 1, Combo("2h"), 6)] }, Stake, TwoPercent));
    }

    /// <summary>
    /// A chop the round cannot have made is an error of the caller, never a debt: its two seats are seats of the round, two
    /// of them, each of which has played a card; what it names can be chopped, at its own price; and its cards are chopped once.
    /// </summary>
    [Fact]
    public void A_chop_that_the_round_cannot_have_made_is_refused()
    {
        string[] hands = [string.Empty, "4s 6c", "5s 7c"];
        void Refused(string[] held, params Chop[] chops) =>
            Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(Played(winner: 0, "9h", held, chops), Stake, TwoPercent));

        Assert.Equal(-8_000, SeatOf(CardCountSettlement.Settle(Played(0, "9h", hands, new Chop(2, 1, Combo("2h"), 6)), Stake, TwoPercent), 1).Net);
        Refused(hands, new Chop(2, 5, Combo("2h"), 6));                                    // the chopped seat is not in the round
        Refused(hands, new Chop(7, 1, Combo("2h"), 6));                                    // nor is the chopper
        Refused(hands, new Chop(1, 1, Combo("2h"), 6));                                    // a seat does not chop itself
        Refused(hands, new Chop(2, 1, Combo("2h"), 5));                                    // not the price of a red two: below it,
        Refused(hands, new Chop(2, 1, Combo("2h"), 7));                                    // above it,
        Refused(hands, new Chop(2, 1, Combo("2h"), 0));                                    // or nothing
        Refused(hands, new Chop(2, 1, Combo("Ah"), 6));                                    // an ace is not chopped
        Refused(hands, new Chop(2, 1, Combo("2s 2c 2h"), 12));                             // nothing chops three twos
        Refused(hands, new Chop(2, 1, Combo("2h"), 6), new Chop(1, 2, Combo("2h"), 6));    // the same card chopped twice
        Refused(hands, new Chop(2, 1, Combo("2d 2h"), 12), new Chop(0, 2, Combo("2h"), 6));
    }

    /// <summary>
    /// "Cóng": a seat that still holds its thirteen cards never played, so nothing of its was ever on the table to be
    /// chopped, and it never chopped. Its worst case stays the 100 cards of <see cref="MaximumLossTests"/>.
    /// </summary>
    [Fact]
    public void A_seat_that_never_played_is_in_no_chop()
    {
        const string Thirteen = "3c 4d 5d 6s 7s 8s 9c 10c Js Qs Ks As 3d";
        string[] hands = [string.Empty, Thirteen, "5s"];

        Assert.Equal(-26_000, SeatOf(CardCountSettlement.Settle(Played(0, "9h", hands), Stake, TwoPercent), 1).Net);
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(Played(0, "9h", hands, new Chop(2, 1, Combo("2h"), 6)), Stake, TwoPercent));
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(Played(0, "9h", hands, new Chop(1, 2, Combo("2h"), 6)), Stake, TwoPercent));
    }

    /// <summary>
    /// The hold: what a seat OWES — its end-of-round bill and its chop debts together — is never above the maximum loss.
    /// On an outcome a round can produce: the costliest seat that was chopped (<see cref="MaximumLossTests"/> finds it and
    /// plays it). Nine cards against a winner out on the 3♠ (18), the four twos (18 + 10), a four of a kind (10), and a
    /// four of a kind that was chopped (10): 66, the chop debt counted in, far within the 100 the server holds.
    /// <para>
    /// This test once settled twelve cards in hand AND two fours of a kind chopped out of them — twenty cards of a hand of
    /// thirteen — as "92, within", and a third four of a kind as "102, refused by the guard at the hold". No round makes
    /// either: both are now refused for what they are
    /// (<see cref="A_seat_has_thirteen_cards_what_it_holds_and_what_was_chopped_out_of_it_together"/>). The guard at the
    /// hold itself is in the type: <see cref="A_seat_that_owes_more_than_the_maximum_loss_cannot_be_built"/>.
    /// </para>
    /// </summary>
    [Fact]
    public void What_a_seat_owes_with_its_chop_debts_is_never_above_the_maximum_loss()
    {
        const string Nine = "2s 2c 2d 2h Ks Kc Kd Kh 9d";

        var settlement = CardCountSettlement.Settle(
            Played(winner: 0, "3s", [string.Empty, Nine], new Chop(0, 1, Combo("4s 4c 4d 4h"), 10)), Stake, TwoPercent);

        Assert.Equal(Line(SettlementReason.ChopPaid, 1, 10), SeatOf(settlement, 1).Owes[^1]);
        Assert.Equal(66, SeatOf(settlement, 1).OwedInUnits);
        Assert.Equal(-66_000, SeatOf(settlement, 1).Net);
        Assert.True(-SeatOf(settlement, 1).Net <= LightBombsRules.Prices.MaximumLoss(Stake, players: 2));
        Assert.Equal(100, LightBombsRules.MaximumBillInCards);
    }

    /// <summary>
    /// A seat is dealt thirteen cards. What it still holds and what was chopped out of its hand are different cards of
    /// those thirteen — and for the winner so is the play it went out with, which nothing was played after and so nothing
    /// chopped. An outcome that needs a fourteenth card is no round: it is refused, never weighed against the hold.
    /// </summary>
    [Fact]
    public void A_seat_has_thirteen_cards_what_it_holds_and_what_was_chopped_out_of_it_together()
    {
        var fours = new Chop(0, 1, Combo("4s 4c 4d 4h"), 10);
        var fives = new Chop(0, 1, Combo("5s 5c 5d 5h"), 10);

        // Twelve cards in hand and two fours of a kind chopped out of them: twenty cards.
        Impossible(Played(winner: 0, "3s", [string.Empty, "2s 2c 2d 2h Ks Kc Kd Kh As Ac Ad Ah"], fours, fives));
        // The edge: nine in hand and four chopped are thirteen; ten in hand are one too many.
        Assert.Equal(66, SeatOf(Settled(Played(winner: 0, "3s", [string.Empty, "2s 2c 2d 2h Ks Kc Kd Kh 9d"], fours)), 1).OwedInUnits);
        Impossible(Played(winner: 0, "3s", [string.Empty, "2s 2c 2d 2h Ks Kc Kd Kh 9d 10d"], fours));

        // The winner holds nothing, but it went out with a card of its own: twelve of its cards were chopped at most.
        Chop[] twelve = [new(1, 0, Combo("4s 4c 4d 4h"), 10), new(1, 0, Combo("5s 5c 5d 5h"), 10), new(2, 0, Combo("6s 6c 6d 6h"), 10)];
        string[] hands = [string.Empty, "3c", "3d"];
        Assert.Equal(30, SeatOf(Settled(Played(winner: 0, "9h", hands, twelve)), 0).OwedInUnits);
        Impossible(Played(winner: 0, "9h", hands, [.. twelve, new Chop(2, 0, Combo("2h"), 6)]));
        // And when it went out with two cards, eleven.
        Impossible(Played(winner: 0, "9d 9h", hands, twelve));
    }

    /// <summary>
    /// Nothing is played after the play that ends the round, so that play is never chopped: a chop that names one of its
    /// cards cannot have happened. (The reviewer's forged outcome, docs/soat/p6/rc1-chop.md CM-2: the winner paying for a
    /// four of a kind that holds the very card it went out on.)
    /// </summary>
    [Fact]
    public void The_play_that_ended_the_round_is_in_no_chop()
    {
        string[] hands = [string.Empty, "4s"];

        Impossible(Played(winner: 0, "9h", hands, new Chop(1, 0, Combo("9s 9c 9d 9h"), 10)));
        Impossible(Played(winner: 0, "9d 9h", hands, new Chop(1, 0, Combo("9s 9c 9d 9h"), 10)));
        // Another four of a kind of the winner's, chopped earlier, is a debt like any other.
        Assert.Equal(-9_020, SeatOf(Settled(Played(winner: 0, "9h", hands, new Chop(1, 0, Combo("8s 8c 8d 8h"), 10))), 0).Net);
    }

    /// <summary>
    /// A chop is made with a bomb, and the bomb was the chopper's own cards: four at least — a four of a kind chops a two,
    /// a pair of twos, three pair-straights and a smaller four of a kind — and eight when what it chopped is the four twos
    /// or four pair-straights, which only four pair-straights chop. The outcome does not say which bomb it was, so this
    /// is what can be checked: the cards a seat holds, the cards chopped out of it, the play it went out with and the
    /// FEWEST cards its chops took are thirteen at most. A bomb the outcome may already name is not counted twice: the
    /// thing chopped out of the same seat by the very next chop (a chop that was chopped in turn), and the play that
    /// ended the round when the chop is the round's last.
    /// </summary>
    [Fact]
    public void A_seat_that_chopped_had_the_cards_of_the_bombs_it_chopped_with()
    {
        const string Five = "10c Js Qs Ks As";
        const string Six = "10c Js Qs Ks As Ac";
        const string Nine = "3c 4d 5d 6s 10c Js Qs Ks As";
        const string Ten = "3c 4d 5d 6s 10c Js Qs Ks As Ac";
        var redTwo = new Chop(ChopperSeat: 1, ChoppedSeat: 0, Combo("2h"), 6);

        // A bomb is four cards at least: nine cards still in hand leave room for one, ten do not.
        Settled(Played(winner: 0, "9h", [string.Empty, Nine], redTwo));
        Impossible(Played(winner: 0, "9h", [string.Empty, Ten], redTwo));
        // Two chops, two bombs: five cards in hand, not six.
        Settled(Played(winner: 0, "9h", [string.Empty, Five], redTwo, new Chop(1, 0, Combo("2d"), 6)));
        Impossible(Played(winner: 0, "9h", [string.Empty, Six], redTwo, new Chop(1, 0, Combo("2d"), 6)));
        // Only four pair-straights, eight cards, chop the four twos - or four pair-straights.
        Settled(Played(winner: 0, "9h", [string.Empty, Five], new Chop(1, 0, Combo("2s 2c 2d 2h"), 28)));
        Impossible(Played(winner: 0, "9h", [string.Empty, Six], new Chop(1, 0, Combo("2s 2c 2d 2h"), 28)));
        Settled(Played(winner: 0, "9h", [string.Empty, Five], new Chop(1, 0, Combo("3c 3d 4c 4d 5c 5d 6c 6d"), 10)));
        Impossible(Played(winner: 0, "9h", [string.Empty, Six], new Chop(1, 0, Combo("3c 3d 4c 4d 5c 5d 6c 6d"), 10)));

        // A bomb that was chopped in turn is counted once: seat 1 chopped the 2♥ with its four sevens and seat 2 chopped
        // those at once. Nine cards in hand and the four sevens are seat 1's thirteen.
        var sevens = new Chop(ChopperSeat: 2, ChoppedSeat: 1, Combo("7s 7c 7d 7h"), 10);
        Settled(Played(winner: 3, "9h", ["4s", Nine, "5s", string.Empty], redTwo, sevens));
        // Not when the next thing chopped out of seat 1 cannot have chopped anything (a two)...
        Impossible(Played(winner: 3, "9h", ["4s", Nine, "5s", string.Empty], redTwo, new Chop(2, 1, Combo("2d"), 6)));
        // ... nor when another chop came between: the four sevens were then played on something else, or led.
        var between = new Chop(ChopperSeat: 2, ChoppedSeat: 0, Combo("2d"), 6);
        Impossible(Played(winner: 3, "9h", ["4s", Nine, "5s", string.Empty], redTwo, between, sevens));
        Settled(Played(winner: 3, "9h", ["4s", Five, "5s", string.Empty], redTwo, between, sevens));

        // Nor does a bomb chopped out of ANOTHER seat at the next chop say anything of seat 1's.
        var anothersSevens = new Chop(ChopperSeat: 2, ChoppedSeat: 3, Combo("7s 7c 7d 7h"), 10);
        Settled(Played(winner: 2, "9h", ["4s", Nine, string.Empty, "5s"], redTwo, anothersSevens));
        Impossible(Played(winner: 2, "9h", ["4s", Ten, string.Empty, "5s"], redTwo, anothersSevens));
        // Nor does the play that ended the round, when it was another seat's: seat 0 goes out on four eights it led.
        Settled(Played(winner: 0, "8s 8c 8d 8h", [string.Empty, Nine, "5s"], new Chop(1, 2, Combo("2h"), 6)));
        Impossible(Played(winner: 0, "8s 8c 8d 8h", [string.Empty, Ten, "5s"], new Chop(1, 2, Combo("2h"), 6)));

        // The play that ended the round may be the bomb of the round's LAST chop: seat 1 goes out on its four kings, which
        // chop seat 2's 2♥; nine other cards of its thirteen were chopped out of it before.
        Chop[] nineChopped = [new(0, 1, Combo("4s 4c 4d 4h"), 10), new(0, 1, Combo("5s 5c 5d 5h"), 10), new(2, 1, Combo("2d"), 6)];
        var lastChop = new Chop(ChopperSeat: 1, ChoppedSeat: 2, Combo("2h"), 6);
        string[] hands = ["3c", string.Empty, "3d"];
        Settled(Played(winner: 1, "Ks Kc Kd Kh", hands, [.. nineChopped, lastChop]));
        // Not when another chop came after it - the play that ends the round is the last play there is - and what that
        // chop took out of seat 1 is a two, which chops nothing...
        Impossible(Played(winner: 1, "Ks Kc Kd Kh", hands, [lastChop, nineChopped[2], nineChopped[0], nineChopped[1]]));
        // ... (had it taken the four fours, those may have been the bomb: chopped in turn, and counted once) ...
        Settled(Played(winner: 1, "Ks Kc Kd Kh", hands, [lastChop, .. nineChopped]));
        // ... nor when the play that ended the round cannot have chopped a two.
        Impossible(Played(winner: 1, "Kc Kd Kh", hands, [.. nineChopped, lastChop]));
    }

    /// <summary>
    /// The other direction, which matters more: nothing a round produces is refused. This round is played from a deal and
    /// leaves every seat at the very edge of what is asked of an outcome. Seat 1, the winner, had nine of its cards chopped
    /// out of its hand and goes out on the other four, which chop: thirteen named cards, and BOTH bombs it chopped with are
    /// cards already named (its four fives, chopped in turn at once; its four kings, the play that ends the round). Seat 0
    /// holds eight cards, lost a two to a chop and chopped once: thirteen with the four cards of that bomb.
    /// </summary>
    [Fact]
    public void A_round_played_from_a_deal_that_leaves_its_seats_at_exactly_thirteen_cards_is_settled()
    {
        var state = Started(DealOf(
                firstSeat: 1,
                "6s 6c 6d 6h 2s 3s 3d 7c 7d 10c 10d Jc Qd",
                "4s 4c 4d 4h 5s 5c 5d 5h 2d Ks Kc Kd Kh",
                "8s 8c 8d 8h 9s 9c 9d 9h 2h 3c Js Qs As"))
            .After(
                (1, "4s 4c 4d 4h"), (2, Pass), (0, "6s 6c 6d 6h"), (1, Pass),
                (0, "2s"), (1, "5s 5c 5d 5h"), (2, "8s 8c 8d 8h"), (0, Pass), (1, Pass),
                (2, "3c"), (0, Pass), (1, "2d"), (2, "9s 9c 9d 9h"), (1, Pass),
                (2, "2h"), (0, Pass), (1, "Ks Kc Kd Kh"));

        var outcome = state.Outcome ?? throw new Xunit.Sdk.XunitException("The seventeen moves end the round.");
        Assert.Equal(1, outcome.WinnerSeat);
        Assert.Equal(
            [
                new Chop(ChopperSeat: 0, ChoppedSeat: 1, Combo("4s 4c 4d 4h"), 10),
                new Chop(ChopperSeat: 1, ChoppedSeat: 0, Combo("2s"), 3),
                new Chop(ChopperSeat: 2, ChoppedSeat: 1, Combo("5s 5c 5d 5h"), 10) { ChopsAChop = true },
                new Chop(ChopperSeat: 2, ChoppedSeat: 1, Combo("2d"), 6),
                new Chop(ChopperSeat: 1, ChoppedSeat: 2, Combo("2h"), 6),
            ],
            outcome.Chops);
        Assert.Equal([8, 0, 3], outcome.Hands.Select(hand => hand.Hand.Count));

        var settlement = Settled(outcome);

        // The winner collects eleven cards, owes 26 for what was chopped out of it and is owed 9 for its own chops.
        Assert.Equal([Line(SettlementReason.ChopPaid, 3, 26)], SeatOf(settlement, 1).Owes);
        Assert.Equal([Line(SettlementReason.Collected, 2, 11), Line(SettlementReason.ChopReceived, 2, 9)], SeatOf(settlement, 1).Receives);
        Assert.Equal([-1_000, -6_220, 7_000], settlement.Seats.Select(seat => seat.Net));
        Assert.Equal(220, settlement.Rake);
    }

    /// <summary>An outcome always has a list of chops, empty when there was none: one without is an error of the caller, said as one.</summary>
    [Fact]
    public void An_outcome_without_a_list_of_chops_is_refused_as_an_argument()
    {
        var outcome = Played(winner: 0, "9h", [string.Empty, "4s"]);

        Assert.Equal(-1_000, SeatOf(Settled(outcome), 1).Net);
        Impossible(outcome with { Chops = default });
    }

    private static RoundSettlement Settled(RoundOutcome outcome) => CardCountSettlement.Settle(outcome, Stake, TwoPercent);

    private static void Impossible(RoundOutcome outcome) => Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(outcome, Stake, TwoPercent));

    /// <summary>What a seat receives is not set against what it owes: the hold covers what it OWES, whatever comes in.</summary>
    [Fact]
    public void Chop_money_received_does_not_lower_what_the_hold_has_to_cover()
    {
        var settlement = CardCountSettlement.Settle(
            Played(winner: 0, "9h", [string.Empty, "4s 6c 9d", "5s"], new Chop(1, 2, Combo("7s 7c 7d 7h"), 10)), Stake, TwoPercent);

        Assert.Equal(3, SeatOf(settlement, 1).OwedInUnits);
        Assert.Equal(7_000, SeatOf(settlement, 1).Net);
        Assert.Equal(11, SeatOf(settlement, 2).OwedInUnits);
    }

    /// <summary>
    /// The guard at the hold, in the type: a seat that owes more than the maximum loss cannot be BUILT, as a round that
    /// does not balance cannot. What a seat owes is every line of <see cref="SeatSettlement.Owes"/> — its end-of-round
    /// bill AND its chop debts — so the guard counts chop money by construction, and what the seat receives buys it no
    /// room. It cannot fire while the proof of <see cref="MaximumLossTests"/> holds (no round makes a seat owe more than
    /// 100 cards, nor one that was chopped more than 66): it is there for the day a rule changes and the proof was not run
    /// again. So it is tested here on lines, directly — no round can be made to reach it.
    /// </summary>
    [Fact]
    public void A_seat_that_owes_more_than_the_maximum_loss_cannot_be_built()
    {
        // 94 cards of end-of-round bill: never played (26), the 3♠ (26), two red twos (12), three fours of a kind (30).
        SettlementLine[] ninetyFour =
        [
            Line(SettlementReason.NeverPlayed, 1, 26), Line(SettlementReason.ThreeOfSpadesFinish, 1, 26),
            Line(SettlementReason.HeldRedTwo, 2, 12), Line(SettlementReason.HeldFourOfAKind, 3, 30),
        ];
        var blackTwos = Line(SettlementReason.HeldBlackTwo, 2, 6);
        var redTwoChopped = Line(SettlementReason.ChopPaid, 1, 6);

        // Exactly the maximum is built: the costliest bill there is, and the same hundred with six of them a chop debt.
        var atTheMaximum = new SeatSettlement(1, [.. ninetyFour, blackTwos], [], rakePaid: 0, LightBombsRules.MaximumBillInCards);
        Assert.Equal(LightBombsRules.MaximumBillInCards, atTheMaximum.OwedInUnits);
        Assert.Equal(-100_000, atTheMaximum.Net);
        Assert.Equal(100, new SeatSettlement(1, [.. ninetyFour, redTwoChopped], [], rakePaid: 0, LightBombsRules.MaximumBillInCards).OwedInUnits);

        // One card more is not - whether the card too many is on the end-of-round bill alone ...
        Assert.Throws<InvalidOperationException>(() => new SeatSettlement(1, [.. ninetyFour, blackTwos, Line(SettlementReason.CardsLeft, 1, 1)], [], rakePaid: 0, LightBombsRules.MaximumBillInCards));
        // ... or the bill is within (96) and the chop debts carry the seat above (102) ...
        var withChopDebts = Assert.Throws<InvalidOperationException>(
            () => new SeatSettlement(3, [.. ninetyFour, Line(SettlementReason.CardsLeft, 2, 2), redTwoChopped], [], rakePaid: 0, LightBombsRules.MaximumBillInCards));
        // ... or the chop debts are all there is.
        Assert.Throws<InvalidOperationException>(() => new SeatSettlement(1, [Line(SettlementReason.ChopPaid, 11, 101)], [], rakePaid: 0, LightBombsRules.MaximumBillInCards));
        // What it says: the seat, what it owes, the maximum.
        Assert.Contains("Seat 3 owes 102 units", withChopDebts.Message, StringComparison.Ordinal);
        Assert.Contains("maximum loss of 100 units", withChopDebts.Message, StringComparison.Ordinal);

        // What the seat RECEIVES is not set against it: 101 owed is refused however much comes in.
        Assert.Throws<InvalidOperationException>(
            () => new SeatSettlement(1, [.. ninetyFour, blackTwos, Line(SettlementReason.CardsLeft, 1, 1)], [Line(SettlementReason.ChopReceived, 5, 50)], rakePaid: 0, LightBombsRules.MaximumBillInCards));
    }

    /// <summary>"Σ nets + rake = 0 to the coin": a settlement that does not balance cannot be built.</summary>
    [Fact]
    public void A_settlement_that_does_not_balance_cannot_be_built()
    {
        var loser = new SeatSettlement(1, [Line(SettlementReason.CardsLeft, 5, 5)], [], rakePaid: 0, LightBombsRules.MaximumBillInCards);
        var winner = new SeatSettlement(0, [], [Line(SettlementReason.Collected, 1, 5)], rakePaid: 100, LightBombsRules.MaximumBillInCards);
        RoundSettlement Built(ImmutableArray<SeatSettlement> seats, long rake) => new(0, Stake, TwoPercent, seats, [], collected: 5_000, rake);

        Assert.Equal(100, Built([winner, loser], rake: 100).Rake);
        Assert.Equal((4_900, -5_000), (winner.Net, loser.Net));

        // A coin created; a coin lost; a rake that differs from what the seats paid.
        Assert.Throws<InvalidOperationException>(() => Built([new SeatSettlement(0, [], [Line(SettlementReason.Collected, 1, 6)], 100, LightBombsRules.MaximumBillInCards), loser], rake: 100));
        Assert.Throws<InvalidOperationException>(() => Built([winner, new SeatSettlement(1, [Line(SettlementReason.CardsLeft, 6, 6)], [], 0, LightBombsRules.MaximumBillInCards)], rake: 100));
        Assert.Throws<InvalidOperationException>(() => Built([winner, loser], rake: 99));

        // The nets and the rake add up to zero, but no seat paid that rake: a card lost between two seats, called "rake".
        var collectsFive = new SeatSettlement(0, [], [Line(SettlementReason.Collected, 1, 5)], rakePaid: 0, LightBombsRules.MaximumBillInCards);
        var owesSix = new SeatSettlement(1, [Line(SettlementReason.CardsLeft, 6, 6)], [], rakePaid: 0, LightBombsRules.MaximumBillInCards);
        Assert.Equal(0, collectsFive.Net + owesSix.Net + 1_000);
        Assert.Throws<InvalidOperationException>(() => Built([collectsFive, owesSix], rake: 1_000));

        Assert.Throws<ArgumentOutOfRangeException>(() => new SeatSettlement(0, [], [], rakePaid: -1, LightBombsRules.MaximumBillInCards));
    }
}
