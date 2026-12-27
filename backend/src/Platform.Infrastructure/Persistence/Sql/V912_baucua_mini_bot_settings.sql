-- V912: Bầu Cua Mini 4012's guests and their chat (the lead's ticket 22 of 2026-12-27; docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §4.6,
-- docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the bot settings on the newest, as V931 and V942 (its number reckoned when it runs,
-- never written): every game of the standing version (the newest not cancelled, pending or in force) copied as it is, and game 4012's row
-- added. No game gives anything back here: 4012's places fit within what the standing version leaves (the sum below says so before the
-- version is made).
--
-- Game 4012's row — display only, no money, no row (BauCuaVirtualTable): 120 standing guests at the peak, 10 minutes each (about nineteen
-- rounds: a round is 32 s, RoundSchedule.Default), scaled by the shared day; NO seat of its own — 5998 draws no player list and no chair
-- (§4.3), so its guests show in the cells' totals alone (<c>bds</c>, both the coins and the people counted there) and in the chat, and
-- nowhere else; 57 % of them betting a round (BauCuaLiveShape.BetChance, the live table's, as 2012's); an audience peak of 100
-- (CrowdDay.SeedPeak has 4012); chat on at 300 lines an hour as 2012's, NO icon (icon_permille 0: the popup reads senderName and content
-- alone, so a ":N" emotion would be drawn as those two characters — §4.6), talking whether watched or not, the last 30 lines kept for a
-- client that comes back (the cc30 tables' history_lines); no tips; 20 racers of its top a day, its leader ending at 15 to 40 million
-- (Lộc Thú's and 2012's — the same game and the same chips).
--
-- On the seed (V441 …, a reserve of 25,000) 4012's places take 120 × 20 ÷ 10 = 240 names of the 24,750 that are not the big ones, 0.0097 of
-- them — inside the 0.0105 the lead gave this game. The sum is reckoned here as the hosts do (CrowdUses.Share: Size × 20 ÷ stay minutes
-- names, out of the reserve less the big names, 10 ‰; hidden games count as well) and a version over CrowdUses.MostPlaced (0.5) stops the
-- migration — no version made, nothing changed — rather than one every host refuses whole. The names of every game after 4012 move once,
-- over 20 minutes (CrowdNames orders the places by gid): display only.
--
-- A standing version that has a row for 4012 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V912: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 4012) THEN
        RAISE NOTICE 'V912: the standing bot settings version % has a row for game 4012 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows as they are, and 4012's (no seat, 120 guests for 10 minutes).
    SELECT (coalesce(sum(g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay), 0) + 120 * 20 / 10.0)
           / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V912: with game 4012 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 4012: Bau Cua Mini guests (V912)');

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible, g.seats_size, g.seats_stay, g.guests_size, g.guests_stay,
           g.day_permille, g.racers,
           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    VALUES (newest + 1, 4012, true, 0, 10, 120, 10,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
            NULL, 57, 100, true, 300, 0, true, 30, NULL, NULL, true, 15000000, 40000000);
END
$$;
