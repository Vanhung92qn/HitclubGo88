using System.Collections.Immutable;

namespace Games.SamLoc;

/// <summary>One move of a round as it was made: who, what, and whether the server made it for a seat whose time had run out.</summary>
/// <param name="ByMachine">The move is <see cref="Round.TimeoutMove"/>, made by the server in the seat's place.</param>
public readonly record struct RecordedMove(int Seat, Move Move, bool ByMachine);

/// <summary>
/// A round as it is kept once it is over: the deal, every answer to "Báo Sâm?" and every move in order, and which moves
/// the machine made. Enough to play the round again under the rules (<see cref="Replay"/>) and to compute again what it
/// paid. The end of the asking is not a move: the play starts (<see cref="Round.OpenPlay"/>) right before the first play
/// or pass, and who leads follows from the answers and the deal.
/// <para>
/// It holds every hand of the deal, as a <see cref="SamLocRoundState"/> does: while its round is played it stays where the
/// state stays, and it is written (<see cref="Encode"/>) only when the round is over and everything in it is public.
/// </para>
/// </summary>
public sealed class SamLocRoundTranscript
{
    /// <summary>
    /// The version of <see cref="Encode"/>'s bytes, stored beside them. The bytes of format 1:
    /// <code>
    /// 1 byte   n, the seats dealt in: 2 to 5
    /// n times  1 byte the seat (0 to 127, ascending), then its 10 cards: 1 byte each, the card's code, weakest card first
    /// 1 byte   the deal's first seat
    /// 2 bytes  m, the number of moves, low byte first
    /// m times  1 byte: bit 7 set when the machine made the move, bits 0 to 6 the seat
    ///          1 byte k: 0 for a pass, 1 to 10 for a play of k cards, 0x40 "Không Sâm", 0x41 "Báo Sâm"
    ///          k bytes for a play: the cards played, weakest card first
    /// </code>
    /// A round has ONE spelling: a reading takes nothing else (seats and cards out of order, a card twice, bytes left
    /// over). A change of these bytes is a new format number, never a new meaning of this one.
    /// </summary>
    public const short Format = 1;

    /// <summary>The highest seat number format 1 has room for.</summary>
    public const int MaximumSeat = 0x7F;

    private const int MachineBit = 0x80;
    private const byte DeclineByte = 0x40;
    private const byte DeclareByte = 0x41;
    private const int MoveCountBytes = 2;
    private const int MoveHeadBytes = 2;
    private const int BitsPerByte = 8;

    /// <summary>A transcript of the deal alone: no move yet.</summary>
    public SamLocRoundTranscript(Deal deal)
        : this(deal, [])
    {
    }

    /// <param name="moves">The moves in the order they were made, each by a seat of the deal.</param>
    public SamLocRoundTranscript(Deal deal, ImmutableArray<RecordedMove> moves)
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

        if (moves.Length > ushort.MaxValue)
        {
            throw new ArgumentException($"{moves.Length} moves: format {Format} counts {ushort.MaxValue} at the most.", nameof(moves));
        }

        foreach (var move in moves)
        {
            RequireWritable(deal, move);
        }

