// Every Ktek game with a scene of its own, entered from its lobby tile, left through its own back button, entered again and left again —
// the phase reenter-flow of e2e/genb-local.mjs, a build of either portal, in a browser. A game's own flow plays it once and goes home; what
// this one asks is what a player does all evening. Two defects of the client live only there (Hitclub VA-CLIENT, NK1, 2026-12-27): an
// onDestroy that throws while the engine changes scenes leaves the old scene gone and the lobby never started, the screen standing on the
// game's last picture until the page is loaded again; and a game that force-releases its pictures as it closes finds them dead the second time.
// For each game, on a login of its own (one game's failure is never the next one's):
//   1. in from the tile: the game's back button on screen, every picture and spine shown alive;
//   2. out: the lobby live again within 45 s;
//   3. in again: no fewer pictures than nine tenths of the first time's, none of them dead;
//   4. out again; and no uncaught error the whole way (the client's own throws, through cc._throw, among them).
// E2E_REENTER: the games to run, comma separated (default: all of GAMES).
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
  console.error('genb-reenter-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);

// The game in the books and the client's id of its lobby tile. Bầu Cua Mini 4012 is no scene: it opens over the lobby. The crowded tables
// go home through their own menu, not through a back button, so each one's own flow leaves by that menu and comes back in: Sicbo Dragon 2407
// (genb-sicbodragon-flow.mjs, step 10), Baccarat 2420 (genb-baccarat-flow.mjs, step 10) and Rồng Hổ 2507 (genb-rongho3919-flow.mjs).
const GAMES = [
  { game: 620, tile: 'kts_9985' },
  { game: 621, tile: 'kts_9831' },
  { game: 622, tile: 'kts_9906' },
  { game: 623, tile: 'kts_9848' },
  { game: 624, tile: 'kts_9998' },
  { game: 625, tile: 'kts_9999' },
  { game: 627, tile: 'kts_9987' },
  { game: 628, tile: 'kts_9991' },
  { game: 629, tile: 'kts_9968' },
  { game: 630, tile: 'kts_9988' },
  { game: 631, tile: 'kts_9710' },
  { game: 632, tile: 'kts_9697' },
  { game: 633, tile: 'kts_9809' },
  { game: 634, tile: 'kts_9775' },
  { game: 2422, tile: 'ktc_7994' },
];
const asked = (env.E2E_REENTER ?? '').split(',').map((id) => Number(id.trim())).filter(Boolean);
const games = asked.length ? GAMES.filter((g) => asked.includes(g.game)) : GAMES;
if (games.length === 0 || games.length < asked.length) {
  console.error(`E2E_REENTER names games of ${GAMES.map((g) => g.game).join(', ')}`);
  process.exit(2);
}

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
function openSwitch(game) {
  const run = spawnSync('dotnet', [cfg.workerDll, 'game-switch', String(game), 'open', '--by', 'e2e-reenter', '--note', 'genb-reenter-flow'], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh' },
  });
  if (run.status !== 0) throw new Error(`game-switch ${game} (${run.status}): ${run.stdout} ${run.stderr}`);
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
      return n === s;
    },
    pathOf(node) { const a = []; for (let n = node; n && n !== this.scene(); n = n.parent) a.unshift(n.name); return a.join('/'); },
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
    // What cc.Button does when a tap ends on it: its prefab's clickEvents, then 'click' on its node.
    press(button) {
      if (!button || !this.seen(button.node) || !button.enabledInHierarchy || !button.interactable) return false;
      cc.Component.EventHandler.emitEvents(button.clickEvents, new cc.Event.EventCustom('touchend', true));
      button.node.emit('click', button);
      return true;
    },
    buttonWith(handler, data) { return this.buttons().find((b) => b.clickEvents.some((e) => e.handler === handler && (data === undefined || e.customEventData === data))) || null; },
    openGame(id) {
      const tile = this.buttonWith('onClickIConGame', id);
      if (tile) return this.press(tile) ? 'tile pressed' : null;
      const lobby = this.cls('LobbyViewController');
      const lvc = lobby && lobby.Instance;
      if (lvc && lvc.mapClickLobby && lvc.mapClickLobby.get(id) && typeof lvc.onClickIConGame === 'function') {
        lvc.onClickIConGame(null, id);
        return 'opened as a banner opens it (the lobby\'s own tile, off screen)';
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
    // The game's own way home, by the names its scenes give it: the shared BackToLobby prefab, or a back or home button of the table's bar.
    back() {
      // The loading screen has a way home of its own (Canvas/LoadingScreen/BtnHome): while it stands, the game is not on the screen yet.
      const named = (words) => this.buttons().find((b) => { const at = this.pathOf(b.node); return !/LoadingScreen/i.test(at) && words.test(at); });
      return named(/BackToLobby/i) || named(/(btn|button)_?(back|home|exit|leave)|(back|home|exit|leave)_?(btn|button|lobby)/i) || null;
    },
    backShown() { const b = this.state().lobby ? null : this.back(); return b ? this.pathOf(b.node) : null; },
    goBack() { const b = this.back(); return b ? this.press(b) : false; },
    // Every picture the scene shows: how many, and the ones whose frame, skeleton or texture the engine has destroyed.
    pictures() {
      const s = this.scene();
      if (!s) return null;
      const alive = (t) => Boolean(t) && cc.isValid(t) && t.loaded !== false;
      const dead = [];
      let sprites = 0;
      let spines = 0;
      for (const c of s.getComponentsInChildren(cc.Sprite)) {
        if (!c.enabledInHierarchy || !c.spriteFrame) continue;
        sprites += 1;
        if (!cc.isValid(c.spriteFrame) || !alive(c.spriteFrame.getTexture())) dead.push(this.pathOf(c.node));
      }
      for (const c of window.sp && sp.Skeleton ? s.getComponentsInChildren(sp.Skeleton) : []) {
        if (!c.enabledInHierarchy || !c.skeletonData) continue;
        spines += 1;
        if (!cc.isValid(c.skeletonData) || (c.skeletonData.textures || []).some((t) => !alive(t))) dead.push(this.pathOf(c.node));
      }
      return { scene: s.name, sprites, spines, dead: dead.length, first: dead.slice(0, 6), assets: cc.assetManager.assets.count, heapMb: Math.round((performance.memory?.usedJSHeapSize ?? 0) / 1e6) };
    },
  };
  window.__again = h;
  const hook = () => {
    if (!window.cc || typeof cc._throw !== 'function') { setTimeout(hook, 50); return; }
    const thrown = cc._throw;
    cc._throw = function againThrown(error) {
      try { window.__againThrown(String((error && error.stack) || error).split('\n').slice(0, 4).join(' | ')); } catch (e) { /* closing */ }
      return thrown.apply(this, arguments);
    };
  };
  hook();
}

