using System.Collections.Immutable;
using Npgsql;

namespace Platform.Infrastructure.Tables;

// The table servers' slots (docs/THIET-KE-P6.md §5.16): the claim of a process start, the sweep of what a slot's earlier
// epochs left — a slot's recovery at start-up —, the resolver of rounds in doubt, and the statements of a slot's life.
public sealed partial class CardTableStore
{
    /// <summary>Rounds a sweep reads at a time, and voids before it reads the next.</summary>
    private const int SweepPage = 256;

    /// <summary>
    /// Voids of ONE pass in flight at a time: a pass over the 5,000 rounds of a full host, one after the other, would
    /// keep the slot's door shut for most of a minute. Four connections of the pool, for as long as the pass lasts.
    /// </summary>
    public const int SweepParallelism = 4;

    /// <summary>
    /// How many voids of one pass may go without an answer before the pass ends early: the database is not answering,
    /// and each further void would wait its whole budget. A single round whose void has no answer yet — another attempt
    /// still holds its key — does not stop the rounds behind it.
    /// </summary>
    private const int MostUnanswered = SweepParallelism * 2;

    public Task<StoreAnswer<SlotClaimed>> ClaimAsync(int slot, Guid incarnation, CancellationToken cancellationToken) =>
        AskAsync(
            """
            UPDATE game.card_host AS h
               SET epoch = h.epoch + 1, incarnation = $2, heartbeat_at = clock_timestamp(), ready_at = NULL, suspect_at = NULL
             WHERE h.slot = $1
            RETURNING h.epoch, h.state
            """,
            Quick,
            parameters =>
            {
                parameters.Add(Smallint(slot));
                parameters.Add(Uuid(incarnation));
            },
            async (reader, token) => await reader.ReadAsync(token).ConfigureAwait(false)
                ? new SlotClaimed(new SlotClaim(slot, reader.GetInt64(0), incarnation), (SlotState)reader.GetInt16(1))
                : throw new InvalidOperationException($"Table-server slot {slot} has no row in game.card_host: a slot is added by a migration."),
            cancellationToken);

    public async Task<StoreAnswer<SlotSweep>> SweepEarlierEpochsAsync(int slot, long epoch, SweepNotices notices, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notices);
        RequireNotice(notices.RoundVoided);
        RequireNotice(notices.RoundQuarantined);
        RequireNotice(notices.TableClosed);

        // 1. Every table of the earlier epochs is closed FIRST. The UPDATE waits for the holds in flight at those tables
        //    (each reads its table's row FOR SHARE), and every hold that comes after it finds its table closed: no round
        //    of an earlier epoch can begin behind the sweep's back.
        var closed = await AskAsync(
            $"""
            WITH closed AS (
                UPDATE game.card_table AS t
                   SET status = 2, closed_at = clock_timestamp()
                 WHERE t.host_slot = $1 AND t.status = 1 AND t.host_epoch < {EarlierThan("$1", "$2")}
                RETURNING t.id
            )
            SELECT count(*) FROM closed
            """,
            Read,
            parameters => AddSlotAndEpoch(parameters, slot, epoch),
            ReadLongAsync,
            cancellationToken).ConfigureAwait(false);
        if (closed is not StoreAnswer<long>.Done { Value: var tablesClosed })
        {
            return new StoreAnswer<SlotSweep>.Unavailable();
        }

        // 2. Every round still playing is voided, one ledger transaction each; a round whose void is invalid — or whose
        //    void's key is taken by something else — is quarantined: it leaves the count, and the loop of passes ends.
        var swept = await SweepRoundsAsync(
            $"""
            SELECT r.id
              FROM game.card_round AS r
             WHERE r.host_slot = $1 AND r.status = {(short)CardRoundStatus.Playing} AND r.host_epoch < {EarlierThan("$1", "$2")} AND r.id > $3
             ORDER BY r.id
             LIMIT {SweepPage}
            """,
            parameters => AddSlotAndEpoch(parameters, slot, epoch),
            VoidReason.HostDied,
            notices.RoundVoided,
            notices.RoundQuarantined,
            cancellationToken).ConfigureAwait(false);
        if (swept is not { } rounds)
        {
            return new StoreAnswer<SlotSweep>.Unavailable();
        }

