using System.Globalization;
using System.Text.RegularExpressions;
using Games.XiDach;
using Npgsql;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Games.XiDach;

/// <summary>A round from its open to its end: the bets, the deal, the draws, the dealer's plan, the settlement, the void (docs/THIET-KE-XI-HOANG-GIA.md §6, M1–M8).</summary>
public sealed partial class XiDachRoundStore
{
    /// <summary>The strategy and clock of the rounds this code opens (<c>ck_xidach_round_rules</c>): a later version reads an older round by its own.</summary>
    public const short RulesVersion = 1;

    // ---------------------------------------------------------------------------------------------------------------------
    // Open
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens a round at the table: under the lease, the game open, someone seated and alive — at a solo table its owner — or the table
    /// that always plays; no live round, and the last one over. Its id, or null when any is not so. A public table's guests leave: this
    /// opening brings none (<see cref="OpenAsync(XiDachLease, long, Func{XiDachGuestSight, XiDachGuestPlan?}?, CancellationToken)"/>).
    /// </summary>
    public Task<long?> OpenAsync(XiDachLease lease, long tableId, CancellationToken cancellationToken) => OpenAsync(lease, tableId, null, cancellationToken);

    /// <summary>
    /// Opens a round at the table as <see cref="OpenAsync(XiDachLease, long, CancellationToken)"/> does; at a public table, once the round
    /// is in and in the same transaction, <paramref name="guests"/> is asked its plan from what the opening sees under the table's lock — and
    /// the guests are what it asks: those leaving go, those coming sit, the bets are written, shown from the betting's opening on — kept to
    /// at most <see cref="MostGuests"/>, a seat always free and none while no player sits (docs/THIET-KE-XI-HOANG-GIA.md §19.3, Q24). No
    /// planner, or no plan: the guests leave. A plan that fails, or guests the database refuses, roll the guests back: the round opens all
    /// the same — a guest never holds a player's round back (§19.5).
    /// </summary>
    public Task<long?> OpenAsync(XiDachLease lease, long tableId, Func<XiDachGuestSight, XiDachGuestPlan?>? guests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return PlainAsync(
            async (sql, token) =>
            {
                var table = (await LockTablesAsync(sql, [tableId], token).ConfigureAwait(false)).GetValueOrDefault(tableId);
                long? id = null;
                DateTimeOffset bettingAt = default;
                DateTimeOffset closesAt = default;
                await using (var insert = sql(
                    $"""
                    INSERT INTO game.xidach_round (game_id, table_id, gn, rules_version, solo, stake, main_most, side_least, side_most, opens_at, betting_at, closes_at)
                    SELECT t.game_id, t.id, nextval('game.xidach_round_gn'), {RulesVersion}, t.kind = 2, t.stake, t.main_most, t.side_least, t.side_most,
                           c.at, c.at + s.start, c.at + s.start + $4 * interval '1 millisecond'
                      FROM game.xidach_table AS t
                     CROSS JOIN (SELECT clock_timestamp() AS at) AS c
                     CROSS JOIN LATERAL (SELECT CASE WHEN t.kind = 2 THEN $5 ELSE $6 END * interval '1 millisecond' AS start) AS s
                     WHERE t.id = $3 AND t.game_id = {GameId} AND {HeldBy()} AND {GameSwitchStore.IsOpen("t.game_id")}
                       AND (t.always_on
                            OR EXISTS (SELECT 1 FROM game.xidach_seat AS st
                                        WHERE st.table_id = t.id AND st.left_at IS NULL AND st.last_seen_at > c.at - $7 * interval '1 millisecond'
                                          AND (t.kind = 1 OR st.player_id = t.owner_id)))
                       AND NOT EXISTS (SELECT 1 FROM game.xidach_round AS o WHERE o.table_id = t.id AND (o.status IN (1, 2, 3) OR o.ends_at > c.at))
                    RETURNING id, betting_at, closes_at
                    """))
                {
                    AddLease(insert, lease);
                    insert.Parameters.Add(Bigint(tableId));
                    insert.Parameters.Add(Bigint(Milliseconds(Variant.Timings.Betting)));
                    insert.Parameters.Add(Bigint(Milliseconds(Variant.Timings.Start(solo: true))));
                    insert.Parameters.Add(Bigint(Milliseconds(Variant.Timings.Start(solo: false))));
                    insert.Parameters.Add(Bigint(Milliseconds(SeatKept)));
                    await using var reader = await insert.ExecuteReaderAsync(token).ConfigureAwait(false);
                    if (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        id = reader.GetInt64(0);
                        bettingAt = reader.GetFieldValue<DateTimeOffset>(1);
                        closesAt = reader.GetFieldValue<DateTimeOffset>(2);
                    }
                }

                if (id is { } opened)
                {
                    if (table is { Solo: false })
                    {
                        await SeatGuestsAsync(sql, table, opened, bettingAt, closesAt, guests, token).ConfigureAwait(false);
                    }

                    await BumpOpenedAsync(sql, tableId, opened, token).ConfigureAwait(false);
                }

                return id;
            },
            cancellationToken);
    }

