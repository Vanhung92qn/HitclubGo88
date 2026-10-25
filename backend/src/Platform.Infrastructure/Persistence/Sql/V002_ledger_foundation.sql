-- Ledger foundation: double-entry accounts, transactions and entries, plus the transactional outbox.
--
-- Invariants are DECLARED here (constraints, privileges, invariant-only triggers). Posting decisions —
-- who pays whom and how much — live in C# (Platform.Infrastructure.Ledger.PostgresLedger).
--
-- Design rules enforced by this file (CLAUDE.md section 3):
--   * a balance can never go below zero unless its account KIND allows it          (CHECK)
--   * kinds that may go negative are system singletons: no second minting account (CHECK + composite FK)
--   * one idempotency key = at most one ledger transaction, and it can never be NULL (UNIQUE, NOT NULL)
--   * every ledger transaction balances to zero per asset and has at least 2 entries (deferred constraint triggers)
--   * a balance changes ONLY when an entry row is actually inserted; the runtime role cannot UPDATE balances,
--     cannot choose an opening balance and cannot UPDATE or DELETE history       (privileges + AFTER trigger)
--   * entries can only be added to a ledger transaction created by the same database transaction (xid8 + xmin),
--     in ascending account order                                                    (BEFORE trigger, LDG06)
--   * only coin_issue transactions may touch the coin_issuance account (minting is always recognisable)
--
-- Hardening from the adversarial reviews of 2026-10-05 (each item has a test in LedgerBypassTests):
--   * the balance is applied in an AFTER ROW trigger, never in BEFORE: BEFORE ROW triggers also fire for rows
--     that INSERT ... ON CONFLICT DO NOTHING then discards, so a side effect there minted money without an entry;
--   * SECURITY DEFINER functions belong to a minimal NOLOGIN role, not to the superuser that runs migrations;
--   * the runtime role is demoted explicitly (it is cluster-wide and may pre-exist) and gets timeouts;
--   * (round 2) "same database transaction" also compares xmin: xid8 values repeat after a logical restore into
--     a new cluster, xmin does not survive one;
--   * (round 2) no role may be a member of platform_app or ledger_definer either: a member of ledger_definer
--     would inherit UPDATE on balances;
--   * (rounds 3-4) the balance check stays queued per entry — SET CONSTRAINTS ... IMMEDIATE, or an entry inserted
--     by a deferred trigger during COMMIT, defeats a check queued once per transaction — but only the
--     highest-account entry sums its transaction, and entries must arrive in ascending account order (LDG06):
--     O(N log N) work at COMMIT instead of O(N^2);
--   * (round 4) idempotency_key is COLLATE "C", out of reach of glibc collation changes.

CREATE SCHEMA ledger;
CREATE SCHEMA outbox;

-- ---------------------------------------------------------------------------------------------------
-- Roles. Cluster-wide, so they may already exist (another database, a previous run, a hand-made role):
-- their attributes are therefore SET unconditionally, never assumed. A membership is different: it may have
-- been granted on purpose, so it is refused loudly for an operator to look at — never revoked silently.
-- ---------------------------------------------------------------------------------------------------

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'platform_app') THEN
        CREATE ROLE platform_app;
    END IF;
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'ledger_definer') THEN
        CREATE ROLE ledger_definer;
    END IF;

    -- Both directions: a member of another role could use that role's rights, and a member of ledger_definer
    -- would inherit UPDATE on balances. No exemption for superusers: they never need such a membership.
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member IN ('platform_app'::regrole, 'ledger_definer'::regrole)
        OR m.roleid IN ('platform_app'::regrole, 'ledger_definer'::regrole);

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'platform_app and ledger_definer must not be members of any role, nor have members: %', offending;
    END IF;
END
$$;

-- Runtime role used by api / gamehost / worker. Password is set by Platform.Migrator from configuration
-- (as a SCRAM verifier), so no secret ever lives in a migration.
ALTER ROLE platform_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT
    CONNECTION LIMIT 180;
