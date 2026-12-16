#!/usr/bin/env node
// Rounds of Phỏm 2008 (the client's gid 8 on the wire: eats priced 1, 2, 2 and 4 by the eater, a lay or a send down to one card wins,
// docs/cong/go88/HOP-DONG-PHOM.md) at a gen B portal's card tables WITHOUT a browser (Phỏm lane, step P3): three players make, on the site
// e2e/genb-local.mjs makes (E2E_CARD_GID 8), the requests the gen B client makes, in its order, with the site's Origin:
//   1. each logs in and opens /ws/card; cmd 100 without lr
//   2. 307 without b or Mu (ri under gid 8, a pool, four seats, the highest stake whose hold at four seats the balance covers); the three
//      join the pool and land at one table, 2008 in the books; every row of the waiting table's 202 says pi:false (PC:216); 300 lists the
//      pool under gid 8, four seats
//   3. rounds, until one of them had an eat (at most MOST_ROUNDS): the guests' {cmd:5}, the owner's {cmd:5} starts; 850 to each, its own
//      nine cards — ten for the seat that plays first —, lpi of the three; the round held under 2008 at 17 stakes for every other seat
//   4. the play, as the page and its player would: the seat to act eats when its 851 says ssc, draws otherwise; a draw or an eat whose
//      sMs holds nine cards or more is answered with 858 at once (PC:864, :967); a seat that may not throw before it lays lays sMs (or
//      nothing), then sends its sAMC, then throws; a throw refused is tried with the next card. A dry win (cfl) is declared at once
//   5. every 851 says fP.pS 4 (PC:1076); every 853 says the eater's balance as its row shows it — its balance with the round's hold in it —
//      (fP.m, PC:923), −mX at the victim (fP.lm) and a price of 1, 2 or 4 stakes; no 852 nor 853 says mes, no 851 a cs of its own
//   6. in the first round, once three throws are made, a seat not in turn loses its socket: its page logs in again — cmd 100 lr {gid:8,
//      rid, pwd:""} — and joins back with true: 202 re:true gS 4, tft 20000, its own row pi true and its hand, no row with sAMC nor pS 7
//   7. each 855: no row says mes; every fT one of 0, 2 … 12; every m the ledger's balance and every mX the seat's move on the ledger in that
//      round; the rake what the seats lost together; the round Settled under 2008
//   8. no frame carried another seat's cards: an 850 to its own seat alone, a 852 with cs and a 853 with sMs to the drawer or eater alone
//   9. the three leave; each main balance its coins plus its rounds' nets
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
if ([cfg.base, cfg.portal, cfg.profilePath, cfg.pg, cfg.artifacts, ...cfg.players.flat()].some((v) => !v) || cfg.gid !== 8) {
  console.error('genb-phom-wire.mjs is run by e2e/genb-local.mjs (E2E_PHASES=cardswire, E2E_CARD_GID 8)');
  process.exit(2);
}
const GID = 8;
const BOOK = 2008;
const SEATS = 4;
const HOLD_STAKES = 17; // for every other seat dealt in (RisingEats MaximumLoss)
const POOLS_FROM = 2_000_000_000;
const MOST_ROUNDS = 3;
// The commands of Phỏm's table (PhomWire; PhomMessageHandler.ts:10-20) and of every table (TableWire).
const DEAL = 850;
const TURN = 851;
const DRAW = 852;
const EAT = 853;
const LAY = 854;
const FINISH = 855;
const SEND = 856;
const DISCARD = 857;
const DECLARE = 858;
const SNAPSHOT = 202;
const ERROR = 1;
const LAY_FIRST = 'Phải hạ trước khi đánh bài!'; // PhomWords.LayFirst: a throw in the laying turn of a seat that has a meld to lay
const BAR_MS = 20_000;
// The host takes a player's moves 4 at once, then one each 500 ms; a move over that is a flood, dropped unanswered
// (TableCommands.MoveBudget, SocketSession.Rooms.cs RoomCommandInTurn). A page never plays that fast: a player's moves here
// come at least this far apart.
const MOVE_GAP_MS = 600;
const PLACES = new Set([0, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]);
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
const balanceOf = (playerId) => Number(query(`SELECT coalesce(sum(balance), 0) FROM ledger.account WHERE owner_id = ${playerId} AND kind = ${MAIN}`));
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

