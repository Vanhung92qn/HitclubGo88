-- The card tables (docs/THIET-KE-P6.md §5.5, §5.6, §5.8, §5.16; approved 2026-10-10): the table servers' slots, the
-- tables and who sits where, a round's row and its seats, and the words left for a player. Game 1 (Tiến Lên Miền Nam) is
-- the first game on them; nothing here knows a rule of any game.
--
-- A round in progress lives in the memory of ONE host. What lives here is the money and "who sits where":
--   * the HOLD at the deal, the SETTLEMENT at the end and the VOID are ledger transactions that write these rows in the
--     same database transaction (Platform.Infrastructure.Tables.CardTableStore, through PostgresLedger.PostWithinLockedAsync);
--   * the business — who is dealt in, what a round pays, when a table closes — lives in C#.
-- This file declares what must hold whatever the code does:
--   * a round moves only 1 → 2 (settled), 1 → 3 (voided), 1 → 4 (quarantined), 4 → 3; what it was dealt under never
--     changes; its results are written by the move to "settled" and by nothing else          (assert-only triggers)
--   * a settlement and a void of one round exclude each other: both move the status FROM 1, on the round's row
--   * one live round a table                                                                  (partial unique index)
--   * a round is of its table's game, stake, slot and epoch                                    (composite foreign key)
--   * a table is of a game the schema NAMES as hosted by its tables (game.card_game)                (foreign key)
--   * a round has exactly the seats its hold named, each holding the round's hold               (triggers, one deferred)
--   * a round is settled only with the results of EVERY one of its seats                        (deferred trigger)
--   * the house takes no more than the round's own rate of the base the settlement SAID, and that base is within what
--     the OTHER seats hold                                                                      (CHECK on the round)
--   * no seat loses more than its hold                                                          (CHECK on the seat)
--   * one table an account, one player a place                                                 (partial unique indexes)
--   * a round id's hold is answered ONCE, for good: applied — the round exists — or refused — and then no round ever
--     exists under that id                                                         (primary key + composite foreign key)
--   * a closed table stays closed, a seat that ended stays ended, a slot's epoch never goes back  (assert-only triggers)
--   * who voided a round by hand, and who switched the serving slot, is recorded, for good  (CHECK, trigger, privileges)
--   * the runtime role adds rows and moves them forward: no DELETE, and UPDATE only on the columns a move writes
--                                                                                              (column privileges)
--
-- Tests rewrite these rows on purpose as the OWNER with SET LOCAL session_replication_role = replica, which only a
-- superuser can set: no trigger of this file is in the runtime role's way to money.
--
-- The two DEFERRED checks (GAM14, GAM16) raise at COMMIT, and the ledger tells a failure at COMMIT that is not its own
-- (LDG…) as an outcome it does not know: a store that tripped one would be answered "unknown" on every attempt, no coin
-- moved. Neither can be tripped through the store — a hold writes exactly `dealt` seats, a settlement compares what it
-- wrote with the round's seats before it commits — so they are walls against everyone ELSE (review rs1, L1 and L4).

-- ---------------------------------------------------------------------------------------------------
-- The ledger's reference data: one transaction kind and one account kind. (The account kind of a hold —
-- player_table_stack, 3 — exists since V002.)
-- ---------------------------------------------------------------------------------------------------

INSERT INTO ledger.transaction_kind (code, name) VALUES (23, 'table_hold');

-- RAKE PENDING COLLECTION (measurement M1, docs/soat/p6/m1-quyet-toan.md: decided before this migration was final).
-- A settlement that credited the ONE house_rake row would hold that row's lock to its COMMIT, and the settlements of
-- every table of every host would queue there — holding the seats' main accounts meanwhile. So the rake of a card round
-- is booked on one of SIXTEEN accounts of a kind of its own: the one its round id names (round id mod 16;
-- CardTableStore.RakeShardOf). The house's money all the same: the worker collects the sixteen into house_rake, one
-- ledger transaction of its own (step P6.2b), and what the house has taken is house_rake plus what is pending.
-- Not a singleton kind and never negative; owner_id is the shard, 0…15. Like the singleton accounts (V002: 8e15 + kind)
-- the shards take ids far above every ordinary account's — 7e15 + kind × 100 + shard, below the singletons: rows are
-- locked in ascending id order, so a settlement locks its shard after every seat's accounts and holds it for the
-- shortest time, and the collection locks the sixteen and then house_rake.
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES (32, 'house_rake_pending', false, false);

