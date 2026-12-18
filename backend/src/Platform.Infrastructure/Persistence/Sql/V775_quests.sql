-- V775 (stamp 20261224100100): the generation-B quests with a reward (ticket C, C3b; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.8; the
-- owner's catalog and the lead's plan, 2026-12-18): the lobby's "Nhiệm vụ" popup lists them, counts a player's progress from the rounds
-- it ended, and pays a finished quest's reward out of the promotion budget (ledger account kind 50, PromoBudget) when the player claims it.
--
--   * lobby.quest: the catalog — seeded here (the owner's eight quests D1–D5, N1–N3); changed only by a migration (the runtime reads it).
--     A daily quest counts the rounds that ended on the business day (Asia/Ho_Chi_Minh), a standing one ("normal") every round counted.
--     What a quest counts: rounds (1), the stake of rounds (2), or rounds won — a positive net (3); of its games (NULL: every game), and
--     of a card table's rounds (ledger reference kinds 3 and 9) only when card_tables says so.
--   * lobby.quest_round: a round a player ended, as the quests count it — read from the ledger by the lobby's history reader
--     (GameHistory.ReadEndedRoundsAsync) when the player opens the list, the count or claims; once a round (the primary key), never changed.
--     Its day is the business day of its LAST ledger transaction (the round's end — never the player's last movement: a loser's is its bet).
--   * lobby.quest_scan: how far a player's rounds were read; the next read goes back an hour before it (a round still in play then).
--   * lobby.quest_claim: a reward paid — one a (player, quest, period): the business day "yyyy-MM-dd" of a daily quest, "once" of a
--     standing one. Written in the ledger transaction that pays it (QuestReward 41, the quest's id; keyed quest:<player>:<code>:<period>):
--     the transition "not claimed → claimed" is this row's primary key (CLAUDE.md rule 18), never a read then a write.
--   * lobby.promo_budget_move: the operator's move between coin_issuance and the promotion budget (the worker's promo-budget-fund): its
--     request first, by the operator's key (UNIQUE: the same key is the same move), then its one coin issue (PromoBudgetMove 42, the move's
--     id; keyed promo-budget-move:<id>), which answers the row by a conditional update in the same transaction.
--
-- What never changes (assert-only BEFORE triggers that RAISE — CLAUDE.md §3.3): a counted round and a claim, once written; a move's
-- request, and a move answered; a player's scan never goes back. The runtime (platform_app) reads the catalog and writes the rest, column by
-- column; nothing here is deleted by it.
--
-- Live: five new tables, their rows of reference data, triggers and grants; nothing a running round holds is locked (the foreign keys to
-- identity.player take its SHARE ROW EXCLUSIVE lock for a moment, as every table referencing players did).

-- ---------------------------------------------------------------------------------------------------
-- The catalog
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE lobby.quest (
    id            smallint    PRIMARY KEY,
    -- What the client sends back to claim it ({code, type}, T587/ItemData.ts:153-159). Never "KDG01": the client opens its coin-deposit
    -- popup for that code (ItemData.ts:88-96).
    code          text        COLLATE "C" NOT NULL,
    -- true: the day's ("daily", counted again from 00:00 Vietnam time); false: a standing one ("normal", once an account).
    daily         boolean     NOT NULL,
    title         text        NOT NULL,
    content       text        NOT NULL,
    -- 1 rounds · 2 the stake of rounds · 3 rounds won (a positive net).
    measure       smallint    NOT NULL,
    -- The games counted, their canonical ids; NULL: every game.
    games         smallint[],
    -- Whether a card table's rounds count (ledger reference kinds 3 and 9: TableRound, TableStackRound).
    card_tables   boolean     NOT NULL,
    target        bigint      NOT NULL,
    reward        bigint      NOT NULL,
    -- The lobby's tile the "Đi tới" button opens (onScrollBanner, onClickIConGame — ItemData.ts:96-106); NULL: no button.
    lobby_game_id text        COLLATE "C",
    position      smallint    NOT NULL,
    enabled       boolean     NOT NULL DEFAULT true,
    created_at    timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT uq_quest_code UNIQUE (code),
    -- A claim's foreign key carries the group (a daily quest's period is a day, a standing one's "once").
    CONSTRAINT uq_quest_group UNIQUE (id, daily),
    CONSTRAINT ck_quest_id CHECK (id >= 1),
    CONSTRAINT ck_quest_code CHECK (code ~ '^[A-Z][A-Z0-9]{0,15}$' AND code <> 'KDG01'),
    CONSTRAINT ck_quest_title CHECK (char_length(btrim(title)) BETWEEN 1 AND 60),
    CONSTRAINT ck_quest_content CHECK (char_length(btrim(content)) BETWEEN 1 AND 200),
    -- A quest with no button: the client looks for a top-up word in its content and, finding one, turns its button into the top-up popup
    -- (ItemData.ts:46, :107-122). lower() folds ASCII letters whatever the database's locale; the words are written as the client lowers them.
    CONSTRAINT ck_quest_content_no_top_up CHECK (
        lobby_game_id IS NOT NULL
        OR lower(content) !~ '(ngân hàng|1 pay|cào thẻ|thẻ cào|momo|codepay|code pay|tổng nạp)'),
    CONSTRAINT ck_quest_measure CHECK (measure IN (1, 2, 3)),
    CONSTRAINT ck_quest_games CHECK (
        games IS NULL OR (cardinality(games) BETWEEN 1 AND 50 AND array_position(games, NULL) IS NULL)),
    CONSTRAINT ck_quest_target CHECK (target BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_quest_reward CHECK (reward BETWEEN 1 AND 1000000000),
    CONSTRAINT ck_quest_lobby_game CHECK (lobby_game_id IS NULL OR lobby_game_id ~ '^[a-z][a-z0-9_]{0,31}$')
);

-- The owner's catalog (2026-12-18; the tiles from Lobby/*.capturedLobby.json, as the all-games history's table names them).
INSERT INTO lobby.quest (id, code, daily, title, content, measure, games, card_tables, target, reward, lobby_game_id, position) VALUES
    (1, 'D1', true,  'Tài Xỉu mỗi ngày', 'Chơi 20 phiên Tài Xỉu',               1, '{100}',  false, 20,        20000, 'vgmn_100', 1),
    (2, 'D2', true,  'Thử vận MD5',      'Đặt tổng 1.000.000 ở Tài Xỉu MD5',     2, '{2100}', false, 1000000,   10000, 'vgmn_101', 2),
    (3, 'D3', true,  'Quay hũ',          'Quay 50 lượt Mini Poker',              1, '{199}',  false, 50,        10000, 'vgmn_199', 3),
    (4, 'D4', true,  'Ngồi bàn',         'Chơi 10 ván Tiến Lên Miền Nam',        1, '{3001}', true,  10,        15000, 'vgcg_11',  4),
    (5, 'D5', true,  'Thắng liền tay',   'Thắng 5 phiên Xóc Đĩa',                3, '{2009}', false, 5,         20000, 'vgcg_9',   5),
    (6, 'N1', false, 'Tân thủ Tài Xỉu',  'Chơi đủ 100 phiên Tài Xỉu',            1, '{100}',  false, 100,       50000, 'vgmn_100', 1),
    (7, 'N2', false, 'Đại gia',          'Tổng tiền cược mọi game đạt 100.000.000', 2, NULL, false, 100000000, 200000, NULL,      2),
    (8, 'N3', false, 'Cao thủ bàn bài',  'Thắng 50 ván bài (Tiến Lên, Phỏm, Mậu Binh, Sâm, Liêng)', 3, '{2001,3001,2008,2004,2002,2005}', true, 50, 100000, NULL, 3);

-- ---------------------------------------------------------------------------------------------------
-- The rounds counted
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE lobby.quest_round (
    player_id      bigint      NOT NULL REFERENCES identity.player (id),
    -- The round's ledger reference (its game family, its id).
    reference_kind smallint    NOT NULL,
    round_id       bigint      NOT NULL,
    game_id        smallint    NOT NULL,
    -- Its last ledger transaction's time: the round's end.
    ended_at       timestamptz NOT NULL,
    -- What the player staked: the table's stake at a card table, else what left its account in the round.
    stake          bigint      NOT NULL,
    -- What the round moved on the player's money: its main account; its table stack for a table-stack card round.
    net            bigint      NOT NULL,
    counted_at     timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- 🔴 A round counts once a player, however many reads meet it.
    CONSTRAINT pk_quest_round PRIMARY KEY (player_id, reference_kind, round_id),
    CONSTRAINT ck_quest_round_stake CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_quest_round_net CHECK (net BETWEEN -9007199254740991 AND 9007199254740991)
);

-- A player's rounds of a day, and all of them, read from the index alone.
CREATE INDEX ix_quest_round_ended ON lobby.quest_round (player_id, ended_at) INCLUDE (reference_kind, game_id, stake, net);

CREATE TABLE lobby.quest_scan (
    player_id  bigint      PRIMARY KEY REFERENCES identity.player (id),
    scanned_to timestamptz NOT NULL
);

-- ---------------------------------------------------------------------------------------------------
-- The rewards paid
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE lobby.quest_claim (
    player_id  bigint      NOT NULL REFERENCES identity.player (id),
    quest_id   smallint    NOT NULL,
    daily      boolean     NOT NULL,
    period     text        COLLATE "C" NOT NULL,
    amount     bigint      NOT NULL,
    -- The database's clock, never the writer's.
    claimed_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- 🔴 One reward a (player, quest, period).
    CONSTRAINT pk_quest_claim PRIMARY KEY (player_id, quest_id, period),
    CONSTRAINT fk_quest_claim_quest FOREIGN KEY (quest_id, daily) REFERENCES lobby.quest (id, daily),
    CONSTRAINT ck_quest_claim_period CHECK (
        (daily AND period ~ '^[0-9]{4}-[0-9]{2}-[0-9]{2}$') OR (NOT daily AND period = 'once')),
    CONSTRAINT ck_quest_claim_amount CHECK (amount BETWEEN 1 AND 1000000000)
);

-- ---------------------------------------------------------------------------------------------------
-- The promotion budget's moves
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE lobby.promo_budget_move (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The operator's key: the same key is the same move, its content compared (a run that came to nothing known is run again with it).
    request_key  text        COLLATE "C" NOT NULL,
    -- + fills the budget out of coin_issuance, − takes coins of it back out of circulation.
    amount       bigint      NOT NULL,
    requested_by text        NOT NULL,
    note         text        NOT NULL,
    requested_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- 0 waiting · 1 done (the coins moved, in the transaction that wrote it) · 2 refused (nothing moved; the answer says why).
    status       smallint    NOT NULL DEFAULT 0,
    -- Done: the budget's balance after the move.
    budget_after bigint,
    answer       text,
    done_at      timestamptz,
    -- 🔴 One move a key.
    CONSTRAINT uq_promo_budget_move_request UNIQUE (request_key),
    CONSTRAINT ck_promo_budget_move_request CHECK (request_key ~ '^[A-Za-z0-9._:-]{4,64}$'),
    CONSTRAINT ck_promo_budget_move_amount CHECK (amount <> 0 AND amount BETWEEN -9007199254740991 AND 9007199254740991),
    CONSTRAINT ck_promo_budget_move_requested_by CHECK (requested_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_promo_budget_move_note CHECK (char_length(btrim(note)) BETWEEN 1 AND 500),
    CONSTRAINT ck_promo_budget_move_status CHECK (status IN (0, 1, 2)),
    CONSTRAINT ck_promo_budget_move_done CHECK ((status = 0) = (done_at IS NULL)),
    CONSTRAINT ck_promo_budget_move_after CHECK (
        (status = 1) = (budget_after IS NOT NULL) AND (budget_after IS NULL OR budget_after BETWEEN 0 AND 9007199254740991)),
    CONSTRAINT ck_promo_budget_move_answer CHECK ((status = 2) = (answer IS NOT NULL) AND (answer IS NULL OR char_length(answer) <= 500))
);

-- ---------------------------------------------------------------------------------------------------
-- What never changes (assert only: RAISE, never a write — CLAUDE.md §3.3)
-- ---------------------------------------------------------------------------------------------------

-- A round counted and a reward paid are written once, as they were.
CREATE FUNCTION lobby.quest_refuse_change()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    RAISE EXCEPTION '% is never changed nor deleted', TG_TABLE_NAME USING ERRCODE = 'QST01';
END;
$$;

CREATE TRIGGER trg_quest_round_refuse_change
    BEFORE UPDATE OR DELETE ON lobby.quest_round
    FOR EACH ROW EXECUTE FUNCTION lobby.quest_refuse_change();

CREATE TRIGGER trg_quest_claim_refuse_change
    BEFORE UPDATE OR DELETE ON lobby.quest_claim
    FOR EACH ROW EXECUTE FUNCTION lobby.quest_refuse_change();

-- A player's rounds are read on from where the last read stopped: the mark never goes back.
CREATE FUNCTION lobby.quest_scan_assert_update()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.player_id <> OLD.player_id OR NEW.scanned_to < OLD.scanned_to THEN
        RAISE EXCEPTION 'the quest scan of player % never goes back', OLD.player_id USING ERRCODE = 'QST01';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_quest_scan_assert_update
    BEFORE UPDATE ON lobby.quest_scan
    FOR EACH ROW EXECUTE FUNCTION lobby.quest_scan_assert_update();

-- A move's request never changes; a move is answered once, from waiting (rule 18: the writer's conditional update, this the backstop).
CREATE FUNCTION lobby.promo_budget_move_assert_update()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.id <> OLD.id OR NEW.request_key <> OLD.request_key OR NEW.amount <> OLD.amount OR NEW.requested_by <> OLD.requested_by
       OR NEW.note <> OLD.note OR NEW.requested_at <> OLD.requested_at THEN
        RAISE EXCEPTION 'promo budget move %: its request never changes', OLD.id USING ERRCODE = 'QST01';
    END IF;

    IF OLD.status <> 0 THEN
        RAISE EXCEPTION 'promo budget move % is answered already', OLD.id USING ERRCODE = 'QST01';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_promo_budget_move_assert_update
    BEFORE UPDATE ON lobby.promo_budget_move
    FOR EACH ROW EXECUTE FUNCTION lobby.promo_budget_move_assert_update();

CREATE TRIGGER trg_promo_budget_move_refuse_delete
    BEFORE DELETE ON lobby.promo_budget_move
    FOR EACH ROW EXECUTE FUNCTION lobby.quest_refuse_change();

-- ---------------------------------------------------------------------------------------------------
-- Who may do what: the runtime (the API counts and pays; the worker's command moves the budget)
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON lobby.quest TO platform_app;
GRANT SELECT ON lobby.quest_round TO platform_app;
GRANT INSERT (player_id, reference_kind, round_id, game_id, ended_at, stake, net) ON lobby.quest_round TO platform_app;
GRANT SELECT ON lobby.quest_scan TO platform_app;
GRANT INSERT (player_id, scanned_to) ON lobby.quest_scan TO platform_app;
GRANT UPDATE (scanned_to) ON lobby.quest_scan TO platform_app;
GRANT SELECT ON lobby.quest_claim TO platform_app;
GRANT INSERT (player_id, quest_id, daily, period, amount) ON lobby.quest_claim TO platform_app;
GRANT SELECT ON lobby.promo_budget_move TO platform_app;
GRANT INSERT (request_key, amount, requested_by, note) ON lobby.promo_budget_move TO platform_app;
GRANT UPDATE (status, budget_after, answer, done_at) ON lobby.promo_budget_move TO platform_app;
