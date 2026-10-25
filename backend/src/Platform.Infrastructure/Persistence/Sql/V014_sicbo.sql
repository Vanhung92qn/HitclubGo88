-- Sicbo "Tài Phú" (gid 407): its rounds, bets, per-gate totals and per-player results, the escrow kind of its rounds, its
-- lease row and its switch — inserted CLOSED (docs/THIET-KE-SICBO.md §4.3, approved 2026-10-11).
--
-- A house game: every bet stands alone against the house (house_capital), no balancing, no rake. Business decisions —
-- what each gate pays, which bets are taken, the bonus — live in C# (Games.Sicbo, Platform.Infrastructure.Games.Sicbo).
-- This file declares what must hold whatever the code does:
--   * a round is inserted WITH its result — dice, bonus, key — and the MD5 the client shows before the bets is the MD5 of
--     that result: md5(keyR || '|' || key) (docs/HOP-DONG-SICBO.md §8)                                        (CHECK)
--   * nothing of a round's result or schedule ever changes; a round moves only 1 → 2 → 3 or 1 → 5 → 4  (assert-only trigger)
--   * at most one live round (1, 2 or 5) per game; game numbers are unique per game          (partial unique index, UNIQUE)
--   * bets, gate totals and positions are written only while their round is open; a player's result is written once,
--     only when the round is settled                                                                         (triggers)
--   * a bet names a gate 1..52 once per request; a request (round, player, idx) is the key a resent request meets
--                                                                                                            (UNIQUE)
-- Its own tables, not game.round's (§2.3 of the design): game.round refuses dice at the open, holds one side per player,
-- and the reconciliation of Tài Xỉu reads every row of it whatever its game. Its own escrow kind for the same reason: the
-- reconciler matches round_escrow accounts with game.round ids.
-- Money never moves here: bets, settlement and voids are ledger transactions that write these rows in the same database
-- transaction (PostgresLedger.PostWithinLockedAsync).

