-- V985: Bát Môn 601's guests (the owner, 2026-12-26: "bật hũ, bật người chơi ảo"; docs/cong/go88/HOP-DONG-BAT-MON.md §8.5,
-- docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the bot settings on the newest (its number reckoned when it runs, never written): every
-- game of the standing version (the newest not cancelled, pending or in force) copied as it is, but three, and game 601's row added.
--
-- Game 601's row — display only, no money, no row (BatMonVirtualTable): 600 standing guests at the peak, 15 minutes each, scaled by the shared
-- day; no seat; 85 % of them betting a round; an audience peak of 100 (CrowdDay.SeedPeak has 601: the table's count is its guests'); chat on at
-- 720 lines an hour, no icon (the table's chat is words), talking whether watched or not; no history_lines (the cc30 tables' alone), no tips;
-- 20 racers of its top a day, its leader ending at 100 to 500 million (the top's own: read once the game has one).
--
-- Games 404, 415 and 501 — Sunwin's Xèng, Keno and Sun Rồng, which this repository's game host does not host — keep their rows with no seat and
-- no guest, as V802 left 9 and 14: their names held nothing anyone saw. On the seed (V441 … V802, a reserve of 25,000) the seats and guests take
-- 0.4528 of the names before; the three places 0.0430 of it, 601's 0.0323: 0.4422 after, within CrowdUses.MostPlaced (0.5). The names of every
-- game after 404 move once, over 20 minutes (CrowdNames orders the places by gid): display only. The same sum is reckoned here (CrowdUses.Share:
-- Size × 20 ÷ stay minutes names, out of the reserve less the big names, 10 ‰; hidden games count as well) and a version over it stops the
-- migration — no version made, nothing changed — rather than one every host refuses.
--
-- A standing version that has a row for 601 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V985: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 601) THEN
        RAISE NOTICE 'V985: the standing bot settings version % has a row for game 601 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows with the three emptied, and 601's (600 for 15 minutes).
    SELECT (coalesce(sum(CASE WHEN g.game_id IN (404, 415, 501) THEN 0
                              ELSE g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay END), 0)
            + 600 * 20 / 15.0) / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V985: with game 601 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 601: Bát Môn; 404, 415 and 501 emptied (V985)');

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible,
           CASE WHEN g.game_id IN (404, 415, 501) THEN 0 ELSE g.seats_size END, g.seats_stay,
           CASE WHEN g.game_id IN (404, 415, 501) THEN 0 ELSE g.guests_size END, g.guests_stay,
           g.day_permille, g.racers,
           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    VALUES (newest + 1, 601, true, 0, 10, 600, 15,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
            NULL, 85, 100, true, 720, NULL, true, NULL, NULL, NULL, true, 100000000, 500000000);
END
$$;