INSERT INTO ledger.account (id, kind, allow_negative, singleton, owner_id) OVERRIDING SYSTEM VALUE
SELECT 7000000000003200 + shard, 32, false, false, shard
  FROM generate_series(0, 15) AS shard;

-- ---------------------------------------------------------------------------------------------------
-- The switch of game 1: inserted CLOSED. An operator opens it (`Platform.Worker game-switch 1 open --by <name>`): no
-- game opens itself at a deploy (V012; docs/THIET-KE-P6.md §5.16).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (1, false, now(), 'migration V013', 'Tiến Lên Miền Nam: closed until an operator opens it');

-- ---------------------------------------------------------------------------------------------------
-- Table servers: one row a slot (the client's servers[].id). A slot is HELD by one process start at a time; whatever
-- names an earlier epoch is refused or swept (the fence has no time condition: §5.16).
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.card_host (
    slot          smallint    PRIMARY KEY,
    -- What the deployment means the slot to do, not whether a process lives: 0 stopped · 1 serving · 2 retiring.
    state         smallint    NOT NULL DEFAULT 0,
    -- Moved on by every process start of the slot and by every fencing; never back.
    epoch         bigint      NOT NULL DEFAULT 0,
    -- The process that may act for the slot. NULL: fenced off, or stopped cleanly.
    incarnation   uuid,
    heartbeat_at  timestamptz NOT NULL DEFAULT '-infinity',
    -- Everything of the slot's earlier epochs is closed, voided or quarantined: by its own start-up, or by the reaper.
    ready_at      timestamptz,
    -- With state 2: rounds still running then are voided.
    retire_by     timestamptz,
    -- The reaper's first look (it fences at its second).
    suspect_at    timestamptz,
    -- One digit: the first character of a table number is its server (JoinTablePopup.ts:43-54).
    CONSTRAINT ck_card_host_slot   CHECK (slot BETWEEN 1 AND 9),
    CONSTRAINT ck_card_host_state  CHECK (state IN (0, 1, 2)),
    CONSTRAINT ck_card_host_epoch  CHECK (epoch >= 0),
    CONSTRAINT ck_card_host_retire CHECK ((retire_by IS NULL) = (state <> 2))
);

INSERT INTO game.card_host (slot) VALUES (1), (2);

CREATE FUNCTION game.card_host_assert_change() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.slot <> OLD.slot OR NEW.epoch < OLD.epoch THEN
        RAISE EXCEPTION 'slot % keeps its number, and its epoch never goes back (% to %)', OLD.slot, OLD.epoch, NEW.epoch
            USING ERRCODE = 'GAM15';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_card_host_assert_change
    BEFORE UPDATE ON game.card_host
    FOR EACH ROW EXECUTE FUNCTION game.card_host_assert_change();

-- Every switch of the serving slot (the worker's tables-switch: the deploy's step 2, or a person), one row each, for good:
-- which slot was set retiring (none at a first start), which serves from then, the limit it was given, and who asked. The
-- runtime role adds rows and changes none (privileges below).
CREATE TABLE game.card_host_switch (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    switched_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    from_slot        smallint    REFERENCES game.card_host (slot),
    to_slot          smallint    NOT NULL REFERENCES game.card_host (slot),
    retire_limit_ms  bigint      NOT NULL,
    retire_by        timestamptz,
    switched_by      text        NOT NULL,
    -- Serving or retiring slots nobody held, sent straight to stopped by this switch (their colour is gone).
    stopped          smallint[]  NOT NULL DEFAULT '{}',
    CONSTRAINT ck_card_host_switch_limit CHECK (retire_limit_ms BETWEEN 0 AND 86400000),
    CONSTRAINT ck_card_host_switch_slots CHECK (from_slot IS DISTINCT FROM to_slot AND (from_slot IS NULL) = (retire_by IS NULL)),
    CONSTRAINT ck_card_host_switch_by    CHECK (length(btrim(switched_by)) BETWEEN 1 AND 100)
);

-- ---------------------------------------------------------------------------------------------------
-- The games HOSTED BY THEIR TABLES, tables, and who sits where
-- ---------------------------------------------------------------------------------------------------

-- A game whose rounds are its tables' (game.card_round): no lease drives it, and it never has a row of game.round. The
-- schema SAYS which games those are, so that nobody has to guess it from what a game lacks — a lease-driven game whose
-- host never came up has no lease and no round either, and the rollout's probe must fail THAT one and pass a card
-- game (deploy/scripts/game-probe.sh asks this table). A new card game is one more row here, in the migration that
-- brings its switch.
CREATE TABLE game.card_game (
    game_id  smallint  PRIMARY KEY REFERENCES game.game_switch (game_id)
);

INSERT INTO game.card_game (game_id) VALUES (1);

CREATE TABLE game.card_table (
    -- The client's rid.
    id                  bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid: a game hosted by its tables; its switch is game.game_switch.
    game_id             smallint    NOT NULL REFERENCES game.card_game (game_id),
    host_slot           smallint    NOT NULL REFERENCES game.card_host (slot),
    -- The epoch of the process start that holds its actor: a table of an epoch its slot has left is dead.
    host_epoch          bigint      NOT NULL,
    stake               bigint      NOT NULL,
    seats               smallint    NOT NULL,
    -- 1 open · 2 closed.
    status              smallint    NOT NULL DEFAULT 1,
    opened_at           timestamptz NOT NULL DEFAULT clock_timestamp(),
    closed_at           timestamptz,
    -- An operator asked its host to close it.
    close_requested_at  timestamptz,
    -- The target of game.card_round's foreign key: a round is of its table's game, slot, epoch and stake.
    CONSTRAINT uq_card_table_identity UNIQUE (id, game_id, host_slot, host_epoch, stake),
    -- Pool numbers start there (docs/THIET-KE-P6.md §5.8).
    CONSTRAINT ck_card_table_id     CHECK (id < 2000000000),
    CONSTRAINT ck_card_table_stake  CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_card_table_seats  CHECK (seats BETWEEN 2 AND 9),
    CONSTRAINT ck_card_table_status CHECK (status IN (1, 2) AND (closed_at IS NULL) = (status = 1))
);

CREATE INDEX ix_card_table_open ON game.card_table (host_slot, game_id, stake, seats) WHERE status = 1;

-- A table is closed once, for good. "A round that is playing under a CLOSED table" is what the resolver of rounds in
-- doubt looks for, and "the table is open" is the latch of a hold (read FOR SHARE in its transaction): a table that
-- could open again would undo both.
CREATE FUNCTION game.card_table_assert_change() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.game_id, NEW.host_slot, NEW.host_epoch, NEW.stake, NEW.seats, NEW.opened_at)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.host_slot, OLD.host_epoch, OLD.stake, OLD.seats, OLD.opened_at) THEN
        RAISE EXCEPTION 'table % keeps its game, its host, its stake and its size', OLD.id
            USING ERRCODE = 'GAM15';
    END IF;

    IF OLD.status = 2 AND (NEW.status, NEW.closed_at) IS DISTINCT FROM (OLD.status, OLD.closed_at) THEN
        RAISE EXCEPTION 'table % is closed: it stays closed, at the time it was closed', OLD.id
            USING ERRCODE = 'GAM15';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_card_table_assert_change
    BEFORE UPDATE ON game.card_table
    FOR EACH ROW EXECUTE FUNCTION game.card_table_assert_change();

