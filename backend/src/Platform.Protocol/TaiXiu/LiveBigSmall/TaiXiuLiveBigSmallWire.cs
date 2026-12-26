using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Live;
using static Platform.Protocol.Live.LiveGenerationBFrame;

namespace Platform.Protocol.TaiXiu.LiveBigSmall;

/// <summary>
/// Tài Xỉu Live's gen-B version (gid 2305; the client's <c>vgmn_110</c>) on the generation-B Live socket (docs/cong/go88/HOP-DONG-LIVE.md
/// §2): its plugin, command numbers and gates. The client sends <c>["6", zone, Plugin, {cmd, …}]</c> and reads <c>[5, {cmd, …}]</c>
/// (<see cref="LiveGenerationBWire"/>, whose refusal codes it shares). TXLM = T099/TXLiveMessage.ts, TXLR = T099/TXLiveRequestHandle.ts, the
/// same in the Go88 and Hitclub sources.
/// </summary>
public static class TaiXiuLiveBigSmallWire
{
    /// <summary>TXLR:23-25.</summary>
    public const string Plugin = "taixiu_live_gateway_plugin";

    /// <summary>
    /// SUBSCRIBLE (TXLM:2): the table's snapshot, asked when the game opens, when a maintenance ends and when the page regains its focus
    /// (TXLR:29-37), answered with the same cmd.
    /// </summary>
    public const long Subscribe = 15000;

    /// <summary>UNSUBSCRIBLE (TXLM:3): the game closed (TXLR:38-43). No answer.</summary>
    public const long Unsubscribe = 15001;

    /// <summary>ADD_BETTING (TXLM:4): <c>{b, sid, aid: 1, eid}</c>, one chip's sum on one gate (TXLR:44-53); answered with the same cmd.</summary>
    public const long Bet = 15002;

    /// <summary>START_BETTING (TXLM:7): a round opens.</summary>
    public const long StartBetting = 15005;

    /// <summary>END_GAME (TXLM:8): the round's dice.</summary>
    public const long EndGame = 15006;

    /// <summary>UPDATE_BETTING (TXLM:9): the gates' totals, the same to every zone (the lead's question 3: no <c>b</c>).</summary>
    public const long UpdateBetting = 15007;

    /// <summary>CHAT (TXLM:10): <c>{mgs}</c> up (TXLR:57-63), the room's lines down.</summary>
    public const long Chat = 15008;

    /// <summary>FETCH_JACKPOT_HISTORY (TXLM:13): the jackpot's pops (TXLR:72-77).</summary>
    public const long JackpotHistory = 15011;

    /// <summary>JOIN_ROOM (TXLM:14): <c>{iM: true}</c>, sent before the first snapshot (TXLR:78-84; G T099/TXLiveController.ts:328-330).</summary>
    public const long JoinRoom = 15012;

    /// <summary>LEAVE_ROOM (TXLM:15): <c>{iM: true}</c> (TXLR:85-91). No answer.</summary>
    public const long LeaveRoom = 15013;

    /// <summary>
    /// TIP_DEALER (TXLM:19): <c>{eIds: [{eId, q: 1}], sid, aid: 1, dN, dI}</c>, one gift of the tab (TXLR:114-127; G T099/TXLiveController.ts:1391-1393).
    /// The page reads no answer to it (G:1069-1070): a tip shows as the room's tip line (15008, <c>c</c> 999).
    /// </summary>
    public const long Tip = 15017;

    /// <summary>
    /// UPDATE_BETTING_TX_LIVE: the game's icon in the lobby, on the MINIGAME socket (G T642/MessageCardGameHandler.ts:287, H T643/…:285), read
    /// by the icon whatever its window (T099/TXLiveMinigameNode.ts:164-187 in both sources).
    /// </summary>
    public const long LobbyIcon = 10003;

    /// <summary>The <c>gid</c> the lobby icon checks (GAME.TAIXIU_LIVESTREAM, MessageCardGameHandler.ts:112 in both sources).</summary>
    public const long LobbyGame = 10110;

    /// <summary>The gate Tài, <c>eid</c> 1 (Go88 T606/MiniGameData.ts:73-79): the rules' <c>Side.Tai</c>.</summary>
    public const long Tai = 1;

    /// <summary>The gate Xỉu, <c>eid</c> 2: the rules' <c>Side.Xiu</c>.</summary>
    public const long Xiu = 2;
}

