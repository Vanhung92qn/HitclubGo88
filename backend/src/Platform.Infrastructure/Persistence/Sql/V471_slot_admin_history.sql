-- V471 (stamp 20261122001000): the admin's Slot section, part two — the history of spins and sessions and one of them replayed
-- (docs/THIET-KE-ADMIN-SLOT.md §5, step C). Read-only, P8. The raw rows only: a spin or a session older than the compaction's 30 days is gone
-- with its transactions (V171, V281); the section's statistics keep its day (V472).
--
--   * game.slot_admin_plays(p_from, p_to, p_games, p_search, p_level, p_source, p_bots, p_pops, p_least_paid, p_offset, p_limit): the spins
--     and the sessions of [p_from, p_to) — 🔴 instants the admin process gives from the business calendar (CLAUDE.md rule 14) — newest
--     first, a page and how many there are, filtered by games (null: every one), by a player (a name, a display name or a number), by the
--     level (a spin's stake, a session's bet level), by where the outcome came from (1 drawn, 2 an order, 3 the auto-lose), by people or
--     bots (false: people), by a pop, by what it paid at the least. A spin opens at its moment, a session at its paid spin's.
--   * game.slot_admin_spin(p_id): one spin as the page replays it — its grid, lines, bonus round, free spins and the chain they link
--     (free_spins_from, V220), its X2 pick by pick, the order it applied.
--   * game.slot_admin_session(p_id): one cc30 session as the page replays it — its client id (the frames' id), every step in order with its money and its shown (an open
--     session's without what it drew ahead: game.slot_admin_seen, V470, §7.2), the order its paid spin applied.
-- The same people and money as V470: a person is a player whose kind is not a bot's (2); a spin's bet is nothing when it was free.
--
-- Every function: SECURITY DEFINER owned by admin_board_reader (NOLOGIN, V140), EXECUTE to backoffice_app alone; the reader gets the columns
-- it reads beyond V171–V470's grants. game.cc30_slot_session.state stays unread here (§7: only V474's). Live-safe: functions and grants.

CREATE FUNCTION game.slot_admin_plays(
    p_from timestamptz, p_to timestamptz, p_games smallint[], p_search text, p_level bigint, p_source smallint, p_bots boolean,
    p_pops boolean, p_least_paid bigint, p_offset integer, p_limit integer) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH who AS (
        SELECT p.id, p.username, p.display_name, p.kind, p.is_test_account OR coalesce(p.label = 6, false) AS test
          FROM identity.player AS p
         WHERE (p_bots AND p.kind = 2 OR NOT p_bots AND p.kind <> 2)
           AND (p_search IS NULL OR p.username ILIKE '%' || p_search || '%' OR p.display_name ILIKE '%' || p_search || '%' OR p.id::text = p_search)
    ),
    plays AS (
        SELECT 'spin' AS family, s.id, s.game_id, s.player_id, s.stake AS level, 0 AS extra_level,
               CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END AS bet, s.won + s.bonus_won + s.jackpot_won AS paid,
               (s.jackpot_won > 0)::integer AS pops, s.jackpot_won AS popped, s.outcome_from AS source, s.created_at AS at,
               jsonb_build_object('free', s.free_spin, 'bonus', s.bonus_multiplier IS NOT NULL, 'freeSpinsWon', s.free_spins_won,
                                  'gamble', EXISTS (SELECT 1 FROM game.slot_gamble AS g WHERE g.spin_id = s.id)) AS extra
          FROM game.slot_spin AS s
          JOIN who AS w ON w.id = s.player_id
         WHERE s.created_at >= p_from AND s.created_at < p_to AND (p_games IS NULL OR s.game_id = ANY (p_games))
        UNION ALL
        SELECT 'cc30', s.id, s.game_id, s.player_id, s.bet_level, s.extra_level, s.total_bet, s.won,
               coalesce(t.pops, 0)::integer, coalesce(t.popped, 0), s.outcome_from, s.opened_at,
               jsonb_build_object('open', s.status = 1, 'steps', s.version, 'nextCommand', s.next_command)
          FROM game.cc30_slot_session AS s
          JOIN who AS w ON w.id = s.player_id
          LEFT JOIN LATERAL (SELECT count(*) AS pops, sum(st.jackpot_won + st.boost) AS popped
                               FROM game.cc30_slot_step AS st
                              WHERE st.session_id = s.id AND st.jackpot_tier IS NOT NULL) AS t ON true
         WHERE s.opened_at >= p_from AND s.opened_at < p_to AND (p_games IS NULL OR s.game_id = ANY (p_games))
    ),
    kept AS (
        SELECT x.*
          FROM plays AS x
         WHERE (p_level IS NULL OR x.level = p_level)
           AND (p_source IS NULL OR x.source = p_source)
           AND (NOT coalesce(p_pops, false) OR x.pops > 0)
           AND (p_least_paid IS NULL OR x.paid >= p_least_paid)
    )
    SELECT jsonb_build_object(
        'total', (SELECT count(*) FROM kept),
        'sums', (SELECT jsonb_build_object('bet', coalesce(sum(k.bet), 0), 'paid', coalesce(sum(k.paid), 0), 'pops', coalesce(sum(k.pops), 0))
                   FROM kept AS k),
        'lines', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'family', k.family, 'id', k.id, 'gameId', k.game_id,
                       'playerId', k.player_id, 'username', w.username, 'displayName', w.display_name, 'test', w.test, 'bot', w.kind = 2,
                       'level', k.level, 'extraLevel', k.extra_level, 'bet', k.bet, 'paid', k.paid, 'pops', k.pops, 'popped', k.popped,
                       'source', k.source, 'at', k.at, 'extra', k.extra) ORDER BY k.at DESC, k.id DESC)
              FROM (SELECT * FROM kept ORDER BY at DESC, id DESC OFFSET greatest(p_offset, 0) LIMIT least(greatest(p_limit, 1), 200)) AS k
              JOIN who AS w ON w.id = k.player_id), '[]'::jsonb));
