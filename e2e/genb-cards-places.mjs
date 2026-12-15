#!/usr/bin/env node
// Tiến Lên Miền Nam (gid 11 on the wire, 3001 in the books) at a table of FOUR on a gen B portal, WITHOUT a browser (card-table step B5;
// e2e plan E3, docs/cong/go88/THIET-KE-BAN-CHOI.md; contract docs/cong/go88/HOP-DONG-BAN-CHOI.md §9.3). Rounds dealt by the server as it
// deals them — no deal is planned — are played until every place is taken, at most MOST_ROUNDS, and what happens when a seat goes out
// is COUNTED, not arranged: the places taken while others still play (PlaceTaken), the seats knocked out without a card played (cóng), the
// free tricks marked nR true, those after a seat went out among them.
//   1. four players log in; A asks 311 (gid 11) and makes a table of four at the lowest stake offered with 308 (no password: the client
//      cannot send one, the wire can — §2.4), joins its ticket; B, C, D each ask 300 and join the row of that stake and size, as a page
//      joins from its table list (a table's own number takes a booking first, cmd 315: TableRooms.JoinTableAsync)
//   2. each round: B, C, D ready, A starts; 250 to each, thirteen cards; the round held under 3001 at 16 stakes a seat
//   3. A, B and C play singles (genb-tienlen.mjs: the lowest that leads or beats); D passes whenever it may, and leads only when it must —
//      a round D led cannot knock it out. Each seat reads a free trick as the patched client V1 does: on nR alone. Every 251 says nR,
//      true or false (the lead's choice (A), 15/12); one with nR false when the seat to act leads, or nR true when it must answer, is a
//      move the server refuses: the run fails on it
//   4. each 252 against what the run saw: every place in the order the seats went out, then the seat left playing, then the knocked-out
//      seats by seat number; lT 1 on exactly the seats that held thirteen cards when the first went out; every m the ledger's balance and
//      every mX the seat's move on the ledger; the round Settled under 3001; only the four seats and one rake account moved
// Nothing prints a token, a password or an answer: they live in this process's variables alone.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { cmd, genbSite, ledgerAccounts, movedAccounts, roundNet } from './genb-socket.mjs';
import { DEAL, FINISH, MOVE, PLAY, TIEN_LEN, TO_ACT, chooseMove } from './genb-tienlen.mjs';

const env = process.env;
const cfg = {
  base: env.BASE_URL,
  portal: env.E2E_PORTAL,
  profilePath: env.E2E_PROFILE_PATH,
  pg: env.E2E_PG,
  psql: env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe',
  players: [
    [env.E2E_USERNAME, env.E2E_PASSWORD], [env.E2E_USERNAME2, env.E2E_PASSWORD2],
    [env.E2E_USERNAME3, env.E2E_PASSWORD3], [env.E2E_USERNAME4, env.E2E_PASSWORD4],
  ],
  artifacts: env.E2E_ARTIFACTS_DIR,
  rounds: Number(env.E2E_PLACES_ROUNDS ?? '20'),
};
if ([cfg.base, cfg.portal, cfg.profilePath, cfg.pg, cfg.artifacts, ...cfg.players.flat()].some((v) => !v) || env.E2E_CARD_GID !== '11') {
  console.error('genb-cards-places.mjs is run by e2e/genb-local.mjs (E2E_PHASES=cardsplaces, E2E_CARD_GID=11)');
  process.exit(2);
}
const GID = 11;
const game = TIEN_LEN[GID];
const POOLS_FROM = 2_000_000_000;
const RESULT_MS = 8_000;
const INSTANT_RESULT_MS = 12_500;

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
const goldOf = (playerId) => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
const site = genbSite({ base: cfg.base, siteAddress: env.E2E_SITE_ADDRESS, query });

const steps = [];
class StepFailed extends Error {}
function step(name, ok, detail) {
  steps.push({ name, ok, detail: detail ?? null });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
  if (!ok) throw new StepFailed(name);
}
const lobby = (command, extra = {}) => [6, 'Simms', 'channelPlugin', { cmd: command, aid: '1', gid: GID, ...extra }];
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const room = (rid, body) => [5, 'Simms', rid, body];
const either = (...commands) => (f) => commands.some((c) => cmd(c)(f));

