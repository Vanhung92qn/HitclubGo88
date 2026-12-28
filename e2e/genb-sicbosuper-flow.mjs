#!/usr/bin/env node
// Sicbo Super (the lobby's tile ktrng_3932, the game 3407 in the books; docs/cong/go88/HOP-DONG-SICBO-SUPER.md) through a gen B portal's
// client: the released web build, on the site e2e/genb-local.mjs makes (phase sicbosuper-flow), in a phone's Chromium, driven through the
// client's own components. The family's SECOND crowded Ktek table, and the first that speaks the SHORT key dialect: every frame is its own
// event (nlr, tsu, tbr, cbr, pse, pfe, psu) and nothing is nested under state-updated, which is the half of the door 2407's flow does not
// cover.
// 🔴 This client has no table lobby either (Director3932.init sets globalInfo.isNoLobbyMode, MenuOptions3932.js:42-48 again): the tile IS
// the table and leaving it is the portal's lobby. What a player needs is therefore demanded ON SCREEN here (`seen` walks every parent), and
// the bet is laid where a finger would lay it — the point is checked against the client's own polygon before the tap.
//   1. 3407's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer
//      read from the test database); the lobby's balance = the ledger's
//   2. the tile ktrng_3932 opens the SCENE R3932; the cc30 socket on the site (socket.io 2, /socket.io/), client-join-game-request
//      answered `nlr`: the table under its id (52 ceilings, the chip ladder the SERVER sends, the round's md5), the player's own row
//      carrying the wallet the ledger holds, and the seven-field `pi` that keeps the client out of lobby mode
//   3. the board, the chips and the menu button are on the player's screen, and the client asked for no other join
//   4. the table is crowded: guests in the seats, the audience counted, their chips on the gates (the virtual table, display-only)
//   5. a round an operator set to 6-5-4 (Tài): 10,000 on Tài laid by a TAP at the gate's own place on screen — the request naming the
//      player's TOTAL on the gate in whole coins, the frames telling it back the same way (this dialect has no hundredths) —, the books
//      holding the bet, and the settlement paying 2 × 10,000
//   6. the commitment opens with that round: keyR plain (never bracketed), keyI 0, and md5(keyR + key) is the md5 the table carried
//   7. a round an operator set to 1-2-3 (Xỉu): the same 10,000 on Tài comes back with nothing, and the ledger agrees
//   8. Tụ Phú Quý, this version's own: the gates the close raised ride `gb` on the PLAYER's frames, and they are the rows the books wrote
//   9. the guests chat and the client's own box holds the lines; a line of the player's own goes out and comes back
//  10. the popups: the statistics (getLastResult), the player list (getTablePlayers), and from the table's menu the rounds' history
//      (getUserHistory) and the day's top winners (getTopWinnersInfo)
//  11. out by the menu's leave button, answered `lg` naming the command in cId: the portal's lobby, live; then the tile again, mid-round:
//      the table on screen, its snapshot carrying the running round and the stake the player then lays
//  12. the money: the books' settled rounds of this player = the ledger, and every Sicbo transaction sums to zero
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
  console.error('genb-sicbosuper-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=sicbosuper-flow)');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
// The browser maps the site's NAME to the address the run serves it on (genb-local.mjs: the door is https behind the portal's Caddy).
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';

const GAME = 3407;
const TILE = 'ktrng_3932';
const SERVICE = '3932';
// The one public table of this version (SicboSuperWire.TableId): the service id and six digits, no "T" — Dragon's spelling is its own.
const TABLE = SERVICE + '000001';
const STAKE = 10_000;
// Tài, gate 3 of the family's 52 (Games.Sicbo/Gate.cs). Tài never rises with Tụ Phú Quý (GateBonus.SuperChance: 0 for Tài, Xỉu, Chẵn, Lẻ
// and the single faces), so the round's payout is the plain one and step 5 can name the number it expects.
const TAI = 3;
// What the operator sets each round to: 6-5-4 totals 15 and is no triple, so Tài pays 1:2 (Paytable.ReturnMultiple); 1-2-3 totals 6, so
// Tài comes back with nothing.
const WON_DICE = [6, 5, 4];
const LOST_DICE = [1, 2, 3];
// The wire's own names: the SHORT cc30 dialect (Platform.Protocol/Cc30/Cc30Wire.cs, which SicboSuperWire points at line for line).
const JOIN_GAME = 'client-join-game-request';
const BET_REQUEST = 'client-betting-request';
const LEAVE_REQUEST = 'client-leave-table-request';
const CHAT_MESSAGE = 'chat-message';
const JOIN_RESULT = 'nlr';
const TABLE_STATE = 'tsu';
const TABLE_BETTING = 'tbr';
const BET_RESULT = 'cbr';
const SHOW_RESULT = 'pse';
const FINISH = 'pfe';
const LEAVE_GAME_RESULT = 'lg';
// The room view's two joins: a client without a table lobby never sends either.
const TABLE_JOINS = ['client-join-table-with-id-request', 'client-quick-join-table-request'];
// The phases the frames carry in cs = "phase:st:nt" (Games.Sicbo/RoundSchedule.cs SicboPhase).
const PHASE = { start: 0, betting: 1, locked: 2, result: 3, finish: 4 };
// This game's REST routes as the BROWSER asks them: API_URL is "" in the release's app-config.json, so the paths are relative to the page
// and the door rewrites them to /cc30{uri} (deploy/portal/Caddyfile @genbKtekRest, Cc30Rest.Prefix).
const LAST_RESULT = '/history/getLastResult';
const USER_HISTORY = '/history/getUserHistory';
const UPDATE_SETTINGS = '/history/update-settings';
const TOP_WINNERS = `/action/${SERVICE}/getTopWinnersInfo`;
const TABLE_PLAYERS = `/action/${SERVICE}/getTablePlayers`;
const CC30_REST = [LAST_RESULT, USER_HISTORY, UPDATE_SETTINGS, TOP_WINNERS, TABLE_PLAYERS];

