using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.LoadGen;

/// <summary>A point of the probe's schedule: a bet of <c>Amount</c> coins placed <c>Offset</c> before betting closes.</summary>
internal readonly record struct ProbePoint(TimeSpan Offset, long Amount);

/// <summary>A bet of the probe's schedule: its point (from 1, in the order given) and its pass through the points (from 1).</summary>
internal readonly record struct PlannedBet(int Point, int Pass, TimeSpan Offset, long Amount);

/// <summary>The side a bet went on, its <c>eid</c> (TaiXiuGameView.ts:340-341).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProbeSide>))]
internal enum ProbeSide
{
    [JsonStringEnumMemberName("tai")]
    Tai = TaiXiuClassicWire.Tai,

    [JsonStringEnumMemberName("xiu")]
    Xiu = TaiXiuClassicWire.Xiu,
}

/// <summary>What answered a bet of the probe.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProbeAnswer>))]
internal enum ProbeAnswer
{
    /// <summary>Nothing, while its round lasted.</summary>
    [JsonStringEnumMemberName("unanswered")]
    Unanswered,

    /// <summary>1000: taken.</summary>
    [JsonStringEnumMemberName("taken")]
    Taken,

    /// <summary>cmd 1: refused (<see cref="ProbeBet.Refusal"/>).</summary>
    [JsonStringEnumMemberName("refused")]
    Refused,

    /// <summary>A 1005 in place of the 1000: the server knew of the bet only late (docs/HOP-DONG-TAI-XIU.md §3.4).</summary>
    [JsonStringEnumMemberName("snapshot")]
    Snapshot,

    /// <summary>Never sent: more than the balance the lobby had been told.</summary>
    [JsonStringEnumMemberName("insufficient")]
    Insufficient,
}

/// <summary>How a bet's round ended for it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProbeEnd>))]
internal enum ProbeEnd
{
    /// <summary>Closed with the player's position, its refund told: a 1004 with G, or a snapshot of the round closed with b.</summary>
    [JsonStringEnumMemberName("settled")]
    Settled,

    /// <summary>Closed with no position of the player's: a 1004 without G, or a snapshot of the round closed without b.</summary>
    [JsonStringEnumMemberName("none")]
    None,

    /// <summary>Refunded whole (E8-i).</summary>
    [JsonStringEnumMemberName("voided")]
    Voided,

    /// <summary>A newer round came, and nothing had told how this one ended.</summary>
    [JsonStringEnumMemberName("unsettled")]
    Unsettled,
}

/// <summary>
/// A bet of the probe as it went, one round each: what the room showed when it was placed, what answered it, and how its
/// round ended for it — the refund the server reported, and the share of the bet the other side matched.
/// </summary>
internal sealed class ProbeBet
{
    [JsonPropertyName("point")]
    public required int Point { get; init; }

    [JsonPropertyName("pass")]
    public required int Pass { get; init; }

    [JsonPropertyName("offsetMs")]
    public required long OffsetMs { get; init; }

    [JsonPropertyName("amount")]
    public required long Amount { get; init; }

    /// <summary>The round it was placed in.</summary>
    [JsonPropertyName("sid")]
    public required long Sid { get; init; }

    /// <summary>The side the room showed heavier when it was placed — the side the pools lean against; Tài on a tie.</summary>
    [JsonPropertyName("side")]
    public required ProbeSide Side { get; init; }

    /// <summary>The two sides' totals the room showed then (the newest 1008 or snapshot of the round).</summary>
    [JsonPropertyName("taiTotal")]
    public required long TaiTotal { get; init; }

    [JsonPropertyName("xiuTotal")]
    public required long XiuTotal { get; init; }

    /// <summary>The balance the lobby had been told last (cmd 100, then every cmd 310).</summary>
    [JsonPropertyName("balance")]
    public required long Balance { get; init; }

    [JsonPropertyName("placedAt")]
    public required DateTimeOffset PlacedAt { get; init; }

    /// <summary>How long before betting closed, by the client's count, it was placed.</summary>
    [JsonPropertyName("beforeCloseMs")]
    public required long BeforeCloseMs { get; init; }

