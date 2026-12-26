-- V810: the virtual tables of Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 (docs/cong/THIET-KE-LIVE-DOI-B.md §4 L4;
-- docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the bot settings on the newest, as V802 (its number reckoned when it runs, never
-- written): every game of the standing version (the newest not cancelled, pending or in force) copied as it is, but two, and the two games'
-- rows added.
--
-- Their rows — display only, no money, no row (LiveGenerationBGuests) — are those of the C5 dealer tables (V441: 320 to 327): 200 guests at the
-- evening peak, 15 minutes each, by the shared day, no seat; 90 % of them betting a round; an audience peak of 100 (CrowdDay.SeedPeak has both);
-- chat on at 1,200 lines an hour, talking whether watched or not; a tip every 12 s to half as much again, 24 a minute at most. No racer and no
-- top (the pages have none), no icon (nor an emotion of their own), no history_lines.
--
-- Games 305 and 306 — Sunwin's own live tables, which this repository's game host does not host — keep their rows and racers with no seat and no
-- guest: their names held nothing anyone saw, and they held more than twice what the two games take (on V441's seed 1,517 names of the turn's
-- against 533), so the share only falls. The names of every game after 305 move once, over 20 minutes (CrowdNames orders the places by gid): display
-- only. The sum is reckoned here as the hosts do (CrowdUses.Share: Size × 20 ÷ stay minutes names, out of the reserve less the big names, 10 ‰),
-- and a version over CrowdUses.MostPlaced (0.5) stops the migration — no version made, nothing changed — rather than one every host refuses whole.
--
-- A standing version that has a row for either already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V810: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id IN (2305, 2306)) THEN
        RAISE NOTICE 'V810: the standing bot settings version % has a row for game 2305 or 2306 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows with 305's and 306's places emptied, and the two games' (200 for 15 minutes each).
    SELECT (coalesce(sum(CASE WHEN g.game_id IN (305, 306) THEN 0
                              ELSE g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay END), 0)
            + 2 * 200 * 20 / 15.0) / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V810: with games 2305 and 2306 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 2305, 2306: live tables of the gen-B portals; 305 and 306 emptied (V810)');

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible,
           CASE WHEN g.game_id IN (305, 306) THEN 0 ELSE g.seats_size END, g.seats_stay,
           CASE WHEN g.game_id IN (305, 306) THEN 0 ELSE g.guests_size END, g.guests_stay,
           g.day_permille, g.racers,
           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, true, 0, 20, 200, 15,
           ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 0,
           NULL, 90, 100, true, 1200, NULL, true, NULL, 12, 24, NULL, NULL, NULL
      FROM (VALUES (2305::smallint), (2306::smallint)) AS g (game_id);
END
$$;
