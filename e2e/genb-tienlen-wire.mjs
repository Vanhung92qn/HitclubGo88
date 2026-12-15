#!/usr/bin/env node
// Rounds of Tiến Lên — Đếm Lá (gid 1 on the wire, 2001 in the books) or Miền Nam (gid 11, 3001) — at a gen B portal's card tables
// WITHOUT a browser (card-table steps B4, B5; e2e plan E2, docs/cong/go88/THIET-KE-BAN-CHOI.md; contract docs/cong/go88/HOP-DONG-BAN-CHOI.md
// §9.2, §9.3): two players make, on the site e2e/genb-local.mjs makes (E2E_CARD_GID 1 or 11), the requests the gen B client makes, in its
// order, with the site's Origin:
//   1. each logs in and opens /ws/card; cmd 100 without lr
//   2. the lobby of the gid: 311 (the stakes a new table may take: those whose hold, 112 stakes for Đếm Lá and 16 for Miền Nam, the
//      balance covers), 307 without b or Mu (ri under the gid, a pool, two seats, the highest stake 311 offered), [3,"Simms",rid,""] then
//      202 with As, pi and an empty a on each row; the second lands at the same table; 300: the pool's row under the gid, two seated
//   3. rounds, until the owner's seat has lost one and won one (at most MOST_ROUNDS): the guest's {cmd:5}, the owner's {cmd:5} starts
//      (getCmdStart = 5, TLDL:183-185): 250 to each, thirteen cards of its own, lpi of both, the round held under the book's game at its
//      hold; a 252 at the deal is a win at the deal (whR), still a round
//   4. play (genb-tienlen.mjs): every 251 names the seat to act with tP.pS 3; a chop (fP.mX) names who pays it (fP.puid) and what it loses
//      (fP.lm = −mX), a play that is no chop names neither; Đếm Lá never says nR; Miền Nam says nR on every 251, true on exactly those
//      after which the seat to act leads a free trick — at two seats, the passes — and false on the rest (on a 251 without nR the patched
//      client V1 guesses as the unpatched one: the lead's choice (A), 15/12). A seat leads on a free trick as its client reads one (Đếm Lá:
//      the last play its own; Miền Nam: nR, as the patched client V1 does), so a wrong nR is a refused move
//   5. in the first round long enough, the guest's socket is cut halfway: its page logs in again — cmd 100 lr {gid, rid, pwd:""} — and joins
//      back with true: [3,true,0,rid,""], 202 re:true gS 4, its own hand on its own row and no other's cs; it plays on there
//   6. each 252: every m the ledger's balance and every mX the seat's move on the ledger in that round; the round Settled under the book's
//      game; on the ledger only the two seats and one rake account moved; no frame before it carried the other seat's cards
// Nothing prints a token, a password or an answer: they live in this process's variables alone.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { cmd, genbSite, ledgerAccounts, movedAccounts, roundMoved, roundNet } from './genb-socket.mjs';
import { DEAL, FINISH, MOVE, PASS, TIEN_LEN, TO_ACT, chooseMove, holders, sameCards } from './genb-tienlen.mjs';

const env = process.env;
const cfg = {
  base: env.BASE_URL,
  portal: env.E2E_PORTAL,
  profilePath: env.E2E_PROFILE_PATH,
  pg: env.E2E_PG,
  psql: env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe',
  players: [[env.E2E_USERNAME, env.E2E_PASSWORD], [env.E2E_USERNAME2, env.E2E_PASSWORD2]],
  artifacts: env.E2E_ARTIFACTS_DIR,
  gid: Number(env.E2E_CARD_GID),
};
const game = TIEN_LEN[cfg.gid];
if ([cfg.base, cfg.portal, cfg.profilePath, cfg.pg, cfg.artifacts, ...cfg.players.flat()].some((v) => !v) || !game) {
  console.error('genb-tienlen-wire.mjs is run by e2e/genb-local.mjs (E2E_PHASES=cardswire, E2E_CARD_GID 1 or 11)');
  process.exit(2);
}
const MIEN_NAM = cfg.gid === 11;
const POOLS_FROM = 2_000_000_000;
const MOST_ROUNDS = 8;
// What the table keeps showing a result before it waits again (TienLenClock.ResultPhase 6.5 s, InstantWinResultPhase 11 s), and a margin.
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
const lobby = (command, extra = {}) => [6, 'Simms', 'channelPlugin', { cmd: command, aid: '1', gid: cfg.gid, ...extra }];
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