        Deal = deal;
        Moves = moves;
    }

    // For With: the deal and the moves so far were checked when their transcript was made.
    private SamLocRoundTranscript(SamLocRoundTranscript before, RecordedMove added)
    {
        Deal = before.Deal;
        Moves = before.Moves.Add(added);
    }

    public Deal Deal { get; }

    /// <summary>Every move made so far, in order.</summary>
    public ImmutableArray<RecordedMove> Moves { get; }

    /// <summary>The transcript with one move more. This one is not changed.</summary>
    public SamLocRoundTranscript With(int seat, Move move, bool byMachine)
    {
        var added = new RecordedMove(seat, move, byMachine);
        RequireWritable(Deal, added);
        if (Moves.Length == ushort.MaxValue)
        {
            throw new InvalidOperationException($"A transcript holds {ushort.MaxValue} moves at the most.");
        }

        return new SamLocRoundTranscript(this, added);
    }

    /// <summary>The transcript as bytes of <see cref="Format"/>. The same transcript always gives the same bytes.</summary>
    public byte[] Encode()
    {
        var length = 1 + (Deal.Hands.Length * (1 + Deal.HandSize)) + 1 + MoveCountBytes;
        foreach (var move in Moves)
        {
            length += MoveHeadBytes + move.Move.Cards.Count;
        }

        var bytes = new byte[length];
        var at = 0;
        bytes[at++] = (byte)Deal.Hands.Length;
        foreach (var (seat, hand) in Deal.Hands)
        {
            bytes[at++] = (byte)seat;
            at = Write(hand, bytes, at);
        }

        bytes[at++] = (byte)Deal.FirstSeat;
        bytes[at++] = (byte)Moves.Length;
        bytes[at++] = (byte)(Moves.Length >> BitsPerByte);
        foreach (var move in Moves)
        {
            bytes[at++] = (byte)(move.Seat | (move.ByMachine ? MachineBit : 0));
            bytes[at++] = move.Move.Kind switch
            {
                MoveKind.Decline => DeclineByte,
                MoveKind.Declare => DeclareByte,
                _ => (byte)move.Move.Cards.Count,
            };
            at = Write(move.Move.Cards, bytes, at);
        }

        return bytes;
    }

    /// <summary>
    /// Reads bytes written by <see cref="Encode"/>. Anything that is not exactly a transcript of <paramref name="format"/>
    /// — another format, bytes cut short or left over, a card that is no card, a hand that is no hand, anything out of
    /// order — is a <see cref="FormatException"/> and nothing else. It does NOT judge the moves: <see cref="Replay"/> does.
    /// </summary>
    public static SamLocRoundTranscript Decode(short format, ReadOnlySpan<byte> bytes)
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
        var dealt = CardSet.Empty;
        for (var i = 0; i < seats; i++)
        {
            var seat = Next(bytes, ref at);
            if (seat > MaximumSeat || (i > 0 && seat <= hands[i - 1].Seat))
            {
                throw new FormatException("The seats of a transcript are 0 to 127, each once, in ascending order.");
            }

            var hand = ReadCards(bytes, ref at, Deal.HandSize);
            if (hand.Overlaps(dealt))
            {
                throw new FormatException("A card is in two hands of a transcript.");
            }

            dealt = dealt.Union(hand);
            hands[i] = new SeatHand(seat, hand);
        }

        var first = Next(bytes, ref at);
        if (!Array.Exists(hands, hand => hand.Seat == first))
        {
            throw new FormatException("The deal's first seat is not a seat of the transcript.");
        }

        var count = Next(bytes, ref at) | (Next(bytes, ref at) << BitsPerByte);
        if (count > (bytes.Length - at) / MoveHeadBytes)
        {
            // Before any room is made for them: a move is two bytes at the least, and these bytes do not hold so many.
            throw new FormatException("A transcript that is cut short.");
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

            var kind = Next(bytes, ref at);
            var move = kind switch
            {
                DeclineByte => Move.Decline,
                DeclareByte => Move.Declare,
                0 => Move.Pass,
                <= Deal.HandSize => Move.Play(ReadCards(bytes, ref at, kind)),
                _ => throw new FormatException($"A move of kind {kind}."),
            };
            var byMachine = (head & MachineBit) != 0;
            if (byMachine && move.IsAnswer)
            {
                throw new FormatException("An answer to \"Báo Sâm?\" marked as the machine's: the machine never answers.");
            }

            moves.Add(new RecordedMove(seat, move, byMachine));
        }

        if (at != bytes.Length)
        {
            throw new FormatException($"{bytes.Length - at} byte(s) after the last move of a transcript.");
        }

        return new SamLocRoundTranscript(new Deal(hands, first), moves.MoveToImmutable());
    }

    /// <summary>
    /// Plays the transcript again under <paramref name="rules"/> — the rules of the round it records: the deal, then every
    /// move by the seat that made it — the play opened right before its first play or pass. Gives the round as it stands
    /// after the last move — over, for the transcript of a round that was settled.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The transcript is not a round under the rules: a move the rules refuse (the message names its place in the
    /// transcript, its seat and the refusal), or a move marked as the machine's that is not the move the machine makes.
    /// </exception>
    public SamLocRoundState Replay(SamLocRules rules)
    {
        var state = Round.Start(Deal, rules).State;
        for (var i = 0; i < Moves.Length; i++)
        {
            var (seat, move, byMachine) = Moves[i];
            if (!move.IsAnswer && state.Phase == RoundPhase.Declaring)
            {
                state = Round.OpenPlay(state).State;
            }

            if (byMachine && (move.IsAnswer || state.Phase != RoundPhase.Playing || state.TurnSeat != seat || move != Round.TimeoutMove(state)))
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

    private static void RequireWritable(Deal deal, RecordedMove move)
    {
        if (!deal.Hands.Any(hand => hand.Seat == move.Seat))
        {
            throw new ArgumentException($"Seat {move.Seat} is not a seat of the deal.", nameof(move));
        }

        if (move.Move.Cards.Count > Deal.HandSize)
        {
            throw new ArgumentException($"A play of {move.Move.Cards.Count} cards: a hand holds {Deal.HandSize}.", nameof(move));
        }

        if (move.ByMachine && move.Move.IsAnswer)
        {
            throw new ArgumentException("The machine never answers \"Báo Sâm?\" for a seat.", nameof(move));
        }
    }

    private static int Write(CardSet cards, byte[] bytes, int at)
    {
        foreach (var card in cards)
        {
            bytes[at++] = (byte)card.Code;
        }

        return at;
    }

    private static int Next(ReadOnlySpan<byte> bytes, ref int at) =>
        at < bytes.Length ? bytes[at++] : throw new FormatException("A transcript that is cut short.");

    // So many cards, each a card's code, the weakest first: one spelling for a set of cards.
    private static CardSet ReadCards(ReadOnlySpan<byte> bytes, ref int at, int count)
    {
        var cards = CardSet.Empty;
        Card? last = null;
        for (var i = 0; i < count; i++)
        {
            var code = Next(bytes, ref at);
            if (code >= Card.DeckSize)
            {
                throw new FormatException($"A card of code {code}.");
            }

            var card = new Card(code);
            if (last is { } before && card <= before)
            {
                throw new FormatException("The cards of a hand or of a play are written weakest first, each once.");
            }

            last = card;
            cards = cards.Union(CardSet.Of(card));
        }

        return cards;
    }
}
