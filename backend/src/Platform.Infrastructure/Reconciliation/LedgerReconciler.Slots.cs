using Platform.Core.Ledger;

namespace Platform.Infrastructure.Reconciliation;

// The mini slots (docs/THIET-KE-MINI-SLOT.md §9) and the big slots (docs/THIET-KE-SLOT-LON.md §10): a spin writes its row and its
// one ledger transaction together, so each is the other's check; an X2 gamble writes its rows and its transactions together, pick
// by pick. Each names the spin, the jackpot, the player or the gamble that breaks it.
public sealed partial class LedgerReconciler
{
    // A spin moved exactly what its row says on each of the three accounts: the player's main, its jackpot and the house's
    // capital. The ledger nets a transaction per account and drops a net of zero: a missing entry reads as zero. A spin with
    // no transaction at all is one that says it moved money and did not. A big slot's free spin took nothing from the wallet -
    // the house bet in its place - and its bonus round paid into the wallet with its lines.
    private static readonly string SlotSpinMovedSql = $$"""
        SELECT v.id,
               format('spin %s (game %s): its row says player %s, jackpot %s, house %s; its ledger transaction moved player %s, jackpot %s, house %s',
                      v.id, v.game_id, v.player_net, v.jackpot_net, v.house_net, v.player_moved, v.jackpot_moved, v.house_moved),
               count(*) OVER ()
          FROM (SELECT s.id, s.game_id,
                       s.won + s.bonus_won + s.jackpot_won - c.charged AS player_net,
                       s.contribution + s.top_up - s.jackpot_won AS jackpot_net,
                       c.charged - s.contribution - s.won - s.bonus_won - s.top_up AS house_net,
                       coalesce(m.player, 0) AS player_moved,
                       coalesce(m.jackpot, 0) AS jackpot_moved,
                       coalesce(m.house, 0) AS house_moved,
                       m.other,
                       m.transactions
                  FROM game.slot_spin AS s
                 CROSS JOIN LATERAL (SELECT CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END AS charged) AS c
                  LEFT JOIN LATERAL (
                       SELECT sum(e.amount) FILTER (WHERE a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = s.player_id) AS player,
                              sum(e.amount) FILTER (WHERE a.kind = {{(short)AccountKind.SlotJackpot}} AND a.owner_id = s.pool_id) AS jackpot,
                              sum(e.amount) FILTER (WHERE a.kind = {{(short)AccountKind.HouseCapital}}) AS house,
                              count(*) FILTER (WHERE NOT (
                                   (a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = s.player_id)
                                OR (a.kind = {{(short)AccountKind.SlotJackpot}} AND a.owner_id = s.pool_id)
                                OR a.kind = {{(short)AccountKind.HouseCapital}})) AS other,
                              count(DISTINCT t.id) AS transactions
                         FROM ledger.transaction AS t
                         JOIN ledger.entry AS e ON e.transaction_id = t.id
                         JOIN ledger.account AS a ON a.id = e.account_id
                        WHERE t.reference_kind = {{LedgerReferenceKind.SlotSpin}} AND t.reference_id = s.id) AS m ON true) AS v
         WHERE v.player_net <> v.player_moved OR v.jackpot_net <> v.jackpot_moved OR v.house_net <> v.house_moved
            OR v.other <> 0 OR v.transactions <> 1
         ORDER BY v.id
         LIMIT $1
        """;

