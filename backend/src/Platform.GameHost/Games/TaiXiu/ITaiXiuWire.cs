using System.Text.Json.Nodes;
using Platform.Core.Time;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Md5;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.GameHost.Games.TaiXiu.Md5;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// Tài Xỉu's frames as one family of clients reads them, chosen ONCE for a host with its socket dialect (SocketDialects): Sunwin's
/// (docs/HOP-DONG-TAI-XIU.md, <see cref="TaiXiuClassicSunwinWire"/>) or the generation-B clients' (docs/cong/go88/HOP-DONG-TAI-XIU.md,
/// <see cref="TaiXiuClassicSimmsJsonWire"/>) — and, for the MD5 version on the generation-B clients, its own (docs/cong/go88/
/// HOP-DONG-TAI-XIU-MD5.md, <see cref="TaiXiuMd5SimmsJsonWire"/>). The game is one — its rounds, its bets, its money —; the narrator,
/// the requests and the queries build every frame they send through this, and nothing in them asks which client it is: they ask what
/// the frames show (<see cref="ShowsJackpot"/>, <see cref="ShowsLobby"/>, <see cref="ShowsCommitment"/>).
/// </summary>
internal interface ITaiXiuWire
{
    /// <summary>
    /// The plugin this client's requests name and the zone's watch is kept under (<see cref="TaiXiuWatcher.Plugin"/>): <c>taixiuPlugin</c>
    /// for Tài Xỉu 100 on every client, <c>taixiuKCBPlugin</c> for MD5 — one zone may watch both.
    /// </summary>
    string Plugin { get; }

    /// <summary>
    /// Whether the frames show a round committed before its bets (Tài Xỉu MD5, docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md): its md5 with its
    /// opening (<see cref="Committed"/>, in place of 1002 and its totals) and in its snapshot while it takes bets; its result string with
    /// its close — ONE frame per zone that carries what the zone's player gets back (<see cref="Revealed"/>), in place of 1004 then 1003,
    /// so a snapshot is never preceded by a settlement; and a refunded round's end (<see cref="RoundVoided"/>). The game behind such a wire
    /// takes every bet whole (no balancing, contract §0): after the close each side shows what was staked on it. The narrator reads the
    /// commitments for a wire that shows them alone, and a wire that shows them with none to read is a host built wrong.
    /// </summary>
    bool ShowsCommitment { get; }

    /// <summary>The opening of a round committed to <paramref name="md5"/> (MD5's 2005), for a wire that shows the commitment.</summary>
    JsonArray Committed(long sid, string md5);

    /// <summary>
    /// The close of a committed round to one zone (MD5's 2006), <paramref name="returned"/> what its player gets back — stake included,
    /// 0 to a zone whose player lost or did not bet —, for a wire that shows the commitment.
    /// </summary>
    JsonArray Revealed(TaiXiuMd5Result result, long returned);

    /// <summary>
    /// The end of a committed round refunded whole (MD5's 2006 without dice), to every zone, for a wire that shows the commitment: the
    /// client stops the round and waits for the next opening. The refund's own words go to its bettors as <see cref="Error"/>.
    /// </summary>
    JsonArray RoundVoided();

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
    /// The line the lobby's ticker tells of each big winner of a settled round (generation B's cmd 10, <see cref="TaiXiuBigWins"/>;
    /// docs/cong/go88/HOP-DONG-TAI-XIU.md §3.10): one <c>%c</c> for the name and one <c>%y</c> for the amount. Null — every wire unless it
    /// says otherwise — tells none: the narrator then reads nothing for it. Only a wire that shows the lobby (<see cref="ShowsLobby"/>) has
    /// zones to tell it to.
    /// </summary>
    string? BigWinLine => null;

    /// <summary>
    /// 1013, a page of the jackpot's history — generation B's alone: Sunwin's host never routes the request. <paramref name="page"/> null: an
    /// answer with no pop. Its times are told on <paramref name="calendar"/>'s clock (CLAUDE.md rule 14).
    /// </summary>
    JsonArray JackpotHistory(TaiXiuJackpotPage? page, BusinessCalendar calendar);
}
