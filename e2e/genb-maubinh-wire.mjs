#!/usr/bin/env node
// A round of Mậu Binh 2004 (the client's gid 4 on the wire: rows, scoops and fouls priced by its help image, docs/cong/go88/HOP-DONG-MAU-BINH.md)
// at a gen B portal's card tables WITHOUT a browser: three players make, on the site e2e/genb-local.mjs makes (E2E_CARD_GID 4), the requests
// the gen B client makes, in its order, with the site's Origin:
//   1. each logs in and opens /ws/card; cmd 100 without lr
//   2. the lobby of gid 4: 311 (the stakes a new table may take, each one whose four-seat hold — 432 stakes — the balance covers), 307
//      (ri under gid 4, a pool, the highest stake 311 offered, Mu 4); the three join it, [3,"Simms",rid,""]: 202 gS 1 with every row As {},
//      pi false, a "" and nothing of the page's "new arranging"; 2004 in the books; 300 lists every stake under gid 4, the pool's row three
//      seated
//   3. a round: the three ready, 607 T 7000, 600 to each: its own thirteen cards, lpi of the three; the round 2004 in the books, holding
//      on the main accounts (money model 1)
//   4. the first lays its rows out (606), sends the page's "new arranging" (608) and its plugins 10 and 11: nobody is told anything, and
//      its socket still answers a 303. The second declares its dealt rows as a Mậu Binh — no Mậu Binh (L-M1, §7.2): to its socket alone
//      {cmd:1, c:600, mgs:"Báo Binh không thành công!"} then its own 603 iar false; nothing written. It is done (603): the others told; it
//      declares again: the words alone. It arranges again (604): everybody told iar false. The third lays its rows out, loses its socket,
//      logs in again and is sent back — cmd 100 lr {gid:4, rid, pwd:""}, 202 re true gS 4, its own row its rows as laid out, no other row
//      a card —; then the three are done
//   5. the 602, the same on every socket: a row of each of the three, its thirteen cards and three gr arrays of two cells, no hsc, dn
//      nor nbSCs; tp summing to 0; m its main balance on the ledger; the round moved each main account by its mX and the rake by what
//      they lost together; no frame before the 602 carried a card its socket may not see
//   6. the three leave
// Nothing prints a token, a password or an answer: they live in this process's variables alone.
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
};
if ([cfg.base, cfg.portal, cfg.profilePath, cfg.pg, cfg.artifacts, ...cfg.players.flat()].some((v) => !v) || cfg.gid !== 4) {
  console.error('genb-maubinh-wire.mjs is run by e2e/genb-local.mjs (E2E_PHASES=cardswire, E2E_CARD_GID 4)');
  process.exit(2);
}
const GID = 4;
const BOOK = 2004;
const POOLS_FROM = 2_000_000_000;
// 2004's hold at four seats: 144 stakes for each other seat dealt in (MauBinhRules.Settlement.MaximumLoss; SO-LUAT-NHOM-A.md §13.4).
const FOUR_SEAT_HOLD = 432;
// The commands of Mậu Binh's table (MauBinhWire; MauBinhController.ts) and of every table (TableWire).
const DEAL = 600;
const FINISH = 602;
const ARRANGED = 603;
const REARRANGE = 604;
const DECLARE = 605;
const UPDATE = 606;
const COUNTDOWN = 607;
const NEW_ARRANGING = 608;
const SNAPSHOT = 202;
const ERROR = 1;
const REFUSED = 'Báo Binh không thành công!';
const MAIN = 1; // player_main
const PLAYING = '1';
const SETTLED = '2';
const HOLD_PER_ROUND = '1';
// What the page's "new arranging" sends and the server never does (HOP-DONG-MAU-BINH.md §18, D4).
const NEVER_IN_SNAPSHOT = ['nArr', 'fPNArr', 'aCs', 'aiCs'];
const NEVER_IN_RESULT_ROW = ['hsc', 'dn', 'nbSCs'];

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
// Every row the card tables write on the ledger: what a refused declaration must not add to.
const cardLedgerRows = () => query(`SELECT count(*) || ':' || (SELECT count(*) FROM ledger.entry e JOIN ledger.transaction t ON t.id = e.transaction_id
  WHERE t.idempotency_key LIKE 'tx:card-%') FROM ledger.transaction WHERE idempotency_key LIKE 'tx:card-%'`);
