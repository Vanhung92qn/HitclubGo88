#!/usr/bin/env node
// A round of Cò Quay Nga (611, the client's vgmn_98; docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md) on a gen B portal's server WITHOUT a browser
// (step RR9): the frames the client sends, in its order, on the site e2e/genb-local.mjs makes (E2E_PHASES=russianroulette-wire), every one
// with the site's Origin. The hosts run with its jackpot on (Jackpot:Games:611:Enabled), the pool at its seed. No admin here: the game's
// admin page is its own package, so every round shows the result it drew — which is what lets this script check the commitment.
//   1. logged in as e2e/genb-hachong-wire.mjs logs in (profile, captcha, login, session check); both sockets open, LogIn accepted on each
//   2. 611's switch, closed as V930 brings it in, opened by the worker's game-switch as the operator opens it; a round opens
//   3. the lobby's 10001: Cò Quay Nga's row under the client's gid 98 — b 0, aid 1, J the pool's seed 50,000,000 (§11)
//   4. 8000: the table — sid the round's counter, gS, rmT, tFB 20000, tFD 3000, tTU, eight gates in the wire's order, p.m the ledger's
//      gold, cH, tJpV, iJp false, the md5 while it takes bets; no htr before any round ended; no rs at gS 2 before the close (§7)
//   5. a round taking bets with time to spare, caught by its 8005: its sid and md5, the hash the database holds — and nothing of the
//      outcome or the key on the wire before the close (§7)
//   6. the refusals, while the round surely still takes bets: an 8002 of 300 answered by the error frame alone (cmd, mgs: "Mức cược tối
//      thiểu là 500.") and an 8010 naming the round before by "Đã hết thời gian đặt cược.", neither moving anything; then the bets —
//      8002 of 10,000 on eid 10 (xanh) then 5,000 on eid 11 (đỏ) and an 8010 of 2,000 on eid 3 and 1,000 on eid 10 for the same round,
//      each answered by an 8002 with the eight gates (§6.2) —; the ledger down by 18,000, told by a 317
//   7. the payment: 8006 — rs.d the triple (who fired first, who was left standing, which chamber was live), rs.t the result string,
//      jpr the three reels, iJp false, p.wm what the paytable gives, tJpV the pool after the round's 1 %; no frame of the round told the
//      outcome before it; the cylinder's invariant holds; and sha256(rs.t) is the md5 the open published (§7)
//   8. the books: the gold = before − 18,000 + wm, told by a 317 (its order against the 8006 written down, §9); the round's own ledger
//      transactions — three bets and the settlement — moved the player, the round's escrow (back to 0) and the house capital, nothing else
//   9. a line of chat told back; the table again (8000, gS 3): rs, htr ending with the round, cH holding the line; 8011: an empty jpl
//      (no pop); 8016: the player with its gold
//  10. REST: the history vgmn_98 — the round, stake, net, Win or Lose, its md5, result string, its stakes by eid and what each gave —;
//      the ranking top/vgmn_98/daily/win — the player's fullname and total when it won and is not a test account
//  11. the lobby's 10001 after the round: the row of 98 at the pool after it
//  12. 8001 sent, the sockets closed; 611's switch closed again by the worker, read back closed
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
if (Object.values(cfg).some((v) => !v)) {
  console.error('genb-russianroulette-wire.mjs is run by e2e/genb-local.mjs (E2E_PHASES=russianroulette-wire)');
  process.exit(2);
}
const GAME = 611;
const LOBBY_GID = 98;
const PLUGIN = 'roulettePlugin';
// The commands (RussianRouletteWire; T666/RRDefine.ts, T661/RRRequestHandle.ts).
const SUBSCRIBE = 8000;
const LEAVE = 8001;
const BET = 8002;
const CHAT = 8008;
const REBET = 8010;
const POPS = 8011;
const PLAYERS = 8016;
const START = 8005;
const END = 8006;
const ERROR = 1;
// The gates in the order every bs carries them: green 10, red 11, then the chambers 1..6 (§1).
const EIDS = [10, 11, 1, 2, 3, 4, 5, 6];
const GREEN = 10;
const RED = 11;
// The paytable in percent (Paytable): a colour pays twice, a chamber six times, the stake INCLUDED, no rake.
const COLOUR_PERCENT = 200;
const CHAMBER_PERCENT = 600;
const percentOf = (eid) => (eid === GREEN || eid === RED ? COLOUR_PERCENT : CHAMBER_PERCENT);
// The bets: two by 8002, then one 8010 of two gates for the same round.
const BETS = [{ eid: GREEN, chip: 10_000 }, { eid: RED, chip: 5_000 }];
const REBETS = [{ eid: 3, v: 2_000 }, { eid: GREEN, v: 1_000 }];
const STAKED = BETS.reduce((sum, b) => sum + b.chip, 0) + REBETS.reduce((sum, b) => sum + b.v, 0);
// The contract's numbers: bets for 20 s on the client's clock, closed 3 s before (§4); the pool's seed and its 100 parts in 10,000 (§8).
const BETTING_MS = 20_000;
const CLOSES_BEFORE_MS = 3_000;
const SEED = 50_000_000;
const CONTRIBUTION_BPS = 100;
const TOO_LATE = 'Đã hết thời gian đặt cược.';
const TOO_SMALL = 'Mức cược tối thiểu là 500.';
const CHAT_LINE = 'chao ban';
const MAIN = 1; // player_main
const RUSSIAN_ROULETTE_ROUND = 51; // LedgerReferenceKind.RussianRouletteRound
const ESCROW_KIND = 83; // AccountKind.RussianRouletteRoundEscrow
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
const rouletteRow = (f) => f?.[1]?.Js?.find((r) => r.gid === LOBBY_GID) ?? null;
// The eight gates, in the wire's order, each with the bettors, the zone's own stake and the table's (§6.1).
const eightGates = (bs, keys) => Array.isArray(bs) && bs.length === EIDS.length
  && bs.every((g, i) => g.eid === EIDS[i] && keys.every((k) => Number.isInteger(g[k]) && g[k] >= 0));
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);
const sha256 = (text) => crypto.createHash('sha256').update(text, 'utf8').digest('hex');
// 🔴 The cylinder's invariant (§1): firing alternates from the starter, so the starter is left standing on an even chamber and only then.
const standing = (starter, chamber) => (chamber % 2 === 0 ? starter : 21 - starter);
const triple = (d) => Array.isArray(d) && d.length === 3 && [GREEN, RED].includes(d[0]) && [GREEN, RED].includes(d[1])
  && Number.isInteger(d[2]) && d[2] >= 1 && d[2] <= 6 && d[1] === standing(d[0], d[2]);
