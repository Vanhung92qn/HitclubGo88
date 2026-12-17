#!/usr/bin/env node
// A round of Tam Hoa (602, the client's vgmn_89; docs/cong/go88/HOP-DONG-TAM-HOA.md) on a gen B portal's server WITHOUT a browser (step TH8):
// the frames the client sends, in its order, on the site e2e/genb-local.mjs makes (E2E_PHASES=tamhoa-wire), every one with the site's
// Origin. No browser: neither the client patch V-TH-1 (VA-CLIENT.md, "Chờ gói") nor a lobby tile is out yet (contract §11, §12). The hosts
// run with Tam Hoa's jackpot on (Jackpot:Games:602:Enabled), its pool at its seed.
//   1. logged in as e2e/genb-txmd5-wire.mjs logs in (profile, captcha, login, session check); both sockets open, LogIn accepted on each
//   2. 602's switch, closed as V790 brings it in, opened by the worker's game-switch as the operator opens it; a round opens
//   3. the lobby's 10001: no row under the client's gid 89 in 3 s of what it is told (contract §11: both portals dropped its jackpot table
//      lines); on the run's own database the lobby may be told nothing at all — a row under 89 would bring a 10000
//   4. 11000: the table — sid the round's counter, gS, rmT, tFB 15000, tFD 5000, p.b three gates (key v), cH, tJpV the seed; no htr before
//      a round ended; at gS 2 the round's md5 — the hash stored at its open, 64 hex — and neither rs, jpR, JNV nor p.wm (§6.1, §7)
//   5. the run's own admin host (never a portal's) sets the next result — gate 2 — by its API (login with the run's TOTP, POST
//      /api/admin/games/602/tamhoa-result); its board shows it pending and the round without a result while it takes bets
//   6. bets on a round taking bets with time to spare, its start told by 11005 {sid, md5} (or the table in its place): 11002 of 10,000 on
//      eid 2, of 5,000 on eid 1, each answered by 11002 with the three gates' running totals (§6.2); 11010 of 2,000 on eid 3 and 1,000 on
//      eid 2 answered by ONE 11002 (question 8); 11010 naming the round before refused by the error frame alone (cmd, mgs "Đã hết thời
//      gian đặt cược."), nothing moved; the ledger down by 18,000, told by a 317; 11007 tells the table 1 player, 18,000
//   7. the close: the round closed in the database with the result set (source 2, the admin's) — and nothing told: 11000 then shows gS 2,
//      the same md5, no result; an 11002 is refused "Đã hết thời gian đặt cược.", nothing moved
//   8. the payment: 11006 — sid, tFP 28000, rs {e, rs, t, b} the gate set (od 2.94 on it, 0 elsewhere; v and pc the table's per gate), p.wm
//      11,000 × 2.94 = 32,340 and p.jpV 0, jpR four reels not all alike as stored, JNV the pool after the round's 1 %, md5 the committed
//      hash. The commitment: SHA-256("#sid{drawn}key") is the md5 published at the open; rs.t is "#sid{2}key" — it hashes to the md5 only
//      when the draw was 2 —, and the round is MARKED steered (result_source 2). No frame before the 11006 told the result, the reels or the
//      round's key
//   9. the books: the gold = before − 18,000 + wm, told by a 317 (its order against the 11006 written down, §9); the round's own ledger
//      transactions — three bets and the settlement — moved the player, the round's escrow (back to 0) and the house capital, nothing else
//  10. the table again (11000): htr ending with the round; in its result phase rs, jpR, JNV, p.wm the round's; 11008 a chat line told back
//      to its writer (uid, fu, mgs); 11011: an empty jpl (no pop); 11016: the player at the table by its name, its gold, an avatar of the atlas
//  11. REST: the history vgmn_89 — the round, stake, net, Win, its stakes by eid, the gate shown, tW —; the ranking top/vgmn_89/daily/win —
//      the player's fullname and total when it won and is not a test account (DBX:39-45)
//  12. the admin's board of the round: status 3, result 2 from source 2, its reels, the player's stake and return; nothing pending; the
//      set result applied to the round
//  13. 11001 sent, the sockets closed; 602's switch closed again by the worker, read back closed
// Nothing prints a token, a password or an answer: they live in this process's variables alone.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { cmd, ledgerAccounts, movedAccounts } from './genb-socket.mjs';

