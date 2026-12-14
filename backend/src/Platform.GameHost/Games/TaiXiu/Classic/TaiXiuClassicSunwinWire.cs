using System.Text.Json.Nodes;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;
using Platform.Protocol.TaiXiu.Md5;

namespace Platform.GameHost.Games.TaiXiu.Classic;

/// <summary>
/// Tài Xỉu on Sunwin's wire (docs/HOP-DONG-TAI-XIU.md): every frame exactly as <see cref="TaiXiuClassicFrames"/> writes it, byte for byte —
/// no jackpot shown, one error frame for every refusal, the session's number never in a "not ended" answer.
/// </summary>
internal sealed class TaiXiuClassicSunwinWire : ITaiXiuWire
{
    public static TaiXiuClassicSunwinWire Instance { get; } = new();

    private TaiXiuClassicSunwinWire()
    {
    }

    public string Plugin => TaiXiuClassicWire.Plugin;

    public bool ShowsJackpot => false;

    /// <summary>Sunwin's Tài Xỉu commits to nothing before its bets: its narrator never builds a commitment's frame.</summary>
    public bool ShowsCommitment => false;

    public JsonArray Committed(long sid, string md5) => throw NoCommitment();

    public JsonArray Revealed(TaiXiuMd5Result result, long returned) => throw NoCommitment();

    public JsonArray RoundVoided() => throw NoCommitment();

    /// <summary>A number: Sunwin's 1007 writes its <c>sid</c> and <c>aid</c> as numbers (TaiXiuGameView.ts:317-326).</summary>
    public bool TryReadNumber(JsonNode? node, out long value) => FrameValues.TryInteger(node, out value);

    public JsonArray Snapshot(TaiXiuSnapshot snapshot) => TaiXiuClassicFrames.Snapshot(snapshot);

    public JsonArray NewRound(long sid) => TaiXiuClassicFrames.NewRound(sid);

    public JsonArray Result(int die1, int die2, int die3, long? jackpotShown, long? popped) => TaiXiuClassicFrames.Result(die1, die2, die3);

    public JsonArray SettlementForBettor(long returned, long refund, long stake, long matched) =>
        TaiXiuClassicFrames.SettlementForBettor(returned, refund, stake, matched);

    public JsonArray SettlementForWatcher(long matched) => TaiXiuClassicFrames.SettlementForWatcher(matched);

    public JsonArray Totals(TaiXiuSideTotals tai, TaiXiuSideTotals xiu) => TaiXiuClassicFrames.Totals(tai, xiu);

    public JsonArray BetAccepted(int side, long playerSideStake, long sideStake, long sidePlayers) =>
        TaiXiuClassicFrames.BetAccepted(side, playerSideStake, sideStake, sidePlayers);

    public JsonArray BetRefused(string message) => TaiXiuClassicFrames.Error(message);

    public JsonArray Error(string message) => TaiXiuClassicFrames.Error(message);

    public JsonArray SessionDetail(long sid, int die1, int die2, int die3, long openedAtUnixMilliseconds, IReadOnlyList<TaiXiuSessionBet> bets) =>
        TaiXiuClassicFrames.SessionDetail(sid, die1, die2, die3, openedAtUnixMilliseconds, bets);

    /// <summary><c>{ended:false}</c>, no <c>sid</c>: the Sunwin client takes it for "Phiên chưa kết thúc" (TXMH:128-130).</summary>
    public JsonArray SessionNotEnded(long sid) => TaiXiuClassicFrames.SessionNotEnded();

    public JsonArray BetHistory(IReadOnlyList<TaiXiuHistoryItem> items) => TaiXiuClassicFrames.BetHistory(items);

    public JsonArray Chat(string from, string message) => TaiXiuClassicFrames.Chat(from, message);

    /// <summary>Sunwin's client's icon follows nothing of the round: the narrator tells its lobby nothing (<see cref="ShowsLobby"/>).</summary>
    public bool ShowsLobby => false;

    public JsonArray LobbySnapshot(TaiXiuSnapshot snapshot) => throw NoLobby();

    public JsonArray LobbyNewRound() => throw NoLobby();

    public JsonArray LobbyTotals(long taiStake, long xiuStake) => throw NoLobby();

    public JsonArray LobbyClose(int die1, int die2, int die3, long matched) => throw NoLobby();

    /// <summary>Sunwin's client has no jackpot history (docs/HOP-DONG-TAI-XIU.md): its host declares no 1013.</summary>
    public JsonArray JackpotHistory(TaiXiuJackpotPage? page, BusinessCalendar calendar) =>
        throw new NotSupportedException("Sunwin's Tài Xỉu has no jackpot history: its host never routes 1013.");

    private static NotSupportedException NoCommitment() =>
        new("Sunwin's Tài Xỉu shows no commitment: its narrator never builds an MD5 frame.");

    private static NotSupportedException NoLobby() =>
        new("Sunwin's Tài Xỉu tells its lobby nothing: its narrator never builds a lobby frame.");
}
