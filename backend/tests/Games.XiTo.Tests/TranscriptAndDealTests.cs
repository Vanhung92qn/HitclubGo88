using System.Buffers.Binary;
using Games.XiTo.CappedFourStreets;
using static Games.XiTo.Tests.TestCards;

namespace Games.XiTo.Tests;

public sealed class DealTests
{
    [Fact]
    public void A_shuffle_deals_five_different_cards_of_the_32_to_each_seat_drawing_from_the_whole_deck_left()
    {
        var source = new ScriptedShuffleSource(bound => bound - 1);
        var deal = Deal.Shuffle([9, 2, 5], source);
        Assert.Equal([2, 5, 9], deal.SeatNumbers);
        Assert.Equal(15, deal.Seats.SelectMany(s => s.Cards).Distinct().Count());
        Assert.All(deal.Seats, s => Assert.Equal(Hand.Size, s.Cards.Length));
        Assert.Equal(Enumerable.Range(0, 15).Select(i => Card.DeckSize - i), source.Bounds);
    }

    [Fact]
    public void A_deal_is_two_to_five_seats_of_five_cards_and_no_card_twice()
    {
        Assert.Throws<ArgumentException>(() => DealOf("A♠ K♠ Q♠ J♠ 10♠"));
        Assert.Throws<ArgumentException>(() => Deal.Shuffle([0, 1, 2, 3, 4, 5], new SeededShuffleSource(1)));
        Assert.Throws<ArgumentException>(() => DealOf("A♠ K♠ Q♠ J♠ 10♠", "A♠ K♥ Q♥ J♥ 10♥"));
        Assert.Throws<ArgumentException>(() => new Deal([new SeatCards(0, Cs("A♠ K♠ Q♠ J♠")), new SeatCards(1, Cs("A♥ K♥ Q♥ J♥ 10♥"))]));
    }
}

public sealed class XiToRoundTranscriptTests
{
    private static readonly Deal TwoSeats = DealOf("A♠ 7♣ K♠ 9♦ 8♥", "K♥ 10♣ K♦ 8♦ 7♦");

    [Fact]
    public void A_record_reads_back_to_the_same_bytes_and_plays_the_round_again()
    {
        var setup = new RoundSetup(CappedFourStreetsRules.Rules, TwoSeats, new Dictionary<int, long> { [0] = 5_000, [1] = 2_000 }, 100, 200);
        var transcript = new XiToRoundTranscript(setup)
            .With(RecordedStep.Revealing(1, C("10♣")))
            .With(RecordedStep.Timeout)
            .With(RecordedStep.Of(1, Move.Raise(1_900), byMachine: false))
            .With(RecordedStep.Of(0, Move.Call, byMachine: false));

        var bytes = transcript.Encode();
        Assert.Equal(1 + (2 * 14) + 10 + 2 + (2 + 1) + 2 + (2 + 8) + 2, bytes.Length);
        Assert.Equal(bytes, XiToRoundTranscript.Decode(bytes, CappedFourStreetsRules.Rules).Encode());

        // Seat 0 timed out: the lower of A♠ 7♣ went up and A♠ stays its hole. 10♣ beats 7♣: seat 1 opens, all in; seat 0
        // calls and nobody else can bet, so the rest is dealt out.
        var state = transcript.Replay();
        Assert.Equal(C("7♣"), state.SeatOf(0).Revealed);
        var outcome = state.Outcome!;
        Assert.True(outcome.Showdown);
        Assert.Equal(1, outcome.Pots[0].Winner);   // a pair of kings over A K 9 8 7
    }

    [Fact]
    public void Anything_but_one_records_spelling_is_refused()
    {
        var setup = new RoundSetup(CappedFourStreetsRules.Rules, TwoSeats, new Dictionary<int, long> { [0] = 5_000, [1] = 5_000 }, 100, 0);
        var bytes = new XiToRoundTranscript(setup).With(RecordedStep.Revealing(0, C("A♠"))).Encode();

        Assert.Throws<FormatException>(() => XiToRoundTranscript.Decode([.. bytes, 0], CappedFourStreetsRules.Rules));
        Assert.Throws<FormatException>(() => XiToRoundTranscript.Decode(bytes.AsSpan(0, bytes.Length - 1), CappedFourStreetsRules.Rules));

        var twoOfClubs = bytes.ToArray();
        twoOfClubs[2] = 5;   // seat 0's first card, coded as a two
        Assert.Throws<FormatException>(() => XiToRoundTranscript.Decode(twoOfClubs, CappedFourStreetsRules.Rules));

        var unknownKind = bytes.ToArray();
        unknownKind[^2] = 9;
        Assert.Throws<FormatException>(() => XiToRoundTranscript.Decode(unknownKind, CappedFourStreetsRules.Rules));

        var machineReveal = bytes.ToArray();
        machineReveal[^3] |= 0x80;   // a seat's own choice marked as the machine's: the machine only chooses on a timeout
        Assert.Throws<FormatException>(() => XiToRoundTranscript.Decode(machineReveal, CappedFourStreetsRules.Rules));

        var noSteps = bytes[..^3];
        BinaryPrimitives.WriteUInt16LittleEndian(noSteps.AsSpan(noSteps.Length - 2), 0);
        Assert.Empty(XiToRoundTranscript.Decode(noSteps, CappedFourStreetsRules.Rules).Steps);
    }

    [Fact]
    public void A_step_the_rules_refuse_does_not_replay()
    {
        var setup = new RoundSetup(CappedFourStreetsRules.Rules, TwoSeats, new Dictionary<int, long> { [0] = 5_000, [1] = 5_000 }, 100, 0);
        var transcript = new XiToRoundTranscript(setup, [RecordedStep.Of(0, Move.Check, byMachine: false)]);
        Assert.Throws<FormatException>(() => transcript.Replay());
        Assert.Throws<ArgumentException>(() => new XiToRoundTranscript(setup, [new RecordedStep(StepKind.Reveal, 0, 0, null, false)]));
    }
}
