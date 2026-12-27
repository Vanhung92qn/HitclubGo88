using System.Globalization;
using System.Text;
using Games.DaoVang;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Reconciliation;

// Đào Vàng (docs/cong/go88/HOP-DONG-DAO-VANG.md §8): a session keeps its stake in its own escrow (dao_vang_session_escrow, owner
// = session id) and both of its ledger transactions reference it (DaoVangSession, session id) — no other game's check sees them.
// Each check reads game.daovang_session against the ledger's own entries in the same snapshot as the others: a session's row and
// its entries commit together. Each names the session that breaks it.
public sealed class DaoVangReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "DaoVang";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.DaoVangSession], [AccountKind.DaoVangSessionEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.DaoVangOpenEscrowHoldsTheStake, OpenEscrowSql),
        new SqlCheck(ReconciliationCheck.DaoVangEndedEscrowIsEmpty, EndedEscrowSql),
        new SqlCheck(ReconciliationCheck.DaoVangMainMovedAsTheSessionSays, MainSql),
        new SqlCheck(ReconciliationCheck.DaoVangHeldIsTheTablesFactor, HeldSql),
        new SqlCheck(ReconciliationCheck.DaoVangNoSessionIsLeftBehind, OverdueSql),
    ];

    // While a session stands open its escrow holds exactly its stake: that is the whole money model of the game.
    private static readonly string OpenEscrowSql = $$"""
        SELECT s.id,
               format('Đào Vàng session %s (player %s, %s rocks broken): it staked %s, its escrow holds %s', s.id, s.player_id, cardinality(s.opened), s.stake, coalesce(a.balance, 0)),
               count(*) OVER ()
          FROM game.daovang_session AS s
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.DaoVangSessionEscrow}} AND a.owner_id = s.id
         WHERE s.status = {{(short)SessionStatus.Open}} AND coalesce(a.balance, 0) <> s.stake
         ORDER BY s.id
         LIMIT $1
        """;

    // A session taken or blown has emptied its escrow. An account that was never written (a turn that opened and ended in one
    // transaction: the stake in and out nets away) holds nothing, which is what this asks.
    private static readonly string EndedEscrowSql = $$"""
        SELECT s.id,
               format('Đào Vàng session %s (player %s, status %s) has ended, but its escrow holds %s', s.id, s.player_id, s.status, a.balance),
               count(*) OVER ()
          FROM game.daovang_session AS s
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.DaoVangSessionEscrow}} AND a.owner_id = s.id
         WHERE s.status <> {{(short)SessionStatus.Open}} AND a.balance <> 0
         ORDER BY s.id
         LIMIT $1
        """;

    // What a session moved on its player's main account: the stake out, and what a session taken paid back in.
    private static readonly string MainSql = $$"""
        SELECT s.id,
               format('Đào Vàng session %s (player %s, status %s): its player''s main account moved %s, the session says %s', s.id, s.player_id, s.status, coalesce(m.amount, 0), v.says),
               count(*) OVER ()
          FROM game.daovang_session AS s
         CROSS JOIN LATERAL (SELECT -s.stake + CASE WHEN s.status = {{(short)SessionStatus.Taken}} THEN s.held ELSE 0 END AS says) AS v
          LEFT JOIN LATERAL (SELECT sum(e.amount) AS amount
                               FROM ledger.transaction AS t
                               JOIN ledger.entry AS e ON e.transaction_id = t.id
                               JOIN ledger.account AS a ON a.id = e.account_id
                              WHERE t.reference_kind = {{LedgerReferenceKind.DaoVangSession}} AND t.reference_id = s.id
                                AND a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = s.player_id) AS m ON true
         WHERE coalesce(m.amount, 0) <> v.says
         ORDER BY s.id
         LIMIT $1
        """;

    // 🔴 What a session holds is its stake at the factor of the gold it broke, out of the one table the subscribe frame also
    // sends the player (the lead, 2026-12-27). The table is written into the query from Paytable itself, so it cannot drift
    // from the one the money came out of; a blown session holds nothing.
    private static readonly string HeldSql = $$"""
        WITH paytable (mines, gold, factor) AS (VALUES {{Table()}})
        SELECT s.id,
               format('Đào Vàng session %s (%s bombs, %s gold, stake %s): it holds %s, the table says %s', s.id, s.mines, s.gold, s.stake, s.held, coalesce(f.factor * s.stake / 100, 0)),
               count(*) OVER ()
          FROM game.daovang_session AS s
          LEFT JOIN paytable AS f ON f.mines = s.mines AND f.gold = s.gold
         WHERE s.held <> CASE WHEN s.status = {{(short)SessionStatus.Blown}} OR s.gold = 0 THEN 0 ELSE coalesce(f.factor * s.stake / 100, -1) END
         ORDER BY s.id
         LIMIT $1
        """;

    // The game takes a session whose clock has run out within seconds, from any host: one this late means no host is sweeping.
    private static readonly string OverdueSql = $$"""
        SELECT s.id,
               format('Đào Vàng session %s (player %s, holding %s) was due at %s and nobody took it', s.id, s.player_id, s.held, s.deadline_at),
               count(*) OVER ()
          FROM game.daovang_session AS s
         WHERE s.status = {{(short)SessionStatus.Open}} AND s.deadline_at < clock_timestamp() - interval '5 minutes'
         ORDER BY s.id
         LIMIT $1
        """;

    /// <summary>Every factor of <see cref="Paytable"/> as a <c>VALUES</c> list: the table the money came out of, read back.</summary>
    private static string Table()
    {
        var values = new StringBuilder();
        for (var mines = Board.LeastMines; mines <= Board.MostMines; mines++)
        {
            var row = Paytable.RowOf(mines);
            for (var gold = 1; gold <= row.Count; gold++)
            {
                if (values.Length > 0)
                {
                    values.Append(", ");
                }

                values.Append(CultureInfo.InvariantCulture, $"({mines}::smallint, {gold}::smallint, {row[gold - 1]}::bigint)");
            }
        }

        return values.ToString();
    }
}
