#!/usr/bin/env node
// Rounds of Cào Rùa 604 (the client's gid 15 on the wire: three cards each, turned over at the player's pace, the best score or Ba Tây
// takes every other seat's stake, draws again on a tie, J♥ Q♥ K♥ paid three stakes by the house; docs/cong/go88/HOP-DONG-CAO-RUA.md) at a
// gen B portal's card tables WITHOUT a browser (Cào Rùa lane, step R10): three players make, on the site e2e/genb-local.mjs makes
// (E2E_CARD_GID 15), the requests the gen B client makes, in its order, with the site's Origin:
//   1. each logs in and opens /ws/card; cmd 100 without lr
//   2. the owner reads 311 (the stakes a new table may take: those whose hold, one stake, the balance covers) and makes a table of nine
//      through the "create a table" popup (TaoBanViewController.ts:102-107 maxPlayer1 9, :126 no password for BACAY;
//      GamePlayManager.ts:428-440): 308 {aid:1, gid:15, b, Mu:9, iJ:true, inc:false, pwd:""} at the highest stake ⇒ ri under gid 15, a
//      pool, nine seats; [3,"Simms",rid,""] ⇒ a new table, 604 in the books, 202 gS 1 Mu 9, every row pi false pS 0, then 204; 300 lists
//      a row of every stake under gid 15 (TableListing.EveryStake), this stake's one seated; each other player reads 300 and taps that row
//      (TableCellRoomFull.ts:58-90: [3,"Simms",rid,""]), lands at the same table and is invited (204)
//   3. a round: each says ready ({cmd:5}, CardGameCommonRequest.ts:71-76), told to the table {cmd:5, uid}; the countdown 1503 T 7000; the
//      owner presses START ({cmd:698}, CardGameCommonRequest.ts:77-82): 1500 to each, its own three cards, lpi of the three, T 15000; the
//      round held under 604 at one stake a seat
//   4. the turns over (1504 {uid, cs}, CardGameCommonRequest.ts:83-102), as the page sends them (BaCayController.ts:616-639, :998-1003):
//      the owner drags one card over (cs [one]) — every socket told that card; the second sends a card not its own — refused to its socket
//      alone ("Lá bài không hợp lệ!"), nobody told, the ledger untouched; the third loses its socket and its page comes back — cmd 100 lr
//      {gid:15, rid, pwd:""}, joined with true: 202 re:true gS 4, rmT within the 15 s, its own row cs its three cards and rr 3, no other
//      row with cs —; the owner presses "Lật tất cả" (cs all three) — every socket told the two cards nobody had seen, and those alone —
//      and presses it again: nobody told anything, no refusal; the second presses it: every socket told its three; the third turns
//      nothing, so the round ends when its 15 s run out (the owner's 1502 at least 15 s after its 1500, on this host's clock)
//   5. the 1502 of a round, the same on every socket: a row of each seat dealt, its three cards and tp the client's own score of them
//      (BaCayController.ts:1074-1094: 999 for Ba Tây); acps [] without a tie at the best score, else each round of draws its tied seats in
//      deal order with one card each (cs a number), the last round won by one draw alone (BaCayController.ts:1095-1108); the winner the
//      rules' (§4.3); every loser −1 stake, the winner what the losers paid less the rake, 2 % rounded down, and the J♥ Q♥ K♥ seat three
//      stakes more; every m the ledger's balance and every mX the seat's move on the ledger in the round
//   6. the steered round: the run's own admin host sets the third player's J♥ Q♥ K♥ (POST /api/admin/card-deal/set-hand, kind
//      "named:jqk_hearts", as CardDeal.tsx sends it); its 1500 is 43, 47 and 51; the three turn all their cards at once, so the round ends
//      a second after the last (the owner's 1502 under 10 s after its 1500); the house paid three stakes into it — game.card_round.house_paid and the
//      house's capital's entry of its settlement, both −3 stakes on the round's own transactions —, every seat's net and the rake summing
//      to that; the admin's page shows the set hand applied to it, the goal reached
//   7. no frame carried a card its socket may not see: a 1500's cs its own seat's alone; a 1504's cs the cards of the seat it names, never
//      one told before on that socket; a 202 with cs on its own row alone
//   8. the three leave; each main balance its coins plus its rounds' nets
// Nothing prints a token, a password or an answer: they live in this process's variables alone.
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { cmd, genbSite, roundNet } from './genb-socket.mjs';