// ------------------------------------------------------------------------------------------------ a game
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const state = (page) => ev(page, () => window.__again?.state() ?? null).catch(() => null);

async function logIn(page) {
  await page.goto(cfg.base);
  let pressedAt = 0;
  const popup = await until(async () => {
    const s = await state(page);
    if (s?.loginSeen && await ev(page, () => window.__again.captchaToken()).catch(() => null)) return s;
    if (s && Date.now() - pressedAt > 5_000 && await ev(page, () => window.__again.pressLogin()).catch(() => false)) pressedAt = Date.now();
    return null;
  }, 150_000);
  if (!popup) return false;
  await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const captcha = answerOf(await ev(page, () => window.__again.captchaToken()));
  await ev(page, ([u, p, c]) => window.__again.logIn(u, p, c), [cfg.username, cfg.password, captcha]);
  return Boolean(await until(async () => { const s = await state(page); return s?.loggedIn && s.lobby; }, 90_000));
}

// In from the lobby: the scene's back button on screen, then the pictures once they have stood still for three reads in a row.
async function enter(page, tile) {
  const opened = await until(() => ev(page, (id) => window.__again.openGame(id), tile).catch(() => null), 30_000, 1_000);
  const back = opened ? await until(() => ev(page, () => window.__again.backShown()).catch(() => null), 120_000, 500) : null;
  if (!back) return { opened, back: null, pictures: await ev(page, () => window.__again.pictures()).catch(() => null) };
  let same = 0;
  let last = null;
  const pictures = await until(async () => {
    const now = await ev(page, () => window.__again.pictures()).catch(() => null);
    same = now && last && Math.abs(now.sprites - last.sprites) <= 2 ? same + 1 : 0;
    last = now;
    return same >= 3 ? now : null;
  }, 40_000, 1_500);
  return { opened, back, pictures: pictures ?? last };
}

