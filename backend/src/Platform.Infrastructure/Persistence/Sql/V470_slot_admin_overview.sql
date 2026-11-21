-- V470 (stamp 20261122000000): the admin's Slot section, part one — its overview and who is playing now (docs/THIET-KE-ADMIN-SLOT.md §5,
-- step B; owner 2026-11-21, S1). One section for the seventeen slot games: the spin games of game.slot_spin (Mini Slot, the big slots) and
-- the play sessions of the cc30 family (game.cc30_slot_session). Read-only, P8. Games are found by their pools, never named here (§3: the
-- family's layer writes no gid); the page knows how to draw each one.
--
--   * game.slot_admin_seen(p_shown): a step's shown as a page may see it while its session is open — without the keys After, Winner and
--     Reveals at any depth, under which every version keeps what it drew ahead and the player has not seen (§7.1, §7.2). A finished
--     session's shown is whole: nothing in it is still to come.
--   * game.slot_admin_overview(p_from, p_to, p_active_since, p_waiting_before, p_gamble_before): each game's tile for the business day
--     [p_from, p_to) — 🔴 its bounds are the admin process's, from the business calendar (CLAUDE.md rule 14), never SQL's — its switch
--     and levers, the people's plays and money, the bots', X2, the pools, who plays since p_active_since, the sessions waiting (those
--     untouched since p_waiting_before apart) and the gambles playing (those untouched since p_gamble_before apart).
--   * game.slot_admin_live(p_from, p_active_since): every person who played any of the games since p_active_since, newest first (100 at
--     the most): their business day in that game so far and their last plays — a spin game's last spins, a cc30 game's latest session
--     with its newest step (seen as above while it is open).
-- A person is a player whose kind is not a bot's (2), as V174 counts them. What a person put in: a spin's total bet unless it was free
-- (V222); a session's total bet. What they were paid: a spin's lines, bonus round and pop; everything a session paid (V280: won).
--
-- Every function: owned by admin_board_reader (NOLOGIN, V140), EXECUTE to backoffice_app alone (the helper: to admin_board_reader alone);
-- the reader gets the columns it reads beyond V171–V350's grants. game.cc30_slot_session.state stays unread here (§7: only V474's).
-- Live-safe: functions and grants; no table touched.

-- ---------------------------------------------------------------------------------------------------
-- A step's shown as a page may see it while its session is open.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.slot_admin_seen(p_shown jsonb) RETURNS jsonb
    LANGUAGE plpgsql
    IMMUTABLE
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen jsonb;
    k text;
    v jsonb;
BEGIN
    IF jsonb_typeof(p_shown) = 'object' THEN
        seen := '{}'::jsonb;
        FOR k, v IN SELECT e.key, e.value FROM jsonb_each(p_shown) AS e LOOP
            IF k NOT IN ('After', 'Winner', 'Reveals') THEN
                seen := seen || jsonb_build_object(k, game.slot_admin_seen(v));
            END IF;
        END LOOP;
        RETURN seen;
    END IF;

    IF jsonb_typeof(p_shown) = 'array' THEN
        RETURN coalesce((SELECT jsonb_agg(game.slot_admin_seen(e.value) ORDER BY e.n)
                           FROM jsonb_array_elements(p_shown) WITH ORDINALITY AS e(value, n)), '[]'::jsonb);
    END IF;

    RETURN p_shown;
END;
$$;

