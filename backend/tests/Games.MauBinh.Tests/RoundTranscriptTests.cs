using Games.MauBinh.FlatScoops;
using static Games.MauBinh.Tests.TestCards;

namespace Games.MauBinh.Tests;

public sealed class RoundTranscriptTests
{
    private const string Dragon = "As 2c 3d 4h 5s | 6s 7c 8d 9h Ts | Jc Qd Kh";

    // Seat 0 declares a dragon, seat 2 is laid out by the server.
    private static (RoundTranscript Record, byte[] Bytes) Played()
    {
        var first = Hand(Dragon);
        var used = first.Cards.ToHashSet();
        var rest = Enumerable.Range(0, 52).Select(c => new Card(c)).Where(c => !used.Contains(c)).Take(13).ToArray();
        var round = Round.Start(new Deal([new SeatHand(0, first.Cards), new SeatHand(2, [.. rest])]), FlatScoopsRules.Rules);
        round = round.Declare(0, [.. first.Codes]).Next;
        var record = RoundTranscript.Of(round, round.Close(100));
        return (record, record.Encode());
    }

    [Fact]
    public void A_record_is_the_deal_and_what_each_seat_played_and_reads_back_to_the_same_bytes()
    {
        var (record, bytes) = Played();
        Assert.Equal(1 + (2 * 14) + (2 * 14), bytes.Length);
        Assert.Equal(2, bytes[0]);
        Assert.Equal(0, bytes[1]);
        Assert.Equal((byte)NaturalKind.Dragon, bytes[1 + 28 + 13]); // seat 0 played: no server layout, the dragon's code
        Assert.Equal(0x80, bytes[^1]); // seat 2: laid out by the server, no Mậu Binh

        var read = RoundTranscript.Decode(bytes, FlatScoopsRules.Rules);
        Assert.NotNull(read);
        Assert.Equal(bytes, read.Encode());
        Assert.Equal([2], read.Arranged);
        Assert.Equal(record.Replay(100, 200).Seats.Select(s => s.Net), read.Replay(100, 200).Seats.Select(s => s.Net));
    }

    [Fact]
    public void Bytes_that_are_not_one_spelling_of_format_1_are_no_record()
    {
        var (_, bytes) = Played();
        byte[] Changed(int at, byte value)
        {
            var copy = bytes.ToArray();
            copy[at] = value;
            return copy;
        }

        Assert.Null(RoundTranscript.Decode([], FlatScoopsRules.Rules));
        Assert.Null(RoundTranscript.Decode(bytes.AsSpan(0, bytes.Length - 1), FlatScoopsRules.Rules));  // a byte short
        Assert.Null(RoundTranscript.Decode([.. bytes, 0], FlatScoopsRules.Rules));               // a byte over
        Assert.Null(RoundTranscript.Decode(Changed(0, 5), FlatScoopsRules.Rules));               // five seats
        Assert.Null(RoundTranscript.Decode(Changed(15, 0), FlatScoopsRules.Rules));              // the second seat before the first
        Assert.Null(RoundTranscript.Decode(Changed(2, 52), FlatScoopsRules.Rules));              // no card
        Assert.Null(RoundTranscript.Decode(Changed(29, bytes[30]), FlatScoopsRules.Rules));      // a card played twice
        Assert.Null(RoundTranscript.Decode(Changed(1 + 28 + 13, (byte)NaturalKind.SixPairs), FlatScoopsRules.Rules));  // a code the rows are not
        Assert.Null(RoundTranscript.Decode(Changed(1 + 28 + 13, 0x80 | (byte)NaturalKind.Dragon), FlatScoopsRules.Rules)); // laid out AND declared
        Assert.Null(RoundTranscript.Decode(Swapped(bytes), FlatScoopsRules.Rules));             // rows the server would not lay out, flagged as its own
    }

    // The server's layout of seat 2 with its first two cards swapped, still flagged as the server's.
    private static byte[] Swapped(byte[] bytes)
    {
        var copy = bytes.ToArray();
        var first = 1 + 28 + 14;
        (copy[first], copy[first + 1]) = (copy[first + 1], copy[first]);
        copy[^1] = 0x80;
        return copy;
    }
}
