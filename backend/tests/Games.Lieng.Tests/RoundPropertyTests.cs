using System.Collections.Immutable;

namespace Games.Lieng.Tests;

/// <summary>
/// Whole rounds played at random, a hundred thousand of them under each version of the rules, two to nine seats, chips from one ante to two hundred, every
/// kind of move — refused ones too — and cards shown on the way. The client never ends or unblocks a round by itself: a
/// round that gets stuck is a frozen table with chips inside, and a settlement off by one chip is money made or lost
/// with no error anywhere. So every round must end, and every chip must be where the rules say.
/// </summary>
public sealed class RoundPropertyTests
{
    private const int Rounds = 100_000;

    [Theory]
    [InlineData(LiengVariants.OneBettingRoundGameId)]
    [InlineData(LiengVariants.ThreeBettingRoundsGameId)]
    public void Every_random_round_ends_and_every_chip_is_where_the_rules_say(int gameId)
    {
        var rules = LiengVariants.Of(gameId).Rules;
        var random = new Random(20261026);
        var seen = new Dictionary<string, int>();
        void Saw(string what) => seen[what] = seen.GetValueOrDefault(what) + 1;

        for (var round = 0; round < Rounds; round++)
        {
            var players = 2 + (round % (Deal.MaximumPlayers - 1));
            var context = $"round {round}, {players} players";
            var setup = RandomRounds.Setup(random, players, rules);
            var seats = setup.Deal.Seats.ToArray();
            var stake = setup.Stake;

            var state = Round.Start(setup).State;
            var transcript = new LiengRoundTranscript(setup);
            var steps = 0;
            while (!state.IsFinished)
            {
                Assert.True(++steps <= 2_000, $"{context}: the round does not end");
                Holds(state, context);
                Assert.InRange(state.BettingRound, 1, rules.BettingRounds);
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

                var (move, byMachine) = RandomRounds.Choose(state, turn, range, random);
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
                    Assert.Equal(after.BettingRound, told.BettingRound);
                    if (told.BettingRound != state.BettingRound)
                    {
                        // The move ended a betting round and the next one opens in the same event: every seat to act again,
                        // the bets as they stand — every seat that can bet has the table's bet —, opened by the seat that
                        // bet first or the next one after it, around the table, that can bet.
                        Assert.Equal(state.BettingRound + 1, told.BettingRound);
                        Assert.All(after.Seats, s => Assert.False(s.HasActed, context));
                        Assert.All(after.Seats.Where(s => s.CanBet), s => Assert.Equal(after.MaxBet, s.Bet));
                        var order = after.Seats.Select(s => s.Seat).ToArray();
                        var from = Array.IndexOf(order, setup.FirstSeat);
                        var opener = Enumerable.Range(0, order.Length).Select(i => after.Seats[(from + i) % order.Length]).First(s => s.CanBet).Seat;
                        Assert.Equal(opener, told.NextSeat);
                        Saw($"betting round {told.BettingRound}");
                        if (told.NextSeat != setup.FirstSeat)
                        {
                            Saw("opened after the first seat");
                        }

                        if (told.NextSeat == turn)
                        {
                            Saw("the closer opens");
                        }
                    }
                }

                state = after;
                transcript = transcript.With(RecordedStep.Of(turn, move, byMachine));
            }

            Settled(state, context, Saw);

            // A round goes to the hands before its last betting round only when one seat or none can still bet.
            if (state.Seats.Count(s => s.CanBet) >= 2)
            {
                Assert.Equal(rules.BettingRounds, state.BettingRound);
            }
            else if (state.BettingRound < rules.BettingRounds)
            {
                Saw("ended early");
            }

            // The record plays the same round again, and reads back from its bytes.
            if (round % 10 == 0)
            {
                var bytes = transcript.Encode();
                var read = LiengRoundTranscript.Decode(bytes, rules);
                Assert.Equal(bytes, read.Encode());
                Assert.Equal(state.Outcome!.Seats, read.Replay().Outcome!.Seats);
                Assert.Equal(state.Outcome.Pots.Select(p => (p.Amount, p.Winner, p.Rake)), read.Replay().Outcome!.Pots.Select(p => (p.Amount, p.Winner, p.Rake)));
            }
        }

        // The generator reached every case it is meant to; Sunwin's rounds never have a second betting round.
        string[] cases = ["Check", "Call", "Raise", "Fold", "machine", "show", "showdown", "alone", "side pot", "all in", "raise below the stake", "nobody could bet"];
        string[] laterRounds = ["betting round 2", "betting round 3", "opened after the first seat", "the closer opens", "ended early"];
        if (rules.BettingRounds == 1)
        {
            Assert.All(laterRounds, what => Assert.False(seen.ContainsKey(what), what));
        }
        else
        {
            cases = [.. cases, .. laterRounds];
        }

        foreach (var what in cases)
        {
            Assert.True(seen.GetValueOrDefault(what) > 0, $"no round had a {what}");
        }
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

        // The rake's base is within what the OTHER seats brought: the frame refuses an end that says more (seam 2, RoundEnd).
        Assert.True(outcome.Collected >= 0 && outcome.Collected <= totalChips - setup.Chips.Values.Min(), $"{context}: the rake's base {outcome.Collected}");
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