const reels = (jpr) => Array.isArray(jpr) && jpr.length === 3 && jpr.every((s) => Number.isInteger(s) && s >= 1 && s <= 12);
// What a stake on a gate gives back, the stake included (§2): a colour wins when its gunman is left standing, a chamber when it was live.
const returnOf = (chip, eid, [, winner, chamber]) => (eid === winner || eid === chamber ? (chip * percentOf(eid)) / 100 : 0);
// The result's string, which the client parses itself (Commitment.ResultText; T666/RRUtil.ts:32-44).
const resultText = (sid, [, winner, chamber], key) => `#${sid}:___[${winner === RED ? 'RED' : 'GREEN'} - Viên đạn ${chamber}]___[${key}]`;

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
  const switched = JSON.parse(worker(['game-switch', String(GAME), 'open', '--by', 'e2e-russianroulette', '--note', 'genb-russianroulette-wire']));
  const opened = await until(() => query(`SELECT count(*) FROM game.russianroulette_round WHERE game_id = ${GAME} AND status = 1`) === '1', 30_000);
  step('611\'s switch: closed as V930 brings it in, opened by the worker; a round taking bets', before === 'f' && Boolean(switched) && switchOpen() === 't' && Boolean(opened), { before });

  // 3. The lobby's 10001: the row of 98 at the pool's seed. Its answer, or the pump's next push (a reading is kept 2 s, SlotBoard.Every).
  let from = mini.frames.length;
  mini.send([6, 'MiniGame', 'lobbyPlugin', { cmd: 10001 }]);
  const lobbyRow = rouletteRow(await mini.next((f) => cmd(10000)(f) && rouletteRow(f) !== null, 15_000, from));
  step('the lobby\'s 10001: Cò Quay Nga\'s row under 98 — b 0, aid 1, J the seed', lobbyRow?.b === 0 && lobbyRow.aid === 1 && lobbyRow.J === SEED && pool() === SEED, { row: lobbyRow });

  // 4. 8000: the table.
  const before0 = gold();
  from = mini.frames.length;
  send({ cmd: SUBSCRIBE });
  const table = await mini.next(cmd(SUBSCRIBE), 15_000, from);
  const t = table?.[1] ?? {};
  const counter = Number(query(`SELECT max(counter) FROM game.russianroulette_round WHERE game_id = ${GAME}`));
  step('8000: sid the round\'s counter, gS, rmT, tFB 20000, tFD 3000, tTU, the eight gates in the wire\'s order, p (the gold is the card socket\'s 317, not this frame), cH, tJpV, iJp false, md5 while it takes bets; no htr before a round ended; no result at gS 2',
    t.sid === counter && [1, 2, 3].includes(t.gS) && Number.isInteger(t.rmT) && t.rmT >= 0 && t.tFB === BETTING_MS && t.tFD === CLOSES_BEFORE_MS && t.tTU >= 1
    && eightGates(t.bs, ['bc', 'b', 'v']) && t.bs.every((g) => g.b === 0) && t.p?.uid === String(playerId) && t.p?.dn === displayName
    && t.p?.m === before0 && t.p?.wm === 0 && t.p?.jpV === 0 && /^Avatar[0-9]{1,2}$/.test(t.p?.a ?? '')
    && Array.isArray(t.cH) && t.tJpV === SEED && t.iJp === false && same(t.htr, [])
    && (t.gS !== 2 || (/^[0-9a-f]{64}$/.test(t.md5 ?? '') && t.rs === undefined && t.ljprs === undefined)),
  { sid: t.sid, counter, gS: t.gS, rmT: t.rmT, tFB: t.tFB, tFD: t.tFD, tTU: t.tTU, p: t.p ?? null, gold: before0, tJpV: t.tJpV, iJp: t.iJp ?? null, htr: t.htr ?? null, md5: t.md5 ?? null });

  // A round taking bets with at least `leftMs` to its close: the table's, or the next 8005's (its bets close tFB − tFD after it, §4). The
  // next open is a whole show away — up to 48.5 s after the settlement (RoundSchedule.ShowsFor) — so the wait here is a long one.
  let current = t.gS === 2 ? { sid: t.sid, md5: t.md5, closesAt: table.__at + t.rmT - CLOSES_BEFORE_MS, from: mini.frames.indexOf(table) } : null;
  let seen = mini.frames.indexOf(table) + 1;
  async function bettingRound(leftMs) {
    for (;;) {
      if (current && current.closesAt - Date.now() >= leftMs) return current;
      const started = await mini.next(cmd(START), 90_000, seen);
      if (!started) return null;
      seen = mini.frames.indexOf(started) + 1;
      current = { sid: started[1].sid, md5: started[1].md5, closesAt: started.__at + BETTING_MS - CLOSES_BEFORE_MS, from: seen - 1 };
    }
  }

  // 5. A round with time to spare, its commitment published and nothing of its outcome on the wire.
  const round = await bettingRound(8_000);
  const roundId = round && query(`SELECT id FROM game.russianroulette_round WHERE game_id = ${GAME} AND counter = ${round.sid}`);
  const stored = roundId && query(`SELECT md5 FROM game.russianroulette_round WHERE id = ${roundId}`);
  step('a round taking bets: its 8005 (or the table) names it and publishes the md5 the database holds — 64 hex, the open\'s commitment',
    Boolean(round) && /^[0-9]+$/.test(roundId ?? '') && /^[0-9a-f]{64}$/.test(round.md5 ?? '') && round.md5 === stored,
  { sid: round?.sid ?? null, md5: round?.md5 ?? null, stored });

  // 6. The two refusals first — a frame that arrived after the close would answer "closed" to both, so they go while the round surely
  // still takes bets —, then the bets and the rebet. 🔴 An 8002 carries no sid (§6.2), so the refusal that names a round is the 8010's.
  const ledgerBefore = ledgerAccounts(query);
  const cardFrom = card.frames.length;
  const betsFrom = mini.frames.length;
  from = mini.frames.length;
  send({ cmd: BET, b: 300, aid: 1, eid: 4 });
  const small = await mini.next((f) => cmd(BET)(f) || cmd(ERROR)(f), 10_000, from);
  from = mini.frames.length;
  send({ cmd: REBET, b: [{ eid: 2, v: 1_000 }], sid: round.sid - 1, aid: 1, iRB: true });
  const stale = await mini.next((f) => cmd(BET)(f) || cmd(ERROR)(f), 10_000, from);
  step('an 8002 of 300, and an 8010 naming the round before: the error frame alone each — cmd, mgs "Mức cược tối thiểu là 500." and "Đã hết thời gian đặt cược." —, no 8002, nothing moved',
    cmd(ERROR)(small) && same(Object.keys(small[1]), ['cmd', 'mgs']) && small[1].mgs === TOO_SMALL
    && cmd(ERROR)(stale) && same(Object.keys(stale[1]), ['cmd', 'mgs']) && stale[1].mgs === TOO_LATE && gold() === before0,
  { small: small?.[1] ?? null, stale: stale?.[1] ?? null });
  const answers = [];
  for (const { eid, chip } of BETS) {
    from = mini.frames.length;
    send({ cmd: BET, b: chip, aid: 1, eid });
    answers.push(await mini.next((f) => cmd(BET)(f) || cmd(ERROR)(f), 10_000, from));
  }
  from = mini.frames.length;
  send({ cmd: REBET, b: REBETS, sid: round.sid, aid: 1, iRB: false });
  answers.push(await mini.next((f) => cmd(BET)(f) || cmd(ERROR)(f), 10_000, from));
  const own = (eid) => BETS.filter((b) => b.eid === eid).reduce((sum, b) => sum + b.chip, 0)
    + REBETS.filter((b) => b.eid === eid).reduce((sum, b) => sum + b.v, 0);
  const last = answers.at(-1)?.[1]?.bs;
  const afterBets = gold();
  const betPush = await card.next((f) => cmd(317)(f) && f[1]?.As?.gold === afterBets, 15_000, cardFrom);
  step('8002 of 10,000 on eid 10 then 5,000 on eid 11, then an 8010 of 2,000 on eid 3 and 1,000 on eid 10: each answered by an 8002 with the eight gates, its own added; the gold down by 18,000, told by a 317',
    answers.every((a) => cmd(BET)(a) && eightGates(a[1].bs, ['b', 'v'])) && last.every((g) => g.b === own(g.eid) && g.v >= g.b)
    && afterBets === before0 - STAKED && Boolean(betPush), { answers: answers.map((a) => a?.[1]?.bs ?? a?.[1] ?? null), gold: afterBets });

  // 7. The payment: its 8006, or the table gS 3 (a narrator that saw the settlement late).
  const paid = (f) => (cmd(END)(f) || (cmd(SUBSCRIBE)(f) && f[1].gS === 3)) && f[1].sid === round.sid;
  const ended = await mini.next(paid, round.closesAt - Date.now() + 40_000, betsFrom);
  const e = ended?.[1] ?? {};
  const shown = e.rs?.d ?? [];
  const wm = triple(shown)
    ? [...BETS.map((b) => ({ eid: b.eid, v: b.chip })), ...REBETS].reduce((sum, b) => sum + returnOf(b.v, b.eid, shown), 0)
    : 0;
  const grown = SEED + Math.floor((STAKED * CONTRIBUTION_BPS) / 10_000);
  const endedAt = mini.frames.indexOf(ended);
  const early = mini.frames.slice(round.from, endedAt).filter((f) => Array.isArray(f) && f[1]?.sid === round.sid
    && (f[1].rs !== undefined || f[1].jpr !== undefined || f[1].ljprs !== undefined));
  const key = query(`SELECT result_key FROM game.russianroulette_round WHERE id = ${roundId}`);
  const text = triple(shown) ? resultText(round.sid, shown, key) : null;
  const drawn = query(`SELECT drawn_starter || ',' || drawn_chamber || ',' || result_source FROM game.russianroulette_round WHERE id = ${roundId}`);
  step('the payment: 8006 (or the table gS 3) — rs.d the triple the cylinder allows, rs.t the round\'s string, jpr three reels, iJp false, p.wm by the paytable, tJpV the pool after the round\'s 1 %; no frame before it told the outcome; sha256(rs.t) is the md5 the open published, and the round shows what it drew (result_source 1)',
    Boolean(ended) && triple(shown) && early.length === 0 && e.rs?.t === text && sha256(e.rs.t) === round.md5
    && pool() === grown && e.tJpV === grown && drawn === `${shown[0]},${shown[2]},1`
    && (e.cmd === SUBSCRIBE ? reels(e.ljprs) && e.iJp === false : reels(e.jpr) && e.iJp === false && e.p?.wm === wm && e.p?.jpV === 0),
  { by: e.cmd ?? null, rs: e.rs ?? null, jpr: e.jpr ?? e.ljprs ?? null, iJp: e.iJp ?? null, wm: e.p?.wm ?? null, expected: wm, tJpV: e.tJpV ?? null, pool: pool(), drawn, early: early.length });

  // 8. The books.
  const settled = await until(() => query(`SELECT status FROM game.russianroulette_round WHERE id = ${roundId}`) === '3', 30_000);
  const final = gold();
  const lastPush = await until(() => card.frames.slice(cardFrom).find((f) => cmd(317)(f) && f[1]?.As?.gold === final), 15_000);
  const order = lastPush && ended ? (lastPush.__at < ended.__at ? `317 first by ${ended.__at - lastPush.__at} ms` : `the 8006 first by ${lastPush.__at - ended.__at} ms`) : null;
  const moved = movedAccounts(ledgerBefore, ledgerAccounts(query));
  const transactions = query(`SELECT count(*) FROM ledger.transaction WHERE reference_kind = ${RUSSIAN_ROULETTE_ROUND} AND reference_id = ${roundId}`);
  const net = query(`SELECT k.name, coalesce(a.owner_id::text, ''), sum(e.amount)
      FROM ledger.entry AS e JOIN ledger.transaction AS t ON t.id = e.transaction_id JOIN ledger.account AS a ON a.id = e.account_id JOIN ledger.account_kind AS k ON k.code = a.kind
     WHERE t.reference_kind = ${RUSSIAN_ROULETTE_ROUND} AND t.reference_id = ${roundId} GROUP BY 1, 2 ORDER BY 1, 2`).split('\n').filter(Boolean)
    .map((line) => line.split('|')).map(([kind, owner, sum]) => ({ kind, owner, delta: Number(sum) }));
  const netOf = (kind, owner) => net.find((a) => a.kind === kind && (owner === undefined || a.owner === owner))?.delta;
  const escrow = Number(query(`SELECT balance FROM ledger.account WHERE kind = ${ESCROW_KIND} AND owner_id = ${roundId}`));
  const playerMoved = moved.filter((a) => a.owner === playerId);
  step('the books: the round settled; the gold = before − 18,000 + wm, told by a 317; the round\'s three bets and its settlement moved the player, its escrow (back to 0) and the house capital alone',
    Boolean(settled) && final === before0 - STAKED + wm && Boolean(lastPush) && transactions === '4' && net.length === 3
    && netOf('player_main', playerId) === wm - STAKED && netOf('russian_roulette_round_escrow') === 0 && netOf('house_capital') === STAKED - wm && escrow === 0
    && playerMoved.length === 1 && playerMoved[0].kind === 'player_main' && playerMoved[0].delta === wm - STAKED,
  { final, expected: before0 - STAKED + wm, transactions, net, escrow, order, playerMoved });
  console.log(`info the settlement's 317 and the 8006 (contract §9, written down, not held): ${order}`);

  // 9. A line of chat, the table again, the jackpot history, the players.
  from = mini.frames.length;
  send({ cmd: CHAT, mgs: CHAT_LINE });
  const said = await mini.next(cmd(CHAT), 10_000, from);
  step('8008: the line told back under its writer\'s id and name, no "c"',
    same(Object.keys(said?.[1] ?? {}), ['cmd', 'uid', 'fu', 'mgs', 'tst']) && said[1].uid === String(playerId)
    && said[1].fu === displayName && said[1].mgs === CHAT_LINE && Number.isInteger(said[1].tst), { line: said?.[1] ?? null });
  from = mini.frames.length;
  send({ cmd: SUBSCRIBE });
  const again = (await mini.next(cmd(SUBSCRIBE), 10_000, from))?.[1] ?? {};
  const lastRound = again.htr?.at(-1);
  step('8000 again: htr ending with the round (sid, its triple), cH holding the line; in its payout phase rs the round\'s, ljprs its reels and p.wm what it paid',
    same(lastRound, { sid: round.sid, d: shown }) && again.cH?.some((l) => l.mgs === CHAT_LINE && l.fu === displayName)
    && (again.sid !== round.sid || (again.gS === 3 && same(again.rs?.d, shown) && again.rs?.t === text && reels(again.ljprs) && again.p?.wm === wm && again.tFP > 0)),
  { sid: again.sid, gS: again.gS, htr: again.htr?.slice(-2) ?? null, cH: again.cH ?? null, p: again.p ?? null, tFP: again.tFP ?? null });
  from = mini.frames.length;
  send({ cmd: POPS });
  const pops = (await mini.next(cmd(POPS), 10_000, from))?.[1];
  send({ cmd: PLAYERS, pS: 25, pI: 0 });
  const people = (await mini.next(cmd(PLAYERS), 10_000, from))?.[1];
  const me = people?.ps?.find((p) => p.dn === displayName);
  step('8011: no pop yet, an empty jpl; 8016: the player at the table by its name, its gold, an avatar of the atlas',
    same(pops?.jpl, []) && people?.tC >= 1 && me?.m === final && me?.uid === String(playerId) && /^Avatar[0-9]{1,2}$/.test(me?.a ?? ''), { jpl: pops?.jpl ?? null, tC: people?.tC, me: me ?? null });

  // 10. REST.
  const history = await call('GET', `${pathOf(profile.body.bet_history_url)}/?from=0&size=9&game_id=vgmn_98`, { xToken: session.session_id });
  const row = history.body?.data?.[0]?._source;
  let yourBet = null;
  try {
    yourBet = JSON.parse(row?.game_your_bet ?? 'null');
  } catch {
    yourBet = null;
  }
  const byEid = [...BETS.map((b) => ({ eid: b.eid, v: b.chip })), ...REBETS]
    .reduce((all, b) => ({ ...all, [b.eid]: (all[b.eid] ?? 0) + b.v }), {});
  const mine = EIDS.filter((eid) => byEid[eid] !== undefined)
    .map((eid) => ({ eid, b: byEid[eid], wm: returnOf(byEid[eid], eid, shown) }));
  step('the history vgmn_98: the round — its stake, net, Win or Lose; its md5, result string, triple, its stakes by eid and what each gave, jpV and tB',
    history.http === 200 && history.body?.total === 1 && row?.id === round.sid && row.game_stake === STAKED && row.game_winlost === wm - STAKED
    && row.game_ticket_status === (wm > STAKED ? 'Win' : 'Lose') && yourBet?.sid === round.sid && yourBet.md5 === round.md5
    && same(yourBet.rs, { d: shown, t: text }) && same(yourBet.bs, mine) && yourBet.jpV === 0 && yourBet.tB === STAKED,
  { total: history.body?.total, row: row ?? null, expected: mine });
  const ranking = pathOf(profile.body.rankingConfig.urlRanking);
  const wins = await call('GET', `${ranking}top/vgmn_98/daily/win`, { xToken: session.session_id });
  const testAccount = query(`SELECT is_test_account FROM identity.player WHERE id = ${playerId}`) === 't';
  const listed = (wins.body?.data ?? []).find((r) => r.fullname === displayName);
  step('the ranking top/vgmn_98/daily/win: the player\'s fullname and total when it won and is not a test account',
    wins.http === 200 && Array.isArray(wins.body?.data) && (wm > STAKED && !testAccount ? listed?.total === wm - STAKED : !listed),
  { rows: wins.body?.data?.length ?? null, listed: listed ?? null, testAccount });

  // 11. The lobby's row after the round.
  from = mini.frames.length;
  mini.send([6, 'MiniGame', 'lobbyPlugin', { cmd: 10001 }]);
  const lobbyAfter = rouletteRow(await mini.next((f) => cmd(10000)(f) && rouletteRow(f)?.J === grown, 15_000, from));
  step('the lobby\'s 10001 after the round: the row of 98 at the pool after it', lobbyAfter?.J === grown, { row: lobbyAfter });

  // 12. Out.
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
// 611's switch as it came in: closed, read back — whatever happened above.
try {
  worker(['game-switch', String(GAME), 'close', '--by', 'e2e-russianroulette', '--note', 'genb-russianroulette-wire over']);
  const closedAgain = switchOpen() === 'f';
  console.log(`${closedAgain ? 'PASS' : 'FAIL'} 611's switch closed again, read back: ${switchOpen()}`);
  steps.push({ name: '611\'s switch closed again', ok: closedAgain, detail: null });
  if (!closedAgain) ok = false;
} catch (error) {
  ok = false;
  console.log(`FAIL 611's switch not closed again: ${String(error?.message ?? error).slice(0, 400)}`);
}
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-russianroulette-wire.json`), JSON.stringify({ portal: cfg.portal, ok, steps }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-russianroulette-wire`);
process.exit(ok ? 0 : 1);