-- Guards against bugs (the role could override them): a stuck session must not hold row locks on shared
-- accounts (coin_issuance, house_rake...) forever. PostgresLedger reports a lock wait that timed out as
-- LedgerUnavailableException: nothing applied, retry with the same key.
ALTER ROLE platform_app SET idle_in_transaction_session_timeout = '30s';
ALTER ROLE platform_app SET lock_timeout = '5s';
ALTER ROLE platform_app SET statement_timeout = '30s';

-- Owner of the SECURITY DEFINER functions: can read the ledger and update balances, nothing else.
ALTER ROLE ledger_definer NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

GRANT USAGE ON SCHEMA ledger, outbox TO platform_app;
GRANT USAGE ON SCHEMA ledger TO ledger_definer;

-- ---------------------------------------------------------------------------------------------------
-- Reference data: closed lists. Adding a kind is a data change in a new migration, never an ad-hoc insert.
-- ---------------------------------------------------------------------------------------------------

-- Per KIND, never per account: whether it may go negative, and whether it is a system singleton
-- (exactly one account, owner_id NULL) or belongs to an owner (player, bot, round...).
CREATE TABLE ledger.account_kind (
    code            smallint    PRIMARY KEY,
    name            text        NOT NULL UNIQUE,
    allow_negative  boolean     NOT NULL,
    singleton       boolean     NOT NULL,
    -- A balance that may go negative creates money; only one well-known account per such kind may exist.
    CONSTRAINT ck_account_kind_negative_is_singleton CHECK (NOT allow_negative OR singleton),
    CONSTRAINT uq_account_kind_rules UNIQUE (code, allow_negative, singleton)
);

INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (1,  'player_main',        false, false),
    (2,  'player_safe',        false, false),
    (3,  'player_table_stack', false, false),
    (10, 'bot_main',           false, false),
    (11, 'bot_treasury',       false, true),
    (20, 'round_escrow',       false, false),
    (30, 'house_rake',         false, true),
    (31, 'house_capital',      true,  true),
    (40, 'jackpot_real',       false, false),
    (41, 'jackpot_promo',      false, false),
    (50, 'promo_budget',       false, true),
    (90, 'coin_issuance',      true,  true);

CREATE TABLE ledger.transaction_kind (
    code    smallint    PRIMARY KEY,
    name    text        NOT NULL UNIQUE
);

INSERT INTO ledger.transaction_kind (code, name) VALUES
    (1,  'transfer'),
    (10, 'coin_issue'),
    (20, 'bet'),
    (21, 'settle'),
    (22, 'void_refund');

-- ---------------------------------------------------------------------------------------------------
-- Accounts
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE ledger.account (
    id              bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    kind            smallint    NOT NULL,
    -- Copied from the kind so the CHECKs below stay local to the row; the composite FK keeps them honest.
    allow_negative  boolean     NOT NULL,
    singleton       boolean     NOT NULL,
    owner_id        bigint,
    asset           smallint    NOT NULL DEFAULT 1,
    balance         bigint      NOT NULL DEFAULT 0,
    -- Number of entries applied so far; the next entry gets entry_seq + 1 as its account_seq (under the row lock).
    entry_seq       bigint      NOT NULL DEFAULT 0,
    created_at      timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT fk_account_kind FOREIGN KEY (kind, allow_negative, singleton)
        REFERENCES ledger.account_kind (code, allow_negative, singleton),
    CONSTRAINT ck_account_owner_matches_kind CHECK (singleton = (owner_id IS NULL)),
    CONSTRAINT ck_account_balance_non_negative CHECK (allow_negative OR balance >= 0),
    -- The client is JavaScript: any amount it displays must stay exactly representable.
    CONSTRAINT ck_account_balance_js_safe CHECK (balance BETWEEN -9007199254740991 AND 9007199254740991),
    -- Lab phase: one asset (virtual coins). Widening this is a deliberate decision, not a side effect.
    CONSTRAINT ck_account_asset CHECK (asset = 1),
    -- With singleton = (owner_id IS NULL), this makes every singleton kind hold exactly one account.
    CONSTRAINT uq_account_owner UNIQUE NULLS NOT DISTINCT (kind, owner_id, asset)
);