REVOKE ALL ON FUNCTION game.slot_admin_seen(jsonb) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.slot_admin_seen(jsonb) TO admin_board_reader;
ALTER FUNCTION game.slot_admin_seen(jsonb) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- Each game's tile for a business day.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.slot_admin_overview(
    p_from timestamptz, p_to timestamptz, p_active_since timestamptz, p_waiting_before timestamptz, p_gamble_before timestamptz) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH spins AS (
        SELECT s.game_id, s.player_id, p.kind = 2 AS bot,
               CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END AS bet,
               s.won + s.bonus_won + s.jackpot_won AS paid,
               s.jackpot_won, s.free_spin, s.bonus_multiplier IS NOT NULL AS bonus, s.created_at
          FROM game.slot_spin AS s
          JOIN identity.player AS p ON p.id = s.player_id
         WHERE s.created_at >= p_from AND s.created_at < p_to
    ),
    sessions AS (
        SELECT s.id, s.game_id, s.player_id, s.total_bet, s.won
          FROM game.cc30_slot_session AS s
          JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
         WHERE s.opened_at >= p_from AND s.opened_at < p_to
    ),
    tiles AS (
        SELECT g.game_id, jsonb_build_object(
                   'gameId', g.game_id,
                   'family', 'spin',
                   'open', coalesce((SELECT sw.open FROM game.game_switch AS sw WHERE sw.game_id = g.game_id), false),
                   'autoLoseBp', coalesce((SELECT l.auto_lose_bp FROM game.slot_lever AS l WHERE l.game_id = g.game_id), 0),
                   'gambleLoseBp', coalesce((SELECT l.gamble_lose_bp FROM game.slot_lever AS l WHERE l.game_id = g.game_id), 0),
                   'botsOn', coalesce((SELECT b.enabled FROM game.slot_bots AS b WHERE b.game_id = g.game_id), false),
                   'ordersWaiting', (SELECT count(*) FROM game.slot_force AS f WHERE f.game_id = g.game_id AND f.status = 1),
                   'people', (SELECT jsonb_build_object(
                                         'plays', count(*), 'players', count(DISTINCT s.player_id),
                                         'bet', coalesce(sum(s.bet), 0), 'paid', coalesce(sum(s.paid), 0),
                                         'pops', count(*) FILTER (WHERE s.jackpot_won > 0), 'popped', coalesce(sum(s.jackpot_won), 0),
                                         'free', count(*) FILTER (WHERE s.free_spin), 'bonus', count(*) FILTER (WHERE s.bonus))
                                FROM spins AS s WHERE s.game_id = g.game_id AND NOT s.bot),
                   'bots', (SELECT jsonb_build_object(
                                       'plays', count(*), 'players', count(DISTINCT s.player_id),
                                       'bet', coalesce(sum(s.bet), 0), 'paid', coalesce(sum(s.paid), 0))
                              FROM spins AS s WHERE s.game_id = g.game_id AND s.bot),
                   'playing', (SELECT count(DISTINCT s.player_id) FROM spins AS s
                                WHERE s.game_id = g.game_id AND NOT s.bot AND s.created_at >= p_active_since),
                   'gambles', (SELECT jsonb_build_object(
                                          'ended', count(*) FILTER (WHERE x.status <> 2),
                                          'staked', coalesce(sum(x.base) FILTER (WHERE x.status <> 2), 0),
                                          'paid', coalesce(sum(x.credit) FILTER (WHERE x.status = 3), 0),
                                          'playing', count(*) FILTER (WHERE x.status = 2),
                                          'held', coalesce(sum(x.credit) FILTER (WHERE x.status = 2), 0),
                                          'stale', count(*) FILTER (WHERE x.status = 2 AND x.last_step_at < p_gamble_before))
                                 FROM game.slot_gamble AS x
                                 JOIN identity.player AS p ON p.id = x.player_id AND p.kind <> 2
                                WHERE x.game_id = g.game_id
                                  AND (x.status = 2 OR (x.ended_at >= p_from AND x.ended_at < p_to))),
                   'freeSpinsHeld', (SELECT coalesce(sum(f.remaining), 0) FROM game.slot_free_spin AS f WHERE f.game_id = g.game_id),
                   'pools', (SELECT jsonb_build_object(
                                        'count', count(*),
                                        'top', max(greatest(coalesce(a.balance, 0), p.seed)),
                                        'underSeed', count(*) FILTER (WHERE a.balance < p.seed))
                               FROM game.slot_pool AS p
                               LEFT JOIN ledger.account AS a ON a.kind = 28 AND a.owner_id = p.id
                              WHERE p.game_id = g.game_id)) AS tile
          FROM (SELECT DISTINCT p.game_id FROM game.slot_pool AS p) AS g
        UNION ALL
        SELECT g.game_id, jsonb_build_object(
                   'gameId', g.game_id,
                   'family', 'cc30',
                   'open', coalesce((SELECT sw.open FROM game.game_switch AS sw WHERE sw.game_id = g.game_id), false),
                   'autoLoseBp', coalesce((SELECT l.auto_lose_bp FROM game.cc30_slot_lever AS l WHERE l.game_id = g.game_id), 0),
                   'ordersWaiting', (SELECT count(*) FROM game.cc30_slot_force AS f WHERE f.game_id = g.game_id AND f.status = 1),
                   'people', (SELECT jsonb_build_object(
                                         'plays', count(*), 'players', count(DISTINCT s.player_id),
                                         'bet', coalesce(sum(s.total_bet), 0), 'paid', coalesce(sum(s.won), 0),
                                         'pops', coalesce(sum(t.pops), 0), 'popped', coalesce(sum(t.popped), 0))
                                FROM sessions AS s
                                LEFT JOIN LATERAL (SELECT count(*) AS pops, sum(st.jackpot_won + st.boost) AS popped
                                                     FROM game.cc30_slot_step AS st
                                                    WHERE st.session_id = s.id AND st.jackpot_tier IS NOT NULL) AS t ON true
                               WHERE s.game_id = g.game_id),
                   'playing', (SELECT count(DISTINCT s.player_id)
                                 FROM game.cc30_slot_session AS s
                                 JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
                                WHERE s.game_id = g.game_id AND s.stepped_at >= p_active_since),
                   'waiting', (SELECT jsonb_build_object(
                                          'count', count(*),
                                          'bet', coalesce(sum(s.total_bet), 0),
                                          'stale', count(*) FILTER (WHERE s.stepped_at < p_waiting_before))
                                 FROM game.cc30_slot_session AS s
                                WHERE s.game_id = g.game_id AND s.status = 1),
                   'pools', (SELECT jsonb_build_object(
                                        'count', count(*),
                                        'top', max(greatest(coalesce(a.balance, 0), p.seed)),
                                        'underSeed', count(*) FILTER (WHERE a.balance < p.seed))
                               FROM game.cc30_slot_pool AS p
                               LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
                              WHERE p.game_id = g.game_id)) AS tile
          FROM (SELECT DISTINCT p.game_id FROM game.cc30_slot_pool AS p) AS g
    )
    SELECT coalesce(jsonb_agg(t.tile ORDER BY t.game_id), '[]'::jsonb) FROM tiles AS t;
