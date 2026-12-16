using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Aviator (docs/THIET-KE-AVIATOR.md §6.5): its rounds keep the stakes of their open bets in their own escrow (aviator_round_escrow,
// owner = round id) and every ledger transaction of a round references it (AviatorRound, round id). A round posts one settle
// transaction per cash-out and one for its crash, so what a player was paid is checked over their sum.
public sealed class AviatorReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "Aviator";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.AviatorRound], [AccountKind.AviatorRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.AviatorEndedRoundIsEmpty, AviatorEndedRoundSql),
        new SqlCheck(ReconciliationCheck.AviatorLiveRoundEscrowHoldsItsOpenBets, AviatorLiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.AviatorRoundPaidEachPlayerItsBets, AviatorRoundPaidSql),
        new SqlCheck(ReconciliationCheck.AviatorCashOutIsWithinTheFlight, AviatorCashOutWithinFlightSql),
        new SqlCheck(ReconciliationCheck.AviatorGameKeepsItsSchedule, AviatorScheduleSql),
        new SqlCheck(ReconciliationCheck.AviatorPopRoundIsItsPopAndLosesNoBet, AviatorPopRoundSql),
        new SqlCheck(ReconciliationCheck.AviatorPopSharedEveryWallet, AviatorPopWalletsSql),
        new SqlCheck(ReconciliationCheck.AviatorAutoRateReachedIsNeverLost, AviatorAutoRateLostSql),
    ];

    // An Aviator round settled or refunded has emptied its escrow, and has no bet left open.
    private static readonly string AviatorEndedRoundSql = $$"""
        SELECT r.id,
               format('Aviator round %s (#%s, status %s) has ended, but its escrow holds %s and %s bets are open', r.id, r.gn, r.status, coalesce(a.balance, 0), o.open),
               count(*) OVER ()
          FROM game.aviator_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.AviatorRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT count(*) AS open FROM game.aviator_bet AS b WHERE b.round_id = r.id AND b.status = {{(short)AviatorBetStatus.Open}}) AS o
         WHERE r.status IN ({{(short)AviatorRoundStatus.Settled}}, {{(short)AviatorRoundStatus.Voided}}) AND (coalesce(a.balance, 0) <> 0 OR o.open <> 0)
         ORDER BY r.id
         LIMIT $1
        """;

    // A live Aviator round's escrow holds exactly the stakes of its open bets: a cash-out takes its stake out, and only its stake.
    private static readonly string AviatorLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Aviator round %s (#%s, status %s): its escrow holds %s, its open bets staked %s', r.id, r.gn, r.status, coalesce(a.balance, 0), o.total),
               count(*) OVER ()
          FROM game.aviator_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.AviatorRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(b.stake), 0) AS total FROM game.aviator_bet AS b WHERE b.round_id = r.id AND b.status = {{(short)AviatorBetStatus.Open}}) AS o
         WHERE r.status IN ({{(short)AviatorRoundStatus.Open}}, {{(short)AviatorRoundStatus.Closed}}, {{(short)AviatorRoundStatus.Voiding}})
           AND coalesce(a.balance, 0) <> o.total
         ORDER BY r.id
         LIMIT $1
        """;

    // What the ledger moved on each player's main account, against what the player's bets of the round say: debited its stakes, credited
    // what its cash-outs won and its refunds returned; a lost bet nothing.
    private static readonly string AviatorRoundPaidSql = $$"""
        SELECT s.round_id,
               format('Aviator round %s: player %s was debited %s and credited %s, its bets say %s staked and %s returned',
                      s.round_id, s.player_id, coalesce(m.debited, 0), coalesce(m.credited, 0), s.staked, s.returned),
               count(*) OVER ()
          FROM (SELECT b.round_id, b.player_id, sum(b.stake) AS staked,
                       sum(CASE b.status WHEN {{(short)AviatorBetStatus.CashedOut}} THEN b.won WHEN {{(short)AviatorBetStatus.Refunded}} THEN b.stake ELSE 0 END) AS returned
                  FROM game.aviator_bet AS b
                 GROUP BY b.round_id, b.player_id) AS s
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                            coalesce(sum(-e.amount) FILTER (WHERE e.amount < 0), 0) AS debited,
                            coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0) AS credited
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.AviatorRound}} AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS m
                 ON m.round_id = s.round_id AND m.player_id = s.player_id
         WHERE coalesce(m.debited, 0) <> s.staked OR coalesce(m.credited, 0) <> s.returned
         ORDER BY s.round_id
         LIMIT $1
        """;

    // A cash-out of a flown round: never above the crash, and a hand's never at or after it, whatever wrote it; a bet the jackpot
    // paid only in a round that popped it, settled, at its crash (docs/THIET-KE-AVIATOR.md §17, J6), of a version whose open bets win
    // there (game.aviator_version, V670: Sun Phung's; Classic's lose there). A game no version names pays none so.
    private static readonly string AviatorCashOutWithinFlightSql = $$"""
        SELECT b.id,
               format('Aviator bet %s (round %s, crash %s%s): cashed out at %s (%s, %s, crash at %s)',
                      b.id, b.round_id, r.crash_rate, CASE WHEN r.jackpot THEN ', popped the jackpot' ELSE '' END, b.cash_rate,
                      CASE WHEN b.jackpot THEN 'by the jackpot' WHEN b.auto THEN 'automatic' ELSE 'by hand' END, b.cashed_at, r.crash_at),
               count(*) OVER ()
          FROM game.aviator_bet AS b
          JOIN game.aviator_round AS r ON r.id = b.round_id
          LEFT JOIN game.aviator_version AS v ON v.game_id = r.game_id
         WHERE b.status = {{(short)AviatorBetStatus.CashedOut}}
           AND (r.crash_rate IS NULL OR b.cash_rate > r.crash_rate
                OR (b.jackpot AND (NOT r.jackpot OR r.status <> {{(short)AviatorRoundStatus.Settled}} OR b.cash_rate <> r.crash_rate OR b.auto
                                   OR NOT coalesce(v.open_bets_win_on_pop, false)))
                OR (NOT b.auto AND NOT b.jackpot AND (b.cashed_at >= r.crash_at OR b.cash_rate >= r.crash_rate))
                OR (b.auto AND b.cash_rate IS DISTINCT FROM b.auto_rate))
         ORDER BY b.id
         LIMIT $1
        """;

    // A round marked popping is the round of a popped ask of its game, and a popped ask's round, while kept, is marked so; a popping
    // round lost no bet in a version whose open bets win at its crash (Sun Phung's, or a game no version names: game.aviator_version,
    // V670) — Classic's lose there. The subject is the round.
    private static readonly string AviatorPopRoundSql = $$"""
        SELECT r.id,
               format('Aviator round %s (#%s): marked popping %s, %s popped ask, %s lost bets', r.id, r.gn, r.jackpot,
                      CASE WHEN p.popped THEN 'a' ELSE 'no' END, l.lost),
               count(*) OVER ()
          FROM game.aviator_round AS r
         CROSS JOIN LATERAL (SELECT EXISTS (SELECT 1 FROM game.jackpot_pop AS j
                                             WHERE j.game_id = r.game_id AND j.round_id = r.id AND j.status = {{(short)JackpotPopStatus.Popped}}) AS popped) AS p
         CROSS JOIN LATERAL (SELECT count(*) AS lost FROM game.aviator_bet AS b
                              WHERE b.round_id = r.id AND b.status = {{(short)AviatorBetStatus.Lost}}) AS l
          LEFT JOIN game.aviator_version AS v ON v.game_id = r.game_id
         WHERE r.jackpot <> p.popped OR (r.jackpot AND coalesce(v.open_bets_win_on_pop, true) AND l.lost > 0)
         ORDER BY r.id
         LIMIT $1
        """;

    // A popped Aviator jackpot against its round's bets, player by player, both ways: each wallet that bet in the round has a real
    // player's share of exactly what it staked there, both panels; no real player's share is of anyone else. Read only while the
    // round still has its bets (a compacted round's are gone). The subject is the pop.
    private static readonly string AviatorPopWalletsSql = $$"""
        SELECT p.id,
               format('Aviator jackpot pop %s (round %s): player %s staked %s in the round, its real player''s share holds a stake of %s',
                      p.id, p.round_id, d.player_id, coalesce(d.staked, 0), coalesce(d.stake, 0)),
               count(*) OVER ()
          FROM game.jackpot_pop AS p
          JOIN game.aviator_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
         CROSS JOIN LATERAL (
               SELECT coalesce(b.player_id, s.player_id) AS player_id, b.staked, s.stake
                 FROM (SELECT bet.player_id, sum(bet.stake) AS staked
                         FROM game.aviator_bet AS bet
                        WHERE bet.round_id = p.round_id
                        GROUP BY bet.player_id) AS b
                 FULL JOIN (SELECT x.player_id, x.stake
                              FROM game.jackpot_share AS x
                             WHERE x.pop_id = p.id AND x.wallet) AS s ON s.player_id = b.player_id) AS d
         WHERE p.status = {{(short)JackpotPopStatus.Popped}}
           AND coalesce(d.staked, 0) <> coalesce(d.stake, 0)
           AND EXISTS (SELECT 1 FROM game.aviator_bet AS kept WHERE kept.round_id = p.round_id)
         ORDER BY p.id
         LIMIT $1
        """;

    // A bet lost by its round's settlement with an automatic rate the bird reached — on the crash point itself too (RoundRules.Crash,
    // Payout.AutoWins) —, in any round of any version: the settlement owed it that rate (V672 guards it; the lead's review of 2026-12-16).
    // The subject is the bet.
    private static readonly string AviatorAutoRateLostSql = $$"""
        SELECT b.id,
               format('Aviator bet %s (round %s, crash %s): lost, with an automatic rate of %s the bird reached', b.id, r.id, r.crash_rate, b.auto_rate),
               count(*) OVER ()
          FROM game.aviator_bet AS b
          JOIN game.aviator_round AS r ON r.id = b.round_id
         WHERE b.status = {{(short)AviatorBetStatus.Lost}} AND b.auto_rate <= r.crash_rate
         ORDER BY b.id
         LIMIT $1
        """;

    // An Aviator round still live past the end of a full flight and the grace: nobody settles or refunds it, the game stands still.
    private static readonly string AviatorScheduleSql = $$"""
        SELECT r.id,
               format('Aviator round %s (#%s) is still live (status %s) %s after a full flight would have ended: the game stands still',
                      r.id, r.gn, r.status, date_trunc('second', now() - r.ends_at)),
               count(*) OVER ()
          FROM game.aviator_round AS r
         WHERE r.status IN ({{(short)AviatorRoundStatus.Open}}, {{(short)AviatorRoundStatus.Closed}}, {{(short)AviatorRoundStatus.Voiding}})
           AND now() > r.ends_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}
