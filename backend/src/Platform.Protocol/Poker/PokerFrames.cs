using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.Poker;

/// <summary>
/// Poker's frames of a round, each spelled exactly as the client reads it. Contract: docs/HOP-DONG-POKER.md §4, §7. Client
/// sources: PMM = Client/assets/poker/_restored_scripts/r000/AlonePokerMessageManager.ts, BBG = …/AlonePokerFullScreenGameView.ts
/// (class BaseBettingGame), PFS = the same file (class AlonePokerFullScreenGameView). Every name is written out — no naming
/// policy: <c>tP</c>, <c>fP</c>, <c>cb</c>, <c>mb</c>, <c>cmc</c>, <c>D</c>, <c>sb</c>, <c>bb</c>, <c>wns</c>, <c>mX</c>,
/// <c>rM</c>, <c>rh</c>, <c>ph</c> are case-exact.
/// </summary>
/// <remarks>
/// <para>HIDDEN CARDS. A frame here has room for ONE hole at most: 750 is the receiver's own hole (or none), a resume 202
/// carries it in the receiver's own row, and a result row carries cards only as a <see cref="PokerShownHand"/> — given for
/// the seats whose hands the showdown made public and for no other. The board travels as the cards turned SO FAR: no frame
/// has a place for a card of a street still to come. This assembly references no project and cannot see the rules: whose
/// hole a 750 is, which board cards are turned and which hands are public is decided where the frame is made (the game,
/// from ONE seat's view and from the rules' events) and sent (the table: a seat's frame to that seat's socket only).</para>
/// <para>MONEY. The client computes nothing but the blinds at the deal (PFS:2086-2093): <c>m</c> is a seat's chips, <c>cb</c>
/// what it has in on the CURRENT street, <c>mb</c> the street's bet, <c>pots</c> what the streets before gathered, <c>mX</c>
/// its net of the round, <c>rM</c> its main balance plus its chips (docs/HOP-DONG-POKER.md §9) — each an absolute number,
/// never a difference. A 752 goes once the settlement is committed and says what it wrote. Every amount is an integer a
/// JavaScript number holds exactly.</para>
/// <para>Cards go on the wire in the order given: the client shows a hole and the board as they arrive.</para>
/// <para>THE GENERATION-B WIRE (Hitclub, Go88: <see cref="TableWireKind.GenerationB"/>; docs/cong/go88/HOP-DONG-POKER.md §0, §4-§9). Its page
/// runs every frame without a <c>try</c> and reads <c>tP.uid</c>, <c>fP.pS</c> unchecked (PokerController.ts:299, :329-335, :345 at Go88), so
/// where Sunwin leaves out <c>tP</c> or <c>fP</c> — nobody to act at a 750, a street the board runs out on, a round that ran out to its
/// end — this wire sends <c>{uid:""}</c>, which names no seat. It counts the pots from 1 (<c>id − 1</c> is the pot's place, :906, :951,
/// :1038), marks each result row won or lost (<c>iw</c>, :1117-1124), and draws a 202 of a running round with a board array and, on the
/// receiver's own row, cards wherever <c>pi</c> is set (:180-181, :273): a 202 that cannot tell the round draws nobody dealt in and no
/// board. <c>re</c> stays 1: the page reads it as truthy (:190). Every other byte is Sunwin's; the overloads without a wire are Sunwin's.</para>
/// </remarks>
public static class PokerFrames
{
    private const long MaxSafeAmount = 9_007_199_254_740_991;

    /// <summary>
    /// 750, the deal, to ONE receiver (PMM:156-160; BBG:982-1064): <c>cs</c> its two cards — none for a seat not dealt in,
    /// which then watches —, <c>lpi</c> every player dealt in (each gets two card backs), <c>D</c> the dealer as a STRING,
    /// <c>sb</c> / <c>bb</c> the blinds as OBJECTS (PMM:159) — the client takes <c>b</c> and <c>2b</c> off their chips
    /// itself (PFS:2086-2093) —, <c>tP</c> the first to act, given its turn when the deal's animation is over; none when
    /// nobody can act. A 750 that finds the client playing makes it refresh (PMM:157).
    /// </summary>
    public static JsonArray Deal(IReadOnlyList<int> hole, IReadOnlyList<long> dealtPlayerIds, long dealerId, long smallBlindId, long bigBlindId, long? firstPlayerId) =>
        Deal(hole, dealtPlayerIds, dealerId, smallBlindId, bigBlindId, firstPlayerId, TableWireKind.Sunwin);

