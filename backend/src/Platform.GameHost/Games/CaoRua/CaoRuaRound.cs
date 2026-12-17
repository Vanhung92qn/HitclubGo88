using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.CaoRua;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol.CaoRua;
using Platform.Protocol.Tables;
using SeatResult = Platform.GameHost.Tables.SeatResult;

namespace Platform.GameHost.Games.CaoRua;

/// <summary>
/// ONE round of Cào Rùa at a table, as a value (docs/THIET-KE-P6.md §5.1, §5.4; docs/cong/go88/HOP-DONG-CAO-RUA.md): the rules' state of
/// the round — its deal and the cards each seat has turned —, its record, and the clock it last asked for. A step gives the round after
/// it and never changes this one.
/// </summary>
/// <remarks>
/// <para><b>Every hand of the round is here and nowhere else</b> — the state and the record are private fields. What leaves is a frame: a
/// seat's own, built from that seat's hand (its deal, its resume); a public one, built from the cards a seat turned itself; or, once the
/// round is over, its result.</para>
/// <para><b>A round with no decision</b> (contract §4.5): turning cards over changes nothing of the end, which is the deal's alone
/// (<see cref="RoundOutcome.Of"/>). The deal is a 1500 to each seat with its cards and one without to every page not dealt in; a 1504
/// tells everybody the cards a seat turned that nobody had seen, a 1504 that turns nothing new says nothing (contract §7.2). One clock,
/// the whole table's: the reveal's 15 s, or 1 s once every seat has turned its three cards (§7.4). When it runs out the round ends —
/// no machine plays for anybody: there is nothing to play.</para>
/// <para><b>Total.</b> <see cref="Handle"/> answers anything a player sends with a refusal, a step or silence: the body is read by
/// <see cref="Codes"/>, and whether the codes are the seat's cards is the rules' to say. <see cref="Elapsed"/> takes no input of a
/// player, and the settlement stays within the hold on every round (Games.CaoRua.Tests).</para>
/// <para><b>No snapshot for a page that only watches</b> (no <c>IWatchedRound</c>): such a page, at <c>gS</c> 4 without <c>re</c>, draws
/// stacks of chips and says "Bàn đang chơi, xin vui lòng chờ!" (BCC:304-308, :1268-1272), whatever the rows carry (contract §9).</para>
/// </remarks>
internal sealed class CaoRuaRound : ITableRound, IRecordedRound
{
    private readonly ImmutableArray<DealtSeat> _seats;
    private readonly long _stake;
    private readonly int _rakeBasisPoints;
    private readonly RoundState _state;
    private readonly RoundTranscript _transcript;
    private readonly bool _begun;
    private readonly bool _over;

    // The clock this round asked for last: the reveal's, then — once every seat turned its cards — the short one, so the reveal's clock
    // of before ends nothing.
    private readonly long _clock;

    private CaoRuaRound(
        ImmutableArray<DealtSeat> seats, long stake, int rakeBasisPoints, RoundState state, RoundTranscript transcript, bool begun, bool over, long clock)
    {
        _seats = seats;
        _stake = stake;
        _rakeBasisPoints = rakeBasisPoints;
        _state = state;
        _transcript = transcript;
        _begun = begun;
        _over = over;
        _clock = clock;
    }

    /// <summary>The round of a deal: nothing of it is told yet.</summary>
    public static CaoRuaRound Dealt(DealRequest request, Deal deal, int rakeBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(deal);
        if (!deal.Hands.Select(hand => hand.Seat).SequenceEqual(request.Seats.Select(dealt => dealt.Seat)))
        {
            throw new ArgumentException("The cards were dealt to other seats than the request names.", nameof(deal));
        }

        return new CaoRuaRound(request.Seats, request.Stake, rakeBasisPoints, Round.Start(deal), new RoundTranscript(deal), begun: false, over: false, clock: 0);
    }

    public RoundStep Begin()
    {
        if (_begun)
        {
            return new RoundStep.Unchanged();
        }

        // To each seat its own hand: nobody is told another's. To every page not dealt in, no card.
        var next = With(_state, _transcript, begun: true, clock: _clock + 1);
        var tell = _seats.Select(dealt => (Narration)new Narration.Private(new DealFrame(dealt.Seat, _state.Deal.HandOf(dealt.Seat), _seats)))
            .Append(new Narration.Undealt(new UndealtDealFrame(_seats)))
            .ToImmutableArray();
        return new RoundStep.Moved(next, tell, new ClockRequest.For(null, CaoRuaClock.Reveal, new ClockToken(next._clock)), MachineMoveFor: null, Finished: null);
    }