-- Who sits where. ONE ROW A SITTING: it is never deleted and never opened again — it ends (left_at). The two partial
-- unique indexes ARE the rules "one table per account" and "one player per place".
CREATE TABLE game.card_seat (
    id         bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    table_id   bigint      NOT NULL REFERENCES game.card_table (id),
    seat       smallint    NOT NULL,
    player_id  bigint      NOT NULL REFERENCES identity.player (id),
    seated_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    left_at    timestamptz,
    CONSTRAINT ck_card_seat_seat CHECK (seat BETWEEN 0 AND 8)
);

CREATE UNIQUE INDEX uq_card_seat_player ON game.card_seat (player_id)      WHERE left_at IS NULL;
CREATE UNIQUE INDEX uq_card_seat_place  ON game.card_seat (table_id, seat) WHERE left_at IS NULL;

CREATE FUNCTION game.card_seat_assert_change() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.table_id, NEW.seat, NEW.player_id, NEW.seated_at)
       IS DISTINCT FROM (OLD.id, OLD.table_id, OLD.seat, OLD.player_id, OLD.seated_at)
       OR (OLD.left_at IS NOT NULL AND NEW.left_at IS DISTINCT FROM OLD.left_at) THEN
        RAISE EXCEPTION 'seat row % is one sitting: nothing of it changes but its end, and that once', OLD.id
            USING ERRCODE = 'GAM15';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_card_seat_assert_change
    BEFORE UPDATE ON game.card_seat
    FOR EACH ROW EXECUTE FUNCTION game.card_seat_assert_change();