    // A jackpot holds what its spins left in it, the compacted ones' by what the compactions recorded leaving and reaching it.
    private static readonly string SlotJackpotExplainedSql = $$"""
        SELECT p.id,
               format('jackpot %s (game %s, stake %s) holds %s; its spins left %s and the compactions recorded %s',
                      p.id, p.game_id, p.stake, a.balance, coalesce(s.net, 0), coalesce(c.net, 0)),
               count(*) OVER ()
          FROM game.slot_pool AS p
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.SlotJackpot}} AND a.owner_id = p.id
          LEFT JOIN (SELECT x.pool_id, sum(x.contribution + x.top_up - x.jackpot_won) AS net FROM game.slot_spin AS x GROUP BY x.pool_id) AS s ON s.pool_id = p.id
          LEFT JOIN (SELECT ca.account_id, sum(ca.credited - ca.debited) AS net FROM ledger.compaction_account AS ca GROUP BY ca.account_id) AS c ON c.account_id = a.id
         WHERE a.balance <> coalesce(s.net, 0) + coalesce(c.net, 0)
         ORDER BY p.id
         LIMIT $1
        """;

    // Only a spin moves a jackpot: a transaction of the jackpot's account that names no spin came through some other door.
    private static readonly string SlotJackpotMovesSql = $$"""
        SELECT a.owner_id,
               format('ledger transaction %s moved jackpot %s by %s and names no spin', t.id, a.owner_id, e.amount),
               count(*) OVER ()
          FROM ledger.account AS a
          JOIN ledger.entry AS e ON e.account_id = a.id
          JOIN ledger.transaction AS t ON t.id = e.transaction_id
         WHERE a.kind = {{(short)AccountKind.SlotJackpot}} AND t.reference_kind IS DISTINCT FROM {{LedgerReferenceKind.SlotSpin}}
         ORDER BY t.id
         LIMIT $1
        """;

