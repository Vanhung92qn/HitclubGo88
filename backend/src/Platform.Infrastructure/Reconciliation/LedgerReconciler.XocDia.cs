using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Xóc Đĩa (docs/THIET-KE-XOC-DIA.md §4.9): its rounds keep their money in their own escrow (xoc_dia_round_escrow, owner =
// round id) and every ledger transaction of a round references it (XocDiaRound, round id) — none of Tài Xỉu's or Sicbo's
// checks sees them. Each check reads game.xocdia_* against the ledger's own entries in the same snapshot as the others: a
// bet batch, a settlement or a void commits its rows and its entries together. A bet row is one INCREMENT (the client sends
// increments, not totals), so a position is the SUM of its player's bets. Each check names the round that breaks it, with
// its game and its room: the family's versions share these tables (V027), and a room is an index within its game — room 0
// of game 9 is not room 0 of game 14 — whose rooms run at once, each numbering its own rounds. Every check goes by the round:
// a round's escrow, bets, positions and payouts are its own, whatever game it is of.
public sealed class XocDiaReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "XocDia";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.XocDiaRound], [AccountKind.XocDiaRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.XocDiaEndedRoundEscrowIsEmpty, XocDiaEndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.XocDiaLiveRoundEscrowHoldsItsBets, XocDiaLiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.XocDiaPositionsEqualTheirBets, XocDiaPositionsSql),
        new SqlCheck(ReconciliationCheck.XocDiaRoundPaidEachPlayerItsReturn, XocDiaRoundPaidSql),
        new SqlCheck(ReconciliationCheck.XocDiaPopSharedEveryWalletOnItsGate, XocDiaPopWalletsSql),
        new SqlCheck(ReconciliationCheck.XocDiaSlotShowsItsPop, XocDiaSlotSql),
        new SqlCheck(ReconciliationCheck.XocDiaGameKeepsItsSchedule, XocDiaScheduleSql),
    ];

    // A Xóc Đĩa round settled or refunded has emptied its escrow.
    private static readonly string XocDiaEndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Xóc Đĩa round %s (game %s, room %s, #%s, status %s) has ended, but its escrow holds %s', r.id, r.game_id, r.room, r.gn, r.status, a.balance),
               count(*) OVER ()
          FROM game.xocdia_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.XocDiaRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)XocDiaRoundStatus.Settled}}, {{(short)XocDiaRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live Xóc Đĩa round's escrow holds exactly its bets, and its positions hold them too: the three records of its stakes.
    private static readonly string XocDiaLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Xóc Đĩa round %s (game %s, room %s, #%s, status %s): its escrow holds %s, its bets sum to %s, its positions to %s',
                      r.id, r.game_id, r.room, r.gn, r.status, coalesce(a.balance, 0), b.total, p.total),
               count(*) OVER ()
          FROM game.xocdia_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.XocDiaRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.xocdia_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.xocdia_round_player AS pos WHERE pos.round_id = r.id) AS p
         WHERE r.status IN ({{(short)XocDiaRoundStatus.Open}}, {{(short)XocDiaRoundStatus.Closed}}, {{(short)XocDiaRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position is the sum of its player's bets in the round, both ways: a position without bets, bets without one.
    private const string XocDiaPositionsSql = """
        SELECT coalesce(p.round_id, b.round_id),
               format('Xóc Đĩa round %s: %s players hold a position that is not the sum of their bets, the first is player %s',
                      coalesce(p.round_id, b.round_id), count(*), min(coalesce(p.player_id, b.player_id))),
               count(*) OVER ()
          FROM game.xocdia_round_player AS p
          FULL JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                       FROM game.xocdia_bet AS bet
                      GROUP BY bet.round_id, bet.player_id) AS b
                 ON b.round_id = p.round_id AND b.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(b.amount, 0)
         GROUP BY coalesce(p.round_id, b.round_id)
         ORDER BY 1
         LIMIT $1
        """;

    // What a Xóc Đĩa round's settlement or void credited to each player's MAIN account, against its position: a settled
    // round credits each player its stored return (and every player of it has one), a refunded round its stake; a live round
    // has no result stored. A loser is credited nothing, and has no entry: a zero credit is not posted.
    private static readonly string XocDiaRoundPaidSql = $$"""
        SELECT r.id,
               format('Xóc Đĩa round %s (game %s, room %s, #%s, status %s): %s players were not paid what their position says, the first is player %s',
                      r.id, r.game_id, r.room, r.gn, r.status, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.xocdia_round AS r
          JOIN game.xocdia_round_player AS p ON p.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id, sum(e.amount) AS amount
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.XocDiaRound}}
                        AND t.kind IN ({{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})
                        AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS paid
                 ON paid.round_id = r.id AND paid.player_id = p.player_id
         WHERE (r.status = {{(short)XocDiaRoundStatus.Settled}} AND (p.returned IS NULL OR coalesce(paid.amount, 0) <> p.returned))
            OR (r.status = {{(short)XocDiaRoundStatus.Voided}} AND coalesce(paid.amount, 0) <> p.stake)
            OR (r.status NOT IN ({{(short)XocDiaRoundStatus.Settled}}, {{(short)XocDiaRoundStatus.Voided}})
                AND (p.returned IS NOT NULL OR coalesce(paid.amount, 0) <> 0))
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // A popped Xóc Đĩa jackpot against its round's bets on the popped gate, player by player, both ways: everyone that bet the gate
    // has a real player's share of exactly its stake there, and no real player's share is of anyone else. Every version by one rule:
    // 2009's Phoenix room shares with every bet on the gate (XocDiaRoundStore.CloseWithJackpotAsync); 14's pops only a round no
    // wallet bet in, so neither side has a row. The pop is joined to its round by the round's id AND game (a jackpot_pop's round_id
    // is of its game's own table), which keeps every other game's pops out. Read while the round is kept: a compaction deletes the
    // round with its bets (V024), and the pop's shares stay; a kept round whose bets are gone is reported, not passed over. One row
    // a player, in the pop's then the player's order: a report read twice lists them alike.
    private static readonly string XocDiaPopWalletsSql = $$"""
        SELECT p.id,
               format('Xóc Đĩa jackpot pop %s (game %s, round %s, #%s, gate %s): player %s bet %s on the gate, its real player''s share holds a stake of %s',
                      p.id, p.game_id, p.round_id, r.gn, p.gate, d.player_id, coalesce(d.staked, 0), coalesce(d.stake, 0)),
               count(*) OVER ()
          FROM game.jackpot_pop AS p
          JOIN game.xocdia_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
         CROSS JOIN LATERAL (
               SELECT coalesce(b.player_id, s.player_id) AS player_id, b.staked, s.stake
                 FROM (SELECT bet.player_id, sum(bet.amount) AS staked
                         FROM game.xocdia_bet AS bet
                        WHERE bet.round_id = p.round_id AND bet.gate = p.gate
                        GROUP BY bet.player_id) AS b
                 FULL JOIN (SELECT x.player_id, x.stake
                              FROM game.jackpot_share AS x
                             WHERE x.pop_id = p.id AND x.wallet) AS s ON s.player_id = b.player_id) AS d
         WHERE p.status = {{(short)JackpotPopStatus.Popped}}
           AND coalesce(d.staked, 0) <> coalesce(d.stake, 0)
         ORDER BY p.id, d.player_id
         LIMIT $1
        """;

    // A round with four slot cells (2009's Phoenix room, laid at its close; every other round has none) against its pop: three or four
    // cells alike the bowl's figure (its white coins) exactly when its jackpot popped, and then on the figure's gate — 4 Đỏ, 3 Đỏ, Sấp
    // Đôi, 3 Trắng, 4 Trắng for 0..4 white — with the cells as its results. The close lays the cells and decides the pop in one
    // transaction, so every status is read: a refunded round was frozen before any close and has none. A round has at most one pop
    // asked or popped (ux_jackpot_pop_round, V031).
    private static readonly string XocDiaSlotSql = $$"""
        SELECT r.id,
               format('Xóc Đĩa round %s (game %s, room %s, #%s, status %s): %s white, its cells show %s %s %s %s, its jackpot %s',
                      r.id, r.game_id, r.room, r.gn, r.status, f.figure, r.slot1, r.slot2, r.slot3, r.slot4,
                      CASE WHEN p.id IS NULL THEN 'did not pop' ELSE format('popped on gate %s with results %s (pop %s)', p.gate, p.results, p.id) END),
               count(*) OVER ()
          FROM game.xocdia_round AS r
          LEFT JOIN game.jackpot_pop AS p
                 ON p.game_id = r.game_id AND p.round_id = r.id AND p.status = {{(short)JackpotPopStatus.Popped}}
         CROSS JOIN LATERAL (SELECT r.coin1 + r.coin2 + r.coin3 + r.coin4 AS figure) AS f
         CROSS JOIN LATERAL (SELECT (r.slot1 = f.figure)::integer + (r.slot2 = f.figure)::integer
                                    + (r.slot3 = f.figure)::integer + (r.slot4 = f.figure)::integer AS alike) AS a
         WHERE r.slot1 IS NOT NULL
           AND ((a.alike >= 3) <> (p.id IS NOT NULL)
                OR p.gate IS DISTINCT FROM CASE WHEN a.alike >= 3 THEN ('{0,1,6,3,4}'::smallint[])[f.figure + 1] END
                OR (p.id IS NOT NULL AND p.results IS DISTINCT FROM ARRAY[r.slot1, r.slot2, r.slot3, r.slot4]))
         ORDER BY r.id
         LIMIT $1
        """;

    // A Xóc Đĩa round still live past its settlement time and the grace: nobody settles or refunds it, its stakes sit in its
    // escrow and its room stands still (one round live per room). now(): the snapshot's own time.
    private static readonly string XocDiaScheduleSql = $$"""
        SELECT r.id,
               format('Xóc Đĩa round %s (game %s, room %s, #%s) is still live (status %s) %s after it was due to settle: its room stands still',
                      r.id, r.game_id, r.room, r.gn, r.status, date_trunc('second', now() - r.settles_at)),
               count(*) OVER ()
          FROM game.xocdia_round AS r
         WHERE r.status IN ({{(short)XocDiaRoundStatus.Open}}, {{(short)XocDiaRoundStatus.Closed}}, {{(short)XocDiaRoundStatus.Voiding}})
           AND now() > r.settles_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}