-- ---------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------

-- Round ids. A host draws them AHEAD of need — an id is known before its hold: it is the hold's idempotency key and
-- its reference — one BLOCK a call: nextval reserves [value, value + 63] for its caller alone, whoever else draws.
-- Never a counter of a process: a counter is back at 1 after a restart, and a new round's key would be an old round's.
-- Ids lost with a process, and the id of a hold that was refused, are gaps.
CREATE SEQUENCE game.card_round_id AS bigint INCREMENT BY 64 START WITH 1 MINVALUE 1 NO CYCLE;

-- What became of the HOLD asked under a round id — said once, for good:
--   applied  the hold's ledger transaction committed; game.card_round has the round (written in that transaction);
--   refused  the hold was examined and refused: no money moved, no round began, and the id is SPENT. Every attempt of
--            that id, whenever its bytes reach the database, reads this refusal — whether or not its reason still holds.
-- Why a refusal is written at all: an attempt the host gave up on a connection is still executed when it arrives. With
-- nothing written, it would commit a hold — after the switch was opened again, after the seat that could not cover was
-- paid — under an id its table took as "holds nothing, and never will" (review of the frame, FM2-3). The two outcomes
-- exclude each other on the primary key; a round can only exist under an id answered "applied" (the foreign key of
-- game.card_round names both columns).
CREATE TABLE game.card_hold_answer (
    round_id     bigint      PRIMARY KEY,
    applied      boolean     NOT NULL,
    -- Refused: why, as the attempt that examined the hold found it (HoldRefusal as JSON) — what every later attempt answers.
    refusal      jsonb,
    answered_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- The target of game.card_round's foreign key.
    CONSTRAINT uq_card_hold_answer_applied UNIQUE (round_id, applied),
    CONSTRAINT ck_card_hold_answer_refusal CHECK (applied = (refusal IS NULL))
);