const site = genbSite({ base: cfg.base, siteAddress: env.E2E_SITE_ADDRESS, query });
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
const room = (rid, body) => [5, 'Simms', rid, body];
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function until(test, what, timeoutMs = 15_000) {
  const deadline = Date.now() + timeoutMs;
  while (!test()) {
    if (Date.now() > deadline) throw new Error(`${what}: not within ${timeoutMs} ms`);
    await sleep(250);
  }
}
const same = (a, b) => Array.isArray(a) && Array.isArray(b) && a.length === b.length && a.every((c, i) => c === b[i]);
const sameSet = (a, b) => Array.isArray(a) && Array.isArray(b) && same([...a].sort((x, y) => x - y), [...b].sort((x, y) => x - y));
// The keys of a frame's body, a row's under "ps." (FrameAssert.Keys of the server's tests).
const keysOf = (body) => [...Object.keys(body), ...(body.ps ?? []).flatMap((r) => Object.keys(r ?? {}).map((k) => `ps.${k}`))];
// A hand that is a Mậu Binh whatever its rows (Natural.cs): thirteen ranks (Sảnh Rồng), six pairs (6 Đôi, 5 Đôi 1 Xám), thirteen of one
// colour (Đồng Hoa). Its dealt rows would be taken as declared: the run could not see the refusal with it. A card's code is
// (face − 1) × 4 + suit, suits 0 and 1 black (Games.MauBinh/Card.cs).
const naturalAnyway = (cs) => {
  const ranks = Object.values(cs.reduce((m, c) => ({ ...m, [c >> 2]: (m[c >> 2] ?? 0) + 1 }), {}));
  const black = cs.filter((c) => c % 4 < 2).length;
  return ranks.length === 13 || ranks.reduce((s, n) => s + Math.floor(n / 2), 0) >= 6 || black === 0 || black === 13;
};

const counts = { refused: 0, resumed: 0 };
// Every socket of the run: [label, uid, socket, where its frames of the round begin].
const sockets = [];
let record = {};

