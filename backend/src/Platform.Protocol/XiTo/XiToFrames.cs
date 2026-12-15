using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.XiTo;

/// <summary>
/// Xì Tố's frames of a round, each spelled exactly as the client reads it. Contract: docs/HOP-DONG-XI-TO.md §3-§4. Client
/// sources: XMM = Client/assets/xito/_restored_scripts/r000/AloneXitoMessageManager.ts, XFS = …/AloneXitoFullScreenGameView.ts,
/// BBG = Client/assets/poker/_restored_scripts/r000/AlonePokerFullScreenGameView.ts (class BaseBettingGame). Every name is
/// written out — no naming policy: <c>tP</c>, <c>fP</c>, <c>cb</c>, <c>mb</c>, <c>mX</c>, <c>rM</c>, <c>rh</c>, <c>fc</c> are
/// case-exact.
/// </summary>
/// <remarks>
/// <para>HIDDEN CARDS. A frame here carries the cards nobody else has seen of ONE seat at most: 801 is the receiver's own two
/// cards (or none), a 202 that resumes carries the receiver's own cards in its own row and nowhere else. Every other card
/// in a frame is one already face up — 802 the cards turned at once, 803 the cards face up of each seat still in, a
/// result row's five cards only as an <see cref="XiToShownHand"/>, given for the seats whose hands the round's end made
/// public. This assembly references no project and cannot see the rules: whose cards a frame holds is decided where it is
/// made (the game, from ONE seat's view and from the rules' events) and sent (the table: a seat's frame to that seat only).</para>
/// <para>MONEY. The client computes nothing but the ante at the deal (XFS:61-66): <c>m</c> is a seat's chips, <c>cb</c> what
/// it has in the street being played, <c>mb</c> the street's bet, <c>mX</c> its net of the round, <c>rM</c> its main balance
/// plus its chips — each an absolute number, never a difference. An 804 goes once the settlement is committed and says
/// what it wrote. Every amount is an integer a JavaScript number holds exactly.</para>
/// <para>Cards go on the wire in the order given: the client lays a seat's cards out in the order it reads them.</para>
/// <para>THE GENERATION-B WIRE (Hitclub, Go88: <see cref="TableWireKind.GenerationB"/>; docs/cong/go88/HOP-DONG-XI-TO.md §4-§9). Its page
/// runs every frame without a <c>try</c> and reads unchecked what Sunwin's never needed: an 803's and an 804's <c>fP</c> (XiToController.ts:295-301,
/// :330-333 at Go88), so where Sunwin leaves <c>fP</c> out — the street of the antes no move closed, a round nobody could bet in — this wire
/// sends <c>{uid:""}</c>, which names no seat; the length of every row's <c>cs</c> in a 202 of a running round (:1579, :1637), so a row
/// with no card has <c>cs:[]</c>; and <c>fc</c> of its own row, so a seat dealt in that has not chosen yet resumes with <c>fc:-1</c>, which
/// opens its choice again (:263-266, :1661-1670). It counts the pots from 1 (<c>id − 1</c> is the pot's place, :902, :947, :972, :1032),
/// marks each result row won or lost (<c>iw</c>, its net above 0, :1102-1109), has no label for 9 ("TPS Thượng", :1128-1183) and is sent 8
/// for it — the label only: the hands compare as they always did. A row's <c>a</c> is "", as on the generation-B frames of the table.
/// <c>re</c> stays 1: the page reads it as truthy (:256). Every other byte is Sunwin's; the overloads without a wire are Sunwin's.</para>
/// </remarks>
public static class XiToFrames
{
    private const long MaxSafeAmount = 9_007_199_254_740_991;

    // fc of the generation-B wire for a seat dealt in that has not chosen its card yet: its page opens the choice again (XiToController.ts:1661-1670 at Go88).
    private const int NotChosen = -1;

    // rh the generation-B page has a label for at the top: 8 "Thùng Phá Sảnh" — it has none for Sunwin's 9 (XiToController.ts:1128-1183 at Go88; L-X2).
    private const int GenerationBHighestLabel = 8;

