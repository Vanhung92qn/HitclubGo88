-- V881 (stamp 20261228081000): Đào Vàng 607's virtual people (the lead's ticket of 2026-12-27, chat 33 package 2;
-- docs/cong/go88/HOP-DONG-DAO-VANG.md §9). A NEW version of the bot settings on the newest, as V955 made one (its number reckoned when it
-- runs, never written): every game of the standing version (the newest not cancelled) copied as it is, and game 607's row given its people.
--
-- The game has no table and no seat — one player digs alone. What its names are for is the "who is playing" list (tPI, and the d of cmd
-- 1504): guests of the crowd shown having taken money, drawn minute by minute at the board's own odds (DaoVangVirtualPlan), and the count
-- beside them (tP), which is the audience of the hour. So: no seat (0 names, stay 20 as the column's range demands), 80 standing guests at
-- the peak for 12 minutes — about 89 at 21–22h, 32 in the small hours, 0.0054 of the names, the cheapest place of any game that shows
-- people —, 80 % of them playing a turn in a minute (bet_percent: the game has no round, so its round is a minute), and an audience peak of
-- 100 (CrowdDay.SeedPeak has 607). No chat: nothing on this game's wire carries one, so chat_on and its three friends stay null.
--
-- Its ranking (PopupXepHangGame, contract §10) gets what V995 gave every other generation-B board: 20 racers a business day and a top whose
-- leader is between 20 and 60 million, as Trên Dưới's — the minigame nearest it in what a day pays. Racers count against no place.
--
-- The names of every game after 607 move once, over 20 minutes (CrowdNames orders the places by gid): display only. The sum is reckoned as
-- the hosts do (CrowdUses.Share: Size × 20 ÷ stay minutes names, out of the reserve less the big names, 10 ‰; hidden games count as well),
-- and a version over CrowdUses.MostPlaced stops the migration — no version made, nothing changed — rather than one every host refuses.
--
-- A standing version whose 607 already shows anybody: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V881: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings
                WHERE version = standing AND game_id = 607 AND (seats_size + guests_size > 0 OR racers > 0)) THEN
        RAISE NOTICE 'V881: the standing bot settings version % gives game 607 its people already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows but 607's, and 607's (no seat, 80 guests for 12 minutes).
    SELECT (coalesce(sum(CASE WHEN g.game_id = 607 THEN 0
                              ELSE g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay END), 0)
            + 80 * 20 / 12.0) / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V881: with game 607 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 607: Đào Vàng virtual people (V881)');

    -- Every game as it stands, 607 with its people: its day is the standing row's.
    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id,
           CASE WHEN g.game_id = 607 THEN true ELSE g.visible END,
           CASE WHEN g.game_id = 607 THEN 0 ELSE g.seats_size END,
           CASE WHEN g.game_id = 607 THEN 20 ELSE g.seats_stay END,
           CASE WHEN g.game_id = 607 THEN 80 ELSE g.guests_size END,
           CASE WHEN g.game_id = 607 THEN 12 ELSE g.guests_stay END,
           g.day_permille,
           CASE WHEN g.game_id = 607 THEN 20 ELSE g.racers END,
           g.per_desk_most,
           CASE WHEN g.game_id = 607 THEN 80 ELSE g.bet_percent END,
           CASE WHEN g.game_id = 607 THEN 100 ELSE g.audience_peak END,
           g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched, g.history_lines, g.tip_every_seconds, g.tips_per_minute,
           CASE WHEN g.game_id = 607 THEN true ELSE g.top_on END,
           CASE WHEN g.game_id = 607 THEN 20000000 ELSE g.leader_least END,
           CASE WHEN g.game_id = 607 THEN 60000000 ELSE g.leader_most END
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;

    -- A standing version with no row for 607 at all: one of its own, on the shared day.
    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, 607, true, 0, 20, 80, 12,
           ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
           NULL, 80, 100, NULL, NULL, NULL, NULL, NULL, NULL, NULL, true, 20000000, 60000000
     WHERE NOT EXISTS (SELECT 1 FROM game.bot_game_settings AS g WHERE g.version = standing AND g.game_id = 607);
END
$$;