async function main() {
  const profile = await site.profileOf(cfg.profilePath);
  step('the profile names the card socket', typeof profile.server_vg.card_game.uri === 'string');
  const ids = cfg.players.map(([name]) => idOf(name));
  const coins = ids.map((id) => balanceOf(id, MAIN));
  const sessions = [];
  for (const [name, password] of cfg.players) sessions.push(await logIn(name, password));
  const connected = [];
  for (const session of sessions) connected.push(await cardSocket(session));
  ['first', 'second', 'third'].forEach((label, i) => sockets.push([label, ids[i], connected[i], 0]));
  step('three card sockets logged in: cmd 100 of each, its uid the player\'s, no lr', connected.every((c, i) => c.info.uid === ids[i] && c.info.lr === undefined));
  const [one, two] = connected;
  const seatOf = Object.fromEntries(ids.map((id, i) => [id, connected[i]]));

  // 2. The lobby of gid 4 and the three joins.
  let from = one.card.frames.length;
  one.card.send(lobby(311));
  const offered = (await one.card.next(cmd(311), 15_000, from))?.[1]?.b;
  step('311 (gid 4): the stakes a new table may take, each one whose four-seat hold (432 stakes) the balance covers',
    Array.isArray(offered) && offered.length > 0 && offered.every((s) => Number.isInteger(s) && s > 0 && FOUR_SEAT_HOLD * s <= Math.min(...coins)),
    { stakes: offered, coins });
  from = one.card.frames.length;
  one.card.send(lobby(307, { aid: 1, inc: false }));
  const ri = (await one.card.next(cmd(307), 15_000, from))?.[1]?.ri;
  step('307: ri under gid 4, a pool, the highest stake 311 offered, Mu 4', ri?.gid === GID && ri.rid >= POOLS_FROM && ri.b === Math.max(...offered) && ri.Mu === 4,
    { gid: ri?.gid, b: ri?.b, Mu: ri?.Mu });
  const stake = ri.b;
  const join = async (who) => {
    const at = who.card.frames.length;
    who.card.send([3, 'Simms', ri.rid, '']);
    const answer = await who.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
    const snapshot = (await who.card.next(cmd(SNAPSHOT), 15_000, at))?.[1];
    return { answer, snapshot };
  };
  const joins = [];
  for (const who of connected) joins.push(await join(who));
  const tableId = joins[0].answer?.[3];
  const rowOk = (row) => row.As && typeof row.As === 'object' && Object.keys(row.As).length === 0 && row.pi === false && row.a === '';
  step('three joins of the pool: [3,true,0,table,""] each, one table; 202 gS 1, every row As {}, pi false, a ""; no re, nothing of the "new arranging"',
    tableId > 0 && tableId < POOLS_FROM && joins.every((j) => j.answer?.[1] === true && j.answer[3] === tableId && j.snapshot?.gS === 1
      && j.snapshot.ps.every(rowOk) && !('re' in j.snapshot) && !keysOf(j.snapshot).some((k) => NEVER_IN_SNAPSHOT.includes(k.replace(/^ps\./, '')))),
    { table: tableId, rows: joins.at(-1).snapshot?.ps?.map((r) => ({ pi: r.pi, a: r.a, As: r.As })) ?? null });
  step('the table is 2004 in the books', query(`SELECT game_id FROM game.card_table WHERE id = ${tableId}`) === String(BOOK));
  from = one.card.frames.length;
  one.card.send(lobby(300));
  const listed = (await one.card.next(cmd(300), 15_000, from))?.[1]?.rs ?? [];
  const pool = listed.find((r) => r?.rid === ri.rid);
  step('300 (gid 4): a row of every stake, each under gid 4 (Mậu Binh lists them all); the pool\'s row three seated',
    listed.length > 0 && listed.every((r) => r?.gid === GID) && pool?.uC === 3 && pool.b === stake, { rows: listed.length, pool: pool ?? null });

  // 3. Ready, the countdown, the deal.
  await sleep(1_000);
  for (const s of sockets) s[3] = s[2].card.frames.length;
  const roundsBefore = Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`));
  for (const who of connected) who.card.send(room(tableId, { cmd: 5 }));
  const countdown = await one.card.next(cmd(COUNTDOWN), 15_000, sockets[0][3]);
  step('607 after the readies: T 7000', countdown?.[1]?.T === 7_000, { T: countdown?.[1]?.T });
  const deals = {};
  for (const [, id, who, start] of sockets) deals[id] = (await who.card.next(cmd(DEAL), 30_000, start))?.[1];
  const hands = Object.fromEntries(Object.entries(deals).map(([id, deal]) => [id, deal?.cs]));
  const lpi = deals[ids[0]]?.lpi;
  step('600 to each: its own thirteen cards, none of another\'s; lpi of the three',
    Object.values(deals).every((d) => d?.cs?.length === 13 && same(d.lpi, lpi) && Object.keys(d).length === 3)
      && new Set(Object.values(hands).flat()).size === 39 && ids.every((id) => lpi.includes(id)), { lpi });
  await until(() => Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`)) === roundsBefore + 1, 'the round\'s row');
  const roundId = query(`SELECT max(id) FROM game.card_round WHERE table_id = ${tableId}`);
  step('the round is 2004 in the books, its hold on the main accounts', query(`SELECT game_id || ':' || money_model FROM game.card_round WHERE id = ${roundId}`) === `${BOOK}:${HOLD_PER_ROUND}`);
  record = { round: roundId, table: tableId, stake, hands };
  const frameCounts = () => Object.fromEntries(sockets.map(([label, , s]) => [label, s.card.frames.filter((f) => !(Array.isArray(f) && [6, 7].includes(f[0]))).length]));
  const newsSince = (before, except) => sockets.flatMap(([label, , s]) => (label === except ? [] : s.card.frames.filter((f) => !(Array.isArray(f) && [6, 7].includes(f[0]))).slice(before[label])));

  // 4. The first: 606, 608 and the plugins 10 and 11 — nothing told; its socket still answers.
  let before = frameCounts();
  one.card.send(room(tableId, { cmd: UPDATE, cs: hands[ids[0]] }));
  const hand = hands[ids[0]];
  one.card.send(room(tableId, { cmd: NEW_ARRANGING, aCs: [...hand.slice(0, 5), ...Array(8).fill(-1)], aiCs: [...Array(5).fill(-1), ...hand.slice(5)] }));
  one.card.send([6, 'Simms', 'channelPlugin', { cmd: 10, nArr: true, fINArr: false, fPNArr: true, gid: GID }]);
  one.card.send([6, 'Simms', 'channelPlugin', { cmd: 11, gid: GID }]);
  await sleep(1_500);
  const quiet = newsSince(before);
  from = one.card.frames.length;
  one.card.send(lobby(303));
  const alive = await one.card.next(cmd(303), 5_000, from);
  step('606, 608 and the plugins 10 and 11 of the first: nothing told to any socket; its socket still answers a 303',
    quiet.length === 0 && Boolean(alive) && one.card.socket.readyState === WebSocket.OPEN, { told: quiet.slice(0, 3) });

  // The second declares its dealt rows: no Mậu Binh — refused, while it arranges, with the words and its 603 of arranging again.
  if (naturalAnyway(hands[ids[1]])) step('the second\'s hand is no Mậu Binh whatever its rows (else the run cannot see a refusal: run it again)', false);
  const label2 = 'second';
  const refusedNow = async (what) => {
    const at = frameCounts();
    const written = cardLedgerRows();
    const sent = two.card.frames.length;
    two.card.send(room(tableId, { cmd: DECLARE, cs: hands[ids[1]] }));
    await two.card.next(cmd(ERROR), 5_000, sent);
    await sleep(1_500);
    counts.refused++;
    const own = two.card.frames.filter((f) => !(Array.isArray(f) && [6, 7].includes(f[0]))).slice(at[label2]);
    return { own, others: newsSince(at, label2), written: cardLedgerRows() === written, status: query(`SELECT status FROM game.card_round WHERE id = ${roundId}`), what };
  };
  const words = (f) => cmd(ERROR)(f) && f[1].c === 600 && f[1].mgs === REFUSED && Object.keys(f[1]).length === 3;
  const arrangingAgain = (f) => cmd(ARRANGED)(f) && f[1].uid === ids[1] && f[1].iar === false && Object.keys(f[1]).length === 3;
  let refusal = await refusedNow('arranging');
  step('605 of the second while it arranges, no Mậu Binh: to its socket alone {cmd:1, c:600, mgs:"Báo Binh không thành công!"} then its 603 iar false; nothing written, the round still played',
    refusal.own.length === 2 && words(refusal.own[0]) && arrangingAgain(refusal.own[1]) && refusal.others.length === 0 && refusal.written && refusal.status === PLAYING,
    { own: refusal.own, others: refusal.others.length, status: refusal.status });

  // Done, then a declaration once done: the words alone.
  const done = (f) => cmd(ARRANGED)(f) && f[1].uid === ids[1] && f[1].iar === true;
  before = Object.fromEntries(sockets.map(([label, , s]) => [label, s.card.frames.length]));
  two.card.send(room(tableId, { cmd: ARRANGED, cs: hands[ids[1]] }));
  const toldDone = [];
  for (const [label, , s] of sockets) toldDone.push(await s.card.next(done, 5_000, before[label]));
  step('603 of the second: every socket told it is done', toldDone.every(Boolean));
  refusal = await refusedNow('done');
  step('605 of the second once done: the words alone, no 603 of arranging again; nobody else told, nothing written',
    refusal.own.length === 1 && words(refusal.own[0]) && refusal.others.length === 0 && refusal.written && refusal.status === PLAYING,
    { own: refusal.own, others: refusal.others.length });

  // Arranging again: everybody told.
  before = Object.fromEntries(sockets.map(([label, , s]) => [label, s.card.frames.length]));
  two.card.send(room(tableId, { cmd: REARRANGE }));
  const toldAgain = [];
  for (const [label, , s] of sockets) toldAgain.push(await s.card.next(arrangingAgain, 5_000, before[label]));
  step('604 of the second: every socket told 603 iar false of it', toldAgain.every(Boolean));

  // The third lays its rows out — its two first cards swapped — and loses its socket; it is sent back to its own rows and no other's.
  const third = ids[2];
  const laid = [...hands[third]];
  [laid[0], laid[1]] = [laid[1], laid[0]];
  seatOf[third].card.send(room(tableId, { cmd: UPDATE, cs: laid }));
  await sleep(1_000);
  seatOf[third].card.socket.close();
  await sleep(500);
  const page = await cardSocket(sessions[2]);
  seatOf[third] = page;
  sockets.push(['third, back', third, page, 0]);
  const lr = page.info.lr;
  const at = page.card.frames.length;
  page.card.send([3, 'Simms', tableId, '', true]);
  const answer = await page.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
  const back = (await page.card.next(cmd(SNAPSHOT), 15_000, at))?.[1];
  counts.resumed++;
  const ownRow = back?.ps?.find((r) => r.uid === third);
  const otherRows = back?.ps?.filter((r) => r.uid !== third) ?? [];
  step('the third back on a new socket while it arranges: cmd 100 lr {gid:4, rid, pwd:""}; joined with true; 202 re true gS 4, its own row its rows as laid out, no other row a card, nothing of the "new arranging"',
    JSON.stringify(lr) === JSON.stringify({ gid: GID, rid: tableId, pwd: '' }) && answer?.[1] === true && answer[3] === tableId
      && back?.re === true && back.gS === 4 && same(ownRow?.cs, laid) && otherRows.length === 2 && otherRows.every((r) => !('cs' in r) || same(r.cs, []))
      && !keysOf(back).some((k) => NEVER_IN_SNAPSHOT.includes(k.replace(/^ps\./, ''))),
    { lr, re: back?.re ?? null, gS: back?.gS, own: ownRow?.cs ?? null, others: otherRows.map((r) => r.cs ?? null) });

  // The three done: the 602.
  await sleep(1_000);
  two.card.send(room(tableId, { cmd: ARRANGED, cs: hands[ids[1]] }));
  one.card.send(room(tableId, { cmd: ARRANGED, cs: hands[ids[0]] }));
  await sleep(500);
  page.card.send(room(tableId, { cmd: ARRANGED, cs: laid }));
  const finishes = [];
  for (const [label, , s, start] of sockets.filter(([label]) => label !== 'third')) finishes.push([label, (await s.card.next(cmd(FINISH), 15_000, start))?.[1]]);
  const finish = finishes[0][1];
  step('the 602 after the three are done, the same on every socket', Boolean(finish) && finishes.every(([, f]) => JSON.stringify(f) === JSON.stringify(finish)),
    { sockets: finishes.map(([label, f]) => [label, Boolean(f)]) });

  // 5. The 602, on the ledger.
  await until(() => query(`SELECT status FROM game.card_round WHERE id = ${roundId}`) === SETTLED, 'the round settled');
  const rows = finish.ps ?? [];
  const resultOf = (id) => rows.find((r) => r?.uid === id);
  step('602: a row of each of the three, its thirteen cards and three gr arrays of two cells; no hsc, dn nor nbSCs; tp summing to 0',
    rows.length === 3 && ids.every((id) => resultOf(id) && sameSet(resultOf(id).cs, hands[id]))
      && rows.every((r) => Array.isArray(r.gr) && r.gr.length === 3 && r.gr.every((cells) => Array.isArray(cells) && cells.length === 2)
        && !NEVER_IN_RESULT_ROW.some((k) => k in r))
      && rows.reduce((s, r) => s + r.tp, 0) === 0,
    { rows: rows.map((r) => ({ uid: r.uid, tp: r.tp, mX: r.mX, rr: r.rr ?? null })) });
  const net = roundNet(query, roundId);
  const mainMoved = (id) => net.net.filter((a) => a.kind === 'player_main' && a.owner === id).reduce((s, a) => s + a.delta, 0);
  const stacks = net.net.filter((a) => a.kind === 'player_table_stack');
  const rake = net.net.filter((a) => a.kind === 'house_rake_pending').reduce((s, a) => s + a.delta, 0);
  step('each row: m its main balance on the ledger; the round moved each main account by its mX, no table stack, the rake by what they lost together',
    net.transactions === 2 && ids.every((id) => resultOf(id).m === balanceOf(id, MAIN) && mainMoved(id) === resultOf(id).mX)
      && stacks.length === 0 && rake >= 0 && rake === -rows.reduce((s, r) => s + r.mX, 0),
    { mX: rows.map((r) => r.mX), rake, transactions: net.transactions });
  step('each main balance its coins plus its mX', ids.every((id, i) => balanceOf(id, MAIN) === coins[i] + resultOf(id).mX));

  // No frame before the 602 carried a card its socket may not see.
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
        if (same(body.cs, hands[id])) cards++;
        else leaks.push({ socket: label, cmd: DEAL });
      } else if (body.cmd === SNAPSHOT) {
        for (const r of body.ps ?? []) {
          if (!('cs' in r) || same(r.cs, [])) continue;
          if (r.uid === id && body.re === true && sameSet(r.cs, hands[id])) cards++;
          else leaks.push({ socket: label, cmd: SNAPSHOT, row: r.uid });
        }
      } else if (JSON.stringify(body).includes('"cs"')) {
        leaks.push({ socket: label, cmd: body.cmd });
      }
    }
    saw.push(cards);
  }
  step('no frame before the 602 carried a card its socket may not see — 600, 202 and the rest, of every socket — and each saw its own',
    leaks.length === 0 && saw.every((n) => n > 0), { saw, leaks: leaks.slice(0, 5) });
  const errors = sockets.flatMap(([label, , s, start]) => s.card.frames.slice(start).filter(cmd(ERROR)).map((f) => ({ socket: label, mgs: f[1].mgs })));
  step('the two refused declarations are the only cmd 1 of the round', errors.length === 2 && errors.every((e) => e.socket === 'second' && e.mgs === REFUSED), { errors });

  // 6. The three leave.
  for (const id of ids) seatOf[id].card.send([4, 'Simms', tableId]);
  await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '0', 'the seats left', 60_000);
  step('the three left: no seat left at the table', true);
  for (const id of ids) seatOf[id].card.socket.close();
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
  JSON.stringify({ portal: cfg.portal, gid: cfg.gid, book: BOOK, client, ok, counts, record, steps, captured }));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-cardswire gid ${cfg.gid} (${counts.refused} declarations refused, ${counts.resumed} seat sent back)`);
process.exit(ok ? 0 : 1);
