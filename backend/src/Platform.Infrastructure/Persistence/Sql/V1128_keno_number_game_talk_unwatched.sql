-- V1128: the guests of Keno 2415 and Number Game 609 talk with nobody in the room too, as every other game's do (the owner, 2026-12-29: "Keno
-- không thấy chat ảo, number game cũng thế"). docs/cong/go88/HOP-DONG-KENO.md §6.1, HOP-DONG-NUMBER-GAME.md §6, docs/THIET-KE-QUAN-LY-BOT.md
-- §7.2. Theirs were the only two rows of the page with talk_unwatched false: whoever opened the game found an empty chat, and then a line
-- every half minute of a quiet hour. A NEW version of the bot settings on the newest, as V1127 made one: every game of the standing version
-- (the newest not cancelled, pending or in force) copied as it is, but the two games' talk_unwatched, true - the page that opens is told the
-- room's last lines -, and their chat at 600 lines an hour, the generation-B tables' (2009, 2407, 2420, 2507), where it was less.
--
-- Display only: a line is kept in the hosts' memory and nowhere else. No place, no racer moves, so no share of the names does either.
-- A standing version where both talk already (the admin page's), or without a row for either: none made, a NOTICE says so. By nobody
-- (created_by NULL), held 90 s after it runs.
DO $$
DECLARE
    newest   bigint;
    standing bigint;
BEGIN
    SELECT max(version) INTO newest FROM game.bot_settings_version;
    SELECT max(s.version) INTO standing
      FROM game.bot_settings_version AS s
     WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel AS c WHERE c.version = s.version);
    IF standing IS NULL THEN
        RAISE NOTICE 'V1128: no bot settings version: none made';
        RETURN;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM game.bot_game_settings AS g
                    WHERE g.version = standing AND g.game_id IN (609, 2415) AND g.talk_unwatched IS NOT DISTINCT FROM false) THEN
        RAISE NOTICE 'V1128: no guest of games 609 and 2415 waits for a listener in the standing bot settings version %: none made', standing;
        RETURN;
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    SELECT newest + 1, newest, now() + interval '90 seconds', v.reserve, NULL, 'gid 609, 2415: chat with nobody there (V1128)'
      FROM game.bot_settings_version AS v
     WHERE v.version = standing;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible, g.seats_size, g.seats_stay, g.guests_size, g.guests_stay, g.day_permille, g.racers,
           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on,
           CASE WHEN g.game_id IN (609, 2415) THEN greatest(g.chat_per_hour, 600) ELSE g.chat_per_hour END,
           g.icon_permille,
           CASE WHEN g.game_id IN (609, 2415) THEN true ELSE g.talk_unwatched END,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
END
$$;
