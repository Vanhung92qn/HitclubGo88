#!/usr/bin/env node
// Sicbo Dragon (the lobby's tile ktrng_3998, the game 2407 in the books; docs/cong/go88/HOP-DONG-SICBO-DRAGON.md) through a gen B portal's
// client: the released web build, on the site e2e/genb-local.mjs makes (phase sicbodragon-flow), in a phone's Chromium, driven through the
// client's own components. The first CROWDED Ktek table game of this repository — one table, seats, guests, chat — so this phase is what
// proves the long-key cc30 door, the five phases, the commitment and the money of 3998 against a real browser.
// 🔴 This client has no table lobby (gameState3998.js:1026-1029 isLobbyMode is false, its room view is drawn at opacity 0): the tile IS the
// table and leaving it is the portal's lobby. What a player needs is therefore demanded ON SCREEN here (`seen` walks every parent), and the
// way out is the table's own menu button — a run that called the components instead passed while a player saw an empty red background.
//   1. 2407's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer
//      read from the test database); the lobby's balance = the ledger's
//   2. the tile ktrng_3998 opens the SCENE R3998 (not a mini game over the lobby); the cc30 socket on the site (socket.io 2,
//      /socket.io/), client-join-game-request answered with the TABLE: its frame (52 ceilings, the chip ladder the SERVER sends, the
//      round's md5) beside the player's own frame carrying the wallet the ledger holds
//   3. the board, the chips and the menu button are on the player's screen, and the client asked for no other join
//   4. the table is crowded: guests in the seats, the audience counted, their chips on the gates (the virtual table, display-only)
//   5. a round an operator set to 6-5-4 (Tài): 10,000 on Tài through the client's own gate — the request naming the player's TOTAL on the
//      gate in whole coins, the frames telling it back in hundredths —, the books holding the bet, and the settlement paying 2 × 10,000
//   6. the commitment opens with that round: keyR in brackets, and md5(keyR + key) is the md5 the table carried before it
//   7. a round an operator set to 1-2-3 (Xỉu): the same 10,000 on Tài comes back with nothing, and the ledger agrees
//   8. the guests chat and the client's own box holds the lines; a line of the player's own goes out and comes back
//   9. the popups: the statistics (getLastResult), the player list (getTablePlayers), and from the table's menu the rounds' history
//      (getUserHistory) and the day's top winners (getTopWinnersInfo)
//  10. out by the menu's leave button, answered client-leave-game-result: the portal's lobby, live; then the tile again, mid-round: the
//      table on screen, its snapshot carrying the running round, the result before it (the tail of rh, which the panel beside the board
//      prints) and the stake the player then lays
//  11. the money: the books' settled rounds of this player = the ledger, and every Sicbo transaction sums to zero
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
  console.error('genb-sicbodragon-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=sicbodragon-flow)');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
// The browser maps the site's NAME to the address the run serves it on (genb-local.mjs: the door is https behind the portal's Caddy).
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';

