using Platform.Core.Ledger;
using Platform.Infrastructure.Tables;

namespace Platform.Infrastructure.Reconciliation;

// The card tables (docs/THIET-KE-P6.md §5.17; step P6.2b): every check reads the rows of game.card_* against the ledger's
// own entries, in the same read-only REPEATABLE READ snapshot as the ledger's checks — a hold, a settlement or a void
// commits its rows and its entries together, so a snapshot sees both or neither. Each names the round (or the player,
// or the ledger transaction) that breaks it, and says what the rows say against what the ledger posted.
public sealed partial class LedgerReconciler
{
    /// <summary>
    /// How long a round may play under its CLOSED table before it is reported in doubt: the resolver's grace
    /// (<see cref="CardTableStore.DoubtGrace"/>) and two of its passes, 15 s apart (§5.16).
    /// </summary>
    public static readonly TimeSpan CardRoundInDoubtAfter = CardTableStore.DoubtGrace + TimeSpan.FromSeconds(30);

    // Every table stack holds exactly the holds of its player's rounds that are playing or quarantined — both ways: money
    // in a stack that no such round explains, and such a round whose hold is not in the stack. "At least" is the brake's
    // word inside a transaction; here it is "exactly" (the money a fault buried shows here first).
    private static readonly string CardTableStackSql = $$"""
        SELECT coalesce(a.owner_id, h.player_id),
               format('player %s: the table stack holds %s, and the rounds playing or quarantined hold %s of theirs (%s)',
                      coalesce(a.owner_id, h.player_id), coalesce(a.balance, 0), coalesce(h.held, 0), coalesce(h.rounds, 'no round')),
               count(*) OVER ()
          FROM (SELECT s.owner_id, s.balance FROM ledger.account AS s WHERE s.kind = {{(short)AccountKind.PlayerTableStack}}) AS a
          FULL JOIN (SELECT seat.player_id, sum(seat.hold) AS held, string_agg('round ' || r.id, ', ' ORDER BY r.id) AS rounds
                       FROM game.card_round AS r
                       JOIN game.card_round_seat AS seat ON seat.round_id = r.id
                      WHERE r.status IN ({{(short)CardRoundStatus.Playing}}, {{(short)CardRoundStatus.Quarantined}})
                      GROUP BY seat.player_id) AS h
                 ON h.player_id = a.owner_id
         WHERE coalesce(a.balance, 0) <> coalesce(h.held, 0)
         ORDER BY 1
         LIMIT $1
        """;

    // What each ledger transaction of a round posted, account by account, against what the round's rows say it posts:
    // the hold — each seat's main −hold and its OWN table stack +hold; the settlement — each seat's stack −hold, its main
    // +(hold + net) (nothing when that is 0: a zero entry is not posted), and the round's rake on the pending account its id
    // names; the void — each seat's stack −hold and main +hold. Per account and per player, not per total: a hold that took
    // A's main twice and B's not at all sums right, and is found here.
    private static readonly string CardRoundPostingsSql = $$"""
        WITH tx AS (
            SELECT t.id, t.kind, t.reference_id AS round_id
              FROM ledger.transaction AS t
             WHERE t.reference_kind = {{LedgerReferenceKind.TableRound}}
               AND t.kind IN ({{(short)TransactionKind.TableHold}}, {{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})
        ), expected AS (
            SELECT tx.round_id, tx.id AS transaction_id, a.id AS account_id, sum(x.amount) AS amount
              FROM tx
              JOIN game.card_round_seat AS seat ON seat.round_id = tx.round_id
             CROSS JOIN LATERAL (VALUES
                     ({{(short)AccountKind.PlayerMain}}, CASE tx.kind WHEN {{(short)TransactionKind.TableHold}} THEN -seat.hold
                                                                      WHEN {{(short)TransactionKind.VoidRefund}} THEN seat.hold
                                                                      ELSE seat.hold + seat.net END),
                     ({{(short)AccountKind.PlayerTableStack}}, CASE tx.kind WHEN {{(short)TransactionKind.TableHold}} THEN seat.hold ELSE -seat.hold END)
                 ) AS x(kind, amount)
              JOIN ledger.account AS a ON a.kind = x.kind AND a.owner_id = seat.player_id AND a.asset = 1
             GROUP BY tx.round_id, tx.id, a.id
            UNION ALL
            SELECT tx.round_id, tx.id, a.id, r.rake
              FROM tx
              JOIN game.card_round AS r ON r.id = tx.round_id
              JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.HouseRakePending}}
                                      AND a.owner_id = mod(r.id, {{CardTableStore.RakeShards}}) AND a.asset = 1
             WHERE tx.kind = {{(short)TransactionKind.Settle}} AND r.rake <> 0
        ), posted AS (
            SELECT tx.round_id, e.transaction_id, e.account_id, e.amount
              FROM tx
              JOIN ledger.entry AS e ON e.transaction_id = tx.id
        ), wrong AS (
            SELECT coalesce(x.round_id, p.round_id) AS round_id, coalesce(x.transaction_id, p.transaction_id) AS transaction_id,
                   coalesce(x.account_id, p.account_id) AS account_id, x.amount AS expected, p.amount AS posted
              FROM expected AS x
              FULL JOIN posted AS p ON p.transaction_id = x.transaction_id AND p.account_id = x.account_id
             WHERE coalesce(x.amount, 0) IS DISTINCT FROM coalesce(p.amount, 0)
        )
        SELECT w.round_id,
               format('round %s: %s postings of its ledger transactions are not what its rows say; the first: transaction %s posts %s on account %s (kind %s, owner %s), the rows say %s',
                      w.round_id, count(*),
                      (array_agg(w.transaction_id ORDER BY w.transaction_id, w.account_id))[1],
                      coalesce((array_agg(w.posted ORDER BY w.transaction_id, w.account_id))[1]::text, 'nothing'),
                      (array_agg(w.account_id ORDER BY w.transaction_id, w.account_id))[1],
                      (array_agg(a.kind ORDER BY w.transaction_id, w.account_id))[1],
                      coalesce((array_agg(a.owner_id ORDER BY w.transaction_id, w.account_id))[1]::text, 'none'),
                      coalesce((array_agg(w.expected ORDER BY w.transaction_id, w.account_id))[1]::text, 'nothing')),
               count(*) OVER ()
          FROM wrong AS w
          JOIN ledger.account AS a ON a.id = w.account_id
         GROUP BY w.round_id
         ORDER BY w.round_id
         LIMIT $1
        """;

