-- Live core lane, C2 (docs/THIET-KE-LIVE.md §5): the ONE money layer of the nine live games (305, 306, 320, 321, 322, 323, 324,
-- 327, 329 — the owner's decision of 2026-11-12: not the families' round tables, escrows or stores). V356; it applies after V355 by its
-- stamp (20261112171000).
--
-- A Dealer round of game.live_round (the upstream's, phase 1 → 2, its result written once) becomes, when the game's driver opens it,
-- a round of OURS: game.live_bet_round, with OUR betting window, fixed at its open on the database's clock. Our players' bets move
-- from their main accounts into the round's escrow (AccountKind 73, ledger reference 32) in batches; the settlement pays them, in ONE
-- ledger transaction, on the Dealer's result as game.live_round stores it; a round with no result in time is refunded. Every
-- transition is an UPDATE conditional on the status it leaves, in the same transaction as its money (CLAUDE.md rule 18); the
-- triggers below only assert (CLAUDE.md §3.3).

-- ---------------------------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.live_bet_round (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid. smallint like every money round table (game.game_switch, game.lease, report.round_positions are smallint);
    -- the Dealer mirror it refers to keeps integer — one btree operator family, the foreign key below compares the two.
    game_id          smallint    NOT NULL,
    -- The Dealer's round this is the book of: the upstream session (Sunwin sid, C5 roundNumber) — what the players see as "#".
    session_id       bigint      NOT NULL,
    -- 1 open - 2 closed (bets frozen) - 3 settled - 5 frozen to void - 4 voided.
    status           smallint    NOT NULL DEFAULT 1,
    -- OUR window on the database's clock, fixed when the round opens: bets are taken from opens_at until closes_at, which is the
    -- Dealer's close less the margin (docs/THIET-KE-LIVE.md §5.3).
    opens_at         timestamptz NOT NULL,
    closes_at        timestamptz NOT NULL,
    -- The Dealer's close our close was laid against (the countdown the client shows on the video).
    dealer_closes_at timestamptz NOT NULL,
    closed_at        timestamptz,
    settled_at       timestamptz,
    voided_at        timestamptz,
    -- Why the round was frozen to void (LiveVoidReason): 1 no Dealer result in time, 2 a result recorded before our close,
    -- 3 a result the game's rules cannot read.
    void_reason      smallint,
    -- The Dealer's result the settlement paid on, copied from game.live_round in the settlement's own transaction.
    result_raw       text,
    -- The rake (basis points of a winning line's win part) the settlement paid with: the reconciliation settles the round again with
    -- it, not with today's rules (review of C2.6 — a rake turned on later must not make every recent round a violation).
    rake_bp          integer,
    CONSTRAINT uq_live_bet_round_session UNIQUE (game_id, session_id),
    CONSTRAINT fk_live_bet_round_dealer FOREIGN KEY (game_id, session_id) REFERENCES game.live_round (game_id, session_id),
    CONSTRAINT ck_live_bet_round_game CHECK (game_id IN (305, 306, 320, 321, 322, 323, 324, 327, 329)),
    CONSTRAINT ck_live_bet_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_live_bet_round_window CHECK (opens_at < closes_at AND closes_at <= dealer_closes_at),
    CONSTRAINT ck_live_bet_round_closed CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_live_bet_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_live_bet_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    CONSTRAINT ck_live_bet_round_result CHECK (
        (result_raw IS NOT NULL) = (status = 3) AND (result_raw IS NULL OR length(result_raw) BETWEEN 1 AND 512)),
    CONSTRAINT ck_live_bet_round_rake CHECK ((rake_bp IS NOT NULL) = (status = 3) AND (rake_bp IS NULL OR rake_bp BETWEEN 0 AND 10000)),
    CONSTRAINT ck_live_bet_round_void_reason CHECK (
        (void_reason IS NOT NULL) = (status IN (4, 5)) AND (void_reason IS NULL OR void_reason IN (1, 2, 3)))
);

-- At most one round of a game takes bets: two drivers cannot both open one, and a Dealer round never overlaps the next.
CREATE UNIQUE INDEX uq_live_bet_round_open ON game.live_bet_round (game_id) WHERE status = 1;

-- The driver's steps read a game's rounds that are not done.
CREATE INDEX ix_live_bet_round_pending ON game.live_bet_round (game_id, id) WHERE status IN (1, 2, 5);

-- The newest rounds of a game: game status, history, the narration.
CREATE INDEX ix_live_bet_round_game ON game.live_bet_round (game_id, id DESC);

-- Every UPDATE of a round is one of the five transitions; what it was opened with never changes; the frozen time is written once; the
-- Dealer's result only by the settlement, the void reason only by the freeze. Assert-only (CLAUDE.md §3.3).
CREATE FUNCTION game.live_bet_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status IN (3, 5))
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'live round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.session_id, NEW.opens_at, NEW.closes_at, NEW.dealer_closes_at)
       IS DISTINCT FROM (OLD.game_id, OLD.session_id, OLD.opens_at, OLD.closes_at, OLD.dealer_closes_at) THEN
        RAISE EXCEPTION 'live round % keeps the Dealer round and the window it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.closed_at IS NOT NULL AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'live round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.result_raw, NEW.rake_bp) IS DISTINCT FROM (OLD.result_raw, OLD.rake_bp) AND NOT (OLD.status = 2 AND NEW.status = 3) THEN
        RAISE EXCEPTION 'live round % takes the Dealer result and its rake at its settlement alone', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF NEW.void_reason IS DISTINCT FROM OLD.void_reason AND NOT (NEW.status = 5 AND OLD.status IN (1, 2)) THEN
        RAISE EXCEPTION 'live round % takes its void reason when it is frozen alone', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_live_bet_round_assert_transition
    BEFORE UPDATE ON game.live_bet_round
    FOR EACH ROW EXECUTE FUNCTION game.live_bet_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------------------------
