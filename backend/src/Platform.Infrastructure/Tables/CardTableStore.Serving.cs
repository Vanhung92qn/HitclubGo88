using System.Collections.Immutable;
using System.Globalization;
using Npgsql;

namespace Platform.Infrastructure.Tables;

// Which slot SERVES — the deployment's switch between the two colours (docs/THIET-KE-P6.md §4.4, the deploy's step 2) — and
// the slots as an operator reads them. Not part of seam 1: the worker's tables-switch and tables-list call these.
public sealed partial class CardTableStore
{
    /// <summary>
    /// How old a slot's last heartbeat may be for the slot to count as READY (docs/THIET-KE-P6.md §5.16: "nhịp tim mới
    /// (≤ 6 s)"): three of its 2 s beats. A switch never sends players to a slot whose host has gone silent.
    /// </summary>
    public static readonly TimeSpan HeartbeatFreshFor = TimeSpan.FromSeconds(6);

    /// <summary>The highest slot number there can be (ck_card_host_slot): one digit, the first of a table's number.</summary>
    private const int MostSlots = 9;

    /// <summary>The longest a retiring slot may be given to play its rounds out: a day — anything longer is not a deploy.</summary>
    public static readonly TimeSpan LongestRetireLimit = TimeSpan.FromDays(1);

