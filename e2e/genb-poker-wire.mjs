#!/usr/bin/env node
// A round of Poker (gid 6 on the wire and in the books: Sunwin's rules, docs/cong/go88/HOP-DONG-POKER.md) at a gen B portal's card tables
// WITHOUT a browser (card games 2, Poker step P2): four players make, on the site e2e/genb-local.mjs makes (E2E_CARD_GID 6), the requests
// the gen B client makes, in its order, with the site's Origin:
//   1. each logs in and opens /ws/card; cmd 100 without lr
//   2. the lobby of gid 6: 311 (the stakes a new table may take), 307 (ri under gid 6, a pool, the highest stake 311 offered); three of them
//      join it buying their chips with the join, [3,"Simms",rid,"",null,{m}] (GamePlayManager.ts:378-386), unevenly — 10, 9 and 8 million:
//      202 gS 1 with As, pi false and an empty a on each row, mMBI 40 stakes, MMBI 200, then the seat's 699 — on the ledger, once each
//   3. a round: before it, the run's own admin host (never a portal's) sets the short stack's strongest hand by the admin's API
//      (login with the run's TOTP, POST /api/admin/card-deal/set-hand); the three ready, 754 T 15000, 750 to each (its own two cards, lpi of
//      the three, tP an object, D, sb, bb); once it is over the admin's page shows the set hand applied to it, the steered round's goal
//      reached, the short stack's hand the strongest — and the 752 gives it the main pot
//   4. its play, each seat as a page whose player plays so: the 8 million goes all in before the flop, the 10 million calls or checks, the
//      9 million calls before the flop and goes all in on it. The 10 million's first turn raises one above the most it may first: one cmd 1
//      "Mức tố không hợp lệ." to its socket alone, no 751 nor 753, no row of the card tables' ledger written, its turn kept (§11.4)
//   5. on the flop a fourth player sits down to watch (202 gS 4 without re: the board, the marks, pots from 1, no card on any row); at the
//      9 million's turn its page loses its socket, logs in again (cmd 100 lr {gid:6, rid, pwd:""}) and joins back with true: 202 re 1 gS 4,
//      its own two cards on its own row and no other's, its row pS 6
//   6. the board runs out: every 753 after the last bet names nobody to act, tP {uid:""} — the first with the call that closed the betting
//      as fP, the next with fP {uid:""} too —; the 752 has fP {uid:""}, the pots counted from 1 (a main pot of the three, a side pot of two),
//      a row for each seat whose iw is its mX above 0, its m the table stack the ledger holds and rM that and its main balance; on the
//      ledger the round moved the three stacks by their mX and the rake by what they lost together; no frame before the 752 carried a card
//      its socket may not see; the watcher leaves at the 752 and sits down again in the result phase: 202 gS 1, the waiting table (L3);
//      then the three leave, each main balance its coins less its buy-in and plus its stack
// Nothing prints a token, a password or an answer: they live in this process's variables alone.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { cmd, genbSite, roundNet } from './genb-socket.mjs';

