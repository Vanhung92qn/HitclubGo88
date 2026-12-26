-- V995: every ranking of the generation-B clients has its virtual people (chat 13; the owner, 2026-12-26: only Tài Xỉu MD5's board had them;
-- CrowdTop, docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the bot settings on the newest (its number reckoned when it runs, never
-- written): every game of the standing version (the newest not cancelled, pending or in force) copied as it is, and the games below given
-- racers and a top:
--   * a game without a row gets one that takes no seat and no guest: 20 racers a business day, its top on, the day's leader between the two
--     totals, the shared day;
--   * a game whose row has no racers and no top (2009's of V802) keeps every other knob and gets the same three;
--   * a game whose row has racers or a top already, by hand or by a later migration, stays as it is, a NOTICE naming it.
-- 2012, 601 and 2506 get theirs with their own virtual tables (chats 9, 10, 11); 2100 has had its own since V773.
-- Display only: the racers' amounts are in a ranking's answer and nowhere else. Racers count against no place (CrowdUses.MostPlaced), only
-- against CrowdUses.LeastPlaceable, half of the names: a version over 40 % stops the migration rather than one every host refuses.
-- By nobody (created_by NULL), held 90 s after it runs.
DO $$
DECLARE
    newest   bigint;
    standing bigint;
    kept     text;
    racing   bigint;
    names    bigint;
BEGIN
    SELECT max(version) INTO newest FROM game.bot_settings_version;
    SELECT max(s.version) INTO standing
      FROM game.bot_settings_version AS s
     WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel AS c WHERE c.version = s.version);
    IF standing IS NULL THEN
        RAISE NOTICE 'V995: no bot settings version: none made';
        RETURN;
    END IF;

    CREATE TEMPORARY TABLE v995_top (game_id smallint PRIMARY KEY, leader_least bigint NOT NULL, leader_most bigint NOT NULL) ON COMMIT DROP;
    INSERT INTO v995_top (game_id, leader_least, leader_most) VALUES
        (100, 200000000, 800000000),    -- Tài Xỉu
        (2009, 150000000, 600000000),   -- Xóc Đĩa
        (3012, 50000000, 200000000),    -- Bầu Cua Bonus
        (602, 50000000, 200000000),     -- Tam Hoa
        (199, 20000000, 80000000),      -- Mini Poker
        (2202, 20000000, 80000000),     -- Kim Cương
        (206, 20000000, 60000000),      -- Trên Dưới
        (2001, 10000000, 50000000),     -- Tiến Lên
        (3001, 10000000, 50000000),     -- Tiến Lên đếm lá
        (2002, 10000000, 50000000),     -- Sâm
        (2004, 10000000, 50000000),     -- Mậu Binh
        (2005, 10000000, 50000000),     -- Liêng
        (6, 10000000, 50000000),        -- Poker
        (2007, 10000000, 50000000),     -- Xì Tố
        (2008, 10000000, 50000000),     -- Phỏm
        (603, 10000000, 50000000),      -- Catte
        (604, 10000000, 50000000);      -- Cào Rùa

    -- The games that keep a top of their own.
    SELECT string_agg(g.game_id::text, ', ' ORDER BY g.game_id) INTO kept
      FROM game.bot_game_settings AS g
      JOIN v995_top AS t ON t.game_id = g.game_id
     WHERE g.version = standing AND (g.racers > 0 OR g.top_on IS NOT NULL OR g.leader_least IS NOT NULL OR g.leader_most IS NOT NULL);
    IF kept IS NOT NULL THEN
        RAISE NOTICE 'V995: the standing bot settings version % gives these games a top already: kept as they are: %', standing, kept;
        DELETE FROM v995_top AS t
         USING game.bot_game_settings AS g
         WHERE g.version = standing AND g.game_id = t.game_id
           AND (g.racers > 0 OR g.top_on IS NOT NULL OR g.leader_least IS NOT NULL OR g.leader_most IS NOT NULL);
    END IF;

    IF NOT EXISTS (SELECT 1 FROM v995_top) THEN
        RAISE NOTICE 'V995: no game left to give a top: no version made';
        RETURN;
    END IF;

    SELECT v.reserve INTO names FROM game.bot_settings_version AS v WHERE v.version = standing;
    SELECT coalesce((SELECT sum(g.racers) FROM game.bot_game_settings AS g WHERE g.version = standing), 0) + 20 * (SELECT count(*) FROM v995_top) INTO racing;
    IF racing > names * 0.4 THEN
        RAISE EXCEPTION 'V995: the virtual tops would race % of the % names a day: every host would refuse the version', racing, names;
    END IF;

    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
    VALUES (newest + 1, newest, now() + interval '90 seconds', names, NULL, 'Every ranking has its virtual people (V995)');

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, g.game_id, g.visible, g.seats_size, g.seats_stay, g.guests_size, g.guests_stay, g.day_permille,
           CASE WHEN t.game_id IS NULL THEN g.racers ELSE 20 END,
           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
           g.history_lines, g.tip_every_seconds, g.tips_per_minute,
           CASE WHEN t.game_id IS NULL THEN g.top_on ELSE true END, coalesce(t.leader_least, g.leader_least), coalesce(t.leader_most, g.leader_most)
      FROM game.bot_game_settings AS g
      LEFT JOIN v995_top AS t ON t.game_id = g.game_id
     WHERE g.version = standing;

    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
    SELECT newest + 1, t.game_id, true, 0, 20, 0, 20,
           ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
           NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, true, t.leader_least, t.leader_most
      FROM v995_top AS t
     WHERE NOT EXISTS (SELECT 1 FROM game.bot_game_settings AS g WHERE g.version = standing AND g.game_id = t.game_id);
END
$$;
