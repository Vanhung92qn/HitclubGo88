using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.TienLen;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using Platform.Protocol.TienLen.StakeMultiples;

namespace Platform.GameHost.Games.TienLen;

/// <summary>
/// ONE round of Tiến Lên at a table, as a value (docs/THIET-KE-P6.md §5.1, §5.4, §5.10): the rules' state of the round,
/// what was played so far, and the clock it last asked for. A step gives the round after it and never changes this one.
/// </summary>
/// <remarks>
/// <para><b>Every hand of the round is here and nowhere else.</b> The state and the transcript are private fields: the
/// table holds an <see cref="ITableRound"/> and has no member to read a card through. What leaves is a frame — a seat's
/// own, built from that seat's <see cref="RoundView"/>; or a public one, built from what the rules say was played — and,
/// once the round is over, its outcome and its record.</para>
/// <para><b>What the types forbid, and what they do not.</b> One seat's cards told to ANOTHER seat is forbidden by
/// types: a frame that carries a hand is built from a <see cref="RoundView"/>, which only the rules make and only of
/// the seat asked for, and the frame's recipient is that view's seat. Cards in a frame for EVERYBODY that the rules
/// did not put on the table are forbidden by types too: a 251 is built from the rules' <see cref="CardsPlayed"/>, the
/// 252 from their <see cref="RoundFinished"/>, and this file cannot make either, nor an outcome, nor change one — it
/// does not compile. What the types do not forbid, in the file that holds the whole state: a hand read into a NUMBER
/// a frame carries, and an event got by asking the rules about a state this round is not in. Those are kept out by
/// how this file is written — it reads no hand, and asks the rules about its own state only (pinned by
/// Platform.Architecture.Tests, TienLenPlugInTests) — and guarded by the two scans of every frame in
/// Platform.GameHost.Tests (TienLenTableRunTests). Keep both when this file changes.</para>
/// <para><b>Rule events to frames, one to one</b> (<see cref="Told"/>; docs/HOP-DONG-TIEN-LEN.md §6.4): the deal is a 250
/// to each seat; a play a 251 with its cards; a pass a 251 without; a new trick is NOTHING (the client counts passes) —
/// in a round played until every place is taken (Miền Nam, 3001; docs/cong/go88/HOP-DONG-BAN-CHOI.md §9.3) it is the mark
/// <c>nR</c> on the step's 251, and a seat that goes out or is knocked out is nothing either; the end is the round's
/// <see cref="RoundEnd"/>, whose 252 the table tells after the settlement.</para>
/// <para><b>Total.</b> <see cref="Handle"/> answers anything a player sends with a refusal in the contract's words or
/// with a move: the body is read by <see cref="CardCodes"/>, which takes an array of one to thirteen whole numbers and
/// nothing else, and every judgement after it is the rules', whose refusals are values. <see cref="Begin"/> and
/// <see cref="Elapsed"/> take no input of a player at all: what they work on is what the rules made of the deal and of
/// the moves they took — the state of a round is legal by construction — and the machine's move
/// (<c>Round.TimeoutMove</c>: a pass where a pass is allowed, the lowest card alone where the seat leads) is a move the
/// rules always take; the settlement of the outcome they give stays within the hold on every hand there is
/// (Games.TienLen.Tests.MaximumLossTests).</para>
/// </remarks>
internal sealed class TienLenRound : ITableRound, IWatchedRound, IRecordedRound
{
    // The lines of thối: a two or a bomb still held at the end (Games.TienLen, TienLenSettlement.AddPenaltyLines).
    private static readonly FrozenSet<SettlementReason> HeldReasons = FrozenSet.Create(
        SettlementReason.HeldRedTwo,
        SettlementReason.HeldBlackTwo,
        SettlementReason.HeldThreePairStraight,
        SettlementReason.HeldFourOfAKind,
        SettlementReason.HeldFourPairStraight);

    private readonly ImmutableArray<DealtSeat> _seats;
    private readonly long _stake;
    private readonly int _rakeBasisPoints;

    // What the frame held of each seat dealt in: the game's hold for this round (TienLenGame.HoldFor). The settlement is refused
    // when the round's own rules would hold otherwise (TienLenSettlement.Settle) — a round held under one version and played
    // under another moves no money.
    private readonly long _heldPerSeat;

    // The wire its frames are told on: a 251 names who pays a chop and says the next seat's state on the generation-B wire
    // (TienLenFrames.Played).
    private readonly TableWireKind _wire;
    private readonly RoundState _state;
    private readonly RoundTranscript _transcript;

