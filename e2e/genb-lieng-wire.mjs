#!/usr/bin/env node
// A round of Liêng 2005 (the client's gid 5 on the wire: Sunwin's rules with three full betting rounds, docs/cong/go88/HOP-DONG-LIENG.md) at
// a gen B portal's card tables WITHOUT a browser (the card-table lane's Liêng package): three players make, on the site e2e/genb-local.mjs
// makes (E2E_CARD_GID 5), the requests the gen B client makes, in its order, with the site's Origin:
//   1. each logs in and opens /ws/card; cmd 100 without lr
//   2. the lobby of gid 5: 311 (the stakes a new table may take), 307 (ri under gid 5, a pool, the highest stake 311 offered); the three join
//      it buying ten stakes each with the join, [3,"Simms",rid,"",null,{m}] (GamePlayManager.ts:378-386): 202 gS 1 with every row pi false,
//      a "" and cs [] (LiengController.ts:449 reads its own row's cs unchecked), then the seat's 699 — on the ledger, once each; 2005 in the books
//   3. a round: the three ready, 708 T 15000, 700 to each: its own three cards, lpi of the three, ps a row {uid, pi:true} of each (:629)
//   4. after the squeeze a 701 without fP opens the betting; each seat plays as a page whose automatic box is on: every call, check and
//      fold goes TWICE in one go (§10.1). Betting round 1: three checks. Round 2: its opener raises the stake — after one above the most it
//      may raise and −1, each one cmd 1 "Mức tố không hợp lệ." to its socket alone, no 701, nothing written, its turn kept (§11.5) — and the
//      two others call. Round 3: three checks. No socket is ever told "Chưa tới lượt của bạn." (R1): one 701 per move, no other cmd 1
//   5. the 702 after the last check: fP that check, every row iw its mX above 0, cs its own three cards, m its table stack on the ledger and
//      rM that and its main balance, the pots counted from 0; the round moved each stack by its mX and the rake by what they lost together;
//      no bare 701 (a round with a move); no frame before the 702 carried a card its socket may not see
//   6. the three leave, each main balance its coins less its buy-in and plus its stack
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
if ([cfg.base, cfg.portal, cfg.profilePath, cfg.pg, cfg.artifacts, ...cfg.players.flat()].some((v) => !v) || cfg.gid !== 5) {
  console.error('genb-lieng-wire.mjs is run by e2e/genb-local.mjs (E2E_PHASES=cardswire, E2E_CARD_GID 5)');
  process.exit(2);
}
const GID = 5;
const BOOK = 2005;
const POOLS_FROM = 2_000_000_000;
// The commands of Liêng's table (LiengWire; LiengController.ts) and of every table (TableWire).
const DEAL = 700;
const TURN = 701;
const FINISH = 702;
const COUNTDOWN = 708;
const RAISE = 704;
const CALL = 705;
const CHECK = 710;
const BUY_IN = 699;
const SNAPSHOT = 202;
const ERROR = 1;
const BAD_RAISE = 'Mức tố không hợp lệ.';
const STACK = 3; // player_table_stack
const MAIN = 1; // player_main
const BARE = '[5,{"cmd":701}]';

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
const text = (frame) => JSON.stringify(frame);