const env = process.env;
const cfg = {
  base: env.BASE_URL,
  portal: env.E2E_PORTAL,
  profilePath: env.E2E_PROFILE_PATH,
  pg: env.E2E_PG,
  psql: env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe',
  players: [[env.E2E_USERNAME, env.E2E_PASSWORD], [env.E2E_USERNAME2, env.E2E_PASSWORD2], [env.E2E_USERNAME3, env.E2E_PASSWORD3],
    [env.E2E_USERNAME4, env.E2E_PASSWORD4]],
  artifacts: env.E2E_ARTIFACTS_DIR,
  gid: Number(env.E2E_CARD_GID),
  // The run's own admin host (genb-local.mjs: its database, an admin made for the run): never a portal's.
  admin: { url: env.E2E_ADMIN_URL, user: env.E2E_ADMIN_USER, password: env.E2E_ADMIN_PASSWORD, otpauth: env.E2E_ADMIN_OTPAUTH },
};
if ([cfg.base, cfg.portal, cfg.profilePath, cfg.pg, cfg.artifacts, ...cfg.players.flat(), ...Object.values(cfg.admin)].some((v) => !v) || cfg.gid !== 6
  || !['127.0.0.1', 'localhost'].includes(new URL(cfg.admin.url).hostname)) {
  console.error('genb-poker-wire.mjs is run by e2e/genb-local.mjs (E2E_PHASES=cardswire, E2E_CARD_GID 6)');
  process.exit(2);
}
const GID = 6;
const POOLS_FROM = 2_000_000_000;
// The commands of Poker's table (PokerWire; AlonePokerMessageCode.ts) and of every table (TableWire).
const DEAL = 750;
const TURN = 751;
const FINISH = 752;
const STREET = 753;
const COUNTDOWN = 754;
const BUY_IN = 699;
const RAISE = 757;
const CALL = 758;
const CHECK = 760;
const SNAPSHOT = 202;
const ERROR = 1;
const BAD_RAISE = 'Mức tố không hợp lệ.';
const STACK = 3; // player_table_stack
const MAIN = 1; // player_main
// Each seat's chips, bought with its join: the long, the middle and the short stack (the last at the least buy-in of the stake 307 picks
// with 10 million coins, 200,000: 40 stakes).
const BUY = [10_000_000, 9_000_000, 8_000_000];

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const NAME = /^[a-z0-9]{6,20}$/;
const idOf = (username) => {
  if (!NAME.test(username)) throw new Error('a player\'s name is not one the server makes');
  return query(`SELECT id FROM identity.player WHERE username = '${username}'`);
};
const balanceOf = (playerId, kind) => Number(query(`SELECT coalesce(sum(balance), 0) FROM ledger.account WHERE owner_id = ${playerId} AND kind = ${kind}`));
// Every row the card tables write on the ledger: what a refused move must not add to (other games of the hosts write their own keys).
const cardLedgerRows = () => query(`SELECT count(*) || ':' || (SELECT count(*) FROM ledger.entry e JOIN ledger.transaction t ON t.id = e.transaction_id
  WHERE t.idempotency_key LIKE 'tx:card-%') FROM ledger.transaction WHERE idempotency_key LIKE 'tx:card-%'`);
const site = genbSite({ base: cfg.base, siteAddress: env.E2E_SITE_ADDRESS, query });

