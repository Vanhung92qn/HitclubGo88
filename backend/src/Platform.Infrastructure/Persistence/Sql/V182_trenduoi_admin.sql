-- Trên Dưới's levers and admin board (docs/THIET-KE-TREN-DUOI.md §9; TINH-NANG-CHO-PHEP.md): the card an admin sets for a
-- player's next guess, the amount an admin sets a jackpot to, and one read-only window on the game for the admin host.
--
-- The stored next card never changes: a lever shows another card in its place, and the step's row says so (V180's
-- ck_trenduoi_step_card_is_the_stored_one). backoffice_app stays pinned off the game's tables: it only runs these functions,
-- SECURITY DEFINER and owned by NOLOGIN roles that hold exactly what each needs (V104's result_setter, V140's
-- admin_board_reader). 🔴 Neither reads next_card or auto_dir: nobody at the admin page sees a face-down card either.
-- A jackpot's money moves only through the ledger: an admin's amount is an ORDER here, carried out by a game host in one ledger
-- transaction with the order's row (TrenDuoiSessionStore.ApplyJackpotOrderAsync).
--
-- Live: two new tables, functions and grants; no lock a running session holds.

CREATE TABLE game.trenduoi_result_override (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    player_id   bigint      NOT NULL REFERENCES identity.player (id),
    card        smallint    NOT NULL,
    -- 1 pending · 2 applied · 3 cleared.
    status      smallint    NOT NULL DEFAULT 1,
    session_id  bigint      REFERENCES game.trenduoi_session (id),
    step        integer,
    created_by  text        NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    applied_at  timestamptz,
    note        text,
    CONSTRAINT ck_trenduoi_override_card CHECK (card BETWEEN 0 AND 51),
    CONSTRAINT ck_trenduoi_override_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_trenduoi_override_applied CHECK ((status = 2) = (session_id IS NOT NULL AND step IS NOT NULL AND applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_trenduoi_override_pending ON game.trenduoi_result_override (player_id) WHERE status = 1;

CREATE TABLE game.trenduoi_jackpot_order (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    stake       bigint      NOT NULL REFERENCES game.trenduoi_jackpot (stake),
    amount      bigint      NOT NULL,
    -- 1 pending · 2 carried out.
    status      smallint    NOT NULL DEFAULT 1,
    moved       bigint,
    created_by  text        NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    done_at     timestamptz,
    CONSTRAINT ck_trenduoi_order_amount CHECK (amount BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_trenduoi_order_status CHECK (status IN (1, 2)),
    CONSTRAINT ck_trenduoi_order_done CHECK ((status = 2) = (done_at IS NOT NULL AND moved IS NOT NULL))
);

CREATE UNIQUE INDEX uq_trenduoi_order_pending ON game.trenduoi_jackpot_order (stake) WHERE status = 1;

-- ---------------------------------------------------------------------------------------------------
-- The admin's writes
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.admin_set_trenduoi_card(p_player bigint, p_card smallint, p_by text, p_note text)
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    made bigint;
BEGIN
    UPDATE game.trenduoi_result_override SET status = 3 WHERE player_id = p_player AND status = 1;
    INSERT INTO game.trenduoi_result_override (player_id, card, created_by, note)
    VALUES (p_player, p_card, p_by, p_note)
    RETURNING id INTO made;
    RETURN made;
END;
$$;

CREATE FUNCTION game.admin_clear_trenduoi_card(p_player bigint)
    RETURNS integer
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    cleared integer;
BEGIN
    UPDATE game.trenduoi_result_override SET status = 3 WHERE player_id = p_player AND status = 1;
    GET DIAGNOSTICS cleared = ROW_COUNT;
    RETURN cleared;
END;
$$;

CREATE FUNCTION game.admin_set_trenduoi_jackpot(p_stake bigint, p_amount bigint, p_by text)
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    made bigint;
BEGIN
    -- Under its seed: not done, null. Every jackpot holds at least its seed (reconciliation: TrenDuoiJackpotHoldsItsSeed).
    IF p_amount < (SELECT j.seed FROM game.trenduoi_jackpot AS j WHERE j.stake = p_stake) THEN
        RETURN NULL;
    END IF;

    INSERT INTO game.trenduoi_jackpot_order (stake, amount, created_by)
    VALUES (p_stake, p_amount, p_by)
    ON CONFLICT (stake) WHERE status = 1 DO UPDATE SET amount = EXCLUDED.amount, created_by = EXCLUDED.created_by, created_at = clock_timestamp()
    RETURNING id INTO made;
    RETURN made;
END;
$$;

-- ---------------------------------------------------------------------------------------------------
-- The admin's read: the sessions open, the jackpots, the day (Asia/Ho_Chi_Minh, handed in by the caller as a date).
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.trenduoi_admin_board(p_day date)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
        'open', (SELECT coalesce(game_open.flag, false) FROM (SELECT g.open AS flag FROM game.game_switch AS g WHERE g.game_id = 206) AS game_open),
        'autoLosePercent', coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = 206), 0),
        'pools', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                         'stake', j.stake, 'seed', j.seed, 'contributeBp', j.contribute_bp, 'amount', coalesce(nullif(a.balance, 0), j.seed),
                         'pendingAmount', (SELECT o.amount FROM game.trenduoi_jackpot_order AS o WHERE o.stake = j.stake AND o.status = 1)) ORDER BY j.stake), '[]'::jsonb)
                    FROM game.trenduoi_jackpot AS j
                    LEFT JOIN ledger.account AS a ON a.kind = 40 AND a.owner_id = 206000000000 + j.stake),
        'sessions', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                            'sessionId', s.id, 'playerId', s.player_id, 'username', p.username, 'stake', s.stake, 'credit', s.credit, 'step', s.step,
                            'aces', s.aces, 'jackpotWon', s.jackpot_won,
                            'remainingMs', greatest(0, (extract(epoch FROM s.deadline_at - clock_timestamp()) * 1000)::bigint),
                            'cards', (SELECT coalesce(jsonb_agg(t.card ORDER BY t.step), '[]'::jsonb) FROM game.trenduoi_step AS t WHERE t.session_id = s.id),
                            'pendingCard', (SELECT r.card FROM game.trenduoi_result_override AS r WHERE r.player_id = s.player_id AND r.status = 1)) ORDER BY s.id), '[]'::jsonb)
                       FROM game.trenduoi_session AS s
                       JOIN identity.player AS p ON p.id = s.player_id
                      WHERE s.status = 1),
        'day', (SELECT jsonb_build_object(
                       'sessions', count(*), 'staked', coalesce(sum(s.stake), 0),
                       'paid', coalesce(sum(s.credit) FILTER (WHERE s.status = 2), 0),
                       'lost', count(*) FILTER (WHERE s.status = 3),
                       'stopped', count(*) FILTER (WHERE s.status = 2),
                       'jackpots', count(s.jackpot_won), 'jackpotPaid', coalesce(sum(s.jackpot_won), 0))
                  FROM game.trenduoi_session AS s
                 WHERE s.business_day = p_day),
        'recent', (SELECT coalesce(jsonb_agg(r.line ORDER BY r.id DESC), '[]'::jsonb)
                     FROM (SELECT s.id, jsonb_build_object(
                                  'sessionId', s.id, 'username', p.username, 'stake', s.stake, 'credit', s.credit, 'status', s.status, 'step', s.step,
                                  'jackpotWon', s.jackpot_won, 'endedAt', s.ended_at,
                                  'steered', EXISTS (SELECT 1 FROM game.trenduoi_step AS t WHERE t.session_id = s.id AND t.steered),
                                  'auto', EXISTS (SELECT 1 FROM game.trenduoi_step AS t WHERE t.session_id = s.id AND t.auto)) AS line
                             FROM game.trenduoi_session AS s
                             JOIN identity.player AS p ON p.id = s.player_id
                            WHERE s.status <> 1
                            ORDER BY s.id DESC
                            LIMIT 30) AS r))
