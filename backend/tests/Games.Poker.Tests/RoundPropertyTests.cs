namespace Games.Poker.Tests;

/// <summary>
/// Whole rounds played at random, a hundred thousand of them, two to nine seats, chips from one chip to four hundred
/// stakes, every kind of move — refused ones too — and boards that run out. The client never ends or unblocks a round by
/// itself: a round that gets stuck is a frozen table with chips inside, and a settlement off by one chip is money made or
/// lost with no error anywhere. So every round must end, and every chip must be where the rules say.
/// </summary>
public sealed class RoundPropertyTests
{
    private const int Rounds = 100_000;

    [Fact]
    public void Every_random_round_ends_and_every_chip_is_where_the_rules_say()
    {
        var random = new Random(20261028);
        var seen = new Dictionary<string, int>();
        void Saw(string what) => seen[what] = seen.GetValueOrDefault(what) + 1;

        for (var round = 0; round < Rounds; round++)
        {
            var players = 2 + (round % (Deal.MaximumPlayers - 1));
            var context = $"round {round}, {players} players";
            var setup = RandomRounds.Setup(random, players);
            var seats = setup.Deal.Seats.ToArray();
            if (setup.Chips[setup.BigBlindSeat] < setup.BigBlind)
            {
                Saw("short big blind");
            }

            var state = Round.Start(setup).State;
            var transcript = new PokerRoundTranscript(setup);
            var steps = 0;

            // The street a raise below the stake — only an all-in — was made on: a seat that acted before it may raise again.
            Street? shortAllInOn = null;
            while (!state.IsFinished)
            {
                Assert.True(++steps <= 2_000, $"{context}: the round does not end");
                Holds(state, context);
                if (state.Phase == RoundPhase.RunOut)
                {
                    Saw("run out");
                    Assert.Equal(MoveRefusal.NoBetting, Round.Apply(state, state.Seats.First(s => !s.Folded).Seat, Move.Check).Refusal);
                    var turned = Round.RunOut(state);
                    switch (Assert.Single(turned.Events))
                    {
                        case StreetDealt dealt:
                            Assert.Equal((state.Street + 1, (LastMove?)null, (int?)null), (dealt.Street, dealt.Closing, dealt.TurnSeat));
                            Assert.Equal(turned.State.Board, dealt.Board);
                            Assert.Equal(Round.Pots(turned.State), dealt.Pots);
                            break;
                        case RoundFinished finished:
                            Assert.Equal((Street.River, (LastMove?)null), (state.Street, finished.Outcome.LastMove));
                            break;
                        case var other:
                            throw new Xunit.Sdk.XunitException($"{context}: a run-out told {other}");
                    }

                    state = turned.State;
                    transcript = transcript.With(RecordedStep.RunningOut);
                    continue;
                }

                var turn = state.TurnSeat!.Value;
                var acting = state.SeatOf(turn);
                Assert.True(acting.CanBet && (acting.StreetBet < state.MaxBet || !acting.HasActed), $"{context}: the turn is with seat {turn}, which has nothing to do");

                // Anybody else is refused, a bad move is refused, and a refusal changes nothing.
                var other2 = seats[random.Next(players)];
                if (other2 != turn)
                {
                    var refused = Round.Apply(state, other2, Move.Fold);
                    Assert.True(refused.Refusal is MoveRefusal.NotYourTurn or MoveRefusal.Folded && ReferenceEquals(refused.State, state) && refused.Events.IsEmpty, context);
                }

                var range = Round.RaiseRange(state, turn);
                var bad = Round.Apply(state, turn, Move.Raise(range is { } r ? r.Most + 1 + random.Next(3) : 1 + random.Next(1_000)));
                Assert.True(bad.Refusal is MoveRefusal.RaiseOutOfRange or MoveRefusal.CannotRaise && ReferenceEquals(bad.State, state), context);
                // R10, as the client (AlonePokerFullScreenGameView.ts:915-925): "Tố" for the seat in turn exactly when it has
                // more than the call and another seat still in has more than its own — whatever was raised before, by how much.
                var afterCall = acting.Remaining - (state.MaxBet - acting.StreetBet);
                var answerable = state.Seats.Where(s => s.Seat != turn && !s.Folded).Max(s => s.Remaining - (state.MaxBet - s.StreetBet));
                Assert.True((afterCall > 0 && answerable > 0) == range is not null, $"{context}: seat {turn} after a call {afterCall}, the others {answerable}, range {range}");

                var (move, byMachine) = RandomRounds.Choose(state, turn, range, random);
                var result = Round.Apply(state, turn, move, byMachine);
                Assert.True(result.Accepted, $"{context}: seat {turn} {move} refused with {result.Refusal}");
                Saw(move.Kind.ToString());
                if (byMachine)
                {
                    Saw("machine");
                }

                if (move.Kind == MoveKind.Raise && acting.HasActed && shortAllInOn == state.Street)
                {
                    Saw("raise after a short all-in");
                }

                if (move.Kind == MoveKind.Raise && move.Extra < setup.Stake)
                {
                    Saw("raise below the stake");
                    shortAllInOn = state.Street;
                }

                var after = result.State;
                var made = Assert.Single(result.Events) switch
                {
                    SeatActed acted => acted.Move,
                    StreetDealt dealt => dealt.Closing!.Value,
                    RoundFinished finished => finished.Outcome.LastMove!.Value,
                    var told => throw new Xunit.Sdk.XunitException($"{context}: a move told {told}"),
                };
                var committedBefore = acting.Committed;
                Assert.Equal((turn, byMachine), (made.Seat, made.ByMachine));
                Assert.Equal(after.SeatOf(turn).Remaining, made.Remaining);
                Assert.Equal(made.StreetBet - acting.StreetBet, after.SeatOf(turn).Committed - committedBefore);
                switch (result.Events[0])
                {
                    case SeatActed told:
                        Assert.Equal((after.TurnSeat, after.MaxBet, after.SeatOf(turn).StreetBet, after.SeatOf(turn).Action), (told.NextSeat, told.MaxBet, made.StreetBet, made.Action));
                        break;
                    case StreetDealt dealt:
                        Saw(dealt.Street.ToString());
                        Assert.Equal((after.Street, after.TurnSeat), (dealt.Street, dealt.TurnSeat));
                        Assert.Equal(after.Board, dealt.Board);
                        Assert.Equal(Round.Pots(after), dealt.Pots);
                        Assert.Equal(after.Seats.Sum(s => s.Committed), dealt.Pots.Sum());
                        break;
                }

                state = after;
                transcript = transcript.With(RecordedStep.Of(turn, move, byMachine));
            }

            Settled(state, context, Saw);

            // The record plays the same round again, and reads back from its bytes.
            if (round % 10 == 0)
            {
                var bytes = transcript.Encode();
                var read = PokerRoundTranscript.Decode(bytes);
                Assert.Equal(bytes, read.Encode());
                var replayed = read.Replay().Outcome!;
                Assert.Equal(state.Outcome!.Seats, replayed.Seats);
                Assert.Equal(state.Outcome.Pots.SelectMany(p => p.Shares), replayed.Pots.SelectMany(p => p.Shares));
            }
        }

        // The generator reached every case it is meant to.
        foreach (var what in new[]
        {
            "Check", "Call", "Raise", "Fold", "machine", "showdown", "alone", "side pot", "split pot", "odd chip", "all in", "run out",
            "short big blind", "raise below the stake", "raise after a short all-in", "Flop", "Turn", "River", "uncalled bet",
        })
        {
            Assert.True(seen.GetValueOrDefault(what) > 0, $"no round had a {what}");
        }
    }

