-- V901: Number Game 609's guests (ticket 21 of round 4; docs/cong/go88/HOP-DONG-NUMBER-GAME.md §6, docs/THIET-KE-QUAN-LY-BOT.md §16).
-- A NEW version of the bot settings on the newest, as V845: every game of the standing version (the newest not cancelled, pending or in
-- force) copied as it is, and game 609's row added.
--
-- Game 609's row — its guests are shown placing tickets on the page's "Vé cược" board and talking in its chat; a ticket is TOLD and
-- nothing else: no bet, no row, no escrow, no ledger entry —: 40 guests at the evening peak, 10 minutes each, by the shared day; an
-- audience peak of 100 (CrowdDay.SeedPeak has 609); a guest bets a window 3 times in a hundred; chat on at 240 lines an hour, 14 lines of
-- history (NumberGameChat.HistoryLines, the page's box), and NOT talking to an empty room (talk_unwatched false) — the host draws nothing
-- while no page of 609 listens to it, so the knob says what the code does. No seat, no racer, no top, no icon, no tip.
--
-- The sum is reckoned here as the hosts do (CrowdUses.Share: Size × 20 ÷ stay minutes names, out of the reserve less the big names, 10 ‰),
-- and a version over CrowdUses.MostPlaced (0.5) stops the migration — no version made, nothing changed — rather than one every host refuses
-- whole.
--
-- A standing version that has a row for 609 already: none made, a NOTICE says so. By nobody (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V901: no bot settings version: none made';
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM game.bot_game_settings WHERE version = standing AND game_id = 609) THEN
        RAISE NOTICE 'V901: the standing bot settings version % has a row for game 609 already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows', and 609's (40 for 10 minutes).
    SELECT (coalesce(sum(g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay), 0) + 40 * 20 / 10.0)
           / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V901: with game 609 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 609: Number Game guests (V901)');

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
    VALUES (newest + 1, 609, true, 0, 10, 40, 10,
            ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 0,
            NULL, 3, 100, true, 240, NULL, false, 14, NULL, NULL, NULL, NULL, NULL);
END
$$;
