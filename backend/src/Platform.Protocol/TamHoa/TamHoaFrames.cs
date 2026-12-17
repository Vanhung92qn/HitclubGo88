using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.TamHoa;

/// <summary>
/// Tam Hoa's frames, <c>[5,{cmd,…}]</c>, each spelled as the generation-B client reads it (docs/cong/go88/HOP-DONG-TAM-HOA.md §6; DWC =
/// T053/DWController.ts, DSJ = T055/DWSlotJackpot.ts, DLI = DW/T054/DWLSHItem.ts, DPL = T057/DWPopupPlayerList.ts, DPI =
/// DW/T057/DWPopupPlayerListItem.ts, CHD = T063/ChatDialog.ts — Hitclub's the same lines). Every gate given here is the family's (1..3) and
/// leaves as the client's <c>eid</c> through <see cref="TamHoaWire.EidOf"/>; <c>sid</c>, <c>eid</c> and <c>rs</c> are numbers (DWC:271-276,
/// DWW:87-96), <c>uid</c> a string (CHD:516-518), every amount a whole number. Every name is written out — no naming policy: <c>gS</c>,
/// <c>rmT</c>, <c>tFB</c>, <c>tFD</c>, <c>tFP</c>, <c>tJpV</c>, <c>JNV</c>, <c>jpR</c>, <c>jpV</c>, <c>cH</c>, <c>htr</c>, <c>tbU</c>,
/// <c>tbM</c>, <c>tC</c> are case-exact.
/// <para>
/// 🔴 A frame of a round still in play carries its hash (<c>md5</c>) and nothing of its result: <see cref="TamHoaResult"/> — the result, the
/// round's string, the reels — goes out only in 11006 and the snapshot of a settled round (contract §7).
/// </para>
/// </summary>
public static class TamHoaFrames
{
    /// <summary>The avatars the client's atlas holds: Avatar0..Avatar59 (atlas <c>avarta_592daeaf</c>, as Bát Môn's; contract §6.6).</summary>
    public const int AtlasAvatars = 60;

    /// <summary>
    /// 11000, the table as it stands for one zone (§6.1; DWC:260-359). Betting (<see cref="TamHoaPhase.Betting"/>): the round's <c>md5</c>.
    /// Its result shown (<see cref="TamHoaPhase.Result"/>): <c>rs</c>, <c>jpR</c>, <c>JNV</c> and what the zone's player got (<c>p.wm</c>,
    /// <c>p.jpV</c>). Between rounds (<see cref="TamHoaPhase.Waiting"/>): neither. <c>p</c> and <c>cH</c> always — the client reads them
    /// unchecked (DWC:303; DCC:126-137) —, <c>tJpV</c> always (DWC:305), <c>htr</c> once a round was paid (DWC:351-354).
    /// </summary>
    public static JsonArray Snapshot(TamHoaSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);
        var p = new JsonObject { ["b"] = OwnGates(table.Own) };
        var body = new JsonObject
        {
            ["cmd"] = Int(TamHoaWire.Subscribe),
            ["sid"] = Int(table.Sid),
            ["gS"] = Int((long)table.Phase),
            ["rmT"] = Int(table.RemainingMilliseconds),
            ["tFB"] = Int(TamHoaWire.BettingMilliseconds),
            ["tFD"] = Int(TamHoaWire.DenyMilliseconds),
            ["p"] = p,
            ["tJpV"] = Int(table.Pool),
        };

        if (table.Phase == TamHoaPhase.Result)
        {
            var result = table.Result ?? throw new ArgumentException("A table in its result phase shows the result.", nameof(table));
            p["wm"] = Int(result.Returned);
            p["jpV"] = Int(result.JackpotShare);
            body["rs"] = new JsonObject
            {
                ["e"] = new JsonArray(Int(Gate(result.Result))),
                ["t"] = result.Text,
                ["rs"] = Int(Gate(result.Result)),
                ["pc"] = Int(result.Players),
                ["bm"] = Int(result.Staked),
            };
            body["jpR"] = Reels(result.Reels);
            body["JNV"] = Int(result.PoolAfter);
        }
        else if (table.Phase == TamHoaPhase.Betting)
        {
            body["md5"] = table.Md5 ?? throw new ArgumentException("A betting table shows its round's hash.", nameof(table));
        }

        if (table.History.Count > 0)
        {
            var history = new JsonArray();
            foreach (var past in table.History)
            {
                history.Add(new JsonObject { ["rs"] = Int(Gate(past.Result)), ["sid"] = Int(past.Sid) });
            }

            body["htr"] = history;
        }

