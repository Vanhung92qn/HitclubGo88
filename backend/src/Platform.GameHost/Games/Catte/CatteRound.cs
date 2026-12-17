using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.Catte;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol.Catte;
using Platform.Protocol.Tables;
using SeatResult = Platform.GameHost.Tables.SeatResult;

namespace Platform.GameHost.Games.Catte;

/// <summary>
/// ONE round of Catte at a table, as a value (docs/THIET-KE-P6.md §5.1, §5.4; docs/cong/go88/HOP-DONG-CATTE.md): the rules' state of
/// the round, what was played so far, and the clock it last asked for. A step gives the round after it and never changes this one.
/// </summary>
/// <remarks>
/// <para><b>Every hand of the round is here and nowhere else</b> — the state and the transcript are private fields. What leaves is a
/// frame: a seat's own, built from that seat's <see cref="RoundView"/>; or a public one, built from what the rules say happened in the
/// open — a card played face up, that a card was laid face down, the end — and, once the round is over, its outcome and its record.
/// This file reads no hand; it asks the rules about its own state only (CattePlugInTests).</para>
/// <para><b>Rule events to frames</b> (<see cref="Told"/>; contract §5-§7): the deal is a 1800 to each seat with its cards, one
/// without to every page not dealt in, and the first 1802 to all; a card face up is a 1802 to all; a card face down a 1802 to all
/// but its seat, and to its seat one with the card (<c>iGC</c>). The card that ends the round is told too, then the end: the table
/// tells its 1801 after the settlement. An instant win tells nothing before it (no 1800: its 1801 deals the hands, contract Q11).</para>
/// <para><b>One clock a turn</b>: every card passes the turn, and the next seat's clock starts with the 1802 that gives it. When it
/// runs out the machine plays for the seat (<c>Round.TimeoutMove</c>) and the frame counts one machine turn.</para>
/// <para><b>Total.</b> <see cref="Handle"/> answers anything a player sends with a refusal in the contract's words or with a move:
/// the body is read by <see cref="Code"/>, and every judgement after it is the rules', whose refusals are values.
/// <see cref="Begin"/> and <see cref="Elapsed"/> take no input of a player: the machine's move is one the rules always take, and a
/// settlement stays within the hold on every round (Games.Catte.Tests).</para>
/// <para><b>No snapshot for a page that only watches</b> (no <c>IWatchedRound</c>): the page of a seat not dealt in that comes in
/// while a round runs draws nothing of it — <c>gS</c> 4 without <c>re</c> says "Bàn đang chơi, xin vui lòng chờ!" and stops there
/// (CC:583-594), whatever the rows carry — so the table's plain snapshot is its frame (contract §8).</para>
/// </remarks>
internal sealed class CatteRound : ITableRound, IRecordedRound
{
    private readonly ImmutableArray<DealtSeat> _seats;
    private readonly long _stake;
    private readonly int _rakeBasisPoints;
    private readonly RoundState _state;
    private readonly RoundTranscript _transcript;

    // What the deal made happen, for Begin to tell once. Empty in every round after it.
    private readonly ImmutableArray<RoundEvent> _toBegin;

    // The clock this round asked for last: every step that goes on asks for a new one, so a clock of before names no turn of now.
    private readonly long _clock;

    private CatteRound(
        ImmutableArray<DealtSeat> seats, long stake, int rakeBasisPoints, RoundState state, RoundTranscript transcript, ImmutableArray<RoundEvent> toBegin, long clock)
    {
        _seats = seats;
        _stake = stake;
        _rakeBasisPoints = rakeBasisPoints;
        _state = state;
        _transcript = transcript;
        _toBegin = toBegin;
        _clock = clock;
    }

    /// <summary>The round of a deal: nothing of it is told yet.</summary>
    public static CatteRound Dealt(DealRequest request, Deal deal, int rakeBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(deal);
        if (!deal.Hands.Select(hand => hand.Seat).SequenceEqual(request.Seats.Select(dealt => dealt.Seat)))
        {
            throw new ArgumentException("The cards were dealt to other seats than the request names.", nameof(deal));
        }

        var start = Round.Start(deal);
        return new CatteRound(request.Seats, request.Stake, rakeBasisPoints, start.State, new RoundTranscript(deal), start.Events, clock: 0);
    }

