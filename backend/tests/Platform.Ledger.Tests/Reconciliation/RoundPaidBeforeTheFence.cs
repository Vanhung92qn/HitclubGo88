namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// RoundPaidEachPlayerItsOutcome as <see cref="Platform.Infrastructure.Reconciliation.LedgerReconciler"/> sent it before its paid side
/// was fenced to start from the rounds' own settlements (docs/THIET-KE-VONG-DOI-DU-LIEU.md §13), WORD FOR WORD as it reached the
/// database at ea587dd3. Production planned it from the 468 player mains: every entry of every game on them, a transaction probe each —
/// 8.5 s and 13.8 million buffers a run (2026-11-26). $1 the most lines listed.
/// </summary>
internal static class RoundPaidBeforeTheFence
{
    public const string Sql = """
        SELECT r.id,
               format('round %s (session %s, status %s): %s players were not paid what their position says, the first is player %s',
                      r.id, r.sid, r.status, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.round AS r
          JOIN game.round_player AS p ON p.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id, sum(e.amount) AS amount
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = 2
                        AND t.kind IN (21, 22)
                        AND a.kind = 1
                      GROUP BY t.reference_id, a.owner_id) AS paid
                 ON paid.round_id = r.id AND paid.player_id = p.player_id
         WHERE (r.status = 3 AND coalesce(paid.amount, 0) <> p.refund + p.payout)
            OR (r.status = 4 AND coalesce(paid.amount, 0) <> p.stake)
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;
}
