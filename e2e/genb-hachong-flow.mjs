#!/usr/bin/env node
// Hắc Hồng (610, the client's vgmn_88; docs/cong/go88/HOP-DONG-HAC-HONG.md) through a gen B portal's client with its virtual table on (§8.5),
// on the site e2e/genb-local.mjs makes (phase hachong-flow), in a phone's Chromium held landscape, driven through the client's own components.
//   1. 610's switch opened on this run's database; logged in through the login popup (the captcha's answer read from the test database)
//   2. the lobby: vgmn_88 is in the jackpot table it was served and not in the client's own (profile jackpotConfig, §11); the row it files
//      under gid 88 = the pool — and the tile's label with it, on a release that carries the JP patch (VA-CLIENT, 7aa7b1547)
//   3. the tile: the scene; the round's guests counted (tTU), chips of theirs on Đỏ, Đen and four entries more, the jackpot label = the pool
//   4. a guest's chat line comes while the page watches, and the pool has grown by the round's end
//   5. 🔴 the guests moved no money: no row of theirs among the round's players, no ledger entry, no wallet — and the pool grew by their stakes
//   5b. a round of my own by the table's buttons (Đỏ and bích of the smallest chip): the ledger charged, and the reveal paid — the 5006
//       told me what I got, the card socket pushed my new balance and the client carries it (the label on the felt lags: §12, package Z)
//   5c. out to the lobby by the table's own way back and in again by the tile
//   6. the admin's ask for the hearts entry (the worker's jackpot-pop): that round shows a straight flush of hearts, the page the jackpot
//   7. the six popups, each opened by its button's handler: shown, no error
// E2E_HACHONG_SHORT=1 keeps 1, 2, 3 and 5b alone — the scene and one round of my own, for the second portal of a pass.
// Every step demands no uncaught error (the client's own throws, through cc._throw, among them), no request to another origin, no HTTP 5xx;
// what the browser throws while it is torn down, once the flow is over, is named at the end rather than failed on.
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
  console.error('genb-hachong-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=hachong-flow)');
  process.exit(2);
}
const siteHost = new URL(cfg.base).host;
const siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
const GAME = 610;
// The entry the admin pops: hearts (eid 8, contract §3) — the pool pops on a suit entry alone, the round showing a straight flush of it.
const POP_ENTRY = 8;
const HEART = 3;
const SEED = 50_000_000;
const ENTRIES = 9;
// The second portal of a pass: into the scene and one round of my own, no more (the lead's ask of 27/12).
const SHORT = env.E2E_HACHONG_SHORT === '1';
const POPUPS = [
  ['the rules', 'onClickedFAQBtn', 'HHPopupFAQRemote'],
  ['the bet history', 'onClickedLSCBtn', 'HHPopupLSC'],
  ['the jackpot history', 'onClickedLSHBtn', 'HHPopupLSH'],
  ['the players', 'onClickedPlayerListBtn', 'HHPopupPlayerList'],
  ['the settings', 'onClickedSettingBtn', 'HHPopupSetting'],
  ['the ranking', 'onClickedBXHBtn', 'HHPopupBXH'],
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
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh', [`Jackpot__Games__${GAME}__Enabled`]: 'true', Identity__RegistrationOpen: 'false' },
  });
  if (run.status !== 0) throw new Error(`worker ${args[0]} (${run.status}): ${run.stdout} ${run.stderr}`);
}
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
const digits = (text) => (text == null ? null : Number(String(text).split('.')[0].replace(/[^0-9]/g, '') || 'NaN'));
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
    // The jackpot table the lobby uses, against the client's own defaults: the games whose entry differs in either object.
    jackpotTable() {
      let m = null;
      try { m = window.__require('JackpotConfigManager'); } catch (e) { return null; }
      const used = m.JackpotConfigManager.jackpotConfig;
      const own = new m.JackpotConfig();
      const unlike = (a, b) => [...new Set([...Object.keys(a), ...Object.keys(b)])].filter((k) => JSON.stringify(a[k]) !== JSON.stringify(b[k]));
      return { gameIdMapping: unlike(used.gameIdMapping, own.gameIdMapping), jackpots: unlike(used.jackpots, own.jackpots), sortsKept: JSON.stringify(used.sorts) === JSON.stringify(own.sorts), mapsHacHong: used.gameIdMapping.vgmn_88 };
    },
    // The felt as the scene holds it: the round, the count, the jackpot label, what every entry shows of OTHER people's chips, and the chairs.
    table() {
      const c = this.live('HHController');
      if (!c) return null;
      const items = [...this.all('HHBetItem')].sort((a, b) => a.betId - b.betId);
      const seats = this.manager('GbTablePlayerJoinRoomManager');
      return {
        sid: c.SessionID,
        users: c.lbTotalAllUsersCount && c.lbTotalAllUsersCount.string,
        jackpot: c.lbJackpot && c.lbJackpot.string,
        entries: items.map((i) => (i.moneyInfo && i.moneyInfo.lbMoneyOfOther ? i.moneyInfo.lbMoneyOfOther.string : null)),
        mine: items.map((i) => (i.moneyInfo && i.moneyInfo.lbMoneyOfMine ? i.moneyInfo.lbMoneyOfMine.string : null)),
        seats: seats && seats.dictPlayersInTable ? [...seats.dictPlayersInTable.keys()] : null,
        won: [...(c.entriesWinID || [])],
        jackpotWon: c.currentWinJackpotMoney,
      };
    },
    // The chips the table offers, which one it holds, and one chosen by its own button (GbTableGameChipSelector.onClickedChooseBetBtn).
    chips() { const s = this.live('GbTableGameChipSelector'); return s ? { values: [...s.config.LIST_BET_CHIP_VALUES], chosen: s.CurrentBetValue, index: s.currentIndex } : null; },
    chip(index) {
      const selector = this.live('GbTableGameChipSelector');
      const node = selector && selector.lsChipsNode[index];
      const button = node && (node.getComponent(cc.Button) || node.getComponentInChildren(cc.Button));
      if (!this.press(button) && selector.currentIndex !== index) return null;
      return selector.CurrentBetValue;
    },
    // A bet placed with the entry's own button, as a finger would (GbTableGameBetItem.onClickedBetBtn → HHBetItem.sendBetting);
    // where the felt has no cc.Button of its own the entry's handler is called, the one its prefab wires. Says why when it cannot.
    bet(entry) {
      const c = this.live('HHController');
      const item = this.all('HHBetItem').find((i) => i.betId === entry);
      if (!c) return { why: 'the scene is not up' };
      if (!item) return { why: `no entry ${entry} on the felt` };
      if (!c.AllowPlaceBet) return { why: 'the table is not taking bets' };
      const button = item.getComponent(cc.Button) || item.node.getComponentInChildren(cc.Button);
      const pressed = this.press(button);
      if (!pressed) item.onClickedBetBtn();
      return { entry, chip: c.CurrentBetSelected, sid: c.SessionID, by: pressed ? 'its button' : 'its handler' };
    },
    // The road panel (HHStatistic): how long its history is, whether it has drawn its marks, and how many are up.
    road() {
      const s = this.live('HHStatistic');
      return s ? { history: s.history.length, drawn: s.isInited, marks: s.lsItems.filter((i) => i.node.active).length, spade: s.lbSpadePercent && s.lbSpadePercent.string } : null;
    },
    // What the table holds of my own money: the balance LABEL, the gold the client itself carries (what the 317 left on
    // GamePlayManager), what the label last counted to, what the round paid me, and whether the client would redraw the label now.
    purse() {
      const c = this.live('HHController');
      const manager = this.manager('GamePlayManager');
      const common = this.manager('CardGameCommonRequest');
      return c && c.lbMoneyUser
        ? {
          gold: c.lbMoneyUser.string,
          carried: manager ? manager.gold : null,
          counted: c.tempGold,
          won: c.winMoneyAmount,
          behind: c.lbMoneyWinBehindAvatar && c.lbMoneyWinBehindAvatar.string,
          winNode: c.nodeWinMoney ? c.nodeWinMoney.activeInHierarchy : null,
          redraws: common ? common.isCanGetREFRESH_MONEY : null,
          taking: c.AllowPlaceBet,
          sid: c.SessionID,
        }
        : null;
    },
    // Out to the lobby by the menu's own "back" (HHMainMenu.onClickedBackBtn → HHController.backToLobby), the table's own if it is hidden.
    leave() {
      const menu = this.live('HHMainMenu');
      if (menu) { menu.onClickedBackBtn(); return "the menu's back"; }
      const c = this.live('HHController');
      if (!c) return false;
      c.backToLobby(false);
      return "the table's back";
    },
    // One tile's jackpot label, and whether its node is drawn: a label the lobby does not show has its scheduler paused and never ticks.
    label(tile) {
      const l = this.lobby();
      const label = l && l.mapSingleJackPotLobby.get(tile + '0');
      return label && label.isValid ? { text: label.string, shown: label.node.activeInHierarchy } : null;
    },
    // The lobby scrolled to a tile, as its own banner does (LobbyViewController.onScrollBanner): what it shows is what it draws.
    scrollTo(tile) { const l = this.lobby(); if (!l) return false; l.onScrollBanner(tile); return true; },
    // The lobby asking for the jackpot rows again (WSMiniGamesHandle.subcribeGame): the pump pushes only what moved.
    askJackpots() { const h = this.manager('WSMiniGamesHandle'); if (!h) return false; h.subcribeGame(true); return true; },
    // Why a tile's jackpot label may stay at nothing: what the lobby filed under the game id, and whether the tile takes a label at all.
    jackpotRows(tile, gid) {
      let data = null;
      try { data = window.__require('MiniGameData').MiniGameJackPotData.getInstance(); } catch (e) { return { reached: String(e) }; }
      const l = this.lobby();
      const icon = l && l.mapClickLobby ? l.mapClickLobby.get(tile) : null;
      return {
        filed: Object.keys(data.jackPots || {}),
        rows: (data.jackPots || {})[gid] || null,
        raw: (data.rawData || []).filter((r) => r && r.gid === gid),
        tile: icon ? { comingSoon: icon.isCommingSoonGame() } : null,
        counted: l ? l.isCountUpdateJackpot : null,
        old: l && l.mapJackPotOldValue ? l.mapJackPotOldValue.get(tile + '0') : null,
      };
    },
    popup(name) { const p = this.live(name); return p ? { opacity: p.node.opacity, scale: p.node.scale, x: Math.round(p.node.x), y: Math.round(p.node.y) } : null; },
    // The rules popup's own pages: the images it took in (PopupFAQRemote.fetchImg fills faqContents) and whether one of them is on its sprite.
    faqPages(name) {
      const p = this.live(name);
      return p ? { pages: (p.faqContents || []).length, drawn: Boolean(p.contentImage && p.contentImage.spriteFrame), urls: (p.config && p.config.URLs) || null } : null;
    },
    closePopup(name) { const p = this.live(name); if (p) { if (typeof p.hide === 'function') p.hide(); else p.node.destroy(); } },
  };
  window.__hh = h;
  const hook = () => {
    if (!window.cc || typeof cc._throw !== 'function') { setTimeout(hook, 50); return; }
    const thrown = cc._throw;
    cc._throw = function hhThrown(error) {
      try { window.__hhThrown(String((error && error.stack) || error).split('\n').slice(0, 4).join(' | ')); } catch (e) { /* closing */ }
      return thrown.apply(this, arguments);
    };
  };
  hook();
}