    /// <summary>
    /// THE SWITCH OF THE SERVING SLOT, in ONE statement — one transaction: every slot's row is locked, in the order of the
    /// slots; then, when the target is READY (held, swept, a fresh heartbeat — <see cref="HeartbeatFreshFor"/>, on the
    /// database's clock) and no OTHER slot that a process holds is retiring, every other serving slot NOBODY holds goes
    /// straight to stopped, as does a retiring one nobody holds (its colour is gone: <see cref="ServingSwitch.Switched.Stopped"/>),
    /// every other serving slot a process holds goes 1 → 2 (retiring) with
    /// <c>retire_by</c> = the database's clock + <paramref name="retireLimit"/>, and the target goes to 1 (from 0, or from 2:
    /// a colour switched back to while it retired — its <c>retire_by</c> is cleared). At a first start no slot serves, and
    /// the target serves alone. Asked again for a target that serves already: nothing is written
    /// (<see cref="ServingSwitch.AlreadyServing"/>). What it read is what it locked: a heartbeat, a claim or a sweep of
    /// the target in flight is waited for, and its row is judged as that one left it.
    /// </summary>
    /// <param name="retireLimit">0 to <see cref="LongestRetireLimit"/>. 0: the retiring slot voids its rounds at once.</param>
    /// <param name="by">Who asks: one row of <c>game.card_host_switch</c> keeps it, in the switch's own transaction.</param>
    /// <remarks>
    /// Never throws for the database: a refusal, "unavailable" (nothing was sent) and "unknown" (sent, its answer lost) are
    /// values. A target outside 1…9 or a limit outside its range is the caller's bug, and throws.
    /// </remarks>
    public async Task<ServingSwitch> SwitchServingAsync(int toSlot, TimeSpan retireLimit, string by, CancellationToken cancellationToken)
    {
        var who = RequireText(by, LongestName);
        ArgumentOutOfRangeException.ThrowIfLessThan(toSlot, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(toSlot, MostSlots);
        ArgumentOutOfRangeException.ThrowIfLessThan(retireLimit, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(retireLimit, LongestRetireLimit);

        NpgsqlConnection connection;
        try
        {
            connection = await OpenToSendAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsNoAnswer(ex, cancellationToken))
        {
            return new ServingSwitch.Unavailable();
        }

        await using (connection.ConfigureAwait(false))
        {
            try
            {
                await using var command = new NpgsqlCommand(SwitchServingSql, connection) { CommandTimeout = Seconds(Quick) };
                command.Parameters.Add(Smallint(toSlot));
                command.Parameters.Add(Bigint(checked((long)retireLimit.TotalMilliseconds)));
                command.Parameters.Add(Bigint(checked((long)HeartbeatFreshFor.TotalMilliseconds)));
                command.Parameters.Add(Text(who));
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    return new ServingSwitch.Refused(
                        SwitchRefusal.NoSuchSlot, string.Create(CultureInfo.InvariantCulture, $"slot {toSlot} has no row in game.card_host: a slot comes from a migration"));
                }

                var state = (SlotState)reader.GetInt16(0);
                var (held, swept, fresh) = (reader.GetBoolean(1), reader.GetBoolean(2), reader.GetBoolean(3));
                TimeSpan? age = await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : TimeSpan.FromMilliseconds(reader.GetInt64(4));
                var retiringElsewhere = await reader.GetFieldValueAsync<short[]>(5, cancellationToken).ConfigureAwait(false);
                if (reader.GetBoolean(6))
                {
                    DateTimeOffset? retireBy = await reader.IsDBNullAsync(8, cancellationToken).ConfigureAwait(false)
                        ? null
                        : await reader.GetFieldValueAsync<DateTimeOffset>(8, cancellationToken).ConfigureAwait(false);
                    return new ServingSwitch.Switched(
                        toSlot,
                        [.. (await reader.GetFieldValueAsync<short[]>(7, cancellationToken).ConfigureAwait(false)).Select(slot => (int)slot)],
                        retireBy,
                        checked((int)reader.GetInt64(9)),
                        [.. (await reader.GetFieldValueAsync<short[]>(10, cancellationToken).ConfigureAwait(false)).Select(slot => (int)slot)]);
                }

                if (state == SlotState.Serving)
                {
                    return new ServingSwitch.AlreadyServing(toSlot);
                }

                if (retiringElsewhere.Length > 0)
                {
                    return new ServingSwitch.Refused(
                        SwitchRefusal.RetirementUnderWay,
                        string.Create(CultureInfo.InvariantCulture, $"slot {string.Join(", ", retiringElsewhere)} is retiring: one retirement at a time — wait until it has stopped"));
                }

                return new ServingSwitch.Refused(SwitchRefusal.TargetNotReady, NotReady(toSlot, held, swept, fresh, age));
            }
            catch (PostgresException ex) when (RefusedTheStatement(ex))
            {
                return new ServingSwitch.Unavailable();
            }
            catch (Exception ex) when (IsNoAnswer(ex, cancellationToken))
            {
                return new ServingSwitch.Unknown();
            }
        }
    }

    private static string NotReady(int slot, bool held, bool swept, bool fresh, TimeSpan? age)
    {
        var why = new List<string>(3);
        if (!held)
        {
            why.Add("no process holds it");
        }

        if (!fresh)
        {
            why.Add(age is { } old
                ? string.Create(CultureInfo.InvariantCulture, $"its last heartbeat is {old.TotalSeconds:0.0} s old (at most {HeartbeatFreshFor.TotalSeconds:0} s)")
                : "it never had a heartbeat");
        }

        if (!swept)
        {
            why.Add("it has not swept what its earlier epochs left (ready_at is empty)");
        }

        return string.Create(CultureInfo.InvariantCulture, $"slot {slot} is not ready: {string.Join("; ", why)}");
    }

    // $1 target · $2 retire limit (ms) · $3 how fresh a heartbeat must be (ms) · $4 who asks. Every slot's row locked, in slot order (one
    // order for every switch: two switches at once queue, never deadlock); the target judged as the locked row has it.
    private static readonly string SwitchServingSql = $$"""
        WITH clock AS MATERIALIZED (
            SELECT clock_timestamp() AS at
        ), slots AS MATERIALIZED (
            SELECT h.slot, h.state,
                   h.incarnation IS NOT NULL AS held,
                   h.ready_at IS NOT NULL AS swept,
                   h.heartbeat_at >= (SELECT clock.at FROM clock) - $3 * interval '1 millisecond' AS fresh,
                   CASE WHEN h.heartbeat_at > '-infinity'
                        THEN (extract(epoch FROM (SELECT clock.at FROM clock) - h.heartbeat_at) * 1000)::bigint END AS age
              FROM game.card_host AS h
             ORDER BY h.slot
               FOR UPDATE
        ), elsewhere AS (
            -- A slot nobody holds is not "retiring" whatever its row says: its colour is gone, nothing would ever mark it
            -- stopped, and it would refuse every switch after it. It goes straight to stopped (review rs2, M2): nobody
            -- holding it means nothing of its epoch is left — a release lets go of a slot with no table and no round.
            SELECT coalesce(array_agg(o.slot ORDER BY o.slot) FILTER (WHERE o.held AND o.state = {{(short)SlotState.Retiring}}), '{}') AS retiring,
                   coalesce(array_agg(o.slot ORDER BY o.slot) FILTER (WHERE o.held AND o.state = {{(short)SlotState.Serving}}), '{}') AS serving,
                   coalesce(array_agg(o.slot ORDER BY o.slot) FILTER (WHERE NOT o.held AND o.state <> {{(short)SlotState.Stopped}}), '{}') AS unheld
              FROM slots AS o
             WHERE o.slot <> $1
        ), go AS (
            SELECT t.slot, e.serving, e.unheld
              FROM slots AS t
             CROSS JOIN elsewhere AS e
             WHERE t.slot = $1 AND t.state <> {{(short)SlotState.Serving}} AND t.held AND t.swept AND t.fresh AND cardinality(e.retiring) = 0
        ), retired AS (
            UPDATE game.card_host AS h
               SET state = {{(short)SlotState.Retiring}}, retire_by = (SELECT clock.at FROM clock) + $2 * interval '1 millisecond'
              FROM go
             WHERE h.slot = ANY (go.serving)
            RETURNING h.slot, h.retire_by
        ), quieted AS (
            UPDATE game.card_host AS h
               SET state = {{(short)SlotState.Stopped}}, retire_by = NULL
              FROM go
             WHERE h.slot = ANY (go.unheld)
            RETURNING h.slot
        ), served AS (
            UPDATE game.card_host AS h
               SET state = {{(short)SlotState.Serving}}, retire_by = NULL
              FROM go
             WHERE h.slot = go.slot
            RETURNING h.slot
        ), logged AS (
            INSERT INTO game.card_host_switch (from_slot, to_slot, retire_limit_ms, retire_by, switched_by, stopped)
            SELECT (SELECT min(r.slot) FROM retired AS r), go.slot, $2, (SELECT max(r.retire_by) FROM retired AS r), $4,
                   coalesce((SELECT array_agg(q.slot ORDER BY q.slot) FROM quieted AS q), '{}')
              FROM go
        )
        SELECT t.state, t.held, t.swept, t.fresh, t.age, e.retiring,
               EXISTS (SELECT 1 FROM served),
               coalesce((SELECT array_agg(r.slot ORDER BY r.slot) FROM retired AS r), '{}'),
               (SELECT max(r.retire_by) FROM retired AS r),
               (SELECT count(*) FROM game.card_round AS c
                 WHERE c.status = {{(short)CardRoundStatus.Playing}} AND c.host_slot IN (SELECT r.slot FROM retired AS r)),
               coalesce((SELECT array_agg(q.slot ORDER BY q.slot) FROM quieted AS q), '{}')
          FROM slots AS t
         CROSS JOIN elsewhere AS e
         WHERE t.slot = $1
        """;

    /// <summary>
    /// Every slot as an operator and a deploy script read it — in ONE statement, on the database's clock: what it is
    /// meant to do, who holds it, how old its heartbeat is, whether it is swept and READY by the rule a switch uses, and
    /// what it still has: open tables, rounds playing, rounds quarantined.
    /// </summary>
    public Task<StoreAnswer<ImmutableArray<SlotStatus>>> ReadSlotsAsync(CancellationToken cancellationToken) =>
        AskAsync(
            $"""
            WITH clock AS MATERIALIZED (SELECT clock_timestamp() AS at)
            SELECT h.slot, h.state, h.epoch, h.incarnation,
                   CASE WHEN h.heartbeat_at > '-infinity' THEN (extract(epoch FROM clock.at - h.heartbeat_at) * 1000)::bigint END,
                   h.ready_at, h.retire_by,
                   h.incarnation IS NOT NULL AND h.ready_at IS NOT NULL AND h.heartbeat_at >= clock.at - $1 * interval '1 millisecond',
                   (SELECT count(*) FROM game.card_table AS t WHERE t.host_slot = h.slot AND t.status = 1),
                   (SELECT count(*) FROM game.card_round AS r WHERE r.host_slot = h.slot AND r.status = {(short)CardRoundStatus.Playing}),
                   (SELECT count(*) FROM game.card_round AS r WHERE r.host_slot = h.slot AND r.status = {(short)CardRoundStatus.Quarantined})
              FROM game.card_host AS h
             CROSS JOIN clock
             ORDER BY h.slot
            """,
            Read,
            parameters => parameters.Add(Bigint(checked((long)HeartbeatFreshFor.TotalMilliseconds))),
            async (reader, token) =>
            {
                var slots = ImmutableArray.CreateBuilder<SlotStatus>();
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    slots.Add(new SlotStatus(
                        reader.GetInt16(0),
                        (SlotState)reader.GetInt16(1),
                        reader.GetInt64(2),
                        await reader.IsDBNullAsync(3, token).ConfigureAwait(false) ? null : reader.GetGuid(3),
                        await reader.IsDBNullAsync(4, token).ConfigureAwait(false) ? null : TimeSpan.FromMilliseconds(reader.GetInt64(4)),
                        await reader.IsDBNullAsync(5, token).ConfigureAwait(false) ? null : await reader.GetFieldValueAsync<DateTimeOffset>(5, token).ConfigureAwait(false),
                        await reader.IsDBNullAsync(6, token).ConfigureAwait(false) ? null : await reader.GetFieldValueAsync<DateTimeOffset>(6, token).ConfigureAwait(false),
                        reader.GetBoolean(7),
                        checked((int)reader.GetInt64(8)),
                        checked((int)reader.GetInt64(9)),
                        checked((int)reader.GetInt64(10))));
                }

                return slots.ToImmutable();
            },
            cancellationToken);
}
