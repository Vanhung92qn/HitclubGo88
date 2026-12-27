-- V1007: a round's visible half may be the dice IN BRACKETS (ticket 37; docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §7.2-7.3).
--
-- Sicbo Dragon (2407) commits to "[d1-d2-d3]", seven characters, because its history popup splits that one field at exactly
-- seven (HistoryPopup3998.js:551-559) and its copy button yields the two halves joined. The commitment is the family's and
-- binds as before — md5 = md5(key_r || '|' || result_key), with the dice inside key_r —, only its spelling differs
-- (Games.Sicbo.Commitment.BracketedKeyRLength). V554's check allows 5 (the dice of 407 and Live) and 12 (a round opened
-- 2026-12-08..10, still read back); 7 joins them.
--
-- Nothing is rewritten: every row standing has a key_r of 5 or 12, which this still allows, so the constraint validates as it
-- is swapped. The character class is V554's, verbatim — "[" and "]" are in it already ("]" first after "[", "-" last, POSIX,
-- no early close) — and nothing else of the commitment changes.
ALTER TABLE game.sicbo_round DROP CONSTRAINT ck_sicbo_round_key_r;
ALTER TABLE game.sicbo_round ADD CONSTRAINT ck_sicbo_round_key_r CHECK (
    char_length(key_r) IN (5, 7, 12)
    AND key_r ~ '^[]![#$%&()*+,0-9;<=>@A-Z^_a-z{}~-]+$');