    /// <summary>
    /// 750 as <paramref name="wire"/> spells it: on the generation-B wire nobody to act is <c>tP:{uid:""}</c> — its page gives the turn
    /// to <c>tP.uid</c> once the deal is drawn and finds no seat by "" (docs/cong/go88/HOP-DONG-POKER.md §6).
    /// </summary>
    public static JsonArray Deal(IReadOnlyList<int> hole, IReadOnlyList<long> dealtPlayerIds, long dealerId, long smallBlindId, long bigBlindId, long? firstPlayerId, TableWireKind wire)
    {
        var generationB = IsGenerationB(wire);
        ArgumentNullException.ThrowIfNull(hole);
        ArgumentNullException.ThrowIfNull(dealtPlayerIds);
        if (hole.Count is not (0 or PokerWire.HoleSize))
        {
            throw new ArgumentException($"A dealt hole is {PokerWire.HoleSize} cards, or none for a seat not dealt in.", nameof(hole));
        }

        var dealt = Players(dealtPlayerIds);
        if (!dealtPlayerIds.Contains(dealerId) || !dealtPlayerIds.Contains(smallBlindId) || !dealtPlayerIds.Contains(bigBlindId) || smallBlindId == bigBlindId
            || (firstPlayerId is { } first && !dealtPlayerIds.Contains(first)))
        {
            throw new ArgumentException("The dealer, two different blinds and the first to act are players dealt in.", nameof(dealtPlayerIds));
        }

        var payload = new JsonObject
        {
            ["cmd"] = Int(PokerWire.Deal),
            ["cs"] = Cards(hole),
            ["lpi"] = dealt,
        };
        if (firstPlayerId is { } firstId)
        {
            payload["tP"] = Player(firstId);
        }
        else if (generationB)
        {
            payload["tP"] = Nobody();
        }

        payload["D"] = TableWire.Uid(dealerId);
        payload["sb"] = Player(smallBlindId);
        payload["bb"] = Player(bigBlindId);
        return Extension(payload);
    }

