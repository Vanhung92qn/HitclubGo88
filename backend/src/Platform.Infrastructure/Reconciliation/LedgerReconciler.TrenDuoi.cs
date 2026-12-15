using Platform.Core.Ledger;
using Platform.Infrastructure.Games.TrenDuoi;

namespace Platform.Infrastructure.Reconciliation;

// Trên Dưới (docs/THIET-KE-TREN-DUOI.md §10): a session keeps its credit in its own escrow (tren_duoi_session_escrow, owner =
// session id) and every ledger transaction of a session references it (TrenDuoiSession, session id) — none of the other games'
// checks sees them. Each check reads game.trenduoi_* against the ledger's own entries in the same snapshot as the others: a
// step commits its rows and its entries together. Each names the session that breaks it.
public sealed class TrenDuoiReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "TrenDuoi";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.TrenDuoiSession], [AccountKind.TrenDuoiSessionEscrow, AccountKind.JackpotReal]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.TrenDuoiOpenEscrowHoldsTheCredit, TrenDuoiOpenEscrowSql),
        new SqlCheck(ReconciliationCheck.TrenDuoiEndedEscrowIsEmpty, TrenDuoiEndedEscrowSql),
        new SqlCheck(ReconciliationCheck.TrenDuoiMainMovedAsTheSessionSays, TrenDuoiMainSql),
        new SqlCheck(ReconciliationCheck.TrenDuoiStepsLeadToTheSession, TrenDuoiStepsSql),
        new SqlCheck(ReconciliationCheck.TrenDuoiJackpotHoldsItsSeed, TrenDuoiPoolSql),
        new SqlCheck(ReconciliationCheck.TrenDuoiNoSessionIsLeftBehind, TrenDuoiOverdueSql),
    ];

    // An open session's escrow holds exactly its credit: the two records of every step.
    private static readonly string TrenDuoiOpenEscrowSql = $$"""
        SELECT s.id,
               format('Trên Dưới session %s (player %s, step %s): it holds %s, its escrow %s', s.id, s.player_id, s.step, s.credit, coalesce(a.balance, 0)),
               count(*) OVER ()
          FROM game.trenduoi_session AS s
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.TrenDuoiSessionEscrow}} AND a.owner_id = s.id
         WHERE s.status = {{(short)TrenDuoiStatus.Open}} AND coalesce(a.balance, 0) <> s.credit
         ORDER BY s.id
         LIMIT $1
        """;

    // A session stopped or lost has emptied its escrow.
    private static readonly string TrenDuoiEndedEscrowSql = $$"""
        SELECT s.id,
               format('Trên Dưới session %s (player %s, status %s) has ended, but its escrow holds %s', s.id, s.player_id, s.status, a.balance),
               count(*) OVER ()
          FROM game.trenduoi_session AS s
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.TrenDuoiSessionEscrow}} AND a.owner_id = s.id
         WHERE s.status <> {{(short)TrenDuoiStatus.Open}} AND a.balance <> 0
         ORDER BY s.id
         LIMIT $1
        """;

    // What a session moved on its player's main account: the stake out, what its stop paid in, what its jackpot paid in.
    private static readonly string TrenDuoiMainSql = $$"""
        SELECT s.id,
               format('Trên Dưới session %s (player %s, status %s): its player''s main account moved %s, the session says %s', s.id, s.player_id, s.status, coalesce(m.amount, 0), v.says),
               count(*) OVER ()
          FROM game.trenduoi_session AS s
         CROSS JOIN LATERAL (SELECT -s.stake + coalesce(s.jackpot_won, 0)
                                    + CASE WHEN s.status = {{(short)TrenDuoiStatus.Stopped}} THEN s.credit ELSE 0 END AS says) AS v
          LEFT JOIN LATERAL (SELECT sum(e.amount) AS amount
                               FROM ledger.transaction AS t
                               JOIN ledger.entry AS e ON e.transaction_id = t.id
                               JOIN ledger.account AS a ON a.id = e.account_id
                              WHERE t.reference_kind = {{LedgerReferenceKind.TrenDuoiSession}} AND t.reference_id = s.id
                                AND a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = s.player_id) AS m ON true
         WHERE coalesce(m.amount, 0) <> v.says
         ORDER BY s.id
         LIMIT $1
        """;

    // A session's steps follow one another without a gap, each credit where the last one left it, the last where the session
    // stands; and a card shown is the card stored for it unless the step says it was steered (V180's CHECK, read back).
    private static readonly string TrenDuoiStepsSql = $$"""
        SELECT s.id,
               format('Trên Dưới session %s (step %s, credit %s): its %s steps do not lead there', s.id, s.step, s.credit, c.steps),
               count(*) OVER ()
          FROM game.trenduoi_session AS s
         CROSS JOIN LATERAL (
               SELECT count(*) AS steps,
                      count(*) FILTER (WHERE t.step <> o.position - 1) AS misplaced,
                      count(*) FILTER (WHERE o.previous IS NOT NULL AND o.previous <> t.credit_before) AS broken,
                      (array_agg(t.credit_after ORDER BY t.step DESC))[1] AS last_credit,
                      (array_agg(t.card ORDER BY t.step DESC))[1] AS last_card
                 FROM game.trenduoi_step AS t
                 JOIN LATERAL (SELECT row_number() OVER (ORDER BY x.step) AS position,
                                      lag(x.credit_after) OVER (ORDER BY x.step) AS previous, x.step
                                 FROM game.trenduoi_step AS x WHERE x.session_id = s.id) AS o ON o.step = t.step
                WHERE t.session_id = s.id) AS c
         WHERE c.steps <> s.step + 1 OR c.misplaced > 0 OR c.broken > 0 OR c.last_credit <> s.credit OR c.last_card <> s.current_card
         ORDER BY s.id
         LIMIT $1
        """;

    // Every jackpot that was seeded holds at least its seed: a pop seeds it again in the same transaction. An account opened and
    // never written is a seeding that did not reach its transaction: the next session of the stake seeds it.
    private static readonly string TrenDuoiPoolSql = $$"""
        SELECT j.stake,
               format('Trên Dưới jackpot of stake %s holds %s, under its seed %s', j.stake, a.balance, j.seed),
               count(*) OVER ()
          FROM game.trenduoi_jackpot AS j
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.JackpotReal}} AND a.owner_id = {{TrenDuoiOptions.JackpotOwnerBase}} + j.stake
         WHERE a.balance < j.seed AND a.entry_seq > 0
         ORDER BY j.stake
         LIMIT $1
        """;

    // The game moves a session whose time ran out within seconds, from any host: one this late means no host is sweeping.
    private static readonly string TrenDuoiOverdueSql = $$"""
        SELECT s.id,
               format('Trên Dưới session %s (player %s, holding %s) was due at %s and nobody moved it', s.id, s.player_id, s.credit, s.deadline_at),
               count(*) OVER ()
          FROM game.trenduoi_session AS s
         WHERE s.status = {{(short)TrenDuoiStatus.Open}} AND s.deadline_at < clock_timestamp() - interval '5 minutes'
         ORDER BY s.id
         LIMIT $1
        """;
}
