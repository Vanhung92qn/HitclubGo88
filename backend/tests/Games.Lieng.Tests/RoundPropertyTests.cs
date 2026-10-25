using System.Collections.Immutable;

namespace Games.Lieng.Tests;

/// <summary>
/// Whole rounds played at random, a hundred thousand of them, two to nine seats, chips from one ante to two hundred, every
/// kind of move — refused ones too — and cards shown on the way. The client never ends or unblocks a round by itself: a
/// round that gets stuck is a frozen table with chips inside, and a settlement off by one chip is money made or lost
/// with no error anywhere. So every round must end, and every chip must be where the rules say.
/// </summary>
public sealed class RoundPropertyTests
{
    private const int Rounds = 100_000;

    [Fact]
    public void Every_random_round_ends_and_every_chip_is_where_the_rules_say()
    {
        var random = new Random(20261026);
        var seen = new Dictionary<string, int>();
        void Saw(string what) => seen[what] = seen.GetValueOrDefault(what) + 1;

        for (var round = 0; round < Rounds; round++)
        {
            var players = 2 + (round % (Deal.MaximumPlayers - 1));
            var context = $"round {round}, {players} players";
            var seats = Enumerable.Range(0, LiengRoundTranscript.MaximumSeat + 1).OrderBy(_ => random.Next()).Take(players).ToArray();
            var deal = Deal.Shuffle(seats, new SeededShuffleSource(random.Next()));
            var stake = new[] { 1L, 100L, 1_000L, 50_000L }[random.Next(4)];
            var chips = deal.Seats.ToImmutableDictionary(seat => seat, _ => random.Next(4) == 0 ? stake : stake * random.Next(1, 201) + random.Next((int)Math.Min(stake, 1_000)));
            var winner = random.Next(3) == 0 ? (int?)null : seats[random.Next(players)];
            var first = Deal.ChooseFirstSeat(deal, winner, new SeededShuffleSource(random.Next()));
            var setup = new RoundSetup(deal, chips, stake, random.Next(4) == 0 ? 0 : random.Next(1, 501), first);

            var state = Round.Start(setup).State;
            var transcript = new LiengRoundTranscript(setup);
            var steps = 0;
            while (!state.IsFinished)
            {
                Assert.True(++steps <= 2_000, $"{context}: the round does not end");
                Holds(state, context);
                if (random.Next(6) == 0)
                {
                    var showing = seats[random.Next(players)];
                    var hand = state.SeatOf(showing).Hand.Cards;
                    var shown = Round.Show(state, showing, [.. hand.OrderBy(_ => random.Next()).Take(random.Next(1, 3)).Select(c => c.Code)]);
                    if (shown.Accepted)
                    {
                        Saw("show");
                        state = shown.State;
                        transcript = transcript.With(RecordedStep.Showing(showing, Assert.IsType<CardsShown>(Assert.Single(shown.Events)).Cards));
                    }
                    else
                    {
                        Assert.Same(state, shown.State);
                        Assert.Empty(shown.Events);
                    }

                    continue;
                }

                if (state.Phase == RoundPhase.Squeeze)
                {
                    Assert.Equal(MoveRefusal.BettingNotOpen, Round.Apply(state, seats[random.Next(players)], Move.Check).Refusal);
                    var opened = Round.OpenBetting(state);
                    Assert.Equal(opened.State.TurnSeat, Assert.IsType<BettingOpened>(opened.Events[0]).TurnSeat);
                    state = opened.State;
                    transcript = transcript.With(RecordedStep.Opening);
                    continue;
                }

                var turn = state.TurnSeat!.Value;
                Assert.True(state.SeatOf(turn).CanBet, $"{context}: the turn is with a seat that cannot bet");

                // Anybody else is refused, a bad move is refused, and a refusal changes nothing.
                var other = seats[random.Next(players)];
                if (other != turn)
                {
                    var refused = Round.Apply(state, other, Move.Fold);
                    Assert.True(refused.Refusal == MoveRefusal.NotYourTurn && ReferenceEquals(refused.State, state) && refused.Events.IsEmpty, context);
                }

                var range = Round.RaiseRange(state, turn);
                var bad = Round.Apply(state, turn, Move.Raise(range is { } r ? r.Most + 1 + random.Next(3) : 1 + random.Next(1_000)));
                Assert.True(bad.Refusal is MoveRefusal.RaiseOutOfRange or MoveRefusal.CannotRaise && ReferenceEquals(bad.State, state), context);

                var (move, byMachine) = Choose(state, turn, range, random);
                var result = Round.Apply(state, turn, move, byMachine);
                Assert.True(result.Accepted, $"{context}: seat {turn} {move} refused with {result.Refusal}");
                Saw(move.Kind.ToString());
                if (byMachine)
                {
                    Saw("machine");
                }

                if (move.Kind == MoveKind.Raise && move.Extra < stake)
                {
                    Saw("raise below the stake");
                }

                var after = result.State;
                var made = result.Events.Single() switch
                {
                    SeatActed acted => acted.Move,
                    RoundFinished finished => finished.Outcome.LastMove!.Value,
                    var other2 => throw new Xunit.Sdk.XunitException($"{context}: a move told {other2}"),
                };
                Assert.Equal((turn, after.SeatOf(turn).Action, after.SeatOf(turn).Bet, after.SeatOf(turn).Remaining, byMachine), (made.Seat, made.Action, made.Bet, made.Remaining, made.ByMachine));
                if (result.Events.Single() is SeatActed told)
                {
                    Assert.Equal(after.TurnSeat, told.NextSeat);
                    Assert.Equal(after.MaxBet, told.MaxBet);
                }

                state = after;
                transcript = transcript.With(RecordedStep.Of(turn, move, byMachine));
            }

            Settled(state, context, Saw);

            // The record plays the same round again, and reads back from its bytes.
            if (round % 10 == 0)
            {
                var bytes = transcript.Encode();
                var read = LiengRoundTranscript.Decode(bytes);
                Assert.Equal(bytes, read.Encode());
                Assert.Equal(state.Outcome!.Seats, read.Replay().Outcome!.Seats);
                Assert.Equal(state.Outcome.Pots.Select(p => (p.Amount, p.Winner, p.Rake)), read.Replay().Outcome!.Pots.Select(p => (p.Amount, p.Winner, p.Rake)));
            }
        }

        // The generator reached every case it is meant to.
        foreach (var what in new[] { "Check", "Call", "Raise", "Fold", "machine", "show", "showdown", "alone", "side pot", "all in", "raise below the stake", "nobody could bet" })
        {
            Assert.True(seen.GetValueOrDefault(what) > 0, $"no round had a {what}");
        }
    }

