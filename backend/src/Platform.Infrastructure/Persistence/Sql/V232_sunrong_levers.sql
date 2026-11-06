-- Sun Rong (gid 501): the admin's levers, P8, LAB (docs/THIET-KE-SUN-RONG.md section 9; the owner 2026-11-05, Q6: "chinh cau theo
-- mau"). A legitimate virtual-coin sandbox control (sign-up closed, the only real player is the owner): docs/TINH-NANG-CHO-PHEP.md.
--
-- set result: the admin names a COLOUR for the round taking bets - at least a second from its close, so the close cannot be under
--   way - and only that round's close applies it (SunRongRoundStore.CloseAsync, under the round's lock): one of the colour's
--   segments, drawn by the cryptographic source; the close of any other round cancels it with a reason. One order waits per game:
--   a new one replaces it.
-- auto-lose: the shared game.result_control dial; when it strikes, the close lays the colour that keeps the house the most
--   (Games.SunRong.AutoLose) and writes here what it did (kind 2), beside the set results.
-- The levers act only while public sign-up is closed (the store's lab gate), only at the close, and change only the outcome: the
--   money goes through the same settlement as any round's. The round's own row says where its turn came from (V230's source).
-- board: game.sunrong_admin_table, read-only, for the admin page. A round takes bets with no result in it (V230): the board cannot
--   show one before the close.
--
-- Live-safe: a new table of a few rows, two functions and grants; no lock a running round holds.

-- ---------------------------------------------------------------------------------------------------
-- The orders: one row a lever pulled. Kept when its round is compacted away (round_id names it, no foreign key), as Rong Ho's.
-- ---------------------------------------------------------------------------------------------------
CREATE TABLE game.sunrong_result_override (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id     smallint    NOT NULL,
    round_id    bigint      NOT NULL,
    -- 1 a result the admin set - 2 auto-lose at the close.
    kind        smallint    NOT NULL,
    -- 1 pending - 2 applied - 3 cancelled.
    status      smallint    NOT NULL DEFAULT 1,
    -- The colour laid (Games.SunRong.Gem: 1 Yellow .. 7 White).
    gem         smallint    NOT NULL,
    -- The colour the wheel had drawn, that the lever replaced: known once applied.
    from_gem    smallint,
    created_by  text        NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    applied_at  timestamptz,
    reason      text,
    note        text,
    CONSTRAINT ck_sunrong_result_override_kind CHECK (kind IN (1, 2)),
    CONSTRAINT ck_sunrong_result_override_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_sunrong_result_override_gem CHECK (gem BETWEEN 1 AND 7 AND (from_gem IS NULL OR from_gem BETWEEN 1 AND 7)),
    -- Only an admin's order ever waits; an applied one says what it replaced and when.
    CONSTRAINT ck_sunrong_result_override_pending CHECK (status <> 1 OR kind = 1),
    CONSTRAINT ck_sunrong_result_override_applied CHECK ((status = 2) = (applied_at IS NOT NULL) AND (status = 2) = (from_gem IS NOT NULL)),
    CONSTRAINT ck_sunrong_result_override_reason CHECK (reason IS NULL OR (status = 3 AND length(reason) <= 500)),
    CONSTRAINT ck_sunrong_result_override_note CHECK (note IS NULL OR length(note) <= 500)
);

-- One order waits per game: a new one replaces it.
CREATE UNIQUE INDEX uq_sunrong_result_override_pending ON game.sunrong_result_override (game_id) WHERE status = 1;

-- A round's orders, newest first: the close and the board; and the log, newest first.
CREATE INDEX ix_sunrong_result_override_round ON game.sunrong_result_override (round_id, id DESC);
CREATE INDEX ix_sunrong_result_override_game ON game.sunrong_result_override (game_id, id DESC);

-- An order only ever leaves pending, once (1 -> 2 applied, 1 -> 3 cancelled), and says nothing new after; what it names never
-- changes. Assert-only, no side effect (CLAUDE.md section 3.3).
CREATE FUNCTION game.sunrong_result_override_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT (OLD.status = 1 AND NEW.status IN (2, 3)) THEN
        RAISE EXCEPTION 'sunrong result override % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.round_id, NEW.kind, NEW.gem, NEW.created_by, NEW.created_at, NEW.note)
       IS DISTINCT FROM (OLD.game_id, OLD.round_id, OLD.kind, OLD.gem, OLD.created_by, OLD.created_at, OLD.note) THEN
        RAISE EXCEPTION 'sunrong result override % keeps what it names', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_sunrong_result_override_assert_update
    BEFORE UPDATE ON game.sunrong_result_override
    FOR EACH ROW EXECUTE FUNCTION game.sunrong_result_override_assert_update();

-- ---------------------------------------------------------------------------------------------------
-- set: the round taking bets (a second from its close at least); the game's pending order replaced. {"id", "gn"} written, or
-- {"refused": "gem" | "closed"}. backoffice_app alone may EXECUTE it; it belongs to the NOLOGIN result_setter (V104), not to the
-- superuser that migrates it.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_set_sunrong_result(p_game_id smallint, p_gem smallint, p_by text, p_note text)
    RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_round bigint;
    v_gn    bigint;
    v_id    bigint;
BEGIN
    IF p_gem IS NULL OR p_gem NOT BETWEEN 1 AND 7 THEN
        RETURN jsonb_build_object('refused', 'gem');
    END IF;

    SELECT r.id, r.gn INTO v_round, v_gn
      FROM game.sunrong_round AS r
     WHERE r.game_id = p_game_id AND r.status = 1 AND r.closes_at > clock_timestamp() + interval '1 second'
     ORDER BY r.gn DESC
     LIMIT 1;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
    END IF;

    UPDATE game.sunrong_result_override AS o
       SET status = 3, reason = 'Thay bằng lệnh mới.'
     WHERE o.game_id = p_game_id AND o.status = 1;

    INSERT INTO game.sunrong_result_override AS o (game_id, round_id, kind, gem, created_by, note)
    VALUES (p_game_id, v_round, 1, p_gem, p_by, p_note)
    RETURNING o.id INTO v_id;

    RETURN jsonb_build_object('id', v_id, 'gn', v_gn);
END
$$;

REVOKE ALL ON FUNCTION game.admin_set_sunrong_result(smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_sunrong_result(smallint, smallint, text, text) TO backoffice_app;

GRANT SELECT (id, game_id, gn, status, closes_at) ON game.sunrong_round TO result_setter;
GRANT SELECT (id, game_id, status),
      INSERT (game_id, round_id, kind, gem, created_by, note),
      UPDATE (status, reason) ON game.sunrong_result_override TO result_setter;
ALTER FUNCTION game.admin_set_sunrong_result(smallint, smallint, text, text) OWNER TO result_setter;

-- The admin host only cancels what waits; the game host applies, cancels another round's, and writes what auto-lose did.
GRANT SELECT (id, game_id, status), UPDATE (status, reason) ON game.sunrong_result_override TO backoffice_app;
GRANT SELECT ON game.sunrong_result_override TO platform_app;
GRANT INSERT (game_id, round_id, kind, status, gem, from_gem, created_by, applied_at),
      UPDATE (status, from_gem, applied_at, reason) ON game.sunrong_result_override TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- board: the newest round whatever its status - its turn only once it closed (V230 holds none before) -, the real money on each
-- colour and its bettors, the order that waits, the round's lever, the dial, the log and the sixty newest settled rounds. Read-only.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.sunrong_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH newest AS (
        SELECT r.*
          FROM game.sunrong_round AS r
         WHERE r.game_id = p_game_id
         ORDER BY r.gn DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT n.gn, n.status,
                       n.opens_at AS "opensAt", n.closes_at AS "closesAt", n.settles_at AS "settlesAt", n.ends_at AS "endsAt",
                       n.closed_at AS "closedAt", n.settled_at AS "settledAt", n.voided_at AS "voidedAt",
                       n.segment, n.gem, n.stop_style AS "stopStyle", n.gem1, n.gem2, n.gem3, n.jackpot, n.source
                  FROM newest AS n
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gem', g.gate, 'stake', g.stake) ORDER BY g.gate)
              FROM newest AS n
              JOIN game.sunrong_round_gate AS g ON g.round_id = n.id
        ), '[]'::jsonb),
        'bets', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'name', p.display_name, 'username', p.username, 'label', p.label, 'gem', b.gem, 'stake', b.stake)
                   ORDER BY b.stake DESC, p.id, b.gem)
              FROM (
                SELECT bet.player_id, bet.gate AS gem, sum(bet.amount)::bigint AS stake
                  FROM newest AS n
                  JOIN game.sunrong_bet AS bet ON bet.round_id = n.id
                 GROUP BY bet.player_id, bet.gate
              ) AS b
              JOIN identity.player AS p ON p.id = b.player_id
        ), '[]'::jsonb),
        'lever', (
            SELECT to_jsonb(y) FROM (
                SELECT o.kind, o.status, o.gem, o.from_gem AS "fromGem", o.created_by AS "createdBy", o.created_at AS "createdAt",
                       o.reason, o.note
                  FROM newest AS n
                  JOIN game.sunrong_result_override AS o ON o.round_id = n.id
                 ORDER BY o.id DESC
                 LIMIT 1
            ) AS y
        ),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.gem, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note,
                       (SELECT r.gn FROM game.sunrong_round AS r WHERE r.id = o.round_id) AS gn
                  FROM game.sunrong_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'autoLose', coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = p_game_id), 0),
        'log', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', l.id, 'gn', l.gn, 'kind', l.kind, 'status', l.status, 'gem', l.gem, 'fromGem', l.from_gem,
                       'createdBy', l.created_by, 'createdAt', l.created_at, 'reason', l.reason, 'note', l.note)
                   ORDER BY l.id DESC)
              FROM (
                SELECT o.id, r.gn, o.kind, o.status, o.gem, o.from_gem, o.created_by, o.created_at, o.reason, o.note
                  FROM game.sunrong_result_override AS o
                  LEFT JOIN game.sunrong_round AS r ON r.id = o.round_id
                 WHERE o.game_id = p_game_id
                 ORDER BY o.id DESC
                 LIMIT 30
              ) AS l
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', h.gn, 'segment', h.segment, 'gem', h.gem, 'source', h.source, 'jackpot', h.jackpot,
                       'stake', h.stake, 'returned', h.returned)
                   ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.segment, r.gem, r.source, r.jackpot,
                       coalesce((SELECT sum(p.stake) FROM game.sunrong_round_player AS p WHERE p.round_id = r.id), 0)::bigint AS stake,
                       coalesce((SELECT sum(p.returned) FROM game.sunrong_round_player AS p WHERE p.round_id = r.id), 0)::bigint AS returned
                  FROM game.sunrong_round AS r
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 60
              ) AS h
        ), '[]'::jsonb)
    );
$$;

REVOKE ALL ON FUNCTION game.sunrong_admin_table(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.sunrong_admin_table(smallint) TO backoffice_app;

GRANT SELECT ON game.sunrong_round, game.sunrong_round_gate, game.sunrong_round_player, game.sunrong_bet,
                game.sunrong_result_override TO admin_board_reader;
GRANT SELECT (game_id, auto_lose_percent) ON game.result_control TO admin_board_reader;
ALTER FUNCTION game.sunrong_admin_table(smallint) OWNER TO admin_board_reader;
