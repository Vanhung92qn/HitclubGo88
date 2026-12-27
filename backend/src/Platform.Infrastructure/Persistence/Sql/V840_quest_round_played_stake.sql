-- lobby.quest_round.stake is what the player PLAYED, never what merely left its account (ticket 06, package 1b; the lead, 2026-12-27).
-- V840, over V775's quests.
--
-- A round whose stake came back inside it — Tài Xỉu's balancing when nobody took the other side — played nothing: the all-games history
-- shows "Cược 0" for it (GameHistory.ReadAllGamesAsync), and a quest "cược đủ N xu" (measure 2) must not count it either, or the promotion
-- budget pays a reward for money that never stood against anything. The round is still a round played (measure 1, measure 3): its row is
-- written as before, with 0 of it staked — which the stake's CHECK forbade.
--
-- Only the lower bound moves: 1 → 0. Rows written before this (24/12 on) hold what left the account, the balancing's refund in it; they are
-- a handful of Tài Xỉu rounds and are left as they are — the ledger, not this table, says what a round moved, and nothing here is rewritten
-- (the assert-only trigger trg_quest_round_refuse_change forbids it).
--
-- Live: one CHECK dropped and one added on a small table (a brief ACCESS EXCLUSIVE lock and one scan of it); no row touched, no grant, no
-- trigger changed.

ALTER TABLE lobby.quest_round DROP CONSTRAINT ck_quest_round_stake;

ALTER TABLE lobby.quest_round ADD CONSTRAINT ck_quest_round_stake CHECK (stake BETWEEN 0 AND 9007199254740991);
