using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// The games' switches (docs/THIET-KE-P5.md §4.14): a game with a lease and no switch, and — a notice, not a violation — a game left
/// closed by its switch (<see cref="ClosedSwitchNotice"/>).
/// </summary>
public sealed class GameSwitchesReconciliation : IReconciliationCheckSet, IReconciliationNoticeSet
{
    /// <inheritdoc/>
    public string Name => "GameSwitches";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = ReconciliationClaims.None;

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.GameHasItsSwitch, GameSwitchMissingSql),
    ];

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationNoticeStep> Notices { get; } =
    [
        new SqlNotice(nameof(ClosedSwitchSql), ClosedSwitchSql),
    ];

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
    // Cờ Úp's rounds (V330) are rows of game.coup_round. Keno 2415's (V690) of game.keno_twenty_of_eighty_round. Bát Môn's (V750) of
    // game.batmon_round. Tam Hoa's (V790) of game.tamhoa_round. Number Game 609's (V900) of game.number_game_round. Hắc Hồng's (V920) of
    // game.hachong_round. Cò Quay Nga's (V930) of game.russianroulette_round. Long Tu's (V940) of game.longtu_round.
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
                OR EXISTS (SELECT 1 FROM game.keno_twenty_of_eighty_round AS kte WHERE kte.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.batmon_round AS bm WHERE bm.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.number_game_round AS ng WHERE ng.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.tamhoa_round AS th WHERE th.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.hachong_round AS hh WHERE hh.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.russianroulette_round AS rr WHERE rr.game_id = s.game_id)
                OR EXISTS (SELECT 1 FROM game.longtu_round AS lt WHERE lt.game_id = s.game_id)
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
}
