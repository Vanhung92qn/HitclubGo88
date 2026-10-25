-- Per-game admin "auto thua" (standing result control, P8 level 2). docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2.
-- The owner's admin panel turns a per-game toggle on; the game host reads it INSIDE the round's close transaction
-- (TaiXiuRoundStore.CloseAsync) and — while sign-up is closed and no one-shot set-result waits — forces the result onto
-- the side/gate holding the LEAST player money, so whoever bet big loses. A legitimate virtual-coin sandbox control
-- (CLAUDE.md, project context): sign-up is closed, the only real player is the owner.
--
-- Safety:
--   * Money never moves here: the toggle only steers which result a close resolves against; settlement still pays exactly
--     the stored outcome, and the round's escrow still ends at zero (V006).
--   * Fail-closed is "do NOT force": the host reads this table in the close transaction and, on any trouble or no row,
--     keeps the cryptographic roll (the brake never forces a loss on uncertainty, CLAUDE.md rule 16).
--   * Lab gate: the host applies it only while public sign-up is explicitly closed (TaiXiuRoundStore.CloseAsync), as set-result.
--   * backoffice_app (the admin host) reads and upserts the toggle and audits every change; platform_app (the game host)
--     only reads it.
--
-- Live-safe (LiveMigration): a brand-new table and grants — nothing touches a table or takes a lock the running game
-- needs. Numbered V044 (V037 set-result, V042 drop-marketing, V043 relax-block).

CREATE TABLE game.result_control (
    game_id    smallint    PRIMARY KEY,
    -- true: the next closes force the least-money result (auto thua); false (and the default when no row exists): the
    -- cryptographic roll stands.
    auto_lose  boolean     NOT NULL DEFAULT false,
    -- Who last changed it: 'admin:<username>' ('worker:<name>' allowed for parity), the shape game.game_switch.changed_by uses.
    updated_by text        NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_result_control_updated_by CHECK (updated_by ~ '^(admin|worker):[a-z0-9_]{3,32}$')
);

-- The admin host (backoffice_app): read the toggle and upsert it — INSERT the first time, UPDATE after (ON CONFLICT). No
-- DELETE: a game's row stays and auto_lose toggles. No INSERT of updated_at (the column default stamps a new row).
GRANT SELECT ON game.result_control TO backoffice_app;
GRANT INSERT (game_id, auto_lose, updated_by) ON game.result_control TO backoffice_app;
GRANT UPDATE (auto_lose, updated_by, updated_at) ON game.result_control TO backoffice_app;

-- The game host (platform_app): read the toggle in the close transaction.
GRANT SELECT ON game.result_control TO platform_app;