const env = process.env;
const cfg = {
  base: env.BASE_URL,
  portal: env.E2E_PORTAL,
  profilePath: env.E2E_PROFILE_PATH,
  pg: env.E2E_PG,
  psql: env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe',
  players: [[env.E2E_USERNAME, env.E2E_PASSWORD], [env.E2E_USERNAME2, env.E2E_PASSWORD2], [env.E2E_USERNAME3, env.E2E_PASSWORD3]],
  artifacts: env.E2E_ARTIFACTS_DIR,
  gid: Number(env.E2E_CARD_GID),
  // The run's own admin host (genb-local.mjs: its database, an admin made for the run): never a portal's.
  admin: { url: env.E2E_ADMIN_URL, user: env.E2E_ADMIN_USER, password: env.E2E_ADMIN_PASSWORD, otpauth: env.E2E_ADMIN_OTPAUTH },
};
if ([cfg.base, cfg.portal, cfg.profilePath, cfg.pg, cfg.artifacts, ...cfg.players.flat(), ...Object.values(cfg.admin)].some((v) => !v) || cfg.gid !== 15
  || !['127.0.0.1', 'localhost'].includes(new URL(cfg.admin.url).hostname)) {
  console.error('genb-caorua-wire.mjs is run by e2e/genb-local.mjs (E2E_PHASES=cardswire, E2E_CARD_GID 15)');
  process.exit(2);
}
const GID = 15;
const BOOK = 604;
const SEATS = 9;
const HOLD_STAKES = 1; // a seat's hold: its stake, the most it can lose in a round (CaoRuaGame.HoldFor)
const BONUS_STAKES = 3; // J♥ Q♥ K♥: three stakes, paid by the house (game.card_game.house_bonus_stakes)
const JQK_HEARTS = [43, 47, 51];
const POOLS_FROM = 2_000_000_000;
// The commands of Cào Rùa's table (BaCayMessage.ts:2-10; CaoRuaWire) and of every table (TableWire).
const DEAL = 1500;
const FINISH = 1502;
const COUNTDOWN = 1503;
const REVEALED = 1504;
const SNAPSHOT = 202;
const READY = 5;
const INVITE = 204;
const START = 698;
const ERROR = 1;
const BAD_CARDS = 'Lá bài không hợp lệ!'; // CaoRuaWords.BadCards
const COUNTDOWN_MS = 7_000;
const REVEAL_MS = 15_000;
const RAKE_BASIS_POINTS = 200;
const THREE_FACES = 999;
// The host takes a player's moves 4 at once, then one each 500 ms (TableCommands.MoveBudget): a player's moves here come this far apart.
const MOVE_GAP_MS = 600;
// How long a socket is watched for what nobody should be told.
const QUIET_MS = 1_500;
const MAIN = 1; // player_main
const LABELS = ['owner', 'second', 'third'];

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
const balanceOf = (playerId) => Number(query(`SELECT coalesce(sum(balance), 0) FROM ledger.account WHERE owner_id = ${playerId} AND kind = ${MAIN}`));
// Every row the card tables write on the ledger: what a refused card must not add to.
const cardLedgerRows = () => query(`SELECT count(*) || ':' || (SELECT count(*) FROM ledger.entry e JOIN ledger.transaction t ON t.id = e.transaction_id
  WHERE t.idempotency_key LIKE 'tx:card-%') FROM ledger.transaction WHERE idempotency_key LIKE 'tx:card-%'`);
const site = genbSite({ base: cfg.base, siteAddress: env.E2E_SITE_ADDRESS, query });
const logIn = (username, password) => site.logIn(cfg.profilePath, username, password);
const cardSocket = (session) => site.cardSocket(cfg.profilePath, session);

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

const steps = [];
class StepFailed extends Error {}
function step(name, ok, detail) {
  steps.push({ name, ok, detail: detail ?? null });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
  if (!ok) throw new StepFailed(name);
}

// A lobby request as the gen B client writes it: aid the text "1" (MGVM:46-50); 308's own, the number 1 (GamePlayManager.ts:428-440).
const lobby = (command, extra = {}) => [6, 'Simms', 'channelPlugin', { cmd: command, aid: '1', gid: GID, ...extra }];
const room = (rid, body) => [5, 'Simms', rid, body];
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function until(test, what, timeoutMs = 15_000) {
  const deadline = Date.now() + timeoutMs;
  while (!test()) {
    if (Date.now() > deadline) throw new Error(`${what}: not within ${timeoutMs} ms`);
    await sleep(250);
  }
}
const sorted = (cs) => [...cs].sort((a, b) => a - b);
const same = (a, b) => Array.isArray(a) && Array.isArray(b) && a.length === b.length && a.every((c, i) => c === b[i]);
const sameSet = (a, b) => Array.isArray(a) && Array.isArray(b) && same(sorted(a), sorted(b));
// A code is (face − 1) × 4 + suit (GameCardSprite.ts:126-142). The client's own score (BaCayController.ts:1074-1094): A 1, 2-9 their face,
// 10 J Q K 0, the sum modulo 10; three of J, Q, K (faces 11-13) Ba Tây, 999. A card drawn again (:1095-1108): A 1, 2-9 their face, 10 J Q K 0.
const face = (code) => Math.floor(code / 4) + 1;
const cardPoints = (code) => (face(code) >= 10 ? 0 : face(code));
const points = (cs) => (cs.every((c) => face(c) >= 11) ? THREE_FACES : cs.reduce((s, c) => s + cardPoints(c), 0) % 10);