    /// <summary>
    /// "Ván mới" (<c>private-next-game</c>): the owner of a solo table opens its next round now, past what is left of the last one's end —
    /// the game open, the owner seated, no live round. Its id, or null.
    /// </summary>
    public Task<long?> OpenNextSoloAsync(long tableId, long playerId, CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                await LockTablesAsync(sql, [tableId], token).ConfigureAwait(false);
                await using var insert = sql(
                    $"""
                    INSERT INTO game.xidach_round (game_id, table_id, gn, rules_version, solo, stake, main_most, side_least, side_most, opens_at, betting_at, closes_at)
                    SELECT t.game_id, t.id, nextval('game.xidach_round_gn'), {RulesVersion}, true, t.stake, t.main_most, t.side_least, t.side_most,
                           c.at, c.at + $3 * interval '1 millisecond', c.at + ($3 + $4) * interval '1 millisecond'
                      FROM game.xidach_table AS t
                     CROSS JOIN (SELECT clock_timestamp() AS at) AS c
                     WHERE t.id = $1 AND t.game_id = {GameId} AND t.kind = 2 AND t.owner_id = $2 AND {GameSwitchStore.IsOpen("t.game_id")}
                       AND EXISTS (SELECT 1 FROM game.xidach_seat AS st WHERE st.table_id = t.id AND st.player_id = $2 AND st.left_at IS NULL)
                       AND NOT EXISTS (SELECT 1 FROM game.xidach_round AS o WHERE o.table_id = t.id AND o.status IN (1, 2, 3))
                    RETURNING id
                    """);
                insert.Parameters.Add(Bigint(tableId));
                insert.Parameters.Add(Bigint(playerId));
                insert.Parameters.Add(Bigint(Milliseconds(Variant.Timings.Start(solo: true))));
                insert.Parameters.Add(Bigint(Milliseconds(Variant.Timings.Betting)));
                var id = await insert.ExecuteScalarAsync(token).ConfigureAwait(false) as long?;
                if (id is { } opened)
                {
                    await BumpOpenedAsync(sql, tableId, opened, token).ConfigureAwait(false);
                }

                return id;
            },
            cancellationToken);

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets (M1–M3)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A bet request: the totals it asks, from the wallet into the round's escrow — all of them or none, one ledger transaction keyed
    /// by the client's command id. Under the round's betting, a seat at its table and <see cref="BetRules"/> (the double-loss reserve
    /// among them), checked in the request's order: the mains first, hand by hand, then the pairs, then the cross bets. A total taken
    /// already changes nothing (<see cref="XiDachAnswer.NothingNew"/>); the same command again is applied once.
    /// </summary>
    public async Task<XiDachAnswer> PlaceBetsAsync(XiDachBetOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (Canonical(order) is not { } asks)
        {
            return XiDachAnswer.Refused(XiDachRefusal.BadRequest);
        }

        var main = await MainOfAsync(order.PlayerId, cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.XiDachRoundEscrow, order.RoundId, cancellationToken).ConfigureAwait(false);
        var round = order.RoundId.ToString(CultureInfo.InvariantCulture);
        var player = order.PlayerId.ToString(CultureInfo.InvariantCulture);
        var described = string.Join(';', asks.Select(Describe));
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"xd:bet:{round}:{player}:{order.CommandId}"),
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.XiDachRound, order.RoundId),
                    $"xidach bet round {round} player {player} table {order.TableId} asks {described}",
                    [main, escrow],
                    async (context, balances, token) =>
                    {
                        Sql sql = context.CreateCommand;
                        var table = await LockRoundTableAsync(sql, order.RoundId, token).ConfigureAwait(false);
                        if (table is null || table.Id != order.TableId)
                        {
                            throw new RefusedException(XiDachAnswer.Refused(XiDachRefusal.WrongPhase));
                        }

                        // A command the player's client sent for another round (docs/cong/THIET-KE-XI-DACH-DOI-B.md §4 T1, §8.8): the gen-B
                        // client resends a bet with its command id up to 99 times (game-network.js:270-347), a reconnect included, and its
                        // bet carries no round (GS:585-617) — one resent late, into the next round's betting, would stake its whole TOTAL
                        // again under a new key. The ledger answers a repeat of THIS round's command itself (the same key); here it is refused
                        // and nothing is written. Every version: a Hoàng Gia command id is a fresh one each command, so it never matches.
                        if (await CommandBetElsewhereAsync(sql, order.PlayerId, order.CommandId, order.RoundId, token).ConfigureAwait(false))
                        {
                            throw new RefusedException(XiDachAnswer.Refused(XiDachRefusal.WrongPhase));
                        }

                        var (seen, clock) = await ReadRoundAsync(sql, order.RoundId, token).ConfigureAwait(false);
                        if (seen is not { Status: XiDachRoundStatus.Betting } || clock < seen.BettingAt || clock >= seen.ClosesAt)
                        {
                            throw new RefusedException(XiDachAnswer.Refused(XiDachRefusal.WrongPhase));
                        }

                        if (await ReadSeatTableAsync(sql, order.PlayerId, token).ConfigureAwait(false) != table.Id)
                        {
                            throw new RefusedException(XiDachAnswer.Refused(XiDachRefusal.NotSeated));
                        }

                        var staked = seen.Positions.Sum(p => p.Stake);
                        if (balances[escrow] != staked)
                        {
                            throw new XiDachEscrowMismatchException(order.RoundId, $"the escrow holds {balances[escrow]} for {staked} staked");
                        }

                        var crossing = asks.Any(ask => ask.Gate == BetGate.Cross);
                        var seated = crossing ? await ReadSeatedAsync(sql, table.Id, token).ConfigureAwait(false) : [];
                        var guests = crossing ? (await ReadGuestsAsync(sql, table.Id, token).ConfigureAwait(false)).Select(guest => guest.PlayerId).ToHashSet() : [];
                        var stakes = seen.StakesOf(order.PlayerId);
                        var wallet = balances[main];
                        var taken = new List<(BetAsk Ask, long Delta)>();
                        foreach (var ask in asks)
                        {
                            // A cross bet's target: a player seated with a main bet, or a guest seated whose bet shows by now (§19.3) — never
                            // one whose bet the table does not show yet.
                            var targetHasMain = ask.Gate == BetGate.Cross
                                && ((seated.Contains(ask.Target) && seen.MainOn(new HandKey(ask.Target, 0)) > 0)
                                    || (guests.Contains(ask.Target) && seen.GuestBetOf(ask.Target) is { } shown && shown.ShownAt <= clock));
                            var verdict = BetRules.Admit(order.PlayerId, ask, stakes, seen.Limits, wallet, targetHasMain);
                            if (verdict.Refusal is { } rule)
                            {
                                throw new RefusedException(XiDachAnswer.RefusedBy(rule));
                            }

                            if (verdict.IsNoChange)
                            {
                                continue;
                            }

                            taken.Add((ask, verdict.Delta));
                            wallet -= verdict.Delta;
                            stakes = With(stakes, ask);
                        }

                        if (taken.Count == 0)
                        {
                            throw new UnchangedException();
                        }

                        var amount = taken.Sum(bet => bet.Delta);
                        await using (var position = sql(
                            """
                            INSERT INTO game.xidach_round_player (round_id, player_id, stake) VALUES ($1, $2, $3)
                            ON CONFLICT (round_id, player_id) DO UPDATE SET stake = xidach_round_player.stake + EXCLUDED.stake
                            """))
                        {
                            position.Parameters.Add(Bigint(order.RoundId));
                            position.Parameters.Add(Bigint(order.PlayerId));
                            position.Parameters.Add(Bigint(amount));
                            await position.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }

                        foreach (var (ask, delta) in taken)
                        {
                            await using var bet = sql(
                                """
                                INSERT INTO game.xidach_bet (round_id, player_id, login_id, command_id, hand_no, gate, target_id, total, amount)
                                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)
                                """);
                            bet.Parameters.Add(Bigint(order.RoundId));
                            bet.Parameters.Add(Bigint(order.PlayerId));
                            bet.Parameters.Add(Bigint(order.LoginId));
                            bet.Parameters.Add(Text(order.CommandId));
                            bet.Parameters.Add(Smallint((short)ask.HandNo));
                            bet.Parameters.Add(Smallint((short)ask.Gate));
                            bet.Parameters.Add(ask.Gate == BetGate.Cross ? Bigint(ask.Target) : new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint, Value = DBNull.Value });
                            bet.Parameters.Add(Bigint(ask.Total));
                            bet.Parameters.Add(Bigint(delta));
                            await bet.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }

                        await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                        return [new Posting(main, -amount), new Posting(escrow, amount)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return XiDachAnswer.Done;
        }
        catch (RefusedException refused)
        {
            return refused.Answer;
        }
        catch (UnchangedException)
        {
            return XiDachAnswer.NothingNew;
        }
    }

    /// <summary>Whether a bet of the player under <paramref name="commandId"/> stands in a round other than <paramref name="roundId"/> (V721's index).</summary>
    private static async Task<bool> CommandBetElsewhereAsync(Sql sql, long playerId, string commandId, long roundId, CancellationToken cancellationToken)
    {
        await using var read = sql(
            "SELECT EXISTS (SELECT 1 FROM game.xidach_bet WHERE player_id = $1 AND command_id = $2 AND round_id <> $3)");
        read.Parameters.Add(Bigint(playerId));
        read.Parameters.Add(Text(commandId));
        read.Parameters.Add(Bigint(roundId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>
    /// "Bắt đầu" (<c>confirm-bet</c>) at a solo table: its owner, with a main stake on the middle hand, ends the betting now; the driver
    /// deals at its next turn.
    /// </summary>
    public Task<XiDachAnswer> ConfirmBetsAsync(long roundId, long playerId, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                var table = await LockRoundTableAsync(sql, roundId, token).ConfigureAwait(false);
                if (table is not { Solo: true } || table.OwnerId != playerId)
                {
                    return XiDachAnswer.Refused(XiDachRefusal.BadRequest);
                }

                var (round, clock) = await ReadRoundAsync(sql, roundId, token).ConfigureAwait(false);
                if (round is not { Status: XiDachRoundStatus.Betting } || clock >= round.ClosesAt)
                {
                    return XiDachAnswer.Refused(XiDachRefusal.WrongPhase);
                }

                if (round.MainOn(new HandKey(playerId, 0)) <= 0)
                {
                    return XiDachAnswer.RefusedBy(BetRefusal.NeedsMainBet);
                }

                await using (var close = sql(
                    """
                    UPDATE game.xidach_round SET closes_at = greatest(clock_timestamp(), betting_at)
                     WHERE id = $1 AND status = 1 AND closes_at > greatest(clock_timestamp(), betting_at)
                    """))
                {
                    close.Parameters.Add(Bigint(roundId));
                    if (await close.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                    {
                        return XiDachAnswer.Refused(XiDachRefusal.WrongPhase);
                    }
                }

                await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                return XiDachAnswer.Done;
            },
            cancellationToken);

    // ---------------------------------------------------------------------------------------------------------------------
    // The deal (M4)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Betting is over: two cards to every hand with a main stake and to the dealer (1 → 2), in one transaction with the draw phase's
    /// times — or, nobody staked a main, the round ends with no card (1 → 5). The seats count the rounds they sat out; one that sat out
    /// <see cref="IdleRoundsKept"/> in a row leaves. The game closed meanwhile: nothing is dealt, the round is the void's.
    /// </summary>
    public Task<XiDachDealOutcome> DealAsync(XiDachLease lease, long roundId, IRandomSource random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(random);
        return PlainAsync(
            async (sql, token) =>
            {
                var table = await LockRoundTableAsync(sql, roundId, token).ConfigureAwait(false);
                if (table is null || !await LeaseHeldAsync(sql, lease, token).ConfigureAwait(false))
                {
                    return XiDachDealOutcome.NotDue;
                }

                var (round, clock) = await ReadRoundAsync(sql, roundId, token).ConfigureAwait(false);
                if (round is not { Status: XiDachRoundStatus.Betting } || clock < round.ClosesAt)
                {
                    return XiDachDealOutcome.NotDue;
                }

                if (!await SwitchOpenAsync(sql, token).ConfigureAwait(false))
                {
                    return XiDachDealOutcome.SwitchClosed;
                }

                // Every hand with a main stake, and every guest with a shown bet (hand 0): the guests' cards come from the same deck in the
                // same rounds of the deal, as if they were players (docs/THIET-KE-XI-HOANG-GIA.md §19.3). A round only guests bet on is dealt
                // too — the owner's Q25 —, and settles with no money.
                var keys = round.Bets
                    .Where(bet => bet.Gate == BetGate.Main && bet.Total > 0)
                    .Select(bet => new HandKey(bet.PlayerId, bet.HandNo))
                    .Concat(round.GuestBets.Select(bet => new HandKey(bet.PlayerId, 0)))
                    .Distinct()
                    .OrderBy(key => key.PlayerId).ThenBy(key => key.HandNo)
                    .ToList();
                var dealtAt = Later(round.ClosesAt + Variant.Timings.EndBetting(round.Solo), clock);
                if (keys.Count == 0)
                {
                    await using (var end = sql("UPDATE game.xidach_round SET status = 5, ends_at = $2 WHERE id = $1 AND status = 1"))
                    {
                        end.Parameters.Add(Bigint(roundId));
                        end.Parameters.Add(At(dealtAt));
                        if (await end.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                        {
                            return XiDachDealOutcome.NotDue;
                        }
                    }

                    await CountIdleAsync(sql, table.Id, round.Positions.Select(p => p.PlayerId), token).ConfigureAwait(false);
                    await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                    return XiDachDealOutcome.Empty;
                }

                // Two rounds of one card each, the dealer last, as at a real table: every card a uniform draw of those not out yet.
                var used = new List<Card>();
                var draw = Deck.Drawer(used, random);
                var first = keys.ToDictionary(key => key, _ => draw(used));
                var dealerFirst = draw(used);
                var cards = keys.ToDictionary(key => key, key => (IReadOnlyList<Card>)[first[key], draw(used)]);
                IReadOnlyList<Card> dealer = [dealerFirst, draw(used)];

                // The admin's set result for this table (docs/THIET-KE-XI-HOANG-GIA.md §18.2), while sign-up is closed: the dealer's two cards
                // chosen instead of those just drawn - the players' are the fair draw's above, as without it. Refused by the database or the
                // rules, the levers roll back to their savepoint and the fair deal is written; a set result not taken stays pending. Only a
                // round with a player's main stake takes it, and only a player's open hand keeps the dealer's turn worth steering: a guest's
                // hand (§19) has no money for the set result to tell (the review of 2026-11-07, 1).
                var lever = DealLever.None;
                var players = keys.Where(key => !round.IsGuest(key)).ToList();
                if (LeversOn && players.Count > 0)
                {
                    await SavepointAsync(sql, token).ConfigureAwait(false);
                    try
                    {
                        lever = await DealLeverAsync(
                            sql, table.Id, [.. keys.SelectMany(key => cards[key])], players.Any(key => !Hand.Of(cards[key]).IsNatural), token).ConfigureAwait(false);
                    }
                    catch (Exception refused) when (refused is PostgresException or ArgumentException or InvalidOperationException)
                    {
                        await RollbackToSavepointAsync(sql, token).ConfigureAwait(false);
                        LeversRefused(Logger, roundId, "deal", refused);
                        lever = DealLever.None;
                    }
                }

                if (lever.OrderId is null)
                {
                    if (!await WriteDealAsync(sql, round, keys, cards, dealer, steered: false, dealtAt, token).ConfigureAwait(false))
                    {
                        return XiDachDealOutcome.NotDue;
                    }
                }
                else
                {
                    try
                    {
                        if (!await WriteDealAsync(sql, round, keys, cards, lever.Dealer ?? dealer, steered: lever.Dealer is not null, dealtAt, token).ConfigureAwait(false))
                        {
                            return XiDachDealOutcome.NotDue;
                        }

                        await StampDealAsync(sql, lever, roundId, token).ConfigureAwait(false);
                    }
                    catch (PostgresException refused)
                    {
                        await RollbackToSavepointAsync(sql, token).ConfigureAwait(false);
                        LeversRefused(Logger, roundId, "deal's writes", refused);
                        if (!await WriteDealAsync(sql, round, keys, cards, dealer, steered: false, dealtAt, token).ConfigureAwait(false))
                        {
                            return XiDachDealOutcome.NotDue;
                        }
                    }
                }

                await CountIdleAsync(sql, table.Id, round.Positions.Select(p => p.PlayerId), token).ConfigureAwait(false);
                await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                return XiDachDealOutcome.Dealt;
            },
            cancellationToken);
    }

    /// <summary>
    /// The deal's writes (1 → 2): the draw phase's times — a natural on either side ends a hand at the deal —, the dealer's two cards and
    /// whether a lever chose them, and every hand's two cards. False when the round no longer takes the deal (it changed under the lock).
    /// </summary>
    private async Task<bool> WriteDealAsync(
        Sql sql,
        XiDachRoundRow round,
        List<HandKey> keys,
        Dictionary<HandKey, IReadOnlyList<Card>> cards,
        IReadOnlyList<Card> dealer,
        bool steered,
        DateTimeOffset dealtAt,
        CancellationToken token)
    {
        var roundId = round.Id;
        var dealerNatural = Hand.Of(dealer).IsNatural;
        var playable = dealerNatural ? [] : keys.Where(key => !Hand.Of(cards[key]).IsNatural).ToList();
        var drawAt = dealtAt + Variant.Timings.Deal(keys.Count + 1, round.Solo);
        DateTimeOffset hostAt;
        DateTimeOffset autoDrawAt;
        int? turnHand = null;
        DateTimeOffset? turnEndsAt = null;
        if (playable.Count == 0)
        {
            hostAt = autoDrawAt = drawAt + Variant.Timings.NaturalDraw;
        }
        else if (!round.Solo)
        {
            hostAt = drawAt + Variant.Timings.Draw;
            autoDrawAt = hostAt - Variant.Timings.AutoDrawLead;
        }
        else
        {
            hostAt = autoDrawAt = drawAt + Variant.Timings.SoloDrawMost(playable.Count);
            turnHand = playable.Min(key => key.HandNo);
            turnEndsAt = drawAt + Variant.Timings.SoloTurn;
        }

        await using (var deal = sql(
            """
            UPDATE game.xidach_round
               SET status = 2, dealt_at = $2, draw_at = $3, auto_draw_at = $4, host_at = $5, dealer_cards = $6, turn_hand = $7, turn_ends_at = $8,
                   steered = $9
             WHERE id = $1 AND status = 1
            """))
        {
            deal.Parameters.Add(Bigint(roundId));
            deal.Parameters.Add(At(dealtAt));
            deal.Parameters.Add(At(drawAt));
            deal.Parameters.Add(At(autoDrawAt));
            deal.Parameters.Add(At(hostAt));
            deal.Parameters.Add(Cards(dealer));
            deal.Parameters.Add(SmallintOrNull(turnHand));
            deal.Parameters.Add(AtOrNull(turnEndsAt));
            deal.Parameters.Add(Boolean(steered));
            if (await deal.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
            {
                return false;
            }
        }

        foreach (var key in keys)
        {
            await using var hand = sql("INSERT INTO game.xidach_hand (round_id, player_id, hand_no, cards, dealer_count) VALUES ($1, $2, $3, $4, $5)");
            hand.Parameters.Add(Bigint(roundId));
            hand.Parameters.Add(Bigint(key.PlayerId));
            hand.Parameters.Add(Smallint((short)key.HandNo));
            hand.Parameters.Add(Cards(cards[key]));

            // A natural on either side is fixed against the dealer's two cards at the deal (R6).
            hand.Parameters.Add(SmallintOrNull(dealerNatural || Hand.Of(cards[key]).IsNatural ? 2 : null));
            await hand.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }

        return true;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The draws (M5)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A card for the player's hand — hand 0 at a public table, the hand whose turn it is at a solo one — while the round draws, the hand
    /// open, and "chống non" has not drawn for it (<see cref="XiDachRefusal.AutoDrawn"/>, the client's 0039). The same command again — the
    /// client resends it under its id while no answer came — is the card drawn already: done, and no second card.
    /// </summary>
    public Task<XiDachAnswer> DrawAsync(long roundId, long playerId, int handNo, string commandId, IRandomSource random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(random);
        return MoveAsync(
            roundId,
            playerId,
            commandId,
            async (sql, token) =>
            {
                var (table, round, clock, hand) = await OpenHandAsync(sql, roundId, playerId, handNo, token).ConfigureAwait(false);
                if (hand.AutoDrawn)
                {
                    return XiDachAnswer.Refused(XiDachRefusal.AutoDrawn);
                }

                if (hand.IsDone)
                {
                    return XiDachAnswer.Refused(XiDachRefusal.HandDone);
                }

                var card = Deck.Draw(AllCards(round), random);
                var drawn = hand with { Cards = [.. hand.Cards, card] };
                await WriteHandAsync(sql, roundId, hand, drawn, token).ConfigureAwait(false);
                await WriteMoveAsync(sql, roundId, playerId, commandId, MoveDraw, hand.Key.HandNo, token).ConfigureAwait(false);
                await AfterHandAsync(sql, round, Replace(round.Hands, drawn), clock, Variant.Timings.SoloAfterDraw, token).ConfigureAwait(false);
                await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                return XiDachAnswer.Done;
            },
            cancellationToken);
    }

    /// <summary>
    /// The player stands ("dằn") — hand 0 at a public table, the hand whose turn it is at a solo one. The same command again is the stand
    /// made already: done.
    /// </summary>
    public Task<XiDachAnswer> StandAsync(long roundId, long playerId, string commandId, CancellationToken cancellationToken) =>
        MoveAsync(
            roundId,
            playerId,
            commandId,
            async (sql, token) =>
            {
                var (table, round, clock, hand) = await OpenHandAsync(sql, roundId, playerId, null, token).ConfigureAwait(false);
                if (hand.IsDone)
                {
                    return XiDachAnswer.Refused(XiDachRefusal.HandDone);
                }

                var stood = hand with { Stood = true };
                await WriteHandAsync(sql, roundId, hand, stood, token).ConfigureAwait(false);
                await WriteMoveAsync(sql, roundId, playerId, commandId, MoveStand, hand.Key.HandNo, token).ConfigureAwait(false);
                await AfterHandAsync(sql, round, Replace(round.Hands, stood), clock, Variant.Timings.SoloAfterStand, token).ConfigureAwait(false);
                await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                return XiDachAnswer.Done;
            },
            cancellationToken);

    private const short MoveDraw = 1;
    private const short MoveStand = 2;

    /// <summary>
    /// A draw or a stand under the round's table lock: a command id of the wrong form is refused, one applied already is done —
    /// before the round's phase is looked at, which has moved on since — and anything else is <paramref name="apply"/>'s.
    /// </summary>
    private Task<XiDachAnswer> MoveAsync(long roundId, long playerId, string commandId, Func<Sql, CancellationToken, Task<XiDachAnswer>> apply, CancellationToken cancellationToken)
    {
        if (!CommandIdForm().IsMatch(commandId ?? string.Empty))
        {
            return Task.FromResult(XiDachAnswer.Refused(XiDachRefusal.BadRequest));
        }

        return CommandAsync(
            async (sql, token) =>
            {
                if (await LockRoundTableAsync(sql, roundId, token).ConfigureAwait(false) is null)
                {
                    return XiDachAnswer.Refused(XiDachRefusal.WrongPhase);
                }

                await using (var seen = sql("SELECT EXISTS (SELECT 1 FROM game.xidach_move WHERE round_id = $1 AND player_id = $2 AND command_id = $3)"))
                {
                    seen.Parameters.Add(Bigint(roundId));
                    seen.Parameters.Add(Bigint(playerId));
                    seen.Parameters.Add(Text(commandId!));
                    if (await seen.ExecuteScalarAsync(token).ConfigureAwait(false) is true)
                    {
                        return XiDachAnswer.Done;
                    }
                }

                return await apply(sql, token).ConfigureAwait(false);
            },
            cancellationToken);
    }

    private static async Task WriteMoveAsync(Sql sql, long roundId, long playerId, string commandId, short kind, int handNo, CancellationToken cancellationToken)
    {
        await using var write = sql("INSERT INTO game.xidach_move (round_id, player_id, command_id, kind, hand_no) VALUES ($1, $2, $3, $4, $5)");
        write.Parameters.Add(Bigint(roundId));
        write.Parameters.Add(Bigint(playerId));
        write.Parameters.Add(Text(commandId));
        write.Parameters.Add(Smallint(kind));
        write.Parameters.Add(Smallint((short)handNo));
        await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// "Chống non" at a public table, from the round's <c>auto_draw_at</c>: every open hand whose player turned it on and is under its
    /// target draws until it reaches it, one transaction; those hands draw no more by hand. How many hands drew.
    /// </summary>
    public Task<int> AutoDrawAsync(XiDachLease lease, long roundId, IRandomSource random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(random);
        return PlainAsync(
            async (sql, token) =>
            {
                var table = await LockRoundTableAsync(sql, roundId, token).ConfigureAwait(false);
                if (table is null || !await LeaseHeldAsync(sql, lease, token).ConfigureAwait(false))
                {
                    return 0;
                }

                var (round, clock) = await ReadRoundAsync(sql, roundId, token).ConfigureAwait(false);
                if (round is not { Status: XiDachRoundStatus.Drawing, Solo: false } || clock < round.AutoDrawAt || clock >= round.HostAt)
                {
                    return 0;
                }

                var open = round.Hands.Where(h => !h.IsDone && !h.AutoDrawn).ToList();
                if (open.Count == 0)
                {
                    return 0;
                }

                var settings = await ReadSettingsAsync(sql, open.Where(h => !round.IsGuest(h.Key)).Select(h => h.Key.PlayerId), asOf: null, token).ConfigureAwait(false);
                var used = AllCards(round).ToList();
                var drawer = Deck.Drawer(used, random);
                var hands = round.Hands;
                var drew = 0;
                foreach (var hand in open)
                {
                    // A guest still deciding is done now (Q28): under 16 it draws to 16, then stands while it still could draw.
                    if (round.IsGuest(hand.Key))
                    {
                        var drawn = AutoDraw.Draws(hand.Cards, GuestBrain.AutoDrawTarget, Variant.AutoDrawMost, drawer);
                        var held = Hand.Of([.. hand.Cards, .. drawn]);
                        var done = hand with { Cards = held.Cards, AutoDrawn = drawn.Count > 0, Stood = held.CanDraw };
                        await WriteHandAsync(sql, roundId, hand, done, token).ConfigureAwait(false);
                        hands = Replace(hands, done);
                        drew++;
                        continue;
                    }

                    if (!settings.TryGetValue(hand.Key.PlayerId, out var setting) || !setting.Enabled)
                    {
                        continue;
                    }

                    var cards = AutoDraw.Draws(hand.Cards, setting.Score, Variant.AutoDrawMost, drawer);
                    if (cards.Count == 0)
                    {
                        continue;
                    }

                    var after = hand with { Cards = [.. hand.Cards, .. cards], AutoDrawn = true };
                    await WriteHandAsync(sql, roundId, hand, after, token).ConfigureAwait(false);
                    hands = Replace(hands, after);
                    drew++;
                }

                if (drew > 0)
                {
                    await AfterHandAsync(sql, round, hands, clock, TimeSpan.Zero, token).ConfigureAwait(false);
                    await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                }

                return drew;
            },
            cancellationToken);
    }

    /// <summary>
    /// A solo hand's turn is over (<c>turn_ends_at</c>): "chống non" — always on at a solo table — draws it to 16, it stands, and the
    /// turn moves on. False when the round has no turn due.
    /// </summary>
    public Task<bool> EndSoloTurnAsync(XiDachLease lease, long roundId, IRandomSource random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(random);
        return PlainAsync(
            async (sql, token) =>
            {
                var table = await LockRoundTableAsync(sql, roundId, token).ConfigureAwait(false);
                if (table is null || !await LeaseHeldAsync(sql, lease, token).ConfigureAwait(false))
                {
                    return false;
                }

                var (round, clock) = await ReadRoundAsync(sql, roundId, token).ConfigureAwait(false);
                if (round is not { Status: XiDachRoundStatus.Drawing, Solo: true, TurnHand: { } turn, TurnEndsAt: { } ends } || clock < ends)
                {
                    return false;
                }

                var hands = round.Hands;
                var delay = Variant.Timings.SoloAfterStand;
                var hand = round.Hands.Single(h => h.Key.HandNo == turn);
                if (!hand.IsDone)
                {
                    var cards = hand.AutoDrawn ? [] : AutoDraw.Draws(hand.Cards, AutoDraw.LeastTarget, Variant.AutoDrawMost, Deck.Drawer(AllCards(round).ToList(), random));
                    var drawn = Hand.Of([.. hand.Cards, .. cards]);
                    var after = hand with { Cards = drawn.Cards, AutoDrawn = hand.AutoDrawn || cards.Count > 0, Stood = drawn.CanDraw };
                    await WriteHandAsync(sql, roundId, hand, after, token).ConfigureAwait(false);
                    hands = Replace(hands, after);
                    delay = cards.Count == 0 ? Variant.Timings.SoloAfterStand : Variant.Timings.SoloAfterDraw * cards.Count;
                }

                await AfterHandAsync(sql, round, hands, clock, delay, token).ConfigureAwait(false);
                await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The dealer (M6)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The draws are over (<c>host_at</c>, 2 → 3): every open hand stands; the dealer's turn is laid by <see cref="DealerPlan"/> — its
    /// cards drawn now, each hand fixed against the dealer's count at its check — and the round's end is written: the dealer's phase from
    /// now at the latest, its steps, the results, the settlement's time. One transaction; nothing of it is told before its time comes.
    /// </summary>
    public async Task<bool> PlanAsync(XiDachLease lease, long roundId, IRandomSource random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(random);
        try
        {
            return await LayPlanAsync(lease, roundId, random, cancellationToken).ConfigureAwait(false);
        }
        catch (TransitionRefusedException)
        {
            return false;
        }
    }

    private Task<bool> LayPlanAsync(XiDachLease lease, long roundId, IRandomSource random, CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                var table = await LockRoundTableAsync(sql, roundId, token).ConfigureAwait(false);
                if (table is null || !await LeaseHeldAsync(sql, lease, token).ConfigureAwait(false))
                {
                    return false;
                }

                var (round, clock) = await ReadRoundAsync(sql, roundId, token).ConfigureAwait(false);
                if (round is not { Status: XiDachRoundStatus.Drawing, HostAt: { } hostAt } || clock < hostAt)
                {
                    return false;
                }

                // "Chống non" the driver did not get to — its host lost around auto_draw_at, the next one here after host_at (review 2026-11-06,
                // M3): every open hand it was due for draws now, as it would have at its moment — a solo hand to 16 (always on there), a public one
                // to its player's setting as it stood when the auto-draw was due. A driver on time left none: then this draws nothing. One drawer for
                // these and the dealer's: no card comes out twice. A dealer's natural ended every hand at the deal — nobody had a turn to draw
                // (Q5), the draw phase was only the natural's showing —: then nothing is due (e2e of step J4, 2026-11-06: a solo hand drew to 16
                // after the dealer's Xì Bàng).
                IReadOnlyList<Card> firstTwo = [round.DealerCards[0], round.DealerCards[1]];
                var natural = Hand.Of(firstTwo).IsNatural;
                var used = AllCards(round).ToList();
                var drawer = Deck.Drawer(used, random);
                var hands = round.Hands;
                var due = natural ? [] : round.Hands.Where(h => !h.IsDone && !h.AutoDrawn).ToList();
                var settings = round.Solo || due.Count == 0
                    ? []
                    : await ReadSettingsAsync(sql, due.Where(h => !round.IsGuest(h.Key)).Select(h => h.Key.PlayerId), round.AutoDrawAt, token).ConfigureAwait(false);
                foreach (var hand in due)
                {
                    int target;
                    if (round.Solo)
                    {
                        target = AutoDraw.LeastTarget;
                    }
                    else if (round.IsGuest(hand.Key))
                    {
                        // A guest's "chống non" (§19.3, Q28): to 16; the hands still open stand below.
                        target = GuestBrain.AutoDrawTarget;
                    }
                    else if (settings.TryGetValue(hand.Key.PlayerId, out var setting) && setting.Enabled)
                    {
                        target = setting.Score;
                    }
                    else
                    {
                        continue;
                    }

                    var cards = AutoDraw.Draws(hand.Cards, target, Variant.AutoDrawMost, drawer);
                    if (cards.Count == 0)
                    {
                        continue;
                    }

                    var drawn = hand with { Cards = [.. hand.Cards, .. cards], AutoDrawn = true };
                    await WriteHandAsync(sql, roundId, hand, drawn, token).ConfigureAwait(false);
                    hands = Replace(hands, drawn);
                }

                // The hands still open stand, while the round still draws (the hand's trigger allows it only then).
                foreach (var open in hands.Where(h => !h.IsDone).ToList())
                {
                    var stood = open with { Stood = true };
                    await WriteHandAsync(sql, roundId, open, stood, token).ConfigureAwait(false);
                    hands = Replace(hands, stood);
                }

                // The dealer's turn: the fair one, drawn once; or, while sign-up is closed, what the levers chose (§18.2-18.3) - the set result
                // the deal applied to this round, else auto-lose. Refused by the database or the rules, the levers roll back to their savepoint
                // and the fair turn is written. A set result the deal applied always leaves with its outcome: not reached when sign-up opened
                // since the deal, or when the database refused the levers' writes (the review of 2026-11-06, F3).
                DealerPlan? fair = null;
                DealerPlan? Fair() => natural ? null : fair ??= DealerPlan.Make(firstTwo, XiDachRoundRow.PlannedHands(hands), drawer);

                var lever = PlanLever.None;
                if (!natural)
                {
                    await SavepointAsync(sql, token).ConfigureAwait(false);
                    try
                    {
                        lever = await PlanLeverAsync(sql, GameId, round, hands, firstTwo, LeversOn, token).ConfigureAwait(false);
                    }
                    catch (Exception refused) when (refused is PostgresException or ArgumentException or InvalidOperationException)
                    {
                        await RollbackToSavepointAsync(sql, token).ConfigureAwait(false);
                        LeversRefused(Logger, roundId, "plan", refused);
                        lever = PlanLever.None;
                    }
                }

                if (lever.OrderId is null && lever.Plan is null)
                {
                    await WritePlanAsync(sql, lease, round, hands, firstTwo, Fair(), steered: false, hostAt, clock, token).ConfigureAwait(false);
                }
                else
                {
                    try
                    {
                        await WritePlanAsync(sql, lease, round, hands, firstTwo, lever.Plan ?? Fair(), steered: lever.Plan is not null, hostAt, clock, token).ConfigureAwait(false);
                        if (lever.OrderId is not null)
                        {
                            await StampPlanAsync(sql, lever, token).ConfigureAwait(false);
                        }
                    }
                    catch (PostgresException refused)
                    {
                        await RollbackToSavepointAsync(sql, token).ConfigureAwait(false);
                        LeversRefused(Logger, roundId, "plan's writes", refused);
                        await WritePlanAsync(sql, lease, round, hands, firstTwo, Fair(), steered: false, hostAt, clock, token).ConfigureAwait(false);
                        if (lever.OrderId is { } missed)
                        {
                            await MarkMissedAsync(
                                sql, missed, roundId, $"Cơ sở dữ liệu từ chối lần ghi của cần gạt (SQLSTATE {refused.SqlState}) — nhà cái rút ngẫu nhiên.", token).ConfigureAwait(false);
                        }
                    }
                }

                await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                return true;
            },
            cancellationToken);

    /// <summary>
    /// The plan's writes (2 → 3): the dealer's whole hand and whether a lever chose its turn, the rest of the round's times — the dealer's
    /// phase from now at the latest, its steps, the results, the settlement's time —, and each hand's dealer count at its check. A round the
    /// lease no longer drives throws <see cref="TransitionRefusedException"/>: nothing of it is written.
    /// </summary>
    private async Task WritePlanAsync(
        Sql sql,
        XiDachLease lease,
        XiDachRoundRow round,
        IReadOnlyList<XiDachHandRow> hands,
        IReadOnlyList<Card> firstTwo,
        DealerPlan? plan,
        bool steered,
        DateTimeOffset hostAt,
        DateTimeOffset clock,
        CancellationToken token)
    {
        var roundId = round.Id;
        var dealer = plan?.DealerCards ?? firstTwo;
        var counts = hands.ToDictionary(h => h.Key, h => h.DealerCount ?? plan!.CheckedAt[h.Key]);
        var doubleLoss = hands.Any(h => Showdown.Of(h.Hand, Hand.Of([.. dealer.Take(counts[h.Key])])) == HandResult.LoseDouble);
        var start = Later(hostAt, clock);
        var resultAt = start + Variant.Timings.Host(plan, round.Solo);
        var finishAt = resultAt + Variant.Timings.Result;
        var endAt = finishAt + Variant.Timings.Finish(round.Solo, doubleLoss);
        var endsAt = endAt + Variant.Timings.End;
        await using (var lay = sql(
            $"""
            UPDATE game.xidach_round
               SET status = 3, host_at = $4, dealer_cards = $5, result_at = $6, finish_at = $7, end_at = $8, ends_at = $9,
                   turn_hand = NULL, turn_ends_at = NULL, steered = (steered OR $10)
             WHERE id = $3 AND status = 2 AND {HeldBy()}
            """))
        {
            AddLease(lay, lease);
            lay.Parameters.Add(Bigint(roundId));
            lay.Parameters.Add(At(start));
            lay.Parameters.Add(Cards(dealer));
            lay.Parameters.Add(At(resultAt));
            lay.Parameters.Add(At(finishAt));
            lay.Parameters.Add(At(endAt));
            lay.Parameters.Add(At(endsAt));
            lay.Parameters.Add(Boolean(steered));
            if (await lay.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
            {
                throw new TransitionRefusedException();
            }
        }

        foreach (var hand in hands.Where(h => h.DealerCount is null))
        {
            await using var fix = sql("UPDATE game.xidach_hand SET dealer_count = $4 WHERE round_id = $1 AND player_id = $2 AND hand_no = $3 AND dealer_count IS NULL");
            fix.Parameters.Add(Bigint(roundId));
            fix.Parameters.Add(Bigint(hand.Key.PlayerId));
            fix.Parameters.Add(Smallint((short)hand.Key.HandNo));
            fix.Parameters.Add(Smallint((short)counts[hand.Key]));
            if (await fix.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Xi Dach round {roundId}: hand {hand.Key} took no dealer count.");
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The settlement (M7)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The round is paid (3 → 4), ONE ledger transaction (CLAUDE.md rule 4): the escrow gives up every stake; each player's main account
    /// takes what came back less what a double loss asks on top — as much of it as the wallet and the round's own returns hold, the rest
    /// recorded unpaid (Q10); the house takes or gives the difference. Every result is worked out again by <see cref="Settlement"/> from
    /// the stored cards; the escrow must hold exactly the positions' stakes, or nothing is paid.
    /// </summary>
    public async Task<bool> SettleAsync(XiDachLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var players = await PlainAsync((sql, token) => ReadPositionPlayersAsync(sql, roundId, token), cancellationToken).ConfigureAwait(false);
        if (players.Length == 0)
        {
            // Only guests played it (the owner's Q25): no money, so no ledger transaction.
            return await SettleWithoutMoneyAsync(lease, roundId, cancellationToken).ConfigureAwait(false);
        }

        var mains = await MainsOfAsync(players, cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.XiDachRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var id = roundId.ToString(CultureInfo.InvariantCulture);
        try
        {
            // "xidach:", never "xd:": that is Xóc Đĩa's, whose round ids run in a sequence of their own — round N of both games once
            // named the same key, and the second to settle met the first's (docs/THIET-KE-P7B.md §3, B5). The bets keep "xd:bet:": their
            // key holds the client's command id, which no Xóc Đĩa batch key does, and a command sent again across a deploy must meet it.
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"xidach:settle:{id}"),
                    TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.XiDachRound, roundId),
                    $"xidach settle round {id}",
                    [.. mains.Values, escrow, house],
                    async (context, balances, token) =>
                    {
                        Sql sql = context.CreateCommand;
                        var table = await LockRoundTableAsync(sql, roundId, token).ConfigureAwait(false) ?? throw new TransitionRefusedException();
                        await using (var move = sql(
                            $"""
                            UPDATE game.xidach_round SET status = 4, settled_at = clock_timestamp()
                             WHERE id = $3 AND status = 3 AND finish_at <= clock_timestamp() AND {HeldBy()}
                            """))
                        {
                            AddLease(move, lease);
                            move.Parameters.Add(Bigint(roundId));
                            if (await move.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                            {
                                throw new TransitionRefusedException();
                            }
                        }

                        var (round, _) = await ReadRoundAsync(sql, roundId, token).ConfigureAwait(false);
                        if (round is null)
                        {
                            throw new TransitionRefusedException();
                        }

                        if (round.Positions.Any(p => !mains.ContainsKey(p.PlayerId)))
                        {
                            throw new LockListOutdatedException();
                        }

                        // The dealer's turn played again from what is stored: a round whose plan does not replay is not paid.
                        _ = round.Plan();
                        var settled = SettlementOf(round);
                        var byPlayer = settled.Players.ToDictionary(p => p.PlayerId);
                        if (byPlayer.Count != round.Positions.Count
                            || round.Positions.Any(p => !byPlayer.TryGetValue(p.PlayerId, out var owed) || owed.Stake != p.Stake))
                        {
                            throw new InvalidOperationException($"Xi Dach round {roundId}: its bets and its positions do not say the same stakes.");
                        }

                        var staked = round.Positions.Sum(p => p.Stake);
                        if (balances[escrow] != staked)
                        {
                            throw new XiDachEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
                        }

                        var postings = new List<Posting> { new(escrow, -staked) };
                        long back = 0;
                        foreach (var owed in settled.Players)
                        {
                            var main = mains[owed.PlayerId];
                            var paid = Math.Min(owed.ExtraDue, checked(balances[main] + owed.Returned));
                            var leg = owed.Returned - paid;
                            await using (var write = sql(
                                "UPDATE game.xidach_round_player SET returned = $3, extra_due = $4, extra_paid = $5 WHERE round_id = $1 AND player_id = $2 AND returned IS NULL"))
                            {
                                write.Parameters.Add(Bigint(roundId));
                                write.Parameters.Add(Bigint(owed.PlayerId));
                                write.Parameters.Add(Bigint(owed.Returned));
                                write.Parameters.Add(Bigint(owed.ExtraDue));
                                write.Parameters.Add(Bigint(paid));
                                if (await write.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                                {
                                    throw new InvalidOperationException($"Xi Dach round {roundId}: player {owed.PlayerId}'s position took no result.");
                                }
                            }

                            if (leg != 0)
                            {
                                postings.Add(new Posting(main, leg));
                            }

                            back = checked(back + leg);
                        }

                        if (staked != back)
                        {
                            postings.Add(new Posting(house, staked - back));
                        }

                        await ShowGuestResultsAsync(sql, round, settled, token).ConfigureAwait(false);
                        await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception refused) when (refused is TransitionRefusedException or LockListOutdatedException)
        {
            return false;
        }
    }

    /// <summary>
    /// A round no player staked in — only guests played it (the owner's Q25) — settled with no money (3 → 4): no ledger transaction, the
    /// rules asked all the same (the dealer's turn played again, the guests' results worked out) and the guests' shown wallets moved.
    /// </summary>
    private Task<bool> SettleWithoutMoneyAsync(XiDachLease lease, long roundId, CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                var table = await LockRoundTableAsync(sql, roundId, token).ConfigureAwait(false);
                if (table is null)
                {
                    return false;
                }

                await using (var move = sql(
                    $"""
                    UPDATE game.xidach_round SET status = 4, settled_at = clock_timestamp()
                     WHERE id = $3 AND status = 3 AND finish_at <= clock_timestamp() AND {HeldBy()}
                       AND NOT EXISTS (SELECT 1 FROM game.xidach_round_player AS p WHERE p.round_id = $3)
                    """))
                {
                    AddLease(move, lease);
                    move.Parameters.Add(Bigint(roundId));
                    if (await move.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                    {
                        return false;
                    }
                }

                var (round, _) = await ReadRoundAsync(sql, roundId, token).ConfigureAwait(false);
                if (round is null)
                {
                    return false;
                }

                _ = round.Plan();
                var settled = SettlementOf(round);
                if (settled.Players.Count != 0)
                {
                    throw new InvalidOperationException($"Xi Dach round {roundId} holds no position, yet its bets owe {settled.Players.Count} players.");
                }

                await ShowGuestResultsAsync(sql, round, settled, token).ConfigureAwait(false);
                await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                return true;
            },
            cancellationToken);

    /// <summary>
    /// The round's money by <see cref="Settlement"/>, from its stored hands, dealer cards and gate totals. A guest's hand (a shown bet in the
    /// round, docs/THIET-KE-XI-HOANG-GIA.md §19) goes in as a hand without money — its result, and the cross bets on it.
    /// </summary>
    public static RoundSettlement SettlementOf(XiDachRoundRow round)
    {
        ArgumentNullException.ThrowIfNull(round);
        int DealerCount(XiDachHandRow h) => h.DealerCount ?? throw new InvalidOperationException($"Xi Dach round {round.Id}: hand {h.Key} has no dealer count.");
        var hands = round.Hands
            .Where(h => !round.IsGuest(h.Key))
            .Select(h => new HandBets(
                h.Key,
                h.Cards,
                DealerCount(h),
                round.MainOn(h.Key),
                round.Bets.Where(b => b.PlayerId == h.Key.PlayerId && b.HandNo == h.Key.HandNo && b.Gate == BetGate.PlayerPair).Select(b => b.Total).DefaultIfEmpty(0).Max()))
            .ToList();
        var guests = round.Hands
            .Where(h => round.IsGuest(h.Key))
            .Select(h => new GuestHand(h.Key.PlayerId, h.Cards, DealerCount(h)))
            .ToList();
        var dealerPairs = round.Bets.Where(b => b.Gate == BetGate.DealerPair).Select(b => new DealerPairBet(b.PlayerId, b.Total)).ToList();
        var crosses = round.Bets.Where(b => b.Gate == BetGate.Cross).Select(b => new CrossBet(b.PlayerId, b.TargetId!.Value, b.Total)).ToList();
        return Settlement.Settle(round.DealerCards, hands, guests, dealerPairs, crosses);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The void (M8)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A round voided before its deal (1 → 6): every stake back from the escrow to its wallet, one transaction; the escrow must hold
    /// exactly them. Never after the deal — a dealt round always plays to its settlement (THIET-KE §6 M8). False when the round is not
    /// there to void, or a bet came in since its players were read (the driver reads again).
    /// </summary>
    public async Task<bool> VoidAsync(XiDachLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var players = await PlainAsync((sql, token) => ReadPositionPlayersAsync(sql, roundId, token), cancellationToken).ConfigureAwait(false);
        try
        {
            if (players.Length == 0)
            {
                return await PlainAsync(
                    async (sql, token) =>
                    {
                        var round = await WriteVoidAsync(sql, lease, roundId, token).ConfigureAwait(false);
                        return round.Positions.Count == 0 ? true : throw new LockListOutdatedException();
                    },
                    cancellationToken).ConfigureAwait(false);
            }

            var mains = await MainsOfAsync(players, cancellationToken).ConfigureAwait(false);
            var escrow = await ledger.EnsureAccountAsync(AccountKind.XiDachRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
            var id = roundId.ToString(CultureInfo.InvariantCulture);
            // "xidach:", never "xd:" — Xóc Đĩa's, as the settlement says.
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"xidach:void:{id}"),
                    TransactionKind.VoidRefund,
                    new LedgerReference(LedgerReferenceKind.XiDachRound, roundId),
                    $"xidach void round {id}",
                    [.. mains.Values, escrow],
                    async (context, balances, token) =>
                    {
                        var round = await WriteVoidAsync(context.CreateCommand, lease, roundId, token).ConfigureAwait(false);
                        if (round.Positions.Any(p => !mains.ContainsKey(p.PlayerId)))
                        {
                            throw new LockListOutdatedException();
                        }

                        var staked = round.Positions.Sum(p => p.Stake);
                        if (balances[escrow] != staked)
                        {
                            throw new XiDachEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
                        }

                        var postings = round.Positions.Select(p => new Posting(mains[p.PlayerId], p.Stake)).ToList();
                        postings.Add(new Posting(escrow, -staked));
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception refused) when (refused is TransitionRefusedException or LockListOutdatedException)
        {
            return false;
        }
    }

    private async Task<XiDachRoundRow> WriteVoidAsync(Sql sql, XiDachLease lease, long roundId, CancellationToken cancellationToken)
    {
        var table = await LockRoundTableAsync(sql, roundId, cancellationToken).ConfigureAwait(false) ?? throw new TransitionRefusedException();
        await using (var move = sql($"UPDATE game.xidach_round SET status = 6, voided_at = clock_timestamp() WHERE id = $3 AND status = 1 AND {HeldBy()}"))
        {
            AddLease(move, lease);
            move.Parameters.Add(Bigint(roundId));
            if (await move.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new TransitionRefusedException();
            }
        }

        await BumpAsync(sql, table.Id, cancellationToken).ConfigureAwait(false);
        var (round, _) = await ReadRoundAsync(sql, roundId, cancellationToken).ConfigureAwait(false);
        return round ?? throw new TransitionRefusedException();
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading a round
    // ---------------------------------------------------------------------------------------------------------------------

    private async Task<(XiDachRoundRow? Round, DateTimeOffset Clock)> ReadRoundAsync(Sql sql, long roundId, CancellationToken cancellationToken)
    {
        var clock = await ReadClockAsync(sql, cancellationToken).ConfigureAwait(false);
        await using var head = sql(
            """
            SELECT r.id, r.table_id, r.gn, r.status, r.solo, r.stake, r.main_most, r.side_least, r.side_most,
                   r.opens_at, r.betting_at, r.closes_at, r.dealt_at, r.draw_at, r.auto_draw_at, r.host_at,
                   r.result_at, r.finish_at, r.end_at, r.ends_at, r.turn_hand, r.turn_ends_at, r.dealer_cards, r.steered
              FROM game.xidach_round AS r
             WHERE r.id = $1 AND r.game_id = $2
            """);
        head.Parameters.Add(Bigint(roundId));
        head.Parameters.Add(Smallint(GameId));
        XiDachRoundRow round;
        await using (var reader = await head.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return (null, clock);
            }

            round = new XiDachRoundRow(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetInt64(2),
                (XiDachRoundStatus)reader.GetInt16(3),
                reader.GetBoolean(4),
                reader.GetInt64(5),
                reader.GetInt64(6),
                reader.GetInt64(7),
                reader.GetInt64(8),
                reader.GetFieldValue<DateTimeOffset>(9),
                reader.GetFieldValue<DateTimeOffset>(10),
                reader.GetFieldValue<DateTimeOffset>(11),
                AtOrNull(reader, 12),
                AtOrNull(reader, 13),
                AtOrNull(reader, 14),
                AtOrNull(reader, 15),
                AtOrNull(reader, 16),
                AtOrNull(reader, 17),
                AtOrNull(reader, 18),
                AtOrNull(reader, 19),
                reader.IsDBNull(20) ? null : reader.GetInt16(20),
                AtOrNull(reader, 21),
                reader.IsDBNull(22) ? [] : CardsOf(reader.GetFieldValue<short[]>(22)),
                reader.GetBoolean(23),
                [],
                [],
                []);
        }

        var hands = new List<XiDachHandRow>();
        await using (var read = sql("SELECT player_id, hand_no, cards, stood, auto_drawn, dealer_count FROM game.xidach_hand WHERE round_id = $1 ORDER BY player_id, hand_no"))
        {
            read.Parameters.Add(Bigint(roundId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                hands.Add(new XiDachHandRow(
                    new HandKey(reader.GetInt64(0), reader.GetInt16(1)),
                    CardsOf(reader.GetFieldValue<short[]>(2)),
                    reader.GetBoolean(3),
                    reader.GetBoolean(4),
                    reader.IsDBNull(5) ? null : reader.GetInt16(5)));
            }
        }

        var bets = new List<XiDachBetTotal>();
        await using (var read = sql(
            """
            SELECT player_id, hand_no, gate, target_id, max(total) FROM game.xidach_bet WHERE round_id = $1
             GROUP BY player_id, hand_no, gate, target_id ORDER BY player_id, hand_no, gate, target_id
            """))
        {
            read.Parameters.Add(Bigint(roundId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bets.Add(new XiDachBetTotal(
                    reader.GetInt64(0),
                    reader.GetInt16(1),
                    (BetGate)reader.GetInt16(2),
                    reader.IsDBNull(3) ? null : reader.GetInt64(3),
                    reader.GetInt64(4)));
            }
        }

        var positions = new List<XiDachPosition>();
        await using (var read = sql("SELECT player_id, stake, returned, extra_due, extra_paid FROM game.xidach_round_player WHERE round_id = $1 ORDER BY player_id"))
        {
            read.Parameters.Add(Bigint(roundId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                positions.Add(new XiDachPosition(
                    reader.GetInt64(0),
                    reader.GetInt64(1),
                    reader.IsDBNull(2) ? null : reader.GetInt64(2),
                    reader.IsDBNull(3) ? null : reader.GetInt64(3),
                    reader.IsDBNull(4) ? null : reader.GetInt64(4)));
            }
        }

        var guestBets = new List<XiDachGuestBet>();
        await using (var read = sql("SELECT player_id, amount, shown_at FROM game.xidach_guest_bet WHERE round_id = $1 ORDER BY player_id"))
        {
            read.Parameters.Add(Bigint(roundId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                guestBets.Add(new XiDachGuestBet(reader.GetInt64(0), reader.GetInt64(1), reader.GetFieldValue<DateTimeOffset>(2)));
            }
        }

        return (round with { Hands = hands, Bets = bets, Positions = positions, GuestBets = guestBets }, clock);
    }

    /// <summary>
    /// The table locked, the round drawing (its draw phase begun, not ended), and the player's hand that may act now: hand 0 at a public
    /// table; at a solo one the hand whose turn it is — <paramref name="handNo"/>, when the command names one, must be it.
    /// </summary>
    private async Task<(XiDachTableRow Table, XiDachRoundRow Round, DateTimeOffset Clock, XiDachHandRow Hand)> OpenHandAsync(
        Sql sql, long roundId, long playerId, int? handNo, CancellationToken cancellationToken)
    {
        var table = await LockRoundTableAsync(sql, roundId, cancellationToken).ConfigureAwait(false)
            ?? throw new RefusedException(XiDachAnswer.Refused(XiDachRefusal.WrongPhase));
        var (round, clock) = await ReadRoundAsync(sql, roundId, cancellationToken).ConfigureAwait(false);
        if (round is not { Status: XiDachRoundStatus.Drawing, DrawAt: { } drawAt, HostAt: { } hostAt } || clock < drawAt || clock >= hostAt)
        {
            throw new RefusedException(XiDachAnswer.Refused(XiDachRefusal.WrongPhase));
        }

        int number;
        if (round.Solo)
        {
            // A turn is its hand's from the start of its bar on (turn_ends_at − SoloTurn: the cpl the view sends). A "Dằn" or a draw meant for the
            // hand before, arriving just after the turn moved on, finds no turn yet: refused, never applied to this hand (review 2026-11-06, M1).
            if (round.TurnHand is not { } turn || round.TurnEndsAt is not { } turnEnds || clock >= turnEnds || clock < turnEnds - Variant.Timings.SoloTurn
                || (handNo is { } asked && asked != turn))
            {
                throw new RefusedException(XiDachAnswer.Refused(XiDachRefusal.NotYourTurn));
            }

            number = turn;
        }
        else
        {
            number = 0;
        }

        var hand = round.Hands.SingleOrDefault(h => h.Key == new HandKey(playerId, number))
            ?? throw new RefusedException(XiDachAnswer.Refused(XiDachRefusal.NotInRound));

        // A hand whose result was fixed at the deal — a natural on either side (R6, Q5): nobody had a turn — takes no card and no stand, even
        // in the draw phase that only shows the natural (the review of 2026-11-07, 2).
        if (hand.DealerCount is not null)
        {
            throw new RefusedException(XiDachAnswer.Refused(XiDachRefusal.HandDone));
        }
        return (table, round, clock, hand);
    }

    /// <summary>A hand's new state, written only if it is still as read (the table's lock makes that so; the check proves it).</summary>
    private static async Task WriteHandAsync(Sql sql, long roundId, XiDachHandRow before, XiDachHandRow after, CancellationToken cancellationToken)
    {
        await using var write = sql(
            """
            UPDATE game.xidach_hand SET cards = $4, stood = $5, auto_drawn = $6
             WHERE round_id = $1 AND player_id = $2 AND hand_no = $3 AND cards = $7 AND stood = $8 AND auto_drawn = $9
            """);
        write.Parameters.Add(Bigint(roundId));
        write.Parameters.Add(Bigint(before.Key.PlayerId));
        write.Parameters.Add(Smallint((short)before.Key.HandNo));
        write.Parameters.Add(Cards(after.Cards));
        write.Parameters.Add(Boolean(after.Stood));
        write.Parameters.Add(Boolean(after.AutoDrawn));
        write.Parameters.Add(Cards(before.Cards));
        write.Parameters.Add(Boolean(before.Stood));
        write.Parameters.Add(Boolean(before.AutoDrawn));
        if (await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Xi Dach round {roundId}: hand {before.Key} changed under the table's lock.");
        }
    }

    /// <summary>
    /// After a hand moved: at a solo table, a hand done passes the turn to the next open hand after <paramref name="soloDelay"/> — the
    /// last one ends the draw phase then; at a public table, every hand done ends the draw phase early (§7.3), never before the squeeze.
    /// </summary>
    private async Task AfterHandAsync(Sql sql, XiDachRoundRow round, IReadOnlyList<XiDachHandRow> hands, DateTimeOffset clock, TimeSpan soloDelay, CancellationToken cancellationToken)
    {
        if (round.Solo)
        {
            if (round.TurnHand is not { } turn || !hands.Single(h => h.Key.HandNo == turn).IsDone)
            {
                return;
            }

            var next = hands.Where(h => h.Key.HandNo > turn && !h.IsDone).OrderBy(h => h.Key.HandNo).FirstOrDefault();
            await using var move = next is null
                ? sql("UPDATE game.xidach_round SET turn_hand = NULL, turn_ends_at = NULL, host_at = least(host_at, $2) WHERE id = $1 AND status = 2")
                : sql("UPDATE game.xidach_round SET turn_hand = $3, turn_ends_at = $2 WHERE id = $1 AND status = 2");
            move.Parameters.Add(Bigint(round.Id));
            if (next is null)
            {
                move.Parameters.Add(At(clock + soloDelay));
            }
            else
            {
                move.Parameters.Add(At(clock + soloDelay + Variant.Timings.SoloTurn));
                move.Parameters.Add(Smallint((short)next.Key.HandNo));
            }

            if (await move.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Xi Dach round {round.Id}: its turn did not move.");
            }

            return;
        }

        if (hands.All(h => h.IsDone))
        {
            var end = Later(clock + Variant.Timings.DrawQuiet, round.DrawAt!.Value + Variant.Timings.DrawEarliestEnd);
            if (end < round.HostAt)
            {
                await using var early = sql("UPDATE game.xidach_round SET host_at = $2 WHERE id = $1 AND status = 2 AND host_at > $2");
                early.Parameters.Add(Bigint(round.Id));
                early.Parameters.Add(At(end));
                await early.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// The seats count the round: those with a stake in it — any bet, a cross bet alone too (Q15: "Không cược") — start again from 0, the
    /// others add one, and one that reaches
    /// <see cref="IdleRoundsKept"/> leaves (the client's 0027).
    /// </summary>
    private static async Task CountIdleAsync(Sql sql, long tableId, IEnumerable<long> bettors, CancellationToken cancellationToken)
    {
        await using var count = sql(
            """
            UPDATE game.xidach_seat AS s
               SET idle_rounds = CASE WHEN s.player_id = ANY ($2) THEN 0 ELSE s.idle_rounds + 1 END,
                   left_at = CASE WHEN s.player_id <> ALL ($2) AND s.idle_rounds + 1 >= $3 THEN clock_timestamp() END
             WHERE s.table_id = $1 AND s.left_at IS NULL
            """);
        count.Parameters.Add(Bigint(tableId));
        count.Parameters.Add(Bigints(bettors));
        count.Parameters.Add(Integer(IdleRoundsKept));
        await count.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<HashSet<long>> ReadSeatedAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT player_id FROM game.xidach_seat WHERE table_id = $1 AND left_at IS NULL");
        read.Parameters.Add(Bigint(tableId));
        return [.. await ReadLongsAsync(read, cancellationToken).ConfigureAwait(false)];
    }

    private static async Task<long[]> ReadPositionPlayersAsync(Sql sql, long roundId, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT player_id FROM game.xidach_round_player WHERE round_id = $1 ORDER BY player_id");
        read.Parameters.Add(Bigint(roundId));
        return await ReadLongsAsync(read, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The players' "chống non" settings for this version — with <paramref name="asOf"/>, only as they stood then: a setting changed later
    /// is not read. Another version's setting never plays here (V720).
    /// </summary>
    private async Task<Dictionary<long, (bool Enabled, int Score)>> ReadSettingsAsync(
        Sql sql, IEnumerable<long> players, DateTimeOffset? asOf, CancellationToken cancellationToken)
    {
        await using var read = sql(
            """
            SELECT player_id, auto_draw, auto_draw_score FROM game.xidach_setting
             WHERE player_id = ANY ($1) AND game_id = $3 AND ($2::timestamptz IS NULL OR updated_at <= $2)
            """);
        read.Parameters.Add(Bigints(players.Distinct()));
        read.Parameters.Add(AtOrNull(asOf));
        read.Parameters.Add(Smallint(GameId));
        var settings = new Dictionary<long, (bool, int)>();
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            settings[reader.GetInt64(0)] = (reader.GetBoolean(1), reader.GetInt16(2));
        }

        return settings;
    }

    private async Task<AccountId> MainOfAsync(long playerId, CancellationToken cancellationToken) =>
        (await MainsOfAsync([playerId], cancellationToken).ConfigureAwait(false))[playerId];

    private async Task<IReadOnlyDictionary<long, AccountId>> MainsOfAsync(IEnumerable<long> players, CancellationToken cancellationToken)
    {
        var wanted = players.Distinct().ToArray();
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, wanted, cancellationToken).ConfigureAwait(false);
        return mains.Count == wanted.Length
            ? mains
            : throw new InvalidOperationException($"Xi Dach: players without a main account: {string.Join(", ", wanted.Where(player => !mains.ContainsKey(player)))}.");
    }

    /// <summary>
    /// The request's asks in the order the rules take them — mains hand by hand, then the dealer's pair, the hands' pairs, the cross bets —
    /// or null when it is not a request the client sends: no ask or too many, a gate twice, a total of nothing or past what the client
    /// can hold, a cross bet without its target or another gate with one, a command id of the wrong form.
    /// </summary>
    private static IReadOnlyList<BetAsk>? Canonical(XiDachBetOrder order)
    {
        if (order.Asks is not { Count: > 0 and <= MostAsks } asks || !CommandIdForm().IsMatch(order.CommandId ?? string.Empty))
        {
            return null;
        }

        if (asks.Any(ask => !Enum.IsDefined(ask.Gate) || ask.Total <= 0 || ask.Total > MoneyLimits.MaxAbsoluteAmount
                            || (ask.Gate == BetGate.Cross) != (ask.Target > 0) || (ask.Gate != BetGate.Cross && ask.Target != 0))
            || asks.Select(ask => (ask.Gate, ask.HandNo, ask.Target)).Distinct().Count() != asks.Count)
        {
            return null;
        }

        return [.. asks.OrderBy(ask => ask.Gate == BetGate.Main ? 0 : 1).ThenBy(ask => (int)ask.Gate).ThenBy(ask => ask.HandNo).ThenBy(ask => ask.Target)];
    }

    private static string Describe(BetAsk ask) =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)ask.Gate}.{ask.HandNo}.{ask.Target}.{ask.Total}");

    /// <summary>The stakes with the ask's total taken.</summary>
    private static PlayerStakes With(PlayerStakes stakes, BetAsk ask)
    {
        var mains = stakes.Mains.ToArray();
        var pairs = stakes.PlayerPairs.ToArray();
        var dealerPair = stakes.DealerPair;
        var crosses = new Dictionary<long, long>(stakes.Crosses);
        switch (ask.Gate)
        {
            case BetGate.Main:
                mains[ask.HandNo] = ask.Total;
                break;
            case BetGate.PlayerPair:
                pairs[ask.HandNo] = ask.Total;
                break;
            case BetGate.DealerPair:
                dealerPair = ask.Total;
                break;
            case BetGate.Cross:
                crosses[ask.Target] = ask.Total;
                break;
        }

        return new PlayerStakes(mains, pairs, dealerPair, crosses);
    }

    private static IReadOnlyList<XiDachHandRow> Replace(IReadOnlyList<XiDachHandRow> hands, XiDachHandRow changed) =>
        [.. hands.Select(h => h.Key == changed.Key ? changed : h)];

    /// <summary>Every card out in the round: the hands' and the dealer's, the hidden one included.</summary>
    private static IEnumerable<Card> AllCards(XiDachRoundRow round) => round.Hands.SelectMany(h => h.Cards).Concat(round.DealerCards);

    private static IReadOnlyList<Card> CardsOf(short[] indexes) => [.. indexes.Select(index => new Card(index))];

    private static DateTimeOffset Later(DateTimeOffset one, DateTimeOffset other) => one >= other ? one : other;

    private static NpgsqlParameter SmallintOrNull(int? value) =>
        new() { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Smallint, Value = value is { } number ? (short)number : DBNull.Value };

    private static NpgsqlParameter Boolean(bool value) => new() { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Boolean, Value = value };

    // \z, not $: in .NET "$" also matches just before a final line feed.
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CommandIdForm();
}
