#!/usr/bin/env node
// Sư Tử Hộ Vệ — "Guardian Lions Giga Reel" (the lobby's tile kts_9775, the game 634 in the books; docs/cong/go88/HOP-DONG-SU-TU-HO-VE.md)
// through a gen B portal's client: the patched web build, on the site e2e/genb-local.mjs makes (phase guardianlions-flow), in a phone's
// Chromium held landscape, driven through the client's own components (a button pressed by running its prefab clickEvents and emitting
// its click, as e2e/genb-thongo-flow.mjs presses one). The family's THIRD variant C — the short parameter names and the FLAT step
// (slotlib, not r011; KHAO-SAT-KTEK.md §3.2) — the widest bet ladder of the line (THIRTEEN levels, "1".."9" then "a".."d"), the first
// board of six reels by eight, and the second version whose extra bet BUYS the free round.
//   1. 634's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer
//      read from the test database); the lobby's balance = the ledger's
//   2. the lobby's keyed jackpot frame (10000, JsKt — SlotFrames.LobbyKeyedJackpots): kts_9775 carries the FOUR keys its tile reads
//      (9775_a_GRAND, 9775_b_GRAND, 9775_c_GRAND and 9775_d_GRAND, the four DEAREST levels), each the ledger's pool of that bet level
//   3. the tile kts_9775: the bundle ktek_slotv3_9775 and its scene g9775; the cc30 socket on the site (socket.io 2, /socket.io/), the
//      join (jg) answered with exD.mb = the ladder of thirteen, exD.eb = the two extra levels (🔴 without which the Buy Feature panel
//      prices a purchase at one ordinary spin), exD.ed = the three big-win rates and exD.metaDataUser.currentWalletAmount = the ledger;
//      the jackpot channel's jud with the thirteen pools; every part of the game a player must SEE is on screen, down the whole chain
//      of its parents; the wallet label = the ledger, the bet label = 1,000, the denom = 40, the lines = 40 and the jackpot label =
//      the pool of the bet level the scene opens at (the client draws jackpots[index] alone)
//   4. a paid spin that pays nothing, as an operator orders it: ng {bId:"10"} answered by state-updated FLAT (no service, no data),
//      48 cells on the wire whatever the board shows, the session in the books, the ledger = before − 1,000, the wallet label = the
//      ledger
//   5. two spins the server draws by itself: a paying spin earns a respin that grows the board, so each is played to the end of its
//      own chain — two more sessions, the ledger = the books
//   6. the free game, ordered: the paid chain opens it, and the player LEAVES in the middle of the round — the director is PAUSED the
//      moment each step lands, so the chain is walked one step at a time until a FREE spin has been played and the round cannot drain
//      itself while the books are read, then back to the lobby and in through the tile again. The join carries the open session as its
//      resume (s 2, ss 2, nm 2, fm "1:2", rScr 8 with nmBrSC beside it, the panel's mul, and both boards of 48), the client plays the
//      rest of the round out, the session is finished in the books and the ledger = before − 1,000 + what it won
//   7. the Buy Feature: the button a player sees, its panel, the price the server's own eb puts on it (9 × 1,000 = 9,000) — and the
//      purchase confirmed, which is an ordinary spin of bId "11". The free round it buys plays out and the ledger = before − 9,000 +
//      what it won
//   8. the jackpot, ordered: the paid spin opens a round whose lion collects Scatters until it holds twenty and pours the GRAND out —
//      the pop is in the books, it pays the pool as this spin left it (what it held plus this spin's own share of its stake), the pop's
//      own cutscene shows it, the pool is back at exactly its seed and the ledger is up by the whole win
//   9. the bet history popup (history/getHistoryUserSpins): its rows are the books' sessions, forty lines on each, the free game's row
//      carries its dot and the pop's row the jackpot's; the pop's row opened (history/getHistoryUserSpinSummary), the summary shown;
//      its next tab (history/getHistoryUserSpinDetails)
//  10. the jackpot history popup (jackpothistory/slot): the pop's row, its amount, the player's own name
//  11. out through the back button: the lobby again, the balance label = the ledger
//  12. the money: every transaction of the family (reference kind 25) sums to zero, and the ledger = what the player came in with −
//      every total bet + every win
// Every step demands no CSP violation, no uncaught error (the client's own throws, through cc._throw, among them), no request to
// another origin, no HTTP 5xx — and, at the end, that every symbol this run saw standing on a board drew its own picture.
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
  console.error('genb-guardianlions-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
// The build the site serves, as genb-local.mjs read it (build-info.json's commit, its table of sha256). Nothing is excused on it.
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';

const GAME = 634;
const TILE = 'kts_9775';
const SERVICE = '9775';
// The four keys the lobby's tile reads for this one, and the bet level each stands for (Cc30LobbyTiles: the four DEAREST levels, 10 to
// 13, which the client's four bet tabs name; the tile's own label is the last of them).
const LOBBY_KEYS = [[10, '9775_a_GRAND'], [11, '9775_b_GRAND'], [12, '9775_c_GRAND'], [13, '9775_d_GRAND']];
// The bet the run stakes. GameConfig9775 declares DEFAULT_BET "1" and DEFAULT_EXTRA_BET "0", so the scene opens at the first bet level
// and the ordinary extra level — a coin of 25, forty coins a spin: 1,000, betId "10" (the two keys joined).
const BET_LEVEL = 1;
const BET = 1_000;
const BET_ID = '10';
// A BOUGHT spin: the same bet level at the extra level the Buy Feature button stakes ("1"), nine ordinary spins
// (GuardianLionsGame.BoughtCoins = 9 × CoinsASpin).
const BOUGHT_ID = '11';
const BOUGHT = 9 * BET;
// The coin the first bet level is played at (GuardianLionsGame.Ladder: 25), which is what the bet bar's DenomLabel and a history
// row's betDenom both show - the spin's forty coins are its TotalCreditLabel, not its denom.
const COIN = 25;
const CREDIT = 40; // GuardianLionsSymbols.CoinsASpin: one coin a line of the short board, so a spin costs forty whatever it grows to
const LINES = 40; // GuardianLionsSymbols.LinesOnShortBoard: what a history row shows
// Cc30SlotFrame.Ladder of GuardianLionsGame.Ladder: thirteen levels, the tenth keyed "a" and the thirteenth "d" (BetLadder.KeyOf).
const LADDER = '1;1000,2;2000,3;3000,4;5000,5;10000,6;20000,7;30000,8;50000,9;100000,a;200000,b;300000,c;500000,d;1000000';
// 🔴 The two extra levels, each written as its multiple of the ordinary spin (GuardianLionsFrames.Extend): the Buy Feature panel prices
// a purchase as extraBets["1"] × mainBets[betKey], and a server that leaves eb out has the client charge one ordinary spin and send a
// command the server then refuses.
const EXTRA = '0;1,1;9';
const EXTEND = 'bw:10;50;100'; // GuardianLionsFrames.ExtendData: the three big-win rates, in total bets
const POOLS = 13; // one GRAND a bet level (V1081)
const SCATTERS_FOR_FREE = 5; // GuardianLionsSpin.ScattersForFreeGame: five Scatters open the round, and it runs that many spins
const REELS = 6;
const ROWS = 8;
const BOARD = REELS * ROWS; // GuardianLionsSymbols.Cells: what the wire always carries, whatever the board SHOWS
const SHORT_BOARD = 4; // the rows a paid spin deals; every respin adds one, and a free spin shows all eight
// 🔴 What a board on screen must at least NAME. It is not forty-eight and it is not twenty-four: neighbouring reels merge into
// GigaBlox blocks that show ONE symbol over four cells, the rows above the window are not drawn at all, and a board drawn before the
// first spin is the client's own random one. Two visits' counts are never compared (the lead, 28/12) - this floor says a board is
// really there, and the picture check at the end says it is right.
const MIN_CELLS = REELS;
const JACKPOT_CHANNEL = `presence-${SERVICE}-jackpot`;
const JACKPOT_NAMESPACE = `/p-${SERVICE}-jackpot`;
// game.cc30_slot_force kinds (Games.Slots.GuardianLions.GuardianLionsOrders) and the tier a pop names (JackpotTier.Grand).
const ORDER = { jackpot: 1, freeGame: 2, nothing: 3 };
const GRAND = 4;
// The wire's own names, variant C: short requests (Cc30SlotWire; slotlib's be map at L:7489-7504), long answers.
const JOIN_REQUEST = 'jg';
const SPIN_REQUEST = 'ng';
const FREE_REQUEST = 'fg';
const RESPIN_REQUEST = 'rg';
const JOIN_RESULT = 'client-join-game-result';
const STATE_UPDATED = 'state-updated';
const JACKPOT_UPDATED = 'jud';
// The four keys of the join's answer in this dialect (Cc30SlotDialect.Short); the resume rides under the player's own user id, which is
// the one key that is none of these.
const JOIN_KEYS = ['cId', 'cd', 'exD', 'jp', 'gCN'];
// The four REST routes of the cc30 slot family, as the door passes them (HOP-DONG-SU-TU-HO-VE.md §6).
const CC30_REST = ['/history/getHistoryUserSpins', '/history/getHistoryUserSpinSummary', '/history/getHistoryUserSpinDetails', '/jackpothistory/slot'];
// 🔴 Every symbol of this version draws from a SPRITE FRAME - there is no spine-only code as Thỏ Ngố has. The grid names ten
// (GuardianLionsSymbols.NameOf) and the client takes the first character of a cell's value as the frame's key
// (C/T489/SlotSymbolModule9775.ts:140 getSymbolName, :143-158 changeToStaticSymbol).
const DRAWN_SYMBOLS = ['2', '3', '4', '5', '6', '7', '8', '9', 'A', 'K'];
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
// Every pop of one session as the books hold it, oldest first. A round of this version pours the GRAND out ONCE - the lion stops
// drawing Scatters the moment it is full (GuardianLionsGame.FreeSpun: pops only while !session.Popped) - but what the pool paid is
// counted here all the same and never assumed.
const popsOf = (publicId) => {
  const rows = query(
    `SELECT t.version || '|' || t.jackpot_tier || '|' || (t.jackpot_won + t.boost)
       FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id
      WHERE s.public_id = '${publicId}' AND t.jackpot_tier IS NOT NULL ORDER BY t.version`);
  return rows === '' ? [] : rows.split('\n').map((row) => {
    const [version, tier, amount] = row.split('|');
    return { version: Number(version), tier: Number(tier), amount: Number(amount) };
  });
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
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e-lions')`);
const ordersWaiting = () => Number(query(`SELECT count(*) FROM game.cc30_slot_force WHERE game_id = ${GAME} AND player_id = ${playerId} AND status = 1`));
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
// A money label of this client, read as a player reads it: the plain number with its separators, or the SHORT form its formatter
// writes for a round thousand (the bet bar shows 1,000 as "1K"). Both are the same money; a label that says neither is not.
const moneyShown = (text, amount) => {
  const shown = String(text ?? '').replace(/\s/g, '');
  if (shown === '') return false;
  if (digits(shown) === amount) return true;
  const short = /^([0-9]+(?:[.,][0-9]+)?)([KMB])$/.exec(shown);
  if (!short) return false;
  const unit = { K: 1_000, M: 1_000_000, B: 1_000_000_000 }[short[2]];
  return Math.abs(Number(short[1].replace(',', '.')) * unit - amount) <= unit / 100;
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
  // The scene's own node paths (g9775L.fire and the prefabs of _frompack it holds places for; the same tree in g9775H and g9775-VI).
  // This version names almost nothing after itself: its UI hangs straight under the director, and its two popups are BetHistory and
  // JackpotHistoryPopup with no service suffix at all.
  const UI = 'Canvas/Director/UIManager';
  const MODE = 'Canvas/Director/GameMode';
  const POPUP = 'Canvas/Director/PopupControl';
  const CUT = 'Canvas/Director/CutsceneControl';
  const HISTORY = `${POPUP}/BetHistory/Container`;
  const AT = {
    wallet: `${UI}/Wallet/RealWallet`,
    trialWallet: `${UI}/Wallet/TrialWallet`,
    bet: `${UI}/Bet/TotalBetLabel`,
    denom: `${UI}/Bet/DenomLabel`,
    lines: `${UI}/Bet/TotalLineLabel`,
    credit: `${UI}/Bet/TotalCreditLabel`,
    extraBet: `${UI}/ExtraBet/ExtraBetLabel`,
    win: `${UI}/WinAmountPrefab`,
    jackpot: `${UI}/JackpotGroup/Jackpot/Grand`,
    freeSpinsLeft: `${UI}/FreeSpinButton/SpinButtonSpine/SpineBtnSpin/AnchorBone/FreeSpinTimes`,
    spin: `${UI}/NormalSpinButton`,
    freeSpin: `${UI}/FreeSpinButton/ButtonTouchArea`,
    // Every board of the GAME hangs under this one; the boards the bet history's detail draws hang under PopupControl.
    board: MODE,
    mainBoard: `${MODE}/MainGamePrefab/Board`,
    freeBoard: `${MODE}/FreeGamePrefab/Board`,
    freeProgress: `${MODE}/FreeGamePrefab/ProgressBarFreeManager`,
    mascotLeft: `${MODE}/MascotHolder/Mascot_Left`,
    mascotRight: `${MODE}/MascotHolder/Mascot_Right`,
    settings: `${UI}/SettingButton`,
    jackpotHistoryBtn: `${UI}/JackpotGroup/JackpotHistoryButton`,
    back: `${UI}/BackToLobbyButton/Button`,
    buyButton: `${UI}/BuyFeatureGroup/BuyFeatureButton`,
    buyPanel: `${UI}/BuyFeatureModule`,
    buyConfirm: `${UI}/BuyFeatureModule/Anchor/BtnConfirm`,
    buyCancel: `${UI}/BuyFeatureModule/Anchor/BtnCancel`,
    buyTotal: `${UI}/BuyFeatureModule/nodeBet/TotalBetLabel`,
    buyBet: `${UI}/BuyFeatureModule/nodeBet/DenomLabel`,
    intro: `${CUT}/IntroFreeGame`,
    introOverlay: `${CUT}/IntroFreeGame/Overlay`,
    jackpotEffect: `${CUT}/JackpotWin`,
    totalWin: `${CUT}/TotalWin`,
    totalWinOverlay: `${CUT}/TotalWin/Overlay`,
    winEffect: `${CUT}/WinEffect`,
    winEffectOverlay: `${CUT}/WinEffect/Overlay`,
    settingPanel: `${POPUP}/SettingPanel`,
    betHistoryBtn: `${POPUP}/SettingPanel/Container/Buttons/BetHistoryBtn`,
    betHistory: `${POPUP}/BetHistory`,
    betHistoryClose: `${HISTORY}/RecordView/ClosePopupBtn`,
    betDetail: `${HISTORY}/DetailView`,
    betDetailSession: `${HISTORY}/DetailView/SummaryView/Session`,
    betDetailTotal: `${HISTORY}/DetailView/SummaryView/ItemWinTotal/WinAmountLbl`,
    betDetailJackpot: `${HISTORY}/DetailView/SummaryView/GameMode/ItemWinJackpot/WinAmountLbl`,
    betDetailFree: `${HISTORY}/DetailView/SummaryView/GameMode/ItemWinFreeGame/WinAmountLbl`,
    betDetailBack: `${HISTORY}/DetailView/Controller/BackBtn`,
    betDetailNext: `${HISTORY}/DetailView/Controller/NextModeBtn`,
    jackpotHistory: `${POPUP}/JackpotHistoryPopup`,
    jackpotHistoryBack: `${POPUP}/JackpotHistoryPopup/container/ClosePopupBtn`,
  };
  const h = {
    AT,
    scene() { return window.cc && cc.director ? cc.director.getScene() : null; },
    cls(name) { try { return window.cc && cc.js ? cc.js.getClassByName(name) || null : null; } catch (e) { return null; } },
    // 🔴 What "the player sees it" means here: the node is on, and NO parent of it up to the live scene is transparent or flattened.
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
    under(node, root) { for (let n = node; n; n = n.parent) if (n === root) return true; return false; },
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
    // 🔴 The whole chain of parents of a node the player must see, each with what would hide it: a step that reads shown false says
    // WHICH parent put it out of sight instead of only that it is gone.
    chainAt(path) {
      const n = this.nodeAt(path);
      if (!n) return { path, found: false, shown: false, chain: [] };
      const chain = [];
      for (let p = n; p && p !== this.scene(); p = p.parent) {
        chain.push({ name: p.name, active: p.active, opacity: p.opacity, scaleX: Number(p.scaleX.toFixed(3)), scaleY: Number(p.scaleY.toFixed(3)) });
      }
      return { path, found: true, shown: this.seen(n), chain };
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
    // A component whether or not its node is on screen: a cutscene fades itself out when it is over and keeps what it was shown.
    any(name) { return this.all(name).find((x) => x.isValid) || null; },
    // What cc.Button does when a tap ends on it: its prefab's clickEvents, then 'click' on its node. A button the player cannot see is
    // never pressed here - that is the point of the check.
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
    // lobby's own banners open a game (BannerController.ts:56) - e2e/genb-flow.mjs's openGame.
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
    // /api/user/auth asking for a captcha (CaptchaManager.data.auth > 0).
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
    // ---- Sư Tử Hộ Vệ's scene: the shared slot-v3 base (scripts/T279…T309) with the version's own GameDataStore9775v3 ->
    // GameDataStore9775 -> GameDataStore. Nothing of this game is found by a name of its own but its two cutscene modules: the store by
    // its base class, the game logic through any module that holds it.
    store() { return this.live('GameDataStore'); },
    logic() {
      const s = this.scene();
      if (!s) return null;
      const held = s.getComponentsInChildren(cc.Component)
        .find((c) => c && c.isValid && c.gameLogic && typeof c.gameLogic.getDataModel === 'function');
      return held ? held.gameLogic : null;
    },
    models() { const g = this.logic(); return g ? g.getDataModel() : null; },
    // Every symbol standing on a board of the GAME - the paid one and the free round's, both under GameMode, and never the boards the
    // bet history's detail draws - with the picture it actually carries. A cell's value is "<name>" or "<name>-GS<n>" / "<name>-GE<n>"
    // for a GigaBlox block: the name is its FIRST CHARACTER and the frame comes from the resource manager keyed by it, except a GE cell,
    // which is the empty part of a block and is given NO frame at all (C/T489/SlotSymbolModule9775.ts:129-158).
    cells() {
      const board = this.nodeAt(AT.board);
      if (!board) return [];
      return this.all('SlotSymbolModule')
        .filter((c) => c.isValid && c.node && c.symbolValue && this.under(c.node, board))
        .map((c) => ({
          value: String(c.symbolValue),
          name: String(c.symbolValue)[0],
          gigaEmpty: String(c.symbolValue).indexOf('GE') >= 0,
          frame: c.sprite && c.sprite.spriteFrame ? (c.sprite.spriteFrame.name || '(unnamed)') : null,
          opacity: c.node.opacity,
          onScreen: c.node.activeInHierarchy,
        }));
    },
    lions() {
      const store = this.store();
      if (!store) return null;
      const cells = this.cells();
      const models = this.models() || {};
      const session = store.playSession || {};
      const wallet = models.WalletData && models.WalletData.wallets ? models.WalletData.wallets : {};
      const jackpot = models.JackpotData || {};
      const bet = models.BetData || {};
      const ui = models.UIManagerData || {};
      const spinButton = models.SpinButtonNormal || {};
      // The button's own component mirrors the model (SlotButtonNormal :50, :143) and starts at NORMAL, so it answers even before the
      // model has been written to once.
      const spinComp = this.live('SlotButtonNormal') || {};
      const stateNow = typeof spinButton.state === 'number' ? spinButton.state
        : (typeof spinComp.state === 'number' ? spinComp.state : null);
      return {
        ready: Boolean(this.shownAt(AT.spin)), trialMode: Boolean(store.isTrialMode), mode: store.currentGameMode ?? null,
        // The join's pools are the first thing the scene is given that it had nothing of before.
        joined: Boolean(jackpot.jackpots && Object.keys(jackpot.jackpots).length > 0),
        wallet: this.textAt(AT.wallet), win: this.textAt(AT.win), betLabel: this.textAt(AT.bet), denom: this.textAt(AT.denom),
        linesLabel: this.textAt(AT.lines), linesShown: this.shownAt(AT.lines), creditLabel: this.textAt(AT.credit),
        jackpotLabel: this.textAt(AT.jackpot), freeLeft: this.textAt(AT.freeSpinsLeft),
        walletModel: wallet['1'] ?? null, wallets: { ...wallet }, // WALLET_TYPE.NORMAL is 1, TRIAL 2 (slotlib :307)
        jackpotIndex: jackpot.index ?? null,
        jackpotKeys: jackpot.jackpots ? Object.keys(jackpot.jackpots).sort() : null,
        jackpots: jackpot.jackpots ? JSON.parse(JSON.stringify(jackpot.jackpots)) : null,
        betId: bet.currentBetId ?? session.betId ?? null, betKey: bet.betKey ?? null,
        spinState: spinButton.state ?? null, spinButtonState: spinComp.state ?? null,
        buyPanelOpen: ui.isBuyFeaturePanelOpen ?? null,
        // NORMAL (0) and HOVER (1) are both pressable (SlotButtonNormal :107); SPINNING, STOPPABLE and DISABLE are not. The trial
        // mode is read off the store, never off TrialModePrefab: that node stands active and empty until a trial round fills it.
        spinnable: Boolean(this.shownAt(AT.spin)) && !store.isTrialMode && (stateNow === null || stateNow === 0 || stateNow === 1),
        sessionId: session.id ?? null, version: session.version ?? null, sessionBetId: session.betId ?? null,
        isFinished: session.isFinished ?? null, isTrialMode: session.isTrialMode ?? null, state: session.state ?? null,
        winAmount: session.winAmount ?? null, winAmountPS: session.winAmountPS ?? null,
        jackpotWinAmount: session.jackpotWinAmount ?? null, jackpotList: session.jackpot ?? null,
        freeGame: session.freeGame ?? null, freeTotal: session.freeGameTotal ?? null, freeRemain: session.freeGameRemain ?? null,
        freeWin: session.freeGameWinAmount ?? null,
        // This version's own six, as its store renames them (C/T481/GameDataStore9775.ts:1172-1193 mapDataPS).
        rowSize: session.rowSizeCurrent ?? null, multiplier: session.Multiplier ?? null,
        collected: session.totalScatterCollect ?? null, gigaBlox: session.gigaBloxInfo ?? null,
        mergedReels: session.reelChoosenGigaReel ?? null, badges: session.multiplierInfo ?? null,
        jackpotCutscene: this.jackpotCutscene(),
        cells, cellsSeen: cells.filter((c) => c.onScreen).length,
        totalWin: this.shownAt(AT.totalWin) ? this.textsUnder(AT.totalWin) : null,
        winEffect: this.shownAt(AT.winEffect) ? this.textsUnder(AT.winEffect) : null,
      };
    },
    // The pop's own cutscene: the amount it was given and the label it counts up to. Its node is a prefab the director puts under
    // CutsceneControl/JackpotWin when the pop plays, so it is found by its component, not by a path. This version's pop extends the
    // family's own JackpotWinModule (assets/scripts/T482/JackpotWinModule9775.ts:20), and what it was given rides in `content`, which
    // BaseCutscene sets as the pop starts (T289/BaseCutscene.ts:44) and is null before that.
    jackpotCutscene() {
      const m = this.all('JackpotWinModule9775').find((c) => c.isValid) || this.all('JackpotWinModule').find((c) => c.isValid);
      if (!m) return null;
      const content = m.content || null;
      return {
        shown: this.seen(m.node), type: content ? (content.jackpotType || null) : null,
        value: content ? Number(content.jackpotValue ?? 0) : null,
        label: m._lbWinAmount ? m._lbWinAmount.string : null,
      };
    },
    // A button of the scene, pressed as a player presses it: the node the scene names, or - when the prefab puts the button a level
    // down - the one button on screen carrying that handler.
    pressBoth(path, handler) {
      const pressed = this.pressAt(path);
      if (pressed === 'pressed') return 'pressed';
      return this.pressHandler(handler) ? 'pressed' : pressed;
    },
    // The spin, as a player taps it: this version puts the cc.Button on NormalSpinButton itself, and its clickEvents run
    // SlotButtonNormal.onSpinClick.
    spin() { return this.pressBoth(AT.spin, 'onSpinClick'); },
    // ---- the Buy Feature, pressed exactly as a player does: the button beside the spin opens the panel (BuyFeatureButton
    // .onBtnBuyFeature emits OPEN_BUY_FEATURE_PANEL), and the panel's own confirm sends the purchase
    // (T259/BuyFeatureModule.ts:79-86 onBtnConfirm -> SEND_BUY_FEATURE_SPIN_REQUEST with the bet key and the extra key "1").
    buyOpen() { return this.pressBoth(AT.buyButton, 'onBtnBuyFeature'); },
    buyConfirm() { return this.pressBoth(AT.buyConfirm, 'onBtnConfirm'); },
    buyPanel() {
      const m = this.all('BuyFeatureModule').find((c) => c.isValid);
      const price = m && typeof m.getTotalExtraBet === 'function' ? Number(m.getTotalExtraBet()) : null;
      return {
        shown: this.shownAt(AT.buyPanel), button: this.chainAt(AT.buyButton), panel: this.chainAt(AT.buyPanel),
        confirm: this.chainAt(AT.buyConfirm),
        total: this.textAt(AT.buyTotal), bet: this.textAt(AT.buyBet), price,
        totalLabel: m && m.lbTotalBet ? m.lbTotalBet.string : null, betLabel: m && m.lbBetValue ? m.lbBetValue.string : null,
      };
    },
    // 🔴 What a player must SEE before the game can be called playable, each walked up its own chain of parents.
    onScreen() {
      // 🔴 Every one of these must be on screen. TotalLineLabel is NOT among them: this version keeps that node switched off and
      // shows its credits instead (the board's lines grow from forty to a hundred as it does), so it is only reported.
      const want = ['spin', 'wallet', 'bet', 'denom', 'credit', 'jackpot', 'board', 'mainBoard', 'buyButton', 'settings', 'back', 'jackpotHistoryBtn'];
      return { ...Object.fromEntries(want.map((key) => [key, this.chainAt(AT[key])])), lines: { ...this.chainAt(AT.lines), demanded: false } };
    },
    // The free round's button: SlotButtonFree listens for TOUCH_START on its touch area, not for a click (T298/SlotButtonFree.ts:24-26).
    // The round plays itself, so this is only for a build that waits for the player - and so are the three cutscene overlays, each of
    // which a player taps to get past.
    nudge() {
      const tapped = [];
      for (const key of ['introOverlay', 'totalWinOverlay', 'winEffectOverlay']) {
        if (this.pressAt(AT[key]) === 'pressed') tapped.push(key);
      }
      const n = this.nodeAt(AT.freeSpin);
      if (n && this.seen(n)) { n.emit(cc.Node.EventType.TOUCH_START); tapped.push('freeSpin'); return tapped; }
      const held = this.all('SlotButtonFree').find((c) => c.isValid && typeof c.onTouchStart === 'function');
      if (held) { held.onTouchStart(); tapped.push('freeSpin (held)'); }
      return tapped;
    },
    // ---- the two history popups. The bet history takes two presses (the settings panel, then its row); the jackpot history one, from
    // the bar itself (JackpotHistoryButton carries onClick, and the settings panel the same popup under onShowJackpotHistory).
    settings() { return this.pressBoth(AT.settings, 'showGameSettings'); },
    betHistoryOpen() { return this.pressBoth(AT.betHistoryBtn, 'onShowBetHistory'); },
    jackpotHistoryOpen() {
      const pressed = this.pressAt(AT.jackpotHistoryBtn);
      if (pressed === 'pressed') return 'pressed';
      return this.pressHandler('onShowJackpotHistory') ? 'pressed' : pressed;
    },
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
        // 🔴 The row is only usable once its own detail button stands there to be pressed: the list is drawn before its buttons are,
        // and a page closed and opened again takes over a second to put them back.
        detailButton: Boolean(c.detailBtn && c.detailBtn.activeInHierarchy && this.seen(c.detailBtn)),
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
    // The director stopped where it stands, and started again: how the player is taken out of a round the client would otherwise keep
    // playing while the books are read.
    freeze() { cc.director.pause(); return cc.director.isPaused(); },
    thaw() { cc.director.resume(); return !cc.director.isPaused(); },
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
  foreign: [], httpErrors: [], rest: [], htmlAnswers: [], sockets: [], console: [],
  boardArt: { seen: {}, values: {}, blank: [], wrong: [] },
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
// 🔴 How many COMMANDS of a kind the client has sent, counted by their own ids and never by the frames that carried them: a client
// whose answer is slower than about two seconds sends the same command again under the same cId, and the server answers it from the
// step it already wrote. The lead saw eight fg frames for seven spins on 631, with the money and the books both right. The short
// dialect names the id cId; the long one calls it commandId, and reading the wrong key counts every command as one.
const commandsSent = (request, from) => new Set(cc30('out', request, from).map((m) => m.data?.cId)).size;
const ev = (page, fn, arg) => page.evaluate(fn, arg);

// 🔴 The one check of this flow that looks at a PICTURE. Every symbol of this version draws from a sprite frame named
// 9775_<name>_6x6, keyed by that name in SymbolPrefab9775's symbolSfList; told a name whose key has no frame, updateSymbolFrame assigns
// null and only warns (L/T279/SlotSymbolModule.ts:274-279), so the cell goes blank with every frame, ledger and reconciliation check
// still green. Three cells are drawn otherwise, each on purpose:
//   - the empty part of a GigaBlox block (its value carries "GE") is given NO frame, so that the block's own top-left cell may be
//     drawn across all four (C/T489/SlotSymbolModule9775.ts:129-137, :147-149);
//   - a cell holding NOTHING: this client writes "E" in it, its own empty marker, which it reads back everywhere as "no symbol"
//     (C/T481/GameDataStore9775.ts:603-604 fills a whole matrix with it, :898 reads it as null) and draws with no frame;
//   - a Scatter the round has already spent wears 9775_A_11_disable (changeToDisableScatter, :186-189);
//   - a Wild inside a block wears 9775_K_NoText_6x6 (changeToWildNoText, :197-203).
// The blur set the reels spin on carries the SAME frame names, so the rule holds while they turn.
// A cell is only COMPLAINED about when it stays wrong: a symbol is given its new value a moment before its picture, and a board in the
// middle of a spin would otherwise read as broken. It counts on a board at rest - the spin button pressable - or once the same value
// has stood in the same place without its picture for WRONG_MS. An opacity of 0 is NOT a missing picture: a winning symbol hides its
// static frame while its effect runs (the lead, 28/12).
const WRONG_MS = 3_000;
const framesFor = (name) => {
  if (name === 'A') return [`${SERVICE}_A_6x6`, `${SERVICE}_A_11_disable`];
  if (name === 'K') return [`${SERVICE}_K_6x6`, `${SERVICE}_K_NoText_6x6`];
  return [`${SERVICE}_${name}_6x6`];
};
const EMPTY_CELL = 'E';
const holdsNothing = (cell) => cell.value === EMPTY_CELL || cell.gigaEmpty;
const ownPicture = (cell) => (holdsNothing(cell) ? cell.frame === null : framesFor(cell.name).includes(cell.frame));
// A screen as a STEP reports it: the board's hundred and sixty symbol modules are counted, never printed. Every read of them still
// goes through the board-art record, which is what the artifact keeps.
const brief = (screen) => (screen ? (({ cells, jackpots, ...kept }) => kept)(screen) : null);
const slot = async (page) => {
  const screen = await ev(page, () => window.__slot.lions());
  const { seen, values, blank, wrong } = rec.boardArt;
  (screen?.cells ?? []).forEach((cell, at) => {
    if (!cell.onScreen) { wrong[at] = null; return; }
    seen[cell.name] = (seen[cell.name] ?? 0) + 1;
    if (values[cell.name] === undefined) values[cell.name] = cell.value; // one value a name, so a name nobody expected says what it was
    if (ownPicture(cell)) { wrong[at] = null; return; }
    if (wrong[at]?.value !== cell.value) wrong[at] = { value: cell.value, since: rec.now(), told: false };
    const forMs = rec.now() - wrong[at].since;
    if (wrong[at].told || (!screen.spinnable && forMs < WRONG_MS) || blank.length >= 40) return;
    wrong[at].told = true;
    blank.push({ value: cell.value, name: cell.name, frame: cell.frame, opacity: cell.opacity, atMs: rec.now(), forMs, atRest: screen.spinnable });
  });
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

// The keyed jackpot frame the lobby is told (10000 with JsKt): what the tile kts_9775 shows, read from the wire itself.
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
  // The resume rides under the player's own user id - the one key of the result that is none the dialect names.
  const resumeKey = join ? Object.keys(join).find((k) => !JOIN_KEYS.includes(k)) : null;
  return { label, from, tile, scene: Boolean(scene), shown, joinSent: joinSent?.data ?? null, join, resume: resumeKey ? join[resumeKey] : null, resumeKey };
}

// How many cells of the board carry a symbol at all. A board no spin has dressed yet names FEWER than its own (a table of this family
// came back with sixteen of twenty on 9831), and a GigaBlox block of this one covers four cells with a single symbol, so a visit is held
// to a floor and never to a count: the first visit's number goes in the record beside it.
const namedCells = async (page) => {
  const seen = await ev(page, () => window.__slot.cells()).catch(() => []);
  return (seen ?? []).filter((c) => c.onScreen).length;
};

// A paid spin through the spin button: its request, the step it is answered with, and what the books hold of the session.
// freeze: the director is stopped the instant the step lands, so a chain the spin opened cannot play itself out while the books are
// read (the client asks rg and fg by itself).
async function spinThrough(page, label, freeze = false) {
  const ready = await until(async () => { const s = await slot(page); return s?.spinnable ? s : null; }, 60_000);
  // What the screen said last, so a step that never became pressable names the part that stood in the way.
  const screen = ready ?? await slot(page).catch(() => null);
  const from = rec.cc30.length;
  const before = gold();
  const pressed = await ev(page, () => window.__slot.spin());
  // 🔴 Generous budgets, because this machine carries several lanes: a database that answers nothing for half a minute is the
  // machine, not the server, and a step that gave up at twenty seconds would call that a defect (the lead, 28/12).
  const sent = await until(() => cc30('out', SPIN_REQUEST, from)[0], 45_000);
  const told = await until(() => cc30('in', STATE_UPDATED, from)[0], 120_000);
  const frozen = freeze ? await ev(page, () => window.__slot.freeze()) : false;
  // Variant C reads a step flat: the frame is the message's own data (Cc30SlotDialect.Short, NestsSteps false).
  const step = told?.data ?? null;
  const session = step?.id ? sessionOf(step.id) : null;
  return { label, ready: Boolean(ready), pressed, from, before, sent: sent?.data ?? null, step, session, frozen,
    screen: screen ? { spinShown: screen.ready, trialMode: screen.trialMode, spinState: screen.spinState, spinButtonState: screen.spinButtonState, mode: screen.mode } : null };
}

// The round plays itself: the client asks rg for every respin the board owes and fg for every free spin left. Some builds wait for the
// player's first tap, so a nudge is given when nothing has been asked for a while - the client's own path either way.
async function playOutRound(page, countFrom, tapFrom, sessionPublicId, timeoutMs) {
  const saidFrom = rec.console.length;
  let tapped = 0;
  let asked = -1;
  let quiet = 0;
  const finished = await until(async () => {
    const row = sessionOf(sessionPublicId);
    if (row?.status === 2) return row;
    const sent = commandsSent(FREE_REQUEST, tapFrom) + commandsSent(RESPIN_REQUEST, tapFrom);
    // It plays itself while the spins keep going out; the nudge is for a round that stands waiting for the player. A command sent
    // again under the same id is not progress, which is why this counts ids: counting frames would read a stalled round as a live one.
    if (sent !== asked) { asked = sent; quiet = 0; return null; }
    quiet += 1;
    if (quiet >= 5 && tapped < 40) {
      quiet = 0;
      const tried = await ev(page, () => window.__slot.nudge()).catch(() => null);
      if (Array.isArray(tried) && tried.length > 0) tapped += 1;
    }
    return null;
  }, timeoutMs, 1_000);
  // Playwright hands a sent frame over after the socket has carried it, so the round's last fg can still be on its way here when
  // the books already say the round is over: let the count go QUIET before it is read, or it comes up one short. Quiet means the
  // same number three polls running - until() asks its check straight away, so "this read equals the one before it" settles on two
  // reads taken milliseconds apart and proves nothing.
  let counted = -1;
  let quietReads = 0;
  await until(() => {
    const now = commandsSent(FREE_REQUEST, countFrom);
    quietReads = now === counted ? quietReads + 1 : 0;
    counted = now;
    return quietReads >= 3 ? now : null;
  }, 20_000, 500);
  return { finished, tapped, saidFrom, freeRequests: counted, respinRequests: commandsSent(RESPIN_REQUEST, countFrom) };
}

// One step of a chain the page is stopped inside: the director is let go, the next answer waited for, and the page stopped again the
// instant it lands. A paid spin of this version may owe respins before its free round opens, so the chain is walked a step at a time
// until a FREE spin has been played - leaving the round with spins still to come, which is the state a resume must carry.
async function stepWhileFrozen(page, want, steps, timeoutMs) {
  const walked = [];
  for (let at = 0; at < steps; at++) {
    const from = rec.cc30.length;
    await ev(page, () => window.__slot.thaw());
    const told = await until(() => cc30('in', STATE_UPDATED, from)[0], timeoutMs, 100);
    const frozen = await ev(page, () => window.__slot.freeze());
    const step = told?.data ?? null;
    walked.push({ s: step?.s ?? null, ss: step?.ss ?? null, nm: step?.nm ?? null, v: step?.v ?? null, fRe: step?.fRe ?? null, fta: step?.fta ?? null, frozen });
    if (!told) return { walked, step: null, frozen };
    if (want(step)) return { walked, step, frozen };
  }
  return { walked, step: null, frozen: await ev(page, () => window.__slot.freeze()) };
}

// Every pop the wire named inside one session, oldest first: "<the pool's key>;<the amount>", the amount written plain
// (Cc30SlotFrame.Amount) - the client reads it with Number() after splitting on ";" (slotlib GameDataStore.getJackpotInfo).
const popsTold = (from) => cc30('in', STATE_UPDATED, from).map((m) => m.data).filter((d) => d && Array.isArray(d.jp))
  .map((d) => ({ jp: d.jp, jpAmt: Number(d.jpAmt ?? 0), key: String(d.jp[d.jp.length - 1]).split(';')[0], amount: Number(String(d.jp[d.jp.length - 1]).split(';')[1]) }));

// The page loaded again, which is how the player walks out of a round the client would otherwise keep playing: the client signs itself
// in with the session it stored (GET /api/user/verify) and shows no login popup, so the player ends in the lobby on the ledger's
// balance. One whose stored session is gone asks again, and is logged in as at the start.
async function comeBack(page, tag) {
  // The ledger is read ONCE, before the page is loaded again: nobody is playing while it loads, and asking the database on every poll
  // of the loop below would be six hundred psql processes on a machine that is already carrying the hosts.
  const ledger = gold();
  await page.goto(cfg.base, { waitUntil: 'domcontentloaded', timeout: 120_000 });
  const back = await until(async () => {
    const s = await ev(page, () => (window.__slot ? { ...window.__slot.state(), token: window.__slot.captchaToken() } : null)).catch(() => null);
    return (s?.loggedIn && s.lobby && s.labels.some((l) => digits(l) === ledger)) || (s?.loginSeen && s.token) ? s : null;
  }, 150_000, 500);
  if (!back?.loggedIn) { await logIn(page); return { loggedIn: false, labels: null }; }
  await until(() => ev(page, () => window.__slot.pressAt('Canvas/MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 8_000, 500);
  await page.waitForTimeout(1_000);
  console.log(`NOTE the page loaded again signed itself in${tag}: ${JSON.stringify(back.labels)}`);
  return back;
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-lions', '--note', 'genb-guardianlions-flow']);
  const seeded = pool(BET_LEVEL);
  const pools = poolCount();
  const everySeeded = LOBBY_KEYS.every(([level]) => pool(level) === seedOf(level) && seedOf(level) > 0);
  rec.step(`634's switch opened on this run's database, its ${POOLS} GRAND pools seeded, one a bet level (V1081)`,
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
    // 1. What the player came in with: the ledger before a single spin, which step 12 reads the whole run against.
    const startedWith = await logIn(page);

    // 2. The lobby's keyed jackpots: the tile's four keys, each the pool of its own bet level.
    const keyed = await until(() => keyedJackpots(), 30_000, 500);
    const wantKeyed = Object.fromEntries(LOBBY_KEYS.map(([level, key]) => [key, pool(level)]));
    const toldKeyed = keyed?.tiles?.[TILE] ?? null;
    rec.step(`the lobby's keyed jackpot frame (10000, JsKt): ${TILE} carries its ${LOBBY_KEYS.length} keys, each the ledger's pool of that bet level`,
      Boolean(toldKeyed) && JSON.stringify(toldKeyed) === JSON.stringify(wantKeyed),
      { told: toldKeyed, ledger: wantKeyed, tiles: keyed?.tiles ? Object.keys(keyed.tiles) : null });

    // 3. The tile: the bundle, the scene, the cc30 socket, the join and the jackpot channel.
    const first = await enterGame(page, 'first');
    const jackpotTold = await until(() => rec.cc30.find((m, i) => i >= first.from && m.direction === 'in' && m.ev === JACKPOT_UPDATED), 30_000);
    const socket = rec.sockets.find((s) => s.path === '/socket.io/');
    await page.screenshot({ path: path.join(cfg.artifacts, `guardianlions-${cfg.portal}-open.png`) });
    rec.step(`the tile ${TILE}: the scene g${SERVICE} on the cc30 socket of the site; the join (${JOIN_REQUEST}) answered with exD.mb = the ladder of ${POOLS}, exD.eb = the two extra levels, exD.ed = the big-win rates and the wallet the ledger holds`,
      Boolean(first.tile) && Boolean(first.shown) && socket?.host === cfg.host && Boolean(first.joinSent)
      && first.join?.exD?.mb === LADDER && first.join?.exD?.eb === EXTRA && first.join?.exD?.ed === EXTEND
      && first.join?.exD?.metaDataUser?.currentWalletAmount === gold()
      && first.join?.gCN === JACKPOT_CHANNEL && first.resume === null && first.shown.trialMode === false,
      { tile: first.tile, socket: socket ?? null, sent: first.joinSent, join: first.join, screen: brief(first.shown) });
    // 🔴 What a player must SEE: every part of the game walked up its own chain of parents.
    const onScreen = await until(async () => {
      const v = await ev(page, () => window.__slot.onScreen()).catch(() => null);
      return v && Object.values(v).every((part) => part.shown || part.demanded === false) ? v : null;
    }, 60_000, 500) ?? await ev(page, () => window.__slot.onScreen());
    const hidden = Object.entries(onScreen).filter(([, part]) => !part.shown && part.demanded !== false).map(([key]) => key);
    rec.step('every part of the game a player must see is on screen, down the whole chain of its parents: the board, the spin, the wallet, the bet and its credits, the jackpot bar, the Buy Feature button, the settings and the way out',
      hidden.length === 0, { hidden, parts: onScreen });
    // The client keeps its pools by the bet key the version's prefix leaves (L:1500-1517 _parseJackpotKey), and draws the one its bet
    // stands at: jackpots[index].GRAND, thirteen keys for thirteen bet levels.
    // Both labels are written as the scene is given its numbers, and the jackpot's counts UP to the pool: waited for, never read once.
    const label = await until(async () => {
      const s = await slot(page);
      return moneyShown(s.jackpotLabel, seeded) && digits(s.creditLabel) === CREDIT ? s : null;
    }, 30_000);
    const screen = label ?? await slot(page);
    const wantKeys = ['1', '2', '3', '4', '5', '6', '7', '8', '9', 'a', 'b', 'c', 'd'];
    rec.step(`the jackpot channel's ${JACKPOT_UPDATED}: the ${POOLS} pools, and the game's label = the ledger's pool of bet level ${BET_LEVEL}`,
      jackpotTold?.namespace === JACKPOT_NAMESPACE && Boolean(label)
      && JSON.stringify(screen.jackpotKeys) === JSON.stringify(wantKeys) && String(screen.jackpotIndex) === '1'
      && moneyShown(screen.wallet, gold()) && moneyShown(screen.betLabel, BET)
      && digits(screen.denom) === COIN && digits(screen.creditLabel) === CREDIT,
      { jud: jackpotTold ? { namespace: jackpotTold.namespace, ch: jackpotTold.ch, keys: Object.keys(jackpotTold.data ?? {}).sort() } : null, pool: seeded, screen: brief(screen) });

    // 4. A paid spin that pays nothing, ordered.
    order(ORDER.nothing);
    const blank = await spinThrough(page, 'nothing');
    const afterBlank = gold();
    const blankWallet = await until(async () => { const s = await slot(page); return moneyShown(s.wallet, afterBlank) ? s : null; }, 30_000);
    // The board the first spin dressed: what a later visit's board is held to (a board no spin has touched names fewer cells).
    const dressed = await until(async () => { const n = await namedCells(page); return n >= MIN_CELLS ? n : null; }, 30_000, 250) ?? await namedCells(page);
    rec.step(`a paid spin an operator ordered to pay nothing: ${SPIN_REQUEST} {bId:"${BET_ID}"} answered by a FLAT ${STATE_UPDATED} of ${BOARD} cells, the session in the books, the ledger = before − ${BET}, the wallet label = the ledger, and a board stands on screen`,
      blank.ready && blank.pressed === 'pressed' && blank.sent?.bId === BET_ID && blank.step?.sId === SERVICE
      && blank.step?.bId === BET_ID && blank.step?.isT === 'F' && blank.step?.isF === 'T'
      && Array.isArray(blank.step?.mx) && blank.step.mx.length === BOARD
      && Array.isArray(blank.step?.mx0) && blank.step.mx0.length === BOARD
      && Number(blank.step?.s) === 1 && Number(blank.step?.ss) === 1 && Number(blank.step?.nm) === 1 && blank.step?.fm === '1'
      && blank.session?.totalBet === BET && blank.session.won === 0 && blank.session.status === 2
      && gold() === blank.before - BET && Boolean(blankWallet) && dressed >= MIN_CELLS,
      { sent: blank.sent, step: blank.step ? { id: blank.step.id, v: blank.step.v, bId: blank.step.bId, isF: blank.step.isF, s: blank.step.s, ss: blank.step.ss, nm: blank.step.nm, cells: blank.step.mx?.length ?? null, rScr: blank.step.rScr ?? null, wa: blank.step.wa ?? null, jp: blank.step.jp ?? null } : null,
        books: blank.session, ledger: gold(), wallet: (blankWallet ?? await slot(page)).wallet, cellsNamed: dressed, screen: blank.screen });

    // 5. Two spins the server draws by itself - no order at all, its own draw end to end. A paying spin earns a respin that grows the
    // board, and five Scatters open a free round, so each is played to the end of its own chain before the next is asked for: a chain
    // left standing leaves the normal spin unpressable and the step after it would read a board nobody ordered.
    const drawnBefore = gold();
    const drawn = [];
    const drained = [];
    for (const round of [1, 2]) {
      const spun = await spinThrough(page, `drawn ${round}`);
      drawn.push(spun);
      if (spun.step?.id && sessionOf(spun.step.id)?.status === 1) {
        const chainFrom = rec.cc30.length;
        const played = await playOutRound(page, spun.from, chainFrom, spun.step.id, 420_000);
        drained.push({ round, finished: Boolean(played.finished), tapped: played.tapped, free: played.freeRequests, respins: played.respinRequests });
      }
    }
    // Read back after the draining: what the chain and its free round paid lands on the session the paid spin opened.
    const drawnRows = drawn.map((s) => (s.step?.id ? sessionOf(s.step.id) : null));
    const paid = drawnRows.reduce((sum, row) => sum + (row?.won ?? 0), 0);
    const afterDrawn = gold();
    const drawnWallet = await until(async () => { const s = await slot(page); return moneyShown(s.wallet, afterDrawn) ? s : null; }, 30_000);
    rec.step('two spins the server drew by itself, each played to the end of its own chain of respins and free spins: two sessions in the books, each settled, the ledger = before − two bets + what they paid',
      drawn.every((s) => s.pressed === 'pressed' && s.session?.totalBet === BET)
      && drawnRows.length === 2 && drawnRows.every((row) => row?.totalBet === BET && row.status === 2)
      && gold() === drawnBefore - 2 * BET + paid && Boolean(drawnWallet),
      { sessions: drawnRows, chains: drained, paid, ledger: gold(), wallet: (drawnWallet ?? await slot(page)).wallet,
        screens: drawn.map((s) => s.screen) });

    // 6. The free game, ordered - and left in the middle of, which is the only way a session of this version stands open for long.
    // 🔴 The director is STOPPED the instant each step lands. The client asks rg and fg by itself: read the books first and the round
    // would already be finished, with nothing left to walk out of.
    order(ORDER.freeGame);
    const opened = await spinThrough(page, 'free game', true);
    const freeSession = opened.step?.id ?? null;
    const openInBooks = freeSession ? sessionOf(freeSession) : null;
    await page.screenshot({ path: path.join(cfg.artifacts, `guardianlions-${cfg.portal}-freeopen.png`) });
    rec.step(`the free game an operator ordered: the paid spin shows its ${SCATTERS_FOR_FREE} Scatters, the session stands open in the books and the page is stopped where it stands`,
      opened.pressed === 'pressed' && opened.step?.bId === BET_ID && opened.step?.isF === 'F'
      && Number(opened.step?.s) === 1 && Number(opened.step?.ss) === 1
      && [2, 8].includes(Number(opened.step?.nm))
      && Array.isArray(opened.step?.mx) && opened.step.mx.length === BOARD
      && opened.frozen === true && openInBooks?.status === 1,
      { step: opened.step ? { id: opened.step.id, v: opened.step.v, s: opened.step.s, ss: opened.step.ss, nm: opened.step.nm, fm: opened.step.fm, fg: opened.step.fg ?? null, fta: opened.step.fta ?? null, tScC: opened.step.tScC ?? null, rScr: opened.step.rScr ?? null } : null,
        frozen: opened.frozen, books: openInBooks, screen: opened.screen });

    // 🔴 The chain is walked ONE step at a time, the page stopped again the instant each answer lands, until a FREE spin has been
    // played: a paid spin that pays owes respins first, and a resume taken before any free spin would not carry the round at all. The
    // round still has spins left when this stops - the client waits seconds between them and the page is frozen inside that wait.
    const walked = await stepWhileFrozen(page, (step) => Number(step?.s) === 2 && Number(step?.fRe) > 0, 10, 90_000);
    const stillOpen = sessionOf(freeSession);

    // The player walks out of the round - the page is loaded again, which is a player leaving whatever the scene was in the middle of
    // - and comes back through the tile: the join carries the open session as its resume.
    const relanded = await comeBack(page, ' in the middle of the free round');
    const toLobby = await until(async () => {
      const s = await ev(page, () => window.__slot.state()).catch(() => null);
      const g = await slot(page).catch(() => null);
      return s?.loggedIn && s.lobby && !g ? s : null;
    }, 90_000, 500);
    const openAfter = sessionOf(freeSession);
    await page.screenshot({ path: path.join(cfg.artifacts, `guardianlions-${cfg.portal}-left-midround.png`) });
    rec.step('out in the middle of the free round, one free spin into it: the lobby again, and the session still open in the books - its version the one the stopped page left it at',
      Boolean(walked.step) && walked.frozen === true
      && Boolean(toLobby) && stillOpen?.status === 1 && stillOpen.version > openInBooks.version
      && openAfter?.status === 1 && openAfter.version === stillOpen.version,
      { walked: walked.walked, books: openAfter, whenFrozen: stillOpen, whenOpened: openInBooks, relanded: relanded.labels ?? null, ledger: gold() });
    const again = await enterGame(page, 'resume');
    const resumed = await until(async () => { const s = await slot(page); return s?.freeTotal ? s : null; }, 60_000, 500);
    const cellsAgain = await until(async () => { const n = await namedCells(page); return n >= MIN_CELLS ? n : null; }, 60_000, 250) ?? await namedCells(page);
    await page.screenshot({ path: path.join(cfg.artifacts, `guardianlions-${cfg.portal}-resume.png`) });
    // 🔴 What this version's resume must carry, as its own writers read it: the free round's mode pair and tree, the rows the board
    // SHOWS (rScr 8 in the free round) AND the rows the paid chain stood at (nmBrSC, which NormalGameWriterModule9775 reads first for
    // every mode but 81), the panel's multiplier, and both boards of forty-eight. 631 was red here for a missing key and the client
    // threw inside its own catch, the table standing still with no red line anywhere.
    const resume = again.resume ?? {};
    rec.step('in again through the tile: the join carries the open session as its resume - the free round, its spins left, the board it stopped on and the one before the Wilds flew, the rows of both modes and the panel\'s multiplier',
      Boolean(again.tile) && Boolean(again.shown) && String(again.resumeKey ?? '') !== ''
      && resume.id === freeSession && Number(resume.s) === 2 && Number(resume.ss) === 2 && Number(resume.nm) === 2
      && resume.fm === '1:2' && resume.isF === 'F' && resume.bId === BET_ID
      && Number(resume.rScr) === ROWS && Number(resume.nmBrSC) >= SHORT_BOARD && Number(resume.nmBrSC) <= ROWS
      && Number(resume.fta) >= SCATTERS_FOR_FREE && Number(resume.fRe) > 0
      && Array.isArray(resume.mx) && resume.mx.length === BOARD
      && Array.isArray(resume.mx0) && resume.mx0.length === BOARD
      && typeof resume.rCgRl === 'string' && typeof resume.gGbI === 'string'
      && Number(resume.mul) >= 2 && typeof resume.muliF === 'string'
      && Boolean(resumed) && Number(resumed.freeTotal) === Number(resume.fta) && cellsAgain >= MIN_CELLS,
      { resumeKey: again.resumeKey, resume, cellsNamed: { first: dressed, again: cellsAgain }, screen: brief(resumed ?? await slot(page)) });
    const freeFrom = rec.cc30.length;
    // What the round owes is counted from the paid spin that opened it: the client played a spin or two before the player left.
    const round = await playOutRound(page, opened.from, freeFrom, freeSession, 600_000);
    const afterFree = gold();
    const freeWallet = await until(async () => { const s = await slot(page); return moneyShown(s.wallet, afterFree) ? s : null; }, 60_000);
    const freeScreen = await slot(page);
    await page.screenshot({ path: path.join(cfg.artifacts, `guardianlions-${cfg.portal}-freegame.png`) });
    // The round grows: every Scatter a free spin shows gives a spin back (GuardianLionsGame.FreeSpun), so what it owed is the total the
    // last frame tells, never five.
    const lastFree = cc30('in', STATE_UPDATED, opened.from).map((m) => m.data).filter(Boolean).pop() ?? null;
    const freeTotal = Number(lastFree?.fta ?? SCATTERS_FOR_FREE);
    rec.step(`the round played out after the resume: ${FREE_REQUEST} asked for every spin it owed, the session finished in the books, and the ledger = before − ${BET} + what it won`,
      Boolean(round.finished) && round.finished.status === 2 && round.finished.totalBet === BET
      && freeTotal >= SCATTERS_FOR_FREE && round.freeRequests === freeTotal
      && gold() === opened.before - BET + round.finished.won && Boolean(freeWallet),
      { freeRequests: round.freeRequests, respinRequests: round.respinRequests, freeTotal, tapped: round.tapped, books: round.finished, ledger: gold(),
        screen: { wallet: freeScreen.wallet, freeLeft: freeScreen.freeLeft, freeWin: freeScreen.freeWin, collected: freeScreen.collected, multiplier: freeScreen.multiplier }, said: said(round.saidFrom) });

    // 7. The Buy Feature. 🔴 The price is the server's own: the panel reads extraBets["1"] × mainBets[betKey] out of the join's eb, and
    // a server that leaves eb out has the client show one ordinary spin, take that from the wallet it draws, and send a command the
    // server refuses. The purchase itself is an ordinary spin of bId "11" - there is no command of its own.
    const waitingBefore = ordersWaiting();
    const buyBefore = gold();
    const buyOpened = await ev(page, () => window.__slot.buyOpen());
    const panel = await until(async () => {
      const v = await ev(page, () => window.__slot.buyPanel());
      return v?.shown && moneyShown(v.total, BOUGHT) ? v : null;
    }, 30_000, 250) ?? await ev(page, () => window.__slot.buyPanel());
    await page.screenshot({ path: path.join(cfg.artifacts, `guardianlions-${cfg.portal}-buypanel.png`) });
    rec.step(`the Buy Feature button a player sees: its panel opens and prices the purchase at ${BOUGHT} — nine ordinary spins, the extra level the server declared in exD.eb`,
      buyOpened === 'pressed' && panel.shown === true && panel.confirm.shown === true
      && moneyShown(panel.total, BOUGHT) && moneyShown(panel.bet, BET) && panel.price === BOUGHT
      && waitingBefore === 0,
      { opened: buyOpened, panel, ordersWaiting: waitingBefore });
    const buyFrom = rec.cc30.length;
    const confirmed = await ev(page, () => window.__slot.buyConfirm());
    const buySent = await until(() => cc30('out', SPIN_REQUEST, buyFrom)[0], 45_000);
    const buyTold = await until(() => cc30('in', STATE_UPDATED, buyFrom)[0], 120_000);
    const boughtStep = buyTold?.data ?? null;
    const boughtSession = boughtStep?.id ?? null;
    const boughtOpen = boughtSession ? sessionOf(boughtSession) : null;
    const boughtRound = boughtSession && boughtOpen?.status === 1
      ? await playOutRound(page, buyFrom, rec.cc30.length, boughtSession, 600_000)
      : { finished: boughtOpen, tapped: 0, freeRequests: 0, respinRequests: 0, saidFrom: rec.console.length };
    const boughtRow = boughtSession ? sessionOf(boughtSession) : null;
    const afterBought = gold();
    const boughtWallet = await until(async () => { const s = await slot(page); return moneyShown(s.wallet, afterBought) ? s : null; }, 60_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `guardianlions-${cfg.portal}-bought.png`) });
    rec.step(`the purchase confirmed: ${SPIN_REQUEST} {bId:"${BOUGHT_ID}"} staking ${BOUGHT}, the free round it buys played out, the session settled in the books and the ledger = before − ${BOUGHT} + what it won`,
      confirmed === 'pressed' && buySent?.data?.bId === BOUGHT_ID && boughtStep?.bId === BOUGHT_ID
      && boughtStep?.sId === SERVICE && boughtStep?.isT === 'F'
      && Array.isArray(boughtStep?.mx) && boughtStep.mx.length === BOARD
      && boughtRow?.totalBet === BOUGHT && boughtRow.status === 2
      && gold() === buyBefore - BOUGHT + boughtRow.won && Boolean(boughtWallet),
      { confirmed, sent: buySent?.data ?? null,
        step: boughtStep ? { id: boughtStep.id, v: boughtStep.v, bId: boughtStep.bId, s: boughtStep.s, nm: boughtStep.nm, fg: boughtStep.fg ?? null, fta: boughtStep.fta ?? null } : null,
        round: { free: boughtRound.freeRequests, respins: boughtRound.respinRequests, tapped: boughtRound.tapped },
        books: boughtRow, before: buyBefore, ledger: gold(), wallet: (boughtWallet ?? await slot(page)).wallet });

    // 8. The jackpot, ordered. The paid spin opens a round, and every free spin of it draws Scatters until the lion on the left holds
    // twenty and pours the GRAND out. It pours ONCE a session: the lion stops drawing Scatters the moment it is full. What it pays is
    // the pool as this spin leaves it - what it held plus this spin's own share of its stake.
    const poolBefore = pool(BET_LEVEL);
    const share = Math.floor((BET * contributionBp(BET_LEVEL)) / 10_000);
    const seed = seedOf(BET_LEVEL);
    order(ORDER.jackpot, GRAND);
    const popFrom = rec.cc30.length;
    const popped = await spinThrough(page, 'jackpot');
    const jackpotSession = popped.step?.id ?? null;
    // The cutscene turns its node on before it fills its amount and closes itself afterwards: every amount it was given is kept while
    // the round runs.
    const shownPops = [];
    const watch = setInterval(() => {
      slot(page).then((s) => {
        const value = s?.jackpotCutscene?.value;
        if (value && !shownPops.includes(value)) shownPops.push(value);
      }).catch(() => {});
    }, 150);
    let popRound;
    try {
      // 🔴 The longest round the family plays: an ordered jackpot draws a Scatter on EVERY free spin, and every Scatter gives a
      // spin back, so the round runs until the lion holds its twenty - a run of 22 free spins on this machine took over 300 s.
      popRound = jackpotSession ? await playOutRound(page, popFrom, popFrom, jackpotSession, 1_200_000) : { finished: null, freeRequests: 0, respinRequests: 0, tapped: 0 };
    } finally {
      clearInterval(watch);
    }
    const won = popRound.finished?.won ?? 0;
    const told = popsTold(popFrom);
    const inBooks = jackpotSession ? popsOf(jackpotSession) : [];
    const popTotal = inBooks.reduce((sum, pop) => sum + pop.amount, 0);
    const afterPop = gold();
    const popWallet = await until(async () => { const s = await slot(page); return moneyShown(s.wallet, afterPop) ? s : null; }, 60_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `guardianlions-${cfg.portal}-jackpot.png`) });
    rec.step('the jackpot an operator ordered: the lion filled and the GRAND poured out ONCE, the wire named the pop the books hold, it paid the pool and this spin\'s share of it, the pop\'s own cutscene showed it, the pool is back at exactly its seed and the ledger is up by the whole win',
      popped.pressed === 'pressed' && inBooks.length === 1 && told.length === 1
      && inBooks[0].tier === GRAND && told[0].key === `${SERVICE}_${BET_LEVEL}_GRAND`
      && told[0].amount === inBooks[0].amount && inBooks[0].amount === poolBefore + share
      && Number(told[0].jpAmt) === popTotal
      && shownPops.length > 0 && shownPops.every((value) => inBooks.some((pop) => pop.amount === value))
      && popRound.finished?.status === 2 && won >= popTotal
      && pool(BET_LEVEL) === seed && gold() === popped.before - BET + won && Boolean(popWallet),
      { told, books: inBooks, want: poolBefore + share, total: popTotal, poolBefore, share, seed, cutscene: shownPops,
        session: popRound.finished, pool: pool(BET_LEVEL), ledger: gold(), wallet: (popWallet ?? await slot(page)).wallet,
        screen: popped.screen, round: { free: popRound.freeRequests, respins: popRound.respinRequests, tapped: popRound.tapped } });

    // 9. The bet history.
    const total = sessionsPlayed();
    const settings = await ev(page, () => window.__slot.settings());
    await until(() => ev(page, () => window.__slot.shownAt(window.__slot.AT.settingPanel)), 15_000, 250);
    const restFrom = rec.rest.length;
    const opened9 = await ev(page, () => window.__slot.betHistoryOpen());
    // 🔴 The list is drawn before its rows can be used: the page waits for every row to carry a detail button it may press, never for a
    // fixed moment (a round of this family takes well over a second to put those buttons back).
    const rows = await until(async () => {
      const r = await ev(page, () => window.__slot.betRows());
      return r.length > 0 && r.every((row) => row.detailButton) ? r : null;
    }, 30_000, 250);
    const spinsRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpins');
    const newest = rows?.[0];
    const freeRow = rows?.find((r) => String(r.id) === String(freeSession));
    const boughtRowShown = rows?.find((r) => String(r.id) === String(boughtSession));
    const jackpotRow = rows?.find((r) => String(r.id) === String(jackpotSession));
    await page.screenshot({ path: path.join(cfg.artifacts, `guardianlions-${cfg.portal}-history.png`) });
    rec.step(`the bet history popup: its rows are the books' sessions, ${LINES} lines on each, the free game's row and the pop's row carrying their own dots and the purchase its own stake`,
      settings === 'pressed' && opened9 === 'pressed' && Boolean(rows) && rows.length >= 3 && rows.length <= total
      && rows.map((r) => r.id).join(',') === newestSessions(rows.length)
      && spinsRest?.http === 200 && String(newest?.id) === String(jackpotSession)
      // 🔴 Not the denom: this version's row has no column for it (its prefab leaves the shared cell's betDenom label unwired, so it
      // reads null), and the coin the player is staking is proved on the bet bar instead. The server sends it all the same, and the
      // detail's summary is where it shows.
      && newest?.lines === String(LINES) && moneyShown(newest.totalBet, BET) && newest.denom === null
      && freeRow?.dots.free === true
      && jackpotRow?.dots.jackpot === true && jackpotRow?.dots.free === true
      && (boughtRowShown === undefined || moneyShown(boughtRowShown.totalBet, BOUGHT)),
      { settings, opened: opened9, rows, total, books: newestSessions(rows?.length ?? 0), rest: spinsRest ?? null });
    const pressedDetail = await ev(page, (id) => window.__slot.pressDetail(id), jackpotSession);
    const detail = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      return d?.shown && moneyShown(d.total, won) ? d : null;
    }, 30_000);
    const summaryRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpinSummary');
    await page.screenshot({ path: path.join(cfg.artifacts, `guardianlions-${cfg.portal}-detail.png`) });
    rec.step('the pop\'s row opened: getHistoryUserSpinSummary answered and the summary says the session, what the pool paid and what the session won',
      pressedDetail === 'pressed' && Boolean(detail) && summaryRest?.http === 200
      && moneyShown(detail.jackpot, popTotal) && moneyShown(detail.total, won)
      && String(detail.session ?? '').endsWith(String(jackpotSession).slice(-8)),
      { pressed: pressedDetail, detail, summary: summaryRest ?? null, won, pops: popTotal });
    // The next tab is one mode of the session: that is what asks for getHistoryUserSpinDetails.
    const detailFrom = rec.rest.length;
    const pressedNext = await ev(page, () => window.__slot.detailNext());
    const detailsRest = await until(() => rec.rest.find((r, i) => i >= detailFrom && r.path === '/history/getHistoryUserSpinDetails'), 30_000, 250);
    const modePage = await ev(page, () => window.__slot.betDetail());
    rec.step('the detail\'s next tab: getHistoryUserSpinDetails answered and the page of one mode is drawn',
      pressedNext === 'pressed' && detailsRest?.http === 200 && Boolean(modePage?.shown),
      { pressed: pressedNext, details: detailsRest ?? null, page: modePage ?? null });
    // Back out of the detail and shut the popup, each waited for by what it leaves on screen: the list with its rows usable again,
    // then no popup at all.
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.betDetailBack));
    const listBack = await until(async () => {
      const r = await ev(page, () => window.__slot.betRows());
      return r.length > 0 && r.every((row) => row.detailButton) ? r : null;
    }, 30_000, 250);
    console.log(`NOTE the list came back with ${listBack?.length ?? 0} rows a player may open`);
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.betHistoryClose));
    await until(async () => !(await ev(page, () => window.__slot.shownAt(window.__slot.AT.betHistory))), 20_000, 250);

    // 10. The jackpot history.
    const jackpotFrom = rec.rest.length;
    const opened10 = await ev(page, () => window.__slot.jackpotHistoryOpen());
    const jackpotHistory = await until(async () => {
      const v = await ev(page, () => window.__slot.jackpotRows());
      return v?.shown && v.rows.length > 0 ? v : null;
    }, 30_000);
    const jackpotRest = rec.rest.find((r, i) => i >= jackpotFrom && r.path === '/jackpothistory/slot');
    await page.screenshot({ path: path.join(cfg.artifacts, `guardianlions-${cfg.portal}-jackpothistory.png`) });
    const shows = JSON.stringify(jackpotHistory?.rows ?? []);
    rec.step('the jackpot history popup: jackpothistory/slot answered, the pop listed with its own amount and the player\'s own name, a full page with the crowd\'s pops',
      opened10 === 'pressed' && jackpotRest?.http === 200 && Boolean(jackpotHistory)
      // The jackpot history lists each POP, not what the whole spin paid. A full page is what this client asks for: five rows, where the
      // other slots ask for seven.
      && inBooks.every((pop) => jackpotHistory.rows.some((r) => moneyShown(r.won, pop.amount))) && shows.includes(displayName)
      && jackpotHistory.rows.length === Number(new URLSearchParams(jackpotRest.query).get('size')),
      { opened: opened10, rest: jackpotRest ?? null, history: jackpotHistory, pops: inBooks.map((pop) => pop.amount), displayName });
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.jackpotHistoryBack));
    await until(async () => !(await ev(page, () => window.__slot.shownAt(window.__slot.AT.jackpotHistory))), 20_000, 250);

    // 11. Out to the lobby, through the back button this time.
    const out = await ev(page, () => window.__slot.back());
    const lobby = await until(async () => {
      const s = await ev(page, () => window.__slot.state()).catch(() => null);
      const g = await slot(page).catch(() => null);
      return s?.loggedIn && s.lobby && !g ? s : null;
    }, 90_000, 500);
    const ledger = gold();
    const labelled = await until(async () => {
      const s = await ev(page, () => window.__slot.state()).catch(() => null);
      return s?.labels.some((l) => moneyShown(l, ledger)) ? s : null;
    }, 30_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `guardianlions-${cfg.portal}-lobby.png`) });
    rec.step('out through the back button: the lobby again, its label = the ledger',
      out === 'pressed' && Boolean(lobby) && Boolean(labelled), { out, labels: labelled?.labels ?? lobby?.labels ?? null, ledger });

    // 12. The money.
    const { bet: staked, won: paidAll } = books();
    rec.step('the money: every transaction of the family sums to zero, and the ledger = what the player came in with − every total bet + every win',
      unbalanced() === 0 && sessionsPlayed() === total && staked === (total - 1) * BET + BOUGHT && gold() === startedWith - staked + paidAll,
      { unbalanced: unbalanced(), sessions: total, startedWith, staked, paid: paidAll, ledger: gold(), bought: BOUGHT });
  } finally {
    await browser.close();
  }
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `guardianlions-${cfg.portal}-failed.png`) }).catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
}
const sockets = [...new Set(rec.sockets.map((s) => s.host))];
// 🔴 The one check here that can be red while the server is right: every symbol this run saw standing on a board of the game drew its
// own picture. Nothing else in this flow looks at a picture - a cell the bundle has no frame for goes blank while every frame, ledger
// and reconciliation check stays green (L/T279/SlotSymbolModule.ts:274-279 only warns). A board is 6 x 8, so a run that read fewer
// than forty-eight cells in all never saw one; and the count of DISTINCT names says the check cannot have been clean by looking at
// nothing. No defect is excused: a build carrying the pictures turns this green by itself.
function boardArt() {
  const seen = Object.keys(rec.boardArt.seen).sort();
  const cells = Object.values(rec.boardArt.seen).reduce((sum, n) => sum + n, 0);
  const blank = rec.boardArt.blank;
  const drawn = DRAWN_SYMBOLS.filter((name) => seen.includes(name));
  const name = `every symbol this run saw standing on a board draws its own picture (${seen.length} names over ${cells} cells read, ${drawn.length} of the ${DRAWN_SYMBOLS.length} the grid can carry)`;
  const where = blank.length === 0 ? ''
    : ` — 🔴 on build ${cfg.clientCommit.slice(0, 9)}: ${[...new Set(blank.map((cell) => cell.name))].sort().join(', ')} with no picture of their own`;
  return [`${name}${where}`, cells >= BOARD && drawn.length > 0 && blank.length === 0,
    { build: cfg.clientCommit, table: cfg.clientTable, names: seen, values: rec.boardArt.values, drawn, cells, blank: blank.slice(0, 10) }];
}
const checks = [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  ['no uncaught error', rec.pageErrors.length === 0 && rec.thrown.length === 0, [...rec.pageErrors, ...rec.thrown].slice(0, 5)],
  ['no request to another origin', rec.foreign.length === 0, rec.foreign.slice(0, 5)],
  ['no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5)],
  ['every REST answer HTTP 200', rec.rest.every((r) => r.http === 200), rec.rest.filter((r) => r.http !== 200).slice(0, 5)],
  ['every socket on the site', sockets.every((h) => h === cfg.host), sockets],
  ['every cc30 frame read', rec.decodeErrors.length === 0, rec.decodeErrors.slice(0, 5)],
  boardArt(),
];
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, cc30: messages, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-guardianlions-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  cc30: messages,
  lobbyJackpotFrames: frames.filter((f) => f.cmd === 10_000).map((f) => ({ atMs: f.atMs, socket: f.socket, direction: f.direction, JsKt: f.body?.JsKt ?? null })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-guardianlions-flow`);
process.exit(ok ? 0 : 1);
