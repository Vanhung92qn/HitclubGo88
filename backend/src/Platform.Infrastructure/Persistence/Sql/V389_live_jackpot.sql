-- Live core lane, live-core-4 (docs/THIET-KE-LIVE.md §5.14): when Sunwin's jackpot pops on a round of Tài Xỉu Live (305) or Xóc Đĩa Live
-- (306), the WHOLE amount Sunwin's round opened with (1955, V388) is shared among those on the popping gates of OUR table — our players
-- and the guests our virtual table showed — by stake; the players' shares are paid in real coins, the guests' only shown. The house pays
-- exactly what is due (the owner's F1, 13/11): one ledger transfer HouseCapital → each player's main account, referenced 34
-- (LiveJackpotPop), keyed live:jackpot:<our round>, BEFORE the round's settlement. No intermediate account: the ledger nets a command's
-- postings per account (LedgerCommand.cs:5-6), so a pass-through account would never show (AK 75 stays in reserve).
--
-- No foreign key to game.live_bet_round: P7b deletes settled rounds (V357), and a pop is kept for ever (reference 34 is never compacted).
-- A pop hangs off the Dealer's round, game.live_round, which is never compacted.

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
    CONSTRAINT ck_live_guest_stake_guest CHECK (guest_id >= 0),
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

    RETURN NEW;
END
$$;

CREATE FUNCTION game.live_guest_stake_assert_at_close() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.live_bet_round AS r
                    WHERE r.id = NEW.round_id AND r.status = 1 AND r.closes_at <= clock_timestamp()) THEN
        RAISE EXCEPTION 'live round %: its guests are written only by its close', NEW.round_id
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
    -- stakes not known (Q-J6) · 5 nobody on the popped gates.
    reason      smallint    NOT NULL,
    decided_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (game_id, session_id),
    CONSTRAINT uq_live_jackpot_pop_round UNIQUE (round_id),
    CONSTRAINT fk_live_jackpot_pop_round FOREIGN KEY (game_id, session_id) REFERENCES game.live_round (game_id, session_id),
    CONSTRAINT ck_live_jackpot_pop_game CHECK (game_id IN (305, 306)),
    CONSTRAINT ck_live_jackpot_pop_gates CHECK (cardinality(gates) BETWEEN 1 AND 16),
    CONSTRAINT ck_live_jackpot_pop_reason CHECK (reason BETWEEN 0 AND 5),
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

GRANT SELECT, INSERT, DELETE ON game.live_guest_close, game.live_guest_stake TO platform_app;
GRANT SELECT, INSERT ON game.live_jackpot_pop, game.live_jackpot_share TO platform_app;
GRANT SELECT ON game.live_jackpot_pop, game.live_jackpot_share TO backoffice_app;
