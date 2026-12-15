using Platform.Core.Ledger;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>Giftcodes (V520; docs/THIET-KE-GIFTCODE.md §9): the uses, their coins, their counters and their caps.</summary>
public sealed class GiftcodeReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "Giftcode";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.Giftcode], []);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.GiftcodePaidAsItsRedemptionSays, GiftcodePaidSql),
        new SqlCheck(ReconciliationCheck.GiftcodeCountersAreItsRedemptions, GiftcodeCountersSql),
        new SqlCheck(ReconciliationCheck.GiftcodeWithinItsLimits, GiftcodeLimitsSql),
    ];

    // Every transaction referenced as a giftcode (36, the code's id), read from the reference index, is the coin issue of one use of that
    // code: its key is giftcode:<code>:<player> of a use written, it is a coin issue of exactly two entries — the use's amount out of
    // coin_issuance and into the main account of the use's own player, a person. And every use has its transaction (a use is written only
    // in the transaction that pays it). And no transaction keyed giftcode:… is referenced otherwise (the key's prefix read from the key's
    // index — the key is COLLATE "C"). The subject is the code (the transaction's id for one keyed as a giftcode's but referenced otherwise).
    // What this catches: coins under no use (or no code), to another account, of another amount, of another kind, a use without its coins,
    // a giftcode's key under another reference.
    private static readonly string GiftcodePaidSql = $$"""
        WITH moved AS (
            SELECT t.id, t.kind, t.idempotency_key AS key, t.reference_id AS code_id,
                   r.id AS use_id, r.player_id, r.amount, p.kind AS player_kind,
                   (SELECT count(*) FROM ledger.entry AS x WHERE x.transaction_id = t.id) AS entries,
                   (SELECT sum(e.amount) FROM ledger.entry AS e JOIN ledger.account AS c ON c.id = e.account_id
                     WHERE e.transaction_id = t.id AND c.kind = {{(short)AccountKind.PlayerMain}} AND c.owner_id = r.player_id) AS on_main,
                   (SELECT sum(e.amount) FROM ledger.entry AS e JOIN ledger.account AS c ON c.id = e.account_id
                     WHERE e.transaction_id = t.id AND c.kind = {{(short)AccountKind.CoinIssuance}}) AS on_issuance
              FROM ledger.transaction AS t
              LEFT JOIN game.giftcode_redemption AS r
                ON r.code_id = t.reference_id AND t.idempotency_key = 'giftcode:' || r.code_id || ':' || r.player_id
              LEFT JOIN identity.player AS p ON p.id = r.player_id
             WHERE t.reference_kind = {{LedgerReferenceKind.Giftcode}}
        )
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT m.code_id AS subject,
                       format('ledger transaction %s (kind %s, key %s) is referenced as giftcode %s, but %s',
                              m.id, m.kind, m.key, m.code_id,
                              CASE WHEN m.use_id IS NULL THEN 'no use of the code has its key'
                                   ELSE format('its use %s (player %s of kind %s, %s) calls for a coin issue of exactly that from coin_issuance into that player''s own main account',
                                               m.use_id, m.player_id, m.player_kind, m.amount) END) AS detail
                  FROM moved AS m
                 -- coalesce: a comparison with a missing entry is NULL, and NOT (… NULL …) would pass it.
                 WHERE NOT coalesce((m.use_id IS NOT NULL AND m.kind = {{(short)TransactionKind.CoinIssue}} AND m.entries = 2 AND m.player_kind = 1
                                     AND m.on_main = m.amount AND m.on_issuance = -m.amount), false)
                UNION ALL
                SELECT r.code_id,
                       format('giftcode use %s (code %s, player %s, %s) has no ledger transaction giftcode:%s:%s: a use is written only in the transaction that pays it',
                              r.id, r.code_id, r.player_id, r.amount, r.code_id, r.player_id)
                  FROM game.giftcode_redemption AS r
                 WHERE NOT EXISTS (SELECT 1
                                     FROM ledger.transaction AS t
                                    WHERE t.reference_kind = {{LedgerReferenceKind.Giftcode}} AND t.reference_id = r.code_id
                                      AND t.idempotency_key = 'giftcode:' || r.code_id || ':' || r.player_id)
                UNION ALL
                SELECT t.id,
                       format('ledger transaction %s (kind %s, key %s) is keyed as a giftcode''s but referenced %s/%s, not as a giftcode',
                              t.id, t.kind, t.idempotency_key, coalesce(t.reference_kind::text, '-'), coalesce(t.reference_id::text, '-'))
                  FROM ledger.transaction AS t
                 WHERE t.idempotency_key LIKE 'giftcode:%'
                   AND t.reference_kind IS DISTINCT FROM {{LedgerReferenceKind.Giftcode}}) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // A campaign's counters are its uses — used their count, paid their sum — and a code's count its uses: the counters move only with a
    // use, in its transaction. The subject is the campaign.
    private const string GiftcodeCountersSql = """
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT c.id AS subject,
                       format('giftcode campaign %s counts %s uses and %s paid, but its uses are %s and %s',
                              c.id, c.used, c.paid, coalesce(u.uses, 0), coalesce(u.paid, 0)) AS detail
                  FROM game.giftcode_campaign AS c
                  LEFT JOIN (SELECT r.campaign_id, count(*) AS uses, sum(r.amount) AS paid
                               FROM game.giftcode_redemption AS r GROUP BY r.campaign_id) AS u ON u.campaign_id = c.id
                 WHERE c.used <> coalesce(u.uses, 0) OR c.paid <> coalesce(u.paid, 0)
                UNION ALL
                SELECT x.campaign_id,
                       format('giftcode code %s (%s) counts %s uses, but has %s', x.id, x.code, x.used, coalesce(u.uses, 0))
                  FROM game.giftcode_code AS x
                  LEFT JOIN (SELECT r.code_id, count(*) AS uses FROM game.giftcode_redemption AS r GROUP BY r.code_id) AS u ON u.code_id = x.id
                 WHERE x.used <> coalesce(u.uses, 0)) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // What a campaign allows, in its uses: no more uses than it and its codes allow, no more paid than its budget, no more codes a player
    // than per_player, each use of the campaign's amounts, by a person, of a personal code by its own account. V520's CHECKs hold the
    // counters; this checks the uses themselves (a counter can only say what it was told). The subject is the campaign.
    private const string GiftcodeLimitsSql = """
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT c.id AS subject,
                       format('giftcode campaign %s has %s uses paying %s, beyond its %s uses and budget %s',
                              c.id, u.uses, u.paid, coalesce(c.most_uses::text, 'unbounded'), coalesce(c.budget::text, 'unbounded')) AS detail
                  FROM game.giftcode_campaign AS c
                  JOIN (SELECT r.campaign_id, count(*) AS uses, sum(r.amount) AS paid
                          FROM game.giftcode_redemption AS r GROUP BY r.campaign_id) AS u ON u.campaign_id = c.id
                 WHERE u.uses > c.most_uses OR u.paid > c.budget
                UNION ALL
                SELECT x.campaign_id, format('giftcode code %s (%s) has %s uses, beyond its %s', x.id, x.code, count(*), x.most_uses)
                  FROM game.giftcode_redemption AS r
                  JOIN game.giftcode_code AS x ON x.id = r.code_id
                 GROUP BY x.id
                HAVING count(*) > x.most_uses
                UNION ALL
                SELECT c.id, format('player %s took %s codes of giftcode campaign %s, beyond its %s a player', r.player_id, count(*), c.id, c.per_player)
                  FROM game.giftcode_redemption AS r
                  JOIN game.giftcode_campaign AS c ON c.id = r.campaign_id
                 GROUP BY c.id, r.player_id
                HAVING count(*) > c.per_player
                UNION ALL
                SELECT c.id,
                       format('giftcode use %s (code %s, player %s of kind %s, %s) is %s', r.id, x.code, r.player_id, p.kind, r.amount,
                              CASE WHEN r.amount NOT BETWEEN c.amount_least AND c.amount_most
                                   THEN format('outside the campaign''s amounts %s to %s', c.amount_least, c.amount_most)
                                   WHEN p.kind <> 1 THEN 'not a person''s'
                                   ELSE format('of a code for player %s', x.player_id) END)
                  FROM game.giftcode_redemption AS r
                  JOIN game.giftcode_campaign AS c ON c.id = r.campaign_id
                  JOIN game.giftcode_code AS x ON x.id = r.code_id
                  JOIN identity.player AS p ON p.id = r.player_id
                 WHERE r.amount NOT BETWEEN c.amount_least AND c.amount_most
                    OR p.kind <> 1
                    OR (x.player_id IS NOT NULL AND x.player_id <> r.player_id)) AS v
         ORDER BY v.subject
         LIMIT $1
        """;
}
