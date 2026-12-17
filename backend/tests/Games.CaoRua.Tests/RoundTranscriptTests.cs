using System.Collections.Immutable;
using static Games.CaoRua.Tests.TestCards;

namespace Games.CaoRua.Tests;

/// <summary>A round as it is kept: its bytes read back to the same round, one spelling, and played again under the rules.</summary>
public sealed class RoundTranscriptTests
{
    private static RoundTranscript Played()
    {
        var deal = Deal.Shuffle([1, 3, 8], new SeededShuffleSource(42));
        var transcript = new RoundTranscript(deal);
        var state = Round.Start(deal);
        foreach (var (seat, codes) in new[] { (3, new[] { 0, 1 }), (1, [0, 1, 2]), (3, [1, 2]) })
        {
            var hand = deal.HandOf(seat);
            var result = Round.Reveal(state, seat, [.. codes.Select(at => hand[at].Code)]);
            state = result.State;
            transcript = transcript.With(seat, result.Turned);
        }

        return transcript;
    }

    [Fact]
    public void A_transcript_reads_back_to_the_same_round_and_the_same_bytes()
    {
        var transcript = Played();
        var bytes = transcript.Encode();
        Assert.Equal(1 + (3 * 4) + 1 + 43 + 1 + (2 * 6), bytes.Length);

        var read = RoundTranscript.Decode(RoundTranscript.Format, bytes);
        Assert.Equal(transcript.Deal.Hands.Select(hand => (hand.Seat, string.Join(' ', hand.Cards))), read.Deal.Hands.Select(hand => (hand.Seat, string.Join(' ', hand.Cards))));
        Assert.Equal(transcript.Deal.Stock, read.Deal.Stock);
        Assert.Equal(transcript.Reveals, read.Reveals);
        Assert.Equal(bytes, read.Encode());
    }

    [Fact]
    public void Playing_a_transcript_again_gives_the_round_at_its_end()
    {
        var state = Played().Replay();
        Assert.Equal(3, state.RevealedOf(1).Length);
        Assert.Equal(3, state.RevealedOf(3).Length);
        Assert.Empty(state.RevealedOf(8));
        Assert.False(state.AllRevealed);
    }

    [Fact]
    public void A_transcript_of_a_card_turned_twice_or_not_the_seats_is_no_round()
    {
        var deal = Deal.Shuffle([0, 1], new SeededShuffleSource(5));
        var own = deal.HandOf(0)[0];
        var twice = new RoundTranscript(deal, [new RecordedReveal(0, own), new RecordedReveal(0, own)]);
        Assert.Throws<InvalidOperationException>(() => twice.Replay());

        var others = new RoundTranscript(deal, [new RecordedReveal(0, deal.HandOf(1)[0])]);
        Assert.Throws<InvalidOperationException>(() => others.Replay());
    }

    [Fact]
    public void Bytes_that_are_not_exactly_a_transcript_are_a_format_error()
    {
        var bytes = Played().Encode();
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(2, bytes));
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, bytes.AsSpan(0, bytes.Length - 1)));
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, [.. bytes, 0]));

        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, Changed(bytes, 0, 10)));        // ten seats
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, Changed(bytes, 5, 0)));         // seats not ascending
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, Changed(bytes, 2, bytes[3])));  // a card twice
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, Changed(bytes, 2, 52)));        // no such card
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, Changed(bytes, 13, 44)));       // stock of 44
        var firstReveal = 1 + (3 * 4) + 1 + 43 + 1;
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, Changed(bytes, firstReveal, 2))); // seat 2 not dealt
    }

    [Fact]
    public void A_transcript_takes_reveals_of_the_deals_seats_only()
    {
        var deal = Deal.Shuffle([0, 1], new SeededShuffleSource(5));
        Assert.Throws<ArgumentException>(() => new RoundTranscript(deal, [new RecordedReveal(2, deal.HandOf(0)[0])]));
        Assert.Throws<ArgumentException>(() => new RoundTranscript(deal, default(ImmutableArray<RecordedReveal>)));
    }

    private static byte[] Changed(byte[] bytes, int at, int value)
    {
        var copy = bytes.ToArray();
        copy[at] = (byte)value;
        return copy;
    }
}
