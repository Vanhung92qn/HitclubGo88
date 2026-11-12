#!/usr/bin/env node
// Tài Xỉu Live (gid 305, bundle tai_xiu_livestream) on the REAL client, on this machine (docs/THIET-KE-TAI-XIU-LIVE.md §8, G4): run by
// e2e/taixiulive-local.mjs; the shape of e2e/xocdialive-flow.mjs (Xóc Đĩa Live's lane). One player boots the client, signs up through the
// lobby's RegisterPopup, opens Tài Xỉu Live from the lobby (LobbyViewController.playGame), and plays a fake Dealer round the worker's own
// command lays (live-fake-round 305 --result 456):
//   * the page's socket is /ws/tx-live (get-bid's livestreamConfigs), it logs in and subscribes (1950): 13 chips, stopBetSecond 3, the road;
//   * the room's chat starts EMPTY (the bots off): with client patch #37 the chat views turn loaded on the empty history (1959 d: []), and
//     every live line after it is DRAWN; without it (E2E_PATCHED=0) the flow expects the bug — the lines held in chatArray, never drawn;
//   * the round's 1955 shows on screen: its "#session", its countdown;
//   * bets through the client's own bet buttons and chip panel: 10 000 on Tài (BIG), then Xỉu refused (one gate of a pair), 1 000 on Lẻ
//     (ODD); each button shows its own bet, the money label what the ledger holds;
//   * the client's "Ngưng đặt cược" comes no later than our close (game.live_bet_round.closes_at, read from the database);
//   * the Dealer's 4-5-6 (15, Tài and Lẻ) settles it: 1956 tells the page its line (10 000 × 1.98 + 1 000 × 1.98 = 21 780), the client
//     shows "+21,780", glows Tài and Lẻ, and its money label is the ledger's balance;
//   * the bet history (1954) has the round, net +10 780;
//   * a tip of 10K through the client's own path: 1961 after the COMMIT, "Bạn Đã Tip <dealer> 10K", the ledger's balance; its TIP line in
//     the chat; a chat line with rich-text tags comes back with its brackets turned;
//   * no page error but the video's (no ticket yet: the core's C3a.2), every frame of the socket JSON.
// The database is read as its owner over E2E_PG with psql (E2E_PSQL).
//
// Environment:
//   BASE_URL, E2E_PG, E2E_PSQL, E2E_WORKER_DLL, E2E_WORKER_ENV   set by e2e/taixiulive-local.mjs
//   E2E_ARTIFACTS_DIR   where to write the artifacts
//   E2E_PATCHED         0: the client is not patched (#37), the empty room's lines are expected held (default 1)
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const TAIXIU_LIVE = 305;                    // Define.ts:364
const BOOT_TIMEOUT_MS = 90_000;
const STEP_TIMEOUT_MS = 20_000;
const JOIN_TIMEOUT_MS = 90_000;
const BET_SECONDS = 40;                     // the fake Dealer round's betting time
const RESULT_TIMEOUT_MS = 90_000;
const PATCHED = process.env.E2E_PATCHED !== '0';
const BOTS = process.env.E2E_BOTS === '1';

const baseUrl = process.env.BASE_URL;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!baseUrl || !artifacts || !process.env.E2E_PG || !process.env.E2E_WORKER_DLL || !process.env.E2E_WORKER_ENV) {
  console.error('BASE_URL, E2E_ARTIFACTS_DIR, E2E_PG, E2E_WORKER_DLL and E2E_WORKER_ENV are required (run e2e/taixiulive-local.mjs)');
  process.exit(2);
}