// A lobby request as the gen B client writes it: aid the text "1" (MGVM:46-50); 307's own, the number 1 (RoomController.onClickChoiNhanh).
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
// A code is (face − 1) × 4 + suit (GameCardSprite.ts:126-141): the face 1 (ace) to 13 (king), the points of a card.
const face = (code) => Math.floor(code / 4) + 1;

const counts = { rounds: 0, moves: 0, eats: 0, draws: 0, lays: 0, sends: 0, refusedThrows: 0, declared: 0, resumed: 0, turns: 0, endings: [] };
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
  ['owner', 'second', 'third'].forEach((label, i) => sockets.push([label, ids[i], connected[i]]));
  step('three card sockets logged in: cmd 100 of each, its uid the player\'s, no lr', connected.every((c, i) => c.info.uid === ids[i] && c.info.lr === undefined));
  // The socket each player's page has now: a page that comes back replaces it.
  const seatOf = Object.fromEntries(ids.map((id, i) => [id, connected[i]]));
  const labelOf = Object.fromEntries(ids.map((id, i) => [id, ['owner', 'second', 'third'][i]]));

  // 2. Quick play under gid 8: one pool, one table.
  let from = connected[0].card.frames.length;
  connected[0].card.send(lobby(307, { aid: 1, inc: false }));
  const ri = (await connected[0].card.next(cmd(307), 15_000, from))?.[1]?.ri;
  const stake = ri?.b;
  step('307 without b or Mu: ri under gid 8, a pool, four seats, a stake whose hold at four seats — 51 stakes — the balance covers',
    ri?.gid === GID && ri.rid >= POOLS_FROM && ri.Mu === SEATS && stake > 0 && coins.every((c) => c >= HOLD_STAKES * (SEATS - 1) * stake), { ri: ri ?? null });
  const joins = [];
  for (const who of connected) {
    const at = who.card.frames.length;
    if (who !== connected[0]) {
      who.card.send(lobby(307, { aid: 1, inc: false }));
      const theirs = (await who.card.next(cmd(307), 15_000, at))?.[1]?.ri;
      if (theirs?.rid !== ri.rid) throw new Error(`a second 307 named another pool: ${JSON.stringify(theirs)}`);
    }
    const sent = who.card.frames.length;
    who.card.send([3, 'Simms', ri.rid, '']);
    const answer = await who.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, sent);
    const snapshot = (await who.card.next(cmd(SNAPSHOT), 15_000, sent))?.[1];
    joins.push({ answer, snapshot });
  }
  const tableId = joins[0].answer?.[3];
  step('three joins of the pool: [3,true,0,table,""] each, one table, 2008 in the books; every row of each 202 pi:false, Mu 4, gS 1',
    tableId > 0 && tableId < POOLS_FROM && joins.every((j) => j.answer?.[1] === true && j.answer[3] === tableId && j.snapshot?.gS === 1 && j.snapshot.Mu === SEATS
      && j.snapshot.ps.every((r) => r.pi === false)) && query(`SELECT game_id FROM game.card_table WHERE id = ${tableId}`) === String(BOOK),
    { table: tableId, rows: joins.at(-1).snapshot?.ps?.map((r) => ({ uid: r.uid, pi: r.pi ?? null })) ?? null });
  await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '3', 'the seats\' rows');
  from = connected[0].card.frames.length;
  connected[0].card.send(lobby(300));
  const rows = (await connected[0].card.next(cmd(300), 15_000, from))?.[1]?.rs ?? [];
  const listed = rows.find((r) => r.rid === ri.rid);
  step('300 (gid 8): the pool\'s row under gid 8, four seats, three sitting', listed?.gid === GID && listed.Mu === SEATS && listed.uC === 3, { row: listed ?? null, rows: rows.length });

  const nets = Object.fromEntries(ids.map((id) => [id, 0]));
  for (let round = 1; round <= MOST_ROUNDS && (round === 1 || counts.eats === 0); round++) {
    await playRound(round, { ids, seatOf, labelOf, sessions, tableId, stake, nets });
    await sleep(9_000);
  }
  step('the rounds had an eat: every 853 was read', counts.eats > 0, { rounds: counts.rounds, eats: counts.eats });

  // 9. The three leave.
  for (const id of ids) seatOf[id].card.send([4, 'Simms', tableId]);
  await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '0', 'the seats left', 30_000);
  step('the three left: each main balance its coins plus its rounds\' nets', ids.every((id, i) => balanceOf(id) === coins[i] + nets[id]), { nets });
  for (const id of ids) seatOf[id].card.socket.close();
}

