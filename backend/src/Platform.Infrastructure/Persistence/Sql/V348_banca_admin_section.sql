-- V348 (stamp 20261111141000): Bắn Cá's admin section, part one — its reads (docs/THIET-KE-BAN-CA.md §11.2; owner 2026-11-11: "Admin
-- chưa có thống kê, quản lý … các trang dành riêng cho bắn cá"). Read-only, P8. A real player is one whose kind is not a bot's (2), as
-- V346's board counts them; the guests of the desks are no rows at all. Money as the session rows and their batches hold it: a batch's
-- staked, won (its catches, a boss's awards, a pop — all into the escrow) and refunded; the players' loss is staked − refunded − won,
-- which the house and the two jackpots share.
--
--   * game.banca_admin_day(p_from, p_to): the activity between two instants — 🔴 the business day's, which the admin process computes
--     with the business calendar (CLAUDE.md rule 14), never SQL — by the batches written then: by room, every ten minutes, the fish
--     caught by kind, the bosses' awards, the pops, the players who played most, and the desks and people seated now.
--   * game.banca_admin_sessions(p_from, p_to, p_room, p_search, p_offset, p_limit): the sessions of the business days p_from..p_to,
--     newest first, of a room (null: every one), of the players whose name, display name or number p_search matches (null: anyone):
--     a page and how many there are.
--   * game.banca_admin_session(p_id): one session as the page opens it — its player (balance, lifetime net, latest IP), its money, its
--     batches minute by minute, its catches by kind and its best ones, its bullets by level, its pops, awards, lasers and frog guns.
--
-- Every function: SECURITY DEFINER owned by admin_board_reader (NOLOGIN, V140), EXECUTE to backoffice_app alone; the reader gets the
-- columns it reads beyond V341 and V346's grants. Live-safe: functions and grants only; no table touched.

CREATE FUNCTION game.banca_admin_day(p_from timestamptz, p_to timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH s AS (
        -- The sessions that may have played between the two instants: a session's batches are written while it is open.
        SELECT s.id, s.player_id, s.opened_at, d.room_kind
          FROM game.banca_session AS s
          JOIN game.banca_desk AS d ON d.id = s.desk_id
          JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
         WHERE s.opened_at < p_to AND (s.closed_at IS NULL OR s.closed_at >= p_from)
    ),
    b AS (
        SELECT s.room_kind, s.player_id, s.id AS session_id, b.written_at, b.shots, b.hits, b.caught,
               b.staked - b.refunded AS staked, b.won
          FROM s
          JOIN game.banca_batch AS b ON b.session_id = s.id
         WHERE b.written_at >= p_from AND b.written_at < p_to
    ),
    k AS (
        SELECT s.room_kind, k.fish_kind, k.bet, k.multiplier, k.won, k.via
          FROM s
          JOIN game.banca_kill AS k ON k.session_id = s.id
         WHERE k.killed_at >= p_from AND k.killed_at < p_to
    )
    SELECT jsonb_build_object(
        'from', p_from,
        'to', p_to,
        'now', clock_timestamp(),
        'rooms', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'room', r.room_kind,
                       'sessions', (SELECT count(*) FROM s WHERE s.room_kind = r.room_kind AND s.opened_at >= p_from),
                       'players', (SELECT count(DISTINCT b.player_id) FROM b WHERE b.room_kind = r.room_kind),
                       'shots', coalesce((SELECT sum(b.shots) FROM b WHERE b.room_kind = r.room_kind), 0)::bigint,
                       'hits', coalesce((SELECT sum(b.hits) FROM b WHERE b.room_kind = r.room_kind), 0)::bigint,
                       'caught', coalesce((SELECT sum(b.caught) FROM b WHERE b.room_kind = r.room_kind), 0)::bigint,
                       'staked', coalesce((SELECT sum(b.staked) FROM b WHERE b.room_kind = r.room_kind), 0)::bigint,
                       'won', coalesce((SELECT sum(b.won) FROM b WHERE b.room_kind = r.room_kind), 0)::bigint,
                       'rtpBp', r.rtp_bp) ORDER BY r.room_kind), '[]'::jsonb)
              FROM game.banca_room AS r
        ),
        'series', (
            SELECT coalesce(jsonb_agg(jsonb_build_object('at', t.at, 'staked', t.staked, 'won', t.won, 'shots', t.shots) ORDER BY t.at), '[]'::jsonb)
              FROM (SELECT p_from + make_interval(mins => floor(extract(epoch FROM b.written_at - p_from) / 600)::integer * 10) AS at,
                           sum(b.staked)::bigint AS staked, sum(b.won)::bigint AS won, sum(b.shots)::bigint AS shots
                      FROM b
                     GROUP BY 1) AS t
        ),
        'fish', (
            SELECT coalesce(jsonb_agg(jsonb_build_object('kind', f.fish_kind, 'caught', f.caught, 'won', f.won, 'best', f.best) ORDER BY f.won DESC, f.fish_kind), '[]'::jsonb)
              FROM (SELECT k.fish_kind, count(*) AS caught, sum(k.won)::bigint AS won, max(k.multiplier) AS best FROM k GROUP BY k.fish_kind) AS f
        ),
        'awards', (
            SELECT coalesce(jsonb_agg(jsonb_build_object('kind', a.kind, 'count', a.count, 'won', a.won) ORDER BY a.kind), '[]'::jsonb)
              FROM (SELECT w.kind, count(*) AS count, sum(w.won)::bigint AS won
                      FROM s
                      JOIN game.banca_award AS w ON w.session_id = s.id
                     WHERE w.won_at >= p_from AND w.won_at < p_to
                     GROUP BY w.kind) AS a
        ),
        'pops', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'id', x.id, 'room', x.room_kind, 'cause', x.cause, 'sessionId', x.session_id, 'playerId', p.id, 'player', p.display_name,
                       'username', p.username, 'bet', x.bet, 'amount', x.amount, 'ordered', x.pop_order IS NOT NULL, 'at', x.popped_at) ORDER BY x.id DESC), '[]'::jsonb)
              FROM game.banca_pop AS x
              JOIN game.banca_session AS ss ON ss.id = x.session_id
              JOIN identity.player AS p ON p.id = ss.player_id
             WHERE x.popped_at >= p_from AND x.popped_at < p_to
        ),
        'top', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'id', p.id, 'name', p.display_name, 'username', p.username, 'effLabel', coalesce(p.label, p.kind),
                       'sessions', t.sessions, 'shots', t.shots, 'staked', t.staked, 'won', t.won) ORDER BY t.staked DESC, p.id), '[]'::jsonb)
              FROM (SELECT b.player_id, count(DISTINCT b.session_id) AS sessions, sum(b.shots)::bigint AS shots,
                           sum(b.staked)::bigint AS staked, sum(b.won)::bigint AS won
                      FROM b
                     GROUP BY b.player_id
                     ORDER BY sum(b.staked) DESC
                     LIMIT 10) AS t
              JOIN identity.player AS p ON p.id = t.player_id
        ),
        'live', (
            SELECT coalesce(jsonb_agg(jsonb_build_object('room', l.room_kind, 'desks', l.desks, 'seated', l.seated) ORDER BY l.room_kind), '[]'::jsonb)
              FROM (SELECT d.room_kind, count(DISTINCT d.id) AS desks, count(*) AS seated
                      FROM game.banca_session AS ss
                      JOIN game.banca_desk AS d ON d.id = ss.desk_id
                     WHERE ss.status = 1
                     GROUP BY d.room_kind) AS l
        ),
        'jackpots', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'room', j.room_kind,
                       'amount', (SELECT a.balance FROM ledger.account AS a WHERE a.kind = 40 AND a.owner_id = 400000000000 + j.room_kind),
                       'seed', j.seed,
                       'contributeBp', j.contribute_bp) ORDER BY j.room_kind), '[]'::jsonb)
              FROM game.banca_jackpot AS j
        ));
