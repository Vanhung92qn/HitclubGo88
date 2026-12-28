-- V1126: Keno 2415's guests (the lead, 2026-12-28; docs/cong/go88/HOP-DONG-KENO.md §6.1, docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version
-- of the bot settings on the newest, as V901 made one: every game of the standing version (the newest not cancelled, pending or in force)
-- copied as it is, and game 2415's row added. No game gives anything back here: 2415's places fit within what the standing version leaves
-- (the sum below says so before the version is made).
--
-- Game 2415's row — its guests are shown placing tickets on the page's "Cược mới" board and talking in its chat; a ticket is TOLD and nothing
-- else: no bet, no row, no escrow, no ledger entry —: 40 guests at the evening peak, 10 minutes each, by the shared day; an audience peak of
-- 100 (CrowdDay.SeedPeak has 2415); a guest bets a round 25 times in a hundred — one round is 73 seconds and one table, where Number Game's
-- six tables open a window every half minute —; chat on at 240 lines an hour, 14 lines of history (KenoTwentyOfEightyChat.HistoryLines, the
-- page's box), and NOT talking to an empty room (talk_unwatched false): the host draws nothing while no page of Keno listens to it. No
-- seat, no racer, no top, no icon, no tip.
--
-- 2415's places take 40 × 20 ÷ 10 = 80 names of the 24,750 that are not the big ones, 0.0032 of them. The sum is reckoned here as the hosts
-- do (CrowdUses.Share), and a version over CrowdUses.MostPlaced (0.5) stops the migration — no version made, nothing changed — rather than one
-- every host refuses whole. The names of every game after 2415 move once, over 20 minutes (CrowdNames orders the places by gid): display only.
--
-- A standing version that has a row for 2415 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V1126: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 2415) THEN
        RAISE NOTICE 'V1126: the standing bot settings version % has a row for game 2415 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows', and 2415's (40 for 10 minutes).
    SELECT (coalesce(sum(g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay), 0) + 40 * 20 / 10.0)
           / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V1126: with game 2415 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 2415: Keno guests (V1126)');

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
    VALUES (newest + 1, 2415, true, 0, 10, 40, 10,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 0,
            NULL, 25, 100, true, 240, NULL, false, 14, NULL, NULL, NULL, NULL, NULL);
END
$$;
