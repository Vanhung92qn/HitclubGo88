#!/usr/bin/env node
// A round of Xóc Đĩa 2009 (the client's gid 9 on the gen B wire: seven gates, docs/cong/go88/HOP-DONG-XOC-DIA.md) at a gen B portal's house
// room WITHOUT a browser (card games 2, step XC3): three players make, on the site e2e/genb-local.mjs makes (E2E_PHASES=xocdia-wire), the
// requests the gen B client makes, with the site's Origin:
//   1. each logs in and opens /ws/card; cmd 100 without lr
//   2. the lobby of gid 9 (§2.1, the owner's rooms of 18/12): 300 the ten rooms, each a row of gid 9 and a room of 2009 — the four house
//      rooms Long, Hổ, Sư, Phụng (rooms 6 to 9) Mu 1001 to 1004, b 1,000, mM 0, none above the client's VIP stake; the six tables Mu 9,
//      mM ten times the stake —, hpwd false, no jpa; 307 the highest table whose least money the gold covers; Sunwin's own room of the
//      same table (gid 9's range) refused, "Phòng không tồn tại"
//   3. two join the 1,000 table: [3,true,0,rid,""] and the 202 (§4) — Mu 9, b, seven ets, the five chips, its own row first with its
//      name, tr booleans beside trd, no rsB while bets are taken, no md5 (a table shows none)
//   4. a round from its 904: the run's own admin host (never a portal's) sets the room's next result — two white, Chẵn and Sấp Đôi win —
//      by the admin's API (login with the run's TOTP, POST /api/admin/games/2009/xocdia-result?room=1). The first bets 900 on Sấp Đôi
//      (eid 6) and 909 on Chẵn and Lẻ in one request; the second 900 on 4 Đỏ and a 909 its gold cannot cover, refused whole: one cmd 1,
//      no bet written, its gold untouched. The second writes a chat line: 102 to the first with its uid, the line and its name (dn); the
//      first asks 915: the room's people, itself first, tC their number. The second is told the first's chips by uid in 901, no name
//   5. the 907 (§8): rt 2, ew [{eid 2},{eid 6}], each bettor's row by uid — its gold the ledger's and wm the paytable's, the stake in:
//      1,000 × 2.64 + 1,000 × 1.98 for the first, 0 for the second; no frame from the 904 to the 907 carried the result (§12). A third
//      joins with the bowl open: 202 rsB 2, the soi cầu ending true and 2
//   6. the books: the round settled with the coins set, the set result applied to it and gone from the admin's page, the bets and
//      positions as made, every main balance to the coin
//   7. MD5 at Hổ (§4.1): the third leaves the table for Hổ — 202 Mu 1002, b 1,000, the thirteen chips —, and of Hổ's next round the 904
//      tells the round's md5 (the database's), nothing from it to the 907 carries rt, rs or rsmd5, and the 907's rsmd5 is the round's
//      coins and key, what hashes to that md5; then the three leave. genb-local.mjs reconciles the books after the phase.
// Nothing prints a token, a password or an answer: they live in this process's variables alone.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { cmd, genbSite } from './genb-socket.mjs';

