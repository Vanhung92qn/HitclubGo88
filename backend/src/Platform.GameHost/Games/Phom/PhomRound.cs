using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.Phom;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol.Phom;
using Platform.Protocol.Tables;
using SeatResult = Platform.GameHost.Tables.SeatResult;

namespace Platform.GameHost.Games.Phom;

/// <summary>
/// ONE round of Phỏm at a table, as a value (docs/THIET-KE-P6.md §5.1, §5.4; docs/HOP-DONG-PHOM.md): the rules' state of
/// the round, what was played so far, and the clock it last asked for. A step gives the round after it and never changes
/// this one.
/// </summary>
/// <remarks>
/// <para><b>Every hand of the round is here and nowhere else</b> — the state and the transcript are private fields. What
/// leaves is a frame: a seat's own, built from that seat's <see cref="RoundView"/>; or a public one, built from what the
/// rules say happened in the open (a discard, an eat, a lay, a send, the end) — and, once the round is over, its outcome
/// and its record. This file reads no hand; it asks the rules about its own state only (PhomPlugInTests).</para>
/// <para><b>Rule events to frames</b> (<see cref="Told"/>; docs/HOP-DONG-PHOM.md §5.3): the deal is an 850 to each seat; a
/// draw an 852 with the card to the drawer and without it to everybody else; an eat an 853 with the eater's suggestions in
/// its own frame; a lay an 854 with the layer's in its own; a send an 856 to all; a discard an 851, the eat button in the
/// frame of the seat to act alone; the end is the round's <see cref="RoundEnd"/>, whose 855 the table tells after the
/// settlement.</para>
/// <para><b>One clock a turn.</b> The client starts its bar when the turn changes, whatever the seat does in between
/// (AlonePhomFullScreenGameView.ts:466): a draw, an eat, a lay or a send keeps the running clock; a discard asks for the
/// next seat's. When it runs out the machine plays the REST of the turn — one move after the other until its discard —
/// and the frame counts one machine turn.</para>
/// <para><b>Total.</b> <see cref="Handle"/> answers anything a player sends with a refusal in the contract's words or with a
/// move: the body is read by <see cref="CodeList"/> and <see cref="Code"/>, and every judgement after it is the rules',
/// whose refusals are values. <see cref="Begin"/> and <see cref="Elapsed"/> take no input of a player: the machine's move
/// (<c>Round.TimeoutMove</c>) is a move the rules always take, and a settlement stays within the hold on every round
/// (Games.Phom.Tests).</para>
/// <para><b>Its wire</b> (<see cref="TableWireKind"/>): the host's, one for all its tables. On the generation-B wire an 853 shows the
/// eater's balance (<c>fP.m</c>), which the table gives the round before it begins (<see cref="IShownBalancesRound"/>): what the
/// seat's row of the table's snapshot shows, held here in memory for display alone — no record, no database, no other frame.</para>
/// </remarks>
internal sealed class PhomRound : ITableRound, IWatchedRound, IRecordedRound, IShownBalancesRound
{
    private readonly ImmutableArray<DealtSeat> _seats;
    private readonly long _stake;
    private readonly int _rakeBasisPoints;
    private readonly RoundState _state;
    private readonly RoundTranscript _transcript;
    private readonly TableWireKind _wire;

    // Each dealt seat's balance as the table's snapshot shows it, in the order of _seats; default until the table gives them.
    private readonly ImmutableArray<long> _shown;

    // What the deal made happen, for Begin to tell once. Empty in every round after it.
    private readonly ImmutableArray<RoundEvent> _toBegin;

    // The clock this round asked for last. A step that keeps the running clock keeps its number; a step that asks for a
    // new clock takes the next one, so a clock of before names no turn of now.
    private readonly long _clock;

    private PhomRound(
        ImmutableArray<DealtSeat> seats, long stake, int rakeBasisPoints, RoundState state, RoundTranscript transcript, ImmutableArray<RoundEvent> toBegin, long clock,
        TableWireKind wire, ImmutableArray<long> shown)
    {
        _seats = seats;
        _stake = stake;
        _rakeBasisPoints = rakeBasisPoints;
        _state = state;
        _transcript = transcript;
        _toBegin = toBegin;
        _clock = clock;
        _wire = wire;
        _shown = shown;
    }

    /// <summary>The round of a deal, played and settled under <paramref name="rules"/>, told on Sunwin's wire: nothing of it is told yet.</summary>
    public static PhomRound Dealt(DealRequest request, Deal deal, int rakeBasisPoints, PhomRuleSet rules) =>
        Dealt(request, deal, rakeBasisPoints, rules, TableWireKind.Sunwin);

