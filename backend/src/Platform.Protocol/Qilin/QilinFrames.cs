using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Dual;
using Platform.Protocol.Jackpot;

namespace Platform.Protocol.Qilin;

/// <summary>
/// Kỳ Lân's frames, each spelled exactly as the client reads it, each through <see cref="DualFrames.Extension"/> (gid 508,
/// written last). Contract: docs/HOP-DONG-QILIN.md §5–§11. Client sources under Client/assets/qilin_game/_restored_scripts/:
/// GD = r001/QilinGameData.ts, GM = r002/QilinGameManager.ts, BC = r003/QilinBetController.ts. Every name is written out —
/// no naming policy: <c>gS</c>, <c>rmT</c>, <c>cpos</c>, <c>qM</c>, <c>qP</c>, <c>As</c>, <c>dN</c> are case-exact.
/// </summary>
public static class QilinFrames
{
    /// <summary>SUBSCRIBE_GAME answered: the client leaves its waiting screen and asks the chat history (GD:357-363).</summary>
    public static JsonArray Subscribed() => Frame(new JsonObject { ["cmd"] = Int(DualWire.Subscribe) });

    /// <summary>
    /// USER_INFO (GD:202-216; GM:349-353): the client's ONLY source of who it is — its uid, name, avatar and gold; it must come
    /// before the table so the client finds itself in <c>ps</c>. <c>As</c> is required (read unchecked).
    /// </summary>
    public static JsonArray UserInfo(long playerId, string displayName, string avatarUrl, long gold, long safe)
    {
        ArgumentException.ThrowIfNullOrEmpty(displayName);
        ArgumentNullException.ThrowIfNull(avatarUrl);
        return Frame(new JsonObject
        {
            ["cmd"] = Int(QilinWire.UserInfo),
            ["uid"] = Uid(playerId),
            ["id"] = Int(playerId),
            ["dn"] = displayName,
            ["a"] = avatarUrl,
            ["As"] = new JsonObject { ["gold"] = Int(Money(gold)), ["safe"] = Int(Money(safe)) },
        });
    }

    /// <summary>
    /// GAME_DETAIL (GD:282-330). <c>dice</c> must be an object (read unchecked, GD:312); <c>rmT</c> is milliseconds above 28 and
    /// seconds at or below (QilinResultUtils.ts:52-57) — less than a second left is sent as 0. <c>ets</c> carries all seven
    /// gates with <c>ert</c>, the ratio the client prints ("1:0" without it). Fields the client never reads are not sent.
    /// </summary>
    public static JsonArray GameDetail(QilinTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RoundNumber);
        if (!Enum.IsDefined(table.Phase))
        {
            throw new ArgumentOutOfRangeException(nameof(table), table.Phase, "An undefined phase.");
        }

        var remaining = table.Phase == QilinTablePhase.Betting && table.RemainingMilliseconds >= 1_000 ? table.RemainingMilliseconds : 0;
        var shown = table.Shown ?? new QilinRoundShown(1, 1, 1, table.Position, 0, 1, 2);
        var payload = new JsonObject
        {
            ["cmd"] = Int(DualWire.JoinTableInfo),
            ["sid"] = Int(table.RoundNumber),
            ["gS"] = Int((long)table.Phase),
            ["rmT"] = Int(remaining),
            ["ets"] = GateTotals(table.GateTotals),
            ["ps"] = Players(table.Players, withBets: true),
            ["coins"] = Chips(),
            ["cpos"] = Int(Tile(table.Position)),
            ["resultDice"] = DiceOf(shown),
            ["dice"] = GemsOf(shown),
            ["gr"] = Results(table.Results),
            ["isB"] = table.Triple,
            ["lrB"] = table.Triple,
        };
        if (table.Jackpot is { } jackpot)
        {
            payload["J"] = Int(Money(jackpot));
        }

