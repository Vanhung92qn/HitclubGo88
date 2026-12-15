using System.Collections.Immutable;
using Games.XiTo.CappedFourStreets;

namespace Games.XiTo.Tests;

/// <summary>Rounds made at random from a seeded <see cref="Random"/>: the same seed plays the same rounds, so a failure replays.</summary>
internal static class RandomRounds
{
    /// <summary>
    /// A round to deal: seats drawn from 0 to 127, a stake of 1, 100, 1,000 or 50,000, chips from one ante (one seat in four)
    /// to two hundred, a rake of 0 (one round in four) to 5 %. Under <paramref name="rules"/>, Sunwin's when none is given: the
    /// version draws nothing, so a seed deals the same rounds under every version.
    /// </summary>
    public static RoundSetup Setup(Random random, int players, XiToRuleSet? rules = null)
    {
        var seats = Enumerable.Range(0, XiToRoundTranscript.MaximumSeat + 1).OrderBy(_ => random.Next()).Take(players).ToArray();
        var deal = Deal.Shuffle(seats, new SeededShuffleSource(random.Next()));
        var stake = new[] { 1L, 100L, 1_000L, 50_000L }[random.Next(4)];
        var chips = deal.SeatNumbers.ToImmutableDictionary(seat => seat, _ => random.Next(4) == 0 ? stake : (stake * random.Next(1, 201)) + random.Next((int)Math.Min(stake, 1_000)));
        return new RoundSetup(rules ?? CappedFourStreetsRules.Rules, deal, chips, stake, random.Next(4) == 0 ? 0 : random.Next(1, 501));
    }

    /// <summary>
    /// A move for the seat to act: the machine's, a raise (the least, the most under the cap, everything, or one between),
    /// a raise the rules refuse, a fold, a check, a call.
    /// </summary>
    public static (Move Move, bool ByMachine) Choose(XiToRoundState state, int seat, RaiseRange? range, Random random)
    {
        var acting = state.SeatOf(seat);
        return random.Next(14) switch
        {
            0 => (Round.TimeoutMove(state), true),
            1 when range is { } r => (Move.Raise(r.Least), false),
            2 when range is { } r => (Move.Raise(r.Most), false),
            3 when range is { } r => (Move.Raise(r.AllIn), false),
            4 when range is { } r => (Move.Raise(r.Least + (long)(random.NextDouble() * (r.Most - r.Least))), false),
            5 when range is { } r => (Move.Raise(r.Most + 1 == r.AllIn ? r.Least - 1 : r.Most + 1), false),
            6 => (Move.Fold, false),
            7 or 8 or 9 when acting.StreetBet == state.MaxBet => (Move.Check, false),
            _ => (Move.Call, false),
        };
    }

    /// <summary>A choice of a card to turn up: one of the seat's two first cards mostly, else any code at all.</summary>
    public static long RevealCode(XiToRoundState state, int seat, Random random) => random.Next(10) switch
    {
        0 => random.Next(-2, 60),
        1 => Card.Deck[random.Next(Card.DeckSize)].Code,
        _ => state.SeatOf(seat).Cards[random.Next(Deal.DealtFirst)].Code,
    };
}
