-- Live core lane, live-core-4 (docs/THIET-KE-LIVE.md §5.14): when Sunwin's jackpot pops on a round of Tài Xỉu Live (305) or Xóc Đĩa Live
-- (306), the WHOLE amount Sunwin's round opened with (1955, V388) is shared among those on the popping gates of OUR table — our players
-- and the guests our virtual table showed — by stake; the players' shares are paid in real coins, the guests' only shown. The house pays
-- exactly what is due (the owner's F1, 13/11): one ledger transfer HouseCapital → each player's main account, referenced 34
-- (LiveJackpotPop), keyed live:jackpot:<our round>, BEFORE the round's settlement. No intermediate account: the ledger nets a command's
-- postings per account (LedgerCommand.cs:5-6), so a pass-through account would never show (AK 75 stays in reserve).
--
-- No foreign key to game.live_bet_round: P7b deletes settled rounds (V357), and a pop is kept for ever (reference 34 is never compacted).
-- A pop hangs off the Dealer's round, game.live_round, which is never compacted.

-- Whether our round's pop PAID its players (review of live-core-4, H1): set by the pop's own transaction with a conditional update (the
-- round closed, the lease held, one row — CLAUDE.md rule 18), it holds the round: no freeze, the driver's or the operator's, voids a round
-- whose players were paid a pop on its stakes (the owner's Q-J5 the other way round). A constant default: no rewrite of the table.
ALTER TABLE game.live_bet_round ADD COLUMN jackpot_paid boolean NOT NULL DEFAULT false;

-- V356's assertion of a round's transitions, with one more: the pop's own update (LiveJackpotStore.FenceAsync) — the status unchanged, a
-- closed round (2) or one frozen to void (5, its pop recorded unpaid), nothing else changed but jackpot_paid, which turns true only on a
-- closed round, never back. No other update moves jackpot_paid. The five transitions and their rules are V356's, unchanged.
CREATE OR REPLACE FUNCTION game.live_bet_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.status = OLD.status THEN
        IF NOT (OLD.status IN (2, 5)
                AND (NEW.jackpot_paid = OLD.jackpot_paid OR (OLD.status = 2 AND NOT OLD.jackpot_paid AND NEW.jackpot_paid))
                AND (NEW.game_id, NEW.session_id, NEW.opens_at, NEW.closes_at, NEW.dealer_closes_at, NEW.closed_at, NEW.settled_at,
                     NEW.voided_at, NEW.void_reason, NEW.result_raw, NEW.rake_bp)
                    IS NOT DISTINCT FROM
                    (OLD.game_id, OLD.session_id, OLD.opens_at, OLD.closes_at, OLD.dealer_closes_at, OLD.closed_at, OLD.settled_at,
                     OLD.voided_at, OLD.void_reason, OLD.result_raw, OLD.rake_bp)) THEN
            RAISE EXCEPTION 'live round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
                USING ERRCODE = 'GAM01';
        END IF;

        RETURN NEW;
    END IF;

    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status IN (3, 5))
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'live round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF NEW.jackpot_paid IS DISTINCT FROM OLD.jackpot_paid THEN
        RAISE EXCEPTION 'live round % is marked paid a jackpot pop by its pop alone', OLD.id
            USING ERRCODE = 'GAM02';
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

-- ---------------------------------------------------------------------------------------------------
-- The guests our virtual table showed on each gate as a round of 305/306 closed (the lane says it; Q-J6: a host that cannot say marks
-- the round "not known"). Written by the close itself, while the round is still open in the same transaction, so nothing is written
-- once the Dealer's result can be known; deleted when the round's pop is decided (the shares keep what a pop needs).
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.live_guest_close (
    -- Our round (game.live_bet_round.id).
    round_id   bigint      PRIMARY KEY,
    game_id    smallint    NOT NULL,
    session_id bigint      NOT NULL,
    -- Whether the host knew what it showed; false: no guest's stake is known, a pop of the round pays nothing (Q-J6).
    known      boolean     NOT NULL,
    closed_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT ck_live_guest_close_game CHECK (game_id IN (305, 306)),
    CONSTRAINT uq_live_guest_close_round UNIQUE (game_id, session_id)
);

CREATE TABLE game.live_guest_stake (
    round_id bigint   NOT NULL REFERENCES game.live_guest_close (round_id) ON DELETE CASCADE,
    -- The lane's id of the guest (a crowd name's), and the name the table showed.
    guest_id bigint   NOT NULL,
    name     text     NOT NULL,
    gate     smallint NOT NULL,
    amount   bigint   NOT NULL,
    PRIMARY KEY (round_id, guest_id, gate),
    CONSTRAINT ck_live_guest_stake_guest CHECK (guest_id BETWEEN 0 AND 9007199254740991),
    CONSTRAINT ck_live_guest_stake_name CHECK (length(name) BETWEEN 1 AND 100),
    CONSTRAINT ck_live_guest_stake_gate CHECK (gate BETWEEN 1 AND 999),
    CONSTRAINT ck_live_guest_stake_amount CHECK (amount BETWEEN 1 AND 9007199254740991)
);

