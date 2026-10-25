-- Bot names (P7, 2026-10-13): the owner approved names for the bots that read like real players' (Platform.Infrastructure/
-- Identity/BotNames.cs) — given at creation, and given once to the bots that already exist (worker command rename-bots),
-- whose names were all one formula: two syllables and two or three random digits.
--
-- A player's names otherwise never change: the runtime role still cannot UPDATE identity.player's names
-- (IdentitySchemaTests). It may only EXECUTE identity.rename_bot, a SECURITY DEFINER function that renames a BOT and
-- nothing else:
--   * only a player of kind 2 (bot, V003): a person's names are theirs and never change behind them. Any other id is
--     left as it is and answered false                                                                  (WHERE kind = 2)
--   * the names obey the same rules as a sign-up's, because the table's own constraints apply to this UPDATE as to any:
--     a malformed name raises check_violation, a taken one unique_violation naming uq_player_username or
--     uq_player_display_name — what the caller tells apart, as sign-up does                        (V003 constraints)
-- The function belongs to a NOLOGIN role of its own that may read a player's id and kind and write its two names, and
-- nothing else — as V015's outbox_pruner and V016's ledger_compactor; never to the role that runs migrations.
--
-- V011 says a username never changes; a bot's now may. Its rule still holds: ck_player_test_account_is_harness is checked
-- on every UPDATE, so no test-account mark can sit on a name outside the harness's (e2e + 9 digits), and nothing finds a
-- bot by its name — logins, tokens, chat lines and bets name the player's id; persona and roaming hash the id.
--
-- Live: a role, column grants on identity.player and a function. A grant waits for no row; a lock it cannot have it gives
-- way to and is tried again, as any migration here (LiveMigration).

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'bot_renamer') THEN
        CREATE ROLE bot_renamer;
    END IF;

    -- A member of bot_renamer could rename any bot; bot_renamer a member of anything could do more than this file says.
    -- Refused loudly, never revoked silently (as V002 does for its roles).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'bot_renamer'::regrole OR m.roleid = 'bot_renamer'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'bot_renamer must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE bot_renamer NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

GRANT USAGE ON SCHEMA identity TO bot_renamer;
GRANT SELECT (id, kind), UPDATE (username, display_name) ON identity.player TO bot_renamer;

-- Gives the bot p_player the two names; true if it did, false if p_player is no bot (or no player).
CREATE FUNCTION identity.rename_bot(p_player bigint, p_username text, p_display_name text) RETURNS boolean
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    UPDATE identity.player AS p
       SET username = p_username, display_name = p_display_name
     WHERE p.id = p_player AND p.kind = 2;
    RETURN FOUND;
END
$$;

ALTER FUNCTION identity.rename_bot(bigint, text, text) OWNER TO bot_renamer;
REVOKE ALL ON FUNCTION identity.rename_bot(bigint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION identity.rename_bot(bigint, text, text) TO platform_app;