-- The singleton accounts take the HIGHEST ids (8e15 + kind code, still JavaScript-safe): rows are locked in
-- ascending id order, so these shared, contended rows are always locked LAST and held for the shortest time.
-- Ordinary accounts take ids from the identity sequence, far below.
INSERT INTO ledger.account (id, kind, allow_negative, singleton, owner_id) OVERRIDING SYSTEM VALUE VALUES
    (8000000000000011, 11, false, true, NULL),   -- bot_treasury
    (8000000000000030, 30, false, true, NULL),   -- house_rake
    (8000000000000031, 31, true,  true, NULL),   -- house_capital
    (8000000000000050, 50, false, true, NULL),   -- promo_budget
    (8000000000000090, 90, true,  true, NULL);   -- coin_issuance

-- ---------------------------------------------------------------------------------------------------
-- Transactions and entries
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE ledger.transaction (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- COLLATE "C": byte order, owned by PostgreSQL. Under the database's default libc collation (en_US.utf8 in the
    -- postgres image) a glibc upgrade that reorders characters such as - . _ : silently corrupts the unique index
    -- below — the one that guarantees a key is applied at most once.
    idempotency_key  text        COLLATE "C" NOT NULL,
    kind             smallint    NOT NULL REFERENCES ledger.transaction_kind (code),
    -- SHA-256 of the canonical intent: the same key arriving with a different intent is a loud error.
    intent_hash      bytea       NOT NULL,
    reference_kind   smallint,
    reference_id     bigint,
    created_at       timestamptz NOT NULL DEFAULT now(),
    -- Top-level id of the database transaction that created the row. Not insertable by the runtime role;
    -- identifies "the same database transaction" within one cluster (timestamps are not unique across
    -- sessions). Copied as plain data by a logical backup, so ledger.entry_prepare also checks xmin.
    created_xid      xid8        NOT NULL DEFAULT pg_current_xact_id(),
    CONSTRAINT uq_transaction_idempotency_key UNIQUE (idempotency_key),
    -- Same rule as Platform.Core.Ledger.IdempotencyKey (hyphen last in the class: a literal, no escaping).
    CONSTRAINT ck_transaction_key_format CHECK (idempotency_key ~ '^[A-Za-z0-9:_.-]{8,200}$'),
    CONSTRAINT ck_transaction_intent_hash_length CHECK (octet_length(intent_hash) = 32),
    CONSTRAINT ck_transaction_reference_pair CHECK ((reference_kind IS NULL) = (reference_id IS NULL))
);

CREATE INDEX ix_transaction_reference ON ledger.transaction (reference_kind, reference_id)
    WHERE reference_kind IS NOT NULL;
CREATE INDEX ix_transaction_created_at ON ledger.transaction USING brin (created_at);

