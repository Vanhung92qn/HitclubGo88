using System.Collections.Immutable;

namespace Games.Catte;

/// <summary>One move of a round as it was made: who, what, and whether the server made it for a seat whose time had run out.</summary>
/// <param name="ByMachine">The move is <see cref="Round.TimeoutMove"/>, made by the server in the seat's place.</param>
public readonly record struct RecordedMove(int Seat, Move Move, bool ByMachine);

/// <summary>
/// A round as it is kept once it is over: the deal (hands, first seat), every move in order, and which of them the machine made.
/// Enough to play the round again under the rules (<see cref="Replay"/>) and to compute again what it paid.
/// <para>
/// It holds every hand, as a <see cref="RoundState"/> does: while its round is played it stays where the state stays, and it is
/// written (<see cref="Encode"/>) only when the round is over — or for the admin's live view of a round, never for a player.
/// </para>
/// </summary>
public sealed class RoundTranscript
{
    /// <summary>
    /// The version of <see cref="Encode"/>'s bytes, stored beside them. The bytes of format 1:
    /// <code>
    /// 1 byte   n, the seats dealt in: 2 to 6
    /// n times  1 byte the seat (0 to 127, ascending), 6 bytes its cards' codes, lowest first
    /// 1 byte   the seat that leads round 1
    /// 1 byte   m, the moves: 0 to 30 (five rounds of six seats at the most)
    /// m times  1 byte: bit 7 set when the machine made the move, bits 0 to 6 the seat
    ///          1 byte: bit 7 set for a card face down, bits 0 to 5 the card's code
    /// </code>
    /// A round has ONE spelling: a reading takes nothing else. A change of these bytes is a new format number.
    /// </summary>
    public const short Format = 1;

    /// <summary>The highest seat number format 1 has room for.</summary>
    public const int MaximumSeat = 0x7F;

    /// <summary>The most moves a round has: five rounds of every seat.</summary>
    public const int MostMoves = Round.ShowRound * Deal.MaximumPlayers;

    private const int HighBit = 0x80;
    private const int CodeBits = 0x3F;

    /// <summary>A transcript of the deal alone: no move yet.</summary>
    public RoundTranscript(Deal deal)
        : this(deal, [])
    {
    }

    /// <param name="moves">The moves in the order they were made, each by a seat of the deal.</param>
    public RoundTranscript(Deal deal, ImmutableArray<RecordedMove> moves)
    {
        ArgumentNullException.ThrowIfNull(deal);
        if (moves.IsDefault)
        {
            throw new ArgumentException("The moves of a transcript are an array, an empty one when no move was made.", nameof(moves));
        }

        if (deal.Hands[^1].Seat > MaximumSeat)
        {
            throw new ArgumentException($"Seat {deal.Hands[^1].Seat} is above {MaximumSeat}: format {Format} has no room for it.", nameof(deal));
        }

        if (moves.Length > MostMoves)
        {
            throw new ArgumentException($"{moves.Length} moves: a round has {MostMoves} at the most.", nameof(moves));
        }

        foreach (var move in moves)
        {
            RequireOfTheDeal(deal, move.Seat);
        }

        Deal = deal;
        Moves = moves;
    }

    public Deal Deal { get; }

    /// <summary>Every move made so far, in order.</summary>
    public ImmutableArray<RecordedMove> Moves { get; }

    /// <summary>The transcript with one move more. This one is not changed.</summary>
    public RoundTranscript With(int seat, Move move, bool byMachine)
    {
        RequireOfTheDeal(Deal, seat);
        return Moves.Length < MostMoves
            ? new RoundTranscript(Deal, Moves.Add(new RecordedMove(seat, move, byMachine)))
            : throw new InvalidOperationException($"A round has {MostMoves} moves at the most.");
    }

    /// <summary>The transcript as bytes of <see cref="Format"/>. The same transcript always gives the same bytes.</summary>
    public byte[] Encode()
    {
        var bytes = new byte[1 + (Deal.Hands.Length * (1 + Deal.HandSize)) + 1 + 1 + (2 * Moves.Length)];
        var at = 0;
        bytes[at++] = (byte)Deal.Hands.Length;
        foreach (var (seat, hand) in Deal.Hands)
        {
            bytes[at++] = (byte)seat;
            foreach (var card in hand)
            {
                bytes[at++] = (byte)card.Code;
            }
        }

        bytes[at++] = (byte)Deal.FirstSeat;
        bytes[at++] = (byte)Moves.Length;
        foreach (var (seat, move, byMachine) in Moves)
        {
            bytes[at++] = (byte)(seat | (byMachine ? HighBit : 0));
            bytes[at++] = (byte)(move.Card.Code | (move.FaceUp ? 0 : HighBit));
        }

        return bytes;
    }

