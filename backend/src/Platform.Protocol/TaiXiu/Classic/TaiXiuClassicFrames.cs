using System.Text.Json.Nodes;

namespace Platform.Protocol.TaiXiu.Classic;

/// <summary>
/// Tài Xỉu's frames, each spelled exactly as the client reads it. Client sources live under Client/assets/minigame/
/// _restored_scripts/; abbreviations: TXMH = r002/TaiXiuMessageHandler.ts, TXGV = r001/TaiXiuGameView.ts, TXSAV =
/// r001/TaiXiuSessionAnalyticsView.ts, TXBHV = r001/TaiXiuBetHistoryView.ts. Contract: docs/HOP-DONG-TAI-XIU.md.
/// Every name is written out — no naming policy: <c>gBB</c>, <c>GX</c>, <c>tEB</c> are case-exact.
/// </summary>
public static class TaiXiuClassicFrames
{
    private const long ExtensionResponse = 5;

    /// <summary>
    /// 1005, the snapshot (TXMH:59-85): the client reads <c>cH</c> FIRST, and a missing <c>cH</c>, <c>htr</c> or
    /// <c>gi</c> is a TypeError that drops the whole frame — all three are always sent, empty if need be. <c>J</c> (a
    /// jackpot the classic game never shows, TXGV:644-646) is never sent.
    /// </summary>
    public static JsonArray Snapshot(TaiXiuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.RemainingMilliseconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(snapshot), snapshot.RemainingMilliseconds, "rmT is never negative.");
        }

        var history = new JsonArray();
        foreach (var result in snapshot.History)
        {
            history.Add(new JsonObject
            {
                ["sid"] = Int(result.Sid),
                ["d1"] = Int(result.Die1),
                ["d2"] = Int(result.Die2),
                ["d3"] = Int(result.Die3),
            });
        }

        var chat = new JsonArray();
        foreach (var line in snapshot.Chat)
        {
            chat.Add(ChatLine(line.From, line.Message));
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(TaiXiuClassicWire.Subscribe),
            ["sid"] = Int(snapshot.Sid),
            ["gS"] = Int((long)snapshot.Phase),
            ["rmT"] = Int(snapshot.RemainingMilliseconds),
            ["tFB"] = Int(snapshot.BettingMilliseconds),
            ["tFP"] = Int(snapshot.PayingMilliseconds),
            ["htr"] = history,
            ["gi"] = BetInfo(snapshot.Tai, snapshot.Xiu, snapshot.Own),
            ["cH"] = chat,
        });
    }

    /// <summary>1002: a new round takes bets; the client counts <c>tFB</c> from now (TXMH:115-118, TXGV:438-480).</summary>
    public static JsonArray NewRound(long sid) =>
        Extension(new JsonObject { ["cmd"] = Int(TaiXiuClassicWire.NewRound), ["sid"] = Int(sid) });

    /// <summary>1003: the dice; the client shakes for 6 s, then reveals them (TXMH:95-99, TXGV:572-624). No <c>sid</c>.</summary>
    public static JsonArray Result(int die1, int die2, int die3) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(TaiXiuClassicWire.Result),
            ["d1"] = Int(Face(die1)),
            ["d2"] = Int(Face(die2)),
            ["d3"] = Int(Face(die3)),
        });

    /// <summary>
    /// 1004 to a player who bet (TXMH:100-114, TXGV:666-690): <c>G</c> only has to be present; <c>GX</c> everything the
    /// round returns to them (refund + payout) — the client shows <c>GX − gR</c> as "+N" when it reveals the dice;
    /// <c>gR</c> the balancing refund, shown at once; <c>gB</c> the stake; <c>gBB</c> each side's total after balancing.
    /// </summary>
    public static JsonArray SettlementForBettor(long returned, long refund, long stake, long matched) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(TaiXiuClassicWire.Settlement),
            ["G"] = Int(0),
            ["GX"] = Int(returned),
            ["gR"] = Int(refund),
            ["gB"] = Int(stake),
            ["gBB"] = Int(matched),
        });

    /// <summary>1004 to everyone else: without <c>G</c> the client takes 0 for all of its own, and still reads <c>gBB</c>.</summary>
    public static JsonArray SettlementForWatcher(long matched) =>
        Extension(new JsonObject { ["cmd"] = Int(TaiXiuClassicWire.Settlement), ["gBB"] = Int(matched) });

    /// <summary>1008: live totals, the same <c>gi</c> as 1005 without anyone's own bet (TXMH:132-135, TXGV:507-553).</summary>
    public static JsonArray Totals(TaiXiuSideTotals tai, TaiXiuSideTotals xiu) =>
        Extension(new JsonObject { ["cmd"] = Int(TaiXiuClassicWire.Totals), ["gi"] = BetInfo(tai, xiu, null) });

    /// <summary>
    /// 1000, a bet taken (TXMH:86-94): <c>tB</c> the player's total on the side this round, <c>tEB</c> and <c>tU</c> the
    /// side's money and players. The client toasts "Đặt cược thành công!" on any <c>tB</c> above 0.
    /// </summary>
    public static JsonArray BetAccepted(int side, long playerSideStake, long sideStake, long sidePlayers) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(TaiXiuClassicWire.Bet),
            ["aid"] = Int(TaiXiuClassicWire.Asset),
            ["eid"] = Int(SideCode(side)),
            ["tB"] = Int(playerSideStake),
            ["tEB"] = Int(sideStake),
            ["tU"] = Int(sidePlayers),
        });

    /// <summary>
    /// 1007 for a finished round (TXMH:119-131, TXSAV:267-300): the dice, <c>st</c> when it opened, and every bet, one
    /// row each — the client splits them by <c>eid</c>.
    /// </summary>
    public static JsonArray SessionDetail(long sid, int die1, int die2, int die3, long openedAtUnixMilliseconds, IReadOnlyList<TaiXiuSessionBet> bets)
    {
        ArgumentNullException.ThrowIfNull(bets);
        var rows = new JsonArray();
        foreach (var bet in bets)
        {
            rows.Add(new JsonObject
            {
                ["rf"] = Int(bet.Refund),
                ["b"] = Int(bet.Amount),
                ["dn"] = bet.DisplayName,
                ["eid"] = Int(SideCode(bet.Side)),
                ["crt"] = Int(bet.PlacedAtUnixMilliseconds),
            });
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(TaiXiuClassicWire.SessionDetail),
            ["ended"] = true,
            ["sid"] = Int(sid),
            ["d1"] = Int(Face(die1)),
            ["d2"] = Int(Face(die2)),
            ["d3"] = Int(Face(die3)),
            ["st"] = Int(openedAtUnixMilliseconds),
            ["bs"] = rows,
        });
    }

    /// <summary>
    /// 1007 for a round without a result — running, voided or unknown: the client takes its overlay down, unlocks its
    /// arrows and says "Phiên chưa kết thúc" (TXMH:128-130). Its overlay has no deadline, so this always answers.
    /// </summary>
    public static JsonArray SessionNotEnded() =>
        Extension(new JsonObject { ["cmd"] = Int(TaiXiuClassicWire.SessionDetail), ["ended"] = false });

    /// <summary>
    /// 1009, the player's bet history, one round per item, in the order shown (TXMH:136-141, TXBHV:91-121). Empty is a
    /// valid answer: it takes the overlay down.
    /// </summary>
    public static JsonArray BetHistory(IReadOnlyList<TaiXiuHistoryItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var rows = new JsonArray();
        foreach (var item in items)
        {
            rows.Add(new JsonObject
            {
                ["sid"] = Int(item.Sid),
                ["eid"] = Int(SideCode(item.Side)),
                ["d1"] = Int(Face(item.Die1)),
                ["d2"] = Int(Face(item.Die2)),
                ["d3"] = Int(Face(item.Die3)),
                ["b"] = Int(item.Stake),
                ["rf"] = Int(item.Refund),
                ["po"] = Int(item.Payout),
                ["crt"] = Int(item.PlacedAtUnixMilliseconds),
            });
        }

        return Extension(new JsonObject { ["cmd"] = Int(TaiXiuClassicWire.BetHistory), ["aid"] = Int(TaiXiuClassicWire.Asset), ["items"] = rows });
    }

    /// <summary>
    /// 1011, a chat line: to everyone subscribed, at the pace the game host tells lines live — and to its sender in every
    /// case: the client shows nothing of its own until it comes back (TXMH:142-145, TaiXiuChatView.ts:141-153).
    /// </summary>
    public static JsonArray Chat(string from, string message) =>
        Extension(ChatLine(from, message, TaiXiuClassicWire.Chat));

    /// <summary>The minigame socket's error toast: <c>[5, {cmd: 1, mgs}]</c> (MiniGameNodeController.ts:892-897).</summary>
    public static JsonArray Error(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(TaiXiuClassicWire.Error), ["mgs"] = message });
    }

    private static JsonObject ChatLine(string from, string message, long? command = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(from);
        ArgumentNullException.ThrowIfNull(message);
        var line = new JsonObject();
        if (command is { } cmd)
        {
            line["cmd"] = Int(cmd);
        }

        // A null fu would make it a red system line (ChatItemView.ts:53-65): players' lines always name their writer.
        line["fu"] = from;
        line["mgs"] = message;
        return line;
    }

    /// <summary><c>gi</c>: one entry for asset 1, <c>B</c> Tài and <c>S</c> Xỉu, <c>b</c> only for the player's own bet.</summary>
    private static JsonArray BetInfo(TaiXiuSideTotals tai, TaiXiuSideTotals xiu, TaiXiuOwnBet? own)
    {
        var info = new JsonObject
        {
            ["aid"] = Int(TaiXiuClassicWire.Asset),
            ["B"] = new JsonObject { ["tB"] = Int(tai.Stake), ["tU"] = Int(tai.Players) },
            ["S"] = new JsonObject { ["tB"] = Int(xiu.Stake), ["tU"] = Int(xiu.Players) },
        };
        if (own is { } bet)
        {
            info["b"] = new JsonObject { ["eid"] = Int(SideCode(bet.Side)), ["v"] = Int(bet.Amount) };
        }

        return new JsonArray { info };
    }

    private static int SideCode(int side) =>
        side is TaiXiuClassicWire.Tai or TaiXiuClassicWire.Xiu ? side : throw new ArgumentOutOfRangeException(nameof(side), side, "eid is 1 (Tài) or 2 (Xỉu).");

    private static int Face(int die) =>
        die is >= 1 and <= 6 ? die : throw new ArgumentOutOfRangeException(nameof(die), die, "A die shows 1 to 6.");

    private static JsonArray Extension(JsonObject payload) => new() { Int(ExtensionResponse), payload };

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}
