#!/usr/bin/env node
// Bát Môn (601, the client's vgmn_99; docs/cong/go88/HOP-DONG-BAT-MON.md) through a gen B portal's client with its guests on (§8.5), on the
// site e2e/genb-local.mjs makes (phase batmon-flow), in a phone's Chromium held landscape, driven through the client's own components.
//   1. 601's switch opened on this run's database; logged in through the login popup (the captcha's answer read from the test database)
//   2. the lobby: its jackpot table has vgmn_99 beside the client's own defaults (profile jackpotConfig, §11); the tile's label = the pool
//   3. the tile: the scene; the round's guests counted, chips of theirs on every gate, the jackpot label = the pool
//   4. a guest's chat line comes while the page watches, and the pool has grown by the round's end
//   5. the admin's ask for gate 5 (the worker's jackpot-pop): that round stops all four wheels on it, the page shows the jackpot
//   6. the seven popups, each opened by its button's handler: shown, no error — the jackpot history only opens with a pop to list
// Every step demands no uncaught error (the client's own throws, through cc._throw, among them), no request to another origin, no HTTP 5xx.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { chromium, devices } from 'playwright';

const env = process.env;
const cfg = {
  base: env.BASE_URL, portal: env.E2E_PORTAL, pg: env.E2E_PG, psql: env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe', username: env.E2E_USERNAME,
  password: env.E2E_PASSWORD, artifacts: env.E2E_ARTIFACTS_DIR, workerDll: env.E2E_WORKER_DLL, appConnection: env.E2E_APP_CONNECTION,
};
if (Object.values(cfg).some((v) => !v)) {
  console.error('genb-batmon-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=batmon-flow)');
  process.exit(2);
}
const siteHost = new URL(cfg.base).host;
const siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
const POP_GATE = 5;
const POPUPS = [
  ['the players', 'onClickShowPopupOrtherUser', 'PopupListUser8Gate'],
  ['the jackpot history', 'onClickShowPopupJackpotHistory', 'PopupJackpotHistory8Gate'],
  ['the rounds', 'onClickShowStatistic', 'PopupSessionHistory8Gate'],
  ['the settings', 'onClickSetting', 'PopupSetting8Gate'],
  ['the rules', 'onClickHelp', 'PopupFAQ8Gate'],
  ['the ranking', 'onClickRank', 'PopupRank8Gate'],
  ['the bet history', 'onClickBetHistory', 'PopupBetHistory8Gate'],
];

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
function worker(args) {
  const run = spawnSync('dotnet', [cfg.workerDll, ...args], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh', Jackpot__Games__601__Enabled: 'true', Identity__RegistrationOpen: 'false' },
  });
  if (run.status !== 0) throw new Error(`worker ${args[0]} (${run.status}): ${run.stdout} ${run.stderr}`);
}
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
const digits = (text) => (text == null ? null : Number(String(text).replace(/[^0-9]/g, '') || 'NaN'));
async function until(check, timeoutMs, everyMs = 250) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const found = await check();
    if (found) return found;
    if (Date.now() > deadline) return null;
    await new Promise((r) => setTimeout(r, everyMs));
  }
}

