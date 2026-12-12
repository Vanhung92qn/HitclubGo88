using System.Collections.Immutable;
using Platform.Core.Ledger;
using static Games.TienLen.Tests.TestCards;

namespace Games.TienLen.Tests;

/// <summary>
/// The money of a round — the rule sheet's "LUẬT TÍNH TIỀN", line by line, with the owner's decisions of 2026-10-09 where
/// the sheet is silent. Every expected amount is worked out by hand in the comment beside it.
/// </summary>
public sealed class SettlementTests
{
    private const long Stake = 1_000;
    private const int TwoPercent = LightBombsRules.DefaultRakeBasisPoints;

    // Seat 0 wins with this play; seats 1, 2, 3 hold what the test gives them.
    private static RoundOutcome Played(string finishingPlay, params string[] losers) => new(
        winnerSeat: 0,
        instantWin: null,
        Combo(finishingPlay),
        [new SeatHand(0, CardSet.Empty), .. losers.Select((cards, index) => new SeatHand(index + 1, Cards(cards)))], LightBombsRules.OtherRounds);

    private static LoserBill BillOf(string hand, string finishingPlay = "9h") =>
        Assert.Single(CardCountSettlement.Settle(Played(finishingPlay, hand), Stake, TwoPercent).Losers);

    private static SettlementLine Line(SettlementReason reason, int count, int cards) => new(reason, count, cards, cards * Stake);

    /// <summary>"Mỗi lá bài là 1 lần tiền cược." / "Những người còn lại đều bị tính thua và chung tiền cho người thắng."</summary>
    [Fact]
    public void A_loser_pays_one_stake_for_each_card_it_still_holds()
    {
        var settlement = CardCountSettlement.Settle(Played("9h", "4s 6c 9d Jh Kd"), Stake, TwoPercent);

        var bill = Assert.Single(settlement.Losers);
        Assert.Equal(1, bill.Seat);
        Assert.Equal([Line(SettlementReason.CardsLeft, count: 5, cards: 5)], bill.Lines);
        Assert.Equal(5, bill.Cards);
        Assert.Equal(5_000, bill.Amount);
        Assert.Equal(0, settlement.WinnerSeat);
        Assert.Equal(Stake, settlement.Stake);
        Assert.Equal(TwoPercent, settlement.RakeBasisPoints);
        Assert.Equal(5_000, settlement.Collected);
        Assert.Equal(100, settlement.Rake);          // 2% of 5,000
        Assert.Equal(4_900, settlement.WinnerNet);
    }

    [Fact]
    public void Every_loser_pays_the_winner_its_own_cards_and_the_rake_is_taken_once_from_the_total()
    {
        // 1, 7 and 12 cards at 100 a card: 100 + 700 + 1,200 = 2,000; 2% is 40.
        var settlement = CardCountSettlement.Settle(
            Played("9h", "4s", "4c 5c 6d 7d 9s Jc Kc", "3c 4d 5d 6s 7s 8s 9c 10c Js Qs Ks As"), 100, TwoPercent);

        Assert.Equal([1, 2, 3], settlement.Losers.Select(l => l.Seat));
        Assert.Equal([100, 700, 1_200], settlement.Losers.Select(l => l.Amount));
        Assert.Equal(2_000, settlement.Collected);
        Assert.Equal(40, settlement.Rake);
        Assert.Equal(1_960, settlement.WinnerNet);
    }

    /// <summary>
    /// The rake is 2% of what the winner collects, rounded down, taken once: two losers of 49 each make 98, and 2% of 98 is
    /// 1.96 → 1. Taken from each loser's 49 apart it would be 0.98 → 0 twice.
    /// </summary>
    [Fact]
    public void The_rake_is_rounded_down_on_the_whole_take_not_on_each_bill()
    {
        var settlement = CardCountSettlement.Settle(Played("9h", "3c 4d 5d 6s 7s 8s 9c", "3d 4c 5c 6c 7c 8c 9d"), stake: 7, TwoPercent);

        Assert.Equal(98, settlement.Collected);
        Assert.Equal(1, settlement.Rake);
        Assert.Equal(97, settlement.WinnerNet);
    }

