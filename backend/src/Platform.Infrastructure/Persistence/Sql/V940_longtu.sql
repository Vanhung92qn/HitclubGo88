-- Long Tu 612: a new family (docs/cong/go88/HOP-DONG-LONG-TU.md; ticket 25 of đợt 4, the lead 2026-12-27). The Hitclub and Go88 mini game
-- the client calls vgmn_203 (bundle subgames/longtu, plugin longTuPlugin on the mini socket): two sides, blue and red, take four cards each
-- from one 52-card deck and the higher total wins, level totals draw. Three betting turns, each turning over one more card of each side;
-- the fourth card of each side is turned over at the result. Both cells of a turn back the same thing — who wins the round — so each is
-- priced off the board in front of it (Games.LongTu.Odds): the quote that makes a stake come back at 97 %, the draw's refund counted in.
-- The canonical id is the lead's (docs/cong/README.md §5). One version so far: its tables are the family's, named for it, and the game id is
-- a column (CLAUDE.md §2: the family's layer writes no gid of its own).
--
-- A house game: every bet stands alone against the house (house_capital), no rake, no jackpot (the client has no jackpot of any kind —
-- contract §1). Business decisions — what a cell is quoted at, which bets are taken, which lever lays a round — live in C#
-- (Games.LongTu, Platform.Infrastructure.Games.LongTu). This file declares what must hold whatever the code does:
--   * a round is committed at its open: the eight cards dealt then, the six quotes counted from them, a key of 32 characters, and the
--     published hash — SHA-256 of '#<counter>{<blue codes>|<red codes>}<key>' (contract §7; the client calls it SHA256, the wire's field
--     keeps the name md5). None of them ever changes, and the hash always matches the cards
--                                                                                                         (CHECK, assert-only trigger)
--   * the close writes the cards SHOWN, the result and WHERE THE RESULT CAME FROM, once: 1 the deal, 2 the admin's set result, 3
--     auto-lose. A round of the deal shows the deal — a steered round carries its lever's mark, never inferred (as Tam Hoa's V790): the
--     reconciliation checks the commitment of every round of the deal, and skips the marked ones only
--   * 🔴 a lever may swap only the LAST card of each side: the first three of each side are already face up on the player's screen AND were
--     bet on at the quotes they set, so the shown cards keep them exactly                                                        (CHECK)
--   * the result shown is the result the shown cards give: the higher total, or a draw                                           (CHECK)
--   * a round's game, number, schedule, quotes and commitment never change; it moves only 1 -> 2 -> 3 or 1 -> 5 -> 4
--   * at most one live round (1, 2 or 5) per game; a game numbers its rounds once each, the client's sid    (partial unique index, UNIQUE)
--   * bets and positions are written only while their round is open, and a bet only on a cell that round QUOTED — a cell whose quote is
--     0 takes nothing, and the client already drops the tap on it                                                              (triggers)
--   * a player's return is written once, only when the round is settled; a position only grows until then                      (trigger)
--   * a bet is one cell — a turn 0..2 and a side 1 blue, 2 red —, 500 to 100,000,000 coins in whole 500s (BetAdmission), taken once under
--     the request it came with: the request id is the ledger key's, what a request whose outcome was unknown is sent again under
--                                                                                                                                (UNIQUE)
-- Money never moves here: bets, settlement and voids are ledger transactions that write these rows in the same database transaction
-- (PostgresLedger.PostWithinLockedAsync).
--
-- On EVERY database (the migrations are one for all portals): while the game is closed nothing writes a row of it; its switch comes in
-- CLOSED.
--
-- Live-safe: new functions, tables, a kind, a lease, a switch, grants. One foreign key into a table that already exists — the positions'
-- into identity.player — takes its SHARE ROW EXCLUSIVE lock until this migration commits: a sign-up or a player's update waits for the
-- rest of this migration, which is short (every table is new and empty, nothing is scanned). Asked under the migrator's lock timeout
-- (LiveMigration): held by another, the migration gives way (55P03) and is tried again whole.

-- ---------------------------------------------------------------------------------------------------------------------
-- Cards, scores and quotes (Games.LongTu.Deck, Games.LongTu.Odds)
-- ---------------------------------------------------------------------------------------------------------------------