-- One game at a table. Inserted in the hold's ledger transaction; ended in the settlement's or the void's.
CREATE TABLE game.card_round (
    id              bigint      PRIMARY KEY,
    table_id        bigint      NOT NULL,
    game_id         smallint    NOT NULL,
    host_slot       smallint    NOT NULL,
    host_epoch      bigint      NOT NULL,
    -- 1 playing (holds taken) · 2 settled · 3 voided · 4 quarantined.
    status          smallint    NOT NULL DEFAULT 1,
    stake           bigint      NOT NULL,
    -- Per seat: what the round may cost a player at most.
    hold            bigint      NOT NULL,
    -- How many seats the hold named: what bounds the rake's base.
    dealt           smallint    NOT NULL,
    rake_bp         integer     NOT NULL,
    -- The game's rules the round is played and replayed under.
    rules_version   integer     NOT NULL,
    -- What the game was told at the deal (Tiến Lên: {"opening":true}); opaque here.
    parameters      jsonb       NOT NULL,
    held_at         timestamptz NOT NULL DEFAULT clock_timestamp(),
    ended_at        timestamptz,
    -- Settled: THE RAKE'S BASE, as the settlement SAID it — never derived from the nets.
    collected       bigint,
    rake            bigint,
    -- Voided: 1 host died · 2 retire limit · 3 table fault · 4 stop · 5 operator · 6 not dealt.
    void_reason     smallint,
    -- It could be neither settled nor voided: an operator resolves it.
    quarantined_at  timestamptz,
    -- Settled: how `record` is encoded, and the record — the deal, every move, which moves the machine made.
    record_format   smallint,
    record          bytea,
    -- Always true: the second column of the foreign key that lets a round exist only under an id whose hold was applied.
    hold_applied    boolean     NOT NULL DEFAULT true,
    -- Voided BY HAND (the worker's tables-void, reason 5): who, and why — written by that void, and by nothing else.
    voided_by       text,
    void_note       text,
    CONSTRAINT fk_card_round_table FOREIGN KEY (table_id, game_id, host_slot, host_epoch, stake)
        REFERENCES game.card_table (id, game_id, host_slot, host_epoch, stake),
    CONSTRAINT fk_card_round_hold_answer FOREIGN KEY (id, hold_applied)
        REFERENCES game.card_hold_answer (round_id, applied),
    CONSTRAINT ck_card_round_hold_applied CHECK (hold_applied),
    CONSTRAINT ck_card_round_status  CHECK (status IN (1, 2, 3, 4) AND (ended_at IS NULL) = (status IN (1, 4))),
    CONSTRAINT ck_card_round_hold    CHECK (hold BETWEEN 1 AND 9007199254740991 AND stake BETWEEN 1 AND hold AND dealt BETWEEN 2 AND 9),
    CONSTRAINT ck_card_round_rake    CHECK (rake_bp BETWEEN 0 AND 10000),
    -- The four results are there exactly when the round is settled.
    CONSTRAINT ck_card_round_settled CHECK (num_nonnulls(collected, rake, record, record_format) = CASE WHEN status = 2 THEN 4 ELSE 0 END),
    CONSTRAINT ck_card_round_voided  CHECK ((status = 3) = (void_reason IS NOT NULL) AND void_reason BETWEEN 1 AND 6),
    CONSTRAINT ck_card_round_quarantined CHECK (status <> 4 OR quarantined_at IS NOT NULL),
    CONSTRAINT ck_card_round_voided_by CHECK (num_nonnulls(voided_by, void_note) IN (0, 2)
                                              AND (voided_by IS NULL OR (status = 3 AND void_reason = 5
                                                                         AND length(btrim(voided_by)) BETWEEN 1 AND 100
                                                                         AND length(btrim(void_note)) BETWEEN 1 AND 500))),
    -- The settlement's brake on the house's take, as the row itself can state it (ITableMoney.SettleAsync): the base
    -- within what the OTHER seats hold, and the rake no more than the round's own rate of the base, rounded down.
    CONSTRAINT ck_card_round_money   CHECK (collected IS NULL OR (collected BETWEEN 0 AND (dealt - 1) * hold
                                                                 AND rake BETWEEN 0 AND div(collected::numeric * rake_bp, 10000)))
);

-- One live round per table.
CREATE UNIQUE INDEX uq_card_round_live ON game.card_round (table_id) WHERE status = 1;
-- A slot's sweep: the rounds still playing of its earlier epochs.
CREATE INDEX ix_card_round_host_live ON game.card_round (host_slot, host_epoch) WHERE status = 1;
CREATE INDEX ix_card_round_quarantined ON game.card_round (id) WHERE status = 4;

-- Every UPDATE of a round is one of the four moves, and what it was dealt under never changes. Assert-only: it decides
-- nothing, it refuses (CLAUDE.md §8). A settlement and a void both move the status FROM 1: whichever writes the row
-- second waits for the first, then finds the status moved and writes nothing.
CREATE FUNCTION game.card_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 3, 4)) OR (OLD.status = 4 AND NEW.status = 3)) THEN
        RAISE EXCEPTION 'card round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM11';
    END IF;

    IF (NEW.id, NEW.table_id, NEW.game_id, NEW.host_slot, NEW.host_epoch, NEW.stake, NEW.hold, NEW.dealt, NEW.rake_bp,
        NEW.rules_version, NEW.parameters, NEW.held_at, NEW.hold_applied)
       IS DISTINCT FROM
       (OLD.id, OLD.table_id, OLD.game_id, OLD.host_slot, OLD.host_epoch, OLD.stake, OLD.hold, OLD.dealt, OLD.rake_bp,
        OLD.rules_version, OLD.parameters, OLD.held_at, OLD.hold_applied) THEN
        RAISE EXCEPTION 'card round % keeps what it was dealt under: its table, its host, its stake, its hold, its seats, its rate, its rules and its parameters', OLD.id
            USING ERRCODE = 'GAM12';
    END IF;

    -- Who voided a round by hand, and why, is written by the move to "voided", and by nothing else.
    IF (NEW.voided_by, NEW.void_note) IS DISTINCT FROM (OLD.voided_by, OLD.void_note) AND NOT (NEW.status = 3 AND OLD.status IN (1, 4)) THEN
        RAISE EXCEPTION 'card round % is given who voided it by its void alone', OLD.id
            USING ERRCODE = 'GAM12';
    END IF;

    -- The time a round was quarantined is written by the move to "quarantined", and kept by the void that may follow.
    IF NEW.quarantined_at IS DISTINCT FROM OLD.quarantined_at AND NOT (OLD.status = 1 AND NEW.status = 4) THEN
        RAISE EXCEPTION 'card round % is given its quarantine time by the move to "quarantined" alone', OLD.id
            USING ERRCODE = 'GAM12';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_card_round_assert_transition
    BEFORE UPDATE ON game.card_round
    FOR EACH ROW EXECUTE FUNCTION game.card_round_assert_transition();

