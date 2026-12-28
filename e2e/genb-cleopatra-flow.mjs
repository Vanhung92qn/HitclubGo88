#!/usr/bin/env node
// Bí Mật Cleopatra (the lobby's tile kts_9988, the game 630 in the books; docs/cong/go88/HOP-DONG-BI-MAT-CLEOPATRA.md) through a
// gen B portal's client: the patched web build, on the site e2e/genb-local.mjs makes (phase cleopatra-flow), in a phone's
// Chromium held landscape, driven through the client's own components, as e2e/genb-ankhe-flow.mjs drives Ăn Khế Trả Vàng. The
// third of variant A, and the first game of the family with a GAMBLE — so this phase is what proves the gamble against a real
// browser, beside the free game that is left in the middle of and the hold-and-respin bonus that asks with mg, never rg.
//   1. 630's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's
//      answer read from the test database); the lobby's balance = the ledger's
//   2. the lobby's keyed jackpot frame (10000, JsKt — SlotFrames.LobbyKeyedJackpots): kts_9988 carries FIVE keys, the GRAND of
//      every bet level (AICAP_JP_1_GRAND … AICAP_JP_5_GRAND), each = the ledger's pool of that level
//      (HOP-DONG-BI-MAT-CLEOPATRA.md §7)
//   3. the tile kts_9988: the bundle ktek_slot_9988 and its scene g9988; the cc30 socket on the site (socket.io 2, /socket.io/),
//      the join answered with mBet = the ladder and metaDataUser.currentWalletAmount = the ledger; its jackpot object carries the
//      five pools keyed by BET LEVEL; the jackpot channel's jud; the GRAND label = the pool of the bet on screen
//   4. a paid spin that pays nothing, as an operator orders it: client-normal-spin-request {betId:"10"} answered by
//      state-updated, the session in the books, the ledger = before − 500, the wallet label = the ledger, and the reels land on
//      the grid the frame carries with a picture under every cell
//   5. two spins the server draws by itself: two more sessions, the ledger = the books
//   6. the free game, ordered: three Scatters open ten free spins the client plays by itself (client-free-spin-request × 10), and
//      the run is LEFT in the middle of them — the page reloaded, the tile pressed again, the join's resume frame carrying the
//      session with its free spins still owed — then played out; the free-game cutscene shows what it paid
//   7. the bonus board, ordered: five scarabs open the hold-and-respin board, whose every respin is client-mini-game-request
//      {openCell:0} — never client-respin-request — and which pays once, at its last step
//   8. the jackpot, ordered: the paid spin opens the free game and its first free spin shows the wild on all five reels, so
//      AICAP_JP_1_GRAND pops; the pop's own cutscene shows the amount, the pool is back at exactly its seed, and the ledger is up
//      by the whole win
//   9. the bet history popup (history/getHistoryUserSpins), BEFORE the gamble because the popup only ever asks for six rows and
//      these six spins are exactly them: 243 ways on every row, the free game's dot, the board's and the pop's each on their own
//      row, and the pop's row opened on its summary (history/getHistoryUserSpinSummary) and then a step (…Details)
//  10. the jackpot history popup (jackpothistory/slot): the pop's row, its amount
//  11. the gamble: the button the win lights, a hand picked (client-gamble-spin-request {openCell, totalBet}) — a round that is a
//      whole session of its own in the books, one step of command 6 at version 1 — and, on a round that wins, the win taken
//      (totalBet 0), which moves no money and writes no row
//  12. the round back in the bet history: its row says GameX2 for what the books staked, and opening it draws the gamble card
//      rather than a summary
//  13. out through the back button: the lobby again, the balance label = the ledger
//  14. the money: every transaction of the family (reference kind 25) sums to zero, and the ledger = the grant − every total bet
//      + every win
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
  console.error('genb-cleopatra-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
// The build the site serves, as genb-local.mjs read it (build-info.json's commit, its table of sha256): LD1 and JP1 are excused on it alone.
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';
// LD1 and JP1, the two defects of the builds that do not carry their fixes yet: the same tables and the same narrow excuses as
// e2e/genb-witcher-flow.mjs's, which is where both are written out in full. Neither is this game's.
const LOG_DEVICE_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['go88 6c6370ff743a35dac7c4a40afffb798a3c06b984', 'cab7c1177d72e13667e86792be807c147ff132b0dfe90cd9de70a218c4bc289e'],
]);
const LOBBY_JACKPOT_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['hitclub d92db989d23bd4e17460c962812fc1b98b264a9a', '241d60eefef3c916596352bd9ee6c8015ea740249a3d21aff90e5138962227e1'],
]);
const GAME = 630;
const TILE = 'kts_9988';
const SERVICE = '9988';
const BET_LEVEL = 1; // the bet the scene opens at (A/T511/Config9988.js:94 DEFAULT_BET 500)
const BET = 500;
const BET_ID = '10'; // the bet level's key and the extra level's, as the wire carries them (CoinBet.Id)
const LADDER = '1;500,2;1000,3;5000,4;10000,5;100000';
const PREFIX = 'AICAP_JP_';
const TIERS = { 4: 'GRAND' };
const GRAND = 4;
// 🔴 A pool's key names the BET LEVEL, not the spin's coin (HOP-DONG-BI-MAT-CLEOPATRA.md §7, read off the recording:
// AICAP_JP_4_GRAND moved over a spin of 10,000 and AICAP_JP_5_GRAND fell back to 10,000 × 5,000).
const LEVELS = [1, 2, 3, 4, 5];
const FREE_SPINS = 10; // three Scatters give ten, and this game never retriggers (HOP-DONG §10)
const JACKPOT_CHANNEL = `presence-${SERVICE}-jackpot`;
const JACKPOT_NAMESPACE = `/p-${SERVICE}-jackpot`;
// game.cc30_slot_force kinds (Games.Slots.Cleopatra.CleopatraOrders).
const ORDER = { jackpot: 1, freeGame: 2, bonusGame: 3, nothing: 4 };
// The wire's own names, variant A: long (HOP-DONG-BI-MAT-CLEOPATRA.md §3).
const JOIN_REQUEST = 'client-join-game-request';
const SPIN_REQUEST = 'client-normal-spin-request';
const FREE_REQUEST = 'client-free-spin-request';
const MINI_REQUEST = 'client-mini-game-request';
const GAMBLE_REQUEST = 'client-gamble-spin-request';
// 🔴 This version never sends it: a respin of the bonus board is MINI_REQUEST with openCell 0. The flow counts it to prove so.
const RESPIN_REQUEST = 'client-respin-request';
const JOIN_RESULT = 'client-join-game-result';
const STATE_UPDATED = 'state-updated';
const JACKPOT_UPDATED = 'jud';
// The four keys of a join result that are the dialect's own (Cc30SlotGame.JoinAsync): every other key is the resume, under the
// user's own id.
const DIALECT = new Set(['commandId', 'extendData', 'jackpot', 'groupChannelName']);
// What the client's state machine writes with cc.log alone when it gives up on the wire (T321/gameStateSlot.js:849, 868, 890, 902,
// 1273). A client in DIE mode has unregistered the game and will never ask for anything again.
const DEAD = /\bPANIC MODE\b|\bDIE MODE\b|Mismatch/;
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
// What a pool of a (bet level, tier) holds as a player is shown it — its Cc30SlotJackpot account (kind 67, owned by the pool), its
// seed at the least: Cc30SlotPoolReader reads it the same way.
const pool = (betLevel, tier) => Number(query(
  `SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.cc30_slot_pool AS p
     LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
    WHERE p.game_id = ${GAME} AND p.bet_level = ${betLevel} AND p.tier = ${tier}`));
const seedOf = (betLevel, tier) => Number(query(`SELECT seed FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel} AND tier = ${tier}`));
const contributionBp = (betLevel, tier) => Number(query(`SELECT contribution_bp FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel} AND tier = ${tier}`));
const poolCount = () => Number(query(`SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = ${GAME}`));
// Every pool of the game as the wire keys it: AICAP_JP_<bet level>_<TIER> -> what it holds.
const poolsByKey = () => Object.fromEntries(
  query(`SELECT p.bet_level || ':' || p.tier || ':' || greatest(coalesce(a.balance, 0), p.seed)
           FROM game.cc30_slot_pool AS p LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
          WHERE p.game_id = ${GAME} ORDER BY p.bet_level, p.tier`)
    .split('\n').filter(Boolean)
    .map((row) => { const [level, tier, held] = row.split(':').map(Number); return [`${PREFIX}${level}_${TIERS[tier]}`, held]; }));