/// <summary>
/// Its frames, each spelled as the client reads it. G = T099/TXLiveController.ts of the Go88 sources (Hitclub's a few lines up). Every
/// frame the page checks for a maintenance (15000, 15005, 15006, 15007: G:1388-1411) says <c>errC</c> (the lead's question 6).
/// </summary>
public sealed class TaiXiuLiveBigSmallFrames : ILiveGenerationBWire
{
    public static readonly TaiXiuLiveBigSmallFrames Instance = new();

    private TaiXiuLiveBigSmallFrames()
    {
    }

    public string Plugin => TaiXiuLiveBigSmallWire.Plugin;

    public long LobbyGame => TaiXiuLiveBigSmallWire.LobbyGame;

    public long SubscribeCommand => TaiXiuLiveBigSmallWire.Subscribe;

    public long UnsubscribeCommand => TaiXiuLiveBigSmallWire.Unsubscribe;

    public long BetCommand => TaiXiuLiveBigSmallWire.Bet;

    /// <summary>The page's 15010 (TXLM:12) is never sent by its live view.</summary>
    public long? RebetCommand => null;

    public long ChatCommand => TaiXiuLiveBigSmallWire.Chat;

    public long JackpotHistoryCommand => TaiXiuLiveBigSmallWire.JackpotHistory;

    public long JoinRoomCommand => TaiXiuLiveBigSmallWire.JoinRoom;

    public long LeaveRoomCommand => TaiXiuLiveBigSmallWire.LeaveRoom;

    public long? PlayerListCommand => null;

    public long TipCommand => TaiXiuLiveBigSmallWire.Tip;

    /// <summary>
    /// 15000 of the game under maintenance: <c>errC</c> 10005 on a snapshot of nothing. Its whole shape, never <c>{cmd, errC}</c>
    /// alone: the client reads <c>bs.length</c>, the history road and the chat history BEFORE it looks at <c>errC</c> (G:842-900,
    /// Hitclub's from :840; T095/TXController.ts:821-860), so a bare frame throws and the maintenance popup never shows. <c>gS</c> 1,
    /// waiting for a result, with no round: nothing counts down behind the popup, whose OK closes the game (G:1388-1400, Hitclub's
    /// from :1381).
    /// </summary>
    public JsonArray Maintenance() =>
        Of(TaiXiuLiveBigSmallWire.Subscribe, new JsonObject
        {
            ["sid"] = Whole(0),
            ["gS"] = Whole(1),
            ["rmT"] = Whole(0),
            ["tFB"] = Whole(0),
            ["tFP"] = Whole(0),
            ["htr"] = new JsonArray(),
            ["bs"] = new JsonArray(),
            ["cH"] = new JsonArray(),
            ["dlN"] = "",
            ["errC"] = Whole(LiveGenerationBWire.Maintenance),
        });

    /// <summary>
    /// 15000, the table (G:842-900): <c>gS</c> 1 waiting, 2 taking bets, 3 the result out (T095/TXController.ts:821-860); <c>tFP</c> 0 — a live
    /// table's paying phase lasts until the Dealer's next round, which nobody knows, and the page's live view reads it nowhere (its END_GAME
    /// draws no paying countdown: G:668-704) —; <c>d1..d3</c> and <c>wm</c> only on a phase 3 (T095/TXController.ts:824-856: with <c>d1</c> the
    /// road's last is the round shown); <c>mLC</c> the chat's longest line; <c>tJpV</c> the jackpot's pool, 0 while it is off (the page skips a 0,
    /// G:902); <c>tDC</c> the tip tab's gifts (G:899: the tab is on with it, off without — the maintenance snapshot has none); <c>cH</c> the
    /// room's lines (<see cref="LiveGenerationBFrame.HistoryLine"/>); no room count.
    /// </summary>
    public JsonArray Table(LiveGenerationBTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var body = new JsonObject
        {
            ["sid"] = Whole(table.SessionId),
            ["gS"] = Whole(table.Phase switch { LiveGenerationBPhase.Betting => 2, LiveGenerationBPhase.Result => 3, _ => 1 }),
            ["rmT"] = Whole(table.RemainingMilliseconds),
            ["tFB"] = Whole(table.BettingMilliseconds),
            ["tFP"] = Whole(0),
            ["htr"] = new JsonArray([.. table.History.Select(Road)]),
            ["bs"] = new JsonArray([.. table.Gates.Select(gate => (JsonNode)new JsonObject
            {
                ["eid"] = Whole(gate.Eid),
                ["b"] = Whole(gate.Own),
                ["bc"] = Whole(gate.Bettors),
                ["v"] = Whole(gate.Total),
            })]),
        };
        if (table.Result is { } result)
        {
            body["d1"] = Whole(result.Faces[0]);
            body["d2"] = Whole(result.Faces[1]);
            body["d3"] = Whole(result.Faces[2]);
            body["wm"] = Whole(table.Won);
        }

        body["dlN"] = table.DealerName;
        body["tDC"] = LiveGenerationBGifts.Desk();
        body["cH"] = new JsonArray([.. table.Chat.Select(line => (JsonNode)HistoryLine(line))]);
        body["mLC"] = Whole(LiveGenerationBWire.MostChatLength);
        body["tJpV"] = Whole(table.Jackpot);
        body["errC"] = Whole(0);
        return Of(TaiXiuLiveBigSmallWire.Subscribe, body);
    }

