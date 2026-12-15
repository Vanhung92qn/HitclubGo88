using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.Lieng;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol.Lieng;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.Lieng;

/// <summary>
/// ONE round of Liêng at a table, as a value (docs/THIET-KE-LIENG.md §4): the rules' state of the round, what was done so
/// far, and the clock it last asked for. A step gives the round after it and never changes this one.
/// </summary>
/// <remarks>
/// <para><b>Every hand of the round is here and nowhere else.</b> The state and the transcript are private fields: the
/// table holds an <see cref="ITableRound"/> and has no member to read a card through. What leaves is a frame — a seat's
/// own, built from that seat's <see cref="RoundView"/>; or a public one, built from what the rules say happened — and,
/// once the round is over, its outcome (which holds only the hands its end made public) and its record.</para>
/// <para><b>Rule events to frames, one to one</b> (docs/HOP-DONG-LIENG.md §7): the deal is a 700 to each seat dealt in
/// with its cards, and a 700 with none to the seats that only watch; the end of the squeeze a 701 without <c>fP</c>; a
/// bet a 701 with it; cards shown a 709; the end the round's <see cref="RoundEnd"/>, whose 702 the table tells after the
/// settlement. A bet is never echoed: its 701 is the answer.</para>
/// <para><b>Two clocks.</b> The squeeze is a clock of the whole table (the deal animation, the client's 8 s, a margin),
/// whose end opens the betting; a turn is a clock of the seat in turn, whose end is the machine's move for it — a check
/// when it has the table's bet, a fold otherwise (L5). A card shown changes no turn: its step keeps the clock that runs,
/// so showing never lengthens a turn or the squeeze.</para>
/// <para><b>Total.</b> <see cref="Handle"/> answers anything a player sends with a refusal or a move: a body is read by
/// <see cref="Extra"/> and <see cref="ShownCodes"/>, which take a whole number and an array of one or two card codes and
/// nothing else, and every judgement after them is the rules', whose refusals are values. <see cref="Begin"/> and
/// <see cref="Elapsed"/> take no input of a player: the opening of the betting and the machine's move are moves the
/// rules always take, and the settlement of the outcome they give never takes a seat below zero chips
/// (Games.Lieng.Tests.RoundPropertyTests).</para>
/// <para><b>The generation-B wire's echoes</b> (docs/cong/go88/HOP-DONG-LIENG.md §10.1-§10.2, L-L1). Its page, with an automatic box on,
/// sends one bet twice in a row (705 705, 706 706, 710 710) when a 701 gives it the turn. On that wire alone, two refusals of the
/// second copy are answered with nothing instead of a popup: "not your turn" to a seat whose own bet was taken since it was last
/// given the turn (R1, <see cref="_echoSeats"/>), and a call with nothing to call from the seat in turn (R2) — which Sunwin's wire
/// takes as a check, and which would there spend the turn the betting round after the one the first copy closed opens at that seat.
/// Every other refusal is told, and on Sunwin's wire every refusal is.</para>
/// </remarks>
internal sealed class LiengRound : ITableRound, IWatchedRound, IRecordedRound
{
    private readonly ImmutableArray<DealtSeat> _seats;
    private readonly LiengRoundState _state;
    private readonly LiengRoundTranscript _transcript;

    // What the deal made happen, for Begin to tell once. Empty in every round after it.
    private readonly ImmutableArray<RoundEvent> _toBegin;

    // The clock this round asked for last: a step that ends a turn asks for a new one, so a clock of before names no turn of now.
    private readonly long _clock;

    // The wire the table is told on: the host's, one for all its tables.
    private readonly TableWireKind _wire;

    // R1's mark (docs/cong/go88/HOP-DONG-LIENG.md §10.2): the seats whose own bet — a 704, 705, 706 or 710 the rules took, never the
    // machine's move — was taken since they were last given the turn, so that a "not your turn" to one of them is the second copy
    // of that bet. The table's state in memory alone: not in the record, the database or any frame; empty at the deal.
    private readonly ImmutableHashSet<int> _echoSeats;

