using System.Collections.Immutable;

namespace Games.CaoRua;

/// <summary>One card turned over, by its seat, in the order the round saw it.</summary>
public readonly record struct RecordedReveal(int Seat, Card Card);

/// <summary>
/// A round as it is kept once it is over: the deal (every hand and the stock) and every card turned over, in order. Enough to play
/// the round again under the rules (<see cref="Replay"/>) and to compute again what it paid (<see cref="RoundOutcome.Of"/>).
/// <para>
/// It holds every hand, as a <see cref="RoundState"/> does: it is written (<see cref="Encode"/>) only when the round is over — or for
/// the admin's live view of a round, never for a player.
/// </para>
/// </summary>
public sealed class RoundTranscript
{
    /// <summary>
    /// The version of <see cref="Encode"/>'s bytes, stored beside them. The bytes of format 1:
    /// <code>
    /// 1 byte   n, the seats dealt in: 2 to 9
    /// n times  1 byte the seat (0 to 127, ascending), 3 bytes its cards' codes in the order dealt
    /// 1 byte   s, the stock's cards: 52 − 3n
    /// s times  1 byte a card's code, in the order a tie draws them
    /// 1 byte   m, the cards turned over: 0 to 3n
    /// m times  1 byte the seat, 1 byte the card's code
    /// </code>
    /// A round has ONE spelling: a reading takes nothing else. A change of these bytes is a new format number.
    /// </summary>
    public const short Format = 1;

    /// <summary>The highest seat number format 1 has room for.</summary>
    public const int MaximumSeat = 0x7F;

    /// <summary>A transcript of the deal alone: nothing turned over yet.</summary>
    public RoundTranscript(Deal deal)
        : this(deal, [])
    {
    }

    /// <param name="reveals">Every card turned over, in order, each by a seat of the deal.</param>
    public RoundTranscript(Deal deal, ImmutableArray<RecordedReveal> reveals)
    {
        ArgumentNullException.ThrowIfNull(deal);
        if (reveals.IsDefault)
        {
            throw new ArgumentException("The reveals of a transcript are an array, an empty one when nothing was turned over.", nameof(reveals));
        }

        if (deal.Hands[^1].Seat > MaximumSeat)
        {
            throw new ArgumentException($"Seat {deal.Hands[^1].Seat} is above {MaximumSeat}: format {Format} has no room for it.", nameof(deal));
        }

        if (reveals.Length > deal.Hands.Length * Deal.HandSize)
        {
            throw new ArgumentException($"{reveals.Length} cards turned over: a round of {deal.Hands.Length} seats has {deal.Hands.Length * Deal.HandSize}.", nameof(reveals));
        }

        foreach (var reveal in reveals)
        {
            if (!deal.Has(reveal.Seat))
            {
                throw new ArgumentException($"Seat {reveal.Seat} is not a seat of the deal.", nameof(reveals));
            }
        }

        Deal = deal;
        Reveals = reveals;
    }

    public Deal Deal { get; }

    /// <summary>Every card turned over so far, in order.</summary>
    public ImmutableArray<RecordedReveal> Reveals { get; }

    /// <summary>The transcript with the cards a reveal turned over. This one is not changed.</summary>
    public RoundTranscript With(int seat, ImmutableArray<Card> turned) =>
        new(Deal, Reveals.AddRange(turned.Select(card => new RecordedReveal(seat, card))));

    /// <summary>The transcript as bytes of <see cref="Format"/>. The same transcript always gives the same bytes.</summary>
    public byte[] Encode()
    {
        var bytes = new byte[1 + (Deal.Hands.Length * (1 + Deal.HandSize)) + 1 + Deal.Stock.Length + 1 + (2 * Reveals.Length)];
        var at = 0;
        bytes[at++] = (byte)Deal.Hands.Length;
        foreach (var (seat, cards) in Deal.Hands)
        {
            bytes[at++] = (byte)seat;
            foreach (var card in cards)
            {
                bytes[at++] = (byte)card.Code;
            }
        }

        bytes[at++] = (byte)Deal.Stock.Length;
        foreach (var card in Deal.Stock)
        {
            bytes[at++] = (byte)card.Code;
        }

        bytes[at++] = (byte)Reveals.Length;
        foreach (var (seat, card) in Reveals)
        {
            bytes[at++] = (byte)seat;
            bytes[at++] = (byte)card.Code;
        }

        return bytes;
    }

    /// <summary>
    /// Reads bytes written by <see cref="Encode"/>. Anything that is not exactly a transcript of <paramref name="format"/> is a
    /// <see cref="FormatException"/> and nothing else. It does NOT judge the reveals: <see cref="Replay"/> does.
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

            var cards = new Card[Deal.HandSize];
            for (var c = 0; c < cards.Length; c++)
            {
                cards[c] = CardAt(bytes, ref at);
            }

            hands[i] = new SeatHand(seat, [.. cards]);
        }

        var stockCount = Next(bytes, ref at);
        if (stockCount != Card.DeckSize - (seats * Deal.HandSize))
        {
            throw new FormatException($"A transcript of {seats} seats with a stock of {stockCount} cards.");
        }

        var stock = new Card[stockCount];
        for (var i = 0; i < stock.Length; i++)
        {
            stock[i] = CardAt(bytes, ref at);
        }

        Deal deal;
        try
        {
            deal = new Deal(hands, stock);
        }
        catch (ArgumentException e)
        {
            throw new FormatException($"The deal of a transcript is no deal: {e.Message}", e);
        }

        var count = Next(bytes, ref at);
        if (count > seats * Deal.HandSize || bytes.Length - at != 2 * count)
        {
            throw new FormatException($"A transcript of {count} cards turned over in {bytes.Length - at} bytes.");
        }

        var reveals = ImmutableArray.CreateBuilder<RecordedReveal>(count);
        for (var i = 0; i < count; i++)
        {
            var seat = Next(bytes, ref at);
            if (!deal.Has(seat))
            {
                throw new FormatException("A card turned over by a seat that is not a seat of the transcript.");
            }

            reveals.Add(new RecordedReveal(seat, CardAt(bytes, ref at)));
        }

        return new RoundTranscript(deal, reveals.MoveToImmutable());
    }

    /// <summary>
    /// Plays the transcript again under the rules: the deal, then every card turned over by the seat that turned it. Gives the
    /// round as it stood at its end.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The transcript is not a round under the rules: a card the rules refuse its seat, or one the seat had turned already (a
    /// reveal records only what it turned).
    /// </exception>
    public RoundState Replay()
    {
        var state = Round.Start(Deal);
        for (var i = 0; i < Reveals.Length; i++)
        {
            var (seat, card) = Reveals[i];
            var result = Round.Reveal(state, seat, [card.Code]);
            if (result.Refusal is { } refusal)
            {
                throw new InvalidOperationException($"Card {i}, {card} by seat {seat}, is refused by the rules: {refusal}.");
            }

            if (result.Turned.IsEmpty)
            {
                throw new InvalidOperationException($"Card {i}, {card} by seat {seat}, was turned over already.");
            }

            state = result.State;
        }

        return state;
    }

    private static Card CardAt(ReadOnlySpan<byte> bytes, ref int at)
    {
        var code = Next(bytes, ref at);
        return code < Card.DeckSize ? new Card(code) : throw new FormatException($"A card of code {code}.");
    }

    private static int Next(ReadOnlySpan<byte> bytes, ref int at) =>
        at < bytes.Length ? bytes[at++] : throw new FormatException("A transcript that is cut short.");
}
