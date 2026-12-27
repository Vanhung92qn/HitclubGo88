#!/usr/bin/env node
// Lô Đề truyền thống (302, the client's vgld_1005; docs/cong/go88/HOP-DONG-LO-DE.md §3) through a gen B portal's client, on the site
// e2e/genb-local.mjs makes (phase lode-flow), in a phone's Chromium held landscape, driven through the client's own components. What the
// HTTP tests cannot see is what this is for: a screen that freezes, a tab whose group the catalog does not name, a word never shown.
//   1. 302's switch opened on this run's database; logged in through the login popup (the captcha's answer read from the test database)
//   2. the lobby's tile vgld_1005 pressed: the Lô Đề scene, its three regions' catalogs read, no uncaught error
//   3. every region in turn, and in each every bet tab and every sub-mode of it (setDanhDeData throws and freezes the screen when the
//      catalog does not name the group the tab looks up): each leaves a sub-mode chosen, none throws
//   4. one ticket in the client's own two steps (confirm false, then the popup's confirm): "Đặt cược thành công!", the books hold the
//      ticket, the ledger and the page's balance are down by what it cost
//   5. the game's own history (the scene's Lịch sử cược) tells the ticket, "Đang chờ"; back at the lobby the shared bet history answers for
//      vgld_1005 and holds no line for it — one line there is a round that HAS ENDED (GameHistory.cs), and this draw ends on the state
//      lottery's sheet, which no run can bring about
//   6. Nuôi số (§4) over two stations of one region at once: the popup's own count of sessions and tickets, one POST /lotte/auto-order
//      a region, "Nuôi số thành công!", and ONE ledger row for each (station, day) — the page counts tickets, the books count rows
//   7. a ticket beyond the balance (the page's cached gold raised, as a page whose balance is stale): the server's own words, the scene alive
//   8. the results tab of today: "Hiện chưa có kết quả!" while no sheet is kept, else the kept sheet, number by number; the statistics
//      tab's three lists: no throw, the scene alive
//   9. the chat on the minigame socket (§9): every ticket bought above is in the room's ticket column as the page draws it ("18K"), a line
//      said comes back to the page that said it and is written once in game.live_chat, and asking for the history again (1105) brings both
// Every step demands no uncaught error (the client's own throws, through cc._throw, among them), no request to another origin, no HTTP 5xx.
// The game host's driver reads the two result sources (xskt, minhngoc) while a draw of today waits for its sheet: a run makes a few such
// requests from the HOST (never from the page), as production does.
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
  console.error('genb-lode-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=lode-flow)');
  process.exit(2);
}
const siteHost = new URL(cfg.base).host;
const siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
const GAME = 302;
const TILE = 'vgld_1005';
const REGIONS = ['bac', 'trung', 'nam'];
// What one ticket costs: 1 K a number of Lô 2 Số (the tab every region opens on), 18 prizes, one number.
const UNIT_K = '1';

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
function worker(args) {
  const run = spawnSync('dotnet', [cfg.workerDll, ...args], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh', Identity__RegistrationOpen: 'false' },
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
    gold() { const g = this.manager('GamePlayManager'); return g ? Number(g.gold) : null; },
    setGold(coins) { const g = this.manager('GamePlayManager'); g.gold = coins; return Number(g.gold); },
    // Lô Đề's scene: the controller as the page holds it.
    lode() { return this.manager('LodeController'); },
    scene() {
      const c = this.lode();
      if (!c || !c.isValid) return null;
      return {
        running: c.isLodeRunning === true,
        date: c.chonNgayDanhDeCalendar ? c.chonNgayDanhDeCalendar.getDate() : null,
        station: c.chonMienDanhDeComboBox ? c.chonMienDanhDeComboBox.labelText.string : null,
        tab: String(c.currentSelectTab),
        kieu: String(c.currentSelectKieuDanh),
        submode: c.danhDeData ? { id: c.danhDeData.id, code: c.danhDeData.code, name: c.danhDeData.name, max: c.danhDeData.max_number } : null,
        catalogs: ['mienBacData', 'mienTrungData', 'mienNamData'].map((k) => (c[k] && c[k].rows ? c[k].rows.length : null)),
        numbers: [...(c.arraySodachon || [])],
        unit: c.Tiendanh ? c.Tiendanh.string : null,
        total: c.Tongtiendanh ? c.Tongtiendanh.string : null,
      };
    },
    stations() {
      const c = this.lode();
      const rows = c && c.listAllCitiesDanhDe ? c.listAllCitiesDanhDe.rows : null;
      return rows ? rows.map((r) => ({ id: r.id, name: r.name, region: r.region, cutoff: r.time_release })) : null;
    },
    // The player's own path: the day in the calendar, then a station in the combo box (its callback is the controller's).
    pickDay(date) { const c = this.lode(); c.chonNgayDanhDeCalendar.date = date; c.callBackChonNgayDanhDe(date); return date; },
    pickStation(name) {
      const c = this.lode();
      const at = (c.listAllCitiesDanhDe.rows || []).findIndex((r) => r.name === name);
      if (at < 0) return false;
      c.chonMienDanhDeComboBox.onItemClick(at, name, false, cc.Color.WHITE);
      return true;
    },
    // The tabs the region shows, and under each the sub-mode buttons the player presses.
    tabs() {
      const c = this.lode();
      return (c.tabSprite || []).map((s, i) => ({ tab: String(i + 1), shown: s.node.active }));
    },
    openTab(tab) { const c = this.lode(); c.setTab(String(tab), true); return String(c.currentSelectTab); },
    submodeButtons(tab) {
      const c = this.lode();
      const content = c.tabContent[Number(tab) - 1];
      if (!content) return [];
      return content.getComponentsInChildren(cc.Button)
        .filter((b) => b.enabledInHierarchy && b.clickEvents.some((e) => e.handler === 'onClickKieuDanh'))
        .map((b) => b.clickEvents.find((e) => e.handler === 'onClickKieuDanh').customEventData);
    },
    pickSubmode(kieu) {
      const c = this.lode();
      const content = c.tabContent[Number(c.currentSelectTab) - 1];
      const button = content.getComponentsInChildren(cc.Button)
        .find((b) => b.enabledInHierarchy && b.clickEvents.some((e) => e.handler === 'onClickKieuDanh' && e.customEventData === String(kieu)));
      if (!this.press(button)) return null;
      return c.danhDeData ? { id: c.danhDeData.id, code: c.danhDeData.code, name: c.danhDeData.name } : null;
    },
    // A ticket written as the player writes it: the numbers of the picker, the stake in the box, the total the client itself works out.
    writeTicket(numbers, unitK) {
      const c = this.lode();
      c.arraySodachon = numbers.slice();
      c.Tiendanh.string = unitK;
      c.ChangeNumberMoney();
      return { numbers: [...c.arraySodachon], unit: c.Tiendanh.string, total: c.Tongtiendanh.string };
    },
    confirmStep() { const c = this.lode(); c.onClickXacNhan(); return true; },
    confirmPopup() {
      const p = this.live('PopupXacNhan');
      // showCallback fills the labels and turns the layout on together: before it, every label still holds the prefab's placeholder.
      if (!p || !p.layout || !p.layout.node.active) return null;
      return { day: p.ngayDanh.string, station: p.daiDanh.string, kind: p.kieuDanh.string, numbers: p.soDanh.string, total: p.tongTienCuocValue.string };
    },
    confirmTicket() { const p = this.live('PopupXacNhan'); if (!p) return false; p.OnClickXacNhan(); return true; },
    // Nuôi số (NS, NSX): the scene's popup, driven as the player drives it — a range of days, the stations of one region ticked, one
    // stake — and then its own confirm popup, which is what sends the POSTs.
    nuoiSoOpen() { this.lode().onClickNuoiSo(); return true; },
    nuoiSo() { return this.live('LDPopupNuoiSo'); },
    // Ready once both of its reads have answered: the week's schedule (/lotte/draw-schedule) and today's stations (/lotte/cities).
    nuoiSoReady() { const p = this.nuoiSo(); return p && p.schedule && p.todayCitiesData && p.daiComboBox ? true : null; },
    nuoiSoStations(region) {
      const p = this.nuoiSo();
      return (p.availableCities || []).filter((c) => c.region === region).map((c) => ({ id: c.id, name: c.name, region: c.region }));
    },
    // The order as the popup holds it before a coin moves: its own count of sessions, of "vé", and of money (NS:710-770).
    nuoiSoAsk(ids, numbers, unitK, from, to) {
      const p = this.nuoiSo();
      this.lode().arraySodachon = numbers.slice();
      p.tuNgayCalendar.rangeStartDate = from;
      p.tuNgayCalendar.rangeEndDate = to;
      p.updateAvailableCities();
      p.selectedCityIds = ids.slice();
      p.daiComboBox.refreshSelectedState(p.selectedCityIds);
      p.updateDaiLabel();
      p.tienCuocEb.string = unitK;
      p.updateTongKy();
      return { sessions: p.tongKyLb.string, tickets: p.tongVeLb.string, total: p.tongTienLb.string, cities: [...p.selectedCityIds] };
    },
    nuoiSoPlace() { this.nuoiSo().onClickDatCuoc(); return true; },
    // The confirm popup's own labels (NSX:38-62): what the player reads before pressing.
    nuoiSoConfirmPopup() {
      const p = this.live('LDPopupXacNhanNuoiSo');
      if (!p || !p.requests) return null;
      return {
        days: p.thoiGianLb.string, stations: p.daiLb ? p.daiLb.string : null, numbers: p.soDaGhiLb ? p.soDaGhiLb.string : null,
        sessions: p.tongKyLb ? p.tongKyLb.string : null, tickets: p.tongVeLb ? p.tongVeLb.string : null,
        each: p.tienCuocMotConLb.string, total: p.tongTienCuocLb.string, requests: JSON.parse(JSON.stringify(p.requests)),
      };
    },
    nuoiSoConfirm() { const p = this.live('LDPopupXacNhanNuoiSo'); if (!p) return false; p.onClickDatCuoc(); return true; },
    // The tabs of the right-hand column, and the scene's own bet history.
    resultsTab() { const c = this.lode(); c.onClickKetQuaTab(); return c.ketQuaTab.active; },
    // The results tab keeps a station list of its own (listAllCitiesKetQua, the results calendar's day).
    resultStations() {
      const c = this.lode();
      const rows = c && c.listAllCitiesKetQua ? c.listAllCitiesKetQua.rows : null;
      return rows ? rows.map((r) => ({ id: r.id, name: r.name, region: r.region })) : null;
    },
    pickResultStation(name) {
      const c = this.lode();
      const at = (c.listAllCitiesKetQua.rows || []).findIndex((r) => r.name === name);
      if (at < 0) return false;
      c.chonMienKetQuaComboBox.onItemClick(at, name, false, cc.Color.WHITE);
      return true;
    },
    // The sheet on the tab, the special first: the labels callBackGetResult writes (LC:905-971), the North's set or the other regions'.
    resultShown() {
      const c = this.lode();
      const tail = c.ketQuaBac && c.ketQuaBac.active ? '' : 'Nam';
      return ['dacBiet', 'giaiNhat', 'giaiNhi', 'giaiBa', 'giaiTu', 'giaiNam', 'giaiSau', 'giaiBay', ...(tail ? ['giaiTam'] : [])]
        .flatMap((prize) => (c[prize + tail] || []).map((label) => String(label.string)));
    },
    statsTab() { const c = this.lode(); c.onClickThongKeTab(); return c.thongKeTab.active; },
    statsLists() { const c = this.lode(); c.onClickThongKeTanSuat(); c.onClickThongKeChuaVe(); c.onClickThongKeTanSuatIt(); return true; },
    historyOpen() { const c = this.lode(); c.onClickLSC(); return true; },
    // The cell's own labels (T590/TableCellLSCLode.ts:9-28): the row as the player reads it.
    historyRows() {
      const cells = this.all('TableCellLSCLode').filter((x) => x.isValid && x.node.activeInHierarchy);
      const read = (label) => (label ? label.string : null);
      return cells.map((x) => ({
        id: read(x.lbPhien), date: read(x.lbThoiGian), station: read(x.lbMien), kind: read(x.lbLoaiDe),
        numbers: read(x.lbSoDanh), bet: read(x.lbTongCuoc), each: read(x.lbTien1Con), won: read(x.lbTienThang), state: read(x.lbKetQua),
      }));
    },
    // The scene's chat (§9): the panel's own component, whatever its node's state — the page keeps it in a static (CLC:46).
    chatPanel() {
      const c = this.cls('ChatLodeController');
      const kept = c && c.instance && c.instance.isValid ? c.instance : this.all('ChatLodeController')[0];
      return kept && kept.isValid ? kept : null;
    },
    name() { const g = this.manager('GamePlayManager'); return g ? String(g.displayName) : null; },
    chatSay(text) { const p = this.chatPanel(); if (!p) return false; p.txtChat.string = text; p.sendChat(); return true; },
    // Every line the panel shows, as the player reads it ("name: words"; CLC:85-93).
    chatLines() {
      const p = this.chatPanel();
      const item = this.cls('ItemChatLode');
      if (!p || !item) return null;
      return p.parentContent.children.map((n) => { const i = n.getComponent(item); return i && i.content ? i.content.string : null; }).filter((x) => x);
    },
    // The ticket column (LC:1270-1305): what each row shows, the page's own "K" among it.
    chatTickets() {
      const c = this.lode();
      const content = c && c.Vecuoc ? c.Vecuoc.getChildByName('view').getChildByName('content') : null;
      if (!content) return null;
      const label = (node, line, name) => { const found = node.getChildByName(line).getChildByName(name); return found ? found.getComponent(cc.Label).string : null; };
      return content.children.map((n) => ({
        user: label(n, 'line1', 'User'), money: label(n, 'line1', 'Money'), station: label(n, 'line1', 'Dai'),
        type: label(n, 'line2', 'Type'), numbers: label(n, 'line2', 'Number'),
      }));
    },
    // 1105 again, as the scene sends it when it takes focus (LC:1349): the room's history replaces what the panel shows.
    chatResubscribe() { const h = this.cls('LodeChatHandler'); if (!h || !h.getInstance) return false; h.getInstance().SubscribeLode(true); return true; },
    back() { const c = this.lode(); c.onclickBack(); return true; },
    // The lobby's shared bet history, as a banner's action opens it, then asked for this game alone.
    sharedHistory(gameId) {
      return new Promise((resolve) => {
        cc.loader.loadRes('TX/LSCAll', (error, prefab) => {
          if (!prefab) { resolve(null); return; }
          const node = cc.instantiate(prefab);
          node.parent = cc.director.getScene();
          node.x = 0;
          node.y = 0;
          const view = node.getComponent(window.__lode.cls('SlotLSCView'));
          view.showData(gameId);
          view.show();
          resolve(true);
        });
      });
    },
    // The shared list's own labels (T626/LSCAllItem.ts:30-45).
    sharedRows() {
      const cells = this.all('LSCAllItem').filter((x) => x.isValid && x.node.activeInHierarchy);
      const read = (label) => (label ? label.string : null);
      return cells.map((x) => ({
        id: read(x.lbPhienId), time: read(x.lbTime), game: read(x.lbNameGame), bet: read(x.lbSoTien),
        won: read(x.lbTienThang), state: read(x.lbKetQua), detail: read(x.lbChiTietChoi),
      }));
    },
  };
  window.__lode = h;
  const hook = () => {
    if (!window.cc || typeof cc._throw !== 'function') { setTimeout(hook, 50); return; }
    const thrown = cc._throw;
    cc._throw = function lodeThrown(error) {
      try { window.__lodeThrown(String((error && error.stack) || error).split('\n').slice(0, 4).join(' | ')); } catch (e) { /* closing */ }
      return thrown.apply(this, arguments);
    };
    // Every word the client shows in its message popup, in the order it shows them.
    const said = h.cls('CommonPrefabsManager');
    if (said && said.prototype && !said.prototype.__lodeSaid) {
      const shown = said.prototype.showPopupMessageUtil;
      said.prototype.showPopupMessageUtil = function lodeSaid(text) {
        try { window.__lodeSaid(String(text)); } catch (e) { /* closing */ }
        return shown.apply(this, arguments);
      };
      said.prototype.__lodeSaid = true;
    } else if (!said) { setTimeout(hook, 200); return; }
  };
  hook();
}

