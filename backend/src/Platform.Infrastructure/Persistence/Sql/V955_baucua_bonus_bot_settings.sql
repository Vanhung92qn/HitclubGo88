-- V955 (stamp 20261228170000): Bầu Cua Bonus 3012's guests and their chat (the owner's ticket of 2026-12-27;
-- docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §4.1). A NEW version of the bot settings on the newest, as V981 made one (its number reckoned
-- when it runs, never written): every game of the standing version (the newest not cancelled, pending or in force) copied as it is, and game
-- 3012's row given its table.
--
-- 🔴 3012 HAS a row already — V995 gave every generation-B ranking its virtual people, 3012's among them (20 racers, a top of 50 to 200
-- million, no seat and no guest). This fills that row in, and leaves its racers and its top exactly as they stand: the board is chat 13's,
-- not this ticket's. A database whose standing version has no row for 3012 at all (V995 kept it, or an admin saved over it) gets one, with
-- no racer and no top.
--
-- Game 3012's table — display only, no money, no row: 14 seat names for 14 minutes (the client seats the richest of everybody the table
-- lists) and 120 standing guests at the peak for 10, scaled by the day its row carries — about 134 people at 21–22h, 48 in the small hours,
-- the same place Bầu Cua 2012 takes (0.0105 of the names); 57 % of them betting a round (the live table's, BauCuaLiveShape.BetChance); an
-- audience peak of 100 (CrowdDay.SeedPeak has 3012: the table's count is its guests'); chat on at 300 lines an hour, 20 ‰ icons, talking
-- whether watched or not, the last 20 lines kept for a zone that comes back (the client's cH).
--
-- The names of every game after 3012 move once, over 20 minutes (CrowdNames orders the places by gid): display only. The sum is reckoned as
-- the hosts do (CrowdUses.Share: Size × 20 ÷ stay minutes names, out of the reserve less the big names, 10 ‰; hidden games count as well),
-- and a version over CrowdUses.MostPlaced stops the migration — no version made, nothing changed — rather than one every host refuses.
--
-- A standing version whose 3012 already seats or stands anybody: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after
-- it runs.
DO $$
DECLARE
    newest   bigint;
    standing bigint;
    standing_reserve bigint;
    placed   numeric;
BEGIN
    SELECT max(version) INTO newest FROM game.bot_settings_version;
    SELECT max(s.version) INTO standing
      FROM game.bot_settings_version AS s
     WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel AS c WHERE c.version = s.version);
    IF standing IS NULL THEN
        RAISE NOTICE 'V955: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 3012 AND seats_size + guests_size > 0) THEN
        RAISE NOTICE 'V955: the standing bot settings version % gives game 3012 a table already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows but 3012's, and 3012's (14 for 14 minutes, 120 for 10).
    SELECT (coalesce(sum(CASE WHEN g.game_id = 3012 THEN 0
                              ELSE g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay END), 0)
            + 14 * 20 / 14.0 + 120 * 20 / 10.0) / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V955: with game 3012 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 3012: Bầu Cua Bonus table (V955)');

    -- Every game as it stands, 3012 with its table: its day, its racers and its top are the standing row's.
    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id,
           CASE WHEN g.game_id = 3012 THEN true ELSE g.visible END,
           CASE WHEN g.game_id = 3012 THEN 14 ELSE g.seats_size END,
           CASE WHEN g.game_id = 3012 THEN 14 ELSE g.seats_stay END,
           CASE WHEN g.game_id = 3012 THEN 120 ELSE g.guests_size END,
           CASE WHEN g.game_id = 3012 THEN 10 ELSE g.guests_stay END,
           g.day_permille, g.racers,
           g.per_desk_most,
           CASE WHEN g.game_id = 3012 THEN 57 ELSE g.bet_percent END,
           CASE WHEN g.game_id = 3012 THEN 100 ELSE g.audience_peak END,
           CASE WHEN g.game_id = 3012 THEN true ELSE g.chat_on END,
           CASE WHEN g.game_id = 3012 THEN 300 ELSE g.chat_per_hour END,
           CASE WHEN g.game_id = 3012 THEN 20 ELSE g.icon_permille END,
           CASE WHEN g.game_id = 3012 THEN true ELSE g.talk_unwatched END,
           CASE WHEN g.game_id = 3012 THEN 20 ELSE g.history_lines END,
           g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;

    -- A standing version with no row for 3012 at all: one of its own, with no racer and no top.
    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, 3012, true, 14, 14, 120, 10,
           ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 0,
           NULL, 57, 100, true, 300, 20, true, 20, NULL, NULL, false, NULL, NULL
     WHERE NOT EXISTS (SELECT 1 FROM game.bot_game_settings AS g WHERE g.version = standing AND g.game_id = 3012);
END
$$;
