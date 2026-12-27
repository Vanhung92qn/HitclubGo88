-- V942: Long Tu 612's guests and their chat (ticket 25 of đợt 4; docs/cong/go88/HOP-DONG-LONG-TU.md §8.4,
-- docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the bot settings on the newest, as V985 made one (its number reckoned when it runs,
-- never written): every game of the standing version (the newest not cancelled, pending or in force) copied as it is, and game 612's row
-- added. No game's place is emptied for it: its own is small.
--
-- Game 612's row - display only, no money, no row (LongTuVirtualTable): 160 standing guests at the peak, 12 minutes each, scaled by the
-- shared day - about 160 people at 21-22h, 46 in the small hours; no seat (the table has four chairs and the client seats the richest
-- four of whoever is sent, LongTuPlayerJoinRoomManager); 80 % of them betting a round (LongTuVirtualPlan.BetChance); an audience peak of
-- 100 (CrowdDay.SeedPeak has 612: the table's count is its guests'); chat on at 600 lines an hour, no icon (the table's chat is words,
-- contract §6.6), talking whether watched or not; no history_lines (the cc30 tables' alone), no tips; 20 racers of its top a day, its
-- leader ending at 15 to 40 million.
--
-- What it takes of the names: 160 x 20 / 12 = 267 of them, 0.0108 of a 25,000 reserve less the big names (10 permille) - the share of one
-- crowded table (Bau Cua 2012's is 0.0105). The sum is reckoned here as the hosts reckon it (CrowdUses.Share: Size x 20 / stay minutes
-- names; hidden games count as well) and a version over CrowdUses.MostPlaced (0.5) stops the migration - no version made, nothing changed
-- - rather than one every host refuses. The names of every game after 612 move once, over 20 minutes (CrowdNames orders the places by
-- gid): display only.
--
-- A standing version that has a row for 612 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
-- Live-safe: rows of the bot settings' own tables, which no round holds a lock on; the hosts read the new version when it falls due.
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
        RAISE NOTICE 'V942: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 612) THEN
        RAISE NOTICE 'V942: the standing bot settings version % has a row for game 612 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows as they are, and 612's (no seat, 160 guests for 12 minutes).
    SELECT (coalesce(sum(g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay), 0) + 160 * 20 / 12.0)
           / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V942: with game 612 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 612: Long Tu table (V942)');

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
    VALUES (newest + 1, 612, true, 0, 10, 160, 12,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
            NULL, 80, 100, true, 600, NULL, true, NULL, NULL, NULL, true, 15000000, 40000000);
END
$$;
