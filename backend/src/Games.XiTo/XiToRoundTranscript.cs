using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Games.XiTo;

/// <summary>What a step of a round was.</summary>
public enum StepKind : byte
{
    Check = 0,
    Call = 1,
    Raise = 2,
    Fold = 3,

    /// <summary>A seat chose the card it turns face up (<see cref="Round.Reveal"/>).</summary>
    Reveal = 4,

    /// <summary>The time to choose ran out and the server chose for every seat that had not (<see cref="Round.RevealTimeout"/>).</summary>
    RevealTimeout = 5,
}

/// <summary>One step of a round as it was taken.</summary>
/// <param name="Seat">The seat that took it; 0 for <see cref="StepKind.RevealTimeout"/>, which no seat takes.</param>
/// <param name="Extra">A raise's <see cref="Move.Extra"/>; 0 otherwise.</param>
/// <param name="Card">The card of a <see cref="StepKind.Reveal"/>; null otherwise.</param>
/// <param name="ByMachine">The server made the move for a seat whose time ran out (<see cref="Round.TimeoutMove"/>).</param>
public readonly record struct RecordedStep(StepKind Kind, int Seat, long Extra, Card? Card, bool ByMachine)
{
    public static RecordedStep Timeout => new(StepKind.RevealTimeout, 0, 0, null, ByMachine: true);

    public static RecordedStep Of(int seat, Move move, bool byMachine) =>
        new((StepKind)move.Kind, seat, move.Extra, null, byMachine);

    public static RecordedStep Revealing(int seat, Card card) => new(StepKind.Reveal, seat, 0, card, ByMachine: false);
}

/// <summary>
/// A round as it is kept once it is over: its setup (every seat's five cards, every seat's chips, the stake, the rake) and
/// every step in order. Enough to play the round again under the rules (<see cref="Replay"/>) and to compute again what
/// it paid — a settlement that balances and pays the wrong seat is found by playing its record again.
/// <para>
/// It holds every card of the deal, the hole cards of the seats that folded and the cards of streets never played too: it
/// stays where the state stays while the round is played, and it is written (<see cref="Encode"/>) into the round's record
/// — the server's books — never to a socket.
/// </para>
/// </summary>
public sealed class XiToRoundTranscript
{
    /// <summary>
    /// The version of <see cref="Encode"/>'s bytes, stored beside them. The bytes of format 1 (integers little-endian):
    /// <code>
    /// 1 byte   n, the seats dealt in: 2 to 5
    /// n times  1 byte the seat (0 to 127, ascending), 5 bytes its cards' codes in the order it gets them, 8 bytes its chips
    /// 8 bytes  the stake
    /// 2 bytes  the rake, in basis points
    /// 2 bytes  m, the number of steps
    /// m times  1 byte: bit 7 set when the machine made the move, bits 0 to 6 the seat (0 for a timeout of the choice)
    ///          1 byte the step's kind (<see cref="StepKind"/>)
    ///          a raise: 8 bytes, what it put in above a call · a reveal: 1 byte, the card's code
    /// </code>
    /// A round has ONE spelling: a reading takes nothing else (seats out of order, an unknown kind, bytes left over). A
    /// change of these bytes is a new format number, never a new meaning of this one. The version's rules are not in the
    /// bytes: the round's game id names them (<see cref="XiToVariants"/>), and a reading is given them (<see cref="Decode"/>).
    /// </summary>
    public const short Format = 1;

    /// <summary>The highest seat number format 1 has room for.</summary>
    public const int MaximumSeat = 0x7F;

    private const int MachineBit = 0x80;
    private const int SeatBytes = 1 + Hand.Size + sizeof(long);
    private const int SetupTailBytes = sizeof(long) + sizeof(short);
    private const int StepHeadBytes = 2;

    public XiToRoundTranscript(RoundSetup setup)
        : this(setup, [])
    {
    }

    public XiToRoundTranscript(RoundSetup setup, ImmutableArray<RecordedStep> steps)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (steps.IsDefault)
        {
            throw new ArgumentException("The steps of a transcript are an array, an empty one when none was taken.", nameof(steps));
        }