    /// <summary>
    /// 751: a seat acted and its street goes on (PMM:161-168). <c>fP</c> is the move as the client applies it — <c>pS</c>
    /// what it did, <c>cb</c> its bet of the street now, <c>m</c> its chips left —, <c>tP.uid</c> who acts next, <c>mb</c> the
    /// street's bet. The server never echoes 757 / 758 / 759 / 760: this frame, a 753 or a 752 is the answer to every one.
    /// </summary>
    public static JsonArray Acted(PokerMove move, long nextPlayerId, long maxBet)
    {
        ArgumentNullException.ThrowIfNull(move);
        if (maxBet < move.StreetBet)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBet), maxBet, "The street's bet is at least the bet of the seat that acted.");
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(PokerWire.Turn),
            ["fP"] = MoveOf(move),
            ["tP"] = Player(nextPlayerId),
            ["mb"] = Int(Amount(maxBet, minimum: 0, nameof(maxBet))),
        });
    }

    /// <summary>
    /// 753, a new street (PMM:185-193; PFS:2326-2448): <c>fP</c> the move that closed the street before (none for a street a
    /// run-out turns), then the client clears every seat's <c>cb</c> and the street's bet (<c>mb</c> is overwritten: sent 0),
    /// turns the cards of <c>cmc</c> it does not show yet — <c>cmc</c> is EVERY board card turned so far — and gathers the
    /// bets into <c>pots</c> (what each holds now; a new <c>id</c> is a new pot). <c>tP</c> acts once the last new card has
    /// turned; none while the board runs out — the client then gives nobody a turn (probe P8).
    /// </summary>
    public static JsonArray Street(PokerMove? closing, long? nextPlayerId, IReadOnlyList<int> board, IReadOnlyList<long> pots) =>
        Street(closing, nextPlayerId, board, pots, TableWireKind.Sunwin);

    /// <summary>
    /// 753 as <paramref name="wire"/> spells it. On the generation-B wire the pots count from 1, and a street the board runs out on
    /// names nobody: <c>tP:{uid:""}</c> — the first, which the closing move turned, with that move as <c>fP</c>; every one after it
    /// <c>fP:{uid:""}</c> as well (docs/cong/go88/HOP-DONG-POKER.md §8).
    /// </summary>
    public static JsonArray Street(PokerMove? closing, long? nextPlayerId, IReadOnlyList<int> board, IReadOnlyList<long> pots, TableWireKind wire)
    {
        var generationB = IsGenerationB(wire);
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(pots);
        if (board.Count is < PokerWire.FlopSize or > PokerWire.BoardSize)
        {
            throw new ArgumentException($"A new street shows {PokerWire.FlopSize} to {PokerWire.BoardSize} cards of the board.", nameof(board));
        }

        var payload = new JsonObject { ["cmd"] = Int(PokerWire.NewStreet) };
        if (closing is not null)
        {
            payload["fP"] = MoveOf(closing);
        }
        else if (generationB)
        {
            payload["fP"] = Nobody();
        }

        if (nextPlayerId is { } next)
        {
            payload["tP"] = Player(next);
        }
        else if (generationB)
        {
            payload["tP"] = Nobody();
        }

        payload["cmc"] = Cards(board);
        payload["pots"] = Pots(pots, minimumCount: 1, nameof(pots), FirstPotId(generationB));
        payload["mb"] = Int(0);
        return Extension(payload);
    }

    /// <summary>
    /// 752, the end of a round (PMM:169-184; BBG:1065-1193; PFS:2121-2180). <c>fP</c> is the move that ended it AND its seat's
    /// result row; <c>ps</c> a row for every OTHER seat dealt in — the client handles <c>ps</c> and then <c>fP</c>, so a seat in
    /// both would be shown twice; no <c>fP</c> when the board ran out to its end. <c>cmc</c>: the board as far as it was
    /// turned — all five at a showdown (the client draws what it lacks). <c>pots</c>: each pot, its amount and who takes it
    /// (<c>wns</c>, several when they split it) — the client sends a share of its chips to each.
    /// </summary>
    public static JsonArray Finished(PokerLastMove? last, IReadOnlyList<PokerSeatResult> others, IReadOnlyList<int> board, IReadOnlyList<PokerPot> pots) =>
        Finished(last, others, board, pots, TableWireKind.Sunwin);

    /// <summary>
    /// 752 as <paramref name="wire"/> spells it. On the generation-B wire every result row says whether its seat won (<c>iw</c>, its net
    /// above 0 — the page's sound of its own row, the same test as its win animation), the pots count from 1, and a round the board ran
    /// out to its end has <c>fP:{uid:""}</c>, a row of nobody the page passes over (docs/cong/go88/HOP-DONG-POKER.md §9).
    /// </summary>
    public static JsonArray Finished(PokerLastMove? last, IReadOnlyList<PokerSeatResult> others, IReadOnlyList<int> board, IReadOnlyList<PokerPot> pots, TableWireKind wire)
    {
        var generationB = IsGenerationB(wire);
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(pots);
        if (board.Count is not (0 or PokerWire.FlopSize or PokerWire.TurnSize or PokerWire.BoardSize))
        {
            throw new ArgumentException("A round ends with none, three, four or five cards of the board turned.", nameof(board));
        }

        var seen = new HashSet<long>();
        var payload = new JsonObject { ["cmd"] = Int(PokerWire.Finish) };
        if (last is not null)
        {
            ArgumentNullException.ThrowIfNull(last.Result);
            seen.Add(last.Result.PlayerId);
            var row = MoveOf(new PokerMove(last.Result.PlayerId, last.Status, last.StreetBet, last.Result.Chips));
            Result(row, last.Result, board, generationB);
            payload["fP"] = row;
        }
        else if (generationB)
        {
            payload["fP"] = Nobody();
        }

        var rows = new JsonArray();
        foreach (var other in others)
        {
            ArgumentNullException.ThrowIfNull(other);
            if (!seen.Add(other.PlayerId))
            {
                throw new ArgumentException("Each seat dealt in has one result row, fP's seat included.", nameof(others));
            }

            var row = new JsonObject { ["uid"] = TableWire.Uid(other.PlayerId), ["m"] = Int(Amount(other.Chips, minimum: 0, nameof(others))) };
            Result(row, other, board, generationB);
            rows.Add(row);
        }

        if (seen.Count is < PokerWire.MinimumPlayers or > PokerWire.MaximumPlayers)
        {
            throw new ArgumentException($"A round ends with {PokerWire.MinimumPlayers} to {PokerWire.MaximumPlayers} seats dealt in.", nameof(others));
        }

        if (pots.Count is 0 or > PokerWire.MaximumPlayers)
        {
            throw new ArgumentException("A round ends with one pot or more, one for each level a seat still in stopped at at the most.", nameof(pots));
        }

        var list = new JsonArray();
        var firstId = FirstPotId(generationB);
        for (var i = 0; i < pots.Count; i++)
        {
            var pot = pots[i];
            ArgumentNullException.ThrowIfNull(pot);
            ArgumentNullException.ThrowIfNull(pot.WinnerIds);
            if (pot.WinnerIds.Count == 0 || pot.WinnerIds.Distinct().Count() != pot.WinnerIds.Count || !pot.WinnerIds.All(seen.Contains))
            {
                throw new ArgumentException("A pot goes to one seat dealt in or more, each once.", nameof(pots));
            }

            var winners = new JsonArray();
            foreach (var winner in pot.WinnerIds)
            {
                winners.Add(TableWire.Uid(winner));
            }

            list.Add(new JsonObject
            {
                ["id"] = Int(firstId + i),
                ["m"] = Int(Amount(pot.Amount, minimum: 1, nameof(pots))),
                ["wns"] = winners,
            });
        }

        payload["ps"] = rows;
        payload["cmc"] = Cards(board);
        payload["pots"] = list;
        return Extension(payload);
    }

    /// <summary>
    /// 202 of a Poker table for a page that does not resume a round (PMM:89-137): the table's plain snapshot with Poker's
    /// state (<c>gS</c> 1 waiting, 4 playing), the buy-in's bounds (<c>mMBI</c>, <c>MMBI</c>) and its own rows. While a round
    /// is played this page only watches it, and the frame cannot see it (docs/HOP-DONG-POKER.md §4.3): each seat dealt in is
    /// drawn as it was dealt (<c>pi</c>, its chips of the deal, no bet), with no board, no marks and no pots — the 751s, 753s
    /// and the 752 that follow bring the page up to date (probe P7).
    /// </summary>
    /// <remarks>
    /// On the generation-B wire (<see cref="TableSnapshot.Wire"/>; docs/cong/go88/HOP-DONG-POKER.md §4) the page of a running round reads
    /// <c>cmc.length</c>, and the cards of its own row wherever <c>pi</c> is set, unchecked (PokerController.ts:180-181 → :599, :273): this
    /// frame, which tells no round, draws a board of none and nobody dealt in — the page watches, and its next 754 / 750 seats it.
    /// </remarks>
    /// <param name="leastBuyIn"><c>mMBI</c>: the least a sitting with no chips buys. Above 0.</param>
    /// <param name="mostBuyIn"><c>MMBI</c>: the most a sitting holds after a buy-in. At least <paramref name="leastBuyIn"/>.</param>
    public static JsonArray Snapshot(TableSnapshot table, long leastBuyIn, long mostBuyIn)
    {
        ArgumentNullException.ThrowIfNull(table);
        var generationB = IsGenerationB(table.Wire);
        BuyInBounds(leastBuyIn, mostBuyIn);
        var playing = table.Phase != TablePhase.Waiting;
        var rows = new JsonArray();
        foreach (var player in table.Players)
        {
            rows.Add(SeatRow(player, playing && player.Dealt && !generationB, inRound: null, hole: null, generationB));
        }

        var extras = new JsonObject
        {
            ["mMBI"] = Int(leastBuyIn),
            ["MMBI"] = Int(mostBuyIn),
            ["ps"] = rows,
        };
        if (playing && generationB)
        {
            extras["cmc"] = new JsonArray();
        }

        return TableFrames.Snapshot(table, playing ? PokerWire.PlayingState : PokerWire.WaitingState, extras);
    }

    /// <summary>
    /// 202 with <c>re: 1</c> for ONE seat that comes back to its round (PMM:120-132): the board turned so far (<c>cmc</c>,
    /// drawn with no animation), the marks as STRINGS (<c>D</c>, <c>sb</c>, <c>bb</c>: PMM:120), the street's bet (<c>mb</c>),
    /// the pots of the streets before, each dealt row with its street bet and state — the seat in turn <c>pS</c> 6 — and in
    /// the receiver's own row its two cards (<c>cs</c>); no other row carries any. <c>rmT</c> is what is left of the bar of
    /// the seat in turn, 0 when nobody is.
    /// </summary>
    public static JsonArray ResumeSnapshot(TableSnapshot table, long leastBuyIn, long mostBuyIn, PokerRoundOnTable round, PokerResume resume)
    {
        ArgumentNullException.ThrowIfNull(resume);
        ArgumentNullException.ThrowIfNull(resume.Hole);
        return RoundSnapshot(table, leastBuyIn, mostBuyIn, round, resume, resume.TurnMilliseconds);
    }

    /// <summary>
    /// 202 for a seat that only WATCHES the running round (the owner, 2026-11-02; docs/HOP-DONG-POKER.md §4, F2): the resume
    /// snapshot's every field but <c>re</c> — the board (<c>cmc</c>), the marks (<c>D</c>, <c>sb</c>, <c>bb</c>), the street's
    /// bet, the pots, each dealt row with its street bet and state, the seat in turn <c>pS</c> 6 and <c>rmT</c> its bar — and
    /// no card on any row. Without <c>re</c> the page stays "viewing" and draws it all (PMM:113-121): every dealt row's backs
    /// (<c>pi</c>), the board with no animation, the marks, the pots.
    /// </summary>
    public static JsonArray WatchSnapshot(TableSnapshot table, long leastBuyIn, long mostBuyIn, PokerRoundOnTable round, long turnMilliseconds) =>
        RoundSnapshot(table, leastBuyIn, mostBuyIn, round, resume: null, turnMilliseconds);

    private static JsonArray RoundSnapshot(TableSnapshot table, long leastBuyIn, long mostBuyIn, PokerRoundOnTable round, PokerResume? resume, long turnMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(round.Seats);
        ArgumentNullException.ThrowIfNull(round.Board);
        ArgumentNullException.ThrowIfNull(round.Pots);
        var generationB = IsGenerationB(table.Wire);
        BuyInBounds(leastBuyIn, mostBuyIn);
        if (table.Phase == TablePhase.Waiting)
        {
            throw new ArgumentException("A seat resumes a round while one is played.", nameof(table));
        }

        var inRound = new Dictionary<long, PokerSeatInRound>();
        foreach (var seat in round.Seats)
        {
            ArgumentNullException.ThrowIfNull(seat);
            if (!inRound.TryAdd(seat.PlayerId, seat) || seat.StreetBet > round.MaxBet)
            {
                throw new ArgumentException("A seat of the round is told once, with a bet within the street's.", nameof(round));
            }
        }

        if (!table.Players.Where(player => player.Dealt).Select(player => player.PlayerId).Order().SequenceEqual(inRound.Keys.Order())
            || inRound.Values.Count(seat => seat.Status == PokerSeatStatus.ToAct) > 1
            || !inRound.ContainsKey(round.DealerId) || !inRound.ContainsKey(round.SmallBlindId) || !inRound.ContainsKey(round.BigBlindId)
            || round.SmallBlindId == round.BigBlindId)
        {
            throw new ArgumentException("The round's seats are the seats dealt in, one of them in turn at the most, the dealer and two blinds among them.", nameof(round));
        }

        if (round.Board.Count is not (0 or PokerWire.FlopSize or PokerWire.TurnSize or PokerWire.BoardSize))
        {
            throw new ArgumentException("A round shows none, three, four or five cards of the board.", nameof(round));
        }

        if (turnMilliseconds is < 0 or > PokerWire.TurnBarMilliseconds)
        {
            throw new ArgumentOutOfRangeException(nameof(turnMilliseconds), turnMilliseconds, "A bar of 20 s at the most.");
        }

        if (resume is not null && (!inRound.ContainsKey(resume.PlayerId) || resume.Hole.Count != PokerWire.HoleSize || resume.Hole.Any(round.Board.Contains)))
        {
            throw new ArgumentException("A seat resumes a round it was dealt into, with its two cards — none of the board.", nameof(resume));
        }

        var rows = new JsonArray();
        foreach (var player in table.Players)
        {
            rows.Add(SeatRow(player, player.Dealt, inRound.GetValueOrDefault(player.PlayerId), player.PlayerId == resume?.PlayerId ? resume.Hole : null, generationB));
        }

        var extras = new JsonObject
        {
            ["mMBI"] = Int(leastBuyIn),
            ["MMBI"] = Int(mostBuyIn),
            ["ps"] = rows,
            ["cmc"] = Cards(round.Board),
            ["D"] = TableWire.Uid(round.DealerId),
            ["sb"] = TableWire.Uid(round.SmallBlindId),
            ["bb"] = TableWire.Uid(round.BigBlindId),
            ["mb"] = Int(Amount(round.MaxBet, minimum: 0, nameof(round))),
            ["pots"] = Pots(round.Pots, minimumCount: 0, nameof(round), FirstPotId(generationB)),
            ["rmT"] = Int(turnMilliseconds),
        };
        if (resume is not null)
        {
            extras["re"] = Int(1);
        }

        return TableFrames.Snapshot(table, PokerWire.PlayingState, extras);
    }

    // A row of ps (PMM:96-117; PPV:140-156): m the chips — left after the round's bets, in a resume —, rM the main balance
    // and the chips together, As an OBJECT the page hangs rM on (PMM:114), pi dealt into the round, pS / cb its state and its
    // bet of the street, cs the receiver's own cards when it resumes. On the generation-B wire the avatar is "", as on every row
    // of its tables (TableFrames: its page draws one of its own for a name without "Avatar", PlayerView.ts:194-214).
    private static JsonObject SeatRow(TableSeat player, bool dealt, PokerSeatInRound? inRound, IReadOnlyList<int>? hole, bool generationB)
    {
        ArgumentNullException.ThrowIfNull(player.DisplayName);
        ArgumentException.ThrowIfNullOrEmpty(player.AvatarUrl);
        var row = new JsonObject
        {
            ["uid"] = TableWire.Uid(player.PlayerId),
            ["sit"] = Int(player.Seat),
            ["dn"] = player.DisplayName,
            ["m"] = Int(Amount(inRound?.ChipsLeft ?? player.Chips, minimum: 0, nameof(player))),
            ["C"] = player.IsOwner,
            ["a"] = generationB ? "" : player.AvatarUrl,
            ["r"] = player.IsReady,
            ["pid"] = Int(0),
            ["As"] = new JsonObject(),
            ["rM"] = Int(Amount(checked(player.Balance + player.Chips), minimum: 0, nameof(player))),
            ["pS"] = Int((long)(inRound?.Status ?? PokerSeatStatus.None)),
            ["cb"] = Int(inRound is null ? 0 : Amount(inRound.StreetBet, minimum: 0, nameof(inRound))),
            ["pi"] = dealt,
        };
        if (hole is not null)
        {
            row["cs"] = Cards(hole);
        }

        return row;
    }

    // fP of a 751 or a 753, and the head of fP of a 752.
    private static JsonObject MoveOf(PokerMove move)
    {
        if (move.Status is < PokerSeatStatus.Fold or > PokerSeatStatus.AllIn)
        {
            throw new ArgumentOutOfRangeException(nameof(move), move.Status, "A move's pS is 1 (fold) to 5 (all in).");
        }

        return new JsonObject
        {
            ["uid"] = TableWire.Uid(move.PlayerId),
            ["pS"] = Int((long)move.Status),
            ["cb"] = Int(Amount(move.StreetBet, minimum: 0, nameof(move))),
            ["m"] = Int(Amount(move.Chips, minimum: 0, nameof(move))),
        };
    }

    // The rest of a result row (BBG:1100-1189): mX — and on the generation-B wire iw, mX above 0 —, rM, and — for a hand the
    // showdown made public — rh, cs and ph.
    private static void Result(JsonObject row, PokerSeatResult result, IReadOnlyList<int> board, bool generationB)
    {
        row["mX"] = Int(Math.Abs(result.Net) <= MaxSafeAmount ? result.Net : throw new ArgumentOutOfRangeException(nameof(result), result.Net, "mX is an integer a JavaScript number holds."));
        if (generationB)
        {
            row["iw"] = result.Net > 0;
        }

        row["rM"] = Int(Amount(result.RealMoney, minimum: 0, nameof(result)));
        if (result.Shown is { } shown)
        {
            ArgumentNullException.ThrowIfNull(shown.Hole);
            ArgumentNullException.ThrowIfNull(shown.Best);
            if (shown.Label is < 0 or > PokerWire.HighestLabel || shown.Hole.Count != PokerWire.HoleSize || shown.Best.Count != PokerWire.HandSize
                || board.Count != PokerWire.BoardSize || shown.Hole.Any(board.Contains)
                || !shown.Best.All(code => shown.Hole.Contains(code) || board.Contains(code)))
            {
                throw new ArgumentException(
                    $"A shown hand is {PokerWire.HoleSize} cards off the whole board, a label from 0 to {PokerWire.HighestLabel}, and {PokerWire.HandSize} of its cards and the board's.",
                    nameof(result));
            }

            row["rh"] = Int(shown.Label);
            row["cs"] = Cards(shown.Hole);
            row["ph"] = Cards(shown.Best);
        }
    }

    private static void BuyInBounds(long leastBuyIn, long mostBuyIn)
    {
        if (leastBuyIn <= 0 || mostBuyIn < leastBuyIn || mostBuyIn > MaxSafeAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(mostBuyIn), "A buy-in's least is above 0 and its most at least that.");
        }
    }

    // pots of a 753 or a 202: [{id, m}], the main pot firstId (0 on Sunwin's wire, 1 on the generation-B wire), every amount above 0.
    private static JsonArray Pots(IReadOnlyList<long> amounts, int minimumCount, string name, int firstId)
    {
        if (amounts.Count < minimumCount || amounts.Count > PokerWire.MaximumPlayers)
        {
            throw new ArgumentException($"{minimumCount} to {PokerWire.MaximumPlayers} pots.", name);
        }

        var list = new JsonArray();
        for (var i = 0; i < amounts.Count; i++)
        {
            list.Add(new JsonObject { ["id"] = Int(firstId + i), ["m"] = Int(Amount(amounts[i], minimum: 1, name)) });
        }

        return list;
    }

    // The id of the main pot: the generation-B page takes id − 1 for the pot's place (PokerController.ts:906, :951, :1038).
    private static int FirstPotId(bool generationB) => generationB ? 1 : 0;

    private static bool IsGenerationB(TableWireKind wire) => wire switch
    {
        TableWireKind.Sunwin => false,
        TableWireKind.GenerationB => true,
        _ => throw new ArgumentOutOfRangeException(nameof(wire), wire, "A table is told on Sunwin's wire or on the generation-B wire."),
    };

    private static JsonObject Player(long playerId) => new() { ["uid"] = TableWire.Uid(playerId) };

    // tP or fP of the generation-B wire where nobody is named: its page reads uid unchecked and finds no seat by "".
    private static JsonObject Nobody() => new() { ["uid"] = "" };

    private static JsonArray Players(IReadOnlyList<long> playerIds)
    {
        if (playerIds.Count is < PokerWire.MinimumPlayers or > PokerWire.MaximumPlayers || playerIds.Distinct().Count() != playerIds.Count)
        {
            throw new ArgumentException($"{PokerWire.MinimumPlayers} to {PokerWire.MaximumPlayers} players are dealt in, each once.", nameof(playerIds));
        }

        var list = new JsonArray();
        foreach (var playerId in playerIds)
        {
            list.Add(TableWire.Uid(playerId));
        }

        return list;
    }

    private static JsonArray Cards(IReadOnlyList<int> codes)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var cards = new JsonArray();
        var seen = 0UL;
        foreach (var code in codes)
        {
            if (code is < 0 or >= PokerWire.DeckSize || (seen & (1UL << code)) != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(codes), code, "A card is a code from 0 to 51, once.");
            }

            seen |= 1UL << code;
            cards.Add(Int(code));
        }

        return cards;
    }

    private static long Amount(long amount, long minimum, string name) =>
        amount >= minimum && amount <= MaxSafeAmount
            ? amount
            : throw new ArgumentOutOfRangeException(name, amount, $"An amount here is {minimum} to 2^53 - 1.");

    private static JsonArray Extension(JsonObject payload) => [Int(TableWire.ExtensionResponse), payload];

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}