const counts = { rounds: 0, turned: 0, silentAgain: 0, refused: 0, resumed: 0, extraRounds: 0, bonuses: 0, endings: [] };
// When each player last sent a move (MOVE_GAP_MS).
const movedAt = new Map();
// Every socket of the run: [label, uid, socket].
const sockets = [];
const records = [];

async function main() {
  const profile = await site.profileOf(cfg.profilePath);
  step('the profile names the card socket', typeof profile.server_vg.card_game.uri === 'string');
  const ids = cfg.players.map(([name]) => idOf(name));
  const coins = ids.map((id) => balanceOf(id));
  const sessions = [];
  for (const [name, password] of cfg.players) sessions.push(await logIn(name, password));
  const connected = [];
  for (const session of sessions) connected.push(await cardSocket(session));
  LABELS.forEach((label, i) => sockets.push([label, ids[i], connected[i]]));
  step('three card sockets logged in: cmd 100 of each, its uid the player\'s, no lr', connected.every((c, i) => c.info.uid === ids[i] && c.info.lr === undefined));
  // The socket each player's page has now: a page that comes back replaces it.
  const seatOf = Object.fromEntries(ids.map((id, i) => [id, connected[i]]));
  const labelOf = Object.fromEntries(ids.map((id, i) => [id, LABELS[i]]));
  const owner = connected[0];

  // 2. The owner's table of nine, made through the "create a table" popup.
  let from = owner.card.frames.length;
  owner.card.send(lobby(311));
  const offered = (await owner.card.next(cmd(311), 15_000, from))?.[1]?.b;
  step('311 (gid 15): the stakes a new table may take, each one whose hold — one stake — the balance covers',
    Array.isArray(offered) && offered.length > 0 && offered.every((s) => Number.isInteger(s) && s > 0 && HOLD_STAKES * s <= coins[0]), { stakes: offered, balance: coins[0] });
  const stake = Math.max(...offered);
  // Two rounds' worst: a stake lost each.
  step('the highest stake 311 offered: two rounds\' worst covered by every balance', coins.every((c) => c >= 2 * HOLD_STAKES * stake), { stake, coins });
  from = owner.card.frames.length;
  owner.card.send(lobby(308, { aid: 1, b: stake, Mu: SEATS, iJ: true, inc: false, pwd: '' }));
  const ri = (await owner.card.next(cmd(308), 15_000, from))?.[1]?.ri;
  step('308 {aid:1, gid:15, b, Mu:9, iJ:true, inc:false, pwd:""}: ri under gid 15, a pool, nine seats, the stake asked',
    ri?.gid === GID && ri.rid >= POOLS_FROM && ri.Mu === SEATS && ri.b === stake, { ri: ri ?? null });

  const join = async (who, rid) => {
    const at = who.card.frames.length;
    who.card.send([3, 'Simms', rid, '']);
    const answer = await who.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
    const snapshot = (await who.card.next(cmd(SNAPSHOT), 15_000, at))?.[1];
    const invited = await who.card.next(cmd(INVITE), 15_000, at);
    return { answer, snapshot, invited };
  };
  const waitingRow = (r) => r.pi === false && r.pS === 0 && !('cs' in r);
  const ownerJoin = await join(owner, ri.rid);
  const tableId = ownerJoin.answer?.[3];
  step('the owner joins it: [3,true,0,table,""], 604 in the books; 202 gS 1, Mu 9, rmT, its row pi false pS 0; then 204, the invitation to say ready',
    ownerJoin.answer?.[1] === true && tableId > 0 && tableId < POOLS_FROM && ownerJoin.snapshot?.gS === 1 && ownerJoin.snapshot.Mu === SEATS
      && Number.isInteger(ownerJoin.snapshot.rmT) && ownerJoin.snapshot.ps?.length === 1 && ownerJoin.snapshot.ps.every(waitingRow) && Boolean(ownerJoin.invited)
      && query(`SELECT game_id FROM game.card_table WHERE id = ${tableId}`) === String(BOOK),
    { table: tableId, gS: ownerJoin.snapshot?.gS, Mu: ownerJoin.snapshot?.Mu, rmT: ownerJoin.snapshot?.rmT ?? null, invited: Boolean(ownerJoin.invited) });
  await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '1', 'the owner\'s seat row');

  // The list as each page reads it (300): a row of every stake (EveryStake), the pool's row of this stake with the seated counted.
  const listed = async (who, seated) => {
    let rows = [];
    for (let attempt = 0; attempt < 8; attempt++) {
      if (attempt > 0) await sleep(500);
      const at = who.card.frames.length;
      who.card.send(lobby(300));
      rows = (await who.card.next(cmd(300), 15_000, at))?.[1]?.rs ?? [];
      const row = rows.find((r) => r.gid === GID && r.Mu === SEATS && r.b === stake);
      if (row?.uC === seated) return { row, rows };
    }
    return { row: null, rows };
  };
  const first = await listed(owner, 1);
  step('300 (gid 15): a row of every stake 311 offered, each a pool under gid 15 and nine seats; this stake\'s row one seated, mM the hold',
    first.row?.rid >= POOLS_FROM && first.row.mM === HOLD_STAKES * stake && first.rows.length === offered.length && first.rows.every((r) => r.gid === GID && r.Mu === SEATS) && sameSet([...new Set(first.rows.map((r) => r.b))], offered),
    { row: first.row, stakes: [...new Set(first.rows.map((r) => r.b))] });
  for (const [i, who] of connected.entries()) {
    if (i === 0) continue;
    const theirs = (await listed(who, i)).row;
    const joined = await join(who, theirs?.rid);
    step(`the ${LABELS[i]} taps that row: [3,"Simms",rid,""] lands at the same table; its 202 ${i + 1} rows, each pi false pS 0; then 204`,
      theirs?.rid === first.row.rid && joined.answer?.[1] === true && joined.answer[3] === tableId && joined.snapshot?.ps?.length === i + 1
        && joined.snapshot.ps.every(waitingRow) && Boolean(joined.invited), { row: theirs?.rid ?? null, table: joined.answer?.[3] ?? null });
  }
  await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '3', 'the seats\' rows');

  // 3-5. A round whose seats turn their cards in every way the page does, one of them coming back; it ends on its clock.
  const ctx = { ids, seatOf, labelOf, sessions, tableId, stake, nets: Object.fromEntries(ids.map((id) => [id, 0])) };
  await playRound(1, ctx, null);
  step('the first round: a card dragged, "Lật tất cả" after it and again, a card not its own refused, a page back, a seat that turned nothing',
    counts.turned >= 3 && counts.silentAgain === 1 && counts.refused === 1 && counts.resumed === 1, counts);

  // 6. The steered round: the admin's set hand, J♥ Q♥ K♥, for the third player.
  const signedIn = await adminCall('POST', '/api/admin/login', { body: { username: cfg.admin.user, password: cfg.admin.password, totp: totp(cfg.admin.otpauth) } });
  const adminCookies = signedIn.set;
  const setHand = await adminCall('POST', '/api/admin/card-deal/set-hand',
    { body: { gameId: BOOK, username: cfg.players[2][0], kind: 'named:jqk_hearts', note: 'genb-caorua-wire' }, cookies: adminCookies });
  step('the run\'s own admin: signed in with its TOTP; a set hand "named:jqk_hearts" at 604 for the third player — 200 pending',
    signedIn.http === 200 && Boolean(adminCookies[CSRF]) && setHand.http === 200 && setHand.body?.status === 'pending',
    { login: signedIn.http, setHand: setHand.http, answer: setHand.body });
  // The host reads the levers within DealLevers.Period, 2 s.
  await sleep(4_500);
  const steered = await playRound(2, ctx, { target: ids[2] });
  let page = null;
  for (let i = 0; i < 20 && !page?.body?.steered?.some((r) => String(r.roundId) === steered.roundId); i++) {
    if (i > 0) await sleep(500);
    page = await adminCall('GET', '/api/admin/card-deal', { cookies: adminCookies });
  }
  const spent = page?.body?.setHands?.find((h) => h.gameId === BOOK && String(h.playerId) === ids[2]);
  const journal = page?.body?.steered?.find((r) => String(r.roundId) === steered.roundId);
  step('the admin\'s set hand was spent on this round: applied to it, the goal reached',
    page?.http === 200 && spent?.appliedRoundId === Number(steered.roundId) && journal?.setHandId === spent.id && journal.reached === true,
    { setHand: spent ?? null, steered: journal ? { lever: journal.lever, goal: journal.goal, reached: journal.reached } : null });

  // 8. The three leave.
  for (const id of ids) seatOf[id].card.send([4, 'Simms', tableId]);
  await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '0', 'the seats left', 30_000);
  step('the three left: each main balance its coins plus its rounds\' nets', ids.every((id, i) => balanceOf(id) === coins[i] + ctx.nets[id]), { nets: ctx.nets });
  for (const id of ids) seatOf[id].card.socket.close();
}