$$;

REVOKE ALL ON FUNCTION game.slot_admin_plays(timestamptz, timestamptz, smallint[], text, bigint, smallint, boolean, boolean, bigint, integer, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.slot_admin_plays(timestamptz, timestamptz, smallint[], text, bigint, smallint, boolean, boolean, bigint, integer, integer) TO backoffice_app;
ALTER FUNCTION game.slot_admin_plays(timestamptz, timestamptz, smallint[], text, bigint, smallint, boolean, boolean, bigint, integer, integer) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- One spin replayed.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.slot_admin_spin(p_id bigint) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
        'id', s.id, 'gameId', s.game_id,
        'player', jsonb_build_object('id', p.id, 'username', p.username, 'displayName', p.display_name,
                                     'test', p.is_test_account OR coalesce(p.label = 6, false), 'bot', p.kind = 2),
        'stake', s.stake, 'lines', s.lines, 'totalBet', s.total_bet, 'bet', CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END,
        'symbols', s.symbols, 'paidLines', s.paid_lines,
        'contribution', s.contribution, 'topUp', s.top_up, 'won', s.won, 'jackpotWon', s.jackpot_won,
        'free', s.free_spin, 'freeSpinsWon', s.free_spins_won, 'freeSpinsLeft', s.free_spins_left, 'freeSpinsFrom', s.free_spins_from,
        'stickyReels', s.sticky_reels, 'multiplier', s.multiplier,
        'bonusMultiplier', s.bonus_multiplier, 'bonusItems', s.bonus_items, 'bonusWon', s.bonus_won,
        'source', s.outcome_from, 'at', s.created_at,
        -- The spins of the chain this one feeds: the next spin that read the free spins it left, and so on (a chain is at most a few
        -- dozen spins; a free spin of another stake is another chain).
        'next', coalesce((
            WITH RECURSIVE chain AS (
                SELECT n.id, n.free_spins_from, 1 AS depth FROM game.slot_spin AS n WHERE n.free_spins_from = s.id
                UNION ALL
                SELECT n.id, n.free_spins_from, c.depth + 1 FROM game.slot_spin AS n JOIN chain AS c ON n.free_spins_from = c.id WHERE c.depth < 100
            )
            SELECT jsonb_agg(c.id ORDER BY c.depth) FROM chain AS c), '[]'::jsonb),
        'order', (SELECT jsonb_build_object('id', f.id, 'symbols', f.symbols, 'createdBy', f.created_by, 'createdAt', f.created_at)
                    FROM game.slot_force AS f WHERE f.applied_spin_id = s.id),
        'gamble', (SELECT jsonb_build_object(
                              'id', g.id, 'base', g.base, 'credit', g.credit, 'step', g.step, 'status', g.status, 'collectedBy', g.collected_by,
                              'createdAt', g.created_at, 'endedAt', g.ended_at,
                              'steps', coalesce((SELECT jsonb_agg(jsonb_build_object('step', x.step, 'won', x.won, 'before', x.credit_before,
                                                                                    'after', x.credit_after, 'steered', x.steered, 'at', x.at) ORDER BY x.step)
                                                   FROM game.slot_gamble_step AS x WHERE x.gamble_id = g.id), '[]'::jsonb))
                     FROM game.slot_gamble AS g WHERE g.spin_id = s.id))
      FROM game.slot_spin AS s
      JOIN identity.player AS p ON p.id = s.player_id
     WHERE s.id = p_id;
