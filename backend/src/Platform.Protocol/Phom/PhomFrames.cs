using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.Phom;

/// <summary>
/// Phỏm's frames, each spelled exactly as the client reads it. Contract: docs/HOP-DONG-PHOM.md. Client source:
/// PFS = Client/assets/phom/_restored_scripts/r000/AlonePhomFullScreenGameView.ts, PMM = …/AlonePhomMessageManager.ts.
/// Every name is written out — no naming policy: <c>tP</c>, <c>fP</c>, <c>dCs</c>, <c>sCs</c>, <c>rmC</c>, <c>sAMC</c> are
/// case-exact.
/// </summary>
/// <remarks>
/// <para>HIDDEN CARDS. The client draws another seat's cards as backs (a count, <c>rmC</c>) and only the cards the table
/// has seen face up: discards, eaten cards, melds, sends. A frame here has room for ONE hand at most — the deal, the drawn
/// card and the resume snapshot each take one player's cards and put them where only that player's frame carries them —
/// and the suggestions (<c>ssc</c>, <c>sMs</c>, <c>sAMC</c>, <c>sAC</c>), which are read off a hand, go only into the frame
/// of the seat they are for. Whose hand it is and which socket gets the frame are decided where the frame is made and
/// sent, from ONE seat's view of the round (docs/THIET-KE-P6.md §5.4).</para>
/// <para>NEVER SENT: 204 (the owner's client would start the round by itself, PMM:192-197); <c>cmc</c> (no card is moved
/// when one is eaten — the owner's rule); <c>fT</c> 13 ("Xào Khan", kept and never sent in the first release); 855 ending
/// on an eat, a draw or a send (<c>fP.pS</c> 2, 3, 7 — this server ends a round on a declaration or the last discard);
/// <c>fP.lm</c> of 853 (read and never used, PFS:1653).</para>
/// <para>An empty suggestion is left out, not sent as <c>[]</c>: the client takes an empty list for a list (PMM:145 calls
/// <c>goiYHaPhom</c> on it, which deselects the cards the player picked).</para>
/// <para>THE GENERATION-B WIRE (Hitclub, Go88; docs/cong/go88/HOP-DONG-PHOM.md §4-§10), chosen once per host
/// (<see cref="TableWireKind"/>): the overloads that take a wire, and the snapshots by <see cref="TableSnapshot.Wire"/>. Its page draws
/// a discard only under <c>fP.pS</c> 4 (851); sets the eater's number to <c>fP.m</c> and flies <c>fP.lm</c> at the victim (853); reads
/// <c>tft</c> beside <c>rmT</c>, <c>sAMC</c> outside the rows and no <c>pS</c> 7, and takes a row without <c>pi:false</c> for a dealt one
/// (202); lays every <c>ps[].mes</c> of an 855 a second time. Every other byte is Sunwin's, and every overload without a wire is
/// Sunwin's.</para>
/// </remarks>
public static class PhomFrames
{
    private const int MinimumPlayers = 2;
    private const int MaximumPlayers = 4;
    private const int MinimumMeld = 3;
    private const int DiscardsOfASeat = 4;
    private const int EatenOfASeat = 3;
    private const int MostCardsHeld = PhomWire.HandSize + 1;

    // fP.pS of 855 (PMM:149-179): the forms this server sends.
    private const long EndedOnDeclaration = (long)PhomSeatStatus.Declared;
    private const long EndedOnDiscard = (long)PhomSeatStatus.Waiting;

    // 855.ps[].fT (PFS:2200): 0 shows no word, 2 to 12 a word; 13 is never sent.
    private static readonly HashSet<int> Places = [0, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12];

    // fP.pS of a generation-B 851: its page draws the discard only in the branch of 4, DISCARD (gen-B contract §6).
    private const long Discarded = (long)PhomSeatStatus.Waiting;

    // The client is JavaScript: a number on the wire is 2^53 - 1 at the most (CLAUDE.md §3.2, 13).
    private const long MostOnTheWire = 9_007_199_254_740_991;

