#!/usr/bin/env node
// Cung Hỷ Phát Tài (the lobby's tile kts_9968, the game 629 in the books; docs/cong/go88/HOP-DONG-CUNG-HY-PHAT-TAI.md) through a gen B
// portal's client: the patched web build, on the site e2e/genb-local.mjs makes (phase cunghyphattai-flow), in a phone's Chromium held
// landscape, driven through the client's own components, as e2e/genb-sontinhthuytinh-flow.mjs drives Sơn Tinh Thuỷ Tinh. What this
// version brings to the family, and what this phase is here to prove against a real browser:
//   - a BONUS BAR over the reels whose two locked cells are the jackpot, collected by the Gong and never by a pay line;
//   - a jackpot no paid spin can reach: the free round opens first, a Gong lands on a locked cell, and a WHEEL at the end of the round
//     pops the tier — so a pop is three steps deep, not one;
//   - twenty-four pools, four tiers at each of six bet levels.
//
//   1. 629's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer
//      read from the test database); the lobby's balance = the ledger's; all 24 pools at their seeds
//   2. the lobby's keyed jackpot frame (10000, JsKt): kts_9968 carries the four GRAND keys of bet levels 3 to 6, each the ledger's own
//   3. the tile kts_9968: the bundle ktek_slot_9968 and its scene g9968; the cc30 socket on the site (socket.io 2, /socket.io/), the
//      join answered with mBet = the ladder and metaDataUser.currentWalletAmount = the ledger; the jackpot channel's jud with all 24
//      keys; the wallet label = the ledger, the bet label = 1,000, the four jackpot labels = THIS bet level's four pools
//   4. a paid spin that pays nothing, as an operator orders it: client-normal-spin-request {betId:"11"} answered by state-updated whose
//      step carries the grid, the bar and the ladder's own betId; the session in the books; the ledger = before − 1,000
//   5. two spins the server draws by itself
//   6. the credits of the bar, ordered: the Gong collects the largest credit the bar holds and the step carries it as crAmt
//   7. the free round, ordered: the spin opens ten free spins, the client plays them itself (client-free-spin-request × 10)
//   8. 🔴 the page FROZEN mid free round and reloaded: the join carries the open session under the player's own user id with
//      freeGameRemain still owed and exactly ONE of the three result keys in lastEvent, and the client plays the rest of it out
//   9. the jackpot, ordered: the free round it opens leaves the WHEEL owed; the page is frozen and reloaded there too, so the resume of
//      a session that owes the wheel is proved; the wheel turns (the player's button, or the board's own fifteen-second countdown),
//      bonusGameResult carries jpInfo "<key>;<amount>", THIS level's GRAND is back at its seed while the other 23 pools stand still
//  10. the bet history popup (history/getHistoryUserSpins): its rows are the books' sessions, 50 lines on each, the free round's row and
//      the pop's row carrying their own dots; the newest row's detail pressed (history/getHistoryUserSpinSummary + …Details)
//  11. the jackpot history popup (jackpothistory/slot): the pop's row, its amount
//  12. out through the back button: the lobby again, the balance label = the ledger
//  13. the money: every transaction of the family (reference kind 25) sums to zero, and the ledger = the grant − every total bet + every win
// Every step demands no CSP violation, no uncaught error (the client's own throws, through cc._throw, among them), no request to another
// origin, no HTTP 5xx, every socket on the site.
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
  console.error('genb-cunghyphattai-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
// The build the site serves, as genb-local.mjs read it (build-info.json's commit, its table of sha256): LD1 and JP1 are excused on it alone.
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';
// LD1, the login's defect of these Go88 builds (Go88 VA-CLIENT, "Vá LD1"; not this game's), and JP1, the lobby's
// (Go88 VA-CLIENT "Vá JP"): both are copied from e2e/genb-sontinhthuytinh-flow.mjs with the same narrow excuse — the build and the
// table reviewed, and only when the defect comes whole. With the fixes built, both go.
const LOG_DEVICE_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['go88 6c6370ff743a35dac7c4a40afffb798a3c06b984', 'cab7c1177d72e13667e86792be807c147ff132b0dfe90cd9de70a218c4bc289e'],
]);
const LOBBY_JACKPOT_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['hitclub d92db989d23bd4e17460c962812fc1b98b264a9a', '241d60eefef3c916596352bd9ee6c8015ea740249a3d21aff90e5138962227e1'],
]);
const GAME = 629;
const TILE = 'kts_9968';
const SERVICE = '9968';
const POOL_PREFIX = 'FTGONG_JP_';
// JackpotTier as the books number it, and the names the client strips the prefix down to (Config9968.js:99 JP_NAMES).
const TIERS = { 1: 'MINI', 2: 'MINOR', 3: 'MAJOR', 4: 'GRAND' };
const GRAND = 4;
const BET_LEVELS = 6;
// The four the lobby tile reads of the 24 (Cc30LobbyTiles: levels 3 to 6; jackpotConfig.json names the last three of them).
const TILE_LEVELS = [3, 4, 5, 6];
// 🔴 The scene opens at the FIRST bet of the ladder the server sent, not at Config9968's DEFAULT_BET: createDefaultBet takes
// convertObjectToArray(mBet)[0] when a ladder is given (T245/MoneyDataStore.js:19-24).
const BET_LEVEL = 1;
const COIN = 20; // the level's coins a pay line (CungHyPhatTaiGame.Ladder)
const LINES = 50; // Config9968.js:106 PAY_LINE_LENGTH
const BET = COIN * LINES; // 1,000, the total bet of level 1
// The bet level's key and the EXTRA level's, as this client sends them: MainGameWriter9968.makeScriptSpinClick:687-790 writes
// findKeyByValue(steps, currentBetData) + findKeyByValue(extraSteps, 1), and Bet9968.updateExtraBet forces the extra to 1.
const BET_ID = '11';
// 🔴 The total bet is the ONE figure of this scene drawn in the SHORT format: T531/Bet9968.js:102-108 passes it through
// formatWalletMoney (T249/utils.js:626-658), which turns 1,000 into "1K". The coin beside it goes through the same call and comes
// out "20"; every other number of the scene — the wallet, the four pools, the win, the history — is formatMoney, with groups.
const BET_SHOWN = '1K';
const LADDER = '1;1000,2;5000,3;25000,4;100000,5;500000,6;1000000';
const FREE_SPINS = 10; // CungHyPhatTaiSpin.FreeSpinsGranted; a retrigger inside the round adds two, so the count is compared downwards
const CELLS = 15; // five reels of three (Config9968.js TABLE_FORMAT [3,3,3,3,3])
const REELS = 5;
const ROWS = 3;
const BAR_CELLS = 5; // one cell of the bonus bar over each reel
const JACKPOT_CHANNEL = `presence-${SERVICE}-jackpot`;
const JACKPOT_NAMESPACE = `/p-${SERVICE}-jackpot`;
// game.cc30_slot_force kinds (Games.Slots.CungHyPhatTai.CungHyPhatTaiOrders).
const ORDER = { jackpot: 1, freeRound: 2, credits: 3, nothing: 4 };
// The wire's own names, variant A: long (HOP-DONG-CUNG-HY-PHAT-TAI.md §3).
const JOIN_REQUEST = 'client-join-game-request';
const SPIN_REQUEST = 'client-normal-spin-request';
const FREE_REQUEST = 'client-free-spin-request';
const MINI_REQUEST = 'client-mini-game-request';
const JOIN_RESULT = 'client-join-game-result';
const STATE_UPDATED = 'state-updated';
const JACKPOT_UPDATED = 'jud';
// The four REST routes of the cc30 slot family, as the door passes them.
const CC30_REST = ['/history/getHistoryUserSpins', '/history/getHistoryUserSpinSummary', '/history/getHistoryUserSpinDetails', '/jackpothistory/slot'];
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
// What one pool holds, as a player is shown it — its Cc30SlotJackpot account (kind 67, owned by the pool), its seed at the least.
const pool = (betLevel, tier) => Number(query(
  `SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.cc30_slot_pool AS p
     LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
    WHERE p.game_id = ${GAME} AND p.bet_level = ${betLevel} AND p.tier = ${tier}`));
const seedOf = (betLevel, tier) => Number(query(`SELECT seed FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel} AND tier = ${tier}`));
const contributionBp = (betLevel, tier) => Number(query(`SELECT contribution_bp FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel} AND tier = ${tier}`));
const poolCount = () => Number(query(`SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = ${GAME}`));
// All 24 pools by the key the wire names them with, so a step can compare the whole table and not one row.
const poolsByKey = () => Object.fromEntries(query(
  `SELECT string_agg(p.bet_level || '_' || p.tier || '=' || greatest(coalesce(a.balance, 0), p.seed), ',' ORDER BY p.bet_level, p.tier)
     FROM game.cc30_slot_pool AS p LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
    WHERE p.game_id = ${GAME}`)
  .split(',').filter(Boolean).map((row) => {
    const [at, amount] = row.split('=');
    const [level, tier] = at.split('_').map(Number);
    return [`${level}_${TIERS[tier]}`, Number(amount)];
  }));
// The session the client is playing, as the books hold it.
const sessionOf = (publicId) => {
  const row = query(`SELECT id, total_bet, won, status, version, coalesce(next_command::text, '') FROM game.cc30_slot_session WHERE public_id = '${publicId}'`);
  if (!row) return null;
  const [id, totalBet, won, status, version, next] = row.split('|');
  return { id: Number(id), totalBet: Number(totalBet), won: Number(won), status: Number(status), version: Number(version), next };
};
const sessionsPlayed = () => Number(query(`SELECT count(*) FROM game.cc30_slot_session WHERE player_id = ${playerId} AND game_id = ${GAME}`));
// How many steps a session has written, and what its pops paid: the pop is a row of its own, never read off the session's won alone.
// A pop pays jackpot_won plus boost (JackpotPop.Boost, which the wire adds into the one number of jpInfo); this version never boosts
// one, so the two together are what the frame must say, and a boost appearing at all would show up as a mismatch here.
const popOf = (publicId) => {
  const row = query(
    `SELECT count(*), coalesce(sum(t.jackpot_won + t.boost), 0)::bigint, coalesce(sum(t.boost), 0)::bigint
       FROM game.cc30_slot_step AS t
       JOIN game.cc30_slot_session AS s ON s.id = t.session_id WHERE s.public_id = '${publicId}'`);
  const [steps, jackpot, boost] = row.split('|').map(Number);
  return { steps, jackpot, boost };
};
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
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e-cunghyphattai')`);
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
// 🔴 This game's WalletPrefab sets isFormatWallet FALSE (g9968L.fire, the component on Canvas/g9968/GUI/WalletPrefab), so the label is
// the whole number grouped ("5,000,000") and not the shortened "5M" — read by its DIGITS, as Sơn Tinh Thuỷ Tinh's is. The label counts
// UP to its value over a few seconds rather than jumping, so every read of it waits for the number to arrive.
const walletIs = (screen, amount) => digits(screen?.wallet) === amount;
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
// A REST answer the page asked for after `from`, waited for: the popups of this client draw before their answer is recorded.
const restAnswer = (path, from, timeoutMs = 30_000) =>
  until(() => rec.rest.find((r, i) => i >= from && r.path === path) ?? null, timeoutMs, 250);
