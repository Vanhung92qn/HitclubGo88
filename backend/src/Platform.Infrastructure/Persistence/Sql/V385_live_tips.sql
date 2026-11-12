-- Live core lane, live-core-3 (docs/THIET-KE-LIVE.md §5.13; the owner's decision of 2026-11-13, through the lead): a player's tip to a
-- live table's dealer, in real coins, to the house. ONE ledger transaction a tip: the player's main account pays the live tips account
-- (kind 74, the house's, one account for the nine games), referenced as a live tip (33) by its game.live_tip id. A standalone
-- transaction, like a safe move: never compacted (docs/THIET-KE-P7B.md).
--
-- Live: a new table, a new account kind and its one account.

CREATE TABLE game.live_tip (
    -- Taken from its sequence before the transaction: the ledger reference's id, stated up front.
    id                bigint      PRIMARY KEY,
    -- The host's own, one a frame (the pages send no id of theirs): the ledger's idempotency key is made from it.
    request_id        uuid        NOT NULL,
    game_id           smallint    NOT NULL,
    player_id         bigint      NOT NULL REFERENCES identity.player (id),
    -- The login that tipped (no foreign key: ended logins are deleted by housekeeping, tips never are).
    login_id          bigint      NOT NULL,
    amount            bigint      NOT NULL,
    -- The Dealer round the table showed and its dealer, as the host last read them: what the pages show of a tip ("đã tip <dealer>"),
    -- nothing of its money.
    dealer_session_id bigint,
    dealer_name       text,
    -- When the tip's transaction began: the business day it counts in.
    tipped_at         timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_live_tip_request UNIQUE (request_id),
    -- The nine live games (V356's): no other game's switch opens a tip (review of live-core-3, L6).
    CONSTRAINT ck_live_tip_game CHECK (game_id IN (305, 306, 320, 321, 322, 323, 324, 327, 329)),
    -- At most 20,000,000 a tip, the largest gift of any live page (the owner, 2026-11-13): a brake — each lane checks its page's gifts.
    CONSTRAINT ck_live_tip_amount CHECK (amount BETWEEN 1 AND 20000000),
    CONSTRAINT ck_live_tip_dealer_name CHECK (char_length(dealer_name) <= 100)
);

CREATE SEQUENCE game.live_tip_id_seq AS bigint OWNED BY game.live_tip.id;

-- A game's tips by time: the top tippers of a business day.
CREATE INDEX ix_live_tip_game_time ON game.live_tip (game_id, tipped_at);

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: the live tips account — the house's, never below zero, one for the nine games.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.LiveTips (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (74, 'live_tips', false, true);

-- Its one account takes a singleton's id (8e15 + kind code, as V002's): locked LAST, after the tipper's main account, and never chosen
-- by the runtime role.
INSERT INTO ledger.account (id, kind, allow_negative, singleton, owner_id) OVERRIDING SYSTEM VALUE VALUES
    (8000000000000074, 74, false, true, NULL);

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: a tip is inserted once, in its transaction, and never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.live_tip TO platform_app;
GRANT USAGE ON SEQUENCE game.live_tip_id_seq TO platform_app;
GRANT INSERT (id, request_id, game_id, player_id, login_id, amount, dealer_session_id, dealer_name) ON game.live_tip TO platform_app;
