-- Cờ Úp's levers on a round's arrangement (gid 402, docs/THIET-KE-CO-UP.md section 11, step D1; owner approved 2026-11-10, Q18-Q22).
-- The sandbox allows them (docs/TINH-NANG-CHO-PHEP.md): the bias by label, the admin's order for one round's arrangement (strong or weak
-- for a player, or the exact thirty digits for a table). Every one plays when a round starts, in the start's own transaction, before
-- anybody has seen a piece: the arrangement stored on the round (game.coup_round.arrangement) is the one played, so a round's replay,
-- its reconciliation and its settlement never need to know a lever played. They play only while the lab is closed (sign-up closed): the
-- C# side's gate (the host's CoUpStore.LeversOn), as for every game.
--
-- Nothing here chooses an arrangement (C#: Games.CoUp.ArrangementLevers; Platform.Infrastructure.Games.CoUp.CoUpStore). This file declares
-- the bias, the orders, the log of what played on a round, and who may write them.
--
-- Live: three new tables and their one row, grants; no lock a running round holds.

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's bias: in this percent of the rounds whose two players rank differently by label, the arrangement drawn is the strongest of
-- sixty-four for the higher rank (TEST 6, BOT 2, VIP 7, the others; Q20: as the card games, TEST 3 - BOT 2 - the others 0).
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.coup_bias (
    game_id      smallint    PRIMARY KEY REFERENCES game.game_switch (game_id),
    bias_percent smallint    NOT NULL DEFAULT 0,
    rank_test    smallint    NOT NULL DEFAULT 3,
    rank_bot     smallint    NOT NULL DEFAULT 2,
    rank_vip     smallint    NOT NULL DEFAULT 0,
    rank_other   smallint    NOT NULL DEFAULT 0,
    updated_by   text        NOT NULL,
    updated_at   timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_coup_bias_percent CHECK (bias_percent BETWEEN 0 AND 100),
    CONSTRAINT ck_coup_bias_ranks CHECK (rank_test BETWEEN 0 AND 4 AND rank_bot BETWEEN 0 AND 4 AND rank_vip BETWEEN 0 AND 4
                                         AND rank_other BETWEEN 0 AND 4),
    CONSTRAINT ck_coup_bias_by CHECK (updated_by ~ '^(admin|worker):[a-z0-9_]{3,32}$')
);

INSERT INTO game.coup_bias (game_id, updated_by) VALUES (402, 'worker:migration');

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's order for one round's arrangement: 1 strong for a player - 2 weak for a player (its next round, at whatever table) -
-- 3 exact for a table (its next round; thirty digits, Red's fifteen then Black's, each side's exact set). One pending order per player
-- and per table; the start that applies it says so in the same transaction. round_id names the round without a key: P7b deletes old
-- rounds, orders stay.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.coup_arrangement_order (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id     smallint    NOT NULL REFERENCES game.game_switch (game_id),
    kind        smallint    NOT NULL,
    player_id   bigint      REFERENCES identity.player (id),
    table_id    bigint      REFERENCES game.coup_table (id),
    -- A round's secret once applied (THIET-KE section 9): the admin's page and the store read it, nothing else.
    arrangement text,
    -- 1 pending - 2 applied - 3 cancelled.
    status      smallint    NOT NULL DEFAULT 1,
    created_by  text        NOT NULL,
    note        text,
    created_at  timestamptz NOT NULL DEFAULT now(),
    round_id    bigint,
    applied_at  timestamptz,
    reason      text,
    CONSTRAINT ck_coup_arrangement_order_kind CHECK (kind IN (1, 2, 3)),
    CONSTRAINT ck_coup_arrangement_order_target CHECK ((kind IN (1, 2)) = (player_id IS NOT NULL)
                                                       AND (kind = 3) = (table_id IS NOT NULL)
                                                       AND (kind = 3) = (arrangement IS NOT NULL)),
    -- Each side's exact set: five pawns (1), two of every other kind (2 advisor, 3 elephant, 4 horse, 5 cannon, 6 chariot).
    CONSTRAINT ck_coup_arrangement_order_set CHECK (arrangement IS NULL OR (
        arrangement ~ '^[1-6]{30}$'
        AND length(replace(left(arrangement, 15), '1', '')) = 10 AND length(replace(right(arrangement, 15), '1', '')) = 10
        AND length(replace(left(arrangement, 15), '2', '')) = 13 AND length(replace(right(arrangement, 15), '2', '')) = 13
        AND length(replace(left(arrangement, 15), '3', '')) = 13 AND length(replace(right(arrangement, 15), '3', '')) = 13
        AND length(replace(left(arrangement, 15), '4', '')) = 13 AND length(replace(right(arrangement, 15), '4', '')) = 13
        AND length(replace(left(arrangement, 15), '5', '')) = 13 AND length(replace(right(arrangement, 15), '5', '')) = 13
        AND length(replace(left(arrangement, 15), '6', '')) = 13 AND length(replace(right(arrangement, 15), '6', '')) = 13)),
    CONSTRAINT ck_coup_arrangement_order_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_coup_arrangement_order_applied CHECK ((status = 2) = (round_id IS NOT NULL) AND (round_id IS NULL) = (applied_at IS NULL)),
    CONSTRAINT ck_coup_arrangement_order_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_coup_arrangement_order_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_coup_arrangement_order_reason CHECK (reason IS NULL OR length(reason) <= 200)
);

CREATE UNIQUE INDEX uq_coup_arrangement_order_player ON game.coup_arrangement_order (game_id, player_id) WHERE status = 1;
CREATE UNIQUE INDEX uq_coup_arrangement_order_table ON game.coup_arrangement_order (table_id) WHERE status = 1;
CREATE INDEX ix_coup_arrangement_order_game ON game.coup_arrangement_order (game_id, id DESC);

-- An order moves once, from pending; what it asked never changes (assert-only: nothing is written here).
CREATE FUNCTION game.coup_arrangement_order_assert_update()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.status <> 1 AND NEW IS DISTINCT FROM OLD THEN
        RAISE EXCEPTION 'coup arrangement order %: it moved already (status %)', OLD.id, OLD.status
            USING ERRCODE = 'GAM02';
    END IF;

    IF NEW.status = 1 AND NEW IS DISTINCT FROM OLD THEN
        RAISE EXCEPTION 'coup arrangement order %: a pending order only moves to applied or cancelled', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.id, NEW.game_id, NEW.kind, NEW.player_id, NEW.table_id, NEW.arrangement, NEW.created_by, NEW.note, NEW.created_at)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.kind, OLD.player_id, OLD.table_id, OLD.arrangement, OLD.created_by, OLD.note, OLD.created_at) THEN
        RAISE EXCEPTION 'coup arrangement order %: what it asked never changes', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_coup_arrangement_order_assert_update BEFORE UPDATE ON game.coup_arrangement_order
    FOR EACH ROW EXECUTE FUNCTION game.coup_arrangement_order_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- What played on a round (the log the admin reads): 1 bias - 2 strong - 3 weak - 4 exact (an order's) - 5 give (a bot plays the round to
-- lose: step D2). player_id is the player the lever was for (the bias's favoured, the order's player, the giving bot); edge is Red's
-- strength less Black's in the arrangement chosen (Games.CoUp.ArrangementLevers.Edge), for the levers that choose one. Written with the
-- round's start, before its first move; never changed. round_id names the round without a key: P7b deletes old rounds, the log stays.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.coup_rigging (
    round_id   bigint      NOT NULL,
    lever      smallint    NOT NULL,
    order_id   bigint      REFERENCES game.coup_arrangement_order (id),
    player_id  bigint,
    edge       integer,
    created_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, lever),
    CONSTRAINT ck_coup_rigging_lever CHECK (lever BETWEEN 1 AND 5 AND (lever IN (2, 3, 4)) = (order_id IS NOT NULL)
                                            AND (lever IN (1, 2, 3, 5)) = (player_id IS NOT NULL)
                                            AND (lever BETWEEN 1 AND 4) = (edge IS NOT NULL))
);