const env = process.env;
const cfg = {
  base: env.BASE_URL,
  portal: env.E2E_PORTAL,
  profilePath: env.E2E_PROFILE_PATH,
  pg: env.E2E_PG,
  psql: env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe',
  username: env.E2E_USERNAME,
  password: env.E2E_PASSWORD,
  artifacts: env.E2E_ARTIFACTS_DIR,
  workerDll: env.E2E_WORKER_DLL,
  appConnection: env.E2E_APP_CONNECTION,
};
// The run's own admin host (genb-local.mjs: its database, an admin made for the run): never a portal's.
const admin = { url: env.E2E_ADMIN_URL, user: env.E2E_ADMIN_USER, password: env.E2E_ADMIN_PASSWORD, otpauth: env.E2E_ADMIN_OTPAUTH };
if (Object.values(cfg).some((v) => !v) || Object.values(admin).some((v) => !v) || !['127.0.0.1', 'localhost'].includes(new URL(admin.url).hostname)) {
  console.error('genb-tamhoa-wire.mjs is run by e2e/genb-local.mjs (E2E_PHASES=tamhoa-wire)');
  process.exit(2);
}
const GAME = 602;
const LOBBY_GID = 89;
const PLUGIN = 'dynastyWheelPlugin';
// The commands (TamHoaWire; DMS:2-11, DRH:19-71).
const SUBSCRIBE = 11000;
const LEAVE = 11001;
const BET = 11002;
const START = 11005;
const END = 11006;
const UPDATE = 11007;
const CHAT = 11008;
const REBET = 11010;
const POPS = 11011;
const PLAYERS = 11016;
const ERROR = 1;
const GATES = 3;
// The gate the admin sets (eid = gate, 1..3).
const SET = 2;
// The bets: 10,000 on gate 2 then 5,000 on gate 1 (11002); then an 11010 of 2,000 on gate 3 and 1,000 more on gate 2.
const BETS = [{ eid: 2, chip: 10_000 }, { eid: 1, chip: 5_000 }];
const REBETS = [{ eid: 3, v: 2_000 }, { eid: 2, v: 1_000 }];
const STAKED = BETS.reduce((sum, b) => sum + b.chip, 0) + REBETS.reduce((sum, b) => sum + b.v, 0);
const own = (eid) => BETS.filter((b) => b.eid === eid).reduce((sum, b) => sum + b.chip, 0) + REBETS.filter((b) => b.eid === eid).reduce((sum, b) => sum + b.v, 0);
// The contract's numbers: odds 2.94 (§2, kept as 294 hundredths), bets counted 15 s and closed 5 s before (§4), the result shown 28 s; the
// pool's seed and its 100 parts in 10,000 (§8.4).
const WIN_PERCENT = 294;
const BETTING_MS = 15_000;
const DENY_MS = 5_000;
const SHOW_MS = 28_000;
const SEED = 5_000_000;
const CONTRIBUTION_BPS = 100;
const TOO_LATE = 'Đã hết thời gian đặt cược.';
const MAIN = 1; // player_main
const TAM_HOA_ROUND = 40; // LedgerReferenceKind.TamHoaRound
const TAM_HOA_ESCROW = 78; // AccountKind.TamHoaRoundEscrow
const ADMIN_SET = 2; // ResultSource.AdminSet
const origin = new URL(cfg.base).origin;
const host = new URL(cfg.base).host;
const address = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const displayName = query(`SELECT display_name FROM identity.player WHERE id = ${playerId}`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = ${MAIN}`));
const pool = () => Number(query(`SELECT amount FROM game.jackpot_pool WHERE game_id = ${GAME}`));
const switchOpen = () => query(`SELECT open FROM game.game_switch WHERE game_id = ${GAME}`);
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
const sha256 = (text) => crypto.createHash('sha256').update(text, 'utf8').digest('hex');
function worker(args) {
  const run = spawnSync('dotnet', [cfg.workerDll, ...args], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh' },
  });
  if (run.status !== 0) throw new Error(`worker ${args[0]} (${run.status}): ${run.stdout} ${run.stderr}`);
  return run.stdout.trim();
}

// RFC 6238 with the otpauth URI's own parameters (SHA1, 6 digits, 30 s unless it says otherwise), as genb-xocdia-wire.mjs makes a code.
function totp(uri, at = Date.now()) {
  const q = new URL(uri).searchParams;
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const c of q.get('secret').replace(/=+$/, '').toUpperCase()) bits += alphabet.indexOf(c).toString(2).padStart(5, '0');
  const key = Buffer.from(bits.match(/.{8}/g).map((byte) => parseInt(byte, 2)));
  const period = Number(q.get('period') ?? 30);
  const digits = Number(q.get('digits') ?? 6);
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(at / 1000 / period)));
  const mac = crypto.createHmac((q.get('algorithm') ?? 'SHA1').toLowerCase(), key).update(counter).digest();
  const offset = mac[mac.length - 1] & 15;
  return String((mac.readUInt32BE(offset) & 0x7fffffff) % 10 ** digits).padStart(digits, '0');
}
// A request of the admin's API as its SPA makes it: JSON, its session and CSRF cookies, the CSRF token in X-CSRF-Token on a write.
const CSRF = '__Host-admin_csrf';
async function adminCall(method, pathname, { body, cookies } = {}) {
  const headers = { Accept: 'application/json', Origin: new URL(admin.url).origin };
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (cookies) {
    headers.Cookie = Object.entries(cookies).map(([k, v]) => `${k}=${v}`).join('; ');
    if (method !== 'GET') headers['X-CSRF-Token'] = decodeURIComponent(cookies[CSRF] ?? '');
  }
  const response = await fetch(new URL(pathname, admin.url), { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
  const set = Object.fromEntries((response.headers.getSetCookie?.() ?? []).map((c) => c.split(';')[0]).filter((kv) => kv.includes('='))
    .map((kv) => [kv.slice(0, kv.indexOf('=')), kv.slice(kv.indexOf('=') + 1)]));
  let parsed = null;
  try {
    parsed = await response.json();
  } catch {
    parsed = null;
  }
  return { http: response.status, body: parsed, set };
}

const steps = [];
class StepFailed extends Error {}
function step(name, ok, detail) {
  steps.push({ name, ok, detail: detail ?? null });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
  if (!ok) throw new StepFailed(name);
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function until(check, timeoutMs, everyMs = 250) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const found = check();
    if (found) return found;
    if (Date.now() > deadline) return null;
    await sleep(everyMs);
  }
}

async function call(method, pathAndQuery, { body, json = false, xToken } = {}) {
  const headers = { Origin: origin };
  if (json) headers['Content-Type'] = 'application/json';
  if (xToken) headers['X-TOKEN'] = xToken;
  const response = await fetch(`${address.origin}${pathAndQuery}`, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
  let parsed = null;
  try {
    parsed = await response.json();
  } catch {
    parsed = null;
  }
  return { http: response.status, body: parsed };
}

// A socket of the site as the web build opens it (subprotocol ["jwt", token2]), its text frames queued with when they came.
function open(pathname, handle) {
  return new Promise((resolve, reject) => {
    const socket = new WebSocket(`wss://${address.host}${pathname}`, { protocols: ['jwt', handle], headers: { Origin: origin } });
    const frames = [];
    const waiters = [];
    socket.addEventListener('message', (e) => {
      frames.push(typeof e.data === 'string' ? JSON.parse(e.data) : { binary: true });
      frames.at(-1).__at = Date.now();
      waiters.splice(0).forEach((w) => w());
    });
    socket.addEventListener('close', (e) => {
      socket.closedWith = e.code;
      waiters.splice(0).forEach((w) => w());
    });
    socket.addEventListener('open', () => resolve({
      socket,
      send: (frame) => socket.send(JSON.stringify(frame)),
      async next(test, timeoutMs = 15_000, from = 0) {
        const deadline = Date.now() + timeoutMs;
        for (;;) {
          const found = frames.slice(from).find(test);
          if (found) return found;
          if (Date.now() > deadline || socket.closedWith !== undefined) return null;
          await new Promise((r) => {
            waiters.push(r);
            setTimeout(r, 250);
          });
        }
      },
      frames,
    }));
    socket.addEventListener('error', () => reject(new Error(`the socket ${pathname} did not open`)));
  });
}
const tamHoaRow = (f) => f?.[1]?.Js?.find((r) => r.gid === LOBBY_GID) ?? null;
// The player's own bets of a table (p.b, read under v, DWC:289-302) or of an 11002 (bs, under b, DWC:385-393): the three gates, eid 1 first.
const threeGates = (list, key, amounts) => Array.isArray(list) && list.length === GATES
  && list.every((g, i) => g.eid === i + 1 && Number.isInteger(g[key]) && g[key] === (amounts ? amounts[i] : g[key]));
