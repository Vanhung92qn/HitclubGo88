using System.Collections.Immutable;
using Games.TienLen.StakeMultiples;

namespace Games.TienLen.Tests;

/// <summary>
/// Rounds played until every place is taken (<see cref="RoundEnding.AllPlaced"/>), by the hundred: random and loaded deals,
/// seats that like to chop, "shy" seats that pass whenever they may — the seats that get knocked out ("cóng") — and seats
/// that keep a two for their very last play, so that a seat goes out on something that can be chopped, and seats that keep
/// a four of a kind to chop with. Every
/// move is held against a reading of the rules written HERE — who goes out, who is knocked out and when, whose turn it is,
/// who leads when nobody answers or when the trick's winner has gone out — and the money of every round against the
/// owner's table worked out HERE from the outcome (docs/cong/SO-LUAT-NHOM-A.md §11.2), not from
/// <see cref="PlaceSettlement"/>. Then the counts: every rare case was met, many times.
/// </summary>
public sealed class PlacePropertyTests
{
    private const long Stake = 1_000;

    // The owner's table, in half stakes, written out once more on purpose: this list and the rules' constants must agree.
    private const int LastPlace = 2;
    private const int ThirdPlace = 2;
    private const int NeverPlayed = 4;
    private const int InstantWin = 4;
    private const int RakeBasisPoints = 200;

