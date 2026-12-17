#!/usr/bin/env node
// Rounds of Catte 603 (the client's gid 18 on the wire: four tricks, the shown round, the sixth card turned by the server, a seat
// with no trick shut out, three instant wins at the deal; docs/cong/go88/HOP-DONG-CATTE.md) at a gen B portal's card tables WITHOUT a
// browser (Catte lane, step C10): three players make, on the site e2e/genb-local.mjs makes (E2E_CARD_GID 18), the requests the gen B
// client makes, in its order, with the site's Origin:
//   1. each logs in and opens /ws/card; cmd 100 without lr
//   2. the owner reads 311 (the stakes a new table may take: those whose hold, twelve stakes a seat, the balance covers) and makes a
//      table of six through the "create a table" popup (TaoBanViewController.ts:67-72, :150; GamePlayManager.ts:428-440): 308
//      {b, Mu:6, iJ:true, pwd:""} at the highest stake whose three rounds' worst every balance covers ⇒ ri under gid 18, six seats;
//      [3,"Simms",rid,""] (BaseScene.ts:427-455) ⇒ a new table, 603 in the books, 202 gS 1 Mu 6 tfegTb 9000, every row pi:false;
//      300 lists the pool under gid 18, six seats, one seated, mM the hold; each other player reads 300 and taps that row
//      (TableCellRoomFull.ts:58-80: [3,"Simms",rid,""]) and lands at the same table
//   3. a round: the guests' {cmd:5}, told to the owner; the owner's {cmd:5} starts it: 1800 to each, its own six cards, lpi of the
//      three, the round held under 603 at twelve stakes a seat, and a 1802 tP {uid, r:0}
//   4. the play, as the page and its player would: the seat named by tP plays. Leading, its highest card face up (1803); after the
//      lead in rounds 1-4 its lowest card that beats every card face up in the trick (same suit, higher) face up, else its lowest card
//      face down (1804, "thiệp"); in round 5 the lowest that beats, else its lowest, face up. Refused once each, the ledger untouched:
//      a lead face down ("Không được thiệp khi đi đầu!") and a card face up that beats nothing ("Phải đánh cùng chất và lớn hơn!").
//      Every 1802 to the player says its card (c, or -1 and iGC its own code when face down) and the round it was played in; the
//      seat that won a trick of rounds 1-4 leads the next
//   5. in the first round played, once three cards are played, a seat not in turn loses its socket: its page logs in again — cmd 100
//      lr {gid:18, rid, pwd:""} — and joins back with true: 202 re:true gS 4 rmT, its own row pi true and cs its cards in hand, every
//      row's dCs its cards played as the screen shows them (a trick's winning card and every card face up in the trick in play by its
//      code, a card beaten or face down -1), iTn on the row in turn alone, no row but its own with cs
//   6. the 1801 of a round played: showdown (fP the winner of round 5 with c, every other row c or lt 2) or last standing (fP without
//      c, every other row lt 2); no row says pS; every loser's mX what the rule sheet prices — (6 − its tricks) stakes, or 8 stakes and
//      2 for each ace still held when shut out —, the winner's what they paid less the rake, 2 % of it rounded down; every m the
//      ledger's balance and every mX the seat's move on the ledger in that round; the round Settled under 603
//   7. the steered round: the run's own admin host sets the third player's four of a kind (POST /api/admin/card-deal/set-hand, kind
//      "named:four_of_a_kind", as CardDeal.tsx:228 sends it); the round is an instant win: no 1800, a 1801 without fP whose every row shows its six cards, the third's wcr 3 and four of a face,
//      the others lt 1 at twelve stakes each; the admin's page shows the set hand applied to it, the goal reached
//   8. no frame carried a card its socket may not see: an 1800's cs its own seat's alone, a 1802 with iGC to the seat that played it
//      alone, a 202 with cs on its own row alone, no card played face down named by a 1802's c
//   9. the three leave; each main balance its coins plus its rounds' nets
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
if ([cfg.base, cfg.portal, cfg.profilePath, cfg.pg, cfg.artifacts, ...cfg.players.flat(), ...Object.values(cfg.admin)].some((v) => !v) || cfg.gid !== 18
  || !['127.0.0.1', 'localhost'].includes(new URL(cfg.admin.url).hostname)) {
  console.error('genb-catte-wire.mjs is run by e2e/genb-local.mjs (E2E_PHASES=cardswire, E2E_CARD_GID 18)');
  process.exit(2);
}
const GID = 18;
const BOOK = 603;
const SEATS = 6;
const HOLD_STAKES = 12; // a seat's hold: the most it can lose in a round (CatteGame.HoldFor, Settlement.MaximumLoss)
const POOLS_FROM = 2_000_000_000;
// The rounds a run plays at the most: one played round (two when the first is an instant win of its own) and the steered one.
const MOST_ROUNDS = 3;
// The commands of Catte's table (CatteMessage.ts:2-6; CatteWire) and of every table (TableWire).
const DEAL = 1800;
const FINISH = 1801;
const TURN = 1802;
const PLAY_UP = 1803;
const PLAY_DOWN = 1804;
const SNAPSHOT = 202;
const READY = 5;
const ERROR = 1;
const NO_FOLD_TO_LEAD = 'Không được thiệp khi đi đầu!'; // CatteWords.NoFoldToLead
const MUST_BEAT = 'Phải đánh cùng chất và lớn hơn!'; // CatteWords.MustBeat
const SHOWDOWN_RESULT_MS = 9_000; // tfegTb (CatteWire.ShowdownResultMilliseconds)
const RAKE_BASIS_POINTS = 200;
const INSTANT_WIN = { 1: 'all_below_six', 2: 'same_suit', 3: 'four_of_a_kind' }; // wcr (contract §4.2)
// The host takes a player's moves 4 at once, then one each 500 ms; a move over that is a flood, dropped unanswered
// (TableCommands.MoveBudget, SocketSession.Rooms.cs RoomCommandInTurn). A page never plays that fast: a player's moves here
// come at least this far apart.
const MOVE_GAP_MS = 600;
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
// A room request: [5,"Simms",rid,{cmd,…}] (CatteRequest.ts:28-41 for 1803 and 1804).
const room = (rid, body) => [5, 'Simms', rid, body];
const either = (...commands) => (f) => commands.some((c) => cmd(c)(f));
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function until(test, what, timeoutMs = 15_000) {
  const deadline = Date.now() + timeoutMs;
  while (!test()) {
    if (Date.now() > deadline) throw new Error(`${what}: not within ${timeoutMs} ms`);
    await sleep(250);
  }
}
// A code is (face − 1) × 4 + suit (GameCardSprite.ts:126-142). In Catte the two is the lowest and the ace the highest (Games.Catte Card.Rank).
const face = (code) => Math.floor(code / 4) + 1;
const suit = (code) => code % 4;
const rank = (code) => (face(code) === 1 ? 14 : face(code));
const byRank = (a, b) => rank(a) - rank(b) || a - b;
const same = (a, b) => Array.isArray(a) && Array.isArray(b) && a.length === b.length && [...a].sort().join() === [...b].sort().join();