const env = process.env;
const cfg = {
  base: env.BASE_URL,
  portal: env.E2E_PORTAL,
  profilePath: env.E2E_PROFILE_PATH,
  pg: env.E2E_PG,
  psql: env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe',
  players: [[env.E2E_USERNAME, env.E2E_PASSWORD], [env.E2E_USERNAME2, env.E2E_PASSWORD2], [env.E2E_USERNAME3, env.E2E_PASSWORD3]],
  artifacts: env.E2E_ARTIFACTS_DIR,
  // The run's own admin host (genb-local.mjs: its database, an admin made for the run): never a portal's.
  admin: { url: env.E2E_ADMIN_URL, user: env.E2E_ADMIN_USER, password: env.E2E_ADMIN_PASSWORD, otpauth: env.E2E_ADMIN_OTPAUTH },
};
if ([cfg.base, cfg.portal, cfg.profilePath, cfg.pg, cfg.artifacts, ...cfg.players.flat(), ...Object.values(cfg.admin)].some((v) => !v)
  || !['127.0.0.1', 'localhost'].includes(new URL(cfg.admin.url).hostname)) {
  console.error('genb-xocdia-wire.mjs is run by e2e/genb-local.mjs (E2E_PHASES=xocdia-wire)');
  process.exit(2);
}
// The client's gid and the game in the books (HouseRooms.ForWire, SimmsJsonHouses 9 → 2009); its rooms HouseRoomId.Of(2009, i), Sunwin's
// classic rooms HouseRoomId.Of(9, i).
const GID = 9;
const BOOK = 2009;
const roomOf = (game, index) => 2_100_000_000 + game * 10_000 + index;
// The six tables' stakes (XocDiaSevenGatesWire.Stakes; rooms 0 to 5), the table played and its chips (1, 5, 10, 50, 100 × the stake,
// HOP-DONG §13); a table's nine seats and its least money, ten times its stake (§2.1).
const STAKES = [100, 1_000, 5_000, 10_000, 50_000, 100_000];
const TABLE = 1;
const STAKE = STAKES[TABLE];
const RID = roomOf(BOOK, TABLE);
const TABLE_SEATS = 9;
const LEAST_MONEY = (stake) => 10 * stake;
// The four house rooms, rooms 6 to 9 in the order the client paints them (XocDiaSevenGatesHouse): Mu 1001 + their place, b 1,000, mM 0,
// Tứ Linh's thirteen chips (XocDiaSevenGatesWire.HouseChips). Hổ, Sư and Phụng show MD5 (§4.1). No "bàn chung" row's b above the client's
// banVipMinBet, 4,000 (GameConfigManager.ts:272): it would wake the iconVip spine, drawn whole over the row.
const HOUSES = ['Long', 'Hổ', 'Sư', 'Phụng'];
const FIRST_HOUSE = 6;
const HOUSE_STAKE = 1_000;
const HOUSE_CHIPS = [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000, 50_000_000, 100_000_000, 500_000_000];
const VIP_LEAST = 4_000;
const TIGER = FIRST_HOUSE + 1;
const MD5 = /^[0-9a-f]{32}$/;
const GATES = 7;
// The commands of the room (XocDiaSevenGatesWire; the client's XocDiaController) and of every table (TableWire).
const SNAPSHOT = 202;
const START = 904;
const BET = 900;
const REBET = 909;
const OTHERS = 901;
const FINISH = 907;
const PEOPLE = 915;
const CHAT = 102;
const ERROR = 1;
const BETTING = 4;
const NO_SUCH_ROOM = 'Phòng không tồn tại';
const MAIN = 1; // player_main
// The result the admin sets: four coins, 0 red and 1 white — two white, rt 2: Chẵn (eid 2) and Sấp Đôi (eid 6) win.
const SET = [1, 1, 0, 0];
const RT = 2;
// What the paytable pays back, the stake in (Games.XocDia/Paytable.cs): Sấp Đôi 2.64, Chẵn 1.98.
const PAID = { 6: (STAKE * 26_400) / 10_000, 2: (STAKE * 19_800) / 10_000 };
const SHAKING_MS = 3_300;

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

// RFC 6238 with the otpauth URI's own parameters (SHA1, 6 digits, 30 s unless it says otherwise), as genb-poker-wire.mjs makes a code.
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

const lobby = (command, extra = {}) => [6, 'Simms', 'channelPlugin', { cmd: command, aid: '1', gid: GID, ...extra }];
const room = (body) => [5, 'Simms', RID, body];
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function until(test, what, timeoutMs = 15_000) {
  const deadline = Date.now() + timeoutMs;
  while (!test()) {
    if (Date.now() > deadline) throw new Error(`${what}: not within ${timeoutMs} ms`);
    await sleep(250);
  }
}
const answerOf = (type) => (f) => Array.isArray(f) && f[0] === type;
const isBool = (v) => v === true || v === false;
// The words a frame of the round must never carry before the 907 (§12): the result, the open bowl, MD5's commitment.
const LEAKS = ['"rt"', '"rsB"', '"md5"', '"rsmd5"', '"rs"'];

// Every socket of the run: [label, uid, socket].
const sockets = [];
let record = {};

