using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.SamLoc;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol.SamLoc;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.SamLoc;

/// <summary>
/// ONE round of Sâm Lốc at a table, as a value (docs/THIET-KE-P6.md §5.1, §5.4; docs/THIET-KE-SAM-LOC.md §4–§6): the rules'
/// state of the round, what was played so far, the clock it last asked for and which clock of the asking that is. A step
/// gives the round after it and never changes this one.
/// </summary>
/// <remarks>
/// <para><b>Every hand of the round is here and nowhere else.</b> The state and the transcript are private fields: the
/// table holds an <see cref="ITableRound"/> and has no member to read a card through. What leaves is a frame — a seat's
/// own, built from that seat's <see cref="RoundView"/>; or a public one, built from what the rules say happened — and,
/// once the round is over, its outcome and its record.</para>
/// <para><b>What the types forbid, and what they do not.</b> As Tiến Lên's round (TienLenRound): one seat's cards told to
/// ANOTHER seat, and cards in a frame for everybody that the rules did not put on the table, do not compile. A hand read
/// into a NUMBER a frame carries, and an event got by asking the rules about a state this round is not in, are kept out by
/// how this file is written — it reads no hand, and asks the rules about its own state only (pinned by
/// Platform.Architecture.Tests, SamLocPlugInTests) — and guarded by the scans of every frame in Platform.GameHost.Tests
/// (SamLocTableRunTests). Keep both when this file changes.</para>
/// <para><b>The asking, on two clocks of the whole table</b> (docs/HOP-DONG-SAM-LOC.md §5.4, §7): after the 700s every
/// seat may answer "Báo Sâm?" once. The first clock is the client's deal animation — the play never opens before it, or
/// the client brings its Sâm buttons back in the middle of the play (probe P1-b); answers that come meanwhile are taken
/// and the clock runs on. When it runs out the play opens at once if the asking is settled (a seat declared, or every
/// seat answered: <c>Round.DeclaringSettled</c>), and otherwise a second clock runs to the end of the client's bar and a
/// margin — during which the answer that settles the asking opens the play at once. A seat that says nothing did not
/// declare: the machine never declares for anybody, so the end of the asking is no machine's move.</para>
/// <para><b>Rule events to frames, one to one</b> (<see cref="Told"/>; docs/HOP-DONG-SAM-LOC.md §6): the deal is a 700 to
/// each seat; "Không Sâm" a 702; a declaration NOTHING (the 703 that opens the play says it); the play's start a 703
/// without <c>fP</c>; a play a 703 with its cards; a pass a 703 without; a new trick NOTHING (the client counts passes);
/// the end is the round's <see cref="RoundEnd"/>, whose 701 the table tells after the settlement.</para>
/// <para><b>Total.</b> <see cref="Handle"/> answers anything a player sends with a refusal in the contract's words or with
/// a move: the body is read by <see cref="CardCodes"/> and <see cref="Declares"/>, which take a well-formed value and
/// nothing else, and every judgement after them is the rules', whose refusals are values. <see cref="Begin"/> and
/// <see cref="Elapsed"/> take no input of a player at all: what they work on is what the rules made of the deal and of
/// the moves they took, and the machine's move (<c>Round.TimeoutMove</c>) is a move the rules always take; the settlement
/// of the outcome they give stays within the hold on every hand there is (Games.SamLoc.Tests.MaximumLossTests).</para>
/// </remarks>
internal sealed class SamLocRound : ITableRound, IWatchedRound, IRecordedRound
{
    private readonly ImmutableArray<DealtSeat> _seats;
    private readonly long _stake;
    private readonly int _rakeBasisPoints;
    private readonly SamLocRoundState _state;
    private readonly SamLocRoundTranscript _transcript;

    // What the deal made happen, for Begin to tell once. Empty in every round after it.
    private readonly ImmutableArray<RoundEvent> _toBegin;

    // The clock this round asked for last: every new clock has a new number, so a clock of before names nothing of now.
    private readonly long _clock;

