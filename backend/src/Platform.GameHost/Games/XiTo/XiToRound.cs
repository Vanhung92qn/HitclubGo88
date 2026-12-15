using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.XiTo;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.XiTo;

namespace Platform.GameHost.Games.XiTo;

/// <summary>
/// ONE round of Xì Tố at a table, as a value (docs/THIET-KE-XI-TO.md §4): the rules' state of the round, what was done so
/// far, and the clock it last asked for. A step gives the round after it and never changes this one.
/// </summary>
/// <remarks>
/// <para><b>Every card of the round is here and nowhere else</b> — the hole cards, and the cards of the streets not yet
/// played. The state and the transcript are private fields: the table holds an <see cref="ITableRound"/> and has no member
/// to read a card through. What leaves is a frame — a seat's own, built from that seat's <see cref="RoundView"/>; or a
/// public one, built from what the rules say happened, which holds only cards face up — and, once the round is over, its
/// outcome (which holds only the hands its end made public) and its record.</para>
/// <para><b>Rule events to frames, one to one</b> (docs/HOP-DONG-XI-TO.md §4): the deal is an 801 to each seat dealt in
/// with its two cards, and an 801 with none to the seats that only watch; a seat's choice of its card is told to nobody;
/// the cards turned at once an 802; a bet an 803; a street's end an 803 with the new cards face up and the pots; the end
/// the round's <see cref="RoundEnd"/>, whose 804 the table tells after the settlement. A bet is never echoed.</para>
/// <para><b>Two clocks.</b> The choice of the cards is a clock of the whole table (the deal animation, the client's 10 s,
/// a margin), whose end turns the lower card up for every seat that has not chosen; a turn is a clock of the seat in turn,
/// whose end is the machine's move for it — a check when it has the street's bet, a fold otherwise. A choice that leaves
/// others to choose keeps the clock that runs.</para>
/// <para><b>Total.</b> <see cref="Handle"/> answers anything a player sends with a refusal or a move: a body is read by
/// <see cref="Extra"/> and <see cref="RevealCode"/>, which take a whole number and nothing else, and every judgement after
/// them is the rules', whose refusals are values. <see cref="Begin"/> and <see cref="Elapsed"/> take no input of a player:
/// the machine's choice and move are moves the rules always take (Games.XiTo.Tests.RoundPropertyTests).</para>
/// </remarks>
internal sealed class XiToRound : ITableRound, IWatchedRound, IRecordedRound
{
    private readonly ImmutableArray<DealtSeat> _seats;
    private readonly TableWireKind _wire;
    private readonly XiToRoundState _state;
    private readonly XiToRoundTranscript _transcript;

    // What the deal made happen, for Begin to tell once. Empty in every round after it.
    private readonly ImmutableArray<RoundEvent> _toBegin;

    // The clock this round asked for last: a step that ends a turn asks for a new one, so a clock of before names no turn of now.
    private readonly long _clock;

    private XiToRound(ImmutableArray<DealtSeat> seats, TableWireKind wire, XiToRoundState state, XiToRoundTranscript transcript, ImmutableArray<RoundEvent> toBegin, long clock)
    {
        _seats = seats;
        _wire = wire;
        _state = state;
        _transcript = transcript;
        _toBegin = toBegin;
        _clock = clock;
    }

    /// <summary>The round of a deal: nothing of it is told yet.</summary>
    /// <param name="wire">The wire its table is told on (<see cref="TableWireKind"/>): the host's. Only the frames differ.</param>
    public static XiToRound Dealt(DealRequest request, RoundSetup setup, TableWireKind wire)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(setup);
        if (!setup.Deal.SeatNumbers.SequenceEqual(request.Seats.Select(dealt => dealt.Seat)))
        {
            throw new ArgumentException("The cards were dealt to other seats than the request names.", nameof(setup));
        }