const GAME = 2407;
const TILE = 'ktrng_3998';
const SERVICE = '3998';
// The one public table of this version (SicboDragonWire.TableId(1), contract §2 L-D1).
const TABLE = SERVICE + 'T000001';
const STAKE = 10_000;
// Tài, gate 3 of the family's 52 (Games.Sicbo/Gate.cs; the client's own name for it, Config3998.js:186-189 MAP_GATE_NAME).
const TAI = 3;
// The client's keyS, in neither half of the commitment (Commitment.Separator).
const SEPARATOR = '|';
// What the operator sets each round to: 6-5-4 totals 15 and is no triple, so Tài pays 1:2 (Paytable.ReturnMultiple); 1-2-3 totals 6, so
// Tài comes back with nothing.
const WON_DICE = [6, 5, 4];
const LOST_DICE = [1, 2, 3];
// The wire's own names (contract §3): the long-key Ktek dialect.
const JOIN_GAME = 'client-join-game-request';
const BET_REQUEST = 'client-betting-request';
const LEAVE_REQUEST = 'client-leave-table-request';
const JOIN_GAME_RESULT = 'client-join-game-result';
const LEAVE_GAME_RESULT = 'client-leave-game-result';
// The room view's two joins: a client without a table lobby never sends either.
const TABLE_JOINS = ['client-join-table-with-id-request', 'client-quick-join-table-request'];
const STATE_UPDATED = 'state-updated';
const CHAT_MESSAGE = 'chat-message';
// The phases the frames carry (contract §3.2; Director3998.js:388-410).
const PHASE = { start: 0, betting: 1, locked: 2, result: 3, finish: 4 };
// This game's REST routes as the BROWSER asks them: API_URL is "" in the release's app-config.json, so serviceRest.postWithHeader
// (T256/serviceRest.js:268-288) builds them relative to the page, and the door rewrites them to /cc30{uri} for the game host
// (deploy/portal/Caddyfile @genbKtekRest, Cc30Rest.Prefix). Watching for the /cc30 spelling here watches for a request no browser
// makes — the run of 2026-12-27 saw none of the five while the host served them all.
const LAST_RESULT = '/history/getLastResult';
const USER_HISTORY = '/history/getUserHistory';
const UPDATE_SETTINGS = '/history/update-settings';
const TOP_WINNERS = `/action/${SERVICE}/getTopWinnersInfo`;
const TABLE_PLAYERS = `/action/${SERVICE}/getTablePlayers`;
const CC30_REST = [LAST_RESULT, USER_HISTORY, UPDATE_SETTINGS, TOP_WINNERS, TABLE_PLAYERS];
// 🔴 SD1 — a known defect of the 3998 bundle itself, excused by its EXACT signature alone; every other uncaught error still fails, on
// either portal. T408/SwitchDynamicAsset3998.js:switchUIMode reads `this.node.getComponent(cc.Sprite).spriteFrame.name` with no guard, so
// every node of that component whose sprite has no frame yet throws in its own start(); the UI mode simply does not reach that node, and
// the scene goes on — pictures only, no money and no frame of the wire. The client lane (chat 04) carries it as SD1 in the package after
// package Z, one guard in that component covering every node: REMOVE this excuse when a build carries that guard.
const KNOWN_DEFECT = { name: 'SD1', text: "TypeError: Cannot read properties of undefined (reading 'name')", at: 'switchUIMode' };
const knownDefect = (e) => String(e?.text ?? '').startsWith(KNOWN_DEFECT.text) && String(e?.text ?? '').includes(KNOWN_DEFECT.at);
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
// Whether a table frame's commitment stands as its phase demands: the hash alone while the round runs, both halves from the
// reveal on, and then md5(keyR + key) — the key carrying the separator on the wire — is that hash (SicboDragonNarrator
// .CommitmentOf). A join meets whichever phase the table is in, so neither half can be demanded outright.
const commitmentStands = (table) => {
  const shown = Number(table.cs) >= 3;
  if (!shown) return table.keyR === undefined && table.key === undefined;
  return typeof table.keyR === 'string' && /^\[[1-6]-[1-6]-[1-6]\]$/.test(table.keyR)
    && typeof table.key === 'string' && table.key.startsWith(SEPARATOR)
    && crypto.createHash('md5').update(table.keyR + table.key, 'utf8').digest('hex') === table.md5;
};
// One cc30 answer with its body read (`body` is filled a tick after the entry): what the popup was handed.
const answered = (path, from) => rec.rest.slice(from).find((r) => r.path === path && r.body !== undefined) ?? null;
const listOf = (answer, key) => {
  try {
    const held = JSON.parse(answer?.body ?? 'null')?.data?.[key];
    if (Array.isArray(held)) return held;
    // The player list is one STRING of rows, "name:avatar:coins:eui" joined with "," (SicboDragonRest, LIST:56-105).
    if (typeof held === 'string') return held.length > 0 ? held.split(',') : [];
    return null;
  } catch {
    return null;
  }
};
// The round the client numbers "#0000123": the books hold the number alone.
const number = (gn) => Number(String(gn ?? '').replace(/[^0-9]/g, ''));
// What the books hold of this player on one round of this game: its stake, what it was paid back, the status, the dice and the
// commitment as it was written (V554's key_r, V1007's brackets).
const roundOf = (gn) => {
  const row = query(
    `SELECT r.status, coalesce(p.stake, 0), coalesce(p.returned, -1), r.die1, r.die2, r.die3, r.md5, r.key_r, r.result_key,
            r.steered, coalesce(r.drawn_die1, r.die1), coalesce(r.drawn_die2, r.die2), coalesce(r.drawn_die3, r.die3)
       FROM game.sicbo_round AS r
       LEFT JOIN game.sicbo_round_player AS p ON p.round_id = r.id AND p.player_id = ${playerId}
      WHERE r.game_id = ${GAME} AND r.gn = ${gn}`);
  if (!row) return null;
  const [status, stake, returned, d1, d2, d3, md5, keyR, key, steered, w1, w2, w3] = row.split('|');
  return {
    status: Number(status), stake: Number(stake), returned: Number(returned),
    dice: [Number(d1), Number(d2), Number(d3)], md5, keyR, key,
    // A steered close lays the operator's dice in die1..3 and keeps the drawn ones in drawn_die1..3 (SicboRoundStore.cs:56-58):
    // the commitment binds to THOSE, which is how a player's recomputed MD5 reveals the steer (RoundDraw.cs:37-43).
    steered: steered === 't', drawn: [Number(w1), Number(w2), Number(w3)],
  };
};
// What this player staked on one gate of one round, from the bet rows alone.
const staked = (gn, gate) => Number(query(
  `SELECT coalesce(sum(b.amount), 0)::bigint FROM game.sicbo_bet AS b JOIN game.sicbo_round AS r ON r.id = b.round_id
    WHERE r.game_id = ${GAME} AND r.gn = ${gn} AND b.player_id = ${playerId} AND b.gate = ${gate}`));
// Every transaction of Sicbo sums to zero (CLAUDE.md §3.2 rule 7); the reference kind is the family's (LedgerReferenceKind.SicboRound).
const unbalanced = () => Number(query(
  `SELECT count(*) FROM (SELECT t.id FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id
     WHERE t.reference_kind = 5 GROUP BY t.id HAVING sum(e.amount) <> 0) AS x`));
// What this player staked and was paid over the whole run, from the books alone (status 3 = settled).
const books = () => {
  const [stake, returned] = query(
    `SELECT coalesce(sum(p.stake), 0)::bigint, coalesce(sum(p.returned), 0)::bigint
       FROM game.sicbo_round_player AS p JOIN game.sicbo_round AS r ON r.id = p.round_id
      WHERE r.game_id = ${GAME} AND p.player_id = ${playerId} AND r.status = 3`).split('|').map(Number);
  return { stake, returned };
};
// An operator's set result for the round taking bets, through the very function the admin's page calls (V300's
// game.admin_set_sicbo_result: it names the round itself, and only that round's close applies it). {"id","gn"} or {"refused":"closed"}.
const setResult = (dice) => JSON.parse(query(
  `SELECT game.admin_set_sicbo_result(${GAME}::smallint, ${dice[0]}::smallint, ${dice[1]}::smallint, ${dice[2]}::smallint,
     NULL::smallint, NULL::smallint, 'worker:e2e_sicbodragon', 'genb-sicbodragon-flow')`));