// ---- in the page
function installHelpers() {
  const h = {
    cls(name) {
      try {
        const named = window.cc && cc.js ? cc.js.getClassByName(name) : null;
        if (named) return named;
        const m = typeof window.__require === 'function' ? window.__require(name) : null;
        return (m && (m.default || m[name])) || null;
      } catch (e) { return null; }
    },
    all(name) { const s = window.cc && cc.director ? cc.director.getScene() : null; const c = this.cls(name); return s && c ? s.getComponentsInChildren(c) : []; },
    live(name) { return this.all(name).find((x) => x.isValid && x.enabledInHierarchy) || null; },
    manager(name) { const c = this.cls(name); return !c ? null : typeof c.getInstance === 'function' ? c.getInstance() : c.instance || null; },
    press(button) {
      if (!button || !button.enabledInHierarchy || !button.interactable) return false;
      cc.Component.EventHandler.emitEvents(button.clickEvents, new cc.Event.EventCustom('touchend', true));
      button.node.emit('click', button);
      return true;
    },
    pressHandler(handler) {
      const s = cc.director.getScene();
      return this.press(s.getComponentsInChildren(cc.Button).find((b) => b.enabledInHierarchy && b.interactable && b.clickEvents.some((e) => e.handler === handler)));
    },
    login() { return this.live('PopupDangNhap'); },
    logIn(username, password, captcha) {
      const p = this.login();
      p.username.string = username;
      p.password.string = password;
      if (p.textBoxcaptcha) p.textBoxcaptcha.string = captcha;
      if (p.tgAutoLogin) p.tgAutoLogin.isChecked = false;
      return this.press(p.btnDangNhap);
    },
    lobby() {
      const c = this.cls('LobbyViewController');
      const l = c && c.Instance;
      return l && l.isValid && l.mapSingleJackPotLobby ? l : null;
    },
    // Every single jackpot label the lobby's tiles hold, by tile id and index.
    labels() { const l = this.lobby(); return l ? Object.fromEntries([...l.mapSingleJackPotLobby].map(([k, v]) => [k, v && v.isValid ? v.string : null])) : null; },
    // The lobby scrolled to a tile, as its own banner does (LobbyViewController.onScrollBanner): a label it does not show never counts up.
    scrollTo(tile) { const l = this.lobby(); if (!l) return false; l.onScrollBanner(tile); return true; },
    // The lobby asking for the jackpot rows again (WSMiniGamesHandle.subcribeGame): the pump pushes only what moved.
    askJackpots() { const h = this.manager('WSMiniGamesHandle'); if (!h) return false; h.subcribeGame(true); return true; },
    // The jackpot table the lobby uses, against the client's own defaults: the games whose entry differs in either object.
    jackpotTable() {
      let m = null;
      try { m = window.__require('JackpotConfigManager'); } catch (e) { return null; }
      const used = m.JackpotConfigManager.jackpotConfig;
      const own = new m.JackpotConfig();
      const unlike = (a, b) => [...new Set([...Object.keys(a), ...Object.keys(b)])].filter((k) => JSON.stringify(a[k]) !== JSON.stringify(b[k]));
      return { gameIdMapping: unlike(used.gameIdMapping, own.gameIdMapping), jackpots: unlike(used.jackpots, own.jackpots), sortsKept: JSON.stringify(used.sorts) === JSON.stringify(own.sorts), games: Object.keys(own.jackpots).length };
    },
    table() {
      const c = this.live('EightGateController');
      return c ? {
        inGame: c.IsInGameEightGate, state: c.gameState, sid: c.sessionID, users: c.lbTotalUserInRoom && c.lbTotalUserInRoom.string, jackpot: c.lbJackpotValue && c.lbJackpotValue.string,
        gates: [...c.listMoneyAllUserBet],
      } : null;
    },
    popup(name) { const p = this.live(name); return p ? { opacity: p.node.opacity, scale: p.node.scale, x: Math.round(p.node.x), y: Math.round(p.node.y) } : null; },
    closePopup(name) { const p = this.live(name); if (p) { if (typeof p.hide === 'function') p.hide(); else p.node.destroy(); } },
  };
  window.__bm = h;
  const hook = () => {
    if (!window.cc || typeof cc._throw !== 'function') { setTimeout(hook, 50); return; }
    const thrown = cc._throw;
    cc._throw = function bmThrown(error) {
      try { window.__bmThrown(String((error && error.stack) || error).split('\n').slice(0, 4).join(' | ')); } catch (e) { /* closing */ }
      return thrown.apply(this, arguments);
    };
  };
  hook();
}

class StepFailed extends Error {}
const rec = { startedAt: Date.now(), steps: [], errors: [], foreign: [], httpErrors: [], chat: [], page: null };
function step(name, ok, detail) {
  rec.steps.push({ name, ok: Boolean(ok), atMs: Date.now() - rec.startedAt, detail: detail ?? null });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
  if (!ok) throw new StepFailed(name);
}
const shot = (name) => rec.page.screenshot({ path: path.join(cfg.artifacts, `batmon-${cfg.portal}-${name}.png`) });
const ev = (fn, arg) => rec.page.evaluate(fn, arg);

