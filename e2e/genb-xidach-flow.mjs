#!/usr/bin/env node
// Xì Dách (the lobby's tile ktc_7994, the game 2422 in the books; docs/cong/go88/HOP-DONG-XI-DACH.md) through a gen B portal's client: the
// released web build, on the site e2e/genb-local.mjs makes (phase xidach-flow), in a phone's Chromium. The only Ktek game of this
// repository with a lobby of tables and a hand of the player's own: what the other table games' scripts never reach is asked here -
// the room, a seat, a card drawn, a stand, a leave asked for while the money is in the round.
// 🔴 A bet, a card and a stand are REAL TAPS: a finger put on the page where the client's own polygon or button stands. Each step says how
// it was done, so nothing done by hand is silent.
//   1. 2422's switch opened on this run's database; logged in through the login popup; the lobby's balance = the ledger's
//   2. the tile opens the scene's ROOM: the public tables listed as the books hold them, the player's money the ledger's
//   3. "Chơi nhanh" seats him at the least table: the board, the chips and the menu on screen, his seat in the books
//   4. a round whose dealer an operator set to bust: the main stake and both pair bets laid by taps, the hand's cards on screen the books'
//      own, drawn to 16 and stood by taps, the money the settlement's, and nothing told of the dealer's cards before its turn
//   5. a round whose dealer has a Xì Bàng: the double loss - the stake and once more
//   6. "chống non" switched on in the settings popup: the hand drawn by the table itself; switched off again
//      then the guests: the crowd's names in the seats beside him, their bets shown one by one, a cross bet laid on one of them by a tap and
//      paid by that guest's own two cards - its cards told by no frame before its hand turns over, no coin of its anywhere in the books
//   7. the page loaded again with cards in hand: back at the table through the tile, the hand played on, settled once - or, on a machine that
//      loads the page slower than a round lasts, the round paid without him, his seat given up and the room
//   8. a leave asked for with money in the round: nothing sent, the client says it will leave and does so itself once the round has paid
//   9. a table of the list taken by its row, then left at once
//  10. the history, the top winners and the rules; a chat line out and back
//  11. five rounds without a bet: the table sends him away, and says why
//  12. the money: the books' rounds of this player = the ledger, every transaction of the game sums to zero
// Every step demands no CSP violation, no uncaught error, no request to another origin, no HTTP 5xx, every socket on the site, and the game's
// socket held from its scene's opening to the page's end: the door once closed it each time the client opened the player's own channel, and the
// client came back and opened it again, once a second, its loading screen over a table that looked well in every picture.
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
  console.error('genb-xidach-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=xidach-flow)');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';

const GAME = 2422;
const TILE = 'ktc_7994';
const SERVICE = '7994';
const CHIP = 1_000;
// The names of the wire (HOP-DONG-XI-DACH.md §1.1, §2, §4).
const JOIN_GAME_RESULT = 'client-join-game-result';
const JOIN_TABLE_RESULT = 'client-join-table-result';
const LEAVE_RESULT = 'client-leave-table-result';
const STATE_UPDATED = 'state-updated';
const STATE_UPDATE = 'state-update';
const ERROR = 'error-pushed';
const BET = 'client-betting-request';
const SIDE_BET = 'client-sidebetting-request';
const DRAW = 'client-draw-card-request';
const STAND = 'client-stop-draw-card-request';
const LEAVE = 'client-leave-table-request';
const AUTO_DRAW = 'client-setting-auto-draw-card-request';
// The phases (§3.6) and the books' status of a round (XiDachRoundStatus).
const PHASE = { betting: 4, closed: 5, deal: 6, draw: 7, host: 8, result: 9, finish: 10, end: 11 };
const SETTLED = 4;
// The gates in the books (BetGate) and the dealer's hands an operator may order (HandKind).
const GATE = { main: 1, dealerPair: 2, playerPair: 3, cross: 4 };
const HAND = { point: 0, busted: 1, fiveCards: 3, blackjack: 4, doubleAces: 5 };
const PAIR_PAYS = 16;
const REST = { history: '/history/getUserHistory', top: `/action/${SERVICE}/getTopWinnersInfo` };
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