$$;

REVOKE ALL ON FUNCTION game.slot_admin_overview(timestamptz, timestamptz, timestamptz, timestamptz, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.slot_admin_overview(timestamptz, timestamptz, timestamptz, timestamptz, timestamptz) TO backoffice_app;
ALTER FUNCTION game.slot_admin_overview(timestamptz, timestamptz, timestamptz, timestamptz, timestamptz) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- Who is playing now, in any of the games.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.slot_admin_live(p_from timestamptz, p_active_since timestamptz) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH active AS (
        SELECT a.player_id, a.game_id, a.family, a.last_at
          FROM (SELECT s.player_id, s.game_id, 'spin' AS family, max(s.created_at) AS last_at
                  FROM game.slot_spin AS s
                  JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
                 WHERE s.created_at >= p_active_since
                 GROUP BY s.player_id, s.game_id
                UNION ALL
                SELECT s.player_id, s.game_id, 'cc30', max(s.stepped_at)
                  FROM game.cc30_slot_session AS s
                  JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
                 WHERE s.stepped_at >= p_active_since
                 GROUP BY s.player_id, s.game_id) AS a
         ORDER BY a.last_at DESC, a.player_id, a.game_id
         LIMIT 100
    ),
    bots AS (
        SELECT s.game_id, count(DISTINCT s.player_id) AS bots
          FROM game.slot_spin AS s
          JOIN identity.player AS p ON p.id = s.player_id AND p.kind = 2
         WHERE s.created_at >= p_active_since
         GROUP BY s.game_id
    )
    SELECT jsonb_build_object(
        'botsByGame', coalesce((SELECT jsonb_object_agg(b.game_id, b.bots) FROM bots AS b), '{}'::jsonb),
        'players', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'playerId', a.player_id,
                       'username', p.username,
                       'displayName', p.display_name,
                       'test', p.is_test_account OR coalesce(p.label = 6, false),
                       'gameId', a.game_id,
                       'family', a.family,
                       'lastAt', a.last_at,
                       'day', CASE a.family WHEN 'spin' THEN d.day ELSE c.day END,
                       'recent', CASE a.family WHEN 'spin' THEN r.spins ELSE NULL END,
                       'session', CASE a.family WHEN 'cc30' THEN x.session ELSE NULL END) ORDER BY a.last_at DESC, a.player_id, a.game_id)
              FROM active AS a
              JOIN identity.player AS p ON p.id = a.player_id
              LEFT JOIN LATERAL (
                  SELECT jsonb_build_object('plays', count(*), 'bet', coalesce(sum(CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END), 0),
                                            'paid', coalesce(sum(s.won + s.bonus_won + s.jackpot_won), 0)) AS day
                    FROM game.slot_spin AS s
                   WHERE a.family = 'spin' AND s.player_id = a.player_id AND s.game_id = a.game_id AND s.created_at >= p_from) AS d ON true
              LEFT JOIN LATERAL (
                  SELECT jsonb_agg(jsonb_build_object(
                             'id', s.id, 'stake', s.stake, 'bet', CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END, 'symbols', s.symbols,
                             'won', s.won, 'bonusWon', s.bonus_won, 'jackpotWon', s.jackpot_won, 'free', s.free_spin,
                             'freeSpinsWon', s.free_spins_won, 'source', s.outcome_from, 'at', s.created_at) ORDER BY s.id DESC) AS spins
                    FROM (SELECT * FROM game.slot_spin AS s
                           WHERE a.family = 'spin' AND s.player_id = a.player_id AND s.game_id = a.game_id AND s.created_at >= p_from
                           ORDER BY s.id DESC
                           LIMIT 12) AS s) AS r ON true
              LEFT JOIN LATERAL (
                  SELECT jsonb_build_object('plays', count(*), 'bet', coalesce(sum(s.total_bet), 0), 'paid', coalesce(sum(s.won), 0)) AS day
                    FROM game.cc30_slot_session AS s
                   WHERE a.family = 'cc30' AND s.player_id = a.player_id AND s.game_id = a.game_id AND s.opened_at >= p_from) AS c ON true
              LEFT JOIN LATERAL (
                  SELECT jsonb_build_object(
                             'id', s.id, 'betLevel', s.bet_level, 'extraLevel', s.extra_level, 'bet', s.total_bet, 'won', s.won,
                             'version', s.version, 'open', s.status = 1, 'nextCommand', s.next_command, 'source', s.outcome_from,
                             'openedAt', s.opened_at, 'steppedAt', s.stepped_at,
                             'step', (SELECT jsonb_build_object(
                                                 'version', st.version, 'command', st.command, 'argument', st.argument,
                                                 'won', st.won, 'jackpotTier', st.jackpot_tier, 'jackpotWon', st.jackpot_won, 'boost', st.boost,
                                                 'shown', CASE WHEN s.status = 1 THEN game.slot_admin_seen(st.shown) ELSE st.shown END)
                                        FROM game.cc30_slot_step AS st
                                       WHERE st.session_id = s.id AND st.version = s.version)) AS session
                    FROM game.cc30_slot_session AS s
                   WHERE a.family = 'cc30' AND s.player_id = a.player_id AND s.game_id = a.game_id
                   ORDER BY s.id DESC
                   LIMIT 1) AS x ON true), '[]'::jsonb));
$$;

REVOKE ALL ON FUNCTION game.slot_admin_live(timestamptz, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.slot_admin_live(timestamptz, timestamptz) TO backoffice_app;
ALTER FUNCTION game.slot_admin_live(timestamptz, timestamptz) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- What the reader reads beyond V171–V350's grants. Never game.cc30_slot_session.state (§7: V474's alone).
-- ---------------------------------------------------------------------------------------------------
GRANT SELECT (version, next_command) ON game.cc30_slot_session TO admin_board_reader;
GRANT SELECT (command, argument, shown, created_at) ON game.cc30_slot_step TO admin_board_reader;
GRANT SELECT (last_step_at, ended_at) ON game.slot_gamble TO admin_board_reader;
