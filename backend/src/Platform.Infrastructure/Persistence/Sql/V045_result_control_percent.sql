-- "Auto thua" becomes a DIAL: how gently the house leans (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2). The owner's ask
-- (2026-10-26): a long-term "cắn dần nhẹ nhàng" — force the least-money result in a PERCENTAGE of rounds, not every round.
-- 0 = off (the crypto roll stands), 100 = the old hard auto-lose, in between = a gentle long-term edge.
--
-- A new NOT NULL column with a constant default: metadata-only on PostgreSQL 11+, no table rewrite (and the table is tiny
-- anyway). Column-level grants for backoffice_app as V044 (SELECT is table-level, already covers the new column); the game
-- host reads it. The old boolean game.result_control.auto_lose is KEPT so a host of the previous image (which reads it)
-- still behaves during the blue/green overlap; the admin host writes both in step (auto_lose = auto_lose_percent > 0). A
-- later migration may drop auto_lose once no running host reads it.
--
-- Live-safe (LiveMigration): ADD COLUMN with a constant default + a CHECK on the new column + grants — no lock a running
-- round holds beyond a brief metadata lock. Numbered V045 (V044 result_control).

ALTER TABLE game.result_control ADD COLUMN auto_lose_percent smallint NOT NULL DEFAULT 0;
ALTER TABLE game.result_control ADD CONSTRAINT ck_result_control_percent CHECK (auto_lose_percent BETWEEN 0 AND 100);

GRANT INSERT (auto_lose_percent) ON game.result_control TO backoffice_app;
GRANT UPDATE (auto_lose_percent) ON game.result_control TO backoffice_app;
