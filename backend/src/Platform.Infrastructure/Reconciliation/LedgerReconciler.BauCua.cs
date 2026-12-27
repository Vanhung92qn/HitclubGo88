using Games.BauCua.Mini;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Bầu Cua (docs/THIET-KE-BAU-CUA.md §4.9): its rounds keep their money in their own escrow (bau_cua_round_escrow, owner =
// round id) and every ledger transaction of a round references it (BauCuaRound, round id) — none of Tài Xỉu's checks sees
// them. Each check reads game.baucua_* against the ledger's own entries in the same snapshot: a bet batch, a settlement or
// a void commits its rows and its entries together. Each names the round that breaks it. The same shape as Sicbo's checks
// (LedgerReconciler.Sicbo.cs), with Bầu Cua's tables and kinds. A settled round is held twice: the ledger to the returns its
// settlement stored; and those returns to its dice and its bonus cells (the Bonus version's, V710), worked out again here. A
// popped jackpot's real players are held to the bets on its gate (the pool and its payment: LedgerReconciler.Jackpot.cs), and 2012's
// four cells to its pop — what the players were shown, an operational check.
public sealed class BauCuaReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "BauCua";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.BauCuaRound], [AccountKind.BauCuaRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.BauCuaEndedRoundEscrowIsEmpty, BauCuaEndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.BauCuaLiveRoundEscrowHoldsItsBets, BauCuaLiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.BauCuaPositionsEqualTheirBets, BauCuaPositionsSql),
        new SqlCheck(ReconciliationCheck.BauCuaRoundPaidEachPlayerItsReturn, BauCuaRoundPaidSql),
        new SqlCheck(ReconciliationCheck.BauCuaRoundReturnsFollowItsDiceAndCells, BauCuaRoundReturnsSql),
        new SqlCheck(ReconciliationCheck.BauCuaPopSharedEveryWalletOnItsGate, BauCuaPopWalletsSql),
        new SqlCheck(ReconciliationCheck.BauCuaFourCellsAlikeExactlyWhenPopped, BauCuaFourCellsSql),
        new SqlCheck(ReconciliationCheck.BauCuaGameKeepsItsSchedule, BauCuaScheduleSql),
    ];

    // A Bầu Cua round settled or refunded has emptied its escrow.
    private static readonly string BauCuaEndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Bau Cua round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.gn, r.status, a.balance),
               count(*) OVER ()
          FROM game.baucua_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.BauCuaRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)BauCuaRoundStatus.Settled}}, {{(short)BauCuaRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live Bầu Cua round's escrow holds exactly its bets, and its positions hold them too: the three records of its stakes.
    private static readonly string BauCuaLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Bau Cua round %s (#%s, status %s): its escrow holds %s, its bets sum to %s, its positions to %s',
                      r.id, r.gn, r.status, coalesce(a.balance, 0), b.total, p.total),
               count(*) OVER ()
          FROM game.baucua_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.BauCuaRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.baucua_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.baucua_round_player AS pos WHERE pos.round_id = r.id) AS p
         WHERE r.status IN ({{(short)BauCuaRoundStatus.Open}}, {{(short)BauCuaRoundStatus.Closed}}, {{(short)BauCuaRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position is the sum of its player's bets in the round, both ways: a position without bets, bets without one.
    private const string BauCuaPositionsSql = """
        SELECT coalesce(p.round_id, b.round_id),
               format('Bau Cua round %s: %s players hold a position that is not the sum of their bets, the first is player %s',
                      coalesce(p.round_id, b.round_id), count(*), min(coalesce(p.player_id, b.player_id))),
               count(*) OVER ()
          FROM game.baucua_round_player AS p
          FULL JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                       FROM game.baucua_bet AS bet
                      GROUP BY bet.round_id, bet.player_id) AS b
                 ON b.round_id = p.round_id AND b.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(b.amount, 0)
         GROUP BY coalesce(p.round_id, b.round_id)
         ORDER BY 1
         LIMIT $1
        """;

    // What a Bầu Cua round's settlement or void credited to each player's MAIN account, against its position: a settled round
    // credits each player its stored return (and every player of it has one), a refunded round its stake; a live round has
    // no result stored. A loser is credited nothing, and has no entry: a zero credit is not posted.
    private static readonly string BauCuaRoundPaidSql = $$"""
        SELECT r.id,
               format('Bau Cua round %s (#%s, status %s): %s players were not paid what their position says, the first is player %s',
                      r.id, r.gn, r.status, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.baucua_round AS r
          JOIN game.baucua_round_player AS p ON p.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id, sum(e.amount) AS amount
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.BauCuaRound}}
                        AND t.kind IN ({{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})
                        AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS paid
                 ON paid.round_id = r.id AND paid.player_id = p.player_id
         WHERE (r.status = {{(short)BauCuaRoundStatus.Settled}} AND (p.returned IS NULL OR coalesce(paid.amount, 0) <> p.returned))
            OR (r.status = {{(short)BauCuaRoundStatus.Voided}} AND coalesce(paid.amount, 0) <> p.stake)
            OR (r.status NOT IN ({{(short)BauCuaRoundStatus.Settled}}, {{(short)BauCuaRoundStatus.Voided}})
                AND (p.returned IS NOT NULL OR coalesce(paid.amount, 0) <> 0))
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // A settled round of any version: what each player was stored against what its bets get on the round's dice — as stored, whoever
    // laid them: drawn, set by an admin, chosen by auto-lose, a jackpot's pattern — and its bonus cells if it has any (the Bonus
    // version's, docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §8.1), bet by bet. The odds are written out HERE, not read from Games.BauCua
    // Paytable: a fault there (a multiple wrong, a cell paid on a count it does not name) is stored and posted alike, so
    // BauCuaRoundPaidSql passes it — this check must not share it. A bet on a gate whose cell names exactly the number of dice that
    // show it returns 1 + the cell's profit; any other bet the classic 0 / 2 / 3 / 4 for 0 to 3 dice (a round without cells unnests
    // none). A pot is never part of a return: the settlement stores RoundRules.Settle's alone, and a jackpot pays by transactions of
    // its own (or, Mô hình A, not through the ledger at all). A refunded round is BauCuaRoundPaidSql's: its stakes, not its dice.
    // In numeric: an amount up to 2^53 - 1 times a return up to 1,000,001 overflows bigint, and a check must name a corrupt row, not
    // fail on it. A die NULL leaves a multiple unknown, which is named too, never counted as 0.
    private static readonly string BauCuaRoundReturnsSql = $$"""
        SELECT r.id,
               format('Bau Cua round %s (#%s): %s players were stored a return its dice and cells do not give, the first is player %s (stored %s, due %s)',
                      r.id, r.gn, count(*), min(p.player_id),
                      (array_agg(p.returned ORDER BY p.player_id))[1], (array_agg(due.amount ORDER BY p.player_id))[1]),
               count(*) OVER ()
          FROM game.baucua_round AS r
          JOIN game.baucua_round_player AS p ON p.round_id = r.id
         CROSS JOIN LATERAL (
               SELECT coalesce(sum(b.amount::numeric * m.multiple), 0) AS amount, count(*) FILTER (WHERE m.multiple IS NULL) AS unknown
                 FROM game.baucua_bet AS b
                CROSS JOIN LATERAL (SELECT (r.die1 = b.gate)::int + (r.die2 = b.gate)::int + (r.die3 = b.gate)::int AS shown) AS k
                 LEFT JOIN LATERAL (SELECT c.dice, c.payout
                                      FROM unnest(r.bonus_gates, r.bonus_dice, r.bonus_payouts) AS c(gate, dice, payout)
                                     WHERE c.gate = b.gate) AS cell ON true
                CROSS JOIN LATERAL (SELECT CASE WHEN cell.dice = k.shown THEN cell.payout + 1
                                                ELSE CASE k.shown WHEN 0 THEN 0 WHEN 1 THEN 2 WHEN 2 THEN 3 WHEN 3 THEN 4 END
                                           END AS multiple) AS m
                WHERE b.round_id = r.id AND b.player_id = p.player_id) AS due
         WHERE r.status = {{(short)BauCuaRoundStatus.Settled}}
           AND (due.unknown > 0 OR p.returned IS DISTINCT FROM due.amount)
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // A popped Bầu Cua jackpot against the bets its version shares by, player by player, both ways: everyone that bet has a real
    // player's share of exactly its stake, and no real player's share is of anyone else. 2012's (version 2) shares with every bet
    // on the popped gate (BauCuaRoundStore.CloseFourReelsJackpotAsync); Mini's (4012, version 2 too) with every bet of the ROUND,
    // whatever animal it was on, its pop standing on gate 0 for everyone (BauCuaRoundStore.CloseMiniJackpotAsync, V910) — so for it
    // alone the bets are not filtered by the gate; 16's and 12's (version 1) pop only a round without a position, so neither side
    // has a row; 3012 has no jackpot. The pop is joined to its round by the
    // round's id AND game (a jackpot_pop's round_id is of its game's own table). Read while the round is kept: a compaction deletes
    // the round with its bets (V590), and the pop's shares stay; a kept round whose bets are gone is reported, not passed over. One
    // row a player, in the pop's then the player's order: a report read twice lists them alike.
    private static readonly string BauCuaPopWalletsSql = $$"""
        SELECT p.id,
               format('Bau Cua jackpot pop %s (game %s, round %s, gate %s): player %s bet %s %s, its real player''s share holds a stake of %s',
                      p.id, p.game_id, p.round_id, p.gate, d.player_id, coalesce(d.staked, 0),
                      CASE WHEN p.game_id = {{BauCuaMiniGame.GameId}} THEN 'in the round' ELSE 'on the gate' END, coalesce(d.stake, 0)),
               count(*) OVER ()
          FROM game.jackpot_pop AS p
          JOIN game.baucua_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
         CROSS JOIN LATERAL (
               SELECT coalesce(b.player_id, s.player_id) AS player_id, b.staked, s.stake
                 FROM (SELECT bet.player_id, sum(bet.amount) AS staked
                         FROM game.baucua_bet AS bet
                        WHERE bet.round_id = p.round_id
                          AND (bet.gate = p.gate OR p.game_id = {{BauCuaMiniGame.GameId}})
                        GROUP BY bet.player_id) AS b
                 FULL JOIN (SELECT x.player_id, x.stake
                              FROM game.jackpot_share AS x
                             WHERE x.pop_id = p.id AND x.wallet) AS s ON s.player_id = b.player_id) AS d
         WHERE p.status = {{(short)JackpotPopStatus.Popped}}
           AND coalesce(d.staked, 0) <> coalesce(d.stake, 0)
         ORDER BY p.id, d.player_id
         LIMIT $1
        """;

    // A round with four cells (2012's; reel4 is NULL for every other version's) against its pop: the four alike on one animal exactly
    // when its jackpot popped, and on the popped gate. The open draws them never four alike (ck_baucua_round_four_reels, V640) and only
    // a pop lays four alike, at the close — in that close's transaction, so every status is read: an open round has no pop popped and
    // no four alike, a refunded one was frozen before any close. A round has at most one pop asked or popped (ux_jackpot_pop_round,
    // V031): the gate it popped on against the gate its cells show alike, NULL on both sides when neither.
    private static readonly string BauCuaFourCellsSql = $$"""
        SELECT r.id,
               format('Bau Cua round %s (#%s, game %s, status %s): its four cells show %s %s %s %s, its jackpot %s',
                      r.id, r.gn, r.game_id, r.status, r.reel1, r.reel2, r.reel3, r.reel4,
                      CASE WHEN p.id IS NULL THEN 'did not pop' ELSE format('popped on gate %s (pop %s)', p.gate, p.id) END),
               count(*) OVER ()
          FROM game.baucua_round AS r
          LEFT JOIN game.jackpot_pop AS p
                 ON p.game_id = r.game_id AND p.round_id = r.id AND p.status = {{(short)JackpotPopStatus.Popped}}
         CROSS JOIN LATERAL (SELECT CASE WHEN r.reel2 = r.reel1 AND r.reel3 = r.reel1 AND r.reel4 = r.reel1 THEN r.reel1 END AS gate) AS alike
         WHERE r.reel4 IS NOT NULL
           AND p.gate IS DISTINCT FROM alike.gate
         ORDER BY r.id
         LIMIT $1
        """;

    // A Bầu Cua round still live past its settlement time and the grace: nobody settles or refunds it, its stakes sit in its
    // escrow and the game stands still (one round live at a time). now(): the snapshot's own time.
    private static readonly string BauCuaScheduleSql = $$"""
        SELECT r.id,
               format('Bau Cua round %s (#%s) is still live (status %s) %s after it was due to settle: the game stands still',
                      r.id, r.gn, r.status, date_trunc('second', now() - r.settles_at)),
               count(*) OVER ()
          FROM game.baucua_round AS r
         WHERE r.status IN ({{(short)BauCuaRoundStatus.Open}}, {{(short)BauCuaRoundStatus.Closed}}, {{(short)BauCuaRoundStatus.Voiding}})
           AND now() > r.settles_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}
