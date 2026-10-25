// The Bầu Cua sockets as the harness hears them (baucua-flow.mjs): both are JSON text, one array a frame — Lộc Thú (gid
// 16) on the Dual socket /ws/dual (DualSocket.ts:79 JSON.parse; docs/HOP-DONG-DUAL.md), the classic game (gid 12) on its own
// /ws/bc (GameNetworkBauCuaHandler.ts:40, 100; docs/HOP-DONG-BAU-CUA.md §9). The client's frames:
//   [1, zone, …]                      LogIn — 🔴 its username, password and signature are NEVER kept: the zone alone
//   [3, zone, rid, pwd]               JoinRoom (classic)        [4, zone, rid]   LeaveRoom (classic: rid -1)
//   [5, zone, rid, {cmd, …}]          a room's request (classic: 1101 bets, 102 chat, 1106)
//   [6, zone, plugin, {cmd, …}]       a zone's request (Lộc Thú: 1950, 900, 102 …; classic: 307 quick play)
//   [7, zone, n, 0]                   ping
// The server's:
//   [5, {cmd, …}]                     an extension frame: every game message (Lộc Thú's carry gid 16)
//   [1, true|false, …]  [3, true|false, 0, rid, words]  [4, true|false, 0, 0, 0, words]  [6, n]  …   the rest, as they are
// Anything else — a binary frame, text that is not a JSON array — is an error, never dropped in silence. 🔴 An error of the
// CLIENT's frames keeps no text of the frame, only its length: a LogIn the harness could not read is still a LogIn, and its
// password must reach no message, log line, error or artifact. The server's frames carry no credential: a short preview.
// Tested by baucua-frames.test.mjs (node --test).

const utf8 = new TextDecoder('utf-8', { fatal: true });

/** What an error keeps of a frame: the server's, a preview; the client's, its length and nothing of its text. */
const seen = (direction, text) => (direction === 'in' ? { text: text.slice(0, 200) } : { length: text.length });

/** One frame of either direction ('out' the client's, 'in' the server's) as a message, or {kind: 'error', …}. */
export function decodeFrame(direction, payload) {
  if (typeof payload !== 'string') {
    // Playwright hands a text frame over as a string; a Buffer is a binary frame, which neither socket ever carries.
    let text;
    try {
      text = utf8.decode(payload instanceof Uint8Array ? payload : new Uint8Array(payload));
    } catch {
      return { kind: 'error', direction, reason: 'a binary frame that is not UTF-8' };
    }
    return { kind: 'error', direction, reason: 'a binary frame', ...seen(direction, text) };
  }
  let frame;
  try {
    frame = JSON.parse(payload);
  } catch {
    return { kind: 'error', direction, reason: 'not JSON', ...seen(direction, payload) };
  }
  if (!Array.isArray(frame) || frame.length === 0 || !Number.isInteger(frame[0])) {
    return { kind: 'error', direction, reason: 'not a frame: an array led by its type', ...seen(direction, payload) };
  }
  const type = frame[0];
  if (direction === 'out') {
    if (type === 1) return { kind: 'login', direction, type, zone: typeof frame[1] === 'string' ? frame[1] : null };
    if ((type === 5 || type === 6) && frame[3] && typeof frame[3] === 'object' && !Array.isArray(frame[3])) {
      return {
        kind: type === 5 ? 'room' : 'zone', direction, type, zone: frame[1], target: frame[2], cmd: frame[3].cmd ?? null, data: frame[3],
      };
    }
    return { kind: 'frame', direction, type, items: frame.slice(1) };
  }
  if (type === 5 && frame[1] && typeof frame[1] === 'object' && !Array.isArray(frame[1])) {
    return { kind: 'extension', direction, type, cmd: frame[1].cmd ?? null, gid: frame[1].gid ?? null, data: frame[1] };
  }
  return { kind: 'frame', direction, type, items: frame.slice(1) };
}