    [Theory]
    [InlineData(2, 1_500)]
    [InlineData(3, 1_500)]
    [InlineData(4, 1_500)]
    public void Rounds_played_until_every_place_is_taken_follow_the_rules_and_pay_the_owners_table(int players, int rounds)
    {
        var random = new Random(20261213 + players);
        var seen = new Dictionary<string, int>();
        void Saw(string what) => seen[what] = seen.GetValueOrDefault(what) + 1;

        for (var round = 0; round < rounds; round++)
        {
            var context = $"{players} players, round {round}";
            var seats = Enumerable.Range(0, Deal.MaximumPlayers).OrderBy(_ => random.Next()).Take(players).Order().ToArray();
            var deal = round % 3 == 2 ? ChopPropertyTests.LoadedDeal(seats, random) : Deal.Shuffle(seats, new SeededShuffleSource(random.Next()));
            var rules = round % 4 == 0 ? StakeMultiplesRules.Rules : StakeMultiplesTests.PlacesAlone;
            var shy = seats.Where(_ => random.Next(3) == 0).ToHashSet();
            var kept = deal.Hands.Where(_ => random.Next(2) == 0).Where(h => h.Hand.CountOfRank(Card.TwoRank) > 0)
                .ToDictionary(h => h.Seat, h => h.Hand.Highest);
            var bombs = deal.Hands.Where(h => !kept.ContainsKey(h.Seat) && random.Next(3) > 0)
                .Select(h => (h.Seat, Rank: Enumerable.Range(Card.LowestRank, Card.AceRank - Card.LowestRank + 1).FirstOrDefault(rank => h.Hand.CountOfRank(rank) == Card.SuitCount)))
                .Where(keeper => keeper.Rank != 0)
                .ToDictionary(keeper => keeper.Seat, keeper => CardSet.AllOfRank(keeper.Rank));

            var start = Round.Start(deal, rules);
            var state = start.State;
            var reading = new Reading(deal);
            while (!state.IsFinished)
            {
                var seat = state.TurnSeat!.Value;
                Assert.True(reading.Plays(seat), $"{context}: seat {seat} is to act and is out of the round");
                bool tableSeatWasOutBefore(RoundState now) => now.OnTableSeat is { } table && !reading.Plays(table);
                if (state.OnTable is null && FourPairStraightIn(state.HandOf(seat)) is { } fourPairs)
                {
                    Assert.Equal(MoveRefusal.FourPairStraightLead, Round.Check(state, seat, Move.Play(fourPairs)));
                    Saw("four pair-straights refused as a lead");
                }

                var move = tableSeatWasOutBefore(state) && ChopOf(state) is { } chopIt ? chopIt
                    : shy.Contains(seat) && state.OnTable is not null ? Move.Pass
                    : kept.TryGetValue(seat, out var two) ? KeepingForLast(state, two, random)
                    : bombs.TryGetValue(seat, out var bomb) && state.HandOf(seat).ContainsAll(bomb) ? KeepingToChop(state, bomb, random)
                    : ChopPropertyTests.Choose(state, random);
                var tableSeat = state.OnTableSeat;
                var tableSeatWasOut = tableSeat is { } table && !reading.Plays(table);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"{context}: seat {seat} {move.Cards}: {result.Refusal}");
                if (move.Cards.Count == 8 && Combination.Classify(move.Cards)!.Kind == CombinationKind.FourPairStraight)
                {
                    Assert.NotNull(state.OnTable);
                    Saw("four pair-straights played on the table");
                }

                var expected = reading.After(seat, move, tableSeat);
                state = result.State;
                var told = result.Events;

                if (result.Chop is { } chop)
                {
                    Saw(chop.ChopsAChop ? "chop of a chop" : "chop");
                    if (tableSeatWasOut)
                    {
                        Saw("last play of a seat that went out chopped");
                    }
                }

                if (expected.Finished)
                {
                    var outcome = Assert.IsType<RoundFinished>(Assert.Single(told)).Outcome;
                    Assert.Equal(reading.Placed.Concat(reading.Playing()), outcome.Places);
                    Assert.Equal(reading.KnockedOut, outcome.NeverPlayed);
                    Assert.Equal(reading.Placed[0], outcome.WinnerSeat);
                    break;
                }

                Assert.True(expected.Turn == state.TurnSeat, $"{context}: seat {seat} {move.Cards}: the turn is {state.TurnSeat}, the reading says {expected.Turn}");
                Assert.Equal(reading.Placed, state.Placed);
                Assert.Equal(reading.KnockedOut, state.KnockedOut);
                Assert.Equal(expected.Reset, state.OnTable is null);
                Assert.Equal(expected.Reset, told[^1] is TrickReset reset && reset.LeaderSeat == expected.Turn);

                if (expected.WentOut)
                {
                    Assert.Equal(new CardsPlayed(seat, Combination.Classify(move.Cards)!, 0, expected.Turn!.Value), told[0]);
                    Assert.Equal(new PlaceTaken(seat, reading.Placed.Count), told[1]);
                    var knockedNow = told.OfType<NeverPlayedOut>().SingleOrDefault();
                    Assert.Equal(reading.Placed.Count == 1 && !reading.KnockedOut.IsEmpty, knockedNow is not null);
                    if (knockedNow is not null)
                    {
                        Assert.Equal(reading.KnockedOut, knockedNow.Seats);
                        Saw($"{knockedNow.Seats.Length} knocked out, round goes on");
                    }

                    Saw("seat went out, round goes on");
                    if (Combination.Classify(move.Cards)!.CanBeChopped)
                    {
                        Saw("seat went out on something that can be chopped, round goes on");
                    }
                }

                if (expected.Reset && !move.IsPass)
                {
                    Saw(expected.WentOut ? "nobody answers a seat that went out" : "nobody left to answer: leads again");
                }

                if (expected.Reset && move.IsPass && tableSeat is { } winner && expected.Turn != winner)
                {
                    Saw("trick won by a seat that went out: next seat still playing leads");
                }
            }

            var finished = state.Outcome!;
            Saw(finished.InstantWin is not null ? "instant win" : "played");
            if (finished.InstantWin is null)
            {
                Saw($"{finished.NeverPlayed.Length} knocked out");
                Saw(finished.ThreeOfSpadesFinish ? "out on the three of spades" : "out on something else");
            }

            var settlement = TienLenSettlement.Settle(finished, Stake, RakeBasisPoints, rules.MaximumLoss(Stake, players));
            Assert.True(
                SheetNets(finished).SequenceEqual(settlement.Seats.Select(s => s.Net)),
                $"{context}: the table says {string.Join(',', SheetNets(finished))}, the settlement {string.Join(',', settlement.Seats.Select(s => s.Net))}");
            Assert.Equal(0, settlement.Seats.Sum(s => s.Net) + settlement.Rake);
            Assert.All(settlement.Seats, s => Assert.True(s.OwedInUnits <= StakeMultiplesRules.MaximumBillInUnits, context));
        }

        var said = string.Join("; ", seen.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}: {kv.Value}"));
        TestContext.Current.TestOutputHelper?.WriteLine(said);

        // Every rare case, many times: about half of what the seeded run meets (2/3/4 players, 2026-12-13).
        Assert.True(seen.GetValueOrDefault("played") >= rounds * 2 / 3, said);
        Assert.True(seen.GetValueOrDefault("instant win") >= 60, said);
        Assert.True(seen.GetValueOrDefault("0 knocked out") >= 200, said);
        Assert.True(seen.GetValueOrDefault("1 knocked out") >= 200, said);
        Assert.True(seen.GetValueOrDefault("out on the three of spades") >= 8, said);
        Assert.True(seen.GetValueOrDefault("chop of a chop") >= 15, said);
        Assert.True(seen.GetValueOrDefault("four pair-straights refused as a lead") >= 50, said);
        if (players >= 3)
        {
            Assert.True(seen.GetValueOrDefault("2 knocked out") >= 60, said);
            Assert.True(seen.GetValueOrDefault("seat went out, round goes on") >= 300, said);
            Assert.True(seen.GetValueOrDefault("trick won by a seat that went out: next seat still playing leads") >= 150, said);
            Assert.True(seen.GetValueOrDefault("nobody left to answer: leads again") >= 50, said);
            Assert.True(seen.GetValueOrDefault("last play of a seat that went out chopped") >= 4, said);
        }

