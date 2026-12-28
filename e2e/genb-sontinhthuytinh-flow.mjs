#!/usr/bin/env node
// Sơn Tinh Thuỷ Tinh (the lobby's tile kts_9999, the game 625 in the books; docs/cong/go88/HOP-DONG-SON-TINH-THUY-TINH.md) through a gen B
// portal's client: the patched web build, on the site e2e/genb-local.mjs makes (phase sontinhthuytinh-flow), in a phone's Chromium held
// landscape, driven through the client's own components, as e2e/genb-witcher-flow.mjs drives The Witcher. The family's second version and
// its FIRST that pays by fixed lines, keeps a jackpot pool at EVERY bet level, and has a mini game the player clicks through — so this
// phase is what proves those three against a real browser.
//   1. 625's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer read
//      from the test database); the lobby's balance = the ledger's; all six pools at their seeds
//   2. the lobby's keyed jackpot frame (10000, JsKt — SlotFrames.LobbyKeyedJackpots): kts_9999 carries a key for every pool, and the THREE
//      its tile reads (STTT_JACKPOT_500, _2500, _25000 — T588/JackpotConfigManager.ts:106-109) are the ledger's own
//   3. the tile kts_9999: the bundle ktek_slot_9999 and its scene g9999; the cc30 socket on the site (socket.io 2, /socket.io/), the join
//      request answered with mBet = the ladder and metaDataUser.currentWalletAmount = the ledger; the jackpot channel's jud with all six
//      keys; the wallet label = the ledger, the bet label = 500, the jackpot label = the pool of THIS bet level (the coin's own key, 25 —
//      T537/Jackpot9999b.js:25, which is what makes this version different from 620's one shared pool)
//   4. a paid spin that pays nothing, as an operator orders it: client-normal-spin-request {betId:"10"} answered by state-updated whose
//      step names the coin and the twenty lines (never a betId), the
//      session in the books, the ledger = before − 500, the wallet label = the ledger
//   5. two spins the server draws by itself: two more sessions, the ledger = the books
//   6. the free game, ordered: the spin opens it (freeGameTotal 5 — three Scatters), the client plays the five free spins by itself
//      (client-free-spin-request × 5), the result popup shows what it paid, the session is finished in the books and the ledger = before
//      − 500 + what it won
//   7. the mini game, ordered: the spin opens it (miniGameRemain 3 — three Bonuses), and
//      🔴 the run LEAVES mid-session after one chest and comes back: the tile opened again answers with the session still open, the
//      chests already opened in it and NO unopened chest's value anywhere in the frame (TableMiniGame9999b.showAllTheRestTreasure makes
//      those up with Math.random, so the server must never send them); the last two chests pressed finish it and the ledger = before
//      − 500 + what the three paid
//   8. the jackpot, ordered: the pop's own cutscene with the amount, payLineJackPot on the spin's result, THIS level's pool back at its seed
//      while the other five stand where they were, and the ledger up by the pop
//   9. the bet history popup (history/getHistoryUserSpins): its rows are the books' sessions, 20 lines on each, the free game's row and the
//      mini game's row carrying their own dots; the newest row's detail pressed (history/getHistoryUserSpinSummary + …Details)
//  10. the jackpot history popup (jackpothistory/slot): the pop's row, its amount
//  11. out through the back button: the lobby again, the balance label = the ledger
//  12. the money: every transaction of the family (reference kind 25) sums to zero, and the ledger = the grant − every total bet + every win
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
  console.error('genb-sontinhthuytinh-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
// The build the site serves, as genb-local.mjs read it (build-info.json's commit, its table of sha256): LD1 and JP1 are excused on it alone.
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';
// LD1, the login's defect of these Go88 builds (Go88 VA-CLIENT, "Vá LD1"; not this game's): after each USER_INFO the client asks
// logDeviceURL + "?fg=…" with the key "", the page asks itself, and GameHTTPManager's onreadystatechange throws on JSON.parse of the
// release's index.html. The same table and the same narrow excuse as e2e/genb-tayduky-flow.mjs's. With the fix built, both go.
const LOG_DEVICE_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['go88 6c6370ff743a35dac7c4a40afffb798a3c06b984', 'cab7c1177d72e13667e86792be807c147ff132b0dfe90cd9de70a218c4bc289e'],
]);
// JP1, the lobby's defect of the builds that do not carry "Vá JP" yet (Go88 VA-CLIENT "Vá JP — hũ sảnh không ném lỗi khi khung hũ thiếu
// Thần Tài", commit 7aa7b1547, Hitclub 6121d0047; not this game's): JackpotsNode.onUpdateJackPotMini reads t[204].length unguarded, so a
// jackpot frame carrying no Thần Tài row throws and the lobby's own labels never run. This run opens 625 alone, so no frame of it carries a
// 204 row. The tile's number is read from the wire instead (step 2), which the defect cannot touch. With the fix built, this goes.
const LOBBY_JACKPOT_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['hitclub d92db989d23bd4e17460c962812fc1b98b264a9a', '241d60eefef3c916596352bd9ee6c8015ea740249a3d21aff90e5138962227e1'],
]);
const GAME = 625;
const TILE = 'kts_9999';
const SERVICE = '9999';
// The three keys the lobby tile reads, of the six the game keeps (T588/JackpotConfigManager.ts:106-109; HOP-DONG-SON-TINH-THUY-TINH.md §7).
const TILE_KEYS = ['STTT_JACKPOT_500', 'STTT_JACKPOT_2500', 'STTT_JACKPOT_25000'];
const POOL_PREFIX = 'STTT_JACKPOT_';
const BET_LEVEL = 1; // the bet the scene opens at - and this version keeps a pool of its OWN at every level
const COIN = 25; // the level's coins a pay line, which is what its pool's key carries
// Each level's coins a pay line (SonTinhThuyTinhGame.Ladder): the total bet of the level divided by its twenty lines.
const COINS = [25, 50, 250, 500, 2500, 25000];
const coinOf = (level) => COINS[level - 1];
const LINES = 20;
const BET = COIN * LINES; // 500, the total bet of level 1
const BET_ID = '10'; // the bet level's key and the extra level's, as the wire carries them (CoinBet.Id)
const LADDER = '1;500,2;1000,3;5000,4;10000,5;50000,6;500000';
const BET_LEVELS = 6;
// 🔴 How many free spins an ordered free game lays is NOT a constant: the order only says "draw a grid that opens the free
// game", and the Scatters on the grid it finds decide the number - 3 give 5, 4 give 10, 5 or more give 20
// (SonTinhThuyTinhSymbols.ScatterFreeSpins). A run that pins it at 5 is red the day the draw lands four.
const FREE_SPIN_COUNTS = [5, 10, 20];
const CHESTS = 3; // three Bonuses, so three picks (SonTinhThuyTinhMiniGame.Picks)
const BOXES = 15; // the chests on the board, five across and three down (SonTinhThuyTinhMiniGame.Boxes)
const JACKPOT_CHANNEL = `presence-${SERVICE}-jackpot`;
const JACKPOT_NAMESPACE = `/p-${SERVICE}-jackpot`;
// game.cc30_slot_force kinds (Games.Slots.SonTinhThuyTinh.SonTinhThuyTinhOrders) and the tier a pop names (JackpotTier.Grand).
const ORDER = { jackpot: 1, freeGame: 2, miniGame: 3, nothing: 4 };
const GRAND = 4;
// The wire's own names, variant A: long (HOP-DONG-SON-TINH-THUY-TINH.md §3).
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
// What a GRAND of a bet level holds, as a player is shown it — its Cc30SlotJackpot account (kind 67, owned by the pool), its seed at the
// least: Cc30SlotPoolReader reads it the same way.
const pool = (betLevel) => Number(query(
  `SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.cc30_slot_pool AS p
     LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
    WHERE p.game_id = ${GAME} AND p.bet_level = ${betLevel}`));
