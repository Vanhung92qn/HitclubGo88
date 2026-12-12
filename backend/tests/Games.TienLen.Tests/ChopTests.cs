using static Games.TienLen.Tests.TestCards;
using static Games.TienLen.Tests.TestRounds;

namespace Games.TienLen.Tests;

/// <summary>
/// What a chop is and what it costs — the owner's decision of 2026-10-10, "chặt nào tính chặt đó"
/// (docs/soat/p6/tien-chat.md §4.1): a bomb ("hàng") played ON a single two, a pair of twos or another bomb is a chop, and
/// the seat whose cards were on the table owes the chopper their price. The round records each chop when it is made; the
/// money is settled once, at the end (<see cref="ChopMoneyTests"/>).
/// </summary>
public sealed class ChopTests
{
    private const string ThreePairs345 = "3c 3d 4c 4d 5c 5d";
    private const string ThreePairs678 = "6c 6d 7c 7d 8c 8d";
    private const string FourNines = "9s 9c 9d 9h";
    private const string FourTens = "10s 10c 10d 10h";
    private const string FourPairsJQKA = "Js Jc Qs Qc Ks Kc As Ac";
    private const string FourPairs3456 = "3c 3d 4c 4d 5c 5d 6c 6d";

    /// <summary>
    /// The price list, one row a line: "heo đen 3 lá, heo đỏ 6 lá (đôi heo tính từng con), ba đôi thông 6 lá, tứ quý 10 lá,
    /// tứ đôi thông 10 lá" — and one principle under it: "giá chặt = giá thối của đúng những lá đó", what is chopped costs
    /// what the same cards would cost if they were still held. So four twos, a four of a kind AND four twos, cost 28.
    /// </summary>
    [Theory]
    [InlineData("2s", 3)]                    // a black two
    [InlineData("2c", 3)]
    [InlineData("2d", 6)]                    // a red two
    [InlineData("2h", 6)]
    [InlineData("2s 2c", 6)]                 // a pair of twos: its two twos added
    [InlineData("2s 2d", 9)]
    [InlineData("2c 2h", 9)]
    [InlineData("2d 2h", 12)]
    [InlineData(ThreePairs345, 6)]           // three pair-straights
    [InlineData("Qs Qc Ks Kc As Ac", 6)]
    [InlineData(FourNines, 10)]              // a four of a kind
    [InlineData("3s 3c 3d 3h", 10)]
    [InlineData("2s 2c 2d 2h", 28)]          // four twos: a four of a kind and four twos (10 + 3 + 3 + 6 + 6)
    [InlineData(FourPairs3456, 10)]          // four pair-straights
    [InlineData(FourPairsJQKA, 10)]
    public void What_is_chopped_has_a_price_in_cards(string chopped, int cards) =>
        Assert.Equal(cards, LightBombsRules.Prices.ChopPriceInUnits(Combo(chopped)));

    /// <summary>Only a single two, a pair of twos or a bomb is ever chopped; nothing chops three twos.</summary>
    [Theory]
    [InlineData("Ah")]
    [InlineData("As Ah")]
    [InlineData("As Ac Ah")]
    [InlineData("2s 2c 2h")]
    [InlineData("3s 4s 5s")]
    public void What_cannot_be_chopped_has_no_price(string cards)
    {
        Assert.False(Combo(cards).CanBeChopped);
        Assert.Throws<ArgumentException>(() => LightBombsRules.Prices.ChopPriceInUnits(Combo(cards)));
    }

    /// <summary>
    /// ONE price list, not two: a two or a bomb that is chopped costs exactly what the same cards cost when they are still
    /// held at the end ("thối"). The proof that a chopped seat never owes more than the hold rests on this
    /// (<see cref="MaximumLossTests"/>, which checks the same equality on every combination that can be chopped). No
    /// exception: four twos held are four twos AND a four of a kind (28), and so they are when chopped.
    /// </summary>
    [Theory]
    [InlineData("2s")]
    [InlineData("2h")]
    [InlineData("2s 2c")]
    [InlineData("2c 2d")]
    [InlineData("2d 2h")]
    [InlineData("2s 2c 2d 2h")]
    [InlineData(ThreePairs345)]
    [InlineData(FourNines)]
    [InlineData(FourPairsJQKA)]
    public void A_thing_chopped_costs_what_the_same_cards_cost_when_held_at_the_end(string cards)
    {
        var chopped = Combo(cards);
        Assert.True(chopped.CanBeChopped);

        // Seat 1 holds exactly these cards when seat 0 goes out: its bill, less the cards counted one by one.
        var outcome = new RoundOutcome(0, instantWin: null, Combo("9h"), [new SeatHand(0, CardSet.Empty), new SeatHand(1, chopped.Cards)], LightBombsRules.OtherRounds);
        var held = CardCountSettlement.Settle(outcome, 1, 0).Losers.Single().Lines.Where(line => line.Reason != SettlementReason.CardsLeft).Sum(line => line.Units);

        Assert.Equal(held, LightBombsRules.Prices.ChopPriceInUnits(chopped));
    }

