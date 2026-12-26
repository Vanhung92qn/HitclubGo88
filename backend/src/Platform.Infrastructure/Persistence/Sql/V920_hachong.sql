-- Hắc Hồng 610: a new family (docs/cong/go88/HOP-DONG-HAC-HONG.md; the lead approved the contract and the plan, 2026-12-27). The Hitclub
-- and Go88 mini game the client calls vgmn_88 (bundle subgames/hachong, plugin redBlackPlugin on the mini socket): three cards of one deck
-- are dealt once a round, and nine entries are paid on what they make — 0 red, 1 black, 2 straight, 3 pair, 4 flush, 5 spade, 6 club,
-- 7 diamond, 8 heart (T118/HHBetHistoryDetailPanel.ts:112-185). The canonical id is the lead's (docs/cong/README.md §5). One version so
-- far: its tables are the family's, named for it, and the game id is a column (CLAUDE.md §2: the family's layer writes no gid of its own).
--
-- A house game: every bet stands alone against the house (house_capital), no rake. Business decisions — what an entry pays, which bets are
-- taken, which lever lays a round — live in C# (Games.HacHong, Platform.Infrastructure.Games.HacHong). This file declares what must hold
-- whatever the code does:
--   * a round is committed at its open: the three cards drawn then, a key of 32 characters, and the published hash — SHA-256 of
--     '#<counter>{<c1>,<c2>,<c3>}<key>' (contract §7; the client's own text calls it SHA256 — Localization_HacHong.csv CopyMd5Success —
--     while the wire's field keeps the name md5). The three never change, and the hash always matches them  (CHECK, assert-only trigger)
--   * the close writes the shown cards and WHERE THEY CAME FROM, once: 1 the draw, 2 the admin's set result, 3 auto-lose, 4 the jackpot's
--     pop. A round of the draw shows the draw — a steered round carries its lever's mark, never inferred (the lead's condition,
--     2026-12-17): the reconciliation checks the commitment of every round of the draw, and skips the marked ones only
--   * a popped round shows a STRAIGHT FLUSH of the popped suit; the mark and the popped ask go together. The other way round does not
--     hold and must not: a fair deal keeps all 22,100 hands, so a straight flush can come up on its own — it then pays its entries and
--     pops nothing (the owner turned self-firing off for good, docs/THIET-KE-HU.md §3; the lead, 2026-12-27)   (assert-only trigger)
--   * a round's game, number, schedule and commitment never change; it moves only 1 -> 2 -> 3 or 1 -> 5 -> 4
--   * at most one live round (1, 2 or 5) per game; a game numbers its rounds once each, the client's sid    (partial unique index, UNIQUE)
--   * bets and positions are written only while their round is open; a player's return is written once, only when the round is settled,
--     at most 28 times the stake and a whole number of 10 — the greatest common divisor of what the nine rates pay on the 500 step
--     (Games.HacHong.Paytable); a position only grows until then                                                              (triggers)
--   * a bet is one entry (0..8), 500 to 100,000,000 coins in whole 500s (BetAdmission), taken once under the request it came with: the
--     request id is the ledger key's, what a request whose outcome was unknown is sent again under; a request names each entry once
--                                                                                                                                (UNIQUE)
-- Money never moves here: bets, settlement and voids are ledger transactions that write these rows in the same database transaction
-- (PostgresLedger.PostWithinLockedAsync). The jackpot is the virtual pool of docs/THIET-KE-HU.md (model A, version 2): no money of it here.
--
-- On EVERY database (the migrations are one for all portals): while the game is closed nothing writes a row of it; its switch comes in
-- CLOSED, and its jackpot is off until Jackpot__Games__610__Enabled is set.
--
-- Live-safe: new functions, tables, a kind, a lease, a switch and a pool row, grants. One foreign key into a table that already exists —
-- the positions' into identity.player — takes its SHARE ROW EXCLUSIVE lock until this migration commits: a sign-up or a player's update
-- waits for the rest of this migration, which is short (every table is new and empty, nothing is scanned). Asked under the migrator's
-- lock timeout (LiveMigration): held by another, the migration gives way (55P03) and is tried again whole.

