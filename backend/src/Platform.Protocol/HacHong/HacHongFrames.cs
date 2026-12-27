using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.HacHong;

/// <summary>
/// Hắc Hồng's frames, <c>[5,{cmd,…}]</c>, each spelled as the generation-B client reads it (docs/cong/go88/HOP-DONG-HAC-HONG.md §6;
/// HHC = T120/HHController.ts, GBI = T114/GbTableGameBetItem.ts, GCC = T115/GbTableChipCoodinator.ts, GJR =
/// T115/GbTablePlayerJoinRoomManager.ts, GPS = T115/GbTablePlayerSeat.ts, HCR = subgames/hachong/…/T120/HHCardResult.ts, HST =
/// subgames/hachong/…/T122/HHStatistic.ts, HLI = subgames/hachong/…/T121/HHLSHItem.ts, HLD = T121/HHLSHDetailPanel.ts, HPL =
/// T125/HHPopupPlayerList.ts, HPI = subgames/hachong/…/T125/HHPopupPlayerListItem.ts, CHD = T063/ChatDialog.ts — Hitclub's and Go88's
/// files are the same here). Every entry given here is the family's (0..8) and leaves as the client's <c>eid</c> through
/// <see cref="HacHongWire.EidOf"/>; <c>sid</c>, <c>eid</c>, the cards of <c>rs.d</c> and <c>rs.e</c> are numbers, <c>uid</c> a string
/// (CHD:269, GCC:326, GJR:56), every amount a whole number. Every name is written out — no naming policy: <c>gS</c>, <c>rmT</c>,
/// <c>tFB</c>, <c>tFD</c>, <c>tJpV</c>, <c>tTU</c>, <c>tPs</c>, <c>cH</c>, <c>htr</c>, <c>jpl</c>, <c>jpTpIds</c>, <c>tW</c>, <c>tC</c>
/// are case-exact.
/// <para>
/// 🔴 A frame of a round still in play carries its hash (<c>md5</c>) and nothing of its cards: <see cref="HacHongResult"/> — the cards,
/// the round's string, how it ends — goes out only in 5006 and the snapshot of a settled round (contract §7).
/// </para>
/// </summary>
public static class HacHongFrames
{
    /// <summary>The avatars the client's atlas holds: Avatar0..Avatar59 (atlas <c>avarta_592daeaf</c>, as Tam Hoa's; contract §6.6).</summary>
    public const int AtlasAvatars = 60;

    /// <summary>
    /// 5000, the table as it stands for one zone (§6.1; HHC:214-275). Betting (<see cref="HacHongPhase.Betting"/>): the round's
    /// <c>md5</c>. Its cards shown (<see cref="HacHongPhase.Result"/>): <c>rs</c> and what the zone's player got (<c>p.wm</c>,
    /// <c>p.jpV</c>). Between rounds (<see cref="HacHongPhase.Waiting"/>): neither. <c>p</c>, <c>cH</c>, <c>tFB</c>, <c>tFD</c>,
    /// <c>tJpV</c> and <c>tTU</c> always; <c>bs</c> always, so the felt clears the last round (GBI:48-64, GCC:271-291); <c>htr</c> once a
    /// round was paid — 🔴 and always in the result phase, where the client reads its last row for the cards on the felt (HCR:178-187).
    /// </summary>
    public static JsonArray Snapshot(HacHongSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);
        var body = new JsonObject
        {
            ["cmd"] = Int(HacHongWire.Subscribe),
            ["sid"] = Int(table.Sid),
            ["gS"] = Int((long)table.Phase),
            ["rmT"] = Int(table.RemainingMilliseconds),
            ["tFB"] = Int(HacHongWire.BettingMilliseconds),
            ["tFD"] = Int(HacHongWire.DenyMilliseconds),
            ["bs"] = Bets(table.Own, table.Staked),
            ["ps"] = Seated(table.Seats),
            ["tPs"] = Players(table.Seats),
            ["tTU"] = Int(table.Watching),
            ["tJpV"] = Int(table.Pool),
            ["p"] = Won(table.Result),
        };

        if (table.Phase == HacHongPhase.Result)
        {
            var result = table.Result ?? throw new ArgumentException("A table in its result phase shows its cards.", nameof(table));
            body["rs"] = Shown(result);
        }
        else if (table.Phase == HacHongPhase.Betting)
        {
            body["md5"] = table.Md5 ?? throw new ArgumentException("A betting table shows its round's hash.", nameof(table));
        }

