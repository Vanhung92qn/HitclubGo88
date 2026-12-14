using Games.TaiXiu;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// The house-banked games (V581: Tài Xỉu MD5, 2100): their rounds are the family's (game.round), so the balanced game's checks of a round's
/// escrow, outcome, dice and matched amount pass them by (<see cref="HouseBanked"/>), and these say what such a round must hold instead.
/// </summary>
public sealed partial class LedgerReconciler
{
    /// <summary>
    /// Round <c>r</c> is of a house-banked game. The balanced checks skip it; <see cref="Md5CommitmentSql"/> holds every such round to a
    /// commitment, which the balanced game's rounds never have — so a game marked house-banked by mistake is reported, not passed over.
    /// </summary>
    private const string HouseBanked = "EXISTS (SELECT 1 FROM game.house_fund AS hb WHERE hb.game_id = r.game_id)";

    // The win's return, 1.98 in basis points: the owner's (2026-12-12; Games.TaiXiu.Md5.Md5Settlement.WinReturnBasisPoints), written here
    // as the independent witness of the game, not read from it — a change of the game's number shows here until this one follows.
    private const int Md5WinReturnBasisPoints = 19_800;

    // Live (open, closed, frozen to void): the escrow holds the bets and the reserve the commitment's book says. A round without a
    // commitment is held to its bets alone, and reported by Md5CommitmentSql.
    private static readonly string HouseFundRoundEscrowSql = $$"""
        SELECT r.id,
               format('round %s of game %s (session %s, status %s): its escrow holds %s, its bets sum to %s and its reserve is %s',
                      r.id, r.game_id, r.sid, r.status, coalesce(a.balance, 0), b.total, coalesce(c.reserve, 0)),
               count(*) OVER ()
          FROM game.house_fund AS f
          JOIN game.round AS r ON r.game_id = f.game_id AND r.status IN (1, 2, 5)
          LEFT JOIN game.taixiu_md5_round AS c ON c.round_id = r.id
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.RoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.bet AS bet WHERE bet.round_id = r.id) AS b
         WHERE coalesce(a.balance, 0) <> b.total + coalesce(c.reserve, 0)
         ORDER BY r.id
         LIMIT $1
        """;

    // The book, every commitment (its round's bets are kept as long as it is): numeric, as the rules' Int128.
    private static readonly string Md5BookSql = $$"""
        SELECT c.round_id,
               format('round %s of game %s: its book says Tài returns %s, Xỉu %s and a reserve of %s; its bets call for %s, %s and %s',
                      c.round_id, c.game_id, c.return_tai, c.return_xiu, c.reserve, k.tai, k.xiu, greatest(0, greatest(k.tai, k.xiu) - k.staked)),
               count(*) OVER ()
          FROM game.taixiu_md5_round AS c
         CROSS JOIN LATERAL (SELECT coalesce(sum(div(b.amount::numeric * {{Md5WinReturnBasisPoints}}, {{BasisPoints.Whole}}))
                                                 FILTER (WHERE b.side = {{(byte)Side.Tai}}), 0) AS tai,
                                    coalesce(sum(div(b.amount::numeric * {{Md5WinReturnBasisPoints}}, {{BasisPoints.Whole}}))
                                                 FILTER (WHERE b.side = {{(byte)Side.Xiu}}), 0) AS xiu,
                                    coalesce(sum(b.amount), 0) AS staked
                               FROM game.bet AS b
                              WHERE b.round_id = c.round_id) AS k
         WHERE c.return_tai <> k.tai OR c.return_xiu <> k.xiu OR c.reserve <> greatest(0, greatest(k.tai, k.xiu) - k.staked)
         ORDER BY c.round_id
         LIMIT $1
        """;

