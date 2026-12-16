using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.MauBinh;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;
using MauBinhRules = Games.MauBinh;
using TableSeatResult = Platform.GameHost.Tables.SeatResult;

namespace Platform.GameHost.Games.MauBinh;

/// <summary>
/// ONE round of Mậu Binh at a table, as a value (docs/THIET-KE-MAU-BINH.md §5): the rules' round (every seat arranging at
/// once, <see cref="MauBinhRules.Round"/>) and the clock it last asked for. A step gives the round after it and never changes
/// this one.
/// </summary>
/// <remarks>
/// <para><b>Every hand of the round is here and nowhere else.</b> What leaves is a frame — a seat's own, built from that
/// seat's <see cref="SeatArranging"/> (its deal, its resume); a public one with no card (603); or, once the round is
/// closed, its result, whose 602 shows every card.</para>
/// <para><b>Commands to frames</b> (docs/HOP-DONG-MAU-BINH.md §5.3-§5.4): <c>606</c> is taken and told to nobody;
/// <c>603</c> a 603 to everybody; <c>604</c> a 603 with <c>iar: false</c> to everybody; <c>605</c> accepted a 603 with
/// <c>r</c> to the declarer and one without to everybody else, refused <c>{cmd:1,c:600}</c> to the declarer alone — on the
/// generation-B wire with its words, and a 603 of arranging again to a declarer that still arranges (<see cref="RefusedDeclaration"/>).
/// The last seat done ends the round at once — no 603 for it: the 602 tells it, after the settlement.</para>
/// <para><b>Total.</b> <see cref="Handle"/> answers anything a player sends with a refusal or a step: the body is read by
/// <see cref="Codes"/>, which takes an array of thirteen whole numbers and nothing else, and every judgement after it is
/// the rules', whose refusals are values. <see cref="Elapsed"/> takes no input of a player: it closes the round, the rules
/// laying out the seats still arranging, and their settlement stays within the hold on every round there is
/// (Games.MauBinh.Tests).</para>
/// </remarks>
internal sealed class MauBinhRound : ITableRound, IWatchedRound, IRecordedRound
{
    private readonly ImmutableArray<DealtSeat> _seats;
    private readonly long _stake;
    private readonly int _rakeBasisPoints;
    private readonly MauBinhRules.Round _round;
    private readonly bool _begun;
    private readonly bool _closed;
    private readonly TableWireKind _wire;

    // The clock this round asked for last: only Begin asks for one — the whole table's — and the round ends when it runs out.
    private readonly long _clock;

    private MauBinhRound(ImmutableArray<DealtSeat> seats, long stake, int rakeBasisPoints, MauBinhRules.Round round, bool begun, bool closed, long clock, TableWireKind wire)
    {
        _seats = seats;
        _stake = stake;
        _rakeBasisPoints = rakeBasisPoints;
        _round = round;
        _begun = begun;
        _closed = closed;
        _clock = clock;
        _wire = wire;
    }

    /// <summary>The round of a deal: nothing of it is told yet.</summary>
    /// <param name="rules">The version's rules the round is played, and settled, under.</param>
    /// <param name="wire">The wire the table is told on: the host's.</param>
    public static MauBinhRound Dealt(DealRequest request, Deal deal, IMauBinhRules rules, int rakeBasisPoints, TableWireKind wire)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(deal);
        if (!deal.Hands.Select(hand => hand.Seat).SequenceEqual(request.Seats.Select(dealt => dealt.Seat)))
        {
            throw new ArgumentException("The cards were dealt to other seats than the request names.", nameof(deal));
        }

