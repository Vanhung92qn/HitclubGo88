using Platform.Infrastructure.Reconciliation;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// Two checks of the reconciliation as <see cref="LedgerReconciler"/> sent them before each read the last sitting of one
/// player at a time (docs/THIET-KE-VONG-DOI-DU-LIEU.md §12, step 8c), WORD FOR WORD as they reached the database at 66ecad22:
/// R1, the table stack is explained (CardStackIsExplained), and R4, a stack of the hold model holds its live holds
/// (CardTableStackHoldsItsLiveHolds). Both read the last sitting of EVERY player first. $1 the most lines listed.
/// </summary>
internal static class CardStackChecksBeforeLastSittingOf
{
    /// <summary>R1: (subject, detail, how many).</summary>
    public const string R1 = """
        WITH last AS (
            SELECT DISTINCT ON (s.player_id) s.player_id, s.id AS sitting, s.table_id, s.seated_at, s.left_at, coalesce(g.money_model, 1) AS model
              FROM game.card_seat AS s
              JOIN game.card_table AS t ON t.id = s.table_id
              LEFT JOIN game.card_game AS g ON g.game_id = t.game_id
             ORDER BY s.player_id, s.id DESC
        )
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (
            SELECT a.owner_id,
                   format('player %s: the table stack holds %s, and its open sitting %s bought %s and won %s in its rounds: %s is not accounted for',
                          a.owner_id, a.balance, last.sitting, o.bought, o.won, a.balance - o.bought - o.won)
              FROM ledger.account AS a
              JOIN last ON last.player_id = a.owner_id AND last.model = 2 AND last.left_at IS NULL
             CROSS JOIN LATERAL (
                   SELECT coalesce((SELECT sum(e.amount)
                                      FROM ledger.transaction AS t
                                      JOIN ledger.entry AS e ON e.transaction_id = t.id AND e.account_id = a.id
                                     WHERE t.reference_kind = 10 AND t.reference_id = last.sitting
                                       AND t.kind = 24), 0) AS bought,
                          coalesce((SELECT sum(seat.net)
                                      FROM game.card_round AS r
                                      JOIN game.card_round_seat AS seat ON seat.round_id = r.id AND seat.player_id = a.owner_id
                                     WHERE r.table_id = last.table_id AND r.money_model = 2
                                       AND r.status = 2 AND r.held_at >= last.seated_at), 0) AS won) AS o
             WHERE a.kind = 3 AND a.balance <> o.bought + o.won
            UNION ALL
            SELECT a.owner_id,
                   format('player %s: the table stack holds %s and nothing explains it — no open seat, no round playing or quarantined holds it, and its last sitting %s, at a table of the table stack, ended %s ago: its cash-out (tx:card-cashout:%s) %s',
                          a.owner_id, a.balance, last.sitting, date_trunc('second', now() - last.left_at), last.sitting,
                          CASE WHEN EXISTS (SELECT 1 FROM ledger.transaction AS t WHERE t.idempotency_key = 'tx:card-cashout:' || last.sitting)
                               THEN 'is applied: something else put these chips there after it'
                               ELSE 'never ran' END)
              FROM ledger.account AS a
              JOIN last ON last.player_id = a.owner_id AND last.model = 2 AND last.left_at IS NOT NULL
             WHERE a.kind = 3 AND a.balance > 0
               AND NOT EXISTS (SELECT 1 FROM game.card_round AS r
                                 JOIN game.card_round_seat AS dealt ON dealt.round_id = r.id
                                WHERE dealt.player_id = a.owner_id
                                  AND r.status IN (1, 4))
               AND greatest(last.left_at,
                            (SELECT max(r.ended_at) FROM game.card_round AS r
                               JOIN game.card_round_seat AS dealt ON dealt.round_id = r.id
                              WHERE dealt.player_id = a.owner_id AND r.money_model = 2))
                   < now() - 120000 * interval '1 millisecond'
               ) AS v(subject, detail)
         ORDER BY v.subject
         LIMIT $1
        """;

    /// <summary>R4: (subject, detail, how many).</summary>
    public const string R4 = """
        WITH last AS (
            SELECT DISTINCT ON (s.player_id) s.player_id, s.id AS sitting, s.table_id, s.seated_at, s.left_at, coalesce(g.money_model, 1) AS model
              FROM game.card_seat AS s
              JOIN game.card_table AS t ON t.id = s.table_id
              LEFT JOIN game.card_game AS g ON g.game_id = t.game_id
             ORDER BY s.player_id, s.id DESC
        )
        SELECT coalesce(a.owner_id, h.player_id),
               format('player %s: the table stack holds %s, and the rounds playing or quarantined hold %s of theirs (%s)',
                      coalesce(a.owner_id, h.player_id), coalesce(a.balance, 0), coalesce(h.held, 0), coalesce(h.rounds, 'no round')),
               count(*) OVER ()
          FROM (SELECT s.owner_id, s.balance FROM ledger.account AS s WHERE s.kind = 3) AS a
          FULL JOIN (SELECT seat.player_id, sum(seat.hold) AS held, string_agg('round ' || r.id, ', ' ORDER BY r.id) AS rounds
                       FROM game.card_round AS r
                       JOIN game.card_round_seat AS seat ON seat.round_id = r.id
                      WHERE r.status IN (1, 4)
                        AND r.money_model = 1
                      GROUP BY seat.player_id) AS h
                 ON h.player_id = a.owner_id
         WHERE coalesce(a.balance, 0) <> coalesce(h.held, 0)
           AND NOT EXISTS (SELECT 1 FROM last
                            WHERE last.player_id = coalesce(a.owner_id, h.player_id) AND last.model = 2)
         ORDER BY 1
         LIMIT $1
        """;
}
