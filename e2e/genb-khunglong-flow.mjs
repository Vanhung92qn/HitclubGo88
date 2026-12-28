#!/usr/bin/env node
// Khủng Long (the lobby's tile kts_9809, the game 633 in the books; docs/cong/go88/HOP-DONG-KHUNG-LONG.md) through a gen B portal's
// client: the patched web build, on the site e2e/genb-local.mjs makes (phase khunglong-flow), in a phone's Chromium held landscape,
// driven through the client's own components (a button pressed by running its prefab clickEvents and emitting its click, as
// e2e/genb-witcher-flow.mjs presses one). Two things of the cc30 slot stack have no other phase that walks them: a version with NO
// JACKPOT at all - no pool row, no line on the lobby's jackpot board, no pop and no jackpot history - and the family's first BUY
// button, a second extra bet level the client prices itself off the join's eb.
//   1. 633's switch opened on this run's database (the worker's game-switch), and the books hold NO pool row for it; logged in
//      through the login popup (the captcha's answer read from the test database); the lobby's balance = the ledger's
//   2. the lobby's keyed jackpot frame (10000, JsKt - SlotFrames.LobbyKeyedJackpots): it carries NO line for kts_9809, because the
//      version has no pool to put on one (Cc30LobbyTiles.Rows reads the pools), while kts_9710 is on it. 🔴 Step 1 opens 631 for
//      that second half alone: with 633 the only version open, no version has a pool, the server sends no such frame at all, and
//      "no line for kts_9809" would be true of a lobby that said nothing
//   3. the tile kts_9809: the bundle ktek_slotv3_9809 and its scene g9809-VI; the cc30 socket on the site (socket.io 2,
//      /socket.io/), the join (jg) answered with exD.mb = the ladder of ten, exD.eb = the two extra levels, exD.ed = the big win's
//      rates and exD.metaDataUser.currentWalletAmount = the ledger; jp empty and the jackpot channel's jud carrying no key at all;
//      the wallet label = the ledger, the bet label = 1,000
//   4. a paid spin that pays nothing, as an operator orders it: ng {bId:"10"} answered by state-updated FLAT (no service, no data),
//      the session in the books, the ledger = before − 1,000, the wallet label = the ledger
//   5. two spins the server draws by itself: two more sessions, the ledger = the books
//   6. the free game, ordered: the spin opens it (fg 5, fta 5), and the player LEAVES in the middle of the round - back to the lobby,
//      in through the tile again, and the join carries the open session as its resume (fta 5, fRe > 0, the board and the bars) so the
//      client plays the rest of the round out; the session is finished in the books and the ledger = before − 1,000 + what it won
//   7. the BUY button, pressed as a player presses it: the popup prices the round at eb's multiplier times the bet, the client's own
//      wallet goes down by exactly that, the request is a plain ng with the extra key "1", the books take the same, the round opens
//      with no Scatter of its own needed, and an operator's order laid before it is still waiting afterwards
//   8. the bet history popup (history/getHistoryUserSpins): its rows are the books' sessions, the free game's row and the bought
//      round's carry their free dot and none of them a jackpot dot; a row opened (history/getHistoryUserSpinSummary), the summary
//      shown, and its next tab (history/getHistoryUserSpinDetails)
//   9. out through the back button: the lobby again, the balance label = the ledger
//  10. the money: every transaction of the family (reference kind 25) sums to zero, and the ledger = the grant − every total bet + every win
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
  console.error('genb-khunglong-flow.mjs is run by e2e/genb-local.mjs');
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
// jackpot frame carrying no Thần Tài row throws and the lobby's own labels never run. This run opens 633 alone, so no frame of it carries
// a 204 row. The tile's numbers are read from the wire instead (step 2), which the defect cannot touch. With the fix built, this goes.
const LOBBY_JACKPOT_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['hitclub d92db989d23bd4e17460c962812fc1b98b264a9a', '241d60eefef3c916596352bd9ee6c8015ea740249a3d21aff90e5138962227e1'],
]);
// KL1, THIS game's own defect of the released builds, and the only one of the three excused here that is 633's: the Canvas node of
// g9809-VI.fire - the splash scene the tile opens first - carries scripts/T284/CustomCanvasModuleSize but NOT the
// scripts/T284/CanvasModuleController whose _canvasController its onLoad reads, so the scene throws once as it loads. It is the only
// scene of the whole client in that state: 9710's Canvas has both components, 9697's and 9775's have neither. The throw costs nothing
// that this phase can see - the client goes on to g9809 and g9809L about 3.6 s later, the game initialises, and every later step runs -
// but it is a real defect and chat 04 patches it at source. Named, not excused by kind: the text and the frame must both match, and the
// count may not pass two a load of that one scene (the client's own "LoadScene g9809-VI" line is what counts the loads). Anything else
// reading _canvasController, or one error more than the scene was loaded, is kept and turns the run red.
const INTRO_CANVAS_DEFECT = new Map([
  ['hitclub e8e90d79ebc2db06a4d14e8309bfe79921e28f19', 'b8977a4caefb511cbb838d1a1fcaa9b122833e9e14e67111637610ea1292846f'],
  ['go88 dfe04d110b9a71b6e2391b8d5ea5737453032d9a', 'f4365153303acca3fd15d367c4484a94b6a7ad1d1bc93d91000819164cd26bc2'],
]);
const GAME = 633;
const TILE = 'kts_9809';
// A sibling of the family that HAS pools (Nhịp Điệu Sân Cỏ 631, ten of them), opened only so the lobby's jackpot board
// exists at all: see step 1. Nothing else of this phase touches it.
const WITH_POOLS = { game: 631, tile: 'kts_9710' };
const SERVICE = '9809';
// The bet the run stakes. GameConfig9809 declares neither DEFAULT_BET nor DEFAULT_EXTRA_BET, so the scene opens on the first main bet key
// its ladder sorts to and the extra key "0" (L:2320-2345 _getDefaultBetKey, _getDefaultExtraBetKey) — level 1, 1,000 a spin, betId "10".
const BET_LEVEL = 1;
const BET = 1_000;
const BET_ID = '10';
// The bought round: the same bet level at the extra key the client's own config names (BuyFeatureConfig.PREFIX_EXTRA_BET = "1"), which
// the server prices at KhungLongGame.BuyPrice plain spins (exD.eb "0;1,1;17"; HOP-DONG-KHUNG-LONG.md §10).
const BUY_PRICE = 17;
const BUY = BET * BUY_PRICE;
const BUY_BET_ID = '11';
const EXTRA_LADDER = `0;1,1;${BUY_PRICE}`;
// Cc30SlotFrame.Ladder of KhungLongGame.Ladder, one entry a BET level: ten levels, the tenth keyed "a" (BetLadder.KeyOf).
const LADDER = '1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000';
// The big win's three rates, in total bets (KhungLongFrames.ExtendData).
const BIG_WINS = 'bw:10;25;40';
const FREE_SPINS = 5; // KhungLongOdds.FreeSpins, what three Scatters collected open
const FIRST_SIZE = 5; // KhungLongSymbols.FirstSize: the reels a paid spin opens on, before a volcano grows the board
const BOARD = FIRST_SIZE * FIRST_SIZE; // the cells the board opens with
const JACKPOT_CHANNEL = `presence-${SERVICE}-jackpot`;
const JACKPOT_NAMESPACE = `/p-${SERVICE}-jackpot`;
// game.cc30_slot_force kinds (Games.Slots.KhungLong.KhungLongOrders). No jackpot kind and no tier: the version has no pool (§9).
const ORDER = { freeGame: 1, nothing: 2 };
// The wire's own names, variant C: short requests (Cc30SlotWire; slotlib's be map at L:7489-7504), long answers.
const JOIN_REQUEST = 'jg';
const SPIN_REQUEST = 'ng';
const FREE_REQUEST = 'fg';
// The cascade's own request. Every step of this game that eats invites another, and the client asks for each one itself
// (slotlib L:9843-9845 sendRespinGame, the "rg" of its request map at L:7493) - so a paid spin here is one ng and a run of rg.
const RESPIN_REQUEST = 'rg';
const JOIN_RESULT = 'client-join-game-result';
const STATE_UPDATED = 'state-updated';
const JACKPOT_UPDATED = 'jud';
// The three REST routes this version uses (HOP-DONG-KHUNG-LONG.md §6). /jackpothistory/slot is the family's fourth and this version
// never asks it - its scene keeps the button that would (SettingPanel/Container/Buttons/JackpotHistoryBtn) switched off - so a call to
// it anywhere in the run is itself a failure.
const CC30_REST = ['/history/getHistoryUserSpins', '/history/getHistoryUserSpinSummary', '/history/getHistoryUserSpinDetails'];
const JACKPOT_REST = '/jackpothistory/slot';
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
// 🔴 The ONE code of this version whose cells carry no picture, and are meant to: "E" is a cell the cascade has cleared and the
// fall has not refilled yet. The version's own symbol list holds 31 frames - "2".."5" each with their O, P and Q steps, "A",
// "F1".."F4", "F33", "H", "K", "K1".."K5" and "M" - and no "E" at all
// (C/assets/subgames/ktek_slotv3_9809/_frompack/SymbolPrefab9809.prefab symbolSfList; the lookup is a plain map read,
// C/assets/scripts/T279/SlotSymbolResourceManager.ts:32 getSymbolFrame, and a miss is assigned as the null frame,
// C/assets/scripts/T279/SlotSymbolModule.ts:274-279). The cell stands there with its code between the clear and the fall, so a run
// that never saw one would mean the cascade never ran. Every OTHER code without a frame is a real gap and fails the run.
const NO_PICTURE = new Set(['E']);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
// 🔴 The balance AND one session's winnings, read in ONE statement. A bought round opens already paying: the client asks for its
// free spins by itself the moment the round is up, and each spin credits its win and raises the row's won in the SAME ledger
// transaction (Cc30SlotSessionStore.cs:870 MoveSessionAsync runs inside PostWithinLockedAsync). Two separate reads of that moving
// pair are a race no wait can settle - the first run of this flow failed on exactly that, with the price taken and 9,700 of free
// spins already paid between the two psql calls.
const goldWith = (publicId) => {
  const [balance, won] = query(
    `SELECT (SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1),
            coalesce((SELECT won FROM game.cc30_slot_session WHERE public_id = '${publicId}'), 0)`).split('|').map(Number);
  return { balance, won };
};
// This version keeps no pool at all (V1070 writes none on purpose): nought is what every reader of them must see.
const poolCount = () => Number(query(`SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = ${GAME}`));
// An order of this player still waiting (status 1): what proves a bought spin did not spend one.
const ordersWaiting = () => Number(query(
  `SELECT count(*) FROM game.cc30_slot_force WHERE game_id = ${GAME} AND player_id = ${playerId} AND status = 1`));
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
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e-khunglong')`);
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
  // The scene's own node paths (g9809L.fire, the same tree in g9809H): what a player reads and what a player presses. This version's
  // UI hangs straight off the director - there is no ShakeNode - and its spin buttons sit under a holder of their own.
  const UI = 'Canvas/Director/UIManager';
  const POPUP = 'Canvas/Director/PopupControl';
  const CUT = 'Canvas/Director/CutsceneControl';
  const HISTORY = `${POPUP}/BetHistory`;
  const AT = {
    wallet: `${UI}/Wallet/RealWallet`,
    trialWallet: `${UI}/Wallet/TrialWallet`,
    bet: `${UI}/Bet/TotalBetLabel`,
    denom: `${UI}/Bet/DenomLabel`,
    credit: `${UI}/Bet/TotalCreditLabel`,
    lines: `${UI}/Bet/TotalLineLabel`,
    win: `${UI}/WinAmountPrefab/Layout/WinAmountLabel`,
    // The jackpot labels of the shared base, which this version parks under a node called Dummy: it has no jackpot to put in them.
    jackpot: `${UI}/Dummy/Jackpot/Grand`,
    freeSpinsLeft: `${UI}/SlotButtonHolder/FreeSpinButton/SpinButtonSpine copy/SpineBtnSpin/FreeSpinTimes/Label`,
    spin: `${UI}/SlotButtonHolder/NormalSpinButton/ButtonTouchArea`,
    freeSpin: `${UI}/SlotButtonHolder/FreeSpinButton/ButtonTouchArea`,
    settings: `${UI}/TopButton/SettingButton`,
    // 🔴 The TAP TO START splash, which this version has and 9710 does not (ktek_slotv3_9809/scripts/T462/IntroGameModule9809.ts).
    // Nothing is asked of the server until it is pressed: GameInit9809.start only hands connect() to SET_CALLBACK_INTRO_GAME, and
    // IntroGameModule9809.onClickJoinGame runs that callback 3.5 s later. The press is cached (cacheHideIntroGame), so the second
    // way in has no splash at all.
    intro: 'Canvas/Director/IntroGame/BtnJoinGame',
    introPanel: 'Canvas/Director/IntroGame',
    back: `${UI}/TopButton/BackToLobbyButton/Button`,
    // The buy button and its popup. Both are wired in this scene - the button carries scripts/T259/BuyFeatureButton.ts and the popup
    // ktek_slotv3_9809/scripts/T467/BuyFeatureModule9809.ts with T259/BuyFeatureConfig.ts (HOP-DONG-KHUNG-LONG.md §10).
    buy: `${UI}/TopButton/BuyFeatureButton`,
    buyPanel: `${POPUP}/BuyFeatureModule`,
    buyBet: `${POPUP}/BuyFeatureModule/nodeBet/TotalBetLabel`,
    buyDenom: `${POPUP}/BuyFeatureModule/nodeBet/DenomLabel`,
    buyConfirm: `${POPUP}/BuyFeatureModule/BtnConfirm`,
    buyCancel: `${POPUP}/BuyFeatureModule/BtnCancel`,
    // The flower bar and the three Scatter slots the player watches fill.
    flowers: `${UI}/Progess/ProcessSymbolsModule/9809_UI_Egg/NumFlower`,
    scatters: `${UI}/UITop/ProgessScatterHolder`,
    introFree: `${CUT}/IntroFreeGame`,
    totalWin: `${CUT}/TotalWin`,
    winEffect: `${CUT}/WinEffect`,
    settingPanel: `${POPUP}/SettingPanel`,
    betHistoryBtn: `${POPUP}/SettingPanel/Container/Buttons/BetHistoryBtn`,
    // 🔴 The jackpot history's button is in the panel and switched OFF (_active: false in g9809L.fire): a version with no pool has no
    // such history, and the run asserts the button stays unpressable rather than opening it.
    jackpotHistoryBtn: `${POPUP}/SettingPanel/Container/Buttons/JackpotHistoryBtn`,
    betHistory: HISTORY,
    betHistoryClose: `${HISTORY}/Container/RecordView/Buttons/btnClose`,
    betDetail: `${HISTORY}/Container/DetailView`,
    betDetailSession: `${HISTORY}/Container/DetailView/SummaryView/Session`,
    betDetailTotal: `${HISTORY}/Container/DetailView/SummaryView/ItemWinTotal/WinAmountLbl`,
    // No ItemWinJackpot under GameMode: the prefab of this version carries only the normal game's and the free round's.
    betDetailFree: `${HISTORY}/Container/DetailView/SummaryView/GameMode/ItemWinFreeGame/WinAmountLbl`,
    betDetailNormal: `${HISTORY}/Container/DetailView/SummaryView/GameMode/ItemWinNormalGame/WinAmountLbl`,
    betDetailBack: `${HISTORY}/Container/DetailView/Controller/BackBtn`,
    betDetailNext: `${HISTORY}/Container/DetailView/Controller/NextModeBtn`,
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
    // 🔴 A watch on the one client call that threw after a round was resumed on a grown board:
    // MovingSymbolData9809.setMatrixTemptByIndex(t, e) does e.includes("E") with no guard, and e comes from
    // MovingSymbolModule9809's _currentMovingSymbol, which it reads off the moving node's own symbolCode
    // (T465/MovingSymbolModule9809.ts:372). The throw says nothing about WHY; this keeps the arguments of the first few, so
    // the report can say whether the server left something out of the resume or the client never named the node.
    watchMoving() {
      const c = this.cls('MovingSymbolData9809');
      if (!c || !c.prototype || c.prototype.__watched) return 'no class';
      const was = c.prototype.setMatrixTemptByIndex;
      window.__slotMoving = [];
      c.prototype.setMatrixTemptByIndex = function watched(at, value) {
        if (typeof value !== 'string' && window.__slotMoving.length < 8) {
          window.__slotMoving.push({
            at, value: String(value), held: this.matrixTempt ? this.matrixTempt.length : null,
            format: Array.isArray(this.matrixFormat) ? this.matrixFormat.slice() : null,
            cell: this.matrixTempt ? String(this.matrixTempt[at]) : null,
          });
          return;
        }

        return was.call(this, at, value);
      };
      c.prototype.__watched = true;
      return 'watching';
    },
    moving() { return window.__slotMoving || []; },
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
    // ---- Khủng Long's scene: the shared slot-v3 base (scripts/T288…T309) with the version's own GameDataStore9809. Nothing of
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
    // Every symbol the board is showing and whether it got its picture. The family has been bitten by a bundle that carries a
    // SECOND, hash-suffixed copy of a symbol's png - the client keys its sprite-frame dictionary by the file's own name, so the
    // symbol whose key the twin took draws NOTHING while every frame, ledger and reconciliation check stays green (631's did,
    // ten of them). This bundle carries no such twin, and this is what proves it kept none: SlotSymbolModule.ts:275-278 only warns.
    cells() {
      return this.all('SlotSymbolModule')
        .filter((c) => c.isValid && c.node && c.node.activeInHierarchy && c.symbolCode)
        .map((c) => ({ code: c.symbolCode, drawn: Boolean(c.sprite && c.sprite.spriteFrame), opacity: c.node.opacity }));
    },
    dino() {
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
        // 🔴 The join is NOT read off the jackpots here, the way every other phase of the family reads it: this version has no pool,
        // so its jud carries an empty object and the jackpot model stays empty for ever. The wallet is what the join writes instead
        // (slotlib L:9456-9458 initWallet, straight after parseBetConfig), so a wallet the client holds means the join has landed.
        joined: typeof wallet['1'] === 'number' && wallet['1'] > 0,
        wallet: this.textAt(AT.wallet), win: this.textAt(AT.win), betLabel: this.textAt(AT.bet), denom: this.textAt(AT.denom),
        creditLabel: this.textAt(AT.credit), linesLabel: this.textAt(AT.lines), jackpotLabel: this.textAt(AT.jackpot),
        freeLeft: this.textAt(AT.freeSpinsLeft),
        walletModel: wallet['1'] ?? null, wallets: { ...wallet }, // WALLET_TYPE.NORMAL is 1, TRIAL 2 (slotlib :307)
        jackpotIndex: jackpot.index ?? null,
        jackpotKeys: jackpot.jackpots ? Object.keys(jackpot.jackpots).sort() : null,
        betId: bet.currentBetId ?? session.betId ?? null, spinState: spinButton.state ?? null, spinButtonState: spinComp.state ?? null,
        // NORMAL (0) and HOVER (1) are both pressable (SlotButtonNormal :107); SPINNING, STOPPABLE and DISABLE are not. The trial
        // mode is read off the store, never off TrialModePrefab: that node stands active and empty until a trial round fills it.
        spinnable: Boolean(this.shownAt(AT.spin)) && !store.isTrialMode && (stateNow === null || stateNow === 0 || stateNow === 1),
        sessionId: session.id ?? null, version: session.version ?? null, sessionBetId: session.betId ?? null,
        isFinished: session.isFinished ?? null, isTrialMode: session.isTrialMode ?? null, state: session.state ?? null,
        winAmount: session.winAmount ?? null, winAmountPS: session.winAmountPS ?? null,
        freeGame: session.freeGame ?? null, freeTotal: session.freeGameTotal ?? null, freeRemain: session.freeGameRemain ?? null,
        freeWin: session.freeGameWinAmount ?? null, collected: session.collectedProgress ?? null,
        scatterCount: session.scatterCount ?? null,
        buy: this.buy(),
        // 🔴 The size of the board the CLIENT is holding, read off its own table. This is the whole of the stall bug on
        // screen: the client grows its board only when its guard passed (T461/GameDataStore9809.ts:62-67), so a server that
        // grew when the client did not leaves the two at 6 and 5, and the next mx of thirty-six cells runs off the end of
        // positions[] inside a promise (T460/VerticalCascadeModule9809.ts:207) with no error anywhere a player can see.
        cols: (() => { const t = this.live('SlotTableData9809'); return t && typeof t.totalCols === 'number' ? t.totalCols : null; })(),
        reels: (() => { const m = this.live('SlotTableModule9809'); return m && typeof m.TOTAL_COLS === 'number' ? m.TOTAL_COLS : null; })(),
        cellsSeen: cells.length, cellsBlank: cells.filter((c) => !c.drawn).map((c) => c.code),
        totalWin: this.shownAt(AT.totalWin) ? this.textsUnder(AT.totalWin) : null,
        winEffect: this.shownAt(AT.winEffect) ? this.textsUnder(AT.winEffect) : null,
        introFree: this.shownAt(AT.introFree),
      };
    },
    // The buy button and its popup, as a player sees them: whether the button may be pressed at all, whether the popup is up, and
    // the price it is showing - which the module works out itself off the join's eb (BuyFeatureModule.ts:62-71 getTotalExtraBet).
    buy() {
      const button = this.nodeAt(AT.buy);
      const comp = button && button.getComponent(cc.Button);
      const module = this.live('BuyFeatureModule9809');
      return {
        shown: Boolean(button && this.seen(button)), pressable: Boolean(comp && comp.interactable),
        panel: this.shownAt(AT.buyPanel), price: this.textAt(AT.buyBet), denom: this.textAt(AT.buyDenom),
        // What the module itself says the round costs, straight off the client's own arithmetic.
        asked: module && typeof module.getTotalExtraBet === 'function' ? module.getTotalExtraBet() : null,
        confirmable: Boolean(module && module.btnBuyFeature && module.btnBuyFeature.interactable),
      };
    },
    buyOpen() { return this.pressBoth(AT.buy, 'onBtnBuyFeature'); },
    buyConfirm() { return this.pressBoth(AT.buyConfirm, 'onBtnConfirm'); },
    // A button of the scene, pressed as a player presses it: the node the scene names, or - when the prefab puts cc.Button a level
    // down - the one button on screen carrying that handler (g9809L.fire names each of these once).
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
    // ---- the one history popup this version has. The bet history takes two presses: the settings panel, then its row. The jackpot
    // history's button is in the same panel and switched OFF (g9809L.fire), which is what jackpotHistoryButton reads back.
    settings() { return this.pressBoth(AT.settings, 'showGameSettings'); },
    betHistoryOpen() { return this.pressBoth(AT.betHistoryBtn, 'onShowBetHistory'); },
    jackpotHistoryButton() {
      const n = this.nodeAt(AT.jackpotHistoryBtn);
      return { there: Boolean(n), active: Boolean(n && n.activeInHierarchy), shown: Boolean(n && this.seen(n)) };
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
        // No jackpot line in this prefab's summary at all: the version has no pool (HOP-DONG-KHUNG-LONG.md §9).
        free: this.shownAt(AT.betDetailFree) ? this.textAt(AT.betDetailFree) : null,
        normal: this.shownAt(AT.betDetailNormal) ? this.textAt(AT.betDetailNormal) : null,
        sessionId: data.sessionId ?? null, summaryView: data.isShowSummaryView ?? null, index: data.currentIndex ?? null,
        modes: Array.isArray(data.gameModeData) ? data.gameModeData.length : null,
        live: Boolean(v),
      };
    },
    detailNext() { return this.pressAt(AT.betDetailNext); },
    back() { return this.pressBoth(AT.back, 'trigger'); },
    introShown() { const n = this.nodeAt(AT.introPanel); return Boolean(n && n.activeInHierarchy); },
    intro() { return this.pressBoth(AT.intro, 'onClickJoinGame'); },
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
  foreign: [], httpErrors: [], rest: [], htmlAnswers: [], sockets: [], console: [], cellsSeen: 0, cellsBlank: [], cellsCleared: [], boardSplits: [], colsSeen: new Set(), reloadedAtSix: null,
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
  const screen = await ev(page, () => window.__slot.dino());
  // Kept from every read, so one blank symbol anywhere in the run fails the standing check below even if no step looked at it.
  if (screen && screen.cellsSeen > 0) {
    rec.cellsSeen += screen.cellsSeen;
    for (const code of screen.cellsBlank) {
      const list = NO_PICTURE.has(code) ? rec.cellsCleared : rec.cellsBlank;
      if (!list.includes(code)) list.push(code);
    }
  }
  // 🔴 The server's board and the client's, side by side - but only once the client has SETTLED. The two part company
  // exactly when the eruption was run on one side and not the other, which is the stall bug; they also part company for a
  // few seconds on every honest eruption, because the client grows its own board when its animation ends and the frame
  // that told it to arrived before that. So the compare waits for the spin button to come back (SlotButtonNormal's NORMAL
  // or HOVER, which is the client saying it has finished drawing), and at that moment a board of a different size is a
  // board that will never catch up. The step frames carry the board flat, so its size is the square root of its length.
  if (screen && typeof screen.cols === 'number' && screen.spinnable) {
    rec.colsSeen.add(screen.cols);
    const last = [...rec.cc30].reverse().find((m) => m.direction === 'in' && m.ev === STATE_UPDATED
      && Array.isArray(m.data?.mx1) && m.data.sId === SERVICE);
    const told = last ? Math.round(Math.sqrt(last.data.mx1.length)) : null;
    if (told !== null && told !== screen.cols) {
      rec.boardSplits.push({ atMs: rec.now(), server: told, client: screen.cols, reels: screen.reels, id: last.data.id ?? null, v: last.data.v ?? null });
    }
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

// The keyed jackpot frame the lobby is told (10000 with JsKt): what the tile kts_9809 shows, read from the wire itself.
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
  // 🔴 TAP TO START, and nothing is asked of the server before it. This version opens on a splash of its own
  // (ktek_slotv3_9809/scripts/T462/IntroGameModule9809.ts) that 9710 has not: GameInit9809.start hands connect() to
  // SET_CALLBACK_INTRO_GAME and does nothing else, and onClickJoinGame runs that callback after a 3.5 s tween. A run that waits for
  // the join without pressing waits for ever - the scene loads, the game initialises, the wallet request goes out, and no jg ever
  // does. The press is cached in the client (cacheHideIntroGame), so the second way in (step 6) finds no splash: pressed is null
  // there, which is itself worth seeing in the artifact.
  // 🔴 Waited for, not looked at once: the splash is not in the scene graph until g9809L is up, and a look before that finds
  // nothing. (The first version of this line returned the string 'no splash' from the predicate - truthy, so until() took it on
  // its first look, a second after the tile was pressed, and the run went on to wait for a jg nobody had asked for.)
  const intro = await until(async () => {
    const shown = await ev(page, () => window.__slot.introShown()).catch(() => null);
    if (shown) {
      // The splash as the player sees it. Worth a picture of its own: KL1 leaves THIS scene with no CanvasModuleController, so
      // if the defect skews anything it skews here (g9809L carries its own, and the board is drawn to the right size).
      await page.screenshot({ path: path.join(cfg.artifacts, `khunglong-${cfg.portal}-splash-${label}.png`) }).catch(() => {});
      return ev(page, () => window.__slot.intro()).catch(() => null);
    }
    // On the way back in the splash may be gone before this looks: once the join is on the wire there is nothing left to press.
    return cc30('in', JOIN_RESULT, from)[0] ? 'no splash' : null;
  }, 120_000, 500) ?? 'never shown';
  const scene = await until(async () => { const s = await slot(page).catch(() => null); return s?.ready ? s : null; }, 180_000, 500);
  await ev(page, () => window.__slot.watchMoving()).catch(() => null);
  const joined = await until(() => cc30('in', JOIN_RESULT, from)[0], 120_000, 250);
  const shown = await until(async () => { const s = await slot(page).catch(() => null); return s?.joined ? s : null; }, 60_000, 250);
  const joinSent = cc30('out', JOIN_REQUEST, from)[0];
  // The join's own frame is never nested, whatever the dialect (Cc30SlotGame.JoinAsync); the short one names its parts cId, exD, jp, gCN.
  const join = joined?.data ?? null;
  // The resume rides under the player's own user id - the one key of the result that is none of the four the dialect names.
  const resumeKey = join ? Object.keys(join).find((k) => !['cId', 'exD', 'jp', 'gCN'].includes(k)) : null;
  return { label, from, tile, intro, scene: Boolean(scene), shown, joinSent: joinSent?.data ?? null, join, resume: resumeKey ? join[resumeKey] : null, resumeKey };
}