-- ---------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.sicbo_round (
    id                bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid (407).
    game_id           smallint    NOT NULL,
    -- The game number players see ("#" + gn).
    gn                bigint      NOT NULL,
    -- 1 open · 2 closed (bets frozen) · 3 settled · 5 frozen to void · 4 voided.
    status            smallint    NOT NULL DEFAULT 1,
    -- What the round is played under, copied from the configuration when it opens.
    min_stake         bigint      NOT NULL,
    -- The schedule, from the open (Games.Sicbo.RoundTimes): phase 0, betting, the lock, the result, settlement and
    -- phase 4, the end.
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
    -- The result, drawn at the open with the operating system's cryptographic generator.
    die1              smallint    NOT NULL,
    die2              smallint    NOT NULL,
    die3              smallint    NOT NULL,
    bonus_gate        smallint,
    bonus_multiplier  smallint,
    -- The secret half of the commitment: on the wire only with the result.
    result_key        text        NOT NULL,
    md5               text        NOT NULL,
    CONSTRAINT uq_sicbo_round_gn UNIQUE (game_id, gn),
    CONSTRAINT ck_sicbo_round_gn CHECK (gn >= 1),
    CONSTRAINT ck_sicbo_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_sicbo_round_min_stake CHECK (min_stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_sicbo_round_schedule CHECK (
        opens_at < betting_at AND betting_at < closes_at AND closes_at < reveals_at
        AND reveals_at < settles_at AND settles_at < ends_at),
    CONSTRAINT ck_sicbo_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_sicbo_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_sicbo_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    CONSTRAINT ck_sicbo_round_faces CHECK (die1 BETWEEN 1 AND 6 AND die2 BETWEEN 1 AND 6 AND die3 BETWEEN 1 AND 6),
    -- The approved bonus (Q1): a double (5–10), a two-dice combination (18–32) or a total (39–52), ×2, ×5, ×10 or ×88.
    -- That it is a gate these dice WIN is the reconciler's check: it runs the game's rules.
    CONSTRAINT ck_sicbo_round_bonus CHECK (
        (bonus_gate IS NULL) = (bonus_multiplier IS NULL)
        AND (bonus_gate IS NULL
             OR ((bonus_gate BETWEEN 5 AND 10 OR bonus_gate BETWEEN 18 AND 32 OR bonus_gate BETWEEN 39 AND 52)
                 AND bonus_multiplier IN (2, 5, 10, 88)))),
    -- 37 characters of the 85 the live game's keys are made of (Games.Sicbo.Commitment.KeyAlphabet): the separator "|"
    -- is not one of them.
    CONSTRAINT ck_sicbo_round_key CHECK (result_key ~ '^[]![#$%&()*+,0-9;<=>@A-Z^_a-z{}~-]{37}$'),
    CONSTRAINT ck_sicbo_round_commitment CHECK (
        md5 = md5(die1::text || '-' || die2::text || '-' || die3::text || '|' || result_key))
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_sicbo_round_live ON game.sicbo_round (game_id) WHERE status IN (1, 2, 5);

-- Every UPDATE of a round is one of the four transitions, and nothing it was opened with changes — its result told
-- before any bet, as an MD5, included. Assert-only: it decides nothing, it refuses (CLAUDE.md §8).
CREATE FUNCTION game.sicbo_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'sicbo round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at, NEW.settles_at,
        NEW.ends_at, NEW.die1, NEW.die2, NEW.die3, NEW.bonus_gate, NEW.bonus_multiplier, NEW.result_key, NEW.md5)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at, OLD.settles_at,
        OLD.ends_at, OLD.die1, OLD.die2, OLD.die3, OLD.bonus_gate, OLD.bonus_multiplier, OLD.result_key, OLD.md5) THEN
        RAISE EXCEPTION 'sicbo round % keeps the result and the schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'sicbo round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_sicbo_round_assert_transition
    BEFORE UPDATE ON game.sicbo_round
    FOR EACH ROW EXECUTE FUNCTION game.sicbo_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------
-- Positions, gate totals and bets
-- ---------------------------------------------------------------------------------------------------

-- One row per player and round: what the player staked over every gate, and — written once, by the settlement — what the
-- round gave back. The lock list of a settlement or a void, the player's history and the daily ranking read it.
CREATE TABLE game.sicbo_round_player (
    round_id      bigint      NOT NULL REFERENCES game.sicbo_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    CONSTRAINT ck_sicbo_round_player_stake CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_sicbo_round_player_returned CHECK (returned BETWEEN 0 AND 9007199254740991)
);

CREATE INDEX ix_sicbo_round_player_player ON game.sicbo_round_player (player_id, round_id DESC);

-- Each gate's money in a round, kept by the bet batches: the table totals the client is told (tbd).
CREATE TABLE game.sicbo_round_gate (
    round_id  bigint   NOT NULL REFERENCES game.sicbo_round (id),
    gate      smallint NOT NULL,
    stake     bigint   NOT NULL,
    PRIMARY KEY (round_id, gate),
    CONSTRAINT ck_sicbo_round_gate_gate CHECK (gate BETWEEN 1 AND 52),
    CONSTRAINT ck_sicbo_round_gate_stake CHECK (stake BETWEEN 1 AND 9007199254740991)
);