async function join(who, rid) {
  const at = who.card.frames.length;
  who.card.send([3, 'Simms', rid, '']);
  const answer = await who.card.next(answerOf(3), 15_000, at);
  const snapshot = answer?.[1] === true ? (await who.card.next(cmd(SNAPSHOT), 15_000, at))?.[1] : null;
  return { answer, snapshot };
}

async function main() {
  const profile = await site.profileOf(cfg.profilePath);
  step('the profile names the card socket', typeof profile.server_vg.card_game.uri === 'string');
  const ids = cfg.players.map(([name]) => idOf(name));
  const [aId, bId, cId] = ids;
  const names = Object.fromEntries(ids.map((id) => [id, query(`SELECT display_name FROM identity.player WHERE id = ${id}`)]));
  const coins = ids.map((id) => balanceOf(id));
  const connected = [];
  for (const [name, password] of cfg.players) connected.push(await site.cardSocket(cfg.profilePath, await site.logIn(cfg.profilePath, name, password)));
  const [a, b, c] = connected;
  ['bettor', 'rebettor', 'late'].forEach((label, i) => sockets.push([label, ids[i], connected[i]]));
  step('three card sockets logged in: cmd 100 of each, its uid the player\'s, no lr',
    connected.every((s, i) => s.info.uid === ids[i] && s.info.lr === undefined));

  // 2. The lobby of gid 9.
  let from = a.card.frames.length;
  a.card.send(lobby(300));
  const rows = (await a.card.next(cmd(300), 15_000, from))?.[1]?.rs ?? [];
  const tableRow = (r, i) => r.rid === roomOf(BOOK, i) && r.b === STAKES[i] && r.Mu === TABLE_SEATS && r.mM === LEAST_MONEY(STAKES[i]);
  const houseRow = (r, h) => r.rid === roomOf(BOOK, FIRST_HOUSE + h) && r.b === HOUSE_STAKE && r.Mu === 1001 + h && r.mM === 0;
  step('300 (gid 9): ten rows of gid 9, rooms of 2009 — the six tables Mu 9, mM ten times the stake; Long, Hổ, Sư, Phụng Mu 1001 to 1004, b 1,000, mM 0 — hpwd false, no jpa, no house row above the VIP stake',
    rows.length === STAKES.length + HOUSES.length
      && rows.every((r, i) => r.gid === GID && r.hpwd === false && !('jpa' in r) && (i < FIRST_HOUSE ? tableRow(r, i) : houseRow(r, i - FIRST_HOUSE)))
      && rows.filter((r) => r.Mu >= 1_000).every((r) => r.b <= VIP_LEAST),
    { rows: rows.map((r) => ({ gid: r.gid, rid: r.rid, b: r.b, Mu: r.Mu, mM: r.mM, uC: r.uC })) });
  from = a.card.frames.length;
  a.card.send(lobby(307, { aid: 1, inc: false }));
  const ri = (await a.card.next(cmd(307), 15_000, from))?.[1]?.ri;
  const covered = STAKES.filter((s) => LEAST_MONEY(s) <= coins[0]);
  step('307 (gid 9): the highest table whose least money the gold covers', ri?.gid === GID && ri.rid === roomOf(BOOK, STAKES.indexOf(Math.max(...covered))) && ri.b === Math.max(...covered),
    { ri: ri ?? null });
  const sunwins = await join(a, roomOf(GID, TABLE));
  step('Sunwin\'s own room of the same table (gid 9\'s range): refused, "Phòng không tồn tại" — no room of this wire',
    sunwins.answer?.[1] === false && sunwins.answer[4] === NO_SUCH_ROOM, { answer: sunwins.answer ?? null });

  // 3. Two join the 1,000 table.
  const joins = [await join(a, RID), await join(b, RID)];
  const shownOk = (shown, id) => shown && shown.Mu === TABLE_SEATS && shown.b === STAKE && !('md5' in shown) && !('rs' in shown) && Array.isArray(shown.ets) && shown.ets.length === GATES
    && JSON.stringify(shown.coins) === JSON.stringify([1, 5, 10, 50, 100].map((k) => k * STAKE)) && shown.ps?.[0]?.uid === id
    && shown.ps[0].dn === names[id] && 'a' in shown.ps[0] && Array.isArray(shown.tr) && shown.tr.every(isBool)
    && Array.isArray(shown.trd) && shown.trd.length === shown.tr.length && (shown.gS !== BETTING || !('rsB' in shown));
  step('two join the 1,000 table: [3,true,0,rid,""] each; 202 Mu 9, b, no md5, seven ets, the five chips, its own row first with its name, tr booleans beside trd, no rsB while betting',
    joins.every((j, i) => j.answer?.[1] === true && j.answer[3] === RID && j.answer[4] === '' && shownOk(j.snapshot, ids[i])),
    { gS: joins.map((j) => j.snapshot?.gS ?? null), tTU: joins.map((j) => j.snapshot?.tTU ?? null), tr: joins[0].snapshot?.tr?.length ?? null });

  // 4. A round from its 904: the admin sets the room's next result before its first bet.
  const startAt = a.card.frames.length;
  const bStartAt = b.card.frames.length;
  const started = await a.card.next(cmd(START), 40_000, startAt);
  step('904: a round opens', JSON.stringify(started?.[1]) === JSON.stringify({ cmd: START }), { frame: started?.[1] ?? null });
  const openedAt = Date.now();
  const roundFrom = a.card.frames.indexOf(started);
  // The second socket's own 904, waited for: it may reach it a moment after the first.
  const bStarted = await b.card.next(cmd(START), 10_000, bStartAt);
  step('904 to the second socket too', Boolean(bStarted));
  const bRoundFrom = b.card.frames.indexOf(bStarted);
  const roundId = query(`SELECT max(id) FROM game.xocdia_round WHERE game_id = ${BOOK} AND room = ${TABLE} AND status = 1`);
  const signedIn = await adminCall('POST', '/api/admin/login', { body: { username: cfg.admin.user, password: cfg.admin.password, totp: totp(cfg.admin.otpauth) } });
  const adminCookies = signedIn.set;
  const [coin1, coin2, coin3, coin4] = SET;
  const setResult = await adminCall('POST', `/api/admin/games/${BOOK}/xocdia-result?room=${TABLE}`,
    { body: { coin1, coin2, coin3, coin4, note: 'genb-xocdia-wire' }, cookies: adminCookies });
  const pending = setResult.body?.result;
  step('the run\'s own admin: signed in with its TOTP; the room\'s next result set to two white — 200, pending',
    signedIn.http === 200 && Boolean(adminCookies[CSRF]) && setResult.http === 200 && pending?.room === TABLE
      && [pending.coin1, pending.coin2, pending.coin3, pending.coin4].join() === SET.join(),
    { login: signedIn.http, set: setResult.http, result: pending ?? null });
  record = { round: roundId, room: RID };
  await sleep(Math.max(0, SHAKING_MS - (Date.now() - openedAt)));

  // The bettor: 900 on Sấp Đôi, then 909 on Chẵn and Lẻ in one request.
  from = a.card.frames.length;
  a.card.send(room({ cmd: BET, eid: 6, v: STAKE }));
  const bet = (await a.card.next(cmd(BET), 10_000, from))?.[1];
  step('900 on Sấp Đôi (eid 6, the seventh gate): {eid, b, m, teb 0}, m the gold less the chip',
    JSON.stringify(bet) === JSON.stringify({ cmd: BET, eid: 6, b: STAKE, m: coins[0] - STAKE, teb: 0 }), { answer: bet ?? null });
  from = a.card.frames.length;
  a.card.send(room({ cmd: REBET, b: [{ eid: 2, v: STAKE }, { eid: 5, v: STAKE }] }));
  const rebet = (await a.card.next(cmd(REBET), 10_000, from))?.[1];
  step('909 on Chẵn and Lẻ in one request: answered as one, {m, ets:[{eid, b, teb 0}]} in the order asked',
    JSON.stringify(rebet) === JSON.stringify({ cmd: REBET, m: coins[0] - 3 * STAKE, ets: [{ eid: 2, b: STAKE, teb: 0 }, { eid: 5, b: STAKE, teb: 0 }] }),
    { answer: rebet ?? null });

  // The rebettor: 900 on 4 Đỏ, then a 909 its gold cannot cover, refused whole.
  from = b.card.frames.length;
  b.card.send(room({ cmd: BET, eid: 0, v: STAKE }));
  const bBet = (await b.card.next(cmd(BET), 10_000, from))?.[1];
  step('900 on 4 Đỏ (eid 0)', JSON.stringify(bBet) === JSON.stringify({ cmd: BET, eid: 0, b: STAKE, m: coins[1] - STAKE, teb: 0 }), { answer: bBet ?? null });
  const betRows = (id) => query(`SELECT count(*) FROM game.xocdia_bet WHERE round_id = ${roundId} AND player_id = ${id}`);
  const rowsBefore = betRows(bId);
  const big = Math.ceil(coins[1] / 2);
  from = b.card.frames.length;
  b.card.send(room({ cmd: REBET, b: [{ eid: 1, v: big }, { eid: 3, v: big }] }));
  const refused = (await b.card.next(cmd(ERROR), 10_000, from))?.[1];
  await sleep(1_000);
  step('a 909 the gold cannot cover whole: one cmd 1 with words, no 909, no bet written, the gold as it was',
    typeof refused?.mgs === 'string' && refused.mgs.length > 0 && !b.card.frames.slice(from).some(cmd(REBET))
      && betRows(bId) === rowsBefore && rowsBefore === '1' && balanceOf(bId) === coins[1] - STAKE,
    { mgs: refused?.mgs ?? null, rows: betRows(bId) });

  // A chat line: under its writer's name (dn, the chat log's).
  const LINE = 'chào bàn 2009';
  from = a.card.frames.length;
  b.card.send(room({ cmd: CHAT, mgs: LINE }));
  const line = (await a.card.next((f) => cmd(CHAT)(f) && f[1].uid === bId, 10_000, from))?.[1];
  step('102: the line told to the table with its writer\'s uid, the line and its name', JSON.stringify(line) === JSON.stringify({ cmd: CHAT, uid: bId, mgs: LINE, dn: names[bId] }),
    { line: line ?? null });

  // 915: the room's people.
  from = a.card.frames.length;
  a.card.send(room({ cmd: PEOPLE, pS: 50, pI: 0 }));
  const people = (await a.card.next(cmd(PEOPLE), 10_000, from))?.[1];
  const uids = people?.ps?.map((p) => p.uid) ?? [];
  step('915: the room\'s people, the asker first, each with uid, dn, m and a; tC their number',
    uids[0] === aId && uids.includes(bId) && people.tC === people.ps.length && people.ps.every((p) => typeof p.dn === 'string' && Number.isInteger(p.m) && 'a' in p),
    { uids, tC: people?.tC ?? null });

  // 901: the rebettor is told the bettor's chips by uid, never its name.
  const held = {};
  let othersFrame = null;
  for (let at = bRoundFrom; Object.keys(held).length < 3;) {
    othersFrame = await b.card.next((f) => cmd(OTHERS)(f) && (f[1].ps ?? []).some((p) => p.uid === aId), 15_000, at);
    if (!othersFrame) break;
    at = b.card.frames.indexOf(othersFrame) + 1;
    const row = othersFrame[1].ps.find((p) => p.uid === aId);
    if ('dn' in row) break;
    for (const s of row.b ?? []) held[s.eid] = s.v;
  }
  step('901: the bettor\'s chips by uid, the totals of each gate, no name; seven ets',
    JSON.stringify(held) === JSON.stringify({ 2: STAKE, 5: STAKE, 6: STAKE }) && othersFrame?.[1]?.ets?.length === GATES
      && !othersFrame[1].ps.some((p) => 'dn' in p), { held, ets: othersFrame?.[1]?.ets ?? null });

  // 5. The 907.
  const finishFrame = await a.card.next(cmd(FINISH), 40_000, roundFrom);
  const finish = finishFrame?.[1];
  const bFinish = (await b.card.next(cmd(FINISH), 5_000, bRoundFrom))?.[1];
  const paid = Object.fromEntries((finish?.ps ?? []).map((p) => [p.uid, p]));
  const aWon = PAID[6] + PAID[2];
  step('907: rt 2, ew Chẵn and Sấp Đôi, each bettor\'s row by uid — m its gold, wm what came back, the stake in — no dn; one frame for both',
    finish?.rt === RT && JSON.stringify([...finish.ew].sort((x, y) => x.eid - y.eid)) === JSON.stringify([{ eid: 2 }, { eid: 6 }])
      && finish.ps.length === 2 && paid[aId]?.m === coins[0] - 3 * STAKE + aWon && paid[aId].wm === aWon
      && paid[bId]?.m === coins[1] - STAKE && paid[bId].wm === 0 && finish.ps.every((p) => !('dn' in p))
      && JSON.stringify(bFinish) === JSON.stringify(finish),
    { rt: finish?.rt ?? null, ew: finish?.ew ?? null, ps: finish?.ps ?? null });
  const leaked = [[a, roundFrom], [b, bRoundFrom]].flatMap(([who, at]) => who.card.frames.slice(at, who.card.frames.findIndex((f, i) => i >= at && cmd(FINISH)(f))))
    .map((f) => JSON.stringify(f)).filter((text) => LEAKS.some((word) => text.includes(word)));
  const counted = [[a, roundFrom], [b, bRoundFrom]].reduce((n, [who, at]) => n + who.card.frames.findIndex((f, i) => i >= at && cmd(FINISH)(f)) - at, 0);
  step('no frame from the 904 to the 907, on either socket, carried rt, rsB, rs or md5', leaked.length === 0 && counted > 4, { frames: counted, leaked: leaked.slice(0, 3) });

  // A third joins with the bowl open.
  const opened = await join(c, RID);
  const shown = opened.snapshot;
  step('a join with the bowl open: 202 rsB 2, the soi cầu ending true and 2, not betting',
    opened.answer?.[1] === true && shown?.rsB === RT && shown.tr.at(-1) === true && shown.trd.at(-1) === RT && shown.gS !== BETTING,
    { gS: shown?.gS ?? null, rsB: shown?.rsB ?? null, tr: shown?.tr?.slice(-3) ?? null, trd: shown?.trd?.slice(-3) ?? null });

  // 6. The books.
  await until(() => query(`SELECT status FROM game.xocdia_round WHERE id = ${roundId}`) === '3', 'the round settled', 20_000);
  const letters = `(VALUES (${aId}, 'A'), (${bId}, 'B')) AS l(id, letter)`;
  const betsWritten = query(`SELECT string_agg(format('%s:%s:%s', l.letter, b.gate, b.amount), ' ' ORDER BY l.letter, b.gate) FROM game.xocdia_bet AS b JOIN ${letters} ON l.id = b.player_id WHERE b.round_id = ${roundId}`);
  const positions = query(`SELECT string_agg(format('%s:%s:%s', l.letter, p.stake, p.returned), ' ' ORDER BY l.letter) FROM game.xocdia_round_player AS p JOIN ${letters} ON l.id = p.player_id WHERE p.round_id = ${roundId}`);
  const laid = query(`SELECT concat_ws(',', coin1, coin2, coin3, coin4) FROM game.xocdia_round WHERE id = ${roundId}`);
  const applied = query(`SELECT concat_ws('|', status, applied_round_id) FROM game.xocdia_result_override WHERE game_id = ${BOOK} AND room = ${TABLE} ORDER BY id DESC LIMIT 1`);
  const page = await adminCall('GET', `/api/admin/games/${BOOK}/xocdia-result?room=${TABLE}`, { cookies: adminCookies });
  step('the books: the round settled with the coins set, the set result applied to it and gone from the admin\'s page; the bets and positions as made',
    laid === SET.join(',') && applied === `2|${roundId}` && page.http === 200 && page.body?.result === null
      && betsWritten === `A:2:${STAKE} A:5:${STAKE} A:6:${STAKE} B:0:${STAKE}` && positions === `A:${3 * STAKE}:${aWon} B:${STAKE}:0`,
    { laid, applied, page: page.body ?? null, bets: betsWritten, positions });
  step('every main balance to the coin: the bettor its coins and what it won less its stake, the rebettor less its chip, the late one untouched',
    balanceOf(aId) === coins[0] - 3 * STAKE + aWon && balanceOf(bId) === coins[1] - STAKE && balanceOf(cId) === coins[2],
    { moved: ids.map((id, i) => balanceOf(id) - coins[i]) });

  // 7. MD5 at Hổ: the third leaves the table for Hổ and watches its next round.
  const leave = async (who, rid) => {
    const at = who.card.frames.length;
    who.card.send([4, 'Simms', rid]);
    return (await who.card.next(answerOf(4), 10_000, at))?.[1];
  };
  const leftTable = await leave(c, RID);
  const atTiger = await join(c, roomOf(BOOK, TIGER));
  const tigerShown = atTiger.snapshot;
  step('the third leaves the table for Hổ: [4,true], [3,true]; 202 Mu 1002, b 1,000, Tứ Linh\'s thirteen chips; md5 32 hex digits when a round is on, rs only with its bowl open',
    leftTable === true && atTiger.answer?.[1] === true && tigerShown?.Mu === 1002 && tigerShown.b === HOUSE_STAKE
      && JSON.stringify(tigerShown.coins) === JSON.stringify(HOUSE_CHIPS) && (!('md5' in tigerShown) || MD5.test(tigerShown.md5))
      && (tigerShown.gS !== BETTING || !('rs' in tigerShown)) && (!('rs' in tigerShown) || 'rsB' in tigerShown),
    { gS: tigerShown?.gS ?? null, md5: tigerShown?.md5 ?? null, rs: 'rs' in (tigerShown ?? {}) });
  const tigerFrom = c.card.frames.length;
  const tigerStart = await c.card.next(cmd(START), 40_000, tigerFrom);
  const tigerMd5 = tigerStart?.[1]?.md5;
  const tigerRound = MD5.test(tigerMd5 ?? '')
    ? query(`SELECT id FROM game.xocdia_round WHERE game_id = ${BOOK} AND room = ${TIGER} AND md5 = '${tigerMd5}'`) : '';
  const tigerFinish = (await c.card.next(cmd(FINISH), 40_000, c.card.frames.indexOf(tigerStart) + 1))?.[1];
  const reveal = tigerFinish?.rsmd5 ?? '';
  const tigerEnd = c.card.frames.findIndex((f, i) => i > c.card.frames.indexOf(tigerStart) && cmd(FINISH)(f));
  const tigerLeaks = c.card.frames.slice(c.card.frames.indexOf(tigerStart) + 1, tigerEnd).map((f) => JSON.stringify(f))
    .filter((text) => ['"rt"', '"rsB"', '"rsmd5"', '"rs"'].some((word) => text.includes(word)));
  const laidReveal = tigerRound ? query(`SELECT format('%s-%s-%s-%s|%s', coin1, coin2, coin3, coin4, result_key) FROM game.xocdia_round WHERE id = ${tigerRound}`) : '';
  const hashed = /^[01]-[01]-[01]-[01]\|[0-9A-Za-z]{32}$/.test(reveal) ? query(`SELECT md5('${reveal}')`) : '';
  step('Hổ\'s next round: 904 md5 the round\'s in the database; nothing until the 907 carries rt, rs or rsmd5; 907 rsmd5 the round\'s coins and key, md5(rsmd5) the md5 told, its coins rt',
    Boolean(tigerRound) && tigerLeaks.length === 0 && reveal === laidReveal && hashed === tigerMd5
      && tigerFinish.rt === reveal.slice(0, 7).split('-').reduce((n, coin) => n + Number(coin), 0),
    { md5: tigerMd5 ?? null, round: tigerRound || null, leaked: tigerLeaks.slice(0, 3), rsmd5: reveal || null, rt: tigerFinish?.rt ?? null });

  // The three leave.
  const leaves = [await leave(a, RID), await leave(b, RID), await leave(c, roomOf(BOOK, TIGER))];
  step('the three leave their rooms: [4,true] each', leaves.every((x) => x === true), { leaves });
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
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-xocdia-wire.json`),
  JSON.stringify({ portal: cfg.portal, gid: GID, book: BOOK, client, ok, record, steps, captured }));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-xocdia-wire (${steps.filter((s) => s.ok).length} steps)`);
process.exit(ok ? 0 : 1);
