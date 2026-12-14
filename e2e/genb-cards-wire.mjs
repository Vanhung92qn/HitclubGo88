#!/usr/bin/env node
// A round of Sâm (gid 2 on the wire, 2002 in the books) at a gen B portal's card tables WITHOUT a browser (card-table step B2,
// docs/cong/go88/THIET-KE-BAN-CHOI.md; contract docs/cong/go88/HOP-DONG-BAN-CHOI.md): two players make, on the site e2e/genb-local.mjs
// makes, the requests the gen B client makes, in its order, with the site's Origin — the frames of the Hitclub sources, which Go88's repeat
// (HOP-DONG-BAN-CHOI.md §8):
//   1. each logs in (profile, captcha, login) and opens /ws/card with ["jwt", token2]; LogIn: [1,true], cmd 100 without lr
//   2. the lobby of gid 2: 311 (the stakes a new table may take — those the balance covers), 307 without b or Mu (ri under gid 2, a pool),
//      [3,"Simms",rid,""] (TCF:58-86): [3,true,0,table,""] then 202, each row As, pi and an empty a; the second lands at the same table;
//      300: the pool's row under gid 2, two seated
//   3. the guest's {cmd:5}, told to the owner; the owner's {cmd:5} starts (getCmdStart = 5, SamLocRemakeController.ts:177-179): 700 with
//      lpi of both and its own ten cards; both 704 ib:false; the first 703 without fP
//   4. play: a seat whose turn it is leads its highest card when the table's last play is its own (or none), else passes (706)
//   5. halfway, the guest's socket is cut: its page opens a new one with the same login — cmd 100 lr {gid:2, rid, pwd:""} — joins back with true
//      (BS:69-74): [3,true,0,rid,""], 202 re:true gS 4, its own hand on its own row only; it plays on there
//   6. 701: every m the ledger's balance; the round Settled in game.card_round under 2002; no frame before it carried the other's cards
// Nothing prints a token, a password or an answer: they live in this process's variables alone.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { cmd, genbSite, ledgerAccounts, movedAccounts, roundMoved, roundNet } from './genb-socket.mjs';

const env = process.env;
const cfg = {
  base: env.BASE_URL,
  portal: env.E2E_PORTAL,
  profilePath: env.E2E_PROFILE_PATH,
  pg: env.E2E_PG,
  psql: env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe',
  players: [[env.E2E_USERNAME, env.E2E_PASSWORD], [env.E2E_USERNAME2, env.E2E_PASSWORD2]],
  artifacts: env.E2E_ARTIFACTS_DIR,
};
if ([cfg.base, cfg.portal, cfg.profilePath, cfg.pg, cfg.artifacts, ...cfg.players.flat()].some((v) => !v)) {
  console.error('genb-cards-wire.mjs is run by e2e/genb-local.mjs (E2E_PHASES=cardswire)');
  process.exit(2);
}
const SAM = 2;              // the client's gid of Sâm (GameDefine.ts:25)
const SAM_GAME_ID = 2002;   // its game in the books (V572; SocketDialects.SimmsJsonTables)
const POOLS_FROM = 2_000_000_000;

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
const lobby = (command, extra = {}) => [6, 'Simms', 'channelPlugin', { cmd: command, aid: '1', gid: SAM, ...extra }];
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function until(test, what, timeoutMs = 15_000) {
  const deadline = Date.now() + timeoutMs;
  while (!test()) {
    if (Date.now() > deadline) throw new Error(`${what}: not within ${timeoutMs} ms`);
    await sleep(250);
  }
}
const room = (rid, body) => [5, 'Simms', rid, body];

// Every object of a frame, at any depth, that holds cards in a cs.
function holders(node, out = []) {
  if (Array.isArray(node)) node.forEach((n) => holders(n, out));
  else if (node && typeof node === 'object') {
    if (Array.isArray(node.cs)) out.push(node);
    Object.values(node).forEach((n) => holders(n, out));
  }
  return out;
}

