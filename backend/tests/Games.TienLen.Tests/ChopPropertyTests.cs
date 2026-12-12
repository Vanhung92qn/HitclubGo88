using System.Numerics;

namespace Games.TienLen.Tests;

/// <summary>
/// Chop money over whole rounds, by the thousand: deals loaded with twos, fours of a kind and pairs in a row, played by
/// seats that lead what can be chopped and chop whenever they can. What a chop is and what it costs is worked out HERE,
/// from the sentences of the rule sheet's "Chặt hàng" paragraph and the owner's price list (2026-10-10) and from the raw
/// cards — never from <see cref="Combination.IsChopOf"/>, <see cref="Combination.Beats"/> or
/// <see cref="LightBombsRules.Prices.ChopPriceInCards"/> — and compared, play by play, with what the round records. Then the money:
/// conserved to the coin, the end of the round untouched by the chops, nobody owing more than the server held.
/// </summary>
public sealed class ChopPropertyTests
{
    // The owner's prices, in cards, written out once more on purpose: this list and the constants of the rules must agree.
    private const int RedTwoPrice = 6;
    private const int BlackTwoPrice = 3;
    private const int ThreePairStraightPrice = 6;
    private const int FourOfAKindPrice = 10;
    private const int FourPairStraightPrice = 10;

    // What a set of cards is to the "Chặt hàng" paragraph.
    internal enum Reading
    {
        Nothing,
        SingleTwo,
        PairOfTwos,
        ThreePairStraight,
        FourOfAKind,
        FourPairStraight,
    }

