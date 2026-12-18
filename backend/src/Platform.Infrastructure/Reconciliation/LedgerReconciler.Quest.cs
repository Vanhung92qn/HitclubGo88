using Platform.Core.Ledger;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>The generation-B quests' rewards (V775; ticket C, C3b): each paid once, as its claim says, out of the promotion budget.</summary>
public sealed class QuestRewardReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "QuestReward";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.QuestReward], []);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.QuestRewardPaidAsItsClaimSays, QuestRewardPaidSql),
    ];

    // Every transaction referenced as a quest's reward (41, the quest's id), read from the reference index, pays one claim of that quest: its
    // key is quest:<player>:<code>:<period> of a claim written — the claim found by the key's parts through its primary key —, it is a transfer
    // of exactly two entries: the claim's amount out of the promotion budget and into the main account of the claim's own player, a person.
    // And every claim has its transaction (a claim is written only in the transaction that pays it). And no transaction keyed quest:… is
    // referenced otherwise (the key's prefix read from the key's index — the key is COLLATE "C"). The subject is the quest (the transaction's
    // id for one keyed as a quest's but referenced otherwise).
    // What this catches: coins under no claim, to another account, of another amount, of another kind, a claim without its coins, a quest's
    // key under another reference.
    private static readonly string QuestRewardPaidSql = $$"""
        WITH paid AS (
            SELECT t.id, t.kind, t.idempotency_key AS key, t.reference_id AS quest_id,
                   CASE WHEN t.idempotency_key ~ '^quest:[0-9]{1,18}:[A-Z0-9]{1,16}:[0-9a-z-]{4,10}$'
                        THEN split_part(t.idempotency_key, ':', 2)::bigint END AS key_player,
                   split_part(t.idempotency_key, ':', 3) AS key_code,
                   split_part(t.idempotency_key, ':', 4) AS key_period
              FROM ledger.transaction AS t
             WHERE t.reference_kind = {{LedgerReferenceKind.QuestReward}}
        ),
        moved AS (
            SELECT d.id, d.kind, d.key, d.quest_id, c.player_id, c.period, c.amount, p.kind AS player_kind,
                   (SELECT count(*) FROM ledger.entry AS x WHERE x.transaction_id = d.id) AS entries,
                   (SELECT sum(e.amount) FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id
                     WHERE e.transaction_id = d.id AND a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = c.player_id) AS on_main,
                   (SELECT sum(e.amount) FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id
                     WHERE e.transaction_id = d.id AND a.kind = {{(short)AccountKind.PromoBudget}}) AS on_budget
              FROM paid AS d
              LEFT JOIN lobby.quest AS q ON q.id = d.quest_id AND q.code = d.key_code
              LEFT JOIN lobby.quest_claim AS c ON c.player_id = d.key_player AND c.quest_id = q.id AND c.period = d.key_period
              LEFT JOIN identity.player AS p ON p.id = c.player_id
        )
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT m.quest_id AS subject,
                       format('ledger transaction %s (kind %s, key %s) is referenced as quest %s''s reward, but %s',
                              m.id, m.kind, m.key, m.quest_id,
                              CASE WHEN m.player_id IS NULL THEN 'no claim of the quest has its key'
                                   ELSE format('its claim (player %s of kind %s, period %s, %s) calls for a transfer of exactly that from the promotion budget into that player''s own main account',
                                               m.player_id, m.player_kind, m.period, m.amount) END) AS detail
                  FROM moved AS m
                 -- coalesce: a comparison with a missing entry is NULL, and NOT (… NULL …) would pass it.
                 WHERE NOT coalesce((m.player_id IS NOT NULL AND m.kind = {{(short)TransactionKind.Transfer}} AND m.entries = 2 AND m.player_kind = 1
                                     AND m.on_main = m.amount AND m.on_budget = -m.amount), false)
                UNION ALL
                SELECT c.quest_id,
                       format('quest claim of player %s, quest %s (%s), period %s, %s has no ledger transaction quest:%s:%s:%s: a claim is written only in the transaction that pays it',
                              c.player_id, c.quest_id, q.code, c.period, c.amount, c.player_id, q.code, c.period)
                  FROM lobby.quest_claim AS c
                  JOIN lobby.quest AS q ON q.id = c.quest_id
                 WHERE NOT EXISTS (SELECT 1
                                     FROM ledger.transaction AS t
                                    WHERE t.idempotency_key = 'quest:' || c.player_id || ':' || q.code || ':' || c.period
                                      AND t.reference_kind = {{LedgerReferenceKind.QuestReward}} AND t.reference_id = c.quest_id)
                UNION ALL
                SELECT t.id,
                       format('ledger transaction %s (kind %s, key %s) is keyed as a quest''s reward but referenced %s/%s, not as one',
                              t.id, t.kind, t.idempotency_key, coalesce(t.reference_kind::text, '-'), coalesce(t.reference_id::text, '-'))
                  FROM ledger.transaction AS t
                 WHERE t.idempotency_key LIKE 'quest:%'
                   AND t.reference_kind IS DISTINCT FROM {{LedgerReferenceKind.QuestReward}}) AS v
         ORDER BY v.subject
         LIMIT $1
        """;
}

