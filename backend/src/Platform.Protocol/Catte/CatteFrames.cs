using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.Catte;

/// <summary>
/// Catte's frames, each spelled exactly as the generation-B client reads it (docs/cong/go88/HOP-DONG-CATTE.md §5-§8). Client
/// source: CC = Client …/subgames/catte/scripts/T017/CatteController.ts of Go88 (Hitclub's T016, same lines). Every name is
/// written out — no naming policy: <c>fP</c>, <c>tP</c>, <c>iGC</c>, <c>iDTA</c>, <c>lpi</c>, <c>wcr</c>, <c>lt</c>, <c>mX</c>,
/// <c>dCs</c>, <c>iTn</c>, <c>tfegTb</c> are case-exact.
/// </summary>
/// <remarks>
/// <para>HIDDEN CARDS (contract §11). A frame here has room for ONE seat's cards at most: the deal's <c>cs</c>, a card laid face
/// down (<c>iGC</c>) and the resume snapshot's <c>cs</c> each go where only that seat's frame carries them; whose they are and which
/// socket gets the frame are decided where the frame is made and sent, from ONE seat's view of the round. A card face down is
/// <c>-1</c> to everybody else (<c>fP.c</c>, <c>dCs</c>). The result frames show cards after the settlement only: the last card of
/// each seat of round 6, every hand of an instant win — never the two cards of a seat shut out.</para>
/// <para>NEVER SENT: <c>pS</c> in 1801 (a row with <c>pS: 0</c> is skipped, CC:518-519); a 1801 row of a seat not dealt in; <c>gS</c> 5
/// and <c>r5W</c> (this server never resumes a page into a result, CC:595-597, :960-973); a 1800 before an instant win (its 1801 deals
/// the hands itself, CC:345-361).</para>
/// </remarks>
public static class CatteFrames
{
    private const int MinimumPlayers = 2;
    private const int MaximumPlayers = 6;

    // lt of a 1801 row (CC:384-399): 1 a loser of an instant win, 2 a seat shut out; absent, a seat of round 6.
    private const long LostToInstantWin = 1;
    private const long ShutOut = 2;

    // wcr of the instant win's row (CC:1159-1192): 1 six cards below six, 2 one suit, 3 four of a kind.
    private const int FewestKind = 1;
    private const int MostKind = 3;

    // The client is JavaScript: a number on the wire is 2^53 - 1 at the most (CLAUDE.md §3.2, 13).
    private const long MostOnTheWire = 9_007_199_254_740_991;

    /// <summary>A snapshot (202) of a Catte table: the table's, and <c>tfegTb</c> — how long a result of round 6 shows (CC:574).</summary>
    public static JsonArray Snapshot(TableSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return TableFrames.Snapshot(table, (long)table.Phase, Extras());
    }

