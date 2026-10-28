using System.Collections.Immutable;

namespace Games.Poker.Tests;

/// <summary>Rounds made at random from a seeded <see cref="Random"/>: the same seed plays the same rounds, so a failure replays.</summary>
internal static class RandomRounds
{
    /// <summary>
    /// A round to deal: seats drawn from 0 to 127, a stake of 1, 100, 1,000 or 50,000, chips from one chip to three stakes
    /// (one seat in five: short blinds and early all-ins) or up to four hundred stakes, a rake of 0 (one round in four) to
    /// 5 %, the button after a drawn previous one or drawn itself.
    /// </summary>
    public static RoundSetup Setup(Random random, int players)
    {
        var seats = Enumerable.Range(0, PokerRoundTranscript.MaximumSeat + 1).OrderBy(_ => random.Next()).Take(players).ToArray();
        var deal = Deal.Shuffle(seats, new SeededShuffleSource(random.Next()));
        var stake = new[] { 1L, 100L, 1_000L, 50_000L }[random.Next(4)];
        var chips = deal.Seats.ToImmutableDictionary(
            seat => seat,
            _ => random.Next(5) == 0 ? 1 + random.NextInt64(3 * stake) : (stake * random.Next(1, 401)) + random.Next((int)Math.Min(stake, 1_000)));
        var previous = random.Next(3) == 0 ? (int?)null : seats[random.Next(players)];
        var button = Deal.ChooseButton(deal, previous, new SeededShuffleSource(random.Next()));
        return new RoundSetup(deal, chips, stake, random.Next(4) == 0 ? 0 : random.Next(1, 501), button);
    }

    /// <summary>A move the rules take for the seat to act: the machine's, a raise (the most one time in three), a fold, a check, a call.</summary>
    public static (Move Move, bool ByMachine) Choose(PokerRoundState state, int seat, RaiseRange? range, Random random)
    {
        var acting = state.SeatOf(seat);
        return random.Next(12) switch
        {
            0 => (Round.TimeoutMove(state), true),
            1 or 2 when range is { } r => (Move.Raise(random.Next(3) == 0 ? r.Most : r.Least + (long)(random.NextDouble() * (r.Most - r.Least))), false),
            3 => (Move.Fold, false),
            4 or 5 or 6 when acting.StreetBet == state.MaxBet => (Move.Check, false),
            _ => (Move.Call, false),
        };
    }

    /// <summary>A whole round played with <see cref="Choose"/>, the board run out when nobody can bet.</summary>
    public static PokerRoundTranscript Play(Random random, RoundSetup setup)
    {
        var state = Round.Start(setup).State;
        var transcript = new PokerRoundTranscript(setup);
        while (!state.IsFinished)
        {
            if (state.Phase == RoundPhase.RunOut)
            {
                state = Round.RunOut(state).State;
                transcript = transcript.With(RecordedStep.RunningOut);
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