    // While the round is played.
    private static void Holds(PokerRoundState state, string context)
    {
        Assert.All(state.Seats, s => Assert.True(s.StreetBet >= 0 && s.StreetBet <= s.Committed && s.Committed <= s.Chips, $"{context}: seat {s.Seat} {s.StreetBet}/{s.Committed}/{s.Chips}"));
        var highest = state.Seats.Max(s => s.StreetBet);
        Assert.Equal(state.Street == Street.Preflop ? Math.Max(highest, state.Setup.BigBlind) : highest, state.MaxBet);
        Assert.True(state.Seats.Count(s => !s.Folded) >= 2, $"{context}: a round goes on with one seat in");
        Assert.Equal(state.Setup.Deal.Board[..Round.Revealed(state.Street)], state.Board);
        if (state.Phase == RoundPhase.RunOut)
        {
            Assert.True(state.TurnSeat is null && state.Seats.Count(s => s.CanBet) < 2, context);
        }
    }

    private static void Settled(PokerRoundState state, string context, Action<string> saw)
    {
        var outcome = state.Outcome!;
        var setup = state.Setup;
        var totalChips = setup.Chips.Values.Sum();

        Assert.Equal(state.Seats.Sum(s => s.Committed), outcome.Pots.Sum(p => p.Amount));
        Assert.True(outcome.Seats.Sum(s => s.Net) + outcome.Rake == 0, $"{context}: Σ net + rake ≠ 0");
        Assert.Equal(totalChips, outcome.Seats.Sum(s => s.ChipsAfter) + outcome.Rake);
        Assert.True(outcome.Rake <= (long)((Int128)outcome.Collected * setup.RakeBasisPoints / RoundSetup.BasisPointsWhole), context);

        // The rake's base is within what the OTHER seats brought: the frame refuses an end that says more (seam 2, RoundEnd).
        Assert.True(outcome.Collected >= 0 && outcome.Collected <= totalChips - setup.Chips.Values.Min(), $"{context}: the rake's base {outcome.Collected}");
        foreach (var result in outcome.Seats)
        {
            Assert.True(result.Net >= -result.Committed && result.ChipsAfter >= 0, $"{context}: seat {result.Seat} net {result.Net}");
            Assert.Equal(setup.Chips[result.Seat] + result.Net, result.ChipsAfter);
            Assert.Equal(outcome.Pots.SelectMany(p => p.Shares).Where(s => s.Seat == result.Seat).Sum(s => s.Rake), result.RakePaid);
        }

        var stillIn = state.Seats.Where(s => !s.Folded).ToArray();
        var folded = state.Seats.Where(s => s.Folded).Select(s => s.Seat).ToHashSet();
        var showdown = stillIn.Length >= 2;
        var values = stillIn.ToDictionary(s => s.Seat, s => showdown ? HandEvaluator.Evaluate([s.Hole.First, s.Hole.Second, .. outcome.Board]) : default);
        foreach (var pot in outcome.Pots)
        {
            Assert.Equal(pot.Amount, pot.Shares.Sum(s => s.Share));
            Assert.All(pot.Contenders, seat => Assert.DoesNotContain(seat, folded));
            Assert.All(pot.Winners, seat => Assert.Contains(seat, pot.Contenders));
            var positions = pot.Winners.Select(seat => AfterButton(state, seat)).ToArray();
            Assert.Equal(positions.Order(), positions);
            Assert.True(pot.Shares.Max(s => s.Share) - pot.Shares.Min(s => s.Share) <= 1, context);
            Assert.Equal(pot.Shares.Select(s => s.Share).OrderDescending(), pot.Shares.Select(s => s.Share));
            foreach (var share in pot.Shares)
            {
                Assert.True(share.Take >= 0, $"{context}: seat {share.Seat} takes {share.Take}");
                Assert.Equal((long)((Int128)share.Take * setup.RakeBasisPoints / RoundSetup.BasisPointsWhole), share.Rake);
            }

            if (showdown)
            {
                var best = pot.Contenders.Max(seat => values[seat]);
                Assert.All(pot.Winners, seat => Assert.Equal(best, values[seat]));
                Assert.All(pot.Contenders.Except(pot.Winners), seat => Assert.True(values[seat] < best, context));
            }

            if (pot.Shares.Length > 1)
            {
                saw("split pot");
                if (pot.Shares[0].Share != pot.Shares[^1].Share)
                {
                    saw("odd chip");
                }
            }

            if (pot.Contenders.Length == 1 && pot.Shares.Single().Take < pot.Amount - pot.Shares.Single().Take && pot.Index > 0)
            {
                saw("uncalled bet");
            }
        }

        // Folded hands are never shown; the hands of the seats still in are, when two or more are, with the whole board.
        if (showdown)
        {
            saw("showdown");
            Assert.Equal(setup.Deal.Board, outcome.Board);
            Assert.Equal(stillIn.Select(s => s.Seat), outcome.Shown.Select(s => s.Seat));
            foreach (var shown in outcome.Shown)
            {
                Assert.Equal(values[shown.Seat], shown.Value);
                Assert.Equal(shown.Value, HandEvaluator.Evaluate([.. shown.BestFive]));
                Assert.All(shown.BestFive, card => Assert.True(shown.Hole.Contains(card) || outcome.Board.Contains(card), context));
            }
        }
        else
        {
            saw("alone");
            Assert.Empty(outcome.Shown);
            Assert.Equal(state.Board, outcome.Board);
            Assert.All(outcome.Pots, p => Assert.Equal(stillIn[0].Seat, p.Winners.Single()));
        }

        if (outcome.Pots.Length > 1)
        {
            saw("side pot");
        }

        if (state.Seats.Any(s => s.IsAllIn))
        {
            saw("all in");
        }
    }

    private static int AfterButton(PokerRoundState state, int seat)
    {
        var seats = state.Seats.Select(s => s.Seat).ToList();
        return (seats.IndexOf(seat) - seats.IndexOf(state.Setup.Button) - 1 + seats.Count) % seats.Count;
    }
}