    [Theory]
    [InlineData(99, 200, 1)]          // 1.98 rounds down
    [InlineData(100, 200, 2)]
    [InlineData(49, 200, 0)]          // below one coin: no rake
    [InlineData(5_000, 0, 0)]
    [InlineData(5_000, 10_000, 5_000)]
    [InlineData(MoneyLimits.MaxAbsoluteAmount, 10_000, MoneyLimits.MaxAbsoluteAmount)]
    [InlineData(MoneyLimits.MaxAbsoluteAmount, 9_999, 9_006_298_534_815_516)] // ⌊(2^53 − 1) × 9,999 / 10,000⌋, no overflow
    public void The_rake_is_rounded_down_exactly_for_every_safe_amount(long collected, int basisPoints, long rake) =>
        Assert.Equal(rake, CardCountSettlement.RakeOf(collected, basisPoints));

    [Fact]
    public void The_owners_rake_is_two_percent()
    {
        Assert.Equal(200, LightBombsRules.DefaultRakeBasisPoints);
        Assert.Equal(10_000, CardCountSettlement.WholeInBasisPoints);
    }

    /// <summary>"Heo Đỏ: phạt 6 lá." — and the two is still a card of the hand (owner's default).</summary>
    [Fact]
    public void A_red_two_held_costs_six_cards_on_top_of_being_a_card()
    {
        var one = BillOf("4s 2d");
        var both = BillOf("2d 2h");
        var alone = BillOf("2h");

        Assert.Equal([Line(SettlementReason.CardsLeft, 2, 2), Line(SettlementReason.HeldRedTwo, 1, 6)], one.Lines);
        Assert.Equal(8, one.Cards);
        Assert.Equal(8_000, one.Amount);
        Assert.Equal([Line(SettlementReason.CardsLeft, 2, 2), Line(SettlementReason.HeldRedTwo, 2, 12)], both.Lines);
        Assert.Equal(14, both.Cards);
        Assert.Equal(7, alone.Cards);   // the card and its penalty
    }

    /// <summary>"Heo Đen: phạt 3 lá."</summary>
    [Fact]
    public void A_black_two_held_costs_three_cards_on_top_of_being_a_card()
    {
        var one = BillOf("4s 2s");
        var both = BillOf("2s 2c");
        var mixed = BillOf("2s 2d 2h");

        Assert.Equal([Line(SettlementReason.CardsLeft, 2, 2), Line(SettlementReason.HeldBlackTwo, 1, 3)], one.Lines);
        Assert.Equal(5, one.Cards);
        Assert.Equal([Line(SettlementReason.CardsLeft, 2, 2), Line(SettlementReason.HeldBlackTwo, 2, 6)], both.Lines);
        Assert.Equal(8, both.Cards);
        // Three cards, two red twos (12) and a black one (3).
        Assert.Equal(
            [Line(SettlementReason.CardsLeft, 3, 3), Line(SettlementReason.HeldRedTwo, 2, 12), Line(SettlementReason.HeldBlackTwo, 1, 3)],
            mixed.Lines);
        Assert.Equal(18, mixed.Cards);
    }

    /// <summary>"Thối Ba Đôi Thông: phạt 6 lá."</summary>
    [Fact]
    public void Three_pair_straights_held_cost_six_cards()
    {
        var bill = BillOf("3s 3c 4s 4c 5s 5c 9d");

        Assert.Equal([Line(SettlementReason.CardsLeft, 7, 7), Line(SettlementReason.HeldThreePairStraight, 1, 6)], bill.Lines);
        Assert.Equal(13, bill.Cards);
        Assert.Equal(13_000, bill.Amount);
    }

    /// <summary>"Thối Tứ quý: phạt 10 lá."</summary>
    [Fact]
    public void A_four_of_a_kind_held_costs_ten_cards()
    {
        var bill = BillOf("7s 7c 7d 7h Kd");

        Assert.Equal([Line(SettlementReason.CardsLeft, 5, 5), Line(SettlementReason.HeldFourOfAKind, 1, 10)], bill.Lines);
        Assert.Equal(15, bill.Cards);
    }

    /// <summary>"Thối Tứ Đôi Thông: phạt 10 lá." — one bomb: its cards are not three pair-straights as well.</summary>
    [Fact]
    public void Four_pair_straights_held_cost_ten_cards()
    {
        var bill = BillOf("3s 3c 4s 4c 5s 5c 6s 6c 9d");

        Assert.Equal([Line(SettlementReason.CardsLeft, 9, 9), Line(SettlementReason.HeldFourPairStraight, 1, 10)], bill.Lines);
        Assert.Equal(19, bill.Cards);
    }

