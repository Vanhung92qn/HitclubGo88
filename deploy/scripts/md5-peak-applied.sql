-- After deploying V773 (Phiếu B M4): every game host applies V773's version, none refused it. Read-only; run on each portal with psql
-- a few minutes after the migrator (the version holds 90 s after it ran; a host reads the settings again within its read period).
-- Each host's row should read applied = v773 and refused empty. No v773 at all: the migrator's log says why (a NOTICE: the owner had
-- changed 2100's guests and top by hand, nothing to do).
SELECT h.host, h.applied_version AS applied, h.newest_seen, h.refused, h.seen_at,
       (SELECT max(v.version) FROM game.bot_settings_version AS v WHERE v.note = 'gid 2100: Tài Xỉu MD5 at its peak, its virtual top (V773)') AS v773,
       (SELECT v.effective_at FROM game.bot_settings_version AS v WHERE v.note = 'gid 2100: Tài Xỉu MD5 at its peak, its virtual top (V773)') AS v773_holds_at
  FROM game.bot_settings_host AS h
 ORDER BY h.host;