    [JsonPropertyName("answer")]
    public required ProbeAnswer Answer { get; set; }

    /// <summary>A refusal's reason (<see cref="TaiXiuLoad.ReasonOf"/>) …</summary>
    [JsonPropertyName("refusal")]
    public string? Refusal { get; set; }

    /// <summary>… and the server's own words.</summary>
    [JsonPropertyName("message")]
    public string? Message { get; set; }

    /// <summary>From the bet's send to its answer.</summary>
    [JsonPropertyName("answerMs")]
    public double? AnswerMs { get; set; }

    /// <summary>How long before betting closed, by the client's count, the answer came; negative: after.</summary>
    [JsonPropertyName("answeredBeforeCloseMs")]
    public long? AnsweredBeforeCloseMs { get; set; }

    [JsonPropertyName("end")]
    public ProbeEnd? End { get; set; }

    /// <summary>1004 gB: the player's stake in the round.</summary>
    [JsonPropertyName("stake")]
    public long? Stake { get; set; }

    /// <summary>1004 gR: what the balancing refunded of it (a closed round's snapshot: the stake less its b).</summary>
    [JsonPropertyName("refund")]
    public long? Refund { get; set; }

    /// <summary>1004 GX: everything the round returned to the player, refund and payout.</summary>
    [JsonPropertyName("returned")]
    public long? Returned { get; set; }

    /// <summary>1004 gBB: each side's total after the balancing.</summary>
    [JsonPropertyName("matchedTotal")]
    public long? MatchedTotal { get; set; }

    /// <summary>(amount − refund) / amount, once the refund is told.</summary>
    [JsonPropertyName("matched")]
    public double? Matched { get; set; }
}

/// <summary>
/// What the probe's player knows of Tài Xỉu, from its minigame socket's frames alone, as the client knows it
/// (docs/HOP-DONG-TAI-XIU.md): the round shown — the newest a 1002 or a 1005 named — and when its betting closes by the
/// client's count: tFB from a 1002's arrival, rmT from a snapshot's (TaiXiuGameView.ts:409-480); and the two sides' totals
/// the room shows (1008 — after a 1002, from zero — and 1005). And the probe's bets, one round each, in the schedule's
/// order: a planned bet is due <see cref="PlannedBet.Offset"/> before the close of the first round that opens with that much
/// of its betting still to come; then its answer — 1000, cmd 1, or a 1005 in place of the 1000 (§3.4) — and how its round
/// ended for it: the 1004 of the round shown (a 1004 names no round: the client applies it to the one it shows) — with G
/// the player's position, gR its refund, without G no position (§3.3); a snapshot of the round closed (b: the stake less its
/// refund); the notice of the round refunded whole (E8-i); or a newer round and none of these. Pure: frames and the moments
/// they arrived are handed in.
/// </summary>
internal sealed class TaiXiuProbeModel(IReadOnlyList<PlannedBet> plan)
{
    private const long ExtensionResponse = 5;

    private readonly List<ProbeBet> _bets = [];

    // The newest bet sent, until its answer and how its round ended are both known — or a newer round comes.
    private ProbeBet? _open;

    // While the open bet's answer is awaited: when it was sent, and the close it was placed against.
    private bool _answering;
    private TimeSpan _sentAt;
    private TimeSpan _closesAtSent;

    // The round of the last planned bet, placed or skipped; and whether the round shown can take the next one.
    private long _betSid;
    private bool _usable;

    /// <summary>The round shown: the newest a 1002 or a 1005 named (round numbers are positive); 0 before any.</summary>
    public long Sid { get; private set; }

    /// <summary>The round shown takes bets: from its 1002 (or a snapshot of it taking bets) to its close.</summary>
    public bool Betting { get; private set; }

    /// <summary>When the round shown closes, by the client's count; null when no snapshot has told the betting time yet.</summary>
    public TimeSpan? ClosesAt { get; private set; }

    /// <summary>tFB of the newest snapshot: how long a round takes bets.</summary>
    public long? BettingMilliseconds { get; private set; }

    public long TaiStake { get; private set; }

    public long XiuStake { get; private set; }

    /// <summary>Rounds seen taking bets: the client asks its lobby for the balance at each (TaiXiuGameView.ts:446).</summary>
    public int RoundsOpened { get; private set; }

