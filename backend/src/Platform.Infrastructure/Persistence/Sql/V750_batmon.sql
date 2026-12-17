-- Bát Môn 601: a new family (docs/cong/go88/HOP-DONG-BAT-MON.md; the lead approved the contract and the plan B1-B8, 2026-12-17). The
-- Hitclub and Go88 mini game the client calls vgmn_99 (bundle eightgates, plugin eightGatesPlugin on the mini socket): four wheels of eight
-- gates turn once a round; a bet on a gate returns stake x (1 + count) — each wheel stopping on the gate counts 1, on its X2 cell 2 —, or
-- nothing when no wheel stops there (table A, the lead's 2026-12-17; Games.BatMon.Paytable). The canonical id is the lead's (docs/cong/
-- README.md §5). One version so far: its tables are the family's, named for it, and the game id is a column (CLAUDE.md §2: the family's
-- layer writes no gid of its own).
--
-- A house game: every bet stands alone against the house (house_capital), no rake. Business decisions — what four wheels pay, which bets
-- are taken, which lever lays a round — live in C# (Games.BatMon, Platform.Infrastructure.Games.BatMon). This file declares what must hold
-- whatever the code does:
--   * a round has neither result nor X2 cells while it takes bets: the close writes both, once — the X2 cells drawn then, never before
--     (a cell known while betting would put its gate above its stake, 607/584: contract §2, §7) — and they never change after
--                                                                                                       (CHECK, assert-only trigger)
--   * a result names one cell of each wheel, in wheel order (element i of wheel i - 1: 8(i - 1) .. 8(i - 1) + 7); so do the X2 cells
--   * the jackpot's pattern — the four wheels on one gate — is a round's result exactly when the round popped: in the close's own
--     transaction, its ask of game.jackpot_pop decided popped (V031) before the round is closed; only a popping round's end moves, later
--   * a round's game, number and schedule never change but for that; it moves only 1 -> 2 -> 3 or 1 -> 5 -> 4
--   * at most one live round (1, 2 or 5) per game; a game numbers its rounds once each, the client's sid    (partial unique index, UNIQUE)
--   * bets and positions are written only while their round is open; a player's return is written once, only when the round is settled,
--     at most nine times the stake (Paytable.HighestReturn); a position only grows until then (no cancel)                    (triggers)
--   * a bet is one gate (0..7), 1,000 to 100,000,000 coins (BetAdmission), taken once under the request it came with: the request id is
--     the ledger key's, what a request whose outcome was unknown is sent again under; a request names each gate once  (UNIQUE)
-- Money never moves here: bets, settlement and voids are ledger transactions that write these rows in the same database transaction
-- (PostgresLedger.PostWithinLockedAsync). The jackpot is the virtual pool of docs/THIET-KE-HU.md (model A, version 2): no money of it here.
--
-- On EVERY database (the migrations are one for all portals): while the game is closed nothing writes a row of it; its switch comes in
-- CLOSED, and its jackpot is off until Jackpot__Games__601__Enabled is set.
--
-- Live-safe: new functions, tables, a kind, a lease, a switch and a pool row, grants. One foreign key into a table that already exists —
-- the positions' into identity.player — takes its SHARE ROW EXCLUSIVE lock until this migration commits: a sign-up or a player's update
-- waits for the rest of this migration, which is short (every table is new and empty, nothing is scanned). Asked under the migrator's
-- lock timeout (LiveMigration): held by another, the migration gives way (55P03) and is tried again whole.

-- ---------------------------------------------------------------------------------------------------------------------
-- What four cells are (Games.BatMon.Wheels, Outcome, BonusCells)
-- ---------------------------------------------------------------------------------------------------------------------

