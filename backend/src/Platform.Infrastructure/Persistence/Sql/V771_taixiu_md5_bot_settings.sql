-- V771: Tài Xỉu MD5's virtual table (gid 2100; Phiếu B M2, 2026-12-17; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §13,
-- docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the bot settings, on the newest (its number reckoned when it runs, never
-- written): every game of the newest version not cancelled copied, and game 2100's row added — guests 150 at the evening's peak staying
-- 15 minutes (the names it shows betting: display only, no money, no row), no seats, no racers, the live pages' day, 90 % of the guests
-- betting a round, an audience peak of 100 (CrowdDay.SeedPeak has 2100), chat on at 900 lines an hour talking whether watched or not;
-- no icons, history, tips nor top (the window has none). By nobody (created_by NULL), held 90 s after it runs, as the page saves one.
WITH newest AS (SELECT max(version) AS v FROM game.bot_settings_version),
     standing AS (SELECT max(s.version) AS v FROM game.bot_settings_version s
                   WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel c WHERE c.version = s.version)),
     made AS (INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
              SELECT newest.v + 1, newest.v, now() + interval '90 seconds',
                     (SELECT reserve FROM game.bot_settings_version WHERE version = standing.v), NULL, 'gid 2100: Tài Xỉu MD5 (V771)'
                FROM newest, standing
              RETURNING version)
INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                    per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                    history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
SELECT made.version, g.game_id, g.visible, g.seats_size, g.seats_stay, g.guests_size, g.guests_stay, g.day_permille, g.racers,
       g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
       g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
  FROM made, standing, game.bot_game_settings g
 WHERE g.version = standing.v
UNION ALL
SELECT made.version, 2100, true, 0, 20, 150, 15,
       ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 0,
       NULL, 90, 100, true, 900, NULL, true, NULL, NULL, NULL, NULL, NULL, NULL
  FROM made;