    public RoundStep Begin() =>
        _toBegin.IsEmpty ? new RoundStep.Unchanged() : Told(_state, _toBegin, _transcript, machineMoveFor: null, CatteClock.FirstTurn);

    public RoundStep Handle(int seat, long command, JsonObject body)
    {
        if (!_toBegin.IsEmpty)
        {
            // Nothing of the deal was told yet: there is no move to make.
            return new RoundStep.Refused(CatteWords.NotYourTurn);
        }

        if (command is not (CatteWire.PlayUp or CatteWire.PlayDown) || Code(body) is not { } code || Round.CardOf(code) is not { } card)
        {
            return new RoundStep.Refused(CatteWords.BadCard);
        }

        var move = command == CatteWire.PlayUp ? Move.Up(card) : Move.Down(card);
        var result = Round.Apply(_state, seat, move);
        if (result.Refusal is { } refusal)
        {
            return Refused(refusal, _state);
        }

        return Told(result.State, result.Events, _transcript.With(seat, move, byMachine: false), machineMoveFor: null, CatteClock.Turn);
    }

    public RoundStep Elapsed(ClockToken token)
    {
        if (!_toBegin.IsEmpty || token.Value != _clock || _state.TurnSeat is not { } seat)
        {
            return new RoundStep.Unchanged();
        }

        // The machine plays for the seat whose time ran out: one card, the move the rules give (Round.TimeoutMove). Nothing public says
        // a machine made it: the frame counts the turn, and the record marks the move.
        var move = Round.TimeoutMove(_state);
        var result = Round.Apply(_state, seat, move);
        if (result.Refusal is { } refusal)
        {
            throw new InvalidOperationException($"The rules refused the move they make for a seat whose time ran out: {move}, {refusal}.");
        }

        return Told(result.State, result.Events, _transcript.With(seat, move, byMachine: true), machineMoveFor: seat, CatteClock.Turn);
    }

    /// <summary>Never while the seat is dealt in: it keeps its place to the round's end, and the machine plays its turns.</summary>
    public bool MayLeave(int seat) => !IsDealt(seat);

    public SeatFrame ViewOf(int seat, TableSnapshot table, TimeSpan clockLeft) =>
        new ResumeFrame(Round.ViewOf(_state, seat), _seats, table, clockLeft);

    /// <summary>The record so far: the deal, every hand in it, and every card played until now (as the settlement will write it).</summary>
    public RoundRecord RecordSoFar() =>
        new(RoundTranscript.Format, _transcript.Encode());

    /// <summary>
    /// The round after a step, and what the table tells of it: for each thing the rules say happened, exactly the frames the contract
    /// writes for it, in the rules' order, built from the state the step left.
    /// </summary>
    /// <param name="turn">The clock of the turn that begins.</param>
    private RoundStep.Moved Told(RoundState state, ImmutableArray<RoundEvent> events, RoundTranscript transcript, int? machineMoveFor, TimeSpan turn)
    {
        var tell = ImmutableArray.CreateBuilder<Narration>();
        RoundEnd? end = null;
        foreach (var happened in events)
        {
            switch (happened)
            {
                case RoundStarted started:
                    // To each seat its own hand, from its own view of the round: nobody is told another's. To every page not dealt in,
                    // no card; then to everybody who leads.
                    foreach (var dealt in state.Seats)
                    {
                        tell.Add(new Narration.Private(new DealFrame(Round.ViewOf(state, dealt.Seat), _seats)));
                    }

                    tell.Add(new Narration.Undealt(new UndealtDealFrame(_seats)));
                    tell.Add(new Narration.Public(new FirstTurnFrame(Player(started.FirstSeat))));
                    break;
                case CardPlayed played when played.Shown is not null:
                    tell.Add(new Narration.Public(new TurnFrame(played, _seats)));
                    break;
                case CardPlayed played:
                    // A card face down: that a card was laid to everybody else; the card to its seat alone, from its own view.
                    tell.Add(new Narration.AllExcept(played.Seat, new TurnFrame(played, _seats)));
                    tell.Add(new Narration.Private(new FolderTurnFrame(Round.ViewOf(state, played.Seat), _seats)));
                    break;
                case RoundFinished finished:
                    end = End(finished, transcript);
                    break;
                default:
                    throw new InvalidOperationException($"The rules told of {happened.GetType().Name}, and no frame is written for it.");
            }
        }

        if (end is not null)
        {
            return new RoundStep.Moved(Next(state, transcript, _clock + 1), tell.ToImmutable(), new ClockRequest.None(), machineMoveFor, end);
        }

        var toAct = state.TurnSeat ?? throw new InvalidOperationException("A round that goes on has a seat to play.");
        var next = Next(state, transcript, _clock + 1);
        return new RoundStep.Moved(next, tell.ToImmutable(), new ClockRequest.For(toAct, turn, new ClockToken(next._clock)), machineMoveFor, Finished: null);
    }

