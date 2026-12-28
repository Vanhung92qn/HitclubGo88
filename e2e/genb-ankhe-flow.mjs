#!/usr/bin/env node
// Ăn Khế Trả Vàng (the lobby's tile kts_9998, the game 624 in the books; docs/cong/go88/HOP-DONG-AN-KHE-TRA-VANG.md) through a gen B
// portal's client: the patched web build, on the site e2e/genb-local.mjs makes (phase ankhe-flow), in a phone's Chromium held
// landscape, driven through the client's own components, as e2e/genb-witcher-flow.mjs drives The Witcher. The second Ktek slot and the
// second of variant A, but the first with a pool for EVERY bet level, a free game the player chooses a bird for, and a mini game the
// player opens coin by coin — so this phase is what proves those three against a real browser.
//   1. 624's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer
//      read from the test database); the lobby's balance = the ledger's
//   2. the lobby's keyed jackpot frame (10000, JsKt — SlotFrames.LobbyKeyedJackpots): kts_9998 carries THREE keys, the GRAND of bet
//      levels 2, 3 and 5 (AKTV_JP_4_GRAND, AKTV_JP_20_GRAND, AKTV_JP_400_GRAND), each = the ledger's pool of that level
//      (HOP-DONG-AN-KHE-TRA-VANG.md §7.1)
//   3. the tile kts_9998: the bundle ktek_slot_9998 and its scene g9998b; the cc30 socket on the site (socket.io 2, /socket.io/), the
//      join answered with mBet = the ladder and metaDataUser.currentWalletAmount = the ledger; its jackpot object carries ALL TWENTY
//      pools, keyed by the spin's coin and not by its bet level; the jackpot channel's jud; the client keeps those twenty keys with
//      AKTV_JP_ cut off, and its four labels show the four pools of the bet on screen (T523/Jackpot9998b.js:60-93)
//   4. a paid spin that pays nothing, as an operator orders it: client-normal-spin-request {betId:"10"} answered by state-updated, the
//      session in the books, the ledger = before − 250, the wallet label = the ledger
//   5. two spins the server draws by itself: two more sessions, the ledger = the books
//   6. the free game, ordered: the spin opens it with its three birds, the red one pressed
//      (client-free-spin-option-request {option:3}) answers with 12 spins and a multiplier of 6 to 8, the client plays the twelve by
//      itself (client-free-spin-request × 12, retriggers on top), the total-win panel shows what it paid, the session is finished in
//      the books and the ledger = before − 250 + what it won
//   7. the mini game with a jackpot, ordered: the spin opens it, the coins are pressed one at a time
//      (client-mini-game-request {openCell:n}) until the GRAND comes out, the pop's own cutscene shows the amount, the pool is back at
//      exactly its seed, and the ledger is up by the whole win
//   8. the bet history popup (history/getHistoryUserSpins): its rows are the books' sessions, 243 ways on each, the free game's row
//      carrying its own dot and the pop's row the jackpot one; the newest row's detail pressed
//      (history/getHistoryUserSpinSummary + …Details), the picture summary shown with the bird's own line
//   9. the jackpot history popup (jackpothistory/slot): the pop's row, its amount
//  10. out through the back button: the lobby again, the balance label = the ledger
//  11. the money: every transaction of the family (reference kind 25) sums to zero, and the ledger = the grant − every total bet + every win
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
  console.error('genb-ankhe-flow.mjs is run by e2e/genb-local.mjs');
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
const GAME = 624;
const TILE = 'kts_9998';
const SERVICE = '9998';
const BET_LEVEL = 1; // the bet the scene opens at (Config9998b.js:105 DEFAULT_BET 250)
const BET = 250;
const COIN = 10; // a spin costs 25 coins, and the client is told the coin (SlotGameWriter9998b.js:40 shows 25 × betDenom)
const BET_ID = '10'; // the bet level's key and the extra level's, as the wire carries them (CoinBet.Id)
const LADDER = '1;250,2;1000,3;5000,4;25000,5;100000';
// 🔴 A pool's key names the spin's COIN, not its bet level (T523/Jackpot9998b.js:16-24): totalBet / PAY_LINE_LENGTH, 250.
const POOL_KEY = [1, 4, 20, 100, 400];
const TIERS = { 1: 'MINI', 2: 'MINOR', 3: 'MAJOR', 4: 'GRAND' };
const GRAND = 4;
// The bet levels whose GRAND the lobby's jackpot table shows for this tile (HOP-DONG-AN-KHE-TRA-VANG.md §7.1).
const LOBBY_LEVELS = [2, 3, 5];
const BIRD = 3; // the red one: twelve free spins at a multiplier of 6 to 8 (AnKheTraVangFreeOptions)
const BIRD_SPINS = 12;
const BIRD_MULTIPLIERS = [6, 7, 8];
// The mini game's board (AnKheTraVangMiniGame): twelve coins, three of each jackpot, so three of one wins it.
const AnKheCoins = 12;
const AnKheForJackpot = 3;
const JACKPOT_CHANNEL = `presence-${SERVICE}-jackpot`;
const JACKPOT_NAMESPACE = `/p-${SERVICE}-jackpot`;
// game.cc30_slot_force kinds (Games.Slots.AnKheTraVang.AnKheTraVangOrders).
const ORDER = { jackpot: 1, freeGame: 2, miniGame: 3, nothing: 4 };
// The wire's own names, variant A: long (HOP-DONG-AN-KHE-TRA-VANG.md §3).
const JOIN_REQUEST = 'client-join-game-request';
const SPIN_REQUEST = 'client-normal-spin-request';
const OPTION_REQUEST = 'client-free-spin-option-request';
const FREE_REQUEST = 'client-free-spin-request';
const MINI_REQUEST = 'client-mini-game-request';
const JOIN_RESULT = 'client-join-game-result';
const STATE_UPDATED = 'state-updated';
const JACKPOT_UPDATED = 'jud';
// The four keys of a join result that are the dialect's own (Cc30SlotGame.JoinAsync): every other key is the resume, under the
// user's own id.
const DIALECT = new Set(['commandId', 'extendData', 'jackpot', 'groupChannelName']);
// What the client's state machine writes with cc.log alone when it gives up on the wire (T321/gameStateSlot.js:849, 868, 890, 902,
// 1273). A client in DIE mode has unregistered the game and will never ask for anything again.
const DEAD = /\bPANIC MODE\b|\bDIE MODE\b|Mismatch/;
// The four REST routes of the cc30 slot family, as the door passes them (HOP-DONG-AN-KHE-TRA-VANG.md §6).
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
// What a pool of a (bet level, tier) holds as a player is shown it — its Cc30SlotJackpot account (kind 67, owned by the pool), its seed
// at the least: Cc30SlotPoolReader reads it the same way.
const pool = (betLevel, tier) => Number(query(
  `SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.cc30_slot_pool AS p
     LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
    WHERE p.game_id = ${GAME} AND p.bet_level = ${betLevel} AND p.tier = ${tier}`));
