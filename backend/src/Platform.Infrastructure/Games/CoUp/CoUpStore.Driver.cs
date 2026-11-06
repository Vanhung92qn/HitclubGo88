using Games.CoUp;

namespace Platform.Infrastructure.Games.CoUp;

/// <summary>What the driver needs of an open table to know what is due (docs/THIET-KE-CO-UP.md §8.2, §8.4).</summary>
public sealed record CoUpTableLook(
    long TableId,
    CoUpPhase Phase,
    DateTimeOffset? PhaseUntil,
    int Seats,
    bool AllConfirmed,
    bool AllRematch,
    DateTimeOffset? OldestSeen,
    long? RoundId,
    CoUpRoundStatus? RoundStatus,
    DateTimeOffset? Deadline,
    DateTimeOffset? OfferAt)
{
    /// <summary>The next moment something may be due at this table (null: only a command changes it).</summary>
    public DateTimeOffset? Due(DateTimeOffset clock) => Phase switch
    {
        CoUpPhase.Playing => RoundStatus == CoUpRoundStatus.Ended ? clock : Earliest(Deadline, OfferAt + CoUpTiming.OfferKept),
        CoUpPhase.Confirming when AllConfirmed && Seats == 2 => clock,
        CoUpPhase.Result when AllRematch && Seats == 2 => clock,
        CoUpPhase.Waiting => Earliest(PhaseUntil, OldestSeen + CoUpTiming.SeatKept),
        _ => PhaseUntil,
    };

    private static DateTimeOffset? Earliest(DateTimeOffset? a, DateTimeOffset? b) => a is null ? b : b is null ? a : a < b ? a : b;
}

