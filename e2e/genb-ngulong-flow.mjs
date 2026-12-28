#!/usr/bin/env node
// Ngũ Long — "5 Dragon" (the lobby's tile kts_9987, the game 627 in the books; docs/cong/go88/HOP-DONG-NGU-LONG.md) through a gen B
// portal's client: the patched web build, on the site e2e/genb-local.mjs makes (phase ngulong-flow), in a phone's Chromium held
// landscape, driven through the client's own components, as e2e/genb-witcher-flow.mjs drives The Witcher. The second Ktek slot and the
// second of variant A, and the first with MORE THAN ONE pool: its ten are keyed by the EXTRA bet level, not the bet level
// (HOP-DONG-NGU-LONG.md §7), and its free game is not handed out — the player picks one of seven dragons for it.
//   1. 627's switch opened on this run's database (the worker's game-switch); logged in through the login popup; the lobby's balance =
//      the ledger's
//   2. the lobby's keyed jackpot frame (10000, JsKt): kts_9987 carries THREE keys — FDRAGON_JP_3/4/5_GRAND — each the ledger's pool of
//      that extra level, which is what the client's own jackpotConfig default asks for (HOP-DONG-NGU-LONG.md §7)
//   3. the tile kts_9987: the bundle ktek_slot_9987 and its scene g9987; the cc30 socket on the site (socket.io 2, /socket.io/), the
//      join answered with mBet and eBet = the two ladders and metaDataUser.currentWalletAmount = the ledger; the channel's jud with ten
//      pools; the game's own GRAND and MAJOR labels = the two pools of the extra level the scene opens at
//   4. a paid spin that pays nothing, as an operator orders it: client-normal-spin-request {betId} answered by state-updated, the
//      session in the books, the ledger = before − the total bet, the wallet label = the ledger
//   5. two spins the server draws by itself: two more sessions, the ledger = the books
//   6. the free game, ordered: the paid spin owes a pick (extend.fsor), the player presses a dragon (client-free-spin-option-request),
//      the client plays the spins it granted by itself, a retrigger asks for another dragon, the result popup shows what it paid
//   7. the jackpot, ordered: GRAND popped, its cutscene with the amount — tapped away, as a player must: it closes by itself only on
//      auto-spin — jpInfo on the last event, the pool back at exactly its seed, and the ledger up by the pop
//   8. the bet history popup (history/getHistoryUserSpins) and the detail of the pop's row (…Summary, then …Details on "next")
//   9. the jackpot history popup (jackpothistory/slot): the pop's row, its amount
//  10. out through the back button: the lobby again, the balance label = the ledger
//  11. the money: every transaction of the family (reference kind 25) sums to zero, and the ledger = the grant − every total bet + every win
// Every step demands no CSP violation, no uncaught error, no request to another origin, no HTTP 5xx, every socket on the site.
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
  console.error('genb-ngulong-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';

const GAME = 627;
const TILE = 'kts_9987';
const SERVICE = '9987';
const PREFIX = 'FDRAGON_JP_'; // Config9987.js JP_PREFIX_EVENT
// The three keys the tile's own label reads, the client's jackpotConfig default (Lobby/jackpotConfig.json): the GRAND pools of the
// extra levels 3, 4 and 5. The lobby's jackpot TABLE shows two of them; the tile's label is this list (HOP-DONG-NGU-LONG.md §7).
const LOBBY_KEYS = [3, 4, 5].map((level) => `${PREFIX}${level}_GRAND`);
// Config9987.js STEPS, the five bet levels at the lowest extra level, as Cc30SlotFrame.Ladder writes them in mBet.
const LADDER = '1;250,2;2500,3;10000,4;50000,5;250000';
// Config9987.js EXTRA_BET_STEPS, as the same writer puts them in eBet. The client builds gSlotDataStore.extraBetList out of this one
// and reads it on EVERY spin click (T505/MainGameWriter9987.js:508-513): a join without eBet throws before the spin leaves the page.
const EXTRA_LADDER = '1;1,2;2,3;4,4;6,5;10';
const COINS = [5, 50, 200, 1_000, 5_000]; // NguLongGame.Ladder's coin of each bet level
const EXTRA = [50, 100, 200, 300, 500]; // and its coins at each extra level (Config9987.js EXTRA_BET_STEPS × TOTAL_BET_CREDIT 50)
// What a betId of two characters stakes: the bet level's coin times the extra level's count of them (CoinBet.TotalBet).
const stakeOf = (betId) => COINS[Number(betId[0]) - 1] * EXTRA[Number(betId[1]) - 1];
const JACKPOT_CHANNEL = `presence-${SERVICE}-jackpot`;
const JACKPOT_NAMESPACE = `/p-${SERVICE}-jackpot`;
// game.cc30_slot_force kinds (Games.Slots.NguLong.NguLongOrders) and the tiers a pop names (JackpotTier).
const ORDER = { jackpot: 1, freeGame: 2, nothing: 3 };
const GRAND = 4;
const MAJOR = 3;
// The wire's own names, variant A: long (HOP-DONG-NGU-LONG.md §3).
const JOIN_REQUEST = 'client-join-game-request';
const SPIN_REQUEST = 'client-normal-spin-request';
const FREE_REQUEST = 'client-free-spin-request';
const OPTION_REQUEST = 'client-free-spin-option-request';
const JOIN_RESULT = 'client-join-game-result';
const STATE_UPDATED = 'state-updated';
const JACKPOT_UPDATED = 'jud';
const CC30_REST = ['/history/getHistoryUserSpins', '/history/getHistoryUserSpinSummary', '/history/getHistoryUserSpinDetails', '/jackpothistory/slot'];
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const displayName = query(`SELECT display_name FROM identity.player WHERE id = ${playerId}`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
// What a pool of this EXTRA level and tier holds, as a player is shown it (Cc30SlotPoolReader reads it the same way).
const pool = (level, tier) => Number(query(
  `SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.cc30_slot_pool AS p
     LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
    WHERE p.game_id = ${GAME} AND p.bet_level = ${level} AND p.tier = ${tier}`));
const seedOf = (level, tier) => Number(query(`SELECT seed FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${level} AND tier = ${tier}`));
const contributionBp = (level, tier) => Number(query(`SELECT contribution_bp FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${level} AND tier = ${tier}`));
const poolRows = () => Number(query(`SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = ${GAME}`));
const sessionOf = (publicId) => {
  const row = query(`SELECT id, total_bet, won, status, version, pool_level, coalesce(next_command::text, '') FROM game.cc30_slot_session WHERE public_id = '${publicId}'`);
  if (!row) return null;
  const [id, totalBet, won, status, version, poolLevel, next] = row.split('|');
  return { id: Number(id), totalBet: Number(totalBet), won: Number(won), status: Number(status), version: Number(version), poolLevel: Number(poolLevel), next };
};
const sessionsPlayed = () => Number(query(`SELECT count(*) FROM game.cc30_slot_session WHERE player_id = ${playerId} AND game_id = ${GAME}`));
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
const order = (kind, tier = null) => query(
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e-ngulong')`);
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
// 🔴 This game's wallet label carries the WHOLE number ("5,000,000"), not the short form The Witcher's does: 9987 keeps
// utils.formatWalletMoney for the coin of a bet (T504/Bet9987.js:64) and writes the wallet with the digits all there - measured on
// the hitclub-2612 build, 2026-12-27. So the wallet is read by its digits, as the bet and jackpot labels are.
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

// ------------------------------------------------------------------------------------------------ in the page
function installHelpers() {
  // The scene's own node paths (g9987L.fire of both clients): what a player reads and what a player presses.
  const AT = {
    wallet: 'Canvas/g9987/GUI/WalletPrefab/RealWallet',
    win: 'Canvas/g9987/GUI/WinAmountPrefab/Label',
    totalBet: 'Canvas/g9987/GUI/TotalBetBG/TotalBet',
    betDenom: 'Canvas/g9987/GUI/BetPrefab/BetDenomBG/BetDenom',
    extraBet: 'Canvas/g9987/GUI/ExtraBet/ExtraBetValue',
    grand: 'Canvas/g9987/MainGamePrefab/UI_NoScale/JackpotRender/Grand/Label',
    major: 'Canvas/g9987/MainGamePrefab/UI_NoScale/JackpotRender/Major/Label',
    spin: 'Canvas/g9987/MainGamePrefab/NormalSpinButtonGroup/SlotButtonPrefab/SpinBtn',
    freeSpinsLeft: 'Canvas/g9987/FreeGamePrefab/FreeSpinButtonGroup/SpinTimesPrefab/TotalFreeSpin',
    option: 'Canvas/g9987/Cutscene/FreeGameOption',
    freeResult: 'Canvas/g9987/Cutscene/FreeGameResult',
    freeResultWin: 'Canvas/g9987/Cutscene/FreeGameResult/Panel/Money',
    freeResultClose: 'Canvas/g9987/Cutscene/FreeGameResult/QuickButton',
    jackpotWin: 'Canvas/g9987/Cutscene/JackpotWin',
    jackpotWinAmount: 'Canvas/g9987/Cutscene/JackpotWin/winInfo/FrameWinAmount/WinAmount/Label',
    // The full-screen button over the cutscene ("BẤM ĐỂ DỪNG"): the player taps it to end the count-up.
    jackpotWinTap: 'Canvas/g9987/Cutscene/JackpotWin/gradiant',
    settings: 'Canvas/g9987/GUI/SettingPrefab/BlockButton',
    betHistoryBtn: 'Canvas/g9987/GUI/SettingPanel/Body/Buttons/BetHistory',
    jackpotHistoryBtn: 'Canvas/g9987/GUI/SettingPanel/Body/Buttons/JackpotHistory',
    settingsBack: 'Canvas/g9987/GUI/SettingPanel/Body/BackBtn',
    jackpotHistory: 'Canvas/g9987/GUI/JackpotHistory',
    jackpotHistoryClose: 'Canvas/g9987/GUI/JackpotHistory/Panel/ControlPanel/Close',
    back: 'Canvas/g9987/GUI/BackToLobbyPrefab/Button',
    toast: 'Canvas/g9987/toast/stateText',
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
      return n === s;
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
    // ---- Ngũ Long's scene: its own director (T503/Director9987.js) and the store the server's session lands in
    // (T503/DataStore9987.js - node.gSlotDataStore.playSession is the state-updated body itself).
    director() { return this.live('Director9987'); },
    ngulong() {
      const d = this.director();
      if (!d) return null;
      const store = d.node.gSlotDataStore || {};
      const session = store.playSession || {};
      const bet = store.slotBetDataStore && store.slotBetDataStore.data ? store.slotBetDataStore.data : {};
      const jp = this.live('Jackpot9987');
      const spin = this.nodeAt(AT.spin);
      const spinButton = spin && spin.getComponent(cc.Button);
      const last = session.lastEvent || {};
      const result = last.normalGameResult || last.freeGameResult || null;
      return {
        ready: Boolean(d.readyToPlay), trialMode: Boolean(d.trialMode), mode: store.currentGameMode || null,
        wallet: this.labelAt(AT.wallet), win: this.labelAt(AT.win), totalBet: this.labelAt(AT.totalBet),
        betDenom: this.labelAt(AT.betDenom), extraBet: this.labelAt(AT.extraBet),
        grandLabel: this.labelAt(AT.grand), majorLabel: this.labelAt(AT.major),
        currentBetData: bet.currentBetData ?? null, currentExtraBetData: bet.currentExtraBetData ?? null,
        steps: bet.steps ?? null, extraSteps: bet.extraSteps ?? null,
        // The client keeps its pools by what is left of a key once JP_PREFIX_EVENT is cut: "<extra level>_GRAND" and
        // "…_MAJOR" (T504/Jackpot9987.js:36-58 reads jackpotData[step + "_" + name]).
        jackpotKeys: jp && jp.jackpotData ? Object.keys(jp.jackpotData).sort() : null,
        jackpotData: jp && jp.jackpotData ? { ...jp.jackpotData } : null,
        spinnable: Boolean(spinButton && spinButton.interactable && this.seen(spin)),
        sessionId: session.id ?? null, version: session.version ?? null, betId: session.betId ?? null,
        isFinished: session.isFinished ?? null, isTrialMode: session.isTrialMode ?? null,
        winAmount: session.winAmount ?? null, winJackpotAmount: session.winJackpotAmount ?? null,
        normalWin: session.normalGameWinAmount ?? null, freeWin: session.freeGameWinAmount ?? null,
        freeTotal: session.freeGameTotal ?? null, freeRemain: session.freeGameRemain ?? null,
        lastEvent: session.lastEvent ? Object.keys(session.lastEvent).sort() : null,
        jpInfo: result ? result.jpInfo ?? null : null,
        // extend.fsor says the session owes a pick, fgoi which dragon is in play (HOP-DONG-NGU-LONG.md §4).
        owesOption: Boolean(session.extend && session.extend.fsor),
        dragon: session.extend ? session.extend.fgoi ?? null : null,
        optionShown: this.shownAt(AT.option),
        freeResult: this.shownAt(AT.freeResult) ? { win: this.labelAt(AT.freeResultWin) } : null,
        jackpotWin: this.shownAt(AT.jackpotWin) ? { win: this.labelAt(AT.jackpotWinAmount) } : null,
        freeLeft: this.labelAt(AT.freeSpinsLeft),
        toast: this.labelAt(AT.toast),
      };
    },
    spin() { return this.pressAt(AT.spin); },
    // The dragon chooser: seven option nodes made from OptionPrefab9987, each an OptionController9987 whose button answers with the
    // option it was attached with (T507/FreeGameOption9987.js:127-149, T507/OptionController9987.js:70-84). Option N is the Nth.
    dragons() {
      const view = this.live('FreeGameOption9987');
      if (!view || !view.listOptions) return null;
      return view.listOptions.map((node, i) => {
        const c = node.getComponent('OptionController9987');
        const b = node.getComponent(cc.Button);
        return { option: i + 1, canClick: Boolean(c && c.canClick), pressable: Boolean(b && b.interactable && this.seen(node)) };
      });
    },
    pressDragon(option) {
      const view = this.live('FreeGameOption9987');
      if (!view || !view.listOptions || !view.listOptions[option - 1]) return 'no chooser';
      if (!view.isReady || view.clicked) return `not ready (isReady ${Boolean(view.isReady)}, clicked ${Boolean(view.clicked)})`;
      const node = view.listOptions[option - 1];
      const b = node.getComponent(cc.Button);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no button';
    },
    settings() { return this.pressAt(AT.settings); },
    betHistoryOpen() { return this.pressAt(AT.betHistoryBtn); },
    jackpotHistoryOpen() { return this.pressAt(AT.jackpotHistoryBtn); },
    betRows() {
      return this.all('BetCellHistory9987').filter((c) => c.isValid && this.seen(c.node)).map((c) => ({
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
    pressDetail(id) {
      const cell = this.all('BetCellHistory9987').find((c) => c.isValid && this.seen(c.node) && String(c.playSessionId) === String(id));
      if (!cell) return 'no row';
      const b = cell.detailBtn && cell.detailBtn.getComponent(cc.Button);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no detail button';
    },
    betDetail() {
      const v = this.live('BetDetailHistory9987');
      if (!v || !this.seen(v.node)) return null;
      // A row opens on its SUMMARY page, which is the game's own component (T502/SlotHistorySummary9987.js): "#" + the last eight of
      // the session, what it won, and one line a kind (HOP-DONG-NGU-LONG.md §6).
      const sum = this.live('SlotHistorySummary9987');
      const said = (label) => (label && label.node && label.node.activeInHierarchy ? label.string : null);
      const kinds = sum && sum.content ? Object.fromEntries(sum.content.children.filter((n) => n.active).map((n) => {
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
      const v = this.live('BetDetailHistory9987');
      const b = v && v.nextBtn ? v.nextBtn.getComponent(cc.Button) : null;
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no next button';
    },
    closeBetHistory() {
      const v = this.live('BetHistory9987');
      const b = v && v.closeBtn ? v.closeBtn.getComponent(cc.Button) : null;
      if (b) return this.press(b) ? 'pressed' : 'not pressable';
      // Whatever the popup calls its close, the overlay behind it closes it too.
      return this.pressHandler('onClickClose') ? 'pressed' : 'no close button';
    },
    jackpotRows() {
      const v = this.live('JackpotHistory');
      if (!v || !this.shownAt(AT.jackpotHistory)) return null;
      const cells = this.all('JackpotCellHistory9987').filter((c) => c.isValid && this.seen(c.node));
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
const slot = (page) => ev(page, () => window.__slot.ngulong());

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

// The keyed jackpot frame the lobby is told (10000 with JsKt): what the tile kts_9987 shows, read from the wire itself.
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

// A session of the free game, played to its end as a player plays it: whenever it owes a pick the chooser is answered with a dragon
// (a retrigger asks for one again, HOP-DONG-NGU-LONG.md §5), and in between the client asks for its free spins by itself.
async function playFreeGame(page, publicId, dragon) {
  const picks = [];
  const finished = await until(async () => {
    const row = sessionOf(publicId);
    if (row?.status === 2) return row;
    const chooser = await until(async () => {
      const s = await slot(page).catch(() => null);
      if (!s) return null;
      if (sessionOf(publicId)?.status === 2) return 'done';
      const ds = s.optionShown ? await ev(page, () => window.__slot.dragons()) : null;
      return ds?.some((d) => d.canClick && d.pressable) ? ds : null;
    }, 20_000, 500);
    if (chooser && chooser !== 'done') {
      const from = rec.cc30.length;
      const pressed = await ev(page, (n) => window.__slot.pressDragon(n), dragon);
      const asked = await until(() => cc30('out', OPTION_REQUEST, from)[0], 15_000);
      picks.push({ pressed, option: asked?.data?.option ?? asked?.data?.opt ?? null, granted: null });
    }
    return null;
  }, 300_000, 1_000);
  return { finished, picks };
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-ngulong', '--note', 'genb-ngulong-flow']);
  // Ten pools: five extra levels times GRAND and MAJOR (V1035), each at its seed before a spin is played.
  const rows = poolRows();
  const seeds = [1, 2, 3, 4, 5].flatMap((level) => [GRAND, MAJOR].map((tier) => ({ level, tier, held: pool(level, tier), seed: seedOf(level, tier) })));
  rec.step('627\'s switch opened on this run\'s database, its TEN pools seeded by the extra bet level (V1035)',
    switched.length > 0 && rows === 10 && seeds.every((p) => p.held === p.seed && p.seed > 0),
    { pools: rows, seeds });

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
    // 1. What the player came in with.
    const startedWith = await logIn(page);

    // 2. The lobby's keyed jackpot: the tile's THREE keys, the GRAND pools of the extra levels 3, 4 and 5.
    const keyed = await until(() => keyedJackpots(), 30_000, 500);
    const told = keyed?.tiles?.[TILE] ?? null;
    const want = Object.fromEntries(LOBBY_KEYS.map((key, i) => [key, pool(i + 3, GRAND)]));
    rec.step(`the lobby's keyed jackpot frame (10000, JsKt): ${TILE} carries the three keys ${LOBBY_KEYS.join(', ')} = the ledger's pools`,
      Boolean(told) && JSON.stringify(Object.keys(told).sort()) === JSON.stringify([...LOBBY_KEYS].sort())
      && LOBBY_KEYS.every((key) => told[key] === want[key]),
      { told, ledger: want, tiles: keyed?.tiles ? Object.keys(keyed.tiles) : null });

    // 3. The tile: the bundle, the scene, the cc30 socket, the join and the jackpot channel.
    const from = rec.cc30.length;
    const tile = await until(() => ev(page, (id) => { const o = window.__slot.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 30_000, 1_000);
    const shown = await until(async () => { const s = await slot(page).catch(() => null); return s?.ready ? s : null; }, 180_000, 500);
    const joinSent = cc30('out', JOIN_REQUEST, from)[0];
    const joined = cc30('in', JOIN_RESULT, from)[0];
    const join = joined?.data ?? null;
    const jackpotTold = await until(() => rec.cc30.find((m, i) => i >= from && m.direction === 'in' && m.ev === JACKPOT_UPDATED), 30_000);
    const socket = rec.sockets.find((s) => s.path === '/socket.io/');
    await page.screenshot({ path: path.join(cfg.artifacts, `ngulong-${cfg.portal}-open.png`) });
    rec.step(`the tile ${TILE}: the scene g9987 on the cc30 socket of the site; the join answered with mBet and eBet = the two ladders and the wallet the ledger holds`,
      Boolean(tile) && Boolean(shown) && socket?.host === cfg.host && Boolean(joinSent)
      && join?.extendData?.mBet === LADDER && join?.extendData?.eBet === EXTRA_LADDER
      && join?.extendData?.metaDataUser?.currentWalletAmount === gold()
      && join?.groupChannelName === JACKPOT_CHANNEL && shown.trialMode === false,
      { tile, socket: socket ?? null, sent: joinSent?.data ?? null, join, screen: shown });

    // The ten pools on the channel, and the two labels of the extra level the scene opens at.
    const openedAt = (await slot(page)).currentExtraBetData;
    const level = [1, 2, 4, 6, 10].indexOf(openedAt) + 1; // EXTRA_BET_STEPS: the multiplier back to its level
    const wantKeys = [1, 2, 3, 4, 5].flatMap((l) => [`${l}_GRAND`, `${l}_MAJOR`]).sort();
    const labelled = await until(async () => {
      const s = await slot(page);
      return digits(s.grandLabel) === pool(level, GRAND) && digits(s.majorLabel) === pool(level, MAJOR) ? s : null;
    }, 30_000);
    const screen = labelled ?? await slot(page);
    rec.step('the jackpot channel\'s jud: all ten pools, and the game\'s GRAND and MAJOR labels = the two of the extra level it opened at',
      jackpotTold?.namespace === JACKPOT_NAMESPACE && level >= 1 && Boolean(labelled)
      && JSON.stringify(screen.jackpotKeys) === JSON.stringify(wantKeys)
      && walletIs(screen.wallet, gold()),
      { jud: jackpotTold ? { namespace: jackpotTold.namespace, ch: jackpotTold.ch } : null, extraLevel: level,
        pools: { grand: pool(level, GRAND), major: pool(level, MAJOR) }, screen });

    // 4. A paid spin that pays nothing, ordered. The betId the client sends is the bet level's key and the extra level's; what it
    // stakes is read from the ladder, not written here, because the scene opens at the level the client chooses.
    order(ORDER.nothing);
    const blank = await spinThrough(page, 'nothing');
    const betId = blank.sent?.betId ?? null;
    const stake = betId ? stakeOf(betId) : null;
    const blankWallet = await until(async () => { const s = await slot(page); return walletIs(s.wallet, gold()) ? s : null; }, 30_000);
    rec.step(`a paid spin an operator ordered to pay nothing: ${SPIN_REQUEST} answered by ${STATE_UPDATED}, the session in the books, the ledger = before − the stake, the wallet label = the ledger`,
      blank.ready && blank.pressed === 'pressed' && /^[1-5][1-5]$/.test(betId ?? '') && blank.step?.serviceId === SERVICE
      && blank.step?.betId === betId && blank.step?.isTrialMode === false && blank.step?.isFinished === true
      && blank.session?.totalBet === stake && blank.session.won === 0 && blank.session.status === 2
      // The session plays for the pool of its EXTRA level, not its bet level (HOP-DONG-NGU-LONG.md §7).
      && blank.session.poolLevel === Number(betId[1])
      && gold() === blank.before - stake && Boolean(blankWallet),
      { sent: blank.sent, betId, stake, step: blank.step ? { id: blank.step.id, version: blank.step.version, betId: blank.step.betId, isFinished: blank.step.isFinished } : null,
        books: blank.session, ledger: gold(), wallet: (blankWallet ?? await slot(page)).wallet });

    // 5. Two spins the server draws by itself.
    const drawnBefore = gold();
    const drawn = [];
    for (const round of [1, 2]) drawn.push(await spinThrough(page, `drawn ${round}`));
    const paid = drawn.reduce((sum, s) => sum + (s.session?.won ?? 0), 0);
    const staked2 = drawn.reduce((sum, s) => sum + (s.session?.totalBet ?? 0), 0);
    const drawnWallet = await until(async () => { const s = await slot(page); return walletIs(s.wallet, gold()) ? s : null; }, 30_000);
    rec.step('two spins the server drew by itself: two sessions in the books, the ledger = before − their bets + what they paid',
      drawn.every((s) => s.pressed === 'pressed' && s.session?.status === 2 && s.session.totalBet === stake)
      && gold() === drawnBefore - staked2 + paid && Boolean(drawnWallet),
      { sessions: drawn.map((s) => s.session), paid, ledger: gold(), wallet: (drawnWallet ?? await slot(page)).wallet });

    // 6. The free game, ordered: the paid spin owes a pick, the player presses a dragon, the client plays the spins it granted.
    const DRAGON = 7; // Lục Long: the fewest spins of the seven (6), so the flow waits the least (THIET-KE-SLOT-NGU-LONG.md §5)
    order(ORDER.freeGame);
    const freeFrom = rec.cc30.length;
    const opened = await spinThrough(page, 'free game');
    const sessionId = opened.step?.id ?? null;
    const owed = opened.step?.extend?.fsor ?? null;
    const free = sessionId ? await playFreeGame(page, sessionId, DRAGON) : { finished: null, picks: [] };
    const freeRequests = commandsSent(FREE_REQUEST, freeFrom);
    const result = await until(async () => { const s = await slot(page); return s?.freeResult ? s.freeResult : null; }, 60_000);
    const freeWallet = await until(async () => { const s = await slot(page); return walletIs(s.wallet, gold()) ? s : null; }, 60_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `ngulong-${cfg.portal}-freegame.png`) });
    const played = free.finished;
    rec.step(`the free game an operator ordered: the spin owed a pick (extend.fsor), the player pressed dragon ${DRAGON}, the client asked ${FREE_REQUEST} for every spin it granted, and the ledger = before − the stake + what it won`,
      opened.pressed === 'pressed' && owed === 1 && free.picks.length >= 1 && free.picks.every((p) => p.pressed === 'pressed')
      && free.picks[0].option === DRAGON && played?.status === 2 && played.totalBet === stake
      && freeRequests >= 6 && Boolean(result)
      && gold() === opened.before - stake + played.won && Boolean(freeWallet),
      { step: opened.step ? { id: opened.step.id, extend: opened.step.extend ?? null, lastEvent: Object.keys(opened.step.lastEvent ?? {}) } : null,
        picks: free.picks, freeRequests, books: played, popup: result, ledger: gold(), wallet: (freeWallet ?? await slot(page)).wallet });
    const freeSession = sessionId;
    // The result popup is closed by hand: it blocks the spin button behind it.
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.freeResultClose)).catch(() => null);
    await page.waitForTimeout(1_200);

    // 7. The jackpot, ordered: GRAND of the extra level the scene plays at. The pop pays the pool as this spin leaves it.
    const poolBefore = pool(level, GRAND);
    const popAmount = poolBefore + Math.floor((stake * contributionBp(level, GRAND)) / 10_000);
    order(ORDER.jackpot, GRAND);
    const popped = await spinThrough(page, 'jackpot');
    const jackpotSession = popped.step?.id ?? null;
    const popBooks = jackpotSession ? await until(() => { const row = sessionOf(jackpotSession); return row?.status === 2 ? row : null; }, 60_000, 500) : null;
    const won = popBooks?.won ?? 0;
    // The cutscene turns its node on before it fills its amount and closes itself afterwards: keep the last amount it showed.
    let effect = null;
    await until(async () => { const s = await slot(page); if (s?.jackpotWin?.win) effect = s.jackpotWin; return digits(effect?.win) === popAmount ? effect : null; }, 60_000, 100);
    // The cutscene does not close by itself: JackpotWinv2 finishes on its own only while the player is auto-spinning
    // (T313/JackpotWinv2.js:60-80), so a player taps it ("BẤM ĐỂ DỪNG", the button over the whole screen). Nothing of the win reaches
    // the wallet before that: _updateWinningAmountSync comes AFTER _showJackpotCutscene in the script, and the cutscene's own callback
    // is what runs the rest of it (MainGameWriter9987.js:260-306; T329/SlotGameDirector.js:702-714).
    const tapped = await until(() => ev(page, () => window.__slot.pressAt(window.__slot.AT.jackpotWinTap)).then((r) => r === 'pressed'), 30_000, 500);
    const popWallet = await until(async () => { const s = await slot(page); return walletIs(s.wallet, gold()) ? s : null; }, 60_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `ngulong-${cfg.portal}-jackpot.png`) });
    const jpInfo = popped.step?.lastEvent?.normalGameResult?.jpInfo ?? null;
    rec.step('the jackpot an operator ordered: jpInfo on the last event (the recorded server\'s key, its level left out), the cutscene with the amount, tapped away, the pool back at exactly its seed, the ledger up by the whole win',
      popped.pressed === 'pressed' && jpInfo === `${PREFIX}_GRAND;${popAmount}.00` && Boolean(effect) && digits(effect.win) === popAmount
      && popped.step?.winJackpotAmount === popAmount && won >= popAmount && pool(level, GRAND) === seedOf(level, GRAND)
      && gold() === popped.before - stake + won && tapped === true && Boolean(popWallet),
      { jpInfo, pop: popAmount, poolBefore, books: popBooks, cutscene: effect, tapped, pool: pool(level, GRAND), seed: seedOf(level, GRAND),
        ledger: gold(), wallet: (popWallet ?? await slot(page)).wallet });

    // 8. The bet history.
    const total = sessionsPlayed();
    const settings = await ev(page, () => window.__slot.settings());
    await page.waitForTimeout(1_500);
    const restFrom = rec.rest.length;
    const opened8 = await ev(page, () => window.__slot.betHistoryOpen());
    const rowsShown = await until(async () => { const r = await ev(page, () => window.__slot.betRows()); return r.length > 0 ? r : null; }, 30_000);
    const spinsRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpins');
    const newest = rowsShown?.[0];
    const freeRow = rowsShown?.find((r) => String(r.id) === String(freeSession));
    const jackpotRow = rowsShown?.find((r) => String(r.id) === String(jackpotSession));
    await page.screenshot({ path: path.join(cfg.artifacts, `ngulong-${cfg.portal}-history.png`) });
    rec.step('the bet history popup: its rows are the books\' sessions, the free game\'s row and the pop\'s row carrying their own dots',
      settings === 'pressed' && opened8 === 'pressed' && Boolean(rowsShown) && spinsRest?.http === 200
      && digits(newest.totalBet) === stake && freeRow?.dots.free === true && jackpotRow?.dots.jackpot === true,
      { settings, opened: opened8, rows: rowsShown, total, rest: spinsRest ?? null, stake });
    const pressedDetail = await ev(page, (id) => window.__slot.pressDetail(id), jackpotSession);
    const detail = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      return digits(d?.summary?.totalWin) === won ? d : null;
    }, 30_000);
    const summaryRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpinSummary');
    await page.screenshot({ path: path.join(cfg.artifacts, `ngulong-${cfg.portal}-detail.png`) });
    rec.step('the pop\'s row opened: getHistoryUserSpinSummary answered and its summary page says the session, what it won and that the pop is what paid it',
      pressedDetail === 'pressed' && detail?.shown === true && String(detail.session) === String(jackpotSession)
      && summaryRest?.http === 200 && digits(detail.summary.kinds?.JACKPOT) === popAmount && digits(detail.summary.totalWin) === won
      && String(detail.summary.session ?? '').endsWith(String(jackpotSession).slice(-8)),
      { pressed: pressedDetail, detail, summary: summaryRest ?? null, won, pop: popAmount });
    const detailFrom = rec.rest.length;
    const pressedNext = await ev(page, () => window.__slot.detailNext());
    const stepPage = await until(async () => { const d = await ev(page, () => window.__slot.betDetail()); return d?.rows > 0 ? d : null; }, 30_000);
    const detailsRest = rec.rest.find((r, i) => i >= detailFrom && r.path === '/history/getHistoryUserSpinDetails');
    rec.step('the detail\'s next page: getHistoryUserSpinDetails answered and the page of one spin is drawn',
      pressedNext === 'pressed' && detailsRest?.http === 200 && Boolean(stepPage),
      { pressed: pressedNext, details: detailsRest ?? null, page: stepPage ?? null });
    await ev(page, () => window.__slot.closeBetHistory());
    await page.waitForTimeout(1_200);

    // 9. The jackpot history.
    const jackpotFrom = rec.rest.length;
    const settings9 = await ev(page, () => window.__slot.settings());
    await page.waitForTimeout(1_200);
    const opened9 = await ev(page, () => window.__slot.jackpotHistoryOpen());
    const jackpotHistory = await until(async () => {
      const v = await ev(page, () => window.__slot.jackpotRows());
      return v?.shown && (v.rows.length > 0 || v.labels.length > 0) ? v : null;
    }, 30_000);
    const jackpotRest = rec.rest.find((r, i) => i >= jackpotFrom && r.path === '/jackpothistory/slot');
    await page.screenshot({ path: path.join(cfg.artifacts, `ngulong-${cfg.portal}-jackpothistory.png`) });
    const shows = JSON.stringify(jackpotHistory?.labels ?? []);
    rec.step('the jackpot history popup: jackpothistory/slot answered, the pop listed with its amount and the player\'s own name, a full page with the crowd\'s pops',
      opened9 === 'pressed' && jackpotRest?.http === 200 && jackpotHistory?.empty === false
      && shows.includes(popAmount.toLocaleString('en-US')) && shows.includes(displayName) && jackpotHistory.labels.length >= 6,
      { settings: settings9, opened: opened9, rest: jackpotRest ?? null, history: jackpotHistory, pop: popAmount, displayName });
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
    const labelledLobby = await until(async () => {
      const s = await ev(page, () => window.__slot.state()).catch(() => null);
      return s?.labels.some((l) => digits(l) === ledger) ? s : null;
    }, 30_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `ngulong-${cfg.portal}-lobby.png`) });
    rec.step('out through the back button: the lobby again, its label = the ledger',
      left === 'pressed' && Boolean(lobby) && Boolean(labelledLobby), { left, labels: labelledLobby?.labels ?? lobby?.labels ?? null, ledger });

    // 11. The money.
    const { bet: stakedAll, won: paidAll } = books();
    rec.step('the money: every transaction of the family sums to zero, and the ledger = what the player came in with − every total bet + every win',
      unbalanced() === 0 && sessionsPlayed() === total && stakedAll === total * stake && gold() === startedWith - stakedAll + paidAll,
      { unbalanced: unbalanced(), sessions: total, startedWith, staked: stakedAll, paid: paidAll, ledger: gold() });
  } finally {
    await browser.close();
  }
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `ngulong-${cfg.portal}-failed.png`) }).catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
}
const sockets = [...new Set(rec.sockets.map((s) => s.host))];
// No defect is excused here: the builds this phase runs on (released 26/12) carry the fixes for LD1 and JP1 that
// e2e/genb-witcher-flow.mjs still has to excuse on the older ones.
const checks = [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  ['no uncaught error', rec.pageErrors.length === 0 && rec.thrown.length === 0, [...rec.pageErrors, ...rec.thrown].slice(0, 5)],
  ['no request to another origin', rec.foreign.length === 0, rec.foreign.slice(0, 5)],
  ['no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5)],
  ['every REST answer HTTP 200', rec.rest.every((r) => r.http === 200), rec.rest.filter((r) => r.http !== 200).slice(0, 5)],
  ['every socket on the site', sockets.every((h) => h === cfg.host), sockets],
  ['every cc30 frame read', rec.decodeErrors.length === 0, rec.decodeErrors.slice(0, 5)],
];
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, cc30: messages, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-ngulong-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  cc30: messages,
  lobbyJackpotFrames: frames.filter((f) => f.cmd === 10_000).map((f) => ({ atMs: f.atMs, socket: f.socket, direction: f.direction, JsKt: f.body?.JsKt ?? null })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-ngulong-flow`);
process.exit(ok ? 0 : 1);