const reelsOk = (reels) => Array.isArray(reels) && reels.length === 4 && reels.every((r) => Number.isInteger(r) && r >= 1 && r <= 4);
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);
const HEX64 = /^[0-9a-f]{64}$/;

async function main() {
  // 1. Logged in, both sockets.
  const profile = await call('GET', `${cfg.profilePath}?key=${Date.now()}`);
  const user = profile.body?.user ?? {};
  const pathOf = (url) => new URL(url).pathname;
  step('the profile answers, its sockets on the site', profile.http === 200 && new URL(profile.body.server_vg.mini_game.uri).host === host);
  const auth = await call('POST', pathOf(user.auth_url), { body: { fg_id: crypto.randomBytes(16).toString('hex') } });
  const captchaToken = auth.body?.c?.token;
  const fg = crypto.randomBytes(16).toString('hex');
  const login = await call('POST', pathOf(user.login_url), {
    json: true,
    body: { username: cfg.username, password: cfg.password, app_id: profile.body.app_info?.app_id, os: 'Android', device: 'Phone', browser: 'Chrome', fg, version: '3.26.0', bunleid: '', token: captchaToken, captcha: answerOf(captchaToken) },
  });
  const session = login.body?.data?.[0] ?? {};
  const verify = await call('GET', `${pathOf(user.verify_token_url)}?token=${encodeURIComponent(session.session_id)}&fg=${fg}`);
  step('logged in: login and the session check OK', login.body?.status === 'OK' && verify.body?.status === 'OK' && typeof verify.body.data?.[0]?.token === 'string');
  const card = await open(pathOf(profile.body.server_vg.card_game.uri), session.token2);
  const mini = await open(pathOf(profile.body.server_vg.mini_game.uri), session.token2);
  card.send([1, 'Simms', '', '', { agentId: '1', accessToken: session.token, reconnect: false }]);
  mini.send([1, 'MiniGame', '', '', { agentId: '1', accessToken: verify.body.data[0].token, reconnect: false }]);
  const cardIn = await card.next((f) => Array.isArray(f) && f[0] === 1);
  const miniIn = await mini.next((f) => Array.isArray(f) && f[0] === 1);
  step('both sockets: LogIn accepted', cardIn?.[1] === true && miniIn?.[1] === true);
  const send = (body) => mini.send(['6', 'MiniGame', PLUGIN, body]);

  // 2. The switch, closed as it came in, opened; a round opens.
  const before = switchOpen();
  const switched = JSON.parse(worker(['game-switch', String(GAME), 'open', '--by', 'e2e-tamhoa', '--note', 'genb-tamhoa-wire']));
  const opened = await until(() => query(`SELECT count(*) FROM game.tamhoa_round WHERE game_id = ${GAME} AND status = 1`) === '1', 30_000);
  step('602\'s switch: closed as V790 brings it in, opened by the worker; a round taking bets', before === 'f' && Boolean(switched) && switchOpen() === 't' && Boolean(opened), { before });

  // 3. The lobby's 10001: no row under 89 in what it is told for 3 s — its answer and the pump's next reading (a reading is kept 2 s,
  // SlotBoard.Every). On the run's own database nothing else may be open, and a lobby with no row is told no 10000 at all
  // (SlotBoard.LobbyFrames): a row under 89 would bring one.
  let from = mini.frames.length;
  mini.send([6, 'MiniGame', 'lobbyPlugin', { cmd: 10001 }]);
  await sleep(3_000);
  const lobby = mini.frames.slice(from).filter(cmd(10000));
  step('the lobby\'s 10001: no row under 89 in 3 s of what it is told (contract §11)', lobby.every((f) => tamHoaRow(f) === null),
    { frames: lobby.length, rows: lobby.flatMap((f) => f[1]?.Js?.map((r) => r.gid) ?? []) });

  // 4. 11000: the table.
  const before0 = gold();
  from = mini.frames.length;
  send({ cmd: SUBSCRIBE });
  const table = await mini.next(cmd(SUBSCRIBE), 15_000, from);
  const t = table?.[1] ?? {};
  const [counter, storedMd5] = query(`SELECT concat_ws('|', counter, md5) FROM game.tamhoa_round WHERE game_id = ${GAME} ORDER BY counter DESC LIMIT 1`).split('|');
  step('11000: sid the round\'s counter, gS, rmT, tFB 15000, tFD 5000, p.b three gates at 0, cH, tJpV the seed; no htr before a round ended; at gS 2 the md5 stored, no result',
    t.sid === Number(counter) && [1, 2, 3].includes(t.gS) && Number.isInteger(t.rmT) && t.rmT >= 0 && t.tFB === BETTING_MS && t.tFD === DENY_MS
    && threeGates(t.p?.b, 'v', [0, 0, 0]) && Array.isArray(t.cH) && t.tJpV === SEED && pool() === SEED && t.htr === undefined && t.tTU === undefined
    && (t.gS !== 2 || (t.md5 === storedMd5 && HEX64.test(t.md5) && t.rs === undefined && t.jpR === undefined && t.JNV === undefined && t.p.wm === undefined)),
  { sid: t.sid, counter, gS: t.gS, rmT: t.rmT, tFB: t.tFB, tFD: t.tFD, tJpV: t.tJpV, md5: t.md5 ?? null, htr: t.htr ?? null });

  // A round taking bets with at least `leftMs` to its close: the table's, or the next 11005's (its bets close 10 s after it, §4) — or the
  // table the narrator sends in its place when it saw the open late.
  let current = t.gS === 2 ? { sid: t.sid, md5: t.md5, closesAt: table.__at + t.rmT - DENY_MS, from: mini.frames.indexOf(table) } : null;
  let seen = mini.frames.indexOf(table) + 1;
  const started = (f) => cmd(START)(f) || (cmd(SUBSCRIBE)(f) && f[1].gS === 2 && f[1].sid !== current?.sid);
  async function bettingRound(leftMs) {
    for (;;) {
      if (current && current.closesAt - Date.now() >= leftMs) return current;
      const next = await mini.next(started, 60_000, seen);
      if (!next) return null;
      seen = mini.frames.indexOf(next) + 1;
      const late = cmd(SUBSCRIBE)(next);
      current = { sid: next[1].sid, md5: next[1].md5, closesAt: next.__at + (late ? next[1].rmT : BETTING_MS) - DENY_MS, from: seen - 1, by: next[1].cmd };
    }
  }

  // 5. The run's admin: signed in; a round with time to spare; its next result set.
  const signedIn = await adminCall('POST', '/api/admin/login', { body: { username: admin.user, password: admin.password, totp: totp(admin.otpauth) } });
  const cookies = signedIn.set;
  const round = await bettingRound(7_000);
  const [roundId, roundMd5] = round ? query(`SELECT concat_ws('|', id, md5) FROM game.tamhoa_round WHERE game_id = ${GAME} AND counter = ${round.sid}`).split('|') : [];
  const setResult = await adminCall('POST', `/api/admin/games/${GAME}/tamhoa-result`, { body: { result: SET, note: 'genb-tamhoa-wire' }, cookies });
  const board = await adminCall('GET', `/api/admin/games/${GAME}/tamhoa-table`, { cookies });
  const shownEarly = board.body?.round ?? {};
  step('the run\'s own admin: signed in with its TOTP; a round taking bets, told by 11005 with its md5; the next result set to gate 2 — 200, pending on its board, the round there without a result',
    signedIn.http === 200 && Boolean(cookies[CSRF]) && Boolean(round) && /^[0-9]+$/.test(roundId ?? '') && round.md5 === roundMd5 && HEX64.test(round.md5 ?? '')
    && setResult.http === 200 && setResult.body?.result?.result === SET && board.http === 200 && board.body?.pending?.result === SET
    && shownEarly.counter === round.sid && shownEarly.status === 1 && shownEarly.result === null && shownEarly.source === null && shownEarly.reels === null,
  { login: signedIn.http, sid: round?.sid ?? null, by: round?.by ?? 'table', set: setResult.http, result: setResult.body?.result ?? null, pending: board.body?.pending ?? null, round: shownEarly });

  // 6. The bets: two 11002, an 11010 of two gates, then one 11010 naming the round before.
  const ledgerBefore = ledgerAccounts(query);
  const cardFrom = card.frames.length;
  const betsFrom = mini.frames.length;
  const answers = [];
  const expected = [];
  let running = [0, 0, 0];
  for (const { eid, chip } of BETS) {
    from = mini.frames.length;
    send({ cmd: BET, b: chip, aid: 1, eid });
    answers.push(await mini.next((f) => cmd(BET)(f) || cmd(ERROR)(f), 10_000, from));
    running = running.map((v, i) => v + (i + 1 === eid ? chip : 0));
    expected.push(running);
  }
  from = mini.frames.length;
  send({ cmd: REBET, b: REBETS, sid: round.sid, aid: 1, iRB: false });
  const rebetAnswer = await mini.next((f) => cmd(BET)(f) || cmd(ERROR)(f), 10_000, from);
  await sleep(1_500);
  const rebetAnswers = mini.frames.slice(from).filter((f) => cmd(BET)(f) || cmd(ERROR)(f));
  const totals = [1, 2, 3].map(own);
  const afterBets = gold();
  const betPush = await card.next((f) => cmd(317)(f) && f[1]?.As?.gold === afterBets, 15_000, cardFrom);
  step('11002 of 10,000 on eid 2 then 5,000 on eid 1: each answered by 11002 with the three gates\' running totals; 11010 of 2,000 on eid 3 and 1,000 on eid 2: ONE 11002 with the totals; the gold down by 18,000, told by a 317',
    answers.every((a, i) => cmd(BET)(a) && threeGates(a[1].bs, 'b', expected[i])) && cmd(BET)(rebetAnswer) && threeGates(rebetAnswer[1].bs, 'b', totals)
    && rebetAnswers.length === 1 && afterBets === before0 - STAKED && Boolean(betPush),
  { answers: answers.map((a) => a?.[1] ?? null), rebet: rebetAnswers.map((f) => f[1]), gold: afterBets });
  from = mini.frames.length;
  send({ cmd: REBET, b: [{ eid: 1, v: 1_000 }], sid: round.sid - 1, aid: 1, iRB: false });
  const refused = await mini.next((f) => cmd(BET)(f) || cmd(ERROR)(f), 10_000, from);
  const told = await mini.next((f) => cmd(UPDATE)(f) && f[1].tbM === STAKED, Math.max(round.closesAt - Date.now(), 0) + 2_000, betsFrom);
  step('11010 naming the round before: the error frame alone — cmd, mgs "Đã hết thời gian đặt cược." —, no 11002, nothing moved; 11007 tells the table: 1 player, 18,000',
    cmd(ERROR)(refused) && same(Object.keys(refused[1]), ['cmd', 'mgs']) && refused[1].mgs === TOO_LATE && gold() === afterBets
    && told?.[1]?.tbU === 1 && told[1].tbM === STAKED, { frame: refused?.[1] ?? null, update: told?.[1] ?? null });

  // 7. The close: in the database the result set, marked; on the wire nothing — the table still gS 2 with the hash; a bet refused.
  const closed = await until(() => query(`SELECT status FROM game.tamhoa_round WHERE id = ${roundId}`) === '2', round.closesAt - Date.now() + 10_000, 100);
  const atClose = query(`SELECT concat_ws('|', result, result_source, array_to_string(reels, ',')) FROM game.tamhoa_round WHERE id = ${roundId}`).split('|');
  from = mini.frames.length;
  send({ cmd: SUBSCRIBE });
  const shut = (await mini.next(cmd(SUBSCRIBE), 5_000, from))?.[1] ?? {};
  from = mini.frames.length;
  send({ cmd: BET, b: 1_000, aid: 1, eid: 3 });
  const late = await mini.next((f) => cmd(BET)(f) || cmd(ERROR)(f), 5_000, from);
  const unsettled = query(`SELECT status FROM game.tamhoa_round WHERE id = ${roundId}`) === '2';
  step('the close: the round closed with gate 2 from the admin\'s set (source 2), its reels drawn; before its payment 11000 shows gS 2, the same md5, no result; an 11002 refused "Đã hết thời gian đặt cược.", nothing moved',
    Boolean(closed) && atClose[0] === String(SET) && atClose[1] === String(ADMIN_SET) && reelsOk(atClose[2].split(',').map(Number)) && unsettled
    && shut.sid === round.sid && shut.gS === 2 && shut.md5 === round.md5 && shut.rmT <= DENY_MS && shut.rs === undefined && shut.jpR === undefined && shut.JNV === undefined
    && threeGates(shut.p?.b, 'v', totals) && shut.p.wm === undefined
    && cmd(ERROR)(late) && late[1].mgs === TOO_LATE && gold() === afterBets,
  { stored: atClose, table: { sid: shut.sid, gS: shut.gS, rmT: shut.rmT, md5: shut.md5, p: shut.p }, refused: late?.[1] ?? null, unsettled });

  // 8. The payment: its 11006.
  const ended = await mini.next((f) => cmd(END)(f) && f[1].sid === round.sid, round.closesAt - Date.now() + 30_000, betsFrom);
  const e = ended?.[1] ?? {};
  const [drawn, key, stored] = query(`SELECT concat_ws('|', drawn, result_key, concat_ws(';', result, result_source, array_to_string(reels, ','), md5)) FROM game.tamhoa_round WHERE id = ${roundId}`).split('|');
  const wm = (own(SET) * WIN_PERCENT) / 100;
  const grown = SEED + Math.floor((STAKED * CONTRIBUTION_BPS) / 10_000);
  const endedAt = mini.frames.indexOf(ended);
  const early = mini.frames.slice(round.from, endedAt).filter((f) => Array.isArray(f) && (f[1]?.rs !== undefined || f[1]?.jpR !== undefined || f[1]?.JNV !== undefined || JSON.stringify(f).includes(key)));
  const b = e.rs?.b ?? [];
  const reels = e.jpR ?? [];
  const text = `#${round.sid}{${SET}}${key}`;
  step('the payment: 11006 — sid, tFP 28000, rs {e, rs, t, b} the gate set (od 2.94 on it, 0 elsewhere; v, pc the table\'s), p.wm 32,340 and p.jpV 0, jpR not all alike as stored, JNV the pool after the round\'s 1 %, md5 the committed; no frame before it told the result, the reels or the key',
    Boolean(ended) && e.tFP === SHOW_MS && e.rs?.rs === SET && same(e.rs.e, [SET]) && e.rs.t === text && e.md5 === round.md5
    && b.length === GATES && b.every((g, i) => g.eid === i + 1 && g.od === (i + 1 === SET ? 2.94 : 0) && g.v === totals[i] && g.pc === 1)
    && e.p?.wm === wm && e.p.jpV === 0 && reelsOk(reels) && new Set(reels).size > 1 && stored === `${SET};${ADMIN_SET};${reels.join(',')};${round.md5}`
    && e.JNV === grown && pool() === grown && early.length === 0,
  { rs: e.rs ?? null, p: e.p ?? null, jpR: e.jpR ?? null, JNV: e.JNV ?? null, expected: { wm, grown }, pool: pool(), stored, early: early.length });

  // The commitment (contract §7): the hash published at the open is the draw's; the round shows the admin's gate and is marked for it.
  const drawnText = `#${round.sid}{${drawn}}${key}`;
  step('the commitment: SHA-256("#sid{drawn}key") is the md5 of the 11005; the 11006\'s rs.t hashes to it exactly when the draw was gate 2; the round marked steered (result_source 2)',
    /^[1-3]$/.test(drawn) && /^[0-9A-Za-z]{32}$/.test(key) && sha256(drawnText) === round.md5 && (sha256(e.rs.t) === round.md5) === (drawn === String(SET))
    && stored.split(';')[1] === String(ADMIN_SET), { drawn: Number(drawn), shown: SET, matches: sha256(e.rs.t) === round.md5 });

  // 9. The books.
  const settled = await until(() => query(`SELECT status FROM game.tamhoa_round WHERE id = ${roundId}`) === '3', 30_000);
  const final = gold();
  const lastPush = await until(() => card.frames.slice(cardFrom).find((f) => cmd(317)(f) && f[1]?.As?.gold === final), 15_000);
  const order = lastPush && ended ? (lastPush.__at < ended.__at ? `317 first by ${ended.__at - lastPush.__at} ms` : `the 11006 first by ${lastPush.__at - ended.__at} ms`) : null;
  const moved = movedAccounts(ledgerBefore, ledgerAccounts(query));
  const transactions = query(`SELECT count(*) FROM ledger.transaction WHERE reference_kind = ${TAM_HOA_ROUND} AND reference_id = ${roundId}`);
  const net = query(`SELECT k.name, coalesce(a.owner_id::text, ''), sum(e.amount)
      FROM ledger.entry AS e JOIN ledger.transaction AS t ON t.id = e.transaction_id JOIN ledger.account AS a ON a.id = e.account_id JOIN ledger.account_kind AS k ON k.code = a.kind
     WHERE t.reference_kind = ${TAM_HOA_ROUND} AND t.reference_id = ${roundId} GROUP BY 1, 2 ORDER BY 1, 2`).split('\n').filter(Boolean)
    .map((line) => line.split('|')).map(([kind, owner, sum]) => ({ kind, owner, delta: Number(sum) }));
  const netOf = (kind, owner) => net.find((a) => a.kind === kind && (owner === undefined || a.owner === owner))?.delta;
  const escrow = Number(query(`SELECT balance FROM ledger.account WHERE kind = ${TAM_HOA_ESCROW} AND owner_id = ${roundId}`));
  const playerMoved = moved.filter((a) => a.owner === playerId);
  step('the books: the round settled; the gold = before − 18,000 + wm, told by a 317; the round\'s three bets and its settlement moved the player, its escrow (back to 0) and the house capital alone',
    Boolean(settled) && final === before0 - STAKED + wm && Boolean(lastPush) && transactions === '4' && net.length === 3
    && netOf('player_main', playerId) === wm - STAKED && netOf('tam_hoa_round_escrow') === 0 && netOf('house_capital') === STAKED - wm && escrow === 0
    && playerMoved.length === 1 && playerMoved[0].kind === 'player_main' && playerMoved[0].delta === wm - STAKED,
  { final, expected: before0 - STAKED + wm, transactions, net, escrow, order, playerMoved });
  console.log(`info the settlement's 317 and the 11006 (contract §9, written down, not held): ${order}`);

  // 10. The table again, a chat line, the jackpot history, the players.
  from = mini.frames.length;
  send({ cmd: SUBSCRIBE });
  const again = (await mini.next(cmd(SUBSCRIBE), 10_000, from))?.[1] ?? {};
  const lastRound = again.htr?.at(-1);
  step('11000 again: htr ending with the round (rs, sid); in its result phase rs, jpR, JNV, p.wm and p.jpV the round\'s',
    same(lastRound, { rs: SET, sid: round.sid }) && again.tJpV === grown
    && (again.sid !== round.sid || (again.gS === 3 && again.rs?.rs === SET && again.rs.t === text && again.rs.pc === 1 && again.rs.bm === STAKED
      && same(again.jpR, reels) && again.JNV === grown && again.p?.wm === wm && again.p.jpV === 0 && threeGates(again.p.b, 'v', totals) && again.md5 === undefined)),
  { sid: again.sid, gS: again.gS, htr: again.htr?.slice(-2) ?? null, rs: again.rs ?? null, p: again.p ?? null });
  const words = 'tam hoa e2e';
  from = mini.frames.length;
  send({ cmd: CHAT, mgs: words });
  const line = (await mini.next(cmd(CHAT), 10_000, from))?.[1];
  from = mini.frames.length;
  send({ cmd: POPS });
  const pops = (await mini.next(cmd(POPS), 10_000, from))?.[1];
  send({ cmd: PLAYERS, pS: 25, pI: 0 });
  const people = (await mini.next(cmd(PLAYERS), 10_000, from))?.[1];
  const me = people?.ps?.find((p) => p.dn === displayName);
  step('11008: the line told back to its writer — uid its id as a string, fu its name, mgs its words; 11011: no pop yet, an empty jpl; 11016: the player at the table by its name, its gold, an avatar of the atlas',
    line?.uid === playerId && line.fu === displayName && line.mgs === words
    && same(pops?.jpl, []) && people?.tC >= 1 && me?.m === final && /^Avatar[0-9]{1,2}$/.test(me?.a ?? ''), { line: line ?? null, jpl: pops?.jpl ?? null, tC: people?.tC, me: me ?? null });

  // 11. REST.
  const history = await call('GET', `${pathOf(profile.body.bet_history_url)}/?from=0&size=6&game_id=vgmn_89`, { xToken: session.session_id });
  const row = history.body?.data?.[0]?._source;
  let yourBet = null;
  try {
    yourBet = JSON.parse(row?.game_your_bet ?? 'null');
  } catch {
    yourBet = null;
  }
  step('the history vgmn_89: the round — its stake, net, Win; its stakes by eid, the gate shown, what came back (tW)', history.http === 200
    && history.body?.total === 1 && row?.id === round.sid && row.game_stake === STAKED && row.game_winlost === wm - STAKED
    && row.game_ticket_status === (wm > STAKED ? 'Win' : 'Lose')
    && same(yourBet, { sid: round.sid, bs: totals.map((v, i) => ({ eid: i + 1, b: v })), rs: { rs: SET }, tW: wm }),
  { total: history.body?.total, row: row ?? null });
  const ranking = pathOf(profile.body.rankingConfig.urlRanking);
  const wins = await call('GET', `${ranking}top/vgmn_89/daily/win`, { xToken: session.session_id });
  const testAccount = query(`SELECT is_test_account FROM identity.player WHERE id = ${playerId}`) === 't';
  const listed = (wins.body?.data ?? []).find((r) => r.fullname === displayName);
  step('the ranking top/vgmn_89/daily/win: the player\'s fullname and total (DBX:39-45; DXI:20-41) when it won and is not a test account',
    wins.http === 200 && Array.isArray(wins.body?.data) && (wm > STAKED && !testAccount ? listed?.total === wm - STAKED : !listed),
  { rows: wins.body?.data?.length ?? null, listed: listed ?? null, testAccount });

  // 12. The admin's board of the round.
  const roundBoard = await adminCall('GET', `/api/admin/games/${GAME}/tamhoa-table?counter=${round.sid}`, { cookies });
  const r = roundBoard.body?.round ?? {};
  const bettor = roundBoard.body?.bettors?.find((x) => String(x.id) === playerId);
  const applied = query(`SELECT concat_ws('|', status, applied_round_id) FROM game.tamhoa_result_override WHERE game_id = ${GAME} ORDER BY id DESC LIMIT 1`);
  step('the admin\'s board of the round: status 3, gate 2 from source 2, its reels, the player\'s stake and return; nothing pending; the set result applied to the round',
    roundBoard.http === 200 && r.counter === round.sid && r.status === 3 && r.result === SET && r.source === ADMIN_SET && same(r.reels, reels)
    && bettor?.stake === STAKED && bettor.returned === wm && roundBoard.body.pending === null && applied === `2|${roundId}`,
  { round: r, bettor: bettor ?? null, applied });

  // 13. Out.
  send({ cmd: LEAVE });
  card.socket.close();
  mini.socket.close();
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  if (!(error instanceof StepFailed)) console.log(`FAIL the script stopped: ${String(error?.message ?? error).slice(0, 400)}`);
}
// 602's switch as it came in: closed, read back — whatever happened above.
try {
  worker(['game-switch', String(GAME), 'close', '--by', 'e2e-tamhoa', '--note', 'genb-tamhoa-wire over']);
  const closedAgain = switchOpen() === 'f';
  console.log(`${closedAgain ? 'PASS' : 'FAIL'} 602's switch closed again, read back: ${switchOpen()}`);
  steps.push({ name: '602\'s switch closed again', ok: closedAgain, detail: null });
  if (!closedAgain) ok = false;
} catch (error) {
  ok = false;
  console.log(`FAIL 602's switch not closed again: ${String(error?.message ?? error).slice(0, 400)}`);
}
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-tamhoa-wire.json`), JSON.stringify({ portal: cfg.portal, ok, steps }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-tamhoa-wire`);
process.exit(ok ? 0 : 1);
