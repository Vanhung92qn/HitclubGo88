-- V487 (stamp 20261123170000): the automatic mails (News & Mail lane, Phase 3; owner 2026-11-23, lead-approved): a welcome to a new
-- account, a jackpot share paid, a big win. The worker READS identity.player / identity.login, game.jackpot_pop / game.jackpot_share and
-- the ledger, and moves no money: each mail goes in its own mail transaction with its marker below — exactly once.
--
--   * game.lobby_auto_mail_settings (one row): a switch per mail, OFF by default, and the big win's threshold (10 million by default).
--     Each switch carries the instant it was turned on (*_since, the database's clock, set by the admin's function): a mail is only for
--     what happened at or after it — turned on, nothing before is mailed; turned off and on again, nothing of the time it was off ever is.
--     CHECK on = (since IS NOT NULL).
--   * game.lobby_welcome_mail: one welcome per account (an account created at or after welcome_since that has logged in).
--   * game.lobby_jackpot_mail: one mail per paid share — (source, source_id, player): source 1 = game.jackpot_share, source_id its pop.
--     Mailed only once the pop's payment to its real players has COMMITTED (the ledger transaction of reference JackpotPop = 24, rule 19).
--     Other sources may come later under another source number, with no change of this table.
--   * game.lobby_big_win_mail: one mail per (player, round) whose net is at or over the threshold — the round as the history popup shows it
--     (its ledger reference).
--
-- The admin tunes the settings only through a SECURITY DEFINER function of news_mail_writer (V480's role); it is granted SELECT on the
-- columns its UPDATE reads (V486's lesson). The page reads through admin_board_reader. No money, no RefKind/AccountKind.

CREATE TABLE game.lobby_auto_mail_settings (
    only_row           boolean     PRIMARY KEY DEFAULT true,
    welcome_on         boolean     NOT NULL DEFAULT false,
    welcome_since      timestamptz,
    jackpot_mail_on    boolean     NOT NULL DEFAULT false,
    jackpot_mail_since timestamptz,
    big_win_on         boolean     NOT NULL DEFAULT false,
    big_win_since      timestamptz,
    big_win_threshold  bigint      NOT NULL DEFAULT 10000000,
    updated_by         text,
    updated_at         timestamptz,
    CONSTRAINT ck_lobby_auto_mail_one_row CHECK (only_row),
    CONSTRAINT ck_lobby_auto_mail_welcome CHECK (welcome_on = (welcome_since IS NOT NULL)),
    CONSTRAINT ck_lobby_auto_mail_jackpot CHECK (jackpot_mail_on = (jackpot_mail_since IS NOT NULL)),
    CONSTRAINT ck_lobby_auto_mail_big_win CHECK (big_win_on = (big_win_since IS NOT NULL)),
    CONSTRAINT ck_lobby_auto_mail_threshold CHECK (big_win_threshold BETWEEN 1 AND 1000000000000),
    CONSTRAINT ck_lobby_auto_mail_updated CHECK ((updated_at IS NULL) = (updated_by IS NULL))
);
INSERT INTO game.lobby_auto_mail_settings (only_row) VALUES (true);
GRANT SELECT ON game.lobby_auto_mail_settings TO platform_app;

CREATE TABLE game.lobby_welcome_mail (
    player_id bigint      PRIMARY KEY REFERENCES identity.player (id),
    mail_id   bigint      NOT NULL,
    sent_at   timestamptz NOT NULL DEFAULT clock_timestamp()
);
GRANT SELECT, INSERT ON game.lobby_welcome_mail TO platform_app;

CREATE TABLE game.lobby_jackpot_mail (
    source    smallint    NOT NULL,
    source_id bigint      NOT NULL,
    player_id bigint      NOT NULL REFERENCES identity.player (id),
    mail_id   bigint      NOT NULL,
    sent_at   timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (source, source_id, player_id),
    CONSTRAINT ck_lobby_jackpot_mail_source CHECK (source IN (1))
);
GRANT SELECT, INSERT ON game.lobby_jackpot_mail TO platform_app;

CREATE TABLE game.lobby_big_win_mail (
    player_id bigint      NOT NULL REFERENCES identity.player (id),
    ref_kind  smallint    NOT NULL,
    ref_id    bigint      NOT NULL,
    net       bigint      NOT NULL,
    mail_id   bigint      NOT NULL,
    sent_at   timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (player_id, ref_kind, ref_id),
    CONSTRAINT ck_lobby_big_win_mail_net CHECK (net > 0)
);
GRANT SELECT, INSERT ON game.lobby_big_win_mail TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- The admin's tuning (SECURITY DEFINER, news_mail_writer) and the page's read (admin_board_reader). A switch turned on keeps the instant
-- it was turned on while it stays on; turned off, its instant is cleared — so turning it on again starts a new instant.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.admin_set_auto_mail_settings(
    p_welcome_on boolean, p_jackpot_on boolean, p_big_win_on boolean, p_threshold bigint, p_by text)
    RETURNS void LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    UPDATE game.lobby_auto_mail_settings
       SET welcome_on = p_welcome_on,
           welcome_since = CASE WHEN p_welcome_on THEN coalesce(welcome_since, clock_timestamp()) END,
           jackpot_mail_on = p_jackpot_on,
           jackpot_mail_since = CASE WHEN p_jackpot_on THEN coalesce(jackpot_mail_since, clock_timestamp()) END,
           big_win_on = p_big_win_on,
           big_win_since = CASE WHEN p_big_win_on THEN coalesce(big_win_since, clock_timestamp()) END,
           big_win_threshold = p_threshold,
           updated_by = p_by,
           updated_at = clock_timestamp()
     WHERE only_row;
$$;

CREATE FUNCTION game.admin_auto_mail_settings()
    RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT jsonb_build_object(
               'welcomeOn', s.welcome_on, 'welcomeSince', s.welcome_since,
               'jackpotMailOn', s.jackpot_mail_on, 'jackpotMailSince', s.jackpot_mail_since,
               'bigWinOn', s.big_win_on, 'bigWinSince', s.big_win_since, 'bigWinThreshold', s.big_win_threshold,
               'welcomeSent', (SELECT count(*) FROM game.lobby_welcome_mail),
               'jackpotSent', (SELECT count(*) FROM game.lobby_jackpot_mail),
               'bigWinSent', (SELECT count(*) FROM game.lobby_big_win_mail),
               'updatedBy', s.updated_by, 'updatedAt', s.updated_at)
      FROM game.lobby_auto_mail_settings AS s WHERE s.only_row;
$$;

GRANT SELECT (only_row, welcome_since, jackpot_mail_since, big_win_since) ON game.lobby_auto_mail_settings TO news_mail_writer;
GRANT UPDATE (welcome_on, welcome_since, jackpot_mail_on, jackpot_mail_since, big_win_on, big_win_since, big_win_threshold, updated_by, updated_at)
    ON game.lobby_auto_mail_settings TO news_mail_writer;
ALTER FUNCTION game.admin_set_auto_mail_settings(boolean, boolean, boolean, bigint, text) OWNER TO news_mail_writer;

GRANT SELECT ON game.lobby_auto_mail_settings, game.lobby_welcome_mail, game.lobby_jackpot_mail, game.lobby_big_win_mail TO admin_board_reader;
ALTER FUNCTION game.admin_auto_mail_settings() OWNER TO admin_board_reader;

REVOKE ALL ON FUNCTION game.admin_set_auto_mail_settings(boolean, boolean, boolean, bigint, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_auto_mail_settings() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_auto_mail_settings(boolean, boolean, boolean, bigint, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_auto_mail_settings() TO backoffice_app;