    /// <summary>The round of a deal, played and settled under <paramref name="rules"/>, told on <paramref name="wire"/>: nothing of it is told yet.</summary>
    public static PhomRound Dealt(DealRequest request, Deal deal, int rakeBasisPoints, PhomRuleSet rules, TableWireKind wire)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(deal);
        if (!deal.Hands.Select(hand => hand.Seat).SequenceEqual(request.Seats.Select(dealt => dealt.Seat)))
        {
            throw new ArgumentException("The cards were dealt to other seats than the request names.", nameof(deal));
        }

        var start = Round.Start(deal, rules);
        return new PhomRound(request.Seats, request.Stake, rakeBasisPoints, start.State, new RoundTranscript(deal), start.Events, clock: 0, wire, shown: default);
    }

    /// <summary>
    /// This round, before it begins, with each dealt seat's balance as the table shows it (<see cref="IShownBalancesRound"/>): given
    /// once, one for every seat of the deal, none below zero.
    /// </summary>
    public ITableRound WithShownBalances(ImmutableArray<long> balances)
    {
        if (_toBegin.IsEmpty || !_shown.IsDefault)
        {
            throw new InvalidOperationException("A round is given its seats' balances once, before it begins.");
        }

        if (balances.IsDefault || balances.Length != _seats.Length || balances.Any(balance => balance < 0))
        {
            throw new ArgumentException("A balance from zero for every seat of the deal, in its order.", nameof(balances));
        }

        return new PhomRound(_seats, _stake, _rakeBasisPoints, _state, _transcript, _toBegin, _clock, _wire, balances);
    }

    public RoundStep Begin() =>
        _toBegin.IsEmpty ? new RoundStep.Unchanged() : Told([(_state, _toBegin)], _transcript, machineMoveFor: null, PhomClock.FirstTurn);

    public RoundStep Handle(int seat, long command, JsonObject body)
    {
        if (!_toBegin.IsEmpty)
        {
            // Nothing of the deal was told yet: there is no move to make.
            return Refused(command, MoveRefusal.MustTakeFirst);
        }

        Move move;
        switch (command)
        {
            case PhomWire.Draw:
                move = Move.Draw;
                break;
            case PhomWire.Eat:
                move = Move.Eat;
                break;
            case PhomWire.Declare:
                move = Move.Declare;
                break;
            case PhomWire.Lay or PhomWire.Send:
                if (CodeList(body) is not { } codes || Round.CardsOf(codes, out var cards) is not null)
                {
                    return Refused(command, MoveRefusal.UnknownCard);
                }

                move = command == PhomWire.Lay ? Move.Lay(cards) : Move.Send(cards);
                break;
            case PhomWire.Discard:
                if (Code(body) is not { } code)
                {
                    return Refused(command, MoveRefusal.UnknownCard);
                }

                move = Move.Discard(new Card(code));
                break;
            default:
                return Refused(command, MoveRefusal.UnknownCard);
        }

        var result = Round.Apply(_state, seat, move);
        if (result.Refusal is { } refusal)
        {
            return Refused(command, refusal);
        }

        return Told([(result.State, result.Events)], _transcript.With(seat, move, byMachine: false), machineMoveFor: null, PhomClock.Turn);
    }

    public RoundStep Elapsed(ClockToken token)
    {
        if (!_toBegin.IsEmpty || token.Value != _clock || _state.TurnSeat is not { } seat)
        {
            return new RoundStep.Unchanged();
        }

        // The machine plays the rest of the turn of the seat whose time ran out: one move after the other, as the rules
        // give them (Round.TimeoutMove), until it throws its card or the round is over. Nothing public says a machine made
        // them: the frame counts the turn, and the record marks every move.
        var steps = ImmutableArray.CreateBuilder<(RoundState, ImmutableArray<RoundEvent>)>();
        var state = _state;
        var transcript = _transcript;
        while (true)
        {
            var move = Round.TimeoutMove(state);
            var result = Round.Apply(state, seat, move);
            if (result.Refusal is { } refusal)
            {
                throw new InvalidOperationException($"The rules refused the move they make for a seat whose time ran out: {move}, {refusal}.");
            }

            transcript = transcript.With(seat, move, byMachine: true);
            steps.Add((result.State, result.Events));
            state = result.State;
            if (state.IsFinished || move.Kind == MoveKind.Discard)
            {
                break;
            }
        }

        return Told(steps.ToImmutable(), transcript, machineMoveFor: seat, PhomClock.Turn);
    }

    /// <summary>Never while the seat is dealt in: it keeps its place to the round's end, and the machine plays its turns.</summary>
    public bool MayLeave(int seat) => !IsDealt(seat);

    public SeatFrame ViewOf(int seat, TableSnapshot table, TimeSpan clockLeft) =>
        new ResumeFrame(Round.ViewOf(_state, seat), _seats, table, PhomClock.BarLeft(clockLeft));

    /// <summary>The record so far: the deal, every hand in it, and every move made until now (as the settlement will write it).</summary>
    public RoundRecord RecordSoFar() =>
        new(RoundTranscript.Format, _transcript.Encode());

    /// <summary>The round as everybody sees it, for a seat that watches: none before the deal is told, nor once it is over.</summary>
    public TableFrame? WatchOf(long watcherId, TableSnapshot table, TimeSpan clockLeft) =>
        _toBegin.IsEmpty && !_state.IsFinished && _state.TurnSeat is not null
            ? new WatchFrame(Round.PublicOf(_state), _seats, table, PhomClock.BarLeft(clockLeft), watcherId)
            : null;

    /// <summary>
    /// The round after a step, and what the table tells of it: for each thing the rules say happened, exactly the frames
    /// the contract writes for it, in the rules' order, each built from the state right after the move that made it.
    /// </summary>
    /// <param name="steps">The moves of the step: the state each left, and what the rules say it did.</param>
    /// <param name="turn">The clock of a turn that begins.</param>
    private RoundStep.Moved Told(ImmutableArray<(RoundState State, ImmutableArray<RoundEvent> Events)> steps, RoundTranscript transcript, int? machineMoveFor, TimeSpan turn)
    {
        var tell = ImmutableArray.CreateBuilder<Narration>();
        RoundEnd? end = null;
        var turnPassed = false;
        foreach (var (state, events) in steps)
        {
            foreach (var happened in events)
            {
                switch (happened)
                {
                    case RoundStarted started:
                        // To each seat its own hand, from its own view of the round: nobody is told another's.
                        foreach (var dealt in state.Seats)
                        {
                            tell.Add(new Narration.Private(new DealFrame(Round.ViewOf(state, dealt.Seat), _seats, started.MayDeclare.Contains(dealt.Seat))));
                        }

                        turnPassed = true;
                        break;
                    case CardDrawn drawn:
                        // The card to the drawer, from its own view; to everybody else that it drew.
                        tell.Add(new Narration.AllExcept(drawn.Seat, new DrawnFrame(Player(drawn.Seat), drawn.NoMeld)));
                        tell.Add(new Narration.Private(new DrawnToDrawerFrame(Round.ViewOf(state, drawn.Seat), _seats, drawn.NoMeld)));
                        break;
                    case CardEaten eaten:
                        var amount = checked(eaten.Eat.PriceInStakes * _stake);
                        var shown = EaterShown(eaten.Eat.EaterSeat);
                        tell.Add(new Narration.AllExcept(eaten.Eat.EaterSeat, new EatenFrame(eaten, _seats, amount, _wire, shown)));
                        tell.Add(new Narration.Private(new EatenToEaterFrame(Round.ViewOf(state, eaten.Eat.EaterSeat), _seats, amount, _wire, shown)));
                        break;
                    case MeldsLaid laid:
                        tell.Add(new Narration.AllExcept(laid.Seat, new LaidFrame(laid, _seats)));
                        tell.Add(new Narration.Private(new LaidToLayerFrame(Round.ViewOf(state, laid.Seat), _seats)));
                        break;
                    case CardsSent sent:
                        tell.Add(new Narration.Public(new SentFrame(sent, _seats)));
                        break;
                    case CardDiscarded discarded:
                        // The eat button in the frame of the seat to act alone.
                        tell.Add(new Narration.AllExcept(discarded.NextSeat, new TurnFrame(discarded, _seats, _wire)));
                        tell.Add(new Narration.Private(new TurnToNextFrame(Round.ViewOf(state, discarded.NextSeat), _seats, _wire)));
                        turnPassed = true;
                        break;
                    case RoundFinished finished:
                        // No 851 for the discard that ends the round: the 855 tells it, after the settlement.
                        end = End(finished, transcript);
                        break;
                    default:
                        throw new InvalidOperationException($"The rules told of {happened.GetType().Name}, and no frame is written for it.");
                }
            }
        }

        var last = steps[^1].State;
        if (end is not null)
        {
            return new RoundStep.Moved(Next(last, transcript, _clock + 1), tell.ToImmutable(), new ClockRequest.None(), machineMoveFor, end);
        }

        if (!turnPassed)
        {
            // The seat to act goes on with its turn: the clock it was given runs on.
            return new RoundStep.Moved(Next(last, transcript, _clock), tell.ToImmutable(), new ClockRequest.Keep(), machineMoveFor, Finished: null);
        }

        var toAct = last.TurnSeat ?? throw new InvalidOperationException("A round that goes on has a seat to act.");
        var next = Next(last, transcript, _clock + 1);
        return new RoundStep.Moved(next, tell.ToImmutable(), new ClockRequest.For(toAct, turn, new ClockToken(next._clock)), machineMoveFor, Finished: null);
    }

    private PhomRound Next(RoundState state, RoundTranscript transcript, long clock) =>
        new(_seats, _stake, _rakeBasisPoints, state, transcript, toBegin: [], clock, _wire, _shown);

    /// <summary>
    /// <c>fP.m</c> of an 853 on the generation-B wire: the eater's balance as the table gave it (<see cref="WithShownBalances"/>);
    /// none on Sunwin's. The table gives it to every round it deals: a generation-B round without it was not dealt by a table, and
    /// its 853 is never told rather than told with a number of nobody's (its page would write NaN).
    /// </summary>
    private long? EaterShown(int eaterSeat)
    {
        if (_wire != TableWireKind.GenerationB)
        {
            return null;
        }

        if (_shown.IsDefault)
        {
            throw new InvalidOperationException("A round on the generation-B wire tells an eat with the eater's balance, and the table gave it none.");
        }

        for (var i = 0; i < _seats.Length; i++)
        {
            if (_seats[i].Seat == eaterSeat)
            {
                return _shown[i];
            }
        }

        throw new InvalidOperationException($"Seat {eaterSeat} was not dealt in.");
    }

    /// <summary>
    /// The end of the round as the table settles it: the rules' settlement of the outcome — a net for every seat, eat money
    /// in it, the rake the winner pays and the base it was taken from —, how long the result is shown, the record, and the
    /// player the table remembers as the last winner.
    /// </summary>
    private RoundEnd End(RoundFinished finished, RoundTranscript transcript)
    {
        var settled = Settlement.Settle(finished.Outcome, _stake, _rakeBasisPoints);
        return new RoundEnd(
            [.. settled.Seats.Select(seat => new SeatResult(seat.Seat, seat.Net, seat.RakePaid))],
            settled.Collected,
            settled.Rake,
            ResultPhaseOf(finished.Outcome.Ending),
            new RoundRecord(RoundTranscript.Format, transcript.Encode()),
            new LastWinner(Player(finished.Outcome.WinnerSeat)),
            new PhomResult(finished, _seats, _wire));
    }

    /// <summary>
    /// How long the result shows: a round played out shows it at once; every win — declared, dry, and the Hitclub and Go88 lay or
    /// send down to one card — shows the winner's melds first (docs/HOP-DONG-PHOM.md; the gen-B Phỏm contract asks the same for every win).
    /// </summary>
    private static TimeSpan ResultPhaseOf(RoundEnding ending) => ending switch
    {
        RoundEnding.Played => PhomClock.ResultPhase,
        RoundEnding.Win or RoundEnding.DryWin or RoundEnding.LaidWin or RoundEnding.SentWin => PhomClock.WinResultPhase,
        _ => throw new InvalidOperationException($"No result phase for a round that ended {ending}."),
    };

    /// <summary>The contract's words for a refused move (docs/HOP-DONG-PHOM.md §7): the client's own sentence for the command.</summary>
    private static RoundStep.Refused Refused(long command, MoveRefusal refusal) => new(refusal switch
    {
        MoveRefusal.NotYourTurn => PhomWords.NotYourTurn,
        MoveRefusal.MustLayFirst => PhomWords.LayFirst,
        _ => command switch
        {
            PhomWire.Draw => PhomWords.BadDraw,
            PhomWire.Eat => PhomWords.BadEat,
            PhomWire.Lay => PhomWords.BadLay,
            PhomWire.Send => PhomWords.BadSend,
            PhomWire.Declare => PhomWords.BadDeclaration,
            _ => PhomWords.BadDiscard,
        },
    });

    /// <summary>
    /// <c>cs</c> of an 854 or an 856 as a player sent it — an array of up to ten whole numbers from 0 to 51 — or null for
    /// anything else. Whether a card comes twice, is held and makes a meld is the rules' to say.
    /// </summary>
    private static int[]? CodeList(JsonObject? body)
    {
        if (body is null || body["cs"] is not JsonArray { Count: <= PhomWire.HandSize + 1 } sent)
        {
            return null;
        }

        var codes = new int[sent.Count];
        for (var i = 0; i < codes.Length; i++)
        {
            if (!FrameValues.TryInteger(sent[i], out var code) || code is < 0 or >= PhomWire.DeckSize)
            {
                return null;
            }

            codes[i] = (int)code;
        }

        return codes;
    }

    /// <summary><c>cs</c> of an 857: ONE whole number from 0 to 51 (AlonePhomFullScreenGameView.ts:2503-2505), or null.</summary>
    private static int? Code(JsonObject? body) =>
        body is not null && FrameValues.TryInteger(body["cs"], out var code) && code is >= 0 and < PhomWire.DeckSize ? (int)code : null;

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

    private long Player(int seat) => PhomWireValues.Player(_seats, seat);
}