-- One row per gate of a request. (round, player, idx) is the request the client numbered: resent, it finds its rows.
CREATE TABLE game.sicbo_bet (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the request arrives: tells, after a batch whose outcome was unknown, whether it went in.
    request_id  uuid        NOT NULL,
    round_id    bigint      NOT NULL,
    player_id   bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id    bigint      NOT NULL,
    -- The client's request number (idx).
    idx         bigint      NOT NULL,
    gate        smallint    NOT NULL,
    amount      bigint      NOT NULL,
    placed_at   timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_sicbo_bet_request_gate UNIQUE (round_id, player_id, idx, gate),
    CONSTRAINT uq_sicbo_bet_id_gate UNIQUE (request_id, gate),
    CONSTRAINT fk_sicbo_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.sicbo_round_player (round_id, player_id),
    CONSTRAINT ck_sicbo_bet_idx CHECK (idx >= 0),
    CONSTRAINT ck_sicbo_bet_gate CHECK (gate BETWEEN 1 AND 52),
    CONSTRAINT ck_sicbo_bet_amount CHECK (amount BETWEEN 1 AND 9007199254740991)
);

-- A round's bets in placement order: the settlement.
CREATE INDEX ix_sicbo_bet_round ON game.sicbo_bet (round_id, id);

-- Every statement that inserts bets, gate totals or positions, or changes a gate total: all their rounds are open. The
-- round is read FOR SHARE — the lock a bet batch takes on it — so a statement that slips in beside a close waits for it,
-- and is then refused (as V009 does for Tài Xỉu).
CREATE FUNCTION game.sicbo_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.sicbo_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'sicbo round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_sicbo_bet_assert_insert_open
    AFTER INSERT ON game.sicbo_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.sicbo_assert_written_while_round_open();

CREATE TRIGGER trg_sicbo_round_gate_assert_insert_open
    AFTER INSERT ON game.sicbo_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.sicbo_assert_written_while_round_open();

CREATE TRIGGER trg_sicbo_round_gate_assert_update_open
    AFTER UPDATE ON game.sicbo_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.sicbo_assert_written_while_round_open();

CREATE TRIGGER trg_sicbo_round_player_assert_insert_open
    AFTER INSERT ON game.sicbo_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.sicbo_assert_written_while_round_open();

-- Every updated position: its key never changes; while it has no result only its stake grows, and only while its round is
-- open; the result is written once, with the stake as it was, and only once the round is settled — the settlement moves
-- the round first, then writes what it paid. BEFORE and without effect of its own (CLAUDE.md §3.3): it reads the round and
-- compares the rows.
CREATE FUNCTION game.sicbo_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a sicbo position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the sicbo position of player % in round % has its result already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.sicbo_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND round_status <> 1 THEN
        RAISE EXCEPTION 'sicbo round % is no longer open (status %): its positions take no stake', NEW.round_id, round_status
            USING ERRCODE = 'GAM03';
    END IF;

    -- A bet batch adds its stakes to a position, never takes any back: what the escrow holds of the player only grows.
    IF NEW.returned IS NULL AND NEW.stake <= OLD.stake THEN
        RAISE EXCEPTION 'the sicbo position of player % in round % only grows while it has no result (% to %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the result of a sicbo position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_sicbo_round_player_assert_update
    BEFORE UPDATE ON game.sicbo_round_player
    FOR EACH ROW EXECUTE FUNCTION game.sicbo_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a Sicbo round's escrow, owned by its game.sicbo_round id.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (21, 'sicbo_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: an operator opens it (game-switch 407 open).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (407);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (407, false, now(), 'migration V014', 'Sicbo is brought in closed: it opens with game-switch 407 open');

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.sicbo_round, game.sicbo_round_player, game.sicbo_round_gate, game.sicbo_bet TO platform_app;

-- A round is inserted open, with everything it is played under; only a transition moves it.
GRANT INSERT (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
              die1, die2, die3, bonus_gate, bonus_multiplier, result_key, md5) ON game.sicbo_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at) ON game.sicbo_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.sicbo_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.sicbo_round_player TO platform_app;

GRANT INSERT (round_id, gate, stake) ON game.sicbo_round_gate TO platform_app;
GRANT UPDATE (stake) ON game.sicbo_round_gate TO platform_app;

GRANT INSERT (request_id, round_id, player_id, login_id, idx, gate, amount) ON game.sicbo_bet TO platform_app;
