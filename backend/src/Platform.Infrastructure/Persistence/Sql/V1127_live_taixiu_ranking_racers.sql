-- V1127: Live Tài Xỉu 2305's ranking has its virtual people, as every other ranking of the generation-B clients (V995, V847; the owner,
-- 2026-12-26: no board stands empty). docs/cong/go88/HOP-DONG-LIVE.md §5.1, docs/THIET-KE-QUAN-LY-BOT.md §16.4. A NEW version of the bot
-- settings on the newest, as V847 made one: every game of the standing version (the newest not cancelled, pending or in force) copied as it
-- is, but game 2305's four knobs of its board: 20 racers a business day, its top on, the day's leader ending at 200 to 800 million - the
-- range of the other live tables. Its guests, chat and day stay as they stand. Live Xóc Đĩa 2306 has no ranking button: its row stays.
--
-- Display only: the racers' amounts are in a ranking's answer and nowhere else. Racers count against no place (CrowdUses.MostPlaced), only
-- against CrowdUses.LeastPlaceable, half of the names: a version over 40 % stops the migration rather than one every host refuses.
-- A standing version whose 2305 has racers already (the admin page's), or without a row for it: none made, a NOTICE says so. By nobody
-- (created_by NULL), held 90 s after it runs.
DO $$
DECLARE
    newest   bigint;
    standing bigint;
    racing   bigint;
    names    bigint;
    own      integer;
BEGIN
    SELECT max(version) INTO newest FROM game.bot_settings_version;
    SELECT max(s.version) INTO standing
      FROM game.bot_settings_version AS s
     WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel AS c WHERE c.version = s.version);
    IF standing IS NULL THEN
        RAISE NOTICE 'V1127: no bot settings version: none made';
        RETURN;
    END IF;

    SELECT g.racers INTO own FROM game.bot_game_settings AS g WHERE g.version = standing AND g.game_id = 2305;
    IF own IS NULL OR own > 0 THEN
        RAISE NOTICE 'V1127: game 2305 has % racers in the standing bot settings version %: none made', coalesce(own::text, 'no row and no'), standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO names FROM game.bot_settings_version AS v WHERE v.version = standing;
    SELECT coalesce(sum(g.racers), 0) + 20 INTO racing FROM game.bot_game_settings AS g WHERE g.version = standing;
    IF racing > names * 0.4 THEN
        RAISE EXCEPTION 'V1127: the virtual tops would race % of the % names a day: every host would refuse the version', racing, names;
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', names, NULL, 'gid 2305: Live Tài Xỉu ranking (V1127)');

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible, g.seats_size, g.seats_stay, g.guests_size, g.guests_stay, g.day_permille,
           CASE WHEN g.game_id = 2305 THEN 20 ELSE g.racers END,
           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute,
           CASE WHEN g.game_id = 2305 THEN true ELSE g.top_on END,
           CASE WHEN g.game_id = 2305 THEN 200000000 ELSE g.leader_least END,
           CASE WHEN g.game_id = 2305 THEN 800000000 ELSE g.leader_most END
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
END
$$;
