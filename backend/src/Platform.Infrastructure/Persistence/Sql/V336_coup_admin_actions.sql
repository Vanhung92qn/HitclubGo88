-- Cờ Úp's admin page writes (gid 402, docs/THIET-KE-CO-UP.md section 11, step D4; owner approved 2026-11-10, Q18-Q22): the bias, the bots'
-- settings (with who changed them), the arrangement orders and their cancelling - written by backoffice_app directly, one transaction with
-- the audit line (CoUpAdmin, as Chắn's page) - and the void order: the admin asks, the host that drives the tables voids the round (both
-- players get their ten stakes back, CoUpStore.VoidAsync) and closes the order. No admin role touches the ledger.
--
-- Live: a new table, a column with a constant default on a one-row table, grants; no lock a running round holds.

ALTER TABLE game.coup_bot_settings ADD COLUMN changed_by text NOT NULL DEFAULT 'worker:migration';
ALTER TABLE game.coup_bot_settings ADD CONSTRAINT ck_coup_bot_settings_by CHECK (changed_by ~ '^(admin|worker):[a-z0-9_]{3,32}$');

-- ---------------------------------------------------------------------------------------------------------------------
-- A void order: 1 pending - 2 done (the round voided) - 3 not done (it was settled first, or is not there). One pending order per round.
-- round_id names the round without a key: P7b deletes old rounds, orders stay.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.coup_void_order (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id     smallint    NOT NULL REFERENCES game.game_switch (game_id),
    round_id    bigint      NOT NULL,
    status      smallint    NOT NULL DEFAULT 1,
    created_by  text        NOT NULL,
    note        text,
    created_at  timestamptz NOT NULL DEFAULT now(),
    done_at     timestamptz,
    reason      text,
    CONSTRAINT ck_coup_void_order_status CHECK (status IN (1, 2, 3) AND (status = 1) = (done_at IS NULL)),
    CONSTRAINT ck_coup_void_order_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_coup_void_order_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_coup_void_order_reason CHECK (reason IS NULL OR length(reason) <= 200)
);

CREATE UNIQUE INDEX uq_coup_void_order_pending ON game.coup_void_order (round_id) WHERE status = 1;
CREATE INDEX ix_coup_void_order_game ON game.coup_void_order (game_id, id DESC);

-- An order moves once, from pending; what it asked never changes (assert-only: nothing is written here).
CREATE FUNCTION game.coup_void_order_assert_update()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.status <> 1 AND NEW IS DISTINCT FROM OLD THEN
        RAISE EXCEPTION 'coup void order %: it moved already (status %)', OLD.id, OLD.status
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.id, NEW.game_id, NEW.round_id, NEW.created_by, NEW.note, NEW.created_at)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.round_id, OLD.created_by, OLD.note, OLD.created_at) THEN
        RAISE EXCEPTION 'coup void order %: what it asked never changes', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_coup_void_order_assert_update BEFORE UPDATE ON game.coup_void_order
    FOR EACH ROW EXECUTE FUNCTION game.coup_void_order_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The runtime role: reads the void orders and closes them (conditional on their status), after voiding their rounds.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.coup_void_order TO platform_app;
GRANT UPDATE (status, done_at, reason) ON game.coup_void_order TO platform_app;

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's role: the bias, the bots' settings, the orders and their cancelling, the void orders — never a round, never the ledger.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.coup_bias TO backoffice_app;
GRANT UPDATE (bias_percent, rank_test, rank_bot, rank_vip, rank_other, updated_by, updated_at) ON game.coup_bias TO backoffice_app;
GRANT SELECT ON game.coup_bot_settings TO backoffice_app;
GRANT UPDATE (enabled, skill, join_min_ms, join_max_ms, rounds_min, rounds_max, rematch_percent, stake_max, give_percent, changed_at, changed_by)
    ON game.coup_bot_settings TO backoffice_app;
GRANT SELECT ON game.coup_arrangement_order TO backoffice_app;
GRANT INSERT (game_id, kind, player_id, table_id, arrangement, created_by, note) ON game.coup_arrangement_order TO backoffice_app;
GRANT UPDATE (status, reason) ON game.coup_arrangement_order TO backoffice_app;
GRANT SELECT ON game.coup_void_order TO backoffice_app;
GRANT INSERT (game_id, round_id, created_by, note) ON game.coup_void_order TO backoffice_app;