const counts = { rounds: 0, moves: 0, up: 0, down: 0, beats: 0, refusedLead: 0, refusedBeat: 0, resumed: 0, endings: [] };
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

  // 2. The owner's table of six, made through the "create a table" popup.
  let from = owner.card.frames.length;
  owner.card.send(lobby(311));
  const offered = (await owner.card.next(cmd(311), 15_000, from))?.[1]?.b;
  step('311 (gid 18): the stakes a new table may take, each one whose hold — twelve stakes — the balance covers',
    Array.isArray(offered) && offered.length > 0 && offered.every((s) => Number.isInteger(s) && s > 0 && HOLD_STAKES * s <= coins[0]), { stakes: offered, balance: coins[0] });
  const affordable = offered.filter((s) => coins.every((c) => c >= MOST_ROUNDS * HOLD_STAKES * s));
  step(`a stake 311 offered whose ${MOST_ROUNDS} rounds' worst every balance covers`, affordable.length > 0, { coins });
  const stake = Math.max(...affordable);
  from = owner.card.frames.length;
  owner.card.send(lobby(308, { aid: 1, b: stake, Mu: SEATS, iJ: true, inc: false, pwd: '' }));
  const ri = (await owner.card.next(cmd(308), 15_000, from))?.[1]?.ri;
  step('308 {b, Mu:6, iJ:true, pwd:""}: ri under gid 18, a pool, six seats, the stake asked',
    ri?.gid === GID && ri.rid >= POOLS_FROM && ri.Mu === SEATS && ri.b === stake, { ri: ri ?? null });

  const join = async (who, rid) => {
    const at = who.card.frames.length;
    who.card.send([3, 'Simms', rid, '']);
    const answer = await who.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
    const snapshot = (await who.card.next(cmd(SNAPSHOT), 15_000, at))?.[1];
    return { answer, snapshot };
  };
  const ownerJoin = await join(owner, ri.rid);
  const tableId = ownerJoin.answer?.[3];
  step('the owner joins it: [3,true,0,table,""], 603 in the books; 202 gS 1, Mu 6, tfegTb 9000, its row pi:false',
    ownerJoin.answer?.[1] === true && tableId > 0 && tableId < POOLS_FROM && ownerJoin.snapshot?.gS === 1 && ownerJoin.snapshot.Mu === SEATS
      && ownerJoin.snapshot.tfegTb === SHOWDOWN_RESULT_MS && ownerJoin.snapshot.ps?.length === 1 && ownerJoin.snapshot.ps.every((r) => r.pi === false)
      && query(`SELECT game_id FROM game.card_table WHERE id = ${tableId}`) === String(BOOK),
    { table: tableId, gS: ownerJoin.snapshot?.gS, Mu: ownerJoin.snapshot?.Mu, tfegTb: ownerJoin.snapshot?.tfegTb ?? null });
  await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '1', 'the owner\'s seat row');

  // The pool's row as each page lists it (300), and the others' taps on it.
  const listed = async (who, seated) => {
    for (let attempt = 0; attempt < 8; attempt++) {
      if (attempt > 0) await sleep(500);
      const at = who.card.frames.length;
      who.card.send(lobby(300));
      const rows = (await who.card.next(cmd(300), 15_000, at))?.[1]?.rs ?? [];
      const row = rows.find((r) => r.gid === GID && r.Mu === SEATS && r.b === stake);
      if (row?.uC === seated) return row;
    }
    return null;
  };
  const row = await listed(owner, 1);
  step('300 (gid 18): the pool\'s row under gid 18, six seats, one seated, mM the hold', row?.rid >= POOLS_FROM && row.mM === HOLD_STAKES * stake, { row });
  for (const [i, who] of connected.entries()) {
    if (i === 0) continue;
    const theirs = await listed(who, i);
    const joined = await join(who, theirs?.rid);
    step(`the ${LABELS[i]} taps that row: [3,"Simms",rid,""] lands at the same table; its 202 ${i + 1} rows, each pi:false`,
      theirs?.rid === row.rid && joined.answer?.[1] === true && joined.answer[3] === tableId && joined.snapshot?.ps?.length === i + 1
        && joined.snapshot.ps.every((r) => r.pi === false), { row: theirs?.rid ?? null, table: joined.answer?.[3] ?? null });
  }
  await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '3', 'the seats\' rows');
  step('300 (gid 18): the pool\'s row, three seated', Boolean(await listed(owner, 3)));

  // 3-6. The rounds: played until one has been played to its end with a page back, then the steered one.
  const ctx = { ids, seatOf, labelOf, sessions, tableId, stake, nets: Object.fromEntries(ids.map((id) => [id, 0])) };
  let round = 0;
  while (records.filter((r) => r.ending !== 'instant win').length === 0) {
    if (++round >= MOST_ROUNDS) throw new Error(`${round - 1} rounds and none played: ${JSON.stringify(counts.endings)}`);
    await playRound(round, ctx, null);
  }
  step('a round was played to its end with a page back, a lead face down and a beat of nothing refused',
    counts.resumed === 1 && counts.refusedLead === 1 && counts.refusedBeat === 1, counts);

  // 7. The steered round: the admin's set hand, four of a kind, for the third player.
  const signedIn = await adminCall('POST', '/api/admin/login', { body: { username: cfg.admin.user, password: cfg.admin.password, totp: totp(cfg.admin.otpauth) } });
  const adminCookies = signedIn.set;
  const setHand = await adminCall('POST', '/api/admin/card-deal/set-hand',
    { body: { gameId: BOOK, username: cfg.players[2][0], kind: 'named:four_of_a_kind', note: 'genb-catte-wire' }, cookies: adminCookies });
  step('the run\'s own admin: signed in with its TOTP; a set hand "named:four_of_a_kind" at 603 for the third player — 200 pending',
    signedIn.http === 200 && Boolean(adminCookies[CSRF]) && setHand.http === 200 && setHand.body?.status === 'pending',
    { login: signedIn.http, setHand: setHand.http, answer: setHand.body });
  // The host reads the levers within DealLevers.Period, 2 s.
  await sleep(4_500);
  const steered = await playRound(++round, ctx, { target: ids[2] });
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

  // 9. The three leave.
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

  // Ready: the guests' — said during the last round's result it is kept, and told to the owner once the result is over — then the owner's.
  const mark = seatOf[ownerId].card.frames.length;
  for (const id of ids.slice(1)) seatOf[id].card.send(room(tableId, { cmd: READY }));
  const told = [];
  for (const id of ids.slice(1)) told.push(await seatOf[ownerId].card.next((f) => cmd(READY)(f) && f[1].uid === id, 30_000, mark));
  step(`round ${round}: the guests' ready told to the owner, {cmd:5, uid}`, told.every(Boolean));
  const starts = new Map(sockets.map(([, , s]) => [s, s.card.frames.length]));
  seatOf[ownerId].card.send(room(tableId, { cmd: READY }));
  const first = {};
  for (const id of ids) first[id] = (await seatOf[id].card.next(either(DEAL, FINISH), 30_000, starts.get(seatOf[id])))?.[1];
  await until(() => Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`)) === roundsBefore + 1, 'the round\'s row');
  const roundId = query(`SELECT max(id) FROM game.card_round WHERE table_id = ${tableId}`);
  const hold = HOLD_STAKES * stake;
  step(`round ${round}: 603 in the books, held at twelve stakes a seat`, query(`SELECT game_id || ':' || hold FROM game.card_round WHERE id = ${roundId}`) === `${BOOK}:${hold}`);
  const instant = ids.every((id) => first[id]?.cmd === FINISH);
  step(`round ${round}: the owner's {cmd:5} starts it — ${steer ? 'the steered round an instant win: a 1801 and no 1800' : 'a 1800 to each, or a 1801 of an instant win to each'}`,
    instant || (!steer && ids.every((id) => first[id]?.cmd === DEAL)), { first: ids.map((id) => first[id]?.cmd ?? null) });

  let finish;
  let ending;
  const plays = []; // { id, card, up, r } in order
  if (instant) {
    finish = first[ownerId];
    ending = 'instant win';
  } else {
    step(`round ${round}: 1800 to each, its own six cards, lpi of the three`,
      ids.every((id) => first[id].cs?.length === 6 && same(first[id].lpi, ids)) && new Set(ids.flatMap((id) => first[id].cs)).size === 18);
    step(`round ${round}: the hold moved each seat's main balance by the hold alone`, ids.every((id) => balanceOf(id) === balancesBefore[id] - hold));
    ({ finish, ending } = await play(round, { ids, seatOf, labelOf, sessions, tableId, hands: Object.fromEntries(ids.map((id) => [id, new Set(first[id].cs)])), starts, plays }));
  }

  // 6. The 1801, on the ledger.
  await until(() => query(`SELECT status FROM game.card_round WHERE id = ${roundId}`) === '2', `round ${round} settled`, 30_000);
  for (const [, , s] of sockets) if (s.card.socket.readyState === 1) await s.card.next(cmd(FINISH), 15_000, starts.get(s) ?? 0);
  counts.endings.push(ending);
  const net = roundNet(query, roundId).net;
  const moved = (id) => net.filter((a) => a.kind === 'player_main' && a.owner === id).reduce((s, a) => s + a.delta, 0);
  const rake = net.filter((a) => a.kind === 'house_rake_pending').reduce((s, a) => s + a.delta, 0);
  const rows = [...(finish.fP ? [finish.fP] : []), ...(finish.ps ?? [])];
  const losers = rows.filter((r) => r.mX < 0);
  const collected = -losers.reduce((s, r) => s + r.mX, 0);
  const winners = rows.filter((r) => r.mX > 0);
  step(`round ${round} (${ending}): 1801 — a row for each seat dealt, none says pS; every m the ledger's balance, every mX the seat's move on the ledger in the round (hold and settlement); one winner, paid what the losers paid less the rake, 2 % of it`,
    rows.length === 3 && same(rows.map((r) => r.uid), ids) && rows.every((r) => !('pS' in r) && r.m === balanceOf(r.uid) && r.mX === moved(r.uid))
      && winners.length === 1 && rake === Math.floor(collected * RAKE_BASIS_POINTS / 10_000) && winners[0].mX === collected - rake,
    { fP: finish.fP ?? null, rows: finish.ps?.map((r) => ({ uid: r.uid, c: r.c ?? null, lt: r.lt ?? null, wcr: r.wcr ?? null, mX: r.mX, m: r.m })), rake });
  for (const r of rows) nets[r.uid] += r.mX;

  if (instant) {
    // Every row its six cards, the winner's wcr, the others lt 1 at twelve stakes.
    const winner = winners[0];
    const faces = (cs) => Object.values(cs.reduce((n, c) => ({ ...n, [rank(c)]: (n[rank(c)] ?? 0) + 1 }), {}));
    step(`round ${round}: the instant win's 1801 — no fP; every row its six cards, eighteen in all; the winner's row wcr 1–3 and no lt, the others lt 1 at twelve stakes`
      + (steer ? '; the winner the third player, wcr 3, four of a face' : ''),
      !finish.fP && finish.ps.every((r) => r.cs?.length === 6) && new Set(finish.ps.flatMap((r) => r.cs)).size === 18
        && INSTANT_WIN[winner.wcr] !== undefined && !('lt' in winner)
        && finish.ps.filter((r) => r !== winner).every((r) => r.lt === 1 && !('wcr' in r) && r.mX === -hold)
        && (!steer || (winner.uid === steer.target && winner.wcr === 3 && faces(winner.cs).includes(4))),
      { winner: { uid: winner.uid, wcr: winner.wcr ?? null, cs: winner.cs } });
  } else {
    checkPlayed(round, finish, ending, plays, stake, Object.fromEntries(ids.map((id) => [id, first[id].cs])));
  }

  // 8. Every frame of the round, on every socket.
  const downs = new Set(plays.filter((p) => !p.up).map((p) => p.card));
  const leaks = [];
  for (const [label, id, s] of sockets) {
    for (const f of s.card.frames.slice(starts.get(s) ?? 0)) {
      if (cmd(DEAL)(f) && !same(f[1].cs, first[id]?.cs)) leaks.push({ socket: label, cmd: DEAL });
      if (cmd(TURN)(f) && f[1].fP && (('iGC' in f[1].fP && f[1].fP.uid !== id) || downs.has(f[1].fP.c))) leaks.push({ socket: label, cmd: TURN, fP: f[1].fP });
      if (cmd(SNAPSHOT)(f) && (f[1].ps ?? []).some((r) => 'cs' in r && r.uid !== id)) leaks.push({ socket: label, cmd: SNAPSHOT });
    }
  }
  step(`round ${round}: no frame carried a card its socket may not see — an 1800 its own seat's alone, an iGC to the seat that played it alone, a 202 with cs on its own row alone, no card face down in any c`,
    leaks.length === 0, { leaks: leaks.slice(0, 5) });
  records.push({ round: roundId, ending, stake, plays: plays.length, finish });
  return { roundId };
}