// ------------------------------------------------------------------------------------------------ the books
function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-At', '-c', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql (${run.status}): ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
// The round the client numbers "#00000123": the books hold the number alone.
const number = (gn) => Number(String(gn ?? '').replace(/[^0-9]/g, ''));
// What the books hold of this player on one round of this game: its stake, what it was paid back, the status, the dice and the
// commitment as it was written. Super's keyR is PLAIN (SicboVariant.BracketedKeyR is Dragon's alone).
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
    // A steered close lays the operator's dice in die1..3 and keeps the drawn ones in drawn_die1..3 (SicboRoundStore.cs:56-58): the
    // commitment binds to THOSE, which is how a player's recomputed MD5 reveals the steer (RoundDraw.cs:37-43).
    steered: steered === 't', drawn: [Number(w1), Number(w2), Number(w3)],
  };
};
// The gates Tụ Phú Quý raised on a round, as the close wrote them (V1009's game.sicbo_round_rich_gate, written once and never changed):
// "gate:normal:payout:badge,…" by ascending gate — the spelling of `gb` on the wire (SicboSuperFrames.RaisedGates).
const raisedOf = (gn) => query(
  `SELECT coalesce(string_agg(g.gate || ':' || g.normal_payout || ':' || g.payout || ':' || g.badge, ',' ORDER BY g.gate), '')
     FROM game.sicbo_round_rich_gate AS g JOIN game.sicbo_round AS r ON r.id = g.round_id
    WHERE r.game_id = ${GAME} AND r.gn = ${gn}`);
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
// game.admin_set_sicbo_result, which V1008 reads per version: it names the round itself, and only that round's close applies it).
// The two NULLs are the toad's gate and multiplier — Super banks no toad (BonusOdds.Never), so it never names one.
const setResult = (dice) => JSON.parse(query(
  `SELECT game.admin_set_sicbo_result(${GAME}::smallint, ${dice[0]}::smallint, ${dice[1]}::smallint, ${dice[2]}::smallint,
     NULL::smallint, NULL::smallint, 'worker:e2e_sicbosuper', 'genb-sicbosuper-flow')`));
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
// One cc30 answer with its body read (`body` is filled a tick after the entry): what the popup was handed.
const answered = (path_, from) => rec.rest.slice(from).find((r) => r.path === path_ && r.body !== undefined) ?? null;
// 🔴 "gate:coins,…" is read by SPLITTING, never by searching for "3:" — that substring is in "23:10000" too, and the run of
// 2026-12-28 matched a table frame that held no gate 3 at all. Returns the coins on the gate, or null when it is not there.
const onGate = (amounts, gate) => {
  const found = String(amounts ?? '').split(',').map((one) => one.split(':')).find((one) => one[0] === String(gate));
  return found ? Number(found[1]) : null;
};
// Whether a table frame's commitment stands as its phase demands. 🔴 The hash rides the frame only while the round is still
// unrevealed (SicboNarration.Md5: null from ShowResult on), because from the reveal the key itself is out — and Super tells the
// two halves on the player's own `pse`, never on the table's frame. A join meets whichever phase the table is in, so the hash
// can be demanded only of the phases that carry it.
const commitmentStands = (table) => {
  const phase = Number(String(table?.cs ?? '').split(':')[0]);
  if (table?.keyR !== undefined || table?.key !== undefined) return false;
  return phase < PHASE.result ? /^[0-9a-f]{32}$/.test(String(table?.md5)) : table?.md5 === undefined;
};
// 🔴 getTablePlayers answers `players` as a STRING, "eui:name:avatar:coins,…" (SicboSuperRest.TablePlayersData, written by
// SicboSuperFrames.Seats) — not as an array, the way the history and the top do. Counts the rows of one.
const rowsOf = (answer, key) => {
  if (!answer || !answer.body) return null;
  try {
    const text = JSON.parse(answer.body)?.data?.[key];
    return typeof text === 'string' ? text.split(',').filter((one) => one.length > 0).length : null;
  } catch { return null; }
};
const listOf = (answer, key) => {
  if (!answer || !answer.body) return null;
  try {
    const parsed = JSON.parse(answer.body);
    const list = parsed?.data?.[key] ?? parsed?.[key];
    return Array.isArray(list) ? list : null;
  } catch { return null; }
};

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
    // 🔴 A raw touch emit must carry a real event: these nodes also hold a cc.Button, whose own _onTouchEnded reads
    // event.stopPropagation() and threw on an emit with no argument (the run of 2026-12-28).
    touchEnd(node) {
      if (!node) return false;
      const event = new cc.Event.EventTouch([], true);
      event.type = cc.Node.EventType.TOUCH_END;
      event.target = node;
      event.currentTarget = node;
      node.emit(cc.Node.EventType.TOUCH_END, event);
      return true;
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
    // ---- the lobby's tile. Sicbo Super is no mini game either: its tile loads the scene R3932 through MiniGameNode's registered node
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

    // ---- the game itself. Unlike 3998 this bundle keeps no global: its director IS a scene component, GameDirector3932 (a
    // BTStateMachine3932 on the node that carries every other piece as a property), so it is found by class name.
    director() { return this.live('GameDirector3932'); },
    // The client's own model of the table (GameDirector3932.getTableData → GameWriter3932): what IT believes, beside the wire.
    writer() { const d = this.director(); return d && typeof d.getTableData === 'function' ? d.getTableData() : null; },
    compo() {
      const d = this.director();
      const boxes = d && typeof d.getBettingBoxes === 'function' ? d.getBettingBoxes() : null;
      const node = boxes && boxes.node ? boxes.node : boxes;
      const c = this.cls('CompoBet3932');
      return node && c ? node.getComponent(c) : null;
    },
    holder() { const d = this.director(); return d && typeof d.getChipSelector === 'function' ? d.getChipSelector() : null; },
    buttons() { const d = this.director(); return d && typeof d.getButtonHolder === 'function' ? d.getButtonHolder() : null; },
    menu() { const d = this.director(); return d && typeof d.getMenuOption === 'function' ? d.getMenuOption() : null; },
    // The table as the client holds it: the round it is in, the commitment it was given, the ceilings, the chips, the crowd and the money.
    table() {
      const w = this.writer();
      if (!w) return null;
      const seats = w.getArrayPlayers ? w.getArrayPlayers().filter((p) => p) : [];
      const chips = w._rangeOfBets ? [].concat(w._rangeOfBets).map(Number) : [];
      return {
        setUp: Boolean(w._mxa),
        gn: w._currPlaySessionNum ?? null,
        phase: typeof w._currState === 'number' && w._currState >= 0 ? w._currState : null,
        md5: w.getMD5 ? w.getMD5() : null,
        key: w.getKeyResult ? w.getKeyResult() : null,
        // 🔴 The writer KEEPS mxa as the string the wire sent ("1:limit,2:limit,…", GameWriter3932.js:700-704 and :1037-1041);
        // only the copy it hands the board is the parsed map. Counting the keys of the string counts its characters.
        ceilings: typeof w._mxa === 'string' ? w._mxa.split(',').length : (w._mxa ? Object.keys(w._mxa).length : 0),
        chips,
        seats: seats.length,
        atTable: Number(w.totalPlayer || 0),
        tableBds: w.mapTotalAmountByGates ? Object.keys(w.mapTotalAmountByGates).length : 0,
        mine: { ...(w.mapTotalAmountByGateOfCtxPlayer || {}) },
        raised: (w.getLastGateBonus ? w.getLastGateBonus() : []) || [],
        history: w.getResultHistory ? (w.getResultHistory() || []).length : 0,
        lastResult: w.getLastGameResult ? w.getLastGameResult() : null,
      };
    },
    // What of the table is on the player's screen: the board's 52 gates, the chips to bet with, and the button that opens the menu.
    onScreen() {
      const compo = this.compo();
      const holder = this.holder();
      const menu = this.menu();
      const boxes = (compo && compo.listBetBoxes) || [];
      const chips = holder && holder.MAP_CHIP_BY_ID ? Object.keys(holder.MAP_CHIP_BY_ID).map((k) => holder.MAP_CHIP_BY_ID[k]) : [];
      return {
        gates: boxes.filter((b) => b && this.seen(b)).length,
        chips: chips.filter((c) => c && this.seen(c)).length,
        menu: Boolean(menu && menu.btnMenu && this.seen(menu.btnMenu)),
        waiting: this.all('BTWaiting3932').some((w) => w.isValid && this.seen(w.node))
          || this.all('LoadingScreen3932').some((w) => w.isValid && this.seen(w.node)),
      };
    },

    // ---- where a finger goes. The engine hands a touch to the board in DESIGN coordinates and the board asks its camera for the world
    // point (BTCompoBet3932.js:168-181), so a CSS point of the page is turned around the same way and then put to the client's OWN test,
    // _getBetBoxByTouchLocation, before anything is tapped. A point that does not resolve to the gate is never tapped.
    _canvasRect() {
      const canvas = (window.cc && cc.game && cc.game.canvas) || document.getElementById('GameCanvas');
      return canvas ? canvas.getBoundingClientRect() : null;
    },
    _cssOf(world, camera, rect) {
      const screen = new cc.Vec2(0, 0);
      camera.getWorldToScreenPoint(world, screen);
      const view = cc.view;
      const dpr = view._devicePixelRatio || window.devicePixelRatio || 1;
      const vp = view._viewportRect;
      return {
        x: rect.left + (screen.x * view._scaleX + vp.x) / dpr,
        y: rect.top + rect.height - (screen.y * view._scaleY + vp.y) / dpr,
      };
    },
    _worldOf(css, camera, rect) {
      const view = cc.view;
      const dpr = view._devicePixelRatio || window.devicePixelRatio || 1;
      const vp = view._viewportRect;
      const location = cc.v2(
        ((css.x - rect.left) * dpr - vp.x) / view._scaleX,
        ((rect.top + rect.height - css.y) * dpr - vp.y) / view._scaleY);
      const world = new cc.Vec2(0, 0);
      camera.getScreenToWorldPoint(location, world);
      return world;
    },
    // A point of the PAGE where a tap lands on this gate, by the client's own reckoning; null when none does.
    gatePoint(gate) {
      const compo = this.compo();
      const rect = this._canvasRect();
      if (!compo || !rect || !compo.camera) return null;
      const box = compo._getBetBoxById(Number(gate));
      if (!box || !this.seen(box)) return null;
      const camera = compo.camera;
      const lands = (point) => compo._getBetBoxByTouchLocation(this._worldOf(point, camera, rect)) === box;
      const middle = this._cssOf(box.convertToWorldSpaceAR(cc.v2(0, 0)), camera, rect);
      if (lands(middle)) return { ...middle, where: 'the middle of the box' };
      // A concave gate (the board's rings) has its middle outside itself: walk the box's own bounding square instead.
      const area = box.getBoundingBoxToWorld();
      const corners = [this._cssOf(cc.v2(area.xMin, area.yMin), camera, rect), this._cssOf(cc.v2(area.xMax, area.yMax), camera, rect)];
      const x0 = Math.min(corners[0].x, corners[1].x);
      const x1 = Math.max(corners[0].x, corners[1].x);
      const y0 = Math.min(corners[0].y, corners[1].y);
      const y1 = Math.max(corners[0].y, corners[1].y);
      for (let y = y0 + 1; y <= y1; y += 2) {
        for (let x = x0 + 1; x <= x1; x += 2) {
          if (lands({ x, y })) return { x, y, where: 'a point of the box the client resolves to it' };
        }
      }
      return null;
    },
    // The chip a tap would choose: its node, so the test can tap it where it stands. The ladder is the server's (rob).
    chipPoint(value) {
      const holder = this.holder();
      if (!holder || !holder.MAP_CHIP_VALUE_BY_IDX) return null;
      const index = Object.keys(holder.MAP_CHIP_VALUE_BY_IDX).find((k) => Number(holder.MAP_CHIP_VALUE_BY_IDX[k]) === Number(value));
      if (index === undefined) return null;
      const node = holder.MAP_CHIP_BY_ID ? holder.MAP_CHIP_BY_ID[index] : null;
      if (!node || !this.seen(node)) return null;
      const rect = this._canvasRect();
      const camera = cc.Camera.findCamera ? cc.Camera.findCamera(node) : null;
      if (!rect || !camera) return null;
      return { ...this._cssOf(node.convertToWorldSpaceAR(cc.v2(0, 0)), camera, rect), index: Number(index) };
    },
    chosenChip() {
      const store = this.director() && this.director().getDataStore ? this.director().getDataStore() : null;
      const info = store && store.getCurrentChipInfo ? store.getCurrentChipInfo() : null;
      return info ? Number(info.chipValue) : null;
    },
    // The chip chosen the way the scroll list chooses it (ChipSelector3932.setupListChips binds "click" on each item to onBetSelected).
    chooseChip(value) {
      const holder = this.holder();
      if (!holder || !holder.MAP_CHIP_VALUE_BY_IDX) return 'no chip selector';
      const index = Object.keys(holder.MAP_CHIP_VALUE_BY_IDX).find((k) => Number(holder.MAP_CHIP_VALUE_BY_IDX[k]) === Number(value));
      if (index === undefined) return `no chip of ${value}`;
      const node = holder.MAP_CHIP_BY_ID ? holder.MAP_CHIP_BY_ID[index] : null;
      if (node) node.emit('click'); else holder.onBetSelected(Number(index));
      return this.chosenChip() === Number(value) ? 'chosen' : 'the holder kept another chip';
    },
    // One gate bet the way a touch bets it: the pair the engine's own TOUCH_START / TOUCH_END handlers call
    // (BTCompoBet3932.js:168-207), the throttle and isDisableAllBets included. Used only where a real tap found no point.
    betByHand(gate) {
      const compo = this.compo();
      if (!compo) return 'no board';
      const box = compo._getBetBoxById(Number(gate));
      if (!box) return `no box for gate ${gate}`;
      if (!this.seen(box)) return 'the box is not on screen';
      if (compo.isDisableAllBets) return 'the board takes no bet now';
      compo._touchStart(box);
      compo._touchEnd(box);
      return 'sent';
    },

    // ---- the table's menu (MenuOptions3932): the button slides the bar in, whose buttons are the ways out of the table and to its lists.
    openMenu() {
      const menu = this.menu();
      if (!menu) return 'no menu';
      if (menu.isShowing) return 'open';
      if (!this.seen(menu.btnMenu)) return 'the menu button is not on screen';
      menu.btnMenu.emit('click');
      return 'pressed';
    },
    pressMenu(which) {
      const menu = this.menu();
      if (!menu) return 'no menu';
      const node = { leave: menu.btnLeaveRoom, history: menu.btnHistory, top: menu.btnRank, info: menu.btnGameInfo }[which];
      if (!node) return `no ${which} button`;
      if (!this.seen(node)) return `the ${which} button is not on screen`;
      node.emit('click');
      return 'pressed';
    },

    // ---- the board's own buttons (ButtonHolder3932): the statistics panel and the player list, each with its own REST call.
    openStatistics() {
      const b = this.buttons();
      if (!b || !b.btnAnalytics) return 'no statistics button';
      if (!this.seen(b.btnAnalytics)) return 'the statistics button is not on screen';
      b.btnAnalytics.emit('click');
      return 'opened';
    },
    openPlayers() {
      const b = this.buttons();
      if (!b || !b.btnGroupPlayer) return 'no player button';
      if (!this.seen(b.btnGroupPlayer)) return 'the player button is not on screen';
      b.btnGroupPlayer.emit('click');
      return 'opened';
    },
    openChat() {
      const b = this.buttons();
      if (!b || !b.btnChat) return 'no chat button';
      if (!this.seen(b.btnChat)) return 'the chat button is not on screen';
      b.btnChat.emit('click');
      return 'opened';
    },
    // 🔴 The line is typed into the box and sent the way a phone sends it: the keyboard's return key, which the EditBox turns into
    // `editing-return` → _onEditReturn → _sendChat (ChatPopup3932.js:418-421). The send button beside it only works where the scene
    // set `isSFX` (:115-123), so it is pressed when it is live and the return key stands in otherwise — both are the player's own.
    say(line) {
      const popup = this.all('ChatPopup3932').filter((c) => c && c.isValid).find((c) => this.seen(c.node)) || null;
      if (!popup || !popup.messInput) return 'no chat box';
      popup.messInput.string = line;
      popup.messInput.node.emit('text-changed');
      if (popup.isSFX && popup.btnSend && this.seen(popup.btnSend)) {
        popup.btnSend.emit('click');
        return 'said';
      }
      popup.messInput.node.emit('editing-return');
      return 'said';
    },
    chat() {
      const w = this.writer();
      const popup = this.all('ChatPopup3932').filter((c) => c && c.isValid).find((c) => this.seen(c.node)) || null;
      const item = this.cls('ChatItem3932');
      // The lines on screen: _listChatItem holds the prefab NODES, and each one's text is two labels of its ChatItem3932
      // (senderChat, chatContent; ChatPopup3932.js:199-228).
      const words = (node) => {
        if (!node) return '';
        const own = node.getComponent(cc.Label);
        if (own) return String(own.string || '');
        const inside = node.getComponentInChildren(cc.Label);
        return inside ? String(inside.string || '') : '';
      };
      return {
        held: ((w && w.listChatMessage) || []).map((m) => String(m && m.content ? m.content : '').slice(0, 80)),
        shown: popup && popup._listChatItem && item
          ? popup._listChatItem.filter((n) => n && n.active).map((n) => {
            const c = n.getComponent(item);
            return c ? `${words(c.senderChat)} ${words(c.chatContent)}`.trim() : '';
          }).filter((s) => s.length > 0)
          : [],
      };
    },
    // The box slides out over 0.35 s and only then goes quiet (ChatPopup3932.js:250-272), so this is asked until it is gone. Its
    // own way out is btnHide on TOUCH_END (:129-134).
    closeChat() {
      const popup = this.all('ChatPopup3932').filter((c) => c && c.isValid).find((c) => this.seen(c.node) && c.isOpenChat) || null;
      if (!popup) return 'closed';
      if (popup.btnHide) this.touchEnd(popup.btnHide);
      else if (typeof popup._hidePanelChat === 'function') popup._hidePanelChat();
      return 'closing';
    },
    popups() {
      const shown = (name) => {
        const all = this.all(name).filter((p) => p && p.isValid);
        const up = all.find((p) => this.seen(p.node)) || null;
        return { of: all.length, seen: Boolean(up), opacity: up ? up.node.opacity : null };
      };
      return {
        statistic: shown('PopupAnalytic3932'), users: shown('PopupListUser3932'),
        history: shown('PopupHistory3932'), top: shown('PopupTopWinners3932'),
      };
    },
    // Each list has its own way out: btnClose on "click" (PopupHistory3932.js:100-104, PopupTopWinners3932.js:13-17,
    // PopupAnalytic3932.js:163-167) or btnHide on TOUCH_END (BTPopupListUser3932.js:54-58).
    closeList(name) {
      const popup = this.all(name).filter((p) => p && p.isValid).find((p) => this.seen(p.node)) || null;
      if (!popup) return 'closed';
      if (popup.btnClose) popup.btnClose.emit('click');
      else if (popup.btnHide) this.touchEnd(popup.btnHide);
      else if (typeof popup.hide === 'function') popup.hide();
      else return 'no way out of the list';
      return 'closing';
    },
  };
  window.__sbs = h;
  const warn = (hook, payload) => { try { window[hook](payload); } catch (e) { /* the page is closing */ } };
  document.addEventListener('securitypolicyviolation', (e) => warn('__sbsCsp', { directive: e.effectiveDirective, blocked: String(e.blockedURI).slice(0, 200) }));
  const fail = (window.cc && cc._throw) || null;
  if (fail) cc._throw = function (error) { warn('__sbsThrown', String(error && error.stack ? error.stack : error).slice(0, 400)); return fail.apply(this, arguments); };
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
      // and an empty list is exactly what keeps a popup shut.
      if (CC30_REST.includes(url.pathname)) {
        response.text().then((text) => { entry.body = text.slice(0, 2_000); }, () => { entry.body = null; });
      }
    }
  });
  context.on('weberror', (e) => {
    const stack = String(e.error().stack ?? `${e.error().name}: ${e.error().message}`);
    rec.pageErrors.push({ atMs: rec.now(), text: stack.split('\n').slice(0, 3).join(' | ').slice(0, 400), where: stack.split('\n').filter((l) => /^\s+at /.test(l)).slice(0, 4).join(' | ').slice(0, 600) });
  });
  await context.exposeBinding('__sbsThrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__sbsCsp', (_, v) => rec.csp.push({ atMs: rec.now(), ...v }));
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
// 🔴 The SHORT dialect: every frame is its OWN event and its payload is the frame — there is no state-updated to unwrap and no
// table id or service id to index by (Cc30Wire; contract §3).
const cc30 = (direction, ev, from = 0) => rec.cc30.filter((m, i) => i >= from && m.direction === direction && m.ev === ev);
const ofRound = (ev, gn, from = 0) => cc30('in', ev, from).map((m) => m.data).filter((d) => d && number(d.gn) === gn);
const ev_ = (page, fn, arg) => page.evaluate(fn, arg);
const table = (page) => ev_(page, () => window.__sbs.table());
const shot = (page, name) => page.screenshot({ path: path.join(cfg.artifacts, `sicbosuper-${cfg.portal}-${name}.png`) }).catch(() => {});

