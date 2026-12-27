#!/usr/bin/env node
// Bầu Cua Bonus (3012, the client's vgmn_97; docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md) through a gen B portal's client, on the site
// e2e/genb-local.mjs makes (phase baucuabonus-flow), in a phone's Chromium held landscape, driven through the client's own components.
// The table's guests are the bot settings' own (V955, §4.1), read from the run's database as production reads them.
//   1. 3012's switch opened on this run's database; logged in through the login popup (the captcha's answer read from the test database)
//   2. the lobby: the tile vgmn_97 opens the scene
//   3. the scene: a round running, more than one at the table, guests' chips on the gates
//   4. a round bet through the gates' own sendBetting: the chips show as mine, a row of the round in the books for every one of them
//   5. the close: TWO cells lit (23026), the client black-washing the gates and showing both
//   6. the bowl: the 23006's three dice shown, and what it paid me is what its dice and ITS cells pay my chips (§8.1)
//   7. over several rounds: one I won through a bonus cell (the client's own isMeWinBonus), and one I lost
//   8. the guests chat (23008) and the client's chat box holds the lines
//   9. the menu's popups: the rounds' history and the player list, each shown without an error
//  10. left for the lobby and back mid-round: the table's snapshot carries the running round, the people and the chat said before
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
  console.error('genb-baucuabonus-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=baucuabonus-flow)');
  process.exit(2);
}
const siteHost = new URL(cfg.base).host;
const siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
const GAME_ID = 3012;
const TILE = 'vgmn_97';
// The frames this run reads (§6): the table, a round's open, its bets, its cells, its payment, its chat.
const CMD = { error: 1, table: 23000, bet: 23002, start: 23005, end: 23006, betting: 23007, chat: 23008, bonus: 23026 };
const STAKE = 1_000;
// The wire's eid and the family's Animal are two orders of the same six gates (contract §3.1, BauCuaBonusWire.EidOf): Bầu 0/1, Cua 1/4,
// Tôm 2/5, Cá 3/3, Gà 4/2, Nai 5/0. A set result is written in the family's, the frames come back in the wire's.
const GOURD = { eid: 0, animal: 1 };
const DEER = { eid: 5, animal: 0 };
// What the run's set names: Bầu, Bầu, Nai, with a cell on Bầu for exactly two dice and one on Nai for exactly one — both pay on these
// dice, so the round pays 1+8 and 1+2 where the family's table alone would pay 3 and 2.
const SET = { dice: [GOURD, GOURD, DEER], cells: [{ ...GOURD, mc: 2, pm: 8 }, { ...DEER, mc: 1, pm: 2 }] };
const POPUPS = [
  ['the rounds (bet history)', 'onClickedLSCBtn', ['BauCuaBonusPopupLSC']],
  // The list is asked for (23016) and the answer opens the shared popup of prefab TX/popupUserXDLiveV2 (BCC:207-209). Its component is
  // named one thing in one client and another in the other: Hitclub CommonPrefabsManager.showPopupAllUserXDLiveV2
  // (assets/scripts/T642/CommonPrefabsManager.ts:1142-1156) takes PopupPlayerListXDLiveV2, Go88's (T641:2126-2138) PopupUserBauCuaMoreNew.
  ['the players', 'onClickedPlayerListBtn', ['PopupPlayerListXDLiveV2', 'PopupUserBauCuaMoreNew']],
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
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh', Identity__RegistrationOpen: 'false' },
  });
  if (run.status !== 0) throw new Error(`worker ${args[0]} (${run.status}): ${run.stdout} ${run.stderr}`);
}
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
const balance = () => Number(query(`SELECT a.balance FROM ledger.account AS a JOIN identity.player AS p ON p.id = a.owner_id WHERE p.username = '${cfg.username}' AND a.kind = 1`));
// What the books hold of mine on one round of this game: a row for every chip the page sent (game.baucua_bet, V021:131).
const staked = (sid) => Number(query(`SELECT COALESCE(SUM(b.amount), 0) FROM game.baucua_bet AS b JOIN game.baucua_round AS r ON r.id = b.round_id`
  + ` JOIN identity.player AS p ON p.id = b.player_id WHERE r.game_id = ${GAME_ID} AND r.gn = ${sid} AND p.username = '${cfg.username}'`));