    /// <summary>
    /// The fewest cards of a bomb that chops a thing, against every bomb there is: nothing of four or six cards (13 fours
    /// of a kind, 2,160 three pair-straights) chops the four twos or any four pair-straights, so there it is eight; and
    /// everything else that can be chopped is chopped by some four of a kind made of other cards, so there it is four.
    /// </summary>
    [Fact]
    public void The_smallest_bomb_that_chops_a_thing_has_four_cards_or_eight_for_the_four_twos_and_four_pair_straights()
    {
        var fours = Enumerable.Range(Card.LowestRank, Card.RankCount).Select(rank => Classified(CardSet.AllOfRank(rank))).ToList();
        List<Combination> smallBombs = [.. fours, .. PairStraights(pairs: 3)];
        var things = 0;

        foreach (var thing in CardSet.AllOfRank(Card.TwoRank).Select(two => Classified(CardSet.Of(two)))
            .Concat(PairsOfTwos())
            .Concat(fours)
            .Concat(PairStraights(pairs: 3))
            .Concat(PairStraights(pairs: 4)))
        {
            things++;
            Assert.True(thing.CanBeChopped);
            if (thing.Kind == CombinationKind.FourPairStraight || thing.Cards == CardSet.AllOfRank(Card.TwoRank))
            {
                Assert.True(thing.FewestCardsOfABombThatChopsIt == 8, $"{thing.Cards}");
                Assert.DoesNotContain(smallBombs, bomb => bomb.IsChopOf(thing));
            }
            else
            {
                Assert.True(thing.FewestCardsOfABombThatChopsIt == 4, $"{thing.Cards}");
                Assert.Contains(fours, bomb => !bomb.Cards.Overlaps(thing.Cards) && bomb.IsChopOf(thing));
            }
        }

        // Every combination that can be chopped: 4 twos, 6 pairs of twos, 13 fours of a kind, 2,160 and 11,664 pair-straights.
        Assert.Equal(4 + 6 + 13 + 2_160 + 11_664, things);
        // And a bomb has four cards at least, so four is a floor whatever chops.
        Assert.All(smallBombs, bomb => Assert.True(bomb.Length >= 4));

        static Combination Classified(CardSet cards) => Combination.Classify(cards) ?? throw new Xunit.Sdk.XunitException($"{cards} is not a combination.");

        static IEnumerable<Combination> PairsOfTwos()
        {
            var twos = CardSet.AllOfRank(Card.TwoRank).ToArray();
            for (var a = 0; a < twos.Length; a++)
            {
                for (var b = a + 1; b < twos.Length; b++)
                {
                    yield return Classified(CardSet.Of(twos[a], twos[b]));
                }
            }
        }

        // Every choice of two cards from each of so many ranks in a row, never reaching the twos.
        static IEnumerable<Combination> PairStraights(int pairs)
        {
            for (var lowest = Card.LowestRank; lowest + pairs - 1 <= Card.AceRank; lowest++)
            {
                foreach (var cards in PairsFrom(lowest, pairs))
                {
                    yield return Classified(cards);
                }
            }
        }

        static IEnumerable<CardSet> PairsFrom(int rank, int ranksLeft)
        {
            if (ranksLeft == 0)
            {
                yield return CardSet.Empty;
                yield break;
            }

            var ofRank = CardSet.AllOfRank(rank).ToArray();
            for (var a = 0; a < ofRank.Length; a++)
            {
                for (var b = a + 1; b < ofRank.Length; b++)
                {
                    foreach (var others in PairsFrom(rank + 1, ranksLeft - 1))
                    {
                        yield return others.Union(CardSet.Of(ofRank[a], ofRank[b]));
                    }
                }
            }
        }
    }

