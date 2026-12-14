using System.Collections.Immutable;

namespace Games.MauBinh;

/// <summary>
/// A round as it is kept once it is over: the deal, and what every seat played — its rows, the Mậu Binh it declared, and
/// whether the server laid it out. Enough to settle the round again (<see cref="Replay"/>) and find a settlement that
/// balances and pays the wrong seat. The bytes do not name the version: whoever reads them knows the game they belong to and
/// reads them under its rules (<see cref="Decode"/>), which judge the server's layouts and settle the round again. Mậu Binh has no moves that matter to the result but the last layout of each seat
/// (<c>606</c> is arranging, not playing), so the record keeps those and nothing in between.
/// <para>It holds every hand of the deal: it is written (<see cref="Encode"/>) only when the round is over and every card
/// in it is public (the result shows them).</para>
/// </summary>
public sealed class RoundTranscript
{
    /// <summary>
    /// The version of <see cref="Encode"/>'s bytes, stored beside them. The bytes of format 1:
    /// <code>
    /// 1 byte   n, the seats dealt in: 2 to 4
    /// n times  1 byte the seat (0 to 127, ascending), then its 13 cards as dealt: 1 byte each, the card's code
    /// n times  in the same order: its 13 cards as played, wire order; then 1 byte —
    ///          bit 7 set when the server laid the seat out, bits 0 to 6 the code of the Mậu Binh accepted (0: none)
    /// </code>
    /// A round has ONE spelling: a reading takes nothing else (seats out of order, a card twice, rows that are not the
    /// hand dealt, a code that is not what the rows are, bytes left over). A change of these bytes is a new format
    /// number, never a new meaning of this one.
    /// </summary>
    public const short Format = 1;

    /// <summary>The highest seat number format 1 has room for.</summary>
    public const int MaximumSeat = 0x7F;

    private const int ArrangedBit = 0x80;
    private const int CodeMask = 0x7F;

    public RoundTranscript(Deal deal, ImmutableArray<SeatPlay> plays, ImmutableArray<int> arranged, IMauBinhRules rules)
    {
        ArgumentNullException.ThrowIfNull(deal);
        ArgumentNullException.ThrowIfNull(rules);
        if (plays.IsDefault || arranged.IsDefault)
        {
            throw new ArgumentException("A transcript has every seat's play and the seats laid out (empty arrays, not none).", nameof(plays));
        }

        if (!plays.Select(p => p.Seat).SequenceEqual(deal.Hands.Select(h => h.Seat)))
        {
            throw new ArgumentException("A transcript has one play for every seat dealt in, by ascending seat.", nameof(plays));
        }

        foreach (var hand in deal.Hands)
        {
            if (hand.Seat > MaximumSeat)
            {
                throw new ArgumentException($"Seat {hand.Seat} does not fit format 1.", nameof(deal));
            }

            var play = plays.Single(p => p.Seat == hand.Seat);
            if (Arrangement.Parse([.. play.Arrangement.Codes], hand.Cards) is null)
            {
                throw new ArgumentException($"Seat {hand.Seat} played other cards than it was dealt.", nameof(plays));
            }

            if (play.Natural is { } natural && Naturals.Of(play.Arrangement) != natural)
            {
                throw new ArgumentException($"Seat {hand.Seat} is not the Mậu Binh it is recorded as.", nameof(plays));
            }

            if (arranged.Contains(hand.Seat) && (play.Natural is not null || !AutoArrange.Best(hand.Cards, rules).Codes.SequenceEqual(play.Arrangement.Codes)))
            {
                throw new ArgumentException($"Seat {hand.Seat} is recorded as laid out by the server, in rows the server would not lay out.", nameof(arranged));
            }
        }

        if (arranged.Any(seat => !deal.Hands.Any(h => h.Seat == seat)) || arranged.Distinct().Count() != arranged.Length)
        {
            throw new ArgumentException("The seats laid out are seats of the deal, each once.", nameof(arranged));
        }

        Deal = deal;
        Plays = plays;
        Arranged = arranged;
        Rules = rules;
    }

    public Deal Deal { get; }

    /// <summary>The version's rules the round is read, and settled again, under.</summary>
    public IMauBinhRules Rules { get; }

    /// <summary>By ascending seat.</summary>
    public ImmutableArray<SeatPlay> Plays { get; }

    public ImmutableArray<int> Arranged { get; }

    public static RoundTranscript Of(Round round, RoundClosed closed)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(closed);
        return new RoundTranscript(round.Deal, closed.Plays, closed.Arranged, round.Rules);
    }

    /// <summary>The round settled again from its record, under the rules it is read under.</summary>
    public Settlement Replay(long stake, int rakeBasisPoints) => Settlement.Settle(Plays, Rules, stake, rakeBasisPoints);

    public byte[] Encode()
    {
        var bytes = new List<byte> { (byte)Deal.Hands.Length };
        foreach (var hand in Deal.Hands)
        {
            bytes.Add((byte)hand.Seat);
            bytes.AddRange(hand.Cards.Select(c => (byte)c.Code));
        }

        foreach (var play in Plays)
        {
            bytes.AddRange(play.Arrangement.Codes.Select(c => (byte)c));
            bytes.Add((byte)((Arranged.Contains(play.Seat) ? ArrangedBit : 0) | (play.Natural is { } natural ? (int)natural : 0)));
        }

        return [.. bytes];
    }

    /// <summary>A record read back under a version's rules; null for bytes that are not one spelling of format 1 under them.</summary>
    public static RoundTranscript? Decode(ReadOnlySpan<byte> bytes, IMauBinhRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        try
        {
            if (bytes.Length < 1)
            {
                return null;
            }

            var n = bytes[0];
            if (n is < Settlement.MinimumPlayers or > Settlement.MaximumPlayers || bytes.Length != 1 + (n * (1 + Deal.HandSize)) + (n * (Deal.HandSize + 1)))
            {
                return null;
            }

            var at = 1;
            var hands = new List<SeatHand>(n);
            for (var i = 0; i < n; i++)
            {
                var seat = bytes[at++];
                if (seat > MaximumSeat || (i > 0 && seat <= hands[i - 1].Seat))
                {
                    return null;
                }

                hands.Add(new SeatHand(seat, [.. bytes.Slice(at, Deal.HandSize).ToArray().Select(code => new Card(code))]));
                at += Deal.HandSize;
            }

            var deal = new Deal(hands);
            var plays = ImmutableArray.CreateBuilder<SeatPlay>(n);
            var arranged = ImmutableArray.CreateBuilder<int>();
            foreach (var hand in deal.Hands)
            {
                var rows = Arrangement.Parse([.. bytes.Slice(at, Deal.HandSize).ToArray().Select(b => (int)b)], hand.Cards);
                at += Deal.HandSize;
                var flags = bytes[at++];
                if (rows is null)
                {
                    return null;
                }

                var code = flags & CodeMask;
                NaturalKind? natural = code == 0 ? null : Enum.IsDefined((NaturalKind)code) ? (NaturalKind)code : throw new FormatException();
                plays.Add(new SeatPlay(hand.Seat, rows, natural));
                if ((flags & ArrangedBit) != 0)
                {
                    arranged.Add(hand.Seat);
                }
            }

            return new RoundTranscript(deal, plays.MoveToImmutable(), arranged.ToImmutable(), rules);
        }
        catch (Exception error) when (error is ArgumentException or FormatException)
        {
            return null;
        }
    }
}
