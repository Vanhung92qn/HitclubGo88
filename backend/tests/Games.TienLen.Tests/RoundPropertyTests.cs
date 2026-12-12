using System.Numerics;

namespace Games.TienLen.Tests;

/// <summary>
/// Whole rounds played at random, by the thousand, from seeded deals — two, three and four players on seats of any
/// number. The client never ends or unblocks a round by itself: a state machine that gets stuck is a frozen table with
/// money inside, and no error anywhere. (The successor of the inherited <c>Van_luon_ket_thuc_khong_bao_gio_treo</c>,
/// for a round that ends with its first empty hand.)
/// </summary>
public sealed class RoundPropertyTests
{
    [Theory]
    [InlineData(2, 1_200)]
    [InlineData(3, 800)]
    [InlineData(4, 600)]
    public void Every_random_round_ends_with_one_empty_hand_keeps_its_52_cards_and_tells_what_happened(int players, int rounds)
    {
        var random = new Random(20261009 + players);
        var plays = 0;
        var passes = 0;
        var resets = 0;
        var bombsPlayed = 0;
        var timeouts = 0;

        for (var round = 0; round < rounds; round++)
        {
            var context = $"{players} players, round {round}";
            var seats = Enumerable.Range(0, Deal.MaximumPlayers).OrderBy(_ => random.Next()).Take(players).ToArray();
            var deal = Deal.Shuffle(seats, new SeededShuffleSource(random.Next()));
            var state = Round.Start(deal, TestRounds.NoInstantWins).State;

            var undealt = deal.Hands.Aggregate(CardSet.FullDeck, (deck, h) => deck.Except(h.Hand));
            var pile = CardSet.Empty;
            var follower = new EventFollower(deal);
            var clientPassCount = 0;
            var moves = 0;
            Assert.True(undealt.Count == Card.DeckSize - (Deal.HandSize * players), context);

            while (!state.IsFinished)
            {
                Assert.True(++moves <= Deal.HandSize * players * players, $"{context}: the round does not end");
                var seat = state.TurnSeat ?? throw new Xunit.Sdk.XunitException($"{context}: nobody is to act in a round that is not over");
                var acting = state.Seats.Single(s => s.Seat == seat);
                Assert.True(!acting.HasPassed && !acting.Hand.IsEmpty, $"{context}: the turn is with a seat that passed or holds nothing");

                // Anybody else is refused, and a refusal changes nothing.
                var other = seats[random.Next(players)];
                if (other != seat)
                {
                    var refused = Round.Pass(state, other);
                    Assert.True(refused.Refusal == MoveRefusal.NotYourTurn && ReferenceEquals(refused.State, state) && refused.Events.IsEmpty, context);
                }

                var move = RandomRounds.Choose(state, random, out var timedOut);
                timeouts += timedOut ? 1 : 0;
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"{context}: seat {seat} {move} refused with {result.Refusal}");
                var after = result.State;

                if (move.IsPass)
                {
                    passes++;
                    Assert.True(state.OnTable is not null, $"{context}: a pass on a free lead was accepted");
                    Assert.True(result.Events[0] is TurnPassed passed && passed.Seat == seat && passed.NextSeat == after.TurnSeat, context);

                    // The client clears its table by counting passes (TienLenFullScreenGameView.ts:1013-1038): one more
                    // pass, and a new trick when the count reaches the opponents that still hold cards — the same number
                    // from every seat's point of view while nobody is out. The server must reset exactly then.
                    clientPassCount++;
                    var opponentsWithCards = state.Seats.Select(viewer => state.Seats.Count(s => s.Seat != viewer.Seat && !s.Hand.IsEmpty)).Distinct().Single();
                    var clientStartsNewTrick = clientPassCount >= opponentsWithCards;
                    clientPassCount = clientStartsNewTrick ? 0 : clientPassCount;

                    var reset = result.Events.OfType<TrickReset>().SingleOrDefault();
                    Assert.True(clientStartsNewTrick == (reset is not null), $"{context}: the client and the server disagree on a new trick");
                    Assert.True(result.Events.Length == (reset is null ? 1 : 2), context);
                    if (reset is not null)
                    {
                        resets++;
                        Assert.True(reset.LeaderSeat == state.OnTableSeat && after.TurnSeat == reset.LeaderSeat, $"{context}: the trick's winner does not lead");
                        Assert.True(after.OnTable is null && after.OnTableSeat is null && after.Seats.All(s => !s.HasPassed), context);
                    }
                    else
                    {
                        Assert.True(after.Seats.Single(s => s.Seat == seat).HasPassed && after.TurnSeat != state.OnTableSeat, context);
                        Assert.True(Equals(after.OnTable, state.OnTable) && after.OnTableSeat == state.OnTableSeat, context);
                    }

                    Assert.True(after.HandOf(seat) == state.HandOf(seat), context);
                }
                else
                {
                    plays++;
                    var play = Combination.Classify(move.Cards) ?? throw new Xunit.Sdk.XunitException($"{context}: {move.Cards} was accepted");
                    bombsPlayed += play.IsBomb ? 1 : 0;
                    Assert.True(state.OnTable is null || play.Beats(state.OnTable), $"{context}: {play.Cards} was accepted on {state.OnTable?.Cards}");
                    Assert.True(state.HandOf(seat).ContainsAll(move.Cards) && !pile.Overlaps(move.Cards), context);
                    Assert.True(after.HandOf(seat) == state.HandOf(seat).Except(move.Cards), context);
                    pile = pile.Union(move.Cards);

                    var told = Assert.Single(result.Events);
                    if (after.IsFinished)
                    {
                        Assert.True(told is RoundFinished finished && ReferenceEquals(finished.Outcome, after.Outcome), context);
                    }
                    else
                    {
                        Assert.True(told == new CardsPlayed(seat, play, after.HandOf(seat).Count, NextInTrick(state, seat)), $"{context}: {told}");
                        Assert.True(after.TurnSeat != seat && Equals(after.OnTable, play) && after.OnTableSeat == seat, context);
                    }
                }

                // Nobody else's cards moved; the 52 cards are in the hands, in the pile or never dealt, each once.
                Assert.True(after.Seats.Where(s => s.Seat != seat).All(s => s.Hand == state.HandOf(s.Seat)), context);
                var inHands = after.Seats.Aggregate(CardSet.Empty, (all, s) => all.Union(s.Hand));
                Assert.True(inHands.Count == after.Seats.Sum(s => s.Hand.Count), $"{context}: two seats hold the same card");
                Assert.True(inHands.Count + pile.Count + undealt.Count == Card.DeckSize, context);
                Assert.True(inHands.Union(pile).Union(undealt) == CardSet.FullDeck, context);

                // The events alone say what every seat may know.
                follower.Follow(result.Events);
                follower.AssertMatches(after, context);
                state = after;
            }

            // "Ván bài kết thúc khi 1 trong các người chơi đã đánh hết bài trên tay": one empty hand, the winner's.
            var outcome = state.Outcome ?? throw new Xunit.Sdk.XunitException($"{context}: a finished round has an outcome");
            Assert.True(state.TurnSeat is null, context);
            Assert.True(state.Seats.Count(s => s.Hand.IsEmpty) == 1 && state.HandOf(outcome.WinnerSeat).IsEmpty, context);
            Assert.True(outcome.InstantWin is null && outcome.FinishingPlay is not null, context);
            Assert.True(pile.ContainsAll(outcome.FinishingPlay.Cards), context);
            Assert.Equal(state.Seats.Select(s => new SeatHand(s.Seat, s.Hand)), outcome.Hands);

            // The money of the round: nothing created, nothing lost, nobody billed above the amount held at the deal.
            var stake = random.Next(1, 1_000_000);
            var settlement = CardCountSettlement.Settle(outcome, stake, LightBombsRules.DefaultRakeBasisPoints);
            Assert.True(settlement.Losers.Sum(l => l.Amount) == settlement.Collected && settlement.WinnerNet + settlement.Rake == settlement.Collected, context);
            Assert.True(settlement.Losers.Length == players - 1 && settlement.Losers.All(l => l.Amount > 0), context);
            Assert.True(settlement.Losers.All(l => l.Amount <= LightBombsRules.Prices.MaximumLoss(stake, players)), context);

            // And with the chops of the round counted in (ChopPropertyTests looks at them one by one): the same two promises
            // for every seat, the winner included.
            Assert.True(settlement.Seats.Sum(s => s.Net) + settlement.Rake == 0, context);
            Assert.True(settlement.Seats.All(s => (long)s.OwedInCards * stake <= LightBombsRules.Prices.MaximumLoss(stake, players)), context);
        }