// A REAL tap: the finger where the client's own polygon says the gate is. Falls back to the pair the engine's touch handlers call, and
// says which it was — a step reads `how`, so a fallback is never silent.
async function tapGate(page, gate, from) {
  const point = await ev_(page, (g) => window.__sbs.gatePoint(g), gate);
  if (point) {
    await page.touchscreen.tap(point.x, point.y);
    if (await until(() => cc30('out', BET_REQUEST, from)[0], 3_000, 100)) return { how: 'tapped on screen', point };
  }
  const byHand = await ev_(page, (g) => window.__sbs.betByHand(g), gate);
  return { how: point ? `tapped, nothing went out; then by hand: ${byHand}` : `no point on screen; by hand: ${byHand}`, point, byHand };
}
async function takeChip(page, value) {
  const point = await ev_(page, (v) => window.__sbs.chipPoint(v), value);
  if (point) {
    await page.touchscreen.tap(point.x, point.y);
    const chosen = await until(async () => ((await ev_(page, () => window.__sbs.chosenChip())) === value ? 'chosen' : null), 3_000, 100);
    if (chosen) return { how: 'tapped on screen', point };
  }
  return { how: `by hand: ${await ev_(page, (v) => window.__sbs.chooseChip(v), value)}`, point };
}
// A button of the table's menu, as a player reaches it: the menu opened, then the button once the bar has slid in.
async function fromMenu(page, which) {
  const opened = await until(async () => { const r = await ev_(page, () => window.__sbs.openMenu()); return r === 'pressed' || r === 'open' ? r : null; }, 20_000, 500);
  if (!opened) return 'the menu does not open';
  await shot(page, `menu-${which}`);
  return (await until(async () => ((await ev_(page, (w) => window.__sbs.pressMenu(w), which)) === 'pressed' ? 'pressed' : null), 10_000, 250))
    ?? await ev_(page, (w) => window.__sbs.pressMenu(w), which);
}
// The table as the tile brings it: on the wire, in the client's hands, and on the screen.
async function throughTheTile(page) {
  const from = rec.cc30.length;
  const opened = await ev_(page, (id) => window.__sbs.openGame(id), TILE);
  const joined = await until(() => cc30('in', JOIN_RESULT, from)[0], 150_000);
  const seated = await until(async () => { const t = await table(page).catch(() => null); return t?.setUp && t.phase !== null ? t : null; }, 90_000);
  // The layer fades in behind the scene's own curtain; what counts is that it ends up in front of the player.
  const screen = await until(async () => {
    const s = await ev_(page, () => window.__sbs.onScreen()).catch(() => null);
    return s && s.gates === 52 && s.chips >= 1 && s.menu && !s.waiting ? s : null;
  }, 30_000, 500) ?? await ev_(page, () => window.__sbs.onScreen()).catch(() => null);
  return { opened, body: joined?.data ?? null, seated, screen, joins: rec.cc30.slice(from).filter((m) => m.direction === 'out' && TABLE_JOINS.includes(m.ev)).length };
}
const isOnScreen = (screen) => screen?.gates === 52 && screen.chips >= 1 && screen.menu === true;

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page) {
  await page.goto(cfg.base);
  let lastPress = 0;
  const presses = [];
  const popup = await until(async () => {
    const s = await ev_(page, () => (window.__sbs ? { ...window.__sbs.state(), token: window.__sbs.captchaToken() } : null)).catch(() => null);
    if (s?.loginSeen && s.token) return s;
    if (s && Date.now() - lastPress > 5_000) {
      const tried = await ev_(page, () => window.__sbs.pressLogin()).catch(() => null);
      if (tried?.pressed) { presses.push({ auth: tried.auth }); lastPress = Date.now(); }
    }
    return null;
  }, 150_000, 250);
  rec.step('boot: the login popup with a captcha', Boolean(popup), { presses });
  await page.waitForTimeout(1_200);
  const token = await ev_(page, () => window.__sbs.captchaToken());
  const pressed = await ev_(page, ([u, p, c]) => window.__sbs.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  const before = gold();
  const lobby = await until(async () => {
    const s = await ev_(page, () => window.__sbs.state()).catch(() => null);
    return s?.loggedIn && s.labels.some((l) => digits(l) === before) ? s : null;
  }, 60_000);
  rec.step('logged in: the lobby, its label the ledger\'s balance', pressed === 'pressed' && Boolean(lobby), { labels: lobby?.labels ?? null, ledger: before });
  const closed = await until(() => ev_(page, () => window.__sbs.pressAt('Canvas/MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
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

// One round played whole: an operator's set result for it, the chip taken and the gate tapped, then the settlement.
// `expectedMultiple` is what one coin on Tài comes back as (§5: 2 when it wins, 0 when it does not).
async function playRound(page, dice, expectedMultiple, label) {
  const opened = await nextBetting(page);
  if (!opened) return { label, betting: null };
  const gn = number(opened.gn);
  const set = setResult(dice);
  const from = rec.cc30.length;
  const ledgerBefore = gold();
  const chip = await takeChip(page, STAKE);
  const laid = await tapGate(page, TAI, from);
  const request = await until(() => cc30('out', BET_REQUEST, from)[0], 20_000);
  // 🔴 This dialect tells the money in WHOLE coins both ways (SicboSuperFrames.Coins; Dragon's hundredths are its own), and
  // betAmount is the player's TOTAL on the gate for the round, not what is added.
  const took = await until(() => ofRound(BET_RESULT, gn, from).find((d) => onGate(d.pbds, TAI) !== null), 20_000);
  const inTheBooks = await until(() => (staked(gn, TAI) === STAKE ? true : null), 25_000);
  const onTheTable = await until(() => ofRound(TABLE_BETTING, gn, from).find((d) => (onGate(d.tbds, TAI) ?? 0) >= STAKE), 25_000);
  const settled = await until(() => (roundOf(gn)?.status === 3 ? roundOf(gn) : null), 150_000, 500);
  const shown = await until(() => ofRound(SHOW_RESULT, gn, from)[0], 30_000);
  const finish = await until(() => ofRound(FINISH, gn, from).find((d) => d.dr), 30_000);
  // 🔴 A pfe carries no player row by design (SicboSuperNarrator.PlayerFrame): the wallet the client draws comes on its own event
  // after the settlement commits, so the money is proven against THAT.
  const wallet = await until(() => cc30('in', 'wallet-updated', from).map((m) => m.data).reverse()
    .find((d) => Number(d.amount) === gold()), 30_000);
  return {
    label, gn, set, chip: chip.how, laid: laid.how, point: laid.point ?? null, request: request?.data ?? null,
    pbds: took?.pbds ?? null, ttbam: took?.ttbam ?? null, tbds: onTheTable?.tbds ?? null, inTheBooks: Boolean(inTheBooks),
    round: settled,
    shown: shown ? { dr: shown.dr, keyR: shown.keyR, keyI: shown.keyI, key: shown.key, gb: shown.gb ?? null } : null,
    // `hasMn` and not `mn`: the frame carries NO player row at all (SicboSuperNarrator.PlayerFrame), and a missing field read
    // back as null cannot be told from a field that is there holding null.
    finish: finish ? { dr: finish.dr, brs: finish.brs ?? null, wam: finish.wam ?? null, hasMn: 'mn' in finish, gwrs: finish.gwrs ?? null, gb: finish.gb ?? null } : null,
    wallet: wallet ? { amount: Number(wallet.amount), available: Number(wallet.availableAmount) } : null,
    ledgerBefore, ledgerAfter: gold(), due: STAKE * expectedMultiple,
  };
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-sicbosuper', '--note', 'genb-sicbosuper-flow']);
  rec.step('3407\'s switch opened on this run\'s database', switched.length > 0, { switched: switched.slice(0, 200) });

  const browser = await chromium.launch({
    args: [
      '--autoplay-policy=no-user-gesture-required', '--use-gl=swiftshader', '--enable-unsafe-swiftshader', '--ignore-certificate-errors',
      ...(cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`]),
    ],
  });
  try {
    const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true, baseURL: cfg.base });
    const page = await context.newPage();
    // This machine runs several of these lanes at once: the first paint of a bundle-heavy client under that load takes well past
    // Playwright's own 30 s.
    context.setDefaultNavigationTimeout(180_000);
    rec.page = page;
    await attach(context, page);
    const startedWith = await logIn(page);

    // 2-3. The tile: the scene, at its table.
    const entered = await throughTheTile(page);
    const { body, seated } = entered;
    await shot(page, 'table');
    // The player's own row is under the external user id the answer itself names (userInfo.mdu.eui): the join answers the table under
    // its id and the player under theirs, and nothing under the service id.
    const me = String(body?.userInfo?.mdu?.eui ?? '');
    const mine = me && body ? body[me] : null;
    const shownTable = body?.[TABLE] ?? null;
    const pi = String(mine?.pi ?? '').split(':');
    rec.step(`the tile ${TILE}: the scene R3932, and ${JOIN_GAME} answered ${JOIN_RESULT} — the table under its id with 52 ceilings, the chip ladder the server sends and the round's md5, and the player's own row with the wallet the ledger holds`,
      body?.userInfo?.tableId === TABLE && Boolean(shownTable) && body[SERVICE] === undefined
      && String(shownTable.mxa).split(',').length === 52
      && String(shownTable.rob) === '1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000'
      && commitmentStands(shownTable)
      && String(shownTable.gv) === '1.0.0'
      && Number(shownTable.tableAmountMultiplier) === 1 && Number(shownTable.playerAmountMultiplier) === 1
      && Number(mine?.mn) === startedWith
      // 🔴 pi has SEVEN fields with a zero where uenv is read, or BTDirector leaves isNoLobbyMode false and the client draws a lobby
      // menu with no way out of the table (contract §6.2).
      && pi.length === 7 && pi[4] === '0' && pi[0] === me
      && Boolean(seated) && seated.ceilings === 52 && seated.chips.includes(STAKE)
      && gold() === startedWith,
      {
        opened: entered.opened, tableId: body?.userInfo?.tableId ?? null, gc: body?.gc ?? null, me,
        rob: shownTable?.rob ?? null, md5: shownTable?.md5 ?? null, cs: shownTable?.cs ?? null, gv: shownTable?.gv ?? null,
        pi: mine?.pi ?? null, mn: mine?.mn ?? null, ceilings: seated?.ceilings ?? null, chips: seated?.chips ?? null, ledger: gold(),
      });
    rec.step('the player SEES it: the 52 gates, the chips and the menu button on screen, and the client asked for no other join',
      isOnScreen(entered.screen) && entered.joins === 0, { screen: entered.screen, tableJoins: entered.joins });

    // 4. The crowd at the table (the virtual table: display only, no row and no money of theirs in the books).
    const crowded = await until(async () => {
      const t = await table(page);
      return t && t.seats >= 2 && t.atTable >= 2 && t.tableBds > 0 ? t : null;
    }, 150_000, 500);
    await shot(page, 'crowd');
    rec.step('the table is crowded: guests in its seats, the audience counted, their chips on its gates',
      Boolean(crowded) && crowded.seats >= 2 && crowded.atTable >= crowded.seats && crowded.tableBds >= 1,
      { seats: crowded?.seats ?? null, atTable: crowded?.atTable ?? null, gatesWithChips: crowded?.tableBds ?? null });

    // 5-6. A round the operator set to 6-5-4: Tài comes back twofold, and the commitment opens with it.
    const won = await playRound(page, WON_DICE, 2, 'Tài wins');
    await shot(page, 'won');
    rec.step(`a round set to ${WON_DICE.join('-')}: ${STAKE} on Tài laid by a tap on the board, the books holding it, and the settlement paying it back twofold`,
      won.chip.includes('chosen') || won.chip.includes('tapped')
      // The gate goes out as a NUMBER here (bt-betting-gate3932.js:151-154 sends the box's betId, which CompoBet3932 set from the
      // gate list), and betAmount is the player's TOTAL on the gate.
      && String(won.request?.bettingDetails?.[0]?.type) === String(TAI) && won.request.bettingDetails[0].betAmount === STAKE
      && won.pbds === `${TAI}:${STAKE}` && Number(won.ttbam) === STAKE && won.inTheBooks
      && onGate(won.tbds, TAI) >= STAKE
      && won.round?.stake === STAKE && won.round?.returned === won.due
      && won.round?.dice.join('-') === WON_DICE.join('-')
      && won.wallet?.amount === won.ledgerAfter && won.finish?.hasMn === false
      && won.ledgerAfter === won.ledgerBefore - STAKE + won.due,
      won);

    // The commitment is the OPEN's and is never rewritten: a round the operator steers keeps the keyR of the dice it drew, so the md5
    // the table showed before the bets opens with those and not with the board's — the steer a player can see (Commitment,
    // RoundDraw.cs:37-43). 🔴 Super's keyR is PLAIN "d-d-d": the brackets are Dragon's own spelling, and keyI 0 means what the client
    // shows and copies is keyR + "|" + key — exactly the string the family hashed.
    const opens = won.round
      ? crypto.createHash('md5').update(`${won.round.keyR}|${won.round.key}`, 'utf8').digest('hex') : null;
    rec.step('the commitment opens with that round: a plain keyR of the dice drawn at the open, spliced at 0, and md5(keyR + "|" + key) is the md5 the table carried before the bets',
      won.round?.keyR === won.round?.drawn.join('-') && won.round.key.length === 37
      && won.round.steered === true && opens === won.round.md5
      && won.shown?.keyR === won.round.keyR && Number(won.shown?.keyI) === 0 && won.shown?.key === `|${won.round.key}`,
      { keyR: won.round?.keyR ?? null, drawn: won.round?.drawn ?? null, laid: won.round?.dice ?? null, steered: won.round?.steered ?? null, md5: won.round?.md5 ?? null, opens, shown: won.shown });

    // 7. A round the operator set to 1-2-3: the same bet comes back with nothing.
    const lost = await playRound(page, LOST_DICE, 0, 'Tài loses');
    await shot(page, 'lost');
    rec.step(`a round set to ${LOST_DICE.join('-')}: the same ${STAKE} on Tài comes back with nothing, and the ledger agrees`,
      lost.round?.stake === STAKE && lost.round?.returned === 0
      && lost.round?.dice.join('-') === LOST_DICE.join('-')
      // Nothing came back, so the finish frame's win table is empty and its gross is 0.
      && String(lost.finish?.brs ?? '') === '' && Number(lost.finish?.wam ?? 0) === 0
      && lost.ledgerAfter === lost.ledgerBefore - STAKE,
      lost);

    // 8. Tụ Phú Quý, this version's own: the gates the close raised ride `gb` on the PLAYER's frames — never on tsu (contract §7) —
    // and they are the rows the close wrote. Tài cannot rise (GateBonus.SuperChance), so neither round above was paid by one; what is
    // demanded here is that wire and books tell the SAME raised gates, whichever rounds drew them.
    const raised = [won, lost].map((r) => ({
      gn: r.gn, wire: String((r.finish?.gb ?? r.shown?.gb) ?? ''), books: raisedOf(r.gn),
    }));
    rec.step('Tụ Phú Quý: the gates the close raised ride gb on the player\'s own frames, and they are the rows the books wrote',
      raised.every((r) => r.wire === r.books) && raised.some((r) => r.books.length > 0)
      && raised.every((r) => r.books.split(',').filter(Boolean).every((gate) => {
        const [id, normal, payout, badge] = gate.split(':').map(Number);
        return id >= 1 && id <= 52 && !(id >= 33 && id <= 38) && payout > normal && [1, 2, 3].includes(badge);
      })),
      raised);

    // 9. The chat: the guests' lines and one of the player's own.
    const fromChat = rec.cc30.length;
    const chatOpened = await ev_(page, () => window.__sbs.openChat());
    await page.waitForTimeout(1_500);
    const line = `siêu ${Math.floor(Math.random() * 1e6)}`;
    // The box takes the line and the client sends nothing while it is asking for the table again (the panic mode a phase told late
    // puts it in): the player types it once more, and so does this.
    const written = () => cc30('out', CHAT_MESSAGE, fromChat).length > 0;
    let said = null;
    for (let go = 0; go < 4 && !written(); go++) {
      said = await ev_(page, (l) => window.__sbs.say(l), line);
      await until(written, 4_000, 200);
    }
    const mineSaid = await until(() => cc30('in', CHAT_MESSAGE, fromChat).find((m) => String(m.data?.content ?? '').endsWith(line)), 30_000);
    const guests = await until(() => {
      const heard = cc30('in', CHAT_MESSAGE, fromChat).filter((m) => !String(m.data?.content ?? '').endsWith(line));
      return heard.length ? heard : null;
    }, 150_000, 1_000);
    const box = await ev_(page, () => window.__sbs.chat());
    await shot(page, 'chat');
    rec.step('the guests talk at the table and the client\'s own box holds the lines, the player\'s own among them',
      chatOpened === 'opened' && said === 'said' && Boolean(mineSaid) && (guests?.length ?? 0) >= 1
      && box.held.some((l) => l.endsWith(line)) && box.held.length >= 2
      && box.shown.length >= 2 && box.shown.some((l) => l.endsWith(line)),
      { said, mine: mineSaid?.data?.senderName ?? null, guests: guests?.length ?? 0, held: box.held.length, shown: box.shown.slice(-4) });

    // 10. The popups at the table: the statistics and the player list, each with its own REST call. The chat box goes first — it covers
    // the right of the board, and a popup opened under it would be on screen with nothing to see.
    const chatClosed = await until(async () => ((await ev_(page, () => window.__sbs.closeChat())) === 'closed' ? 'closed' : null), 15_000, 500);
    const restBefore = rec.rest.length;
    const statistics = await ev_(page, () => window.__sbs.openStatistics());
    const lastResult = await until(() => answered(LAST_RESULT, restBefore), 30_000);
    await page.waitForTimeout(1_200);
    const shownStatistic = await ev_(page, () => window.__sbs.popups());
    await shot(page, 'statistics');
    const players = await ev_(page, () => window.__sbs.openPlayers());
    const tablePlayers = await until(() => answered(TABLE_PLAYERS, restBefore), 30_000);
    await page.waitForTimeout(1_200);
    const shownPlayers = await ev_(page, () => window.__sbs.popups());
    await shot(page, 'players');
    rec.step('the table\'s popups: the statistics (getLastResult) and the player list (getTablePlayers), each shown and answered 200',
      chatClosed === 'closed' && statistics === 'opened' && players === 'opened'
      && lastResult?.http === 200 && tablePlayers?.http === 200
      // 🔴 The chart of 3932 is fed by getLastResult and reads data.resultList (PopupAnalytic3932.js:293-311 → onParseStatisticChartData):
      // the bundle declares history/getStatisticHistory and never asks it (docs/cong/go88/HOP-DONG-SICBO-SUPER.md §3).
      && (listOf(lastResult, 'resultList')?.length ?? 0) >= 2 && (rowsOf(tablePlayers, 'players') ?? 0) >= 1
      && shownStatistic.statistic.seen === true && shownPlayers.users.seen === true,
      {
        chatClosed, statistics, players,
        lastResult: { http: lastResult?.http ?? null, rounds: listOf(lastResult, 'resultList')?.length ?? null },
        tablePlayers: { http: tablePlayers?.http ?? null, players: rowsOf(tablePlayers, 'players') },
        shownStatistic: shownStatistic.statistic, shownPlayers: shownPlayers.users,
        statisticHistoryAsked: rec.rest.filter((r) => r.path === '/history/getStatisticHistory').length,
      });

    // The lists the table's menu opens: this player's rounds, then the day's top winners — each read while it is the one up.
    const history = await fromMenu(page, 'history');
    const userHistory = await until(() => answered(USER_HISTORY, restBefore), 30_000);
    await page.waitForTimeout(1_500);
    const afterHistory = await ev_(page, () => window.__sbs.popups());
    await shot(page, 'history');
    await until(async () => ((await ev_(page, () => window.__sbs.closeList('PopupHistory3932'))) === 'closed' ? 'closed' : null), 15_000, 500);
    const top = await fromMenu(page, 'top');
    const topWinners = await until(() => answered(TOP_WINNERS, restBefore), 30_000);
    await page.waitForTimeout(1_500);
    const afterTop = await ev_(page, () => window.__sbs.popups());
    await shot(page, 'top');
    await until(async () => ((await ev_(page, () => window.__sbs.closeList('PopupTopWinners3932'))) === 'closed' ? 'closed' : null), 15_000, 500);
    rec.step('the menu\'s lists: the player\'s history (getUserHistory) and the day\'s top winners (getTopWinnersInfo), each shown and answered 200',
      history === 'pressed' && top === 'pressed' && userHistory?.http === 200 && topWinners?.http === 200
      // The two rounds this player settled, and the 20 racers of its top (V1010) with the player's own day among them.
      && (listOf(userHistory, 'resultList')?.length ?? 0) >= 1 && (listOf(topWinners, 'winners')?.length ?? 0) >= 1
      && afterHistory.history.seen === true && afterTop.top.seen === true,
      {
        history, top,
        userHistory: { http: userHistory?.http ?? null, rounds: listOf(userHistory, 'resultList')?.length ?? null },
        topWinners: { http: topWinners?.http ?? null, winners: listOf(topWinners, 'winners')?.length ?? null },
        popups: { history: afterHistory.history, top: afterTop.top },
      });

    // 11. Out by the menu's leave button. Mid-betting, with no bet of this player's in the running round: the client leaves outright
    // instead of registering the leave for the close (the branch a player with money on the table takes).
    await nextBetting(page);
    const fromBack = rec.cc30.length;
    const left = await fromMenu(page, 'leave');
    const leftResult = await until(() => cc30('in', LEAVE_GAME_RESULT, fromBack)[0], 30_000);
    const lobbyAgain = await until(async () => {
      const s = await ev_(page, () => window.__sbs.state()).catch(() => null);
      return s?.lobby && s.labels.some((l) => digits(l) === gold()) ? s : null;
    }, 90_000, 500);
    await shot(page, 'lobby');
    rec.step(`out by the menu's leave button: ${LEAVE_REQUEST} answered ${LEAVE_GAME_RESULT} naming the command in cId, and the portal's lobby live with the ledger's balance`,
      left === 'pressed' && leftResult?.data?.serviceId === SERVICE && String(leftResult?.data?.cId ?? '').length > 0
      && Boolean(lobbyAgain),
      { left, leftResult: leftResult?.data ?? null, labels: lobbyAgain?.labels ?? null, ledger: gold() });

    // Back in by the tile: the join carries the snapshot of the running round, and the stake the player then lays stands in it.
    const back = await throughTheTile(page);
    const running = back.body?.[TABLE] ?? null;
    await shot(page, 'table-again');
    const again = await nextBetting(page);
    const fromBet = rec.cc30.length;
    const chipAgain = await takeChip(page, STAKE);
    const betAgain = await tapGate(page, TAI, fromBet);
    const gnAgain = number(again?.gn);
    const heldAgain = await until(() => (staked(gnAgain, TAI) === STAKE ? true : null), 25_000);
    const snapshot = await until(() => ofRound(BET_RESULT, gnAgain, fromBet).find((d) => onGate(d.pbds, TAI) !== null), 25_000);
    await shot(page, 'again');
    rec.step('back in by the tile, mid-round: the table on screen again, its snapshot the running round with the results before it (rh), and the stake the player then lays stands in it',
      isOnScreen(back.screen) && back.joins === 0 && typeof running?.gn === 'string' && running.cs !== undefined
      && commitmentStands(running) && String(running.mxa).split(',').length === 52
      // 🔴 rh is plain result types here, oldest first, with no ";" tail: the panel beside the board reads lhr instead
      // (SicboSuperFrames.ResultHistory).
      && typeof running.rh === 'string' && /^(\d+,)*\d+$/.test(running.rh) && running.rh.split(',').length >= 2
      && Boolean(again) && Boolean(heldAgain) && Boolean(snapshot) && snapshot.pbds === `${TAI}:${STAKE}`,
      {
        opened: back.opened, screen: back.screen,
        running: running ? { gn: running.gn, cs: running.cs, md5: running.md5, rh: running.rh, lhr: running.lhr ?? null, ceilings: String(running.mxa).split(',').length } : null,
        gn: gnAgain, chip: chipAgain.how, laid: betAgain.how, pbds: snapshot?.pbds ?? null,
      });

    // That round settles too, so the whole run's money is the books' own.
    const lastRound = await until(() => (roundOf(gnAgain)?.status === 3 ? roundOf(gnAgain) : null), 150_000, 500);
    rec.step('the round bet in on coming back settles as well', Boolean(lastRound), lastRound);

    // 12. The money.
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
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `sicbosuper-${cfg.portal}-failed.png`) }).catch(() => {});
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
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-sicbosuper-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, clientCommit: cfg.clientCommit, ...recorded, cc30: messages,
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-sicbosuper-flow`);
process.exit(ok ? 0 : 1);