    [Theory]
    [InlineData(2, 900)]
    [InlineData(3, 700)]
    [InlineData(4, 600)]
    public void Every_chop_of_a_random_round_is_one_by_the_rule_sheet_and_its_money_is_conserved(int players, int rounds)
    {
        var random = new Random(20261010 + players);
        var chopsOf = new Dictionary<Reading, int>();
        var chopsBy = new Dictionary<Reading, int>();
        var fourTwosChopped = 0;
        var chopsOfAChop = 0;
        var chopsThatEndedTheRound = 0;
        var roundsWithoutChop = 0;
        var winnersThatOweChopMoney = 0;
        var winnersBelowZero = 0;
        var losersAboveZero = 0;
        var mostOwedByAChoppedSeat = 0;

        for (var round = 0; round < rounds; round++)
        {
            var context = $"{players} players, round {round}";
            var seats = Enumerable.Range(0, Deal.MaximumPlayers).OrderBy(_ => random.Next()).Take(players).ToArray();
            var deal = LoadedDeal(seats, random);
            var state = Round.Start(deal, TestRounds.NoInstantWins).State;
            Assert.True(state.Chops.IsEmpty, context);

            var expected = new List<Chop>();
            var tableIsAChop = false;
            var moves = 0;
            while (!state.IsFinished)
            {
                Assert.True(++moves <= Deal.HandSize * players * players, $"{context}: the round does not end");
                var seat = state.TurnSeat!.Value;
                var move = Choose(state, random);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"{context}: seat {seat} {move} refused with {result.Refusal}");

                if (move.IsPass || state.OnTable is null || !SheetSaysChop(move.Cards, state.OnTable.Cards))
                {
                    // A pass, a lead, a higher card of the same kind: nobody owes anybody anything for it.
                    Assert.True(result.Chop is null, $"{context}: {move} on {state.OnTable?.Cards} was recorded as the chop {result.Chop}");
                    tableIsAChop = move.IsPass && tableIsAChop && result.State.OnTable is not null;
                }
                else
                {
                    var chop = result.Chop ?? throw new Xunit.Sdk.XunitException($"{context}: {move.Cards} on {state.OnTable.Cards} is a chop and was not recorded");
                    Assert.True(chop.ChopperSeat == seat && chop.ChoppedSeat == state.OnTableSeat, $"{context}: {chop}");
                    Assert.True(chop.Chopped.Cards == state.OnTable.Cards, $"{context}: {chop}");
                    Assert.True(chop.PriceInCards == SheetPrice(state.OnTable.Cards), $"{context}: {chop.Chopped.Cards} chopped at {chop.PriceInCards}");
                    Assert.True(chop.ChopsAChop == tableIsAChop, $"{context}: {chop} - the play on the table was {(tableIsAChop ? string.Empty : "no ")}chop");

                    // What was chopped came out of the chopped seat's own thirteen cards, and the two seats differ.
                    Assert.True(chop.ChopperSeat != chop.ChoppedSeat && deal.Hands.Single(h => h.Seat == chop.ChoppedSeat).Hand.ContainsAll(chop.Chopped.Cards), context);

                    expected.Add(chop);
                    chopsOf[Read(chop.Chopped.Cards)] = chopsOf.GetValueOrDefault(Read(chop.Chopped.Cards)) + 1;
                    chopsBy[Read(move.Cards)] = chopsBy.GetValueOrDefault(Read(move.Cards)) + 1;
                    fourTwosChopped += chop.Chopped.Cards == CardSet.AllOfRank(Card.TwoRank) ? 1 : 0;
                    chopsOfAChop += tableIsAChop ? 1 : 0;
                    chopsThatEndedTheRound += result.State.IsFinished ? 1 : 0;
                    tableIsAChop = true;
                }

                // Every chop so far, in the order made, and never one fewer: nothing is cancelled.
                Assert.True(result.State.Chops.SequenceEqual(expected), $"{context}: the state keeps {result.State.Chops.Length} chops, {expected.Count} were made");
                state = result.State;
            }

            var outcome = state.Outcome!;
            Assert.True(outcome.Chops.SequenceEqual(expected), context);
            roundsWithoutChop += expected.Count == 0 ? 1 : 0;

            // The money. The rake of the day most of the time, any rake at all otherwise. EVERY outcome a round produces is
            // settled here: what Settle asks of an outcome's chops (a seat's thirteen cards, the play that ended the round,
            // the bombs a chopper needed) refuses none of them - a refusal would be an exception, and this test red.
            var stake = random.Next(1, 1_000_000);
            var rakeBasisPoints = random.Next(4) == 0 ? random.Next(CardCountSettlement.WholeInBasisPoints + 1) : LightBombsRules.DefaultRakeBasisPoints;
            var settlement = CardCountSettlement.Settle(outcome, stake, rakeBasisPoints);
            var withoutChops = CardCountSettlement.Settle(outcome with { Chops = [] }, stake, rakeBasisPoints);
            var maximumLoss = LightBombsRules.Prices.MaximumLoss(stake, players);

            // Nothing created, nothing lost.
            Assert.True(settlement.Seats.Sum(s => s.Net) + settlement.Rake == 0, $"{context}: the nets and the rake add up to {settlement.Seats.Sum(s => s.Net) + settlement.Rake}");
            Assert.True(settlement.Seats.Length == players && settlement.Chops.SequenceEqual(expected), context);

            // No rake on chop money: the end of the round is what it is without the chops.
            Assert.True(settlement.Rake == withoutChops.Rake && settlement.Collected == withoutChops.Collected, context);
            Assert.True(settlement.WinnerNet == withoutChops.WinnerNet, context);
            Assert.True(settlement.Losers.Select(l => (l.Seat, l.Cards, l.Amount)).SequenceEqual(withoutChops.Losers.Select(l => (l.Seat, l.Cards, l.Amount))), context);

            foreach (var seat in settlement.Seats)
            {
                var plain = withoutChops.Seats.Single(s => s.Seat == seat.Seat);
                var suffered = expected.Where(c => c.ChoppedSeat == seat.Seat).ToList();
                var made = expected.Where(c => c.ChopperSeat == seat.Seat).ToList();
                var paidInCards = suffered.Sum(c => SheetPrice(c.Chopped.Cards));
                var receivedInCards = made.Sum(c => SheetPrice(c.Chopped.Cards));

                // The seat's net: what it was without the chops, plus the chops it made, less the chops it suffered.
                Assert.True(seat.Net == plain.Net + ((long)receivedInCards * stake) - ((long)paidInCards * stake), $"{context}: seat {seat.Seat} nets {seat.Net}");
                Assert.True(seat.RakePaid == plain.RakePaid, context);

                // Its lines: the ones it had, then one for its chops when it has any.
                SettlementLine[] chopPaid = suffered.Count == 0 ? [] : [new(SettlementReason.ChopPaid, suffered.Count, paidInCards, (long)paidInCards * stake)];
                SettlementLine[] chopReceived = made.Count == 0 ? [] : [new(SettlementReason.ChopReceived, made.Count, receivedInCards, (long)receivedInCards * stake)];
                Assert.True(seat.Owes.SequenceEqual([.. plain.Owes, .. chopPaid]), $"{context}: seat {seat.Seat} owes {string.Join(", ", seat.Owes)}");
                Assert.True(seat.Receives.SequenceEqual([.. plain.Receives, .. chopReceived]), $"{context}: seat {seat.Seat} receives {string.Join(", ", seat.Receives)}");

                // Nobody owes more than the server held at the deal - and a seat that was chopped stays below what the
                // exhaustive search found (MaximumLossTests).
                Assert.True((long)seat.OwedInCards * stake <= maximumLoss && -seat.Net <= maximumLoss, $"{context}: seat {seat.Seat} owes {seat.OwedInCards} cards");

                // What a seat receives is owed by the others, each of them the hold at most: the limit on the stake
                // (LightBombsRules.Prices.MaximumLoss) keeps every amount of the round JavaScript-safe with chop money as without.
                Assert.True(seat.Net <= maximumLoss * (players - 1), $"{context}: seat {seat.Seat} nets {seat.Net}");
                if (suffered.Count > 0)
                {
                    Assert.True(seat.OwedInCards <= MaximumLossTests.MostAChoppedSeatCanOwe, $"{context}: seat {seat.Seat}, chopped, owes {seat.OwedInCards} cards");
                    Assert.True(state.HandOf(seat.Seat).Count < Deal.HandSize, $"{context}: a seat that never played was chopped");
                    mostOwedByAChoppedSeat = Math.Max(mostOwedByAChoppedSeat, seat.OwedInCards);
                }

                var isWinner = seat.Seat == outcome.WinnerSeat;
                winnersThatOweChopMoney += isWinner && suffered.Count > 0 ? 1 : 0;
                winnersBelowZero += isWinner && seat.Net < 0 ? 1 : 0;
                losersAboveZero += !isWinner && seat.Net > 0 ? 1 : 0;
            }
        }