    private CatteRound Next(RoundState state, RoundTranscript transcript, long clock) =>
        new(_seats, _stake, _rakeBasisPoints, state, transcript, toBegin: [], clock);

    /// <summary>
    /// The end of the round as the table settles it: the rules' settlement of the outcome — a net for every seat, the rake the winner
    /// pays and the base it was taken from —, how long the result is shown, the record, and the player the table remembers as the last
    /// winner.
    /// </summary>
    private RoundEnd End(RoundFinished finished, RoundTranscript transcript)
    {
        var settled = Settlement.Settle(finished.Outcome, _stake, _rakeBasisPoints);
        return new RoundEnd(
            [.. settled.Seats.Select(seat => new SeatResult(seat.Seat, seat.Net, seat.RakePaid))],
            settled.Collected,
            settled.Rake,
            ResultPhaseOf(finished.Outcome),
            new RoundRecord(RoundTranscript.Format, transcript.Encode()),
            new LastWinner(Player(finished.Outcome.WinnerSeat)),
            new CatteResult(finished, _seats));
    }

    /// <summary>How long the result shows (contract §13): each way a round ends has the page's own time for it.</summary>
    private static TimeSpan ResultPhaseOf(RoundOutcome outcome) => outcome.Ending switch
    {
        RoundEnding.InstantWin => CatteClock.InstantWinResultPhase,
        RoundEnding.LastStanding => CatteClock.LastStandingResultPhase,
        RoundEnding.Showdown => CatteClock.ShowdownResultPhase(outcome.Seats.Count(seat => !seat.ShutOut)),
        _ => throw new InvalidOperationException($"No result phase for a round that ended {outcome.Ending}."),
    };

    /// <summary>The contract's words for a refused card (§10): face down where it may not go is told apart by the round it was tried in.</summary>
    private static RoundStep.Refused Refused(MoveRefusal refusal, RoundState state) => new(refusal switch
    {
        MoveRefusal.RoundOver => CatteWords.RoundOver,
        MoveRefusal.NotYourTurn => CatteWords.NotYourTurn,
        MoveRefusal.MustBeat => CatteWords.MustBeat,
        MoveRefusal.MustPlayFaceUp => state.RoundNumber == Round.ShowRound ? CatteWords.NoFoldInShowRound : CatteWords.NoFoldToLead,
        _ => CatteWords.BadCard,
    });

    /// <summary>
    /// <c>cs</c> of a 1803 or a 1804 as a player sent it — an array of ONE whole number (CatteRequest.ts:28-41: <c>cs:[t]</c>) — or null
    /// for anything else. Whether it is a card, and held, is the rules' to say.
    /// </summary>
    private static long? Code(JsonObject? body) =>
        body is not null && body["cs"] is JsonArray { Count: 1 } sent && FrameValues.TryInteger(sent[0], out var code) ? code : null;

    private bool IsDealt(int seat)
    {
        foreach (var dealt in _seats)
        {
            if (dealt.Seat == seat)
            {
                return true;
            }
        }

        return false;
    }

    private long Player(int seat) => CatteWireValues.Player(_seats, seat);
}