// A paid spin through the spin button, played to the end of its cascade: the request, the first step it is answered with, the last
// one of the spin, and what the books hold of the session. 🔴 A spin of this game is almost never one step - every step that eats
// invites another, and the client asks rg for each - so the free spins a spin awards ride on its LAST step, not its first.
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
  // The cascade is over when the books stop asking for a respin: the session is either finished (2) or standing on a free spin
  // (next_command 3). PlayCommand.Respin is 5 (V391).
  const settled = step?.id
    ? await until(() => { const row = sessionOf(step.id); return row && (row.status === 2 || row.next !== '5') ? row : null; }, 300_000, 500)
    : null;
  // The frames come off the socket after the books have moved, so the last step of the spin is read once they stop arriving.
  const stepsOf = () => cc30('in', STATE_UPDATED, from).map((m) => m.data).filter((d) => d && d.id === step?.id);
  let counted = -1;
  let quiet = 0;
  await until(() => {
    const now = stepsOf().length;
    quiet = now === counted ? quiet + 1 : 0;
    counted = now;
    return quiet >= 3 ? now : null;
  }, 30_000, 400);
  const steps = stepsOf();
  return { label, ready: Boolean(ready), pressed, from, before, sent: sent?.data ?? null, step, last: steps[steps.length - 1] ?? null,
    steps: steps.length, respins: commandsSent(RESPIN_REQUEST, from), session: settled,
    screen: screen ? { spinShown: screen.ready, trialMode: screen.trialMode, spinState: screen.spinState, spinButtonState: screen.spinButtonState, mode: screen.mode } : null };
}