async function leave(page) {
  const pressed = await until(() => ev(page, () => window.__again.goBack()).catch(() => false), 10_000, 500);
  const lobby = await until(async () => { const s = await state(page); return s?.loggedIn && s.lobby ? s : null; }, 45_000, 500);
  await page.waitForTimeout(2_500);
  return { pressed: Boolean(pressed), lobby: Boolean(lobby), scene: (await state(page))?.scene ?? null };
}

async function play({ game, tile }) {
  const errors = [];
  const browser = await chromium.launch({
    headless: env.E2E_HEADED !== '1',
    executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
  });
  const told = { game, tile, steps: [] };
  const step = (name, ok, detail) => { told.steps.push({ name, ok, detail }); console.log(`${ok ? 'PASS' : 'FAIL'} ${game} ${name} — ${JSON.stringify(detail)}`); return ok; };
  try {
    const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
    context.on('weberror', (e) => errors.push(String(e.error().stack ?? e.error().message).split('\n').slice(0, 4).join(' | ').slice(0, 500)));
    await context.exposeBinding('__againThrown', (_, text) => errors.push(text));
    await context.addInitScript(installHelpers);
    const page = await context.newPage();
    const shot = (name) => page.screenshot({ path: path.join(cfg.artifacts, `reenter-${cfg.portal}-${game}-${name}.png`) }).catch(() => {});
    if (!step('logged in', await logIn(page), {})) return false;
    const before = errors.length;
    const first = await enter(page, tile);
    await shot('first');
    if (!step('in from its tile, every picture alive', Boolean(first.back) && first.pictures?.dead === 0 && first.pictures.sprites > 10, first)) return false;
    const out = await leave(page);
    if (!step('out through its back button: the lobby again', out.pressed && out.lobby, { ...out, errors: errors.length - before })) { await shot('stuck'); return false; }
    const second = await enter(page, tile);
    await shot('second');
    // Sprites and spines together: the reels open on symbols drawn at random, some a sprite and some a spine (622: 82 pictures on every
    // entry, 62 to 71 of them sprites), so the sprites alone fall below nine tenths by chance.
    const drawn = (p) => p.sprites + p.spines;
    const whole = Boolean(second.back) && second.pictures?.dead === 0 && drawn(second.pictures) >= Math.floor(drawn(first.pictures) * 0.9);
    if (!step('in again: as many pictures as the first time, every one alive', whole, { first: first.pictures, second: second.pictures })) return false;
    const home = await leave(page);
    if (!step('out again', home.pressed && home.lobby, home)) { await shot('stuck'); return false; }
    return step('no uncaught error the whole way', errors.length === before, { count: errors.length - before, first: errors.slice(before, before + 3) });
  } finally {
    told.errors = errors.length;
    results.push(told);
    await browser.close();
  }
}

const results = [];
let ok = true;
for (const entry of games) {
  openSwitch(entry.game);
  try {
    ok = await play(entry) && ok;
  } catch (error) {
    ok = false;
    console.log(`FAIL ${entry.game} the flow stopped: ${String(error?.stack ?? error).slice(0, 600)}`);
  }
}
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-reenter-flow.json`), JSON.stringify({ portal: cfg.portal, ok, results }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-reenter-flow: ${results.filter((r) => r.steps.length > 0 && r.steps.every((s) => s.ok)).length} of ${games.length} games`);
process.exit(ok ? 0 : 1);