    /// <summary>
    /// The owner's default where the sheet is silent: a hand's cards are split into bombs the way that costs most, a card
    /// in one bomb at most.
    /// </summary>
    [Theory]
    // Six pairs in a row: two three pair-straights (12) cost more than four pair-straights and two pairs over (10).
    [InlineData("3s 3c 4s 4c 5s 5c 6s 6c 7s 7c 8s 8c", 2, 0, 0)]
    // Five pairs in a row: four pair-straights (10), not three pair-straights (6).
    [InlineData("3s 3c 4s 4c 5s 5c 6s 6c 7s 7c", 0, 0, 1)]
    // Seven pairs cannot be held (fourteen cards); four pair-straights and a four of a kind can: 20.
    [InlineData("3s 3c 4s 4c 5s 5c 6s 6c 9s 9c 9d 9h", 0, 1, 1)]
    // The fours as a four of a kind (10) or inside four pair-straights (10): the same cost, told as the four of a kind.
    [InlineData("3s 3c 4s 4c 4d 4h 5s 5c 6s 6c", 0, 1, 0)]
    // Fives four times among 4-5-6-7 pairs: a four of a kind (10) or four pair-straights (10) — never both, the fives are spent.
    [InlineData("4s 4c 5s 5c 5d 5h 6s 6c 7s 7c", 0, 1, 0)]
    // Two three pair-straights that share no card: 3-4-5 and 5-6-7 with four fives (12) cost more than the four of a kind (10).
    [InlineData("3s 3c 4s 4c 5s 5c 5d 5h 6s 6c 7s 7c", 2, 0, 0)]
    // Three fours of a kind: 30.
    [InlineData("4s 4c 4d 4h 9s 9c 9d 9h Ks Kc Kd Kh", 0, 3, 0)]
    // Four twos are a four of a kind.
    [InlineData("2s 2c 2d 2h 9s", 0, 1, 0)]
    // Pairs that reach the twos are no bomb; two pairs in a row are none; a straight is none.
    [InlineData("Ks Kc As Ac 2s 2c", 0, 0, 0)]
    [InlineData("3s 3c 4s 4c 6s 6c 7s 7c", 0, 0, 0)]
    [InlineData("3s 4s 5s 6s 7s 8s 9s 10s Js Qs Ks As", 0, 0, 0)]
    public void The_bombs_a_hand_is_charged_for_are_the_split_of_its_cards_that_costs_most(
        string hand, int threePairStraights, int foursOfAKind, int fourPairStraights)
    {
        var bombs = LightBombsRules.Prices.CostliestBombs(Cards(hand));

        Assert.Equal(new HeldBombs(threePairStraights, foursOfAKind, fourPairStraights), bombs);
        Assert.Equal((6 * threePairStraights) + (10 * foursOfAKind) + (10 * fourPairStraights), LightBombsRules.Prices.CardsOf(bombs));
    }

    /// <summary>The owner's default: four twos held are four twos (6 + 6 + 3 + 3) and a four of a kind (10).</summary>
    [Fact]
    public void Four_twos_held_are_charged_as_four_twos_and_as_a_four_of_a_kind()
    {
        var bill = BillOf("2s 2c 2d 2h 9d");

        Assert.Equal(
            [
                Line(SettlementReason.CardsLeft, 5, 5),
                Line(SettlementReason.HeldRedTwo, 2, 12),
                Line(SettlementReason.HeldBlackTwo, 2, 6),
                Line(SettlementReason.HeldFourOfAKind, 1, 10),
            ],
            bill.Lines);
        Assert.Equal(33, bill.Cards);
    }