/// <summary>
/// The promotion budget (account kind 50, V002) the quests pay from: filled and emptied by the operator's moves alone (V775's
/// lobby.promo_budget_move), each as its move says, and moved by nothing but those and the quests' rewards.
/// </summary>
public sealed class PromoBudgetMoveReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "PromoBudgetMove";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.PromoBudgetMove], []);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.PromoBudgetMovedAsItsMoveSays, PromoBudgetMovedSql),
        new SqlCheck(ReconciliationCheck.PromoBudgetMovesOnlyByQuestsAndMoves, PromoBudgetOnlySql),
    ];

    // Every transaction referenced as a budget move (42, the move's id) is the coin issue of that move, done: its key is
    // promo-budget-move:<id>, exactly two entries — the move's amount into the promotion budget and out of coin_issuance (either sign). And every
    // move done has it, and a move waiting or refused has none (the first part reports one that has). And no transaction keyed
    // promo-budget-move:… is referenced otherwise. The subject is the move (the transaction's id for one keyed as a move's but referenced
    // otherwise).
    private static readonly string PromoBudgetMovedSql = $$"""
        WITH moved AS (
            SELECT t.id, t.kind, t.idempotency_key AS key, t.reference_id AS move_id, m.amount, m.status,
                   (SELECT count(*) FROM ledger.entry AS x WHERE x.transaction_id = t.id) AS entries,
                   (SELECT sum(e.amount) FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id
                     WHERE e.transaction_id = t.id AND a.kind = {{(short)AccountKind.PromoBudget}}) AS on_budget,
                   (SELECT sum(e.amount) FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id
                     WHERE e.transaction_id = t.id AND a.kind = {{(short)AccountKind.CoinIssuance}}) AS on_issuance
              FROM ledger.transaction AS t
              LEFT JOIN lobby.promo_budget_move AS m ON m.id = t.reference_id
             WHERE t.reference_kind = {{LedgerReferenceKind.PromoBudgetMove}}
        )
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT m.move_id AS subject,
                       format('ledger transaction %s (kind %s, key %s) is referenced as promo budget move %s, but %s',
                              m.id, m.kind, m.key, m.move_id,
                              CASE WHEN m.status IS NULL THEN 'no such move is there'
                                   WHEN m.status <> 1 THEN format('the move is not done (status %s)', m.status)
                                   ELSE format('its move of %s calls for a coin issue keyed promo-budget-move:%s of exactly that into the budget, out of coin_issuance',
                                               m.amount, m.move_id) END) AS detail
                  FROM moved AS m
                 -- coalesce: a comparison with a missing entry is NULL, and NOT (… NULL …) would pass it.
                 WHERE NOT coalesce((m.status = 1 AND m.key = 'promo-budget-move:' || m.move_id AND m.kind = {{(short)TransactionKind.CoinIssue}}
                                     AND m.entries = 2 AND m.on_budget = m.amount AND m.on_issuance = -m.amount), false)
                UNION ALL
                SELECT m.id,
                       format('promo budget move %s (%s) is done but has no ledger transaction promo-budget-move:%s: a move is done only in the transaction that moves it',
                              m.id, m.amount, m.id)
                  FROM lobby.promo_budget_move AS m
                 WHERE m.status = 1
                   AND NOT EXISTS (SELECT 1
                                     FROM ledger.transaction AS t
                                    WHERE t.idempotency_key = 'promo-budget-move:' || m.id
                                      AND t.reference_kind = {{LedgerReferenceKind.PromoBudgetMove}} AND t.reference_id = m.id)
                UNION ALL
                SELECT t.id,
                       format('ledger transaction %s (kind %s, key %s) is keyed as a promo budget move but referenced %s/%s, not as one',
                              t.id, t.kind, t.idempotency_key, coalesce(t.reference_kind::text, '-'), coalesce(t.reference_id::text, '-'))
                  FROM ledger.transaction AS t
                 WHERE t.idempotency_key LIKE 'promo-budget-move:%'
                   AND t.reference_kind IS DISTINCT FROM {{LedgerReferenceKind.PromoBudgetMove}}) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // The promotion budget moves by a quest's reward (41) or a budget move (42), and by nothing else: each of its entries, read from its
    // account's entries, is of a transaction referenced so. The subject is the transaction.
    private static readonly string PromoBudgetOnlySql = $$"""
        SELECT t.id,
               format('ledger transaction %s (kind %s, key %s, referenced %s/%s) moves the promotion budget by %s: only a quest''s reward or a promo budget move does',
                      t.id, t.kind, t.idempotency_key, coalesce(t.reference_kind::text, '-'), coalesce(t.reference_id::text, '-'), e.amount),
               count(*) OVER ()
          FROM ledger.account AS a
          JOIN ledger.entry AS e ON e.account_id = a.id
          JOIN ledger.transaction AS t ON t.id = e.transaction_id
         WHERE a.kind = {{(short)AccountKind.PromoBudget}}
           AND t.reference_kind IS DISTINCT FROM {{LedgerReferenceKind.QuestReward}}
           AND t.reference_kind IS DISTINCT FROM {{LedgerReferenceKind.PromoBudgetMove}}
         ORDER BY t.id
         LIMIT $1
        """;
}
