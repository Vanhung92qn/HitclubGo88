-- V133: Lô Đề's admin (docs/THIET-KE-LO-DE.md §11, §20; owner 2026-10-29: "theo dõi thống kê trên admin, set kết quả theo ý
-- muốn" — set kết quả for Lô Đề Nhanh (303) only: the owner keeps 302 on the state's results). Three pieces:
--   * game.lode_result_override: 303's set result, one pending a stream, for the draw on sale when it was set; only its
--     CLOSE applies it (LoDeDrawStore.CloseAsync), ahead of auto-lose (game.result_control, V044/V045) and the RNG;
--   * game.admin_set_lode_result: the one writer of an override, result_setter's (V104), as Rồng Hổ's;
--   * game.lode_admin_board: what the admin page reads of 302 or 303 over a span of business days, admin_board_reader's (V140).
-- Live-safe: a new table, its trigger, functions and grants; no lock a running draw holds.

-- ---------------------------------------------------------------------------------------------------
-- 303's set result.
-- ---------------------------------------------------------------------------------------------------
CREATE TABLE game.lode_result_override (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id     smallint    NOT NULL,
    stream      text        NOT NULL,
    -- The draw on sale when it was set: only its close applies it, any other close cancels it.
    draw_id     bigint      NOT NULL REFERENCES game.lode_draw (id),
    -- The special prize set; numbers, when given, the whole sheet (the North's 27, the special first), else the rest is drawn.
    special     text        NOT NULL,
    numbers     text[],
    -- 1 pending, 2 applied, 3 cancelled.
    status      smallint    NOT NULL DEFAULT 1,
    created_by  text        NOT NULL,
    note        text,
    created_at  timestamptz NOT NULL DEFAULT now(),
    applied_at  timestamptz,
    reason      text,
    CONSTRAINT ck_lro_game CHECK (game_id = 303),
    CONSTRAINT ck_lro_special CHECK (special ~ '^[0-9]{5}$'),
    CONSTRAINT ck_lro_numbers CHECK (numbers IS NULL OR (cardinality(numbers) = 27 AND numbers[1] = special)),
    CONSTRAINT ck_lro_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_lro_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_lro_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_lro_applied CHECK ((status = 2) = (applied_at IS NOT NULL)),
    CONSTRAINT ck_lro_reason CHECK (reason IS NULL OR (status = 3 AND length(reason) <= 500))
);

CREATE UNIQUE INDEX uq_lode_result_override_pending ON game.lode_result_override (game_id, stream) WHERE status = 1;
CREATE INDEX ix_lode_result_override_draw ON game.lode_result_override (draw_id);

-- Assert only (CLAUDE.md section 3.3): pending goes to applied or cancelled, nothing else, ever — on every UPDATE, whatever
-- columns it names: a finished one keeps its reason and its applied_at too.
CREATE FUNCTION game.lode_result_override_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.status <> 1 OR NEW.status NOT IN (2, 3) THEN
        RAISE EXCEPTION 'lode result override % goes from % to %: only a pending one is applied or cancelled, and a finished one never changes', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_lode_result_override_assert_transition
    BEFORE UPDATE ON game.lode_result_override
    FOR EACH ROW EXECUTE FUNCTION game.lode_result_override_assert_transition();

-- The host applies or cancels at a close; the admin page reads and cancels (a clear). Nobody inserts but the set function, nobody
-- changes what was set, nobody deletes.
GRANT SELECT ON game.lode_result_override TO platform_app;
GRANT UPDATE (status, applied_at, reason) ON game.lode_result_override TO platform_app;
GRANT SELECT ON game.lode_result_override TO backoffice_app;
GRANT UPDATE (status, reason) ON game.lode_result_override TO backoffice_app;

-- ---------------------------------------------------------------------------------------------------
-- The one writer: for the stream's draw on sale a second from its close, replacing the stream's pending one. Every number of a
-- whole sheet has the digits of its prize (the North's: 10 of five, 10 of four, 3 of three, 4 of two) — a sheet the close could
-- not lay is never stored. A stream's sets run one after the other: the second replaces the first instead of meeting its row in
-- the unique index (an error to the admin). From its insert, the set's foreign key holds the draw (KEY SHARE) until the commit,
-- and a close (FOR UPDATE) waits for it, then lays it. The draw is read again after the insert: a close that held the draw
-- first has closed it, and a set no close will ever lay is undone and refused as 'closed', never answered as set.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_set_lode_result(p_stream text, p_special text, p_numbers text[], p_by text, p_note text) RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    digits   constant int[] := ARRAY[5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 3, 3, 3, 2, 2, 2, 2];
    v_draw_id  bigint;
    v_draw_key text;
    v_set_id   bigint;
BEGIN
    IF p_special IS NULL OR p_special !~ '^[0-9]{5}$' THEN
        RETURN jsonb_build_object('refused', 'special');
    END IF;

    IF p_numbers IS NOT NULL THEN
        IF cardinality(p_numbers) <> 27 OR p_numbers[1] IS DISTINCT FROM p_special THEN
            RETURN jsonb_build_object('refused', 'numbers');
        END IF;

        FOR i IN 1 .. 27 LOOP
            IF p_numbers[i] IS NULL OR p_numbers[i] !~ ('^[0-9]{' || digits[i] || '}$') THEN
                RETURN jsonb_build_object('refused', 'numbers');
            END IF;
        END LOOP;
    END IF;

    -- 'LDRS' and the stream: one set of a stream at a time (a clear and a close take no part in it).
    PERFORM pg_advisory_xact_lock(1279545939, hashtext(p_stream));

    SELECT d.id, d.draw_key INTO v_draw_id, v_draw_key
      FROM game.lode_draw AS d
     WHERE d.game_id = 303 AND d.stream = p_stream AND d.status = 1 AND d.closes_at > clock_timestamp() + interval '1 second';

    IF v_draw_id IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
    END IF;

    BEGIN
        UPDATE game.lode_result_override SET status = 3, reason = 'Thay bằng lệnh mới.'
         WHERE game_id = 303 AND stream = p_stream AND status = 1;

        INSERT INTO game.lode_result_override (game_id, stream, draw_id, special, numbers, created_by, note)
             VALUES (303, p_stream, v_draw_id, p_special, p_numbers, p_by, p_note)
          RETURNING id INTO v_set_id;

        IF NOT EXISTS (SELECT 1 FROM game.lode_draw AS d WHERE d.id = v_draw_id AND d.status = 1) THEN
            RAISE EXCEPTION 'lode draw % closed while its set result was written', v_draw_id USING ERRCODE = 'GAM19';
        END IF;
    EXCEPTION
        -- Raised just above, and only there: the block's replace and insert are undone with it.
        WHEN SQLSTATE 'GAM19' THEN
            RETURN jsonb_build_object('refused', 'closed');
    END;

    RETURN jsonb_build_object('id', v_set_id, 'drawKey', v_draw_key);
END
$$;

REVOKE ALL ON FUNCTION game.admin_set_lode_result(text, text, text[], text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_lode_result(text, text, text[], text, text) TO backoffice_app;

GRANT SELECT (id, game_id, stream, draw_key, status, closes_at) ON game.lode_draw TO result_setter;
GRANT SELECT (id, game_id, stream, status) ON game.lode_result_override TO result_setter;
GRANT INSERT (game_id, stream, draw_id, special, numbers, created_by, note) ON game.lode_result_override TO result_setter;
GRANT UPDATE (status, reason) ON game.lode_result_override TO result_setter;
ALTER FUNCTION game.admin_set_lode_result(text, text, text[], text, text) OWNER TO result_setter;

-- ---------------------------------------------------------------------------------------------------
-- The board: a game's draws of the business days [p_from, p_to] — their tickets by status, by kind, by stream (303) or station
-- (302), the players who won or lost most, the newest settled draws —, and for 303 its draws on sale, the set results pending
-- and the newest ones. Real players only bet (no bot buys a ticket); a test account is told as one.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.lode_admin_board(p_game_id smallint, p_from date, p_to date) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH draws AS (
        SELECT d.id, d.stream, d.draw_key, d.business_day, d.region, d.status, d.sheet, d.sheet_from, d.settled_at
          FROM game.lode_draw AS d
         WHERE d.game_id = p_game_id AND d.business_day BETWEEN p_from AND p_to
    ), tickets AS (
        SELECT t.id, t.draw_id, t.player_id, t.category_id, t.bet_kind, t.cost, t.returned, d.status, d.stream, d.region
          FROM game.lode_ticket AS t
          JOIN draws AS d ON d.id = t.draw_id
    ), settled AS (
        SELECT * FROM tickets WHERE status = 3
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'from', p_from,
        'to', p_to,
        'totals', (
            SELECT jsonb_build_object(
                'draws', (SELECT count(*) FROM draws WHERE status = 3),
                'tickets', count(*) FILTER (WHERE status = 3),
                'players', count(DISTINCT player_id) FILTER (WHERE status = 3),
                'cost', coalesce(sum(cost) FILTER (WHERE status = 3), 0),
                'returned', coalesce(sum(returned) FILTER (WHERE status = 3), 0),
                'waitingTickets', count(*) FILTER (WHERE status IN (1, 2)),
                'waitingCost', coalesce(sum(cost) FILTER (WHERE status IN (1, 2)), 0),
                'voidedTickets', count(*) FILTER (WHERE status = 4),
                'voidedCost', coalesce(sum(cost) FILTER (WHERE status = 4), 0))
              FROM tickets),
        'kinds', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'betKind', k.bet_kind, 'name', k.name, 'tickets', k.tickets, 'cost', k.cost, 'returned', k.returned)
                       ORDER BY k.cost DESC, k.bet_kind), '[]'::jsonb)
              FROM (SELECT s.bet_kind, min(c.name) AS name, count(*) AS tickets, sum(s.cost) AS cost, sum(s.returned) AS returned
                      FROM settled AS s
                      LEFT JOIN game.lode_category AS c ON c.game_id = p_game_id AND c.region = s.region AND c.id = s.category_id
                     GROUP BY s.bet_kind) AS k),
        'streams', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'stream', g.stream, 'name', g.name, 'draws', g.draws, 'tickets', g.tickets, 'cost', g.cost, 'returned', g.returned)
                       ORDER BY g.cost DESC, g.stream), '[]'::jsonb)
              FROM (SELECT d.stream, min(st.name) AS name, count(DISTINCT d.id) AS draws, count(s.id) AS tickets,
                           coalesce(sum(s.cost), 0) AS cost, coalesce(sum(s.returned), 0) AS returned
                      FROM draws AS d
                      LEFT JOIN settled AS s ON s.draw_id = d.id
                      LEFT JOIN game.lode_station AS st ON st.code = d.stream
                     WHERE d.status = 3
                     GROUP BY d.stream) AS g),
        'players', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'id', p.id, 'name', p.display_name, 'username', p.username, 'label', p.label, 'test', p.is_test_account,
                       'tickets', w.tickets, 'cost', w.cost, 'returned', w.returned)
                       ORDER BY w.returned - w.cost DESC, w.player_id), '[]'::jsonb)
              FROM (SELECT s.player_id, count(*) AS tickets, sum(s.cost) AS cost, sum(s.returned) AS returned
                      FROM settled AS s
                     GROUP BY s.player_id
                     ORDER BY abs(sum(s.returned) - sum(s.cost)) DESC, s.player_id
                     LIMIT 20) AS w
              JOIN identity.player AS p ON p.id = w.player_id),
        'recent', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'drawKey', r.draw_key, 'stream', r.stream, 'day', r.business_day, 'special', r.sheet[1], 'from', r.sheet_from,
                       'tickets', r.tickets, 'cost', r.cost, 'returned', r.returned)
                       ORDER BY r.settled_at DESC, r.id DESC), '[]'::jsonb)
              FROM (SELECT d.id, d.draw_key, d.stream, d.business_day, d.sheet, d.sheet_from, d.settled_at,
                           (SELECT count(*) FROM settled AS s WHERE s.draw_id = d.id) AS tickets,
                           (SELECT coalesce(sum(s.cost), 0) FROM settled AS s WHERE s.draw_id = d.id) AS cost,
                           (SELECT coalesce(sum(s.returned), 0) FROM settled AS s WHERE s.draw_id = d.id) AS returned
                      FROM draws AS d
                     WHERE d.status = 3
                     ORDER BY d.settled_at DESC, d.id DESC
                     LIMIT 30) AS r),
        'live', CASE WHEN p_game_id = 303 THEN (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'stream', d.stream, 'drawKey', d.draw_key, 'closesAt', d.closes_at,
                       'tickets', (SELECT count(*) FROM game.lode_ticket AS t WHERE t.draw_id = d.id),
                       'cost', (SELECT coalesce(sum(t.cost), 0) FROM game.lode_ticket AS t WHERE t.draw_id = d.id))
                       ORDER BY d.stream::int), '[]'::jsonb)
              FROM game.lode_draw AS d
             WHERE d.game_id = 303 AND d.status = 1) ELSE '[]'::jsonb END,
        'overrides', CASE WHEN p_game_id = 303 THEN (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'stream', o.stream, 'drawKey', d.draw_key, 'special', o.special, 'whole', o.numbers IS NOT NULL,
                       'status', o.status, 'createdBy', o.created_by, 'createdAt', o.created_at, 'note', o.note,
                       'appliedAt', o.applied_at, 'reason', o.reason)
                       ORDER BY o.id DESC), '[]'::jsonb)
              FROM (SELECT * FROM game.lode_result_override ORDER BY id DESC LIMIT 20) AS o
              JOIN game.lode_draw AS d ON d.id = o.draw_id) ELSE '[]'::jsonb END)
$$;

REVOKE ALL ON FUNCTION game.lode_admin_board(smallint, date, date) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.lode_admin_board(smallint, date, date) TO backoffice_app;

-- game.lode_draw and game.lode_ticket: V131.
GRANT SELECT ON game.lode_result_override, game.lode_station, game.lode_category TO admin_board_reader;
GRANT SELECT (is_test_account) ON identity.player TO admin_board_reader;
ALTER FUNCTION game.lode_admin_board(smallint, date, date) OWNER TO admin_board_reader;