        if (table.History.Count > 0)
        {
            body["htr"] = Road(table.History);
        }
        else if (table.Phase == HacHongPhase.Result)
        {
            throw new ArgumentException("A table in its result phase carries the round in its road: the felt reads it there.", nameof(table));
        }

        body["cH"] = ChatLines(table.Chat);
        return Frame(body);
    }

    /// <summary>
    /// 5002, to the bettor alone — the answer of a 5002 and of a 5010 (§6.2): every entry's <c>b</c>, the player's own total on it this
    /// round, and <c>v</c>, the whole table's. The client REPLACES its bets of the round with it and SETS its labels (HHC:482-500;
    /// GBI:65-78): a running total, not a step.
    /// </summary>
    public static JsonArray OwnBets(IReadOnlyList<long> own, IReadOnlyList<long> staked) =>
        Frame(new JsonObject { ["cmd"] = Int(HacHongWire.Bet), ["bs"] = Bets(own, staked) });

    /// <summary>5005: betting opens now, committed to <paramref name="md5"/>; the client counts <c>tFB</c> from it (HHC:276-290).</summary>
    public static JsonArray Start(long sid, string md5)
    {
        ArgumentException.ThrowIfNullOrEmpty(md5);
        return Frame(new JsonObject { ["cmd"] = Int(HacHongWire.Start), ["sid"] = Int(sid), ["md5"] = md5 });
    }

    /// <summary>
    /// 5007, to the whole table (§6.3; HHC:167-172): what every entry holds now (<c>bs[].v</c> — never a <c>b</c>, which is one zone's
    /// own), the seats with their bets (<c>ps</c>, GCC:343-382), who sits (<c>tPs</c>), how many watch (<c>tTU</c>) and the pool.
    /// </summary>
    public static JsonArray UpdateBetting(HacHongTableUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return Frame(new JsonObject
        {
            ["cmd"] = Int(HacHongWire.UpdateBetting),
            ["bs"] = Totals(update.Staked),
            ["ps"] = Seated(update.Seats),
            ["tPs"] = Players(update.Seats),
            ["tTU"] = Int(update.Watching),
            ["tJpV"] = Int(update.Pool),
        });
    }

    /// <summary>
    /// 5006, to one zone once the round is paid (§6.4; HHC:291-311, HCR:103-171): the three cards, the entries they pay, the round's
    /// string, how the dealer turns the last card (<c>rs.tc</c>), what the zone's player got — <c>wm</c> back from the round, stake
    /// included, the jackpot's share apart in <c>jpV</c> (0 and 0 without a bet) — and what the seats won (<c>ps</c>, GPS:123-137).
    /// </summary>
    public static JsonArray End(HacHongEnd end)
    {
        ArgumentNullException.ThrowIfNull(end);
        return Frame(new JsonObject
        {
            ["cmd"] = Int(HacHongWire.End),
            ["sid"] = Int(end.Sid),
            ["rs"] = Shown(end.Result),
            ["p"] = Won(end.Result),
            ["ps"] = Paid(end.Seats),
            ["tJpV"] = Int(end.PoolAfter),
            ["md5"] = end.Md5,
        });
    }

    /// <summary>5020, the seats and how many watch, with no bet of their own (§6.3; HHC:190-193).</summary>
    public static JsonArray TopPlayers(IReadOnlyList<HacHongSeat> seats, int watching) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(HacHongWire.TopPlayers),
            ["tPs"] = Players(seats),
            ["tTU"] = Int(watching),
        });

    /// <summary>5022: the dealer sweeps the cards away, the next round opens shortly (§6.3; HHC:194-195).</summary>
    public static JsonArray WaitingForStart() => Frame(new JsonObject { ["cmd"] = Int(HacHongWire.WaitingForStart) });

    /// <summary>5016, a page of the players at the table, the asker among them (§6.6; HPL:37-44, HPI:24-31): <c>tC</c> counts them all.</summary>
    public static JsonArray PlayerPage(int count, IReadOnlyList<HacHongPlayer> page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var ps = new JsonArray();
        foreach (var player in page)
        {
            ps.Add(new JsonObject { ["dn"] = player.DisplayName, ["m"] = Int(player.Gold), ["a"] = Avatar(player.AvatarId) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(HacHongWire.Players), ["tC"] = Int(count), ["ps"] = ps });
    }

    /// <summary>
    /// 5011, the jackpots popped, newest first (§6.7; HLI:28-42, HLD:62-108): the round's number, when (<c>T</c>, epoch milliseconds),
    /// how much, the three cards it showed, the entries that round paid (<c>jpTpIds</c>), how many shared it (<c>tW</c>, a string — the
    /// panel writes it straight into a label) and the names shared, each with its share. <c>jpl</c> always, empty too: the client waits
    /// for it.
    /// </summary>
    public static JsonArray JackpotHistory(IReadOnlyList<HacHongJackpotShown> jackpots)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        var jpl = new JsonArray();
        foreach (var jackpot in jackpots)
        {
            var us = new JsonArray();
            foreach (var winner in jackpot.Winners)
            {
                us.Add(new JsonObject { ["u"] = winner.DisplayName, ["jpV"] = Int(winner.Won) });
            }

            jpl.Add(new JsonObject
            {
                ["sid"] = Int(jackpot.Sid),
                ["T"] = Int(jackpot.AtMilliseconds),
                ["tJpV"] = Int(jackpot.Amount),
                ["rs"] = Cards(jackpot.Cards),
                ["jpTpIds"] = Entries(jackpot.PaidEntries),
                ["tW"] = jackpot.Winners.Count.ToString(CultureInfo.InvariantCulture),
                ["us"] = us,
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(HacHongWire.JackpotHistory), ["jpl"] = jpl });
    }

    /// <summary>5008, a line of the table's chat, told to every zone at the table — its writer's too (§6.5; CHD:265-281).</summary>
    public static JsonArray Chat(HacHongChatShown line) => Frame(ChatLine(line));

    /// <summary>The error frame, <c>[5,{cmd:1, mgs}]</c>, with no <c>c</c>: one would silence the client (MGN:947-972).</summary>
    public static JsonArray Error(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return Frame(new JsonObject { ["cmd"] = Int(HacHongWire.Error), ["mgs"] = message });
    }

    /// <summary>"Avatar{n−1}" of avatar id n (1..<see cref="AtlasAvatars"/>), the frame name of the client's atlas; else "Avatar0".</summary>
    public static string Avatar(int avatarId) =>
        "Avatar" + (avatarId is >= 1 and <= AtlasAvatars ? avatarId - 1 : 0).ToString(CultureInfo.InvariantCulture);

    /// <summary><c>rs</c> of 5006 and of a settled snapshot: the cards, the entries they pay, the round's string and how it ends.</summary>
    private static JsonObject Shown(HacHongResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new JsonObject
        {
            ["d"] = Cards(result.Cards),
            ["e"] = Entries(result.WinningEntries),
            ["t"] = result.Text,
            ["tc"] = Int(result.EndType),
        };
    }

    /// <summary><c>p</c>: what the zone's player got back and its share of a pop; zeros while no round is shown.</summary>
    private static JsonObject Won(HacHongResult? result) => new()
    {
        ["wm"] = Int(result?.Returned ?? 0),
        ["jpV"] = Int(result?.JackpotShare ?? 0),
    };

    /// <summary>A zone's own stakes beside the table's, one row an entry (GBI:65-78, GCC:383-409).</summary>
    private static JsonArray Bets(IReadOnlyList<long> own, IReadOnlyList<long> staked)
    {
        var bs = new JsonArray();
        for (var entry = 0; entry < HacHongWire.Entries; entry++)
        {
            bs.Add(new JsonObject
            {
                ["eid"] = Int(HacHongWire.EidOf(entry)),
                ["b"] = Int(EntryAt(own, entry)),
                ["v"] = Int(EntryAt(staked, entry)),
            });
        }

        return bs;
    }

    /// <summary>The table's stakes alone, for a frame the whole table reads (5007): no <c>b</c>, which belongs to one zone.</summary>
    private static JsonArray Totals(IReadOnlyList<long> staked)
    {
        var bs = new JsonArray();
        for (var entry = 0; entry < HacHongWire.Entries; entry++)
        {
            bs.Add(new JsonObject { ["eid"] = Int(HacHongWire.EidOf(entry)), ["v"] = Int(EntryAt(staked, entry)) });
        }

        return bs;
    }

    /// <summary><c>tPs</c>: who sits at the table, poorest first — the client keeps the last six (GJR:47-52, 65).</summary>
    private static JsonArray Players(IReadOnlyList<HacHongSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        var list = new JsonArray();
        foreach (var seat in seats)
        {
            list.Add(new JsonObject
            {
                ["uid"] = seat.PlayerId.ToString(CultureInfo.InvariantCulture),
                ["dn"] = seat.DisplayName,
                ["m"] = Int(seat.Gold),
                ["a"] = Avatar(seat.AvatarId),
            });
        }

        return list;
    }

    /// <summary><c>ps</c> of a betting frame: each seat's stakes, so its chips land on the felt (GCC:343-382).</summary>
    private static JsonArray Seated(IReadOnlyList<HacHongSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        var list = new JsonArray();
        foreach (var seat in seats)
        {
            var b = new JsonArray();
            for (var entry = 0; entry < HacHongWire.Entries; entry++)
            {
                var amount = EntryAt(seat.Own, entry);
                if (amount > 0)
                {
                    b.Add(new JsonObject { ["eid"] = Int(HacHongWire.EidOf(entry)), ["v"] = Int(amount) });
                }
            }

            list.Add(new JsonObject { ["uid"] = seat.PlayerId.ToString(CultureInfo.InvariantCulture), ["b"] = b });
        }

        return list;
    }

    /// <summary><c>ps</c> of 5006: each seat's balance after the round and what it won, for the winning effect (GPS:123-137).</summary>
    private static JsonArray Paid(IReadOnlyList<HacHongSeatPaid> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        var list = new JsonArray();
        foreach (var seat in seats)
        {
            list.Add(new JsonObject
            {
                ["uid"] = seat.PlayerId.ToString(CultureInfo.InvariantCulture),
                ["m"] = Int(seat.Gold),
                ["wm"] = Int(seat.Won),
            });
        }

        return list;
    }

    /// <summary>The road, oldest first: each row a round's number and its three cards (HST:68-94, HCR:180-183).</summary>
    private static JsonArray Road(IReadOnlyList<HacHongPast> history)
    {
        var road = new JsonArray();
        foreach (var past in history)
        {
            road.Add(new JsonObject { ["sid"] = Int(past.Sid), ["d"] = Cards(past.Cards) });
        }

        return road;
    }

    /// <summary>Three cards, each 0..51: the client reads rank <c>card / 4</c> and suit <c>card % 4</c> off them (HHUtils.ts:107-116).</summary>
    private static JsonArray Cards(IReadOnlyList<int> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (cards.Count != 3 || cards.Any(card => card is < 0 or > 51))
        {
            throw new ArgumentException("Three cards, each 0 to 51.", nameof(cards));
        }

        var list = new JsonArray();
        foreach (var card in cards)
        {
            list.Add(Int(card));
        }

        return list;
    }

    private static JsonArray Entries(IReadOnlyList<int> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var list = new JsonArray();
        foreach (var entry in entries)
        {
            list.Add(Int(HacHongWire.EidOf(entry)));
        }

        return list;
    }

    private static long EntryAt(IReadOnlyList<long> byEntry, int entry)
    {
        ArgumentNullException.ThrowIfNull(byEntry);
        if (byEntry.Count != HacHongWire.Entries)
        {
            throw new ArgumentException("One amount for each of the nine entries, entry 0 first.", nameof(byEntry));
        }

        return byEntry[entry];
    }

    private static JsonArray ChatLines(IReadOnlyList<HacHongChatShown> lines)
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
    private static JsonObject ChatLine(HacHongChatShown line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new JsonObject
        {
            ["cmd"] = Int(HacHongWire.Chat),
            ["uid"] = line.PlayerId.ToString(CultureInfo.InvariantCulture),
            ["fu"] = line.DisplayName,
            ["mgs"] = line.Text,
        };
    }

    private static JsonArray Frame(JsonObject body) => [Int(5), body];

    private static JsonValue Int(long value) => JsonValue.Create(value);
}