    // Which clock of the asking runs while the seats are asked; nothing once they play.
    private readonly Asking _asking;

    // The wire its frames are told on: a chop's 703 names who pays it on the generation-B wire (SamLocFrames.Played).
    private readonly TableWireKind _wire;

    private SamLocRound(
        ImmutableArray<DealtSeat> seats,
        long stake,
        int rakeBasisPoints,
        SamLocRoundState state,
        SamLocRoundTranscript transcript,
        ImmutableArray<RoundEvent> toBegin,
        long clock,
        Asking asking,
        TableWireKind wire)
    {
        _seats = seats;
        _stake = stake;
        _rakeBasisPoints = rakeBasisPoints;
        _state = state;
        _transcript = transcript;
        _toBegin = toBegin;
        _clock = clock;
        _asking = asking;
        _wire = wire;
    }

    /// <summary>The two clocks of the asking (see the remarks of <see cref="SamLocRound"/>).</summary>
    private enum Asking
    {
        /// <summary>The seats play, or the round is over: no clock of the asking runs.</summary>
        None = 0,

        /// <summary>The first: the client's deal animation. The play does not open while it runs.</summary>
        Animation = 1,

        /// <summary>The second: to the end of the client's bar. The answer that settles the asking opens the play.</summary>
        Rest = 2,
    }

    /// <summary>The round of a deal under <paramref name="rules"/>, told on <paramref name="wire"/>: nothing of it is told yet.</summary>
    public static SamLocRound Dealt(DealRequest request, Deal deal, SamLocRules rules, int rakeBasisPoints, TableWireKind wire = TableWireKind.Sunwin)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(deal);
        if (!deal.Hands.Select(hand => hand.Seat).SequenceEqual(request.Seats.Select(dealt => dealt.Seat)))
        {
            throw new ArgumentException("The cards were dealt to other seats than the request names.", nameof(deal));
        }

