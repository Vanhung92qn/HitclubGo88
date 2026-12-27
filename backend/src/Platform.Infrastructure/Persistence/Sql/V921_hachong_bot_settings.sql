-- V921: Hắc Hồng 610's guests (the lead's ticket 23 of 2026-12-27; docs/cong/go88/HOP-DONG-HAC-HONG.md §8.5,
-- docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the bot settings on the newest, as V985 (its number reckoned when it runs, never
-- written): every game of the standing version (the newest not cancelled, pending or in force) copied as it is, and game 610's row added.
-- No game gives anything back here: 610's places fit within what the standing version leaves (the sum below says so before the version is made).
--
-- Game 610's row — display only, no money, no row (HacHongVirtualTable): 600 standing guests at the peak, 15 minutes each (thirty rounds of
-- thirty seconds, §4), scaled by the shared day; no seat of its own — the felt's six chairs are filled from the guests standing there
-- (HacHongVirtualTableFigures.ReadSeatsAsync); 80 % of them betting a round (HacHongVirtualPlan.BetChance); an audience peak of 100
-- (CrowdDay.SeedPeak has 610: the table's count, tTU, is its guests' and its watchers'); chat on at 600 lines an hour
-- (HacHongBotOptions.DefaultChatPerMinute), no icon (the table's chat is words), talking whether watched or not; no history_lines (the cc30
-- tables' alone), no tips; 20 racers of its top a day, its leader ending at 100 to 500 million (Bát Môn's, the felt's chips being alike).
--
-- On the seed (V441 …, a reserve of 25,000) 610's places take 600 × 20 ÷ 15 = 800 names of the 24,750 that are not the big ones, 0.0323 of them.
-- The sum is reckoned here as the hosts do (CrowdUses.Share: Size × 20 ÷ stay minutes names, out of the reserve less the big names, 10 ‰;
-- hidden games count as well) and a version over CrowdUses.MostPlaced (0.5) stops the migration — no version made, nothing changed — rather
-- than one every host refuses whole. The names of every game after 610 move once, over 20 minutes (CrowdNames orders the places by gid):
-- display only.
--
-- A standing version that has a row for 610 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V921: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 610) THEN
        RAISE NOTICE 'V921: the standing bot settings version % has a row for game 610 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows as they are, and 610's (600 for 15 minutes).
    SELECT (coalesce(sum(g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay), 0)
            + 600 * 20 / 15.0) / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V921: with game 610 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 610: Hắc Hồng virtual table (V921)');

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible,
           g.seats_size, g.seats_stay,
           g.guests_size, g.guests_stay,
           g.day_permille, g.racers,
           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    VALUES (newest + 1, 610, true, 0, 10, 600, 15,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
            NULL, 80, 100, true, 600, NULL, true, NULL, NULL, NULL, true, 100000000, 500000000);
END
$$;