    // A round's own rows add up, as the settlement's brake required — re-read from what was written: every seat dealt in
    // has a row holding the round's hold; a settled round has every seat's result, its nets and its rake sum to zero, its
    // rake is its seats' rake, its base and its rake are within their bounds (an integer division: the bound is exact at
    // every amount); and each seat's balance after is where its main account's entry left it. (A seat that lost exactly
    // its hold has no entry on its main account, and nothing to compare.)
    private static readonly string CardRoundRowsSql = $$"""
        SELECT r.id,
               format('round %s (status %s): %s', r.id, r.status, concat_ws('; ',
                   CASE WHEN s.seats <> r.dealt THEN format('%s seat rows for %s seats dealt', s.seats, r.dealt) END,
                   CASE WHEN s.other_hold > 0 THEN format('%s seats hold other than the round''s hold %s', s.other_hold, r.hold) END,
                   CASE WHEN r.status = 2 AND s.unsettled > 0 THEN format('%s seats have no result', s.unsettled) END,
                   CASE WHEN r.status = 2 AND s.nets + r.rake <> 0 THEN format('the nets and the rake sum to %s', s.nets + r.rake) END,
                   CASE WHEN r.status = 2 AND s.rakes <> r.rake THEN format('the rake %s is not its seats'' rake %s', r.rake, s.rakes) END,
                   CASE WHEN r.status = 2 AND (r.collected < 0 OR r.collected > (r.dealt - 1) * r.hold)
                        THEN format('the rake''s base %s is not within what the other seats hold', r.collected) END,
                   CASE WHEN r.status = 2 AND (r.rake < 0 OR r.rake > div(r.collected::numeric * r.rake_bp, 10000))
                        THEN format('the rake %s is above %s basis points of its base %s', r.rake, r.rake_bp, r.collected) END,
                   CASE WHEN r.status = 2 AND s.below_hold > 0 THEN format('%s seats lost more than their hold', s.below_hold) END,
                   CASE WHEN r.status = 2 AND b.wrong > 0 THEN format('%s seats'' balance after is not where the settlement left their main account', b.wrong) END)),
               count(*) OVER ()
          FROM game.card_round AS r
         CROSS JOIN LATERAL (SELECT count(*) AS seats,
                                    count(*) FILTER (WHERE seat.hold <> r.hold) AS other_hold,
                                    count(*) FILTER (WHERE seat.net IS NULL) AS unsettled,
                                    count(*) FILTER (WHERE seat.net < -seat.hold) AS below_hold,
                                    coalesce(sum(seat.net), 0) AS nets,
                                    coalesce(sum(seat.rake), 0) AS rakes
                               FROM game.card_round_seat AS seat
                              WHERE seat.round_id = r.id) AS s
         CROSS JOIN LATERAL (SELECT count(*) AS wrong
                               FROM game.card_round_seat AS seat
                               JOIN ledger.transaction AS t ON t.reference_kind = {{LedgerReferenceKind.TableRound}} AND t.reference_id = r.id
                                                           AND t.kind = {{(short)TransactionKind.Settle}}
                               JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = seat.player_id AND a.asset = 1
                               JOIN ledger.entry AS e ON e.transaction_id = t.id AND e.account_id = a.id
                              WHERE seat.round_id = r.id AND seat.balance_after IS DISTINCT FROM e.balance_after) AS b
         WHERE s.seats <> r.dealt OR s.other_hold > 0
            OR (r.status = 2 AND (s.unsettled > 0 OR s.nets + r.rake <> 0 OR s.rakes <> r.rake OR s.below_hold > 0 OR b.wrong > 0
                                  OR r.collected < 0 OR r.collected > (r.dealt - 1) * r.hold
                                  OR r.rake < 0 OR r.rake > div(r.collected::numeric * r.rake_bp, 10000)))
         ORDER BY r.id
         LIMIT $1
        """;

