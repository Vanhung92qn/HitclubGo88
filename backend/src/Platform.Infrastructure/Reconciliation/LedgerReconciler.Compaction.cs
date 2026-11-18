using Platform.Core.Ledger;

namespace Platform.Infrastructure.Reconciliation;

// Ledger compaction (docs/THIET-KE-P7B.md §7.2): what a compaction removed is recorded per batch, account and game; the
// statistics per player x game x day are rolled up first. These checks read that record and those statistics against
// what is still there, in the same snapshot as every other check — a batch, a roll-up commits whole or not at all. The
// per-round checks of the games need no horizon: a round is compacted whole, with every transaction of it, in one
// transaction (§7.1).
public sealed partial class LedgerReconciler
{
    // Every batch sums to zero over the accounts it recorded (whole transactions, and the escrows it deleted were empty),
    // and recorded every entry it deleted but those of the escrows.
    private const string CompactionBatchSql = """
        SELECT b.id,
               format('compaction batch %s (run %s, %s rounds of kind %s): what it recorded leaving its accounts sums to %s, and it recorded %s of the %s entries it deleted (%s of them on escrows)',
                      b.id, b.run_id, b.rounds, b.reference_kind, coalesce(c.net, 0), coalesce(c.entries, 0), b.entries, b.escrow_entries),
               count(*) OVER ()
          FROM ledger.compaction_batch AS b
          LEFT JOIN (SELECT ca.batch_id, sum(ca.credited - ca.debited) AS net, sum(ca.entries) AS entries
                       FROM ledger.compaction_account AS ca
                      GROUP BY ca.batch_id) AS c ON c.batch_id = b.id
         WHERE coalesce(c.net, 0) <> 0 OR coalesce(c.entries, 0) + b.escrow_entries <> b.entries
         ORDER BY b.id
         LIMIT $1
        """;

    // The statistics of every rolled-up day whose rounds are all still there (it began after the newest round any batch
    // removed) are what those rounds come to, row for row — compared as whole rows (to_jsonb), so a column added to
    // report.player_day and report.round_contributions together needs nothing here. And every rolled-up day, compacted or
    // not, holds the rows it said it wrote. The subject is the player (null for a day's count).
    private const string StatisticsRowsSql = """
        WITH reach AS (SELECT coalesce(max(b.ended_until), '-infinity'::timestamptz) AS until FROM ledger.compaction_batch AS b),
        days AS (SELECT d.business_day, d.day_from, d.day_until FROM report.rollup_day AS d, reach WHERE d.day_from > reach.until),
        stored AS (SELECT p.* FROM report.player_day AS p JOIN days AS d ON d.business_day = p.business_day),
        expected AS (SELECT d.business_day, c.*
                       FROM days AS d
                      CROSS JOIN LATERAL report.round_contributions(d.day_from, d.day_until) AS c)
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (
            SELECT coalesce(s.player_id, x.player_id) AS subject,
                   format('statistics of player %s, game %s, day %s: stored %s, its rounds come to %s',
                          coalesce(s.player_id, x.player_id), coalesce(s.game_id, x.game_id), coalesce(s.business_day, x.business_day),
                          coalesce((to_jsonb(s) - 'player_id' - 'game_id' - 'business_day')::text, 'nothing'),
                          coalesce((to_jsonb(x) - 'player_id' - 'game_id' - 'business_day')::text, 'nothing')) AS detail
              FROM stored AS s
              FULL JOIN expected AS x
                ON (x.business_day, x.player_id, x.game_id) = (s.business_day, s.player_id, s.game_id)
             WHERE to_jsonb(s) IS DISTINCT FROM to_jsonb(x)
            UNION ALL
            SELECT NULL::bigint,
                   format('statistics of day %s: the roll-up wrote %s rows, report.player_day holds %s', d.business_day, d.positions, coalesce(n.rows, 0))
              FROM report.rollup_day AS d
              LEFT JOIN (SELECT p.business_day, count(*) AS rows FROM report.player_day AS p GROUP BY p.business_day) AS n
                     ON n.business_day = d.business_day
             WHERE d.positions <> coalesce(n.rows, 0)
               ) AS v
         ORDER BY v.subject NULLS FIRST
         LIMIT $1
        """;