const counts = { rounds: 0, instantWins: 0, moves: 0, chops: 0, freeTricks: 0, ownerWon: 0, ownerLost: 0, resumed: false };
const rounds = [];
// Every socket of the run, the guest's cut one too: [label, uid, socket]. Their frames are the run's artifact, also when it fails.
const sockets = [];

async function main() {
  const profile = await site.profileOf(cfg.profilePath);
  step('the profile names the card socket', typeof profile.server_vg.card_game.uri === 'string');
  const [ownerName, ownerPassword] = cfg.players[0];
  const [guestName, guestPassword] = cfg.players[1];
  const ownerId = idOf(ownerName);
  const guestId = idOf(guestName);
  const balance = goldOf(ownerId);

  // 1. Both in, no lr.
  const ownerSession = await logIn(ownerName, ownerPassword);
  const guestSession = await logIn(guestName, guestPassword);
  const owner = await cardSocket(ownerSession);
  let guest = await cardSocket(guestSession);
  sockets.push(['owner', ownerId, owner], ['guest', guestId, guest]);
  step('both card sockets logged in: cmd 100 of each, its uid the player\'s, no lr', owner.info.uid === ownerId && guest.info.uid === guestId
    && owner.info.lr === undefined && guest.info.lr === undefined);

  // 2. The lobby of the gid.
  let from = owner.card.frames.length;
  owner.card.send(lobby(311));
  const offered = (await owner.card.next(cmd(311), 15_000, from))?.[1]?.b;
  step(`311 (gid ${cfg.gid}): the stakes a new table may take, each one whose hold (${game.holdStakes} stakes) the balance covers`,
    Array.isArray(offered) && offered.length > 0 && offered.every((s) => Number.isInteger(s) && s > 0 && game.holdStakes * s <= balance),
    { stakes: offered, balance });

  from = owner.card.frames.length;
  owner.card.send(lobby(307, { aid: 1, inc: false }));
  const ri = (await owner.card.next(cmd(307), 15_000, from))?.[1]?.ri;
  step(`307 without b or Mu: ri under gid ${cfg.gid}, a pool, two seats, the highest stake 311 offered`,
    ri?.gid === cfg.gid && ri.rid >= POOLS_FROM && ri.Mu === 2 && ri.b === Math.max(...offered), { gid: ri?.gid, b: ri?.b, Mu: ri?.Mu });
  const stake = ri.b;

  const join = async (who, rid) => {
    const at = who.card.frames.length;
    who.card.send([3, 'Simms', rid, '']);
    const answer = await who.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
    const snapshot = await who.card.next(cmd(202), 15_000, at);
    return { answer, snapshot: snapshot?.[1] };
  };
  const rowOk = (row) => row.As && typeof row.As === 'object' && !Array.isArray(row.As) && typeof row.pi === 'boolean' && row.a === '';
  const ownerJoin = await join(owner, ri.rid);
  const tableId = ownerJoin.answer?.[3];
  step('the owner joins the pool: [3,true,0,table,""], then 202 gS 1, each row As, pi and an empty a',
    ownerJoin.answer?.[1] === true && tableId > 0 && tableId < POOLS_FROM && ownerJoin.snapshot?.gS === 1 && ownerJoin.snapshot.ps.every(rowOk), { table: tableId });
  step(`the table is ${game.book} in the books`, query(`SELECT game_id FROM game.card_table WHERE id = ${tableId}`) === String(game.book));

  from = guest.card.frames.length;
  guest.card.send(lobby(307, { aid: 1, inc: false }));
  const guestTicket = (await guest.card.next(cmd(307), 15_000, from))?.[1]?.ri;
  const guestJoin = await join(guest, guestTicket?.rid);
  step('the guest\'s 307 names the same pool, and its join lands at the same table', guestTicket?.rid === ri.rid && guestJoin.answer?.[3] === tableId
    && guestJoin.snapshot?.ps?.length === 2 && guestJoin.snapshot.ps.every(rowOk));

  await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '2', 'the seats\' rows');
  from = owner.card.frames.length;
  owner.card.send(lobby(300));
  const row = ((await owner.card.next(cmd(300), 15_000, from))?.[1]?.rs ?? []).find((r) => r.rid === ri.rid);
  step(`300 (gid ${cfg.gid}): the pool's row under gid ${cfg.gid}, two seated`, row?.gid === cfg.gid && row.uC === 2, { row: row ?? null });

  // 3–6. Rounds.
  await sleep(1_000);
  const seats = { [ownerId]: owner, [guestId]: guest };
  let lastWasInstant = false;
  for (let number = 1; number <= MOST_ROUNDS && !(counts.ownerWon > 0 && counts.ownerLost > 0 && counts.resumed); number++) {
    if (number > 1) await sleep(lastWasInstant ? INSTANT_RESULT_MS : RESULT_MS);
    const accountsBefore = ledgerAccounts(query);
    const roundsBefore = Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`));

    // Ready: the guest's, told to the owner (a ready while the table still shows a result is dropped: asked again), then the owner's.
    let told = null;
    for (let attempt = 0; attempt < 8 && !told; attempt++) {
      from = owner.card.frames.length;
      seats[guestId].card.send(room(tableId, { cmd: 5 }));
      told = await owner.card.next((f) => cmd(5)(f) && f[1].uid === guestId, 2_000, from);
    }
    step(`round ${number}: the guest's ready is told to the owner, {cmd:5, uid}`, Boolean(told));
    // Where each socket of the round starts: its frames of this round are read from there (a socket opened in the round, from 0).
    const roundStart = new Map([[owner, owner.card.frames.length], [seats[guestId], seats[guestId].card.frames.length]]);
    owner.card.send(room(tableId, { cmd: 5 }));
    const firstFrame = await owner.card.next(either(DEAL, FINISH), 15_000, roundStart.get(owner));
    step(`round ${number}: the owner's {cmd:5} starts it: a 250 (or, a win at the deal, a 252)`, Boolean(firstFrame));
    await until(() => Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`)) === roundsBefore + 1, 'the round\'s row');
    const round = query(`SELECT max(id) FROM game.card_round WHERE table_id = ${tableId}`);
    const held = query(`SELECT game_id || ':' || dealt || ':' || hold FROM game.card_round WHERE id = ${round}`);
    step(`round ${number}: held under ${game.book}, two dealt, ${game.holdStakes} stakes a seat`, held === `${game.book}:2:${game.holdStakes * stake}`, { held });

    const record = { number, round, instant: false, moves: 0, chops: 0, freeTricks: 0, cut: false };
    rounds.push(record);
    let finish = null;
    const hands = {};
    if (cmd(FINISH)(firstFrame)) {
      record.instant = true;
      counts.instantWins++;
      finish = firstFrame;
      step(`round ${number}: a win at the deal — one 252 without fP, a row for each seat with its thirteen cards, one whR`,
        !finish[1].fP && finish[1].ps?.length === 2 && finish[1].ps.every((p) => p.cs?.length === 13) && finish[1].ps.filter((p) => p.whR !== undefined).length === 1);
    } else {
      const ownerDeal = firstFrame;
      const guestDeal = await seats[guestId].card.next(cmd(DEAL), 15_000, roundStart.get(seats[guestId]));
      const lpiOk = (deal) => Array.isArray(deal?.[1]?.lpi) && [ownerId, guestId].every((id) => deal[1].lpi.includes(id));
      step(`round ${number}: 250 to each, lpi of both, thirteen cards of its own, tP a seat of the two`, lpiOk(ownerDeal) && lpiOk(guestDeal)
        && ownerDeal[1].cs.length === 13 && guestDeal[1].cs.length === 13 && ownerDeal[1].cs.every((c) => !guestDeal[1].cs.includes(c))
        && [ownerId, guestId].includes(ownerDeal[1].tP?.uid) && ownerDeal[1].tP.uid === guestDeal[1].tP?.uid);
      hands[ownerId] = [...ownerDeal[1].cs];
      hands[guestId] = [...guestDeal[1].cs];
      record.dealt = { [ownerId]: [...hands[ownerId]], [guestId]: [...hands[guestId]] };

      // 4. The play: the owner's socket is the clock — every 251 in order, then the 252.
      let toAct = ownerDeal[1].tP.uid;
      let onTable = null;
      let lastPlayBy = null;
      let freeNext = false;
      let seen = owner.card.frames.indexOf(ownerDeal) + 1;
      const finishAt = Date.now() + 180_000;
      while (!finish && Date.now() < finishAt) {
        // The cut: halfway through, at the owner's turn, the guest's page loses its socket (WHB:345-370), logs in again and is sent back.
        if (!counts.resumed && hands[ownerId].length + hands[guestId].length <= 18 && toAct === ownerId) {
          counts.resumed = true;
          record.cut = true;
          seats[guestId].card.socket.close();
          await sleep(500);
          guest = await cardSocket(guestSession);
          seats[guestId] = guest;
          sockets.push(['guest, back', guestId, guest]);
          roundStart.set(guest, 0);
          const lr = guest.info.lr;
          const at = guest.card.frames.length;
          guest.card.send([3, 'Simms', tableId, '', true]);
          const answer = await guest.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
          const back = (await guest.card.next(cmd(202), 15_000, at))?.[1];
          const ownRow = back?.ps?.find((r) => r.uid === guestId);
          const otherRows = back?.ps?.filter((r) => r.uid !== guestId) ?? [];
          step(`round ${number}: the guest's page back on a new socket: cmd 100 lr {gid:${cfg.gid}, rid, pwd:""}; joined with true; 202 re:true gS 4; its own hand on its own row, no other's cs`,
            JSON.stringify(lr) === JSON.stringify({ gid: cfg.gid, rid: tableId, pwd: '' }) && answer?.[1] === true && answer[3] === tableId
            && back?.re === true && back.gS === 4 && sameCards(ownRow?.cs, hands[guestId]) && otherRows.every((r) => !('cs' in r)),
            { lr, re: back?.re, gS: back?.gS, ownCards: ownRow?.cs?.length ?? null, otherRmC: otherRows.map((r) => r.rmC ?? null) });
        }
        // The move of the seat to act, as its client would read a free trick.
        const free = MIEN_NAM ? freeNext || lastPlayBy === null : lastPlayBy === null || lastPlayBy === toAct;
        const move = chooseMove(hands[toAct], free ? null : onTable, free);
        const mover = seats[toAct];
        const refusedFrom = mover.card.frames.length;
        mover.card.send(room(tableId, move));
        const next = await owner.card.next(either(MOVE, FINISH), 25_000, seen);
        const refusal = mover.card.frames.slice(refusedFrom).find(cmd(1));
        if (refusal) step(`round ${number}: the server took every move the client would make`, false, { move, free, refusal: refusal[1] });
        if (!next) throw new Error('no 251 nor 252 came after a move');
        seen = owner.card.frames.indexOf(next) + 1;
        if (cmd(FINISH)(next)) {
          finish = next;
          break;
        }
        const { fP, tP } = next[1];
        record.moves++;
        counts.moves++;
        const played = Array.isArray(fP?.dCs) && fP.dCs.length > 0;
        if (played) {
          hands[fP.uid] = hands[fP.uid].filter((c) => !fP.dCs.includes(c));
          onTable = fP.dCs;
          lastPlayBy = fP.uid;
        }
        // Each 251: the seat to act with pS 3; a chop names who pays and what it loses, a play that is no chop neither.
        const chop = fP && fP.mX !== undefined;
        if (chop) {
          record.chops++;
          counts.chops++;
        }
        const nR = next[1].nR;
        // At two seats the seat to act leads a free trick exactly after a pass.
        const freeAfter = !played;
        if (nR === true) {
          record.freeTricks++;
          counts.freeTricks++;
        }
        freeNext = nR === true;
        const okFrame = tP?.pS === TO_ACT && [ownerId, guestId].includes(tP.uid) && tP.uid !== fP?.uid
          && (chop ? fP.puid !== undefined && fP.puid !== fP.uid && [ownerId, guestId].includes(fP.puid) && fP.lm === -fP.mX && fP.mX > 0
            : fP?.puid === undefined && fP?.lm === undefined)
          && (MIEN_NAM ? typeof nR === 'boolean' && nR === freeAfter : nR === undefined);
        if (!okFrame) step(`round ${number}: a 251 as the contract says`, false, { frame: next[1], freeAfter });
        toAct = tP.uid;
      }
      step(`round ${number}: every 251 named the seat to act with pS 3, chops their payer and loss, ${MIEN_NAM ? 'nR on every one, true on exactly the free tricks' : 'no nR'}`,
        Boolean(finish), { moves: record.moves, chops: record.chops, freeTricks: record.freeTricks, cut: record.cut });
    }

    // 6. The books.
    const guestFinish = await seats[guestId].card.next(cmd(FINISH), 15_000, roundStart.get(seats[guestId]));
    step(`round ${number}: the 252 to the guest too, the same`, JSON.stringify(guestFinish?.[1]) === JSON.stringify(finish[1]));
    await sleep(500);
    const settled = query(`SELECT game_id || ':' || status FROM game.card_round WHERE id = ${round}`);
    const gold = { [ownerId]: goldOf(ownerId), [guestId]: goldOf(guestId) };
    const net = roundNet(query, round);
    const moved = movedAccounts(accountsBefore, ledgerAccounts(query));
    const rowsTold = [...(finish[1].fP ? [finish[1].fP] : []), ...finish[1].ps].map((p) => ({ uid: p.uid, m: p.m, mX: p.mX }));
    const seatDelta = (id) => net.net.find((a) => a.kind === 'player_main' && a.owner === id)?.delta ?? 0;
    step(`round ${number}: 252 — every m the ledger's balance, every mX the seat's move on the ledger; Settled under ${game.book}; only the two seats and one rake account moved`,
      settled === `${game.book}:2` && rowsTold.length === 2 && rowsTold.every((p) => p.m === gold[p.uid] && p.mX === seatDelta(p.uid))
      && roundMoved(net, moved, [ownerId, guestId]),
      { told: rowsTold, settled, round: net });
    const ownerNet = rowsTold.find((p) => p.uid === ownerId).mX;
    if (ownerNet > 0) counts.ownerWon++;
    if (ownerNet < 0) counts.ownerLost++;
    record.ownerNet = ownerNet;
    counts.rounds++;
    lastWasInstant = record.instant;

    // No frame of the round, before its 252, carried a card the other seat was dealt (K3); each socket saw its own hand.
    if (!record.instant) {
      const leaks = [];
      const ownTold = [];
      for (const [who, start] of roundStart) {
        const [label, id] = sockets.find(([, , s]) => s === who);
        const frames = who.card.frames.slice(start);
        const end = frames.findIndex(cmd(FINISH));
        const other = record.dealt[id === ownerId ? guestId : ownerId];
        let told = 0;
        for (const frame of frames.slice(0, end < 0 ? undefined : end)) {
          for (const holder of holders(frame)) {
            if ((holder.cmd === DEAL || holder.uid === id) && holder.cs.every((c) => !other.includes(c))) told++;
            else leaks.push({ to: id, socket: label, cmd: frame[1]?.cmd ?? frame[0], uid: holder.uid ?? null });
          }
        }
        ownTold.push(told);
      }
      step(`round ${number}: no frame before the 252 carried the other seat's cards, and every socket of the round was told its own hand`,
        leaks.length === 0 && ownTold.every((n) => n > 0), { ownHandsTold: ownTold, leaks: leaks.slice(0, 5) });
    }
  }
  step('the owner\'s seat lost a round and won a round, each 252\'s m its balance on the ledger; the guest was cut and came back',
    counts.ownerWon > 0 && counts.ownerLost > 0 && counts.resumed, counts);

  for (const who of [owner, seats[guestId]]) who.card.send([4, 'Simms', tableId]);
  await sleep(1_000);
  owner.card.socket.close();
  seats[guestId].card.socket.close();
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  if (!(error instanceof StepFailed)) console.log(`FAIL the script stopped: ${String(error?.message ?? error).slice(0, 400)}`);
}
// What each socket was told (not its LogIn answer, cmd 100 nor the pongs).
const captured = sockets.map(([label, id, who]) => ({ socket: label, uid: id, frames: who.card.frames.filter((f) => Array.isArray(f) && f[0] !== 1 && f[0] !== 7 && !cmd(100)(f)) }));
const client = { commit: env.E2E_CLIENT_COMMIT ?? '', table: env.E2E_CLIENT_TABLE ?? '', role: env.E2E_CLIENT_ROLE ?? '' };
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-cardswire-${cfg.gid}.json`),
  JSON.stringify({ portal: cfg.portal, gid: cfg.gid, book: game.book, client, ok, counts, rounds, steps, captured }));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-cardswire gid ${cfg.gid} (${counts.rounds} rounds, ${counts.moves} moves, ${counts.chops} chops, ${counts.freeTricks} nR)`);
process.exit(ok ? 0 : 1);
