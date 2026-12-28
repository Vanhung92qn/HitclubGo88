#!/usr/bin/env node
// Nhịp Điệu Sân Cỏ (the lobby's tile kts_9710, the game 631 in the books; docs/cong/go88/HOP-DONG-NHIP-DIEU-SAN-CO.md) through a gen B
// portal's client: the patched web build, on the site e2e/genb-local.mjs makes (phase pitchrhythm-flow), in a phone's Chromium held
// landscape, driven through the client's own components (a button pressed by running its prefab clickEvents and emitting its click, as
// e2e/genb-witcher-flow.mjs presses one). The family's FIRST variant C - the short parameter names and the FLAT step (slotlib, not
// r011; KHAO-SAT-KTEK.md §3.2) - so this phase is what proves the short dialect, the resume and the per-bet-level pools of the cc30
// slot stack against a real browser.
//   1. 631's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer
//      read from the test database); the lobby's balance = the ledger's
//   2. the lobby's keyed jackpot frame (10000, JsKt - SlotFrames.LobbyKeyedJackpots): kts_9710 carries SIX keys, each the ledger's
//      pool of that bet level: the tile's three labels read 9710_4_GRAND, _7_ and _a_, the lobby's four bet tabs _6_ to _9_
//   3. the tile kts_9710: the bundle ktek_slotv3_9710 and its scene g9710-VI; the cc30 socket on the site (socket.io 2, /socket.io/),
//      the join (jg) answered with exD.mb = the ladder of ten and exD.metaDataUser.currentWalletAmount = the ledger; the jackpot
//      channel's jud with the ten pools; the wallet label = the ledger, the bet label = 1,000, the jackpot label = the pool of the bet
//      level the scene opens at (the client draws jackpots[index] alone - one pool a bet level, HOP-DONG-NHIP-DIEU-SAN-CO.md §7)
//   4. a paid spin that pays nothing, as an operator orders it: ng {bId:"10"} answered by state-updated FLAT (no service, no data), the
//      session in the books, the ledger = before − 1,000, the wallet label = the ledger
//   5. two spins the server draws by itself: two more sessions, the ledger = the books
//   6. the free game, ordered: the spin opens it (fg 7, fta 7), and the player LEAVES in the middle of the round - back to the lobby,
//      in through the tile again, and the join carries the open session as its resume (s 2, fta 7, fRe > 0, the bar) so the client
//      plays the rest of the round out; the session is finished in the books and the ledger = before − 1,000 + what it won
//   7. the jackpot, ordered: the paid spin opens a round whose spins stand the three Mascots up together, the pop's own cutscene, the
//      step's jp = <the pool's key>;<amount>, the pool back at exactly its seed, and the ledger up by the whole win
//   8. the bet history popup (history/getHistoryUserSpins): its rows are the books' sessions, the free game's row carries its dot and
//      the pop's row the jackpot's; the pop's row opened (history/getHistoryUserSpinSummary), the summary shown
//   9. the jackpot history popup (jackpothistory/slot): the pop's row, its amount, the player's own name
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
  console.error('genb-pitchrhythm-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
// The build the site serves, as genb-local.mjs read it (build-info.json's commit, its table of sha256): LD1 and JP1 are excused on it alone.
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';
// LD1, the login's defect of these Go88 builds (Go88 VA-CLIENT, "Vá LD1"; not this game's): after each USER_INFO the client asks
// logDeviceURL + "?fg=…" with the key "", the page asks itself, and GameHTTPManager's onreadystatechange throws on JSON.parse of the
// release's index.html. The same table and the same narrow excuse as e2e/genb-witcher-flow.mjs's. With the fix built, both go.
const LOG_DEVICE_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['go88 6c6370ff743a35dac7c4a40afffb798a3c06b984', 'cab7c1177d72e13667e86792be807c147ff132b0dfe90cd9de70a218c4bc289e'],
]);
// JP1, the lobby's defect of the builds that do not carry "Vá JP" yet (Go88 VA-CLIENT "Vá JP — hũ sảnh không ném lỗi khi khung hũ thiếu
// Thần Tài", commit 7aa7b1547, Hitclub 6121d0047; not this game's): JackpotsNode.onUpdateJackPotMini reads t[204].length unguarded, so a
// jackpot frame carrying no Thần Tài row throws and the lobby's own labels never run. This run opens 631 alone, so no frame of it carries
// a 204 row. The tile's numbers are read from the wire instead (step 2), which the defect cannot touch. With the fix built, this goes.
const LOBBY_JACKPOT_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['hitclub d92db989d23bd4e17460c962812fc1b98b264a9a', '241d60eefef3c916596352bd9ee6c8015ea740249a3d21aff90e5138962227e1'],
]);
const GAME = 631;
const TILE = 'kts_9710';
const SERVICE = '9710';
// The six keys the lobby is told for this tile, and the bet level each stands for (Cc30LobbyTiles.cs): the tile's three labels read
// 9710_4_GRAND, _7_ and _a_ (Lobby/jackpotConfig.json:69), the lobby's four bet tabs _6_ to _9_.
const LOBBY_KEYS = [[4, '9710_4_GRAND'], [6, '9710_6_GRAND'], [7, '9710_7_GRAND'], [8, '9710_8_GRAND'], [9, '9710_9_GRAND'], [10, '9710_a_GRAND']];
// The bet the run stakes. GameConfig9710 declares neither DEFAULT_BET nor DEFAULT_EXTRA_BET, so the scene opens on the first main bet key
// its ladder sorts to and the extra key "0" (L:2320-2345 _getDefaultBetKey, _getDefaultExtraBetKey) — level 1, 1,000 a spin, betId "10".
const BET_LEVEL = 1;
const BET = 1_000;
const BET_ID = '10';
// Cc30SlotFrame.Ladder of PitchRhythmGame.Ladder: ten levels, the tenth keyed "a" (BetLadder.KeyOf).
const LADDER = '1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000';
const POOLS = 10; // one GRAND a bet level (V1060)
const FREE_SPINS = 7; // PitchRhythmSpin.FreeSpins, what two Scatters open
const BOARD = 5 * 4; // PitchRhythmSymbols.Reels x Rows: the cells one open board shows
const JACKPOT_CHANNEL = `presence-${SERVICE}-jackpot`;
const JACKPOT_NAMESPACE = `/p-${SERVICE}-jackpot`;
// game.cc30_slot_force kinds (Games.Slots.PitchRhythm.PitchRhythmOrders) and the tier a pop names (JackpotTier.Grand).
const ORDER = { jackpot: 1, freeGame: 2, nothing: 3 };
const GRAND = 4;
// The wire's own names, variant C: short requests (Cc30SlotWire; slotlib's be map at L:7489-7504), long answers.
const JOIN_REQUEST = 'jg';
const SPIN_REQUEST = 'ng';
const FREE_REQUEST = 'fg';
const JOIN_RESULT = 'client-join-game-result';
const STATE_UPDATED = 'state-updated';
const JACKPOT_UPDATED = 'jud';
// The four REST routes of the cc30 slot family, as the door passes them (HOP-DONG-NHIP-DIEU-SAN-CO.md §6).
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
const poolCount = () => Number(query(`SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = ${GAME}`));
// The session the client is playing, as the books hold it.
const sessionOf = (publicId) => {
  const row = query(`SELECT id, total_bet, won, status, version, coalesce(next_command::text, '') FROM game.cc30_slot_session WHERE public_id = '${publicId}'`);
  if (!row) return null;
  const [id, totalBet, won, status, version, next] = row.split('|');
  return { id: Number(id), totalBet: Number(totalBet), won: Number(won), status: Number(status), version: Number(version), next };
};
const sessionsPlayed = () => Number(query(`SELECT count(*) FROM game.cc30_slot_session WHERE player_id = ${playerId} AND game_id = ${GAME}`));
// The newest sessions of this player, newest first: what the history's first page must list, whatever its page holds.
const newestSessions = (count) => query(
  `SELECT string_agg(public_id::text, ',' ORDER BY id DESC) FROM
     (SELECT id, public_id FROM game.cc30_slot_session WHERE player_id = ${playerId} AND game_id = ${GAME} ORDER BY id DESC LIMIT ${count}) AS newest`);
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
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e-pitchrhythm')`);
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
// The lobby's wallet label is not the number: the client shortens it, cutting at two decimals and dropping the zeros left over
// (utils.formatWalletMoney, Client/<portal>/assets/scripts/T249/utils.js:626-657 with u at :151-160, the same in both clients) —
// 5,000,000 reads "5M" and 4,999,000 reads "4.99M". The game's own labels are MoneyFormatter.formatMoney's (sharelib.js:3056-3097:
// thousands cut by ".", every digit there), so those are read with digits().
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
  // The scene's own node paths (g9710L.fire, the same tree in g9710-VI): what a player reads and what a player presses.
  const UI = 'Canvas/Director/ShakeNode/UIManager';
  const POPUP = 'Canvas/Director/PopupControl';
  const CUT = 'Canvas/Director/CutsceneControl';
  const AT = {
    wallet: `${UI}/Wallet/RealWallet`,
    trialWallet: `${UI}/Wallet/TrialWallet`,
    bet: `${UI}/Bet/TotalBetLabel`,
    denom: `${UI}/Bet/DenomLabel`,
    lines: `${UI}/Bet/TotalLineLabel`,
    win: `${UI}/WinAmountPrefab/WinAmountLabel`,
    jackpot: `${UI}/Jackpot/Grand`,
    freeSpinsLeft: `${UI}/FreeSpinTimes`,
    spin: `${UI}/NormalSpinButton/ButtonTouchArea`,
    freeSpin: `${UI}/FreeSpinButton/ButtonTouchArea`,
    settings: `${UI}/SettingButton`,
    jackpotHistoryBtn: `${UI}/JackpotHistoryButton`,
    back: `${UI}/BackToLobbyButton/Button`,
    jackpotEffect: `${CUT}/JackpotWin`,
    totalWin: `${CUT}/TotalWin`,
    winEffect: `${CUT}/WinEffect`,
    settingPanel: `${POPUP}/SettingPanel`,
    betHistoryBtn: `${POPUP}/SettingPanel/Container/Buttons/BetHistoryBtn`,
    betHistory: `${POPUP}/BetHistory9710`,
    betHistoryClose: `${POPUP}/BetHistory9710/Container/RecordView/Buttons/btnClose`,
    betDetail: `${POPUP}/BetHistory9710/Container/DetailView`,
    betDetailSession: `${POPUP}/BetHistory9710/Container/DetailView/SummaryView/Session`,
    betDetailTotal: `${POPUP}/BetHistory9710/Container/DetailView/SummaryView/ItemWinTotal/WinAmountLbl`,
    betDetailJackpot: `${POPUP}/BetHistory9710/Container/DetailView/SummaryView/GameMode/ItemWinJackpot/WinAmountLbl`,
    betDetailFree: `${POPUP}/BetHistory9710/Container/DetailView/SummaryView/GameMode/ItemWinFreeGame/WinAmountLbl`,
    betDetailBack: `${POPUP}/BetHistory9710/Container/DetailView/Controller/BackBtn`,
    betDetailNext: `${POPUP}/BetHistory9710/Container/DetailView/Controller/NextModeBtn`,
    jackpotHistory: `${POPUP}/JackpotHistoryPopup9710`,
    jackpotHistoryBack: `${POPUP}/JackpotHistoryPopup9710/container/Buttons/btnBack`,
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
    // A label the game draws: on the node itself, or the first one under it (the prefabs of slot v3 put the label a level down).
    textAt(path) {
      const own = this.labelAt(path);
      if (own !== null) return own;
      const n = this.nodeAt(path);
      const l = n ? n.getComponentsInChildren(cc.Label)[0] : null;
      return l ? l.string : null;
    },
    textsUnder(path) {
      const n = this.nodeAt(path);
      return n ? n.getComponentsInChildren(cc.Label).filter((l) => l.node.activeInHierarchy).map((l) => l.string) : [];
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
    // /api/user/auth asking for a captcha (CaptchaManager.data.auth > 0) — e2e/genb-witcher-flow.mjs's pressLogin, the same shape.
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
    // ---- Nhịp Điệu Sân Cỏ's scene: the shared slot-v3 base (scripts/T288…T309) with the version's own GameDataStore9710. Nothing of
    // this game is named after it: the store is found by its base class and the game logic through any module that holds it.
    store() { return this.live('GameDataStore'); },
    logic() {
      const s = this.scene();
      if (!s) return null;
      const held = s.getComponentsInChildren(cc.Component)
        .find((c) => c && c.isValid && c.gameLogic && typeof c.gameLogic.getDataModel === 'function');
      return held ? held.gameLogic : null;
    },
    models() { const g = this.logic(); return g ? g.getDataModel() : null; },
    // Every symbol the board is showing and whether it got its picture. The bundle of this version carries a SECOND copy of each
    // of the ten paying symbols' png under an 8-hex suffix (_autoatlas/trang_191ae6a91/9710_2_c2913d57.png and nine more), and the
    // client keys its sprite-frame dictionary by the file's own name: a symbol whose key the twin took draws NOTHING, while every
    // frame, ledger and reconciliation check stays green. SlotSymbolModule.ts:275-278 only warns.
    cells() {
      return this.all('SlotSymbolModule')
        .filter((c) => c.isValid && c.node && c.node.activeInHierarchy && c.symbolCode)
        .map((c) => ({ code: c.symbolCode, drawn: Boolean(c.sprite && c.sprite.spriteFrame), opacity: c.node.opacity }));
    },
    pitch() {
      const store = this.store();
      if (!store) return null;
      const cells = this.cells();
      const models = this.models() || {};
      const session = store.playSession || {};
      const wallet = models.WalletData && models.WalletData.wallets ? models.WalletData.wallets : {};
      const jackpot = models.JackpotData || {};
      const bet = models.BetData || {};
      const spinButton = models.SpinButtonNormal || {};
      // The button's own component mirrors the model (SlotButtonNormal :50, :143) and starts at NORMAL, so it answers even before the
      // model has been written to once.
      const spinComp = this.live('SlotButtonNormal') || {};
      const stateNow = typeof spinButton.state === 'number' ? spinButton.state
        : (typeof spinComp.state === 'number' ? spinComp.state : null);
      return {
        ready: Boolean(this.shownAt(AT.spin)), trialMode: Boolean(store.isTrialMode), mode: store.currentGameMode ?? null,
        // The spin button is DISABLE (6) until the join lands and NORMAL (0) when the player may press it (slotlib BUTTON_STATE :285-294).
        joined: Boolean(jackpot.jackpots && Object.keys(jackpot.jackpots).length > 0),
        wallet: this.textAt(AT.wallet), win: this.textAt(AT.win), betLabel: this.textAt(AT.bet), denom: this.textAt(AT.denom),
        linesLabel: this.textAt(AT.lines), jackpotLabel: this.textAt(AT.jackpot), freeLeft: this.textAt(AT.freeSpinsLeft),
        walletModel: wallet['1'] ?? null, wallets: { ...wallet }, // WALLET_TYPE.NORMAL is 1, TRIAL 2 (slotlib :307)
        jackpotIndex: jackpot.index ?? null,
        jackpotKeys: jackpot.jackpots ? Object.keys(jackpot.jackpots).sort() : null,
        jackpots: jackpot.jackpots ? JSON.parse(JSON.stringify(jackpot.jackpots)) : null,
        betId: bet.currentBetId ?? session.betId ?? null, spinState: spinButton.state ?? null, spinButtonState: spinComp.state ?? null,
        // NORMAL (0) and HOVER (1) are both pressable (SlotButtonNormal :107); SPINNING, STOPPABLE and DISABLE are not. The trial
        // mode is read off the store, never off TrialModePrefab: that node stands active and empty until a trial round fills it.
        spinnable: Boolean(this.shownAt(AT.spin)) && !store.isTrialMode && (stateNow === null || stateNow === 0 || stateNow === 1),
        sessionId: session.id ?? null, version: session.version ?? null, sessionBetId: session.betId ?? null,
        isFinished: session.isFinished ?? null, isTrialMode: session.isTrialMode ?? null, state: session.state ?? null,
        winAmount: session.winAmount ?? null, winAmountPS: session.winAmountPS ?? null,
        jackpotWinAmount: session.jackpotWinAmount ?? null, jackpotList: session.jackpot ?? null,
        freeGame: session.freeGame ?? null, freeTotal: session.freeGameTotal ?? null, freeRemain: session.freeGameRemain ?? null,
        freeWin: session.freeGameWinAmount ?? null, collected: session.collectedProgress ?? null,
        wildInfos: session.wildInfos ? { ...session.wildInfos } : null, scatterCount: session.scatterCount ?? null,
        jackpotCutscene: this.jackpotCutscene(),
        cellsSeen: cells.length, cellsBlank: cells.filter((c) => !c.drawn).map((c) => c.code),
        totalWin: this.shownAt(AT.totalWin) ? this.textsUnder(AT.totalWin) : null,
        winEffect: this.shownAt(AT.winEffect) ? this.textsUnder(AT.winEffect) : null,
      };
    },
    // The pop's own cutscene (T289/JackpotWinModule): the amount it was given and the label it counts up to. Its node is a prefab the
    // director puts under CutsceneControl when the pop plays, so it is found by its component, not by a path.
    jackpotCutscene() {
      // This version's pop does NOT extend the family's JackpotWinModule (L/T289): it is JackpotWinModule9710 → JackpotWinBase9710
      // → WinCutsceneBase9710 (C/T498/WinCutsceneModule9710.ts:413), and what it was given rides in `content`, which BaseCutscene
      // sets as the pop starts (L/T289/BaseCutscene.ts:44) and is null before that.
      const m = this.all('JackpotWinModule9710').find((c) => c.isValid);
      if (!m) return null;
      const content = m.content || null;
      return {
        shown: this.seen(m.node), type: content ? (content.jackpotType || null) : null,
        value: content ? Number(content.jackpotValue ?? 0) : null,
        label: m._lbWinAmount ? m._lbWinAmount.string : null,
      };
    },
    // A button of the scene, pressed as a player presses it: the node the scene names, or - when the prefab puts cc.Button a level
    // down - the one button on screen carrying that handler (g9710L.fire names each of these once).
    pressBoth(path, handler) {
      const pressed = this.pressAt(path);
      if (pressed === 'pressed') return 'pressed';
      return this.pressHandler(handler) ? 'pressed' : pressed;
    },
    // The spin, as a player taps it: the touch area's own button (its clickEvents run SlotButtonNormal.onSpinClick).
    spin() { return this.pressBoth(AT.spin, 'onSpinClick'); },
    // The free round's button: SlotButtonFree listens for TOUCH_START on its touch area, not for a click (T298/SlotButtonFree.ts:24-26).
    freeTap() {
      const n = this.nodeAt(AT.freeSpin);
      if (n && this.seen(n)) { n.emit(cc.Node.EventType.TOUCH_START); return 'tapped'; }
      // The button is drawn only in the free round; its handler is the same one either way, and it does nothing unless the round is
      // waiting for it (slotlib SpinButton.onSpinClick acts on NORMAL or HOVER only).
      const held = this.all('SlotButtonFree').find((c) => c.isValid && typeof c.onTouchStart === 'function');
      if (!held) return 'not shown';
      held.onTouchStart();
      return 'tapped';
    },
    // ---- the two history popups. The bet history takes two presses (the settings panel, then its row); the jackpot history one, from
    // the bar itself (g9710L.fire: JackpotHistoryButton carries onShowJackpotHistory).
    settings() { return this.pressBoth(AT.settings, 'showGameSettings'); },
    betHistoryOpen() { return this.pressBoth(AT.betHistoryBtn, 'onShowBetHistory'); },
    jackpotHistoryOpen() { return this.pressBoth(AT.jackpotHistoryBtn, 'onShowJackpotHistory'); },
    betRows() {
      return this.all('BetCellHistoryModule').filter((c) => c.isValid && this.seen(c.node)).map((c) => ({
        id: c.playSessionId ?? null,
        session: c.session ? c.session.string : null,
        time: c.time ? c.time.string : null,
        denom: c.betDenom ? c.betDenom.string : null,
        totalBet: c.totalBet ? c.totalBet.string : null,
        won: c.winAmount ? c.winAmount.string : null,
        lines: c.betLines ? c.betLines.string : null,
        dots: {
          free: Boolean(c.freeCircle && c.freeCircle.active), jackpot: Boolean(c.jackpotCircle && c.jackpotCircle.active),
          bonus: Boolean(c.bonusCircle && c.bonusCircle.active),
        },
        detailButton: Boolean(c.detailBtn && c.detailBtn.activeInHierarchy),
      }));
    },
    // The detail of the row whose play session is id: the cell's own button (BetCellHistoryModule.onClickDetail).
    pressDetail(id) {
      const cell = this.all('BetCellHistoryModule').find((c) => c.isValid && this.seen(c.node) && String(c.playSessionId) === String(id));
      if (!cell) return 'no row';
      const b = cell.detailBtn && cell.detailBtn.getComponent(cc.Button);
      if (b) return this.press(b) ? 'pressed' : 'not pressable';
      cell.onClickDetail();
      return 'pressed';
    },
    betDetail() {
      if (!this.shownAt(AT.betDetail)) return null;
      const v = this.live('BetHistoryDetailModule');
      const data = (this.models() || {}).BetHistoryDetailData || {};
      return {
        shown: true, session: this.textAt(AT.betDetailSession), total: this.textAt(AT.betDetailTotal),
        jackpot: this.shownAt(AT.betDetailJackpot) ? this.textAt(AT.betDetailJackpot) : null,
        free: this.shownAt(AT.betDetailFree) ? this.textAt(AT.betDetailFree) : null,
        sessionId: data.sessionId ?? null, summaryView: data.isShowSummaryView ?? null, index: data.currentIndex ?? null,
        modes: Array.isArray(data.gameModeData) ? data.gameModeData.length : null,
        live: Boolean(v),
      };
    },
    detailNext() { return this.pressAt(AT.betDetailNext); },
    jackpotRows() {
      if (!this.shownAt(AT.jackpotHistory)) return null;
      const cells = this.all('JackpotHistoryCell').filter((c) => c.isValid && this.seen(c.node));
      return {
        shown: true,
        rows: cells.map((c) => ({
          time: c.lbTime ? c.lbTime.string : null, account: c.lbAccount ? c.lbAccount.string : null,
          bet: c.lbBet ? c.lbBet.string : null, won: c.lbWinAmount ? c.lbWinAmount.string : null,
        })),
        labels: this.textsUnder(AT.jackpotHistory),
      };
    },
    back() { return this.pressBoth(AT.back, 'trigger'); },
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
  // The client's own account of its director, which is otherwise thrown away: its logger prints only the tags something asked for
  // (sharelib.js:2328-2343 canPrintLog, a filter list the game seeds with [GameLibError] alone). The whole log costs nothing here
  // and is the only way to see a script of the director stop halfway - a command that throws is caught and logged, never raised.
  const loud = () => {
    const logger = globalThis.eno && globalThis.eno.logger;
    if (!logger || typeof logger.canPrintLog !== 'function') { setTimeout(loud, 50); return; }
    if (logger.__slotLoud) return;
    logger.__slotLoud = true;
    logger.canPrintLog = () => true;
    // Every level of the logger also asks isDebug, which the boot turns off once the game is up (sharelib.js:2224, :2248).
    try { Object.defineProperty(logger, 'isDebug', { get: () => true, set() {}, configurable: true }); } catch (e) { /* sealed */ }
  };
  loud();
  window.addEventListener('securitypolicyviolation', (e) => {
    if (typeof window.__slotCsp === 'function') window.__slotCsp({ directive: e.effectiveDirective, blockedURI: e.blockedURI });
  }, true);
}

// ------------------------------------------------------------------------------------------------ the recorder
class StepFailed extends Error {}
const rec = {
  startedAt: Date.now(), steps: [], frames: [], cc30: [], decodeErrors: [], toasts: [], csp: [], pageErrors: [], thrown: [],
  foreign: [], httpErrors: [], rest: [], htmlAnswers: [], sockets: [], console: [], cellsSeen: 0, cellsBlank: [],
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
  // The client's own logger (slotlib game.log/warn/error) is the only account of what its director did: a command of a script that
  // throws is caught and logged, never raised (slotlib.js:4947-4951 executeNextScript). Kept whole in the artifact, with the %c
  // styling of the logger dropped.
  page.on('console', (message) => {
    if (rec.console.length >= 40_000) return;
    const text = message.text().replace(/%c/g, '').replace(/\s+/g, ' ').trim();
    if (text === '') return;
    rec.console.push({ atMs: rec.now(), type: message.type(), text: text.slice(0, 1_000) });
  });
}
// What the client last said about itself, its sounds left out: the lines of its directors and its own errors.
const said = (from = 0, many = 60) => rec.console
  .filter((m, i) => i >= from && !m.text.startsWith('[SoundPlayerImpl]'))
  .slice(-many).map((m) => `${m.atMs} ${m.type} ${m.text}`);
const cc30 = (direction, ev, from = 0) => rec.cc30.filter((m, i) => i >= from && m.direction === direction && m.ev === ev);
// The commands the page sent, each counted once: an answer slower than about two seconds makes the client send the same command again
// under the same cId, and the server answers it from the step it already wrote.
const commandsSent = (request, from) => new Set(cc30('out', request, from).map((m) => m.data?.cId)).size;
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const slot = async (page) => {
  const screen = await ev(page, () => window.__slot.pitch());
  // Kept from every read, so one blank symbol anywhere in the run fails the standing check below even if no step looked at it.
  if (screen && screen.cellsSeen > 0) {
    rec.cellsSeen += screen.cellsSeen;
    for (const code of screen.cellsBlank) if (!rec.cellsBlank.includes(code)) rec.cellsBlank.push(code);
  }
  return screen;
};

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

// The keyed jackpot frame the lobby is told (10000 with JsKt): what the tile kts_9710 shows, read from the wire itself.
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

// In from the lobby's tile: the scene up, the join asked and answered. Used twice - the first time in, and again after the player has
// left in the middle of a free round (step 6), where the join carries the open session as its resume.
async function enterGame(page, label) {
  const from = rec.cc30.length;
  const tile = await until(() => ev(page, (id) => { const o = window.__slot.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 30_000, 1_000);
  // The scene draws its buttons before it asks to join (the spin button stands at DISABLE meanwhile), so the join is waited for on the
  // wire and the screen read once the pools it carries have reached the client.
  const scene = await until(async () => { const s = await slot(page).catch(() => null); return s?.ready ? s : null; }, 180_000, 500);
  const joined = await until(() => cc30('in', JOIN_RESULT, from)[0], 120_000, 250);
  const shown = await until(async () => { const s = await slot(page).catch(() => null); return s?.joined ? s : null; }, 60_000, 250);
  const joinSent = cc30('out', JOIN_REQUEST, from)[0];
  // The join's own frame is never nested, whatever the dialect (Cc30SlotGame.JoinAsync); the short one names its parts cId, exD, jp, gCN.
  const join = joined?.data ?? null;
  // The resume rides under the player's own user id - the one key of the result that is none of the four the dialect names.
  const resumeKey = join ? Object.keys(join).find((k) => !['cId', 'exD', 'jp', 'gCN'].includes(k)) : null;
  return { label, from, tile, scene: Boolean(scene), shown, joinSent: joinSent?.data ?? null, join, resume: resumeKey ? join[resumeKey] : null, resumeKey };
}

// A paid spin through the spin button: its request, the step it is answered with, and what the books hold of the session.
async function spinThrough(page, label) {
  const ready = await until(async () => { const s = await slot(page); return s?.spinnable ? s : null; }, 60_000);
  // What the screen said last, so a step that never became pressable names the part that stood in the way.
  const screen = ready ?? await slot(page).catch(() => null);
  const from = rec.cc30.length;
  const before = gold();
  const pressed = await ev(page, () => window.__slot.spin());
  const sent = await until(() => cc30('out', SPIN_REQUEST, from)[0], 15_000);
  const told = await until(() => cc30('in', STATE_UPDATED, from)[0], 20_000);
  // Variant C reads a step flat: the frame is the message's own data (Cc30SlotDialect.Short, NestsSteps false).
  const step = told?.data ?? null;
  const session = step?.id ? sessionOf(step.id) : null;
  return { label, ready: Boolean(ready), pressed, from, before, sent: sent?.data ?? null, step, session,
    screen: screen ? { spinShown: screen.ready, trialMode: screen.trialMode, spinState: screen.spinState, spinButtonState: screen.spinButtonState, mode: screen.mode } : null };
}

// The free round plays itself: the client asks fg for each spin left. Some builds wait for the player's first tap on the free button, so
// the tap is given when nothing has been asked for a while - the client's own path either way (SlotButtonFree.onTouchStart).
async function playFreeRound(page, countFrom, tapFrom, sessionPublicId, timeoutMs) {
  const saidFrom = rec.console.length;
  let tapped = 0;
  let asked = -1;
  let quiet = 0;
  const finished = await until(async () => {
    const row = sessionOf(sessionPublicId);
    if (row?.status === 2) return row;
    const sent = commandsSent(FREE_REQUEST, tapFrom);
    // It plays itself while the spins keep going out; the tap is for a round that stands waiting for the player.
    if (sent !== asked) { asked = sent; quiet = 0; return null; }
    quiet += 1;
    if (quiet >= 5 && tapped < 30) {
      quiet = 0;
      const tried = await ev(page, () => window.__slot.freeTap()).catch(() => null);
      if (tried === 'tapped') tapped += 1;
    }
    return null;
  }, timeoutMs, 1_000);
  // Playwright hands a sent frame over after the socket has carried it, so the round's last fg can still be on its way here when
  // the books already say the round is over: let the count go QUIET before it is read, or it comes up one short. Quiet means the
  // same number three polls running - until() asks its check straight away, so "this read equals the one before it" settles on two
  // reads taken milliseconds apart and proves nothing (it let a round of nine be read as eight).
  let counted = -1;
  let quietReads = 0;
  await until(() => {
    const now = commandsSent(FREE_REQUEST, countFrom);
    quietReads = now === counted ? quietReads + 1 : 0;
    counted = now;
    return quietReads >= 3 ? now : null;
  }, 20_000, 500);
  return { finished, tapped, saidFrom, requests: counted };
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-pitchrhythm', '--note', 'genb-pitchrhythm-flow']);
  const seeded = pool(BET_LEVEL);
  const pools = poolCount();
  const everySeeded = LOBBY_KEYS.every(([level]) => pool(level) === seedOf(level) && seedOf(level) > 0);
  rec.step(`631's switch opened on this run's database, its ${POOLS} GRAND pools seeded, one a bet level (V1060)`,
    switched.length > 0 && pools === POOLS && seeded === seedOf(BET_LEVEL) && seeded > 0 && everySeeded,
    { pools, played: { level: BET_LEVEL, pool: seeded, seed: seedOf(BET_LEVEL) }, lobby: LOBBY_KEYS.map(([level, key]) => ({ key, pool: pool(level), seed: seedOf(level) })) });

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

    // 2. The lobby's keyed jackpots: the tile's six keys, each the pool of its own bet level.
    const keyed = await until(() => keyedJackpots(), 30_000, 500);
    const wantKeyed = Object.fromEntries(LOBBY_KEYS.map(([level, key]) => [key, pool(level)]));
    const toldKeyed = keyed?.tiles?.[TILE] ?? null;
    rec.step(`the lobby's keyed jackpot frame (10000, JsKt): ${TILE} carries its six keys, each the ledger's pool of that bet level`,
      Boolean(toldKeyed) && JSON.stringify(toldKeyed) === JSON.stringify(wantKeyed),
      { told: toldKeyed, ledger: wantKeyed, tiles: keyed?.tiles ? Object.keys(keyed.tiles) : null });

    // 3. The tile: the bundle, the scene, the cc30 socket, the join and the jackpot channel.
    const first = await enterGame(page, 'first');
    const jackpotTold = await until(() => rec.cc30.find((m, i) => i >= first.from && m.direction === 'in' && m.ev === JACKPOT_UPDATED), 30_000);
    const socket = rec.sockets.find((s) => s.path === '/socket.io/');
    await page.screenshot({ path: path.join(cfg.artifacts, `pitchrhythm-${cfg.portal}-open.png`) });
    rec.step(`the tile ${TILE}: the scene g9710 on the cc30 socket of the site; the join (${JOIN_REQUEST}) answered with exD.mb = the ladder of ten and the wallet the ledger holds`,
      Boolean(first.tile) && Boolean(first.shown) && socket?.host === cfg.host && Boolean(first.joinSent)
      && first.join?.exD?.mb === LADDER && first.join?.exD?.metaDataUser?.currentWalletAmount === gold()
      && first.join?.gCN === JACKPOT_CHANNEL && first.resume === null && first.shown.trialMode === false,
      { tile: first.tile, socket: socket ?? null, sent: first.joinSent, join: first.join, screen: first.shown });
    // The client keeps its pools by the bet key the version's prefix leaves (L:1500-1517 _parseJackpotKey), and draws the one its bet
    // stands at: jackpots[index].GRAND, ten keys for ten bet levels.
    const label = await until(async () => { const s = await slot(page); return digits(s.jackpotLabel) === seeded ? s : null; }, 30_000);
    const screen = label ?? await slot(page);
    const wantKeys = ['1', '2', '3', '4', '5', '6', '7', '8', '9', 'a'];
    rec.step(`the jackpot channel's ${JACKPOT_UPDATED}: the ten pools, and the game's label = the ledger's pool of bet level ${BET_LEVEL}`,
      jackpotTold?.namespace === JACKPOT_NAMESPACE && Boolean(label)
      && JSON.stringify(screen.jackpotKeys) === JSON.stringify(wantKeys) && String(screen.jackpotIndex) === String(BET_LEVEL)
      && digits(screen.wallet) === gold() && digits(screen.betLabel) === BET,
      { jud: jackpotTold ? { namespace: jackpotTold.namespace, ch: jackpotTold.ch, keys: Object.keys(jackpotTold.data ?? {}).sort() } : null, pool: seeded, screen });

    // 4. A paid spin that pays nothing, ordered.
    order(ORDER.nothing);
    const blank = await spinThrough(page, 'nothing');
    const blankWallet = await until(async () => { const s = await slot(page); return digits(s.wallet) === gold() ? s : null; }, 30_000);
    rec.step(`a paid spin an operator ordered to pay nothing: ${SPIN_REQUEST} {bId:"${BET_ID}"} answered by a FLAT ${STATE_UPDATED}, the session in the books, the ledger = before − ${BET}, the wallet label = the ledger`,
      blank.ready && blank.pressed === 'pressed' && blank.sent?.bId === BET_ID && blank.step?.sId === SERVICE
      && blank.step?.bId === BET_ID && blank.step?.isT === 'F' && blank.step?.isF === 'T'
      && blank.session?.totalBet === BET && blank.session.won === 0 && blank.session.status === 2
      && gold() === blank.before - BET && Boolean(blankWallet),
      { sent: blank.sent, step: blank.step ? { id: blank.step.id, v: blank.step.v, bId: blank.step.bId, isF: blank.step.isF, s: blank.step.s, pCL: blank.step.pCL ?? null, wa: blank.step.wa ?? null } : null,
        books: blank.session, ledger: gold(), wallet: (blankWallet ?? await slot(page)).wallet, screen: blank.screen });

    // 5. Two spins the server draws by itself - no order at all, its own draw end to end. Two Scatters is all the free round takes,
    // so a drawn spin may legitimately open one: it is played out before the next spin is asked for, because a free round left
    // standing leaves the normal spin unpressable and the step after it would read a board nobody ordered.
    const drawnBefore = gold();
    const drawn = [];
    const drained = [];
    for (const round of [1, 2]) {
      const spun = await spinThrough(page, `drawn ${round}`);
      drawn.push(spun);
      if (spun.step?.id && sessionOf(spun.step.id)?.status === 1) {
        const freeFrom = rec.cc30.length;
        const played = await playFreeRound(page, freeFrom, freeFrom, spun.step.id, 240_000);
        drained.push({ round, finished: Boolean(played.finished), tapped: played.tapped, requests: played.requests });
      }
    }
    // Read back after the draining: what a free round paid lands on the session the paid spin opened.
    const drawnRows = drawn.map((s) => (s.step?.id ? sessionOf(s.step.id) : null));
    const paid = drawnRows.reduce((sum, row) => sum + (row?.won ?? 0), 0);
    const drawnWallet = await until(async () => { const s = await slot(page); return digits(s.wallet) === gold() ? s : null; }, 30_000);
    rec.step('two spins the server drew by itself: two sessions in the books, each settled, the ledger = before − two bets + what they paid',
      drawn.every((s) => s.pressed === 'pressed' && s.session?.totalBet === BET)
      && drawnRows.length === 2 && drawnRows.every((row) => row?.totalBet === BET && row.status === 2)
      && gold() === drawnBefore - 2 * BET + paid && Boolean(drawnWallet),
      { sessions: drawnRows, freeRounds: drained, paid, ledger: gold(), wallet: (drawnWallet ?? await slot(page)).wallet,
        screens: drawn.map((s) => s.screen) });

    // 6. The free game, ordered - and left in the middle of, which is the only way a session of this version stands open.
    order(ORDER.freeGame);
    const opened = await spinThrough(page, 'free game');
    const freeSession = opened.step?.id ?? null;
    const openInBooks = freeSession ? await until(() => { const row = sessionOf(freeSession); return row?.status === 1 ? row : null; }, 30_000, 250) : null;
    rec.step(`the free game an operator ordered: the paid spin opened ${FREE_SPINS} free spins (fg ${FREE_SPINS}, fta ${FREE_SPINS}) and the session stands open in the books`,
      opened.pressed === 'pressed' && Number(opened.step?.fg) === FREE_SPINS && Number(opened.step?.fta) === FREE_SPINS
      && opened.step?.isF === 'F' && Number(opened.step?.s) === 1 && Number(opened.step?.nm) === 2 && Boolean(openInBooks),
      { step: opened.step ? { id: opened.step.id, fg: opened.step.fg, fta: opened.step.fta, fRe: opened.step.fRe, s: opened.step.s, nm: opened.step.nm, fm: opened.step.fm } : null,
        books: openInBooks, screen: opened.screen });

    // The player walks out in the middle of the round and comes back through the tile: the join carries the open session as its resume.
    const left = await ev(page, () => window.__slot.back());
    const toLobby = await until(async () => {
      const s = await ev(page, () => window.__slot.state()).catch(() => null);
      const g = await slot(page).catch(() => null);
      return s?.loggedIn && s.lobby && !g ? s : null;
    }, 90_000, 500);
    const stillOpen = sessionOf(freeSession);
    await page.screenshot({ path: path.join(cfg.artifacts, `pitchrhythm-${cfg.portal}-left-midround.png`) });
    rec.step('out in the middle of the free round: the lobby again, and the session still open in the books',
      left === 'pressed' && Boolean(toLobby) && stillOpen?.status === 1, { left, books: stillOpen });
    const again = await enterGame(page, 'resume');
    const resumed = await until(async () => { const s = await slot(page); return s?.freeTotal ? s : null; }, 60_000, 500);
    await page.screenshot({ path: path.join(cfg.artifacts, `pitchrhythm-${cfg.portal}-resume.png`) });
    rec.step('in again through the tile: the join carries the open session as its resume - the free round, its spins left and its bar',
      Boolean(again.tile) && Boolean(again.shown) && String(again.resumeKey ?? '') !== ''
      && again.resume?.id === freeSession && Number(again.resume?.s) === 2 && Number(again.resume?.fta) === FREE_SPINS
      && Number(again.resume?.fRe) > 0 && again.resume?.pCL !== undefined && again.resume?.isF === 'F'
      // The paid board the round opened on, which the normal mode reads unguarded as it hands the round over, and the free board
      // when one has been played: without nMx the client throws into its own catch and the round never starts again.
      && Array.isArray(again.resume?.nMx) && again.resume.nMx.length === 20
      && (again.resume.fMx === undefined || (Array.isArray(again.resume.fMx) && again.resume.fMx.length === 20))
      && Boolean(resumed) && Number(resumed.freeTotal) === FREE_SPINS,
      { resumeKey: again.resumeKey, resume: again.resume, screen: resumed ?? await slot(page) });
    const freeFrom = rec.cc30.length;
    // What the round owes is counted from the paid spin that opened it: the client may have played a spin or two before the player left.
    const round = await playFreeRound(page, opened.from, freeFrom, freeSession, 300_000);
    const freeWallet = await until(async () => { const s = await slot(page); return digits(s.wallet) === gold() ? s : null; }, 60_000);
    const freeScreen = await slot(page);
    await page.screenshot({ path: path.join(cfg.artifacts, `pitchrhythm-${cfg.portal}-freegame.png`) });
    // The round can retrigger (two more spins on two Scatters), so what it owes is the total the last frame tells, not seven.
    const lastFree = cc30('in', STATE_UPDATED, opened.from).map((m) => m.data).filter(Boolean).pop() ?? null;
    const freeTotal = Number(lastFree?.fta ?? FREE_SPINS);
    rec.step(`the round played out after the resume: ${FREE_REQUEST} asked for every spin it owed, the session finished in the books, and the ledger = before − ${BET} + what it won`,
      Boolean(round.finished) && round.finished.status === 2 && round.finished.totalBet === BET
      && freeTotal >= FREE_SPINS && round.requests === freeTotal
      && gold() === opened.before - BET + round.finished.won && Boolean(freeWallet),
      { requests: round.requests, freeTotal, tapped: round.tapped, books: round.finished, ledger: gold(),
        screen: { wallet: freeScreen.wallet, freeLeft: freeScreen.freeLeft, freeWin: freeScreen.freeWin }, said: said(round.saidFrom) });

    // 7. The jackpot, ordered. The pop pays the pool as this spin leaves it: what it held before plus this spin's own share of its
    // stake. The paid spin opens a round and the Mascots stand up together inside it, so the pop rides a free spin's frame.
    const poolBefore = pool(BET_LEVEL);
    const popAmount = poolBefore + Math.floor((BET * contributionBp(BET_LEVEL)) / 10_000);
    order(ORDER.jackpot, GRAND);
    const popFrom = rec.cc30.length;
    const popped = await spinThrough(page, 'jackpot');
    const jackpotSession = popped.step?.id ?? null;
    const popRound = jackpotSession ? await playFreeRound(page, popFrom, popFrom, jackpotSession, 300_000) : { finished: null, requests: 0, tapped: 0 };
    const won = popRound.finished?.won ?? 0;
    const popFrame = cc30('in', STATE_UPDATED, popFrom).map((m) => m.data).find((d) => d && d.jp) ?? null;
    // The cutscene turns its node on before it fills its amount, and closes itself afterwards: keep the last amounts it showed.
    let effect = null;
    await until(async () => {
      const s = await slot(page);
      if (s?.jackpotCutscene?.value) effect = s.jackpotCutscene;
      return effect && effect.value === popAmount ? effect : null;
    }, 120_000, 100);
    const popWallet = await until(async () => { const s = await slot(page); return digits(s.wallet) === gold() ? s : null; }, 60_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `pitchrhythm-${cfg.portal}-jackpot.png`) });
    rec.step('the jackpot an operator ordered: the step\'s jp names the pool and its amount, the pop\'s own cutscene shows it, the pool is back at exactly its seed, and the ledger is up by the whole win',
      popped.pressed === 'pressed' && Boolean(popFrame)
      // PitchRhythmFrames: "<the pool's key>;<the amount>", the amount written plain (Cc30SlotFrame.Amount) - the client reads it
      // with Number() after splitting on ";" (slotlib GameDataStore.getJackpotInfo).
      && JSON.stringify(popFrame.jp) === JSON.stringify([`9710_${BET_LEVEL}_GRAND;${popAmount}`])
      && Number(popFrame.jpAmt) === popAmount && popAmount >= seeded
      && Boolean(effect) && effect.value === popAmount
      && popRound.finished?.status === 2 && won >= popAmount
      && pool(BET_LEVEL) === seedOf(BET_LEVEL) && gold() === popped.before - BET + won && Boolean(popWallet),
      { jp: popFrame?.jp ?? null, jpAmt: popFrame?.jpAmt ?? null, pop: popAmount, poolBefore, books: popRound.finished,
        cutscene: effect, pool: pool(BET_LEVEL), seed: seedOf(BET_LEVEL), ledger: gold(), wallet: (popWallet ?? await slot(page)).wallet,
        screen: popped.screen, round: { requests: popRound.requests, tapped: popRound.tapped } });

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
    const jackpotRow = rows?.find((r) => String(r.id) === String(jackpotSession));
    await page.screenshot({ path: path.join(cfg.artifacts, `pitchrhythm-${cfg.portal}-history.png`) });
    rec.step('the bet history popup: its rows are the books\' sessions, twenty lines on each, the free game\'s row and the pop\'s row carrying their own dots',
      settings === 'pressed' && opened8 === 'pressed' && Boolean(rows) && rows.length >= 3 && rows.length <= total
      && rows.map((r) => r.id).join(',') === newestSessions(rows.length)
      && spinsRest?.http === 200 && String(newest?.id) === String(jackpotSession)
      && newest?.lines === '20' && digits(newest.totalBet) === BET
      && freeRow?.dots.free === true && freeRow?.dots.jackpot === false
      && jackpotRow?.dots.jackpot === true && jackpotRow?.dots.free === true,
      { settings, opened: opened8, rows, total, books: newestSessions(rows?.length ?? 0), rest: spinsRest ?? null });
    const pressedDetail = await ev(page, (id) => window.__slot.pressDetail(id), jackpotSession);
    const detail = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      return d?.shown && digits(d.total) === won ? d : null;
    }, 30_000);
    const summaryRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpinSummary');
    await page.screenshot({ path: path.join(cfg.artifacts, `pitchrhythm-${cfg.portal}-detail.png`) });
    rec.step('the pop\'s row opened: getHistoryUserSpinSummary answered and the summary says the session, what the pop paid and what the session won',
      pressedDetail === 'pressed' && Boolean(detail) && summaryRest?.http === 200
      && digits(detail.jackpot) === popAmount && digits(detail.total) === won
      && String(detail.session ?? '').endsWith(String(jackpotSession).slice(-8)),
      { pressed: pressedDetail, detail, summary: summaryRest ?? null, won, pop: popAmount });
    // The next tab is one mode of the session: that is what asks for getHistoryUserSpinDetails.
    const detailFrom = rec.rest.length;
    const pressedNext = await ev(page, () => window.__slot.detailNext());
    const detailsRest = await until(() => rec.rest.find((r, i) => i >= detailFrom && r.path === '/history/getHistoryUserSpinDetails'), 30_000, 250);
    const modePage = await ev(page, () => window.__slot.betDetail());
    rec.step('the detail\'s next tab: getHistoryUserSpinDetails answered and the page of one mode is drawn',
      pressedNext === 'pressed' && detailsRest?.http === 200 && Boolean(modePage?.shown),
      { pressed: pressedNext, details: detailsRest ?? null, page: modePage ?? null });
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.betDetailBack));
    await page.waitForTimeout(800);
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.betHistoryClose));
    await page.waitForTimeout(1_200);

    // 9. The jackpot history.
    const jackpotFrom = rec.rest.length;
    const opened9 = await ev(page, () => window.__slot.jackpotHistoryOpen());
    const jackpotHistory = await until(async () => {
      const v = await ev(page, () => window.__slot.jackpotRows());
      return v?.shown && v.rows.length > 0 ? v : null;
    }, 30_000);
    const jackpotRest = rec.rest.find((r, i) => i >= jackpotFrom && r.path === '/jackpothistory/slot');
    await page.screenshot({ path: path.join(cfg.artifacts, `pitchrhythm-${cfg.portal}-jackpothistory.png`) });
    const shows = JSON.stringify(jackpotHistory?.rows ?? []);
    rec.step('the jackpot history popup: jackpothistory/slot answered, the pop listed with its amount and the player\'s own name, a full page with the crowd\'s pops',
      opened9 === 'pressed' && jackpotRest?.http === 200 && Boolean(jackpotHistory)
      // The jackpot history lists the POP, not what the whole spin paid.
      && jackpotHistory.rows.some((r) => digits(r.won) === popAmount) && shows.includes(displayName) && jackpotHistory.rows.length >= 6,
      { opened: opened9, rest: jackpotRest ?? null, history: jackpotHistory, pop: popAmount, displayName });
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.jackpotHistoryBack));
    await page.waitForTimeout(1_200);

    // 10. Out to the lobby.
    const out = await ev(page, () => window.__slot.back());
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
    await page.screenshot({ path: path.join(cfg.artifacts, `pitchrhythm-${cfg.portal}-lobby.png`) });
    rec.step('out through the back button: the lobby again, its label = the ledger',
      out === 'pressed' && Boolean(lobby) && Boolean(labelled), { out, labels: labelled?.labels ?? lobby?.labels ?? null, ledger });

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
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `pitchrhythm-${cfg.portal}-failed.png`) }).catch(() => {});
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
  // The bundle of this version carries a SECOND, hash-suffixed copy of each of the ten paying symbols' png, and the client keys its
  // sprite-frame dictionary by the file's own name: a symbol whose key the twin took draws NOTHING while every frame, ledger and
  // reconciliation check stays green. The frame is read off the live cells at every screen read of the run, and a miss really does
  // show (C/T279/SlotSymbolModule.ts:274-279 assigns the null frame and only warns) - the count proves the check saw cells at all.
  // A board of this version is 5 reels x 4 rows, so a run that read fewer than twenty cells in all never saw one: without that floor
  // a renamed component or a board that never opened would read as clean.
  ['every symbol the board showed had its picture', rec.cellsSeen >= BOARD && rec.cellsBlank.length === 0,
    { cellsSeen: rec.cellsSeen, blank: rec.cellsBlank }],
];
if (seen.logDeviceTable) checks.push(['the build of the LD1 excuse serves the table reviewed', seen.logDeviceTable.same, seen.logDeviceTable]);
if (lobbySeen.lobbyJackpotTable) checks.push(['the build of the JP1 excuse serves the table reviewed', lobbySeen.lobbyJackpotTable.same, lobbySeen.lobbyJackpotTable]);
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, cc30: messages, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-pitchrhythm-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  cc30: messages,
  lobbyJackpotFrames: frames.filter((f) => f.cmd === 10_000).map((f) => ({ atMs: f.atMs, socket: f.socket, direction: f.direction, JsKt: f.body?.JsKt ?? null, gids: [...new Set((f.body?.Js ?? []).map((row) => row.gid))] })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-pitchrhythm-flow`);
process.exit(ok ? 0 : 1);