async function main() {
  const profile = await site.profileOf(cfg.profilePath);
  step('the profile names the card socket', typeof profile.server_vg.card_game.uri === 'string');
  const [ownerName, ownerPassword] = cfg.players[0];
  const [guestName, guestPassword] = cfg.players[1];
  const ownerId = idOf(ownerName);
  const guestId = idOf(guestName);
  const goldBefore = { [ownerId]: goldOf(ownerId), [guestId]: goldOf(guestId) };

  // 1. Both in, no lr.
  const ownerSession = await logIn(ownerName, ownerPassword);
  const guestSession = await logIn(guestName, guestPassword);
  const owner = await cardSocket(ownerSession);
  let guest = await cardSocket(guestSession);
  // Every socket of the run, the guest's cut one too: what each was told is checked at the end (6).
  const sockets = [[ownerId, owner], [guestId, guest]];
  step('both card sockets logged in: cmd 100 of each, its uid the player\'s, no lr', owner.info.uid === ownerId && guest.info.uid === guestId
    && owner.info.lr === undefined && guest.info.lr === undefined);

  // 2. The lobby of gid 2.
  let from = owner.card.frames.length;
  owner.card.send(lobby(311));
  const stakes = await owner.card.next(cmd(311), 15_000, from);
  const offered = stakes?.[1]?.b;
  step('311 (gid 2): the stakes a new table may take, each covered by the balance at two seats',
    Array.isArray(offered) && offered.length > 0 && offered.every((s) => Number.isInteger(s) && s > 0), { stakes: offered });

  from = owner.card.frames.length;
  owner.card.send(lobby(307, { aid: 1, inc: false }));
  const quick = await owner.card.next(cmd(307), 15_000, from);
  const ri = quick?.[1]?.ri;
  step('307 without b or Mu: ri under gid 2, a pool, two seats, a stake 311 offered', ri?.gid === SAM && ri.rid >= POOLS_FROM && ri.Mu === 2 && offered.includes(ri.b),
    { gid: ri?.gid, b: ri?.b, Mu: ri?.Mu, sid: ri?.sid ?? null });

  const join = async (who, rid) => {
    const at = who.card.frames.length;
    who.card.send([3, 'Simms', rid, '']);
    const answer = await who.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
    const snapshot = await who.card.next(cmd(202), 15_000, at);
    return { answer, snapshot: snapshot?.[1] };
  };
  const ownerJoin = await join(owner, ri.rid);
  const tableId = ownerJoin.answer?.[3];
  const rowOk = (row) => row.As && typeof row.As === 'object' && !Array.isArray(row.As) && typeof row.pi === 'boolean' && row.a === '';
  step('the owner joins the pool: [3,true,0,table,""], then 202 gS 1, each row As, pi and an empty a',
    ownerJoin.answer?.[1] === true && tableId > 0 && tableId < POOLS_FROM && ownerJoin.snapshot?.gS === 1 && ownerJoin.snapshot.ps.every(rowOk), { table: tableId });
  step('the table is Sâm 2002 in the books', query(`SELECT game_id FROM game.card_table WHERE id = ${tableId}`) === String(SAM_GAME_ID));

  from = guest.card.frames.length;
  guest.card.send(lobby(307, { aid: 1, inc: false }));
  const guestQuick = await guest.card.next(cmd(307), 15_000, from);
  const guestJoin = await join(guest, guestQuick?.[1]?.ri?.rid);
  step('the guest\'s 307 names the same pool, and its join lands at the same table', guestQuick?.[1]?.ri?.rid === ri.rid && guestJoin.answer?.[3] === tableId
    && guestJoin.snapshot?.ps?.length === 2 && guestJoin.snapshot.ps.every(rowOk));

  // 300 once the seat book holds both (the table's actor writes it after the join's answer).
  await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '2', 'the seats\' rows');
  from = owner.card.frames.length;
  owner.card.send(lobby(300));
  const list = await owner.card.next(cmd(300), 15_000, from);
  const row = (list?.[1]?.rs ?? []).find((r) => r.rid === ri.rid);
  step('300 (gid 2): the pool\'s row under gid 2, two seated', row?.gid === SAM && row.uC === 2, { row: row ?? null });

  // 3. Ready, start, the deal, the answers — past the quiet the table keeps after a join's 202 (TablePolicy.SnapshotQuiet, 600 ms).
  await sleep(1_000);
  const accountsBefore = ledgerAccounts(query);
  from = owner.card.frames.length;
  guest.card.send(room(tableId, { cmd: 5 }));
  const told = await owner.card.next((f) => cmd(5)(f) && f[1].uid === guestId, 15_000, from);
  step('the guest\'s ready is told to the owner, {cmd:5, uid}', Boolean(told));
  const ownerDealAt = owner.card.frames.length;
  const guestDealAt = guest.card.frames.length;
  owner.card.send(room(tableId, { cmd: 5 }));
  const ownerDeal = await owner.card.next(cmd(700), 15_000, ownerDealAt);
  const guestDeal = await guest.card.next(cmd(700), 15_000, guestDealAt);
  const lpiOk = (deal) => Array.isArray(deal?.[1]?.lpi) && [ownerId, guestId].every((id) => deal[1].lpi.includes(id));
  step('the owner\'s {cmd:5} starts the round: 700 to each, lpi of both, ten cards of its own', lpiOk(ownerDeal) && lpiOk(guestDeal)
    && ownerDeal[1].cs.length === 10 && guestDeal[1].cs.length === 10 && ownerDeal[1].cs.every((c) => !guestDeal[1].cs.includes(c)));
  await until(() => query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`) === '1', 'the round\'s row');
  const round = query(`SELECT id FROM game.card_round WHERE table_id = ${tableId}`);
  step('the round is held in the books under 2002', query(`SELECT game_id || ':' || status FROM game.card_round WHERE id = ${round}`) === `${SAM_GAME_ID}:1`);

  const hands = { [ownerId]: [...ownerDeal[1].cs], [guestId]: [...guestDeal[1].cs] };
  const dealt = { [ownerId]: [...ownerDeal[1].cs], [guestId]: [...guestDeal[1].cs] };
  const seats = { [ownerId]: owner, [guestId]: guest };
  // A 701 at the deal (an instant win) settles the round with no play: still a round, still checked below.
  const instant = await owner.card.next(cmd(701), 1_500, ownerDealAt);
  if (!instant) {
    for (const who of [guest, owner]) who.card.send(room(tableId, { cmd: 704, ib: false }));
  }

  // 4. The play, with the guest's socket cut halfway and the guest back on a new one.
  let lastPlayBy = null;
  let seen = { [ownerId]: ownerDealAt, [guestId]: guestDealAt };
  let cut = false;
  let resumed = null;
  const finishAt = Date.now() + 120_000;
  let finish = instant;
  while (!finish && Date.now() < finishAt) {
    // The turns as the owner's socket reads them: every 703, in order.
    const turn = await owner.card.next(cmd(703), 25_000, seen[ownerId]);
    finish = owner.card.frames.slice(ownerDealAt).find(cmd(701)) ?? null;
    if (finish) break;
    if (!turn) throw new Error('no turn came');
    seen[ownerId] = owner.card.frames.indexOf(turn) + 1;
    const { fP, tP } = turn[1];
    if (fP && Array.isArray(fP.dCs) && fP.dCs.length > 0) {
      lastPlayBy = fP.uid;
      hands[fP.uid] = hands[fP.uid].filter((c) => !fP.dCs.includes(c));
    }
    if (!cut && hands[ownerId].length + hands[guestId].length <= 15 && tP.uid === ownerId) {
      // The guest's page loses its socket while the owner thinks (WHB:345-370): it logs in again, and is sent back to its round.
      cut = true;
      guest.card.socket.close();
      await sleep(500);
      guest = await cardSocket(guestSession);
      sockets.push([guestId, guest]);
      seats[guestId] = guest;
      const lr = guest.info.lr;
      const at = guest.card.frames.length;
      guest.card.send([3, 'Simms', tableId, '', true]);
      const answer = await guest.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
      const back = await guest.card.next(cmd(202), 15_000, at);
      const ownRow = back?.[1]?.ps?.find((r) => r.uid === guestId);
      const otherRows = back?.[1]?.ps?.filter((r) => r.uid !== guestId) ?? [];
      resumed = { lr, answer, re: back?.[1]?.re, gS: back?.[1]?.gS };
      step('the guest\'s page back on a new socket: cmd 100 lr {gid:2, rid, pwd:""}; joined with true; 202 re:true gS 4; its own hand on its own row, no other\'s',
        JSON.stringify(lr) === JSON.stringify({ gid: SAM, rid: tableId, pwd: '' }) && answer?.[1] === true && answer[3] === tableId
        && back?.[1]?.re === true && back[1].gS === 4 && JSON.stringify([...(ownRow?.cs ?? [])].sort()) === JSON.stringify([...hands[guestId]].sort())
        && otherRows.every((r) => !('cs' in r)), resumed);
      seen[guestId] = guest.card.frames.length;
    }
    const mover = seats[tP.uid];
    const mine = hands[tP.uid];
    if (lastPlayBy === null || lastPlayBy === tP.uid) {
      // Its highest card: the twos go first, no round ends on one.
      const card = Math.max(...mine);
      mover.card.send(room(tableId, { cmd: 705, cs: [card] }));
    } else {
      mover.card.send(room(tableId, { cmd: 706 }));
    }
    finish = await owner.card.next(cmd(701), 300, ownerDealAt);
  }
  step('the round ends: 701 to the owner', Boolean(finish), { played: 20 - hands[ownerId].length - hands[guestId].length, cut, instant: Boolean(instant) });
  const guestFinish = await guest.card.next(cmd(701), 15_000, 0);
  step('and to the guest on its socket', Boolean(guestFinish));

  // 5. The books.
  await sleep(500);
  const settled = query(`SELECT game_id || ':' || status FROM game.card_round WHERE id = ${round}`);
  const gold = { [ownerId]: goldOf(ownerId), [guestId]: goldOf(guestId) };
  const told701 = [finish[1].fP, ...finish[1].ps].map((p) => ({ uid: p.uid, m: p.m }));
  const moved = movedAccounts(accountsBefore, ledgerAccounts(query));
  const net = roundNet(query, round);
  step('701: every m the ledger\'s balance; the round Settled under 2002; on the ledger only the two seats and one rake account moved, the loser\'s loss the winner\'s gain plus the rake',
    settled === `${SAM_GAME_ID}:2` && told701.length === 2 && told701.every((p) => p.m === gold[p.uid]) && roundMoved(net, moved, [ownerId, guestId]),
    { told701, settled, goldBefore, goldAfter: gold, round: net, moved });

  // 6. No frame before the 701 carried a card of the other's hand (K3).
  // It must have seen hands to say none leaked: each socket its own 700 (or 202 of the resume) — the cut one and the new one alike.
  const leaks = [];
  const own = [];
  for (const [id, who] of sockets) {
    const end = who.card.frames.findIndex(cmd(701));
    const other = dealt[id === ownerId ? guestId : ownerId];
    let told = 0;
    for (const frame of who.card.frames.slice(0, end < 0 ? undefined : end)) {
      for (const holder of holders(frame)) {
        // A cs is a hand: the receiver's own (its 700, its row), and no card the other seat was dealt.
        if ((holder.cmd === 700 || holder.uid === id) && holder.cs.every((c) => !other.includes(c))) told++;
        else leaks.push({ to: id, cmd: frame[1]?.cmd ?? frame[0], uid: holder.uid ?? null });
      }
    }
    own.push(told);
  }
  step('no frame before the 701 carried the other seat\'s cards, and every socket was told its own hand', leaks.length === 0 && own.every((n) => n > 0),
    { ownHandsTold: own, leaks: leaks.slice(0, 5) });

  // The frames each socket was told, for the run's artifact (not its LogIn answer nor cmd 100).
  captured = sockets.map(([id, who], i) => ({ socket: i === 2 ? 'guest, back' : id === ownerId ? 'owner' : 'guest', uid: id,
    frames: who.card.frames.filter((f) => Array.isArray(f) && f[0] !== 1 && !cmd(100)(f)) }));
  for (const who of [owner, guest]) {
    who.card.send([4, 'Simms', tableId]);
  }
  await sleep(1_000);
  owner.card.socket.close();
  guest.card.socket.close();
}

let ok = true;
let captured = null;
try {
  await main();
} catch (error) {
  ok = false;
  if (!(error instanceof StepFailed)) console.log(`FAIL the script stopped: ${String(error?.message ?? error).slice(0, 400)}`);
}
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-cardswire.json`), JSON.stringify({ portal: cfg.portal, ok, steps, captured }));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-cardswire`);
process.exit(ok ? 0 : 1);