        // To mean anything the run must have met, and this is all it is required to have met: each of the five things that
        // can be chopped; among the fours of a kind the four twos, whose price (28) is the one that is not on the owner's
        // list; each of the three bombs as the thing that chops; a chop of a chop; a chop that ended the round; a winner
        // that owes chop money, one below zero, a loser above it; rounds without any chop, and more rounds with one than
        // without.
        var roundsWithAChop = rounds - roundsWithoutChop;
        var met = $"chopped: {string.Join(", ", chopsOf.OrderBy(c => c.Key).Select(c => $"{c.Key} {c.Value}"))} (the four twos {fourTwosChopped}); "
            + $"chopped by: {string.Join(", ", chopsBy.OrderBy(c => c.Key).Select(c => $"{c.Key} {c.Value}"))}; {chopsOfAChop} chops of a chop, "
            + $"{chopsThatEndedTheRound} ended the round, {roundsWithAChop} rounds with a chop and {roundsWithoutChop} without, "
            + $"{winnersThatOweChopMoney} winners chopped, {winnersBelowZero} winners below zero, {losersAboveZero} losers above zero, "
            + $"a chopped seat owed up to {mostOwedByAChoppedSeat} cards";
        Reading[] things = [Reading.SingleTwo, Reading.PairOfTwos, Reading.ThreePairStraight, Reading.FourOfAKind, Reading.FourPairStraight];
        Reading[] bombs = [Reading.ThreePairStraight, Reading.FourOfAKind, Reading.FourPairStraight];
        Assert.All(things, thing => Assert.True(chopsOf.GetValueOrDefault(thing) > 0, $"no {thing} was chopped - {met}"));
        Assert.All(bombs, bomb => Assert.True(chopsBy.GetValueOrDefault(bomb) > 0, $"no {bomb} chopped anything - {met}"));
        Assert.True(chopsOf.GetValueOrDefault(Reading.SingleTwo) > rounds / 10 && fourTwosChopped > 0, met);
        Assert.True(chopsOfAChop > 0 && chopsThatEndedTheRound > 0, met);
        Assert.True(roundsWithoutChop > 0 && roundsWithAChop > roundsWithoutChop, met);
        Assert.True(winnersThatOweChopMoney > 0 && winnersBelowZero > 0 && losersAboveZero > 0, met);
    }

    /// <summary>
    /// The reading this test makes of raw cards names exactly the twos and the bombs of the rules: every subset of four
    /// hundred hands that hold them, read both ways. The oracle above is no weaker than what it checks.
    /// </summary>
    [Fact]
    public void The_reading_of_the_sheet_made_here_names_exactly_the_twos_and_the_bombs()
    {
        var random = new Random(20261010);
        var named = new HashSet<Reading>();
        for (var i = 0; i < 400; i++)
        {
            var hand = RandomHands.Loaded(random).ToArray();
            var subsets = new CardSet[1 << hand.Length];
            for (var mask = 1; mask < subsets.Length; mask++)
            {
                var cards = subsets[mask & (mask - 1)].Union(CardSet.Of(hand[BitOperations.TrailingZeroCount(mask)]));
                subsets[mask] = cards;
                var expected = Combination.Classify(cards) switch
                {
                    { Kind: CombinationKind.SingleCard } when cards.Single().IsTwo => Reading.SingleTwo,
                    { Kind: CombinationKind.Pair } when cards.All(card => card.IsTwo) => Reading.PairOfTwos,
                    { Kind: CombinationKind.ThreePairStraight } => Reading.ThreePairStraight,
                    { Kind: CombinationKind.FourOfAKind } => Reading.FourOfAKind,
                    { Kind: CombinationKind.FourPairStraight } => Reading.FourPairStraight,
                    _ => Reading.Nothing,
                };

                Assert.True(Read(cards) == expected, $"{cards} read as {Read(cards)}");
                named.Add(expected);
            }
        }

        Assert.Equal(Enum.GetValues<Reading>().Order(), named.Order());
    }

    // "Ba Đôi Thông chặt được: một cây 2 hoặc Ba Đôi Thông nhỏ hơn. Tứ Quý chặt được: một cây 2, Đôi 2, Ba Đôi Thông hoặc
    // Tứ Quý nhỏ hơn. Tứ Đôi Thông chặt được: một cây 2, Đôi 2, Ba Đôi Thông, Tứ Quý, hoặc Tứ Đôi Thông nhỏ hơn."
    // "Nhỏ hơn" is by the highest card, rank then suit.
    internal static bool SheetSaysChop(CardSet play, CardSet table)
    {
        var tableIsSmaller = table.Max(card => card.Order) < play.Max(card => card.Order);
        return (Read(play), Read(table)) switch
        {
            (Reading.ThreePairStraight, Reading.SingleTwo) => true,
            (Reading.ThreePairStraight, Reading.ThreePairStraight) => tableIsSmaller,
            (Reading.FourOfAKind, Reading.SingleTwo or Reading.PairOfTwos or Reading.ThreePairStraight) => true,
            (Reading.FourOfAKind, Reading.FourOfAKind) => tableIsSmaller,
            (Reading.FourPairStraight, Reading.SingleTwo or Reading.PairOfTwos or Reading.ThreePairStraight or Reading.FourOfAKind) => true,
            (Reading.FourPairStraight, Reading.FourPairStraight) => tableIsSmaller,
            _ => false,
        };
    }

    // "Heo đen 3 lá, heo đỏ 6 lá, đôi heo tính từng con, ba đôi thông 6 lá, tứ quý 10 lá, tứ đôi thông 10 lá" - and "giá
    // chặt = giá thối của đúng những lá đó": every two among the cards by its colour, and the bomb the cards make when
    // they make one. Four twos are both.
    private static int SheetPrice(CardSet chopped)
    {
        var twos = chopped.Where(card => card.Rank == Card.TwoRank).Sum(card => card.Suit is Suit.Hearts or Suit.Diamonds ? RedTwoPrice : BlackTwoPrice);
        return twos + Read(chopped) switch
        {
            Reading.SingleTwo or Reading.PairOfTwos => 0,
            Reading.ThreePairStraight => ThreePairStraightPrice,
            Reading.FourOfAKind => FourOfAKindPrice,
            Reading.FourPairStraight => FourPairStraightPrice,
            _ => throw new Xunit.Sdk.XunitException($"{chopped} cannot be chopped."),
        };
    }

    // From the ranks alone: one two, two twos, four cards of one rank, or three or four pairs of ranks in a row below the two.
    internal static Reading Read(CardSet cards)
    {
        int[] ranks = [.. cards.Select(card => card.Rank).Order()];
        if (ranks[^1] == Card.TwoRank)
        {
            return ranks[0] != Card.TwoRank ? Reading.Nothing : ranks.Length switch
            {
                1 => Reading.SingleTwo,
                2 => Reading.PairOfTwos,
                4 => Reading.FourOfAKind,
                _ => Reading.Nothing,
            };
        }

        if (ranks.Length == 4 && ranks[0] == ranks[3])
        {
            return Reading.FourOfAKind;
        }

        if (ranks.Length is not (6 or 8))
        {
            return Reading.Nothing;
        }

        for (var i = 0; i < ranks.Length; i++)
        {
            if (ranks[i] != ranks[0] + (i / 2))
            {
                return Reading.Nothing;
            }
        }

        return ranks.Length == 6 ? Reading.ThreePairStraight : Reading.FourPairStraight;
    }

    // A seat that likes chops: it goes out as soon as its whole hand is one play (a bomb kept for last then ends the round
    // on a two or on a smaller bomb: a chop that ends the round); it leads something that can be chopped two times in
    // three when it holds any, and answers with a bomb four times in five when it can; otherwise it plays like the seats
    // of RoundPropertyTests.
    internal static Move Choose(RoundState state, Random random)
    {
        var plays = RandomRounds.LegalPlays(state);
        var hand = state.HandOf(state.TurnSeat!.Value);
        if (plays.Contains(hand))
        {
            return Move.Play(hand);
        }

        if (state.OnTable is null)
        {
            var bait = plays.Where(play => Read(play) != Reading.Nothing).ToList();
            return Move.Play(bait.Count > 0 && random.Next(3) > 0 ? bait[random.Next(bait.Count)] : plays[random.Next(plays.Count)]);
        }

        var bombs = plays.Where(play => Read(play) is Reading.ThreePairStraight or Reading.FourOfAKind or Reading.FourPairStraight).ToList();
        if (bombs.Count > 0 && random.Next(5) > 0)
        {
            return Move.Play(bombs[random.Next(bombs.Count)]);
        }

        return plays.Count == 0 || random.Next(100) < 35 ? Move.Pass : Move.Play(plays[random.Next(plays.Count)]);
    }

    // Thirteen cards a seat, dealt rank by rank: the four cards of a rank go to one seat three times in ten, as two pairs
    // to seats drawn apart half the time, one by one otherwise. Hands full of twos, fours of a kind and pairs in a row.
    // That alone almost never deals what the rarest chops need, so one deal in three is BIASED towards them first: four
    // ranks in a row go as two pairs each to two seats - two four pair-straights of the same ranks, of which the one with
    // the higher card chops the other - and, half of those times, the four twos go to one seat: only four pair-straights
    // chop them.
    internal static Deal LoadedDeal(int[] seats, Random random)
    {
        var hands = seats.ToDictionary(seat => seat, _ => new List<Card>());
        var loose = new List<Card>();
        var ranks = Enumerable.Range(Card.LowestRank, Card.RankCount).ToList();
        if (random.Next(3) == 0)
        {
            const int Pairs = 4;
            var lowest = random.Next(Card.LowestRank, Card.AceRank - Pairs + 2);
            var holders = seats.OrderBy(_ => random.Next()).Take(2).ToArray();
            for (var rank = lowest; rank < lowest + Pairs; rank++)
            {
                Card[] cards = [.. Enum.GetValues<Suit>().OrderBy(_ => random.Next()).Select(suit => Card.Of(rank, suit))];
                hands[holders[0]].AddRange(cards[..2]);
                hands[holders[1]].AddRange(cards[2..]);
                ranks.Remove(rank);
            }

            if (random.Next(2) == 0)
            {
                hands[seats[random.Next(seats.Length)]].AddRange(Enum.GetValues<Suit>().Select(suit => Card.Of(Card.TwoRank, suit)));
                ranks.Remove(Card.TwoRank);
            }
        }

        foreach (var rank in ranks.OrderBy(_ => random.Next()))
        {
            Card[] cards = [.. Enum.GetValues<Suit>().OrderBy(_ => random.Next()).Select(suit => Card.Of(rank, suit))];
            int[] groups = random.Next(10) switch
            {
                < 3 => [4],
                < 8 => [2, 2],
                _ => [1, 1, 1, 1],
            };

            var next = 0;
            foreach (var size in groups)
            {
                var group = cards[next..(next + size)];
                next += size;
                var withRoom = seats.Where(seat => hands[seat].Count + size <= Deal.HandSize).ToArray();
                if (withRoom.Length == 0)
                {
                    loose.AddRange(group);
                }
                else
                {
                    hands[withRoom[random.Next(withRoom.Length)]].AddRange(group);
                }
            }
        }

        // What found no room as a group fills the hands card by card; with fewer than four seats some cards stay undealt.
        foreach (var card in loose.OrderBy(_ => random.Next()))
        {
            var withRoom = seats.Where(seat => hands[seat].Count < Deal.HandSize).ToArray();
            if (withRoom.Length > 0)
            {
                hands[withRoom[random.Next(withRoom.Length)]].Add(card);
            }
        }

        return new Deal(seats.Select(seat => new SeatHand(seat, CardSet.Of([.. hands[seat]]))), seats[random.Next(seats.Length)]);
    }
}