    /// <summary>"Ba Đôi Thông chặt được: một cây 2 …", "Tứ Quý chặt được: một cây 2 …", "Tứ Đôi Thông chặt được: một cây 2 …".</summary>
    [Theory]
    [InlineData("2h", ThreePairs345, 6)]
    [InlineData("2s", ThreePairs345, 3)]
    [InlineData("2d", FourNines, 6)]
    [InlineData("2c", FourNines, 3)]
    [InlineData("2h", FourPairsJQKA, 6)]
    [InlineData("2s", FourPairsJQKA, 3)]
    public void A_bomb_played_on_a_single_two_is_a_chop_and_the_two_is_owed(string two, string bomb, int price)
    {
        var state = Started(DealWith(firstSeat: 0, two, bomb)).After((0, two));

        var chopped = state.Move(1, bomb);

        Assert.True(chopped.Accepted);
        Assert.Equal(new Chop(ChopperSeat: 1, ChoppedSeat: 0, Combo(two), price), chopped.Chop);
        Assert.Equal([new Chop(1, 0, Combo(two), price)], chopped.State.Chops);
    }

    /// <summary>"Tứ Quý chặt được: … Đôi 2 …", "Tứ Đôi Thông chặt được: … Đôi 2 …" — "đôi heo tính từng con".</summary>
    [Theory]
    [InlineData("2s 2c", FourNines, 6)]
    [InlineData("2s 2d", FourNines, 9)]
    [InlineData("2d 2h", FourNines, 12)]
    [InlineData("2c 2h", FourPairsJQKA, 9)]
    [InlineData("2d 2h", FourPairsJQKA, 12)]
    public void A_bomb_played_on_a_pair_of_twos_is_a_chop_and_both_twos_are_owed(string twos, string bomb, int price)
    {
        var state = Started(DealWith(firstSeat: 0, twos, bomb)).After((0, twos));

        var chopped = state.Move(1, bomb);

        Assert.Equal(new Chop(1, 0, Combo(twos), price), chopped.Chop);
    }

    /// <summary>
    /// "… hoặc Ba Đôi Thông nhỏ hơn", "… Ba Đôi Thông hoặc Tứ Quý nhỏ hơn", "… Ba Đôi Thông, Tứ Quý, hoặc Tứ Đôi Thông nhỏ
    /// hơn": a bomb beaten by a bomb is chopped too — also when it was LED, as each of these is.
    /// </summary>
    [Theory]
    [InlineData(ThreePairs345, ThreePairs678, 6)]      // three pair-straights by bigger three pair-straights
    [InlineData(ThreePairs345, FourNines, 6)]          // … by a four of a kind
    [InlineData(ThreePairs345, FourPairsJQKA, 6)]      // … by four pair-straights
    [InlineData(FourNines, FourTens, 10)]              // a four of a kind by a bigger one
    [InlineData(FourNines, FourPairsJQKA, 10)]         // … by four pair-straights
    [InlineData("2s 2c 2d 2h", FourPairs3456, 28)]     // four twos, which nothing else chops: a four of a kind and four twos
    [InlineData(FourPairs3456, FourPairsJQKA, 10)]     // four pair-straights by bigger ones
    public void A_bomb_that_was_led_and_is_beaten_by_a_bomb_is_chopped(string led, string bomb, int price)
    {
        var lead = Started(DealWith(firstSeat: 0, led, bomb)).Move(0, led);
        var chopped = lead.State.Move(1, bomb);

        // Leading a bomb chops nothing; beating it does.
        Assert.Null(lead.Chop);
        Assert.Empty(lead.State.Chops);
        Assert.Equal(new Chop(1, 0, Combo(led), price), chopped.Chop);
    }

    /// <summary>"A 2 beaten by a higher 2 is not a chop and costs nothing" — and no ordinary play, pass or refusal is one.</summary>
    [Fact]
    public void A_two_beaten_by_a_higher_two_is_no_chop_and_neither_is_any_play_that_is_not_a_bomb_on_a_two_or_a_bomb()
    {
        var state = Started(DealWith(firstSeat: 0, "2s 2c Ks 9s 9c", "2d 2h As Ac 6s"));

        var higherTwo = state.After((0, "2s")).Move(1, "2d");
        var higherPairOfTwos = state.After((0, "2s 2c")).Move(1, "2d 2h");
        var aceOnKing = state.After((0, "Ks")).Move(1, "As");
        var pairOnPair = state.After((0, "9s 9c")).Move(1, "As Ac");
        var pass = state.After((0, "2s")).Move(1, Pass);
        var refused = state.After((0, "2s")).Move(1, "6s");

        Assert.True(higherTwo.Accepted && higherPairOfTwos.Accepted && aceOnKing.Accepted && pairOnPair.Accepted && pass.Accepted);
        Assert.Null(higherTwo.Chop);
        Assert.Null(higherPairOfTwos.Chop);
        Assert.Null(aceOnKing.Chop);
        Assert.Null(pairOnPair.Chop);
        Assert.Null(pass.Chop);
        Assert.Equal(MoveRefusal.DoesNotBeat, refused.Refusal);
        Assert.Null(refused.Chop);
        Assert.Empty(higherTwo.State.Chops);
        Assert.Empty(pass.State.Chops);
    }

