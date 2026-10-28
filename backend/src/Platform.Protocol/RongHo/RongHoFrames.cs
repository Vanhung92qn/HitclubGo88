using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Dual;
using Platform.Protocol.Jackpot;

namespace Platform.Protocol.RongHo;

/// <summary>
/// Rồng Hổ's frames, each spelled exactly as the client reads it, each through <see cref="DualFrames.Extension"/> (gid 507,
/// written last — the client ignores it). Client sources under Client/assets/rongho/_restored_scripts/r000/: VC =
/// RHViewController.ts, BE = RongHoBetEntry.ts. Contract: docs/HOP-DONG-RONG-HO.md. Every name is written out — no naming
/// policy: <c>dN</c>, <c>gS</c>, <c>rmT</c>, <c>As</c> are case-exact.
/// </summary>
public static class RongHoFrames
{
    private const string RankLetters = "a23456789tjqk";
    private const string SuitLetters = "scdh";

    /// <summary>SUBSCRIBE_INFO answered (VC:502-504 does nothing with it): the snapshot follows.</summary>
    public static JsonArray Subscribed() => Frame(new JsonObject { ["cmd"] = Int(DualWire.Subscribe) });

    /// <summary>
    /// INGAME_JOIN_TABLE_INFOS (VC:537-608). <c>ps</c>, <c>gr</c>, <c>coins</c> are read unchecked — always sent. While not
    /// betting the client lays out <c>dice.d1..d5</c>, <c>dra</c>, <c>tig</c> unchecked and reads the last of <c>gr</c>: the
    /// round last revealed — never the live round's cards, drawn at the open (docs/HOP-DONG-RONG-HO.md §7). Every player's
    /// <c>b</c> is drawn as chips: bets of a round still in play only. <c>ps[].As/pid/id/r</c> are read and unused: not sent.
    /// </summary>
    public static JsonArray JoinTableInfo(RongHoTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegative(table.HiddenPlayers);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RoundNumber);
        if (table.Phase == RongHoTablePhase.Waiting && table.LastCoup is null)
        {
            throw new ArgumentException("A waiting table lays the last round's cards out: the client reads them unchecked.", nameof(table));
        }

        var results = new JsonArray();
        foreach (var result in table.Results)
        {
            results.Add(Int(ResultCode(result)));
        }

        var players = new JsonArray();
        foreach (var player in table.Players)
        {
            ArgumentNullException.ThrowIfNull(player.AvatarUrl);
            players.Add(new JsonObject
            {
                ["uid"] = Uid(player.PlayerId),
                ["dn"] = player.DisplayName,
                ["m"] = Int(player.Gold),
                ["a"] = player.AvatarUrl,
                ["b"] = Stakes(player.Bets, "v"),
            });
        }

        var coins = new JsonArray();
        foreach (var chip in RongHoWire.Chips)
        {
            coins.Add(Int(chip));
        }

        var payload = new JsonObject
        {
            ["cmd"] = Int(DualWire.JoinTableInfo),
            ["gS"] = Int((long)table.Phase),
            ["rmT"] = Int(table.RemainingMilliseconds),
            ["sid"] = Int(table.RoundNumber),
            ["ps"] = players,
            ["ruc"] = Int(table.HiddenPlayers),
            ["gr"] = results,
            ["coins"] = coins,
        };
        if (table.LastCoup is { } coup)
        {
            payload["dice"] = Gems(coup.Gems);
            payload["dra"] = CardText(coup.Cards.Dragon);
            payload["tig"] = CardText(coup.Cards.Tiger);
        }

