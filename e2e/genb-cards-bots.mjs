#!/usr/bin/env node
// Bots beside a person at a generation-B card table WITHOUT a browser (the card bots' generation-B package, step B5; docs/THIET-KE-BOT-GAME-BAI.md
// §9): on the site e2e/genb-local.mjs makes (E2E_PHASES=cardsbots, E2E_CARD_GID 15 or 5), its database migrated through V764 (the game's row
// of game.card_bot_settings on, as the migration left it) and bots made by the worker's create-bots, one player makes the requests the gen B
// client makes, with the site's Origin:
//   1. the run's own admin host: GET /api/admin/card-bots — settings: the rows V764 seeded, on (603, 604, 2002, 2004, 2005, 2007, 2008),
//      Poker's on, Sunwin's off; unstored: Tiến Lên 2001 and 3001, off, with the owner's defaults; the reserve the bots the worker made
//   2. the player logs in and opens /ws/card (cmd 100); 311 (the stakes a new table may take) and a table of its own through the "create a
//      table" popup at the least of them: 308 {aid:1, gid, b, Mu, iJ:true, inc:false, pwd:""}, then [3,"Simms",rid,""] — Liêng's join
//      buying ten stakes, [3,"Simms",rid,"",null,{m}] — and says ready ({cmd:5})
//   3. bots sit beside it: rows of game.card_seat of bot players (identity.player kind 2) at its table, one after another
//   4. a round settled at that table with the player and at least one bot dealt in: every bot's seat had turns and played each itself
//      (turns above 0, machine_turns 0: Cào Rùa's bots turn their cards over, Liêng's bet); the player played nothing. A bot's seat is
//      written as a player's (actor_kind 1, its own login: no code writes 2): a bot is told by its player's kind
//   5. the admin's page again: the bots sitting at the player's table, and the game's rounds with bots today
//   6. the player leaves; its main balance its coins plus its rounds' nets
// Nothing prints a token, a password or an answer: they live in this process's variables alone.
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { cmd, genbSite } from './genb-socket.mjs';

const env = process.env;
const cfg = {
  base: env.BASE_URL,
  portal: env.E2E_PORTAL,
  profilePath: env.E2E_PROFILE_PATH,
  pg: env.E2E_PG,
  psql: env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe',
  player: [env.E2E_USERNAME, env.E2E_PASSWORD],
  artifacts: env.E2E_ARTIFACTS_DIR,
  gid: Number(env.E2E_CARD_GID),
  // The run's own admin host (genb-local.mjs: its database, an admin made for the run): never a portal's.
  admin: { url: env.E2E_ADMIN_URL, user: env.E2E_ADMIN_USER, password: env.E2E_ADMIN_PASSWORD, otpauth: env.E2E_ADMIN_OTPAUTH },
};
// The games a run can sit with bots, by the client's gid: the game in the books, the table's seats, Liêng's chips bought at the join.
const GAMES = {
  15: { book: 604, seats: 9, buyInStakes: null },
  5: { book: 2005, seats: 5, buyInStakes: 10 },
};
const game = GAMES[cfg.gid];
if ([cfg.base, cfg.portal, cfg.profilePath, cfg.pg, cfg.artifacts, ...cfg.player, ...Object.values(cfg.admin)].some((v) => !v) || !game
  || !['127.0.0.1', 'localhost'].includes(new URL(cfg.admin.url).hostname)) {
  console.error('genb-cards-bots.mjs is run by e2e/genb-local.mjs (E2E_PHASES=cardsbots, E2E_CARD_GID 15 or 5)');
  process.exit(2);
}
const GID = cfg.gid;
const BOOK = game.book;
const POOLS_FROM = 2_000_000_000;
const SNAPSHOT = 202;
const BUY_IN = 699;
const READY = 5;
const MAIN = 1; // player_main
const BOT = 2; // identity.player_kind
// V764's rows, on; Sunwin's (V094), off; Poker's (V094, V111), on by V764 while still the seed's.
const SEEDED_ON = [603, 604, 2002, 2004, 2005, 2007, 2008];
const SUNWIN_OFF = [1, 2, 4, 5, 7, 8];
const UNSTORED = [2001, 3001];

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
// A request of the admin's API as its SPA makes it: JSON, its session and CSRF cookies.
async function adminCall(method, pathname, { body, cookies } = {}) {
  const headers = { Accept: 'application/json', Origin: new URL(cfg.admin.url).origin };
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (cookies) headers.Cookie = Object.entries(cookies).map(([k, v]) => `${k}=${v}`).join('; ');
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
    await sleep(500);
  }
}
const sameList = (a, b) => a.length === b.length && a.every((x, i) => x === b[i]);
const record = { gid: GID, book: BOOK };