    /// <summary>When a newer round was last seen (or the model began): how long the game has been still.</summary>
    public TimeSpan RoundSeenAt { get; private set; }

    /// <summary>Answers no bet awaited: a 1000 or a refusal with no bet of the probe's unanswered.</summary>
    public int Strays { get; private set; }

    /// <summary>The planned bets placed or skipped so far.</summary>
    public int Next { get; private set; }

    public IReadOnlyList<ProbeBet> Bets => _bets;

    /// <summary>Every planned bet placed or skipped, and nothing more to be told of the last.</summary>
    public bool Finished => Next == plan.Count && _open is null;

    /// <summary>
    /// When the next planned bet is due in the round shown — its offset before the close; null when that round cannot take
    /// it: not taking bets, a planned bet placed (or skipped) in it already, or opened with less betting left than the offset.
    /// </summary>
    public TimeSpan? DueAt =>
        Next < plan.Count && Betting && _usable && Sid > _betSid && ClosesAt is { } closesAt ? closesAt - plan[Next].Offset : null;

    /// <summary>The side the room shows heavier — the side the pools lean against; Tài on a tie.</summary>
    public static ProbeSide HeavierSide(long taiStake, long xiuStake) => xiuStake > taiStake ? ProbeSide.Xiu : ProbeSide.Tai;

