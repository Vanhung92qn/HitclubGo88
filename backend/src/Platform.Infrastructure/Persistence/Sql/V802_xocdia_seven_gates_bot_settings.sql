-- V802: Xóc Đĩa 2009's guests in its four house rooms (the owner's ticket of 2026-12-18, step D; docs/cong/go88/HOP-DONG-XOC-DIA.md §4.2,
-- docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the bot settings on the newest (its number reckoned when it runs, never written):
-- every game of the standing version (the newest not cancelled, pending or in force) copied as it is, but two, and game 2009's row added.
--
-- Game 2009's row — display only, no money, no row (XocDiaSevenGatesVirtualShape): the owner's people at the evening peak off Hitclub's
-- list (Long 18, Hổ 10, Sư 12, Phụng 567) as 32 seat names — 8 regulars a house room, there at any hour, 10 minutes each — and 575
-- standing guests at the peak (Long 10, Hổ 2, Sư 4, Phụng 559), 15 minutes each, scaled by the shared day; no racers, no top; 92 % of
-- the seated guests betting a round (Xóc Đĩa's); an audience peak of 100 (CrowdDay.SeedPeak has 2009: the rooms' count is their guests');
-- chat on at 600 lines an hour a room, 20 ‰ icons, talking whether watched or not; no history_lines (the cc30 tables'
-- alone, Cc30ChatKept), no tips.
--
-- Games 9 and 14 — Sunwin's Xóc Đĩa and Tứ Linh, which this repository's game host does not host (XocDiaSevenGatesModule.cs:11: 2009 is
-- its one seated Xóc Đĩa) — keep their rows with no seat and no guest (the lead, 2026-12-18, option A): their names held nothing anyone
-- saw, and 2009's place does not fit beside them. On the seed (V441 … V773, a reserve of 25,000), the seats and guests take
-- 0.4818 of the names before; 9's and 14's places 0.0625 of it, 2009's 0.0336: 0.4528 after, within CrowdUses.MostPlaced (0.5) — with
-- 9 and 14 kept, 0.5153, and every host would refuse the version whole. The names of every game after 9 move once, over 20 minutes
-- (CrowdNames orders the places by gid): display only. Before a deploy, deploy/scripts/xocdia2009-bots-before.sql tells it on a portal's
-- own settings; here the same sum is reckoned (CrowdUses.Share: Size × 20 ÷ stay minutes names, out of the reserve less the big names,
-- 10 ‰; hidden games count as well) and a version over it stops the migration — no version made, nothing changed — rather than one
-- every host refuses.
--
-- A standing version that has a row for 2009 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V802: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 2009) THEN
        RAISE NOTICE 'V802: the standing bot settings version % has a row for game 2009 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows with 9's and 14's places emptied, and 2009's (32 for 10 minutes, 575 for 15).
    SELECT (coalesce(sum(CASE WHEN g.game_id IN (9, 14) THEN 0
                              ELSE g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay END), 0)
            + 32 * 20 / 10.0 + 575 * 20 / 15.0) / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V802: with game 2009 the seats and guests would take % of the names (at most 0.5): every host would refuse the version — see deploy/scripts/xocdia2009-bots-before.sql',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 2009: Xóc Đĩa house rooms; 9 and 14 emptied (V802)');

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible,
           CASE WHEN g.game_id IN (9, 14) THEN 0 ELSE g.seats_size END, g.seats_stay,
           CASE WHEN g.game_id IN (9, 14) THEN 0 ELSE g.guests_size END, g.guests_stay,
           g.day_permille, g.racers,
           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    VALUES (newest + 1, 2009, true, 32, 10, 575, 15,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 0,
            NULL, 92, 100, true, 600, 20, true, NULL, NULL, NULL, NULL, NULL, NULL);
END
$$;
