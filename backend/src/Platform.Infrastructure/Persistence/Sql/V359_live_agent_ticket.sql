-- Live core lane, C3b (docs/THIET-KE-LIVE.md §6.2): the agent tickets of the C5 live pages. A page asks one ("SPORT?command=get-token")
-- and opens its game socket with it; family B reconnects with the SAME URL — the same ticket — after a few seconds of silence, so a
-- ticket lives as long as the login it was asked under (at most 12 hours), not as long as an access token. 256 random bits; only their
-- SHA-256 is kept: a ticket read out of this table opens nothing. The last migration of the lane's range (V353-V359).
--
-- Live: a new table.

CREATE TABLE game.live_agent_ticket (
    ticket_hash bytea       PRIMARY KEY,
    -- The login it was asked under: it lives no longer than that login (the socket and the REST calls check the login too), and goes
    -- with it when housekeeping deletes ended logins.
    login_id    bigint      NOT NULL REFERENCES identity.login (id) ON DELETE CASCADE,
    created_at  timestamptz NOT NULL DEFAULT now(),
    expires_at  timestamptz NOT NULL,
    CONSTRAINT ck_live_agent_ticket_hash CHECK (length(ticket_hash) = 32),
    CONSTRAINT ck_live_agent_ticket_life CHECK (expires_at > created_at AND expires_at <= created_at + interval '12 hours')
);

-- A login's tickets (its end), and the expired ones swept.
CREATE INDEX ix_live_agent_ticket_login ON game.live_agent_ticket (login_id);
CREATE INDEX ix_live_agent_ticket_expires ON game.live_agent_ticket (expires_at);

-- Issued, read, swept; never rewritten.
GRANT SELECT, INSERT, DELETE ON game.live_agent_ticket TO platform_app;
