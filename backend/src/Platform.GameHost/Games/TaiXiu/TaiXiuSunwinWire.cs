using System.Text.Json.Nodes;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// Tài Xỉu on Sunwin's wire (docs/HOP-DONG-TAI-XIU.md): every frame exactly as <see cref="TaiXiuFrames"/> writes it, byte for byte —
/// no jackpot shown, one error frame for every refusal, the session's number never in a "not ended" answer.
/// </summary>
internal sealed class TaiXiuSunwinWire : ITaiXiuWire
{
    public static TaiXiuSunwinWire Instance { get; } = new();

    private TaiXiuSunwinWire()
    {
    }

    public bool ShowsJackpot => false;

    /// <summary>A number: Sunwin's 1007 writes its <c>sid</c> and <c>aid</c> as numbers (TaiXiuGameView.ts:317-326).</summary>
    public bool TryReadNumber(JsonNode? node, out long value) => FrameValues.TryInteger(node, out value);

    public JsonArray Snapshot(TaiXiuSnapshot snapshot) => TaiXiuFrames.Snapshot(snapshot);

    public JsonArray NewRound(long sid) => TaiXiuFrames.NewRound(sid);

    public JsonArray Result(int die1, int die2, int die3, long? jackpotShown, long? popped) => TaiXiuFrames.Result(die1, die2, die3);

    public JsonArray SettlementForBettor(long returned, long refund, long stake, long matched) =>
        TaiXiuFrames.SettlementForBettor(returned, refund, stake, matched);

    public JsonArray SettlementForWatcher(long matched) => TaiXiuFrames.SettlementForWatcher(matched);

    public JsonArray Totals(TaiXiuSideTotals tai, TaiXiuSideTotals xiu) => TaiXiuFrames.Totals(tai, xiu);

    public JsonArray BetAccepted(int side, long playerSideStake, long sideStake, long sidePlayers) =>
        TaiXiuFrames.BetAccepted(side, playerSideStake, sideStake, sidePlayers);

    public JsonArray BetRefused(string message) => TaiXiuFrames.Error(message);

    public JsonArray Error(string message) => TaiXiuFrames.Error(message);

    public JsonArray SessionDetail(long sid, int die1, int die2, int die3, long openedAtUnixMilliseconds, IReadOnlyList<TaiXiuSessionBet> bets) =>
        TaiXiuFrames.SessionDetail(sid, die1, die2, die3, openedAtUnixMilliseconds, bets);

    /// <summary><c>{ended:false}</c>, no <c>sid</c>: the Sunwin client takes it for "Phiên chưa kết thúc" (TXMH:128-130).</summary>
    public JsonArray SessionNotEnded(long sid) => TaiXiuFrames.SessionNotEnded();

    public JsonArray BetHistory(IReadOnlyList<TaiXiuHistoryItem> items) => TaiXiuFrames.BetHistory(items);

    public JsonArray Chat(string from, string message) => TaiXiuFrames.Chat(from, message);

    /// <summary>Sunwin's client has no jackpot history (docs/HOP-DONG-TAI-XIU.md): its host declares no 1013.</summary>
    public JsonArray JackpotHistory(TaiXiuJackpotPage? page, BusinessCalendar calendar) =>
        throw new NotSupportedException("Sunwin's Tài Xỉu has no jackpot history: its host never routes 1013.");
}