const pendingResults = () => Number(query(`SELECT count(*) FROM game.sicbo_result_override WHERE game_id = ${GAME} AND status = 1`));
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
    // ---- the lobby's tile. Sicbo Dragon is NOT a mini game (LobbyGameUtils.isMiniGame, T589/LobbyConstants.ts:143-145): its tile
    // loads the scene R3998 (GameBundleConfig.ts:57, GameDefine.ts:75) through MiniGameNode's registered node
    // (LobbyGameLaunchHandler.ts:211 → MiniGameNode.onClickBaseMiniGameNode).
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
    // ---- the game itself. Its director puts itself in the shared module GlobalVar3998 (T410/Director3998.js:27), which is where the
    // bundle's own scripts reach it from; nothing else of 3998 is a scene component with a stable name.
    director() { const g = this.mod('GlobalVar3998'); const d = g ? g.DIRECTOR : null; return d && d.isValid !== false ? d : null; },
    center() { const d = this.director(); return d && d.gameLayer ? d.gameLayer.centerLayer : null; },
    // What of the table is on the player's screen: the board's gates, the chips to bet with, and the button that opens the menu.
    onScreen() {
      const center = this.center();
      const menu = this.live('SettingButton3998');
      const items = (center && center.bettingBox && center.bettingBox.betItems) || [];
      return {
        gates: items.filter((b) => b && this.seen(b.node)).length,
        chips: center && center.chipHolder && center.chipHolder.chipsArr ? center.chipHolder.chipsArr.filter((c) => this.seen(c)).length : 0,
        menu: Boolean(menu) && this.seen(menu.btnSetting),
        waiting: this.all('WaitingR3998').some((w) => w.isValid && this.seen(w.node)),
      };
    },
    // The table's own menu (T408/SettingButton3998.js): its button slides the no-lobby bar in, whose buttons are the ways out of the
    // table (leave) and to its lists (history, top). Each press is a player's: a button that is not on screen is not pressed.
    openMenu() {
      const menu = this.live('SettingButton3998');
      if (!menu) return 'no menu';
      if (menu.isShowSetting) return 'open';
      return this.press(menu.btnSetting.getComponent(cc.Button)) ? 'pressed' : 'the menu button cannot be pressed';
    },
    pressMenu(which) {
      const menu = this.live('SettingButton3998');
      const node = menu ? { leave: menu.btnLeave_nlb, history: menu.btnHistory_nlb, top: menu.btnTopWinner_nlb }[which] : null;
      if (!node) return `no ${which} button`;
      if (!menu.isShowSetting || !menu.settingOutTouch.active) return 'the menu is not open yet';
      return this.press(node.getComponent(cc.Button)) ? 'pressed' : `the ${which} button cannot be pressed`;
    },
    // What the table shows now, from the director's own copies of the frames.
    table() {
      const d = this.director();
      if (!d) return null;
      const t = d.curTableData || null;
      const center = d.gameLayer ? d.gameLayer.centerLayer : null;
      const holder = center ? center.playerHolder : null;
      return {
        setUp: Boolean(d.isSetUpGame),
        gn: t ? t.gn : null,
        phase: t ? Number(t.cs) : null,
        md5: t ? t.md5 : null,
        keyR: t ? t.keyR : null,
        key: t ? t.key : null,
        dice: t && t.dr ? t.dr : null,
        tableBds: t ? t.bds || '' : '',
        seats: t && t.ps ? String(t.ps).split(',').filter(Boolean).length : 0,
        atTable: t ? Number(t.cps) : 0,
        chips: center && center.chipHolder && center.chipHolder.chipsArr ? center.chipHolder.chipsArr.map((c) => Number(c.chipValue)) : [],
        ceilings: t && t.mxa ? String(t.mxa).split(',').length : 0,
        rates: t && t.gr ? String(t.gr).split(',').length : 0,
        mine: { ...(d.currentUserBetting || {}) },
        wallet: d.wallet === undefined ? null : d.wallet,
        shownSeats: holder && holder.curPlayerArr ? holder.curPlayerArr.filter((p) => p && p.isValid).length : 0,
        audience: holder && holder.totalPlayers ? holder._currTotal ?? null : null,
        chatHeld: (d.listChatMessage || []).length,
      };
    },
    // The chip the touch would choose (T409/chipHolder3998.js:199-215: what a tap on a chip calls).
    chooseChip(value) {
      const center = this.center();
      const holder = center ? center.chipHolder : null;
      const chips = (holder && holder.chipsArr) || [];
      const index = chips.findIndex((c) => Number(c.chipValue) === Number(value));
      if (index < 0) return `no chip of ${value} (${chips.map((c) => c.chipValue).join(',')})`;
      holder.activeItem(index);
      const chosen = holder.getCurrentChipNode();
      return chosen && Number(chosen.chipValue) === Number(value) ? 'chosen' : 'the holder kept another chip';
    },
    // One gate bet as the client bets it: the gate's own actionClick, which is what a touch on the box calls
    // (T409/bettingBox3998.js:280-283 → REQUEST_BETTING → Director3998.onBetting).
    bet(gate) {
      const center = this.center();
      const box = center ? center.bettingBox : null;
      const items = (box && box.betItems) || [];
      const item = items.find((b) => Number(b.gateType) === Number(gate));
      if (!item) return `no box for gate ${gate}`;
      if (typeof item.actionClick !== 'function') return 'the box takes no touch yet';
      item.actionClick(item.node);
      return 'sent';
    },
    // The chat box the chat button opens (CenterLayer3998._bindEvent: chatBtn → GameLayer3998.showDialogChat).
    openChat() {
      const center = this.center();
      if (!center || !center.chatBtn) return 'no chat button';
      center.chatBtn.emit('click');
      return 'opened';
    },
    // The box slides out over 0.35 s and only then goes inactive (ChatPopup3998.js:489-504), so this is asked until it is gone.
    closeChat() {
      const popup = this.all('ChatPopup3998').filter((c) => c && c.isValid).find((c) => this.seen(c.node)) || null;
      if (!popup) return 'closed';
      popup.node.emit('HIDE');
      return 'closing';
    },
    say(line) {
      const popup = this.live('ChatPopup3998');
      if (!popup) return 'no chat box';
      return popup.getIsSendChat(line) ? 'said' : 'the client refused the line';
    },
    chat() {
      const d = this.director();
      const popup = this.live('ChatPopup3998');
      return {
        held: ((d && d.listChatMessage) || []).map((m) => String(m && m.content ? m.content : '').slice(0, 80)),
        shown: popup && popup._listChatItem
          ? popup._listChatItem.filter((i) => i && i.active).map((i) => `${i.userName ? i.userName.string : ''}${i.chat ? i.chat.string : ''}`.trim())
          : [],
      };
    },
    // The statistics panel the board's button opens (CenterLayer3998: btnStatistic → GameLayer3998.checkStatistic, which calls
    // history/getLastResult) and the player list the audience count opens (→ ListUserPopupController3998.show, getTablePlayers).
    openStatistics() {
      const center = this.center();
      if (!center || !center.btnStatistic) return 'no statistics button';
      center.btnStatistic.emit('click');
      return 'opened';
    },
    openPlayers() {
      const center = this.center();
      if (!center || !center.totalPlayers) return 'no audience count';
      center.totalPlayers.emit('click');
      return 'opened';
    },
    // The panel beside the board: "total / type" of the newest result SHOWN, which a resuming client reads from the tail of rh
    // (GameLayer3998.js:551-559 → BottomResultPanel3998.js:27-32).
    bottomResult() {
      const d = this.director();
      const layer = d && d.gameLayer ? d.gameLayer : null;
      const panel = layer ? layer.bottomResultPanel : null;
      if (!panel || !panel.lbResult) return null;
      return { text: String(panel.lbResult.string || ''), active: Boolean(panel.node && panel.node.active) };
    },
    popups() {
      const shown = (name) => {
        const all = this.all(name).filter((p) => p && p.isValid);
        const up = all.find((p) => this.seen(p.node)) || null;
        return { of: all.length, seen: Boolean(up), opacity: up ? up.node.opacity : null };
      };
      return {
        statistic: shown('StatisticPanel3998'), users: shown('ListUserPopupController3998'),
        history: shown('HistoryPopup3998'), top: shown('TopWinners3998'),
      };
    },
    // The two lists the menu opens, closed by their own button (its prefab's clickEvents call `hide`): asked until it is gone.
    closeList(name) {
      const popup = this.all(name).filter((p) => p && p.isValid).find((p) => this.seen(p.node)) || null;
      if (!popup) return 'closed';
      this.pressHandler('hide', undefined, popup.node);
      return 'closing';
    },
  };
  window.__sbd = h;
  const warn = (hook, payload) => { try { window[hook](payload); } catch (e) { /* the page is closing */ } };
  document.addEventListener('securitypolicyviolation', (e) => warn('__sbdCsp', { directive: e.effectiveDirective, blocked: String(e.blockedURI).slice(0, 200) }));
  const fail = (window.cc && cc._throw) || null;
  if (fail) cc._throw = function (error) { warn('__sbdThrown', String(error && error.stack ? error.stack : error).slice(0, 400)); return fail.apply(this, arguments); };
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
      // What a cc30 popup was actually given: a step that only reads the status cannot tell an empty list from a full one,
      // and an empty list is exactly what keeps a popup shut (RoomView3998.js:218-225 toasts instead of showing).
      if (CC30_REST.includes(url.pathname)) {
        response.text().then((text) => { entry.body = text.slice(0, 2_000); }, () => { entry.body = null; });
      }
    }
  });
  context.on('weberror', (e) => {
    const stack = String(e.error().stack ?? `${e.error().name}: ${e.error().message}`);
    rec.pageErrors.push({ atMs: rec.now(), text: stack.split('\n').slice(0, 3).join(' | ').slice(0, 400), where: stack.split('\n').filter((l) => /^\s+at /.test(l)).slice(0, 4).join(' | ').slice(0, 600) });
  });
  await context.exposeBinding('__sbdThrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__sbdCsp', (_, v) => rec.csp.push({ atMs: rec.now(), ...v }));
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
// table's under the table id, each nested once more under "data" (contract §4).
const frames = (channel, key, from = 0) => rec.cc30
  .filter((m, i) => i >= from && m.direction === 'in' && m.ev === STATE_UPDATED && m.ch === channel && m.data && m.data[key] && m.data[key].data)
  .map((m) => m.data[key].data);
