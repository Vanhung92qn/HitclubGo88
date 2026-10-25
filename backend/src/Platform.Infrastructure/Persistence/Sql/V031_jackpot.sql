-- The jackpot core ("hũ", docs/THIET-KE-HU.md model A — the owner's design of 2026-10-17; Bầu Cua 16 and 12 on it since
-- 2026-10-18, Xóc Đĩa Tứ Linh to follow): one pool a game, an operator's asks that a round pop it, and who a pop was
-- shared to. Built from server-39's Tứ Linh draft, as one core for every game (the owner's "khung chung"). On main since
-- 2026-10-22 by the owner's order (the lead had kept model A off main, 2026-10-18); its number V031 kept, its stamp sorting
-- before V035/V036's, which a live database may have applied already: the migrator applies the pending set. A game's own
-- migration adds its pool row and anything of its rounds.
--
-- 🔴 LAB ONLY (THIET-KE-HU §8). The pool is a number shown beside a game, NOT money: no ledger account, no transaction, the
-- house's money and the reconciliation untouched. It never pops by itself: only when an operator asks it of a round, only
-- in a round no account with a wallet bet in (any stake cancels the ask — the strict gate, §4), and only to the virtual
-- table's names (kind 3), recorded here and nowhere else. The game hosts show and pop it only while public sign-up is
-- closed (Identity:RegistrationOpen false), and the worker's create-account refuses while one is on.
--
--   game.jackpot_pool    one row a game: what it shows now, its seed, what a round adds, its cap, the newest round in.
--   game.jackpot_pop     an operator's ask that a round pop the pool on a gate, and what came of it: popped — the history
--                        a game shows, with the round's result as the game laid it — or cancelled, with the reason the
--                        operator is told (the audit).
--   game.jackpot_share   who a popped pool was shared to: names of the crowd, never a player with a wallet.
--
-- No foreign key to any round: rounds leave with the ledger's compaction (P7b), a jackpot's history stays.
CREATE TABLE game.jackpot_pool (
    game_id           smallint    PRIMARY KEY,
    amount            bigint      NOT NULL,
    seed              bigint      NOT NULL,
    -- What a round adds, in ten-thousandths of all the money staked on its table: its players' and its virtual table's.
    contribution_bps  integer     NOT NULL,
    -- Where a round stops adding; none: no cap. A cap lowered under the amount stops the growth, it takes nothing away.
    cap               bigint,
    -- The newest round counted in: a round adds once, in the transaction that closes its betting.
    last_round_id     bigint      NOT NULL DEFAULT 0,
    updated_at        timestamptz NOT NULL,
    CONSTRAINT ck_jackpot_pool_seed CHECK (seed > 0),
    -- The client counts in JavaScript numbers: never past 2^53 - 1 (a round's close stops adding there).
    CONSTRAINT ck_jackpot_pool_amount CHECK (amount >= seed AND amount <= 9007199254740991),
    CONSTRAINT ck_jackpot_pool_cap CHECK (cap IS NULL OR cap BETWEEN seed AND 9007199254740991),
    CONSTRAINT ck_jackpot_pool_contribution CHECK (contribution_bps BETWEEN 0 AND 10000)
);

CREATE TABLE game.jackpot_pop (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id     smallint    NOT NULL REFERENCES game.jackpot_pool (game_id),
    -- The round it was asked of — the game's round open when it was asked — and the number players see.
    round_id    bigint      NOT NULL,
    gn          bigint      NOT NULL,
    -- The gate (eid) asked to pop.
    gate        smallint    NOT NULL,
    asked_at    timestamptz NOT NULL,
    asked_by    text        NOT NULL,
    note        text,
    -- 1 asked (the round's close decides) · 2 popped · 3 cancelled.
    status      smallint    NOT NULL,
    decided_at  timestamptz,
    -- Why it was cancelled, in the words the operator is told.
    reason      text,
    -- What popped: the pool at the round's close, the round's own part in it.
    amount      bigint,
    -- The round's result as the game laid it for the gate (Bầu Cua Lộc Thú: 3 dice and 2 reels; classic: 3 dice): what the
    -- history shows without asking the game.
    results     smallint[],
    CONSTRAINT ck_jackpot_pop_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_jackpot_pop_decided CHECK ((status = 1) = (decided_at IS NULL)),
    CONSTRAINT ck_jackpot_pop_amount CHECK ((status = 2) = (amount IS NOT NULL) AND (amount IS NULL OR amount > 0)),
    CONSTRAINT ck_jackpot_pop_results CHECK ((status = 2) = (results IS NOT NULL) AND (results IS NULL OR cardinality(results) BETWEEN 1 AND 8)),
    CONSTRAINT ck_jackpot_pop_reason CHECK ((status = 3) = (reason IS NOT NULL)),
    CONSTRAINT ck_jackpot_pop_gate CHECK (gate BETWEEN 0 AND 31),
    CONSTRAINT ck_jackpot_pop_asked_by CHECK (length(btrim(asked_by)) BETWEEN 1 AND 100),
    CONSTRAINT ck_jackpot_pop_note CHECK (note IS NULL OR length(note) <= 500)
);

-- One ask a round that stands — asked or popped: a second ask of the same round is refused; the cancelled ones are kept.
CREATE UNIQUE INDEX ux_jackpot_pop_round ON game.jackpot_pop (game_id, round_id) WHERE status IN (1, 2);

-- The history a game shows, newest first.
CREATE INDEX ix_jackpot_pop_popped ON game.jackpot_pop (game_id, id DESC) WHERE status = 2;

CREATE TABLE game.jackpot_share (
    pop_id        bigint NOT NULL REFERENCES game.jackpot_pop (id),
    -- A name of the crowd (a player of kind 3, no wallet): its id and its display name as the round showed it.
    player_id     bigint NOT NULL,
    display_name  text   NOT NULL,
    -- Its stake on the popped gate, and its share: stake ÷ the gate's total × the pool — the shares add up to the pool.
    stake         bigint NOT NULL,
    won           bigint NOT NULL,
    PRIMARY KEY (pop_id, player_id),
    CONSTRAINT ck_jackpot_share_stake CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_jackpot_share_won CHECK (won BETWEEN 0 AND 9007199254740991)
);

-- The runtime role: the game hosts add rounds in and decide asks, the worker's command asks, the api reads. A game's row
-- is added by its migration, never by the runtime; a pop and its shares are never deleted.
GRANT SELECT ON game.jackpot_pool, game.jackpot_pop, game.jackpot_share TO platform_app;
GRANT UPDATE (amount, last_round_id, updated_at) ON game.jackpot_pool TO platform_app;
GRANT INSERT (game_id, round_id, gn, gate, asked_at, asked_by, note, status, decided_at, reason) ON game.jackpot_pop TO platform_app;
GRANT UPDATE (status, decided_at, reason, amount, results) ON game.jackpot_pop TO platform_app;
GRANT INSERT ON game.jackpot_share TO platform_app;
