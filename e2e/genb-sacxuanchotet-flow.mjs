#!/usr/bin/env node
// Sắc Xuân Chợ Tết (the lobby's tile kts_9906, the game 622 in the books; docs/cong/go88/HOP-DONG-SAC-XUAN-CHO-TET.md) through a
// gen B portal's client: the patched web build, on the site e2e/genb-local.mjs makes (phase sacxuanchotet-flow), in a phone's
// Chromium held landscape, driven through the client's own components, as e2e/genb-ngokhong-flow.mjs drives 621's.
// 🔴 The version's own shapes, which no flow before it walks: a diamond of SIX reels [2,3,4,4,3,2] - eighteen cells, not a
// rectangle - paid ALL WAYS FROM BOTH ENDS and multiplied by two mascots, a cat on the left that eats the red envelopes and a
// tiger on the right that eats the gold pouches.
//   1. 622's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's
//      answer read from the test database); the lobby's balance = the ledger's
//   2. the lobby's keyed jackpot frame (10000, JsKt - SlotFrames.LobbyKeyedJackpots): kts_9906 carries SEVEN keys, 9906_1_GRAND to
//      9906_7_GRAND, each the ledger's pool of that bet level - the tile's bet tabs read four of them (1, 2, 3 and 5; they skip 4)
//      and jackpotConfig.json the other three, so every level is told (HOP-DONG-SAC-XUAN-CHO-TET.md §7, Cc30LobbyTiles)
//   3. the tile kts_9906: the bundle ktek_slot_9906 and its scene g9906; the cc30 socket on the site (socket.io 2, /socket.io/);
//      the join sent as `jg` and answered under the SHORT keys - exD.mb = the seven-rung ladder, exD.ed = "bw:20;50;80",
//      exD.metaDataUser.currentWalletAmount = the ledger, gCN = the channel, jp = the seven pools; the channel's jud; the wallet
//      label = the ledger, the bet labels the rung's stake and its coin
//   4. a paid spin that pays nothing, as an operator orders it: `ng` {bId:"10".."70"} answered by state-updated whose body is the
//      step ITSELF (nothing under "9906"), eighteen names in mx, no `ss` on a fresh spin and no `pro` ever, the session in the
//      books, the ledger = before − the stake, the wallet label = the ledger
//   5. two spins the server draws by itself: two more sessions, the ledger = the books
//   6. the free game, ordered: the paid spin awards ten spins (fg), the client plays them by itself with `fg` and plays `rg` for
//      every win that took its cells away, the TotalWinPanel shows what the whole session paid, and the ledger follows
//   6b. out of the game mid-session and back in: the join carries the open session back with its board and what it still owes, and
//      the client plays the rest of it out - the one session paying once
//   7. the jackpot, ordered: the free game's first spin lays three jackpot symbols, the pop carries `jp` ALONE (this version gives
//      the house no part in a pop and sends no jpAmt), the cutscene shows it, the pool is back at exactly its seed, and the ledger
//      is up by the whole win
//   8. the bet history popup (history/getHistoryUserSpins): its rows are the books' sessions, "All ways" on each, the free game's
//      row and the pop's row carrying their own dots; the pop's detail (…Summary, then …Details on "next")
//   9. the jackpot history popup (jackpothistory/slot): the pop's row, its amount, the player's own name
//  10. out through the back button, and in and out again: the lobby comes back both times and the board comes up whole
//  11. the money: every transaction of the family (reference kind 25) sums to zero, and the ledger = the grant − every bet + every
//      win
// Every step demands no CSP violation, no uncaught error (the client's own throws, through cc._throw, among them), no request to
// another origin, no HTTP 5xx, every socket on the site.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { chromium, devices } from 'playwright';
import { createCc30Decoder } from './sicbo-frames.mjs';