    /// <summary>
    /// Reads bytes written by <see cref="Encode"/>. Anything that is not exactly a transcript of <paramref name="format"/> is a
    /// <see cref="FormatException"/> and nothing else. It does NOT judge the moves: <see cref="Replay"/> does.
    /// </summary>
    public static RoundTranscript Decode(short format, ReadOnlySpan<byte> bytes)
    {
        if (format != Format)
        {
            throw new FormatException($"A transcript of format {format} is not read here: format {Format} is.");
        }

        var at = 0;
        var seats = Next(bytes, ref at);
        if (seats is < Deal.MinimumPlayers or > Deal.MaximumPlayers)
        {
            throw new FormatException($"A transcript of {seats} seats.");
        }

        var hands = new SeatHand[seats];
        for (var i = 0; i < seats; i++)
        {
            var seat = Next(bytes, ref at);
            if (seat > MaximumSeat || (i > 0 && seat <= hands[i - 1].Seat))
            {
                throw new FormatException("The seats of a transcript are 0 to 127, each once, in ascending order.");
            }

            var hand = CardSet.Empty;
            Card? last = null;
            for (var c = 0; c < Deal.HandSize; c++)
            {
                var code = Next(bytes, ref at);
                if (code >= Card.DeckSize || (last is { } before && code <= before.Code))
                {
                    throw new FormatException("A hand of a transcript is six cards' codes, lowest first, each once.");
                }

                last = new Card(code);
                hand = hand.With(last.Value);
            }

            hands[i] = new SeatHand(seat, hand);
        }

        var first = Next(bytes, ref at);
        Deal deal;
        try
        {
            deal = new Deal(hands, first);
        }
        catch (ArgumentException e)
        {
            throw new FormatException($"The deal of a transcript is no deal: {e.Message}", e);
        }

        var count = Next(bytes, ref at);
        if (count > MostMoves || bytes.Length - at != 2 * count)
        {
            throw new FormatException($"A transcript of {count} moves in {bytes.Length - at} bytes.");
        }

        var moves = ImmutableArray.CreateBuilder<RecordedMove>(count);
        for (var i = 0; i < count; i++)
        {
            var head = Next(bytes, ref at);
            var seat = head & MaximumSeat;
            if (!Array.Exists(hands, hand => hand.Seat == seat))
            {
                throw new FormatException("A move of a seat that is not a seat of the transcript.");
            }

            var card = Next(bytes, ref at);
            if ((card & CodeBits) >= Card.DeckSize || (card & ~(HighBit | CodeBits)) != 0)
            {
                throw new FormatException($"A move of card byte {card}.");
            }

            moves.Add(new RecordedMove(seat, new Move(new Card(card & CodeBits), FaceUp: (card & HighBit) == 0), (head & HighBit) != 0));
        }

        return new RoundTranscript(deal, moves.MoveToImmutable());
    }

    /// <summary>
    /// Plays the transcript again under the rules: the deal, then every move by the seat that made it. Gives the round as it
    /// stands after the last move — over, for the transcript of a round that was settled.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The transcript is not a round under the rules: a move the rules refuse (the message names its place, its seat and the
    /// refusal), or a move marked as the machine's that is not the move the machine makes.
    /// </exception>
    public RoundState Replay()
    {
        var state = Round.Start(Deal).State;
        for (var i = 0; i < Moves.Length; i++)
        {
            var (seat, move, byMachine) = Moves[i];
            if (byMachine && (state.IsFinished || state.TurnSeat != seat || move != Round.TimeoutMove(state)))
            {
                throw new InvalidOperationException($"Move {i}, by seat {seat}, is marked as the machine's and is not the move the machine makes there.");
            }

            var result = Round.Apply(state, seat, move);
            if (result.Refusal is { } refusal)
            {
                throw new InvalidOperationException($"Move {i}, by seat {seat}, is refused by the rules: {refusal}.");
            }

            state = result.State;
        }

        return state;
    }

    private static void RequireOfTheDeal(Deal deal, int seat)
    {
        if (!deal.Hands.Any(hand => hand.Seat == seat))
        {
            throw new ArgumentException($"Seat {seat} is not a seat of the deal.", nameof(seat));
        }
    }

    private static int Next(ReadOnlySpan<byte> bytes, ref int at) =>
        at < bytes.Length ? bytes[at++] : throw new FormatException("A transcript that is cut short.");
}