        // The run must have met every kind of move to mean anything.
        Assert.True(plays > rounds * 5 && passes > rounds && resets > rounds && timeouts > rounds, $"{plays} plays, {passes} passes, {resets} resets, {timeouts} timeouts");
        Assert.True(bombsPlayed > 0, "no bomb was ever played");
    }

    /// <summary>
    /// The lowest card alone is always a play a leading seat can make, so a server that plays <see cref="Round.TimeoutMove"/>
    /// for every seat ends every round: rounds played by the clock alone.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_round_in_which_every_seat_times_out_still_ends(int players)
    {
        for (var round = 0; round < 300; round++)
        {
            var state = Round.Start(Deal.Shuffle([.. Enumerable.Range(0, players)], new SeededShuffleSource(round)), TestRounds.NoInstantWins).State;
            var first = state.TurnSeat;
            var moves = 0;
            while (!state.IsFinished)
            {
                Assert.True(++moves <= Deal.HandSize * players, $"round {round} does not end");
                var result = Round.Apply(state, state.TurnSeat!.Value, Round.TimeoutMove(state));
                Assert.True(result.Accepted, $"round {round}: the timeout move was refused with {result.Refusal}");
                state = result.State;
            }

            // Everybody passes on the leader's card, so the first seat leads every trick and goes out alone.
            Assert.Equal(first, state.Outcome!.WinnerSeat);
            Assert.All(state.Seats.Where(s => s.Seat != first), s => Assert.Equal(Deal.HandSize, s.Hand.Count));
        }
    }

    // The next seat, ascending and round, that had not passed before this play — worked out without the code under test.
    private static int NextInTrick(RoundState before, int seat)
    {
        var order = before.Seats.Select(s => s.Seat).Order().ToList();
        var from = order.IndexOf(seat);
        for (var step = 1; step < order.Count; step++)
        {
            var candidate = order[(from + step) % order.Count];
            if (!before.Seats.Single(s => s.Seat == candidate).HasPassed)
            {
                return candidate;
            }
        }

        throw new Xunit.Sdk.XunitException("Nobody is left to answer a play.");
    }

    /// <summary>What a table knows from the events alone: how many cards each seat holds, the play to beat, who passed, whose turn it is.</summary>
    private sealed class EventFollower(Deal deal)
    {
        private readonly Dictionary<int, int> _cardsLeft = deal.Hands.ToDictionary(h => h.Seat, h => h.Hand.Count);
        private readonly HashSet<int> _passed = [];
        private Combination? _onTable;
        private int? _turn = deal.FirstSeat;

        public void Follow(IEnumerable<RoundEvent> events)
        {
            foreach (var told in events)
            {
                switch (told)
                {
                    case CardsPlayed played:
                        _cardsLeft[played.Seat] = played.CardsLeft;
                        _onTable = played.Play;
                        _turn = played.NextSeat;
                        break;
                    case TurnPassed passed:
                        _passed.Add(passed.Seat);
                        _turn = passed.NextSeat;
                        break;
                    case TrickReset reset:
                        _passed.Clear();
                        _onTable = null;
                        _turn = reset.LeaderSeat;
                        break;
                    case RoundFinished finished:
                        foreach (var (seat, hand) in finished.Outcome.Hands)
                        {
                            _cardsLeft[seat] = hand.Count;
                        }

                        _onTable = finished.Outcome.FinishingPlay;
                        _turn = null;
                        break;
                    default:
                        throw new Xunit.Sdk.XunitException($"Unexpected event {told}.");
                }
            }
        }

        public void AssertMatches(RoundState state, string context)
        {
            Assert.True(_turn == state.TurnSeat, $"{context}: the events say seat {_turn} is to act, the state says {state.TurnSeat}");
            Assert.True(Equals(_onTable, state.OnTable), $"{context}: the events and the state disagree on the table");
            foreach (var seat in state.Seats)
            {
                Assert.True(_cardsLeft[seat.Seat] == seat.Hand.Count, $"{context}: seat {seat.Seat}'s card count");
                Assert.True(state.IsFinished || _passed.Contains(seat.Seat) == seat.HasPassed, $"{context}: seat {seat.Seat}'s pass");
            }
        }
    }
}

