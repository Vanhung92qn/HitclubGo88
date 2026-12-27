-- V1076: Rồng Hổ Ktek 2507's guests and their chat (ticket 50 of đợt 4; docs/cong/go88/HOP-DONG-RONG-HO-3919.md §9,
-- docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the bot settings on the newest, as V1006 made one (its number reckoned when it
-- runs, never written): every game of the standing version (the newest not cancelled, pending or in force) copied as it is, and game
-- 2507's row added. No game gives anything back here: 2507's places fit within what the standing version leaves (the sum below says so
-- before the version is made).
--
-- Game 2507's row — display only, no money, no row (RongHoKtekVirtualTable; every bot of this game is the owner's "Ảo toàn bộ" of
-- 2026-10-13): 12 seat names for 12 minutes, of whom the cc30 table seats the richest five (RongHoKtekVariant.Seats, Config3919.js
-- MAX_SEAT), and 120 standing guests for 10, scaled by the shared day; 92 % of the seated betting a round
-- (RongHoKtekVirtualShape.SeatBetChance); an audience peak of 100 (CrowdDay.SeedPeak has 2507: the guests are what the table's
-- "getTablePlayers" list and its chat are drawn from, the 3919 frames carrying no count of their own); chat on at 600 lines an hour
-- (the cc30 tables', as Sicbo Dragon's), 20 ‰ icons (its chat has 14 smileys, Config3919.js TOTAL_SMILEY), talking whether watched or
-- not, the last 40 lines kept for a page that comes back (Cc30Table's own, read through Cc30ChatKept); no tips; 20 racers of its top a
-- day (RongHoKtekVirtualTop.Racers), its leader ending at 50 to 200 million rather than the code's 300 million to a billion
-- (RongHoKtekVirtualTop.LeastLeaderTotal, the family's): the gen-B lobby's own tables end there — Bầu Cua Bonus 3012 at 50 to 200
-- million (V995), Sicbo Dragon 2407 at 60 to 200 (V1006) — and 2507's gates cap at 100,000,000 apiece (RongHoKtekVariant.Limits),
-- Rồng and Hổ paying about even money.
--
-- On the seed (V441 …, a reserve of 25,000) 2507's places take 12 × 20 ÷ 12 + 120 × 20 ÷ 10 = 260 names of the 24,750 that are not the
-- big ones, 0.0105 of them — Bầu Cua 2012's share exactly (V981). The sum is reckoned here as the hosts do (CrowdUses.Share:
-- Size × 20 ÷ stay minutes names, out of the reserve less the big names, 10 ‰; hidden games count as well) and a version over
-- CrowdUses.MostPlaced (0.5) stops the migration — no version made, nothing changed — rather than one every host refuses whole. The
-- names of every game after 2507 move once, over 20 minutes (CrowdNames orders the places by gid): display only.
--
-- A standing version that has a row for 2507 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V1076: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 2507) THEN
        RAISE NOTICE 'V1076: the standing bot settings version % has a row for game 2507 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows as they are, and 2507's (12 for 12 minutes, 120 for 10).
    SELECT (coalesce(sum(g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay), 0)
            + 12 * 20 / 12.0 + 120 * 20 / 10.0) / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V1076: with game 2507 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 2507: Rồng Hổ Ktek virtual table (V1076)');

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
    VALUES (newest + 1, 2507, true, 12, 12, 120, 10,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
            NULL, 92, 100, true, 600, 20, true, 40, NULL, NULL, true, 50000000, 200000000);
END
$$;
