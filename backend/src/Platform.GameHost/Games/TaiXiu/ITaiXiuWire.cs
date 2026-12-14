using System.Text.Json.Nodes;
using Platform.Core.Time;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Classic;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// Tài Xỉu's frames as one family of clients reads them, chosen ONCE for a host with its socket dialect (SocketDialects): Sunwin's
/// (docs/HOP-DONG-TAI-XIU.md, <see cref="TaiXiuClassicSunwinWire"/>) or the generation-B clients' (docs/cong/go88/HOP-DONG-TAI-XIU.md,
/// <see cref="TaiXiuClassicSimmsJsonWire"/>). The game is one — its rounds, its bets, its money —; the narrator, the requests and the
/// queries build every frame they send through this, and nothing in them asks which client it is.
/// </summary>
internal interface ITaiXiuWire
{
    /// <summary>
    /// Whether the frames show the game's jackpot (<c>tJpV</c>): the narrator reads the pool only for a wire that shows it, and hands
    /// what it read to <see cref="Snapshot"/> and <see cref="Result"/>.
    /// </summary>
    bool ShowsJackpot { get; }

    /// <summary>A whole number in a request's body (the <c>sid</c> and <c>aid</c> of 1007), as this client writes it.</summary>
    bool TryReadNumber(JsonNode? node, out long value);

    /// <summary>1005, the snapshot.</summary>
    JsonArray Snapshot(TaiXiuSnapshot snapshot);

    /// <summary>1002, a new round.</summary>
    JsonArray NewRound(long sid);

    /// <summary>
    /// 1003, the dice; <paramref name="jackpotShown"/> the pool after the close, and <paramref name="popped"/> what the round popped (null:
    /// nothing), for a wire that shows the jackpot.
    /// </summary>
    JsonArray Result(int die1, int die2, int die3, long? jackpotShown, long? popped);

    /// <summary>1004 to a player who bet.</summary>
    JsonArray SettlementForBettor(long returned, long refund, long stake, long matched);

    /// <summary>1004 to everyone else.</summary>
    JsonArray SettlementForWatcher(long matched);

    /// <summary>1008, the live totals.</summary>
    JsonArray Totals(TaiXiuSideTotals tai, TaiXiuSideTotals xiu);

    /// <summary>1000, a bet taken.</summary>
    JsonArray BetAccepted(int side, long playerSideStake, long sideStake, long sidePlayers);

    /// <summary>The error frame (cmd 1) of a bet refused.</summary>
    JsonArray BetRefused(string message);

    /// <summary>The error frame (cmd 1) of anything else the game's window is told: a chat refused, the maintenance, a refund.</summary>
    JsonArray Error(string message);

    /// <summary>1007 for a finished round.</summary>
    JsonArray SessionDetail(long sid, int die1, int die2, int die3, long openedAtUnixMilliseconds, IReadOnlyList<TaiXiuSessionBet> bets);

    /// <summary>1007 for a round without a result, or a request not served; <paramref name="sid"/> a session the client takes as not ended.</summary>
    JsonArray SessionNotEnded(long sid);

    /// <summary>1009, the player's bet history.</summary>
    JsonArray BetHistory(IReadOnlyList<TaiXiuHistoryItem> items);

    /// <summary>1011, a chat line told live.</summary>
    JsonArray Chat(string from, string message);

    /// <summary>
    /// Whether this client's lobby icon is told the round on a zone that does not watch the game (generation B's 1015 and 1016,
    /// docs/cong/go88/HOP-DONG-TAI-XIU.md §3.9): the narrator builds the lobby's frames, and the lobby's 10001 makes a zone follow them,
    /// only for a wire that tells them. Sunwin's tells none: its client's icon follows nothing of this.
    /// </summary>
    bool ShowsLobby { get; }

    /// <summary>1016, the lobby icon's snapshot of <paramref name="snapshot"/>: its clock, and its dice in the result phase alone.</summary>
    JsonArray LobbySnapshot(TaiXiuSnapshot snapshot);

    /// <summary>1015 of a new round, as the lobby icon reads it.</summary>
    JsonArray LobbyNewRound();

    /// <summary>1015 of the live totals, as the lobby icon reads them.</summary>
    JsonArray LobbyTotals(long taiStake, long xiuStake);

    /// <summary>1015 of a round's close, as the lobby icon reads it: its dice and what each side matched — told with the close, never before.</summary>
    JsonArray LobbyClose(int die1, int die2, int die3, long matched);

    /// <summary>
    /// 1013, a page of the jackpot's history — generation B's alone: Sunwin's host never routes the request. <paramref name="page"/> null: an
    /// answer with no pop. Its times are told on <paramref name="calendar"/>'s clock (CLAUDE.md rule 14).
    /// </summary>
    JsonArray JackpotHistory(TaiXiuJackpotPage? page, BusinessCalendar calendar);
}