        // 3. Every open seat of those tables is ended, and each player is left "the table closed" — in ONE statement, so
        //    a seat is never ended without its words. Not the seats of a round that was still live when its table's row
        //    was closed: they read their round's words — written by its void, or by its quarantine — and no others.
        var ended = await AskAsync(
            $"""
            WITH ended AS (
                UPDATE game.card_seat AS s
                   SET left_at = clock_timestamp()
                  FROM game.card_table AS t
                 WHERE s.left_at IS NULL AND t.id = s.table_id AND t.host_slot = $1 AND t.host_epoch < {EarlierThan("$1", "$2")}
                RETURNING s.table_id, s.player_id, t.closed_at
            ), noticed AS (
                INSERT INTO game.player_notice (player_id, body)
                SELECT e.player_id, $3
                  FROM ended AS e
                 WHERE NOT EXISTS (SELECT 1
                                     FROM game.card_round AS r
                                     JOIN game.card_round_seat AS dealt ON dealt.round_id = r.id
                                    WHERE r.table_id = e.table_id AND dealt.player_id = e.player_id
                                      AND (r.status = {(short)CardRoundStatus.Playing}
                                           OR (r.status IN ({(short)CardRoundStatus.Voided}, {(short)CardRoundStatus.Quarantined})
                                               AND coalesce(r.quarantined_at, r.ended_at) >= e.closed_at)))
            )
            SELECT count(*) FROM ended
            """,
            Read,
            parameters =>
            {
                AddSlotAndEpoch(parameters, slot, epoch);
                parameters.Add(Text(notices.TableClosed));
            },
            ReadLongAsync,
            cancellationToken).ConfigureAwait(false);
        if (ended is not StoreAnswer<long>.Done { Value: var seatsEnded })
        {
            return new StoreAnswer<SlotSweep>.Unavailable();
        }

        // 4. The table stacks those sittings leave (docs/THIET-KE-VI-BAN.md §5): each cashed out under its sitting's key,
        //    one transaction each — not one a round of B2 still holds: that round's end comes first, then the cash-out of
        //    stacks nobody uses. The old system's lesson: the stranded chips are swept BEFORE the door opens.
        if (await CashOutStrandedPagesAsync(slot, epoch, cancellationToken).ConfigureAwait(false) is not var (stacksCashedOut, stacksForAPerson))
        {
            return new StoreAnswer<SlotSweep>.Unavailable();
        }