    /// <summary>
    /// 1800, the deal, to ONE page (CC:96-175): <c>cs</c> the receiver's six cards — none for a page not dealt in, which then draws
    /// no hand (CC:136-142) —, <c>lpi</c> everybody dealt in, by seat (the page marks who plays, CC:98-104).
    /// </summary>
    public static JsonArray Deal(IReadOnlyList<int> hand, IReadOnlyList<long> dealtPlayerIds)
    {
        ArgumentNullException.ThrowIfNull(hand);
        Dealt(dealtPlayerIds);
        if (hand.Count is not (0 or CatteWire.HandSize))
        {
            throw new ArgumentException("A deal is six cards to a seat dealt in, none to any other page.", nameof(hand));
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(CatteWire.Deal),
            ["cs"] = Cards(hand),
            ["lpi"] = Uids(dealtPlayerIds),
        });
    }

    /// <summary>1802 that opens a round: only <c>tP</c>, the seat that leads, in round 0 as the page counts (CC:180-181, :258-266).</summary>
    public static JsonArray FirstTurn(long playerId) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(CatteWire.Turn),
            ["tP"] = new JsonObject { ["uid"] = TableWire.Uid(playerId), ["r"] = Int(0) },
        });

    /// <summary>
    /// 1802 after a card, as everybody but the seat that played it face down sees it (CC:176-254): <c>fP</c> the seat, the round
    /// it played in counted from 1, and the card — <c>-1</c> face down —; <c>tP</c> the seat to play and its round counted from 0,
    /// left out when nobody plays any more; <c>iDTA</c> the seats shut out, with the card that ends round 4 only.
    /// </summary>
    public static JsonArray Turn(CattePlay play)
    {
        ArgumentNullException.ThrowIfNull(play);
        return Played(play, ownCard: null);
    }

    /// <summary>
    /// 1802 to the seat that laid <paramref name="ownCard"/> face down, and to it alone: <see cref="Turn(CattePlay)"/> with
    /// <c>fP.iGC</c>, the card — its page finds it in the hand by that code (CC:217-219). In any other frame it is a card shown.
    /// </summary>
    public static JsonArray TurnToFolder(CattePlay play, int ownCard)
    {
        ArgumentNullException.ThrowIfNull(play);
        if (play.Card is not null)
        {
            throw new ArgumentException("iGC is the card of a seat that played face down.", nameof(play));
        }

        return Played(play, Card(ownCard));
    }

    /// <summary>
    /// 1801 of a round played to round 6 (contract §7.1; CC:393-441, :482-524): <c>fP</c> the seat that won round 5 and shows its
    /// last card first, with that card; <c>ps</c> every other seat dealt in — a seat of round 6 with its last card, a seat shut out
    /// with <c>lt</c> 2 and no card. <c>fP</c> is not in <c>ps</c>: it would be paid twice (CC:512-524).
    /// </summary>
    public static JsonArray Showdown(CatteResultRow leader, IReadOnlyList<CatteResultRow> others)
    {
        ArgumentNullException.ThrowIfNull(leader);
        ArgumentNullException.ThrowIfNull(others);
        if (leader.ShutOut || leader.LastCard is null || !others.Any(row => !row.ShutOut))
        {
            throw new ArgumentException("A showdown is led by a seat of round 6 that shows its last card, and another seat shows one.", nameof(leader));
        }

        Paid([.. others.Prepend(leader).Select(row => (row.PlayerId, row.Net, row.Balance))]);
        return Extension(new JsonObject { ["cmd"] = Int(CatteWire.Finish), ["fP"] = Row(leader), ["ps"] = Rows(others) });
    }

    /// <summary>
    /// 1801 of a round won after round 4 by the one seat not shut out (contract §7.2; CC:407-419, :443-450): <c>fP</c> the winner,
    /// with no card; <c>ps</c> every seat shut out, <c>lt</c> 2.
    /// </summary>
    public static JsonArray LastStanding(CatteResultRow winner, IReadOnlyList<CatteResultRow> shutOut)
    {
        ArgumentNullException.ThrowIfNull(winner);
        ArgumentNullException.ThrowIfNull(shutOut);
        if (winner.ShutOut || winner.LastCard is not null || shutOut.Count == 0 || shutOut.Any(row => !row.ShutOut))
        {
            throw new ArgumentException("The one seat not shut out wins with no card shown; every other seat was shut out.", nameof(shutOut));
        }

        Paid([.. shutOut.Prepend(winner).Select(row => (row.PlayerId, row.Net, row.Balance))]);
        return Extension(new JsonObject { ["cmd"] = Int(CatteWire.Finish), ["fP"] = Row(winner), ["ps"] = Rows(shutOut) });
    }

    /// <summary>
    /// 1801 of an instant win (contract §7.3; CC:339-391): no <c>fP</c> — it would be paid a second time (CC:513-516) —; <c>ps</c> every
    /// seat dealt in with its six cards (<c>cs</c>, the page deals them itself, CC:342-361), the winner's kind (<c>wcr</c>) on its row,
    /// <c>lt</c> 1 on every other.
    /// </summary>
    public static JsonArray InstantWin(IReadOnlyList<CatteInstantRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count(row => row.Kind is not null) != 1 || rows.Any(row => row.Kind is < FewestKind or > MostKind))
        {
            throw new ArgumentException("One seat wins an instant win, of kind 1, 2 or 3.", nameof(rows));
        }

        Paid([.. rows.Select(row => (row.PlayerId, row.Net, row.Balance))]);
        var list = new JsonArray();
        foreach (var row in rows)
        {
            ArgumentNullException.ThrowIfNull(row.Hand);
            if (row.Hand.Count != CatteWire.HandSize)
            {
                throw new ArgumentException("Every row of an instant win shows its six cards.", nameof(rows));
            }

            var item = new JsonObject { ["uid"] = TableWire.Uid(row.PlayerId), ["cs"] = Cards(row.Hand) };
            if (row.Kind is { } kind)
            {
                item["wcr"] = Int(kind);
            }
            else
            {
                item["lt"] = Int(LostToInstantWin);
            }

            item["mX"] = Int(row.Net);
            item["m"] = Int(row.Balance);
            list.Add(item);
        }

        return Extension(new JsonObject { ["cmd"] = Int(CatteWire.Finish), ["ps"] = list });
    }

    /// <summary>
    /// 202 with <c>re: true</c>, for ONE dealt seat back in a running round (contract §8; CC:555-605, :974-1071): the table's snapshot
    /// and <c>tfegTb</c>; <c>rmT</c> what is left of the turn less the client's margin, never below 0; on every row <c>pi</c>; on every
    /// dealt row <c>dCs</c>, its cards played round by round as the page shows them — the code of a card still face up, <c>-1</c> for
    /// one face down or beaten —, and <c>iTn: true</c> on the row of the seat to play; on the receiver's row and no other <c>cs</c>,
    /// its cards left.
    /// </summary>
    public static JsonArray ResumeSnapshot(TableSnapshot table, CatteResume resume)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(resume);
        ArgumentNullException.ThrowIfNull(resume.Hand);
        ArgumentNullException.ThrowIfNull(resume.Seats);
        if (table.Phase != TablePhase.Playing || table.Wire != TableWireKind.GenerationB)
        {
            throw new ArgumentException("A seat resumes a running round on the generation-B wire.", nameof(table));
        }

        if (resume.TurnMillisecondsLeft < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(resume), resume.TurnMillisecondsLeft, "Time left is never below 0.");
        }

        var seats = new Dictionary<long, CatteSeatProgress>();
        foreach (var seat in resume.Seats)
        {
            ArgumentNullException.ThrowIfNull(seat.Played);
            if (!seats.TryAdd(seat.PlayerId, seat) || seat.Played.Count > CatteWire.PlayedRounds || (!seat.Dealt && seat.Played.Count > 0))
            {
                throw new ArgumentException("A seat is given once; a seat dealt in played 0 to 5 cards, any other none.", nameof(resume));
            }
        }

        if (!seats.TryGetValue(resume.PlayerId, out var own) || !own.Dealt || own.Played.Count + resume.Hand.Count != CatteWire.HandSize
            || !seats.TryGetValue(resume.TurnPlayerId, out var turn) || !turn.Dealt)
        {
            throw new ArgumentException("The receiver is dealt in and holds six cards less those it played; the seat to play is dealt in.", nameof(resume));
        }

        var frame = TableFrames.Snapshot(table, (long)table.Phase, Extras());
        var payload = (JsonObject)frame[1]!;
        var rows = (JsonArray)payload["ps"]!;
        for (var i = 0; i < table.Players.Count; i++)
        {
            var playerId = table.Players[i].PlayerId;
            if (seats.Count != table.Players.Count || !seats.TryGetValue(playerId, out var seat))
            {
                throw new ArgumentException("Every seat of the table has its progress.", nameof(resume));
            }

            var row = (JsonObject)rows[i]!;
            row["pi"] = seat.Dealt;
            if (!seat.Dealt)
            {
                continue;
            }

            var played = new JsonArray();
            foreach (var code in seat.Played)
            {
                played.Add(Int(code == CatteWire.FaceDown ? CatteWire.FaceDown : Card(code)));
            }

            row["dCs"] = played;
            if (playerId == resume.TurnPlayerId)
            {
                row["iTn"] = true;
            }

            if (playerId == resume.PlayerId)
            {
                // The one place a hand goes: the row of the player the snapshot is for.
                row["cs"] = Cards(resume.Hand);
            }
        }

        payload["re"] = TableFrames.ResumeMark(table);
        payload["rmT"] = Int(Math.Min(Math.Max(0, resume.TurnMillisecondsLeft - CatteWire.ResumeMarginMilliseconds), CatteWire.TurnBarMilliseconds));
        return frame;
    }

    private static JsonObject Extras() => new() { ["tfegTb"] = Int(CatteWire.ShowdownResultMilliseconds) };

    private static JsonArray Played(CattePlay play, int? ownCard)
    {
        ArgumentNullException.ThrowIfNull(play.ShutOut);
        if (play.Round is < 1 or > CatteWire.PlayedRounds)
        {
            throw new ArgumentOutOfRangeException(nameof(play), play.Round, "A card is played in round 1 to 5.");
        }

        if ((play.NextPlayerId is null) != (play.NextRound is null)
            || (play.NextRound is { } next && (next < play.Round || next > play.Round + 1 || next > CatteWire.PlayedRounds)))
        {
            throw new ArgumentException("The seat to play plays in the same round or the next, never past round 5; nobody, or a seat and its round.", nameof(play));
        }

        if (play.ShutOut.Count > 0 && (play.Round != CatteWire.PlayedRounds - 1 || play.NextRound == play.Round))
        {
            throw new ArgumentException("Seats are shut out by the card that ends round 4.", nameof(play));
        }

        if (play.Card is null && play.Round == CatteWire.PlayedRounds)
        {
            throw new ArgumentException("Every card of round 5 is played face up.", nameof(play));
        }

        var from = new JsonObject
        {
            ["uid"] = TableWire.Uid(play.PlayerId),
            ["r"] = Int(play.Round),
            ["c"] = Int(play.Card is { } card ? Card(card) : CatteWire.FaceDown),
        };
        if (ownCard is { } hidden)
        {
            from["iGC"] = Int(hidden);
        }

        var turn = new JsonObject { ["cmd"] = Int(CatteWire.Turn), ["fP"] = from };
        if (play.NextPlayerId is { } nextPlayer)
        {
            // tP.r counts from 0 (CC:259-260): the page shows r + 1, and a round ends where fP.r equals it (CC:184-188).
            turn["tP"] = new JsonObject { ["uid"] = TableWire.Uid(nextPlayer), ["r"] = Int(play.NextRound!.Value - 1) };
        }

        if (play.ShutOut.Count > 0)
        {
            turn["iDTA"] = Uids(play.ShutOut);
        }

        return Extension(turn);
    }

    // Every row's money as the client takes it: the winner alone above 0 (CC:527-533), each player once, balances never below 0.
    private static void Paid(IReadOnlyList<(long PlayerId, long Net, long Balance)> rows)
    {
        if (rows.Count is < MinimumPlayers or > MaximumPlayers || rows.Select(row => row.PlayerId).Distinct().Count() != rows.Count)
        {
            throw new ArgumentException("Two to six seats are dealt in, each with one row.", nameof(rows));
        }

        if (rows.Count(row => row.Net > 0) != 1 || rows.Any(row => row.Net == 0)
            || rows.Any(row => row.Net is < -MostOnTheWire or > MostOnTheWire || row.Balance is < 0 or > MostOnTheWire))
        {
            throw new ArgumentOutOfRangeException(nameof(rows), "One winner above 0, every loser below; every number within 2^53 − 1, no balance below 0.");
        }
    }

    private static JsonObject Row(CatteResultRow row)
    {
        var item = new JsonObject { ["uid"] = TableWire.Uid(row.PlayerId) };
        if (row.ShutOut)
        {
            if (row.LastCard is not null)
            {
                throw new ArgumentException("A seat shut out shows no card.", nameof(row));
            }

            item["lt"] = Int(ShutOut);
        }
        else if (row.LastCard is { } last)
        {
            item["c"] = Int(Card(last));
        }

        item["mX"] = Int(row.Net);
        item["m"] = Int(row.Balance);
        return item;
    }

    private static JsonArray Rows(IReadOnlyList<CatteResultRow> rows)
    {
        var list = new JsonArray();
        foreach (var row in rows)
        {
            ArgumentNullException.ThrowIfNull(row);
            if (!row.ShutOut && row.LastCard is null)
            {
                throw new ArgumentException("A seat of round 6 shows its last card.", nameof(rows));
            }

            list.Add(Row(row));
        }

        return list;
    }

    private static JsonArray Uids(IReadOnlyList<long> playerIds)
    {
        var uids = new JsonArray();
        foreach (var playerId in playerIds)
        {
            uids.Add(TableWire.Uid(playerId));
        }

        return uids;
    }

    private static void Dealt(IReadOnlyList<long> playerIds)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        if (playerIds.Count is < MinimumPlayers or > MaximumPlayers || playerIds.Distinct().Count() != playerIds.Count)
        {
            throw new ArgumentException("Two to six players are dealt in, each once.", nameof(playerIds));
        }
    }

    private static int Card(int code) =>
        code is >= 0 and < CatteWire.DeckSize ? code : throw new ArgumentOutOfRangeException(nameof(code), code, "A card is a code from 0 to 51.");

    private static JsonArray Cards(IReadOnlyList<int> codes)
    {
        var cards = new JsonArray();
        var seen = 0UL;
        foreach (var code in codes)
        {
            if ((seen & (1UL << Card(code))) != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(codes), code, "A card is given once.");
            }

            seen |= 1UL << code;
            cards.Add(Int(code));
        }

        return cards;
    }

    private static JsonArray Extension(JsonObject payload) => [Int(TableWire.ExtensionResponse), payload];

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}