const started = Date.now();
const rec = {
  patched: PATCHED,
  bots: BOTS,
  steps: [],
  frames: [],          // every frame of /ws/tx-live: { atMs, direction, frame }
  pageErrors: [],
  foreign: [],
  fake: null,
  chat: null,
  now: () => Date.now() - started,
  step(name, ok, detail) {
    this.steps.push({ atMs: this.now(), name, ok: Boolean(ok), detail: detail ?? null });
    console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${ok || detail === undefined ? '' : ` — ${JSON.stringify(detail).slice(0, 600)}`}`);
    return Boolean(ok);
  },
  heard(cmd, direction = 'in') {
    return this.frames.filter((f) => f.direction === direction && Array.isArray(f.frame) && f.frame[0] === (direction === 'in' ? 5 : 6)
      && (direction === 'in' ? f.frame[1]?.cmd : f.frame[3]?.cmd) === cmd);
  },
};

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

async function waitFor(page, predicate, arg, timeoutMs) {
  try {
    await page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 100 });
    return true;
  } catch {
    return false;
  }
}

async function waitUntil(test, timeoutMs, everyMs = 100) {
  const until = Date.now() + timeoutMs;
  for (;;) {
    const value = test();
    if (value) return value;
    if (Date.now() >= until) return null;
    await sleep(everyMs);
  }
}

function psql(statement) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe', [process.env.E2E_PG, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${(run.stderr ?? '').slice(0, 400)}`);
  return run.stdout.trim();
}

const balanceOf = (username) => Number(psql(`SELECT a.balance FROM ledger.account AS a JOIN identity.player AS p ON p.id = a.owner_id
                                              WHERE a.kind = 1 AND p.username = '${username.replace(/[^a-z0-9]/g, '')}'`));

// One fake Dealer round by the worker's own command, in the background: it opens, waits its betting time and the reveal, then reveals.
function layFakeRound(result) {
  const dll = process.env.E2E_WORKER_DLL;
  const child = spawn('dotnet', [dll, 'live-fake-round', String(TAIXIU_LIVE), '--result', result, '--bet-seconds', String(BET_SECONDS), '--reveal-after', '3'],
    { cwd: path.dirname(dll), env: { ...process.env, ...JSON.parse(process.env.E2E_WORKER_ENV) }, stdio: ['ignore', 'pipe', 'pipe'] });
  const fake = { out: '', err: '', code: null };
  child.stdout.on('data', (data) => { fake.out += data; });
  child.stderr.on('data', (data) => { fake.err += data; });
  child.on('exit', (code) => { fake.code = code; });
  return fake;
}

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names.
function pageHelpers() {
  window.__txl = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    component(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls).find((c) => c.node && c.node.activeInHierarchy) || null : null;
    },
    digits(text) { const d = String(text ?? '').replace(/\D/g, ''); return d === '' ? null : Number(d); },
    lobby() { const c = this.cls('LobbyViewController'); return c ? c.instance : null; },
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
    lobbyState() {
      const lobby = this.lobby();
      return {
        ready: Boolean(lobby),
        loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active),
        name: lobby && lobby.lb_name ? lobby.lb_name.string : null,
        gold: lobby && lobby.lb_tien ? this.digits(lobby.lb_tien.string) : null,
      };
    },
    playGame(gid) { this.lobby().playGame(gid); },
    ctrl() { const c = this.cls('TaiXiuLiveStreamController'); return c && c.getInstance ? c.getInstance() : null; },
    // The controller keeps its four bet buttons' components (TaiXiuLiveStreamController.ts:71, 533).
    buttons() { const ctrl = this.ctrl(); return ctrl ? ctrl.taiXiuBetButtons.filter(Boolean) : []; },
    table() {
      const ctrl = this.ctrl();
      if (!ctrl) return { open: false };
      return {
        open: ctrl.IsOpening(),
        session: ctrl.lbl_sessionID ? ctrl.lbl_sessionID.string : null,
        countdown: ctrl.current_count_down,
        notice: ctrl.lbl_notiView ? ctrl.lbl_notiView.string : null,
        players: ctrl.lbl_userOnline ? ctrl.lbl_userOnline.string : null,
        money: ctrl.lbl_money ? this.digits(ctrl.lbl_money.string) : null,
        cau: ctrl.result ? ctrl.result.length : null,
        maintain: ctrl.maintain_node ? ctrl.maintain_node.active : null,
        won: ctrl.result_node && ctrl.result_node.active && ctrl.refundMoney ? ctrl.refundMoney.string : null,
        stopBetSecond: ctrl.stopBetSecond,
        chips: ctrl.chipPanel ? ctrl.chipPanel.values.slice() : [],
        buttons: this.buttons().map((b) => ({
          name: b.getName(),
          total: b.getTotalBet(),
          current: b.getCurrentBet(),
          // highlight() plays the button's win animation (TaiXiuBetButton.ts:136-146).
          glowing: Boolean(b.highlightAnim && b.win_anim_name && b.highlightAnim.animation === b.win_anim_name),
        })),
      };
    },
    chooseChip(value) {
      const panel = this.ctrl() && this.ctrl().chipPanel;
      const at = panel ? panel.values.indexOf(value) : -1;
      if (at < 0) return false;
      panel.currentIndex = at;
      panel.selectedChip();
      return panel.getSelectedBetValue() === value;
    },
    tap(name) {
      const button = this.buttons().find((b) => b.getName() === name);
      if (!button) return false;
      button.button.node.emit('click', button.button);
      return true;
    },
    openHistory() { this.ctrl().getHistories(); return true; },
    // The chat's own controller (its onLoad keeps it), never its getInstance: that makes a new one when none is loaded.
    chat() { const c = this.cls('TXLiveStreamChatController'); return c ? c._instance : null; },
    // What the page's chat holds: the lines it drew, and those it read but keeps back (its chatArray: a view draws only once a history drew).
    chatState() {
      const chat = this.chat();
      const node = chat && chat.txLiveStreamChatView;
      const view = node && node.getComponent(this.cls('TXLiveStreamChatView'));
      if (!view) return { found: Boolean(chat), loaded: false, lines: [], held: [] };
      const lines = (view.loaded_chat_items || []).filter((item) => item.node.active).map((item) => (
        item.txt_message_notify && item.txt_message_notify.length > 3 && item.txt_message_notify[0].node.parent.active
          ? item.txt_message_notify.slice(1, 4).map((label) => label.string).join(' ')
          : (item.txt_message ? item.txt_message.string : '')));
      const held = chat.chatArray.map((line) => (line.isNoti ? line.message.join(' ') : `${line.displayName}: ${line.message}`));
      return { found: true, loaded: view.is_loaded_history, lines, held };
    },
    notice() { const ctrl = this.ctrl(); return ctrl && ctrl.lbl_notiView ? ctrl.lbl_notiView.string : null; },
    say(text) { const chat = this.chat(); chat.chatEditBox.string = text; chat.onChatBtnClick(); return true; },
    tip(amount) { this.ctrl().sendTip(amount); return true; },
  };
}