class StepFailed extends Error {}
// Defects of the RELEASED client this flow records and names rather than fails on — each one the client lane's to patch, not the server's:
//  · the lobby's jackpot frame carries no Thần Tài row and the release reads it unguarded, so every lobby update dies before the tiles'
//    labels: patched in the client's source already (docs/cong/go88/VA-CLIENT.md "Vá JP", 7aa7b1547, T588/JackpotsNode.ts:88), not in a build;
//  · Hắc Hồng's road panel: HHDragonTail.showPopUp reads t[t.length] with no guard while startIndex is 0
//    (subgames/hachong/scripts/T122/HHDragonTail.ts:286), so HHStatistic.onUpdateLastRoundHandle dies before a mark is drawn. Not patched;
//  · _updateColorTransition on a cc.Button whose node is gone: the engine's own setter reads _getTarget().color, and _getTarget() is
//    `this.target ? this.target : this.node` (cocos2d-js-min.46407.js) — both null once the button went with its scene. Measured on the
//    served build in the step that goes back out to the lobby and in again, where the table's own buttons are destroyed (every step's
//    `thrown` below says which step a throw rode on). Nothing of the money path is in it; the lane of Đào Vàng records the same throw
//    of the same release (e2e/genb-daovang-flow.mjs:146-149).
const KNOWN = [/onUpdateJackPotMini/, /showPopUp/, /_updateColorTransition/];
const known = (text) => KNOWN.some((one) => one.test(text));
const rec = { startedAt: Date.now(), steps: [], errors: [], foreign: [], httpErrors: [], chat: [], ends: [], money: [], faq: [], lobbyFrames: 0, lobbyRows: [], lastGids: [], thrownInPlay: null, seen: 0, page: null };
// Every step carries what was thrown since the step before it: a throw of the client is read back to the step it rode on, named or not.
function step(name, ok, detail) {
  const thrown = rec.errors.slice(rec.seen);
  rec.seen = rec.errors.length;
  rec.steps.push({ name, ok: Boolean(ok), atMs: Date.now() - rec.startedAt, thrown, detail: detail ?? null });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
  if (thrown.length > 0) console.log(`NOTE thrown in that step — ${JSON.stringify(thrown.slice(0, 3))}`);
  if (!ok) throw new StepFailed(name);
}
const shot = (name) => rec.page.screenshot({ path: path.join(cfg.artifacts, `hachong-${cfg.portal}-${name}.png`) });
const ev = (fn, arg) => rec.page.evaluate(fn, arg);