// The free round plays itself: the client asks fg for each spin left. Some builds wait for the player's first tap on the free button, so
// the tap is given when nothing has been asked for a while - the client's own path either way (SlotButtonFree.onTouchStart).
//
// 🔴 The deadline is on standing STILL (stallMs), not on how long the round runs (capMs is only a backstop). A round of this version
// retriggers itself, and a bought one that retriggers twice owes twenty spins; every spin is a cascade the client animates, which on a
// loaded machine is twenty seconds of it. A flat budget therefore fails the test for WINNING TOO MUCH - a run died at sixteen of
// twenty with the round still going. Progress is a new fg going out OR the books moving the session's version on; while either keeps
// happening the round is alive and the wait goes on.
async function playFreeRound(page, countFrom, tapFrom, sessionPublicId, stallMs, capMs) {
  const saidFrom = rec.console.length;
  let tapped = 0;
  let asked = -1;
  let seen = -1;
  let quiet = 0;
  let finished = null;
  const startedAt = Date.now();
  let movedAt = startedAt;
  while (Date.now() - startedAt < capMs) {
    const row = sessionOf(sessionPublicId);
    if (row?.status === 2) { finished = row; break; }
    const sent = commandsSent(FREE_REQUEST, tapFrom);
    const version = row?.version ?? -1;
    if (sent !== asked || version !== seen) {
      asked = sent;
      seen = version;
      quiet = 0;
      movedAt = Date.now();
    } else {
      if (Date.now() - movedAt > stallMs) break;
      quiet += 1;
      // The tap is for a round that stands waiting for the player; one every five quiet seconds, and never more than the spins a
      // retriggering round could owe.
      if (quiet >= 5 && tapped < 80) {
        quiet = 0;
        const tried = await ev(page, () => window.__slot.freeTap()).catch(() => null);
        if (tried === 'tapped') tapped += 1;
      }
    }
    await page.waitForTimeout(1_000);
  }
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
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-khunglong', '--note', 'genb-khunglong-flow']);
  const pools = poolCount();
  rec.step('633\'s switch opened on this run\'s database, and the books hold NO pool row for it (V1070 writes none)',
    switched.length > 0 && pools === 0, { pools });

  // 🔴 A SIBLING of the family that does have pools, opened for one reason: to give step 2 something to find. The lobby sends
  // its keyed jackpot frame only when some open version has a pool to put on it, so with 633 alone this run's database makes
  // the server send no frame at all - and "no line for kts_9809" would then be true of a lobby that said nothing, which proves
  // nothing (CLAUDE.md §4: a check that finds nothing must show it was looking at data). With 631 open the frame exists and
  // carries kts_9710, and 633's absence from it is a fact about 633.
  const sibling = worker(['game-switch', String(WITH_POOLS.game), 'open', '--by', 'e2e-khunglong', '--note', 'the jackpot board needs a tile on it']);
  rec.step(`${WITH_POOLS.game} opened too, so the lobby has a jackpot board for step 2 to read`, sibling.length > 0, { game: WITH_POOLS.game });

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

    // 2. The lobby's keyed jackpots: 633 is on NO line of them, because it has no pool to put on one. The sibling opened above
    // IS on one, which is what says the frame was read rather than missed.
    const keyed = await until(() => keyedJackpots(), 60_000, 500);
    const tiles = keyed?.tiles ? Object.keys(keyed.tiles) : null;
    rec.step(`the lobby's keyed jackpot frame (10000, JsKt): it carries no line for ${TILE}, while ${WITH_POOLS.tile}, which has pools, is on it`,
      Boolean(keyed) && !keyed.error && Array.isArray(tiles) && tiles.includes(WITH_POOLS.tile) && !(TILE in keyed.tiles),
      { tiles, told: keyed?.tiles?.[TILE] ?? null, sibling: keyed?.tiles?.[WITH_POOLS.tile] ?? null });

    // 3. The tile: the bundle, the scene, the cc30 socket, the join and the jackpot channel that carries nothing.
    const first = await enterGame(page, 'first');
    const jackpotTold = await until(() => rec.cc30.find((m, i) => i >= first.from && m.direction === 'in' && m.ev === JACKPOT_UPDATED), 30_000);
    const socket = rec.sockets.find((s) => s.path === '/socket.io/');
    await page.screenshot({ path: path.join(cfg.artifacts, `khunglong-${cfg.portal}-open.png`) });
    rec.step(`the tile ${TILE}: the scene g9809 on the cc30 socket of the site; the join (${JOIN_REQUEST}) answered with exD.mb = the ladder of ten, exD.eb = the two extra levels, exD.ed = the big win's rates, and the wallet the ledger holds`,
      Boolean(first.tile) && Boolean(first.shown) && socket?.host === cfg.host && Boolean(first.joinSent)
      && first.join?.exD?.mb === LADDER && first.join?.exD?.eb === EXTRA_LADDER && first.join?.exD?.ed === BIG_WINS
      && first.join?.exD?.metaDataUser?.currentWalletAmount === gold()
      && first.join?.gCN === JACKPOT_CHANNEL && first.resume === null && first.shown.trialMode === false
      && first.intro === 'pressed',
      { tile: first.tile, intro: first.intro, socket: socket ?? null, sent: first.joinSent, join: first.join, screen: first.shown });
    // 🔴 The channel is still opened and still answered - the family gives every version one - but a version with no pool has
    // nothing to put in it: jp is an empty object in the join and the jud carries no key at all. The client's jackpot model stays
    // empty for ever, which is why nothing in this phase waits on it.
    const settled = await until(async () => { const v = await slot(page); return digits(v.wallet) === gold() ? v : null; }, 30_000);
    const screen = settled ?? await slot(page);
    rec.step(`the jackpot channel's ${JACKPOT_UPDATED} carries no key, the join's jp is empty, and the game's own jackpot label is blank`,
      jackpotTold?.namespace === JACKPOT_NAMESPACE
      && Object.keys(jackpotTold?.data ?? { a: 1 }).length === 0
      && Object.keys(first.join?.jp ?? { a: 1 }).length === 0
      && (screen.jackpotKeys === null || screen.jackpotKeys.length === 0)
      // 🔴 The total bet is the one figure of this scene drawn SHORT: BetModule hands it to its label as a value
      // (scripts/T294/BetModule.ts:50, ON_UPDATE_VALUE) and the label shortens it, so a bet of 1,000 reads "1K" and digits()
      // would read it as 1. Every other number here - the wallet, the win, the history - comes out with its groups.
      && Boolean(settled) && screen.betLabel === walletLabel(BET),
      { jud: jackpotTold ? { namespace: jackpotTold.namespace, ch: jackpotTold.ch, data: jackpotTold.data } : null,
        jp: first.join?.jp ?? null, screen });

    // The buy button is on screen and pressable from the moment the game is ready. What it asks is NOT read here: the price comes
    // from BuyFeatureModule9809.getTotalExtraBet, and that component sits on a popup node the scene keeps inactive until the
    // button opens it, so nothing live can be asked before the press. Step 7 opens the popup and reads the price there.
    const buyReady = await until(async () => { const v = await slot(page); return v?.buy?.pressable ? v.buy : null; }, 60_000);
    rec.step('the buy button: on screen and pressable before anything has been bought, with its popup still closed',
      Boolean(buyReady) && buyReady.shown && buyReady.pressable && buyReady.panel === false,
      { buy: buyReady ?? (await slot(page))?.buy ?? null });

    // 4. A paid spin that pays nothing, ordered.
    order(ORDER.nothing);
    const blank = await spinThrough(page, 'nothing');
    const blankWallet = await until(async () => { const s = await slot(page); return digits(s.wallet) === gold() ? s : null; }, 30_000);
    rec.step(`a paid spin an operator ordered to pay nothing: ${SPIN_REQUEST} {bId:"${BET_ID}"} answered by a FLAT ${STATE_UPDATED}, the session in the books, the ledger = before − ${BET}, the wallet label = the ledger`,
      blank.ready && blank.pressed === 'pressed' && blank.sent?.bId === BET_ID && blank.step?.sId === SERVICE
      && blank.step?.bId === BET_ID && blank.step?.isT === 'F' && blank.step?.isF === 'T'
      // An ordered blank spin is ONE step: nothing is eaten, so the cascade never starts and no rg is asked for.
      && blank.steps === 1 && blank.respins === 0 && blank.step?.rta === undefined
      && blank.session?.totalBet === BET && blank.session.won === 0 && blank.session.status === 2
      && gold() === blank.before - BET && Boolean(blankWallet),
      { sent: blank.sent, step: blank.step ? { id: blank.step.id, v: blank.step.v, bId: blank.step.bId, isF: blank.step.isF, s: blank.step.s, ss: blank.step.ss, wa: blank.step.wa ?? null, rta: blank.step.rta ?? null } : null,
        steps: blank.steps, respins: blank.respins, books: blank.session, ledger: gold(),
        wallet: (blankWallet ?? await slot(page)).wallet, screen: blank.screen });

    // 5. Two spins the server draws by itself - no order at all, its own draw end to end, cascade and all. A drawn spin opens a
    // free round about one time in sixty, so it may legitimately do so here: the round is played out before the next spin is
    // asked for, because a free round left standing leaves the normal spin unpressable.
    const drawnBefore = gold();
    const drawn = [];
    const drained = [];
    for (const round of [1, 2]) {
      const spun = await spinThrough(page, `drawn ${round}`);
      drawn.push(spun);
      if (spun.step?.id && sessionOf(spun.step.id)?.status === 1) {
        const freeFrom = rec.cc30.length;
        const played = await playFreeRound(page, freeFrom, freeFrom, spun.step.id, 90_000, 900_000);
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
      // Each spin's own cascade: as many rg as the steps after the first, and no more.
      && drawn.every((s) => s.respins === s.steps - 1)
      && gold() === drawnBefore - 2 * BET + paid && Boolean(drawnWallet),
      { sessions: drawnRows, freeRounds: drained, paid, ledger: gold(), wallet: (drawnWallet ?? await slot(page)).wallet,
        cascades: drawn.map((s) => ({ steps: s.steps, respins: s.respins, rta: s.last?.rta ?? null })),
        screens: drawn.map((s) => s.screen) });

    // 6. The free game, ordered - and left in the middle of, which is the only way a session of this version stands open.
    order(ORDER.freeGame);
    const opened = await spinThrough(page, 'free game');
    const freeSession = opened.step?.id ?? null;
    // 🔴 The books row is the one spinThrough caught the moment they stopped asking for a respin, NOT a fresh read: the
    // client starts the free round ITSELF a few seconds after the award (three fg of one cId go out on their own), and a read
    // taken after that finds the session on the FIRST FREE SPIN's own cascade - still open, but next_command 5 again. A run on
    // hitclub-2812b read exactly that (version 6, next 5) and failed a step the game had got right: the award rode the last
    // step of the cascade, rRe absent and rta unmoved, which is all this step is here to prove.
    const openInBooks = opened.session?.status === 1
      ? opened.session
      : freeSession ? await until(() => { const row = sessionOf(freeSession); return row?.status === 1 ? row : null; }, 30_000, 250) : null;
    // 🔴 The free spins ride on the spin's LAST step, not its first: the round opens when the cascade the three Scatters started
    // runs out. FAKE_NEXT_MODE is on for this version (GameConfig9809.ts:16), so no nm or fm is sent at all - the client works the
    // next mode out of rRe and fRe itself (L:3885 _checkNextMode).
    rec.step(`the free game an operator ordered: the paid spin's last step opened ${FREE_SPINS} free spins (fg ${FREE_SPINS}, fta ${FREE_SPINS}) and the session stands open in the books`,
      opened.pressed === 'pressed' && Number(opened.last?.fg) === FREE_SPINS && Number(opened.last?.fta) === FREE_SPINS
      && Number(opened.last?.fRe) === FREE_SPINS && opened.last?.isF === 'F'
      && opened.last?.nm === undefined && opened.last?.fm === undefined
      && opened.last?.rRe === undefined && Boolean(openInBooks) && openInBooks.next === '3',
      { step: opened.last ? { id: opened.last.id, fg: opened.last.fg, fta: opened.last.fta, fRe: opened.last.fRe, s: opened.last.s, ss: opened.last.ss, rta: opened.last.rta ?? null } : null,
        steps: opened.steps, respins: opened.respins, books: openInBooks, screen: opened.screen });

    // The player walks out in the middle of the round and comes back through the tile: the join carries the open session as its resume.
    const left = await ev(page, () => window.__slot.back());
    const toLobby = await until(async () => {
      const s = await ev(page, () => window.__slot.state()).catch(() => null);
      const g = await slot(page).catch(() => null);
      return s?.loggedIn && s.lobby && !g ? s : null;
    }, 90_000, 500);
    const stillOpen = sessionOf(freeSession);
    await page.screenshot({ path: path.join(cfg.artifacts, `khunglong-${cfg.portal}-left-midround.png`) });
    rec.step('out in the middle of the free round: the lobby again, and the session still open in the books',
      left === 'pressed' && Boolean(toLobby) && stillOpen?.status === 1, { left, books: stillOpen });
    const again = await enterGame(page, 'resume');
    const resumed = await until(async () => { const s = await slot(page); return s?.freeTotal ? s : null; }, 60_000, 500);
    await page.screenshot({ path: path.join(cfg.artifacts, `khunglong-${cfg.portal}-resume.png`) });
    // A session of this version stands open at a cascade step (ss 81 or 82, carrying rMx) or between free spins (ss 2, carrying
    // fMx) - and the board it carries is square, five a side until a volcano grows it to six or seven (C/T461/GameDataStore9809.ts
    // :246-285 _getResumeInfo, which reads the board its own ss names and nothing else).
    const board = again.resume?.fMx ?? again.resume?.rMx ?? null;
    const side = Array.isArray(board) ? Math.round(Math.sqrt(board.length)) : 0;
    rec.step('in again through the tile: the join carries the open session as its resume - the free round, its spins left and the board its substate reads',
      Boolean(again.tile) && Boolean(again.shown) && String(again.resumeKey ?? '') !== ''
      && again.resume?.id === freeSession && again.resume?.isF === 'F'
      && Number(again.resume?.fta) === FREE_SPINS && Number(again.resume?.fRe) > 0
      && [2, 8].includes(Number(again.resume?.s)) && [2, 81, 82].includes(Number(again.resume?.ss))
      && Array.isArray(board) && side >= 5 && side <= 7 && side * side === board.length
      && Boolean(resumed) && Number(resumed.freeTotal) === FREE_SPINS,
      { resumeKey: again.resumeKey, resume: again.resume, side, screen: resumed ?? await slot(page) });
    const freeFrom = rec.cc30.length;
    // What the round owes is counted from the paid spin that opened it: the client may have played a spin or two before the player left.
    const round = await playFreeRound(page, opened.from, freeFrom, freeSession, 90_000, 900_000);
    const freeWallet = await until(async () => { const s = await slot(page); return digits(s.wallet) === gold() ? s : null; }, 60_000);
    const freeScreen = await slot(page);
    await page.screenshot({ path: path.join(cfg.artifacts, `khunglong-${cfg.portal}-freegame.png`) });
    // The round can retrigger (three more Scatters collected inside it add five more spins), so what it owes is the total the last
    // frame tells, not five.
    const lastFree = cc30('in', STATE_UPDATED, opened.from).map((m) => m.data).filter(Boolean).pop() ?? null;
    const freeTotal = Number(lastFree?.fta ?? FREE_SPINS);
    rec.step(`the round played out after the resume: ${FREE_REQUEST} asked for every spin it owed, the session finished in the books, and the ledger = before − ${BET} + what it won`,
      Boolean(round.finished) && round.finished.status === 2 && round.finished.totalBet === BET
      && freeTotal >= FREE_SPINS && round.requests === freeTotal
      && gold() === opened.before - BET + round.finished.won && Boolean(freeWallet),
      { requests: round.requests, freeTotal, tapped: round.tapped, books: round.finished, ledger: gold(),
        screen: { wallet: freeScreen.wallet, freeLeft: freeScreen.freeLeft, freeWin: freeScreen.freeWin }, said: said(round.saidFrom) });

    // 7. The BUY button, pressed as a player presses it. An operator's order is laid first and must STILL be waiting afterwards:
    // no order fits a bought bet (KhungLongGame.Fits), and the family leaves one that does not fit for the next plain spin
    // rather than spending it (Cc30SlotSessionStore.ReadLeversAsync).
    order(ORDER.nothing);
    const waitingBefore = ordersWaiting();
    const buyBefore = gold();
    const opening = await ev(page, () => window.__slot.buyOpen());
    const panel = await until(async () => { const v = await slot(page); return v?.buy?.panel ? v.buy : null; }, 30_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `khunglong-${cfg.portal}-buypanel.png`) });
    rec.step(`the buy popup: it opens and prices the round at ${BUY} - ${BUY_PRICE} times the ${BET} of bet level ${BET_LEVEL}, off the join's eb and nothing else`,
      opening === 'pressed' && Boolean(panel) && panel.asked === BUY && digits(panel.price) === BUY && panel.confirmable,
      { opening, panel, want: BUY });

    // The confirm runs the client's own script: check the balance, take the price off its wallet, then send a plain ng with the
    // extra key "1" (slotlib L:5375-5393 makeScriptBuyFeatureSpin). So the wallet on screen must come down by exactly the price.
    const buyFrom = rec.cc30.length;
    const confirmed = await ev(page, () => window.__slot.buyConfirm());
    const buySent = await until(() => cc30('out', SPIN_REQUEST, buyFrom)[0], 20_000);
    // Read BEFORE the round is waited on: the client takes the price off its own wallet in the same script that sends the request,
    // so the figure is up at once - and waiting first would let the round's own winnings land on it.
    const buyWallet = await until(async () => { const v = await slot(page); return digits(v.wallet) === buyBefore - BUY ? v : null; }, 60_000);
    const buyTold = await until(() => cc30('in', STATE_UPDATED, buyFrom)[0], 30_000);
    const buyStep = buyTold?.data ?? null;
    const buySession = buyStep?.id
      ? await until(() => { const row = sessionOf(buyStep.id); return row && (row.status === 2 || row.next !== '5') ? row : null; }, 300_000, 500)
      : null;
    const buySteps = () => cc30('in', STATE_UPDATED, buyFrom).map((m) => m.data).filter((d) => d && d.id === buyStep?.id);
    let buyCounted = -1;
    let buyQuiet = 0;
    await until(() => {
      const now = buySteps().length;
      buyQuiet = now === buyCounted ? buyQuiet + 1 : 0;
      buyCounted = now;
      return buyQuiet >= 3 ? now : null;
    }, 30_000, 400);
    const buyLast = buySteps().pop() ?? null;
    // The price, proved against a pair read together: whatever the round has paid itself by now, the balance is the price lighter
    // than it was. The wallet on screen is read apart, because the client takes the price off locally the instant it confirms
    // (slotlib L:5375-5393) and only credits a win when its own animation is over - so it shows the price taken and nothing yet won.
    const buyPaid = buyStep?.id ? goldWith(buyStep.id) : { balance: gold(), won: 0 };
    rec.step(`the bought round: ${SPIN_REQUEST} {bId:"${BUY_BET_ID}"}, the books take ${BUY}, the ledger = before − ${BUY} + what it has paid so far, and the round opens with ${FREE_SPINS} free spins`,
      confirmed === 'pressed' && buySent?.data?.bId === BUY_BET_ID && buyStep?.bId === BUY_BET_ID && buyStep?.sId === SERVICE
      && buySession?.totalBet === BUY && buySession.status === 1 && buySession.next === '3'
      && Number(buyLast?.fg) === FREE_SPINS && Number(buyLast?.fta) === FREE_SPINS && buyLast?.isF === 'F'
      && buyPaid.balance === buyBefore - BUY + buyPaid.won && Boolean(buyWallet),
      { confirmed, sent: buySent?.data ?? null, books: buySession, paid: buyPaid, before: buyBefore, want: buyBefore - BUY + buyPaid.won,
        last: buyLast ? { id: buyLast.id, bId: buyLast.bId, fg: buyLast.fg, fta: buyLast.fta, fRe: buyLast.fRe, wat: buyLast.wat ?? null } : null,
        wallet: (buyWallet ?? await slot(page)).wallet });

    // The round the player paid for, played out.
    const boughtFrom = rec.cc30.length;
    const bought = await playFreeRound(page, buyFrom, boughtFrom, buyStep?.id, 90_000, 1_500_000);
    const boughtWallet = await until(async () => { const v = await slot(page); return digits(v.wallet) === gold() ? v : null; }, 60_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `khunglong-${cfg.portal}-bought.png`) });
    const boughtLast = cc30('in', STATE_UPDATED, buyFrom).map((m) => m.data).filter(Boolean).pop() ?? null;
    const boughtTotal = Number(boughtLast?.fta ?? FREE_SPINS);
    rec.step(`the bought round played out: ${FREE_REQUEST} asked for every spin it owed, the session finished in the books, and the ledger = before − ${BUY} + what it won`,
      Boolean(bought.finished) && bought.finished.status === 2 && bought.finished.totalBet === BUY
      && boughtTotal >= FREE_SPINS && bought.requests === boughtTotal
      && gold() === buyBefore - BUY + bought.finished.won && Boolean(boughtWallet),
      { requests: bought.requests, freeTotal: boughtTotal, tapped: bought.tapped, books: bought.finished, ledger: gold(),
        wallet: (boughtWallet ?? await slot(page)).wallet, said: said(bought.saidFrom) });

    // 🔴 The order laid before the buy is still there: a bought spin takes none, and the family must not have spent it quietly.
    rec.step('the operator\'s order is still waiting after the bought round: no order fits a bought bet, and one that does not fit is left, not spent',
      ordersWaiting() === waitingBefore && waitingBefore > 0, { waiting: ordersWaiting(), before: waitingBefore });

    // It is still a real order: the next plain spin takes it and pays nothing, which also leaves the books clean for step 10.
    const after = await spinThrough(page, 'the order that waited');
    rec.step('and the next PLAIN spin takes it: one step, nothing paid, the order consumed',
      after.pressed === 'pressed' && after.sent?.bId === BET_ID && after.steps === 1
      && after.session?.won === 0 && after.session.status === 2 && ordersWaiting() === waitingBefore - 1,
      { sent: after.sent, books: after.session, waiting: ordersWaiting() });

    // 8b. Eruptions on the real client, and a page reloaded while the board stands at six.
    //
    // 🔴 What this is for. The server grows the board on the step AFTER the one the client's own guard ran the eruption on
    // (T461/GameDataStore9809.ts:62-67), so the two have to agree cell for cell. Grow when the client did not and the next
    // mx brings thirty-six cells to a five of five: T460/VerticalCascadeModule9809.ts:207 reads positions[t][s] off the end
    // INSIDE A PROMISE, so the board simply stops and no error reaches the page. That is why this hunts for real eruptions
    // instead of trusting a frame check - a stall shows as a round that never finishes, and nothing else shows at all.
    //
    // The hunt: free rounds, ordered one at a time. A round grows its board at least once in 47 % of them (measured on the
    // rules, 60,000 bought rounds), and once grown it STAYS grown for the rest of the round - a free spin opens on the
    // session's own board, only a new paid spin goes back to five. So the reload below has a window of a whole round, not of
    // one step. Ten rounds put the odds of finding none at about one in five hundred.
    const huntFrom = rec.cc30.length;
    const huntBefore = gold();
    const sizeOf = (frame) => (Array.isArray(frame?.mx1) ? Math.round(Math.sqrt(frame.mx1.length)) : null);
    const biggest = (from) => cc30('in', STATE_UPDATED, from).map((m) => sizeOf(m.data)).reduce((a, b) => Math.max(a, b ?? 0), 0);
    let rounds = 0;
    const huntIds = [];
    let sixAt = null;
    let sixSession = null;
    const huntDeadline = Date.now() + 1_500_000;
    while (rounds < 10 && !sixAt && Date.now() < huntDeadline) {
      rounds += 1;
      order(ORDER.freeGame);
      const roundFrom = rec.cc30.length;
      const spun = await spinThrough(page, `eruption hunt ${rounds}`);
      const id = spun.step?.id ?? null;
      if (!id) { continue; }

      huntIds.push(String(id));

      // The round is left to play itself while the frames are watched; the moment a board of six arrives the page is
      // reloaded, mid-round, with the session open in the books.
      const watching = until(() => {
        const big = cc30('in', STATE_UPDATED, roundFrom).find((m) => (sizeOf(m.data) ?? 0) > FIRST_SIZE);
        return big && sessionOf(id)?.status === 1 ? big : null;
      }, 420_000, 500);
      const played = playFreeRound(page, roundFrom, roundFrom, id, 90_000, 900_000);
      const found = await Promise.race([watching, played.then(() => null)]);
      if (found) {
        sixAt = sizeOf(found.data);
        sixSession = id;
        break;
      }

      await played;
    }

    rec.step(`a board that grew past ${FIRST_SIZE} on the real client, found in ${rounds} ordered free round(s)`,
      Boolean(sixAt) && sixAt > FIRST_SIZE && Boolean(sixSession),
      { rounds, size: sixAt, session: sixSession, biggestSeen: biggest(huntFrom) });

    // The reload itself, mid-round: the page is thrown away and built again from nothing, and the join has to bring the
    // round back ON THE BOARD IT GREW TO. 🔴 Nobody had tried this case: a resume of this version reads its board out of the
    // session's substate, and a resume that answered with a five of five would put the client back a size while the books
    // went on at six.
    const reloaded = { size: null, key: null, cols: null, left: null, finished: null };
    if (sixAt) {
      const reloadFrom = rec.cc30.length;
      await page.reload({ waitUntil: 'domcontentloaded' });
      // 🔴 The reload keeps the token, so the login popup does NOT come back - logIn would record its own boot step and fail
      // on a page that is already signed in. The wait is for the lobby, and the popup is answered only if one is shown.
      const backIn = await until(async () => {
        const v = await ev(page, () => (window.__slot ? { ...window.__slot.state(), token: window.__slot.captchaToken() } : null)).catch(() => null);
        if (v?.loggedIn && v.lobby) return 'kept its token';
        if (v?.loginSeen && v.token) return 'asked again';
        return null;
      }, 180_000, 500);
      if (backIn === 'asked again') { await logIn(page); }
      const back = await enterGame(page, 'after the reload at six');
      const join = await until(() => cc30('in', JOIN_RESULT, reloadFrom)[0], 120_000);
      // 🔴 The board the cascade carries on from comes as rMx, under the player's own user id - the one key of the join
      // result that is none of the four the dialect names. fMx1 rides with it inside a free round (nMx1 outside one): that is
      // the board the client traces the walk over and reads the eruption off, and without it the page throws on every frame
      // from the join onwards (docs/cong/go88/HOP-DONG-KHUNG-LONG.md §8).
      // 🔴 The key the board arrives under is chosen by the SUBSTATE, and a reload lands wherever the round happens to
      // be: in the middle of a cascade (ss 81/82) it is rMx, between two free spins (ss 2) it is fMx. Both are the board the
      // round carries on from and both must be the size it grew to - reading only rMx reports "no board at all" for a resume
      // that was perfectly good (a run on hitclub-2812b reloaded at ss 2 and read null while the client sat at six of six).
      const resumed = join?.data
        ? Object.entries(join.data).map(([, v]) => v).find((v) => v && typeof v === 'object' && (Array.isArray(v.rMx) || Array.isArray(v.fMx)))
        : null;
      const resumeBoard = resumed?.rMx ?? resumed?.fMx ?? null;
      reloaded.size = resumeBoard ? Math.round(Math.sqrt(resumeBoard.length)) : null;
      reloaded.key = resumed ? (Array.isArray(resumed.rMx) ? 'rMx' : 'fMx') : null;
      reloaded.sub = resumed?.ss ?? null;
      const settled = await until(async () => { const v = await slot(page); return v?.spinnable || v?.freeLeft ? v : null; }, 120_000);
      reloaded.cols = settled?.cols ?? null;
      reloaded.left = settled?.freeRemain ?? settled?.freeLeft ?? null;
      const rest = await playFreeRound(page, reloadFrom, reloadFrom, sixSession, 90_000, 900_000);
      reloaded.finished = rest.finished;
      rec.reloadedAtSix = reloaded.cols === sixAt && rest.finished?.status === 2 ? sixAt : null;
      await page.screenshot({ path: path.join(cfg.artifacts, `khunglong-${cfg.portal}-sixreload.png`) }).catch(() => {});
      rec.step(`the page reloaded in the middle of a round at ${sixAt}: the join brings the round back on the board it grew to, and the round plays out`,
        Boolean(back) && reloaded.size === sixAt && reloaded.cols === sixAt
        && Boolean(reloaded.finished) && reloaded.finished.status === 2,
        { entered: back, backIn, resumeSize: reloaded.size, resumeKey: reloaded.key, sub: reloaded.sub, clientCols: reloaded.cols, freeLeft: reloaded.left,
          books: reloaded.finished, requests: rest.requests, moving: await ev(page, () => window.__slot.moving()).catch(() => null) });
    }

    const huntRows = `SELECT count(*) FROM game.cc30_slot_session WHERE player_id = ${playerId} AND game_id = ${GAME} AND status <> 2`;
    rec.step('every session of the hunt finished in the books: a board grown on one side and not the other stops the round dead, and nothing else would show it',
      Number(query(huntRows)) === 0 && gold() >= 0,
      { open: Number(query(huntRows)), rounds, ledgerFrom: huntBefore, ledger: gold() });

    // 8. The bet history. The bought round is the one opened: it is the row whose total bet is not the plain 1,000.
    const total = sessionsPlayed();
    const settings = await ev(page, () => window.__slot.settings());
    await page.waitForTimeout(1_500);
    const jackpotButton = await ev(page, () => window.__slot.jackpotHistoryButton());
    const restFrom = rec.rest.length;
    const opened8 = await ev(page, () => window.__slot.betHistoryOpen());
    const rows = await until(async () => { const r = await ev(page, () => window.__slot.betRows()); return r.length > 0 ? r : null; }, 30_000);
    const spinsRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpins');
    // 🔴 The eruption hunt orders free rounds of its own, and they are NEWER than the one step 11 ordered: on a page of
    // six rows step 11's has been pushed off the end. A hunt round is the same thing - a free round at one bet - so the row
    // read for the free dot is step 11's while it is still on the page, and the newest hunt round's once it is not.
    const freeRow = rows?.find((r) => String(r.id) === String(freeSession))
      ?? rows?.find((r) => huntIds.includes(String(r.id)));
    const boughtRow = rows?.find((r) => String(r.id) === String(buyStep?.id));
    await page.screenshot({ path: path.join(cfg.artifacts, `khunglong-${cfg.portal}-history.png`) });
    rec.step('the bet history popup: its rows are the books\' sessions, the free round\'s and the bought round\'s carry the free dot, none of them a jackpot dot, and the bought row\'s stake is the price it paid',
      settings === 'pressed' && opened8 === 'pressed' && Boolean(rows) && rows.length >= 4 && rows.length <= total
      && rows.map((r) => r.id).join(',') === newestSessions(rows.length)
      && spinsRest?.http === 200
      && freeRow?.dots.free === true && boughtRow?.dots.free === true
      && digits(boughtRow?.totalBet) === BUY && digits(freeRow?.totalBet) === BET
      // The coin is the bet level's either way: the bought round costs more coins, never a dearer coin.
      && digits(boughtRow?.denom) === digits(freeRow?.denom)
      && rows.every((r) => r.dots.jackpot === false)
      // 🔴 The jackpot history's button is in the settings panel and switched off: a version with no pool has no such history.
      && jackpotButton.there && !jackpotButton.active,
      { settings, opened: opened8, rows, total, books: newestSessions(rows?.length ?? 0), rest: spinsRest ?? null,
        jackpotButton, want: { bought: BUY, free: BET } });
    const boughtWon = bought.finished?.won ?? 0;
    const pressedDetail = await ev(page, (id) => window.__slot.pressDetail(id), buyStep?.id);
    const detail = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      return d?.shown && digits(d.total) === boughtWon ? d : null;
    }, 30_000);
    const summaryRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpinSummary');
    await page.screenshot({ path: path.join(cfg.artifacts, `khunglong-${cfg.portal}-detail.png`) });
    rec.step('the bought round\'s row opened: getHistoryUserSpinSummary answered and the summary says the session, what its free round paid and what it won in all',
      pressedDetail === 'pressed' && Boolean(detail) && summaryRest?.http === 200
      && digits(detail.total) === boughtWon
      && String(detail.session ?? '').endsWith(String(buyStep?.id).slice(-8)),
      { pressed: pressedDetail, detail, summary: summaryRest ?? null, won: boughtWon });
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

    // 9. Out to the lobby.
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
    await page.screenshot({ path: path.join(cfg.artifacts, `khunglong-${cfg.portal}-lobby.png`) });
    rec.step('out through the back button: the lobby again, its label = the ledger',
      out === 'pressed' && Boolean(lobby) && Boolean(labelled), { out, labels: labelled?.labels ?? lobby?.labels ?? null, ledger });

    // 10. The money. Every session of the run staked a plain bet but the bought one, which staked its price: that is the whole
    // sum the books may hold, and the ledger must be the grant less it plus every win.
    const { bet: staked, won: paidAll } = books();
    const played = sessionsPlayed();
    rec.step('the money: every transaction of the family sums to zero, the stakes are the plain bets plus the one bought round, and the ledger = what the player came in with − every total bet + every win',
      unbalanced() === 0 && played === total
      && staked === ((played - 1) * BET) + BUY && gold() === startedWith - staked + paidAll,
      { unbalanced: unbalanced(), sessions: played, startedWith, staked, want: ((played - 1) * BET) + BUY,
        paid: paidAll, ledger: gold() });
  } finally {
    await browser.close();
  }
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `khunglong-${cfg.portal}-failed.png`) }).catch(() => {});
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
// KL1 taken out of what JP1 left, on the build and table reviewed alone, and only when it came whole.
function introDefectSeen(pageErrors) {
  const table = INTRO_CANVAS_DEFECT.get(`${cfg.portal} ${cfg.clientCommit}`);
  if (table === undefined) return { pageErrors, thrown: rec.thrown, introCanvasTable: null };
  const reviewed = { expected: table, served: cfg.clientTable || null, same: cfg.clientTable === table };
  if (!reviewed.same) {
    console.log(`NOTE KL1 not excused: build ${cfg.clientCommit.slice(0, 9)} serves table ${cfg.clientTable || 'none'}, not ${table}, the one reviewed`);
    return { pageErrors, thrown: rec.thrown, introCanvasTable: reviewed };
  }
  // 🔴 The same throw is recorded TWICE - once as the page's error and once as the client's own (cc._throw -> rec.thrown) - so
  // both lists are named here. A thrown entry carries its first stack lines inside text; a page error carries them in where.
  const isK1 = (v) => v.text.startsWith("TypeError: Cannot read properties of null (reading '_canvasController')")
    && (/^\s*at \S*onLoad \(/.test(v.where ?? '') || /\|\s*at \S*onLoad \(/.test(v.text));
  // The splash scene's own loads, counted off the client's console: cc.director's timer prints one line a load.
  const loads = rec.console.filter((c) => c.text.includes('LoadScene g9809-VI')).length;
  const errors = pageErrors.filter(isK1).length + rec.thrown.filter(isK1).length;
  const whole = errors > 0 && loads > 0 && errors <= 2 * loads;
  console.log(`NOTE KL1 of build ${cfg.clientCommit.slice(0, 9)} (g9809-VI.fire's Canvas has CustomCanvasModuleSize and no CanvasModuleController): ${errors} errors, ${loads} loads of that scene — ${whole ? 'excused' : 'NOT whole, kept'}`);
  rec.excusedK1 = { table, errors, loads, whole };
  return {
    pageErrors: whole ? pageErrors.filter((v) => !isK1(v)) : pageErrors,
    thrown: whole ? rec.thrown.filter((v) => !isK1(v)) : rec.thrown,
    introCanvasTable: reviewed,
  };
}
const seen = pageErrorsSeen();
const lobbySeen = lobbyDefectSeen(seen.pageErrors);
const introSeen = introDefectSeen(lobbySeen.pageErrors);
// The four cases of the eruption, read back off the run's own frames.
//  grew          - a board that grew: the ordinary eruption, start to finish on the real client.
//  quietThenBlew - a volcano the client could NOT erupt on (its mx1 carried "E", so somebody ate on the step laid on to be
//                  quiet) which erupted on a later step instead. This is the case that used to freeze the board.
//  twoAtOnce     - two volcanoes on one mx1, or a board that grew by two sizes in one step.
//  reloadedAtSix - the page thrown away and rebuilt mid-round on a board past five (the step above sets it).
const erupted = (() => {
  const steps = rec.cc30.filter((m) => m.direction === 'in' && m.ev === STATE_UPDATED && Array.isArray(m.data?.mx1) && m.data.sId === SERVICE);
  const size = (f) => Math.round(Math.sqrt(f.mx1.length));
  const volcanoes = (f) => f.mx1.filter((cell) => typeof cell === 'string' && cell.startsWith('F33')).length;
  let grew = 0;
  let twoAtOnce = 0;
  let quietThenBlew = 0;
  let blocked = false;
  for (let i = 0; i < steps.length; i++) {
    const now = steps[i].data;
    const was = i > 0 ? steps[i - 1].data : null;
    if (volcanoes(now) >= 2) { twoAtOnce += 1; }
    if (!was || was.id !== now.id) { blocked = false; continue; }
    const by = size(now) - size(was);
    if (by > 0) {
      grew += 1;
      if (by > 1) { twoAtOnce += 1; }
      if (blocked) { quietThenBlew += 1; }
      blocked = false;
    } else if (volcanoes(was) > 0 && was.mx1.includes('E')) {
      // The client's guard failed on that frame, so it kept its board; the volcano is still waiting.
      blocked = true;
    }
  }

  return { grew, quietThenBlew, twoAtOnce, reloadedAtSix: rec.reloadedAtSix, sizes: [...rec.colsSeen].sort((a, b) => a - b) };
})();

const checks = [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  ['no uncaught error', introSeen.pageErrors.length === 0 && introSeen.thrown.length === 0, [...introSeen.pageErrors, ...introSeen.thrown].slice(0, 5)],
  ['no request to another origin', rec.foreign.length === 0, rec.foreign.slice(0, 5)],
  ['no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5)],
  ['every REST answer HTTP 200', rec.rest.every((r) => r.http === 200), rec.rest.filter((r) => r.http !== 200).slice(0, 5)],
  ['every socket on the site', sockets.every((h) => h === cfg.host), sockets],
  ['every cc30 frame read', rec.decodeErrors.length === 0, rec.decodeErrors.slice(0, 5)],
  // A bundle of this family has been shipped carrying a SECOND, hash-suffixed copy of a symbol's png, and the client keys its
  // sprite-frame dictionary by the file's own name: the symbol whose key the twin took draws NOTHING while every frame, ledger and
  // reconciliation check stays green (631's did, ten of them). The frame is read off the live cells at every screen read of the
  // run, and a miss really does show (C/T279/SlotSymbolModule.ts:274-279 assigns the null frame and only warns) - the count proves
  // the check saw cells at all. A board of this version opens at 5 x 5, so a run that read fewer than twenty-five cells in all
  // never saw one: without that floor a renamed component or a board that never opened would read as clean.
  // The four cases of the eruption, counted off the frames the run actually saw, so the report can say which of them this
  // run reached and which it did not. Only the first is required: a run that never grew a board has nothing to say about the
  // bug, and the rest come up as the draw allows.
  ['at least one eruption grew a board on the real client', erupted.grew > 0, erupted],
  // 🔴 The client's board and the server's never part company once the client has settled. This is the stall bug end to end:
  // the server grows the board on the step after the client's own guard ran the eruption, so a server that grew when the
  // client did not leaves the client at five while thirty-six cells arrive, and T460/VerticalCascadeModule9809.ts:207 reads
  // past the end of positions[] inside a promise - the board stops and NOTHING is thrown. The sizes the run saw are reported
  // so a run that never grew a board cannot pass this quietly.
  ['the client\'s board and the server\'s are the same size at every settled read', rec.boardSplits.length === 0,
    { splits: rec.boardSplits.slice(0, 5), sizesSeen: [...rec.colsSeen].sort((a, b) => a - b) }],
  // The cleared cell "E" is the one allowance, by name (NO_PICTURE above); it is reported so the allowance can never widen quietly.
  ['every symbol the board showed had its picture, bar the cleared cell', rec.cellsSeen >= BOARD && rec.cellsBlank.length === 0,
    { cellsSeen: rec.cellsSeen, blank: rec.cellsBlank, cleared: rec.cellsCleared }],
  // 🔴 A version with no pool must never ask for the jackpot history: the route is the family's and would answer an empty page,
  // so nothing would break loudly - the scene simply keeps the button switched off, and this is what proves it stayed off.
  ['the jackpot history was never asked for', rec.rest.every((r) => r.path !== JACKPOT_REST),
    rec.rest.filter((r) => r.path === JACKPOT_REST).slice(0, 5)],
];
if (seen.logDeviceTable) checks.push(['the build of the LD1 excuse serves the table reviewed', seen.logDeviceTable.same, seen.logDeviceTable]);
if (lobbySeen.lobbyJackpotTable) checks.push(['the build of the JP1 excuse serves the table reviewed', lobbySeen.lobbyJackpotTable.same, lobbySeen.lobbyJackpotTable]);
if (introSeen.introCanvasTable) checks.push(['the build of the KL1 excuse serves the table reviewed', introSeen.introCanvasTable.same, introSeen.introCanvasTable]);
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, cc30: messages, colsSeen, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-khunglong-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept, colsSeen: [...colsSeen].sort((a, b) => a - b), erupted,
  cc30: messages,
  lobbyJackpotFrames: frames.filter((f) => f.cmd === 10_000).map((f) => ({ atMs: f.atMs, socket: f.socket, direction: f.direction, JsKt: f.body?.JsKt ?? null, gids: [...new Set((f.body?.Js ?? []).map((row) => row.gid))] })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-khunglong-flow`);
process.exit(ok ? 0 : 1);