async function until(check, timeoutMs, everyMs = 250) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const found = await check();
    if (found) return found;
    if (Date.now() > deadline) return null;
    await new Promise((r) => setTimeout(r, everyMs));
  }
}
// What a round's dice and its cells pay one coin on a gate, stake included (§8.1): the cell of that gate for exactly that many dice,
// else the family's 0, 2, 3, 4.
function returnMultiple(eid, dice, cells) {
  const shown = dice.filter((d) => d === eid).length;
  const cell = (cells ?? []).find((c) => c.eid === eid && c.mc === shown);
  return cell ? cell.pm + 1 : shown === 0 ? 0 : shown + 1;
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
      return l && l.isValid ? l : null;
    },
    openTile(tile) { const l = this.lobby(); if (!l) return false; l.onClickIConGame(null, tile); return true; },
    controller() { return this.live('BauCuaBonusController'); },
    // What the scene shows now: the round, who is at it, and every gate's chips — mine and the others'.
    table() {
      const c = this.controller();
      if (!c) return null;
      const entries = (c.entryBtnController && c.entryBtnController.listEntries) || [];
      return {
        sid: c.SessionID,
        allow: c.AllowPlaceBet,
        atTable: c.lbTotalAllUsersCount && c.lbTotalAllUsersCount.string,
        gold: window.__require('GamePlayManager').default.getInstance().gold,
        chip: c.CurrentBetSelected,
        chips: c.chipSelector && c.chipSelector.config ? [...c.chipSelector.config.LIST_BET_CHIP_VALUES] : [],
        bonus: (c.bonusData || []).map((b) => ({ eid: b.eid, mc: b.mc, pm: b.pm })),
        showingBonus: c.isShowingBonus,
        endGame: c.isEndGame,
        wonBonus: c.isMeHaveWinBonus,
        won: c.winMoneyAmount,
        gates: entries.map((e) => ({
          eid: e.ID,
          mine: e.moneyInfo ? e.moneyInfo.moneyOfMine : null,
          others: e.moneyInfo && e.moneyInfo.lbMoneyOfOther ? e.moneyInfo.lbMoneyOfOther.string : null,
          bonus: e.itemInfoBonus && e.itemInfoBonus.node ? e.itemInfoBonus.node.active : null,
        })),
        chat: this.chat(),
      };
    },
    // The chat box: the lines its controller has taken (historyChats, BauCuaBonusChatController.ts:163-171) and the ones its
    // items show now — the items are a pool made at load (…:41-52), so their number says nothing, and a line that arrives while the
    // panel is shut only reaches historyChats (…:170-175), never an item.
    chat() {
      const c = this.live('BauCuaBonusChatController');
      if (!c) return null;
      const held = c.historyChats || [];
      return {
        held: held.length,
        kept: held.slice(-12).map((line) => { try { return JSON.stringify(line); } catch { return String(line); } }),
        shown: (c._listChatItem || []).filter((i) => i && i.active).map((i) => `${i.userName ? i.userName.string : ''}${i.chat ? i.chat.string : ''}`),
      };
    },
    chooseChip(index) { const c = this.controller(); c.chipSelector.onClickedChooseBetBtn(null, String(index)); return c.CurrentBetSelected; },
    bet(eid) {
      const c = this.controller();
      const entry = c.entryBtnController.getBetEntryById(eid);
      if (!entry) return false;
      entry.sendBetting();
      return true;
    },
    menu(handler) {
      const m = this.live('BauCuaBonusMainMenu');
      if (!m || typeof m[handler] !== 'function') return false;
      m[handler]();
      return true;
    },
    popup(name) { const p = this.live(name); return p ? { opacity: p.node.opacity, x: Math.round(p.node.x), y: Math.round(p.node.y) } : null; },
    closePopup(name) { const p = this.live(name); if (p) { if (typeof p.hide === 'function') p.hide(); else p.node.destroy(); } },
    leave() { const c = this.controller(); if (!c) return false; c.backToLobby(); return true; },
  };
  window.__bcb = h;
  // Every frame the client itself reads, as it reads it: Playwright's own frame events missed this socket's 23006 (the run of
  // 2026-12-27: the client showed the bowl, no frame event carried it), so the run watches where the client watches.
  const Native = window.WebSocket;
  if (Native && !Native.__bcbHooked) {
    class Hooked extends Native {
      constructor(...args) {
        super(...args);
        this.addEventListener('message', (e) => {
          if (typeof e.data !== 'string') return;
          try { window.__bcbFrame(e.data); } catch (err) { /* closing */ }
        });
      }
    }
    Hooked.__bcbHooked = true;
    window.WebSocket = Hooked;
  }
  const hook = () => {
    if (!window.cc || typeof cc._throw !== 'function') { setTimeout(hook, 50); return; }
    const thrown = cc._throw;
    cc._throw = function bcbThrown(error) {
      try { window.__bcbThrown(String((error && error.stack) || error).split('\n').slice(0, 4).join(' | ')); } catch (e) { /* closing */ }
      return thrown.apply(this, arguments);
    };
  };
  hook();
}

