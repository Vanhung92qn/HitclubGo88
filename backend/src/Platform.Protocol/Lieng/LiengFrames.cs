using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.Lieng;

/// <summary>
/// Liêng's frames of a round, each spelled exactly as the client reads it. Contract: docs/HOP-DONG-LIENG.md §7. Client
/// sources: LMM = Client/assets/lieng/_restored_scripts/r000/AloneLiengMessageManager.ts, LFS = …/AloneLiengFullScreenGameView.ts,
/// BBG = Client/assets/poker/_restored_scripts/r000/AlonePokerFullScreenGameView.ts (class BaseBettingGame). Every name is
/// written out — no naming policy: <c>tP</c>, <c>fP</c>, <c>cb</c>, <c>mb</c>, <c>mX</c>, <c>rM</c>, <c>rh</c> are case-exact.
/// </summary>
/// <remarks>
/// <para>HIDDEN CARDS. A frame here has room for ONE hand at most: 700 is the receiver's own hand (or none), 709 the cards a
/// seat turned up itself, and a result row carries cards only as a <see cref="LiengShownHand"/> — given for the seats whose
/// hands the round's end made public and for no other. This assembly references no project and cannot see the rules: whose
/// hand a 700 is, and which hands are public at the end, is decided where the frame is made (the game, from ONE seat's view
/// and from the rules' outcome) and sent (the table: a seat's frame to that seat's socket only).</para>
/// <para>MONEY. The client computes nothing but the ante at the deal (LFS:79-84): <c>m</c> is a seat's chips, <c>cb</c> what
/// it has in the round, <c>mb</c> the table's bet, <c>mX</c> its net of the round, <c>rM</c> its main balance plus its chips
/// (docs/HOP-DONG-LIENG.md §9) — each an absolute number, never a difference. A 702 goes once the settlement is committed and
/// says what it wrote. Every amount is an integer a JavaScript number holds exactly.</para>
/// <para>Cards go on the wire in the order given: the client shows a hand as it arrives.</para>
/// <para>THE GENERATION-B WIRE (Hitclub, Go88: <see cref="TableWireKind.GenerationB"/>; docs/cong/go88/HOP-DONG-LIENG.md §4-§9). Its page
/// reads unchecked what Sunwin's never needed: a 700's <c>ps</c> (LiengController.ts:629 at Go88), a 202 row's <c>cs</c> (:449) and a 702's
/// <c>fP</c> (:950). So its 700 adds <c>ps</c>, a row <c>{uid, pi:true}</c> for each seat of <c>lpi</c> and nothing that moves chips; every
/// 202 row without cards has <c>cs:[]</c>, and <c>re</c> is <c>true</c> (<see cref="TableFrames.ResumeMark"/>); every 702 has <c>fP</c> —
/// a round nobody bet in names the first seat of <c>lpi</c> — and every result row says whether its seat won (<c>iw</c>, its net above
/// 0). A round nobody bet in is also told a bare 701 (<see cref="NobodyBets"/>), the page's signal to turn its own cards up. A row's
/// <c>a</c> is "", as on the generation-B frames of the table (its page draws its own avatar). The pots count from 0, as Sunwin's: the
/// page reads no <c>id</c> (:996). Every other byte is Sunwin's; the overloads without a wire are Sunwin's.</para>
/// </remarks>
public static class LiengFrames
{
    private const long MaxSafeAmount = 9_007_199_254_740_991;

    /// <summary>
    /// 700, the deal, to ONE receiver (LMM:150-152; BBG:982-1064): <c>cs</c> its three cards — none for a seat not dealt in,
    /// which then watches —, <c>lpi</c> every player dealt in: the client gives each of them three card backs and takes the
    /// ante off their chips itself. A 700 that finds the client playing makes it reconnect (LMM:151).
    /// </summary>
    public static JsonArray Deal(IReadOnlyList<int> hand, IReadOnlyList<long> dealtPlayerIds) =>
        Deal(hand, dealtPlayerIds, TableWireKind.Sunwin);