-- Both are written only while their round is still open and its close is due — the close's own transaction, which then closes it:
-- once a round is closed, nothing of its guests can be added (the Dealer's jackpot result comes after our close). Assert only.
CREATE FUNCTION game.live_guest_close_assert_at_close() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.live_bet_round AS r
                    WHERE r.id = NEW.round_id AND r.game_id = NEW.game_id AND r.session_id = NEW.session_id
                      AND r.status = 1 AND r.closes_at <= clock_timestamp()) THEN
        RAISE EXCEPTION 'live round %: its guests are written only by its close', NEW.round_id
            USING ERRCODE = 'GAM02';
    END IF;

    -- Known guests only while the Dealer's jackpot and result are not: a late close (after 1962) keeps them "not known" (review, L5b).
    IF NEW.known AND EXISTS (SELECT 1 FROM game.live_round AS l
                              WHERE l.game_id = NEW.game_id AND l.session_id = NEW.session_id
                                AND (l.jackpot_raw IS NOT NULL OR l.result_raw IS NOT NULL)) THEN
        RAISE EXCEPTION 'live round %: the Dealer''s jackpot or result is known, its guests are not taken', NEW.round_id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE FUNCTION game.live_guest_stake_assert_at_close() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.live_bet_round AS r
                    WHERE r.id = NEW.round_id AND r.status = 1 AND r.closes_at <= clock_timestamp()
                      AND NOT EXISTS (SELECT 1 FROM game.live_round AS l
                                       WHERE l.game_id = r.game_id AND l.session_id = r.session_id
                                         AND (l.jackpot_raw IS NOT NULL OR l.result_raw IS NOT NULL))) THEN
        RAISE EXCEPTION 'live round %: its guests are written only by its close, before the Dealer''s jackpot and result', NEW.round_id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_live_guest_close_at_close
    BEFORE INSERT ON game.live_guest_close
    FOR EACH ROW EXECUTE FUNCTION game.live_guest_close_assert_at_close();

CREATE TRIGGER trg_live_guest_stake_at_close
    BEFORE INSERT ON game.live_guest_stake
    FOR EACH ROW EXECUTE FUNCTION game.live_guest_stake_assert_at_close();

