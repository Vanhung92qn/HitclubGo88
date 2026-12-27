-- Russian Roulette 611: a new family (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md; the lead approved the contract, 2026-12-27). The Hitclub and
-- Go88 mini game the client calls vgmn_98 (bundle russianroulette, plugin roulettePlugin on the mini socket): a revolver of six chambers
-- holds one live round, a coin toss picks which gunman fires first — green on the left (eid 10), red on the right (eid 11) —, the two fire
-- chambers 1..6 in turn, and whoever fires the live one loses. Eight gates take money: the two gunmen at 1:2 and the six chambers at 1:6,
-- the stake included, exactly as the bet table's atlas prints them, with no rake (Games.RussianRoulette.Paytable; the lead's, 2026-12-27).
-- The canonical id is the lead's (docs/cong/README.md §5). One version so far: its tables are the family's, named for it, and the game id is
-- a column (CLAUDE.md §2: the family's layer writes no gid of its own).
--
-- A house game: every bet stands alone against the house (house_capital). Business decisions — what a gate pays, which bets are taken, which
-- lever lays a round — live in C# (Games.RussianRoulette, Platform.Infrastructure.Games.RussianRoulette). This file declares what must hold
-- whatever the code does:
--   * 🔴 THE INVARIANT OF THE GAME: the starter fires the odd chambers, so the gunman left standing is the starter exactly when the live
--     chamber is even. Only 12 of the 24 triples exist, and a round may hold no other                                           (CHECK)
--   * a round is committed at its open: the outcome drawn then (a starter and a chamber), a key of 32 characters, and the published hash —
--     SHA-256 of '#<counter>:___[<RED|GREEN> - Viên đạn <chamber>]___[<key>]' (contract §7; the shape is the client's, which parses the
--     string itself, T666/RRUtil.ts:32-44). The three never change, and the hash always matches them    (CHECK, assert-only trigger)
--   * the close writes the shown outcome, the jackpot's reels, when the show ends and WHERE THE RESULT CAME FROM, once: 1 the draw, 2 the
--     admin's set result, 3 auto-lose, 4 the jackpot's pop. A round of the draw shows the draw — a steered round carries its lever's mark,
--     never inferred: the reconciliation checks the commitment of every round of the draw, and skips the marked ones only
--   * the three reels agree exactly on a popped round, on the round's own picture; a round is marked popped exactly when, in the close's own
--     transaction, its ask of game.jackpot_pop decided popped (V031). An ordinary round never shows a pattern: the jackpot never pops of
--     itself (docs/THIET-KE-HU.md §2, the owner's 2026-12-26)
--   * a round's game, number, opening schedule and commitment never change; it moves only 1 -> 2 -> 3 or 1 -> 5 -> 4
--   * at most one live round (1, 2 or 5) per game; a game numbers its rounds once each, the client's sid    (partial unique index, UNIQUE)
--   * bets and positions are written only while their round is open; a player's return is written once, only when the round is settled, at
--     most six times the stake and a whole number of 1,000; a position only grows until then                                  (triggers)
--   * a bet is one gate (10, 11 or 1..6), 500 to 100,000,000 coins in whole 500s (BetAdmission), taken once under the request it came with:
--     the request id is the ledger key's, what a request whose outcome was unknown is sent again under; a request names each gate once
--                                                                                                                              (UNIQUE)
-- 🔴 The show's length is the client's, not ours (contract §4): it runs 28 to 48.5 seconds by the live chamber, 7 seconds more when the
-- round pops (T661/RRConfig.ts:27-28), and a player who subscribes in the middle of it works the animation's position out from those
-- numbers. So ends_at is not known when the round opens: the close writes it with the outcome.
--
-- Money never moves here: bets, settlement and voids are ledger transactions that write these rows in the same database transaction
-- (PostgresLedger.PostWithinLockedAsync). The jackpot is the virtual pool of docs/THIET-KE-HU.md (model A, version 2): no money of it here.
--
-- On EVERY database (the migrations are one for all portals): while the game is closed nothing writes a row of it; its switch comes in
-- CLOSED, and its jackpot is off until Jackpot__Games__611__Enabled is set.
--
-- Live-safe: new functions, tables, a kind, a lease, a switch and a pool row, grants. One foreign key into a table that already exists —
-- the positions' into identity.player — takes its SHARE ROW EXCLUSIVE lock until this migration commits: a sign-up or a player's update
-- waits for the rest of this migration, which is short (every table is new and empty, nothing is scanned). Asked under the migrator's lock
-- timeout (LiveMigration): held by another, the migration gives way (55P03) and is tried again whole.

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's own shapes (Games.RussianRoulette.Entries, Outcome, JackpotReels)
-- ---------------------------------------------------------------------------------------------------------------------

-- The other gunman: green 10 and red 11 add to 21.
CREATE FUNCTION game.russianroulette_other_gunman(colour smallint) RETURNS smallint
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT (21 - colour)::smallint
$$;

-- Who is left standing when `starter` fires first and chamber `chamber` is live: the starter when the chamber is even, the other when it is
-- odd (Outcome.Of). Asked of a gunman and a chamber.
CREATE FUNCTION game.russianroulette_winner(starter smallint, chamber smallint) RETURNS smallint
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT CASE WHEN chamber % 2 = 0 THEN starter ELSE game.russianroulette_other_gunman(starter) END
$$;

-- The picture a round shows on the jackpot's reels, 1..12: jp_green_1..6 then jp_red_1..6 (Outcome.JackpotSymbol).
CREATE FUNCTION game.russianroulette_symbol(winner smallint, chamber smallint) RETURNS smallint
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT ((CASE WHEN winner = 10 THEN 0 ELSE 6 END) + chamber)::smallint
$$;

-- The result string the open commits to, the one the client parses and the player copies (Commitment.ResultText). The Vietnamese is part of
-- the string the hash covers: convert_to spells it as UTF-8 whatever the database's encoding is, and RussianRouletteCommitmentTests compares
-- this expression against the C# for all twelve outcomes on a real PostgreSQL.
CREATE FUNCTION game.russianroulette_result_text(counter bigint, starter smallint, chamber smallint, result_key text) RETURNS text
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT '#' || counter::text || ':___['
           || CASE WHEN game.russianroulette_winner(starter, chamber) = 11 THEN 'RED' ELSE 'GREEN' END
           || ' - Viên đạn ' || chamber::text || ']___[' || result_key || ']'
$$;

-- Three reels, each on a picture 1..12.
CREATE FUNCTION game.russianroulette_reels_are(reels smallint[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT array_ndims(reels) = 1 AND cardinality(reels) = 3 AND array_lower(reels, 1) = 1
           AND (SELECT bool_and(r IS NOT NULL AND r BETWEEN 1 AND 12) FROM unnest(reels) AS r)
$$;

-- The three reels on one picture (JackpotReels.AllAgree). Asked of reels that are reels.
CREATE FUNCTION game.russianroulette_reels_agree(reels smallint[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT reels[1] = reels[2] AND reels[2] = reels[3]
$$;

-- ---------------------------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.russianroulette_round (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The canonical id (611): the lease, the switch, the pool and the levers are the game's.
    game_id       smallint    NOT NULL,
    -- The game's number of the round, from 1, one more each round: the client's sid.
    counter       bigint      NOT NULL,
    -- 1 open - 2 closed (bets frozen, the outcome and the reels written) - 3 settled - 5 frozen to void - 4 voided.
    status        smallint    NOT NULL DEFAULT 1,
    -- Which paytable settled it (Paytable.Version): the reconciliation and the bet history read back the numbers this round paid.
    rules_version smallint    NOT NULL DEFAULT 1,
    -- The schedule (contract §4): bets from opens_at until closes_at (tFB − tFD); the settlement and 8006 at settles_at (tFB).
    opens_at      timestamptz NOT NULL,
    closes_at     timestamptz NOT NULL,
    settles_at    timestamptz NOT NULL,
    -- 🔴 When the client's show ends and the next round may open. Written by the close, not the open: its length is the live chamber's, and
    -- a popped round's is seven seconds longer (RoundSchedule.ShowsFor).
    ends_at       timestamptz,
    -- When the bets were frozen: by closing (2) or to void (5).
    closed_at     timestamptz,
    settled_at    timestamptz,
    voided_at     timestamptz,
    -- 🔴 The commitment, written by the open and never again: the outcome drawn then — who fired first and which chamber was live — the key,
    -- and the hash published by 8005. Read by the host alone until the round is settled: no frame, no read of a live round and no admin board
    -- carries the draw or the key (contract §7).
    drawn_starter smallint    NOT NULL,
    drawn_chamber smallint    NOT NULL,
    result_key    text        NOT NULL,
    md5           text        NOT NULL,
    -- The outcome shown (8006 rs.d = starter, winner, chamber), written by the close: the draw, or what a lever laid.
    starter       smallint,
    winner        smallint,
    chamber       smallint,
    -- Where the shown outcome came from (Games.RussianRoulette.ResultSource): 1 the draw, 2 the admin's set result, 3 auto-lose, 4 a pop.
    result_source smallint,
    -- The jackpot's reels (8006 jpr), written by the close: drawn there, or the round's own picture three times.
    reels         smallint[],
    CONSTRAINT uq_russianroulette_round_counter UNIQUE (game_id, counter),
    CONSTRAINT ck_russianroulette_round_counter CHECK (counter >= 1),
    CONSTRAINT ck_russianroulette_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_russianroulette_round_rules CHECK (rules_version >= 1),
    CONSTRAINT ck_russianroulette_round_schedule CHECK (opens_at < closes_at AND closes_at < settles_at),
    -- The show's end comes with the outcome: a closed or settled round has it, an open or refunded one never had it.
    CONSTRAINT ck_russianroulette_round_ends CHECK ((ends_at IS NOT NULL) = (status IN (2, 3)) AND (ends_at IS NULL OR ends_at > settles_at)),
    CONSTRAINT ck_russianroulette_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_russianroulette_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_russianroulette_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    CONSTRAINT ck_russianroulette_round_drawn CHECK (drawn_starter IN (10, 11) AND drawn_chamber BETWEEN 1 AND 6),
    CONSTRAINT ck_russianroulette_round_key CHECK (result_key ~ '^[0-9A-Za-z]{32}$'),
    -- 🔴 The hash names the drawn outcome: SHA-256 of the UTF-8 of the result string, 64 hex in lower case (Commitment.Of).
    CONSTRAINT ck_russianroulette_round_commitment CHECK (
        md5 = encode(sha256(convert_to(game.russianroulette_result_text(counter, drawn_starter, drawn_chamber, result_key), 'UTF8')), 'hex')),
    -- A closed or settled round has its outcome and its source; an open or refunded one never had them.
    CONSTRAINT ck_russianroulette_round_result CHECK (
        (starter IS NOT NULL) = (status IN (2, 3)) AND (winner IS NULL) = (starter IS NULL) AND (chamber IS NULL) = (starter IS NULL)
        AND (starter IS NULL OR (starter IN (10, 11) AND winner IN (10, 11) AND chamber BETWEEN 1 AND 6))),
    -- 🔴 The invariant: the starter survives the even chambers and no other triple exists.
    CONSTRAINT ck_russianroulette_round_invariant CHECK (starter IS NULL OR winner = game.russianroulette_winner(starter, chamber)),
    CONSTRAINT ck_russianroulette_round_source CHECK (
        (result_source IS NOT NULL) = (status IN (2, 3)) AND (result_source IS NULL OR result_source BETWEEN 1 AND 4)),
    -- 🔴 A round of the draw shows the draw: whatever else decided it is marked.
    CONSTRAINT ck_russianroulette_round_drawn_shown CHECK (
        result_source IS DISTINCT FROM 1 OR (starter = drawn_starter AND chamber = drawn_chamber)),
    CONSTRAINT ck_russianroulette_round_reels CHECK (
        (reels IS NOT NULL) = (status IN (2, 3)) AND (reels IS NULL OR game.russianroulette_reels_are(reels))),
    -- The three reels agree exactly on a popped round, on the round's own picture: an ordinary round never shows a pattern it does not pay.
    CONSTRAINT ck_russianroulette_round_jackpot CHECK (
        reels IS NULL OR ((result_source = 4) = game.russianroulette_reels_agree(reels)
                          AND (result_source <> 4 OR reels[1] = game.russianroulette_symbol(winner, chamber))))
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_russianroulette_round_live ON game.russianroulette_round (game_id) WHERE status IN (1, 2, 5);

-- The game's settled rounds by when they were settled: the road (8000 htr), the day's ranking, the reconciliation's window.
CREATE INDEX ix_russianroulette_round_settled ON game.russianroulette_round (game_id, settled_at DESC) WHERE status = 3;

-- The game's refunded rounds by when they were refunded: the reconciliation's window reads the rounds settled and refunded since it opened.
CREATE INDEX ix_russianroulette_round_voided ON game.russianroulette_round (game_id, voided_at DESC) WHERE status = 4;

-- Every UPDATE of a round is one of the four transitions; its game, number, opening schedule and commitment never change; the outcome, its
-- source, the reels and the show's end are written by the close alone, and a round is marked popped exactly when its ask popped in this
-- transaction. Assert-only: it decides nothing, it refuses (CLAUDE.md section 8).
CREATE FUNCTION game.russianroulette_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    closes boolean := OLD.status = 1 AND NEW.status = 2;
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'russianroulette round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.counter, NEW.rules_version, NEW.opens_at, NEW.closes_at, NEW.settles_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.counter, OLD.rules_version, OLD.opens_at, OLD.closes_at, OLD.settles_at) THEN
        RAISE EXCEPTION 'russianroulette round % keeps the game, number, paytable and schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.drawn_starter, NEW.drawn_chamber, NEW.result_key, NEW.md5)
       IS DISTINCT FROM (OLD.drawn_starter, OLD.drawn_chamber, OLD.result_key, OLD.md5) THEN
        RAISE EXCEPTION 'russianroulette round % keeps the commitment it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.starter, NEW.winner, NEW.chamber, NEW.result_source, NEW.reels, NEW.ends_at)
       IS DISTINCT FROM (OLD.starter, OLD.winner, OLD.chamber, OLD.result_source, OLD.reels, OLD.ends_at) AND NOT closes THEN
        RAISE EXCEPTION 'russianroulette round % keeps its outcome, its source, its reels and its end once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- 🔴 A round closes popped exactly when its ask popped, in the close's own transaction: the runtime role cannot mark a round popped —
    -- the three reels agreeing, the pool's shares — that nobody asked to pop, nor close a popped ask's round on anything else.
    -- A close without a source is CHECK's to refuse (ck_russianroulette_round_source); here it is no pop.
    IF closes AND coalesce(NEW.result_source = 4, false) IS DISTINCT FROM (EXISTS (SELECT 1 FROM game.jackpot_pop AS p
                                                                               WHERE p.game_id = NEW.game_id AND p.round_id = NEW.id AND p.status = 2)) THEN
        RAISE EXCEPTION 'russianroulette round % closes popped only with its popped ask, and with it always', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'russianroulette round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_russianroulette_round_assert_transition
    BEFORE UPDATE ON game.russianroulette_round
    FOR EACH ROW EXECUTE FUNCTION game.russianroulette_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------------------------
-- Positions and bets
-- ---------------------------------------------------------------------------------------------------------------------

-- One row per player and round: what the player has staked on all eight gates together and, written once by the settlement, what the round
-- gave back (the stake included; the jackpot's share is not in it — it is paid apart, docs/THIET-KE-HU.md §6).
CREATE TABLE game.russianroulette_round_player (
    round_id      bigint      NOT NULL REFERENCES game.russianroulette_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    -- Eight gates of at most 100,000,000 each, in whole 500s.
    CONSTRAINT ck_russianroulette_round_player_stake CHECK (stake BETWEEN 500 AND 800000000 AND stake % 500 = 0),
    -- A gunman pays 2 and a chamber 6, both of a stake that is whole 500s: at most six times the whole stake, and whole thousands.
    -- 🔴 Both numbers belong to Paytable version 1 (contract §2). A later paytable (the owner keeping a rake, 196 / 588) bumps
    -- Paytable.Version and MUST relax this check in its own migration: the rounds already settled keep paying what rules_version says.
    CONSTRAINT ck_russianroulette_round_player_returned CHECK (returned BETWEEN 0 AND stake * 6 AND returned % 1000 = 0)
);

CREATE INDEX ix_russianroulette_round_player_player ON game.russianroulette_round_player (player_id, round_id DESC);

-- One row per gate of a request: 8002 names one gate, 8010 the last round's whole board, each gate once (contract §5); a request is taken or
-- refused whole, in one ledger transaction keyed by its id.
CREATE TABLE game.russianroulette_bet (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the request arrives: the ledger key, what a request whose outcome was unknown is sent again under.
    request_id    uuid        NOT NULL,
    round_id      bigint      NOT NULL,
    player_id     bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id      bigint      NOT NULL,
    -- The gate: the client's eid — 10 green, 11 red, 1..6 the chambers.
    entry         smallint    NOT NULL,
    amount        bigint      NOT NULL,
    placed_at     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_russianroulette_bet_request UNIQUE (request_id, entry),
    CONSTRAINT fk_russianroulette_bet_position FOREIGN KEY (round_id, player_id)
        REFERENCES game.russianroulette_round_player (round_id, player_id),
    CONSTRAINT ck_russianroulette_bet_entry CHECK (entry IN (10, 11) OR entry BETWEEN 1 AND 6),
    CONSTRAINT ck_russianroulette_bet_amount CHECK (amount BETWEEN 500 AND 100000000 AND amount % 500 = 0)
);

-- A round's bets by player and gate: the settlement, what a player holds on each gate when a request comes.
CREATE INDEX ix_russianroulette_bet_round ON game.russianroulette_bet (round_id, player_id, entry);

-- A player's bets by day: the bet history (C7a).
CREATE INDEX ix_russianroulette_bet_player ON game.russianroulette_bet (player_id, placed_at DESC);

-- Every statement that inserts bets or positions: all their rounds are open. The round is read FOR SHARE — the lock a bet takes on it — so a
-- statement that slips in beside a close waits for it, and is then refused (as V750 for Bát Môn).
CREATE FUNCTION game.russianroulette_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.russianroulette_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'russianroulette round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_russianroulette_bet_assert_insert_open
    AFTER INSERT ON game.russianroulette_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.russianroulette_assert_written_while_round_open();

CREATE TRIGGER trg_russianroulette_round_player_assert_insert_open
    AFTER INSERT ON game.russianroulette_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.russianroulette_assert_written_while_round_open();

-- Every updated position: its key never changes; while it has no return its stake only GROWS, and only while its round is open; the return is
-- written once, with the stake as it was, and only once the round is settled. BEFORE and without effect of its own (CLAUDE.md section 3.3):
-- it reads the round and compares the rows.
CREATE FUNCTION game.russianroulette_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a russianroulette position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the russianroulette position of player % in round % has its return already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.russianroulette_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND (round_status <> 1 OR NEW.stake <= OLD.stake) THEN
        RAISE EXCEPTION 'the russianroulette position of player % in round % only grows, while its round is open (stake % to %, status %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake, round_status
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the return of a russianroulette position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_russianroulette_round_player_assert_update
    BEFORE UPDATE ON game.russianroulette_round_player
    FOR EACH ROW EXECUTE FUNCTION game.russianroulette_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's set result (chỉnh cầu): one pending outcome per game, laid by its next close (as Bát Môn's, V750, and Tam Hoa's, V790). The
-- admin picks who fires first and which chamber is live; who survives follows from the invariant. The jackpot's pattern is the pop's alone
-- (contract §8.3).
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.russianroulette_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    -- Who fires first (10 green, 11 red) and which chamber holds the live round (1..6).
    starter          smallint    NOT NULL,
    chamber          smallint    NOT NULL,
    -- 1 pending (waits for the game's next close) - 2 applied - 3 cancelled (by the admin; a close never cancels one).
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint      REFERENCES game.russianroulette_round (id),
    applied_at       timestamptz,
    CONSTRAINT ck_russianroulette_result_override_outcome CHECK (starter IN (10, 11) AND chamber BETWEEN 1 AND 6),
    CONSTRAINT ck_russianroulette_result_override_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_russianroulette_result_override_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_russianroulette_result_override_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_russianroulette_result_override_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_russianroulette_result_override_pending ON game.russianroulette_result_override (game_id) WHERE status = 1;

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a round's escrow, owned by its game.russianroulette_round id.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.RussianRouletteRoundEscrow (LedgerSmokeTests compares the two); 83 the ticket's, the lead
-- confirmed it free on 2026-12-27 (main's highest was 78).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (83, 'russian_roulette_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's lease row, its switch CLOSED (the lead opens it once the game is playable: game-switch 611 open), and its jackpot pool:
-- 50,000,000 to start and after every pop, 100 ten-thousandths of every round's stakes, no cap (the lead, 2026-12-27; the owner changes them
-- with a later migration). The pool only grows while Jackpot__Games__611__Enabled is set, which comes in off.
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (611);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (611, false, now(), 'migration V930', 'Cò Quay Nga (Hitclub, Go88) is brought in closed: it opens with game-switch 611 open');

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES (611, 50000000, 50000000, 100, NULL, now());

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.russianroulette_round, game.russianroulette_round_player, game.russianroulette_bet TO platform_app;

-- A round is inserted open, with its game, number, paytable, opening schedule and commitment; only a transition moves it, and only the close
-- writes its outcome, its source, its reels and the show's end.
GRANT INSERT (game_id, counter, rules_version, opens_at, closes_at, settles_at, drawn_starter, drawn_chamber, result_key, md5)
    ON game.russianroulette_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at, ends_at, starter, winner, chamber, result_source, reels)
    ON game.russianroulette_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.russianroulette_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.russianroulette_round_player TO platform_app;

-- A bet is inserted whole and never changed.
GRANT INSERT (request_id, round_id, player_id, login_id, entry, amount) ON game.russianroulette_bet TO platform_app;

-- The admin host writes (and reads) the pending outcome; a new row is always pending, the game host stamps it applied.
GRANT SELECT ON game.russianroulette_result_override TO backoffice_app;
GRANT INSERT (game_id, starter, chamber, created_by, note) ON game.russianroulette_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.russianroulette_result_override TO backoffice_app;
GRANT SELECT ON game.russianroulette_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at) ON game.russianroulette_result_override TO platform_app;
