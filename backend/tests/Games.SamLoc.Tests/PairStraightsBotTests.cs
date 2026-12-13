using System.Collections.Immutable;
using Games.SamLoc.PairStraights;
using static Games.SamLoc.Tests.TestCards;

namespace Games.SamLoc.Tests;

/// <summary>
/// The bots under the gen-B rules (<see cref="PairStraightsRules"/>): a chain of chops paid to its last chopper, weighed by the
/// search as the settlement pays it and played out by the expert from the chain on the table; and whole rounds of every brain
/// with no move refused and the money balanced. Deals rich in bombs, so that chains happen.
/// </summary>
public sealed class PairStraightsBotTests
{
    private static readonly PairStraightsRules Rules = PairStraightsRules.Rules;

    [Theory]
    [InlineData(3, 300)]
    [InlineData(4, 250)]
    [InlineData(5, 200)]
    public void The_search_pays_a_chain_of_chops_as_the_settlement_does(int seats, int rounds)
    {
        var random = new Random(20261213 + seats);
        var source = new SeededShuffleSource(20261214 + seats);
        var (settled, chained, moved, searched) = (0, 0, 0, 0);
        for (var round = 0; round < rounds; round++)
        {
            var state = Opened(BombDeal(seats, source).Deal);
            if (state.IsFinished)
            {
                continue;
            }

            var person = round % seats;
            var value = 0;
            while (!state.IsFinished)
            {
                var seat = state.TurnSeat!.Value;
                var move = ChopFirst(state, random);
                var sight = SightOf(state, seat, person);
                var search = new SightSearch(sight, RoundIntent.Win, Rules);

                // What the move pays now, and the chain it leaves: the next position's sight must hold the same chain.
                value += search.After(move).Chop;
                var chain = search.ChainAfter(move);
                if (moved++ % 7 == 0)
                {
                    // A search puts back the chain of the position it started from.
                    search.Best(300);
                    Assert.Equal(new SightSearch(sight, RoundIntent.Win, Rules).Chain, search.Chain);
                    searched++;
                }

                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"round {round}: seat {seat} {move} refused with {result.Refusal}");
                state = result.State;
                chained += result.Chop is { ChopsAChop: true } ? 1 : 0;
                if (!state.IsFinished)
                {
                    Assert.Equal(new SightSearch(SightOf(state, state.TurnSeat!.Value, person), RoundIntent.Win, Rules).Chain, chain);
                }
            }

            // Money between bots is the house's: what the moves paid the bots' side is what the person's chop lines say, turned.
            var line = Settlement.Settle(state.Outcome!, stake: 1, rakeBasisPoints: 0).Seats.Single(line => line.Seat == person);
            var chopNet = line.Receives.Where(l => l.Reason == SettlementReason.ChopReceived).Sum(l => l.Amount)
                - line.Owes.Where(l => l.Reason == SettlementReason.ChopPaid).Sum(l => l.Amount);
            Assert.True(-chopNet == value, $"round {round}: the search paid the bots {value}, the settlement {-chopNet}");
            settled++;
        }