    /// <summary>
    /// "Thua Cóng: phạt 26 lá và bị kiểm bài, đếm số lượng "heo", "hàng" còn trên bài để phạt thêm." The 26 stand in place of
    /// the thirteen cards (owner's default); twelve cards left are twelve.
    /// </summary>
    [Fact]
    public void A_loser_that_never_played_pays_26_cards_instead_of_its_thirteen_and_its_penalties_on_top()
    {
        var plain = BillOf("3c 4d 5d 6s 7s 8s 9c 10c Js Qs Ks As 3d");
        var loaded = BillOf("7s 7c 7d 7h 3c 4d 5d 6s 9c 10c Js 2s 2h");
        var twelve = BillOf("3c 4d 5d 6s 7s 8s 9c 10c Js Qs Ks As");

        Assert.Equal([Line(SettlementReason.NeverPlayed, 1, 26)], plain.Lines);
        Assert.Equal(26_000, plain.Amount);
        // 26, a red two (6), a black two (3), a four of a kind (10).
        Assert.Equal(
            [
                Line(SettlementReason.NeverPlayed, 1, 26),
                Line(SettlementReason.HeldRedTwo, 1, 6),
                Line(SettlementReason.HeldBlackTwo, 1, 3),
                Line(SettlementReason.HeldFourOfAKind, 1, 10),
            ],
            loaded.Lines);
        Assert.Equal(45, loaded.Cards);
        Assert.Equal([Line(SettlementReason.CardsLeft, 12, 12)], twelve.Lines);
    }

    /// <summary>
    /// "Bị Đút 3 Bích: Phạt gấp đôi số lá bài đang còn lại trên tay." The count is doubled, the penalties are not (owner's
    /// default); for a loser that never played, the 26 are the count.
    /// </summary>
    [Fact]
    public void When_the_winner_goes_out_on_the_three_of_spades_alone_the_card_count_is_doubled_and_the_penalties_are_not()
    {
        var plain = BillOf("4s 6c 9d Jh Kd", finishingPlay: "3s");
        var withTwo = BillOf("4s 2d", finishingPlay: "3s");
        var neverPlayed = BillOf("7s 7c 7d 7h 3c 4d 5d 6s 9c 10c Js 2s 2h", finishingPlay: "3s");

        Assert.Equal([Line(SettlementReason.CardsLeft, 5, 5), Line(SettlementReason.ThreeOfSpadesFinish, 1, 5)], plain.Lines);
        Assert.Equal(10_000, plain.Amount);
        // Two cards twice (4) and one red two (6), not twice.
        Assert.Equal(
            [Line(SettlementReason.CardsLeft, 2, 2), Line(SettlementReason.ThreeOfSpadesFinish, 1, 2), Line(SettlementReason.HeldRedTwo, 1, 6)],
            withTwo.Lines);
        Assert.Equal(10, withTwo.Cards);
        // 26 twice (52), a red two (6), a black two (3), a four of a kind (10).
        Assert.Equal(71, neverPlayed.Cards);
        Assert.Equal(Line(SettlementReason.ThreeOfSpadesFinish, 1, 26), neverPlayed.Lines[1]);
    }

    [Fact]
    public void Going_out_on_another_card_or_on_a_pair_with_the_three_of_spades_doubles_nothing()
    {
        Assert.Equal(5, BillOf("4s 6c 9d Jh Kd", finishingPlay: "3c").Cards);
        Assert.Equal(5, BillOf("4s 6c 9d Jh Kd", finishingPlay: "3s 3c").Cards);
        Assert.Equal(5, BillOf("4s 6c 9d Jh Kd", finishingPlay: "3s 4d 5h").Cards);
    }

    /// <summary>"Ăn trắng: thì các người chơi còn lại mỗi người bị phạt 26 lá." — whatever they hold.</summary>
    [Fact]
    public void An_instant_win_costs_every_other_player_26_cards_and_nothing_else()
    {
        var outcome = new RoundOutcome(
            winnerSeat: 2,
            InstantWinKind.SixPairs,
            finishingPlay: null,
            [
                new SeatHand(0, Cards("7s 7c 7d 7h 3c 4d 5d 6s 9c 10c Js 2s 2h")),   // a four of a kind and two twos: not charged
                new SeatHand(2, Cards("3s 3d 4s 4c 5s 5c 8s 8c 9s 9d Jd Jc Kd")),
                new SeatHand(3, Cards("3h 4h 5h 6h 8h 9h 10h Jh Qh Kh Ah Qd Ks")),
            ], LightBombsRules.OtherRounds);

        var settlement = CardCountSettlement.Settle(outcome, Stake, TwoPercent);

        Assert.Equal(2, settlement.WinnerSeat);
        Assert.Equal([0, 3], settlement.Losers.Select(l => l.Seat));
        Assert.All(settlement.Losers, bill =>
        {
            Assert.Equal([Line(SettlementReason.InstantWin, 1, 26)], bill.Lines);
            Assert.Equal(26, bill.Cards);
            Assert.Equal(26_000, bill.Amount);
        });
        Assert.Equal(52_000, settlement.Collected);
        Assert.Equal(1_040, settlement.Rake);
        Assert.Equal(50_960, settlement.WinnerNet);
    }

