using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.TienLen;

/// <summary>
/// Tiến Lên Miền Nam's frames, each spelled exactly as the client reads it. Contract: docs/HOP-DONG-TIEN-LEN.md. Client
/// source: TLFS = Client/assets/tlmn/_restored_scripts/r000/TienLenFullScreenGameView.ts; on the generation-B wire (Hitclub, Go88:
/// docs/cong/go88/HOP-DONG-BAN-CHOI.md §9.2) TLDL = subgames/tldl/scripts/T736/TLDLController.ts of their client. Every name is
/// written out — no naming policy: <c>tP</c>, <c>fP</c>, <c>dCs</c>, <c>rmC</c>, <c>whR</c>, <c>puid</c>, <c>lm</c> are case-exact.
/// </summary>
/// <remarks>
/// <para>HIDDEN CARDS. The client never draws another seat's cards from a frame: opponents are a COUNT — thirteen at the
/// deal, <c>rmC</c> on a resume (TLFS:812-823, 1209-1225). So each frame here has room for ONE hand at most: 250 is a
/// single hand, and a resume snapshot takes one hand for one named player and writes <c>cs</c> into that player's row
/// alone; no other row type has a field for cards. That keeps a second hand out of a frame by accident. It does NOT
/// decide whose hand it is, nor which socket gets the frame: this assembly references no project and cannot see the
/// rules. That guarantee belongs where the frame is made and sent — the game builds these from ONE seat's view of the
/// round, and the table sends a seat's frame to that seat's bound socket only (docs/THIET-KE-P6.md §5.4).</para>
/// <para>Cards go on the wire in the order given: the client shows a hand and a play as they arrive and never sorts
/// (TLFS:1196-1198, 1123-1167). The 252 frames carry cards of every seat: the round is over, they are public.</para>
/// <para>CHOP MONEY (owner, 2026-10-10: every chop is its own bill, owed at once and paid in the round's one settlement;
/// docs/soat/p6/tien-chat.md). The one field the client shows for it is <c>chopAmount</c> of <see cref="Played(long, IReadOnlyList{int}, long, long?)"/>
/// (<c>fP.mX</c> of a 251): what the chop moves the moment it is made — under Sunwin's rules the price of what was chopped,
/// in cards, times the stake — set on the frame of a chop and on no other. A 252 needs nothing more for it: <c>mX</c> of a row is that seat's NET of the whole round, chops included,
/// of either sign whoever went out. Never sent: <c>fP.rfu</c> and a top-level <c>rfu</c> (the client's refund is an empty
/// function, TLFS:1174-1176), <c>fP.lm</c> on Sunwin's wire (read and never used, TLFS:758; the generation-B client shows it on
/// <c>fP.puid</c>, and is sent both on a chop), and <c>sm</c> — top-level, it only replays
/// a chop effect that the result replaces at once (TLFS:779, 894-904); on a row, it would stand in for <c>mX</c>
/// (TLFS:897-898).</para>
/// </remarks>
public static class TienLenFrames
{
    // fP.pS of 251 (TLFS:751-770): 1 a play, 2 a pass; any other value hides the client's buttons and does nothing else.
    private const long PlayedCards = 1;
    private const long PassedTurn = 2;

    private const int MinimumPlayers = 2;
    private const int MaximumPlayers = 4;

    // The client's banner codes (TLFS:1009).
    private const int FirstInstantWinCode = 1;
    private const int LastInstantWinCode = 11;

