-- Card-game intervention (P8, LAB): the deal bias by label and the one-round set hand for the card tables — Tiến Lên,
-- Sâm, Mậu Binh, Liêng, Phỏm (docs/THIET-KE-CAN-THIEP-GAME-BAI.md, approved by the owner 2026-10-28). A legitimate
-- virtual-coin sandbox control (CLAUDE.md, project context): sign-up is closed, the only real player is the owner.
--
-- How it works: the game host draws several candidate deals from the game's own shuffle (crypto RNG) and plays ONE —
-- a pending set hand first, else the game's bias percent (TEST > BOT > VIP > everybody else, by the effective label
-- coalesce(label, kind), V034). Money never moves here: the round chosen holds and settles as any round does.
--
--   game.card_deal_bias      a standing 0–100 dial per card game (0 or no row: never steered). The admin host upserts it.
--   game.card_deal_override  a one-round set hand for (game, player): strongest / weakest / a named hand. At most one
--                            pending per (game, player); the game host stamps it applied (1 -> 2, under that condition)
--                            with the round it steered; the admin cancels a pending one (1 -> 3).
--   game.card_deal_rigging   the journal: one row per steered round, written by the game host after the deal. No foreign
--                            key to game.card_round: the ledger compaction deletes old rounds, the journal stays.
--
-- Lab gate: the host steers nothing while public sign-up is open (IdentityOptions.RegistrationClosed), and the admin host
-- refuses a set hand then. Live-safe (LiveMigration): new tables (two foreign keys to identity.player / game.card_game:
-- a moment's lock on each, given way like every other) and grants — nothing a running round holds.
-- Numbered V093 (after Xóc Đĩa's V090–V092).

CREATE TABLE game.card_deal_bias (
    game_id    smallint    PRIMARY KEY REFERENCES game.card_game (game_id),
    -- The share of the game's deals steered by the seats' labels: 0 never, 100 every deal.
    percent    smallint    NOT NULL,
    updated_by text        NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_card_deal_bias_percent    CHECK (percent BETWEEN 0 AND 100),
    CONSTRAINT ck_card_deal_bias_updated_by CHECK (updated_by ~ '^(admin|worker):[a-z0-9_]{3,32}$')
);

CREATE TABLE game.card_deal_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL REFERENCES game.card_game (game_id),
    player_id        bigint      NOT NULL REFERENCES identity.player (id),
    -- 'strongest' · 'weakest' · 'named:<hand>' (the game's own list: Liêng triple/straight, Mậu Binh natural,
    -- Tiến Lên / Sâm instant_win).
    kind             text        NOT NULL,
    -- 1 pending (waits for the player's next deal at the game) · 2 applied · 3 cancelled.
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint,
    applied_at       timestamptz,
    CONSTRAINT ck_cdo_kind       CHECK (kind ~ '^(strongest|weakest|named:[a-z_]{2,32})$'),
    CONSTRAINT ck_cdo_status     CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_cdo_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_cdo_applied    CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL))
);

-- At most one set hand waits per (game, player): a new one replaces it (the admin host cancels the old one first).
CREATE UNIQUE INDEX uq_card_deal_override_pending ON game.card_deal_override (game_id, player_id) WHERE status = 1;

CREATE TABLE game.card_deal_rigging (
    round_id    bigint      PRIMARY KEY,
    game_id     smallint    NOT NULL,
    -- 1 the bias · 2 a set hand.
    lever       smallint    NOT NULL,
    set_hand_id bigint      REFERENCES game.card_deal_override (id),
    -- 'bias' · 'strongest' · 'weakest' · 'named:<hand>'.
    goal        text        NOT NULL,
    -- How many deals were drawn to choose the one played.
    candidates  integer     NOT NULL,
    -- The goal was met: every pair of ranks the right way round / the player's seat the strongest or the weakest of the
    -- table / the named hand dealt.
    reached     boolean     NOT NULL,
    -- Every seat of the deal: [{"seat", "player", "rank", "strength"}] — strengths only, never a card.
    seats       jsonb       NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_cdr_lever      CHECK (lever IN (1, 2) AND (lever = 2) = (set_hand_id IS NOT NULL)),
    CONSTRAINT ck_cdr_goal       CHECK (goal ~ '^(bias|strongest|weakest|named:[a-z_]{2,32})$'),
    CONSTRAINT ck_cdr_candidates CHECK (candidates >= 1),
    CONSTRAINT ck_cdr_seats      CHECK (jsonb_typeof(seats) = 'array')
);

CREATE INDEX ix_card_deal_rigging_created ON game.card_deal_rigging (created_at DESC);

-- ---------------------------------------------------------------------------------------------------
-- The admin host (backoffice_app): the bias dial (upsert, no DELETE), the set hands (insert, cancel), the journal (read),
-- and what a steered round came to (each seat's net, once settled). No INSERT of status/applied_*: a new set hand is
-- always pending; the game host stamps it applied.
-- ---------------------------------------------------------------------------------------------------
GRANT SELECT ON game.card_deal_bias TO backoffice_app;
GRANT INSERT (game_id, percent, updated_by) ON game.card_deal_bias TO backoffice_app;
GRANT UPDATE (percent, updated_by, updated_at) ON game.card_deal_bias TO backoffice_app;
GRANT SELECT ON game.card_deal_override TO backoffice_app;
GRANT INSERT (game_id, player_id, kind, created_by, note) ON game.card_deal_override TO backoffice_app;
GRANT UPDATE (status) ON game.card_deal_override TO backoffice_app;
GRANT SELECT ON game.card_deal_rigging TO backoffice_app;
GRANT SELECT (id, status) ON game.card_round TO backoffice_app;
GRANT SELECT (round_id, seat, player_id, net) ON game.card_round_seat TO backoffice_app;

-- ---------------------------------------------------------------------------------------------------
-- The game host (platform_app): read the levers, stamp a set hand applied, write the journal.
-- ---------------------------------------------------------------------------------------------------
GRANT SELECT ON game.card_deal_bias, game.card_deal_override, game.card_deal_rigging TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at) ON game.card_deal_override TO platform_app;
GRANT INSERT ON game.card_deal_rigging TO platform_app;