async function until(check, timeoutMs, everyMs = 200) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const found = await check();
    if (found) return found;
    if (Date.now() > deadline) return null;
    await sleep(everyMs);
  }
}
// 🔴 until() asks the first time without waiting, so "two reads the same" can close in a few milliseconds while frames are still
// arriving (00-CHUNG.md, the four checks that were green and proved nothing). A board is quiet only when THREE reads in a row agree,
// each a real interval apart.
async function settled(read, timeoutMs, everyMs = 400) {
  let last = null;
  let same = 0;
  return until(async () => {
    const now = JSON.stringify((await read()) ?? null);
    same = now !== 'null' && now === last ? same + 1 : 0;
    last = now;
    return same >= 2 ? JSON.parse(now) : null;
  }, timeoutMs, everyMs);
}

// ------------------------------------------------------------------------------------------------ in the page
function installHelpers() {
  const AT = {
    // The scene's own node paths (g9968L.fire of both clients, byte for byte the same): what a player reads and what a player presses.
    wallet: 'Canvas/g9968/GUI/WalletPrefab/RealWallet',
    win: 'Canvas/g9968/GUI/WinAmountPrefab/Label',
    bet: 'Canvas/g9968/GUI/BetPrefab/BetLabel/TotalBet',
    betDenom: 'Canvas/g9968/GUI/BetPrefab/BetLabel/BetDenom',
    extraBet: 'Canvas/g9968/GUI/ExtraBet/extraBet',
    jackpotGrand: 'Canvas/g9968/GUI/JackpotPrefab/JackpotValue/GrandLabel',
    jackpotMajor: 'Canvas/g9968/GUI/JackpotPrefab/JackpotValue/MajorLabel',
    jackpotMinor: 'Canvas/g9968/GUI/JackpotPrefab/JackpotValue/MinorLabel',
    jackpotMini: 'Canvas/g9968/GUI/JackpotPrefab/JackpotValue/MiniLabel',
    freeSpinsLeft: 'Canvas/g9968/FreeGamePrefab/SpinTimesPrefab/TotalFreeSpin',
    freeSpun: 'Canvas/g9968/FreeGamePrefab/SpinTimesPrefab/SpunTimes',
    mainTable: 'Canvas/g9968/MainGamePrefab/SlotTable/Table',
    freeTable: 'Canvas/g9968/FreeGamePrefab/SlotTable/Table',
    spin: 'Canvas/g9968/MainGamePrefab/SlotButtonNormal/Buttons/SpinBtn',
    // The wheel of the jackpot: the board turns itself after fifteen seconds, and this is the button a player would press first.
    wheel: 'Canvas/g9968/MiniGamePrefab',
    wheelSpin: 'Canvas/g9968/MiniGamePrefab/UI_Jackpot_ThanTai/SlotButtonBonus/SpinBtn',
    wheelCountdown: 'Canvas/g9968/MiniGamePrefab/CountDownText',
    wheelTimes: 'Canvas/g9968/MiniGamePrefab/MiniRoll/JackpotTimes',
    totalWin: 'Canvas/g9968/Cutscene/TotalWinPanel',
    jackpotEffect: 'Canvas/g9968/Cutscene/JackpotWin',
    winEffect: 'Canvas/g9968/Cutscene/WinEffect',
    settings: 'Canvas/g9968/GUI/SettingPrefab/Button',
    settingsBack: 'Canvas/g9968/Cutscene/SettingPanel/Container/BackBtn',
    betHistoryBtn: 'Canvas/g9968/Cutscene/SettingPanel/Container/Buttons/BetHistory',
    jackpotHistoryBtn: 'Canvas/g9968/Cutscene/SettingPanel/Container/Buttons/JackpotHistory',
    betHistory: 'Canvas/g9968/Cutscene/BetHistory',
    jackpotHistory: 'Canvas/g9968/Cutscene/JackpotHistory',
    jackpotHistoryClose: 'Canvas/g9968/Cutscene/JackpotHistory/Panel/ControlPanel/Close',
    back: 'Canvas/g9968/GUI/BackToLobbyPrefab/Button',
    toast: 'Canvas/g9968/toast',
  };
  // 🔴 The amount a cutscene shows is NOT read by a child path: its controller is wired to the label in the scene, and the wiring is
  // what the game writes to (g9968L.fire gives, on each cutscene node, one component with the property named here). The reader takes a
  // cc.Node or the cc.Label itself.
  const WIRED = {
    totalWinAmount: [AT.totalWin, 'winAmount'],
    jackpotEffectWin: [AT.jackpotEffect, 'winAmount'],
    winEffectWin: [AT.winEffect, 'winAmount'],
  };
  const h = {
    AT,
    scene() { return window.cc && cc.director ? cc.director.getScene() : null; },
    cls(name) { try { return window.cc && cc.js ? cc.js.getClassByName(name) || null : null; } catch (e) { return null; } },
    seen(node) {
      const s = this.scene();
      if (!node || !node.activeInHierarchy) return false;
      let n = node;
      for (; n && n !== s; n = n.parent) if (n.opacity === 0 || n.scaleX === 0 || n.scaleY === 0) return false;
      return n === s; // a node left over from a scene already unloaded never reaches the live one
    },
    nodeAt(path) {
      const s = this.scene();
      if (!s) return null;
      let n = s;
      for (const step of path.split('/')) {
        n = n.getChildByName(step);
        if (!n) return null;
      }
      return n;
    },
    // 🔴 The label a node, or a wired property, actually carries. cc.Node.getComponentInChildren searches the CHILDREN and
    // never the node itself, and almost every number of this scene sits on a leaf with no children of its own (RealWallet,
    // TotalBet, GrandLabel …): asking only the children reads null off a label that is on screen, and a run that compares that
    // null is red while the player is looking at the right figure. Self first, children after.
    labelOf(target) {
      if (!target) return null;
      if (target instanceof cc.Label) return target;
      const node = target.node || target;
      if (!node || typeof node.getComponent !== 'function') return null;
      return node.getComponent(cc.Label) || node.getComponentInChildren(cc.Label) || null;
    },
    said(target) { const l = this.labelOf(target); return l ? l.string : null; },
    labelAt(path) { return this.said(this.nodeAt(path)); },
    wired(key) {
      const pair = WIRED[key];
      if (!pair) return null;
      const n = this.nodeAt(pair[0]);
      if (!n) return null;
      for (const c of n.getComponents(cc.Component)) {
        const target = c && c[pair[1]];
        if (!target) continue;
        const l = this.labelOf(target);
        if (l) return l.string;
      }
      return null;
    },
    shownAt(path) { return this.seen(this.nodeAt(path)); },
    // Which popups the player is looking at, by their own node names (T310/CutsceneControl plays one BY NAME and CutsceneMode shows it
    // by opacity and active). Reading the names is how a run can say WHICH popup it saw.
    cutscenesShown() {
      const host = this.nodeAt('Canvas/g9968/Cutscene');
      return host ? host.children.filter((c) => this.seen(c)).map((c) => c.name) : [];
    },
    manager(name) {
      let c = this.cls(name);
      if (!c && typeof window.__require === 'function') {
        try { const m = window.__require(name); c = (m && m.default) || m; } catch (e) { c = null; }
      }
      if (!c) return null;
      return typeof c.getInstance === 'function' ? c.getInstance() : c.instance || null;
    },
    all(name) { const s = this.scene(); const c = this.cls(name); return s && c ? s.getComponentsInChildren(c) : []; },
    live(name) { return this.all(name).find((x) => x.isValid && x.enabledInHierarchy) || null; },
    // A component whether or not its node is on screen: a cutscene fades itself out when it is over and keeps what it was told to show.
    any(name) { return this.all(name).find((x) => x.isValid) || null; },
    press(button) {
      if (!button || !this.seen(button.node) || !button.enabledInHierarchy || !button.interactable) return false;
      cc.Component.EventHandler.emitEvents(button.clickEvents, new cc.Event.EventCustom('touchend', true));
      button.node.emit('click', button);
      return true;
    },
    pressAt(path) {
      const n = this.nodeAt(path);
      const b = n && n.getComponent(cc.Button);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no button';
    },
    buttonWith(handler, data, root) {
      const r = root || this.scene();
      return (r && r.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable
        && b.clickEvents.some((e) => e.handler === handler && (data === undefined || e.customEventData === data)))) || null;
    },
    pressHandler(handler, data, root) { return this.press(this.buttonWith(handler, data, root)); },
    // A lobby tile (LobbyViewController builds each with clickEvents onClickIConGame and the game's id); one off screen is opened as the
    // lobby's own banners open a game (BannerController.ts:56) — e2e/genb-flow.mjs's openGame.
    openGame(id) {
      const tile = this.buttonWith('onClickIConGame', id);
      if (tile) return this.press(tile) ? 'tile pressed' : 'the tile cannot be pressed';
      const gp = this.manager('GamePlayManager');
      if (gp && gp.dataLobby && typeof gp.dataLobby.onClickIConGame === 'function') {
        gp.dataLobby.onClickIConGame(null, id);
        return 'opened as a banner opens it (no tile on screen)';
      }
      const lobby = this.cls('LobbyViewController');
      const lvc = lobby && lobby.Instance;
      if (lvc && lvc.mapClickLobby && lvc.mapClickLobby.get(id) && typeof lvc.onClickIConGame === 'function') {
        lvc.onClickIConGame(null, id);
        return 'opened as a banner opens it (the lobby\'s own tile)';
      }
      return 'no tile';
    },
    state() {
      const gp = this.manager('GamePlayManager');
      const headers = this.all('HeaderUi').filter((x) => x.enabledInHierarchy && x.moneyUserLb && this.seen(x.moneyUserLb.node));
      const login = this.all('PopupDangNhap').find((x) => x.enabledInHierarchy && this.seen(x.node));
      return { loggedIn: Boolean(gp && gp.token), labels: headers.map((x) => x.moneyUserLb.string), loginSeen: Boolean(login), lobby: Boolean(this.live('LobbyViewController')) };
    },
    captchaToken() { const m = this.manager('CaptchaManager'); return m ? m.getToken() : null; },
    pressLogin() {
      const m = this.manager('CaptchaManager');
      const auth = m && m.data ? m.data.auth : null;
      if (!(auth > 0)) return { auth, pressed: false };
      return { auth, pressed: this.pressHandler('onClickDangNhap') };
    },
    logIn(username, password, captcha) {
      const p = this.all('PopupDangNhap').find((x) => x.enabledInHierarchy && this.seen(x.node));
      if (!p) return 'no login popup';
      p.username.string = username;
      p.password.string = password;
      if (p.textBoxcaptcha) p.textBoxcaptcha.string = captcha;
      if (p.tgAutoLogin) p.tgAutoLogin.isChecked = false;
      return this.press(p.btnDangNhap) ? 'pressed' : 'the login button cannot be pressed';
    },
    // ---- Cung Hỷ Phát Tài's scene: its own director (T531/Director9968.js) and the store the server's session lands in
    // (T531/DataStore9968.js — node.gSlotDataStore.playSession is the state-updated body itself, with the short keys mapped back
    // to the long ones by _mapNewKeys, :48-60).
    director() { return this.live('Director9968'); },
    game() {
      const d = this.director();
      if (!d) return null;
      const store = d.node.gSlotDataStore || {};
      const session = store.playSession || {};
      const bet = store.slotBetDataStore && store.slotBetDataStore.data ? store.slotBetDataStore.data : {};
      const jp = this.live('Jackpot9968');
      const spin = this.nodeAt(AT.spin);
      const spinButton = spin && spin.getComponent(cc.Button);
      const last = session.lastEvent || {};
      return {
        ready: Boolean(d.readyToPlay), trialMode: Boolean(d.trialMode), mode: store.currentGameMode || null,
        wallet: this.labelAt(AT.wallet), win: this.labelAt(AT.win), betLabel: this.labelAt(AT.bet), denomLabel: this.labelAt(AT.betDenom),
        extraLabel: this.labelAt(AT.extraBet),
        jackpotLabels: {
          GRAND: this.labelAt(AT.jackpotGrand), MAJOR: this.labelAt(AT.jackpotMajor),
          MINOR: this.labelAt(AT.jackpotMinor), MINI: this.labelAt(AT.jackpotMini),
        },
        currentBetData: bet.currentBetData ?? null, steps: bet.steps ?? null, extraSteps: bet.extraSteps ?? null,
        currentExtraBetData: bet.currentExtraBetData ?? null,
        // The client keeps its pools under the key the prefix leaves: "<bet level>_<TIER>" (T322/Jackpot.callbackJackpotUpdate,
        // transformJPName prefixes an underscore; Config9968.js:98 JP_PREFIX_EVENT "FTGONG_JP_").
        jackpotKeys: jp && jp.jackpotData ? Object.keys(jp.jackpotData).sort() : null,
        jackpotData: jp && jp.jackpotData ? { ...jp.jackpotData } : null,
        spinnable: Boolean(spinButton && spinButton.interactable && this.seen(spin)),
        sessionId: session.id ?? null, version: session.version ?? null, betId: session.betId ?? null,
        isFinished: session.isFinished ?? null, isTrialMode: session.isTrialMode ?? null,
        // This version's own words, as the recorded frames of the vendor carry them (TutorialData9968.json).
        winAmount: session.winAmount ?? null, winJackpotAmount: session.winJackpotAmount ?? null,
        normalWin: session.normalGameWinAmount ?? null, freeWin: session.freeGameWinAmount ?? null,
        freeTotal: session.freeGameTotal ?? null, freeRemain: session.freeGameRemain ?? null,
        bonusRemain: session.bonusGameRemain ?? null, bonusTotal: session.bonusGameTotal ?? null,
        matrix: Array.isArray(session.normalGameMatrix) ? [...session.normalGameMatrix] : null,
        freeMatrix: Array.isArray(session.freeGameMatrix) ? [...session.freeGameMatrix] : null,
        extend: session.extend ? { ...session.extend } : null,
        lastEvent: session.lastEvent ? Object.keys(last).sort() : null,
        normalGameResult: last.normalGameResult ? { ...last.normalGameResult } : null,
        freeGameResult: last.freeGameResult ? { ...last.freeGameResult } : null,
        bonusGameResult: last.bonusGameResult ? { ...last.bonusGameResult } : null,
        totalWin: this.shownAt(AT.totalWin) ? { win: this.wired('totalWinAmount') } : null,
        jackpotEffect: this.shownAt(AT.jackpotEffect) ? { win: this.wired('jackpotEffectWin') } : null,
        winEffect: this.shownAt(AT.winEffect) ? { win: this.wired('winEffectWin') } : null,
        wheelShown: this.shownAt(AT.wheel),
        wheelWin: this.wheelWin(),
        wheelCountdown: this.labelAt(AT.wheelCountdown),
        cutscene: this.cutscenesShown(),
        freeLeft: this.labelAt(AT.freeSpinsLeft),
        toast: this.labelAt(AT.toast),
      };
    },
    // 🔴 The wheel's own win is shown by the God of Wealth OVER the board, never by the Cutscene's JackpotWin, which this
    // version does not play for a turn: T531/MiniGameDirector9968.js:91-117 emits SHOW_EFFECT_FINISH_SPIN on godOfWealthNode,
    // and T534/GodOfWealth9968.js:109-141 writes the amount into resultLabel with formatMoney and puts the tier's own picture in
    // resultSprite beside it. Read by component, not by node: the board fades itself out when the turn is over and the label
    // keeps what it last said.
    wheelWin() {
      const g = this.any('GodOfWealth9968');
      if (!g) return null;
      return {
        amount: this.said(g.resultLabel),
        tier: g.resultSprite && g.resultSprite.spriteFrame ? g.resultSprite.spriteFrame.name || '<unnamed>' : null,
      };
    },
    spin() { return this.pressAt(AT.spin); },
    spinWheel() { return this.pressAt(AT.wheelSpin); },
    // The two boards of this version, found by what they hold and not by a class name: the table component builds its five reels
    // and hangs them on its own node (T535/SlotTable9968.js:45-56, over T331/SlotTablev2), and a reel keeps the three cells it
    // shows in showSymbols, top row first (T535/SlotReel9968.js:36-52).
    tables() {
      const found = [];
      const walk = (node, free) => {
        if (Array.isArray(node.reels) && node.reels.length && node.reels.every((r) => r && Array.isArray(r.showSymbols))) {
          found.push({ free, node });
          return;
        }
        for (const child of node.children) walk(child, free);
      };
      for (const [path, free] of [['Canvas/g9968/MainGamePrefab', false], ['Canvas/g9968/FreeGamePrefab', true]]) {
        const root = this.nodeAt(path);
        if (root && root.activeInHierarchy) walk(root, free);
      }
      return found;
    },
    // 🔴 Every cell of an open board, as the player sees it. A symbol node carries SlotSymbol9968 over the family's
    // T331/SlotSymbol, and that base keys its pictures by NAME (T331/SlotSymbol.js:43-55): changeToSymbol with a name its
    // dictionary misses leaves the old sprite where it was, drops the node's opacity to 0 and throws nothing anywhere — the shape
    // of patch AK1. So an opacity of 0 is not by itself a missing picture, and neither is a sprite frame of another name:
    // assets[symbolName] is the one reading that holds. The Gong is drawn differently on purpose — SlotSymbol9968.changeToSymbol
    // turns staticSymbol OFF for "L" and hangs a pooled Symbol_L under the cell instead — so that cell is read by its node.
    cells() {
      return this.tables().flatMap((t) => t.node.reels.flatMap((reel, col) => reel.showSymbols.map((node, row) => {
        const sym = node.getComponent('SlotSymbol9968') || node.getComponent('SlotSymbol') || node.mainComponent;
        const face = sym && sym.staticSymbol ? sym.staticSymbol : null;
        const sprite = face ? face.getComponent(cc.Sprite) : null;
        const gong = node.getChildByName('Symbol_L');
        const asked = sym ? sym.symbolName ?? null : null;
        return {
          where: `${t.free ? 'free' : 'main'} ${col},${row}`, asked, symbol: node.symbol ?? null,
          opacity: face ? face.opacity : null,
          frame: sprite && sprite.spriteFrame ? sprite.spriteFrame.name || '<unnamed>' : null,
          gong: Boolean(gong && gong.activeInHierarchy),
          missing: Boolean(sym && asked && !(sym.assets || {})[asked]),
        };
      })));
    },
    // The same boards read as grids, a reel a string, so one can be compared with the frame that drew it.
    grids() {
      return this.tables().map((t) => ({ free: t.free, shown: t.node.reels.map((r) => r.showSymbols.map((x) => x.symbol).join(',')) }));
    },
    // The two history popups. Both are reached from the settings panel of this version (g9968L.fire:
    // Cutscene/SettingPanel/Container/Buttons/BetHistory and /JackpotHistory) — unlike 9999, whose jackpot history hangs off the
    // jackpot bar.
    settings() { return this.pressAt(AT.settings); },
    betHistoryOpen() { return this.pressAt(AT.betHistoryBtn); },
    jackpotHistoryOpen() { return this.pressAt(AT.jackpotHistoryBtn); },
    betRows() {
      return this.all('BetCellHistory9968').filter((c) => c.isValid && this.seen(c.node)).map((c) => ({
        id: c.playSessionId ?? null,
        session: this.said(c.session), time: this.said(c.time), totalBet: this.said(c.totalbet),
        won: this.said(c.winAmount), lines: this.said(c.betLines),
        // 9968's own dots (T529/BetCellHistory9968.js:20-45): free on freeGameTotal, bonus on totalBonusWinAmount, jackpot on
        // totalJpWinAmount.
        dots: {
          free: Boolean(c.dotFree && c.dotFree.active), bonus: Boolean(c.dotBonus && c.dotBonus.active),
          jackpot: Boolean(c.dotJackpot && c.dotJackpot.active), normal: Boolean(c.dotNormal && c.dotNormal.active),
        },
        detailButton: Boolean(c.detailBtn && c.detailBtn.activeInHierarchy),
      }));
    },
    pressDetail(id) {
      const cell = this.all('BetCellHistory9968').find((c) => c.isValid && this.seen(c.node) && String(c.playSessionId) === String(id));
      if (!cell) return 'no row';
      const b = cell.detailBtn && cell.detailBtn.getComponent(cc.Button);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no detail button';
    },
    betDetail() {
      const v = this.live('BetDetailHistory9968');
      if (!v) return null;
      return {
        shown: true, session: v.sessionId ?? null, title: this.said(v.title),
        totalWin: this.said(v.labelTotalWin),
        // The tabs the detail built, one a step of the session (T529/BetDetailHistory9968.loadModeItem reads scroll "<index>:<mode>").
        modes: Array.isArray(v.scrollList) ? [...v.scrollList] : null,
        page: v.currentPage ?? null,
        rows: v.table && v.table.node && v.table.node.active ? v.table.node.children.filter((n) => n.active).length : 0,
      };
    },
    detailNext() {
      const v = this.live('BetDetailHistory9968');
      const b = v && v.nextBtn ? v.nextBtn.getComponent(cc.Button) : null;
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no next button';
    },
    closeBetDetail() { return this.pressHandler('onClickClose', undefined, this.nodeAt(AT.betHistory)) ? 'pressed' : 'not pressable'; },
    jackpotRows() {
      const v = this.live('JackpotHistory');
      if (!v || !this.shownAt(AT.jackpotHistory)) return null;
      const cells = this.all('JackpotCellHistory').filter((c) => c.isValid && this.seen(c.node));
      return {
        shown: true, empty: Boolean(v.noJackpotText && v.noJackpotText.active),
        rows: cells.map((c) => Object.fromEntries(['userName', 'jackpotName', 'amount', 'time', 'betLevel']
          .map((k) => [k, this.said(c[k])]))),
        labels: cells.map((c) => c.node.getComponentsInChildren(cc.Label).map((l) => l.string)),
      };
    },
    back() { return this.pressAt(AT.back); },
    // 🔴 The page is frozen before it is thrown away: the client plays a free round out in a second or two of its own time, while a
    // reload with its login takes the best part of a minute on this machine. Paused, the scheduler stops and the writer cannot ask for
    // another step; the socket still carries what the server already sent (e2e/genb-ngokhong-flow.mjs, the same freeze).
    freeze() { cc.director.pause(); return cc.director.isPaused(); },
  };
  window.__slot = h;
  const hook = () => {
    // The client's own toasts (T622/PopupMessageUtil.ts), and what it throws through cc._throw (an error in a scheduled callback).
    const util = h.cls('PopupMessageUtil');
    if (!util || typeof util.prototype.showMessage !== 'function') {
      setTimeout(hook, 50);
      return;
    }
    const shown = util.prototype.showMessage;
    util.prototype.showMessage = function slotMessage(message) {
      try { if (typeof window.__slotToast === 'function') window.__slotToast(String(message).slice(0, 200)); } catch (e) { /* closing */ }
      return shown.apply(this, arguments);
    };
    if (typeof cc._throw === 'function') {
      const thrown = cc._throw;
      cc._throw = function slotThrown(error) {
        try { if (typeof window.__slotThrown === 'function') window.__slotThrown(String((error && error.stack) || error).split('\n').slice(0, 3).join(' | ')); } catch (e) { /* closing */ }
        return thrown.apply(this, arguments);
      };
    }
  };
  hook();
  window.addEventListener('securitypolicyviolation', (e) => {
    if (typeof window.__slotCsp === 'function') window.__slotCsp({ directive: e.effectiveDirective, blockedURI: e.blockedURI });
  }, true);
}

