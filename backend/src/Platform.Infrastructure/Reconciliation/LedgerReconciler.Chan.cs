using System.Globalization;
using Games.Chan;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Chan;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Chắn (docs/THIET-KE-CHAN.md §5, §11): a round holds each seat's hold in its own escrow (chan_round_escrow, owner = round id) from the deal
// until ONE settlement — or one void — and every ledger transaction of a round references it (ChanRound, round id): the hold (TableHold), the
// settlement (Settle: the escrow back to the seats with their nets, the rake to the house), the void (VoidRefund: the holds back).
public sealed class ChanReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "Chan";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.ChanRound], [AccountKind.ChanRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.ChanEndedRoundEscrowIsEmpty, ChanEndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.ChanLiveRoundEscrowHoldsItsHolds, ChanLiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.ChanRoundPaidEachSeatItsNet, ChanRoundPaidSql),
        new SqlCheck(ReconciliationCheck.ChanRoundMovesOnlyItsOwn, ChanRoundStrangerSql),
        new SqlCheck(ReconciliationCheck.ChanRoundRakeIsTheHouses, ChanRoundRakeSql),
        new SqlCheck(ReconciliationCheck.ChanGameKeepsItsSchedule, ChanScheduleSql),
        new CollectedCheck(
            ReconciliationCheck.ChanRoundGotWhatItsCardsSay,
            (run, cancellationToken) => CollectChanResettledAsync(run.Connection, run.Transaction, run.Violations, cancellationToken)),
    ];

    /// <summary>How far back rounds are played and settled again: what this one run reads stays small.</summary>
    private static readonly TimeSpan ChanResettleWindow = TimeSpan.FromDays(2);

    // A round settled or voided has emptied its escrow.
    private static readonly string ChanEndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Chan round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.gn, r.status, a.balance),
               count(*) OVER ()
          FROM game.chan_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.ChanRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{ChanRoundRead.Settled}}, {{ChanRoundRead.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A round in play holds in its escrow what its seats hold, and its seats what its row says.
    private static readonly string ChanLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Chan round %s (#%s) in play: its escrow holds %s, its seats hold %s, its row %s',
                      r.id, r.gn, coalesce(a.balance, 0), s.total, h.total),
               count(*) OVER ()
          FROM game.chan_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.ChanRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(x.hold), 0) AS total FROM game.chan_round_seat AS x WHERE x.round_id = r.id) AS s
         CROSS JOIN LATERAL (SELECT coalesce(sum(x), 0) AS total FROM unnest(r.holds) AS x) AS h
         WHERE r.status = {{ChanRoundRead.Playing}} AND (coalesce(a.balance, 0) <> s.total OR s.total <> h.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // What the ledger did to each seat's MAIN account in a round, against its row: debited its hold; settled, credited its hold and its net (a
    // seat that lost its whole hold has no credit); voided, credited its hold; in play, nothing back yet. Both ways: a main account the round's
    // transactions moved without a seat in it is told too.
    private static readonly string ChanRoundPaidSql = $$"""
        SELECT r.id,
               format('Chan round %s (#%s, status %s): %s seats were not moved as their row says, the first is player %s',
                      r.id, r.gn, r.status, count(*), min(coalesce(s.player_id, moved.player_id))),
               count(*) OVER ()
          FROM (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                       sum(e.amount) FILTER (WHERE e.amount > 0) AS credited,
                       sum(-e.amount) FILTER (WHERE e.amount < 0) AS debited
                  FROM ledger.transaction AS t
                  JOIN ledger.entry AS e ON e.transaction_id = t.id
                  JOIN ledger.account AS a ON a.id = e.account_id
                 WHERE t.reference_kind = {{LedgerReferenceKind.ChanRound}}
                   AND a.kind = {{(short)AccountKind.PlayerMain}}
                 GROUP BY t.reference_id, a.owner_id) AS moved
          FULL JOIN game.chan_round_seat AS s ON s.round_id = moved.round_id AND s.player_id = moved.player_id
          JOIN game.chan_round AS r ON r.id = coalesce(s.round_id, moved.round_id)
         WHERE s.player_id IS NULL
            OR coalesce(moved.debited, 0) <> s.hold
            OR (r.status = {{ChanRoundRead.Settled}} AND (s.net IS NULL OR coalesce(moved.credited, 0) <> s.hold + s.net))
            OR (r.status = {{ChanRoundRead.Voided}} AND (s.net IS NOT NULL OR coalesce(moved.credited, 0) <> s.hold))
            OR (r.status = {{ChanRoundRead.Playing}} AND (s.net IS NOT NULL OR coalesce(moved.credited, 0) <> 0))
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // A round's transactions: its hold, its settlement, its void — touching its seats' main accounts, its own escrow, and the house rake account
    // (credited by the settlement only). Anything else that names the round is not its to make.
    private static readonly string ChanRoundStrangerSql = $$"""
        SELECT t.reference_id,
               format('ledger transaction %s (kind %s) of Chan round %s posts %s on account %s of kind %s (owner %s): a round moves only its seats'' main accounts, its escrow and the house rake, by its hold, its settlement or its void',
                      t.id, t.kind, t.reference_id, e.amount, a.id, a.kind, a.owner_id),
               count(*) OVER ()
          FROM ledger.transaction AS t
          JOIN ledger.entry AS e ON e.transaction_id = t.id
          JOIN ledger.account AS a ON a.id = e.account_id
         WHERE t.reference_kind = {{LedgerReferenceKind.ChanRound}}
           AND (t.kind NOT IN ({{(short)TransactionKind.TableHold}}, {{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})
                OR NOT ((a.kind = {{(short)AccountKind.PlayerMain}}
                         AND EXISTS (SELECT 1 FROM game.chan_round_seat AS s WHERE s.round_id = t.reference_id AND s.player_id = a.owner_id))
                        OR (a.kind = {{(short)AccountKind.ChanRoundEscrow}} AND a.owner_id = t.reference_id)
                        OR (a.kind = {{(short)AccountKind.HouseRake}} AND t.kind = {{(short)TransactionKind.Settle}} AND e.amount > 0)))
         ORDER BY t.reference_id, t.id
         LIMIT $1
        """;

    // A settled round's seats: nets and rakes sum to zero — nothing appeared, nothing vanished — the round's row says the same, and the house
    // rake account took exactly the rakes; a round not settled booked no rake.
    private static readonly string ChanRoundRakeSql = $$"""
        SELECT r.id,
               format('Chan round %s (#%s, status %s): its seats'' nets sum to %s and their rakes to %s (its row: %s, %s); the house rake account took %s for it',
                      r.id, r.gn, r.status, k.nets, k.rakes, r.nets, r.rakes, coalesce(x.booked, 0)),
               count(*) OVER ()
          FROM game.chan_round AS r
         CROSS JOIN LATERAL (SELECT coalesce(sum(s.net), 0) AS nets, coalesce(sum(s.rake), 0) AS rakes,
                                    array_agg(s.net ORDER BY s.place) AS net_list, array_agg(s.rake ORDER BY s.place) AS rake_list
                               FROM game.chan_round_seat AS s WHERE s.round_id = r.id) AS k
          LEFT JOIN (SELECT t.reference_id AS round_id, sum(e.amount) AS booked
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = {{(short)AccountKind.HouseRake}}
                      WHERE t.reference_kind = {{LedgerReferenceKind.ChanRound}}
                      GROUP BY t.reference_id) AS x
                 ON x.round_id = r.id
         WHERE (r.status = {{ChanRoundRead.Settled}}
                AND (k.nets + k.rakes <> 0 OR coalesce(x.booked, 0) <> k.rakes
                     OR r.nets IS DISTINCT FROM k.net_list OR r.rakes IS DISTINCT FROM k.rake_list))
            OR (r.status <> {{ChanRoundRead.Settled}} AND coalesce(x.booked, 0) <> 0)
         ORDER BY r.id
         LIMIT $1
        """;

    // A round still in play past its clock — the machine plays a clock run out — or past the end of its play unpaid, beyond the grace: its holds
    // sit in its escrow and its table stands still. now(): the snapshot's own time.
    private static readonly string ChanScheduleSql = $$"""
        SELECT r.id,
               format('Chan round %s (#%s) is still in play %s after %s: its table stands still',
                      r.id, r.gn, date_trunc('second', now() - coalesce(r.ended_at, r.deadline)),
                      CASE WHEN r.ended_at IS NULL THEN 'its clock ran out' ELSE 'its play ended' END),
               count(*) OVER ()
          FROM game.chan_round AS r
         WHERE r.status = {{ChanRoundRead.Playing}}
           AND now() > coalesce(r.ended_at, r.deadline) + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;

    /// <summary>
    /// <see cref="ReconciliationCheck.ChanRoundGotWhatItsCardsSay"/>: every round settled within the window is played AGAIN from its stored deck
    /// and moves by the pure rules (<see cref="ChanRoundStore.Replay"/>) and settled again (<see cref="Settlement.Settle"/>) with its stored
    /// terms, cap and holds — each seat's stored net and rake compared with what the rules give. A round the rules refuse to replay is a
    /// violation too.
    /// </summary>
    /// <returns>The rounds it played again: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectChanResettledAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var rounds = new Dictionary<long, (long Gn, RoundSetup Setup, TableTerms Terms, long Cap, long[] Holds, long StartedMs, long[] Nets, long[] Rakes, List<ChanMoveRow> Moves)>();
        await using (var command = new NpgsqlCommand(
            $$"""
            SELECT r.id, r.gn, r.rule, r.den_lang, r.stake, r.most_points, r.rake_bp, r.cap, r.player_ids, r.holds, r.drawer, r.streaks, r.deck,
                   r.started_ms, r.nets, r.rakes, st.lever, st.order_id, st.target_player, st.deck, st.fed, st.starved
              FROM game.chan_round AS r
              LEFT JOIN game.chan_steer AS st ON st.round_id = r.id
             WHERE r.status = {{ChanRoundRead.Settled}} AND r.settled_at > now() - $1 * interval '1 millisecond'
             ORDER BY r.id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)ChanResettleWindow.TotalMilliseconds });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var rule = (WinRule)reader.GetInt16(2);
                var players = reader.GetFieldValue<long[]>(8);
                // A steered round replays from the deck dealt and the stock policy its flip chose (V322), as the host does.
                var setup = ChanRoundStore.SetupOf(
                    players.Length, reader.GetFieldValue<short[]>(12), reader.GetInt16(10), reader.GetFieldValue<bool[]>(11), rule,
                    reader.IsDBNull(16) ? null : ChanRoundStore.SteerOf(reader, 16));
                var terms = new TableTerms(reader.GetInt64(4), reader.GetInt16(5), reader.GetInt16(3) == 1, rule, reader.GetInt16(6));
                rounds[reader.GetInt64(0)] = (reader.GetInt64(1), setup, terms, reader.GetInt64(7), reader.GetFieldValue<long[]>(9), reader.GetInt64(13),
                    reader.GetFieldValue<long[]>(14), reader.GetFieldValue<long[]>(15), []);
            }
        }

        if (rounds.Count == 0)
        {
            return 0;
        }

        var ids = rounds.Keys.ToArray();
        await using (var command = new NpgsqlCommand(
            "SELECT round_id, seq, kind, place, player_id, command_id, move, at_ms FROM game.chan_move WHERE round_id = ANY ($1) ORDER BY round_id, seq",
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = ids });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds[reader.GetInt64(0)].Moves.Add(new ChanMoveRow(
                    reader.GetInt32(1), reader.GetInt16(2), reader.IsDBNull(3) ? null : reader.GetInt16(3), reader.IsDBNull(4) ? null : reader.GetInt64(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetInt64(7)));
            }
        }

        var broken = 0;
        var listed = 0;
        foreach (var (id, round) in rounds)
        {
            string? detail = null;
            try
            {
                var (opening, changes) = ChanRoundStore.Replay(id, round.Setup, round.StartedMs, round.Moves);
                var played = changes.Count == 0 ? opening : changes[^1].Round;
                if (played.Stage != Stage.Ended)
                {
                    detail = string.Create(CultureInfo.InvariantCulture, $"Chan round {id} (#{round.Gn}) is settled, but its moves leave it unended ({played.Stage})");
                }
                else
                {
                    var given = Settlement.Settle(played, round.Terms, round.Cap, round.Holds);
                    if (!given.Net.SequenceEqual(round.Nets) || !given.Rake.SequenceEqual(round.Rakes))
                    {
                        detail = string.Create(
                            CultureInfo.InvariantCulture,
                            $"Chan round {id} (#{round.Gn}) stores nets {string.Join(',', round.Nets)} and rakes {string.Join(',', round.Rakes)}; its cards and moves give {string.Join(',', given.Net)} and {string.Join(',', given.Rake)}");
                    }
                }
            }
            catch (Exception unreadable) when (unreadable is ArgumentException or InvalidOperationException or FormatException)
            {
                detail = string.Create(CultureInfo.InvariantCulture, $"Chan round {id} (#{round.Gn}) cannot be played again from what it stores: {unreadable.Message}");
            }

            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.ChanRoundGotWhatItsCardsSay, id, detail));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.ChanRoundGotWhatItsCardsSay,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.ChanRoundGotWhatItsCardsSay} are not listed"));
        }

        return rounds.Count;
    }
}