class StepFailed extends Error {}
const rec = { startedAt: Date.now(), steps: [], errors: [], foreign: [], httpErrors: [], said: [], rest: [], page: null };
function step(name, ok, detail) {
  rec.steps.push({ name, ok: Boolean(ok), atMs: Date.now() - rec.startedAt, detail: detail ?? null });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
  if (!ok) throw new StepFailed(name);
}
// Before the page exists there is nothing to photograph: a throw here would hide the error that brought us to it.
const shot = (name) => (rec.page ? rec.page.screenshot({ path: path.join(cfg.artifacts, `lode-${cfg.portal}-${name}.png`) }) : Promise.resolve());
const ev = (fn, arg) => rec.page.evaluate(fn, arg);
const playerId = () => Number(query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`));

async function main(browser) {
  worker(['game-switch', String(GAME), 'open', '--by', 'e2e-lode', '--note', 'genb-lode-flow']);
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  const page = await context.newPage();
  rec.page = page;
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (['http:', 'https:', 'ws:', 'wss:'].includes(url.protocol) && url.host !== siteHost) rec.foreign.push(`${url.origin}${url.pathname}`);
  });
  context.on('response', (response) => {
    const url = new URL(response.url());
    if (response.status() >= 500) rec.httpErrors.push(`${url.pathname} ${response.status()}`);
    if (url.pathname.startsWith('/lode/') || url.pathname.startsWith('/api/history/bets')) {
      rec.rest.push({ path: url.pathname, query: url.search.replace(/token=[^&]*/, 'token=…'), http: response.status() });
    }
  });
  const auto = [];
  context.on('response', async (response) => {
    if (new URL(response.url()).pathname !== '/lode/lotte/auto-order') return;
    auto.push({
      sent: JSON.parse(response.request().postData() ?? 'null'),
      http: response.status(),
      got: await response.json().catch(() => null),
    });
  });
  const login = { sent: null, got: null };
  context.on('response', async (response) => {
    if (new URL(response.url()).pathname !== '/api/user/login') return;
    const body = await response.json().catch(() => null);
    login.sent = Object.keys(JSON.parse(response.request().postData() ?? '{}'));
    login.got = { http: response.status(), status: body?.status, code: body?.code, message: body?.message };
  });
  context.on('weberror', (e) => rec.errors.push(String(e.error().stack ?? e.error()).split('\n').slice(0, 4).join(' | ').slice(0, 500)));
  await context.exposeBinding('__lodeThrown', (_, text) => rec.errors.push(text));
  await context.exposeBinding('__lodeSaid', (_, text) => rec.said.push(text));
  await context.addInitScript(installHelpers);

  // 1.
  await page.goto(cfg.base);
  let lastPress = 0;
  const token = await until(async () => {
    const s = await ev(() => (window.__lode && window.__lode.login() ? window.__lode.manager('CaptchaManager')?.getToken() : null)).catch(() => null);
    if (s) return s;
    if (Date.now() - lastPress > 5_000 && await ev(() => window.__lode.pressHandler('onClickDangNhap')).catch(() => false)) lastPress = Date.now();
    return null;
  }, 150_000);
  step('the login popup with a captcha', token);
  let inLobby = false;
  for (let press = 0; press < 3 && !inLobby; press++) {
    await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
    login.got = null;
    const latest = await ev(() => window.__lode.manager('CaptchaManager').getToken());
    await ev(([u, p, c]) => window.__lode.logIn(u, p, c), [cfg.username, cfg.password, answerOf(latest)]);
    await until(() => Promise.resolve(login.got), 30_000);
    if (login.got?.status === 'OK') inLobby = await until(() => ev(() => Boolean(window.__lode.manager('GamePlayManager')?.token && window.__lode.lobby())).catch(() => false), 60_000);
  }
  step('logged in: the lobby', inLobby, login);

  // 2.
  await shot('lobby');
  const pressed = await ev((tile) => { const l = window.__lode.lobby(); l.onClickIConGame(null, tile); return true; }, TILE);
  const scene = await until(async () => {
    const s = await ev(() => window.__lode.scene()).catch(() => null);
    return s && s.catalogs.every((n) => n > 0) && s.station ? s : null;
  }, 180_000);
  await shot('scene');
  step(`the tile ${TILE}: the scene, the three regions' catalogs read`, pressed && scene, scene ?? await ev(() => window.__lode.scene()).catch(() => null));

  // 3. Tomorrow: every station of the day is still on sale, whatever the hour the run starts at. The page asked for TODAY's stations as
  // it opened (callBackGetStartDay), so the list is already full when the day is pressed: wait for the answer to this day before reading
  // it, or the late answer replaces the list mid-loop and re-selects its first station (callBackGetListCitiesDanhDe).
  const tomorrow = await ev(() => window.__lode.pickDay(window.__lode.lode().getNextDayStr()));
  const answered = await until(
    () => Promise.resolve(rec.rest.some((r) => r.path === `/lode/lotte/cities` && r.query.includes(`date=${tomorrow}`) && r.http === 200) || null),
    30_000);
  const stations = answered ? await until(async () => { const s = await ev(() => window.__lode.stations()); return s && s.length ? s : null; }, 30_000) : null;
  step(`the day ${tomorrow}: its stations`, stations && REGIONS.every((r) => stations.some((s) => s.region === r)), stations);
  const covered = [];
  for (const region of REGIONS) {
    // Read the list again for each region: whatever the page has reloaded since, the station pressed is one it holds now.
    const station = ((await ev(() => window.__lode.stations())) ?? []).find((s) => s.region === region);
    const picked = station ? await ev((name) => window.__lode.pickStation(name), station.name) : false;
    const tabs = await ev(() => window.__lode.tabs());
    const shown = tabs.filter((t) => t.shown).map((t) => t.tab);
    const submodes = [];
    for (const tab of shown) {
      const before = rec.errors.length;
      await ev((t) => window.__lode.openTab(t), tab);
      const kinds = await ev((t) => window.__lode.submodeButtons(t), tab);
      for (const kind of kinds) {
        const chosen = await ev((k) => window.__lode.pickSubmode(k), kind);
        if (!chosen) { submodes.push({ tab, kind, chosen: null }); continue; }
        submodes.push({ tab, kind, code: chosen.code });
      }
      const thrown = rec.errors.slice(before);
      if (thrown.length) submodes.push({ tab, thrown: thrown.slice(0, 2) });
    }
    covered.push({ region, station: station?.name ?? null, tabs: shown, submodes });
    await shot(`region-${region}`);
    const whole = submodes.every((s) => s.code && !s.thrown);
    step(
      `${region} (${station?.name ?? 'no station of the day'}): ${shown.length} tabs, ${submodes.length} sub-modes, each one chosen`,
      picked && submodes.length > 0 && whole,
      { station: station ?? null, tabs: shown, submodes });
  }

  // 4. One ticket of Lô 2 Số on the South's station, in the client's own two steps.
  const southern = ((await ev(() => window.__lode.stations())) ?? []).find((s) => s.region === 'nam');
  await ev((name) => window.__lode.pickStation(name), southern.name);
  await ev(() => window.__lode.openTab('1'));
  const before = { gold: await ev(() => window.__lode.gold()), tickets: Number(query(`SELECT count(*) FROM game.lode_ticket`)) };
  const written = await ev(([numbers, unit]) => window.__lode.writeTicket(numbers, unit), [['55'], UNIT_K]);
  await ev(() => window.__lode.confirmStep());
  const popup = await until(() => ev(() => window.__lode.confirmPopup()), 30_000);
  await shot('confirm');
  step('the first step wrote nothing and the confirm popup tells the ticket',
    popup && popup.day === tomorrow && popup.numbers === '55' && popup.station.includes(southern.name.toUpperCase())
      && digits(popup.total) === digits(written.total) * 1_000 && Number(query('SELECT count(*) FROM game.lode_ticket')) === before.tickets,
    { written, popup, station: southern.name });
  await ev(() => window.__lode.confirmTicket());
  const sold = await until(() => Promise.resolve(rec.said.includes('Đặt cược thành công!') ? true : null), 30_000);
  const row = await until(() => {
    const found = query(`SELECT coalesce(string_agg(t.cost::text || ' ' || array_to_string(t.numbers, ','), '|'), '') FROM game.lode_ticket AS t WHERE t.player_id = ${playerId()}`);
    return found ? found : null;
  }, 15_000);
  const paid = await until(async () => { const g = await ev(() => window.__lode.gold()); return g === before.gold - Number(row.split(' ')[0]) ? g : null; }, 30_000);
  await shot('sold');
  step('the ticket sold: the books hold it, the page\'s balance is down by its cost',
    sold && row === '18000 55' && paid !== null,
    { said: rec.said.slice(-3), row, gold: { before: before.gold, after: paid ?? await ev(() => window.__lode.gold()) }, rest: rec.rest.filter((r) => r.path === '/lode/lotte/order') });

  // 5.
  await ev(() => window.__lode.historyOpen());
  const rows = await until(async () => { const r = await ev(() => window.__lode.historyRows()); return r.length ? r : null; }, 30_000);
  await page.waitForTimeout(1_200);
  await shot('history');
  const history = rec.rest.find((r) => r.path === '/lode/user/history');
  const mine = (rows ?? []).find((r) => r.numbers === '55');
  step('the scene\'s own history tells the ticket',
    mine && mine.kind === 'Lô 2 Số' && mine.station === southern.name && mine.date === tomorrow
      && digits(mine.bet) === 18_000 && mine.state === 'Đang chờ' && history?.http === 200,
    { rows: rows ?? [], rest: history ?? null });

  // 6. Nuôi số over two stations of one region at once (§4): the page counts "vé", the books count rows, and the two must agree here
  // because Lô 2 Số with one number is one of each a session.
  await ev(() => window.__lode.nuoiSoOpen());
  await until(() => ev(() => window.__lode.nuoiSoReady()), 30_000);
  const twoOf = await until(async () => {
    for (const region of ['nam', 'trung', 'bac']) {
      const of = await ev((r) => window.__lode.nuoiSoStations(r), region);
      if (of && of.length >= 2) return { region, stations: of.slice(0, 2) };
    }
    return null;
  }, 30_000);
  const asked = await ev(
    ([ids, numbers, unit, from, to]) => window.__lode.nuoiSoAsk(ids, numbers, unit, from, to),
    [twoOf.stations.map((x) => x.id), ['55'], UNIT_K, tomorrow, tomorrow]);
  await shot('nuoiso');
  step(`Nuôi số over ${twoOf.stations.map((x) => x.name).join(' and ')} on ${tomorrow}: the popup counts 2 sessions, 2 vé, 36 K`,
    asked.sessions === '2' && asked.tickets === '2' && digits(asked.total) === 36 && asked.cities.length === 2, { region: twoOf.region, asked });

  const beforeAuto = { tickets: Number(query('SELECT count(*) FROM game.lode_ticket')), gold: await ev(() => window.__lode.gold()) };
  await ev(() => window.__lode.nuoiSoPlace());
  const confirmed = await until(() => ev(() => window.__lode.nuoiSoConfirmPopup()), 30_000);
  step('its confirm popup tells the order, and nothing is bought until it is pressed',
    confirmed && confirmed.requests.length === 1 && confirmed.requests[0].city_ids.length === 2 && confirmed.requests[0].amount === '18'
      && confirmed.requests[0].numbers.join(',') === '55' && digits(confirmed.total) === 36_000
      && Number(query('SELECT count(*) FROM game.lode_ticket')) === beforeAuto.tickets,
    confirmed);

  await ev(() => window.__lode.nuoiSoConfirm());
  const placed = await until(() => Promise.resolve(rec.said.includes('Nuôi số thành công!') ? true : null), 30_000);
  // One ledger row for each (station, day), whatever the page counted: the two units of "vé" of the contract's §4.
  const dayIso = tomorrow.split('-').reverse().join('-');
  const bought = await until(() => {
    const found = query('SELECT coalesce(string_agg(x.row, \'|\' ORDER BY x.row), \'\') FROM ('
      + ' SELECT d.stream || \' \' || d.business_day || \' \' || t.cost AS row'
      + ' FROM game.lode_ticket AS t JOIN game.lode_draw AS d ON d.id = t.draw_id'
      + ` WHERE t.player_id = ${playerId()} ORDER BY t.id DESC LIMIT 2) AS x`);
    return found ? found : null;
  }, 15_000);
  await shot('nuoiso-done');
  const ledgerRows = Number(query('SELECT count(*) FROM game.lode_ticket'));
  const paidAuto = await until(async () => { const g = await ev(() => window.__lode.gold()); return g === beforeAuto.gold - 36_000 ? g : null; }, 30_000);
  step('Nuôi số bought one row for each (station, day): "Nuôi số thành công!", 2 rows of 18,000, the balance down by 36,000',
    placed && ledgerRows === beforeAuto.tickets + 2 && auto.length === 1 && auto[0].http === 200
      && auto[0].got.total_tickets === 2 && auto[0].got.succeeded_tickets === 2 && auto[0].got.failed === 0 && paidAuto !== null
      && bought.split('|').length === 2 && bought.split('|').every((r) => r.endsWith(` ${dayIso} 18000`))
      && new Set(bought.split('|').map((r) => r.split(' ')[0])).size === 2,
    { said: rec.said.slice(-2), ledgerRows, auto, bought, gold: { before: beforeAuto.gold, after: paidAuto ?? await ev(() => window.__lode.gold()) } });

  // 7. A page whose balance is stale lets a ticket beyond it through; the server refuses it in its own words, and the scene lives on.
  await ev(() => window.__lode.historyRows());
  const boughtSoFar = Number(query(`SELECT count(*) FROM game.lode_ticket WHERE player_id = ${playerId()}`));
  const raised = await ev((coins) => window.__lode.setGold(coins), 9_000_000_000);
  const big = await ev(([numbers, unit]) => window.__lode.writeTicket(numbers, unit), [['77'], '20000']);
  await ev(() => window.__lode.confirmStep());
  // The first step holds nothing and asks for no money, so it passes; the sale is where the balance is read, under lock.
  const bigPopup = await until(() => ev(() => window.__lode.confirmPopup()), 30_000);
  await ev(() => window.__lode.confirmTicket());
  const refused = await until(() => Promise.resolve(rec.said.includes('Số dư trong tài khoản không đủ!') ? rec.said.slice(-2) : null), 30_000);
  const alive = await ev(() => window.__lode.scene());
  await shot('refused');
  step('a ticket beyond the balance: the server\'s own words, the scene alive',
    refused && alive && alive.submode && Number(query(`SELECT count(*) FROM game.lode_ticket WHERE player_id = ${playerId()}`)) === boughtSoFar,
    { raised, big, popup: bigPopup, said: refused ?? rec.said.slice(-3), scene: alive, bought: boughtSoFar });
  await ev(([numbers, unit]) => window.__lode.writeTicket(numbers, unit), [[], UNIT_K]);

  // 8.
  const results = await ev(() => window.__lode.resultsTab());
  // The tab's button only shows the tab (onClickKetQuaTab); the answer the player waits on comes of picking a station in it
  // (callBackChonMienKetQua), and the words are shown only while the tab is up (LC:971-975).
  const resultStation = ((await ev(() => window.__lode.resultStations())) ?? [])[0];
  const askedResult = resultStation ? await ev((name) => window.__lode.pickResultStation(name), resultStation.name) : false;
  // The day is today: until the station has drawn there is no sheet and the client says so; afterwards the worker of this run may have kept
  // the real one, and the tab prints it. Which of the two holds is the books' to say, not the hour's.
  // Asked by the station's id: psql.exe reads its arguments in the machine's code page, and a name like "Miền Bắc" matches no row there.
  const sheetKept = () => (resultStation ? query('SELECT coalesce((SELECT array_to_string(s.sheet, \',\') FROM game.lode_sheet AS s'
    + ' JOIN game.lode_station AS t ON t.code = s.station'
    + ` WHERE t.id = ${Number(resultStation.id)} AND s.day = (clock_timestamp() AT TIME ZONE 'Asia/Ho_Chi_Minh')::date), '')`) : '');
  const resultSeen = await until(async () => {
    if (rec.said.includes('Hiện chưa có kết quả!')) return { none: true, kept: sheetKept() };
    const kept = sheetKept();
    const shown = kept ? await ev(() => window.__lode.resultShown()) : [];
    return kept && shown.join(',') === kept ? { none: false, kept, shown: shown.length } : null;
  }, 30_000);
  await shot('results');
  step('the results tab of today: "Hiện chưa có kết quả!" while no sheet is kept, else the kept sheet number by number', results && askedResult
    && resultSeen && (resultSeen.none ? resultSeen.kept === '' : resultSeen.shown >= 18),
    { station: resultStation ?? null, resultSeen, said: rec.said.slice(-3), rest: rec.rest.filter((r) => r.path === '/lode/lotte/results') });
  const statsErrors = rec.errors.length;
  const stats = await ev(() => window.__lode.statsTab());
  await ev(() => window.__lode.statsLists());
  await page.waitForTimeout(2_000);
  const statsRest = rec.rest.filter((r) => r.path === '/lode/lotte/stats');
  await shot('stats');
  step('the statistics tab\'s three lists: no throw, the scene alive',
    stats && rec.errors.length === statsErrors && statsRest.every((r) => r.http === 200) && (await ev(() => window.__lode.scene())) !== null,
    { rest: statsRest, errors: rec.errors.slice(statsErrors, statsErrors + 2) });

  // 9. The chat on the minigame socket (§9): the tickets bought in steps 4 and 6 are in the room's ticket column, a line said comes back
  // to the page that said it, and both are still there when the page asks for the history again (1105), as it does when it takes focus.
  const myName = await ev(() => window.__lode.name());
  const shortName = myName.length > 6 ? myName.slice(0, 6) + '...' : myName;
  const ownTickets = (rows) => (rows ?? []).filter((r) => r.user === shortName);
  const toldTickets = await until(async () => { const rows = ownTickets(await ev(() => window.__lode.chatTickets())); return rows.length >= 3 ? rows : null; }, 30_000);
  const words = `lo de e2e ${Date.now() % 100000}`;
  await ev((text) => window.__lode.chatSay(text), words);
  const saidBack = await until(async () => { const lines = await ev(() => window.__lode.chatLines()); return (lines ?? []).includes(`${myName}: ${words}`) ? lines : null; }, 30_000);
  await shot('chat');
  step('the chat tells the tickets bought and the line said comes back',
    toldTickets !== null && toldTickets.every((r) => r.money === '18K' && r.station.startsWith('(') && r.type.endsWith(':')) && saidBack !== null,
    { name: myName, tickets: toldTickets ?? ownTickets(await ev(() => window.__lode.chatTickets())), said: words, lines: (saidBack ?? []).slice(-3) });

  await ev(() => window.__lode.chatResubscribe());
  const again = await until(async () => {
    const lines = await ev(() => window.__lode.chatLines());
    return (lines ?? []).includes(`${myName}: ${words}`) ? lines : null;
  }, 30_000);
  const ticketsAgain = ownTickets(await ev(() => window.__lode.chatTickets()));
  const chatRows = Number(query(`SELECT count(*) FROM game.live_chat WHERE game_id = ${GAME} AND text = '${words}'`));
  step('asking for the history again (1105) brings the line and the tickets back',
    again !== null && ticketsAgain.length >= 3 && chatRows === 1,
    { lines: (again ?? []).slice(-3), tickets: ticketsAgain.slice(-3), chatRows });

  // 5b. The shared bet history, at the lobby.
  await ev(() => window.__lode.back());
  const atLobby = await until(() => ev(() => Boolean(window.__lode.lobby())).catch(() => false), 120_000);
  step('back at the lobby', atLobby);
  await ev((tile) => window.__lode.sharedHistory(tile), TILE);
  // Wait for the answer, not for a row: with nothing ended the list is empty, and that is the thing being checked.
  await until(() => Promise.resolve(rec.rest.some((r) => r.path.startsWith('/api/history/bets') && r.query.includes(`game_id=${TILE}`)) || null), 30_000);
  await page.waitForTimeout(1_200);
  const shared = await ev(() => window.__lode.sharedRows());
  await shot('shared-history');
  const sharedRest = rec.rest.find((r) => r.path.startsWith('/api/history/bets') && r.query.includes(`game_id=${TILE}`));
  // One line a round that HAS ENDED (GameHistory.cs:405-409, the rule of every game), and a draw of Lô Đề ends on the state lottery's
  // sheet: a ticket still waiting is rightly absent here, while the game's own history (step 5) shows it as "Đang chờ". So what this
  // asks of the shared history is that it answers for the tile at all, and that it holds no line for a ticket not yet drawn.
  step(`the shared bet history answers for ${TILE}, with no line for a ticket still waiting`,
    sharedRest?.http === 200 && (shared ?? []).every((r) => digits(r.bet) !== 18_000),
    { rows: shared ?? [], rest: sharedRest ?? null, covered: covered.map((c) => ({ region: c.region, tabs: c.tabs.length, submodes: c.submodes.length })) });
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
try { worker(['game-switch', String(GAME), 'close', '--by', 'e2e-lode', '--note', 'genb-lode-flow over']); } catch (error) { ok = false; console.log(`FAIL ${GAME}'s switch not closed again: ${String(error.message ?? error).slice(0, 300)}`); }
for (const [name, seen] of [['no uncaught error', rec.errors], ['no request to another origin', rec.foreign], ['no HTTP 5xx', rec.httpErrors]]) {
  console.log(`${seen.length === 0 ? 'PASS' : 'FAIL'} ${name}${seen.length === 0 ? '' : ` — ${JSON.stringify(seen.slice(0, 5))}`}`);
  ok = ok && seen.length === 0;
}
const { page: _page, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-lode-flow.json`), JSON.stringify({ portal: cfg.portal, ok, ...kept }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-lode-flow`);
process.exit(ok ? 0 : 1);