    /// <summary>The share of a bet the other side matched: what the balancing did not refund.</summary>
    public static double MatchedFraction(long amount, long refund)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(amount, 1);
        return (double)(amount - refund) / amount;
    }

    /// <summary>
    /// The next planned bet, due now (<see cref="DueAt"/>): on the side the room shows heavier, with the totals it shows. More
    /// than <paramref name="balance"/> — the balance the lobby was told last — it is never sent
    /// (<see cref="ProbeAnswer.Insufficient"/>). Placed or not, it takes the round: the next planned bet waits for a newer one.
    /// </summary>
    public ProbeBet Place(TimeSpan now, DateTimeOffset placedAt, long balance)
    {
        if (DueAt is null || ClosesAt is not { } closesAt)
        {
            throw new InvalidOperationException("No planned bet is due in the round shown.");
        }

        var planned = plan[Next++];
        _betSid = Sid;
        var bet = new ProbeBet
        {
            Point = planned.Point,
            Pass = planned.Pass,
            OffsetMs = (long)planned.Offset.TotalMilliseconds,
            Amount = planned.Amount,
            Sid = Sid,
            Side = HeavierSide(TaiStake, XiuStake),
            TaiTotal = TaiStake,
            XiuTotal = XiuStake,
            Balance = balance,
            PlacedAt = placedAt,
            BeforeCloseMs = (long)(closesAt - now).TotalMilliseconds,
            Answer = planned.Amount > balance ? ProbeAnswer.Insufficient : ProbeAnswer.Unanswered,
        };
        _bets.Add(bet);
        if (bet.Answer == ProbeAnswer.Unanswered)
        {
            _open = bet;
            _answering = true;
            _sentAt = now;
            _closesAtSent = closesAt;
        }

        return bet;
    }

    /// <summary>
    /// A frame the minigame socket received at <paramref name="at"/>. Returns the bet this frame ended — its answer and how
    /// its round ended both known, or its round over — if any.
    /// </summary>
    public ProbeBet? Read(JsonArray frame, TimeSpan at)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (frame.Count != 2 || Integer(frame[0]) != ExtensionResponse || frame[1] is not JsonObject payload
            || Integer(payload["cmd"]) is not { } cmd)
        {
            return null;
        }

        switch (cmd)
        {
            case TaiXiuClassicWire.NewRound:
                // The client counts tFB from the 1002's arrival; a round opened before any snapshot told tFB is not bet on.
                return Integer(payload["sid"]) is { } sid && sid > Sid
                    ? Open(sid, BettingMilliseconds is { } betting ? at + TimeSpan.FromMilliseconds(betting) : null, at)
                    : null;

            case TaiXiuClassicWire.Totals:
                if (Betting && TotalsOf(payload) is { } totals)
                {
                    (TaiStake, XiuStake) = totals;
                }

                return null;

            case TaiXiuClassicWire.Subscribe:
                return Snapshot(payload, at);

            case TaiXiuClassicWire.Bet:
                return Answer(ProbeAnswer.Taken, null, at);

            case TaiXiuClassicWire.Error:
                var message = Text(payload["mgs"]) ?? "";
                return message.StartsWith(TaiXiuLoad.NoticePrefix, StringComparison.Ordinal)
                    ? Voided(message)
                    : Answer(ProbeAnswer.Refused, message, at);

            case TaiXiuClassicWire.Settlement:
                return Settle(payload);

            case TaiXiuClassicWire.Result:
                // The dice: betting is over, whatever the client's count said.
                Betting = false;
                return null;

            default:
                return null;
        }
    }

    /// <summary>
    /// A 1005: tFB always; then, of a round no older than the one shown, the round's state. Closed (gS 3), it ends the open
    /// bet's round when it is that bet's: b, the player's own bet, is the stake less its refund (§3.1). And it answers the
    /// open bet in place of a 1000 when it shows that bet's round with the bet in it, or closed, or a newer round (§3.4).
    /// </summary>
    private ProbeBet? Snapshot(JsonObject payload, TimeSpan at)
    {
        if (Integer(payload["tFB"]) is { } betting)
        {
            BettingMilliseconds = betting;
        }

        if (Integer(payload["sid"]) is not { } sid || Integer(payload["gS"]) is not { } phase || sid < Sid)
        {
            return null;
        }

        var own = OwnOf(payload);
        var closed = phase == (long)TaiXiuPhase.Result;
        if (closed && _open is { End: null } bet && bet.Sid == sid)
        {
            if (own is { } kept)
            {
                bet.End = ProbeEnd.Settled;
                bet.Refund = bet.Amount - kept;
                bet.Matched = MatchedFraction(bet.Amount, bet.Amount - kept);
                bet.MatchedTotal = TotalsOf(payload)?.Tai;
            }
            else
            {
                bet.End = ProbeEnd.None;
            }
        }

        if (_answering && _open is { } waiting && (sid > waiting.Sid || own is not null || closed))
        {
            Answered(waiting, ProbeAnswer.Snapshot, null, at);
        }

        ProbeBet? ended = null;
        if (phase == (long)TaiXiuPhase.Betting && Integer(payload["rmT"]) is { } remaining)
        {
            var closesAt = at + TimeSpan.FromMilliseconds(remaining);
            if (sid > Sid)
            {
                ended = Open(sid, closesAt, at);
            }
            else
            {
                Betting = true;
                ClosesAt = closesAt;
            }

            if (TotalsOf(payload) is { } totals)
            {
                (TaiStake, XiuStake) = totals;
            }
        }
        else
        {
            // Showing a result (3), or waiting (1: closing, or the round refunded): no bets.
            if (sid > Sid)
            {
                ended = Move(sid, at);
            }

            Betting = false;
        }

        return ended ?? Resolve();
    }

    /// <summary>A round newer than the one shown takes bets from now: the next planned bet may go in it if its time is still ahead.</summary>
    private ProbeBet? Open(long sid, TimeSpan? closesAt, TimeSpan at)
    {
        var ended = Move(sid, at);
        Betting = true;
        ClosesAt = closesAt;
        RoundsOpened++;
        _usable = Next < plan.Count && closesAt is { } close && close - plan[Next].Offset > at;
        return ended;
    }

    /// <summary>
    /// The client moves to a newer round: the open bet's round is over for it, and what was not told of that bet by now never
    /// will be — no answer, and no end (<see cref="ProbeEnd.Unsettled"/>).
    /// </summary>
    private ProbeBet? Move(long sid, TimeSpan at)
    {
        Sid = sid;
        Betting = false;
        ClosesAt = null;
        TaiStake = 0;
        XiuStake = 0;
        RoundSeenAt = at;
        _usable = false;
        if (_open is not { } bet)
        {
            return null;
        }

        _open = null;
        _answering = false;
        bet.End ??= ProbeEnd.Unsettled;
        return bet;
    }

    /// <summary>
    /// A 1004, of the round shown (§3.3). With G: the player's position — gR its refund, gB its stake, GX everything the round
    /// returned, gBB each side's total after the balancing. Without G: the player had no position in the round.
    /// </summary>
    private ProbeBet? Settle(JsonObject payload)
    {
        Betting = false;
        if (_open is not { End: null } bet || bet.Sid != Sid)
        {
            return null;
        }

        bet.MatchedTotal = Integer(payload["gBB"]);
        if (!payload.ContainsKey("G"))
        {
            bet.End = ProbeEnd.None;
        }
        else if (Integer(payload["gR"]) is { } refund)
        {
            bet.End = ProbeEnd.Settled;
            bet.Refund = refund;
            bet.Stake = Integer(payload["gB"]);
            bet.Returned = Integer(payload["GX"]);
            bet.Matched = MatchedFraction(bet.Amount, refund);
        }

        return Resolve();
    }

    /// <summary>
    /// The notice of a round refunded whole (E8-i, "Phiên #{sid} …"): every bet of that round was given back. It answers no
    /// bet; the open bet, when it is that round's, has nothing more to be told.
    /// </summary>
    private ProbeBet? Voided(string message)
    {
        var rest = message.AsSpan(TaiXiuLoad.NoticePrefix.Length);
        var digits = 0;
        while (digits < rest.Length && char.IsAsciiDigit(rest[digits]))
        {
            digits++;
        }

        if (!long.TryParse(rest[..digits], NumberStyles.None, CultureInfo.InvariantCulture, out var sid))
        {
            return null;
        }

        foreach (var bet in _bets)
        {
            if (bet.Sid == sid && bet.Answer != ProbeAnswer.Insufficient)
            {
                bet.End = ProbeEnd.Voided;
                bet.Matched = null;
            }
        }

        if (_open is not { } open || open.Sid != sid)
        {
            return null;
        }

        _open = null;
        _answering = false;
        return open;
    }

    private ProbeBet? Answer(ProbeAnswer answer, string? message, TimeSpan at)
    {
        if (!_answering || _open is not { } bet)
        {
            // The probe sends nothing else a 1000 or a cmd 1 answers, and one bet a round.
            Strays++;
            return null;
        }

        Answered(bet, answer, message, at);
        return Resolve();
    }

    private void Answered(ProbeBet bet, ProbeAnswer answer, string? message, TimeSpan at)
    {
        _answering = false;
        bet.Answer = answer;
        bet.AnswerMs = Math.Round((at - _sentAt).TotalMilliseconds, 2);
        bet.AnsweredBeforeCloseMs = (long)(_closesAtSent - at).TotalMilliseconds;
        if (answer == ProbeAnswer.Refused)
        {
            bet.Refusal = TaiXiuLoad.ReasonOf(message ?? "");
            bet.Message = message;
        }
    }

    /// <summary>The open bet, once both its answer and how its round ended are known: nothing more will be told of it.</summary>
    private ProbeBet? Resolve()
    {
        if (_answering || _open is not { End: not null } bet)
        {
            return null;
        }

        _open = null;
        return bet;
    }

    /// <summary>gi[0] of a 1005 or a 1008: B Tài, S Xỉu, each tB its money (TaiXiuGameView.ts:507-525).</summary>
    private static (long Tai, long Xiu)? TotalsOf(JsonObject payload) =>
        payload["gi"] is JsonArray { Count: > 0 } info && info[0] is JsonObject asset
        && asset["B"] is JsonObject tai && Integer(tai["tB"]) is { } taiStake
        && asset["S"] is JsonObject xiu && Integer(xiu["tB"]) is { } xiuStake
            ? (taiStake, xiuStake)
            : null;

    /// <summary>gi[0].b.v of a 1005: the receiving player's own bet in the round — after the close, what remained of it.</summary>
    private static long? OwnOf(JsonObject payload) =>
        payload["gi"] is JsonArray { Count: > 0 } info && info[0] is JsonObject asset && asset["b"] is JsonObject own ? Integer(own["v"]) : null;

    private static long? Integer(JsonNode? node) => node is JsonValue value && value.TryGetValue<long>(out var integer) ? integer : null;

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
