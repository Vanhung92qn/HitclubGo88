using Platform.Infrastructure.Games.TaiXiu;
using Games.TaiXiu.Classic;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// The Tài Xỉu crowd (docs/THIET-KE-P7C.md §6.2): its pools bet in chunks, each shown as the shares stored with it. The money
// is a bet like any other, checked by Tài Xỉu's checks above; what this one holds is that what is SHOWN is what was bet.
public sealed class CrowdReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "Crowd";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = ReconciliationClaims.None;

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.CrowdShownAsItBet, CrowdShownAsItBetSql),
    ];

    // A crowd pool's bet without its chunk, or a landed chunk that is not its bet: the bet of another round, side or player
    // than its side's pool, or of another amount than its shares. Either way the round's session detail is not served.
    //
    // Only the rounds opened in the last CrowdCheckWindow: chunks and bets never change once their round has ended, so a
    // round checked while it is recent — at every run, every 5 minutes — is checked for good, and the run reads a few
    // hours of rows (the chunks by their key, the bets by ix_bet_round) instead of 30 days of them: ~1.6 million chunks and
    // game.bet whole, which has no index by player. No round opened in the window: nothing is read. The window opens at the last
    // run that completed less its length, so a stopped worker's rounds are read too (CrowdWindowOpens, LedgerReconciler.Window.cs).
    private static readonly string CrowdShownAsItBetSql = $"""
        WITH recent AS (
            SELECT coalesce(min(r.id), (SELECT coalesce(max(x.id), 0) + 1 FROM game.round AS x)) AS first_id
              FROM game.round AS r
             WHERE r.opens_at >= {CrowdWindowOpens})
        SELECT r.round_id,
               format('Tài Xỉu round %s: %s crowd bet(s) not shown as placed (a pool''s bet without its chunk, or a chunk that is not its bet), the first bet %s',
                      r.round_id, count(*), min(r.bet_id)),
               count(*) OVER ()
          FROM (SELECT b.round_id, b.id AS bet_id
                  FROM recent
                  JOIN game.crowd_chunk AS c ON c.round_id >= recent.first_id
                  JOIN game.bet AS b ON b.request_id = c.request_id
                  LEFT JOIN game.crowd_pool AS p ON p.game_id = {TaiXiuClassicGame.GameId} AND p.side = c.side
                 WHERE b.round_id <> c.round_id OR b.side <> c.side OR p.player_id IS DISTINCT FROM b.player_id
                    OR b.amount <> (SELECT sum(a.amount) FROM unnest(c.amounts) AS a (amount))
                UNION ALL
                SELECT b.round_id, b.id
                  FROM recent
                  JOIN game.bet AS b ON b.round_id >= recent.first_id
                  JOIN game.crowd_pool AS p ON p.player_id = b.player_id
                 WHERE NOT EXISTS (SELECT 1 FROM game.crowd_chunk AS c WHERE c.request_id = b.request_id)) AS r
         GROUP BY r.round_id
         ORDER BY r.round_id
         LIMIT $1
        """;
}

public sealed partial class LedgerReconciler
{
    /// <summary>
    /// How far back the crowd check reads (<see cref="ReconciliationCheck.CrowdShownAsItBet"/>): rounds opened since — counted from the
    /// last run that completed when that is earlier than now (<see cref="CrowdWindowOpens"/>).
    /// </summary>
    internal const string CrowdCheckWindow = "2 hours";
}