    /// <summary>
    /// 250, the deal, to ONE seat (TLFS:738-745, 1178-1234): <c>cs</c> its thirteen cards, <c>tP.uid</c> who plays first,
    /// <c>lpi</c> everybody dealt in — the client gives each of them thirteen card backs. All three are required. Never
    /// sent for an instant win, which is one 252 (<see cref="InstantWin"/>), and never while the client still shows the
    /// last result: a 250 that finds it playing makes it drop its socket (TLFS:739).
    /// </summary>
    public static JsonArray Deal(TienLenDeal deal)
    {
        ArgumentNullException.ThrowIfNull(deal);
        if (deal.Hand.Count != TienLenWire.HandSize)
        {
            throw new ArgumentException($"A dealt hand is {TienLenWire.HandSize} cards, not {deal.Hand.Count}.", nameof(deal));
        }

        if (deal.DealtPlayerIds.Count is < MinimumPlayers or > MaximumPlayers || !deal.DealtPlayerIds.Contains(deal.FirstPlayerId))
        {
            throw new ArgumentException("Two to four players are dealt in, the one who plays first among them.", nameof(deal));
        }

        var dealt = new JsonArray();
        foreach (var playerId in deal.DealtPlayerIds)
        {
            dealt.Add(TableWire.Uid(playerId));
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(TienLenWire.Deal),
            ["cs"] = Cards(deal.Hand),
            ["tP"] = Player(deal.FirstPlayerId),
            ["lpi"] = dealt,
        });
    }

    /// <summary>
    /// 251 for a play that does not end the round (TLFS:746-764): <c>fP</c> who played and what, <c>tP</c> who acts next.
    /// Both are required objects. <c>fP.rfu</c> is never sent: the client then reads a top-level <c>rfu</c> that is not
    /// there (TLFS:758-763). The play that ends a round is told by 252 alone.
    /// </summary>
    /// <param name="chopAmount">
    /// <c>fP.mX</c>, on a chop and on nothing else: above 0, the client shows "+amount" on this seat and "−amount" on the
    /// seat that played before it, for 3 s, and moves no balance (TLFS:758, 1100-1114). Null leaves the key out. The
    /// amount is what the chop moves the moment it is made, in money (<c>TienLenRules.AmountOf(TienLenSettlement.TransferInUnits(…),
    /// stake)</c> of Games.TienLen: the price of what was chopped, under every rules that pay a chop to its chopper); null for
    /// every play that is not a chop.
    /// </param>
    public static JsonArray Played(long playerId, IReadOnlyList<int> cards, long nextPlayerId, long? chopAmount = null) =>
        Played(playerId, cards, nextPlayerId, chopAmount, choppedPlayerId: null, TableWireKind.Sunwin);

    /// <summary>
    /// <see cref="Played(long, IReadOnlyList{int}, long, long?)"/> on <paramref name="wire"/>. The generation-B client (Đếm Lá,
    /// TLDLController.ts at Go88; docs/cong/go88/HOP-DONG-BAN-CHOI.md §9.2) reads <c>tP.pS</c> as the state of the seat to act
    /// (TLDL:591): 3, "its turn". It does not work out the loss of the seat chopped either: it shows <c>fP.lm</c>, below 0, on the
    /// seat <c>fP.puid</c> names (TLDL:585-597, 627-634) — both come with <c>fP.mX</c>, and never without it.
    /// </summary>
    /// <param name="choppedPlayerId">With <paramref name="chopAmount"/>: the player of the seat chopped, who pays it.</param>
    public static JsonArray Played(long playerId, IReadOnlyList<int> cards, long nextPlayerId, long? chopAmount, long? choppedPlayerId, TableWireKind wire)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (cards.Count == 0)
        {
            throw new ArgumentException("A play has cards; a pass is its own frame.", nameof(cards));
        }

        var played = new JsonObject
        {
            ["uid"] = TableWire.Uid(playerId),
            ["pS"] = Int(PlayedCards),
            ["dCs"] = Cards(cards),
        };
        if (chopAmount is { } amount)
        {
            played["mX"] = Int(Positive(amount, nameof(chopAmount)));
            if (wire == TableWireKind.GenerationB)
            {
                var payer = choppedPlayerId ?? throw new ArgumentNullException(nameof(choppedPlayerId), "A chop told on the generation-B wire names who pays it.");
                played["puid"] = TableWire.Uid(payer == playerId ? throw new ArgumentException("A seat never chops itself.", nameof(choppedPlayerId)) : payer);
                played["lm"] = Int(-amount);
            }
        }

        return Extension(new JsonObject { ["cmd"] = Int(TienLenWire.Move), ["fP"] = played, ["tP"] = ToAct(nextPlayerId, wire) });
    }

    /// <summary>
    /// 251 for a pass (TLFS:765-769): <c>pS: 2</c> and NO <c>dCs</c> — never "a play of no cards". The client counts these
    /// frames to know when a trick is over (TLFS:1013-1019); there is no frame for a new trick. One for every pass, the
    /// passes the server makes for a seat whose time ran out included.
    /// </summary>
    public static JsonArray Passed(long playerId, long nextPlayerId) => Passed(playerId, nextPlayerId, TableWireKind.Sunwin);

    /// <summary><see cref="Passed(long, long)"/> on <paramref name="wire"/>: on the generation-B wire <c>tP.pS</c> is 3 (TLDL:591).</summary>
    public static JsonArray Passed(long playerId, long nextPlayerId, TableWireKind wire) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(TienLenWire.Move),
            ["fP"] = new JsonObject { ["uid"] = TableWire.Uid(playerId), ["pS"] = Int(PassedTurn) },
            ["tP"] = ToAct(nextPlayerId, wire),
        });

    /// <summary>
    /// 252 for a round that was played (TLFS:771-789, 885-1004): <c>fP</c> is the last play AND the first result row;
    /// <c>ps</c> has one row for every other seat dealt in — a seat without a row keeps its turn bar running (TLFS:894).
    /// A 252 without <c>fP</c> is read as an instant win and deals the cards again. Sent only once the settlement is
    /// committed: <c>m</c> and <c>mX</c> are what it wrote. <c>mX</c> is a seat's NET of the round and its sign alone picks
    /// the effect, whichever row it is on (TLFS:897-904): above 0 "+amount" as a win, otherwise "−amount" as a loss — 0
    /// shows "-0" — so the seat that went out may be at or below 0 and another seat above it.
    /// </summary>
    public static JsonArray Finished(TienLenFinisher finisher, IReadOnlyList<TienLenSeatResult> others)
    {
        ArgumentNullException.ThrowIfNull(finisher);
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(finisher.FinishingPlay);
        if (finisher.FinishingPlay.Count == 0 || others.Count is < MinimumPlayers - 1 or > MaximumPlayers - 1)
        {
            throw new ArgumentException("A played round ends on a play, with one to three other seats.", nameof(finisher));
        }

        var last = new JsonObject
        {
            ["uid"] = TableWire.Uid(finisher.PlayerId),
            ["dCs"] = Cards(finisher.FinishingPlay),
            ["m"] = Int(finisher.Balance),
            ["mX"] = Int(finisher.Net),
        };
        var rows = new JsonArray();
        var seen = new HashSet<long> { finisher.PlayerId };
        foreach (var other in others)
        {
            ArgumentNullException.ThrowIfNull(other.CardsLeft);
            if (!seen.Add(other.PlayerId) || other.CardsLeft.Count is 0 or > TienLenWire.HandSize)
            {
                throw new ArgumentException("Each other seat has one row and still holds one to thirteen cards.", nameof(others));
            }

            rows.Add(new JsonObject
            {
                ["uid"] = TableWire.Uid(other.PlayerId),
                ["m"] = Int(other.Balance),
                ["mX"] = Int(other.Net),
                ["cs"] = Cards(other.CardsLeft),
            });
        }

        return Extension(new JsonObject { ["cmd"] = Int(TienLenWire.Finish), ["fP"] = last, ["ps"] = rows });
    }

    /// <summary>
    /// 252 for an instant win (TLFS:782-789, 1178-1238): no <c>fP</c>, no 250 before it, and a row for EVERY seat dealt in,
    /// the winner too — each with its thirteen cards: the client plays the deal itself from its own row, then shows the
    /// result. The winner's row carries <c>whR</c>, which picks the banner (TLFS:1006-1011).
    /// </summary>
    public static JsonArray InstantWin(IReadOnlyList<TienLenInstantWinRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count is < MinimumPlayers or > MaximumPlayers || rows.Count(row => row.InstantWinCode is not null) != 1)
        {
            throw new ArgumentException("Two to four seats are dealt in, exactly one of them the instant winner.", nameof(rows));
        }

        var list = new JsonArray();
        var seen = new HashSet<long>();
        foreach (var row in rows)
        {
            ArgumentNullException.ThrowIfNull(row.Hand);
            if (!seen.Add(row.PlayerId) || row.Hand.Count != TienLenWire.HandSize)
            {
                throw new ArgumentException($"Each seat has one row with its {TienLenWire.HandSize} cards.", nameof(rows));
            }

            var item = new JsonObject
            {
                ["uid"] = TableWire.Uid(row.PlayerId),
                ["m"] = Int(row.Balance),
                ["mX"] = Int(row.Net),
                ["cs"] = Cards(row.Hand),
            };
            if (row.InstantWinCode is { } code)
            {
                item["whR"] = Int(code is >= FirstInstantWinCode and <= LastInstantWinCode
                    ? code
                    : throw new ArgumentOutOfRangeException(nameof(rows), code, "whR is 1 to 11."));
            }

            list.Add(item);
        }

        return Extension(new JsonObject { ["cmd"] = Int(TienLenWire.Finish), ["ps"] = list });
    }

    /// <summary>
    /// 202 with <c>re: 1</c> (<c>true</c> and <c>gS</c> 4 on the generation-B wire, <see cref="TableFrames.ResumeMark"/>), for ONE dealt
    /// seat that comes back to a running round (TLFS:701-712, 805-883): the table's
    /// snapshot, plus <c>rmT</c> (what is left of the running turn), <c>ldc</c> (the play on the table; <c>[]</c> when the
    /// seat to act leads), on every row <c>pS</c> and <c>rmC</c>, and <c>cs</c> — the receiver's hand — on the receiver's
    /// row and on no other. <c>ldc</c> is required (TypeError without it). Never sent while a result is on screen: the
    /// client would wait in "playing" for a 252 that does not come.
    /// </summary>
    public static JsonArray ResumeSnapshot(TableSnapshot table, TienLenResume resume)
    {
        ArgumentNullException.ThrowIfNull(resume);
        ArgumentNullException.ThrowIfNull(resume.Hand);
        return RoundSnapshot(table, resume.PlayerId, resume.Hand, resume.OnTable, resume.TurnMillisecondsLeft, resume.Seats, watcher: false);
    }

    /// <summary>
    /// 202 with <c>re: 1</c> for a seat that only WATCHES the running round (the owner, 2026-11-02; docs/HOP-DONG-TIEN-LEN.md
    /// §4.3): the resume snapshot's every field — every seat's <c>pS</c> and <c>rmC</c> (its card backs), <c>ldc</c>, <c>rmT</c> —,
    /// and on the watcher's own row <c>pS: 0</c>, <c>rmC: 0</c> and an EMPTY <c>cs</c> (TLFS:702-711 reads it as an array;
    /// <c>reconnectLastGame</c> draws no card of its own then). No hand of anybody: there is no field for one. The client
    /// keeps a page with no card of its own "viewing" (client patch #20, TLFS:811): it leaves at once and counts a trick's
    /// passes without itself.
    /// </summary>
    public static JsonArray WatchSnapshot(TableSnapshot table, TienLenWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        var own = watch.Seats.Where(seat => seat.PlayerId == watch.WatcherId).ToList();
        if (own is not [{ Status: TienLenSeatStatus.NotDealt, CardsLeft: 0 }])
        {
            throw new ArgumentException("The watcher has one row, and it is not dealt in.", nameof(watch));
        }

        return RoundSnapshot(table, watch.WatcherId, [], watch.OnTable, watch.TurnMillisecondsLeft, watch.Seats, watcher: true);
    }

    private static JsonArray RoundSnapshot(
        TableSnapshot table, long receiverId, IReadOnlyList<int> hand, IReadOnlyList<int> onTable, long turnMillisecondsLeft, IReadOnlyList<TienLenSeatProgress> seats, bool watcher)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(onTable);
        ArgumentNullException.ThrowIfNull(seats);
        if (table.Phase != TablePhase.Playing)
        {
            throw new ArgumentException("A seat resumes a round that is running: gS 3.", nameof(table));
        }

        if (turnMillisecondsLeft < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(turnMillisecondsLeft), turnMillisecondsLeft, "rmT is what is left of a turn: never below 0.");
        }

        var progress = new Dictionary<long, TienLenSeatProgress>();
        foreach (var seat in seats)
        {
            if (!Enum.IsDefined(seat.Status) || seat.CardsLeft is < 0 or > TienLenWire.HandSize || !progress.TryAdd(seat.PlayerId, seat))
            {
                throw new ArgumentException("pS is 0 to 3, rmC 0 to 13, and a seat is given once.", nameof(seats));
            }
        }

        // A watcher is shown a round that is on: somebody of it holds cards, and somebody acts.
        if (watcher && (!seats.Any(seat => seat.CardsLeft > 0) || seats.Count(seat => seat.Status == TienLenSeatStatus.ToAct) != 1))
        {
            throw new ArgumentException("A watcher is shown a round somebody holds cards in, with one seat to act.", nameof(seats));
        }

        var frame = TableFrames.Snapshot(table);
        var payload = (JsonObject)frame[1]!;
        var rows = (JsonArray)payload["ps"]!;
        var ownRows = 0;
        for (var i = 0; i < table.Players.Count; i++)
        {
            var playerId = table.Players[i].PlayerId;
            if (progress.Count != table.Players.Count || !progress.TryGetValue(playerId, out var seat))
            {
                throw new ArgumentException("Every seat of the table has its status and its count.", nameof(seats));
            }

            var row = (JsonObject)rows[i]!;
            row["pS"] = Int((long)seat.Status);
            row["rmC"] = Int(seat.CardsLeft);
            if (playerId == receiverId)
            {
                // The one place a hand can go: the row of the player the snapshot is for — an empty one for a watcher.
                row["cs"] = Cards(hand);
                ownRows++;
            }
        }

        if (ownRows != 1)
        {
            throw new ArgumentException("The player a snapshot is for sits at the table.", nameof(receiverId));
        }

        // A turn is longer on the server than the bar the client draws (a margin after the bar; the dealing animation on
        // top of the first turn): what is left of it may be above 20,000, and the frame says the bar - 20,000 at the most.
        payload["rmT"] = Int(Math.Min(turnMillisecondsLeft, TienLenWire.TurnBarMilliseconds));
        payload["re"] = TableFrames.ResumeMark(table);
        payload["ldc"] = Cards(onTable);
        return frame;
    }

    private static JsonObject Player(long playerId) => new() { ["uid"] = TableWire.Uid(playerId) };

    // tP of a 251: who acts next. The generation-B client sets that seat's state from tP.pS (TLDL:591; ETLDLPlayerState.DANG_CO_LUOT
    // is 3, TLDL:29-34); Sunwin's reads no pS there and is sent none.
    private static JsonObject ToAct(long playerId, TableWireKind wire)
    {
        var next = Player(playerId);
        if (wire == TableWireKind.GenerationB)
        {
            next["pS"] = Int((long)TienLenSeatStatus.ToAct);
        }

        return next;
    }

    private static JsonArray Cards(IReadOnlyList<int> codes)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var cards = new JsonArray();
        var seen = 0UL;
        foreach (var code in codes)
        {
            if (code is < 0 or >= TienLenWire.DeckSize || (seen & (1UL << code)) != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(codes), code, "A card is a code from 0 to 51, once.");
            }

            seen |= 1UL << code;
            cards.Add(Int(code));
        }

        return cards;
    }

    private static long Positive(long amount, string name) =>
        amount > 0 ? amount : throw new ArgumentOutOfRangeException(name, amount, "A chop amount is above 0: the client shows nothing for less.");

    private static JsonArray Extension(JsonObject payload) => [Int(TableWire.ExtensionResponse), payload];

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}

