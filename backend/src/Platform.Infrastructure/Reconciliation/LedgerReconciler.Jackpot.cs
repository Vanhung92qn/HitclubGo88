using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Reconciliation;

// The shared jackpot, version 2 (docs/THIET-KE-HU.md §6, §9): its pool is a number beside the game, never money; the one money
// of a pop is its real players' shares, game.jackpot_share rows marked wallet, which the house's capital pays into their main
// accounts in one transfer referenced to the pop (JackpotPop, pop id) before the round's settlement. Four checks: that
// transfer is exactly those shares; the shares, every game's, are the pop's amount split by stake; no shared pop stays
// unpaid; and (by game, while its bets are kept) everyone with a wallet
// on the popped gate has its share — that one in the game's own set (Rồng Hổ's in LedgerReconciler.RongHo.cs, Tài Xỉu's in
// LedgerReconciler.TaiXiu.cs, Bầu Cua's in LedgerReconciler.BauCua.cs, Bát Môn's in LedgerReconciler.BatMon.cs).
public sealed class JackpotReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "Jackpot";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.JackpotPop], []);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.JackpotPopPaidItsRealPlayers, JackpotPopPaidSql),
        new SqlCheck(ReconciliationCheck.JackpotPopSharedAsItsAmountSays, JackpotPopSharedSql),
        new SqlCheck(ReconciliationCheck.JackpotRealPlayersPaidInTime, JackpotPaidInTimeSql),
    ];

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

    // Every popped pop against its shares, the virtual table's names and the real players' alike: they add up to its amount, and each
    // is its stake's part of it — amount × stake ÷ the shares' stakes, floored — or one coin more, as JackpotShares.Split shares every
    // pop of every game (JackpotStore.PopAsync, the one writer of game.jackpot_share, refuses shares that do not add up). A share
    // inflated breaks the sum; a jackpot moved from the names, never paid, to a real player keeps the sum and breaks the parts. In
    // numeric, divided by div(): an amount up to 2^53 - 1 times a stake overflows bigint, and a numeric quotient rounded to its digits
    // could cross a whole coin. A pop with no share adds up to 0 and is named too.
    private static readonly string JackpotPopSharedSql = $$"""
        SELECT p.id,
               format('jackpot pop %s of game %s (round #%s) shares %s of its jackpot of %s among %s shares, %s of them not their stake''s part of it',
                      p.id, p.game_id, p.gn, v.won, p.amount, v.shares, v.off),
               count(*) OVER ()
          FROM game.jackpot_pop AS p
         CROSS JOIN LATERAL (
               SELECT count(*) AS shares, coalesce(sum(x.won), 0) AS won,
                      count(*) FILTER (WHERE x.won NOT BETWEEN div(p.amount::numeric * x.stake, t.staked)
                                                           AND div(p.amount::numeric * x.stake, t.staked) + 1) AS off
                 FROM game.jackpot_share AS x
                CROSS JOIN (SELECT sum(y.stake) AS staked FROM game.jackpot_share AS y WHERE y.pop_id = p.id) AS t
                WHERE x.pop_id = p.id) AS v
         WHERE p.status = {{(short)JackpotPopStatus.Popped}}
           AND (v.won <> p.amount OR v.off > 0)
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
}
