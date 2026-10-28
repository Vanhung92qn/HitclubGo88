using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Games.Poker;

/// <summary>What a step of a round was.</summary>
public enum StepKind : byte
{
    Check = 0,
    Call = 1,
    Raise = 2,
    Fold = 3,

    /// <summary>A street of a board nobody bets on any more was turned, or after the river the hands shown (<see cref="Round.RunOut"/>).</summary>
    RunOut = 4,
}

/// <summary>One step of a round as it was taken.</summary>
/// <param name="Seat">The seat that took it; 0 for <see cref="StepKind.RunOut"/>, which no seat takes.</param>
/// <param name="Extra">A raise's <see cref="Move.Extra"/>; 0 otherwise.</param>
/// <param name="ByMachine">The server made the move for a seat whose time ran out (<see cref="Round.TimeoutMove"/>).</param>
public readonly record struct RecordedStep(StepKind Kind, int Seat, long Extra, bool ByMachine)
{
    public static RecordedStep RunningOut => new(StepKind.RunOut, 0, 0, ByMachine: false);

    public static RecordedStep Of(int seat, Move move, bool byMachine) => new((StepKind)move.Kind, seat, move.Extra, byMachine);
}

/// <summary>
/// A round as it is kept once it is over: its setup (every hole, the whole board, every seat's chips, the stake, the rake,
/// the button), and every step in order. Enough to play the round again under the rules (<see cref="Replay"/>) and to
/// compute again what it paid — a settlement that balances and pays the wrong seat is found by playing its record again.
/// <para>
/// It holds every card of the deal, the holes of the seats that folded and the board a round never turned too: it stays
/// where the state stays while the round is played, and it is written (<see cref="Encode"/>) into the round's record — the
/// server's books — never to a socket.
/// </para>
/// </summary>
public sealed class PokerRoundTranscript
{
    /// <summary>
    /// The version of <see cref="Encode"/>'s bytes, stored beside them. The bytes of format 1 (integers little-endian):
    /// <code>
    /// 1 byte   n, the seats dealt in: 2 to 9
    /// n times  1 byte the seat (0 to 127, ascending), 2 bytes its hole's codes in the order they were dealt,
    ///          8 bytes its chips
    /// 5 bytes  the board's codes, flop first
    /// 8 bytes  the stake
    /// 2 bytes  the rake, in basis points
    /// 1 byte   the button's seat
    /// 2 bytes  m, the number of steps
    /// m times  1 byte: bit 7 set when the machine made the move, bits 0 to 6 the seat (0 for a run-out)
    ///          1 byte the step's kind (<see cref="StepKind"/>)
    ///          a raise: 8 bytes, what it put in above a call
    /// </code>
    /// A round has ONE spelling: a reading takes nothing else (seats out of order, an unknown kind, bytes left over). A
    /// change of these bytes is a new format number, never a new meaning of this one.
    /// </summary>
    public const short Format = 1;

    /// <summary>The highest seat number format 1 has room for.</summary>
    public const int MaximumSeat = 0x7F;

    private const int MachineBit = 0x80;
    private const int SeatBytes = 1 + Deal.HoleSize + sizeof(long);
    private const int SetupTailBytes = Deal.BoardSize + sizeof(long) + sizeof(short) + 1;
    private const int StepHeadBytes = 2;

    public PokerRoundTranscript(RoundSetup setup)
        : this(setup, [])
    {
    }

    public PokerRoundTranscript(RoundSetup setup, ImmutableArray<RecordedStep> steps)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (steps.IsDefault)
        {
            throw new ArgumentException("The steps of a transcript are an array, an empty one when none was taken.", nameof(steps));
        }

        if (setup.Deal.Holes[^1].Seat > MaximumSeat)
        {
            throw new ArgumentException($"Seat {setup.Deal.Holes[^1].Seat} is above {MaximumSeat}: format {Format} has no room for it.", nameof(setup));
        }