    private static (Move Move, bool ByMachine) Choose(LiengRoundState state, int seat, RaiseRange? range, Random random)
    {
        var acting = state.SeatOf(seat);
        return random.Next(10) switch
        {
            0 => (Round.TimeoutMove(state), true),
            1 or 2 when range is { } r => (Move.Raise(random.Next(3) == 0 ? r.Most : r.Least + (long)(random.NextDouble() * (r.Most - r.Least))), false),
            3 => (Move.Fold, false),
            4 or 5 when acting.Bet == state.MaxBet => (Move.Check, false),
            _ => (Move.Call, false),
        };
    }

    // While the round is played.
    private static void Holds(LiengRoundState state, string context)
    {
        Assert.All(state.Seats, s => Assert.True(s.Bet >= state.Setup.Stake && s.Bet <= s.Chips, $"{context}: seat {s.Seat} bet {s.Bet} of {s.Chips}"));
        Assert.Equal(state.Seats.Max(s => s.Bet), state.MaxBet);

        // The table's bet is always a seat's that is still in: so a seat left alone has it, and the round ends (Round.Apply).
        Assert.Contains(state.Seats, s => !s.Folded && s.Bet == state.MaxBet);
        Assert.All(state.Seats, s => Assert.True(s.Shown.Length <= Round.MostShown && s.Shown.All(c => s.Hand.Contains(c)), context));
        Assert.True(state.Seats.Count(s => !s.Folded) >= 2, $"{context}: a round goes on with one seat in");
    }

    private static void Settled(LiengRoundState state, string context, Action<string> saw)
    {
        var outcome = state.Outcome!;
        var setup = state.Setup;
        var totalChips = setup.Chips.Values.Sum();

        Assert.Equal(state.Seats.Sum(s => s.Bet), outcome.Pots.Sum(p => p.Amount));
        Assert.True(outcome.Seats.Sum(s => s.Net) + outcome.Rake == 0, $"{context}: Σ net + rake ≠ 0");
        Assert.Equal(totalChips, outcome.Seats.Sum(s => s.ChipsAfter) + outcome.Rake);
        Assert.True(outcome.Rake <= (long)((Int128)outcome.Collected * setup.RakeBasisPoints / RoundSetup.BasisPointsWhole), context);
        foreach (var result in outcome.Seats)
        {
            Assert.True(result.Net >= -result.Bet && result.ChipsAfter >= 0, $"{context}: seat {result.Seat} net {result.Net}");
            Assert.Equal(setup.Chips[result.Seat] + result.Net, result.ChipsAfter);
            Assert.Equal(outcome.Pots.Where(p => p.Winner == result.Seat).Sum(p => p.Rake), result.RakePaid);
        }

        var stillIn = state.Seats.Where(s => !s.Folded).ToArray();
        foreach (var pot in outcome.Pots)
        {
            Assert.Contains(pot.Winner, pot.Contenders);
            Assert.All(pot.Contenders, seat => Assert.DoesNotContain(seat, state.Seats.Where(s => s.Folded).Select(s => s.Seat)));
            var best = state.SeatOf(pot.Winner).Hand;
            Assert.All(pot.Contenders.Where(seat => seat != pot.Winner), seat => Assert.True(Hand.Compare(best, state.SeatOf(seat).Hand) > 0, context));
            Assert.Equal((long)((Int128)pot.Take * setup.RakeBasisPoints / RoundSetup.BasisPointsWhole), pot.Rake);
        }

        // Folded hands are never shown; the hands of the seats still in are, when two or more are.
        if (stillIn.Length >= 2)
        {
            saw("showdown");
            Assert.Equal(stillIn.Select(s => s.Seat), outcome.Shown.Select(s => s.Seat));
        }
        else
        {
            saw("alone");
            Assert.Empty(outcome.Shown);
            Assert.All(outcome.Pots, p => Assert.Equal(stillIn[0].Seat, p.Winner));
        }

        if (outcome.Pots.Length > 1)
        {
            saw("side pot");
        }

        if (state.Seats.Any(s => s.IsAllIn))
        {
            saw("all in");
        }

        if (outcome.LastMove is null)
        {
            saw("nobody could bet");
        }
    }
}
