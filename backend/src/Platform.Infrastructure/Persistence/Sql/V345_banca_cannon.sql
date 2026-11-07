-- Bắn Cá's frog gun (docs/THIET-KE-BAN-CA.md §10.1, approved by the owner on 2026-11-07; plan step H): whoever pops the golden
-- frog's jackpot gets 100 free bullets for 300 s at the room's lowest bullet; a fish one of them catches pays its multiplier times
-- the gun's (×2, ×5, ×8, ×16, ×32, ×88 by weight, Games.BanCa.FrogCannon). The house pays it, as part of the prize: a free bullet is
-- charged nothing and puts nothing into the jackpot. It catches plain fish only (the host decides so).
--
--   * game.banca_cannon: the gun a frog's pop granted its session, in the popping batch's transaction — one live at a time (a pop
--     while one is live grants none); ended when its bullets are all fired, past its expiry, or when its session closes.
--   * game.banca_cannon_shot: each free bullet, as game.banca_bullet a bought one: missed (1), caught (2), dropped (3: the client
--     dropped it unflown, or its session closed with it in flight — a free bullet is never refunded).
--   * game.banca_kill: via 4, a fish a free bullet caught — no bought bullet, the gun's bet, the fish's multiplier and the gun's
--     (boost): won = bet × multiplier × boost.
--   * game.banca_frog gets its life (1 the first frog of the desk, +1 at each re-arm): the frog's fish id is
--     Platform.Infrastructure.Games.BanCa.BanCaGame.FrogFishId(life), so a stage or a pop decided on a frog that has since popped
--     and come back stands for nothing. The boss rows get the indexes a host reads them by (a desk's boss).
--   * ledger.compact_rounds, rebuilt on V344's (itself on V341's): a session's guns and their shots go with it, after its catches
--     and before its pops (a gun names its pop). A later migration that replaces compact_rounds starts from THIS definition.
--
-- Live: new tables; on game.banca_pop a unique constraint (a short scan); on game.banca_kill two columns with defaults and two
-- constraints replaced, on game.banca_frog a column with a default (short scans of tables the closed game keeps small); indexes;
-- one function replaced; grants.

-- A gun names the pop that granted it, of its session, in its batch.
ALTER TABLE game.banca_pop ADD CONSTRAINT uq_banca_pop_grant UNIQUE (id, session_id, seq);

CREATE TABLE game.banca_cannon (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    session_id  bigint      NOT NULL,
    desk_id     bigint      NOT NULL,
    pop_id      bigint      NOT NULL,
    granted_seq integer     NOT NULL,
    -- The room's lowest bullet: what a catch's multiplier, times the gun's, pays.
    bet         bigint      NOT NULL,
    bullets     integer     NOT NULL,
    fired       integer     NOT NULL DEFAULT 0,
    -- 1 live · 2 ended (all fired, past its expiry, or its session closed).
    status      smallint    NOT NULL DEFAULT 1,
    granted_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    expires_at  timestamptz NOT NULL,
    ended_at    timestamptz,
    CONSTRAINT uq_banca_cannon_pop UNIQUE (pop_id),
    CONSTRAINT uq_banca_cannon_key UNIQUE (id, session_id, bet),
    CONSTRAINT fk_banca_cannon_pop FOREIGN KEY (pop_id, session_id, granted_seq) REFERENCES game.banca_pop (id, session_id, seq),
    CONSTRAINT fk_banca_cannon_desk FOREIGN KEY (session_id, desk_id) REFERENCES game.banca_session (id, desk_id),
    CONSTRAINT ck_banca_cannon_bet CHECK (bet BETWEEN 1 AND 900719925474),
    CONSTRAINT ck_banca_cannon_bullets CHECK (bullets BETWEEN 1 AND 1000 AND fired BETWEEN 0 AND bullets AND granted_seq >= 1),
    CONSTRAINT ck_banca_cannon_status CHECK (status IN (1, 2) AND (status = 2) = (ended_at IS NOT NULL)),
    CONSTRAINT ck_banca_cannon_expires CHECK (expires_at > granted_at)
);

-- One live gun a session: the client shows one frog gun.
CREATE UNIQUE INDEX uq_banca_cannon_live ON game.banca_cannon (session_id) WHERE status = 1;
CREATE INDEX ix_banca_cannon_session ON game.banca_cannon (session_id, id);

-- What a gun was granted with never changes; it fires forward only, and ends once.
CREATE FUNCTION game.banca_cannon_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.session_id, NEW.desk_id, NEW.pop_id, NEW.granted_seq, NEW.bet, NEW.bullets, NEW.granted_at, NEW.expires_at)
       IS DISTINCT FROM (OLD.id, OLD.session_id, OLD.desk_id, OLD.pop_id, OLD.granted_seq, OLD.bet, OLD.bullets, OLD.granted_at, OLD.expires_at) THEN
        RAISE EXCEPTION 'banca cannon %: what it was granted with never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_cannon_guard';
    END IF;

    IF OLD.status <> 1 OR NEW.fired < OLD.fired THEN
        RAISE EXCEPTION 'banca cannon %: a gun fires forward and ends once', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_cannon_guard';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_banca_cannon_guard
    BEFORE UPDATE ON game.banca_cannon
    FOR EACH ROW EXECUTE FUNCTION game.banca_cannon_guard();