        if (steps.Length > ushort.MaxValue)
        {
            throw new ArgumentException($"{steps.Length} steps: format {Format} counts {ushort.MaxValue} at the most.", nameof(steps));
        }

        foreach (var step in steps)
        {
            RequireWritable(step);
        }

        Setup = setup;
        Steps = steps;
    }

    public RoundSetup Setup { get; }

    /// <summary>Every step taken so far, in order.</summary>
    public ImmutableArray<RecordedStep> Steps { get; }

    /// <summary>The transcript with one step more. This one is not changed.</summary>
    public PokerRoundTranscript With(RecordedStep step) => new(Setup, Steps.Add(step));

    /// <summary>The round played again from its setup, step by step; every step must be one the rules take.</summary>
    public PokerRoundState Replay()
    {
        var state = Round.Start(Setup).State;
        for (var i = 0; i < Steps.Length; i++)
        {
            var step = Steps[i];
            var result = step.Kind switch
            {
                StepKind.RunOut when state.Phase == RoundPhase.RunOut => Round.RunOut(state),
                StepKind.RunOut => throw new FormatException($"Step {i}: only a board nobody bets on runs out."),
                StepKind.Raise => Round.Apply(state, step.Seat, Move.Raise(step.Extra), step.ByMachine),
                _ => Round.Apply(state, step.Seat, MoveOf(step.Kind), step.ByMachine),
            };
            if (!result.Accepted)
            {
                throw new FormatException($"Step {i} ({step.Kind} of seat {step.Seat}) is refused by the rules: {result.Refusal}.");
            }

            state = result.State;
        }

        return state;
    }

    /// <summary>The transcript as bytes of <see cref="Format"/>. The same transcript always gives the same bytes.</summary>
    public byte[] Encode()
    {
        var length = 1 + (Setup.Deal.Holes.Length * SeatBytes) + SetupTailBytes + sizeof(ushort);
        foreach (var step in Steps)
        {
            length += StepHeadBytes + (step.Kind == StepKind.Raise ? sizeof(long) : 0);
        }

        var bytes = new byte[length];
        var at = 0;
        bytes[at++] = (byte)Setup.Deal.Holes.Length;
        foreach (var (seat, hole) in Setup.Deal.Holes)
        {
            bytes[at++] = (byte)seat;
            bytes[at++] = (byte)hole.First.Code;
            bytes[at++] = (byte)hole.Second.Code;
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(at), Setup.Chips[seat]);
            at += sizeof(long);
        }

        foreach (var card in Setup.Deal.Board)
        {
            bytes[at++] = (byte)card.Code;
        }

        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(at), Setup.Stake);
        at += sizeof(long);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(at), (short)Setup.RakeBasisPoints);
        at += sizeof(short);
        bytes[at++] = (byte)Setup.Button;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at), (ushort)Steps.Length);
        at += sizeof(ushort);
        foreach (var step in Steps)
        {
            bytes[at++] = (byte)(step.Seat | (step.ByMachine ? MachineBit : 0));
            bytes[at++] = (byte)step.Kind;
            if (step.Kind == StepKind.Raise)
            {
                BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(at), step.Extra);
                at += sizeof(long);
            }
        }

        return bytes;
    }

    /// <summary>Reads bytes of <see cref="Format"/>; anything that is not exactly one transcript's spelling is refused.</summary>
    public static PokerRoundTranscript Decode(ReadOnlySpan<byte> bytes)
    {
        var at = 0;
        var seats = Take(bytes, ref at, 1)[0];
        if (seats is < Deal.MinimumPlayers or > Deal.MaximumPlayers)
        {
            throw new FormatException($"{seats} seats: a round has {Deal.MinimumPlayers} to {Deal.MaximumPlayers}.");
        }

        var holes = new List<SeatHole>(seats);
        var chips = new Dictionary<int, long>(seats);
        for (var i = 0; i < seats; i++)
        {
            var seat = Take(bytes, ref at, 1)[0];
            if (seat > MaximumSeat || (i > 0 && seat <= holes[^1].Seat))
            {
                throw new FormatException($"Seat {seat} is out of range or out of order.");
            }

            var codes = Take(bytes, ref at, Deal.HoleSize);
            holes.Add(new SeatHole(seat, new Hole(CardOf(codes[0]), CardOf(codes[1]))));
            chips.Add(seat, BinaryPrimitives.ReadInt64LittleEndian(Take(bytes, ref at, sizeof(long))));
        }

        var board = new List<Card>(Deal.BoardSize);
        foreach (var code in Take(bytes, ref at, Deal.BoardSize))
        {
            board.Add(CardOf(code));
        }

        var stake = BinaryPrimitives.ReadInt64LittleEndian(Take(bytes, ref at, sizeof(long)));
        var rake = BinaryPrimitives.ReadInt16LittleEndian(Take(bytes, ref at, sizeof(short)));
        var button = Take(bytes, ref at, 1)[0];
        RoundSetup setup;
        try
        {
            setup = new RoundSetup(new Deal(holes, board), chips, stake, rake, button);
        }
        catch (ArgumentException invalid)
        {
            throw new FormatException("The setup of the transcript is not one a round is dealt from.", invalid);
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(Take(bytes, ref at, sizeof(ushort)));
        var steps = ImmutableArray.CreateBuilder<RecordedStep>(count);
        for (var i = 0; i < count; i++)
        {
            var head = Take(bytes, ref at, StepHeadBytes);
            var seat = head[0] & ~MachineBit;
            var byMachine = (head[0] & MachineBit) != 0;
            var kind = (StepKind)head[1];
            var step = kind switch
            {
                StepKind.Check or StepKind.Call or StepKind.Fold or StepKind.RunOut => new RecordedStep(kind, seat, 0, byMachine),
                StepKind.Raise => new RecordedStep(kind, seat, BinaryPrimitives.ReadInt64LittleEndian(Take(bytes, ref at, sizeof(long))), byMachine),
                _ => throw new FormatException($"Step {i} has no kind {head[1]}."),
            };
            try
            {
                RequireWritable(step);
            }
            catch (ArgumentException invalid)
            {
                throw new FormatException($"Step {i} is not written that way.", invalid);
            }

            steps.Add(step);
        }

        if (at != bytes.Length)
        {
            throw new FormatException($"{bytes.Length - at} bytes are left over after the transcript.");
        }

        return new PokerRoundTranscript(setup, steps.MoveToImmutable());
    }

    private static Card CardOf(byte code) =>
        code < Card.DeckSize ? new Card(code) : throw new FormatException($"{code} is no card's code.");

    private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> bytes, ref int at, int count)
    {
        if (count > bytes.Length - at)
        {
            throw new FormatException("The transcript ends too soon.");
        }

        var taken = bytes.Slice(at, count);
        at += count;
        return taken;
    }

    private static Move MoveOf(StepKind kind) => kind switch
    {
        StepKind.Check => Move.Check,
        StepKind.Call => Move.Call,
        StepKind.Fold => Move.Fold,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a move of a seat's own."),
    };

    // What format 1 can say, and says in one way only.
    private static void RequireWritable(RecordedStep step)
    {
        if (step.Seat is < 0 or > MaximumSeat)
        {
            throw new ArgumentException($"Seat {step.Seat} is out of format {Format}'s range.", nameof(step));
        }

        var valid = step.Kind switch
        {
            StepKind.Check or StepKind.Call or StepKind.Fold => step.Extra == 0,
            StepKind.Raise => step.Extra > 0,
            StepKind.RunOut => step.Seat == 0 && step.Extra == 0 && !step.ByMachine,
            _ => false,
        };
        if (!valid)
        {
            throw new ArgumentException($"A {step.Kind} step is not written that way.", nameof(step));
        }
    }
}