/// <summary>
/// <c>gS</c> (HHC:237-266): betting (its hash shown), or the cards shown. Anything else only clears the felt (HCR:199-211): no round in
/// play — before the first, after one refunded, in the instant between a round's end and the next's open (contract §6.1).
/// </summary>
public enum HacHongPhase
{
    Waiting = 1,
    Betting = 2,
    Result = 3,
}

/// <summary>A paid round of the table's road (<c>htr</c>): its number and the three cards it showed.</summary>
public sealed record HacHongPast(long Sid, IReadOnlyList<int> Cards);

/// <summary>A chat line as the table shows it: its writer and its words.</summary>
public sealed record HacHongChatShown(long PlayerId, string DisplayName, string Text);

/// <summary>A player at the table as 5016 lists it: its gold and its avatar id.</summary>
public sealed record HacHongPlayer(string DisplayName, long Gold, int AvatarId);

/// <summary>A seat at the felt (<c>tPs</c>, <c>ps</c>): who it is, its gold, its avatar and what it holds on each entry.</summary>
public sealed record HacHongSeat(long PlayerId, string DisplayName, long Gold, int AvatarId, IReadOnlyList<long> Own);

/// <summary>A seat once the round is paid (<c>ps</c> of 5006): its gold afterwards and what it won.</summary>
public sealed record HacHongSeatPaid(long PlayerId, long Gold, long Won);

