#!/usr/bin/env node
// Tài Xỉu MD5 (gid 101, game 2100) on a gen B portal's server WITHOUT a browser (the lane's M3d; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md):
// the frames the client sends, in its order, on the site e2e/genb-local.mjs makes (phase txmd5-wire), every one with the site's Origin.
//   1. logged in as e2e/genb-wire.mjs logs in (profile, captcha, login, session check); both sockets open, LogIn accepted on each
//   2. the game's switch opened by the worker's game-switch, as the operator opens it; 2000 answered with a snapshot
//   2b. the lobby's icon (M3e, §3.10): the lobby's 10001 with the window open — its 10000 with MD5's row (gid 101, J 0, b 0, a road of
//      totals), no 2011 while the window watches the game —; 2001 — a fresh 2011 (gS, rmT, tFB, tFP, bs; the dice only in the result
//      phase, never the md5 or rs), then the 1015 of the totals —; 2000 again
//   3-4. (gone since V770: MD5 has no fund to refuse a bet or to be filled — the house pays out of its capital, 17/12)
//   5. a bet of 10,000 on Tài in a round taking bets: 2002 with the bet, cmd 317 with the ledger's balances on the card socket; the house's
//      capital moved by what the round's win would add to its stakes (its reserve, the commitment's own), on the bet's transaction
//   6. the round's result: its 2006, or — when the narrator saw the close late (over its lag, TaiXiuNarrator) — the fresh snapshot gS 3 it
//      sends every zone instead (§3.1); either with dice, rs, wm. MD5(rs) is the md5 the round showed before its bets (2005 or the
//      snapshot), rs names its sid and dice, wm = ⌊10,000 × 1.98⌋ on Tài and 0 on Xỉu
//   7. settled: the ledger's balance = before − 10,000 + wm, told by a 317; the round's transactions moved the house's capital by
//      10,000 − wm all told, and no fund; 2009 of the round: its dice, md5, rs and the bet
//   8. REST: the history vgmn_101 shows the round (stake, net, dice); the ranking top/vgmn_101/daily/win answers, the player in it when it
//      won (and is not a test account); top-jp/vgmn_101 is empty
//   9. the lobby's 10001 again: MD5's row, J 0, its road ending with the round's total
//  10. 2001 sent, the sockets closed
// Nothing prints a token, a password, a handle or an answer: they live in this process's variables alone.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';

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
  console.error('genb-txmd5-wire.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
const GAME = 2100;
const PLUGIN = 'taixiuKCBPlugin';
const STAKE = 10_000;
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
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
// What the round's own transactions (reference: the round) moved the house's capital by (kind 31, its one account), all told; and the
// entries of MD5's fund (none since V770: rounds pay out of the capital).
const capitalMovedBy = (roundId) => Number(query(`SELECT coalesce(sum(e.amount), 0) FROM ledger.transaction AS t
   JOIN ledger.entry AS e ON e.transaction_id = t.id JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = 31 AND a.owner_id IS NULL
  WHERE t.reference_kind = 2 AND t.reference_id = ${roundId}`));
const fundEntries = () => Number(query(`SELECT count(*) FROM ledger.entry AS e JOIN game.house_fund AS f ON f.account_id = e.account_id WHERE f.game_id = ${GAME}`));
const bookOf = (sid) => query(`SELECT r.id || '|' || c.reserve FROM game.round AS r JOIN game.taixiu_md5_round AS c ON c.round_id = r.id
  WHERE r.game_id = ${GAME} AND r.sid = ${sid}`).split('|').map(Number);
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
      protocol: socket.protocol,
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
const cmd = (c) => (f) => Array.isArray(f) && f[0] === 5 && f[1]?.cmd === c;
const lobbyUpdate = (c) => (f) => cmd(1015)(f) && f[1].d?.cmd === c;
const md5Row = (f) => f?.[1]?.Js?.find((r) => r.gid === 101) ?? null;
const sides = (bs) => Array.isArray(bs) && bs.length === 2 && bs[0].eid === 1 && bs[1].eid === 2 && bs.every((b) => Number.isInteger(b.v) && b.v >= 0);
const refusal = (f) => Array.isArray(f) && f[0] === 5 && f[1]?.cmd === 1 && f[1]?.c === 2001;
const md5Of = (text) => crypto.createHash('md5').update(text, 'utf8').digest('hex');
const sideOf = (d) => (d[0] + d[1] + d[2] >= 11 ? 1 : 2);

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

  // 2. The switch opened; the snapshot.
  const switched = JSON.parse(worker(['game-switch', String(GAME), 'open', '--by', 'e2e-txmd5', '--note', 'genb-txmd5-wire']));
  let from = mini.frames.length;
  send({ cmd: 2000 });
  const snapshot = await mini.next(cmd(2000), 15_000, from);
  step('the switch opened; 2000 answered with a snapshot: sid, gS, rmT, tFB, bs, cH, tJpV 0', Boolean(switched) && Number.isInteger(snapshot?.[1]?.sid)
    && [1, 2, 3].includes(snapshot[1].gS) && Number.isFinite(snapshot[1].tFB) && Array.isArray(snapshot[1].bs) && Array.isArray(snapshot[1].cH) && snapshot[1].tJpV === 0,
  { sid: snapshot?.[1]?.sid, gS: snapshot?.[1]?.gS, rmT: snapshot?.[1]?.rmT, tFB: snapshot?.[1]?.tFB });
  const bettingMs = snapshot[1].tFB;

  // A round taking bets with at least `leftMs` to go: the snapshot's, or the next 2005's. Its md5 is the one shown before any bet.
  let current = snapshot[1].gS === 2 ? { sid: snapshot[1].sid, md5: snapshot[1].md5, closesAt: snapshot.__at + snapshot[1].rmT } : null;
  let seen = mini.frames.indexOf(snapshot) + 1;
  async function bettingRound(leftMs) {
    for (;;) {
      if (current && current.closesAt - Date.now() >= leftMs) return current;
      const started = await mini.next(cmd(2005), bettingMs + 60_000, seen);
      if (!started) return null;
      seen = mini.frames.indexOf(started) + 1;
      current = { sid: started[1].sid, md5: started[1].md5, closesAt: started.__at + bettingMs };
    }
  }

  // 2b. The lobby's icon: 10001 with the window open, then 2001, then 2000 again (TXN5 = T103/TXMd5MinigameNode.ts:185-306).
  from = mini.frames.length;
  mini.send([6, 'MiniGame', 'lobbyPlugin', { cmd: 10001 }]);
  const rows = await mini.next(cmd(10000), 10_000, from);
  const lobbyRow = md5Row(rows);
  await sleep(1_500);
  const quiet = !mini.frames.slice(from).some(cmd(2011));
  const lobbyFrom = mini.frames.length;
  send({ cmd: 2001 });
  const icon = await mini.next(cmd(2011), 10_000, lobbyFrom);
  const iconMoney = await mini.next(lobbyUpdate(2007), 10_000, lobbyFrom);
  const shown = icon?.[1] ?? {};
  const fields = Object.keys(shown).filter((k) => !['d1', 'd2', 'd3'].includes(k)).join(',');
  step('10001 with the window open: MD5\'s row (gid 101, J 0, b 0, a road of totals), no 2011; 2001: a fresh 2011 — gS, rmT, tFB, tFP, bs; dice only at gS 3; no md5, no rs — and the 1015 of the totals',
    lobbyRow?.J === 0 && lobbyRow.b === 0 && lobbyRow.aid === 1 && Array.isArray(lobbyRow.lRs) && lobbyRow.lRs.length <= 10 && lobbyRow.lRs.every((t) => Number.isInteger(t) && t >= 3 && t <= 18)
    && quiet && fields === 'cmd,gS,rmT,tFB,tFP,bs' && [1, 2, 3].includes(shown.gS) && shown.rmT >= 0 && shown.tFB === bettingMs && Number.isFinite(shown.tFP)
    && sides(shown.bs) && (shown.gS === 3 || shown.d1 === undefined) && shown.md5 === undefined && shown.rs === undefined && sides(iconMoney?.[1]?.d?.bs),
  { row: lobbyRow, quiet, icon: shown, money: iconMoney?.[1]?.d ?? null });
  from = mini.frames.length;
  send({ cmd: 2000 });
  step('2000 again: the window\'s snapshot', Boolean(await mini.next(cmd(2000), 10_000, from)));

  // 3-4. Gone since V770 (no fund: nothing refuses a bet for it, nothing fills it).
  const before = gold();
  let round;

  // 5. A bet on Tài.
  round = await bettingRound(5_000);
  const md5 = round.md5;
  const [roundId] = bookOf(round.sid);
  from = mini.frames.length;
  const cardFrom = card.frames.length;
  send({ cmd: 2002, b: STAKE, sid: round.sid, aid: 1, eid: 1, sqe: false, a: false });
  const taken = await mini.next((f) => refusal(f) || cmd(2002)(f), 10_000, from);
  const afterBet = gold();
  const betPush = await card.next(cmd(317), 15_000, cardFrom);
  step('a bet of 10,000 on Tài: 2002 with it, the ledger down by it, a 317 of the ledger', cmd(2002)(taken)
    && JSON.stringify(taken[1].bs.filter((b) => b.b > 0)) === JSON.stringify([{ eid: 1, b: STAKE }]) && afterBet === before - STAKE && betPush?.[1]?.As?.gold === afterBet,
  { frame: taken, gold: afterBet, cmd317: betPush?.[1]?.As?.gold ?? null });
  // Nobody else bets on this site: the book is the player's alone — Tài returns 19,800 on 10,000 staked, so the reserve is 9,800.
  const [, reserve] = bookOf(round.sid);
  const reserved = capitalMovedBy(roundId);
  step('the bet taken out of no fund: the house\'s capital moved into the round\'s escrow by the round\'s reserve (9,800)', reserve === 9_800
    && reserved === -reserve && fundEntries() === 0, { reserve, reserved, fundEntries: fundEntries() });

  // 6. The round's result: its 2006, or the fresh snapshot gS 3 of a narrator that saw the close late.
  const result = (f) => cmd(2006)(f) || (cmd(2000)(f) && f[1].gS === 3 && f[1].sid === round.sid);
  const ended = await mini.next(result, round.closesAt - Date.now() + 30_000, from);
  const e = ended?.[1] ?? {};
  const dice = [e.d1, e.d2, e.d3];
  const wm = sideOf(dice) === 1 ? Math.floor((STAKE * 19_800) / 10_000) : 0;
  step('the result (2006, or a snapshot gS 3): dice, rs; MD5(rs) = the md5 shown before the bets; rs names the sid and the dice; wm as the payout', Boolean(ended)
    && dice.every((d) => Number.isInteger(d) && d >= 1 && d <= 6) && typeof e.rs === 'string' && e.rs.startsWith(`#${round.sid}{${dice.join('-')}}`)
    && typeof md5 === 'string' && /^[0-9a-f]{32}$/.test(md5) && md5Of(e.rs) === md5 && e.wm === wm && e.tJpV === 0 && (e.cmd === 2000 || e.iJp === false),
  { by: e.cmd ?? null, sid: round.sid, dice, md5, wm: e.wm, expected: wm });

  // 7. Settled: the ledger, a 317, then 2009.
  const settled = await until(() => query(`SELECT status FROM game.round WHERE game_id = ${GAME} AND sid = ${round.sid}`) === '3', 40_000);
  const final = gold();
  const lastPush = await until(() => card.frames.slice(cardFrom).filter(cmd(317)).find((f) => f[1]?.As?.gold === final), 15_000);
  step('settled: the ledger = before − 10,000 + wm, told by a 317', Boolean(settled) && final === before - STAKE + wm && Boolean(lastPush), { final, expected: before - STAKE + wm });
  const net = capitalMovedBy(roundId);
  step('the round moved the house\'s capital by 10,000 − wm all told, and no fund', net === STAKE - wm && fundEntries() === 0, { net, expected: STAKE - wm, fundEntries: fundEntries() });
  from = mini.frames.length;
  send({ cmd: 2009, sid: String(round.sid), aid: '1' });
  const detail = await mini.next(cmd(2009), 10_000, from);
  const d = detail?.[1] ?? {};
  const mine = (d.bs ?? []).flatMap((p) => p.bs ?? []);
  step('2009 of the round: its dice, md5, rs and the bet', d.sid === round.sid && d.ended !== false && d.d1 === dice[0] && d.d2 === dice[1] && d.d3 === dice[2]
    && d.md5 === md5 && d.rs === e.rs && mine.length === 1 && mine[0].eid === 1 && mine[0].b === STAKE, { sid: d.sid, bets: mine.length });

  // 8. REST.
  const history = await call('GET', `${pathOf(profile.body.bet_history_url)}/?from=0&size=6&game_id=vgmn_101`, { xToken: session.session_id });
  const row = history.body?.data?.[0];
  step('the history vgmn_101: the round, its stake, net and dice', history.http === 200 && history.body?.total === 1 && row?._source?.id === round.sid
    && row._source.game_stake === STAKE && row._source.game_winlost === wm - STAKE && JSON.stringify(row.result) === JSON.stringify({ dice1: dice[0], dice2: dice[1], dice3: dice[2] }),
  { total: history.body?.total, row });
  const ranking = pathOf(profile.body.rankingConfig.urlRanking);
  const wins = await call('GET', `${ranking}top/vgmn_101/daily/win`, { xToken: session.session_id });
  const testAccount = query(`SELECT is_test_account FROM identity.player WHERE id = ${playerId}`) === 't';
  const listed = (wins.body?.data ?? []).find((r) => r.uid === playerId);
  const jackpots = await call('GET', `${ranking}top-jp/vgmn_101/daily`, { xToken: session.session_id });
  step('the ranking top/vgmn_101: answered, the player in it when it won and is not a test account; top-jp/vgmn_101 empty', wins.http === 200
    && Array.isArray(wins.body?.data) && (wm > 0 && !testAccount ? listed?.game_winlost === wm - STAKE : !listed) && jackpots.http === 200 && jackpots.body?.data?.length === 0,
  { rows: wins.body?.data?.length ?? null, listed: listed ?? null, testAccount, jackpots: jackpots.body?.data?.length ?? null });

  // 9. The lobby's 10001 again: the round's total last on MD5's road, J 0.
  from = mini.frames.length;
  mini.send([6, 'MiniGame', 'lobbyPlugin', { cmd: 10001 }]);
  // Its answer, or the pump's next push: a reading is kept for 2 s (SlotBoard.Every).
  const total = dice[0] + dice[1] + dice[2];
  const after = md5Row(await mini.next((f) => cmd(10000)(f) && md5Row(f)?.lRs?.at(-1) === total, 10_000, from)
    ?? mini.frames.slice(from).filter(cmd(10000)).at(-1));
  step('10001 after the settlement: MD5\'s row, J 0, its road ending with the round\'s total', after?.J === 0
    && after.lRs?.at(-1) === total, { row: after, total });

  // 10. Out.
  send({ cmd: 2001 });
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
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-txmd5-wire.json`), JSON.stringify({ portal: cfg.portal, ok, steps }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-txmd5-wire`);
process.exit(ok ? 0 : 1);