        body["cH"] = ChatLines(table.Chat);
        return Frame(body);
    }

    /// <summary>
    /// 11002, to the bettor alone — the answer of an 11002 and of an 11010 (§6.2; question 8): every gate's <c>b</c>, the player's own total on
    /// it this round. The client REPLACES its bets of the round with it and SETS its labels (DWC:216-220, 385-393): a running total, not a step.
    /// </summary>
    public static JsonArray OwnBets(IReadOnlyList<long> own)
    {
        var bs = new JsonArray();
        for (var gate = 1; gate <= TamHoaWire.Gates; gate++)
        {
            bs.Add(new JsonObject { ["eid"] = Int(TamHoaWire.EidOf(gate)), ["b"] = Int(GateAt(own, gate)) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(TamHoaWire.Bet), ["bs"] = bs });
    }

    /// <summary>11005: betting opens now, committed to <paramref name="md5"/>; the client counts <c>tFB</c> from it (DWC:360-384).</summary>
    public static JsonArray Start(long sid, string md5)
    {
        ArgumentException.ThrowIfNullOrEmpty(md5);
        return Frame(new JsonObject { ["cmd"] = Int(TamHoaWire.Start), ["sid"] = Int(sid), ["md5"] = md5 });
    }

    /// <summary>11007: how many bet this round and the table's total (§6.3; DWC:213-215, 394-398).</summary>
    public static JsonArray UpdateBetting(int players, long staked) =>
        Frame(new JsonObject { ["cmd"] = Int(TamHoaWire.UpdateBetting), ["tbU"] = Int(players), ["tbM"] = Int(staked) });

    /// <summary>
    /// 11006, to one zone once the round is paid (§6.4; DWC:444-510): the result with the round's string, every gate's odds (2.94 on the gate
    /// shown, 0 elsewhere), the table's stake and players on it, the reels, the pool after the round — always — and what the zone's player got:
    /// <c>wm</c> back from the round, stake included, the jackpot's share apart in <c>jpV</c> (question 7; 0 and 0 without a bet).
    /// </summary>
    public static JsonArray End(TamHoaEnd end)
    {
        ArgumentNullException.ThrowIfNull(end);
        var result = end.Result;
        var b = new JsonArray();
        for (var gate = 1; gate <= TamHoaWire.Gates; gate++)
        {
            b.Add(new JsonObject
            {
                ["eid"] = Int(TamHoaWire.EidOf(gate)),
                ["od"] = Odds(gate == result.Result ? end.WinPercent : 0),
                ["v"] = Int(GateAt(end.Stakes, gate)),
                ["pc"] = Int(PlayersAt(end.PlayersOn, gate)),
            });
        }

        return Frame(new JsonObject
        {
            ["cmd"] = Int(TamHoaWire.End),
            ["sid"] = Int(end.Sid),
            ["tFP"] = Int(TamHoaWire.ShowMilliseconds),
            ["rs"] = new JsonObject
            {
                ["e"] = new JsonArray(Int(Gate(result.Result))),
                ["rs"] = Int(Gate(result.Result)),
                ["t"] = result.Text,
                ["b"] = b,
            },
            ["p"] = new JsonObject { ["wm"] = Int(result.Returned), ["jpV"] = Int(result.JackpotShare) },
            ["jpR"] = Reels(result.Reels),
            ["JNV"] = Int(result.PoolAfter),
            ["md5"] = end.Md5,
        });
    }

    /// <summary>11016, a page of the players at the table, the asker among them (§6.6; DPL:36-44, DPI:19-30): <c>tC</c> counts them all.</summary>
    public static JsonArray Players(int count, IReadOnlyList<TamHoaPlayer> page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var ps = new JsonArray();
        foreach (var player in page)
        {
            ps.Add(new JsonObject { ["dn"] = player.DisplayName, ["m"] = Int(player.Gold), ["a"] = Avatar(player.AvatarId) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(TamHoaWire.Players), ["tC"] = Int(count), ["ps"] = ps });
    }

    /// <summary>
    /// 11011, the jackpots popped, newest first (§6.7; DLI:31-61): the round's number, when (<c>T</c>, epoch milliseconds), how much, the four
    /// reels, and every player shared — its share and its stake on the gate. <c>jpl</c> always, empty too: the client waits for it (DWC:222).
    /// </summary>
    public static JsonArray JackpotHistory(IReadOnlyList<TamHoaJackpotShown> jackpots)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        var jpl = new JsonArray();
        foreach (var jackpot in jackpots)
        {
            var us = new JsonArray();
            foreach (var winner in jackpot.Winners)
            {
                us.Add(new JsonObject { ["u"] = winner.DisplayName, ["jpV"] = Int(winner.Won), ["tB"] = Int(winner.Stake) });
            }

            jpl.Add(new JsonObject
            {
                ["sid"] = Int(jackpot.Sid),
                ["T"] = Int(jackpot.AtMilliseconds),
                ["tJpV"] = Int(jackpot.Amount),
                ["rs"] = Reels(jackpot.Reels),
                ["us"] = us,
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(TamHoaWire.JackpotHistory), ["jpl"] = jpl });
    }

    /// <summary>11008, a line of the table's chat, told to every zone at the table — its writer's too (§6.5; CHD:265-281).</summary>
    public static JsonArray Chat(TamHoaChatShown line) => Frame(ChatLine(line));

    /// <summary>The error frame, <c>[5,{cmd:1, mgs}]</c>, with no <c>c</c>: one would silence the client (MGN:947-972).</summary>
    public static JsonArray Error(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return Frame(new JsonObject { ["cmd"] = Int(TamHoaWire.Error), ["mgs"] = message });
    }

    /// <summary>"Avatar{n−1}" of avatar id n (1..<see cref="AtlasAvatars"/>), the frame name of the client's atlas; else "Avatar0".</summary>
    public static string Avatar(int avatarId) =>
        "Avatar" + (avatarId is >= 1 and <= AtlasAvatars ? avatarId - 1 : 0).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// <c>od</c>, a ratio the client shows as <c>"X" + Number(od.toFixed(2))</c> (DBM:48-56): hundredths, never money — a JavaScript number,
    /// so a double, the nearest to the exact hundredths (as Aviator's rate, AviatorClassicFrames.RateOf): 2.94, or 0.
    /// </summary>
    private static JsonValue Odds(int percent) => JsonValue.Create((double)((decimal)percent / 100));

    /// <summary><c>p.b</c> of a table: the player's own on each gate, read under <c>v</c> (DWC:289-302).</summary>
    private static JsonArray OwnGates(IReadOnlyList<long> own)
    {
        var b = new JsonArray();
        for (var gate = 1; gate <= TamHoaWire.Gates; gate++)
        {
            b.Add(new JsonObject { ["eid"] = Int(TamHoaWire.EidOf(gate)), ["v"] = Int(GateAt(own, gate)) });
        }

        return b;
    }

    private static long GateAt(IReadOnlyList<long> byGate, int gate)
    {
        ArgumentNullException.ThrowIfNull(byGate);
        if (byGate.Count != TamHoaWire.Gates)
        {
            throw new ArgumentException("One amount for each of the three gates, gate 1 first.", nameof(byGate));
        }

        return byGate[gate - 1];
    }

    private static int PlayersAt(IReadOnlyList<int> byGate, int gate)
    {
        ArgumentNullException.ThrowIfNull(byGate);
        if (byGate.Count != TamHoaWire.Gates)
        {
            throw new ArgumentException("One count for each of the three gates, gate 1 first.", nameof(byGate));
        }

        return byGate[gate - 1];
    }

    private static int Gate(int gate) => TamHoaWire.EidOf(gate);

    /// <summary>The jackpot's four reels, each 1..4 (DSJ:16-32; DLI:36-40): what the mini slot stops on.</summary>
    private static JsonArray Reels(IReadOnlyList<int> reels)
    {
        ArgumentNullException.ThrowIfNull(reels);
        if (reels.Count != 4 || reels.Any(symbol => symbol is < 1 or > 4))
        {
            throw new ArgumentException("Four reels, each 1 to 4.", nameof(reels));
        }

        var list = new JsonArray();
        foreach (var symbol in reels)
        {
            list.Add(Int(symbol));
        }

        return list;
    }

    private static JsonArray ChatLines(IReadOnlyList<TamHoaChatShown> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var list = new JsonArray();
        foreach (var line in lines)
        {
            list.Add(ChatLine(line));
        }

        return list;
    }

    /// <summary>A chat line as CHD:265-281 reads it: <c>uid</c> a string — a player's line —, <c>fu</c> its name, <c>mgs</c> its words.</summary>
    private static JsonObject ChatLine(TamHoaChatShown line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new JsonObject
        {
            ["cmd"] = Int(TamHoaWire.Chat),
            ["uid"] = line.PlayerId.ToString(CultureInfo.InvariantCulture),
            ["fu"] = line.DisplayName,
            ["mgs"] = line.Text,
        };
    }

    private static JsonArray Frame(JsonObject body) => [Int(5), body];

    private static JsonValue Int(long value) => JsonValue.Create(value);
}

/// <summary>
/// <c>gS</c> (DWC:311-350): betting (its hash shown), or the result shown. Anything else only hides the win (DWC:346-349): no round in play —
/// before the first, after one refunded, in the instant between a round's end and the next's open (contract §6.1).
/// </summary>
public enum TamHoaPhase
{
    Waiting = 1,
    Betting = 2,
    Result = 3,
}

/// <summary>A paid round of the table's road (<c>htr</c>): its number and the gate it stopped on.</summary>
public sealed record TamHoaPast(long Sid, int Result);

/// <summary>A chat line as the table shows it: its writer and its words.</summary>
public sealed record TamHoaChatShown(long PlayerId, string DisplayName, string Text);

/// <summary>A player at the table as 11016 lists it: its gold and its avatar id.</summary>
public sealed record TamHoaPlayer(string DisplayName, long Gold, int AvatarId);

/// <summary>A player shared in a jackpot: its share and its stake on the gate.</summary>
public sealed record TamHoaJackpotWinner(string DisplayName, long Won, long Stake);

/// <summary>A jackpot popped, as 11011 lists it.</summary>
public sealed record TamHoaJackpotShown(long Sid, long AtMilliseconds, long Amount, IReadOnlyList<int> Reels, IReadOnlyList<TamHoaJackpotWinner> Winners);

/// <summary>
/// A settled round as one zone sees it — 11006 and the snapshot of its result phase. 🔴 Only ever built from a SETTLED round (contract §7).
/// </summary>
/// <param name="Result">The gate the wheel stopped on (1..3).</param>
/// <param name="Text">The round's string, <c>#sid{result}key</c> (<c>rs.t</c>).</param>
/// <param name="Reels">The jackpot's four reels (<c>jpR</c>).</param>
/// <param name="PoolAfter">The pool after the round as the table shows it (<c>JNV</c>).</param>
/// <param name="Players">How many bet in the round (<c>rs.pc</c> of the snapshot).</param>
/// <param name="Staked">The table's whole stake (<c>rs.bm</c> of the snapshot).</param>
/// <param name="Returned">What the zone's player got back from the round, stake included, jackpot share not (<c>p.wm</c>); 0 without a bet.</param>
/// <param name="JackpotShare">The zone's player's share of the round's pop (<c>p.jpV</c>); 0 without one.</param>
public sealed record TamHoaResult(
    int Result, string Text, IReadOnlyList<int> Reels, long PoolAfter, int Players, long Staked, long Returned, long JackpotShare);

/// <param name="Sid">The round's number.</param>
/// <param name="Md5">The round's hash, as 11005 published it (sent again for the log; the client does not read it).</param>
/// <param name="WinPercent">The odds of the gate shown, in hundredths (294).</param>
/// <param name="Stakes">The table's stake on each gate, gate 1 first (<c>rs.b[].v</c>).</param>
/// <param name="PlayersOn">The players on each gate, gate 1 first (<c>rs.b[].pc</c>).</param>
/// <param name="Result">The round as the zone sees it.</param>
public sealed record TamHoaEnd(long Sid, string Md5, int WinPercent, IReadOnlyList<long> Stakes, IReadOnlyList<int> PlayersOn, TamHoaResult Result);

/// <param name="Sid">The round's number.</param>
/// <param name="Phase">What the client shows (<c>gS</c>).</param>
/// <param name="RemainingMilliseconds">Until the end of <c>tFB</c> while betting; until the next 11005 otherwise (<c>rmT</c>).</param>
/// <param name="Md5">The round's hash, while betting (<c>md5</c>); null otherwise.</param>
/// <param name="Own">The zone's player's stakes this round, gate 1 first.</param>
/// <param name="Pool">The pool as the table shows it (<c>tJpV</c>).</param>
/// <param name="History">The paid rounds shown, oldest first; empty before the first.</param>
/// <param name="Result">The settled round as the zone sees it, in its result phase only.</param>
/// <param name="Chat">The table's last lines.</param>
public sealed record TamHoaSnapshot(
    long Sid,
    TamHoaPhase Phase,
    long RemainingMilliseconds,
    string? Md5,
    IReadOnlyList<long> Own,
    long Pool,
    IReadOnlyList<TamHoaPast> History,
    TamHoaResult? Result,
    IReadOnlyList<TamHoaChatShown> Chat);