const seedOf = (betLevel) => Number(query(`SELECT seed FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel}`));
const contributionBp = (betLevel) => Number(query(`SELECT contribution_bp FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel}`));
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
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e-sontinhthuytinh')`);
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
// 🔴 This game writes its wallet DIFFERENTLY from The Witcher, and the difference is a flag in its scene. The shared wallet
// component (Client/<portal>/assets/scripts/T322/Wallet.js:9, 25-35) carries isFormatWallet, true by default: true emits
// UPDATE_WALLET_STYLE, which T251/animateNumberLabel.js:104-128 writes with formatWalletMoney ("5M"), and that is what 9985 does
// (its WalletPrefab names no value for the flag). 9999's WalletPrefab sets isFormatWallet: false
// (cc-sontinhthuytinh-9999b/g9999bL.fire, the component of node WalletPrefab), so it emits UPDATE_ANIMATE_STYLE and the label is
// written by onUpdateValue (:25-55) with formatMoney - the whole number, grouped: 5,000,000 reads "5,000,000". So here the wallet
// is read by its DIGITS, as the bet and the jackpot are, and the shortening of the Witcher's flow has no place.
// The label counts UP to its value over ~3 s rather than jumping, so every read of it waits for the number to arrive.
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

// ------------------------------------------------------------------------------------------------ in the page
function installHelpers() {
  const AT = {
    // The scene's own node paths (g9999bL.fire of both clients, byte for byte the same): what a player reads and what a player presses.
    // 🔴 The scene file is g9999bL.fire but its root node is g9999, not g9999b.
    wallet: 'Canvas/g9999/GUI/WalletPrefab/Label_RealWallet',
    win: 'Canvas/g9999/GUI/WinAmountPrefab/Label',
    bet: 'Canvas/g9999/GUI/BetPrefab/Total',
    betDenom: 'Canvas/g9999/GUI/BetPrefab/BetDenom',
    jackpot: 'Canvas/g9999/GUI/JackpotPrefab/LabelGrand',
    freeSpinsLeft: 'Canvas/g9999/FreeGamePrefab/SpinTimesPrefab/TotalFreeSpin',
    introFreeGame: 'Canvas/g9999/Cutscene/IntroFreeGame',
    introBonusGame: 'Canvas/g9999/Cutscene/IntroBonusGame',
    totalWin: 'Canvas/g9999/Cutscene/TotalWin',
    jackpotEffect: 'Canvas/g9999/Cutscene/JackpotWin',
    // The cutscene of a pop sits over the game until it is tapped away (g9999bL.fire: hideTouch, the controller's hideButton).
    jackpotEffectHide: 'Canvas/g9999/Cutscene/JackpotWin/hideTouch',
    winEffect: 'Canvas/g9999/Cutscene/WinEffect',
    bonusGame: 'Canvas/g9999/BonusGamePrefab',
    bonusTable: 'Canvas/g9999/BonusGamePrefab/TableMiniGame',
    spin: 'Canvas/g9999/MainGamePrefab/SlotButtonPrefab/SpinBtn',
    settings: 'Canvas/g9999/GUI/SettingPrefab/Button',
    betHistoryBtn: 'Canvas/g9999/Cutscene/PanelSetting/Layout/Btn_LichSuCuoc',
    jackpotHistoryBtn: 'Canvas/g9999/GUI/JackpotPrefab/JPHistoryBtn',
    betHistory: 'Canvas/g9999/Cutscene/BetHistory',
    jackpotHistory: 'Canvas/g9999/Cutscene/JackpotHistory',
    jackpotHistoryClose: 'Canvas/g9999/Cutscene/JackpotHistory/Panel/ControlPanel/Close',
    settingsBack: 'Canvas/g9999/Cutscene/PanelSetting/BackBtn',
    back: 'Canvas/g9999/GUI/BackToLobbyPrefab/Button',
    toast: 'Canvas/g9999/toast/stateText',
  };
  // 🔴 The amount a cutscene shows is NOT read by a child path: its controller is wired to the label in the scene, and the wiring
  // is what the game writes to. g9999bL.fire gives, on the node of each cutscene, one component with the property named here -
  // TotalWin's winAmount is a cc.Node, WinEffect's and the bonus table's are the cc.Label itself - so the reader takes either.
  // A child path of the same label read null on the real build (the free game's total, 27/12), and a reader that takes the
  // wiring cannot read the wrong node.
  const WIRED = {
    totalWinAmount: [AT.totalWin, 'winAmount'],
    jackpotEffectWin: [AT.jackpotEffect, 'winAmount'],
    winEffectWin: [AT.winEffect, 'winAmount'],
    introFreeGameCount: [AT.introFreeGame, 'count'],
    bonusReward: [AT.bonusGame, 'winReward'],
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
    // The label a cutscene's own controller holds (WIRED above): the property is a cc.Node or the cc.Label itself.
    wired(key) {
      const pair = WIRED[key];
      if (!pair) return null;
      const n = this.nodeAt(pair[0]);
      if (!n) return null;
      for (const c of n.getComponents(cc.Component)) {
        const target = c && c[pair[1]];
        if (!target) continue;
        if (target instanceof cc.Label) return target.string;
        if (target.getComponent) { const l = target.getComponent(cc.Label); if (l) return l.string; }
      }
      return null;
    },
    shownAt(path) { return this.seen(this.nodeAt(path)); },
    // Which popups the player is looking at, by their own node names. The family plays a cutscene BY NAME - CutsceneControl
    // keeps an array of the cutscene nodes and emits PLAY on the one whose name the writer asked for
    // (T310/CutsceneControl.js:17-33; g9999bL.fire lists WinEffect, DialogMessage, TotalWin, IntroFreeGame, JackpotWin,
    // FreeGameTransition, IntroBonusGame, waitingScene) and CutsceneMode shows it by setting opacity 255 and active true
    // (T310/CutsceneMode.js:26-29). Reading the names is how a run can say WHICH popup it saw, instead of only failing to find
    // the one it expected.
    cutscenesShown() {
      const host = this.nodeAt('Canvas/g9999/Cutscene');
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
    // A button shown with this handler (and this customEventData, when given), under root when given.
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
    // The loading scene's "Đăng nhập", pressed as a player who waits for the page: only once the client holds the answer of
    // /api/user/auth asking for a captcha (CaptchaManager.data.auth > 0) — e2e/genb-tayduky-flow.mjs's pressLogin, the same shape.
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
    // ---- Sơn Tinh Thuỷ Tinh's scene: its own director (T537/Director9999b.js) and the store the server's session lands in
    // (T537/DataStore9999b.js - node.gSlotDataStore.playSession is the state-updated body itself).
    director() { return this.live('Director9999b'); },
    game() {
      const d = this.director();
      if (!d) return null;
      const store = d.node.gSlotDataStore || {};
      const session = store.playSession || {};
      const bet = store.slotBetDataStore && store.slotBetDataStore.data ? store.slotBetDataStore.data : {};
      const jp = this.live('Jackpot9999b');
      const spin = this.nodeAt(AT.spin);
      const spinButton = spin && spin.getComponent(cc.Button);
      const last = session.lastEvent || {};
      return {
        ready: Boolean(d.readyToPlay), trialMode: Boolean(d.trialMode), mode: store.currentGameMode || null,
        wallet: this.labelAt(AT.wallet), win: this.labelAt(AT.win), betLabel: this.labelAt(AT.bet), denomLabel: this.labelAt(AT.betDenom),
        jackpotLabel: this.labelAt(AT.jackpot),
        currentBetData: bet.currentBetData ?? null, steps: bet.steps ?? null,
        jackpotKeys: jp && jp.jackpotData ? Object.keys(jp.jackpotData).sort() : null,
        jackpotData: jp && jp.jackpotData ? { ...jp.jackpotData } : null,
        spinnable: Boolean(spinButton && spinButton.interactable && this.seen(spin)),
        sessionId: session.id ?? null, version: session.version ?? null,
        // 🔴 This version's step never carries betId (the Witcher's does): it names the coin and the lines it was played on
        // (TutorialData9999b.json - betValuePerLine and betLines in every frame, betId in none).
        betValuePerLine: session.betValuePerLine ?? null,
        betLines: Array.isArray(session.betLines) ? session.betLines.length : null,
        isFinished: session.isFinished ?? null, isTrialMode: session.isTrialMode ?? null,
        // The step's own names, as the recorded frames of the vendor carry them (TutorialData9999b.json): one winAmount for the
        // whole session, `jackpot` for a pop, freeSpinCount / freeSpinRemain for the free game. The Witcher's winJackpotAmount,
        // normalGameWinAmount, freeGameTotal and the rest are not this version's words.
        winAmount: session.winAmount ?? null, jackpot: session.jackpot ?? null,
        freeTotal: session.freeSpinCount ?? null, freeRemain: session.freeSpinRemain ?? null,
        miniRemain: session.miniGameRemain ?? null, miniCount: session.miniGameCount ?? null,
        miniMatrix: Array.isArray(session.miniGameMatrix) ? [...session.miniGameMatrix] : null,
        lastEvent: session.lastEvent ? Object.keys(last).sort() : null,
        // This version's results, by their own names: a paid spin's is normalSpinResult, a free one's freeSpinResult
        // (SonTinhThuyTinhFrames.Step; the Witcher's normalGameResult and its jpInfo do not exist here).
        normalSpinResult: last.normalSpinResult ? { ...last.normalSpinResult } : null,
        freeSpinResult: last.freeSpinResult ? { ...last.freeSpinResult } : null,
        totalWin: this.shownAt(AT.totalWin) ? { win: this.wired('totalWinAmount') } : null,
        introFreeGame: this.shownAt(AT.introFreeGame) ? { count: this.wired('introFreeGameCount') } : null,
        introBonusGame: this.shownAt(AT.introBonusGame),
        bonusGame: this.shownAt(AT.bonusGame) ? { reward: this.wired('bonusReward') } : null,
        jackpotEffect: this.shownAt(AT.jackpotEffect) ? { win: this.wired('jackpotEffectWin') } : null,
        winEffect: this.shownAt(AT.winEffect) ? { win: this.wired('winEffectWin') } : null,
        cutscene: this.cutscenesShown(),
        freeLeft: this.labelAt(AT.freeSpinsLeft),
        toast: this.labelAt(AT.toast),
      };
    },
    spin() { return this.pressAt(AT.spin); },
    // ---- the mini game: fifteen chests, each an ItemMiniGame9999b whose own Button calls onClicked (T542/ItemMiniGame9999b.js:139-146).
    // What the player can see of them: a chest it has opened carries its value, one it has not carries nothing at all.
    chests() {
      return this.all('ItemMiniGame9999b').filter((c) => c.isValid && this.seen(c.node)).map((c) => ({
        index: c.index ?? null,
        opened: Boolean(c.isOpened),
        value: c.itemValue ?? null,
        money: c.textMoney && c.textMoney.activeInHierarchy ? (c.textMoney.getComponent(cc.Label) || {}).string ?? null : null,
      }));
    },
    // The first chest nobody has opened yet, pressed as the player presses it.
    pressChest() {
      const shut = this.all('ItemMiniGame9999b').filter((c) => c.isValid && this.seen(c.node) && !c.isOpened);
      for (const c of shut) {
        const button = c.node.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable);
        if (button && this.press(button)) return { pressed: true, index: c.index ?? null };
      }
      return { pressed: false, shut: shut.length };
    },
    // ---- the two history popups. The bet history takes two presses (the settings panel, then its row); the jackpot history one, from
    // the jackpot bar itself (g9999bL.fire: JPHistoryBtn).
    settings() { return this.pressAt(AT.settings); },
    betHistoryOpen() { return this.pressAt(AT.betHistoryBtn); },
    jackpotHistoryOpen() { return this.pressAt(AT.jackpotHistoryBtn); },
    // Tap the pop's cutscene away: the wallet is only written once it is gone.
    closeJackpotEffect() { return this.pressAt(AT.jackpotEffectHide); },
    betRows() {
      return this.all('BetCellHistory9999b').filter((c) => c.isValid && this.seen(c.node)).map((c) => ({
        id: c.playSessionId ?? null,
        session: c.session ? c.session.getComponent(cc.Label).string : null,
        time: c.time ? c.time.getComponent(cc.Label).string : null,
        totalBet: c.totalbet ? c.totalbet.getComponent(cc.Label).string : null,
        won: c.winAmount ? c.winAmount.getComponent(cc.Label).string : null,
        lines: c.betLines ? c.betLines.getComponent(cc.Label).string : null,
        dots: { free: Boolean(c.dotFree && c.dotFree.active), jackpot: Boolean(c.dotJackpot && c.dotJackpot.active), bonus: Boolean(c.dotBonus && c.dotBonus.active) },
        detailButton: Boolean(c.detailBtn && c.detailBtn.activeInHierarchy),
      }));
    },
    // The detail of the row whose play session is id: the cell's own button (BetCellHistory.onClickDetail).
    pressDetail(id) {
      const cell = this.all('BetCellHistory9999b').find((c) => c.isValid && this.seen(c.node) && String(c.playSessionId) === String(id));
      if (!cell) return 'no row';
      const b = cell.detailBtn && cell.detailBtn.getComponent(cc.Button);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no detail button';
    },
    betDetail() {
      const v = this.live('BetDetailHistory9999b');
      if (!v) return null;
      const said = (label) => (label && label.node && label.node.activeInHierarchy ? label.string : null);
      return {
        shown: true, session: v.sessionId ?? null, title: v.title ? v.title.string : null,
        totalWin: said(v.labelTotalWin),
        page: v.currentPage ?? null,
        rows: v.table && v.table.node && v.table.node.active ? v.table.node.children.filter((n) => n.active).length : 0,
      };
    },
    // The detail's own "next": the page of one spin, which is what asks for getHistoryUserSpinDetails (BetDetailHistory.onNextButton).
    detailNext() {
      const v = this.live('BetDetailHistory9999b');
      const b = v && v.nextBtn ? v.nextBtn.getComponent(cc.Button) : null;
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no next button';
    },
    // The bet history's own close, and the detail's: their names differ between versions, so they are found by the handler they carry.
    closeBetDetail() { return this.pressHandler('onClickClose', undefined, this.nodeAt(AT.betHistory)) ? 'pressed' : 'not pressable'; },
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
// The commands the page sent, each counted once: an answer slower than about two seconds makes the client send the same command again
// under the same commandId, and the server answers it from the step it already wrote.
const commandsSent = (request, from) => new Set(cc30('out', request, from).map((m) => m.data?.commandId)).size;
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const slot = (page) => ev(page, () => window.__slot.game());

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page) {
  await page.goto(cfg.base);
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
  rec.step('boot: the login popup with a captcha', Boolean(popup), { presses });
  await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const token = await ev(page, () => window.__slot.captchaToken());
  const pressed = await ev(page, ([u, p, c]) => window.__slot.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  const before = gold();
  const lobby = await until(async () => {
    const s = await ev(page, () => window.__slot.state()).catch(() => null);
    return s?.loggedIn && s.labels.some((l) => digits(l) === before) ? s : null;
  }, 60_000);
  rec.step('logged in: the lobby, its label the ledger\'s balance', pressed === 'pressed' && Boolean(lobby), { labels: lobby?.labels ?? null, ledger: before });
  const closed = await until(() => ev(page, () => window.__slot.pressAt('Canvas/MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
  console.log(`NOTE the phishing warning ${closed ? 'closed' : 'did not show'}`);
  await page.waitForTimeout(1_000);
  return before;
}

// The keyed jackpot frame the lobby is told (10000 with JsKt): what the tile kts_9999 shows, read from the wire itself.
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

// A paid spin through the spin button: its request, the step it is answered with, and what the books hold of the session.
async function spinThrough(page, label) {
  const ready = await until(async () => { const s = await slot(page); return s?.spinnable ? s : null; }, 60_000);
  const from = rec.cc30.length;
  const before = gold();
  const pressed = await ev(page, () => window.__slot.spin());
  const sent = await until(() => cc30('out', SPIN_REQUEST, from)[0], 15_000);
  const told = await until(() => cc30('in', STATE_UPDATED, from)[0], 20_000);
  const step = told ? (told.data?.[SERVICE]?.data ?? told.data) : null;
  const session = step?.id ? sessionOf(step.id) : null;
  return { label, ready: Boolean(ready), pressed, from, before, sent: sent?.data ?? null, step, session };
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-sontinhthuytinh', '--note', 'genb-sontinhthuytinh-flow']);
  // A pool at EVERY bet level, each at its own seed, which is what makes this version different from 620's one shared pool (V1030).
  const levels = Number(query(`SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = ${GAME}`));
  const seeded = pool(BET_LEVEL);
  // 10,000 coins of the level, which is what the client's own trial pools start from: the figures V1030 wrote, read back whole so the
  // step cannot pass on an empty table.
  const seeds = query(`SELECT string_agg(seed::text, ',' ORDER BY bet_level) FROM game.cc30_slot_pool WHERE game_id = ${GAME}`);
  const held = Array.from({ length: BET_LEVELS }, (_, i) => pool(i + 1));
  rec.step(`625's switch opened on this run's database, a GRAND pool at each of its ${BET_LEVELS} bet levels, every one at its seed (V1030)`,
    switched.length > 0 && levels === BET_LEVELS && seeds === '250000,500000,2500000,5000000,25000000,250000000'
    && held.every((amount, i) => amount === seedOf(i + 1)) && seeded > 0,
    { pools: levels, seeds, held, pool: seeded, seed: seedOf(BET_LEVEL) });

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
    // 1. What the player came in with: the ledger before a single spin, which step 12 reads the whole run against.
    const startedWith = await logIn(page);

    // 2. The lobby's keyed jackpot: a key for every pool, and the three the tile reads are the ledger's own.
    const keyed = await until(() => keyedJackpots(), 30_000, 500);
    const told = keyed?.tiles?.[TILE] ?? null;
    const ledgerKeys = Object.fromEntries(Array.from({ length: BET_LEVELS }, (_, i) => i + 1)
      .map((level) => [`${POOL_PREFIX}${coinOf(level)}`, pool(level)]));
    rec.step(`the lobby's keyed jackpot frame (10000, JsKt): ${TILE} carries a key a pool, the three its tile reads among them, each the ledger's`,
      Boolean(told) && JSON.stringify(Object.keys(told).sort()) === JSON.stringify(Object.keys(ledgerKeys).sort())
      && TILE_KEYS.every((key) => told[key] === ledgerKeys[key]),
      { told, ledger: ledgerKeys, tileKeys: TILE_KEYS, tiles: keyed?.tiles ? Object.keys(keyed.tiles) : null });

    // 3. The tile: the bundle, the scene, the cc30 socket, the join and the jackpot channel.
    const from = rec.cc30.length;
    const tile = await until(() => ev(page, (id) => { const o = window.__slot.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 30_000, 1_000);
    const shown = await until(async () => { const s = await slot(page).catch(() => null); return s?.ready ? s : null; }, 180_000, 500);
    const joinSent = cc30('out', JOIN_REQUEST, from)[0];
    const joined = cc30('in', JOIN_RESULT, from)[0];
    // The join's own frame is never nested - the dialect nests state-updated alone (Cc30SlotGame.JoinAsync).
    const join = joined?.data ?? null;
    const jackpotTold = await until(() => rec.cc30.find((m, i) => i >= from && m.direction === 'in' && m.ev === JACKPOT_UPDATED), 30_000);
    const socket = rec.sockets.find((s) => s.path === '/socket.io/');
    await page.screenshot({ path: path.join(cfg.artifacts, `sontinhthuytinh-${cfg.portal}-open.png`) });
    rec.step(`the tile ${TILE}: the scene g9999 on the cc30 socket of the site; the join answered with mBet = the ladder and the wallet the ledger holds`,
      Boolean(tile) && Boolean(shown) && socket?.host === cfg.host && Boolean(joinSent)
      && join?.extendData?.mBet === LADDER && join?.extendData?.metaDataUser?.currentWalletAmount === gold()
      && join?.groupChannelName === JACKPOT_CHANNEL && shown.trialMode === false,
      { tile, socket: socket ?? null, sent: joinSent?.data ?? null, join, screen: shown });
    // The client keeps its jackpots by the name left once JP_PREFIX_EVENT is stripped: here the COIN of each level, not a tier
    // (T537/Jackpot9999b.js:25 - jackpotData[String(currentBetData / PAY_LINE_LENGTH)]).
    const expectedKeys = Array.from({ length: BET_LEVELS }, (_, i) => String(coinOf(i + 1))).sort();
    const label = await until(async () => { const s = await slot(page); return digits(s.jackpotLabel) === seeded ? s : null; }, 30_000);
    const screen = label ?? await slot(page);
    rec.step(`the jackpot channel's jud: all ${BET_LEVELS} keys, and the game's label = the ledger's pool of THIS bet level (the coin ${COIN})`,
      jackpotTold?.namespace === JACKPOT_NAMESPACE && Boolean(label)
      && JSON.stringify(screen.jackpotKeys) === JSON.stringify(expectedKeys)
      && walletIs(screen, gold()) && digits(screen.betLabel) === BET,
      { jud: jackpotTold ? { namespace: jackpotTold.namespace, ch: jackpotTold.ch, data: jackpotTold.data } : null, pool: seeded, screen, expectedKeys });

    // 4. A paid spin that pays nothing, ordered.
    order(ORDER.nothing);
    const blank = await spinThrough(page, 'nothing');
    const blankWallet = await until(async () => { const s = await slot(page); return walletIs(s, gold()) ? s : null; }, 30_000);
    rec.step(`a paid spin an operator ordered to pay nothing: ${SPIN_REQUEST} {betId:"${BET_ID}"} answered by ${STATE_UPDATED}, the session in the books, the ledger = before − ${BET}, the wallet label = the ledger`,
      blank.ready && blank.pressed === 'pressed' && blank.sent?.betId === BET_ID && blank.step?.serviceId === SERVICE
      // betLines is the LIST of the lines played, one entry a line (TutorialData9999b.json), not a count.
      && blank.step?.betValuePerLine === COIN && blank.step?.betLines?.length === LINES
      && blank.step?.isTrialMode === false && blank.step?.isFinished === true
      && blank.session?.totalBet === BET && blank.session.won === 0 && blank.session.status === 2
      && gold() === blank.before - BET && Boolean(blankWallet),
      { sent: blank.sent, step: blank.step ? { id: blank.step.id, version: blank.step.version, serviceId: blank.step.serviceId ?? null,
        coin: blank.step.betValuePerLine ?? null, lines: blank.step.betLines?.length ?? null, isTrialMode: blank.step.isTrialMode ?? null,
        isFinished: blank.step.isFinished, winAmount: blank.step.winAmount ?? null } : null,
        books: blank.session, ledger: gold(), wallet: (blankWallet ?? await slot(page)).wallet });

    // 5. Two spins the server draws by itself.
    const drawnBefore = gold();
    const drawn = [];
    for (const round of [1, 2]) drawn.push(await spinThrough(page, `drawn ${round}`));
    const paid = drawn.reduce((sum, s) => sum + (s.session?.won ?? 0), 0);
    const drawnWallet = await until(async () => { const s = await slot(page); return walletIs(s, gold()) ? s : null; }, 30_000);
    rec.step('two spins the server drew by itself: two sessions in the books, the ledger = before − two bets + what they paid',
      drawn.every((s) => s.pressed === 'pressed' && s.session?.totalBet === BET && s.session.status === 2)
      && gold() === drawnBefore - 2 * BET + paid && Boolean(drawnWallet),
      { sessions: drawn.map((s) => s.session), paid, ledger: gold(), wallet: (drawnWallet ?? await slot(page)).wallet });

    // 6. The free game, ordered: the client plays its five spins by itself.
    order(ORDER.freeGame);
    const freeFrom = rec.cc30.length;
    const opened = await spinThrough(page, 'free game');
    const freeSession = opened.step?.id ?? null;
    // 🔴 The client plays the five free spins by itself and then shows its own result popup, which counts its number up and
    // CLOSES ITSELF. Watching for it only once the books have closed the session misses it on a fast run, and catching it the
    // moment it appears reads a number still counting. So the page is read on every tick of the wait for the books, and the
    // highest number the popup showed is kept - the count-up only goes up, so that is the total it ended on.
    let result = null;
    const seenPopups = [];
    let reads = 0;
    let misread = 0;
    const sawTotal = (shown) => {
      reads += 1;
      // A read that threw comes back null. Counting those matters: swallowing them silently would let "the popup never showed"
      // and "the page could not be read while it showed" look exactly alike.
      if (!shown) { misread += 1; return; }
      for (const popup of shown.cutscene ?? []) if (!seenPopups.includes(popup)) seenPopups.push(popup);
      const total = shown.totalWin;
      if (total?.win && (digits(total.win) ?? 0) >= (digits(result?.win) ?? 0)) result = total;
    };
    const played = await until(async () => {
      sawTotal(await slot(page).catch(() => null));
      const row = freeSession ? sessionOf(freeSession) : null;
      return row?.status === 2 ? row : null;
    }, 240_000, 300);
    // The books can hold the last free spin before its frame reaches the recorder: wait for the count rather than read it once.
    const awarded = opened.step?.freeSpinCount ?? 0;
    const freeRequests = await until(async () => {
      sawTotal(await slot(page).catch(() => null));
      const n = commandsSent(FREE_REQUEST, freeFrom);
      return awarded > 0 && n >= awarded ? n : null;
    }, 300_000, 200)
      ?? commandsSent(FREE_REQUEST, freeFrom);
    await until(async () => { sawTotal(await slot(page).catch(() => null)); return digits(result?.win) === played?.won ? result : null; }, 90_000, 200);
    const freeWallet = await until(async () => { const s = await slot(page); return walletIs(s, gold()) ? s : null; }, 60_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `sontinhthuytinh-${cfg.portal}-freegame.png`) });
    rec.step(`the free game an operator ordered: the spin opened as many as its Scatters give, the client asked ${FREE_REQUEST} that many times by itself, its result popup showed what it paid, and the ledger = before − ${BET} + what it won`,
      // The opening spin names the free spins twice, in this version's own words: freeSpin on the result is what THIS spin opened,
      // freeSpinCount on the step is every free spin the session has given (SonTinhThuyTinhFrames.Session, .Result). The Witcher's
      // freeGameTotal is not a key here.
      // The client asks for every free spin the session granted. It can be more than the opening spin gave: three Scatters during
      // the free game retrigger, which is why the count is only ever compared downwards.
      opened.pressed === 'pressed' && FREE_SPIN_COUNTS.includes(awarded)
      && opened.step?.lastEvent?.normalSpinResult?.freeSpin === awarded && freeRequests >= awarded
      && played?.status === 2 && played.totalBet === BET && Boolean(result) && digits(result.win) === played.won
      && gold() === opened.before - BET + played.won && Boolean(freeWallet),
      { awarded, step: opened.step ? { id: opened.step.id, freeSpinCount: opened.step.freeSpinCount ?? null,
        freeSpin: opened.step.lastEvent?.normalSpinResult?.freeSpin ?? null, lastEvent: Object.keys(opened.step.lastEvent ?? {}) } : null,
        freeRequests, books: played, popup: result, popupsSeen: seenPopups, reads, misread,
        ledger: gold(), wallet: (freeWallet ?? await slot(page)).wallet });

    // 7. The mini game, ordered: fifteen chests, three picks, and a leave in the middle of them.
    order(ORDER.miniGame);
    const miniFrom = rec.cc30.length;
    const minied = await spinThrough(page, 'mini game');
    const miniSession = minied.step?.id ?? null;
    const table = await until(async () => { const s = await slot(page); return s?.bonusGame && (await ev(page, () => window.__slot.chests())).length === BOXES ? s : null; }, 120_000, 250);
    const shutAtFirst = (await ev(page, () => window.__slot.chests())).filter((c) => !c.opened).length;
    rec.step(`the mini game an operator ordered: the spin opened it with ${CHESTS} picks and fifteen chests, none of them opened`,
      minied.pressed === 'pressed' && minied.step?.miniGameRemain === CHESTS && Boolean(table) && shutAtFirst === BOXES
      && minied.session?.status === 1,
      { step: minied.step ? { id: miniSession, miniGameRemain: minied.step.miniGameRemain, lastEvent: Object.keys(minied.step.lastEvent ?? {}) } : null,
        shut: shutAtFirst, books: minied.session });

    // One chest, so the session is open with something in it, and then out of the game.
    const firstPick = await ev(page, () => window.__slot.pressChest());
    const afterOne = await until(() => { const n = commandsSent(MINI_REQUEST, miniFrom); return n >= 1 ? n : null; }, 30_000);
    // Which cell went out is read from the request itself, not from the component that was pressed: the chest names its own
    // index to the callback (T542/ItemMiniGame9999b.js:139-151 over TableMiniGame9999b.createTableMiniGame) and the run has seen
    // the two disagree, so the frame is the ground truth. The contract to check is that the session opens THAT cell and no
    // other: SonTinhThuyTinhGame.Picked takes the cell as its argument and refuses one already revealed.
    // At least one open, never exactly one: the countdown of the paragraph below can take a pick of its own at any moment.
    const askedFor = cc30('out', MINI_REQUEST, miniFrom)[0]?.data?.openCell ?? null;
    const openedOne = await until(async () => {
      const chests = await ev(page, () => window.__slot.chests());
      return chests.some((c) => c.opened && c.index === askedFor) ? chests : null;
    }, 60_000, 250);
    rec.step('one chest pressed: the client named the cell it touched, the server opened exactly that one, and it shows what it held',
      firstPick?.pressed === true && afterOne >= 1 && askedFor !== null && Boolean(openedOne)
      && openedOne.filter((c) => c.opened).every((c) => c.value > 0),
      { pick: firstPick, requests: afterOne, askedFor, chests: openedOne });

    // 🔴 Out mid-session and back in: the resume must carry the session as it stands, and NOT a value for a chest nobody opened
    // (TableMiniGame9999b.showAllTheRestTreasure makes those up with Math.random, so the server never sends them).
    // 🔴 The board does NOT wait for the player: MiniGameDirector9999b arms a timer the moment it opens
    // (setTriggerMiniGame, :335-338) and at :339-348 timeoutTriggerMiniGame picks a shut chest AT RANDOM for the player when it
    // fires - waitingTimeForAutoTrigger is 15 (:33, nothing overrides it), and the label says so out loud ("Hệ thống sẽ tự chọn
    // sau: Ns"). A player pick re-arms it (:268-278). So this run cannot hold the board still, and nothing below may count on a
    // fixed number of chests being open: what it checks is that the server and the board agree, and that no chest the player
    // never opened carries a value.
    const leftMid = await ev(page, () => window.__slot.back());
    await until(async () => { const s = await ev(page, () => window.__slot.state()).catch(() => null); const g = await slot(page).catch(() => null); return s?.lobby && !g ? s : null; }, 90_000, 500);
    const backFrom = rec.cc30.length;
    await until(() => ev(page, (id) => { const o = window.__slot.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 30_000, 1_000);
    const again = await until(async () => { const s = await slot(page).catch(() => null); return s?.ready && s.sessionId ? s : null; }, 180_000, 500);
    const rejoin = cc30('in', JOIN_RESULT, backFrom)[0]?.data ?? null;
    // The open session rides on the join's answer under the PLAYER'S OWN id, not under the service id and not nested in a
    // `data` (Cc30SlotGame.JoinAsync: result[socket.UserId] = Frames.Resume(...)). Picked out by its stateType, which is
    // the service, so the reader does not have to know the id.
    const resumed = rejoin ? Object.values(rejoin).find((v) => v && typeof v === 'object' && v.stateType === SERVICE) ?? null : null;
    const matrixTold = Array.isArray(resumed?.miniGameMatrix) ? resumed.miniGameMatrix : [];
    const toldOpen = matrixTold.filter((v) => v > 0).length;
    // The board is built again after the resume, a moment behind the scene being ready: wait for the fifteen chests rather than
    // reading the board the instant the game says it is up. How many are open is the server's business, not a constant - the
    // countdown above can have taken a pick of its own while the player was away.
    const chestsBack = await until(async () => {
      const back = await ev(page, () => window.__slot.chests()).catch(() => []);
      return back.length === BOXES ? back : null;
    }, 120_000, 250) ?? await ev(page, () => window.__slot.chests()).catch(() => []);
    await page.screenshot({ path: path.join(cfg.artifacts, `sontinhthuytinh-${cfg.portal}-minigame-resumed.png`) });
    rec.step('out of the game mid mini game and in again: the scene comes back on the same session, the resume agrees with itself, and no chest the player never opened carries a value',
      leftMid === 'pressed' && Boolean(again) && String(again.sessionId) === String(miniSession)
      // The server's own arithmetic: what it has revealed plus what it still owes is the three picks of the mini game.
      && matrixTold.length === BOXES && toldOpen >= 1 && toldOpen + (resumed?.miniGameRemain ?? -1) === CHESTS
      && again.miniRemain === resumed.miniGameRemain
      // The board redraws from it: at least what the server revealed is open (the countdown may have added one since), and a
      // chest still shut shows nothing at all - the made-up values of showAllTheRestTreasure only come at the end of the game.
      && chestsBack.length === BOXES && chestsBack.filter((c) => c.opened).length >= toldOpen
      && chestsBack.filter((c) => !c.opened).every((c) => !c.value && c.money === null),
      { rejoin: resumed ? { id: resumed.id, miniGameRemain: resumed.miniGameRemain, miniGameMatrix: resumed.miniGameMatrix } : null,
        toldOpen, screen: again ? { sessionId: again.sessionId, miniRemain: again.miniRemain } : null, chests: chestsBack });

    // The chests that are left, and the session finished and paid. The player presses what is still shut while the mini game
    // owes picks; the countdown takes any the player does not reach, and either way the game ends after exactly three
    // (miniGameClick refuses a fourth: countMiniGame < 3).
    const picks = [];
    while (picks.length < CHESTS) {
      const sent = commandsSent(MINI_REQUEST, miniFrom);
      if (sent >= CHESTS) break;
      const board = await ev(page, () => window.__slot.chests()).catch(() => []);
      if (!board.some((x) => !x.opened)) break;
      picks.push({ shut: board.filter((x) => !x.opened).length, ...(await ev(page, () => window.__slot.pressChest())) });
      await until(() => { const n = commandsSent(MINI_REQUEST, miniFrom); return n > sent ? n : null; }, 60_000, 250);
    }
    const miniBooks = miniSession ? await until(() => { const row = sessionOf(miniSession); return row?.status === 2 ? row : null; }, 120_000, 500) : null;
    const miniWallet = await until(async () => { const s = await slot(page); return walletIs(s, gold()) ? s : null; }, 90_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `sontinhthuytinh-${cfg.portal}-minigame.png`) });
    rec.step(`the chests that were left: ${MINI_REQUEST} ${CHESTS} times for the whole mini game and no more, the session finished in the books, and the ledger = before − ${BET} + what the chests paid`,
      picks.every((p) => p.pressed === true) && commandsSent(MINI_REQUEST, miniFrom) === CHESTS
      && miniBooks?.status === 2 && miniBooks.totalBet === BET && miniBooks.won > 0
      && gold() === minied.before - BET + miniBooks.won && Boolean(miniWallet),
      { picks, requests: commandsSent(MINI_REQUEST, miniFrom), books: miniBooks, ledger: gold(), wallet: (miniWallet ?? await slot(page)).wallet });

    // 8. The jackpot, ordered. The pop pays THIS level's pool as this spin leaves it: what it held before plus this spin's own share of
    // its stake. The other five pools do not move, which is what a pool a bet level means.
    const poolBefore = pool(BET_LEVEL);
    const othersBefore = Object.fromEntries(Array.from({ length: BET_LEVELS }, (_, i) => i + 1).filter((l) => l !== BET_LEVEL).map((l) => [l, pool(l)]));
    const popAmount = poolBefore + Math.floor((BET * contributionBp(BET_LEVEL)) / 10_000);
    order(ORDER.jackpot, GRAND);
    const popped = await spinThrough(page, 'jackpot');
    const jackpotSession = popped.step?.id ?? null;
    const popBooks = jackpotSession ? await until(() => { const row = sessionOf(jackpotSession); return row?.status === 2 ? row : null; }, 60_000, 500) : null;
    const won = popBooks?.won ?? 0;
    // The cutscene turns its node on before it fills its amount, and closes itself afterwards: keep the last amount it showed
    // rather than the first frame of it, and wait for the pop.
    let effect = null;
    await until(async () => { const s = await slot(page); if (s?.jackpotEffect?.win) effect = s.jackpotEffect; return digits(effect?.win) === popAmount ? effect : null; }, 90_000, 100);
    // 🔴 The cutscene of a pop holds the screen until it is tapped away (its hideTouch), and the wallet is only written then:
    // waiting for the number first and tapping after would wait for ever. So tap it away once it has shown the pop, then read.
    // The catcher is NOT pressable the instant the amount is up (the cutscene turns it on after its own animation), so one press
    // right after the number reads "not pressable" and the wallet never comes. The run keeps offering the tap until it takes, and
    // stops the moment the wallet agrees with the ledger.
    let closedPop = 'not tried';
    const popWallet = await until(async () => {
      const s = await slot(page).catch(() => null);
      if (walletIs(s, gold())) return s;
      if (closedPop !== 'pressed') closedPop = await ev(page, () => window.__slot.closeJackpotEffect()).catch(() => 'threw');
      return null;
    }, 90_000, 500);
    await page.screenshot({ path: path.join(cfg.artifacts, `sontinhthuytinh-${cfg.portal}-jackpot.png`) });
    // 🔴 This version has no jpInfo (that is the Witcher's). The pop rides as a pay line of its OWN on the spin's result -
    // payLineJackPot, "<line>;5;<amount>.00;K": the line of Wilds, the five reels, what the pool paid, and the Wild's name
    // (SonTinhThuyTinhFrames.Result, read from S/T541/FreeGameWriter9999b.js:139, 166-174) - beside `jackpot`, the same amount,
    // on the result and on the step itself.
    const popResult = popped.step?.lastEvent?.normalSpinResult ?? null;
    const popLine = Array.isArray(popResult?.payLineJackPot) ? popResult.payLineJackPot : null;
    const othersAfter = Object.fromEntries(Object.keys(othersBefore).map((l) => [l, pool(Number(l))]));
    rec.step('the jackpot an operator ordered: payLineJackPot on the spin\'s result with the pop and a line of Wilds, the pop\'s own cutscene with the amount, THIS level\'s pool back at its seed while the other five stand still, the ledger up by the whole win',
      popped.pressed === 'pressed' && popLine?.length === 1 && /^\d+;5;\d+\.00;K$/.test(popLine[0])
      && Number(popLine[0].split(';')[2]) === popAmount && popResult?.jackpot === popAmount && popped.step?.jackpot === popAmount
      && popAmount >= seeded && Boolean(effect) && digits(effect.win) === popAmount
      && won >= popAmount && pool(BET_LEVEL) === seedOf(BET_LEVEL)
      && JSON.stringify(othersAfter) === JSON.stringify(othersBefore)
      && gold() === popped.before - BET + won && Boolean(popWallet),
      { payLineJackPot: popLine, resultJackpot: popResult?.jackpot ?? null, stepJackpot: popped.step?.jackpot ?? null, closed: closedPop,
        pop: popAmount, poolBefore, books: popBooks, cutscene: effect, pool: pool(BET_LEVEL), seed: seedOf(BET_LEVEL),
        othersBefore, othersAfter, ledger: gold(), wallet: (popWallet ?? await slot(page)).wallet });

    // 9. The bet history.
    const total = sessionsPlayed();
    const settings = await ev(page, () => window.__slot.settings());
    await page.waitForTimeout(1_500);
    const restFrom = rec.rest.length;
    const opened9 = await ev(page, () => window.__slot.betHistoryOpen());
    const rows = await until(async () => { const r = await ev(page, () => window.__slot.betRows()); return r.length > 0 ? r : null; }, 30_000);
    const spinsRest = await restAnswer('/history/getHistoryUserSpins', restFrom);
    const newest = rows?.[0];
    const freeRow = rows?.find((r) => String(r.id) === String(freeSession));
    const miniRow = rows?.find((r) => String(r.id) === String(miniSession));
    const jackpotRow = rows?.find((r) => String(r.id) === String(jackpotSession));
    await page.screenshot({ path: path.join(cfg.artifacts, `sontinhthuytinh-${cfg.portal}-history.png`) });
    rec.step(`the bet history popup: its rows are the books' sessions, ${LINES} lines on each, the free game's row, the mini game's row and the pop's row carrying their own dots`,
      settings === 'pressed' && opened9 === 'pressed' && Boolean(rows) && spinsRest?.http === 200
      && newest?.lines === String(LINES) && digits(newest.totalBet) === BET
      && freeRow?.dots.free === true && miniRow?.dots.bonus === true && jackpotRow?.dots.jackpot === true,
      { settings, opened: opened9, rows, total, rest: spinsRest ?? null });
    const pressedDetail = await ev(page, (id) => window.__slot.pressDetail(id), jackpotSession);
    const detail = await until(async () => {
      const v = await ev(page, () => window.__slot.betDetail());
      return v?.shown && String(v.session) === String(jackpotSession) ? v : null;
    }, 30_000);
    // The popup draws from the row it was given and the answer lands a moment later, so the call is WAITED for, not read once:
    // reading it the instant the popup is up found nothing while the run's own artifact had it, answered 200 (27/12).
    const summaryRest = await restAnswer('/history/getHistoryUserSpinSummary', restFrom);
    await page.screenshot({ path: path.join(cfg.artifacts, `sontinhthuytinh-${cfg.portal}-detail.png`) });
    rec.step('the pop\'s row opened: getHistoryUserSpinSummary answered and the detail of that very session is drawn',
      pressedDetail === 'pressed' && Boolean(detail) && summaryRest?.http === 200,
      { pressed: pressedDetail, detail, summary: summaryRest ?? null, won, pop: popAmount });
    // The next page is one spin of the session: that is what asks for getHistoryUserSpinDetails.
    const detailFrom = rec.rest.length;
    const pressedNext = await ev(page, () => window.__slot.detailNext());
    const stepPage = await until(async () => { const v = await ev(page, () => window.__slot.betDetail()); return v?.rows > 0 ? v : null; }, 30_000);
    const detailsRest = await restAnswer('/history/getHistoryUserSpinDetails', detailFrom);
    rec.step('the detail\'s next page: getHistoryUserSpinDetails answered and the page of one spin is drawn',
      pressedNext === 'pressed' && detailsRest?.http === 200 && Boolean(stepPage),
      { pressed: pressedNext, details: detailsRest ?? null, page: stepPage ?? null });
    await ev(page, () => window.__slot.closeBetDetail());
    await page.waitForTimeout(1_200);

    // 10. The jackpot history.
    const jackpotFrom = rec.rest.length;
    const opened10 = await ev(page, () => window.__slot.jackpotHistoryOpen());
    const jackpotHistory = await until(async () => {
      const v = await ev(page, () => window.__slot.jackpotRows());
      return v?.shown && (v.rows.length > 0 || v.labels.length > 0) ? v : null;
    }, 30_000);
    const jackpotRest = await restAnswer('/jackpothistory/slot', jackpotFrom);
    await page.screenshot({ path: path.join(cfg.artifacts, `sontinhthuytinh-${cfg.portal}-jackpothistory.png`) });
    const shows = JSON.stringify(jackpotHistory?.labels ?? []);
    rec.step('the jackpot history popup: jackpothistory/slot answered, the pop listed with its amount and the player\'s own name, a full page with the crowd\'s pops',
      opened10 === 'pressed' && jackpotRest?.http === 200 && jackpotHistory?.empty === false
      // The jackpot history lists the POP, not what the whole spin paid.
      && shows.includes(popAmount.toLocaleString('en-US')) && shows.includes(displayName) && jackpotHistory.labels.length >= 6,
      { opened: opened10, rest: jackpotRest ?? null, history: jackpotHistory, pop: popAmount, displayName });
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.jackpotHistoryClose));
    await page.waitForTimeout(1_200);

    // 11. Out to the lobby.
    const left = await ev(page, () => window.__slot.back());
    const lobby = await until(async () => {
      const s = await ev(page, () => window.__slot.state()).catch(() => null);
      const g = await slot(page).catch(() => null);
      return s?.loggedIn && s.lobby && !g ? s : null;
    }, 90_000, 500);
    const ledger = gold();
    const labelled = await until(async () => {
      const s = await ev(page, () => window.__slot.state()).catch(() => null);
      return s?.labels.some((l) => digits(l) === ledger) ? s : null;
    }, 30_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `sontinhthuytinh-${cfg.portal}-lobby.png`) });
    rec.step('out through the back button: the lobby again, its label = the ledger',
      left === 'pressed' && Boolean(lobby) && Boolean(labelled), { left, labels: labelled?.labels ?? lobby?.labels ?? null, ledger });

    // 12. The money.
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
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `sontinhthuytinh-${cfg.portal}-failed.png`) }).catch(() => {});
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
// coming down and throws INSIDE the engine - the whole stack is cocos2d-js-min (_applyTransition -> _updateColorTransition), with
// no game script in it, and it fires when the game is left with a cutscene or the chest board still up. g9999bL.fire has three
// Overlay buttons with no target (the full-screen catchers of the cutscenes). Nothing downstream notices: the scene unloads
// either way and the run carried on to the end. Excused, never silently - the count is printed and any error with a game script
// in its stack is kept.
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
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-sontinhthuytinh-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  cc30: messages,
  lobbyJackpotFrames: frames.filter((f) => f.cmd === 10_000).map((f) => ({ atMs: f.atMs, socket: f.socket, direction: f.direction, JsKt: f.body?.JsKt ?? null, gids: [...new Set((f.body?.Js ?? []).map((row) => row.gid))] })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-sontinhthuytinh-flow`);
process.exit(ok ? 0 : 1);
