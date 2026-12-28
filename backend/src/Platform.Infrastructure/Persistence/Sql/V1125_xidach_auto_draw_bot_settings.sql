-- V1125: Xì Dách AutoDrawTo21 2422's guests and their chat (docs/THIET-KE-XI-HOANG-GIA.md §19, docs/cong/THIET-KE-XI-DACH-DOI-B.md §12,
-- docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the bot settings on the newest, as V1076 made one (its number reckoned when it
-- runs, never written): every game of the standing version (the newest not cancelled, pending or in force) copied as it is, and game
-- 2422's row added. No game gives anything back here: 2422's places fit within what the standing version leaves (the sum below says so
-- before the version is made).
--
-- Game 2422's row — display only: a guest's bet is a number at a table, never a coin, a bet's row of a player or a ledger entry
-- (game.xidach_guest, game.xidach_guest_bet; the owner's Q23–Q29 of the first Xì Dách). The family's place as V441 gave it to 422: 12 seat
-- names for 10 minutes, drawn from by every table with a player at it — at most three guests there, one seat always left (XiDachGuestPlanner)
-- — and nobody standing; the shared day; 85 % of the seated betting a round. No audience peak: the table shows no count but its seats. Chat
-- on, at most 600 lines an hour on a host, as the line's other tables (a guest says one line of each kind a round, so a table of two or three
-- is far under it), talking only where a player sits; no icons said (the composer's lines are words). 20 racers of its top a day, its leader
-- ending at 50 to 200 million, where the generation-B lobby's own tables end — not 422's 300 million to a billion.
--
-- 2422's places take 12 × 20 ÷ 10 = 24 names of the 24,750 that are not the big ones, 0.00097 of them. The sum is reckoned here as the hosts
-- do (CrowdUses.Share: Size × 20 ÷ stay minutes names, out of the reserve less the big names, 10 ‰; hidden games count as well) and a
-- version over CrowdUses.MostPlaced (0.5) stops the migration — no version made, nothing changed — rather than one every host refuses whole.
-- The names of every game after 2422 move once, over 20 minutes (CrowdNames orders the places by gid): display only.
--
-- A standing version that has a row for 2422 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V1125: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 2422) THEN
        RAISE NOTICE 'V1125: the standing bot settings version % has a row for game 2422 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows as they are, and 2422's (12 for 10 minutes, nobody standing).
    SELECT (coalesce(sum(g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay), 0)
            + 12 * 20 / 10.0) / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V1125: with game 2422 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 2422: Xì Dách guests at its tables (V1125)');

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
    VALUES (newest + 1, 2422, true, 12, 10, 0, 20,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
            NULL, 85, NULL, true, 600, 20, true, 40, NULL, NULL, true, 50000000, 200000000);
END
$$;