const counts = { moves: 0, copies: 0, turns: 0, refused: 0, bettingRounds: 1 };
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
  const [one] = connected;
  const seatOf = Object.fromEntries(ids.map((id, i) => [id, connected[i]]));

  // 2. The lobby of gid 5, and the three joins that buy ten stakes each.
  let from = one.card.frames.length;
  one.card.send(lobby(311));
  const offered = (await one.card.next(cmd(311), 15_000, from))?.[1]?.b;
  step('311 (gid 5): the stakes a new table may take, each one whose least buy-in (10 stakes) the balance covers',
    Array.isArray(offered) && offered.length > 0 && offered.every((s) => Number.isInteger(s) && s > 0 && 10 * s <= Math.min(...coins)), { stakes: offered, coins });
  from = one.card.frames.length;
  one.card.send(lobby(307, { aid: 1, inc: false }));
  const ri = (await one.card.next(cmd(307), 15_000, from))?.[1]?.ri;
  step('307: ri under gid 5, a pool, the highest stake 311 offered', ri?.gid === GID && ri.rid >= POOLS_FROM && ri.b === Math.max(...offered),
    { gid: ri?.gid, b: ri?.b, Mu: ri?.Mu });
  const stake = ri.b;
  const buy = 10 * stake;
  const joinBuying = async (who, uid) => {
    const at = who.card.frames.length;
    who.card.send([3, 'Simms', ri.rid, '', null, { m: buy }]);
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
  const rowOk = (row) => row.As && typeof row.As === 'object' && row.pi === false && row.a === '' && same(row.cs, []);
  step('three joins of the pool with chips: [3,true,0,table,""] each, one table; 202 gS 1, every row As, pi false, a "", cs []; mMBI 10 stakes, MMBI 100',
    tableId > 0 && tableId < POOLS_FROM && joins.every((j) => j.answer?.[1] === true && j.answer[3] === tableId && j.snapshot?.gS === 1
      && j.snapshot.ps.every(rowOk) && j.snapshot.mMBI === 10 * stake && j.snapshot.MMBI === 100 * stake && !('re' in j.snapshot)),
    { table: tableId, rows: joins.at(-1).snapshot?.ps?.map((r) => ({ pi: r.pi, a: r.a, cs: r.cs })) ?? null });
  step('each seat\'s 699 told its chips, once on the ledger each; the table is 2005 in the books',
    joins.every((j) => j.bought?.m === buy) && buyIns() === buyInsBefore + 3 && query(`SELECT game_id FROM game.card_table WHERE id = ${tableId}`) === String(BOOK)
      && ids.every((id, i) => balanceOf(id, STACK) === buy && balanceOf(id, MAIN) === coins[i] - buy));

  // 3. Ready, the countdown, the deal.
  await sleep(1_000);
  for (const s of sockets) s[3] = s[2].card.frames.length;
  const roundsBefore = Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`));
  for (const who of connected) who.card.send(room(tableId, { cmd: 5 }));
  const countdown = await one.card.next(cmd(COUNTDOWN), 15_000, sockets[0][3]);
  step('708 after the readies: T 15000', countdown?.[1]?.T === 15_000, { T: countdown?.[1]?.T });
  const deals = {};
  for (const [, id, who, start] of sockets) deals[id] = (await who.card.next(cmd(DEAL), 30_000, start))?.[1];
  const hands = Object.fromEntries(Object.entries(deals).map(([id, deal]) => [id, deal?.cs]));
  const lpi = deals[ids[0]]?.lpi;
  step('700 to each: its own three cards, none of another\'s; lpi of the three; ps a row {uid, pi:true} of each seat of lpi, in its order, nothing else',
    Object.values(deals).every((d) => d?.cs?.length === 3 && same(d.lpi, lpi) && Array.isArray(d.ps) && d.ps.length === lpi.length
      && d.ps.every((r, i) => r.uid === lpi[i] && r.pi === true && Object.keys(r).length === 2))
      && new Set(Object.values(hands).flat()).size === 9 && ids.every((id) => lpi.includes(id)),
    { lpi, ps: deals[ids[0]]?.ps });
  await until(() => Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`)) === roundsBefore + 1, 'the round\'s row');
  const roundId = query(`SELECT max(id) FROM game.card_round WHERE table_id = ${tableId}`);
  step('the round is 2005 in the books, of the table stack', query(`SELECT game_id || ':' || money_model FROM game.card_round WHERE id = ${roundId}`) === `${BOOK}:2`);
  record = { round: roundId, table: tableId, stake, hands };

  // 4. The squeeze, then the play, read from the first socket: every 701 as everybody is told it.
  const opening = await one.card.next((f) => cmd(TURN)(f) && !('fP' in f[1]), 30_000, sockets[0][3]);
  step('the squeeze over: a 701 without fP names who bets first', typeof opening?.[1]?.tP?.uid === 'string' && lpi.includes(opening[1].tP.uid),
    { frame: opening?.[1] ?? null });
  const bets = Object.fromEntries(ids.map((id) => [id, stake]));
  let maxBet = stake;
  let turn = opening[1].tP.uid;
  let opener = turn;
  let seen = one.card.frames.indexOf(opening) + 1;
  let turnFrame = seen - 1;
  let acted = -1;
  let finish = null;
  let actedThisRound = 0;
  const deadline = Date.now() + 240_000;
  while (!finish && Date.now() < deadline) {
    const frame = one.card.frames[seen];
    if (frame) {
      seen++;
      if (cmd(TURN)(frame)) {
        const body = frame[1];
        counts.turns++;
        if (!(typeof body.fP?.uid === 'string' && lpi.includes(body.fP.uid) && typeof body.tP?.uid === 'string' && lpi.includes(body.tP.uid) && Number.isInteger(body.mb))) {
          step('a 701 after a move names the move\'s seat (fP) and the seat to act (tP), with mb', false, { frame: body });
        }
        bets[body.fP.uid] = body.fP.cb;
        maxBet = body.mb;
        turn = body.tP.uid;
        turnFrame = seen - 1;
        actedThisRound++;
        // A betting round closes when every seat has acted in it and has the table's bet: the 701 that closes it opens the next.
        if (actedThisRound >= 3 && ids.every((id) => bets[id] === maxBet) && turn === opener) {
          counts.bettingRounds++;
          actedThisRound = 0;
        }
      } else if (cmd(FINISH)(frame)) {
        finish = frame[1];
        break;
      }
      continue;
    }

    if (turn && acted !== turnFrame) {
      acted = turnFrame;
      const who = seatOf[turn];
      const toCall = maxBet - bets[turn];
      if (counts.bettingRounds === 2 && turn === opener && actedThisRound === 0 && counts.refused === 0) {
        // §11.5: one above the most the seat may raise, then −1: each refused to its socket alone, nothing written, the turn kept.
        const chips = balanceOf(turn, STACK) - bets[turn];
        for (const b of [chips - toCall + 1, -1]) {
          counts.refused++;
          const before = Object.fromEntries(sockets.map(([label, , s]) => [label, s.card.frames.length]));
          const label = sockets.find(([, id]) => id === turn)[0];
          const written = cardLedgerRows();
          who.card.send(room(tableId, { cmd: RAISE, b }));
          const refusal = await who.card.next(cmd(ERROR), 5_000, before[label]);
          await sleep(1_500);
          const news = sockets.flatMap(([l, , s]) => s.card.frames.slice(before[l]).filter((f) => cmd(TURN)(f) || cmd(FINISH)(f) || (l !== label && cmd(ERROR)(f))));
          step(`a raise of ${b === -1 ? '−1' : 'one above the most the seat may raise'}: one cmd 1 "Mức tố không hợp lệ." to its socket alone, no 701 nor 702, nothing written, the turn kept`,
            refusal?.[1]?.mgs === BAD_RAISE && who.card.frames.slice(before[label]).filter(cmd(ERROR)).length === 1 && news.length === 0
              && cardLedgerRows() === written && query(`SELECT status FROM game.card_round WHERE id = ${roundId}`) === '1',
            { mgs: refusal?.[1]?.mgs ?? null, news: news.length });
        }
        who.card.send(room(tableId, { cmd: RAISE, b: stake }));
        counts.moves++;
        continue;
      }
      // The page's automatic box: the same call or check twice in one go.
      const move = { cmd: toCall > 0 ? CALL : CHECK };
      who.card.send(room(tableId, move));
      who.card.send(room(tableId, move));
      counts.moves++;
      counts.copies++;
      continue;
    }
    await sleep(100);
  }
  step('the round ended with a 702 after three betting rounds: every 701 named the move\'s seat and the seat to act',
    Boolean(finish) && counts.bettingRounds === 3, { turns: counts.turns, moves: counts.moves, bettingRounds: counts.bettingRounds });
  await sleep(1_000);
  const errors = sockets.flatMap(([label, , s, start]) => s.card.frames.slice(start).filter(cmd(ERROR)).map((f) => ({ socket: label, mgs: f[1].mgs })));
  step('R1: no socket was told "Chưa tới lượt của bạn." — the copies were answered with nothing; the two refused raises are the only cmd 1',
    errors.length === 2 && errors.every((e) => e.mgs === BAD_RAISE), { errors, copies: counts.copies });
  step('one 701 per move but the last, the same on every socket: the copies changed nothing; no bare 701 in a round with a move',
    sockets.every(([, , s, start]) => {
      const frames = s.card.frames.slice(start);
      return frames.filter((f) => cmd(TURN)(f) && 'fP' in f[1]).length === counts.moves - 1 && !frames.some((f) => text(f) === BARE);
    }), { moves: counts.moves });

  // 5. The 702, on the ledger.
  await until(() => query(`SELECT status FROM game.card_round WHERE id = ${roundId}`) === '2', 'the round settled');
  const rows = [finish.fP, ...(finish.ps ?? [])];
  const resultOf = (id) => rows.find((r) => r?.uid === id);
  step('702: fP the last check (pS 3), not repeated in ps; a row of each of the three',
    finish.fP?.pS === 3 && !finish.ps.some((r) => r.uid === finish.fP.uid) && rows.length === 3 && ids.every((id) => resultOf(id)), { fP: finish.fP });
  step('702\'s pots count from 0, each to a seat of the round', Array.isArray(finish.pots) && finish.pots.length >= 1
    && finish.pots.every((p, i) => p.id === i && lpi.includes(p.uid) && p.m > 0), { pots: finish.pots });
  const net = roundNet(query, roundId).net;
  const stackMoved = (id) => net.filter((a) => a.kind === 'player_table_stack' && a.owner === id).reduce((s, a) => s + a.delta, 0);
  const rake = net.filter((a) => a.kind === 'house_rake_pending').reduce((s, a) => s + a.delta, 0);
  step('each row: iw its mX above 0, cs its own three cards, m its table stack on the ledger and rM that and its main balance; the round moved each stack by its mX, the rake by what they lost together',
    ids.every((id) => {
      const r = resultOf(id);
      return r.iw === (r.mX > 0) && same(r.cs, hands[id]) && r.m === balanceOf(id, STACK) && r.rM === r.m + balanceOf(id, MAIN) && stackMoved(id) === r.mX;
    }) && rake > 0 && rake === -rows.reduce((s, r) => s + r.mX, 0),
    { rows: rows.map((r) => ({ uid: r.uid, mX: r.mX, iw: r.iw, m: r.m })), rake });

  // No frame before the 702 carried a card its socket may not see.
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
        if (same(body.cs, hands[id]) && body.ps.every((r) => !('cs' in r))) cards++;
        else leaks.push({ socket: label, cmd: DEAL });
      } else if (body.cmd === SNAPSHOT) {
        for (const r of body.ps ?? []) {
          if (same(r.cs, [])) continue;
          if (r.uid === id && body.re === true && same(r.cs, hands[id])) cards++;
          else leaks.push({ socket: label, cmd: SNAPSHOT, row: r.uid });
        }
      } else if (body.cmd === 200) {
        if (!(body.p?.cs === undefined || same(body.p.cs, []))) leaks.push({ socket: label, cmd: 200 });
      } else if (JSON.stringify(body).includes('"cs"')) {
        leaks.push({ socket: label, cmd: body.cmd });
      }
    }
    saw.push(cards);
  }
  step('no frame before the 702 carried a card its socket may not see — 700, 202, 200 and the rest, of every socket — and each saw its own',
    leaks.length === 0 && saw.every((n) => n > 0), { saw, leaks: leaks.slice(0, 5) });

  // 6. The three leave: each sitting's chips go back to its main balance.
  await sleep(9_000);
  const stacks = Object.fromEntries(ids.map((id) => [id, balanceOf(id, STACK)]));
  for (const who of connected) who.card.send([4, 'Simms', tableId]);
  await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '0', 'the seats left', 30_000);
  await until(() => ids.every((id) => balanceOf(id, STACK) === 0), 'the stacks cashed out', 30_000);
  step('the three left: each main balance its coins less its buy-in and plus its stack, no stack left',
    ids.every((id, i) => balanceOf(id, MAIN) === coins[i] - buy + stacks[id]), { stacks });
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
  JSON.stringify({ portal: cfg.portal, gid: cfg.gid, book: BOOK, client, ok, counts, record, steps, captured }));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-cardswire gid ${cfg.gid} (${counts.moves} moves, ${counts.copies} sent twice, ${counts.bettingRounds} betting rounds, ${counts.refused} raises refused)`);
process.exit(ok ? 0 : 1);