async function main() {
  // 1. The admin's page as V764 left it.
  const signedIn = await adminCall('POST', '/api/admin/login', { body: { username: cfg.admin.user, password: cfg.admin.password, totp: totp(cfg.admin.otpauth) } });
  const cookies = signedIn.set;
  const page = await adminCall('GET', '/api/admin/card-bots', { cookies });
  const settings = page.body?.settings ?? [];
  const unstored = page.body?.unstored ?? [];
  const on = settings.filter((s) => s.enabled).map((s) => s.gameId).sort((a, b) => a - b);
  const off = settings.filter((s) => !s.enabled).map((s) => s.gameId).sort((a, b) => a - b);
  const bots = Number(query(`SELECT count(*) FROM identity.player WHERE kind = ${BOT}`));
  const botsOf = Object.fromEntries(settings.map((s) => [s.gameId, s.botsPerTable]));
  step('the admin\'s card bots page: V764\'s rows and Poker\'s on, Sunwin\'s off; Tiến Lên 2001 and 3001 unstored, off, with the owner\'s defaults; the reserve the bots made',
    signedIn.http === 200 && page.http === 200 && sameList(on, [6, ...SEEDED_ON]) && sameList(off, SUNWIN_OFF)
      && sameList(unstored.map((s) => s.gameId), UNSTORED) && unstored.every((s) => !s.enabled && s.botsPerTable === 8 && s.listPeak === 40 && s.givePercent === 25)
      && botsOf[603] === 5 && botsOf[604] === 8 && botsOf[2002] === 4 && botsOf[2004] === 3 && botsOf[2005] === 8 && botsOf[2007] === 4 && botsOf[2008] === 3
      && page.body.reserve?.bots === bots && bots > 0,
    { login: signedIn.http, page: page.http, on, off, unstored: unstored.map((s) => s.gameId), botsPerTable: botsOf, reserve: page.body?.reserve ?? null });

  // 2. The player's table of its own, at the least stake offered.
  const [username, password] = cfg.player;
  const playerId = idOf(username);
  const coins = balanceOf(playerId);
  const session = await site.logIn(cfg.profilePath, username, password);
  const socket = await site.cardSocket(cfg.profilePath, session);
  step('the card socket logged in: cmd 100, its uid the player\'s, no lr', socket.info.uid === playerId && socket.info.lr === undefined);
  let from = socket.card.frames.length;
  socket.card.send(lobby(311));
  const offered = (await socket.card.next(cmd(311), 15_000, from))?.[1]?.b;
  step(`311 (gid ${GID}): the stakes a new table may take`, Array.isArray(offered) && offered.length > 0 && offered.every((s) => Number.isInteger(s) && s > 0),
    { stakes: offered });
  const stake = Math.min(...offered);
  from = socket.card.frames.length;
  socket.card.send(lobby(308, { aid: 1, b: stake, Mu: game.seats, iJ: true, inc: false, pwd: '' }));
  const ri = (await socket.card.next(cmd(308), 15_000, from))?.[1]?.ri;
  step(`308 {aid:1, gid:${GID}, b, Mu:${game.seats}, iJ:true, inc:false, pwd:""}: ri under gid ${GID}, a pool, the seats and the stake asked`,
    ri?.gid === GID && ri.rid >= POOLS_FROM && ri.Mu === game.seats && ri.b === stake, { ri: ri ?? null });
  from = socket.card.frames.length;
  const buy = game.buyInStakes === null ? null : game.buyInStakes * stake;
  socket.card.send(buy === null ? [3, 'Simms', ri.rid, ''] : [3, 'Simms', ri.rid, '', null, { m: buy }]);
  const answer = await socket.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, from);
  const snapshot = (await socket.card.next(cmd(SNAPSHOT), 15_000, from))?.[1];
  const bought = buy === null ? null : (await socket.card.next((f) => cmd(BUY_IN)(f) && f[1].uid === playerId, 15_000, from))?.[1];
  const tableId = answer?.[3];
  step(`the player joins it: [3,true,0,table,""], ${BOOK} in the books, 202 its row alone${buy === null ? '' : ', 699 its ten stakes'}`,
    answer?.[1] === true && tableId > 0 && tableId < POOLS_FROM && snapshot?.ps?.length === 1 && (buy === null || bought?.m === buy)
      && query(`SELECT game_id FROM game.card_table WHERE id = ${tableId}`) === String(BOOK),
    { table: tableId ?? null, rows: snapshot?.ps?.length ?? null, chips: bought?.m ?? null });
  record.table = tableId;
  record.stake = stake;
  socket.card.send(room(tableId, { cmd: READY }));

  // 3. Bots beside the player.
  const botsAt = () => Number(query(`SELECT count(*) FROM game.card_seat s JOIN identity.player p ON p.id = s.player_id
                                     WHERE s.table_id = ${tableId} AND s.left_at IS NULL AND p.kind = ${BOT}`));
  const seatedAt = Date.now();
  await until(() => botsAt() > 0, 'a bot at the player\'s table', 60_000);
  step('a bot sits beside the player (game.card_seat, a bot player): the game\'s row of V764 on, its switch open',
    botsAt() > 0, { afterMs: Date.now() - seatedAt, bots: botsAt() });

  // 4. A round settled with the player and a bot dealt in.
  const settledRound = () => query(`SELECT coalesce(min(r.id)::text, '') FROM game.card_round r
                                     WHERE r.table_id = ${tableId} AND r.status = 2
                                       AND EXISTS (SELECT 1 FROM game.card_round_seat rs WHERE rs.round_id = r.id AND rs.player_id = ${playerId})
                                       AND EXISTS (SELECT 1 FROM game.card_round_seat rs JOIN identity.player p ON p.id = rs.player_id
                                                    WHERE rs.round_id = r.id AND p.kind = ${BOT})`);
  await until(() => settledRound() !== '', 'a round settled with the player and a bot', 300_000);
  const roundId = settledRound();
  const seats = query(`SELECT string_agg(concat_ws(':', rs.seat, p.kind, rs.turns, rs.machine_turns, rs.net), ' ' ORDER BY rs.seat)
                         FROM game.card_round_seat rs JOIN identity.player p ON p.id = rs.player_id WHERE rs.round_id = ${roundId}`)
    .split(' ').map((s) => s.split(':').map(Number)).map(([seat, kind, turns, machine, net]) => ({ seat, kind, turns, machine, net }));
  const botSeats = seats.filter((s) => s.kind === BOT);
  record.round = roundId;
  record.seats = seats;
  step(`a round settled with the player and ${botSeats.length} bot(s) dealt in: each bot's seat had turns and played every one itself (machine_turns 0)`,
    botSeats.length > 0 && botSeats.every((s) => s.turns > 0 && s.machine === 0) && seats.filter((s) => s.kind !== BOT).length === 1,
    { round: roundId, seats });

  // 5. The admin's page: the bots at the player's table, the game's rounds with bots today.
  const later = await adminCall('GET', '/api/admin/card-bots', { cookies });
  const sitting = (later.body?.sittings ?? []).filter((s) => s.tableId === tableId);
  const today = (later.body?.today?.games ?? []).find((g) => g.gameId === BOOK);
  step('the admin\'s page: bots sitting at the player\'s table, and the game\'s rounds with a bot dealt in today',
    later.http === 200 && sitting.length > 0 && sitting.every((s) => s.gameId === BOOK && s.waiting === false) && today?.rounds >= 1 && today.bots >= 1,
    { sitting: sitting.length, today: today ?? null });

  // 6. The player leaves.
  socket.card.send([4, 'Simms', tableId]);
  await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND player_id = ${playerId} AND left_at IS NULL`) === '0',
    'the player left', 120_000);
  const nets = Number(query(`SELECT coalesce(sum(rs.net), 0) FROM game.card_round_seat rs JOIN game.card_round r ON r.id = rs.round_id
                              WHERE rs.player_id = ${playerId} AND r.status = 2`));
  step('the player left: its main balance its coins plus its rounds\' nets', balanceOf(playerId) === coins + nets, { coins, nets, balance: balanceOf(playerId) });
  socket.card.socket.close();
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  if (!(error instanceof StepFailed)) console.log(`FAIL the script stopped: ${String(error?.message ?? error).slice(0, 400)}`);
}
const client = { commit: env.E2E_CLIENT_COMMIT ?? '', table: env.E2E_CLIENT_TABLE ?? '', role: env.E2E_CLIENT_ROLE ?? '' };
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-cardsbots-${GID}.json`), JSON.stringify({ portal: cfg.portal, gid: GID, book: BOOK, client, ok, record, steps }));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-cardsbots gid ${GID} (round ${record.round ?? '-'} at table ${record.table ?? '-'})`);
process.exit(ok ? 0 : 1);