        return Frame(payload);
    }

    /// <summary>
    /// INGAME_USER_LEAVE_AND_JOIN_TABLE, a player come (VC:614-639): <c>p</c> as the table lists it — addPlayer reads
    /// <c>dn</c>, <c>uid</c>, <c>m</c>, <c>a</c>; the client seats the richest at the next 202 or START_GAME.
    /// </summary>
    public static JsonArray PlayerJoined(long playerId, string displayName, long gold, string avatarUrl)
    {
        ArgumentNullException.ThrowIfNull(avatarUrl);
        return Frame(new JsonObject
        {
            ["cmd"] = Int(DualWire.UserLeaveOrJoin),
            ["t"] = Int(1),
            ["p"] = new JsonObject { ["uid"] = Uid(playerId), ["dn"] = displayName, ["m"] = Int(gold), ["a"] = avatarUrl },
        });
    }

    /// <summary>INGAME_USER_LEAVE_AND_JOIN_TABLE, a player gone (VC:631-634): the client drops it by <c>p.uid</c>.</summary>
    public static JsonArray PlayerLeft(long playerId) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(DualWire.UserLeaveOrJoin),
            ["t"] = Int(2),
            ["p"] = new JsonObject { ["uid"] = Uid(playerId) },
        });

    /// <summary>
    /// START_GAME (VC:781-785, 1165-1194): <c>sid</c> the new round's number; the client plays its "versus", and 2.5 s later
    /// counts the bets down from 17 s.
    /// </summary>
    public static JsonArray StartGame(long roundNumber)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(roundNumber);
        return Frame(new JsonObject { ["cmd"] = Int(RongHoWire.StartGame), ["sid"] = Int(roundNumber) });
    }

    /// <summary>
    /// OTHERS_BET (VC:771-775, 1561-1585): <c>ets</c> each gate's total — all seven, eid 1..7, 0 where nothing lies; the client
    /// walks its seven bet areas reading <c>ets[i].eid</c>, so a short list breaks it. <c>ps</c> the players whose bets are
    /// told, with the chips each put down SINCE the last telling (<c>b[].v</c>, each flown as a chip of that value) and its
    /// gold after them (<c>m</c>).
    /// </summary>
    public static JsonArray OthersBet(IReadOnlyList<long> gateTotals, IReadOnlyList<RongHoPlayerBets> bettors)
    {
        ArgumentNullException.ThrowIfNull(gateTotals);
        ArgumentNullException.ThrowIfNull(bettors);
        if (gateTotals.Count != 7)
        {
            throw new ArgumentException("One total for each of the seven gates, by eid 1..7.", nameof(gateTotals));
        }

        var totals = new JsonArray();
        for (var index = 0; index < gateTotals.Count; index++)
        {
            totals.Add(new JsonObject { ["eid"] = Int(index + 1), ["v"] = Int(Amount(gateTotals[index], allowZero: true)) });
        }

        var players = new JsonArray();
        foreach (var bettor in bettors)
        {
            players.Add(new JsonObject
            {
                ["uid"] = Uid(bettor.PlayerId),
                ["dn"] = bettor.DisplayName,
                ["m"] = Int(bettor.Gold),
                ["b"] = Stakes(bettor.Added, "v"),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(RongHoWire.OthersBet), ["ets"] = totals, ["ps"] = players });
    }

    /// <summary>
    /// FINISH_GAME (VC:787-799, 1262-1293): <c>rs</c> the Dragon's and the Tiger's cards; <c>gr</c> the result — 1, 2 or 3
    /// only: the client lights bet area 0 on 1, area 1 on 2 and the tie area on anything else (VC:1284-1290); <c>wS</c>
    /// goes to an empty showWinStreak (RHAnim.ts:400-402); <c>dice</c> the gems the slot machine stops on.
    /// </summary>
    public static JsonArray FinishGame(RongHoShownCoup coup) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(RongHoWire.FinishGame),
            ["rs"] = new JsonObject { ["dra"] = CardText(coup.Cards.Dragon), ["tig"] = CardText(coup.Cards.Tiger) },
            ["gr"] = Int(ResultCode(coup.ResultCode)),
            ["wS"] = Int(0),
            ["dice"] = Gems(coup.Gems),
        });

    /// <summary>
    /// PAY_MONEY (VC:805-830, 1295-1324): <c>ps</c> each player paid — found by display name — with its gold after the
    /// settlement (<c>m</c>) and <c>wm</c>, shown as "+wm": what the round gave it back, its stake included, never negative.
    /// <c>ew</c> each gate paid with the uids of the players shown who bet on it (<c>wns</c>): their chips fly back to them
    /// (BE:224-307). A gate refunded on a tie is paid too: its stake goes back.
    /// </summary>
    public static JsonArray PayMoney(IReadOnlyList<RongHoPayee> payees, IReadOnlyList<RongHoPaidGate> paidGates)
    {
        ArgumentNullException.ThrowIfNull(payees);
        ArgumentNullException.ThrowIfNull(paidGates);

        var paid = new JsonArray();
        foreach (var payee in payees)
        {
            paid.Add(new JsonObject
            {
                ["dn"] = payee.DisplayName,
                ["m"] = Int(payee.Gold),
                ["wm"] = Int(Amount(payee.Returned, allowZero: true)),
            });
        }

        var gates = new JsonArray();
        foreach (var gate in paidGates)
        {
            var winners = new JsonArray();
            foreach (var playerId in gate.PlayerIds)
            {
                winners.Add(Uid(playerId));
            }

            gates.Add(new JsonObject { ["eid"] = Int(Gate(gate.Gate)), ["wns"] = winners });
        }

        return Frame(new JsonObject { ["cmd"] = Int(RongHoWire.PayMoney), ["ps"] = paid, ["ew"] = gates });
    }

    /// <summary>
    /// SELF_BET taken (VC:758-769, 1474-1523): <c>eid</c> the gate, <c>b</c> the chip just put down (the client ADDS it to its
    /// own bet on the gate), <c>m</c> the player's gold after it, <c>teb</c> the gate's total — set on the table when above 0.
    /// </summary>
    public static JsonArray SelfBet(int gate, long added, long gold, long gateTotal) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(RongHoWire.SelfBet),
            ["eid"] = Int(Gate(gate)),
            ["b"] = Int(Amount(added)),
            ["m"] = Int(gold),
            ["teb"] = Int(Amount(gateTotal, allowZero: true)),
        });

    /// <summary>
    /// BET_MULTI taken — "đặt lại" or "x2" (VC:753-756, 1546-1559): <c>m</c> the player's gold after it, <c>bs</c> what it put
    /// on each gate (<c>b</c>: the client SETS its own bet on the gate to it, and flies it as a chip).
    /// </summary>
    public static JsonArray BetMulti(long gold, IReadOnlyList<RongHoStake> added)
    {
        ArgumentNullException.ThrowIfNull(added);
        return Frame(new JsonObject { ["cmd"] = Int(DualWire.BetMulti), ["m"] = Int(gold), ["bs"] = Stakes(added, "b") });
    }

    /// <summary>
    /// GET_BET_HISTORY (VC:692-751): one item per settled round. <c>sid</c> its number ("#sid"), <c>et</c> when the player
    /// bet (Unix ms: <c>new Date(et)</c>), <c>bs</c> each gate staked, <c>wm</c> the round's net for the player (signed),
    /// <c>rs</c> the gates the round won as TEXT ("1,4": the client splits it on commas), <c>st</c> non-zero (0 reads "Chờ
    /// kết quả"), <c>gS</c> 1 (read, not shown). <c>count</c> the rounds of the whole history, for the pages of 6.
    /// </summary>
    public static JsonArray BetHistory(IReadOnlyList<RongHoHistoryItem> items, int count)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        var rows = new JsonArray();
        foreach (var item in items)
        {
            if (item.WinningGates.Count == 0)
            {
                throw new ArgumentException("A settled round won some gate.", nameof(items));
            }

            rows.Add(new JsonObject
            {
                ["sid"] = Int(item.RoundNumber),
                ["et"] = Int(item.BetAtUnixMilliseconds),
                ["bs"] = Stakes(item.Stakes, "v"),
                ["wm"] = Int(item.Net),
                ["gS"] = Int(1),
                ["rs"] = string.Join(',', item.WinningGates.Select(gate => Gate(gate).ToString(CultureInfo.InvariantCulture))),
                ["st"] = Int(1),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.BetHistory), ["items"] = rows, ["count"] = Int(count) });
    }

    /// <summary>
    /// FETCH_TOP (VC:645-668; RongHoBetRankView.ts:46-56): <c>d</c> the ranking — <c>r</c> from 1, <c>dN</c> (capital N, read
    /// with <c>toString()</c>) the display name, <c>m</c> the amount. The client also badges the players it seats among the
    /// first three.
    /// </summary>
    public static JsonArray Top(IReadOnlyList<RongHoRank> ranks)
    {
        ArgumentNullException.ThrowIfNull(ranks);
        var lines = new JsonArray();
        foreach (var rank in ranks)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(rank.Rank, 1);
            ArgumentNullException.ThrowIfNull(rank.DisplayName);
            lines.Add(new JsonObject { ["r"] = Int(rank.Rank), ["dN"] = rank.DisplayName, ["m"] = Int(rank.Amount) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.FetchTop), ["d"] = lines });
    }

    /// <summary>
    /// FETCH_JP_HISTORY with nothing in it (RongHoJackpotHistoryView.ts:154-183): no jackpot yet (docs/THIET-KE-RONG-HO.md
    /// §8) — and the client must have an answer.
    /// </summary>
    public static JsonArray NoJackpotHistory() =>
        Frame(new JsonObject { ["cmd"] = Int(DualWire.JackpotHistory), ["items"] = new JsonArray(), ["count"] = Int(0) });

    /// <summary>
    /// FETCH_JP_HISTORY answered (RongHoJackpotHistoryView.ts:138-183; docs/HOP-DONG-RONG-HO.md §8): a page of the game's pops,
    /// newest first — when (<c>timestamp</c>, milliseconds: the client builds a Date from it), the pool that popped
    /// (<c>jackpotAmount</c>), the gems laid (<c>results</c>, 1..5; the first paints the five), the gate it popped on
    /// (<c>blacks</c>, 1..7: the row's label) and who it was shared to, the largest share first (<c>winners</c>) — and how many
    /// pops there are (<c>count</c>).
    /// </summary>
    public static JsonArray JackpotHistory(IReadOnlyList<RongHoJackpotPopShown> pops, long count)
    {
        ArgumentNullException.ThrowIfNull(pops);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var items = new JsonArray();
        foreach (var pop in pops)
        {
            var results = new JsonArray();
            foreach (var result in pop.Results)
            {
                results.Add(Int(Gem(result)));
            }

            var winners = new JsonArray();
            foreach (var winner in pop.Winners)
            {
                winners.Add(new JsonObject { ["displayName"] = winner.DisplayName, ["jackpotWin"] = Int(Amount(winner.Won, allowZero: true)), ["betAmount"] = Int(Amount(winner.Stake)) });
            }

            items.Add(new JsonObject
            {
                ["timestamp"] = Int(pop.At.ToUnixTimeMilliseconds()),
                ["jackpotAmount"] = Int(Amount(pop.Amount)),
                ["results"] = results,
                ["blacks"] = Int(Gate(pop.Gate)),
                ["winners"] = winners,
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.JackpotHistory), ["items"] = items, ["count"] = Int(count) });
    }

    /// <summary>The pool's meter (VC:880-891): pushed — the client never asks; its label runs to <paramref name="amount"/>.</summary>
    public static JsonArray JackpotMeter(long amount) => Frame(JackpotFrames.MeterOf(amount));

    /// <summary>
    /// A pop (VC:873-919; RHNoHuView.ts:78-103): <paramref name="amount"/> the pool after it, and who won what — a name in
    /// <c>wns</c> shows "+mX"; the player's own uid there opens the pop's popup.
    /// </summary>
    public static JsonArray JackpotPopped(long amount, IReadOnlyList<JackpotWinnerShown> winners) => Frame(JackpotFrames.PopOf(amount, winners));

    /// <summary>
    /// INGAME_USER_CHAT told (VC:842-846; RHChatController.ts:71-83): <c>uid</c> the writer — the bubble goes over the seat
    /// shown with that uid —, <c>dn</c> its name in the chat box, <c>mgs</c> the line; a line with "emo" is an emotion,
    /// bubbled and not written in the box.
    /// </summary>
    public static JsonArray Chat(long writerId, string displayName, string line)
    {
        ArgumentException.ThrowIfNullOrEmpty(displayName);
        ArgumentException.ThrowIfNullOrEmpty(line);
        return Frame(new JsonObject { ["cmd"] = Int(DualWire.UserChat), ["uid"] = Uid(writerId), ["dn"] = displayName, ["mgs"] = line });
    }

    /// <summary>
    /// FETCH_CHAT_HISTORY answered (VC:801-803; RHChatView.ts:48): <c>d</c> the lines, oldest first — <c>mgs</c> must be text
    /// (the client calls <c>includes</c> on it); the client shows the last 25.
    /// </summary>
    public static JsonArray ChatHistory(IReadOnlyList<RongHoChatLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var list = new JsonArray();
        foreach (var line in lines)
        {
            ArgumentException.ThrowIfNullOrEmpty(line.DisplayName);
            ArgumentNullException.ThrowIfNull(line.Line);
            list.Add(new JsonObject { ["dn"] = line.DisplayName, ["mgs"] = line.Line });
        }

        return Frame(new JsonObject { ["cmd"] = Int(RongHoWire.FetchChatHistory), ["d"] = list });
    }

    /// <summary>REFRESH_MONEY (VC:412-425): <c>As</c> with both balances, the player's gold set from it.</summary>
    public static JsonArray RefreshMoney(long gold, long safe) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(RongHoWire.RefreshMoney),
            ["As"] = new JsonObject { ["gold"] = Int(gold), ["safe"] = Int(safe) },
        });

    /// <summary>MAINTAIN: the game is switched off — the client shows its maintenance screen and comes back by itself.</summary>
    public static JsonArray Maintenance() => Frame(new JsonObject { ["cmd"] = Int(RongHoWire.Maintain) });

    /// <summary>ERROR_MESSAGE: the client toasts <c>mgs</c> — but "Cược không hợp lệ", which it hides (VC:832-836).</summary>
    public static JsonArray Error(string message) => DualFrames.Error(RongHoWire.GameId, message);

    private static JsonArray Frame(JsonObject payload) => DualFrames.Extension(RongHoWire.GameId, payload);

    private static JsonArray Stakes(IReadOnlyList<RongHoStake> stakes, string amountName)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        var list = new JsonArray();
        foreach (var stake in stakes)
        {
            list.Add(new JsonObject { ["eid"] = Int(Gate(stake.Gate)), [amountName] = Int(Amount(stake.Amount)) });
        }

        return list;
    }

    private static JsonObject Gems(RongHoSlotGems gems) =>
        new()
        {
            ["d1"] = Int(Gem(gems.First)),
            ["d2"] = Int(Gem(gems.Second)),
            ["d3"] = Int(Gem(gems.Third)),
            ["d4"] = Int(Gem(gems.Fourth)),
            ["d5"] = Int(Gem(gems.Fifth)),
        };

    private static string CardText(string card) =>
        card is { Length: 2 } && RankLetters.Contains(card[0], StringComparison.Ordinal) && SuitLetters.Contains(card[1], StringComparison.Ordinal)
            ? card
            : throw new ArgumentException($"'{card}' is not a card: a rank of \"{RankLetters}\" then a suit of \"{SuitLetters}\".", nameof(card));

    /// <summary>The lobby's uid: the player id as text — the client finds a player by it.</summary>
    private static string Uid(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);

    private static int Gate(int gate) =>
        gate is >= 1 and <= 7 ? gate : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate is 1 to 7.");

    private static int ResultCode(int code) =>
        code is >= 1 and <= 3 ? code : throw new ArgumentOutOfRangeException(nameof(code), code, "A result is 1 (Dragon), 2 (Tiger) or 3 (tie).");

    private static int Gem(int gem) =>
        gem is >= 1 and <= 5 ? gem : throw new ArgumentOutOfRangeException(nameof(gem), gem, "A gem is 1 to 5.");

    private static long Amount(long amount, bool allowZero = false) =>
        amount > 0 || (allowZero && amount == 0)
            ? amount
            : throw new ArgumentOutOfRangeException(nameof(amount), amount, allowZero ? "An amount is never negative." : "An amount is positive.");

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}