    [Fact]
    public void The_sheets_numbers()
    {
        Assert.Equal(6, LightBombsRules.CardsPerHeldRedTwo);
        Assert.Equal(3, LightBombsRules.CardsPerHeldBlackTwo);
        Assert.Equal(6, LightBombsRules.CardsPerHeldThreePairStraight);
        Assert.Equal(10, LightBombsRules.CardsPerHeldFourOfAKind);
        Assert.Equal(10, LightBombsRules.CardsPerHeldFourPairStraight);
        Assert.Equal(26, LightBombsRules.NeverPlayedCards);
        Assert.Equal(26, LightBombsRules.InstantWinCards);
    }

    [Fact]
    public void A_settlement_needs_a_real_stake_a_real_rake_and_a_consistent_outcome()
    {
        var outcome = Played("9h", "4s");

        Assert.Throws<ArgumentOutOfRangeException>(() => CardCountSettlement.Settle(outcome, 0, TwoPercent));
        Assert.Throws<ArgumentOutOfRangeException>(() => CardCountSettlement.Settle(outcome, -5, TwoPercent));
        Assert.Throws<ArgumentOutOfRangeException>(() => CardCountSettlement.Settle(outcome, Stake, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => CardCountSettlement.Settle(outcome, Stake, 10_001));
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(outcome with { WinnerSeat = 9 }, Stake, TwoPercent));
        // A loser of a round that was played holds at least one card.
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(Played("9h", string.Empty), Stake, TwoPercent));
    }

    /// <summary>
    /// The winner is one of the outcome's seats, once — said before anything is billed: with no winner among them every
    /// seat would be billed and nobody paid, with two the take would be paid twice.
    /// </summary>
    [Fact]
    public void The_winner_of_an_outcome_has_exactly_one_hand_in_it()
    {
        var finishingPlay = Combo("9h");
        var nobodyWon = new RoundOutcome(winnerSeat: 2, instantWin: null, finishingPlay, [new SeatHand(0, Cards("4s")), new SeatHand(1, Cards("5s"))], LightBombsRules.OtherRounds);
        var twoWinners = new RoundOutcome(
            winnerSeat: 0, instantWin: null, finishingPlay, [new SeatHand(0, CardSet.Empty), new SeatHand(0, CardSet.Empty), new SeatHand(1, Cards("5s"))], LightBombsRules.OtherRounds);

        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(nobodyWon, Stake, TwoPercent));
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(twoWinners, Stake, TwoPercent));
    }

    /// <summary>
    /// The independent check of the split into bombs: every subset of the hand that the classifier calls a bomb, tried in
    /// every combination — nothing in common with the search under test but the three prices. Two thousand hands built
    /// around pairs and fours of neighbouring ranks, two thousand dealt at random.
    /// </summary>
    [Fact]
    public void The_costliest_split_agrees_with_trying_every_set_of_bombs_the_classifier_finds()
    {
        var random = new Random(20261009);
        var withBombs = 0;
        for (var i = 0; i < 4_000; i++)
        {
            var hand = i % 2 == 0 ? RandomHands.Loaded(random) : RandomHands.Any(random, random.Next(1, 14));

            var expected = CostliestByBruteForce(hand);

            Assert.True(expected == LightBombsRules.Prices.CardsOf(LightBombsRules.Prices.CostliestBombs(hand)), $"{hand}: brute force finds {expected}");
            withBombs += expected > 0 ? 1 : 0;
        }

        // The check must have seen bombs to mean anything.
        Assert.True(withBombs > 1_000, $"only {withBombs} hands held a bomb");
    }

    private static int CostliestByBruteForce(CardSet hand)
    {
        var cards = hand.ToArray();
        var best = 0;
        for (var mask = 1; mask < 1 << cards.Length; mask++)
        {
            if (System.Numerics.BitOperations.PopCount((uint)mask) is not (4 or 6 or 8))
            {
                continue;
            }

            var subset = CardSet.Empty;
            for (var index = 0; index < cards.Length; index++)
            {
                if ((mask & (1 << index)) != 0)
                {
                    subset = subset.Union(CardSet.Of(cards[index]));
                }
            }

            var price = Combination.Classify(subset)?.Kind switch
            {
                CombinationKind.ThreePairStraight => 6,
                CombinationKind.FourOfAKind => 10,
                CombinationKind.FourPairStraight => 10,
                _ => 0,
            };
            if (price > 0)
            {
                best = Math.Max(best, price + CostliestByBruteForce(hand.Except(subset)));
            }
        }

        return best;
    }

    /// <summary>
    /// Every property of the money over 10,000 random outcomes — two to four players, any cards left, the winner out on
    /// the 3♠ or not, instant wins, stakes from 1 to 10^11, any rake: nothing is created or lost, nothing is negative,
    /// every bill is the sum of its lines, is what the sheet's sentences add up to and never exceeds
    /// <see cref="LightBombsRules.Prices.MaximumLoss"/>.
    /// </summary>
    [Fact]
    public void Every_settlement_balances_to_the_coin_and_no_bill_exceeds_the_maximum_loss()
    {
        var random = new Random(20261009);
        var neverPlayed = 0;
        var doubled = 0;
        var instant = 0;
        var withBombs = 0;
        for (var round = 0; round < 10_000; round++)
        {
            var outcome = RandomHands.Outcome(random);
            var stake = random.Next(3) switch { 0 => random.Next(1, 100), 1 => random.Next(1, 100) * 1_000L, _ => random.NextInt64(1, 100_000_000_000) };
            var rake = random.Next(4) switch { 0 => 0, 1 => TwoPercent, 2 => CardCountSettlement.WholeInBasisPoints, _ => random.Next(0, CardCountSettlement.WholeInBasisPoints + 1) };

            var settlement = CardCountSettlement.Settle(outcome, stake, rake);

            var context = $"round {round}";
            Assert.True(settlement.Losers.Sum(l => l.Amount) == settlement.Collected, context);
            Assert.True(settlement.WinnerNet + settlement.Rake == settlement.Collected, context);
            Assert.True(settlement.Rake == (long)Math.Floor((decimal)settlement.Collected * rake / 10_000), context);
            Assert.True(settlement.WinnerNet >= 0 && settlement.Rake >= 0, context);
            Assert.Equal(outcome.Hands.Where(h => h.Seat != outcome.WinnerSeat).Select(h => h.Seat), settlement.Losers.Select(l => l.Seat));
            foreach (var bill in settlement.Losers)
            {
                var hand = outcome.Hands.Single(h => h.Seat == bill.Seat).Hand;
                Assert.True(bill.Lines.Sum(l => l.Cards) == bill.Cards && bill.Lines.Sum(l => l.Amount) == bill.Amount, context);
                Assert.True(bill.Amount == bill.Cards * stake, context);
                Assert.All(bill.Lines, l => Assert.True(l.Count > 0 && l.Cards > 0 && l.Amount == l.Cards * stake, context));
                Assert.True(bill.Lines.Select(l => l.Reason).Distinct().Count() == bill.Lines.Length, context);
                Assert.True(bill.Cards == CardsOwedByTheSheet(hand, outcome), $"{context}: {hand}");
                Assert.True(bill.Amount <= LightBombsRules.Prices.MaximumLoss(stake, outcome.Hands.Length), context);

                neverPlayed += bill.Lines.Any(l => l.Reason == SettlementReason.NeverPlayed) ? 1 : 0;
                doubled += bill.Lines.Any(l => l.Reason == SettlementReason.ThreeOfSpadesFinish) ? 1 : 0;
                instant += bill.Lines.Any(l => l.Reason == SettlementReason.InstantWin) ? 1 : 0;
                withBombs += bill.Lines.Any(l => l.Reason is SettlementReason.HeldFourOfAKind or SettlementReason.HeldThreePairStraight or SettlementReason.HeldFourPairStraight) ? 1 : 0;
            }
        }

        // The run must have met every kind of bill to mean anything.
        Assert.True(neverPlayed > 250 && doubled > 250 && instant > 250 && withBombs > 250, $"{neverPlayed} {doubled} {instant} {withBombs}");
    }

    // The bill as the sheet's sentences give it, written a second time and without the code under test (the bombs come from
    // the brute force above).
    private static int CardsOwedByTheSheet(CardSet hand, RoundOutcome outcome)
    {
        if (outcome.InstantWin is not null)
        {
            return 26;
        }

        var count = hand.Count == 13 ? 26 : hand.Count;
        var lastCard = outcome.FinishingPlay!.Cards.ToList();
        if (lastCard.Count == 1 && lastCard[0].Code == 8)
        {
            count *= 2;
        }

        var twos = hand.Where(c => c.Rank == 15).Sum(c => c.Suit is Suit.Diamonds or Suit.Hearts ? 6 : 3);
        return count + twos + CostliestByBruteForce(hand);
    }
}

