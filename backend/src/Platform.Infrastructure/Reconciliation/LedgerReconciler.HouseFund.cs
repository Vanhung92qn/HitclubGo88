using Games.TaiXiu;
using Platform.Core.Ledger;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// The house-banked games (V581: Tài Xỉu MD5, 2100): their rounds are the family's (game.round), so the balanced game's checks of a round's
/// escrow, outcome, dice and matched amount pass them by (<see cref="HouseBanked"/>), and these say what such a round must hold instead.
/// The house pays them out of its capital since V770 (the owner, 2026-12-17); the game's fund (kind 75) stays, untouched, until step 4
/// drops it — what moves it now is a move alone, never a round.
/// </summary>
public sealed class HouseFundReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "HouseFund";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.HouseFundMove], [AccountKind.HouseFund]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.HouseFundRoundEscrowHoldsItsReserve, HouseFundRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.Md5BookIsItsBets, Md5BookSql),
        new SqlCheck(ReconciliationCheck.Md5PayoutFollowsItsDice, Md5PayoutSql),
        new SqlCheck(ReconciliationCheck.Md5RoundHasItsCommitment, Md5CommitmentSql),
        new SqlCheck(ReconciliationCheck.HouseFundRoundNetsItsOutcome, HouseFundRoundNetSql),
        new SqlCheck(ReconciliationCheck.HouseFundMovesOnlyWithItsRoundsAndMoves, HouseFundMovesSql),
        new SqlCheck(ReconciliationCheck.HouseFundCompactedUnderItsGame, HouseFundCompactedSql),
    ];

    // The win's return, 1.98 in basis points: the owner's (2026-12-12; Games.TaiXiu.Md5.Md5Settlement.WinReturnBasisPoints), written here
    // as the independent witness of the game, not read from it — a change of the game's number shows here until this one follows.
    private const int Md5WinReturnBasisPoints = 19_800;

    // The rounds those checks read: every live round of a house-banked game (uq_round_live: one a game), whenever it opened, and those
    // that ended in the window (ix_round_ended). Before 2026-12-15 (M4, N1) every round of the game, at every run.
    private const string HouseBankedRecentRounds = $"""
        SELECT r.id
          FROM game.round AS r
         WHERE r.status IN (1, 2, 5) AND EXISTS (SELECT 1 FROM game.house_fund AS hf WHERE hf.game_id = r.game_id)
        UNION
        SELECT r.id
          FROM game.round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) >= {HouseFundWindowOpens}
           AND EXISTS (SELECT 1 FROM game.house_fund AS hf WHERE hf.game_id = r.game_id)
        """;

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

    // The book of each round read (HouseBankedRecentRounds; its bets are kept as long as it is): numeric, as the rules' Int128. A
    // commitment whose round is no house-banked game's is Md5CommitmentSql's to report.
    private static readonly string Md5BookSql = $$"""
        SELECT c.round_id,
               format('round %s of game %s: its book says Tài returns %s, Xỉu %s and a reserve of %s; its bets call for %s, %s and %s',
                      c.round_id, c.game_id, c.return_tai, c.return_xiu, c.reserve, k.tai, k.xiu, greatest(0, greatest(k.tai, k.xiu) - k.staked)),
               count(*) OVER ()
          FROM ({{HouseBankedRecentRounds}}) AS w
          JOIN game.taixiu_md5_round AS c ON c.round_id = w.id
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
    // here too (IS DISTINCT FROM): the balanced game's RoundOutcomeSql, which would report it, passes these rounds by. The rounds read:
    // HouseBankedRecentRounds.
    private static readonly string Md5PayoutSql = $$"""
        SELECT r.id,
               format('round %s of game %s (session %s, dice %s-%s-%s): %s positions do not hold what these dice return, the first is player %s',
                      r.id, r.game_id, r.sid, r.die1, r.die2, r.die3, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM ({{HouseBankedRecentRounds}}) AS w
          JOIN game.round AS r ON r.id = w.id AND r.status IN (2, 3)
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

    // Each round's transactions, by the reference index; the house's capital's entry in each by uq_entry_transaction_account (the capital
    // is one account, a singleton: V002). Settled: the capital gave the reserve to the bets and took the stakes and the reserve less the
    // payouts back — net, the stakes less the payouts. The rounds read: HouseBankedRecentRounds, and every round of kind 2 a transaction
    // made in the window names with an entry on the capital — the capital moving again for a round that ended long ago (a second
    // settlement under another key, say) brings it back, whenever it ended. That second arm starts from the transactions made in the
    // window (ix_transaction_created_at), never from the capital's entries: every house-banked game of the portal posts there.
    private static readonly string HouseFundRoundNetSql = $$"""
        SELECT r.id,
               format('round %s of game %s (session %s, status %s): its transactions moved the house''s capital by %s, its state calls for %s',
                      r.id, r.game_id, r.sid, r.status, coalesce(x.moved, 0), due.amount),
               count(*) OVER ()
          FROM ({{HouseBankedRecentRounds}}
                UNION
                SELECT t.reference_id
                  FROM ledger.transaction AS t
                 WHERE t.created_at >= {{HouseFundWindowOpens}} AND t.reference_kind = {{(short)LedgerReferenceKind.GameRound}}
                   AND EXISTS (SELECT 1 FROM ledger.entry AS e WHERE e.transaction_id = t.id AND e.account_id = (SELECT h.id FROM ledger.account AS h WHERE h.kind = {{(short)AccountKind.HouseCapital}} AND h.owner_id IS NULL))) AS w
          JOIN game.round AS r ON r.id = w.id
          JOIN game.house_fund AS f ON f.game_id = r.game_id
          LEFT JOIN game.taixiu_md5_round AS c ON c.round_id = r.id
          LEFT JOIN LATERAL (SELECT sum(e.amount) AS moved
                               FROM ledger.transaction AS t
                               JOIN ledger.entry AS e ON e.transaction_id = t.id AND e.account_id = (SELECT h.id FROM ledger.account AS h WHERE h.kind = {{(short)AccountKind.HouseCapital}} AND h.owner_id IS NULL)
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

    // The fund's entries made in the window (by uq_entry_account_seq: an entry never changes once made, so one read while recent is read
    // for good — before 2026-12-15, M4 N1, every entry at every run), each move done, each transaction referenced as a move, and the funds
    // themselves. Since V770 a round never moves its game's fund: the house pays out of its capital (the owner, 2026-12-17), and V770
    // stopped unless the fund had never moved (no entry, no move waiting) — so a round's entry on a fund, from the first, is reported.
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
                       format('ledger transaction %s (kind %s, key %s, reference %s/%s) moves the house fund of game %s by %s, but it is not a move of that fund done (a round pays out of the house''s capital since V770)',
                              t.id, t.kind, t.idempotency_key, coalesce(t.reference_kind::text, '-'), coalesce(t.reference_id::text, '-'),
                              f.game_id, e.amount)
                  FROM game.house_fund AS f
                  JOIN ledger.entry AS e ON e.account_id = f.account_id AND e.created_at >= {{HouseFundWindowOpens}}
                  JOIN ledger.transaction AS t ON t.id = e.transaction_id
                  LEFT JOIN game.house_fund_move AS m
                         ON t.reference_kind = {{LedgerReferenceKind.HouseFundMove}} AND m.id = t.reference_id
                 -- coalesce: a comparison with a row that is not there is NULL, and NOT (… NULL …) would pass it.
                 WHERE NOT coalesce(
                           m.game_id = f.game_id AND m.status = 1 AND t.kind = {{(short)TransactionKind.Transfer}}
                           AND e.amount = m.amount AND t.idempotency_key = 'tx:house-fund-move:' || m.id,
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

    // What P7b recorded of each fund (V016's ledger.compaction_account: one row a batch, account and game, its primary key). P7b takes
    // the rounds' transactions alone, never a move's: a record of a fund is a round that moved it. Since V770 no round may (it stopped
    // unless no fund had a record), so every record is reported — before, only one under another game than the fund's.
    private const string HouseFundCompactedSql = """
        SELECT c.batch_id,
               format('compaction batch %s recorded %s entries of game %s''s house fund, account %s (debited %s, credited %s), under game %s: a round moved the fund, which since V770 none may',
                      c.batch_id, c.entries, f.game_id, c.account_id, c.debited, c.credited, c.game_id),
               count(*) OVER ()
          FROM ledger.compaction_account AS c
          JOIN game.house_fund AS f ON f.account_id = c.account_id
         ORDER BY c.batch_id, c.account_id
         LIMIT $1
        """;
}

public sealed partial class LedgerReconciler
{
    /// <summary>
    /// Round <c>r</c> is of a house-banked game. The balanced checks skip it; <see cref="Md5CommitmentSql"/> holds every such round to a
    /// commitment, which the balanced game's rounds never have — so a game marked house-banked by mistake is reported, not passed over.
    /// </summary>
    internal const string HouseBanked = "EXISTS (SELECT 1 FROM game.house_fund AS hb WHERE hb.game_id = r.game_id)";

    /// <summary>
    /// How far back the round checks of the house-banked games read the rounds that ended (settled or voided); live ones are read
    /// whenever they opened. As the crowd's (<see cref="CrowdCheckWindow"/>): what these checks read of a round no longer changes once it
    /// has ended, so a round read while recent — at every run, every 5 minutes — is checked for good, and a run reads a few hours of
    /// rounds instead of the 30 days P7b keeps (a round every 65 s: ~40,000). No longer changes: a bet and a position are written only while
    /// their round is open (V009, for every role), its dice and close time once drawn never (V006), a commitment's book only while its
    /// round is open and what it committed to never (V603, for every role), and the ledger is append-only. Counted from the last run that
    /// completed when that is earlier than now (<see cref="HouseFundWindowOpens"/>, step M5b): a round that ended while the worker was
    /// stopped, or while every run failed, is read by the first run that completes after.
    /// </summary>
    internal const string HouseFundCheckWindow = "2 hours";
}