        Assert.True(settled > rounds / 2 && chained > rounds / 10 && searched > 100, $"{settled} rounds settled, {chained} chops of a chop, {searched} searches");
    }

    [Fact]
    public void The_expert_plays_out_from_the_chain_on_the_table()
    {
        // A (deciding) played 2♥, B (player 11) chopped it with a four of sevens, and A holds four pairs in a row.
        var memory = new SeatMemory(
            Cards("3s 3c 4s 4c 5s 5c 6s 6c 9h"),
            HasPlayed: true,
            [new Opponent(11, 6, false), new Opponent(12, 10, false)],
            Combo("7s 7c 7d 7h"),
            OnTableBy: 11,
            Cards("2h 7s 7c 7d 7h"),
            Declaration.None,
            [new ChoppedPlay(null, Combo("2h"))]);
        var hands = new[] { Cards("8s 8c 9s 9c 10d Jc"), Cards("Jd Jh Qd Qh Kd Kh Ad Ah 3h 4h") };

        var state = ExpertBrain.PlayedOutFrom(memory, hands, Rules);
        Assert.True(state.OnTableIsAChop);
        Assert.Equal([new Chop(1, 0, Combo("2h"), 10)], state.Chops);

        // A chops the four back with four pairs: the chop chains, and A, last chopper, owes its own two to nobody.
        var chopped = Round.Apply(state, 0, Move.Play(Cards("3s 3c 4s 4c 5s 5c 6s 6c")));
        Assert.True(chopped.Accepted);
        Assert.Equal(new Chop(0, 1, Combo("7s 7c 7d 7h"), 10) { ChopsAChop = true }, chopped.Chop);

        // A chain that ends in no play on the table: refused.
        Assert.Throws<ArgumentException>(() => ExpertBrain.PlayedOutFrom(memory with { OnTable = null, OnTableBy = null }, hands, Rules));
    }

    [Fact]
    public void The_baseline_keeps_pairs_in_a_row_back_as_it_keeps_a_four()
    {
        // Leading, a long hand, nobody close: the three pairs in a row stay in the hand for a chop, the lead goes on junk.
        var memory = new SeatMemory(
            Cards("3s 3c 4s 4c 5s 5c 7h 9h Jd Kd"),
            HasPlayed: false,
            [new Opponent(11, 10, false), new Opponent(12, 10, false)],
            OnTable: null,
            OnTableBy: null,
            CardSet.Empty,
            Declaration.None);

        var move = new BaselineBrain(Rules).Decide(memory, new SeededShuffleSource(1));
        Assert.False(move.IsPass);
        Assert.Equal(CardSet.Of(Card.Of(7, Suit.Hearts)), move.Cards);
    }

    [Theory]
    [InlineData(3, 60)]
    [InlineData(4, 48)]
    public void Every_brain_plays_whole_rounds_sends_no_play_the_rules_refuse_and_owes_within_the_hold(int seats, int rounds)
    {
        var source = new SeededShuffleSource(20261215 + seats);
        ISeatBrain[] brains = [new NoviceBrain(Rules), new BaselineBrain(Rules), new ExpertBrain(Rules, deals: 4)];
        var super = new SuperExpertBrain(Rules, nodes: 3_000, aloneNodes: 1_000);
        var (pairStraights, chained, played, hidden) = (0, 0, 0, 0);
        for (var round = 0; round < rounds; round++)
        {
            var (deal, lead) = BombDeal(seats, source, hidden: round % 2 == 1);
            var state = Opened(deal);
            if (state.IsFinished)
            {
                continue;
            }

            // Seat 0 is the person, a brain of the memory a client gives; the others see the table.
            var person = 0;
            var brain = brains[round % brains.Length];
            var cardsPlayed = CardSet.Empty;
            var hasPlayed = new bool[seats];
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < 400, "A round that does not end.");
                var seat = state.TurnSeat!.Value;
                hidden += CouldSendANamedRefusal(state) ? 1 : 0;

                // In a hidden deal the round opens on the three pairs, and the next seat holds the four pairs refused on them.
                var move = moves == 0 && !lead.IsEmpty ? Move.Play(lead)
                    : seat == person ? brain.Decide(MemoryOf(state, seat, hasPlayed[seat], cardsPlayed), source)
                    : super.Best(SightOf(state, seat, person), RoundIntent.Win);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"round {round}, {brain.GetType().Name} at seat 0: seat {seat} {move} refused with {result.Refusal}");
                if (!move.IsPass)
                {
                    cardsPlayed = cardsPlayed.Union(move.Cards);
                    hasPlayed[seat] = true;
                    pairStraights += Rules.Classify(move.Cards)!.Kind is CombinationKind.ThreePairStraight or CombinationKind.FourPairStraight ? 1 : 0;
                }

                chained += result.Chop is { ChopsAChop: true } ? 1 : 0;
                state = result.State;
            }

            // The money balances, and no seat owes more than the hold (the settlement throws on either; asked here as well).
            var settled = Settlement.Settle(state.Outcome!, stake: 1_000, PairStraightsRules.DefaultRakeBasisPoints);
            Assert.Equal(0, settled.Seats.Sum(seat => seat.Net) + settled.Rake);
            Assert.All(settled.Seats, seat => Assert.True(seat.OwedInCards <= Rules.Prices.MaximumBillInCards(seats), $"round {round}: seat {seat.Seat} owes {seat.OwedInCards} cards"));
            played++;
        }

        // It saw what it asks about: pairs in a row played, and seats to act that held four pairs the rules refuse by name.
        Assert.True(played > rounds / 2 && pairStraights > 20 && hidden > 5, $"{played} rounds, {pairStraights} pairs in a row played, {chained} chops of a chop, {hidden} chances of a named refusal");
    }

    // The seat to act holds a play the rules refuse by name on three pairs in a row (17 or 18): a bot that asked anything but the
    // rules would send it.
    private static bool CouldSendANamedRefusal(SamLocRoundState state)
    {
        if (state.OnTable is not { Kind: CombinationKind.ThreePairStraight } onTable)
        {
            return false;
        }

        var hand = state.HandOf(state.TurnSeat!.Value);
        return Enumerable.Range(Card.LowestRank, Card.TwoRank - Card.LowestRank - 2).Any(low =>
            Enumerable.Range(low, 4).All(rank => hand.CountOfRank(rank) >= 2)
            && Round.CheckPlay(Rules, onTable, Enumerable.Range(low, 4).Aggregate(CardSet.Empty, (all, rank) => all.Union(CardSet.Of([.. hand.Where(card => card.Rank == rank).Take(2)])))) is
                MoveRefusal.FourPairStraightWithTwosOnLowerThreePairs or MoveRefusal.FourPairStraightFromTheTablesLowestPair);
    }

    // A deal where every seat holds a bomb — a four, three or four pairs in a row — and most a two; the rest at random. Hidden:
    // the first seat holds three pairs in a row, its lead, and the next four pairs the rules refuse on them by name (18, or 17
    // with twos on top).
    private static (Deal Deal, CardSet Lead) BombDeal(int seats, SeededShuffleSource source, bool hidden = false)
    {
        var free = CardSet.FullDeck;
        var hands = new CardSet[seats];
        bool Take(CardSet cards, int seat)
        {
            if (!free.ContainsAll(cards) || hands[seat].Count + cards.Count > Deal.HandSize)
            {
                return false;
            }

            hands[seat] = hands[seat].Union(cards);
            free = free.Except(cards);
            return true;
        }

        static CardSet Pairs(int low, int count, int suit) =>
            Enumerable.Range(low, count).Aggregate(CardSet.Empty, (all, rank) => all.Union(CardSet.Of(Card.Of(rank, (Suit)suit), Card.Of(rank, (Suit)(suit + 1)))));

        for (var seat = 0; seat < seats; seat++)
        {
            hands[seat] = CardSet.Empty;
        }

        var (three, four, lead) = (source.NextBelow(seats), -1, CardSet.Empty);
        if (hidden)
        {
            four = (three + 1) % seats;
            var low = Card.LowestRank + source.NextBelow(9);
            lead = Pairs(low, 3, 0);
            Take(lead, three);
            Take(Pairs(source.NextBelow(2) == 0 ? low : 12, 4, 2), four);
        }

        for (var seat = 0; seat < seats; seat++)
        {
            if (hidden && (seat == three || seat == four))
            {
                continue;
            }

            var kind = source.NextBelow(3);
            var low = Card.LowestRank + source.NextBelow(kind == 0 ? Card.RankCount - 1 : kind == 1 ? 11 : 10);
            var bomb = kind switch
            {
                0 => CardSet.AllOfRank(low),
                1 or 2 => Enumerable.Range(low, kind + 2).Aggregate(CardSet.Empty, (all, rank) => all.Union(CardSet.Of([.. free.Where(card => card.Rank == rank).Take(2)]))),
                _ => CardSet.Empty,
            };
            if (kind is 1 or 2 && bomb.Count != (kind + 2) * 2)
            {
                bomb = CardSet.Empty;
            }

            Take(bomb, seat);
            if (source.NextBelow(3) > 0 && free.FirstOrDefault(card => card.Rank == Card.TwoRank) is { Rank: Card.TwoRank } two)
            {
                Take(CardSet.Of(two), seat);
            }
        }

        var rest = free.ToArray();
        for (var i = rest.Length - 1; i > 0; i--)
        {
            var j = source.NextBelow(i + 1);
            (rest[i], rest[j]) = (rest[j], rest[i]);
        }

        var at = 0;
        for (var seat = 0; seat < seats; seat++)
        {
            while (hands[seat].Count < Deal.HandSize)
            {
                hands[seat] = hands[seat].Union(CardSet.Of(rest[at++]));
            }
        }

        return (new Deal(hands.Select((hand, seat) => new SeatHand(seat, hand)), hidden ? three : source.NextBelow(seats)), lead);
    }

    // Past the asking, nobody declared; a win at the deal comes back finished.
    private static SamLocRoundState Opened(Deal deal)
    {
        var state = Round.Start(deal, Rules).State;
        if (state.IsFinished)
        {
            return state;
        }

        foreach (var seat in state.Seats.Select(held => held.Seat).ToList())
        {
            state = Round.Answer(state, seat, false).State;
        }

        return Round.OpenPlay(state).State;
    }

    // A chop when there is one, a single two or a bomb half the time otherwise, else a pass or any play: chains as often as the
    // cards allow.
    private static Move ChopFirst(SamLocRoundState state, Random random)
    {
        var plays = RandomRounds.LegalPlays(state);
        var chops = state.OnTable is { } onTable ? plays.FindAll(play => Rules.IsChopOf(Rules.Classify(play)!, onTable)) : [];
        if (chops.Count > 0 && random.Next(10) < 9)
        {
            return Move.Play(chops[random.Next(chops.Count)]);
        }

        var choppable = plays.FindAll(play => Rules.ChopPriceInCards(Rules.Classify(play)!) is not null);
        if (choppable.Count > 0 && random.Next(2) == 0)
        {
            return Move.Play(choppable[random.Next(choppable.Count)]);
        }

        return state.OnTable is not null && (plays.Count == 0 || random.Next(3) == 0) ? Move.Pass : Move.Play(plays[random.Next(plays.Count)]);
    }

    // The chops of the chain the play on the table ends, first to last: the last chop made, and those it chopped before it.
    private static List<Chop> ChainOf(SamLocRoundState state)
    {
        var chain = new List<Chop>();
        if (!state.OnTableIsAChop)
        {
            return chain;
        }

        for (var i = state.Chops.Length - 1; i >= 0; i--)
        {
            chain.Insert(0, state.Chops[i]);
            if (!state.Chops[i].ChopsAChop)
            {
                break;
            }
        }

        return chain;
    }

    private static TableSight SightOf(SamLocRoundState state, int seat, int person) =>
        SightArena.SightOf(state, seat, person) with { ChopChain = [.. ChainOf(state).Select(chop => new SeenChop(chop.ChoppedSeat, chop.Chopped))] };

    private static SeatMemory MemoryOf(SamLocRoundState state, int seat, bool hasPlayed, CardSet played) =>
        SightArena.MemoryOf(state, seat, hasPlayed, played) with
        {
            ChopChain = [.. ChainOf(state).Select(chop => new ChoppedPlay(chop.ChoppedSeat == seat ? null : chop.ChoppedSeat, chop.Chopped))],
        };
}