/// <summary>A player shared in a jackpot: its name and its share.</summary>
public sealed record HacHongJackpotWinner(string DisplayName, long Won);

/// <summary>A jackpot popped, as 5011 lists it.</summary>
public sealed record HacHongJackpotShown(
    long Sid, long AtMilliseconds, long Amount, IReadOnlyList<int> Cards, IReadOnlyList<int> PaidEntries, IReadOnlyList<HacHongJackpotWinner> Winners);

/// <summary>
/// A settled round as one zone sees it — 5006 and the snapshot of its result phase. 🔴 Only ever built from a SETTLED round (contract §7).
/// </summary>
/// <param name="Cards">The three cards, in the order the dealer turns them (<c>rs.d</c>).</param>
/// <param name="WinningEntries">The entries they pay (<c>rs.e</c>): the felt lights them and the chips go there.</param>
/// <param name="Text">The round's string, <c>#sid{c1,c2,c3}key</c> (<c>rs.t</c>).</param>
/// <param name="EndType">How the dealer turns the last card (<c>rs.tc</c>): 0 plain, 1 slowly, 2 the pool's show.</param>
/// <param name="Returned">What the zone's player got back from the round, stake included, jackpot share not (<c>p.wm</c>); 0 without a bet.</param>
/// <param name="JackpotShare">The zone's player's share of the round's pop (<c>p.jpV</c>); 0 without one.</param>
public sealed record HacHongResult(
    IReadOnlyList<int> Cards, IReadOnlyList<int> WinningEntries, string Text, int EndType, long Returned, long JackpotShare);