-- One lever chooses a round's arrangement.
CREATE UNIQUE INDEX uq_coup_rigging_arrangement ON game.coup_rigging (round_id) WHERE lever BETWEEN 1 AND 4;

-- A round's log is written at its start - the round in play, not yet moved - for one of its players, an order's line for the order it
-- applied, the exact order's arrangement the round's own (assert-only).
CREATE FUNCTION game.coup_rigging_assert_insert()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_round game.coup_round%ROWTYPE;
    v_order game.coup_arrangement_order%ROWTYPE;
BEGIN
    SELECT * INTO v_round FROM game.coup_round AS r WHERE r.id = NEW.round_id AND r.status = 1 AND r.ply = 0;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'coup round %: rigged while not just started', NEW.round_id
            USING ERRCODE = 'GAM02';
    END IF;

    IF NEW.player_id IS NOT NULL AND NEW.player_id NOT IN (v_round.red_player, v_round.black_player) THEN
        RAISE EXCEPTION 'coup round %: a lever for player %, who does not play it', NEW.round_id, NEW.player_id
            USING ERRCODE = 'GAM02';
    END IF;

    IF NEW.order_id IS NOT NULL THEN
        SELECT * INTO v_order FROM game.coup_arrangement_order AS o WHERE o.id = NEW.order_id;
        IF v_order.status IS DISTINCT FROM 2::smallint OR v_order.round_id IS DISTINCT FROM NEW.round_id
           OR v_order.kind <> NEW.lever - 1 OR v_order.player_id IS DISTINCT FROM NEW.player_id THEN
            RAISE EXCEPTION 'coup round %: order % is not the one applied to it', NEW.round_id, NEW.order_id
                USING ERRCODE = 'GAM02';
        END IF;

        IF v_order.kind = 3 AND (v_order.table_id <> v_round.table_id OR v_order.arrangement <> v_round.arrangement) THEN
            RAISE EXCEPTION 'coup round %: an exact order of another table or arrangement', NEW.round_id
                USING ERRCODE = 'GAM02';
        END IF;
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_coup_rigging_assert_insert BEFORE INSERT ON game.coup_rigging
    FOR EACH ROW EXECUTE FUNCTION game.coup_rigging_assert_insert();

-- ---------------------------------------------------------------------------------------------------------------------
-- The runtime role: reads the levers, applies an order (conditional on its status), writes a round's log with its start.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.coup_bias, game.coup_arrangement_order, game.coup_rigging TO platform_app;
GRANT UPDATE (status, round_id, applied_at, reason) ON game.coup_arrangement_order TO platform_app;
GRANT INSERT (round_id, lever, order_id, player_id, edge) ON game.coup_rigging TO platform_app;