    /// <summary>
    /// 700 as <paramref name="wire"/> spells it: on the generation-B wire <c>ps</c> is a row <c>{uid, pi:true}</c> for each player of
    /// <c>lpi</c>, in its order — with no <c>cb</c>, so its page still takes the ante off each seat's chips itself, and no <c>pS</c>
    /// (docs/cong/go88/HOP-DONG-LIENG.md §6). No card is in it.
    /// </summary>
    public static JsonArray Deal(IReadOnlyList<int> hand, IReadOnlyList<long> dealtPlayerIds, TableWireKind wire)
    {
        var generationB = IsGenerationB(wire);
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(dealtPlayerIds);
        if (hand.Count is not (0 or LiengWire.HandSize))
        {
            throw new ArgumentException($"A dealt hand is {LiengWire.HandSize} cards, or none for a seat not dealt in.", nameof(hand));
        }

        var payload = new JsonObject
        {
            ["cmd"] = Int(LiengWire.Deal),
            ["cs"] = Cards(hand),
            ["lpi"] = Players(dealtPlayerIds),
        };
        if (generationB)
        {
            var rows = new JsonArray();
            foreach (var playerId in dealtPlayerIds)
            {
                rows.Add(new JsonObject { ["uid"] = TableWire.Uid(playerId), ["pi"] = true });
            }

            payload["ps"] = rows;
        }

        return Extension(payload);
    }

    /// <summary>
    /// 701 WITHOUT <c>fP</c>: the squeeze is over — the client turns its own cards up — and <c>tP.uid</c> bets first (LMM:164).
    /// </summary>
    public static JsonArray BettingOpened(long firstPlayerId) =>
        Extension(new JsonObject { ["cmd"] = Int(LiengWire.Turn), ["tP"] = Player(firstPlayerId) });

    /// <summary>
    /// 701 with neither <c>fP</c> nor <c>tP</c>, of the GENERATION-B wire only, told right before the 702 of a round nobody could bet in
    /// (docs/cong/go88/HOP-DONG-LIENG.md §9, L-L3): its page turns its own cards up on a 701 without <c>fP</c> (LiengController.ts:897-900
    /// at Go88) and starts no bar without <c>tP</c> (:824) — without it the cards stay down through the result. Sunwin's page turns them
    /// at its 702, and its wire never has this frame.
    /// </summary>
    public static JsonArray NobodyBets() => Extension(new JsonObject { ["cmd"] = Int(LiengWire.Turn) });

