-- V1006: Sicbo Dragon 2407's guests and their chat (ticket 37 of đợt 4; docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §8). A NEW version of
-- the bot settings on the newest, as V981 made one (its number reckoned when it runs, never written): every game of the standing version
-- (the newest not cancelled, pending or in force) copied as it is, but Sicbo 407, and game 2407's row added.
--
-- Game 2407's row — display only, no money, no row (every Sicbo bot is the owner's "Ảo toàn bộ" of 2026-10-13): the family's measured crowd,
-- moved from 407 to the version this line plays. 13 seat names for 5.5 minutes (the table seats the seven richest of them, SicboRoom.SeatCount)
-- and 90 standing guests for 5, scaled by the shared day; 92 % of them betting a round; an audience peak of 100 (CrowdDay.SeedPeak has 2407),
-- which is also the scale the lobby's row draws its bar by (min(seated ÷ 100, 0.95), RoomItem3998.js:38-72); chat on at 600 lines an hour,
-- 20 ‰ icons, talking whether watched or not, the last 40 lines kept for a page that comes back (the family's); no tips; 20 racers of its top
-- a day, its leader ending at 60 to 200 million — a fifth of 407's 300 million to a billion, as its gate ceilings are a fifth of 407's.
--
-- Game 407 — the Sunwin Sicbo Tài Phú, whose switch no portal of this line opens (docs/cong/README.md §5; ticket 26 deletes its code) — keeps
-- its row with no seat and no guest: its names hold nothing anyone sees, and 2407's place is exactly the one it gives back (13 × 20 ÷ 5.5 +
-- 90 × 20 ÷ 5 = 407.3 names of the 24,750 that are not the big ones, 0.0165 of them, before as after). The names of every game after 407 move
-- once, over 20 minutes (CrowdNames orders the places by gid): display only. The sum is reckoned here as the hosts do (CrowdUses.Share:
-- Size × 20 ÷ stay minutes names, out of the reserve less the big names, 10 ‰; hidden games count as well) and a version over
-- CrowdUses.MostPlaced (0.5) stops the migration — no version made, nothing changed — rather than one every host refuses whole.
--
-- A standing version that has a row for 2407 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V1006: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 2407) THEN
        RAISE NOTICE 'V1006: the standing bot settings version % has a row for game 2407 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows with 407's place emptied, and 2407's (13 for 5.5 minutes, 90 for 5).
    SELECT (coalesce(sum(CASE WHEN g.game_id = 407 THEN 0
                              ELSE g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay END), 0)
            + 13 * 20 / 5.5 + 90 * 20 / 5.0) / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V1006: with game 2407 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 2407: Sicbo Dragon table; 407 emptied (V1006)');

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible,
           CASE WHEN g.game_id = 407 THEN 0 ELSE g.seats_size END, g.seats_stay,
           CASE WHEN g.game_id = 407 THEN 0 ELSE g.guests_size END, g.guests_stay,
           g.day_permille, g.racers,
           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    VALUES (newest + 1, 2407, true, 13, 5.5, 90, 5,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
            NULL, 92, 100, true, 600, 20, true, 40, NULL, NULL, true, 60000000, 200000000);
END
$$;