        // Only at four can a seat go out with nobody to answer it while two seats still play.
        if (players == 4)
        {
            Assert.True(seen.GetValueOrDefault("3 knocked out") >= 20, said);
            Assert.True(seen.GetValueOrDefault("1 knocked out, round goes on") >= 300, said);
            Assert.True(seen.GetValueOrDefault("nobody answers a seat that went out") >= 3, said);
        }
    }

    // A chop of what is on the table, when the seat to act has one: the last play of a seat that went out is chopped
    // whenever it can be, so that rounds where it is are many.
    private static Move? ChopOf(RoundState state)
    {
        var onTable = state.OnTable!;
        var chops = RandomRounds.LegalPlays(state).Where(play => Combination.Classify(play)!.IsChopOf(onTable)).ToList();
        return chops.Count > 0 ? Move.Play(chops[0]) : null;
    }

    // A seat that keeps a four of a kind to chop with: it chops when it can, and plays anything else otherwise.
    private static Move KeepingToChop(RoundState state, CardSet bomb, Random random)
    {
        var plays = RandomRounds.LegalPlays(state);
        if (state.OnTable is { } onTable && plays.Contains(bomb) && Combination.Classify(bomb)!.IsChopOf(onTable))
        {
            return Move.Play(bomb);
        }

        var others = plays.Where(play => !play.Overlaps(bomb)).ToList();
        return others.Count > 0 && (state.OnTable is null || random.Next(3) > 0) ? Move.Play(others[random.Next(others.Count)])
            : state.OnTable is not null ? Move.Pass
            : Move.Play(plays[random.Next(plays.Count)]);
    }

    // A seat that keeps a two for its very last play: anything else first, and the two alone at the end.
    private static Move KeepingForLast(RoundState state, Card two, Random random)
    {
        var hand = state.HandOf(state.TurnSeat!.Value);
        var plays = RandomRounds.LegalPlays(state);
        var others = plays.Where(play => !play.Contains(two)).ToList();
        if (others.Count > 0 && (state.OnTable is null || random.Next(3) > 0))
        {
            return Move.Play(others[random.Next(others.Count)]);
        }

        return state.OnTable is not null ? Move.Pass
            : plays.Contains(CardSet.Of(two)) && hand.Count == 1 ? Move.Play(CardSet.Of(two))
            : Move.Play(plays[random.Next(plays.Count)]);
    }

    /// <summary>
    /// The owner's table on an outcome (§11.2), and chop money, seat by seat: who pays whom, then 2% of what each seat is
    /// paid at the end, rounded down. Nets by ascending seat.
    /// </summary>
    private static long[] SheetNets(RoundOutcome outcome)
    {
        const long Half = Stake / 2;
        var net = outcome.Hands.ToDictionary(h => h.Seat, _ => 0L);
        var paidAtEnd = outcome.Hands.ToDictionary(h => h.Seat, _ => 0L);
        CardSet HandOf(int seat) => outcome.Hands.Single(h => h.Seat == seat).Hand;
        void Pay(int from, int to, int halves)
        {
            net[from] -= halves * Half;
            net[to] += halves * Half;
            paidAtEnd[to] += halves * Half;
        }

        if (outcome.InstantWin is not null)
        {
            foreach (var (seat, hand) in outcome.Hands.Where(h => h.Seat != outcome.WinnerSeat))
            {
                Pay(seat, outcome.WinnerSeat, InstantWin + Thoi(hand));
            }
        }
        else
        {
            var places = outcome.Places;
            var first = places[0];
            var times = outcome.ThreeOfSpadesFinish ? 2 : 1;
            foreach (var seat in outcome.NeverPlayed)
            {
                Pay(seat, first, (NeverPlayed * times) + Thoi(HandOf(seat)));
            }

            if (outcome.NeverPlayed.IsEmpty)
            {
                Pay(places[^1], first, LastPlace * times);
                if (Thoi(HandOf(places[^1])) is > 0 and var thoi)
                {
                    Pay(places[^1], places[^2], thoi);
                }
            }

            if (outcome.Hands.Length == 4 && places.Length >= 3)
            {
                Pay(places[2], places[1], ThirdPlace);
            }
        }

        foreach (var seat in net.Keys.ToArray())
        {
            net[seat] -= paidAtEnd[seat] * RakeBasisPoints / 10_000;
        }

        // A chop is paid by the seat chopped to the chopper of the last link of its chain.
        for (var i = 0; i < outcome.Chops.Length; i++)
        {
            var last = i;
            while (last + 1 < outcome.Chops.Length && outcome.Chops[last + 1].ChopsAChop)
            {
                last++;
            }

            net[outcome.Chops[i].ChoppedSeat] -= outcome.Chops[i].PriceInUnits * Half;
            net[outcome.Chops[last].ChopperSeat] += outcome.Chops[i].PriceInUnits * Half;
        }

        return [.. net.OrderBy(kv => kv.Key).Select(kv => kv.Value)];
    }

    // Thối in half stakes: red two 2, black two 1, and the bombs the cards are charged for at 3, 6 and 6.
    private static int Thoi(CardSet hand)
    {
        var bombs = StakeMultiplesRules.Prices.CostliestBombs(hand);
        var twos = hand.Where(card => card.IsTwo).ToArray();
        return (2 * twos.Count(card => card.Suit is Suit.Hearts or Suit.Diamonds)) + twos.Count(card => card.Suit is Suit.Spades or Suit.Clubs)
            + (3 * bombs.ThreePairStraights) + (6 * bombs.FoursOfAKind) + (6 * bombs.FourPairStraights);
    }

    // Two cards of each of four ranks in a row below the twos, the lowest such, or null.
    private static CardSet? FourPairStraightIn(CardSet hand)
    {
        for (var lowest = Card.LowestRank; lowest + 3 <= Card.AceRank; lowest++)
        {
            var cards = CardSet.Empty;
            for (var rank = lowest; rank < lowest + 4 && hand.CountOfRank(rank) >= 2; rank++)
            {
                cards = cards.Union(CardSet.Of([.. hand.Where(card => card.Rank == rank).Take(2)]));
            }

            if (cards.Count == 8)
            {
                return cards;
            }
        }

        return null;
    }

    /// <summary>
    /// The round as the sheet and the owner's answers tell it, kept move by move beside the rules: hands, passes, the seats
    /// that went out in order, the seats knocked out. Nothing here is read from a <see cref="RoundState"/>.
    /// </summary>
    private sealed class Reading(Deal deal)
    {
        private readonly int[] _seats = [.. deal.Hands.Select(h => h.Seat)];
        private readonly Dictionary<int, CardSet> _hands = deal.Hands.ToDictionary(h => h.Seat, h => h.Hand);
        private readonly HashSet<int> _passed = [];

        public List<int> Placed { get; } = [];

        public ImmutableArray<int> KnockedOut { get; private set; } = [];

        public bool Plays(int seat) => !_hands[seat].IsEmpty && !KnockedOut.Contains(seat);

        public IEnumerable<int> Playing() => _seats.Where(Plays);

        /// <param name="tableSeat">The seat whose play was on the table before the move, if any.</param>
        public (bool Finished, int? Turn, bool Reset, bool WentOut) After(int seat, Move move, int? tableSeat)
        {
            var wentOut = false;
            if (move.IsPass)
            {
                _passed.Add(seat);
                var table = tableSeat!.Value;
                if (_seats.All(other => other == table || _passed.Contains(other) || !Plays(other)))
                {
                    _passed.Clear();
                    return (false, Plays(table) ? table : NextAround(table, Plays), true, false);
                }

                return (false, NextAround(seat, other => Plays(other) && !_passed.Contains(other)), false, false);
            }

            _hands[seat] = _hands[seat].Except(move.Cards);
            if (_hands[seat].IsEmpty)
            {
                wentOut = true;
                Placed.Add(seat);

                // "lúc nhất về, ai chưa ra lá nào là cóng, bị loại ngay".
                if (Placed.Count == 1)
                {
                    KnockedOut = [.. _seats.Where(other => _hands[other].Count == Deal.HandSize)];
                }

                if (Playing().Count() <= 1)
                {
                    return (true, null, false, true);
                }
            }

            int? answer = _seats.Any(other => other != seat && Plays(other) && !_passed.Contains(other))
                ? NextAround(seat, other => Plays(other) && !_passed.Contains(other))
                : null;
            if (answer is { } next)
            {
                return (false, next, false, wentOut);
            }

            _passed.Clear();
            return (false, Plays(seat) ? seat : NextAround(seat, Plays), true, wentOut);
        }

        private int NextAround(int from, Func<int, bool> takes)
        {
            var at = Array.IndexOf(_seats, from);
            for (var step = 1; step < _seats.Length; step++)
            {
                var candidate = _seats[(at + step) % _seats.Length];
                if (takes(candidate))
                {
                    return candidate;
                }
            }

            throw new InvalidOperationException($"No seat after {from}.");
        }
    }
}
