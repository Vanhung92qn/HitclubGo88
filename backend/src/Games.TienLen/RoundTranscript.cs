using System.Collections.Immutable;

namespace Games.TienLen;

/// <summary>One move of a round as it was made: who, what, and whether the server made it for a seat whose time had run out.</summary>
/// <param name="ByMachine">The move is <see cref="Round.TimeoutMove"/>, made by the server in the seat's place.</param>
public readonly record struct RecordedMove(int Seat, Move Move, bool ByMachine);

/// <summary>
/// A round as it is kept once it is over: the deal, every move in order, and which of them the machine made. Enough to
/// play the round again under the rules (<see cref="Replay"/>) and to compute again what it paid — which is what the
/// record of a round is for: a settlement that balances and pays the wrong seat is found by playing its record again.
/// <para>
/// It holds every hand of the deal, as a <see cref="RoundState"/> does: while its round is played it stays where the
/// state stays, and it is written (<see cref="Encode"/>) only when the round is over and everything in it is public.
/// </para>
/// <para>
/// Which instant wins were in force is NOT in it: that is the round's own parameter (a table's opening round has
/// another list), kept beside the record by whoever stores it.
/// </para>
/// </summary>
public sealed class RoundTranscript
{
    /// <summary>
    /// The version of <see cref="Encode"/>'s bytes, stored beside them. The bytes of format 1:
    /// <code>
    /// 1 byte   n, the seats dealt in: 2 to 4
    /// n times  1 byte the seat (0 to 127, ascending), then its 13 cards: 1 byte each, the card's code, weakest card first
    /// 1 byte   the seat that plays first
    /// 2 bytes  m, the number of moves, low byte first
    /// m times  1 byte: bit 7 set when the machine made the move, bits 0 to 6 the seat
    ///          1 byte k: 0 for a pass, 1 to 13 for a play of k cards
    ///          k bytes: the cards played, weakest card first
    /// </code>
    /// A round has ONE spelling: a reading takes nothing else (seats and cards out of order, a card twice, bytes left
    /// over). A change of these bytes is a new format number, never a new meaning of this one.
    /// </summary>
    public const short Format = 1;

    /// <summary>The highest seat number format 1 has room for.</summary>
    public const int MaximumSeat = 0x7F;

    private const int MachineBit = 0x80;
    private const int MoveCountBytes = 2;
    private const int MoveHeadBytes = 2;
    private const int BitsPerByte = 8;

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
    private RoundTranscript(RoundTranscript before, RecordedMove added)
    {
        Deal = before.Deal;
        Moves = before.Moves.Add(added);
    }

    public Deal Deal { get; }

    /// <summary>Every move made so far, in order.</summary>
    public ImmutableArray<RecordedMove> Moves { get; }

    /// <summary>The transcript with one move more. This one is not changed.</summary>
    public RoundTranscript With(int seat, Move move, bool byMachine)
    {
        var added = new RecordedMove(seat, move, byMachine);
        RequireWritable(Deal, added);
        if (Moves.Length == ushort.MaxValue)
        {
            throw new InvalidOperationException($"A transcript holds {ushort.MaxValue} moves at the most.");
        }

        return new RoundTranscript(this, added);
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
            bytes[at++] = (byte)move.Move.Cards.Count;
            at = Write(move.Move.Cards, bytes, at);
        }

        return bytes;
    }

    /// <summary>
    /// Reads bytes written by <see cref="Encode"/>. Anything that is not exactly a transcript of <paramref name="format"/>
    /// — another format, bytes cut short or left over, a card that is no card, a hand that is no hand, anything out of
    /// order — is a <see cref="FormatException"/> and nothing else. It does NOT judge the moves: <see cref="Replay"/> does.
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
            throw new FormatException("The seat that plays first is not a seat of the transcript.");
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

            var cards = Next(bytes, ref at);
            if (cards > Deal.HandSize)
            {
                throw new FormatException($"A play of {cards} cards.");
            }

            moves.Add(new RecordedMove(seat, cards == 0 ? Move.Pass : Move.Play(ReadCards(bytes, ref at, cards)), (head & MachineBit) != 0));
        }

        if (at != bytes.Length)
        {
            throw new FormatException($"{bytes.Length - at} byte(s) after the last move of a transcript.");
        }

        return new RoundTranscript(new Deal(hands, first), moves.MoveToImmutable());
    }

    /// <summary>
    /// Plays the transcript again under the rules: the deal under <paramref name="rules"/> — its instant wins in force,
    /// its prices on the chops and the outcome — then every move by the seat that made it. Gives the round as it stands after the last move — over, for the transcript of a
    /// round that was settled.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The transcript is not a round under the rules: a move the rules refuse (the message names its place in the
    /// transcript, its seat and the refusal), or a move marked as the machine's that is not the move the machine makes.
    /// </exception>
    public RoundState Replay(TienLenRules rules)
    {
        var state = Round.Start(Deal, rules).State;
        for (var i = 0; i < Moves.Length; i++)
        {
            var (seat, move, byMachine) = Moves[i];
            if (byMachine && !state.IsFinished && state.TurnSeat == seat && move != Round.TimeoutMove(state))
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
