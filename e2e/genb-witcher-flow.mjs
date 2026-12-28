#!/usr/bin/env node
// The Witcher (the lobby's tile kts_9985, the game 620 in the books; docs/cong/go88/HOP-DONG-WITCHER.md) through a gen B portal's client:
// the patched web build, on the site e2e/genb-local.mjs makes (phase witcher-flow), in a phone's Chromium held landscape, driven through
// the client's own components (a button pressed by running its prefab clickEvents and emitting its click, as e2e/genb-tayduky-flow.mjs
// presses one). The first Ktek slot, and the first of the family's variant A — the long parameter names and the nested body (KHAO-SAT-KTEK.md
// §3.2) — so this phase is what proves the door, the frames and the money of the whole cc30 slot stack against a real browser.
//   1. 620's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer read
//      from the test database); the lobby's balance = the ledger's
//   2. the lobby's keyed jackpot frame (10000, JsKt — SlotFrames.LobbyKeyedJackpots): kts_9985 carries TWITCHER_JP_GRAND = the ledger's
//      ONE pool, the number all four of the tile's tabs read (HOP-DONG-WITCHER.md §7)
//   3. the tile kts_9985: the bundle ktek_slot_9985 and its scene g9985; the cc30 socket on the site (socket.io 2, /socket.io/), the join
//      request answered with mBet = the ladder and metaDataUser.currentWalletAmount = the ledger; the jackpot channel's jud with the ONE
//      TWITCHER_JP_GRAND; the wallet label = the ledger, the bet label = 1,000, the jackpot label = that pool
//      🔴 this is the step that found the version's one key on 2026-12-27: told five levelled keys, the label stayed at 0, because
//      Jackpot9985.renderJackpot reads jackpotData[JP_NAMES[0]] alone (T553/Jackpot9985.js:20-31)
//   4. a paid spin that pays nothing, as an operator orders it: client-normal-spin-request {betId:"10"} answered by state-updated, the
//      session in the books, the ledger = before − 1,000, the wallet label = the ledger
//   5. two spins the server draws by itself: two more sessions, the ledger = the books
//   6. the free game, ordered: the spin opens it (freeGameTotal 8), the client plays the eight free spins by itself
//      (client-free-spin-request × 8), the free game's result popup shows what it paid, the session is finished in the books and the
//      ledger = before − 1,000 + what it won
//   7. the jackpot, ordered: the pop's own cutscene with the amount, jpInfo on the last event, the pool back at exactly its seed, and the
//      ledger up by the pop
//   8. the bet history popup (history/getHistoryUserSpins): its rows are the books' sessions, the free game's row carries its dot; the
//      newest row's detail pressed (history/getHistoryUserSpinSummary + …Details), the detail shown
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
  console.error('genb-witcher-flow.mjs is run by e2e/genb-local.mjs');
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
// jackpot frame carrying no Thần Tài row throws and the lobby's own labels never run. This run opens 620 alone, so no frame of it carries a
// 204 row. The tile's number is read from the wire instead (step 2), which the defect cannot touch. With the fix built, this goes.
const LOBBY_JACKPOT_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['hitclub d92db989d23bd4e17460c962812fc1b98b264a9a', '241d60eefef3c916596352bd9ee6c8015ea740249a3d21aff90e5138962227e1'],
]);
const GAME = 620;
const TILE = 'kts_9985';
const SERVICE = '9985';
const LOBBY_KEY = 'TWITCHER_JP_GRAND'; // the ONE key all four tabs of the tile read (HOP-DONG-WITCHER.md §7)
const BET_LEVEL = 1; // the bet the run stakes - and the level of the one pool every level plays for (WitcherGame.PoolLevel)
const BET = 1_000; // Config9985.js DEFAULT_BET, the level the scene opens at
const BET_ID = '10'; // the bet level's key and the extra level's, as the wire carries them
const LADDER = '1;1000,2;5000,3;10000,4;30000,5;100000';
const FREE_SPINS = 8;
const JACKPOT_CHANNEL = `presence-${SERVICE}-jackpot`;
const JACKPOT_NAMESPACE = `/p-${SERVICE}-jackpot`;
// game.cc30_slot_force kinds (Games.Slots.Witcher.WitcherOrders) and the tier a pop names (JackpotTier.Grand).
const ORDER = { jackpot: 1, freeGame: 2, nothing: 3 };
const GRAND = 4;
// The wire's own names, variant A: long (HOP-DONG-WITCHER.md §3).
const JOIN_REQUEST = 'client-join-game-request';
const SPIN_REQUEST = 'client-normal-spin-request';
const FREE_REQUEST = 'client-free-spin-request';
const JOIN_RESULT = 'client-join-game-result';
const STATE_UPDATED = 'state-updated';
const JACKPOT_UPDATED = 'jud';
// The four REST routes of the cc30 slot family, as the door passes them (HOP-DONG-WITCHER.md §6).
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
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e-witcher')`);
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
// The wallet label is not the number: the client shortens it, cutting at two decimals and dropping the zeros left over
// (utils.formatWalletMoney, Client/<portal>/assets/scripts/T249/utils.js:626-657 with u at :151-160, the same in both clients) -
// 5,000,000 reads "5M" and 4,999,000 reads "4.99M". So a wallet label is read against the label the client would write, not
// against digits. The bet and jackpot labels are formatMoney's, with the digits all there.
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
  // The scene's own node paths (g9985L.fire of both clients, byte for byte the same): what a player reads and what a player presses.
  const AT = {
    wallet: 'Canvas/g9985/GUI/WalletPrefab/RealWalletAmount',
    win: 'Canvas/g9985/GUI/WinAmountPrefab/Label',
    bet: 'Canvas/g9985/GUI/BetPrefab/Label',
    jackpot: 'Canvas/g9985/MovingUpGroup/JackpotPrefab/Label',
    freeSpinsLeft: 'Canvas/g9985/FreeGamePrefab/SpinTimesPrefab/TotalFreeSpin',
    freeResult: 'Canvas/g9985/Cutscene/FreeGameResult',
    freeResultWin: 'Canvas/g9985/Cutscene/FreeGameResult/Body/Message/Line_2/WinAmount',
    freeResultSpins: 'Canvas/g9985/Cutscene/FreeGameResult/Body/Message/Line_3/SpinTimes',
    jackpotEffect: 'Canvas/g9985/Cutscene/JackpotEffect',
    jackpotEffectWin: 'Canvas/g9985/Cutscene/JackpotEffect/Content/WinAmount',
    winEffect: 'Canvas/g9985/Cutscene/WinEffect',
    winEffectWin: 'Canvas/g9985/Cutscene/WinEffect/Content/WinAmount',
    spin: 'Canvas/g9985/GUI/NormalSpinButtonGroup/SlotButtonPrefab/SpinBtn',
    settings: 'Canvas/g9985/GUI/SettingPrefab/Button',
    betHistoryBtn: 'Canvas/g9985/Cutscene/SettingPanel/Contents/BetHistoryBtn/Button',
    jackpotHistoryBtn: 'Canvas/g9985/MovingUpGroup/JackpotPrefab/JackpotHistoryBtn',
    betHistory: 'Canvas/g9985/Cutscene/BetHistory9985',
    betHistoryClose: 'Canvas/g9985/Cutscene/BetHistory9985/Panel/History/ControlPanel/Close',
    betDetail: 'Canvas/g9985/Cutscene/BetHistory9985/Panel/Detail',
    betDetailClose: 'Canvas/g9985/Cutscene/BetHistory9985/Panel/Detail/Close',
    jackpotHistory: 'Canvas/g9985/Cutscene/JackpotHistory',
    jackpotHistoryClose: 'Canvas/g9985/Cutscene/JackpotHistory/Panel/ControlPanel/Close',
    back: 'Canvas/g9985/GUI/BackToLobbyPrefab/Button',
    toast: 'Canvas/g9985/toast/stateText',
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
    // ---- The Witcher's scene: its own director (T552/Director9985.js) and the store the server's session lands in
    // (T550/DataStore9985.js:18-41 — node.gSlotDataStore.playSession is the state-updated body itself).
    director() { return this.live('Director9985'); },
    witcher() {
      const d = this.director();
      if (!d) return null;
      const store = d.node.gSlotDataStore || {};
      const session = store.playSession || {};
      const bet = store.slotBetDataStore && store.slotBetDataStore.data ? store.slotBetDataStore.data : {};
      const jp = this.live('Jackpot9985');
      const spin = this.nodeAt(AT.spin);
      const spinButton = spin && spin.getComponent(cc.Button);
      return {
        ready: Boolean(d.readyToPlay), trialMode: Boolean(d.trialMode), mode: store.currentGameMode || null,
        wallet: this.labelAt(AT.wallet), win: this.labelAt(AT.win), betLabel: this.labelAt(AT.bet), jackpotLabel: this.labelAt(AT.jackpot),
        currentBetData: bet.currentBetData ?? null, steps: bet.steps ?? null,
        jackpotKeys: jp && jp.jackpotData ? Object.keys(jp.jackpotData).sort() : null,
        jackpotData: jp && jp.jackpotData ? { ...jp.jackpotData } : null,
        spinnable: Boolean(spinButton && spinButton.interactable && this.seen(spin)),
        sessionId: session.id ?? null, version: session.version ?? null, betId: session.betId ?? null,
        isFinished: session.isFinished ?? null, isTrialMode: session.isTrialMode ?? null,
        winAmount: session.winAmount ?? null, winJackpotAmount: session.winJackpotAmount ?? null,
        normalWin: session.normalGameWinAmount ?? null, freeWin: session.freeGameWinAmount ?? null,
        freeTotal: session.freeGameTotal ?? null, freeRemain: session.freeGameRemain ?? null,
        lastEvent: session.lastEvent ? Object.keys(session.lastEvent).sort() : null,
        jpInfo: session.lastEvent && session.lastEvent.normalGameResult ? session.lastEvent.normalGameResult.jpInfo ?? null : null,
        freeResult: this.shownAt(AT.freeResult)
          ? { win: this.labelAt(AT.freeResultWin), spins: this.labelAt(AT.freeResultSpins) } : null,
        jackpotEffect: this.shownAt(AT.jackpotEffect) ? { win: this.labelAt(AT.jackpotEffectWin) } : null,
        winEffect: this.shownAt(AT.winEffect) ? { win: this.labelAt(AT.winEffectWin) } : null,
        freeLeft: this.labelAt(AT.freeSpinsLeft),
        toast: this.labelAt(AT.toast),
      };
    },
    spin() { return this.pressAt(AT.spin); },
    // ---- the two history popups. The bet history takes two presses (the settings panel, then its row); the jackpot history one, from
    // the jackpot bar itself (g9985L.fire: JackpotHistoryBtn carries enter + openPanel).
    settings() { return this.pressAt(AT.settings); },
    betHistoryOpen() { return this.pressAt(AT.betHistoryBtn); },
    jackpotHistoryOpen() { return this.pressAt(AT.jackpotHistoryBtn); },
    betRows() {
      return this.all('BetCellHistory9985').filter((c) => c.isValid && this.seen(c.node)).map((c) => ({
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
      const cell = this.all('BetCellHistory9985').find((c) => c.isValid && this.seen(c.node) && String(c.playSessionId) === String(id));
      if (!cell) return 'no row';
      const b = cell.detailBtn && cell.detailBtn.getComponent(cc.Button);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no detail button';
    },
    betDetail() {
      const v = this.live('BetDetailHistory9985');
      if (!v || !this.shownAt(AT.betDetail)) return null;
      // A row opens on its SUMMARY page, and what that page says is on the game's own summary component
      // (SlotHistorySummary9985.updateData: "#" + the last eight of the session, formatMoney of what it won, and one line a kind
      // through ItemWinHistory); the popup's labelTotalWin and title belong to the pages behind it (BetDetailHistory.renderTotalPage
      // clears the title and leaves that label empty).
      const sum = this.live('SlotHistorySummary9985');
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
    // The detail's own "next": the page of one spin, which is what asks for getHistoryUserSpinDetails (BetDetailHistory.onNextButton).
    detailNext() {
      const v = this.live('BetDetailHistory9985');
      const b = v && v.nextBtn ? v.nextBtn.getComponent(cc.Button) : null;
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no next button';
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
const slot = (page) => ev(page, () => window.__slot.witcher());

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

// The keyed jackpot frame the lobby is told (10000 with JsKt): what the tile kts_9985 shows, read from the wire itself.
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
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-witcher', '--note', 'genb-witcher-flow']);
  const seeded = pool(BET_LEVEL);
  // One pool for the whole version (V960 laid five down, V961 took four away): no row at any other bet level.
  const otherPools = Number(query(`SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level <> ${BET_LEVEL}`));
  rec.step('620\'s switch opened on this run\'s database, its ONE GRAND pool seeded (V960, V961)',
    switched.length > 0 && seeded === seedOf(BET_LEVEL) && seeded > 0 && otherPools === 0,
    { pool: seeded, seed: seedOf(BET_LEVEL), poolsAtOtherLevels: otherPools });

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

    // 2. The lobby's keyed jackpot: the tile's one key, the largest bet level's pool.
    const keyed = await until(() => keyedJackpots(), 30_000, 500);
    const held = pool(BET_LEVEL);
    rec.step(`the lobby's keyed jackpot frame (10000, JsKt): ${TILE} carries ${LOBBY_KEY} = the ledger's one pool`,
      keyed?.tiles?.[TILE]?.[LOBBY_KEY] === held,
      { told: keyed?.tiles?.[TILE] ?? keyed, ledger: held, tiles: keyed?.tiles ? Object.keys(keyed.tiles) : null });

    // 3. The tile: the bundle, the scene, the cc30 socket, the join and the jackpot channel.
    const from = rec.cc30.length;
    const tile = await until(() => ev(page, (id) => { const o = window.__slot.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 30_000, 1_000);
    const shown = await until(async () => { const s = await slot(page).catch(() => null); return s?.ready ? s : null; }, 180_000, 500);
    const joinSent = cc30('out', JOIN_REQUEST, from)[0];
    const joined = cc30('in', JOIN_RESULT, from)[0];
    // The join's own frame is never nested — the dialect nests state-updated alone (Cc30SlotGame.JoinAsync).
    const join = joined?.data ?? null;
    const jackpotTold = await until(() => rec.cc30.find((m, i) => i >= from && m.direction === 'in' && m.ev === JACKPOT_UPDATED), 30_000);
    const socket = rec.sockets.find((s) => s.path === '/socket.io/');
    await page.screenshot({ path: path.join(cfg.artifacts, `witcher-${cfg.portal}-open.png`) });
    rec.step(`the tile ${TILE}: the scene g9985 on the cc30 socket of the site; the join answered with mBet = the ladder and the wallet the ledger holds`,
      Boolean(tile) && Boolean(shown) && socket?.host === cfg.host && Boolean(joinSent)
      && join?.extendData?.mBet === LADDER && join?.extendData?.metaDataUser?.currentWalletAmount === gold()
      && join?.groupChannelName === JACKPOT_CHANNEL && shown.trialMode === false,
      { tile, socket: socket ?? null, sent: joinSent?.data ?? null, join, screen: shown });
    // The client keeps its jackpots by the name left once JP_PREFIX_EVENT is stripped: ONE, "GRAND" (T553/Jackpot9985.js:20-31).
    const expectedKeys = ['GRAND'];
    const label = await until(async () => { const s = await slot(page); return digits(s.jackpotLabel) === seeded ? s : null; }, 30_000);
    const screen = label ?? await slot(page);
    rec.step('the jackpot channel\'s jud: the one TWITCHER_JP_GRAND, and the game\'s label = the ledger\'s pool',
      jackpotTold?.namespace === JACKPOT_NAMESPACE && Boolean(label)
      && JSON.stringify(screen.jackpotKeys) === JSON.stringify(expectedKeys)
      && screen.wallet === walletLabel(gold()) && digits(screen.betLabel) === BET,
      { jud: jackpotTold ? { namespace: jackpotTold.namespace, ch: jackpotTold.ch, data: jackpotTold.data } : null, pool: seeded, screen });

    // 4. A paid spin that pays nothing, ordered.
    order(ORDER.nothing);
    const blank = await spinThrough(page, 'nothing');
    const blankWallet = await until(async () => { const s = await slot(page); return s.wallet === walletLabel(gold()) ? s : null; }, 30_000);
    rec.step(`a paid spin an operator ordered to pay nothing: ${SPIN_REQUEST} {betId:"${BET_ID}"} answered by ${STATE_UPDATED}, the session in the books, the ledger = before − ${BET}, the wallet label = the ledger`,
      blank.ready && blank.pressed === 'pressed' && blank.sent?.betId === BET_ID && blank.step?.serviceId === SERVICE
      && blank.step?.betId === BET_ID && blank.step?.isTrialMode === false && blank.step?.isFinished === true
      && blank.session?.totalBet === BET && blank.session.won === 0 && blank.session.status === 2
      && gold() === blank.before - BET && Boolean(blankWallet),
      { sent: blank.sent, step: blank.step ? { id: blank.step.id, version: blank.step.version, betId: blank.step.betId, isFinished: blank.step.isFinished, winAmount: blank.step.winAmount ?? null } : null,
        books: blank.session, ledger: gold(), wallet: (blankWallet ?? await slot(page)).wallet });

    // 5. Two spins the server draws by itself.
    const drawnBefore = gold();
    const drawn = [];
    for (const round of [1, 2]) drawn.push(await spinThrough(page, `drawn ${round}`));
    const paid = drawn.reduce((sum, s) => sum + (s.session?.won ?? 0), 0);
    const drawnWallet = await until(async () => { const s = await slot(page); return s.wallet === walletLabel(gold()) ? s : null; }, 30_000);
    rec.step('two spins the server drew by itself: two sessions in the books, the ledger = before − two bets + what they paid',
      drawn.every((s) => s.pressed === 'pressed' && s.session?.totalBet === BET && s.session.status === 2)
      && gold() === drawnBefore - 2 * BET + paid && Boolean(drawnWallet),
      { sessions: drawn.map((s) => s.session), paid, ledger: gold(), wallet: (drawnWallet ?? await slot(page)).wallet });

    // 6. The free game, ordered: the client plays its eight spins by itself.
    order(ORDER.freeGame);
    const freeFrom = rec.cc30.length;
    const opened = await spinThrough(page, 'free game');
    const sessionId = opened.step?.id ?? null;
    const played = await until(() => {
      const row = sessionId ? sessionOf(sessionId) : null;
      return row?.status === 2 ? row : null;
    }, 240_000, 1_000);
    // The books can hold the last free spin before its frame reaches the recorder: wait for the count rather than read it once.
    const freeRequests = await until(() => { const n = commandsSent(FREE_REQUEST, freeFrom); return n >= FREE_SPINS ? n : null; }, 30_000)
      ?? commandsSent(FREE_REQUEST, freeFrom);
    const result = await until(async () => { const s = await slot(page); return s?.freeResult ? s.freeResult : null; }, 60_000);
    const freeWallet = await until(async () => { const s = await slot(page); return s.wallet === walletLabel(gold()) ? s : null; }, 60_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `witcher-${cfg.portal}-freegame.png`) });
    rec.step(`the free game an operator ordered: the spin opened ${FREE_SPINS} of them, the client asked ${FREE_REQUEST} ${FREE_SPINS} times by itself, its result popup showed what it paid, and the ledger = before − ${BET} + what it won`,
      opened.pressed === 'pressed' && opened.step?.freeGameTotal === FREE_SPINS && freeRequests === FREE_SPINS
      && played?.status === 2 && played.totalBet === BET && Boolean(result) && digits(result.spins) === FREE_SPINS
      && gold() === opened.before - BET + played.won && Boolean(freeWallet),
      { step: opened.step ? { id: opened.step.id, freeGameTotal: opened.step.freeGameTotal, lastEvent: Object.keys(opened.step.lastEvent ?? {}) } : null,
        freeRequests, books: played, popup: result, ledger: gold(), wallet: (freeWallet ?? await slot(page)).wallet });
    const freeSession = sessionId;

    // 7. The jackpot, ordered. The pop pays the pool as this spin leaves it: what it held before plus this spin's own share of
    // its stake. The session's own won is more than that when the same spin also pays lines (HOP-DONG-WITCHER.md §5: winAmount
    // of the frame carries both), so the two are read apart.
    const poolBefore = pool(BET_LEVEL);
    const popAmount = poolBefore + Math.floor((BET * contributionBp(BET_LEVEL)) / 10_000);
    order(ORDER.jackpot, GRAND);
    const popped = await spinThrough(page, 'jackpot');
    const jackpotSession = popped.step?.id ?? null;
    const popBooks = jackpotSession ? await until(() => { const row = sessionOf(jackpotSession); return row?.status === 2 ? row : null; }, 60_000, 500) : null;
    const won = popBooks?.won ?? 0;
    // The cutscene turns its node on before it fills its amount, and closes itself afterwards: keep the last amount it showed
    // rather than the first frame of it, and wait for the pop.
    let effect = null;
    await until(async () => { const s = await slot(page); if (s?.jackpotEffect?.win) effect = s.jackpotEffect; return digits(effect?.win) === popAmount ? effect : null; }, 60_000, 100);
    const popWallet = await until(async () => { const s = await slot(page); return s.wallet === walletLabel(gold()) ? s : null; }, 60_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `witcher-${cfg.portal}-jackpot.png`) });
    const jpInfo = popped.step?.lastEvent?.normalGameResult?.jpInfo ?? null;
    rec.step('the jackpot an operator ordered: jpInfo on the last event, the pop\'s own cutscene with the amount, the pool back at exactly its seed, the ledger up by the whole win',
      popped.pressed === 'pressed' && jpInfo === `0;${popAmount}.00` && popAmount >= seeded && Boolean(effect) && digits(effect.win) === popAmount
      && popped.step?.winJackpotAmount === popAmount && won >= popAmount && pool(BET_LEVEL) === seedOf(BET_LEVEL)
      && gold() === popped.before - BET + won && Boolean(popWallet),
      { jpInfo, pop: popAmount, poolBefore, books: popBooks, cutscene: effect, pool: pool(BET_LEVEL), seed: seedOf(BET_LEVEL),
        ledger: gold(), wallet: (popWallet ?? await slot(page)).wallet });

    // 8. The bet history.
    const total = sessionsPlayed();
    const settings = await ev(page, () => window.__slot.settings());
    await page.waitForTimeout(1_500);
    const restFrom = rec.rest.length;
    const opened8 = await ev(page, () => window.__slot.betHistoryOpen());
    const rows = await until(async () => { const r = await ev(page, () => window.__slot.betRows()); return r.length === Math.min(total, 7) ? r : null; }, 30_000);
    const spinsRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpins');
    const newest = rows?.[0];
    const freeRow = rows?.find((r) => String(r.id) === String(freeSession));
    const jackpotRow = rows?.find((r) => String(r.id) === String(jackpotSession));
    await page.screenshot({ path: path.join(cfg.artifacts, `witcher-${cfg.portal}-history.png`) });
    rec.step('the bet history popup: its rows are the books\' sessions, 243 ways on each, the free game\'s row and the pop\'s row carrying their own dots',
      settings === 'pressed' && opened8 === 'pressed' && Boolean(rows) && spinsRest?.http === 200
      && newest?.lines === '243' && digits(newest.totalBet) === BET
      && freeRow?.dots.free === true && jackpotRow?.dots.jackpot === true,
      { settings, opened: opened8, rows, total, rest: spinsRest ?? null });
    const pressedDetail = await ev(page, (id) => window.__slot.pressDetail(id), jackpotSession);
    const detail = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      return digits(d?.summary?.totalWin) === won ? d : null;
    }, 30_000);
    const summaryRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpinSummary');
    await page.screenshot({ path: path.join(cfg.artifacts, `witcher-${cfg.portal}-detail.png`) });
    rec.step('the pop\'s row opened: getHistoryUserSpinSummary answered and its summary page says the session, what it won and that the pop is what paid it',
      pressedDetail === 'pressed' && detail?.shown === true && String(detail.session) === String(jackpotSession)
      && summaryRest?.http === 200 && digits(detail.summary.kinds?.JACKPOT) === popAmount && digits(detail.summary.totalWin) === won
      // "#" + the last eight of the play session (SlotHistorySummary9985.updateData).
      && String(detail.summary.session ?? '').endsWith(String(jackpotSession).slice(-8)),
      { pressed: pressedDetail, detail, summary: summaryRest ?? null, won, pop: popAmount });
    // The next page is one spin of the session: that is what asks for getHistoryUserSpinDetails.
    const detailFrom = rec.rest.length;
    const pressedNext = await ev(page, () => window.__slot.detailNext());
    const stepPage = await until(async () => { const d = await ev(page, () => window.__slot.betDetail()); return d?.rows > 0 ? d : null; }, 30_000);
    const detailsRest = rec.rest.find((r, i) => i >= detailFrom && r.path === '/history/getHistoryUserSpinDetails');
    rec.step('the detail\'s next page: getHistoryUserSpinDetails answered and the page of one spin is drawn',
      pressedNext === 'pressed' && detailsRest?.http === 200 && Boolean(stepPage) && stepPage.page === 0,
      { pressed: pressedNext, details: detailsRest ?? null, page: stepPage ?? null });
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.betDetailClose));
    await page.waitForTimeout(800);
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.betHistoryClose));
    await page.waitForTimeout(1_200);

    // 9. The jackpot history.
    const jackpotFrom = rec.rest.length;
    const opened9 = await ev(page, () => window.__slot.jackpotHistoryOpen());
    const jackpotHistory = await until(async () => {
      const v = await ev(page, () => window.__slot.jackpotRows());
      return v?.shown && (v.rows.length > 0 || v.labels.length > 0) ? v : null;
    }, 30_000);
    const jackpotRest = rec.rest.find((r, i) => i >= jackpotFrom && r.path === '/jackpothistory/slot');
    await page.screenshot({ path: path.join(cfg.artifacts, `witcher-${cfg.portal}-jackpothistory.png`) });
    const shows = JSON.stringify(jackpotHistory?.labels ?? []);
    rec.step('the jackpot history popup: jackpothistory/slot answered, the pop listed with its amount and the player\'s own name, a full page with the crowd\'s pops',
      opened9 === 'pressed' && jackpotRest?.http === 200 && jackpotHistory?.empty === false
      // The jackpot history lists the POP, not what the whole spin paid.
      && shows.includes(popAmount.toLocaleString('en-US')) && shows.includes(displayName) && jackpotHistory.labels.length >= 6,
      { opened: opened9, rest: jackpotRest ?? null, history: jackpotHistory, pop: popAmount, displayName });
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
    const labelled = await until(async () => {
      const s = await ev(page, () => window.__slot.state()).catch(() => null);
      return s?.labels.some((l) => digits(l) === ledger) ? s : null;
    }, 30_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `witcher-${cfg.portal}-lobby.png`) });
    rec.step('out through the back button: the lobby again, its label = the ledger',
      left === 'pressed' && Boolean(lobby) && Boolean(labelled), { left, labels: labelled?.labels ?? lobby?.labels ?? null, ledger });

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
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `witcher-${cfg.portal}-failed.png`) }).catch(() => {});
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
];
if (seen.logDeviceTable) checks.push(['the build of the LD1 excuse serves the table reviewed', seen.logDeviceTable.same, seen.logDeviceTable]);
if (lobbySeen.lobbyJackpotTable) checks.push(['the build of the JP1 excuse serves the table reviewed', lobbySeen.lobbyJackpotTable.same, lobbySeen.lobbyJackpotTable]);
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, cc30: messages, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-witcher-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  cc30: messages,
  lobbyJackpotFrames: frames.filter((f) => f.cmd === 10_000).map((f) => ({ atMs: f.atMs, socket: f.socket, direction: f.direction, JsKt: f.body?.JsKt ?? null, gids: [...new Set((f.body?.Js ?? []).map((row) => row.gid))] })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-witcher-flow`);
process.exit(ok ? 0 : 1);