    // "Lifetime = statistics + raw rows", against the ledger itself, per player and game (§7.2, N3): what the compactions
    // recorded leaving and reaching a player's MAIN account for a game is exactly the statistics of that game, less what the
    // rounds still there among those counted come to — the main account was debited `staked` and credited
    // `staked + won − lost` by every round.
    private static readonly string StatisticsLedgerSql = $$"""
        WITH h AS (SELECT coalesce(x.rolled_up_until, '-infinity'::timestamptz) AS until FROM report.horizon() AS x),
        compacted AS (
            SELECT a.owner_id AS player_id, ca.game_id, sum(ca.debited) AS debited, sum(ca.credited) AS credited
              FROM ledger.compaction_account AS ca
              JOIN ledger.account AS a ON a.id = ca.account_id AND a.kind = {{(short)AccountKind.PlayerMain}}
             GROUP BY a.owner_id, ca.game_id),
        counted AS (
            SELECT p.player_id, p.game_id, sum(p.staked) AS staked, sum(p.staked + p.won - p.lost) AS returned
              FROM report.player_day AS p
             GROUP BY p.player_id, p.game_id),
        still AS (
            SELECT x.player_id, x.game_id, sum(x.staked) AS staked, sum(x.staked + x.won - x.lost) AS returned
              FROM h CROSS JOIN LATERAL report.round_positions('-infinity'::timestamptz, h.until) AS x
             GROUP BY x.player_id, x.game_id),
        kept AS (
            SELECT coalesce(s.player_id, r.player_id) AS player_id, coalesce(s.game_id, r.game_id) AS game_id,
                   coalesce(s.staked, 0) - coalesce(r.staked, 0) AS staked, coalesce(s.returned, 0) - coalesce(r.returned, 0) AS returned
              FROM counted AS s
              FULL JOIN still AS r ON (r.player_id, r.game_id) = (s.player_id, s.game_id)),
        compared AS (
            SELECT coalesce(k.player_id, c.player_id) AS player_id, coalesce(k.game_id, c.game_id) AS game_id,
                   coalesce(k.staked, 0) AS staked, coalesce(k.returned, 0) AS returned,
                   coalesce(c.debited, 0) AS debited, coalesce(c.credited, 0) AS credited
              FROM kept AS k
              FULL JOIN compacted AS c ON (c.player_id, c.game_id) = (k.player_id, k.game_id))
        SELECT x.player_id,
               format('player %s, game %s: the statistics of its compacted rounds say %s staked and %s returned, the compactions recorded %s debited from and %s credited to its main account',
                      x.player_id, x.game_id, x.staked, x.returned, x.debited, x.credited),
               count(*) OVER ()
          FROM compared AS x
         WHERE x.staked <> x.debited OR x.returned <> x.credited
         ORDER BY x.player_id, x.game_id
         LIMIT $1
        """;

