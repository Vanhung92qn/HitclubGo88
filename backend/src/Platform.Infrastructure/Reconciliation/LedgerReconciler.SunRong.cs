using System.Globalization;
using Games.SunRong;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.SunRong;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Sun Rồng (docs/THIET-KE-SUN-RONG.md §6): its rounds keep their money in their own escrow (sun_rong_round_escrow, owner = round
// id) and every ledger transaction of a round references it (SunRongRound, round id). The five checks of Rồng Hổ
// (LedgerReconciler.RongHo.cs) with Sun Rồng's tables and kinds; its colour totals (game.sunrong_round_gate, what the client is
// told) are a fourth record of the stakes, held to the bets with the positions.
public sealed class SunRongReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "SunRong";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.SunRongRound], [AccountKind.SunRongRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.SunRongEndedRoundEscrowIsEmpty, SunRongEndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.SunRongLiveRoundEscrowHoldsItsBets, SunRongLiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.SunRongPositionsEqualTheirBets, SunRongPositionsSql),
        new SqlCheck(ReconciliationCheck.SunRongRoundPaidEachPlayerItsReturn, SunRongRoundPaidSql),
        new SqlCheck(ReconciliationCheck.SunRongGameKeepsItsSchedule, SunRongScheduleSql),
        new SqlCheck(ReconciliationCheck.SunRongRoundReturnedWhatItsColourPays, SunRongReturnSql),
        new SqlCheck(ReconciliationCheck.SunRongNoBetAfterTheClose, SunRongBetAfterCloseSql),
        new SqlCheck(ReconciliationCheck.SunRongPopSharedEveryWalletOnItsColour, SunRongPopWalletsSql),
    ];

    // A Sun Rồng round settled or refunded has emptied its escrow.
    private static readonly string SunRongEndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Sun Rong round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.gn, r.status, a.balance),
               count(*) OVER ()
          FROM game.sunrong_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.SunRongRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)SunRongRoundStatus.Settled}}, {{(short)SunRongRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live Sun Rồng round's escrow holds exactly its bets, and its positions and its colour totals hold them too.
    private static readonly string SunRongLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Sun Rong round %s (#%s, status %s): its escrow holds %s, its bets sum to %s, its positions to %s, its colours to %s',
                      r.id, r.gn, r.status, coalesce(a.balance, 0), b.total, p.total, g.total),
               count(*) OVER ()
          FROM game.sunrong_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.SunRongRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.sunrong_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.sunrong_round_player AS pos WHERE pos.round_id = r.id) AS p
         CROSS JOIN LATERAL (SELECT coalesce(sum(col.stake), 0) AS total FROM game.sunrong_round_gate AS col WHERE col.round_id = r.id) AS g
         WHERE r.status IN ({{(short)SunRongRoundStatus.Open}}, {{(short)SunRongRoundStatus.Closed}}, {{(short)SunRongRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total OR b.total <> g.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position is the sum of its player's bets in the round, and every colour total the sum of the colour's bets — both
    // ways: a position or a total without bets, bets without one.
    private const string SunRongPositionsSql = """
        WITH broken AS (
            SELECT coalesce(p.round_id, b.round_id) AS round_id, 'player ' || coalesce(p.player_id, b.player_id) AS what
              FROM game.sunrong_round_player AS p
              FULL JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                           FROM game.sunrong_bet AS bet
                          GROUP BY bet.round_id, bet.player_id) AS b
                     ON b.round_id = p.round_id AND b.player_id = p.player_id
             WHERE coalesce(p.stake, 0) <> coalesce(b.amount, 0)
            UNION ALL
            SELECT coalesce(g.round_id, b.round_id), 'colour ' || coalesce(g.gate, b.gate)
              FROM game.sunrong_round_gate AS g
              FULL JOIN (SELECT bet.round_id, bet.gate, sum(bet.amount) AS amount
                           FROM game.sunrong_bet AS bet
                          GROUP BY bet.round_id, bet.gate) AS b
                     ON b.round_id = g.round_id AND b.gate = g.gate
             WHERE coalesce(g.stake, 0) <> coalesce(b.amount, 0))
        SELECT x.round_id,
               format('Sun Rong round %s: %s positions or colour totals are not the sum of their bets, the first is %s',
                      x.round_id, count(*), min(x.what)),
               count(*) OVER ()
          FROM broken AS x
         GROUP BY x.round_id
         ORDER BY 1
         LIMIT $1
        """;

    // What a Sun Rồng round's settlement or void credited to each player's MAIN account, against its position: a settled round
    // credits each player its stored return (and every player of it has one), a refunded round its stake; a live round has no
    // result stored. A loser is credited nothing, and has no entry: a zero credit is not posted.
    private static readonly string SunRongRoundPaidSql = $$"""
        SELECT r.id,
               format('Sun Rong round %s (#%s, status %s): %s players were not paid what their position says, the first is player %s',
                      r.id, r.gn, r.status, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.sunrong_round AS r
          JOIN game.sunrong_round_player AS p ON p.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id, sum(e.amount) AS amount
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.SunRongRound}}
                        AND t.kind IN ({{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})
                        AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS paid
                 ON paid.round_id = r.id AND paid.player_id = p.player_id
         WHERE (r.status = {{(short)SunRongRoundStatus.Settled}} AND (p.returned IS NULL OR coalesce(paid.amount, 0) <> p.returned))
            OR (r.status = {{(short)SunRongRoundStatus.Voided}} AND coalesce(paid.amount, 0) <> p.stake)
            OR (r.status NOT IN ({{(short)SunRongRoundStatus.Settled}}, {{(short)SunRongRoundStatus.Voided}})
                AND (p.returned IS NOT NULL OR coalesce(paid.amount, 0) <> 0))
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // A settled Sun Rồng round returned each player its bets on the colour the round STORED, at that colour's odds — what the client
    // was shown at the close (docs/THIET-KE-SUN-RONG.md §6.6). The odds are the game's own (Paytable), written into the statement
    // from the code, never typed again.
    private static readonly string SunRongReturnSql = $$"""
        SELECT r.id,
               format('Sun Rong round %s (#%s, colour %s): %s players were returned other than their bets on it pay, the first is player %s',
                      r.id, r.gn, r.gem, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.sunrong_round AS r
          JOIN game.sunrong_round_player AS p ON p.round_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(b.amount), 0) AS staked
                               FROM game.sunrong_bet AS b
                              WHERE b.round_id = r.id AND b.player_id = p.player_id AND b.gate = r.gem) AS won
         WHERE r.status = {{(short)SunRongRoundStatus.Settled}}
           AND p.returned IS DISTINCT FROM won.staked * (ARRAY[{{SunRongMultiples}}]::bigint[])[r.gem]
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // No Sun Rồng bet was taken at or after its round's betting deadline (closes_at): placed_at is the reading of the database's clock
    // that admitted it, taken in the statement that wrote it, under its locks (SunRongRoundStore.WriteBetAsync; docs/THIET-KE-SUN-RONG.md
    // §6.6). Held to the deadline, not to the driver's close: a bet admitted between the two is what it must catch (review rounds 1-2).
    // A round frozen to be refunded before its deadline takes no bet after the freeze (V230's GAM03), and refunds every one it has.
    private const string SunRongBetAfterCloseSql = """
        SELECT r.id,
               format('Sun Rong round %s (#%s): %s bets were placed at or after its betting closed at %s, the first is bet %s',
                      r.id, r.gn, count(*), r.closes_at, min(b.id)),
               count(*) OVER ()
          FROM game.sunrong_round AS r
          JOIN game.sunrong_bet AS b ON b.round_id = r.id
         WHERE b.placed_at >= r.closes_at
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    /// <summary>The return multiple of each colour, by code (1..7): Games.SunRong's paytable, as SQL.</summary>
    private static string SunRongMultiples =>
        string.Join(", ", Enumerable.Range(1, Gems.Count).Select(code => Paytable.ReturnMultiple(Gems.Of(code)).ToString(CultureInfo.InvariantCulture)));

    // A Sun Rồng round still live past its settlement time and the grace: nobody settles or refunds it, its stakes sit in its
    // escrow and the game stands still (one round live at a time). now(): the snapshot's own time.
    private static readonly string SunRongScheduleSql = $$"""
        SELECT r.id,
               format('Sun Rong round %s (#%s) is still live (status %s) %s after it was due to settle: the game stands still',
                      r.id, r.gn, r.status, date_trunc('second', now() - r.settles_at)),
               count(*) OVER ()
          FROM game.sunrong_round AS r
         WHERE r.status IN ({{(short)SunRongRoundStatus.Open}}, {{(short)SunRongRoundStatus.Closed}}, {{(short)SunRongRoundStatus.Voiding}})
           AND now() > r.settles_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;

    // A popped Sun Rồng jackpot against its round's bets on the popped colour, player by player, both ways: each wallet that bet the
    // colour has a real player's share of exactly that stake, and no real player's share is of anyone else. Read only while the round
    // still has its bets (a compacted round's are gone).
    private const string SunRongPopWalletsSql = """
        SELECT p.id,
               format('Sun Rong jackpot pop %s (round %s, colour %s): player %s bet %s on the colour, its real player''s share holds a stake of %s',
                      p.id, p.round_id, p.gate, d.player_id, coalesce(d.staked, 0), coalesce(d.stake, 0)),
               count(*) OVER ()
          FROM game.jackpot_pop AS p
          JOIN game.sunrong_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
         CROSS JOIN LATERAL (
               SELECT coalesce(b.player_id, s.player_id) AS player_id, b.staked, s.stake
                 FROM (SELECT bet.player_id, sum(bet.amount) AS staked
                         FROM game.sunrong_bet AS bet
                        WHERE bet.round_id = p.round_id AND bet.gate = p.gate
                        GROUP BY bet.player_id) AS b
                 FULL JOIN (SELECT x.player_id, x.stake
                              FROM game.jackpot_share AS x
                             WHERE x.pop_id = p.id AND x.wallet) AS s ON s.player_id = b.player_id) AS d
         WHERE p.status = 2
           AND coalesce(d.staked, 0) <> coalesce(d.stake, 0)
           AND EXISTS (SELECT 1 FROM game.sunrong_bet AS kept WHERE kept.round_id = p.round_id)
         ORDER BY p.id
         LIMIT $1
        """;
}