function query(statement) {
  for (let attempt = 1; ; attempt++) {
    const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
    if (run.status === 0) return run.stdout.trim();
    if (attempt === 5) throw new Error(`psql: ${run.stderr}`);
  }
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
const json = (statement) => { const text = query(statement); return text ? JSON.parse(text) : null; };
const publicTables = () => json(
  `SELECT coalesce(jsonb_agg(jsonb_build_object('id', t.id, 'stake', t.stake, 'entry', t.entry, 'capacity', t.capacity) ORDER BY t.id), '[]')
     FROM game.xidach_table AS t WHERE t.game_id = ${GAME}`);
const seatOf = () => json(
  `SELECT jsonb_build_object('table', s.table_id, 'idle', s.idle_rounds) FROM game.xidach_seat AS s
    WHERE s.player_id = ${playerId} AND s.left_at IS NULL ORDER BY s.id DESC LIMIT 1`);
// A round as the books hold it for this player: its cards, its stakes gate by gate, what came back and what a double loss took.
const roundOf = (id) => json(
  `SELECT jsonb_build_object('status', r.status, 'gn', r.gn, 'steered', r.steered, 'dealer', r.dealer_cards,
            'cards', h.cards, 'stood', h.stood, 'autoDrawn', h.auto_drawn,
            'stake', coalesce(p.stake, 0), 'returned', coalesce(p.returned, 0), 'extraDue', coalesce(p.extra_due, 0),
            'extraPaid', coalesce(p.extra_paid, 0),
            'gates', (SELECT coalesce(jsonb_object_agg(g.gate, g.total), '{}') FROM (
                        SELECT b.gate, max(b.total) AS total FROM game.xidach_bet AS b
                         WHERE b.round_id = r.id AND b.player_id = ${playerId} GROUP BY b.gate) AS g))
     FROM game.xidach_round AS r
     LEFT JOIN game.xidach_hand AS h ON h.round_id = r.id AND h.player_id = ${playerId}
     LEFT JOIN game.xidach_round_player AS p ON p.round_id = r.id AND p.player_id = ${playerId}
    WHERE r.id = ${Number(id)}`);
const gateIn = (id, gate) => Number(roundOf(id)?.gates?.[gate] ?? 0);
// A guest of a round as the books hold it: its shown bet, its cards, this player's cross bet on it - and what of its may never be there: a bet
// of its own, a ledger entry.
const guestOf = (id, guest) => json(
  `SELECT jsonb_build_object('kind', (SELECT p.kind FROM identity.player AS p WHERE p.id = ${Number(guest)}),
            'shown', (SELECT b.amount FROM game.xidach_guest_bet AS b WHERE b.round_id = ${Number(id)} AND b.player_id = ${Number(guest)}),
            'cards', (SELECT h.cards FROM game.xidach_hand AS h WHERE h.round_id = ${Number(id)} AND h.player_id = ${Number(guest)}),
            'cross', (SELECT max(b.total) FROM game.xidach_bet AS b
                       WHERE b.round_id = ${Number(id)} AND b.player_id = ${playerId} AND b.gate = ${GATE.cross} AND b.target_id = ${Number(guest)}),
            'ownBets', (SELECT count(*) FROM game.xidach_bet AS b WHERE b.player_id = ${Number(guest)}),
            'entries', (SELECT count(*) FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id WHERE a.owner_id = ${Number(guest)}))`);
// An operator's set result for a table's next deal, through the function the admin's page calls (V262).
const setDealer = (table, kind, points, pair) => json(
  `SELECT game.admin_set_xidach_result(${GAME}::smallint, ${Number(table)}::bigint, ${kind}::smallint, ${points ?? 'NULL'}::smallint, ${pair},
     'worker:e2e_xidach', 'genb-xidach-flow')`);
const books = () => json(
  `SELECT jsonb_build_object('rounds', count(*), 'stake', coalesce(sum(p.stake), 0), 'returned', coalesce(sum(p.returned), 0),
            'extra', coalesce(sum(p.extra_paid), 0))
     FROM game.xidach_round_player AS p JOIN game.xidach_round AS r ON r.id = p.round_id
    WHERE r.game_id = ${GAME} AND p.player_id = ${playerId} AND r.status = ${SETTLED}`);
const unbalanced = () => Number(query(
  `SELECT count(*) FROM (SELECT e.transaction_id FROM ledger.entry AS e
      JOIN ledger.transaction AS t ON t.id = e.transaction_id
     WHERE t.reference_kind = (SELECT x.reference_kind FROM ledger.transaction AS x
                                WHERE x.reference_id IN (SELECT id FROM game.xidach_round WHERE game_id = ${GAME}) LIMIT 1)
     GROUP BY e.transaction_id HAVING sum(e.amount) <> 0) AS bad`));
function worker(args) {
  const run = spawnSync('dotnet', [cfg.workerDll, ...args], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh', Identity__RegistrationOpen: 'false' },
  });
  if (run.status !== 0) throw new Error(`worker ${args[0]} (${run.status}): ${run.stdout} ${run.stderr}`);
  return run.stdout.trim();
}
async function until(check, timeoutMs, everyMs = 150) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const found = await check();
    if (found) return found;
    if (Date.now() > deadline) return null;
    await new Promise((r) => setTimeout(r, everyMs));
  }
}
const digits = (label) => Number(String(label ?? '').replace(/[^0-9]/g, ''));
// A hand's total as a player counts it: the ace 11, 10 or 1 in a hand of two, 10 or 1 in one of three, 1 past that (Hand.cs holds the rule;
// what the client shows, "6/16", is read off the frame's own score below - this only decides what a finger does next).
const bestOf = (score) => Math.max(...String(score ?? '0').split('/').map(Number));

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
      let n = this.scene();
      for (const step of path.split('/')) {
        n = n ? n.getChildByName(step) : null;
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
    buttonWith(handler, data) {
      const r = this.scene();
      return (r && r.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable
        && b.clickEvents.some((e) => e.handler === handler && (data === undefined || e.customEventData === data)))) || null;
    },
    pressHandler(handler, data) { return this.press(this.buttonWith(handler, data)); },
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
    openGame(id) {
      const tile = this.buttonWith('onClickIConGame', id);
      if (tile) return this.press(tile) ? 'tile pressed' : 'the tile cannot be pressed';
      const lobby = this.cls('LobbyViewController');
      const lvc = lobby && lobby.Instance;
      if (lvc && typeof lvc.onClickIConGame === 'function') {
        lvc.onClickIConGame(null, id);
        return 'opened as a banner opens it (the lobby\'s own tile)';
      }
      return 'no tile';
    },

    // ---- the game: one scene (R7994L) of two layers, the room and the table. Its components are named after their scripts.
    main() { return this.nodeAt('Canvas/MainGame'); }, // the observer's node: the public model hangs on it (ktObserver.js:12-17)
    model() { const n = this.main(); return n ? n._publicModel || null : null; },
    me() { const m = this.model(); const t = m && m.getTableObject ? m.getTableObject() : null; return t ? t.getCurrentPlayerInfo() : null; },
    commands() { return this.live('g7994CommandManager'); },
    // The room's bottom bar: the player on the left, "Chơi nhanh" on the right (the view's own btnQuickJoin is a node the scene never shows).
    _bar(path) {
      const view = this.live('ktRoomView');
      let n = view ? view.node : null;
      for (const step of ['FootterRoomUi', ...path]) n = n ? n.getChildByName(step) : null;
      return n;
    },
    room() {
      const view = this.live('ktRoomView');
      const list = this.live('ktRoomList');
      const on = Boolean(view) && this.seen(view.node);
      const text = (path) => { const n = on ? this._bar(path) : null; const l = n && this.seen(n) ? n.getComponent(cc.Label) : null; return l ? l.string : null; };
      return {
        on,
        name: text(['Left', 'buttonName', 'NameUser']),
        money: text(['Left', 'buttonMoney', 'moneyLabel']),
        quick: on && this.seen(this._bar(['Right', 'buttonChoiNhanh@2x'])),
        tables: on && list ? list.listView.children.filter((n) => n.isValid && n.data).map((n) => ({ ...n.data, seen: this.seen(n) })) : [],
      };
    },
    table() {
      const compo = this.commands();
      const m = this.model();
      const player = this.me();
      const on = Boolean(compo) && this.seen(compo.node);
      const gates = on ? compo.betRegionGroup.getComponent(this.cls('ButtonPolygon')).buttons.filter((b) => this.seen(b) && b.getComponent(cc.PolygonCollider)).length : 0;
      const holder = this.live('G7994ChipHolder');
      const chips = on && holder && this.seen(holder.node) ? (holder.chipsArr || []).filter((c) => this.seen(c) && this._inside(c, holder.mask)).length : 0;
      const setting = this.live('G7994SettingButton');
      const cards = this.live('G7994CardViewManager');
      const waiting = this.live('ktWaiting');
      return {
        on, gates, chips,
        menu: on && Boolean(setting) && Boolean(setting.btnSetting) && this.seen(setting.btnSetting),
        waiting: Boolean(waiting) && waiting.node.active && this.seen(waiting.node) && waiting.node.opacity > 0,
        draw: on && this.seen(compo.subDrawBtn) && compo.subDrawBtn.getComponent(cc.Button).interactable,
        stand: on && this.seen(compo.stopDrawBtn) && compo.stopDrawBtn.getComponent(cc.Button).interactable,
        phase: m && m.getGameLogicObject && m.getGameLogicObject() ? m.getGameLogicObject().getSubGameState() ?? null : null,
        // What a tap on a betting box is held to (g7994CommandManager.js:285, :368; ButtonPolygon.js:25): the lock, the boxes on, the offer.
        locked: player ? Boolean(player.lockBet) : null,
        boxes: on ? Boolean(compo.betRegionGroup.getComponent(this.cls('ButtonPolygon'))._isEnable) : null,
        offers: player && player.availableCommand ? player.availableCommand.slice() : null,
        me: player ? {
          id: player.getId ? player.getId() : null, bet: player.betAmount ?? null,
          cards: player.getHoldingCardIdx ? player.getHoldingCardIdx().length : null,
          codes: player.playingMetaData ? player.playingMetaData.cardList ?? null : null,
        } : null,
        drawn: cards ? cards.node.getComponentsInChildren('ktBaseCard').filter((c) => this.seen(c.node)).length : null,
      };
    },
    _inside(node, mask) {
      if (!mask) return true;
      const box = mask.getBoundingBoxToWorld();
      return box.contains(node.convertToWorldSpaceAR(cc.v2(0, 0)));
    },

    // ---- where a finger goes: the engine's world point turned into a point of the page, as cc.view turns a touch the other way.
    _camera() { const c = cc.find('Canvas'); return c ? c.getComponentInChildren(cc.Camera) : null; },
    _css(world) {
      const canvas = (cc.game && cc.game.canvas) || document.getElementById('GameCanvas');
      const camera = this._camera();
      if (!canvas || !camera) return null;
      const rect = canvas.getBoundingClientRect();
      const screen = new cc.Vec2(0, 0);
      camera.getWorldToScreenPoint(world, screen);
      const view = cc.view;
      const dpr = view._devicePixelRatio || window.devicePixelRatio || 1;
      const vp = view._viewportRect;
      return { x: rect.left + (screen.x * view._scaleX + vp.x) / dpr, y: rect.top + rect.height - (screen.y * view._scaleY + vp.y) / dpr };
    },
    pointOf(node) { return node && this.seen(node) ? this._css(node.convertToWorldSpaceAR(cc.v2(0, 0))) : null; },
    // A betting box (ButtonPolygon.js:24-42 tests the touch against each polygon): the middle of its points, held to the client's own test.
    gatePoint(index) {
      const compo = this.commands();
      const group = compo ? compo.betRegionGroup.getComponent(this.cls('ButtonPolygon')) : null;
      const box = group ? group.buttons[index] : null;
      const collider = box ? box.getComponent(cc.PolygonCollider) : null;
      if (!collider || !collider.world || !this.seen(box)) return null;
      const points = collider.world.points;
      const at = cc.v2(points.reduce((s, p) => s + p.x, 0) / points.length, points.reduce((s, p) => s + p.y, 0) / points.length);
      return cc.Intersection.pointInPolygon(at, points) ? this._css(at) : null;
    },
    // The box of another seat, for a cross bet on who sits there: the client's own map of seats to gates (g7994CurrentPlayer.js:168-174), and its
    // own word that the gate may be bet on now (canCrossSideBet, :322-336). The boxes in the order g7994CommandManager.js:56 gives them.
    crossBox(id) {
      const model = this.model();
      const player = model ? model.getCurrentPlayer() : null;
      const other = model && model.getTableObject ? model.getTableObject().getPlayerById(id) : null;
      const gate = player && other ? player.mapGateIdBySeat[other.getSeatIndex()] : null;
      const box = [0, 1, 2, 15, 16, 17, 18].indexOf(Number(gate));
      return box > 2 && player.canCrossSideBet(gate) ? box : null;
    },
    chipPoint(value) {
      const holder = this.live('G7994ChipHolder');
      const chip = holder && holder.chipsArr ? holder.chipsArr.find((c) => Number(c.chipValue) === Number(value)) : null;
      return chip && this._inside(chip, holder.mask) ? this.pointOf(chip) : null;
    },
    chosenChip() {
      const holder = this.live('G7994ChipHolder');
      const info = holder ? holder.getCurrentChipInfo() : null;
      return info ? Number(info.chipValue) : null;
    },
    button(which) {
      const compo = this.commands();
      const setting = this.live('G7994SettingButton');
      const node = {
        draw: compo && compo.subDrawBtn, stand: compo && compo.stopDrawBtn,
        menu: setting && setting.btnSetting, leave: setting && setting.btnLeaveTable, settings: setting && setting.btnSettingDealog,
        history: setting && setting.btnHistoryDealog, top: setting && setting.btnTopWinnerDealog, guide: setting && setting.guideBtn,
        quick: this._bar(['Right', 'buttonChoiNhanh@2x']),
      }[which];
      return this.pointOf(node || null);
    },
    rowPoint(tableId) {
      const list = this.live('ktRoomList');
      const row = list ? list.listView.children.find((n) => n.isValid && n.tableId === tableId) : null;
      return this.pointOf(row || null);
    },
    // The settings popup (PopupSetting7994.js): the "chống non" switch, and the button that saves it.
    settingsPoint(which) {
      const popup = this.live('PopupSetting7994');
      if (!popup) return null;
      return this.pointOf({ auto: popup.autoDrawCheck, save: popup.btnSave }[which] || null);
    },
    settings() {
      const popup = this.live('PopupSetting7994');
      return popup && this.seen(popup.node) ? { on: Boolean(popup.autoDrawCheck.getComponent(cc.Toggle).isChecked), score: popup._selectScore } : null;
    },
    popups() {
      const shown = (name) => this.all(name).some((p) => p.isValid && this.seen(p.node) && p.node.opacity > 0);
      const text = (name) => {
        const p = this.all(name).find((x) => x.isValid && this.seen(x.node));
        return p ? p.node.getComponentsInChildren(cc.Label).filter((l) => this.seen(l.node) && l.string).map((l) => l.string).slice(0, 40) : [];
      };
      return {
        history: shown('G7994DialogHistory') ? text('G7994DialogHistory') : null,
        top: shown('G7994DialogTopWiner') ? text('G7994DialogTopWiner') : null,
        guide: shown('ktDialogGameGuide'),
        settings: shown('PopupSetting7994'),
        message: shown('ktDialogMessage') ? text('ktDialogMessage') : null,
        idle: shown('ktDialogNetworkIdle'),
      };
    },
    closePopups() {
      const closed = [];
      for (const name of ['G7994DialogHistory', 'G7994DialogTopWiner', 'ktDialogGameGuide', 'PopupSetting7994', 'ktDialogMessage']) {
        for (const p of this.all(name)) {
          if (!p.isValid || !this.seen(p.node) || !(p.node.opacity > 0)) continue;
          if (typeof p.hide === 'function') { p.hide(); closed.push(name); } else if (typeof p.node.hide === 'function') { p.node.hide(); closed.push(name); }
        }
      }
      return closed;
    },
    toasts() {
      const t = this.live('g7994Toast');
      return t && this.seen(t.node) ? t.node.getComponentsInChildren(cc.Label).map((l) => l.string).filter(Boolean) : [];
    },
    openChat() {
      const chat = this.all('ktChatDialog').find((c) => c.isValid);
      if (!chat || !chat.btnChat || !this.seen(chat.btnChat)) return 'no chat button on screen';
      chat.show();
      return 'opened';
    },
    say(line) {
      const chat = this.live('ktChatDialog');
      if (!chat || !this.seen(chat.node)) return 'the chat box is not open';
      chat.editBox.string = line;
      chat._onEditEnded();
      return 'said';
    },
    bubbles() {
      const layer = this.live('G7994ChatViewLayer');
      return layer ? layer.node.children.map((b) => ({ by: b.userId ?? null, said: b.getComponentsInChildren(cc.Label).map((l) => l.string).join(' ') })) : [];
    },
  };
  window.__xd = h;
  const warn = (hook, payload) => { try { window[hook](payload); } catch (e) { /* the page is closing */ } };
  document.addEventListener('securitypolicyviolation', (e) => warn('__xdCsp', { directive: e.effectiveDirective, blocked: String(e.blockedURI).slice(0, 200) }));
  const hook = () => {
    if (!window.cc || !cc._throw || cc._throw.__xd) return;
    const fail = cc._throw;
    cc._throw = function (error) { warn('__xdThrown', String(error && error.stack ? error.stack : error).slice(0, 500)); return fail.apply(this, arguments); };
    cc._throw.__xd = true;
  };
  setInterval(hook, 500);
}