    /// <summary>
    /// 801, the deal, to ONE receiver (XMM:148-150; BBG:982-1064): <c>cs</c> its two cards — none for a seat not dealt in,
    /// which then watches —, <c>lpi</c> every player dealt in: the client gives each of them two card backs and takes the
    /// ante off their chips itself. An 801 that finds the client playing makes it reconnect (XMM:149).
    /// </summary>
    public static JsonArray Deal(IReadOnlyList<int> cards, IReadOnlyList<long> dealtPlayerIds)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(dealtPlayerIds);
        if (cards.Count is not (0 or XiToWire.DealtFirst))
        {
            throw new ArgumentException($"A seat is dealt {XiToWire.DealtFirst} cards, or none for a seat not dealt in.", nameof(cards));
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(XiToWire.Deal),
            ["cs"] = Cards(cards, nameof(cards)),
            ["lpi"] = Players(dealtPlayerIds),
        });
    }

    /// <summary>
    /// 802, every seat's chosen card turned at once (XMM:151-163): a row of <c>ps</c> for each seat dealt in but
    /// <c>tP</c>, whose card the client turns before it gives <c>tP</c> the first turn. <c>cs</c> is ONE code, a number — a
    /// row without one turns up the code 0. No <c>tP</c> when nobody can bet: the round ends at once.
    /// </summary>
    public static JsonArray CardsRevealed(IReadOnlyList<XiToRevealedCard> others, XiToRevealedCard? first)
    {
        ArgumentNullException.ThrowIfNull(others);
        var seen = new HashSet<long>();
        var rows = new JsonArray();
        foreach (var other in others)
        {
            ArgumentNullException.ThrowIfNull(other);
            rows.Add(Revealed(other, seen, nameof(others)));
        }

        var payload = new JsonObject { ["cmd"] = Int(XiToWire.CardsRevealed), ["ps"] = rows };
        if (first is not null)
        {
            payload["tP"] = Revealed(first, seen, nameof(first));
        }

        if (seen.Count is < XiToWire.MinimumPlayers or > XiToWire.MaximumPlayers)
        {
            throw new ArgumentException($"Every seat dealt in turns a card up: {XiToWire.MinimumPlayers} to {XiToWire.MaximumPlayers} of them.", nameof(others));
        }

        return Extension(payload);
    }

    /// <summary>
    /// 803 without <c>ps</c>: a seat acted and the street goes on (XMM:164-175). <c>fP</c> is the move as the client applies
    /// it — <c>pS</c> what it did, <c>cb</c> its bet in the street now, <c>m</c> its chips left —, <c>tP.uid</c> who acts
    /// next, <c>mb</c> the street's bet; no <c>pots</c>, which would send the street's chips to the pots before its end. The
    /// server never echoes 808-811: this frame is the answer to every one of them.
    /// </summary>
    public static JsonArray Acted(XiToMove move, long nextPlayerId, long maxBet)
    {
        ArgumentNullException.ThrowIfNull(move);
        if (maxBet < move.StreetBet)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBet), maxBet, "The street's bet is at least the bet of the seat that acted.");
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(XiToWire.Turn),
            ["fP"] = MoveOf(move),
            ["tP"] = Player(nextPlayerId),
            ["mb"] = Int(Amount(maxBet, minimum: 0, nameof(maxBet))),
        });
    }

    /// <summary>
    /// 803 with <c>ps</c>: <c>fP</c> ended a street, each seat still in gets its next card face up and the street's bets go
    /// into the pots (XMM:164-175 → XFS:421-569). A row's <c>cs</c> is EVERY card the seat has face up now, in the order they
    /// came — the client draws from its first empty slot on with <c>cs[slot − 1]</c>, and gives the turn to <c>tP</c> only
    /// at the end of that drawing (XFS:461-497, 531-563); <c>cb</c> its bet in the new street, 0. <c>pots</c>: every pot so
    /// far with all that is in it — the client takes what it held off what it holds now (BBG:1469-1477).
    /// </summary>
    /// <param name="closing">
    /// The move that ended the street, or null when none did — the antes' street of a version that bets from the third card
    /// (Hitclub's and Go88's, 2007): then no <c>fP</c>, as an 804 has none when no move ended the round. Sunwin's version closes
    /// every street with a move, so its 803 with <c>ps</c> always has one.
    /// </param>
    public static JsonArray StreetDealt(XiToMove? closing, IReadOnlyList<XiToUpCards> seats, long firstPlayerId, IReadOnlyList<long> pots) =>
        StreetDealt(closing, seats, firstPlayerId, pots, TableWireKind.Sunwin);

    /// <summary>
    /// 803 with <c>ps</c> as <paramref name="wire"/> spells it. On the generation-B wire the pots count from 1, and the street of the antes,
    /// which no move closed, has <c>fP:{uid:""}</c>: its page applies <c>fP</c> unchecked and finds no seat by "" (docs/cong/go88/HOP-DONG-XI-TO.md §8).
    /// </summary>
    public static JsonArray StreetDealt(XiToMove? closing, IReadOnlyList<XiToUpCards> seats, long firstPlayerId, IReadOnlyList<long> pots, TableWireKind wire)
    {
        var generationB = IsGenerationB(wire);
        ArgumentNullException.ThrowIfNull(seats);
        ArgumentNullException.ThrowIfNull(pots);
        if (seats.Count is < XiToWire.MinimumPlayers or > XiToWire.MaximumPlayers || seats.Select(s => s.PlayerId).Distinct().Count() != seats.Count)
        {
            throw new ArgumentException("A street opens for two seats still in or more, each once.", nameof(seats));
        }

        if (!seats.Any(s => s.PlayerId == firstPlayerId))
        {
            throw new ArgumentException("The seat that bets first is a seat still in.", nameof(firstPlayerId));
        }

        var faceUp = seats[0].UpCards.Count;
        var rows = new JsonArray();
        foreach (var seat in seats)
        {
            ArgumentNullException.ThrowIfNull(seat.UpCards);
            if (seat.UpCards.Count != faceUp || faceUp is < XiToWire.DealtFirst or > XiToWire.MostFaceUp)
            {
                throw new ArgumentException($"Every seat still in has as many cards face up, {XiToWire.DealtFirst} to {XiToWire.MostFaceUp} once a street is dealt.", nameof(seats));
            }

            rows.Add(new JsonObject
            {
                ["uid"] = TableWire.Uid(seat.PlayerId),
                ["cs"] = Cards(seat.UpCards, nameof(seats)),
                ["cb"] = Int(0),
                ["m"] = Int(Amount(seat.Chips, minimum: 0, nameof(seats))),
            });
        }

        var payload = new JsonObject { ["cmd"] = Int(XiToWire.Turn) };
        if (closing is not null)
        {
            payload["fP"] = MoveOf(closing);
        }
        else if (generationB)
        {
            payload["fP"] = Nobody();
        }

        payload["ps"] = rows;
        payload["tP"] = Player(firstPlayerId);
        payload["mb"] = Int(0);
        payload["pots"] = Pots(pots, nameof(pots), FirstPotId(generationB));
        return Extension(payload);
    }

    /// <summary>
    /// 804, the end of a round (XMM:176-184; BBG:1065-1193; XFS:98-160). <c>fP</c> is the move that ended it AND its seat's
    /// result row; <c>ps</c> a row for every OTHER seat dealt in — the client handles <c>ps + [fP]</c>, so a seat in both
    /// would be shown twice; no <c>fP</c> when the round ended with no move (nobody could bet). <c>pots</c>: each pot, all
    /// that is in it, and who takes it — the client sends the pot's chips to that seat (XFS:168-226).
    /// </summary>
    public static JsonArray Finished(XiToLastMove? last, IReadOnlyList<XiToSeatResult> others, IReadOnlyList<XiToPot> pots) =>
        Finished(last, others, pots, TableWireKind.Sunwin);

    /// <summary>
    /// 804 as <paramref name="wire"/> spells it. On the generation-B wire a round nobody could bet in has <c>fP:{uid:""}</c>, a row of
    /// nobody the page passes over; every result row says whether its seat won (<c>iw</c>, its net above 0); a hand labelled 9 is sent 8;
    /// and the pots count from 1 (docs/cong/go88/HOP-DONG-XI-TO.md §9).
    /// </summary>
    public static JsonArray Finished(XiToLastMove? last, IReadOnlyList<XiToSeatResult> others, IReadOnlyList<XiToPot> pots, TableWireKind wire)
    {
        var generationB = IsGenerationB(wire);
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(pots);
        var seen = new HashSet<long>();
        var payload = new JsonObject { ["cmd"] = Int(XiToWire.Finish) };
        if (last is not null)
        {
            ArgumentNullException.ThrowIfNull(last.Result);
            seen.Add(last.Result.PlayerId);
            var row = MoveOf(new XiToMove(last.Result.PlayerId, last.Status, last.StreetBet, last.Result.Chips));
            Result(row, last.Result, generationB);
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
            Result(row, other, generationB);
            rows.Add(row);
        }

        if (seen.Count is < XiToWire.MinimumPlayers or > XiToWire.MaximumPlayers)
        {
            throw new ArgumentException($"A round ends with {XiToWire.MinimumPlayers} to {XiToWire.MaximumPlayers} seats dealt in.", nameof(others));
        }

        if (pots.Count is 0 or > XiToWire.MaximumPlayers)
        {
            throw new ArgumentException("A round ends with one pot or more, one for each level a seat still in stopped at at the most.", nameof(pots));
        }

        var list = new JsonArray();
        var firstId = FirstPotId(generationB);
        for (var i = 0; i < pots.Count; i++)
        {
            var pot = pots[i];
            if (!seen.Contains(pot.WinnerId))
            {
                throw new ArgumentException("A pot goes to a seat dealt in.", nameof(pots));
            }

            list.Add(new JsonObject
            {
                ["id"] = Int(firstId + i),
                ["m"] = Int(Amount(pot.Amount, minimum: 1, nameof(pots))),
                ["uid"] = TableWire.Uid(pot.WinnerId),
            });
        }

        payload["ps"] = rows;
        payload["pots"] = list;
        return Extension(payload);
    }

    /// <summary>
    /// 202 of a Xì Tố table for a page that does not resume a round (XMM:87-129): the table's plain snapshot with Xì Tố's
    /// state (<c>gS</c> 1 waiting, 4 playing), the buy-in's bounds (<c>mMBI</c>, <c>MMBI</c>) and its own rows. While a round
    /// is played, <paramref name="round"/> says what this page may be told of it — every seat dealt in, none other, each
    /// with its cards face up only — and the frame adds <c>mb</c> and <c>pots</c>.
    /// </summary>
    /// <param name="leastBuyIn"><c>mMBI</c>: the least a sitting with no chips buys. Above 0.</param>
    /// <param name="mostBuyIn"><c>MMBI</c>: the most a sitting holds after a buy-in. At least <paramref name="leastBuyIn"/>.</param>
    /// <param name="round">The round as the table shows it: null exactly when no round is played.</param>
    public static JsonArray Snapshot(TableSnapshot table, long leastBuyIn, long mostBuyIn, XiToRoundOnTable? round) =>
        Snapshot(table, leastBuyIn, mostBuyIn, round, resume: null);

    /// <summary>
    /// 202 with <c>re: 1</c> for ONE seat that comes back to its round (XMM:117-125 → XFS:588-668): the rows as in a snapshot
    /// of a round, and in the receiver's own row its own cards (<c>cs</c>: its hole card first once it chose, then its cards
    /// face up) with its hole card named (<c>fc</c>) — no other row carries either; <c>rmT</c> is what is left of the bar of
    /// the seat in turn (<c>pS</c> 6), 0 when nobody is.
    /// </summary>
    public static JsonArray ResumeSnapshot(TableSnapshot table, long leastBuyIn, long mostBuyIn, XiToRoundOnTable round, XiToResume resume)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(resume);
        return Snapshot(table, leastBuyIn, mostBuyIn, round, resume);
    }

    /// <summary>
    /// 202 for a seat that only WATCHES the running round (the owner, 2026-11-02; docs/HOP-DONG-XI-TO.md §3.2): the snapshot
    /// of a round as it stands — every seat dealt in with its street bet (<c>cb</c>), chips left (<c>m</c>), last action or 6
    /// for the seat in turn (<c>pS</c>), its cards face up (<c>cs</c>, XFS:647-656: the page draws them from the second slot,
    /// the hole card a back); the street's bet (<c>mb</c>), the pots so far (<c>pots</c>) — and <c>rmT</c>, what is left of
    /// the bar of the seat in turn (XMM:89). No <c>re</c>, no <c>fc</c> (a page reads it for its own row only): no hole card.
    /// </summary>
    public static JsonArray WatchSnapshot(TableSnapshot table, long leastBuyIn, long mostBuyIn, XiToRoundOnTable round, long turnMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (turnMilliseconds is < 0 or > XiToWire.TurnBarMilliseconds)
        {
            throw new ArgumentOutOfRangeException(nameof(turnMilliseconds), turnMilliseconds, "A bar of 20 s at the most.");
        }

        var frame = Snapshot(table, leastBuyIn, mostBuyIn, round, resume: null);
        ((JsonObject)frame[1]!)["rmT"] = Int(turnMilliseconds);
        return frame;
    }

    private static JsonArray Snapshot(TableSnapshot table, long leastBuyIn, long mostBuyIn, XiToRoundOnTable? round, XiToResume? resume)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (leastBuyIn <= 0 || mostBuyIn < leastBuyIn || mostBuyIn > MaxSafeAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(mostBuyIn), "A buy-in's least is above 0 and its most at least that.");
        }

        if ((round is null) != (table.Phase == TablePhase.Waiting))
        {
            throw new ArgumentException("A snapshot shows a round exactly while one is played.", nameof(round));
        }

        var inRound = new Dictionary<long, XiToSeatInRound>();
        if (round is not null)
        {
            ArgumentNullException.ThrowIfNull(round.Seats);
            ArgumentNullException.ThrowIfNull(round.Pots);
            foreach (var seat in round.Seats)
            {
                ArgumentNullException.ThrowIfNull(seat);
                ArgumentNullException.ThrowIfNull(seat.UpCards);
                if (!inRound.TryAdd(seat.PlayerId, seat) || seat.StreetBet > round.MaxBet || seat.UpCards.Count > XiToWire.MostFaceUp)
                {
                    throw new ArgumentException("A seat of the round is told once, with a bet within the street's and four cards face up at the most.", nameof(round));
                }
            }

            if (!table.Players.Where(player => player.Dealt).Select(player => player.PlayerId).Order().SequenceEqual(inRound.Keys.Order())
                || inRound.Values.Count(seat => seat.Status == XiToSeatStatus.ToAct) > 1)
            {
                throw new ArgumentException("The round's seats are the seats dealt in, one of them in turn at the most.", nameof(round));
            }
        }

        if (resume is not null)
        {
            ArgumentNullException.ThrowIfNull(resume.Cards);
            var chose = resume.Hole is { } hole && resume.Cards.Count > 0 && resume.Cards[0] == hole;
            if (!inRound.ContainsKey(resume.PlayerId)
                || resume.Cards.Count is < XiToWire.DealtFirst or > XiToWire.HandSize
                || (resume.Hole is null ? resume.Cards.Count != XiToWire.DealtFirst : !chose)
                || resume.TurnMilliseconds is < 0 or > XiToWire.TurnBarMilliseconds)
            {
                throw new ArgumentException("A seat resumes a round it was dealt into, with its own cards — its hole card first once it chose — and a bar of 20 s at the most.", nameof(resume));
            }
        }

        var generationB = IsGenerationB(table.Wire);
        var rows = new JsonArray();
        foreach (var player in table.Players)
        {
            rows.Add(SeatRow(player, inRound.GetValueOrDefault(player.PlayerId), player.PlayerId == resume?.PlayerId ? resume : null, generationB, playing: round is not null));
        }

        var extras = new JsonObject
        {
            ["mMBI"] = Int(leastBuyIn),
            ["MMBI"] = Int(mostBuyIn),
            ["ps"] = rows,
        };
        if (round is not null)
        {
            extras["mb"] = Int(Amount(round.MaxBet, minimum: 0, nameof(round)));
            extras["pots"] = Pots(round.Pots, nameof(round), FirstPotId(generationB));
        }

        if (resume is not null)
        {
            extras["rmT"] = Int(resume.TurnMilliseconds);
            extras["re"] = Int(1);
        }

        return TableFrames.Snapshot(table, round is null ? XiToWire.WaitingState : XiToWire.PlayingState, extras);
    }

    // A row of ps (XMM:92-113; PPV:140-156): m the chips — left after the bets, in a round —, rM the main balance and the
    // chips together, As an OBJECT the page hangs rM on (XMM:109), pi dealt into the round, pS / cb its state in the street,
    // cs its cards face up — or, in the receiver's own row when it resumes, its own cards and fc its hole card. On the
    // generation-B wire a as "", and while a round is played cs on every row — [] with no card — and, on the receiver's own row
    // before it chose, fc -1 (XiToController.ts:263-266, :1579, :1637 at Go88).
    private static JsonObject SeatRow(TableSeat player, XiToSeatInRound? inRound, XiToResume? own, bool generationB, bool playing)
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
            ["pS"] = Int((long)(inRound?.Status ?? XiToSeatStatus.None)),
            ["cb"] = Int(inRound is null ? 0 : Amount(inRound.StreetBet, minimum: 0, nameof(inRound))),
            ["pi"] = inRound is not null,
        };
        if (own is not null)
        {
            row["cs"] = Cards(own.Cards, nameof(own));
            if (own.Hole is { } hole)
            {
                row["fc"] = Int(hole);
            }
            else if (generationB)
            {
                row["fc"] = Int(NotChosen);
            }
        }
        else if (inRound is { UpCards.Count: > 0 })
        {
            row["cs"] = Cards(inRound.UpCards, nameof(inRound));
        }
        else if (generationB && playing)
        {
            row["cs"] = new JsonArray();
        }

        return row;
    }

    // fP of an 803, and the head of fP of an 804.
    private static JsonObject MoveOf(XiToMove move)
    {
        if (move.Status is < XiToSeatStatus.Fold or > XiToSeatStatus.AllIn)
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

    // The rest of a result row (BBG:1100-1189): mX — and on the generation-B wire iw, mX above 0 —, rM, and — for a hand made
    // public — rh and cs, the hole card first.
    private static void Result(JsonObject row, XiToSeatResult result, bool generationB)
    {
        row["mX"] = Int(Math.Abs(result.Net) <= MaxSafeAmount ? result.Net : throw new ArgumentOutOfRangeException(nameof(result), result.Net, "mX is an integer a JavaScript number holds."));
        if (generationB)
        {
            row["iw"] = result.Net > 0;
        }

        row["rM"] = Int(Amount(result.RealMoney, minimum: 0, nameof(result)));
        if (result.Shown is { } shown)
        {
            ArgumentNullException.ThrowIfNull(shown.Cards);
            if (shown.Label is < 0 or > XiToWire.HighestLabel || shown.Cards.Count != XiToWire.HandSize)
            {
                throw new ArgumentException($"A shown hand is {XiToWire.HandSize} cards with a label from 0 to {XiToWire.HighestLabel}.", nameof(result));
            }

            row["rh"] = Int(generationB && shown.Label == XiToWire.HighestLabel ? GenerationBHighestLabel : shown.Label);
            row["cs"] = Cards(shown.Cards, nameof(result));
        }
    }

    private static JsonObject Revealed(XiToRevealedCard revealed, HashSet<long> seen, string name)
    {
        if (!seen.Add(revealed.PlayerId) || !XiToWire.IsCard(revealed.Card))
        {
            throw new ArgumentException("Each seat turns up one card of the game, once.", name);
        }

        return new JsonObject { ["uid"] = TableWire.Uid(revealed.PlayerId), ["cs"] = Int(revealed.Card) };
    }

    private static JsonArray Pots(IReadOnlyList<long> amounts, string name, int firstId)
    {
        var list = new JsonArray();
        for (var i = 0; i < amounts.Count; i++)
        {
            list.Add(new JsonObject { ["id"] = Int(firstId + i), ["m"] = Int(Amount(amounts[i], minimum: 1, name)) });
        }

        return list;
    }

    // The id of the first pot: Sunwin's page reads the pots by their place, the generation-B page by id − 1.
    private static int FirstPotId(bool generationB) => generationB ? 1 : 0;

    private static bool IsGenerationB(TableWireKind wire) => wire switch
    {
        TableWireKind.Sunwin => false,
        TableWireKind.GenerationB => true,
        _ => throw new ArgumentOutOfRangeException(nameof(wire), wire, "A table is told on Sunwin's wire or the generation-B wire."),
    };

    // fP of the generation-B wire where no move is to tell: a row of nobody, which its page finds no seat for.
    private static JsonObject Nobody() => new() { ["uid"] = "" };

    private static JsonObject Player(long playerId) => new() { ["uid"] = TableWire.Uid(playerId) };

    private static JsonArray Players(IReadOnlyList<long> playerIds)
    {
        if (playerIds.Count is < XiToWire.MinimumPlayers or > XiToWire.MaximumPlayers || playerIds.Distinct().Count() != playerIds.Count)
        {
            throw new ArgumentException($"{XiToWire.MinimumPlayers} to {XiToWire.MaximumPlayers} players are dealt in, each once.", nameof(playerIds));
        }

        var list = new JsonArray();
        foreach (var playerId in playerIds)
        {
            list.Add(TableWire.Uid(playerId));
        }

        return list;
    }

    private static JsonArray Cards(IReadOnlyList<int> codes, string name)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var cards = new JsonArray();
        var seen = 0UL;
        foreach (var code in codes)
        {
            if (!XiToWire.IsCard(code) || (seen & (1UL << code)) != 0)
            {
                throw new ArgumentOutOfRangeException(name, code, "A card is a code of the game's 32, once.");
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

/// <summary><c>fP</c> of an 803: a seat's move as the client applies it (XMM:166-172).</summary>
/// <param name="Status"><c>pS</c>: 1 fold, 2 call, 3 check, 4 raise, 5 all in.</param>
/// <param name="StreetBet"><c>cb</c>: the seat's bet in the street being played now — the ante in the first.</param>
/// <param name="Chips"><c>m</c>: the seat's chips left on the table.</param>
public sealed record XiToMove(long PlayerId, XiToSeatStatus Status, long StreetBet, long Chips);

/// <summary>A row of an 802, or its <c>tP</c>: the one card a seat turned up, as a code.</summary>
public sealed record XiToRevealedCard(long PlayerId, int Card);

/// <summary>A row of an 803 that deals a street: every card the seat has face up, and its chips left.</summary>
public sealed record XiToUpCards(long PlayerId, IReadOnlyList<int> UpCards, long Chips);

/// <summary>A seat's result row in an 804 (BBG:1100-1189).</summary>
/// <param name="Chips"><c>m</c>: the seat's chips after the settlement.</param>
/// <param name="RealMoney"><c>rM</c>: the player's main balance plus its chips.</param>
/// <param name="Net"><c>mX</c>: what the round gave (+) or took (−); above 0 the client plays the win.</param>
/// <param name="Shown">The hand, when the round's end made it public; null for a seat that folded or won alone.</param>
public sealed record XiToSeatResult(long PlayerId, long Chips, long RealMoney, long Net, XiToShownHand? Shown);

/// <summary>A hand made public at the end: <c>rh</c> its label, <c>cs</c> its five cards — the hole card first, then the cards face up in the order they came.</summary>
public sealed record XiToShownHand(int Label, IReadOnlyList<int> Cards);

/// <summary><c>fP</c> of an 804: the move that ended the round, and its seat's result.</summary>
/// <param name="Status"><c>pS</c> of the move.</param>
/// <param name="StreetBet"><c>cb</c>: the seat's bet in the street the round ended in.</param>
public sealed record XiToLastMove(XiToSeatStatus Status, long StreetBet, XiToSeatResult Result);

/// <summary>A pot of an 804: all that is in it and who takes it. Its <c>id</c> is its place in the list, the main pot 0.</summary>
public sealed record XiToPot(long Amount, long WinnerId);

/// <summary>A round as a 202 shows it (XMM:113-125): the street's bet (<c>mb</c>), the pots of the streets over, and every seat dealt in.</summary>
public sealed record XiToRoundOnTable(long MaxBet, IReadOnlyList<XiToSeatInRound> Seats, IReadOnlyList<long> Pots);

/// <summary>A seat dealt into the round, in a 202: what anybody at the table may know of it.</summary>
/// <param name="Status"><c>pS</c>: its last action in the street, or 6 for the seat in turn (PPV:155).</param>
/// <param name="StreetBet"><c>cb</c>: its bet in the street being played.</param>
/// <param name="ChipsLeft"><c>m</c>: its chips left after its bets.</param>
/// <param name="UpCards"><c>cs</c> of its row: its cards face up, none before the cards are turned.</param>
public sealed record XiToSeatInRound(long PlayerId, XiToSeatStatus Status, long StreetBet, long ChipsLeft, IReadOnlyList<int> UpCards);

/// <summary>What a 202 with <c>re: 1</c> adds for the seat that resumes.</summary>
/// <param name="Cards">Its own cards dealt so far: the two first while it has not chosen; else its hole card first, then its cards face up.</param>
/// <param name="Hole"><c>fc</c>: its hole card once it chose; null before.</param>
/// <param name="TurnMilliseconds">What is left of the bar of the seat in turn.</param>
public sealed record XiToResume(long PlayerId, IReadOnlyList<int> Cards, int? Hole, long TurnMilliseconds);
