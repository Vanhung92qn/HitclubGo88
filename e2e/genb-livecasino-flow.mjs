// The lobby's "Livestream" tile on a client build of either portal, in a browser (docs/cong/THIET-KE-SANH-DOI-B.md §6): the phase
// livecasino-flow of e2e/genb-local.mjs. The scene LiveStream asks the api which rooms there are (server_vg.live_casino.list) and draws
// them; until 28/12 the profile named no list and the tile hung on its loading overlay for good.
//   0. before it, the tiles with no game behind them (the profile's listMaintenance): each says it is under maintenance and opens nothing;
//   1. in from the tile: ten rooms, each with a picture of its own — the scene's frames, or an image of ours — and none with its bare name;
//   2. the tabs and Techplay's button leave the rooms the server put under them;
//   3. a finger on a room whose switch is closed is told of the maintenance and goes nowhere;
//   4. a finger on an open table of Techplay's opens that table's scene, and one on Xóc Đĩa Live opens its scene, whose way back is this one;
//   5. a finger on Tài Xỉu Live opens its window over the rooms.
// Every tap is the browser's own touch at the place the client draws the thing.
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
  console.error('genb-livecasino-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);

const TILE = 'lcvv_10011';
// The rooms in their order: the lobby tile each opens, the tab it is under.
const ROOMS = [
  ['qs_txgo-101', 'sicbo'], ['qs_xocdia-102', 'other'], ['lctp_xocdia_77786', 'other'], ['lctp_sicbo_77782', 'sicbo'], ['lctp_baucua_77784', 'other'],
  ['lctp_dragontiger_314', 'other'], ['lctp_baccarat_77778', 'baccarat'], ['lctp_baccarat_77779', 'baccarat'], ['lctp_sicbo_77783', 'sicbo'], ['lctp_roulette_77886', 'roulette'],
];
const HOT = ['qs_txgo-101', 'qs_xocdia-102', 'lctp_baccarat_77779']; // a tab only: the card has no badge
const OPEN = { 'qs_txgo-101': 2305, 'qs_xocdia-102': 2306, lctp_dragontiger_314: 320 };
const CLOSED = 'lctp_sicbo_77783';

const steps = [];
const errors = [];
function step(name, ok, detail = null) {
  steps.push({ name, ok: Boolean(ok), detail });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail ? ` ${JSON.stringify(detail).slice(0, 700)}` : ''}`);
  return Boolean(ok);
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function until(check, timeoutMs, everyMs = 250) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const found = await check();
    if (found) return found;
    if (Date.now() > deadline) return null;
    await sleep(everyMs);
  }
}
function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
function setSwitch(game, state) {
  const run = spawnSync('dotnet', [cfg.workerDll, 'game-switch', String(game), state, '--by', 'e2e', '--note', 'genb-livecasino-flow'], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh' },
  });
  if (run.status !== 0) throw new Error(`game-switch ${game} (${run.status}): ${run.stdout} ${run.stderr}`);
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
      for (; n && n.parent; n = n.parent) if (n.opacity === 0 || n.scaleX === 0 || n.scaleY === 0) return false;
      return n === s;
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
    buttons() { const s = this.scene(); return s ? s.getComponentsInChildren(cc.Button).filter((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable) : []; },
    press(button) {
      if (!button || !this.seen(button.node) || !button.enabledInHierarchy || !button.interactable) return false;
      cc.Component.EventHandler.emitEvents(button.clickEvents, new cc.Event.EventCustom('touchend', true));
      button.node.emit('click', button);
      return true;
    },
    buttonWith(handler, data) { return this.buttons().find((b) => b.clickEvents.some((e) => e.handler === handler && (data === undefined || e.customEventData === data))) || null; },
    openTile(id) {
      const tile = this.buttonWith('onClickIConGame', id);
      if (tile) return this.press(tile) ? 'tile pressed' : null;
      const lobby = this.cls('LobbyViewController');
      const lvc = lobby && lobby.Instance;
      if (lvc && lvc.mapClickLobby && lvc.mapClickLobby.get(id) && typeof lvc.onClickIConGame === 'function') {
        lvc.onClickIConGame(null, id);
        return 'opened as a banner opens it';
      }
      return null;
    },
    state() {
      const gp = this.manager('GamePlayManager');
      const s = this.scene();
      const lobby = this.all('LobbyViewController').some((x) => x.isValid && x.enabledInHierarchy);
      return { scene: s ? s.name : null, loggedIn: Boolean(gp && gp.token), lobby, loginSeen: this.all('PopupDangNhap').some((x) => x.enabledInHierarchy && this.seen(x.node)) };
    },
    captchaToken() { const m = this.manager('CaptchaManager'); return m ? m.getToken() : null; },
    pressLogin() {
      const m = this.manager('CaptchaManager');
      return Boolean(m && m.data && m.data.auth > 0) && this.press(this.buttonWith('onClickDangNhap'));
    },
    logIn(username, password, captcha) {
      const p = this.all('PopupDangNhap').find((x) => x.enabledInHierarchy && this.seen(x.node));
      if (!p) return false;
      p.username.string = username;
      p.password.string = password;
      if (p.textBoxcaptcha) p.textBoxcaptcha.string = captcha;
      if (p.tgAutoLogin) p.tgAutoLogin.isChecked = false;
      return this.press(p.btnDangNhap);
    },
    room() { return this.all('LiveStreamRoom')[0] || null; },
    // The rooms as they are drawn now: in the order they stand, which of them the tab shows, and what each is drawn with.
    rooms() {
      const c = this.room();
      if (!c || !c.itemNodeCache) return null;
      return c.parentAllItems.children.map((node) => {
        const item = node.getComponent('RoomItem');
        const frame = item.sprItem.spriteFrame;
        return {
          id: item.gameInfo.game_id, status: item.gameInfo.status, shown: node.active, frame: frame ? frame.name || 'an image of its own' : null,
          drawn: Boolean(frame && frame.textureLoaded()), bareName: item.lbGameName.node.active ? item.lbGameName.string : null,
          width: item.sprItem.node.width, height: item.sprItem.node.height,
        };
      });
    },
    // Which of the scene's buttons stand on the screen, by the word each hands it, a maker's and a tab's.
    toggles() {
      const c = this.room();
      const word = (t) => c.getToggleEventKey(t);
      return { makers: c.listToggleProvider.filter((t) => this.seen(t.node)).map(word), tabs: c.listToggle.filter((t) => this.seen(t.node)).map(word) };
    },
    toggleNode(word) { const c = this.room(); const t = c && [...c.listToggle, ...c.listToggleProvider].find((x) => c.getToggleEventKey(x) === word); return t ? t.node : null; },
    roomNode(id) { const c = this.room(); return c && c.itemNodeCache ? c.itemNodeCache[id] || null : null; },
    // The room brought into the window of the scroller, as a finger would bring it.
    bring(id) {
      const c = this.room();
      const node = this.roomNode(id);
      if (!node || !c.scrollView) return false;
      const content = c.scrollView.content;
      const window_ = content.parent;
      const at = window_.convertToNodeSpaceAR(node.convertToWorldSpaceAR(cc.v2(0, 0)));
      const most = c.scrollView.getMaxScrollOffset();
      const now = c.scrollView.getScrollOffset();
      const to = Math.max(0, Math.min(most.x, -now.x + at.x));
      c.scrollView.scrollToOffset(cc.v2(to, 0), 0);
      return true;
    },
    // The point of the page the middle of a node is drawn at.
    pointOf(node) {
      if (!node || !this.seen(node)) return null;
      const world = node.convertToWorldSpaceAR(cc.v2((0.5 - node.anchorX) * node.width, (0.5 - node.anchorY) * node.height));
      const camera = cc.Camera.findCamera(node);
      const screen = cc.v2();
      camera.getWorldToScreenPoint(world, screen);
      const canvas = cc.game.canvas;
      const box = canvas.getBoundingClientRect();
      const ratio = canvas.width / box.width;
      const view = cc.view.getViewportRect();
      const x = (screen.x * cc.view.getScaleX() + view.x) / ratio;
      const y = box.height - (screen.y * cc.view.getScaleY() + view.y) / ratio;
      return { x: box.left + x, y: box.top + y, inside: x > 0 && y > 0 && x < box.width && y < box.height };
    },
    // The words of the popup that is up, if one is.
    popup() {
      const s = this.scene();
      const words = s.getComponentsInChildren(cc.Label).concat(cc.RichText ? s.getComponentsInChildren(cc.RichText) : [])
        .filter((l) => this.seen(l.node)).map((l) => l.string).filter((t) => /bảo trì|không khả dụng|kết nối|Không tải được/i.test(t));
      const keep = cc.game._persistRootNodes || {};
      for (const id of Object.keys(keep)) {
        for (const l of keep[id].getComponentsInChildren(cc.Label)) if (l.node.activeInHierarchy && /bảo trì|không khả dụng|kết nối|Không tải được/i.test(l.string)) words.push(l.string);
      }
      return words;
    },
    maintained() { const m = this.manager('GameConfigManager'); return m ? [...m.listMaintenance] : []; },
    closePopups() { const m = this.manager('CommonPrefabsManager'); if (m && typeof m.closePopup === 'function') m.closePopup(true); },
    windowUp(name) {
      const c = this.cls(name);
      const roots = [this.scene(), ...Object.values(cc.game._persistRootNodes || {})].filter(Boolean);
      return Boolean(c) && roots.some((root) => root.getComponentsInChildren(c).some((x) => x.isValid && x.node.activeInHierarchy));
    },
  };
  window.__lc = h;
  const hook = () => {
    if (!window.cc || typeof cc._throw !== 'function') { setTimeout(hook, 50); return; }
    const thrown = cc._throw;
    cc._throw = function caught(error) {
      try { window.__lcThrown(String((error && error.stack) || error).split('\n').slice(0, 4).join(' | ')); } catch (e) { /* closing */ }
      return thrown.apply(this, arguments);
    };
  };
  hook();
}

// ------------------------------------------------------------------------------------------------ the player
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const state = (page) => ev(page, () => window.__lc?.state() ?? null).catch(() => null);

async function logIn(page) {
  await page.goto(cfg.base, { waitUntil: 'commit', timeout: 180_000 });
  let pressedAt = 0;
  const popup = await until(async () => {
    const s = await state(page);
    if (s?.loggedIn && s.lobby) return s;
    if (s?.loginSeen && await ev(page, () => window.__lc.captchaToken()).catch(() => null)) return s;
    if (s && Date.now() - pressedAt > 5_000 && await ev(page, () => window.__lc.pressLogin()).catch(() => false)) pressedAt = Date.now();
    return null;
  }, 150_000);
  if (!popup) return false;
  if (popup.loggedIn && popup.lobby) return true;
  await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const captcha = answerOf(await ev(page, () => window.__lc.captchaToken()));
  await ev(page, ([u, p, c]) => window.__lc.logIn(u, p, c), [cfg.username, cfg.password, captcha]);
  return Boolean(await until(async () => { const s = await state(page); return s?.loggedIn && s.lobby; }, 90_000));
}
async function intoRooms(page) {
  if (!await until(() => ev(page, (id) => window.__lc.openTile(id), TILE).catch(() => null), 30_000, 1_000)) return null;
  // Drawn: every room has its picture, the two the browser fetches from the api with the rest.
  return until(() => ev(page, () => {
    const rooms = window.__lc.state().scene === 'LiveStream' ? window.__lc.rooms() : null;
    return rooms && rooms.length && rooms.every((r) => r.drawn || r.bareName) ? rooms : null;
  }).catch(() => null), 60_000, 500);
}
async function tapRoom(page, id) {
  await ev(page, (room) => window.__lc.bring(room), id);
  await page.waitForTimeout(700);
  const point = await ev(page, (room) => window.__lc.pointOf(window.__lc.roomNode(room)), id);
  if (!point || !point.inside) return { point, tapped: false };
  await page.touchscreen.tap(Math.round(point.x), Math.round(point.y));
  return { point, tapped: true };
}
async function tapToggle(page, word) {
  const point = await ev(page, (w) => window.__lc.pointOf(window.__lc.toggleNode(w)), word);
  if (!point || !point.inside) return null;
  await page.touchscreen.tap(Math.round(point.x), Math.round(point.y));
  await page.waitForTimeout(500);
  return (await ev(page, () => window.__lc.rooms())).filter((r) => r.shown).map((r) => r.id);
}
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);

async function run() {
  for (const game of Object.values(OPEN)) setSwitch(game, 'open');
  const browser = await chromium.launch({
    headless: env.E2E_HEADED !== '1',
    executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
  });
  try {
    const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
    context.on('weberror', (e) => errors.push(String(e.error().stack ?? e.error().message).split('\n').slice(0, 4).join(' | ')));
    await context.exposeBinding('__lcThrown', (_, text) => { errors.push(String(text).slice(0, 700)); });
    await context.addInitScript(installHelpers);
    const page = await context.newPage();
    const shot = (name) => page.screenshot({ path: path.join(cfg.artifacts, `livecasino-${name}.png`) }).catch(() => {});
    if (!step('signed in, on the lobby', await logIn(page))) return;

    const maintained = await ev(page, () => window.__lc.maintained());
    const answered = {};
    for (const id of maintained) {
      const pressed = await until(() => ev(page, (tile) => window.__lc.openTile(tile), id).catch(() => null), 10_000, 500);
      const words = await until(() => ev(page, () => { const w = window.__lc.popup(); return w.length ? w : null; }).catch(() => null), 6_000);
      await page.waitForTimeout(700);
      if (id === maintained[0]) await shot('maintenance-tile');
      const now = await state(page);
      answered[id] = { pressed, words, stayed: Boolean(now?.lobby), pages: context.pages().length };
      await ev(page, () => window.__lc.closePopups());
      await until(() => ev(page, () => !window.__lc.popup().length).catch(() => false), 5_000);
    }
    step('a tile with no game behind it says it is under maintenance and opens nothing', ['sb_cockfight', 'sbt_1004'].every((id) => maintained.includes(id))
      && Object.values(answered).every((a) => a.pressed && a.words?.some((w) => /bảo trì/i.test(w)) && a.stayed && a.pages === 1), answered);

    const rooms = await intoRooms(page);
    await page.waitForTimeout(1_000);
    await shot('rooms');
    if (!step('the tile opens the scene with its ten rooms, in the server\'s order', rooms && same(rooms.map((r) => r.id), ROOMS.map(([id]) => id)), rooms?.map((r) => r.id) ?? await state(page))) return;
    step('every room has a picture and none its bare name', rooms.every((r) => r.drawn && !r.bareName && r.width > 200 && r.height > 200), rooms.map((r) => [r.id, r.frame, r.width, r.height, r.bareName]));
    step('open is what a switch opened, the rest under maintenance', rooms.every((r) => r.status === (OPEN[r.id] ? 1 : 2)), rooms.map((r) => [r.id, r.status]));
    const toggles = await ev(page, () => window.__lc.toggles());
    step('of the makers\' buttons only "all" and Techplay\'s stand', same(toggles.makers, ['all', 'Techplay']), toggles);

    const under = {};
    for (const word of ['baccarat', 'sicbo', 'roulette', 'other', 'hot', 'Techplay', 'all']) under[word] = await tapToggle(page, word);
    const want = {
      ...Object.fromEntries(['baccarat', 'sicbo', 'roulette', 'other'].map((tab) => [tab, ROOMS.filter(([, t]) => t === tab).map(([id]) => id)])),
      hot: HOT, Techplay: ROOMS.map(([id]) => id).filter((id) => id.startsWith('lctp_')), all: ROOMS.map(([id]) => id),
    };
    step('each tab shows its own rooms', Object.entries(want).every(([word, ids]) => same(under[word], ids)), under);

    const closed = await tapRoom(page, CLOSED);
    const told = await until(() => ev(page, () => { const w = window.__lc.popup(); return w.length ? w : null; }).catch(() => null), 8_000);
    await shot('maintenance');
    step('a room whose switch is closed says it is under maintenance and opens nothing', closed.tapped && told?.some((w) => /bảo trì/i.test(w)) && (await state(page))?.scene === 'LiveStream', { ...closed, told });
    await ev(page, () => window.__lc.closePopups());
    await page.waitForTimeout(800);

    // Tài Xỉu Live first: its window opens over the rooms, no scene changes.
    const dice = await tapRoom(page, 'qs_txgo-101');
    const up = await until(() => ev(page, () => window.__lc.windowUp('TXLiveController')).catch(() => false), 60_000, 500);
    await page.waitForTimeout(2_500);
    await shot('taixiulive');
    step('Tài Xỉu Live opens its window over the rooms', dice.tapped && up && (await state(page))?.scene === 'LiveStream', { ...dice, up });

    for (const [id, scene] of [['lctp_dragontiger_314', 'C5RongHoBuild'], ['qs_xocdia-102', 'XDLive']]) {
      if (!await logIn(page) || !await intoRooms(page)) { step(`${id}: back among the rooms`, false, await state(page)); continue; }
      const tapped = await tapRoom(page, id);
      const there = await until(async () => (await state(page))?.scene === scene, 90_000, 500);
      await page.waitForTimeout(3_000);
      await shot(scene);
      step(`${id} opens ${scene}`, tapped.tapped && there, { ...tapped, now: (await state(page))?.scene });
    }
    // Xóc Đĩa Live is the one scene that reads where it was opened from (T774/XDLiveController.ts:468-472): out of it, back among the rooms.
    const back = await ev(page, () => { const g = window.__lc.manager('GamePlayManager'); return g ? g.lastScene : null; });
    step('Xóc Đĩa Live remembers it was opened from here', back === 'LiveStream', { back });
  } finally {
    await browser.close().catch(() => {});
  }
}

try { await run(); } catch (e) { step('the flow ran to its end', false, { error: String(e.stack ?? e).slice(0, 900) }); }
step('no error of the client\'s', errors.length === 0, errors.slice(0, 5));
for (const game of Object.values(OPEN)) { try { setSwitch(game, 'close'); } catch (e) { console.log(`NOTE ${e.message}`); } }
const failed = steps.filter((s) => !s.ok).length;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-livecasino-flow.json`), JSON.stringify({ steps, errors }, null, 1));
console.log(`${failed ? 'FAIL' : 'PASS'} genb ${cfg.portal}-livecasino-flow: ${steps.length - failed} of ${steps.length} steps`);
process.exit(failed ? 1 : 0);