    // A ledger transaction of a Tài Xỉu or Sicbo round that does not exist (card rounds: CardRoundTransactionsSql), and an
    // escrow account of one that holds money or has an entry: a round goes with all of them, so what is left behind is a
    // write that came after it. An EMPTY escrow of such a round, never written, is no fault: a bet batch sent again after
    // its round was compacted opens the round's escrow before its transaction is refused (TaiXiuRoundStore,
    // SicboRoundStore) — no money moved; it is told as a notice (OrphanEscrowNoticeSql) and the next compaction sweeps it
    // (ledger.sweep_orphan_escrows).
    private static readonly string RoundOrphansSql = $$"""
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (
            SELECT t.reference_id AS subject,
                   format('ledger transaction %s (kind %s) refers to %s round %s, which does not exist',
                          t.id, t.kind, CASE t.reference_kind WHEN {{LedgerReferenceKind.GameRound}} THEN 'Tài Xỉu' WHEN {{LedgerReferenceKind.BauCuaRound}} THEN 'Bầu Cua' WHEN {{LedgerReferenceKind.XocDiaRound}} THEN 'Xóc Đĩa' WHEN {{LedgerReferenceKind.RongHoRound}} THEN 'Rồng Hổ' WHEN {{LedgerReferenceKind.LoDeDraw}} THEN 'Lô Đề' WHEN {{LedgerReferenceKind.BaccaratRound}} THEN 'Baccarat' WHEN {{LedgerReferenceKind.SlotSpin}} THEN 'Mini Slot' WHEN {{LedgerReferenceKind.TrenDuoiSession}} THEN 'Trên Dưới' WHEN {{LedgerReferenceKind.RouletteRound}} THEN 'Roulette' WHEN {{LedgerReferenceKind.AviatorRound}} THEN 'Aviator' WHEN {{LedgerReferenceKind.SunRongRound}} THEN 'Sun Rồng' WHEN {{LedgerReferenceKind.BlackjackRound}} THEN 'Blackjack' WHEN {{LedgerReferenceKind.SlotGamble}} THEN 'X2' WHEN {{LedgerReferenceKind.KenoRound}} THEN 'Keno' WHEN {{LedgerReferenceKind.XengRound}} THEN 'Xèng' WHEN {{LedgerReferenceKind.QilinRound}} THEN 'Kỳ Lân' WHEN {{LedgerReferenceKind.XiDachRound}} THEN 'Xì Dách' WHEN {{LedgerReferenceKind.Cc30SlotSession}} THEN 'cc30 slot' WHEN {{LedgerReferenceKind.ChanRound}} THEN 'Chắn' WHEN {{LedgerReferenceKind.BanCaSession}} THEN 'Bắn Cá' WHEN {{LedgerReferenceKind.LiveRound}} THEN 'Live' ELSE 'Sicbo' END, t.reference_id) AS detail
              FROM ledger.transaction AS t
             WHERE (t.reference_kind = {{LedgerReferenceKind.GameRound}} AND NOT EXISTS (SELECT 1 FROM game.round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.SicboRound}} AND NOT EXISTS (SELECT 1 FROM game.sicbo_round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.BauCuaRound}} AND NOT EXISTS (SELECT 1 FROM game.baucua_round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.XocDiaRound}} AND NOT EXISTS (SELECT 1 FROM game.xocdia_round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.RongHoRound}} AND NOT EXISTS (SELECT 1 FROM game.rongho_round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.LoDeDraw}} AND NOT EXISTS (SELECT 1 FROM game.lode_draw AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.BaccaratRound}} AND NOT EXISTS (SELECT 1 FROM game.baccarat_round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.SlotSpin}} AND NOT EXISTS (SELECT 1 FROM game.slot_spin AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.TrenDuoiSession}} AND NOT EXISTS (SELECT 1 FROM game.trenduoi_session AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.RouletteRound}} AND NOT EXISTS (SELECT 1 FROM game.roulette_round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.AviatorRound}} AND NOT EXISTS (SELECT 1 FROM game.aviator_round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.SunRongRound}} AND NOT EXISTS (SELECT 1 FROM game.sunrong_round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.BlackjackRound}} AND NOT EXISTS (SELECT 1 FROM game.blackjack_round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.XengRound}} AND NOT EXISTS (SELECT 1 FROM game.xeng_round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.KenoRound}} AND NOT EXISTS (SELECT 1 FROM game.keno_round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.XiDachRound}} AND NOT EXISTS (SELECT 1 FROM game.xidach_round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.SlotGamble}} AND NOT EXISTS (SELECT 1 FROM game.slot_gamble AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.QilinRound}} AND NOT EXISTS (SELECT 1 FROM game.qilin_round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.Cc30SlotSession}} AND NOT EXISTS (SELECT 1 FROM game.cc30_slot_session AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.ChanRound}} AND NOT EXISTS (SELECT 1 FROM game.chan_round AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.BanCaSession}} AND NOT EXISTS (SELECT 1 FROM game.banca_session AS r WHERE r.id = t.reference_id))
                OR (t.reference_kind = {{LedgerReferenceKind.LiveRound}} AND NOT EXISTS (SELECT 1 FROM game.live_bet_round AS r WHERE r.id = t.reference_id))
            UNION ALL
            SELECT t.reference_id,
                   format('ledger transaction %s (kind %s) refers to Cờ Úp round %s, which does not exist', t.id, t.kind, t.reference_id)
              FROM ledger.transaction AS t
             WHERE t.reference_kind = {{LedgerReferenceKind.CoUpRound}} AND NOT EXISTS (SELECT 1 FROM game.coup_round AS r WHERE r.id = t.reference_id)
            UNION ALL
            SELECT a.owner_id,
                   format('escrow account %s (kind %s, balance %s, %s entries) belongs to round %s, which does not exist',
                          a.id, a.kind, a.balance, a.entry_seq, a.owner_id)
              FROM ledger.account AS a
             WHERE ((a.kind = {{(short)AccountKind.RoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.SicboRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.sicbo_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.BauCuaRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.baucua_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.XocDiaRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.xocdia_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.RongHoRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.rongho_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.LoDeDrawEscrow}} AND NOT EXISTS (SELECT 1 FROM game.lode_draw AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.BaccaratRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.baccarat_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.TrenDuoiSessionEscrow}} AND NOT EXISTS (SELECT 1 FROM game.trenduoi_session AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.RouletteRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.roulette_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.AviatorRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.aviator_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.SunRongRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.sunrong_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.KenoRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.keno_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.BlackjackRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.blackjack_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.XengRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.xeng_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.SlotGambleEscrow}} AND NOT EXISTS (SELECT 1 FROM game.slot_gamble AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.QilinRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.qilin_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.XiDachRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.xidach_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.ChanRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.chan_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.CoUpRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.coup_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.LiveRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.live_bet_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.BanCaSessionEscrow}} AND NOT EXISTS (SELECT 1 FROM game.banca_session AS r WHERE r.id = a.owner_id)))
               AND (a.balance <> 0 OR a.entry_seq <> 0 OR EXISTS (SELECT 1 FROM ledger.entry AS e WHERE e.account_id = a.id))
               ) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // An empty escrow, never written, of a Tài Xỉu or Sicbo round that no longer exists (see RoundOrphansSql): a notice —
    // a request was sent again after its round was compacted, and moved nothing. A Bắn Cá session's is the escrow a refused buy-in
    // opened before its transaction (BanCaSessionStore.OpenAsync): the session never existed. (round, what to say)
    private static readonly string OrphanEscrowNoticeSql = $$"""
        SELECT a.owner_id,
               CASE WHEN a.kind = {{(short)AccountKind.BanCaSessionEscrow}}
                    THEN format('escrow account %s (kind %s) of Bắn Cá session %s, whose buy-in was refused, is empty, never written: the next ledger-compact sweeps it',
                                a.id, a.kind, a.owner_id)
                    ELSE format('escrow account %s (kind %s) of round %s, which was compacted, was opened again by a request sent after it — empty, never written: the next ledger-compact sweeps it',
                                a.id, a.kind, a.owner_id)
               END
          FROM ledger.account AS a
         WHERE ((a.kind = {{(short)AccountKind.RoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.round AS r WHERE r.id = a.owner_id))
                OR (a.kind = {{(short)AccountKind.SicboRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.sicbo_round AS r WHERE r.id = a.owner_id))
                OR (a.kind = {{(short)AccountKind.BauCuaRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.baucua_round AS r WHERE r.id = a.owner_id))
                OR (a.kind = {{(short)AccountKind.XocDiaRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.xocdia_round AS r WHERE r.id = a.owner_id))
                OR (a.kind = {{(short)AccountKind.RongHoRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.rongho_round AS r WHERE r.id = a.owner_id))
                OR (a.kind = {{(short)AccountKind.LoDeDrawEscrow}} AND NOT EXISTS (SELECT 1 FROM game.lode_draw AS r WHERE r.id = a.owner_id))
                OR (a.kind = {{(short)AccountKind.BaccaratRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.baccarat_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.TrenDuoiSessionEscrow}} AND NOT EXISTS (SELECT 1 FROM game.trenduoi_session AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.RouletteRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.roulette_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.AviatorRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.aviator_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.SunRongRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.sunrong_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.KenoRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.keno_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.BlackjackRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.blackjack_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.XengRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.xeng_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.SlotGambleEscrow}} AND NOT EXISTS (SELECT 1 FROM game.slot_gamble AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.QilinRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.qilin_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.XiDachRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.xidach_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.ChanRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.chan_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.CoUpRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.coup_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.LiveRoundEscrow}} AND NOT EXISTS (SELECT 1 FROM game.live_bet_round AS r WHERE r.id = a.owner_id))
                    OR (a.kind = {{(short)AccountKind.BanCaSessionEscrow}} AND NOT EXISTS (SELECT 1 FROM game.banca_session AS r WHERE r.id = a.owner_id)))
           AND a.balance = 0 AND a.entry_seq = 0 AND NOT EXISTS (SELECT 1 FROM ledger.entry AS e WHERE e.account_id = a.id)
         ORDER BY a.id
         LIMIT $1
        """;

    // The horizon is what it says: the rolled-up days follow one another without a gap; no run compacted past the
    // statistics; and below the newest finished run's limit no round is left that it was due to compact — one with a
    // newer round of its game that ended before that limit too (ledger.overdue_rounds). The newest round of a game is
    // kept; a game that opens a round again after a month makes its kept round compactable, for the NEXT run.
    private const string CompactionHorizonSql = """
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (
            SELECT NULL::bigint AS subject,
                   format('roll-up day %s [%s, %s) does not follow day %s, which ends at %s', d.business_day, d.day_from, d.day_until, d.previous_day, d.previous_until) AS detail
              FROM (SELECT x.business_day, x.day_from, x.day_until,
                           lag(x.business_day) OVER (ORDER BY x.business_day) AS previous_day,
                           lag(x.day_until) OVER (ORDER BY x.business_day) AS previous_until
                      FROM report.rollup_day AS x) AS d
             WHERE d.previous_day IS NOT NULL AND (d.business_day <> d.previous_day + 1 OR d.day_from <> d.previous_until)
            UNION ALL
            SELECT r.id,
                   format('compaction run %s compacted until %s, past the statistics horizon %s', r.id, r.compacted_until, h.rolled_up_until)
              FROM ledger.compaction_run AS r, report.horizon() AS h
             WHERE r.compacted_until > coalesce(h.rolled_up_until, '-infinity'::timestamptz)
            UNION ALL
            SELECT c.round_id,
                   format('round %s (kind %s) ended at %s, before the compaction horizon %s, and a newer round of its game ended before it too: it is still there',
                          c.round_id, c.reference_kind, c.ended_at, h.compacted_until)
              FROM report.horizon() AS h
             CROSS JOIN LATERAL ledger.overdue_rounds(h.compacted_until) AS c
             WHERE h.compacted_until IS NOT NULL
               ) AS v
         ORDER BY v.subject NULLS FIRST
         LIMIT $1
        """;
}
