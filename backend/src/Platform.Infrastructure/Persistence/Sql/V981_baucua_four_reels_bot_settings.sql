-- V981: Bầu Cua 2012's guests and their chat (the owner's ticket of 2026-12-26; docs/cong/go88/HOP-DONG-BAU-CUA.md §4). A NEW version of
-- the bot settings on the newest, as V802 made one (its number reckoned when it runs, never written): every game of the standing version
-- (the newest not cancelled, pending or in force) copied as it is, but four, and game 2012's row added.
--
-- Game 2012's row — display only, no money, no row: 14 seat names for 14 minutes (the client seats the eight richest) and 120 standing
-- guests at the peak for 10, scaled by the shared day — about 134 people at 21–22h, 48 in the small hours; 57 % of them betting a round
-- (the live table's, BauCuaLiveShape.BetChance); an audience peak of 100 (CrowdDay.SeedPeak has 2012: the room's count is its guests');
-- chat on at 300 lines an hour, 20 ‰ icons, talking whether watched or not, the last 30 lines kept for a page that comes back; 20 racers
-- and a top led by 15 to 40 million, Lộc Thú's (16).
--
-- Games 12, 16, 422 and 427 — the classic Bầu Cua, Lộc Thú, Xì Hoàng Gia and Roulette 3D, whose code left this repository (V733 … V735) —
-- keep their rows, where they have one, with no seat and no guest: their names hold nothing anyone sees, and 2012's place takes a
-- quarter of theirs (on the seeds, 0.0418 of the names against 0.0105). The names of every game after them move once, over 20 minutes
-- (CrowdNames orders the places by gid): display only. The sum is reckoned as the hosts do (CrowdUses.Share: Size × 20 ÷ stay minutes
-- names, out of the reserve less the big names, 10 ‰; hidden games count as well), and a version over CrowdUses.MostPlaced stops the
-- migration — no version made, nothing changed — rather than one every host refuses.
--
-- A standing version that has a row for 2012 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V981: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 2012) THEN
        RAISE NOTICE 'V981: the standing bot settings version % has a row for game 2012 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows with the four's places emptied, and 2012's (14 for 14 minutes, 120 for 10).
    SELECT (coalesce(sum(CASE WHEN g.game_id IN (12, 16, 422, 427) THEN 0
                              ELSE g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay END), 0)
            + 14 * 20 / 14.0 + 120 * 20 / 10.0) / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V981: with game 2012 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 2012: Bầu Cua room; 12, 16, 422 and 427 emptied (V981)');

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible,
           CASE WHEN g.game_id IN (12, 16, 422, 427) THEN 0 ELSE g.seats_size END, g.seats_stay,
           CASE WHEN g.game_id IN (12, 16, 422, 427) THEN 0 ELSE g.guests_size END, g.guests_stay,
           g.day_permille, g.racers,
           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    VALUES (newest + 1, 2012, true, 14, 14, 120, 10,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
            NULL, 57, 100, true, 300, 20, true, 30, NULL, NULL, true, 15000000, 40000000);
END
$$;