    /// <summary>15005, a round opens (G:972-981): its window and what is left of it, in milliseconds.</summary>
    public JsonArray Start(long sessionId, long bettingMilliseconds, long remainingMilliseconds, string dealerName, bool closed) =>
        Of(TaiXiuLiveBigSmallWire.StartBetting, new JsonObject
        {
            ["sid"] = Whole(sessionId),
            ["tFB"] = Whole(bettingMilliseconds),
            ["rmTSed"] = Whole(remainingMilliseconds),
            ["dlN"] = dealerName,
            ["errC"] = Whole(ErrorCodeOf(closed)),
        });

    /// <summary>15007, the gates' totals to every zone (G:906-971): <c>bc</c> and <c>v</c>, never a player's own; no room count.</summary>
    public JsonArray Totals(IReadOnlyList<LiveGenerationBGate> gates, long users, string dealerName, bool closed)
    {
        ArgumentNullException.ThrowIfNull(gates);
        return Of(TaiXiuLiveBigSmallWire.UpdateBetting, new JsonObject
        {
            ["bs"] = new JsonArray([.. gates.Select(gate => (JsonNode)new JsonObject { ["eid"] = Whole(gate.Eid), ["bc"] = Whole(gate.Bettors), ["v"] = Whole(gate.Total) })]),
            ["dlN"] = dealerName,
            ["errC"] = Whole(ErrorCodeOf(closed)),
        });
    }

    /// <summary>15002, the player's own gates after its bet (G:982-992): <c>b</c> its total on the gate, <c>v</c> and <c>bc</c> the gate's.</summary>
    public JsonArray Bet(IReadOnlyList<LiveGenerationBGate> held)
    {
        ArgumentNullException.ThrowIfNull(held);
        return Of(TaiXiuLiveBigSmallWire.Bet, new JsonObject
        {
            ["bs"] = new JsonArray([.. held.Select(gate => (JsonNode)new JsonObject
            {
                ["eid"] = Whole(gate.Eid),
                ["b"] = Whole(gate.Own),
                ["v"] = Whole(gate.Total),
                ["bc"] = Whole(gate.Bettors),
            })]),
        });
    }

    /// <summary>
    /// 15006, the dice (G:1036-1066): <c>wm</c> what the zone's own player got back on the round, 0 for everyone else. The jackpot:
    /// <c>iJp</c> whether the round popped it — the page plays the pop, counting up to <c>jpV</c>, the player's own share, and after 4 s its
    /// meter to <c>tJpV</c>, the pool the pop left (G:1051-1056, 1440-1470) —, else <c>tJpV</c> is where the meter runs to (G:1058-1060).
    /// The page reads no gate here: only the history names it.
    /// </summary>
    public JsonArray Finish(LiveGenerationBResult result, long won, LiveGenerationBJackpot jackpot, string dealerName, bool closed)
    {
        ArgumentNullException.ThrowIfNull(result);
        return Of(TaiXiuLiveBigSmallWire.EndGame, new JsonObject
        {
            ["d1"] = Whole(result.Faces[0]),
            ["d2"] = Whole(result.Faces[1]),
            ["d3"] = Whole(result.Faces[2]),
            ["wm"] = Whole(won),
            ["jpV"] = Whole(jackpot.Share),
            ["iJp"] = jackpot.PoppedEid is not null,
            ["tJpV"] = Whole(jackpot.Pool),
            ["dlN"] = dealerName,
            ["errC"] = Whole(ErrorCodeOf(closed)),
        });
    }

    /// <summary>
    /// 15008, a line of the room (G:993-1035): a player's with its name and a stamp the page has not seen just before (it drops a line whose
    /// <c>tst</c> is the last one's); a red line without either.
    /// </summary>
    public JsonArray Chat(LiveGenerationBChatLine line) => ChatLine(TaiXiuLiveBigSmallWire.Chat, line);

