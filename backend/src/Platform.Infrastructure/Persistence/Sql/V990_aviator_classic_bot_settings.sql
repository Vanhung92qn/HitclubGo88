-- V990: Aviator Classic 2506's virtual table (the owner's of 2026-12-26; docs/cong/go88/HOP-DONG-AVIATOR.md §5.8,
-- docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the bot settings on the newest, as V802 (its number reckoned when it runs, never
-- written): every game of the standing version (the newest not cancelled, pending or in force) copied as it is, but four, and game 2506's
-- row added.
--
-- Game 2506's row — display only, no money, no row: 40 regulars at any hour, 15 minutes each, and 160 more guests at the evening peak, 10
-- minutes each, by the shared day; 60 % of them betting a round (AviatorClassicVirtualPlan); an audience peak of 100
-- (CrowdDay.SeedPeak has 2506); chat on at 900 lines an hour, talking whether watched or not; a day's top of 20 racers led by 20 to 80
-- million (506's). No desk, no icon, no history_lines, no tips.
--
-- Games 303, 506, 507 and 508 — Sunwin's Lô Đề Nhanh, Aviator, Rồng Hổ and Kỳ Lân, which this repository's game host does not host — keep
-- their rows and racers with no seat and no guest: their names held nothing anyone saw. On the seed of 25,000 names 2506's places take
-- 0.0151 of them, less than half of what the four give back, so the share only falls. The names of every game after 303 move once, over 20
-- minutes (CrowdNames orders the places by gid): display only. The sum is reckoned here as the hosts do (CrowdUses.Share: Size × 20 ÷ stay
-- minutes names, out of the reserve less the big names, 10 ‰), and a version over CrowdUses.MostPlaced (0.5) stops the migration — no
-- version made, nothing changed — rather than one every host refuses whole.
--
-- A standing version that has a row for 2506 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V990: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 2506) THEN
        RAISE NOTICE 'V990: the standing bot settings version % has a row for game 2506 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows with the four games' places emptied, and 2506's (40 for 15 minutes, 160 for 10).
    SELECT (coalesce(sum(CASE WHEN g.game_id IN (303, 506, 507, 508) THEN 0
                              ELSE g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay END), 0)
            + 40 * 20 / 15.0 + 160 * 20 / 10.0) / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V990: with game 2506 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 2506: Aviator virtual table; 303, 506, 507, 508 emptied (V990)');

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible,
           CASE WHEN g.game_id IN (303, 506, 507, 508) THEN 0 ELSE g.seats_size END, g.seats_stay,
           CASE WHEN g.game_id IN (303, 506, 507, 508) THEN 0 ELSE g.guests_size END, g.guests_stay,
           g.day_permille, g.racers,
           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    VALUES (newest + 1, 2506, true, 40, 15, 160, 10,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
            NULL, 60, 100, true, 900, NULL, true, NULL, NULL, NULL, true, 20000000, 80000000);
END
$$;