// 4-5. The play of a round dealt, up to its last 1802; then its 1801.
async function play(round, { ids, seatOf, labelOf, sessions, tableId, hands, starts, plays }) {
  const ownerId = ids[0];
  const opening = (await seatOf[ownerId].card.next((f) => cmd(TURN)(f) && !f[1].fP, 15_000, starts.get(seatOf[ownerId])))?.[1];
  step(`round ${round}: the first 1802 names the seat that leads, tP {uid, r:0}`, ids.includes(opening?.tP?.uid) && opening.tP.r === 0, { tP: opening?.tP ?? null });
  const tricks = Object.fromEntries(ids.map((id) => [id, 0]));
  const trickWinners = []; // the winning play of each trick of rounds 1-4
  let shutOut = [];
  let turn = opening.tP.uid;
  let r = 0;
  let trick = [];
  let last = null;
  let resumed = counts.resumed > 0;

  // A command of the seat, and the first answer on its socket that one of the tests takes.
  const ask = async (id, body, ...answers) => {
    const who = seatOf[id];
    const wait = (movedAt.get(id) ?? 0) + MOVE_GAP_MS - Date.now();
    if (wait > 0) await sleep(wait);
    const at = who.card.frames.length;
    who.card.send(room(tableId, body));
    movedAt.set(id, Date.now());
    counts.moves++;
    const got = await who.card.next((f) => answers.some((t) => t(f)), 15_000, at);
    if (!got) throw new Error(`${labelOf[id]}'s ${body.cmd} was never answered`);
    return got;
  };
  const refusedWith = async (id, body, words, what) => {
    const before = ids.map((o) => balanceOf(o)).join();
    const answer = await ask(id, body, cmd(ERROR), (f) => cmd(TURN)(f) && f[1].fP?.uid === id);
    step(`round ${round}: ${what} is refused — {cmd:1, mgs:"${words}"} to its seat, the ledger untouched`,
      cmd(ERROR)(answer) && answer[1].mgs === words && ids.map((o) => balanceOf(o)).join() === before, { answer: answer[1] });
  };
  const mine = (id) => (f) => cmd(TURN)(f) && f[1].fP?.uid === id;

  for (;;) {
    const id = turn;
    if (shutOut.includes(id)) throw new Error(`a 1802 named ${labelOf[id]}, shut out, to act`);
    const hand = [...hands[id]].sort(byRank);
    const leading = trick.length === 0;
    const showRound = r === 4;
    let card;
    let up = true;
    if (leading) {
      card = hand.at(-1);
      if (!showRound && counts.refusedLead === 0) {
        counts.refusedLead++;
        await refusedWith(id, { cmd: PLAY_DOWN, cs: [card] }, NO_FOLD_TO_LEAD, 'a lead face down');
      }
    } else {
      const top = Math.max(...trick.filter((t) => t.up).map((t) => rank(t.card)));
      const beats = hand.filter((c) => suit(c) === suit(trick[0].card) && rank(c) > top);
      if (beats.length > 0) {
        card = beats[0];
        counts.beats++;
      } else {
        card = hand[0];
        up = showRound;
        if (!showRound && counts.refusedBeat === 0) {
          counts.refusedBeat++;
          await refusedWith(id, { cmd: PLAY_UP, cs: [card] }, MUST_BEAT, 'a card face up that beats nothing');
        }
      }
    }
    const answer = await ask(id, { cmd: up ? PLAY_UP : PLAY_DOWN, cs: [card] }, mine(id), cmd(ERROR));
    if (cmd(ERROR)(answer)) throw new Error(`${labelOf[id]}'s ${up ? PLAY_UP : PLAY_DOWN} of ${card} was refused: ${answer[1].mgs}`);
    const told = answer[1];
    counts[up ? 'up' : 'down']++;
    if (!(told.fP.r === r + 1 && (up ? told.fP.c === card && !('iGC' in told.fP) : told.fP.c === -1 && told.fP.iGC === card))) {
      step(`round ${round}: the player's own 1802 says its card — c, or -1 and iGC when face down — and the round it was played in`, false,
        { card, up, r, fP: told.fP });
    }
    hands[id].delete(card);
    const played = { id, card, up, r };
    plays.push(played);
    trick.push(played);
    last = told;
    if (!told.tP || told.tP.r !== r) {
      // A trick over: its winner the card face up highest of its suit (the lead's), the leader of the next.
      const winning = trick.filter((t) => t.up && suit(t.card) === suit(trick[0].card)).sort((a, b) => byRank(a.card, b.card)).at(-1);
      if (r < 4) {
        trickWinners.push(winning);
        tricks[winning.id]++;
      }
      if (Array.isArray(told.iDTA)) shutOut = told.iDTA;
      if (told.tP && told.tP.uid !== winning.id) {
        step(`round ${round}: the trick's winner leads the next`, false, { winner: winning, tP: told.tP });
      }
      trick = [];
      if (!told.tP) break;
      r = told.tP.r;
    }
    turn = told.tP.uid;
    if (!ids.includes(turn)) throw new Error(`a 1802 named no seat to act: ${JSON.stringify(told)}`);

    // 5. Once three cards are played, a seat not in turn comes back.
    if (!resumed && plays.length >= 3) {
      resumed = true;
      const back = ids.find((o) => o !== turn && !shutOut.includes(o));
      seatOf[back].card.socket.close();
      await sleep(500);
      const page = await cardSocket(sessions[ids.indexOf(back)]);
      seatOf[back] = page;
      sockets.push([`${labelOf[back]}, back`, back, page]);
      starts.set(page, 0);
      const lr = page.info.lr;
      const at = page.card.frames.length;
      page.card.send([3, 'Simms', tableId, '', true]);
      const joined = await page.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
      const snapshot = (await page.card.next(cmd(SNAPSHOT), 15_000, at))?.[1];
      const own = snapshot?.ps?.find((x) => x.uid === back);
      // What each row's dCs shows: a trick's winning card and the highest card face up of the trick in play by its code, the rest -1.
      const inPlay = trick.filter((t) => t.up).sort((a, b) => byRank(a.card, b.card)).at(-1);
      const shown = (p) => (trickWinners.includes(p) || p === inPlay || p.r === 4 ? p.card : -1);
      const dealtRows = snapshot?.ps?.filter((x) => ids.includes(x.uid)) ?? [];
      counts.resumed++;
      step(`round ${round}: ${labelOf[back]}'s page back on a new socket: cmd 100 lr {gid:18, rid, pwd:""}; joined with true; 202 re:true gS 4 rmT, its own row pi true and cs its cards in hand, every row's dCs its cards played as the screen shows them, iTn on the row in turn alone, no other row with cs`,
        JSON.stringify(lr) === JSON.stringify({ gid: GID, rid: tableId, pwd: '' }) && joined?.[1] === true && joined[3] === tableId
          && snapshot?.re === true && snapshot.gS === 4 && Number.isInteger(snapshot.rmT) && snapshot.rmT >= 0 && own?.pi === true
          && same(own.cs, [...hands[back]]) && dealtRows.length === 3
          && dealtRows.every((x) => JSON.stringify(x.dCs) === JSON.stringify(plays.filter((p) => p.id === x.uid).map(shown))
            && (x.iTn === true) === (x.uid === turn) && ('cs' in x) === (x.uid === back)),
        { lr, re: snapshot?.re ?? null, gS: snapshot?.gS, rmT: snapshot?.rmT ?? null, rows: dealtRows.map((x) => ({ uid: x.uid, dCs: x.dCs, iTn: x.iTn ?? null, cs: x.cs?.length ?? null })),
          expected: ids.map((o) => ({ uid: o, dCs: plays.filter((p) => p.id === o).map(shown) })) });
    }
  }

  const ending = last.fP.r === 5 ? 'showdown' : 'last standing';
  step(`round ${round}: the round's last 1802 has no tP — after round 5's last card (fP.r 5), or after round 4 with one seat left (fP.r 4, iDTA the others)`,
    ending === 'showdown' || (last.fP.r === 4 && shutOut.length === 2 && ids.every((o) => shutOut.includes(o) === (tricks[o] === 0))), { fP: last.fP, iDTA: last.iDTA ?? null });
  const finish = (await seatOf[ownerId].card.next(cmd(FINISH), 30_000, starts.get(seatOf[ownerId]) ?? 0))?.[1];
  return { finish, ending };
}