const env = process.env;
const cfg = {
  base: env.BASE_URL,
  portal: env.E2E_PORTAL,
  pg: env.E2E_PG,
  psql: env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe',
  username: env.E2E_USERNAME,
  password: env.E2E_PASSWORD,
  artifacts: env.E2E_ARTIFACTS_DIR,
  workerDll: env.E2E_WORKER_DLL,
  appConnection: env.E2E_APP_CONNECTION,
};
if (Object.values(cfg).some((v) => !v)) {
  console.error('genb-sacxuanchotet-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';

const GAME = 622;
const TILE = 'kts_9906';
const SERVICE = '9906';
const PREFIX = `${SERVICE}_`; // Config9906.js:86 JP_PREFIX_EVENT
// A bet level's key as the client writes it in mb, a bId and a pool's key (BetLadder.KeyOf): seven rungs, so "1" to "7" with no
// letters - the letters begin at the tenth.
const LEVEL_KEYS = ['1', '2', '3', '4', '5', '6', '7'];
const poolKey = (level) => `${PREFIX}${LEVEL_KEYS[level - 1]}_GRAND`;
// All seven, because the tile's four bet tabs read 9906_1/2/3/5_GRAND - they SKIP level 4 - and jackpotConfig.json:63 names
// 9906_4/6/7_GRAND: two lists that differ, so the server tells every level (Cc30LobbyTiles).
const LOBBY_KEYS = LEVEL_KEYS.map((_, i) => poolKey(i + 1));
const LADDER = '1;1000,2;5000,3;10000,4;50000,5;100000,6;500000,7;1000000';
const SPIN_CREDIT = 25; // Config9906.js:90 TOTAL_BET_CREDIT: a spin is twenty-five coins, whatever the rung
// Eighteen cells, not a rectangle: six reels of two, three, four, four, three and two (Config9906.js:114 TABLE_FORMAT). The rules
// keep a 6 × 4 rectangle with Cc30SlotGrid.NoCell at the foot of the short reels and send only the eighteen that exist.
const CELLS = 18;
// A board the client dressed itself before the first spin shows fewer than all eighteen, and how many is its own business (the lead,
// 28/12): the run asks for a floor and for every cell it DOES show to carry its own picture, never for the same count twice.
const CELLS_AT_LEAST = 10;
const STAKES = LADDER.split(',').map((rung) => Number(rung.split(';')[1]));
const COINS = STAKES.map((stake) => stake / SPIN_CREDIT);
// 🔴 The rung is READ, never forced: the client keeps the last bet it played (T249/gameCommonUtils.getBetValueWithGame, in the
// page's own storage), so the rung the scene opens at is not the config's default on a second run. Step 3 fills these in from what
// the scene shows, and every step after it counts money in them.
let BET_LEVEL = 0;
let BET = 0;
let BET_ID = ''; // the bet level's key and the one extra level's ("0"), as the wire carries them
let COIN = 0;
// 🔴 SacXuanChoTetFrames.BigWins: the join MUST carry it, or UIManager9906 reads bigWinConfig[0] of undefined on the first win.
const BIG_WINS = 'bw:20;50;80';
const JACKPOT_CHANNEL = `presence-${SERVICE}-jackpot`;
const JACKPOT_NAMESPACE = `/p-${SERVICE}-jackpot`;
// game.cc30_slot_force kinds (Games.Slots.SacXuanChoTet.SacXuanChoTetOrders) and the tier a pop names (JackpotTier.Grand).
const ORDER = { jackpot: 1, freeGame: 2, nothing: 3 };
const GRAND = 4;
// What the rules award and cap (SacXuanChoTetPlay): ten free spins for three Scatters, one more for every Scatter inside the free
// game, and three jackpot symbols to pop.
const FREE_SPINS = 10;
// The wire's own names, variant B: the requests SHORT (Cc30SlotWire), the messages long for both stacks.
const JOIN_REQUEST = 'jg';
const SPIN_REQUEST = 'ng';
const FREE_REQUEST = 'fg';
const RESPIN_REQUEST = 'rg';
const JOIN_RESULT = 'client-join-game-result';
const STATE_UPDATED = 'state-updated';
const JACKPOT_UPDATED = 'jud';
// The four REST routes of the cc30 slot family, as the door passes them (HOP-DONG-SAC-XUAN-CHO-TET.md §6).
const CC30_REST = ['/history/getHistoryUserSpins', '/history/getHistoryUserSpinSummary', '/history/getHistoryUserSpinDetails', '/jackpothistory/slot'];
// A number as the client writes it on a bet label (T322/Bet.js through T249/utils.js formatWalletMoney, two decimals and the
// trailing zeros cut): 1,000 is "1K", 40 is "40". The wallet of THIS scene is not shortened - both Wallet components of g9906L.fire
// carry isFormatWallet false - so walletIs reads the plain number there.
const shortOf = (amount) => {
  const units = [[1e18, 'E'], [1e15, 'P'], [1e12, 'T'], [1e9, 'B'], [1e6, 'M'], [1e3, 'K'], [1, '']];
  const [value, symbol] = units.find(([step]) => amount >= step) ?? [1, ''];
  return `${Number((amount / value).toFixed(2))}${symbol}`;
};
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
// What the jackpot history writes in a pop's row (Cc30SlotHistoryStore.PopsAsync: p.display_name).
const displayName = query(`SELECT display_name FROM identity.player WHERE id = ${playerId}`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
// What a GRAND of a bet level holds, as a player is shown it - its Cc30SlotJackpot account (kind 67, owned by the pool), its seed
// at the least: Cc30SlotPoolReader reads it the same way.
const pool = (betLevel) => Number(query(
  `SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.cc30_slot_pool AS p
     LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
    WHERE p.game_id = ${GAME} AND p.bet_level = ${betLevel}`));
const seedOf = (betLevel) => Number(query(`SELECT seed FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel}`));
const contributionBp = (betLevel) => Number(query(`SELECT contribution_bp FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel}`));
const poolRows = () => Number(query(`SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = ${GAME}`));
// The session the client is playing, as the books hold it.
const sessionOf = (publicId) => {
  const row = query(`SELECT id, total_bet, won, status, version, pool_level FROM game.cc30_slot_session WHERE public_id = '${publicId}'`);
  if (!row) return null;
  const [id, totalBet, won, status, version, poolLevel] = row.split('|');
  return { id: Number(id), totalBet: Number(totalBet), won: Number(won), status: Number(status), version: Number(version), poolLevel: Number(poolLevel) };
};
// What a session's steps hold: its pop (this version adds no house boost - SacXuanChoTetGame always writes JackpotPop(Grand, 0) -
// so the boost is read only to prove it stays nought), how many steps it took and how many of them were falls.
const popOf = (publicId) => {
  const [jackpot, boost, steps, respins] = query(
    `SELECT coalesce(sum(t.jackpot_won), 0)::bigint, coalesce(sum(t.boost), 0)::bigint, count(*)::bigint,
            count(*) FILTER (WHERE t.command = 5)::bigint
       FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id
      WHERE s.public_id = '${publicId}'`).split('|').map(Number);
  return { jackpot, boost, steps, respins };
};
// The step the pop is on, and the row of the list that opens it: a fall has no row of its own, so it is reached from the last spin
// before it (command 5 is Respin; version - 1 is the index the client pages by).
const popStepOf = (publicId) => {
  const row = query(
    `SELECT t.version - 1,
            (SELECT max(p.version - 1) FROM game.cc30_slot_step AS p
              WHERE p.session_id = t.session_id AND p.command <> 5 AND p.version <= t.version),
            t.command
       FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id
      WHERE s.public_id = '${publicId}' AND t.jackpot_won > 0`);
  if (!row) return null;
  const [at, row0, command] = row.split('|').map(Number);
  return { at, row: row0, respin: command === 5 };
};
const sessionsPlayed = () => Number(query(`SELECT count(*) FROM game.cc30_slot_session WHERE player_id = ${playerId} AND game_id = ${GAME}`));
// The whole run's money, from the books alone: what every session staked and paid.
const books = () => {
  const [bet, won] = query(
    `SELECT coalesce(sum(total_bet), 0)::bigint, coalesce(sum(won), 0)::bigint FROM game.cc30_slot_session WHERE player_id = ${playerId} AND game_id = ${GAME}`)
    .split('|').map(Number);
  return { bet, won };
};
// Every transaction of the family sums to zero (CLAUDE.md §3.2 rule 7).
const unbalanced = () => Number(query(
  `SELECT count(*) FROM (SELECT t.id FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id
     WHERE t.reference_kind = 25 GROUP BY t.id HAVING sum(e.amount) <> 0) AS x`));
// An operator's order for the player's next paid spin (game.cc30_slot_force, as the admin's page writes it).
const order = (kind, tier = null) => query(
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e-sacxuanchotet')`);
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
function worker(args) {
  const run = spawnSync('dotnet', [cfg.workerDll, ...args], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh' },
  });
  if (run.status !== 0) throw new Error(`worker ${args[0]} (${run.status}): ${run.stdout} ${run.stderr}`);
  return run.stdout.trim();
}
const digits = (text) => (text == null ? null : Number(String(text).replace(/[^0-9]/g, '') || 'NaN'));
const walletIs = (label, amount) => digits(label) === amount;
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function until(check, timeoutMs, everyMs = 200) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const found = await check();
    if (found) return found;
    if (Date.now() > deadline) return null;
    await sleep(everyMs);
  }
}