/// <param name="Sid">The round's number.</param>
/// <param name="Md5">The round's hash, as 5005 published it (sent again for the log; the client does not read it).</param>
/// <param name="PoolAfter">The pool after the round (<c>tJpV</c>): back at its seed when the round popped.</param>
/// <param name="Seats">The seats, their gold after the round and what each won.</param>
/// <param name="Result">The round as the zone sees it.</param>
public sealed record HacHongEnd(long Sid, string Md5, long PoolAfter, IReadOnlyList<HacHongSeatPaid> Seats, HacHongResult Result);

/// <param name="Staked">What the whole table holds on each entry, entry 0 first.</param>
/// <param name="Seats">The seats and their stakes.</param>
/// <param name="Watching">How many are at the table (<c>tTU</c>).</param>
/// <param name="Pool">The pool as the table shows it (<c>tJpV</c>).</param>
public sealed record HacHongTableUpdate(IReadOnlyList<long> Staked, IReadOnlyList<HacHongSeat> Seats, int Watching, long Pool);

/// <param name="Sid">The round's number.</param>
/// <param name="Phase">What the client shows (<c>gS</c>).</param>
/// <param name="RemainingMilliseconds">Until the end of <c>tFB</c> while betting; until the next 5005 otherwise (<c>rmT</c>).</param>
/// <param name="Md5">The round's hash, while betting (<c>md5</c>); null otherwise.</param>
/// <param name="Own">The zone's player's stakes this round, entry 0 first.</param>
/// <param name="Staked">What the whole table holds on each entry, entry 0 first.</param>
/// <param name="Seats">The seats and their stakes.</param>
/// <param name="Watching">How many are at the table (<c>tTU</c>).</param>
/// <param name="Pool">The pool as the table shows it (<c>tJpV</c>).</param>
/// <param name="History">The paid rounds shown, oldest first; empty before the first, never in the result phase.</param>
/// <param name="Result">The settled round as the zone sees it, in its result phase only.</param>
/// <param name="Chat">The table's last lines.</param>
public sealed record HacHongSnapshot(
    long Sid,
    HacHongPhase Phase,
    long RemainingMilliseconds,
    string? Md5,
    IReadOnlyList<long> Own,
    IReadOnlyList<long> Staked,
    IReadOnlyList<HacHongSeat> Seats,
    int Watching,
    long Pool,
    IReadOnlyList<HacHongPast> History,
    HacHongResult? Result,
    IReadOnlyList<HacHongChatShown> Chat);