        return new MauBinhRound(request.Seats, request.Stake, rakeBasisPoints, MauBinhRules.Round.Start(deal, rules), begun: false, closed: false, clock: 0, wire);
    }

    public RoundStep Begin()
    {
        if (_begun)
        {
            return new RoundStep.Unchanged();
        }

        var next = With(_round, begun: true, clock: _clock + 1);
        var dealt = _seats.Select(seat => seat.PlayerId).ToImmutableArray();

        // To each seat its own hand, from its own standing in the round: nobody is told another's. To every seat that only
        // watches, the same 600 with no card: without it the client stays "waiting" and draws no card of the round
        // (BV:555-576, 698-719) — and the frame sends those seats nothing of its own at the deal.
        var tell = _seats.Select(seat => (Narration)new Narration.Private(new DealFrame(seat.Seat, _round.SeatOf(seat.Seat), dealt)))
            .Append(new Narration.Undealt(new WatchedDealFrame(dealt)))
            .ToImmutableArray();
        return new RoundStep.Moved(next, tell, new ClockRequest.For(null, MauBinhClock.Arrange, new ClockToken(next._clock)), MachineMoveFor: null, Finished: null);
    }

    public RoundStep Handle(int seat, long command, JsonObject body)
    {
        if (!_begun || _closed)
        {
            return new RoundStep.Refused(MauBinhWords.BadCommand);
        }

        var player = MauBinhWireValues.Player(_seats, seat);
        switch (command)
        {
            case MauBinhWire.Update:
                var moved = _round.Update(seat, Codes(body));
                return moved.Accepted ? Keep(With(moved.Next), [])
                    : moved.Refusal == RoundRefusal.AlreadySubmitted ? new RoundStep.Unchanged()   // a late 606: nothing to say
                    : new RoundStep.Refused(MauBinhWords.BadCommand);
            case MauBinhWire.Arranged:
                var done = _round.Submit(seat, Codes(body));
                return !done.Accepted ? new RoundStep.Refused(MauBinhWords.BadCommand)
                    : done.Next.AllSubmitted ? Close(With(done.Next), machineMoveFor: null)
                    : Keep(With(done.Next), [new Narration.Public(new ArrangedFrame(player, Done: true))]);
            case MauBinhWire.Rearrange:
                var again = _round.Rearrange(seat);
                return again.Accepted ? Keep(With(again.Next), [new Narration.Public(new ArrangedFrame(player, Done: false))]) : new RoundStep.Refused(MauBinhWords.BadCommand);
            case MauBinhWire.Declare:
                var declared = _round.Declare(seat, Codes(body));
                if (!declared.Accepted || declared.Natural is not { } natural)
                {
                    // Nothing changes: the declarer alone is told.
                    return Keep(this, RefusedDeclaration(seat, player));
                }

                return declared.Next.AllSubmitted ? Close(With(declared.Next), machineMoveFor: null)
                    : Keep(With(declared.Next),
                    [
                        new Narration.Private(new DeclaredFrame(seat, player, natural)),
                        new Narration.AllExcept(seat, new ArrangedFrame(player, Done: true)),
                    ]);
            default:
                return new RoundStep.Refused(MauBinhWords.BadCommand);
        }
    }

    /// <summary>
    /// The table's clock ran out: the round closes, every seat still arranging laid out by the rules (owner, L6). The
    /// machine's move is named for every such seat: the first in <c>MachineMoveFor</c>, the others in
    /// <c>MachineMovesAlsoFor</c> (seam 2 revision 4) — each a seat the frame stands up if it made no move of its own.
    /// </summary>
    public RoundStep Elapsed(ClockToken token) =>
        !_begun || _closed || token.Value != _clock ? new RoundStep.Unchanged() : Close(this, machineMoveFor: null, byClock: true);

    /// <summary>Never while the seat is dealt in: it keeps its place to the round's end.</summary>
    public bool MayLeave(int seat) => !_round.IsDealt(seat);

    public SeatFrame ViewOf(int seat, TableSnapshot table, TimeSpan clockLeft)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new ResumeFrame(seat, MauBinhWireValues.Player(_seats, seat), _round.SeatOf(seat), table, States(table), MauBinhClock.BarLeft(clockLeft));
    }

    /// <summary>The record as the round would close NOW: every seat that still arranges laid out as the server lays it out
    /// when the time runs out (marked so), the seats that submitted as they did. Pure: closing does not change the round.</summary>
    public RoundRecord RecordSoFar() =>
        new(RoundTranscript.Format, RoundTranscript.Of(_round, _round.Close(_stake, _rakeBasisPoints)).Encode());

    /// <summary>The round as everybody sees it, for a seat that watches: none before the deal is told, nor once it is closed.</summary>
    public TableFrame? WatchOf(long watcherId, TableSnapshot table, TimeSpan clockLeft)
    {
        ArgumentNullException.ThrowIfNull(table);
        return _begun && !_closed ? new WatchFrame(table, States(table), MauBinhClock.BarLeft(clockLeft)) : null;
    }

    // Each row of the table: dealt in or not, and — public, every seat is told a 603 — whether it said "Xếp xong".
    private ImmutableArray<MauBinhSeatState> States(TableSnapshot table) => [
        .. table.Players.Select(player => _seats.Contains(new DealtSeat(player.Seat, player.PlayerId))
            ? new MauBinhSeatState(player.PlayerId, Dealt: true, Done: _round.SeatOf(player.Seat).Submitted)
            : new MauBinhSeatState(player.PlayerId, Dealt: false, Done: false)),
    ];

    /// <summary>
    /// What a refused declaration tells its declarer, and nobody else. Sunwin's page says its own words and gives Xếp Xong back
    /// (BM:142-144): <c>{cmd:1, c:600}</c>. The generation-B page has no branch for it — it shows a <c>cmd 1</c> by its <c>mgs</c> alone
    /// and keeps "Xếp Xong" and "Báo Binh" locked (MainGameViewModel.ts:165-176; MauBinhController.ts:712-729 of Go88) —: the words go
    /// in <c>mgs</c>, and a seat that still arranges is told so by its own 603 of arranging again, which gives both buttons back
    /// (<see cref="StillArrangingFrame"/>). Whether it still arranges is the round's to say, not the refusal's: a seat done is not
    /// told, or its page would open rows the round holds as laid out (docs/cong/go88/HOP-DONG-MAU-BINH.md §7.2, L-M1).
    /// </summary>
    private ImmutableArray<Narration> RefusedDeclaration(int seat, long player) =>
        _wire == TableWireKind.GenerationB && !_round.SeatOf(seat).Submitted
            ? [new Narration.Private(new DeclareRefusedFrame(seat, _wire)), new Narration.Private(new StillArrangingFrame(seat, player))]
            : [new Narration.Private(new DeclareRefusedFrame(seat, _wire))];

    private MauBinhRound With(MauBinhRules.Round round, bool? begun = null, long? clock = null) =>
        new(_seats, _stake, _rakeBasisPoints, round, begun ?? _begun, _closed, clock ?? _clock, _wire);

    private static RoundStep.Moved Keep(MauBinhRound next, ImmutableArray<Narration> tell) =>
        new(next, tell, new ClockRequest.Keep(), MachineMoveFor: null, Finished: null);

    /// <summary>
    /// The end of the round as the table settles it: the rules close it (laying out whoever is still arranging) and
    /// settle it — a net for every seat, the rake each winner pays and the base it was taken from —, how long the client
    /// plays the result, the record, and the result to tell once the settlement has committed. Nothing is told now.
    /// </summary>
    private RoundStep.Moved Close(MauBinhRound round, int? machineMoveFor, bool byClock = false)
    {
        var closed = round._round.Close(_stake, _rakeBasisPoints);
        var settlement = closed.Settlement;
        var end = new RoundEnd(
            [.. settlement.Seats.Select(seat => new TableSeatResult(seat.Seat, seat.Net, seat.Rake))],
            settlement.Collected,
            settlement.Rake,
            MauBinhClock.ResultPhase(settlement),
            new RoundRecord(RoundTranscript.Format, RoundTranscript.Of(round._round, closed).Encode()),
            Memory: null,
            new MauBinhRoundResult(closed, _seats));
        var finished = new MauBinhRound(_seats, _stake, _rakeBasisPoints, round._round, begun: true, closed: true, round._clock, _wire);
        var machine = byClock && !closed.Arranged.IsEmpty ? closed.Arranged[0] : machineMoveFor;
        return new RoundStep.Moved(finished, [], new ClockRequest.None(), machine, end)
        {
            MachineMovesAlsoFor = byClock ? [.. closed.Arranged.Skip(1)] : [],
        };
    }

    /// <summary>
    /// <c>cs</c> of a 603, 605 or 606 as a player sent it, or null for anything that is not an array of thirteen whole
    /// numbers. Whether they are the seat's own thirteen cards, once each, is the rules' to say (<c>Arrangement.Parse</c>).
    /// </summary>
    private static int[]? Codes(JsonObject? body)
    {
        if (body is null || body["cs"] is not JsonArray { Count: Deal.HandSize } sent)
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
}
