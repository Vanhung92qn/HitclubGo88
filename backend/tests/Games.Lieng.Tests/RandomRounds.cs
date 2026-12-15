using System.Collections.Immutable;
using Games.Lieng.OneBettingRound;

namespace Games.Lieng.Tests;

/// <summary>Rounds made at random from a seeded <see cref="Random"/>: the same seed plays the same rounds, so a failure replays.</summary>
internal static class RandomRounds
{
    /// <summary>
    /// A round to deal: seats drawn from 0 to 127, a stake of 1, 100, 1,000 or 50,000, chips from one ante (one seat in four)
    /// to two hundred, a rake of 0 (one round in four) to 5 %, the first seat after a drawn previous winner or drawn itself;
    /// under Sunwin's rules unless <paramref name="rules"/> are given (the draws are the same whatever the rules).
    /// </summary>
    public static RoundSetup Setup(Random random, int players, LiengRuleSet? rules = null)
    {
        var seats = Enumerable.Range(0, LiengRoundTranscript.MaximumSeat + 1).OrderBy(_ => random.Next()).Take(players).ToArray();
        var deal = Deal.Shuffle(seats, new SeededShuffleSource(random.Next()));
        var stake = new[] { 1L, 100L, 1_000L, 50_000L }[random.Next(4)];
        var chips = deal.Seats.ToImmutableDictionary(seat => seat, _ => random.Next(4) == 0 ? stake : stake * random.Next(1, 201) + random.Next((int)Math.Min(stake, 1_000)));
        var winner = random.Next(3) == 0 ? (int?)null : seats[random.Next(players)];
        var first = Deal.ChooseFirstSeat(deal, winner, new SeededShuffleSource(random.Next()));
        return new RoundSetup(rules ?? OneBettingRoundRules.Rules, deal, chips, stake, random.Next(4) == 0 ? 0 : random.Next(1, 501), first);
    }

    /// <summary>A move the rules take for the seat to act: the machine's, a raise (the most one time in three), a fold, a check, a call.</summary>
    public static (Move Move, bool ByMachine) Choose(LiengRoundState state, int seat, RaiseRange? range, Random random)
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

    /// <summary>A whole round played with <see cref="Choose"/> and, now and then, a seat showing one or two of its cards.</summary>
    public static LiengRoundTranscript Play(Random random, RoundSetup setup)
    {
        var state = Round.Start(setup).State;
        var transcript = new LiengRoundTranscript(setup);
        var seats = setup.Deal.Seats.ToArray();
        while (!state.IsFinished)
        {
            if (random.Next(6) == 0)
            {
                var showing = seats[random.Next(seats.Length)];
                var shown = Round.Show(state, showing, [.. state.SeatOf(showing).Hand.Cards.OrderBy(_ => random.Next()).Take(random.Next(1, 3)).Select(c => c.Code)]);
                if (shown.Accepted)
                {
                    state = shown.State;
                    transcript = transcript.With(RecordedStep.Showing(showing, ((CardsShown)shown.Events[0]).Cards));
                }

                continue;
            }

            if (state.Phase == RoundPhase.Squeeze)
            {
                state = Round.OpenBetting(state).State;
                transcript = transcript.With(RecordedStep.Opening);
                continue;
            }

            var turn = state.TurnSeat!.Value;
            var (move, byMachine) = Choose(state, turn, Round.RaiseRange(state, turn), random);
            var result = Round.Apply(state, turn, move, byMachine);
            if (!result.Accepted)
            {
                throw new InvalidOperationException($"Seat {turn} {move} refused with {result.Refusal}.");
            }

            state = result.State;
            transcript = transcript.With(RecordedStep.Of(turn, move, byMachine));
        }

        return transcript;
    }
}
