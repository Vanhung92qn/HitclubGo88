-- V1041: Baccarat Classic 2420's guests and their chat (ticket 43 of đợt 4; docs/cong/go88/HOP-DONG-BACCARAT-3997.md §11). A NEW version of
-- the bot settings on the newest, as V1006 made one for Sicbo Dragon (its number reckoned when it runs, never written): every game of the
-- standing version (the newest not cancelled) copied as it is, but Baccarat Kim Tài 420, and game 2420's row added.
--
-- Game 2420's row — display only, no money, no row of its own (every Baccarat bot is the owner's "Ảo toàn bộ" of 2026-10-13): the family's
-- measured crowd, moved from 420 to the version this line plays. 11 seat names for 5.5 minutes (the table seats the SIX richest of them,
-- BaccaratRoom's seat count for this version — Kim Tài draws seven, Classic six, ConfigBacarat.js:42 MAX_SEAT) and 90 standing guests for 5,
-- scaled by the shared day; 92 % of them betting a round; chat on at 600 lines an hour, 20 ‰ icons, talking whether watched or not, the last
-- 40 lines kept for a page that comes back (the family's); no tips; 20 racers of its top a day, its leader ending at 60 to 200 million — a
-- fifth of 420's 300 million to a billion, as its gate ceilings are a fifth of 420's (200M/60M against Kim Tài's 1 tỷ/120M).
--
-- An audience peak of 100, not 420's 1,000 (CrowdDay.SeedPeak has 2420): the same as its sibling on this line's cc30 socket, Sicbo Dragon
-- 2407 (V1006). The count the table shows is this peak plus the people on it (BaccaratNarrator.PlayerCount, the join frame's cps), while the
-- player-list popup counts only the names it can actually page through (BaccaratRest.TablePlayers) — a peak of 1,000 beside a list of 96 is a
-- number the player can check and find wrong, so this version keeps the smaller one.
--
-- Game 420 — Sunwin's Baccarat Kim Tài, whose switch no portal of this line opens (docs/cong/README.md §5) — keeps its row with no seat and no
-- guest: its names hold nothing anyone sees, and 2420 takes less of the pool than 420 gives back (11 × 20 ÷ 5.5 + 90 × 20 ÷ 5 = 400.0 names
-- against 420's 13 × 20 ÷ 5.5 + 90 × 20 ÷ 5 = 407.3, of the 24,750 that are not the big ones: 0.01616 against 0.01646). The names of every game
-- after 420 move once, over 20 minutes (CrowdNames orders the places by gid): display only. The sum is reckoned here as the hosts do
-- (CrowdUses.Share: Size × 20 ÷ stay minutes names, out of the reserve less the big names, 10 ‰; hidden games count as well) and a version over
-- CrowdUses.MostPlaced (0.5) stops the migration — no version made, nothing changed — rather than one every host refuses whole.
--
-- A standing version that has a row for 2420 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V1041: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 2420) THEN
        RAISE NOTICE 'V1041: the standing bot settings version % has a row for game 2420 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows with 420's place emptied, and 2420's (11 for 5.5 minutes, 90 for 5).
    SELECT (coalesce(sum(CASE WHEN g.game_id = 420 THEN 0
                              ELSE g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay END), 0)
            + 11 * 20 / 5.5 + 90 * 20 / 5.0) / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V1041: with game 2420 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 2420: Baccarat Classic table; 420 emptied (V1041)');

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible,
           CASE WHEN g.game_id = 420 THEN 0 ELSE g.seats_size END, g.seats_stay,
           CASE WHEN g.game_id = 420 THEN 0 ELSE g.guests_size END, g.guests_stay,
           g.day_permille, g.racers,
           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    VALUES (newest + 1, 2420, true, 11, 5.5, 90, 5,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
            NULL, 92, 100, true, 600, 20, true, 40, NULL, NULL, true, 60000000, 200000000);
END
$$;
