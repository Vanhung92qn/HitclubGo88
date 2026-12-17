using System.Globalization;
using Games.BatMon;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BatMon;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Bát Môn 601 (docs/cong/go88/HOP-DONG-BAT-MON.md §8.2; the money path of BatMonRoundStore): its rounds keep their money in their own escrow
// (batmon_round_escrow, owner = round id) and every ledger transaction of a round references it (BatMonRound, round id). A pop's shares are
// the jackpot's own transactions (JackpotPop, from the house), checked by the jackpot's set: a round's return here never holds them.
public sealed class BatMonReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "BatMon";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.BatMonRound], [AccountKind.BatMonRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.BatMonEndedRoundEscrowIsEmpty, EndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.BatMonLiveRoundEscrowHoldsItsBets, LiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.BatMonPositionsEqualTheirBets, PositionsSql),
        new SqlCheck(ReconciliationCheck.BatMonRoundPaidEachPlayerItsReturn, RoundPaidSql),
        new SqlCheck(ReconciliationCheck.BatMonGameKeepsItsSchedule, ScheduleSql),
        new CollectedCheck(
            ReconciliationCheck.BatMonRoundGotWhatItsWheelsSay,
            (run, cancellationToken) => CollectResettledAsync(run.Connection, run.Transaction, run.Violations, cancellationToken)),
    ];

    /// <summary>How far back rounds are settled again: what this one run reads stays small.</summary>
    private static readonly TimeSpan ResettleWindow = TimeSpan.FromDays(2);

    /// <summary>
    /// <see cref="ReconciliationCheck.BatMonRoundGotWhatItsWheelsSay"/>: every round settled within the window is settled AGAIN by the game's
    /// rules (<see cref="RoundRules.Settle"/>) from its stored cells, its X2 cells and its bets, and each player's stored return compared with
    /// what the rules give. A round the rules refuse to read — a cell off its wheel, a bet past the gate's limit — is a violation too.
    /// </summary>
    /// <returns>The rounds it settled again: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectResettledAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var rounds = new Dictionary<long, (short[] Cells, short[] Bonus, Dictionary<long, long> Stored, List<PlacedBet> Bets)>();
        var window = new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)ResettleWindow.TotalMilliseconds };
        await using (var command = new NpgsqlCommand(
            $"""
            SELECT r.id, r.result, r.bonus, p.player_id, coalesce(p.returned, -1)
              FROM game.batmon_round AS r
              JOIN game.batmon_round_player AS p ON p.round_id = r.id
             WHERE r.status = {(short)BatMonRoundStatus.Settled} AND r.settled_at > now() - $1 * interval '1 millisecond'
             ORDER BY r.id, p.player_id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(window);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetInt64(0);
                if (!rounds.TryGetValue(id, out var round))
                {
                    rounds[id] = round = (
                        reader.IsDBNull(1) ? [] : reader.GetFieldValue<short[]>(1),
                        reader.IsDBNull(2) ? [] : reader.GetFieldValue<short[]>(2),
                        [],
                        []);
                }

                round.Stored[reader.GetInt64(3)] = reader.GetInt64(4);
            }
        }

        if (rounds.Count == 0)
        {
            return 0;
        }

        await using (var command = new NpgsqlCommand(
            """
            SELECT b.round_id, b.player_id, b.gate, b.amount
              FROM game.batmon_bet AS b
             WHERE b.round_id = ANY ($1)
             ORDER BY b.round_id, b.id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds.Keys.ToArray() });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds[reader.GetInt64(0)].Bets.Add(new PlacedBet(reader.GetInt64(1), reader.GetInt16(2), reader.GetInt64(3)));
            }
        }

        long broken = 0;
        var listed = 0;
        foreach (var (id, round) in rounds.OrderBy(pair => pair.Key))
        {
            string? detail = null;
            try
            {
                var outcome = Outcome.OfCells([.. round.Cells.Select(cell => (int)cell)]);
                var bonus = BonusCells.OfCells([.. round.Bonus.Select(cell => (int)cell)]);
                var given = RoundRules.Settle(outcome, bonus, round.Bets).ReturnedByPlayer;
                var wrong = round.Stored.Where(stored => given.GetValueOrDefault(stored.Key, -1) != stored.Value).ToList();
                if (wrong.Count > 0)
                {
                    detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Bát Môn round {id}: {wrong.Count} players store another return than its wheels give, the first is player "
                        + $"{wrong[0].Key} — {wrong[0].Value} stored, {given.GetValueOrDefault(wrong[0].Key, -1)} by the wheels");
                }
            }
            catch (ArgumentException unreadable)
            {
                detail = string.Create(CultureInfo.InvariantCulture, $"Bát Môn round {id} cannot be settled again from what it stores: {unreadable.Message}");
            }

            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.BatMonRoundGotWhatItsWheelsSay, id, detail));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.BatMonRoundGotWhatItsWheelsSay,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.BatMonRoundGotWhatItsWheelsSay} are not listed"));
        }

        return rounds.Count;
    }

    // A round settled or refunded has emptied its escrow.
    private static readonly string EndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Bát Môn round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.counter, r.status, a.balance),
               count(*) OVER ()
          FROM game.batmon_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.BatMonRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)BatMonRoundStatus.Settled}}, {{(short)BatMonRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live round's escrow holds exactly its bets, and its positions hold them too: the three records of its stakes.
    private static readonly string LiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Bát Môn round %s (#%s, status %s): its escrow holds %s, its bets sum to %s, its positions to %s',
                      r.id, r.counter, r.status, coalesce(a.balance, 0), b.total, p.total),
               count(*) OVER ()
          FROM game.batmon_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.BatMonRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.batmon_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.batmon_round_player AS pos WHERE pos.round_id = r.id) AS p
         WHERE r.status IN ({{(short)BatMonRoundStatus.Open}}, {{(short)BatMonRoundStatus.Closed}}, {{(short)BatMonRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position's stake is the sum of its player's bets in the round, both ways.
    private const string PositionsSql = """
        SELECT coalesce(p.round_id, s.round_id),
               format('Bát Môn round %s: %s players hold a position that is not the sum of their bets, the first is player %s',
                      coalesce(p.round_id, s.round_id), count(*), min(coalesce(p.player_id, s.player_id))),
               count(*) OVER ()
          FROM game.batmon_round_player AS p
          FULL JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                       FROM game.batmon_bet AS bet
                      GROUP BY bet.round_id, bet.player_id) AS s
                 ON s.round_id = p.round_id AND s.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(s.amount, 0)
         GROUP BY coalesce(p.round_id, s.round_id)
         ORDER BY 1
         LIMIT $1
        """;

    // What the ledger did to each player's MAIN account in a round, against its rows: debited all they staked, and credited what the round
    // stored for them — a settled round its return (every player of it has one), a refunded round the stake, a live round nothing yet. A loser
    // is credited nothing, and has no entry for it. A pop's share is not here: it is the jackpot's transaction, not the round's.
    private static readonly string RoundPaidSql = $$"""
        SELECT r.id,
               format('Bát Môn round %s (#%s, status %s): %s players were not moved as their position says, the first is player %s',
                      r.id, r.counter, r.status, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.batmon_round AS r
          JOIN game.batmon_round_player AS p ON p.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                            sum(e.amount) FILTER (WHERE e.amount > 0) AS credited,
                            sum(-e.amount) FILTER (WHERE e.amount < 0) AS debited
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.BatMonRound}}
                        AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS moved
                 ON moved.round_id = r.id AND moved.player_id = p.player_id
         WHERE coalesce(moved.debited, 0) <> p.stake
            OR (r.status = {{(short)BatMonRoundStatus.Settled}} AND (p.returned IS NULL OR coalesce(moved.credited, 0) <> p.returned))
            OR (r.status = {{(short)BatMonRoundStatus.Voided}} AND coalesce(moved.credited, 0) <> p.stake)
            OR (r.status NOT IN ({{(short)BatMonRoundStatus.Settled}}, {{(short)BatMonRoundStatus.Voided}})
                AND (p.returned IS NOT NULL OR coalesce(moved.credited, 0) <> 0))
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // No round is still live past its settlement time and the grace: its stakes would sit in its escrow.
    private static readonly string ScheduleSql = $$"""
        SELECT r.id,
               format('Bát Môn round %s (#%s) is still live (status %s) %s after it was due to settle: the game stands still',
                      r.id, r.counter, r.status, date_trunc('second', now() - r.settles_at)),
               count(*) OVER ()
          FROM game.batmon_round AS r
         WHERE r.status IN ({{(short)BatMonRoundStatus.Open}}, {{(short)BatMonRoundStatus.Closed}}, {{(short)BatMonRoundStatus.Voiding}})
           AND now() > r.settles_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}