-- Positions and bets
-- ---------------------------------------------------------------------------------------------------------------------

-- One row per player and round: what the player has staked and — written once by the settlement — what the round paid back to the
-- main account and the rake it took.
CREATE TABLE game.live_bet_player (
    round_id      bigint      NOT NULL REFERENCES game.live_bet_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    rake          bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    CONSTRAINT ck_live_bet_player_stake CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_live_bet_player_result CHECK ((returned IS NULL) = (rake IS NULL)),
    CONSTRAINT ck_live_bet_player_returned CHECK (returned IS NULL OR returned BETWEEN 0 AND 9007199254740991),
    CONSTRAINT ck_live_bet_player_rake CHECK (rake IS NULL OR rake BETWEEN 0 AND 9007199254740991)
);

CREATE INDEX ix_live_bet_player_player ON game.live_bet_player (player_id, round_id DESC);

-- One row per gate of a request. A request carries no id of the client's (Sunwin 1952/1953 and C5 200 name none): the host chooses
-- request_id when the frame arrives — after a batch whose outcome was unknown, it tells whether the request went in.
CREATE TABLE game.live_bet (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    request_id  uuid        NOT NULL,
    round_id    bigint      NOT NULL,
    player_id   bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id    bigint      NOT NULL,
    -- The gate as the game's rules number it (ILiveRules.Gates).
    gate        smallint    NOT NULL,
    -- What this request put on this gate, never a total.
    amount      bigint      NOT NULL,
    -- When the batch's transaction began (now(), not the insert's clock): before the batch read its round open and its Dealer still
    -- betting, so inside our window and before the Dealer's result for every bet taken — the reconciliation holds that
    -- (LivestreamBetsTakenWhileOpen); the insert's own clock may pass our close on a batch the close rightly waited for.
    placed_at   timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_live_bet_request_gate UNIQUE (request_id, gate),
    CONSTRAINT fk_live_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.live_bet_player (round_id, player_id),
    CONSTRAINT ck_live_bet_gate CHECK (gate BETWEEN 1 AND 999),
    CONSTRAINT ck_live_bet_amount CHECK (amount BETWEEN 1 AND 9007199254740991)
);

-- A round's bets in placement order: the settlement, the void, the history.
CREATE INDEX ix_live_bet_round ON game.live_bet (round_id, id);

-- Every statement that inserts bets or positions: all their rounds are open. The round is read FOR SHARE — the lock a bet batch takes
-- on it — so a statement that slips in beside a close waits for it, and is then refused (as V240 does for Keno).
CREATE FUNCTION game.live_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.live_bet_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'live round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_live_bet_assert_insert_open
    AFTER INSERT ON game.live_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.live_assert_written_while_round_open();

CREATE TRIGGER trg_live_bet_player_assert_insert_open
    AFTER INSERT ON game.live_bet_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.live_assert_written_while_round_open();

-- Every updated position: its key never changes; while it has no result its stake only GROWS, and only while its round is open; the
-- result is written once, with the stake as it was, and only once the round is settled. BEFORE and without effect of its own.
CREATE FUNCTION game.live_bet_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a live position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the live position of player % in round % has its result already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    -- FOR SHARE, as the insert's check: a stake grown beside a close waits for it, and is then refused (review of C2.6 — a writer that
    -- grows a position without the batch's lock is held here, not by the escrow brake later).
    SELECT r.status INTO round_status FROM game.live_bet_round AS r WHERE r.id = NEW.round_id FOR SHARE;
    IF NEW.returned IS NULL AND (round_status <> 1 OR NEW.stake <= OLD.stake) THEN
        RAISE EXCEPTION 'the live position of player % in round % only grows, while its round is open (stake % to %, status %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake, round_status
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the result of a live position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_live_bet_player_assert_update
    BEFORE UPDATE ON game.live_bet_player
    FOR EACH ROW EXECUTE FUNCTION game.live_bet_player_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a live round's escrow, owned by its game.live_bet_round id — one kind for the nine games.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.LiveRoundEscrow (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (73, 'live_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The nine games' lease rows and their switches, CLOSED: an operator opens each (game-switch <gid> open).
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (305), (306), (320), (321), (322), (323), (324), (327), (329);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
SELECT g.game_id, false, now(), 'migration V356', 'The live game is brought in closed: it opens with game-switch ' || g.game_id || ' open'
  FROM (VALUES (305), (306), (320), (321), (322), (323), (324), (327), (329)) AS g(game_id);

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.live_bet_round, game.live_bet_player, game.live_bet TO platform_app;

-- A round is inserted open, with its window; only a transition moves it, and only the settlement writes the Dealer's result.
GRANT INSERT (game_id, session_id, opens_at, closes_at, dealer_closes_at) ON game.live_bet_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at, void_reason, result_raw, rake_bp) ON game.live_bet_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.live_bet_player TO platform_app;
GRANT UPDATE (stake, returned, rake) ON game.live_bet_player TO platform_app;

GRANT INSERT (request_id, round_id, player_id, login_id, gate, amount) ON game.live_bet TO platform_app;

GRANT SELECT ON game.live_bet_round, game.live_bet_player, game.live_bet TO backoffice_app;