/// <summary><c>fP</c> of a 751 or a 753: a seat's move as the client applies it (PMM:161-168).</summary>
/// <param name="Status"><c>pS</c>: 1 fold, 2 call, 3 check, 4 raise, 5 all in.</param>
/// <param name="StreetBet"><c>cb</c>: the seat's bet of the CURRENT street now.</param>
/// <param name="Chips"><c>m</c>: the seat's chips left on the table.</param>
public sealed record PokerMove(long PlayerId, PokerSeatStatus Status, long StreetBet, long Chips);

/// <summary>A seat's result row in a 752 (BBG:1100-1189).</summary>
/// <param name="Chips"><c>m</c>: the seat's chips after the settlement.</param>
/// <param name="RealMoney"><c>rM</c>: the player's main balance plus its chips (docs/HOP-DONG-POKER.md §9).</param>
/// <param name="Net"><c>mX</c>: what the round gave (+) or took (−); above 0 the client plays the win and lights <c>ph</c>.</param>
/// <param name="Shown">The hand, when the showdown made it public; null for a seat that folded or won alone.</param>
public sealed record PokerSeatResult(long PlayerId, long Chips, long RealMoney, long Net, PokerShownHand? Shown);

/// <summary>A hand made public at the showdown: <c>rh</c> its label, <c>cs</c> its two cards, <c>ph</c> the five it is made of.</summary>
public sealed record PokerShownHand(int Label, IReadOnlyList<int> Hole, IReadOnlyList<int> Best);

