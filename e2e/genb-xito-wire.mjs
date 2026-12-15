#!/usr/bin/env node
// Two rounds of Xì Tố 2007 (the client's gid 7 on the wire: no cap on a raise, betting from the third card, docs/cong/go88/HOP-DONG-XI-TO.md)
// at a gen B portal's card tables WITHOUT a browser (the card-table lane's Xì Tố package): three players make, on the site e2e/genb-local.mjs
// makes (E2E_CARD_GID 7), the requests the gen B client makes, in its order, with the site's Origin:
//   1. each logs in and opens /ws/card; cmd 100 without lr
//   2. the list of gid 7 (300; the gen B lobby has no 313): the row of the stake 100,000, a pool nobody sits in, mMBI 10 stakes and MMBI
//      100; the three join it buying a hundred stakes each with the join, [3,"Simms",rid,"",null,{m}]: 202 gS 1, every row a "" and no
//      cs, then the seat's 699 — on the ledger, once each; 2007 in the books
//   3. round 1: the three ready, 800 T 15000, 801 to each: its own two cards, lpi of the three. The first seat chooses the card to turn up;
//      the second loses its socket in the time to choose, logs in again and is sent back — 202 re 1 gS 4, its own row its two cards and
//      fc −1, no other row a card but cs [] —, then chooses; the third lets its time run out: the server turns its lower card up
//   4. 802 without tP, a row of each seat with the card it turned; then the 803 of the third card: fP {uid:""}, a row of each seat with
//      its two cards face up, pots [{id:1, m: the three antes}]
//   5. the third card's street: its opener raises one above the most it may — refused with cmd 1 "Mức tố không hợp lệ." to its socket
//      alone, no 803, nothing written, its turn kept (§11.4) —, then 21 stakes, above Sunwin's cap of twenty: taken; the two others
//      call. The fourth card's street: the seat in turn loses its socket, is sent back — 202 re 1, its own row its hole card first and fc
//      that card, the pots from 1 — and the three check, as they do on the fifth
//   6. the 804: fP the last check (pS 3), not repeated in ps; every row iw its mX above 0, rh 8 at the most, cs five cards with its hole
//      card first, m its table stack on the ledger and rM that and its main balance; the pots counted from 1; the round moved each stack by
//      its mX and the rake by what they lost together; no frame before the 804 carried another seat's hole card
//   7. round 2: every seat chooses; the opener raises all it may, the next seat calls, the last folds — nobody else can bet, the cards left
//      are dealt out in the 804: no seat is asked for a move after the fold, the two hands still in shown whole
//   8. the three leave, each main balance its coins less its buy-in and plus its stack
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
if ([cfg.base, cfg.portal, cfg.profilePath, cfg.pg, cfg.artifacts, ...cfg.players.flat()].some((v) => !v) || cfg.gid !== 7) {
  console.error('genb-xito-wire.mjs is run by e2e/genb-local.mjs (E2E_PHASES=cardswire, E2E_CARD_GID 7)');
  process.exit(2);
}
const GID = 7;
const BOOK = 2007;
const STAKE = 100_000;
const POOLS_FROM = 2_000_000_000;
// The commands of Xì Tố's table (XiToWire; AloneXitoMessageCode.ts) and of every table (TableWire).
const COUNTDOWN = 800;
const DEAL = 801;
const REVEALED = 802;
const TURN = 803;
const FINISH = 804;
const REVEAL = 805;
const RAISE = 808;
const CALL = 809;
const FOLD = 810;
const CHECK = 811;
const BUY_IN = 699;
const SNAPSHOT = 202;
const ERROR = 1;
const BAD_RAISE = 'Mức tố không hợp lệ.';
const STACK = 3; // player_table_stack
const MAIN = 1; // player_main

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
// Every row the card tables write on the ledger: what a refused move must not add to.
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
const potsFromOne = (pots) => Array.isArray(pots) && pots.length >= 1 && pots.every((p, i) => p.id === i + 1 && p.m > 0);
// Xì Tố's cards rank 7 lowest, then 8 … K, the ace highest; the suit second, ♠ > ♥ > ♦ > ♣ (Games.XiTo Card.CompareTo). A code is
// (face − 1) × 4 + suit, ♠ 0 ♣ 1 ♦ 2 ♥ 3.
const SUIT_ORDER = [3, 0, 1, 2];
const strength = (code) => { const face = Math.floor(code / 4) + 1; return (face === 1 ? 14 : face) * 4 + SUIT_ORDER[code % 4]; };
const lower = (a, b) => (strength(a) < strength(b) ? a : b);