async function playRound(round, { ids, seatOf, labelOf, sessions, tableId, stake, nets }, steer) {
  counts.rounds++;
  const ownerId = ids[0];
  const roundsBefore = Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`));
  const balancesBefore = Object.fromEntries(ids.map((id) => [id, balanceOf(id)]));

  // Each page invited (204: at the join, or once the last round's result is over), each says ready; told to the table; the countdown; START.
  for (const id of ids) {
    step(`round ${round}: ${labelOf[id]}'s page invited to say ready (204)`, Boolean(await seatOf[id].card.next(cmd(INVITE), 30_000, round === 1 ? 0 : seatOf[id].roundEnd ?? 0)));
  }
  const starts = new Map(sockets.map(([, , s]) => [s, s.card.frames.length]));
  for (const id of ids) seatOf[id].card.send(room(tableId, { cmd: READY }));
  const owner = seatOf[ownerId];
  const told = [];
  for (const id of ids) told.push(await owner.card.next((f) => cmd(READY)(f) && f[1].uid === id, 15_000, starts.get(owner)));
  const countdowns = [];
  for (const id of ids) countdowns.push((await seatOf[id].card.next(cmd(COUNTDOWN), 15_000, starts.get(seatOf[id])))?.[1]);
  step(`round ${round}: the three readies told to the table ({cmd:5, uid}); 1503 T 7000 to each`,
    told.every(Boolean) && countdowns.every((c) => c?.T === COUNTDOWN_MS), { T: countdowns.map((c) => c?.T ?? null) });
  // How long the round lasted, on this host's clock — the game host's own, whose clock request ends the round — from the 1500 reaching the
  // owner's socket to its 1502. Not the database's ended_at − held_at: its clock_timestamp() runs in Docker's VM on a Windows machine,
  // which runs about 3 % slow and is stepped forward ~0.7 s by its time sync every ~25 s [measured 17/12], so a 15 s round reads
  // anything from 14.6 s to 15.6 s there; that figure is told beside, never checked.
  const reached = {};
  const mark = (e) => {
    if (typeof e.data !== 'string') return;
    const f = JSON.parse(e.data);
    for (const c of [DEAL, FINISH]) if (cmd(c)(f) && reached[c] === undefined) reached[c] = performance.now();
  };
  owner.card.socket.addEventListener('message', mark);
  owner.card.send(room(tableId, { cmd: START }));
  const deals = {};
  for (const id of ids) deals[id] = (await seatOf[id].card.next(cmd(DEAL), 15_000, starts.get(seatOf[id])))?.[1];
  await until(() => Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`)) === roundsBefore + 1, 'the round\'s row');
  const roundId = query(`SELECT max(id) FROM game.card_round WHERE table_id = ${tableId}`);
  const hold = HOLD_STAKES * stake;
  const lpi = deals[ownerId]?.lpi;
  const hands = Object.fromEntries(ids.map((id) => [id, deals[id]?.cs]));
  step(`round ${round}: the owner's START (698) deals at once — 1500 to each: its own three cards, lpi of the three (the same on every socket), T 15000`,
    ids.every((id) => deals[id]?.cs?.length === 3 && same(deals[id].lpi, lpi) && deals[id].T === REVEAL_MS && Object.keys(deals[id]).length === 4)
      && sameSet(lpi, ids) && new Set(ids.flatMap((id) => hands[id])).size === 9, { lpi });
  step(`round ${round}: 604 in the books, held at one stake a seat on the main accounts; each seat's main balance moved by the hold alone`,
    query(`SELECT game_id || ':' || hold || ':' || money_model FROM game.card_round WHERE id = ${roundId}`) === `${BOOK}:${hold}:1`
      && ids.every((id) => balanceOf(id) === balancesBefore[id] - hold));
  if (steer) {
    step(`round ${round}: the steered deal — the third player's 1500 is J♥ Q♥ K♥ (43, 47, 51)`, sameSet(hands[steer.target], JQK_HEARTS), { cs: hands[steer.target] });
  }

  if (steer) await allAtOnce(round, { ids, seatOf, tableId, hands });
  else await turnOver(round, { ids, seatOf, labelOf, sessions, tableId, hands, starts });

  // 5. The 1502, on the ledger.
  await until(() => query(`SELECT status FROM game.card_round WHERE id = ${roundId}`) === '2', `round ${round} settled`, 30_000);
  const finishes = [];
  for (const [label, , s] of sockets) {
    if (s.card.socket.readyState !== 1) continue;
    const f = await s.card.next(cmd(FINISH), 15_000, starts.get(s) ?? 0);
    finishes.push([label, f?.[1] ?? null]);
  }
  // Where each page's next invitation is looked for: after this 1502.
  for (const id of ids) seatOf[id].roundEnd = seatOf[id].card.frames.findIndex((f, i) => i >= (starts.get(seatOf[id]) ?? 0) && cmd(FINISH)(f));
  const finish = finishes[0][1];
  step(`round ${round}: the same 1502 on every open socket`, finishes.length === 3 && finishes.every(([, f]) => JSON.stringify(f) === JSON.stringify(finish)),
    { sockets: finishes.map(([label]) => label) });
  owner.card.socket.removeEventListener('message', mark);
  const lasted = (reached[FINISH] - reached[DEAL]) / 1000;
  const inDatabase = Number(query(`SELECT extract(epoch FROM ended_at - held_at) FROM game.card_round WHERE id = ${roundId}`));
  // A timer of the game host may fire up to a tick (15.6 ms on Windows) before a high-resolution clock says it is due; the settlement's
  // transaction runs before the 1502 goes out. A round that ended early would end a second after its last turn, seconds earlier.
  step(steer ? `round ${round}: every seat turned its three cards, so it ended a second after the last, well inside the 15 s (the owner's 1502 ${lasted.toFixed(2)} s after its 1500)`
    : `round ${round}: a seat turned nothing, so it ended when the 15 s ran out (the owner's 1502 ${lasted.toFixed(2)} s after its 1500)`,
  steer ? lasted < 10 : lasted >= REVEAL_MS / 1000 - 0.05, { seconds: lasted, inDatabase });

  const net = roundNet(query, roundId);
  const moved = (id) => net.net.filter((a) => a.kind === 'player_main' && a.owner === id).reduce((s, a) => s + a.delta, 0);
  const rake = net.net.filter((a) => a.kind === 'house_rake_pending').reduce((s, a) => s + a.delta, 0);
  const capital = net.net.filter((a) => a.kind === 'house_capital').reduce((s, a) => s + a.delta, 0);
  const housePaid = Number(query(`SELECT house_paid FROM game.card_round WHERE id = ${roundId}`));
  const rows = finish?.ps ?? [];
  const rowOf = Object.fromEntries(rows.map((r) => [r.uid, r]));

  // The rules' winner (§4.3), from the deal and the 1502's own draws.
  const scores = Object.fromEntries(ids.map((id) => [id, points(hands[id])]));
  const best = Math.max(...Object.values(scores));
  let tied = lpi.filter((id) => scores[id] === best);
  const acps = finish?.acps;
  const drawn = new Set();
  let drawsOk = Array.isArray(acps) && (tied.length > 1) === (acps.length > 0);
  for (const [k, draws] of (acps ?? []).entries()) {
    drawsOk &&= Array.isArray(draws) && same(draws.map((d) => d.uid), tied) && draws.every((d) => Number.isInteger(d.cs) && !drawn.has(d.cs)
      && !ids.some((id) => hands[id].includes(d.cs)));
    if (!drawsOk) break;
    draws.forEach((d) => drawn.add(d.cs));
    const top = Math.max(...draws.map((d) => cardPoints(d.cs)));
    const still = draws.filter((d) => cardPoints(d.cs) === top).map((d) => d.uid);
    drawsOk &&= (still.length === 1) === (k === acps.length - 1);
    tied = still;
  }
  const winner = tied.length === 1 ? tied[0] : null;
  counts.extraRounds += acps?.length ?? 0;
  const bonusSeat = ids.find((id) => sameSet(hands[id], JQK_HEARTS)) ?? null;
  if (bonusSeat) counts.bonuses++;
  const bonus = (id) => (id === bonusSeat ? BONUS_STAKES * stake : 0);
  const collected = (ids.length - 1) * stake;
  const priced = (id) => (id === winner ? collected - Math.floor(collected * RAKE_BASIS_POINTS / 10_000) : -stake) + bonus(id);
  step(`round ${round}: 1502 — a row for each seat dealt, its three cards and tp the client's own score; acps ${acps?.length ? 'each round of draws its tied seats in deal order, one card each, the last won by one draw' : '[] with no tie at the best score'}`,
    rows.length === 3 && sameSet(rows.map((r) => r.uid), ids) && ids.every((id) => sameSet(rowOf[id]?.cs, hands[id]) && rowOf[id].tp === scores[id]) && drawsOk && winner !== null,
    { rows: rows.map((r) => ({ uid: r.uid, cs: r.cs, tp: r.tp, mX: r.mX })), acps: acps ?? null, winner });
  step(`round ${round}: every loser −1 stake, the winner what the losers paid less the rake (2 %, rounded down)${bonusSeat ? ', the J♥ Q♥ K♥ seat three stakes more' : ''}; every m the ledger's balance, every mX the seat's move on the ledger in the round`,
    ids.every((id) => rowOf[id].mX === priced(id) && rowOf[id].mX === moved(id) && rowOf[id].m === balanceOf(id))
      && rake === Math.floor(collected * RAKE_BASIS_POINTS / 10_000),
    { rows: ids.map((id) => ({ uid: id, mX: rowOf[id].mX, priced: priced(id), ledger: moved(id), m: rowOf[id].m })), rake });
  step(`round ${round}: the house paid ${bonusSeat ? 'three stakes' : 'nothing'} into it — game.card_round.house_paid, and the house's capital on the round's own settlement; the nets and the rake sum to it`,
    housePaid === (bonusSeat ? BONUS_STAKES * stake : 0) && capital === -housePaid && net.transactions === 2
      && ids.reduce((s, id) => s + rowOf[id].mX, 0) + rake === housePaid,
    { housePaid, capital, transactions: net.transactions, nets: ids.reduce((s, id) => s + rowOf[id].mX, 0), rake });
  for (const id of ids) nets[id] += rowOf[id].mX;

  // 7. Every frame of the round before its 1502, on every socket: no card its socket may not see.
  const leaks = [];
  let scanned = 0;
  for (const [label, id, s] of sockets) {
    const toldHere = new Map(ids.map((o) => [o, new Set()]));
    for (const f of s.card.frames.slice(starts.get(s) ?? 0)) {
      if (cmd(FINISH)(f)) break;
      scanned++;
      if (cmd(DEAL)(f) && !same(f[1].cs, hands[id])) leaks.push({ socket: label, cmd: DEAL });
      if (cmd(REVEALED)(f)) {
        const of = toldHere.get(f[1].uid);
        if (!of || !f[1].cs.every((c) => hands[f[1].uid].includes(c) && !of.has(c))) leaks.push({ socket: label, cmd: REVEALED, uid: f[1].uid, cs: f[1].cs });
        f[1].cs.forEach((c) => of?.add(c));
      }
      if (cmd(SNAPSHOT)(f) && (f[1].ps ?? []).some((r) => 'cs' in r && r.uid !== id)) leaks.push({ socket: label, cmd: SNAPSHOT });
    }
  }
  step(`round ${round}: no frame before the 1502 carried a card its socket may not see — a 1500 its own seat's alone, a 1504 the named seat's cards none told before, a 202 with cs on its own row alone (${scanned} frames)`,
    leaks.length === 0 && scanned > 0, { leaks: leaks.slice(0, 5) });
  counts.endings.push(acps?.length ? `${acps.length} round(s) of draws` : 'no tie');
  records.push({ round: roundId, stake, hands, finish, housePaid, lasted });
  return { roundId };
}

