-- Tài Xỉu MD5 (2100), the house-banked Tài Xỉu of the gen-B clients (Go88, Hitclub: their gid 101; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md):
-- the canonical id the lead registered (docs/cong/README.md §5), step M1 of the lane's plan (approved by the lead, 2026-12-14: rounds on the
-- family's tables, a fund of the house's own, the reserve held in the round's escrow). V581: the lane's number from the lead; its stamp
-- (20261214053000, from the lead's spare block) sorts after V588's (20261214041000): Live gen-B's V587 and V588 reached main first.
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals (CLAUDE.md §9). While the game is closed nothing writes a row of
-- it: no host drives it yet (its gen-B wire and its driver come with step M3), and the opening's INSERT asks the switch in the same
-- statement.
--
-- What it brings:
--   * The game's lease row and its switch, CLOSED.
--   * game.taixiu_md5_round, the commitment of each round (one row a round of 2100, written in the transaction that opens it): the dice
--     and the secret key drawn at the open, and the md5 the client is shown before the bets — CHECKED against them, so the database
--     itself holds the md5 to the string it was made from (Games.TaiXiu.Md5.Md5Commitment: "#" + sid + "{d1-d2-d3}" + key, the md5 of its
--     UTF-8 bytes, lowercase hex). The dice and key of a round still taking bets are its result: no role but the runtime reads them.
--     Beside them the round's book, kept by its bet batches: what each side's winners would take (the sum of the settlement's own
--     ⌊1.98 × stake⌋ of each bet) and the reserve its escrow holds above the stakes, max(0, max(R_tài, R_xỉu) − S).
--   * Account kind 75, house_fund: a house-banked game's fund, never below zero (ck_account_balance_non_negative on a kind that does not
--     allow it, and ck_account_kind_negative_is_singleton: a kind that is not a singleton cannot), one account a game (owner = the
--     game's canonical id; uq_account_owner). 2100's account is opened here: the runtime never opens a fund.
--   * game.house_fund: which games are house-banked, and their fund's account. The round store reads its fund from here and stops when
--     it finds none; the reconciliation knows the house-banked games' rounds from here.
--   * game.house_fund_move: the moves between the house's capital (31) and a fund, the only way in or out of a fund but its own rounds.
--     Carried out by the worker (HouseFundStore), one ledger transaction each, referenced as kind 37 by its id. Written by the admin
--     (step M4); nothing writes one yet. The fund starts at 0: every bet that would need the house to hold more is refused until a move
--     fills it (the owner's C1: 10,000,000,000, loaded through the admin).
--
-- No new escrow or reference kind for the rounds: they are the family's (20, round_escrow; 2, game round). ledger.compact_rounds learns
-- the commitment table below (P7b), in a commit of its own (the lane's condition (k)).
--
-- Live-safe: new tables, a kind and an account, a lease and a switch row. The commitment's foreign key into game.round takes that
-- table's SHARE ROW EXCLUSIVE lock for the instant of its creation, under the migrator's lock timeout (LiveMigration).

INSERT INTO game.lease (game_id) VALUES (2100);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2100, false, now(), 'migration V581', 'Tai Xiu MD5, for the gen-B portals, is brought in closed: it opens with game-switch 2100 open');

-- ---------------------------------------------------------------------------------------------------------------------
-- The commitment of each round
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.taixiu_md5_round (
    -- The round (game.round.id): one commitment a round, written in the transaction that opens it.
    round_id    bigint      PRIMARY KEY REFERENCES game.round (id),
    -- Copied from the round by the INSERT that writes the row (INSERT … SELECT FROM game.round), for the md5's CHECK: the session is the
    -- string's head. The reconciliation holds them to the round's own.
    game_id     smallint    NOT NULL,
    sid         bigint      NOT NULL,
    -- The dice drawn at the open: the result unless an admin lever steers it at the close (game.round's dice are the ones shown).
    die1        smallint    NOT NULL,
    die2        smallint    NOT NULL,
    die3        smallint    NOT NULL,
    -- The secret tail of the string, drawn at the open by a cryptographic source: what keeps the dice secret until the result.
    key         text        NOT NULL,
    -- What the client is shown before the bets.
    md5         text        NOT NULL,
    -- The most of a bet, and of a player's bets in the round, copied from the host's settings at the open.
    bet_cap     bigint      NOT NULL,
    round_cap   bigint      NOT NULL,
    -- The round's book, kept by its bet batches in their transaction.
    return_tai  bigint      NOT NULL DEFAULT 0,
    return_xiu  bigint      NOT NULL DEFAULT 0,
    reserve     bigint      NOT NULL DEFAULT 0,
    CONSTRAINT uq_taixiu_md5_round_sid UNIQUE (game_id, sid),
    CONSTRAINT ck_taixiu_md5_round_sid CHECK (sid >= 1),
    CONSTRAINT ck_taixiu_md5_round_faces CHECK (die1 BETWEEN 1 AND 6 AND die2 BETWEEN 1 AND 6 AND die3 BETWEEN 1 AND 6),
    -- Md5Commitment.KeyLength characters of Md5Commitment.KeyAlphabet: no brace, so the client's pattern finds one dice group.
    CONSTRAINT ck_taixiu_md5_round_key CHECK (key ~ '^[0-9A-Za-z]{32}$'),
    -- The md5 IS the string's: what the client is shown can only be the md5 of the dice and key stored with it.
    CONSTRAINT ck_taixiu_md5_round_md5 CHECK (
        md5 = md5('#' || sid::text || '{' || die1::text || '-' || die2::text || '-' || die3::text || '}' || key)),
    CONSTRAINT ck_taixiu_md5_round_caps CHECK (bet_cap BETWEEN 1 AND round_cap AND round_cap <= 9007199254740991),
    CONSTRAINT ck_taixiu_md5_round_book CHECK (
        return_tai BETWEEN 0 AND 9007199254740991 AND return_xiu BETWEEN 0 AND 9007199254740991 AND reserve BETWEEN 0 AND 9007199254740991)
);

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: the house funds
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.HouseFund (LedgerSmokeTests compares the two). Not a singleton, so never allowed below zero.
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (75, 'house_fund', false, false);

-- Which games are house-banked, and their fund's account.
CREATE TABLE game.house_fund (
    game_id     smallint    PRIMARY KEY REFERENCES game.game_switch (game_id),
    account_id  bigint      NOT NULL REFERENCES ledger.account (id),
    CONSTRAINT uq_house_fund_account UNIQUE (account_id)
);

-- 2100's fund: an account of kind 75 owned by the game's canonical id, from the identity sequence like any owned account.
WITH fund AS (
    INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id)
    VALUES (75, false, false, 2100)
    RETURNING id)
INSERT INTO game.house_fund (game_id, account_id)
SELECT 2100, fund.id FROM fund;

-- A move between the house's capital and a fund: + fills the fund, − empties it.
CREATE TABLE game.house_fund_move (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id       smallint    NOT NULL REFERENCES game.house_fund (game_id),
    amount        bigint      NOT NULL,
    -- Who asked and why: 'admin:<username>' as the other levers write it.
    requested_by  text        NOT NULL,
    note          text        NOT NULL,
    requested_at  timestamptz NOT NULL DEFAULT now(),
    -- 0 waiting · 1 done (the coins moved, in the transaction that wrote it) · 2 refused (nothing moved) · 3 stuck (an operator looks).
    status        smallint    NOT NULL DEFAULT 0,
    -- Done: the fund's balance after the move. Refused or stuck: why.
    fund_after    bigint,
    answer        text,
    done_at       timestamptz,
    CONSTRAINT ck_house_fund_move_amount CHECK (amount <> 0 AND amount BETWEEN -9007199254740991 AND 9007199254740991),
    CONSTRAINT ck_house_fund_move_requested_by CHECK (requested_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_house_fund_move_note CHECK (length(btrim(note)) BETWEEN 1 AND 500),
    CONSTRAINT ck_house_fund_move_status CHECK (status IN (0, 1, 2, 3)),
    CONSTRAINT ck_house_fund_move_done CHECK ((status = 0) = (done_at IS NULL)),
    CONSTRAINT ck_house_fund_move_after CHECK ((status = 1) = (fund_after IS NOT NULL) AND (fund_after IS NULL OR fund_after BETWEEN 0 AND 9007199254740991)),
    CONSTRAINT ck_house_fund_move_answer CHECK ((status IN (2, 3)) = (answer IS NOT NULL) AND (answer IS NULL OR length(answer) <= 500))
);

-- The worker's pass: the moves still waiting, oldest first.
CREATE INDEX ix_house_fund_move_waiting ON game.house_fund_move (id) WHERE status = 0;

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role
-- ---------------------------------------------------------------------------------------------------------------------

-- A commitment is written whole once, with its round; afterwards only the book moves. The dice, the key, the md5, the session and the
-- caps can never be rewritten by the runtime: no UPDATE on them, and no DELETE (a round's rows go only with P7b's compaction).
GRANT SELECT ON game.taixiu_md5_round TO platform_app;
GRANT INSERT (round_id, game_id, sid, die1, die2, die3, key, md5, bet_cap, round_cap) ON game.taixiu_md5_round TO platform_app;
GRANT UPDATE (return_tai, return_xiu, reserve) ON game.taixiu_md5_round TO platform_app;

GRANT SELECT ON game.house_fund TO platform_app;

-- The worker carries a move out: answered once, by a conditional update in the move's own ledger transaction (or alone, when refused).
GRANT SELECT ON game.house_fund_move TO platform_app;
GRANT UPDATE (status, fund_after, answer, done_at) ON game.house_fund_move TO platform_app;