const counts = {
  rounds: 0, instantWins: 0, moves: 0, chops: 0, freeTricks: 0,
  placesWhileOthersPlay: 0, freeTricksAfterAnOut: 0, outsLeadingToAFreeTrick: 0, knockedOut: 0, roundsDLed: 0,
};
const rounds = [];

async function main() {
  const labels = ['A', 'B', 'C', 'D'];
  const ids = cfg.players.map(([name]) => idOf(name));
  const sessions = [];
  const sockets = [];
  for (const [name, password] of cfg.players) {
    const session = await site.logIn(cfg.profilePath, name, password);
    sessions.push(session);
    sockets.push(await site.cardSocket(cfg.profilePath, session));
  }
  step('four card sockets logged in, each its player\'s uid, no lr', sockets.every((s, i) => s.info.uid === ids[i] && s.info.lr === undefined));
  const [A] = sockets;
  const seatOf = Object.fromEntries(ids.map((id, i) => [id, sockets[i]]));
  const labelOf = Object.fromEntries(ids.map((id, i) => [id, labels[i]]));
  const D = ids[3];

  // 1. A table of four at the lowest stake.
  let from = A.card.frames.length;
  A.card.send(lobby(311));
  const offered = (await A.card.next(cmd(311), 15_000, from))?.[1]?.b;
  step('311 (gid 11): the stakes a new table may take', Array.isArray(offered) && offered.length > 0, { stakes: offered });
  const stake = Math.min(...offered);
  from = A.card.frames.length;
  A.card.send(lobby(308, { aid: 1, b: stake, Mu: 4, iJ: true, inc: false }));
  const ri = (await A.card.next(cmd(308), 15_000, from))?.[1]?.ri;
  step('308 (gid 11, four seats, the lowest stake, no password): ri under gid 11, a pool to make a table', ri?.gid === GID && ri.rid >= POOLS_FROM && ri.b === stake && ri.Mu === 4,
    { gid: ri?.gid, b: ri?.b, Mu: ri?.Mu });
  const join = async (who, rid) => {
    const at = who.card.frames.length;
    who.card.send([3, 'Simms', rid, '']);
    return (await who.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at));
  };
  const tableId = (await join(A, ri.rid))?.[3];
  step('A joins its new table', tableId > 0 && tableId < POOLS_FROM, { table: tableId });
  for (const [i, who] of sockets.slice(1).entries()) {
    from = who.card.frames.length;
    who.card.send(lobby(300));
    const rows = (await who.card.next(cmd(300), 15_000, from))?.[1]?.rs ?? [];
    const row = rows.find((r) => r.gid === GID && r.b === stake && r.Mu === 4);
    const answer = row ? await join(who, row.rid) : null;
    step(`${labels[i + 1]} joins from 300: the row of gid 11 at that stake and four seats, someone seated, lands at A's table`,
      row?.uC >= 1 && answer?.[1] === true && answer[3] === tableId, { row: row ?? null, answer: answer ?? null });
  }
  step('the table is 3001 in the books, four seated', query(`SELECT game_id FROM game.card_table WHERE id = ${tableId}`) === String(game.book)
    && query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '4');

  await sleep(1_000);
  let lastWasInstant = false;
  for (let number = 1; number <= cfg.rounds; number++) {
    if (number > 1) await sleep(lastWasInstant ? INSTANT_RESULT_MS : RESULT_MS);
    const accountsBefore = ledgerAccounts(query);
    const roundsBefore = Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`));
    for (const id of ids.slice(1)) {
      let told = null;
      for (let attempt = 0; attempt < 8 && !told; attempt++) {
        from = A.card.frames.length;
        seatOf[id].card.send(room(tableId, { cmd: 5 }));
        told = await A.card.next((f) => cmd(5)(f) && f[1].uid === id, 2_000, from);
      }
      if (!told) step(`round ${number}: ${labelOf[id]}'s ready is told to A`, false);
    }
    const starts = new Map(sockets.map((s) => [s, s.card.frames.length]));
    A.card.send(room(tableId, { cmd: 5 }));
    const first = await A.card.next(either(DEAL, FINISH), 15_000, starts.get(A));
    if (!first) step(`round ${number}: A's {cmd:5} starts it`, false);
    const start = Date.now();
    while (Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`)) !== roundsBefore + 1) {
      if (Date.now() - start > 15_000) step(`round ${number}: the round's row`, false);
      await sleep(250);
    }
    const round = query(`SELECT max(id) FROM game.card_round WHERE table_id = ${tableId}`);
    const held = query(`SELECT game_id || ':' || dealt || ':' || hold FROM game.card_round WHERE id = ${round}`);
    if (held !== `${game.book}:4:${game.holdStakes * stake}`) step(`round ${number}: held under 3001, four dealt, 16 stakes a seat`, false, { held });

    const record = { number, round, instant: false, moves: 0, outs: [], knockedOut: [], freeTricks: [], dLed: false };
    rounds.push(record);
    let finish = null;
    const hands = {};
    if (cmd(FINISH)(first)) {
      record.instant = true;
      counts.instantWins++;
      finish = first;
    } else {
      for (const id of ids) {
        const deal = id === ids[0] ? first : await seatOf[id].card.next(cmd(DEAL), 15_000, starts.get(seatOf[id]));
        if (deal?.[1]?.cs?.length !== 13) step(`round ${number}: 250 to ${labelOf[id]}, thirteen cards`, false);
        hands[id] = [...deal[1].cs];
      }
      let toAct = first[1].tP.uid;
      let onTable = null;
      let lastPlayBy = null;
      let freeNext = false;
      let seen = A.card.frames.indexOf(first) + 1;
      const placed = [];
      let knocked = null;
      const deadline = Date.now() + 240_000;
      while (Date.now() < deadline) {
        const free = freeNext || lastPlayBy === null;
        // D passes whenever it may: on a free trick it must lead.
        const move = toAct === D && !free ? { cmd: 254 } : chooseMove(hands[toAct], free ? null : onTable, free);
        if (toAct === D && move.cmd === PLAY) record.dLed = true;
        const mover = seatOf[toAct];
        const refusedFrom = mover.card.frames.length;
        mover.card.send(room(tableId, move));
        const next = await A.card.next(either(MOVE, FINISH), 25_000, seen);
        const refusal = mover.card.frames.slice(refusedFrom).find(cmd(1));
        if (refusal) {
          step(`round ${number}: the server took every move a client reading nR would make`, false,
            { by: labelOf[toAct], move, free, onTable, refusal: refusal[1], placed: placed.map((id) => labelOf[id]) });
        }
        if (!next) throw new Error('no 251 nor 252 came after a move');
        seen = A.card.frames.indexOf(next) + 1;
        const { fP } = next[1];
        const played = Array.isArray(fP?.dCs) && fP.dCs.length > 0;
        if (played) {
          hands[fP.uid] = hands[fP.uid].filter((c) => !fP.dCs.includes(c));
          onTable = fP.dCs;
          lastPlayBy = fP.uid;
          if (fP.mX !== undefined) counts.chops++;
          if (hands[fP.uid].length === 0) {
            if (placed.length === 0) knocked = ids.filter((id) => hands[id].length === 13);
            placed.push(fP.uid);
            record.outs.push({ seat: labelOf[fP.uid], place: placed.length, roundGoesOn: cmd(MOVE)(next) });
          }
        }
        if (cmd(FINISH)(next)) {
          finish = next;
          break;
        }
        record.moves++;
        counts.moves++;
        const { tP, nR } = next[1];
        if (tP?.pS !== TO_ACT || !ids.includes(tP.uid) || typeof nR !== 'boolean') step(`round ${number}: a 251 as the contract says`, false, { frame: next[1] });
        if (played && hands[fP.uid].length === 0) counts.placesWhileOthersPlay++;
        if (nR === true) {
          counts.freeTricks++;
          record.freeTricks.push({ to: labelOf[tP.uid], afterAnOut: placed.length > 0, onTheOut: played && hands[fP.uid].length === 0 });
          if (placed.length > 0) counts.freeTricksAfterAnOut++;
          if (played && hands[fP.uid].length === 0) counts.outsLeadingToAFreeTrick++;
        }
        freeNext = nR === true;
        toAct = tP.uid;
      }
      if (!finish) step(`round ${number}: the round ends`, false);
      record.knockedOut = (knocked ?? []).map((id) => labelOf[id]);
      counts.knockedOut += record.knockedOut.length;
      if (record.dLed) counts.roundsDLed++;

      // The 252 against what the run saw: places in the order of the outs, then the seat left playing, then the knocked out by seat.
      const rows = [finish[1].fP, ...finish[1].ps];
      const byUid = Object.fromEntries(rows.map((r) => [r.uid, r]));
      const stillPlaying = ids.filter((id) => !placed.includes(id) && !(knocked ?? []).includes(id));
      const sit = Object.fromEntries(rows.map((r) => [r.uid, r.sit]));
      const expectedPlaces = [...placed, ...stillPlaying, ...(knocked ?? []).filter((id) => !placed.includes(id))];
      const placesOk = rows.length === 4 && expectedPlaces.length === 4 && placed.length + stillPlaying.length >= 1
        && placed.every((id, i) => byUid[id]?.wI === i + 1) && stillPlaying.length <= 1
        && stillPlaying.every((id) => byUid[id]?.wI === placed.length + 1)
        && (knocked ?? []).every((id) => byUid[id]?.wI > placed.length + stillPlaying.length && byUid[id]?.lT === 1)
        && ids.filter((id) => !(knocked ?? []).includes(id)).every((id) => byUid[id]?.lT !== 1);
      step(`round ${number}: 252 — places in the order the seats went out, the seat left playing next, the knocked out last with lT 1, no other lT 1`,
        placesOk, { places: Object.fromEntries(ids.map((id) => [labelOf[id], byUid[id]?.wI])), lT: Object.fromEntries(ids.map((id) => [labelOf[id], byUid[id]?.lT])),
          outs: record.outs, knockedOut: record.knockedOut, sit });
    }
    if (record.instant) {
      step(`round ${number}: a win at the deal — one 252 without fP, four rows of thirteen cards, one whR`,
        !finish[1].fP && finish[1].ps?.length === 4 && finish[1].ps.every((p) => p.cs?.length === 13) && finish[1].ps.filter((p) => p.whR !== undefined).length === 1);
    }

    // The books.
    await sleep(500);
    const settled = query(`SELECT game_id || ':' || status FROM game.card_round WHERE id = ${round}`);
    const net = roundNet(query, round);
    const moved = movedAccounts(accountsBefore, ledgerAccounts(query));
    const rowsTold = [...(finish[1].fP ? [finish[1].fP] : []), ...finish[1].ps];
    const seatDelta = (id) => net.net.find((a) => a.kind === 'player_main' && a.owner === id)?.delta ?? 0;
    const rake = net.net.filter((a) => a.kind === 'house_rake_pending');
    const otherKinds = net.net.filter((a) => a.kind !== 'player_main' && a.kind !== 'house_rake_pending');
    const movedSeats = moved.filter((a) => a.kind === 'player_main');
    const told = rowsTold.map((p) => ({ uid: p.uid, m: p.m, mX: p.mX }));
    const booksOk = settled === `${game.book}:2` && told.length === 4 && told.every((p) => p.m === goldOf(p.uid) && p.mX === seatDelta(p.uid))
      && net.transactions === 2 && otherKinds.length === 0 && rake.length <= 1
      && ids.reduce((sum, id) => sum + seatDelta(id), 0) + (rake[0]?.delta ?? 0) === 0
      && movedSeats.every((m) => ids.includes(m.owner) && m.delta === seatDelta(m.owner));
    step(`round ${number}: every m the ledger's balance, every mX the seat's move on the ledger; Settled under 3001; only the seats and the rake moved`,
      booksOk, { told, settled, round: net });
    // Every seat was told the same 252.
    for (const id of ids.slice(1)) {
      const theirs = await seatOf[id].card.next(cmd(FINISH), 15_000, starts.get(seatOf[id]));
      if (JSON.stringify(theirs?.[1]) !== JSON.stringify(finish[1])) step(`round ${number}: ${labelOf[id]} was told the same 252`, false);
    }
    counts.rounds++;
    lastWasInstant = record.instant;
  }

  step(`${counts.rounds} rounds of four played and settled; what happened when a seat went out, counted`, counts.rounds === cfg.rounds, counts);
  for (const who of sockets) who.card.send([4, 'Simms', tableId]);
  await sleep(1_000);
  for (const who of sockets) who.card.socket.close();
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  if (!(error instanceof StepFailed)) console.log(`FAIL the script stopped: ${String(error?.message ?? error).slice(0, 400)}`);
}
const client = { commit: env.E2E_CLIENT_COMMIT ?? '', table: env.E2E_CLIENT_TABLE ?? '', role: env.E2E_CLIENT_ROLE ?? '' };
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-cardsplaces.json`), JSON.stringify({ portal: cfg.portal, gid: GID, book: game.book, client, ok, counts, rounds, steps }));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-cardsplaces: ${JSON.stringify(counts)}`);
process.exit(ok ? 0 : 1);