/// <summary>A card played (1802): who, in which round, which card, who plays next.</summary>
/// <param name="Round"><c>fP.r</c>: 1 to 5.</param>
/// <param name="Card"><c>fP.c</c>: the card played face up; null for a card face down (<c>-1</c>).</param>
/// <param name="NextPlayerId"><c>tP.uid</c>: null when nobody plays any more — the round is over, or round 6 is the machine's.</param>
/// <param name="NextRound">The round <paramref name="NextPlayerId"/> plays in, 1 to 5; <c>tP.r</c> is this less 1.</param>
/// <param name="ShutOut"><c>iDTA</c>: the seats shut out, with the card that ends round 4 only.</param>
public sealed record CattePlay(long PlayerId, int Round, int? Card, long? NextPlayerId, int? NextRound, IReadOnlyList<long> ShutOut);

/// <summary>A row of 1801 after round 4 or 6.</summary>
/// <param name="Net"><c>mX</c>: the seat's net of the round, after the rake; above 0 for the winner alone.</param>
/// <param name="Balance"><c>m</c>: the number under the name from now on.</param>
/// <param name="LastCard"><c>c</c>: the card it shows in round 6; null for a seat shut out, and for the winner of an early end.</param>
/// <param name="ShutOut"><c>lt: 2</c>.</param>
public sealed record CatteResultRow(long PlayerId, long Net, long Balance, int? LastCard, bool ShutOut);