$$;

REVOKE ALL ON FUNCTION game.banca_admin_day(timestamptz, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.banca_admin_day(timestamptz, timestamptz) TO backoffice_app;
ALTER FUNCTION game.banca_admin_day(timestamptz, timestamptz) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- The sessions of the business days p_from..p_to, newest first: a page and how many there are.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.banca_admin_sessions(p_from date, p_to date, p_room smallint, p_search text, p_offset integer, p_limit integer)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH m AS (
        -- The columns one by one: the reader may not read a session's ticket or login.
        SELECT s.id, s.desk_id, s.seat, s.status, s.player_id, s.buy_in, s.top_ups, s.top_up_count, s.staked, s.won, s.refunded,
               s.cashed_out, s.batch_seq, s.business_day, s.opened_at, s.last_batch_at, s.closed_at,
               d.room_kind, p.display_name, p.username, coalesce(p.label, p.kind) AS eff_label
          FROM game.banca_session AS s
          JOIN game.banca_desk AS d ON d.id = s.desk_id
          JOIN identity.player AS p ON p.id = s.player_id
         WHERE s.business_day BETWEEN p_from AND p_to
           AND (p_room IS NULL OR d.room_kind = p_room)
           AND (p_search IS NULL
                OR p.username ILIKE '%' || p_search || '%'
                OR p.display_name ILIKE '%' || p_search || '%'
                OR p.id::text = p_search
                OR s.id::text = p_search)
    )
    SELECT jsonb_build_object(
        'total', (SELECT count(*) FROM m),
        'items', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', x.id, 'room', x.room_kind, 'deskId', x.desk_id, 'seat', x.seat, 'status', x.status,
                       'playerId', x.player_id, 'player', x.display_name, 'username', x.username, 'effLabel', x.eff_label,
                       'buyIn', x.buy_in, 'topUps', x.top_ups, 'topUpCount', x.top_up_count,
                       'staked', x.staked, 'won', x.won, 'refunded', x.refunded, 'cashedOut', x.cashed_out,
                       'holds', x.buy_in + x.top_ups - x.staked + x.won + x.refunded, 'batches', x.batch_seq,
                       'pops', (SELECT count(*) FROM game.banca_pop AS o WHERE o.session_id = x.id),
                       'day', x.business_day, 'openedAt', x.opened_at, 'lastBatchAt', x.last_batch_at, 'closedAt', x.closed_at)
                   ORDER BY x.id DESC)
              FROM (SELECT * FROM m ORDER BY m.id DESC OFFSET greatest(p_offset, 0) LIMIT least(greatest(p_limit, 1), 100)) AS x
        ), '[]'::jsonb));
