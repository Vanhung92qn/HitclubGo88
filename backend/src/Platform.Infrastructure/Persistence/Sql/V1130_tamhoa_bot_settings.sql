-- V1130: Tam Hoa 602's guests (the lead, 2026-12-29, after the owner's "Keno không thấy chat ảo, number game cũng thế": 602 was the last table
-- with a chat of its own and nobody in it; docs/cong/go88/HOP-DONG-TAM-HOA.md §8.5, docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the
-- bot settings on the newest, as V1128 made one (its number reckoned when it runs, never written): every game of the standing version (the
-- newest not cancelled, pending or in force) copied as it is, but game 602's row, which has had its racers alone since V995.
--
-- Game 602's row — display only, no money, no row (TamHoaVirtualTable): 300 standing guests at the peak, 15 minutes each (some twenty rounds of
-- forty-three seconds, contract §4), scaled by the row's own day; 85 % of them betting a round (TamHoaVirtualPlan.BetChance); an audience peak
-- of 100 (CrowdDay.SeedPeak has 602: the table's bettors, tbU, are its guests'); chat on at 600 lines an hour (the generation-B tables'),
-- talking whether watched or not. Its racers, its top and its day stay as the standing version has them.
--
-- On the seed (V441 …, a reserve of 25,000) 602's places take 300 × 20 ÷ 15 = 400 names of the 24,750 that are not the big ones, 0.0162 of
-- them. The sum is reckoned here as the hosts do (CrowdUses.Share: Size × 20 ÷ stay minutes names, out of the reserve less the big names,
-- 10 ‰; hidden games count as well) and a version over CrowdUses.MostPlaced (0.5) stops the migration — no version made, nothing changed —
-- rather than one every host refuses whole. The names of every game after 602 move once, over 20 minutes (CrowdNames orders the places by
-- gid): display only.
--
-- A standing version without a row for 602, or whose 602 has guests already (the admin page's): none made, a NOTICE says so. By nobody
-- (created_by NULL), held 90 s after it runs.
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
        RAISE NOTICE 'V1130: no bot settings version: none made';
        RETURN;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM game.bot_game_settings AS g WHERE g.version = standing AND g.game_id = 602 AND g.guests_size = 0) THEN
        RAISE NOTICE 'V1130: the standing bot settings version % has no row for game 602, or guests at it already: none made', standing;
        RETURN;
    END IF;

    SELECT v.reserve INTO standing_reserve FROM game.bot_settings_version AS v WHERE v.version = standing;

    -- The seats' and guests' share after: the standing rows as they are, and 602's guests (300 for 15 minutes).
    SELECT (coalesce(sum(g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay), 0)
            + 300 * 20 / 15.0) / (standing_reserve * (1 - 10 / 1000.0))
      INTO placed
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
    IF placed > 0.5 THEN
        RAISE EXCEPTION 'V1130: with game 602 the seats and guests would take % of the names (at most 0.5): every host would refuse the version',
            round(placed, 4);
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', standing_reserve, NULL, 'gid 602: Tam Hoa virtual table (V1130)');

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible, g.seats_size, g.seats_stay,
           CASE WHEN g.game_id = 602 THEN 300 ELSE g.guests_size END,
           CASE WHEN g.game_id = 602 THEN 15 ELSE g.guests_stay END,
           g.day_permille, g.racers, g.per_desk_most,
           CASE WHEN g.game_id = 602 THEN 85 ELSE g.bet_percent END,
           CASE WHEN g.game_id = 602 THEN 100 ELSE g.audience_peak END,
           CASE WHEN g.game_id = 602 THEN true ELSE g.chat_on END,
           CASE WHEN g.game_id = 602 THEN 600 ELSE g.chat_per_hour END,
           g.icon_permille,
           CASE WHEN g.game_id = 602 THEN true ELSE g.talk_unwatched END,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     WHERE g.version = standing;
END
$$;
