-- Volta S 325's bots (docs/THIET-KE-VOLTA.md §B.5.9; docs/THIET-KE-QUAN-LY-BOT.md §16.1): a NEW bot settings version on the newest, its
-- number reckoned when it runs; every game of the newest version not cancelled copied; game 325's row added — by nobody (created_by NULL),
-- in force 90 s after it runs, as the admin page's. Never a row into the version in force: a running host reads only newer versions.
-- 325 (Q-V9, as 313, the owner's answer of 2026-11-18: a proposal, measured nowhere): 200 guests standing at the evening peak for 15 minutes each,
-- no seats, the live pages' day; 80 % of them bet a round; 20 racers, the leader ending the day with 200–800 million; 600 lines an hour,
-- no icon (the page draws none), talking to nobody too; the room's 50 lines to a page that comes; no tip (the page has none).
WITH newest AS (SELECT max(version) AS v FROM game.bot_settings_version),
     standing AS (SELECT max(s.version) AS v FROM game.bot_settings_version s
                   WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel c WHERE c.version = s.version)),
     made AS (INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
              SELECT newest.v + 1, newest.v, now() + interval '90 seconds',
                     (SELECT reserve FROM game.bot_settings_version WHERE version = standing.v), NULL, 'gid 325: Volta S (V459)'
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
   AND g.game_id <> 325
UNION ALL
SELECT made.version, 325, true, 0, 20, 200, 15,
       ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
       NULL, 80, 100, true, 600, 0, true, 50, NULL, NULL, true, 200000000, 800000000
  FROM made;
