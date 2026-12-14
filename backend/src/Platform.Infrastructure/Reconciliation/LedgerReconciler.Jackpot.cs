using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Reconciliation;

// The shared jackpot, version 2 (docs/THIET-KE-HU.md §6, §9): its pool is a number beside the game, never money; the one money
// of a pop is its real players' shares, game.jackpot_share rows marked wallet, which the house's capital pays into their main
// accounts in one transfer referenced to the pop (JackpotPop, pop id) before the round's settlement. Three checks: that
// transfer is exactly those shares; no shared pop stays unpaid; and (by game, while its bets are kept) everyone with a wallet
// on the popped gate has its share.
public sealed partial class LedgerReconciler
{
    // Every transaction referenced as a pop, read from the reference index: a transfer of a popped pop whose entries are, as a
    // multiset, the pop's real players' shares (each on its player's main account) and their sum off the house's capital —
    // compared both ways, so an entry too many, one missing or one of another amount are all found.
    private static readonly string JackpotPopPaidSql = $$"""
        WITH paid AS (
            SELECT t.id, t.kind, t.idempotency_key, t.reference_id AS pop_id
              FROM ledger.transaction AS t
             WHERE t.reference_kind = {{LedgerReferenceKind.JackpotPop}}),
        expected AS (
            SELECT p.id AS transaction_id, a.id AS account_id, s.won AS amount
              FROM paid AS p
              JOIN game.jackpot_share AS s ON s.pop_id = p.pop_id AND s.wallet AND s.won > 0
              JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = s.player_id AND a.asset = 1
            UNION ALL
            SELECT p.id, h.id, -sum(s.won)
              FROM paid AS p
              JOIN game.jackpot_share AS s ON s.pop_id = p.pop_id AND s.wallet AND s.won > 0
             CROSS JOIN ledger.account AS h
             WHERE h.kind = {{(short)AccountKind.HouseCapital}} AND h.owner_id IS NULL AND h.asset = 1
             GROUP BY p.id, h.id),
        actual AS (
            SELECT e.transaction_id, e.account_id, e.amount
              FROM paid AS p
              JOIN ledger.entry AS e ON e.transaction_id = p.id),
        differ AS (
            SELECT d.transaction_id FROM (SELECT * FROM expected EXCEPT ALL SELECT * FROM actual) AS d
            UNION
            SELECT d.transaction_id FROM (SELECT * FROM actual EXCEPT ALL SELECT * FROM expected) AS d)
        SELECT p.id,
               format('ledger transaction %s (kind %s, key %s) pays jackpot pop %s, but is not a transfer of a popped pop of exactly its real players'' shares, each to its main account, from the house''s capital',
                      p.id, p.kind, p.idempotency_key, p.pop_id),
               count(*) OVER ()
          FROM paid AS p
         WHERE p.kind <> {{(short)TransactionKind.Transfer}}
            OR NOT EXISTS (SELECT 1 FROM game.jackpot_pop AS j WHERE j.id = p.pop_id AND j.status = {{(short)JackpotPopStatus.Popped}})
            OR p.id IN (SELECT d.transaction_id FROM differ AS d)
         ORDER BY p.id
         LIMIT $1
        """;

    // A pop that real players shared, decided well before now, with no transfer referenced to it: its round's settlement pays
    // the shares first, seconds after the close, so ten minutes without one is a settlement that does not happen.
    private static readonly string JackpotPaidInTimeSql = $$"""
        SELECT p.id,
               format('jackpot pop %s of game %s (round #%s) popped at %s and its real players'' shares of %s are still unpaid',
                      p.id, p.game_id, p.gn, p.decided_at, s.owed),
               count(*) OVER ()
          FROM game.jackpot_pop AS p
         CROSS JOIN LATERAL (SELECT sum(x.won) AS owed
                               FROM game.jackpot_share AS x
                              WHERE x.pop_id = p.id AND x.wallet AND x.won > 0) AS s
         WHERE p.status = {{(short)JackpotPopStatus.Popped}}
           AND s.owed IS NOT NULL
           AND p.decided_at < clock_timestamp() - interval '10 minutes'
           AND NOT EXISTS (SELECT 1
                             FROM ledger.transaction AS t
                            WHERE t.reference_kind = {{LedgerReferenceKind.JackpotPop}} AND t.reference_id = p.id)
         ORDER BY p.id
         LIMIT $1
        """;