// A command of the seat, MOVE_GAP_MS after its last one.
async function send(seat, id, tableId, body) {
  const wait = (movedAt.get(id) ?? 0) + MOVE_GAP_MS - Date.now();
  if (wait > 0) await sleep(wait);
  seat.card.send(room(tableId, body));
  movedAt.set(id, Date.now());
}
// The 1504 of `uid` with exactly `cs` on every open socket, after `marks`.
async function toldEverywhere(uid, cs, marks) {
  const got = [];
  for (const [label, , s] of sockets) {
    if (s.card.socket.readyState !== 1) continue;
    got.push([label, (await s.card.next((f) => cmd(REVEALED)(f) && f[1].uid === uid, 10_000, marks.get(s) ?? 0))?.[1] ?? null]);
  }
  return { ok: got.length === 3 && got.every(([, f]) => f && same(f.cs, cs) && Object.keys(f).length === 3), got };
}
const marksNow = () => new Map(sockets.map(([, , s]) => [s, s.card.frames.length]));
// What every open socket was told since `marks`, the pings and pongs left out.
const toldSince = (marks) => sockets.flatMap(([label, , s]) => (s.card.socket.readyState === 1
  ? s.card.frames.slice(marks.get(s) ?? 0).filter((f) => !(Array.isArray(f) && [6, 7].includes(f[0]))).map((f) => [label, f]) : []));

