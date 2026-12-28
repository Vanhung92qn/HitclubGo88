#!/usr/bin/env node
// Baccarat (the lobby's tile ktrng_3997, the game 2420 in the books; docs/cong/go88/HOP-DONG-BACCARAT-3997.md) through a gen B portal's
// client: the released web build, on the site e2e/genb-local.mjs makes (phase baccarat-flow), in a phone's Chromium, driven through the
// client's own components. The second CROWDED Ktek table game of this repository — one table, six seats, guests, chat — and the first
// whose rounds deal CARDS, so this phase is what proves the long-key cc30 door, the five phases, the coup and the money of 3997 against
// a real browser.
// 🔴 This client has no table lobby (Director3997.js:13 isNoLobbyMode = true): the tile IS the table and leaving it is the portal's
// lobby. What a player needs is therefore demanded ON SCREEN here (`seen` walks every parent), and the way out is the table's own menu
// button — a run that called the components instead would pass while a player saw an empty background.
//   1. 2420's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer
//      read from the test database); the lobby's balance = the ledger's
//   2. the tile ktrng_3997 opens the SCENE R3997 (not a mini game over the lobby); the cc30 socket on the site (socket.io 2,
//      /socket.io/), client-join-game-request answered with the TABLE: its frame (five ceilings, the five gate rates, the chip ladder
//      the SERVER sends) beside the player's own frame carrying the wallet the ledger holds
//   3. the board, the chips and the menu button are on the player's screen, each gate's rate printed as the frame sent it, and the
//      client asked for no other join
//   4. the table is crowded: guests in its six seats, the audience counted, their chips on the gates (the virtual table, display-only)
//   5. a round an operator set to a Banker win: 10,000 on CÁI through the client's own felt — the request naming the player's TOTAL on
//      the gate in whole coins under the WIRE's gate id (4), the books holding it under the FAMILY's (2) —, and the settlement paying
//      1.95 x 10,000 (Paytable.Classic)
//   6. the cards: the frame's cif is the coup the books hold, card for card, and the client prints both scores
//   7. a round an operator set to a Player win: the same 10,000 on CÁI comes back with nothing, and the ledger agrees
//   8. the guests chat and the client's own box holds the lines; a line of the player's own goes out and comes back
//   9. the popups: the statistics (getStatisticBaccarat), the player list (getTablePlayers, its second page asked by scrolling to the
//      bottom), and from the table's menu the rounds' history (getUserHistory, its gates named PLAYER/BANKER/…) and the day's top
//      winners (getTopWinnersInfo)
//  10. out by the menu's leave button, answered client-leave-game-result: the portal's lobby, live; then the tile again, mid-round: the
//      table on screen, its snapshot carrying the running round and the road before it (rh), and the stake the player then lays
//  11. the money: the books' settled rounds of this player = the ledger, and every Baccarat transaction sums to zero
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
  console.error('genb-baccarat-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=baccarat-flow)');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
// The browser maps the site's NAME to the address the run serves it on (genb-local.mjs: the door is https behind the portal's Caddy).
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';

const GAME = 2420;
const TILE = 'ktrng_3997';
const SERVICE = '3997';
// The one public table of this version (BaccaratClassicWire.TableId, contract §11).
const TABLE = SERVICE + 'T000001';
const STAKE = 10_000;
// The gates, contract §4: the WIRE numbers them 1 condoi, 2 con, 3 hoa, 4 cai, 5 caidoi (Config3997.js:145-152 MAP_BET_BOX); the FAMILY
// numbers them 1 Player, 2 Banker, 3 Tie, 4 PlayerPair, 5 BankerPair (Games.Baccarat.Gate), and that is what the books hold.
const WIRE_GATES = { 1: 'condoi', 2: 'con', 3: 'hoa', 4: 'cai', 5: 'caidoi' };
const BANKER_WIRE = 4;
const BANKER_FAMILY = 2;
// What the operator sets each round to (game.baccarat_result_override: 1 Player, 2 Banker, 3 Tie, and a pair on each hand or not).
const WON = { winner: 2, playerPair: false, bankerPair: false, name: 'Cái thắng' };
const LOST = { winner: 1, playerPair: false, bankerPair: false, name: 'Con thắng' };
// What one coin on Cái comes back as in each (Paytable.Classic: Banker 1.95, and nothing when the Player wins).
const WON_RETURN = 19_500;
// The wire's own names (contract §3, §6): the long-key Ktek dialect, as Sicbo Dragon's.
const JOIN_GAME = 'client-join-game-request';
const BET_REQUEST = 'client-betting-request';
const LEAVE_REQUEST = 'client-leave-table-request';
const JOIN_GAME_RESULT = 'client-join-game-result';
const LEAVE_GAME_RESULT = 'client-leave-game-result';
// The room view's two joins: a client without a table lobby never sends either.
const TABLE_JOINS = ['client-join-table-with-id-request', 'client-quick-join-table-request'];
const STATE_UPDATED = 'state-updated';
const CHAT_MESSAGE = 'chat-message';
// The phases the frames carry (contract §4.1; GameDefine3997.js GAME_STATES).
const PHASE = { start: 0, betting: 1, locked: 2, result: 3, finish: 4 };
// This game's REST routes as the BROWSER asks them: API_URL is "" in the release's app-config.json, so serviceRest.postWithHeader
// (T256/serviceRest.js:268-288) builds them relative to the page, and the door rewrites them to /cc30{uri} for the game host
// (deploy/portal/Caddyfile @genbKtekRest, Cc30Rest.Prefix). 3997 asks THREE and never the last result (DeployConsistencyTests.PortalCc30).
const STATISTIC = '/history/getStatisticBaccarat';
const USER_HISTORY = '/history/getUserHistory';
const TOP_WINNERS = `/action/${SERVICE}/getTopWinnersInfo`;
const TABLE_PLAYERS = `/action/${SERVICE}/getTablePlayers`;
// The rows a page of the player list holds: BTBaseConfig.js:164-168 DEFAULT_NUMBER_PLAYER_ON_LIST, what the client asks for.
const PLAYERS_PAGE = 15;
const CC30_REST = [STATISTIC, USER_HISTORY, TOP_WINNERS, TABLE_PLAYERS];
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
// One cc30 answer with its body read (`body` is filled a tick after the entry): what the popup was handed.
const answered = (path, from) => rec.rest.slice(from).find((r) => r.path === path && r.body !== undefined) ?? null;
const bodyOf = (answer) => { try { return JSON.parse(answer?.body ?? 'null')?.data ?? null; } catch { return null; } };
// The round the client numbers "#123": the books hold the number alone.
const number = (gn) => Number(String(gn ?? '').replace(/[^0-9]/g, ''));
// What the books hold of this player on one round of this game: its stake, what it was paid back, the status and the coup as it was laid.
const roundOf = (gn) => {
  const row = query(
    `SELECT r.status, coalesce(p.stake, 0), coalesce(p.returned, -1), r.steered,
            array_to_string(r.player_cards, ';'), array_to_string(r.banker_cards, ';')
       FROM game.baccarat_round AS r
       LEFT JOIN game.baccarat_round_player AS p ON p.round_id = r.id AND p.player_id = ${playerId}
      WHERE r.game_id = ${GAME} AND r.gn = ${gn}`);
  if (!row) return null;
  const [status, stake, returned, steered, player, banker] = row.split('|');
  return {
    status: Number(status), stake: Number(stake), returned: Number(returned), steered: steered === 't',
    player: player.split(';').filter((c) => c !== '').map(Number), banker: banker.split(';').filter((c) => c !== '').map(Number),
  };
};
// The operator's set result that THIS round consumed: the close marks the row status 2 and stamps the round it was laid on
// (BaccaratRoundStore.CloseAsync). 🔴 What proves the lever is that mark, not game.baccarat_round.steered — steered is raised only when
// the coup dealt at the OPEN was of another class and the close had to deal a fresh one. When the shoe happens to agree with the
// operator the dealt coup stands, steered stays false, and the set result is applied all the same.
const appliedTo = (gn) => {
  const row = query(
    `SELECT o.winner, o.player_pair, o.banker_pair, o.status
       FROM game.baccarat_result_override AS o
       JOIN game.baccarat_round AS r ON r.id = o.applied_round_id
      WHERE r.game_id = ${GAME} AND r.gn = ${gn}`);
  if (!row) return null;
  const [winner, playerPair, bankerPair, status] = row.split('|');
  return { winner: Number(winner), playerPair: playerPair === 't', bankerPair: bankerPair === 't', status: Number(status) };
};
// What this player staked on one gate of one round, from the bet rows alone — the FAMILY's gate number.
const staked = (gn, gate) => Number(query(
  `SELECT coalesce(sum(b.amount), 0)::bigint FROM game.baccarat_bet AS b JOIN game.baccarat_round AS r ON r.id = b.round_id
    WHERE r.game_id = ${GAME} AND r.gn = ${gn} AND b.player_id = ${playerId} AND b.gate = ${gate}`));
