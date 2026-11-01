using Platform.Core.Ledger;

namespace Platform.Infrastructure.Reconciliation;

// The mini slots (docs/THIET-KE-MINI-SLOT.md §9): a spin writes its row and its one ledger transaction together, so each is the
// other's check. Each names the spin, or the jackpot, that breaks it.
public sealed partial class LedgerReconciler
{
    // A spin moved exactly what its row says on each of the three accounts: the player's main, its jackpot and the house's
    // capital. The ledger nets a transaction per account and drops a net of zero: a missing entry reads as zero. A spin with
    // no transaction at all is one that says it moved money and did not.
    private static readonly string SlotSpinMovedSql = $$"""
        SELECT v.id,
               format('spin %s (game %s): its row says player %s, jackpot %s, house %s; its ledger transaction moved player %s, jackpot %s, house %s',
                      v.id, v.game_id, v.player_net, v.jackpot_net, v.house_net, v.player_moved, v.jackpot_moved, v.house_moved),
               count(*) OVER ()
          FROM (SELECT s.id, s.game_id,
                       s.won + s.jackpot_won - s.total_bet AS player_net,
                       s.contribution + s.top_up - s.jackpot_won AS jackpot_net,
                       s.total_bet - s.contribution - s.won - s.top_up AS house_net,
                       coalesce(m.player, 0) AS player_moved,
                       coalesce(m.jackpot, 0) AS jackpot_moved,
                       coalesce(m.house, 0) AS house_moved,
                       m.other,
                       m.transactions
                  FROM game.slot_spin AS s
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
}
