using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.Blackjack;

/// <summary>One hand as the client reads it: <c>{cs, bH, iSt}</c> (BFS:1109-1125).</summary>
/// <param name="Done">Nothing more happens to it: the client moves on from the first hand of a split by itself (BFS:1147-1151).</param>
public sealed record BlackjackHandView(IReadOnlyList<int> Cards, long Bet, bool Done);

/// <summary>A pair bet in a 202: <c>{uid, m}</c>, the seat it stands on and how much (BFS:1032-1037).</summary>
public sealed record BlackjackPairView(long TargetId, long Amount);

/// <summary>
/// One player's entry of a frame of the round (1003, 1012, <c>fP</c>): only what the frame tells. <c>m</c> the gold after it; <c>mX</c>
/// everything back; <c>dpa</c> the net shown; <c>pr</c> the sign of the hands' result; <c>wbpe</c> the seats whose pair it won on;
/// <c>wbpm</c> what those paid beyond their stakes (docs/HOP-DONG-BLACKJACK.md §6).
/// </summary>
public sealed record BlackjackEntry(long PlayerId)
{
    public long? Gold { get; init; }

    public BlackjackHandView? Hand { get; init; }

    public BlackjackHandView? SecondHand { get; init; }

    public BlackjackPlayerState? State { get; init; }

    public long? Returned { get; init; }

    public long? Net { get; init; }

    public int? Result { get; init; }

    public IReadOnlyList<long>? WonPairsOn { get; init; }

    public long? PairWinnings { get; init; }
}

/// <summary>A seat as a 202 lists it (BMM:80-97, BFS:1018-1036).</summary>
public sealed record BlackjackSeatView(
    long PlayerId,
    string DisplayName,
    string AvatarUrl,
    long Gold,
    int Seat,
    BlackjackPlayerState State,
    bool InRound,
    BlackjackHandView? Hand,
    BlackjackHandView? SecondHand,
    long Insurance,
    IReadOnlyList<BlackjackPairView> Pairs);

/// <summary>A table as one socket joins it (202).</summary>
/// <param name="Resume">The socket's player has a bet in the round: <c>re</c>.</param>
/// <param name="DealerUp">The dealer's up card once dealt — 🔴 never the hole card (docs/HOP-DONG-BLACKJACK.md §8) — the client draws the back itself.</param>
public sealed record BlackjackTableView(
    long Stake,
    BlackjackPhase Phase,
    long RemainingMilliseconds,
    long MaximumBet,
    long TurnMilliseconds,
    bool Resume,
    int? DealerUp,
    IReadOnlyList<BlackjackSeatView> Seats);

/// <summary>
/// Blackjack's frames (docs/HOP-DONG-BLACKJACK.md), each spelled exactly as the client reads it, each an Extension frame
/// <c>[5, {cmd, …}]</c> with no gid. Every name is written out — no naming policy: <c>gS</c>, <c>rmT</c>, <c>Mu</c>, <c>MB</c>,
/// <c>2hand</c>, <c>wbpm</c> are case-exact. Where the client reads a card table's frame the same way — a table found (307, 308), a
/// chat line (102), an error (1) — the frame is the card tables' own (<see cref="TableFrames"/>). All sources are client files as
/// <see cref="BlackjackWire"/> names them; BMM = AloneBlackjackMessageManager.ts.
/// </summary>
public static class BlackjackFrames
{
    /// <summary>QUICK_PLAY or CREATE_TABLE answered with table <paramref name="table"/> on the asking socket's own server (TableViewController.ts:418-433): a table is never made (Q2).</summary>
    public static JsonArray TableFound(long command, int table, long stake, long serverId)
    {
        if (command is not (TableWire.QuickPlay or TableWire.CreateTable))
        {
            throw new ArgumentOutOfRangeException(nameof(command), command, "A table is the answer to 307 or 308.");
        }

        return TableFrames.TableFound(command, new TableTicket(BlackjackWire.RoomOf(table), serverId, BlackjackWire.GameId, stake, BlackjackWire.Seats));
    }

    /// <summary>INGAME_JOIN_TABLE_INFOS (BMM:71-103): the table, the dealer's entry first once dealt, then its seats.</summary>
    public static JsonArray JoinTableInfo(BlackjackTableView table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);

        var players = new JsonArray();
        if (table.DealerUp is { } up)
        {
            // One card: the client adds the card's back itself (BFS:1010-1014).
            players.Add(new JsonObject
            {
                ["C"] = true,
                ["uid"] = BlackjackWire.DealerUid,
                ["hand"] = new JsonObject { ["cs"] = Cards([up]) },
            });
        }