    /// <summary>
    /// 701 with <c>fP</c>: a seat acted and the round goes on (LMM:153-163). <c>fP</c> is the move as the client applies it —
    /// <c>pS</c> what it did, <c>cb</c> its whole bet now, <c>m</c> its chips left —, <c>tP.uid</c> who acts next, <c>mb</c> the
    /// table's bet. The server never echoes 704 / 705 / 706 / 710: this frame is the answer to every one of them.
    /// </summary>
    public static JsonArray Acted(LiengMove move, long nextPlayerId, long maxBet)
    {
        ArgumentNullException.ThrowIfNull(move);
        if (maxBet < move.Bet)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBet), maxBet, "The table's bet is at least the bet of the seat that acted.");
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(LiengWire.Turn),
            ["fP"] = MoveOf(move),
            ["tP"] = Player(nextPlayerId),
            ["mb"] = Int(Amount(maxBet, minimum: 1, nameof(maxBet))),
        });
    }

    /// <summary>709 to everybody, the seat that showed included: <c>uid</c> turned <c>cs</c> face up (LFS:548-569).</summary>
    public static JsonArray Shown(long playerId, IReadOnlyList<int> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (cards.Count is 0 or > LiengWire.MostShown)
        {
            throw new ArgumentException($"A show is one or {LiengWire.MostShown} cards.", nameof(cards));
        }

        return Extension(new JsonObject { ["cmd"] = Int(LiengWire.Show), ["uid"] = TableWire.Uid(playerId), ["cs"] = Cards(cards) });
    }

    /// <summary>
    /// 702, the end of a round (LMM:165-173; BBG:1065-1193). <c>fP</c> is the move that ended it AND its seat's result row;
    /// <c>ps</c> a row for every OTHER seat dealt in — the client handles <c>ps</c> and then <c>fP</c>, so a seat in both would
    /// be shown twice; no <c>fP</c> when the round ended with no move (nobody could bet). <c>pots</c>: each pot, its amount
    /// and who takes it — the client sends the pot's chips to that seat (LFS:140-198).
    /// </summary>
    public static JsonArray Finished(LiengLastMove? last, IReadOnlyList<LiengSeatResult> others, IReadOnlyList<LiengPot> pots) =>
        Finished(last, others, pots, TableWireKind.Sunwin);

    /// <summary>
    /// 702 as <paramref name="wire"/> spells it. On the generation-B wire <c>fP</c> is never left out — its page reads <c>fP.uid</c>
    /// unchecked (LiengController.ts:950 at Go88), so the game names a seat even when nobody bet (the first of <c>lpi</c>, L-L2) — and
    /// every result row, <c>fP</c>'s included, says whether its seat won (<c>iw</c>, its net above 0; docs/cong/go88/HOP-DONG-LIENG.md §9).
    /// </summary>
    public static JsonArray Finished(LiengLastMove? last, IReadOnlyList<LiengSeatResult> others, IReadOnlyList<LiengPot> pots, TableWireKind wire)
    {
        var generationB = IsGenerationB(wire);
        if (generationB && last is null)
        {
            throw new ArgumentNullException(nameof(last), "A 702 of the generation-B wire always has fP: its page reads fP.uid unchecked.");
        }

        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(pots);
        var seen = new HashSet<long>();
        var payload = new JsonObject { ["cmd"] = Int(LiengWire.Finish) };
        if (last is not null)
        {
            ArgumentNullException.ThrowIfNull(last.Result);
            seen.Add(last.Result.PlayerId);
            var row = MoveOf(new LiengMove(last.Result.PlayerId, last.Status, last.Bet, last.Result.Chips));
            Result(row, last.Result, generationB);
            payload["fP"] = row;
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

        if (seen.Count is < LiengWire.MinimumPlayers or > LiengWire.MaximumPlayers)
        {
            throw new ArgumentException($"A round ends with {LiengWire.MinimumPlayers} to {LiengWire.MaximumPlayers} seats dealt in.", nameof(others));
        }

        if (pots.Count is 0 or > LiengWire.MaximumPlayers)
        {
            throw new ArgumentException("A round ends with one pot or more, one for each level a seat still in stopped at at the most.", nameof(pots));
        }

        var list = new JsonArray();
        for (var i = 0; i < pots.Count; i++)
        {
            var pot = pots[i];
            if (!seen.Contains(pot.WinnerId))
            {
                throw new ArgumentException("A pot goes to a seat dealt in.", nameof(pots));
            }

            list.Add(new JsonObject
            {
                ["id"] = Int(i),
                ["m"] = Int(Amount(pot.Amount, minimum: 1, nameof(pots))),
                ["uid"] = TableWire.Uid(pot.WinnerId),
            });
        }

        payload["ps"] = rows;
        payload["pots"] = list;
        return Extension(payload);
    }

    /// <summary>
    /// 202 of a Liêng table for a page that does not resume a round (LMM:88-131): the table's plain snapshot with Liêng's
    /// state (<c>gS</c> 1 waiting, 4 playing), the buy-in's bounds (<c>mMBI</c>, <c>MMBI</c>) and its own rows. While a round
    /// is played, <paramref name="round"/> says what this page may be told of it — every seat dealt in, none other — and
    /// the frame adds <c>mb</c> and <c>pots</c> (none are gathered before the end: a 701 carries none).
    /// </summary>
    /// <param name="leastBuyIn"><c>mMBI</c>: the least a sitting with no chips buys. Above 0.</param>
    /// <param name="mostBuyIn"><c>MMBI</c>: the most a sitting holds after a buy-in. At least <paramref name="leastBuyIn"/>.</param>
    /// <param name="round">The round as the table shows it: null exactly when no round is played.</param>
    public static JsonArray Snapshot(TableSnapshot table, long leastBuyIn, long mostBuyIn, LiengRoundOnTable? round) =>
        Snapshot(table, leastBuyIn, mostBuyIn, round, resume: null);

    /// <summary>
    /// 202 with <c>re: 1</c> for ONE seat that comes back to its round (LMM:117-127): the rows as in a snapshot of a round,
    /// and in the receiver's own row its three cards (<c>cs</c>) — no other row carries any; <c>rmT</c> is what is left of
    /// the bar of the seat in turn (<c>pS</c> 6), 0 when nobody is.
    /// </summary>
    public static JsonArray ResumeSnapshot(TableSnapshot table, long leastBuyIn, long mostBuyIn, LiengRoundOnTable round, LiengResume resume)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(resume);
        return Snapshot(table, leastBuyIn, mostBuyIn, round, resume);
    }

    /// <summary>
    /// 202 for a seat that only WATCHES the running round (the owner, 2026-11-02; docs/HOP-DONG-LIENG.md §4): the snapshot of
    /// a round as it stands — every seat dealt in with its bet (<c>cb</c>), chips left (<c>m</c>), last action or 6 for the
    /// seat in turn (<c>pS</c>), the cards it turned up (<c>fc</c>); the table's bet (<c>mb</c>) — and <c>rmT</c>, what is left
    /// of the bar of the seat in turn (LMM:91; PPV:155). No <c>re</c>, no hand on any row: the page stays "viewing" and
    /// draws it all (LMM:113-127).
    /// </summary>
    public static JsonArray WatchSnapshot(TableSnapshot table, long leastBuyIn, long mostBuyIn, LiengRoundOnTable round, long turnMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (turnMilliseconds is < 0 or > LiengWire.TurnBarMilliseconds)
        {
            throw new ArgumentOutOfRangeException(nameof(turnMilliseconds), turnMilliseconds, "A bar of 20 s at the most.");
        }

        var frame = Snapshot(table, leastBuyIn, mostBuyIn, round, resume: null);
        ((JsonObject)frame[1]!)["rmT"] = Int(turnMilliseconds);
        return frame;
    }

    private static JsonArray Snapshot(TableSnapshot table, long leastBuyIn, long mostBuyIn, LiengRoundOnTable? round, LiengResume? resume)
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

        var inRound = new Dictionary<long, LiengSeatInRound>();
        if (round is not null)
        {
            ArgumentNullException.ThrowIfNull(round.Seats);
            foreach (var seat in round.Seats)
            {
                ArgumentNullException.ThrowIfNull(seat);
                ArgumentNullException.ThrowIfNull(seat.Shown);
                if (!inRound.TryAdd(seat.PlayerId, seat) || seat.Bet > round.MaxBet || seat.Shown.Count > LiengWire.MostShown)
                {
                    throw new ArgumentException("A seat of the round is told once, with a bet within the table's and two shown cards at the most.", nameof(round));
                }
            }

            if (!table.Players.Where(player => player.Dealt).Select(player => player.PlayerId).Order().SequenceEqual(inRound.Keys.Order())
                || inRound.Values.Count(seat => seat.Status == LiengSeatStatus.ToAct) > 1)
            {
                throw new ArgumentException("The round's seats are the seats dealt in, one of them in turn at the most.", nameof(round));
            }
        }

        if (resume is not null)
        {
            ArgumentNullException.ThrowIfNull(resume.Hand);
            if (!inRound.ContainsKey(resume.PlayerId) || resume.Hand.Count != LiengWire.HandSize
                || resume.TurnMilliseconds is < 0 or > LiengWire.TurnBarMilliseconds)
            {
                throw new ArgumentException("A seat resumes a round it was dealt into, with its three cards and a bar of 20 s at the most.", nameof(resume));
            }
        }

        var generationB = IsGenerationB(table.Wire);
        var rows = new JsonArray();
        foreach (var player in table.Players)
        {
            rows.Add(SeatRow(player, inRound.GetValueOrDefault(player.PlayerId), player.PlayerId == resume?.PlayerId ? resume.Hand : null, generationB));
        }

        var extras = new JsonObject
        {
            ["mMBI"] = Int(leastBuyIn),
            ["MMBI"] = Int(mostBuyIn),
            ["ps"] = rows,
        };
        if (round is not null)
        {
            extras["mb"] = Int(Amount(round.MaxBet, minimum: 1, nameof(round)));
            extras["pots"] = new JsonArray();
        }

        if (resume is not null)
        {
            extras["rmT"] = Int(resume.TurnMilliseconds);
            extras["re"] = TableFrames.ResumeMark(table);
        }

        return TableFrames.Snapshot(table, round is null ? LiengWire.WaitingState : LiengWire.PlayingState, extras);
    }

    // A row of ps (LMM:95-116; PPV:140-156): m the chips — left after the bet, in a round —, rM the main balance and the
    // chips together, As an OBJECT the page hangs rM on (LMM:112), pi dealt into the round, pS / cb / fc its state in it,
    // cs the receiver's own cards when it resumes — and on the generation-B wire cs:[] on every other row, whose page reads
    // the length of its own row's cs unchecked (LiengController.ts:449 at Go88), and a as "".
    private static JsonObject SeatRow(TableSeat player, LiengSeatInRound? inRound, IReadOnlyList<int>? hand, bool generationB)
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
            ["pS"] = Int((long)(inRound?.Status ?? LiengSeatStatus.None)),
            ["cb"] = Int(inRound is null ? 0 : Amount(inRound.Bet, minimum: 1, nameof(inRound))),
            ["pi"] = inRound is not null,
        };
        if (inRound is { Shown.Count: > 0 })
        {
            row["fc"] = Cards(inRound.Shown);
        }

        if (hand is not null)
        {
            row["cs"] = Cards(hand);
        }
        else if (generationB)
        {
            row["cs"] = new JsonArray();
        }

        return row;
    }

    // fP of a 701, and the head of fP of a 702.
    private static JsonObject MoveOf(LiengMove move)
    {
        if (move.Status is < LiengSeatStatus.Fold or > LiengSeatStatus.AllIn)
        {
            throw new ArgumentOutOfRangeException(nameof(move), move.Status, "A move's pS is 1 (fold) to 5 (all in).");
        }

        return new JsonObject
        {
            ["uid"] = TableWire.Uid(move.PlayerId),
            ["pS"] = Int((long)move.Status),
            ["cb"] = Int(Amount(move.Bet, minimum: 1, nameof(move))),
            ["m"] = Int(Amount(move.Chips, minimum: 0, nameof(move))),
        };
    }

    // The rest of a result row (BBG:1100-1189): mX — and on the generation-B wire iw, mX above 0 —, rM, and — for a hand made
    // public — rh and cs.
    private static void Result(JsonObject row, LiengSeatResult result, bool generationB)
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
            if (shown.Label is < 0 or > LiengWire.HighestLabel || shown.Cards.Count != LiengWire.HandSize)
            {
                throw new ArgumentException($"A shown hand is {LiengWire.HandSize} cards with a label from 0 to {LiengWire.HighestLabel}.", nameof(result));
            }

            row["rh"] = Int(shown.Label);
            row["cs"] = Cards(shown.Cards);
        }
    }

    private static bool IsGenerationB(TableWireKind wire) => wire switch
    {
        TableWireKind.Sunwin => false,
        TableWireKind.GenerationB => true,
        _ => throw new ArgumentOutOfRangeException(nameof(wire), wire, "A table is told on Sunwin's wire or on the generation-B wire."),
    };

    private static JsonObject Player(long playerId) => new() { ["uid"] = TableWire.Uid(playerId) };

    private static JsonArray Players(IReadOnlyList<long> playerIds)
    {
        if (playerIds.Count is < LiengWire.MinimumPlayers or > LiengWire.MaximumPlayers || playerIds.Distinct().Count() != playerIds.Count)
        {
            throw new ArgumentException($"{LiengWire.MinimumPlayers} to {LiengWire.MaximumPlayers} players are dealt in, each once.", nameof(playerIds));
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
            if (code is < 0 or >= LiengWire.DeckSize || (seen & (1UL << code)) != 0)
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

/// <summary><c>fP</c> of a 701: a seat's move as the client applies it (LMM:155-161).</summary>
/// <param name="Status"><c>pS</c>: 1 fold, 2 call, 3 check, 4 raise, 5 all in.</param>
/// <param name="Bet"><c>cb</c>: the seat's whole bet in the round now, the ante included.</param>
/// <param name="Chips"><c>m</c>: the seat's chips left on the table.</param>
public sealed record LiengMove(long PlayerId, LiengSeatStatus Status, long Bet, long Chips);

/// <summary>A seat's result row in a 702 (BBG:1100-1189).</summary>
/// <param name="Chips"><c>m</c>: the seat's chips after the settlement.</param>
/// <param name="RealMoney"><c>rM</c>: the player's main balance plus its chips (docs/HOP-DONG-LIENG.md §9.2).</param>
/// <param name="Net"><c>mX</c>: what the round gave (+) or took (−); above 0 the client plays the win.</param>
/// <param name="Shown">The hand, when the round's end made it public; null for a seat that folded or won alone.</param>
public sealed record LiengSeatResult(long PlayerId, long Chips, long RealMoney, long Net, LiengShownHand? Shown);

/// <summary>A hand made public at the end: <c>rh</c> its label, <c>cs</c> its three cards.</summary>
public sealed record LiengShownHand(int Label, IReadOnlyList<int> Cards);

/// <summary><c>fP</c> of a 702: the move that ended the round, and its seat's result.</summary>
/// <param name="Status"><c>pS</c> of the move.</param>
/// <param name="Bet"><c>cb</c>: the seat's whole bet in the round.</param>
public sealed record LiengLastMove(LiengSeatStatus Status, long Bet, LiengSeatResult Result);

/// <summary>A pot of a 702: its amount and who takes it. Its <c>id</c> is its place in the list, the main pot 0.</summary>
public sealed record LiengPot(long Amount, long WinnerId);

/// <summary>A round as a 202 shows it (LMM:113-127): the table's bet (<c>mb</c>) and every seat dealt in.</summary>
public sealed record LiengRoundOnTable(long MaxBet, IReadOnlyList<LiengSeatInRound> Seats);

/// <summary>A seat dealt into the round, in a 202: what anybody at the table may know of it.</summary>
/// <param name="Status"><c>pS</c>: its last action, or 6 for the seat in turn (PPV:155).</param>
/// <param name="Bet"><c>cb</c>: its whole bet in the round, the ante included.</param>
/// <param name="ChipsLeft"><c>m</c>: its chips left after that bet.</param>
/// <param name="Shown"><c>fc</c>: the cards it turned up for the table.</param>
public sealed record LiengSeatInRound(long PlayerId, LiengSeatStatus Status, long Bet, long ChipsLeft, IReadOnlyList<int> Shown);

/// <summary>What a 202 with <c>re: 1</c> adds for the seat that resumes: its own cards and what is left of the turn's bar.</summary>
public sealed record LiengResume(long PlayerId, IReadOnlyList<int> Hand, long TurnMilliseconds);
