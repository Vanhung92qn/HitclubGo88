using System.Data;
using Games.TaiXiu;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// Re-checks the ledger invariants from the stored rows, as the runtime role, and reports every violation — logged
/// at error level with its evidence. The database constraints should make every violation impossible; this job is the
/// independent witness that they did (and the alarm when someone bypassed them, for example by hand as the owner).
/// </summary>
/// <remarks>
/// All ledger checks and counts run in ONE read-only REPEATABLE READ transaction: they see the same snapshot, so a
/// posting that commits while the job runs is either fully visible or not at all. Each check scans its tables in full;
/// that is fine at the current scale and will need checkpoints once the entry table is large.
/// </remarks>
/// <param name="liveRules">The live games' rules the live rounds are settled again by; null: the lanes' catalog.</param>
/// <param name="statementTimeout">
/// The statement_timeout of its runs' transaction (<see cref="StatementLimit"/>); null: <see cref="StatementTimeout"/>, every run's. The
/// operator's catch-up alone gives another (<see cref="CatchUpLimit"/>). Whole milliseconds, at least one second.
/// </param>
public sealed partial class LedgerReconciler(
    NpgsqlDataSource dataSource,
    OutboxMonitor outboxMonitor,
    IOptions<ReconciliationOptions> options,
    ILogger<LedgerReconciler> logger,
    TimeProvider? timeProvider = null,
    Platform.Infrastructure.Games.Live.Money.ILiveRulesCatalog? liveRules = null,
    TimeSpan? statementTimeout = null)
{
    /// <summary>Violations listed per check; beyond it one more line counts the rest.</summary>
    public const int MaxListedPerCheck = 100;

    /// <summary>How far behind its schedule a game may be before it is reported as standing still, in milliseconds.</summary>
    private const int ScheduleGraceMilliseconds = 60_000;

    /// <summary>
    /// How long a game may stay CLOSED BY ITS SWITCH before every run says so (review P5.6 round 4, M4-3): an hour. A
    /// closed game is not a game standing still — the idle check is silent for it, as it must be — and that silence is
    /// what a pause somebody forgot looked like: "clean", for days. Past this, each run writes one Warning a game: who
    /// closed it, when, why, and the command that opens it. A notice, not a violation: nothing is broken. Only for a
    /// game that HAS had a round: a new game gets its switch closed from the migration that brings it, and waits —
    /// days, perhaps — for an operator to open it the first time; that is no pause, and nobody forgot it.
    /// </summary>
    public static readonly TimeSpan ClosedSwitchNotice = TimeSpan.FromHours(1);

    private const string CountSql = """
        SELECT (SELECT count(*) FROM ledger.account),
               (SELECT count(*) FROM ledger.transaction),
               (SELECT count(*) FROM ledger.entry),
               EXISTS (SELECT 1 FROM ledger.account AS a WHERE a.kind = $1 AND a.owner_id IS NULL),
               current_setting('statement_timeout'),
               current_setting('work_mem'),
               current_setting('jit')
        """;

    // Every check returns (subject, detail, total number of violations), at most $1 rows.
    private const string BalancesSumToZeroSql = """
        SELECT a.asset::bigint,
               format('balances of asset %s sum to %s instead of 0', a.asset, sum(a.balance)),
               count(*) OVER ()
          FROM ledger.account AS a
         GROUP BY a.asset
        HAVING sum(a.balance) <> 0
         ORDER BY a.asset
         LIMIT $1
        """;

    // An account's entries that a compaction removed are no longer there; what they came to is in
    // ledger.compaction_account (docs/THIET-KE-P7B.md §5): balance = compacted (credited − debited) + remaining entries.
    private const string BalanceEqualsEntriesSql = """
        SELECT a.id,
               format('account %s (kind %s): balance %s, but its entries sum to %s and its compacted entries to %s',
                      a.id, a.kind, a.balance, coalesce(e.total, 0), coalesce(c.total, 0)),
               count(*) OVER ()
          FROM ledger.account AS a
          LEFT JOIN (SELECT en.account_id, sum(en.amount) AS total
                       FROM ledger.entry AS en
                      GROUP BY en.account_id) AS e ON e.account_id = a.id
          LEFT JOIN (SELECT ca.account_id, sum(ca.credited - ca.debited) AS total
                       FROM ledger.compaction_account AS ca
                      GROUP BY ca.account_id) AS c ON c.account_id = a.id
         WHERE a.balance <> coalesce(e.total, 0) + coalesce(c.total, 0)
         ORDER BY a.id
         LIMIT $1
        """;

    private const string TransactionSumsToZeroSql = """
        SELECT e.transaction_id,
               format('ledger transaction %s: entries on asset %s sum to %s instead of 0', e.transaction_id, a.asset, sum(e.amount)),
               count(*) OVER ()
          FROM ledger.entry AS e
          JOIN ledger.account AS a ON a.id = e.account_id
         GROUP BY e.transaction_id, a.asset
        HAVING sum(e.amount) <> 0
         ORDER BY e.transaction_id, a.asset
         LIMIT $1
        """;

    // The entries are counted by transaction first, then joined to every transaction: a transaction with no entry meets no
    // count, and coalesce makes it 0 — as count(e.id) over its one row of NULLs did. Joined first and grouped by
    // transaction after, every entry was hashed with its transaction's row before grouping: 12.3 s a run on production
    // (2026-12-14; on a copy 10.1 s, 5.0 s this way).
    private const string TransactionEntryCountSql = """
        SELECT t.id,
               format('ledger transaction %s (key %s) has %s entries, at least 2 required', t.id, t.idempotency_key, coalesce(c.entries, 0)),
               count(*) OVER ()
          FROM ledger.transaction AS t
          LEFT JOIN (SELECT e.transaction_id, count(*) AS entries
                       FROM ledger.entry AS e
                      GROUP BY e.transaction_id) AS c ON c.transaction_id = t.id
         WHERE coalesce(c.entries, 0) < 2
         ORDER BY t.id
         LIMIT $1
        """;

    // The kind table decides, not the allow_negative copy on the account row; an unknown kind allows nothing.
    private const string NegativeBalanceSql = """
        SELECT a.id,
               format('account %s of kind %s (%s) has balance %s, but its kind does not allow a negative balance',
                      a.id, a.kind, coalesce(k.name, 'unknown kind'), a.balance),
               count(*) OVER ()
          FROM ledger.account AS a
          LEFT JOIN ledger.account_kind AS k ON k.code = a.kind
         WHERE a.balance < 0
           AND NOT coalesce(k.allow_negative, false)
         ORDER BY a.id
         LIMIT $1
        """;

    // Game rounds (docs/THIET-KE-P5.md §4.13): each round's escrow is the account (round_escrow, owner = round id), and every
    // ledger transaction of a round references it (GameRound, round id). A house-banked game's rounds (V581, Tài Xỉu MD5) are not
    // balanced: the checks of a live escrow, an outcome, its dice and its matched amount pass them by (HouseBanked), and
    // LedgerReconciler.HouseFund.cs holds them to theirs.
    private static readonly string EndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('round %s (session %s, status %s) has ended, but its escrow holds %s', r.id, r.sid, r.status, a.balance),
               count(*) OVER ()
          FROM game.round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.RoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN (3, 4) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    private static readonly string LiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('round %s (session %s, status %s): its escrow holds %s, its bets sum to %s',
                      r.id, r.sid, r.status, coalesce(a.balance, 0), b.total),
               count(*) OVER ()
          FROM game.round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.RoundEscrow}} AND a.owner_id = r.id
          CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.bet AS bet WHERE bet.round_id = r.id) AS b
         WHERE r.status IN (1, 2, 5) AND coalesce(a.balance, 0) <> b.total AND NOT {{HouseBanked}}
         ORDER BY r.id
         LIMIT $1
        """;

    // A position without its outcome is counted on its own: a sum skips NULLs (and is NULL over nothing else, which no
    // comparison finds), and a loser's missing outcome — three zeros — would not change the sum at all.
    private const string RoundOutcomeSql = $$"""
        SELECT p.round_id,
               format('round %s: stakes sum to %s, but refunds + payouts + rake to %s; %s of its %s positions have no outcome',
                      p.round_id, sum(p.stake), coalesce(sum(p.refund + p.payout + p.rake), 0),
                      count(*) FILTER (WHERE p.refund IS NULL), count(*)),
               count(*) OVER ()
          FROM game.round_player AS p
          JOIN game.round AS r ON r.id = p.round_id
         WHERE r.status IN (2, 3) AND NOT {{HouseBanked}}
         GROUP BY p.round_id
        HAVING bool_or(p.refund IS NULL) OR sum(p.stake) <> sum(p.refund + p.payout + p.rake)
         ORDER BY p.round_id
         LIMIT $1
        """;

    private static readonly string RoundRakeSql = $$"""
        SELECT r.id,
               format('round %s (session %s, status %s): its positions stored a rake of %s, the house rake booked for it %s',
                      r.id, r.sid, r.status, coalesce(k.rake, 0), coalesce(x.booked, 0)),
               count(*) OVER ()
          FROM game.round AS r
          LEFT JOIN (SELECT p.round_id, sum(p.rake) AS rake FROM game.round_player AS p GROUP BY p.round_id) AS k
                 ON k.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, sum(e.amount) AS booked
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{(short)LedgerReferenceKind.GameRound}} AND a.kind = {{(short)AccountKind.HouseRake}}
                      GROUP BY t.reference_id) AS x
                 ON x.round_id = r.id
         WHERE coalesce(x.booked, 0) <> CASE WHEN r.status = 3 THEN coalesce(k.rake, 0) ELSE 0 END
         ORDER BY r.id
         LIMIT $1
        """;

    // The checks above compare a round's totals; the four below look at one player or one side (review P5.6 round 1, M-3):
    // the right totals paid to the wrong player, or stored against the dice, must not reconcile clean.
    //
    // Each stored outcome against the rules that produced it, recomputed from the round's own dice and rake — the
    // independent witness of Games.TaiXiu, not a call into it. Tài wins a total above 10, Xỉu the rest (Dice.cs:27). A
    // position on the winning side, with m = stake − refund matched, is charged rake = ⌊m × rake_bp / 10,000⌋ and paid
    // 2m − rake (RoundRules.cs:146-150, 167-168); one on the losing side is paid nothing and charged nothing
    // (RoundRules.cs:144-145). numeric, because m × rake_bp can pass bigint. A position WITHOUT an outcome is not judged
    // here — a comparison with NULL is not true — nor by the next three checks: RoundOutcomeSql reports it.
    private static readonly string RoundDiceSql = $$"""
        SELECT r.id,
               format('round %s (session %s, dice %s-%s-%s, rake %s bp): %s positions do not hold the outcome these dice give, the first is player %s',
                      r.id, r.sid, r.die1, r.die2, r.die3, r.rake_bp, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.round AS r
          JOIN game.round_player AS p ON p.round_id = r.id
         CROSS JOIN LATERAL (SELECT p.side = CASE WHEN r.die1 + r.die2 + r.die3 > 10 THEN {{(byte)Side.Tai}} ELSE {{(byte)Side.Xiu}} END AS won,
                                    div((p.stake - p.refund)::numeric * r.rake_bp, {{BasisPoints.Whole}}) AS rake) AS due
         WHERE r.status IN (2, 3) AND NOT {{HouseBanked}}
           AND (p.rake <> CASE WHEN due.won THEN due.rake ELSE 0 END
                OR p.payout <> CASE WHEN due.won THEN 2 * (p.stake - p.refund) - due.rake ELSE 0 END)
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // Balancing leaves both sides the same total, the round's `matched` (RoundRules.cs:116-134): each side's stakes less
    // its refunds. A side nobody bet on holds 0.
    private static readonly string RoundMatchedSql = $$"""
        SELECT r.id,
               format('round %s (session %s): matched is %s, but after balancing Tài holds %s and Xỉu %s',
                      r.id, r.sid, r.matched, s.tai, s.xiu),
               count(*) OVER ()
          FROM game.round AS r
         CROSS JOIN LATERAL (SELECT coalesce(sum(p.stake - p.refund) FILTER (WHERE p.side = {{(byte)Side.Tai}}), 0) AS tai,
                                    coalesce(sum(p.stake - p.refund) FILTER (WHERE p.side = {{(byte)Side.Xiu}}), 0) AS xiu,
                                    coalesce(bool_or(p.refund IS NULL), false) AS unresolved
                               FROM game.round_player AS p
                              WHERE p.round_id = r.id) AS s
         WHERE r.status IN (2, 3) AND NOT s.unresolved AND (s.tai <> r.matched OR s.xiu <> r.matched) AND NOT {{HouseBanked}}
         ORDER BY r.id
         LIMIT $1
        """;

    // A position is the sum of its bets, in every round status: its stake always, its refund once both are stored. And
    // once the round has dice EVERY bet has its refund: one without is counted on its own (review P5.6 round 2, M2-5) — a
    // sum skips NULLs, and is NULL over nothing else, which no comparison finds: neither every refund missing nor one
    // missing beside others that still add up showed in the comparison of the sums.
    private const string RoundPositionsSql = """
        SELECT p.round_id,
               format('round %s: %s positions are not the sum of their bets, the first is player %s; %s of them hold a bet without its refund though the round has dice',
                      p.round_id, count(*), min(p.player_id), count(*) FILTER (WHERE r.status IN (2, 3) AND b.unresolved)),
               count(*) OVER ()
          FROM game.round_player AS p
          JOIN game.round AS r ON r.id = p.round_id
          LEFT JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount, sum(bet.refund) AS refund,
                            bool_or(bet.refund IS NULL) AS unresolved
                       FROM game.bet AS bet
                      GROUP BY bet.round_id, bet.player_id) AS b
                 ON b.round_id = p.round_id AND b.player_id = p.player_id
         WHERE p.stake <> coalesce(b.amount, 0) OR p.refund <> b.refund OR (r.status IN (2, 3) AND b.unresolved)
         GROUP BY p.round_id
         ORDER BY p.round_id
         LIMIT $1
        """;

    // What the round's settlement or void credited to each player's MAIN account (an owner id means a player only there:
    // an escrow's owner is a round), against that player's position. Both kinds together: a round has one of them, and
    // one that was paid AND refunded is found by the same comparison. A loser is credited nothing, and has no entry: a
    // zero credit is not posted (PostingRules.Normalize).
    //
    // The paid side starts from the rounds' own settle and void transactions: one pass over ledger.transaction, each one's
    // entries by uq_entry_transaction_account. The "+ 0" in its WHERE is what makes it start there — a fence for the
    // planner (docs/THIET-KE-VONG-DOI-DU-LIEU.md §13.1). Without it the planner misjudged both sides: reference kind 2 also
    // holds every round's bets (~42 a round on production), and multiplying the two filters as if they were unrelated it
    // took the 39,948 settlements for 238,706; it took a player main's entries for some 600, where the crowd's bets alone
    // are thousands. So it started from the 468 player mains — every entry of every game on them, a transaction_pkey probe
    // each: 8.5 s and 13.8 million buffers a run on production (2026-11-26), and growing with every entry on the mains.
    // Given an expression, it has neither ix_transaction_reference (about 1.7 million rows under kind 2, nearly all bets)
    // nor statistics for the settlements: it takes them for few and starts from them — 0.4 s and 275 thousand buffers. It
    // still reads every transaction once: a pass that grows with the ledger, not with the entries on the mains. The rows
    // are the same either way. RoundPaidCheckTests holds the fence: without it, its plan test turns red.
    internal static readonly string RoundPaidSql = $$"""
        SELECT r.id,
               format('round %s (session %s, status %s): %s players were not paid what their position says, the first is player %s',
                      r.id, r.sid, r.status, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.round AS r
          JOIN game.round_player AS p ON p.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id, sum(e.amount) AS amount
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      -- "+ 0" is a fence for the planner, not a slip (the comment above): written "= 2", this check reads
                      -- every entry of every player main again — 8.5 s and 13.8 million buffers a run on production.
                      WHERE t.reference_kind + 0 = {{(short)LedgerReferenceKind.GameRound}}
                        AND t.kind IN ({{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})
                        AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS paid
                 ON paid.round_id = r.id AND paid.player_id = p.player_id
         WHERE (r.status = 3 AND coalesce(paid.amount, 0) <> p.refund + p.payout)
            OR (r.status = 4 AND coalesce(paid.amount, 0) <> p.stake)
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // now(): the snapshot's own time — every check of a run sees the database as of one instant.
    private static readonly string GameScheduleSql = $$"""
        SELECT r.id,
               format('round %s (session %s) is still live (status %s) %s after it closed: the game stands still',
                      r.id, r.sid, r.status, date_trunc('second', now() - r.closes_at)),
               count(*) OVER ()
          FROM game.round AS r
         WHERE r.status IN (1, 2, 5) AND now() > r.closes_at + (r.pay_ms + {{ScheduleGraceMilliseconds}}) * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;

    // The same schedule, between two rounds (review P5.6 round 1, M-6): the game's NEWEST round ended — settled or
    // refunded; a live one has neither stamp, and no comparison with NULL is true — its paying time and the grace have
    // passed, and no round opened, while a host holds the lease (it is renewed every few seconds by a host that drives;
    // a game stopped on purpose lets it lapse, and is not reported) — and has held it for the grace: a host that only
    // just took the lease, after a stop longer than all of the above, has not had its turn to open a round yet (review
    // P5.6 round 2, M2-S3). acquired_at moves only when the lease changes hands or its host restarts. A holder that
    // asks again for a lease the row still gives it keeps the stamp, expired or not (review P5.6 rounds 4 and 5, D4-1
    // and D5-3: an acquisition applied whose answer it never had): the grace then counts from that FIRST acquisition.
    // How long before its driver knew it held the lease is NOT bounded: one unheard ask is a second or two, but a
    // chain of them (each applied, none heard: COMMITs that take longer than the statement's two seconds for a
    // while) or an outage keeps the first stamp for as long as it lasts. What follows is right, not wrong: once the
    // driver has the lease at last and the grace is long spent, a game that stands still IS reported — and, as (b)
    // below, a run that falls in the instant before its first opening reports it once too many.
    // Two things this anchor does not see, both accepted (review P5.6 round 3, D3-5):
    // (a) A host that dies within the grace of every start, before it opens a round, stamps the lease anew each time it
    //     takes its own lease back (the acquisition's same-host arm): never reported here — nor by the check above, no
    //     round being live. What tells of it is outside reconciliation: the container's restart count, and the lease's
    //     epoch climbing by one a start (the driver's "drives the rounds now (lease epoch N)" line).
    // (b) A lease that lapsed and was RENEWED back to life keeps its stamp — a renewal never moves it: after an outage
    //     longer than the paying time and the grace, a run that falls between the first answered renewal and the opening
    //     that follows it (a recheck, a read, an insert: about 0.2 s) reports the game as standing still, once.
    // And only a game whose SWITCH is open, and has been for the grace (docs/THIET-KE-P5.md §4.14): a game an operator
    // closed opens no round, by the database's own rule — that is not a game standing still; opened again, its driver
    // has its round within a second, and is given the grace like a host that just took the lease. A game without a
    // switch row is not reported here either: its driver says so, at Error, every time it starts. The check above
    // needs none of this: a LIVE round is played to its end whatever the switch says.
    private static readonly string GameIdleSql = $$"""
        SELECT r.id,
               format('no round is live: round %s (session %s) ended %s ago and none has opened since, though a host holds the lease: the game stands still',
                      r.id, r.sid, date_trunc('second', now() - r.ended_at)),
               count(*) OVER ()
          FROM game.lease AS l
         CROSS JOIN LATERAL (SELECT n.id, n.sid, n.pay_ms, coalesce(n.settled_at, n.voided_at) AS ended_at
                               FROM game.round AS n
                              WHERE n.game_id = l.game_id
                              ORDER BY n.sid DESC
                              LIMIT 1) AS r
         WHERE l.expires_at > now()
           AND now() > l.acquired_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
           AND now() > r.ended_at + (r.pay_ms + {{ScheduleGraceMilliseconds}}) * interval '1 millisecond'
           AND EXISTS (SELECT 1
                         FROM game.game_switch AS sw
                        WHERE sw.game_id = l.game_id AND sw.open
                          AND now() > sw.changed_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond')
         ORDER BY r.id
         LIMIT $1
        """;

    // A game closed by its switch for longer than the notice threshold, that has had a round: (game, what to say).
    // "A round" is a row of one of the tables of rounds there are: game.round (a game driven by a lease: Tài Xỉu),
    // game.card_round (a game hosted by its tables: V013), game.sicbo_round (Sicbo, V014), game.baucua_round (Bầu Cua,
    // V021), game.xocdia_round (Xóc Đĩa, V023), game.rongho_round (Rồng Hổ, V100), game.lode_draw (Lô Đề's draws, V130) and
    // game.baccarat_round (Baccarat, V150), game.roulette_round (Roulette, V190), game.aviator_round (Aviator, V200), game.blackjack_round (Blackjack, V160), game.xeng_round (Xèng, V250), game.qilin_round (Kỳ Lân, V290). A game whose rounds live in another must be looked for there too, or its forgotten
    // pause is never told:
    // RoundReconciliationTests.The_notice_of_a_closed_game_knows_every_table_that_holds_rounds goes red when such a
    // table appears.
    // game.live_round (the live games' upstream Dealer mirror, V352) is NOT such a table: it holds no money of ours, so a
    // closed switch forgets nothing by leaving it out. Pha C's money table game.live_bet_round (V356) IS one, and is looked in.
    // Xì Dách's rounds (V260) are rows of game.xidach_round; Chắn's (V320) of game.chan_round.
    // Cờ Úp's rounds (V330) are rows of game.coup_round.
    private static readonly string ClosedSwitchSql = $$"""
        SELECT s.game_id::bigint,
               format('game %s has been closed by its switch for %s — by %s, at %s%s; it opens no round until it is opened again (game-switch %s open)',
                      s.game_id, date_trunc('second', now() - s.changed_at), s.changed_by,
                      to_char(s.changed_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'),
                      CASE WHEN s.note IS NULL THEN '' ELSE format(' (%s)', s.note) END, s.game_id)
          FROM game.game_switch AS s
         WHERE NOT s.open
           AND now() > s.changed_at + {{(long)ClosedSwitchNotice.TotalMilliseconds}} * interval '1 millisecond'
           AND (EXISTS (SELECT 1 FROM game.round AS r WHERE r.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.card_round AS c WHERE c.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.sicbo_round AS b WHERE b.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.baucua_round AS bc WHERE bc.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.xocdia_round AS x WHERE x.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.rongho_round AS rh WHERE rh.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.lode_draw AS ld WHERE ld.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.baccarat_round AS bac WHERE bac.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.roulette_round AS rou WHERE rou.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.aviator_round AS av WHERE av.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.sunrong_round AS sr WHERE sr.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.qilin_round AS ql WHERE ql.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.coup_round AS cu WHERE cu.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.keno_round AS kn WHERE kn.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.blackjack_round AS bj WHERE bj.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.xeng_round AS xg WHERE xg.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.xidach_round AS xd WHERE xd.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.chan_round AS ch WHERE ch.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.live_bet_round AS lv WHERE lv.game_id = s.game_id))
         ORDER BY s.game_id
         LIMIT $1
        """;

    // A game with a lease row and no switch row: it opens no round (the opening statement requires the row), its driver
    // says so once a start, and nothing else did (review P5.6 round 4, M4-3).
    private const string GameSwitchMissingSql = """
        SELECT l.game_id::bigint,
               format('game %s has a lease (game.lease) and no switch (game.game_switch): it opens no round, and game-switch cannot give it one — a game gets its switch from the migration that brings it',
                      l.game_id),
               count(*) OVER ()
          FROM game.lease AS l
         WHERE NOT EXISTS (SELECT 1 FROM game.game_switch AS s WHERE s.game_id = l.game_id)
         ORDER BY l.game_id
         LIMIT $1
        """;

    private readonly ReconciliationOptions _options = Validated(options);

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    /// <summary>The statement_timeout its runs set on their transaction: <see cref="StatementTimeout"/>, or the catch-up's <see cref="CatchUpLimit"/>.</summary>
    public TimeSpan StatementLimit { get; } = WholeSecondOrMore(statementTimeout ?? StatementTimeout);

    private string TransactionSettingsSql => TransactionSettingsSqlFor(StatementLimit);

    /// <summary>
    /// Runs every check once, logs the outcome (violations at error level) and how long each check took, and returns the report.
    /// </summary>
    /// <exception cref="NpgsqlException">The checks could not run; that is never a clean result.</exception>
    public async Task<ReconciliationReport> RunAsync(CancellationToken cancellationToken)
    {
        var clock = new CheckClock(_time);
        try
        {
            return await CheckAsync(clock, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Whoever runs it reports a run that could not run, as before; these lines only say where it stopped.
            LogStopped(clock);
            throw;
        }
    }

    private async Task<ReconciliationReport> CheckAsync(CheckClock clock, CancellationToken cancellationToken)
    {
        var violations = new List<ReconciliationViolation>();
        var notices = new List<ReconciliationNotice>();
        long accounts, transactions, entries;

        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
        await using (var transaction = await connection
                         .BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
                         .ConfigureAwait(false))
        {
            await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
            {
                await readOnly.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            // On the server too, its statements may run StatementTimeout, sort and hash in WorkMem, and are not JIT-compiled: in this
            // transaction alone (the role's thirty seconds and the server's 16 MB hold elsewhere).
            await using (var settings = new NpgsqlCommand(TransactionSettingsSql, connection, transaction))
            {
                await settings.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            bool ledgerVisible;
            ServerSettings server;
            (accounts, transactions, entries, ledgerVisible, server) =
                await CountAsync(connection, transaction, clock, cancellationToken).ConfigureAwait(false);
            clock.Allowed(connection.CommandTimeout, server);
            if (!ledgerVisible)
            {
                violations.Add(new ReconciliationViolation(
                    ReconciliationCheck.LedgerVisible,
                    null,
                    $"the coin_issuance system account is not among the {accounts} accounts examined: this is not a migrated "
                    + "ledger, and checks that saw nothing prove nothing"));
            }

            await CollectAsync(connection, transaction, ReconciliationCheck.BalancesSumToZeroPerAsset, BalancesSumToZeroSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BalanceEqualsSumOfEntries, BalanceEqualsEntriesSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.TransactionSumsToZeroPerAsset, TransactionSumsToZeroSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.TransactionHasAtLeastTwoEntries, TransactionEntryCountSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.NegativeBalanceAllowedByKind, NegativeBalanceSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.EndedRoundEscrowIsEmpty, EndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LiveRoundEscrowHoldsItsBets, LiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RoundOutcomeReturnsItsStakes, RoundOutcomeSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RoundRakeIsBooked, RoundRakeSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RoundOutcomeFollowsItsDice, RoundDiceSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RoundMatchedIsEachSidesStake, RoundMatchedSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RoundPositionsEqualTheirBets, RoundPositionsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RoundPaidEachPlayerItsOutcome, RoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            // The house-banked games' rounds, which the four checks above pass by (LedgerReconciler.HouseFund.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.HouseFundRoundEscrowHoldsItsReserve, HouseFundRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.Md5BookIsItsBets, Md5BookSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.Md5PayoutFollowsItsDice, Md5PayoutSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.Md5RoundHasItsCommitment, Md5CommitmentSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.HouseFundRoundNetsItsOutcome, HouseFundRoundNetSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.HouseFundMovesOnlyWithItsRoundsAndMoves, HouseFundMovesSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.HouseFundCompactedUnderItsGame, HouseFundCompactedSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.GameKeepsItsSchedule, GameScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.GameKeepsItsSchedule, GameIdleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.GameHasItsSwitch, GameSwitchMissingSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // The card tables (docs/THIET-KE-P6.md §5.17).
            await CollectAsync(connection, transaction, ReconciliationCheck.CardTableStackHoldsItsLiveHolds, CardTableStackSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CardRoundPostsWhatItsRowsSay, CardRoundPostingsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CardRoundPostsWhatItsRowsSay, CardStackRoundPostingsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CardStackIsExplained, CardStackStrandedSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CardSittingPaysBackItsChips, CardSittingPaidBackSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CardStackMovesOnlyAtTheTables, CardStackMovesSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CardSittingMovesItsPlayersOwnChips, CardSittingTransfersSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CardRoundRowsAddUp, CardRoundRowsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CardRoundHasExactlyItsTransactions, CardRoundTransactionsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CardRakeIsAccountedFor, CardRakeSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.NoQuarantinedCardRound, CardRoundQuarantinedSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.NoCardRoundLeftInDoubt, CardRoundInDoubtSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.NoCardRoundOutlivesItsHost, CardRoundOutlivesItsHostSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Sicbo (LedgerReconciler.Sicbo.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.SicboEndedRoundEscrowIsEmpty, SicboEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SicboLiveRoundEscrowHoldsItsBets, SicboLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SicboPositionsEqualTheirBets, SicboPositionsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SicboRoundPaidEachPlayerItsReturn, SicboRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SicboGameKeepsItsSchedule, SicboScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Bầu Cua (LedgerReconciler.BauCua.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.BauCuaEndedRoundEscrowIsEmpty, BauCuaEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BauCuaLiveRoundEscrowHoldsItsBets, BauCuaLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BauCuaPositionsEqualTheirBets, BauCuaPositionsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BauCuaRoundPaidEachPlayerItsReturn, BauCuaRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BauCuaGameKeepsItsSchedule, BauCuaScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Xóc Đĩa (LedgerReconciler.XocDia.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.XocDiaEndedRoundEscrowIsEmpty, XocDiaEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XocDiaLiveRoundEscrowHoldsItsBets, XocDiaLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XocDiaPositionsEqualTheirBets, XocDiaPositionsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XocDiaRoundPaidEachPlayerItsReturn, XocDiaRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XocDiaGameKeepsItsSchedule, XocDiaScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Rồng Hổ (LedgerReconciler.RongHo.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.RongHoEndedRoundEscrowIsEmpty, RongHoEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RongHoLiveRoundEscrowHoldsItsBets, RongHoLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RongHoPositionsEqualTheirBets, RongHoPositionsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RongHoRoundPaidEachPlayerItsReturn, RongHoRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RongHoGameKeepsItsSchedule, RongHoScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RongHoPopSharedEveryWalletOnItsGate, RongHoPopWalletsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // The shared jackpot's real players' shares (LedgerReconciler.Jackpot.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.JackpotPopPaidItsRealPlayers, JackpotPopPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.JackpotRealPlayersPaidInTime, JackpotPaidInTimeSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.TaiXiuPopSharedEveryRealPlayerOnItsSide, TaiXiuPopWalletsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            // Trên Dưới (LedgerReconciler.TrenDuoi.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.TrenDuoiOpenEscrowHoldsTheCredit, TrenDuoiOpenEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.TrenDuoiEndedEscrowIsEmpty, TrenDuoiEndedEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.TrenDuoiMainMovedAsTheSessionSays, TrenDuoiMainSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.TrenDuoiStepsLeadToTheSession, TrenDuoiStepsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.TrenDuoiJackpotHoldsItsSeed, TrenDuoiPoolSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.TrenDuoiNoSessionIsLeftBehind, TrenDuoiOverdueSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Aviator (LedgerReconciler.Aviator.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.AviatorEndedRoundIsEmpty, AviatorEndedRoundSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.AviatorLiveRoundEscrowHoldsItsOpenBets, AviatorLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.AviatorRoundPaidEachPlayerItsBets, AviatorRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.AviatorCashOutIsWithinTheFlight, AviatorCashOutWithinFlightSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.AviatorGameKeepsItsSchedule, AviatorScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.AviatorPopRoundIsItsPopAndLosesNoBet, AviatorPopRoundSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.AviatorPopSharedEveryWallet, AviatorPopWalletsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Sun Rồng (LedgerReconciler.SunRong.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.SunRongEndedRoundEscrowIsEmpty, SunRongEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SunRongLiveRoundEscrowHoldsItsBets, SunRongLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SunRongPositionsEqualTheirBets, SunRongPositionsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SunRongRoundPaidEachPlayerItsReturn, SunRongRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SunRongGameKeepsItsSchedule, SunRongScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SunRongRoundReturnedWhatItsColourPays, SunRongReturnSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SunRongNoBetAfterTheClose, SunRongBetAfterCloseSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SunRongPopSharedEveryWalletOnItsColour, SunRongPopWalletsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Kỳ Lân (LedgerReconciler.Qilin.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.QilinEndedRoundEscrowIsEmpty, QilinEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.QilinLiveRoundEscrowHoldsItsBets, QilinLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.QilinPositionsEqualTheirBets, QilinPositionsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.QilinRoundPaidEachPlayerItsReturn, QilinRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.QilinGameKeepsItsSchedule, QilinScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.QilinRoundReturnedWhatItsGatesPay, QilinReturnSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.QilinNoBetAfterTheClose, QilinBetAfterCloseSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.QilinRoundStartsWhereTheLastLeftTheQilin, QilinChainSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.QilinPopSharedEveryWalletOnItsGate, QilinPopWalletsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // The cc30 slot family (LedgerReconciler.Cc30Slot.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.Cc30SlotStepMovedAsItSays, Cc30SlotStepSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.Cc30SlotSessionHasOnlyItsSteps, Cc30SlotStrangerSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.Cc30SlotStepsLeadToTheSession, Cc30SlotStepsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.Cc30SlotPoolMovesOnlyWithItsSessions, Cc30SlotPoolMovesSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.Cc30SlotPoolHoldsItsSeed, Cc30SlotPoolSeedSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.Cc30SlotPoolMovedByItsTier, Cc30SlotPoolTierSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            // The slot games' daily summary, held to the raw rows while they last (LedgerReconciler.SlotDay.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.SlotDayMatchesItsRawRows, SlotDaySql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Cờ Úp (LedgerReconciler.CoUp.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.CoUpEndedRoundEscrowIsEmpty, CoUpEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CoUpLiveRoundEscrowHoldsItsStakes, CoUpLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CoUpRoundPaidEachPlayerItsNet, CoUpRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CoUpHouseTookTheRake, CoUpHouseRakeSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CoUpRoundMovesOnlyItsOwn, CoUpOwnSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CoUpGameKeepsItsSchedule, CoUpScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await clock.TimeAsync(ReconciliationCheck.CoUpRoundGotWhatItsMovesSay, () => CollectCoUpResettledAsync(connection, transaction, violations, cancellationToken))
                .ConfigureAwait(false);

            // Lô Đề (LedgerReconciler.LoDe.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.LoDeEndedDrawEscrowIsEmpty, LoDeEndedDrawEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LoDeLiveDrawEscrowHoldsItsTickets, LoDeLiveDrawEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LoDeDrawPaidEachBuyerItsReturn, LoDeDrawPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LoDeGameKeepsItsSchedule, LoDeScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LoDeHouseTookWhatTheDrawLeft, LoDeHouseSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await clock.TimeAsync(ReconciliationCheck.LoDeTicketsGotWhatTheirSheetSays, () => CollectLoDeResettledAsync(connection, transaction, violations, cancellationToken))
                .ConfigureAwait(false);

            // Baccarat (LedgerReconciler.Baccarat.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.BaccaratEndedRoundEscrowIsEmpty, BaccaratEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BaccaratLiveRoundEscrowHoldsItsBets, BaccaratLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BaccaratPositionsEqualTheirBets, BaccaratPositionsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BaccaratRoundPaidEachPlayerItsReturn, BaccaratRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BaccaratGameKeepsItsSchedule, BaccaratScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // The mini slots and the big slots (LedgerReconciler.Slots.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.SlotSpinMovedWhatItSays, SlotSpinMovedSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SlotJackpotHoldsWhatItsSpinsLeft, SlotJackpotExplainedSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SlotJackpotMovesOnlyWithASpin, SlotJackpotMovesSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SlotJackpotHoldsItsSeed, SlotJackpotSeedSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SlotFreeSpinsFollowTheirSpins, SlotFreeSpinChainSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SlotFreeSpinsAreWhatTheLastSpinLeft, SlotFreeSpinRowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await clock.TimeAsync(ReconciliationCheck.SlotChainPlaysAsItsStateSays, () => CollectSlotChainsAsync(connection, transaction, violations, cancellationToken))
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SlotGambleOpenEscrowHoldsTheCredit, SlotGambleOpenEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SlotGambleEndedEscrowIsEmpty, SlotGambleEndedEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SlotGambleMainMovedAsTheGambleSays, SlotGambleMainSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SlotGamblePicksLeadToTheGamble, SlotGamblePicksSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SlotGambleMovesOnlyItsOwn, SlotGambleMovesSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SlotGambleNotLeftBehind, SlotGambleOverdueSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Roulette (LedgerReconciler.Roulette.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.RouletteEndedRoundEscrowIsEmpty, RouletteEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RouletteLiveRoundEscrowHoldsItsBets, RouletteLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RoulettePositionsEqualTheirBets, RoulettePositionsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RouletteCancelsEqualTheirBets, RouletteCancelsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RouletteGateTotalsEqualTheBets, RouletteGateTotalsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RouletteRoundPaidEachPlayerItsReturn, RouletteRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RouletteGameKeepsItsSchedule, RouletteScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await clock.TimeAsync(ReconciliationCheck.RouletteRoundGotWhatItsNumberSays, () => CollectRouletteResettledAsync(connection, transaction, violations, cancellationToken))
                .ConfigureAwait(false);

            // Blackjack (LedgerReconciler.Blackjack.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.BlackjackEndedRoundEscrowIsEmpty, BlackjackEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BlackjackLiveRoundEscrowHoldsWhatStands, BlackjackLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BlackjackRoundMoneyIsWhatItsRowsSay, BlackjackRoundMoneySql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BlackjackRoundPaidByTheRules, BlackjackRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BlackjackGameKeepsItsSchedule, BlackjackScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Xèng (LedgerReconciler.Xeng.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.XengEndedRoundEscrowIsEmpty, XengEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XengLiveRoundEscrowHoldsItsBets, XengLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XengPositionsEqualTheirBets, XengPositionsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XengGateTotalsEqualTheBets, XengGateTotalsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XengRoundPaidEachPlayerItsReturn, XengRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XengGameKeepsItsSchedule, XengScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await clock.TimeAsync(ReconciliationCheck.XengRoundGotWhatItsResultSays, () => CollectXengResettledAsync(connection, transaction, violations, cancellationToken))
                .ConfigureAwait(false);

            // Keno (LedgerReconciler.Keno.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.KenoEndedRoundEscrowIsEmpty, KenoEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.KenoLiveRoundEscrowHoldsItsStakes, KenoLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.KenoPositionsEqualTheirBetsAndTickets, KenoPositionsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.KenoGateTotalsEqualTheBets, KenoGateTotalsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.KenoRoundPaidEachPlayerItsReturn, KenoRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.KenoTicketsBoughtWhileOpen, KenoTicketsBoughtWhileOpenSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.KenoGameKeepsItsSchedule, KenoScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await clock.TimeAsync(ReconciliationCheck.KenoRoundGotWhatItsBallsSay, () => CollectKenoResettledAsync(connection, transaction, violations, cancellationToken))
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.KenoPopSharedEveryWinningTicket, KenoPopTicketsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // The live games' money layer (LedgerReconciler.Live.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.LivestreamEndedRoundEscrowIsEmpty, LivestreamEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LivestreamOpenRoundEscrowHoldsItsBets, LivestreamOpenRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LivestreamRoundPaidEachPlayerItsReturn, LivestreamRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LivestreamRoundSettledOnTheDealersResult, LivestreamSettledOnTheDealerSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LivestreamRoundRakeIsBooked, LivestreamRakeSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LivestreamRoundMovesOnlyItsOwn, LivestreamRoundStrangerSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LivestreamBetsTakenWhileOpen, LivestreamBetsTakenWhileOpenSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LivestreamGameKeepsItsSchedule, LivestreamScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await clock.TimeAsync(
                    ReconciliationCheck.LivestreamRoundPaidAsItsResultSays,
                    () => CollectLivestreamResettledAsync(connection, transaction, liveRules ?? DefaultLiveRules, violations, cancellationToken))
                .ConfigureAwait(false);

            // The live games' tips (LedgerReconciler.LiveTips.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.LivestreamTipAccountMovesOnlyByTips, LivestreamTipAccountSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LivestreamTipMovedWhatItsTipSays, LivestreamTipSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Sunwin's jackpot shared on our tables (LedgerReconciler.LiveJackpot.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.LivestreamJackpotPopPaidItsShares, LivestreamJackpotPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LivestreamJackpotSharedAsItsAmountSays, LivestreamJackpotSharedSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LivestreamJackpotSharesAreItsRoundsBets, LivestreamJackpotBetsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.LivestreamJackpotOnSunwinsWord, LivestreamJackpotOnSunwinsWordSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await clock.TimeAsync(
                    ReconciliationCheck.LivestreamJackpotPoppedAsItsRulesSay,
                    () => CollectLivestreamJackpotPopsAsync(connection, transaction, liveRules ?? DefaultLiveRules, violations, cancellationToken))
                .ConfigureAwait(false);

            // Xì Dách (LedgerReconciler.XiDach.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.XiDachEndedRoundEscrowIsEmpty, XiDachEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XiDachLiveRoundEscrowHoldsItsStakes, XiDachLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XiDachPositionsEqualTheirBets, XiDachPositionsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XiDachRoundPaidEachPlayerItsNet, XiDachRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XiDachGameKeepsItsSchedule, XiDachScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await clock.TimeAsync(ReconciliationCheck.XiDachRoundGotWhatItsCardsSay, () => CollectXiDachResettledAsync(connection, transaction, violations, cancellationToken))
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XiDachShortDoubleLossLeftTheWalletEmpty, XiDachShortfallSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.XiDachGuestsStakeNothing, XiDachGuestsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Poker on the cc30 tables (LedgerReconciler.PokerAof.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.PokerHandNetsToItsRake, PokerHandBalancesSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.PokerHandPostedAsItsRows, PokerHandPostingsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.PokerStackMovesOnlyAtTheTables, PokerStackMovesOnlyAtTheTablesSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.PokerStackEmptyOffTheTables, PokerStackEmptyOffTheTablesSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.PokerStackStillWhileDealt, PokerStackStillWhileDealtSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Chắn (LedgerReconciler.Chan.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.ChanEndedRoundEscrowIsEmpty, ChanEndedRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.ChanLiveRoundEscrowHoldsItsHolds, ChanLiveRoundEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.ChanRoundPaidEachSeatItsNet, ChanRoundPaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.ChanRoundMovesOnlyItsOwn, ChanRoundStrangerSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.ChanRoundRakeIsTheHouses, ChanRoundRakeSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.ChanGameKeepsItsSchedule, ChanScheduleSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await clock.TimeAsync(ReconciliationCheck.ChanRoundGotWhatItsCardsSay, () => CollectChanResettledAsync(connection, transaction, violations, cancellationToken))
                .ConfigureAwait(false);
            // Bắn Cá (LedgerReconciler.BanCa.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaEscrowHoldsWhatTheSessionSays, BanCaEscrowSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaBatchMovedAsItSays, BanCaBatchSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaMainMovedAsTheSessionSays, BanCaMainSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaSessionHasOnlyItsTransactions, BanCaStrangerSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaBulletGoesOneWay, BanCaBulletSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaBatchesLeadToTheSession, BanCaBatchesSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaLaserPaidWithinItsBudget, BanCaLaserSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaAlongComesWithItsFeature, BanCaAlongSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaPopPaidWhatItsJackpotHeld, BanCaPopSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaJackpotMovesOnlyWithItsRoom, BanCaJackpotMovesSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaJackpotHoldsItsSeed, BanCaJackpotSeedSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaRoarKilledWithinItsWorth, BanCaRoarSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaCannonFiresWhatItWasGranted, BanCaCannonSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaCannonShotGoesOneWay, BanCaCannonShotSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaMiniBossBrokeInOrder, BanCaMiniBossSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaLuckyFishOfItsVersion, BanCaLuckySql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BanCaGodItemOfItsRoom, BanCaGodItemSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // The Tài Xỉu crowd (LedgerReconciler.Crowd.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.CrowdShownAsItBet, CrowdShownAsItBetSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // The players' safes (LedgerReconciler.Safe.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.SafeMovesOnlyWithItsOwnMain, SafeMovesSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.SafeTransferIsItsPlayersOwn, SafeTransferSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // The money adjustments of players' main accounts (LedgerReconciler.AdminMoney.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.MoneyAdjustmentMovedAsItsOrderSays, MoneyAdjustmentSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.MoneyRequestHoldHoldsItsRequest, MoneyRequestHoldSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Giftcodes (LedgerReconciler.Giftcode.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.GiftcodePaidAsItsRedemptionSays, GiftcodePaidSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.GiftcodeCountersAreItsRedemptions, GiftcodeCountersSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.GiftcodeWithinItsLimits, GiftcodeLimitsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Ledger compaction (LedgerReconciler.Compaction.cs).
            await CollectAsync(connection, transaction, ReconciliationCheck.CompactionBatchBalances, CompactionBatchSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.StatisticsMatchRoundRows, StatisticsRowsSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.StatisticsMatchCompactedLedger, StatisticsLedgerSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.RolledUpDayHasItsTableStacks, RolledUpDayTableStacksSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CompactedTableStacksNetToZero, CompactedTableStacksSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.NoRoundTransactionOutlivesItsRound, RoundOrphansSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.CompactionHorizonHolds, CompactionHorizonSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Not checks: what the idle check above is silent about on purpose, said once it has lasted; and the empty escrow a
            // request sent again after its round was compacted opened (LedgerReconciler.Compaction.cs).
            await CollectNoticesAsync(connection, transaction, nameof(ClosedSwitchSql), ClosedSwitchSql, notices, clock, cancellationToken).ConfigureAwait(false);
            await CollectNoticesAsync(connection, transaction, nameof(OrphanEscrowNoticeSql), OrphanEscrowNoticeSql, notices, clock, cancellationToken).ConfigureAwait(false);
            await CollectNoticesAsync(connection, transaction, nameof(Cc30SlotWaitingNoticeSql), Cc30SlotWaitingNoticeSql, notices, clock, cancellationToken).ConfigureAwait(false);
            await CollectNoticesAsync(connection, transaction, nameof(SlotDayMissingNoticeSql), SlotDayMissingNoticeSql, notices, clock, cancellationToken).ConfigureAwait(false);
            await CollectNoticesAsync(connection, transaction, nameof(BanCaIdleNoticeSql), BanCaIdleNoticeSql, notices, clock, cancellationToken).ConfigureAwait(false);
            await CollectNoticesAsync(connection, transaction, nameof(MoneyAdjustmentWaitingNoticeSql), MoneyAdjustmentWaitingNoticeSql, notices, clock, cancellationToken).ConfigureAwait(false);
            // The round checks' windows reaching back past their length: a worker that was stopped, or runs that failed (LedgerReconciler.Window.cs).
            await CollectNoticesAsync(connection, transaction, nameof(WindowNoticeSql), WindowNoticeSql, notices, clock, cancellationToken).ConfigureAwait(false);
            // A relay's receiving server: bets its latency let in after a refunded result, or after the Dealer's lock (LedgerReconciler.Live.cs).
            await CollectNoticesAsync(connection, transaction, nameof(LivestreamBetsAfterARefundedResultNoticeSql), LivestreamBetsAfterARefundedResultNoticeSql, notices, clock, cancellationToken).ConfigureAwait(false);
            await CollectNoticesAsync(connection, transaction, nameof(LivestreamBetsAfterTheLockNoticeSql), LivestreamBetsAfterTheLockNoticeSql, notices, clock, cancellationToken).ConfigureAwait(false);
            // Sunwin's word and the lanes' jackpot rules apart, either way (LedgerReconciler.LiveJackpot.cs; live-core-9).
            var apart = clock.Start(nameof(CollectSunwinAndTheRulesApartAsync));
            clock.Stop(apart, await CollectSunwinAndTheRulesApartAsync(connection, transaction, liveRules ?? DefaultLiveRules, notices, cancellationToken).ConfigureAwait(false));
            // A paying jackpot game whose start was never set while its rounds settle (LedgerReconciler.LiveJackpot.cs; the lead's review of step B).
            var notStarted = clock.Start(nameof(CollectJackpotNotStartedAsync));
            clock.Stop(notStarted, await CollectJackpotNotStartedAsync(connection, transaction, liveRules ?? DefaultLiveRules, notices, cancellationToken).ConfigureAwait(false));

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        var outboxStarted = clock.Start(nameof(ReconciliationCheck.OutboxLagWithinThreshold));
        var outbox = await outboxMonitor.ReadBacklogAsync(cancellationToken).ConfigureAwait(false);
        clock.Stop(outboxStarted, 1);
        if (outbox.OldestPendingAge > _options.OutboxLagThreshold)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.OutboxLagWithinThreshold,
                null,
                $"the oldest pending outbox message is {outbox.OldestPendingAge} old (threshold {_options.OutboxLagThreshold}); "
                + $"{outbox.PendingCount} pending, {outbox.FailingCount} of them failing"));
        }

        var report = new ReconciliationReport(accounts, transactions, entries, outbox, violations) { Notices = notices };
        LogTimings(clock);
        LogReport(report);
        return report;
    }

    private void LogReport(ReconciliationReport report)
    {
        foreach (var notice in report.Notices)
        {
            Log.Notice(logger, notice.Subject, notice.Detail);
        }

        if (report.IsClean)
        {
            Log.Clean(
                logger,
                report.AccountsExamined,
                report.TransactionsExamined,
                report.EntriesExamined,
                report.Outbox.PendingCount,
                report.Outbox.OldestPendingAge);
            return;
        }

        foreach (var violation in report.Violations)
        {
            Log.Violation(logger, violation.Check, violation.Subject, violation.Detail);
        }

        Log.NotClean(
            logger,
            report.Violations.Count,
            report.AccountsExamined,
            report.TransactionsExamined,
            report.EntriesExamined,
            report.Outbox.PendingCount,
            report.Outbox.OldestPendingAge);
    }

    private static async Task<(long Accounts, long Transactions, long Entries, bool LedgerVisible, ServerSettings Server)> CountAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CheckClock clock,
        CancellationToken cancellationToken)
    {
        var started = clock.Start(CountsLabel);
        await using var command = new NpgsqlCommand(CountSql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Smallint,
            Value = (short)AccountKind.CoinIssuance,
        });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The reconciliation count query returned no row.");
        }

        var counted = (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetBoolean(3),
                       new ServerSettings(reader.GetString(4), reader.GetString(5), reader.GetString(6)));
        clock.Stop(started, 1);
        return counted;
    }

    private static async Task CollectAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ReconciliationCheck check,
        string sql,
        List<ReconciliationViolation> violations,
        CheckClock clock,
        CancellationToken cancellationToken)
    {
        var started = clock.Start(check.ToString());
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = MaxListedPerCheck });

        long total = 0;
        var listed = 0;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                violations.Add(new ReconciliationViolation(check, await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt64(0), reader.GetString(1)));
                total = reader.GetInt64(2);
                listed++;
            }
        }

        if (total > listed)
        {
            violations.Add(new ReconciliationViolation(check, null, $"{total - listed} more violations of {check} are not listed"));
        }

        clock.Stop(started, listed);
    }

    private static async Task CollectNoticesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string label,
        string sql,
        List<ReconciliationNotice> notices,
        CheckClock clock,
        CancellationToken cancellationToken)
    {
        var started = clock.Start(label);
        var read = 0;
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = MaxListedPerCheck });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                notices.Add(new ReconciliationNotice(reader.GetInt64(0), reader.GetString(1)));
                read++;
            }
        }

        clock.Stop(started, read);
    }

    private static ReconciliationOptions Validated(IOptions<ReconciliationOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Value.Validate();
        return options.Value;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "Reconciliation clean: examined {Accounts} accounts, {Transactions} transactions, {Entries} entries; outbox {OutboxPending} pending, oldest {OutboxLag}")]
        public static partial void Clean(ILogger logger, long accounts, long transactions, long entries, long outboxPending, TimeSpan outboxLag);

        [LoggerMessage(Level = LogLevel.Error, Message = "Reconciliation violation of {Check} (subject {Subject}): {Detail}")]
        public static partial void Violation(ILogger logger, ReconciliationCheck check, long? subject, string detail);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Reconciliation notice (subject {Subject}): {Detail}")]
        public static partial void Notice(ILogger logger, long? subject, string detail);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Reconciliation NOT clean: {Count} violations after examining {Accounts} accounts, {Transactions} transactions, {Entries} entries; outbox {OutboxPending} pending, oldest {OutboxLag}")]
        public static partial void NotClean(ILogger logger, int count, long accounts, long transactions, long entries, long outboxPending, TimeSpan outboxLag);
    }
}
