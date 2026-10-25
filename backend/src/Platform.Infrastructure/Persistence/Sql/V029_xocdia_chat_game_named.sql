-- Xoc Dia's chat lines name their game (docs/THIET-KE-XOC-DIA.md section 12): V027 added game.xocdia_chat.game_id with
-- DEFAULT 14 so that the lines written before it - and those of the colour still serving while it applied - were Tu
-- Linh's. Every colour since V027 names the game of each line (XocDiaChatStore), so the default is a trap only: a line
-- that forgot its game would be filed as Tu Linh's, a classic table's (gid 9) among them. Without it such a line is
-- refused by the NOT NULL. Metadata only: no row is rewritten; the table's lock is held for a moment and, like every
-- migration, gives way to a running game's statement instead of queueing it (LiveMigration).

ALTER TABLE game.xocdia_chat ALTER COLUMN game_id DROP DEFAULT;
