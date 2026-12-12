using System.Collections.Immutable;
using Games.SamLoc.FoursOnly;
using static Games.SamLoc.Tests.TestCards;
using static Games.SamLoc.Tests.TestRounds;

namespace Games.SamLoc.Tests;

public sealed class RoundTranscriptTests
{
    // The declarer goes out in two straights; the other seat passes once.
    private static readonly Deal TwoStraights = DealOf(1, "3s 4c 5d 6h 7s 9s 10c Jd Qh Kc", "3h 3c 4s 4h 5s 6s 8d 10s Jh Ah");

    private static SamLocRoundTranscript Played() => new SamLocRoundTranscript(TwoStraights)
        .With(1, Move.Decline, byMachine: false)
        .With(0, Move.Declare, byMachine: false)
        .With(0, Play("3s 4c 5d 6h 7s"), byMachine: false)
        .With(1, Move.Pass, byMachine: true)
        .With(0, Play("9s 10c Jd Qh Kc"), byMachine: false);

    [Fact]
    public void A_transcript_is_written_in_one_spelling_and_read_back_to_the_same_round()
    {
        var bytes = Played().Encode();

        // 1 + 2 × (1 + 10) + 1 + 2, then the moves: two answers (2 bytes each), a play of five, a pass, a play of five.
        Assert.Equal(26 + 2 + 2 + 7 + 2 + 7, bytes.Length);
        Assert.Equal(2, bytes[0]);
        Assert.Equal(1, bytes[23]);
        Assert.Equal([0x01, 0x40, 0x00, 0x41], bytes[26..30]);
        Assert.Equal([0x81, 0x00], bytes[37..39]);

        var read = SamLocRoundTranscript.Decode(SamLocRoundTranscript.Format, bytes);
        Assert.Equal(bytes, read.Encode());
        Assert.Equal(Played().Moves, read.Moves);
        var outcome = read.Replay(FoursOnlyRules.Rules).Outcome!;
        Assert.Equal(RoundEnding.SamWon, outcome.Ending);
        Assert.Equal(0, outcome.DeclarerSeat);
    }

    [Fact]
    public void Bytes_that_are_not_exactly_a_transcript_are_a_format_exception()
    {
        var bytes = Played().Encode();
        Assert.Throws<FormatException>(() => SamLocRoundTranscript.Decode(2, bytes));
        Assert.Throws<FormatException>(() => SamLocRoundTranscript.Decode(SamLocRoundTranscript.Format, bytes.AsSpan(0, bytes.Length - 1)));
        Assert.Throws<FormatException>(() => SamLocRoundTranscript.Decode(SamLocRoundTranscript.Format, [.. bytes, 0]));

        var sixSeats = bytes.ToArray();
        sixSeats[0] = 6;
        Assert.Throws<FormatException>(() => SamLocRoundTranscript.Decode(SamLocRoundTranscript.Format, sixSeats));

        var unsorted = bytes.ToArray();
        (unsorted[2], unsorted[3]) = (unsorted[3], unsorted[2]);
        Assert.Throws<FormatException>(() => SamLocRoundTranscript.Decode(SamLocRoundTranscript.Format, unsorted));

        var unknownMove = bytes.ToArray();
        unknownMove[27] = 0x42;
        Assert.Throws<FormatException>(() => SamLocRoundTranscript.Decode(SamLocRoundTranscript.Format, unknownMove));

        // The machine never answers "Báo Sâm?": an answer with the machine's bit is no transcript either.
        var machineAnswer = bytes.ToArray();
        machineAnswer[26] |= 0x80;
        Assert.Throws<FormatException>(() => SamLocRoundTranscript.Decode(SamLocRoundTranscript.Format, machineAnswer));
    }

    [Fact]
    public void A_replay_refuses_a_move_the_rules_refuse_and_a_machine_move_the_machine_does_not_make()
    {
        // The first play opens the play: nobody declared, so seat 1 leads and seat 0's play is out of turn.
        var refused = new SamLocRoundTranscript(TwoStraights).With(0, Play("3s 4c 5d 6h 7s"), byMachine: false);
        Assert.Contains("Move 0, by seat 0, is refused by the rules: NotYourTurn", Assert.Throws<InvalidOperationException>(() => refused.Replay(FoursOnlyRules.Rules)).Message, StringComparison.Ordinal);

        // An answer after the play started.
        var late = new SamLocRoundTranscript(TwoStraights).With(1, Play("3h"), byMachine: false).With(0, Move.Declare, byMachine: false);
        Assert.Contains("DeclaringOver", Assert.Throws<InvalidOperationException>(() => late.Replay(FoursOnlyRules.Rules)).Message, StringComparison.Ordinal);

        // Nobody declared: seat 1 leads, and the machine would lead its lowest card, not a straight.
        var notTheMachine = new SamLocRoundTranscript(TwoStraights).With(1, Play("3h 4s 5s 6s"), byMachine: true);
        Assert.Throws<InvalidOperationException>(() => notTheMachine.Replay(FoursOnlyRules.Rules));
        Assert.Throws<ArgumentException>(() => new SamLocRoundTranscript(TwoStraights).With(0, Move.Declare, byMachine: true));
        Assert.Throws<ArgumentException>(() => new SamLocRoundTranscript(TwoStraights).With(3, Move.Pass, byMachine: false));
    }

    [Fact]
    public void An_empty_transcript_is_the_deal_alone()
    {
        var transcript = new SamLocRoundTranscript(TwoStraights);
        Assert.Equal(ImmutableArray<RecordedMove>.Empty, transcript.Moves);
        Assert.Equal(RoundPhase.Declaring, transcript.Replay(FoursOnlyRules.Rules).Phase);
    }
}
