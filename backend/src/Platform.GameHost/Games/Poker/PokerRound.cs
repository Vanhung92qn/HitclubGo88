using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.Poker;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol.Poker;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.Poker;

/// <summary>
/// ONE round of Poker at a table, as a value (docs/THIET-KE-POKER.md §4): the rules' state of the round, what was done so
/// far, and the clock it last asked for. A step gives the round after it and never changes this one.
/// </summary>
/// <remarks>
/// <para><b>Every hole and the whole board are here and nowhere else.</b> The state and the transcript are private fields:
/// the table holds an <see cref="ITableRound"/> and has no member to read a card through. What leaves is a frame — a seat's
/// own, built from that seat's <see cref="RoundView"/>; or a public one, built from what the rules say happened — and, once
/// the round is over, its outcome (which holds only the hands its showdown made public) and its record.</para>
/// <para><b>Rule events to frames, one to one</b> (docs/HOP-DONG-POKER.md §7): the deal is a 750 to each seat dealt in with
/// its cards, and a 750 with none to the seats that only watch; a move that does not close its street a 751; a street turned
/// a 753 — with the move that closed the one before, and nobody to act while the board runs out; the end the round's
/// <see cref="RoundEnd"/>, whose 752 the table tells after the settlement. A move is never echoed: its 751, 753 or 752 is
/// the answer.</para>
/// <para><b>Clocks.</b> A turn is a clock of the seat in turn — the client's animation of what was just dealt (the hole
/// cards, a street), its 20 s bar, a margin — whose end is the machine's move for it: a check when it has the street's
/// bet, a fold otherwise (R13). While the board runs out a clock of the whole table turns it street by street.</para>
/// <para><b>Total.</b> <see cref="Handle"/> answers anything a player sends with a refusal or a move: a body is read by
/// <see cref="Extra"/>, which takes a whole number above 0 and nothing else, and every judgement after it is the rules',
/// whose refusals are values. <see cref="Begin"/> and <see cref="Elapsed"/> take no input of a player: the run-out and the
/// machine's move are steps the rules always take, and the settlement of the outcome they give never takes a seat below
/// zero chips (Games.Poker.Tests.RoundPropertyTests).</para>
/// </remarks>
internal sealed class PokerRound : ITableRound, IWatchedRound, IRecordedRound
{
    private readonly ImmutableArray<DealtSeat> _seats;
    private readonly PokerRoundState _state;
    private readonly PokerRoundTranscript _transcript;

    // The wire the table is told on: the host's, one for every round of it.
    private readonly TableWireKind _wire;

    // What the deal made happen, for Begin to tell once. Empty in every round after it.
    private readonly ImmutableArray<RoundEvent> _toBegin;

    // The clock this round asked for last: a step that ends a turn asks for a new one, so a clock of before names no turn of now.
    private readonly long _clock;

    private PokerRound(ImmutableArray<DealtSeat> seats, PokerRoundState state, PokerRoundTranscript transcript, ImmutableArray<RoundEvent> toBegin, long clock, TableWireKind wire)
    {
        _seats = seats;
        _state = state;
        _transcript = transcript;
        _toBegin = toBegin;
        _clock = clock;
        _wire = wire;
    }

    /// <summary>The round of a deal: nothing of it is told yet.</summary>
    /// <param name="wire">The wire the table is told on: the host's (<see cref="TableWireKind"/>).</param>
    public static PokerRound Dealt(DealRequest request, RoundSetup setup, TableWireKind wire)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(setup);
        if (!setup.Deal.Seats.SequenceEqual(request.Seats.Select(dealt => dealt.Seat)))
        {
            throw new ArgumentException("The cards were dealt to other seats than the request names.", nameof(setup));
        }