/// <summary>Random play for the property tests.</summary>
internal static class RandomRounds
{
    /// <summary>
    /// Every play the rules take from the seat to act, found by offering every subset of its hand: deliberately dumb, so
    /// that it shares no shortcut with the rules.
    /// </summary>
    public static List<CardSet> LegalPlays(RoundState state)
    {
        var seat = state.TurnSeat ?? throw new InvalidOperationException("The round is over.");
        var cards = state.HandOf(seat).ToArray();
        var subsets = new CardSet[1 << cards.Length];
        var plays = new List<CardSet>();
        for (var mask = 1; mask < subsets.Length; mask++)
        {
            var subset = subsets[mask & (mask - 1)].Union(CardSet.Of(cards[BitOperations.TrailingZeroCount(mask)]));
            subsets[mask] = subset;
            if (Round.Check(state, seat, Move.Play(subset)) is null)
            {
                plays.Add(subset);
            }
        }

        return plays;
    }

    /// <summary>One move for the seat to act: the timeout move one time in ten, else a pass or any legal play.</summary>
    public static Move Choose(RoundState state, Random random, out bool timedOut)
    {
        timedOut = random.Next(10) == 0;
        if (timedOut)
        {
            return Round.TimeoutMove(state);
        }

        var plays = LegalPlays(state);
        return state.OnTable is not null && (plays.Count == 0 || random.Next(100) < 35)
            ? Move.Pass
            : Move.Play(plays[random.Next(plays.Count)]);
    }
}