/// <summary>A row of 1801 of an instant win.</summary>
/// <param name="Hand"><c>cs</c>: its six cards.</param>
/// <param name="Kind"><c>wcr</c>, the winner's kind (1 to 3); null for every other seat, which is told <c>lt: 1</c>.</param>
public sealed record CatteInstantRow(long PlayerId, IReadOnlyList<int> Hand, int? Kind, long Net, long Balance);

/// <summary>A seat during a round as anybody may know it — never its cards in hand.</summary>
/// <param name="Dealt"><c>pi</c>.</param>
/// <param name="Played"><c>dCs</c>: round by round, the code of a card the page still shows face up, <c>-1</c> for one face down or beaten.</param>
public sealed record CatteSeatProgress(long PlayerId, bool Dealt, IReadOnlyList<int> Played);

/// <summary>What a resume snapshot adds to the table's, for ONE player.</summary>
/// <param name="PlayerId">The player the snapshot is for: the only row that gets <c>cs</c>.</param>
/// <param name="Hand"><c>cs</c>: its cards left.</param>
/// <param name="TurnPlayerId">The row that says <c>iTn</c>.</param>
/// <param name="TurnMillisecondsLeft">What is left of the running turn on the SERVER's clock; <c>rmT</c> is that less the client's margin.</param>
/// <param name="Seats">One for every row of the table's snapshot.</param>
public sealed record CatteResume(long PlayerId, IReadOnlyList<int> Hand, long TurnPlayerId, long TurnMillisecondsLeft, IReadOnlyList<CatteSeatProgress> Seats);