// Every transaction of Baccarat sums to zero (CLAUDE.md §3.2 rule 7); the reference kind is the family's (LedgerReferenceKind.BaccaratRound = 11).
const unbalanced = () => Number(query(
  `SELECT count(*) FROM (SELECT t.id FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id
     WHERE t.reference_kind = 11 GROUP BY t.id HAVING sum(e.amount) <> 0) AS x`));
// What this player staked and was paid over the whole run, from the books alone (status 3 = settled).
const books = () => {
  const [stake, returned] = query(
    `SELECT coalesce(sum(p.stake), 0)::bigint, coalesce(sum(p.returned), 0)::bigint
       FROM game.baccarat_round_player AS p JOIN game.baccarat_round AS r ON r.id = p.round_id
      WHERE r.game_id = ${GAME} AND p.player_id = ${playerId} AND r.status = 3`).split('|').map(Number);
  return { stake, returned };
};
// An operator's set result for the next close, written exactly as the admin's page writes it (BaccaratResultAdmin.SetAsync: the pending
// row cancelled, then one row of status 1 — the close reads it and lays that CLASS of coup).
const setResult = (what) => query(
  `UPDATE game.baccarat_result_override SET status = 3 WHERE game_id = ${GAME} AND status = 1;
   INSERT INTO game.baccarat_result_override (game_id, winner, player_pair, banker_pair, created_by, note)
   VALUES (${GAME}, ${what.winner}, ${what.playerPair}, ${what.bankerPair}, 'worker:e2e_baccarat', 'genb-baccarat-flow')
   RETURNING id`);
const pendingResults = () => Number(query(`SELECT count(*) FROM game.baccarat_result_override WHERE game_id = ${GAME} AND status = 1`));
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
function worker(args) {
  const run = spawnSync('dotnet', [cfg.workerDll, ...args], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh', Identity__RegistrationOpen: 'false' },
  });
  if (run.status !== 0) throw new Error(`worker ${args[0]} (${run.status}): ${run.stdout} ${run.stderr}`);
  return run.stdout.trim();
}
async function until(check, timeoutMs, everyMs = 200) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const found = await check();
    if (found) return found;
    if (Date.now() > deadline) return null;
    await new Promise((r) => setTimeout(r, everyMs));
  }
}
const digits = (label) => Number(String(label ?? '').replace(/[^0-9]/g, ''));