const counts = { moves: 0, refused: 0, streets: 0, resumed: 0, machineTurned: false, runOut: false };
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
  // The socket each player's page has now: a page that comes back replaces it. The third player's page never does: the play is read
  // from its socket, as everybody is told it.
  const seatOf = Object.fromEntries(ids.map((id, i) => [id, connected[i]]));
  const one = () => seatOf[ids[0]];
  const watch = connected[2];

  // 2. The list of gid 7, its row of the stake, and the three joins that buy a hundred stakes each.
  let from = one().card.frames.length;
  one().card.send(lobby(300));
  const rows = (await one().card.next(cmd(300), 15_000, from))?.[1]?.rs ?? [];
  const row = rows.find((r) => r.b === STAKE);
  step('300 (gid 7): the row of the stake 100,000, a pool nobody sits in, mMBI 10 stakes and MMBI 100',
    row?.gid === GID && row.rid >= POOLS_FROM && row.uC === 0 && row.mMBI === 10 * STAKE && row.MMBI === 100 * STAKE, { row: row ?? null, rows: rows.length });
  const buy = 100 * STAKE;
  step('the three can buy a hundred stakes', coins.every((c) => c >= buy), { coins });
  const joinBuying = async (who, uid) => {
    const at = who.card.frames.length;
    who.card.send([3, 'Simms', row.rid, '', null, { m: buy }]);
    const answer = await who.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
    const snapshot = (await who.card.next(cmd(SNAPSHOT), 15_000, at))?.[1];
    const bought = await who.card.next((f) => cmd(BUY_IN)(f) && f[1].uid === uid, 15_000, at);
    return { answer, snapshot, bought: bought?.[1] };
  };
  const buyIns = () => Number(query('SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE \'tx:card-buyin:%\''));
  const buyInsBefore = buyIns();
  const joins = [];
  for (const [i, who] of connected.entries()) joins.push(await joinBuying(who, ids[i]));
  const tableId = joins[0].answer?.[3];
  step('three joins of the pool with chips: [3,true,0,table,""] each, one table; 202 gS 1, every row a "" and no cs; mMBI 10 stakes, MMBI 100',
    tableId > 0 && tableId < POOLS_FROM && joins.every((j) => j.answer?.[1] === true && j.answer[3] === tableId && j.snapshot?.gS === 1
      && j.snapshot.ps.every((r) => r.a === '' && !('cs' in r)) && j.snapshot.mMBI === 10 * STAKE && j.snapshot.MMBI === 100 * STAKE && !('re' in j.snapshot)),
    { table: tableId, rows: joins.at(-1).snapshot?.ps?.map((r) => ({ a: r.a, cs: r.cs ?? null })) ?? null });
  step('each seat\'s 699 told its chips, once on the ledger each; the table is 2007 in the books',
    joins.every((j) => j.bought?.m === buy) && buyIns() === buyInsBefore + 3 && query(`SELECT game_id FROM game.card_table WHERE id = ${tableId}`) === String(BOOK)
      && ids.every((id, i) => balanceOf(id, STACK) === buy && balanceOf(id, MAIN) === coins[i] - buy));

  // Ready, the countdown, the deal of a round: each seat's two cards, and the round's id.
  const deal = async (round) => {
    for (const s of sockets) s[3] = s[2].card.frames.length;
    const starts = Object.fromEntries(ids.map((id) => [id, seatOf[id].card.frames.length]));
    const roundsBefore = Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`));
    for (const id of ids) seatOf[id].card.send(room(tableId, { cmd: 5 }));
    const countdown = await watch.card.next(cmd(COUNTDOWN), 15_000, starts[ids[2]]);
    step(`round ${round}: 800 after the readies, T 15000`, countdown?.[1]?.T === 15_000, { T: countdown?.[1]?.T });
    const deals = {};
    for (const id of ids) deals[id] = (await seatOf[id].card.next(cmd(DEAL), 30_000, starts[id]))?.[1];
    const lpi = deals[ids[0]]?.lpi;
    step(`round ${round}: 801 to each, its own two cards, none of another's; lpi of the three`,
      Object.values(deals).every((d) => d?.cs?.length === 2 && same(d.lpi, lpi) && Object.keys(d).length === 3)
        && new Set(Object.values(deals).flatMap((d) => d.cs)).size === 6 && ids.every((id) => lpi.includes(id)), { lpi });
    await until(() => Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`)) === roundsBefore + 1, 'the round\'s row');
    const roundId = query(`SELECT max(id) FROM game.card_round WHERE table_id = ${tableId}`);
    step(`round ${round}: 2007 in the books, of the table stack`, query(`SELECT game_id || ':' || money_model FROM game.card_round WHERE id = ${roundId}`) === `${BOOK}:2`);
    return { dealt: Object.fromEntries(Object.entries(deals).map(([id, d]) => [id, d.cs])), lpi, roundId, start: starts[ids[2]] };
  };
  // A page back: its socket closed, a new one logged in, joined again with true; the 202 it is sent.
  const comeBack = async (id, label) => {
    seatOf[id].card.socket.close();
    await sleep(500);
    const page = await cardSocket(sessions[ids.indexOf(id)]);
    seatOf[id] = page;
    sockets.push([`${label}, back`, id, page, 0]);
    const lr = page.info.lr;
    const at = page.card.frames.length;
    page.card.send([3, 'Simms', tableId, '', true]);
    const answer = await page.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
    const back = (await page.card.next(cmd(SNAPSHOT), 15_000, at))?.[1];
    counts.resumed++;
    return { lr, answer, back };
  };

  // 3. Round 1.
  await sleep(1_000);
  const first = await deal(1);
  const chosen = {};
  // The first seat chooses at once; the second comes back in the time to choose, then chooses; the third's time runs out.
  chosen[ids[0]] = first.dealt[ids[0]][1];
  seatOf[ids[0]].card.send(room(tableId, { cmd: REVEAL, cs: chosen[ids[0]] }));
  {
    const { lr, answer, back } = await comeBack(ids[1], 'second');
    const own = back?.ps?.find((r) => r.uid === ids[1]);
    const others = back?.ps?.filter((r) => r.uid !== ids[1]) ?? [];
    step('the second\'s page back on a new socket in the time to choose: cmd 100 lr {gid:7, rid, pwd:""}; joined with true; 202 re 1 gS 4, its own row its two cards and fc −1, every other row cs []',
      JSON.stringify(lr) === JSON.stringify({ gid: GID, rid: tableId, pwd: '' }) && answer?.[1] === true && answer[3] === tableId
        && back?.re === 1 && back.gS === 4 && same(own?.cs, first.dealt[ids[1]]) && own?.fc === -1 && others.length === 2 && others.every((r) => same(r.cs, []) && !('fc' in r)),
      { lr, re: back?.re ?? null, gS: back?.gS, own: own ? { cs: own.cs, fc: own.fc } : null, others: others.map((r) => ({ cs: r.cs, fc: r.fc ?? null })) });
  }
  chosen[ids[1]] = first.dealt[ids[1]][0];
  seatOf[ids[1]].card.send(room(tableId, { cmd: REVEAL, cs: chosen[ids[1]] }));
  chosen[ids[2]] = lower(...first.dealt[ids[2]]);
  counts.machineTurned = true;

  // 4. The cards turned: 802 with no tP, then the third card.
  const turned = (await watch.card.next(cmd(REVEALED), 20_000, first.start))?.[1];
  step('802 once the third seat\'s time ran out: no tP, a row of each seat with the card it turned — the machine\'s the third seat\'s lower card',
    turned && !('tP' in turned) && turned.ps?.length === 3 && ids.every((id) => turned.ps.find((r) => r.uid === id)?.cs === chosen[id]), { frame: turned ?? null });
  const third = await watch.card.next((f) => cmd(TURN)(f) && Array.isArray(f[1].ps), 10_000, first.start);
  const opened = third?.[1];
  step('the 803 of the third card: fP {uid:""}, a row of each seat with two cards face up — the one it turned first —, no bet, its chips less the ante; mb 0; pots [{id:1, m: three antes}]',
    JSON.stringify(opened?.fP) === '{"uid":""}' && opened.ps.length === 3 && opened.mb === 0 && JSON.stringify(opened.pots) === JSON.stringify([{ id: 1, m: 3 * STAKE }])
      && ids.every((id) => { const r = opened.ps.find((p) => p.uid === id); return r?.cs?.length === 2 && r.cs[0] === chosen[id] && r.cb === 0 && r.m === buy - STAKE; })
      && ids.includes(opened.tP?.uid), { fP: opened?.fP ?? null, pots: opened?.pots ?? null, tP: opened?.tP ?? null });
  const roundId = first.roundId;
  record = { round: roundId, table: tableId, stake: STAKE, dealt: first.dealt, chosen };

  // 5. The streets, read from the watching socket's frames of the round: every 803 as everybody is told it.
  const play = async (start, decide, until804Ms = 240_000) => {
    let seen = start - 1;
    let turnFrame = null;
    let acted = null;
    const deadline = Date.now() + until804Ms;
    while (Date.now() < deadline) {
      const frames = watch.card.frames;
      if (seen + 1 < frames.length) {
        seen++;
        const frame = frames[seen];
        if (cmd(TURN)(frame) && typeof frame[1].tP?.uid === 'string') {
          turnFrame = frame[1];
          if (Array.isArray(frame[1].ps)) counts.streets++;
        } else if (cmd(FINISH)(frame)) {
          return frame[1];
        }
        continue;
      }
      if (turnFrame && acted !== turnFrame) {
        acted = turnFrame;
        await decide(turnFrame);
        continue;
      }
      await sleep(100);
    }
    throw new Error('no 804 within the round\'s time');
  };
  const bets = (frame) => Object.fromEntries((frame.ps ?? []).map((r) => [r.uid, r.cb]));
  let raised = false;
  let backMidStreet = false;
  let streetBets = {};
  let lastCheck = null;
  let upCards = 0;
  const finish = await play(first.start, async (frame) => {
    if (Array.isArray(frame.ps)) {
      streetBets = bets(frame);
      upCards = frame.ps[0].cs.length;
    }
    if (frame.fP?.uid) streetBets[frame.fP.uid] = frame.fP.cb;
    const turn = frame.tP.uid;
    const toCall = frame.mb - (streetBets[turn] ?? 0);
    if (upCards === 3 && !backMidStreet && turn !== ids[2]) {
      // The fourth card's street: the first seat in turn whose page is not the watching one comes back.
      backMidStreet = true;
      const label = sockets.find(([, id]) => id === turn)[0];
      const { answer, back } = await comeBack(turn, label);
      const own = back?.ps?.find((r) => r.uid === turn);
      const others = back?.ps?.filter((r) => r.uid !== turn) ?? [];
      const hole = first.dealt[turn].find((c) => c !== chosen[turn]);
      step('the seat in turn on the fourth card\'s street back on a new socket: 202 re 1 gS 4, its own row its hole card first and fc that card, every other row its cards face up and no fc, the pots from 1',
        answer?.[1] === true && back?.re === 1 && back.gS === 4 && own?.fc === hole && own.cs?.[0] === hole && own.cs.length === 4
          && others.every((r) => r.cs?.length === 3 && !('fc' in r)) && potsFromOne(back.pots), { own: own ? { cs: own.cs, fc: own.fc } : null, pots: back?.pots ?? null });
    }
    const who = seatOf[turn];
    if (!raised && Array.isArray(frame.ps) && frame.ps[0].cs.length === 2) {
      // The third card's street, its opener: one above the most it may raise, then 21 stakes.
      raised = true;
      const mine = frame.ps.find((r) => r.uid === turn).m;
      const most = Math.min(mine, Math.max(...frame.ps.filter((r) => r.uid !== turn).map((r) => r.m)));
      counts.refused++;
      const label = sockets.find(([, id, s]) => id === turn && s === who)[0];
      const before = Object.fromEntries(sockets.map(([l, , s]) => [l, s.card.frames.length]));
      const written = cardLedgerRows();
      who.card.send(room(tableId, { cmd: RAISE, b: most + 1 }));
      const refusal = await who.card.next(cmd(ERROR), 5_000, before[label]);
      await sleep(1_500);
      // An answer to the raise: an 803 whose fP is that seat, or an 804 — not the 803 that opened the street, which may reach another
      // socket after the watching one.
      const news = sockets.flatMap(([l, , s]) => s.card.frames.slice(before[l])
        .filter((f) => (cmd(TURN)(f) && f[1].fP?.uid === turn) || cmd(FINISH)(f) || (l !== label && cmd(ERROR)(f))));
      step('a raise one above the most the seat may raise: one cmd 1 "Mức tố không hợp lệ." to its socket alone, no 803 nor 804, nothing written, the turn kept',
        refusal?.[1]?.mgs === BAD_RAISE && who.card.frames.slice(before[label]).filter(cmd(ERROR)).length === 1 && news.length === 0
          && cardLedgerRows() === written && query(`SELECT status FROM game.card_round WHERE id = ${roundId}`) === '1', { most, news: news.length });
      const at = watch.card.frames.length;
      who.card.send(room(tableId, { cmd: RAISE, b: 21 * STAKE }));
      const taken = (await watch.card.next((f) => cmd(TURN)(f) && f[1].fP?.uid === turn, 10_000, at))?.[1];
      step('then 21 stakes, above Sunwin\'s cap of twenty: taken — 803 fP pS 4, cb 21 stakes', taken?.fP?.pS === 4 && taken.fP.cb === 21 * STAKE && taken.mb === 21 * STAKE,
        { fP: taken?.fP ?? null });
      counts.moves++;
      return;
    }
    who.card.send(room(tableId, { cmd: toCall > 0 ? CALL : CHECK }));
    if (toCall === 0) lastCheck = turn;
    counts.moves++;
  });

  // 6. The 804, on the ledger.
  await until(() => query(`SELECT status FROM game.card_round WHERE id = ${roundId}`) === '2', 'round 1 settled');
  const results = [finish.fP, ...(finish.ps ?? [])];
  const resultOf = (id) => results.find((r) => r?.uid === id);
  step('round 1 ran three betting streets; 804: fP the last check (pS 3), not repeated in ps; a row of each of the three',
    counts.streets === 3 && finish.fP?.uid === lastCheck && finish.fP?.pS === 3 && !finish.ps.some((r) => r.uid === finish.fP.uid) && results.length === 3 && ids.every((id) => resultOf(id)),
    { streets: counts.streets, fP: finish.fP });
  step('804\'s pots count from 1, each to a seat of the round', potsFromOne(finish.pots) && finish.pots.every((p) => first.lpi.includes(p.uid)), { pots: finish.pots });
  const holes = Object.fromEntries(ids.map((id) => [id, resultOf(id).cs?.[0]]));
  const net = roundNet(query, roundId).net;
  const stackMoved = (id) => net.filter((a) => a.kind === 'player_table_stack' && a.owner === id).reduce((s, a) => s + a.delta, 0);
  const rake = net.filter((a) => a.kind === 'house_rake_pending').reduce((s, a) => s + a.delta, 0);
  step('each row: iw its mX above 0, rh 8 at the most, cs five cards with its hole card first, m its table stack on the ledger and rM that and its main balance; the round moved each stack by its mX, the rake by what they lost together',
    ids.every((id) => {
      const r = resultOf(id);
      return r.iw === (r.mX > 0) && Number.isInteger(r.rh) && r.rh >= 0 && r.rh <= 8 && r.cs?.length === 5 && first.dealt[id].includes(r.cs[0]) && r.cs[0] !== chosen[id]
        && r.m === balanceOf(id, STACK) && r.rM === r.m + balanceOf(id, MAIN) && stackMoved(id) === r.mX;
    }) && rake > 0 && rake === -results.reduce((s, r) => s + r.mX, 0),
    { rows: results.map((r) => ({ uid: r.uid, mX: r.mX, iw: r.iw, rh: r.rh, m: r.m })), rake });

  // No frame before the 804 carried another seat's hole card, on any socket — 801, 202, 200, 802, 803 and the rest.
  const holeLeaks = (hidden) => {
    const leaks = [];
    const saw = [];
    for (const [label, id, who, start] of sockets) {
      const frames = who.card.frames.slice(start);
      const end = frames.findIndex(cmd(FINISH));
      const others = ids.filter((o) => o !== id).map((o) => hidden[o]);
      let cards = 0;
      const walk = (node, at) => {
        if (Array.isArray(node)) { node.forEach((n) => walk(n, at)); return; }
        if (!node || typeof node !== 'object') return;
        for (const [key, value] of Object.entries(node)) {
          const codes = (key === 'cs' || key === 'fc') ? [value].flat().filter(Number.isInteger) : [];
          cards += codes.length;
          for (const c of codes) if (others.includes(c)) leaks.push({ socket: label, cmd: at, card: c });
          if (key !== 'cs' && key !== 'fc') walk(value, at);
        }
      };
      for (const frame of frames.slice(0, end < 0 ? undefined : end)) {
        if (Array.isArray(frame) && frame[0] === 5 && typeof frame[1] === 'object') walk(frame[1], frame[1].cmd);
      }
      saw.push(cards);
    }
    return { leaks, saw };
  };
  {
    const { leaks, saw } = holeLeaks(holes);
    step('round 1: no frame before the 804 carried another seat\'s hole card, on every socket; each saw cards', leaks.length === 0 && saw.every((n) => n > 0), { saw, leaks: leaks.slice(0, 5) });
  }

  // 7. Round 2, after the result phase: the opener raises all it may, the next seat calls, the last folds — the cards left are dealt out.
  await sleep(9_000);
  const second = await deal(2);
  const chosen2 = {};
  for (const id of ids) {
    chosen2[id] = second.dealt[id][0];
    seatOf[id].card.send(room(tableId, { cmd: REVEAL, cs: chosen2[id] }));
  }
  const order = [];
  let folded = null;
  let askedAfterFold = 0;
  const finish2 = await play(second.start, async (frame) => {
    const turn = frame.tP.uid;
    if (folded) { askedAfterFold++; return; }
    const who = seatOf[turn];
    if (order.length === 0) {
      const mine = frame.ps.find((r) => r.uid === turn).m;
      const most = Math.min(mine, Math.max(...frame.ps.filter((r) => r.uid !== turn).map((r) => r.m)));
      who.card.send(room(tableId, { cmd: RAISE, b: most }));
    } else if (order.length === 1) {
      who.card.send(room(tableId, { cmd: CALL }));
    } else {
      who.card.send(room(tableId, { cmd: FOLD }));
      folded = turn;
    }
    order.push(turn);
    counts.moves++;
  });
  await until(() => query(`SELECT status FROM game.card_round WHERE id = ${second.roundId}`) === '2', 'round 2 settled');
  const results2 = [finish2.fP, ...(finish2.ps ?? [])];
  const still = order.slice(0, 2);
  counts.runOut = askedAfterFold === 0 && Boolean(folded);
  step('round 2: all in, a call, a fold — no seat asked for a move after the fold; the 804\'s fP the fold; the two hands still in shown whole, five cards each; the pots from 1 to them',
    counts.runOut && finish2.fP?.uid === folded && finish2.fP?.pS === 1 && still.every((id) => results2.find((r) => r.uid === id)?.cs?.length === 5)
      && potsFromOne(finish2.pots) && finish2.pots.every((p) => still.includes(p.uid)), { order, fP: finish2.fP, pots: finish2.pots });
  const net2 = roundNet(query, second.roundId).net;
  step('round 2: each row iw its mX above 0, m its table stack on the ledger; the round moved each stack by its mX',
    ids.every((id) => {
      const r = results2.find((x) => x.uid === id);
      return r && r.iw === (r.mX > 0) && r.m === balanceOf(id, STACK)
        && net2.filter((a) => a.kind === 'player_table_stack' && a.owner === id).reduce((s, a) => s + a.delta, 0) === r.mX;
    }), { rows: results2.map((r) => ({ uid: r.uid, mX: r.mX, iw: r.iw, m: r.m })) });

  // 8. The three leave: each sitting's chips go back to its main balance.
  await sleep(9_000);
  const stacks = Object.fromEntries(ids.map((id) => [id, balanceOf(id, STACK)]));
  for (const id of ids) seatOf[id].card.send([4, 'Simms', tableId]);
  await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '0', 'the seats left', 30_000);
  await until(() => ids.every((id) => balanceOf(id, STACK) === 0), 'the stacks cashed out', 30_000);
  step('the three left: each main balance its coins less its buy-in and plus its stack, no stack left',
    ids.every((id, i) => balanceOf(id, MAIN) === coins[i] - buy + stacks[id]), { stacks });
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
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-cardswire gid ${cfg.gid} (${counts.moves} moves, ${counts.streets} streets, ${counts.refused} raise refused, ${counts.resumed} pages back, run out ${counts.runOut})`);
process.exit(ok ? 0 : 1);
