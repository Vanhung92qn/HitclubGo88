-- V453 — Baccarat Long Bảo (gid 328, the C5 table 77779; docs/THIET-KE-BACCARAT-LONG-BAO.md §7.5) joins the bot settings: a NEW version on the
-- newest (docs/THIET-KE-QUAN-LY-BOT.md §16.1; its number reckoned when it runs, never written), every game of the newest version not cancelled
-- copied, and game 328's row — Baccarat Live 324's of the seed (V441) as it is (the owner's Q10 of 2026-11-18: the C5 standard): 200 standing
-- guests staying 15 minutes, 324's day, 20 racers, 9 guests in 10 bet, an audience of 100, the chat on at 1 200 lines an hour, rare icons,
-- talking with nobody watching, 50 lines kept, a virtual tip every 12 s and 24 a minute at most, the top on with a leader of 200–800 million.
-- By nobody (created_by NULL), in force 90 s after it runs, as a save of the page.
WITH newest AS (SELECT max(version) AS v FROM game.bot_settings_version),
     standing AS (SELECT max(s.version) AS v FROM game.bot_settings_version s
                   WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel c WHERE c.version = s.version)),
     made AS (INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
              SELECT newest.v + 1, newest.v, now() + interval '90 seconds',
                     (SELECT reserve FROM game.bot_settings_version WHERE version = standing.v), NULL, 'gid 328: Baccarat Long Bảo (V453)'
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
SELECT made.version, 328, true, 0, 20, 200, 15,
       ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
       NULL, 90, 100, true, 1200, 20, true, 50, 12, 24, true, 200000000, 800000000
  FROM made;
