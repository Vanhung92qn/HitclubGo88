using static Games.Catte.Tests.TestCards;

namespace Games.Catte.Tests;

public sealed class RoundTranscriptTests
{
    private static Deal ThreeSeats() => DealOf(5, new Dictionary<int, string>
    {
        [0] = "As 7s 9h 4d 8c 2c",
        [1] = "Ks 10h Jd 6c 3s 5h",
        [5] = "Qs 8h Kd 5c 4s 6d",
    });

    [Fact]
    public void The_bytes_of_format_1_are_the_deal_then_every_move()
    {
        var transcript = new RoundTranscript(ThreeSeats()).With(5, Move.Up(C("4s")), byMachine: false).With(0, Move.Down(C("2c")), byMachine: true);
        var bytes = transcript.Encode();

        Assert.Equal(1 + (3 * 7) + 1 + 1 + 4, bytes.Length);
        Assert.Equal(3, bytes[0]);
        Assert.Equal(0, bytes[1]);
        Assert.Equal(S("As 7s 9h 4d 8c 2c").Select(card => (byte)card.Code), bytes[2..8]);
        Assert.Equal(5, bytes[15]);
        Assert.Equal(5, bytes[22]);
        Assert.Equal(2, bytes[23]);
        Assert.Equal([5, (byte)C("4s").Code, 0x80, (byte)(0x80 | C("2c").Code)], bytes[24..]);
    }

    [Fact]
    public void A_transcript_reads_back_as_it_was_written()
    {
        var transcript = new RoundTranscript(ThreeSeats()).With(5, Move.Up(C("4s")), false).With(0, Move.Down(C("2c")), true);
        var read = RoundTranscript.Decode(RoundTranscript.Format, transcript.Encode());
        Assert.Equal(transcript.Moves, read.Moves);
        Assert.Equal(transcript.Deal.Hands, read.Deal.Hands);
        Assert.Equal(transcript.Deal.FirstSeat, read.Deal.FirstSeat);
        Assert.Equal(transcript.Encode(), read.Encode());
    }

    [Fact]
    public void Bytes_that_are_not_exactly_a_transcript_are_a_format_error()
    {
        var bytes = new RoundTranscript(ThreeSeats()).With(5, Move.Up(C("4s")), false).Encode();
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(2, bytes));
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, bytes.AsSpan(..^1)));
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, [.. bytes, 0]));
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, []));

        var twice = (byte[])bytes.Clone();
        twice[3] = twice[2];
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, twice));

        var shared = (byte[])bytes.Clone();
        shared[9] = shared[2];
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, shared));

        var stranger = (byte[])bytes.Clone();
        stranger[24] = 3;
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, stranger));

        var noCard = (byte[])bytes.Clone();
        noCard[25] = 60;
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, noCard));

        var firstAway = (byte[])bytes.Clone();
        firstAway[22] = 4;
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, firstAway));
    }

    [Fact]
    public void A_replay_refuses_a_move_the_rules_refuse_and_a_machine_move_the_machine_does_not_make()
    {
        var refused = new RoundTranscript(ThreeSeats()).With(5, Move.Down(C("4s")), false);
        Assert.Contains("refused", Assert.Throws<InvalidOperationException>(refused.Replay).Message, StringComparison.Ordinal);

        // The machine leads with the lowest card: 4s of seat 5, not its Kd.
        var notTheMachine = new RoundTranscript(ThreeSeats()).With(5, Move.Up(C("Kd")), byMachine: true);
        Assert.Contains("machine", Assert.Throws<InvalidOperationException>(notTheMachine.Replay).Message, StringComparison.Ordinal);
        Assert.Equal(0, new RoundTranscript(ThreeSeats()).With(5, Move.Up(C("4s")), byMachine: true).Replay().TurnSeat);
    }

    [Fact]
    public void A_move_of_a_seat_that_is_not_dealt_in_is_no_move_of_the_transcript()
    {
        Assert.Throws<ArgumentException>(() => new RoundTranscript(ThreeSeats()).With(3, Move.Up(C("4s")), false));
    }
}
