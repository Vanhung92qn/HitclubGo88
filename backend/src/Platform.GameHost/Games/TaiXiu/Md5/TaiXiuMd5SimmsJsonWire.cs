using System.Text.Json.Nodes;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Md5;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Md5;

namespace Platform.GameHost.Games.TaiXiu.Md5;

/// <summary>
/// Tài Xỉu MD5 on the generation-B clients' wire (Go88, Hitclub; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3): the game the narrator tells
/// is the family's, its frames are this version's. Abbreviations are the contract's (TXM = <c>T105/TaiXiuMd5Controller.ts</c>, MGN =
/// <c>T589/MiniGameNode.ts</c>, CHC5 = <c>T106/ChatControllerMD5.ts</c>, LSH5 = <c>T106/PopupTaiXIuLSHuMD5.ts</c>).
/// <list type="bullet">
/// <item>A round is committed before its bets (<see cref="ShowsCommitment"/>): its md5 with its opening (2005) and in a snapshot that
/// takes bets; its result string <c>rs</c> with its close (2006) and in a snapshot that shows its result.</item>
/// <item>The close is ONE frame per zone, with what its player gets back (<c>wm</c>, TXM:784): no settlement frame before it.</item>
/// <item>No jackpot: <c>tJpV</c> 0 and <c>iJp</c> false wherever the client reads them unconditionally (TXM:764, 784) — the window's
/// jackpot node is off in the prefab (contract §3.8) —, <c>jpL</c> empty.</item>
/// <item>Its lobby icon follows the round (<see cref="ShowsLobby"/>; TXN5 = <c>T103/TXMd5MinigameNode.ts</c>, contract §3.10): 2011 and
/// Tài Xỉu's 1015 wrapping 2005, 2007 and 2006 — no md5, no <c>rs</c>, no money but each side's total.</item>
/// <item>One error frame for every refusal, <c>c</c> 2001 (MGN:947-949): the MD5 window's popup.</item>
/// <item>The lobby's ticker tells a settled round's big winners (<see cref="BigWinLine"/>; cmd 10, docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3.11).</item>
/// </list>
/// The family's frames this client never asks for — 1002, 1003, 1004, the bet history — and those MD5 answers with its own request
/// (2009's session detail) are not built here: each throws.
/// </summary>
internal sealed class TaiXiuMd5SimmsJsonWire : ITaiXiuWire
{
    private const long ExtensionResponse = 5;

    public static TaiXiuMd5SimmsJsonWire Instance { get; } = new();

    private TaiXiuMd5SimmsJsonWire()
    {
    }

    public string Plugin => TaiXiuMd5Wire.Plugin;

    public bool ShowsJackpot => false;

    public bool ShowsCommitment => true;

    public bool ShowsLobby => true;

    /// <summary>
    /// The lobby ticker's line for MD5's big winners, the lead's text (Phiếu A F4, Q4, 2026-12-17): Tài Xỉu 100's with the version's name, so
    /// the ticker tells the two games apart. Its winners are the round's people, by what its settlement paid them, and — the lead's way B,
    /// 2026-12-17 — the virtual table's guests on the winning side, by the round's own plan (TaiXiuMd5DrawnRound.WinnersOf): one line-up, as
    /// Tài Xỉu 100's. MD5 has no bot betting and no crowd pool.
    /// </summary>
    public string? BigWinLine => "Tài Xỉu MD5 %c thắng %y";

    /// <summary>The 2009 request writes its <c>sid</c> and <c>aid</c> as strings (TXR:61-67 = T104/TaiXiuMD5RequestHandle.ts).</summary>
    public bool TryReadNumber(JsonNode? node, out long value) => FrameValues.TryIntegerOrDigits(node, out value);

