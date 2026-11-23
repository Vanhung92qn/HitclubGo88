-- V484 (stamp 20261123140000): the mail a player gets when their own deposit or withdrawal request ends (News & Mail lane, Phase 3;
-- owner 2026-11-23, lead-reviewed). The worker READS game.admin_money_adjust (the Nạp/Rút lane's table, V475–V479) and writes nothing
-- of it: a finished request (source 2, its end committed with its money — rule 19) gets one mail, exactly once, by the marker below
-- written in the same transaction as the mail.
--
--   * Which ends get a mail: a withdrawal done (status 2) · a withdrawal the admin refused (status 3, decision 2 — its held coins were
--     returned in that very ledger transaction) · a deposit the admin refused (status 3, decision 2) · a request the admin accepted that
--     could not be carried out (status 3, decision 1 — its note is an operator's, so the mail says a sentence of its own). Never: a deposit
--     done (the Nạp/Rút lane mails it in its money transaction), an admin's own order (source 1), a stuck request (status 4).
--   * game.lobby_money_mail_start: one row, the instant this migration ran. Only a request that ENDED at or after it gets a mail — no
--     mails for requests that ended before the feature existed. Both instants are the database's own clock.
--
-- No money, no RefKind/AccountKind. Live: two tables and their grants; the worker of this version mails.

CREATE TABLE game.lobby_money_mail_start (
    only_row boolean     PRIMARY KEY DEFAULT true,
    since    timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT ck_lobby_money_mail_start_one_row CHECK (only_row)
);
INSERT INTO game.lobby_money_mail_start (only_row) VALUES (true);
GRANT SELECT ON game.lobby_money_mail_start TO platform_app;

-- One mail per finished request — exactly once. kind: 1 withdrawal done, 2 withdrawal refused, 3 deposit refused, 4 not carried out.
CREATE TABLE game.lobby_money_mail (
    adjust_id bigint      PRIMARY KEY REFERENCES game.admin_money_adjust (id),
    mail_id   bigint      NOT NULL,
    kind      smallint    NOT NULL,
    sent_at   timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT ck_lobby_money_mail_kind CHECK (kind IN (1, 2, 3, 4))
);
GRANT SELECT, INSERT ON game.lobby_money_mail TO platform_app;
