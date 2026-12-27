using System.Globalization;
using Games.NumberGame;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.NumberGame;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Number Game 609 (docs/cong/go88/HOP-DONG-NUMBER-GAME.md; the money path of NumberGameRoundStore): a round of three windows keeps all its
// money in ONE escrow (number_game_round_escrow, owner = round id) and every ledger transaction of it references the round
// (NumberGameRound, round id). A window is paid on its own, so a live round's escrow holds the stakes of the windows still to come; a
// position belongs to the window that SETTLES its bets — a Warrior bet of the first window to the third's.
public sealed class NumberGameReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "NumberGame";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } =
        new([LedgerReferenceKind.NumberGameRound], [AccountKind.NumberGameRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.NumberGameEndedRoundEscrowIsEmpty, EndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.NumberGameLiveRoundEscrowHoldsItsBets, LiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.NumberGamePositionsEqualTheirBets, PositionsSql),
        new SqlCheck(ReconciliationCheck.NumberGameRoundPaidEachPlayerItsReturn, RoundPaidSql),
        new SqlCheck(ReconciliationCheck.NumberGameKeepsItsSchedule, ScheduleSql),
        new CollectedCheck(
            ReconciliationCheck.NumberGameWindowGotWhatItsBallsSay,
            (run, cancellationToken) => CollectResettledAsync(run.Connection, run.Transaction, run.Violations, cancellationToken)),
    ];

    /// <summary>How far back windows are settled again: what this one run reads stays small (six tables, about 5 000 rounds a day).</summary>
    private static readonly TimeSpan ResettleWindow = TimeSpan.FromDays(1);

    /// <summary>One window read back out of the database: the board it ran on, the balls out by its close, and what it stored.</summary>
    private sealed record Window(short TableId, short Segment, List<int> Balls, Dictionary<long, long> Stored, List<NumberGamePlacedBet> Bets);

    /// <summary>
    /// <see cref="ReconciliationCheck.NumberGameWindowGotWhatItsBallsSay"/>: every window settled within the window of this check is settled
    /// AGAIN by the rules (<see cref="NumberGameRules.SettleSegment"/>) from the balls its round had drawn by then and the bets it settles —
    /// each at the rate it was taken at —, and each player's stored return compared with what the rules give. A window the rules refuse to
    /// read — balls that are not of its board, or not all different — is a violation too.
    /// </summary>
    /// <returns>The windows it settled again: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectResettledAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var windows = new Dictionary<long, Window>();
        var span = new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)ResettleWindow.TotalMilliseconds };
        await using (var command = new NpgsqlCommand(
            $"""
            SELECT s.id, s.table_id, s.segment, p.player_id, coalesce(p.returned, -1),
                   (SELECT array_agg(d.ball ORDER BY d.segment)
                      FROM game.number_game_segment AS d
                     WHERE d.round_id = s.round_id AND d.segment <= s.segment AND d.ball IS NOT NULL)
              FROM game.number_game_segment AS s
              JOIN game.number_game_round_player AS p ON p.segment_id = s.id
             WHERE s.status = {(short)NumberGameSegmentStatus.Settled} AND s.settled_at > now() - $1 * interval '1 millisecond'
             ORDER BY s.id, p.player_id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(span);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetInt64(0);
                if (!windows.TryGetValue(id, out var window))
                {
                    windows[id] = window = new Window(
                        reader.GetInt16(1),
                        reader.GetInt16(2),
                        reader.IsDBNull(5) ? [] : [.. reader.GetFieldValue<short[]>(5).Select(ball => (int)ball)],
                        [],
                        []);
                }

                window.Stored[reader.GetInt64(3)] = reader.GetInt64(4);
            }
        }

        if (windows.Count == 0)
        {
            return 0;
        }

        await using (var command = new NpgsqlCommand(
            """
            SELECT b.settle_segment_id, b.player_id, b.bet_kind, b.bet_index, b.segment, b.amount, b.rate
              FROM game.number_game_bet AS b
             WHERE b.settle_segment_id = ANY ($1)
             ORDER BY b.settle_segment_id, b.id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = windows.Keys.ToArray() });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                windows[reader.GetInt64(0)].Bets.Add(new NumberGamePlacedBet(
                    reader.GetInt64(1),
                    new NumberGameBet((NumberGameBetKind)reader.GetInt16(2), reader.GetInt16(3)),
                    reader.GetInt16(4),
                    reader.GetInt64(5),
                    reader.GetInt16(6)));
            }
        }

        long broken = 0;
        var listed = 0;
        foreach (var (id, window) in windows.OrderBy(pair => pair.Key))
        {
            string? detail = null;
            try
            {
                var board = NumberGameBoard.Of(NumberGameTable.ById(window.TableId).Variant);
                var given = NumberGameRules
                    .SettleSegment(NumberGamePool.After(board, window.Balls), window.Segment, window.Bets)
                    .ReturnedByPlayer;
                var wrong = window.Stored.Where(stored => given.GetValueOrDefault(stored.Key, -1) != stored.Value).ToList();
                if (wrong.Count > 0)
                {
                    detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Number game 609 window {id} (table {window.TableId}, segment {window.Segment}): {wrong.Count} players store "
                        + $"another return than its balls give, the first is player {wrong[0].Key} — {wrong[0].Value} stored, "
                        + $"{given.GetValueOrDefault(wrong[0].Key, -1)} by the balls");
                }
            }
            catch (Exception unreadable) when (unreadable is ArgumentException or InvalidOperationException)
            {
                detail = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Number game 609 window {id} cannot be settled again from what it stores: {unreadable.Message}");
            }

            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.NumberGameWindowGotWhatItsBallsSay, id, detail));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.NumberGameWindowGotWhatItsBallsSay,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.NumberGameWindowGotWhatItsBallsSay} are not listed"));
        }

        return windows.Count;
    }

    // A round settled or refunded has emptied its escrow.
    private static readonly string EndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Number game 609 round %s (table %s #%s, status %s) has ended, but its escrow holds %s',
                      r.id, r.table_id, r.counter, r.status, a.balance),
               count(*) OVER ()
          FROM game.number_game_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.NumberGameRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)NumberGameRoundStatus.Settled}}, {{(short)NumberGameRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live round's escrow holds exactly the stakes of its positions that have not been paid — a window at a time is paid, so the windows
    // still to come keep theirs — and those positions hold what their windows' bets staked.
    private static readonly string LiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Number game 609 round %s (table %s #%s, status %s): its escrow holds %s, the stakes it has not paid sum to %s, the bets behind them to %s',
                      r.id, r.table_id, r.counter, r.status, coalesce(a.balance, 0), p.total, b.total),
               count(*) OVER ()
          FROM game.number_game_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.NumberGameRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total
                               FROM game.number_game_round_player AS pos
                               JOIN game.number_game_segment AS w ON w.id = pos.segment_id
                              WHERE w.round_id = r.id AND pos.returned IS NULL) AS p
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total
                               FROM game.number_game_bet AS bet
                               JOIN game.number_game_round_player AS pos
                                 ON pos.segment_id = bet.settle_segment_id AND pos.player_id = bet.player_id
                              WHERE bet.round_id = r.id AND pos.returned IS NULL) AS b
         WHERE r.status IN ({{(short)NumberGameRoundStatus.Running}}, {{(short)NumberGameRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> p.total OR p.total <> b.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position's stake is the sum of the bets its window settles, both ways.
    private const string PositionsSql = """
        SELECT coalesce(p.segment_id, s.settle_segment_id),
               format('Number game 609 window %s: %s players hold a position that is not the sum of the bets it settles, the first is player %s',
                      coalesce(p.segment_id, s.settle_segment_id), count(*), min(coalesce(p.player_id, s.player_id))),
               count(*) OVER ()
          FROM game.number_game_round_player AS p
          FULL JOIN (SELECT bet.settle_segment_id, bet.player_id, sum(bet.amount) AS amount
                       FROM game.number_game_bet AS bet
                      GROUP BY bet.settle_segment_id, bet.player_id) AS s
                 ON s.settle_segment_id = p.segment_id AND s.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(s.amount, 0)
         GROUP BY coalesce(p.segment_id, s.settle_segment_id)
         ORDER BY 1
         LIMIT $1
        """;

    // What the ledger did to each player's MAIN account in a round, against its rows: debited all they staked across its three windows, and
    // credited what those windows stored for them — a settled window its return, a voided one the stake, a window still to run nothing. And
    // the other way (the lead's review of Bát Môn, 2026-12-17): every entry of a round's transaction made in the window
    // (HouseFundWindowOpens, LedgerReconciler.Window.cs) is on the main account of one of its players, on its own escrow or on the house's
    // capital — the only accounts its bets, settlements and refund move (NumberGameRoundStore).
    private static readonly string RoundPaidSql = $$"""
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT r.id AS subject,
                       format('Number game 609 round %s (table %s #%s, status %s): %s players were not moved as their positions say, the first is player %s',
                              r.id, r.table_id, r.counter, r.status, count(*), min(p.player_id)) AS detail
                  FROM game.number_game_round AS r
                  JOIN (SELECT w.round_id, pos.player_id,
                               sum(pos.stake) AS staked,
                               sum(pos.returned) FILTER (WHERE pos.returned IS NOT NULL) AS owed,
                               count(*) FILTER (WHERE pos.returned IS NULL) AS waiting
                          FROM game.number_game_round_player AS pos
                          JOIN game.number_game_segment AS w ON w.id = pos.segment_id
                         GROUP BY w.round_id, pos.player_id) AS p ON p.round_id = r.id
                  LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                                    sum(e.amount) FILTER (WHERE e.amount > 0) AS credited,
                                    sum(-e.amount) FILTER (WHERE e.amount < 0) AS debited
                               FROM ledger.transaction AS t
                               JOIN ledger.entry AS e ON e.transaction_id = t.id
                               JOIN ledger.account AS a ON a.id = e.account_id
                              WHERE t.reference_kind = {{LedgerReferenceKind.NumberGameRound}}
                                AND a.kind = {{(short)AccountKind.PlayerMain}}
                              GROUP BY t.reference_id, a.owner_id) AS moved
                         ON moved.round_id = r.id AND moved.player_id = p.player_id
                 WHERE coalesce(moved.debited, 0) <> p.staked
                    OR coalesce(moved.credited, 0) <> coalesce(p.owed, 0)
                    OR (r.status IN ({{(short)NumberGameRoundStatus.Settled}}, {{(short)NumberGameRoundStatus.Voided}}) AND p.waiting > 0)
                 GROUP BY r.id
                UNION ALL
                SELECT t.reference_id,
                       format('Number game 609 round %s%s: ledger transaction %s moves %s accounts that are none of its players'' main accounts, its escrow or the house''s capital, the first is account %s (kind %s, owner %s) by %s',
                              t.reference_id, CASE WHEN r.id IS NULL THEN ' (no such round)' ELSE '' END, t.id, count(*),
                              (array_agg(a.id ORDER BY a.id))[1], (array_agg(a.kind ORDER BY a.id))[1],
                              (array_agg(a.owner_id ORDER BY a.id))[1], (array_agg(e.amount ORDER BY a.id))[1])
                  FROM ledger.transaction AS t
                  JOIN ledger.entry AS e ON e.transaction_id = t.id
                  JOIN ledger.account AS a ON a.id = e.account_id
                  LEFT JOIN game.number_game_round AS r ON r.id = t.reference_id
                 WHERE t.reference_kind = {{LedgerReferenceKind.NumberGameRound}} AND t.created_at >= {{HouseFundWindowOpens}}
                   AND (r.id IS NULL
                        OR NOT (a.kind = {{(short)AccountKind.HouseCapital}}
                                OR (a.kind = {{(short)AccountKind.NumberGameRoundEscrow}} AND a.owner_id = r.id)
                                OR (a.kind = {{(short)AccountKind.PlayerMain}}
                                    AND EXISTS (SELECT 1
                                                  FROM game.number_game_round_player AS pos
                                                  JOIN game.number_game_segment AS w ON w.id = pos.segment_id
                                                 WHERE w.round_id = r.id AND pos.player_id = a.owner_id))))
                 GROUP BY t.reference_id, r.id, t.id) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // No round is still live past its last window's close and the grace: its stakes would sit in its escrow.
    private static readonly string ScheduleSql = $$"""
        SELECT r.id,
               format('Number game 609 round %s (table %s #%s) is still live (status %s) %s after its last window was due to close: the table stands still',
                      r.id, r.table_id, r.counter, r.status,
                      date_trunc('second', now() - (r.opens_at + r.segment_seconds * {{NumberGameGame.Segments}} * interval '1 second'))),
               count(*) OVER ()
          FROM game.number_game_round AS r
         WHERE r.status IN ({{(short)NumberGameRoundStatus.Running}}, {{(short)NumberGameRoundStatus.Voiding}})
           AND now() > r.opens_at + r.segment_seconds * {{NumberGameGame.Segments}} * interval '1 second'
                     + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}