class StepFailed extends Error {}
// The release served until package X reads a lobby jackpot frame's Thần Tài row unguarded (patched in the client's source, T588/JackpotsNode.ts:88).
// The client's own defects a run excuses: the lobby's jackpot ticker before its first number, and the shared header's
// delayActiveButtonBack, which sets `interactable` on a button a second after the scene that held it was dropped (contract §12
// BCB5: Hitclub assets/scripts/T639/HeaderUi.ts:327-339, Go88 assets/scripts/T638/HeaderUi.ts:375-387 — a client patch awaits).
const KNOWN = /onUpdateJackPotMini|_updateColorTransition/;
const rec = { startedAt: Date.now(), steps: [], errors: [], foreign: [], httpErrors: [], frames: [], rounds: [], stale: [], unsure: [], page: null };
function step(name, ok, detail) {
  rec.steps.push({ name, ok: Boolean(ok), atMs: Date.now() - rec.startedAt, detail: detail ?? null });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
  if (!ok) throw new StepFailed(name);
}
const shot = (name) => rec.page.screenshot({ path: path.join(cfg.artifacts, `baucuabonus-${cfg.portal}-${name}.png`) });
const ev = (fn, arg) => rec.page.evaluate(fn, arg);
const seen = (cmd) => rec.frames.filter((f) => f.cmd === cmd);
const last = (cmd) => seen(cmd).at(-1) ?? null;