// 6. A played round's 1801, priced by the rule sheet from what was dealt and played.
function checkPlayed(round, finish, ending, plays, stake, dealt) {
  const ids = Object.keys(dealt);
  const tricks = Object.fromEntries(ids.map((id) => [id, 0]));
  for (let r = 0; r < 4; r++) {
    const trick = plays.filter((p) => p.r === r);
    if (trick.length === 0) continue;
    tricks[trick.filter((t) => t.up && suit(t.card) === suit(trick[0].card)).sort((a, b) => byRank(a.card, b.card)).at(-1).id]++;
  }
  const shut = ids.filter((id) => tricks[id] === 0);
  // Shut out: 8 stakes, and 2 for every ace of the two cards it still held after round 4; otherwise (6 − its tricks) stakes.
  const heldAfterFour = (id) => dealt[id].filter((c) => !plays.some((p) => p.id === id && p.r < 4 && p.card === c));
  const price = (id) => (tricks[id] === 0 ? -(8 + 2 * heldAfterFour(id).filter((c) => face(c) === 1).length) * stake : -(6 - tricks[id]) * stake);
  const rows = [finish.fP, ...(finish.ps ?? [])];
  if (ending === 'showdown') {
    const showRound = plays.filter((p) => p.r === 4);
    const fifthWinner = showRound.filter((p) => suit(p.card) === suit(showRound[0].card)).sort((a, b) => byRank(a.card, b.card)).at(-1);
    const players = rows.filter((x) => !shut.includes(x.uid));
    const sixth = players.filter((x) => suit(x.c) === suit(finish.fP.c)).sort((a, b) => byRank(a.c, b.c)).at(-1);
    step(`round ${round}: the showdown's 1801 — fP the winner of round 5 with its sixth card, not again in ps; every row in round 6 its sixth card (c), every seat shut out lt 2 and no c; the winner the highest sixth card of fP's suit`,
      finish.fP.uid === fifthWinner.id && !finish.ps.some((x) => x.uid === finish.fP.uid)
        && players.every((x) => !('lt' in x) && same([x.c], heldAfterFour(x.uid).filter((c) => !showRound.some((p) => p.card === c))))
        && rows.filter((x) => shut.includes(x.uid)).every((x) => x.lt === 2 && !('c' in x)) && sixth.mX > 0,
      { fP: finish.fP, shut, tricks });
  } else {
    step(`round ${round}: the last standing's 1801 — fP the seat left, no c; every other row lt 2, no c`,
      !('c' in finish.fP) && tricks[finish.fP.uid] > 0 && finish.ps.length === 2 && finish.ps.every((x) => x.lt === 2 && !('c' in x) && shut.includes(x.uid))
        && finish.fP.mX > 0,
      { fP: finish.fP, shut, tricks });
  }
  step(`round ${round}: every loser paid what the rule sheet prices — (6 − its tricks) stakes, or 8 and 2 for each ace still held when shut out`,
    rows.filter((x) => x.mX < 0).every((x) => x.mX === price(x.uid)),
    { rows: rows.map((x) => ({ uid: x.uid, tricks: tricks[x.uid], mX: x.mX, priced: x.mX < 0 ? price(x.uid) : null })) });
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
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-cardswire gid ${cfg.gid} (${counts.rounds} rounds ${JSON.stringify(counts.endings)}, ${counts.moves} moves, ${counts.up} up, ${counts.down} down, ${counts.beats} beats, ${counts.resumed} pages back)`);
process.exit(ok ? 0 : 1);