/// <summary>Hands and outcomes drawn at random for the property tests.</summary>
internal static class RandomHands
{
    public static CardSet Any(Random random, int size, CardSet? from = null)
    {
        var deck = (from ?? CardSet.FullDeck).ToArray();
        random.Shuffle(deck);
        return CardSet.Of(deck.AsSpan(0, size));
    }

    /// <summary>One to thirteen cards built around pairs and fours of neighbouring ranks, and often twos: hands that hold bombs.</summary>
    public static CardSet Loaded(Random random, CardSet? from = null)
    {
        var deck = from ?? CardSet.FullDeck;
        var hand = CardSet.Empty;
        var lowest = random.Next(Card.LowestRank, Card.TwoRank);
        for (var rank = lowest; rank <= Math.Min(Card.TwoRank, lowest + random.Next(1, 6)); rank++)
        {
            var ofRank = deck.Intersect(CardSet.AllOfRank(rank)).ToArray();
            random.Shuffle(ofRank);
            hand = hand.Union(CardSet.Of(ofRank.AsSpan(0, Math.Min(ofRank.Length, random.Next(5) switch { 0 => 4, 1 => 3, _ => 2 }))));
        }

        if (random.Next(2) == 0)
        {
            hand = hand.Union(deck.Intersect(CardSet.AllOfRank(Card.TwoRank)));
        }

        var size = random.Next(1, Deal.HandSize + 1);
        var others = deck.Except(hand).ToArray();
        random.Shuffle(others);
        var cards = hand.ToArray();
        random.Shuffle(cards);
        return CardSet.Of([.. cards.Concat(others).Take(Math.Max(size, Math.Min(cards.Length, Deal.HandSize)))]);
    }