    /// <summary>
    /// 15011, the jackpot's history; empty, the page says "Chưa có lịch sử nổ hũ" (G:1085-1086). Each pop: <c>sid</c>, <c>eid</c> the side,
    /// <c>tB</c> what the listed names staked on it, <c>tJpV</c> what popped, <c>us {u, jpV, tB}</c>, <c>T</c> when, a text
    /// (T097/ItemLSHuTaiXIu.ts:18-89).
    /// </summary>
    /// <remarks>
    /// 🔴 <c>eid</c> is a NUMBER here, 1 Tài: the Live popup's cell is its own (T100/TableCellLSHTaiXiuLive.ts:10, <c>1 === eid</c>), and the
    /// popup's two percentages count 1 and 2 (T099/PopupTXLiveLSHu.ts:15-26). The word of Tài Xỉu's own 1013 reads "Xỉu" on every line.
    /// </remarks>
    public JsonArray JackpotHistory(IReadOnlyList<LiveGenerationBPop> pops)
    {
        ArgumentNullException.ThrowIfNull(pops);
        return Of(TaiXiuLiveBigSmallWire.JackpotHistory, new JsonObject
        {
            ["jpl"] = new JsonArray([.. pops.Select(pop => (JsonNode)new JsonObject
            {
                ["sid"] = Whole(pop.SessionId),
                ["eid"] = Whole(pop.Eid is TaiXiuLiveBigSmallWire.Tai or TaiXiuLiveBigSmallWire.Xiu
                    ? pop.Eid
                    : throw new InvalidOperationException($"Tài Xỉu Live's pop of session {pop.SessionId} names side {pop.Eid}.")),
                ["tB"] = Whole(pop.Shares.Sum(share => share.Staked)),
                ["tJpV"] = Whole(pop.Amount),
                ["us"] = new JsonArray([.. pop.Shares.Select(share => (JsonNode)new JsonObject
                {
                    ["u"] = share.Name,
                    ["jpV"] = Whole(share.Won),
                    ["tB"] = Whole(share.Staked),
                })]),
                ["T"] = pop.LocalTime.ToString(PopTimeFormat, CultureInfo.InvariantCulture),
            })]),
        });
    }

    /// <summary>cmd 1, a refusal (MGN:943-968): <paramref name="code"/> and its words.</summary>
    public JsonArray Refusal(long code, string words) => Of(LiveGenerationBWire.Error, new JsonObject { ["c"] = Whole(code), ["mgs"] = words });

    public JsonArray? RoomCount(long users) => null;

    public JsonArray? Players(IReadOnlyList<LiveGenerationBPlayer> players) => null;

    /// <summary>
    /// 10003 to the lobby icon (T099/TXLiveMinigameNode.ts:164-187, the same lines in both sources), <c>{gid, rmT?, r?, errC}</c>: <c>rmT</c>
    /// (ms) sets its countdown and clears the last result (:169-177), <c>r {d1, d2, d3}</c> lights Tài or Xỉu (:178-182), <c>errC</c> 10005
    /// marks the game under maintenance and anything else ends it (:183; T606/GameConfigManager.ts checkMaintenance, G:677-691, H:669-683).
    /// No <c>bs</c> (the lead of the portals, L4d question 2): the icon reads the totals only with the profile's
    /// <c>isShowMoneyEntryBetTaiXiuLive</c> (T606/MiniGameData.ts:67), which is false unless sent (GameConfigManager.ts:396) — ours sends none.
    /// Under maintenance, the code alone.
    /// </summary>
    public JsonArray Lobby(LiveGenerationBLobby lobby)
    {
        ArgumentNullException.ThrowIfNull(lobby);
        var body = new JsonObject { ["gid"] = Whole(TaiXiuLiveBigSmallWire.LobbyGame) };
        if (!lobby.Closed)
        {
            if (lobby.RemainingMilliseconds is { } left && left > 0)
            {
                body["rmT"] = Whole(left);
            }

            if (lobby.Result is { } dice)
            {
                body["r"] = new JsonObject { ["d1"] = Whole(dice.Faces[0]), ["d2"] = Whole(dice.Faces[1]), ["d3"] = Whole(dice.Faces[2]) };
            }
        }

        body["errC"] = Whole(ErrorCodeOf(lobby.Closed));
        return Of(TaiXiuLiveBigSmallWire.LobbyIcon, body);
    }

    private static JsonNode Road(LiveGenerationBResult dice) =>
        new JsonObject { ["d1"] = Whole(dice.Faces[0]), ["d2"] = Whole(dice.Faces[1]), ["d3"] = Whole(dice.Faces[2]), ["sid"] = Whole(dice.SessionId) };
}