async function main(browser) {
  worker(['game-switch', String(GAME), 'open', '--by', 'e2e-hachong', '--note', 'genb-hachong-flow']);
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
  // The two pages behind the "?" button, asked of the portal by name (Platform.Api SimmsJsonRest.Faq, the key hacHong).
  context.on('response', (response) => {
    const name = new URL(response.url()).pathname.split('/').pop();
    if (/^hachong-(rules|hu)-landscape-[0-9a-f]{8}\.png$/.test(name)) rec.faq.push({ name, status: response.status() });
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
  // The client says both of the things that decide whether the felt's balance label is redrawn (HHController:203, :333): kept beside the
  // balance pushes, in one order, so a label left behind can be read back to its cause.
  page.on('console', (message) => {
    const said = message.text();
    if (/coinMovePayoutDone|onReceiveMessage REFRESH MONEY/.test(said)) rec.money.push({ said: said.slice(0, 80), atMs: Date.now() - rec.startedAt });
  });
  await context.exposeBinding('__hhThrown', (_, text) => rec.errors.push(text));
  await context.addInitScript(installHelpers);
  page.on('websocket', (ws) => ws.on('framereceived', (f) => {
    if (typeof f.payload !== 'string') return;
    try {
      const frame = JSON.parse(f.payload);
      const body = Array.isArray(frame) ? frame.find((part, i) => i > 0 && part && typeof part === 'object' && !Array.isArray(part)) : null;
      if (body && body.cmd === 5008) rec.chat.push(body);
      // The lobby's jackpot frame, to tell "no row for 88" from "a row the lobby did not draw" (§11).
      if (body && body.cmd === 10000 && Array.isArray(body.Js)) {
        rec.lobbyFrames += 1;
        rec.lastGids = [...new Set(body.Js.map((row) => row.gid))].sort((a, b) => a - b);
        const hh = body.Js.filter((row) => row.gid === 88);
        if (hh.length > 0) rec.lobbyRows.push(hh);
      }
      if (body && body.cmd === 5006) rec.ends.push({ sid: body.sid, e: body.rs?.e, d: body.rs?.d, tc: body.rs?.tc, tJpV: body.tJpV, wm: body.p?.wm ?? null });
      // The balance push of their own card socket, 317 REFRESH_MONEY_SYN with As.gold (SimmsJsonSocketDialect): what the client is TOLD
      // its money is. The label is a step further on, and the client's own business (§9).
      if (body && body.cmd === 317 && body.As) rec.money.push({ gold: Number(body.As.gold), atMs: Date.now() - rec.startedAt });
    } catch { /* not JSON: no frame of this table */ }
  }));

  // 1.
  await page.goto(cfg.base);
  let lastPress = 0;
  const token = await until(async () => {
    const s = await ev(() => (window.__hh && window.__hh.login() ? window.__hh.manager('CaptchaManager')?.getToken() : null)).catch(() => null);
    if (s) return s;
    if (Date.now() - lastPress > 5_000 && await ev(() => window.__hh.pressHandler('onClickDangNhap')).catch(() => false)) lastPress = Date.now();
    return null;
  }, 150_000);
  step('the login popup with a captcha', token);
  // On a busy machine the popup may still be drawing its captcha: pressed then, the client sends none and is refused. Pressed again, as a player would.
  let inLobby = false;
  for (let press = 0; press < 3 && !inLobby; press++) {
    await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
    login.got = null;
    const latest = await ev(() => window.__hh.manager('CaptchaManager').getToken());
    await ev(([u, p, c]) => window.__hh.logIn(u, p, c), [cfg.username, cfg.password, answerOf(latest)]);
    await until(() => Promise.resolve(login.got), 30_000);
    if (login.got?.status === 'OK') inLobby = await until(() => ev(() => Boolean(window.__hh.manager('GamePlayManager')?.token && window.__hh.lobby())).catch(() => false), 60_000);
  }
  step('logged in: the lobby', inLobby, login);

  // 2. vgmn_88 is the client's own game id (88) and is NOT in its own jackpot table: the profile's adds it, so the tile gets a label (§11).
  const served = await ev(() => window.__hh.jackpotTable());
  step(
    "the lobby's jackpot table: vgmn_88 among its jackpots, its game id the client's own",
    served && served.sortsKept && served.mapsHacHong === 88 && !served.gameIdMapping.includes('vgmn_88') && served.jackpots.includes('vgmn_88'),
    served);
  const pool = () => Number(query(`SELECT amount FROM game.jackpot_pool WHERE game_id = ${GAME}`));
  const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
  // My wallet in the ledger (player_main, kind 1): what the balance on screen is held against.
  const myGold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
  // The tile is scrolled to first, as the client's own banner does: a label the lobby hides has its scheduler paused and never counts up
  // (LobbyViewController.hideNodeOutOfView2 + GameUtils.runAnimationMoneyWithColom, which schedules on the cc.Label). The lobby is then
  // asked again (WSMiniGamesHandle.subcribeGame): the pump pushes a row only while it moves, and nobody real is betting here — the guests
  // pay nothing. Asked more than once, for the lobby reads every OTHER answer (isCountUpdateJackpot % 2, LobbyViewController.ts:1087).
  await ev(() => window.__hh.scrollTo('vgmn_88'));
  await rec.page.waitForTimeout(1_000);
  const filed = await until(async () => {
    await ev(() => window.__hh.askJackpots());
    const seen = await ev(() => window.__hh.jackpotRows('vgmn_88', 88));
    return seen && seen.rows && seen.rows.length === 1 && seen.rows[0].jackPot === pool() ? seen : null;
  }, 90_000, 3_000);
  step(
    "the lobby filed Hắc Hồng's row: one row under gid 88, b 0, the pool, on a tile that is not coming soon",
    filed && filed.rows[0].betting === 0 && filed.rows[0].assetID === 1 && filed.tile && filed.tile.comingSoon === false,
    { pool: pool(), frames: rec.lobbyFrames, withHacHong: rec.lobbyRows.length, gids: rec.lastGids, filed });
  // 🔴 The LABEL is drawn only by a release carrying the JP patch (docs/cong/go88/VA-CLIENT.md, "Vá JP", 7aa7b1547, T588/JackpotsNode.ts:88):
  // without it the lobby throws in JackpotsNode.onUpdateJackPotMini on the first line of onUpdateJackPot's loop — the jackpot frame carries
  // no Thần Tài row — and never reaches the tiles at all. The row above is the server's part; the label is asked of a build that has the patch.
  const patched = !rec.errors.some((e) => /onUpdateJackPotMini/.test(e));
  const labelled = patched
    ? await until(async () => {
      await ev(() => window.__hh.askJackpots());
      const one = await ev(() => window.__hh.label('vgmn_88'));
      return one && digits(one.text) === pool() ? one : null;
    }, 60_000, 3_000)
    : null;
  await shot('lobby');
  step(
    patched ? "the tile's jackpot label: the pool" : "the tile's jackpot label: this release cannot draw one (the JP patch is not in it)",
    patched ? Boolean(labelled) : Boolean(filed),
    { patched, pool: pool(), label: (labelled ?? await ev(() => window.__hh.label('vgmn_88')))?.text ?? null });

  // 3.
  const opened = await ev(() => { const l = window.__hh.lobby(); l.onClickIConGame(null, 'vgmn_88'); return true; });
  // The jackpot's label counts up from nothing as the scene opens: read once it is there. The guests' chips go down over the betting time.
  // Their chips go where the felt's own crowd goes: Đỏ and Đen take most of the money, so those two always show; sảnh, đôi and thùng
  // are thin (HacHongVirtualPlan.Appetite), so six of the nine is what a round reliably covers — never all nine (contract §8.5).
  // 🔴 The felt fills over the twenty minutes after V921's version takes effect — a name is judged by the settings in force when its own
  // stint began (CrowdNames) — so this waits far longer than a round: on a run whose database the migrator has just made, not a defect.
  const seated = await until(async () => {
    const t = await ev(() => window.__hh.table()).catch(() => null);
    const on = t ? t.entries.filter((v) => v).length : 0;
    return t && Number(t.users) > 20 && on >= 6 && t.entries[0] && t.entries[1] && digits(t.jackpot) >= SEED ? t : null;
  }, 900_000, 2_000);
  await shot('table');
  step(
    'the scene: the guests counted, their chips on Đỏ, Đen and four entries more',
    opened && seated && seated.entries.length === ENTRIES,
    seated ?? await ev(() => window.__hh.table()).catch(() => null));
  const road = await ev(() => window.__hh.road());
  const roadDrawn = !rec.errors.some((e) => /showPopUp/.test(e));
  step(
    roadDrawn ? 'the road panel drew the rounds behind it' : 'the road panel: this release cannot draw it (HHDragonTail reads past its history)',
    roadDrawn ? Boolean(road && road.drawn && road.marks > 0) : Boolean(road),
    { drawn: roadDrawn, road });
  step('the felt seats guests, and none of my own chips is down', (seated.seats?.length ?? 0) > 0 && seated.mine.every((v) => !v), { seats: seated.seats, mine: seated.mine });

  // 4.
  if (!SHORT) {
    const said = await until(() => (rec.chat.length >= 3 ? rec.chat : null), 150_000, 500);
    await page.waitForTimeout(1_500);
    await shot('chat');
    // A line as CHD:265-281 reads it: uid a string, fu the name, mgs the words — every one of a guest, nobody real having typed.
    step(
      'the guests chat',
      said && said.every((line) => typeof line.uid === 'string' && line.fu && line.mgs),
      rec.chat.slice(0, 8).map((c) => ({ uid: c.uid, fu: c.fu, mgs: c.mgs })));
    const grown = await until(async () => { const t = await ev(() => window.__hh.table()); return digits(t.jackpot) > digits(seated.jackpot) ? t.jackpot : null; }, 120_000, 500);
    step("the pool grew by the next round's end", grown, { before: seated.jackpot, after: grown, ledger: pool() });

    // 5. 🔴 The guests are names, not players: display only (§8.5).
    const guests = {
      names: Number(query('SELECT count(*) FROM identity.player WHERE kind = 3')),
      rows: Number(query(`SELECT count(*) FROM game.hachong_round_player AS p JOIN identity.player AS q ON q.id = p.player_id WHERE q.kind = 3`)),
      entries: Number(query("SELECT count(*) FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id JOIN identity.player AS q ON q.id = a.owner_id WHERE a.kind = 1 AND q.kind = 3")),
      accounts: Number(query('SELECT count(*) FROM ledger.account AS a JOIN identity.player AS q ON q.id = a.owner_id WHERE a.kind = 1 AND q.kind = 3')),
      pool: pool(),
    };
    step('the guests moved no money: no bet of theirs, no ledger entry, no account', guests.names > 0 && guests.rows === 0 && guests.entries === 0 && guests.accounts === 0, guests);
    step('the pool grew past its seed although nobody real bet', guests.pool > SEED, guests);
  }

  // 5b. 🔴 A round of my own, placed with the table's own buttons (the lead's ask of 27/12): the smallest chip on Đỏ (eid 0), Đen (eid 1)
  //     and bích (eid 5) — two colour entries and one suit. Three cards are two of a colour at the least, so one of Đỏ and Đen always
  //     pays its 2.00 (Games.HacHong.Paytable): the round pays me whatever it deals, and the payout below is measured every run, never
  //     on the luck of the deal. The balance the page shows is read against the ledger, before and after the payout.
  const chips = await ev(() => window.__hh.chips());
  const smallest = chips ? chips.values.indexOf(Math.min(...chips.values)) : -1;
  const chip = smallest < 0 ? null : await ev((i) => window.__hh.chip(i), smallest);
  step('the table offers its chips, the smallest chosen', chip !== null && chip > 0 && chip <= myGold() / 3, { chips, smallest, chip });
  let goldAtBet = 0;
  let pressing = null;
  // All three bets must land in ONE round: pressed only with time left before the close, Đỏ, Đen and bích one straight after the other.
  const placed = await until(async () => {
    if (query(`SELECT count(*) FROM game.hachong_round WHERE game_id = ${GAME} AND status = 1 AND closes_at > now() + interval '6 seconds'`) !== '1') {
      pressing = 'no round is taking bets';
      return null;
    }
    goldAtBet = myGold();
    const red = await ev(() => window.__hh.bet(0));
    const black = await ev(() => window.__hh.bet(1));
    const suit = await ev(() => window.__hh.bet(5));
    pressing = { red, black, suit };
    return red.entry !== undefined && black.entry !== undefined && suit.entry !== undefined ? { red, black, suit } : null;
  }, 150_000, 1_000);
  const roundId = placed && query(`SELECT id FROM game.hachong_round WHERE game_id = ${GAME} AND counter = ${placed.red.sid}`);
  // What the ledger holds of my round, read rather than assumed: a press the felt swallowed would show as a missing row here.
  const betsOf = () => (roundId ? query(`SELECT coalesce(string_agg(entry || ':' || amount, ',' ORDER BY entry), '') FROM game.hachong_bet WHERE round_id = ${roundId} AND player_id = ${playerId}`) : '');
  const taken = Boolean(roundId) && await until(() => Promise.resolve(betsOf() === `0:${chip},1:${chip},5:${chip}` || null), 20_000, 250);
  const mine = taken && await ev(() => window.__hh.table());
  step(
    'my three bets went down by the table\'s buttons: Đỏ, Đen and bích, the ledger charged, the page showing my chips',
    taken && myGold() === goldAtBet - (3 * chip) && Boolean(mine.mine[0]) && Boolean(mine.mine[1]) && Boolean(mine.mine[5]),
    { chip, round: roundId, pressing, bets: betsOf(), before: goldAtBet, after: myGold(), mine: mine?.mine });
  const settled = await until(() => Promise.resolve(query(`SELECT status FROM game.hachong_round WHERE id = ${roundId}`) === '3' || null), 120_000, 500);
  const won = Number(query(`SELECT returned FROM game.hachong_round_player WHERE round_id = ${roundId} AND player_id = ${playerId}`));
  // 🔴 What the SERVER owes the page, all three read: the reveal told me what I got (5006 p.wm = the round's return), the card socket
  //    pushed my new balance (317 As.gold = the ledger), and the client is carrying it (GamePlayManager.gold). The label on the felt is one
  //    step further on and the client's own: it counts up only when the coins have landed (HHController.coinMovePayoutToMineDone →
  //    GamePlayManager.refreshMoneyUI), and the released build leaves it at the pre-payout figure — §12's third defect, package Z.
  const carried = settled && await until(async () => {
    const seen = await ev(() => window.__hh.purse());
    return seen && seen.carried === myGold() ? seen : null;
  }, 90_000, 500);
  await shot('payout');
  const purse = carried ?? await ev(() => window.__hh.purse());
  const told = rec.ends.find((e) => e.sid === placed.red.sid);
  const pushed = rec.money.filter((m) => m.gold === myGold()).length > 0;
  const drawn = Boolean(carried) && digits(purse.gold) === myGold();
  step(
    drawn
      ? 'the reveal paid: what I got, my new balance pushed, carried and drawn on the felt'
      : 'the reveal paid: what I got, my new balance pushed and carried (this release leaves the felt\'s label behind)',
    // The colour that came pays 2.00 of its stake, whatever the deal: a round that paid me nothing is a settlement that went wrong.
    settled && carried !== null && told !== undefined && told.wm === won && won >= 2 * chip && pushed,
    { ledger: myGold(), purse, staked: 3 * chip, returned: won, told: told ?? null, pushed, drawn, round: roundId });

  if (SHORT) return;

  // 5c. Out to the lobby by the table's own way back, and in again by the tile: the scene comes up on the round it finds.
  const left = await ev(() => window.__hh.leave());
  const outAgain = Boolean(left) && await until(() => ev(() => Boolean(window.__hh.lobby())).catch(() => false), 90_000);
  const backIn = outAgain
    && await ev(() => { const l = window.__hh.lobby(); l.onClickIConGame(null, 'vgmn_88'); return true; })
    && await until(() => ev(() => { const t = window.__hh.table(); return t && Number(t.users) > 0 ? t : null; }).catch(() => null), 120_000);
  await shot('again');
  step('out to the lobby by the table\'s way back, and in again by the tile', Boolean(backIn), { left, outAgain, users: backIn?.users, sid: backIn?.sid });

  // 6. Asked with time left before the close: the command waits for it, and fails if the round did not pop.
  const before = rec.ends.length;
  const asked = await until(() => {
    if (query(`SELECT count(*) FROM game.hachong_round WHERE game_id = ${GAME} AND status = 1 AND closes_at > now() + interval '6 seconds'`) !== '1') return null;
    worker(['jackpot-pop', String(GAME), '--gate', String(POP_ENTRY), '--by', 'e2e-hachong', '--note', 'genb-hachong-flow']);
    return true;
  }, 150_000, 500);
  const ended = asked && await until(() => Promise.resolve(rec.ends.slice(before).find((e) => e.tc === 2) ?? null), 90_000, 250);
  // A straight flush of hearts: three hearts in a row — the hearts entry, the straight, the flush and red all came, and tc = 2 is the pop's reveal.
  const hearts = ended && ended.d.every((card) => card % 4 === HEART) && ended.e.includes(POP_ENTRY) && ended.e.includes(2) && ended.e.includes(4);
  step(`the hearts entry asked: the round shows a straight flush of hearts`, hearts, ended);
  const shown = await until(() => ev(() => { const t = window.__hh.table(); return t && t.won.includes(8) ? t : null; }), 30_000);
  await page.waitForTimeout(3_000); // the congratulation, half way
  await shot('jackpot');
  step('the page shows the pop: the hearts entry won, the pool back at its seed', shown && pool() === SEED, { won: shown?.won, jackpotWon: shown?.jackpotWon, pool: pool() });

  // 7.
  for (const [what, handler, component] of POPUPS) {
    const errorsBefore = rec.errors.length;
    const pressed = await ev((name) => window.__hh.pressHandler(name), handler)
      || await ev((name) => { const c = window.__hh.live('HHMainMenu'); c[name](); return 'its handler called'; }, handler);
    const popup = await until(() => ev((name) => window.__hh.popup(name), component), 20_000);
    await page.waitForTimeout(1_500);
    await shot(`popup-${component}`);
    step(`${what} (${component}) opens without an error`, popup && rec.errors.slice(errorsBefore).every(known), { pressed, popup, errors: rec.errors.slice(errorsBefore, errorsBefore + 3) });
    if (component === 'HHPopupFAQRemote') {
      // The "?" button's own pages: the portal serves two for the key hacHong, and the popup draws the first of them.
      const pages = await until(() => ev((name) => window.__hh.faqPages(name), component).then((p) => (p && p.pages >= 2 ? p : null)).catch(() => null), 20_000);
      step('the "?" button drew the two pages the portal serves', Boolean(pages?.drawn) && rec.faq.length === 2 && rec.faq.every((one) => one.status === 200),
        { pages, asked: rec.faq });
      await shot('faq-page1');
    }
    await ev((name) => window.__hh.closePopup(name), component);
    await page.waitForTimeout(700);
  }

  // Everything thrown up to here was thrown in play, the closes of the popups included; what the browser throws while it is torn down
  // after this is not the client playing, and is counted apart (see the verdict below).
  rec.thrownInPlay = rec.errors.length;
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
// What the browser throws while it is torn down after the flow is not the client playing: it is named rather than failed on. Anything
// thrown while the flow ran, the popups' closes included, still fails the run unless KNOWN names it — and every step above carries what
// was thrown in it, so a named throw can be read back to where it rode.
const inPlay = rec.errors.slice(0, rec.thrownInPlay ?? rec.errors.length);
const atTeardown = rec.errors.slice(rec.thrownInPlay ?? rec.errors.length).filter((e) => !known(e));
if (atTeardown.length > 0) console.log(`NOTE ${atTeardown.length} thrown while the browser was torn down, after the flow — ${JSON.stringify(atTeardown.slice(0, 3))}`);
for (const [name, seen] of [['no uncaught error while the flow ran', inPlay.filter((e) => !known(e))], ['no request to another origin', rec.foreign], ['no HTTP 5xx', rec.httpErrors]]) {
  console.log(`${seen.length === 0 ? 'PASS' : 'FAIL'} ${name}${seen.length === 0 ? '' : ` — ${JSON.stringify(seen.slice(0, 5))}`}`);
  ok = ok && seen.length === 0;
}
const { page: _page, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-hachong-flow.json`), JSON.stringify({ portal: cfg.portal, ok, ...kept }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-hachong-flow`);
process.exit(ok ? 0 : 1);