$$;

-- ---------------------------------------------------------------------------------------------------
-- Who may do what
-- ---------------------------------------------------------------------------------------------------

GRANT USAGE ON SCHEMA game TO result_setter;
GRANT SELECT (id, player_id, status), UPDATE (status), INSERT (player_id, card, created_by, note) ON game.trenduoi_result_override TO result_setter;
-- amount and created_by to read: ON CONFLICT DO UPDATE reads EXCLUDED's columns, whether or not there is a conflict.
GRANT SELECT (id, stake, status, amount, created_by), UPDATE (amount, created_by, created_at), INSERT (stake, amount, created_by) ON game.trenduoi_jackpot_order TO result_setter;
GRANT SELECT (stake, seed) ON game.trenduoi_jackpot TO result_setter;

ALTER FUNCTION game.admin_set_trenduoi_card(bigint, smallint, text, text) OWNER TO result_setter;
ALTER FUNCTION game.admin_clear_trenduoi_card(bigint) OWNER TO result_setter;
ALTER FUNCTION game.admin_set_trenduoi_jackpot(bigint, bigint, text) OWNER TO result_setter;

-- 🔴 Column by column: next_card and auto_dir are not among them.
GRANT SELECT (id, player_id, status, step, stake, credit, aces, jackpot_won, deadline_at, ended_at, business_day) ON game.trenduoi_session TO admin_board_reader;
GRANT SELECT (session_id, step, card, steered, auto) ON game.trenduoi_step TO admin_board_reader;
GRANT SELECT ON game.trenduoi_jackpot TO admin_board_reader;
GRANT SELECT (player_id, card, status) ON game.trenduoi_result_override TO admin_board_reader;
GRANT SELECT (stake, amount, status) ON game.trenduoi_jackpot_order TO admin_board_reader;
GRANT SELECT (game_id, open) ON game.game_switch TO admin_board_reader;
GRANT SELECT (game_id, auto_lose_percent) ON game.result_control TO admin_board_reader;
GRANT SELECT (kind, owner_id, balance) ON ledger.account TO admin_board_reader;
GRANT SELECT (id, username) ON identity.player TO admin_board_reader;
ALTER FUNCTION game.trenduoi_admin_board(date) OWNER TO admin_board_reader;

REVOKE ALL ON FUNCTION game.admin_set_trenduoi_card(bigint, smallint, text, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_clear_trenduoi_card(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_set_trenduoi_jackpot(bigint, bigint, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.trenduoi_admin_board(date) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_trenduoi_card(bigint, smallint, text, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_clear_trenduoi_card(bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_set_trenduoi_jackpot(bigint, bigint, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.trenduoi_admin_board(date) TO backoffice_app;

-- The game host: a pending card is its to read and stamp applied; a jackpot's order its to carry out.
GRANT SELECT ON game.trenduoi_result_override, game.trenduoi_jackpot_order TO platform_app;
GRANT UPDATE (status, session_id, step, applied_at) ON game.trenduoi_result_override TO platform_app;
GRANT UPDATE (status, moved, done_at) ON game.trenduoi_jackpot_order TO platform_app;