    // A round has exactly its ledger transactions: one hold, then one settlement (settled) or one void (voided), nothing
    // else (playing or quarantined: the hold alone); and no transaction refers to a card round that does not exist.
    private static readonly string CardRoundTransactionsSql = $$"""
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (
            SELECT r.id,
                   format('round %s (status %s) has %s holds, %s settlements, %s voids and %s other ledger transactions: it must have one hold%s and nothing else',
                          r.id, r.status, x.holds, x.settles, x.voids, x.others,
                          CASE r.status WHEN 2 THEN ' and one settlement' WHEN 3 THEN ' and one void' ELSE '' END),
                   0::bigint
              FROM game.card_round AS r
             CROSS JOIN LATERAL (SELECT count(*) FILTER (WHERE t.kind = {{(short)TransactionKind.TableHold}}) AS holds,
                                        count(*) FILTER (WHERE t.kind = {{(short)TransactionKind.Settle}}) AS settles,
                                        count(*) FILTER (WHERE t.kind = {{(short)TransactionKind.VoidRefund}}) AS voids,
                                        count(*) FILTER (WHERE t.kind NOT IN ({{(short)TransactionKind.TableHold}}, {{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})) AS others
                                   FROM ledger.transaction AS t
                                  WHERE t.reference_kind = {{LedgerReferenceKind.TableRound}} AND t.reference_id = r.id) AS x
             WHERE x.holds <> 1 OR x.settles <> (r.status = 2)::int OR x.voids <> (r.status = 3)::int OR x.others <> 0
            UNION ALL
            SELECT t.reference_id,
                   format('ledger transaction %s refers to card round %s, which does not exist', t.id, t.reference_id),
                   0::bigint
              FROM ledger.transaction AS t
             WHERE t.reference_kind = {{LedgerReferenceKind.TableRound}}
               AND NOT EXISTS (SELECT 1 FROM game.card_round AS r WHERE r.id = t.reference_id)
               ) AS v(subject, detail, unused)
         ORDER BY v.subject
         LIMIT $1
        """;

    // The pending rake accounts are credited by card rounds' settlements and debited by collections, and by nothing else; a
    // collection moves from them into house_rake and touches nothing else; and every coin of rake the settled rounds
    // took is there: in the pending accounts, or collected into house_rake. The rake of the rounds a compaction removed
    // is what it recorded reaching the pending accounts (docs/THIET-KE-P7B.md §7.1); collections are never compacted, so
    // what was collected stays whole.
    private static readonly string CardRakeSql = $$"""
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (
            SELECT t.id,
                   format('ledger transaction %s (kind %s, reference %s/%s) posts %s on the pending rake account of shard %s: only a card round''s settlement credits it, only a collection of the pending rake debits it',
                          t.id, t.kind, t.reference_kind, t.reference_id, e.amount, a.owner_id),
                   0::bigint
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = {{(short)AccountKind.HouseRakePending}}
              JOIN ledger.transaction AS t ON t.id = e.transaction_id
             WHERE NOT ((t.kind = {{(short)TransactionKind.Settle}} AND coalesce(t.reference_kind, 0) = {{LedgerReferenceKind.TableRound}} AND e.amount > 0)
                     OR (t.kind = {{(short)TransactionKind.Transfer}} AND coalesce(t.reference_kind, 0) = {{LedgerReferenceKind.CardRakeCollection}} AND e.amount < 0))
            UNION ALL
            SELECT t.id,
                   format('ledger transaction %s, a collection of the pending card rake, posts %s on account %s of kind %s: a collection debits the pending rake accounts and credits house_rake, nothing else',
                          t.id, e.amount, a.id, a.kind),
                   0::bigint
              FROM ledger.transaction AS t
              JOIN ledger.entry AS e ON e.transaction_id = t.id
              JOIN ledger.account AS a ON a.id = e.account_id
             WHERE t.reference_kind = {{LedgerReferenceKind.CardRakeCollection}}
               AND NOT (t.kind = {{(short)TransactionKind.Transfer}}
                        AND ((a.kind = {{(short)AccountKind.HouseRakePending}} AND e.amount < 0) OR (a.kind = {{(short)AccountKind.HouseRake}} AND e.amount > 0)))
            UNION ALL
            SELECT NULL::bigint,
                   format('the settled card rounds took %s in rake; the pending rake accounts hold %s and the collections moved %s into house_rake: %s is not accounted for',
                          taken.amount, pending.amount, collected.amount, taken.amount - pending.amount - collected.amount),
                   0::bigint
              FROM (SELECT coalesce((SELECT sum(r.rake) FROM game.card_round AS r WHERE r.status = {{(short)CardRoundStatus.Settled}}), 0)
                         + coalesce((SELECT sum(ca.credited - ca.debited)
                                       FROM ledger.compaction_account AS ca
                                       JOIN ledger.account AS a ON a.id = ca.account_id AND a.kind = {{(short)AccountKind.HouseRakePending}}), 0) AS amount) AS taken,
                   (SELECT coalesce(sum(a.balance), 0) AS amount FROM ledger.account AS a WHERE a.kind = {{(short)AccountKind.HouseRakePending}}) AS pending,
                   (SELECT coalesce(sum(e.amount), 0) AS amount
                      FROM ledger.transaction AS t
                      JOIN ledger.entry AS e ON e.transaction_id = t.id
                      JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = {{(short)AccountKind.HouseRake}}
                     WHERE t.reference_kind = {{LedgerReferenceKind.CardRakeCollection}}) AS collected
             WHERE taken.amount <> pending.amount + collected.amount
               ) AS v(subject, detail, unused)
         ORDER BY v.subject
         LIMIT $1
        """;