    /// <summary>
    /// A finished round of two to four seats: an instant win one time in ten; otherwise a winner out on the 3♠ alone one
    /// time in three, and losers that hold plain or loaded hands, thirteen cards one time in four.
    /// </summary>
    public static RoundOutcome Outcome(Random random)
    {
        var players = random.Next(Deal.MinimumPlayers, Deal.MaximumPlayers + 1);
        var winner = random.Next(players);
        var deck = CardSet.FullDeck;
        var hands = ImmutableArray.CreateBuilder<SeatHand>();

        if (random.Next(10) == 0)
        {
            for (var seat = 0; seat < players; seat++)
            {
                var hand = Any(random, Deal.HandSize, deck);
                deck = deck.Except(hand);
                hands.Add(new SeatHand(seat, hand));
            }

            return new RoundOutcome(winner, InstantWinKind.SameColor, finishingPlay: null, hands.ToImmutable(), LightBombsRules.OtherRounds);
        }

        var last = random.Next(3) == 0 ? Card.ThreeOfSpades : Any(random, 1).Single();
        deck = deck.Except(CardSet.Of(last));
        for (var seat = 0; seat < players; seat++)
        {
            var hand = CardSet.Empty;
            if (seat != winner)
            {
                hand = random.Next(4) switch
                {
                    0 => Any(random, Deal.HandSize, deck),
                    1 => Any(random, random.Next(1, Deal.HandSize), deck),
                    _ => Loaded(random, deck),
                };
            }

            deck = deck.Except(hand);
            hands.Add(new SeatHand(seat, hand));
        }

        var finishingPlay = Combination.Classify(CardSet.Of(last)) ?? throw new InvalidOperationException("One card is a combination.");
        return new RoundOutcome(winner, instantWin: null, finishingPlay, hands.ToImmutable(), LightBombsRules.OtherRounds);
    }
}
