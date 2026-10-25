-- Tài Xỉu's daily ranking (fetch-mini-game-ranking, docs/THIET-KE-P5.md §4.11): the rounds settled within a business day,
-- found without reading every round the game ever played.
CREATE INDEX ix_round_settled ON game.round (game_id, settled_at) WHERE status = 3;
