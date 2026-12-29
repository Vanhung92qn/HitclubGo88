-- V1132: the bots of the ten card games talk at their tables (the owner, 2026-12-29: "Làm luôn", asked whether the card games' bots should talk
-- in their table's chat; docs/THIET-KE-BOT-GAME-BAI.md §13, docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the bot settings on the newest, as V1130
-- made one (its number reckoned when it runs, never written): every game of the standing version (the newest not cancelled, pending or in
-- force) copied as it is, but the chat of the card games' rows, which have had their racers alone since V995 (6, 603, 604, 2001, 2002, 2004, 2005,
-- 2007, 2008, 3001).
--
-- Their chat_on true and chat_per_hour 90: the lines an hour of ONE table with a person at it, not of the game — bots alone say nothing. No
-- icon, no line for nobody and no history of their own (icon_permille, talk_unwatched, history_lines stay NULL: the page shows no such knob); a
-- table keeps its last lines itself. No place, no racer moves, so no share of the names does either.
--
-- A standing version where none of them is silent (the admin page's), or without their rows: none made, a NOTICE says so. By nobody
-- (created_by NULL), held 90 s after it runs. Display only: a line is kept in the hosts' memory and nowhere else.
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
        RAISE NOTICE 'V1132: no bot settings version: none made';
        RETURN;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM game.bot_game_settings AS g
                    WHERE g.version = standing AND g.game_id IN (6, 603, 604, 2001, 2002, 2004, 2005, 2007, 2008, 3001) AND g.chat_on IS NULL) THEN
        RAISE NOTICE 'V1132: no card game without a chat switch in the standing bot settings version %: none made', standing;
        RETURN;
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    SELECT newest + 1, newest, now() + interval '90 seconds', v.reserve, NULL, 'card games: the bots talk at their tables (V1132)'
      FROM game.bot_settings_version AS v
     WHERE v.version = standing;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible, g.seats_size, g.seats_stay, g.guests_size, g.guests_stay, g.day_permille, g.racers,
           g.per_desk_most, g.bet_percent, g.audience_peak,
           CASE WHEN card.is_one AND g.chat_on IS NULL THEN true ELSE g.chat_on END,
           CASE WHEN card.is_one AND g.chat_on IS NULL THEN 90 ELSE g.chat_per_hour END,
           g.icon_permille, g.talk_unwatched, g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     CROSS JOIN LATERAL (SELECT g.game_id IN (6, 603, 604, 2001, 2002, 2004, 2005, 2007, 2008, 3001) AS is_one) AS card
     WHERE g.version = standing;
END
$$;