// ------------------------------------------------------------------------------------------------ the recorder
class StepFailed extends Error {}
const rec = {
  startedAt: Date.now(), steps: [], cc30: [], decodeErrors: [], csp: [], pageErrors: [], thrown: [], clientLog: [],
  foreign: [], httpErrors: [], rest: [], sockets: [],
  now() { return Date.now() - this.startedAt; },
  // A step that fails is told and the run goes on: a hand is played in minutes, and the next step says as much as this one.
  step(name, ok, detail) {
    this.steps.push({ name, ok, atMs: this.now(), detail: detail ?? null });
    console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
    return ok;
  },
  must(name, ok, detail) { if (!this.step(name, ok, detail)) throw new StepFailed(name); },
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
    if (Object.values(REST).includes(url.pathname)) {
      const entry = { atMs: rec.now(), path: url.pathname, query: url.search.slice(0, 160), http: response.status(), body: null };
      rec.rest.push(entry);
      response.text().then((text) => { entry.body = text.slice(0, 6_000); }, () => {});
    }
  });
  context.on('weberror', (e) => {
    const stack = String(e.error().stack ?? `${e.error().name}: ${e.error().message}`);
    rec.pageErrors.push({ atMs: rec.now(), text: stack.split('\n').slice(0, 4).join(' | ').slice(0, 600) });
  });
  await context.exposeBinding('__xdThrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__xdCsp', (_, v) => rec.csp.push({ atMs: rec.now(), ...v }));
  await context.addInitScript(installHelpers);
  page.on('websocket', (ws) => {
    const url = new URL(ws.url());
    const socket = { atMs: rec.now(), path: url.pathname, host: url.host, closedAtMs: null };
    rec.sockets.push(socket);
    ws.on('close', () => { socket.closedAtMs = rec.now(); });
    if (url.pathname !== '/socket.io/') return;
    const decoder = createCc30Decoder();
    const hear = (direction) => (frame) => {
      for (const decoded of decoder.push(direction, frame.payload)) {
        if (decoded.kind === 'error') { rec.decodeErrors.push({ atMs: rec.now(), ...decoded }); continue; }
        if (decoded.kind !== 'message') continue;
        rec.cc30.push({ atMs: rec.now(), direction, ev: decoded.ev, ch: decoded.ch ?? null, data: redact(decoded.data) });
      }
    };
    ws.on('framesent', hear('out'));
    ws.on('framereceived', hear('in'));
  });
  page.on('console', (message) => {
    const text = message.text().slice(0, 300);
    if (/panic|NETWORK_PROBLEM|onEnterIdleMode|onEnterDieMode|WTF|FAIL/i.test(text)) rec.clientLog.push({ atMs: rec.now(), type: message.type(), text });
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}
const cc30 = (direction, ev, from = 0) => rec.cc30.filter((m, i) => i >= from && m.direction === direction && m.ev === ev);
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const shot = (page, name) => page.screenshot({ path: path.join(cfg.artifacts, `xidach-${cfg.portal}-${name}.png`) }).catch(() => {});

// Every player frame this socket was sent, whatever carried it: a push, a command's answer, a join, a glt.
function playerFrames(from = 0) {
  const frames = [];
  rec.cc30.forEach((m, i) => {
    if (i < from || m.direction !== 'in' || !m.data || typeof m.data !== 'object') return;
    for (const value of Object.values(m.data)) {
      const state = value && typeof value === 'object' ? (value.data ?? value) : null;
      if (state && state.stateType === 'player') frames.push({ index: i, atMs: m.atMs, ev: m.ev, state });
    }
  });
  return frames;
}
const phaseOf = (state) => Number(String(state.cs).split(':')[0]);
// The sixteen fields of a line (§3.4): what a seat shows of a hand.
const lineOf = (text) => {
  const f = String(text ?? '').split(':');
  return { id: f[0], money: Number(f[4]), host: f[6] === '1', bet: Number(f[7]), stood: f[8] === '1', count: Number(f[9]), cards: (f[10] ?? '').split(';').filter(Boolean), shown: f[11] === '1', score: f[12] ?? '', strength: f[13] ?? '', result: f[14], won: f[15] };
};
const linesOf = (state) => String(state.ps ?? '').split(',').filter(Boolean).map(lineOf);
const dealerOf = (state) => linesOf(state).find((l) => l.host) ?? null;
// Everybody at the table but this player and the dealer: in a run with one player, the guests.
const guestsIn = (state) => linesOf(state).filter((l) => !l.host && l.id !== playerId);
const newest = (from = 0) => { const all = playerFrames(from); return all.length ? all[all.length - 1].state : null; };
const errors = (from = 0) => cc30('in', ERROR, from).flatMap((m) => (Array.isArray(m.data) ? m.data : [m.data])).map((e) => e?.code).filter(Boolean);

// A REAL tap: the finger put on the page at the point the client's own node stands at. Falls back to nothing: no point, no tap, and it says so.
async function tap(page, point) {
  if (!point) return false;
  await page.touchscreen.tap(point.x, point.y);
  return true;
}
const tapButton = async (page, which) => tap(page, await ev(page, (w) => window.__xd.button(w), which));
async function fromMenu(page, which) {
  if (!await until(() => ev(page, () => Boolean(window.__xd.button('menu'))), 15_000)) return 'the menu button is not on screen';
  await tapButton(page, 'menu');
  await page.waitForTimeout(700);
  const point = await until(() => ev(page, (w) => window.__xd.button(w), which), 5_000);
  if (!point) return `the ${which} button is not on the menu`;
  await tap(page, point);
  return 'tapped';
}
// The board ready for a bet: at least `leastMs` of the round's betting left by the server's clock - the frame's own `version`, not the moment the
// phase began, for a seat taken late in the betting is told that phase with little of it left.
async function nextBetting(after, leastMs = 9_000) {
  return until(() => {
    const frames = playerFrames();
    const last = frames[frames.length - 1];
    if (!last || phaseOf(last.state) !== PHASE.betting || !last.state.psId || last.state.psId === after) return null;
    const ends = Number(String(last.state.cs).split(':')[2]);
    return ends - Number(last.state.version) - (rec.now() - last.atMs) >= leastMs ? last.state : null;
  }, 120_000, 100);
}
// One bet by taps: the finger on the box `times` times, and the client's own request - it sends the gate's TOTAL, every 0.3 s.
async function tapBox(page, box, times) {
  const point = await until(() => ev(page, (i) => window.__xd.gatePoint(i), box), 5_000);
  for (let i = 0; point && i < times; i++) {
    await tap(page, point);
    await page.waitForTimeout(120);
  }
  return point;
}
async function inBooks(page, point, gate, total, round) {
  if (!point) return { how: 'the box has no point on screen', total: 0 };
  const booked = await until(() => (gateIn(round, gate) === total ? true : null), 8_000);
  const board = booked ? undefined : await ev(page, () => window.__xd.table());
  return { how: 'tapped on screen', point: { x: Math.round(point.x), y: Math.round(point.y) }, total: gateIn(round, gate), booked: Boolean(booked), board };
}
const layBet = async (page, box, times, gate, round, chip = CHIP) => inBooks(page, await tapBox(page, box, times), gate, chip * times, round);
// The hand played by a finger: RÚT until 16, then DẰN; what the table offers is what is pressed. Every press must be answered.
async function playHand(page, round, from, { stopAt = 16 } = {}) {
  const presses = [];
  const deadline = Date.now() + 40_000;
  while (Date.now() < deadline) {
    const state = newest(from);
    if (!state || state.psId !== round) break;
    const phase = phaseOf(state);
    if (phase > PHASE.draw) break;
    const actions = String(state.ac?.cmds ?? '').split(',');
    if (phase === PHASE.draw && actions.includes('sc')) {
      const mine = lineOf(state.pi);
      const want = bestOf(mine.score) < stopAt && actions.includes('dc') ? 'draw' : 'stand';
      const ready = await until(() => ev(page, (w) => window.__xd.table()[w], want), 8_000, 100);
      if (!ready) { presses.push({ want, how: 'the button never came on screen', score: mine.score }); break; }
      await page.waitForTimeout(250);
      const sentFrom = rec.cc30.length;
      const tapped = await tapButton(page, want);
      const answered = await until(() => cc30('in', STATE_UPDATE, sentFrom)[0] ?? cc30('in', ERROR, sentFrom)[0], 6_000, 50);
      const sent = cc30('out', want === 'draw' ? DRAW : STAND, sentFrom).length;
      presses.push({ want, tapped, sent, answered: answered?.ev ?? null, score: mine.score, cards: mine.count });
      if (!answered || !sent) break;
      if (want === 'stand') break;
      await page.waitForTimeout(900);
      continue;
    }
    await page.waitForTimeout(100);
  }
  return presses;
}
// A round watched to its end: the books', and the frames the page was told it with.
async function endOf(page, round, from) {
  const settled = await until(() => { const r = roundOf(round); return r?.status === SETTLED ? r : null; }, 90_000, 250);
  const finish = await until(() => playerFrames(from).find((f) => f.state.psId === round && phaseOf(f.state) === PHASE.finish)?.state, 30_000);
  const mine = finish ? lineOf(finish.pi) : null;
  const net = settled ? settled.returned - settled.stake - settled.extraDue : null;
  const told = finish?.ws ? Number(Object.fromEntries(String(finish.ws).split(',').map((p) => p.split(':')))[playerId]) : null;
  return { settled, finish: finish ? { ws: finish.ws ?? null, pbrs: finish.pbrs ?? null } : null, mine, net, told };
}
// Nothing of the dealer's hand - its cards, their count of points, a pair bet on them - in any frame of the round before its turn.
function dealerTold(round, from) {
  const early = playerFrames(from).filter((f) => f.state.psId === round && phaseOf(f.state) <= PHASE.draw)
    .map((f) => ({ phase: phaseOf(f.state), dealer: dealerOf(f.state), pbrs: f.state.pbrs ?? null }));
  return { seen: early.length, leaked: early.filter((f) => f.dealer && (f.dealer.cards.length > 0 || f.dealer.score || (f.pbrs && String(f.pbrs).split(';').some((p) => p.startsWith('1|'))))) };
}

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page, first) {
  if (first) await page.goto(cfg.base);
  let lastPress = 0;
  const popup = await until(async () => {
    const s = await ev(page, () => (window.__xd ? { ...window.__xd.state(), token: window.__xd.captchaToken() } : null)).catch(() => null);
    if (s?.loggedIn && s.lobby) return s;
    if (s?.loginSeen && s.token) return s;
    if (s && Date.now() - lastPress > 5_000) {
      const tried = await ev(page, () => window.__xd.pressLogin()).catch(() => null);
      if (tried?.pressed) lastPress = Date.now();
    }
    return null;
  }, 150_000, 250);
  if (!popup) return null;
  if (!popup.loggedIn) {
    await page.waitForTimeout(1_200);
    const token = await ev(page, () => window.__xd.captchaToken());
    await ev(page, ([u, p, c]) => window.__xd.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  }
  const lobby = await until(async () => {
    const s = await ev(page, () => window.__xd.state()).catch(() => null);
    return s?.loggedIn && s.labels.some((l) => digits(l) === gold()) ? s : null;
  }, 60_000, 250);
  await until(() => ev(page, () => window.__xd.pressAt('Canvas/MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 6_000, 500);
  await page.waitForTimeout(800);
  return lobby;
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-xidach', '--note', 'genb-xidach-flow']);
  rec.must('2422\'s switch opened on this run\'s database', switched.length > 0, { switched: switched.slice(0, 160) });
  const browser = await chromium.launch({
    args: [
      '--autoplay-policy=no-user-gesture-required', '--use-gl=swiftshader', '--enable-unsafe-swiftshader', '--ignore-certificate-errors',
      ...(cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`]),
    ],
  });
  try {
    const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true, baseURL: cfg.base });
    context.setDefaultNavigationTimeout(180_000);
    const page = await context.newPage();
    rec.page = page;
    await attach(context, page);
    const lobby = await logIn(page, true);
    const startedWith = gold();
    rec.must('logged in: the lobby, its label the ledger\'s balance', Boolean(lobby), { labels: lobby?.labels ?? null, ledger: startedWith });

    // 2. The tile: the room and its tables.
    const tables = publicTables();
    let from = rec.cc30.length;
    const opened = await ev(page, (id) => window.__xd.openGame(id), TILE);
    const joined = await until(() => cc30('in', JOIN_GAME_RESULT, from)[0], 120_000);
    const room = await until(async () => { const r = await ev(page, () => window.__xd.room()).catch(() => null); return r?.on && r.tables.length === tables.length ? r : null; }, 60_000, 300)
      ?? await ev(page, () => window.__xd.room()).catch(() => null);
    await page.waitForTimeout(1_200);
    await shot(page, 'room');
    rec.must(`the tile ${TILE}: the room on screen, its ${tables.length} tables the books', the player's money the ledger's`,
      Boolean(joined) && room?.on === true && room.quick && room.tables.length === tables.length
      && tables.every((t) => room.tables.some((r) => r.tableId.endsWith(String(t.id)) && r.betAmount === t.stake && r.minAmount === t.entry && r.capacity === t.capacity + 1))
      && digits(room.money) === startedWith,
      { opened, room: { ...room, tables: room?.tables.map((t) => `${t.tableId} ${t.betAmount}/${t.minAmount} ${t.currentSeat}/${t.capacity}`) }, ledger: startedWith });

    // 3. "Chơi nhanh": a seat at the least table.
    from = rec.cc30.length;
    const quick = await tapButton(page, 'quick');
    const seatedTold = await until(() => cc30('in', JOIN_TABLE_RESULT, from)[0], 20_000);
    const board = await until(async () => { const t = await ev(page, () => window.__xd.table()).catch(() => null); return t?.on && t.gates >= 3 && t.menu && !t.waiting ? t : null; }, 30_000, 250)
      ?? await ev(page, () => window.__xd.table()).catch(() => null);
    const seat = seatOf();
    const least = tables.reduce((a, b) => (b.stake < a.stake ? b : a));
    await page.waitForTimeout(1_000);
    await shot(page, 'seated');
    rec.must('"Chơi nhanh" tapped: a seat at the least table, in the books and on screen - the betting boxes and the menu',
      quick && Boolean(seatedTold) && board?.on === true && board.gates >= 3 && board.menu && seat?.table === least.id,
      { quick, told: seatedTold ? { groupId: seatedTold.data?.groupId } : null, board, seat, least });
    const table = seat.table;

    // 4. A round whose dealer busts: the three bets by taps, the hand by taps, the money the settlement's.
    let state = await nextBetting(null);
    rec.must('a round opens for bets', Boolean(state), { psId: state?.psId ?? null });
    let round = state.psId;
    from = rec.cc30.length;
    const ordered = setDealer(table, HAND.busted, null, false);
    const chipReady = await until(async () => { const p = await ev(page, (v) => window.__xd.chipPoint(v), CHIP); return p ? p : null; }, 8_000);
    await tap(page, chipReady);
    const chosen = await until(async () => ((await ev(page, () => window.__xd.chosenChip())) === CHIP ? CHIP : null), 3_000);
    let before = gold();
    // The three boxes first, the books asked afterwards: the betting is 15 s, and a question to the books is a program started.
    const mainPoint = await tapBox(page, 0, 2);
    await until(async () => ((await ev(page, () => window.__xd.table().me))?.bet === 2 * CHIP ? true : null), 3_000, 50);
    const dealerPoint = await tapBox(page, 1, 1);
    await page.waitForTimeout(300);
    const playerPoint = await tapBox(page, 2, 1);
    await page.waitForTimeout(600);
    await shot(page, 'bets');
    const mainBet = await inBooks(page, mainPoint, GATE.main, 2 * CHIP, round);
    const dealerPair = await inBooks(page, dealerPoint, GATE.dealerPair, CHIP, round);
    const playerPair = await inBooks(page, playerPoint, GATE.playerPair, CHIP, round);
    rec.step('the main stake and both pair bets laid by taps: the books hold each gate\'s total, the wallet pays them',
      chosen === CHIP && mainBet.total === 2 * CHIP && dealerPair.total === CHIP && playerPair.total === CHIP && gold() === before - 4 * CHIP
      && cc30('out', BET, from).length >= 1 && cc30('out', SIDE_BET, from).length >= 1 && errors(from).length === 0,
      { chosen, mainBet, dealerPair, playerPair, before, after: gold(), requests: cc30('out', BET, from).map((m) => m.data.betAmount), sides: cc30('out', SIDE_BET, from).map((m) => m.data.bettingDetails), errors: errors(from) });
    const dealt = await until(() => playerFrames(from).find((f) => f.state.psId === round && phaseOf(f.state) === PHASE.deal)?.state, 40_000);
    await page.waitForTimeout(3_800);
    await shot(page, 'dealt');
    const inHand = roundOf(round);
    const held = await ev(page, () => window.__xd.table());
    rec.step('the deal: two cards in the player\'s hand on screen, the books\' own, the dealer\'s face down',
      Boolean(dealt) && lineOf(dealt.pi).cards.length === 2 && held.me?.cards >= 2 && held.drawn >= 4
      && inHand.cards.length >= 2, { told: dealt ? lineOf(dealt.pi) : null, books: { cards: inHand.cards, dealer: inHand.dealer?.length ?? null }, held });
    const presses = await playHand(page, round, from);
    await shot(page, 'played');
    const ended = await endOf(page, round, from);
    await page.waitForTimeout(1_500);
    await shot(page, 'settled');
    const secret = dealerTold(round, from);
    const naturalFirst = presses.length === 0;
    rec.step('the hand played by taps and settled: every press answered, the money told is the books\', the pair bets paid 1 : 15',
      (naturalFirst || presses.every((p) => p.tapped && p.sent === 1 && p.answered === STATE_UPDATE)) && ended.settled !== null
      && ended.told === ended.net && gold() === before + ended.net
      && ended.settled.returned - (ended.settled.returned % CHIP) === ended.settled.returned,
      { ordered, presses, books: ended.settled, told: ended.told, net: ended.net, finish: ended.finish, mine: ended.mine, ledger: gold(), before });
    rec.step('nothing of the dealer\'s hand was told before its turn', secret.seen >= 3 && secret.leaked.length === 0, { frames: secret.seen, leaked: secret.leaked.slice(0, 3) });

    // 5. The dealer's Xì Bàng: the stake lost twice.
    state = await nextBetting(round);
    round = state?.psId;
    from = rec.cc30.length;
    setDealer(table, HAND.doubleAces, null, true);
    before = gold();
    const second = await layBet(page, 0, 3, GATE.main, round);
    const lost = await endOf(page, round, from);
    await page.waitForTimeout(1_500);
    await shot(page, 'double-loss');
    const naturals = lost.settled ? lost.settled.extraDue === 0 : null; // the player's own natural: a tie or a single loss, told as such
    rec.step('a round against a Xì Bàng: the stake and once more, taken once, told as the books hold it',
      second.total === 3 * CHIP && lost.settled !== null && lost.told === lost.net && gold() === before + lost.net
      && (naturals || (lost.net === -6 * CHIP && lost.settled.extraPaid === 3 * CHIP && lost.mine?.result === '-2')),
      { bet: second, books: lost.settled, told: lost.told, mine: lost.mine, before, after: gold() });

    // 6. "Chống non": the table draws for the hand that does nothing.
    from = rec.cc30.length;
    const toSettings = await fromMenu(page, 'settings');
    await until(() => ev(page, () => window.__xd.settings()), 6_000);
    await page.waitForTimeout(600);
    await tap(page, await ev(page, () => window.__xd.settingsPoint('auto')));
    await page.waitForTimeout(500);
    await shot(page, 'settings');
    const picked = await ev(page, () => window.__xd.settings());
    await tap(page, await ev(page, () => window.__xd.settingsPoint('save')));
    const saved = await until(() => cc30('out', AUTO_DRAW, from)[0] && json(`SELECT jsonb_build_object('on', auto_draw, 'score', auto_draw_score) FROM game.xidach_setting WHERE player_id = ${playerId} AND game_id = ${GAME}`), 8_000);
    await ev(page, () => window.__xd.closePopups());
    state = await nextBetting(round);
    round = state?.psId;
    const autoFrom = rec.cc30.length;
    before = gold();
    const third = await layBet(page, 0, 1, GATE.main, round);
    const auto = await endOf(page, round, autoFrom);
    await shot(page, 'auto-drawn');
    const autoScore = auto.mine ? bestOf(auto.mine.score) : 0;
    rec.step('"chống non" on in the settings: the untouched hand is drawn by the table up to the score saved, and settled',
      toSettings === 'tapped' && picked?.on === true && picked.score === 18 && saved?.on === true && saved.score === 18
      && third.total === CHIP && auto.settled !== null && auto.told === auto.net && gold() === before + auto.net
      && (autoScore >= 18 || auto.settled.cards.length === 2 || auto.settled.cards.length === 5),
      { toSettings, picked, saved, bet: third, books: auto.settled, mine: auto.mine, told: auto.told });
    from = rec.cc30.length;
    await fromMenu(page, 'settings');
    await until(() => ev(page, () => window.__xd.settings()), 6_000);
    await page.waitForTimeout(600);
    await tap(page, await ev(page, () => window.__xd.settingsPoint('auto')));
    const off = await until(() => (query(`SELECT auto_draw FROM game.xidach_setting WHERE player_id = ${playerId} AND game_id = ${GAME}`) === 'f' ? 'off' : null), 8_000);
    await ev(page, () => window.__xd.closePopups());
    rec.step('"chống non" off again: the books hold it off', off === 'off', { requests: cc30('out', AUTO_DRAW, from).map((m) => ({ enable: m.data.enable, maxScore: m.data.maxScore })), errors: errors(from) });

    // The guests: the crowd's names beside him, and a cross bet on one of them.
    let crossRounds = 0;
    let crossed = null;
    while (!crossed && crossRounds < 4) {
      crossRounds++;
      state = await nextBetting(round);
      round = state?.psId;
      from = rec.cc30.length;
      before = gold();
      await tapBox(page, 0, 1);
      const open = await until(async () => {
        const frame = newest(from);
        if (!frame || frame.psId !== round || phaseOf(frame) !== PHASE.betting) return null;
        const id = String(frame.sc ?? '').split(':')[0];
        const box = id ? await ev(page, (x) => window.__xd.crossBox(x), id) : null;
        return box ? { id, box } : null;
      }, 13_000, 100);
      if (open) {
        const point = await tapBox(page, open.box, 1);
        await page.waitForTimeout(500);
        await shot(page, 'cross-bet');
        const booked = await until(() => (guestOf(round, open.id)?.cross === CHIP ? true : null), 8_000);
        if (booked) crossed = { ...open, point: { x: Math.round(point.x), y: Math.round(point.y) } };
      }
      await playHand(page, round, from);
      const end = await endOf(page, round, from);
      if (!crossed) continue;
      await shot(page, 'cross-settled');
      const guest = guestOf(round, crossed.id);
      const frames = playerFrames(from).filter((f) => f.state.psId === round);
      const line = (f) => guestsIn(f.state).find((l) => l.id === crossed.id);
      const early = frames.filter((f) => phaseOf(f.state) === PHASE.betting).map(line).filter(Boolean);
      const hidden = frames.map(line).filter((l) => l && !l.shown);
      const last = frames.filter((f) => phaseOf(f.state) === PHASE.finish).map(line)[0] ?? null;
      const finish = frames.find((f) => phaseOf(f.state) === PHASE.finish)?.state;
      const paid = String(finish?.or ?? '').split(',').filter(Boolean).map((r) => ({ id: r.split(':')[0], gate: r.split(':')[1]?.split('|')[0], amount: Number(r.split('|')[1]), won: r.split('|')[2] === 'w' }));
      const isPair = guest?.cards ? guest.cards[0] % 13 === guest.cards[1] % 13 : null;
      const crowd = [...new Set(playerFrames().flatMap((f) => guestsIn(f.state).map((l) => l.id)))];
      const most = Math.max(...playerFrames().map((f) => guestsIn(f.state).length));
      rec.step('the crowd\'s names sit beside the player, a seat always left; one\'s bet shows during the betting, and a cross bet laid on it by a tap is booked',
        guest?.kind === 3 && most >= 1 && most <= 2 && early.some((l) => l.bet === 0) !== early.every((l) => l.bet === 0) && early.at(-1)?.bet === guest.shown && guest.cross === CHIP,
        { seen: crowd.length, atOnce: most, rounds: crossRounds, tapped: crossed, bets: [...new Set(early.map((l) => l.bet))], guest });
      rec.step('the guest\'s cards in no frame before its hand turned over; the cross bet paid by those two cards; its own shown win or loss told, and no coin of its in the books',
        hidden.length > 0 && hidden.every((l) => l.cards.length === 0 && !l.score) && last?.shown === true && last.cards.length === guest.cards.length
        && paid.length === 1 && paid[0].id === crossed.id && paid[0].won === isPair && paid[0].amount === (isPair ? CHIP * (PAIR_PAYS - 1) : CHIP)
        && end.told === end.net && gold() === before + end.net && String(finish?.ws ?? '').split(',').some((w) => w.startsWith(`${crossed.id}:`))
        && guest.ownBets === 0 && guest.entries === 0,
        { hiddenFrames: hidden.length, last, paid, isPair, told: end.told, net: end.net, ws: finish?.ws ?? null, guest });
    }
    if (!crossed) rec.step('a guest to lay a cross bet on, within four rounds', false, { rounds: crossRounds, crowd: guestsIn(newest() ?? {}).length });

    // 7. The page loaded again with cards in hand.
    state = await nextBetting(round);
    round = state?.psId;
    from = rec.cc30.length;
    setDealer(table, HAND.point, 17, false);
    before = gold();
    const fourth = await layBet(page, 0, 2, GATE.main, round);
    const drawing = await until(() => playerFrames(from).find((f) => f.state.psId === round && phaseOf(f.state) === PHASE.draw)?.state, 40_000);
    const reloadFrom = rec.cc30.length;
    await page.reload({ waitUntil: 'domcontentloaded' });
    const again = await logIn(page, false);
    await ev(page, (id) => window.__xd.openGame(id), TILE);
    const back = await until(() => cc30('in', JOIN_GAME_RESULT, reloadFrom)[0], 180_000);
    // A seat nobody watches is kept while it holds a stake and closed as its round is paid: a page back after that finds the room. The books say
    // which of the two it was, never the answer itself - the room told to a player whose stake is still on the table is a fault.
    const late = back !== null && roundOf(round)?.status === SETTLED && seatOf() === null;
    if (late) {
      const paid = roundOf(round);
      const roomLate = await until(async () => { const r = await ev(page, () => window.__xd.room()).catch(() => null); return r?.on && r.tables.length === tables.length ? r : null; }, 60_000, 300);
      await page.waitForTimeout(800);
      await shot(page, 'back-too-late');
      rec.step('the page loaded again with cards in hand, back after the round had ended: the round paid without him, his seat given up, the room with the ledger\'s money',
        fourth.total === 2 * CHIP && Boolean(drawing) && Boolean(again) && back.data?.extendData?.tableId === undefined && roomLate !== null && digits(roomLate.money) === gold()
        && gold() === before + paid.returned - paid.stake - paid.extraPaid,
        { bet: fourth, books: paid, room: roomLate ? { money: roomLate.money } : null, before, after: gold() });
      const sitFrom = rec.cc30.length;
      await tapButton(page, 'quick');
      await until(() => cc30('in', JOIN_TABLE_RESULT, sitFrom)[0], 20_000);
    }
    const boardAgain = await until(async () => { const t = await ev(page, () => window.__xd.table()).catch(() => null); return t?.on && t.menu && !t.waiting ? t : null; }, 45_000, 250)
      ?? await ev(page, () => window.__xd.table()).catch(() => null);
    if (!late) {
      await shot(page, 'back-at-the-table');
      const resumedPhase = back ? phaseOf(playerFrames(reloadFrom)[0]?.state ?? { cs: '-1' }) : null;
      const resumedPresses = await playHand(page, round, reloadFrom);
      const resumed = await until(() => { const r = roundOf(round); return r?.status === SETTLED ? r : null; }, 90_000, 250);
      rec.step('the page loaded again with cards in hand: the tile goes straight back to the table, and the round is settled once',
        fourth.total === 2 * CHIP && Boolean(drawing) && Boolean(again) && back?.data?.extendData?.tableId !== undefined && boardAgain?.on === true
        && resumed !== null && gold() === before + resumed.returned - resumed.stake - resumed.extraPaid,
        { bet: fourth, backAt: back?.data?.extendData?.tableId ?? null, resumedPhase, board: boardAgain, presses: resumedPresses, books: resumed, before, after: gold() });
    }
    state = await nextBetting(round);
    await page.waitForTimeout(500);
    await shot(page, 'the-round-after');

    // 8. A leave asked for with money in the round: no frame offers one then, so the client sends none (kSettingButton._handleLeaveTable). It
    // registers the leave, says so, and asks the server itself on the first frame that offers it, the round paid.
    round = state?.psId;
    from = rec.cc30.length;
    before = gold();
    const fifth = await layBet(page, 0, 1, GATE.main, round);
    const asked = await fromMenu(page, 'leave');
    const noted = await until(async () => { const t = await ev(page, () => window.__xd.toasts()).catch(() => []); return t.length > 0 ? t : null; }, 5_000, 100);
    const early = cc30('out', LEAVE, from).length;
    const lateLeave = await until(() => cc30('in', LEAVE_RESULT, from)[0], 90_000);
    const roomAgain = await until(async () => { const r = await ev(page, () => window.__xd.room()).catch(() => null); return r?.on && r.tables.length === tables.length ? r : null; }, 20_000, 250);
    await page.waitForTimeout(800);
    await shot(page, 'left-after-the-round');
    const fifthBooks = roundOf(round);
    const leaves = cc30('out', LEAVE, from);
    const lastBefore = playerFrames(from).filter((f) => leaves[0] && f.atMs <= leaves[0].atMs).at(-1);
    const askedAt = lastBefore ? { psId: lastBefore.state.psId, phase: phaseOf(lastBefore.state) } : null;
    rec.step('a leave asked for with money in the round: nothing sent, the client says it will leave; once the round has paid it asks by itself, once; the room again, the money the ledger\'s',
      fifth.total === CHIP && asked === 'tapped' && /RỜI BÀN KHI VÁN CHƠI KẾT THÚC/.test((noted ?? []).join(' ')) && early === 0
      && leaves.length === 1 && (askedAt?.psId !== round || askedAt.phase >= PHASE.finish) && errors(from).length === 0
      && Boolean(lateLeave) && fifthBooks?.status === SETTLED && seatOf() === null && roomAgain !== null && digits(roomAgain.money) === gold(),
      { bet: fifth, asked, noted, sentAtOnce: early, leaves: leaves.length, askedAt, errors: errors(from), books: fifthBooks, seat: seatOf(), room: roomAgain ? { money: roomAgain.money } : null, ledger: gold() });

    // 9. A table by its row, and out at once.
    const dearer = tables.filter((t) => t.entry <= gold()).sort((a, b) => b.stake - a.stake)[0];
    from = rec.cc30.length;
    const row = roomAgain?.tables.find((t) => t.tableId.endsWith(String(dearer.id)));
    const rowPoint = row ? await ev(page, (id) => window.__xd.rowPoint(id), row.tableId) : null;
    await tap(page, rowPoint);
    const byRow = await until(() => cc30('in', JOIN_TABLE_RESULT, from)[0], 20_000);
    await until(async () => { const t = await ev(page, () => window.__xd.table()).catch(() => null); return t?.on && !t.waiting ? t : null; }, 20_000, 250);
    await page.waitForTimeout(1_000);
    await shot(page, 'by-row');
    const rowSeat = seatOf();
    const leftByRow = await fromMenu(page, 'leave');
    const out = await until(() => cc30('in', LEAVE_RESULT, from)[0], 20_000);
    const roomThird = await until(async () => { const r = await ev(page, () => window.__xd.room()).catch(() => null); return r?.on ? r : null; }, 20_000, 250);
    rec.step('a table taken by its row and left at once', Boolean(byRow) && rowSeat?.table === dearer.id && leftByRow === 'tapped' && Boolean(out) && roomThird !== null && seatOf() === null,
      { row: row?.tableId ?? null, rowPoint, seat: rowSeat, leftByRow, errors: errors(from) });

    // 10. The popups and the chat, at a table again.
    from = rec.cc30.length;
    await tapButton(page, 'quick');
    await until(() => cc30('in', JOIN_TABLE_RESULT, from)[0], 20_000);
    await until(async () => { const t = await ev(page, () => window.__xd.table()).catch(() => null); return t?.on && t.menu && !t.waiting ? t : null; }, 20_000, 250);
    await page.waitForTimeout(1_000);
    const popups = {};
    for (const which of ['history', 'top', 'guide']) {
      const restFrom = rec.rest.length;
      const how = await fromMenu(page, which);
      const shown = await until(async () => { const p = await ev(page, () => window.__xd.popups()); return p[which] ? p[which] : null; }, 8_000);
      const answer = which === 'guide' ? null : await until(() => rec.rest.slice(restFrom).find((r) => r.path === REST[which] && r.body) ?? null, 8_000);
      await page.waitForTimeout(900);
      popups[which] = { how, shown: which === 'guide' ? Boolean(shown) : await ev(page, (w) => window.__xd.popups()[w], which), http: answer?.http ?? null, answer: answer ? JSON.parse(answer.body) : null };
      await shot(page, `popup-${which}`);
      await ev(page, () => window.__xd.closePopups());
      await page.waitForTimeout(700);
    }
    const latest = popups.history.answer?.data?.resultList?.[0]?.result?.[0] ?? null;
    const gnOf = (n) => digits(n);
    rec.step('the history: the newest round of the player, its bets and cards the books\'',
      popups.history.http === 200 && popups.history.shown !== null && latest !== null && gnOf(latest.gn) === fifthBooks?.gn
      && (latest.bettings ?? latest.betInfos)?.[0]?.betAmount === fifthBooks.stake,
      { how: popups.history.how, http: popups.history.http, latest, books: fifthBooks, words: popups.history.shown?.slice(0, 20) });
    rec.step('the day\'s top winners open with the crowd\'s names on the board, and the rules open', popups.top.http === 200 && popups.guide.shown === true
      && (popups.top.answer?.data?.winners?.length ?? 0) >= 5 && !(popups.top.shown ?? []).join(' ').includes('CHƯA CÓ DỮ LIỆU'),
      { top: { how: popups.top.how, http: popups.top.http, winners: popups.top.answer?.data?.winners?.length ?? null, words: popups.top.shown?.slice(0, 8) }, guide: popups.guide.how });
    from = rec.cc30.length;
    const chat = await ev(page, () => window.__xd.openChat());
    await page.waitForTimeout(800);
    await shot(page, 'chat');
    const line = 'chao ca nha';
    const said = await ev(page, (l) => window.__xd.say(l), line);
    const heard = await until(() => cc30('in', 'chat-message', from).find((m) => String(m.data?.content ?? '').endsWith(line)), 8_000);
    const bubble = await until(async () => (await ev(page, () => window.__xd.bubbles())).find((b) => b.said.includes(line)) ?? null, 4_000, 60);
    rec.step('a chat line out and back, in a bubble at the player\'s seat', said === 'said' && Boolean(heard) && Boolean(bubble), { chat, said, heard: heard?.data?.content ?? null, bubble });
    await ev(page, () => { const c = window.__xd.live('ktChatDialog'); if (c) c.hide(); });

    // 11. Rounds without a bet: the table sends him away.
    from = rec.cc30.length;
    const away = await until(() => cc30('in', LEAVE_RESULT, from)[0], 240_000, 500);
    const why = await until(async () => { const p = await ev(page, () => window.__xd.popups()); return p.message; }, 5_000);
    await shot(page, 'sent-away');
    const roomLast = await until(async () => { const r = await ev(page, () => window.__xd.room()).catch(() => null); return r?.on ? r : null; }, 15_000, 250);
    rec.step('rounds without a bet: the table sends the player away and the room comes back', Boolean(away) && errors(from).includes('0027') && roomLast !== null && seatOf() === null,
      { errors: errors(from), message: why, room: Boolean(roomLast) });

    // The guests' talk: what a table of the crowd says while he plays, each line by somebody who sat with him.
    const crowdLines = cc30('in', 'chat-message').map((m) => String(m.data?.content ?? '')).map((c) => ({ by: c.split(':::')[0], text: c.split(':::').slice(1).join(':::') })).filter((c) => c.by !== playerId);
    const sat = new Set(playerFrames().flatMap((f) => guestsIn(f.state).map((l) => l.id)));
    rec.step('the guests talk at the table: words of their own, each by a name that sat there', crowdLines.length >= 3 && crowdLines.every((c) => sat.has(c.by) && c.text.length > 0 && c.text.length <= 60),
      { lines: crowdLines.length, some: crowdLines.slice(0, 6).map((c) => c.text) });

    // 12. The money.
    const all = books();
    rec.step('the money: the ledger is the books\' rounds, and every transaction of the game sums to zero',
      unbalanced() === 0 && gold() === startedWith - all.stake + all.returned - all.extra && all.rounds === 5 + crossRounds,
      { startedWith, ledger: gold(), books: all, unbalanced: unbalanced() });
  } finally {
    await browser.close();
  }
}

try {
  await main();
} catch (error) {
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `xidach-${cfg.portal}-failed.png`) }).catch(() => {});
  if (!(error instanceof StepFailed)) rec.step('the flow ran to its end', false, { error: String(error?.stack ?? error).slice(0, 700) });
}
const uncaught = [...rec.pageErrors, ...rec.thrown];
const hosts = [...new Set(rec.sockets.map((s) => s.host))];
const tableSockets = rec.sockets.filter((s) => s.path === '/socket.io/');
for (const [name, passed, detail] of [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  ['no uncaught error', uncaught.length === 0, uncaught.slice(0, 5)],
  ['no request to another origin', rec.foreign.length === 0, rec.foreign.slice(0, 5)],
  ['no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5)],
  ['every socket on the site', hosts.every((h) => h === cfg.host), hosts],
  // Of each load the first is the loader's, which asks the wallet and closes as the scene opens the game's own (every Ktek game does so).
  ['the game\'s socket held through each of the page\'s two loads: the loader\'s and the game\'s, no third', tableSockets.length === 4, { opened: tableSockets.length, first: tableSockets.slice(0, 8) }],
  ['every cc30 frame read', rec.decodeErrors.length === 0 && rec.cc30.length > 100, { errors: rec.decodeErrors.slice(0, 5), frames: rec.cc30.length }],
]) rec.step(name, passed, passed ? undefined : detail);
// glt is the client asking for the whole state again, from its panic mode: told, with what it had been waiting on - this machine's load
// makes some of them, a phase the server never announced would make the others.
for (const m of cc30('out', 'glt')) {
  const held = playerFrames().filter((f) => f.atMs <= m.atMs).at(-1);
  const next = playerFrames().find((f) => f.atMs >= m.atMs);
  console.log(`NOTE the client asked for the state again ${Math.round(m.atMs / 1_000)} s in, holding ${held?.state.cs ?? '-'}; the next frame came ${next ? `${next.atMs - m.atMs} ms later, ${next.state.cs}` : 'never'}`);
}
const ok = rec.steps.every((s) => s.ok);
const { page: _page, cc30: messages, ...recorded } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-xidach-flow.json`), JSON.stringify({ portal: cfg.portal, ok, clientCommit: cfg.clientCommit, ...recorded, cc30: messages }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-xidach-flow: ${rec.steps.filter((s) => s.ok).length} of ${rec.steps.length} steps`);
process.exit(ok ? 0 : 1);