// ------------------------------------------------------------------------------------------------ the recorder
class StepFailed extends Error {}
const rec = {
  startedAt: Date.now(), steps: [], frames: [], cc30: [], decodeErrors: [], toasts: [], csp: [], pageErrors: [], thrown: [],
  foreign: [], httpErrors: [], rest: [], htmlAnswers: [], sockets: [],
  now() { return Date.now() - this.startedAt; },
  step(name, ok, detail) {
    this.steps.push({ name, ok, atMs: this.now(), detail: detail ?? null });
    console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
    if (!ok) throw new StepFailed(name);
  },
};
function parseFrame(payload) {
  if (typeof payload !== 'string') return { binary: true };
  try {
    const frame = JSON.parse(payload);
    const body = Array.isArray(frame) ? frame.find((part, i) => i > 0 && part && typeof part === 'object' && !Array.isArray(part)) : null;
    return { type: Array.isArray(frame) ? frame[0] : null, cmd: body && typeof body.cmd === 'number' ? body.cmd : null, body };
  } catch {
    return { text: '(not JSON)' };
  }
}
// The token never kept, whatever carries it.
const redact = (value) => {
  if (Array.isArray(value)) return value.map(redact);
  if (value && typeof value === 'object') {
    return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, k === 'token' || k === 'tkn' ? '…' : redact(v)]));
  }
  return value;
};
async function attach(context, page) {
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (['http:', 'https:', 'ws:', 'wss:'].includes(url.protocol) && url.host !== cfg.host) rec.foreign.push({ atMs: rec.now(), url: `${url.origin}${url.pathname}` });
  });
  context.on('response', (response) => {
    const url = new URL(response.url());
    if (url.host !== cfg.host) return;
    // HTML answered to a request that is not the page's own navigation (LD1's: an XHR read as JSON gets index.html).
    if (/text\/html/.test(response.headers()['content-type'] ?? '') && response.request().resourceType() !== 'document') {
      rec.htmlAnswers.push({ atMs: rec.now(), path: url.pathname, query: url.search.slice(0, 80), type: response.request().resourceType(), status: response.status() });
    }
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), path: url.pathname, status: response.status() });
    if (url.pathname.startsWith('/api/') || CC30_REST.some((p) => url.pathname === p)) {
      rec.rest.push({ atMs: rec.now(), path: url.pathname, query: url.search.slice(0, 160), http: response.status() });
    }
  });
  context.on('weberror', (e) => {
    const stack = String(e.error().stack ?? `${e.error().name}: ${e.error().message}`);
    rec.pageErrors.push({ atMs: rec.now(), text: stack.split('\n').slice(0, 3).join(' | ').slice(0, 400), where: stack.split('\n').filter((l) => /^\s+at /.test(l)).slice(0, 4).join(' | ').slice(0, 600) });
  });
  await context.exposeBinding('__slotToast', (_, message) => rec.toasts.push({ atMs: rec.now(), message }));
  await context.exposeBinding('__slotThrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__slotCsp', (_, v) => rec.csp.push({ atMs: rec.now(), ...v }));
  await context.addInitScript(installHelpers);
  page.on('websocket', (ws) => {
    const url = new URL(ws.url());
    rec.sockets.push({ atMs: rec.now(), path: url.pathname, host: url.host });
    if (url.pathname === '/socket.io/') {
      // The cc30 door's own frames, decoded as the client decodes them (e2e/sicbo-frames.mjs: socket.io 2 over engine.io 3, the XOR key
      // of this connection's socket-info). One decoder a connection.
      const decoder = createCc30Decoder();
      const hear = (direction) => (frame) => {
        for (const decoded of decoder.push(direction, frame.payload)) {
          if (decoded.kind === 'error') { rec.decodeErrors.push({ atMs: rec.now(), ...decoded }); continue; }
          if (decoded.kind !== 'message') continue;
          rec.cc30.push({ atMs: rec.now(), direction, ev: decoded.ev, ch: decoded.ch ?? null, namespace: decoded.namespace, data: redact(decoded.data) });
        }
      };
      ws.on('framesent', hear('out'));
      ws.on('framereceived', hear('in'));
      return;
    }
    ws.on('framesent', (f) => rec.frames.push({ atMs: rec.now(), socket: url.pathname, direction: 'sent', ...parseFrame(f.payload) }));
    ws.on('framereceived', (f) => rec.frames.push({ atMs: rec.now(), socket: url.pathname, direction: 'received', ...parseFrame(f.payload) }));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}
const cc30 = (direction, ev, from = 0) => rec.cc30.filter((m, i) => i >= from && m.direction === direction && m.ev === ev);
// 🔴 How many commands were asked for, not how many frames carried them: this client sends the same command again, under
// the SAME id, when an answer is more than about two seconds late, and the server answers it with the step it already wrote
// (KTEK-CHUNG, 28/12). Counted by frame, a slow machine reads as more spins than the round ever had. The id's key is the long
// dialect's `commandId` - variant B and C call it `cId`, and reading the wrong key counts every command as one.
const commandsSent = (request, from) => new Set(cc30('out', request, from).map((m) => m.data?.commandId)).size;
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const slot = (page) => ev(page, () => window.__slot.game());
// A step of the long dialect rides under the service and a `data` (HOP-DONG-CUNG-HY-PHAT-TAI.md §3).
const stepOf = (told) => (told ? (told.data?.[SERVICE]?.data ?? told.data) : null);
// The open session the join carries: under the PLAYER'S OWN id, not the service's (Cc30SlotGame.JoinAsync). Picked out by stateType.
const resumeOf = (join) => (join ? Object.values(join).find((v) => v && typeof v === 'object' && v.stateType === SERVICE) ?? null : null);
// The grid a frame carries, reel by reel, as the reels hold it: DataStore9968 binds convertSlotMatrixTBLR, so the wire is COLUMN-major —
// cell (reel, row) is matrix[reel * 3 + row] (HOP-DONG-CUNG-HY-PHAT-TAI.md §5).
const gridOf = (matrix) => (Array.isArray(matrix) && matrix.length === CELLS
  ? Array.from({ length: REELS }, (_, reel) => matrix.slice(reel * ROWS, reel * ROWS + ROWS).join(','))
  : null);

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page, note = '') {
  let lastPress = 0;
  const presses = [];
  const popup = await until(async () => {
    const s = await ev(page, () => (window.__slot ? { ...window.__slot.state(), token: window.__slot.captchaToken() } : null)).catch(() => null);
    if (s?.loggedIn && s.lobby) return s; // a reload signs itself back in with the session it saved: no popup at all
    if (s?.loginSeen && s.token) return s;
    if (s && Date.now() - lastPress > 5_000) {
      const tried = await ev(page, () => window.__slot.pressLogin()).catch(() => null);
      if (tried?.pressed) { presses.push({ auth: tried.auth }); lastPress = Date.now(); }
    }
    return null;
  }, 180_000, 250);
  if (popup?.loggedIn && popup.lobby) {
    rec.step(`the lobby, signed in by the session the page saved${note}`, true, { labels: popup.labels, ledger: gold() });
    await until(() => ev(page, () => window.__slot.pressAt('Canvas/MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
    await page.waitForTimeout(1_000);
    return gold();
  }
  rec.step(`boot: the login popup with a captcha${note}`, Boolean(popup), { presses });
  await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const token = await ev(page, () => window.__slot.captchaToken());
  const pressed = await ev(page, ([u, p, c]) => window.__slot.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  const before = gold();
  const lobby = await until(async () => {
    const s = await ev(page, () => window.__slot.state()).catch(() => null);
    return s?.loggedIn && s.labels.some((l) => digits(l) === before) ? s : null;
  }, 90_000);
  rec.step(`logged in: the lobby, its label the ledger's balance${note}`, pressed === 'pressed' && Boolean(lobby), { labels: lobby?.labels ?? null, ledger: before });
  const closed = await until(() => ev(page, () => window.__slot.pressAt('Canvas/MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
  console.log(`NOTE the phishing warning ${closed ? 'closed' : 'did not show'}`);
  await page.waitForTimeout(1_000);
  return before;
}

// The keyed jackpot frame the lobby is told (10000 with JsKt): what the tile kts_9968 shows, read from the wire itself.
function keyedJackpots() {
  const frames = rec.frames.filter((f) => f.direction === 'received' && f.cmd === 10_000 && typeof f.body?.JsKt === 'string');
  const last = frames[frames.length - 1];
  if (!last) return null;
  try {
    return { tiles: JSON.parse(last.body.JsKt.replace(/^\\/, '')), socket: last.socket };
  } catch (error) {
    return { error: String(error.message ?? error), raw: last.body.JsKt.slice(0, 200) };
  }
}

// The tile pressed from the lobby: the scene, the join sent and the join answered.
async function enterTile(page) {
  const from = rec.cc30.length;
  const tile = await until(() => ev(page, (id) => { const o = window.__slot.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 60_000, 1_000);
  const shown = await until(async () => { const s = await slot(page).catch(() => null); return s?.ready ? s : null; }, 180_000, 500);
  const joinSent = await until(() => cc30('out', JOIN_REQUEST, from)[0], 30_000);
  const joined = await until(() => cc30('in', JOIN_RESULT, from)[0], 30_000);
  // The join's own frame is never nested — the dialect nests state-updated alone (Cc30SlotGame.JoinAsync).
  return { from, tile, shown, joinSent, join: joined?.data ?? null };
}

// A paid spin through the spin button: its request, the step it is answered with, what the books hold, and what the board drew.
async function spinThrough(page, label, watchReels = true) {
  const ready = await until(async () => { const s = await slot(page); return s?.spinnable ? s : null; }, 90_000);
  const from = rec.cc30.length;
  const before = gold();
  const pressed = await ev(page, () => window.__slot.spin());
  const sent = await until(() => cc30('out', SPIN_REQUEST, from)[0], 20_000);
  const told = await until(() => cc30('in', STATE_UPDATED, from)[0], 30_000);
  const step = stepOf(told);
  const session = step?.id ? sessionOf(step.id) : null;
  // 🔴 Does the board show what the server sent? The reels must land on the grid the frame carries, and every cell must draw ITS OWN
  // picture — a client that draws its own grid, or draws nothing at all, passes every frame and ledger check there is.
  const want = watchReels ? gridOf(step?.lastEvent?.normalGameResult?.matrix) : null;
  const landed = want ? await until(async () => {
    const seen = await ev(page, () => window.__slot.grids()).catch(() => null);
    const main = seen?.find((g) => !g.free) ?? null;
    return main && JSON.stringify(main.shown) === JSON.stringify(want) ? main : null;
  }, 40_000, 250) : null;
  const cells = want ? await ev(page, () => window.__slot.cells()).catch(() => null) : null;
  const blankCells = (cells ?? []).filter((c) => c.missing);
  if (want && (!landed || blankCells.length)) {
    const seen = await ev(page, () => window.__slot.grids()).catch(() => null);
    console.log(`NOTE the main reels ${landed ? 'landed on' : 'NEVER landed on'} the grid the server sent for ${label}: sent ${JSON.stringify(want)}, shown ${JSON.stringify(seen?.find((g) => !g.free)?.shown ?? null)}`);
    for (const cell of blankCells) console.log(`  a cell the bundle has no picture for: ${JSON.stringify(cell)}`);
  }
  return { label, ready: Boolean(ready), pressed, from, before, sent: sent?.data ?? null, step, session, want, landed: Boolean(landed), cells, blankCells };
}

// Out of the game with a session still open, and back in: the page is FROZEN first, then reloaded (the client signs itself back in).
async function freezeAndReturn(page, publicId, what, already = null) {
  const frozen = already ?? await ev(page, () => window.__slot.freeze());
  // Every read here spawns a psql of its own, so the beat is wide on purpose: a quarter-second poll over minutes is a thousand
  // processes, and this machine answers a page's own login the slower for them.
  const halfway = await until(() => {
    const row = publicId ? sessionOf(publicId) : null;
    return row?.status === 1 ? { ...row, steps: popOf(publicId).steps } : null;
  }, 60_000, 500);
  await page.reload({ waitUntil: 'load' });
  await logIn(page, ` (back in with ${what})`);
  const back = await enterTile(page);
  return { frozen, halfway, back, resume: resumeOf(back.join) };
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-cunghyphattai', '--note', 'genb-cunghyphattai-flow']);
  // Twenty-four pools, four tiers at each of six bet levels (V1050), every one at its seed before a spin is played.
  const pools = poolsByKey();
  const seeded = Object.fromEntries(Object.entries(TIERS).map(([tier, name]) => [name, pool(BET_LEVEL, Number(tier))]));
  const atSeed = Object.entries(pools).every(([key, amount]) => {
    const [level, name] = key.split('_');
    const tier = Number(Object.entries(TIERS).find(([, n]) => n === name)[0]);
    return amount === seedOf(Number(level), tier);
  });
  rec.step(`629's switch opened on this run's database, its ${BET_LEVELS * 4} pools (four tiers at each of ${BET_LEVELS} bet levels, V1050) every one at its seed`,
    switched.length > 0 && poolCount() === BET_LEVELS * 4 && Object.keys(pools).length === BET_LEVELS * 4 && atSeed
    && seeded.GRAND > seeded.MAJOR && seeded.MAJOR > seeded.MINOR && seeded.MINOR > seeded.MINI && seeded.MINI > 0,
    { pools, count: poolCount(), ofThisLevel: seeded });

  const browser = await chromium.launch({
    headless: env.E2E_HEADED !== '1',
    executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
  });
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  const page = await context.newPage();
  rec.page = page;
  await attach(context, page);
  try {
    // 1. What the player came in with: the ledger before a single spin, which step 13 reads the whole run against.
    await page.goto(cfg.base);
    const startedWith = await logIn(page);

    // 2. The lobby's keyed jackpot: the four GRAND keys of bet levels 3 to 6, each the ledger's own.
    const keyed = await until(() => keyedJackpots(), 30_000, 500);
    const told = keyed?.tiles?.[TILE] ?? null;
    const ledgerKeys = Object.fromEntries(TILE_LEVELS.map((level) => [`${POOL_PREFIX}${level}_GRAND`, pool(level, GRAND)]));
    rec.step(`the lobby's keyed jackpot frame (10000, JsKt): ${TILE} carries the GRAND of bet levels ${TILE_LEVELS.join(', ')} and nothing else, each the ledger's`,
      Boolean(told) && JSON.stringify(Object.keys(told).sort()) === JSON.stringify(Object.keys(ledgerKeys).sort())
      && Object.entries(ledgerKeys).every(([key, amount]) => told[key] === amount),
      { told, ledger: ledgerKeys, tiles: keyed?.tiles ? Object.keys(keyed.tiles) : null });

    // 3. The tile: the bundle, the scene, the cc30 socket, the join and the jackpot channel.
    const entered = await enterTile(page);
    const join = entered.join;
    const jackpotTold = await until(() => rec.cc30.find((m, i) => i >= entered.from && m.direction === 'in' && m.ev === JACKPOT_UPDATED), 30_000);
    const socket = rec.sockets.find((s) => s.path === '/socket.io/');
    await page.screenshot({ path: path.join(cfg.artifacts, `cunghyphattai-${cfg.portal}-open.png`) });
    rec.step(`the tile ${TILE}: the scene g9968 on the cc30 socket of the site; the join answered with mBet = the ladder and the wallet the ledger holds`,
      Boolean(entered.tile) && Boolean(entered.shown) && socket?.host === cfg.host && Boolean(entered.joinSent)
      && join?.extendData?.mBet === LADDER && join?.extendData?.metaDataUser?.currentWalletAmount === gold()
      && join?.groupChannelName === JACKPOT_CHANNEL && entered.shown.trialMode === false,
      { tile: entered.tile, socket: socket ?? null, sent: entered.joinSent?.data ?? null,
        join: join ? { mBet: join.extendData?.mBet ?? null, wallet: join.extendData?.metaDataUser?.currentWalletAmount ?? null,
          groupChannelName: join.groupChannelName ?? null, eBet: join.extendData?.eBet ?? null } : null });
    // The client keeps its pools under "<bet level>_<TIER>": all 24, and the four labels of the bar are THIS level's four.
    const expectedKeys = Object.keys(poolsByKey()).sort();
    const ofLevel = Object.fromEntries(Object.entries(TIERS).map(([tier, name]) => [name, pool(BET_LEVEL, Number(tier))]));
    // The four pools do not appear at their figure: the bar counts each label up to it from zero and takes the best part of a
    // minute to arrive (T322/Jackpot.renderJP, time 300). The wait is for the figure, not for a number to be there.
    const labelled = await until(async () => {
      const s = await slot(page);
      return Object.entries(ofLevel).every(([name, amount]) => digits(s.jackpotLabels[name]) === amount) ? s : null;
    }, 180_000);
    const screen = labelled ?? await slot(page);
    rec.step(`the jackpot channel's jud: all ${BET_LEVELS * 4} keys, and the four labels of the bar = the ledger's four pools of THIS bet level, the stake "${BET_SHOWN}" of ${COIN} a line`,
      jackpotTold?.namespace === JACKPOT_NAMESPACE && Boolean(labelled)
      && JSON.stringify(screen.jackpotKeys) === JSON.stringify(expectedKeys)
      && walletIs(screen, gold()) && screen.betLabel === BET_SHOWN && screen.currentBetData === BET && digits(screen.denomLabel) === COIN
      // The extra bet of this version is nailed to one (Bet9968.updateExtraBet) and the join carries no eBet, which nothing reads.
      && screen.currentExtraBetData === 1 && join?.extendData?.eBet === undefined,
      { jud: jackpotTold ? { namespace: jackpotTold.namespace, ch: jackpotTold.ch } : null, ofLevel, expectedKeys,
        screen: { wallet: screen.wallet, bet: screen.betLabel, betData: screen.currentBetData, denom: screen.denomLabel, extra: screen.currentExtraBetData,
          jackpotLabels: screen.jackpotLabels, keys: screen.jackpotKeys } });

    // 4. A paid spin that pays nothing, ordered.
    order(ORDER.nothing);
    const blank = await spinThrough(page, 'nothing');
    const blankWallet = await until(async () => { const s = await slot(page); return walletIs(s, gold()) ? s : null; }, 60_000);
    rec.step(`a paid spin an operator ordered to pay nothing: ${SPIN_REQUEST} {betId:"${BET_ID}"} answered by ${STATE_UPDATED}, the reels landing on the grid the server sent with every cell drawing its own picture, the session in the books, the ledger = before − ${BET}`,
      blank.ready && blank.pressed === 'pressed' && blank.sent?.betId === BET_ID && blank.step?.serviceId === SERVICE
      && blank.step?.betId === BET_ID && blank.step?.isTrialMode === false && blank.step?.isFinished === true
      && Array.isArray(blank.step?.normalGameMatrix) && blank.step.normalGameMatrix.length === CELLS
      && Array.isArray(blank.step?.extend?.bRoll) && blank.step.extend.bRoll.length === BAR_CELLS
      && blank.landed && blank.cells?.length >= CELLS && blank.blankCells.length === 0
      && blank.session?.totalBet === BET && blank.session.won === 0 && blank.session.status === 2
      && gold() === blank.before - BET && Boolean(blankWallet),
      { sent: blank.sent, step: blank.step ? { id: blank.step.id, version: blank.step.version, betId: blank.step.betId,
        matrix: blank.step.normalGameMatrix, bar: blank.step.extend?.bRoll ?? null, isFinished: blank.step.isFinished,
        winAmount: blank.step.winAmount ?? null } : null,
        cellsSeen: blank.cells?.length ?? 0, blankCells: blank.blankCells, shown: blank.want,
        books: blank.session, ledger: gold(), wallet: (blankWallet ?? await slot(page)).wallet });

    // 5. Two spins the server draws by itself.
    // 🔴 A drawn spin may open the free round of its own accord: play whatever it opened out to the end before the books are read,
    // or the step is red by luck alone (00-CHUNG.md).
    const drawnBefore = gold();
    const drawn = [];
    for (const round of [1, 2]) {
      const spun = await spinThrough(page, `drawn ${round}`);
      const finished = spun.step?.id
        ? await until(() => { const row = sessionOf(spun.step.id); return row?.status === 2 ? row : null; }, 300_000, 500)
        : null;
      drawn.push({ ...spun, session: finished ?? spun.session });
    }
    const paid = drawn.reduce((sum, s) => sum + (s.session?.won ?? 0), 0);
    const drawnWallet = await until(async () => { const s = await slot(page); return walletIs(s, gold()) ? s : null; }, 90_000);
    rec.step('two spins the server drew by itself, each played out to the end: two sessions finished in the books, the ledger = before − two bets + what they paid',
      drawn.every((s) => s.pressed === 'pressed' && s.session?.totalBet === BET && s.session.status === 2 && s.landed && s.blankCells.length === 0)
      && gold() === drawnBefore - 2 * BET + paid && Boolean(drawnWallet),
      { sessions: drawn.map((s) => s.session), paid, ledger: gold(), wallet: (drawnWallet ?? await slot(page)).wallet });

    // 6. The credits of the bar, ordered: the Gong collects the largest credit the bar holds, and it rides as crAmt on the step.
    order(ORDER.credits);
    const collected = await spinThrough(page, 'credits');
    const creditSession = collected.step?.id ?? null;
    const creditBooks = creditSession
      ? await until(() => { const row = sessionOf(creditSession); return row?.status === 2 ? row : null; }, 300_000, 500) : null;
    const creditWallet = await until(async () => { const s = await slot(page); return walletIs(s, gold()) ? s : null; }, 90_000);
    const credits = collected.step?.extend?.crAmt ?? null;
    rec.step('the credits of the bar, ordered: the Gong collected the bar\'s largest credit, the step carries it as extend.crAmt, and the ledger is up by what the session paid',
      collected.pressed === 'pressed' && typeof credits === 'number' && credits > 0
      && creditBooks?.status === 2 && creditBooks.totalBet === BET && creditBooks.won >= credits
      && gold() === collected.before - BET + creditBooks.won && Boolean(creditWallet),
      { crAmt: credits, bar: collected.step?.extend?.bRoll ?? null, nbRoll: collected.step?.extend?.nbRoll ?? null,
        books: creditBooks, ledger: gold(), wallet: (creditWallet ?? await slot(page)).wallet });

    // 7. The free round, ordered: ten free spins the client plays by itself.
    order(ORDER.freeRound);
    const freeFrom = rec.cc30.length;
    const opened = await spinThrough(page, 'free round');
    // 🔴 Frozen here, before a single check is run: the client plays the ten free spins out in seconds of its own time while
    // every check below costs a round trip to psql, and a round already over cannot be left in the middle of.
    const frozenEarly = await ev(page, () => window.__slot.freeze());
    const freeSession = opened.step?.id ?? null;
    const awarded = opened.step?.lastEvent?.normalGameResult?.fg ?? null;
    rec.step(`the free round an operator ordered: the opening spin granted ${FREE_SPINS} free spins and said so on its own result, and the page is frozen with the round still open`,
      opened.pressed === 'pressed' && awarded === FREE_SPINS && opened.step?.freeGameTotal === FREE_SPINS
      && opened.step?.isFinished === false && opened.session?.status === 1 && frozenEarly === true,
      { step: opened.step ? { id: freeSession, fg: awarded, freeGameTotal: opened.step.freeGameTotal,
        freeGameRemain: opened.step.freeGameRemain ?? null, isFinished: opened.step.isFinished } : null,
        books: opened.session, frozen: frozenEarly });

    // 8. 🔴 The page, frozen with free spins still owed, reloaded.
    const away = await freezeAndReturn(page, freeSession, 'the free round still owed', frozenEarly);
    const resumed = away.resume;
    const resumeKeys = resumed?.lastEvent ? Object.keys(resumed.lastEvent).filter((k) => k.endsWith('Result')) : [];
    const backShown = await until(async () => { const s = await slot(page).catch(() => null); return s?.ready && s.sessionId ? s : null; }, 180_000, 500);
    const finishedOff = freeSession
      ? await until(() => { const row = sessionOf(freeSession); return row?.status === 2 ? row : null; }, 600_000, 1_000) : null;
    // 🔴 The books run AHEAD of the record: a frame is sent, the server answers and the session closes while the browser's own
    // event for that frame is still on its way over CDP. Counting the requests the moment the books say "finished" came up one
    // short of the ten that were really sent. Wait for the record to catch up, then take whatever it holds.
    const freeRequests = (await until(() => {
      const n = commandsSent(FREE_REQUEST, freeFrom);
      return n >= FREE_SPINS ? n : null;
    }, 30_000, 500)) ?? commandsSent(FREE_REQUEST, freeFrom);
    // The result popup of the round counts its number up and closes itself: the highest it showed is the total it ended on.
    let result = null;
    await until(async () => {
      const s = await slot(page).catch(() => null);
      const total = s?.totalWin;
      if (total?.win && (digits(total.win) ?? 0) >= (digits(result?.win) ?? 0)) result = total;
      return digits(result?.win) === finishedOff?.won ? result : null;
    }, 120_000, 200);
    const freeWallet = await until(async () => { const s = await slot(page); return walletIs(s, gold()) ? s : null; }, 120_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `cunghyphattai-${cfg.portal}-freeround.png`) });
    rec.step('the page frozen mid free round and reloaded: the join carries the open session under the player\'s own user id, unfinished, with free spins still owed and exactly ONE of the three result keys in its lastEvent — and the client plays the rest of it out, the one session paying once',
      away.frozen === true && Boolean(away.halfway) && Boolean(resumed) && Boolean(backShown)
      && String(resumed.id) === String(freeSession) && resumed.stateType === SERVICE && resumed.isFinished === false
      && resumed.commandId === undefined && resumed.freeGameRemain > 0 && resumed.freeGameTotal >= FREE_SPINS
      // 🔴 KTEK-CHUNG §41: a resume frame must carry exactly one of normalGameResult / freeGameResult / bonusGameResult, or
      // T310/DataStorev2.formatData reads `undefined.type` and the scene dies on the way back in.
      && resumeKeys.length === 1 && ['normalGameResult', 'freeGameResult'].includes(resumeKeys[0])
      && String(backShown.sessionId) === String(freeSession)
      && finishedOff?.status === 2 && finishedOff.totalBet === BET
      // The client asks for every free spin the round owes, across the two halves of it; a retrigger inside adds two more, so the
      // count is only ever compared downwards.
      && freeRequests >= FREE_SPINS
      && gold() === opened.before - BET + finishedOff.won && Boolean(freeWallet),
      { frozen: away.frozen, halfway: away.halfway,
        resume: resumed ? { id: resumed.id, isFinished: resumed.isFinished, freeGameRemain: resumed.freeGameRemain,
          freeGameTotal: resumed.freeGameTotal, lastEvent: resumed.lastEvent ? Object.keys(resumed.lastEvent) : null } : null,
        resumeKeys, freeRequests, books: finishedOff, popup: result,
        ledger: gold(), wallet: (freeWallet ?? await slot(page)).wallet });

    // 9. The jackpot, ordered. A paid spin cannot reach it: the order opens the free round, a Gong lands on a locked cell, and the
    // WHEEL at the end of the round pops the tier. The pop pays this level's GRAND as the spin leaves it — what it held plus this
    // spin's own share of its stake — and the other 23 pools do not move.
    const poolsBefore = poolsByKey();
    const popAmount = pool(BET_LEVEL, GRAND) + Math.floor((BET * contributionBp(BET_LEVEL, GRAND)) / 10_000);
    order(ORDER.jackpot, GRAND);
    const jackpotFrom = rec.cc30.length;
    const popped = await spinThrough(page, 'jackpot');
    const jackpotSession = popped.step?.id ?? null;
    // 🔴 Out and back in while the WHEEL is owed: this version's second open state, and the one the family has not had before.
    // The board turns itself fifteen seconds after it opens (MiniGameDirector9968.setTriggerMiniGame, waitingTimeForAutoTrigger 15 in
    // g9968L.fire), so the run cannot hold it: the page is frozen the moment the books say the wheel is owed.
    const owing = jackpotSession
      ? await until(() => { const row = sessionOf(jackpotSession); return row?.status === 1 && row.next === '4' ? row : null; }, 300_000, 500)
      : null;
    const wheelAway = await freezeAndReturn(page, jackpotSession, 'the jackpot wheel owed');
    const wheelResume = wheelAway.resume;
    const wheelKeys = wheelResume?.lastEvent ? Object.keys(wheelResume.lastEvent).filter((k) => k.endsWith('Result')) : [];
    const wheelUp = await until(async () => { const s = await slot(page).catch(() => null); return s?.wheelShown ? s : null; }, 180_000, 250);
    await page.screenshot({ path: path.join(cfg.artifacts, `cunghyphattai-${cfg.portal}-wheel.png`) });
    rec.step('the page frozen with the jackpot wheel owed and reloaded: the join carries that session back with bonusGameRemain still owed, one result key in its lastEvent, and the board of the wheel comes up again',
      Boolean(owing) && wheelAway.frozen === true && Boolean(wheelResume)
      && String(wheelResume.id) === String(jackpotSession) && wheelResume.isFinished === false
      && wheelResume.bonusGameRemain >= 1 && wheelResume.bonusPlayRemain === wheelResume.bonusGameRemain
      && wheelKeys.length === 1 && Boolean(wheelUp),
      { owing, frozen: wheelAway.frozen,
        resume: wheelResume ? { id: wheelResume.id, isFinished: wheelResume.isFinished, bonusGameRemain: wheelResume.bonusGameRemain,
          bonusPlayRemain: wheelResume.bonusPlayRemain, bonusGameTotal: wheelResume.bonusGameTotal ?? null,
          lastEvent: wheelResume.lastEvent ? Object.keys(wheelResume.lastEvent) : null } : null,
        countdown: wheelUp?.wheelCountdown ?? null });
    // The wheel: the player's own button first, and the board's countdown behind it either way.
    const wheelFrom = rec.cc30.length;
    const turned = await until(async () => {
      const pressed = await ev(page, () => window.__slot.spinWheel()).catch(() => 'threw');
      const sent = commandsSent(MINI_REQUEST, wheelFrom);
      return sent >= 1 ? { pressed, sent } : null;
    }, 90_000, 1_000) ?? { pressed: 'never pressable', sent: commandsSent(MINI_REQUEST, wheelFrom) };
    const popBooks = jackpotSession
      ? await until(() => { const row = sessionOf(jackpotSession); return row?.status === 2 ? row : null; }, 600_000, 1_000) : null;
    const won = popBooks?.won ?? 0;
    const pops = jackpotSession ? popOf(jackpotSession) : { steps: 0, jackpot: 0 };
    // The pop's own step, as the wire carried it: bonusGameResult.jpInfo "<key>;<amount>". Waited for, not read once: the record
    // trails the books (see the free round above).
    const popOnWire = () => rec.cc30.filter((m, i) => i >= jackpotFrom && m.direction === 'in' && m.ev === STATE_UPDATED)
      .map(stepOf).filter((step) => step?.lastEvent?.bonusGameResult?.jpInfo).pop() ?? null;
    const popStep = await until(popOnWire, 30_000, 500);
    const jpInfo = popStep?.lastEvent?.bonusGameResult?.jpInfo ?? null;
    // The God of Wealth writes his number when the reel stops and the board fades out a few seconds later: keep the last
    // amount he showed rather than hoping to sample the one instant he is on screen.
    let effect = null;
    await until(async () => {
      const s = await slot(page);
      if (s?.wheelWin?.amount) effect = s.wheelWin;
      return digits(effect?.amount) === popAmount ? effect : null;
    }, 180_000, 100);
    const popWallet = await until(async () => { const s = await slot(page); return walletIs(s, gold()) ? s : null; }, 180_000);
    const poolsAfter = poolsByKey();
    // 🔴 The three other tiers of THIS bet level are not still: the same stake feeds all four, so each of them is up by its own
    // share of it and nothing else. It is the twenty pools of the OTHER five levels that must not have moved by a coin.
    const siblings = Object.fromEntries([1, 2, 3].map((tier) => [`${BET_LEVEL}_${TIERS[tier]}`,
      poolsBefore[`${BET_LEVEL}_${TIERS[tier]}`] + Math.floor((BET * contributionBp(BET_LEVEL, tier)) / 10_000)]));
    const grew = Object.entries(siblings).filter(([key, amount]) => poolsAfter[key] !== amount)
      .map(([key, amount]) => ({ key, want: amount, got: poolsAfter[key], was: poolsBefore[key] }));
    const stood = Object.entries(poolsBefore).filter(([key]) => !key.startsWith(`${BET_LEVEL}_`))
      .filter(([key, amount]) => poolsAfter[key] !== amount)
      .map(([key, amount]) => ({ key, was: amount, got: poolsAfter[key] }));
    await page.screenshot({ path: path.join(cfg.artifacts, `cunghyphattai-${cfg.portal}-jackpot.png`) });
    rec.step('the jackpot an operator ordered: the wheel popped the GRAND, bonusGameResult carries jpInfo "<key>;<amount>", the God of Wealth shows it over the board, THIS level\'s GRAND is back at its seed, its three sibling tiers up by their own share of the stake and the twenty pools of the other levels unmoved, the ledger up by the whole win',
      turned.sent >= 1 && typeof jpInfo === 'string'
      && jpInfo.split(';')[0] === `${POOL_PREFIX}${BET_LEVEL}_GRAND` && Number(jpInfo.split(';')[1]) === popAmount
      && pops.jackpot === popAmount && pops.boost === 0 && Boolean(effect) && digits(effect.amount) === popAmount
      && popBooks?.status === 2 && won >= popAmount
      && pool(BET_LEVEL, GRAND) === seedOf(BET_LEVEL, GRAND) && stood.length === 0 && grew.length === 0
      && gold() === popped.before - BET + won && Boolean(popWallet),
      { turned, jpInfo, pop: popAmount, pops, books: popBooks, cutscene: effect,
        grand: pool(BET_LEVEL, GRAND), seed: seedOf(BET_LEVEL, GRAND), moved: stood, siblings: grew,
        ledger: gold(), wallet: (popWallet ?? await slot(page)).wallet });

    // 10. The bet history.
    const total = sessionsPlayed();
    const settings = await until(() => ev(page, () => window.__slot.settings()).then((r) => (r === 'pressed' ? r : null)), 30_000, 500);
    const restFrom = rec.rest.length;
    const openedHistory = await until(() => ev(page, () => window.__slot.betHistoryOpen()).then((r) => (r === 'pressed' ? r : null)), 30_000, 500);
    const rows = await until(async () => { const r = await ev(page, () => window.__slot.betRows()); return r.length > 0 ? r : null; }, 60_000);
    const spinsRest = await restAnswer('/history/getHistoryUserSpins', restFrom);
    const newest = rows?.[0];
    const freeRow = rows?.find((r) => String(r.id) === String(freeSession));
    const jackpotRow = rows?.find((r) => String(r.id) === String(jackpotSession));
    await page.screenshot({ path: path.join(cfg.artifacts, `cunghyphattai-${cfg.portal}-history.png`) });
    rec.step(`the bet history popup: its rows are the books' sessions, ${LINES} lines on each, the free round's row and the pop's row carrying their own dots`,
      settings === 'pressed' && openedHistory === 'pressed' && Boolean(rows) && spinsRest?.http === 200
      && newest?.lines === String(LINES) && digits(newest.totalBet) === BET
      && freeRow?.dots.free === true && jackpotRow?.dots.jackpot === true && jackpotRow?.dots.free === true,
      { settings, opened: openedHistory, rows, total, rest: spinsRest ?? null });
    const pressedDetail = await ev(page, (id) => window.__slot.pressDetail(id), jackpotSession);
    // 🔴 The popup takes its sessionId the moment the answer lands and builds its tabs a beat later
    // (T328/BetDetailHistory.js:132 sets sessionId, T529/BetDetailHistory9968.js:9-35 fills scrollList): asking for the id alone
    // reads the tabs as null off a popup that is drawing them.
    const detail = await until(async () => {
      const v = await ev(page, () => window.__slot.betDetail());
      return v?.shown && String(v.session) === String(jackpotSession) && v.modes?.length ? v : null;
    }, 60_000);
    const summaryRest = await restAnswer('/history/getHistoryUserSpinSummary', restFrom);
    await page.screenshot({ path: path.join(cfg.artifacts, `cunghyphattai-${cfg.portal}-detail.png`) });
    rec.step('the pop\'s row opened: getHistoryUserSpinSummary answered, the detail of that very session is drawn, and its tabs are the session\'s own steps — a normal one, the free spins, and the wheel',
      pressedDetail === 'pressed' && Boolean(detail) && summaryRest?.http === 200
      && Array.isArray(detail.modes) && detail.modes[0] === 'normal'
      && detail.modes.filter((m) => m === 'free').length >= FREE_SPINS
      && detail.modes[detail.modes.length - 1] === 'bonus' && detail.modes.length === pops.steps,
      { pressed: pressedDetail, detail, summary: summaryRest ?? null, steps: pops.steps, won, pop: popAmount });
    const detailFrom = rec.rest.length;
    const pressedNext = await ev(page, () => window.__slot.detailNext());
    const stepPage = await until(async () => { const v = await ev(page, () => window.__slot.betDetail()); return v?.rows > 0 ? v : null; }, 60_000);
    const detailsRest = await restAnswer('/history/getHistoryUserSpinDetails', detailFrom);
    rec.step('the detail\'s next page: getHistoryUserSpinDetails answered and the page of one spin is drawn',
      pressedNext === 'pressed' && detailsRest?.http === 200 && Boolean(stepPage),
      { pressed: pressedNext, details: detailsRest ?? null, page: stepPage ?? null });
    await ev(page, () => window.__slot.closeBetDetail());
    // 🔴 The list comes back more than a second after the detail is closed on this machine: ask until a row is pressable again
    // (KTEK-CHUNG, 28/12), never a fixed wait.
    await until(async () => { const r = await ev(page, () => window.__slot.betRows()).catch(() => []); return r.length > 0 ? r : null; }, 60_000, 500);

    // 11. The jackpot history.
    const jackpotFromRest = rec.rest.length;
    const openedJackpot = await until(() => ev(page, () => window.__slot.jackpotHistoryOpen()).then((r) => (r === 'pressed' ? r : null)), 30_000, 500);
    const jackpotHistory = await until(async () => {
      const v = await ev(page, () => window.__slot.jackpotRows());
      return v?.shown && (v.rows.length > 0 || v.labels.length > 0) ? v : null;
    }, 60_000);
    const jackpotRest = await restAnswer('/jackpothistory/slot', jackpotFromRest);
    await page.screenshot({ path: path.join(cfg.artifacts, `cunghyphattai-${cfg.portal}-jackpothistory.png`) });
    const shows = JSON.stringify(jackpotHistory?.labels ?? []);
    rec.step('the jackpot history popup: jackpothistory/slot answered, the pop listed with its amount and the player\'s own name, a full page with the crowd\'s pops',
      openedJackpot === 'pressed' && jackpotRest?.http === 200 && jackpotHistory?.empty === false
      && shows.includes(popAmount.toLocaleString('en-US')) && shows.includes(displayName) && jackpotHistory.labels.length >= 6,
      { opened: openedJackpot, rest: jackpotRest ?? null, history: jackpotHistory, pop: popAmount, displayName });
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.jackpotHistoryClose));
    await until(async () => { const s = await slot(page).catch(() => null); return s && !s.cutscene.includes('JackpotHistory') ? s : null; }, 30_000, 500);

    // 12. Out to the lobby.
    const left = await until(() => ev(page, () => window.__slot.back()).then((r) => (r === 'pressed' ? r : null)), 30_000, 500);
    const lobby = await until(async () => {
      const s = await ev(page, () => window.__slot.state()).catch(() => null);
      const g = await slot(page).catch(() => null);
      return s?.loggedIn && s.lobby && !g ? s : null;
    }, 120_000, 500);
    const ledger = gold();
    const labelledOut = await until(async () => {
      const s = await ev(page, () => window.__slot.state()).catch(() => null);
      return s?.labels.some((l) => digits(l) === ledger) ? s : null;
    }, 60_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `cunghyphattai-${cfg.portal}-lobby.png`) });
    rec.step('out through the back button: the lobby again, its label = the ledger',
      left === 'pressed' && Boolean(lobby) && Boolean(labelledOut), { left, labels: labelledOut?.labels ?? lobby?.labels ?? null, ledger });

    // 13. The money.
    const { bet: staked, won: paidAll } = books();
    const settledBooks = await settled(() => books(), 30_000, 500);
    rec.step('the money: every transaction of the family sums to zero, and the ledger = what the player came in with − every total bet + every win',
      unbalanced() === 0 && sessionsPlayed() === total && staked === total * BET && gold() === startedWith - staked + paidAll
      && JSON.stringify(settledBooks) === JSON.stringify({ bet: staked, won: paidAll }),
      { unbalanced: unbalanced(), sessions: total, startedWith, staked, paid: paidAll, ledger: gold() });
  } finally {
    await browser.close();
  }
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `cunghyphattai-${cfg.portal}-failed.png`) }).catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
}
const sockets = [...new Set(rec.sockets.map((s) => s.host))];
// LD1 taken out of the page errors (LOG_DEVICE_DEFECT), when it comes whole, on the build and table reviewed alone.
function pageErrorsSeen() {
  const table = LOG_DEVICE_DEFECT.get(`${cfg.portal} ${cfg.clientCommit}`);
  if (table === undefined) return { pageErrors: rec.pageErrors, logDeviceTable: null };
  const reviewed = { expected: table, served: cfg.clientTable || null, same: cfg.clientTable === table };
  if (!reviewed.same) {
    console.log(`NOTE LD1 not excused: build ${cfg.clientCommit.slice(0, 9)} serves table ${cfg.clientTable || 'none'}, not ${table}, the one reviewed`);
    return { pageErrors: rec.pageErrors, logDeviceTable: reviewed };
  }
  const isL1 = (v) => v.text.startsWith("SyntaxError: Unexpected token '<'") && /^\s*at JSON\.parse \(<anonymous>\) \| +at \S*onreadystatechange \(/.test(v.where ?? '');
  const asked = rec.htmlAnswers.filter((h) => h.path === '/' && h.query.startsWith('?fg=') && h.type === 'xhr').length;
  const errors = rec.pageErrors.filter(isL1).length;
  const lobbies = rec.frames.filter((f) => f.direction === 'received' && f.cmd === 100).length;
  const whole = errors === asked && errors <= lobbies;
  console.log(`NOTE LD1 of build ${cfg.clientCommit.slice(0, 9)} (logDeviceURL "" asks the page itself): ${errors} errors, ${asked} answers of HTML, ${lobbies} cmd 100 — ${whole ? 'excused' : 'NOT whole, kept'}`);
  rec.excusedL1 = { table, errors, asked, lobbies, whole };
  return { pageErrors: whole ? rec.pageErrors.filter((v) => !isL1(v)) : rec.pageErrors, logDeviceTable: reviewed };
}
// JP1 taken out of what LD1 left, on the build and table reviewed alone, and only when it came whole.
function lobbyDefectSeen(pageErrors) {
  const table = LOBBY_JACKPOT_DEFECT.get(`${cfg.portal} ${cfg.clientCommit}`);
  if (table === undefined) return { pageErrors, lobbyJackpotTable: null };
  const reviewed = { expected: table, served: cfg.clientTable || null, same: cfg.clientTable === table };
  if (!reviewed.same) {
    console.log(`NOTE JP1 not excused: build ${cfg.clientCommit.slice(0, 9)} serves table ${cfg.clientTable || 'none'}, not ${table}, the one reviewed`);
    return { pageErrors, lobbyJackpotTable: reviewed };
  }
  const isJ1 = (v) => v.text.startsWith("TypeError: Cannot read properties of undefined (reading 'length')")
    && /^\s*at \S*onUpdateJackPotMini \(/.test(v.where ?? '');
  const lobbyJackpots = rec.frames.filter((f) => f.direction === 'received' && f.cmd === 10_000);
  const withThanTai = lobbyJackpots.filter((f) => (f.body?.Js ?? []).some((row) => row.gid === 204)).length;
  const errors = pageErrors.filter(isJ1).length;
  const whole = errors > 0 && withThanTai === 0 && errors <= lobbyJackpots.length;
  console.log(`NOTE JP1 of build ${cfg.clientCommit.slice(0, 9)} (JackpotsNode reads t[204].length unguarded): ${errors} errors, ${lobbyJackpots.length} jackpot frames, ${withThanTai} of them with a 204 row — ${whole ? 'excused' : 'NOT whole, kept'}`);
  rec.excusedJ1 = { table, errors, lobbyJackpots: lobbyJackpots.length, withThanTai, whole };
  return { pageErrors: whole ? pageErrors.filter((v) => !isJ1(v)) : pageErrors, lobbyJackpotTable: reviewed };
}
// C1 taken out of what JP1 left: a cc.Button whose colour transition has no target of its own writes a colour while the scene is
// coming down and throws INSIDE the engine — the whole stack is cocos2d-js-min, with no game script in it, and it fires when the game
// is left with a cutscene still up. g9968L.fire has Overlay buttons with no target (the full-screen catchers of the cutscenes).
// Excused, never silently: the count is printed and any error with a game script in its stack is kept.
function cutsceneDefectSeen(pageErrors) {
  const isC1 = (v) => v.text.startsWith("TypeError: Cannot read properties of null (reading 'color')")
    && /_updateColorTransition/.test(v.where ?? '')
    && (v.where ?? '').split('|').every((frame) => !frame.trim() || /cocos2d-js-min/.test(frame));
  const errors = pageErrors.filter(isC1).length;
  if (errors === 0) return pageErrors;
  console.log(`NOTE C1 of build ${cfg.clientCommit.slice(0, 9)} (a Button colour transition with no target, during teardown): ${errors} excused, engine-only stacks`);
  rec.excusedC1 = { errors };
  return pageErrors.filter((v) => !isC1(v));
}
const seen = pageErrorsSeen();
const lobbySeen = lobbyDefectSeen(seen.pageErrors);
const errorsLeft = cutsceneDefectSeen(lobbySeen.pageErrors);
const checks = [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  ['no uncaught error', errorsLeft.length === 0 && rec.thrown.length === 0, [...errorsLeft, ...rec.thrown].slice(0, 5)],
  ['no request to another origin', rec.foreign.length === 0, rec.foreign.slice(0, 5)],
  ['no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5)],
  ['every REST answer HTTP 200', rec.rest.every((r) => r.http === 200), rec.rest.filter((r) => r.http !== 200).slice(0, 5)],
  ['every socket on the site', sockets.every((h) => h === cfg.host), sockets],
  ['every cc30 frame read', rec.decodeErrors.length === 0, rec.decodeErrors.slice(0, 5)],
];
if (seen.logDeviceTable) checks.push(['the build of the LD1 excuse serves the table reviewed', seen.logDeviceTable.same, seen.logDeviceTable]);
if (lobbySeen.lobbyJackpotTable) checks.push(['the build of the JP1 excuse serves the table reviewed', lobbySeen.lobbyJackpotTable.same, lobbySeen.lobbyJackpotTable]);
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, cc30: messages, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-cunghyphattai-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  cc30: messages,
  lobbyJackpotFrames: frames.filter((f) => f.cmd === 10_000).map((f) => ({ atMs: f.atMs, socket: f.socket, direction: f.direction, JsKt: f.body?.JsKt ?? null, gids: [...new Set((f.body?.Js ?? []).map((row) => row.gid))] })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-cunghyphattai-flow`);
process.exit(ok ? 0 : 1);