CREATE TABLE game.card_round_seat (
    round_id       bigint   NOT NULL REFERENCES game.card_round (id),
    seat           smallint NOT NULL,
    player_id      bigint   NOT NULL REFERENCES identity.player (id),
    -- 1 a player · 2 a bot (P7; P6 writes 1 only).
    actor_kind     smallint NOT NULL DEFAULT 1,
    -- A player's OWN live login at the hold (the third money check); its address and device are copied then: the login
    -- row is deleted later (no foreign key).
    login_id       bigint,
    login_ip       inet,
    device_id      text,
    hold           bigint   NOT NULL,
    -- Settled: what the round gave (+) or took (−); written once.
    net            bigint,
    -- Settled: the rake this seat paid (the game names the seat or seats that pay it).
    rake           bigint,
    -- Settled: the seat's main balance right after the settlement, computed inside it from the locked balance.
    balance_after  bigint,
    -- Settled: the turns the seat had, and how many of them the machine played.
    turns          integer,
    machine_turns  integer,
    PRIMARY KEY (round_id, seat),
    CONSTRAINT uq_card_round_seat_player UNIQUE (round_id, player_id),
    CONSTRAINT ck_card_round_seat_seat  CHECK (seat BETWEEN 0 AND 8),
    CONSTRAINT ck_card_round_seat_actor CHECK (actor_kind IN (1, 2) AND (actor_kind = 1) = (login_id IS NOT NULL)),
    CONSTRAINT ck_card_round_seat_hold  CHECK (hold BETWEEN 1 AND 9007199254740991),
    -- The five results are written together or not at all; no seat loses more than its hold.
    CONSTRAINT ck_card_round_seat_net   CHECK (num_nonnulls(net, rake, balance_after, turns, machine_turns) IN (0, 5)
                                               AND (net IS NULL OR (net >= -hold AND rake >= 0 AND balance_after >= 0
                                                                    AND turns >= 0 AND machine_turns BETWEEN 0 AND turns)))
);

-- A player's rounds, newest first.
CREATE INDEX ix_card_round_seat_player ON game.card_round_seat (player_id, round_id DESC);

