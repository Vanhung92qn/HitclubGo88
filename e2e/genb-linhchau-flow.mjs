#!/usr/bin/env node
// Linh Châu Ất Tỵ (the lobby's tile kts_9848, the game 623 in the books; docs/cong/go88/HOP-DONG-LINH-CHAU.md) through a gen B
// portal's client: the patched web build, on the site e2e/genb-local.mjs makes (phase linhchau-flow), in a phone's Chromium held
// landscape, driven through the client's own components, as e2e/genb-ngokhong-flow.mjs drives 621's.
// Variant B of the family (Config9848.js:202 USE_SHORT_PARAM), so the requests go out short and a step rides FLAT in the body.
// Three things are this version's own, and each has a step of its own below:
//   · its commands are jg, ng and fg alone — no respin, no mini game, no free-game option (HOP-DONG-LINH-CHAU.md §3);
//   · the lobby's tile reads FOUR pool keys, levels 7 to 10, while the join carries all TEN (Cc30LobbyTiles, §7);
//   · a pop does NOT end the free round: the three money trees fall on a free spin and the round plays on (§9.6).
//   1. 623's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer
//      read from the test database); the lobby's balance = the ledger's
//   2. the lobby's keyed jackpot frame (10000, JsKt): kts_9848 carries 9848_7_GRAND … 9848_a_GRAND, each the ledger's pool of that
//      bet level, and nothing of the six cheaper levels
//   3. the tile kts_9848: the bundle ktek_slot_9848 and its scene g9848; the cc30 socket on the site (socket.io 2, /socket.io/); the
//      join sent as `jg` and answered under the SHORT keys — exD.mb = the ten-rung ladder, exD.ed = "bw:20;50;80#lt:<pearl>"
//      (without the bw part WinEffect9848.js:103 throws on the first win), exD.metaDataUser.currentWalletAmount = the ledger,
//      gCN = the channel, jp = all TEN pools; the channel's jud; the wallet label = the ledger
//   4. a paid spin that pays nothing, as an operator orders it: `ng` {bId} answered by state-updated whose body is the step ITSELF
//      (nothing under "9848"), with s and no ss and a tFl that is never missing, the session in the books, the ledger = before − bet
//   5. two spins the server draws by itself: two more sessions, the ledger = the books
//   6. the free game, ordered: the paid spin awards its eight spins (fg = fta = 8), the client asks `fg` for every one of them by
//      itself, the TotalWinPanel shows what the whole session paid, and the ledger = before − bet + it
//   6b. out of the game mid-round and back in: the join carries the open session back, unfinished, and the client plays the rest
//   7. the jackpot, ordered: the first free spin of the round shows three money trees, jp and jpAmt ride that step, the cutscene
//      shows the pool, the pool is back at exactly its seed, the round plays its remaining free spins out, and the ledger is up by
//      the whole win
//   8. the bet history popup (history/getHistoryUserSpins): its rows are the books' sessions, each naming its twenty lines, the free
//      game's row and the pop's row carrying their own dots; the pop's detail (…Summary, then …Details on "next"), and the page the
//      pop is on, opened by its own row — there is no respin arrow on this version, every step is a row
//   9. the jackpot history popup (jackpothistory/slot): the pop's row, its amount, the player's own name
//  10. out through the back button: the lobby again, the balance label = the ledger; then in again and out again
//  11. the money: every transaction of the family (reference kind 25) sums to zero, and the ledger = the grant − every bet + every win
// Every step demands no CSP violation, no uncaught error (the client's own throws, through cc._throw, among them), no request to
// another origin, no HTTP 5xx, every socket on the site. ONE fault is set aside, by its exact text and counted out loud: the
// engine's audio race on a freshly loaded page (see the comment above the checks at the foot of this file).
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
  console.error('genb-linhchau-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';

const GAME = 623;
const TILE = 'kts_9848';
const SERVICE = '9848';
const PREFIX = `${SERVICE}_`; // Config9848.js:121 JP_PREFIX_EVENT
// A bet level's key as the client writes it in mb, a bId and a pool's key (BetLadder.KeyOf): "1" to "9", then "a".
const LEVEL_KEYS = ['1', '2', '3', '4', '5', '6', '7', '8', '9', 'a'];
const poolKey = (level) => `${PREFIX}${LEVEL_KEYS[level - 1]}_GRAND`;
// 🔴 The lobby's tile reads FOUR of the ten (Cc30LobbyTiles: levels 7 to 10), because that is what both portals' captured lobbies
// ask for; jackpotConfig.json:65 names only the last three of them, and the tile's own row the fourth. The join, step 3, carries
// all ten: these two lists are deliberately different, and the run holds each to its own.
const LOBBY_LEVELS = [7, 8, 9, 10];
const LOBBY_KEYS = LOBBY_LEVELS.map(poolKey);
const ALL_KEYS = LEVEL_KEYS.map((_, i) => poolKey(i + 1));
const LADDER = '1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000';
const SPIN_CREDIT = 20; // Config9848.js:125 TOTAL_BET_CREDIT: a spin is twenty coins, one on each line, whatever the rung
const CELLS = 15; // five reels of three (Config9848.js:171 TABLE_FORMAT: [3,3,3,3,3])
// The total bet of every rung, and the coin it is twenty of (LinhChauGame.Ladder).
const STAKES = LADDER.split(',').map((rung) => Number(rung.split(';')[1]));
const COINS = STAKES.map((stake) => stake / SPIN_CREDIT);
// What a pool is seeded with: 10,000 coins OF THAT LEVEL, which is 500 spins at every one of the ten (V1020).
const SEED_COINS = 10_000;
// Every free round of this version is eight spins; it gives no more inside itself (LinhChauPearl.FreeSpins).
const FREE_SPINS = 8;
// 🔴 The rung is READ, never forced: the client keeps the last bet it played (T249/gameCommonUtils.getBetValueWithGame, in the
// page's own storage), so the rung the scene opens at is not the config's DEFAULT_BET on a second run. Step 3 fills these in from
// what the scene shows, and every step after it counts money in them.
let BET_LEVEL = 0;
let BET = 0;
let BET_ID = ''; // the bet level's key and the one extra level's ("0"), as the wire carries them
let COIN = 0;
// 🔴 LinhChauFrames.BigWins: the join MUST carry it, or WinEffect9848.js:103-113 reads bigWinConfig[0] of undefined on the first win.
const BIG_WINS = 'bw:20;50;80';
const JACKPOT_CHANNEL = `presence-${SERVICE}-jackpot`;
const JACKPOT_NAMESPACE = `/p-${SERVICE}-jackpot`;
// game.cc30_slot_force kinds (Games.Slots.LinhChau.LinhChauOrders) and the tier a pop names (JackpotTier.Grand).
const ORDER = { jackpot: 1, freeGame: 2, nothing: 3 };
const GRAND = 4;
// The wire's own names, variant B: the requests SHORT (Cc30SlotWire), the messages long for both stacks. No rg: this version has
// no respin (HOP-DONG-LINH-CHAU.md §3).
const JOIN_REQUEST = 'jg';
const SPIN_REQUEST = 'ng';
const FREE_REQUEST = 'fg';
const JOIN_RESULT = 'client-join-game-result';
const STATE_UPDATED = 'state-updated';
const JACKPOT_UPDATED = 'jud';
// The four REST routes of the cc30 slot family, as the door passes them (HOP-DONG-LINH-CHAU.md §6).
const CC30_REST = ['/history/getHistoryUserSpins', '/history/getHistoryUserSpinSummary', '/history/getHistoryUserSpinDetails', '/jackpothistory/slot'];
// A number as the client writes it on a bet label (T322/Bet.js:169-176 through T249/utils formatWalletMoney, two decimals and the
// trailing zeros cut): 1,000 is "1K", 50 is "50". The wallet of THIS scene is not shortened - both of g9848L.fire's Wallet
// components carry isFormatWallet false - so walletIs reads the plain number there.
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
// What a GRAND of a bet level holds, as a player is shown it - its Cc30SlotJackpot account (kind 67, owned by the pool), its seed at
// the least: Cc30SlotPoolReader reads it the same way.
const pool = (betLevel) => Number(query(
  `SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.cc30_slot_pool AS p
     LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
    WHERE p.game_id = ${GAME} AND p.bet_level = ${betLevel}`));
const seedOf = (betLevel) => Number(query(`SELECT seed FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel}`));
const contributionBp = (betLevel) => Number(query(`SELECT contribution_bp FROM game.cc30_slot_pool WHERE game_id = ${GAME} AND bet_level = ${betLevel}`));
const poolRows = () => Number(query(`SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = ${GAME}`));
// The pearl of a bet level, as the carry holds it between sessions (LinhChauGame.PearlOf; game.cc30_slot_carry).
const pearlOf = (betLevel) => {
  const row = query(`SELECT state FROM game.cc30_slot_carry WHERE game_id = ${GAME} AND player_id = ${playerId} AND bet_level = ${betLevel}`);
  if (!row) return 1;
  try {
    return Number(JSON.parse(row).Pearl ?? 1);
  } catch {
    return null;
  }
};
// The session the client is playing, as the books hold it.
const sessionOf = (publicId) => {
  const row = query(`SELECT id, total_bet, won, status, version, pool_level FROM game.cc30_slot_session WHERE public_id = '${publicId}'`);
  if (!row) return null;
  const [id, totalBet, won, status, version, poolLevel] = row.split('|');
  return { id: Number(id), totalBet: Number(totalBet), won: Number(won), status: Number(status), version: Number(version), poolLevel: Number(poolLevel) };
};
// What a session's steps hold: how many there were, how many were free spins (PlayCommand.FreeSpin = 3, which `fg` carries -
// NOT the 2 of FreeSpinOption, which this version never sends), and what its pops paid (this version adds no boost -
// LinhChauGame hands JackpotPop a boost of 0 - so the sum is the pools alone).
const stepsOf = (publicId) => {
  const [jackpot, boost, steps, free] = query(
    `SELECT coalesce(sum(t.jackpot_won), 0)::bigint, coalesce(sum(t.boost), 0)::bigint, count(*)::bigint,
            count(*) FILTER (WHERE t.command = 3)::bigint
       FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id
      WHERE s.public_id = '${publicId}'`).split('|').map(Number);
  return { jackpot, boost, steps, free };
};
// Every popping step of a session: the page the client numbers it (version - 1, which is the index the detail pages by), what the
// step itself paid in lines, and what its pop paid. A round can in principle pop twice - a pop does not end it and the pool is back
// at its seed - so this is a list, not one row.
const popsOf = (publicId) => query(
  `SELECT t.version - 1, t.won, t.jackpot_won + t.boost
     FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id
    WHERE s.public_id = '${publicId}' AND t.jackpot_won > 0
    ORDER BY t.version`).split('\n').filter(Boolean)
  .map((row) => { const [at, won, jackpot] = row.split('|').map(Number); return { at, won, jackpot }; });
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
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e-linhchau')`);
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
  // The scene's own node paths (g9848L.fire; the landscape scene, which is what a phone held landscape loads): what a player reads
  // and what a player presses.
  const AT = {
    wallet: 'Canvas/g9848/GUI/WalletPrefab/RealWallet',
    win: 'Canvas/g9848/GUI/WinAmountPrefab/Label',
    totalBet: 'Canvas/g9848/GUI/BetPrefab/BetLabel/TotalBet',
    betDenom: 'Canvas/g9848/GUI/BetPrefab/BetLabel/BetDenom',
    jackpot: 'Canvas/g9848/GUI/Controller/Jackpot_Frame/9848_Frame_Jackpot/9848_Frame_Jackpot/JackpotPrefab/Label',
    spin: 'Canvas/g9848/MainGamePrefab/SlotButtonV2/Buttons/SpinBtn',
    freeSpinsLeft: 'Canvas/g9848/FreeGamePrefab/SpinTimesPrefabFree/TotalFreeSpin',
    // The free round's own closing panel, and what the whole session paid.
    totalWin: 'Canvas/g9848/Cutscene/TotalWinPanel',
    jackpotWin: 'Canvas/g9848/Cutscene/JackpotWin',
    jackpotWinAmount: 'Canvas/g9848/Cutscene/JackpotWin/winInfo/WinAmount/Label',
    winEffect: 'Canvas/g9848/Cutscene/WinEffect',
    winEffectAmount: 'Canvas/g9848/Cutscene/WinEffect/frame/winInfo/FrameWinAmount/WinAmount/Label',
    // Both histories live behind the one settings panel, which this version hangs off the lamp of its spine-driven HUD.
    settings: 'Canvas/g9848/GUI/HUDButtons/9848_Btn_Setting/9848_Control/9848_Bone_1/9848_Lamp/SettingPrefab/Button',
    betHistoryBtn: 'Canvas/g9848/Cutscene/Popups/SettingPanel/Container/Buttons/BtnBetHistory',
    jackpotHistoryBtn: 'Canvas/g9848/Cutscene/Popups/SettingPanel/Container/Buttons/JackpotHistory',
    betHistory: 'Canvas/g9848/Cutscene/Popups/BetHistory9848',
    betHistoryClose: 'Canvas/g9848/Cutscene/Popups/BetHistory9848/Panel/History/ControlPanel/Close',
    betDetail: 'Canvas/g9848/Cutscene/Popups/BetHistory9848/Panel/Detail',
    betDetailClose: 'Canvas/g9848/Cutscene/Popups/BetHistory9848/Panel/Detail/Close',
    jackpotHistory: 'Canvas/g9848/Cutscene/Popups/JackpotHistory',
    jackpotHistoryClose: 'Canvas/g9848/Cutscene/Popups/JackpotHistory/Panel/ControlPanel/Close',
    // The settings panel stays up behind a history that closes, and it covers the back button: it has to be closed by its own X.
    settingsClose: 'Canvas/g9848/Cutscene/Popups/SettingPanel/Container/BackBtn',
    back: 'Canvas/g9848/GUI/BackToLobbyPrefab/Button/9848_Control/9848_Bone_1/9848_Bone_2/9848_Lamp/Button',
    toast: 'Canvas/g9848/toast/stateText',
    // The two boards: the paid game's and the free round's, which this version keeps apart.
    board: 'Canvas/g9848/MainGamePrefab/SlotTable/TableNormal',
    freeBoard: 'Canvas/g9848/FreeGamePrefab/SlotTable/TableFree',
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
    // still on it afterwards (JackpotWin9848.finish, TotalWinPanel9848.enter both end in exit()).
    any(name) { return this.all(name).find((x) => x.isValid) || null; },
    // Every symbol standing on a board, with the picture it actually draws. A symbol node carries SlotSymbol9848, whose
    // changeToSymbol (T570/SlotSymbol9848.js:48-64) sets the still sprite ONLY where its table has a picture under the name, and
    // leaves the one that was there otherwise - keying that table by the frame's name with the four-digit prefix cut.
    cellsOf(path) {
      const table = this.nodeAt(path);
      if (!table) return [];
      const found = [];
      const walk = (node) => {
        for (const child of node.children) {
          for (const part of child.getComponents(cc.Component)) {
            if (!part || typeof part.changeToSymbol !== 'function' || !part.staticSymbol) continue;
            const sprite = part.staticSymbol.getComponent(cc.Sprite);
            found.push({
              symbol: part.symbolName ?? null,
              opacity: part.staticSymbol.opacity,
              frame: sprite && sprite.spriteFrame ? (sprite.spriteFrame.name || '(unnamed)') : null,
              onScreen: child.activeInHierarchy,
            });
          }

          walk(child);
        }
      };
      walk(table);
      return found;
    },
    boardCells() { return [...this.cellsOf(AT.board), ...this.cellsOf(AT.freeBoard)]; },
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
    // ---- Linh Châu Ất Tỵ's scene: its own director (T565/Director9848.js) and the store the server's session lands in
    // (T565/DataStore9848.js:16-58 - node.gSlotDataStore.playSession is the state-updated body with its keys renamed, so the names
    // below are the LONG ones even though the wire carried the short ones: MsgKeyMapping, utils.mapObjectKey).
    director() { return this.live('Director9848'); },
    linhchau() {
      const d = this.director();
      if (!d) return null;
      const store = d.node.gSlotDataStore || {};
      const session = store.playSession || {};
      const bet = store.slotBetDataStore && store.slotBetDataStore.data ? store.slotBetDataStore.data : {};
      const jp = this.live('Jackpot9848');
      const spin = this.nodeAt(AT.spin);
      const spinButton = spin && spin.getComponent(cc.Button);
      const total = this.any('TotalWinPanel9848');
      const pop = this.any('JackpotWin9848');
      return {
        ready: Boolean(d.readyToPlay), trialMode: Boolean(d.trialMode), mode: store.currentGameMode || null,
        cells: this.boardCells(),
        wallet: this.labelAt(AT.wallet), win: this.labelAt(AT.win),
        totalBetLabel: this.labelAt(AT.totalBet), betDenomLabel: this.labelAt(AT.betDenom),
        jackpotLabel: this.labelAt(AT.jackpot),
        currentBetData: bet.currentBetData ?? null, steps: bet.steps ?? null,
        // 🔴 The pearl the client is standing on. DataStore9848.js:53-55 writes it only when the frame's tFl is FALSY, so a frame
        // that forgets tFl leaves it undefined - which is what this reading is here to catch.
        pearl: store.freeGameTrigger ?? null,
        // The client keeps its pools by what is left of a key once JP_PREFIX_EVENT is cut, and reads jackpotData[<level key> +
        // "_GRAND"] of the level it plays at (T322/Jackpot.js:98-111 with findKeyByValue over STEPS).
        jackpotKeys: jp && jp.jackpotData ? Object.keys(jp.jackpotData).sort() : null,
        jackpotData: jp && jp.jackpotData ? { ...jp.jackpotData } : null,
        spinnable: Boolean(spinButton && spinButton.interactable && this.seen(spin)),
        sessionId: session.id ?? null, version: session.version ?? null, betId: session.betId ?? null,
        isFinished: session.isFinished ?? null, isTrialMode: session.isTrialMode ?? null,
        state: session.state ?? null,
        winAmount: session.winAmount ?? null, winAmountPS: session.winAmountPS ?? null,
        freeAwarded: session.freeGame ?? null, freeTotal: session.freeGameTotal ?? null, freeRemain: session.freeGameRemain ?? null,
        multipliers: session.currentMultiplierList ?? null, nextMultiplier: session.nextMultiplierList ?? null,
        jackpot: session.jackpot ?? null, jpAmt: session.jpAmt ?? null,
        totalWin: total && total.content
          ? { shown: this.shownAt(AT.totalWin), target: total.content.winAmount ?? null }
          : null,
        jackpotWin: pop && pop.content
          ? { shown: this.shownAt(AT.jackpotWin), target: pop.content.winAmount ?? null, tier: pop.content.typeJP ?? null,
            label: this.labelAt(AT.jackpotWinAmount) }
          : null,
        winEffect: this.shownAt(AT.winEffect) ? { win: this.labelAt(AT.winEffectAmount) } : null,
        freeLeft: this.labelAt(AT.freeSpinsLeft),
        toast: this.labelAt(AT.toast),
      };
    },
    spin() { return this.pressAt(AT.spin); },
    // ---- the two history popups, both opened from the settings panel.
    settings() { return this.pressAt(AT.settings); },
    betHistoryOpen() { return this.pressAt(AT.betHistoryBtn); },
    jackpotHistoryOpen() { return this.pressAt(AT.jackpotHistoryBtn); },
    // This version's own cell (T568/BetCellHistory9848.js) is the family's shared T244/BetCellHistory with ONE line added: betLines
    // prints the bettingLines the server sent, which is 20 here and not the "All ways" a table of no fixed lines reads.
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
    // The detail of the row whose play session is id: the cell's own button (BetCellHistory.onClickDetail).
    pressDetail(id) {
      const cell = this.all('BetCellHistory').find((c) => c.isValid && this.seen(c.node) && String(c.playSessionId) === String(id));
      if (!cell) return 'no row';
      const b = cell.detailBtn && cell.detailBtn.getComponent(cc.Button);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no detail button';
    },
    betDetail() {
      const v = this.live('BetDetailHistory9848');
      if (!v || !this.shownAt(AT.betDetail)) return null;
      // A row opens on its SUMMARY page (T568/SlotHistorySummary9848.js over T328/SlotHistorySummaryImagesv2): "#" + the last eight
      // of the session, what it won, and one line a kind - NORMAL, FREE and JACKPOT.
      const sum = this.live('SlotHistorySummary9848');
      const said = (label) => (label && label.node && label.node.activeInHierarchy ? label.string : null);
      const kinds = sum && sum.content ? Object.fromEntries(sum.content.children.filter((n) => n.active).map((n) => {
        const item = n.getComponent('ItemWinHistory');
        return [n.typeWin ?? (item ? item.typeWin : '?'), item && item.valueWin ? item.valueWin.getComponent(cc.Label).string : null];
      })) : null;
      return {
        shown: true, session: v.sessionId ?? null, title: v.title ? v.title.string : null,
        // ": <amount>" beside the title: what the page's own step paid, and on a FREE page the pop added in
        // (BetDetailHistory9848.js:93-111, which reads latestWinJackpotInfo as a LIST).
        titleWin: v.titleWinAmt && v.titleWinAmt.getComponent ? (v.titleWinAmt.getComponent(cc.Label) || {}).string ?? null : null,
        summary: sum ? { session: said(sum.sessionLabel), totalWin: said(sum.totalWinLabel), kinds } : null,
        totalWin: v.labelTotalWin ? v.labelTotalWin.string : null,
        page: v.currentPage ?? null,
        rows: v.table && v.table.node && v.table.node.active ? v.table.node.children.filter((n) => n.active).length : 0,
        // The list on the left, one row a step plus "Tổng kết": this version has no respin, so every step of the session is a row
        // of its own (BetDetailHistory9848.loadModeItem reads scroll, which LinhChauFrames.HistoryScroll fills "index:mode").
        listRows: v.scrollContainer ? v.scrollContainer.children.length : null,
        // What the table itself ended up drawing. renderResult turns all three panels off and then on for the page's mode at the very
        // END of its work (T328/SlotTableHistory.js:33-58), so "exactly one up" is the proof it ran through without throwing.
        drew: v.table ? {
          mode: v.table.currentMode ?? null,
          normal: Boolean(v.table.normalGame && v.table.normalGame.active),
          free: Boolean(v.table.freeGame && v.table.freeGame.active),
          bonus: Boolean(v.table.bonusGame && v.table.bonusGame.active),
        } : null,
      };
    },
    // The detail's own "next": the page of one spin, which is what asks for getHistoryUserSpinDetails (BetDetailHistory.onNextButton).
    detailNext() {
      const v = this.live('BetDetailHistory9848');
      const b = v && v.nextBtn ? v.nextBtn.getComponent(cc.Button) : null;
      if (!b || !b.interactable || !b.node.activeInHierarchy) return 'no next page';
      return this.press(b) ? 'pressed' : 'not pressable';
    },
    // A row of the list on the left, pressed as a player presses it: the row's own button calls onClick, which sends
    // ON_SCROLL_CLICK up with its index (T328/BetHistoryScrollItem.js:11-20) and the detail asks for that page.
    detailRow(index) {
      const v = this.live('BetDetailHistory9848');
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
      const v = this.live('JackpotHistory9848');
      if (!v || !this.shownAt(AT.jackpotHistory)) return null;
      // No cell class of its own: the prefab (JackpotCellHistory9948.prefab - the bundle's own typo) carries the family's shared
      // T244/JackpotCellHistory, whose four labels are time / account / bet / winAmount.
      const cells = this.all('JackpotCellHistory').filter((c) => c.isValid && this.seen(c.node));
      return {
        shown: true, empty: Boolean(v.noJackpotText && v.noJackpotText.active),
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
    // 🔴 Toward the one engine fault this bundle shows (see the foot of this file): Audio.prototype.stop asks a clip that is STILL
    // LOADING to stop, and when the load finally lands the clip has been recycled - _element is null and cocos2d-js-min throws
    // inside its own scheduled callback. This names every such stop that goes through cc.audioEngine, with the clip, for the client
    // lane to read. It does NOT see a stop called on an AudioSource component or by the engine's own recycling, and a run has had
    // the fault with nothing recorded here, so an empty list rules nothing out.
    for (const name of ['stop', 'stopAll', 'stopMusic', 'stopAllEffects', 'pauseAll']) {
      const was = cc.audioEngine ? cc.audioEngine[name] : null;
      if (typeof was !== 'function') continue;
      cc.audioEngine[name] = function slotAudio() {
        try {
          const id = typeof arguments[0] === 'number' ? arguments[0] : null;
          const kept = cc.audioEngine._id2audio || {};
          const audios = id === null ? Object.keys(kept).map((k) => kept[k]) : [kept[id]];
          for (const audio of audios) {
            const src = audio && audio._src;
            if (!src || src.loaded) continue;
            if (typeof window.__slotAudio === 'function') {
              window.__slotAudio({ call: name, id, src: String(src.nativeUrl || src._nativeUrl || src.name || '(unnamed)'), state: audio._state ?? null });
            }
          }
        } catch (e) { /* reading only, never in the way */ }
        return was.apply(this, arguments);
      };
    }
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
  foreign: [], httpErrors: [], rest: [], htmlAnswers: [], sockets: [], audio: [],
  // Every symbol seen standing on a board, and the ones that drew nothing; and the moment the player pressed back (NK1).
  boardArt: { seen: {}, blank: [], hidden: [] }, leftAtMs: null, firstError: null, afterLeaving: null,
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
    rec.firstError ??= { atMs: rec.now(), stack: stack.slice(0, 4_000) };
  });
  await context.exposeBinding('__slotToast', (_, message) => rec.toasts.push({ atMs: rec.now(), message }));
  await context.exposeBinding('__slotThrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__slotAudio', (_, v) => { if (rec.audio.length < 200) rec.audio.push({ atMs: rec.now(), ...v }); });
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
const ev = (page, fn, arg) => page.evaluate(fn, arg);
// 🔴 Every reading of the scene feeds the picture check, not one board: which symbols a board shows depends on which ones land, and
// a single board of fifteen cells can miss half of the ten. The run reads the scene hundreds of times, over the paid game, the free
// round and the pop, so what it saw is nearly every symbol - and the check says how many distinct ones it saw, so "clean" cannot
// mean "looked at nothing".
// 🔴 A cell that shows nothing is a missing picture only when the picture under it is not its symbol's own, and only when it STAYS
// so: the symbols of a win go to opacity 0 with their own picture still on them while their spine plays and while the next ones
// fall. It counts on a board at rest - the spin button ready -, or once it has stood in the same cell for HIDDEN_MS.
const HIDDEN_MS = 3_000;
// T570/SlotSymbol9848.js:35-41 keys its picture table by the frame's name with a FOUR-DIGIT prefix cut (/^\d{4}_/), and the frames
// of this bundle are clean - 9848_2 … 9848_JP, no hash tails - so every symbol the server names has a picture to find.
const ownPicture = (cell) => cell.frame === `${SERVICE}_${cell.symbol}`;
// The cells of a board that carry a symbol. A board no spin has dressed yet names fewer than its fifteen.
const standing = (seen) => (seen?.cells ?? []).filter((cell) => cell.onScreen && cell.symbol);
const slot = async (page) => {
  const state = await ev(page, () => window.__slot.linhchau());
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

// The keyed jackpot frame the lobby is told (10000 with JsKt): what the tile kts_9848 shows, read from the wire itself.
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
// 🔴 Variant B: a step rides FLAT in the message, so what comes back IS the step - `nested` is read only to prove it is empty.
/// `settle` waits for the session to CLOSE: a spin that opens the free round keeps the session open while the client plays its eight
/// free spins out, one `fg` at a time, and its `won` keeps growing. A caller that wants the whole spin must wait for status 2; the
/// one this flow walks out of halfway wants it still open, and asks for no settling.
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
    // Long: a spin the server draws freely can open the free round, and the client then plays eight free spins out by itself before
    // the session closes - minutes, not seconds, on a machine running several lanes at once.
    session = await until(() => { const row = sessionOf(step.id); return row?.status === 2 ? row : null; }, 600_000, 500) ?? session;
  }
  return { label, ready: Boolean(ready), pressed, from, before, sent: sent?.data ?? null, step, nested, session };
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-linhchau', '--note', 'genb-linhchau-flow']);
  // Ten pools, one a bet level, each seeded 10,000 coins OF THAT LEVEL - 500 spins at every rung (V1020).
  const rows = poolRows();
  const seeds = LEVEL_KEYS.map((key, i) => ({ level: i + 1, key: `${PREFIX}${key}_GRAND`, held: pool(i + 1), seed: seedOf(i + 1), coin: COINS[i] }));
  rec.step('623\'s switch opened on this run\'s database, its TEN GRAND pools seeded, one at every bet level - 10,000 coins OF THAT LEVEL (V1020)',
    switched.length > 0 && rows === 10 && seeds.every((p) => p.held === p.seed && p.seed === SEED_COINS * p.coin),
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

    // 2. The lobby's keyed jackpot: the tile's FOUR keys, levels 7 to 10 and no others.
    const keyed = await until(() => keyedJackpots(), 30_000, 500);
    const told = keyed?.tiles?.[TILE] ?? null;
    const want = Object.fromEntries(LOBBY_LEVELS.map((level) => [poolKey(level), pool(level)]));
    rec.step(`the lobby's keyed jackpot frame (10000, JsKt): ${TILE} carries the four keys ${LOBBY_KEYS[0]} … ${LOBBY_KEYS[3]} = the ledger's pools of levels 7 to 10, and nothing of the six cheaper ones`,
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
    // 🔴 ed carries the pearl of the FIRST bet level, because createDefaultBet opens the client on Object.values(mb)[0] and the
    // client never asks again when the player changes bet (HOP-DONG-LINH-CHAU.md §2).
    const pearlTold = pearlOf(1);
    await page.screenshot({ path: path.join(cfg.artifacts, `linhchau-${cfg.portal}-open.png`) });
    rec.step(`the tile ${TILE}: the scene g9848 on the cc30 socket of the site; the join sent as the SHORT ${JOIN_REQUEST} and answered under exD/jp/gCN — mb the ten rungs, ed the big wins and the pearl of level 1, the wallet the ledger holds, jp ALL TEN pools (the lobby reads only four of them)`,
      Boolean(tile) && Boolean(shown) && socket?.host === cfg.host && Boolean(joinSent)
      && join?.exD?.mb === LADDER && join?.exD?.ed === `${BIG_WINS}#lt:${pearlTold}`
      && join?.exD?.metaDataUser?.currentWalletAmount === gold()
      && join?.gCN === JACKPOT_CHANNEL
      // The short dialect's own names: nothing of the long spelling is on the frame (Cc30SlotDialect.Short).
      && join?.extendData === undefined && join?.groupChannelName === undefined
      && JSON.stringify(Object.keys(join?.jp ?? {}).sort()) === JSON.stringify([...ALL_KEYS].sort())
      && shown.trialMode === false,
      { tile, socket: socket ?? null, sent: joinSent?.data ?? null, join, pearl: pearlTold, screen: shown });

    // The board as a player finds it on coming in, before any spin: what coming in again is held to (10b).
    const asFound = standing(await until(async () => { const s = await slot(page); return s?.spinnable && standing(s).length > 0 ? s : null; }, 60_000, 500)).length;

    // The rung the scene opened at, read off its own store, and the money of that rung: every step after this one counts in it.
    BET = Number(shown?.currentBetData ?? 0);
    BET_LEVEL = STAKES.indexOf(BET) + 1;
    COIN = BET / SPIN_CREDIT;
    BET_ID = `${LEVEL_KEYS[BET_LEVEL - 1] ?? '?'}0`;
    console.log(`NOTE the scene opened at rung ${BET_LEVEL} of ten: bId ${BET_ID}, ${BET.toLocaleString('en-US')} a spin, ${COIN.toLocaleString('en-US')} a coin`);

    // The ten pools on the channel, and the label of the level the scene opens at.
    const wantKeys = LEVEL_KEYS.map((key) => `${key}_GRAND`).sort();
    const labelled = await until(async () => {
      const s = await slot(page);
      return digits(s.jackpotLabel) === pool(BET_LEVEL) && walletIs(s.wallet, gold()) ? s : null;
    }, 30_000);
    const screen = labelled ?? await slot(page);
    rec.step(`the jackpot channel's jud: the ten pools by their level keys, the game's own label = the pool of level ${BET_LEVEL}, the bet ${BET.toLocaleString('en-US')}, and the pearl standing at a level the client knows`,
      jackpotTold?.namespace === JACKPOT_NAMESPACE && Boolean(labelled)
      && JSON.stringify(screen.jackpotKeys) === JSON.stringify(wantKeys)
      && BET_LEVEL >= 1 && screen.currentBetData === BET
      // 🔴 The pearl is never undefined on the client: DataStore9848.js:53-55 only ever writes it, so a frame without tFl would
      // leave it so (LinhChauFrames.Pearl).
      && Number(screen.pearl) >= 1 && Number(screen.pearl) <= 3
      // Both bet labels, shortened as the client shortens them: the stake and the coin it is twenty of.
      && screen.totalBetLabel === shortOf(BET) && screen.betDenomLabel === shortOf(COIN),
      { jud: jackpotTold ? { namespace: jackpotTold.namespace, ch: jackpotTold.ch } : null, pool: pool(BET_LEVEL), screen });

    // 4. A paid spin that pays nothing, ordered. 🔴 The step is the body itself: nothing under "9848" (variant B).
    order(ORDER.nothing);
    const blank = await spinThrough(page, 'nothing', true);
    const blankWallet = await until(async () => { const s = await slot(page); return walletIs(s.wallet, gold()) ? s : null; }, 30_000);
    rec.step(`a paid spin an operator ordered to pay nothing: ${SPIN_REQUEST} {bId:"${BET_ID}"} answered by ${STATE_UPDATED} whose body IS the step — s and NO ss, tFl there as always, no pl — the session in the books, the ledger = before − ${BET.toLocaleString('en-US')}, the wallet label = the ledger`,
      blank.ready && blank.pressed === 'pressed' && blank.sent?.bId === BET_ID && blank.sent?.betId === undefined
      && blank.nested === null && blank.step?.sId === SERVICE && blank.step?.bId === BET_ID
      && blank.step?.isT === 'F' && blank.step?.isF === 'T'
      && blank.step?.s === 1 && blank.step?.ss === undefined
      && Number(blank.step?.tFl) >= 1 && blank.step?.pl === undefined && blank.step?.wa === undefined
      && Array.isArray(blank.step?.mx) && blank.step.mx.length === CELLS
      && blank.session?.totalBet === BET && blank.session.won === 0 && blank.session.status === 2
      && blank.session.poolLevel === BET_LEVEL
      && gold() === blank.before - BET && Boolean(blankWallet),
      { sent: blank.sent, nested: blank.nested,
        step: blank.step ? { id: blank.step.id, sId: blank.step.sId, v: blank.step.v, bId: blank.step.bId, isF: blank.step.isF, s: blank.step.s, ss: blank.step.ss, tFl: blank.step.tFl, mul: blank.step.mul } : null,
        books: blank.session, ledger: gold(), wallet: (blankWallet ?? await slot(page)).wallet });

    // 4b. The board the paid spin stopped on, read whole once so the run has at least one full board behind the picture check at the
    // end (every other reading feeds it too - see slot()). The grid itself is the server's, and step 4 read it off the wire, so a
    // cell with no picture is the client's own art: this is the one thing the run looks at that a player SEES on the reels.
    await until(async () => {
      const seen = await slot(page);
      return seen?.cells && standing(seen).length >= CELLS ? seen.cells : null;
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

    // 6. The free round, ordered: eight spins, which the client asks for one `fg` at a time.
    order(ORDER.freeGame);
    const freeFrom = rec.cc30.length;
    const opened = await spinThrough(page, 'free game');
    const freeSession = opened.step?.id ?? null;
    const awarded = opened.step?.fg ?? null;
    const played = freeSession
      ? await until(() => { const row = sessionOf(freeSession); return row?.status === 2 ? row : null; }, 480_000, 1_000)
      : null;
    const freeBooks = freeSession ? stepsOf(freeSession) : { steps: 0, free: 0, jackpot: 0, boost: 0 };
    // 🔴 Counted by COMMAND ID, not by frame: the client re-sends a request under the same id when its socket stalls, and the server
    // answers each with the same step (which is what the family's idempotency is for), so the frames are more than the steps asked for.
    const asked = (request) => new Set(cc30('out', request, freeFrom).map((m) => m.data?.cId)).size;
    const freeRequests = await until(() => (asked(FREE_REQUEST) >= FREE_SPINS ? asked(FREE_REQUEST) : null), 120_000) ?? asked(FREE_REQUEST);
    const result = await until(async () => { const s = await slot(page); return s?.totalWin?.target != null ? s.totalWin : null; }, 120_000, 100);
    const freeWallet = await until(async () => { const s = await slot(page); return walletIs(s.wallet, gold()) ? s : null; }, 120_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `linhchau-${cfg.portal}-freegame.png`) });
    rec.step(`the free round an operator ordered: the paid spin awarded its ${FREE_SPINS} spins (fg = fta), the client asked ${FREE_REQUEST} for every one of them by itself and NEVER rg (this version has none), the TotalWinPanel showed what the session paid, and the ledger = before − ${BET.toLocaleString('en-US')} + what it won`,
      opened.pressed === 'pressed' && awarded === FREE_SPINS && opened.step?.fta === FREE_SPINS
      && opened.step?.fRe === FREE_SPINS && opened.step?.s === 1
      && freeRequests === FREE_SPINS && cc30('out', 'rg', freeFrom).length === 0
      && freeBooks.steps === FREE_SPINS + 1 && freeBooks.free === FREE_SPINS
      && played?.status === 2 && played.totalBet === BET
      && Boolean(result) && result.target === played.won
      && gold() === opened.before - BET + played.won && Boolean(freeWallet),
      { step: opened.step ? { id: opened.step.id, fg: opened.step.fg, fta: opened.step.fta, fRe: opened.step.fRe, mul: opened.step.mul, tFl: opened.step.tFl } : null,
        awarded, freeRequests, bookSteps: freeBooks, books: played, popup: result,
        ledger: gold(), wallet: (freeWallet ?? await slot(page)).wallet });

    // 6b. Out of the game mid-round and back in. A session of this version is open only inside its free round: the join answers with
    // it under the player's OWN user id (Cc30SlotGame.JoinAsync), the client lifts it out as dataResume when it says isFinished
    // false (T321/gameStateSlot.js, T310/Director.js runAction("Resume")) and plays the rest of it out itself
    // (T565/NormalGameWriter9848.js:9-28 makeScriptResume, which reads bId, tFl, nMx/fMx, fg, fRe, mul, wat and neMl).
    order(ORDER.freeGame);
    const leaving = await spinThrough(page, 'free round to walk out of');
    const leftSession = leaving.step?.id ?? null;
    // 🔴 The page is FROZEN before it is reloaded, not raced: the client plays eight free spins out in a second or two of its own
    // time, while a reload with its login takes the best part of a minute - so a run that waited for "half played" would find the
    // session finished and have nothing to resume. Paused, the scheduler stops and the writer cannot ask for another step; the
    // socket still carries what the server already sent, which the recorder above reads. The reload throws the paused page away.
    const frozen = await ev(page, () => { cc.director.pause(); return cc.director.isPaused(); });
    const halfway = await until(() => {
      const row = leftSession ? sessionOf(leftSession) : null;
      const steps = leftSession ? stepsOf(leftSession).steps : 0;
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
    await page.screenshot({ path: path.join(cfg.artifacts, `linhchau-${cfg.portal}-resume.png`) });
    rec.step('the page frozen with free spins still owed and then reloaded: the join carries the open session under the player\'s own user id, unfinished, with s=2, its boards, the pearl and what it still owes — and the client plays the rest of it out, the one session paying once',
      frozen === true && Boolean(halfway) && Boolean(backInLobby) && Boolean(backShown) && Boolean(resumed)
      && String(resumed.id) === String(leftSession) && resumed.sId === SERVICE && resumed.isF === 'F'
      && resumed.cId === undefined && resumed.s === 2
      && Array.isArray(resumed.mx) && resumed.mx.length === CELLS
      && Array.isArray(resumed.nMx) && resumed.nMx.length === CELLS
      && Number(resumed.tFl) >= 1 && resumed.fg === FREE_SPINS && resumed.fta === FREE_SPINS && resumed.fRe > 0
      && finishedOff?.status === 2 && finishedOff.totalBet === BET
      && gold() === leaving.before - BET + finishedOff.won && Boolean(resumeWallet),
      { frozen, halfway, resume: resumed, books: finishedOff,
        ledger: gold(), wallet: (resumeWallet ?? await slot(page)).wallet });

    // 7. The jackpot, ordered: the paid spin opens the free round and its FIRST free spin shows three money trees. The pop pays the
    // pool as this spin leaves it - what it held plus this spin's own share of its stake - and it does NOT end the round: the seven
    // spins left are played out afterwards (HOP-DONG-LINH-CHAU.md §9.6).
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
    const jackpotSteps = jackpotSession ? stepsOf(jackpotSession) : { jackpot: 0, boost: 0, steps: 0, free: 0 };
    const pops = jackpotSession ? popsOf(jackpotSession) : [];
    // The pop's own step, as the wire carried it: jp and jpAmt (this version sends no lastEvent).
    const popStep = rec.cc30.find((m, i) => i >= jackpotFrom && m.direction === 'in' && m.ev === STATE_UPDATED && m.data?.jpAmt)?.data ?? null;
    // The cutscene turns its node on before it fills its amount and closes itself afterwards (JackpotWin9848.finish): what it was
    // told to show stays on the component, so it is read there and kept as it was last seen.
    let effect = null;
    await until(async () => {
      const s = await slot(page);
      if (s?.jackpotWin?.target) effect = s.jackpotWin;
      return pops.some((p) => p.jackpot === effect?.target) ? effect : null;
    }, 180_000, 100);
    const popWallet = await until(async () => { const s = await slot(page); return walletIs(s.wallet, gold()) ? s : null; }, 120_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `linhchau-${cfg.portal}-jackpot.png`) });
    rec.step(`the jackpot an operator ordered: three money trees on the round's FIRST free spin, jp and jpAmt on that step, the cutscene showing the pool, the round playing its ${FREE_SPINS} spins out all the same, the pool back at exactly its seed, the ledger up by the whole win`,
      popped.pressed === 'pressed' && popStep?.jpAmt === popAmount
      && popStep?.jp?.[0] === `${poolKey(BET_LEVEL)};${popAmount}.0`
      && popStep?.s === 2
      && pops.length >= 1 && pops[0].jackpot === popAmount && jackpotSteps.jackpot >= popAmount
      // The pop does not end the round: the session still holds its paid spin and all eight free ones.
      && jackpotSteps.steps === FREE_SPINS + 1 && jackpotSteps.free === FREE_SPINS
      && Boolean(effect) && pops.some((p) => p.jackpot === effect.target)
      && won >= jackpotSteps.jackpot && pool(BET_LEVEL) === seedOf(BET_LEVEL)
      && gold() === popped.before - BET + won && Boolean(popWallet),
      { pop: popAmount, poolBefore, pops, books: popBooks, steps: jackpotSteps, cutscene: effect,
        step: popStep ? { id: popStep.id, v: popStep.v, s: popStep.s, jp: popStep.jp, jpAmt: popStep.jpAmt, wat: popStep.wat } : null,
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
    await page.screenshot({ path: path.join(cfg.artifacts, `linhchau-${cfg.portal}-history.png`) });
    rec.step('the bet history popup: its rows are the books\' sessions, each naming its twenty pay lines (this version prints the count, not "All ways"), the free round\'s row and the pop\'s row carrying their own dots',
      settings === 'pressed' && opened8 === 'pressed' && Boolean(rowsShown) && spinsRest?.http === 200
      && digits(newest?.lines) === 20 && digits(newest.totalBet) === BET && digits(newest.betDenom) === COIN
      && freeRow?.dots.free === true && jackpotRow?.dots.jackpot === true,
      { settings, opened: opened8, rows: rowsShown, total, rest: spinsRest ?? null });
    const pressedDetail = await ev(page, (id) => window.__slot.pressDetail(id), jackpotSession);
    const detail = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      return digits(d?.summary?.totalWin) === won ? d : null;
    }, 30_000);
    const summaryRest = rec.rest.find((r, i) => i >= restFrom && r.path === '/history/getHistoryUserSpinSummary');
    await page.screenshot({ path: path.join(cfg.artifacts, `linhchau-${cfg.portal}-detail.png`) });
    rec.step('the pop\'s row opened: getHistoryUserSpinSummary answered and its summary page says the session, what it won and that the pop is what paid most of it',
      pressedDetail === 'pressed' && detail?.shown === true && String(detail.session) === String(jackpotSession)
      && summaryRest?.http === 200 && digits(detail.summary.kinds?.JACKPOT) === jackpotSteps.jackpot
      && digits(detail.summary.totalWin) === won
      // "#" + the last eight of the play session (SlotHistorySummary9848.updateData).
      && String(detail.summary.session ?? '').endsWith(String(jackpotSession).slice(-8)),
      { pressed: pressedDetail, detail, summary: summaryRest ?? null, won, pop: jackpotSteps.jackpot });
    // The next page is one spin of the session: that is what asks for getHistoryUserSpinDetails.
    const detailFrom = rec.rest.length;
    const pressedNext = await ev(page, () => window.__slot.detailNext());
    const stepPage = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      return d?.rows > 0 && d.drew && [d.drew.normal, d.drew.free, d.drew.bonus].filter(Boolean).length === 1 ? d : null;
    }, 30_000);
    const detailsRest = rec.rest.find((r, i) => i >= detailFrom && r.path === '/history/getHistoryUserSpinDetails');
    // 🔴 The list holds one row A STEP plus "Tổng kết" - this version has no respin, so nothing is folded into another row
    // (LinhChauFrames.HistoryScroll writes one "index:mode" an entry). The panel of the page's own mode being up is renderResult
    // having run to its end: it threw halfway on 621 (no result.metaDataDetail) while the table node was already on screen, so
    // "rows > 0" alone says nothing.
    rec.step('the detail\'s next page: getHistoryUserSpinDetails answered, the page of one spin drawn by the table itself, and the list holds a row for every step of the session',
      pressedNext === 'pressed' && detailsRest?.http === 200 && Boolean(stepPage)
      && stepPage.listRows === jackpotSteps.steps + 1,
      { pressed: pressedNext, details: detailsRest ?? null, page: stepPage ?? null, books: jackpotSteps });

    // 8b. The page the POP is on, opened by its own row. 🔴 That page is the only one carrying latestWinJackpotInfo, and this client
    // reads it TWO ways in one file - BetDetailHistory9848.js:93-97 takes `e[0].jackpotAmount` (a LIST) while the base class's
    // updateTitleJP takes `e.jackpotId` (an object). Walking to the page is what says which reading is alive: a wrong shape is a
    // TypeError, which the run's "no uncaught error" catches, and the page would draw no panel. On a free page the title's own
    // amount is the step's win WITH the pop added (`a = winAmount + jackpotAmount`).
    const oneOf = (d) => Boolean(d?.drew) && [d.drew.normal, d.drew.free, d.drew.bonus].filter(Boolean).length === 1;
    const at = pops[0] ?? { at: -1, won: 0, jackpot: 0 };
    // 🔴 currentPage is set by the press, BEFORE the answer: waiting on it alone reads the page BEFORE this one. The answer is what
    // to wait for - the client draws inside its own callback - so the walk counts the answers of the detail endpoint.
    const answers = () => rec.rest.filter((r) => r.path === '/history/getHistoryUserSpinDetails').length;
    const seenAnswers = answers();
    const rowPressed = await ev(page, (index) => window.__slot.detailRow(index), at.at);
    await until(() => (answers() > seenAnswers ? true : null), 30_000, 200);
    const popPage = await until(async () => {
      const d = await ev(page, () => window.__slot.betDetail());
      return oneOf(d) && d.page === at.at ? d : null;
    }, 20_000, 250);
    rec.step(`the page the pop is on, opened as a player opens it — row ${at.at}: the table drew it as a FREE page, and its own win is the step's ${at.won.toLocaleString('en-US')} with the pool ${at.jackpot.toLocaleString('en-US')} added`,
      rowPressed === 'pressed' && Boolean(popPage) && popPage.drew?.mode === 'free'
      && digits(popPage.titleWin ?? '') === at.won + at.jackpot,
      { row: rowPressed, popStep: at, page: popPage ? { page: popPage.page, mode: popPage.drew?.mode ?? null, titleWin: popPage.titleWin } : null });

    await ev(page, () => window.__slot.pressAt(window.__slot.AT.betDetailClose));
    await page.waitForTimeout(800);
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.betHistoryClose));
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
    await page.screenshot({ path: path.join(cfg.artifacts, `linhchau-${cfg.portal}-jackpothistory.png`) });
    const shows = JSON.stringify(jackpotHistory?.labels ?? []);
    rec.step('the jackpot history popup: jackpothistory/slot answered, the pop listed with the pool it paid and the player\'s own name, a full page with the crowd\'s pops',
      opened9 === 'pressed' && jackpotRest?.http === 200 && jackpotHistory?.empty === false
      && shows.includes(at.jackpot.toLocaleString('en-US')) && shows.includes(displayName) && jackpotHistory.labels.length >= 6,
      { settings: settings9, opened: opened9, rest: jackpotRest ?? null, history: jackpotHistory, pop: at.jackpot, displayName });
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.jackpotHistoryClose));
    await page.waitForTimeout(1_200);
    // And the settings panel itself, which both histories opened from and which stays up over the back button.
    await ev(page, () => window.__slot.pressAt(window.__slot.AT.settingsClose));
    await page.waitForTimeout(1_200);

    // 10. Out to the lobby. The moment of the press is kept, and five seconds later the run writes down what the page is standing
    // on - the evidence the client lane reads if a scene tears itself down badly (NK1).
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
    await page.screenshot({ path: path.join(cfg.artifacts, `linhchau-${cfg.portal}-lobby.png`) });
    rec.step('out through the back button: the lobby again, its label = the ledger',
      left === 'pressed' && Boolean(lobby) && Boolean(labelledLobby),
      { left, labels: labelledLobby?.labels ?? lobby?.labels ?? null, ledger, afterLeaving: rec.afterLeaving });

    // 10b. In again, and out again. A scene that was torn down badly the first time takes its wreckage into the second: the board
    // comes back with pictures missing or the game does not open at all, which one trip through cannot show (chat 04, NK1).
    const again = await until(() => ev(page, (id) => { const o = window.__slot.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 30_000, 1_000);
    const board = await until(async () => {
      const seen = await slot(page);
      return seen?.spinnable && standing(seen).length >= Math.min(asFound, CELLS) ? seen : null;
    }, 90_000, 500);
    await page.screenshot({ path: path.join(cfg.artifacts, `linhchau-${cfg.portal}-again.png`) });
    const onBoard = standing(board);
    const leftAgain = await ev(page, () => window.__slot.back());
    const lobbyAgain = await until(async () => {
      const st = await ev(page, () => window.__slot.state()).catch(() => null);
      const g = await slot(page).catch(() => null);
      return st?.loggedIn && st.lobby && !g ? st : null;
    }, 90_000, 500);
    rec.step('in again from the lobby and out again: the board comes up whole the second time too, and the lobby comes back',
      // A FLOOR of one whole board, not "no fewer than last time": the opening board is the client's own draw, and a tall symbol
      // hides the cell under it, so the count moves between two entries (621 went 18 then 16 and was red for nothing, main 28/12).
      again === 'tile pressed' && Boolean(board) && asFound >= CELLS && onBoard.length >= CELLS && leftAgain === 'pressed' && Boolean(lobbyAgain),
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
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `linhchau-${cfg.portal}-failed.png`) }).catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
}
// Every symbol standing on a board draws its own picture. A blank one would keep the picture of the symbol that stood there before -
// changeToSymbol found no picture under the name and said nothing (T570/SlotSymbol9848.js:48-52). Unlike 621 and 624, this bundle's
// own frames are clean (9848_2 … 9848_JP with no hash tails), so there is no AK1 here to excuse: a red here is a real defect.
function boardArt() {
  const seen = Object.keys(rec.boardArt.seen).sort();
  const cells = Object.values(rec.boardArt.seen).reduce((sum, n) => sum + n, 0);
  const blank = rec.boardArt.blank;
  const name = `every symbol this run saw standing on a board draws its own picture (${seen.length} symbols over ${cells} cells read)`;
  const where = blank.length === 0 ? '' : ` — no picture for ${[...new Set(blank.map((cell) => cell.symbol))].sort().join(', ')}`;
  return [`${name}${where}`, cells >= CELLS && blank.length === 0,
    { build: cfg.clientCommit, table: cfg.clientTable, symbols: seen, cells, blank: blank.slice(0, 10) }];
}
const sockets = [...new Set(rec.sockets.map((s) => s.host))];
// 🔴 ONE fault of the engine is set aside here, by its exact text, and nothing else is. On a page that has just been loaded the win
// sound is still downloading when the game stops it; the load lands after the clip has been recycled, and cocos2d-js-min throws
// `Cannot read properties of null (reading 'pause')` out of Audio.prototype.stop, inside its own scheduled callback
// (cocos2d-js-min:1:80519, reached from an emit). It is the client's, not the wire's: it carries nothing of a frame, it fell at the
// same moment of all three runs of 28/12 — the first spin after the reload of step 6b, Hitclub twice and Go88 once — and every
// reading after it passed, the money included. WHICH clip is not pinned down: the recorder below watches cc.audioEngine's own
// stop/stopAll and named one still-loading clip there (audio/9848_sfx_win_1.mp3) in one run and none in another where the fault
// fell all the same, so the throwing stop comes from somewhere the recorder does not see — an AudioSource component, or the
// engine recycling the clip itself. Reported to the lead for the client lane; a run says how many it set aside, so a SECOND
// fault of any other shape still turns the check red — which is how the bettingLines defect of the same day was caught.
const engineAudioRace = (fault) => /reading 'pause'/.test(fault.text) && /cocos2d-js-min/.test(fault.text);
const faults = [...rec.pageErrors, ...rec.thrown];
const theirs = faults.filter(engineAudioRace);
const ours = faults.filter((fault) => !engineAudioRace(fault));
const checks = [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  [`no uncaught error but the engine's own audio race, of which ${theirs.length} (the client lane's, see the comment above)`,
    ours.length === 0, ours.slice(0, 5)],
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
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-linhchau-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  cc30: messages,
  lobbyJackpotFrames: frames.filter((f) => f.cmd === 10_000).map((f) => ({ atMs: f.atMs, socket: f.socket, direction: f.direction, JsKt: f.body?.JsKt ?? null })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-linhchau-flow`);
process.exit(ok ? 0 : 1);