async function main() {
  await fs.mkdir(artifacts, { recursive: true });
  const browser = await chromium.launch({ headless: process.env.E2E_HEADED !== '1' });
  const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
  const origin = new URL(baseUrl).origin;
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (['http:', 'https:'].includes(url.protocol) && url.origin !== origin) rec.foreign.push({ atMs: rec.now(), url: `${url.origin}${url.pathname}` });
  });
  context.on('weberror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.error().name}: ${e.error().message}`.slice(0, 500) }));
  await context.addInitScript(pageHelpers);
  const page = await context.newPage();
  page.on('websocket', (ws) => {
    if (new URL(ws.url()).pathname !== '/ws/tx-live') return;
    const hear = (direction) => (event) => {
      let frame = null;
      try {
        frame = JSON.parse(typeof event.payload === 'string' ? event.payload : Buffer.from(event.payload).toString('utf8'));
      } catch {
        frame = { notJson: true, length: event.payload.length };
      }
      rec.frames.push({ atMs: rec.now(), direction, frame });
    };
    ws.on('framesent', hear('out'));
    ws.on('framereceived', hear('in'));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));

  const player = { username: `txl${String(Date.now()).slice(-7)}`, password: 'secret123', displayName: `txlive${String(Date.now()).slice(-5)}` };
  let ok = true;
  const shot = async (name) => page.screenshot({ path: path.join(artifacts, `${name}.png`) }).catch(() => {});
  const table = () => page.evaluate(() => window.__txl.table());
  const chatState = () => page.evaluate(() => window.__txl.chatState());
  // A live line as the page has it: drawn (patched), or held back and never drawn (unpatched, an empty room).
  const lineAsExpected = (words) => waitFor(page, ({ text, patched }) => {
    const chat = window.__txl.chatState();
    return patched ? chat.lines.includes(text) : chat.held.includes(text) && !chat.lines.includes(text);
  }, { text: words, patched: PATCHED }, STEP_TIMEOUT_MS);

  try {
    await page.goto(baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    ok = rec.step('the lobby is ready, logged out', await waitFor(page, () => {
      const s = window.__txl && window.__txl.lobbyState();
      const popups = window.__txl && window.__txl.cls('PopupController');
      return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_TIMEOUT_MS)) && ok;
    if (!ok) return 1;

    await page.evaluate(() => { const lobby = window.__txl.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
    ok = rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__txl.component('RegisterPopup')), null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate((p) => {
      const r = window.__txl.component('RegisterPopup');
      r.edtBox_username.string = p.username;
      r.edtBox_password.string = p.password;
      r.edtBox_retype_password.string = p.password;
      r.edtBox_displayname.string = p.displayName;
      r.registerAcc();
    }, player);
    ok = rec.step('signed up: the lobby shows the name and the grant', await waitFor(page, ({ name, grant }) => {
      const s = window.__txl.lobbyState();
      return s.loggedIn && s.name === name && s.gold === grant;
    }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS), await page.evaluate(() => ({ ...window.__txl.lobbyState(), toast: window.__txl.toast() }))) && ok;
    if (!ok) return 1;

    await page.evaluate((gid) => window.__txl.playGame(gid), TAIXIU_LIVE);
    const subscribed = await waitUntil(() => rec.heard(1950)[0], JOIN_TIMEOUT_MS);
    ok = rec.step('Tài Xỉu Live opens from the lobby: /ws/tx-live logs in and subscribes (1950)', Boolean(subscribed),
      { out: rec.frames.filter((f) => f.direction === 'out').slice(0, 4).map((f) => f.frame), toast: await page.evaluate(() => window.__txl.toast()) }) && ok;
    if (!ok) return 1;
    const first = subscribed.frame[1];
    ok = rec.step('the table frame has the 13 chips, stopBetSecond 3 and the road of 120 rounds', first.coins?.length === 13 && first.stopBetSecond === 3
      && first.htr?.length === 120, { coins: first.coins?.length, stopBetSecond: first.stopBetSecond, htr: first.htr?.length }) && ok;
    ok = rec.step('the game is on screen with its four bet buttons and the 13 chips', await waitFor(page, () => {
      const t = window.__txl.table();
      return t.open && t.buttons.length === 4 && t.chips.length === 13;
    }, null, STEP_TIMEOUT_MS), await table()) && ok;

    // The empty room: the page asks the chat's history after its 1950 (TaiXiuLiveStreamController.ts:1246) and it is empty.
    const history = await waitUntil(() => rec.heard(1959)[0], STEP_TIMEOUT_MS);
    // Empty with the bots on too: the guests sit down only as a round of ours opens.
    ok = rec.step('the chat\'s history (1959) is empty: nobody talked yet', Array.isArray(history?.frame[1].d) && history.frame[1].d.length === 0,
      history?.frame[1]) && ok;
    ok = rec.step(PATCHED ? 'patch #37: the chat view turns loaded on the empty history' : 'unpatched: the chat view stays unloaded on the empty history',
      PATCHED ? await waitFor(page, () => window.__txl.chatState().loaded === true, null, STEP_TIMEOUT_MS) : (await sleep(3_000), (await chatState()).loaded === false),
      await chatState()) && ok;
    await shot('1-table');

    rec.fake = layFakeRound('456');
    const start = await waitUntil(() => rec.heard(1955)[0], JOIN_TIMEOUT_MS);
    ok = rec.step('the fake Dealer round opens ours: 1955', Boolean(start), { fake: rec.fake }) && ok;
    if (!ok) return 1;
    const sid = start.frame[1].sessionId;
    ok = rec.step('the client shows the round: "#session" and a countdown', await waitFor(page, (s) => {
      const t = window.__txl.table();
      return t.session === `#${s}` && t.countdown > 20;
    }, sid, STEP_TIMEOUT_MS), await table()) && ok;

    const closesAt = Date.parse(psql(`SELECT to_char(closes_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"') FROM game.live_bet_round WHERE game_id = 305 AND session_id = ${Number(sid)}`));

    // 10 000 on Tài through the chip panel and the button.
    await page.evaluate(() => window.__txl.chooseChip(10_000) && window.__txl.tap('BIG'));
    ok = rec.step('a chip on Tài: answered 1952, the button shows 10,000, the money label the ledger', await waitFor(page, (grant) => {
      const t = window.__txl.table();
      const big = t.buttons.find((b) => b.name === 'BIG');
      return big && big.current === 10_000 && t.money === grant - 10_000;
    }, SIGNUP_GRANT, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT - 10_000, { table: await table(), ledger: balanceOf(player.username) }) && ok;

    await page.evaluate(() => window.__txl.tap('SMALL'));
    const refused = await waitUntil(() => rec.heard(1).find((f) => f.frame[1].mgs === 'Mỗi phiên chỉ được đặt Tài hoặc Xỉu, Chẵn hoặc Lẻ.'), STEP_TIMEOUT_MS);
    ok = rec.step('Xỉu after Tài is refused with the game\'s words, nothing taken', Boolean(refused)
      && (await table()).buttons.find((b) => b.name === 'SMALL').current === 0 && balanceOf(player.username) === SIGNUP_GRANT - 10_000,
    { errors: rec.heard(1).map((f) => f.frame[1].mgs), toast: await page.evaluate(() => window.__txl.toast()) }) && ok;

    await page.evaluate(() => window.__txl.chooseChip(1_000) && window.__txl.tap('ODD'));
    ok = rec.step('a chip on Lẻ: the button shows 1,000', await waitFor(page, () => {
      const t = window.__txl.table();
      return t.buttons.find((b) => b.name === 'ODD')?.current === 1_000;
    }, null, STEP_TIMEOUT_MS), await table()) && ok;
    await shot('2-bets');

    // The player alone at the table without the bots; with them, the guests' stakes beside its own (they bet before our close).
    const betting = await waitUntil(() => rec.heard(1957).find((f) => {
      const big = f.frame[1].bs.find((g) => g.eid === 'BIG');
      return BOTS ? big?.v >= 10_000 && f.frame[1].bs.reduce((n, g) => n + g.uC, 0) >= 3 : big?.v === 10_000 && big?.uC === 1;
    }), BOTS ? (BET_SECONDS + 5) * 1_000 : STEP_TIMEOUT_MS);
    ok = rec.step(BOTS ? 'the table\'s betting (1957) counts the player and the guests beside it' : 'the table\'s betting (1957) counts the player and its money',
      Boolean(betting), rec.heard(1957).slice(-2).map((f) => f.frame[1])) && ok;
    if (BOTS) {
      const room = rec.heard(1967).map((f) => f.frame[1].uC).reduce((most, n) => Math.max(most, n), 0);
      ok = rec.step('the guests are in the room (1967) and on screen', room > 1 && await waitFor(page, () => Number(window.__txl.table().players) > 1, null, STEP_TIMEOUT_MS),
        { room, table: await table() }) && ok;
      const guestLine = await waitUntil(() => rec.heard(1958).find((f) => f.frame[1].dn && f.frame[1].dn !== player.displayName && f.frame[1].t === 'CHAT'), 30_000);
      ok = rec.step('a guest talks (1958)', Boolean(guestLine), rec.heard(1958).slice(-3).map((f) => f.frame[1])) && ok;
    }

    const stopped = await waitFor(page, () => window.__txl.table().notice === 'Ngưng đặt cược', null, (BET_SECONDS + 10) * 1_000);
    const stoppedAt = Date.now();
    ok = rec.step('the client stops betting no later than our close (and less than a second and a half before)', stopped && stoppedAt <= closesAt + 300 && closesAt - stoppedAt < 1_500,
      { stoppedAt: new Date(stoppedAt).toISOString(), closesAt: new Date(closesAt).toISOString(), aheadMs: closesAt - stoppedAt }) && ok;

    const finish = await waitUntil(() => rec.heard(1956).find((f) => f.frame[1].sessionId === sid), RESULT_TIMEOUT_MS);
    const line = finish?.frame[1].wns?.[0];
    ok = rec.step('the Dealer\'s 4-5-6: 1956 tells the page its line, 21 780', Boolean(finish) && finish.frame[1].resultRaw === '456'
      && finish.frame[1].betTypeResult === 'BIG,ODD' && line?.wm === 21_780, { finish: finish?.frame[1], fake: rec.fake }) && ok;
    const expected = SIGNUP_GRANT - 11_000 + 21_780;
    ok = rec.step('the client shows +21,780, glows Tài and Lẻ, and its money is the ledger\'s', await waitFor(page, (want) => {
      const t = window.__txl.table();
      const glows = t.buttons.filter((b) => b.glowing).map((b) => b.name).sort().join(',');
      return window.__txl.digits(t.won) === 21_780 && t.money === want && glows === 'BIG,ODD';
    }, expected, STEP_TIMEOUT_MS) && balanceOf(player.username) === expected, { table: await table(), ledger: balanceOf(player.username) }) && ok;
    await shot('3-result');

    await page.evaluate(() => window.__txl.openHistory());
    const bets = await waitUntil(() => rec.heard(1954)[0], STEP_TIMEOUT_MS);
    const row = bets?.frame[1].items?.[0];
    ok = rec.step('the bet history (1954) has the round, net +10 780', row?.sid === sid && row?.wm === 10_780 && row?.gS === 1 && row?.rs === '456',
      bets?.frame[1]) && ok;
    await sleep(1_000);
    await shot('4-history');

    // A tip of 10K by the page's own path (its tip popup and the lobby's button call it): real coins to the house, answered after the COMMIT.
    const beforeTip = balanceOf(player.username);
    await page.evaluate(() => window.__txl.tip(10_000));
    const tipped = await waitUntil(() => rec.heard(1961)[0], STEP_TIMEOUT_MS);
    ok = rec.step('a tip of 10K: answered 1961 after the COMMIT, its balance the ledger\'s', tipped?.frame[1].m === 10_000
      && tipped?.frame[1].ba === beforeTip - 10_000 && balanceOf(player.username) === beforeTip - 10_000, tipped?.frame[1]) && ok;
    const dealer = tipped?.frame[1].dn;
    ok = rec.step('the page says "Bạn Đã Tip <dealer> 10K" and shows the money', await waitFor(page, ({ want, words }) =>
      window.__txl.notice() === words && window.__txl.table().money === want, { want: beforeTip - 10_000, words: `Bạn Đã Tip ${dealer} 10K` }, STEP_TIMEOUT_MS),
    { notice: await page.evaluate(() => window.__txl.notice()), table: await table() }) && ok;

    // 🔴 The first live lines of a room whose history was empty: the tip's (1958 TIP) and a chat line with rich-text tags.
    const tipWords = `${player.displayName} đã tip ${dealer} 10K`;
    ok = rec.step(PATCHED ? 'patch #37: the tip\'s line (1958 TIP) is drawn in the empty room' : 'unpatched: the tip\'s line is held, never drawn',
      Boolean(rec.heard(1958).find((f) => f.frame[1].t === 'TIP')) && await lineAsExpected(tipWords), await chatState()) && ok;
    await page.evaluate(() => window.__txl.say('<color=red>xin vía</color> ae'));
    const chatWords = `${player.displayName}: ‹color=red›xin vía‹/color› ae`;
    ok = rec.step(PATCHED ? 'patch #37: a chat line comes back drawn (1958), its brackets harmless' : 'unpatched: the chat line comes back, held',
      await lineAsExpected(chatWords) && rec.frames.some((f) => f.direction === 'out' && f.frame[3]?.cmd === 1958), await chatState()) && ok;
    rec.chat = await chatState();
    await shot('5-tip-and-chat');

    const notJson = rec.frames.filter((f) => f.frame?.notJson);
    ok = rec.step('every frame of the socket is JSON', notJson.length === 0 && rec.frames.length > 10, { frames: rec.frames.length, notJson: notJson.length }) && ok;
    const errors = rec.pageErrors.filter((e) => !/livestream|video|nanoplayer|auth-stream/i.test(e.text));
    ok = rec.step('no page error (the video\'s aside: no ticket yet, the core\'s C3a.2)', errors.length === 0, rec.pageErrors.slice(0, 10)) && ok;
    return ok ? 0 : 1;
  } catch (error) {
    rec.step('the flow ran to its end', false, { error: `${error.name}: ${error.message}`.slice(0, 500) });
    return 1;
  } finally {
    await fs.writeFile(path.join(artifacts, 'taixiulive-flow.json'), JSON.stringify(rec, null, 1));
    await browser.close();
  }
}

process.exit(await main());
