-- Tài Xỉu (gid 100) set-result, V043 — the real-bettor block is RETIRED in the lab (owner, 2026-10-26). While public
-- sign-up is CLOSED, every kind-1 account is the owner's own (admingame..), so no stake blocks a forced result: the owner
-- sets results even on a round their own play is betting on (docs/TINH-NANG-CHO-PHEP.md — a sandbox of virtual coins, where
-- admin is the only player). The OUTER gate is unchanged and is the real guard: set-result is reachable only while sign-up
-- is closed (GameResultAdmin.SetAsync and TaiXiuRoundStore.CloseAsync both check IdentityOptions.RegistrationClosed first).
-- If sign-up ever opens (real players could watch), set-result turns off there, so this predicate is never reached then.
--
-- round_has_blocking_stake is the shared leaf called identically by the command-time gate (game.live_round_has_real_bettor,
-- which the admin asks) and the close-time check (TaiXiuRoundStore.CloseAsync, before it applies a pending override).
-- Making it constant false relaxes BOTH at once; name, signature and grants are otherwise unchanged from V041.
--
-- Live-safe (LiveMigration): CREATE OR REPLACE of one function and its grant — no table, no lock the running game holds.
-- Numbered V043 (V039 stays reserved for phase 4).

CREATE OR REPLACE FUNCTION game.round_has_blocking_stake(p_round_id bigint)
    RETURNS boolean
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    -- Lab: while set-result is reachable, sign-up is closed, so every kind-1 account is the owner's — nothing blocks.
    SELECT false;
$$;

REVOKE ALL ON FUNCTION game.round_has_blocking_stake(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.round_has_blocking_stake(bigint) TO platform_app;