-- One cell of each wheel, in wheel order: element i (from 1) is a cell of wheel i - 1, ids 8(i - 1) .. 8(i - 1) + 7.
CREATE FUNCTION game.batmon_cells_are_wheels(cells smallint[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT array_ndims(cells) = 1 AND cardinality(cells) = 4 AND array_lower(cells, 1) = 1
           AND (SELECT bool_and(c.cell IS NOT NULL AND c.cell BETWEEN 8 * (c.i - 1) AND 8 * (c.i - 1) + 7)
                  FROM unnest(cells) WITH ORDINALITY AS c(cell, i))
$$;

-- The jackpot's pattern: the four wheels on one gate (Outcome.IsJackpotPattern). Asked of cells that are wheels.
CREATE FUNCTION game.batmon_cells_are_jackpot(cells smallint[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT cells[1] % 8 = cells[2] % 8 AND cells[2] % 8 = cells[3] % 8 AND cells[3] % 8 = cells[4] % 8
$$;

-- ---------------------------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.batmon_round (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The canonical id (601): the lease, the switch, the pool and the levers are the game's.
    game_id      smallint    NOT NULL,
    -- The game's number of the round, from 1, one more each round: the client's sid (a number — "Đặt lại" keeps the last round's bets
    -- only when the new sid is the old + 1, T058/EightGateController.ts:530-540).
    counter      bigint      NOT NULL,
    -- 1 open - 2 closed (bets frozen, X2 and result drawn) - 3 settled - 5 frozen to void - 4 voided.
    status       smallint    NOT NULL DEFAULT 1,
    -- The schedule (contract §4): bets from opens_at until closes_at, when the X2 cells and the result are drawn and published (6026);
    -- the settlement at settles_at (6006); the next round at ends_at — 5 s later for a round that pops (the close moves it).
    opens_at     timestamptz NOT NULL,
    closes_at    timestamptz NOT NULL,
    settles_at   timestamptz NOT NULL,
    ends_at      timestamptz NOT NULL,
    -- When the bets were frozen: by closing (2) or to void (5).
    closed_at    timestamptz,
    settled_at   timestamptz,
    voided_at    timestamptz,
    -- The cell each wheel stops on, in wheel order (6006 rs.d): written by the close.
    result       smallint[],
    -- The X2 cell of each wheel, in wheel order (6026 bse): drawn by the close, never by an admin.
    bonus        smallint[],
    -- The close took the result from the admin's set result or auto-lose rather than from a fair draw (docs/THIET-KE-ADMIN-CAN-THIEP.md).
    steered      boolean     NOT NULL DEFAULT false,
    -- The round popped its jackpot: its ask decided popped in the close's transaction, its result the pattern on the ask's gate.
    jackpot      boolean     NOT NULL DEFAULT false,
    CONSTRAINT uq_batmon_round_counter UNIQUE (game_id, counter),
    CONSTRAINT ck_batmon_round_counter CHECK (counter >= 1),
    CONSTRAINT ck_batmon_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_batmon_round_schedule CHECK (opens_at < closes_at AND closes_at < settles_at AND settles_at <= ends_at),
    CONSTRAINT ck_batmon_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_batmon_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_batmon_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    -- A closed or settled round has its result and its X2 cells; an open or refunded one never had them.
    CONSTRAINT ck_batmon_round_result CHECK (
        (result IS NOT NULL) = (status IN (2, 3)) AND (result IS NULL OR game.batmon_cells_are_wheels(result))),
    CONSTRAINT ck_batmon_round_bonus CHECK (
        (bonus IS NOT NULL) = (status IN (2, 3)) AND (bonus IS NULL OR game.batmon_cells_are_wheels(bonus))),
    -- The pattern is the result exactly of a popped round; a lever never lays it (contract §8.3).
    CONSTRAINT ck_batmon_round_jackpot CHECK (
        CASE WHEN result IS NULL THEN NOT jackpot ELSE jackpot = game.batmon_cells_are_jackpot(result) END),
    CONSTRAINT ck_batmon_round_steered CHECK (NOT steered OR (status IN (2, 3) AND NOT jackpot))
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_batmon_round_live ON game.batmon_round (game_id) WHERE status IN (1, 2, 5);

-- The game's settled rounds by when they were settled: the history (6000 htr) and the day's ranking.
CREATE INDEX ix_batmon_round_settled ON game.batmon_round (game_id, settled_at DESC) WHERE status = 3;

-- The game's refunded rounds by when they were refunded: the reconciliation's window (RecentRounds, LedgerReconciler.BatMon.cs) reads
-- the rounds settled and refunded since it opened.
CREATE INDEX ix_batmon_round_voided ON game.batmon_round (game_id, voided_at DESC) WHERE status = 4;

-- Every UPDATE of a round is one of the four transitions; its game, number and schedule never change; the result, the X2 cells and the
-- marks are written by the close alone, and a round is marked popping exactly when its ask popped in this transaction. Assert-only: it
-- decides nothing, it refuses (CLAUDE.md section 8).
CREATE FUNCTION game.batmon_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    closes boolean := OLD.status = 1 AND NEW.status = 2;
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'batmon round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.counter, NEW.opens_at, NEW.closes_at, NEW.settles_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.counter, OLD.opens_at, OLD.closes_at, OLD.settles_at) THEN
        RAISE EXCEPTION 'batmon round % keeps the game, number and schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- A popping round rests longer from its close, by a minute at most; no other round's end ever changes.
    IF NEW.ends_at IS DISTINCT FROM OLD.ends_at
       AND NOT (closes AND NEW.jackpot AND NEW.ends_at > OLD.ends_at AND NEW.ends_at <= OLD.ends_at + interval '1 minute') THEN
        RAISE EXCEPTION 'batmon round % keeps its end, but a popping round ends later from its close, by a minute at most', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.result, NEW.bonus, NEW.steered, NEW.jackpot) IS DISTINCT FROM (OLD.result, OLD.bonus, OLD.steered, OLD.jackpot)
       AND NOT closes THEN
        RAISE EXCEPTION 'batmon round % keeps its result and its X2 cells once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- 🔴 A round closes popping exactly when its ask popped, in the close's own transaction: the runtime role cannot lay the pattern —
    -- every bet on its gate paid five times or more — on a round nobody asked to pop, nor close a popped ask's round on anything else.
    IF closes AND NEW.jackpot IS DISTINCT FROM (EXISTS (SELECT 1 FROM game.jackpot_pop AS p
                                                         WHERE p.game_id = NEW.game_id AND p.round_id = NEW.id AND p.status = 2)) THEN
        RAISE EXCEPTION 'batmon round % closes popping only with its popped ask, and with it always', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'batmon round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_batmon_round_assert_transition
    BEFORE UPDATE ON game.batmon_round
    FOR EACH ROW EXECUTE FUNCTION game.batmon_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------------------------
-- Positions and bets
-- ---------------------------------------------------------------------------------------------------------------------

-- One row per player and round: what the player has staked on every gate together and, written once by the settlement, what the round
-- gave back (the stake included; the jackpot's share is not in it — it is paid apart, docs/THIET-KE-HU.md §6).
CREATE TABLE game.batmon_round_player (
    round_id      bigint      NOT NULL REFERENCES game.batmon_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    -- Eight gates of at most 100,000,000 each.
    CONSTRAINT ck_batmon_round_player_stake CHECK (stake BETWEEN 1000 AND 800000000),
    -- Paytable.HighestReturn: a stake comes back at most nine times.
    CONSTRAINT ck_batmon_round_player_returned CHECK (returned BETWEEN 0 AND stake * 9)
);

CREATE INDEX ix_batmon_round_player_player ON game.batmon_round_player (player_id, round_id DESC);

-- One row per gate of a request: 6002 names one gate, 6010 several, each once (contract §5); a request is taken or refused whole, in one
-- ledger transaction keyed by its id.
CREATE TABLE game.batmon_bet (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the request arrives: the ledger key, what a request whose outcome was unknown is sent again under.
    request_id    uuid        NOT NULL,
    round_id      bigint      NOT NULL,
    player_id     bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id      bigint      NOT NULL,
    -- The gate, 0..7 (the client's eid less 100).
    gate          smallint    NOT NULL,
    amount        bigint      NOT NULL,
    placed_at     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_batmon_bet_request UNIQUE (request_id, gate),
    CONSTRAINT fk_batmon_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.batmon_round_player (round_id, player_id),
    CONSTRAINT ck_batmon_bet_gate CHECK (gate BETWEEN 0 AND 7),
    CONSTRAINT ck_batmon_bet_amount CHECK (amount BETWEEN 1000 AND 100000000)
);

-- A round's bets by player and gate: the settlement, what a player holds on each gate when a request comes.
CREATE INDEX ix_batmon_bet_round ON game.batmon_bet (round_id, player_id, gate);

-- A player's bets by day: the bet history (C7a).
CREATE INDEX ix_batmon_bet_player ON game.batmon_bet (player_id, placed_at DESC);

-- Every statement that inserts bets or positions: all their rounds are open. The round is read FOR SHARE — the lock a bet takes on it — so
-- a statement that slips in beside a close waits for it, and is then refused (as V690 for Keno 2415).
CREATE FUNCTION game.batmon_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.batmon_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'batmon round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_batmon_bet_assert_insert_open
    AFTER INSERT ON game.batmon_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.batmon_assert_written_while_round_open();

CREATE TRIGGER trg_batmon_round_player_assert_insert_open
    AFTER INSERT ON game.batmon_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.batmon_assert_written_while_round_open();

-- Every updated position: its key never changes; while it has no return its stake only GROWS, and only while its round is open; the
-- return is written once, with the stake as it was, and only once the round is settled. BEFORE and without effect of its own (CLAUDE.md
-- section 3.3): it reads the round and compares the rows.
CREATE FUNCTION game.batmon_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a batmon position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the batmon position of player % in round % has its return already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.batmon_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND (round_status <> 1 OR NEW.stake <= OLD.stake) THEN
        RAISE EXCEPTION 'the batmon position of player % in round % only grows, while its round is open (stake % to %, status %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake, round_status
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the return of a batmon position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_batmon_round_player_assert_update
    BEFORE UPDATE ON game.batmon_round_player
    FOR EACH ROW EXECUTE FUNCTION game.batmon_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's set result (chỉnh cầu): one pending result per game, laid by its next close (as Keno 2415's, V690). Four cells, never the
-- jackpot's pattern — that only the jackpot's pop lays (contract §8.3); the X2 cells are drawn whatever is set (the lead, 2026-12-17).
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.batmon_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    -- The cell of each wheel, in wheel order.
    result           smallint[]  NOT NULL,
    -- 1 pending (waits for the game's next close) - 2 applied - 3 cancelled (by the admin; a close never cancels one).
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint      REFERENCES game.batmon_round (id),
    applied_at       timestamptz,
    CONSTRAINT ck_batmon_result_override_result CHECK (
        game.batmon_cells_are_wheels(result) AND NOT game.batmon_cells_are_jackpot(result)),
    CONSTRAINT ck_batmon_result_override_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_batmon_result_override_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_batmon_result_override_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_batmon_result_override_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_batmon_result_override_pending ON game.batmon_result_override (game_id) WHERE status = 1;

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a round's escrow, owned by its game.batmon_round id.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.BatMonRoundEscrow (LedgerSmokeTests compares the two); 77 the lead's (2026-12-17).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (77, 'bat_mon_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's lease row, its switch CLOSED (the lead opens it after the deploy: game-switch 601 open), and its jackpot pool: 50,000,000
-- to start and after every pop, 100 ten-thousandths of every round's stakes, no cap (the lead, 2026-12-17, question 3; the owner changes
-- them with a later migration). The pool only grows while Jackpot__Games__601__Enabled is set.
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (601);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (601, false, now(), 'migration V750', 'Bát Môn (Hitclub, Go88) is brought in closed: it opens with game-switch 601 open');

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES (601, 50000000, 50000000, 100, NULL, now());

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.batmon_round, game.batmon_round_player, game.batmon_bet TO platform_app;

-- A round is inserted open, with its game, number and schedule; only a transition moves it, and only the close writes its draw.
GRANT INSERT (game_id, counter, opens_at, closes_at, settles_at, ends_at) ON game.batmon_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at, ends_at, result, bonus, steered, jackpot) ON game.batmon_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.batmon_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.batmon_round_player TO platform_app;

-- A bet is inserted whole and never changed.
GRANT INSERT (request_id, round_id, player_id, login_id, gate, amount) ON game.batmon_bet TO platform_app;

-- The admin host writes (and reads) the pending result; a new row is always pending, the game host stamps it applied.
GRANT SELECT ON game.batmon_result_override TO backoffice_app;
GRANT INSERT (game_id, result, created_by, note) ON game.batmon_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.batmon_result_override TO backoffice_app;
GRANT SELECT ON game.batmon_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at) ON game.batmon_result_override TO platform_app;
