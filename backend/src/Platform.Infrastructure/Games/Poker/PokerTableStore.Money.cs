using System.Globalization;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Games.Poker;

/// <summary>
/// A sitting's money (docs/THIET-KE-POKER-AOF.md §6, M1, M2, M5–M7): the buy-in from the main account into the player's table stack,
/// the top-up back to the level's buy-in before a hand, the cash-outs, and the stack paid back when the sitting ends. Each is ONE
/// ledger transaction keyed by what it is for (the sitting, the table's hand count, the client's command id, the hand), referenced to
/// the sitting (<see cref="LedgerReferenceKind.PokerSeat"/>), and refused while the sitting is dealt into a live hand — between its deal
/// and its settlement a dealt stack never moves, so the settlement always finds what it was dealt with.
/// </summary>
public sealed partial class PokerTableStore
{
    /// <summary>
    /// Sits the player at a place of the table and buys it in with the level's <c>min_amount</c> (M1): the place first (a row of its own,
    /// so its id names the buy-in), then the buy-in — refused when the wallet holds less, and then the place is given up again
    /// (<see cref="PokerLeft.BuyInRefused"/>). Sitting where it sits already is done. <paramref name="seatNo"/> 0 takes the first free place.
    /// </summary>
    public async Task<PokerSitting> SitAsync(long tableId, long playerId, short seatNo, bool machine, CancellationToken cancellationToken)
    {
        var main = await MainOfAsync(playerId, cancellationToken).ConfigureAwait(false);
        PokerSitting placed;
        try
        {
            placed = await PlainAsync((sql, token) => PlaceAsync(sql, tableId, playerId, seatNo, machine, main, token), cancellationToken).ConfigureAwait(false);
        }
        catch (RefusedException refused)
        {
            return new PokerSitting(PokerAnswer.Refused(refused.Refusal), null, null);
        }

        if (!placed.Answer.IsDone || placed.SeatId is not { } seatId)
        {
            return placed;
        }

        var answer = await BuyInAsync(seatId, playerId, main, cancellationToken).ConfigureAwait(false);
        if (!answer.IsDone)
        {
            await PlainAsync(
                    async (sql, token) =>
                    {
                        await LockTableAsync(sql, tableId, token).ConfigureAwait(false);
                        await using var give = sql("UPDATE game.poker_seat SET left_at = clock_timestamp(), left_why = $2 WHERE id = $1 AND left_at IS NULL AND NOT bought_in");
                        give.Parameters.Add(Bigint(seatId));
                        give.Parameters.Add(Smallint((short)PokerLeft.BuyInRefused));
                        if (await give.ExecuteNonQueryAsync(token).ConfigureAwait(false) == 1)
                        {
                            await BumpAsync(sql, tableId, token).ConfigureAwait(false);
                        }

                        return true;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return new PokerSitting(answer, null, null);
        }

        return placed;
    }

    private async Task<PokerSitting> PlaceAsync(Sql sql, long tableId, long playerId, short seatNo, bool machine, AccountId main, CancellationToken cancellationToken)
    {
        var table = await LockTableAsync(sql, tableId, cancellationToken).ConfigureAwait(false);
        if (table is not { Open: true })
        {
            return new PokerSitting(PokerAnswer.Refused(PokerRefusal.BadRequest), null, null);
        }

        await using (var sitting = sql("SELECT id, table_id, bought_in FROM game.poker_seat WHERE player_id = $1 AND left_at IS NULL"))
        {
            sitting.Parameters.Add(Bigint(playerId));
            await using var reader = await sitting.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var (id, at) = (reader.GetInt64(0), reader.GetInt64(1));
                return at == tableId
                    ? new PokerSitting(PokerAnswer.Done, id, null)
                    : new PokerSitting(PokerAnswer.Refused(PokerRefusal.Elsewhere), null, at);
            }
        }

        if (!await SwitchOpenAsync(sql, cancellationToken).ConfigureAwait(false))
        {
            return new PokerSitting(PokerAnswer.Refused(PokerRefusal.SwitchClosed), null, null);
        }

        // A first look at the wallet, to keep a broke player off a place; the buy-in checks it again under its lock.
        await using (var wallet = sql("SELECT balance FROM ledger.account WHERE id = $1"))
        {
            wallet.Parameters.Add(Bigint(main.Value));
            if ((long)(await wallet.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? 0L) < table.Level.MinAmount)
            {
                return new PokerSitting(PokerAnswer.Refused(PokerRefusal.NotEnoughMoney), null, null);
            }
        }

        var taken = (await ReadOpenSeatsAsync(sql, tableId, cancellationToken).ConfigureAwait(false)).Select(s => s.SeatNo).ToHashSet();
        var place = seatNo > 0
            ? (seatNo <= table.Capacity && !taken.Contains(seatNo) ? seatNo : (short)0)
            : Enumerable.Range(1, table.Capacity).Select(n => (short)n).FirstOrDefault(n => !taken.Contains(n));
        if (place == 0)
        {
            return new PokerSitting(PokerAnswer.Refused(PokerRefusal.Full), null, null);
        }

        await using var insert = sql(
            """
            INSERT INTO game.poker_seat (game_id, table_id, seat_no, player_id, machine, sat_at, last_seen_at)
            VALUES ($1, $2, $3, $4, $5, clock_timestamp(), clock_timestamp())
            RETURNING id
            """);
        insert.Parameters.Add(Smallint(GameId));
        insert.Parameters.Add(Bigint(tableId));
        insert.Parameters.Add(Smallint(place));
        insert.Parameters.Add(Bigint(playerId));
        insert.Parameters.Add(Boolean(machine));
        var seatId = (long)(await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        await BumpAsync(sql, tableId, cancellationToken).ConfigureAwait(false);
        return new PokerSitting(PokerAnswer.Done, seatId, null);
    }

    /// <summary>M1: the level's buy-in, once per sitting (<c>pk:buyin:{seat}</c>).</summary>
    private async Task<PokerAnswer> BuyInAsync(long seatId, long playerId, AccountId main, CancellationToken cancellationToken)
    {
        var stack = await ledger.EnsureAccountAsync(AccountKind.PokerSeatStack, playerId, cancellationToken).ConfigureAwait(false);
        var seat = seatId.ToString(CultureInfo.InvariantCulture);
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"pk:buyin:{seat}"),
                    TransactionKind.TableBuyIn,
                    new LedgerReference(LedgerReferenceKind.PokerSeat, seatId),
                    $"poker buy-in seat {seat} player {playerId.ToString(CultureInfo.InvariantCulture)}",
                    [main, stack],
                    async (context, balances, token) =>
                    {
                        Sql sql = context.CreateCommand;
                        var (table, row) = await LockSeatAsync(sql, seatId, token).ConfigureAwait(false);
                        if (row.BoughtIn)
                        {
                            throw new NothingToMoveException();
                        }

                        var amount = table.Level.MinAmount;
                        if (balances[main] < amount)
                        {
                            throw new RefusedException(PokerRefusal.NotEnoughMoney);
                        }

                        await using (var bought = sql("UPDATE game.poker_seat SET bought_in = true WHERE id = $1 AND left_at IS NULL AND NOT bought_in"))
                        {
                            bought.Parameters.Add(Bigint(seatId));
                            if (await bought.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                            {
                                throw new TransitionRefusedException();
                            }
                        }

                        await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                        return [new Posting(main, -amount), new Posting(stack, amount)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return PokerAnswer.Done;
        }
        catch (RefusedException refused)
        {
            return PokerAnswer.Refused(refused.Refusal);
        }
        catch (NothingToMoveException)
        {
            return PokerAnswer.Done;
        }
        catch (TransitionRefusedException)
        {
            return PokerAnswer.Refused(PokerRefusal.BadRequest);
        }
    }

    /// <summary>
    /// M2, before a hand: a sitting's stack under the level's buy-in is brought back to it from the main account — once per hand the
    /// table deals (<c>pk:topup:{seat}:{dealt}</c>). False: nothing was due, or the main account was short (the caller ends the sitting,
    /// <see cref="PokerLeft.ShortForTopUp"/>, the client's <c>0045</c>), or the table moved on meanwhile.
    /// </summary>
    public async Task<(bool ToppedUp, bool Short)> TopUpAsync(long seatId, CancellationToken cancellationToken)
    {
        var seen = await PlainAsync((sql, token) => ReadSeatAndTableAsync(sql, seatId, token), cancellationToken).ConfigureAwait(false);
        if (seen is not { Seat: { IsOpen: true, BoughtIn: true } seatRow, Table: var tableRow } || seatRow.Stack >= tableRow.Level.MinAmount)
        {
            return (false, false);
        }

        var main = await MainOfAsync(seatRow.PlayerId, cancellationToken).ConfigureAwait(false);
        var stack = await ledger.EnsureAccountAsync(AccountKind.PokerSeatStack, seatRow.PlayerId, cancellationToken).ConfigureAwait(false);
        var id = seatId.ToString(CultureInfo.InvariantCulture);
        var dealt = tableRow.Dealt;
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"pk:topup:{id}:{dealt.ToString(CultureInfo.InvariantCulture)}"),
                    TransactionKind.TableBuyIn,
                    new LedgerReference(LedgerReferenceKind.PokerSeat, seatId),
                    $"poker top-up seat {id} before hand {dealt.ToString(CultureInfo.InvariantCulture)} of its table",
                    [main, stack],
                    async (context, balances, token) =>
                    {
                        Sql sql = context.CreateCommand;
                        var (table, row) = await LockSeatAsync(sql, seatId, token).ConfigureAwait(false);
                        if (table.Dealt != dealt || !row.IsOpen || !row.BoughtIn || await InLiveHandAsync(sql, seatId, token).ConfigureAwait(false))
                        {
                            throw new NothingToMoveException();
                        }

                        var due = table.Level.MinAmount - balances[stack];
                        if (due <= 0)
                        {
                            throw new NothingToMoveException();
                        }

                        if (balances[main] < due)
                        {
                            throw new RefusedException(PokerRefusal.NotEnoughMoney);
                        }

                        await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                        return [new Posting(main, -due), new Posting(stack, due)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return (true, false);
        }
        catch (RefusedException)
        {
            return (false, true);
        }
        catch (NothingToMoveException)
        {
            return (false, false);
        }
    }

    /// <summary>
    /// M6, "Rút" (<c>player-cash-out {amount}</c>): from the stack back to the main account, at most the stack less the level's buy-in
    /// (the client keeps 8 big blinds, GameDirector7985.ts:944); never while the sitting is in a live hand. Keyed by the client's
    /// command id: the same command again is done once.
    /// </summary>
    public async Task<PokerAnswer> CashOutAsync(long playerId, string commandId, long amount, CancellationToken cancellationToken)
    {
        if (amount < 1 || !IsCommandId(commandId))
        {
            return PokerAnswer.Refused(PokerRefusal.BadRequest);
        }

        var sitting = await ReadSittingAsync(playerId, cancellationToken).ConfigureAwait(false);
        if (sitting is not { BoughtIn: true })
        {
            return PokerAnswer.Refused(PokerRefusal.BadRequest);
        }

        var main = await MainOfAsync(playerId, cancellationToken).ConfigureAwait(false);
        var stack = await ledger.EnsureAccountAsync(AccountKind.PokerSeatStack, playerId, cancellationToken).ConfigureAwait(false);
        var seat = sitting.Id.ToString(CultureInfo.InvariantCulture);
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"pk:cash:{seat}:{commandId}"),
                    TransactionKind.TableCashOut,
                    new LedgerReference(LedgerReferenceKind.PokerSeat, sitting.Id),
                    $"poker cash-out seat {seat} amount {amount.ToString(CultureInfo.InvariantCulture)}",
                    [stack, main],
                    async (context, balances, token) =>
                    {
                        Sql sql = context.CreateCommand;
                        var (table, row) = await LockSeatAsync(sql, sitting.Id, token).ConfigureAwait(false);
                        if (!row.IsOpen || row.PlayerId != playerId)
                        {
                            throw new RefusedException(PokerRefusal.BadRequest);
                        }

                        if (await InLiveHandAsync(sql, sitting.Id, token).ConfigureAwait(false))
                        {
                            throw new RefusedException(PokerRefusal.InHand);
                        }

                        if (amount > balances[stack] - table.Level.MinAmount)
                        {
                            throw new RefusedException(PokerRefusal.TooMuch);
                        }

                        await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                        return [new Posting(stack, -amount), new Posting(main, amount)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return PokerAnswer.Done;
        }
        catch (RefusedException refused)
        {
            return PokerAnswer.Refused(refused.Refusal);
        }
    }

    /// <summary>
    /// M7, after a settled hand (the driver, phase 8): a sitting that asked for it and whose stack is above its amount gets back all
    /// above the level's buy-in (Q5) — once per hand (<c>pk:auto:{seat}:{hand}</c>). The amount it moved, or 0.
    /// </summary>
    public async Task<long> AutoCashOutAsync(long seatId, long handId, CancellationToken cancellationToken)
    {
        var seen = await PlainAsync((sql, token) => ReadSeatAndTableAsync(sql, seatId, token), cancellationToken).ConfigureAwait(false);
        if (seen is not { Seat: { IsOpen: true, BoughtIn: true, AutoCashOut: { } above } seatRow } || seatRow.Stack <= above)
        {
            return 0;
        }

        var main = await MainOfAsync(seatRow.PlayerId, cancellationToken).ConfigureAwait(false);
        var stack = await ledger.EnsureAccountAsync(AccountKind.PokerSeatStack, seatRow.PlayerId, cancellationToken).ConfigureAwait(false);
        var id = seatId.ToString(CultureInfo.InvariantCulture);
        long moved = 0;
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"pk:auto:{id}:{handId.ToString(CultureInfo.InvariantCulture)}"),
                    TransactionKind.TableCashOut,
                    new LedgerReference(LedgerReferenceKind.PokerSeat, seatId),
                    $"poker auto cash-out seat {id} after hand {handId.ToString(CultureInfo.InvariantCulture)}",
                    [stack, main],
                    async (context, balances, token) =>
                    {
                        Sql sql = context.CreateCommand;
                        var (table, row) = await LockSeatAsync(sql, seatId, token).ConfigureAwait(false);
                        if (!row.IsOpen || row.AutoCashOut is not { } threshold || balances[stack] <= threshold
                            || await InLiveHandAsync(sql, seatId, token).ConfigureAwait(false))
                        {
                            throw new NothingToMoveException();
                        }

                        moved = balances[stack] - table.Level.MinAmount;
                        await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                        return [new Posting(stack, -moved), new Posting(main, moved)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return moved;
        }
        catch (NothingToMoveException)
        {
            return 0;
        }
    }

    /// <summary>
    /// M5: the sitting ends and its whole stack goes back to the main account (<c>pk:out:{seat}</c>) — stood up, left, sat out too long,
    /// short for a top-up, unwatched. Refused while it is dealt into a live hand: the driver ends it once that hand is settled
    /// (<c>leave_after_hand</c>). Ending a sitting that ended already is done.
    /// </summary>
    public async Task<PokerAnswer> EndSittingAsync(long seatId, PokerLeft why, CancellationToken cancellationToken)
    {
        // A stack found empty by the ledger's transaction can be filled before the plain one ends the sitting (a top-up, a buy-in queued on
        // the same locks): the plain one reads it again under the table's lock and, if it is not empty any more, the ledger's goes again.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await EndSittingOnceAsync(seatId, why, cancellationToken).ConfigureAwait(false);
            }
            catch (StackFilledException) when (attempt < 3)
            {
            }
        }
    }

    private async Task<PokerAnswer> EndSittingOnceAsync(long seatId, PokerLeft why, CancellationToken cancellationToken)
    {
        var seen = await PlainAsync((sql, token) => ReadSeatAndTableAsync(sql, seatId, token), cancellationToken).ConfigureAwait(false);
        if (seen is not { Seat: var seatRow })
        {
            return PokerAnswer.Refused(PokerRefusal.BadRequest);
        }

        if (!seatRow.IsOpen)
        {
            return PokerAnswer.Done;
        }

        var main = await MainOfAsync(seatRow.PlayerId, cancellationToken).ConfigureAwait(false);
        var stack = await ledger.EnsureAccountAsync(AccountKind.PokerSeatStack, seatRow.PlayerId, cancellationToken).ConfigureAwait(false);
        var id = seatId.ToString(CultureInfo.InvariantCulture);
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"pk:out:{id}"),
                    TransactionKind.TableCashOut,
                    new LedgerReference(LedgerReferenceKind.PokerSeat, seatId),
                    $"poker sitting {id} ends, its stack paid back",
                    [stack, main],
                    async (context, balances, token) =>
                    {
                        Sql sql = context.CreateCommand;
                        var table = await EndUnderLockAsync(sql, seatId, why, emptyOnly: false, token).ConfigureAwait(false);
                        var amount = balances[stack];
                        if (amount == 0)
                        {
                            throw new NothingToMoveException();
                        }

                        await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                        return [new Posting(stack, -amount), new Posting(main, amount)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return PokerAnswer.Done;
        }
        catch (RefusedException refused)
        {
            return PokerAnswer.Refused(refused.Refusal);
        }
        catch (NothingToMoveException)
        {
            // An empty stack: the sitting ends with nothing to pay back, in a transaction of its own.
            return await CommandAsync(
                    async (sql, token) =>
                    {
                        var table = await EndUnderLockAsync(sql, seatId, why, emptyOnly: true, token).ConfigureAwait(false);
                        await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                        return PokerAnswer.Done;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The sitting's end under its table's lock: refused in a live hand; the sitting already over is a refused transition.
    /// <paramref name="emptyOnly"/>: the end that pays nothing back — its stack, read under the lock every stack writer commits under, must
    /// be empty still (<see cref="StackFilledException"/>).
    /// </summary>
    private async Task<PokerTableRow> EndUnderLockAsync(Sql sql, long seatId, PokerLeft why, bool emptyOnly, CancellationToken cancellationToken)
    {
        var (table, row) = await LockSeatAsync(sql, seatId, cancellationToken).ConfigureAwait(false);
        if (!row.IsOpen)
        {
            throw new RefusedException(PokerRefusal.BadRequest);
        }

        if (emptyOnly && row.Stack != 0)
        {
            throw new StackFilledException();
        }

        if (await InLiveHandAsync(sql, seatId, cancellationToken).ConfigureAwait(false))
        {
            throw new RefusedException(PokerRefusal.InHand);
        }

        await using var end = sql("UPDATE game.poker_seat SET left_at = clock_timestamp(), left_why = $2 WHERE id = $1 AND left_at IS NULL");
        end.Parameters.Add(Bigint(seatId));
        end.Parameters.Add(Smallint((short)why));
        if (await end.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new RefusedException(PokerRefusal.BadRequest);
        }

        return table;
    }

    /// <summary>The sitting's table locked, then the sitting read (with the player's stack) — the order every command of a table takes.</summary>
    private async Task<(PokerTableRow Table, PokerSeatRow Seat)> LockSeatAsync(Sql sql, long seatId, CancellationToken cancellationToken)
    {
        long tableId;
        await using (var find = sql("SELECT table_id FROM game.poker_seat WHERE id = $1 AND game_id = $2"))
        {
            find.Parameters.Add(Bigint(seatId));
            find.Parameters.Add(Smallint(GameId));
            tableId = await find.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long? ?? throw new RefusedException(PokerRefusal.BadRequest);
        }

        var table = await LockTableAsync(sql, tableId, cancellationToken).ConfigureAwait(false) ?? throw new RefusedException(PokerRefusal.BadRequest);
        return (table, await ReadSeatAsync(sql, seatId, cancellationToken).ConfigureAwait(false) ?? throw new RefusedException(PokerRefusal.BadRequest));
    }

    private async Task<(PokerTableRow Table, PokerSeatRow Seat)?> ReadSeatAndTableAsync(Sql sql, long seatId, CancellationToken cancellationToken)
    {
        if (await ReadSeatAsync(sql, seatId, cancellationToken).ConfigureAwait(false) is not { } seat)
        {
            return null;
        }

        var tables = await ReadTablesAsync(sql, [seat.TableId], locked: false, cancellationToken).ConfigureAwait(false);
        return tables.TryGetValue(seat.TableId, out var table) ? (table, seat) : null;
    }

    private async Task<PokerSeatRow?> ReadSeatAsync(Sql sql, long seatId, CancellationToken cancellationToken)
    {
        await using var read = sql($"SELECT {SeatColumns} FROM game.poker_seat AS s WHERE s.id = $1 AND s.game_id = $2");
        read.Parameters.Add(Bigint(seatId));
        read.Parameters.Add(Smallint(GameId));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadSeat(reader) : null;
    }

    private async Task<AccountId> MainOfAsync(long playerId, CancellationToken cancellationToken)
    {
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [playerId], cancellationToken).ConfigureAwait(false);
        return mains.TryGetValue(playerId, out var main) ? main : throw new InvalidOperationException($"Poker: player {playerId} has no main account.");
    }

    /// <summary>A client's command id: letters, digits, '-' and '_' (the client's UUIDs, game-network.ts:301).</summary>
    private static bool IsCommandId(string commandId) =>
        commandId is { Length: > 0 and <= 64 } && commandId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>A stack found empty was filled before its sitting could end without paying back: the end goes again by the ledger.</summary>
    private sealed class StackFilledException : Exception;
}
