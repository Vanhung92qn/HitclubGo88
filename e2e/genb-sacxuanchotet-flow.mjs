#!/usr/bin/env node
// Sắc Xuân Chợ Tết (the lobby's tile kts_9906, the game 622 in the books; docs/cong/go88/HOP-DONG-SAC-XUAN-CHO-TET.md) through a
// gen B portal's client: the patched web build, on the site e2e/genb-local.mjs makes (phase sacxuanchotet-flow), in a phone's
// Chromium held landscape, driven through the client's own components, as e2e/genb-ngokhong-flow.mjs drives 621's.
// 🔴 The version's own shapes, which no flow before it walks: a diamond of SIX reels [2,3,4,4,3,2] - eighteen cells, not a
// rectangle - paid ALL WAYS FROM BOTH ENDS and multiplied by two mascots, a cat on the left that eats the red envelopes and a
// tiger on the right that eats the gold pouches.
//   1. 622's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's
//      answer read from the test database); the lobby's balance = the ledger's
//   2. the lobby's keyed jackpot frame (10000, JsKt - SlotFrames.LobbyKeyedJackpots): kts_9906 carries SEVEN keys, 9906_1_GRAND to
//      9906_7_GRAND, each the ledger's pool of that bet level - the tile's bet tabs read four of them (1, 2, 3 and 5; they skip 4)
//      and jackpotConfig.json the other three, so every level is told (HOP-DONG-SAC-XUAN-CHO-TET.md §7, Cc30LobbyTiles)
//   3. the tile kts_9906: the bundle ktek_slot_9906 and its scene g9906; the cc30 socket on the site (socket.io 2, /socket.io/);
//      the join sent as `jg` and answered under the SHORT keys - exD.mb = the seven-rung ladder, exD.ed = "bw:20;50;80",
//      exD.metaDataUser.currentWalletAmount = the ledger, gCN = the channel, jp = the seven pools; the channel's jud; the wallet
//      label = the ledger, the bet labels the rung's stake and its coin
//   4. a paid spin that pays nothing, as an operator orders it: `ng` {bId:"10".."70"} answered by state-updated whose body is the
//      step ITSELF (nothing under "9906"), eighteen names in mx, no `ss` on a fresh spin and no `pro` ever, the session in the
//      books, the ledger = before − the stake, the wallet label = the ledger
//   5. two spins the server draws by itself: two more sessions, the ledger = the books
//   6. the free game, ordered: the paid spin awards ten spins (fg), the client plays them by itself with `fg` and plays `rg` for
//      every win that took its cells away, the TotalWinPanel shows what the whole session paid, and the ledger follows
//   6b. the two mascots: inside the free game the cat and the tiger are both seen wearing ×2 or more, and neither ever wears
//      more than the server named
//   6c. out of the game mid-session and back in: the join carries the open session back with its board and what it still owes, and
//      the client plays the rest of it out - the one session paying once
//   7. the jackpot, ordered: the free game's first spin lays three jackpot symbols, the pop carries `jp` ALONE (this version gives
//      the house no part in a pop and sends no jpAmt), the cutscene shows it, the pool is back at exactly its seed, and the ledger
//      is up by the whole win
//   8. the bet history popup (history/getHistoryUserSpins): its rows are the books' sessions, "All ways" on each, the free game's
//      row and the pop's row carrying their own dots; the pop's detail (…Summary, then …Details on "next")
//   9. the jackpot history popup (jackpothistory/slot): the pop's row, its amount, the player's own name
//  10. out through the back button, and in and out again: the lobby comes back both times and the board comes up whole
//  11. the money: every transaction of the family (reference kind 25) sums to zero, and the ledger = the grant − every bet + every
//      win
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
  console.error('genb-sacxuanchotet-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';

const GAME = 622;
const TILE = 'kts_9906';
const SERVICE = '9906';
const PREFIX = `${SERVICE}_`; // Config9906.js:86 JP_PREFIX_EVENT
// A bet level's key as the client writes it in mb, a bId and a pool's key (BetLadder.KeyOf): seven rungs, so "1" to "7" with no
// letters - the letters begin at the tenth.
const LEVEL_KEYS = ['1', '2', '3', '4', '5', '6', '7'];
const poolKey = (level) => `${PREFIX}${LEVEL_KEYS[level - 1]}_GRAND`;
// All seven, because the tile's four bet tabs read 9906_1/2/3/5_GRAND - they SKIP level 4 - and jackpotConfig.json:63 names
// 9906_4/6/7_GRAND: two lists that differ, so the server tells every level (Cc30LobbyTiles).
const LOBBY_KEYS = LEVEL_KEYS.map((_, i) => poolKey(i + 1));
const LADDER = '1;1000,2;5000,3;10000,4;50000,5;100000,6;500000,7;1000000';
const SPIN_CREDIT = 25; // Config9906.js:90 TOTAL_BET_CREDIT: a spin is twenty-five coins, whatever the rung
// Eighteen cells, not a rectangle: six reels of two, three, four, four, three and two (Config9906.js:114 TABLE_FORMAT). The rules
// keep a 6 × 4 rectangle with Cc30SlotGrid.NoCell at the foot of the short reels and send only the eighteen that exist.
const CELLS = 18;
// A board the client dressed itself before the first spin shows fewer than all eighteen, and how many is its own business (the lead,
// 28/12): the run asks for a floor and for every cell it DOES show to carry its own picture, never for the same count twice.
const CELLS_AT_LEAST = 10;
const STAKES = LADDER.split(',').map((rung) => Number(rung.split(';')[1]));
const COINS = STAKES.map((stake) => stake / SPIN_CREDIT);
// 🔴 The rung is READ, never forced: the client keeps the last bet it played (T249/gameCommonUtils.getBetValueWithGame, in the
// page's own storage), so the rung the scene opens at is not the config's default on a second run. Step 3 fills these in from what
// the scene shows, and every step after it counts money in them.
let BET_LEVEL = 0;
let BET = 0;
let BET_ID = ''; // the bet level's key and the one extra level's ("0"), as the wire carries them
let COIN = 0;
// 🔴 SacXuanChoTetFrames.BigWins: the join MUST carry it, or UIManager9906 reads bigWinConfig[0] of undefined on the first win.
const BIG_WINS = 'bw:20;50;80';
const JACKPOT_CHANNEL = `presence-${SERVICE}-jackpot`;
const JACKPOT_NAMESPACE = `/p-${SERVICE}-jackpot`;
// game.cc30_slot_force kinds (Games.Slots.SacXuanChoTet.SacXuanChoTetOrders) and the tier a pop names (JackpotTier.Grand).
const ORDER = { jackpot: 1, freeGame: 2, nothing: 3 };
const GRAND = 4;
// What the rules award and cap (SacXuanChoTetPlay): ten free spins for three Scatters, one more for every Scatter inside the free
// game, and three jackpot symbols to pop.
const FREE_SPINS = 10;
// The wire's own names, variant B: the requests SHORT (Cc30SlotWire), the messages long for both stacks.
const JOIN_REQUEST = 'jg';
const SPIN_REQUEST = 'ng';
const FREE_REQUEST = 'fg';
const RESPIN_REQUEST = 'rg';
const JOIN_RESULT = 'client-join-game-result';
const STATE_UPDATED = 'state-updated';
const JACKPOT_UPDATED = 'jud';
// The four REST routes of the cc30 slot family, as the door passes them (HOP-DONG-SAC-XUAN-CHO-TET.md §6).
const CC30_REST = ['/history/getHistoryUserSpins', '/history/getHistoryUserSpinSummary', '/history/getHistoryUserSpinDetails', '/jackpothistory/slot'];
// A number as the client writes it on a bet label (T322/Bet.js through T249/utils.js formatWalletMoney, two decimals and the
// trailing zeros cut): 1,000 is "1K", 40 is "40". The wallet of THIS scene is not shortened - both Wallet components of g9906L.fire
// carry isFormatWallet false - so walletIs reads the plain number there.
const shortOf = (amount) => {
  const units = [[1e18, 'E'], [1e15, 'P'], [1e12, 'T'], [1e9, 'B'], [1e6, 'M'], [1e3, 'K'], [1, '']];
  const [value, symbol] = units.find(([step]) => amount >= step) ?? [1, ''];
  return `${Number((amount / value).toFixed(2))}${symbol}`;
};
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
// What a GRAND of a bet level holds, as a player is shown it - its Cc30SlotJackpot account (kind 67, owned by the pool), its seed
// at the least: Cc30SlotPoolReader reads it the same way.
const pool = (betLevel) => Number(query(
  `SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.cc30_slot_pool AS p
     LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
    WHERE p.game_id = ${GAME} AND p.bet_level = ${betLevel}`));
const seedOf = (betLevel) => Number(query(`SELECT seed FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel}`));
const contributionBp = (betLevel) => Number(query(`SELECT contribution_bp FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel}`));
const poolRows = () => Number(query(`SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = ${GAME}`));
// The session the client is playing, as the books hold it.
const sessionOf = (publicId) => {
  const row = query(`SELECT id, total_bet, won, status, version, pool_level FROM game.cc30_slot_session WHERE public_id = '${publicId}'`);
  if (!row) return null;
  const [id, totalBet, won, status, version, poolLevel] = row.split('|');
  return { id: Number(id), totalBet: Number(totalBet), won: Number(won), status: Number(status), version: Number(version), poolLevel: Number(poolLevel) };
};
// What a session's steps hold: its pop (this version adds no house boost - SacXuanChoTetGame always writes JackpotPop(Grand, 0) -
// so the boost is read only to prove it stays nought), how many steps it took and how many of them were falls.
const popOf = (publicId) => {
  const [jackpot, boost, steps, respins] = query(
    `SELECT coalesce(sum(t.jackpot_won), 0)::bigint, coalesce(sum(t.boost), 0)::bigint, count(*)::bigint,
            count(*) FILTER (WHERE t.command = 5)::bigint
       FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id
      WHERE s.public_id = '${publicId}'`).split('|').map(Number);
  return { jackpot, boost, steps, respins };
};
// The step the pop is on, and the row of the list that opens it: a fall has no row of its own, so it is reached from the last spin
// before it (command 5 is Respin; version - 1 is the index the client pages by).
const popStepOf = (publicId) => {
  const row = query(
    `SELECT t.version - 1,
            (SELECT max(p.version - 1) FROM game.cc30_slot_step AS p
              WHERE p.session_id = t.session_id AND p.command <> 5 AND p.version <= t.version),
            t.command
       FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id
      WHERE s.public_id = '${publicId}' AND t.jackpot_won > 0`);
  if (!row) return null;
  const [at, row0, command] = row.split('|').map(Number);
  return { at, row: row0, respin: command === 5 };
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
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e-sacxuanchotet')`);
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
  // The scene's own node paths (g9906L.fire, the landscape scene a phone held landscape loads). 🔴 Four nodes of the Cutscene are
  // EMPTY in the scene file - BetHistory, TotalWinPanel, JackpotWin and WinEffect are prefab placeholders whose tree only exists
  // once the game has loaded them - so everything inside them is reached through its component, never through a path.
  const AT = {
    wallet: 'Canvas/g9906/GUI/BottomElements/WalletPrefab/RealWallet',
    win: 'Canvas/g9906/GUI/BottomElements/WinAmountPrefab/Label',
    totalBet: 'Canvas/g9906/GUI/BottomElements/BetPrefab/BetLabel/TotalBet',
    betDenom: 'Canvas/g9906/GUI/BottomElements/BetPrefab/BetLabel/BetDenom',
    jackpot: 'Canvas/g9906/GUI/TopElements/JackpotPrefab/Label',
    spin: 'Canvas/g9906/GUI/BottomElements/NormalButton/SlotButtonV2/Buttons/SpinBtn',
    freeSpinsLeft: 'Canvas/g9906/GUI/BottomElements/FreeButton/TotalFreeSpin',
    // The two boards: this version plays the free game on a table of its own, not on the paid one dressed differently.
    paidTable: 'Canvas/g9906/MainGamePrefab/SlotTable/MaskTable/Table',
    freeTable: 'Canvas/g9906/FreeGamePrefab/SlotTable/MaskTable/Table',
    // The cat on the left and the tiger on the right, this version's own: MascotManager9906 wears their multiplier as a spine skin.
    mascots: 'Canvas/g9906/GUI/MascotHolder',
    // Both histories live behind the one settings panel (g9906L.fire: Cutscene/SettingPanel/Container/Buttons).
    settings: 'Canvas/g9906/GUI/TopElements/SettingPrefab/Button',
    betHistoryBtn: 'Canvas/g9906/Cutscene/SettingPanel/Container/Buttons/BetHistory',
    jackpotHistoryBtn: 'Canvas/g9906/Cutscene/SettingPanel/Container/Buttons/JackpotHistory',
    jackpotHistory: 'Canvas/g9906/Cutscene/JackpotHistory',
    jackpotHistoryClose: 'Canvas/g9906/Cutscene/JackpotHistory/Panel/ControlPanel/Close',
    // The settings panel stays up behind a history that closes, and it covers the back button: it has to be closed by its own X.
    settingsClose: 'Canvas/g9906/Cutscene/SettingPanel/Container/BackBtn',
    back: 'Canvas/g9906/GUI/TopElements/BackToLobbyPrefab/Button',
    toast: 'Canvas/g9906/toast/stateText',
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
    labelAt(path) {
      const n = this.nodeAt(path);
      const l = n && n.getComponent(cc.Label);
      return l ? l.string : null;
    },
    shownAt(path) { return this.seen(this.nodeAt(path)); },
    said(node) {
      const l = node && (node.getComponent(cc.Label) || node.getComponentInChildren(cc.Label));
      return l ? l.string : null;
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
    // A component whether or not its node is on screen: a cutscene fades itself out when it is over, and what it was told to show is
    // still on it afterwards (JackpotWin9906.finish and TotalWinPanel9906.enter both end in exit()).
    any(name) { return this.all(name).find((x) => x.isValid) || null; },
    // Every symbol standing on the board the game is playing on - the paid table or the free one, whichever is up. A symbol node
    // carries a component with changeToSymbol and a staticSymbol node (K/T548/SlotSymbol9906.js:50-69, over T331/SlotSymbol): told
    // a name its table has no picture for, that component leaves the sprite as it was and the cell keeps the picture of whatever
    // stood there, with nothing thrown anywhere.
    boardCells() {
      const tables = [this.nodeAt(AT.paidTable), this.nodeAt(AT.freeTable)].filter(Boolean);
      if (tables.length === 0) return null;
      const found = [];
      const walk = (node, table) => {
        for (const child of node.children) {
          for (const part of child.getComponents(cc.Component)) {
            if (!part || typeof part.changeToSymbol !== 'function' || !part.staticSymbol) continue;
            const sprite = part.staticSymbol.getComponent(cc.Sprite);
            found.push({
              table,
              symbol: part.symbolName ?? null,
              opacity: part.staticSymbol.opacity,
              frame: sprite && sprite.spriteFrame ? (sprite.spriteFrame.name || '(unnamed)') : null,
              onScreen: child.activeInHierarchy && table.activeInHierarchy,
            });
          }

          walk(child, table);
        }
      };
      for (const table of tables) walk(table, table);
      return found.map((cell) => ({ ...cell, table: cell.table === tables[0] ? 'paid' : 'free' }));
    },
    // What cc.Button does when a tap ends on it: its prefab's clickEvents, then 'click' on its node.
    press(button) {
      if (!button || !this.seen(button.node) || !button.enabledInHierarchy || !button.interactable) return false;
      cc.Component.EventHandler.emitEvents(button.clickEvents, new cc.Event.EventCustom('touchend', true));
      button.node.emit('click', button);
      return true;
    },
    pressNode(node) {
      const b = node && node.getComponent(cc.Button);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no button';
    },
    pressAt(path) { return this.pressNode(this.nodeAt(path)); },
    buttonWith(handler, data, root) {
      const r = root || this.scene();
      return (r && r.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable
        && b.clickEvents.some((e) => e.handler === handler && (data === undefined || e.customEventData === data)))) || null;
    },
    pressHandler(handler, data, root) { return this.press(this.buttonWith(handler, data, root)); },
    // A lobby tile (LobbyViewController builds each with clickEvents onClickIConGame and the game's id); one off screen is opened as
    // the lobby's own banners open a game (BannerController.ts:56) - e2e/genb-flow.mjs's openGame.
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
    // ---- Sắc Xuân Chợ Tết's own scene: its director (K/T544/Director9906.js) and the store the server's session lands in
    // (K/T544/DataStore9906.js over T310/DataStorev2 - node.gSlotDataStore.playSession is the state-updated body with its keys
    // renamed, so the names below are the LONG ones even though the wire carried the short ones: T320/MsgKeyMapping and
    // DataStore9906's own _mapNewKeys, which is where rta, lmul, rmul, flmul, frmul, ltwa, rtwa, rpl and nra get theirs).
    director() { return this.live('Director9906'); },
    // The pools, by the key the client keeps them under: T322/Jackpot.js:88-92 strips JP_PREFIX_EVENT ("9906_") off every key the
    // channel names, so what is left is "1_GRAND" … "7_GRAND". This version has NO Jackpot9906 of its own - the label on
    // Canvas/g9906/GUI/TopElements/JackpotPrefab carries the family's shared component.
    jackpotLabel() { return this.live('Jackpot'); },
    // The cat and the tiger, as a player sees them: MascotManager9906 wears each multiplier as a spine skin "x<n>" and remembers
    // which one it put on (K/T546/MascotManager9906.js:302-316 setSkinMultiply, capped at 5 in the paid game and 20 in the free).
    mascots() {
      const m = this.live('MascotManager9906');
      if (!m) return null;
      const skin = (anim) => {
        try { return anim && anim.skeleton && anim.skeleton.skin ? anim.skeleton.skin.name : null; } catch (e) { return null; }
      };
      return {
        mode: m.gameMode ?? null,
        left: m.previousLeftMul ?? null, right: m.previousRightMul ?? null,
        leftSkin: skin(m.leftAnim), rightSkin: skin(m.rightAnim),
        shown: this.shownAt(AT.mascots),
      };
    },
    sacxuanchotet() {
      const d = this.director();
      if (!d) return null;
      const store = d.node.gSlotDataStore || {};
      const session = store.playSession || {};
      const bet = store.slotBetDataStore && store.slotBetDataStore.data ? store.slotBetDataStore.data : {};
      const jp = this.jackpotLabel();
      const spin = this.nodeAt(AT.spin);
      const spinButton = spin && spin.getComponent(cc.Button);
      const total = this.any('TotalWinPanel9906');
      const pop = this.any('JackpotWin9906');
      const effect = this.any('WinEffect9906');
      return {
        ready: Boolean(d.readyToPlay), trialMode: Boolean(d.trialMode), mode: store.currentGameMode || null,
        cells: this.boardCells(),
        mascots: this.mascots(),
        wallet: this.labelAt(AT.wallet), win: this.labelAt(AT.win),
        totalBetLabel: this.labelAt(AT.totalBet), betDenomLabel: this.labelAt(AT.betDenom),
        jackpotLabel: this.labelAt(AT.jackpot),
        currentBetData: bet.currentBetData ?? null, steps: bet.steps ?? null,
        jackpotKeys: jp && jp.jackpotData ? Object.keys(jp.jackpotData).sort() : null,
        jackpotData: jp && jp.jackpotData ? { ...jp.jackpotData } : null,
        spinnable: Boolean(spinButton && spinButton.interactable && this.seen(spin)),
        sessionId: session.id ?? null, version: session.version ?? null, betId: session.betId ?? null,
        isFinished: session.isFinished ?? null, isTrialMode: session.isTrialMode ?? null,
        state: session.state ?? null, subState: session.subState ?? null,
        winAmount: session.winAmount ?? null, winAmountPS: session.winAmountPS ?? null,
        freeAwarded: session.freeGame ?? null, freeTotal: session.freeGameTotal ?? null, freeRemain: session.freeGameRemain ?? null,
        freeWin: session.freeGameWinAmount ?? null, respinRemain: session.respinGameRemain ?? null, respinTotal: session.respinGameTotal ?? null,
        // The two mascots as the SERVER last named them, beside what the scene is wearing.
        leftMultiply: session.leftMultiply ?? null, rightMultiply: session.rightMultiply ?? null,
        freeLeftMultiply: session.freeLeftMultiply ?? null, freeRightMultiply: session.freeRightMultiply ?? null,
        leftWon: session.leftNormalGameWinAmountTotal ?? null, rightWon: session.rightNormalGameWinAmountTotal ?? null,
        jackpot: session.jackpot ?? null,
        // 🔴 This version sends no jpAmt at all: the pool's key and its money ride in jp alone, and the cutscene is filled from
        // that string (K/T544/FreeGameWriter9906.js:155-172 splits the LAST entry on ";" and takes [1] for the amount).
        jpAmt: session.jpAmt ?? null,
        totalWin: total && total.content
          ? { shown: this.shownAt('Canvas/g9906/Cutscene/TotalWinPanel'), target: total.content.winAmount ?? null,
            level: total.content.level ?? null, label: this.said(total.winAmount) }
          : null,
        jackpotWin: pop && pop.content
          ? { shown: this.shownAt('Canvas/g9906/Cutscene/JackpotWin'), target: pop.content.winAmount ?? null,
            tier: pop.content.jackpotType ?? null, label: pop.label ? pop.label.string : null }
          : null,
        winEffect: effect && effect.content ? { target: effect.content.winAmount ?? null, bet: effect.content.currentBetData ?? null } : null,
        freeLeft: this.labelAt(AT.freeSpinsLeft),
        toast: this.labelAt(AT.toast),
      };
    },
    spin() { return this.pressAt(AT.spin); },
    // ---- the two history popups, both opened from the settings panel. 🔴 BetHistory is a prefab PLACEHOLDER in the scene file:
    // every node of it exists only once the game has loaded it, so it is reached through its components.
    settings() { return this.pressAt(AT.settings); },
    betHistoryOpen() { return this.pressAt(AT.betHistoryBtn); },
    jackpotHistoryOpen() { return this.pressAt(AT.jackpotHistoryBtn); },
    betHistoryClose() {
      const v = this.live('BetHistory9906');
      return v && v.closeButton ? this.pressNode(v.closeButton) : 'no bet history';
    },
    // The detail's own way out: 9906 hides the popup's X while a detail page is up and shows a back arrow instead
    // (K/T547/BetDetailHistory9906.js:12-15 hideBetDetailBtn, :43-47 requestTotalPage).
    betDetailBack() {
      const v = this.live('BetDetailHistory9906');
      return v && v.backDetailBtn ? this.pressNode(v.backDetailBtn) : 'no detail';
    },
    // This version has no cell class of its own: BetCellHistory9906.prefab carries the family's shared T244/BetCellHistory, whose
    // dots are freeCircle / jackpotCircle / bonusCircle and whose betLines reads "All ways" for a table that is not 3×5.
    betRows() {
      return this.all('BetCellHistory').filter((c) => c.isValid && this.seen(c.node)).map((c) => ({
        id: c.playSessionId ?? null,
        session: c.session ? c.session.getComponent(cc.Label).string : null,
        time: c.time ? c.time.getComponent(cc.Label).string : null,
        totalBet: c.totalbet ? c.totalbet.getComponent(cc.Label).string : null,
        betDenom: c.betDenom ? c.betDenom.getComponent(cc.Label).string : null,
        won: c.winAmount ? c.winAmount.getComponent(cc.Label).string : null,
        lines: c.betLines ? c.betLines.getComponent(cc.Label).string : null,
        dots: { free: Boolean(c.freeCircle && c.freeCircle.active), jackpot: Boolean(c.jackpotCircle && c.jackpotCircle.active), bonus: Boolean(c.bonusCircle && c.bonusCircle.active) },
        detailButton: Boolean(c.detailBtn && c.detailBtn.activeInHierarchy),
      }));
    },
    pressDetail(id) {
      const cell = this.all('BetCellHistory').find((c) => c.isValid && this.seen(c.node) && String(c.playSessionId) === String(id));
      if (!cell) return 'no row';
      const b = cell.detailBtn && cell.detailBtn.getComponent(cc.Button);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no detail button';
    },
    betDetail() {
      const v = this.live('BetDetailHistory9906');
      if (!v || !this.seen(v.node)) return null;
      // A row opens on its SUMMARY page: K/T547/SlotHistorySummary9906.js over T328/SlotHistorySummaryImagesv2 - "#" + the last
      // eight of the session, what it won, and one line a kind (NORMAL, FREE, JACKPOT; this version drops BONUS and adds a row a
      // pop under them).
      const sum = this.live('SlotHistorySummary9906');
      const label = (l) => (l && l.node && l.node.activeInHierarchy ? l.string : null);
      const kinds = sum && sum.content ? Object.fromEntries(sum.content.children.filter((n) => n.active).map((n) => {
        const item = n.getComponent('ItemWinHistory');
        return [n.typeWin ?? (item ? item.typeWin : '?'), item && item.valueWin ? item.valueWin.getComponent(cc.Label).string : null];
      })) : null;
      return {
        shown: true, session: v.sessionId ?? null, title: v.title ? v.title.string : null,
        // ": <amount>" beside the title. 🔴 On the page a pop is on, K/T547/BetDetailHistory9906.js:140-148 onRequestResponse
        // writes it TWICE - the step's own win, then that win plus latestWinJackpotInfo[0].jackpotAmount - so what is left
        // standing is the pop and the step together. It reads the field as a LIST; an object there would be a TypeError.
        titleWin: v.titleWinAmt && v.titleWinAmt.getComponent ? (v.titleWinAmt.getComponent(cc.Label) || {}).string ?? null : null,
        summary: sum ? { session: label(sum.sessionLabel), totalWin: label(sum.totalWinLabel), kinds } : null,
        totalWin: v.labelTotalWin ? v.labelTotalWin.string : null,
        page: v.currentPage ?? null,
        // 🔴 Unlike 9831, a step of a FALL has a row of its own here (K/T547/BetDetailHistory9906.js:49-84 loadModeItem walks
        // every entry of scroll and names a fall "Respin<n>"), so the list is one row a step plus "Tổng kết" - and no arrow of
        // its own is needed to reach a fall.
        listRows: v.scrollContainer ? v.scrollContainer.children.length : null,
        // What the table itself drew. renderResult turns both panels off and then one of them on at the very END of its work
        // (T328/SlotTableHistory.js:34-45, K/T547/SlotTableHistory9906.js:12-35), so "exactly one up" is the proof it ran
        // through without throwing; a step of a fall shows the paid panel at subState 81 and the free one at 82.
        drew: v.table ? {
          mode: v.table.currentMode ?? null,
          normal: Boolean(v.table.normalGame && v.table.normalGame.active),
          free: Boolean(v.table.freeGame && v.table.freeGame.active),
          cells: v.table.symbolNode ? v.table.symbolNode.children.length : null,
        } : null,
      };
    },
    // The detail's own "next": the page of one step, which is what asks for getHistoryUserSpinDetails
    // (T328/BetDetailHistory.js:371-382 onNextButton).
    detailNext() {
      const v = this.live('BetDetailHistory9906');
      const b = v && v.nextBtn ? v.nextBtn.getComponent(cc.Button) : null;
      if (!b || !b.interactable || !b.node.activeInHierarchy) return 'no next page';
      return this.press(b) ? 'pressed' : 'not pressable';
    },
    // A row of the list on the left, pressed as a player presses it: the row's own button calls onClick, which sends
    // ON_SCROLL_CLICK up with its index (T328/BetHistoryScrollItem.js:11-20) and the detail asks for that page.
    detailRow(index) {
      const v = this.live('BetDetailHistory9906');
      if (!v || !v.scrollContainer) return 'no list';
      const rows = [];
      for (const child of v.scrollContainer.children) {
        const item = child.getComponents(cc.Component).find((c) => c && typeof c.setIndex === 'function' && typeof c.onClick === 'function');
        if (!item) continue;
        rows.push(item.index);
        if (item.index !== index) continue;
        const button = child.getComponent(cc.Button) ?? child.getComponentInChildren(cc.Button);
        if (button) return this.press(button) ? 'pressed' : 'not pressable';
        item.onClick();
        return 'pressed';
      }
      return `no row ${index} among ${JSON.stringify(rows)}`;
    },
    jackpotRows() {
      const v = this.live('JackpotHistory9906');
      if (!v || !this.shownAt(AT.jackpotHistory)) return null;
      const cells = this.all('JackpotCellHistory').filter((c) => c.isValid && this.seen(c.node));
      return {
        shown: true, empty: Boolean(v.noJackpotText && v.noJackpotText.active),
        // The family's shared cell names its four labels time / account / bet / winAmount (T244/BaseCellHistory), and this
        // version adds nothing to it: the name goes through T249/utils.js:728-734 formatUserName, which only trims.
        rows: cells.map((c) => Object.fromEntries(['time', 'account', 'bet', 'winAmount']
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
  // Every symbol seen standing on a board, and the ones that drew nothing; and the moment the player pressed back.
  boardArt: { seen: {}, blank: [], hidden: [] }, leftAtMs: null, firstError: null, afterLeaving: null,
  // The highest each mascot was ever seen WEARING, beside the highest the server ever NAMED for it: maxima, which no poll can
  // race past, and which have to agree because the scene is only ever told a number the store already holds.
  mascot: { freeGameSeen: false, left: 0, right: 0, serverLeft: 0, serverRight: 0, modes: [] },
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
    // The first one whole: the rows above cut the stack to four frames, and a defect of the client is read off the frames below them.
    rec.firstError ??= { atMs: rec.now(), stack: stack.slice(0, 4_000) };
  });
  await context.exposeBinding('__slotToast', (_, message) => rec.toasts.push({ atMs: rec.now(), message }));
  await context.exposeBinding('__slotThrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__slotCsp', (_, v) => rec.csp.push({ atMs: rec.now(), ...v }));
  await context.addInitScript(installHelpers);
  page.on('websocket', (ws) => {
    const url = new URL(ws.url());
    rec.sockets.push({ atMs: rec.now(), path: url.pathname, host: url.host });
    if (url.pathname === '/socket.io/') {
      // The cc30 door's own frames, decoded as the client decodes them (e2e/sicbo-frames.mjs: socket.io 2 over engine.io 3, the XOR
      // key of this connection's socket-info). One decoder a connection.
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
// 🔴 How many COMMANDS went out, not how many frames: the client re-sends a request under the same id when its socket stalls, and
// the server answers each with the same step - which is what the family's idempotency is for (the lead, 28/12). A command's id is
// `cId` on a short-name client like this one; the long-name ones write `commandId`.
const commandsSent = (request, from = 0) => new Set(cc30('out', request, from).map((m) => m.data?.cId)).size;
const ev = (page, fn, arg) => page.evaluate(fn, arg);
// 🔴 Every reading of the scene feeds the picture check, not one board: which symbols a broken bundle blanks out depends on which
// ones land, and a single board of eighteen cells can miss most of the fourteen. The run reads the scene hundreds of times, over
// the paid game, the free game and the pop, so what it saw is nearly every symbol - and the check says how many distinct ones it
// saw, so "clean" cannot mean "looked at nothing".
// 🔴 A cell that shows nothing is a missing picture only when what is under it is not its symbol's own, and only when it STAYS so.
// The symbols of a win go to opacity 0 with their own picture still on them while their spine plays and while the next ones fall.
// It counts on a board at rest - the spin button ready -, or once it has stood in the same cell for HIDDEN_MS.
const HIDDEN_MS = 3_000;
// 🔴 This version's frames are named for the symbol and NOTHING else ("2", "J", "JP"): SlotSymbol9906.changeToSymbol looks the
// name up in a table built from the prefab's sprite-frame list, keyed by each frame's own _name (T249/utils.js:434-441), so a
// cell draws its own picture exactly when the frame standing on it is called what the symbol is called - no prefix, no tail.
// 🔴 9906 IS one of the bundles AK1 names. On the build the two portals serve today (hitclub-2712z, go88-2712z) the thirteen
// symbol frames carry a hash tail - 2_bc4a339e, 3_ebbe25f1, J_df71a894, JP_f2517323 and the rest - so not one cell draws and the
// client throws nothing anywhere. The builds this flow runs on (*-2712b) carry chat 04's AK1 package and measure 0 such names;
// 622's switch opens with that release (backend/src/Platform.Admin/web/public/cc30/622/SOURCES.md).
const ownPicture = (cell) => cell.frame === cell.symbol;
const standing = (seen) => (seen?.cells ?? []).filter((cell) => cell.onScreen && cell.symbol);
const slot = async (page) => {
  const state = await ev(page, () => window.__slot.sacxuanchotet());
  const worn = state?.mascots;
  if (worn) {
    const m = rec.mascot;
    if (worn.mode && !m.modes.includes(worn.mode)) m.modes.push(worn.mode);
    // MascotManager9906.resetData puts both at ×2 the moment the mode stops being normalGame, and the skin with them.
    if (worn.mode && worn.mode !== 'normalGame') m.freeGameSeen = true;
    m.left = Math.max(m.left, Number(worn.left) || 0);
    m.right = Math.max(m.right, Number(worn.right) || 0);
    m.serverLeft = Math.max(m.serverLeft, Number(state.leftMultiply) || 0);
    m.serverRight = Math.max(m.serverRight, Number(state.rightMultiply) || 0);
  }
  const { seen, blank, hidden } = rec.boardArt;
  (state?.cells ?? []).forEach((cell, at) => {
    if (!cell.onScreen || !cell.symbol) { hidden[at] = null; return; }
    seen[cell.symbol] = (seen[cell.symbol] ?? 0) + 1;
    if ((cell.opacity !== 0 && cell.frame !== null) || ownPicture(cell)) { hidden[at] = null; return; }
    if (hidden[at]?.symbol !== cell.symbol) hidden[at] = { symbol: cell.symbol, since: rec.now(), told: false };
    const forMs = rec.now() - hidden[at].since;
    if (hidden[at].told || (!state.spinnable && forMs < HIDDEN_MS) || blank.length >= 40) return;
    hidden[at].told = true;
    blank.push({ symbol: cell.symbol, opacity: cell.opacity, frame: cell.frame, atMs: rec.now(), forMs, atRest: state.spinnable });
  });
  return state;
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

// The keyed jackpot frame the lobby is told (10000 with JsKt): what the tile kts_9906 shows, read from the wire itself.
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

/// One paid spin pressed and read back. 🔴 Variant B: a step rides FLAT in the message, so what comes back IS the step - `nested`
/// is read only to prove nothing is hiding under "9906". `settle` waits for the session to CLOSE: a spin of this version can owe a
/// fall - every board whose win takes its cells away does - and the client then plays the falls out by itself, a step at a time,
/// while the session stays open and its `won` keeps growing. A caller that wants the whole spin must wait for status 2; the step
/// that walks out of a free game halfway wants it still open and asks for no settling.
async function spinThrough(page, label, settle = false) {
  const ready = await until(async () => { const s = await slot(page); return s?.spinnable ? s : null; }, 90_000);
  const from = rec.cc30.length;
  const before = gold();
  const pressed = await ev(page, () => window.__slot.spin());
  const sent = await until(() => cc30('out', SPIN_REQUEST, from)[0], 15_000);
  const told = await until(() => cc30('in', STATE_UPDATED, from)[0], 20_000);
  const step = told?.data ?? null;
  const nested = step?.[SERVICE] ?? null;
  let session = step?.id ? sessionOf(step.id) : null;
  if (settle && step?.id) {
    // Long: a spin the server draws freely can AWARD a free game, and the client then plays ten free spins and their falls out by
    // itself before the session closes - minutes, not seconds.
    session = await until(() => { const row = sessionOf(step.id); return row?.status === 2 ? row : null; }, 600_000, 500) ?? session;
  }
  return { label, ready: Boolean(ready), pressed, from, before, sent: sent?.data ?? null, step, nested, session };
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-sacxuanchotet', '--note', 'genb-sacxuanchotet-flow']);
  // Seven pools, one a bet level, each seeded 20,000 coins OF THAT LEVEL - 800 spins at every rung (V1015).
  const rows = poolRows();
  const seeds = LEVEL_KEYS.map((key, i) => ({ level: i + 1, key: poolKey(i + 1), held: pool(i + 1), seed: seedOf(i + 1), coin: COINS[i] }));
  rec.step('622\'s switch opened on this run\'s database, its SEVEN GRAND pools seeded, one at every bet level - 20,000 coins OF THAT LEVEL (V1015)',
    switched.length > 0 && rows === 7 && seeds.every((p) => p.held === p.seed && p.seed === 20_000 * p.coin),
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
    // 1. What the player came in with: the ledger before a single spin, which step 11 reads the whole run against.
    const startedWith = await logIn(page);

    // 2. The lobby's keyed jackpot: the tile's seven keys, one a bet level. The tile's four bet tabs read 1, 2, 3 and 5 and
    // jackpotConfig.json the other three, so every level has to be told (HOP-DONG-SAC-XUAN-CHO-TET.md §8).
    const keyed = await until(() => keyedJackpots(), 30_000, 500);
    const told = keyed?.tiles?.[TILE] ?? null;
    const want = Object.fromEntries(LOBBY_KEYS.map((key, i) => [key, pool(i + 1)]));
    rec.step(`the lobby's keyed jackpot frame (10000, JsKt): ${TILE} carries all seven keys ${LOBBY_KEYS[0]} … ${LOBBY_KEYS[6]} = the ledger's pools`,
      Boolean(told) && JSON.stringify(Object.keys(told).sort()) === JSON.stringify([...LOBBY_KEYS].sort())
      && LOBBY_KEYS.every((key) => told[key] === want[key]),
      { told, ledger: want, tiles: keyed?.tiles ? Object.keys(keyed.tiles) : null });

    // 3. The tile: the bundle, the scene, the cc30 socket, the join under the SHORT keys, and the jackpot channel.
    const from = rec.cc30.length;
    const tile = await until(() => ev(page, (id) => { const o = window.__slot.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 30_000, 1_000);
    const shown = await until(async () => { const s = await slot(page).catch(() => null); return s?.ready ? s : null; }, 180_000, 500);
    const joinSent = cc30('out', JOIN_REQUEST, from)[0];
    const joined = cc30('in', JOIN_RESULT, from)[0];
    const join = joined?.data ?? null;
    const jackpotTold = await until(() => rec.cc30.find((m, i) => i >= from && m.direction === 'in' && m.ev === JACKPOT_UPDATED), 30_000);
    const socket = rec.sockets.find((s) => s.path === '/socket.io/');
    await page.screenshot({ path: path.join(cfg.artifacts, `sacxuanchotet-${cfg.portal}-open.png`) });
    rec.step(`the tile ${TILE}: the scene g9906 on the cc30 socket of the site; the join sent as the SHORT ${JOIN_REQUEST} and answered under exD/jp/gCN — mb the seven rungs, ed the big-win thresholds, the wallet the ledger holds`,
      Boolean(tile) && Boolean(shown) && socket?.host === cfg.host && Boolean(joinSent)
      && join?.exD?.mb === LADDER && join?.exD?.ed === BIG_WINS
      && join?.exD?.metaDataUser?.currentWalletAmount === gold()
      && join?.gCN === JACKPOT_CHANNEL
      // The short dialect's own names: nothing of the long spelling is on the frame (Cc30SlotDialect.Short).
      && join?.extendData === undefined && join?.groupChannelName === undefined
      && JSON.stringify(Object.keys(join?.jp ?? {}).sort()) === JSON.stringify([...LOBBY_KEYS].sort())
      && shown.trialMode === false,
      { tile, socket: socket ?? null, sent: joinSent?.data ?? null, join, screen: shown });

    // The board as a player finds it on coming in, before any spin. 🔴 It is NOT compared with the board of a later entry (the
    // lead, 28/12): the client dresses it at random and a symbol two rows tall hides the cell beside it, so how many names it
    // carries is its own business. A floor, and every cell it DOES show carrying its own picture, is what can be asked.
    const asFound = standing(await until(async () => { const s = await slot(page); return s?.spinnable && standing(s).length >= CELLS_AT_LEAST ? s : null; }, 60_000, 500)).length;

    // The rung the scene opened at, read off its own store, and the money of that rung: every step after this one counts in it.
    BET = Number(shown?.currentBetData ?? 0);
    BET_LEVEL = STAKES.indexOf(BET) + 1;
    COIN = BET / SPIN_CREDIT;
    BET_ID = `${LEVEL_KEYS[BET_LEVEL - 1] ?? '?'}0`;
    console.log(`NOTE the scene opened at rung ${BET_LEVEL} of seven: bId ${BET_ID}, ${BET.toLocaleString('en-US')} a spin, ${COIN.toLocaleString('en-US')} a coin`);

    // The seven pools on the channel, and the label of the level the scene opens at.
    const wantKeys = LEVEL_KEYS.map((key) => `${key}_GRAND`).sort();
    const labelled = await until(async () => {
      const s = await slot(page);
      return digits(s.jackpotLabel) === pool(BET_LEVEL) && walletIs(s.wallet, gold()) ? s : null;
    }, 30_000);
    const screen = labelled ?? await slot(page);
    rec.step(`the jackpot channel's jud: the seven pools by their level keys, and the game's own label = the pool of level ${BET_LEVEL}, the bet ${BET.toLocaleString('en-US')}`,
      jackpotTold?.namespace === JACKPOT_NAMESPACE && Boolean(labelled)
      && JSON.stringify(screen.jackpotKeys) === JSON.stringify(wantKeys)
      && BET_LEVEL >= 1 && screen.currentBetData === BET
      // Both bet labels, shortened as the client shortens them (Bet9906 over T322/Bet): the stake and the coin it is 25 of.
      && screen.totalBetLabel === shortOf(BET) && screen.betDenomLabel === shortOf(COIN),
      { jud: jackpotTold ? { namespace: jackpotTold.namespace, ch: jackpotTold.ch } : null, pool: pool(BET_LEVEL), screen });

    // 4. A paid spin that pays nothing, ordered. 🔴 The step is the body itself: nothing under "9906" (variant B). And 🔴 a FRESH
    // spin carries no `ss`: MainGameWriter9906.js:140-147 reads `isDropSymbols: subState >= 1`, so a spin given one would drop its
    // symbols into place instead of spinning its reels (HOP-DONG-SAC-XUAN-CHO-TET.md §9.1).
    order(ORDER.nothing);
    const blank = await spinThrough(page, 'nothing', true);
    const blankWallet = await until(async () => { const s = await slot(page); return walletIs(s.wallet, gold()) ? s : null; }, 30_000);
    rec.step(`a paid spin an operator ordered to pay nothing: ${SPIN_REQUEST} {bId:"${BET_ID}"} answered by ${STATE_UPDATED} whose body IS the step — eighteen names in mx, no ss on a fresh spin and no pro ever — the session in the books, the ledger = before − ${BET.toLocaleString('en-US')}, the wallet label = the ledger`,
      blank.ready && blank.pressed === 'pressed' && blank.sent?.bId === BET_ID && blank.sent?.betId === undefined
      && blank.nested === null && blank.step?.sId === SERVICE && blank.step?.bId === BET_ID
      && blank.step?.isT === 'F' && blank.step?.isF === 'T' && blank.step?.wa === undefined
      && blank.step?.s === 1 && blank.step?.ss === undefined && blank.step?.pro === undefined
      && Array.isArray(blank.step?.mx) && blank.step.mx.length === CELLS
      && blank.session?.totalBet === BET && blank.session.won === 0 && blank.session.status === 2
      && blank.session.poolLevel === BET_LEVEL
      && gold() === blank.before - BET && Boolean(blankWallet),
      { sent: blank.sent, nested: blank.nested,
        step: blank.step ? { id: blank.step.id, sId: blank.step.sId, v: blank.step.v, bId: blank.step.bId, isF: blank.step.isF, s: blank.step.s, ss: blank.step.ss, mx: blank.step.mx, lmul: blank.step.lmul, rmul: blank.step.rmul } : null,
        books: blank.session, ledger: gold(), wallet: (blankWallet ?? await slot(page)).wallet });

    // 4b. The board the paid spin stopped on, read whole once so the run has at least one full board behind the picture check at
    // the end (every other reading feeds it too - see slot()). The grid itself is the server's, and step 4 read it off the wire,
    // so a cell with no picture is the client's own art: this is the one thing the run looks at that a player SEES on the reels.
    await until(async () => {
      const seen = await slot(page);
      return standing(seen).length >= CELLS_AT_LEAST ? seen : null;
    }, 60_000, 500);

    // 5. Two spins the server draws by itself.
    const drawnBefore = gold();
    const drawn = [];
    for (const round of [1, 2]) drawn.push(await spinThrough(page, `drawn ${round}`, true));
    const paid = drawn.reduce((sum, s) => sum + (s.session?.won ?? 0), 0);
    const drawnWallet = await until(async () => { const s = await slot(page); return walletIs(s.wallet, gold()) ? s : null; }, 60_000);
    rec.step('two spins the server drew by itself: two sessions in the books, the ledger = before − two bets + what they paid',
      drawn.every((s) => s.pressed === 'pressed' && s.session?.totalBet === BET && s.session.status === 2)
      && gold() === drawnBefore - 2 * BET + paid && Boolean(drawnWallet),
      { sessions: drawn.map((s) => s.session), paid, ledger: gold(), wallet: (drawnWallet ?? await slot(page)).wallet });

    // 6. The free game, ordered: three Scatters on the paid spin open ten free spins, the client plays every one of them by itself
    // with `fg`, and plays `rg` for every board whose win took its cells away.
    order(ORDER.freeGame);
    const freeFrom = rec.cc30.length;
    const opened = await spinThrough(page, 'free game');
    const freeSession = opened.step?.id ?? null;
    const awarded = opened.step?.fg ?? null;
    const played = freeSession
      ? await until(() => { const row = sessionOf(freeSession); return row?.status === 2 ? row : null; }, 480_000, 1_000)
      : null;
    // The books can hold the last free spin before its frame reaches the recorder: wait for the count rather than read it once.
    const freeBooks = freeSession ? popOf(freeSession) : { steps: 0, respins: 0, jackpot: 0, boost: 0 };
    const freeSpinsPlayed = freeBooks.steps - freeBooks.respins - 1;
    const freeRequests = await until(() => (commandsSent(FREE_REQUEST, freeFrom) >= freeSpinsPlayed ? commandsSent(FREE_REQUEST, freeFrom) : null), 60_000)
      ?? commandsSent(FREE_REQUEST, freeFrom);
    // 🔴 until() takes a truthy answer, and nought is not one: a free game with no fall at all would sit here for the whole
    // minute and then read the same nought, so it is only waited for when the books say there was a fall.
    const respinRequests = freeBooks.respins === 0 ? commandsSent(RESPIN_REQUEST, freeFrom)
      : await until(() => (commandsSent(RESPIN_REQUEST, freeFrom) >= freeBooks.respins ? commandsSent(RESPIN_REQUEST, freeFrom) : null), 60_000)
        ?? commandsSent(RESPIN_REQUEST, freeFrom);
    const result = await until(async () => { const s = await slot(page); return s?.totalWin?.target ? s.totalWin : null; }, 120_000, 100);
    const freeWallet = await until(async () => { const s = await slot(page); return walletIs(s.wallet, gold()) ? s : null; }, 120_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `sacxuanchotet-${cfg.portal}-freegame.png`) });
    rec.step(`the free game an operator ordered: the paid spin awarded ${FREE_SPINS} free spins and opened both mascots at ×2 (flmul/frmul, sent on that spin alone), the client asked ${FREE_REQUEST} for every free spin by itself and ${RESPIN_REQUEST} for every board whose win took its cells away, the TotalWinPanel showed what the session paid, and the ledger = before − ${BET.toLocaleString('en-US')} + what it won`,
      opened.pressed === 'pressed' && awarded === FREE_SPINS && opened.step?.fta === awarded
      && opened.step?.flmul === 2 && opened.step?.frmul === 2
      // More free spins can be played than the three Scatters awarded: every Scatter inside the free game adds one.
      && freeRequests === freeSpinsPlayed && freeSpinsPlayed >= FREE_SPINS
      && respinRequests === freeBooks.respins
      && played?.status === 2 && played.totalBet === BET
      && Boolean(result) && result.target === played.won
      && gold() === opened.before - BET + played.won && Boolean(freeWallet),
      { step: opened.step ? { id: opened.step.id, fg: opened.step.fg, fta: opened.step.fta, flmul: opened.step.flmul, frmul: opened.step.frmul, mx: opened.step.mx } : null,
        awarded, freeRequests, freeSpinsPlayed, respinRequests, bookSteps: freeBooks, books: played, popup: result,
        ledger: gold(), wallet: (freeWallet ?? await slot(page)).wallet });

    // 6b. 🔴 This version's own mechanic, and the one thing of it a player watches: the cat on the left eats the red envelopes and
    // the tiger on the right eats the gold pouches, and each wears its multiplier as a spine skin "x<n>"
    // (K/T546/MascotManager9906.js:302-316). The free game opens both at ×2 and lets them run to ×20, so the run reads the HIGHEST
    // each was seen wearing against the highest the server ever named - maxima, which no poll can race past.
    const mascots = rec.mascot;
    rec.step('the cat and the tiger: both were seen wearing ×2 or more inside the free game, and neither ever wore more than the server had said (the paid game caps them at ×5, the free game at ×20)',
      mascots.freeGameSeen && mascots.left >= 2 && mascots.right >= 2
      && mascots.left <= mascots.serverLeft && mascots.right <= mascots.serverRight
      && mascots.left <= 20 && mascots.right <= 20,
      mascots);

    // 6c. Out of the game mid-session and back in: the join carries the open session back under the player's OWN user id
    // (Cc30SlotGame.JoinAsync), the client lifts it out as dataResume when it says isFinished false (T321/gameStateSlot.js) and
    // plays the rest of it out itself. 🔴 Both writers of this version read a resume differently and both are served:
    // MainGameWriter9906.js:9-36 draws nMx (and rMx over it when a fall is owed), FreeGameWriter9906.js:10-42 draws mx and takes
    // the mascots back up at flmul/frmul.
    order(ORDER.freeGame);
    const leaving = await spinThrough(page, 'free game to walk out of');
    const leftSession = leaving.step?.id ?? null;
    // 🔴 The page is FROZEN before it is reloaded, not raced: the client plays a free game out in a second or two of its own time,
    // while a reload with its login takes the best part of a minute - so a run that waited for "half played" would find the session
    // finished and have nothing to resume. Paused, the scheduler stops and the writer cannot ask for another step; the socket still
    // carries what the server already sent, which the recorder above reads. The reload throws the paused page away.
    const frozen = await ev(page, () => { cc.director.pause(); return cc.director.isPaused(); });
    const halfway = await until(() => {
      const row = leftSession ? sessionOf(leftSession) : null;
      const steps = leftSession ? popOf(leftSession).steps : 0;
      return row?.status === 1 && steps >= 1 ? { ...row, steps } : null;
    }, 30_000, 200);
    await page.reload({ waitUntil: 'load' });
    const backInLobby = await until(async () => {
      const s = await ev(page, () => (window.__slot ? window.__slot.state() : null)).catch(() => null);
      return s?.loggedIn && s.lobby ? s : null;
    }, 180_000, 500);
    await until(() => ev(page, () => window.__slot.pressAt('Canvas/MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 8_000, 500);
    const rejoinFrom = rec.cc30.length;
    await until(() => ev(page, (id) => { const o = window.__slot.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 60_000, 1_000);
    const backShown = await until(async () => { const s = await slot(page).catch(() => null); return s?.ready ? s : null; }, 180_000, 500);
    const rejoined = cc30('in', JOIN_RESULT, rejoinFrom)[0]?.data ?? null;
    // Every other key of the join is the dialect's own: what is left is the player's user id, and under it the open session.
    const resumed = rejoined
      ? Object.entries(rejoined).find(([key]) => !['cId', 'exD', 'jp', 'gCN'].includes(key))?.[1] ?? null
      : null;
    const finishedOff = leftSession
      ? await until(() => { const row = sessionOf(leftSession); return row?.status === 2 ? row : null; }, 480_000, 1_000)
      : null;
    const resumeWallet = await until(async () => { const s = await slot(page); return walletIs(s.wallet, gold()) ? s : null; }, 120_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `sacxuanchotet-${cfg.portal}-resume.png`) });
    rec.step('the page frozen with the free game still owed and then reloaded: the join carries the open session under the player\'s own user id, unfinished, with BOTH boards (mx and nMx) and the mascots it had — and the client plays the rest of it out, the one session paying once',
      frozen === true && Boolean(halfway) && Boolean(backInLobby) && Boolean(backShown) && Boolean(resumed)
      && String(resumed.id) === String(leftSession) && resumed.sId === SERVICE && resumed.isF === 'F'
      && resumed.cId === undefined
      && Array.isArray(resumed.mx) && resumed.mx.length === CELLS
      && Array.isArray(resumed.nMx) && resumed.nMx.length === CELLS
      // fta can grow between the award and the freeze - a Scatter inside the free game adds a spin - so what the resume carries
      // is AT LEAST what the awarding spin named, never less.
      && (resumed.fRe > 0 || resumed.rRe === 1) && resumed.fta >= leaving.step?.fta
      // 🔴 The mascots are resumed ONLY on a board of the free game (SacXuanChoTetFrames.Resume writes flmul/frmul under
      // `if (session.Free)`): the spin that AWARDS the free game is still a paid board, and FreeGameWriter9906.js:28-42 takes
      // `freeLeftMultiply || 2` for it. Which of the two the page was frozen on is read off the frame's own s/ss.
      && ((resumed.s === 2 || resumed.ss === 82)
        ? resumed.flmul >= 2 && resumed.frmul >= 2
        : resumed.flmul === undefined && resumed.frmul === undefined)
      && finishedOff?.status === 2 && finishedOff.totalBet === BET
      && gold() === leaving.before - BET + finishedOff.won && Boolean(resumeWallet),
      { frozen, halfway, resume: resumed, awarded: leaving.step?.fta ?? null, books: finishedOff,
        ledger: gold(), wallet: (resumeWallet ?? await slot(page)).wallet });

    // 7. The jackpot, ordered: the paid spin opens a free game whose FIRST spin lays three jackpot symbols (the "JP" of
    // SYMBOL_NAME_LIST_FREE, which the paid reels do not carry at all), and that spin pops the GRAND of the level being played.
    // 🔴 The pop pays the pool as this spin leaves it and NOTHING ELSE: this version gives the house no part in a pop and sends no
    // jpAmt beside the jp it names (HOP-DONG-SAC-XUAN-CHO-TET.md §4, proved on TDATA v15).
    const poolBefore = pool(BET_LEVEL);
    const popAmount = poolBefore + Math.floor((BET * contributionBp(BET_LEVEL)) / 10_000);
    order(ORDER.jackpot, GRAND);
    const jackpotFrom = rec.cc30.length;
    const popped = await spinThrough(page, 'jackpot');
    const jackpotSession = popped.step?.id ?? null;
    const popBooks = jackpotSession
      ? await until(() => { const row = sessionOf(jackpotSession); return row?.status === 2 ? row : null; }, 600_000, 1_000)
      : null;
    const won = popBooks?.won ?? 0;
    const pops = jackpotSession ? popOf(jackpotSession) : { jackpot: 0, boost: 0, steps: 0, respins: 0 };
    // The pop's own step, as the wire carried it: jp ALONE, on a step of the FREE game, not on the paid spin that opened it.
    const popStep = rec.cc30.find((m, i) => i >= jackpotFrom && m.direction === 'in' && m.ev === STATE_UPDATED && m.data?.jp)?.data ?? null;
    // The cutscene turns its node on before it fills its amount and closes itself afterwards (JackpotWin9906.finish): what it was
    // told to show stays on the component, so it is read there. Its content comes from the jp STRING - FreeGameWriter9906.js:155-172
    // splits the last entry on ";" and takes [1] for the money and the key's third part for the tier.
    let effect = null;
    await until(async () => { const s = await slot(page); if (s?.jackpotWin?.target) effect = s.jackpotWin; return effect?.target === pops.jackpot ? effect : null; }, 180_000, 100);
    const popWallet = await until(async () => { const s = await slot(page); return walletIs(s.wallet, gold()) ? s : null; }, 120_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `sacxuanchotet-${cfg.portal}-jackpot.png`) });
    rec.step('the jackpot an operator ordered: three JP on a free spin, jp ALONE on that step (no jpAmt, no house boost), the cutscene showing the pool, the pool back at exactly its seed, and the ledger up by the whole win',
      popped.pressed === 'pressed'
      && Array.isArray(popStep?.jp) && popStep.jp.length === 1
      && popStep.jp[0] === `${poolKey(BET_LEVEL)};${popAmount}.0`
      && popStep.jpAmt === undefined && popStep.s === 2
      && pops.jackpot === popAmount && pops.boost === 0
      && Boolean(effect) && effect.target === popAmount && effect.tier === 'GRAND'
      && won >= popAmount && pool(BET_LEVEL) === seedOf(BET_LEVEL)
      && gold() === popped.before - BET + won && Boolean(popWallet),
      { pop: popAmount, shown: pops.jackpot, poolBefore, books: popBooks, steps: pops, cutscene: effect,
        step: popStep ? { id: popStep.id, v: popStep.v, s: popStep.s, jp: popStep.jp, jpAmt: popStep.jpAmt, wa: popStep.wa, wat: popStep.wat, mx: popStep.mx } : null,
        pool: pool(BET_LEVEL), seed: seedOf(BET_LEVEL), ledger: gold(), wallet: (popWallet ?? await slot(page)).wallet });

    // 8. The bet history, opened from the settings panel.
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
    await page.screenshot({ path: path.join(cfg.artifacts, `sacxuanchotet-${cfg.portal}-history.png`) });
    rec.step('the bet history popup: its rows are the books\' sessions, "All ways" on each (a diamond of six reels is not the 3×5 the shared cell names 243), the free game\'s row and the pop\'s row carrying their own dots',
      settings === 'pressed' && opened8 === 'pressed' && Boolean(rowsShown) && spinsRest?.http === 200
      && newest?.lines === 'All ways' && digits(newest.totalBet) === BET && digits(newest.betDenom) === COIN
      && freeRow?.dots.free === true && jackpotRow?.dots.jackpot === true,
      { settings, opened: opened8, rows: rowsShown, total, rest: spinsRest ?? null });
    const pressedDetail = await ev(page, (id) => window.__slot.pressDetail(id), jackpotSession);
    const detail = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      return digits(d?.summary?.totalWin) === won ? d : null;
    }, 30_000);
    const summaryRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpinSummary');
    await page.screenshot({ path: path.join(cfg.artifacts, `sacxuanchotet-${cfg.portal}-detail.png`) });
    rec.step('the pop\'s row opened: getHistoryUserSpinSummary answered and its summary page says the session, what it won and that the pop is what paid most of it',
      pressedDetail === 'pressed' && detail?.shown === true && String(detail.session) === String(jackpotSession)
      && summaryRest?.http === 200 && digits(detail.summary.kinds?.JACKPOT) === pops.jackpot && digits(detail.summary.totalWin) === won
      // "#" + the last eight of the play session (SlotHistorySummary9906.updateData).
      && String(detail.summary.session ?? '').endsWith(String(jackpotSession).slice(-8)),
      { pressed: pressedDetail, detail, summary: summaryRest ?? null, won, pop: pops.jackpot });
    // The next page is one step of the session: that is what asks for getHistoryUserSpinDetails.
    const detailFrom = rec.rest.length;
    const pressedNext = await ev(page, () => window.__slot.detailNext());
    const stepPage = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      return d?.drew && [d.drew.normal, d.drew.free].filter(Boolean).length === 1 && d.drew.cells === CELLS ? d : null;
    }, 30_000);
    const detailsRest = rec.rest.find((r, i) => i >= detailFrom && r.path === '/history/getHistoryUserSpinDetails');
    // 🔴 The list of this version holds one row a STEP, the falls among them (BetDetailHistory9906.loadModeItem names a fall
    // "Respin<n>" and gives it a row of its own, where 9831 folded it into the spin before it), plus "Tổng kết" at the end.
    const listed = popOf(jackpotSession);
    rec.step('the detail\'s next page: getHistoryUserSpinDetails answered, the page of one step drawn whole by the table itself (eighteen cells, exactly one panel up), and the list holds every step of the session - the falls among them - plus its total',
      pressedNext === 'pressed' && detailsRest?.http === 200 && Boolean(stepPage)
      && stepPage.listRows === listed.steps + 1,
      { pressed: pressedNext, details: detailsRest ?? null, page: stepPage ?? null, books: listed });

    // 8b. The page the POP is on, opened as a player opens it - its own row, because a fall has one here. 🔴 That page is the only
    // one carrying latestWinJackpotInfo, and BetDetailHistory9906.js:140-148 reads it as a LIST (`[0].jackpotAmount`) while
    // :122-134 updateTitleJP reads the same field as an object's `jackpotId`: walking to the page is what says the shape sent
    // suits both - a wrong one is a TypeError, which "no uncaught error" catches, and the page would draw no panel.
    const oneOf = (d) => Boolean(d?.drew) && [d.drew.normal, d.drew.free].filter(Boolean).length === 1;
    const at = popStepOf(jackpotSession) ?? { at: -1, row: -1, respin: false };
    // 🔴 currentPage is set by the press, BEFORE the answer: waiting on it alone reads the page BEFORE this one. The answer is
    // what to wait for - the client draws inside its own callback - so the walk counts the answers of the detail endpoint.
    const answers = () => rec.rest.filter((r) => r.path === '/history/getHistoryUserSpinDetails').length;
    const before8b = answers();
    const rowPressed = await ev(page, (index) => window.__slot.detailRow(index), at.at);
    await until(() => (answers() > before8b ? true : null), 30_000, 200);
    const popPage = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      return oneOf(d) && d.page === at.at ? d : null;
    }, 20_000, 250);
    rec.step(`the page the pop is on, opened as a player opens it — row ${at.at} of the list: the table drew it, and its own win holds the pool ${pops.jackpot.toLocaleString('en-US')}`,
      rowPressed === 'pressed' && Boolean(popPage) && popPage.page === at.at
      && popPage.drew?.mode === (at.respin ? 'respin' : 'free') && popPage.drew.cells === CELLS
      && digits(popPage.titleWin ?? '') >= pops.jackpot,
      { row: rowPressed, popStep: at, page: popPage ? { page: popPage.page, mode: popPage.drew?.mode ?? null, titleWin: popPage.titleWin, cells: popPage.drew?.cells ?? null } : null, pop: pops.jackpot });

    // The way out of a detail on this version is its own back arrow: it hides the popup's X while a page is up
    // (BetDetailHistory9906.hideBetDetailBtn). 🔴 The list behind it comes back more than a second later on a loaded machine, so
    // the X is asked for until it presses rather than waited out with a fixed number of milliseconds (the lead, 28/12).
    await ev(page, () => window.__slot.betDetailBack());
    const closedHistory = await until(() => ev(page, () => window.__slot.betHistoryClose()).then((r) => (r === 'pressed' ? r : null)), 30_000, 500);
    console.log(`NOTE the bet history ${closedHistory ? 'closed' : 'would not close'}`);
    await page.waitForTimeout(1_200);

    // 9. The jackpot history, behind the same settings panel.
    const historyFrom = rec.rest.length;
    const settings9 = await ev(page, () => window.__slot.settings());
    await page.waitForTimeout(1_200);
    const opened9 = await ev(page, () => window.__slot.jackpotHistoryOpen());
    const jackpotHistory = await until(async () => {
      const v = await ev(page, () => window.__slot.jackpotRows());
      return v?.shown && (v.rows.length > 0 || v.labels.length > 0) ? v : null;
    }, 30_000);
    const jackpotRest = rec.rest.find((r, i) => i >= historyFrom && r.path === '/jackpothistory/slot');
    await page.screenshot({ path: path.join(cfg.artifacts, `sacxuanchotet-${cfg.portal}-jackpothistory.png`) });
    const shows = JSON.stringify(jackpotHistory?.labels ?? []);
    rec.step('the jackpot history popup: jackpothistory/slot answered, the pop listed with the pool it paid and the player\'s own name, a full page with the crowd\'s pops',
      opened9 === 'pressed' && jackpotRest?.http === 200 && jackpotHistory?.empty === false
      && shows.includes(pops.jackpot.toLocaleString('en-US')) && shows.includes(displayName) && jackpotHistory.labels.length >= 6,
      { settings: settings9, opened: opened9, rest: jackpotRest ?? null, history: jackpotHistory, pop: pops.jackpot, displayName });
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.jackpotHistoryClose));
    await page.waitForTimeout(1_200);
    // And the settings panel itself, which both histories opened from and which stays up over the back button.
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.settingsClose));
    await page.waitForTimeout(1_200);

    // 10. Out to the lobby, through the button a player presses. The moment of the press is kept, and five seconds later the run
    // writes down what the page is standing on - the evidence the client lane reads when a scene tears itself down badly.
    rec.leftAtMs = rec.now();
    const left = await ev(page, () => window.__slot.back());
    await page.waitForTimeout(5_000);
    rec.afterLeaving = {
      scene: await ev(page, () => (cc.director.getScene() ? cc.director.getScene().name : null)).catch((e) => `unreadable: ${String(e).slice(0, 120)}`),
      pageErrors: rec.pageErrors.length,
      firstError: rec.firstError,
    };
    console.log(`NOTE five seconds after the back button: the scene is ${JSON.stringify(rec.afterLeaving.scene)}, ${rec.afterLeaving.pageErrors} page errors so far`);
    if (rec.firstError) console.log(`NOTE the first page error of the run, whole:\n${rec.firstError.stack}`);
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
    await page.screenshot({ path: path.join(cfg.artifacts, `sacxuanchotet-${cfg.portal}-lobby.png`) });
    rec.step('out through the back button: the lobby again, its label = the ledger',
      left === 'pressed' && Boolean(lobby) && Boolean(labelledLobby),
      { left, labels: labelledLobby?.labels ?? lobby?.labels ?? null, ledger, afterLeaving: rec.afterLeaving });

    // 10b. In again, and out again. A scene that was torn down badly the first time takes its wreckage into the second: the board
    // comes back with pictures missing or the game does not open at all, which one trip through cannot show. 🔴 The two boards are
    // NOT counted against each other (the lead, 28/12) - each is asked for a floor, and the picture check at the end asks the rest.
    const again = await until(() => ev(page, (id) => { const o = window.__slot.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 30_000, 1_000);
    const board = await until(async () => {
      const seen = await slot(page);
      return seen?.spinnable && standing(seen).length >= CELLS_AT_LEAST ? seen : null;
    }, 90_000, 500);
    await page.screenshot({ path: path.join(cfg.artifacts, `sacxuanchotet-${cfg.portal}-again.png`) });
    const onBoard = standing(board);
    const leftAgain = await ev(page, () => window.__slot.back());
    const lobbyAgain = await until(async () => {
      const st = await ev(page, () => window.__slot.state()).catch(() => null);
      const g = await slot(page).catch(() => null);
      return st?.loggedIn && st.lobby && !g ? st : null;
    }, 90_000, 500);
    rec.step(`in again from the lobby and out again: the board comes up with at least ${CELLS_AT_LEAST} of its eighteen cells dressed the second time too, and the lobby comes back`,
      again === 'tile pressed' && Boolean(board) && asFound >= CELLS_AT_LEAST && onBoard.length >= CELLS_AT_LEAST
      && leftAgain === 'pressed' && Boolean(lobbyAgain),
      { opened: again, cells: onBoard.length, theFirstTime: asFound, wallet: board?.wallet ?? null, left: leftAgain, labels: lobbyAgain?.labels ?? null });

    // 11. The money.
    const { bet: stakedAll, won: paidAll } = books();
    rec.step('the money: every transaction of the family sums to zero, and the ledger = what the player came in with − every total bet + every win',
      unbalanced() === 0 && sessionsPlayed() === total && stakedAll === total * BET && gold() === startedWith - stakedAll + paidAll,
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
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `sacxuanchotet-${cfg.portal}-failed.png`) }).catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
}
// The one check here that can be red while the server is right: every symbol standing on a board draws its own picture. A blank
// one keeps the picture of the symbol that stood there before and goes to opacity 0 - changeToSymbol found no picture under the
// name and said nothing. 🔴 No frame of this bundle carries a hash tail or a service prefix, which is what the defect AK1 is made
// of, so there is no build to excuse here: red means the bundle really is missing a picture.
function boardArt() {
  const seen = Object.keys(rec.boardArt.seen).sort();
  const cells = Object.values(rec.boardArt.seen).reduce((sum, n) => sum + n, 0);
  const blank = rec.boardArt.blank;
  const name = `every symbol this run saw standing on a board draws its own picture (${seen.length} symbols over ${cells} cells read)`;
  const where = blank.length === 0 ? ''
    : ` — 🔴 on build ${cfg.clientCommit.slice(0, 9)}: ${[...new Set(blank.map((cell) => cell.symbol))].sort().join(', ')} with no picture`;
  return [`${name}${where}`, cells >= CELLS && blank.length === 0,
    { build: cfg.clientCommit, table: cfg.clientTable, symbols: seen, cells, blank: blank.slice(0, 10) }];
}
const sockets = [...new Set(rec.sockets.map((s) => s.host))];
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
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-sacxuanchotet-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  cc30: messages,
  lobbyJackpotFrames: frames.filter((f) => f.cmd === 10_000).map((f) => ({ atMs: f.atMs, socket: f.socket, direction: f.direction, JsKt: f.body?.JsKt ?? null })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-sacxuanchotet-flow`);
process.exit(ok ? 0 : 1);