// The session the client is playing, as the books hold it.
const sessionOf = (publicId) => {
  const row = query(`SELECT id, total_bet, won, status, version, coalesce(next_command::text, '') FROM game.cc30_slot_session WHERE public_id = '${publicId}'`);
  if (!row) return null;
  const [id, totalBet, won, status, version, next] = row.split('|');
  return { id: Number(id), totalBet: Number(totalBet), won: Number(won), status: Number(status), version: Number(version), next };
};
const sessionsPlayed = () => Number(query(`SELECT count(*) FROM game.cc30_slot_session WHERE player_id = ${playerId} AND game_id = ${GAME}`));
// A gamble round is a session of its own, told apart by the one step of command 6 it holds (the design §5).
const ROUND = `EXISTS (SELECT 1 FROM game.cc30_slot_step AS t WHERE t.session_id = s.id AND t.command = 6)`;
const counted = (where) => {
  const [bet, won, rows] = query(
    `SELECT coalesce(sum(s.total_bet), 0)::bigint, coalesce(sum(s.won), 0)::bigint, count(*)
       FROM game.cc30_slot_session AS s WHERE s.player_id = ${playerId} AND s.game_id = ${GAME} AND ${where}`)
    .split('|').map(Number);
  return { bet, won, rows };
};
// The whole run's money, from the books alone: what every session staked and paid.
const books = () => counted('TRUE');
const spins = () => counted(`NOT ${ROUND}`);
const rounds = () => counted(ROUND);
// The newest gamble round, with the step the wire answered it from.
const lastRound = () => {
  const row = query(
    `SELECT s.public_id, s.total_bet, s.won, s.status, s.version, t.command, t.argument, t.contribution
       FROM game.cc30_slot_session AS s JOIN game.cc30_slot_step AS t ON t.session_id = s.id
      WHERE s.player_id = ${playerId} AND s.game_id = ${GAME} AND t.command = 6 ORDER BY s.id DESC LIMIT 1`);
  if (!row) return null;
  const [publicId, totalBet, won, status, version, command, argument, contribution] = row.split('|');
  return {
    publicId, totalBet: Number(totalBet), won: Number(won), status: Number(status), version: Number(version),
    command: Number(command), argument: Number(argument), contribution: Number(contribution),
  };
};
// Every transaction of the family sums to zero (CLAUDE.md §3.2 rule 7).
const unbalanced = () => Number(query(
  `SELECT count(*) FROM (SELECT t.id FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id
     WHERE t.reference_kind = 25 GROUP BY t.id HAVING sum(e.amount) <> 0) AS x`));