/// <summary><c>fP</c> of a 752: the move that ended the round, and its seat's result.</summary>
/// <param name="Status"><c>pS</c> of the move.</param>
/// <param name="StreetBet"><c>cb</c>: the seat's bet of the street it moved on.</param>
public sealed record PokerLastMove(PokerSeatStatus Status, long StreetBet, PokerSeatResult Result);

/// <summary>A pot of a 752: its amount and who takes it (<c>wns</c>). Its <c>id</c> is its place in the list, the main pot 0.</summary>
public sealed record PokerPot(long Amount, IReadOnlyList<long> WinnerIds);

/// <summary>A round as a resume 202 shows it (PMM:120-132): what anybody at the table may know of it.</summary>
/// <param name="MaxBet"><c>mb</c>: the street's bet.</param>
/// <param name="Board"><c>cmc</c>: the board's cards turned so far.</param>
/// <param name="Pots"><c>pots</c>: what the streets before gathered, main pot first.</param>
public sealed record PokerRoundOnTable(long MaxBet, IReadOnlyList<int> Board, long DealerId, long SmallBlindId, long BigBlindId, IReadOnlyList<long> Pots, IReadOnlyList<PokerSeatInRound> Seats);

/// <summary>A seat dealt into the round, in a resume 202.</summary>
/// <param name="Status"><c>pS</c>: its last action, or 6 for the seat in turn (PPV:155).</param>
/// <param name="StreetBet"><c>cb</c>: its bet of the current street.</param>
/// <param name="ChipsLeft"><c>m</c>: its chips left after the round's bets.</param>
public sealed record PokerSeatInRound(long PlayerId, PokerSeatStatus Status, long StreetBet, long ChipsLeft);

/// <summary>What a 202 with <c>re: 1</c> adds for the seat that resumes: its own two cards and what is left of the turn's bar.</summary>
public sealed record PokerResume(long PlayerId, IReadOnlyList<int> Hole, long TurnMilliseconds);
