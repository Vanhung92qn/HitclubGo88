-- V455: Roulette C5's bots (gid 435; docs/THIET-KE-ROULETTE-C5.md §7, docs/THIET-KE-QUAN-LY-BOT.md §16). A NEW version of the bot
-- settings, on the newest (its number reckoned when it runs, never written): every game of the newest version not cancelled copied, and
-- game 435's row added — the C5 pages' numbers, as 324's in V441: guests 200 at the evening's peak staying 15 minutes, 20 racers, the
-- live pages' day, 90 % of the guests betting a round, an audience peak of 100 (CrowdDay.SeedPeak has 435), chat on at 1 200 lines an
-- hour talking whether watched or not, 20 per mille of icons, a history of 50, a tip turn every 12 s with 24 a minute at most, a top whose
-- leader ends the day with 200–800 million. By nobody (created_by NULL), held 90 s after it runs, as the page saves one.
WITH newest AS (SELECT max(version) AS v FROM game.bot_settings_version),
     standing AS (SELECT max(s.version) AS v FROM game.bot_settings_version s
                   WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel c WHERE c.version = s.version)),
     made AS (INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
              SELECT newest.v + 1, newest.v, now() + interval '90 seconds',
                     (SELECT reserve FROM game.bot_settings_version WHERE version = standing.v), NULL, 'gid 435: Roulette C5 (V455)'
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
SELECT made.version, 435, true, 0, 20, 200, 15,
       ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
       NULL, 90, 100, true, 1200, 20, true, 50, 12, 24, true, 200000000, 800000000
  FROM made;