        var start = Round.Start(deal, rules);
        return new SamLocRound(request.Seats, request.Stake, rakeBasisPoints, start.State, new SamLocRoundTranscript(deal), start.Events, clock: 0, Asking.None, wire);
    }

    public RoundStep Begin() =>
        _toBegin.IsEmpty ? new RoundStep.Unchanged() : Told(_state, _toBegin, chop: null, _transcript, machineMoveFor: null, Asking.Animation);

    public RoundStep Handle(int seat, long command, JsonObject body)
    {
        if (!_toBegin.IsEmpty)
        {
            // Nothing of the deal was told yet: there is nothing to answer and no move to make.
            return new RoundStep.Refused(SamLocWords.BadPlay);
        }

        switch (command)
        {
            case SamLocWire.Declare:
                if (Declares(body) is not { } declare)
                {
                    return new RoundStep.Refused(SamLocWords.BadPlay);
                }

                var answered = Round.Answer(_state, seat, declare);
                if (answered.Refusal is { } notAnswered)
                {
                    return Refused(notAnswered);
                }

                var withAnswer = _transcript.With(seat, declare ? Move.Declare : Move.Decline, byMachine: false);

                // While the deal animation runs the answer is taken and the clock runs on; after it, the answer that
                // settles the asking opens the play.
                return _asking == Asking.Rest && Round.DeclaringSettled(answered.State)
                    ? Opened(answered.State, answered.Events, withAnswer)
                    : Told(answered.State, answered.Events, chop: null, withAnswer, machineMoveFor: null, _asking);
            case SamLocWire.Play:
                var codes = CardCodes(body);
                var played = Round.Play(_state, seat, codes);
                return played.Refusal is not null || codes is null
                    ? Refused(played.Refusal ?? MoveRefusal.NoCards)
                    : Told(played.State, played.Events, played.Chop, _transcript.With(seat, Move.Play(Cards(codes)), byMachine: false), machineMoveFor: null, Asking.None);
            case SamLocWire.Pass:
                var passed = Round.Pass(_state, seat);
                return passed.Refusal is { } notPassed
                    ? Refused(notPassed)
                    : Told(passed.State, passed.Events, passed.Chop, _transcript.With(seat, Move.Pass, byMachine: false), machineMoveFor: null, Asking.None);
            default:
                return new RoundStep.Refused(SamLocWords.BadPlay);
        }
    }

    public RoundStep Elapsed(ClockToken token)
    {
        if (!_toBegin.IsEmpty || token.Value != _clock || _state.IsFinished)
        {
            return new RoundStep.Unchanged();
        }

        if (_state.Phase == RoundPhase.Declaring)
        {
            // The deal animation is over: the play opens if nobody is left to answer, else the seats get the rest of the
            // client's bar. At the end of that, a seat that said nothing did not declare.
            return _asking == Asking.Animation && !Round.DeclaringSettled(_state)
                ? Told(_state, [], chop: null, _transcript, machineMoveFor: null, Asking.Rest)
                : Opened(_state, [], _transcript);
        }

        if (_state.TurnSeat is not { } seat)
        {
            return new RoundStep.Unchanged();
        }

        // The machine's move for the seat whose time ran out (Round.TimeoutMove: never one the rules would charge the seat
        // for). A full turn was given, the move is told as any move is, and nothing public says a machine made it: the
        // frame counts it, and the record marks it.
        var move = Round.TimeoutMove(_state);
        var result = Round.Apply(_state, seat, move);
        if (result.Refusal is { } refusal)
        {
            throw new InvalidOperationException($"The rules refused the move they make for a seat whose time ran out: {refusal}.");
        }

        return Told(result.State, result.Events, result.Chop, _transcript.With(seat, move, byMachine: true), machineMoveFor: seat, Asking.None);
    }

    /// <summary>Never while the seat is dealt in: it keeps its place to the round's end, and the machine plays its turns.</summary>
    public bool MayLeave(int seat) => !IsDealt(seat);

    public SeatFrame ViewOf(int seat, TableSnapshot table, TimeSpan clockLeft)
    {
        var view = Round.ViewOf(_state, seat);
        return new ResumeFrame(view, _seats, table, BarLeft(view, clockLeft));
    }

    /// <summary>The record so far: the deal, every hand in it, and every move made until now (as the settlement will write it).</summary>
    public RoundRecord RecordSoFar() =>
        new(SamLocRoundTranscript.Format, _transcript.Encode());

    /// <summary>The round as everybody sees it, for a seat that watches: none before the deal is told, nor once it is over.</summary>
    public TableFrame? WatchOf(long watcherId, TableSnapshot table, TimeSpan clockLeft)
    {
        if (!_toBegin.IsEmpty || _state.IsFinished)
        {
            return null;
        }

        var view = Round.PublicOf(_state);
        var bar = view.Phase == RoundPhase.Declaring ? SamLocClock.DeclareBarLeft(clockLeft) : SamLocClock.TurnBarLeft(clockLeft);
        return new WatchFrame(view, _seats, table, bar, watcherId);
    }

    // What is left of the bar the client draws: of the asking — this clock and, when it is the first and the asking is not
    // settled AS THE SEAT KNOWS IT, the whole second one after it — or of the turn. A declaration is told by the 703 that
    // opens the play and by nothing before it: a bar cut short by another seat's declaration would say it.
    private TimeSpan BarLeft(RoundView view, TimeSpan clockLeft) => view.Phase == RoundPhase.Declaring
        ? SamLocClock.DeclareBarLeft(_asking == Asking.Animation && !SettledAsKnownTo(view) ? clockLeft + SamLocClock.AskingRest : clockLeft)
        : SamLocClock.TurnBarLeft(clockLeft);

    // The asking is over as far as the seat knows: it declared itself, or it answered and every other seat said "Không Sâm"
    // (each told by a 702).
    private static bool SettledAsKnownTo(RoundView view) =>
        view.Answer == SamAnswer.Declared || (view.Answer == SamAnswer.Declined && view.Others.All(other => other.Answer == SamAnswer.Declined));

    /// <summary>The asking ends: the rules open the play, told after whatever the step that ends it said first.</summary>
    private RoundStep.Moved Opened(SamLocRoundState state, ImmutableArray<RoundEvent> before, SamLocRoundTranscript transcript)
    {
        var opened = Round.OpenPlay(state);
        return Told(opened.State, before.AddRange(opened.Events), chop: null, transcript, machineMoveFor: null, Asking.None);
    }

    /// <summary>
    /// The round after a step, and what the table tells of it: for each thing the rules say happened, exactly the frames
    /// the contract writes for it, in the rules' order; then the clock — none for a round that is over, the turn's for a
    /// round that is played, and while the seats are asked the clock of the asking named (a new one when it is not the
    /// one that runs).
    /// </summary>
    /// <param name="chop">The chop the step's play made, when it made one: its price goes on that play's own frame.</param>
    /// <param name="asking">While the state is still the asking: which clock of it runs after this step.</param>
    private RoundStep.Moved Told(
        SamLocRoundState state, ImmutableArray<RoundEvent> events, Chop? chop, SamLocRoundTranscript transcript, int? machineMoveFor, Asking asking)
    {
        var declaring = state.Phase == RoundPhase.Declaring;
        var keeps = declaring && asking == _asking;
        var next = new SamLocRound(_seats, _stake, _rakeBasisPoints, state, transcript, toBegin: [], keeps ? _clock : _clock + 1, declaring ? asking : Asking.None, _wire);
        var tell = ImmutableArray.CreateBuilder<Narration>();
        RoundEnd? end = null;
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
                case SamDeclined declined:
                    tell.Add(new Narration.Public(new DeclinedFrame(declined, _seats)));
                    break;
                case SamDeclared:
                    // No frame: the 703 that opens the play says who declared.
                    break;
                case PlayOpened opened:
                    tell.Add(new Narration.Public(new OpenedFrame(opened, _seats)));
                    break;
                case CardsPlayed played:
                    tell.Add(new Narration.Public(new PlayedFrame(played, _seats, chop is null ? null : ChopAmount(state, chop), chop?.ChoppedSeat, _wire)));
                    break;
                case TurnPassed passed:
                    tell.Add(new Narration.Public(new PassedFrame(Player(passed.Seat), Player(passed.NextSeat))));
                    break;
                case TrickReset:
                    // No frame: the client clears its table by counting the passes it was told.
                    break;
                case RoundFinished finished:
                    // No 703 for the play that ends the round: the 701 tells it, after the settlement.
                    end = End(finished, transcript);
                    break;
                default:
                    throw new InvalidOperationException($"The rules told of {happened.GetType().Name}, and no frame is written for it.");
            }
        }

        if (end is not null)
        {
            return new RoundStep.Moved(next, tell.ToImmutable(), new ClockRequest.None(), machineMoveFor, end);
        }

        ClockRequest clock = declaring
            ? keeps
                ? new ClockRequest.Keep()
                : new ClockRequest.For(Seat: null, asking == Asking.Animation ? SamLocClock.DealAnimation : SamLocClock.AskingRest, new ClockToken(next._clock))
            : new ClockRequest.For(state.TurnSeat ?? throw new InvalidOperationException("A round that is played has a seat to act."), SamLocClock.Turn, new ClockToken(next._clock));
        return new RoundStep.Moved(next, tell.ToImmutable(), clock, machineMoveFor, Finished: null);
    }

    /// <summary>
    /// The end of the round as the table settles it: the rules' settlement of the outcome — a net for every seat, chop
    /// money in it, the rake each seat that collects pays and the base it was taken from —, how long the result is shown,
    /// the record, and what the table remembers: who won.
    /// </summary>
    private RoundEnd End(RoundFinished finished, SamLocRoundTranscript transcript)
    {
        var settled = Settlement.Settle(finished.Outcome, _stake, _rakeBasisPoints);
        return new RoundEnd(
            [.. settled.Seats.Select(seat => new SeatResult(seat.Seat, seat.Net, seat.RakePaid))],
            settled.Collected,
            settled.Rake,
            finished.Outcome.InstantWin is null ? SamLocClock.ResultPhase : SamLocClock.InstantWinResultPhase,
            new RoundRecord(SamLocRoundTranscript.Format, transcript.Encode()),
            SamLocGame.Remember(finished.Outcome, _seats),
            new SamLocResult(finished, _seats, [.. settled.Seats.Select(seat => new SeatMark(seat.Seat, seat.Mark))]));
    }

    /// <summary>
    /// What a chop moves from the seat chopped to its chopper, for its 703 (<c>fP.mX</c>, shown on the chopper): the price of the
    /// play chopped; and where the rules pay a chain of chops to its last chopper (Hitclub's and Go88's), the price of every play of
    /// the chain it ends, for each of them passes from the seat chopped to the new chopper — what the seats' chop lines add up to at
    /// the settlement. Null when nothing moves (pairs in a row alone cost nothing): the gen-B client shows no amount of 0
    /// (SamLocRemakeController.ts:691), and the frame takes none.
    /// </summary>
    private long? ChopAmount(SamLocRoundState state, Chop chop)
    {
        var cards = chop.PriceInCards;
        if (state.Rules.ChainedChops == ChainedChopPayee.LastChopper)
        {
            var chops = state.Chops;
            if (chops.IsEmpty || chops[^1] != chop)
            {
                throw new InvalidOperationException($"The chop of {chop.Chopped.Cards} is not the round's last.");
            }

            for (var i = chops.Length - 1; chops[i].ChopsAChop; i--)
            {
                cards = checked(cards + chops[i - 1].PriceInCards);
            }
        }

        return cards == 0 ? null : checked(cards * _stake);
    }

    private static RoundStep.Refused Refused(MoveRefusal refusal) => new(refusal switch
    {
        MoveRefusal.NotYourTurn => SamLocWords.NotYourTurn,
        MoveRefusal.MustLead => SamLocWords.MustLead,
        MoveRefusal.StillDeclaring => SamLocWords.StillDeclaring,
        MoveRefusal.DeclaringOver => SamLocWords.DeclaringOver,
        MoveRefusal.SamTaken => SamLocWords.SamTaken,
        MoveRefusal.AlreadyAnswered => SamLocWords.AlreadyAnswered,

        // Plays the gen-B client never lets anybody send (Hitclub's and Go88's rules, docs/cong/SO-LUAT-NHOM-A.md §12.6): a play
        // that does not beat, as any other.
        MoveRefusal.ThreePairStraightWithTwos => SamLocWords.BadPlay,
        MoveRefusal.FourPairStraightWithTwosOnLowerThreePairs => SamLocWords.BadPlay,
        MoveRefusal.FourPairStraightFromTheTablesLowestPair => SamLocWords.BadPlay,
        _ => SamLocWords.BadPlay,
    });

    /// <summary><c>ib</c> of a 704 as a player sent it: true or false, and null for anything else (docs/HOP-DONG-SAM-LOC.md §4).</summary>
    private static bool? Declares(JsonObject? body) =>
        body?["ib"] is JsonValue value && value.TryGetValue(out bool declare) ? declare : null;

    /// <summary>
    /// <c>cs</c> of a 705 as a player sent it, or null for anything that is not an array of one to ten whole numbers from 0
    /// to 51 (docs/HOP-DONG-SAM-LOC.md §4). Whether a card comes twice, whether the seat holds them and what they make is
    /// the rules' to say (<c>Round.Play</c>) - after whose turn it is, which they say first.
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

    private long Player(int seat) => SamLocWireValues.Player(_seats, seat);
}
