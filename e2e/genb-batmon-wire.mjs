#!/usr/bin/env node
// A round of Bát Môn (601, the client's vgmn_99; docs/cong/go88/HOP-DONG-BAT-MON.md) on a gen B portal's server WITHOUT a browser (step B8):
// the frames the client sends, in its order, on the site e2e/genb-local.mjs makes (E2E_PHASES=batmon-wire), every one with the site's
// Origin. The hosts run with Bát Môn's jackpot on (Jackpot:Games:601:Enabled), its pool at its seed.
//   1. logged in as e2e/genb-txmd5-wire.mjs logs in (profile, captcha, login, session check); both sockets open, LogIn accepted on each
//   2. 601's switch, closed as V750 brings it in, opened by the worker's game-switch as the operator opens it; a round opens
//   3. the lobby's 10001: Bát Môn's row under the client's gid 99 — b 0, aid 1, J the pool's seed 50,000,000 (§11)
//   4. 6000: the table — sid the round's counter, gS, rmT, tFB 25000, tFD 3000, tTU, eight gates, p.m the ledger's gold, cH, tJpV; no
//      htr before any round ended (BM1); neither X2 nor result at gS 2 before the close (§7)
//   5. the run's own admin host (never a portal's) sets the next result — gates 2, 2, 5, 7 — by its API (login with the run's TOTP,
//      POST /api/admin/games/601/batmon-result), its board shows it pending; a round taking bets with time to spare
//   6. bets: 6002 of 10,000 on eid 102 and 5,000 on eid 100, each answered by 6002 with the eight gates (§6.2); a 6002 naming the round
//      before refused by the error frame alone (cmd, mgs: "Đã hết thời gian đặt cược."), nothing moved; the ledger down by 15,000, a 317
//   7. the close: 6026 (or the table that tells it in its place) with the four X2 cells, one a wheel; no frame before it told them (§7)
//   8. the payment: 6006 (or the table gS 3) — rs.d the cells set, tFP 18000, iJp false, tJpV the pool after the round's 1 %, p.wm what
//      the paytable gives with the X2 drawn: 10,000 × (1 + m) on gate 2, 0 on gate 0; no frame before it told the result (§7)
//   9. the books: the gold = before − 15,000 + wm, told by a 317 (its order against the 6006 written down, §9); the round's own ledger
//      transactions — two bets and the settlement — moved the player, the round's escrow (back to 0) and the house capital, nothing else
//  10. the table again (6000, gS 3): rs, bse, htr ending with the round; 6011: an empty jpl (no pop); 6016: the player with its gold
//  11. REST: the history vgmn_99 — the round, stake, net, Win, its cells, stakes and X2 balls —; the ranking top/vgmn_99/daily/win — the
//      player's fullname and total when it won and is not a test account (PopupRank8Gate.ts:56-62)
//  12. the admin's board of the round: its cells as set, the lever 1 (set), the X2 drawn, the player's return; nothing pending; the
//      set result applied to the round; the lobby's row of 99 at the pool after the round
//  13. 6001 sent, the sockets closed; 601's switch closed again by the worker, read back closed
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
  console.error('genb-batmon-wire.mjs is run by e2e/genb-local.mjs (E2E_PHASES=batmon-wire)');
  process.exit(2);
}
const GAME = 601;
const LOBBY_GID = 99;
const PLUGIN = 'eightGatesPlugin';
// The commands (BatMonWire; EGR:19-84).
const SUBSCRIBE = 6000;
const LEAVE = 6001;
const BET = 6002;
const START = 6005;
const END = 6006;
const TICK = 6007;
const POPS = 6011;
const PLAYERS = 6016;
const BONUS = 6026;
const ERROR = 1;
const GATES = 8;
const eidOf = (gate) => 100 + gate;
// The result the admin sets: a gate a wheel, gate 2 on two wheels — never four alike (a pop's alone).
const SET = [2, 2, 5, 7];
const SET_CELLS = SET.map((gate, wheel) => wheel * GATES + gate);
// The bets: 10,000 on gate 2 (two balls), 5,000 on gate 0 (none).
const BETS = [{ gate: 2, chip: 10_000 }, { gate: 0, chip: 5_000 }];
const STAKED = BETS.reduce((sum, b) => sum + b.chip, 0);
// The contract's numbers: bets for 25 s on the client's clock, closed 3 s before (§4); the pool's seed and its 100 parts in 10,000 (§8.4).
const BETTING_MS = 25_000;
const CLOSES_BEFORE_MS = 3_000;
const SEED = 50_000_000;
const CONTRIBUTION_BPS = 100;
const TOO_LATE = 'Đã hết thời gian đặt cược.';
const MAIN = 1; // player_main
const BAT_MON_ROUND = 39; // LedgerReferenceKind.BatMonRound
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
const batMonRow = (f) => f?.[1]?.Js?.find((r) => r.gid === LOBBY_GID) ?? null;
const eightGates = (bs) => Array.isArray(bs) && bs.length === GATES && bs.every((g, i) => g.eid === eidOf(i) && Number.isInteger(g.v) && g.v >= 0);
const wheelCells = (cells) => Array.isArray(cells) && cells.length === 4 && cells.every((c, wheel) => Number.isInteger(c) && c >= wheel * GATES && c < (wheel + 1) * GATES);
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);
// The paytable (contract §2, Paytable.Multiplier): back by the wheels that stopped on the gate, and 1 more for each on its wheel's X2 cell.
const BACK_BY_WHEELS = [0, 2, 3, 5, 5];
function returnOf(chip, gate, cells, bonus) {
  const stopped = cells.filter((cell) => cell % GATES === gate).length;
  const doubled = cells.filter((cell, wheel) => cell % GATES === gate && bonus[wheel] === cell).length;
  return chip * (BACK_BY_WHEELS[stopped] + doubled);
}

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
  const switched = JSON.parse(worker(['game-switch', String(GAME), 'open', '--by', 'e2e-batmon', '--note', 'genb-batmon-wire']));
  const opened = await until(() => query(`SELECT count(*) FROM game.batmon_round WHERE game_id = ${GAME} AND status = 1`) === '1', 30_000);
  step('601\'s switch: closed as V750 brings it in, opened by the worker; a round taking bets', before === 'f' && Boolean(switched) && switchOpen() === 't' && Boolean(opened), { before });

  // 3. The lobby's 10001: the row of 99 at the pool's seed. Its answer, or the pump's next push (a reading is kept 2 s, SlotBoard.Every).
  let from = mini.frames.length;
  mini.send([6, 'MiniGame', 'lobbyPlugin', { cmd: 10001 }]);
  const lobbyRow = batMonRow(await mini.next((f) => cmd(10000)(f) && batMonRow(f) !== null, 15_000, from));
  step('the lobby\'s 10001: Bát Môn\'s row under 99 — b 0, aid 1, J the seed', lobbyRow?.b === 0 && lobbyRow.aid === 1 && lobbyRow.J === SEED && pool() === SEED, { row: lobbyRow });

  // 4. 6000: the table.
  const before0 = gold();
  from = mini.frames.length;
  send({ cmd: SUBSCRIBE });
  const table = await mini.next(cmd(SUBSCRIBE), 15_000, from);
  const t = table?.[1] ?? {};
  const counter = Number(query(`SELECT max(counter) FROM game.batmon_round WHERE game_id = ${GAME}`));
  step('6000: sid the round\'s counter, gS, rmT, tFB 25000, tFD 3000, tTU, eight gates, p.m the gold, cH, tJpV; no htr before a round ended; no X2 nor result at gS 2',
    t.sid === counter && [1, 2, 3].includes(t.gS) && Number.isInteger(t.rmT) && t.rmT >= 0 && t.tFB === BETTING_MS && t.tFD === 3_000 && t.tTU >= 1
    && eightGates(t.bs) && t.bs.every((g) => g.b === 0) && t.p?.m === before0 && Array.isArray(t.cH) && t.tJpV === SEED && t.htr === undefined
    && (t.gS !== 2 || (t.bse === undefined && t.rs === undefined)),
  { sid: t.sid, counter, gS: t.gS, rmT: t.rmT, tFB: t.tFB, tFD: t.tFD, tTU: t.tTU, m: t.p?.m, gold: before0, tJpV: t.tJpV, htr: t.htr ?? null });

  // A round taking bets with at least `leftMs` to its close: the table's, or the next 6005's (its bets close 22 s after it, §4).
  let current = t.gS === 2 ? { sid: t.sid, closesAt: table.__at + t.rmT - CLOSES_BEFORE_MS, from: mini.frames.indexOf(table) } : null;
  let seen = mini.frames.indexOf(table) + 1;
  async function bettingRound(leftMs) {
    for (;;) {
      if (current && current.closesAt - Date.now() >= leftMs) return current;
      const started = await mini.next(cmd(START), 60_000, seen);
      if (!started) return null;
      seen = mini.frames.indexOf(started) + 1;
      current = { sid: started[1].sid, closesAt: started.__at + BETTING_MS - CLOSES_BEFORE_MS, from: seen - 1 };
    }
  }

  // 5. The run's admin: signed in; a round with time to spare; its next result set.
  const signedIn = await adminCall('POST', '/api/admin/login', { body: { username: admin.user, password: admin.password, totp: totp(admin.otpauth) } });
  const cookies = signedIn.set;
  const round = await bettingRound(12_000);
  const roundId = round && query(`SELECT id FROM game.batmon_round WHERE game_id = ${GAME} AND counter = ${round.sid}`);
  const setResult = await adminCall('POST', `/api/admin/games/${GAME}/batmon-result`, { body: { gates: SET, note: 'genb-batmon-wire' }, cookies });
  const board = await adminCall('GET', `/api/admin/games/${GAME}/batmon-table`, { cookies });
  step('the run\'s own admin: signed in with its TOTP; a round taking bets; the next result set to gates 2, 2, 5, 7 — 200, pending on its board',
    signedIn.http === 200 && Boolean(cookies[CSRF]) && Boolean(round) && /^[0-9]+$/.test(roundId ?? '') && setResult.http === 200
    && same(setResult.body?.result?.gates, SET) && board.http === 200 && same(board.body?.pending?.cells, SET_CELLS) && board.body?.round?.counter === round.sid,
  { login: signedIn.http, sid: round?.sid ?? null, set: setResult.http, result: setResult.body?.result ?? null, pending: board.body?.pending ?? null });

  // 6. The bets, then one naming the round before.
  const ledgerBefore = ledgerAccounts(query);
  const cardFrom = card.frames.length;
  const betsFrom = mini.frames.length;
  const answers = [];
  for (const { gate, chip } of BETS) {
    from = mini.frames.length;
    send({ cmd: BET, b: chip, sid: round.sid, aid: 1, eid: eidOf(gate) });
    answers.push(await mini.next((f) => cmd(BET)(f) || cmd(ERROR)(f), 10_000, from));
  }
  const own = (gate) => BETS.filter((b) => b.gate === gate).reduce((sum, b) => sum + b.chip, 0);
  const last = answers.at(-1)?.[1]?.bs;
  const afterBets = gold();
  const betPush = await card.next((f) => cmd(317)(f) && f[1]?.As?.gold === afterBets, 15_000, cardFrom);
  step('6002 of 10,000 on eid 102 then 5,000 on eid 100: each answered by 6002 with the eight gates, its own added; the gold down by 15,000, told by a 317',
    answers.every((a) => cmd(BET)(a) && eightGates(a[1].bs)) && last.every((g, gate) => g.b === own(gate) && g.v >= g.b)
    && afterBets === before0 - STAKED && Boolean(betPush), { answers: answers.map((a) => a?.[1] ?? null), gold: afterBets });
  from = mini.frames.length;
  send({ cmd: BET, b: 1_000, sid: round.sid - 1, aid: 1, eid: eidOf(3) });
  const refused = await mini.next((f) => cmd(BET)(f) || cmd(ERROR)(f), 10_000, from);
  step('6002 naming the round before: the error frame alone — cmd, mgs "Đã hết thời gian đặt cược." —, no 6002, nothing moved',
    cmd(ERROR)(refused) && same(Object.keys(refused[1]), ['cmd', 'mgs']) && refused[1].mgs === TOO_LATE && gold() === afterBets, { frame: refused?.[1] ?? null });

  // 7. The close: its 6026, or the table that tells the X2 in its place (a narrator that saw the close late).
  const told = (f) => (cmd(BONUS)(f) || (cmd(SUBSCRIBE)(f) && f[1].gS === 2)) && f[1].sid === round.sid && Array.isArray(f[1].bse);
  const closed = await mini.next(told, round.closesAt - Date.now() + 15_000, betsFrom);
  const bonus = closed?.[1]?.bse;
  const toldAt = mini.frames.indexOf(closed);
  const earlyX2 = mini.frames.slice(round.from, toldAt).filter((f) => Array.isArray(f) && f[1]?.bse !== undefined && (f[1].sid === round.sid || cmd(TICK)(f)));
  const stored = query(`SELECT concat_ws('|', array_to_string(bonus, ','), array_to_string(result, ','), status) FROM game.batmon_round WHERE id = ${roundId}`).split('|');
  step('the close: 6026 (or the table in its place) with the four X2 cells, one a wheel, the round\'s own; no frame of the round before it told them',
    wheelCells(bonus) && stored[0] === bonus.join(',') && ['2', '3'].includes(stored[2]) && earlyX2.length === 0,
  { by: closed?.[1]?.cmd ?? null, bse: bonus ?? null, stored: stored[0], early: earlyX2.length });

  // 8. The payment: its 6006, or the table gS 3.
  const paid = (f) => cmd(END)(f) || (cmd(SUBSCRIBE)(f) && f[1].gS === 3 && f[1].sid === round.sid);
  const ended = await mini.next(paid, round.closesAt - Date.now() + 30_000, toldAt + 1);
  const e = ended?.[1] ?? {};
  const wm = BETS.reduce((sum, { gate, chip }) => sum + returnOf(chip, gate, SET_CELLS, bonus), 0);
  const grown = SEED + Math.floor((STAKED * CONTRIBUTION_BPS) / 10_000);
  const endedAt = mini.frames.indexOf(ended);
  const earlyResult = mini.frames.slice(round.from, endedAt).filter((f) => Array.isArray(f) && f[1]?.rs !== undefined && f[1].sid === round.sid);
  step('the payment: 6006 (or the table gS 3) — rs.d the cells set, tFP 18000, iJp false, tJpV the pool after the round\'s 1 %, p.wm by the paytable with the X2 drawn; no frame before it told the result',
    Boolean(ended) && same(e.rs?.d, SET_CELLS) && earlyResult.length === 0 && pool() === grown && e.tJpV === grown
    && (e.cmd === SUBSCRIBE || (e.sid === round.sid && e.tFP === 18_000 && e.iJp === false && e.tfjpA === undefined && e.p?.wm === wm)),
  { by: e.cmd ?? null, rs: e.rs ?? null, wm: e.p?.wm ?? null, expected: wm, tJpV: e.tJpV ?? null, pool: pool(), early: earlyResult.length });

  // 9. The books.
  const settled = await until(() => query(`SELECT status FROM game.batmon_round WHERE id = ${roundId}`) === '3', 30_000);
  const final = gold();
  const lastPush = await until(() => card.frames.slice(cardFrom).find((f) => cmd(317)(f) && f[1]?.As?.gold === final), 15_000);
  const order = lastPush && ended ? (lastPush.__at < ended.__at ? `317 first by ${ended.__at - lastPush.__at} ms` : `the 6006 first by ${lastPush.__at - ended.__at} ms`) : null;
  const moved = movedAccounts(ledgerBefore, ledgerAccounts(query));
  const transactions = query(`SELECT count(*) FROM ledger.transaction WHERE reference_kind = ${BAT_MON_ROUND} AND reference_id = ${roundId}`);
  const net = query(`SELECT k.name, coalesce(a.owner_id::text, ''), sum(e.amount)
      FROM ledger.entry AS e JOIN ledger.transaction AS t ON t.id = e.transaction_id JOIN ledger.account AS a ON a.id = e.account_id JOIN ledger.account_kind AS k ON k.code = a.kind
     WHERE t.reference_kind = ${BAT_MON_ROUND} AND t.reference_id = ${roundId} GROUP BY 1, 2 ORDER BY 1, 2`).split('\n').filter(Boolean)
    .map((line) => line.split('|')).map(([kind, owner, sum]) => ({ kind, owner, delta: Number(sum) }));
  const netOf = (kind, owner) => net.find((a) => a.kind === kind && (owner === undefined || a.owner === owner))?.delta;
  const escrow = Number(query(`SELECT balance FROM ledger.account WHERE kind = 77 AND owner_id = ${roundId}`));
  const playerMoved = moved.filter((a) => a.owner === playerId);
  step('the books: the round settled; the gold = before − 15,000 + wm, told by a 317; the round\'s two bets and its settlement moved the player, its escrow (back to 0) and the house capital alone',
    Boolean(settled) && final === before0 - STAKED + wm && Boolean(lastPush) && transactions === '3' && net.length === 3
    && netOf('player_main', playerId) === wm - STAKED && netOf('bat_mon_round_escrow') === 0 && netOf('house_capital') === STAKED - wm && escrow === 0
    && playerMoved.length === 1 && playerMoved[0].kind === 'player_main' && playerMoved[0].delta === wm - STAKED,
  { final, expected: before0 - STAKED + wm, transactions, net, escrow, order, playerMoved });
  console.log(`info the settlement's 317 and the 6006 (contract §9, written down, not held): ${order}`);

  // 10. The table again, the jackpot history, the players.
  from = mini.frames.length;
  send({ cmd: SUBSCRIBE });
  const again = (await mini.next(cmd(SUBSCRIBE), 10_000, from))?.[1] ?? {};
  const lastRound = again.htr?.at(-1);
  step('6000 again: htr ending with the round (sid, cells); in its result phase rs and bse the round\'s, p.m the gold',
    same(lastRound, { sid: round.sid, d: SET_CELLS }) && again.p?.m === final
    && (again.sid !== round.sid || (again.gS === 3 && same(again.rs?.d, SET_CELLS) && same(again.bse, bonus))),
  { sid: again.sid, gS: again.gS, htr: again.htr?.slice(-2) ?? null, m: again.p?.m });
  from = mini.frames.length;
  send({ cmd: POPS });
  const pops = (await mini.next(cmd(POPS), 10_000, from))?.[1];
  send({ cmd: PLAYERS, pS: 25, pI: 0 });
  const people = (await mini.next(cmd(PLAYERS), 10_000, from))?.[1];
  const me = people?.ps?.find((p) => p.dn === displayName);
  step('6011: no pop yet, an empty jpl; 6016: the player at the table by its name, its gold, an avatar of the atlas',
    same(pops?.jpl, []) && people?.tC >= 1 && me?.m === final && /^Avatar[0-9]{1,2}$/.test(me?.a ?? ''), { jpl: pops?.jpl ?? null, tC: people?.tC, me: me ?? null });

  // 11. REST.
  const history = await call('GET', `${pathOf(profile.body.bet_history_url)}/?from=0&size=10&game_id=vgmn_99`, { xToken: session.session_id });
  const row = history.body?.data?.[0]?._source;
  let yourBet = null;
  try {
    yourBet = JSON.parse(row?.game_your_bet ?? 'null');
  } catch {
    yourBet = null;
  }
  const hit = bonus.map((cell, wheel) => (SET_CELLS[wheel] === cell ? wheel : -1)).filter((w) => w >= 0);
  step('the history vgmn_99: the round — its stake, net, Win; its cells, stakes by eid and the X2 balls (positions 0..3)', history.http === 200
    && history.body?.total === 1 && row?.id === round.sid && row.game_stake === STAKED && row.game_winlost === wm - STAKED
    && row.game_ticket_status === (wm > STAKED ? 'Win' : 'Lose') && yourBet?.sid === round.sid && same(yourBet.rs, { d: SET_CELLS })
    && same(yourBet.bs, [{ eid: 100, b: 5_000 }, { eid: 102, b: 10_000 }]) && same(yourBet.bse, hit),
  { total: history.body?.total, row: row ?? null });
  const ranking = pathOf(profile.body.rankingConfig.urlRanking);
  const wins = await call('GET', `${ranking}top/vgmn_99/daily/win`, { xToken: session.session_id });
  const testAccount = query(`SELECT is_test_account FROM identity.player WHERE id = ${playerId}`) === 't';
  const listed = (wins.body?.data ?? []).find((r) => r.fullname === displayName);
  step('the ranking top/vgmn_99/daily/win: the player\'s fullname and total (PopupRank8Gate.ts:56-62) when it won and is not a test account',
    wins.http === 200 && Array.isArray(wins.body?.data) && (wm > STAKED && !testAccount ? listed?.total === wm - STAKED : !listed),
  { rows: wins.body?.data?.length ?? null, listed: listed ?? null, testAccount });

  // 12. The admin's board of the round; the lobby's row after it.
  const roundBoard = await adminCall('GET', `/api/admin/games/${GAME}/batmon-table?counter=${round.sid}`, { cookies });
  const r = roundBoard.body?.round ?? {};
  const bettor = roundBoard.body?.bettors?.find((b) => String(b.id) === playerId);
  const applied = query(`SELECT concat_ws('|', status, applied_round_id) FROM game.batmon_result_override WHERE game_id = ${GAME} ORDER BY id DESC LIMIT 1`);
  step('the admin\'s board of the round: its cells as set, lever 1, the X2 drawn, the player\'s stake and return; nothing pending; the set result applied to the round',
    roundBoard.http === 200 && r.counter === round.sid && r.status === 3 && same(r.cells, SET_CELLS) && r.lever === 1 && same(r.bonus, bonus)
    && bettor?.stake === STAKED && bettor.returned === wm && roundBoard.body.pending === null && applied === `2|${roundId}`,
  { round: r, bettor: bettor ?? null, applied });
  from = mini.frames.length;
  mini.send([6, 'MiniGame', 'lobbyPlugin', { cmd: 10001 }]);
  const lobbyAfter = batMonRow(await mini.next((f) => cmd(10000)(f) && batMonRow(f)?.J === grown, 15_000, from));
  step('the lobby\'s 10001 after the round: the row of 99 at the pool after it', lobbyAfter?.J === grown, { row: lobbyAfter });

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
// 601's switch as it came in: closed, read back — whatever happened above.
try {
  worker(['game-switch', String(GAME), 'close', '--by', 'e2e-batmon', '--note', 'genb-batmon-wire over']);
  const closedAgain = switchOpen() === 'f';
  console.log(`${closedAgain ? 'PASS' : 'FAIL'} 601's switch closed again, read back: ${switchOpen()}`);
  steps.push({ name: '601\'s switch closed again', ok: closedAgain, detail: null });
  if (!closedAgain) ok = false;
} catch (error) {
  ok = false;
  console.log(`FAIL 601's switch not closed again: ${String(error?.message ?? error).slice(0, 400)}`);
}
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-batmon-wire.json`), JSON.stringify({ portal: cfg.portal, ok, steps }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-batmon-wire`);
process.exit(ok ? 0 : 1);