// ------------------------------------------------------------------------------------------------ in the page
function installHelpers() {
  const h = {
    scene() { return window.cc && cc.director ? cc.director.getScene() : null; },
    cls(name) { try { return window.cc && cc.js ? cc.js.getClassByName(name) || null : null; } catch (e) { return null; } },
    mod(name) { try { return typeof window.__require === 'function' ? window.__require(name) : null; } catch (e) { return null; } },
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
    // The first node of that name anywhere under the scene, and the path it was found at: a name the client itself uses is steadier
    // than a path through nodes the scene nests for layout, and the path goes into the artifact so a move is seen, not guessed at.
    named(name) {
      const walk = (node) => {
        for (const child of node.children) {
          if (child.name === name) return child;
          const deeper = walk(child);
          if (deeper) return deeper;
        }
        return null;
      };
      const s = this.scene();
      return s ? walk(s) : null;
    },
    pathOf(node) {
      const s = this.scene();
      const parts = [];
      for (let n = node; n && n !== s; n = n.parent) parts.unshift(n.name);
      return parts.join('/');
    },
    manager(name) {
      let c = this.cls(name);
      if (!c) { const m = this.mod(name); c = (m && m.default) || m || null; }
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
    // ---- the lobby's tile. Baccarat is NOT a mini game (LobbyGameUtils.isMiniGame, T589/LobbyConstants.ts:143-145): its tile loads the
    // scene R3997 (GameBundleConfig.ts, GameDefine.ts) through MiniGameNode's registered node (LobbyGameLaunchHandler.ts:211).
    openGame(id) {
      const tile = this.buttonWith('onClickIConGame', id);
      if (tile) return this.press(tile) ? 'tile pressed' : 'the tile cannot be pressed';
      const node = this.manager('MiniGameNode');
      if (node && typeof node.onClickBaseMiniGameNode === 'function') {
        node.onClickBaseMiniGameNode(id, null);
        return 'opened through MiniGameNode (no tile on screen)';
      }
      const lobby = this.cls('LobbyViewController');
      const lvc = lobby && lobby.Instance;
      if (lvc && typeof lvc.onClickIConGame === 'function') {
        lvc.onClickIConGame(null, id);
        return 'opened as a banner opens it (the lobby\'s own tile)';
      }
      return 'no tile';
    },

    // ---- the game itself. Every component of R3997L carries its script's own name (cc._RF.push in the built bundle), so the live
    // table is found by class: Director3997 on Canvas/R3997 and GameDirector3997 on its Game node.
    director() { return this.live('Director3997'); },
    game() { return this.live('GameDirector3997'); },
    store() { return this.live('DataStore3997'); },
    felt() { return this.live('CompoBet3997'); },
    chipHolder() { return this.live('BTChipHolder'); },
    // The five boxes of the felt by the id the SERVER gave them (BTCompoBet.setupGateRates: listBetBoxes[i].betId = i + 1), each with the
    // rate the frame sent printed under its name (BTBetItem.setRateValue → the `rate` label).
    boxes() {
      const compo = this.felt();
      if (!compo) return [];
      return (compo.listBetBoxes || []).filter((n) => n && n.isValid).map((n) => ({
        name: n.name,
        betId: n.betId === undefined ? null : Number(n.betId),
        seen: this.seen(n),
        rate: (() => { const c = n.getChildByName('rate'); return c ? String(c.getComponent(cc.Label).string) : null; })(),
        total: (() => { const c = n.getChildByName('totals'); return c ? String(c.getComponent(cc.Label).string) : null; })(),
        people: (() => { const c = n.getChildByName('player'); return c && c.active ? String(c.getComponent(cc.Label).string) : null; })(),
        mine: (() => { const c = n.getChildByName('betting'); return c && c.active ? String(c.getChildByName('betValue').getComponent(cc.Label).string) : null; })(),
        hit: Boolean(n.getComponent(cc.PolygonCollider)),
      }));
    },
    // What of the table is on the player's screen: the felt's five gates, the chips to bet with, and the button that opens the menu.
    onScreen() {
      const boxes = this.boxes();
      const chips = this.chipHolder();
      const menu = this.live('BTSettingButton');
      return {
        gates: boxes.filter((b) => b.seen).length,
        rated: boxes.filter((b) => b.rate && /\d/.test(b.rate)).length,
        chips: chips && chips.chipsArr ? chips.chipsArr.filter((c) => this.seen(c)).length : 0,
        menu: Boolean(menu) && this.seen(menu.btnSetting),
        waiting: this.all('Waiting3997').some((w) => w.isValid && this.seen(w.node)),
      };
    },
    // The table's own menu (BTSettingButton, the no-lobby bar): its button slides the bar in, whose buttons are the ways out of the table
    // (btnOutGame) and to its lists (btnHistory, btnTopWinner). Each press is a player's: a button that is not on screen is not pressed.
    openMenu() {
      const menu = this.live('BTSettingButton');
      if (!menu) return 'no menu';
      if (menu.isShowSetting) return 'open';
      const button = menu.btnSetting.getComponent(cc.Button) || menu.node.getComponent(cc.Button);
      return this.press(button) ? 'pressed' : 'the menu button cannot be pressed';
    },
    pressMenu(which) {
      const menu = this.live('BTSettingButton');
      const node = menu ? { leave: menu.btnOutGame, history: menu.btnHistory, top: menu.btnTopWinner }[which] : null;
      if (!node) return `no ${which} button`;
      if (!menu.isShowSetting || !menu.settingOutTouch.active) return 'the menu is not open yet';
      return this.press(node.getComponent(cc.Button)) ? 'pressed' : `the ${which} button cannot be pressed`;
    },
    // What the table shows now, read off the client's own scene and its data store.
    table() {
      const game = this.game();
      const store = this.store();
      const seats = this.live('PlayerControl3997');
      const cards = this.live('CompoCards3997');
      if (!game || !store) return null;
      const label = (node) => (node && node.isValid ? String(node.getComponent(cc.Label).string) : null);
      const score = (name) => {
        const holder = cards && cards.node ? cards.node.getChildByName(name) : null;
        const child = holder ? holder.getChildByName('score') : null;
        return child ? String(child.getComponent(cc.Label).string) : null;
      };
      return {
        // 3997 is AT the table when its director has answered the join: Director3997.setupGameData writes the table's id and calls
        // BTDirector.showGameNode (BTDirector.js:282-288), which turns the Game node on at full opacity. Its isSetUpGame is never
        // raised — BTDirector.js:55 sets it false and only Sicbo Dragon's own director (Director3998) ever sets it true.
        setUp: (() => { const d = this.director(); const g = d && d.Game; return Boolean(g && g.isValid && g.active && g.opacity === 255); })(),
        tableId: store.globalInfo ? store.globalInfo.tableId : null,
        me: store.globalData ? store.globalData.MY_PLAYER_EUI : null,
        wallet: typeof store.getCurrentWallet === 'function' ? store.getCurrentWallet() : null,
        matchId: label(game.matchID),
        totalBet: label(game.totalBet),
        minBet: label(game.minBet),
        maxBet: label(game.maxBet),
        // How many are watching, on the button that opens the list (the scene's extendPlayers, its own txt label).
        audience: (() => {
          const txt = (this.named('extendPlayers') || { getChildByName: () => null }).getChildByName('txt');
          return txt && this.seen(txt) ? String(txt.getComponent(cc.Label).string) : null;
        })(),
        audienceAt: (() => { const n = this.named('extendPlayers'); return n ? this.pathOf(n) : null; })(),
        seats: seats && seats.node ? seats.node.children.filter((c) => c.active && c.children.length > 0).length : 0,
        playerScore: score('playerScore'),
        bankerScore: score('bankerScore'),
        chips: (() => { const c = this.chipHolder(); return c && c.chipsArr ? c.chipsArr.map((x) => Number(x.chipValue)) : []; })(),
        road: (() => {
          const history = this.live('TableHistory3997');
          const content = history && history.content ? history.content : null;
          return content ? content.children.filter((c) => c.active).length : 0;
        })(),
        boxes: this.boxes(),
      };
    },
    // The chip the touch would choose (BTChipHolder.activeItem, what a tap on a chip calls).
    chooseChip(value) {
      const holder = this.chipHolder();
      const chips = (holder && holder.chipsArr) || [];
      const index = chips.findIndex((c) => Number(c.chipValue) === Number(value));
      if (index < 0) return `no chip of ${value} (${chips.map((c) => c.chipValue).join(',')})`;
      holder.activeItem(index);
      const chosen = holder.getCurrentChipNode();
      return chosen && Number(chosen.chipValue) === Number(value) ? 'chosen' : 'the holder kept another chip';
    },
    // One gate bet as the FELT bets it: a touch inside the gate's own polygon, which is the only way a player reaches it
    // (BTCompoBet._setTouchEvents → _getBetBoxByTouchLocation → _touchStart/_touchEnd → the director's callback). The touch is aimed at
    // the middle of the polygon and converted to screen as the component itself converts it back, so a box drawn off screen is not hit.
    bet(gate) {
      const compo = this.felt();
      if (!compo) return 'no felt';
      if (compo.isDisableAllBets) return 'the felt takes no bet now';
      const box = (compo.listBetBoxes || []).find((n) => Number(n.betId) === Number(gate));
      if (!box) return `no box for gate ${gate}`;
      if (!this.seen(box)) return `the box of gate ${gate} is not on screen`;
      const collider = box.getComponent(cc.PolygonCollider);
      if (!collider || !collider.world || !collider.world.points.length) return 'the box has no hit area yet';
      const points = collider.world.points;
      const middle = points.reduce((sum, p) => cc.v2(sum.x + p.x / points.length, sum.y + p.y / points.length), cc.v2(0, 0));
      const camera = compo.camera || cc.find('Canvas').getComponentInChildren(cc.Camera);
      const screen = camera.getWorldToScreenPoint(middle);
      const touch = new cc.Touch(screen.x, screen.y, 991);
      touch.setTouchInfo(991, screen.x, screen.y);
      const event = (type) => {
        const e = new cc.Event.EventTouch([touch], true);
        e.type = type;
        e.touch = touch;
        return e;
      };
      compo.node.emit(cc.Node.EventType.TOUCH_START, event(cc.Node.EventType.TOUCH_START));
      compo.node.emit(cc.Node.EventType.TOUCH_END, event(cc.Node.EventType.TOUCH_END));
      return 'touched';
    },
    // The chat box, opened the way a player opens it: the felt's own chat button. Its clickEvents call the director's openChat
    // (BTDirector.js:342-345), which fires SHOW_CHAT; ChatPopup3997.js:165 listens for it and ChatPopup3997.js:237-243 turns the
    // dialog's node on. 🔴 node.emit('click') does NOT run a cc.Button's clickEvents, so the box would never open.
    openChat() {
      const button = this.named('chatBtn');
      if (!button) return 'no chat button';
      if (!this.seen(button)) return 'the chat button is not on screen';
      return this.press(button.getComponent(cc.Button)) ? 'opened' : 'the chat button cannot be pressed';
    },
    chatShown() { const p = this.live('ChatPopup3997'); return Boolean(p && this.seen(p.node)); },
    closeChat() {
      const popup = this.all('ChatPopup3997').filter((c) => c && c.isValid).find((c) => this.seen(c.node)) || null;
      if (!popup) return 'closed';
      if (popup.btnHide) popup.btnHide.emit('click');
      if (typeof popup.hide === 'function') popup.hide();
      return 'closing';
    },
    // A line the player types and sends with the keyboard's return (ChatPopup3997._onEditReturn:423-426 → _sendChat).
    say(line) {
      const popup = this.live('ChatPopup3997');
      if (!popup || !popup.messInput) return 'no chat box';
      popup.messInput.string = line;
      popup._onEditReturn(popup.messInput);
      return 'said';
    },
    // The lines in the box. 🔴 ChatPopup3997._listChatItem holds forty NODES made up front and left inactive
    // (ChatPopup3997.js:205-212); a line turns one on and fills it (ChatItem3997.setChatItemContent:29-36), whose own two labels are
    // the nodes senderChat and chatContent.
    chat() {
      const popup = this.live('ChatPopup3997');
      const nodes = popup && popup._listChatItem ? popup._listChatItem.filter((n) => n && n.isValid && n.active) : [];
      const text = (item, name) => {
        const holder = item ? item[name] : null;
        const label = holder && holder.isValid && holder.active ? holder.getComponent(cc.Label) : null;
        return label ? String(label.string) : '';
      };
      return {
        shown: nodes.map((n) => {
          const item = n.getComponent('ChatItem3997');
          return `${text(item, 'senderChat')} ${text(item, 'chatContent')}`.trim().slice(0, 80);
        }),
      };
    },
    // The statistics the road bar's own button opens (TableHistory3997.js:18-31: btnStatistic → CAll_API_GET_STATISTIC with this game's
    // own path and table) and the player list the audience count opens (the frames' seats; no REST).
    openStatistics() {
      const button = this.named('BtnStatistic');
      if (!button) return 'no statistics button';
      if (!this.seen(button)) return 'the statistics button is not on screen';
      return this.press(button.getComponent(cc.Button)) ? 'opened' : 'the statistics button cannot be pressed';
    },
    openPlayers() {
      const button = this.named('extendPlayers');
      if (!button) return 'no audience count';
      if (!this.seen(button)) return 'the audience count is not on screen';
      return this.press(button.getComponent(cc.Button)) ? 'opened' : 'the audience count cannot be pressed';
    },
    popups() {
      const shown = (name) => {
        const all = this.all(name).filter((p) => p && p.isValid);
        const up = all.find((p) => this.seen(p.node)) || null;
        return { of: all.length, seen: Boolean(up), opacity: up ? up.node.opacity : null };
      };
      return {
        statistic: shown('Analytics3997'), users: shown('BTPopupListUser'),
        history: shown('PopupHistory3997'), top: shown('BTPopupTopWiner'),
      };
    },
    // What a list popup actually PRINTS, so a step cannot pass on an empty one. The three lists of this table keep them in three different places: BTPopupTopWiner under its own
    // content node, BTPopupListUser under viewList inside its scroll view (BTPopupListUser.js:16-17, 212), and PopupHistory3997 in two
    // fixed arrays of row nodes with no scrolling list at all (PopupHistory3997.js:14-21).
    listRows(name) {
      const popup = this.all(name).filter((p) => p && p.isValid).find((p) => this.seen(p.node)) || null;
      if (!popup) return null;
      const scroll = popup.scrollView && popup.scrollView.isValid ? popup.scrollView.getComponent(cc.ScrollView) : null;
      const holder = popup.content || popup.viewList || (scroll && scroll.content) || null;
      const rows = holder
        ? holder.children.filter((c) => c.active)
        : [...(popup.listItemLeft || []), ...(popup.listItemRight || [])].filter((c) => c && c.isValid && c.active);
      return rows.map((c) => c.getComponentsInChildren(cc.Label).filter((l) => this.seen(l.node)).map((l) => String(l.string)).join(' | ').slice(0, 120));
    },
    // The list asks for its next page when it is scrolled to the bottom: cc.ScrollView fires scroll-to-bottom and
    // BTPopupListUser.js:115-122 asks for currPage + 1. Emitting that event on the scroll view's own node is the same path.
    scrollPlayers() {
      const popup = this.all('BTPopupListUser').filter((p) => p && p.isValid).find((p) => this.seen(p.node)) || null;
      if (!popup) return 'no player list';
      if (!popup.scrollView || !popup.scrollView.isValid) return 'no scroll view';
      popup.scrollView.emit('scroll-to-bottom');
      return 'scrolled';
    },
    closeList(name) {
      const popup = this.all(name).filter((p) => p && p.isValid).find((p) => this.seen(p.node)) || null;
      if (!popup) return 'closed';
      this.pressHandler('hide', undefined, popup.node);
      if (popup.btnHide) popup.btnHide.emit('click');
      if (typeof popup.hide === 'function') popup.hide();
      return 'closing';
    },
  };
  window.__bac = h;
  const warn = (hook, payload) => { try { window[hook](payload); } catch (e) { /* the page is closing */ } };
  document.addEventListener('securitypolicyviolation', (e) => warn('__bacCsp', { directive: e.effectiveDirective, blocked: String(e.blockedURI).slice(0, 200) }));
  const fail = (window.cc && cc._throw) || null;
  if (fail) cc._throw = function (error) { warn('__bacThrown', String(error && error.stack ? error.stack : error).slice(0, 400)); return fail.apply(this, arguments); };
}

// ------------------------------------------------------------------------------------------------ the recorder
class StepFailed extends Error {}
const rec = {
  startedAt: Date.now(), steps: [], cc30: [], decodeErrors: [], csp: [], pageErrors: [], thrown: [],
  foreign: [], httpErrors: [], rest: [], sockets: [],
  now() { return Date.now() - this.startedAt; },
  step(name, ok, detail) {
    this.steps.push({ name, ok, atMs: this.now(), detail: detail ?? null });
    console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
    if (!ok) throw new StepFailed(name);
  },
};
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
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), path: url.pathname, status: response.status() });
    if (url.pathname.startsWith('/api/') || CC30_REST.includes(url.pathname)) {
      const entry = { atMs: rec.now(), path: url.pathname, query: url.search.slice(0, 160), http: response.status() };
      rec.rest.push(entry);
      if (CC30_REST.includes(url.pathname)) {
        response.text().then((text) => { entry.body = text.slice(0, 4_000); }, () => { entry.body = null; });
      }
    }
  });
  context.on('weberror', (e) => {
    const stack = String(e.error().stack ?? `${e.error().name}: ${e.error().message}`);
    rec.pageErrors.push({ atMs: rec.now(), text: stack.split('\n').slice(0, 3).join(' | ').slice(0, 400), where: stack.split('\n').filter((l) => /^\s+at /.test(l)).slice(0, 4).join(' | ').slice(0, 600) });
  });
  await context.exposeBinding('__bacThrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__bacCsp', (_, v) => rec.csp.push({ atMs: rec.now(), ...v }));
  await context.addInitScript(installHelpers);
  page.on('websocket', (ws) => {
    const url = new URL(ws.url());
    rec.sockets.push({ atMs: rec.now(), path: url.pathname, host: url.host });
    if (url.pathname !== '/socket.io/') return;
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
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}
const cc30 = (direction, ev, from = 0) => rec.cc30.filter((m, i) => i >= from && m.direction === direction && m.ev === ev);
// A frame of a channel, as the gateway reads it: state-updated on "private" carries the player's under the service id, on "presence" the
// table's under the table id, each nested once more under "data" (contract §3).
const frames = (channel, key, from = 0) => rec.cc30
  .filter((m, i) => i >= from && m.direction === 'in' && m.ev === STATE_UPDATED && m.ch === channel && m.data && m.data[key] && m.data[key].data)
  .map((m) => m.data[key].data);
const tableFrames = (from = 0) => frames('presence', TABLE, from);
const playerFrames = (from = 0) => frames('private', SERVICE, from);
// The phase a frame carries: cs is "phase:st:nt" (contract §7).
const phaseOf = (frame) => Number(String(frame?.cs ?? '').split(':')[0]);
const lastTable = () => { const all = tableFrames(); return all.length ? all[all.length - 1] : null; };
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const table = (page) => ev(page, () => window.__bac.table());
// A button of the table's menu, as a player reaches it: the menu opened, then the button once the bar has slid in.
async function fromMenu(page, which) {
  const opened = await until(async () => { const r = await ev(page, () => window.__bac.openMenu()); return r === 'pressed' || r === 'open' ? r : null; }, 20_000, 500);
  if (!opened) return 'the menu does not open';
  await shot(page, `menu-${which}`);
  return (await until(async () => ((await ev(page, (w) => window.__bac.pressMenu(w), which)) === 'pressed' ? 'pressed' : null), 10_000, 250))
    ?? await ev(page, (w) => window.__bac.pressMenu(w), which);
}
// The table as the tile brings it: on the wire, in the client's hands, and on the screen.
async function throughTheTile(page) {
  const from = rec.cc30.length;
  const opened = await ev(page, (id) => window.__bac.openGame(id), TILE);
  const joined = await until(() => cc30('in', JOIN_GAME_RESULT, from)[0], 150_000);
  const seated = await until(async () => { const t = await table(page).catch(() => null); return t?.setUp && t.tableId ? t : null; }, 90_000);
  // The layer fades in behind the scene's own curtain; what counts is that it ends up in front of the player.
  const screen = await until(async () => {
    const s = await ev(page, () => window.__bac.onScreen()).catch(() => null);
    return s && s.gates === 5 && s.rated === 5 && s.chips >= 1 && s.menu && !s.waiting ? s : null;
  }, 40_000, 500) ?? await ev(page, () => window.__bac.onScreen()).catch(() => null);
  return { opened, body: joined?.data ?? null, seated, screen, joins: rec.cc30.slice(from).filter((m) => m.direction === 'out' && TABLE_JOINS.includes(m.ev)).length };
}
const isOnScreen = (screen) => screen?.gates === 5 && screen.rated === 5 && screen.chips >= 1 && screen.menu === true;
const shot = (page, name) => page.screenshot({ path: path.join(cfg.artifacts, `baccarat-${cfg.portal}-${name}.png`) }).catch(() => {});

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page) {
  await page.goto(cfg.base);
  let lastPress = 0;
  const presses = [];
  const popup = await until(async () => {
    const s = await ev(page, () => (window.__bac ? { ...window.__bac.state(), token: window.__bac.captchaToken() } : null)).catch(() => null);
    if (s?.loginSeen && s.token) return s;
    if (s && Date.now() - lastPress > 5_000) {
      const tried = await ev(page, () => window.__bac.pressLogin()).catch(() => null);
      if (tried?.pressed) { presses.push({ auth: tried.auth }); lastPress = Date.now(); }
    }
    return null;
  }, 150_000, 250);
  rec.step('boot: the login popup with a captcha', Boolean(popup), { presses });
  await page.waitForTimeout(1_200);
  const token = await ev(page, () => window.__bac.captchaToken());
  const pressed = await ev(page, ([u, p, c]) => window.__bac.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  const before = gold();
  const lobby = await until(async () => {
    const s = await ev(page, () => window.__bac.state()).catch(() => null);
    return s?.loggedIn && s.labels.some((l) => digits(l) === before) ? s : null;
  }, 60_000);
  rec.step('logged in: the lobby, its label the ledger\'s balance', pressed === 'pressed' && Boolean(lobby), { labels: lobby?.labels ?? null, ledger: before });
  const closed = await until(() => ev(page, () => window.__bac.pressAt('Canvas/MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
  console.log(`NOTE the phishing warning ${closed ? 'closed' : 'did not show'}`);
  await page.waitForTimeout(1_000);
  return before;
}

// The next round that OPENS for bets, so the whole betting window is this run's: a round already taking bets may close before the set
// result is read.
async function nextBetting() {
  const before = await until(() => { const t = lastTable(); return t && phaseOf(t) === PHASE.betting ? t : null; }, 150_000, 250);
  if (!before) return null;
  return until(() => { const t = lastTable(); return t && phaseOf(t) === PHASE.betting && t.gn !== before.gn ? t : null; }, 150_000, 250);
}

// One round played whole: an operator's set result for it, a chip chosen and the gate touched, then the settlement.
async function playRound(page, what, due, label) {
  const opened = await nextBetting();
  if (!opened) return { label, betting: null };
  const gn = number(opened.gn);
  const set = setResult(what);
  const from = rec.cc30.length;
  const ledgerBefore = gold();
  const chip = await ev(page, (v) => window.__bac.chooseChip(v), STAKE);
  const sent = await ev(page, (g) => window.__bac.bet(g), BANKER_WIRE);
  const request = await until(() => cc30('out', BET_REQUEST, from)[0], 20_000);
  // The frames tell the stake back in HUNDREDTHS (contract §9: pbds is 100 x the coins), the request in whole coins.
  const told = await until(() => playerFrames(from).find((f) => number(f.gn) === gn && typeof f.pbds === 'string' && f.pbds.includes(`${BANKER_WIRE}:`)), 20_000);
  const inTheBooks = await until(() => (staked(gn, BANKER_FAMILY) === STAKE ? true : null), 25_000);
  const onTheTable = await until(() => tableFrames(from).find((f) => number(f.gn) === gn && typeof f.tbds === 'string' && f.tbds.includes(`${BANKER_WIRE}:`)), 25_000);
  const settled = await until(() => (roundOf(gn)?.status === 3 ? roundOf(gn) : null), 180_000, 500);
  const finish = await until(() => playerFrames(from).find((f) => number(f.gn) === gn && Number(phaseOf(f)) === PHASE.finish && f.cif), 40_000);
  const shown = await table(page).catch(() => null);
  return {
    label, gn, set, chip, sent, request: request?.data ?? null, applied: appliedTo(gn),
    pbds: told?.pbds ?? null, tbds: onTheTable?.tbds ?? null, inTheBooks: Boolean(inTheBooks),
    round: settled,
    finish: finish ? { cif: finish.cif, gwrs: finish.gwrs ?? null, brs: finish.brs ?? null, wam: finish.wam ?? null, ttbam: finish.ttbam ?? null } : null,
    shown: shown ? { playerScore: shown.playerScore, bankerScore: shown.bankerScore, matchId: shown.matchId } : null,
    ledgerBefore, ledgerAfter: gold(), due,
  };
}

// The coup the frame carries, as the client reads it (contract §8.1): "<cards>:<first>:<final>:<pair>,<cards>:…".
function coupOf(cif) {
  const halves = String(cif ?? '').split(',');
  if (halves.length !== 2) return null;
  const half = (text) => {
    const parts = text.split(':');
    if (parts.length !== 4) return null;
    return { cards: parts[0].split(';').map(Number), first: Number(parts[1]), final: Number(parts[2]), pair: parts[3] === '1' };
  };
  const player = half(halves[0]);
  const banker = half(halves[1]);
  return player && banker ? { player, banker } : null;
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-baccarat', '--note', 'genb-baccarat-flow']);
  rec.step('2420\'s switch opened on this run\'s database', switched.length > 0, { switched: switched.slice(0, 200) });

  const browser = await chromium.launch({
    args: [
      '--autoplay-policy=no-user-gesture-required', '--use-gl=swiftshader', '--enable-unsafe-swiftshader', '--ignore-certificate-errors',
      ...(cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`]),
    ],
  });
  try {
    const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true, baseURL: cfg.base });
    const page = await context.newPage();
    // This machine runs three of these lanes at once: the first paint of a bundle-heavy client under that load takes well past
    // Playwright's own 30 s.
    context.setDefaultNavigationTimeout(180_000);
    rec.page = page;
    await attach(context, page);
    const startedWith = await logIn(page);

    // 2-3. The tile: the scene, at its table.
    const entered = await throughTheTile(page);
    const { body, seated } = entered;
    await shot(page, 'table');
    const joinTable = body?.[TABLE] ?? null;
    rec.step(`the tile ${TILE}: the scene R3997, and ${JOIN_GAME} answered with the table — five ceilings, five gate rates, the chip ladder the server sends — and the player's own wallet`,
      body?.extendData?.tableId === TABLE && joinTable?.tableId === TABLE && body[SERVICE] === undefined
      && String(joinTable.mxa).split(',').length === 5
      && String(joinTable.gr).split(',').length === 5
      && typeof joinTable.rob === 'string' && joinTable.rob.split(',').length >= 1
      && typeof joinTable.ps === 'string'
      && body[playerId]?.pi !== undefined
      && Boolean(seated) && seated.tableId === TABLE && seated.chips.includes(STAKE)
      && gold() === startedWith,
      {
        opened: entered.opened, tableId: body?.extendData?.tableId ?? null, rob: joinTable?.rob ?? null, gr: joinTable?.gr ?? null,
        mxa: joinTable?.mxa ?? null, cs: joinTable?.cs ?? null, pi: body?.[playerId]?.pi ?? null,
        chips: seated?.chips ?? null, wallet: seated?.wallet ?? null, ledger: gold(),
      });

    // The five gates, by the id the SERVER gave them, each printing the rate the frame sent (contract §7.1: gr is by POSITION).
    const rates = String(joinTable.gr).split(',');
    const named = (seated?.boxes ?? []).every((box) => WIRE_GATES[box.betId] === box.name);
    const printed = (seated?.boxes ?? []).every((box) => box.rate === rates[box.betId - 1].replace(':', ' : '));
    rec.step('the player SEES it: the five gates in the client\'s own order, each printing the rate the frame sent, the chips and the menu button on screen, and the client asked for no other join',
      isOnScreen(entered.screen) && entered.joins === 0 && named && printed,
      { screen: entered.screen, tableJoins: entered.joins, boxes: seated?.boxes ?? null, gr: joinTable.gr });

    // 4. The crowd at the table (the virtual table: display only, no row and no money of theirs in the books).
    const crowded = await until(async () => {
      const frame = lastTable();
      const t = await table(page);
      const seats = String(frame?.ps ?? '').split(',').filter(Boolean).length;
      return frame && seats >= 2 && Number(frame.cps) >= 2 && String(frame.tbds ?? '').length > 0 && t && t.seats >= 1
        ? { seats, cps: Number(frame.cps), tbds: String(frame.tbds), shownSeats: t.seats, audience: t.audience, audienceAt: t.audienceAt } : null;
    }, 180_000, 500);
    await shot(page, 'crowd');
    rec.step('the table is crowded: guests in its seats, the audience counted on screen, their chips on its gates',
      Boolean(crowded) && crowded.seats >= 2 && crowded.cps >= crowded.seats && crowded.shownSeats >= 1 && digits(crowded.audience) >= 1,
      crowded);

    // 5-6. A round the operator set to a Banker win: Cái comes back at 1.95, and the cards are the books' own.
    const won = await playRound(page, WON, WON_RETURN, 'Cái wins');
    await shot(page, 'won');
    rec.step(`a round set to ${WON.name}: ${STAKE} on Cái through the client's own felt, the books holding it under the family's gate ${BANKER_FAMILY}, and the settlement paying 1.95 x it`,
      won.chip === 'chosen' && won.sent === 'touched'
      // The gate goes out under the WIRE's id and the stake in whole coins (contract §6.2: one request is a snapshot of every gate).
      && Number(won.request?.bettingDetails?.[0]?.type) === BANKER_WIRE && won.request.bettingDetails[0].betAmount === STAKE
      && String(won.request.gn).startsWith('#')
      && won.pbds === `${BANKER_WIRE}:${STAKE / 100}` && won.inTheBooks
      && won.round?.stake === STAKE && won.round?.returned === WON_RETURN
      && won.applied?.status === 2 && won.applied.winner === WON.winner
      && String(won.finish?.gwrs ?? '').split(',').includes(String(BANKER_WIRE))
      && won.finish?.wam === WON_RETURN && won.finish?.ttbam === STAKE
      && won.ledgerAfter === won.ledgerBefore - STAKE + WON_RETURN,
      won);

    const coup = coupOf(won.finish?.cif);
    rec.step('the cards: the coup the frame carries is the one the books hold, card for card, and the client prints both scores',
      Boolean(coup) && coup.player.cards.join(';') === won.round.player.join(';')
      && coup.banker.cards.join(';') === won.round.banker.join(';')
      && coup.banker.final > coup.player.final
      && won.shown?.playerScore === String(coup.player.final) && won.shown?.bankerScore === String(coup.banker.final),
      { cif: won.finish?.cif ?? null, coup, books: { player: won.round.player, banker: won.round.banker }, shown: won.shown });

    // 7. A round the operator set to a Player win: the same bet comes back with nothing.
    const lost = await playRound(page, LOST, 0, 'Cái loses');
    await shot(page, 'lost');
    rec.step(`a round set to ${LOST.name}: the same ${STAKE} on Cái comes back with nothing, and the ledger agrees`,
      lost.sent === 'touched' && lost.round?.stake === STAKE && lost.round?.returned === 0
      && lost.applied?.status === 2 && lost.applied.winner === LOST.winner
      && String(lost.finish?.gwrs ?? '').split(',').includes('2')
      // Nothing came back, so the finish frame says so in as many words: brs is the EMPTY gate list and wam is 0 — both are written
      // on every settled round, whoever won (BaccaratClassicFrames.cs:397-408, the `wins` block).
      && lost.finish?.brs === '' && lost.finish?.wam === 0
      && lost.ledgerAfter === lost.ledgerBefore - STAKE,
      lost);

    // 8. The chat: the guests' lines and one of the player's own.
    const fromChat = rec.cc30.length;
    const chatOpened = await ev(page, () => window.__bac.openChat());
    await until(() => ev(page, () => window.__bac.chatShown()), 15_000, 250);
    await page.waitForTimeout(1_000);
    const line = `bacarat ${Math.floor(Math.random() * 1e6)}`;
    const written = () => cc30('out', CHAT_MESSAGE, fromChat).length > 0;
    let said = null;
    for (let go = 0; go < 4 && !written(); go++) {
      said = await ev(page, (l) => window.__bac.say(l), line);
      await until(written, 4_000, 200);
    }
    const mine = await until(() => cc30('in', CHAT_MESSAGE, fromChat).find((m) => String(JSON.stringify(m.data ?? '')).includes(line)), 30_000);
    const guests = await until(() => {
      const heard = cc30('in', CHAT_MESSAGE, fromChat).filter((m) => !String(JSON.stringify(m.data ?? '')).includes(line));
      return heard.length ? heard : null;
    }, 180_000, 1_000);
    const box = await ev(page, () => window.__bac.chat());
    await shot(page, 'chat');
    rec.step('the guests talk at the table and the client\'s own box holds the lines, the player\'s own among them',
      chatOpened === 'opened' && said === 'said' && Boolean(mine) && (guests?.length ?? 0) >= 1
      && box.shown.some((l) => l.includes(line)) && box.shown.length >= 2,
      { chatOpened, said, guests: guests?.length ?? 0, shown: box.shown.slice(0, 4) });

    // 9. The popups at the table: the statistics and the player list. The chat box goes first — it covers the right of the board.
    const chatClosed = await until(async () => ((await ev(page, () => window.__bac.closeChat())) === 'closed' ? 'closed' : null), 15_000, 500);
    const restBefore = rec.rest.length;
    const statistics = await ev(page, () => window.__bac.openStatistics());
    const statistic = await until(() => answered(STATISTIC, restBefore), 30_000);
    await page.waitForTimeout(1_500);
    const shownStatistic = await ev(page, () => window.__bac.popups());
    await shot(page, 'statistics');
    const statisticData = bodyOf(statistic);
    rec.step('the road bar\'s statistics: getStatisticBaccarat answered 200 with this table\'s rounds and the five gates\' shares, and the panel on screen',
      statistics === 'opened' && statistic?.http === 200
      && Array.isArray(statisticData?.results) && statisticData.results.length >= 2
      && Array.isArray(statisticData?.statistics) && statisticData.statistics.length === 5
      && statisticData.results.every((r) => [1, 2, 3, 4, 5, 6].includes(Number(r.rs)))
      && shownStatistic.statistic.seen === true,
      {
        statistics, http: statistic?.http ?? null, rounds: statisticData?.results?.length ?? null,
        shares: statisticData?.statistics ?? null, shown: shownStatistic.statistic,
      });

    await until(async () => ((await ev(page, () => window.__bac.closeList('Analytics3997'))) === 'closed' ? 'closed' : null), 15_000, 500);
    const players = await ev(page, () => window.__bac.openPlayers());
    await page.waitForTimeout(1_500);
    const shownPlayers = await ev(page, () => window.__bac.popups());
    const playerRows = await ev(page, () => window.__bac.listRows('BTPopupListUser'));
    const tablePlayers = answered(TABLE_PLAYERS, restBefore);
    await shot(page, 'players');
    const tablePlayerData = bodyOf(tablePlayers);
    // `players` is one comma list of "id:name:avatar:hundredths:" rows, not an array (contract §10.4).
    const seatsIn = (data) => String(data?.players ?? '').split(',').filter(Boolean);
    rec.step('the audience count opens the player list: getTablePlayers answered 200 with the table\'s own people, and the rows printed',
      players === 'opened' && shownPlayers.users.seen === true && tablePlayers?.http === 200
      && Number(tablePlayerData?.currPage) === 1 && Number(tablePlayerData?.totalPage) >= 2
      && seatsIn(tablePlayerData).length === PLAYERS_PAGE
      && seatsIn(tablePlayerData).every((row) => row.split(':').length >= 4 && row.split(':')[1].length > 0)
      && (playerRows?.length ?? 0) >= 1 && playerRows.some((row) => row.trim().length > 0),
      {
        players, shown: shownPlayers.users, rows: playerRows?.slice(0, 4) ?? null,
        http: tablePlayers?.http ?? null, currPage: tablePlayerData?.currPage ?? null,
        totalPage: tablePlayerData?.totalPage ?? null, seats: seatsIn(tablePlayerData).length,
      });

    // The page after it, asked for the way a finger asks: scrolled to the bottom of the list.
    const beforeScroll = rec.rest.length;
    const scrolled = await ev(page, () => window.__bac.scrollPlayers());
    const nextPage = await until(() => answered(TABLE_PLAYERS, beforeScroll), 30_000);
    await page.waitForTimeout(2_000);
    const grownRows = await ev(page, () => window.__bac.listRows('BTPopupListUser'));
    await shot(page, 'players-page2');
    const nextPageData = bodyOf(nextPage);
    // How many the second page holds: a whole page when a third follows it, and what is left over when it is the last
    // one (the table's people are the run's guests, who come and go, so the count is not the same twice).
    const lastPage = Number(tablePlayerData?.totalPage) === 2;
    const nextSeats = seatsIn(nextPageData).length;
    rec.step('scrolled to the bottom, the list asks for the page after it and prints what comes back',
      scrolled === 'scrolled' && nextPage?.http === 200
      && Number(nextPageData?.currPage) === 2
      && (lastPage ? nextSeats >= 1 && nextSeats <= PLAYERS_PAGE : nextSeats === PLAYERS_PAGE)
      // Nobody of the first page comes again: the pages are cut, not re-read from the top.
      && seatsIn(nextPageData).every((row) => !seatsIn(tablePlayerData).includes(row))
      && (grownRows?.length ?? 0) > (playerRows?.length ?? 0),
      {
        scrolled, http: nextPage?.http ?? null, currPage: nextPageData?.currPage ?? null,
        seats: nextSeats, lastPage, rowsBefore: playerRows?.length ?? null, rowsAfter: grownRows?.length ?? null,
        newRows: grownRows?.slice(-2) ?? null,
      });

    await until(async () => ((await ev(page, () => window.__bac.closeList('BTPopupListUser'))) === 'closed' ? 'closed' : null), 15_000, 500);

    // The lists the table's menu opens: this player's rounds, then the day's top winners — each read while it is the one up.
    const history = await fromMenu(page, 'history');
    const userHistory = await until(() => answered(USER_HISTORY, restBefore), 30_000);
    await page.waitForTimeout(1_500);
    const afterHistory = await ev(page, () => window.__bac.popups());
    const historyRows = await ev(page, () => window.__bac.listRows('PopupHistory3997'));
    await shot(page, 'history');
    const historyData = bodyOf(userHistory);
    const firstRound = historyData?.resultList?.[0] ?? null;
    rec.step('the menu\'s history: getUserHistory answered 200 with this player\'s own round, its gates named as this client reads them, and the rows printed',
      history === 'pressed' && userHistory?.http === 200
      // gameNum comes as the client prints it, "#4" (contract §10.1), not as a bare number.
      && number(firstRound?.gameNum) > 0 && String(firstRound?.gameNum ?? '').startsWith('#')
      && Array.isArray(firstRound?.items) && firstRound.items.length >= 1
      && firstRound.items.every((i) => ['PLAYER', 'BANKER', 'TIE', 'PLAYER_PAIR', 'BANKER_PAIR'].includes(String(i.code)))
      && Array.isArray(firstRound?.result) && firstRound.result.length === 1
      && afterHistory.history.seen === true && (historyRows?.length ?? 0) >= 1,
      {
        history, http: userHistory?.http ?? null, gameNum: firstRound?.gameNum ?? null, items: firstRound?.items ?? null,
        result: firstRound?.result ?? null, rows: historyRows?.slice(0, 3) ?? null, shown: afterHistory.history,
      });

    await until(async () => ((await ev(page, () => window.__bac.closeList('PopupHistory3997'))) === 'closed' ? 'closed' : null), 15_000, 500);
    const top = await fromMenu(page, 'top');
    const topWinners = await until(() => answered(TOP_WINNERS, restBefore), 30_000);
    await page.waitForTimeout(1_500);
    const afterTop = await ev(page, () => window.__bac.popups());
    const topRows = await ev(page, () => window.__bac.listRows('BTPopupTopWiner'));
    await shot(page, 'top');
    const topData = bodyOf(topWinners);
    rec.step('the menu\'s top winners: getTopWinnersInfo answered 200 with the day\'s list, and the rows printed',
      top === 'pressed' && topWinners?.http === 200
      && Array.isArray(topData?.winners ?? topData?.topWinners) && (topData.winners ?? topData.topWinners).length >= 1
      && afterTop.top.seen === true && (topRows?.length ?? 0) >= 1,
      { top, http: topWinners?.http ?? null, winners: (topData?.winners ?? topData?.topWinners)?.length ?? null, rows: topRows?.slice(0, 3) ?? null, shown: afterTop.top });

    await until(async () => ((await ev(page, () => window.__bac.closeList('BTPopupTopWiner'))) === 'closed' ? 'closed' : null), 15_000, 500);

    // 10. Out by the menu's leave button, mid-betting with no bet of this player's in the running round.
    await nextBetting();
    const fromBack = rec.cc30.length;
    const left = await fromMenu(page, 'leave');
    const leftResult = await until(() => cc30('in', LEAVE_GAME_RESULT, fromBack)[0], 30_000);
    const lobbyAgain = await until(async () => {
      const s = await ev(page, () => window.__bac.state()).catch(() => null);
      return s?.lobby && s.labels.some((l) => digits(l) === gold()) ? s : null;
    }, 90_000, 500);
    await shot(page, 'lobby');
    rec.step(`out by the menu's leave button: ${LEAVE_REQUEST} answered ${LEAVE_GAME_RESULT}, and the portal's lobby live with the ledger's balance`,
      left === 'pressed' && leftResult?.data?.serviceId === SERVICE && Boolean(lobbyAgain),
      { left, leftResult: leftResult?.data ?? null, labels: lobbyAgain?.labels ?? null, ledger: gold() });

    // Back in by the tile: the join carries the snapshot of the running round and the road behind it.
    const back = await throughTheTile(page);
    const running = back.body?.[TABLE] ?? null;
    await shot(page, 'table-again');
    const road = await until(async () => { const t = await table(page); return t && t.road >= 2 ? t : null; }, 30_000);
    const again = await nextBetting();
    const fromBet = rec.cc30.length;
    const chipAgain = await ev(page, (v) => window.__bac.chooseChip(v), STAKE);
    const betAgain = await ev(page, (g) => window.__bac.bet(g), BANKER_WIRE);
    const gnAgain = number(again?.gn);
    const heldAgain = await until(() => (staked(gnAgain, BANKER_FAMILY) === STAKE ? true : null), 25_000);
    const snapshot = await until(() => playerFrames(fromBet).find((f) => number(f.gn) === gnAgain && typeof f.pbds === 'string' && f.pbds.includes(`${BANKER_WIRE}:`)), 25_000);
    await shot(page, 'again');
    rec.step('back in by the tile, mid-round: the table on screen again, its snapshot the running round with the road behind it (rh, drawn on the bar), and the stake the player then lays stands in it',
      isOnScreen(back.screen) && back.joins === 0 && typeof running?.gn === 'string' && running.gn.startsWith('#') && running.cs !== undefined
      && String(running.mxa).split(',').length === 5
      && typeof running.rh === 'string' && /^[2-4](,[2-4])*$/.test(running.rh) && running.rh.split(',').length >= 2
      && Boolean(road)
      && Boolean(again) && chipAgain === 'chosen' && betAgain === 'touched' && Boolean(heldAgain) && Boolean(snapshot)
      && snapshot.pbds === `${BANKER_WIRE}:${STAKE / 100}`,
      {
        opened: back.opened, screen: back.screen,
        running: running ? { gn: running.gn, cs: running.cs, rh: running.rh, ceilings: String(running.mxa).split(',').length } : null,
        road: road?.road ?? null, gn: gnAgain, pbds: snapshot?.pbds ?? null,
      });

    // That round settles too, so the whole run's money is the books' own.
    const lastRound = await until(() => (roundOf(gnAgain)?.status === 3 ? roundOf(gnAgain) : null), 180_000, 500);
    rec.step('the round bet in on coming back settles as well', Boolean(lastRound), lastRound);

    // 11. The money.
    const { stake, returned } = books();
    const pending = pendingResults();
    rec.step('the money: every Baccarat transaction sums to zero, the books\' settled rounds of this player = the ledger, and no set result is left over',
      unbalanced() === 0 && pending === 0 && gold() === startedWith - stake + returned,
      { unbalanced: unbalanced(), pendingResults: pending, startedWith, stake, returned, ledger: gold() });
  } finally {
    await browser.close();
  }
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `baccarat-${cfg.portal}-failed.png`) }).catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
}
const sockets = [...new Set(rec.sockets.map((s) => s.host))];
const uncaught = [...rec.pageErrors, ...rec.thrown];
const checks = [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  ['no uncaught error', uncaught.length === 0, uncaught.slice(0, 5)],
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
const { page: _page, cc30: messages, ...recorded } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-baccarat-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, clientCommit: cfg.clientCommit, ...recorded, cc30: messages,
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-baccarat-flow`);
process.exit(ok ? 0 : 1);
