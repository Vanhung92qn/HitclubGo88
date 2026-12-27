-- V847: Plinko 608's ranking has its virtual people, as every other ranking of the generation-B clients (V995; the owner, 2026-12-26).
-- docs/cong/go88/HOP-DONG-PLINKO.md §13.1, docs/THIET-KE-QUAN-LY-BOT.md §16.4. A NEW version of the bot settings on the newest, as V995 made
-- one (its number reckoned when it runs, never written): every game of the standing version (the newest not cancelled, pending or in force)
-- copied as it is, and game 608's row added: no seat and no guest - the scene shows nobody else -, 20 racers a business day, its top on, the
-- day's leader ending at 20 to 80 million, Mini Poker's and Kim Cuong's range.
--
-- Display only: the racers' amounts are in a ranking's answer and nowhere else. Racers count against no place (CrowdUses.MostPlaced), only
-- against CrowdUses.LeastPlaceable, half of the names: a version over 40 % stops the migration rather than one every host refuses.
-- A standing version that has a row for 608 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
DO $$
DECLARE
    newest   bigint;
    standing bigint;
    names    bigint;
    racing   bigint;
BEGIN
    SELECT max(version) INTO newest FROM game.bot_settings_version;
    SELECT max(s.version) INTO standing
      FROM game.bot_settings_version AS s
     WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel AS c WHERE c.version = s.version);
    IF standing IS NULL THEN
        RAISE NOTICE 'V847: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 608) THEN
        RAISE NOTICE 'V847: the standing bot settings version % has a row for game 608 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO names FROM game.bot_settings_version AS v WHERE v.version = standing;
    SELECT coalesce(sum(g.racers), 0) + 20 INTO racing FROM game.bot_game_settings AS g WHERE g.version = standing;
    IF racing > names * 0.4 THEN
        RAISE EXCEPTION 'V847: the virtual tops would race % of the % names a day: every host would refuse the version', racing, names;
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', names, NULL, 'gid 608: Plinko ranking (V847)');

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible, g.seats_size, g.seats_stay, g.guests_size, g.guests_stay, g.day_permille, g.racers,
           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    VALUES (newest + 1, 608, true, 0, 20, 0, 20,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
            NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, true, 20000000, 80000000);
END
$$;