    /// <summary>
    /// "Chain: EVERY chop is its own bill. If C chops B's hàng, B owes C the price of B's hàng, and what A owes B stands.
    /// Nothing is ever cancelled or refunded."
    /// </summary>
    [Fact]
    public void Every_chop_of_a_chain_is_recorded_on_its_own_and_none_is_taken_back()
    {
        var state = Started(DealWith(firstSeat: 0, "2h", ThreePairs345, FourNines, FourPairsJQKA)).After((0, "2h"));

        var first = state.Move(1, ThreePairs345);
        var second = first.State.Move(2, FourNines);
        var third = second.State.Move(3, FourPairsJQKA);

        Assert.Equal(new Chop(1, 0, Combo("2h"), 6), first.Chop);
        Assert.Equal(new Chop(2, 1, Combo(ThreePairs345), 6) { ChopsAChop = true }, second.Chop);
        Assert.Equal(new Chop(3, 2, Combo(FourNines), 10) { ChopsAChop = true }, third.Chop);
        Assert.Equal(
            [
                new Chop(1, 0, Combo("2h"), 6),
                new Chop(2, 1, Combo(ThreePairs345), 6) { ChopsAChop = true },
                new Chop(3, 2, Combo(FourNines), 10) { ChopsAChop = true },
            ],
            third.State.Chops);

        // The trick ends, a new one is played: the list only grows.
        var later = third.State.After((0, Pass), (1, Pass), (2, Pass));
        Assert.Equal(3, later.Chops.Length);
        Assert.Equal(3, later.TurnSeat);
    }

    /// <summary>"The play that ENDS the game can be a chop and still pays": it is in the move's result and in the outcome.</summary>
    [Fact]
    public void The_play_that_ends_the_round_can_be_a_chop_and_the_outcome_keeps_every_chop()
    {
        // Seat 1 gets rid of a nine-card straight, then holds only the four kings; seat 2 wins that trick and leads a two.
        var state = Started(DealWith(
                firstSeat: 0,
                "3c 4c 5c 6c 7c 8c 9c 10c Jc",
                "3h 4h 5h 6h 7h 8h 9h 10h Jh Ks Kc Kd Kh",
                "4d 5d 6d 7d 8d 9d 10d Jd Qd 2h"))
            .After(
                (0, "3c 4c 5c 6c 7c 8c 9c 10c Jc"),
                (1, "3h 4h 5h 6h 7h 8h 9h 10h Jh"),
                (2, "4d 5d 6d 7d 8d 9d 10d Jd Qd"),
                (0, Pass),
                (1, Pass),
                (2, "2h"),
                (0, Pass));

        var last = state.Move(1, "Ks Kc Kd Kh");

        Assert.True(last.State.IsFinished);
        Assert.IsType<RoundFinished>(Assert.Single(last.Events));
        Assert.Equal(new Chop(ChopperSeat: 1, ChoppedSeat: 2, Combo("2h"), 6), last.Chop);
        Assert.Equal([new Chop(1, 2, Combo("2h"), 6)], last.State.Outcome!.Chops);
        Assert.Equal(last.State.Chops, last.State.Outcome.Chops);
    }

    [Fact]
    public void A_round_won_at_the_deal_has_no_chop()
    {
        var start = Round.Start(
            DealOf(firstSeat: 0, "3s 3c 5d 5h 8s 8c Jd Qh Ks Ac 6d 10h 7s", "2s 2c 2d 2h 4s 6c 9d Jh Kd Ah 4d 6h 9s"),
            LightBombsRules.OtherRounds);

        Assert.True(start.State.IsFinished);
        Assert.Empty(start.State.Chops);
        Assert.Empty(start.State.Outcome!.Chops);
    }

    [Fact]
    public void A_seat_of_a_chop_has_played_a_card_so_it_no_longer_holds_thirteen()
    {
        var state = Started(DealWith(firstSeat: 0, "2h", FourNines)).After((0, "2h"), (1, FourNines));

        var chop = Assert.Single(state.Chops);
        Assert.Equal(12, state.HandOf(chop.ChoppedSeat).Count);
        Assert.Equal(9, state.HandOf(chop.ChopperSeat).Count);
    }
}
