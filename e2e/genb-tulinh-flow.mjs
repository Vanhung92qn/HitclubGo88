#!/usr/bin/env node
// Kho Báu Tứ Linh (the lobby's tile kts_9991, the game 628 in the books; docs/cong/go88/HOP-DONG-KHO-BAU-TU-LINH.md) through a gen B
// portal's client: the patched web build, on the site e2e/genb-local.mjs makes (phase tulinh-flow), in a phone's Chromium held
// landscape, driven through the client's own components, as e2e/genb-sontinhthuytinh-flow.mjs drives Sơn Tinh Thuỷ Tinh. The family's
// first game whose EXTRA bet buys something (the four beasts in gold), its first with TWO free games to choose between, and its first
// with four jackpots at every bet level — so this phase is what proves those three against a real browser.
//   1. 628's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer
//      read from the test database); the lobby's balance = the ledger's; all thirty-two pools at their seeds
//   2. the lobby's keyed jackpot frame (10000, JsKt — SlotFrames.LobbyKeyedJackpots): kts_9991 carries the five keys its tile reads
//      (TL_JP_1_GRAND, _2_GRAND, _3_GRAND, _5_GRAND, _6_GRAND — Cc30LobbyTiles), each the ledger's own
//   3. the tile kts_9991: the bundle ktek_slot_9991 and its scene g9991; the cc30 socket on the site (socket.io 2, /socket.io/), the
//      join answered with mBet = the ladder, eBet = the five steps of the extra bet (this game's own key, which no earlier version
//      sends) and metaDataUser.currentWalletAmount = the ledger; the jackpot channel's jud with all thirty-two keys; the wallet label
//      = the ledger, the bet store's own two steps (neither label is money: the bet's is a multiplier "X1" and the extra's is the
//      whole stake shortened), the jackpot label = THIS bet level's GRAND
//   4. a paid spin that pays nothing, as an operator orders it: client-normal-spin-request {betId} answered by state-updated
//      whose step carries the two-character betId, the session in the books, the ledger = before − the stake, the wallet label = the ledger
//   5. two spins the server draws by itself: two more sessions, the ledger = the books
//   6. TOP UP, ordered: the spin opens the choice (six Scatters), the player takes TOP UP, the client plays its six spins by itself,
//      the session is finished in the books and the ledger = before − the stake + what the board held
//   7. FREE GAME, ordered: the spin opens the choice again, the player takes FREE GAME, and
//      🔴 the run LEAVES mid-round and comes back: the tile opened again answers with the session still open, carrying exactly ONE
//      result key (the Ktek group's own ticket: a resume with two makes the client draw the wrong board), the same session id and the free
//      spins it still owes; the spins that are left finish it and the ledger = before − the stake + what it won
//   8. the extra bet driven to the third step (38 coins, which is what unlocks the bowl's MAJOR and GRAND) and the GRAND ordered: the
//      spin opens the golden bowl, the player opens pots until three of a kind, the pop's own cutscene with the amount, THIS level's
//      GRAND back at its seed while the other thirty-one stand where they were, and the ledger up by the pop
//   9. the bet history popup (history/getHistoryUserSpins): its rows are the books' sessions, the TOP UP row, the FREE GAME row and
//      the pop's row carrying their own dots; the pop's row opened (history/getHistoryUserSpinSummary + …Details)
//  10. the jackpot history popup (jackpothistory/slot): the pop's row, its amount
//  11. out through the back button: the lobby again, the balance label = the ledger
//  12. the money: every transaction of the family (reference kind 25) sums to zero, and the ledger = the grant − every total bet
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
  console.error('genb-tulinh-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';
// LD1, the login's defect of these Go88 builds (Go88 VA-CLIENT, "Vá LD1"; not this game's), excused on the build and table
// reviewed alone — the same table and the same narrow excuse as e2e/genb-sontinhthuytinh-flow.mjs's.
const LOG_DEVICE_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['go88 6c6370ff743a35dac7c4a40afffb798a3c06b984', 'cab7c1177d72e13667e86792be807c147ff132b0dfe90cd9de70a218c4bc289e'],
]);
// JP1, the lobby's defect of the builds that do not carry "Vá JP" yet: JackpotsNode.onUpdateJackPotMini reads t[204].length
// unguarded, so a jackpot frame carrying no Thần Tài row throws. This run opens 628 alone, so no frame of it carries a 204 row.
const LOBBY_JACKPOT_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['hitclub d92db989d23bd4e17460c962812fc1b98b264a9a', '241d60eefef3c916596352bd9ee6c8015ea740249a3d21aff90e5138962227e1'],
]);
const GAME = 628;
const TILE = 'kts_9991';
const SERVICE = '9991';
const POOL_PREFIX = 'TL_JP_';
// Games.Slots.TuLinh.TuLinhGame.Ladder: eight bet levels of coins, five steps of the extra bet, and a total bet that is the two
// multiplied (CoinBet.TotalBet = Coin × Coins). The extra bet is not optional here: it BUYS the beasts in gold.
const COINS = [25, 125, 250, 1_250, 2_500, 12_500, 25_000, 62_500];
const EXTRA = [8, 18, 38, 68, 88];
const BET_LEVELS = COINS.length;
const TIERS = [1, 2, 3, 4]; // JackpotTier: Mini, Minor, Major, Grand
const TIER_NAMES = { 1: 'MINI', 2: 'MINOR', 3: 'MAJOR', 4: 'GRAND' };
const GRAND = 4;
const POOLS = BET_LEVELS * TIERS.length; // thirty-two
const BET_LEVEL = 1; // the bet the scene opens at
const COIN = COINS[BET_LEVEL - 1];
// 🔴 Which extra step the scene OPENS at is the client's to choose, not this run's: 9991 opens on the dearest (step 5, every beast
// bought), and the recording does too (extraBetOption "5"). So the opening step is READ from the scene at step 3 and every total
// bet below is figured from it - a run that wrote 200 here would be red on a client that opens anywhere else.
let extraLevel = 0;
let bet = 0;
let betId = '';
// The third step of the extra bet, which is what unlocks the bowl's MAJOR and GRAND
// (docs/cong/go88/THIET-KE-SLOT-KHO-BAU-TU-LINH.md: mua 1-2 ⇒ MINI, MINOR; mua 3-5 ⇒ cả bốn bậc).
const POP_EXTRA_LEVEL = 3;
const POP_BET = COIN * EXTRA[POP_EXTRA_LEVEL - 1]; // 950
const betIdOf = (level, extra) => `${level}${extra}`; // the wire's own key: two characters, bet then extra
// The store keeps both ladders the way the join sent them: an OBJECT keyed from one ({"1":25,…}), not an array.
const ladderOf = (steps) => Object.fromEntries(steps.map((v, i) => [String(i + 1), v]));
const POP_BET_ID = betIdOf(BET_LEVEL, POP_EXTRA_LEVEL);
const LADDER = COINS.map((coin, i) => `${i + 1};${coin}`).join(',');
const EXTRA_LADDER = EXTRA.map((coins, i) => `${i + 1};${coins}`).join(',');
// The five keys the lobby tile reads, of the thirty-two the game keeps (Platform.GameHost Cc30LobbyTiles).
const TILE_LEVELS = [1, 2, 3, 5, 6];
const TILE_KEYS = TILE_LEVELS.map((level) => `${POOL_PREFIX}${level}_GRAND`);
// The two free games the choice offers (TuLinhFrames.Options: FREE GAME then TOP UP) and how many spins each gives.
const OPTION_FREE_GAME = 1;
const OPTION_TOP_UP = 2;
const FREE_GAME_SPINS = 8;
const TOP_UP_SPINS = 6;
const POTS = 12; // the golden bowl: three rows of four (MiniGameDirector9991.js:359-362)
const JACKPOT_CHANNEL = `presence-${SERVICE}-jackpot`;
const JACKPOT_NAMESPACE = `/p-${SERVICE}-jackpot`;
// game.cc30_slot_force kinds (Games.Slots.TuLinh.TuLinhOrders).
const ORDER = { jackpot: 1, freeGame: 2, nothing: 3 };
// The wire's own names, variant A: long (HOP-DONG-KHO-BAU-TU-LINH.md §3).
const JOIN_REQUEST = 'client-join-game-request';
const SPIN_REQUEST = 'client-normal-spin-request';
const OPTION_REQUEST = 'client-free-spin-option-request';
const FREE_REQUEST = 'client-free-spin-request';
const MINI_REQUEST = 'client-mini-game-request';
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
// What one pool holds, as a player is shown it — its Cc30SlotJackpot account (kind 67, owned by the pool), its seed at the least.
const pool = (betLevel, tier) => Number(query(
  `SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.cc30_slot_pool AS p
     LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
    WHERE p.game_id = ${GAME} AND p.bet_level = ${betLevel} AND p.tier = ${tier}`));