// 4. The first round's turns over, in every way the page sends them.
async function turnOver(round, { ids, seatOf, labelOf, sessions, tableId, hands, starts }) {
  const [ownerId, secondId, thirdId] = ids;
  const uid = (id) => String(id);
  // The page keeps its cards reversed (BaCayController.ts:426-434); "Lật tất cả" sends them in that order (:625-639).
  const reversed = (id) => [...hands[id]].reverse();

  // The owner drags one card over: every socket told that card.
  const dragged = hands[ownerId][0];
  let marks = marksNow();
  await send(seatOf[ownerId], ownerId, tableId, { cmd: REVEALED, uid: uid(ownerId), cs: [dragged] });
  let told = await toldEverywhere(ownerId, [dragged], marks);
  counts.turned++;
  step(`round ${round}: the owner drags a card over (1504 cs [one]): every socket told {cmd:1504, uid, cs:[that card]}`, told.ok, { got: told.got });

  // The second sends a card not its own: refused to its socket alone, nobody told, the ledger untouched.
  const notMine = [...Array(52).keys()].find((c) => !ids.some((id) => hands[id].includes(c)));
  marks = marksNow();
  const written = cardLedgerRows();
  await send(seatOf[secondId], secondId, tableId, { cmd: REVEALED, uid: uid(secondId), cs: [notMine] });
  const refusal = await seatOf[secondId].card.next(cmd(ERROR), 10_000, marks.get(seatOf[secondId]));
  await sleep(QUIET_MS);
  const others = toldSince(marks).filter(([label, f]) => label !== 'second' || !cmd(ERROR)(f));
  counts.refused++;
  step(`round ${round}: the second sends a card that is not its own: {cmd:1, mgs:"${BAD_CARDS}"} to its socket alone, nobody told, nothing written`,
    refusal?.[1]?.mgs === BAD_CARDS && others.length === 0 && cardLedgerRows() === written, { answer: refusal?.[1] ?? null, others: others.slice(0, 3) });

  // The third's page comes back: its socket lost, a new one logged in, the table joined with true.
  seatOf[thirdId].card.socket.close();
  await sleep(500);
  const page = await cardSocket(sessions[2]);
  seatOf[thirdId] = page;
  sockets.push(['third, back', thirdId, page]);
  starts.set(page, 0);
  const lr = page.info.lr;
  const at = page.card.frames.length;
  page.card.send([3, 'Simms', tableId, '', true]);
  const joined = await page.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
  const snapshot = (await page.card.next(cmd(SNAPSHOT), 15_000, at))?.[1];
  const own = snapshot?.ps?.find((x) => x.uid === uid(thirdId));
  const dealtRows = snapshot?.ps?.filter((x) => ids.includes(x.uid)) ?? [];
  counts.resumed++;
  step(`round ${round}: the third's page back on a new socket: cmd 100 lr {gid:15, rid, pwd:""}; joined with true; 202 re:true gS 4, rmT within the 15 s, its own row cs its three cards and rr 3, every dealt row pi true pS 2, no other row with cs`,
    JSON.stringify(lr) === JSON.stringify({ gid: GID, rid: tableId, pwd: '' }) && joined?.[1] === true && joined[3] === tableId
      && snapshot?.re === true && snapshot.gS === 4 && Number.isInteger(snapshot.rmT) && snapshot.rmT > 0 && snapshot.rmT <= REVEAL_MS
      && sameSet(own?.cs, hands[thirdId]) && own.rr === 3 && dealtRows.length === 3 && dealtRows.every((x) => x.pi === true && x.pS === 2 && ('cs' in x) === (x === own)),
    { lr, re: snapshot?.re ?? null, gS: snapshot?.gS ?? null, rmT: snapshot?.rmT ?? null, rows: dealtRows.map((x) => ({ uid: x.uid, pi: x.pi, pS: x.pS, cs: x.cs?.length ?? null, rr: x.rr ?? null })) });

  // The owner presses "Lật tất cả": every socket (the third's new one too) told the two cards nobody had seen, in the order sent.
  marks = marksNow();
  await send(seatOf[ownerId], ownerId, tableId, { cmd: REVEALED, uid: uid(ownerId), cs: reversed(ownerId) });
  told = await toldEverywhere(ownerId, reversed(ownerId).filter((c) => c !== dragged), marks);
  counts.turned++;
  step(`round ${round}: the owner then presses "Lật tất cả" (cs all three): every socket told the two new cards alone`, told.ok, { got: told.got });

  // And presses it again: nothing new — nobody told anything, no refusal.
  marks = marksNow();
  await send(seatOf[ownerId], ownerId, tableId, { cmd: REVEALED, uid: uid(ownerId), cs: reversed(ownerId) });
  await sleep(QUIET_MS);
  const again = toldSince(marks);
  counts.silentAgain++;
  step(`round ${round}: "Lật tất cả" pressed again, every card already turned: nobody told anything, no refusal`, again.length === 0, { told: again.slice(0, 3) });

  // The second presses "Lật tất cả": every socket told its three.
  marks = marksNow();
  await send(seatOf[secondId], secondId, tableId, { cmd: REVEALED, uid: uid(secondId), cs: reversed(secondId) });
  told = await toldEverywhere(secondId, reversed(secondId), marks);
  counts.turned++;
  step(`round ${round}: the second presses "Lật tất cả": every socket told its three cards`, told.ok, { got: told.got });
  // The third turns nothing.
}

// The steered round's turns over: each page turns all three at once, as "Tự động lật" does (BaCayController.ts:494-500): the 1500's order.
async function allAtOnce(round, { ids, seatOf, tableId, hands }) {
  for (const id of ids) {
    const marks = marksNow();
    await send(seatOf[id], id, tableId, { cmd: REVEALED, uid: String(id), cs: hands[id] });
    const told = await toldEverywhere(id, hands[id], marks);
    counts.turned++;
    step(`round ${round}: a seat turns its three at once: every socket told them`, told.ok, { uid: id, got: told.got });
  }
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
  JSON.stringify({ portal: cfg.portal, gid: cfg.gid, book: BOOK, client, ok, counts, records, steps, captured }));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-cardswire gid ${cfg.gid} (${counts.rounds} rounds ${JSON.stringify(counts.endings)}, ${counts.turned} turns over, ${counts.silentAgain} silent, ${counts.refused} refused, ${counts.resumed} pages back, ${counts.bonuses} J♥ Q♥ K♥)`);
process.exit(ok ? 0 : 1);