-- Every statement that inserts seats of a round: the round has no more seats than its hold named, and each holds the
-- round's hold. With the deferred check below (exactly as many, when the round's transaction commits) a round has the
-- seats of its hold and no other, for good: none can be added later (it would be one too many) and none removed (no
-- role but the owner may delete). `dealt` is what bounds the rake's base in ck_card_round_money: it must be true.
CREATE FUNCTION game.card_round_seat_assert_insert() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    wrong record;
BEGIN
    FOR wrong IN
        SELECT r.id, r.dealt, r.hold, count(*) AS seats, count(*) FILTER (WHERE s.hold <> r.hold) AS other_holds
          FROM game.card_round AS r
          JOIN game.card_round_seat AS s ON s.round_id = r.id
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
         GROUP BY r.id, r.dealt, r.hold
        HAVING count(*) > r.dealt OR count(*) FILTER (WHERE s.hold <> r.hold) > 0
    LOOP
        RAISE EXCEPTION 'card round % was dealt to % seats holding % each: it has % seats, % of them holding another amount',
                        wrong.id, wrong.dealt, wrong.hold, wrong.seats, wrong.other_holds
            USING ERRCODE = 'GAM14';
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_card_round_seat_assert_insert
    AFTER INSERT ON game.card_round_seat
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.card_round_seat_assert_insert();

-- When the transaction that inserted a round commits: the round has exactly the seats its hold named. Fired early
-- (SET CONSTRAINTS ... IMMEDIATE) it fails closed while seats are missing, and the trigger above refuses a seat added
-- after it has passed.
CREATE FUNCTION game.card_round_assert_seats() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seats bigint;
BEGIN
    SELECT count(*) INTO seats FROM game.card_round_seat AS s WHERE s.round_id = NEW.id;
    IF seats <> NEW.dealt THEN
        RAISE EXCEPTION 'card round % was dealt to % seats and has % seat rows', NEW.id, NEW.dealt, seats
            USING ERRCODE = 'GAM14';
    END IF;

    RETURN NULL;
END
$$;

CREATE CONSTRAINT TRIGGER trg_card_round_assert_seats
    AFTER INSERT ON game.card_round
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW EXECUTE FUNCTION game.card_round_assert_seats();

-- A round moved to "settled" has the results of every one of its seats when its transaction commits (review rs1, L1).
-- Without it a transaction could settle a round with NONE of its seats' results, or some: they could never be written
-- afterwards (GAM13), a void would find the round settled, and the stacks would keep the holds. Assert-only.
CREATE FUNCTION game.card_round_assert_settled() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    missing bigint;
BEGIN
    SELECT count(*) INTO missing FROM game.card_round_seat AS s WHERE s.round_id = NEW.id AND s.net IS NULL;
    IF missing > 0 THEN
        RAISE EXCEPTION 'card round % is settled and % of its seats have no result', NEW.id, missing
            USING ERRCODE = 'GAM16';
    END IF;

    RETURN NULL;
END
$$;

CREATE CONSTRAINT TRIGGER trg_card_round_assert_settled
    AFTER UPDATE ON game.card_round
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW
    WHEN (NEW.status = 2 AND OLD.status <> 2)
    EXECUTE FUNCTION game.card_round_assert_settled();

-- Every updated seat of a round: who sat there and what it held never change, and its results are written ONCE.
-- BEFORE, and without any effect of its own (CLAUDE.md §3.3): it only compares the row with what would replace it.
CREATE FUNCTION game.card_round_seat_assert_change() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.round_id, NEW.seat, NEW.player_id, NEW.actor_kind, NEW.login_id, NEW.login_ip, NEW.device_id, NEW.hold)
       IS DISTINCT FROM
       (OLD.round_id, OLD.seat, OLD.player_id, OLD.actor_kind, OLD.login_id, OLD.login_ip, OLD.device_id, OLD.hold) THEN
        RAISE EXCEPTION 'seat % of card round % keeps its player, its login and its hold', OLD.seat, OLD.round_id
            USING ERRCODE = 'GAM13';
    END IF;

    -- The five results are NULL together or not at all (ck_card_round_seat_net).
    IF OLD.net IS NOT NULL THEN
        RAISE EXCEPTION 'seat % of card round % has its result stored: nothing of it changes any more', OLD.seat, OLD.round_id
            USING ERRCODE = 'GAM13';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_card_round_seat_assert_change
    BEFORE UPDATE ON game.card_round_seat
    FOR EACH ROW EXECUTE FUNCTION game.card_round_seat_assert_change();