const seedOf = (betLevel, tier) => Number(query(
  `SELECT seed FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel} AND tier = ${tier}`));
const contributionBp = (betLevel, tier) => Number(query(
  `SELECT contribution_bp FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel} AND tier = ${tier}`));
// Every pool of the game, by its own key, which is how the keyed jackpot frame names them.
const everyPool = () => Object.fromEntries(
  query(`SELECT string_agg(p.bet_level || '_' || p.tier || '=' || greatest(coalesce(a.balance, 0), p.seed), ',' ORDER BY p.bet_level, p.tier)
           FROM game.cc30_slot_pool AS p LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
          WHERE p.game_id = ${GAME}`)
    .split(',').filter(Boolean)
    .map((row) => {
      const [key, amount] = row.split('=');
      const [level, tier] = key.split('_');
      return [`${POOL_PREFIX}${level}_${TIER_NAMES[Number(tier)]}`, Number(amount)];
    }));
const sessionOf = (publicId) => {
  const row = query(`SELECT id, total_bet, won, status, version, coalesce(next_command::text, '') FROM game.cc30_slot_session WHERE public_id = '${publicId}'`);
  if (!row) return null;
  const [id, totalBet, won, status, version, next] = row.split('|');
  return { id: Number(id), totalBet: Number(totalBet), won: Number(won), status: Number(status), version: Number(version), next };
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
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e-tulinh')`);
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
// 9991's WalletPrefab writes the whole number, grouped (its own Wallet component, as 9999's does), so the wallet is read by its
// DIGITS; the label counts up over ~3 s, so every read of it waits for the number to arrive.
const walletIs = (screen, amount) => digits(screen?.wallet) === amount;
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const restAnswer = (p, from, timeoutMs = 30_000) =>
  until(() => rec.rest.find((r, i) => i >= from && r.path === p) ?? null, timeoutMs, 250);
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
    // The scene's own node paths (g9991L.fire of both clients): what a player reads and what a player presses. 🔴 The scene file
    // is g9991L.fire but its root node is g9991, and this version hangs its bar off GUI/Bottom and GUI/Header, not off GUI.
    wallet: 'Canvas/g9991/GUI/Bottom/WalletPrefab/RealWalletAmount',
    win: 'Canvas/g9991/GUI/Bottom/WinAmountPrefab/Label',
    bet: 'Canvas/g9991/GUI/Bottom/BetPrefab/Label',
    betUp: 'Canvas/g9991/GUI/Bottom/BetPrefab/IncreaseBetBtn',
    extraBet: 'Canvas/g9991/GUI/Bottom/ExtraBetPrefab/Label',
    extraUp: 'Canvas/g9991/GUI/Bottom/ExtraBetPrefab/IncreaseExtraBetBtn',
    extraDown: 'Canvas/g9991/GUI/Bottom/ExtraBetPrefab/ReduceExtraBetBtn',
    jackpot: 'Canvas/g9991/GUI/Header/JackpotPrefab/Background/grand/grandValue',
    spin: 'Canvas/g9991/MainGamePrefab/SlotButtonPrefab/SpinBtn',
    // The choice of free games, and the two it offers: FreeGameOption9991.selectOption(1) is FREE GAME, (2) is TOP UP, and nobody
    // is given for ever — the panel picks one AT RANDOM 30 s after its intro (FreeGameOption9991.js:66-71).
    option: 'Canvas/g9991/Cutscene/FreeGameOption',
    optionFreeGame: 'Canvas/g9991/Cutscene/FreeGameOption/OptionFreeGame',
    optionTopUp: 'Canvas/g9991/Cutscene/FreeGameOption/OptionTopUp',
    optionCredit: 'Canvas/g9991/Cutscene/FreeGameOption/OptionFreeGame/ScatterCredit',
    freeGame: 'Canvas/g9991/FreeGamePrefab',
    freeLeft: 'Canvas/g9991/FreeGamePrefab/RightGroup/SpinTimesPrefab/TotalFreeSpin',
    topUp: 'Canvas/g9991/TopUpPrefab',
    topUpLeft: 'Canvas/g9991/TopUpPrefab/RightGroup/SpinTimesPrefab/TextTop/TotalFreeSpin',
    bowl: 'Canvas/g9991/BonusGamePrefab',
    bowlTable: 'Canvas/g9991/BonusGamePrefab/TableMiniGame',
    bowlCountdown: 'Canvas/g9991/BonusGamePrefab/CountDownText',
    totalWin: 'Canvas/g9991/Cutscene/TotalWinPanel',
    winEffect: 'Canvas/g9991/Cutscene/WinEffect',
    jackpotEffect: 'Canvas/g9991/Cutscene/JackpotWin',
    // 🔴 That \u0008 is not a typo: the node of the pop's amount is named "\bWinAmount" in g9991L.fire - a BACKSPACE character
    // before the word, left in by whoever drew the scene. A path spelt "WinAmount" finds nothing, so the reader read an empty
    // amount through 1348 straight looks at a cutscene that was up all along (28/12). Read the name from the scene, never retype it.
    jackpotEffectAmount: 'Canvas/g9991/Cutscene/JackpotWin/Board/\u0008WinAmount/Text',
    jackpotEffectName: 'Canvas/g9991/Cutscene/JackpotWin/Board/Layout/TextJackpot',
    settings: 'Canvas/g9991/GUI/Other/RightGroup/SettingPrefab/Button',
    settingsPanel: 'Canvas/g9991/Cutscene/SettingPanel',
    betHistoryBtn: 'Canvas/g9991/Cutscene/SettingPanel/Layout/Bet_History_Btn',
    jackpotHistoryBtn: 'Canvas/g9991/Cutscene/SettingPanel/Layout/JP_History_Btn',
    betHistory: 'Canvas/g9991/Cutscene/BetHistory9991',
    // 🔴 The LIST and the DETAIL are two panels of one popup, and two components: BetHistory holds the rows and BetDetailHistory
    // the opened session (T328/BetHistory.js:128-131 swaps History off and Detail on). The list has a nextBtn of its own, so a
    // reader that asked the list for the detail read a null session and pressed the WRONG next button (28/12).
    betDetail: 'Canvas/g9991/Cutscene/BetHistory9991/Panel/Detail',
    jackpotHistory: 'Canvas/g9991/Cutscene/JackpotHistory',
    jackpotHistoryClose: 'Canvas/g9991/Cutscene/JackpotHistory/Panel/ControlPanel/Close',
    settingsBack: 'Canvas/g9991/Cutscene/SettingPanel/BackBtn',
    back: 'Canvas/g9991/GUI/Other/LeftGroup/BackToLobbyPrefab/Button',
    toast: 'Canvas/g9991/Toast/stateText',
  };
  // The amount a cutscene shows is read through the wiring its controller holds, not by a child path (the lesson of
  // e2e/genb-sontinhthuytinh-flow.mjs): the property is a cc.Node or the cc.Label itself, so the reader takes either.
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
    wired(key) {
      const pair = WIRED[key];
      if (!pair) return null;
      const n = this.nodeAt(pair[0]);
      if (!n) return null;
      for (const c of n.getComponents(cc.Component)) {
        const target = c && c[pair[1]];
        if (!target) continue;
        if (target instanceof cc.Label) return target.string;
        // The wiring may point at the HOLDER of the label rather than the label (9991's JackpotWin points at a node whose only
        // child carries it), so a child is looked at too: that way no node name has to be spelt out.
        if (target.getComponent) {
          const l = target.getComponent(cc.Label) ?? (target.getComponentInChildren ? target.getComponentInChildren(cc.Label) : null);
          if (l) return l.string;
        }
      }
      return null;
    },
    shownAt(path) { return this.seen(this.nodeAt(path)); },
    cutscenesShown() {
      const host = this.nodeAt('Canvas/g9991/Cutscene');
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
    press(button) {
      if (!button || !this.seen(button.node) || !button.enabledInHierarchy || !button.interactable) return false;
      cc.Component.EventHandler.emitEvents(button.clickEvents, new cc.Event.EventCustom('touchend', true));
      button.node.emit('click', button);
      return true;
    },
    // 🔴 Not one button of g9991L.fire carries a clickEvent in the scene: every one of them is wired at run time, so a press is
    // the node's own 'click' and nothing else. A reader that looked for handlers would find none and call the game unpressable.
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
    // ---- Kho Báu Tứ Linh's scene: its own director (T557/Director9991.js) and the store the server's session lands in
    // (T557/DataStore9991.js — node.gSlotDataStore.playSession is the state-updated body itself).
    director() { return this.live('Director9991'); },
    game() {
      const d = this.director();
      if (!d) return null;
      const store = d.node.gSlotDataStore || {};
      const session = store.playSession || {};
      const bet = store.slotBetDataStore && store.slotBetDataStore.data ? store.slotBetDataStore.data : {};
      const jp = this.live('Jackpot9991');
      const spin = this.nodeAt(AT.spin);
      const spinButton = spin && spin.getComponent(cc.Button);
      const last = session.lastEvent || {};
      return {
        ready: Boolean(d.readyToPlay), trialMode: Boolean(d.trialMode), mode: store.currentGameMode || null,
        wallet: this.labelAt(AT.wallet), win: this.labelAt(AT.win),
        betLabel: this.labelAt(AT.bet), extraLabel: this.labelAt(AT.extraBet), jackpotLabel: this.labelAt(AT.jackpot),
        // 🔴 Neither label is money: BetPrefab's is a MULTIPLIER ("X1" - Bet9991.js:51, "X" + bet / TOTAL_BET_CREDIT) and
        // ExtraBetPrefab's is the whole stake, shortened ("2.2K" - ExtraBet9991.js:93, currentBetData × currentExtraBetData). The
        // numbers to judge by are the store's own.
        currentBetData: bet.currentBetData ?? null, currentExtraBetData: bet.currentExtraBetData ?? null,
        steps: bet.steps ?? null, extraSteps: bet.extraSteps ?? null,
        // The client keeps its jackpots by the name left once the TL_JP_ prefix is stripped: "<bet step><tier>"
        // (T557/Jackpot9991.js:64-91 — jackpotData[findKeyByValue(STEPS, currentBetData) + "_GRAND"]).
        jackpotKeys: jp && jp.jackpotData ? Object.keys(jp.jackpotData).sort() : null,
        jackpotData: jp && jp.jackpotData ? { ...jp.jackpotData } : null,
        freeSpinOption: store.freeSpinOption ?? null,
        spinnable: Boolean(spinButton && spinButton.interactable && this.seen(spin)),
        sessionId: session.id ?? null, version: session.version ?? null,
        // 🔴 This version's step carries a betId, and it is TWO CHARACTERS: the bet step then the extra step
        // (T561/SlotGameWriter9991.js:28-33 — String(betId).split("")).
        betId: session.betId ?? null,
        isFinished: session.isFinished ?? null, isTrialMode: session.isTrialMode ?? null,
        winAmount: session.winAmount ?? null, winJackpotAmount: session.winJackpotAmount ?? null,
        freeTotal: session.freeGameTotal ?? null, freeRemain: session.freeGameRemain ?? null,
        bowlTotal: session.bonusGameTotal ?? null, bowlRemain: session.bonusGameRemain ?? null,
        potsLeft: session.bonusPlayRemain ?? null,
        bowlMatrix: Array.isArray(session.bonusGameMatrix) ? [...session.bonusGameMatrix] : null,
        extend: session.extend ? { ...session.extend } : null,
        lastEvent: session.lastEvent ? Object.keys(last).sort() : null,
        // This version's results, by their own names (TuLinhFrames.Step): a paid spin's normalGameResult, the choice's
        // freeGameOptionResult, a free spin's freeGameResult.freeGame or .topUp, a pot's bonusGameResult.
        normalGameResult: last.normalGameResult ? { ...last.normalGameResult } : null,
        freeGameOptionResult: last.freeGameOptionResult ? { ...last.freeGameOptionResult } : null,
        freeGameResult: last.freeGameResult ? Object.keys(last.freeGameResult).sort() : null,
        bonusGameResult: last.bonusGameResult ? { ...last.bonusGameResult } : null,
        option: this.shownAt(AT.option) ? { credit: this.labelAt(AT.optionCredit) } : null,
        freeGameShown: this.shownAt(AT.freeGame), topUpShown: this.shownAt(AT.topUp),
        freeLeft: this.labelAt(AT.freeLeft), topUpLeft: this.labelAt(AT.topUpLeft),
        bowlShown: this.shownAt(AT.bowl), bowlCountdown: this.labelAt(AT.bowlCountdown),
        totalWin: this.shownAt(AT.totalWin) ? { win: this.wired('totalWinAmount') } : null,
        jackpotEffect: this.shownAt(AT.jackpotEffect)
          ? { win: this.wired('jackpotEffectWin') ?? this.labelAt(AT.jackpotEffectAmount), name: this.labelAt(AT.jackpotEffectName) } : null,
        winEffect: this.shownAt(AT.winEffect) ? { win: this.wired('winEffectWin') } : null,
        cutscene: this.cutscenesShown(),
        toast: this.labelAt(AT.toast),
      };
    },
    spin() { return this.pressAt(AT.spin); },
    raiseExtraBet() { return this.pressAt(AT.extraUp); },
    // 🔴 A way DOWN as well as up: ExtraBetPrefab's own component carries isCircularExtraBet = false (g9991L.fire, component
    // 6b9c85euj5KCL7hv6C6lBbc), so the raise button goes dead at the top step - and the top step is where this scene opens.
    lowerExtraBet() { return this.pressAt(AT.extraDown); },
    // ---- the choice of free games: the panel's own two nodes. FreeGameOption9991.selectOption(event, option) takes 1 or 2, and
    // the nodes carry no clickEvent, so the option is taken through the component itself when the node's click does not reach it.
    chooseFreeGame(option) {
      const panel = this.live('FreeGameOption9991');
      if (!panel || !this.seen(panel.node)) return 'no choice on screen';
      if (!panel.isReady) return 'the choice is not ready';
      const pressed = this.pressAt(option === 1 ? AT.optionFreeGame : AT.optionTopUp);
      if (pressed === 'pressed' && panel.clicked) return 'pressed';
      panel.selectOption(null, option);
      return panel.clicked ? 'taken through the panel' : `not taken (${pressed})`;
    },
    // ---- the golden bowl: three rows of four pots. A pot is opened by its own node's click, and which cell that is the server
    // learns as 4×(row−1)+col−1 (T559/MiniGameDirector9991.js:359-362). What the player can see of a pot: one already opened
    // carries a beast, one still shut carries nothing.
    pots() {
      const table = this.nodeAt(AT.bowlTable);
      const director = this.live('MiniGameDirector9991');
      const clicked = director && Array.isArray(director.listClickedMiniGame) ? [...director.listClickedMiniGame] : [];
      if (!table) return { pots: [], clicked };
      const pots = [];
      for (let row = 1; row <= 3; row += 1) {
        for (let col = 1; col <= 4; col += 1) {
          const node = table.mainComponent && table.mainComponent.itemTreasure ? table.mainComponent.itemTreasure[`${row}${col}`] : null;
          const item = node && node.mainComponent;
          if (!item) continue;
          pots.push({ cell: 4 * (row - 1) + col - 1, row, col, value: Number(item.itemValue ?? 0), chosen: Boolean(item.isChoosen) });
        }
      }
      return { pots, clicked };
    },
    // The first pot nobody has opened yet, pressed as the player presses it.
    pressPot() {
      const table = this.nodeAt(AT.bowlTable);
      const director = this.live('MiniGameDirector9991');
      const clicked = director && Array.isArray(director.listClickedMiniGame) ? director.listClickedMiniGame : [];
      if (!table || !table.mainComponent) return { pressed: false, why: 'no bowl' };
      for (let row = 1; row <= 3; row += 1) {
        for (let col = 1; col <= 4; col += 1) {
          if (clicked.includes(`${row}${col}`)) continue;
          const node = table.mainComponent.itemTreasure[`${row}${col}`];
          if (!node || !this.seen(node)) continue;
          const button = node.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable);
          if (button && this.press(button)) return { pressed: true, cell: 4 * (row - 1) + col - 1, row, col };
          if (director && typeof director.miniGameClick === 'function') {
            director.miniGameClick({ row, col });
            return { pressed: true, cell: 4 * (row - 1) + col - 1, row, col, through: 'the director' };
          }
        }
      }
      return { pressed: false, why: 'every pot is open', clicked: [...clicked] };
    },
    // ---- the two history popups. Both are rows of the settings panel on this version (g9991L.fire: SettingPanel/Layout).
    settings() { return this.pressAt(AT.settings); },
    betHistoryOpen() { return this.pressAt(AT.betHistoryBtn); },
    jackpotHistoryOpen() { return this.pressAt(AT.jackpotHistoryBtn); },
    betRows() {
      return this.all('BetCellHistory9991').filter((c) => c.isValid && this.seen(c.node)).map((c) => ({
        id: c.playSessionId ?? null,
        session: c.session ? c.session.getComponent(cc.Label).string : null,
        time: c.time ? c.time.getComponent(cc.Label).string : null,
        totalBet: c.totalbet ? c.totalbet.getComponent(cc.Label).string : null,
        won: c.winAmount ? c.winAmount.getComponent(cc.Label).string : null,
        // 🔴 The row's three dots by the names the ROW ITSELF gives them (T556/BetCellHistory9991.js:34-36): dotFree for a FREE
        // GAME (selectedOption 1), dotTopUp for a TOP UP (2) - they are NOT the same dot - and dotBonusJp for a bowl or jackpot
        // win. A reader that invented "dotJackpot" read undefined and called every dot off while the page drew them (28/12).
        dots: { free: Boolean(c.dotFree && c.dotFree.active), topUp: Boolean(c.dotTopUp && c.dotTopUp.active), jackpot: Boolean(c.dotBonusJp && c.dotBonusJp.active) },
        detailButton: Boolean(c.detailBtn && c.detailBtn.activeInHierarchy),
      }));
    },
    pressDetail(id) {
      const cell = this.all('BetCellHistory9991').find((c) => c.isValid && this.seen(c.node) && String(c.playSessionId) === String(id));
      if (!cell) return 'no row';
      const b = cell.detailBtn && cell.detailBtn.getComponent(cc.Button);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no detail button';
    },
    // The opened session's own panel: its component by name, and failing that the one of its node that carries the detail's
    // own wiring — never the list's.
    detailPanel() {
      const node = this.nodeAt(AT.betDetail);
      return this.live('BetDetailHistory')
        ?? (node ? node.getComponents(cc.Component).find((c) => c && c.labelTotalWin !== undefined && c.scrollView !== undefined) ?? null : null);
    },
    betDetail() {
      const v = this.detailPanel();
      if (!v) return null;
      const said = (label) => (label && label.node && label.node.activeInHierarchy ? label.string : null);
      return {
        shown: this.shownAt(AT.betDetail), session: v.sessionId ?? null, title: v.title ? v.title.string : null,
        totalWin: said(v.labelTotalWin), page: v.currentPage ?? null,
        rows: v.table && v.table.node && v.table.node.active ? v.table.node.children.filter((n) => n.active).length : 0,
      };
    },
    detailNext() {
      const v = this.detailPanel();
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
        // The cell's own four labels, by the names T244/BaseCellHistory.js:19-22 gives them (JackpotCellHistory adds only the
        // tier's picture): who won, what they staked, what the pop paid and when.
        rows: cells.map((c) => Object.fromEntries(['account', 'bet', 'winAmount', 'time']
          .map((k) => [k, c[k] && c[k].getComponent ? (c[k].getComponent(cc.Label) || {}).string ?? null : null]))),
        labels: cells.map((c) => c.node.getComponentsInChildren(cc.Label).map((l) => l.string)),
      };
    },
    back() { return this.pressAt(AT.back); },
  };
  window.__slot = h;
  // 🔴 The pop's cutscene is watched FROM INSIDE the page, not by asking across the wire: JackpotWin goes up with an empty amount
  // label and its own tween fills it in (Board/WinAmount/Text, a cc.Label a money tween writes), then BaseCutscene.exit takes the
  // node away again (scripts/T289/BaseCutscene.ts:52-59). A reader that asked a few times a second caught the node but always
  // before the number had arrived, and called the cutscene missing (28/12). Fifty times a second, in the page, it does not.
  h.seenJackpot = { shown: 0, amounts: [] };
  setInterval(() => {
    try {
      if (!h.shownAt(AT.jackpotEffect)) return;
      h.seenJackpot.shown += 1;
      const win = h.wired('jackpotEffectWin') ?? h.labelAt(AT.jackpotEffectAmount);
      if (win && !h.seenJackpot.amounts.includes(win)) h.seenJackpot.amounts.push(win);
    } catch (e) { /* the scene is between frames */ }
  }, 20);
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
// 🔴 The commands the page sent, each counted ONCE: an answer slower than about two seconds makes the client send the same command
// again under the same id, and the server answers it from the step it already wrote - so counting frames counts a slow machine, not
// the game (the lead, 28/12). Variant A names that id commandId, not cId: read the wrong key and every command counts as one.
const commandsSent = (request, from) => new Set(cc30('out', request, from).map((m) => m.data?.commandId)).size;
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const slot = (page) => ev(page, () => window.__slot.game());
// The step of a state-updated frame: variant A nests it under the service and then a data of its own
// (HOP-DONG-KHO-BAU-TU-LINH.md §3).
const stepOf = (told) => (told ? (told.data?.[SERVICE]?.data ?? told.data) : null);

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
  await page.waitForTimeout(1_200);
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

