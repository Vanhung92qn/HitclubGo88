-- Tài Xỉu (gid 100) set-result gate, V041 — the owner's declared TEST accounts no longer block a set. The lab is NOT a
-- single-account sandbox: there are kind-1 accounts besides the owner's, and those must still be protected from a forced
-- result. So the gate now blocks only a "blocking stake": a real user (kind = 1) that is NOT one of the owner's declared
-- TEST accounts (effective label 6, set and audited through the admin's player.label.set). The owner marks their own test
-- accounts TEST and may set results on rounds only those (and bots/marketing/crowd) bet on; every other kind-1 account —
-- USER or unlabelled — still blocks.
--
-- One shared definition, used identically at both ends (as the strict gate was): the command-time SECURITY DEFINER gate the
-- admin asks before writing an override, and the close-time check the game host makes before applying one. The lab gate
-- (set-result on only while sign-up is closed) stays in front of everything, unchanged.
--
-- Live-safe (LiveMigration): CREATE OR REPLACE of two functions and their grants — nothing touches a table or takes a lock
-- the running game needs. Numbered V041 (V039 stays reserved for phase 4, V040 is the board read).

-- The shared predicate: does round p_round_id carry a stake that blocks a forced result? SECURITY INVOKER — runs with the
-- caller's own rights: the game host (platform_app) in the close transaction, and the owner of the SECURITY DEFINER gate
-- below (which owns the game and identity tables). backoffice_app never calls this directly — it asks the gate — so it
-- stays off the round and bet tables (BackofficeSchemaTests).
CREATE OR REPLACE FUNCTION game.round_has_blocking_stake(p_round_id bigint)
    RETURNS boolean
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
          FROM game.round_player AS rp
          JOIN identity.player   AS p ON p.id = rp.player_id
         WHERE rp.round_id = p_round_id
           AND p.kind = 1                       -- a real user
           AND COALESCE(p.label, p.kind) <> 6   -- but NOT one of the owner's declared TEST accounts (effective label 6)
    );
$$;

REVOKE ALL ON FUNCTION game.round_has_blocking_stake(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.round_has_blocking_stake(bigint) TO platform_app;

-- The command-time gate (same name, same EXECUTE grant to backoffice_app as V037): a blocking stake on the game's OPEN
-- round. It now delegates the per-round test to the shared predicate, so the command-time and close-time checks can never
-- drift apart.
CREATE OR REPLACE FUNCTION game.live_round_has_real_bettor(p_game_id smallint)
    RETURNS boolean
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
          FROM game.round AS r
         WHERE r.game_id = p_game_id
           AND r.status = 1                        -- the open round the next close (and any waiting override) lands on
           AND game.round_has_blocking_stake(r.id)
    );
$$;

REVOKE ALL ON FUNCTION game.live_round_has_real_bettor(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.live_round_has_real_bettor(smallint) TO backoffice_app;
