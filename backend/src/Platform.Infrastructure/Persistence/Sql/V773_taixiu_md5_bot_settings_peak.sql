-- V773: Tài Xỉu MD5's virtual table as full as Tài Xỉu's, and a virtual top (gid 2100; Phiếu B M4, 2026-12-18 — the owner: "Md5 có bot cược ảo
-- không sao nó ít so với tài xỉu thường vậy?", "Md5 cũng chưa có xếp hạng ảo"; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §8, §13,
-- docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the bot settings on the newest, as V771: every game of the standing version (the newest
-- not cancelled, pending or in force) copied as it is, and game 2100's row with two groups of its knobs moved — each only where it still
-- holds what V771 wrote, so a change made by hand on the admin page since then is kept:
--   * its guests, 150 for 15 minutes ⇒ 2,000 for 20 (the lead, 2026-12-18: the most the names hold beside the other games' places —
--     2,500 would take more than CrowdUses.MostPlaced of them);
--   * its top, none (0 racers, no switch, no leader) ⇒ 20 racers, on, the day's leader ending it at 200–800 million
--     (TaiXiuC5JackpotVirtualTop's). Racers take names from the business day after the version holds (docs/THIET-KE-QUAN-LY-BOT.md §3.1).
-- Neither group still V771's ⇒ no version at all, and a NOTICE saying so; one of them ⇒ a NOTICE naming the one kept. By nobody (created_by
-- NULL), held 90 s after it runs, as V771.
DO $$
DECLARE
    newest   bigint;
    standing bigint;
    md5      game.bot_game_settings;
    guests   boolean;
    top      boolean;
BEGIN
    SELECT max(version) INTO newest FROM game.bot_settings_version;
    SELECT max(s.version) INTO standing
      FROM game.bot_settings_version AS s
     WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel AS c WHERE c.version = s.version);
    SELECT * INTO md5 FROM game.bot_game_settings WHERE version = standing AND game_id = 2100;
    IF NOT FOUND THEN
        RAISE NOTICE 'V773: the standing bot settings version % has no row for game 2100 (V771''s): no version made', standing;
        RETURN;
    END IF;

    -- Never NULL: guests_size, guests_stay and racers are NOT NULL, the top's other knobs are asked IS NULL.
    guests := md5.guests_size = 150 AND md5.guests_stay = 15;
    top := md5.racers = 0 AND md5.top_on IS NULL AND md5.leader_least IS NULL AND md5.leader_most IS NULL;
    IF NOT guests AND NOT top THEN
        RAISE NOTICE 'V773: game 2100''s guests (% for % minutes) and top (% racers, on: %) were changed by hand in version % since V771: kept, no version made',
            md5.guests_size, md5.guests_stay, md5.racers, md5.top_on, standing;
        RETURN;
    END IF;

    IF NOT guests THEN
        RAISE NOTICE 'V773: game 2100''s guests were changed by hand in version % since V771 (% for % minutes): kept', standing, md5.guests_size, md5.guests_stay;
    END IF;

    IF NOT top THEN
        RAISE NOTICE 'V773: game 2100''s top was changed by hand in version % since V771 (% racers, on: %): kept', standing, md5.racers, md5.top_on;
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    SELECT newest + 1, newest, now() + interval '90 seconds', v.reserve, NULL, 'gid 2100: Tài Xỉu MD5 at its peak, its virtual top (V773)'
      FROM game.bot_settings_version AS v
     WHERE v.version = standing;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible, g.seats_size, g.seats_stay, g.guests_size, g.guests_stay, g.day_permille, g.racers,
           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
      FROM game.bot_game_settings AS g
     WHERE g.version = standing AND g.game_id <> 2100;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    VALUES (newest + 1, 2100, md5.visible, md5.seats_size, md5.seats_stay,
            CASE WHEN guests THEN 2000 ELSE md5.guests_size END, CASE WHEN guests THEN 20 ELSE md5.guests_stay END,
            md5.day_permille, CASE WHEN top THEN 20 ELSE md5.racers END,
            md5.per_desk_most, md5.bet_percent, md5.audience_peak, md5.chat_on, md5.chat_per_hour, md5.icon_permille, md5.talk_unwatched,
            md5.history_lines, md5.tip_every_seconds, md5.tips_per_minute,
            CASE WHEN top THEN true ELSE md5.top_on END,
            CASE WHEN top THEN 200000000 ELSE md5.leader_least END, CASE WHEN top THEN 800000000 ELSE md5.leader_most END);
END
$$;