const tableFrames = (from = 0) => frames('presence', TABLE, from);
const playerFrames = (from = 0) => frames('private', SERVICE, from);
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const table = (page) => ev(page, () => window.__sbd.table());
// A button of the table's menu, as a player reaches it: the menu opened, then the button once the bar has slid in.
async function fromMenu(page, which) {
  const opened = await until(async () => { const r = await ev(page, () => window.__sbd.openMenu()); return r === 'pressed' || r === 'open' ? r : null; }, 20_000, 500);
  if (!opened) return 'the menu does not open';
  await shot(page, `menu-${which}`);
  return (await until(async () => ((await ev(page, (w) => window.__sbd.pressMenu(w), which)) === 'pressed' ? 'pressed' : null), 10_000, 250))
    ?? await ev(page, (w) => window.__sbd.pressMenu(w), which);
}
// The table as the tile brings it: on the wire, in the client's hands, and on the screen.
async function throughTheTile(page) {
  const from = rec.cc30.length;
  const opened = await ev(page, (id) => window.__sbd.openGame(id), TILE);
  const joined = await until(() => cc30('in', JOIN_GAME_RESULT, from)[0], 150_000);
  const seated = await until(async () => { const t = await table(page).catch(() => null); return t?.setUp && t.phase !== null ? t : null; }, 90_000);
  // The layer fades in over half a second behind the scene's own curtain; what counts is that it ends up in front of the player.
  const screen = await until(async () => {
    const s = await ev(page, () => window.__sbd.onScreen()).catch(() => null);
    return s && s.gates === 52 && s.chips >= 1 && s.menu && !s.waiting ? s : null;
  }, 30_000, 500) ?? await ev(page, () => window.__sbd.onScreen()).catch(() => null);
  return { opened, body: joined?.data ?? null, seated, screen, joins: rec.cc30.slice(from).filter((m) => m.direction === 'out' && TABLE_JOINS.includes(m.ev)).length };
}
const isOnScreen = (screen) => screen?.gates === 52 && screen.chips >= 1 && screen.menu === true;
const shot = (page, name) => page.screenshot({ path: path.join(cfg.artifacts, `sicbodragon-${cfg.portal}-${name}.png`) }).catch(() => {});

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page) {
  await page.goto(cfg.base);
  let lastPress = 0;
  const presses = [];
  const popup = await until(async () => {
    const s = await ev(page, () => (window.__sbd ? { ...window.__sbd.state(), token: window.__sbd.captchaToken() } : null)).catch(() => null);
    if (s?.loginSeen && s.token) return s;
    if (s && Date.now() - lastPress > 5_000) {
      const tried = await ev(page, () => window.__sbd.pressLogin()).catch(() => null);
      if (tried?.pressed) { presses.push({ auth: tried.auth }); lastPress = Date.now(); }
    }
    return null;
  }, 150_000, 250);
  rec.step('boot: the login popup with a captcha', Boolean(popup), { presses });
  await page.waitForTimeout(1_200);
  const token = await ev(page, () => window.__sbd.captchaToken());
  const pressed = await ev(page, ([u, p, c]) => window.__sbd.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  const before = gold();
  const lobby = await until(async () => {
    const s = await ev(page, () => window.__sbd.state()).catch(() => null);
    return s?.loggedIn && s.labels.some((l) => digits(l) === before) ? s : null;
  }, 60_000);
  rec.step('logged in: the lobby, its label the ledger\'s balance', pressed === 'pressed' && Boolean(lobby), { labels: lobby?.labels ?? null, ledger: before });
  const closed = await until(() => ev(page, () => window.__sbd.pressAt('Canvas/MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
  console.log(`NOTE the phishing warning ${closed ? 'closed' : 'did not show'}`);
  await page.waitForTimeout(1_000);
  return before;
}

// The next round that OPENS for bets, so the whole betting window is this run's: a round already taking bets may close before the set
// result is read.
async function nextBetting(page) {
  const before = await until(async () => { const t = await table(page); return t?.phase === PHASE.betting ? t : null; }, 120_000);
  if (!before) return null;
  return until(async () => { const t = await table(page); return t?.phase === PHASE.betting && t.gn !== before.gn ? t : null; }, 120_000);
}

// One round played whole: an operator's set result for it, a chip chosen and the gate tapped, then the settlement.
// `expected` is what one coin on Tài comes back as (§5: 2 when it wins, 0 when it does not).
async function playRound(page, dice, expectedMultiple, label) {
  const opened = await nextBetting(page);
  if (!opened) return { label, betting: null };
  const gn = number(opened.gn);
  const set = setResult(dice);
  const from = rec.cc30.length;
  const ledgerBefore = gold();
  const chip = await ev(page, (v) => window.__sbd.chooseChip(v), STAKE);
  const sent = await ev(page, (g) => window.__sbd.bet(g), TAI);
  const request = await until(() => cc30('out', BET_REQUEST, from)[0], 20_000);
  // The frames tell the stake back in HUNDREDTHS (contract §4.4: bds is 100 × the coins), the request in whole coins.
  const told = await until(() => playerFrames(from).find((f) => number(f.gn) === gn && typeof f.bds === 'string' && f.bds.includes(`${TAI}:`)), 20_000);
  const inTheBooks = await until(() => (staked(gn, TAI) === STAKE ? true : null), 25_000);
  const onTheTable = await until(() => tableFrames(from).find((f) => number(f.gn) === gn && typeof f.bds === 'string' && f.bds.includes(`${TAI}:`)), 25_000);
  const settled = await until(() => (roundOf(gn)?.status === 3 ? roundOf(gn) : null), 150_000, 500);
  const finish = await until(() => playerFrames(from).find((f) => number(f.gn) === gn && Number(f.cs) === PHASE.finish && f.dr), 30_000);
  return {
    label, gn, set, chip, sent, request: request?.data ?? null,
    bds: told?.bds ?? null, tableBds: onTheTable?.bds ?? null, inTheBooks: Boolean(inTheBooks),
    round: settled, finish: finish ? { dr: finish.dr, brs: finish.brs ?? null, wam: finish.wam ?? null, mn: finish.mn ?? null, gwrs: finish.gwrs ?? null } : null,
    ledgerBefore, ledgerAfter: gold(), due: STAKE * expectedMultiple,
  };
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-sicbodragon', '--note', 'genb-sicbodragon-flow']);
  rec.step('2407\'s switch opened on this run\'s database', switched.length > 0, { switched: switched.slice(0, 200) });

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
    // Playwright's own 30 s (the run of 2026-12-27 timed out there with two other lanes going).
    context.setDefaultNavigationTimeout(180_000);
    rec.page = page;
    await attach(context, page);
    const startedWith = await logIn(page);

    // 2-3. The tile: the scene, at its table.
    const entered = await throughTheTile(page);
    const { body, seated } = entered;
    await shot(page, 'table');
    rec.step(`the tile ${TILE}: the scene R3998, and ${JOIN_GAME} answered with the table — 52 ceilings, the chip ladder the server sends, the round's md5 — and the player's own wallet`,
      body?.extendData?.tableId === TABLE && body[TABLE]?.tableId === TABLE && body[SERVICE] === undefined
      && String(body[TABLE].mxa).split(',').length === 52
      && String(body[TABLE].rob) === '1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000'
      && /^[0-9a-f]{32}$/.test(String(body[TABLE].md5)) && commitmentStands(body[TABLE])
      && body[playerId]?.mn === startedWith
      && Boolean(seated) && seated.ceilings === 52 && seated.chips.includes(STAKE)
      && gold() === startedWith,
      {
        opened: entered.opened, tableId: body?.extendData?.tableId ?? null, rob: body?.[TABLE]?.rob ?? null, md5: body?.[TABLE]?.md5 ?? null,
        cs: body?.[TABLE]?.cs ?? null, keyR: body?.[TABLE]?.keyR ?? null, key: body?.[TABLE]?.key ?? null,
        ceilings: seated?.ceilings ?? null, chips: seated?.chips ?? null, mn: body?.[playerId]?.mn ?? null, ledger: gold(),
      });
    rec.step('the player SEES it: the 52 gates, the chips and the menu button on screen, and the client asked for no other join',
      isOnScreen(entered.screen) && entered.joins === 0, { screen: entered.screen, tableJoins: entered.joins });

    // 4. The crowd at the table (the virtual table: display only, no row and no money of theirs in the books).
    const crowded = await until(async () => {
      const t = await table(page);
      return t && t.seats >= 2 && t.atTable >= 2 && String(t.tableBds).length > 0 ? t : null;
    }, 150_000, 500);
    await shot(page, 'crowd');
    rec.step('the table is crowded: guests in its seats, the audience counted, their chips on its gates',
      Boolean(crowded) && crowded.seats >= 2 && crowded.atTable >= crowded.seats && crowded.shownSeats >= 1,
      { seats: crowded?.seats ?? null, atTable: crowded?.atTable ?? null, shownSeats: crowded?.shownSeats ?? null, tableBds: String(crowded?.tableBds ?? '').slice(0, 120) });

    // 5-6. A round the operator set to 6-5-4: Tài comes back twofold, and the commitment opens with it.
    const won = await playRound(page, WON_DICE, 2, 'Tài wins');
    await shot(page, 'won');
    rec.step(`a round set to ${WON_DICE.join('-')}: ${STAKE} on Tài through the client's own gate, the books holding it, and the settlement paying it back twofold`,
      won.chip === 'chosen' && won.sent === 'sent'
      // The gate goes out as a STRING: the request carries `getGateId()` (betting-gate-manager-3998.js:161-163), and that id is the key
      // its gate map was built with (betting-gate-manager-3998.js:44) — a member of the gate list the server sent, which is text.
      && String(won.request?.bettingDetails?.[0]?.type) === String(TAI) && won.request.bettingDetails[0].betAmount === STAKE
      && won.bds === `${TAI}:${STAKE / 100}` && won.inTheBooks
      && won.round?.stake === STAKE && won.round?.returned === won.due
      && won.round?.dice.join('-') === WON_DICE.join('-')
      && won.finish?.mn === won.ledgerAfter
      && won.ledgerAfter === won.ledgerBefore - STAKE + won.due,
      won);

    // The commitment is the OPEN's and is never rewritten: a round the operator steers keeps the keyR of the dice it drew, so the
    // md5 the table showed before the bets opens with those and not with the board's — the steer a player can see
    // (Commitment, RoundDraw.cs:37-43; the hash is md5(keyR + "|" + key), the separator stored in neither half).
    const opens = won.round
      ? crypto.createHash('md5').update(`${won.round.keyR}${SEPARATOR}${won.round.key}`, 'utf8').digest('hex') : null;
    rec.step('the commitment opens with that round: a bracketed keyR of the dice drawn at the open, and md5(keyR + "|" + key) is the md5 the table carried before the bets',
      won.round?.keyR === `[${won.round.drawn.join('-')}]` && won.round.key.length === 37
      && won.round.steered === true && opens === won.round.md5,
      { keyR: won.round?.keyR ?? null, drawn: won.round?.drawn ?? null, laid: won.round?.dice ?? null, steered: won.round?.steered ?? null, md5: won.round?.md5 ?? null, opens });

    // 7. A round the operator set to 1-2-3: the same bet comes back with nothing.
    const lost = await playRound(page, LOST_DICE, 0, 'Tài loses');
    await shot(page, 'lost');
    rec.step(`a round set to ${LOST_DICE.join('-')}: the same ${STAKE} on Tài comes back with nothing, and the ledger agrees`,
      lost.sent === 'sent' && lost.round?.stake === STAKE && lost.round?.returned === 0
      && lost.round?.dice.join('-') === LOST_DICE.join('-')
      // Nothing came back, so the finish frame carries neither brs nor wam (SicboDragonFrames.cs:476-488: both are written only
      // when there is something in them) and playRound reads them back as null.
      && lost.finish?.brs === null && lost.finish?.wam === null && lost.ledgerAfter === lost.ledgerBefore - STAKE,
      lost);

    // 8. The chat: the guests' lines and one of the player's own.
    const fromChat = rec.cc30.length;
    const chatOpened = await ev(page, () => window.__sbd.openChat());
    await page.waitForTimeout(1_500);
    const line = `rồng ${Math.floor(Math.random() * 1e6)}`;
    // The box takes the line and the client sends nothing while it is asking for the table again (gameState3998's panic mode, which a
    // phase told more than a second late puts it in): the player types it once more, and so does this.
    const written = () => cc30('out', CHAT_MESSAGE, fromChat).length > 0;
    let said = null;
    for (let go = 0; go < 4 && !written(); go++) {
      said = await ev(page, (l) => window.__sbd.say(l), line);
      await until(written, 4_000, 200);
    }
    const mine = await until(() => cc30('in', CHAT_MESSAGE, fromChat).find((m) => String(m.data?.content ?? '').endsWith(line)), 30_000);
    const guests = await until(() => {
      const heard = cc30('in', CHAT_MESSAGE, fromChat).filter((m) => !String(m.data?.content ?? '').endsWith(line));
      return heard.length ? heard : null;
    }, 150_000, 1_000);
    const box = await ev(page, () => window.__sbd.chat());
    await shot(page, 'chat');
    rec.step('the guests talk at the table and the client\'s own box holds the lines, the player\'s own among them',
      chatOpened === 'opened' && said === 'said' && Boolean(mine) && (guests?.length ?? 0) >= 1
      && box.held.some((l) => l.endsWith(line)) && box.held.length >= 2,
      { said, mine: mine?.data?.senderName ?? null, guests: guests?.length ?? 0, held: box.held.length, shown: box.shown.slice(0, 4) });

    // 9. The popups at the table: the statistics and the player list, each with its own REST call. The chat box goes first —
    // it covers the right of the board, and a popup opened under it would be on screen with nothing to see.
    const chatClosed = await until(async () => ((await ev(page, () => window.__sbd.closeChat())) === 'closed' ? 'closed' : null), 15_000, 500);
    const restBefore = rec.rest.length;
    const statistics = await ev(page, () => window.__sbd.openStatistics());
    const lastResult = await until(() => answered(LAST_RESULT, restBefore), 30_000);
    await page.waitForTimeout(1_200);
    const shownStatistic = await ev(page, () => window.__sbd.popups());
    await shot(page, 'statistics');
    const players = await ev(page, () => window.__sbd.openPlayers());
    const tablePlayers = await until(() => answered(TABLE_PLAYERS, restBefore), 30_000);
    await page.waitForTimeout(1_200);
    const shownPlayers = await ev(page, () => window.__sbd.popups());
    await shot(page, 'players');
    rec.step('the table\'s popups: the statistics (getLastResult, asked with no token) and the player list (getTablePlayers), each shown and answered 200',
      chatClosed === 'closed' && statistics === 'opened' && players === 'opened'
      && lastResult?.http === 200 && tablePlayers?.http === 200
      && (listOf(lastResult, 'resultList')?.length ?? 0) >= 2 && (listOf(tablePlayers, 'players')?.length ?? 0) >= 1
      && shownStatistic.statistic.seen === true && shownPlayers.users.seen === true,
      {
        chatClosed, statistics, players,
        lastResult: { http: lastResult?.http ?? null, rounds: listOf(lastResult, 'resultList')?.length ?? null },
        tablePlayers: { http: tablePlayers?.http ?? null, players: listOf(tablePlayers, 'players')?.length ?? null },
        shownStatistic: shownStatistic.statistic, shownPlayers: shownPlayers.users,
      });

    // The lists the table's menu opens: this player's rounds, then the day's top winners — each read while it is the one up.
    const history = await fromMenu(page, 'history');
    const userHistory = await until(() => answered(USER_HISTORY, restBefore), 30_000);
    await page.waitForTimeout(1_500);
    const afterHistory = await ev(page, () => window.__sbd.popups());
    await shot(page, 'history');
    await until(async () => ((await ev(page, () => window.__sbd.closeList('HistoryPopup3998'))) === 'closed' ? 'closed' : null), 15_000, 500);
    const top = await fromMenu(page, 'top');
    const topWinners = await until(() => answered(TOP_WINNERS, restBefore), 30_000);
    await page.waitForTimeout(1_500);
    const afterTop = await ev(page, () => window.__sbd.popups());
    await shot(page, 'top');
    await until(async () => ((await ev(page, () => window.__sbd.closeList('TopWinners3998'))) === 'closed' ? 'closed' : null), 15_000, 500);
    rec.step('the menu\'s lists: the player\'s history (getUserHistory) and the day\'s top winners (getTopWinnersInfo), each shown and answered 200',
      history === 'pressed' && top === 'pressed' && userHistory?.http === 200 && topWinners?.http === 200
      // The two rounds this player settled, and the 20 racers of its top (V1006) with the player's own day among them.
      && (listOf(userHistory, 'resultList')?.length ?? 0) >= 1 && (listOf(topWinners, 'winners')?.length ?? 0) >= 1
      && afterHistory.history.seen === true && afterTop.top.seen === true,
      {
        history, top,
        userHistory: { http: userHistory?.http ?? null, rounds: listOf(userHistory, 'resultList')?.length ?? null },
        topWinners: { http: topWinners?.http ?? null, winners: listOf(topWinners, 'winners')?.length ?? null },
        popups: { history: afterHistory.history, top: afterTop.top },
      });

    // 10. Out by the menu's leave button. Mid-betting, with no bet of this player's in the running round: checkRegisLeaveTable then
    // leaves outright instead of registering the leave for the close (the branch a player with money on the table takes).
    await nextBetting(page);
    const fromBack = rec.cc30.length;
    const left = await fromMenu(page, 'leave');
    const leftResult = await until(() => cc30('in', LEAVE_GAME_RESULT, fromBack)[0], 30_000);
    const lobbyAgain = await until(async () => {
      const s = await ev(page, () => window.__sbd.state()).catch(() => null);
      return s?.lobby && s.labels.some((l) => digits(l) === gold()) ? s : null;
    }, 90_000, 500);
    await shot(page, 'lobby');
    rec.step(`out by the menu's leave button: ${LEAVE_REQUEST} answered ${LEAVE_GAME_RESULT}, and the portal's lobby live with the ledger's balance`,
      left === 'pressed' && leftResult?.data?.serviceId === SERVICE && Boolean(lobbyAgain),
      { left, leftResult: leftResult?.data ?? null, labels: lobbyAgain?.labels ?? null, ledger: gold() });

    // Back in by the tile: the join carries the snapshot of the running round.
    const back = await throughTheTile(page);
    const running = back.body?.[TABLE] ?? null;
    await shot(page, 'table-again');
    // Resumed: the panel beside the board takes the tail of rh, the newest result SHOWN. An empty tail printed
    // "UNDEFINED / UNDEFINED" there (the run of 2026-12-27) — the frame now carries the round before's.
    const bottom = await until(async () => {
      const b = await ev(page, () => window.__sbd.bottomResult());
      return b && b.active && b.text ? b : null;
    }, 30_000);
    const again = await nextBetting(page);
    const fromBet = rec.cc30.length;
    const chipAgain = await ev(page, (v) => window.__sbd.chooseChip(v), STAKE);
    const betAgain = await ev(page, (g) => window.__sbd.bet(g), TAI);
    const gnAgain = number(again?.gn);
    const heldAgain = await until(() => (staked(gnAgain, TAI) === STAKE ? true : null), 25_000);
    const snapshot = await until(() => playerFrames(fromBet).find((f) => number(f.gn) === gnAgain && typeof f.bds === 'string' && f.bds.includes(`${TAI}:`)), 25_000);
    await shot(page, 'again');
    rec.step('back in by the tile, mid-round: the table on screen again, its snapshot the running round and the result before it (rh, the panel beside the board), and the stake the player then lays stands in it',
      isOnScreen(back.screen) && back.joins === 0 && typeof running?.gn === 'string' && running.cs !== undefined
      && /^[0-9a-f]{32}$/.test(String(running.md5)) && String(running.mxa).split(',').length === 52
      && typeof running.rh === 'string' && /;[1-6],[1-6],[1-6]:\d+:(3|4|11)$/.test(running.rh)
      && /^\d+ \/ (Tài|Xỉu|Bão)$/.test(bottom?.text ?? '')
      && Boolean(again) && chipAgain === 'chosen' && betAgain === 'sent' && Boolean(heldAgain) && Boolean(snapshot)
      && snapshot.bds === `${TAI}:${STAKE / 100}`,
      {
        opened: back.opened, screen: back.screen, running: running ? { gn: running.gn, cs: running.cs, md5: running.md5, rh: running.rh, ceilings: String(running.mxa).split(',').length } : null,
        bottom, gn: gnAgain, bds: snapshot?.bds ?? null,
      });

    // That round settles too, so the whole run's money is the books' own.
    const lastRound = await until(() => (roundOf(gnAgain)?.status === 3 ? roundOf(gnAgain) : null), 150_000, 500);
    rec.step('the round bet in on coming back settles as well', Boolean(lastRound), lastRound);

    // 11. The money.
    const { stake, returned } = books();
    const pending = pendingResults();
    rec.step('the money: every Sicbo transaction sums to zero, the books\' settled rounds of this player = the ledger, and no set result is left over',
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
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `sicbodragon-${cfg.portal}-failed.png`) }).catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
}
const sockets = [...new Set(rec.sockets.map((s) => s.host))];
const uncaught = [...rec.pageErrors, ...rec.thrown];
const excused = uncaught.filter(knownDefect);
const kept = uncaught.filter((e) => !knownDefect(e));
if (excused.length > 0) {
  console.log(`NOTE ${excused.length} uncaught errors excused as the bundle's own known defect ${KNOWN_DEFECT.name} (SwitchDynamicAsset3998.switchUIMode without a frame): the client lane's to patch`);
}
const checks = [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  [`no uncaught error but the bundle's known ${KNOWN_DEFECT.name}`, kept.length === 0, kept.slice(0, 5)],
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
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-sicbodragon-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, clientCommit: cfg.clientCommit, excusedDefects: excused.length, ...recorded, cc30: messages,
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-sicbodragon-flow`);
process.exit(ok ? 0 : 1);
