#!/usr/bin/env node
// A round of Long Tu (612, the client's vgmn_203; docs/cong/go88/HOP-DONG-LONG-TU.md) on a gen B portal's server WITHOUT a browser (step
// L5): the frames the client sends, in its order, on the site e2e/genb-local.mjs makes (E2E_PHASES=longtu-wire), every one with the site's
// Origin. The game has no jackpot and no numeric gid (the lobby tile goes by the string alone, contract §0), so no lobby board row is
// read here. No admin either: its admin page is the game's last package, so every round shows the cards it drew -- which is what lets this
// script check the commitment.
//   1. logged in as e2e/genb-hachong-wire.mjs logs in (profile, captcha, login, session check); both sockets open, LogIn accepted on each
//   2. 612's switch, closed as V940 brings it in, opened by the worker's game-switch as the operator opens it; a round opens
//   3. 15000: the table -- sid the round's counter, gS, rmT, tFB 45000, tFD 2000, tRmT, the six cells by eid, the cards turned over, the
//      running turn's quotes (cB) and the turns gone by (pBs), the md5 while it takes bets, p, ps, tPs, tTU, htr, cH (contract §6.1)
//   4. the round caught while turn 1 takes bets: its 15005 names it and publishes the hash the database holds, and the wire carries ONE
//      card a side -- nothing of the three still face down, nothing of the key (§7)
//   5. the bets of turn 1: 10,000 on blue and 5,000 on red at the quotes that frame published, each answered by a 15002 of the six cells
//      with the player's own total and the table's; the gold down by 15,000, told by a 317
//   6. 15024: turn 2 -- one more card a side (two now), the new turn's quotes; the refusals, while turn 2 surely still takes bets: a 15002
//      of 300 answered by the error frame alone ("Muc cuoc toi thieu la 500.") and one naming turn 1's eid by "Da het thoi gian dat cuoc.",
//      neither moving a coin; then 2,000 more on turn 2
//   7. the payment: 15006 -- oC all four cards a side, rs.wS with both scores and the round's string, p.wm what the quotes of the bets give
//      and p.ews the winning side's three cells; no frame of the round carried a fourth card or a result before it; and sha256(rs.t) is
//      the md5 the open published (§7)
//   8. the books: the gold = before - 17,000 + wm, told by a 317; the round's own ledger transactions -- three bets and the settlement --
//      moved the player, the round's escrow (back to 0) and the house capital, nothing else
//   9. the table again (15000, gS 3): rs the round's, pBs all three turns, htr ending with it (sid, wS, four scores a side); 15016: the
//      player at the table with its gold and an avatar of the atlas
//  10. REST: the history vgmn_203 -- the round, stake, net, Win or Lose, and the game_your_bet both readers need (bDs with turn 1..3, oC,
//      bs by eid with wm, rs.bSS/rSS/wS, tB, tW) --; the all-games tab names the row "Long Tu" under vgmn_203
//  11. 15001 sent, the sockets closed; 612's switch closed again by the worker, read back closed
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
  console.error('genb-longtu-wire.mjs is run by e2e/genb-local.mjs (E2E_PHASES=longtu-wire)');
  process.exit(2);
}
const GAME = 612;
const CLIENT_KEY = 'vgmn_203';
const PLUGIN = 'longTuPlugin';
// The commands (LongTuWire; LTD = T595/LongTuData.ts, LTR = T595/LongTuRequestHandler.ts).
const SUBSCRIBE = 15000;
const LEAVE = 15001;
const BET = 15002;
const START = 15005;
const END = 15006;
const PLAYERS = 15016;
const NEXT_TURN = 15024;
const ERROR = 1;
const TURNS = 3;
const CELLS = TURNS * 2;
const BLUE = 1;
const RED = 2;
// The contract's numbers (§4): three turns of 15 s, each taking bets until 2 s before its end; tFB is all three together.
const TURN_MS = 15_000;
const BETTING_MS = 45_000;
const DENY_MS = 2_000;
const TOO_LATE = 'Đã hết thời gian đặt cược.';
const TOO_SMALL = 'Mức cược tối thiểu là 500.';
const MAIN = 1; // player_main
const LONG_TU_ROUND = 52; // LedgerReferenceKind.LongTuRound
const ESCROW = 84; // AccountKind.LongTuRoundEscrow
// The bets: two on the turn the round is caught in, one more on the next.
const FIRST_BETS = [{ side: BLUE, amount: 10_000 }, { side: RED, amount: 5_000 }];
const SECOND_BET = 2_000;
const SMALL_BET = 300;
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
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` -- ${JSON.stringify(detail)}`}`);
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
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);
const sha256 = (text) => crypto.createHash('sha256').update(text, 'utf8').digest('hex');
// The client's eid of a cell: (turn + 1) x 1000 + side, the turn encoded because the client only sends a tap of the turn it is on
// (LTC:827-840).
const eidOf = (turn, side) => ((turn + 1) * 1000) + side;
// A side's cards score as the game counts them: rank + 1 each (Deck.ScoreOf), the four together.
const scoreOf = (cards) => cards.reduce((sum, c) => sum + Math.floor(c / 4) + 1, 0);
// oC: n cards a side, each a card of the deck, the eight of a deal all different.
const cardsOf = (oC, n) => Array.isArray(oC?.bSC) && Array.isArray(oC?.rSC) && oC.bSC.length === n && oC.rSC.length === n
  && [...oC.bSC, ...oC.rSC].every((c) => Number.isInteger(c) && c >= 0 && c < 52) && new Set([...oC.bSC, ...oC.rSC]).size === 2 * n;
// The six cells of a 15000 or a 15002: in turn order, blue before red, each with the table's stake (v) and the receiver's own (b).
const sixCells = (bs, withOwn) => Array.isArray(bs) && bs.length === CELLS && bs.every((g, i) => {
  const expected = eidOf(Math.floor(i / 2), i % 2 === 0 ? BLUE : RED);
  return g.eid === expected && Number.isInteger(g.v) && g.v >= 0
    && (withOwn ? Number.isInteger(g.b) && g.b >= 0 : !Object.hasOwn(g, 'b'));
});
// A turn's quotes: each side either its eid with odds over 1.00, or -1 with 0 -- the cell the round takes nothing on (contract §2).
const quoteOf = (q, turn) => Boolean(q) && [[BLUE, q.bSBId, q.bSBOdd], [RED, q.rSBId, q.rSBOdd]]
  .every(([side, id, odd]) => (id === eidOf(turn, side) && typeof odd === 'number' && odd > 1) || (id === -1 && odd === 0));
const hundredthsOf = (q, side) => Math.round((side === BLUE ? q.bSBOdd : q.rSBOdd) * 100);
const takes = (q, side) => (side === BLUE ? q.bSBId : q.rSBId) !== -1;
// What a stake on a cell gives back, the stake included (§2, RoundRules.ReturnOf): its own published quote on a win, the stake on a draw.
const returnOf = (amount, side, quote, result) => (result === 3 ? amount : (result === side ? (amount * hundredthsOf(quote, side)) / 100 : 0));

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
  const switched = JSON.parse(worker(['game-switch', String(GAME), 'open', '--by', 'e2e-longtu', '--note', 'genb-longtu-wire']));
  const opened = await until(() => query(`SELECT count(*) FROM game.longtu_round WHERE game_id = ${GAME} AND status = 1`) === '1', 40_000);
  step('612\'s switch: closed as V940 brings it in, opened by the worker; a round taking bets', before === 'f' && Boolean(switched) && switchOpen() === 't' && Boolean(opened), { before });

  // 3. 15000: the table.
  const before0 = gold();
  let from = mini.frames.length;
  send({ cmd: SUBSCRIBE });
  const table = await mini.next(cmd(SUBSCRIBE), 20_000, from);
  const t = table?.[1] ?? {};
  const counter = Number(query(`SELECT max(counter) FROM game.longtu_round WHERE game_id = ${GAME}`));
  const turnsGoneBy = Array.isArray(t.pBs) ? t.pBs.length : -1;
  step('15000: sid the round\'s counter, gS, rmT, tFB 45000, tFD 2000, tRmT, the six cells by eid with own and table stakes, ps, tPs, tTU, p, htr, cH; betting: the cards turned over, cB of the running turn, pBs of those gone by, a 64-hex md5; no rs but in the result phase',
    t.sid === counter && [1, 2, 3].includes(t.gS) && Number.isInteger(t.rmT) && t.rmT >= 0 && t.tFB === BETTING_MS && t.tFD === DENY_MS
    && Number.isInteger(t.tRmT) && sixCells(t.bs, true) && Array.isArray(t.ps) && Array.isArray(t.tPs) && t.tTU >= 1
    && sixCells(t.p?.b?.map((g) => ({ ...g, v: g.v, b: 0 })) ?? null, true) && Array.isArray(t.p?.ews) && Array.isArray(t.htr) && Array.isArray(t.cH)
    && (t.gS !== 2 || (/^[0-9a-f]{64}$/.test(t.md5 ?? '') && cardsOf(t.oC, turnsGoneBy + 1) && quoteOf(t.cB, turnsGoneBy)
      && t.pBs.every((q, turn) => quoteOf(q, turn)) && t.rs === undefined))
    && (t.gS !== 1 || (t.md5 === '' && t.oC === undefined && turnsGoneBy === 0)),
  { sid: t.sid, counter, gS: t.gS, rmT: t.rmT, tRmT: t.tRmT, tFB: t.tFB, tFD: t.tFD, oC: t.oC ?? null, cB: t.cB ?? null, pBs: t.pBs ?? null, tTU: t.tTU, gold: before0, md5: t.md5 ?? null, htr: t.htr?.length ?? null });

  // The round and the turn the frames say we are in: a 15005 opens turn 0, every 15024 turns the next card over.
  let round = null;
  let turn = -1;
  let quote = null;
  let turnAt = 0;
  let seen = 0;
  function advance() {
    for (const f of mini.frames.slice(seen)) {
      seen += 1;
      if (!Array.isArray(f) || f[0] !== 5) continue;
      if (f[1]?.cmd === START) {
        round = { sid: f[1].sid, md5: f[1].md5, from: seen - 1 };
        [turn, quote, turnAt] = [0, f[1].cB, f.__at];
      } else if (f[1]?.cmd === NEXT_TURN && round) {
        [turn, quote, turnAt] = [turn + 1, f[1].cB, f.__at];
      }
    }
  }
  // A turn still taking bets with at least leftMs to spare, on a round this script saw open (so its md5 is the one it checks). With
  // `after`, the turn that FOLLOWS it on the same round: a round that ends first is no answer.
  async function bettingTurn(leftMs, after = -1) {
    for (;;) {
      advance();
      const timeLeft = round ? (turnAt + TURN_MS - DENY_MS) - Date.now() : 0;
      if (round && turn > after && turn < TURNS && timeLeft >= leftMs
        && (after < 0 || (turn === after + 1 && round.sid === live.sid))) {
        return { sid: round.sid, turn, quote };
      }

      const ahead = await mini.next((f) => Array.isArray(f) && f[0] === 5 && [START, NEXT_TURN].includes(f[1]?.cmd), 90_000, seen);
      if (!ahead) return null;
    }
  }

  // 4. A round caught with time to spare, its commitment published, one card a side and nothing more.
  const live = await bettingTurn(7_000);
  const roundId = live && query(`SELECT id FROM game.longtu_round WHERE game_id = ${GAME} AND counter = ${live.sid}`);
  const started = live && mini.frames[round.from];
  const stored = roundId && query(`SELECT md5 FROM game.longtu_round WHERE id = ${roundId}`);
  const dealt = roundId && query(`SELECT array_to_string(drawn_blue, ',') || '|' || array_to_string(drawn_red, ',') FROM game.longtu_round WHERE id = ${roundId}`);
  step('a round taking bets: its 15005 names it, publishes the md5 the database holds and turns ONE card a side over -- the three still face down are nowhere on the wire',
    Boolean(live) && /^[0-9]+$/.test(roundId ?? '') && /^[0-9a-f]{64}$/.test(round.md5 ?? '') && round.md5 === stored
    && cardsOf(started?.[1]?.oC, 1) && quoteOf(started[1].cB, 0)
    && started[1].oC.bSC[0] === Number(dealt.split('|')[0].split(',')[0]) && started[1].oC.rSC[0] === Number(dealt.split('|')[1].split(',')[0]),
  { sid: live?.sid ?? null, turn: live?.turn ?? null, md5: round?.md5 ?? null, stored, oC: started?.[1]?.oC ?? null, cB: started?.[1]?.cB ?? null });

  // 5. The bets of the turn it was caught in, at the quotes that turn published.
  const ledgerBefore = ledgerAccounts(query);
  const cardFrom = card.frames.length;
  const betsFrom = mini.frames.length;
  const placed = [];
  const answers = [];
  for (const { side, amount } of FIRST_BETS) {
    if (!takes(live.quote, side)) continue;
    from = mini.frames.length;
    send({ cmd: BET, b: amount, sid: live.sid, aid: 1, eid: eidOf(live.turn, side) });
    answers.push(await mini.next((f) => cmd(BET)(f) || cmd(ERROR)(f), 10_000, from));
    placed.push({ turn: live.turn, side, amount, quote: live.quote });
  }
  const ownOf = (turnOf, sideOf) => placed.filter((b) => b.turn === turnOf && b.side === sideOf).reduce((sum, b) => sum + b.amount, 0);
  const staked = () => placed.reduce((sum, b) => sum + b.amount, 0);
  const afterFirst = gold();
  const firstPush = await card.next((f) => cmd(317)(f) && f[1]?.As?.gold === afterFirst, 15_000, cardFrom);
  step('the bets of the turn: each answered by a 15002 of the six cells with the player\'s own total on it and the table\'s; the gold down by what was staked, told by a 317',
    placed.length >= 1 && answers.every((a) => cmd(BET)(a) && sixCells(a[1].bs, true))
    && answers.at(-1)[1].bs.every((g) => g.b === ownOf(Math.floor(g.eid / 1000) - 1, g.eid % 1000) && g.v >= g.b)
    && afterFirst === before0 - staked() && Boolean(firstPush),
  { placed: placed.map((b) => ({ turn: b.turn, side: b.side, amount: b.amount, odds: hundredthsOf(b.quote, b.side) })), bs: answers.at(-1)?.[1]?.bs ?? null, gold: afterFirst });

  // 6. The next turn, the two refusals while it surely still takes bets, then one more bet.
  const next = await bettingTurn(6_000, live.turn);
  const turned = next && mini.frames.slice(round.from).findLast((f) => cmd(NEXT_TURN)(f));
  step('15024: the next turn -- one more card a side, the new turn\'s quotes',
    Boolean(next) && next.turn === live.turn + 1 && cardsOf(turned?.[1]?.oC, next.turn + 1) && quoteOf(turned[1].cB, next.turn),
    { turn: next?.turn ?? null, oC: turned?.[1]?.oC ?? null, cB: turned?.[1]?.cB ?? null });
  const sideNow = takes(next.quote, BLUE) ? BLUE : RED;
  from = mini.frames.length;
  send({ cmd: BET, b: SMALL_BET, sid: next.sid, aid: 1, eid: eidOf(next.turn, sideNow) });
  const small = await mini.next((f) => cmd(BET)(f) || cmd(ERROR)(f), 10_000, from);
  from = mini.frames.length;
  send({ cmd: BET, b: 1_000, sid: next.sid, aid: 1, eid: eidOf(live.turn, sideNow) });
  const stale = await mini.next((f) => cmd(BET)(f) || cmd(ERROR)(f), 10_000, from);
  const afterRefusals = gold();
  step(`a 15002 of ${SMALL_BET}, and one naming the turn gone by: the error frame alone each -- cmd and mgs, "${TOO_SMALL}" then "${TOO_LATE}" --, no 15002, nothing moved`,
    cmd(ERROR)(small) && same(Object.keys(small[1]), ['cmd', 'mgs']) && small[1].mgs === TOO_SMALL
    && cmd(ERROR)(stale) && same(Object.keys(stale[1]), ['cmd', 'mgs']) && stale[1].mgs === TOO_LATE && afterRefusals === afterFirst,
  { small: small?.[1] ?? null, stale: stale?.[1] ?? null, gold: afterRefusals });
  if (takes(next.quote, sideNow)) {
    from = mini.frames.length;
    send({ cmd: BET, b: SECOND_BET, sid: next.sid, aid: 1, eid: eidOf(next.turn, sideNow) });
    const more = await mini.next((f) => cmd(BET)(f) || cmd(ERROR)(f), 10_000, from);
    placed.push({ turn: next.turn, side: sideNow, amount: SECOND_BET, quote: next.quote });
    const afterSecond = gold();
    step('one more bet on the new turn: its 15002 carries the player\'s own total on that cell, the gold down by it',
      cmd(BET)(more) && sixCells(more[1].bs, true)
      && more[1].bs.find((g) => g.eid === eidOf(next.turn, sideNow))?.b === ownOf(next.turn, sideNow) && afterSecond === before0 - staked(),
    { bs: more?.[1]?.bs ?? null, gold: afterSecond });
  }

  // 7. The payment.
  const paid = (f) => (cmd(END)(f) || (cmd(SUBSCRIBE)(f) && f[1].gS === 3)) && f[1].sid === live.sid;
  const ended = await mini.next(paid, 60_000, betsFrom);
  const e = ended?.[1] ?? {};
  const result = e.rs?.wS;
  const wm = placed.reduce((sum, b) => sum + returnOf(b.amount, b.side, b.quote, result), 0);
  const ews = result === 3 ? [] : [0, 1, 2].map((eachTurn) => eidOf(eachTurn, result));
  const endedAt = mini.frames.indexOf(ended);
  const early = mini.frames.slice(round.from, endedAt)
    .filter((f) => Array.isArray(f) && f[0] === 5 && (f[1]?.rs !== undefined || (f[1]?.oC?.bSC?.length ?? 0) > TURNS || (f[1]?.oC?.rSC?.length ?? 0) > TURNS));
  const key = query(`SELECT result_key FROM game.longtu_round WHERE id = ${roundId}`);
  const text = `#${live.sid}{${dealt.replace('|', '|')}}${key}`;
  step('the payment: 15006 (or the table gS 3) -- oC all four cards a side, rs.wS with both scores and the round\'s string, p.wm what the published quotes give and p.ews the winning side\'s three cells; no frame before it carried a fourth card or a result; sha256(rs.t) is the md5 the open published',
    Boolean(ended) && cardsOf(e.oC, 4) && [1, 2, 3].includes(result)
    && e.rs?.bSS === scoreOf(e.oC.bSC) && e.rs?.rSS === scoreOf(e.oC.rSC)
    && result === (e.rs.bSS > e.rs.rSS ? BLUE : (e.rs.rSS > e.rs.bSS ? RED : 3))
    && e.rs.t === text && sha256(e.rs.t) === round.md5 && early.length === 0
    && (e.cmd === SUBSCRIBE || (e.p?.wm === wm && same(e.p?.ews, ews))),
  { by: e.cmd ?? null, oC: e.oC ?? null, rs: e.rs ?? null, wm: e.p?.wm ?? null, expected: wm, ews: e.p?.ews ?? null, early: early.length });

  // 8. The books.
  const settled = await until(() => query(`SELECT status FROM game.longtu_round WHERE id = ${roundId}`) === '3', 30_000);
  const final = gold();
  const lastPush = await until(() => card.frames.slice(cardFrom).find((f) => cmd(317)(f) && f[1]?.As?.gold === final), 15_000);
  const order = lastPush && ended ? (lastPush.__at < ended.__at ? `317 first by ${ended.__at - lastPush.__at} ms` : `the 15006 first by ${lastPush.__at - ended.__at} ms`) : null;
  const moved = movedAccounts(ledgerBefore, ledgerAccounts(query));
  const transactions = query(`SELECT count(*) FROM ledger.transaction WHERE reference_kind = ${LONG_TU_ROUND} AND reference_id = ${roundId}`);
  const net = query(`SELECT k.name, coalesce(a.owner_id::text, ''), sum(e.amount)
      FROM ledger.entry AS e JOIN ledger.transaction AS t ON t.id = e.transaction_id JOIN ledger.account AS a ON a.id = e.account_id JOIN ledger.account_kind AS k ON k.code = a.kind
     WHERE t.reference_kind = ${LONG_TU_ROUND} AND t.reference_id = ${roundId} GROUP BY 1, 2 ORDER BY 1, 2`).split('\n').filter(Boolean)
    .map((line) => line.split('|')).map(([kind, owner, sum]) => ({ kind, owner, delta: Number(sum) }));
  const netOf = (kind, owner) => net.find((a) => a.kind === kind && (owner === undefined || a.owner === owner))?.delta;
  const escrow = Number(query(`SELECT balance FROM ledger.account WHERE kind = ${ESCROW} AND owner_id = ${roundId}`));
  const playerMoved = moved.filter((a) => a.owner === playerId);
  step('the books: the round settled; the gold = before - staked + wm, told by a 317; the round\'s bets and its settlement moved the player, its escrow (back to 0) and the house capital alone',
    Boolean(settled) && final === before0 - staked() + wm && Boolean(lastPush) && Number(transactions) === placed.length + 1 && net.length === 3
    && netOf('player_main', playerId) === wm - staked() && netOf('long_tu_round_escrow') === 0 && netOf('house_capital') === staked() - wm && escrow === 0
    && playerMoved.length === 1 && playerMoved[0].kind === 'player_main' && playerMoved[0].delta === wm - staked(),
  { final, expected: before0 - staked() + wm, staked: staked(), wm, transactions, net, escrow, order, playerMoved });
  console.log(`info the settlement's 317 and the 15006: ${order}`);

  // 9. The table again, the players.
  from = mini.frames.length;
  send({ cmd: SUBSCRIBE });
  const again = (await mini.next(cmd(SUBSCRIBE), 10_000, from))?.[1] ?? {};
  const lastRound = again.htr?.at(-1);
  // The road's scores are each card's own, not a running total (LongTuRoundStore.Reads Scores, Deck.ScoreOf).
  const scores = (side) => e.oC[side].map((c) => Math.floor(c / 4) + 1);
  step('15000 again: htr ending with the round -- its sid, who won and each side\'s four cards as scores; in its result phase rs the round\'s, pBs all three turns and p.wm what it paid',
    same(lastRound, { sid: live.sid, wS: result, bSC: scores('bSC'), rSC: scores('rSC') })
    && (again.sid !== live.sid || (again.gS === 3 && same(again.rs, e.rs) && again.pBs?.length === TURNS && again.p?.wm === wm)),
  { sid: again.sid, gS: again.gS, htr: again.htr?.slice(-1) ?? null, pBs: again.pBs?.length ?? null, p: again.p ?? null });
  from = mini.frames.length;
  send({ cmd: PLAYERS });
  const people = (await mini.next(cmd(PLAYERS), 10_000, from))?.[1];
  const me = people?.ps?.find((p) => p.dn === displayName);
  step('15016: the player at the table by its name, its gold and an avatar of the atlas -- the asker among them, or the client says nobody is here',
    Array.isArray(people?.ps) && people.ps.length >= 1 && me?.m === final && /^Avatar[0-9]{1,2}$/.test(me?.a ?? ''), { ps: people?.ps?.length ?? null, me: me ?? null });

  // 10. REST: the game's own history and the all-games tab.
  const history = await call('GET', `${pathOf(profile.body.bet_history_url)}/?from=0&size=9&game_id=${CLIENT_KEY}`, { xToken: session.session_id });
  const row = history.body?.data?.[0]?._source;
  let yourBet = null;
  try {
    yourBet = JSON.parse(row?.game_your_bet ?? 'null');
  } catch {
    yourBet = null;
  }
  const cells = placed.map((b) => ({ eid: eidOf(b.turn, b.side), b: b.amount, wm: returnOf(b.amount, b.side, b.quote, result) }))
    .sort((a, b) => a.eid - b.eid);
  step('the history vgmn_203: the round -- its stake, net, Win or Lose -- and the game_your_bet both readers need: bDs of three turns numbered 1..3, oC the four cards a side, bs the cells bet on with what each gave, rs with both scores and who won, tB and tW',
    history.http === 200 && history.body?.total === 1 && row?.id === live.sid && row.game_stake === staked() && row.game_winlost === wm - staked()
    && row.game_ticket_status === (wm > staked() ? 'Win' : 'Lose')
    && Array.isArray(yourBet?.bDs) && yourBet.bDs.length === TURNS && yourBet.bDs.every((q, i) => q.turn === i + 1 && quoteOf(q, i))
    && same(yourBet.oC, { bSC: e.oC.bSC, rSC: e.oC.rSC }) && same(yourBet.bs, cells)
    && same(yourBet.rs, { bSS: e.rs.bSS, rSS: e.rs.rSS, wS: result }) && yourBet.tB === staked() && yourBet.tW === wm,
  { total: history.body?.total, row: row ? { ...row, game_your_bet: undefined } : null, yourBet, expected: cells });
  const all = await call('GET', `${pathOf(profile.body.bet_history_url)}/?from=0&size=5`, { xToken: session.session_id });
  const allRow = (all.body?.data ?? []).map((r) => r._source).find((r) => r.game_id === CLIENT_KEY);
  step('the all-games tab: the row under vgmn_203, named "Long Tu" (no gameNameConvert key for it), its stake and net the round\'s, no game_your_bet to read',
    all.http === 200 && allRow?.game_name === 'Long Tu' && allRow.game_stake === staked() && allRow.game_winlost === wm - staked()
    && (allRow.game_your_bet === null || allRow.game_your_bet === undefined),
  { row: allRow ?? null });

  // 11. Out.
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
// 612's switch as it came in: closed, read back -- whatever happened above.
try {
  worker(['game-switch', String(GAME), 'close', '--by', 'e2e-longtu', '--note', 'genb-longtu-wire over']);
  const closedAgain = switchOpen() === 'f';
  console.log(`${closedAgain ? 'PASS' : 'FAIL'} 612's switch closed again, read back: ${switchOpen()}`);
  steps.push({ name: '612\'s switch closed again', ok: closedAgain, detail: null });
  if (!closedAgain) ok = false;
} catch (error) {
  ok = false;
  console.log(`FAIL 612's switch not closed again: ${String(error?.message ?? error).slice(0, 400)}`);
}
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-longtu-wire.json`), JSON.stringify({ portal: cfg.portal, ok, steps }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-longtu-wire`);
process.exit(ok ? 0 : 1);
