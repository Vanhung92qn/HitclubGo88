-- Xóc Đĩa Tứ Linh (gid 14): its rounds, bets, per-gate totals and per-player results, the escrow kind of its rounds, its
-- lease row and its switch — inserted CLOSED (docs/THIET-KE-XOC-DIA.md §4.3, owner-approved 2026-10-15).
--
-- A house game: every bet stands alone against the house, no balancing, no rake. Business decisions — what each gate pays
-- (1% edge), which bets are taken — live in C# (Games.XocDia, Platform.Infrastructure.Games.XocDia). This file declares
-- what must hold whatever the code does:
--   * a round is inserted WITH its result — four coins and the key — and the MD5 the client shows before the bets is the
--     MD5 of that result: md5(c1 || '-' || c2 || '-' || c3 || '-' || c4 || '|' || key) (docs/HOP-DONG-XOC-DIA.md §8)  (CHECK)
--   * nothing of a round's result or schedule ever changes; a round moves only 1 → 2 → 3 or 1 → 5 → 4  (assert-only trigger)
--   * at most one live round (1, 2 or 5) per ROOM (the four plates run at once); game numbers are unique per room
--                                                                                       (partial unique index, UNIQUE)
--   * bets, gate totals and positions are written only while their round is open; a player's result is written once,
--     only when the round is settled                                                                         (triggers)
--
-- Its own tables (not game.round's), its own escrow kind: the reconciler of Xóc Đĩa reads these rows against the ledger — each
-- round's escrow, each position the sum of its bets, each player paid the return stored on its position. It does not work
-- the returns out again from the bets and the coins. Money never moves here: bets, settlement and voids are ledger
-- transactions that write these rows in the same database transaction (PostgresLedger.PostWithinLockedAsync).
--
-- Four rooms, by index: 0 Hoàng Kim Long (VIP), 1 Hoa Chu Tước, 2 Hải Huyền Vũ, 3 Phong Bạch Hổ. The plugin name ↔ room
-- index mapping lives in the host config; whether a room SHOWS the MD5 is a display setting — every room draws its result
-- the same fair way, so the key and MD5 are kept for every round.

-- ---------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.xocdia_round (
    id                bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid (14).
    game_id           smallint    NOT NULL,
    -- Which of the four plates: 0 Long, 1 Chu Tước, 2 Huyền Vũ, 3 Bạch Hổ.
    room              smallint    NOT NULL,
    -- The game number players see in this room ("#" + gn).
    gn                bigint      NOT NULL,
    -- 1 open · 2 closed (bets frozen) · 3 settled · 5 frozen to void · 4 voided.
    status            smallint    NOT NULL DEFAULT 1,
    -- What the round is played under, copied from the room's configuration when it opens.
    min_stake         bigint      NOT NULL,
    -- The schedule, from the open (Games.XocDia.RoundTimes): shaking, betting, the lock, the result, settlement and the end.
    opens_at          timestamptz NOT NULL,
    betting_at        timestamptz NOT NULL,
    closes_at         timestamptz NOT NULL,
    reveals_at        timestamptz NOT NULL,
    settles_at        timestamptz NOT NULL,
    ends_at           timestamptz NOT NULL,
    -- When the bets were frozen: by closing (2) or to void (5).
    closed_at         timestamptz,
    settled_at        timestamptz,
    voided_at         timestamptz,
    -- The result, drawn at the open with the operating system's cryptographic generator: four coins, 0 red or 1 white.
    coin1             smallint    NOT NULL,
    coin2             smallint    NOT NULL,
    coin3             smallint    NOT NULL,
    coin4             smallint    NOT NULL,
    -- The secret half of the commitment: on the wire only with the result.
    result_key        text        NOT NULL,
    md5               text        NOT NULL,
    CONSTRAINT uq_xocdia_round_gn UNIQUE (game_id, room, gn),
    CONSTRAINT ck_xocdia_round_room CHECK (room BETWEEN 0 AND 3),
    CONSTRAINT ck_xocdia_round_gn CHECK (gn >= 1),
    CONSTRAINT ck_xocdia_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_xocdia_round_min_stake CHECK (min_stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_xocdia_round_schedule CHECK (
        opens_at < betting_at AND betting_at < closes_at AND closes_at < reveals_at
        AND reveals_at < settles_at AND settles_at < ends_at),
    CONSTRAINT ck_xocdia_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_xocdia_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_xocdia_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    CONSTRAINT ck_xocdia_round_coins CHECK (coin1 IN (0, 1) AND coin2 IN (0, 1) AND coin3 IN (0, 1) AND coin4 IN (0, 1)),
    -- 32 characters of the alphabet Games.XocDia.Commitment.KeyAlphabet (digits and letters): the separator "|" is not one.
    CONSTRAINT ck_xocdia_round_key CHECK (result_key ~ '^[0-9A-Za-z]{32}$'),
    CONSTRAINT ck_xocdia_round_commitment CHECK (
        md5 = md5(coin1::text || '-' || coin2::text || '-' || coin3::text || '-' || coin4::text || '|' || result_key))
);

-- One live round per ROOM: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_xocdia_round_live ON game.xocdia_round (game_id, room) WHERE status IN (1, 2, 5);

-- Every UPDATE of a round is one of the four transitions, and nothing it was opened with changes — its result told before
-- any bet, as an MD5, included. Assert-only: it decides nothing, it refuses (CLAUDE.md §8).
CREATE FUNCTION game.xocdia_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'xocdia round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.room, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at,
        NEW.settles_at, NEW.ends_at, NEW.coin1, NEW.coin2, NEW.coin3, NEW.coin4, NEW.result_key, NEW.md5)
       IS DISTINCT FROM
       (OLD.game_id, OLD.room, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at,
        OLD.settles_at, OLD.ends_at, OLD.coin1, OLD.coin2, OLD.coin3, OLD.coin4, OLD.result_key, OLD.md5) THEN
        RAISE EXCEPTION 'xocdia round % keeps the result and the schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'xocdia round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_xocdia_round_assert_transition
    BEFORE UPDATE ON game.xocdia_round
    FOR EACH ROW EXECUTE FUNCTION game.xocdia_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------
-- Positions, gate totals and bets
-- ---------------------------------------------------------------------------------------------------

-- One row per player and round: what the player staked over every gate, and — written once, by the settlement — what the
-- round gave back. The lock list of a settlement or a void, and the player's history, read it.
CREATE TABLE game.xocdia_round_player (
    round_id      bigint      NOT NULL REFERENCES game.xocdia_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    CONSTRAINT ck_xocdia_round_player_stake CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_xocdia_round_player_returned CHECK (returned BETWEEN 0 AND 9007199254740991)
);

CREATE INDEX ix_xocdia_round_player_player ON game.xocdia_round_player (player_id, round_id DESC);

-- Each gate's money in a round, kept by the bet batches: the per-gate totals the client is told (ets / teb).
CREATE TABLE game.xocdia_round_gate (
    round_id  bigint   NOT NULL REFERENCES game.xocdia_round (id),
    gate      smallint NOT NULL,
    stake     bigint   NOT NULL,
    PRIMARY KEY (round_id, gate),
    CONSTRAINT ck_xocdia_round_gate_gate CHECK (gate BETWEEN 0 AND 6),
    CONSTRAINT ck_xocdia_round_gate_stake CHECK (stake BETWEEN 1 AND 9007199254740991)
);

-- One row per bet increment. The client sends increments, not totals, and sends no request number (DualSocket is
-- fire-and-forget): the host assigns request_id when a frame arrives, and that is the idempotency key the ledger retries on.
CREATE TABLE game.xocdia_bet (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the request arrives: tells, after a batch whose outcome was unknown, whether it went in.
    request_id  uuid        NOT NULL,
    round_id    bigint      NOT NULL,
    player_id   bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id    bigint      NOT NULL,
    gate        smallint    NOT NULL,
    amount      bigint      NOT NULL,
    placed_at   timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_xocdia_bet_request_gate UNIQUE (request_id, gate),
    CONSTRAINT fk_xocdia_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.xocdia_round_player (round_id, player_id),
    CONSTRAINT ck_xocdia_bet_gate CHECK (gate BETWEEN 0 AND 6),
    CONSTRAINT ck_xocdia_bet_amount CHECK (amount BETWEEN 1 AND 9007199254740991)
);

-- A round's bets in placement order: the settlement.
CREATE INDEX ix_xocdia_bet_round ON game.xocdia_bet (round_id, id);

-- Every statement that inserts bets, gate totals or positions, or changes a gate total: all their rounds are open. The
-- round is read FOR SHARE — the lock a bet batch takes on it — so a statement that slips in beside a close waits for it,
-- and is then refused.
CREATE FUNCTION game.xocdia_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.xocdia_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'xocdia round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_xocdia_bet_assert_insert_open
    AFTER INSERT ON game.xocdia_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xocdia_assert_written_while_round_open();

CREATE TRIGGER trg_xocdia_round_gate_assert_insert_open
    AFTER INSERT ON game.xocdia_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xocdia_assert_written_while_round_open();

CREATE TRIGGER trg_xocdia_round_gate_assert_update_open
    AFTER UPDATE ON game.xocdia_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xocdia_assert_written_while_round_open();

CREATE TRIGGER trg_xocdia_round_player_assert_insert_open
    AFTER INSERT ON game.xocdia_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xocdia_assert_written_while_round_open();

-- Every updated position: its key never changes; while it has no result only its stake grows, and only while its round is
-- open; the result is written once, with the stake as it was, and only once the round is settled. BEFORE and without
-- effect of its own (CLAUDE.md §3.3): it reads the round and compares the rows.
CREATE FUNCTION game.xocdia_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a xocdia position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the xocdia position of player % in round % has its result already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.xocdia_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND round_status <> 1 THEN
        RAISE EXCEPTION 'xocdia round % is no longer open (status %): its positions take no stake', NEW.round_id, round_status
            USING ERRCODE = 'GAM03';
    END IF;

    -- A bet batch adds its stakes to a position, never takes any back: what the escrow holds of the player only grows.
    IF NEW.returned IS NULL AND NEW.stake <= OLD.stake THEN
        RAISE EXCEPTION 'the xocdia position of player % in round % only grows while it has no result (% to %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the result of a xocdia position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_xocdia_round_player_assert_update
    BEFORE UPDATE ON game.xocdia_round_player
    FOR EACH ROW EXECUTE FUNCTION game.xocdia_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a Xóc Đĩa round's escrow, owned by its game.xocdia_round id.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (22, 'xoc_dia_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: an operator opens it (game-switch 14 open). One lease drives all four rooms.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (14);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (14, false, now(), 'migration V023', 'Xóc Đĩa Tứ Linh is brought in closed: it opens with game-switch 14 open');

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.xocdia_round, game.xocdia_round_player, game.xocdia_round_gate, game.xocdia_bet TO platform_app;

-- A round is inserted open, with everything it is played under; only a transition moves it.
GRANT INSERT (game_id, room, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
              coin1, coin2, coin3, coin4, result_key, md5) ON game.xocdia_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at) ON game.xocdia_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.xocdia_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.xocdia_round_player TO platform_app;

GRANT INSERT (round_id, gate, stake) ON game.xocdia_round_gate TO platform_app;
GRANT UPDATE (stake) ON game.xocdia_round_gate TO platform_app;

GRANT INSERT (request_id, round_id, player_id, login_id, gate, amount) ON game.xocdia_bet TO platform_app;
