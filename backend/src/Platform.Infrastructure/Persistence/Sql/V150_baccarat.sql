-- Baccarat (the game family; first version "Kim Tai", gid 420): its rounds, bets, per-gate totals and per-player results,
-- the admin's pending results, the escrow kind of its rounds, its lease row and its switch - inserted CLOSED
-- (docs/THIET-KE-BACCARAT.md section 4.3, owner approved 2026-10-28).
--
-- A house game: every bet stands alone against the house (house_capital), no balancing, no rake (the Banker's commission is
-- in its rate). Business decisions - the tableau, what each gate pays (Player 2x, Banker 1.95x, Tie 9x, each pair 12x, a tie
-- hands Player and Banker their stakes back), which bets are taken - live in C# (Games.Baccarat,
-- Platform.Infrastructure.Games.Baccarat). This file declares what must hold whatever the code does:
--   * a round is inserted WITH its coup - dealt at the open off eight decks by the OS cryptographic generator - its key and
--     the MD5 the client shows before the bets; while the round has not been steered that MD5 IS the MD5 of its coup
--     written into its key (the client's formula, docs/HOP-DONG-BACCARAT.md section 6)                          (CHECK)
--   * the number, minimum and schedule up to the reveal never change; the coup - and with it the settle and end times, which
--     depend on how many cards it has - change ONLY in the close (status 1 -> 2), where the admin's set result or auto-lose
--     lays another coup before anyone is shown a card, marking the round steered; never once closed; a round moves only
--     1 -> 2 -> 3 or 1 -> 5 -> 4                                                                    (assert-only trigger)
--   * each hand is two or three cards 0..51 (that they are the cards the tableau deals is the reconciler's check: it runs
--     the game's rules)                                                                                         (CHECK)
--   * at most one live round (1, 2 or 5) per game; game numbers are unique per game          (partial unique index, UNIQUE)
--   * bets, gate totals and positions are written only while their round is open; a player's result is written once,
--     only when the round is settled                                                                         (triggers)
--   * a bet names a gate 1..5 once per request, for a whole number of the smallest chip (1,000); a request (round, player,
--     idx) is the key a resent request meets                                                                 (UNIQUE)
-- Its own tables and escrow kind, as Sicbo's, Bau Cua's, Xoc Dia's and Rong Ho's: the reconciliations match escrow accounts
-- with their own round ids. Money never moves here: bets, settlement and voids are ledger transactions that write these rows
-- in the same database transaction (PostgresLedger.PostWithinLockedAsync).

-- ---------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.baccarat_round (
    id                bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid (420 for Kim Tai): the family's rounds of every version, told apart by it.
    game_id           smallint    NOT NULL,
    -- The game number players see ("#" + gn).
    gn                bigint      NOT NULL,
    -- 1 open - 2 closed (bets frozen) - 3 settled - 5 frozen to void - 4 voided.
    status            smallint    NOT NULL DEFAULT 1,
    -- What the round is played under, copied from the configuration when it opens.
    min_stake         bigint      NOT NULL,
    -- The schedule (Games.Baccarat.RoundTimes): phase 0, betting, the lock, the result, settlement and phase 4, the end. The
    -- result phase lasts longer for a third card, so settles_at and ends_at follow the coup (and change with it at the close).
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
    -- The coup: each hand's cards in the order they were dealt (Games.Baccarat.Card.Code, suit x 13 + rank - 1). Eight
    -- decks hold eight of each card, so a card may repeat.
    player_cards      smallint[]  NOT NULL,
    banker_cards      smallint[]  NOT NULL,
    -- The secret half of the commitment: on the wire only with the result.
    result_key        text        NOT NULL,
    -- The client's keyI: the result is written into the key after its character at this index.
    key_index         smallint    NOT NULL,
    md5               text        NOT NULL,
    -- The close laid another coup than the one dealt at the open (the admin's set result, auto-lose): the MD5 shown before
    -- the bets is the dealt coup's, and no longer opens with this one (accepted, docs/THIET-KE-ADMIN-CAN-THIEP.md 2.1).
    steered           boolean     NOT NULL DEFAULT false,
    CONSTRAINT uq_baccarat_round_gn UNIQUE (game_id, gn),
    CONSTRAINT ck_baccarat_round_gn CHECK (gn >= 1),
    CONSTRAINT ck_baccarat_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_baccarat_round_min_stake CHECK (min_stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_baccarat_round_schedule CHECK (
        opens_at < betting_at AND betting_at < closes_at AND closes_at < reveals_at
        AND reveals_at < settles_at AND settles_at < ends_at),
    CONSTRAINT ck_baccarat_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_baccarat_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_baccarat_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    -- Two or three cards a hand, each 0..51, no NULL among them (a NULL would pass the ALL comparisons).
    CONSTRAINT ck_baccarat_round_cards CHECK (
        array_ndims(player_cards) = 1 AND array_lower(player_cards, 1) = 1 AND cardinality(player_cards) BETWEEN 2 AND 3
        AND array_ndims(banker_cards) = 1 AND array_lower(banker_cards, 1) = 1 AND cardinality(banker_cards) BETWEEN 2 AND 3
        AND array_position(player_cards, NULL) IS NULL AND array_position(banker_cards, NULL) IS NULL
        AND 0 <= ALL (player_cards) AND 51 >= ALL (player_cards) AND 0 <= ALL (banker_cards) AND 51 >= ALL (banker_cards)),
    -- 37 characters of the 85 the live cc30 keys are made of (Games.Baccarat.Commitment.KeyAlphabet, Sicbo's V014).
    CONSTRAINT ck_baccarat_round_key CHECK (result_key ~ '^[]![#$%&()*+,0-9;<=>@A-Z^_a-z{}~-]{37}$'),
    CONSTRAINT ck_baccarat_round_key_index CHECK (key_index BETWEEN 0 AND 36),
    CONSTRAINT ck_baccarat_round_md5 CHECK (md5 ~ '^[0-9a-f]{32}$'),
    -- The client's check (MD53971.ts:111-126): keyR - the card numbers of each hand, Player's then Banker's
    -- (Games.Baccarat.Commitment.KeyROf) - written into the key after its character at key_index, hashed. Only a steered
    -- round is exempt, and only a closed one can be steered.
    CONSTRAINT ck_baccarat_round_commitment CHECK (
        steered
        OR md5 = md5(substr(result_key, 1, key_index + 1)
                     || array_to_string(player_cards, ',') || '-' || array_to_string(banker_cards, ',')
                     || substr(result_key, key_index + 2))),
    CONSTRAINT ck_baccarat_round_steered CHECK (NOT steered OR status IN (2, 3))
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_baccarat_round_live ON game.baccarat_round (game_id) WHERE status IN (1, 2, 5);

-- Every UPDATE of a round is one of the four transitions; the number, minimum, schedule up to the reveal, key and MD5 never
-- change; the coup and the times that follow it change only in the close (1 -> 2), and only by steering the round.
-- Assert-only: it decides nothing, it refuses (CLAUDE.md section 8).
CREATE FUNCTION game.baccarat_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'baccarat round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at, NEW.result_key,
        NEW.key_index, NEW.md5)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at, OLD.result_key,
        OLD.key_index, OLD.md5) THEN
        RAISE EXCEPTION 'baccarat round % keeps the number, schedule and commitment it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The coup, the times that follow it and the steered mark may change ONLY at the close (1 -> 2): where the admin's
    -- levers lay another coup, before the client is shown any card. Immutable once closed - a settled or voided coup is
    -- never rewritten - and a round is never un-steered.
    IF (NEW.player_cards, NEW.banker_cards, NEW.settles_at, NEW.ends_at, NEW.steered)
       IS DISTINCT FROM (OLD.player_cards, OLD.banker_cards, OLD.settles_at, OLD.ends_at, OLD.steered)
       AND NOT (OLD.status = 1 AND NEW.status = 2 AND NEW.steered) THEN
        RAISE EXCEPTION 'baccarat round % keeps its coup unless the close steers it', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'baccarat round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_baccarat_round_assert_transition
    BEFORE UPDATE ON game.baccarat_round
    FOR EACH ROW EXECUTE FUNCTION game.baccarat_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------
-- Positions, gate totals and bets
-- ---------------------------------------------------------------------------------------------------

-- One row per player and round: what the player staked over every gate, and - written once, by the settlement - what the
-- round gave back (a tie's refunds included). The lock list of a settlement or a void, the player's history and the daily
-- ranking read it.
CREATE TABLE game.baccarat_round_player (
    round_id      bigint      NOT NULL REFERENCES game.baccarat_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    CONSTRAINT ck_baccarat_round_player_stake CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_baccarat_round_player_returned CHECK (returned BETWEEN 0 AND 9007199254740991)
);

CREATE INDEX ix_baccarat_round_player_player ON game.baccarat_round_player (player_id, round_id DESC);

-- Each gate's money in a round, kept by the bet batches: the table totals the client is told (tbd).
CREATE TABLE game.baccarat_round_gate (
    round_id  bigint   NOT NULL REFERENCES game.baccarat_round (id),
    gate      smallint NOT NULL,
    stake     bigint   NOT NULL,
    PRIMARY KEY (round_id, gate),
    CONSTRAINT ck_baccarat_round_gate_gate CHECK (gate BETWEEN 1 AND 5),
    CONSTRAINT ck_baccarat_round_gate_stake CHECK (stake BETWEEN 1 AND 9007199254740991)
);

-- One row per gate of a request. (round, player, idx) is the request the client numbered: resent, it finds its rows.
CREATE TABLE game.baccarat_bet (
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
    -- What this request took on this gate - never its total: a whole number of the smallest chip, so that 1.95 x a stake
    -- and a stake / 100 on the wire are whole (Games.Baccarat.RoundRules.StakeUnit).
    amount      bigint      NOT NULL,
    placed_at   timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_baccarat_bet_request_gate UNIQUE (round_id, player_id, idx, gate),
    CONSTRAINT uq_baccarat_bet_id_gate UNIQUE (request_id, gate),
    CONSTRAINT fk_baccarat_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.baccarat_round_player (round_id, player_id),
    CONSTRAINT ck_baccarat_bet_idx CHECK (idx >= 0),
    CONSTRAINT ck_baccarat_bet_gate CHECK (gate BETWEEN 1 AND 5),
    CONSTRAINT ck_baccarat_bet_amount CHECK (amount BETWEEN 1000 AND 9007199254740991 AND amount % 1000 = 0)
);

-- A round's bets in placement order: the settlement.
CREATE INDEX ix_baccarat_bet_round ON game.baccarat_bet (round_id, id);

-- Every statement that inserts bets, gate totals or positions, or changes a gate total: all their rounds are open. The
-- round is read FOR SHARE - the lock a bet batch takes on it - so a statement that slips in beside a close waits for it,
-- and is then refused (as V009 does for Tai Xiu).
CREATE FUNCTION game.baccarat_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.baccarat_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'baccarat round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_baccarat_bet_assert_insert_open
    AFTER INSERT ON game.baccarat_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.baccarat_assert_written_while_round_open();

CREATE TRIGGER trg_baccarat_round_gate_assert_insert_open
    AFTER INSERT ON game.baccarat_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.baccarat_assert_written_while_round_open();

CREATE TRIGGER trg_baccarat_round_gate_assert_update_open
    AFTER UPDATE ON game.baccarat_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.baccarat_assert_written_while_round_open();

CREATE TRIGGER trg_baccarat_round_player_assert_insert_open
    AFTER INSERT ON game.baccarat_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.baccarat_assert_written_while_round_open();

-- Every updated position: its key never changes; while it has no result only its stake grows, and only while its round is
-- open; the result is written once, with the stake as it was, and only once the round is settled - the settlement moves
-- the round first, then writes what it paid. BEFORE and without effect of its own (CLAUDE.md section 3.3): it reads the
-- round and compares the rows.
CREATE FUNCTION game.baccarat_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a baccarat position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the baccarat position of player % in round % has its result already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.baccarat_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND round_status <> 1 THEN
        RAISE EXCEPTION 'baccarat round % is no longer open (status %): its positions take no stake', NEW.round_id, round_status
            USING ERRCODE = 'GAM03';
    END IF;

    -- A bet batch adds its stakes to a position, never takes any back: what the escrow holds of the player only grows.
    IF NEW.returned IS NULL AND NEW.stake <= OLD.stake THEN
        RAISE EXCEPTION 'the baccarat position of player % in round % only grows while it has no result (% to %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the result of a baccarat position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_baccarat_round_player_assert_update
    BEFORE UPDATE ON game.baccarat_round_player
    FOR EACH ROW EXECUTE FUNCTION game.baccarat_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------
-- The admin's set result (chinh cau): one pending result per game, laid by the next close (docs/THIET-KE-BACCARAT.md
-- 4.11) - a class of coup (who wins, whether each hand opens on a pair), never cards: the close searches a coup of that
-- class off fresh shoes, so it is always one the tableau deals. As game.baucua_result_override (V047).
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.baccarat_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    -- 1 Player - 2 Banker - 3 Tie (Games.Baccarat.Winner).
    winner           smallint    NOT NULL,
    player_pair      boolean     NOT NULL,
    banker_pair      boolean     NOT NULL,
    -- 1 pending (waits for the next close) - 2 applied - 3 cancelled.
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint,
    applied_at       timestamptz,
    CONSTRAINT ck_bacro_winner CHECK (winner BETWEEN 1 AND 3),
    CONSTRAINT ck_bacro_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_bacro_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_bacro_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_baccarat_result_override_pending ON game.baccarat_result_override (game_id) WHERE status = 1;
CREATE INDEX ix_baccarat_result_override_game ON game.baccarat_result_override (game_id, status);

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a Baccarat round's escrow, owned by its game.baccarat_round id.
-- ---------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.BaccaratRoundEscrow (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (24, 'baccarat_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: an operator opens it (game-switch 420 open).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (420);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (420, false, now(), 'migration V150', 'Baccarat Kim Tai is brought in closed: it opens with game-switch 420 open');

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.baccarat_round, game.baccarat_round_player, game.baccarat_round_gate, game.baccarat_bet TO platform_app;

-- A round is inserted open, with everything it is played under; only a transition moves it - and the close may steer it
-- (the trigger keeps that to 1 -> 2).
GRANT INSERT (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
              player_cards, banker_cards, result_key, key_index, md5) ON game.baccarat_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at,
              player_cards, banker_cards, settles_at, ends_at, steered) ON game.baccarat_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.baccarat_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.baccarat_round_player TO platform_app;

GRANT INSERT (round_id, gate, stake) ON game.baccarat_round_gate TO platform_app;
GRANT UPDATE (stake) ON game.baccarat_round_gate TO platform_app;

GRANT INSERT (request_id, round_id, player_id, login_id, idx, gate, amount) ON game.baccarat_bet TO platform_app;

-- The admin host writes (and reads) the pending result; a new row is always pending, the game host stamps it applied.
GRANT SELECT ON game.baccarat_result_override TO backoffice_app;
GRANT INSERT (game_id, winner, player_pair, banker_pair, created_by, note) ON game.baccarat_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.baccarat_result_override TO backoffice_app;
GRANT SELECT ON game.baccarat_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at) ON game.baccarat_result_override TO platform_app;