/// <summary>What a 250 carries (TLFS:740-745): ONE hand — the receiver's — and who was dealt in.</summary>
/// <param name="Hand"><c>cs</c>: thirteen codes, in the order to show them.</param>
/// <param name="FirstPlayerId"><c>tP.uid</c>: who plays first.</param>
/// <param name="DealtPlayerIds"><c>lpi</c>: every player dealt in, the receiver too.</param>
public sealed record TienLenDeal(IReadOnlyList<int> Hand, long FirstPlayerId, IReadOnlyList<long> DealtPlayerIds);

/// <summary><c>fP</c> of a 252: the seat that played its last cards, and its result (TLFS:773-781, 889-904).</summary>
/// <param name="FinishingPlay"><c>dCs</c>: the last play.</param>
/// <param name="Balance"><c>m</c>: the number under the name from now on.</param>
/// <param name="Net"><c>mX</c>: the seat's net of the whole round, of either sign.</param>
public sealed record TienLenFinisher(long PlayerId, IReadOnlyList<int> FinishingPlay, long Balance, long Net);

/// <summary>A row of <c>ps</c> in a 252 for a played round: a seat that still held cards (TLFS:889-992).</summary>
/// <param name="Net"><c>mX</c>: the seat's net of the whole round, of either sign.</param>
/// <param name="CardsLeft"><c>cs</c>: turned face up beside the seat.</param>
public sealed record TienLenSeatResult(long PlayerId, long Balance, long Net, IReadOnlyList<int> CardsLeft);