async function main(browser) {
  worker(['game-switch', '601', 'open', '--by', 'e2e-batmon', '--note', 'genb-batmon-flow']);
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  const page = await context.newPage();
  rec.page = page;
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (['http:', 'https:', 'ws:', 'wss:'].includes(url.protocol) && url.host !== siteHost) rec.foreign.push(`${url.origin}${url.pathname}`);
  });
  context.on('response', (response) => {
    if (response.status() >= 500) rec.httpErrors.push(`${new URL(response.url()).pathname} ${response.status()}`);
  });
  // What the login was answered, without its tokens: the names it sent, the code and message it got.
  const login = { sent: null, got: null };
  context.on('response', async (response) => {
    if (new URL(response.url()).pathname !== '/api/user/login') return;
    const body = await response.json().catch(() => null);
    login.sent = Object.keys(JSON.parse(response.request().postData() ?? '{}'));
    login.got = { http: response.status(), status: body?.status, code: body?.code, message: body?.message };
  });
  context.on('weberror', (e) => rec.errors.push(String(e.error().stack ?? e.error()).split('\n').slice(0, 4).join(' | ').slice(0, 500)));
  await context.exposeBinding('__bmThrown', (_, text) => rec.errors.push(text));
  await context.addInitScript(installHelpers);
  page.on('websocket', (ws) => ws.on('framereceived', (f) => {
    if (typeof f.payload !== 'string') return;
    try {
      const frame = JSON.parse(f.payload);
      const body = Array.isArray(frame) ? frame.find((part, i) => i > 0 && part && typeof part === 'object' && !Array.isArray(part)) : null;
      if (body && body.cmd === 6008) rec.chat.push(body);
    } catch { /* not JSON: no frame of this table */ }
  }));

  // 1.
  await page.goto(cfg.base);
  let lastPress = 0;
  const token = await until(async () => {
    const s = await ev(() => (window.__bm && window.__bm.login() ? window.__bm.manager('CaptchaManager')?.getToken() : null)).catch(() => null);
    if (s) return s;
    if (Date.now() - lastPress > 5_000 && await ev(() => window.__bm.pressHandler('onClickDangNhap')).catch(() => false)) lastPress = Date.now();
    return null;
  }, 150_000);
  step('the login popup with a captcha', token);
  // On a busy machine the popup may still be drawing its captcha: pressed then, the client sends none and is refused. Pressed again, as a player would.
  let inLobby = false;
  for (let press = 0; press < 3 && !inLobby; press++) {
    await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
    login.got = null;
    const latest = await ev(() => window.__bm.manager('CaptchaManager').getToken());
    await ev(([u, p, c]) => window.__bm.logIn(u, p, c), [cfg.username, cfg.password, answerOf(latest)]);
    await until(() => Promise.resolve(login.got), 30_000);
    if (login.got?.status === 'OK') inLobby = await until(() => ev(() => Boolean(window.__bm.manager('GamePlayManager')?.token && window.__bm.lobby())).catch(() => false), 60_000);
  }
  step('logged in: the lobby', inLobby, login);

  // 2.
  const table = await ev(() => window.__bm.jackpotTable());
  // The profile's table differs from the client's own by the games this backend added (88, 89, 98 since); 601's is among them.
  step('the lobby\'s jackpot table: vgmn_99 among its jackpots, the client\'s own order kept', table && table.sortsKept && table.gameIdMapping.includes('vgmn_99') && table.jackpots.includes('vgmn_99'), table);
  const pool = () => Number(query('SELECT amount FROM game.jackpot_pool WHERE game_id = 601'));
  // The tile is scrolled to first: a label the lobby hides has its scheduler paused and never counts up (LobbyViewController.hideNodeOutOfView2 +
  // GameUtils.runAnimationMoneyWithColom). Asked more than once, for the lobby reads every other answer (isCountUpdateJackpot % 2) — as Hắc Hồng's flow.
  await ev(() => window.__bm.scrollTo('vgmn_99'));
  await page.waitForTimeout(1_000);
  const labelled = await until(async () => {
    await ev(() => window.__bm.askJackpots());
    const l = await ev(() => window.__bm.labels());
    return digits(l?.vgmn_990) >= 50_000_000 ? l : null;
  }, 60_000, 3_000);
  await shot('lobby');
  step('the tile\'s jackpot label: the pool', labelled, labelled ?? await ev(() => window.__bm.labels()));

  // 3.
  const opened = await ev(() => { const l = window.__bm.lobby(); l.onClickIConGame(null, 'vgmn_99'); return true; });
  // The jackpot's label counts up from nothing as the scene opens: read once it is there.
  const seated = await until(async () => { const t = await ev(() => window.__bm.table()).catch(() => null); return t && Number(t.users) > 20 && t.gates.every((v) => v > 0) && digits(t.jackpot) >= 50_000_000 ? t : null; }, 150_000);
  await shot('table');
  step('the scene: the guests counted, their chips on every gate', opened && seated, seated ?? await ev(() => window.__bm.table()).catch(() => null));

  // 4.
  const said = await until(() => (rec.chat.length >= 3 ? rec.chat : null), 120_000, 500);
  await page.waitForTimeout(1_500);
  await shot('chat');
  step('the guests chat', said, rec.chat.slice(0, 8));
  const grown = await until(async () => { const t = await ev(() => window.__bm.table()); return digits(t.jackpot) > digits(seated.jackpot) ? t.jackpot : null; }, 90_000, 500);
  step('the pool grew by the next round\'s end', grown, { before: seated.jackpot, after: grown, ledger: pool() });

  // 5. Asked with time left before the close: the command waits for it, and fails if the round did not pop.
  const asked = await until(() => {
    if (query("SELECT count(*) FROM game.batmon_round WHERE game_id = 601 AND status = 1 AND closes_at > now() + interval '12 seconds'") !== '1') return null;
    worker(['jackpot-pop', '601', '--gate', String(POP_GATE), '--by', 'e2e-batmon', '--note', 'genb-batmon-flow']);
    return true;
  }, 120_000, 500);
  const popped = asked && await until(() => ev(() => {
    const c = window.__bm.live('EightGateController');
    const ids = window.__require('Utils8gate').default;
    return c && c.isJackpot && c.results ? { gates: c.results.map((id) => ids.ConvertIdToGateIndex(id)), money: c.moneyJackpot } : null;
  }), 30_000);
  // The round's end frame tells the pool after the pop (§6.6 tJpV: the seed again); the label keeps the pool until the dragon has gone.
  step(`gate ${POP_GATE} asked: the round's four wheels stop on it, the pool back at its seed`, popped && popped.gates.every((gate) => gate === POP_GATE) && popped.money === 50_000_000 && pool() === 50_000_000, popped);
  const dragon = await until(() => ev(() => {
    const c = window.__bm.live('EightGateController');
    const playing = c && c.animationJackpot && c.animationJackpot.node.active ? c.animationJackpot.getCurrent(0) : null;
    return playing && playing.animation.name === 'rong' ? c.lbJackpotValue.string : null;
  }), 30_000);
  await page.waitForTimeout(2_500); // the dragon, half way
  await shot('jackpot');
  step('the wheels stopped, the jackpot shown over the pool it paid', dragon && digits(dragon) > 50_000_000, dragon);

  // 6.
  for (const [what, handler, component] of POPUPS) {
    const before = rec.errors.length;
    const pressed = await ev((name) => window.__bm.pressHandler(name), handler) || await ev((name) => { const c = window.__bm.live('EightGateController'); c[name](); return 'its handler called'; }, handler);
    const shown = await until(() => ev((name) => window.__bm.popup(name), component), 15_000);
    await page.waitForTimeout(1_500);
    await shot(`popup-${component}`);
    step(`${what} (${component}) opens without an error`, shown && rec.errors.length === before, { pressed, shown, errors: rec.errors.slice(before, before + 3) });
    await ev((name) => window.__bm.closePopup(name), component);
    await page.waitForTimeout(700);
  }
}

let ok = true;
const browser = await chromium.launch({
  headless: env.E2E_HEADED !== '1',
  executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
  args: siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${siteAddress.hostname}`],
});
try {
  await main(browser);
} catch (error) {
  ok = false;
  await shot('failed').catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
} finally {
  await browser.close();
}
for (const [name, seen] of [['no uncaught error', rec.errors], ['no request to another origin', rec.foreign], ['no HTTP 5xx', rec.httpErrors]]) {
  console.log(`${seen.length === 0 ? 'PASS' : 'FAIL'} ${name}${seen.length === 0 ? '' : ` — ${JSON.stringify(seen.slice(0, 5))}`}`);
  ok = ok && seen.length === 0;
}
const { page: _page, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-batmon-flow.json`), JSON.stringify({ portal: cfg.portal, ok, ...kept }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-batmon-flow`);
process.exit(ok ? 0 : 1);