-- ---------------------------------------------------------------------------------------------------------------------
-- The cards (Games.HacHong.Deck): one deck of 52, a card is 0..51, its rank card / 4 (0 ace … 12 king) and its suit card % 4
-- (0 spade, 1 club, 2 diamond, 3 heart — T120/HHCardResult.ts:118, HHUtils.ts).
-- ---------------------------------------------------------------------------------------------------------------------

-- Three cards of one deck: three different cards, each 0..51.
CREATE FUNCTION game.hachong_cards_are(cards smallint[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT array_ndims(cards) = 1 AND cardinality(cards) = 3 AND array_lower(cards, 1) = 1
           AND (SELECT bool_and(c IS NOT NULL AND c BETWEEN 0 AND 51) FROM unnest(cards) AS c)
           AND cards[1] <> cards[2] AND cards[2] <> cards[3] AND cards[1] <> cards[3]
$$;

-- A straight flush: one suit, and three ranks in a row — the client's own straight, A-2-3 up to J-Q-K plus Q-K-A
-- (HHUtils.ts: sorted ranks with e[1]-e[0] = 1 and e[2]-e[1] = 1, or (0,11,12)). Asked of cards that are cards. The jackpot's pattern,
-- 48 of the 22,100 hands (Games.HacHong.Outcome.StraightFlushCount).
CREATE FUNCTION game.hachong_is_straight_flush(cards smallint[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT cards[1] % 4 = cards[2] % 4 AND cards[2] % 4 = cards[3] % 4
           AND (SELECT (r[1] + 1 = r[2] AND r[2] + 1 = r[3]) OR (r[1] = 0 AND r[2] = 11 AND r[3] = 12)
                  FROM (SELECT array_agg(x ORDER BY x)
                          FROM unnest(ARRAY[cards[1] / 4, cards[2] / 4, cards[3] / 4]) AS x) AS sorted(r))
$$;

-- ---------------------------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.hachong_round (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The canonical id (610): the lease, the switch, the pool and the levers are the game's.
    game_id       smallint    NOT NULL,
    -- The game's number of the round, from 1, one more each round: the client's sid (T120/HHCardResult.ts reads t.sid with the cards,
    -- T122/HHStatistic.ts keys the road by it).
    counter       bigint      NOT NULL,
    -- 1 open - 2 closed (bets frozen, the cards written) - 3 settled - 5 frozen to void - 4 voided.
    status        smallint    NOT NULL DEFAULT 1,
    -- The schedule (contract §4): bets from opens_at until closes_at; the settlement and 5006 at settles_at; the next round at ends_at.
    -- A pop's show is longer, so the close that pops a round moves its ends_at later: the one part of the schedule that may move, and
    -- only there — nothing tells a client this round's end before the close (trg_hachong_round_assert_transition).
    opens_at      timestamptz NOT NULL,
    closes_at     timestamptz NOT NULL,
    settles_at    timestamptz NOT NULL,
    ends_at       timestamptz NOT NULL,
    -- When the bets were frozen: by closing (2) or to void (5).
    closed_at     timestamptz,
    settled_at    timestamptz,
    voided_at     timestamptz,
    -- 🔴 The commitment, written by the open and never again: the three cards drawn then, the key, and the hash published by 5005.
    -- Read by the host alone until the round is settled: no frame, no read of a live round and no admin board carries the draw or the key
    -- (contract §7).
    drawn         smallint[]  NOT NULL,
    result_key    text        NOT NULL,
    md5           text        NOT NULL,
    -- The cards shown (5006 rs.d), written by the close: the draw, or what a lever laid.
    result        smallint[],
    -- Where the shown cards came from (Games.HacHong.ResultSource): 1 the draw, 2 the admin's set result, 3 auto-lose, 4 the jackpot's pop.
    result_source smallint,
    CONSTRAINT uq_hachong_round_counter UNIQUE (game_id, counter),
    CONSTRAINT ck_hachong_round_counter CHECK (counter >= 1),
    CONSTRAINT ck_hachong_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_hachong_round_schedule CHECK (opens_at < closes_at AND closes_at < settles_at AND settles_at < ends_at),
    CONSTRAINT ck_hachong_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_hachong_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_hachong_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    CONSTRAINT ck_hachong_round_drawn CHECK (game.hachong_cards_are(drawn)),
    CONSTRAINT ck_hachong_round_key CHECK (result_key ~ '^[0-9A-Za-z]{32}$'),
    -- 🔴 The hash names the drawn cards: SHA-256 of the UTF-8 of '#<counter>{<c1>,<c2>,<c3>}<key>', 64 hex in lower case
    -- (Games.HacHong.Commitment.Of). ASCII only, so the conversion never depends on the database's encoding.
    CONSTRAINT ck_hachong_round_commitment CHECK (
        md5 = encode(sha256(convert_to('#' || counter::text || '{' || drawn[1]::text || ',' || drawn[2]::text || ','
                                       || drawn[3]::text || '}' || result_key, 'UTF8')), 'hex')),
    -- A closed or settled round has its cards and their source; an open or refunded one never had them.
    CONSTRAINT ck_hachong_round_result CHECK (
        (result IS NOT NULL) = (status IN (2, 3)) AND (result IS NULL OR game.hachong_cards_are(result))),
    CONSTRAINT ck_hachong_round_source CHECK (
        (result_source IS NOT NULL) = (status IN (2, 3)) AND (result_source IS NULL OR result_source BETWEEN 1 AND 4)),
    -- 🔴 A round of the draw shows the draw: whatever else decided it is marked (the lead, 2026-12-17).
    CONSTRAINT ck_hachong_round_drawn_shown CHECK (result_source IS DISTINCT FROM 1 OR result = drawn),
    -- 🔴 A popped round shows a straight flush. One way only: a fair deal that happens to make one pays its entries and pops nothing.
    CONSTRAINT ck_hachong_round_jackpot CHECK (result_source IS DISTINCT FROM 4 OR game.hachong_is_straight_flush(result))
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_hachong_round_live ON game.hachong_round (game_id) WHERE status IN (1, 2, 5);

-- The game's settled rounds by when they were settled: the road (5000 htr), the day's ranking, the reconciliation's window.
CREATE INDEX ix_hachong_round_settled ON game.hachong_round (game_id, settled_at DESC) WHERE status = 3;

-- The game's refunded rounds by when they were refunded: the reconciliation's window (RecentRounds, LedgerReconciler.HacHong.cs) reads
-- the rounds settled and refunded since it opened.
CREATE INDEX ix_hachong_round_voided ON game.hachong_round (game_id, voided_at DESC) WHERE status = 4;

-- Every UPDATE of a round is one of the four transitions; its game, number, schedule and commitment never change; the cards and their
-- source are written by the close alone, and a round is marked popped exactly when its ask popped in this transaction, on the suit asked.
-- Assert-only: it decides nothing, it refuses (CLAUDE.md section 8).
CREATE FUNCTION game.hachong_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    closes boolean := OLD.status = 1 AND NEW.status = 2;
    popped_gate smallint;
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'hachong round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.counter, NEW.opens_at, NEW.closes_at, NEW.settles_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.counter, OLD.opens_at, OLD.closes_at, OLD.settles_at) THEN
        RAISE EXCEPTION 'hachong round % keeps the game, number and schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- 🔴 A round closes popped exactly when its ask popped, in the close's own transaction: the runtime role cannot mark a round popped —
    -- a straight flush shown as the jackpot, the pool's shares — that nobody asked to pop, nor close a popped ask's round on anything
    -- else. A close without a source is CHECK's to refuse (ck_hachong_round_source); here it is no pop.
    SELECT p.gate INTO popped_gate
      FROM game.jackpot_pop AS p
     WHERE p.game_id = NEW.game_id AND p.round_id = NEW.id AND p.status = 2;

    -- The one part of the schedule that may move, and only here: the pool's show is longer than a result's, so the close that pops a round
    -- gives it more (contract §4). No client has been told this round's end yet — before the close nothing carries it — and it only grows.
    IF NEW.ends_at IS DISTINCT FROM OLD.ends_at AND NOT (closes AND popped_gate IS NOT NULL AND NEW.ends_at > OLD.ends_at) THEN
        RAISE EXCEPTION 'hachong round % moves its end only at the close that pops it, and only later', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.drawn, NEW.result_key, NEW.md5) IS DISTINCT FROM (OLD.drawn, OLD.result_key, OLD.md5) THEN
        RAISE EXCEPTION 'hachong round % keeps the commitment it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.result, NEW.result_source) IS DISTINCT FROM (OLD.result, OLD.result_source) AND NOT closes THEN
        RAISE EXCEPTION 'hachong round % keeps its cards and their source once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF closes AND coalesce(NEW.result_source = 4, false) IS DISTINCT FROM (popped_gate IS NOT NULL) THEN
        RAISE EXCEPTION 'hachong round % closes popped only with its popped ask, and with it always', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The popped gate is the suit entry asked (5 spade, 6 club, 7 diamond, 8 heart): the straight flush shown is of that very suit, so
    -- the gate the pool pays and the entry the round pays are one.
    IF closes AND popped_gate IS NOT NULL AND (popped_gate - 5) IS DISTINCT FROM (NEW.result[1] % 4) THEN
        RAISE EXCEPTION 'hachong round % popped gate % but shows the suit %', OLD.id, popped_gate, NEW.result[1] % 4
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'hachong round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_hachong_round_assert_transition
    BEFORE UPDATE ON game.hachong_round
    FOR EACH ROW EXECUTE FUNCTION game.hachong_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------------------------
-- Positions and bets
-- ---------------------------------------------------------------------------------------------------------------------

-- One row per player and round: what the player has staked on every entry together and, written once by the settlement, what the round
-- gave back (the stake included; the jackpot's share is not in it — it is paid apart, docs/THIET-KE-HU.md §6).
CREATE TABLE game.hachong_round_player (
    round_id      bigint      NOT NULL REFERENCES game.hachong_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    -- Nine entries of at most 100,000,000 each, in whole 500s.
    CONSTRAINT ck_hachong_round_player_stake CHECK (stake BETWEEN 500 AND 900000000 AND stake % 500 = 0),
    -- The straight pays the most, 28 times its stake (Paytable.HighestHundredths): never more than 28 times the whole stake. Every rate
    -- on the 500 step pays a whole number of 10 (1,000 · 14,000 · 2,750 · 9,500 · 840: their divisor is 10), so the return is too.
    CONSTRAINT ck_hachong_round_player_returned CHECK (returned BETWEEN 0 AND stake * 28 AND returned % 10 = 0)
);

CREATE INDEX ix_hachong_round_player_player ON game.hachong_round_player (player_id, round_id DESC);

-- One row per entry of a request: 5002 names one entry, 5010 several, each once (contract §5); a request is taken or refused whole, in
-- one ledger transaction keyed by its id.
CREATE TABLE game.hachong_bet (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the request arrives: the ledger key, what a request whose outcome was unknown is sent again under.
    request_id    uuid        NOT NULL,
    round_id      bigint      NOT NULL,
    player_id     bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id      bigint      NOT NULL,
    -- The entry, 0..8: the client's eid (0 red, 1 black, 2 straight, 3 pair, 4 flush, 5 spade, 6 club, 7 diamond, 8 heart).
    entry         smallint    NOT NULL,
    amount        bigint      NOT NULL,
    placed_at     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_hachong_bet_request UNIQUE (request_id, entry),
    CONSTRAINT fk_hachong_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.hachong_round_player (round_id, player_id),
    CONSTRAINT ck_hachong_bet_entry CHECK (entry BETWEEN 0 AND 8),
    CONSTRAINT ck_hachong_bet_amount CHECK (amount BETWEEN 500 AND 100000000 AND amount % 500 = 0)
);

-- A round's bets by player and entry: the settlement, what a player holds on each entry when a request comes.
CREATE INDEX ix_hachong_bet_round ON game.hachong_bet (round_id, player_id, entry);

-- A player's bets by day: the bet history.
CREATE INDEX ix_hachong_bet_player ON game.hachong_bet (player_id, placed_at DESC);

-- Every statement that inserts bets or positions: all their rounds are open. The round is read FOR SHARE — the lock a bet takes on it — so
-- a statement that slips in beside a close waits for it, and is then refused (as V750 for Bát Môn).
CREATE FUNCTION game.hachong_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.hachong_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'hachong round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_hachong_bet_assert_insert_open
    AFTER INSERT ON game.hachong_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.hachong_assert_written_while_round_open();

CREATE TRIGGER trg_hachong_round_player_assert_insert_open
    AFTER INSERT ON game.hachong_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.hachong_assert_written_while_round_open();

-- Every updated position: its key never changes; while it has no return its stake only GROWS, and only while its round is open; the
-- return is written once, with the stake as it was, and only once the round is settled. BEFORE and without effect of its own (CLAUDE.md
-- section 3.3): it reads the round and compares the rows.
CREATE FUNCTION game.hachong_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a hachong position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the hachong position of player % in round % has its return already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.hachong_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND (round_status <> 1 OR NEW.stake <= OLD.stake) THEN
        RAISE EXCEPTION 'the hachong position of player % in round % only grows, while its round is open (stake % to %, status %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake, round_status
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the return of a hachong position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_hachong_round_player_assert_update
    BEFORE UPDATE ON game.hachong_round_player
    FOR EACH ROW EXECUTE FUNCTION game.hachong_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's set result (chỉnh cầu): one pending result per game, laid by its next close (as Bát Môn's, V750, and Tam Hoa's, V790).
-- Three cards, not an entry: the admin lays the deal, and what the deal makes is paid by the one paytable (contract §8.3).
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.hachong_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    -- The three cards to deal.
    result           smallint[]  NOT NULL,
    -- 1 pending (waits for the game's next close) - 2 applied - 3 cancelled (by the admin; a close never cancels one).
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint      REFERENCES game.hachong_round (id),
    applied_at       timestamptz,
    CONSTRAINT ck_hachong_result_override_result CHECK (game.hachong_cards_are(result)),
    CONSTRAINT ck_hachong_result_override_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_hachong_result_override_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_hachong_result_override_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_hachong_result_override_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_hachong_result_override_pending ON game.hachong_result_override (game_id) WHERE status = 1;

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a round's escrow, owned by its game.hachong_round id.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.HacHongRoundEscrow (LedgerSmokeTests compares the two); 82 the lead's (2026-12-27).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (82, 'hac_hong_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's lease row, its switch CLOSED (the lead opens it once the game is deployed: game-switch 610 open), and its jackpot pool:
-- 50,000,000 to start and after every pop, 100 ten-thousandths of every round's stakes, no cap — Bát Môn's (V750), the sibling mini game
-- of this client; the lobby's tile of vgmn_88 carries no jackPotDefault of its own, only the placeholder "0,000,000" (Dialects/SimmsJson/
-- Lobby/go88.capturedLobby.json lobbyInfo/54, hitclub.capturedLobby.json lobbyInfo/56). The pool only grows while
-- Jackpot__Games__610__Enabled is set, which comes in off (the lead turns it on with the game).
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (610);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (610, false, now(), 'migration V920', 'Hắc Hồng (Hitclub, Go88) is brought in closed: it opens with game-switch 610 open');

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES (610, 50000000, 50000000, 100, NULL, now());

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.hachong_round, game.hachong_round_player, game.hachong_bet TO platform_app;

-- A round is inserted open, with its game, number, schedule and commitment; only a transition moves it, and only the close writes its
-- cards and their source.
GRANT INSERT (game_id, counter, opens_at, closes_at, settles_at, ends_at, drawn, result_key, md5) ON game.hachong_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at, result, result_source, ends_at) ON game.hachong_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.hachong_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.hachong_round_player TO platform_app;

-- A bet is inserted whole and never changed.
GRANT INSERT (request_id, round_id, player_id, login_id, entry, amount) ON game.hachong_bet TO platform_app;

-- The admin host writes (and reads) the pending result; a new row is always pending, the game host stamps it applied.
GRANT SELECT ON game.hachong_result_override TO backoffice_app;
GRANT INSERT (game_id, result, created_by, note) ON game.hachong_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.hachong_result_override TO backoffice_app;
GRANT SELECT ON game.hachong_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at) ON game.hachong_result_override TO platform_app;