    // A popped Rồng Hổ jackpot against its round's bets on the popped gate, player by player, both ways: each wallet that bet
    // the gate has a real player's share of exactly that stake, and no real player's share is of anyone else. Read only while
    // the round still has its bets (a compacted round's are gone).
    private const string RongHoPopWalletsSql = """
        SELECT p.id,
               format('Rong Ho jackpot pop %s (round %s, gate %s): player %s bet %s on the gate, its real player''s share holds a stake of %s',
                      p.id, p.round_id, p.gate, d.player_id, coalesce(d.staked, 0), coalesce(d.stake, 0)),
               count(*) OVER ()
          FROM game.jackpot_pop AS p
          JOIN game.rongho_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
         CROSS JOIN LATERAL (
               SELECT coalesce(b.player_id, s.player_id) AS player_id, b.staked, s.stake
                 FROM (SELECT bet.player_id, sum(bet.amount) AS staked
                         FROM game.rongho_bet AS bet
                        WHERE bet.round_id = p.round_id AND bet.gate = p.gate
                        GROUP BY bet.player_id) AS b
                 FULL JOIN (SELECT x.player_id, x.stake
                              FROM game.jackpot_share AS x
                             WHERE x.pop_id = p.id AND x.wallet) AS s ON s.player_id = b.player_id) AS d
         WHERE p.status = 2
           AND coalesce(d.staked, 0) <> coalesce(d.stake, 0)
           AND EXISTS (SELECT 1 FROM game.rongho_bet AS kept WHERE kept.round_id = p.round_id)
         ORDER BY p.id
         LIMIT $1
        """;

    // A popped Tài Xỉu jackpot (docs/THIET-KE-HU.md §13.8) against its round's bets on the popped side, player by player, both
    // ways: every real player (identity.player.kind = 1 — the close's own predicate) whose bets there matched something has a real
    // player's share of exactly what they matched; no share marked a wallet is anyone else's (a bot, the crowd, a kind added later:
    // none is ever paid); and no real player is shown as a name, never paid. Read only while the round still has its bets (a
    // compacted round's are gone).
    private const string TaiXiuPopWalletsSql = """
        SELECT p.id,
               format('Tai Xiu jackpot pop %s (round %s, side %s): player %s (kind %s) matched %s on the side, its real player''s share holds a stake of %s%s',
                      p.id, p.round_id, p.gate, d.player_id, k.kind, coalesce(d.matched, 0), coalesce(d.stake, 0),
                      CASE WHEN d.named THEN ', and it is shown as a name that is never paid' ELSE '' END),
               count(*) OVER ()
          FROM game.jackpot_pop AS p
         CROSS JOIN LATERAL (
               SELECT coalesce(b.player_id, s.player_id) AS player_id, b.matched, s.stake, coalesce(s.named, false) AS named
                 FROM (SELECT bet.player_id, sum(bet.amount - bet.refund) AS matched
                         FROM game.bet AS bet
                         JOIN identity.player AS real ON real.id = bet.player_id AND real.kind = 1
                        WHERE bet.round_id = p.round_id AND bet.side = p.gate
                        GROUP BY bet.player_id
                       HAVING sum(bet.amount - bet.refund) > 0) AS b
                 FULL JOIN (SELECT x.player_id,
                                   sum(x.stake) FILTER (WHERE x.wallet) AS stake,
                                   bool_or(NOT x.wallet AND who.kind = 1) AS named
                              FROM game.jackpot_share AS x
                              JOIN identity.player AS who ON who.id = x.player_id
                             WHERE x.pop_id = p.id
                             GROUP BY x.player_id) AS s ON s.player_id = b.player_id) AS d
          JOIN identity.player AS k ON k.id = d.player_id
         WHERE p.game_id = 100 AND p.status = 2
           AND (coalesce(d.matched, 0) <> coalesce(d.stake, 0) OR d.named)
           AND EXISTS (SELECT 1 FROM game.bet AS kept WHERE kept.round_id = p.round_id)
         ORDER BY p.id, d.player_id
         LIMIT $1
        """;
}
