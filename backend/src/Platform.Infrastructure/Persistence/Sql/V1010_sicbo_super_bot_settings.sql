-- V1010: Sicbo Super 3407's guests and their chat (ticket 37 of đợt 4; its chat numbers are docs/cong/go88/HOP-DONG-SICBO-SUPER.md §11). A NEW version of
-- the bot settings on the newest, as V1006 made one for Dragon: every game of the standing version (the newest not cancelled, pending or in
-- force) copied as it is, and game 3407's row added. Nothing is emptied here: 407's place was already given back by V1006.
--
-- Game 3407's row — display only, no money, no row (every Sicbo bot is the owner's "Ảo toàn bộ" of 2026-10-13). The smallest crowd that still
-- fills the page (the lead, 2026-12-28: the name reserve stands at about 0.43 of the 0.5 ceiling, so a new table asks for as little as it can):
-- 9 seat names for 6 minutes — the table seats the seven richest of them (SicboSuperWire.SeatCount), so nine is two spare — and 60 standing
-- guests for 6, scaled by the shared day; 9 * 20 / 6 + 60 * 20 / 6 = 230 names of the 24,750 that are not the big ones, 0.0093 of them, against
-- Dragon's 407.3. 92 % of them betting a round, as Dragon's; an audience peak of 100 (CrowdDay.SeedPeak has 3407), which is the room count
-- the table shows (cps) and the number its player-list popup pages (action/3932/getTablePlayers, 15 a page); chat on at 600 lines an hour,
-- 20 ‰ icons, talking whether watched or not, the last 40 lines kept for a page that comes back (CHAT_CONFIG of Config3932.js:181-187
-- keeps 40, not the family's); no tips — the bundle has no dealer to tip; 20 racers of its top a day (the ticket's twenty virtual people on the
-- board), its leader ending at 60 to 200 million, Dragon's range: the two read the same gate ceilings (GateLimits.Measured).
--
-- The sum is reckoned here as the hosts do (CrowdUses.Share: Size * 20 / stay minutes names, out of the reserve less the big names, 10 ‰;
-- hidden games count as well) and a version over CrowdUses.MostPlaced (0.5) stops the migration — no version made, nothing changed — rather than
-- one every host refuses whole.
--
-- A standing version that has a row for 3407 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V1010: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 3407) THEN
        RAISE NOTICE 'V1010: the standing bot settings version % has a row for game 3407 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows as they are, and 3407's (9 for 6 minutes, 60 for 6).
    SELECT (coalesce(sum(g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay), 0)
            + 9 * 20 / 6.0 + 60 * 20 / 6.0) / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V1010: with game 3407 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 3407: Sicbo Super table (V1010)');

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
    VALUES (newest + 1, 3407, true, 9, 6, 60, 6,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
            NULL, 92, 100, true, 600, 20, true, 40, NULL, NULL, true, 60000000, 200000000);
END
$$;