CREATE TABLE game.banca_cannon_shot (
    session_id   bigint      NOT NULL,
    bullet_id    bigint      NOT NULL,
    cannon_id    bigint      NOT NULL,
    bet          bigint      NOT NULL,
    fired_seq    integer     NOT NULL,
    fired_at     timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- 1 missed · 2 caught · 3 dropped; null while it flies.
    outcome      smallint,
    resolved_seq integer,
    PRIMARY KEY (session_id, bullet_id),
    CONSTRAINT uq_banca_cannon_shot_bet UNIQUE (session_id, bullet_id, bet),
    CONSTRAINT fk_banca_cannon_shot_cannon FOREIGN KEY (cannon_id, session_id, bet) REFERENCES game.banca_cannon (id, session_id, bet),
    CONSTRAINT ck_banca_cannon_shot CHECK (bullet_id >= 1 AND fired_seq >= 1 AND (outcome IS NULL) = (resolved_seq IS NULL)
                                           AND (outcome IS NULL OR (outcome IN (1, 2, 3) AND resolved_seq >= fired_seq)))
);

CREATE INDEX ix_banca_cannon_shot_cannon ON game.banca_cannon_shot (cannon_id);
CREATE INDEX ix_banca_cannon_shot_flying ON game.banca_cannon_shot (session_id) WHERE outcome IS NULL;

-- A fish a free bullet caught: via 4, its shot (no bought bullet), the gun's multiplier (boost) on the fish's.
ALTER TABLE game.banca_kill
    ADD COLUMN cannon_bullet_id bigint,
    ADD COLUMN boost smallint NOT NULL DEFAULT 1,
    DROP CONSTRAINT ck_banca_kill_source,
    ADD CONSTRAINT ck_banca_kill_source CHECK (
        (via = 0 AND bullet_id IS NOT NULL AND cause_fish_id IS NULL AND laser_id IS NULL AND cannon_bullet_id IS NULL)
        OR (via = 1 AND bullet_id IS NOT NULL AND cause_fish_id IS NOT NULL AND laser_id IS NULL AND cannon_bullet_id IS NULL)
        OR (via = 2 AND bullet_id IS NULL AND cause_fish_id IS NULL AND laser_id IS NOT NULL AND cannon_bullet_id IS NULL)
        OR (via = 3 AND bullet_id IS NOT NULL AND cause_fish_id IS NULL AND laser_id IS NULL AND cannon_bullet_id IS NULL)
        OR (via = 4 AND bullet_id IS NULL AND cause_fish_id IS NULL AND laser_id IS NULL AND cannon_bullet_id IS NOT NULL)),
    DROP CONSTRAINT ck_banca_kill_pays,
    ADD CONSTRAINT ck_banca_kill_pays CHECK (
        multiplier BETWEEN 1 AND 10000 AND won = bet * multiplier * boost AND won <= 9007199254740991
        AND CASE WHEN via = 4 THEN boost IN (2, 5, 8, 16, 32, 88) ELSE boost = 1 END),
    ADD CONSTRAINT fk_banca_kill_cannon FOREIGN KEY (session_id, cannon_bullet_id, bet) REFERENCES game.banca_cannon_shot (session_id, bullet_id, bet);

-- A free bullet catches one fish.
CREATE UNIQUE INDEX uq_banca_kill_cannon ON game.banca_kill (session_id, cannon_bullet_id) WHERE via = 4;

-- The frog's life: its fish id (BanCaGame.FrogFishId), +1 at each re-arm.
ALTER TABLE game.banca_frog
    ADD COLUMN life integer NOT NULL DEFAULT 1,
    ADD CONSTRAINT ck_banca_frog_life CHECK (life >= 1);

-- A desk's boss as a host reads it: its awards and its pops.
CREATE INDEX ix_banca_award_boss ON game.banca_award (desk_id, boss_fish_id);
CREATE INDEX ix_banca_pop_desk ON game.banca_pop (desk_id, boss_fish_id);

GRANT SELECT ON game.banca_cannon, game.banca_cannon_shot TO platform_app;
GRANT UPDATE (life) ON game.banca_frog TO platform_app;
GRANT INSERT (session_id, desk_id, pop_id, granted_seq, bet, bullets, expires_at) ON game.banca_cannon TO platform_app;
GRANT UPDATE (fired, status, ended_at) ON game.banca_cannon TO platform_app;
GRANT INSERT (session_id, bullet_id, cannon_id, bet, fired_seq) ON game.banca_cannon_shot TO platform_app;
GRANT UPDATE (outcome, resolved_seq) ON game.banca_cannon_shot TO platform_app;
GRANT INSERT (cannon_bullet_id, boost) ON game.banca_kill TO platform_app;