-- Every statement that writes seats' results: their round is SETTLED, and it was this very transaction that settled it
-- (the round's row version is this transaction's own: xmin, as ledger.entry_prepare proves "the same transaction").
-- "Settled" is final (the transition trigger), so the results are written by the settlement and by nothing else —
-- neither before it, nor after it by a later transaction (review P5.6, M-2: a stored outcome is written once IN THE
-- DATABASE). The settlement moves the round and writes its seats in one statement; this runs when that statement ends.
CREATE FUNCTION game.card_round_seat_assert_settling() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status, r.xmin IS NOT DISTINCT FROM pg_catalog.xid(pg_catalog.pg_current_xact_id()) AS own
          FROM game.card_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
    LOOP
        IF seen.status <> 2 OR NOT seen.own THEN
            RAISE EXCEPTION 'card round % is not being settled by this transaction (status %): its seats take no result',
                            seen.id, seen.status
                USING ERRCODE = 'GAM13';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_card_round_seat_assert_settling
    AFTER UPDATE ON game.card_round_seat
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.card_round_seat_assert_settling();

-- ---------------------------------------------------------------------------------------------------
-- Reports and notices
-- ---------------------------------------------------------------------------------------------------

-- "Báo quây": recorded, nothing else (the owner's decision of 2026-10-09).
CREATE TABLE game.card_report (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    table_id     bigint      NOT NULL REFERENCES game.card_table (id),
    -- The round running at the table then, if any.
    round_id     bigint,
    reporter_id  bigint      NOT NULL REFERENCES identity.player (id),
    -- Who sat where when it was sent.
    seated       jsonb       NOT NULL,
    created_at   timestamptz NOT NULL DEFAULT clock_timestamp()
);

-- Something a player must READ: shown at the next lobby-path login, or as the answer of the next stake tile (§5.8).
CREATE TABLE game.player_notice (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    player_id   bigint      NOT NULL REFERENCES identity.player (id),
    body        text        NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    shown_at    timestamptz,
    CONSTRAINT ck_player_notice_body CHECK (length(body) BETWEEN 1 AND 1000)
);

CREATE INDEX ix_player_notice_pending ON game.player_notice (player_id, id) WHERE shown_at IS NULL;

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.card_game, game.card_host, game.card_host_switch, game.card_table, game.card_seat, game.card_hold_answer,
    game.card_round, game.card_round_seat, game.card_report, game.player_notice TO platform_app;

GRANT INSERT (from_slot, to_slot, retire_limit_ms, retire_by, switched_by, stopped) ON game.card_host_switch TO platform_app;

-- nextval alone: the runtime role can never set the sequence back (setval needs UPDATE).
GRANT USAGE ON SEQUENCE game.card_round_id TO platform_app;

-- No slot: slots are added by a migration.
GRANT UPDATE (state, epoch, incarnation, heartbeat_at, ready_at, retire_by, suspect_at) ON game.card_host TO platform_app;

-- No status: a table is inserted open.
GRANT INSERT (game_id, host_slot, host_epoch, stake, seats) ON game.card_table TO platform_app;
GRANT UPDATE (status, closed_at, close_requested_at) ON game.card_table TO platform_app;

GRANT INSERT (table_id, seat, player_id) ON game.card_seat TO platform_app;
GRANT UPDATE (left_at) ON game.card_seat TO platform_app;

-- An answer is written once: no UPDATE.
GRANT INSERT (round_id, applied, refusal) ON game.card_hold_answer TO platform_app;

-- No status, no result: a round is inserted playing, and only a move writes the rest.
GRANT INSERT (id, table_id, game_id, host_slot, host_epoch, stake, hold, dealt, rake_bp, rules_version, parameters)
    ON game.card_round TO platform_app;
GRANT UPDATE (status, ended_at, collected, rake, void_reason, quarantined_at, record_format, record, voided_by, void_note) ON game.card_round TO platform_app;

-- No actor kind (P6 writes players only), no result.
GRANT INSERT (round_id, seat, player_id, login_id, login_ip, device_id, hold) ON game.card_round_seat TO platform_app;
GRANT UPDATE (net, rake, balance_after, turns, machine_turns) ON game.card_round_seat TO platform_app;

GRANT INSERT (table_id, round_id, reporter_id, seated) ON game.card_report TO platform_app;

GRANT INSERT (player_id, body) ON game.player_notice TO platform_app;
GRANT UPDATE (shown_at) ON game.player_notice TO platform_app;