    /// <summary>
    /// 2000, the snapshot (TXM:711-765; <c>resetSession</c> TXM:886-911; contract §3.1). Always <c>sid</c>, <c>gS</c>, <c>rmT</c>,
    /// <c>tFB</c>, <c>tFP</c>, <c>htr</c> (the closed rounds, oldest first), <c>bs</c> (both sides, each with <c>bc</c> — an entry without
    /// it is skipped, TXM:995 — and the receiver's own <c>b</c>), <c>cH</c> (an array: CHC5:97-130 iterates it) and <c>tJpV</c>.
    /// <list type="bullet">
    /// <item>Taking bets (gS 2): the round's <c>md5</c> — the client reads it only when the frame has no <c>rs</c> (TXM:750).</item>
    /// <item>Showing the result (gS 3): the dice shown at the root, <c>rs</c>, and <c>wm</c> — what the round returns to the receiver. A
    /// result-phase snapshot without this round's dice is NEVER sent: the client would pop the last of <c>htr</c> and show the round before
    /// as this one's (TXM:889, 903-908). Without them, or without <c>rs</c>, the snapshot says gS 1: the window draws nothing until the next
    /// 2005 (TXM:889-890).</item>
    /// <item>Waiting (gS 1): neither; a round refunded, or one past its close time that has not closed yet.</item>
    /// </list>
    /// Never the dice, the key or the <c>rs</c> of a round still taking bets (contract §6): the snapshot has none of them to give.
    /// </summary>
    public JsonArray Snapshot(TaiXiuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.RemainingMilliseconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(snapshot), snapshot.RemainingMilliseconds, "rmT is never negative.");
        }

        var (phase, shown) = Shown(snapshot);
        var history = new JsonArray();
        foreach (var result in snapshot.History)
        {
            history.Add(new JsonObject
            {
                ["sid"] = Int(result.Sid),
                ["d1"] = Int(Face(result.Die1)),
                ["d2"] = Int(Face(result.Die2)),
                ["d3"] = Int(Face(result.Die3)),
            });
        }

        var chat = new JsonArray();
        foreach (var line in snapshot.Chat)
        {
            chat.Add(ChatLine(line.From, line.Message));
        }

        var own = snapshot.Own;
        var body = new JsonObject
        {
            ["cmd"] = Int(TaiXiuMd5Wire.Subscribe),
            ["sid"] = Int(snapshot.Sid),
            ["gS"] = Int((long)phase),
            ["rmT"] = Int(snapshot.RemainingMilliseconds),
            ["tFB"] = Int(snapshot.BettingMilliseconds),
            ["tFP"] = Int(snapshot.PayingMilliseconds),
            ["htr"] = history,
            ["bs"] = new JsonArray
            {
                Side(TaiXiuMd5Wire.Tai, snapshot.Tai, own is { Side: TaiXiuMd5Wire.Tai } tai ? tai.Amount : 0),
                Side(TaiXiuMd5Wire.Xiu, snapshot.Xiu, own is { Side: TaiXiuMd5Wire.Xiu } xiu ? xiu.Amount : 0),
            },
            ["cH"] = chat,
            ["tJpV"] = Int(0),
        };

        if (phase == TaiXiuPhase.Betting && snapshot.Md5 is { } md5)
        {
            body["md5"] = Md5(md5);
        }

        if (shown is { } dice)
        {
            body["d1"] = Int(Face(dice.Die1));
            body["d2"] = Int(Face(dice.Die2));
            body["d3"] = Int(Face(dice.Die3));
            body["rs"] = snapshot.ResultString;
            body["wm"] = Int(own?.Returned ?? 0);
        }

        return Frame(body);
    }

    /// <summary>
    /// 2005, a round opens (TXM:766-779): <c>startNewGame</c>, the md5 shown from now on. The betting time is the last snapshot's
    /// <c>tFB</c> (TXM:736, 762). Nothing else: the client zeroes its labels itself (the lead's Q6, 2026-12-14).
    /// </summary>
    public JsonArray Committed(long sid, string md5) =>
        Frame(new JsonObject { ["cmd"] = Int(TaiXiuMd5Wire.NewRound), ["sid"] = Int(sid), ["md5"] = Md5(md5) });

    /// <summary>
    /// 2006, the close to one zone (TXM:780-804; contract §3.3): the dice shown, <c>rs</c>, <c>wm</c> what this zone's player gets back,
    /// <c>tJpV</c> 0 (set unconditionally, TXM:784), <c>iJp</c> false (true plays the jackpot, TXM:1362-1375), <c>jpV</c> 0 (kept),
    /// <c>tUB</c> and <c>tUS</c> each side's players (read only together, TXM:795-803). Never <c>gBB</c>: any value but 0 writes ONE
    /// number over both sides' totals (TXM:793-794), the balanced game's mark — this one balances nothing.
    /// </summary>
    public JsonArray Revealed(TaiXiuMd5Result result, long returned)
    {
        ArgumentException.ThrowIfNullOrEmpty(result.ResultString);
        ArgumentOutOfRangeException.ThrowIfNegative(returned);
        return Frame(new JsonObject
        {
            ["cmd"] = Int(TaiXiuMd5Wire.Result),
            ["d1"] = Int(Face(result.Die1)),
            ["d2"] = Int(Face(result.Die2)),
            ["d3"] = Int(Face(result.Die3)),
            ["rs"] = result.ResultString,
            ["wm"] = Int(returned),
            ["tJpV"] = Int(0),
            ["iJp"] = false,
            ["jpV"] = Int(0),
            ["tUB"] = Int(result.TaiPlayers),
            ["tUS"] = Int(result.XiuPlayers),
        });
    }

    /// <summary>
    /// 2006 of a round refunded whole, to every zone: <c>ended</c> false, no dice, no <c>rs</c>, <c>wm</c> 0 — the client stops the round
    /// (gameState 3, TXM:784) and waits for the next 2005. No <c>errMsg</c>: the refund's words go to its bettors alone, as the error frame
    /// (<see cref="Error"/>), which opens the same popup (MGN:947-949 ⇒ TXM:286; the lead's Q2, 2026-12-14). <c>tJpV</c>, <c>iJp</c>,
    /// <c>jpV</c> as every 2006: the client reads them whatever the frame says.
    /// </summary>
    public JsonArray RoundVoided() =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(TaiXiuMd5Wire.Result),
            ["ended"] = false,
            ["wm"] = Int(0),
            ["tJpV"] = Int(0),
            ["iJp"] = false,
            ["jpV"] = Int(0),
        });

    /// <summary>2007, the live totals (TXM:812-820 ⇒ <c>updateBetInfo</c> TXM:989-1023): each side's money <c>v</c> and players <c>bc</c>.</summary>
    public JsonArray Totals(TaiXiuSideTotals tai, TaiXiuSideTotals xiu) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(TaiXiuMd5Wire.Totals),
            ["bs"] = new JsonArray { Side(TaiXiuMd5Wire.Tai, tai, null), Side(TaiXiuMd5Wire.Xiu, xiu, null) },
        });

    /// <summary>
    /// 2002, a bet taken (TXM:805-811 ⇒ <c>updateMyPlayerBetting</c> TXM:1464-1486): <c>b</c> the player's own total on the side this
    /// round — the client sets its label to it, and says "Đặt cược thành công!" for any <c>b</c> above 0. The side's money and players are
    /// not read here: 2007 tells them.
    /// </summary>
    public JsonArray BetAccepted(int side, long playerSideStake, long sideStake, long sidePlayers) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(TaiXiuMd5Wire.Bet),
            ["bs"] = new JsonArray { new JsonObject { ["eid"] = Int(SideCode(side)), ["b"] = Int(playerSideStake) } },
        });

    public JsonArray BetRefused(string message) => Error(message);

    /// <summary>
    /// The error frame <c>[5,{cmd:1, c:2001, mgs}]</c> (contract §3.9): MGN:943-949 reads <c>mgs</c> — an empty one shows nothing — and
    /// sends <c>c</c> 2001 to the MD5 window's popup (TXM:268, 286). Shown only while the minigame panel is on (<c>isActiveMiniGame</c>,
    /// MGN:895).
    /// </summary>
    public JsonArray Error(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Frame(new JsonObject { ["cmd"] = Int(TaiXiuMd5Wire.Error), ["c"] = Int(TaiXiuMd5Wire.ErrorCode), ["mgs"] = message });
    }

    /// <summary>2008, a chat line told live (TXM:821-845): <c>c</c> 0 — anything else is a system line —, <c>fu</c> its writer, <c>mgs</c>.</summary>
    public JsonArray Chat(string from, string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(from);
        ArgumentNullException.ThrowIfNull(message);
        return Frame(new JsonObject { ["cmd"] = Int(TaiXiuMd5Wire.Chat), ["c"] = Int(0), ["fu"] = from, ["mgs"] = message });
    }

    /// <summary>
    /// 2010, the jackpot's history: always empty — MD5 has none, and the button that asks is under a node the prefab keeps off (contract
    /// §3.8). Never <c>pBig</c> or <c>pSl</c>: both 0 print "NaN%" (LSH5:35-41).
    /// </summary>
    public JsonArray JackpotHistory(TaiXiuJackpotPage? page, BusinessCalendar calendar) =>
        Frame(new JsonObject { ["cmd"] = Int(TaiXiuMd5Wire.JackpotHistory), ["jpL"] = new JsonArray() });

    public JsonArray NewRound(long sid) => throw NotThisWire("1002: a round opens with 2005 (Committed)");

    public JsonArray Result(int die1, int die2, int die3, long? jackpotShown, long? popped) => throw NotThisWire("1003: the close is 2006 (Revealed)");

    public JsonArray SettlementForBettor(long returned, long refund, long stake, long matched) => throw NotThisWire("1004: the close is 2006 (Revealed)");

    public JsonArray SettlementForWatcher(long matched) => throw NotThisWire("1004: the close is 2006 (Revealed)");

    public JsonArray SessionDetail(long sid, int die1, int die2, int die3, long openedAtUnixMilliseconds, IReadOnlyList<TaiXiuSessionBet> bets) =>
        throw NotThisWire("1007: MD5's session detail is 2009, answered by its own request");

    /// <summary>
    /// 2009 of a session that has not ended — still running, closed and not yet paid, unknown, or a request that could not be served —:
    /// <c>{sid, ended:false, bs:[]}</c> under a session at or past the one the client shows, which then says "Phiên chưa kết thúc" and reads
    /// nothing else (TXM:847-850; contract §3.7). The caller names that session (<see cref="TaiXiuMd5SessionDetailCommand"/>).
    /// </summary>
    public JsonArray SessionNotEnded(long sid) =>
        Frame(new JsonObject { ["cmd"] = Int(TaiXiuMd5Wire.SessionDetail), ["sid"] = Int(sid), ["ended"] = false, ["bs"] = new JsonArray() });

    /// <summary>
    /// 2009 of an ENDED session (TXM:846-861 ⇒ <c>TKP5.showPopUp</c> TKP5:127-243; contract §3.7): <c>sid</c>, <c>st</c> when it opened (ms;
    /// the popup prints its time, TKP5:145-146), <c>md5</c> the one it showed before its bets, and <c>bs</c> its bets — one entry a player,
    /// <c>{dn, bs:[{eid, b, crt}]}</c>, each bet a line, <c>crt</c> in ms: the popup splits them by <c>eid</c> and sorts by <c>crt</c> or
    /// <c>b</c> (TKP5:151-182). Settled: <c>ended</c> true, the dice shown and their <c>rs</c>. Refunded whole: <c>ended</c> false — "Phiên lỗi -
    /// Hoàn tiền" in place of the dice (TKP5:128) — and neither dice nor <c>rs</c>: an empty one turns its copy button off (TKP5:233-242).
    /// </summary>
    public static JsonArray SessionDetail(Md5Session session)
    {
        ArgumentNullException.ThrowIfNull(session);
        // A player's entry where their first bet is, with every bet of theirs.
        var bs = new JsonArray();
        var byPlayer = new Dictionary<long, JsonArray>();
        foreach (var bet in session.Bets)
        {
            if (!byPlayer.TryGetValue(bet.PlayerId, out var lines))
            {
                lines = [];
                byPlayer.Add(bet.PlayerId, lines);
                bs.Add(new JsonObject { ["dn"] = bet.DisplayName, ["bs"] = lines });
            }

            lines.Add(new JsonObject
            {
                ["eid"] = Int(SideCode((int)bet.Side)),
                ["b"] = Int(bet.Amount),
                ["crt"] = Int(bet.PlacedAt.ToUnixTimeMilliseconds()),
            });
        }

        var body = new JsonObject
        {
            ["cmd"] = Int(TaiXiuMd5Wire.SessionDetail),
            ["sid"] = Int(session.Sid),
            ["ended"] = session.Settled,
            ["st"] = Int(session.OpensAt.ToUnixTimeMilliseconds()),
            ["md5"] = Md5(session.Md5),
            ["bs"] = bs,
        };
        if (session is { Shown: { } dice, ResultString: { } resultString })
        {
            body["d1"] = Int(Face(dice.First));
            body["d2"] = Int(Face(dice.Second));
            body["d3"] = Int(Face(dice.Third));
            body["rs"] = resultString;
        }

        return Frame(body);
    }

    public JsonArray BetHistory(IReadOnlyList<TaiXiuHistoryItem> items) => throw NotThisWire("1009: the client reads its bet history over REST (vgmn_101)");

    /// <summary>
    /// 2011, the lobby icon's snapshot (TXN5:254-283 reads it at the root): <c>gS</c>, <c>rmT</c> it counts down, <c>tFB</c> — kept, the
    /// count each 2005 starts from (TXN5:261, 299) —, <c>tFP</c> (read unconditionally, TXN5:255), and <c>bs</c> each side's money: without
    /// it, or <c>gBB</c>, the bubble zeroes both totals (TXN5:263-281), the lobby tile's labels with them (LobbyViewController.ts:1028-1037).
    /// In the result phase alone, and only with the round's own dice and <c>rs</c> as the window's 2000 (<see cref="Shown"/>), the dice at the
    /// root: the bubble shows Tài or Xỉu. Never the md5 or <c>rs</c>: the bubble reads neither, and the dice of a round still taking bets are
    /// not in a snapshot to give (CLAUDE.md rule 17).
    /// </summary>
    public JsonArray LobbySnapshot(TaiXiuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.RemainingMilliseconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(snapshot), snapshot.RemainingMilliseconds, "rmT is never negative.");
        }

        var (phase, shown) = Shown(snapshot);
        var body = new JsonObject
        {
            ["cmd"] = Int(TaiXiuMd5Wire.LobbySnapshot),
            ["gS"] = Int((long)phase),
            ["rmT"] = Int(snapshot.RemainingMilliseconds),
            ["tFB"] = Int(snapshot.BettingMilliseconds),
            ["tFP"] = Int(snapshot.PayingMilliseconds),
            ["bs"] = LobbySides(snapshot.Tai.Stake, snapshot.Xiu.Stake),
        };

        if (shown is { } dice)
        {
            body["d1"] = Int(Face(dice.Die1));
            body["d2"] = Int(Face(dice.Die2));
            body["d3"] = Int(Face(dice.Die3));
        }

        return Frame(body);
    }

    /// <summary>1015 <c>{d:{cmd:2005}}</c>: the bubble zeroes both totals and counts down from the <c>tFB</c> it kept (TXN5:208-209, 296-306).</summary>
    public JsonArray LobbyNewRound() => LobbyUpdate(new JsonObject { ["cmd"] = Int(TaiXiuMd5Wire.NewRound) });

    /// <summary>1015 <c>{d:{cmd:2007, bs}}</c>: each side's money (TXN5:187-206). Never <c>gBB</c>, as the window's 2007.</summary>
    public JsonArray LobbyTotals(long taiStake, long xiuStake) =>
        LobbyUpdate(new JsonObject { ["cmd"] = Int(TaiXiuMd5Wire.Totals), ["bs"] = LobbySides(taiStake, xiuStake) });

    /// <summary>
    /// 1015 <c>{d:{cmd:2006, d1, d2, d3}}</c>: the dice shown — the bubble shows Tài or Xỉu while the window is closed, and keeps them for
    /// the window (TXN5:211-212, 284-295). Told with the window's 2006, after the COMMIT that closed the round. No <c>rs</c>, no money: the
    /// bubble reads neither, and the matched total is the balanced game's — this one balances nothing.
    /// </summary>
    public JsonArray LobbyClose(int die1, int die2, int die3, long matched) =>
        LobbyUpdate(new JsonObject
        {
            ["cmd"] = Int(TaiXiuMd5Wire.Result),
            ["d1"] = Int(Face(die1)),
            ["d2"] = Int(Face(die2)),
            ["d3"] = Int(Face(die3)),
        });

    private static NotSupportedException NotThisWire(string what) => new($"Tài Xỉu MD5's wire has no {what}.");

    /// <summary>
    /// The phase a snapshot says and the result it shows — the window's 2000 and the icon's 2011 alike: the result phase only with this
    /// round's dice (the last of <c>htr</c> IS this round then, TaiXiuSnapshot.History) and its <c>rs</c>, read with its close; without them
    /// gS 1, nothing shown (TXM:889-890).
    /// </summary>
    private static (TaiXiuPhase Phase, TaiXiuPastResult? Shown) Shown(TaiXiuSnapshot snapshot)
    {
        if (snapshot.Phase != TaiXiuPhase.Result)
        {
            return (snapshot.Phase, null);
        }

        return snapshot.History is [.., var last] && last.Sid == snapshot.Sid && snapshot.ResultString is not null
            ? (TaiXiuPhase.Result, last)
            : (TaiXiuPhase.Waiting, null);
    }

    /// <summary>Each side's money as the bubble reads it, <c>[{eid, v}]</c>: Tài's <c>eid</c> 1, anything else Xỉu's (TXN5:190-197).</summary>
    private static JsonArray LobbySides(long taiStake, long xiuStake) =>
    [
        new JsonObject { ["eid"] = Int(TaiXiuMd5Wire.Tai), ["v"] = Int(taiStake) },
        new JsonObject { ["eid"] = Int(TaiXiuMd5Wire.Xiu), ["v"] = Int(xiuStake) },
    ];

    /// <summary>Tài Xỉu's 1015, <c>[5,{cmd:1015, d}]</c>: the MD5 bubble reads <c>d.cmd</c> 2005, 2006, 2007 (TXN5:185-213), Tài Xỉu's 1002, 1004, 1008.</summary>
    private static JsonArray LobbyUpdate(JsonObject change) => Frame(new JsonObject { ["cmd"] = Int(TaiXiuMd5Wire.LobbyUpdate), ["d"] = change });

    /// <summary>
    /// One side in <c>bs</c>: <c>eid</c>, <c>v</c> its money, <c>bc</c> its players; <c>b</c> the receiver's own stake on it, in a
    /// snapshot alone (TXM:995-1012).
    /// </summary>
    private static JsonObject Side(int eid, TaiXiuSideTotals totals, long? own)
    {
        var side = new JsonObject { ["eid"] = Int(eid), ["v"] = Int(totals.Stake), ["bc"] = Int(totals.Players) };
        if (own is { } stake)
        {
            side["b"] = Int(stake);
        }

        return side;
    }

    /// <summary>A chat line, <c>{fu, mgs}</c>: a null <c>fu</c> breaks the client's compare (TXM:829), a player's line names its writer.</summary>
    private static JsonObject ChatLine(string from, string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(from);
        ArgumentNullException.ThrowIfNull(message);
        return new JsonObject { ["fu"] = from, ["mgs"] = message };
    }

    /// <summary>An md5 as the commitment holds it: 32 lower-case hex digits (V581's CHECK writes no other).</summary>
    private static string Md5(string md5) =>
        md5 is { Length: 32 } && md5.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')
            ? md5
            : throw new ArgumentException("An md5 is 32 lower-case hex digits.", nameof(md5));

    private static int SideCode(int side) =>
        side is TaiXiuMd5Wire.Tai or TaiXiuMd5Wire.Xiu ? side : throw new ArgumentOutOfRangeException(nameof(side), side, "eid is 1 (Tài) or 2 (Xỉu).");

    private static int Face(int die) =>
        die is >= 1 and <= 6 ? die : throw new ArgumentOutOfRangeException(nameof(die), die, "A die shows 1 to 6.");

    private static JsonArray Frame(JsonObject body) => [Int(ExtensionResponse), body];

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}
