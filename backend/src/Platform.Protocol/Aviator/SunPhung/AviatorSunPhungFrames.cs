using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Dual;

namespace Platform.Protocol.Aviator.SunPhung;

/// <summary>
/// Aviator's frames, each spelled exactly as the client reads it, each through <see cref="DualFrames.Extension"/> (gid 506,
/// written last; the client ignores it). Contract: docs/HOP-DONG-AVIATOR.md. Every name is written out, no naming policy:
/// <c>gS</c>, <c>rmT</c>, <c>dN</c>, <c>As</c> are case-exact. A rate is whole hundredths everywhere but here: on the wire it
/// is a number of two decimals.
/// </summary>
public static class AviatorSunPhungFrames
{
    /// <summary>SUBSCRIBE_INFO answered: the client does nothing with it (AviatorNetWorkHandler.ts:319-320), the table follows.</summary>
    public static JsonArray Subscribed() => Frame(new JsonObject { ["cmd"] = Int(DualWire.Subscribe) });

    /// <summary>UNSUBSCRIBE_INFO answered: this is what closes the socket and goes back to the lobby (AviatorController.ts:177-181).</summary>
    public static JsonArray Left() => Frame(new JsonObject { ["cmd"] = Int(DualWire.Unsubscribe) });

    /// <summary>
    /// INGAME_JOIN_TABLE_INFOS (AviatorController.ts:183-203, AviatorDataManager.ts:233-249). <c>gr</c> and <c>r</c> are read
    /// unchecked: always sent. <c>gsr</c>, <c>tFS</c>, <c>tfb</c> pin the client's own numbers to the server's.
    /// </summary>
    public static JsonArray Table(AviatorSunPhungTable table, AviatorSunPhungPace pace)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);
        var results = new JsonArray();
        foreach (var rate in table.Results)
        {
            results.Add(Rate(rate));
        }

        var open = new JsonArray();
        foreach (var stake in table.OpenStakes)
        {
            open.Add(new JsonObject { ["eid"] = Int(stake.Panel), ["v"] = Int(stake.Stake) });
        }

        var payload = new JsonObject
        {
            ["cmd"] = Int(DualWire.JoinTableInfo),
            ["gS"] = Int((long)table.Phase),
            ["sid"] = Int(table.RoundNumber),
            ["rmT"] = Int(table.RemainingMilliseconds),
            ["rs"] = Rate(table.Rate),
            ["cL"] = Int(table.Lane),
            ["cji"] = Int(table.Feathers),
            ["gr"] = results,
            ["r"] = Lines(table.Bets),
            ["tb"] = Int(table.Totals.Staked),
            ["twm"] = Int(table.Totals.Won),
            ["uC"] = Int(table.Totals.Bettors),
            ["ruc"] = Int(table.InRoom),
            ["ps"] = open,
            ["gsr"] = pace.Speed,
            ["tFS"] = Int(pace.RestMilliseconds),
            ["tfb"] = Int(pace.BettingMilliseconds),
            ["mz"] = Int(Music(table.RoundNumber)),
        };
        if (pace.JackpotRestMilliseconds > 0)
        {
            payload["tfjp"] = Int(pace.JackpotRestMilliseconds);
        }

        if (table.FlownSeconds is { } flown)
        {
            payload["T"] = flown;
        }

        return Frame(payload);
    }

    /// <summary>START_GAME (AviatorGamePlay.ts:175-177; AviatorGamePlayPanel.ts:402-404): the music and the round's number, no state.</summary>
    public static JsonArray StartGame(long roundNumber) =>
        Frame(new JsonObject { ["cmd"] = Int(AviatorSunPhungWire.StartGame), ["sid"] = Int(roundNumber), ["mz"] = Int(Music(roundNumber)) });

    /// <summary>START_FLYING with <c>isR</c> 0: the take-off (AviatorGamePlay.ts:158-161).</summary>
    public static JsonArray TakeOff() => Frame(new JsonObject { ["cmd"] = Int(AviatorSunPhungWire.StartFlying), ["isR"] = Int(0) });

    /// <summary>
    /// FLYING (AviatorController.ts:205-216): one moment of the sky. The client draws the rate by itself and keeps <c>aM</c>
    /// as the last it saw: a crash's is the crash point. The crash frame is sent only after the crash is committed.
    /// </summary>
    public static JsonArray Flying(long roundNumber, AviatorSunPhungMoment moment, int rate) => Frame(new JsonObject
    {
        ["cmd"] = Int(AviatorSunPhungWire.Flying),
        ["sid"] = Int(roundNumber),
        ["cL"] = Int(moment.Lane),
        ["aL"] = Int(moment.EventLane),
        ["bId"] = Int(moment.Kind),
        ["aM"] = Rate(rate),
        ["aId"] = Int(moment.Shift),
    });

    /// <summary>END_GAME: its body is not read (AviatorGamePlay.ts:163; AviatorDataManager.ts:255).</summary>
    public static JsonArray EndGame() => Frame(new JsonObject { ["cmd"] = Int(AviatorSunPhungWire.EndGame) });

    /// <summary>
    /// A bet taken, for its own player ONLY: <c>m</c> sets the gold on whoever reads it, uid unread
    /// (AviatorController.ts:218-223; AviatorDataManager.ts:147-151).
    /// </summary>
    public static JsonArray BetTaken(long panel, long stake, long balance) =>
        Frame(new JsonObject { ["cmd"] = Int(AviatorSunPhungWire.Bet), ["eid"] = Int(panel), ["b"] = Int(stake), ["m"] = Int(balance) });

    /// <summary>
    /// A cash-out, for its own player ONLY: <c>m</c> sets the gold on whoever reads it, uid unread
    /// (AviatorDataManager.ts:153-157). Others are told <see cref="OtherCashedOut"/>.
    /// </summary>
    public static JsonArray CashedOut(long playerId, string displayName, long panel, int rate, long won, long balance) => Frame(new JsonObject
    {
        ["cmd"] = Int(AviatorSunPhungWire.CashOut),
        ["uid"] = Uid(playerId),
        ["dn"] = displayName,
        ["eid"] = Int(panel),
        ["rs"] = Rate(rate),
        ["wm"] = Int(won),
        ["m"] = Int(balance),
    });

    /// <summary>Somebody's cash-out: a nameless bubble of money (AviatorController.ts:246-251).</summary>
    public static JsonArray OtherCashedOut(int rate, long won) =>
        Frame(new JsonObject { ["cmd"] = Int(AviatorSunPhungWire.OtherCashOut), ["rt"] = Rate(rate), ["wm"] = Int(won) });

    /// <summary>The list of the round's bets and its totals (AviatorDataManager.ts:163-166, 183-205): lines merge by uid and panel.</summary>
    public static JsonArray TotalsAndBets(AviatorSunPhungTotals totals, IReadOnlyList<AviatorSunPhungBetLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return Frame(new JsonObject
        {
            ["cmd"] = Int(AviatorSunPhungWire.TotalsAndBets),
            ["tb"] = Int(totals.Staked),
            ["twm"] = Int(totals.Won),
            ["uC"] = Int(totals.Bettors),
            ["r"] = Lines(lines),
        });
    }

    /// <summary>How many are in the room (AviatorDataManager.ts:125-128).</summary>
    public static JsonArray RoomCount(long inRoom) =>
        Frame(new JsonObject { ["cmd"] = Int(AviatorSunPhungWire.RoomCount), ["ruc"] = Int(inRoom) });

    /// <summary>A player's history (AviatorHistoryBetView.ts:92-115). <c>items</c> and <c>count</c> are read unchecked.</summary>
    public static JsonArray History(long count, IReadOnlyList<AviatorSunPhungHistoryLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var items = new JsonArray();
        foreach (var line in lines)
        {
            items.Add(new JsonObject
            {
                ["sid"] = Int(line.RoundNumber),
                ["mul"] = line.CrashRate is { } crash ? Rate(crash) : Int(0),
                ["wm"] = Int(line.Won),
                ["aM"] = line.CashRate == 0 ? Int(0) : Rate(line.CashRate),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.BetHistory), ["count"] = Int(count), ["items"] = items });
    }

    /// <summary>The ranking (AviatorRankingView.ts:60-69): <c>dN</c>, capital N, unlike the other lists.</summary>
    public static JsonArray Top(IReadOnlyList<AviatorSunPhungRankLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var items = new JsonArray();
        foreach (var line in lines)
        {
            items.Add(new JsonObject { ["r"] = Int(line.Rank), ["dN"] = line.DisplayName, ["m"] = Int(line.Money) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.FetchTop), ["d"] = items });
    }

    /// <summary>The jackpot's history with nothing in it: the jackpot is off. <c>items</c> and <c>count</c> are read unchecked (AviatorJackpotHistoryPanel.ts:145-148).</summary>
    public static JsonArray NoJackpots() => Jackpots([], 0);

    /// <summary>
    /// FETCH_JP_HISTORY answered (AviatorJackpotHistoryPanel.ts:145-171): a page of pops, newest first, and how many there are — the pages
    /// are <c>ceil(count / 5)</c>. A pop without shares is skipped by the client: none is sent.
    /// </summary>
    public static JsonArray Jackpots(IReadOnlyList<AviatorSunPhungJackpotPopShown> pops, long count)
    {
        ArgumentNullException.ThrowIfNull(pops);
        var items = new JsonArray();
        foreach (var pop in pops)
        {
            var wns = new JsonArray();
            foreach (var winner in pop.Winners)
            {
                wns.Add(new JsonObject { ["wm"] = Int(winner.Won), ["dn"] = winner.DisplayName, ["bA"] = Int(winner.Stake) });
            }

            items.Add(new JsonObject
            {
                ["jackpotValue"] = Int(pop.Amount),
                ["T"] = Int(pop.At.ToUnixTimeMilliseconds()),
                ["jackpotResult"] = Rate(pop.CrashRate),
                ["sid"] = Int(pop.RoundNumber),
                ["wns"] = wns,
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.JackpotHistory), ["count"] = Int(count), ["items"] = items });
    }

    /// <summary>INGAME_GET_JACKPOTS (AviatorDataManager.ts:227-231): the jackpot's meter. Each one runs the number for 3 s (AviatorGamePlayPanel.ts:378-386): told seldom.</summary>
    public static JsonArray JackpotMeter(long amount) =>
        Frame(new JsonObject { ["cmd"] = Int(AviatorSunPhungWire.JackpotMeter), ["ba"] = Int(Money(amount)) });

    /// <summary>
    /// JACKPOT_EVENT (AviatorController.ts:253-261; AviatorDataManager.ts:168-181), after a popping round's end: every share (<c>Jws</c>,
    /// read unchecked: always sent) — the reader's own is shown "+…" with its brag button —, and 🔴 only to the player it is, its balance
    /// (<c>ps</c>), which the client sets as said: a pop adds nothing by itself.
    /// </summary>
    public static JsonArray JackpotPopped(IReadOnlyList<AviatorSunPhungJackpotWin> wins, AviatorSunPhungOwnGold? own)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var jws = new JsonArray();
        foreach (var win in wins)
        {
            jws.Add(new JsonObject { ["uid"] = win.PlayerId.ToString(CultureInfo.InvariantCulture), ["jW"] = Int(Money(win.Won)) });
        }

        var payload = new JsonObject { ["cmd"] = Int(AviatorSunPhungWire.Jackpot), ["Jws"] = jws };
        if (own is { } gold)
        {
            payload["ps"] = new JsonArray { new JsonObject { ["uid"] = gold.PlayerId.ToString(CultureInfo.InvariantCulture), ["m"] = Int(Money(gold.Gold)) } };
        }

        return Frame(payload);
    }

    // A sum on the wire is a JavaScript number (CLAUDE.md rule 13).
    private static long Money(long amount) =>
        amount is >= 0 and <= 9_007_199_254_740_991 ? amount : throw new ArgumentOutOfRangeException(nameof(amount), amount, "A sum on the wire is between 0 and 2^53 - 1.");

    /// <summary>Who is in the room (AviatorUserInRoomView.ts:98-110; AviatorUserInRoomItemView.ts:99-110): <c>a</c> is split, <c>r</c> stringified.</summary>
    public static JsonArray Players(IReadOnlyList<AviatorSunPhungRoomLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var items = new JsonArray();
        foreach (var line in lines)
        {
            items.Add(new JsonObject
            {
                ["dn"] = line.DisplayName,
                ["uid"] = line.Uid,
                ["m"] = Int(line.Money),
                ["a"] = line.AvatarUrl,
                ["r"] = Int(line.Rank),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(AviatorSunPhungWire.Players), ["ps"] = items });
    }

    /// <summary>The chat so far (AviatorChatController.ts:82-98).</summary>
    public static JsonArray ChatHistory(IReadOnlyList<AviatorSunPhungChatLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var items = new JsonArray();
        foreach (var line in lines)
        {
            items.Add(new JsonObject { ["dn"] = line.DisplayName, ["mgs"] = line.Message });
        }

        return Frame(new JsonObject { ["cmd"] = Int(AviatorSunPhungWire.ChatHistory), ["d"] = items });
    }

    /// <summary>One line of chat, a brag included (AviatorChatController.ts:108-112).</summary>
    public static JsonArray Chat(AviatorSunPhungChatLine line) =>
        Frame(new JsonObject { ["cmd"] = Int(AviatorSunPhungWire.Chat), ["dn"] = line.DisplayName, ["mgs"] = line.Message });

    /// <summary>The text of a brag, from what the bet stored: "Ě 1.05 1620000" (AviatorChatItemView.ts:242-255).</summary>
    public static string BragLine(int rate, long won) =>
        string.Create(CultureInfo.InvariantCulture, $"{AviatorSunPhungWire.BragMark} {rate / 100}.{rate % 100:00} {won}");

    /// <summary>A line a player typed may not pass for a brag: the client draws any line with these marks as one.</summary>
    public static bool MayBeTyped(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return !line.Contains(AviatorSunPhungWire.BragMark) && !line.Contains(AviatorSunPhungWire.JackpotBragMark);
    }

    /// <summary>The player's own numbers, once after each table (docs/THIET-KE-AVIATOR.md §4; AviatorDataManager.ts:207-225). Never <c>lr</c> or <c>lg</c>.</summary>
    public static JsonArray UserInfo(long playerId, string displayName, long gold, long safe, string avatarUrl) => Frame(new JsonObject
    {
        ["cmd"] = Int(100),
        ["As"] = new JsonObject { ["gold"] = Int(gold), ["safe"] = Int(safe) },
        ["id"] = Int(playerId),
        ["dn"] = displayName,
        ["uid"] = Uid(playerId),
        ["a"] = avatarUrl,
    });

    /// <summary>The maintenance screen: 6 s later the client connects again (AviatorMaintain.ts:44, 57).</summary>
    public static JsonArray Maintenance() => Frame(new JsonObject { ["cmd"] = Int(AviatorSunPhungWire.Maintain) });

    /// <summary>ERROR_MESSAGE: floating words on the screen (AviatorNetWorkHandler.ts:358-360).</summary>
    public static JsonArray Error(string message) => DualFrames.Error(AviatorSunPhungWire.GameId, message);

    private static JsonArray Lines(IReadOnlyList<AviatorSunPhungBetLine> lines)
    {
        var rows = new JsonArray();
        foreach (var line in lines)
        {
            rows.Add(new JsonObject
            {
                ["uid"] = line.Uid,
                ["dn"] = line.DisplayName,
                ["b"] = Int(line.Stake),
                ["eid"] = Int(line.Panel),
                ["mul"] = line.Rate is { } rate ? Rate(rate) : Int(-1),
                ["wm"] = Int(line.Won ?? -1),
            });
        }

        return rows;
    }

    // Six flying tunes (AviatorSoundManager.ts:196-198): one a round, the same on every host.
    private static long Music(long roundNumber) => roundNumber % 6;

    private static JsonArray Frame(JsonObject payload) => DualFrames.Extension(AviatorSunPhungWire.GameId, payload);

    private static JsonValue Int(long value) => JsonValue.Create(value);

    private static JsonValue Rate(int hundredths) => JsonValue.Create((double)((decimal)hundredths / 100));

    private static string Uid(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);
}