GRANT SELECT (session_id), DELETE ON game.banca_cannon TO ledger_compactor;
GRANT SELECT (session_id), DELETE ON game.banca_cannon_shot TO ledger_compactor;

CREATE OR REPLACE FUNCTION ledger.compact_rounds(p_run bigint, p_reference_kind smallint, p_round_ids bigint[])
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    run            ledger.compaction_run;
    asked          integer := coalesce(cardinality(p_round_ids), 0);
    allowed        integer;
    escrow_kind    smallint := CASE p_reference_kind WHEN 2 THEN 20 WHEN 5 THEN 21 WHEN 6 THEN 22 WHEN 7 THEN 23 WHEN 12 THEN 25 WHEN 13 THEN 26 WHEN 16 THEN 29 WHEN 11 THEN 24 WHEN 14 THEN 27 WHEN 17 THEN 60 WHEN 18 THEN 61 WHEN 19 THEN 62 WHEN 20 THEN 63 WHEN 21 THEN 64 WHEN 22 THEN 65 WHEN 26 THEN 68 WHEN 23 THEN 66 WHEN 28 THEN 70 WHEN 29 THEN 71 WHEN 30 THEN 72 END;
    bad_escrow     bigint;
    bad            record;
    n_transactions integer;
    n_entries      integer;
    n_escrow_entries integer;
    n_escrows      integer;
    first_round    bigint;
    last_round     bigint;
    ended_from     timestamptz;
    ended_until    timestamptz;
    game_rows      jsonb;
    batch          bigint;
    imbalance      numeric;
    recorded       bigint;
    deleted        integer;
    counted        integer;
    game_table     text;