        foreach (var seat in table.Seats)
        {
            players.Add(Seat(seat));
        }

        var body = new JsonObject
        {
            ["cmd"] = Int(TableWire.Snapshot),
            ["b"] = Int(table.Stake),
            ["gS"] = Int((long)table.Phase),
            ["rmT"] = Int(table.RemainingMilliseconds),
            ["aid"] = Int(1),
            ["Mu"] = Int(BlackjackWire.Seats),
            ["MB"] = Int(table.MaximumBet),
            ["tft"] = Int(table.TurnMilliseconds),
            ["ps"] = players,
        };
        if (table.Resume)
        {
            body["re"] = Int(1);
        }

        return Extension(body);
    }

    /// <summary>INGAME_USER_LEAVE_AND_JOIN_TABLE, a player come (BMM:105-120).</summary>
    public static JsonArray PlayerJoined(long playerId, string displayName, string avatarUrl, long gold, int seat)
    {
        ArgumentNullException.ThrowIfNull(displayName);
        ArgumentNullException.ThrowIfNull(avatarUrl);
        return Extension(new JsonObject
        {
            ["cmd"] = Int(TableWire.SeatChange),
            ["t"] = Int(1),
            ["p"] = new JsonObject
            {
                ["C"] = false,
                ["a"] = avatarUrl,
                ["m"] = Int(Amount(gold)),
                ["sit"] = Int(seat),
                ["dn"] = displayName,
                ["uid"] = TableWire.Uid(playerId),
                ["pid"] = Int(0),
                ["r"] = false,
                ["As"] = new JsonObject(),
                ["id"] = Int(playerId),
            },
        });
    }

    /// <summary>INGAME_USER_LEAVE_AND_JOIN_TABLE, a player gone (BMM:121-125).</summary>
    public static JsonArray PlayerLeft(long playerId) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(TableWire.SeatChange),
            ["t"] = Int(2),
            ["p"] = new JsonObject { ["uid"] = TableWire.Uid(playerId) },
        });

    /// <summary>PREPARING_TO_DEAL_CARDS (BFS:634-673): <c>tfb</c> ms of betting. The client slides its re-bet buttons in only at exactly 10 s.</summary>
    public static JsonArray BettingOpened(long milliseconds) =>
        Extension(new JsonObject { ["cmd"] = Int(BlackjackWire.PreparingToDeal), ["tfb"] = Int(Amount(milliseconds)) });

    /// <summary>BET (BMM:126): <c>tb</c> the player's total now, <c>m</c> its gold after it.</summary>
    public static JsonArray BetPlaced(long playerId, long total, long gold) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(BlackjackWire.Bet),
            ["uid"] = TableWire.Uid(playerId),
            ["tb"] = Int(Amount(total)),
            ["m"] = Int(Amount(gold)),
        });

    /// <summary>BET_PAIR (BMM:126, BFS:814-858): <c>b</c> the chip just put down, <c>tar.tbP</c> the total on that seat's pair over every bettor, <c>m</c> the bettor's gold after it.</summary>
    public static JsonArray PairPlaced(long bettorId, long targetId, long onTarget, long gold, long amount) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(BlackjackWire.BetPair),
            ["uid"] = TableWire.Uid(bettorId),
            ["tar"] = new JsonObject { ["uid"] = TableWire.Uid(targetId), ["tbP"] = Int(Amount(onTarget)) },
            ["m"] = Int(Amount(gold)),
            ["b"] = Int(Amount(amount)),
        });

    /// <summary>
    /// DEAL_CARDS (BFS:1049-1108): 🔴 the dealer's entry first and with its up card alone — the client reads <c>cs[0]</c> and draws the
    /// back; every seat's two cards after it. The client deals two cards to EVERY entry (BFS:1098, 1101): a player with no hand is no entry.
    /// </summary>
    public static JsonArray Dealt(int dealerUp, IReadOnlyList<BlackjackEntry> seats, long checkingMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(seats);
        var entries = new JsonArray(new JsonObject { ["uid"] = BlackjackWire.DealerUid, ["hand"] = new JsonObject { ["cs"] = Cards([dealerUp]) } });
        foreach (var seat in seats)
        {
            if (seat.Hand is null)
            {
                throw new ArgumentException("An entry of a 1003 holds a hand: the client deals it two cards in any case.", nameof(seats));
            }

            entries.Add(Entry(seat));
        }

        return Extension(new JsonObject { ["cmd"] = Int(BlackjackWire.DealCards), ["ps"] = entries, ["tfch"] = Int(Amount(checkingMilliseconds)) });
    }

    /// <summary>CHANGE_TURN (BMM:142): <c>fP</c>, when there is one, what the seat before did (BFS:1424-1503); <c>tP.uid</c> the seat now.</summary>
    public static JsonArray TurnChanged(BlackjackEntry? last, long turnPlayerId)
    {
        var body = new JsonObject { ["cmd"] = Int(BlackjackWire.ChangeTurn) };
        if (last is not null)
        {
            body["fP"] = Entry(last);
        }

        body["tP"] = new JsonObject { ["uid"] = TableWire.Uid(turnPlayerId) };
        return Extension(body);
    }

    /// <summary>TAKE_EVEN_MONEY (BFS:1688-1700): <c>m</c> the gold after it, <c>mX</c> what it won.</summary>
    public static JsonArray EvenMoney(long playerId, long gold, long won) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(BlackjackWire.TakeEvenMoney),
            ["uid"] = TableWire.Uid(playerId),
            ["m"] = Int(Amount(gold)),
            ["mX"] = Int(Amount(won)),
        });

    /// <summary>INSURANCE (BFS:1675-1687): <c>insrc</c> what it cost, <c>m</c> the gold after it.</summary>
    public static JsonArray InsuranceBought(long playerId, long insurance, long gold) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(BlackjackWire.Insurance),
            ["uid"] = TableWire.Uid(playerId),
            ["insrc"] = Int(Amount(insurance)),
            ["m"] = Int(Amount(gold)),
        });

    /// <summary>SURRENDER (BFS:1433-1463): <c>mX</c> what comes back, <c>dpa</c> the net shown, <c>pr</c> below zero, <c>m</c> the gold after it.</summary>
    public static JsonArray Surrendered(long playerId, long returned, long net, long gold) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(BlackjackWire.Surrender),
            ["uid"] = TableWire.Uid(playerId),
            ["pS"] = Int((long)BlackjackPlayerState.Surrender),
            ["mX"] = Int(Amount(returned)),
            ["dpa"] = Int(net),
            ["pr"] = Int(-1),
            ["m"] = Int(Amount(gold)),
        });

    /// <summary>HIT (BMM:126, BFS:1109-1129): the hands whole; the client deals what it has not dealt yet.</summary>
    public static JsonArray Hit(BlackjackEntry entry) => Extension(WithCommand(BlackjackWire.Hit, entry));

    /// <summary>STAND of the first hand of a split (BFS:1591-1596). A last hand's stand goes in the next <c>fP</c>.</summary>
    public static JsonArray StoodFirstHand(long playerId) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(BlackjackWire.Stand),
            ["uid"] = TableWire.Uid(playerId),
            ["pS"] = Int((long)BlackjackPlayerState.Stand),
        });

    /// <summary>
    /// SPLIT (BMM:126-133, BFS:1521-1590): 🔴 <c>hand</c> holds the SECOND card of the pair and plays first, <c>2hand</c> the first
    /// (docs/HOP-DONG-BLACKJACK.md §6); <c>m</c> the gold after it.
    /// </summary>
    public static JsonArray Split(BlackjackEntry entry) => Extension(WithCommand(BlackjackWire.Split, entry));

    /// <summary>DOUBLE_DOWN (BMM:134-141): the hands whole, <c>bH</c> doubled on the one played, <c>m</c> the gold after it.</summary>
    public static JsonArray Doubled(BlackjackEntry entry) => Extension(WithCommand(BlackjackWire.DoubleDown, entry));

    /// <summary>
    /// FINISH_GAME (BFS:329-432): 🔴 the dealer's entry first with ALL its cards — the one frame that shows the hole card — then the
    /// seats still in the round. <c>fP</c> is the last move, its player's money with it and in no entry of <c>ps</c> (the client pays
    /// both); <c>{}</c> when there is none.
    /// </summary>
    public static JsonArray Finished(IReadOnlyList<int> dealer, IReadOnlyList<BlackjackEntry> seats, BlackjackEntry? last)
    {
        ArgumentNullException.ThrowIfNull(dealer);
        ArgumentNullException.ThrowIfNull(seats);
        var entries = new JsonArray(new JsonObject { ["uid"] = BlackjackWire.DealerUid, ["hand"] = new JsonObject { ["cs"] = Cards(dealer) } });
        foreach (var seat in seats)
        {
            if (last is not null && seat.PlayerId == last.PlayerId)
            {
                throw new ArgumentException("The last move's player is in fP, not in ps: the client would pay it twice.", nameof(seats));
            }

            entries.Add(Entry(seat));
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(BlackjackWire.FinishGame),
            ["ps"] = entries,
            ["fP"] = last is null ? new JsonObject() : Entry(last),
        });
    }

    /// <summary>MESSAGE_INGAME with <c>t</c> 3 (BMM:67-70): the client shows the words and leaves the table.</summary>
    public static JsonArray Dismissed(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(BlackjackWire.MessageInGame), ["message"] = message, ["t"] = Int(3) });
    }

    /// <summary>A chat line (102): the card tables' own.</summary>
    public static JsonArray Chat(long writerId, string line) => TableFrames.Chat(writerId, line);

    /// <summary>An error (1): the card tables' own (BMM:142-145).</summary>
    public static JsonArray Error(string message) => TableFrames.Error(message);

    private static JsonObject Seat(BlackjackSeatView seat)
    {
        ArgumentNullException.ThrowIfNull(seat.DisplayName);
        ArgumentNullException.ThrowIfNull(seat.AvatarUrl);
        var row = new JsonObject
        {
            ["C"] = false,
            ["m"] = Int(Amount(seat.Gold)),
            ["pS"] = Int((long)seat.State),
            ["sit"] = Int(seat.Seat),
            ["dn"] = seat.DisplayName,
            ["uid"] = TableWire.Uid(seat.PlayerId),
            ["r"] = seat.InRound,
            ["pi"] = seat.InRound,
            ["pid"] = Int(0),
            ["As"] = new JsonObject(),
            ["a"] = seat.AvatarUrl,
            ["id"] = Int(seat.PlayerId),
        };
        if (seat.Hand is { } hand)
        {
            row["hand"] = Hand(hand);
        }

        if (seat.SecondHand is { } second)
        {
            row["2hand"] = Hand(second);
        }

        if (seat.Insurance > 0)
        {
            row["insrc"] = Int(seat.Insurance);
        }

        if (seat.Pairs.Count > 0)
        {
            var pairs = new JsonArray();
            foreach (var pair in seat.Pairs)
            {
                pairs.Add(new JsonObject { ["uid"] = TableWire.Uid(pair.TargetId), ["m"] = Int(Amount(pair.Amount)) });
            }

            row["bpes"] = pairs;
        }

        return row;
    }

    private static JsonObject WithCommand(long command, BlackjackEntry entry)
    {
        var body = Entry(entry);
        var withCommand = new JsonObject { ["cmd"] = Int(command) };
        foreach (var (name, value) in body.ToArray())
        {
            body.Remove(name);
            withCommand[name] = value;
        }

        return withCommand;
    }

    private static JsonObject Entry(BlackjackEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var body = new JsonObject { ["uid"] = TableWire.Uid(entry.PlayerId) };
        if (entry.State is { } state)
        {
            body["pS"] = Int((long)state);
        }

        if (entry.Hand is { } hand)
        {
            body["hand"] = Hand(hand);
        }

        if (entry.SecondHand is { } second)
        {
            body["2hand"] = Hand(second);
        }

        if (entry.Gold is { } gold)
        {
            body["m"] = Int(Amount(gold));
        }

        if (entry.Returned is { } returned)
        {
            body["mX"] = Int(Amount(returned));
        }

        if (entry.Net is { } net)
        {
            body["dpa"] = Int(net);
        }

        if (entry.Result is { } result)
        {
            body["pr"] = Int(result);
        }

        if (entry.WonPairsOn is { Count: > 0 } won)
        {
            var targets = new JsonArray();
            foreach (var target in won)
            {
                targets.Add(new JsonObject { ["uid"] = TableWire.Uid(target) });
            }

            body["wbpe"] = targets;
        }

        if (entry.PairWinnings is { } winnings)
        {
            body["wbpm"] = Int(Amount(winnings));
        }

        return body;
    }

    private static JsonObject Hand(BlackjackHandView hand)
    {
        ArgumentNullException.ThrowIfNull(hand.Cards);
        return new JsonObject { ["cs"] = Cards(hand.Cards), ["bH"] = Int(Amount(hand.Bet)), ["iSt"] = hand.Done };
    }

    private static JsonArray Cards(IReadOnlyList<int> cards)
    {
        var list = new JsonArray();
        foreach (var card in cards)
        {
            list.Add(Int(card is >= 0 and < 52 ? card : throw new ArgumentOutOfRangeException(nameof(cards), card, "A card is numbered 0 to 51.")));
        }

        return list;
    }

    private static JsonArray Extension(JsonObject payload) => [Int(TableWire.ExtensionResponse), payload];

    /// <summary>An amount on the wire: a whole number the client's JavaScript holds exactly (CLAUDE.md rule 13).</summary>
    private static long Amount(long amount) =>
        amount is >= 0 and <= 9_007_199_254_740_991 ? amount : throw new ArgumentOutOfRangeException(nameof(amount), amount, "An amount on the wire is 0 to 2^53 - 1.");

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