async function spinThrough(page, label) {
  const ready = await until(async () => { const s = await slot(page); return s?.spinnable ? s : null; }, 60_000);
  const from = rec.cc30.length;
  const before = gold();
  const pressed = await ev(page, () => window.__slot.spin());
  const sent = await until(() => cc30('out', SPIN_REQUEST, from)[0], 15_000);
  const told = await until(() => cc30('in', STATE_UPDATED, from)[0], 20_000);
  const step = stepOf(told);
  const session = step?.id ? sessionOf(step.id) : null;
  return { label, ready: Boolean(ready), pressed, from, before, sent: sent?.data ?? null, step, session };
}

// The choice of free games, taken: the panel, the option pressed, and the step the server answers it with. 🔴 The panel does not
// wait for ever — FreeGameOption9991 picks one AT RANDOM 30 s after its intro, so this is not a place to be slow.
async function chooseThrough(page, option) {
  const shown = await until(async () => { const s = await slot(page).catch(() => null); return s?.option ? s : null; }, 120_000, 250);
  const from = rec.cc30.length;
  const taken = await until(() => ev(page, (o) => window.__slot.chooseFreeGame(o), option)
    .then((r) => (r === 'pressed' || r === 'taken through the panel' ? r : null))
    .catch(() => null), 25_000, 500);
  const sent = await until(() => cc30('out', OPTION_REQUEST, from)[0], 30_000);
  const told = await until(() => cc30('in', STATE_UPDATED, from)[0], 30_000);
  return { shown, taken, sent: sent?.data ?? null, step: stepOf(told) };
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-tulinh', '--note', 'genb-tulinh-flow']);
  // Four pools at EVERY bet level, each seeded in coins of its own level (V1045), which is what makes this version the family's
  // first with a whole panel of four tiers that moves with the bet.
  const laid = Number(query(`SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = ${GAME}`));
  const held = everyPool();
  const seeds = Object.fromEntries(TILE_LEVELS.map((level) => [level, seedOf(level, GRAND)]));
  const atSeed = Object.entries(held).every(([key, amount]) => {
    const [level, tier] = key.slice(POOL_PREFIX.length).split('_');
    const id = Number(Object.entries(TIER_NAMES).find(([, name]) => name === tier)[0]);
    return amount === seedOf(Number(level), id);
  });
  // The share of a paid spin the four tiers take adds to 1 %: 15 + 20 + 25 + 40 parts of ten thousand.
  const shares = TIERS.map((tier) => contributionBp(BET_LEVEL, tier));
  rec.step(`628's switch opened on this run's database, ${POOLS} pools (four tiers at each of its ${BET_LEVELS} bet levels), every one at its seed, 1 % of a spin between them (V1045)`,
    switched.length > 0 && laid === POOLS && Object.keys(held).length === POOLS && atSeed
    && shares.reduce((a, b) => a + b, 0) === 100 && seedOf(BET_LEVEL, 1) === 200 * COIN && seedOf(BET_LEVELS, GRAND) === 200_000 * COINS[BET_LEVELS - 1],
    { pools: laid, shares, seeds, mini1: seedOf(1, 1), grand8: seedOf(8, GRAND) });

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

    // 2. The lobby's keyed jackpot: the five keys the tile reads, each the ledger's own.
    const keyed = await until(() => keyedJackpots(), 30_000, 500);
    const told = keyed?.tiles?.[TILE] ?? null;
    const ledgerKeys = Object.fromEntries(TILE_KEYS.map((key, i) => [key, pool(TILE_LEVELS[i], GRAND)]));
    rec.step(`the lobby's keyed jackpot frame (10000, JsKt): ${TILE} carries the ${TILE_KEYS.length} GRAND keys its tile reads, each the ledger's`,
      Boolean(told) && JSON.stringify(Object.keys(told).sort()) === JSON.stringify([...TILE_KEYS].sort())
      && TILE_KEYS.every((key) => told[key] === ledgerKeys[key]),
      { told, ledger: ledgerKeys, tiles: keyed?.tiles ? Object.keys(keyed.tiles) : null });

    // 3. The tile: the bundle, the scene, the cc30 socket, the join and the jackpot channel.
    const from = rec.cc30.length;
    const tile = await until(() => ev(page, (id) => { const o = window.__slot.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 30_000, 1_000);
    const shown = await until(async () => { const s = await slot(page).catch(() => null); return s?.ready ? s : null; }, 180_000, 500);
    const joinSent = cc30('out', JOIN_REQUEST, from)[0];
    const joined = cc30('in', JOIN_RESULT, from)[0];
    const join = joined?.data ?? null;
    const jackpotTold = await until(() => rec.cc30.find((m, i) => i >= from && m.direction === 'in' && m.ev === JACKPOT_UPDATED), 30_000);
    const socket = rec.sockets.find((s) => s.path === '/socket.io/');
    await page.screenshot({ path: path.join(cfg.artifacts, `tulinh-${cfg.portal}-open.png`) });
    rec.step(`the tile ${TILE}: the scene g9991 on the cc30 socket of the site; the join answered with mBet = the ladder, eBet = the five steps of the extra bet, and the wallet the ledger holds`,
      Boolean(tile) && Boolean(shown) && socket?.host === cfg.host && Boolean(joinSent)
      && join?.extendData?.mBet === LADDER && join?.extendData?.eBet === EXTRA_LADDER
      && join?.extendData?.metaDataUser?.currentWalletAmount === gold()
      && join?.groupChannelName === JACKPOT_CHANNEL && shown.trialMode === false,
      { tile, socket: socket ?? null, sent: joinSent?.data ?? null, join, screen: shown });
    const expectedKeys = COINS.flatMap((_, i) => TIERS.map((tier) => `${i + 1}_${TIER_NAMES[tier]}`)).sort();
    const grandHere = pool(BET_LEVEL, GRAND);
    const label = await until(async () => { const s = await slot(page);
      return digits(s.jackpotLabel) === grandHere && EXTRA.includes(s.currentExtraBetData) ? s : null; }, 30_000);
    const screen = label ?? await slot(page);
    // 🔴 The step this run bets at is READ here, never written above: the bet store is the only thing that says where the client
    // opens, and 9991 opens on the DEAREST extra step (5, every beast bought) - the recording says so too (extraBetOption "5").
    extraLevel = EXTRA.indexOf(screen.currentExtraBetData) + 1;
    bet = COIN * (screen.currentExtraBetData ?? 0);
    betId = betIdOf(BET_LEVEL, extraLevel);
    rec.step(`the jackpot channel's jud: all ${POOLS} keys, and the game's GRAND label = the ledger's pool of THIS bet level; the bet store opened at the coin ${COIN} and extra step ${extraLevel} of ${EXTRA.length}, ${bet} a spin, over both whole ladders`,
      jackpotTold?.namespace === JACKPOT_NAMESPACE && Boolean(label)
      && JSON.stringify(screen.jackpotKeys) === JSON.stringify(expectedKeys)
      && walletIs(screen, gold())
      // 🔴 Neither label is money, so neither is judged as money: BetPrefab's is a MULTIPLIER ("X1" - Bet9991.js:51, "X" + bet /
      // TOTAL_BET_CREDIT) and ExtraBetPrefab's is the whole stake, shortened ("2.2K" - ExtraBet9991.js:93, currentBetData ×
      // currentExtraBetData). What is judged is the store's own numbers, and the labels only for the shape they are written in.
      && screen.currentBetData === COIN && extraLevel >= 1
      && JSON.stringify(screen.steps) === JSON.stringify(ladderOf(COINS))
      && JSON.stringify(screen.extraSteps) === JSON.stringify(ladderOf(EXTRA))
      && /^X[0-9.,]+$/.test(String(screen.betLabel ?? '')) && (digits(screen.extraLabel) === bet || /K|M|B/i.test(String(screen.extraLabel ?? ''))),
      { jud: jackpotTold ? { namespace: jackpotTold.namespace, ch: jackpotTold.ch } : null, grand: grandHere, screen, expectedKeys,
        opened: { coin: COIN, extraLevel, bet, betId } });

    // 4. A paid spin that pays nothing, ordered.
    order(ORDER.nothing);
    const blank = await spinThrough(page, 'nothing');
    const blankWallet = await until(async () => { const s = await slot(page); return walletIs(s, gold()) ? s : null; }, 30_000);
    rec.step(`a paid spin an operator ordered to pay nothing: ${SPIN_REQUEST} {betId:"${betId}"} answered by ${STATE_UPDATED}, the session in the books, the ledger = before − ${bet} (the coin ${COIN} × the ${EXTRA[extraLevel - 1]} coins the extra bet costs), the wallet label = the ledger`,
      blank.ready && blank.pressed === 'pressed' && blank.sent?.betId === betId
      && blank.step?.betId === betId && blank.step?.isTrialMode === false && blank.step?.isFinished === true
      && blank.session?.totalBet === bet && blank.session.won === 0 && blank.session.status === 2
      && gold() === blank.before - bet && Boolean(blankWallet),
      { sent: blank.sent, step: blank.step ? { id: blank.step.id, version: blank.step.version, betId: blank.step.betId ?? null,
        isTrialMode: blank.step.isTrialMode ?? null, isFinished: blank.step.isFinished, winAmount: blank.step.winAmount ?? null } : null,
        books: blank.session, ledger: gold(), wallet: (blankWallet ?? await slot(page)).wallet });

    // 5. Two spins the server draws by itself.
    const drawnBefore = gold();
    const drawn = [];
    for (const round of [1, 2]) drawn.push(await spinThrough(page, `drawn ${round}`));
    const paid = drawn.reduce((sum, s) => sum + (s.session?.won ?? 0), 0);
    const drawnWallet = await until(async () => { const s = await slot(page); return walletIs(s, gold()) ? s : null; }, 30_000);
    rec.step('two spins the server drew by itself: two sessions in the books, the ledger = before − two bets + what they paid',
      drawn.every((s) => s.pressed === 'pressed' && s.session?.totalBet === bet && s.session.status === 2)
      && gold() === drawnBefore - 2 * bet + paid && Boolean(drawnWallet),
      { sessions: drawn.map((s) => s.session), paid, ledger: gold(), wallet: (drawnWallet ?? await slot(page)).wallet });

    // 6. TOP UP, ordered: six Scatters open the choice, the player takes the second of the two.
    order(ORDER.freeGame);
    const topUpFrom = rec.cc30.length;
    const openedTopUp = await spinThrough(page, 'the choice, for TOP UP');
    const topUpSession = openedTopUp.step?.id ?? null;
    const choseTopUp = await chooseThrough(page, OPTION_TOP_UP);
    // The client plays the six TOP UP spins by itself (T562/TopUpDirector9991.js:121 under its own auto spin) and shows a result
    // popup that counts up and closes itself, so the page is read on every tick of the wait and the highest number is kept.
    let topUpResult = null;
    const topUpPopups = [];
    let topUpReads = 0;
    let topUpMisread = 0;
    const sawTopUp = (s) => {
      topUpReads += 1;
      if (!s) { topUpMisread += 1; return; }
      for (const popup of s.cutscene ?? []) if (!topUpPopups.includes(popup)) topUpPopups.push(popup);
      const total = s.totalWin;
      if (total?.win && (digits(total.win) ?? 0) >= (digits(topUpResult?.win) ?? 0)) topUpResult = total;
    };
    const topUpBooks = await until(async () => {
      sawTopUp(await slot(page).catch(() => null));
      const row = topUpSession ? sessionOf(topUpSession) : null;
      return row?.status === 2 ? row : null;
    }, 300_000, 300);
    // 🔴 TOP UP can give itself more spins: a "+1 SPIN" on the board adds one (TuLinhReels.TopUpPlusWeight), so the number of
    // requests is only ever compared DOWNWARDS against the six it opened with.
    // 🔴 The count is WAITED FOR, not taken once the books have settled: the books are read straight off PostgreSQL while the
    // frames come through Playwright's own event pipe, so on a busy machine the row says the round is over before Node has been
    // handed the last request it was made of. Snapshotting there counted 7 of 8 and called the client short (28/12).
    const topUpRequests = await until(() => { const n = commandsSent(FREE_REQUEST, topUpFrom); return n >= TOP_UP_SPINS ? n : null; }, 30_000, 250)
      ?? commandsSent(FREE_REQUEST, topUpFrom);
    const topUpWallet = await until(async () => { const s = await slot(page); return walletIs(s, gold()) ? s : null; }, 60_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `tulinh-${cfg.portal}-topup.png`) });
    rec.step(`TOP UP: the ordered spin opened the choice of two, the player took TOP UP, the client asked ${FREE_REQUEST} at least its ${TOP_UP_SPINS} times by itself, and the ledger = before − ${bet} + what the board held`,
      openedTopUp.pressed === 'pressed' && Boolean(choseTopUp.shown) && Boolean(choseTopUp.taken)
      && choseTopUp.step?.lastEvent?.freeGameOptionResult?.freeGameType === OPTION_TOP_UP
      && choseTopUp.step?.freeGameTotal === TOP_UP_SPINS && topUpRequests >= TOP_UP_SPINS
      && topUpBooks?.status === 2 && topUpBooks.totalBet === bet
      && gold() === openedTopUp.before - bet + topUpBooks.won && Boolean(topUpWallet),
      { opened: openedTopUp.step ? { id: topUpSession, lastEvent: Object.keys(openedTopUp.step.lastEvent ?? {}) } : null,
        chose: { taken: choseTopUp.taken, sent: choseTopUp.sent,
          option: choseTopUp.step?.lastEvent?.freeGameOptionResult?.freeGameType ?? null, total: choseTopUp.step?.freeGameTotal ?? null },
        requests: topUpRequests, books: topUpBooks, popup: topUpResult, popupsSeen: topUpPopups,
        reads: topUpReads, misread: topUpMisread, ledger: gold(), wallet: (topUpWallet ?? await slot(page)).wallet });

    // 7. FREE GAME, ordered, and LEFT in the middle of it.
    order(ORDER.freeGame);
    const freeFrom = rec.cc30.length;
    const openedFree = await spinThrough(page, 'the choice, for FREE GAME');
    const freeSession = openedFree.step?.id ?? null;
    const choseFree = await chooseThrough(page, OPTION_FREE_GAME);
    // Out of the game while the free spins are still running, and in again. 🔴 The resume must carry EXACTLY ONE result key
    // (the Ktek group's own ticket: two make the client draw the wrong board) and the session as it stands.
    const leftMid = await ev(page, () => window.__slot.back());
    await until(async () => { const s = await ev(page, () => window.__slot.state()).catch(() => null); const g = await slot(page).catch(() => null); return s?.lobby && !g ? s : null; }, 90_000, 500);
    const backFrom = rec.cc30.length;
    await until(() => ev(page, (id) => { const o = window.__slot.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 30_000, 1_000);
    const again = await until(async () => { const s = await slot(page).catch(() => null); return s?.ready && s.sessionId ? s : null; }, 180_000, 500);
    const rejoin = cc30('in', JOIN_RESULT, backFrom)[0]?.data ?? null;
    // The open session rides on the join's answer under the PLAYER'S OWN id (Cc30SlotGame.JoinAsync), picked out by its stateType.
    const resumed = rejoin ? Object.values(rejoin).find((v) => v && typeof v === 'object' && v.stateType === SERVICE) ?? null : null;
    const resultKeys = Object.keys(resumed?.lastEvent ?? {});
    await page.screenshot({ path: path.join(cfg.artifacts, `tulinh-${cfg.portal}-resumed.png`) });
    rec.step('out of the game mid FREE GAME and in again: the scene comes back on the same session, and the resume carries exactly one result key and the free spins it still owes',
      leftMid === 'pressed' && Boolean(again) && String(again.sessionId) === String(freeSession)
      // ONE key, and which of the two it is depends on how far the client had got: the free spins it plays by itself land one
      // after another, so a leave caught before the first of them resumes on the paid spin's own board instead.
      && resultKeys.length === 1 && ['freeGameResult', 'normalGameResult'].includes(resultKeys[0])
      && resumed?.betId === betId && resumed.isFinished === false
      && resumed.freeGameTotal === FREE_GAME_SPINS && resumed.freeGameRemain >= 0
      && resumed.freeGameRemain === again.freeRemain,
      { rejoin: resumed ? { id: resumed.id, betId: resumed.betId, isFinished: resumed.isFinished,
        freeGameTotal: resumed.freeGameTotal, freeGameRemain: resumed.freeGameRemain, lastEvent: resultKeys } : null,
        screen: again ? { sessionId: again.sessionId, freeTotal: again.freeTotal, freeRemain: again.freeRemain } : null });
    let freeResult = null;
    const freePopups = [];
    const sawFree = (s) => {
      if (!s) return;
      for (const popup of s.cutscene ?? []) if (!freePopups.includes(popup)) freePopups.push(popup);
      const total = s.totalWin;
      if (total?.win && (digits(total.win) ?? 0) >= (digits(freeResult?.win) ?? 0)) freeResult = total;
    };
    const freeBooks = await until(async () => {
      sawFree(await slot(page).catch(() => null));
      const row = freeSession ? sessionOf(freeSession) : null;
      return row?.status === 2 ? row : null;
    }, 300_000, 300);
    const freeRequests = await until(() => { const n = commandsSent(FREE_REQUEST, freeFrom); return n >= FREE_GAME_SPINS ? n : null; }, 30_000, 250)
      ?? commandsSent(FREE_REQUEST, freeFrom);
    const freeWallet = await until(async () => { const s = await slot(page); return walletIs(s, gold()) ? s : null; }, 60_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `tulinh-${cfg.portal}-freegame.png`) });
    rec.step(`FREE GAME: the player took the first of the two, the ${FREE_GAME_SPINS} spins were asked for and played through the leave, the session is finished in the books, and the ledger = before − ${bet} + what it won`,
      Boolean(choseFree.taken) && choseFree.step?.lastEvent?.freeGameOptionResult?.freeGameType === OPTION_FREE_GAME
      && choseFree.step?.freeGameTotal === FREE_GAME_SPINS && freeRequests >= FREE_GAME_SPINS
      && freeBooks?.status === 2 && freeBooks.totalBet === bet
      && gold() === openedFree.before - bet + freeBooks.won && Boolean(freeWallet),
      { chose: { taken: choseFree.taken, option: choseFree.step?.lastEvent?.freeGameOptionResult?.freeGameType ?? null,
        total: choseFree.step?.freeGameTotal ?? null },
        requests: freeRequests, books: freeBooks, popup: freeResult, popupsSeen: freePopups,
        ledger: gold(), wallet: (freeWallet ?? await slot(page)).wallet });

    // 8. The extra bet driven to its third step, and the GRAND ordered: the golden bowl.
    // 🔴 DRIVEN, not raised: where the scene opens is the client's to choose (here the top step), so the run presses whichever of
    // the two buttons takes it towards the step it wants and stops when the STORE says it is there. A fixed run of raises would be
    // red on this client, whose raise button is dead at the top (isCircularExtraBet = false).
    const want = EXTRA[POP_EXTRA_LEVEL - 1];
    const presses = [];
    for (let i = 0; i < 4 * EXTRA.length; i += 1) {
      const now = (await slot(page)).currentExtraBetData;
      if (now === want) break;
      // 🔴 A press that does not land is not a failure: the two buttons are dead while the round before is still playing itself
      // out (Director.disableBet / ENABLE_BET, and the FREE GAME's own ending runs on after the books have settled), so the run
      // waits a moment and presses again. What it judges is where the store ENDS UP, not that every press landed (28/12).
      const press = await ev(page, (down) => (down ? window.__slot.lowerExtraBet() : window.__slot.raiseExtraBet()), now > want);
      presses.push(press);
      if (press !== 'pressed') { await page.waitForTimeout(1_000); continue; }
      await until(async () => (await slot(page)).currentExtraBetData !== now, 10_000, 100);
    }
    const atThird = await until(async () => { const s = await slot(page); return s.currentExtraBetData === want ? s : null; }, 30_000);
    rec.step(`the extra bet driven from the step the scene opened at (${extraLevel}) to its third (${want} coins), which is what unlocks the bowl's MAJOR and GRAND`,
      (extraLevel === POP_EXTRA_LEVEL || presses.includes('pressed')) && Boolean(atThird)
      && atThird.currentExtraBetData === want,
      { from: extraLevel, presses, currentExtraBetData: atThird?.currentExtraBetData ?? null,
        extraLabel: atThird?.extraLabel ?? (await slot(page)).extraLabel, betLabel: atThird?.betLabel ?? null });

    const poolBefore = pool(BET_LEVEL, GRAND);
    const othersBefore = everyPool();
    const popAmount = poolBefore + Math.floor((POP_BET * contributionBp(BET_LEVEL, GRAND)) / 10_000);
    order(ORDER.jackpot, GRAND);
    const bowlFrom = rec.cc30.length;
    const popped = await spinThrough(page, 'the golden bowl');
    const popSession = popped.step?.id ?? null;
    const bowl = await until(async () => {
      const s = await slot(page).catch(() => null);
      if (!s?.bowlShown) return null;
      const board = await ev(page, () => window.__slot.pots()).catch(() => null);
      return board && board.pots.length === POTS ? { screen: s, board } : null;
    }, 180_000, 250);
    rec.step(`the GRAND an operator ordered: the spin opened the golden bowl, ${POTS} pots and none of them chosen`,
      popped.pressed === 'pressed' && popped.sent?.betId === POP_BET_ID && popped.step?.bonusGameRemain === 1
      && popped.step?.bonusPlayRemain === POTS && Boolean(bowl) && bowl.board.pots.every((p) => !p.chosen)
      && popped.session?.status === 1,
      { step: popped.step ? { id: popSession, bonusGameTotal: popped.step.bonusGameTotal ?? null, bonusGameRemain: popped.step.bonusGameRemain ?? null,
        bonusPlayRemain: popped.step.bonusPlayRemain ?? null, lastEvent: Object.keys(popped.step.lastEvent ?? {}) } : null,
        pots: bowl?.board ?? null, books: popped.session });

    // 🔴 The pop's own cutscene is WATCHED, not waited for: the client plays JackpotWin from inside the bowl's script queue,
    // between the last pot opening and the game leaving the bowl, and BaseCutscene.exit puts the node back to inactive when it is
    // over (scripts/T289/BaseCutscene.ts:52-59). A run that only looked once the books had settled arrived to an empty screen and
    // called the cutscene missing (28/12). So every read of the page from the first pick on keeps what it saw.
    const popSaw = { cutscenes: [], jackpotEffect: null, totalWin: null, winEffect: null };
    const watchPop = (s) => {
      if (!s) return s;
      for (const name of s.cutscene ?? []) if (!popSaw.cutscenes.includes(name)) popSaw.cutscenes.push(name);
      if (s.jackpotEffect?.win && (digits(s.jackpotEffect.win) ?? 0) >= (digits(popSaw.jackpotEffect?.win) ?? 0)) popSaw.jackpotEffect = s.jackpotEffect;
      if (s.totalWin?.win && (digits(s.totalWin.win) ?? 0) >= (digits(popSaw.totalWin?.win) ?? 0)) popSaw.totalWin = s.totalWin;
      if (s.winEffect?.win && (digits(s.winEffect.win) ?? 0) >= (digits(popSaw.winEffect?.win) ?? 0)) popSaw.winEffect = s.winEffect;
      return s;
    };

    // 🔴 The bowl does not wait for the player: MiniGameDirector9991 arms a countdown the moment it opens and picks a pot AT
    // RANDOM when it fires (its own countdown label says so out loud), and a pick re-arms it. So nothing below may count on a
    // fixed number of picks: what it checks is that the server and the board agree and that the three of a kind pays the GRAND.
    const picks = [];
    while (picks.length < POTS) {
      const sent = commandsSent(MINI_REQUEST, bowlFrom);
      const row = popSession ? sessionOf(popSession) : null;
      if (row?.status === 2) break;
      const board = await ev(page, () => window.__slot.pots()).catch(() => null);
      if (!board || board.clicked.length >= POTS) break;
      picks.push(await ev(page, () => window.__slot.pressPot()));
      await until(() => { const n = commandsSent(MINI_REQUEST, bowlFrom); return n > sent ? n : null; }, 60_000, 250);
      await until(async () => {
        const s = watchPop(await slot(page).catch(() => null));
        return s && (s.potsLeft ?? POTS) <= POTS - (picks.length) ? s : null;
      }, 30_000, 250);
    }
    const popBooks = popSession
      ? await until(async () => { watchPop(await slot(page).catch(() => null)); const row = sessionOf(popSession); return row?.status === 2 ? row : null; }, 180_000, 250)
      : null;
    // The same wait as the two free rounds above: the frames trail the books on a busy machine.
    await until(() => (commandsSent(MINI_REQUEST, bowlFrom) >= picks.filter((p) => p.pressed === true).length ? true : null), 30_000, 250);
    const won = popBooks?.won ?? 0;
    const jackpotSeen = await until(async () => {
      watchPop(await slot(page).catch(() => null));
      const seen = await ev(page, () => window.__slot.seenJackpot).catch(() => null);
      return seen?.amounts.some((win) => digits(win) === popAmount) ? seen : null;
    }, 120_000, 250) ?? await ev(page, () => window.__slot.seenJackpot).catch(() => null);
    const effect = jackpotSeen?.amounts.find((win) => digits(win) === popAmount) ?? null;
    const popWallet = await until(async () => { const s = await slot(page); return walletIs(s, gold()) ? s : null; }, 120_000, 500);
    const othersAfter = everyPool();
    // 🔴 The other three tiers of THIS bet level do NOT stand still, and a run that demanded they did was wrong (28/12): the
    // pop's own spin pays its share into all four pools of its level before one of them is won (JackpotLadder.Contribution), so
    // what stands still is every pool of the OTHER seven levels, and the three here must have grown by exactly that share.
    const otherLevelsStood = Object.entries(othersBefore)
      .filter(([key]) => !key.startsWith(`${POOL_PREFIX}${BET_LEVEL}_`))
      .every(([key, amount]) => othersAfter[key] === amount);
    const hereGrew = TIERS.filter((tier) => tier !== GRAND).map((tier) => {
      const key = `${POOL_PREFIX}${BET_LEVEL}_${TIER_NAMES[tier]}`;
      return { key, before: othersBefore[key], after: othersAfter[key], share: Math.floor((POP_BET * contributionBp(BET_LEVEL, tier)) / 10_000) };
    });
    const hereGrewRight = hereGrew.every((p) => p.after === p.before + p.share);
    await page.screenshot({ path: path.join(cfg.artifacts, `tulinh-${cfg.portal}-jackpot.png`) });
    rec.step(`the golden bowl's three of a kind: ${MINI_REQUEST} once a pot, the pop's own cutscene with the amount, THIS level's GRAND back at its seed, its other three tiers up by this spin's share and the ${POOLS - 8} pools of the other levels untouched, and the ledger up by the whole win`,
      picks.some((p) => p.pressed === true) && commandsSent(MINI_REQUEST, bowlFrom) >= 3
      && popBooks?.status === 2 && popBooks.totalBet === POP_BET
      && popSaw.cutscenes.includes('JackpotWin') && (jackpotSeen?.shown ?? 0) > 0
      && Boolean(effect) && popAmount >= poolBefore
      && won >= popAmount && pool(BET_LEVEL, GRAND) === seedOf(BET_LEVEL, GRAND)
      && otherLevelsStood && hereGrewRight
      && gold() === popped.before - POP_BET + won && Boolean(popWallet),
      { picks, requests: commandsSent(MINI_REQUEST, bowlFrom), pop: popAmount, poolBefore,
        books: popBooks, cutscene: effect, jackpotSeen, cutscenesSeen: popSaw.cutscenes, totalWinSeen: popSaw.totalWin, winEffectSeen: popSaw.winEffect,
        pool: pool(BET_LEVEL, GRAND), seed: seedOf(BET_LEVEL, GRAND), otherLevelsStood, hereGrew,
        ledger: gold(), wallet: (popWallet ?? await slot(page)).wallet });

    // 9. The bet history.
    const total = sessionsPlayed();
    const settings = await ev(page, () => window.__slot.settings());
    await page.waitForTimeout(1_500);
    const restFrom = rec.rest.length;
    const openedHistory = await ev(page, () => window.__slot.betHistoryOpen());
    const rows = await until(async () => { const r = await ev(page, () => window.__slot.betRows()); return r.length > 0 ? r : null; }, 30_000);
    const spinsRest = await restAnswer('/history/getHistoryUserSpins', restFrom);
    const newest = rows?.[0];
    const topUpRow = rows?.find((r) => String(r.id) === String(topUpSession));
    const freeRow = rows?.find((r) => String(r.id) === String(freeSession));
    const popRow = rows?.find((r) => String(r.id) === String(popSession));
    await page.screenshot({ path: path.join(cfg.artifacts, `tulinh-${cfg.portal}-history.png`) });
    rec.step('the bet history popup: its rows are the books\' sessions, the TOP UP row its own dot, the FREE GAME row the free dot and the pop\'s row its jackpot dot',
      settings === 'pressed' && openedHistory === 'pressed' && Boolean(rows) && spinsRest?.http === 200
      && digits(newest?.totalBet) === POP_BET
      && topUpRow?.dots.topUp === true && topUpRow.dots.free === false
      && freeRow?.dots.free === true && freeRow.dots.topUp === false
      && popRow?.dots.jackpot === true,
      { settings, opened: openedHistory, rows, total, rest: spinsRest ?? null });
    const pressedDetail = await ev(page, (id) => window.__slot.pressDetail(id), popSession);
    const detail = await until(async () => {
      const v = await ev(page, () => window.__slot.betDetail());
      return v?.shown && String(v.session) === String(popSession) ? v : null;
    }, 30_000);
    const summaryRest = await restAnswer('/history/getHistoryUserSpinSummary', restFrom);
    await page.screenshot({ path: path.join(cfg.artifacts, `tulinh-${cfg.portal}-detail.png`) });
    rec.step('the pop\'s row opened: getHistoryUserSpinSummary answered and the detail of that very session is drawn',
      pressedDetail === 'pressed' && Boolean(detail) && summaryRest?.http === 200,
      { pressed: pressedDetail, detail, summary: summaryRest ?? null, won, pop: popAmount });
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
    const openedJackpots = await ev(page, () => window.__slot.jackpotHistoryOpen());
    const jackpotHistory = await until(async () => {
      const v = await ev(page, () => window.__slot.jackpotRows());
      return v?.shown && (v.rows.length > 0 || v.labels.length > 0) ? v : null;
    }, 30_000);
    const jackpotRest = await restAnswer('/jackpothistory/slot', jackpotFrom);
    await page.screenshot({ path: path.join(cfg.artifacts, `tulinh-${cfg.portal}-jackpothistory.png`) });
    const shows = JSON.stringify(jackpotHistory?.labels ?? []);
    rec.step('the jackpot history popup: jackpothistory/slot answered, the pop listed with its amount and the player\'s own name, a full page with the crowd\'s pops',
      openedJackpots === 'pressed' && jackpotRest?.http === 200 && jackpotHistory?.empty === false
      && shows.includes(popAmount.toLocaleString('en-US')) && shows.includes(displayName) && jackpotHistory.labels.length >= 6,
      { opened: openedJackpots, rest: jackpotRest ?? null, history: jackpotHistory, pop: popAmount, displayName });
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
    await page.screenshot({ path: path.join(cfg.artifacts, `tulinh-${cfg.portal}-lobby.png`) });
    rec.step('out through the back button: the lobby again, its label = the ledger',
      left === 'pressed' && Boolean(lobby) && Boolean(labelled), { left, labels: labelled?.labels ?? lobby?.labels ?? null, ledger });

    // 12. The money. Six sessions were played at the opening bet and one at the third step of the extra bet.
    const { bet: staked, won: paidAll } = books();
    rec.step('the money: every transaction of the family sums to zero, and the ledger = what the player came in with − every total bet + every win',
      unbalanced() === 0 && sessionsPlayed() === total && staked === (total - 1) * bet + POP_BET
      && gold() === startedWith - staked + paidAll,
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
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `tulinh-${cfg.portal}-failed.png`) }).catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
}
const sockets = [...new Set(rec.sockets.map((s) => s.host))];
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
// C1: a cc.Button whose colour transition has no target writes a colour while the scene is coming down and throws INSIDE the
// engine — the whole stack is cocos2d-js-min, with no game script in it. g9991L.fire has the same full-screen Overlay catchers
// that g9999bL.fire has. Excused, never silently.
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
  // What this run looked at, counted out loud (the Ktek group's own ticket: an e2e that cannot say what it checked proves nothing).
  ['the run played the whole game', rec.steps.filter((s) => s.ok).length >= 16, { steps: rec.steps.length, passed: rec.steps.filter((s) => s.ok).length }],
];
if (seen.logDeviceTable) checks.push(['the build of the LD1 excuse serves the table reviewed', seen.logDeviceTable.same, seen.logDeviceTable]);
if (lobbySeen.lobbyJackpotTable) checks.push(['the build of the JP1 excuse serves the table reviewed', lobbySeen.lobbyJackpotTable.same, lobbySeen.lobbyJackpotTable]);
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, cc30: messages, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-tulinh-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  cc30: messages,
  lobbyJackpotFrames: frames.filter((f) => f.cmd === 10_000).map((f) => ({ atMs: f.atMs, socket: f.socket, direction: f.direction, JsKt: f.body?.JsKt ?? null, gids: [...new Set((f.body?.Js ?? []).map((row) => row.gid))] })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-tulinh-flow`);
process.exit(ok ? 0 : 1);