    // What a player sees is what a pop pays: a jackpot that has had its first spin holds its seed at the least, and a pop left
    // it at exactly its seed. Read from the ledger's own running balance, not the rows: the two can agree and both be short
    // if a pop was reckoned from a balance read outside its lock.
    private static readonly string SlotJackpotSeedSql = $$"""
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT p.id AS subject,
                       format('jackpot %s (game %s, stake %s) holds %s, below its seed %s', p.id, p.game_id, p.stake, a.balance, p.seed) AS detail
                  FROM game.slot_pool AS p
                  JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.SlotJackpot}} AND a.owner_id = p.id
                 WHERE a.entry_seq > 0 AND a.balance < p.seed
                UNION ALL
                SELECT s.id,
                       format('spin %s popped jackpot %s and left it at %s, not its seed %s', s.id, p.id, e.balance_after, p.seed)
                  FROM game.slot_spin AS s
                  JOIN game.slot_pool AS p ON p.id = s.pool_id
                  JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.SlotJackpot}} AND a.owner_id = p.id
                  JOIN ledger.transaction AS t ON t.reference_kind = {{LedgerReferenceKind.SlotSpin}} AND t.reference_id = s.id
                  JOIN ledger.entry AS e ON e.transaction_id = t.id AND e.account_id = a.id
                 WHERE s.jackpot_won > 0 AND e.balance_after <> p.seed) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // A big slot's free spins at one player's game and stake follow from spin to spin, in the order their transactions were
    // written - a spin reads the free spins under its locks, so that is the order they were spent in: each left what the spin
    // before it left, less the free spin it spent, plus what it won, and it was free exactly when some were left. The first
    // spin still there of each is not judged (those before it may have been compacted). Only the games that ever awarded a
    // free spin are read.
    private static readonly string SlotFreeSpinChainSql = $$"""
        SELECT v.id,
               format('spin %s (player %s, game %s, stake %s, free %s): %s free spins were left before it, it won %s and left %s',
                      v.id, v.player_id, v.game_id, v.stake, v.free_spin, v.before, v.free_spins_won, v.free_spins_left),
               count(*) OVER ()
          FROM (SELECT s.id, s.player_id, s.game_id, s.stake, s.free_spin, s.free_spins_won, s.free_spins_left,
                       lag(s.free_spins_left) OVER (PARTITION BY s.player_id, s.game_id, s.stake ORDER BY t.id) AS before
                  FROM game.slot_spin AS s
                  JOIN ledger.transaction AS t ON t.reference_kind = {{LedgerReferenceKind.SlotSpin}} AND t.reference_id = s.id
                 WHERE s.game_id IN (SELECT DISTINCT f.game_id FROM game.slot_free_spin AS f)) AS v
         WHERE v.before IS NOT NULL
           AND (v.free_spins_left <> v.before - v.free_spin::integer + v.free_spins_won OR v.free_spin <> (v.before > 0))
         ORDER BY v.id
         LIMIT $1
        """;

    // A player's free spins at a game and stake are what the last spin there left - the last by its transaction, as above. A
    // right whose spins were all compacted is not judged.
    private static readonly string SlotFreeSpinRowSql = $$"""
        SELECT f.player_id,
               format('player %s has %s free spins at game %s, stake %s; the last spin there (%s) left %s',
                      f.player_id, f.remaining, f.game_id, f.stake, l.id, l.free_spins_left),
               count(*) OVER ()
          FROM game.slot_free_spin AS f
         CROSS JOIN LATERAL (
               SELECT s.id, s.free_spins_left
                 FROM game.slot_spin AS s
                 JOIN ledger.transaction AS t ON t.reference_kind = {{LedgerReferenceKind.SlotSpin}} AND t.reference_id = s.id
                WHERE s.player_id = f.player_id AND s.game_id = f.game_id AND s.stake = f.stake
                ORDER BY t.id DESC
                LIMIT 1) AS l
         WHERE l.free_spins_left <> f.remaining
         ORDER BY f.player_id, f.game_id, f.stake
         LIMIT $1
        """;

    // X2 (docs/THIET-KE-SLOT-LON.md §5.2): a gamble keeps its credit in its own escrow (slot_gamble_escrow, owner = gamble id),
    // and every transaction of a gamble references it (SlotGamble, gamble id): a pick commits its rows and its entries together.
    // A gamble that plays keeps exactly its credit there.
    private static readonly string SlotGambleOpenEscrowSql = $$"""
        SELECT g.id,
               format('X2 %s (player %s, game %s, pick %s): it holds %s, its escrow %s', g.id, g.player_id, g.game_id, g.step, g.credit, coalesce(a.balance, 0)),
               count(*) OVER ()
          FROM game.slot_gamble AS g
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.SlotGambleEscrow}} AND a.owner_id = g.id
         WHERE g.status = 2 AND coalesce(a.balance, 0) <> g.credit
         ORDER BY g.id
         LIMIT $1
        """;

    // A gamble collected or lost has emptied its escrow.
    private static readonly string SlotGambleEndedEscrowSql = $$"""
        SELECT g.id,
               format('X2 %s (player %s, status %s) has ended, but its escrow holds %s', g.id, g.player_id, g.status, a.balance),
               count(*) OVER ()
          FROM game.slot_gamble AS g
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.SlotGambleEscrow}} AND a.owner_id = g.id
         WHERE g.status <> 2 AND a.balance <> 0
         ORDER BY g.id
         LIMIT $1
        """;

    // What a gamble moved on its player's main account: its win out at the first pick, and its credit back if it was collected.
    private static readonly string SlotGambleMainSql = $$"""
        SELECT g.id,
               format('X2 %s (player %s, status %s): its player''s main account moved %s, the gamble says %s', g.id, g.player_id, g.status, coalesce(m.amount, 0), v.says),
               count(*) OVER ()
          FROM game.slot_gamble AS g
         CROSS JOIN LATERAL (SELECT -g.base + CASE WHEN g.status = 3 THEN g.credit ELSE 0 END AS says) AS v
          LEFT JOIN LATERAL (SELECT sum(e.amount) AS amount
                               FROM ledger.transaction AS t
                               JOIN ledger.entry AS e ON e.transaction_id = t.id
                               JOIN ledger.account AS a ON a.id = e.account_id
                              WHERE t.reference_kind = {{LedgerReferenceKind.SlotGamble}} AND t.reference_id = g.id
                                AND a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = g.player_id) AS m ON true
         WHERE coalesce(m.amount, 0) <> v.says
         ORDER BY g.id
         LIMIT $1
        """;

    // A gamble's picks follow one another from the first without a gap: the first on the win gambled, each on the credit the
    // one before it left, the last where the gamble stands (a lost gamble's last pick lost, and its credit is 0).
    private static readonly string SlotGamblePicksSql = $$"""
        SELECT g.id,
               format('X2 %s (base %s, credit %s, picks %s, status %s): its %s pick rows do not lead there', g.id, g.base, g.credit, g.step, g.status, c.picks),
               count(*) OVER ()
          FROM game.slot_gamble AS g
         CROSS JOIN LATERAL (
               SELECT count(*) AS picks,
                      count(*) FILTER (WHERE o.step <> o.position) AS misplaced,
                      count(*) FILTER (WHERE o.credit_before <> coalesce(o.previous, g.base)) AS broken,
                      (array_agg(o.credit_after ORDER BY o.step DESC))[1] AS last_credit
                 FROM (SELECT x.step, x.credit_before, x.credit_after,
                              row_number() OVER (ORDER BY x.step) AS position,
                              lag(x.credit_after) OVER (ORDER BY x.step) AS previous
                         FROM game.slot_gamble_step AS x
                        WHERE x.gamble_id = g.id) AS o) AS c
         WHERE c.picks <> g.step OR c.misplaced > 0 OR c.broken > 0 OR c.last_credit IS DISTINCT FROM g.credit
         ORDER BY g.id
         LIMIT $1
        """;

    // X2's money moves between its player's main account, its own escrow and the house's capital alone, and an escrow moves
    // only in its own gamble's transactions.
    private static readonly string SlotGambleMovesSql = $$"""
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT a.owner_id AS subject,
                       format('ledger transaction %s moved X2 escrow %s by %s, and is not that gamble''s', t.id, a.owner_id, e.amount) AS detail
                  FROM ledger.account AS a
                  JOIN ledger.entry AS e ON e.account_id = a.id
                  JOIN ledger.transaction AS t ON t.id = e.transaction_id
                 WHERE a.kind = {{(short)AccountKind.SlotGambleEscrow}}
                   AND NOT coalesce(t.reference_kind = {{LedgerReferenceKind.SlotGamble}} AND t.reference_id = a.owner_id, false)
                UNION ALL
                SELECT t.reference_id,
                       format('ledger transaction %s of X2 %s moved account %s (kind %s) by %s', t.id, t.reference_id, a.id, a.kind, e.amount)
                  FROM ledger.transaction AS t
                  JOIN ledger.entry AS e ON e.transaction_id = t.id
                  JOIN ledger.account AS a ON a.id = e.account_id
                  LEFT JOIN game.slot_gamble AS g ON g.id = t.reference_id
                 WHERE t.reference_kind = {{LedgerReferenceKind.SlotGamble}}
                   AND NOT coalesce((a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = g.player_id)
                                    OR (a.kind = {{(short)AccountKind.SlotGambleEscrow}} AND a.owner_id = t.reference_id)
                                    OR a.kind = {{(short)AccountKind.HouseCapital}}, false)) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // An idle gamble is collected within minutes, from any host (SlotGambleSweeper): one this late means nobody is sweeping.
    private static readonly string SlotGambleOverdueSql = $$"""
        SELECT g.id,
               format('X2 %s (player %s, game %s, holding %s) last moved at %s, and nobody collected it', g.id, g.player_id, g.game_id, g.credit, g.last_step_at),
               count(*) OVER ()
          FROM game.slot_gamble AS g
         WHERE g.status = 2 AND g.last_step_at < clock_timestamp() - interval '5 minutes'
         ORDER BY g.id
         LIMIT $1
        """;
}