/// <summary>A row of <c>ps</c> in a 252 for an instant win (TLFS:783-789).</summary>
/// <param name="Hand"><c>cs</c>: all thirteen cards.</param>
/// <param name="InstantWinCode"><c>whR</c>, on the winner's row only: 1 to 11 (TLFS:1009).</param>
public sealed record TienLenInstantWinRow(long PlayerId, long Balance, long Net, IReadOnlyList<int> Hand, int? InstantWinCode);

/// <summary>What a resume snapshot adds to the table's, for ONE player (TLFS:701-712, 805-883).</summary>
/// <param name="PlayerId">The player the snapshot is for: the only row that gets <c>cs</c>.</param>
/// <param name="Hand"><c>cs</c>: that player's cards now.</param>
/// <param name="OnTable"><c>ldc</c>: the play to beat; empty when the seat to act leads.</param>
/// <param name="TurnMillisecondsLeft">What is left of the running turn on the SERVER's clock; <c>rmT</c> is that, and 20,000 at the most.</param>
/// <param name="Seats">One for every row of the table's snapshot.</param>
public sealed record TienLenResume(
    long PlayerId,
    IReadOnlyList<int> Hand,
    IReadOnlyList<int> OnTable,
    long TurnMillisecondsLeft,
    IReadOnlyList<TienLenSeatProgress> Seats);

/// <summary>What a seat that only watches a running round is told of it (<see cref="TienLenFrames.WatchSnapshot"/>): the play on the table, what is left of the turn, every seat's status and count — no hand.</summary>
public sealed record TienLenWatch(long WatcherId, IReadOnlyList<int> OnTable, long TurnMillisecondsLeft, IReadOnlyList<TienLenSeatProgress> Seats);

/// <summary>A seat during a round, as anybody may know it: <c>pS</c> and <c>rmC</c>, a status and a COUNT — never cards.</summary>
public readonly record struct TienLenSeatProgress(long PlayerId, TienLenSeatStatus Status, int CardsLeft);
