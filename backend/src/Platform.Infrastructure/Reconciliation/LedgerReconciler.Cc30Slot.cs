using Games.Slots.Cc30;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Reconciliation;

// The cc30 slot family (docs/THIET-KE-SLOT-CC30.md §5, §10): a session keeps no escrow. Each step that moves money is ONE ledger
// transaction of its own (reference kind 25, the session's id; key cc30slot:<session>:<version>): the player's main account, the
// game's pools of the session's POOL level (kind 67, owner the pool's row) and the house. A version keeps a pool at every bet level,
// and its sessions' pool_level is their bet level; one that keeps a single pool for every level (the Witcher) writes that pool's
// level there, so each check below still reads the pools that session may move (ICc30Slot.PoolBet). A step that moves nothing has none: a
// later step that pays nothing, and a paid spin that pays back exactly its bet in a version that keeps no pool (Cc30SlotSessionStore). Each
// check reads game.cc30_slot_* against the ledger's own entries in the same snapshot as the others — a step commits its rows and its
// entries together — and names the session (or the pool) that breaks it. What a compaction took is gone with its steps and its
// transactions alike (V281): the balances keep it, and the ledger's own checks hold them to it.
public sealed class Cc30SlotReconciliation : IReconciliationCheckSet, IReconciliationNoticeSet
{
    /// <inheritdoc/>
    public string Name => "Cc30Slot";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.Cc30SlotSession], [AccountKind.Cc30SlotJackpot]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.Cc30SlotStepMovedAsItSays, Cc30SlotStepSql),
        new SqlCheck(ReconciliationCheck.Cc30SlotSessionHasOnlyItsSteps, Cc30SlotStrangerSql),
        new SqlCheck(ReconciliationCheck.Cc30SlotStepsLeadToTheSession, Cc30SlotStepsSql),
        new SqlCheck(ReconciliationCheck.Cc30SlotPoolMovesOnlyWithItsSessions, Cc30SlotPoolMovesSql),
        new SqlCheck(ReconciliationCheck.Cc30SlotPoolHoldsItsSeed, Cc30SlotPoolSeedSql),
        new SqlCheck(ReconciliationCheck.Cc30SlotPoolMovedByItsTier, Cc30SlotPoolTierSql),
    ];

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationNoticeStep> Notices { get; } =
    [
        new SqlNotice(nameof(Cc30SlotWaitingNoticeSql), Cc30SlotWaitingNoticeSql),
    ];

    // A step moved what its row says, in its own transaction: the main account its pay (and the bet out, on the paid spin), the pools
    // of its session's game and pool level what they took (the paid spin's shares, a pool brought to its seed) less what popped, the
    // house the rest — and no other account a coin. A step has no transaction when it moved nothing, and only then: a later step that
    // paid nothing, or a paid spin that paid back exactly its bet in a version that feeds no pool. (A transaction under such a step
    // has entries — the ledger takes none without — and so moved an account the step does not name, or its pools: the check of each
    // pool's own entry, Cc30SlotPoolTierSql, sees those that cancel out here.)
    private static readonly string Cc30SlotStepSql = $$"""
        SELECT t.session_id,
               format('cc30 slot session %s step %s (player %s): it says %s to the main account and %s to the pools; its transaction %s moved %s and %s (%s entries on other accounts)',
                      t.session_id, t.version, s.player_id, v.main, v.pools, coalesce(x.id::text, 'none'), coalesce(m.main, 0), coalesce(m.pools, 0), coalesce(m.strangers, 0)),
               count(*) OVER ()
          FROM game.cc30_slot_step AS t
          JOIN game.cc30_slot_session AS s ON s.id = t.session_id
         CROSS JOIN LATERAL (SELECT t.won + t.jackpot_won + t.boost - CASE WHEN t.version = 1 THEN s.total_bet ELSE 0 END AS main,
                                    t.contribution + t.top_up - t.jackpot_won AS pools) AS v
          LEFT JOIN ledger.transaction AS x ON x.idempotency_key = format('cc30slot:%s:%s', t.session_id, t.version)
          LEFT JOIN LATERAL (SELECT coalesce(sum(e.amount) FILTER (WHERE a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = s.player_id), 0) AS main,
                                    coalesce(sum(e.amount) FILTER (WHERE a.kind = {{(short)AccountKind.Cc30SlotJackpot}} AND p.id IS NOT NULL), 0) AS pools,
                                    count(*) FILTER (WHERE NOT ((a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = s.player_id)
                                                                OR (a.kind = {{(short)AccountKind.Cc30SlotJackpot}} AND p.id IS NOT NULL)
                                                                OR a.kind = {{(short)AccountKind.HouseCapital}})) AS strangers
                               FROM ledger.entry AS e
                               JOIN ledger.account AS a ON a.id = e.account_id
                               LEFT JOIN game.cc30_slot_pool AS p ON p.id = a.owner_id AND p.game_id = s.game_id AND p.bet_level = s.pool_level
                              WHERE e.transaction_id = x.id) AS m ON true
         WHERE (x.id IS NULL AND (v.main <> 0 OR v.pools <> 0))
            OR (x.id IS NOT NULL AND (x.reference_kind IS DISTINCT FROM {{LedgerReferenceKind.Cc30SlotSession}}
                                      OR x.reference_id IS DISTINCT FROM t.session_id OR m.main <> v.main OR m.pools <> v.pools OR m.strangers > 0))
         ORDER BY t.session_id, t.version
         LIMIT $1
        """;

    // Every transaction that names a session is one of its steps': none in its name but under a step's key. (One that names a session
    // which does not exist is RoundOrphansSql's.)
    private static readonly string Cc30SlotStrangerSql = $$"""
        SELECT x.reference_id,
               format('ledger transaction %s (key %s) refers to cc30 slot session %s, and is none of its steps''', x.id, x.idempotency_key, x.reference_id),
               count(*) OVER ()
          FROM ledger.transaction AS x
         WHERE x.reference_kind = {{LedgerReferenceKind.Cc30SlotSession}}
           AND EXISTS (SELECT 1 FROM game.cc30_slot_session AS s WHERE s.id = x.reference_id)
           AND NOT EXISTS (SELECT 1
                             FROM game.cc30_slot_step AS t
                            WHERE t.session_id = x.reference_id AND format('cc30slot:%s:%s', t.session_id, t.version) = x.idempotency_key)
         ORDER BY x.id
         LIMIT $1
        """;

    // A session's steps are its versions 1 to the one it stands at, each of its player, and together they paid what it says it won.
    private static readonly string Cc30SlotStepsSql = $$"""
        SELECT s.id,
               format('cc30 slot session %s (player %s, version %s, won %s): its %s steps run %s to %s, paid %s, %s of another player',
                      s.id, s.player_id, s.version, s.won, c.steps, coalesce(c.first::text, 'none'), coalesce(c.last::text, 'none'), c.paid, c.strangers),
               count(*) OVER ()
          FROM game.cc30_slot_session AS s
         CROSS JOIN LATERAL (SELECT count(*) AS steps, min(t.version) AS first, max(t.version) AS last,
                                    coalesce(sum(t.won + t.jackpot_won + t.boost), 0) AS paid,
                                    count(*) FILTER (WHERE t.player_id <> s.player_id) AS strangers
                               FROM game.cc30_slot_step AS t
                              WHERE t.session_id = s.id) AS c
         WHERE c.steps <> s.version OR c.first IS DISTINCT FROM 1 OR c.last IS DISTINCT FROM s.version OR c.paid <> s.won OR c.strangers > 0
         ORDER BY s.id
         LIMIT $1
        """;

    // A pool moves only with the steps of its game's sessions whose pool level is its own: what sat on it is then the steps' account of it
    // (Cc30SlotStepSql), and with what a compaction took, its balance (the ledger's own checks).
    private static readonly string Cc30SlotPoolMovesSql = $$"""
        SELECT a.owner_id,
               format('cc30 slot pool %s (account %s): ledger transaction %s (reference kind %s, %s) moved it %s, and is no step of a session of its game that plays for it',
                      a.owner_id, a.id, x.id, coalesce(x.reference_kind::text, 'none'), coalesce(x.reference_id::text, 'none'), e.amount),
               count(*) OVER ()
          FROM ledger.entry AS e
          JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = {{(short)AccountKind.Cc30SlotJackpot}}
          JOIN ledger.transaction AS x ON x.id = e.transaction_id
          LEFT JOIN game.cc30_slot_pool AS p ON p.id = a.owner_id
          LEFT JOIN game.cc30_slot_session AS s ON x.reference_kind = {{LedgerReferenceKind.Cc30SlotSession}} AND s.id = x.reference_id
         WHERE p.id IS NULL OR s.id IS NULL OR s.game_id <> p.game_id OR s.pool_level <> p.bet_level
         ORDER BY a.owner_id, x.id
         LIMIT $1
        """;

    // Every pool that was written holds its seed at the least: a pop brings it back to its seed in the same transaction. One never
    // written holds nothing yet: the first spin of its bet level brings it to its seed.
    private static readonly string Cc30SlotPoolSeedSql = $$"""
        SELECT p.id,
               format('cc30 slot pool %s (game %s, bet level %s, tier %s) holds %s, under its seed %s', p.id, p.game_id, p.bet_level, p.tier, a.balance, p.seed),
               count(*) OVER ()
          FROM game.cc30_slot_pool AS p
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.Cc30SlotJackpot}} AND a.owner_id = p.id
         WHERE a.balance < p.seed AND a.entry_seq > 0
         ORDER BY p.id
         LIMIT $1
        """;

    // Each pool a step moved, moved by its own tier: a paid spin brings each pool of its pool level to its seed and adds that tier's share
    // of the bet (its contribution_bp, rounded down — Jackpots.Contribution); a pop leaves the popped pool at its seed, having paid all
    // it held, the spin's share with it; a later step moves no other pool. Read on each pool's own entry of the step's transaction (its
    // balance before is balance_after less the amount): the sums of Cc30SlotStepSql hold however the shares are spread among the tiers,
    // this does not. A pool that popped holding exactly its seed has no entry: the pop then paid its seed and its share.
    // 🔴 The share is the PAID SPIN's, not every version-1 step's: a gamble round (command 6) opens a session of its own at
    // version 1 and feeds no pool at all (V1055, which holds it to contribution = 0), so it must expect no entry either.
    private static readonly string Cc30SlotPoolTierSql = $$"""
        SELECT t.session_id,
               format('cc30 slot session %s step %s: pool %s (tier %s, seed %s)%s %s, the step paying %s from its pool',
                      t.session_id, t.version, p.id, p.tier, p.seed, CASE WHEN v.popped THEN ', which popped,' ELSE '' END,
                      CASE WHEN e.id IS NULL THEN 'has no entry' ELSE format('went from %s to %s', v.before, e.balance_after) END,
                      t.jackpot_won),
               count(*) OVER ()
          FROM game.cc30_slot_step AS t
          JOIN game.cc30_slot_session AS s ON s.id = t.session_id
          JOIN game.cc30_slot_pool AS p ON p.game_id = s.game_id AND p.bet_level = s.pool_level
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.Cc30SlotJackpot}} AND a.owner_id = p.id
          LEFT JOIN ledger.transaction AS x ON x.idempotency_key = format('cc30slot:%s:%s', t.session_id, t.version)
          LEFT JOIN ledger.entry AS e ON e.transaction_id = x.id AND e.account_id = a.id
         CROSS JOIN LATERAL (SELECT CASE WHEN t.command = {{(short)PlayCommand.NormalSpin}} THEN s.total_bet * p.contribution_bp / 10000 ELSE 0 END AS share,
                                    t.jackpot_tier IS NOT DISTINCT FROM p.tier AS popped,
                                    e.balance_after - e.amount AS before) AS v
         WHERE (e.id IS NOT NULL AND NOT v.popped AND e.balance_after <> greatest(v.before, p.seed) + v.share)
            OR (e.id IS NOT NULL AND v.popped AND (e.balance_after <> p.seed OR t.jackpot_won <> greatest(v.before, p.seed) + v.share))
            OR (e.id IS NULL AND v.popped AND t.jackpot_won <> p.seed + v.share)
            OR (e.id IS NULL AND NOT v.popped AND v.share > 0)
         ORDER BY t.session_id, t.version, p.tier
         LIMIT $1
        """;

    // A session waits for its player as long as it takes — the client resumes it at the next join — and holds no money while it does
    // (no escrow: its paid spin is settled, its later steps pay as they land). One a week old is told every run, for an operator to
    // look at; it is no violation and leaves a run clean (ReconciliationNotice, as a game left closed by its switch).
    private static readonly string Cc30SlotWaitingNoticeSql = """
        SELECT s.id,
               format('cc30 slot session %s (player %s, game %s) has waited for its next step since %s: the client resumes it when the player opens the game again',
                      s.id, s.player_id, s.game_id, s.stepped_at)
          FROM game.cc30_slot_session AS s
         WHERE s.status = 1 AND s.stepped_at < clock_timestamp() - interval '7 days'
         ORDER BY s.id
         LIMIT $1
        """;
}