    public RoundStep Handle(int seat, long command, JsonObject body)
    {
        if (_over)
        {
            return new RoundStep.Refused(CaoRuaWords.RoundOver);
        }

        if (!_begun || command != CaoRuaWire.Revealed)
        {
            return new RoundStep.Refused(CaoRuaWords.BadCards);
        }

        // A body with no cs reveals nothing, and says nothing (contract §7.2).
        if (body is null || body["cs"] is null)
        {
            return new RoundStep.Unchanged();
        }

        if (Codes(body) is not { } codes)
        {
            return new RoundStep.Refused(CaoRuaWords.BadCards);
        }

        var revealed = Round.Reveal(_state, seat, codes);
        if (revealed.Refusal is not null)
        {
            return new RoundStep.Refused(CaoRuaWords.BadCards);
        }

        // Codes told before are passed over; none new: "Lật tất cả" after every card was dragged over — nothing to say (contract §7.2).
        if (revealed.Turned.IsEmpty)
        {
            return new RoundStep.Unchanged();
        }

        var tell = ImmutableArray.Create<Narration>(new Narration.Public(new RevealedFrame(Player(seat), revealed.Turned)));
        var transcript = _transcript.With(seat, revealed.Turned);
        if (!revealed.State.AllRevealed)
        {
            return new RoundStep.Moved(With(revealed.State, transcript), tell, new ClockRequest.Keep(), MachineMoveFor: null, Finished: null);
        }

        // Every seat has turned its three cards: the round ends a second later (contract §7.4).
        var next = With(revealed.State, transcript, clock: _clock + 1);
        return new RoundStep.Moved(next, tell, new ClockRequest.For(null, CaoRuaClock.AllRevealed, new ClockToken(next._clock)), MachineMoveFor: null, Finished: null);
    }

    /// <summary>The round's clock ran out — the reveal's, or the second after every seat turned its cards: the round ends, as dealt.</summary>
    public RoundStep Elapsed(ClockToken token) =>
        !_begun || _over || token.Value != _clock ? new RoundStep.Unchanged() : End();

    /// <summary>Never while the seat is dealt in: it keeps its place to the round's end (contract §12).</summary>
    public bool MayLeave(int seat) => !_state.Deal.Has(seat);

    public SeatFrame ViewOf(int seat, TableSnapshot table, TimeSpan clockLeft) =>
        new ResumeFrame(seat, Player(seat), _state.Deal.HandOf(seat), table, clockLeft);

    /// <summary>The record so far: the deal — every hand and the stock — and every card turned until now (as the settlement will write it).</summary>
    public RoundRecord RecordSoFar() =>
        new(RoundTranscript.Format, _transcript.Encode());

    private CaoRuaRound With(RoundState state, RoundTranscript transcript, bool? begun = null, bool? over = null, long? clock = null) =>
        new(_seats, _stake, _rakeBasisPoints, state, transcript, begun ?? _begun, over ?? _over, clock ?? _clock);

    /// <summary>
    /// The end of the round as the table settles it: the rules' outcome of the deal and its money — a net for every seat, the rake the
    /// winner pays and the base it was taken from, and what the house pays the seat dealt J♥ Q♥ K♥ (the lead's B1, contract §18) —,
    /// how long the result shows, the record, and the result to tell once the settlement has committed. Nothing is told now.
    /// </summary>
    private RoundStep.Moved End()
    {
        var outcome = RoundOutcome.Of(_state.Deal);
        var money = Settlement.Settle(outcome, _stake, _rakeBasisPoints);
        var end = new RoundEnd(
            [.. money.Seats.Select(seat => new SeatResult(seat.Seat, seat.Net, seat.RakePaid))],
            money.Collected,
            money.Rake,
            CaoRuaClock.ResultPhase(outcome.ExtraRounds.Length),
            new RoundRecord(RoundTranscript.Format, _transcript.Encode()),
            Memory: null,
            new CaoRuaRoundResult(_state.Deal, outcome, _seats),
            money.HousePaid);
        return new RoundStep.Moved(With(_state, _transcript, over: true, clock: _clock + 1), [], new ClockRequest.None(), MachineMoveFor: null, end);
    }

    /// <summary>
    /// <c>cs</c> of a 1504 as a player sent it — an array of up to three whole numbers, each a card's code (0 to 51) — or null for anything
    /// else. Whether they are the seat's own cards is the rules' to say (<see cref="Round.Reveal"/>). More codes than a hand holds is no
    /// reveal a page makes (CardGameCommonRequest.ts:83-102 sends one or three).
    /// </summary>
    private static int[]? Codes(JsonObject body)
    {
        if (body["cs"] is not JsonArray { Count: <= Deal.HandSize } sent)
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

    private long Player(int seat) => CaoRuaWireValues.Player(_seats, seat);
}