// RFC 6238 with the otpauth URI's own parameters (SHA1, 6 digits, 30 s unless it says otherwise), as txmd5-admin.mjs makes a code.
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
  const headers = { Accept: 'application/json', Origin: new URL(cfg.admin.url).origin };
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (cookies) {
    headers.Cookie = Object.entries(cookies).map(([k, v]) => `${k}=${v}`).join('; ');
    if (method !== 'GET') headers['X-CSRF-Token'] = decodeURIComponent(cookies[CSRF] ?? '');
  }
  const response = await fetch(new URL(pathname, cfg.admin.url), { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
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
const logIn = (username, password) => site.logIn(cfg.profilePath, username, password);
const cardSocket = (session) => site.cardSocket(cfg.profilePath, session);

const steps = [];
class StepFailed extends Error {}
function step(name, ok, detail) {
  steps.push({ name, ok, detail: detail ?? null });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
  if (!ok) throw new StepFailed(name);
}

const lobby = (command, extra = {}) => [6, 'Simms', 'channelPlugin', { cmd: command, aid: '1', gid: GID, ...extra }];
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function until(test, what, timeoutMs = 15_000) {
  const deadline = Date.now() + timeoutMs;
  while (!test()) {
    if (Date.now() > deadline) throw new Error(`${what}: not within ${timeoutMs} ms`);
    await sleep(250);
  }
}
const room = (rid, body) => [5, 'Simms', rid, body];
const either = (...commands) => (f) => commands.some((c) => cmd(c)(f));
const nobody = (node) => node !== null && typeof node === 'object' && node.uid === '';
const same = (a, b) => Array.isArray(a) && Array.isArray(b) && a.length === b.length && a.every((c, i) => c === b[i]);
const potsFromOne = (pots) => Array.isArray(pots) && pots.every((p, i) => p.id === i + 1);

const counts = { moves: 0, turns: 0, streets: 0, refused: 0, runOutStreets: 0, watcherJoined: false, resumed: false };
// Every socket of the run, the cut one too: [label, uid, socket, where its frames of the round begin].
const sockets = [];
let record = {};

async function main() {
  const profile = await site.profileOf(cfg.profilePath);
  step('the profile names the card socket', typeof profile.server_vg.card_game.uri === 'string');
  const ids = cfg.players.map(([name]) => idOf(name));
  const [longId, middleId, shortId, watcherId] = ids;
  const coins = ids.map((id) => balanceOf(id, MAIN));
  const sessions = [];
  for (const [name, password] of cfg.players) sessions.push(await logIn(name, password));
  const connected = [];
  for (const session of sessions) connected.push(await cardSocket(session));
  const [long, , short, watcher] = connected;
  let middle = connected[1];
  ['long', 'middle', 'short', 'watcher'].forEach((label, i) => sockets.push([label, ids[i], connected[i], 0]));
  step('four card sockets logged in: cmd 100 of each, its uid the player\'s, no lr',
    connected.every((c, i) => c.info.uid === ids[i] && c.info.lr === undefined));

  // 2. The lobby of gid 6, and the three joins that buy.
  let from = long.card.frames.length;
  long.card.send(lobby(311));
  const offered = (await long.card.next(cmd(311), 15_000, from))?.[1]?.b;
  step('311 (gid 6): the stakes a new table may take, each one whose least buy-in (40 stakes) the balance covers',
    Array.isArray(offered) && offered.length > 0 && offered.every((s) => Number.isInteger(s) && s > 0 && 40 * s <= coins[0]), { stakes: offered, coins: coins[0] });
  from = long.card.frames.length;
  long.card.send(lobby(307, { aid: 1, inc: false }));
  const ri = (await long.card.next(cmd(307), 15_000, from))?.[1]?.ri;
  step('307: ri under gid 6, a pool, the highest stake 311 offered', ri?.gid === GID && ri.rid >= POOLS_FROM && ri.b === Math.max(...offered),
    { gid: ri?.gid, b: ri?.b, Mu: ri?.Mu });
  const stake = ri.b;
  step('the short stack is the least buy-in of the stake, the long one within the most', BUY[2] === 40 * stake && BUY[0] <= 200 * stake, { stake });

  const rowOk = (row) => row.As && typeof row.As === 'object' && !Array.isArray(row.As) && row.pi === false && row.a === '';
  const joinBuying = async (who, uid, rid, amount) => {
    const at = who.card.frames.length;
    who.card.send([3, 'Simms', rid, '', null, { m: amount }]);
    const answer = await who.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
    const snapshot = (await who.card.next(cmd(SNAPSHOT), 15_000, at))?.[1];
    const bought = await who.card.next((f) => cmd(BUY_IN)(f) && f[1].uid === uid, 15_000, at);
    return { answer, snapshot, bought: bought?.[1] };
  };
  const buyIns = () => Number(query('SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE \'tx:card-buyin:%\''));
  const buyInsBefore = buyIns();
  const joins = [];
  for (const [i, who] of [long, middle, short].entries()) joins.push(await joinBuying(who, ids[i], ri.rid, BUY[i]));
  const tableId = joins[0].answer?.[3];
  step('three joins of the pool with chips: [3,true,0,table,""] each, one table; 202 gS 1, rows As, pi false, a ""; mMBI 40 stakes, MMBI 200',
    tableId > 0 && tableId < POOLS_FROM && joins.every((j) => j.answer?.[1] === true && j.answer[3] === tableId && j.snapshot?.gS === 1
      && j.snapshot.ps.every(rowOk) && j.snapshot.mMBI === 40 * stake && j.snapshot.MMBI === 200 * stake && !('cmc' in j.snapshot)), { table: tableId });
  step('each seat\'s 699 told its chips, once on the ledger each; the table is 6 in the books',
    joins.every((j, i) => j.bought?.m === BUY[i]) && buyIns() === buyInsBefore + 3
      && query(`SELECT game_id FROM game.card_table WHERE id = ${tableId}`) === String(GID)
      && [longId, middleId, shortId].every((id, i) => balanceOf(id, STACK) === BUY[i] && balanceOf(id, MAIN) === coins[i] - BUY[i]));
  from = long.card.frames.length;
  long.card.send(lobby(300));
  // Poker lists every table (TableListing.EveryTable, as on Sunwin): the table itself, under its own id, in place of its pool's row.
  const row = ((await long.card.next(cmd(300), 15_000, from))?.[1]?.rs ?? []).find((r) => r.rid === tableId);
  step('300 (gid 6): the table\'s own row under gid 6, three seated, its stake and buy-in bounds',
    row?.gid === GID && row.uC === 3 && row.b === stake && row.Mu === ri.Mu && row.mMBI === 40 * stake && row.MMBI === 200 * stake, { row: row ?? null });

  // The admin's set hand, on the run's own admin host: the short stack's strongest hand for its next round of 6 (AdminCardDealEndpoints,
  // CardDealAdmin.SetHandAsync; the host reads it within DealLevers.Period, 2 s, and applies it only while sign-up is closed).
  const signedIn = await adminCall('POST', '/api/admin/login', { body: { username: cfg.admin.user, password: cfg.admin.password, totp: totp(cfg.admin.otpauth) } });
  const adminCookies = signedIn.set;
  const setHand = await adminCall('POST', '/api/admin/card-deal/set-hand',
    { body: { gameId: GID, username: cfg.players[2][0], kind: 'strongest', note: 'genb-poker-wire' }, cookies: adminCookies });
  step('the run\'s own admin: signed in with its TOTP; a set hand "strongest" at 6 for the short stack — 200 pending',
    signedIn.http === 200 && Boolean(adminCookies[CSRF]) && setHand.http === 200 && setHand.body?.status === 'pending',
    { login: signedIn.http, setHand: setHand.http, answer: setHand.body });
  await sleep(4_500);

  // 3. Ready, the countdown, the deal.
  await sleep(1_000);
  const seatOf = { [longId]: () => long, [middleId]: () => middle, [shortId]: () => short };
  for (const s of sockets) s[3] = s[2].card.frames.length;
  const roundsBefore = Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`));
  for (const id of [middleId, shortId, longId]) seatOf[id]().card.send(room(tableId, { cmd: 5 }));
  const countdown = await long.card.next(cmd(COUNTDOWN), 15_000, sockets[0][3]);
  step('754 after the readies: T 15000', countdown?.[1]?.T === 15_000, { T: countdown?.[1]?.T });
  const dealFrames = {};
  for (const id of [longId, middleId, shortId]) dealFrames[id] = await seatOf[id]().card.next(cmd(DEAL), 30_000, sockets.find((s) => s[1] === id)[3]);
  const deals = Object.fromEntries(Object.entries(dealFrames).map(([id, frame]) => [id, frame?.[1]]));
  const holes = Object.fromEntries(Object.entries(deals).map(([id, deal]) => [id, deal?.cs]));
  const allCards = Object.values(holes).flat();
  const first = deals[longId];
  step('750 to each: its own two cards, none of another\'s; lpi of the three; tP an object naming one of them; D, sb and bb',
    Object.values(deals).every((d) => d?.cs?.length === 2 && same(d.lpi, first.lpi) && JSON.stringify(d.tP) === JSON.stringify(first.tP)
      && d.D === first.D && d.sb?.uid === first.sb?.uid && d.bb?.uid === first.bb?.uid)
      && new Set(allCards).size === 6 && [longId, middleId, shortId].every((id) => first.lpi.includes(id)) && first.lpi.includes(first.tP?.uid),
    { lpi: first?.lpi, tP: first?.tP, D: first?.D, sb: first?.sb, bb: first?.bb });
  await until(() => Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`)) === roundsBefore + 1, 'the round\'s row');
  const roundId = query(`SELECT max(id) FROM game.card_round WHERE table_id = ${tableId}`);
  step('the round is 6 in the books, of the table stack', query(`SELECT game_id || ':' || money_model FROM game.card_round WHERE id = ${roundId}`) === '6:2');
  record = { round: roundId, table: tableId, stake, holes };

  // 4–6. The play, read from the long stack's socket (it never leaves): every 751 and 753 as everybody is told them.
  const chips = { [longId]: BUY[0], [middleId]: BUY[1], [shortId]: BUY[2] };
  const bets = { [longId]: 0, [middleId]: 0, [shortId]: 0 };
  chips[first.sb.uid] -= stake;
  bets[first.sb.uid] = stake;
  chips[first.bb.uid] -= 2 * stake;
  bets[first.bb.uid] = 2 * stake;
  let maxBet = 2 * stake;
  let board = [];
  let turn = first.tP.uid;
  let seen = long.card.frames.indexOf(dealFrames[longId]) + 1;
  let finish = null;
  let acted = -1; // the frame index whose turn our seat answered
  let turnFrame = seen - 1;
  const applyMove = (move) => {
    if (!move || move.uid === '' || !(move.uid in chips)) return;
    chips[move.uid] = move.m;
    bets[move.uid] = move.cb;
  };
  const deadline = Date.now() + 240_000;
  while (!finish && Date.now() < deadline) {
    const frame = long.card.frames[seen];
    if (frame) {
      seen++;
      if (cmd(TURN)(frame)) {
        const body = frame[1];
        counts.turns++;
        if (!(typeof body.fP?.uid === 'string' && body.fP.uid in chips && typeof body.tP?.uid === 'string' && body.tP.uid in chips && Number.isInteger(body.mb))) {
          step('a 751 names the move\'s seat (fP) and the seat to act (tP), with mb', false, { frame: body });
        }
        applyMove(body.fP);
        maxBet = body.mb;
        turn = body.tP.uid;
        turnFrame = seen - 1;
      } else if (cmd(STREET)(frame)) {
        const body = frame[1];
        const runOut = nobody(body.tP);
        counts.streets++;
        if (!(typeof body.fP?.uid === 'string' && typeof body.tP?.uid === 'string' && potsFromOne(body.pots) && body.mb === 0
          && (!nobody(body.fP) || runOut) && !('cs' in body))) step('a 753: fP and tP objects (nobody\'s fP only once nobody acts), pots from 1, mb 0', false, { frame: body });
        applyMove(body.fP);
        for (const id of Object.keys(bets)) bets[id] = 0;
        maxBet = 0;
        board = body.cmc;
        turn = body.tP.uid;
        turnFrame = seen - 1;
        if (runOut) counts.runOutStreets++;
        if (board.length === 3 && !counts.watcherJoined) {
          // 5. A player sits down to watch, by the pool, without chips.
          counts.watcherJoined = true;
          const at = watcher.card.frames.length;
          sockets.find((s) => s[2] === watcher)[3] = at;
          watcher.card.send([3, 'Simms', ri.rid, '']);
          const answer = await watcher.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
          const watching = (await watcher.card.next(cmd(SNAPSHOT), 15_000, at))?.[1];
          step('a player sits down to watch on the flop: [3,true,0,table,""], 202 gS 4 without re — the flop, D, sb, bb, the pots from 1 — no card on any row, every a ""',
            answer?.[1] === true && answer[3] === tableId && watching?.gS === 4 && !('re' in watching) && same(watching.cmc, board)
              && watching.D === first.D && potsFromOne(watching.pots) && watching.ps.every((r) => !('cs' in r) && r.a === ''),
            { gS: watching?.gS, re: watching?.re ?? null, cmc: watching?.cmc, pots: watching?.pots });
        }
      } else if (cmd(FINISH)(frame)) {
        finish = frame[1];
        break;
      }
      continue;
    }

    // Our seat's turn, not yet answered: the move of its player.
    if (turn && turn in chips && acted !== turnFrame) {
      acted = turnFrame;
      const toCall = maxBet - bets[turn];
      const left = chips[turn];
      if (turn === middleId && board.length === 3 && !counts.resumed) {
        // The middle stack's page loses its socket at its turn on the flop, logs in again and is sent back.
        counts.resumed = true;
        middle.card.socket.close();
        await sleep(500);
        middle = await cardSocket(sessions[1]);
        sockets.push(['middle, back', middleId, middle, 0]);
        const lr = middle.info.lr;
        const at = middle.card.frames.length;
        middle.card.send([3, 'Simms', tableId, '', true]);
        const answer = await middle.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
        const back = (await middle.card.next(cmd(SNAPSHOT), 15_000, at))?.[1];
        const own = back?.ps?.find((r) => r.uid === middleId);
        const others = back?.ps?.filter((r) => r.uid !== middleId) ?? [];
        step('the middle stack\'s page back on a new socket at its turn: cmd 100 lr {gid:6, rid, pwd:""}; joined with true; 202 re 1 gS 4, its own two cards on its own row (pS 6), no other\'s cs, the pots from 1',
          JSON.stringify(lr) === JSON.stringify({ gid: GID, rid: tableId, pwd: '' }) && answer?.[1] === true && answer[3] === tableId
            && back?.re === 1 && back.gS === 4 && same(own?.cs, holes[middleId]) && own?.pS === 6 && others.every((r) => !('cs' in r))
            && potsFromOne(back.pots) && same(back.cmc, board), { lr, re: back?.re ?? null, gS: back?.gS, pS: own?.pS ?? null });
      }
      const who = seatOf[turn]();
      if (turn === longId && counts.refused === 0 && left > toCall) {
        // A raise one above the most the seat may raise: refused to its socket alone, nothing written, the turn kept.
        counts.refused++;
        const others = Object.fromEntries(sockets.map(([label, , s]) => [label, s.card.frames.length]));
        const written = cardLedgerRows();
        const status = query(`SELECT status FROM game.card_round WHERE id = ${roundId}`);
        who.card.send(room(tableId, { cmd: RAISE, b: left - toCall + 1 }));
        const refusal = await who.card.next(cmd(ERROR), 5_000, others.long);
        await sleep(1_500);
        const news = sockets.filter(([label]) => label !== 'long').flatMap(([label, , s]) => s.card.frames.slice(others[label]))
          .filter(either(TURN, STREET, FINISH, ERROR));
        step('a raise one above the most the seat may raise: one cmd 1 "Mức tố không hợp lệ." to its socket alone, no 751 nor 753, nothing written, the turn kept',
          refusal?.[1]?.mgs === BAD_RAISE && news.length === 0 && !long.card.frames.slice(others.long).some(either(TURN, STREET, FINISH))
            && cardLedgerRows() === written && query(`SELECT status FROM game.card_round WHERE id = ${roundId}`) === status && status === '1',
          { mgs: refusal?.[1]?.mgs ?? null, elsewhere: news.length });
      }
      let move;
      if (turn === shortId && board.length === 0 && left > toCall) move = { cmd: RAISE, b: left - toCall };
      else if (turn === middleId && board.length >= 3 && left > toCall && chips[longId] > 0) move = { cmd: RAISE, b: left - toCall };
      else move = toCall > 0 ? { cmd: CALL } : { cmd: CHECK };
      seatOf[turn]().card.send(room(tableId, move));
      counts.moves++;
      continue;
    }
    await sleep(100);
  }
  step('the round ended with a 752: every 751 named the move\'s seat and the seat to act, every 753 its pots from 1', Boolean(finish),
    { turns: counts.turns, streets: counts.streets, moves: counts.moves });

  // L3: a player who comes in during the result phase (PokerClock.ResultPhase, 8.5 s from the 752) is told the waiting table —
  // TableActor never resumes a round in a result phase. The watcher leaves at once and sits down again by the pool.
  const resultFrom = Date.now();
  const leftAt = watcher.card.frames.length;
  watcher.card.send([4, 'Simms', tableId]);
  const leaving = await watcher.card.next((f) => Array.isArray(f) && f[0] === 4, 5_000, leftAt);
  const rejoinAt = watcher.card.frames.length;
  watcher.card.send([3, 'Simms', ri.rid, '']);
  const rejoined = await watcher.card.next((f) => Array.isArray(f) && f[0] === 3, 5_000, rejoinAt);
  const waiting = (await watcher.card.next(cmd(SNAPSHOT), 5_000, rejoinAt))?.[1];
  const resultMs = Date.now() - resultFrom;
  step('L3: a player who sits down in the result phase (within 7 s of the 752) is told the waiting table: [3,true,0,table,""], 202 gS 1 without cmc nor re, every row pi false, a "", no cs',
    leaving?.[1] === true && rejoined?.[1] === true && rejoined[3] === tableId && resultMs < 7_000 && waiting?.gS === 1 && !('cmc' in waiting) && !('re' in waiting)
      && waiting.ps.every((r) => r.pi === false && r.a === '' && !('cs' in r)),
    { ms: resultMs, left: leaving ?? null, joined: rejoined ?? null, gS: waiting?.gS ?? null, keys: waiting ? Object.keys(waiting) : null,
      rows: waiting?.ps?.map((r) => ({ uid: r.uid, pi: r.pi, a: r.a })) ?? null });

  // 6. The showdown after the run-out, on the ledger.
  await until(() => query(`SELECT status FROM game.card_round WHERE id = ${roundId}`) === '2', 'the round settled');
  const rows = finish.ps ?? [];
  const resultOf = (id) => rows.find((r) => r.uid === id);
  const total = BUY[2] * 3 + (BUY[1] - BUY[2]) * 2;
  step('the board ran out: at least one 753 named nobody, the 752 has fP {uid:""} and a row for each of the three',
    counts.runOutStreets >= 1 && nobody(finish.fP) && rows.length === 3 && [longId, middleId, shortId].every((id) => resultOf(id)),
    { runOutStreets: counts.runOutStreets, fP: finish.fP });
  step('752\'s pots count from 1: the main pot of the three (24 million), the side pot of two (2 million), each with its winners',
    potsFromOne(finish.pots) && finish.pots.length === 2 && finish.pots[0].m === 3 * BUY[2] && finish.pots[1].m === total - 3 * BUY[2]
      && finish.pots.every((p) => Array.isArray(p.wns) && p.wns.length > 0), { pots: finish.pots });
  const round = roundNet(query, roundId);
  const stackMoved = (id) => round.net.filter((a) => a.kind === 'player_table_stack' && a.owner === id).reduce((s, a) => s + a.delta, 0);
  const rake = round.net.filter((a) => a.kind === 'house_rake_pending').reduce((s, a) => s + a.delta, 0);
  step('each row: iw its mX above 0, cs its own two cards, m its table stack on the ledger and rM that and its main balance; the round moved each stack by its mX, the rake by what they lost together',
    [longId, middleId, shortId].every((id) => {
      const r = resultOf(id);
      return r.iw === (r.mX > 0) && same(r.cs, holes[id]) && r.ph?.length === 5 && r.m === balanceOf(id, STACK)
        && r.rM === r.m + balanceOf(id, MAIN) && stackMoved(id) === r.mX;
    }) && rake > 0 && rake === -rows.reduce((s, r) => s + r.mX, 0) && rake <= Math.floor(total * 200 / 10_000),
    { rows: rows.map((r) => ({ uid: r.uid, mX: r.mX, iw: r.iw, m: r.m })), rake });
  step('the board 752 tells is five cards, none of a hole', finish.cmc?.length === 5 && finish.cmc.every((c) => !allCards.includes(c)));
  // The set hand spent on this round, as the admin's page shows it: applied to it, the steered round's goal reached, the short stack's
  // strength the highest of the three — and on the wire the main pot its.
  let steeredPage = null;
  for (let i = 0; i < 20 && !steeredPage?.body?.steered?.some((r) => String(r.roundId) === roundId); i++) {
    if (i > 0) await sleep(500);
    steeredPage = await adminCall('GET', '/api/admin/card-deal', { cookies: adminCookies });
  }
  const spent = steeredPage?.body?.setHands?.find((h) => h.gameId === GID && String(h.playerId) === shortId);
  const steered = steeredPage?.body?.steered?.find((r) => String(r.roundId) === roundId);
  const strengths = steered?.seats?.map((x) => x.strength) ?? [];
  step('the admin\'s set hand was spent on this round: applied to it, the steered round\'s goal reached, the short stack\'s hand the strongest, the main pot its',
    steeredPage?.http === 200 && spent?.appliedRoundId === Number(roundId) && steered?.setHandId === spent.id && steered.reached === true
      && steered.seats.find((x) => String(x.playerId) === shortId)?.strength === Math.max(...strengths) && finish.pots[0].wns.includes(shortId),
    { setHand: spent ?? null, steered: steered ? { lever: steered.lever, goal: steered.goal, reached: steered.reached, seats: steered.seats } : null, mainPot: finish.pots[0] });

  // No frame before the 752 carried a card its socket may not see.
  const leaks = [];
  const saw = [];
  for (const [label, id, who, start] of sockets) {
    const frames = who.card.frames.slice(start);
    const end = frames.findIndex(cmd(FINISH));
    let cards = 0;
    for (const frame of frames.slice(0, end < 0 ? undefined : end)) {
      if (!Array.isArray(frame) || frame[0] !== 5 || typeof frame[1] !== 'object') continue;
      const body = frame[1];
      if (body.cmd === DEAL) {
        if (same(body.cs, holes[id] ?? [])) cards++;
        else leaks.push({ socket: label, cmd: DEAL });
      } else if (body.cmd === SNAPSHOT) {
        for (const r of body.ps ?? []) {
          if (!('cs' in r)) continue;
          if (r.uid === id && body.re === 1 && same(r.cs, holes[id])) cards++;
          else leaks.push({ socket: label, cmd: SNAPSHOT, row: r.uid });
        }
        if (Array.isArray(body.cmc) && !same(body.cmc, finish.cmc.slice(0, body.cmc.length))) leaks.push({ socket: label, cmd: SNAPSHOT, board: body.cmc });
      } else if (body.cmd === STREET) {
        if (!same(body.cmc, finish.cmc.slice(0, body.cmc.length))) leaks.push({ socket: label, cmd: STREET, board: body.cmc });
        cards++;
      } else if (JSON.stringify(body).includes('"cs"') || JSON.stringify(body).includes('"cmc"')) {
        leaks.push({ socket: label, cmd: body.cmd });
      }
    }
    saw.push(cards);
  }
  step('no frame before the 752 carried a card its socket may not see — 750, 202, 753 and the rest, of every socket — and each saw cards it may',
    leaks.length === 0 && saw.every((n) => n > 0), { saw, leaks: leaks.slice(0, 5) });

  // The three leave: each sitting's chips go back to its main balance.
  const stacks = Object.fromEntries([longId, middleId, shortId].map((id) => [id, balanceOf(id, STACK)]));
  for (const id of [longId, middleId, shortId]) seatOf[id]().card.send([4, 'Simms', tableId]);
  watcher.card.send([4, 'Simms', tableId]);
  await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '0', 'the seats left', 30_000);
  await until(() => [longId, middleId, shortId].every((id) => balanceOf(id, STACK) === 0), 'the stacks cashed out', 30_000);
  step('the three left: each main balance its coins less its buy-in and plus its stack, no stack left, the watcher\'s coins untouched',
    [longId, middleId, shortId].every((id, i) => balanceOf(id, MAIN) === coins[i] - BUY[i] + stacks[id]) && balanceOf(watcherId, MAIN) === coins[3],
    { stacks });
  for (const [, , who] of sockets) who.card.socket.close();
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  if (!(error instanceof StepFailed)) console.log(`FAIL the script stopped: ${String(error?.message ?? error).slice(0, 400)}`);
}
// What each socket was told (not its LogIn answer, cmd 100 nor the pongs).
const captured = sockets.map(([label, id, who]) => ({ socket: label, uid: id, frames: who.card.frames.filter((f) => Array.isArray(f) && ![1, 6, 7].includes(f[0]) && !cmd(100)(f)) }));
const client = { commit: env.E2E_CLIENT_COMMIT ?? '', table: env.E2E_CLIENT_TABLE ?? '', role: env.E2E_CLIENT_ROLE ?? '' };
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-cardswire-${cfg.gid}.json`),
  JSON.stringify({ portal: cfg.portal, gid: cfg.gid, book: GID, client, ok, counts, record, steps, captured }));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-cardswire gid ${cfg.gid} (${counts.moves} moves, ${counts.runOutStreets} streets run out, watcher ${counts.watcherJoined}, resumed ${counts.resumed})`);
process.exit(ok ? 0 : 1);