async function playRound(round, { ids, seatOf, labelOf, sessions, tableId, stake, nets }) {
  counts.rounds++;
  const starts = new Map(sockets.map(([, , s]) => [s, s.card.frames.length]));
  const roundsBefore = Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`));
  const balancesBefore = Object.fromEntries(ids.map((id) => [id, balanceOf(id)]));
  for (const id of ids.slice(1)) seatOf[id].card.send(room(tableId, { cmd: 5 }));
  await sleep(1_000);
  seatOf[ids[0]].card.send(room(tableId, { cmd: 5 }));
  const deals = {};
  for (const id of ids) deals[id] = (await seatOf[id].card.next(cmd(DEAL), 20_000, starts.get(seatOf[id])))?.[1];
  const first = deals[ids[0]]?.tP?.uid;
  step(`round ${round}: 850 to each, its own nine cards — ten to the seat that plays first —, lpi of the three, tP a seat`,
    ids.every((id) => Array.isArray(deals[id]?.cs) && deals[id].cs.length === (id === first ? 10 : 9) && deals[id].lpi?.length === 3 && ids.every((o) => deals[id].lpi.includes(o)))
      && new Set(ids.flatMap((id) => deals[id].cs)).size === 28 && ids.includes(first), { first });
  await until(() => Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`)) === roundsBefore + 1, 'the round\'s row');
  const roundId = query(`SELECT max(id) FROM game.card_round WHERE table_id = ${tableId}`);
  const hold = HOLD_STAKES * (ids.length - 1) * stake;
  step(`round ${round}: 2008 in the books, held at 17 stakes for every other seat`, query(`SELECT game_id || ':' || hold FROM game.card_round WHERE id = ${roundId}`) === `${BOOK}:${hold}`);
  // What each seat's row shows while the round plays: its balance, the round's hold in it (HOP-DONG-PHOM.md §8).
  const shown = Object.fromEntries(ids.map((id) => [id, balancesBefore[id]]));
  step(`round ${round}: the hold moved each seat's main balance by the hold alone`, ids.every((id) => balanceOf(id) === balancesBefore[id] - hold));

  const hands = Object.fromEntries(ids.map((id) => [id, new Set(deals[id].cs)]));
  const eaten = Object.fromEntries(ids.map((id) => [id, new Set()]));
  const lastTurn = {};
  let turn = first;
  let opening = true;
  let finish = null;
  let throws = 0;
  let resumed = round !== 1;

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
  const mine = (id, command, key) => (f) => cmd(command)(f) && (key === 'fP' ? f[1].fP?.uid === id : f[1].uid === id);
  const refused = cmd(ERROR);
  const finished = cmd(FINISH);
  const declareIfReady = async (id, frame) => {
    const suggested = frame?.sMs ?? [];
    if (suggested.length < 9) return false;
    const answer = await ask(id, { cmd: DECLARE }, finished, refused);
    step(`round ${round}: a suggestion of ${suggested.length} cards to lay, answered with 858 at once, is a win`, finished(answer), { answer: answer[1] });
    counts.declared++;
    finish = answer[1];
    return true;
  };

  // A dry win (cfl) is declared 2 s after the deal (PC:541-545).
  for (const id of ids) {
    if (!finish && deals[id].cfl) {
      await sleep(2_000);
      const answer = await ask(id, { cmd: DECLARE }, finished, refused);
      step(`round ${round}: a dry win at the deal, declared`, finished(answer), { answer: answer[1] });
      finish = answer[1];
    }
  }

  while (!finish) {
    const id = turn;
    if (!opening) {
      // Take: the eat when the 851 said ssc, the draw otherwise.
      let took = null;
      if (lastTurn[id]?.ssc) {
        const answer = await ask(id, { cmd: EAT }, mine(id, EAT, 'fP'), refused);
        if (cmd(EAT)(answer)) {
          took = answer[1];
          hands[id].add(took.cs);
          eaten[id].add(took.cs);
          counts.eats++;
        }
      }
      if (!took) {
        const answer = await ask(id, { cmd: DRAW }, (f) => mine(id, DRAW)(f) && 'cs' in f[1], refused);
        if (!cmd(DRAW)(answer)) throw new Error(`${labelOf[id]}'s draw was refused: ${JSON.stringify(answer[1])}`);
        took = answer[1];
        hands[id].add(took.cs);
        counts.draws++;
      }
      if (await declareIfReady(id, took)) break;
    }
    opening = false;

    // Throw: the highest card not eaten first; a refusal "lay first" lays, sends, and throws again; any other the next card.
    let laid = false;
    let thrown = null;
    const tried = new Set();
    const marks = new Map(ids.map((o) => [o, seatOf[o].card.frames.length]));
    while (!thrown) {
      const candidates = [...hands[id]].filter((c) => !tried.has(c)).sort((a, b) => (eaten[id].has(a) - eaten[id].has(b)) || (face(b) - face(a)) || (b - a));
      if (candidates.length === 0) throw new Error(`${labelOf[id]} had no card the table took: ${JSON.stringify([...hands[id]])}`);
      const card = candidates[0];
      const answer = await ask(id, { cmd: DISCARD, cs: card }, (f) => cmd(TURN)(f) && f[1].fP?.uid === id, finished, refused);
      if (finished(answer)) { finish = answer[1]; hands[id].delete(card); break; }
      if (cmd(TURN)(answer)) { thrown = answer[1]; hands[id].delete(card); break; }
      counts.refusedThrows++;
      if (!laid && answer[1].mgs === LAY_FIRST) {
        // Its laying turn: lay what the server suggests (or nothing), then send what it says may be sent.
        laid = true;
        const lay = await ask(id, { cmd: LAY, cs: [...(lastSuggestion(id) ?? [])] }, mine(id, LAY), finished, refused);
        if (finished(lay)) { finish = lay[1]; break; }
        if (cmd(LAY)(lay)) {
          counts.lays++;
          for (const meld of lay[1].mes ?? lay[1].lCs ?? []) for (const c of meld.cs ?? []) hands[id].delete(c);
          const sendable = lay[1].sAMC;
          if (Array.isArray(sendable) && sendable.length > 0) {
            const send = await ask(id, { cmd: SEND, cs: sendable }, mine(id, SEND), finished, refused);
            if (finished(send)) { finish = send[1]; for (const c of sendable) hands[id].delete(c); break; }
            if (cmd(SEND)(send)) { counts.sends++; for (const c of sendable) hands[id].delete(c); }
          }
          continue;
        }
      }
      tried.add(card);
    }
    if (finish) break;
    throws++;
    counts.turns++;
    turn = thrown.tP?.uid;
    if (!ids.includes(turn)) throw new Error(`an 851 named no seat to act: ${JSON.stringify(thrown)}`);
    // The private 851 of the seat to act says whether it may eat (ssc): read off its own socket.
    lastTurn[turn] = (await seatOf[turn].card.next((f) => cmd(TURN)(f) && f[1].tP?.uid === turn && f[1].fP?.dCs === thrown.fP.dCs, 15_000, marks.get(turn)))?.[1] ?? {};

    // 6. In the first round, once three throws are made, a seat not in turn comes back.
    if (!resumed && throws >= 3) {
      resumed = true;
      const back = ids.find((o) => o !== turn);
      seatOf[back].card.socket.close();
      await sleep(500);
      const page = await cardSocket(sessions[ids.indexOf(back)]);
      seatOf[back] = page;
      sockets.push([`${labelOf[back]}, back`, back, page]);
      starts.set(page, 0);
      const lr = page.info.lr;
      const at = page.card.frames.length;
      page.card.send([3, 'Simms', tableId, '', true]);
      const answer = await page.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
      const snapshot = (await page.card.next(cmd(SNAPSHOT), 15_000, at))?.[1];
      const own = snapshot?.ps?.find((r) => r.uid === back);
      counts.resumed++;
      step(`round ${round}: ${labelOf[back]}'s page back on a new socket: cmd 100 lr {gid:8, rid, pwd:""}; joined with true; 202 re:true gS 4 tft 20000, its own row pi true and its hand, no row sAMC nor pS 7, every row m its shown balance`,
        JSON.stringify(lr) === JSON.stringify({ gid: GID, rid: tableId, pwd: '' }) && answer?.[1] === true && answer[3] === tableId
          && snapshot?.re === true && snapshot.gS === 4 && snapshot.tft === BAR_MS && snapshot.cP === turn && own?.pi === true
          && Array.isArray(own.cs) && own.cs.length === hands[back].size && own.cs.every((c) => hands[back].has(c))
          && snapshot.ps.every((r) => !('sAMC' in r) && r.pS !== 7 && r.m === shown[r.uid]),
        { lr, re: snapshot?.re ?? null, gS: snapshot?.gS, tft: snapshot?.tft ?? null, own: own ? { pi: own.pi, cs: own.cs?.length } : null });
    }
  }

  // 7. The 855, on the ledger.
  await until(() => query(`SELECT status FROM game.card_round WHERE id = ${roundId}`) === '2', `round ${round} settled`, 30_000);
  for (const [, , s] of sockets) if (s.card.socket.readyState === 1) await s.card.next(finished, 15_000, starts.get(s) ?? 0);
  const ending = finish.fP?.pS === 6 ? (Array.isArray(finish.fP.lCs) && finish.fP.lCs.length > 0 ? 'declared' : 'dry or one card left') : 'played out';
  counts.endings.push(ending);
  const net = roundNet(query, roundId).net;
  const moved = (id) => net.filter((a) => a.kind === 'player_main' && a.owner === id).reduce((s, a) => s + a.delta, 0);
  const rake = net.filter((a) => a.kind === 'house_rake_pending').reduce((s, a) => s + a.delta, 0);
  step(`round ${round} (${ending}): 855 — no row says mes; every fT one of 0, 2 … 12; every m the ledger's balance, every mX the seat's move on the ledger in the round (hold and settlement); the rake what they lost together`,
    finish.ps?.length === 3 && finish.ps.every((r) => !('mes' in r) && PLACES.has(r.fT) && r.m === balanceOf(r.uid) && r.mX === moved(r.uid))
      && rake >= 0 && rake === -finish.ps.reduce((s, r) => s + r.mX, 0),
    { fP: finish.fP, rows: finish.ps?.map((r) => ({ uid: r.uid, fT: r.fT, mX: r.mX, m: r.m })), rake });
  for (const r of finish.ps) nets[r.uid] += r.mX;

  // 5. and 8. Every frame of the round, on every socket.
  const frames = sockets.map(([label, id, s]) => ({ label, id, frames: s.card.frames.slice(starts.get(s) ?? 0) }));
  const all = (command) => frames.flatMap(({ frames: fs2 }) => fs2.filter(cmd(command)).map((f) => f[1]));
  const turns = all(TURN);
  const eats = all(EAT);
  step(`round ${round}: every 851 says fP.pS 4 and no cs of its own`, turns.length > 0 && turns.every((t) => t.fP?.pS === 4 && !('cs' in t)), { turns: turns.length });
  step(`round ${round}: every 853 says the eater's shown balance (fP.m), −mX at the victim (fP.lm) and a price of 1, 2 or 4 stakes; no 852 nor 853 says mes`,
    eats.every((e) => e.fP?.m === shown[e.fP.uid] && e.fP.lm === -e.fP.mX && [1, 2, 4].map((p) => p * stake).includes(e.fP.mX))
      && all(DRAW).concat(eats).every((f) => !('mes' in f)), { eats: eats.map((e) => e.fP) });
  const leaks = frames.flatMap(({ label, id, frames: fs2 }) => fs2.filter((f) => (cmd(DEAL)(f) && fs2.filter(cmd(DEAL)).length > 1)
    || (cmd(DRAW)(f) && 'cs' in f[1] && f[1].uid !== id) || (cmd(EAT)(f) && 'sMs' in f[1] && f[1].fP?.uid !== id)).map((f) => ({ socket: label, cmd: f[1].cmd })));
  step(`round ${round}: no frame carried another seat's cards — an 850 to its own seat alone, a 852 with cs and a 853 with sMs to the drawer or eater alone`, leaks.length === 0, { leaks: leaks.slice(0, 5) });
  records.push({ round: roundId, ending, stake, eats: eats.length, throws, finish });
}

// The server's last suggestion of a lay for the seat: the sMs of its last 852 or 853 (its own).
function lastSuggestion(id) {
  const socket = sockets.filter(([, uid]) => uid === id).at(-1)?.[2];
  const frames = socket?.card.frames ?? [];
  for (let i = frames.length - 1; i >= 0; i--) {
    const f = frames[i];
    if ((cmd(DRAW)(f) && f[1].uid === id && 'cs' in f[1]) || (cmd(EAT)(f) && f[1].fP?.uid === id)) return f[1].sMs ?? [];
    if (cmd(DEAL)(f) || cmd(FINISH)(f)) return [];
  }
  return [];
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
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-cardswire gid ${cfg.gid} (${counts.rounds} rounds ${JSON.stringify(counts.endings)}, ${counts.moves} moves, ${counts.eats} eats, ${counts.lays} lays, ${counts.sends} sends, ${counts.refusedThrows} throws refused, ${counts.resumed} pages back)`);
process.exit(ok ? 0 : 1);
