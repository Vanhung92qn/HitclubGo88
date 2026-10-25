-- Tài Xỉu (gid 100) ADMIN set-result (chỉnh cầu, P8 level 2). The owner's admin panel may pre-set the dice of the next
-- round to close: a pending override row the game host consumes INSIDE the close transaction (TaiXiuRoundStore.CloseAsync),
-- after it has claimed the round and before it resolves it — the crypto roll stays the fallback when no override waits.
-- A legitimate virtual-coin sandbox control (CLAUDE.md, project context): sign-up is closed, the only real player is the owner.
--
-- Safety:
--   * STRICT real-bettor gate at BOTH ends: at command time (the admin SET asks game.live_round_has_real_bettor) and at the
--     round lock (the host re-checks the just-frozen positions before applying — a bet placed at the last second does not
--     slip through). A set is refused while a real player (kind = 1) holds a position on the live round.
--   * The dice are forced HERE (a stored row the close reads), never through the RNG: Games.TaiXiu/Dice.cs's die source
--     takes no argument that could choose a result, and keeps that property.
--   * backoffice_app (the admin host) still cannot read the round or bet tables (BackofficeSchemaTests pins it off
--     game.round). The command-time gate is a NARROW SECURITY DEFINER function it may only EXECUTE; the override row it
--     writes with plain column grants, as it toggles a game switch (V036). The game host (platform_app) consumes the row.
--   * Money never moves here. Settlement still pays exactly the outcome stored when the round closed (V006).
--
-- NOT built here: the lab-gate (feature on only while sign-up is closed) and the create-account owner guard are the shared
-- JackpotSwitch / --owner-account that arrive with the jackpot branches; set-result calls into them after that rebase.
--
-- Live-safe (LiveMigration): a new table, a new function, and grants — nothing touches an existing table or takes a lock
-- the running game needs. Numbered V037 (V031-V033 jackpot branches, V034 labels, V035 lobby, V036 game switch).

-- ---------------------------------------------------------------------------------------------------
-- The pending / applied overrides. At most one waits per game (the partial unique index).
-- ---------------------------------------------------------------------------------------------------
CREATE TABLE game.taixiu_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    die1             smallint    NOT NULL,
    die2             smallint    NOT NULL,
    die3             smallint    NOT NULL,
    -- 1 pending (waits for the next close) · 2 applied · 3 cancelled.
    status           smallint    NOT NULL DEFAULT 1,
    -- Who set it: 'admin:<username>', the same shape as game.game_switch.changed_by ('worker:<name>' allowed for parity).
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    -- Stamped by the host when it applies the override, in the close transaction.
    applied_round_id bigint,
    applied_at       timestamptz,
    CONSTRAINT ck_tro_faces CHECK (die1 BETWEEN 1 AND 6 AND die2 BETWEEN 1 AND 6 AND die3 BETWEEN 1 AND 6),
    CONSTRAINT ck_tro_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_tro_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    -- Applied <=> the round it hit and the instant are stamped; pending and cancelled leave them null.
    CONSTRAINT ck_tro_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL))
);

-- At most one override waits per game: a new SET replaces the old (cancel then insert), never two pending at once.
CREATE UNIQUE INDEX uq_taixiu_result_override_pending ON game.taixiu_result_override (game_id) WHERE status = 1;

-- The host's own read: the pending override for a game it is about to close.
CREATE INDEX ix_taixiu_result_override_game ON game.taixiu_result_override (game_id, status);

-- ---------------------------------------------------------------------------------------------------
-- The command-time real-bettor gate. A NARROW reader the admin host may EXECUTE without any grant on the round or bet
-- tables (it stays off them, BackofficeSchemaTests). SECURITY DEFINER: it runs as the owner (which owns game + identity),
-- with a locked-down search_path so only schema-qualified names resolve. Best-effort (the lock-time check in CloseAsync is
-- the authoritative one); true when a real player (kind = 1) holds a position on the game's live (open) round.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.live_round_has_real_bettor(p_game_id smallint)
    RETURNS boolean
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
          FROM game.round AS r
          JOIN game.round_player AS rp ON rp.round_id = r.id
          JOIN identity.player   AS p  ON p.id = rp.player_id
         WHERE r.game_id = p_game_id
           AND r.status = 1   -- the open round: the one the next close (and any waiting override) will land on
           AND p.kind = 1     -- a real player, not a bot / crowd / marketing / test account
    );
$$;

-- A SECURITY DEFINER function is EXECUTE-to-PUBLIC by default; close that and grant only the admin role.
REVOKE ALL ON FUNCTION game.live_round_has_real_bettor(smallint) FROM PUBLIC;

-- ---------------------------------------------------------------------------------------------------
-- Privileges.
-- ---------------------------------------------------------------------------------------------------
-- The admin host (backoffice_app): list, create and cancel an override, and ASK the gate — but never read the round or
-- bet tables directly (the gate is the only door). No INSERT of status/id/created_at/applied_* — a new row is always
-- pending (the column default), and only the host stamps the applied columns.
GRANT SELECT ON game.taixiu_result_override TO backoffice_app;
GRANT INSERT (game_id, die1, die2, die3, created_by, note) ON game.taixiu_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.taixiu_result_override TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.live_round_has_real_bettor(smallint) TO backoffice_app;

-- The game host (platform_app): read the pending override and mark it applied, in the close transaction.
GRANT SELECT ON game.taixiu_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at) ON game.taixiu_result_override TO platform_app;
