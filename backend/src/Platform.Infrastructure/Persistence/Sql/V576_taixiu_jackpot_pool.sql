-- Tai Xiu (100): its virtual jackpot's pool row, for the gen-B portals (docs/cong/go88/THIET-KE-SOCKET-MINI.md section 4, step 4;
-- the owner chose "Theo de xuat" 2026-12-13: a virtual jackpot with the admin's pop, docs/THIET-KE-HU.md model A version 2). The
-- gen-B clients show a pool beside the game in every result (tJpV of 1003, TXC:729) and in the window's snapshot (1005); the Sunwin
-- client has no such field, and its wire never tells this row (TaiXiuSunwinWire.ShowsJackpot: false). V576: the migration number
-- the lead assigned (not the pool's numbers, below); its stamp (20261212221000) sorts after every stamp production had applied when
-- it was written (20261212220000, V575's).
--
-- 🔴 A STATE ROW, NOT MONEY (THIET-KE-HU section 8, the lead's G.5 of 2026-12-14). The row is a number shown beside the game in
-- game.jackpot_pool (V031): no ledger account is made for it, it has no balance, no opening posting is written, the house's money
-- and the reconciliation are untouched. Unlike game.slot_pool (V571): that is a REAL jackpot's configuration, whose ledger account
-- the first spin of its game makes (V571_kimcuong_anytwo.sql:12-13). Nothing pops it yet: no asker serves 100, and the admin's default ask
-- (game.admin_ask_baucua_jackpot) finds no Bau Cua round under 100. Its growth and its pop come with step 4 of the plan (C4: V577).
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals, and nothing here asks which portal it runs on
-- (CLAUDE.md section 9). Every reader of game.jackpot_pool asks for its own game, so a database whose wire does not show it never
-- reads it.
--
--   * the pool: seed 1,000,000,000, 100 basis points of every round's stakes, cap 50,000,000,000 - the lane's proposal, pending
--     the owner (asked 2026-12-14): numbers the owner picks before the merge are written here; after it, by a later migration.
--
-- Live-safe: one new row, no table altered, nothing a running round reads or holds is locked.

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at)
VALUES (100, 1000000000, 1000000000, 100, 50000000000, now());