CREATE TABLE ledger.entry (
    id              bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    transaction_id  bigint      NOT NULL REFERENCES ledger.transaction (id),
    account_id      bigint      NOT NULL REFERENCES ledger.account (id),
    amount          bigint      NOT NULL,
    -- Set by ledger.entry_prepare(); the runtime role cannot write either column.
    balance_after   bigint      NOT NULL,
    -- Position of this entry in its account's history, assigned under the account row lock. Entry ids are
    -- assigned BEFORE the lock wait, so under contention they do not follow the order balances changed in;
    -- account_seq does: balance_after(n) = balance_after(n - 1) + amount(n).
    account_seq     bigint      NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_entry_amount CHECK (amount <> 0 AND amount BETWEEN -9007199254740991 AND 9007199254740991),
    -- An account appears at most once per transaction (postings are netted in C#).
    CONSTRAINT uq_entry_transaction_account UNIQUE (transaction_id, account_id),
    -- One position per account; also the index for reading an account's history in order.
    CONSTRAINT uq_entry_account_seq UNIQUE (account_id, account_seq)
);

CREATE INDEX ix_entry_created_at ON ledger.entry USING brin (created_at);

-- BEFORE INSERT on ledger.entry: READ-ONLY by design. It validates, locks the account row and computes
-- balance_after, but changes nothing: PostgreSQL also fires BEFORE ROW triggers for rows that
-- INSERT ... ON CONFLICT DO NOTHING (or a later BEFORE trigger) then discards.
CREATE FUNCTION ledger.entry_prepare() RETURNS trigger
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    transaction_xid   xid8;
    transaction_xmin  xid;
    transaction_kind  smallint;
    account_kind      smallint;
    current_balance   bigint;
    current_seq       bigint;
BEGIN
    SELECT t.created_xid, t.xmin, t.kind
      INTO transaction_xid, transaction_xmin, transaction_kind
      FROM ledger.transaction AS t
     WHERE t.id = NEW.transaction_id;

    -- Two independent proofs that THIS database transaction created the ledger transaction:
    --  * created_xid: copied verbatim by a dump. After a logical restore into a new cluster, whose transaction
    --    ids start low again, a later transaction reaches the created_xid of a restored row — alone it would let
    --    entries be appended to history.
    --  * xmin: set by whoever wrote the row version — a restore, an UPDATE — and never by a dump. Alone it
    --    would accept a data-only restore run in one transaction; created_xid refuses that.
    -- A ledger transaction inserted under a SAVEPOINT carries the subtransaction's xmin and is refused too;
    -- PostgresLedger never uses one.
    IF transaction_xid IS DISTINCT FROM pg_catalog.pg_current_xact_id()
       OR transaction_xmin IS DISTINCT FROM pg_catalog.xid(pg_catalog.pg_current_xact_id()) THEN
        RAISE EXCEPTION 'entries can only be added to a ledger transaction created by the same database transaction (ledger transaction %)',
            NEW.transaction_id
            USING ERRCODE = 'LDG03';
    END IF;

    -- Entries of a ledger transaction arrive in ascending account order — the order PostgresLedger also locks
    -- accounts in — which is what lets assert_transaction_balanced() sum a transaction only from the event of its
    -- highest-account entry (round 4). Equal accounts are left to uq_entry_transaction_account.
    IF EXISTS (
        SELECT 1
          FROM ledger.entry AS e
         WHERE e.transaction_id = NEW.transaction_id
           AND e.account_id > NEW.account_id
    ) THEN
        RAISE EXCEPTION 'entries of ledger transaction % must be added in ascending account order (account % comes too late)',
            NEW.transaction_id, NEW.account_id
            USING ERRCODE = 'LDG06';
    END IF;

    -- Locks the account row (ascending account order, checked above) and reads balance and position.
    -- NO KEY UPDATE: blocks other writers of this row, but not foreign-key checks of rows referencing it.
    SELECT a.kind, a.balance, a.entry_seq
      INTO account_kind, current_balance, current_seq
      FROM ledger.account AS a
     WHERE a.id = NEW.account_id
       FOR NO KEY UPDATE;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'ledger account % does not exist', NEW.account_id
            USING ERRCODE = 'foreign_key_violation';
    END IF;

    IF account_kind = 90 AND transaction_kind <> 10 THEN
        RAISE EXCEPTION 'the coin_issuance account can only be used by coin_issue transactions (ledger transaction %)',
            NEW.transaction_id
            USING ERRCODE = 'LDG05';
    END IF;

    NEW.balance_after := current_balance + NEW.amount;
    NEW.account_seq := current_seq + 1;
    RETURN NEW;
END
$$;

-- AFTER INSERT on ledger.entry: fires ONLY for rows actually inserted, so this is the only place a balance
-- changes. The runtime role has no UPDATE privilege on ledger.account; this function runs as ledger_definer.
-- An overdraft surfaces here as check_violation on ck_account_balance_non_negative.
CREATE FUNCTION ledger.entry_apply() RETURNS trigger
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    new_balance bigint;
    new_seq     bigint;
BEGIN
    UPDATE ledger.account AS a
       SET balance = a.balance + NEW.amount,
           entry_seq = a.entry_seq + 1
     WHERE a.id = NEW.account_id
    RETURNING a.balance, a.entry_seq INTO new_balance, new_seq;

    -- entry_prepare computed both values under a row lock held by this transaction, so a mismatch means two
    -- entries of one statement touched the same account; refuse instead of storing a false history.
    IF new_balance IS DISTINCT FROM NEW.balance_after OR new_seq IS DISTINCT FROM NEW.account_seq THEN
        RAISE EXCEPTION 'ledger account % moved between prepare and apply (expected balance % seq %, got % %)',
            NEW.account_id, NEW.balance_after, NEW.account_seq, new_balance, new_seq
            USING ERRCODE = 'LDG04';
    END IF;

    RETURN NULL;
END
$$;

-- Locks accounts (ascending id) and returns their balances, for postings computed from balances.
-- SECURITY DEFINER because SELECT ... FOR UPDATE requires UPDATE privilege, which the runtime role
-- deliberately does not have. It only locks and reads; it never writes.
CREATE FUNCTION ledger.lock_accounts(account_ids bigint[])
    RETURNS TABLE (id bigint, balance bigint)
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT a.id, a.balance
      FROM ledger.account AS a
     WHERE a.id = ANY (account_ids)
     ORDER BY a.id
       FOR NO KEY UPDATE
$$;

-- What the definer functions need, and nothing more.
GRANT SELECT ON ledger.transaction, ledger.account, ledger.entry TO ledger_definer;
GRANT UPDATE (balance, entry_seq) ON ledger.account TO ledger_definer;

ALTER FUNCTION ledger.entry_prepare() OWNER TO ledger_definer;
ALTER FUNCTION ledger.entry_apply() OWNER TO ledger_definer;
ALTER FUNCTION ledger.lock_accounts(bigint[]) OWNER TO ledger_definer;

REVOKE ALL ON FUNCTION ledger.entry_prepare() FROM PUBLIC;
REVOKE ALL ON FUNCTION ledger.entry_apply() FROM PUBLIC;
REVOKE ALL ON FUNCTION ledger.lock_accounts(bigint[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION ledger.lock_accounts(bigint[]) TO platform_app;

CREATE TRIGGER trg_entry_prepare
    BEFORE INSERT ON ledger.entry
    FOR EACH ROW EXECUTE FUNCTION ledger.entry_prepare();

CREATE TRIGGER trg_entry_apply
    AFTER INSERT ON ledger.entry
    FOR EACH ROW EXECUTE FUNCTION ledger.entry_apply();

-- Every ledger transaction balances to zero per asset — checked at COMMIT, so the C# code can insert the legs
-- one by one.
--
-- Queued PER ENTRY, never once per ledger transaction: any role may fire pending deferred checks early with
-- SET CONSTRAINTS ... IMMEDIATE, so a check queued once per transaction could pass while it balances and then
-- miss an entry appended afterwards — round 3 made it per transaction and, on a scratch database, the runtime
-- role minted 1,000,000 that way. Per entry, every entry inserted after a check queues a check of its own.
-- O(N log N), not O(N^2), at COMMIT (round 3 measured 23.8 s for 4,000 legs when every event summed the whole
-- transaction): an event sums the transaction only when its entry has the highest account of that transaction.
-- entry_prepare (LDG06) makes every new entry's account higher than those already there, so a transaction that
-- gained entries since a check always has its highest-account entry among the events still queued.
CREATE FUNCTION ledger.assert_transaction_balanced() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF EXISTS (
        SELECT 1
          FROM ledger.entry AS e
         WHERE e.transaction_id = NEW.transaction_id
           AND e.account_id > NEW.account_id
    ) THEN
        RETURN NULL;  -- the event of a higher-account entry of this transaction sums it
    END IF;

    IF EXISTS (
        SELECT 1
          FROM ledger.entry AS e
          JOIN ledger.account AS a ON a.id = e.account_id
         WHERE e.transaction_id = NEW.transaction_id
         GROUP BY a.asset
        HAVING sum(e.amount) <> 0
    ) THEN
        RAISE EXCEPTION 'ledger transaction % does not balance to zero', NEW.transaction_id
            USING ERRCODE = 'LDG01';
    END IF;
    RETURN NULL;
END
$$;

CREATE CONSTRAINT TRIGGER trg_entry_transaction_balanced
    AFTER INSERT ON ledger.entry
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW EXECUTE FUNCTION ledger.assert_transaction_balanced();

-- At least two entries: entries are never deleted, so the count only grows and one check per ledger
-- transaction holds even when fired early.
CREATE FUNCTION ledger.assert_transaction_has_entries() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (SELECT count(*) FROM ledger.entry AS e WHERE e.transaction_id = NEW.id) < 2 THEN
        RAISE EXCEPTION 'ledger transaction % has fewer than two entries', NEW.id
            USING ERRCODE = 'LDG02';
    END IF;
    RETURN NULL;
END
$$;

CREATE CONSTRAINT TRIGGER trg_transaction_has_entries
    AFTER INSERT ON ledger.transaction
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW EXECUTE FUNCTION ledger.assert_transaction_has_entries();

-- ---------------------------------------------------------------------------------------------------
-- Outbox: written in the SAME database transaction as the ledger entries.
-- Messages are NOTIFICATIONS: any host holding the runtime role can insert one, so consumers must re-read
-- the ledger by transactionId instead of trusting the payload.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE outbox.message (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    topic         text        NOT NULL,
    payload       jsonb       NOT NULL,
    created_at    timestamptz NOT NULL DEFAULT now(),
    available_at  timestamptz NOT NULL DEFAULT now(),
    attempts      integer     NOT NULL DEFAULT 0,
    processed_at  timestamptz,
    last_error    text,
    CONSTRAINT ck_message_topic CHECK (length(topic) BETWEEN 1 AND 100),
    CONSTRAINT ck_message_attempts CHECK (attempts >= 0)
);

CREATE INDEX ix_message_pending ON outbox.message (available_at, id) WHERE processed_at IS NULL;

-- Deliberately NO NOTIFY trigger here: a transaction that has issued NOTIFY takes one cluster-wide lock at
-- COMMIT and holds it through the WAL flush, which would serialize every money commit (while their account
-- rows stay locked). After committing, PostgresLedger signals Platform.Infrastructure.Outbox.OutboxWakeUp,
-- whose own loop sends pg_notify('outbox', '') in a small transaction of its own; the relay also polls, so a
-- lost wake-up only adds latency.

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: read everything, append history, never rewrite it.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON ledger.account_kind, ledger.transaction_kind TO platform_app;
GRANT SELECT ON ledger.account, ledger.transaction, ledger.entry TO platform_app;
-- No balance column: every account opens at 0.
GRANT INSERT (kind, allow_negative, singleton, owner_id, asset) ON ledger.account TO platform_app;
-- No created_xid / created_at: the database records which transaction created the row.
GRANT INSERT (idempotency_key, kind, intent_hash, reference_kind, reference_id) ON ledger.transaction TO platform_app;
-- No balance_after column: the trigger computes it.
GRANT INSERT (transaction_id, account_id, amount) ON ledger.entry TO platform_app;

GRANT SELECT ON outbox.message TO platform_app;
GRANT INSERT (topic, payload) ON outbox.message TO platform_app;
GRANT UPDATE (attempts, available_at, processed_at, last_error) ON outbox.message TO platform_app;
