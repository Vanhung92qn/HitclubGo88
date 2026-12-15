namespace Platform.Infrastructure.Reconciliation;

// The slot games' daily summary (docs/THIET-KE-ADMIN-SLOT.md §6, V472): a report kept for good once the compaction took a day's spins and
// sessions. While a built day is still raw — its start at or after the compaction's horizon, and after every batch of the slots' kinds — it
// must hold exactly what its raw rows add up to: counted here with this check's own SQL, never with the builder's functions (a fault in
// those would otherwise agree with itself). The batches count since V557: a run that stopped after the slots (ended partly, or killed)
// leaves no horizon, but its batches went — and with them rows of a day the horizon still calls raw.
// A day is held to it once nothing of it moved after its build (its cc30 sessions all stepped, its gambles all ended, five minutes before):
// the worker builds a moved day again at its next hourly tick (SlotDayBuilder).
public sealed class SlotDayReconciliation : IReconciliationCheckSet, IReconciliationNoticeSet
{
    /// <inheritdoc/>
    public string Name => "SlotDay";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = ReconciliationClaims.None;

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.SlotDayMatchesItsRawRows, SlotDaySql),
    ];

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationNoticeStep> Notices { get; } =
    [
        new SqlNotice(nameof(SlotDayMissingNoticeSql), SlotDayMissingNoticeSql),
    ];

    // A built raw day's rows, key by key, against its spins, sessions and gambles: what was played, put in, paid, popped.
    private static readonly string SlotDaySql = """
        WITH horizon AS (
            SELECT coalesce(max(r.compacted_until), '-infinity'::timestamptz) AS compacted,
                   -- A row of a day went with a batch of the slots' kinds if it ended at or before the batch's ended_until (a spin
                   -- when it was spun, a gamble when it ended, a cc30 session when it finished: never before its day starts).
                   coalesce((SELECT max(x.ended_until) FROM ledger.compaction_batch AS x WHERE x.reference_kind IN (15, 19, 25)),
                            '-infinity'::timestamptz) AS reached
              FROM ledger.compaction_run AS r
        ),
        builds AS (
            SELECT b.business_day, b.day_from, b.day_until
              FROM report.slot_day_build AS b
             CROSS JOIN horizon AS h
             WHERE b.day_from >= h.compacted AND b.day_from > h.reached
               AND NOT EXISTS (SELECT 1 FROM game.cc30_slot_session AS s
                                WHERE s.business_day = b.business_day AND s.stepped_at >= b.built_at - interval '5 minutes')
               AND NOT EXISTS (SELECT 1 FROM game.slot_gamble AS g
                                WHERE g.ended_at >= b.day_from AND g.ended_at < b.day_until AND g.ended_at >= b.built_at - interval '5 minutes')
        ),
        counted AS (
            SELECT b.business_day, s.game_id, s.stake AS level, 0::smallint AS extra_level, p.kind = 2 AS bot, s.outcome_from AS source,
                   count(*) AS plays, sum(CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END) AS bet,
                   sum(s.won + s.bonus_won + s.jackpot_won) AS paid, sum(s.jackpot_won) AS popped
              FROM builds AS b
              JOIN game.slot_spin AS s ON s.created_at >= b.day_from AND s.created_at < b.day_until
              JOIN identity.player AS p ON p.id = s.player_id
             GROUP BY b.business_day, s.game_id, s.stake, p.kind = 2, s.outcome_from
            UNION ALL
            SELECT b.business_day, s.game_id, s.bet_level, s.extra_level, p.kind = 2, s.outcome_from,
                   count(*), sum(s.total_bet), sum(s.won), sum(t.popped)
              FROM builds AS b
              JOIN game.cc30_slot_session AS s ON s.business_day = b.business_day
              JOIN identity.player AS p ON p.id = s.player_id
             CROSS JOIN LATERAL (SELECT coalesce(sum(st.jackpot_won + st.boost), 0) AS popped
                                   FROM game.cc30_slot_step AS st
                                  WHERE st.session_id = s.id AND st.jackpot_tier IS NOT NULL) AS t
             GROUP BY b.business_day, s.game_id, s.bet_level, s.extra_level, p.kind = 2, s.outcome_from
        ),
        stored AS (
            SELECT d.business_day, d.game_id, d.level, d.extra_level, d.bot, d.source, d.plays, d.bet, d.paid, d.popped
              FROM report.slot_day AS d
              JOIN builds AS b ON b.business_day = d.business_day
        ),
        gambled AS (
            SELECT b.business_day, g.game_id, p.kind = 2 AS bot, count(*) AS gambles, sum(g.base) AS staked,
                   sum(CASE WHEN g.status = 3 THEN g.credit ELSE 0 END) AS paid
              FROM builds AS b
              JOIN game.slot_gamble AS g ON g.status <> 2 AND g.ended_at >= b.day_from AND g.ended_at < b.day_until
              JOIN identity.player AS p ON p.id = g.player_id
             GROUP BY b.business_day, g.game_id, p.kind = 2
        ),
        gambles_stored AS (
            SELECT d.business_day, d.game_id, d.bot, d.gambles, d.gamble_staked AS staked, d.gamble_paid AS paid
              FROM report.slot_day_game AS d
              JOIN builds AS b ON b.business_day = d.business_day
             WHERE d.gambles > 0
        ),
        apart AS (
            SELECT coalesce(c.business_day, s.business_day) AS business_day,
                   format('slot day %s, game %s, level %s/%s, %s, source %s: the summary says %s plays, %s in, %s paid, %s popped; its raw rows %s, %s, %s, %s',
                          coalesce(c.business_day, s.business_day), coalesce(c.game_id, s.game_id), coalesce(c.level, s.level),
                          coalesce(c.extra_level, s.extra_level), CASE WHEN coalesce(c.bot, s.bot) THEN 'bots' ELSE 'people' END,
                          coalesce(c.source, s.source), coalesce(s.plays, 0), coalesce(s.bet, 0), coalesce(s.paid, 0), coalesce(s.popped, 0),
                          coalesce(c.plays, 0), coalesce(c.bet, 0), coalesce(c.paid, 0), coalesce(c.popped, 0)) AS detail
              FROM counted AS c
              FULL JOIN stored AS s
                ON s.business_day = c.business_day AND s.game_id = c.game_id AND s.level = c.level AND s.extra_level = c.extra_level
               AND s.bot = c.bot AND s.source = c.source
             WHERE (c.plays, c.bet, c.paid, c.popped) IS DISTINCT FROM (s.plays, s.bet, s.paid, s.popped)
            UNION ALL
            SELECT coalesce(c.business_day, s.business_day),
                   format('slot day %s, game %s, %s: the summary says %s gambles ended, %s staked, %s collected; the raw rows %s, %s, %s',
                          coalesce(c.business_day, s.business_day), coalesce(c.game_id, s.game_id),
                          CASE WHEN coalesce(c.bot, s.bot) THEN 'bots' ELSE 'people' END,
                          coalesce(s.gambles, 0), coalesce(s.staked, 0), coalesce(s.paid, 0), coalesce(c.gambles, 0), coalesce(c.staked, 0), coalesce(c.paid, 0))
              FROM gambled AS c
              FULL JOIN gambles_stored AS s ON s.business_day = c.business_day AND s.game_id = c.game_id AND s.bot = c.bot
             WHERE (c.gambles, c.staked, c.paid) IS DISTINCT FROM (s.gambles, s.staked, s.paid)
        )
        SELECT to_char(a.business_day, 'YYYYMMDD')::bigint, a.detail, count(*) OVER ()
          FROM apart AS a
         ORDER BY a.business_day, a.detail
         LIMIT $1
        """;

    // A run of business days compacted before their summary was built: their statistics keep only their net (report.player_day). Told,
    // never a violation: the days before the summary existed, or a worker that was down for weeks. Bounds come from the builds on both
    // sides of the gap (SQL never converts a time zone, CLAUDE.md rule 14).
    private static readonly string SlotDayMissingNoticeSql = """
        WITH horizon AS (
            SELECT greatest(max(r.compacted_until),
                            (SELECT max(x.ended_until) FROM ledger.compaction_batch AS x WHERE x.reference_kind IN (15, 19, 25))) AS compacted
              FROM ledger.compaction_run AS r
        ),
        runs AS (
            SELECT b.business_day, b.day_until, lead(b.business_day) OVER (ORDER BY b.business_day) AS next_day,
                   lead(b.day_from) OVER (ORDER BY b.business_day) AS next_from
              FROM report.slot_day_build AS b
        )
        SELECT to_char(r.business_day, 'YYYYMMDD')::bigint,
               format('slot days after %s and before %s were compacted with no summary built: the admin statistics show their net alone',
                      r.business_day, r.next_day)
          FROM runs AS r
         CROSS JOIN horizon AS h
         WHERE r.next_from > r.day_until AND r.next_from <= h.compacted
         ORDER BY r.business_day
         LIMIT $1
        """;
}
