#!/usr/bin/env node
// Tây Du Ký (the client's gid 218, the game 606 in the books; docs/cong/go88/HOP-DONG-SLOT-LON.md §4) through a gen B portal's client: the
// patched web build, on the site e2e/genb-local.mjs makes (phase tayduky-flow), in a phone's Chromium held landscape, driven through the
// client's own components (a button pressed by running its prefab clickEvents and emitting its click, as e2e/genb-bigslot-flow.mjs presses one).
//   1. 606's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer read
//      from the test database); the lobby's balance = the ledger's
//   2. the lobby's tile vgs_218: the bundle slottayduky and its scene; 1300 sent to slotMachinePlugin with gid 218 (SRH:20-26), answered by
//      1300 carrying Js, three rows — the scene opens on its room chooser and AVGChooseRooms.setJackpotRoom reads t[0..2].J (ACR:52-58)
//   3. the room of 100 chosen (onClickRoom "100", AVGC:507-525): the stake = the row's b, the jackpot label = the ledger's pool of 100
//   4. a winning spin as an operator orders it — five Kings on the middle row, line 1: 1302 sent {aid:1, b:100, gid:218, ls:0..19}
//      (SRH:34-46), answered with mX = what the spin paid in the books; the machine stops; the win label = mX, the balance label = the
//      ledger; no X2 is offered (this machine has no gamble: the x2 button stays shut)
//   5. a losing spin, ordered: mX = 0, the books' paid 0, the ledger = before − 2,000
//   6. the gift round, ordered (four Bonus symbols): the round opens with rate 1 and three items, each touched in turn pays its b2 × the
//      stake (AVGM:52-84), the round's total = the books' bonus_won, and it closes itself
//   7. the player leaves — the top bar's back brings the room chooser back (AVGChooseRooms.onclickBack), the chooser's own back leaves
//      (AVGController.onClickBack) — and comes back through the tile: the scene again, 1300 answered again with its three rows, the
//      balance label = the ledger
//   8. the settings' bet history (vgs_218): rows, as many as the books hold on its page — the winning spin's with its 20 lines, line 1
//      paid and no tag; the gift round's tagged "Kích Hoạt Bonus Game" —, and the winning spin's detail pressed and shown
// Every step demands no CSP violation, no uncaught error (the client's own throws, through cc._throw, among them), no request to another
// origin, no HTTP 5xx, every socket on the site.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { chromium, devices } from 'playwright';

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
  console.error('genb-tayduky-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
// The build the site serves, as genb-local.mjs read it (build-info.json's commit, its table of sha256): LD1 is excused on it alone.
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';
// LD1, the login's defect of these Go88 builds (Go88 VA-CLIENT, "Vá LD1"; not this game's): after each USER_INFO the client asks
// logDeviceURL + "?fg=…" with the key "", the page asks itself, and GameHTTPManager's onreadystatechange throws on JSON.parse of the
// release's index.html. The same table and the same narrow excuse as e2e/genb-bigslot-flow.mjs's: excused only whole — one page error of
// that signature per HTML answer under "/?fg=", at most one per cmd 100 — and only on the build and table named. Kept in step with it;
// with the fix built, both go.
const LOG_DEVICE_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['go88 6c6370ff743a35dac7c4a40afffb798a3c06b984', 'cab7c1177d72e13667e86792be807c147ff132b0dfe90cd9de70a218c4bc289e'],
]);
// JP1, the lobby's defect of the builds that do not carry "Vá JP" yet (Go88 VA-CLIENT "Vá JP — hũ sảnh không ném lỗi khi khung hũ thiếu
// Thần Tài", commit 7aa7b1547, Hitclub 6121d0047; not this game's): logged in, LobbyViewController.onUpdateJackPot (LVC:1086-1088) calls
// JackpotsNode.onUpdateJackPotMini, which reads t[204].length unguarded, so a jackpot frame carrying no Thần Tài row throws and the
// lobby's labels never run. The patch is in the client sources and in no release yet. Excused only whole — one error of that signature
// per jackpot frame, and no frame of the run carried a 204 row — and only on the build and table named. With the fix built, this goes.
const LOBBY_JACKPOT_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['hitclub d92db989d23bd4e17460c962812fc1b98b264a9a', '241d60eefef3c916596352bd9ee6c8015ea740249a3d21aff90e5138962227e1'],
]);
const GAME = 606;
const GID = 218;
const STAKE = 100;
const LINES = 20;
const ROOM = '100'; // the room chooser's customEventData of the 100 room (SlotTayDuKy.fire)
// Five Kings on the middle row — line 1 of this machine, the middle one (lid 0): 150 line stakes, a big win (TayDuKyMachineTests, the
// grid TayDuKyKings of SocketGatewayTests.TayDuKy.cs). Row 0 is the top one, as the client's line table reads it.
const KINGS = [6, 7, 8, 6, 7, 9, 9, 9, 9, 9, 6, 7, 8, 6, 7];
// Nothing three long from the left on any of the twenty lines (TayDuKyBlank).
const BLANK = [6, 7, 8, 6, 7, 6, 7, 8, 6, 7, 6, 7, 8, 6, 7];
// Four Bonus symbols: the gift round opens (TayDuKyGifts).
const GIFTS = [13, 7, 8, 13, 7, 6, 7, 13, 6, 7, 6, 7, 8, 6, 13];
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
// The pool of a stake as a player is shown it — its SlotJackpot account (kind 28, owned by the pool), its seed at the least: what a pop
// pays (SlotPoolReader.cs:25).
const pool = (stake) => Number(query(`SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.slot_pool AS p LEFT JOIN ledger.account AS a ON a.kind = 28 AND a.owner_id = p.id WHERE p.game_id = ${GAME} AND p.stake = ${stake}`));
const spinOf = (sid) => {
  const [paid, bonus, jackpot, totalBet] = query(`SELECT won + bonus_won + jackpot_won, bonus_won, jackpot_won, total_bet FROM game.slot_spin WHERE id = ${Number(sid)}`).split('|').map(Number);
  return { paid, bonus, jackpot, totalBet };
};
// An operator's order (game.slot_force, as the admin's page writes it).
const order = (symbols) => query(`INSERT INTO game.slot_force (game_id, player_id, symbols, created_by) VALUES (${GAME}, ${playerId}, ARRAY[${symbols.join(',')}]::smallint[], 'e2e-tayduky')`);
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
  const h = {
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
    // What cc.Button does when a tap ends on it: its prefab's clickEvents, then 'click' on its node.
    press(button) {
      if (!button || !this.seen(button.node) || !button.enabledInHierarchy || !button.interactable) return false;
      cc.Component.EventHandler.emitEvents(button.clickEvents, new cc.Event.EventCustom('touchend', true));
      button.node.emit('click', button);
      return true;
    },
    pressAt(path) {
      const s = this.scene();
      const b = s && s.getComponentsInChildren(cc.Button).find((x) => this.pathOf(x.node) === path);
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
    // lobby's own banners open a game (BannerController.ts:56: dataLobby.onClickIConGame(null, id)) — e2e/genb-flow.mjs's openGame.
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
    // /api/user/auth asking for a captcha (CaptchaManager.data.auth > 0, its needAuth; -1 before it is asked, 0 after a reset). A popup
    // opened before decides once, at its start(), that it needs no captcha (PopupDangNhap.checkNeedShowCaptcha) and keeps no captcha box —
    // e2e/genb-flow.mjs's pressLogin, the same shape (docs/cong/hitclub/VA-CLIENT.md, package X e2e).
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
    // ---- Tây Du Ký: its scene's controller (T682/AVGController.ts), never AVGController.getInstance() — that makes one when none is.
    avg() { return this.live('AVGController'); },
    tayDuKy() {
      const t = this.avg();
      if (!t) return null;
      const rooms = t.nodeChooseRoom;
      return {
        inGame: Boolean(t.isInGameAvenger), rolling: Boolean(t.rollerCtrl && t.rollerCtrl.rolling), bet: t.currentBet,
        rows: t.jackpotInfor ? t.jackpotInfor.length : 0, jackpot: t.jackpotLabel ? t.jackpotLabel.string : null,
        win: t.winLabel ? t.winLabel.string : null, money: t.lblUserMoney ? t.lblUserMoney.string : null,
        total: t.totalLabel ? t.totalLabel.string : null, betLabel: t.betLabel ? t.betLabel.string : null,
        roomsShown: Boolean(rooms && rooms.node && this.seen(rooms.node)),
        roomJackpots: rooms ? [rooms.lblJP100, rooms.lblJP1K, rooms.lblJP10K].map((l) => (l ? l.string : null)) : null,
        spinnable: Boolean(t.spinNode && t.spinNode.getComponent(cc.Button).interactable) && !t.hasBigWin && !t.hasJackPot && !t.hasMiniGame,
        // checkBigWin fades the overlay out and never deactivates it (AVGC:646-653), so "seen" — not active — is what a player has.
        bigWin: Boolean(t.bigWinAminNode && this.seen(t.bigWinAminNode)), hasBigWin: Boolean(t.hasBigWin),
        popShown: Boolean(t.jackPot && t.jackPot.active), freeSpins: t.freeSpins, hasMiniGame: Boolean(t.hasMiniGame),
        // This machine offers no gamble, so the client's X2 button never opens (TayDuKyWire: Gamble always null).
        x2Button: Boolean(t.x2Button && t.x2Button.interactable), x2Playing: Boolean(t.isMiniGameX2),
      };
    },
    room(data) { return this.pressHandler('onClickRoom', data); },
    spin() { const t = this.avg(); return t ? this.press(t.spinNode.getComponent(cc.Button)) : false; },
    // Leaving takes two presses, as the scene is built: the top bar's backButton (AVGChooseRooms.onclickBack, no customEventData)
    // brings the room chooser back, and only the chooser's own btnBack (AVGController.onClickBack) unsubscribes and loads the lobby.
    toRooms() { return this.pressHandler('onclickBack', ''); },
    back() { return this.pressHandler('onClickBack'); },
    // ---- the gift round (T682/AVGMinigameController.ts): six baskets, three of them touched in turn, each paying its item's b2 × the stake.
    gifts() {
      const t = this.avg();
      const m = t && t.minigameCtrl;
      if (!m) return null;
      return {
        open: Boolean(m.bgNode && m.bgNode.active), logo: Boolean(m.logoNode && m.logoNode.active),
        total: m.totalRewardLabel ? m.totalRewardLabel.string : null,
        finished: Boolean(m.finishedNotififyNode && m.finishedNotififyNode.active),
        finishedMoney: m.finishedMoneyLabel ? m.finishedMoneyLabel.string : null,
        baskets: m.listItem ? m.listItem.length : 0,
        items: (t.wonMNGItems || []).map((x) => ({ id: x.id, rate: x.rate })), money: t.minigameMoney, rate: t.multiRate,
      };
    },
    // A basket, touched as a finger ends on it: the listener AVGMinigameController.openMinigame put on the node (AVGM:54).
    giftPick(i) {
      const t = this.avg();
      const m = t && t.minigameCtrl;
      const node = m && m.listItem && m.listItem[i];
      if (!node || !node.activeInHierarchy) return false;
      node.emit(cc.Node.EventType.TOUCH_END);
      return true;
    },
    // ---- the bet history: the settings popup (AVGPopUpSetting) and its button; the cells (TableCellLSC_Slot).
    settings() { return this.pressHandler('onClickSetting'); },
    betHistoryOpen() { return this.pressHandler('onClickLSC'); },
    cells(name) {
      // lbChiTiet keeps the prefab's own placeholder and is left inactive when the row has no tag (TableCellLSC_Slot:49): a row with
      // no pop, no gift round and no free spins shows none, so what a player reads is the string only while the node is active.
      return this.all(name).filter((c) => c.isValid && this.seen(c.node)).map((c) => ({
        id: c.lbPhienId ? c.lbPhienId.string : null, detail: c.lbChiTiet && c.lbChiTiet.node.active ? c.lbChiTiet.string : null,
        numLines: c.lbSoLine ? c.lbSoLine.string : null, won: c.lbTienThang ? c.lbTienThang.string : null, stake: c.lbTongCuoc ? c.lbTongCuoc.string : null,
        lines: c.lines ? [...c.lines] : null, jpWL: c.jpWL ? [...c.jpWL] : null, wls: c.wls ? [...c.wls] : null,
        detailButton: Boolean(c.btnChiTiet && c.btnChiTiet.activeInHierarchy),
      }));
    },
    // The detail of the row whose session is id: its own button (handler clickButtonDetail).
    pressDetail(name, id) {
      const cell = this.all(name).find((c) => c.isValid && this.seen(c.node) && String(c.lbPhienId.string) === String(id));
      if (!cell) return 'no row';
      return this.pressHandler('clickButtonDetail', undefined, cell.node) ? 'pressed' : 'no detail button';
    },
    detailShown(view) {
      const c = this.cls(view);
      const v = c && c.Instance;
      return v && v.isValid ? { shown: Boolean(v.nodeRollerDetail && v.nodeRollerDetail.active), lines: v.lines ? [...v.lines] : null, text: v.lblChiTiet ? v.lblChiTiet.string : null } : null;
    },
    closeView(view) {
      const c = this.cls(view);
      const v = c && c.Instance;
      if (!v || !v.isValid) return 'none';
      if (typeof v.onClickClose === 'function') { v.onClickClose(); return 'closed'; }
      v.node.destroy();
      return 'destroyed';
    },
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
  startedAt: Date.now(), steps: [], frames: [], toasts: [], csp: [], pageErrors: [], thrown: [], foreign: [], httpErrors: [], rest: [], htmlAnswers: [],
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
    return { type: Array.isArray(frame) ? frame[0] : null, plugin: Array.isArray(frame) && typeof frame[2] === 'string' ? frame[2] : null, cmd: body && typeof body.cmd === 'number' ? body.cmd : null, body };
  } catch {
    return { text: '(not JSON)' };
  }
}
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
    if (url.pathname.startsWith('/api/')) rec.rest.push({ atMs: rec.now(), path: url.pathname, query: url.search, http: response.status() });
  });
  // where: the stack's own frames, past a message that may run over lines (a JSON.parse of HTML) — an error is known by where it was thrown.
  context.on('weberror', (e) => {
    const stack = String(e.error().stack ?? `${e.error().name}: ${e.error().message}`);
    rec.pageErrors.push({ atMs: rec.now(), text: stack.split('\n').slice(0, 3).join(' | ').slice(0, 400), where: stack.split('\n').filter((l) => /^\s+at /.test(l)).slice(0, 4).join(' | ').slice(0, 600) });
  });
  await context.exposeBinding('__slotToast', (_, message) => rec.toasts.push({ atMs: rec.now(), at: Date.now(), message }));
  await context.exposeBinding('__slotThrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__slotCsp', (_, v) => rec.csp.push({ atMs: rec.now(), ...v }));
  await context.addInitScript(installHelpers);
  page.on('websocket', (ws) => {
    const socket = new URL(ws.url()).pathname;
    const host = new URL(ws.url()).host;
    ws.on('framesent', (f) => rec.frames.push({ at: Date.now(), socket, host, direction: 'sent', ...parseFrame(f.payload) }));
    ws.on('framereceived', (f) => rec.frames.push({ at: Date.now(), socket, host, direction: 'received', ...parseFrame(f.payload) }));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}
// The slot's frames on the mini socket: what the client sent to slotMachinePlugin, and what it was told for gid 218.
const slotFrames = (direction, cmd, from = 0) => rec.frames.slice(from).filter((f) => f.socket === '/ws/mini' && f.direction === direction && f.cmd === cmd
  && (direction === 'sent' ? f.plugin === 'slotMachinePlugin' && f.body?.gid === GID : f.body?.gid === GID));
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const slot = (page) => ev(page, () => window.__slot.tayDuKy());

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page) {
  await page.goto(cfg.base);
  // The login popup: the client's own after boot, or the loading scene's login button pressed once the client holds the captcha check's
  // answer (pressLogin), again every 5 s while none shows. Each press is logged with the client's auth at that moment.
  let lastPress = 0;
  const presses = [];
  const popup = await until(async () => {
    const s = await ev(page, () => (window.__slot ? { ...window.__slot.state(), token: window.__slot.captchaToken() } : null)).catch(() => null);
    if (s?.loginSeen && s.token) return s;
    if (s && Date.now() - lastPress > 5_000) {
      const tried = await ev(page, () => window.__slot.pressLogin()).catch(() => null);
      if (tried?.pressed) {
        presses.push({ auth: tried.auth });
        lastPress = Date.now();
      }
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
  const closed = await until(() => ev(page, () => window.__slot.pressAt('MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
  console.log(`NOTE the phishing warning ${closed ? 'closed' : 'did not show'}`);
  await page.waitForTimeout(1_000);
}

// The tile pressed, the scene opened and its 1300 answered with three rows of jackpot — all the room chooser reads.
async function openTayDuKy(page, label) {
  const from = rec.frames.length;
  const tile = await until(() => ev(page, () => { const o = window.__slot.openGame('vgs_218'); return o === 'no tile' ? null : o; }).catch(() => null), 30_000, 1_000);
  const shown = await until(async () => { const s = await slot(page).catch(() => null); return s?.inGame && s.rows === 3 ? s : null; }, 180_000, 500);
  const asked = slotFrames('sent', 1300, from)[0];
  const answered = slotFrames('received', 1300, from)[0];
  return { label, tile, shown, asked: asked?.body ?? null, answered: answered?.body ?? null, from };
}

// The room of 100 chosen: the chooser closes, the stake is the row's b and the jackpot label runs up to the pool.
async function chooseRoom(page) {
  const picked = await until(() => ev(page, (data) => window.__slot.room(data), ROOM), 20_000, 500);
  const expected = pool(STAKE);
  // The label runs up to the pool (runAnimationMoneyWithColom, 0.7 s): read once it holds it.
  const label = await until(async () => { const s = await slot(page); return !s.roomsShown && s.bet === STAKE && digits(s.jackpot) === expected ? s : null; }, 15_000);
  return { picked, expected, label };
}

// A spin through the spin button, its 1302 answered and the machine stopped; what the books hold of it.
async function spinThrough(page, label) {
  const ready = await until(async () => { const s = await slot(page); return s.spinnable && !s.rolling ? s : null; }, 30_000);
  const from = rec.frames.length;
  const before = gold();
  const pressed = await ev(page, () => window.__slot.spin());
  const sent = await until(() => slotFrames('sent', 1302, from)[0], 10_000);
  const told = await until(() => slotFrames('received', 1302, from)[0], 15_000);
  const stopped = await until(async () => { const s = await slot(page); return !s.rolling ? s : null; }, 20_000);
  const books = told?.body?.sid ? spinOf(told.body.sid) : null;
  return { ready: Boolean(ready), pressed, from, before, sent: sent?.body ?? null, told: told?.body ?? null, stopped, books, label };
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-tayduky', '--note', 'genb-tayduky-flow']);
  rec.step('606\'s switch opened on this run\'s database', switched.length > 0);
  const browser = await chromium.launch({
    headless: env.E2E_HEADED !== '1',
    executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
  });
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  const page = await context.newPage();
  rec.page = page;
  await attach(context, page);
  const wanted = Array.from({ length: LINES }, (_, i) => i);
  try {
    // 1, 2.
    await logIn(page);
    const open = await openTayDuKy(page, 'first');
    await page.screenshot({ path: path.join(cfg.artifacts, `tayduky-${cfg.portal}-rooms.png`) });
    rec.step('the tile vgs_218: the scene on its room chooser; 1300 sent to slotMachinePlugin with gid 218, answered with Js, three rows',
      Boolean(open.tile) && Boolean(open.shown) && Boolean(open.asked) && open.answered?.Js?.length === 3 && Array.isArray(open.answered?.lss)
      && open.shown.roomsShown,
      { tile: open.tile, sent: open.asked, answered: open.answered, rooms: open.shown.roomJackpots });

    // 3.
    const room = await chooseRoom(page);
    await page.screenshot({ path: path.join(cfg.artifacts, `tayduky-${cfg.portal}-open.png`) });
    rec.step('the room of 100: the chooser closed, the stake 100, the jackpot label = the ledger\'s pool of 100',
      Boolean(room.picked) && Boolean(room.label),
      { picked: room.picked, pool: room.expected, screen: room.label ?? await slot(page) });

    // 4. Five Kings, ordered.
    order(KINGS);
    const kings = await spinThrough(page, 'kings');
    const winLabel = await until(async () => { const s = await slot(page); return digits(s.win) === kings.told?.mX ? s : null; }, 20_000);
    const moneyLabel = await until(async () => { const s = await slot(page); return digits(s.money) === gold() ? s : null; }, 20_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `tayduky-${cfg.portal}-kings.png`) });
    rec.step('a winning spin of five Kings: 1302 sent {aid:1, b:100, gid:218, ls:0..19}, answered with mX = the books\' paid; the machine stopped, the win label = mX, the balance label = the ledger, no X2 offered',
      kings.ready && kings.pressed && kings.sent?.aid === 1 && kings.sent?.b === STAKE && JSON.stringify(kings.sent?.ls) === JSON.stringify(wanted)
      && kings.books?.paid > 0 && kings.told?.mX === kings.books.paid && kings.books.totalBet === STAKE * LINES && kings.told.bw === true
      && Boolean(kings.stopped) && Boolean(winLabel) && Boolean(moneyLabel) && gold() === kings.before - STAKE * LINES + kings.books.paid,
      { sent: kings.sent, told: kings.told ? { mX: kings.told.mX, sid: kings.told.sid, bw: kings.told.bw, iJ: kings.told.iJ ?? null, hFS: kings.told.hFS ?? null } : null,
        books: kings.books, labels: { win: (winLabel ?? await slot(page)).win, money: (moneyLabel ?? await slot(page)).money }, ledger: gold() });
    const gamble = await until(async () => { const s = await slot(page); return !s.hasBigWin && !s.bigWin && s.spinnable ? s : null; }, 30_000);
    rec.step('the big win\'s show over and no gamble on it: the client\'s X2 button never opens', Boolean(gamble) && !gamble.x2Button && !gamble.x2Playing, { screen: gamble ?? await slot(page) });

    // 5. A losing spin, ordered.
    order(BLANK);
    const lost = await spinThrough(page, 'blank');
    const lostMoney = await until(async () => { const s = await slot(page); return digits(s.money) === gold() ? s : null; }, 20_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `tayduky-${cfg.portal}-lost.png`) });
    rec.step('a losing spin: mX = 0, the books paid nothing, the ledger = before − 2,000, the balance label = the ledger',
      lost.ready && lost.pressed && lost.told?.mX === 0 && lost.books?.paid === 0 && lost.books.totalBet === STAKE * LINES
      && Boolean(lost.stopped) && Boolean(lostMoney) && gold() === lost.before - STAKE * LINES,
      { told: lost.told ? { mX: lost.told.mX, sid: lost.told.sid, bw: lost.told.bw } : null, books: lost.books, label: (lostMoney ?? await slot(page)).money, ledger: gold() });

    // 6. The gift round, ordered: three baskets touched in turn.
    order(GIFTS);
    const gift = await spinThrough(page, 'gifts');
    const opened = await until(() => ev(page, () => { const g = window.__slot.gifts(); return g?.open ? g : null; }), 20_000);
    const picks = [];
    for (const i of [0, 1, 2]) {
      picks.push(await ev(page, (n) => window.__slot.giftPick(n), i));
      await page.waitForTimeout(1_200);
    }
    const items = opened?.items ?? [];
    const paid = items.reduce((sum, x) => sum + x.rate * STAKE, 0);
    const counted = await until(async () => { const g = await ev(page, () => window.__slot.gifts()); return g && digits(g.total) === paid ? g : null; }, 15_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `tayduky-${cfg.portal}-gifts.png`) });
    const closed = await until(() => ev(page, () => { const s = window.__slot.tayDuKy(); return s && !s.hasMiniGame ? s : null; }), 25_000);
    const giftMoney = await until(async () => { const s = await slot(page); return digits(s.money) === gold() ? s : null; }, 20_000);
    rec.step('the gift round: it opened with rate 1 and three items, the three baskets touched paid b2 × 100 each = the books\' bonus_won, and it closed itself',
      gift.ready && gift.pressed && Boolean(opened) && opened.rate === 1 && items.length === 3 && picks.every(Boolean)
      && gift.told?.MG?.items?.length === 3 && paid === gift.books?.bonus && gift.books.bonus > 0 && digits(counted?.total) === paid
      && gift.told.mX === gift.books.paid && Boolean(closed) && Boolean(giftMoney) && gold() === gift.before - STAKE * LINES + gift.books.paid,
      { told: gift.told ? { mX: gift.told.mX, sid: gift.told.sid, MG: gift.told.MG } : null, books: gift.books, items, paid,
        screen: counted ?? await ev(page, () => window.__slot.gifts()), ledger: gold() });

    // 7. Out and in again.
    const toRooms = await ev(page, () => window.__slot.toRooms());
    const rooms = await until(async () => { const s = await slot(page); return s.roomsShown ? s : null; }, 15_000);
    const left = await ev(page, () => window.__slot.back());
    const lobby = await until(async () => {
      const s = await ev(page, () => window.__slot.state()).catch(() => null);
      const g = await slot(page).catch(() => null);
      return s?.loggedIn && s.lobby && !g ? s : null;
    }, 60_000, 500);
    await page.waitForTimeout(2_000); // the lobby's own start(): its tiles are built and their handlers aimed at the live controller
    const again = await openTayDuKy(page, 'again');
    const back = await chooseRoom(page);
    const backMoney = await until(async () => { const s = await slot(page); return digits(s.money) === gold() ? s : null; }, 20_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `tayduky-${cfg.portal}-again.png`) });
    rec.step('out through the two "back" presses and in again through the tile: the room chooser, the lobby, then the scene once more — 1300 answered with its three rows, the room of 100, the balance label = the ledger',
      toRooms && Boolean(rooms) && left && Boolean(lobby) && Boolean(again.tile) && Boolean(again.shown) && again.answered?.Js?.length === 3
      && Boolean(back.picked) && Boolean(back.label) && Boolean(backMoney),
      { toRooms, rooms: rooms?.roomJackpots ?? null, left, lobbyLabels: lobby?.labels ?? null, answered: again.answered, screen: backMoney ?? await slot(page), ledger: gold() });

    // 8. The bet history.
    const betTotal = Number(query(`SELECT count(*) FROM game.slot_spin WHERE player_id = ${playerId} AND game_id = ${GAME}`));
    const settings = await ev(page, () => window.__slot.settings());
    await page.waitForTimeout(1_500);
    const lsc = await ev(page, () => window.__slot.betHistoryOpen());
    const betRows = await until(async () => { const c = await ev(page, () => window.__slot.cells('TableCellLSC_Slot')); return c.length === Math.min(betTotal, 9) ? c : null; }, 20_000);
    const kingsRow = betRows?.find((c) => String(c.id) === String(kings.told?.sid));
    const giftRow = betRows?.find((c) => String(c.id) === String(gift.told?.sid));
    const betDetail = kingsRow ? await ev(page, (id) => window.__slot.pressDetail('TableCellLSC_Slot', id), kingsRow.id) : 'no row';
    const betShown = await until(() => ev(page, () => { const d = window.__slot.detailShown('LSCView_TayDuKy'); return d?.shown ? d : null; }), 8_000);
    await page.waitForTimeout(2_500); // the detail draws its lines a line at a time
    await page.screenshot({ path: path.join(cfg.artifacts, `tayduky-${cfg.portal}-lsc.png`) });
    const betRest = rec.rest.find((r) => r.path.startsWith('/api/history/bets') && r.query.includes('game_id=vgs_218'));
    rec.step('the bet history (vgs_218): its rows — the winning spin\'s, 20 lines, line 1 paid 15,000 and no tag; the gift round\'s tagged "Kích Hoạt Bonus Game" — and the winning spin\'s detail pressed and shown',
      settings && lsc && Boolean(betRows) && kingsRow?.detail === null && kingsRow.numLines === String(LINES)
      && JSON.stringify(kingsRow.lines) === '[0]' && JSON.stringify(kingsRow.wls) === '[15000]' && JSON.stringify(kingsRow.jpWL) === '[]'
      && giftRow?.detail === 'Kích Hoạt Bonus Game' && betDetail === 'pressed'
      && betShown?.lines?.length === 1 && betRest?.http === 200,
      { settings, lsc, rows: betRows ?? await ev(page, () => window.__slot.cells('TableCellLSC_Slot')), total: betTotal, kingsRow, giftRow, betDetail, shown: betShown, rest: betRest ?? null });
    await ev(page, () => window.__slot.closeView('LSCView_TayDuKy'));
  } finally {
    await browser.close();
  }
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `tayduky-${cfg.portal}-failed.png`) }).catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
}
const sockets = [...new Set(rec.frames.map((f) => f.host).filter(Boolean))];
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
  const lobbies = rec.frames.filter((f) => f.socket === '/ws/card' && f.direction === 'received' && f.cmd === 100).length;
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
  // The lobby's jackpot frames (FETCH_TOP_JACKPOTS, 10000) and how many carried a Thần Tài row: with one, the client would not throw.
  const lobbyJackpots = rec.frames.filter((f) => f.direction === 'received' && f.cmd === 10_000);
  const withThanTai = lobbyJackpots.filter((f) => (f.body?.Js ?? []).some((row) => row.gid === 204)).length;
  const errors = pageErrors.filter(isJ1).length;
  const whole = errors > 0 && withThanTai === 0 && errors <= lobbyJackpots.length;
  console.log(`NOTE JP1 of build ${cfg.clientCommit.slice(0, 9)} (JackpotsNode reads t[204].length unguarded): ${errors} errors, ${lobbyJackpots.length} jackpot frames, ${withThanTai} of them with a 204 row — ${whole ? 'excused' : 'NOT whole, kept'}`);
  rec.excusedJ1 = { table, errors, lobbyJackpots: lobbyJackpots.length, withThanTai, whole };
  return { pageErrors: whole ? pageErrors.filter((v) => !isJ1(v)) : pageErrors, lobbyJackpotTable: reviewed };
}
const seen = pageErrorsSeen();
const lobbySeen = lobbyDefectSeen(seen.pageErrors);
const checks = [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  ['no uncaught error', lobbySeen.pageErrors.length === 0 && rec.thrown.length === 0, [...lobbySeen.pageErrors, ...rec.thrown].slice(0, 5)],
  ['no request to another origin', rec.foreign.length === 0, rec.foreign.slice(0, 5)],
  ['no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5)],
  ['every REST answer HTTP 200', rec.rest.every((r) => r.http === 200), rec.rest.filter((r) => r.http !== 200).slice(0, 5)],
  ['every socket on the site', sockets.every((h) => h === cfg.host), sockets],
];
// The build of the LD1 excuse serves the table reviewed: one file changed and it is another build.
if (seen.logDeviceTable) checks.push(['the build of the LD1 excuse serves the table reviewed', seen.logDeviceTable.same, seen.logDeviceTable]);
if (lobbySeen.lobbyJackpotTable) checks.push(['the build of the JP1 excuse serves the table reviewed', lobbySeen.lobbyJackpotTable.same, lobbySeen.lobbyJackpotTable]);
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-tayduky-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  slotFrames: frames.filter((f) => f.socket === '/ws/mini' && f.cmd >= 1300 && f.cmd <= 1311).map(({ body, ...f }) => ({ ...f, body })),
  lobbyJackpotFrames: frames.filter((f) => f.cmd === 10_000).map((f) => ({ at: f.at, socket: f.socket, direction: f.direction, gids: [...new Set((f.body?.Js ?? []).map((row) => row.gid))] })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-tayduky-flow`);
process.exit(ok ? 0 : 1);