-- ---------------------------------------------------------------------------------------------------
-- A pop of Sunwin's jackpot on one of our rounds, decided once, kept for ever, and its shares.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.live_jackpot_pop (
    game_id     integer     NOT NULL,
    session_id  bigint      NOT NULL,
    -- Our round (game.live_bet_round.id): the ledger transfer's reference (34) and key (live:jackpot:<round_id>).
    round_id    bigint      NOT NULL,
    -- The gates the jackpot popped on, by the game's rules on the Dealer's result and jackpot result (copied below).
    gates       smallint[]  NOT NULL,
    result_raw  text        NOT NULL,
    jackpot_raw text        NOT NULL,
    -- The jackpot Sunwin's round opened with (1955); null when it was not known (reason 2).
    jackpot     bigint,
    -- Everyone's stakes on the popped gates, players' and guests'; what a share is reckoned on.
    staked      bigint      NOT NULL DEFAULT 0,
    -- What the players' shares came to — what the house paid in the pop's transfer (0: none).
    paid        bigint      NOT NULL DEFAULT 0,
    -- 0 shared · 1 our round voided (Q-J5) · 2 no jackpot amount at open or at result · 3 the two amounts disagree · 4 the guests'
    -- stakes not known (Q-J6) · 5 nobody on the popped gates · 6 our round's escrow does not hold its stakes (its settlement's brake).
    reason      smallint    NOT NULL,
    decided_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (game_id, session_id),
    CONSTRAINT uq_live_jackpot_pop_round UNIQUE (round_id),
    CONSTRAINT fk_live_jackpot_pop_round FOREIGN KEY (game_id, session_id) REFERENCES game.live_round (game_id, session_id),
    CONSTRAINT ck_live_jackpot_pop_game CHECK (game_id IN (305, 306)),
    CONSTRAINT ck_live_jackpot_pop_gates CHECK (cardinality(gates) BETWEEN 1 AND 16),
    CONSTRAINT ck_live_jackpot_pop_reason CHECK (reason BETWEEN 0 AND 6),
    CONSTRAINT ck_live_jackpot_pop_amounts CHECK (
        (jackpot IS NULL OR jackpot BETWEEN 1 AND 9007199254740991)
        AND staked BETWEEN 0 AND 9007199254740991 AND paid BETWEEN 0 AND 9007199254740991
        -- Shared: an amount, someone staked, at most the amount paid. Not shared: nothing paid.
        AND CASE WHEN reason = 0 THEN jackpot IS NOT NULL AND staked > 0 AND paid <= jackpot ELSE paid = 0 END)
);

CREATE INDEX ix_live_jackpot_pop_recent ON game.live_jackpot_pop (game_id, session_id DESC);

CREATE TABLE game.live_jackpot_share (
    game_id    integer NOT NULL,
    session_id bigint  NOT NULL,
    -- A player (true: identity.player id, paid in coins) or a guest of the virtual table (false: the lane's id, shown only).
    wallet     boolean NOT NULL,
    person_id  bigint  NOT NULL,
    name       text    NOT NULL,
    -- What the person had on the popped gates (all of them: one share however many), and what the share came to.
    stake      bigint  NOT NULL,
    won        bigint  NOT NULL,
    PRIMARY KEY (game_id, session_id, wallet, person_id),
    CONSTRAINT fk_live_jackpot_share_pop FOREIGN KEY (game_id, session_id) REFERENCES game.live_jackpot_pop (game_id, session_id),
    CONSTRAINT ck_live_jackpot_share_name CHECK (length(name) BETWEEN 1 AND 100),
    CONSTRAINT ck_live_jackpot_share_amounts CHECK (stake BETWEEN 1 AND 9007199254740991 AND won BETWEEN 0 AND 9007199254740991)
);

-- A player's own shares (the 1956 of their table, their history).
CREATE INDEX ix_live_jackpot_share_player ON game.live_jackpot_share (person_id, game_id) WHERE wallet;

-- ---------------------------------------------------------------------------------------------------
-- Privileges. The game host's driver writes the guests at close and deletes them when it decides the pop; it writes the pop and its
-- shares once, never changes them. The backoffice reads.
-- ---------------------------------------------------------------------------------------------------

GRANT UPDATE (jackpot_paid) ON game.live_bet_round TO platform_app;
GRANT SELECT, INSERT, DELETE ON game.live_guest_close, game.live_guest_stake TO platform_app;
GRANT SELECT, INSERT ON game.live_jackpot_pop, game.live_jackpot_share TO platform_app;
GRANT SELECT ON game.live_jackpot_pop, game.live_jackpot_share TO backoffice_app;