    /// <summary>A plain snapshot (202) of a Phỏm table on the generation-B wire, as the table sends it while no round is told to the page.</summary>
    public static JsonArray Snapshot(TableSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var frame = TableFrames.Snapshot(table);
        if (table.Wire == TableWireKind.GenerationB)
        {
            // Its page draws every row without pi:false as dealt, and reads dCs off it: a row of the plain snapshot has none
            // (PC:216, :267 -> CS:127). Only the round's own snapshot says pi:true (gen-B contract §4).
            foreach (var row in ((JsonObject)frame[1]!)["ps"]!.AsArray())
            {
                row!["pi"] = false;
            }
        }

        return frame;
    }

    /// <summary>
    /// 850, the deal, to ONE seat (PMM:128-130; PFS:729-966): <c>cs</c> its nine cards — ten for the seat that plays first —
    /// in the order to show them (the client takes it as its "arrange" order, PFS:909-910); <c>tP.uid</c> who plays first;
    /// <c>lpi</c> everybody dealt in; <c>cfl</c> whether this seat may declare a win at once (PFS:937). No <c>ps</c>: the
    /// number under a name does not move at the deal (the hold is the seat's own money at the table, as Tiến Lên's). A 850
    /// that finds the client playing makes it reconnect (PMM:129).
    /// </summary>
    public static JsonArray Deal(PhomDeal deal)
    {
        ArgumentNullException.ThrowIfNull(deal);
        ArgumentNullException.ThrowIfNull(deal.DealtPlayerIds);
        if (deal.DealtPlayerIds.Count is < MinimumPlayers or > MaximumPlayers || !deal.DealtPlayerIds.Contains(deal.FirstPlayerId)
            || deal.DealtPlayerIds.Distinct().Count() != deal.DealtPlayerIds.Count)
        {
            throw new ArgumentException("Two to four players are dealt in, each once, the one who plays first among them.", nameof(deal));
        }

        var dealt = new JsonArray();
        foreach (var playerId in deal.DealtPlayerIds)
        {
            dealt.Add(TableWire.Uid(playerId));
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(PhomWire.Deal),
            ["cs"] = Cards(deal.Hand, PhomWire.HandSize, MostCardsHeld),
            ["tP"] = Player(deal.FirstPlayerId),
            ["lpi"] = dealt,
            ["cfl"] = deal.MayDeclare,
        });
    }

    /// <summary>
    /// 851, a card thrown and the seat that acts now (PMM:131-136; PFS:1354-1486): <c>fP.dCs</c> is ONE number — a list
    /// would be read as 0, A♠ (PMM:134). <c>ssc</c> shows or hides the eat button on ANY page that gets it, whose turn it
    /// is or not (PMM:135): <paramref name="mayEat"/> goes only into the frame of the seat that acts now; null leaves the
    /// key out of everybody else's.
    /// </summary>
    public static JsonArray Turn(long playerId, int card, long nextPlayerId, bool? mayEat = null) =>
        Turn(playerId, card, nextPlayerId, mayEat, TableWireKind.Sunwin);

    /// <summary>
    /// 851 as the table's wire spells it: Sunwin's above; on the generation-B wire <c>fP</c> also says <c>pS</c> 4 — its page
    /// draws the card thrown, stops every bar and starts the next seat's only in that branch (PC:1068-1106; gen-B contract §6).
    /// </summary>
    public static JsonArray Turn(long playerId, int card, long nextPlayerId, bool? mayEat, TableWireKind wire)
    {
        var thrown = new JsonObject { ["uid"] = TableWire.Uid(playerId), ["dCs"] = Int(Card(card)) };
        if (IsGenerationB(wire))
        {
            thrown["pS"] = Int(Discarded);
        }

        var turn = new JsonObject
        {
            ["cmd"] = Int(PhomWire.Turn),
            ["fP"] = thrown,
            ["tP"] = Player(nextPlayerId),
        };
        if (mayEat is { } eat)
        {
            turn["ssc"] = eat;
        }

        return Extension(turn);
    }

    /// <summary>
    /// 852 to every page but the drawer's (PMM:137-141; PFS:1498-1578): who drew, never what — a card back lands at its
    /// seat. <c>mom</c>: the seat is in its laying turn and has no meld even with this card; the client shows "Móm"
    /// (PFS:1510).
    /// </summary>
    public static JsonArray Drawn(long playerId, bool noMeld) =>
        Extension(new JsonObject { ["cmd"] = Int(PhomWire.Draw), ["uid"] = TableWire.Uid(playerId), ["mom"] = noMeld });

    /// <summary>852 to the drawer alone: the card (<c>cs</c>, one number) and the drawer's suggestions (PMM:138-141).</summary>
    public static JsonArray DrawnToDrawer(long playerId, int card, bool noMeld, PhomHints hints)
    {
        ArgumentNullException.ThrowIfNull(hints);
        var drawn = new JsonObject
        {
            ["cmd"] = Int(PhomWire.Draw),
            ["uid"] = TableWire.Uid(playerId),
            ["cs"] = Int(Card(card)),
            ["mom"] = noMeld,
        };
        Suggest(drawn, hints);
        return Extension(drawn);
    }

    /// <summary>
    /// 853, a card eaten (PMM:142-146; PFS:1642-1766): <c>fP.uid</c> the eater, <c>fP.puid</c> the seat whose discard it
    /// was, <c>fP.mX</c> its price — shown as "−mX" on the victim and "+mX" on the eater, no balance moved (PFS:1655) —,
    /// <c>cs</c> the card, <c>ic</c> the final card ("Ăn Chốt"). <paramref name="hints"/> only in the eater's own frame.
    /// </summary>
    public static JsonArray Eaten(PhomEat eat, PhomHints? hints = null) => Eaten(eat, hints, TableWireKind.Sunwin, eaterBalance: null);

    /// <summary>
    /// 853 as the table's wire spells it: Sunwin's above, which has no balance (<paramref name="eaterBalance"/> null); on the
    /// generation-B wire <c>fP</c> also says <c>m</c>, the number its page sets under the eater's name (PC:923) — the eater's
    /// balance as the table shows it, which an eat does not move: the money of the eats is paid at the round's end
    /// (<paramref name="eaterBalance"/>) —, and <c>lm</c>, what flies at the victim: <c>−mX</c> (PC:981-982; gen-B contract §8).
    /// </summary>
    public static JsonArray Eaten(PhomEat eat, PhomHints? hints, TableWireKind wire, long? eaterBalance)
    {
        ArgumentNullException.ThrowIfNull(eat);
        if (eat.EaterId == eat.VictimId)
        {
            throw new ArgumentException("A seat eats the card the seat before it threw, never its own.", nameof(eat));
        }

        var paid = new JsonObject
        {
            ["uid"] = TableWire.Uid(eat.EaterId),
            ["puid"] = TableWire.Uid(eat.VictimId),
            ["mX"] = Int(eat.Amount > 0 ? eat.Amount : throw new ArgumentOutOfRangeException(nameof(eat), eat.Amount, "An eat costs its victim something: mX is above 0.")),
        };
        if (IsGenerationB(wire))
        {
            // Without m its page writes NaN under the eater's name to the round's end (gen-B contract §8): never sent without it.
            paid["m"] = Int(eaterBalance is >= 0 and <= MostOnTheWire ? eaterBalance.Value
                : throw new ArgumentOutOfRangeException(nameof(eaterBalance), eaterBalance, "The eater's balance as the table shows it: a whole number from 0."));
            paid["lm"] = Int(-eat.Amount);
        }
        else if (eaterBalance is not null)
        {
            throw new ArgumentException("Sunwin's 853 has no balance.", nameof(eaterBalance));
        }

        var eaten = new JsonObject
        {
            ["cmd"] = Int(PhomWire.Eat),
            ["fP"] = paid,
            ["cs"] = Int(Card(eat.Card)),
            ["ic"] = eat.IsFinal,
        };
        if (hints is not null)
        {
            Suggest(eaten, hints);
        }

        return Extension(eaten);
    }

    /// <summary>
    /// 854, melds laid (PMM:147; PFS:1768-1826): <c>mes</c> each with its number (<c>meid</c>, the one sends name) and its
    /// cards. <paramref name="sendable"/> (<c>sAMC</c>) only in the frame of the seat that laid.
    /// </summary>
    public static JsonArray Laid(long playerId, IReadOnlyList<PhomMeld> melds, IReadOnlyList<int>? sendable = null)
    {
        var laid = new JsonObject { ["cmd"] = Int(PhomWire.Lay), ["uid"] = TableWire.Uid(playerId), ["mes"] = Melds(melds, numbered: true) };
        if (sendable is { Count: > 0 })
        {
            laid["sAMC"] = Cards(sendable, 1, MostCardsHeld);
        }

        return Extension(laid);
    }

    /// <summary>856, cards sent (PMM:147; PFS:1828-1986): <c>aMs</c>, one row a card, <c>cs</c> ONE number and <c>meid</c> its meld.</summary>
    public static JsonArray Sent(long playerId, IReadOnlyList<PhomSent> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (cards.Count == 0)
        {
            throw new ArgumentException("A send has a card.", nameof(cards));
        }

        var rows = new JsonArray();
        var seen = 0UL;
        foreach (var (meldId, card) in cards)
        {
            if (meldId < 1 || (seen & (1UL << Card(card))) != 0)
            {
                throw new ArgumentException("Each card is sent once, onto a meld numbered from 1.", nameof(cards));
            }

            seen |= 1UL << card;
            rows.Add(new JsonObject { ["meid"] = Int(meldId), ["cs"] = Int(card) });
        }

        return Extension(new JsonObject { ["cmd"] = Int(PhomWire.Send), ["uid"] = TableWire.Uid(playerId), ["aMs"] = rows });
    }

    /// <summary>
    /// 855 for a declared win (PMM:156-167): <c>fP.pS</c> 6 and <c>lCs</c> the winner's melds — none for a dry win — which
    /// the client lays out before the result. Sent only once the settlement is committed: <c>m</c> and <c>mX</c> are what
    /// it wrote.
    /// </summary>
    public static JsonArray Declared(long playerId, IReadOnlyList<PhomMeld> melds, IReadOnlyList<PhomResultRow> rows) =>
        Declared(playerId, melds, rows, TableWireKind.Sunwin);

    /// <summary>
    /// 855 for a win as the table's wire spells it: Sunwin's above; on the generation-B wire no row says <c>mes</c> (see
    /// <see cref="LastDiscard(long, int, IReadOnlyList{PhomResultRow}, TableWireKind)"/>). A win by a lay or a send down to one
    /// card comes here with no meld: <c>fP</c> is <c>{uid, pS:6, lCs:[]}</c>, its melds and sends on the table already (gen-B
    /// contract §10).
    /// </summary>
    public static JsonArray Declared(long playerId, IReadOnlyList<PhomMeld> melds, IReadOnlyList<PhomResultRow> rows, TableWireKind wire) =>
        Finished(new JsonObject { ["uid"] = TableWire.Uid(playerId), ["pS"] = Int(EndedOnDeclaration), ["lCs"] = Melds(melds, numbered: false, allowNone: true) }, playerId, rows, wire);

    /// <summary>
    /// 855 for a round played out (PMM:176-179): <c>fP.pS</c> 4 and <c>fP.cs</c> the last card thrown — <c>cs</c>, not
    /// <c>dCs</c> — which the client throws before the result.
    /// </summary>
    public static JsonArray LastDiscard(long playerId, int card, IReadOnlyList<PhomResultRow> rows) =>
        LastDiscard(playerId, card, rows, TableWireKind.Sunwin);

    /// <summary>
    /// 855 for a round played out as the table's wire spells it: Sunwin's above; on the generation-B wire no row says
    /// <c>mes</c>. Its page lays the melds of every row again at the round's end — a meld laid during the round would show
    /// twice (PC:1025, :1231-1238; gen-B contract §10).
    /// </summary>
    public static JsonArray LastDiscard(long playerId, int card, IReadOnlyList<PhomResultRow> rows, TableWireKind wire) =>
        Finished(new JsonObject { ["uid"] = TableWire.Uid(playerId), ["pS"] = Int(EndedOnDiscard), ["cs"] = Int(Card(card)) }, playerId, rows, wire);

    /// <summary>
    /// 202 with <c>re: 1</c>, for ONE dealt seat that comes back to a running round (PMM:75-99; PFS:981-1352): the table's
    /// snapshot plus <c>re</c>, <c>rmT</c> (what is left of the turn, 20,000 at the most), <c>cP</c> the seat to act,
    /// <c>ns</c> the cards left to draw, <c>mes</c> every meld on the table; on every row <c>pi</c> — a dealt seat without it
    /// is not drawn (PMM:84, 95) — and <c>pS</c>; on every dealt row <c>rmC</c>, <c>dCs</c> (the discards still on the table,
    /// oldest first) and <c>sCs</c> (the cards eaten and not laid); on the receiver's row and no other <c>cs</c>, its hand,
    /// and — when it is its turn — its suggestions. Never sent while a result is on screen.
    /// </summary>
    public static JsonArray ResumeSnapshot(TableSnapshot table, PhomResume resume)
    {
        ArgumentNullException.ThrowIfNull(resume);
        return RoundSnapshot(table, resume, watcher: false);
    }

    /// <summary>
    /// 202 for a seat that only WATCHES the running round (the owner, 2026-11-02; docs/HOP-DONG-PHOM.md §4): the resume
    /// snapshot's every field but <c>re</c> — <c>rmT</c>, <c>cP</c>, <c>ns</c>, <c>mes</c>; on every dealt row <c>pi</c>,
    /// <c>pS</c>, <c>rmC</c> (its backs), <c>dCs</c>, <c>sCs</c> — and NO <c>cs</c> on any row. Without <c>re</c> the page stays
    /// "viewing" and draws the round all the same (PMM:95-99): a dealt row with <c>pi</c> is drawn, its backs from <c>rmC</c>;
    /// it leaves at once. Client patch #20 (PMM:98) lifts the masks of a "Giấu Mặt" table for such a page, as the deal does
    /// for a seat of it: the faces of the discards, the melds and the eaten cards show.
    /// </summary>
    public static JsonArray WatchSnapshot(TableSnapshot table, PhomWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        var own = watch.Seats.Where(seat => seat.PlayerId == watch.WatcherId).ToList();
        if (own is not [{ Status: PhomSeatStatus.NotDealt, CardsLeft: 0 }])
        {
            throw new ArgumentException("The watcher has one row, and it is not dealt in.", nameof(watch));
        }

        return RoundSnapshot(table, new PhomResume(watch.WatcherId, [], watch.TurnPlayerId, watch.TurnMillisecondsLeft, watch.StockLeft, watch.Table, watch.Seats, Turn: null), watcher: true);
    }

    private static JsonArray RoundSnapshot(TableSnapshot table, PhomResume resume, bool watcher)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(resume.Seats);
        if (table.Phase != TablePhase.Playing)
        {
            throw new ArgumentException("A seat resumes a round that is running: gS 3.", nameof(table));
        }

        if (resume.TurnMillisecondsLeft < 0 || resume.StockLeft < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(resume), "rmT and ns are never below 0.");
        }

        var progress = new Dictionary<long, PhomSeatProgress>();
        foreach (var seat in resume.Seats)
        {
            if (!Enum.IsDefined(seat.Status) || seat.Status == PhomSeatStatus.Declared || seat.CardsLeft is < 0 or > MostCardsHeld
                || !progress.TryAdd(seat.PlayerId, seat))
            {
                throw new ArgumentException("pS is a seat's status during a round, rmC 0 to 10, and a seat is given once.", nameof(resume));
            }
        }

        if (!progress.TryGetValue(resume.PlayerId, out var own) || (own.Status == PhomSeatStatus.NotDealt) != watcher
            || !progress.TryGetValue(resume.TurnPlayerId, out var turn) || turn.Status == PhomSeatStatus.NotDealt)
        {
            throw new ArgumentException("The player a snapshot is for is dealt in (a watcher is not), and the seat to act is.", nameof(resume));
        }

        var generationB = table.Wire == TableWireKind.GenerationB;
        var frame = TableFrames.Snapshot(table);
        var payload = (JsonObject)frame[1]!;
        var rows = (JsonArray)payload["ps"]!;
        for (var i = 0; i < table.Players.Count; i++)
        {
            var playerId = table.Players[i].PlayerId;
            if (progress.Count != table.Players.Count || !progress.TryGetValue(playerId, out var seat))
            {
                throw new ArgumentException("Every seat of the table has its progress.", nameof(resume));
            }

            var row = (JsonObject)rows[i]!;
            var dealt = seat.Status != PhomSeatStatus.NotDealt;
            row["pi"] = dealt;

            // The generation-B page has no branch for 7 (PC:226-244): a seat that sent and has still to throw reads 5, "laid",
            // whose branch is the throw button (gen-B contract §4).
            row["pS"] = Int((long)(generationB && seat.Status == PhomSeatStatus.Sent ? PhomSeatStatus.Laid : seat.Status));
            if (!dealt)
            {
                continue;
            }

            row["rmC"] = Int(seat.CardsLeft);
            row["dCs"] = Cards(seat.Discards, 0, DiscardsOfASeat);
            row["sCs"] = Cards(seat.Eaten, 0, EatenOfASeat);
            if (playerId == resume.PlayerId && !watcher)
            {
                // The one place a hand can go: the row of the player the snapshot is for. No card at all is a hand too: the seat laid
                // and threw its last while others still play; the page clears what it draws to the list it is given (PFS:1005-1012).
                ArgumentNullException.ThrowIfNull(resume.Hand);
                row["cs"] = Cards(resume.Hand, 0, MostCardsHeld);
                if (resume.Turn is { } hints)
                {
                    TurnHints(row, hints, resume);

                    // The generation-B page reads the send button off the frame, not the row (PC:275): only this seat's own
                    // snapshot carries it, as the row did.
                    if (generationB && row.Remove("sAMC", out var sendable))
                    {
                        payload["sAMC"] = sendable;
                    }
                }
            }
        }

        payload["rmT"] = Int(Math.Min(resume.TurnMillisecondsLeft, PhomWire.TurnBarMilliseconds));
        if (!watcher)
        {
            payload["re"] = TableFrames.ResumeMark(table);
        }

        payload["cP"] = TableWire.Uid(resume.TurnPlayerId);
        if (generationB)
        {
            // The generation-B page draws the bar as 1 − rmT / tft (PC:275-279): without tft that is NaN. A turn's bar is 20 s.
            payload["tft"] = Int(PhomWire.TurnBarMilliseconds);
        }

        payload["ns"] = Int(resume.StockLeft);
        payload["mes"] = TableMelds(resume.Table, progress);
        return frame;
    }

    // ssc and puid say the eat button; sMs, sAMC, sAC the rest (PFS:1137-1214). Only for the seat to act.
    private static void TurnHints(JsonObject row, PhomTurnHints hints, PhomResume resume)
    {
        if (resume.TurnPlayerId != resume.PlayerId)
        {
            throw new ArgumentException("Suggestions are for the seat to act.", nameof(resume));
        }

        if (hints.EatFromPlayerId is { } victim)
        {
            row["ssc"] = true;
            row["puid"] = TableWire.Uid(victim);
        }

        ArgumentNullException.ThrowIfNull(hints.Hints);
        Suggest(row, hints.Hints);
    }

    private static JsonArray Finished(JsonObject last, long playerId, IReadOnlyList<PhomResultRow> rows, TableWireKind wire)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count is < MinimumPlayers or > MaximumPlayers || rows.Select(row => row.PlayerId).Distinct().Count() != rows.Count
            || !rows.Any(row => row.PlayerId == playerId))
        {
            throw new ArgumentException("Two to four seats are dealt in, each with one row, the last mover among them.", nameof(rows));
        }

        var list = new JsonArray();
        foreach (var row in rows)
        {
            ArgumentNullException.ThrowIfNull(row.CardsLeft);
            ArgumentNullException.ThrowIfNull(row.Melds);
            if (!Places.Contains(row.Place) || row.Points < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(rows), row.Place, "fT is 0 or 2 to 12 — 13 is never sent — and points are never below 0.");
            }

            var item = new JsonObject
            {
                ["uid"] = TableWire.Uid(row.PlayerId),
                ["mX"] = Int(row.Net),
                ["fT"] = Int(row.Place),
                ["m"] = Int(row.Balance),
                ["pt"] = Int(row.Points),
                ["cs"] = Cards(row.CardsLeft, 0, MostCardsHeld),
            };
            if (row.Melds.Count > 0 && !IsGenerationB(wire))
            {
                item["mes"] = Melds(row.Melds, numbered: true);
            }

            list.Add(item);
        }

        return Extension(new JsonObject { ["cmd"] = Int(PhomWire.Finish), ["fP"] = last, ["ps"] = list });
    }

    private static void Suggest(JsonObject frame, PhomHints hints)
    {
        if (hints.ToLay is { Count: > 0 } toLay)
        {
            frame["sMs"] = Cards(toLay, 1, MostCardsHeld);
        }

        if (hints.Sendable is { Count: > 0 } sendable)
        {
            frame["sAMC"] = Cards(sendable, 1, MostCardsHeld);
        }

        if (hints.Arranged is { Count: > 0 } arranged)
        {
            frame["sAC"] = Cards(arranged, 1, MostCardsHeld);
        }
    }

    private static JsonArray Melds(IReadOnlyList<PhomMeld> melds, bool numbered, bool allowNone = false)
    {
        ArgumentNullException.ThrowIfNull(melds);
        if (melds.Count == 0 && !allowNone)
        {
            throw new ArgumentException("A lay has a meld.", nameof(melds));
        }

        var list = new JsonArray();
        var ids = new HashSet<int>();
        foreach (var meld in melds)
        {
            ArgumentNullException.ThrowIfNull(meld);
            var item = new JsonObject();
            if (numbered)
            {
                item["meid"] = Int(meld.Id >= 1 && ids.Add(meld.Id) ? meld.Id : throw new ArgumentException("A meld's number is 1 or more, and given once.", nameof(melds)));
            }

            item["cs"] = Cards(meld.Cards, MinimumMeld, PhomWire.DeckSize);
            list.Add(item);
        }

        return list;
    }

    private static JsonArray TableMelds(IReadOnlyList<PhomTableMeld> melds, Dictionary<long, PhomSeatProgress> seats)
    {
        ArgumentNullException.ThrowIfNull(melds);
        var list = new JsonArray();
        var ids = new HashSet<int>();
        foreach (var meld in melds)
        {
            ArgumentNullException.ThrowIfNull(meld);
            if (meld.Id < 1 || !ids.Add(meld.Id) || !seats.TryGetValue(meld.OwnerId, out var owner) || owner.Status == PhomSeatStatus.NotDealt)
            {
                throw new ArgumentException("A meld on the table has its own number and a dealt seat that laid it.", nameof(melds));
            }

            list.Add(new JsonObject { ["uid"] = TableWire.Uid(meld.OwnerId), ["meid"] = Int(meld.Id), ["cs"] = Cards(meld.Cards, MinimumMeld, PhomWire.DeckSize) });
        }

        return list;
    }

    private static JsonObject Player(long playerId) => new() { ["uid"] = TableWire.Uid(playerId) };

    private static bool IsGenerationB(TableWireKind wire) => wire switch
    {
        TableWireKind.Sunwin => false,
        TableWireKind.GenerationB => true,
        _ => throw new ArgumentOutOfRangeException(nameof(wire), wire, "Sunwin's wire or the generation-B wire."),
    };

    private static int Card(int code) =>
        code is >= 0 and < PhomWire.DeckSize ? code : throw new ArgumentOutOfRangeException(nameof(code), code, "A card is a code from 0 to 51.");

    private static JsonArray Cards(IReadOnlyList<int> codes, int fewest, int most)
    {
        ArgumentNullException.ThrowIfNull(codes);
        if (codes.Count < fewest || codes.Count > most)
        {
            throw new ArgumentException($"{codes.Count} cards where {fewest} to {most} are.", nameof(codes));
        }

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

/// <summary>What a 850 carries (PMM:128-130): ONE hand — the receiver's —, who plays first, who was dealt in.</summary>
/// <param name="Hand"><c>cs</c>: nine codes, ten for the first seat, in the order to show them.</param>
/// <param name="MayDeclare"><c>cfl</c>: the receiver's dealt hand already wins.</param>
public sealed record PhomDeal(IReadOnlyList<int> Hand, long FirstPlayerId, IReadOnlyList<long> DealtPlayerIds, bool MayDeclare);

/// <summary>A seat's suggestions, read off its own hand: never in another seat's frame. An empty list is left out.</summary>
/// <param name="ToLay"><c>sMs</c>: the cards to offer to lay; nine or ten offer the win (PFS:1589).</param>
/// <param name="Sendable"><c>sAMC</c>: the cards that may be sent.</param>
/// <param name="Arranged"><c>sAC</c>: the whole hand in the order to arrange it.</param>
public sealed record PhomHints(IReadOnlyList<int> ToLay, IReadOnlyList<int> Sendable, IReadOnlyList<int> Arranged);

/// <summary>A card eaten (853).</summary>
/// <param name="Amount"><c>fP.mX</c>: the eat's price in stakes times the stake.</param>
/// <param name="IsFinal"><c>ic</c>: the final card ("cây chốt").</param>
public sealed record PhomEat(long EaterId, long VictimId, int Card, long Amount, bool IsFinal);

/// <summary>A meld: <c>meid</c> and <c>cs</c>.</summary>
public sealed record PhomMeld(int Id, IReadOnlyList<int> Cards);

/// <summary>A meld on the table in a resume snapshot: <c>uid</c> of the seat that laid it, <c>meid</c>, <c>cs</c> (sends included).</summary>
public sealed record PhomTableMeld(long OwnerId, int Id, IReadOnlyList<int> Cards);

/// <summary>A row of <c>aMs</c> (856): the card and the meld it went onto.</summary>
public readonly record struct PhomSent(int MeldId, int Card);

/// <summary>A row of <c>ps</c> in 855 (PFS:506-566, 2193-2202).</summary>
/// <param name="Balance"><c>m</c>: the number under the name from now on.</param>
/// <param name="Net"><c>mX</c>: the seat's net of the whole round, eats included, of either sign.</param>
/// <param name="Place"><c>fT</c>: the word shown (0, 2 to 12).</param>
/// <param name="Points"><c>pt</c>: the points of the cards left.</param>
/// <param name="CardsLeft"><c>cs</c>: turned face up beside the seat.</param>
/// <param name="Melds"><c>mes</c>: the seat's melds on the table; left out when it laid none.</param>
public sealed record PhomResultRow(long PlayerId, long Balance, long Net, int Place, int Points, IReadOnlyList<int> CardsLeft, IReadOnlyList<PhomMeld> Melds);

/// <summary>A seat during a round, as anybody may know it — never its cards in hand.</summary>
/// <param name="CardsLeft"><c>rmC</c>: how many cards it holds.</param>
/// <param name="Discards"><c>dCs</c>: its discards still on the table, oldest first.</param>
/// <param name="Eaten"><c>sCs</c>: the cards it ate and has not laid, face up.</param>
public sealed record PhomSeatProgress(long PlayerId, PhomSeatStatus Status, int CardsLeft, IReadOnlyList<int> Discards, IReadOnlyList<int> Eaten);

/// <summary>The suggestions of the seat to act in a resume snapshot, on its own row (PFS:1137-1214).</summary>
/// <param name="EatFromPlayerId"><c>puid</c>, with <c>ssc</c>: the seat whose discard it may eat; null when it may not.</param>
public sealed record PhomTurnHints(long? EatFromPlayerId, PhomHints Hints);

/// <summary>What a seat that only watches a running round is told of it (<see cref="PhomFrames.WatchSnapshot"/>): no hand.</summary>
public sealed record PhomWatch(
    long WatcherId,
    long TurnPlayerId,
    long TurnMillisecondsLeft,
    int StockLeft,
    IReadOnlyList<PhomTableMeld> Table,
    IReadOnlyList<PhomSeatProgress> Seats);

/// <summary>What a resume snapshot adds to the table's, for ONE player.</summary>
/// <param name="PlayerId">The player the snapshot is for: the only row that gets <c>cs</c>.</param>
/// <param name="Hand"><c>cs</c>: that player's cards now, in the order to show them.</param>
/// <param name="TurnPlayerId"><c>cP</c>: the seat to act.</param>
/// <param name="TurnMillisecondsLeft">What is left of the running turn on the SERVER's clock; <c>rmT</c> is that, and 20,000 at the most.</param>
/// <param name="StockLeft"><c>ns</c>.</param>
/// <param name="Table"><c>mes</c>: every meld on the table.</param>
/// <param name="Seats">One for every row of the table's snapshot.</param>
/// <param name="Turn">The receiver's suggestions when it is the seat to act; null otherwise.</param>
public sealed record PhomResume(
    long PlayerId,
    IReadOnlyList<int> Hand,
    long TurnPlayerId,
    long TurnMillisecondsLeft,
    int StockLeft,
    IReadOnlyList<PhomTableMeld> Table,
    IReadOnlyList<PhomSeatProgress> Seats,
    PhomTurnHints? Turn);