// An operator's order for the player's next paid spin (game.cc30_slot_force, as the admin's page writes it).
const order = (kind, tier = null) => query(
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e-cleopatra')`);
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
// This scene's wallet label holds the number whole, every digit there: its Wallet component carries isFormatWallet = false
// (g9988L.fire, the component on WalletPrefab), so the label runs to the amount (UPDATE_ANIMATE_STYLE, Wallet.js:25) instead of
// being shortened to 5M the way the lobby and some other slots write it. The bet and jackpot labels are whole too. So a wallet is
// read by its digits, and a reading is waited for because the label counts its way there.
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

// ------------------------------------------------------------------------------------------------ in the page
function installHelpers() {
  // The scene's own node paths (g9988L.fire of both clients): what a player reads and what a player presses.
  const AT = {
    wallet: 'Canvas/g9988/GUI/WalletPrefab/RealWalletLabel',
    win: 'Canvas/g9988/GUI/WinAmountPrefab/Label',
    bet: 'Canvas/g9988/GUI/BetPrefab/Label',
    jackpotGrand: 'Canvas/g9988/GUI/JackpotPrefab/GrandJPLabel',
    spin: 'Canvas/g9988/MainGamePrefab/SlotButtonPrefab/SpinBtn',
    freeGame: 'Canvas/g9988/FreeGamePrefab',
    bonusGame: 'Canvas/g9988/BonusGamePrefab',
    freeResult: 'Canvas/g9988/Cutscene/FreeGameResult',
    freeResultWin: 'Canvas/g9988/Cutscene/FreeGameResult/Message/Line_2/WinAmount',
    jackpotWin: 'Canvas/g9988/Cutscene/JackpotWin',
    jackpotWinValue: 'Canvas/g9988/Cutscene/JackpotWin/WinAmount/Label',
    winEffect: 'Canvas/g9988/Cutscene/WinEffect',
    winEffectWin: 'Canvas/g9988/Cutscene/WinEffect/WinInfoHolder/FrameWinAmount/WinAmount/Label',
    // The gamble: the button a win lights on the main screen, then the two hands of its own screen and the way out with the money.
    gambleButton: 'Canvas/g9988/MainGamePrefab/GambleBtn',
    gamble: 'Canvas/g9988/GambleGamePrefab',
    gambleLeft: 'Canvas/g9988/GambleGamePrefab/Mask/CharCleo/Left',
    gambleRight: 'Canvas/g9988/GambleGamePrefab/Mask/CharCleo/Right',
    gambleExit: 'Canvas/g9988/GambleGamePrefab/ExitNode/Exit',
    gambleTotal: 'Canvas/g9988/GambleGamePrefab/MoneyFrame/totalWinText',
    gambleTimes: 'Canvas/g9988/GambleGamePrefab/PlayTimes',
    // What a cutscene left standing is dismissed by: the free game's result has its own ExitBtn, the win and the pop have a
    // full-screen button over them (g9988L.fire). While one of these is up the spin button stays dark.
    freeResultExit: 'Canvas/g9988/Cutscene/FreeGameResult/ExitBtn',
    winEffectSkip: 'Canvas/g9988/Cutscene/WinEffect/gradiant',
    jackpotWinSkip: 'Canvas/g9988/Cutscene/JackpotWin/gradiant',
    gambleResult: 'Canvas/g9988/Cutscene/GambleResult',
    gambleResultWin: 'Canvas/g9988/Cutscene/GambleResult/WinResultBody/WinContent/WinAmount',
    settings: 'Canvas/g9988/GUI/SettingPrefab/Button',
    settingPanel: 'Canvas/g9988/Cutscene/Setting',
    betHistoryBtn: 'Canvas/g9988/Cutscene/Setting/BetHistoryBtn',
    jackpotHistoryBtn: 'Canvas/g9988/Cutscene/Setting/JackpotHistoryBtn',
    jackpotHistory: 'Canvas/g9988/Cutscene/JackpotHistory',
    jackpotHistoryClose: 'Canvas/g9988/Cutscene/JackpotHistory/Panel/ControlPanel/Close',
    back: 'Canvas/g9988/GUI/BackToLobbyPrefab/Button',
    toast: 'Canvas/g9988/toast/stateText',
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
    pathOf(node, root) { const a = []; for (let n = node; n && n !== (root || this.scene()); n = n.parent) a.unshift(n.name); return a.join('/'); },
    // The three rows of a reel as the payline table reads them (T519/SlotTablePayline9988.js:88-95): a reel of four holds a
    // spare above, so the visible three are the last three.
    rows(reel) { const all = (reel && reel.showSymbols) || []; return all.length === 3 ? all : all.slice(1, 4); },
    // 🔴 Every cell of an open table, as the player sees it. This bundle keys its symbol pictures by the sprite frame's NAME, and
    // a name the dictionary misses leaves the cell at opacity 0 holding its old node.symbol (the defect patch AK1 fixed for Ăn
    // Khế): the board goes half empty and nothing else in this flow would notice. symbolName is the name the client ASKED for,
    // node.symbol the one it got.
    cells() {
      return this.all('SlotTablePayline9988').filter((t) => t.isValid && t.node.activeInHierarchy)
        .flatMap((t) => (t.node.reels || []).flatMap((reel, col) => this.rows(reel).map((node, row) => {
          const sym = node.getComponent('SlotSymbol9988') || node.getComponent('SlotSymbol');
          const face = sym && sym.staticSymbol ? sym.staticSymbol : null;
          const sprite = face ? face.getComponent(cc.Sprite) : null;
          const asked = sym ? sym.symbolName ?? null : null;
          return {
            where: `${t.node.isFreeMode ? 'free' : 'main'} ${col},${row}`, asked, symbol: node.symbol ?? null,
            opacity: face ? face.opacity : null,
            frame: sprite && sprite.spriteFrame ? sprite.spriteFrame.name || '<unnamed>' : null,
            // The one reading that holds at any moment of a spin: symbolName is always the argument of the last changeToSymbol
            // call (changeToBlurSymbol never sets it), so assets[symbolName] missing means exactly that that call drew nothing.
            missing: Boolean(sym && asked && !(sym.assets || {})[asked]),
          };
        })));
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
    labelAt(path) {
      const n = this.nodeAt(path);
      const l = n && n.getComponent(cc.Label);
      return l ? l.string : null;
    },
    shownAt(path) { return this.seen(this.nodeAt(path)); },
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
    // What cc.Button does when a tap ends on it: its prefab's clickEvents, then 'click' on its node.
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
    // The button at a path, or the first one under it.
    pressUnder(path) {
      const n = this.nodeAt(path);
      if (!n) return 'no node';
      const b = n.getComponent(cc.Button) ?? n.getComponentsInChildren(cc.Button).find((x) => this.seen(x.node) && x.interactable);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no button';
    },
    buttonWith(handler, data, root) {
      const r = root || this.scene();
      return (r && r.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable
        && b.clickEvents.some((e) => e.handler === handler && (data === undefined || e.customEventData === data)))) || null;
    },
    pressHandler(handler, data, root) { return this.press(this.buttonWith(handler, data, root)); },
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
    // ---- Bí Mật Cleopatra's scene: its own director (A/T511/Director9988.js, on Canvas/g9988) and the store the server's session
    // lands in (A/T511/DataStore9988.js:36 — node.gSlotDataStore.playSession is the state-updated body itself, replaced whole).
    director() { return this.live('Director9988'); },
    cleopatra() {
      const d = this.director();
      if (!d) return null;
      const store = d.node.gSlotDataStore || {};
      const session = store.playSession || {};
      const bet = store.slotBetDataStore && store.slotBetDataStore.data ? store.slotBetDataStore.data : {};
      const jp = this.live('Jackpot9988');
      const spin = this.nodeAt(AT.spin);
      const spinButton = spin && spin.getComponent(cc.Button);
      const last = session.lastEvent || {};
      const extend = session.extend || {};
      return {
        board: (() => { const all = this.cells(); return { seen: all.length, wrong: all.filter((c) => c.missing) }; })(),
        trialMode: Boolean(d.trialMode), mode: store.currentGameMode || null,
        wallet: this.labelAt(AT.wallet), win: this.labelAt(AT.win), betLabel: this.labelAt(AT.bet),
        jackpotLabel: this.labelAt(AT.jackpotGrand),
        currentBetData: bet.currentBetData ?? null, steps: bet.steps ?? null,
        jackpotKeys: jp && jp.jackpotData ? Object.keys(jp.jackpotData).sort() : null,
        jackpotData: jp && jp.jackpotData ? { ...jp.jackpotData } : null,
        spinnable: Boolean(spinButton && spinButton.interactable && this.seen(spin)),
        sessionId: session.id ?? null, version: session.version ?? null, betId: session.betId ?? null,
        isFinished: session.isFinished ?? null, isTrialMode: session.isTrialMode ?? null,
        winAmount: session.winAmount ?? null, winJackpotAmount: session.winJackpotAmount ?? null,
        freeGameTotal: session.freeGameTotal ?? null, freeGameRemain: session.freeGameRemain ?? null,
        bonusGameTotal: session.bonusGameTotal ?? null, bonusGameRemain: session.bonusGameRemain ?? null,
        bonusPlayRemain: session.bonusPlayRemain ?? null,
        totalBonusCredit: extend.totalBonusCredit ?? null, bonusCells: extend.bonus ?? null, raCells: extend.bonus1 ?? null,
        lastEvent: Object.keys(last).sort(),
        jackpotInfo: last.freeGameResult ? last.freeGameResult.jackpotInfo ?? null : null,
        gambleSpin: last.gambleResult ? last.gambleResult.gambleSpin ?? null : null,
        freeShown: this.shownAt(AT.freeGame), bonusShown: this.shownAt(AT.bonusGame),
        gambleShown: this.shownAt(AT.gamble),
        gambleButtonShown: this.shownAt(AT.gambleButton),
        // The gamble button is on screen from the first frame and never hidden: the client only turns its cc.Button off
        // (SlotButton9988.js disableGamble/enableGamble), and _enableGamebleIfAvailable turns it back on once a finished
        // session holds a win. So "a round may be played" is this, not the node being visible.
        // "Take the win" is dark while a round is being played and lights again when the screen falls back to idle
        // (GambleGameDirector9988.js:192 turns it off on a pick, :372 turns it on again), so a win is taken once it lights.
        gambleTakeReady: (() => {
          const n = this.nodeAt(AT.gambleExit);
          const b = n && n.getComponent(cc.Button);
          return Boolean(b && this.seen(n) && b.enabledInHierarchy && b.interactable);
        })(),
        gambleButtonReady: (() => {
          const n = this.nodeAt(AT.gambleButton);
          const b = n && n.getComponent(cc.Button);
          return Boolean(b && this.seen(n) && b.enabledInHierarchy && b.interactable);
        })(),
        gambleTotal: this.labelAt(AT.gambleTotal), gambleTimes: this.labelAt(AT.gambleTimes),
        freeResult: this.shownAt(AT.freeResult) ? { win: this.labelAt(AT.freeResultWin) } : null,
        jackpotWin: this.shownAt(AT.jackpotWin) ? { win: this.labelAt(AT.jackpotWinValue) } : null,
        winEffect: this.shownAt(AT.winEffect) ? { win: this.labelAt(AT.winEffectWin) } : null,
        toast: this.labelAt(AT.toast),
        tables: this.all('SlotTablePayline9988').filter((t) => t.isValid).map((t) => ({
          on: t.node.activeInHierarchy, free: Boolean(t.node.isFreeMode), where: this.pathOf(t.node),
          reels: (t.paylinesMatrix || []).length,
          shown: (t.node.reels || []).map((r) => this.rows(r).map((x) => x.symbol).join(',')),
        })),
        // Where each director's script stands (BaseSlotGameDirector.executeNextScript keeps lastCommand and shifts script): a
        // command that never calls executeNextScript leaves the game standing there, and this is what names it.
        directors: ['Director9988', 'SlotGameDirector9988', 'BonusGameDirector9988', 'GambleGameDirector9988']
          .flatMap((n) => this.all(n).filter((c) => c.isValid && c.enabledInHierarchy)
            .map((c) => ({ of: n, where: this.pathOf(c.node), last: c.lastCommand ?? null, left: (c.script || []).map((x) => x.command) }))),
      };
    },
    // What the reels show right now, reel by reel: the cheapest way to see whether they have landed on the grid just sent.
    grids() {
      return this.all('SlotTablePayline9988').filter((t) => t.isValid && t.node.activeInHierarchy)
        .map((t) => ({ free: Boolean(t.node.isFreeMode), shown: (t.node.reels || []).map((r) => this.rows(r).map((x) => x.symbol).join(',')) }));
    },
    spin() { return this.pressAt(AT.spin); },
    // ---- the gamble (A/T511/GambleGameDirector9988.js). The button is lit by _enableGambleButton once the session is finished
    // and paid something; the two hands are takeLeft / takeRight; the way out with the money is takeWinClick.
    // Presses whichever cutscene is standing in the way, and says which.
    dismiss() {
      const said = [];
      for (const [what, at] of [['free result', AT.freeResultExit], ['win effect', AT.winEffectSkip], ['jackpot win', AT.jackpotWinSkip]]) {
        if (this.shownAt(at)) said.push(`${what}: ${this.pressAt(at)}`);
      }
      return said;
    },
    gambleOpen() { return this.pressAt(AT.gambleButton); },
    gambleHand(option) { return this.pressAt(option === 2 ? AT.gambleRight : AT.gambleLeft); },
    gambleTake() { return this.pressAt(AT.gambleExit); },
    // ---- the two history popups. Both are rows of the settings panel (g9988L.fire: Cutscene/Setting).
    settings() { return this.pressAt(AT.settings); },
    betHistoryOpen() { return this.pressUnder(AT.betHistoryBtn); },
    jackpotHistoryOpen() { return this.pressUnder(AT.jackpotHistoryBtn); },
    betRows() {
      return this.all('BetCellHistory9988').filter((c) => c.isValid && this.seen(c.node)).map((c) => ({
        id: c.playSessionId ?? null,
        session: c.session ? c.session.getComponent(cc.Label).string : null,
        time: c.time ? c.time.getComponent(cc.Label).string : null,
        totalBet: c.totalbet ? c.totalbet.getComponent(cc.Label).string : null,
        won: c.winAmount ? c.winAmount.getComponent(cc.Label).string : null,
        // "243" on a spin, "GameX2" on a round: BetCellHistory9988.js:52-57 writes isDefault ? "GameX2" : "GambleX2", and
        // the bundle's own _frompack/*/BetCellHistory9988.prefab carries isDefault = true in BOTH clients.
        lines: c.betLines ? c.betLines.getComponent(cc.Label).string : null,
        dots: {
          free: Boolean(c.dotFree && c.dotFree.active), jackpot: Boolean(c.dotJackpot && c.dotJackpot.active),
          bonus: Boolean(c.dotBonus && c.dotBonus.active),
        },
        detailButton: Boolean(c.detailBtn && c.detailBtn.activeInHierarchy),
      }));
    },
    pressDetail(id) {
      const cell = this.all('BetCellHistory9988').find((c) => c.isValid && this.seen(c.node) && String(c.playSessionId) === String(id));
      if (!cell) return 'no row';
      const b = cell.detailBtn && cell.detailBtn.getComponent(cc.Button);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no detail button';
    },
    betDetail() {
      const v = this.live('BetDetailHistory9988');
      if (!v || !this.seen(v.node)) return null;
      // A row opens on its summary page — this bundle's is the shared picture one (T328/SlotHistorySummaryImagesv2, in
      // _frompack/*/BetHistory9988.prefab), four lines NORMAL / FREE / JACKPOT / BONUS — EXCEPT a gamble round's, which goes
      // straight to the card (A/T517/BetDetailHistory9988.js:74, :91 — a scroll whose first entry says "gamble" asks page 0).
      const sum = this.live('SlotHistorySummaryImagesv2');
      const card = this.live('GambleHistory9988');
      const said = (label) => (label && label.node && label.node.activeInHierarchy ? label.string : null);
      return {
        shown: true, session: v.sessionId ?? null, title: v.title ? v.title.string : null,
        summary: sum && this.seen(sum.node) ? {
          session: said(sum.sessionLabel), totalWin: said(sum.totalWinLabel),
          kinds: sum.content ? Object.fromEntries(sum.content.children.filter((n) => n.active).map((n) => {
            const item = n.getComponent('ItemWinHistory');
            return [n.typeWin ?? (item ? item.typeWin : '?'), item && item.valueWin ? item.valueWin.getComponent(cc.Label).string : null];
          })) : null,
        } : null,
        gamble: card && this.seen(card.node) ? {
          session: card.sessionLabel ? card.sessionLabel.string : null,
          won: card.totalWin && card.totalWin.active && card.totalWinLabel ? card.totalWinLabel.string : null,
          wonShown: Boolean(card.totalWin && card.totalWin.active),
        } : null,
        page: v.currentPage ?? null,
        rows: v.table && v.table.node && v.table.node.active ? v.table.node.children.filter((n) => n.active).length : 0,
      };
    },
    detailNext() {
      const v = this.live('BetDetailHistory9988');
      const b = v && v.nextBtn ? v.nextBtn.getComponent(cc.Button) : null;
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no next button';
    },
    detailClose() {
      const v = this.live('BetDetailHistory9988');
      const b = v && v.closeButton ? v.closeButton.getComponent(cc.Button) : null;
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no close button';
    },
    // 🔴 The popup has TWO close buttons and the component points at the wrong one: BetHistory9988.prefab wires BOTH
    // BetHistory.closeButton and BetDetailHistory.closeButton to Panel/Detail/Close, which lives inside the detail and goes
    // inactive with it. The list's own close is the one in its control panel (Panel/History/ControlPanel/Close), so the list is
    // closed through betHistoryNode, the node the component itself holds the list by.
    betHistoryClose() {
      const v = this.live('BetHistory');
      const list = v && v.betHistoryNode;
      const b = list ? list.getComponentsInChildren(cc.Button).find((x) => x.node.name === 'Close') : null;
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no close button';
    },
    jackpotRows() {
      const v = this.live('JackpotHistory');
      if (!v || !this.shownAt(AT.jackpotHistory)) return null;
      const cells = this.all('JackpotCellHistory').filter((c) => c.isValid && this.seen(c.node));
      return {
        shown: true, empty: Boolean(v.noJackpotText && v.noJackpotText.active),
        rows: cells.map((c) => Object.fromEntries(['userName', 'jackpotName', 'amount', 'time', 'betLevel']
          .map((k) => [k, c[k] && c[k].getComponent ? (c[k].getComponent(cc.Label) || {}).string ?? null : null]))),
        labels: cells.map((c) => c.node.getComponentsInChildren(cc.Label).map((l) => l.string)),
      };
    },
    back() { return this.pressAt(AT.back); },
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
  startedAt: Date.now(), steps: [], frames: [], cc30: [], decodeErrors: [], toasts: [], csp: [], pageErrors: [], thrown: [], console: [],
  foreign: [], httpErrors: [], rest: [], htmlAnswers: [], sockets: [], blankCells: [], cellsSeen: 0,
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
      // The cc30 door's own frames, decoded as the client decodes them (e2e/sicbo-frames.mjs). One decoder a connection.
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
  // The client's own console: the command manager writes its refusals there rather than throwing, and its state machine says
  // PANIC / DIE with cc.log alone, which is neither an error nor a warning (DEAD).
  page.on('console', (m) => {
    const text = m.text().slice(0, 400);
    if (m.type() !== 'error' && m.type() !== 'warning' && !DEAD.test(text)) return;
    rec.console.push({ atMs: rec.now(), type: m.type(), text });
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}
const cc30 = (direction, ev, from = 0) => rec.cc30.filter((m, i) => i >= from && m.direction === direction && m.ev === ev);
// The commands the page sent, each counted once: an answer slower than about two seconds makes the client send the same command
// again under the same commandId, and the server answers it from the step it already wrote.
const commandsSent = (request, from) => new Set(cc30('out', request, from).map((m) => m.data?.commandId)).size;
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const slot = async (page) => {
  const screen = await ev(page, () => window.__slot.cleopatra());
  // 🔴 Every screen read sweeps the board: when the bundle's dictionary has no picture under the name a cell was asked to show,
  // the cell is drawn at opacity 0 and keeps its old symbol. One such cell at ANY moment of the run is a defect, whether or not a
  // step happened to be looking at it. Opacity on its own proves nothing — a win animation hides the static sprite on purpose —
  // so the sweep asks the dictionary, not the pixel.
  for (const cell of screen?.board?.wrong ?? []) rec.blankCells.push({ atMs: rec.now(), ...cell });
  rec.cellsSeen = Math.max(rec.cellsSeen, screen?.board?.seen ?? 0);
  return screen;
};
// A step of this version always rides under the service and a data (Cc30SlotDialect.Long).
const stepOf = (told) => (told ? (told.data?.[SERVICE]?.data ?? told.data) : null);
// The resume a join carries, under the player's own id: the one key that is not the dialect's.
const resumeOf = (join) => {
  const found = Object.entries(join ?? {}).find(([key, value]) => !DIALECT.has(key) && value && typeof value === 'object');
  return found ? { userId: found[0], frame: found[1] } : null;
};
// 🔴 Every state-updated of one play session must bump version by exactly one. The client checks this itself and goes to DIE mode
// when it does not (T321/gameStateSlot.js:859-872) — a game that never asks again, with the reels left standing on a random grid.
// A rejoin leaves no gap: the resume frame carries the version the last step had, and the step after it is one past that.
function versionLadder() {
  const broken = [];
  let cur = null;
  for (const told of rec.cc30.filter((m) => m.direction === 'in' && m.ev === STATE_UPDATED)) {
    const step = stepOf(told);
    if (!step?.id || typeof step.version !== 'number') {
      broken.push({ atMs: told.atMs, why: 'a step with no id or no version', id: step?.id ?? null, version: step?.version ?? null });
      continue;
    }
    // A command sent twice is answered twice with one step: the client drops the second itself, its gameCommandId already cleared
    // (T321/gameStateSlot.js:1168-1187), so only another version is a gap.
    if (cur && cur.id === step.id && step.version === cur.version) continue;
    if (cur && cur.id === step.id && step.version !== cur.version + 1) {
      broken.push({ atMs: told.atMs, id: step.id, was: cur.version, now: step.version });
    }
    cur = { id: step.id, version: step.version };
  }
  return broken;
}

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page, tag = '') {
  // domcontentloaded, not load: the page keeps asking for the game's own assets long after the document is up, and a reload while
  // a game is open never reaches load inside goto's own 30 s.
  await page.goto(cfg.base, { waitUntil: 'domcontentloaded', timeout: 120_000 });
  let lastPress = 0;
  const presses = [];
  const popup = await until(async () => {
    const s = await ev(page, () => (window.__slot ? { ...window.__slot.state(), token: window.__slot.captchaToken() } : null)).catch(() => null);
    if (s?.loginSeen && s.token) return s;
    if (s && Date.now() - lastPress > 5_000) {
      const tried = await ev(page, () => window.__slot.pressLogin()).catch(() => null);
      if (tried?.pressed) { presses.push({ auth: tried.auth }); lastPress = Date.now(); }
    }
    return null;
  }, 150_000, 250);
  rec.step(`boot: the login popup with a captcha${tag}`, Boolean(popup), { presses });
  await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const token = await ev(page, () => window.__slot.captchaToken());
  const pressed = await ev(page, ([u, p, c]) => window.__slot.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  const before = gold();
  const lobby = await until(async () => {
    const s = await ev(page, () => window.__slot.state()).catch(() => null);
    return s?.loggedIn && s.labels.some((l) => digits(l) === before) ? s : null;
  }, 60_000);
  rec.step(`logged in: the lobby, its label the ledger's balance${tag}`, pressed === 'pressed' && Boolean(lobby), { labels: lobby?.labels ?? null, ledger: before });
  const closed = await until(() => ev(page, () => window.__slot.pressAt('Canvas/MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
  console.log(`NOTE the phishing warning ${closed ? 'closed' : 'did not show'}`);
  await page.waitForTimeout(1_000);
  return before;
}

// The page loaded again. The client signs itself in with the session it stored (GET /api/user/verify) and shows no login popup;
// one whose stored session is gone asks again. Either way the player ends in the lobby, on the ledger's balance.
async function comeBack(page, tag) {
  await page.goto(cfg.base, { waitUntil: 'domcontentloaded', timeout: 120_000 });
  const back = await until(async () => {
    const s = await ev(page, () => (window.__slot ? { ...window.__slot.state(), token: window.__slot.captchaToken() } : null)).catch(() => null);
    return (s?.loggedIn && s.lobby && s.labels.some((l) => digits(l) === gold())) || (s?.loginSeen && s.token) ? s : null;
  }, 150_000, 250);
  if (!back?.loggedIn) { await logIn(page, tag); return; }
  rec.step(`the page loaded again signs itself in with its stored session: the lobby, its label the ledger's balance${tag}`, true, { labels: back.labels, ledger: gold() });
  await until(() => ev(page, () => window.__slot.pressAt('Canvas/MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 8_000, 500);
  await page.waitForTimeout(1_000);
}

// The keyed jackpot frame the lobby is told (10000 with JsKt): what the tile kts_9988 shows, read from the wire itself.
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

// The tile pressed from the lobby: the bundle, the scene, the join sent and the join answered. 🔴 Config9988's own STEPS are the
// same five the server sends, so no key of the ladder tells the two apart: wait for the spin button, which the client only makes
// pressable once the join has been answered.
async function enterTile(page) {
  const from = rec.cc30.length;
  const tile = await until(() => ev(page, (id) => { const o = window.__slot.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 30_000, 1_000);
  const joinSent = await until(() => cc30('out', JOIN_REQUEST, from)[0], 60_000);
  const joined = await until(() => cc30('in', JOIN_RESULT, from)[0], 60_000);
  const shown = await until(async () => {
    const s = await slot(page).catch(() => null);
    return s?.steps && Object.keys(s.steps).length === 5 ? s : null;
  }, 180_000, 500);
  // The join's own frame is never nested — the dialect nests state-updated alone (Cc30SlotGame.JoinAsync).
  return { from, tile, shown, joinSent, join: joined?.data ?? null };
}

// The grid a frame carries, reel by reel, as the client's reels hold it. 🔴 This game's matrix is REEL-major —
// matrix[reel * 3 + row], row 0 on top (A/T511/DataStore9988.js calls convertSlotMatrixTBLR; HOP-DONG §6) — unlike Ăn Khế's.
const gridOf = (matrix) => (Array.isArray(matrix) && matrix.length === 15
  ? Array.from({ length: 5 }, (_, reel) => matrix.slice(reel * 3, reel * 3 + 3).join(','))
  : null);

// A paid spin through the spin button: its request, the step it is answered with, and what the books hold of the session.
async function spinThrough(page, label, watchReels = true) {
  // 🔴 A cutscene left standing keeps the spin button dark, and the free game's result waits on a press of its own: a run on
  // 2026-12-28 sat out the whole ninety seconds after the free game and asked for no bonus board at all. So every couple of
  // seconds of waiting, whatever cutscene is up is pressed away — which is what a player does.
  let waits = 0;
  const dismissed = [];
  const ready = await until(async () => {
    const s = await slot(page);
    if (s?.spinnable) return s;
    if (++waits % 5 === 0) {
      const said = await ev(page, () => window.__slot.dismiss()).catch(() => null);
      if (said?.length) dismissed.push(...said);
    }
    return null;
  }, 150_000, 400);
  if (dismissed.length) console.log(`NOTE a cutscene stood in the way of the spin for ${label}: ${dismissed.join(', ')}`);
  const from = rec.cc30.length;
  const before = gold();
  const pressed = await ev(page, () => window.__slot.spin());
  const sent = await until(() => cc30('out', SPIN_REQUEST, from)[0], 15_000);
  const told = await until(() => cc30('in', STATE_UPDATED, from)[0], 20_000);
  const step = stepOf(told);
  const session = step?.id ? sessionOf(step.id) : null;
  // 🔴 Does the board show what the server sent? Two reads, both cheap: the reels must land on the grid the frame carries, and
  // every cell of the open table must have a picture. A client that draws its own grid, or draws nothing at all, passes every
  // frame and ledger check there is — nothing else in this flow looks at a symbol.
  const want = watchReels ? gridOf(step?.lastEvent?.normalGameResult?.matrix) : null;
  const landed = want ? await until(async () => {
    const seen = await ev(page, () => window.__slot.grids()).catch(() => null);
    const main = seen?.find((g) => !g.free) ?? null;
    return main && JSON.stringify(main.shown) === JSON.stringify(want) ? main : null;
  }, 25_000, 200) : null;
  const cells = want ? await ev(page, () => window.__slot.cells()).catch(() => null) : null;
  const blankCells = (cells ?? []).filter((c) => c.missing);
  if (want && (!landed || blankCells.length)) {
    const seen = await ev(page, () => window.__slot.grids()).catch(() => null);
    console.log(`NOTE the main reels ${landed ? 'landed on' : 'NEVER landed on'} the grid the server sent for ${label}: sent ${JSON.stringify(want)}, shown ${JSON.stringify(seen?.find((g) => !g.free)?.shown ?? null)}`);
    for (const cell of blankCells) console.log(`  a cell the bundle has no picture for: ${JSON.stringify(cell)}`);
  }
  return { label, ready: Boolean(ready), pressed, from, before, sent: sent?.data ?? null, step, session, want, landed: Boolean(landed), cells, blankCells };
}

// The same spin once the books have closed its session: a spin that opened a free game or a bonus board goes on paying after
// its first step, and only the closed row says what it was worth.
async function settled(page, spun) {
  if (!spun.step?.id) return spun;
  const session = await until(() => { const row = sessionOf(spun.step.id); return row?.status === 2 ? row : null; }, 300_000, 1_000);
  return { ...spun, session: session ?? spun.session };
}

// The free spins the server has answered since <from>, oldest first, one for each version.
const freeResults = (from) => {
  const byVersion = new Map();
  for (const step of cc30('in', STATE_UPDATED, from).map(stepOf)) if (step?.lastEvent?.freeGameResult) byVersion.set(step.version, step);
  return [...byVersion.values()];
};
const bonusResults = (from) => {
  const byVersion = new Map();
  for (const step of cc30('in', STATE_UPDATED, from).map(stepOf)) if (step?.lastEvent?.bonusGameResult) byVersion.set(step.version, step);
  return [...byVersion.values()];
};

// 🔴 Back in with free spins still owed. The client reads t.lastEvent and then one of its four results
// (A/T511/DataStore9988.js:40-60): a resume frame carrying none of them throws on undefined.type and the scene dies on the way
// back in. CleopatraFrames.Resume sends normalGameResult, and the free game is rebuilt from freeGameRemain / freeGameTotal.
// 🔴 The page comes here FROZEN (the caller pauses it while a free spin is in the air): the client asks for the next one by
// itself, and one answered between the reading and the reload puts the join a spin ahead of what is asked of it.
async function rejoinMidFree(page, publicId, remain) {
  const row = sessionOf(publicId);
  await comeBack(page, ' (back in with free spins still owed)');
  const back = await enterTile(page);
  const resume = resumeOf(back.join);
  const frame = resume?.frame ?? null;
  const alive = await until(async () => { const s = await slot(page); return s?.freeGameRemain === remain || s?.freeShown ? s : null; }, 90_000, 250);
  rec.step('back in while the free game still owed spins: the join carried the session under the player\'s own id, with the spins it still owed and a lastEvent the client can read',
    Boolean(back.tile) && Boolean(back.joinSent) && Boolean(frame)
    && String(frame.id) === String(publicId) && frame.isFinished === false
    && frame.freeGameTotal === FREE_SPINS && frame.freeGameRemain === remain
    && Boolean(frame.lastEvent?.normalGameResult) && Object.keys(frame.lastEvent).filter((k) => k.endsWith('Result')).length === 1
    && Boolean(alive),
    { userId: resume?.userId ?? null, resume: frame, want: remain, row,
      screen: alive ? { freeGameRemain: alive.freeGameRemain, freeGameTotal: alive.freeGameTotal, lastEvent: alive.lastEvent } : null });
  return true;
}

// One round of the gamble: the button a win lit, a hand, and the session of its own the round writes.
async function gambleRound(page, option) {
  const lit = await until(async () => { const s = await slot(page); return s?.gambleButtonReady ? s : null; }, 120_000, 250);
  const opened = lit ? await ev(page, () => window.__slot.gambleOpen()) : 'no button';
  const screen = await until(async () => { const s = await slot(page); return s?.gambleShown ? s : null; }, 60_000, 250);
  const from = rec.cc30.length;
  const before = gold();
  const roundsBefore = rounds().rows;
  const pressed = screen ? await ev(page, (o) => window.__slot.gambleHand(o), option) : 'no gamble screen';
  const sent = await until(() => cc30('out', GAMBLE_REQUEST, from)[0], 20_000);
  const told = await until(() => cc30('in', STATE_UPDATED, from).map(stepOf).find((s) => s?.lastEvent?.gambleResult), 30_000);
  const written = await until(() => (rounds().rows > roundsBefore ? lastRound() : null), 20_000, 200);
  return { lit: Boolean(lit), opened, entered: Boolean(screen), pressed, from, before, stake: screen?.winAmount ?? null, sent: sent?.data ?? null, told, written };
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-cleopatra', '--note', 'genb-cleopatra-flow']);
  const pools = poolsByKey();
  const seededGrand = pool(BET_LEVEL, GRAND);
  // Five pools, one GRAND at each bet level (V1056), every one at its seed before a spin is played.
  const atSeed = Object.entries(pools).length === 5 && poolCount() === 5;
  rec.step('630\'s switch opened on this run\'s database, its five pools seeded (V1056)',
    switched.length > 0 && atSeed && seededGrand === seedOf(BET_LEVEL, GRAND) && seededGrand > 0,
    { pools, count: poolCount(), grandOfLevel1: seededGrand, seed: seedOf(BET_LEVEL, GRAND) });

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
    // 1. What the player came in with: the ledger before a single spin, which the last step reads the whole run against.
    const startedWith = await logIn(page);

    // 2. The lobby's keyed jackpots: one key for every bet level, because every level has a pool of its own.
    const keyed = await until(() => keyedJackpots(), 30_000, 500);
    const wantKeyed = Object.fromEntries(LEVELS.map((level) => [`${PREFIX}${level}_GRAND`, pool(level, GRAND)]));
    const toldKeyed = keyed?.tiles?.[TILE] ?? null;
    rec.step(`the lobby's keyed jackpot frame (10000, JsKt): ${TILE} carries the GRAND of all five bet levels and nothing else`,
      Boolean(toldKeyed) && JSON.stringify(toldKeyed) === JSON.stringify(wantKeyed),
      { told: toldKeyed, want: wantKeyed, tiles: keyed?.tiles ? Object.keys(keyed.tiles) : null });

    // 3. The tile: the bundle, the scene, the cc30 socket, the join and the jackpot channel.
    const { from, tile, shown, joinSent, join } = await enterTile(page);
    const jackpotTold = await until(() => rec.cc30.find((m, i) => i >= from && m.direction === 'in' && m.ev === JACKPOT_UPDATED), 30_000);
    const socket = rec.sockets.find((s) => s.path === '/socket.io/');
    await page.screenshot({ path: path.join(cfg.artifacts, `cleopatra-${cfg.portal}-open.png`) });
    rec.step(`the tile ${TILE}: the scene g9988 on the cc30 socket of the site; the join answered with mBet = the ladder, the wallet the ledger holds and the five pools`,
      Boolean(tile) && Boolean(shown) && socket?.host === cfg.host && Boolean(joinSent)
      && join?.extendData?.mBet === LADDER && join?.extendData?.metaDataUser?.currentWalletAmount === gold()
      && join?.groupChannelName === JACKPOT_CHANNEL && shown.trialMode === false && shown.spinnable === true
      && JSON.stringify(join?.jackpot ?? null) === JSON.stringify(poolsByKey())
      && JSON.stringify(shown.steps) === JSON.stringify({ 1: 500, 2: 1_000, 3: 5_000, 4: 10_000, 5: 100_000 }),
      { tile, socket: socket ?? null, sent: joinSent?.data ?? null, join, screen: shown, pools: poolsByKey() });
    // The client keeps every pool by the name left once AICAP_JP_ is cut off (T322/Jackpot.js:77) and shows the one of the bet
    // on screen: this game has a single tier, GRAND, so the one label is the bet level's own pool.
    const wantKeys = Object.keys(poolsByKey()).map((key) => key.replace(PREFIX, '')).sort();
    const labelled = await until(async () => {
      const s = await slot(page);
      return s && digits(s.jackpotLabel) === pool(BET_LEVEL, GRAND) ? s : null;
    }, 30_000);
    const screen = labelled ?? await slot(page);
    rec.step('the jackpot channel\'s jud: every pool keyed by its bet level, and the GRAND label = the pool of the bet on screen',
      jackpotTold?.namespace === JACKPOT_NAMESPACE && Boolean(labelled)
      && JSON.stringify(screen.jackpotKeys) === JSON.stringify(wantKeys)
      && digits(screen.wallet) === gold() && digits(screen.betLabel) === BET,
      { jud: jackpotTold ? { namespace: jackpotTold.namespace, ch: jackpotTold.ch } : null,
        label: screen.jackpotLabel, pool: pool(BET_LEVEL, GRAND), keys: screen.jackpotKeys, screen: { wallet: screen.wallet, bet: screen.betLabel } });

    // 4. A paid spin that pays nothing, ordered.
    order(ORDER.nothing);
    const blank = await spinThrough(page, 'nothing');
    const blankWallet = await until(async () => { const s = await slot(page); return digits(s.wallet) === gold() ? s : null; }, 30_000);
    rec.step(`a paid spin an operator ordered to pay nothing: ${SPIN_REQUEST} {betId:"${BET_ID}"} answered by ${STATE_UPDATED}, the session in the books, the ledger = before − ${BET}, the wallet label = the ledger`,
      blank.ready && blank.pressed === 'pressed' && blank.sent?.betId === BET_ID && blank.step?.serviceId === SERVICE
      && blank.step?.betId === BET_ID && blank.step?.isTrialMode === false && blank.step?.isFinished === true
      && blank.session?.totalBet === BET && blank.session.won === 0 && blank.session.status === 2
      && gold() === blank.before - BET && Boolean(blankWallet),
      { sent: blank.sent, step: blank.step ? { id: blank.step.id, version: blank.step.version, betId: blank.step.betId, isFinished: blank.step.isFinished, winAmount: blank.step.winAmount ?? null } : null,
        books: blank.session, ledger: gold(), wallet: (blankWallet ?? await slot(page)).wallet });

    rec.step('that spin on the board: the reels land on the grid the frame carries, and the bundle has a picture for every symbol on the table',
      blank.landed && Array.isArray(blank.cells) && blank.cells.length >= 15 && blank.blankCells.length === 0,
      { sent: blank.want, cellsSeen: blank.cells?.length ?? null, withoutAPicture: blank.blankCells });

    // 5. Two spins the server draws by itself.
    const drawnBefore = gold();
    const drawn = [];
    // 🔴 A spin the server draws can open the free game or the bonus board on its own (about one in two hundred each), and such
    // a session is still open when its first step lands: read what it paid from the books once they have closed it.
    for (const round of [1, 2]) drawn.push(await settled(page, await spinThrough(page, `drawn ${round}`, false)));
    const paid = drawn.reduce((sum, s) => sum + (s.session?.won ?? 0), 0);
    const drawnWallet = await until(async () => { const s = await slot(page); return digits(s.wallet) === gold() ? s : null; }, 60_000);
    rec.step('two spins the server drew by itself: two sessions in the books, the ledger = before − two bets + what they paid',
      drawn.every((s) => s.pressed === 'pressed' && s.session?.totalBet === BET && s.session.status === 2)
      && gold() === drawnBefore - 2 * BET + paid && Boolean(drawnWallet),
      { sessions: drawn.map((s) => s.session), paid, ledger: gold(), wallet: (drawnWallet ?? await slot(page)).wallet });

    // 6. The free game, ordered, LEFT in the middle of and come back to.
    order(ORDER.freeGame);
    const freeFrom = rec.cc30.length;
    const opened = await spinThrough(page, 'free game', false);
    const freeSession = opened.step?.id ?? null;
    const started = await until(async () => { const s = await slot(page); return s?.freeGameTotal === FREE_SPINS ? s : null; }, 90_000, 200);
    // Let a couple of free spins go by, then stop the page where it stands and read the wire for what is still owed. Two, not
    // five: the ten play themselves in about half a minute, and a run that waited for half of them could find none left to resume.
    const midway = await until(() => (freeResults(freeFrom).length >= 2 ? freeResults(freeFrom) : null), 120_000, 100);
    await ev(page, () => cc.director.pause());
    await until(() => freeResults(freeFrom).length >= commandsSent(FREE_REQUEST, freeFrom), 20_000, 100);
    const played = freeResults(freeFrom);
    const remain = played[played.length - 1]?.freeGameRemain ?? null;
    const resumed = remain > 0 && freeSession ? await rejoinMidFree(page, freeSession, remain) : false;
    if (!resumed) await ev(page, () => cc.director.resume());
    const finished = await until(() => { const row = freeSession ? sessionOf(freeSession) : null; return row?.status === 2 ? row : null; }, 240_000, 1_000);
    // The recorder hears a frame through the browser's debug channel, and that channel can lag the server's own commit: a
    // loaded machine closed the session in the books while the last two request frames were still on their way to this
    // process, and the step counted eight of the ten ids the books hold. Let the recorder catch up before counting.
    await until(() => (commandsSent(FREE_REQUEST, freeFrom) >= FREE_SPINS ? true : null), 30_000, 100);
    const freeFrames = cc30('out', FREE_REQUEST, freeFrom);
    const freeIds = [...new Set(freeFrames.map((m) => m.data?.commandId ?? '(none)'))];
    const freeRequests = freeIds.length;
    const stalled = finished ? null : await slot(page).catch(() => null);
    if (stalled) console.log('the free game stood still —', JSON.stringify({ directors: stalled.directors, tables: stalled.tables }));
    const cutscene = await until(async () => { const s = await slot(page); return s?.freeResult ? s.freeResult : null; }, finished ? 120_000 : 5_000);
    const freeWallet = await until(async () => { const s = await slot(page); return digits(s.wallet) === gold() ? s : null; }, 120_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `cleopatra-${cfg.portal}-freegame.png`), timeout: 15_000 }).catch(() => {});
    rec.step(`the free game played out across a reload: three Scatters gave ${FREE_SPINS} spins, the client asked ${FREE_REQUEST} for every one of them by itself, the cutscene showed what they paid, and the ledger = before − ${BET} + what it won`,
      Boolean(started) && started.freeGameTotal === FREE_SPINS && Boolean(midway) && resumed
      && finished?.status === 2 && finished.totalBet === BET && freeRequests === FREE_SPINS
      && Boolean(cutscene) && digits(cutscene.win) === finished.won
      && gold() === opened.before - BET + finished.won && Boolean(freeWallet),
      { freeRequests, want: FREE_SPINS, frames: freeFrames.length, ids: freeIds,
        versions: freeResults(freeFrom).map((step) => step.version),
        leftWith: remain, resumed, books: finished, cutscene, ledger: gold(),
        wallet: (freeWallet ?? await slot(page)).wallet, directors: stalled?.directors ?? null });

    // 7. The bonus board, ordered: five scarabs, and every respin of it is a mini game request of openCell 0.
    order(ORDER.bonusGame);
    const bonusFrom = rec.cc30.length;
    const bonusSpin = await spinThrough(page, 'bonus board', false);
    const bonusSession = bonusSpin.step?.id ?? null;
    const board = await until(async () => { const s = await slot(page); return s?.bonusGameTotal > 0 ? s : null; }, 90_000, 200);
    const bonusBooks = bonusSession ? await until(() => { const row = sessionOf(bonusSession); return row?.status === 2 ? row : null; }, 300_000, 1_000) : null;
    await until(() => bonusResults(bonusFrom).length >= commandsSent(MINI_REQUEST, bonusFrom), 20_000, 200);
    const respins = bonusResults(bonusFrom);
    const asked = cc30('out', MINI_REQUEST, bonusFrom);
    const bonusWallet = await until(async () => { const s = await slot(page); return digits(s.wallet) === gold() ? s : null; }, 120_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `cleopatra-${cfg.portal}-bonus.png`), timeout: 15_000 }).catch(() => {});
    // The board pays once, at its last step (HOP-DONG §4, read off the recording): no step before it carries a winAmount of its own.
    const paysOnce = respins.filter((s) => (s.lastEvent.bonusGameResult.winAmount ?? 0) > 0).length;
    rec.step(`the bonus board an operator ordered: five scarabs opened it, every respin went out as ${MINI_REQUEST} {openCell:0} and NEVER as ${RESPIN_REQUEST}, the board paid once at its last step, and the ledger = before − ${BET} + what it won`,
      Boolean(board) && board.bonusGameTotal === 3 && asked.length > 0
      && asked.every((m) => m.data?.openCell === 0) && commandsSent(RESPIN_REQUEST, bonusFrom) === 0
      && respins.length >= commandsSent(MINI_REQUEST, bonusFrom) && paysOnce === 1
      && bonusBooks?.status === 2 && bonusBooks.totalBet === BET && bonusBooks.won > 0
      && gold() === bonusSpin.before - BET + bonusBooks.won && Boolean(bonusWallet),
      { spin: { ready: bonusSpin.ready, pressed: bonusSpin.pressed, sent: Boolean(bonusSpin.sent), step: bonusSpin.step?.id ?? null },
        respins: respins.length, asked: asked.length, openCells: [...new Set(asked.map((m) => m.data?.openCell))],
        respinRequests: commandsSent(RESPIN_REQUEST, bonusFrom), paysOnce, credit: board?.totalBonusCredit ?? null,
        books: bonusBooks, ledger: gold(), wallet: (bonusWallet ?? await slot(page)).wallet });

    // 8. The jackpot, ordered. The pop pays the pool as this spin leaves it: what it held before plus this spin's own share of its
    // stake. The session's own won is more than that, because the free spins pay too.
    const poolBefore = pool(BET_LEVEL, GRAND);
    const popAmount = poolBefore + Math.floor((BET * contributionBp(BET_LEVEL, GRAND)) / 10_000);
    order(ORDER.jackpot, GRAND);
    const popFrom = rec.cc30.length;
    // 🔴 The pop's cutscene plays on the FIRST free spin and is gone inside ten seconds: JackpotWin9988.js runs its number up over
    // totalDuration = 10, holds the whole amount for delayShowTime = 1.5, fades out and then clears the label. The session's own
    // row only reaches status 2 once the client has asked for all ten free spins, long after that — so the screen is watched from
    // the press on, keeping every amount the cutscene shows, instead of being read once the books have caught up.
    let effect = null;
    let watching = true;
    const watcher = (async () => {
      for (; watching;) {
        const s = await slot(page).catch(() => null);
        if (s?.jackpotWin?.win) effect = s.jackpotWin;
        if (digits(effect?.win) === popAmount) return;
        await sleep(100);
      }
    })();
    const popped = await spinThrough(page, 'jackpot', false);
    const popSession = popped.step?.id ?? null;
    const popBooks = popSession ? await until(() => { const row = sessionOf(popSession); return row?.status === 2 ? row : null; }, 300_000, 1_000) : null;
    const popWon = popBooks?.won ?? 0;
    watching = false;
    await watcher;
    const popWallet = await until(async () => { const s = await slot(page); return digits(s.wallet) === gold() ? s : null; }, 120_000);
    // The wild on all five reels of a free spin is the only way this game pops (HOP-DONG §10), so the key rides on a freeGameResult.
    const popTold = cc30('in', STATE_UPDATED, popFrom).map(stepOf).find((s) => s?.lastEvent?.freeGameResult?.jackpotInfo);
    await page.screenshot({ path: path.join(cfg.artifacts, `cleopatra-${cfg.portal}-jackpot.png`) });
    rec.step('the jackpot an operator ordered: the first free spin showed the wild on all five reels, the pool of the bet level popped on its own free-spin frame, the cutscene showed the amount, the pool is back at exactly its seed and the ledger is up by the whole win',
      Boolean(popTold) && popTold.lastEvent.freeGameResult.jackpotInfo === `${PREFIX}${BET_LEVEL}_GRAND;${popAmount.toFixed(2)}`
      && Boolean(effect) && digits(effect.win) === popAmount
      && popWon >= popAmount && pool(BET_LEVEL, GRAND) === seedOf(BET_LEVEL, GRAND)
      && gold() === popped.before - BET + popWon && Boolean(popWallet),
      { jackpotInfo: popTold?.lastEvent?.freeGameResult?.jackpotInfo ?? null, pop: popAmount, poolBefore,
        books: popBooks, cutscene: effect, pool: pool(BET_LEVEL, GRAND), seed: seedOf(BET_LEVEL, GRAND),
        ledger: gold(), wallet: (popWallet ?? await slot(page)).wallet });

    // 9. The bet history of the spins. 🔴 BEFORE the gamble: the popup asks for from=0&size=6 and never more on its own, so the
    // six sessions this flow has played by now are exactly page one. The rounds below add a session each, and the spins they are
    // hunted with add more, which would push the free game, the board and the pop off the page (they did, 2026-12-28).
    const total = sessionsPlayed();
    const settings = await ev(page, () => window.__slot.settings());
    await page.waitForTimeout(1_500);
    const restFrom = rec.rest.length;
    const openedHistory = await ev(page, () => window.__slot.betHistoryOpen());
    const rows = await until(async () => { const r = await ev(page, () => window.__slot.betRows()); return r.length > 0 ? r : null; }, 30_000);
    const spinsRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpins');
    const freeRow = rows?.find((r) => String(r.id) === String(freeSession));
    const popRow = rows?.find((r) => String(r.id) === String(popSession));
    const bonusRow = rows?.find((r) => String(r.id) === String(bonusSession));
    await page.screenshot({ path: path.join(cfg.artifacts, `cleopatra-${cfg.portal}-history.png`) });
    rec.step('the bet history popup: its rows are the books\' sessions, 243 ways on every spin\'s row, with the free game\'s dot, the bonus board\'s and the pop\'s each on their own row',
      settings === 'pressed' && openedHistory === 'pressed' && Boolean(rows) && spinsRest?.http === 200
      && rows.length === total && rows.every((r) => r.lines === '243')
      && freeRow?.dots.free === true && popRow?.dots.jackpot === true && bonusRow?.dots.bonus === true
      && digits(freeRow.totalBet) === BET && digits(popRow.won) === popWon,
      { rows, total, rest: spinsRest ?? null });
    const pressedDetail = await ev(page, (id) => window.__slot.pressDetail(id), popSession);
    const detail = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      return digits(d?.summary?.totalWin) === popWon ? d : null;
    }, 30_000);
    const summaryRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpinSummary');
    await page.screenshot({ path: path.join(cfg.artifacts, `cleopatra-${cfg.portal}-detail.png`) });
    rec.step('the pop\'s row opened: getHistoryUserSpinSummary answered and the summary says the session, what it won and that the pop is part of it',
      pressedDetail === 'pressed' && detail?.shown === true && String(detail.session) === String(popSession)
      && summaryRest?.http === 200 && digits(detail.summary.totalWin) === popWon
      && digits(detail.summary.kinds?.JACKPOT) === popAmount,
      { pressed: pressedDetail, detail, summary: summaryRest ?? null, won: popWon, pop: popAmount });
    const detailFrom = rec.rest.length;
    const pressedNext = await ev(page, () => window.__slot.detailNext());
    const stepPage = await until(async () => { const d = await ev(page, () => window.__slot.betDetail()); return d?.rows > 0 ? d : null; }, 30_000);
    const detailsRest = rec.rest.find((r, i) => i >= detailFrom && r.path === '/history/getHistoryUserSpinDetails');
    rec.step('the detail\'s next page: getHistoryUserSpinDetails answered and the page of one step is drawn',
      pressedNext === 'pressed' && detailsRest?.http === 200 && Boolean(stepPage),
      { pressed: pressedNext, details: detailsRest ?? null, page: stepPage ?? null });
    const lastClosed = await ev(page, () => window.__slot.detailClose());
    const listClosed = await until(async () => ((await ev(page, () => window.__slot.betHistoryClose())) === 'pressed' ? 'pressed' : null), 15_000, 300);
    const listGone = await until(async () => (await ev(page, () => window.__slot.betRows())).length === 0, 15_000, 300);
    rec.step('the detail and then the history closed by their own buttons: the board again', lastClosed === 'pressed' && listClosed === 'pressed' && listGone === true,
      { detail: lastClosed, list: listClosed, gone: listGone });
    await page.waitForTimeout(1_200);

    // 10. The jackpot history.
    const jackpotFrom = rec.rest.length;
    const settingsAgain = await ev(page, () => window.__slot.settings());
    await page.waitForTimeout(1_200);
    const openedJackpot = await ev(page, () => window.__slot.jackpotHistoryOpen());
    const jackpotHistory = await until(async () => {
      const v = await ev(page, () => window.__slot.jackpotRows());
      return v?.shown && (v.rows.length > 0 || v.labels.length > 0) ? v : null;
    }, 30_000);
    const jackpotRest = rec.rest.find((r, i) => i >= jackpotFrom && r.path === '/jackpothistory/slot');
    await page.screenshot({ path: path.join(cfg.artifacts, `cleopatra-${cfg.portal}-jackpothistory.png`) });
    const shows = JSON.stringify(jackpotHistory?.labels ?? []);
    rec.step('the jackpot history popup: jackpothistory/slot answered, the pop listed with its amount and the player\'s own name, a full page with the crowd\'s pops',
      openedJackpot === 'pressed' && jackpotRest?.http === 200 && jackpotHistory?.empty === false
      // The jackpot history lists the POP, not what the whole session paid.
      && shows.includes(popAmount.toLocaleString('en-US')) && shows.includes(displayName) && jackpotHistory.labels.length >= 6,
      { settings: settingsAgain, opened: openedJackpot, rest: jackpotRest ?? null, history: jackpotHistory, pop: popAmount, displayName });
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.jackpotHistoryClose));
    await page.waitForTimeout(1_200);

    // 11. The gamble. 🔴 A round is a coin toss the server throws with its own RNG and no operator order reaches it (the design
    // §5), so the flow plays rounds until one WINS — the only way to reach "take the win" — gambling the newest win each time and
    // spinning for another when a round loses. Eight tries were not enough: a run on 2026-12-28 lost all eight (one in 256) and
    // the step went red over nothing. Sixteen leave one chance in 65,536, and a won round usually comes on the first or second.
    const gambleBefore = gold();
    const roundsPlayed = [];
    let wonRound = null;
    for (let tries = 0; tries < 16 && !wonRound; tries++) {
      const hand = tries % 2 === 0 ? 1 : 2;
      const round = await gambleRound(page, hand);
      roundsPlayed.push({
        hand, stake: round.stake, sent: round.sent, lit: round.lit, opened: round.opened, pressed: round.pressed,
        books: round.written, gambleSpin: round.told?.lastEvent?.gambleResult?.gambleSpin ?? null,
      });
      if (!round.written) break;
      // A round of this game is a whole session: one step of command 6 at version 1, staking the win and paying 0 or twice it.
      const right = round.written.status === 2 && round.written.version === 1 && round.written.command === 6
        && round.written.contribution === 0 && round.written.argument === hand && round.written.totalBet === round.stake
        && (round.written.won === 0 || round.written.won === 2 * round.stake)
        && Number(round.sent?.totalBet) === round.stake && Number(round.sent?.openCell) === hand
        && gold() === round.before - round.stake + round.written.won;
      if (!right) {
        rec.step('a gamble round moved what it said it moved', false, { round: roundsPlayed[roundsPlayed.length - 1], ledger: gold(), before: round.before });
      }
      if (round.written.won > 0) { wonRound = { ...round, hand }; break; }
      // The round lost, so the gamble is over and the money with it: spin for another win to gamble.
      for (let spin = 0; spin < 20; spin++) {
        const again = await settled(page, await spinThrough(page, `for another win ${tries + 1}.${spin + 1}`, false));
        if ((again.session?.won ?? 0) > 0) break;
      }
    }
    const takeLit = wonRound ? await until(async () => { const s = await slot(page); return s?.gambleTakeReady ? s : null; }, 60_000, 250) : null;
    const takeFrom = rec.cc30.length;
    const sessionsBeforeTake = sessionsPlayed();
    const goldBeforeTake = gold();
    const taken = wonRound ? (takeLit ? await ev(page, () => window.__slot.gambleTake()) : 'the take never lit') : 'no round won';
    const takeSent = wonRound ? await until(() => cc30('out', GAMBLE_REQUEST, takeFrom)[0], 30_000) : null;
    const takeTold = wonRound ? await until(() => cc30('in', STATE_UPDATED, takeFrom).map(stepOf).find((s) => s?.lastEvent?.gambleResult), 30_000) : null;
    await page.waitForTimeout(2_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `cleopatra-${cfg.portal}-gamble.png`), timeout: 15_000 }).catch(() => {});
    rec.step('the gamble: a hand picked stakes the win as a session of its own — one step of command 6 at version 1, nothing into a pool — and a round that won is taken instead of risked again, which moves no money and writes no row',
      roundsPlayed.length > 0 && roundsPlayed.every((r) => r.lit && r.opened === 'pressed' && r.pressed === 'pressed' && r.books)
      && Boolean(wonRound) && taken === 'pressed'
      && Number(takeSent?.data?.totalBet) === 0 && takeTold?.isFinished === true
      && takeTold.lastEvent.gambleResult.gambleSpin === undefined
      && String(takeTold.id) !== String(wonRound.written.publicId)
      && sessionsPlayed() === sessionsBeforeTake && gold() === goldBeforeTake,
      { rounds: roundsPlayed, taken, takeSent: takeSent?.data ?? null,
        takeFrame: takeTold ? { id: takeTold.id, version: takeTold.version, winAmount: takeTold.winAmount ?? null, isFinished: takeTold.isFinished, lastEvent: takeTold.lastEvent } : null,
        wonRoundId: wonRound?.written?.publicId ?? null, sessions: sessionsPlayed(), ledger: gold(), before: gambleBefore });
    const gambleRow = lastRound();

    // 12. The round in the bet history: the newest row of the list, named as a double rather than a spin, and its own card.
    const roundFrom = rec.rest.length;
    const settingsRound = await ev(page, () => window.__slot.settings());
    await page.waitForTimeout(1_500);
    const openedAgain = await ev(page, () => window.__slot.betHistoryOpen());
    const roundRows = await until(async () => {
      const r = await ev(page, () => window.__slot.betRows());
      return r.some((x) => String(x.id) === String(gambleRow?.publicId)) ? r : null;
    }, 30_000);
    const roundRow = roundRows?.find((r) => String(r.id) === String(gambleRow?.publicId)) ?? null;
    const roundRest = rec.rest.find((r, i) => i >= roundFrom && r.path === '/history/getHistoryUserSpins');
    // A round's own row skips the summary: its scroll says "gamble", so the detail asks for page 0 and draws the card
    // (A/T517/BetDetailHistory9988.js:74, :91).
    const pressedRound = roundRow ? await until(async () => {
      const said = await ev(page, (id) => window.__slot.pressDetail(id), gambleRow.publicId);
      return said === 'pressed' ? said : null;
    }, 15_000, 300) ?? 'no row' : 'no row';
    const roundDetail = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      return d?.shown && d.gamble ? d : null;
    }, 30_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `cleopatra-${cfg.portal}-gambledetail.png`) });
    rec.step('a gamble round in the bet history: its row says GameX2 and stakes what the books say, and opening it draws the gamble card, not a summary',
      settingsRound === 'pressed' && openedAgain === 'pressed' && roundRest?.http === 200
      && roundRow?.lines === 'GameX2' && digits(roundRow.totalBet) === gambleRow.totalBet
      && pressedRound === 'pressed' && Boolean(roundDetail)
      && roundDetail.gamble.wonShown === (gambleRow.won > 0)
      && (gambleRow.won === 0 || digits(roundDetail.gamble.won) === gambleRow.won)
      && String(roundDetail.gamble.session ?? '').endsWith(String(gambleRow.publicId).slice(-8)),
      { row: roundRow, rest: roundRest ?? null, pressed: pressedRound, card: roundDetail?.gamble ?? null, round: gambleRow });
    const roundClosed = await ev(page, () => window.__slot.detailClose());
    const roundListClosed = await until(async () => ((await ev(page, () => window.__slot.betHistoryClose())) === 'pressed' ? 'pressed' : null), 15_000, 300);
    rec.step('the round\'s card and the history closed again', roundClosed === 'pressed' && roundListClosed === 'pressed',
      { detail: roundClosed, list: roundListClosed });
    await page.waitForTimeout(1_200);

    // 13. Out to the lobby.
    const left = await ev(page, () => window.__slot.back());
    const lobby = await until(async () => {
      const s = await ev(page, () => window.__slot.state()).catch(() => null);
      const g = await slot(page).catch(() => null);
      return s?.loggedIn && s.lobby && !g ? s : null;
    }, 90_000, 500);
    const ledger = gold();
    const lobbyLabel = await until(async () => {
      const s = await ev(page, () => window.__slot.state()).catch(() => null);
      return s?.labels.some((l) => digits(l) === ledger) ? s : null;
    }, 30_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `cleopatra-${cfg.portal}-lobby.png`) });
    rec.step('out through the back button: the lobby again, its label = the ledger',
      left === 'pressed' && Boolean(lobby) && Boolean(lobbyLabel), { left, labels: lobbyLabel?.labels ?? lobby?.labels ?? null, ledger });

    // 14. The money. A paid spin always stakes the bet; a gamble round stakes the win it was played on, so the two are counted apart.
    const all = books();
    const spun = spins();
    const round = rounds();
    // Every session of the game is a spin or a round and nothing else; a spin always staked the bet, while a round staked a win
    // of its own size, so only the two together answer for the ledger. The count is read again here: the rounds, and the spins they
    // were hunted with, came after the history read its six.
    rec.step('the money: every transaction of the family sums to zero, every paid spin staked the bet, and the ledger = what the player came in with − every total bet + every win',
      unbalanced() === 0 && spun.rows + round.rows === sessionsPlayed() && spun.rows >= total
      && spun.bet === spun.rows * BET && round.rows > 0
      && gold() === startedWith - all.bet + all.won,
      { unbalanced: unbalanced(), sessions: sessionsPlayed(), whenReadHistory: total, startedWith, spins: spun, rounds: round, all, ledger: gold() });
  } finally {
    await browser.close();
  }
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `cleopatra-${cfg.portal}-failed.png`) }).catch(() => {});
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
const seen = pageErrorsSeen();
const lobbySeen = lobbyDefectSeen(seen.pageErrors);
const checks = [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  ['no uncaught error', lobbySeen.pageErrors.length === 0 && rec.thrown.length === 0, [...lobbySeen.pageErrors, ...rec.thrown].slice(0, 5)],
  ['no request to another origin', rec.foreign.length === 0, rec.foreign.slice(0, 5)],
  ['no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5)],
  ['every REST answer HTTP 200', rec.rest.every((r) => r.http === 200), rec.rest.filter((r) => r.http !== 200).slice(0, 5)],
  ['every socket on the site', sockets.every((h) => h === cfg.host), sockets],
  ['every cc30 frame read', rec.decodeErrors.length === 0, rec.decodeErrors.slice(0, 5)],
  ['the client\'s state machine never panicked, never died and never called a frame a mismatch',
    rec.console.every((m) => !DEAD.test(m.text)), rec.console.filter((m) => DEAD.test(m.text)).slice(0, 5)],
  ['every state-updated bumped its play session\'s version by exactly one', versionLadder().length === 0, versionLadder().slice(0, 5)],
  // 🔴 The whole run, not one step: this game never sends a respin request, whatever it is playing.
  ['the client never asked for a respin: the bonus board\'s every turn went out as a mini game request',
    cc30('out', RESPIN_REQUEST).length === 0, cc30('out', RESPIN_REQUEST).slice(0, 3)],
  // The count is half the check: a sweep that never reached a cell — a class renamed, a table that stayed shut — would come back
  // just as clean as a board with nothing wrong on it. One open table is five reels of three.
  ['the bundle had a picture for every symbol the board asked for, every time the screen was read',
    rec.cellsSeen >= 15 && rec.blankCells.length === 0, { cellsSeen: rec.cellsSeen, withoutAPicture: rec.blankCells.slice(0, 8) }],
];
if (seen.logDeviceTable) checks.push(['the build of the LD1 excuse serves the table reviewed', seen.logDeviceTable.same, seen.logDeviceTable]);
if (lobbySeen.lobbyJackpotTable) checks.push(['the build of the JP1 excuse serves the table reviewed', lobbySeen.lobbyJackpotTable.same, lobbySeen.lobbyJackpotTable]);
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, cc30: messages, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-cleopatra-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  cc30: messages,
  lobbyJackpotFrames: frames.filter((f) => f.cmd === 10_000).map((f) => ({ atMs: f.atMs, socket: f.socket, direction: f.direction, JsKt: f.body?.JsKt ?? null, gids: [...new Set((f.body?.Js ?? []).map((row) => row.gid))] })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-cleopatra-flow`);
process.exit(ok ? 0 : 1);
