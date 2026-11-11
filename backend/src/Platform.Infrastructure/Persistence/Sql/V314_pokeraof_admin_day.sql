-- Poker AOF's admin page, version 2 (gid 426, docs/THIET-KE-POKER-AOF.md section 11.1): the business day, read through a SECURITY DEFINER
-- function as game.poker_admin_table is (V313) — the admin's role reads no hand directly. The day's start comes from the caller (the
-- business calendar, Asia/Ho_Chi_Minh, CLAUDE.md rule 14); nothing here takes a date of its own.
--
-- What it answers, every settled hand since p_since: the totals (hands, showdowns, rake — the house's whole take at these tables —, the
-- people's and the bots' net, the hands steered and by which lever); each level and size of table; the players (people and bots), the
-- most hands first; and a ten-minute series for the page's chart. Read only.

CREATE FUNCTION game.poker_admin_day(p_game_id smallint, p_since timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH hands AS (
        SELECT h.id, h.table_id, h.settled_at, h.rake, h.steered, h.showdown, h.big_blind, t.level, t.capacity
          FROM game.poker_hand AS h
          JOIN game.poker_table AS t ON t.id = h.table_id
         WHERE h.game_id = p_game_id AND h.status = 3 AND h.settled_at >= p_since
    ), seats AS (
        SELECT hs.hand_id, hs.player_id, hs.machine, hs.net, hs.rake, hs.action
          FROM game.poker_hand_seat AS hs
          JOIN hands AS h ON h.id = hs.hand_id
    ), per_hand AS (
        SELECT s.hand_id,
               coalesce(sum(s.net) FILTER (WHERE NOT s.machine), 0) AS people_net,
               coalesce(sum(s.net) FILTER (WHERE s.machine), 0) AS bots_net,
               count(*) FILTER (WHERE NOT s.machine) AS people
          FROM seats AS s
         GROUP BY s.hand_id
    ), totals AS (
        SELECT count(*) AS hands,
               count(*) FILTER (WHERE h.showdown) AS showdowns,
               count(*) FILTER (WHERE h.steered) AS steered,
               count(*) FILTER (WHERE p.people > 0) AS with_people,
               coalesce(sum(h.rake), 0) AS rake,
               coalesce(sum(p.people_net), 0) AS people_net,
               coalesce(sum(p.bots_net), 0) AS bots_net
          FROM hands AS h
          LEFT JOIN per_hand AS p ON p.hand_id = h.id
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'since', p_since,
        'hands', t.hands,
        'showdowns', t.showdowns,
        'steered', t.steered,
        'withPeople', t.with_people,
        'rake', t.rake,
        'peopleNet', t.people_net,
        'botsNet', t.bots_net,
        'levers', coalesce((
            SELECT jsonb_object_agg(x.lever::text, x.n)
              FROM (SELECT s.lever, count(*) AS n FROM game.poker_steer AS s JOIN hands AS h ON h.id = s.hand_id GROUP BY s.lever) AS x), '{}'::jsonb),
        'levels', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'level', x.level, 'capacity', x.capacity, 'bigBlind', x.big_blind, 'hands', x.hands, 'rake', x.rake,
                       'peopleNet', x.people_net, 'botsNet', x.bots_net, 'steered', x.steered) ORDER BY x.level, x.capacity)
              FROM (SELECT h.level, h.capacity, max(h.big_blind) AS big_blind, count(*) AS hands, sum(h.rake) AS rake,
                           coalesce(sum(p.people_net), 0) AS people_net, coalesce(sum(p.bots_net), 0) AS bots_net,
                           count(*) FILTER (WHERE h.steered) AS steered
                      FROM hands AS h LEFT JOIN per_hand AS p ON p.hand_id = h.id
                     GROUP BY h.level, h.capacity) AS x), '[]'::jsonb),
        'players', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'playerId', x.player_id, 'name', n.display_name, 'username', n.username, 'label', coalesce(n.label, n.kind),
                       'machine', x.machine, 'hands', x.hands, 'won', x.won, 'allIns', x.all_ins, 'net', x.net, 'rake', x.rake)
                       ORDER BY x.hands DESC, x.player_id)
              FROM (SELECT s.player_id, bool_or(s.machine) AS machine, count(*) AS hands, count(*) FILTER (WHERE s.net > 0) AS won,
                           count(*) FILTER (WHERE s.action = 1) AS all_ins, sum(s.net) AS net, sum(s.rake) AS rake
                      FROM seats AS s
                     GROUP BY s.player_id
                     ORDER BY count(*) DESC, s.player_id
                     LIMIT 50) AS x
              JOIN identity.player AS n ON n.id = x.player_id), '[]'::jsonb),
        'series', coalesce((
            SELECT jsonb_agg(jsonb_build_object('at', x.at, 'hands', x.hands, 'rake', x.rake, 'peopleNet', x.people_net, 'botsNet', x.bots_net)
                             ORDER BY x.at)
              FROM (SELECT date_bin(interval '10 minutes', h.settled_at, p_since) AS at, count(*) AS hands, sum(h.rake) AS rake,
                           coalesce(sum(p.people_net), 0) AS people_net, coalesce(sum(p.bots_net), 0) AS bots_net
                      FROM hands AS h LEFT JOIN per_hand AS p ON p.hand_id = h.id
                     GROUP BY 1) AS x), '[]'::jsonb))
      FROM totals AS t
$$;

-- V313 granted admin_board_reader the poker tables; identity.player's columns are V140's.
ALTER FUNCTION game.poker_admin_day(smallint, timestamptz) OWNER TO admin_board_reader;
REVOKE ALL ON FUNCTION game.poker_admin_day(smallint, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.poker_admin_day(smallint, timestamptz) TO backoffice_app;
