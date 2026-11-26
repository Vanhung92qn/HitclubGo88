namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// CardSittingPaysBackItsChips (R3) as <see cref="Platform.Infrastructure.Reconciliation.LedgerReconciler"/> sent it before its sittings
/// were inlined (NOT MATERIALIZED, docs/THIET-KE-VONG-DOI-DU-LIEU.md §13.2), WORD FOR WORD as it reached the database at 5fd4814f — its
/// comment lines with it. Named twice, the sittings were computed once and guessed at 2,944 rows for production's 246,075, and the
/// rounds read from every one of them: the whole check 4.2 s a run (2026-11-26). $1 the most lines listed.
/// </summary>
internal static class CardSittingPaidBackBeforeInlining
{
    public const string Sql = """
        WITH sitting AS (
            SELECT s.id, s.player_id, s.table_id, s.seated_at, s.left_at
              FROM game.card_seat AS s
              JOIN game.card_table AS t ON t.id = s.table_id
              JOIN game.card_game AS g ON g.game_id = t.game_id AND g.money_model = 2
             WHERE s.left_at IS NOT NULL
        ), transfers AS (
            SELECT t.reference_id AS id, a.owner_id AS player_id,
                   coalesce(sum(e.amount) FILTER (WHERE t.kind = 24), 0) AS bought,
                   -sum(e.amount) FILTER (WHERE t.kind = 25) AS paid
              FROM ledger.transaction AS t
              -- LATERAL … OFFSET 0 is a fence for the planner, not a slip (the comment above): joined plainly, this check
              -- reads every entry on every table stack again — the whole check 3.5–8.7 s a run on production.
              CROSS JOIN LATERAL (SELECT en.account_id, en.amount
                                    FROM ledger.entry AS en
                                   WHERE en.transaction_id = t.id
                                  OFFSET 0) AS e
              JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = 3
             WHERE t.reference_kind = 10
               AND t.kind IN (24, 25)
             GROUP BY t.reference_id, a.owner_id
        ), rounds AS (
            SELECT st.id,
                   coalesce(sum(seat.net) FILTER (WHERE r.status = 2), 0) AS won,
                   count(*) FILTER (WHERE r.status IN (1, 4)) AS live,
                   max(r.ended_at) AS ended
              FROM game.card_round AS r
              JOIN game.card_round_seat AS seat ON seat.round_id = r.id
              JOIN sitting AS st ON st.player_id = seat.player_id AND st.table_id = r.table_id
                                AND r.held_at >= st.seated_at AND r.held_at <= st.left_at
             WHERE r.money_model = 2
             GROUP BY st.id
        ), money AS (
            SELECT st.id, st.player_id, st.left_at, coalesce(x.bought, 0) AS bought, x.paid,
                   coalesce(rd.won, 0) AS won, coalesce(rd.live, 0) AS live, rd.ended
              FROM sitting AS st
              LEFT JOIN transfers AS x ON x.id = st.id AND x.player_id = st.player_id
              LEFT JOIN rounds AS rd ON rd.id = st.id
        )
        SELECT m.id,
               format('sitting %s of player %s bought %s and won %s in its rounds, and %s',
                      m.id, m.player_id, m.bought, m.won,
                      CASE WHEN m.paid IS NULL THEN format('nothing was paid back %s after it ended', date_trunc('second', now() - greatest(m.left_at, m.ended)))
                           ELSE format('its cash-out paid back %s: %s is not accounted for', m.paid, m.bought + m.won - m.paid) END),
               count(*) OVER ()
          FROM money AS m
         WHERE m.live = 0
           AND m.bought + m.won <> coalesce(m.paid, 0)
           AND (m.paid IS NOT NULL
                OR greatest(m.left_at, m.ended) < now() - 120000 * interval '1 millisecond')
         ORDER BY m.id
         LIMIT $1
        """;
}
