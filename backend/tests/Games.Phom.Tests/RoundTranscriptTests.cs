using Games.Phom.FlatEats;
using static Games.Phom.Tests.TestCards;

namespace Games.Phom.Tests;

public sealed class RoundTranscriptTests
{
    private static readonly Deal TwoSeats = DealOf(
        0,
        new Dictionary<int, string> { [0] = "As 2s 3s 7h 8c 9d Jc Qh Kd 5c", [1] = "Ks Kc 4h 6d 10s Js 2h 9c 5d" },
        "10h 6c 4d Jh Qs 8s 7d");

    [Fact]
    public void A_transcript_is_written_one_way_and_read_back_to_the_same_round()
    {
        var transcript = new RoundTranscript(TwoSeats)
            .With(0, Move.Discard(C("Kd")), byMachine: false)
            .With(1, Move.Eat, byMachine: false)
            .With(1, Move.Discard(C("4h")), byMachine: false);
        var state = Round.Start(TwoSeats, FlatEatsRules.Rules).State;
        state = state.Do(0, Move.Discard(C("Kd")));
        transcript = transcript.With(0, Round.TimeoutMove(state.Do(1, Move.Eat).Do(1, Move.Discard(C("4h")))), byMachine: true);

        var bytes = transcript.Encode();
        Assert.Equal(1 + (2 + 10) + (2 + 9) + 1 + 1 + 7 + 2 + (4 * 3) + 1 + 1, bytes.Length);
        var read = RoundTranscript.Decode(RoundTranscript.Format, bytes);
        Assert.Equal(bytes, read.Encode());
        Assert.Equal(transcript.Moves, read.Moves);
        Assert.Equal(S("Kd"), read.Replay(FlatEatsRules.Rules).SeatOf(1).Eaten);
    }

    [Fact]
    public void Bytes_that_are_not_a_transcript_are_a_format_error()
    {
        var bytes = new RoundTranscript(TwoSeats).With(0, Move.Discard(C("Kd")), false).Encode();
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(2, bytes));
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, bytes.AsSpan(..^1)));
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, [.. bytes, 0]));

        var wrongKind = bytes.ToArray();
        wrongKind[^3] = 9;
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, wrongKind));

        var twoCards = bytes.ToArray();
        twoCards[3] = twoCards[2];
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, twoCards));
    }

    [Fact]
    public void A_move_the_rules_refuse_or_a_machine_move_that_is_not_the_machines_does_not_replay()
    {
        var refused = new RoundTranscript(TwoSeats).With(0, Move.Draw, false);
        Assert.Contains("AlreadyTook", Assert.Throws<InvalidOperationException>(() => refused.Replay(FlatEatsRules.Rules)).Message);

        // The machine throws the highest card left out of a meld: K♦ here, not 5♣.
        var notTheMachines = new RoundTranscript(TwoSeats).With(0, Move.Discard(C("5c")), byMachine: true);
        Assert.Contains("machine", Assert.Throws<InvalidOperationException>(() => notTheMachines.Replay(FlatEatsRules.Rules)).Message
);
    }
}
