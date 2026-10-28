namespace Games.Poker.Tests;

public sealed class PokerRoundTranscriptTests
{
    [Fact]
    public void A_transcript_reads_back_from_its_bytes_and_plays_the_same_round()
    {
        var random = new Random(7);
        for (var i = 0; i < 500; i++)
        {
            var transcript = RandomRounds.Play(random, RandomRounds.Setup(random, 2 + (i % 8)));
            var bytes = transcript.Encode();
            var read = PokerRoundTranscript.Decode(bytes);
            Assert.Equal(bytes, read.Encode());
            Assert.Equal(transcript.Replay().Outcome!.Seats, read.Replay().Outcome!.Seats);
        }
    }

    [Fact]
    public void Bytes_that_are_not_one_transcript_s_spelling_are_refused()
    {
        var random = new Random(8);
        var bytes = RandomRounds.Play(random, RandomRounds.Setup(random, 3)).Encode();

        Assert.Throws<FormatException>(() => PokerRoundTranscript.Decode(bytes.AsSpan(0, bytes.Length - 1)));
        Assert.Throws<FormatException>(() => PokerRoundTranscript.Decode([.. bytes, 0]));

        var oneSeat = (byte[])bytes.Clone();
        oneSeat[0] = 1;
        Assert.Throws<FormatException>(() => PokerRoundTranscript.Decode(oneSeat));

        var noCard = (byte[])bytes.Clone();
        noCard[2] = 52; // the first seat's first card
        Assert.Throws<FormatException>(() => PokerRoundTranscript.Decode(noCard));
    }

    [Fact]
    public void A_step_the_rules_refuse_does_not_replay()
    {
        var random = new Random(9);
        var transcript = RandomRounds.Play(random, RandomRounds.Setup(random, 4));
        var refused = new PokerRoundTranscript(transcript.Setup, [RecordedStep.RunningOut]);
        if (Round.Start(transcript.Setup).State.Phase != RoundPhase.RunOut)
        {
            Assert.Throws<FormatException>(refused.Replay);
        }

        Assert.Throws<ArgumentException>(() => new PokerRoundTranscript(transcript.Setup, [new RecordedStep(StepKind.Raise, 0, 0, ByMachine: false)]));
    }
}