        // 5. What is left, COUNTED by the database: the slot is swept only at 0 of both — compared, never assumed. (The
        //    stacks this pass handed to a person are an operator's: left out by their sittings, never by a subtraction.)
        var left = await AskAsync(
            $"""
            SELECT (SELECT count(*)
                      FROM game.card_round AS r
                     WHERE r.host_slot = $1 AND r.status = {(short)CardRoundStatus.Playing} AND r.host_epoch < {EarlierThan("$1", "$2")}),
                   (SELECT count(*) FROM ({StrandedSql("$1", "$2")}) AS stranded WHERE stranded.sitting <> ALL($3))
            """,
            Read,
            parameters =>
            {
                AddSlotAndEpoch(parameters, slot, epoch);
                parameters.Add(Bigints(stacksForAPerson));
            },
            async (reader, token) => await reader.ReadAsync(token).ConfigureAwait(false)
                ? (Rounds: reader.GetInt64(0), Stacks: reader.GetInt64(1))
                : throw new InvalidOperationException("A statement that answers two counts returned no row."),
            cancellationToken).ConfigureAwait(false);
        return left is StoreAnswer<(long Rounds, long Stacks)>.Done { Value: var (liveRounds, stacksLeft) }
            ? new StoreAnswer<SlotSweep>.Done(new SlotSweep(
                checked((int)tablesClosed), rounds.Voided, rounds.Quarantined, checked((int)seatsEnded), checked((int)liveRounds), stacksCashedOut, checked((int)stacksLeft)))
            : new StoreAnswer<SlotSweep>.Unavailable();
    }

    public async Task<StoreAnswer<DoubtSweep>> SweepRoundsInDoubtAsync(TimeSpan closedFor, string voidedNotice, string quarantinedNotice, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(closedFor, TimeSpan.Zero);
        RequireNotice(voidedNotice);
        RequireNotice(quarantinedNotice);
        var grace = checked((long)closedFor.TotalMilliseconds);

        // THE PREDICATE, exact: a round that is playing while its table's row is closed, and has been for the grace on
        // the database's clock. True of a round its table closed over without knowing its outcome, and of no healthy one.
        var inDoubt = $"""
              FROM game.card_round AS r
              JOIN game.card_table AS t ON t.id = r.table_id
             WHERE r.status = {(short)CardRoundStatus.Playing} AND t.status = 2
               AND t.closed_at <= clock_timestamp() - $1 * interval '1 millisecond'
            """;
        var swept = await SweepRoundsAsync(
            $"SELECT r.id {inDoubt} AND r.id > $2 ORDER BY r.id LIMIT {SweepPage}",
            parameters => parameters.Add(Bigint(grace)),
            VoidReason.TableFault,
            voidedNotice,
            quarantinedNotice,
            cancellationToken).ConfigureAwait(false);
        if (swept is not { } rounds)
        {
            return new StoreAnswer<DoubtSweep>.Unavailable();
        }

        var left = await AskAsync(
            $"SELECT count(*) {inDoubt}",
            Read,
            parameters => parameters.Add(Bigint(grace)),
            ReadLongAsync,
            cancellationToken).ConfigureAwait(false);
        return left is StoreAnswer<long>.Done { Value: var roundsLeft }
            ? new StoreAnswer<DoubtSweep>.Done(new DoubtSweep(rounds.Voided, rounds.Quarantined, checked((int)roundsLeft)))
            : new StoreAnswer<DoubtSweep>.Unavailable();
    }

    /// <summary>
    /// One pass over the rounds a sweep names: each is voided under its own key — a replay for whoever voided it first —
    /// and quarantined when its void is invalid, or when the void's key is applied by another intent (no void can ever
    /// answer for that round: left alone it would be counted, pass after pass, for good). Null when the pass could not
    /// read its rounds, or ended early on a database that stopped answering: the caller's answer is "unavailable", and
    /// nothing that was done is lost — the next pass finds the rest.
    /// </summary>
    /// <param name="page">Selects the next ids above the last one read: the caller's parameters, then that id as the next parameter.</param>
    private async Task<(int Voided, int Quarantined)?> SweepRoundsAsync(
        string page,
        Action<NpgsqlParameterCollection> bind,
        VoidReason reason,
        string voidedNotice,
        string quarantinedNotice,
        CancellationToken cancellationToken)
    {
        var voided = 0;
        var quarantined = 0;
        var unanswered = 0;
        long last = 0;
        while (true)
        {
            var after = last;
            var read = await AskAsync(
                page,
                Read,
                parameters =>
                {
                    bind(parameters);
                    parameters.Add(Bigint(after));
                },
                async (reader, token) =>
                {
                    var ids = new List<long>(SweepPage);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        ids.Add(reader.GetInt64(0));
                    }

                    return ids;
                },
                cancellationToken).ConfigureAwait(false);
            if (read is not StoreAnswer<List<long>>.Done { Value: var rounds })
            {
                return null;
            }

            if (rounds.Count == 0)
            {
                return (voided, quarantined);
            }

            last = rounds[^1];
            await Parallel.ForEachAsync(
                rounds,
                new ParallelOptions { MaxDegreeOfParallelism = SweepParallelism, CancellationToken = CancellationToken.None },
                async (roundId, _) =>
                {
                    if (Volatile.Read(ref unanswered) >= MostUnanswered || cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    switch (await SweepOneAsync(roundId, reason, voidedNotice, quarantinedNotice, cancellationToken).ConfigureAwait(false))
                    {
                        case Swept.Voided:
                            Interlocked.Increment(ref voided);
                            break;
                        case Swept.Quarantined:
                            Interlocked.Increment(ref quarantined);
                            break;
                        case Swept.Unanswered:
                            Interlocked.Increment(ref unanswered);
                            break;
                        default:
                            break;
                    }
                }).ConfigureAwait(false);

            if (unanswered >= MostUnanswered || cancellationToken.IsCancellationRequested)
            {
                return null;
            }
        }
    }

    private async Task<Swept> SweepOneAsync(long roundId, VoidReason reason, string voidedNotice, string quarantinedNotice, CancellationToken cancellationToken)
    {
        string why;
        switch (await VoidAsync(roundId, reason, voidedNotice, cancellationToken).ConfigureAwait(false))
        {
            case MoneyOutcome<VoidedRound, VoidRefusal>.Applied { Replayed: false } applied:
                Log.SweptVoided(logger, roundId, reason, applied.TransactionId);
                return Swept.Voided;
            case MoneyOutcome<VoidedRound, VoidRefusal>.Applied:
            case MoneyOutcome<VoidedRound, VoidRefusal>.Refused:
                // Voided before by somebody else (its notice is written, once), settled (its result stands) or
                // quarantined already: nothing more is done, and nothing more is told.
                return Swept.Stands;
            case MoneyOutcome<VoidedRound, VoidRefusal>.Invalid invalid:
                why = invalid.Detail;
                break;
            case MoneyOutcome<VoidedRound, VoidRefusal>.Conflict conflict:
                Log.VoidKeyConflict(logger, roundId, conflict.AppliedTransactionId);
                why = "the key of its void is applied by another intent";
                break;
            case var unanswered:
                Log.SweptLeft(logger, roundId, unanswered is MoneyOutcome<VoidedRound, VoidRefusal>.Unknown unknown ? unknown.Cause.ToString() : "unavailable");
                return Swept.Unanswered;
        }

        switch (await QuarantineAsync(roundId, quarantinedNotice, cancellationToken).ConfigureAwait(false))
        {
            case StoreAnswer<CardRoundStatus>.Done { Value: CardRoundStatus.Quarantined }:
                Log.SweptQuarantined(logger, roundId, why);
                return Swept.Quarantined;
            case StoreAnswer<CardRoundStatus>.Done:
                return Swept.Stands;
            default:
                Log.SweptLeft(logger, roundId, "its quarantine was unavailable");
                return Swept.Unanswered;
        }
    }

    public Task<StoreAnswer<bool>> MarkSweptAsync(int slot, long epoch, CancellationToken cancellationToken) =>
        AskAsync(
            $"""
            WITH asked AS (
                SELECT (SELECT count(*) FROM game.card_round AS r
                         WHERE r.host_slot = $1 AND r.status = {(short)CardRoundStatus.Playing} AND r.host_epoch < $2) AS live
            ), marked AS (
                UPDATE game.card_host AS h
                   SET ready_at = coalesce(h.ready_at, clock_timestamp())
                  FROM asked
                 WHERE h.slot = $1 AND h.epoch = $2 AND asked.live = 0
                RETURNING h.slot
            )
            SELECT EXISTS (SELECT 1 FROM marked), asked.live,
                   EXISTS (SELECT 1 FROM game.card_host AS h WHERE h.slot = $1 AND h.epoch = $2)
              FROM asked
            """,
            Quick,
            parameters => AddSlotAndEpoch(parameters, slot, epoch),
            async (reader, token) =>
            {
                await reader.ReadAsync(token).ConfigureAwait(false);

                // Fails closed (CLAUDE.md rule 16): a slot whose earlier epochs still have a round playing is NOT swept,
                // whatever its caller believed — "compared, never assumed" is the database's to keep too. (The table
                // stacks those epochs left are compared by the sweep's own count, which the host waits on: a stack that a
                // quarantine's void frees AFTER that count is the cash-out of stacks nobody uses', every fifteen seconds —
                // not a reason to throw here: review rs-vb1, L3.)
                return reader.GetBoolean(0) || !reader.GetBoolean(2)
                    ? reader.GetBoolean(0)
                    : throw new InvalidOperationException(
                        $"Slot {slot} cannot be marked swept: {reader.GetInt64(1)} rounds of its earlier epochs are still playing. Sweep until none is left.");
            },
            cancellationToken);

    /// <remarks>
    /// The statement of a heartbeat. The LOOP that sends it — on a connection of its own, outside the pool, so that a pool
    /// emptied by a login storm never fences a healthy host — is the table host's (step P6.2b, measurement M2); until it
    /// exists, this goes through the pool like any statement.
    /// </remarks>
    public Task<StoreAnswer<SlotBeat>> BeatAsync(SlotClaim claim, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        return AskAsync<SlotBeat>(
            """
            WITH beat AS (
                UPDATE game.card_host AS h
                   SET heartbeat_at = clock_timestamp(), suspect_at = NULL
                 WHERE h.slot = $1 AND h.epoch = $2 AND h.incarnation = $3
                RETURNING h.state, h.retire_by
            )
            SELECT b.state,
                   CASE WHEN b.state = 2 THEN (extract(epoch FROM b.retire_by - clock_timestamp()) * 1000)::bigint END,
                   ARRAY(SELECT t.id
                           FROM game.card_table AS t
                          WHERE t.host_slot = $1 AND t.host_epoch = $2 AND t.status = 1 AND t.close_requested_at IS NOT NULL
                          ORDER BY t.id)
              FROM beat AS b
            """,
            Quick,
            parameters => AddClaim(parameters, claim),
            async (reader, token) =>
            {
                if (!await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    return new SlotBeat.Fenced();
                }

                TimeSpan? retireIn = await reader.IsDBNullAsync(1, token).ConfigureAwait(false) ? null : TimeSpan.FromMilliseconds(reader.GetInt64(1));
                return new SlotBeat.Alive((SlotState)reader.GetInt16(0), retireIn, [.. await reader.GetFieldValueAsync<long[]>(2, token).ConfigureAwait(false)]);
            },
            cancellationToken);
    }

    public Task<StoreAnswer<bool>> MarkStoppedAsync(SlotClaim claim, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);

        // True once the slot is stopped under this claim — by this call, or by an earlier one whose answer was lost. Only
        // with no table of the claim open (review rs2, L3: the database's own count, as a release has): a round left in
        // doubt under a CLOSED table does not hold the slot — the resolver ends it.
        return AskAsync(
            """
            WITH asked AS (
                SELECT (SELECT count(*) FROM game.card_table AS t WHERE t.host_slot = $1 AND t.host_epoch = $2 AND t.status = 1) AS open
            ), stopped AS (
                UPDATE game.card_host AS h
                   SET state = 0, retire_by = NULL
                  FROM asked
                 WHERE h.slot = $1 AND h.epoch = $2 AND h.incarnation = $3 AND h.state = 2 AND asked.open = 0
                RETURNING h.slot
            )
            SELECT EXISTS (SELECT 1 FROM stopped)
                   OR EXISTS (SELECT 1 FROM game.card_host AS h WHERE h.slot = $1 AND h.epoch = $2 AND h.incarnation = $3 AND h.state = 0),
                   asked.open,
                   EXISTS (SELECT 1 FROM game.card_host AS h WHERE h.slot = $1 AND h.epoch = $2 AND h.incarnation = $3 AND h.state = 2)
              FROM asked
            """,
            Quick,
            parameters => AddClaim(parameters, claim),
            async (reader, token) =>
            {
                await reader.ReadAsync(token).ConfigureAwait(false);

                // A slot marked stopped with a table of its claim still open would leave that table's players with a
                // host that has let go — the caller is told its bug, and the slot keeps retiring.
                return reader.GetBoolean(0) || !reader.GetBoolean(2)
                    ? reader.GetBoolean(0)
                    : throw new InvalidOperationException(
                        $"Slot {claim.Slot} cannot be marked stopped: {reader.GetInt64(1)} of its tables are open. Close them first.");
            },
            cancellationToken);
    }

    public Task<StoreAnswer<bool>> ReleaseAsync(SlotClaim claim, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        return AskAsync(
            $"""
            WITH asked AS (
                SELECT (SELECT count(*) FROM game.card_round AS r
                         WHERE r.host_slot = $1 AND r.host_epoch = $2 AND r.status = {(short)CardRoundStatus.Playing}) AS live,
                       (SELECT count(*) FROM game.card_table AS t
                         WHERE t.host_slot = $1 AND t.host_epoch = $2 AND t.status = 1) AS open
            ), released AS (
                UPDATE game.card_host AS h
                   SET incarnation = NULL
                  FROM asked
                 WHERE h.slot = $1 AND h.epoch = $2 AND h.incarnation = $3 AND asked.live = 0 AND asked.open = 0
                RETURNING h.slot
            )
            SELECT EXISTS (SELECT 1 FROM released), asked.live, asked.open, {Fence("$1", "$2", "$3")}
              FROM asked
            """,
            Quick,
            parameters => AddClaim(parameters, claim),
            async (reader, token) =>
            {
                await reader.ReadAsync(token).ConfigureAwait(false);

                // A slot let go with a round still playing under it would be held by nobody and swept by nobody (the
                // reaper fences slots that are HELD and silent): the claim is kept, and the caller is told its bug.
                return reader.GetBoolean(0) || !reader.GetBoolean(3)
                    ? reader.GetBoolean(0)
                    : throw new InvalidOperationException(
                        $"Slot {claim.Slot} cannot be released: {reader.GetInt64(1)} rounds of this claim are still playing and {reader.GetInt64(2)} of its tables are open.");
            },
            cancellationToken);
    }

    public Task<StoreAnswer<TableServing>> ReadServingAsync(CancellationToken cancellationToken) =>
        AskAsync(
            """
            SELECT h.slot, h.state, h.epoch, h.incarnation IS NOT NULL, h.ready_at IS NOT NULL,
                   CASE WHEN h.heartbeat_at > '-infinity' THEN (extract(epoch FROM clock_timestamp() - h.heartbeat_at) * 1000)::bigint END,
                   (SELECT count(*) FROM game.card_table AS t WHERE t.host_slot = h.slot AND t.host_epoch = h.epoch AND t.status = 1),
                   NULL::smallint, NULL::boolean
              FROM game.card_host AS h
             UNION ALL
            SELECT NULL, NULL, NULL, NULL, NULL, NULL, NULL, s.game_id, s.open
              FROM game.game_switch AS s
             ORDER BY 1, 8
            """,
            Quick,
            _ => { },
            async (reader, token) =>
            {
                var slots = ImmutableArray.CreateBuilder<SlotRow>();
                var games = ImmutableArray.CreateBuilder<GameSwitch>();
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    if (await reader.IsDBNullAsync(0, token).ConfigureAwait(false))
                    {
                        games.Add(new GameSwitch(reader.GetInt16(7), reader.GetBoolean(8)));
                        continue;
                    }

                    // A slot that never had a heartbeat is as old as can be.
                    var age = await reader.IsDBNullAsync(5, token).ConfigureAwait(false) ? TimeSpan.MaxValue : TimeSpan.FromMilliseconds(reader.GetInt64(5));
                    slots.Add(new SlotRow(
                        reader.GetInt16(0), (SlotState)reader.GetInt16(1), reader.GetInt64(2), reader.GetBoolean(3), reader.GetBoolean(4), age, checked((int)reader.GetInt64(6))));
                }

                return new TableServing(slots.ToImmutable(), games.ToImmutable());
            },
            cancellationToken);

    /// <summary>$1 slot, $2 epoch.</summary>
    private static void AddSlotAndEpoch(NpgsqlParameterCollection parameters, int slot, long epoch)
    {
        parameters.Add(Smallint(slot));
        parameters.Add(Bigint(epoch));
    }

    /// <summary>What a sweep did with one round.</summary>
    private enum Swept
    {
        /// <summary>Voided by this sweep: every hold is back, every seat has its notice.</summary>
        Voided,

        /// <summary>Its void could not be: quarantined.</summary>
        Quarantined,

        /// <summary>Nothing was done: somebody else had ended it — voided, settled or quarantined.</summary>
        Stands,

        /// <summary>Its void, or its quarantine, got no answer: the next pass takes it.</summary>
        Unanswered,
    }
}
