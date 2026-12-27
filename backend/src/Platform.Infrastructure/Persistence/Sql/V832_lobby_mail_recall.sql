-- ===================================================================================================
-- V832 — Recalling a mail the admin sent (ticket 01 of batch 4, item 4; V480 built the orders).
--
-- A send order (kind 3) fans a mail out to one player, to a list or to everybody, one row per recipient in
-- game.lobby_mail_delivery. Taking it back is a new order kind 4 naming that send: the worker hides every mail it wrote
-- (lobby.mail.deleted_at, as the player's own delete does — nothing is ever deleted) and tells each player's lobbies, so a
-- bell lit by the mail falls by itself.
--
-- recalled_at on the delivery marker is what makes it resumable and exactly-once: the next batch is the deliveries of the
-- named send that have none, so a restart never hides a mail twice and never loses one (CLAUDE.md rule 3).
-- ===================================================================================================

ALTER TABLE game.lobby_mail_delivery ADD COLUMN recalled_at timestamptz;

-- The send a recall takes back. A recall of a recall is refused by the function, not here: a CHECK cannot look at another row.
ALTER TABLE game.lobby_post_order ADD COLUMN target_order_id bigint REFERENCES game.lobby_post_order (id);

ALTER TABLE game.lobby_post_order DROP CONSTRAINT ck_lobby_post_order_kind;
ALTER TABLE game.lobby_post_order ADD CONSTRAINT ck_lobby_post_order_kind CHECK (kind IN (1, 2, 3, 4));

-- Recall a mail: just the send it takes back; nothing else. The three older kinds carry no target_order_id.
ALTER TABLE game.lobby_post_order ADD CONSTRAINT ck_lobby_post_order_recall CHECK (
    CASE kind
        WHEN 4 THEN target_order_id IS NOT NULL
                    AND title IS NULL AND content IS NULL AND url IS NULL AND target_news_id IS NULL
                    AND audience IS NULL AND usernames IS NULL
        ELSE target_order_id IS NULL
    END);

-- The worker's pick (ix_lobby_post_order_to_carry_out) already covers kind 4. This one is the recall's own batch: the
-- deliveries of a send still to hide, in id order.
CREATE INDEX ix_lobby_mail_delivery_to_recall ON game.lobby_mail_delivery (order_id, player_id) WHERE recalled_at IS NULL;

-- ---------------------------------------------------------------------------------------------------
-- The admin's write: one order per request id, as V480's three (SECURITY DEFINER, owned by news_mail_writer).
--   NWS01: the request id is an order already, with another content.
--   NWS02: the named order is not a mail send of this panel — nothing to take back.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.admin_order_recall_mail(p_request uuid, p_order bigint, p_by text)
    RETURNS bigint LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE made bigint;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.lobby_post_order AS a WHERE a.id = p_order AND a.kind = 3) THEN
        RAISE EXCEPTION 'order % is not a mail send', p_order USING ERRCODE = 'NWS02';
    END IF;

    INSERT INTO game.lobby_post_order (request_id, kind, target_order_id, created_by)
    VALUES (p_request, 4, p_order, p_by)
    ON CONFLICT (request_id) DO NOTHING RETURNING id INTO made;
    IF made IS NOT NULL THEN RETURN made; END IF;

    SELECT a.id INTO made FROM game.lobby_post_order AS a
     WHERE a.request_id = p_request AND a.kind = 4 AND a.target_order_id = p_order AND a.created_by = p_by;
    IF made IS NULL THEN
        RAISE EXCEPTION 'request % is already an order with another content', p_request USING ERRCODE = 'NWS01';
    END IF;
    RETURN made;
END;
$$;

-- The page shows what a send came to and whether it was taken back: the list carries the recall's target and, for a send, how
-- many of its mails are hidden.
CREATE OR REPLACE FUNCTION game.admin_lobby_post_list(p_id bigint, p_before bigint, p_limit integer)
    RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT coalesce(jsonb_agg(o.line ORDER BY o.id DESC), '[]'::jsonb)
      FROM (SELECT a.id, jsonb_build_object(
                   'id', a.id, 'kind', a.kind, 'title', a.title, 'content', a.content, 'url', a.url,
                   'targetNewsId', a.target_news_id, 'targetOrderId', a.target_order_id,
                   'audience', a.audience, 'usernames', a.usernames,
                   'status', a.status, 'note', a.note, 'newsId', a.news_id, 'notFound', a.not_found,
                   'createdBy', a.created_by, 'createdAt', a.created_at, 'doneAt', a.done_at,
                   'sentCount', (SELECT count(*) FROM game.lobby_mail_delivery AS d WHERE d.order_id = a.id),
                   'recalledCount', (SELECT count(*) FROM game.lobby_mail_delivery AS d
                                      WHERE d.order_id = a.id AND d.recalled_at IS NOT NULL)) AS line
              FROM game.lobby_post_order AS a
             WHERE (p_id IS NULL OR a.id = p_id)
               AND (p_before IS NULL OR a.id < p_before)
             ORDER BY a.id DESC
             LIMIT greatest(1, least(coalesce(p_limit, 50), 200))) AS o
$$;

-- ===================================================================================================
-- The roles, as V480 set them for the three older kinds.
-- ===================================================================================================

GRANT INSERT (target_order_id) ON game.lobby_post_order TO news_mail_writer;
GRANT SELECT (target_order_id) ON game.lobby_post_order TO news_mail_writer;
ALTER FUNCTION game.admin_order_recall_mail(uuid, bigint, text) OWNER TO news_mail_writer;
REVOKE ALL ON FUNCTION game.admin_order_recall_mail(uuid, bigint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_order_recall_mail(uuid, bigint, text) TO backoffice_app;

-- admin_lobby_post_list is replaced, not created: CREATE OR REPLACE keeps its owner (admin_board_reader) and its grants.

-- The worker needs no new grant: V480 gave it SELECT on the whole order table (the new column with it), SELECT, INSERT and
-- UPDATE on the delivery markers (recalled_at with them), UPDATE of the order's outcome columns, and it writes lobby.mail (V035).