    // What the deal made happen, for Begin to tell once. Empty in every round after it.
    private readonly ImmutableArray<RoundEvent> _toBegin;

    // The clock this round asked for last: every step asks for a new one, so a clock of before names no turn of now.
    private readonly long _clock;

    private TienLenRound(
        ImmutableArray<DealtSeat> seats,
        long stake,
        int rakeBasisPoints,
        long heldPerSeat,
        TableWireKind wire,
        RoundState state,
        RoundTranscript transcript,
        ImmutableArray<RoundEvent> toBegin,
        long clock)
    {
        _seats = seats;
        _stake = stake;
        _rakeBasisPoints = rakeBasisPoints;
        _heldPerSeat = heldPerSeat;
        _wire = wire;
        _state = state;
        _transcript = transcript;
        _toBegin = toBegin;
        _clock = clock;
    }

    /// <summary>The round of a deal: nothing of it is told yet.</summary>
    /// <param name="rules">The rules of the round: its version's, for the table's opening round or for another (<c>TienLenVariant.RulesOf</c>).</param>
    /// <param name="heldPerSeat">What the frame held of each seat dealt in (<see cref="TienLenGame.HoldFor"/>).</param>
    /// <param name="wire">The wire the table is told on: the host's (<see cref="TableWireKind"/>).</param>
    public static TienLenRound Dealt(DealRequest request, Deal deal, TienLenRules rules, int rakeBasisPoints, long heldPerSeat, TableWireKind wire)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(deal);
        if (!deal.Hands.Select(hand => hand.Seat).SequenceEqual(request.Seats.Select(dealt => dealt.Seat)))
        {
            throw new ArgumentException("The cards were dealt to other seats than the request names.", nameof(deal));
        }

