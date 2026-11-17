-- V441 (stamp 20261118100100): the bot settings' first version — what the game hosts ran with before (docs/THIET-KE-QUAN-LY-BOT.md §4.2):
--   * the crowd's reserve and each game's places and racers: deploy/compose.yml's Crowd__Reserve and Crowd__Uses__* lines as they were
--     after game/live-polish-3 (the C5 pages' guests at 200), written out here; the deploy that brings this version takes those lines
--     out of the compose file, so the database is the one source;
--   * each game's day: the shared day every game scaled by (CrowdDay.Shared) — the same doubles, so every name shows as it did;
--   * each game's other knobs: the constants and compose defaults its code had (bet share, audience peak, chat, tips, history, top).
-- Effective from the past, by nobody (created_by null): it holds the moment it lands. Live-safe: rows in V440's tables.

INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
VALUES (1, NULL, '2026-01-01T00:00:00Z', 25000, NULL, 'Bản gieo: compose + hằng số trong mã (V441)');

INSERT INTO game.bot_game_settings (
    version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
    per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched, history_lines,
    tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
VALUES
    (1, 9, true, 120, 5, 63, 4, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 0, NULL, 92, 100, true, 1200, 20, true, 20, NULL, NULL, NULL, NULL, NULL),
    (1, 12, true, 14, 14, 90, 6.4, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 0, NULL, 57, 100, true, 15, 20, true, 20, NULL, NULL, NULL, NULL, NULL),
    (1, 14, true, 74, 5, 91, 4, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 120, NULL, 92, 1000, true, 1200, 20, true, 20, NULL, NULL, true, 200000000, 500000000),
    (1, 16, true, 14, 14, 90, 6.4, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 57, 100, true, 15, 20, true, 20, NULL, NULL, true, 15000000, 40000000),
    (1, 302, true, 0, 20, 40, 15, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, NULL, 100, true, 600, 20, true, 30, NULL, NULL, true, 300000000, 1000000000),
    (1, 303, true, 0, 20, 60, 15, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, NULL, 100, true, 600, 20, true, 30, NULL, NULL, true, 300000000, 1000000000),
    (1, 305, true, 150, 20, 500, 15, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 90, 100, true, 1200, 20, true, 50, 15, 24, true, 200000000, 800000000),
    (1, 306, true, 0, 20, 700, 20, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 90, 100, true, 1200, 20, true, 50, 15, 24, true, 200000000, 800000000),
    (1, 320, true, 0, 20, 200, 15, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 90, 100, true, 1200, 20, true, 50, 12, 24, true, 200000000, 800000000),
    (1, 321, true, 0, 20, 200, 15, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 90, 100, true, 1200, 20, true, 50, 12, 24, true, 200000000, 800000000),
    (1, 322, true, 0, 20, 200, 15, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 90, 100, true, 1200, 20, true, 50, 12, 24, true, 200000000, 800000000),
    (1, 323, true, 0, 20, 200, 15, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 90, 100, true, 1200, 20, true, 50, 12, 24, true, 200000000, 800000000),
    (1, 324, true, 0, 20, 200, 15, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 90, 100, true, 1200, 20, true, 50, 12, 24, true, 200000000, 800000000),
    (1, 327, true, 0, 20, 200, 15, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 90, 100, true, 1200, 20, true, 50, 12, 24, true, 200000000, 800000000),
    (1, 329, true, 0, 20, 200, 15, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 90, 100, true, 1200, 20, true, 50, 12, 24, true, 200000000, 800000000),
    (1, 400, true, 24, 14, 0, 20, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 0, 3, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL),
    (1, 404, true, 13, 5.5, 90, 5, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 90, 1000, true, 1200, 20, true, 40, NULL, NULL, true, 300000000, 1000000000),
    (1, 407, true, 13, 5.5, 90, 5, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 92, 1000, true, 1200, 20, true, 40, NULL, NULL, true, 300000000, 1000000000),
    (1, 415, true, 13, 5.5, 90, 5, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 92, 1000, true, 1200, 20, true, 40, NULL, NULL, true, 300000000, 1000000000),
    (1, 420, true, 13, 5.5, 90, 5, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 92, 1000, true, 1200, 20, true, 40, NULL, NULL, true, 300000000, 1000000000),
    (1, 422, true, 12, 10, 0, 20, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 85, NULL, true, 1200, 20, true, 40, NULL, NULL, true, 300000000, 1000000000),
    (1, 427, true, 13, 5.5, 90, 5, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 92, 1000, true, 1200, 20, true, 40, NULL, NULL, true, 300000000, 1000000000),
    (1, 501, true, 12, 15, 70, 6, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 55, 100, true, 1200, 20, true, 50, NULL, NULL, true, 20000000, 80000000),
    (1, 506, true, 14, 14, 90, 6.4, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 60, 100, true, 1200, 20, true, 50, NULL, NULL, true, 20000000, 80000000),
    (1, 507, true, 11, 14, 90, 6.4, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 57, 100, true, 1200, 20, true, 25, NULL, NULL, true, 15000000, 40000000),
    (1, 508, true, 12, 15, 70, 6, ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20, NULL, 55, 100, true, 1200, 20, true, 30, NULL, NULL, true, 20000000, 80000000);