    // Each position of a round with dice, against those dice: Tài wins a total above 10 (Dice.cs). A position without its outcome fails
    // here too (IS DISTINCT FROM): the balanced game's RoundOutcomeSql, which would report it, passes these rounds by.
    private static readonly string Md5PayoutSql = $$"""
        SELECT r.id,
               format('round %s of game %s (session %s, dice %s-%s-%s): %s positions do not hold what these dice return, the first is player %s',
                      r.id, r.game_id, r.sid, r.die1, r.die2, r.die3, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.house_fund AS f
          JOIN game.round AS r ON r.game_id = f.game_id AND r.status IN (2, 3)
          JOIN game.round_player AS p ON p.round_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(div(b.amount::numeric * {{Md5WinReturnBasisPoints}}, {{BasisPoints.Whole}})), 0) AS returned
                               FROM game.bet AS b
                              WHERE b.round_id = r.id AND b.player_id = p.player_id
                                AND b.side = CASE WHEN r.die1 + r.die2 + r.die3 > 10 THEN {{(byte)Side.Tai}} ELSE {{(byte)Side.Xiu}} END) AS due
         WHERE p.refund IS DISTINCT FROM 0 OR p.rake IS DISTINCT FROM 0 OR p.payout IS DISTINCT FROM due.returned
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    private const string Md5CommitmentSql = """
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT r.id AS subject,
                       format('round %s of house-banked game %s (session %s) has no commitment', r.id, r.game_id, r.sid) AS detail
                  FROM game.house_fund AS f
                  JOIN game.round AS r ON r.game_id = f.game_id
                 WHERE NOT EXISTS (SELECT 1 FROM game.taixiu_md5_round AS c WHERE c.round_id = r.id)
                UNION ALL
                SELECT c.round_id,
                       format('the commitment of round %s names game %s, session %s; its round is of game %s, session %s%s',
                              c.round_id, c.game_id, c.sid, r.game_id, r.sid,
                              CASE WHEN EXISTS (SELECT 1 FROM game.house_fund AS f WHERE f.game_id = c.game_id) THEN ''
                                   ELSE ', and the game is not house-banked' END)
                  FROM game.taixiu_md5_round AS c
                  JOIN game.round AS r ON r.id = c.round_id
                 WHERE r.game_id <> c.game_id OR r.sid <> c.sid
                    OR NOT EXISTS (SELECT 1 FROM game.house_fund AS f WHERE f.game_id = c.game_id)) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // Each round's transactions, by the reference index; the fund's entry in each by uq_entry_transaction_account. Settled: the fund gave
    // the reserve to the bets and took the stakes and the reserve less the payouts back — net, the stakes less the payouts.
    private static readonly string HouseFundRoundNetSql = $$"""
        SELECT r.id,
               format('round %s of game %s (session %s, status %s): its transactions moved the fund by %s, its state calls for %s',
                      r.id, r.game_id, r.sid, r.status, coalesce(x.moved, 0), due.amount),
               count(*) OVER ()
          FROM game.house_fund AS f
          JOIN game.round AS r ON r.game_id = f.game_id
          LEFT JOIN game.taixiu_md5_round AS c ON c.round_id = r.id
          LEFT JOIN LATERAL (SELECT sum(e.amount) AS moved
                               FROM ledger.transaction AS t
                               JOIN ledger.entry AS e ON e.transaction_id = t.id AND e.account_id = f.account_id
                              WHERE t.reference_kind = {{(short)LedgerReferenceKind.GameRound}} AND t.reference_id = r.id) AS x ON true
         CROSS JOIN LATERAL (SELECT CASE r.status
                                        WHEN 3 THEN (SELECT coalesce(sum(p.stake - p.payout), 0) FROM game.round_player AS p WHERE p.round_id = r.id)
                                        WHEN 4 THEN 0
                                        ELSE -coalesce(c.reserve, 0)
                                    END AS amount) AS due
         WHERE coalesce(x.moved, 0) <> due.amount
         ORDER BY r.id
         LIMIT $1
        """;

    // The fund's every entry (by uq_entry_account_seq), each move done, each transaction referenced as a move, and the funds themselves.
    private static readonly string HouseFundMovesSql = $$"""
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT f.game_id::bigint AS subject,
                       format('game %s''s house fund is account %s, of kind %s owned by %s: a fund is an account of kind %s its game owns',
                              f.game_id, a.id, a.kind, coalesce(a.owner_id::text, 'nobody'), {{(short)AccountKind.HouseFund}}) AS detail
                  FROM game.house_fund AS f
                  JOIN ledger.account AS a ON a.id = f.account_id
                 WHERE a.kind <> {{(short)AccountKind.HouseFund}} OR a.owner_id IS DISTINCT FROM f.game_id
                UNION ALL
                SELECT a.id,
                       format('account %s of kind %s (owner %s) is no game''s house fund', a.id, a.kind, coalesce(a.owner_id::text, 'nobody'))
                  FROM ledger.account AS a
                 WHERE a.kind = {{(short)AccountKind.HouseFund}}
                   AND NOT EXISTS (SELECT 1 FROM game.house_fund AS f WHERE f.account_id = a.id)
                UNION ALL
                SELECT t.id,
                       format('ledger transaction %s (kind %s, key %s, reference %s/%s) moves the house fund of game %s by %s, but it is neither a bet, settlement or void of one of that game''s rounds nor a move of that fund done',
                              t.id, t.kind, t.idempotency_key, coalesce(t.reference_kind::text, '-'), coalesce(t.reference_id::text, '-'),
                              f.game_id, e.amount)
                  FROM game.house_fund AS f
                  JOIN ledger.entry AS e ON e.account_id = f.account_id
                  JOIN ledger.transaction AS t ON t.id = e.transaction_id
                  LEFT JOIN game.round AS r
                         ON t.reference_kind = {{(short)LedgerReferenceKind.GameRound}} AND r.id = t.reference_id
                  LEFT JOIN game.house_fund_move AS m
                         ON t.reference_kind = {{LedgerReferenceKind.HouseFundMove}} AND m.id = t.reference_id
                 -- coalesce: a comparison with a row that is not there is NULL, and NOT (… NULL …) would pass it.
                 WHERE NOT coalesce(
                           (r.game_id = f.game_id
                            AND t.kind IN ({{(short)TransactionKind.Bet}}, {{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}}))
                           OR (m.game_id = f.game_id AND m.status = 1 AND t.kind = {{(short)TransactionKind.Transfer}}
                               AND e.amount = m.amount AND t.idempotency_key = 'tx:house-fund-move:' || m.id),
                           false)
                UNION ALL
                SELECT m.id,
                       format('house fund move %s of game %s (%s) says done, but no transfer tx:house-fund-move:%s moves exactly that between the house''s capital and the fund',
                              m.id, m.game_id, m.amount, m.id)
                  FROM game.house_fund_move AS m
                  JOIN game.house_fund AS f ON f.game_id = m.game_id
                 WHERE m.status = 1
                   AND NOT EXISTS (
                       SELECT 1
                         FROM ledger.transaction AS t
                        WHERE t.reference_kind = {{LedgerReferenceKind.HouseFundMove}} AND t.reference_id = m.id
                          AND t.idempotency_key = 'tx:house-fund-move:' || m.id AND t.kind = {{(short)TransactionKind.Transfer}}
                          AND (SELECT count(*) FROM ledger.entry AS x WHERE x.transaction_id = t.id) = 2
                          AND EXISTS (SELECT 1 FROM ledger.entry AS x
                                       WHERE x.transaction_id = t.id AND x.account_id = f.account_id AND x.amount = m.amount)
                          AND EXISTS (SELECT 1 FROM ledger.entry AS x JOIN ledger.account AS k ON k.id = x.account_id
                                       WHERE x.transaction_id = t.id AND k.kind = {{(short)AccountKind.HouseCapital}} AND x.amount = -m.amount))
                UNION ALL
                SELECT t.id,
                       format('ledger transaction %s (key %s) is referenced as house fund move %s, which %s',
                              t.id, t.idempotency_key, t.reference_id,
                              CASE WHEN m.id IS NULL THEN 'does not exist' ELSE format('says %s, not done', m.status) END)
                  FROM ledger.transaction AS t
                  LEFT JOIN game.house_fund_move AS m ON m.id = t.reference_id
                 WHERE t.reference_kind = {{LedgerReferenceKind.HouseFundMove}} AND (m.id IS NULL OR m.status <> 1)) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // What P7b recorded of each fund (V016's ledger.compaction_account: one row a batch, account and game, its primary key).
    private const string HouseFundCompactedSql = """
        SELECT c.batch_id,
               format('compaction batch %s recorded %s entries of game %s''s house fund, account %s (debited %s, credited %s), under game %s',
                      c.batch_id, c.entries, f.game_id, c.account_id, c.debited, c.credited, c.game_id),
               count(*) OVER ()
          FROM ledger.compaction_account AS c
          JOIN game.house_fund AS f ON f.account_id = c.account_id
         WHERE c.game_id <> f.game_id
         ORDER BY c.batch_id, c.account_id
         LIMIT $1
        """;
}