        return Frame(payload);
    }

    /// <summary>UPDATE_PLAYER_IN_ROOM, a player come (GD:238-246; GM:360-381): <c>p</c> is required.</summary>
    public static JsonArray PlayerJoined(QilinPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Frame(new JsonObject { ["cmd"] = Int(DualWire.UserLeaveOrJoin), ["t"] = Int(1), ["p"] = PlayerOf(player, withBets: false) });
    }

    /// <summary>UPDATE_PLAYER_IN_ROOM, a player gone: the client drops it by <c>p.uid</c>.</summary>
    public static JsonArray PlayerLeft(long playerId) =>
        Frame(new JsonObject { ["cmd"] = Int(DualWire.UserLeaveOrJoin), ["t"] = Int(2), ["p"] = new JsonObject { ["uid"] = Uid(playerId) } });

    /// <summary>UPDATE_HIDDEN_USER_COUNT (GM:383-388): players not listed, added to the count the client shows.</summary>
    public static JsonArray HiddenCount(long count) =>
        Frame(new JsonObject { ["cmd"] = Int(QilinWire.HiddenCount), ["ruc"] = Int(Money(count)) });

    /// <summary>UPDATE_HIDDEN_USER_ONLINE answered: a page of the players the list does not hold (12 a page; 13 asked).</summary>
    public static JsonArray HiddenPage(IReadOnlyList<QilinPlayer> players) =>
        Frame(new JsonObject { ["cmd"] = Int(QilinWire.HiddenPage), ["ps"] = Players(players, withBets: false) });

    /// <summary>START_GAME (GD:365-373): the new round's number; the client clears the chips and counts 28 s down.</summary>
    public static JsonArray StartGame(long roundNumber)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(roundNumber);
        return Frame(new JsonObject { ["cmd"] = Int(QilinWire.StartGame), ["sid"] = Int(roundNumber) });
    }

    /// <summary>
    /// END_GAME_ANNOUNCE (GD:375-388): the dice, the steps (<c>qM</c> = their sum), the stop (<c>qP</c>), the minislot's gems
    /// and whether the round threw a triple (<c>isB</c>). Both <c>dice</c> and <c>resultDice</c> are read unchecked. The first
    /// frame that carries the result: sent once the close has committed.
    /// </summary>
    public static JsonArray EndGame(QilinRoundShown round) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(QilinWire.EndGame),
            ["resultDice"] = DiceOf(round),
            ["qM"] = Int(round.Steps),
            ["qP"] = Int(Tile(round.Stop)),
            ["dice"] = GemsOf(round),
            ["isB"] = round.Triple,
        });

    /// <summary>
    /// The player's own bet taken (900; GD:407-427, BC:145-153): <c>b</c> the chip just put down (ADDED to its bet on the gate;
    /// 0 or missing drops the whole frame), <c>m</c> its gold after it, <c>teb</c> the gate's total on the table.
    /// </summary>
    public static JsonArray SelfBet(int gate, long added, long gold, long gateTotal) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(QilinWire.SelfBet),
            ["eid"] = Int(Gate(gate)),
            ["b"] = Int(Positive(added)),
            ["m"] = Int(Money(gold)),
            ["teb"] = Int(Money(gateTotal)),
        });

    /// <summary>
    /// OTHERS_BET (901; BC:155-163, 213-276): <c>ets</c> each gate's total and players (all seven — the client flies the rise of
    /// each total as chips), <c>ps</c> the players whose bets are told with their gold and the chips put down since the last
    /// telling. A frame whose <c>ps</c> are all the receiving player flies no chips: its own already flew on its 900.
    /// </summary>
    public static JsonArray OthersBet(IReadOnlyList<QilinGateTotal> gateTotals, IReadOnlyList<QilinPlayerBets> bettors)
    {
        ArgumentNullException.ThrowIfNull(bettors);
        var players = new JsonArray();
        foreach (var bettor in bettors)
        {
            ArgumentException.ThrowIfNullOrEmpty(bettor.DisplayName);
            players.Add(new JsonObject
            {
                ["uid"] = Uid(bettor.PlayerId),
                ["dn"] = bettor.DisplayName,
                ["m"] = Int(Money(bettor.Gold)),
                ["b"] = Stakes(bettor.Added, "v"),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(QilinWire.OthersBet), ["ets"] = GateTotals(gateTotals), ["ps"] = players });
    }

    /// <summary>
    /// BETTING_MULTI taken — "Cược lại" or "Cược x2" (1953; GD:429-459, BC:165-177): <c>m</c> the gold after it, <c>bs</c> the
    /// player's TOTAL on each gate it touched. 🔴 No <c>ps</c> nor <c>ets</c>: with them the client replaces its bets by its own
    /// line of <c>ps</c> and, not finding itself, clears them all. The table's totals come with the next 901.
    /// </summary>
    public static JsonArray BetMulti(long gold, IReadOnlyList<QilinStake> totals)
    {
        ArgumentNullException.ThrowIfNull(totals);
        return Frame(new JsonObject { ["cmd"] = Int(DualWire.BetMulti), ["m"] = Int(Money(gold)), ["bs"] = Stakes(totals, "b") });
    }

    /// <summary>
    /// PAYOUT (908; GD:491-518; QilinPayoutController.ts:276-378): <c>ew</c> the two winning gates (the client lights them and adds
    /// a soi cầu dot from them) with the uids of their winners; <c>ps</c> the players paid — <c>m</c> the gold after the
    /// settlement, <c>wm</c> what the round gave back, stake and any jackpot share included ("+wm"). <c>dice</c> is read
    /// unchecked; <c>isD</c> 0 always (it shows a "x2" banner no rule has, owner Q10).
    /// </summary>
    public static JsonArray Payout(QilinRoundShown round, IReadOnlyList<int> winningGates, IReadOnlyList<IReadOnlyList<long>> winners, IReadOnlyList<QilinPayee> payees)
    {
        ArgumentNullException.ThrowIfNull(winningGates);
        ArgumentNullException.ThrowIfNull(winners);
        ArgumentNullException.ThrowIfNull(payees);
        if (winningGates.Count != 2 || winners.Count != 2)
        {
            throw new ArgumentException("A round wins two gates: its stop's parity and colour.", nameof(winningGates));
        }

        var gates = new JsonArray();
        for (var index = 0; index < winningGates.Count; index++)
        {
            var uids = new JsonArray();
            foreach (var playerId in winners[index])
            {
                uids.Add(Uid(playerId));
            }

            gates.Add(new JsonObject { ["eid"] = Int(Gate(winningGates[index])), ["wns"] = uids });
        }

        var paid = new JsonArray();
        foreach (var payee in payees)
        {
            ArgumentException.ThrowIfNullOrEmpty(payee.DisplayName);
            paid.Add(new JsonObject
            {
                ["uid"] = Uid(payee.PlayerId),
                ["dn"] = payee.DisplayName,
                ["m"] = Int(Money(payee.Gold)),
                ["wm"] = Int(Money(payee.Returned)),
            });
        }

        return Frame(new JsonObject
        {
            ["cmd"] = Int(QilinWire.Payout),
            ["ew"] = gates,
            ["ps"] = paid,
            ["dice"] = GemsOf(round),
            ["isD"] = Int(0),
        });
    }

    /// <summary>
    /// FETCH_BETTING_HISTORY (1954; QilinBetHistoryItem.ts:57-104): <c>sid</c> "#sid", <c>et</c> Unix MILLISECONDS (a number:
    /// <c>new Date(et)</c>), <c>ew</c> exactly two parts "colour,parity" (three parts show nothing), <c>rs</c> truthy (the
    /// client only tests it), <c>wm</c> the round's net, signed, <c>bs</c> each gate's total. <c>count</c> is not read.
    /// </summary>
    public static JsonArray BetHistory(IReadOnlyList<QilinHistoryItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var rows = new JsonArray();
        foreach (var item in items)
        {
            // A refunded round has no stop: "" shows no result and no amount (both read as falsy), as nothing was won or lost.
            var result = item is { Colour: { } colour, Parity: { } parity }
                ? Colour(colour).ToString(CultureInfo.InvariantCulture) + "," + Parity(parity).ToString(CultureInfo.InvariantCulture)
                : string.Empty;
            rows.Add(new JsonObject
            {
                ["sid"] = Int(item.RoundNumber),
                ["et"] = Int(item.BetAtUnixMilliseconds),
                ["st"] = Int(item.BetAtUnixMilliseconds),
                ["ew"] = result,
                ["rs"] = result,
                ["wm"] = Int(item.Net),
                ["bs"] = Stakes(item.Stakes, "v"),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.BetHistory), ["items"] = rows, ["count"] = Int(items.Count) });
    }

    /// <summary>FETCH_TOP_PLAYERS (1960; QilinRankingPopup.ts:42-56): <c>d</c> — <c>r</c> from 1, <c>dN</c> (capital N), <c>m</c>; 10 shown.</summary>
    public static JsonArray Top(IReadOnlyList<QilinRank> ranks)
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
    /// FETCH_JP_HISTORY (1963; QilinJackpotRankingItem.ts:53-93; QilinTopJackpotList.ts:60-118): long names —
    /// <c>timestamp</c> Unix ms, <c>jackpotAmount</c>, <c>results</c> the three gems (0..6), <c>winners</c> with
    /// <c>displayName</c>, <c>betAmount</c>, <c>jackpotWin</c>. <c>blacks</c> and <c>count</c> are not read.
    /// </summary>
    public static JsonArray JackpotHistory(IReadOnlyList<QilinJackpotPopShown> pops)
    {
        ArgumentNullException.ThrowIfNull(pops);
        var items = new JsonArray();
        foreach (var pop in pops)
        {
            var gems = new JsonArray();
            foreach (var gem in pop.Gems)
            {
                gems.Add(Int(Gate(gem)));
            }

            var winners = new JsonArray();
            foreach (var winner in pop.Winners)
            {
                winners.Add(new JsonObject
                {
                    ["displayName"] = winner.DisplayName,
                    ["betAmount"] = Int(Money(winner.Stake)),
                    ["jackpotWin"] = Int(Money(winner.Won)),
                });
            }

            items.Add(new JsonObject
            {
                ["timestamp"] = Int(pop.At.ToUnixTimeMilliseconds()),
                ["jackpotAmount"] = Int(Money(pop.Amount)),
                ["results"] = gems,
                ["winners"] = winners,
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.JackpotHistory), ["items"] = items, ["count"] = Int(pops.Count) });
    }

    /// <summary>JACKPOT_BALANCE (207): the pool's meter.</summary>
    public static JsonArray JackpotMeter(long amount) => Frame(JackpotFrames.MeterOf(amount));

    /// <summary>
    /// JACKPOT_BALANCE_EXPLODE (206; QilinPayoutController.ts:190-234): the pool after the pop, and the uids it was shared to — the
    /// player's own uid there makes it a winner, credited by its <c>wm</c> of the payout (<c>mX</c> is not read).
    /// </summary>
    public static JsonArray JackpotPopped(long amount, IReadOnlyList<JackpotWinnerShown> winners) => Frame(JackpotFrames.PopOf(amount, winners));

    /// <summary>CHAT told (GD:461-470): <c>dn</c> and <c>mgs</c> shown; the writer gets its own line back — the client never shows it itself.</summary>
    public static JsonArray Chat(long writerId, string displayName, string line)
    {
        ArgumentException.ThrowIfNullOrEmpty(displayName);
        ArgumentException.ThrowIfNullOrEmpty(line);
        return Frame(new JsonObject { ["cmd"] = Int(DualWire.UserChat), ["uid"] = Uid(writerId), ["dn"] = displayName, ["mgs"] = line });
    }

    /// <summary>FETCH_CHAT_HISTORY answered (GD:472-489): <c>d</c> the lines, oldest first; the client keeps the last 30.</summary>
    public static JsonArray ChatHistory(IReadOnlyList<QilinChatLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var list = new JsonArray();
        foreach (var line in lines)
        {
            ArgumentException.ThrowIfNullOrEmpty(line.DisplayName);
            ArgumentNullException.ThrowIfNull(line.Line);
            list.Add(new JsonObject { ["dn"] = line.DisplayName, ["mgs"] = line.Line });
        }

        return Frame(new JsonObject { ["cmd"] = Int(QilinWire.FetchChatHistory), ["d"] = list });
    }

    /// <summary>REFRESH_MONEY (GD:218-236): <c>m</c> the gold, <c>As.safe</c> the safe (kept, not shown).</summary>
    public static JsonArray RefreshMoney(long gold, long safe) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(QilinWire.RefreshMoney),
            ["m"] = Int(Money(gold)),
            ["As"] = new JsonObject { ["gold"] = Int(Money(gold)), ["safe"] = Int(Money(safe)) },
        });

    /// <summary>MAINTAIN (369): the client shows its maintenance words and closes the game 3 s later unless a 904 comes.</summary>
    public static JsonArray Maintenance() => Frame(new JsonObject { ["cmd"] = Int(QilinWire.Maintain) });

    /// <summary>SERVER_MESSAGE (1): a banner of <c>mgs</c> for 1.5 s — the client's only way to show a refusal. No <c>t</c>, no
    /// <c>c</c>: either at 3 closes the game.</summary>
    public static JsonArray Error(string message) => DualFrames.Error(QilinWire.GameId, message);

    private static JsonArray Frame(JsonObject payload) => DualFrames.Extension(QilinWire.GameId, payload);

    private static JsonArray GateTotals(IReadOnlyList<QilinGateTotal> totals)
    {
        ArgumentNullException.ThrowIfNull(totals);
        if (totals.Count != 7)
        {
            throw new ArgumentException("One total for each of the seven gates, by eid 0..6.", nameof(totals));
        }

        var list = new JsonArray();
        for (var gate = 0; gate < totals.Count; gate++)
        {
            list.Add(new JsonObject
            {
                ["eid"] = Int(gate),
                ["ert"] = Int(Ratio(gate)),
                ["v"] = Int(Money(totals[gate].Amount)),
                ["uC"] = Int(Money(totals[gate].Players)),
            });
        }

        return list;
    }

    /// <summary>The ratio printed on a gate (owner Q2: the guide picture): Chẵn 2, Lẻ 2, Vàng 10, Hồng 10, Đỏ 5, Tím 3, Lam 3.</summary>
    private static int Ratio(int gate) => Gate(gate) switch
    {
        0 or 1 => 2,
        2 or 3 => 10,
        4 => 5,
        _ => 3,
    };

    private static JsonArray Players(IReadOnlyList<QilinPlayer> players, bool withBets)
    {
        ArgumentNullException.ThrowIfNull(players);
        var list = new JsonArray();
        foreach (var player in players)
        {
            list.Add(PlayerOf(player, withBets));
        }

        return list;
    }

    private static JsonObject PlayerOf(QilinPlayer player, bool withBets)
    {
        ArgumentException.ThrowIfNullOrEmpty(player.DisplayName);
        ArgumentNullException.ThrowIfNull(player.AvatarUrl);
        var line = new JsonObject
        {
            ["uid"] = Uid(player.PlayerId),
            ["dn"] = player.DisplayName,
            ["a"] = player.AvatarUrl,
            ["m"] = Int(Money(player.Gold)),
        };
        if (withBets)
        {
            line["b"] = Stakes(player.Bets, "v");
        }

        return line;
    }

    private static JsonArray Results(IReadOnlyList<QilinResultShown> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var list = new JsonArray();
        foreach (var result in results)
        {
            list.Add(string.Create(CultureInfo.InvariantCulture, $"{Colour(result.Colour)},{Parity(result.Parity)},{(result.Jackpot ? 1 : 0)}"));
        }

        return list;
    }

    private static JsonArray Chips()
    {
        var list = new JsonArray();
        foreach (var chip in QilinWire.Chips)
        {
            list.Add(Int(chip));
        }

        return list;
    }

    private static JsonArray Stakes(IReadOnlyList<QilinStake> stakes, string amountName)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        var list = new JsonArray();
        foreach (var stake in stakes)
        {
            list.Add(new JsonObject { ["eid"] = Int(Gate(stake.Gate)), [amountName] = Int(Positive(stake.Amount)) });
        }

        return list;
    }

    private static JsonObject DiceOf(QilinRoundShown round) =>
        new() { ["d1"] = Int(Die(round.D1)), ["d2"] = Int(Die(round.D2)), ["d3"] = Int(Die(round.D3)) };

    private static JsonObject GemsOf(QilinRoundShown round) =>
        new() { ["d1"] = Int(Gate(round.Gem1)), ["d2"] = Int(Gate(round.Gem2)), ["d3"] = Int(Gate(round.Gem3)) };

    /// <summary>The lobby's uid: the player id as text — the client compares it strictly with USER_INFO's.</summary>
    private static string Uid(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);

    private static int Gate(int gate) =>
        gate is >= 0 and <= 6 ? gate : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate is 0 to 6.");

    private static int Colour(int gate) =>
        gate is >= 2 and <= 6 ? gate : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A colour gate is 2 to 6.");

    private static int Parity(int gate) =>
        gate is 0 or 1 ? gate : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A parity gate is 0 (Chẵn) or 1 (Lẻ).");

    private static int Die(int face) =>
        face is >= 1 and <= 6 ? face : throw new ArgumentOutOfRangeException(nameof(face), face, "A die shows 1 to 6.");

    private static int Tile(int tile) =>
        tile is >= 1 and <= 32 ? tile : throw new ArgumentOutOfRangeException(nameof(tile), tile, "A tile is 1 to 32.");

    private static long Positive(long amount) =>
        amount > 0 ? amount : throw new ArgumentOutOfRangeException(nameof(amount), amount, "An amount is positive.");

    private static long Money(long amount) =>
        amount >= 0 ? amount : throw new ArgumentOutOfRangeException(nameof(amount), amount, "An amount is never negative.");

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}