public sealed partial class CoUpStore
{
    /// <summary>Every open table of the game with what decides its next step, and the database's clock.</summary>
    public Task<(DateTimeOffset Clock, IReadOnlyList<CoUpTableLook> Tables)> LookAsync(CancellationToken cancellationToken) =>
        PlainAsync<(DateTimeOffset, IReadOnlyList<CoUpTableLook>)>(
            async (sql, token) =>
            {
                var clock = await ReadClockAsync(sql, token).ConfigureAwait(false);
                await using var read = sql(
                    """
                    SELECT t.id, t.phase, t.phase_until,
                           count(s.id)::int, coalesce(bool_and(s.confirmed), false), coalesce(bool_and(s.rematch = 1), false), min(s.last_seen_at),
                           r.id, r.status, r.turn_at, r.ply, r.red_bank_ms, r.black_bank_ms, r.turn_ms, r.speed_rate, r.offer_at
                      FROM game.coup_table AS t
                      LEFT JOIN game.coup_seat AS s ON s.table_id = t.id AND s.left_at IS NULL
                      LEFT JOIN game.coup_round AS r ON r.table_id = t.id AND r.status IN (1, 2)
                     WHERE t.game_id = $1 AND t.closed_at IS NULL
                     GROUP BY t.id, r.id
                    """);
                read.Parameters.Add(Smallint(GameId));
                var tables = new List<CoUpTableLook>();
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    DateTimeOffset? deadline = null;
                    if (!reader.IsDBNull(7) && reader.GetInt16(8) == (short)CoUpRoundStatus.Playing)
                    {
                        var rules = new ClockRules(0, reader.GetInt64(13), reader.GetInt16(14));
                        var bank = reader.GetInt32(10) % 2 == 0 ? reader.GetInt64(11) : reader.GetInt64(12);
                        deadline = reader.GetFieldValue<DateTimeOffset>(9) + TimeSpan.FromMilliseconds(CoUpClock.Allowance(bank, rules));
                    }

                    tables.Add(new CoUpTableLook(
                        reader.GetInt64(0),
                        (CoUpPhase)reader.GetInt16(1),
                        reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2),
                        reader.GetInt32(3),
                        reader.GetBoolean(4),
                        reader.GetBoolean(5),
                        reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6),
                        reader.IsDBNull(7) ? null : reader.GetInt64(7),
                        reader.IsDBNull(8) ? null : (CoUpRoundStatus)reader.GetInt16(8),
                        deadline,
                        reader.IsDBNull(15) ? null : reader.GetFieldValue<DateTimeOffset>(15)));
                }

                return (clock, tables);
            },
            cancellationToken);

    /// <summary>
    /// One due step of a table that moves no money (the lease held, the table locked, the database's clock): a lone player waited too
    /// long, a seat nobody watches, a player not ready or not confirmed in time, preparing over, the result shown, the rematch not wanted.
    /// Returns whether it changed anything. Opening a round, a timeout and a settlement have their own methods (they are money or the
    /// round's clock).
    /// </summary>
    public Task<bool> AdvanceAsync(CoUpLease lease, long tableId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return PlainAsync(
            async (sql, token) =>
            {
                var table = await LockTableAsync(sql, tableId, token).ConfigureAwait(false);
                if (table is null || !await LeaseHeldAsync(sql, lease, token).ConfigureAwait(false))
                {
                    return false;
                }

                var seats = await ReadSeatsAsync(sql, tableId, token).ConfigureAwait(false);
                var clock = await ReadClockAsync(sql, token).ConfigureAwait(false);
                var due = table.PhaseUntil is { } until && until <= clock;
                switch (table.Phase)
                {
                    case CoUpPhase.Waiting:
                        var absent = seats.Where(s => clock - s.LastSeenAt >= CoUpTiming.SeatKept).Select(s => s.PlayerId).ToArray();
                        if (absent.Length > 0)
                        {
                            await LeaveSeatsAsync(sql, table, seats, absent, CoUpLeave.Absent, clock, token).ConfigureAwait(false);
                            return true;
                        }

                        if (seats.Count == 0)
                        {
                            await ArrangeWaitingAsync(sql, table, seats, clock, restart: false, token).ConfigureAwait(false);
                            return true;
                        }

                        if (!due)
                        {
                            return false;
                        }

                        if (seats.Count == 1)
                        {
                            await LeaveSeatsAsync(sql, table, seats, [seats[0].PlayerId], CoUpLeave.WaitedTooLong, clock, token).ConfigureAwait(false);
                        }
                        else
                        {
                            await LeaveSeatsAsync(sql, table, seats, [.. seats.Where(s => !s.Ready).Select(s => s.PlayerId)], CoUpLeave.NotReady, clock, token)
                                .ConfigureAwait(false);
                        }

                        return true;

                    case CoUpPhase.Confirming when due:
                        var late = seats.Where(s => !s.Confirmed).Select(s => s.PlayerId).ToArray();
                        if (late.Length == 0)
                        {
                            return false;
                        }

                        await LeaveSeatsAsync(sql, table, seats, late, CoUpLeave.NotConfirmed, clock, token).ConfigureAwait(false);
                        return true;

                    case CoUpPhase.Preparing when due:
                        await SetPhaseAsync(sql, tableId, CoUpPhase.Playing, clock, null, token).ConfigureAwait(false);
                        return true;

                    case CoUpPhase.Result when due || (seats.Count == 2 && seats.All(s => s.Rematch == 1)):
                        await SetPhaseAsync(sql, tableId, CoUpPhase.Finished, clock, clock + CoUpTiming.Finish, token).ConfigureAwait(false);
                        return true;

                    case CoUpPhase.Finished when due && !(seats.Count == 2 && seats.All(s => s.Rematch == 1)):
                        // Of two, whoever did not say yes leaves and whoever did waits for another opponent (the rules image HD3); one left
                        // alone (its opponent declined) waits whatever it answered.
                        long[] leaving = seats.Count == 2 ? [.. seats.Where(s => s.Rematch != 1).Select(s => s.PlayerId)] : [];
                        await LeaveSeatsAsync(sql, table, seats, leaving, CoUpLeave.Declined, clock, token).ConfigureAwait(false);
                        return true;

                    default:
                        return false;
                }
            },
            cancellationToken);
    }
}