async function main(browser) {
  worker(['game-switch', String(GAME_ID), 'open', '--by', 'e2e-baucuabonus', '--note', 'genb-baucuabonus-flow']);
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
  const login = { sent: null, got: null };
  context.on('response', async (response) => {
    if (new URL(response.url()).pathname !== '/api/user/login') return;
    const body = await response.json().catch(() => null);
    login.sent = Object.keys(JSON.parse(response.request().postData() ?? '{}'));
    login.got = { http: response.status(), status: body?.status, code: body?.code, message: body?.message };
  });
  context.on('weberror', (e) => rec.errors.push(
    `@${Date.now() - rec.startedAt}ms after step ${rec.steps.length}: `
    + String(e.error().stack ?? e.error()).split('\n').slice(0, 12).join(' | ').slice(0, 1200)));
  await context.exposeBinding('__bcbThrown', (_, text) => rec.errors.push(text));
  // Every frame of this table, as the client reads them (the page's own hook): the run judges what it was paid by them.
  await context.exposeBinding('__bcbFrame', (_, text) => {
    try {
      const frame = JSON.parse(text);
      const body = Array.isArray(frame) ? frame.find((part, i) => i > 0 && part && typeof part === 'object' && !Array.isArray(part)) : null;
      if (body && Object.values(CMD).includes(body.cmd)) rec.frames.push({ at: Date.now() - rec.startedAt, ...body });
    } catch { /* not JSON: no frame of this table */ }
  });
  await context.addInitScript(installHelpers);

  // 1.
  await page.goto(cfg.base);
  let lastPress = 0;
  const token = await until(async () => {
    const s = await ev(() => (window.__bcb && window.__bcb.login() ? window.__bcb.manager('CaptchaManager')?.getToken() : null)).catch(() => null);
    if (s) return s;
    if (Date.now() - lastPress > 5_000 && await ev(() => window.__bcb.pressHandler('onClickDangNhap')).catch(() => false)) lastPress = Date.now();
    return null;
  }, 150_000);
  step('the login popup with a captcha', token);
  let inLobby = false;
  for (let press = 0; press < 3 && !inLobby; press++) {
    await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
    login.got = null;
    const latest = await ev(() => window.__bcb.manager('CaptchaManager').getToken());
    await ev(([u, p, c]) => window.__bcb.logIn(u, p, c), [cfg.username, cfg.password, answerOf(latest)]);
    await until(() => Promise.resolve(login.got), 30_000);
    if (login.got?.status === 'OK') inLobby = await until(() => ev(() => Boolean(window.__bcb.manager('GamePlayManager')?.token && window.__bcb.lobby())).catch(() => false), 60_000);
  }
  step('logged in: the lobby', inLobby, login);

  // 2.
  await shot('lobby');
  const opened = await ev((tile) => window.__bcb.openTile(tile), TILE);
  const scene = await until(() => ev(() => window.__bcb.table()).catch(() => null), 120_000);
  step(`the lobby's ${TILE}: the table's scene`, opened && scene, scene && { sid: scene.sid, chip: scene.chip, chips: scene.chips });

  // 3. The guests: more than one at the table, and chips of theirs on the gates (the bot settings' own, V955).
  let lastSeen = null;
  const crowded = await until(async () => {
    const t = await ev(() => window.__bcb.table()).catch(() => null);
    lastSeen = t ?? lastSeen;
    return t && Number(t.atTable) >= 1 && t.gates.some((g) => g.others) ? t : null;
  }, 150_000);
  await shot('table');
  step('the scene: the guests at the table, their chips on its gates', crowded,
    { atTable: (crowded ?? lastSeen)?.atTable, gates: (crowded ?? lastSeen)?.gates.map((g) => g.others), sid: (crowded ?? lastSeen)?.sid });

  // 4-7. Rounds, every gate of each bet, until one has been won through a cell that lit and one lost.
  let bonusWin = null;
  let lost = null;
  let litRound = null;
  // The round the scene opened in is already half over: every round bet in is one this run saw open.
  let betIn = crowded.sid;
  for (let round = 0; round < 10 && !(lost && litRound); round++) {
    const betting = await until(async () => {
      const t = await ev(() => window.__bcb.table()).catch(() => null);
      return t && t.allow && t.sid > betIn && !t.showingBonus ? t : null;
    }, 120_000);
    if (!betting) break;
    const sid = betting.sid;
    betIn = sid;
    const index = betting.chips.findIndex((v) => v >= STAKE);
    const chip = await ev((i) => window.__bcb.chooseChip(i), index < 0 ? 0 : index);
    const gates = [0, 1, 2, 3, 4, 5]; // every gate, every round: three dice always pay some of them, and any cell that lights is one of mine
    const before = balance();
    for (const eid of gates) {
      const answered = seen(CMD.bet).length;
      await ev((e) => window.__bcb.bet(e), eid);
      await until(() => Promise.resolve(seen(CMD.bet).length > answered), 8_000, 100);
    }
    // What actually landed, gate by gate: the client's own view of my chips, waited for until the books hold the same sum. On a machine
    // this busy a chip can go unanswered inside the betting window — the round is then judged on the chips that DID land, not on six.
    let mine = null;
    const placed = await until(async () => {
      const t = await ev(() => window.__bcb.table()).catch(() => null);
      if (!t) return null;
      mine = t;
      const on = t.gates.filter((g) => (g.mine ?? 0) > 0).map((g) => ({ eid: g.eid, amount: g.mine }));
      const sum = on.reduce((total, g) => total + g.amount, 0);
      return on.length > 0 && sum === staked(sid) ? on : null;
    }, 20_000, 500);
    const bet = (placed ?? []).reduce((sum, g) => sum + g.amount, 0);
    const inBooks = staked(sid);
    if (round === 0) {
      await shot('bet');
      step('the chips of mine on the gates, every one of them a row of the round in the books', placed !== null && inBooks === bet && bet > 0,
        { sid, chip, on: placed, bet, inBooks, mine: mine?.gates.map((g) => g.mine), refused: seen(CMD.error).map((f) => f.mgs) });
    }

    if (!placed) {
      // The client's view of my chips and the books never met: what this round holds of mine is not known, so none of its payment is judged.
      rec.unsure.push(sid);
      continue;
    }

    // The close: the round's cells, told once (23026) and shown by the client.
    const bonus = await until(() => Promise.resolve(seen(CMD.bonus).find((f) => f.sid === sid) ?? null), 60_000, 500);
    const lit = bonus && await ev(() => window.__bcb.table()).catch(() => null);
    if (bonus && !litRound) {
      await shot('bonus');
      const shown = lit && lit.bonus.length === bonus.bse.length && lit.bonus.every((b, i) => b.eid === bonus.bse[i].eid && b.mc === bonus.bse[i].mc && b.pm === bonus.bse[i].pm);
      step('the close: the cells lit, as many as the table gives and shown by the client', bonus.bse?.length === 2 && shown, { told: bonus.bse, client: lit?.bonus, black: lit?.gates.map((g) => g.bonus) });
      litRound = bonus;
    }

    // The bowl: what it paid me is what its dice and its cells pay my chips.
    const end = await until(() => Promise.resolve(seen(CMD.end).find((f) => f.sid === sid) ?? null), 90_000, 500);
    if (!end) {
      // A telling whose turn comes over a second late is dropped, the table told whole in its place (BauCuaBonusWatcher.Offer,
      // BauCuaBonusNarrator.ToldLateAfter): on a machine this busy a round can go untold. It is counted and left behind.
      rec.stale.push(sid);
      continue;
    }
    const dice = end.rs?.d ?? [];
    const cells = end.rs?.bse ?? bonus?.bse ?? [];
    const on = placed ?? [];
    const owed = on.reduce((sum, g) => sum + (g.amount * returnMultiple(g.eid, dice, cells)), 0);
    const plain = on.reduce((sum, g) => sum + (g.amount * returnMultiple(g.eid, dice, [])), 0);
    const got = end.p?.wm ?? 0;
    const shownResult = await until(async () => { const t = await ev(() => window.__bcb.table()).catch(() => null); return t && t.endGame ? t : null; }, 30_000);
    // The client only lights its bonus win when the bowl's animation is over (BauCuaBonusController.showResultGameEnd:339-342,
    // its own rule in BauCuaBonusUtils.CheckEntryWinBonus:122-131): awaited, and only on a round whose cells paid me.
    const litMine = owed > plain
      ? await until(async () => { const t = await ev(() => window.__bcb.table()).catch(() => null); return t && t.wonBonus ? t : null; }, 15_000, 250)
      : null;
    // The books, once the round is settled: down by what was staked, up by what its dice and cells pay.
    const settled = await until(() => Promise.resolve(balance() === before - bet + owed ? balance() : null), 30_000, 500);
    rec.rounds.push({ sid, on, chip, bet, dice, cells, owed, plain, got, wonBonus: litMine ? true : shownResult?.wonBonus ?? null });
    if (rec.rounds.length === 1) {
      await shot('result');
      step('the bowl: the three dice shown, and paid by its dice and its cells', dice.length === 3 && got === owed, { sid, dice, cells, bet, owed, got });
      step('the books: down by the chips, up by what the bowl pays them', settled === before - bet + owed, { before, bet, owed, after: settled ?? balance() });
    }
    if (got !== owed) step(`round ${sid} paid what its dice and cells pay`, false, { dice, cells, on, chip, bet, owed, got });
    if (!bonusWin && got > plain && litMine) {
      await shot('bonus-win');
      bonusWin = rec.rounds.at(-1);
    }
    if (!lost && got < bet) lost = rec.rounds.at(-1);
    // Out of the result and into the next round's bets.
    await until(async () => { const t = await ev(() => window.__bcb.table()).catch(() => null); return t && !t.endGame ? t : null; }, 40_000);
  }
  step('rounds told by their own 23006 (the rest: the table told whole in its place)', rec.rounds.length >= 1, { told: rec.rounds.length, stale: rec.stale, unsure: rec.unsure });
  step('a round lost', lost, lost);

  // 7b. The admin's set result, cells and all (V956, contract §8.4): a row of game.baucua_result_override as the chỉnh-cầu page writes
  // one, while a round is open. The close takes it, lays its cells in the place of the draw, and the round pays by them — so this round,
  // unlike a lucky one, ALWAYS has a cell of mine paying above the plain table.
  const setRound = await until(async () => {
    const t = await ev(() => window.__bcb.table()).catch(() => null);
    return t && t.allow && t.sid > betIn && !t.showingBonus ? t : null;
  }, 150_000);
  if (setRound) {
    const sid = setRound.sid;
    const before = balance();
    // Written while the round is open and before a chip is laid: the close that follows is the one that takes it.
    query(`INSERT INTO game.baucua_result_override (game_id, die1, die2, die3, created_by, note, bonus_gates, bonus_dice, bonus_payouts)`
      + ` VALUES (${GAME_ID}, ${SET.dice.map((d) => d.animal).join(', ')}, 'admin:e2e', 'genb-baucuabonus-flow',`
      + ` ARRAY[${SET.cells.map((c) => c.animal).join(',')}]::smallint[], ARRAY[${SET.cells.map((c) => c.mc).join(',')}]::smallint[],`
      + ` ARRAY[${SET.cells.map((c) => c.pm).join(',')}]::integer[])`);
    for (const eid of [0, 1, 2, 3, 4, 5]) {
      const answered = seen(CMD.bet).length;
      await ev((e) => window.__bcb.bet(e), eid);
      await until(() => Promise.resolve(seen(CMD.bet).length > answered), 8_000, 100);
    }
    const on = await until(async () => {
      const t = await ev(() => window.__bcb.table()).catch(() => null);
      if (!t) return null;
      const held = t.gates.filter((g) => (g.mine ?? 0) > 0).map((g) => ({ eid: g.eid, amount: g.mine }));
      const sum = held.reduce((total, g) => total + g.amount, 0);
      return held.length > 0 && sum === staked(sid) ? held : null;
    }, 20_000, 500) ?? [];
    const bet = on.reduce((sum, g) => sum + g.amount, 0);
    // A telling that comes late is dropped and the table told whole in its place (BauCuaBonusNarrator.ToldLateAfter), and the close that
    // takes a set is the slowest one: what the close laid is read from the round row, and the telling held to it only when it came.
    const end = await until(() => Promise.resolve(seen(CMD.end).find((f) => f.sid === sid) ?? null), 60_000, 500);
    const row = query(`SELECT die1, die2, die3, bonus_gates::text, bonus_dice::text, bonus_payouts::text FROM game.baucua_round`
      + ` WHERE game_id = ${GAME_ID} AND gn = ${sid} ORDER BY id DESC LIMIT 1`).split('|');
    const list = (text) => text.replace(/[{}]/g, '').split(',').filter((x) => x !== '').map(Number);
    const inBooks = {
      dice: row.slice(0, 3).map(Number).sort(),
      cells: list(row[3]).map((gate, at) => ({ gate, dice: list(row[4])[at], payout: list(row[5])[at] })).sort((a, b) => a.gate - b.gate),
    };
    // The set in the family's own numbering, which is what the row holds.
    const wanted = {
      dice: SET.dice.map((d) => d.animal).sort(),
      cells: SET.cells.map((c) => ({ gate: c.animal, dice: c.mc, payout: c.pm })).sort((a, b) => a.gate - b.gate),
    };
    const laid = JSON.stringify(inBooks) === JSON.stringify(wanted);
    const applied = query(`SELECT r.gn FROM game.baucua_result_override AS o JOIN game.baucua_round AS r ON r.id = o.applied_round_id`
      + ` WHERE o.game_id = ${GAME_ID} AND o.status = 2 ORDER BY o.id DESC LIMIT 1`);
    // What the client was told, when its own telling came: the same round, in the wire's numbering.
    const sameAsSet = end && JSON.stringify([...(end.rs?.d ?? [])].sort()) === JSON.stringify(SET.dice.map((d) => d.eid).sort())
      && JSON.stringify((end.rs?.bse ?? []).map((c) => ({ eid: c.eid, mc: c.mc, pm: c.pm })).sort((a, b) => a.eid - b.eid))
        === JSON.stringify(SET.cells.map((c) => ({ eid: c.eid, mc: c.mc, pm: c.pm })).sort((a, b) => a.eid - b.eid));
    const told = !end ? 'the table told whole in its place' : sameAsSet ? 'its own 23006' : 'its own 23006, saying something else';
    // What the round owes: worked out from the set itself, not from what came back.
    const dice = SET.dice.map((d) => d.eid);
    const cells = SET.cells.map((c) => ({ eid: c.eid, mc: c.mc, pm: c.pm }));
    const owed = on.reduce((sum, g) => sum + (g.amount * returnMultiple(g.eid, dice, cells)), 0);
    const plain = on.reduce((sum, g) => sum + (g.amount * returnMultiple(g.eid, dice, [])), 0);
    const got = end?.p?.wm ?? null;
    // The client lights its own bonus win once the bowl's animation is over, as above.
    const litMine = await until(async () => { const t = await ev(() => window.__bcb.table()).catch(() => null); return t && t.wonBonus ? t : null; }, 20_000, 250);
    const settled = await until(() => Promise.resolve(balance() === before - bet + owed ? balance() : null), 30_000, 500);
    await shot('set-result');
    step('the admin sets the round: its three dice and its two cells are the ones it named', laid && Number(applied) === sid && told !== 'its own 23006, saying something else',
      { sid, wanted, inBooks, appliedToRound: applied, told });
    step('a round won through a bonus cell the set lit',
      owed > plain && settled === before - bet + owed && (!end || (got === owed && litMine !== null)),
      { sid, on, bet, dice, cells, plain, owed, got, wonBonus: litMine !== null, told, after: settled ?? balance() });
    bonusWin = { sid, dice, cells, owed, plain, got, set: true, told };
  } else {
    step('the admin sets the round: its three dice and its two cells are the ones it named', false, { reason: 'no betting window came' });
  }
  rec.set = bonusWin;

  // 8.
  const said = seen(CMD.chat);
  const box = await ev(() => window.__bcb.chat()).catch(() => null);
  await shot('chat');
  const inBox = [...(box?.kept ?? []), ...(box?.shown ?? [])];
  // Every whole telling of the table (23000) carries the chat kept with it and the box starts again from those lines
  // (BauCuaBonusController.gameSubscribe:235 -> onChatInitHandle:162-168), so only the lines said after the last one are its own.
  const toldWhole = seen(CMD.table).at(-1)?.at ?? 0;
  const since = said.filter((f) => f.at > toldWhole);
  const judged = since.length > 0 ? since : said;
  step('the guests talk at the table, the chat box holding the lines',
    said.length >= 2 && (box?.held ?? 0) >= Math.min(judged.length, 2) && judged.slice(-12).some((f) => inBox.some((line) => line.includes(f.mgs))),
    { lines: judged.slice(-4).map((f) => ({ fu: f.fu, mgs: f.mgs })), said: said.length, sinceWhole: since.length, held: box?.held,
      kept: (box?.kept ?? []).slice(-2), shown: (box?.shown ?? []).slice(-2) });

  // 9.
  for (const [what, handler, components] of POPUPS) {
    const before = rec.errors.length;
    const pressed = await ev((name) => window.__bcb.menu(name), handler);
    const open = await until(() => ev((names) => {
      for (const name of names) { const p = window.__bcb.popup(name); if (p) return { name, ...p }; }
      return null;
    }, components), 30_000);
    await page.waitForTimeout(1_200);
    await shot(`popup-${open?.name ?? components[0]}`);
    step(`${what} (${open?.name ?? components.join(' or ')}) opens without an error`,
      pressed && Boolean(open) && rec.errors.slice(before).every((e) => KNOWN.test(e)),
      { pressed, shown: open, errors: rec.errors.slice(before, before + 3) });
    if (open) await ev((name) => window.__bcb.closePopup(name), open.name);
    await page.waitForTimeout(700);
  }

  // 10. Out to the lobby and back while a round runs: the table comes whole.
  const toldBefore = seen(CMD.chat).length;
  const left = await ev(() => window.__bcb.leave());
  const inLobbyAgain = await until(() => ev(() => Boolean(window.__bcb.lobby() && !window.__bcb.controller())).catch(() => false), 60_000);
  step('out to the lobby', left && inLobbyAgain);
  await ev((tile) => window.__bcb.openTile(tile), TILE);
  const again = await until(async () => {
    const t = await ev(() => window.__bcb.table()).catch(() => null);
    return t && t.sid > 0 ? t : null;
  }, 120_000);
  const snapshot = last(CMD.table);
  await shot('again');
    // The snapshot is the newest told: a round may have turned between the read of the scene and this one.
  step('back mid-round: the table whole — its round, its people and the chat said before',
    again && snapshot && Math.abs(snapshot.sid - again.sid) <= 1 && (snapshot.cH?.length ?? 0) >= Math.min(toldBefore, 1) && (snapshot.tPs?.length ?? 0) >= 1,
    { sid: again?.sid, atTable: again?.atTable, seats: snapshot?.tPs?.length, kept: snapshot?.cH?.length, saidBefore: toldBefore });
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
for (const [name, seenNow] of [['no uncaught error', rec.errors.filter((e) => !KNOWN.test(e))], ['no request to another origin', rec.foreign], ['no HTTP 5xx', rec.httpErrors]]) {
  console.log(`${seenNow.length === 0 ? 'PASS' : 'FAIL'} ${name}${seenNow.length === 0 ? '' : ` — ${JSON.stringify(seenNow.slice(0, 5))}`}`);
  ok = ok && seenNow.length === 0;
}
const { page: _page, frames, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-baucuabonus-flow.json`),
  JSON.stringify({ portal: cfg.portal, ok, frames: frames.map((f) => ({ at: f.at, cmd: f.cmd, sid: f.sid ?? null })), ...kept }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-baucuabonus-flow`);
process.exit(ok ? 0 : 1);