$$;

REVOKE ALL ON FUNCTION game.slot_admin_spin(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.slot_admin_spin(bigint) TO backoffice_app;
ALTER FUNCTION game.slot_admin_spin(bigint) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- One cc30 session replayed.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.slot_admin_session(p_id bigint) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
        'id', s.id, 'publicId', s.public_id, 'gameId', s.game_id,
        'player', jsonb_build_object('id', p.id, 'username', p.username, 'displayName', p.display_name,
                                     'test', p.is_test_account OR coalesce(p.label = 6, false), 'bot', p.kind = 2),
        'betLevel', s.bet_level, 'extraLevel', s.extra_level, 'coin', s.coin, 'bet', s.total_bet, 'won', s.won,
        'version', s.version, 'open', s.status = 1, 'nextCommand', s.next_command, 'source', s.outcome_from,
        'businessDay', s.business_day, 'openedAt', s.opened_at, 'steppedAt', s.stepped_at, 'finishedAt', s.finished_at,
        'order', (SELECT jsonb_build_object('id', f.id, 'kind', f.kind, 'tier', f.tier, 'createdBy', f.created_by, 'createdAt', f.created_at)
                    FROM game.cc30_slot_force AS f WHERE f.applied_session_id = s.id),
        'steps', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'version', t.version, 'command', t.command, 'argument', t.argument,
                       'won', t.won, 'jackpotTier', t.jackpot_tier, 'jackpotWon', t.jackpot_won, 'boost', t.boost,
                       'contribution', t.contribution, 'topUp', t.top_up, 'at', t.created_at,
                       'shown', CASE WHEN s.status = 1 THEN game.slot_admin_seen(t.shown) ELSE t.shown END) ORDER BY t.version)
              FROM game.cc30_slot_step AS t
             WHERE t.session_id = s.id), '[]'::jsonb))
      FROM game.cc30_slot_session AS s
      JOIN identity.player AS p ON p.id = s.player_id
     WHERE s.id = p_id;
$$;

REVOKE ALL ON FUNCTION game.slot_admin_session(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.slot_admin_session(bigint) TO backoffice_app;
ALTER FUNCTION game.slot_admin_session(bigint) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- What the reader reads beyond V171–V470's grants. Never game.cc30_slot_session.state (§7: V474's alone).
-- ---------------------------------------------------------------------------------------------------
GRANT SELECT (coin, business_day, public_id) ON game.cc30_slot_session TO admin_board_reader;
GRANT SELECT (contribution, top_up) ON game.cc30_slot_step TO admin_board_reader;
GRANT SELECT (credit_before, credit_after, at) ON game.slot_gamble_step TO admin_board_reader;