        var start = Round.Start(deal, rules);
        return new TienLenRound(request.Seats, request.Stake, rakeBasisPoints, heldPerSeat, wire, start.State, new RoundTranscript(deal), start.Events, clock: 0);
    }

    public RoundStep Begin() =>
        _toBegin.IsEmpty ? new RoundStep.Unchanged() : Told(_state, _toBegin, chop: null, _transcript, machineMoveFor: null, TienLenClock.FirstTurn);

    public RoundStep Handle(int seat, long command, JsonObject body)
    {
        if (!_toBegin.IsEmpty)
        {
            // Nothing of the deal was told yet: there is no move to make.
            return new RoundStep.Refused(TienLenWords.BadPlay);
        }

        switch (command)
        {
            case TienLenWire.Play:
                var codes = CardCodes(body);
                var played = Round.Play(_state, seat, codes);
                return played.Refusal is not null || codes is null
                    ? Refused(played.Refusal ?? MoveRefusal.NoCards)
                    : Told(played.State, played.Events, played.Chop, _transcript.With(seat, Move.Play(Cards(codes)), byMachine: false), machineMoveFor: null, TienLenClock.Turn);
            case TienLenWire.Pass:
                var passed = Round.Pass(_state, seat);
                return passed.Refusal is { } notPassed
                    ? Refused(notPassed)
                    : Told(passed.State, passed.Events, passed.Chop, _transcript.With(seat, Move.Pass, byMachine: false), machineMoveFor: null, TienLenClock.Turn);
            default:
                return new RoundStep.Refused(TienLenWords.BadPlay);
        }
    }

    public RoundStep Elapsed(ClockToken token)
    {
        if (!_toBegin.IsEmpty || token.Value != _clock || _state.TurnSeat is not { } seat)
        {
            return new RoundStep.Unchanged();
        }

        // The machine's move for the seat whose time ran out: a pass, or its lowest card when it leads. A full turn was
        // given, the move is told as any move is, and nothing public says a machine made it: the frame counts it, and
        // the record marks it.
        var move = Round.TimeoutMove(_state);
        var result = Round.Apply(_state, seat, move);
        if (result.Refusal is { } refusal)
        {
            throw new InvalidOperationException($"The rules refused the move they make for a seat whose time ran out: {refusal}.");
        }

        return Told(result.State, result.Events, result.Chop, _transcript.With(seat, move, byMachine: true), machineMoveFor: seat, TienLenClock.Turn);
    }

    /// <summary>Never while the seat is dealt in: it keeps its place to the round's end, and the machine plays its turns.</summary>
    public bool MayLeave(int seat) => !IsDealt(seat);

    public SeatFrame ViewOf(int seat, TableSnapshot table, TimeSpan clockLeft) =>
        new ResumeFrame(Round.ViewOf(_state, seat), _seats, table, TienLenClock.BarLeft(clockLeft));

    /// <summary>The record so far: the deal, every hand in it, and every move made until now (as the settlement will write it).</summary>
    public RoundRecord RecordSoFar() =>
        new(RoundTranscript.Format, _transcript.Encode());

    /// <summary>The round as everybody sees it, for a seat that watches: none before the deal is told, nor once it is over.</summary>
    public TableFrame? WatchOf(long watcherId, TableSnapshot table, TimeSpan clockLeft) =>
        _toBegin.IsEmpty && !_state.IsFinished ? new WatchFrame(Round.PublicOf(_state), _seats, table, TienLenClock.BarLeft(clockLeft), watcherId) : null;

    /// <summary>
    /// The round after a step, and what the table tells of it: for each thing the rules say happened, exactly the frames
    /// the contract writes for it, in the rules' order.
    /// </summary>
    /// <param name="chop">The chop the step's play made, when it made one: its price goes on that play's own frame.</param>
    /// <param name="turn">The clock of the turn the step begins.</param>
    private RoundStep.Moved Told(RoundState state, ImmutableArray<RoundEvent> events, Chop? chop, RoundTranscript transcript, int? machineMoveFor, TimeSpan turn)
    {
        var next = new TienLenRound(_seats, _stake, _rakeBasisPoints, _heldPerSeat, _wire, state, transcript, toBegin: [], _clock + 1);
        var tell = ImmutableArray.CreateBuilder<Narration>();
        RoundEnd? end = null;

        // A round played until every place is taken (Miền Nam, 3001) marks each 251 with whether a free trick follows it (nR,
        // StakeMultiplesFrames.MarkTrick): its client opens the trick on nR true and, on a 251 that carries nR, works out none. A round
        // that ends at the first out marks none (null).
        bool? freeTrick = state.Rules.RoundEnding == RoundEnding.AllPlaced ? events.Any(happened => happened is TrickReset) : null;
        foreach (var happened in events)
        {
            switch (happened)
            {
                case RoundStarted:
                    // To each seat its own hand, from its own view of the round: nobody is told another's.
                    foreach (var dealt in state.Seats)
                    {
                        tell.Add(new Narration.Private(new DealFrame(Round.ViewOf(state, dealt.Seat), _seats)));
                    }

                    break;
                case CardsPlayed played:
                    tell.Add(new Narration.Public(new PlayedFrame(played, _seats, chop is null ? null : ChopAmount(state, chop), chop?.ChoppedSeat, _wire, freeTrick)));
                    break;
                case TurnPassed passed:
                    tell.Add(new Narration.Public(new PassedFrame(Player(passed.Seat), Player(passed.NextSeat), _wire, freeTrick)));
                    break;
                case TrickReset:
                    // No frame of its own: the client clears its table by counting the passes it was told — or, in a round played
                    // until every place is taken, on the nR true of the 251 just told.
                    break;
                case PlaceTaken or NeverPlayedOut:
                    // No frame: the 251 of the play tells the seat's last cards, and the client counts it out (TLMN:608, 634); a seat
                    // knocked out is told in the result (its client patch V1 stops counting it in a trick).
                    break;
                case RoundFinished finished:
                    // No 251 for the play that ends the round: the 252 tells it, after the settlement.
                    end = End(finished, transcript);
                    break;
                default:
                    throw new InvalidOperationException($"The rules told of {happened.GetType().Name}, and no frame is written for it.");
            }
        }

        if (freeTrick == true && tell.Count != 1)
        {
            throw new InvalidOperationException("A free trick follows one 251, the step's own.");
        }

        if (end is not null)
        {
            return new RoundStep.Moved(next, tell.ToImmutable(), new ClockRequest.None(), machineMoveFor, end);
        }

        var toAct = state.TurnSeat ?? throw new InvalidOperationException("A round that goes on has a seat to act.");
        return new RoundStep.Moved(next, tell.ToImmutable(), new ClockRequest.For(toAct, turn, new ClockToken(next._clock)), machineMoveFor, Finished: null);
    }

    /// <summary>
    /// The end of the round as the table settles it: the rules' settlement of the outcome — a net for every seat, chop
    /// money in it, the rake the winner pays and the base it was taken from —, how long the result is shown, the
    /// record, and what the table remembers. Through the one door of the family (<c>TienLenSettlement.Settle</c>): by
    /// counting cards or by places, as the round's rules say, and only against the hold they would take.
    /// </summary>
    private RoundEnd End(RoundFinished finished, RoundTranscript transcript)
    {
        var settled = TienLenSettlement.Settle(finished.Outcome, _stake, _rakeBasisPoints, _heldPerSeat);
        return new RoundEnd(
            [.. settled.Seats.Select(seat => new SeatResult(seat.Seat, seat.Net, seat.RakePaid))],
            settled.Collected,
            settled.Rake,
            finished.Outcome.InstantWin is null ? TienLenClock.ResultPhase : TienLenClock.InstantWinResultPhase,
            new RoundRecord(RoundTranscript.Format, transcript.Encode()),
            TienLenGame.DealtHere,
            new TienLenResult(finished, _seats, LossMarks(finished.Outcome, settled)));
    }

    /// <summary>
    /// The mark beside each seat of a round played until every place is taken (<c>lT</c> of its 252; StakeMultiplesFrames), by
    /// ascending seat: "cóng" for a seat the rules knocked out, "thối" for one the settlement charged for twos or bombs it held,
    /// none otherwise — from what the rules and the settlement say, never from the cards. Empty for every other round: its 252
    /// has no marks.
    /// </summary>
    private static ImmutableArray<LossMark> LossMarks(RoundOutcome outcome, RoundSettlement settled) =>
        outcome.Rules.RoundEnding != RoundEnding.AllPlaced
            ? []
            : [.. settled.Seats.OrderBy(seat => seat.Seat).Select(seat =>
                outcome.NeverPlayed.Contains(seat.Seat) ? LossMark.NeverPlayed
                : seat.Owes.Any(line => HeldReasons.Contains(line.Reason)) ? LossMark.Held
                : LossMark.None)];

    private static RoundStep.Refused Refused(MoveRefusal refusal) => new(refusal switch
    {
        MoveRefusal.NotYourTurn => TienLenWords.NotYourTurn,
        MoveRefusal.MustLead => TienLenWords.MustLead,

        // Only under rules that forbid leading four pair-straights (StakeMultiples, 3001); LightBombs and HeavyBombs allow it
        // (docs/cong/SO-LUAT-NHOM-A.md §7). The words are that version's rule sheet's.
        MoveRefusal.FourPairStraightLead => TienLenWords.FourPairStraightMayNotLead,
        _ => TienLenWords.BadPlay,
    });

    /// <summary>
    /// <c>cs</c> of a 253 as a player sent it, or null for anything that is not an array of one to thirteen whole
    /// numbers from 0 to 51 (docs/HOP-DONG-TIEN-LEN.md §6.3). Whether a card comes twice, whether the seat holds them
    /// and what they make is the rules' to say (<c>Round.Play</c>) - after whose turn it is, which they say first.
    /// </summary>
    private static int[]? CardCodes(JsonObject? body)
    {
        if (body is null || body["cs"] is not JsonArray { Count: >= 1 and <= Deal.HandSize } sent)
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

    // The cards of codes the rules took: each a card, none twice.
    private static CardSet Cards(int[] codes)
    {
        var cards = CardSet.Empty;
        foreach (var code in codes)
        {
            cards = cards.Union(CardSet.Of(new Card(code)));
        }

        return cards;
    }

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

    private long Player(int seat) => TienLenWireValues.Player(_seats, seat);

    /// <summary>
    /// What the step's chop moves the moment it is made, in money: from the seat chopped to the seat that chopped (<c>TienLenSettlement.
    /// TransferInUnits</c>). Its price under rules that pay each chop to its chopper (Sunwin's LightBombs: the same bytes as ever);
    /// under rules that pay a chain to its last chopper (HeavyBombs, 2001), the chain's whole take so far — so that what a table shows
    /// after every chop is what each seat has lost and won by chops until then. The settlement pays the same nets at the end.
    /// </summary>
    private long ChopAmount(RoundState state, Chop chop)
    {
        if (state.Chops.IsEmpty || !ReferenceEquals(state.Chops[^1], chop))
        {
            throw new InvalidOperationException("The chop a play made is the last of its round's chops.");
        }

        return state.Rules.AmountOf(TienLenSettlement.TransferInUnits(state.Rules, state.Chops, state.Chops.Length - 1), _stake);
    }
}
