-- Tam Hoa 602: a new family (docs/cong/go88/HOP-DONG-TAM-HOA.md; the lead approved the contract and the plan TH1-TH8, 2026-12-17). The
-- Hitclub and Go88 mini game the client calls vgmn_89 (bundle dynastywheel, plugin dynastyWheelPlugin on the mini socket): one wheel of
-- three gates (1 red, 2 green, 3 blue) turns once a round; a bet on the gate it stops on returns stake x 2.94, the others nothing
-- (Games.TamHoa.Paytable). The canonical id is the lead's (docs/cong/README.md §5). One version so far: its tables are the family's, named
-- for it, and the game id is a column (CLAUDE.md §2: the family's layer writes no gid of its own).
--
-- A house game: every bet stands alone against the house (house_capital), no rake. Business decisions — what the wheel pays, which bets are
-- taken, which lever lays a round — live in C# (Games.TamHoa, Platform.Infrastructure.Games.TamHoa). This file declares what must hold
-- whatever the code does:
--   * a round is committed at its open: the result drawn then, a key of 32 characters, and the published hash — SHA-256 of
--     '#<counter>{<drawn>}<key>' (contract §7; the client calls it SHA256, the wire's field keeps the name md5). The three never change, and
--     the hash always matches them                                                                         (CHECK, assert-only trigger)
--   * the close writes the shown result, the jackpot's reels and WHERE THE RESULT CAME FROM, once: 1 the draw, 2 the admin's set result,
--     3 auto-lose, 4 the jackpot's pop. A round of the draw shows the draw — a steered round carries its lever's mark, never inferred (the
--     lead's condition, 2026-12-17): the reconciliation checks the commitment of every round of the draw, and skips the marked ones only
--   * the reels agree (the four on one coin) exactly on a popped round, on the popped gate; a round is marked popped exactly when, in the
--     close's own transaction, its ask of game.jackpot_pop decided popped (V031)
--   * a round's game, number, schedule and commitment never change; it moves only 1 -> 2 -> 3 or 1 -> 5 -> 4
--   * at most one live round (1, 2 or 5) per game; a game numbers its rounds once each, the client's sid    (partial unique index, UNIQUE)
--   * bets and positions are written only while their round is open; a player's return is written once, only when the round is settled,
--     at most 2.94 times the stake and a whole number of 2,940 (a winning stake is whole thousands); a position only grows until then
--                                                                                                                              (triggers)
--   * a bet is one gate (1..3), 1,000 to 100,000,000 coins in whole thousands (BetAdmission), taken once under the request it came with:
--     the request id is the ledger key's, what a request whose outcome was unknown is sent again under; a request names each gate once
--                                                                                                                                (UNIQUE)
-- Money never moves here: bets, settlement and voids are ledger transactions that write these rows in the same database transaction
-- (PostgresLedger.PostWithinLockedAsync). The jackpot is the virtual pool of docs/THIET-KE-HU.md (model A, version 2): no money of it here.
--
-- On EVERY database (the migrations are one for all portals): while the game is closed nothing writes a row of it; its switch comes in
-- CLOSED, and its jackpot is off until Jackpot__Games__602__Enabled is set.
--
-- Live-safe: new functions, tables, a kind, a lease, a switch and a pool row, grants. One foreign key into a table that already exists —
-- the positions' into identity.player — takes its SHARE ROW EXCLUSIVE lock until this migration commits: a sign-up or a player's update
-- waits for the rest of this migration, which is short (every table is new and empty, nothing is scanned). Asked under the migrator's
-- lock timeout (LiveMigration): held by another, the migration gives way (55P03) and is tried again whole.

-- ---------------------------------------------------------------------------------------------------------------------
-- The jackpot's reels (Games.TamHoa.JackpotReels)
-- ---------------------------------------------------------------------------------------------------------------------

-- Four reels, each on a symbol 1..4 (1 red, 2 green, 3 blue coin, 4 grey coin).
CREATE FUNCTION game.tamhoa_reels_are(reels smallint[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT array_ndims(reels) = 1 AND cardinality(reels) = 4 AND array_lower(reels, 1) = 1
           AND (SELECT bool_and(r IS NOT NULL AND r BETWEEN 1 AND 4) FROM unnest(reels) AS r)
$$;

-- The four reels on one symbol (JackpotReels.AllAgree). Asked of reels that are reels.
CREATE FUNCTION game.tamhoa_reels_agree(reels smallint[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT reels[1] = reels[2] AND reels[2] = reels[3] AND reels[3] = reels[4]
$$;

-- ---------------------------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.tamhoa_round (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The canonical id (602): the lease, the switch, the pool and the levers are the game's.
    game_id       smallint    NOT NULL,
    -- The game's number of the round, from 1, one more each round: the client's sid (a number — the snapshot clears the last round's
    -- bets when the new sid is more than the old + 1, T053/DWController.ts:271-276; "Đặt lại" sends it back, :599).
    counter       bigint      NOT NULL,
    -- 1 open - 2 closed (bets frozen, the result and the reels written) - 3 settled - 5 frozen to void - 4 voided.
    status        smallint    NOT NULL DEFAULT 1,
    -- The schedule (contract §4): bets from opens_at until closes_at; the settlement and 11006 at settles_at (tFB); the next round at
    -- ends_at (tFP later). A pop's show fits in tFP: no round's end ever moves.
    opens_at      timestamptz NOT NULL,
    closes_at     timestamptz NOT NULL,
    settles_at    timestamptz NOT NULL,
    ends_at       timestamptz NOT NULL,
    -- When the bets were frozen: by closing (2) or to void (5).
    closed_at     timestamptz,
    settled_at    timestamptz,
    voided_at     timestamptz,
    -- 🔴 The commitment, written by the open and never again: the result drawn then (1..3), the key, and the hash published by 11005.
    -- Read by the host alone until the round is settled: no frame, no read of a live round and no admin board carries the draw or the key
    -- (contract §7; the lead's Q2 of 2100, the admin sees the result when the round closes).
    drawn         smallint    NOT NULL,
    result_key    text        NOT NULL,
    md5           text        NOT NULL,
    -- The result shown (11006 rs.rs), written by the close: the draw, or what a lever laid.
    result        smallint,
    -- Where the shown result came from (Games.TamHoa.ResultSource): 1 the draw, 2 the admin's set result, 3 auto-lose, 4 the jackpot's pop.
    result_source smallint,
    -- The jackpot's reels (11006 jpR), written by the close: drawn there, or the popped gate's four coins.
    reels         smallint[],
    CONSTRAINT uq_tamhoa_round_counter UNIQUE (game_id, counter),
    CONSTRAINT ck_tamhoa_round_counter CHECK (counter >= 1),
    CONSTRAINT ck_tamhoa_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_tamhoa_round_schedule CHECK (opens_at < closes_at AND closes_at < settles_at AND settles_at < ends_at),
    CONSTRAINT ck_tamhoa_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_tamhoa_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_tamhoa_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    CONSTRAINT ck_tamhoa_round_drawn CHECK (drawn BETWEEN 1 AND 3),
    CONSTRAINT ck_tamhoa_round_key CHECK (result_key ~ '^[0-9A-Za-z]{32}$'),
    -- 🔴 The hash names the drawn result: SHA-256 of the UTF-8 of '#<counter>{<drawn>}<key>', 64 hex in lower case
    -- (Games.TamHoa.Commitment.Of). ASCII only, so the conversion never depends on the database's encoding.
    CONSTRAINT ck_tamhoa_round_commitment CHECK (
        md5 = encode(sha256(convert_to('#' || counter::text || '{' || drawn::text || '}' || result_key, 'UTF8')), 'hex')),
    -- A closed or settled round has its result, its source and its reels; an open or refunded one never had them.
    CONSTRAINT ck_tamhoa_round_result CHECK ((result IS NOT NULL) = (status IN (2, 3)) AND (result IS NULL OR result BETWEEN 1 AND 3)),
    CONSTRAINT ck_tamhoa_round_source CHECK (
        (result_source IS NOT NULL) = (status IN (2, 3)) AND (result_source IS NULL OR result_source BETWEEN 1 AND 4)),
    -- 🔴 A round of the draw shows the draw: whatever else decided it is marked (the lead, 2026-12-17).
    CONSTRAINT ck_tamhoa_round_drawn_shown CHECK (result_source IS DISTINCT FROM 1 OR result = drawn),
    CONSTRAINT ck_tamhoa_round_reels CHECK ((reels IS NOT NULL) = (status IN (2, 3)) AND (reels IS NULL OR game.tamhoa_reels_are(reels))),
    -- The four reels agree exactly on a popped round, on its gate's coin: a fair round never shows a pattern it does not pay.
    CONSTRAINT ck_tamhoa_round_jackpot CHECK (
        reels IS NULL OR ((result_source = 4) = game.tamhoa_reels_agree(reels) AND (result_source <> 4 OR reels[1] = result)))
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_tamhoa_round_live ON game.tamhoa_round (game_id) WHERE status IN (1, 2, 5);

-- The game's settled rounds by when they were settled: the road (11000 htr), the day's ranking, the reconciliation's window.
CREATE INDEX ix_tamhoa_round_settled ON game.tamhoa_round (game_id, settled_at DESC) WHERE status = 3;

-- The game's refunded rounds by when they were refunded: the reconciliation's window (RecentRounds, LedgerReconciler.TamHoa.cs) reads
-- the rounds settled and refunded since it opened.
CREATE INDEX ix_tamhoa_round_voided ON game.tamhoa_round (game_id, voided_at DESC) WHERE status = 4;

-- Every UPDATE of a round is one of the four transitions; its game, number, schedule and commitment never change; the result, its source
-- and the reels are written by the close alone, and a round is marked popped exactly when its ask popped in this transaction.
-- Assert-only: it decides nothing, it refuses (CLAUDE.md section 8).
CREATE FUNCTION game.tamhoa_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    closes boolean := OLD.status = 1 AND NEW.status = 2;
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'tamhoa round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.counter, NEW.opens_at, NEW.closes_at, NEW.settles_at, NEW.ends_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.counter, OLD.opens_at, OLD.closes_at, OLD.settles_at, OLD.ends_at) THEN
        RAISE EXCEPTION 'tamhoa round % keeps the game, number and schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.drawn, NEW.result_key, NEW.md5) IS DISTINCT FROM (OLD.drawn, OLD.result_key, OLD.md5) THEN
        RAISE EXCEPTION 'tamhoa round % keeps the commitment it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.result, NEW.result_source, NEW.reels) IS DISTINCT FROM (OLD.result, OLD.result_source, OLD.reels) AND NOT closes THEN
        RAISE EXCEPTION 'tamhoa round % keeps its result, its source and its reels once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- 🔴 A round closes popped exactly when its ask popped, in the close's own transaction: the runtime role cannot mark a round popped —
    -- the reels' four coins, the pool's shares — that nobody asked to pop, nor close a popped ask's round on anything else.
    -- A close without a source is CHECK's to refuse (ck_tamhoa_round_source); here it is no pop.
    IF closes AND coalesce(NEW.result_source = 4, false) IS DISTINCT FROM (EXISTS (SELECT 1 FROM game.jackpot_pop AS p
                                                                               WHERE p.game_id = NEW.game_id AND p.round_id = NEW.id AND p.status = 2)) THEN
        RAISE EXCEPTION 'tamhoa round % closes popped only with its popped ask, and with it always', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'tamhoa round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_tamhoa_round_assert_transition
    BEFORE UPDATE ON game.tamhoa_round
    FOR EACH ROW EXECUTE FUNCTION game.tamhoa_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------------------------
-- Positions and bets
-- ---------------------------------------------------------------------------------------------------------------------

-- One row per player and round: what the player has staked on every gate together and, written once by the settlement, what the round
-- gave back (the stake included; the jackpot's share is not in it — it is paid apart, docs/THIET-KE-HU.md §6).
CREATE TABLE game.tamhoa_round_player (
    round_id      bigint      NOT NULL REFERENCES game.tamhoa_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    -- Three gates of at most 100,000,000 each, in whole thousands.
    CONSTRAINT ck_tamhoa_round_player_stake CHECK (stake BETWEEN 1000 AND 300000000 AND stake % 1000 = 0),
    -- One gate wins, 2.94 times its stake (Paytable.WinPercent): at most 2.94 times the whole stake, and a whole number of 2,940.
    CONSTRAINT ck_tamhoa_round_player_returned CHECK (returned BETWEEN 0 AND stake * 294 / 100 AND returned % 2940 = 0)
);

CREATE INDEX ix_tamhoa_round_player_player ON game.tamhoa_round_player (player_id, round_id DESC);

-- One row per gate of a request: 11002 names one gate, 11010 several, each once (contract §5); a request is taken or refused whole, in one
-- ledger transaction keyed by its id.
CREATE TABLE game.tamhoa_bet (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the request arrives: the ledger key, what a request whose outcome was unknown is sent again under.
    request_id    uuid        NOT NULL,
    round_id      bigint      NOT NULL,
    player_id     bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id      bigint      NOT NULL,
    -- The gate, 1..3: the client's eid.
    gate          smallint    NOT NULL,
    amount        bigint      NOT NULL,
    placed_at     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_tamhoa_bet_request UNIQUE (request_id, gate),
    CONSTRAINT fk_tamhoa_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.tamhoa_round_player (round_id, player_id),
    CONSTRAINT ck_tamhoa_bet_gate CHECK (gate BETWEEN 1 AND 3),
    CONSTRAINT ck_tamhoa_bet_amount CHECK (amount BETWEEN 1000 AND 100000000 AND amount % 1000 = 0)
);

-- A round's bets by player and gate: the settlement, what a player holds on each gate when a request comes.
CREATE INDEX ix_tamhoa_bet_round ON game.tamhoa_bet (round_id, player_id, gate);

-- A player's bets by day: the bet history (C7a).
CREATE INDEX ix_tamhoa_bet_player ON game.tamhoa_bet (player_id, placed_at DESC);

-- Every statement that inserts bets or positions: all their rounds are open. The round is read FOR SHARE — the lock a bet takes on it — so
-- a statement that slips in beside a close waits for it, and is then refused (as V750 for Bát Môn).
CREATE FUNCTION game.tamhoa_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.tamhoa_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'tamhoa round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_tamhoa_bet_assert_insert_open
    AFTER INSERT ON game.tamhoa_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.tamhoa_assert_written_while_round_open();

CREATE TRIGGER trg_tamhoa_round_player_assert_insert_open
    AFTER INSERT ON game.tamhoa_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.tamhoa_assert_written_while_round_open();

-- Every updated position: its key never changes; while it has no return its stake only GROWS, and only while its round is open; the
-- return is written once, with the stake as it was, and only once the round is settled. BEFORE and without effect of its own (CLAUDE.md
-- section 3.3): it reads the round and compares the rows.
CREATE FUNCTION game.tamhoa_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a tamhoa position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the tamhoa position of player % in round % has its return already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.tamhoa_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND (round_status <> 1 OR NEW.stake <= OLD.stake) THEN
        RAISE EXCEPTION 'the tamhoa position of player % in round % only grows, while its round is open (stake % to %, status %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake, round_status
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the return of a tamhoa position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_tamhoa_round_player_assert_update
    BEFORE UPDATE ON game.tamhoa_round_player
    FOR EACH ROW EXECUTE FUNCTION game.tamhoa_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's set result (chỉnh cầu): one pending result per game, laid by its next close (as Bát Môn's, V750). One gate, 1..3; the
-- jackpot's pattern is the pop's alone (contract §8.3).
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.tamhoa_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    -- The gate the wheel is to stop on.
    result           smallint    NOT NULL,
    -- 1 pending (waits for the game's next close) - 2 applied - 3 cancelled (by the admin; a close never cancels one).
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint      REFERENCES game.tamhoa_round (id),
    applied_at       timestamptz,
    CONSTRAINT ck_tamhoa_result_override_result CHECK (result BETWEEN 1 AND 3),
    CONSTRAINT ck_tamhoa_result_override_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_tamhoa_result_override_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_tamhoa_result_override_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_tamhoa_result_override_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_tamhoa_result_override_pending ON game.tamhoa_result_override (game_id) WHERE status = 1;

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a round's escrow, owned by its game.tamhoa_round id.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.TamHoaRoundEscrow (LedgerSmokeTests compares the two); 78 the lead's (2026-12-17).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (78, 'tam_hoa_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's lease row, its switch CLOSED (the lead opens it once the client package with V-TH-1 is out: game-switch 602 open), and its
-- jackpot pool: 5,000,000 to start and after every pop — the lobby's own jackPotDefault of vgmn_89 (Dialects/SimmsJson/Lobby/
-- go88.capturedLobby.json:2276-2277, hitclub.capturedLobby.json:2369-2370) —, 100 ten-thousandths of every round's stakes, no cap (the
-- lead, 2026-12-17, question 6; the owner changes them with a later migration). The pool only grows while Jackpot__Games__602__Enabled is
-- set, which comes in off (the lead turns it on with the game).
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (602);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (602, false, now(), 'migration V790', 'Tam Hoa (Hitclub, Go88) is brought in closed: it opens with game-switch 602 open');

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES (602, 5000000, 5000000, 100, NULL, now());

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.tamhoa_round, game.tamhoa_round_player, game.tamhoa_bet TO platform_app;

-- A round is inserted open, with its game, number, schedule and commitment; only a transition moves it, and only the close writes its
-- result, its source and its reels.
GRANT INSERT (game_id, counter, opens_at, closes_at, settles_at, ends_at, drawn, result_key, md5) ON game.tamhoa_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at, result, result_source, reels) ON game.tamhoa_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.tamhoa_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.tamhoa_round_player TO platform_app;

-- A bet is inserted whole and never changed.
GRANT INSERT (request_id, round_id, player_id, login_id, gate, amount) ON game.tamhoa_bet TO platform_app;

-- The admin host writes (and reads) the pending result; a new row is always pending, the game host stamps it applied.
GRANT SELECT ON game.tamhoa_result_override TO backoffice_app;
GRANT INSERT (game_id, result, created_by, note) ON game.tamhoa_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.tamhoa_result_override TO backoffice_app;
GRANT SELECT ON game.tamhoa_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at) ON game.tamhoa_result_override TO platform_app;