        var start = Round.Start(setup);
        return new PokerRound(request.Seats, start.State, new PokerRoundTranscript(setup), start.Events, clock: 0, wire);
    }

    public RoundStep Begin() =>
        _toBegin.IsEmpty ? new RoundStep.Unchanged() : Told(_state, _toBegin, _transcript, machineMoveFor: null);

    public RoundStep Handle(int seat, long command, JsonObject body)
    {
        if (!_toBegin.IsEmpty)
        {
            // Nothing of the deal was told yet: there is no move to make.
            return new RoundStep.Refused(PokerWords.NotBetting);
        }

        Move? move = command switch
        {
            PokerWire.Raise => Extra(body) is { } extra ? Move.Raise(extra) : null,
            PokerWire.Call => Move.Call,
            PokerWire.Fold => Move.Fold,
            PokerWire.Check => Move.Check,
            _ => null,
        };
        if (move is not { } made)
        {
            return new RoundStep.Refused(command == PokerWire.Raise ? PokerWords.BadRaise : PokerWords.BadCommand);
        }

        var result = Round.Apply(_state, seat, made);
        return result.Refusal is { } refusal
            ? Refused(refusal)
            : Told(result.State, result.Events, _transcript.With(RecordedStep.Of(seat, made, byMachine: false)), machineMoveFor: null);
    }

    public RoundStep Elapsed(ClockToken token)
    {
        if (!_toBegin.IsEmpty || token.Value != _clock || _state.IsFinished)
        {
            return new RoundStep.Unchanged();
        }

        if (_state.Phase == RoundPhase.RunOut)
        {
            // Nobody can bet: the next street is turned — or, after the river, the hands are shown.
            var turned = Round.RunOut(_state);
            return Told(turned.State, turned.Events, _transcript.With(RecordedStep.RunningOut), machineMoveFor: null);
        }

        // The machine's move for the seat whose time ran out: told as any move is, and nothing public says a machine made
        // it — the frame counts it, and the record marks it.
        var seat = _state.TurnSeat ?? throw new InvalidOperationException("A round in its betting has a seat to act.");
        var move = Round.TimeoutMove(_state);
        var result = Round.Apply(_state, seat, move, byMachine: true);
        if (result.Refusal is { } refusal)
        {
            throw new InvalidOperationException($"The rules refused the move they make for a seat whose time ran out: {refusal}.");
        }

        return Told(result.State, result.Events, _transcript.With(RecordedStep.Of(seat, move, byMachine: true)), machineMoveFor: seat);
    }

    /// <summary>Never while the seat is dealt in: its chips are in the round, it keeps its place to the round's end, and the machine plays its turns.</summary>
    public bool MayLeave(int seat) => !_seats.Any(dealt => dealt.Seat == seat);

    public SeatFrame ViewOf(int seat, TableSnapshot table, TimeSpan clockLeft) =>
        new ResumeFrame(Round.ViewOf(_state, seat), _seats, table, PokerClock.BarLeft(clockLeft));

    /// <summary>The record so far: the deal, every hand in it, and every move made until now (as the settlement will write it).</summary>
    public RoundRecord RecordSoFar() =>
        new(PokerRoundTranscript.Format, _transcript.Encode());

    /// <summary>The round as everybody sees it, for a seat that watches: none before the deal is told, nor once it is over.</summary>
    public TableFrame? WatchOf(long watcherId, TableSnapshot table, TimeSpan clockLeft) =>
        _toBegin.IsEmpty && !_state.IsFinished ? new WatchFrame(Round.PublicOf(_state), _seats, table, PokerClock.BarLeft(clockLeft)) : null;

    /// <summary>
    /// The round after a step that ends a turn — the deal, a move, a street turned — and what the table tells of it: for each
    /// thing the rules say happened, exactly the frames the contract writes for it, in the rules' order.
    /// </summary>
    private RoundStep.Moved Told(PokerRoundState state, ImmutableArray<RoundEvent> events, PokerRoundTranscript transcript, int? machineMoveFor)
    {
        var next = new PokerRound(_seats, state, transcript, toBegin: [], _clock + 1, _wire);
        var tell = ImmutableArray.CreateBuilder<Narration>();
        RoundEnd? end = null;

        // The client's animation of what this step deals, before the turn it gives can start (docs/HOP-DONG-POKER.md §10).
        var animation = TimeSpan.Zero;
        foreach (var happened in events)
        {
            switch (happened)
            {
                case RoundDealt deal:
                    // To each seat its own hole, from its own view of the round: nobody is told another's. The seats that
                    // only watch get the deal with no card — a snapshot would make their pages buy in again (probe L7) —
                    // and of the deal's event only its seat numbers: the event holds every hole.
                    foreach (var dealt in state.Seats)
                    {
                        tell.Add(new Narration.Private(new DealFrame(Round.ViewOf(state, dealt.Seat), _seats, _wire)));
                    }

                    tell.Add(new Narration.Undealt(new UndealtFrame(_seats, new DealMarks(deal.Button, deal.SmallBlindSeat, deal.BigBlindSeat, deal.TurnSeat), _wire)));
                    animation = PokerClock.DealAnimation(_seats.Length);
                    break;
                case SeatActed acted:
                    tell.Add(new Narration.Public(new ActedFrame(acted, _seats)));
                    break;
                case StreetDealt street:
                    tell.Add(new Narration.Public(new StreetFrame(street, _seats, _wire)));
                    animation = PokerClock.StreetAnimation(street.Street);
                    break;
                case RoundFinished finished:
                    // No frame for the move that ends the round: the 752 tells it, after the settlement.
                    end = End(finished, transcript);
                    break;
                default:
                    throw new InvalidOperationException($"The rules told of {happened.GetType().Name}, and no frame is written for it here.");
            }
        }

        if (end is not null)
        {
            return new RoundStep.Moved(next, tell.ToImmutable(), new ClockRequest.None(), machineMoveFor, end);
        }

        ClockRequest clock = state.Phase == RoundPhase.RunOut
            ? new ClockRequest.For(Seat: null, animation + PokerClock.RunOutStreet, new ClockToken(next._clock))
            : new ClockRequest.For(state.TurnSeat ?? throw new InvalidOperationException("A round in its betting has a seat to act."), animation + PokerClock.Turn, new ClockToken(next._clock));
        return new RoundStep.Moved(next, tell.ToImmutable(), clock, machineMoveFor, Finished: null);
    }

    /// <summary>
    /// The end of the round as the table settles it: the rules' outcome — a net and a rake for every seat, the rake's base
    /// (what the winners took from the others) —, how long the result is shown, the record, and the button the next round's
    /// passes on from.
    /// </summary>
    private RoundEnd End(RoundFinished finished, PokerRoundTranscript transcript)
    {
        var outcome = finished.Outcome;
        return new RoundEnd(
            [.. outcome.Seats.Select(seat => new Tables.SeatResult(seat.Seat, seat.Net, seat.RakePaid))],
            outcome.Collected,
            outcome.Rake,
            PokerClock.ResultPhase,
            new RoundRecord(PokerRoundTranscript.Format, transcript.Encode()),
            new PokerMemory(_state.Setup.Button),
            new PokerResult(finished, _seats, _wire));
    }

    private static RoundStep.Refused Refused(MoveRefusal refusal) => new(refusal switch
    {
        MoveRefusal.NotYourTurn => PokerWords.NotYourTurn,
        MoveRefusal.NoBetting => PokerWords.NotBetting,
        MoveRefusal.MustCallOrFold => PokerWords.MustCallOrFold,
        MoveRefusal.CannotRaise or MoveRefusal.RaiseOutOfRange => PokerWords.BadRaise,
        MoveRefusal.Folded => PokerWords.Folded,
        _ => PokerWords.BadCommand,
    });

    /// <summary><c>b</c> of a 757 as a player sent it — what it raises ABOVE the call (docs/HOP-DONG-POKER.md §7.4) — or null for anything that is not a whole number above 0. Its range is the rules' to judge.</summary>
    private static long? Extra(JsonObject? body) =>
        body is not null && FrameValues.TryInteger(body["b"], out var extra) && extra > 0 ? extra : null;
}