$$;

REVOKE ALL ON FUNCTION game.banca_admin_sessions(date, date, smallint, text, integer, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.banca_admin_sessions(date, date, smallint, text, integer, integer) TO backoffice_app;
ALTER FUNCTION game.banca_admin_sessions(date, date, smallint, text, integer, integer) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- One session in full; null when there is no such session (or a compaction took it).
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.banca_admin_session(p_id bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
        'id', s.id, 'room', d.room_kind, 'deskId', s.desk_id, 'seat', s.seat, 'status', s.status, 'day', s.business_day,
        'buyIn', s.buy_in, 'topUps', s.top_ups, 'topUpCount', s.top_up_count, 'staked', s.staked, 'won', s.won, 'refunded', s.refunded,
        'cashedOut', s.cashed_out, 'holds', s.buy_in + s.top_ups - s.staked + s.won + s.refunded, 'batches', s.batch_seq,
        'openedAt', s.opened_at, 'lastBatchAt', s.last_batch_at, 'closedAt', s.closed_at,
        'flying', (SELECT count(*) FROM game.banca_bullet AS u WHERE u.session_id = s.id AND u.outcome IS NULL),
        'player', jsonb_build_object(
            'id', p.id, 'name', p.display_name, 'username', p.username, 'kind', p.kind, 'effLabel', coalesce(p.label, p.kind),
            'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a WHERE a.owner_id = p.id AND a.kind IN (1, 2)), 0)::bigint,
            'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(p.id) AS pl), 0)::bigint,
            'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                    WHERE lg.player_id = p.id AND lg.ip IS NOT NULL
                    ORDER BY lg.last_used_at DESC
                    LIMIT 1)),
        'minutes', coalesce((
            SELECT jsonb_agg(jsonb_build_object('at', t.at, 'shots', t.shots, 'staked', t.staked, 'won', t.won) ORDER BY t.at)
              FROM (SELECT date_trunc('minute', b.written_at) AS at, sum(b.shots)::bigint AS shots,
                           sum(b.staked - b.refunded)::bigint AS staked, sum(b.won)::bigint AS won
                      FROM game.banca_batch AS b
                     WHERE b.session_id = s.id
                     GROUP BY 1) AS t
        ), '[]'::jsonb),
        'fish', coalesce((
            SELECT jsonb_agg(jsonb_build_object('kind', f.fish_kind, 'caught', f.caught, 'won', f.won, 'best', f.best) ORDER BY f.won DESC, f.fish_kind)
              FROM (SELECT k.fish_kind, count(*) AS caught, sum(k.won)::bigint AS won, max(k.multiplier) AS best
                      FROM game.banca_kill AS k
                     WHERE k.session_id = s.id
                     GROUP BY k.fish_kind) AS f
        ), '[]'::jsonb),
        'catches', coalesce((
            SELECT jsonb_agg(jsonb_build_object('kind', c.fish_kind, 'bet', c.bet, 'multiplier', c.multiplier, 'won', c.won, 'via', c.via, 'at', c.killed_at)
                             ORDER BY c.won DESC, c.killed_at)
              FROM (SELECT k.fish_kind, k.bet, k.multiplier, k.won, k.via, k.killed_at
                      FROM game.banca_kill AS k
                     WHERE k.session_id = s.id
                     ORDER BY k.won DESC, k.killed_at
                     LIMIT 20) AS c
        ), '[]'::jsonb),
        'levels', coalesce((
            SELECT jsonb_agg(jsonb_build_object('bet', l.bet, 'bullets', l.bullets) ORDER BY l.bet)
              FROM (SELECT u.bet, count(*) AS bullets FROM game.banca_bullet AS u WHERE u.session_id = s.id GROUP BY u.bet) AS l
        ), '[]'::jsonb),
        'pops', coalesce((
            SELECT jsonb_agg(jsonb_build_object('id', x.id, 'cause', x.cause, 'bet', x.bet, 'amount', x.amount, 'ordered', x.pop_order IS NOT NULL, 'at', x.popped_at) ORDER BY x.id)
              FROM game.banca_pop AS x
             WHERE x.session_id = s.id
        ), '[]'::jsonb),
        'awards', coalesce((
            SELECT jsonb_agg(jsonb_build_object('kind', a.kind, 'count', a.count, 'won', a.won) ORDER BY a.kind)
              FROM (SELECT w.kind, count(*) AS count, sum(w.won)::bigint AS won FROM game.banca_award AS w WHERE w.session_id = s.id GROUP BY w.kind) AS a
        ), '[]'::jsonb),
        'lasers', coalesce((
            SELECT jsonb_agg(jsonb_build_object('id', z.id, 'bet', z.bet, 'budget', z.budget, 'status', z.status, 'spent', z.spent,
                                                'granted', z.granted_session_id = s.id, 'grantedAt', z.granted_at, 'endedAt', z.ended_at) ORDER BY z.id)
              FROM game.banca_laser AS z
             WHERE z.granted_session_id = s.id OR z.fired_session_id = s.id
        ), '[]'::jsonb),
        'guns', coalesce((
            SELECT jsonb_agg(jsonb_build_object('id', g.id, 'bet', g.bet, 'bullets', g.bullets, 'fired', g.fired, 'status', g.status,
                                                'grantedAt', g.granted_at, 'endedAt', g.ended_at) ORDER BY g.id)
              FROM game.banca_cannon AS g
             WHERE g.session_id = s.id
        ), '[]'::jsonb))
      FROM game.banca_session AS s
      JOIN game.banca_desk AS d ON d.id = s.desk_id
      JOIN identity.player AS p ON p.id = s.player_id
     WHERE s.id = p_id;
$$;

REVOKE ALL ON FUNCTION game.banca_admin_session(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.banca_admin_session(bigint) TO backoffice_app;
ALTER FUNCTION game.banca_admin_session(bigint) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- What the reader reads beyond V341 and V346's grants.
-- ---------------------------------------------------------------------------------------------------
GRANT SELECT (batch_seq, top_up_count, business_day, last_batch_at) ON game.banca_session TO admin_board_reader;
GRANT SELECT (session_id, seq, shots, staked, refused, hits, caught, won, refunds, refunded, written_at) ON game.banca_batch TO admin_board_reader;
GRANT SELECT (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won, killed_at, via) ON game.banca_kill TO admin_board_reader;
GRANT SELECT (bet) ON game.banca_bullet TO admin_board_reader;
GRANT SELECT (session_id, kind, bet, won, won_at) ON game.banca_award TO admin_board_reader;
GRANT SELECT (id, granted_session_id, fired_session_id, bet, budget, status, spent, granted_at, ended_at) ON game.banca_laser TO admin_board_reader;
GRANT SELECT (id, session_id, bet, bullets, fired, status, granted_at, ended_at) ON game.banca_cannon TO admin_board_reader;
