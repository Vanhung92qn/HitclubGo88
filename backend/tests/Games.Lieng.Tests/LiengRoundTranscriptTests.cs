using System.Collections.Immutable;
using Games.Lieng.OneBettingRound;
using static Games.Lieng.Tests.TestCards;

namespace Games.Lieng.Tests;

public sealed class LiengRoundTranscriptTests
{
    private static RoundSetup Setup() => new(
        OneBettingRoundRules.Rules,
        DealOf("2♠ 3♣ 7♦", "Q♠ K♠ A♠", "A♦ A♥ A♣"),
        new Dictionary<int, long> { [0] = 1_000, [1] = 300, [2] = 600 },
        stake: 100,
        rakeBasisPoints: 200,
        firstSeat: 0);

    private static LiengRoundTranscript Played() =>
        new LiengRoundTranscript(Setup())
            .With(RecordedStep.Showing(1, [C("A♠")]))
            .With(RecordedStep.Opening)
            .With(RecordedStep.Of(0, Move.Raise(500), byMachine: false))
            .With(RecordedStep.Of(1, Move.Call, byMachine: false))
            .With(RecordedStep.Of(2, Move.Fold, byMachine: true));

    [Fact]
    public void A_transcript_plays_its_round_again_and_reads_back_from_its_bytes()
    {
        var transcript = Played();

        var replayed = transcript.Replay();
        var bytes = transcript.Encode();
        var read = LiengRoundTranscript.Decode(bytes, OneBettingRoundRules.Rules);

        Assert.True(replayed.IsFinished);
        Assert.Equal([-300L, 392L, -100L], replayed.Outcome!.Seats.Select(s => s.Net));
        Assert.Equal(bytes, read.Encode());
        Assert.Equal(replayed.Outcome.Seats, read.Replay().Outcome!.Seats);

        // 1 + 3 × (1 + 3 + 8) + 8 + 2 + 1 + 2, then a show (2 + 1 + 1), the opening (2), a raise (2 + 8), a call, a fold.
        Assert.Equal(50 + 4 + 2 + 10 + 2 + 2, bytes.Length);
        Assert.Equal(0x80 | 2, bytes[^2]);   // the fold of seat 2, made by the machine
    }

    [Fact]
    public void Bytes_that_are_not_exactly_one_transcript_are_refused()
    {
        var bytes = Played().Encode();

        Assert.Throws<FormatException>(() => LiengRoundTranscript.Decode(bytes.AsSpan(0, bytes.Length - 1), OneBettingRoundRules.Rules));
        Assert.Throws<FormatException>(() => LiengRoundTranscript.Decode([.. bytes, 0], OneBettingRoundRules.Rules));

        var outOfOrder = (byte[])bytes.Clone();
        outOfOrder[1 + 12] = 0;     // seat 1 written as seat 0
        Assert.Throws<FormatException>(() => LiengRoundTranscript.Decode(outOfOrder, OneBettingRoundRules.Rules));

        var unknownKind = (byte[])bytes.Clone();
        unknownKind[^1] = 9;
        Assert.Throws<FormatException>(() => LiengRoundTranscript.Decode(unknownKind, OneBettingRoundRules.Rules));

        var noCard = (byte[])bytes.Clone();
        noCard[2] = 52;
        Assert.Throws<FormatException>(() => LiengRoundTranscript.Decode(noCard, OneBettingRoundRules.Rules));

        var poor = (byte[])bytes.Clone();
        poor[1 + 4] = 99;           // seat 0's chips below the stake
        poor[1 + 5] = 0;
        Assert.Throws<FormatException>(() => LiengRoundTranscript.Decode(poor, OneBettingRoundRules.Rules));
    }

    [Fact]
    public void A_step_the_rules_refuse_is_no_transcript_of_a_round()
    {
        var transcript = new LiengRoundTranscript(Setup()).With(RecordedStep.Opening).With(RecordedStep.Of(1, Move.Check, byMachine: false));

        Assert.Throws<FormatException>(() => transcript.Replay());
        Assert.Throws<ArgumentException>(() => new LiengRoundTranscript(Setup()).With(new RecordedStep(StepKind.Show, 1, 0, [C("Q♠"), C("K♠"), C("A♠")], false)));
        Assert.Throws<ArgumentException>(() => new LiengRoundTranscript(Setup()).With(new RecordedStep(StepKind.Raise, 1, 0, ImmutableArray<Card>.Empty, false)));
    }
}