    // A quarantined round: its holds are frozen until somebody looks. An Error at every run until an operator voids it.
    private static readonly string CardRoundQuarantinedSql = $$"""
        SELECT r.id,
               format('round %s of table %s has been quarantined since %s: its %s seats'' holds of %s are frozen — examine it, then void it by hand (tables-void --round %s)',
                      r.id, r.table_id, to_char(r.quarantined_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'), r.dealt, r.hold, r.id),
               count(*) OVER ()
          FROM game.card_round AS r
         WHERE r.status = {{(short)CardRoundStatus.Quarantined}}
         ORDER BY r.id
         LIMIT $1
        """;

    /// <summary>
    /// How long a card round may play before it is reported (§5.17, NoCardRoundOutlivesItsHost): no round of Tiến Lên lasts
    /// near it — a round still playing then belongs to a host that hangs, its players and their holds with it.
    /// </summary>
    public static readonly TimeSpan CardRoundOutlivesItsHostAfter = TimeSpan.FromMinutes(90);

    // A round playing under an epoch its slot has left (the slot's next start sweeps it: what lingers was missed), or for
    // longer than any round lasts (a host that hangs is restarted by nobody and fenced by nobody before the reaper exists).
    private static readonly string CardRoundOutlivesItsHostSql = $$"""
        SELECT r.id,
               format('round %s of table %s (slot %s, epoch %s) %s: its holds stay held while it plays',
                      r.id, r.table_id, r.host_slot, r.host_epoch,
                      CASE WHEN h.epoch > r.host_epoch
                           THEN format('plays under an epoch its slot has left (the slot is at epoch %s): the slot''s next start should have swept it — void it by hand (tables-void --round %s)', h.epoch, r.id)
                           ELSE format('has been playing for %s: no round lasts that long — its host hangs; restart it (its start voids the round)', date_trunc('second', now() - r.held_at)) END),
               count(*) OVER ()
          FROM game.card_round AS r
          JOIN game.card_host AS h ON h.slot = r.host_slot
         WHERE r.status = {{(short)CardRoundStatus.Playing}}
           AND (h.epoch > r.host_epoch
                OR r.held_at < now() - {{(long)CardRoundOutlivesItsHostAfter.TotalMilliseconds}} * interval '1 millisecond')
         ORDER BY r.id
         LIMIT $1
        """;

    // A round playing under a table that closed longer ago than the resolver's grace and two of its passes: nobody ends it.
    private static readonly string CardRoundInDoubtSql = $$"""
        SELECT r.id,
               format('round %s of table %s has been playing under its CLOSED table for %s: it is in doubt, and its holds stay held until it is ended — void it by hand (tables-void --round %s), or run the resolver',
                      r.id, r.table_id, date_trunc('second', now() - t.closed_at), r.id),
               count(*) OVER ()
          FROM game.card_round AS r
          JOIN game.card_table AS t ON t.id = r.table_id
         WHERE r.status = {{(short)CardRoundStatus.Playing}} AND t.status = 2
           AND t.closed_at < now() - {{(long)CardRoundInDoubtAfter.TotalMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}