        if (setup.Deal.Seats[^1].Seat > MaximumSeat)
        {
            throw new ArgumentException($"Seat {setup.Deal.Seats[^1].Seat} is above {MaximumSeat}: format {Format} has no room for it.", nameof(setup));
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
    public XiToRoundTranscript With(RecordedStep step) => new(Setup, Steps.Add(step));

    /// <summary>The round played again from its setup, step by step; every step must be one the rules take.</summary>
    public XiToRoundState Replay()
    {
        var state = Round.Start(Setup).State;
        for (var i = 0; i < Steps.Length; i++)
        {
            var step = Steps[i];
            var result = step.Kind switch
            {
                StepKind.RevealTimeout when state.Phase == RoundPhase.Reveal => Round.RevealTimeout(state),
                StepKind.RevealTimeout => throw new FormatException($"Step {i}: the time to choose runs out only while the cards are chosen."),
                StepKind.Reveal => Round.Reveal(state, step.Seat, step.Card!.Value.Code),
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
        var length = 1 + (Setup.Deal.Seats.Length * SeatBytes) + SetupTailBytes + sizeof(ushort);
        foreach (var step in Steps)
        {
            length += StepHeadBytes + step.Kind switch
            {
                StepKind.Raise => sizeof(long),
                StepKind.Reveal => 1,
                _ => 0,
            };
        }

        var bytes = new byte[length];
        var at = 0;
        bytes[at++] = (byte)Setup.Deal.Seats.Length;
        foreach (var (seat, cards) in Setup.Deal.Seats)
        {
            bytes[at++] = (byte)seat;
            foreach (var card in cards)
            {
                bytes[at++] = (byte)card.Code;
            }

            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(at), Setup.Chips[seat]);
            at += sizeof(long);
        }

        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(at), Setup.Stake);
        at += sizeof(long);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(at), (short)Setup.RakeBasisPoints);
        at += sizeof(short);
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
            else if (step.Kind == StepKind.Reveal)
            {
                bytes[at++] = (byte)step.Card!.Value.Code;
            }
        }

        return bytes;
    }

    /// <summary>
    /// Reads bytes of <see cref="Format"/> of a round played under <paramref name="rules"/> — its version's, by the round's
    /// game id; anything that is not exactly one transcript's spelling is refused.
    /// </summary>
    public static XiToRoundTranscript Decode(ReadOnlySpan<byte> bytes, XiToRuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var at = 0;
        var count = Take(bytes, ref at, 1)[0];
        if (count is < Deal.MinimumPlayers or > Deal.MaximumPlayers)
        {
            throw new FormatException($"{count} seats: a round has {Deal.MinimumPlayers} to {Deal.MaximumPlayers}.");
        }

        var seats = new List<SeatCards>(count);
        var chips = new Dictionary<int, long>(count);
        for (var i = 0; i < count; i++)
        {
            var seat = Take(bytes, ref at, 1)[0];
            if (seat > MaximumSeat || (i > 0 && seat <= seats[^1].Seat))
            {
                throw new FormatException($"Seat {seat} is out of range or out of order.");
            }

            var codes = Take(bytes, ref at, Hand.Size);
            var cards = ImmutableArray.CreateBuilder<Card>(Hand.Size);
            foreach (var code in codes)
            {
                cards.Add(CardOf(code));
            }

            seats.Add(new SeatCards(seat, cards.MoveToImmutable()));
            chips.Add(seat, BinaryPrimitives.ReadInt64LittleEndian(Take(bytes, ref at, sizeof(long))));
        }

        var stake = BinaryPrimitives.ReadInt64LittleEndian(Take(bytes, ref at, sizeof(long)));
        var rake = BinaryPrimitives.ReadInt16LittleEndian(Take(bytes, ref at, sizeof(short)));
        RoundSetup setup;
        try
        {
            setup = new RoundSetup(rules, new Deal(seats), chips, stake, rake);
        }
        catch (ArgumentException invalid)
        {
            throw new FormatException("The setup of the transcript is not one a round is dealt from.", invalid);
        }

        var stepCount = BinaryPrimitives.ReadUInt16LittleEndian(Take(bytes, ref at, sizeof(ushort)));
        var steps = ImmutableArray.CreateBuilder<RecordedStep>(stepCount);
        for (var i = 0; i < stepCount; i++)
        {
            var head = Take(bytes, ref at, StepHeadBytes);
            var seat = head[0] & ~MachineBit;
            var byMachine = (head[0] & MachineBit) != 0;
            var kind = (StepKind)head[1];
            var step = kind switch
            {
                StepKind.Check or StepKind.Call or StepKind.Fold or StepKind.RevealTimeout => new RecordedStep(kind, seat, 0, null, byMachine),
                StepKind.Raise => new RecordedStep(kind, seat, BinaryPrimitives.ReadInt64LittleEndian(Take(bytes, ref at, sizeof(long))), null, byMachine),
                StepKind.Reveal => new RecordedStep(kind, seat, 0, CardOf(Take(bytes, ref at, 1)[0]), byMachine),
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

        return new XiToRoundTranscript(setup, steps.MoveToImmutable());
    }

    private static Card CardOf(byte code) =>
        Card.IsOfDeck(code) ? new Card(code) : throw new FormatException($"{code} is no card's code.");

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
            StepKind.Check or StepKind.Call or StepKind.Fold => step.Extra == 0 && step.Card is null,
            StepKind.Raise => step.Extra > 0 && step.Card is null,
            StepKind.Reveal => step.Extra == 0 && step.Card is not null && !step.ByMachine,
            StepKind.RevealTimeout => step.Seat == 0 && step.Extra == 0 && step.Card is null && step.ByMachine,
            _ => false,
        };
        if (!valid)
        {
            throw new ArgumentException($"A {step.Kind} step is not written that way.", nameof(step));
        }
    }
}