-- A side's four cards, each a code 0..51 as the client decodes them: suit code % 4 + 1, rank ⌊code / 4⌋ + 1
-- (T604/GameCardSprite.ts:126-142). The four are different: one deck, dealt once.
CREATE FUNCTION game.longtu_cards_are(cards smallint[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT array_ndims(cards) = 1 AND cardinality(cards) = 4 AND array_lower(cards, 1) = 1
           AND (SELECT bool_and(c IS NOT NULL AND c BETWEEN 0 AND 51) FROM unnest(cards) AS c)
           AND (SELECT count(DISTINCT c) FROM unnest(cards) AS c) = 4
$$;

-- A round's deal: four cards to each side, the eight all different.
CREATE FUNCTION game.longtu_deal_is(blue smallint[], red smallint[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT game.longtu_cards_are(blue) AND game.longtu_cards_are(red)
           AND (SELECT count(DISTINCT c) FROM unnest(blue || red) AS c) = 8
$$;

-- What a side's cards score: the ace one, the king thirteen (Deck.ScoreOf, the client's getCardValue at T595/LongTuData.ts:91-93).
CREATE FUNCTION game.longtu_score(cards smallint[]) RETURNS integer
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT sum((c / 4) + 1)::integer FROM unnest(cards) AS c
$$;

-- Who won: 1 blue, 2 red, 3 a draw (Deal.OutcomeOf, the wire's rs.wS).
CREATE FUNCTION game.longtu_outcome(blue smallint[], red smallint[]) RETURNS smallint
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT (CASE
                WHEN game.longtu_score(blue) > game.longtu_score(red) THEN 1
                WHEN game.longtu_score(blue) < game.longtu_score(red) THEN 2
                ELSE 3
            END)::smallint
$$;

-- A side's three quotes, in hundredths, turn 1 first: 0 for a cell that takes no bets (its side cannot win, or the quote would be ×1.00 or
-- less, or over the ×100 cap — contract §2), otherwise 101..10000. Nothing between 1 and 100 is ever offered.
CREATE FUNCTION game.longtu_odds_are(odds smallint[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT array_ndims(odds) = 1 AND cardinality(odds) = 3 AND array_lower(odds, 1) = 1
           AND (SELECT bool_and(o IS NOT NULL AND (o = 0 OR o BETWEEN 101 AND 10000)) FROM unnest(odds) AS o)
$$;

-- A side's cards as the commitment's string has them: the codes, comma separated, in the order they are turned over
-- (Games.LongTu.Commitment.Joined). Written out rather than array_to_string, which is not immutable.
CREATE FUNCTION game.longtu_cards_text(cards smallint[]) RETURNS text
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT string_agg(c::text, ',' ORDER BY i) FROM unnest(cards) WITH ORDINALITY AS u(c, i)
$$;

-- ---------------------------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.longtu_round (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The canonical id (612): the lease, the switch and the levers are the game's.
    game_id       smallint    NOT NULL,
    -- The game's number of the round, from 1, one more each round: the client's sid.
    counter       bigint      NOT NULL,
    -- 1 open - 2 closed (bets frozen, the shown cards and the result written) - 3 settled - 5 frozen to void - 4 voided.
    status        smallint    NOT NULL DEFAULT 1,
    -- The schedule (contract §4): three betting turns of 15 s from opens_at, each taking bets until 2 s before the next; the last bet at
    -- closes_at, the settlement and 15006 at settles_at (tFB), the next round at ends_at.
    opens_at      timestamptz NOT NULL,
    closes_at     timestamptz NOT NULL,
    settles_at    timestamptz NOT NULL,
    ends_at       timestamptz NOT NULL,
    -- When the bets were frozen: by closing (2) or to void (5).
    closed_at     timestamptz,
    settled_at    timestamptz,
    voided_at     timestamptz,
    -- 🔴 The commitment, written by the open and never again: the eight cards dealt then, the key, and the hash published by 15005. Read by
    -- the host alone until the round is settled: no frame, no read of a live round and no admin board carries a card not yet turned over,
    -- or the key (contract §7).
    drawn_blue    smallint[]  NOT NULL,
    drawn_red     smallint[]  NOT NULL,
    result_key    text        NOT NULL,
    md5           text        NOT NULL,
    -- The six quotes (15005/15024 cB.bSBOdd, cB.rSBOdd), in hundredths, turn 1 first. Counted at the open from the cards each turn will
    -- have turned over, so a lever that swaps the last cards does not move them (contract §2).
    odds_blue     smallint[]  NOT NULL,
    odds_red      smallint[]  NOT NULL,
    -- The cards shown (15006 oC), written by the close: the deal, or what a lever laid on the fourth place.
    shown_blue    smallint[],
    shown_red     smallint[],
    -- Who won (15006 rs.wS): 1 blue, 2 red, 3 a draw.
    result        smallint,
    -- Where the shown cards came from (Games.LongTu.ResultSource): 1 the deal, 2 the admin's set result, 3 auto-lose.
    result_source smallint,
    CONSTRAINT uq_longtu_round_counter UNIQUE (game_id, counter),
    CONSTRAINT ck_longtu_round_counter CHECK (counter >= 1),
    CONSTRAINT ck_longtu_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_longtu_round_schedule CHECK (opens_at < closes_at AND closes_at < settles_at AND settles_at < ends_at),
    CONSTRAINT ck_longtu_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_longtu_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_longtu_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    -- Four cards a side, and the eight of a deal all different.
    CONSTRAINT ck_longtu_round_drawn CHECK (game.longtu_deal_is(drawn_blue, drawn_red)),
    CONSTRAINT ck_longtu_round_odds CHECK (game.longtu_odds_are(odds_blue) AND game.longtu_odds_are(odds_red)),
    CONSTRAINT ck_longtu_round_key CHECK (result_key ~ '^[0-9A-Za-z]{32}$'),
    -- 🔴 The hash names the cards DEALT: SHA-256 of the UTF-8 of '#<counter>{<blue codes>|<red codes>}<key>', 64 hex in lower case
    -- (Games.LongTu.Commitment.Of). ASCII only, so the conversion never depends on the database's encoding.
    CONSTRAINT ck_longtu_round_commitment CHECK (
        md5 = encode(sha256(convert_to('#' || counter::text || '{' || game.longtu_cards_text(drawn_blue) || '|'
                                       || game.longtu_cards_text(drawn_red) || '}' || result_key, 'UTF8')), 'hex')),
    -- A closed or settled round has its shown cards, its result and its source; an open or refunded one never had them.
    CONSTRAINT ck_longtu_round_shown CHECK (
        (shown_blue IS NULL) = (status NOT IN (2, 3)) AND (shown_red IS NULL) = (status NOT IN (2, 3))
        AND (shown_blue IS NULL OR game.longtu_deal_is(shown_blue, shown_red))),
    CONSTRAINT ck_longtu_round_result CHECK ((result IS NOT NULL) = (status IN (2, 3)) AND (result IS NULL OR result BETWEEN 1 AND 3)),
    CONSTRAINT ck_longtu_round_source CHECK (
        (result_source IS NOT NULL) = (status IN (2, 3)) AND (result_source IS NULL OR result_source BETWEEN 1 AND 3)),
    -- 🔴 Only the LAST card of each side may differ from the deal: the other three were face up and were bet on (contract §8.3).
    CONSTRAINT ck_longtu_round_kept_shown_cards CHECK (
        shown_blue IS NULL OR (shown_blue[1:3] = drawn_blue[1:3] AND shown_red[1:3] = drawn_red[1:3])),
    -- 🔴 A round of the deal shows the deal: whatever else decided it is marked.
    CONSTRAINT ck_longtu_round_dealt_shown CHECK (
        result_source IS DISTINCT FROM 1 OR (shown_blue = drawn_blue AND shown_red = drawn_red)),
    -- The result shown is the one the shown cards give: the higher total, or a draw.
    CONSTRAINT ck_longtu_round_result_of_cards CHECK (
        shown_blue IS NULL OR result = game.longtu_outcome(shown_blue, shown_red))
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_longtu_round_live ON game.longtu_round (game_id) WHERE status IN (1, 2, 5);

-- The game's settled rounds by when they were settled: the road (15000 htr), the day's ranking, the reconciliation's window.
CREATE INDEX ix_longtu_round_settled ON game.longtu_round (game_id, settled_at DESC) WHERE status = 3;

-- The game's refunded rounds by when they were refunded: the reconciliation's window reads the rounds settled and refunded since it opened.
CREATE INDEX ix_longtu_round_voided ON game.longtu_round (game_id, voided_at DESC) WHERE status = 4;

-- Every UPDATE of a round is one of the four transitions; its game, number, schedule, quotes and commitment never change; the shown cards,
-- the result and its source are written by the close alone. Assert-only: it decides nothing, it refuses (CLAUDE.md §8).
CREATE FUNCTION game.longtu_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    closes boolean := OLD.status = 1 AND NEW.status = 2;
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'longtu round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.counter, NEW.opens_at, NEW.closes_at, NEW.settles_at, NEW.ends_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.counter, OLD.opens_at, OLD.closes_at, OLD.settles_at, OLD.ends_at) THEN
        RAISE EXCEPTION 'longtu round % keeps the game, number and schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.drawn_blue, NEW.drawn_red, NEW.result_key, NEW.md5, NEW.odds_blue, NEW.odds_red)
       IS DISTINCT FROM
       (OLD.drawn_blue, OLD.drawn_red, OLD.result_key, OLD.md5, OLD.odds_blue, OLD.odds_red) THEN
        RAISE EXCEPTION 'longtu round % keeps the cards, the key and the quotes it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.shown_blue, NEW.shown_red, NEW.result, NEW.result_source)
       IS DISTINCT FROM
       (OLD.shown_blue, OLD.shown_red, OLD.result, OLD.result_source) AND NOT closes THEN
        RAISE EXCEPTION 'longtu round % keeps its shown cards, its result and its source once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'longtu round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_longtu_round_assert_transition
    BEFORE UPDATE ON game.longtu_round
    FOR EACH ROW EXECUTE FUNCTION game.longtu_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------------------------
-- Positions and bets
-- ---------------------------------------------------------------------------------------------------------------------

-- One row per player and round: what the player has staked on every cell together and, written once by the settlement, what the round gave
-- back (the stake included).
CREATE TABLE game.longtu_round_player (
    round_id      bigint      NOT NULL REFERENCES game.longtu_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    -- Six cells of at most 100,000,000 each, in whole 500s.
    CONSTRAINT ck_longtu_round_player_stake CHECK (stake BETWEEN 500 AND 600000000 AND stake % 500 = 0),
    -- Only one side wins, so at most the three cells of it at the ×100 cap: 3 × 100,000,000 × 100 (RoundRules.MostReturnedInARound). A
    -- stake is a whole number of 500 and a quote is hundredths, so every return is a whole number of 5. What a round owes exactly is the
    -- reconciliation's to re-derive from the bets and the quotes.
    CONSTRAINT ck_longtu_round_player_returned CHECK (returned BETWEEN 0 AND 30000000000 AND returned % 5 = 0)
);

CREATE INDEX ix_longtu_round_player_player ON game.longtu_round_player (player_id, round_id DESC);

-- One row per bet: 15002 names one cell (contract §5), taken or refused whole, in one ledger transaction keyed by its request id.
CREATE TABLE game.longtu_bet (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the request arrives: the ledger key, what a request whose outcome was unknown is sent again under.
    request_id    uuid        NOT NULL,
    round_id      bigint      NOT NULL,
    player_id     bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id      bigint      NOT NULL,
    -- The betting turn, 0..2, and the side, 1 blue or 2 red: the client's eid is (turn + 1) × 1000 + the side (Games.LongTu.Cells).
    turn          smallint    NOT NULL,
    side          smallint    NOT NULL,
    amount        bigint      NOT NULL,
    -- The quote the cell was taken at, in hundredths (×1.93 is 193). Settled from HERE, never counted again: the price a bet was taken at
    -- is part of the bet. The trigger below holds it to the round's own published quote for that cell.
    odds          smallint    NOT NULL,
    placed_at     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_longtu_bet_request UNIQUE (request_id),
    CONSTRAINT fk_longtu_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.longtu_round_player (round_id, player_id),
    CONSTRAINT ck_longtu_bet_turn CHECK (turn BETWEEN 0 AND 2),
    CONSTRAINT ck_longtu_bet_side CHECK (side IN (1, 2)),
    CONSTRAINT ck_longtu_bet_amount CHECK (amount BETWEEN 500 AND 100000000 AND amount % 500 = 0),
    CONSTRAINT ck_longtu_bet_odds CHECK (odds > 100 AND odds <= 10000)
);

-- A round's bets by player and cell: the settlement, and what a player holds on a cell when a request comes.
CREATE INDEX ix_longtu_bet_round ON game.longtu_bet (round_id, player_id, turn, side);

-- A player's bets by day: the bet history.
CREATE INDEX ix_longtu_bet_player ON game.longtu_bet (player_id, placed_at DESC);

-- Every statement that inserts positions: all their rounds are open. The round is read FOR SHARE — the lock a bet takes on it — so a
-- statement that slips in beside a close waits for it, and is then refused (as V790 for Tam Hoa).
CREATE FUNCTION game.longtu_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.longtu_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'longtu round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_longtu_round_player_assert_insert_open
    AFTER INSERT ON game.longtu_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.longtu_assert_written_while_round_open();

-- Every statement that inserts bets: all their rounds are open, AND every bet carries THE ROUND'S OWN published quote for the cell it
-- went on. A cell of quote 0 takes nothing — its side cannot win, or the quote would have been ×1.00 or less, or over the cap (contract
-- §2) — and the client already drops the tap on it, so only a hand-made frame reaches here; a bet's own odds column, which the settlement
-- pays from, can hold nothing but what the round published at its open (the lead, 2026-12-27).
CREATE FUNCTION game.longtu_bet_assert_cell_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.longtu_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'longtu round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    FOR seen IN
        SELECT w.round_id, w.turn, w.side, w.odds,
               (CASE WHEN w.side = 1 THEN r.odds_blue[w.turn + 1] ELSE r.odds_red[w.turn + 1] END) AS quote
          FROM written AS w
          JOIN game.longtu_round AS r ON r.id = w.round_id
    LOOP
        IF coalesce(seen.quote, 0) = 0 THEN
            RAISE EXCEPTION 'longtu round % takes no bet on turn % of side %: that cell was never quoted',
                            seen.round_id, seen.turn, seen.side
                USING ERRCODE = 'GAM03';
        END IF;

        IF seen.odds <> seen.quote THEN
            RAISE EXCEPTION 'longtu round % quotes turn % of side % at %, not %: a bet is paid at the round''s own quote',
                            seen.round_id, seen.turn, seen.side, seen.quote, seen.odds
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_longtu_bet_assert_insert_open
    AFTER INSERT ON game.longtu_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.longtu_bet_assert_cell_open();

-- Every updated position: its key never changes; while it has no return its stake only GROWS, and only while its round is open; the return
-- is written once, with the stake as it was, and only once the round is settled. BEFORE and without effect of its own (CLAUDE.md §3.3): it
-- reads the round and compares the rows.
CREATE FUNCTION game.longtu_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a longtu position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the longtu position of player % in round % has its return already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.longtu_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND (round_status <> 1 OR NEW.stake <= OLD.stake) THEN
        RAISE EXCEPTION 'the longtu position of player % in round % only grows, while its round is open (stake % to %, status %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake, round_status
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the return of a longtu position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_longtu_round_player_assert_update
    BEFORE UPDATE ON game.longtu_round_player
    FOR EACH ROW EXECUTE FUNCTION game.longtu_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's set result (chỉnh cầu): one pending result per game, laid by its next close (as Tam Hoa's, V790). 🔴 Long Tu's lever can
-- MISS: with three cards up on each side the gap is fixed to within one card each way, so there may be no pair of last cards that gives
-- the side the admin asked for. Then the row stays pending and waits for the next round (contract §8.3).
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.longtu_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    -- Who is to win: 1 blue, 2 red, 3 a draw.
    result           smallint    NOT NULL,
    -- 1 pending (waits for a close it can be laid at) - 2 applied - 3 cancelled (by the admin; a close never cancels one).
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint      REFERENCES game.longtu_round (id),
    applied_at       timestamptz,
    -- How many closes passed it by because no pair of last cards would do it: what the admin page shows as "this round was too lopsided".
    missed           integer     NOT NULL DEFAULT 0,
    CONSTRAINT ck_longtu_result_override_result CHECK (result BETWEEN 1 AND 3),
    CONSTRAINT ck_longtu_result_override_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_longtu_result_override_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_longtu_result_override_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_longtu_result_override_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL)),
    CONSTRAINT ck_longtu_result_override_missed CHECK (missed >= 0)
);

CREATE UNIQUE INDEX uq_longtu_result_override_pending ON game.longtu_result_override (game_id) WHERE status = 1;

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a round's escrow, owned by its game.longtu_round id.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.LongTuRoundEscrow (LedgerSmokeTests compares the two); 84 the lead's (ticket 25, 2026-12-27).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (84, 'long_tu_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's lease row and its switch CLOSED (the lead opens it once the game is merged and deployed: game-switch 612 open).
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (612);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (612, false, now(), 'migration V940', 'Long Tu (Hitclub, Go88) is brought in closed: it opens with game-switch 612 open');

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.longtu_round, game.longtu_round_player, game.longtu_bet TO platform_app;

-- A round is inserted open, with its game, number, schedule, cards, quotes and commitment; only a transition moves it, and only the close
-- writes its shown cards, its result and its source.
GRANT INSERT (game_id, counter, opens_at, closes_at, settles_at, ends_at, drawn_blue, drawn_red, result_key, md5, odds_blue, odds_red)
    ON game.longtu_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at, shown_blue, shown_red, result, result_source) ON game.longtu_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.longtu_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.longtu_round_player TO platform_app;

-- A bet is inserted whole and never changed.
GRANT INSERT (request_id, round_id, player_id, login_id, turn, side, amount, odds) ON game.longtu_bet TO platform_app;

-- The admin host writes (and reads) the pending result; a new row is always pending, the game host stamps it applied or counts a miss.
GRANT SELECT ON game.longtu_result_override TO backoffice_app;
GRANT INSERT (game_id, result, created_by, note) ON game.longtu_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.longtu_result_override TO backoffice_app;
GRANT SELECT ON game.longtu_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at, missed) ON game.longtu_result_override TO platform_app;