        var start = Round.Start(setup);
        return new XiToRound(request.Seats, wire, start.State, new XiToRoundTranscript(setup), start.Events, clock: 0);
    }

    public RoundStep Begin() =>
        _toBegin.IsEmpty ? new RoundStep.Unchanged() : Told(_state, _toBegin, _transcript, machineMoves: []);

    public RoundStep Handle(int seat, long command, JsonObject body)
    {
        if (!_toBegin.IsEmpty)
        {
            // Nothing of the deal was told yet: there is no move to make.
            return new RoundStep.Refused(XiToWords.Revealing);
        }

        if (command == XiToWire.Reveal)
        {
            if (RevealCode(body) is not { } code)
            {
                return new RoundStep.Refused(XiToWords.BadReveal);
            }

            var chosen = Round.Reveal(_state, seat, code);
            if (chosen.Refusal is { } notChosen)
            {
                return Refused(notChosen);
            }

            var transcript = _transcript.With(RecordedStep.Revealing(seat, chosen.State.SeatOf(seat).Revealed!.Value));
            if (chosen.Events is [RevealChosen])
            {
                // Others still choose: nobody is told anything, and the clock of the choice runs on under its own token.
                return new RoundStep.Moved(new XiToRound(_seats, _wire, chosen.State, transcript, toBegin: [], _clock), [], new ClockRequest.Keep(), MachineMoveFor: null, Finished: null);
            }

            return Told(chosen.State, chosen.Events, transcript, machineMoves: []);
        }

        Move? move = command switch
        {
            XiToWire.Raise => Extra(body) is { } extra ? Move.Raise(extra) : null,
            XiToWire.Call => Move.Call,
            XiToWire.Fold => Move.Fold,
            XiToWire.Check => Move.Check,
            _ => null,
        };
        if (move is not { } made)
        {
            return new RoundStep.Refused(command == XiToWire.Raise ? XiToWords.BadRaise : XiToWords.BadCommand);
        }

        var result = Round.Apply(_state, seat, made);
        return result.Refusal is { } refusal
            ? Refused(refusal)
            : Told(result.State, result.Events, _transcript.With(RecordedStep.Of(seat, made, byMachine: false)), machineMoves: []);
    }

    public RoundStep Elapsed(ClockToken token)
    {
        if (!_toBegin.IsEmpty || token.Value != _clock || _state.IsFinished)
        {
            return new RoundStep.Unchanged();
        }

        if (_state.Phase == RoundPhase.Reveal)
        {
            // The time to choose is over: the lower card goes up for every seat that did not choose, and the cards turn.
            var timedOut = Round.RevealTimeout(_state);
            var turned = timedOut.Events.OfType<CardsRevealed>().Single();
            return Told(timedOut.State, timedOut.Events, _transcript.With(RecordedStep.Timeout), [.. turned.Cards.Where(card => card.ByMachine).Select(card => card.Seat)]);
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

        return Told(result.State, result.Events, _transcript.With(RecordedStep.Of(seat, move, byMachine: true)), [seat]);
    }

    /// <summary>Never while the seat is dealt in: its chips are in the round, it keeps its place to the round's end, and the machine plays its turns.</summary>
    public bool MayLeave(int seat) => !_seats.Any(dealt => dealt.Seat == seat);

    public SeatFrame ViewOf(int seat, TableSnapshot table, TimeSpan clockLeft) =>
        new ResumeFrame(Round.ViewOf(_state, seat), _seats, table, XiToClock.BarLeft(clockLeft));

    /// <summary>The record so far: the deal, every hand in it, and every move made until now (as the settlement will write it).</summary>
    public RoundRecord RecordSoFar() =>
        new(XiToRoundTranscript.Format, _transcript.Encode());

    /// <summary>The round as everybody sees it, for a seat that watches: none before the deal is told, nor once it is over.</summary>
    public TableFrame? WatchOf(long watcherId, TableSnapshot table, TimeSpan clockLeft) =>
        _toBegin.IsEmpty && !_state.IsFinished ? new WatchFrame(Round.PublicOf(_state), _seats, table, XiToClock.BarLeft(clockLeft)) : null;

    /// <summary>
    /// The round after a step that ends a turn or a choice — the deal, the cards turned, a bet, a street's end — and what the
    /// table tells of it: for each thing the rules say happened, exactly the frames the contract writes for it, in order.
    /// </summary>
    /// <param name="machineMoves">The seats the machine moved for in this step, the first counted as the step's own.</param>
    private RoundStep.Moved Told(XiToRoundState state, ImmutableArray<RoundEvent> events, XiToRoundTranscript transcript, ImmutableArray<int> machineMoves)
    {
        var next = new XiToRound(_seats, _wire, state, transcript, toBegin: [], _clock + 1);
        var tell = ImmutableArray.CreateBuilder<Narration>();
        RoundEnd? end = null;
        var turn = XiToClock.Turn;
        foreach (var happened in events)
        {
            switch (happened)
            {
                case RoundDealt:
                    // To each seat its own two cards, from its own view of the round: nobody is told another's. The seats
                    // that only watch get the deal with no card — a snapshot would make their pages buy in again.
                    foreach (var dealt in state.Seats)
                    {
                        tell.Add(new Narration.Private(new DealFrame(Round.ViewOf(state, dealt.Seat), _seats)));
                    }

                    tell.Add(new Narration.Undealt(new UndealtFrame(_seats)));
                    break;
                case RevealChosen:
                    // A choice is nobody's business until every seat chose: the 802 that follows in this step tells them all.
                    break;
                case CardsRevealed turned:
                    tell.Add(new Narration.Public(new CardsRevealedFrame(turned, _seats)));
                    break;
                case SeatActed acted:
                    tell.Add(new Narration.Public(new ActedFrame(acted, _seats)));
                    break;
                case StreetDealt street:
                    tell.Add(new Narration.Public(new StreetFrame(street, _seats, _wire)));
                    turn = XiToClock.TurnAfterStreet;
                    break;
                case RoundFinished finished:
                    // No 803 for the move that ends the round: the 804 tells it, after the settlement.
                    end = End(finished, transcript);
                    break;
                default:
                    throw new InvalidOperationException($"The rules told of {happened.GetType().Name}, and no frame is written for it here.");
            }
        }

        int? machineMoveFor = machineMoves.IsEmpty ? null : machineMoves[0];
        if (end is not null)
        {
            return new RoundStep.Moved(next, tell.ToImmutable(), new ClockRequest.None(), machineMoveFor, end) { MachineMovesAlsoFor = machineMoves.IsEmpty ? [] : machineMoves[1..] };
        }

        ClockRequest clock = state.Phase == RoundPhase.Reveal
            ? new ClockRequest.For(Seat: null, XiToClock.RevealPhase, new ClockToken(next._clock))
            : new ClockRequest.For(state.TurnSeat ?? throw new InvalidOperationException("A round in its betting has a seat to act."), turn, new ClockToken(next._clock));
        return new RoundStep.Moved(next, tell.ToImmutable(), clock, machineMoveFor, Finished: null) { MachineMovesAlsoFor = machineMoves.IsEmpty ? [] : machineMoves[1..] };
    }

    /// <summary>
    /// The end of the round as the table settles it: the rules' outcome — a net and a rake for every seat, the rake's base
    /// (what the winners took from the others) —, how long the result is shown, the record. A table remembers nothing.
    /// </summary>
    private RoundEnd End(RoundFinished finished, XiToRoundTranscript transcript)
    {
        var outcome = finished.Outcome;
        return new RoundEnd(
            [.. outcome.Seats.Select(seat => new Tables.SeatResult(seat.Seat, seat.Net, seat.RakePaid))],
            outcome.Collected,
            outcome.Rake,
            XiToClock.ResultPhase,
            new RoundRecord(XiToRoundTranscript.Format, transcript.Encode()),
            Memory: null,
            new XiToResult(finished, _seats, _wire));
    }

    private static RoundStep.Refused Refused(MoveRefusal refusal) => new(refusal switch
    {
        MoveRefusal.NotYourTurn => XiToWords.NotYourTurn,
        MoveRefusal.Revealing => XiToWords.Revealing,
        MoveRefusal.MustCallOrFold => XiToWords.MustCallOrFold,
        MoveRefusal.CannotRaise or MoveRefusal.RaiseOutOfRange => XiToWords.BadRaise,
        MoveRefusal.NotRevealing or MoveRefusal.AlreadyRevealed or MoveRefusal.CardNotHeld => XiToWords.BadReveal,
        MoveRefusal.Folded => XiToWords.Folded,
        _ => XiToWords.BadCommand,
    });

    /// <summary><c>b</c> of an 808 as a player sent it — what it raises ABOVE the call (docs/HOP-DONG-XI-TO.md §4.4) — or null for anything that is not a whole number above 0. Its range is the rules' to judge.</summary>
    private static long? Extra(JsonObject? body) =>
        body is not null && FrameValues.TryInteger(body["b"], out var extra) && extra > 0 ? extra : null;

    /// <summary>
    /// <c>cs</c> of an 805 as a player sent it — ONE card code, a number (AloneXitoFullScreenGameView.ts:696-698) — or null
    /// for anything that is not a whole number. Whether it is one of the seat's two first cards is the rules' to say.
    /// </summary>
    private static long? RevealCode(JsonObject? body) =>
        body is not null && FrameValues.TryInteger(body["cs"], out var code) ? code : null;
}