    private LiengRound(
        ImmutableArray<DealtSeat> seats,
        LiengRoundState state,
        LiengRoundTranscript transcript,
        ImmutableArray<RoundEvent> toBegin,
        long clock,
        TableWireKind wire,
        ImmutableHashSet<int> echoSeats)
    {
        _seats = seats;
        _state = state;
        _transcript = transcript;
        _toBegin = toBegin;
        _clock = clock;
        _wire = wire;
        _echoSeats = echoSeats;
    }

    /// <summary>The round of a deal: nothing of it is told yet.</summary>
    /// <param name="wire">The wire the table is told on: the host's (<see cref="TableWireKind"/>).</param>
    public static LiengRound Dealt(DealRequest request, RoundSetup setup, TableWireKind wire)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(setup);
        if (!setup.Deal.Seats.SequenceEqual(request.Seats.Select(dealt => dealt.Seat)))
        {
            throw new ArgumentException("The cards were dealt to other seats than the request names.", nameof(setup));
        }

        var start = Round.Start(setup);
        return new LiengRound(request.Seats, start.State, new LiengRoundTranscript(setup), start.Events, clock: 0, wire, echoSeats: []);
    }

    // R1 and R2 answer the generation-B page's echoes; Sunwin's wire tells every refusal.
    private bool DropsEchoes => _wire == TableWireKind.GenerationB;

    public RoundStep Begin() =>
        _toBegin.IsEmpty ? new RoundStep.Unchanged() : Told(_state, _toBegin, _transcript, machineMoveFor: null, _echoSeats);

    public RoundStep Handle(int seat, long command, JsonObject body)
    {
        if (!_toBegin.IsEmpty)
        {
            // Nothing of the deal was told yet: there is no move to make.
            return new RoundStep.Refused(LiengWords.Squeezing);
        }

        if (command == LiengWire.Show)
        {
            var shown = Round.Show(_state, seat, ShownCodes(body));
            if (shown.Refusal is { } notShown)
            {
                return Refused(notShown);
            }

            // A card shown changes no bet and no turn: the clock that runs keeps running, under its own token.
            var showing = Assert<CardsShown>(shown.Events);
            return new RoundStep.Moved(
                new LiengRound(_seats, shown.State, _transcript.With(RecordedStep.Showing(seat, showing.Cards)), toBegin: [], _clock, _wire, _echoSeats),
                [new Narration.Public(new ShownFrame(showing, _seats))],
                new ClockRequest.Keep(),
                MachineMoveFor: null,
                Finished: null);
        }

        Move? move = command switch
        {
            LiengWire.Raise => Extra(body) is { } extra ? Move.Raise(extra) : null,
            LiengWire.Call => Move.Call,
            LiengWire.Fold => Move.Fold,
            LiengWire.Check => Move.Check,
            _ => null,
        };
        if (move is not { } made)
        {
            return new RoundStep.Refused(command == LiengWire.Raise ? LiengWords.BadRaise : LiengWords.BadCommand);
        }

        if (DropsEchoes && made.Kind == MoveKind.Call && _state.TurnSeat == seat && _state.SeatOf(seat).Bet == _state.MaxBet)
        {
            // R2: a call with nothing to call is the second copy of a bet that closed a betting round, the next one opening at this
            // seat — the page never sends one itself (its Call is hidden then). Nothing changes: the turn and its clock stay.
            return new RoundStep.Unchanged();
        }

        var result = Round.Apply(_state, seat, made);
        if (result.Refusal is { } refusal)
        {
            // R1: the second copy of a bet already taken — the turn has gone on, or the seat folded. Nothing to tell.
            return DropsEchoes && refusal == MoveRefusal.NotYourTurn && _echoSeats.Contains(seat)
                ? new RoundStep.Unchanged()
                : Refused(refusal);
        }

        return Told(result.State, result.Events, _transcript.With(RecordedStep.Of(seat, made, byMachine: false)), machineMoveFor: null, _echoSeats.Add(seat));
    }

    public RoundStep Elapsed(ClockToken token)
    {
        if (!_toBegin.IsEmpty || token.Value != _clock || _state.IsFinished)
        {
            return new RoundStep.Unchanged();
        }

        if (_state.Phase == RoundPhase.Squeeze)
        {
            // The squeeze is over: the betting opens — or, when nobody can bet, the hands are shown at once.
            var opened = Round.OpenBetting(_state);
            return Told(opened.State, opened.Events, _transcript.With(RecordedStep.Opening), machineMoveFor: null, _echoSeats);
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

        // The machine's move marks no seat (R1): a late command of the seat it played for is told "not your turn".
        return Told(result.State, result.Events, _transcript.With(RecordedStep.Of(seat, move, byMachine: true)), machineMoveFor: seat, _echoSeats);
    }

    /// <summary>Never while the seat is dealt in: its chips are in the round, it keeps its place to the round's end, and the machine plays its turns.</summary>
    public bool MayLeave(int seat) => !_seats.Any(dealt => dealt.Seat == seat);

    public SeatFrame ViewOf(int seat, TableSnapshot table, TimeSpan clockLeft) =>
        new ResumeFrame(Round.ViewOf(_state, seat), _seats, table, LiengClock.BarLeft(clockLeft));

    /// <summary>The record so far: the deal, every hand in it, and every move made until now (as the settlement will write it).</summary>
    public RoundRecord RecordSoFar() =>
        new(LiengRoundTranscript.Format, _transcript.Encode());

    /// <summary>The round as everybody sees it, for a seat that watches: none before the deal is told, nor once it is over.</summary>
    public TableFrame? WatchOf(long watcherId, TableSnapshot table, TimeSpan clockLeft) =>
        _toBegin.IsEmpty && !_state.IsFinished ? new WatchFrame(Round.PublicOf(_state), _seats, table, LiengClock.BarLeft(clockLeft)) : null;

    /// <summary>
    /// The round after a step that ends a turn — the deal, the end of the squeeze, a bet — and what the table tells of it:
    /// for each thing the rules say happened, exactly the frames the contract writes for it, in the rules' order. The seat the
    /// step gives the turn to loses R1's mark (<paramref name="echoSeats"/>): what it sends from now on answers this turn.
    /// </summary>
    private RoundStep.Moved Told(LiengRoundState state, ImmutableArray<RoundEvent> events, LiengRoundTranscript transcript, int? machineMoveFor, ImmutableHashSet<int> echoSeats)
    {
        var next = new LiengRound(_seats, state, transcript, toBegin: [], _clock + 1, _wire, state.TurnSeat is { } given ? echoSeats.Remove(given) : echoSeats);
        var tell = ImmutableArray.CreateBuilder<Narration>();
        RoundEnd? end = null;
        foreach (var happened in events)
        {
            switch (happened)
            {
                case RoundDealt:
                    // To each seat its own hand, from its own view of the round: nobody is told another's. The seats that
                    // only watch get the deal with no card — a snapshot would make their pages buy in again (probe L7).
                    foreach (var dealt in state.Seats)
                    {
                        tell.Add(new Narration.Private(new DealFrame(Round.ViewOf(state, dealt.Seat), _seats, _wire)));
                    }

                    tell.Add(new Narration.Undealt(new UndealtFrame(_seats, _wire)));
                    break;
                case BettingOpened { TurnSeat: null } nobody:
                    // Nobody can bet: the round ends in this same step, and its 702 shows the hands. The generation-B page turns its
                    // own cards up only on a 701 without fP: that wire is told a bare one first (L-L3); Sunwin's page needs none.
                    if (_wire == TableWireKind.GenerationB)
                    {
                        tell.Add(new Narration.Public(new NobodyBetsFrame(nobody)));
                    }

                    break;
                case BettingOpened opened:
                    tell.Add(new Narration.Public(new BettingOpenedFrame(opened, _seats)));
                    break;
                case SeatActed acted:
                    tell.Add(new Narration.Public(new ActedFrame(acted, _seats)));
                    break;
                case RoundFinished finished:
                    // No 701 for the move that ends the round: the 702 tells it, after the settlement.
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

        ClockRequest clock = state.Phase == RoundPhase.Squeeze
            ? new ClockRequest.For(Seat: null, LiengClock.SqueezePhase, new ClockToken(next._clock))
            : new ClockRequest.For(state.TurnSeat ?? throw new InvalidOperationException("A round in its betting has a seat to act."), LiengClock.Turn, new ClockToken(next._clock));
        return new RoundStep.Moved(next, tell.ToImmutable(), clock, machineMoveFor, Finished: null);
    }

    /// <summary>
    /// The end of the round as the table settles it: the rules' outcome — a net and a rake for every seat, the rake's base
    /// (what the winners took from the others) —, how long the result is shown, the record, and the seat the next round's
    /// first bettor comes after.
    /// </summary>
    private RoundEnd End(RoundFinished finished, LiengRoundTranscript transcript)
    {
        var outcome = finished.Outcome;
        return new RoundEnd(
            [.. outcome.Seats.Select(seat => new Tables.SeatResult(seat.Seat, seat.Net, seat.RakePaid))],
            outcome.Collected,
            outcome.Rake,
            LiengClock.ResultPhase,
            new RoundRecord(LiengRoundTranscript.Format, transcript.Encode()),
            new LiengMemory(outcome.Winner),
            new LiengResult(finished, _seats, _wire));
    }

    private static RoundStep.Refused Refused(MoveRefusal refusal) => new(refusal switch
    {
        MoveRefusal.NotYourTurn => LiengWords.NotYourTurn,
        MoveRefusal.BettingNotOpen => LiengWords.Squeezing,
        MoveRefusal.MustCallOrFold => LiengWords.MustCallOrFold,
        MoveRefusal.CannotRaise or MoveRefusal.RaiseOutOfRange => LiengWords.BadRaise,
        MoveRefusal.TooManyShown => LiengWords.TooManyShown,
        MoveRefusal.NoCards or MoveRefusal.UnknownCard or MoveRefusal.RepeatedCard or MoveRefusal.CardNotHeld or MoveRefusal.AlreadyShown => LiengWords.BadShow,
        MoveRefusal.Folded => LiengWords.Folded,
        _ => LiengWords.BadCommand,
    });

    /// <summary><c>b</c> of a 704 as a player sent it — what it raises ABOVE the call (docs/HOP-DONG-LIENG.md §7.4) — or null for anything that is not a whole number above 0. Its range is the rules' to judge.</summary>
    private static long? Extra(JsonObject? body) =>
        body is not null && FrameValues.TryInteger(body["b"], out var extra) && extra > 0 ? extra : null;

    /// <summary>
    /// <c>cs</c> of a 709 as a player sent it, or null for anything that is not an array of one or two whole numbers from 0
    /// to 51 (docs/HOP-DONG-LIENG.md §7.5). Whether the seat holds them, showed them before or showed two already is the
    /// rules' to say (<c>Round.Show</c>).
    /// </summary>
    private static int[]? ShownCodes(JsonObject? body)
    {
        if (body is null || body["cs"] is not JsonArray { Count: >= 1 and <= Round.MostShown } sent)
        {
            return null;
        }

        var codes = new int[sent.Count];
        for (var i = 0; i < codes.Length; i++)
        {
            if (!FrameValues.TryInteger(sent[i], out var code) || code is < 0 or >= Card.DeckSize)
            {
                return null;
            }

            codes[i] = (int)code;
        }

        return codes;
    }

    private static T Assert<T>(ImmutableArray<RoundEvent> events)
        where T : RoundEvent =>
        events is [T only] ? only : throw new InvalidOperationException($"The rules told of {events.Length} events where one {typeof(T).Name} was due.");
}