const seedOf = (betLevel, tier) => Number(query(`SELECT seed FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel} AND tier = ${tier}`));
const contributionBp = (betLevel, tier) => Number(query(`SELECT contribution_bp FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel} AND tier = ${tier}`));
const poolCount = () => Number(query(`SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = ${GAME}`));
// Every pool of the game as the wire keys it: AKTV_JP_<coin>_<TIER> -> what it holds.
const poolsByKey = () => Object.fromEntries(
  query(`SELECT p.bet_level || ':' || p.tier || ':' || greatest(coalesce(a.balance, 0), p.seed)
           FROM game.cc30_slot_pool AS p LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
          WHERE p.game_id = ${GAME} ORDER BY p.bet_level, p.tier`)
    .split('\n').filter(Boolean)
    .map((row) => { const [level, tier, held] = row.split(':').map(Number); return [`AKTV_JP_${POOL_KEY[level - 1]}_${TIERS[tier]}`, held]; }));
// The session the client is playing, as the books hold it.
const sessionOf = (publicId) => {
  const row = query(`SELECT id, total_bet, won, status, version, coalesce(next_command::text, '') FROM game.cc30_slot_session WHERE public_id = '${publicId}'`);
  if (!row) return null;
  const [id, totalBet, won, status, version, next] = row.split('|');
  return { id: Number(id), totalBet: Number(totalBet), won: Number(won), status: Number(status), version: Number(version), next };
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
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e-ankhe')`);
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
// The wallet label is not the number: the client shortens it (utils.formatWalletMoney), so a wallet label is read against the label the
// client would write. The bet and jackpot labels are formatMoney's, with the digits all there. See genb-witcher-flow.mjs.
const WALLET_UNITS = [[1e18, 'E'], [1e15, 'P'], [1e12, 'T'], [1e9, 'B'], [1e6, 'M'], [1e3, 'K'], [1, '']];
const walletLabel = (amount) => {
  const [value, symbol] = WALLET_UNITS.find(([v]) => amount >= v) ?? WALLET_UNITS[WALLET_UNITS.length - 1];
  return String(amount / value).match(/^-?\d+(?:.\d{0,2})?/)[0].replace(/\.0+$|(\.[0-9]*[1-9])0+$/, '$1') + symbol;
};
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
  // The scene's own node paths (g9998bL.fire of both clients, byte for byte the same — only the .meta files differ between the two
  // projects): what a player reads and what a player presses.
  const AT = {
    wallet: 'Canvas/g9998/GUI/WalletPrefab/RealWalletAmount',
    win: 'Canvas/g9998/GUI/WinAmountPrefab/Label',
    bet: 'Canvas/g9998/GUI/BetPrefab/Label',
    jackpotMini: 'Canvas/g9998/GUI/JackpotPrefab/bg_mini/Jackpot1',
    jackpotMinor: 'Canvas/g9998/GUI/JackpotPrefab/bg_minor/Jackpot2',
    jackpotMajor: 'Canvas/g9998/GUI/JackpotPrefab/bg_major/Jackpot3',
    jackpotGrand: 'Canvas/g9998/GUI/JackpotPrefab/bg_grand/Jackpot4',
    spin: 'Canvas/g9998/MainGamePrefab/SlotButtonPrefab/SpinBtn',
    freeOption: 'Canvas/g9998/Cutscene/FreeSpinOption',
    freeSpinsLeft: 'Canvas/g9998/FreeGamePrefab/SpinTimesPrefab/TotalFreeSpin',
    totalWin: 'Canvas/g9998/Cutscene/TotalWinPanel',
    totalWinAmount: 'Canvas/g9998/Cutscene/TotalWinPanel/Body/WinAmount',
    totalWinSpins: 'Canvas/g9998/Cutscene/TotalWinPanel/Body/TotalSpinAmount',
    jackpotWin: 'Canvas/g9998/Cutscene/JackpotWin',
    jackpotWinValue: 'Canvas/g9998/Cutscene/JackpotWin/WinInfor/WinAmount/WinValue',
    winEffect: 'Canvas/g9998/Cutscene/WinEffect',
    winEffectWin: 'Canvas/g9998/Cutscene/WinEffect/WinInfor/WinAmount/Label',
    miniTable: 'Canvas/g9998/BonusGamePrefab/TableMiniGame',
    settings: 'Canvas/g9998/GUI/SettingPrefab/Button',
    settingPanel: 'Canvas/g9998/Cutscene/Setting/Panel',
    betHistoryBtn: 'Canvas/g9998/Cutscene/Setting/Panel/Layout/btnBetHistory',
    jackpotHistoryBtn: 'Canvas/g9998/Cutscene/Setting/Panel/Layout/btnJackpotHistory',
    jackpotHistory: 'Canvas/g9998/Cutscene/JackpotHistory',
    jackpotHistoryClose: 'Canvas/g9998/Cutscene/JackpotHistory/Panel/ControlPanel/Close',
    back: 'Canvas/g9998/GUI/BackToLobbyPrefab/Button',
    toast: 'Canvas/g9998/toast/stateText',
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
    // 🔴 Every cell of an open table, as the player sees it. This bundle keys its symbol pictures by the sprite frame's
    // NAME, and a name the dictionary misses leaves the cell at opacity 0 holding its old node.symbol (patch AK1): the board goes
    // half empty, the Scatter never reaches the payline table, and the free game's retrigger coins are never made. symbolName is
    // the name the client ASKED for, node.symbol the one it got, so the two together say which cell lost its picture and to what.
    cells() {
      return this.all('SlotTablePayline9998b').filter((t) => t.isValid && t.node.activeInHierarchy)
        .flatMap((t) => (t.node.reels || []).flatMap((reel, col) => (reel.showSymbols || []).map((node, row) => {
          const sym = node.getComponent('SlotSymbol9998b') || node.getComponent('SlotSymbol');
          const face = sym && sym.staticSymbol ? sym.staticSymbol : null;
          const sprite = face ? face.getComponent(cc.Sprite) : null;
          const asked = sym ? sym.symbolName ?? null : null;
          return {
            where: `${t.isFreeMode ? 'free' : 'main'} ${col},${row}`, asked, symbol: node.symbol ?? null,
            opacity: face ? face.opacity : null,
            frame: sprite && sprite.spriteFrame ? sprite.spriteFrame.name || '<unnamed>' : null,
            // The one reading that holds at any moment of a spin. symbolName is always the argument of the last changeToSymbol
            // call — changeToBlurSymbol never sets it — so assets[symbolName] missing means exactly that that call drew nothing
            // and dropped the opacity instead. The frame says nothing (the old one stays), and neither does asked against got
            // (changeToBlurSymbol moves node.symbol on its own while the reels turn). Not blurAssets: changeToSymbol never
            // looks there, so a name the blur dictionary happens to carry is still a cell with no picture.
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
    // What cc.Button does when a tap ends on it: its prefab's clickEvents, then 'click' on its node (which is what the free game's
    // three birds listen for — FreeSpinOptionCutscene9998b.enter binds options[i].on("click")).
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
    // The button at a path, or the first one under it: the settings panel's two history rows carry theirs on a child.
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
    // ---- Ăn Khế Trả Vàng's scene: its own director (T523/Director9998b.js) and the store the server's session lands in
    // (T523/DataStore9998b.js:22 — node.gSlotDataStore.playSession is the state-updated body itself, replaced whole each frame).
    director() { return this.live('Director9998b'); },
    ankhe() {
      const d = this.director();
      if (!d) return null;
      const store = d.node.gSlotDataStore || {};
      const session = store.playSession || {};
      const bet = store.slotBetDataStore && store.slotBetDataStore.data ? store.slotBetDataStore.data : {};
      const jp = this.live('Jackpot9998b');
      const spin = this.nodeAt(AT.spin);
      const spinButton = spin && spin.getComponent(cc.Button);
      const last = session.lastEvent || {};
      return {
        board: (() => { const all = this.cells(); return { seen: all.length, wrong: all.filter((c) => c.missing) }; })(),
        trialMode: Boolean(d.trialMode), mode: store.currentGameMode || null,
        wallet: this.labelAt(AT.wallet), win: this.labelAt(AT.win), betLabel: this.labelAt(AT.bet),
        jackpotLabels: {
          MINI: this.labelAt(AT.jackpotMini), MINOR: this.labelAt(AT.jackpotMinor),
          MAJOR: this.labelAt(AT.jackpotMajor), GRAND: this.labelAt(AT.jackpotGrand),
        },
        currentBetData: bet.currentBetData ?? null, steps: bet.steps ?? null,
        jackpotKeys: jp && jp.jackpotData ? Object.keys(jp.jackpotData).sort() : null,
        jackpotData: jp && jp.jackpotData ? { ...jp.jackpotData } : null,
        spinnable: Boolean(spinButton && spinButton.interactable && this.seen(spin)),
        sessionId: session.id ?? null, version: session.version ?? null, betDenom: session.betDenom ?? null,
        isFinished: session.isFinished ?? null, isTrialMode: session.isTrialMode ?? null,
        winAmount: session.winAmount ?? null,
        freeSpinOption: session.freeSpinOption ?? null, sfo: session.sfo ?? null,
        freeSpinCount: session.freeSpinCount ?? null, freeSpinRemain: session.freeSpinRemain ?? null,
        miniGameCount: session.miniGameCount ?? null, miniGameRemain: session.miniGameRemain ?? null,
        miniGameMatrix: session.miniGameMatrix ?? null,
        lastEvent: Object.keys(last).sort(),
        freeSpinOptionResult: last.freeSpinOptionResult ?? null,
        miniGameResult: last.miniGameResult ?? null,
        optionShown: this.shownAt(AT.freeOption),
        totalWinPanel: this.shownAt(AT.totalWin)
          ? { win: this.labelAt(AT.totalWinAmount), spins: this.labelAt(AT.totalWinSpins) } : null,
        jackpotWin: this.shownAt(AT.jackpotWin) ? { win: this.labelAt(AT.jackpotWinValue) } : null,
        winEffect: this.shownAt(AT.winEffect) ? { win: this.labelAt(AT.winEffectWin) } : null,
        freeLeft: this.labelAt(AT.freeSpinsLeft),
        toast: this.labelAt(AT.toast),
        // The scatter coins of a retrigger (T528/SlotTablePayline9998b.animScatter → enableCoinAnimations): the callback that lets the
        // script go on only fires from the LAST child of scatterPayline, so a board with none leaves the game standing.
        tables: this.all('SlotTablePayline9998b').filter((t) => t.isValid).map((t) => ({
          on: t.node.activeInHierarchy,
          coins: t.scatterPayline ? t.scatterPayline.children.length : null,
          coinsOn: t.scatterPayline ? t.scatterPayline.activeInHierarchy : null,
          held: (t.scatterHolderNode || []).length,
          reels: (t.paylinesMatrix || []).length,
          scatters: (t.paylinesMatrix || []).reduce((n, r) => n + (r || []).filter((c) => c && c.symbol && c.symbol.symbol === 'A').length, 0),
          free: Boolean(t.isFreeMode), mode: t.node.mode ?? null, where: this.pathOf(t.node),
          shown: (t.node.reels || []).map((r) => (r.showSymbols || []).map((x) => x.symbol).join('')),
          lines: (t.paylinesMatrix || []).map((r) => (r || []).map((c) => (c && c.symbol ? c.symbol.symbol : '?')).join('')),
        })),
        // Where each director's script stands (BaseSlotGameDirector9998b.executeNextScript keeps lastCommand and shifts script):
        // a command that never calls executeNextScript leaves the game standing there, and this is what names it.
        directors: ['Director9998b', 'SlotGameDirector9998b', 'FreeGameDirector9998b', 'MiniGameDirector9998b']
          .flatMap((n) => this.all(n).filter((c) => c.isValid && c.enabledInHierarchy)
            .map((c) => ({ of: n, last: c.lastCommand ?? null, left: (c.script || []).map((x) => x.command) }))),
      };
    },
    // What the free game's reels show right now, reel by reel (T331/SlotTablePaylinev2 builds its payline grid from these, and
    // animScatter looks for the Scatter in it): the cheapest way to see whether the reels have landed on the grid just sent.
    grids() {
      return this.all('SlotTablePayline9998b').filter((t) => t.isValid && t.node.activeInHierarchy)
        .map((t) => ({ free: Boolean(t.isFreeMode), shown: (t.node.reels || []).map((r) => (r.showSymbols || []).map((x) => x.symbol).join(',')) }));
    },
    spin() { return this.pressAt(AT.spin); },
    // The bird, 1 white · 2 yellow · 3 red (Config9998b.js:95-99 FREE_OPTIONS): its own node, which the cutscene listens on.
    pressBird(option) { return this.pressAt(`${AT.freeOption}/Content/Container/ButtonOption${option}`); },
    // The coins of the mini game: the twelve the table made (T527/TableMiniGame9998b.js:16-28), each opened by its own tap
    // (ItemMiniGame9998b.onClicked, which asks the director and only then turns itself over).
    coins() {
      return this.all('ItemMiniGame9998b').filter((c) => c.isValid && this.seen(c.node))
        .map((c) => ({ index: c.index ?? null, opened: Boolean(c.isOpened), value: c.itemValue ?? null }));
    },
    pressCoin() {
      const shut = this.all('ItemMiniGame9998b').filter((c) => c.isValid && this.seen(c.node) && !c.isOpened);
      if (shut.length === 0) return { pressed: false, why: 'every coin is open' };
      const coin = shut[0];
      coin.onClicked();
      return { pressed: true, index: coin.index ?? null };
    },
    // ---- the two history popups. Both are rows of the settings panel (g9998bL.fire: Setting/Panel/Layout).
    settings() { return this.pressAt(AT.settings); },
    betHistoryOpen() { return this.pressUnder(AT.betHistoryBtn); },
    jackpotHistoryOpen() { return this.pressUnder(AT.jackpotHistoryBtn); },
    betRows() {
      return this.all('BetCellHistory9998b').filter((c) => c.isValid && this.seen(c.node)).map((c) => ({
        id: c.playSessionId ?? null,
        session: c.session ? c.session.getComponent(cc.Label).string : null,
        time: c.time ? c.time.getComponent(cc.Label).string : null,
        totalBet: c.totalbet ? c.totalbet.getComponent(cc.Label).string : null,
        won: c.winAmount ? c.winAmount.getComponent(cc.Label).string : null,
        lines: c.betLines ? c.betLines.getComponent(cc.Label).string : null,
        // This version lights two dots only: the free game's and the pop's (BetCellHistory9998b.updateData reads
        // totalJpWinAmount and freeGameTotal, and leaves dotNormal and dotBonus off whatever the session was).
        dots: {
          normal: Boolean(c.dotNormal && c.dotNormal.active), free: Boolean(c.dotFree && c.dotFree.active),
          jackpot: Boolean(c.dotJackpot && c.dotJackpot.active), bonus: Boolean(c.dotBonus && c.dotBonus.active),
        },
        detailButton: Boolean(c.detailBtn && c.detailBtn.activeInHierarchy),
      }));
    },
    pressDetail(id) {
      const cell = this.all('BetCellHistory9998b').find((c) => c.isValid && this.seen(c.node) && String(c.playSessionId) === String(id));
      if (!cell) return 'no row';
      const b = cell.detailBtn && cell.detailBtn.getComponent(cc.Button);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no detail button';
    },
    betDetail() {
      const v = this.live('BetDetailHistory9998b');
      if (!v || !this.seen(v.node)) return null;
      // A row opens on its SUMMARY page, and this version's summary is the picture one (SlotHistorySummaryImages9998 over
      // T328/SlotHistorySummaryImagesv2:44-70): "#" + the last eight of the session, what it won, and a line for each kind the
      // session has — NORMAL, the bird's own FREE_1, FREE_2 or FREE_3, and JACKPOT.
      const sum = this.live('SlotHistorySummaryImages9998');
      const said = (label) => (label && label.node && label.node.activeInHierarchy ? label.string : null);
      const kinds = sum ? Object.fromEntries(sum.content.children.filter((n) => n.active).map((n) => {
        const item = n.getComponent('ItemWinHistory');
        return [n.typeWin ?? (item ? item.typeWin : '?'), item && item.valueWin ? item.valueWin.getComponent(cc.Label).string : null];
      })) : null;
      return {
        shown: true, session: v.sessionId ?? null, title: v.title ? v.title.string : null,
        summary: sum ? { session: said(sum.sessionLabel), totalWin: said(sum.totalWinLabel), kinds } : null,
        totalWin: v.labelTotalWin ? v.labelTotalWin.string : null,
        page: v.currentPage ?? null,
        rows: v.table && v.table.node && v.table.node.active ? v.table.node.children.filter((n) => n.active).length : 0,
      };
    },
    detailNext() {
      const v = this.live('BetDetailHistory9998b');
      const b = v && v.nextBtn ? v.nextBtn.getComponent(cc.Button) : null;
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no next button';
    },
    detailClose() {
      const v = this.live('BetDetailHistory9998b');
      const b = v && v.closeButton ? v.closeButton.getComponent(cc.Button) : null;
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no close button';
    },
    betHistoryClose() {
      const v = this.live('BetHistory9998b');
      const b = v && v.closeButton ? v.closeButton.getComponent(cc.Button) : null;
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no close button';
    },
    jackpotRows() {
      const v = this.live('JackpotHistory9998b') || this.live('JackpotHistory');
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
  // The client's own console: the command manager writes its refusals there (COMMAND_FAILED_DUPLICATE and the like) rather than
  // throwing, so without this a client that quietly stops asking leaves nothing behind to read.
  // Its state machine says the same with cc.log alone, which is neither an error nor a warning: keep those lines too (DEAD).
  page.on('console', (m) => {
    const text = m.text().slice(0, 400);
    if (m.type() !== 'error' && m.type() !== 'warning' && !DEAD.test(text)) return;
    rec.console.push({ atMs: rec.now(), type: m.type(), text });
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}
const cc30 = (direction, ev, from = 0) => rec.cc30.filter((m, i) => i >= from && m.direction === direction && m.ev === ev);
// The commands the page sent, each counted once: an answer slower than about two seconds makes the client send the same command again
// under the same commandId, and the server answers it from the step it already wrote.
const commandsSent = (request, from) => new Set(cc30('out', request, from).map((m) => m.data?.commandId)).size;
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const slot = async (page) => {
  const screen = await ev(page, () => window.__slot.ankhe());
  // 🔴 Every screen read sweeps the board: when the bundle's dictionary has no picture under the name a cell was asked to
  // show, the cell is drawn at opacity 0 and keeps its old symbol (patch AK1). One such cell at ANY moment of the run is a
  // defect, whether or not a step happened to be looking at it. Opacity on its own proves nothing — a win animation hides the
  // static sprite on purpose — so the sweep asks the dictionary, not the pixel.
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
// when it does not (T321/gameStateSlot.js:859-872) — a game that never asks again, with the reels left standing on a random grid
// (T329/SlotGameDirector.forceStopSpinning → T331/SlotTablev2.stopReeWithRandomMatrix). A rejoin leaves no gap: the resume frame
// carries the version the last step had, and the step after it is one past that.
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
  // domcontentloaded, not load: the page keeps asking for the game's own assets long after the document is up, and a reload while a
  // game is open never reaches load inside goto's own 30 s (the step that comes back in mid pick timed out on it).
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

// The page loaded again. The client signs itself in with the session it stored (GET /api/user/verify) and shows no login popup; one
// whose stored session is gone asks again. Either way the player ends in the lobby, on the ledger's balance.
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

// The keyed jackpot frame the lobby is told (10000 with JsKt): what the tile kts_9998 shows, read from the wire itself.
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

// The tile pressed from the lobby: the bundle, the scene, the join sent and the join answered. The scene stands before the join is
// answered, with Config9998b's own bet steps (keyed 1, 3, 5, 7, 9 off BET_IDS) and an empty wallet: wait for the ladder the SERVER
// sent, whose key "2" Config has none of, or the whole screen is read half-built.
async function enterTile(page) {
  const from = rec.cc30.length;
  const tile = await until(() => ev(page, (id) => { const o = window.__slot.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 30_000, 1_000);
  const shown = await until(async () => {
    const s = await slot(page).catch(() => null);
    return s?.steps && s.steps['2'] === 1_000 ? s : null;
  }, 180_000, 500);
  const joinSent = await until(() => cc30('out', JOIN_REQUEST, from)[0], 30_000);
  const joined = await until(() => cc30('in', JOIN_RESULT, from)[0], 30_000);
  // The join's own frame is never nested — the dialect nests state-updated alone (Cc30SlotGame.JoinAsync).
  return { from, tile, shown, joinSent, join: joined?.data ?? null };
}

// The grid a frame carries, reel by reel, as the client's reels hold it: the wire is row-major (T249/utils.js:533-542 reads the
// cell (reel, row) out of t[reel + 5 * row]), and a reel's showSymbols run top row first.
const gridOf = (matrix) => (Array.isArray(matrix) && matrix.length === 15
  ? Array.from({ length: 5 }, (_, reel) => [matrix[reel], matrix[reel + 5], matrix[reel + 10]].join(','))
  : null);

// A paid spin through the spin button: its request, the step it is answered with, and what the books hold of the session.
async function spinThrough(page, label, watchReels = true) {
  const ready = await until(async () => { const s = await slot(page); return s?.spinnable ? s : null; }, 60_000);
  const from = rec.cc30.length;
  const before = gold();
  const spunAt = await ev(page, () => Date.now());
  const pressed = await ev(page, () => window.__slot.spin());
  const sent = await until(() => cc30('out', SPIN_REQUEST, from)[0], 15_000);
  const told = await until(() => cc30('in', STATE_UPDATED, from)[0], 20_000);
  const step = stepOf(told);
  const session = step?.id ? sessionOf(step.id) : null;
  // 🔴 Does the board show what the server sent? Two reads, both cheap, both invisible to every other step: the reels must
  // land on the grid the frame carries, and every cell of the open table must have a picture. A client that draws its own grid, or
  // draws nothing at all, passes every frame and ledger check there is — nothing else in this flow looks at a symbol.
  const want = watchReels ? gridOf(step?.lastEvent?.normalSpinResult?.matrix) : null;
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

// The coins the server has answered since <from>, oldest first.
const miniResults = (from) => {
  const byVersion = new Map();
  for (const step of cc30('in', STATE_UPDATED, from).map(stepOf)) if (step?.lastEvent?.miniGameResult) byVersion.set(step.version, step.lastEvent.miniGameResult);
  return [...byVersion.values()];
};

// 🔴 Back in with the board half open. The client reads t.lastEvent and then miniGameResult / freeSpinResult / normalSpinResult
// (T523/DataStore9998b.js:19-46): a resume frame carrying none of the three throws on undefined.type and the scene dies on the way
// back in. The board itself is rebuilt from miniGameRemain and miniGameMatrix (T526/SlotGameWriter9998b.js:117-130).
// 🔴 The page comes here FROZEN (step 7 pauses it as the tap goes out): the client opens the next coin by itself when an auto spin
// brought the board, and one opened between this reading and the reload puts the join a coin ahead of what is asked of it.
async function rejoinMidPick(page, publicId, opened) {
  const row = sessionOf(publicId);
  const board = Array.from({ length: AnKheCoins }, (_, at) => (at < opened.length ? opened[at].symbolMini : 0));
  await comeBack(page, ' (back in with the board half open)');
  const back = await enterTile(page);
  const resume = resumeOf(back.join);
  const frame = resume?.frame ?? null;
  const alive = await until(async () => { const s = await slot(page); return s?.miniGameRemain === 1 ? s : null; }, 60_000, 250);
  // The board comes on once the intro has gone, a moment after the state says a mini game is owed.
  const coins = await until(async () => {
    const seen = await ev(page, () => window.__slot.coins()).catch(() => []);
    return seen.length === AnKheCoins ? seen : null;
  }, 30_000, 200) ?? [];
  rec.step('back in while the mini game still has coins shut: the join carried the session under the player\'s own id, its lastEvent the coin opened last, and the board came back with the coins already opened and the rest still shut',
    Boolean(back.tile) && Boolean(back.joinSent) && Boolean(frame)
    && String(frame.id) === String(publicId) && frame.isFinished === false
    && frame.miniGameRemain === 1 && frame.miniGameCount === 1
    && JSON.stringify(frame.miniGameMatrix) === JSON.stringify(board)
    && frame.lastEvent?.miniGameResult?.symbolMini === opened[opened.length - 1].symbolMini
    && Boolean(alive) && JSON.stringify(alive.miniGameMatrix) === JSON.stringify(board)
    && coins.filter((c) => c.opened).length === opened.length && coins.some((c) => !c.opened),
    { userId: resume?.userId ?? null, resume: frame, want: board, row,
      screen: alive ? { miniGameRemain: alive.miniGameRemain, miniGameMatrix: alive.miniGameMatrix, lastEvent: alive.lastEvent } : null,
      coins });
  return true;
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-ankhe', '--note', 'genb-ankhe-flow']);
  const pools = poolsByKey();
  const seededGrand = pool(BET_LEVEL, GRAND);
  // Twenty pools, four tiers at each of five bet levels (V1025), every one at its seed before a spin is played.
  const atSeed = Object.entries(pools).length === 20 && poolCount() === 20;
  rec.step('624\'s switch opened on this run\'s database, its twenty pools seeded (V1025)',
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
    // 1. What the player came in with: the ledger before a single spin, which step 11 reads the whole run against.
    const startedWith = await logIn(page);

    // 2. The lobby's keyed jackpots: the three keys of the tile, one for each bet level its jackpot table has a tab for.
    const keyed = await until(() => keyedJackpots(), 30_000, 500);
    const wantKeyed = Object.fromEntries(LOBBY_LEVELS.map((level) => [`AKTV_JP_${POOL_KEY[level - 1]}_GRAND`, pool(level, GRAND)]));
    const toldKeyed = keyed?.tiles?.[TILE] ?? null;
    rec.step(`the lobby's keyed jackpot frame (10000, JsKt): ${TILE} carries the GRAND of bet levels ${LOBBY_LEVELS.join(', ')} and nothing else`,
      Boolean(toldKeyed) && JSON.stringify(toldKeyed) === JSON.stringify(wantKeyed),
      { told: toldKeyed, want: wantKeyed, tiles: keyed?.tiles ? Object.keys(keyed.tiles) : null });

    // 3. The tile: the bundle, the scene, the cc30 socket, the join and the jackpot channel.
    const { from, tile, shown, joinSent, join } = await enterTile(page);
    const jackpotTold = await until(() => rec.cc30.find((m, i) => i >= from && m.direction === 'in' && m.ev === JACKPOT_UPDATED), 30_000);
    const socket = rec.sockets.find((s) => s.path === '/socket.io/');
    await page.screenshot({ path: path.join(cfg.artifacts, `ankhe-${cfg.portal}-open.png`) });
    rec.step(`the tile ${TILE}: the scene g9998 on the cc30 socket of the site; the join answered with mBet = the ladder, the wallet the ledger holds and ALL TWENTY pools`,
      Boolean(tile) && Boolean(shown) && socket?.host === cfg.host && Boolean(joinSent)
      && join?.extendData?.mBet === LADDER && join?.extendData?.metaDataUser?.currentWalletAmount === gold()
      && join?.groupChannelName === JACKPOT_CHANNEL && shown.trialMode === false && shown.spinnable === true
      && JSON.stringify(join?.jackpot ?? null) === JSON.stringify(poolsByKey())
      // The ladder is the server's: the client keeps the levels 1..5 it was told, not Config9998b's 10-30-50-70-90.
      && JSON.stringify(shown.steps) === JSON.stringify({ 1: 250, 2: 1_000, 3: 5_000, 4: 25_000, 5: 100_000 }),
      { tile, socket: socket ?? null, sent: joinSent?.data ?? null, join, screen: shown, pools: poolsByKey() });
    // The client keeps every pool by the name left once AKTV_JP_ is cut off (T322/Jackpot.js:77), and shows the four of the bet on
    // screen: its key is the spin's coin, "1" at a 250 bet (T523/Jackpot9998b.js:60-93).
    const wantKeys = Object.keys(poolsByKey()).map((key) => key.replace('AKTV_JP_', '')).sort();
    const labelled = await until(async () => {
      const s = await slot(page);
      return s && TIERS[GRAND] && digits(s.jackpotLabels.GRAND) === pool(BET_LEVEL, GRAND) ? s : null;
    }, 30_000);
    const screen = labelled ?? await slot(page);
    const labelsAre = Object.entries(TIERS).every(([tier, name]) => digits(screen.jackpotLabels[name]) === pool(BET_LEVEL, Number(tier)));
    rec.step('the jackpot channel\'s jud: every pool keyed by the spin\'s coin, and the game\'s four labels = the four pools of the bet on screen',
      jackpotTold?.namespace === JACKPOT_NAMESPACE && Boolean(labelled)
      && JSON.stringify(screen.jackpotKeys) === JSON.stringify(wantKeys) && labelsAre
      && screen.wallet === walletLabel(gold()) && digits(screen.betLabel) === BET,
      { jud: jackpotTold ? { namespace: jackpotTold.namespace, ch: jackpotTold.ch } : null,
        labels: screen.jackpotLabels, pools: [1, 2, 3, 4].map((tier) => pool(BET_LEVEL, tier)), keys: screen.jackpotKeys, screen: { wallet: screen.wallet, bet: screen.betLabel } });

    // 4. A paid spin that pays nothing, ordered.
    order(ORDER.nothing);
    const blank = await spinThrough(page, 'nothing');
    const blankWallet = await until(async () => { const s = await slot(page); return s.wallet === walletLabel(gold()) ? s : null; }, 30_000);
    rec.step(`a paid spin an operator ordered to pay nothing: ${SPIN_REQUEST} {betId:"${BET_ID}"} answered by ${STATE_UPDATED}, the session in the books, the ledger = before − ${BET}, the wallet label = the ledger`,
      blank.ready && blank.pressed === 'pressed' && blank.sent?.betId === BET_ID && blank.step?.serviceId === SERVICE
      && blank.step?.betDenom === COIN && blank.step?.isTrialMode === false && blank.step?.isFinished === true
      && blank.session?.totalBet === BET && blank.session.won === 0 && blank.session.status === 2
      && gold() === blank.before - BET && Boolean(blankWallet),
      { sent: blank.sent, step: blank.step ? { id: blank.step.id, version: blank.step.version, betDenom: blank.step.betDenom, isFinished: blank.step.isFinished, winAmount: blank.step.winAmount ?? null } : null,
        books: blank.session, ledger: gold(), wallet: (blankWallet ?? await slot(page)).wallet });

    rec.step('that spin on the board: the reels land on the grid the frame carries, and the bundle has a picture for every symbol on the table',
      blank.landed && Array.isArray(blank.cells) && blank.cells.length >= 15 && blank.blankCells.length === 0,
      { sent: blank.want, cellsSeen: blank.cells?.length ?? null, withoutAPicture: blank.blankCells });

    // 5. Two spins the server draws by itself.
    const drawnBefore = gold();
    const drawn = [];
    for (const round of [1, 2]) drawn.push(await spinThrough(page, `drawn ${round}`, false));
    const paid = drawn.reduce((sum, s) => sum + (s.session?.won ?? 0), 0);
    const drawnWallet = await until(async () => { const s = await slot(page); return s.wallet === walletLabel(gold()) ? s : null; }, 30_000);
    rec.step('two spins the server drew by itself: two sessions in the books, the ledger = before − two bets + what they paid',
      drawn.every((s) => s.pressed === 'pressed' && s.session?.totalBet === BET && s.session.status === 2)
      && gold() === drawnBefore - 2 * BET + paid && Boolean(drawnWallet),
      { sessions: drawn.map((s) => s.session), paid, ledger: gold(), wallet: (drawnWallet ?? await slot(page)).wallet });

    // 6. The free game, ordered: the spin offers the three birds, the red one is pressed, and the client plays its twelve spins.
    order(ORDER.freeGame);
    const freeFrom = rec.cc30.length;
    const opened = await spinThrough(page, 'free game', false);
    const freeSession = opened.step?.id ?? null;
    const offered = await until(async () => { const s = await slot(page); return s?.optionShown ? s : null; }, 60_000, 250);
    const pressedBird = await ev(page, (option) => window.__slot.pressBird(option), BIRD);
    const optionSent = await until(() => cc30('out', OPTION_REQUEST, freeFrom)[0], 30_000);
    const optionTold = await until(() => cc30('in', STATE_UPDATED, freeFrom).map(stepOf).find((s) => s?.lastEvent?.freeSpinOptionResult), 30_000);
    const chose = optionTold?.lastEvent?.freeSpinOptionResult ?? null;
    rec.step(`the free game's three birds: the red one pressed sends ${OPTION_REQUEST} {option:${BIRD}}, answered with ${BIRD_SPINS} spins and a multiplier of ${BIRD_MULTIPLIERS.join('/')}`,
      Boolean(offered) && JSON.stringify(offered.freeSpinOption) === JSON.stringify([1, 2, 3]) && pressedBird === 'pressed'
      && Number(optionSent?.data?.option ?? optionSent?.data?.opt) === BIRD
      && chose?.freeSpin === BIRD_SPINS && BIRD_MULTIPLIERS.includes(chose?.multiplier)
      && optionTold?.sfo === BIRD && optionTold?.freeSpinCount === BIRD_SPINS,
      { offered: offered?.freeSpinOption ?? null, pressed: pressedBird, sent: optionSent?.data ?? null, chose, sfo: optionTold?.sfo ?? null });
    // Watch the reels while the free game plays itself: every change, with the moment it happened, so a grid the reels never land on
    // can be told from one they land on late.
    const watch = [];
    let watching = true;
    const watcher = (async () => {
      while (watching) {
        const seen = await ev(page, () => window.__slot.grids()).catch(() => null);
        const text = seen ? JSON.stringify(seen) : null;
        if (text && (watch.length === 0 || watch[watch.length - 1].text !== text)) watch.push({ atMs: rec.now(), text });
        await sleep(200);
      }
    })();
    const played = await until(() => {
      const row = freeSession ? sessionOf(freeSession) : null;
      return row?.status === 2 ? row : null;
    }, 180_000, 1_000);
    watching = false;
    await watcher;
    if (!played) {
      console.log(`the reels, change by change (${watch.length})`);
      for (const w of watch.slice(-40)) console.log(`  ${w.atMs} ${w.text}`);
      console.log(`  the board, cell by cell ${JSON.stringify(await ev(page, () => window.__slot.cells()).catch(() => null))}`);
      console.log('the grids the server sent, spin by spin');
      for (const told of cc30('in', STATE_UPDATED, freeFrom)) {
        const spin = stepOf(told)?.lastEvent?.freeSpinResult;
        if (spin) console.log(`  ${told.atMs} ${JSON.stringify(gridOf(spin.matrix))} freeSpin ${spin.freeSpin ?? '-'}`);
      }
    }
    // A free spin's own Scatters add more, so the count is at least the bird's: read the books, not a fixed number.
    const freeRequests = commandsSent(FREE_REQUEST, freeFrom);
    const stalled = played ? null : await slot(page).catch(() => null);
    if (stalled) console.log('the free game stood still —', JSON.stringify({ directors: stalled.directors, tables: stalled.tables }));
    const panel = await until(async () => { const s = await slot(page); return s?.totalWinPanel ? s.totalWinPanel : null; }, played ? 90_000 : 5_000);
    const freeWallet = await until(async () => { const s = await slot(page); return s.wallet === walletLabel(gold()) ? s : null; }, 90_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `ankhe-${cfg.portal}-freegame.png`), timeout: 15_000 }).catch(() => {});
    rec.step(`the free game played out: the client asked ${FREE_REQUEST} for every spin by itself, the total-win panel showed what it paid, and the ledger = before − ${BET} + what it won`,
      played?.status === 2 && played.totalBet === BET && freeRequests >= BIRD_SPINS
      && Boolean(panel) && digits(panel.win) === played.won
      && gold() === opened.before - BET + played.won && Boolean(freeWallet),
      { freeRequests, atLeast: BIRD_SPINS, books: played, panel, ledger: gold(), wallet: (freeWallet ?? await slot(page)).wallet,
        directors: stalled?.directors ?? null, tables: stalled?.tables ?? null });

    // 7. The mini game with a jackpot, ordered. The pop pays the pool as this spin leaves it: what it held before plus this spin's
    // own share of its stake. The session's own won is more than that when the paid spin also pays lines.
    const poolBefore = pool(BET_LEVEL, GRAND);
    const popAmount = poolBefore + Math.floor((BET * contributionBp(BET_LEVEL, GRAND)) / 10_000);
    order(ORDER.jackpot, GRAND);
    const miniFrom = rec.cc30.length;
    const popped = await spinThrough(page, 'mini game', false);
    const popSession = popped.step?.id ?? null;
    const board = await until(async () => { const s = await slot(page); return s?.miniGameRemain === 1 ? s : null; }, 60_000, 250);
    // The coins, one at a time: each one opened is one client-mini-game-request of its own, and the board is done when the session
    // is. The player is not always the one tapping — the client opens them itself when the spin that brought the board was an auto
    // spin, as the free game's twelve leave it — so wait for a coin still shut before tapping, and take the wire as the record.
    const picks = [];
    let cameBack = false;
    for (let tap = 0; tap < AnKheCoins; tap++) {
      if (popSession && sessionOf(popSession)?.status === 2) break;
      const shut = await until(async () => {
        if (popSession && sessionOf(popSession)?.status === 2) return 'the session is finished';
        const coins = await ev(page, () => window.__slot.coins()).catch(() => []);
        return coins.some((coin) => !coin.opened) ? coins : null;
      }, 20_000, 250);
      if (!shut || shut === 'the session is finished') break;
      const asked = commandsSent(MINI_REQUEST, miniFrom);
      const pressedCoin = await ev(page, () => window.__slot.pressCoin());
      if (!pressedCoin.pressed) { picks.push(pressedCoin); break; }
      // The tap that is followed by leaving: paused as soon as its request is out, the client asks for no other coin. The socket
      // still carries the answers, and the recorder reads them.
      const leaving = !cameBack;
      if (leaving) {
        await until(() => commandsSent(MINI_REQUEST, miniFrom) > asked, 30_000, 50);
        await ev(page, () => cc.director.pause());
        await until(() => miniResults(miniFrom).length === commandsSent(MINI_REQUEST, miniFrom), 15_000, 200);
      }
      const answered = await until(() => (commandsSent(MINI_REQUEST, miniFrom) > asked
        ? cc30('in', STATE_UPDATED, miniFrom).map(stepOf).filter((s) => s?.lastEvent?.miniGameResult).pop() : null), 30_000, 200);
      picks.push({ index: pressedCoin.index, result: answered?.lastEvent?.miniGameResult ?? null });
      // 7a. With the board half open, come back in: the resume frame of a mini pick, which is where a slot of this family dies. A board
      // already played out has nothing to come back to: the page goes on from where it was paused.
      if (leaving) {
        const got = miniResults(miniFrom);
        if (got.length > 0 && !got.some((r) => r.jackpotId) && sessionOf(popSession)?.status === 1) cameBack = await rejoinMidPick(page, popSession, got);
        else await ev(page, () => cc.director.resume());
      }
      if (answered?.lastEvent?.miniGameResult?.jackpotId) break;
    }
    const popBooks = popSession ? await until(() => { const row = sessionOf(popSession); return row?.status === 2 ? row : null; }, 90_000, 500) : null;
    const won = popBooks?.won ?? 0;
    // Every coin opened, as the wire has it: one request each, one miniGameResult each, the jackpot named on the last - whose frame
    // reaches the page after the books say the session is finished.
    await until(() => miniResults(miniFrom).length >= commandsSent(MINI_REQUEST, miniFrom), 15_000, 200);
    const taps = commandsSent(MINI_REQUEST, miniFrom);
    const opens = miniResults(miniFrom);
    const lastPick = opens[opens.length - 1] ?? null;
    // The cutscene turns its node on before it fills its amount: keep the last amount it showed and wait for the pop.
    let effect = null;
    await until(async () => { const s = await slot(page); if (s?.jackpotWin?.win) effect = s.jackpotWin; return digits(effect?.win) === popAmount ? effect : null; }, 90_000, 100);
    const popWallet = await until(async () => { const s = await slot(page); return s.wallet === walletLabel(gold()) ? s : null; }, 90_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `ankhe-${cfg.portal}-jackpot.png`) });
    rec.step('the mini game an operator ordered to pop the GRAND: the coins opened one at a time, the key of the bet level\'s own pool on the last of them, the pop\'s cutscene with the amount, the pool back at exactly its seed, the ledger up by the whole win',
      Boolean(board) && board.miniGameCount === 1 && taps >= AnKheForJackpot && opens.length === taps
      && lastPick?.jackpotId === `AKTV_JP_${POOL_KEY[BET_LEVEL - 1]}_GRAND` && lastPick?.jackpot === popAmount
      && Boolean(effect) && digits(effect.win) === popAmount
      && won >= popAmount && pool(BET_LEVEL, GRAND) === seedOf(BET_LEVEL, GRAND)
      && gold() === popped.before - BET + won && Boolean(popWallet),
      { taps, opens: opens.length, picks, pop: popAmount, poolBefore, books: popBooks, cutscene: effect,
        pool: pool(BET_LEVEL, GRAND), seed: seedOf(BET_LEVEL, GRAND), ledger: gold(), wallet: (popWallet ?? await slot(page)).wallet });

    // 8. The bet history.
    const total = sessionsPlayed();
    const settings = await ev(page, () => window.__slot.settings());
    await page.waitForTimeout(1_500);
    const restFrom = rec.rest.length;
    const opened8 = await ev(page, () => window.__slot.betHistoryOpen());
    const rows = await until(async () => { const r = await ev(page, () => window.__slot.betRows()); return r.length > 0 ? r : null; }, 30_000);
    const spinsRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpins');
    const newest = rows?.[0];
    const freeRow = rows?.find((r) => String(r.id) === String(freeSession));
    const popRow = rows?.find((r) => String(r.id) === String(popSession));
    await page.screenshot({ path: path.join(cfg.artifacts, `ankhe-${cfg.portal}-history.png`) });
    rec.step('the bet history popup: its rows are the books\' sessions, 243 ways on each, the free game\'s row and the pop\'s row carrying their own dots and no other',
      settings === 'pressed' && opened8 === 'pressed' && Boolean(rows) && spinsRest?.http === 200
      && newest?.lines === '243' && digits(newest.totalBet) === BET
      && freeRow?.dots.free === true && popRow?.dots.jackpot === true
      && rows.every((r) => r.dots.normal === false && r.dots.bonus === false),
      { rows, total, rest: spinsRest ?? null });
    const pressedDetail = await ev(page, (id) => window.__slot.pressDetail(id), popSession);
    const detail = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      return digits(d?.summary?.totalWin) === won ? d : null;
    }, 30_000);
    const summaryRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpinSummary');
    await page.screenshot({ path: path.join(cfg.artifacts, `ankhe-${cfg.portal}-detail.png`) });
    rec.step('the pop\'s row opened: getHistoryUserSpinSummary answered and the picture summary says the session, what it won and that the pop is what paid it',
      pressedDetail === 'pressed' && detail?.shown === true && String(detail.session) === String(popSession)
      && summaryRest?.http === 200 && digits(detail.summary.kinds?.JACKPOT) === popAmount && digits(detail.summary.totalWin) === won
      && String(detail.summary.session ?? '').endsWith(String(popSession).slice(-8)),
      { pressed: pressedDetail, detail, summary: summaryRest ?? null, won, pop: popAmount });
    const detailFrom = rec.rest.length;
    const pressedNext = await ev(page, () => window.__slot.detailNext());
    const stepPage = await until(async () => { const d = await ev(page, () => window.__slot.betDetail()); return d?.rows > 0 ? d : null; }, 30_000);
    const detailsRest = rec.rest.find((r, i) => i >= detailFrom && r.path === '/history/getHistoryUserSpinDetails');
    rec.step('the detail\'s next page: getHistoryUserSpinDetails answered and the page of one spin is drawn',
      pressedNext === 'pressed' && detailsRest?.http === 200 && Boolean(stepPage),
      { pressed: pressedNext, details: detailsRest ?? null, page: stepPage ?? null });
    // The free game's own row, which is where the bird is read: its summary carries the FREE_3 line and no plain FREE. The spin
    // that opened the free game may have paid by itself, and that part is the NORMAL line's.
    const openingWin = opened.step?.lastEvent?.normalSpinResult?.winAmount ?? 0;
    const detailClosed = await ev(page, () => window.__slot.detailClose());
    // The list is off the screen while the detail stands (T328/BetHistory.js openBetDetail), and back once it has closed.
    const pressedFree = await until(async () => {
      const said = await ev(page, (id) => window.__slot.pressDetail(id), freeSession);
      return said === 'pressed' ? said : null;
    }, 15_000, 300) ?? 'no row';
    const freeDetail = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      // The page opens on zeros (SlotHistorySummaryImagesv2.resetLabelTotalDetail) and fills in with the answer.
      return d?.shown && String(d.session) === String(freeSession) && digits(d.summary?.totalWin) === played.won ? d : null;
    }, 30_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `ankhe-${cfg.portal}-freedetail.png`) });
    rec.step(`the free game's row opened: its summary puts what the free spins paid on the line of the bird that was pressed (FREE_${BIRD}), not on the plain FREE one`,
      detailClosed === 'pressed' && pressedFree === 'pressed' && Boolean(freeDetail)
      && digits(freeDetail.summary.kinds?.[`FREE_${BIRD}`]) === played.won - openingWin
      && digits(freeDetail.summary.kinds?.NORMAL ?? '0') === openingWin
      && freeDetail.summary.kinds?.FREE === undefined,
      { closed: detailClosed, pressed: pressedFree, kinds: freeDetail?.summary?.kinds ?? null, won: played.won, openingWin });
    const lastClosed = await ev(page, () => window.__slot.detailClose());
    const listClosed = await until(async () => ((await ev(page, () => window.__slot.betHistoryClose())) === 'pressed' ? 'pressed' : null), 15_000, 300);
    const listGone = await until(async () => (await ev(page, () => window.__slot.betRows())).length === 0, 15_000, 300);
    rec.step('the detail and then the history closed by their own buttons: the board again', lastClosed === 'pressed' && listClosed === 'pressed' && listGone === true,
      { detail: lastClosed, list: listClosed, gone: listGone });
    await page.waitForTimeout(1_200);

    // 9. The jackpot history.
    const jackpotFrom = rec.rest.length;
    const settingsAgain = await ev(page, () => window.__slot.settings());
    await page.waitForTimeout(1_200);
    const opened9 = await ev(page, () => window.__slot.jackpotHistoryOpen());
    const jackpotHistory = await until(async () => {
      const v = await ev(page, () => window.__slot.jackpotRows());
      return v?.shown && (v.rows.length > 0 || v.labels.length > 0) ? v : null;
    }, 30_000);
    const jackpotRest = rec.rest.find((r, i) => i >= jackpotFrom && r.path === '/jackpothistory/slot');
    await page.screenshot({ path: path.join(cfg.artifacts, `ankhe-${cfg.portal}-jackpothistory.png`) });
    const shows = JSON.stringify(jackpotHistory?.labels ?? []);
    rec.step('the jackpot history popup: jackpothistory/slot answered, the pop listed with its amount and the player\'s own name, a full page with the crowd\'s pops',
      opened9 === 'pressed' && jackpotRest?.http === 200 && jackpotHistory?.empty === false
      // The jackpot history lists the POP, not what the whole spin paid.
      && shows.includes(popAmount.toLocaleString('en-US')) && shows.includes(displayName) && jackpotHistory.labels.length >= 6,
      { settings: settingsAgain, opened: opened9, rest: jackpotRest ?? null, history: jackpotHistory, pop: popAmount, displayName });
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.jackpotHistoryClose));
    await page.waitForTimeout(1_200);

    // 10. Out to the lobby.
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
    await page.screenshot({ path: path.join(cfg.artifacts, `ankhe-${cfg.portal}-lobby.png`) });
    rec.step('out through the back button: the lobby again, its label = the ledger',
      left === 'pressed' && Boolean(lobby) && Boolean(lobbyLabel), { left, labels: lobbyLabel?.labels ?? lobby?.labels ?? null, ledger });

    // 11. The money.
    const { bet: staked, won: paidAll } = books();
    rec.step('the money: every transaction of the family sums to zero, and the ledger = what the player came in with − every total bet + every win',
      unbalanced() === 0 && sessionsPlayed() === total && staked === total * BET && gold() === startedWith - staked + paidAll,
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
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `ankhe-${cfg.portal}-failed.png`) }).catch(() => {});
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
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-ankhe-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  cc30: messages,
  lobbyJackpotFrames: frames.filter((f) => f.cmd === 10_000).map((f) => ({ atMs: f.atMs, socket: f.socket, direction: f.direction, JsKt: f.body?.JsKt ?? null, gids: [...new Set((f.body?.Js ?? []).map((row) => row.gid))] })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-ankhe-flow`);
process.exit(ok ? 0 : 1);
