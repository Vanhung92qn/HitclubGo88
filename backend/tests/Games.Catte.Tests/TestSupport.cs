using System.Globalization;

namespace Games.Catte.Tests;

/// <summary>A deterministic shuffle source for tests: the same seed deals the same cards, so a failure replays. Never for money.</summary>
internal sealed class SeededShuffleSource(int seed) : IShuffleSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveUpperBound) => _random.Next(exclusiveUpperBound);
}

/// <summary>A shuffle source that answers what the test tells it to, and remembers every bound it was asked for.</summary>
internal sealed class ScriptedShuffleSource(Func<int, int> answer) : IShuffleSource
{
    public List<int> Bounds { get; } = [];

    public int NextBelow(int exclusiveUpperBound)
    {
        Bounds.Add(exclusiveUpperBound);
        return answer(exclusiveUpperBound);
    }
}

/// <summary>Cards written the short way: a face (A, 2…10, J, Q, K) and a suit letter (s ♠, c ♣, d ♦, h ♥) — "As 2s 3s", "10h Kd".</summary>
internal static class TestCards
{
    public static Card C(string text)
    {
        var suit = char.ToLowerInvariant(text[^1]) switch
        {
            's' => Suit.Spades,
            'c' => Suit.Clubs,
            'd' => Suit.Diamonds,
            'h' => Suit.Hearts,
            _ => throw new ArgumentException($"No suit in \"{text}\".", nameof(text)),
        };
        var face = text[..^1].ToUpperInvariant() switch
        {
            "A" => Card.AceFace,
            "J" => 11,
            "Q" => 12,
            "K" => Card.KingFace,
            var number => int.Parse(number, CultureInfo.InvariantCulture),
        };
        return Card.Of(face, suit);
    }

    public static CardSet S(string text) => CardSet.Of([.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(C)]);

    /// <summary>A deal of chosen hands, six cards a seat.</summary>
    public static Deal DealOf(int firstSeat, IReadOnlyDictionary<int, string> hands) =>
        new(hands.Select(hand => new SeatHand(hand.Key, S(hand.Value))), firstSeat);

    /// <summary>The state a deal starts, when it is no instant win.</summary>
    public static RoundState Started(Deal deal)
    {
        var start = Round.Start(deal);
        Assert.False(start.State.IsFinished, "The deal is an instant win.");
        return start.State;
    }

    /// <summary>Applies a move that must be taken, and gives the state after it.</summary>
    public static RoundState Do(this RoundState state, int seat, Move move)
    {
        var result = Round.Apply(state, seat, move);
        Assert.True(result.Accepted, $"Seat {seat} {move}: refused, {result.Refusal}.");
        return result.State;
    }

    public static RoundState Up(this RoundState state, int seat, string card) => state.Do(seat, Move.Up(C(card)));

    public static RoundState Down(this RoundState state, int seat, string card) => state.Do(seat, Move.Down(C(card)));
}

/// <summary>Rounds played by random moves the rules take, and now and then the machine's: rounds a sensible player would not play.</summary>
internal static class RandomRounds
{
    public static Move Choose(RoundState state, Random random, out bool byMachine)
    {
        byMachine = random.Next(8) == 0;
        if (byMachine)
        {
            return Round.TimeoutMove(state);
        }

        var memory = SuperExpertBrain.MemoryOf(state, state.TurnSeat!.Value);
        var moves = memory.LegalMoves();
        return moves[random.Next(moves.Length)];
    }

    /// <summary>A deal of <paramref name="players"/> seats, shuffled from <paramref name="seed"/>; seats spread over 0 to 5.</summary>
    public static Deal Dealt(int players, int seed)
    {
        var random = new Random(seed);
        var seats = Enumerable.Range(0, Deal.MaximumPlayers).OrderBy(_ => random.Next()).Take(players).ToArray();
        return Deal.Shuffle(seats, firstSeat: null, new SeededShuffleSource(seed));
    }
}
