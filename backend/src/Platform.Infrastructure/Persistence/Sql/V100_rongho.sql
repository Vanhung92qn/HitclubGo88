-- Rong Ho (Dragon Tiger, gid 507): its rounds, bets, per-gate totals and per-player results, the escrow kind of its rounds,
-- its lease row and its switch - inserted CLOSED (docs/THIET-KE-RONG-HO.md section 4, owner approved 2026-10-28).
--
-- A house game, same family as Bau Cua (docs/HOP-DONG-RONG-HO.md): each round deals one card to the Dragon and one to the
-- Tiger from 8 decks reshuffled for the round; seven gates (eid 1..7); every bet stands alone against the house
-- (house_capital), no balancing, no rake. Business decisions - what each gate pays (Dragon/Tiger 2x, tie 10x, colour gates
-- 4x, a tie refunds every other gate) - live in C# (Games.RongHo, Platform.Infrastructure.Games.RongHo). This file declares
-- what must hold whatever the code does:
--   * a round is inserted WITH its cards - drawn at the open by the OS cryptographic generator - and its slot gems; the
--     number, minimum and schedule never change; the cards and gems change ONLY in the close (status 1 -> 2), where a
--     forced result (auto-lose, the admin's set result) or a jackpot pop is laid before anyone is shown anything, and
--     never once closed; a round moves only 1 -> 2 -> 3 or 1 -> 5 -> 4                          (assert-only trigger)
--   * at most one live round (1, 2 or 5) per game; game numbers are unique per game          (partial unique index, UNIQUE)
--   * bets, gate totals and positions are written only while their round is open; a player's result is written once,
--     only when the round is settled                                                                         (triggers)
--   * a bet names a gate 1..7 once per request; a request (round, player, idx) is the key a resent request meets  (UNIQUE)
-- Its own tables and escrow kind, as Sicbo's, Bau Cua's and Xoc Dia's: the reconciliations match escrow accounts with
-- their own round ids. Money never moves here: bets, settlement and voids are ledger transactions that write these rows in
-- the same database transaction (PostgresLedger.PostWithinLockedAsync).

-- ---------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.rongho_round (
    id                bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid (507).
    game_id           smallint    NOT NULL,
    -- The game number players see ("#" + gn; sid on the wire).
    gn                bigint      NOT NULL,
    -- 1 open - 2 closed (bets frozen) - 3 settled - 5 frozen to void - 4 voided.
    status            smallint    NOT NULL DEFAULT 1,
    -- What the round is played under, copied from the configuration when it opens.
    min_stake         bigint      NOT NULL,
    -- The schedule, from the open (Games.RongHo round times): phase 0, betting, the lock, the result, settlement and the end.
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
    -- The cards, each a card kind 0..51 (4 x (rank - 1) + suit, Games.RongHo.Card.Kind): the shoe holds 8 of each, so both
    -- may be the same kind.
    dragon_card       smallint    NOT NULL,
    tiger_card        smallint    NOT NULL,
    -- The slot machine's five gems (1..5), shown with the cards.
    gem1              smallint    NOT NULL,
    gem2              smallint    NOT NULL,
    gem3              smallint    NOT NULL,
    gem4              smallint    NOT NULL,
    gem5              smallint    NOT NULL,
    CONSTRAINT uq_rongho_round_gn UNIQUE (game_id, gn),
    CONSTRAINT ck_rongho_round_gn CHECK (gn >= 1),
    CONSTRAINT ck_rongho_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_rongho_round_min_stake CHECK (min_stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_rongho_round_schedule CHECK (
        opens_at < betting_at AND betting_at < closes_at AND closes_at < reveals_at
        AND reveals_at < settles_at AND settles_at < ends_at),
    CONSTRAINT ck_rongho_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_rongho_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_rongho_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    CONSTRAINT ck_rongho_round_cards CHECK (dragon_card BETWEEN 0 AND 51 AND tiger_card BETWEEN 0 AND 51),
    CONSTRAINT ck_rongho_round_gems CHECK (
        gem1 BETWEEN 1 AND 5 AND gem2 BETWEEN 1 AND 5 AND gem3 BETWEEN 1 AND 5 AND gem4 BETWEEN 1 AND 5 AND gem5 BETWEEN 1 AND 5)
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_rongho_round_live ON game.rongho_round (game_id) WHERE status IN (1, 2, 5);

-- Every UPDATE of a round is one of the four transitions; the number, minimum and schedule never change; the cards and gems
-- change only in the close (1 -> 2). Assert-only: it decides nothing, it refuses (CLAUDE.md section 8).
CREATE FUNCTION game.rongho_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'rongho round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at, NEW.settles_at,
        NEW.ends_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at, OLD.settles_at,
        OLD.ends_at) THEN
        RAISE EXCEPTION 'rongho round % keeps the number and schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The cards and gems may change ONLY at the close (1 -> 2): where a forced result or a pop is laid, before the client is
    -- shown anything. Immutable once the round is closed - a settled or voided result is never rewritten.
    IF (NEW.dragon_card, NEW.tiger_card, NEW.gem1, NEW.gem2, NEW.gem3, NEW.gem4, NEW.gem5)
       IS DISTINCT FROM (OLD.dragon_card, OLD.tiger_card, OLD.gem1, OLD.gem2, OLD.gem3, OLD.gem4, OLD.gem5)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'rongho round % keeps its cards once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'rongho round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_rongho_round_assert_transition
    BEFORE UPDATE ON game.rongho_round
    FOR EACH ROW EXECUTE FUNCTION game.rongho_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------
-- Positions, gate totals and bets
-- ---------------------------------------------------------------------------------------------------

-- One row per player and round: what the player staked over every gate, and - written once, by the settlement - what the
-- round gave back. The lock list of a settlement or a void, the player's history and the daily ranking read it.
CREATE TABLE game.rongho_round_player (
    round_id      bigint      NOT NULL REFERENCES game.rongho_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    CONSTRAINT ck_rongho_round_player_stake CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_rongho_round_player_returned CHECK (returned BETWEEN 0 AND 9007199254740991)
);

CREATE INDEX ix_rongho_round_player_player ON game.rongho_round_player (player_id, round_id DESC);

-- Each gate's money in a round, kept by the bet batches: the table totals the client is told.
CREATE TABLE game.rongho_round_gate (
    round_id  bigint   NOT NULL REFERENCES game.rongho_round (id),
    gate      smallint NOT NULL,
    stake     bigint   NOT NULL,
    PRIMARY KEY (round_id, gate),
    CONSTRAINT ck_rongho_round_gate_gate CHECK (gate BETWEEN 1 AND 7),
    CONSTRAINT ck_rongho_round_gate_stake CHECK (stake BETWEEN 1 AND 9007199254740991)
);

-- One row per gate of a request. (round, player, idx) is the request the host numbered: resent, it finds its rows.
CREATE TABLE game.rongho_bet (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the request arrives: tells, after a batch whose outcome was unknown, whether it went in.
    request_id  uuid        NOT NULL,
    round_id    bigint      NOT NULL,
    player_id   bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id    bigint      NOT NULL,
    -- The request's number (idx).
    idx         bigint      NOT NULL,
    gate        smallint    NOT NULL,
    amount      bigint      NOT NULL,
    placed_at   timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_rongho_bet_request_gate UNIQUE (round_id, player_id, idx, gate),
    CONSTRAINT uq_rongho_bet_id_gate UNIQUE (request_id, gate),
    CONSTRAINT fk_rongho_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.rongho_round_player (round_id, player_id),
    CONSTRAINT ck_rongho_bet_idx CHECK (idx >= 0),
    CONSTRAINT ck_rongho_bet_gate CHECK (gate BETWEEN 1 AND 7),
    CONSTRAINT ck_rongho_bet_amount CHECK (amount BETWEEN 1 AND 9007199254740991)
);

-- A round's bets in placement order: the settlement.
CREATE INDEX ix_rongho_bet_round ON game.rongho_bet (round_id, id);

-- Every statement that inserts bets, gate totals or positions, or changes a gate total: all their rounds are open. The
-- round is read FOR SHARE - the lock a bet batch takes on it - so a statement that slips in beside a close waits for it,
-- and is then refused (as V009 does for Tai Xiu).
CREATE FUNCTION game.rongho_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.rongho_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'rongho round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_rongho_bet_assert_insert_open
    AFTER INSERT ON game.rongho_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.rongho_assert_written_while_round_open();

CREATE TRIGGER trg_rongho_round_gate_assert_insert_open
    AFTER INSERT ON game.rongho_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.rongho_assert_written_while_round_open();

CREATE TRIGGER trg_rongho_round_gate_assert_update_open
    AFTER UPDATE ON game.rongho_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.rongho_assert_written_while_round_open();

CREATE TRIGGER trg_rongho_round_player_assert_insert_open
    AFTER INSERT ON game.rongho_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.rongho_assert_written_while_round_open();

-- Every updated position: its key never changes; while it has no result only its stake grows, and only while its round is
-- open; the result is written once, with the stake as it was, and only once the round is settled - the settlement moves
-- the round first, then writes what it paid. BEFORE and without effect of its own (CLAUDE.md section 3.3): it reads the
-- round and compares the rows.
CREATE FUNCTION game.rongho_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a rongho position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the rongho position of player % in round % has its result already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.rongho_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND round_status <> 1 THEN
        RAISE EXCEPTION 'rongho round % is no longer open (status %): its positions take no stake', NEW.round_id, round_status
            USING ERRCODE = 'GAM03';
    END IF;

    -- A bet batch adds its stakes to a position, never takes any back: what the escrow holds of the player only grows.
    IF NEW.returned IS NULL AND NEW.stake <= OLD.stake THEN
        RAISE EXCEPTION 'the rongho position of player % in round % only grows while it has no result (% to %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the result of a rongho position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_rongho_round_player_assert_update
    BEFORE UPDATE ON game.rongho_round_player
    FOR EACH ROW EXECUTE FUNCTION game.rongho_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a Rong Ho round's escrow, owned by its game.rongho_round id.
-- ---------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.RongHoRoundEscrow (LedgerSmokeTests compares the two). Kind 25, not 24: the
-- Baccarat lane (not merged) proposed 24 - whichever merges second renumbers.
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (25, 'rong_ho_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: an operator opens it (game-switch 507 open).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (507);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (507, false, now(), 'migration V100', 'Rong Ho is brought in closed: it opens with game-switch 507 open');

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.rongho_round, game.rongho_round_player, game.rongho_round_gate, game.rongho_bet TO platform_app;

-- A round is inserted open, with everything it is played under; only a transition moves it - and the close may lay a
-- forced result or a pop (the trigger keeps that to 1 -> 2).
GRANT INSERT (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
              dragon_card, tiger_card, gem1, gem2, gem3, gem4, gem5) ON game.rongho_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at,
              dragon_card, tiger_card, gem1, gem2, gem3, gem4, gem5) ON game.rongho_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.rongho_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.rongho_round_player TO platform_app;

GRANT INSERT (round_id, gate, stake) ON game.rongho_round_gate TO platform_app;
GRANT UPDATE (stake) ON game.rongho_round_gate TO platform_app;

GRANT INSERT (request_id, round_id, player_id, login_id, idx, gate, amount) ON game.rongho_bet TO platform_app;