BEGIN
    SELECT * INTO run FROM ledger.compaction_run AS r WHERE r.id = p_run FOR UPDATE;
    IF NOT FOUND OR run.finished_at IS NOT NULL THEN
        RAISE EXCEPTION 'compaction run % is not open', p_run USING ERRCODE = 'LDG07';
    END IF;

    IF p_reference_kind NOT IN (2, 3, 5, 6, 7, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 25, 26, 28, 29, 30) OR asked NOT BETWEEN 1 AND 10000
       OR (SELECT count(DISTINCT x) FROM unnest(p_round_ids) AS x) <> asked THEN
        RAISE EXCEPTION 'a batch is 1 to 10000 distinct rounds of kind 2, 3, 5, 6, 7, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 25, 26, 28, 29 or 30 (asked: % of kind %)', asked, p_reference_kind
            USING ERRCODE = 'LDG07';
    END IF;

    -- Every round asked is compactable now — or nothing is done.
    SELECT count(*), min(c.round_id), max(c.round_id), min(c.ended_at), max(c.ended_at)
      INTO allowed, first_round, last_round, ended_from, ended_until
      FROM ledger.compactable_rounds(ledger.compaction_limit(run.cutoff)) AS c
     WHERE c.reference_kind = p_reference_kind AND c.round_id = ANY (p_round_ids);
    IF allowed <> asked THEN
        RAISE EXCEPTION 'batch of run %: % of the % rounds of kind % asked may not be compacted (not ended, not before the limit %, or the newest of their game)',
                        p_run, asked - allowed, asked, p_reference_kind, ledger.compaction_limit(run.cutoff)
            USING ERRCODE = 'LDG08';
    END IF;

    -- A round's escrow goes with it only empty, and only with every entry it ever had among the batch's.
    IF escrow_kind IS NOT NULL THEN
        SELECT a.id INTO bad_escrow
          FROM ledger.account AS a
         WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids)
           AND (a.balance <> 0
                OR EXISTS (SELECT 1
                             FROM ledger.entry AS e
                             JOIN ledger.transaction AS t ON t.id = e.transaction_id
                            WHERE e.account_id = a.id
                              -- coalesce: a transaction with no reference must count as another's, not vanish in a NULL.
                              AND NOT coalesce(t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids), false)))
         LIMIT 1;
        IF FOUND THEN
            RAISE EXCEPTION 'batch of run %: the escrow account % of its rounds is not empty, or has entries of other transactions', p_run, bad_escrow
                USING ERRCODE = 'LDG08';
        END IF;
    END IF;

    -- Coins minted against a round never go with it: minting stays recognisable (V002, coin_issue).
    SELECT t.reference_id AS round_id, t.id AS transaction_id INTO bad
      FROM ledger.transaction AS t
      JOIN ledger.entry AS e ON e.transaction_id = t.id
      JOIN ledger.account AS a ON a.id = e.account_id
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids) AND a.kind = 90
     ORDER BY t.reference_id, t.id
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: round % has ledger transaction % with an entry on coin_issuance — coins minted against a round are never compacted; nothing is compacted',
                        p_run, bad.round_id, bad.transaction_id
            USING ERRCODE = 'LDG08';
    END IF;

    -- Only the kinds a round of this kind posts: a bet, a settlement and a void (Tài Xỉu, Sicbo); a hold, a settlement and
    -- a void (card games, Chắn). Anything else that names the round is not the round's to take with it.
    SELECT t.reference_id AS round_id, t.id AS transaction_id, t.kind INTO bad
      FROM ledger.transaction AS t
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids)
       AND t.kind <> ALL (CASE p_reference_kind WHEN 3 THEN ARRAY[23, 21, 22] WHEN 28 THEN ARRAY[23, 21, 22] ELSE ARRAY[20, 21, 22] END::smallint[])
     ORDER BY t.reference_id, t.id
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: round % has ledger transaction % of kind %, which a round of reference kind % never posts; nothing is compacted',
                        p_run, bad.round_id, bad.transaction_id, bad.kind, p_reference_kind
            USING ERRCODE = 'LDG08';
    END IF;

    -- Each player's main account moved exactly as the batch's positions say, game by game: debited what it staked,
    -- credited what came back (staked + won - lost) — the identity N3 checks over the compacted part, checked here
    -- while the rows to judge by are still there. A batch that passes this can never turn N3 red.
    SELECT x.* INTO bad
      FROM (
        WITH posted AS (
            SELECT a.owner_id AS player_id, g.game_id,
                   coalesce(sum(-e.amount) FILTER (WHERE e.amount < 0), 0) AS debited,
                   coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0) AS credited,
                   array_agg(DISTINCT t.reference_id ORDER BY t.reference_id) AS rounds
              FROM ledger.transaction AS t
              JOIN (SELECT r.id, r.game_id FROM game.round AS r WHERE p_reference_kind = 2 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.sicbo_round AS r WHERE p_reference_kind = 5 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.xocdia_round AS r WHERE p_reference_kind = 6 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.baucua_round AS r WHERE p_reference_kind = 7 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.rongho_round AS r WHERE p_reference_kind = 12 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.baccarat_round AS r WHERE p_reference_kind = 11 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.blackjack_round AS r WHERE p_reference_kind = 14 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.trenduoi_session AS r WHERE p_reference_kind = 16 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.roulette_round AS r WHERE p_reference_kind = 17 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.aviator_round AS r WHERE p_reference_kind = 18 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.xeng_round AS r WHERE p_reference_kind = 22 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.sunrong_round AS r WHERE p_reference_kind = 20 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.xidach_round AS r WHERE p_reference_kind = 23 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.qilin_round AS r WHERE p_reference_kind = 26 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.coup_round AS r WHERE p_reference_kind = 29 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.keno_round AS r WHERE p_reference_kind = 21 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.lode_draw AS r WHERE p_reference_kind = 13 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.slot_spin AS r WHERE p_reference_kind = 15 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.slot_gamble AS r WHERE p_reference_kind = 19 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.cc30_slot_session AS r WHERE p_reference_kind = 25 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.chan_round AS r WHERE p_reference_kind = 28 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.banca_session AS r WHERE p_reference_kind = 30 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.card_round AS r WHERE p_reference_kind = 3 AND r.id = ANY (p_round_ids)) AS g
                ON g.id = t.reference_id
              JOIN ledger.entry AS e ON e.transaction_id = t.id
              JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = 1
             WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids)
             GROUP BY a.owner_id, g.game_id
        ), said AS (
            SELECT p.player_id, p.game_id, sum(p.staked) AS staked, sum(p.staked + p.won - p.lost) AS returned,
                   array_agg(DISTINCT p.round_id ORDER BY p.round_id) AS rounds
              FROM report.round_positions('-infinity'::timestamptz, 'infinity'::timestamptz) AS p
             WHERE p.reference_kind = p_reference_kind AND p.round_id = ANY (p_round_ids)
             GROUP BY p.player_id, p.game_id
        )
        SELECT coalesce(o.player_id, s.player_id) AS player_id, coalesce(o.game_id, s.game_id) AS game_id,
               array_to_string(coalesce(o.rounds, s.rounds), ', ') AS rounds,
               coalesce(o.debited, 0) AS debited, coalesce(o.credited, 0) AS credited,
               coalesce(s.staked, 0) AS staked, coalesce(s.returned, 0) AS returned
          FROM posted AS o
          FULL JOIN said AS s ON s.player_id = o.player_id AND s.game_id = o.game_id
         WHERE coalesce(o.debited, 0) <> coalesce(s.staked, 0) OR coalesce(o.credited, 0) <> coalesce(s.returned, 0)
         ORDER BY 1, 2
         LIMIT 1) AS x;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: player %, game %, round(s) %: the rounds'' ledger transactions debited its main account % and credited it %, its positions say % staked and % returned — the money did not move as the rows say; nothing is compacted',
                        p_run, bad.player_id, bad.game_id, bad.rounds, bad.debited, bad.credited, bad.staked, bad.returned
            USING ERRCODE = 'LDG08';
    END IF;

    -- What will go, counted before anything goes.
    SELECT count(*) INTO n_transactions
      FROM ledger.transaction AS t
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);

    SELECT count(*), count(*) FILTER (WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids))
      INTO n_entries, n_escrow_entries
      FROM ledger.transaction AS t
      JOIN ledger.entry AS e ON e.transaction_id = t.id
      JOIN ledger.account AS a ON a.id = e.account_id
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);

    SELECT count(*) INTO n_escrows
      FROM ledger.account AS a
     WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids);

    IF p_reference_kind = 2 THEN
        SELECT jsonb_build_object(
                   'game.bet',          (SELECT count(*) FROM game.bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.round_player', (SELECT count(*) FROM game.round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.round_side',   (SELECT count(*) FROM game.round_side AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.crowd_chunk',  (SELECT count(*) FROM game.crowd_chunk AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 5 THEN
        SELECT jsonb_build_object(
                   'game.sicbo_bet',          (SELECT count(*) FROM game.sicbo_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round_gate',   (SELECT count(*) FROM game.sicbo_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round_player', (SELECT count(*) FROM game.sicbo_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 7 THEN
        SELECT jsonb_build_object(
                   'game.baucua_bet',          (SELECT count(*) FROM game.baucua_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baucua_round_gate',   (SELECT count(*) FROM game.baucua_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baucua_round_player', (SELECT count(*) FROM game.baucua_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baucua_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 12 THEN
        SELECT jsonb_build_object(
                   'game.rongho_bet',          (SELECT count(*) FROM game.rongho_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.rongho_round_gate',   (SELECT count(*) FROM game.rongho_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.rongho_round_player', (SELECT count(*) FROM game.rongho_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.rongho_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 17 THEN
        SELECT jsonb_build_object(
                   'game.roulette_bet',          (SELECT count(*) FROM game.roulette_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_cancel',       (SELECT count(*) FROM game.roulette_cancel AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_round_gate',   (SELECT count(*) FROM game.roulette_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_round_player', (SELECT count(*) FROM game.roulette_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 11 THEN
        SELECT jsonb_build_object(
                   'game.baccarat_bet',          (SELECT count(*) FROM game.baccarat_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baccarat_round_gate',   (SELECT count(*) FROM game.baccarat_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baccarat_round_player', (SELECT count(*) FROM game.baccarat_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baccarat_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 14 THEN
        SELECT jsonb_build_object(
                   'game.blackjack_hand',         (SELECT count(*) FROM game.blackjack_hand AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.blackjack_pair_bet',     (SELECT count(*) FROM game.blackjack_pair_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.blackjack_round_player', (SELECT count(*) FROM game.blackjack_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.blackjack_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 16 THEN
        SELECT jsonb_build_object(
                   'game.trenduoi_result_override', (SELECT count(*) FROM game.trenduoi_result_override AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.trenduoi_step',            (SELECT count(*) FROM game.trenduoi_step AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.trenduoi_session',         asked)
          INTO game_rows;
    ELSIF p_reference_kind = 18 THEN
        SELECT jsonb_build_object(
                   'game.aviator_bet',   (SELECT count(*) FROM game.aviator_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.aviator_round', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 22 THEN
        SELECT jsonb_build_object(
                   'game.xeng_bet',          (SELECT count(*) FROM game.xeng_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xeng_round_gate',   (SELECT count(*) FROM game.xeng_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xeng_round_player', (SELECT count(*) FROM game.xeng_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xeng_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 20 THEN
        SELECT jsonb_build_object(
                   'game.sunrong_bet',          (SELECT count(*) FROM game.sunrong_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sunrong_round_gate',   (SELECT count(*) FROM game.sunrong_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sunrong_round_player', (SELECT count(*) FROM game.sunrong_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sunrong_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 23 THEN
        SELECT jsonb_build_object(
                   'game.xidach_bet',          (SELECT count(*) FROM game.xidach_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_guest_bet',    (SELECT count(*) FROM game.xidach_guest_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_move',         (SELECT count(*) FROM game.xidach_move AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_hand',         (SELECT count(*) FROM game.xidach_hand AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_round_player', (SELECT count(*) FROM game.xidach_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 26 THEN
        SELECT jsonb_build_object(
                   'game.qilin_bet',          (SELECT count(*) FROM game.qilin_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.qilin_round_gate',   (SELECT count(*) FROM game.qilin_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.qilin_round_player', (SELECT count(*) FROM game.qilin_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.qilin_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 29 THEN
        SELECT jsonb_build_object(
                   'game.coup_move',  (SELECT count(*) FROM game.coup_move AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.coup_round', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 21 THEN
        SELECT jsonb_build_object(
                   'game.keno_bet',          (SELECT count(*) FROM game.keno_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_ticket',       (SELECT count(*) FROM game.keno_ticket AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_round_gate',   (SELECT count(*) FROM game.keno_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_round_player', (SELECT count(*) FROM game.keno_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 13 THEN
        SELECT jsonb_build_object(
                   'game.lode_ticket', (SELECT count(*) FROM game.lode_ticket AS x WHERE x.draw_id = ANY (p_round_ids)),
                   'game.lode_draw',   asked)
          INTO game_rows;
    ELSIF p_reference_kind = 15 THEN
        SELECT jsonb_build_object('game.slot_spin', asked) INTO game_rows;
    ELSIF p_reference_kind = 19 THEN
        SELECT jsonb_build_object(
                   'game.slot_gamble_step', (SELECT count(*) FROM game.slot_gamble_step AS x WHERE x.gamble_id = ANY (p_round_ids)),
                   'game.slot_gamble',      asked)
          INTO game_rows;
    ELSIF p_reference_kind = 25 THEN
        SELECT jsonb_build_object(
                   'game.cc30_slot_force',   (SELECT count(*) FROM game.cc30_slot_force AS x WHERE x.applied_session_id = ANY (p_round_ids)),
                   'game.cc30_slot_step',    (SELECT count(*) FROM game.cc30_slot_step AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.cc30_slot_session', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 28 THEN
        SELECT jsonb_build_object(
                   'game.chan_move',       (SELECT count(*) FROM game.chan_move AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.chan_steer',      (SELECT count(*) FROM game.chan_steer AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.chan_round_seat', (SELECT count(*) FROM game.chan_round_seat AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.chan_round',      asked)
          INTO game_rows;
    ELSIF p_reference_kind = 30 THEN
        SELECT jsonb_build_object(
                   'game.banca_kill',    (SELECT count(*) FROM game.banca_kill AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_award',   (SELECT count(*) FROM game.banca_award AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_pop',     (SELECT count(*) FROM game.banca_pop AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_cannon_shot', (SELECT count(*) FROM game.banca_cannon_shot AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_cannon',  (SELECT count(*) FROM game.banca_cannon AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_bullet',  (SELECT count(*) FROM game.banca_bullet AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_batch',   (SELECT count(*) FROM game.banca_batch AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_session', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 6 THEN
        SELECT jsonb_build_object(
                   'game.xocdia_bet',          (SELECT count(*) FROM game.xocdia_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xocdia_round_gate',   (SELECT count(*) FROM game.xocdia_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xocdia_round_player', (SELECT count(*) FROM game.xocdia_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xocdia_round',        asked)
          INTO game_rows;
    ELSE
        SELECT jsonb_build_object(
                   'game.card_round_seat', (SELECT count(*) FROM game.card_round_seat AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.card_round',      asked)
          INTO game_rows;
    END IF;

    INSERT INTO ledger.compaction_batch (run_id, reference_kind, rounds, first_round_id, last_round_id, ended_from, ended_until,
                                         transactions, entries, escrow_entries, escrows, rows_deleted)
    VALUES (p_run, p_reference_kind, asked, first_round, last_round, ended_from, ended_until,
            n_transactions, n_entries, n_escrow_entries, n_escrows, game_rows)
    RETURNING id INTO batch;

    -- What leaves each account, per game: the record that keeps balance = compacted + remaining entries.
    INSERT INTO ledger.compaction_account (batch_id, account_id, game_id, debited, credited, entries, first_seq, last_seq)
    SELECT batch, e.account_id, g.game_id,
           coalesce(sum(-e.amount) FILTER (WHERE e.amount < 0), 0),
           coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0),
           count(*), min(e.account_seq), max(e.account_seq)
      FROM ledger.transaction AS t
      JOIN (SELECT r.id, r.game_id FROM game.round AS r WHERE p_reference_kind = 2 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.sicbo_round AS r WHERE p_reference_kind = 5 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.xocdia_round AS r WHERE p_reference_kind = 6 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.baucua_round AS r WHERE p_reference_kind = 7 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.rongho_round AS r WHERE p_reference_kind = 12 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.baccarat_round AS r WHERE p_reference_kind = 11 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.blackjack_round AS r WHERE p_reference_kind = 14 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.trenduoi_session AS r WHERE p_reference_kind = 16 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.roulette_round AS r WHERE p_reference_kind = 17 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.aviator_round AS r WHERE p_reference_kind = 18 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.xeng_round AS r WHERE p_reference_kind = 22 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.sunrong_round AS r WHERE p_reference_kind = 20 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.xidach_round AS r WHERE p_reference_kind = 23 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.qilin_round AS r WHERE p_reference_kind = 26 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.coup_round AS r WHERE p_reference_kind = 29 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.keno_round AS r WHERE p_reference_kind = 21 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.lode_draw AS r WHERE p_reference_kind = 13 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.slot_spin AS r WHERE p_reference_kind = 15 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.slot_gamble AS r WHERE p_reference_kind = 19 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.cc30_slot_session AS r WHERE p_reference_kind = 25 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.chan_round AS r WHERE p_reference_kind = 28 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.banca_session AS r WHERE p_reference_kind = 30 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.card_round AS r WHERE p_reference_kind = 3 AND r.id = ANY (p_round_ids)) AS g
        ON g.id = t.reference_id
      JOIN ledger.entry AS e ON e.transaction_id = t.id
      JOIN ledger.account AS a ON a.id = e.account_id
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids)
       AND NOT (a.kind IS NOT DISTINCT FROM escrow_kind AND a.owner_id = ANY (p_round_ids))
     GROUP BY e.account_id, g.game_id;

    -- Whole transactions sum to zero and every escrow that goes is empty: what is recorded sums to zero too.
    SELECT coalesce(sum(c.credited - c.debited), 0), coalesce(sum(c.entries), 0)
      INTO imbalance, recorded
      FROM ledger.compaction_account AS c
     WHERE c.batch_id = batch;
    IF imbalance <> 0 OR recorded + n_escrow_entries <> n_entries THEN
        RAISE EXCEPTION 'batch % of run %: what it records sums to % (entries recorded % + escrow % of %)',
                        batch, p_run, imbalance, recorded, n_escrow_entries, n_entries
            USING ERRCODE = 'LDG08';
    END IF;

    -- Then it goes: the game's rows (children first), the ledger's, the escrows, the rounds. Each delete removes
    -- exactly what was counted.
    FOR game_table, counted IN
        SELECT k, v::integer
          FROM jsonb_each_text(game_rows) AS j(k, v)
         ORDER BY CASE k WHEN 'game.bet' THEN 1 WHEN 'game.sicbo_bet' THEN 1 WHEN 'game.card_round_seat' THEN 1
                         WHEN 'game.baucua_bet' THEN 1 WHEN 'game.xocdia_bet' THEN 1 WHEN 'game.rongho_bet' THEN 1
                         WHEN 'game.baccarat_bet' THEN 1
                         WHEN 'game.blackjack_hand' THEN 1 WHEN 'game.blackjack_pair_bet' THEN 1
                         WHEN 'game.blackjack_round_player' THEN 3
                         WHEN 'game.roulette_bet' THEN 1 WHEN 'game.roulette_cancel' THEN 2 WHEN 'game.roulette_round_gate' THEN 3 WHEN 'game.roulette_round_player' THEN 4
                         WHEN 'game.aviator_bet' THEN 1
                         WHEN 'game.xeng_bet' THEN 1 WHEN 'game.xeng_round_gate' THEN 2 WHEN 'game.xeng_round_player' THEN 3
                         WHEN 'game.sunrong_bet' THEN 1 WHEN 'game.sunrong_round_gate' THEN 2 WHEN 'game.sunrong_round_player' THEN 3
                         WHEN 'game.xidach_bet' THEN 1 WHEN 'game.xidach_guest_bet' THEN 1 WHEN 'game.xidach_move' THEN 1 WHEN 'game.xidach_hand' THEN 1 WHEN 'game.xidach_round_player' THEN 2
                         WHEN 'game.chan_move' THEN 1 WHEN 'game.chan_round_seat' THEN 1 WHEN 'game.chan_steer' THEN 1
                         WHEN 'game.qilin_bet' THEN 1 WHEN 'game.qilin_round_gate' THEN 2 WHEN 'game.qilin_round_player' THEN 3
                         WHEN 'game.coup_move' THEN 1
                         WHEN 'game.keno_bet' THEN 1 WHEN 'game.keno_ticket' THEN 2 WHEN 'game.keno_round_gate' THEN 3 WHEN 'game.keno_round_player' THEN 4
                         WHEN 'game.lode_ticket' THEN 1
                         WHEN 'game.cc30_slot_force' THEN 1 WHEN 'game.cc30_slot_step' THEN 2
                         WHEN 'game.banca_kill' THEN 1 WHEN 'game.banca_award' THEN 1 WHEN 'game.banca_cannon_shot' THEN 2 WHEN 'game.banca_cannon' THEN 3
                         WHEN 'game.banca_pop' THEN 4 WHEN 'game.banca_bullet' THEN 5 WHEN 'game.banca_batch' THEN 6
                         WHEN 'game.round_player' THEN 2 WHEN 'game.sicbo_round_gate' THEN 2 WHEN 'game.baucua_round_gate' THEN 2 WHEN 'game.xocdia_round_gate' THEN 2 WHEN 'game.rongho_round_gate' THEN 2 WHEN 'game.baccarat_round_gate' THEN 2
                         WHEN 'game.round_side' THEN 3 WHEN 'game.sicbo_round_player' THEN 3 WHEN 'game.baucua_round_player' THEN 3 WHEN 'game.xocdia_round_player' THEN 3 WHEN 'game.rongho_round_player' THEN 3 WHEN 'game.baccarat_round_player' THEN 3
                         WHEN 'game.crowd_chunk' THEN 4
                         ELSE 9 END
    LOOP
        IF game_table IN ('game.round', 'game.sicbo_round', 'game.baucua_round', 'game.xocdia_round', 'game.rongho_round', 'game.lode_draw', 'game.baccarat_round', 'game.blackjack_round', 'game.slot_spin', 'game.trenduoi_session', 'game.roulette_round', 'game.aviator_round', 'game.slot_gamble', 'game.keno_round', 'game.xeng_round', 'game.sunrong_round', 'game.qilin_round', 'game.coup_round', 'game.xidach_round', 'game.cc30_slot_session', 'game.chan_round', 'game.banca_session', 'game.card_round') THEN
            CONTINUE;  -- the rounds go last, after the ledger
        END IF;

        -- A Lô Đề ticket names its draw by draw_id, Trên Dưới's rows, a cc30 slot's steps and a Bắn Cá session's catches, awards,
        -- frog guns and their shots, pops, bullets and batches their session by session_id, a cc30 slot's applied orders theirs by applied_session_id, an X2's picks their
        -- gamble by gamble_id; every other child its round by round_id.
        EXECUTE format('DELETE FROM %s AS x WHERE x.%I = ANY ($1)', game_table,
                       CASE game_table WHEN 'game.lode_ticket' THEN 'draw_id' WHEN 'game.trenduoi_step' THEN 'session_id' WHEN 'game.trenduoi_result_override' THEN 'session_id' WHEN 'game.slot_gamble_step' THEN 'gamble_id' WHEN 'game.cc30_slot_step' THEN 'session_id' WHEN 'game.cc30_slot_force' THEN 'applied_session_id' WHEN 'game.banca_kill' THEN 'session_id' WHEN 'game.banca_award' THEN 'session_id' WHEN 'game.banca_pop' THEN 'session_id' WHEN 'game.banca_cannon_shot' THEN 'session_id' WHEN 'game.banca_cannon' THEN 'session_id' WHEN 'game.banca_bullet' THEN 'session_id' WHEN 'game.banca_batch' THEN 'session_id' ELSE 'round_id' END)
            USING p_round_ids;
        GET DIAGNOSTICS deleted = ROW_COUNT;
        IF deleted <> counted THEN
            RAISE EXCEPTION 'batch % of run %: % rows of % deleted, % counted', batch, p_run, deleted, game_table, counted
                USING ERRCODE = 'LDG08';
        END IF;
    END LOOP;

    DELETE FROM ledger.entry AS e
     USING ledger.transaction AS t
     WHERE e.transaction_id = t.id AND t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> n_entries THEN
        RAISE EXCEPTION 'batch % of run %: % entries deleted, % counted', batch, p_run, deleted, n_entries USING ERRCODE = 'LDG08';
    END IF;

    DELETE FROM ledger.transaction AS t WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> n_transactions THEN
        RAISE EXCEPTION 'batch % of run %: % transactions deleted, % counted', batch, p_run, deleted, n_transactions USING ERRCODE = 'LDG08';
    END IF;

    IF escrow_kind IS NOT NULL THEN
        DELETE FROM ledger.account AS a WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids);
        GET DIAGNOSTICS deleted = ROW_COUNT;
        IF deleted <> n_escrows THEN
            RAISE EXCEPTION 'batch % of run %: % escrow accounts deleted, % counted', batch, p_run, deleted, n_escrows USING ERRCODE = 'LDG08';
        END IF;
    END IF;

    IF p_reference_kind = 2 THEN
        DELETE FROM game.round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 5 THEN
        DELETE FROM game.sicbo_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 7 THEN
        DELETE FROM game.baucua_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 6 THEN
        DELETE FROM game.xocdia_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 12 THEN
        DELETE FROM game.rongho_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 17 THEN
        DELETE FROM game.roulette_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 11 THEN
        DELETE FROM game.baccarat_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 14 THEN
        DELETE FROM game.blackjack_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 16 THEN
        DELETE FROM game.trenduoi_session AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 18 THEN
        DELETE FROM game.aviator_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 22 THEN
        DELETE FROM game.xeng_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 20 THEN
        DELETE FROM game.sunrong_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 23 THEN
        DELETE FROM game.xidach_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 26 THEN
        DELETE FROM game.qilin_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 29 THEN
        DELETE FROM game.coup_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 21 THEN
        DELETE FROM game.keno_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 13 THEN
        DELETE FROM game.lode_draw AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 15 THEN
        DELETE FROM game.slot_spin AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 25 THEN
        DELETE FROM game.cc30_slot_session AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 19 THEN
        DELETE FROM game.slot_gamble AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 28 THEN
        DELETE FROM game.chan_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 30 THEN
        DELETE FROM game.banca_session AS r WHERE r.id = ANY (p_round_ids);
    ELSE
        -- Its hold's answer stays: the tombstone that refuses the round id to a hold sent again (THIET-KE-P7B §3).
        DELETE FROM game.card_round AS r WHERE r.id = ANY (p_round_ids);
    END IF;
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> asked THEN
        RAISE EXCEPTION 'batch % of run %: % rounds deleted, % asked', batch, p_run, deleted, asked USING ERRCODE = 'LDG08';
    END IF;

    RETURN batch;
END
$$;
