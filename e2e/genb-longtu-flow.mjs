#!/usr/bin/env node
// Long Tu (612, the client's vgmn_203 and its scene LongTu, whose body is T595/LongTuController; docs/cong/go88/HOP-DONG-LONG-TU.md)
// through a gen B portal's client, on the site e2e/genb-local.mjs makes (phase longtu-flow), in a phone's Chromium held landscape, driven
// through the client's own components — the ticket's step 4 and the lead's word of 2026-12-27 (the wire phase sees no broken scene, no
// locked button and no page error):
//   1. 612's switch opened on this run's database; logged in through the login popup (the captcha's answer read from the test database)
//   2. the lobby's tile vgmn_203 opens the scene: the round on screen is the round in the database — its number, the hash it published,
//      the six quotes on its cells and the cards turned over so far
//   2b. the table is not empty: the people on it, the guests' money on the cells and their chat, each read off the client's own
//      components (contract §8.4) — the lead's word of 2026-12-27, a portal whose master is off showing an empty felt
//   3. a bet on the turn running: one row at the quote the cell showed, the round's escrow holds it, and the purse on screen falls to
//      what the ledger says
//   4. the result: the fourth card of each side turned over, the eight cards and the two scores on screen are the round's own, the side
//      that won is the row's — and the string the client is given hashes to the hash it was shown at the open
//   5. settled: the position's return is the paytable's on the quote the bet was taken at, and the purse on screen is the ledger's again
//   6. out to the lobby and in again: the scene opens on the round after, and the road holds the round just settled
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
  console.error('genb-longtu-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=longtu-flow)');
  process.exit(2);
}
const siteHost = new URL(cfg.base).host;
const siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
const GAME = 612;
const TILE = 'vgmn_203';
const STAKE = 10_000;
const CHIP = 3; // LongTuController.chipValues: [500, 1k, 5k, 10k, …]
const MAIN = 1; // ledger.account_kind: a player's main purse
const ESCROW = 84; // AccountKind.LongTuRoundEscrow (V940)
const SETTLED = 3;
const BLUE = 1;
const RED = 2;
const DRAW = 3;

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
    gold() { const g = this.manager('GamePlayManager'); return g ? g.gold : null; },
    // One cell of the table as the player sees it: the id the server gave it (-1 when it takes no bets), its quote, what this player
    // holds on it, the card turned over above it and the score drawn beside it.
    cell(button) {
      return button ? {
        eid: button.eid,
        odd: button.winRate,
        bet: button.currentBet,
        // Everybody's money on the cell, and the line the player reads under it (GameLiveEntryButton:95-99).
        total: button.totalBet,
        totalText: button.totalBetLabel ? button.totalBetLabel.string : null,
        card: button.card && button.card.node.active ? button.card.serverCode : null,
        score: button.lbScore ? button.lbScore.string : null,
      } : null;
    },
    // The table as the player sees it. The two sides are read through the client's own accessors (LongTuEntryController), never by index.
    table() {
      const c = this.live('LongTuController');
      if (!c || !c.entryController || !c.entryController.longtuEntryButtons) return null;
      const turns = [0, 1, 2, 3];
      return {
        sid: c.sessionID, turn: c.currentTurn, betting: c.isBetting, result: c.isResultPhase, hasBet: c.hasBet,
        // The commitment: the hash while the round runs, the string it names once the result is in (LTC:844 setSHA256).
        sha: c.sha256, title: c.lbResultTitle ? c.lbResultTitle.string : null,
        users: c.lbTotalUser ? c.lbTotalUser.string : null, chip: c.moneyChoose,
        blueScore: c.totalBlueScore, redScore: c.totalRedScore,
        blue: turns.map((t) => this.cell(c.entryController.getBlueEntryByTurn(t))),
        red: turns.map((t) => this.cell(c.entryController.getRedEntryByTurn(t))),
        history: c.statisticDataProcessor.getHistory().map((row) => ({ side: row.side, blue: row.blueCards, red: row.redCardS })),
        gold: this.gold(),
        // The chat as it stands on screen: the items the controller keeps, those it shows (TempChatController.chatArray, ItemChat).
        me: (this.manager('GamePlayManager') || {}).displayName,
        chat: (c.chatController && c.chatController.chatArray ? c.chatController.chatArray : [])
          .filter((item) => item && item.isValid && item.node.active && item.content && item.content.string)
          .map((item) => ({ name: item.username ? item.username.string : '', text: item.content.string })),
      };
    },
    // The chip the client bets with, pressed as a player presses it (BetChipSelectorV2.onClickChoseChip).
    chip(index) {
      const c = this.live('LongTuController');
      c.chipSelector.onClickChoseChip(null, String(index));
      return c.moneyChoose;
    },
    // A tap on a cell: the entry button's own click (GameLiveEntryButton.onClickBtn → LongTuController.onEntryClick).
    tap(side, turn) {
      const c = this.live('LongTuController');
      const button = side === 1 ? c.entryController.getBlueEntryByTurn(turn) : c.entryController.getRedEntryByTurn(turn);
      if (!button) return false;
      const own = button.node.getComponent(cc.Button);
      if (own && own.interactable && own.enabledInHierarchy) return this.press(own);
      button.onClickBtn();
      return true;
    },
    leave() { const c = this.live('LongTuController'); c.processExit(); return true; },
  };
  window.__lt = h;
  const hook = () => {
    if (!window.cc || typeof cc._throw !== 'function') { setTimeout(hook, 50); return; }
    const thrown = cc._throw;
    cc._throw = function ltThrown(error) {
      try { window.__ltThrown(String((error && error.stack) || error).split('\n').slice(0, 4).join(' | ')); } catch (e) { /* closing */ }
      return thrown.apply(this, arguments);
    };
  };
  hook();
}

class StepFailed extends Error {}
// The release served until package X reads a lobby jackpot frame's Than Tai row unguarded (patched in the client's source, T588/JackpotsNode.ts:88).
// Đ Long Tu's own chat controller ends loadChat on a name its six parameters do not hold - longtu/scripts/T596/TempChatController.ts:233
// `if (rawData)`, the same line on both portals, a name lost when the bundle was decompiled. Every line of chat as it arrives (15008, its
// own writer's too) throws there AFTER the line is on the list, so the lines show but the box never scrolls to the newest. Not this lane's
// to patch (00-CHUNG: the client is chat 04's): told to the lead on 2026-12-27, waiting for a client package.
const KNOWN = /onUpdateJackPotMini|rawData is not defined/;
const rec = { startedAt: Date.now(), steps: [], errors: [], foreign: [], httpErrors: [], frames: [], page: null };
function step(name, ok, detail) {
  rec.steps.push({ name, ok: Boolean(ok), atMs: Date.now() - rec.startedAt, detail: detail ?? null });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
  if (!ok) throw new StepFailed(name);
}
const shot = (name) => rec.page.screenshot({ path: path.join(cfg.artifacts, `longtu-${cfg.portal}-${name}.png`) });
const ev = (fn, arg) => rec.page.evaluate(fn, arg);

const playerId = () => Number(query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`));
const purse = (who) => Number(query(`SELECT coalesce((SELECT balance FROM ledger.account WHERE owner_id = ${who} AND kind = ${MAIN}), 0)`));
const escrowOf = (id) => Number(query(`SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = ${ESCROW} AND owner_id = ${id}), 0)`));
// A round as the database has it; its cards only once it is settled, so nothing here can be mistaken for what the page was told early.
function round(counter) {
  const row = query(
    `SELECT id || '|' || status || '|' || md5 || '|' || array_to_string(odds_blue, ',') || '|' || array_to_string(odds_red, ',')
            || '|' || coalesce(array_to_string(shown_blue, ','), '') || '|' || coalesce(array_to_string(shown_red, ','), '')
            || '|' || coalesce(result::text, '') || '|' || coalesce(result_source::text, '')
       FROM game.longtu_round WHERE game_id = ${GAME} AND counter = ${counter}`);
  if (!row) return null;
  const [id, status, md5, oddsBlue, oddsRed, blue, red, result, source] = row.split('|');
  const codes = (text) => (text === '' ? [] : text.split(',').map(Number));
  return {
    id: Number(id), status: Number(status), md5, oddsBlue: codes(oddsBlue), oddsRed: codes(oddsRed),
    blue: codes(blue), red: codes(red), result: result === '' ? null : Number(result), source: source === '' ? null : Number(source),
  };
}
// What the player holds in a round, and what the settlement gave back (−1 before it).
function position(id, who) {
  const row = query(`SELECT stake || '|' || coalesce(returned::text, '-1') FROM game.longtu_round_player WHERE round_id = ${id} AND player_id = ${who}`);
  if (!row) return null;
  const [stake, returned] = row.split('|').map(Number);
  return { stake, returned };
}
function bets(id, who) {
  const rows = query(`SELECT turn || '|' || side || '|' || amount || '|' || odds FROM game.longtu_bet WHERE round_id = ${id} AND player_id = ${who} ORDER BY id`);
  return rows === '' ? [] : rows.split('\n').map((row) => {
    const [turn, side, amount, odds] = row.split('|').map(Number);
    return { turn, side, amount, odds };
  });
}
// A card's score as both sides count it: the ace one, the king thirteen (Deck.ScoreOf; the client's getCardValue).
const scoreOf = (code) => Math.floor(code / 4) + 1;
const sum = (codes) => codes.reduce((all, code) => all + scoreOf(code), 0);
// What a bet comes back as (Games.LongTu.Paytable): the stake at its quote when its side wins, the stake itself on a draw, nothing else.
const returnOf = (bet, result) => (result === DRAW ? bet.amount : (result === bet.side ? (bet.amount * bet.odds) / 100 : 0));

async function main(browser) {
  worker(['game-switch', String(GAME), 'open', '--by', 'e2e-longtu', '--note', 'genb-longtu-flow']);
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
  context.on('weberror', (e) => rec.errors.push(String(e.error().stack ?? e.error()).split('\n').slice(0, 4).join(' | ').slice(0, 500)));
  await context.exposeBinding('__ltThrown', (_, text) => rec.errors.push(text));
  await context.addInitScript(installHelpers);
  // The game's own frames, to show what the server sent at each step (the error frame 1 among them).
  page.on('websocket', (ws) => ws.on('framereceived', (f) => {
    if (typeof f.payload !== 'string') return;
    try {
      const frame = JSON.parse(f.payload);
      const body = Array.isArray(frame) ? frame.find((part, i) => i > 0 && part && typeof part === 'object' && !Array.isArray(part)) : null;
      if (body && [1, 15000, 15002, 15005, 15006, 15007, 15008, 15022, 15024].includes(body.cmd)) {
        rec.frames.push({ atMs: Date.now() - rec.startedAt, cmd: body.cmd, sid: body.sid, mgs: body.mgs, wS: body.rs ? body.rs.wS : undefined });
      }
    } catch { /* not JSON: no frame of this table */ }
  }));

  // 1.
  await page.goto(cfg.base);
  let lastPress = 0;
  const token = await until(async () => {
    const s = await ev(() => (window.__lt && window.__lt.login() ? window.__lt.manager('CaptchaManager')?.getToken() : null)).catch(() => null);
    if (s) return s;
    if (Date.now() - lastPress > 5_000 && await ev(() => window.__lt.pressHandler('onClickDangNhap')).catch(() => false)) lastPress = Date.now();
    return null;
  }, 150_000);
  step('the login popup with a captcha', token);
  let inLobby = false;
  for (let press = 0; press < 3 && !inLobby; press++) {
    await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
    login.got = null;
    const latest = await ev(() => window.__lt.manager('CaptchaManager').getToken());
    await ev(([u, p, c]) => window.__lt.logIn(u, p, c), [cfg.username, cfg.password, answerOf(latest)]);
    await until(() => Promise.resolve(login.got), 30_000);
    if (login.got?.status === 'OK') inLobby = await until(() => ev(() => Boolean(window.__lt.manager('GamePlayManager')?.token && window.__lt.lobby())).catch(() => false), 60_000);
  }
  step('logged in: the lobby', inLobby, login);
  const who = playerId();

  // 2. The tile: the scene, and the round on screen against the round in the database.
  await shot('lobby');
  const opened = await ev((tile) => { const l = window.__lt.lobby(); l.onClickIConGame(null, tile); return true; }, TILE);
  const seen = await until(async () => {
    const t = await ev(() => window.__lt.table()).catch(() => null);
    return t && t.sid > 0 && t.betting && t.turn >= 0 ? t : null;
  }, 180_000);
  await shot('table');
  const row = seen && round(seen.sid);
  // The quotes: each turn's two cells carry the round's own, in hundredths, once that turn has started (the round hands them over one
  // turn at a time, 15005 then 15024); a cell the round closed, and every cell of a turn still to come, carries the client's −1 and no
  // quote.
  const cellOf = (cell, odds, turn, side) => (turn <= seen.turn && odds !== 0
    ? cell.eid === (turn + 1) * 1000 + side && Math.round(cell.odd * 100) === odds
    : cell.eid === -1 && cell.odd === 0);
  const quoted = row && [0, 1, 2].every((turn) =>
    cellOf(seen.blue[turn], row.oddsBlue[turn], turn, BLUE) && cellOf(seen.red[turn], row.oddsRed[turn], turn, RED));
  // The cards: one for each turn gone by, and none of the fourth — it is not turned over until the result (contract §7).
  const dealt = seen && seen.blue.slice(0, seen.turn + 1).every((c) => c.card !== null) && seen.red.slice(0, seen.turn + 1).every((c) => c.card !== null)
    && seen.blue[3].card === null && seen.red[3].card === null;
  step('the tile opens the scene on the round the database has: its number, its hash, its quotes, the cards turned over',
    opened && seen && row && row.status === 1 && seen.sha === row.md5 && quoted && dealt,
    { sid: seen?.sid, turn: seen?.turn, sha: seen?.sha?.slice(0, 16), md5: row?.md5?.slice(0, 16), quoted, dealt, blue: seen?.blue, red: seen?.red });

  // 2b. The guests: the table's own people (V942, contract §8.4). They are shown, never paid — so what they put on the cells is the
  // client's totalBet and nothing in the ledger; this reads what a player reads, before any bet of this player's is on the felt.
  const crowded = await until(async () => {
    const t = await ev(() => window.__lt.table()).catch(() => null);
    if (!t) return null;
    const people = Number(t.users);
    const money = [...t.blue, ...t.red].filter((c) => c && c.total > 0 && c.totalText);
    const said = t.chat.filter((line) => line.name && line.text && line.name !== t.me);
    return people > 0 && money.length > 0 && said.length > 0 ? { people, money, said, mine: t.blue.concat(t.red).some((c) => c && c.bet > 0) } : null;
  }, 150_000, 1_000);
  await shot('guests');
  const guestsOnScreen = await ev(() => window.__lt.table()).catch(() => null);
  step('the table is not empty: its people counted on screen, the guests\' money on the cells, and their chat in their own names',
    crowded && crowded.people > 0 && crowded.money.length > 0 && crowded.said.length > 0 && crowded.mine === false,
    {
      people: crowded?.people, cells: crowded?.money.map((c) => ({ eid: c.eid, total: c.total, text: c.totalText })),
      chat: crowded?.said.slice(-6), me: guestsOnScreen?.me, lines: guestsOnScreen?.chat.length,
    });

  // 3. One bet on the turn running, on a cell that takes them.
  const chip = await ev((index) => window.__lt.chip(index), CHIP);
  const before = purse(who);
  const placed = await until(async () => {
    const t = await ev(() => window.__lt.table());
    if (!t || !t.betting || t.turn < 0 || t.turn > 2) return null;
    const side = t.blue[t.turn].eid > 0 ? BLUE : (t.red[t.turn].eid > 0 ? RED : 0);
    if (!side) return null;
    const cell = side === BLUE ? t.blue[t.turn] : t.red[t.turn];
    // 🔴 Never a second tap on a round this player already holds a bet in: a tap whose row was slow to read would be paid for twice.
    const already = bets(round(t.sid).id, who);
    if (already.length > 0) {
      const held = already[0];
      return {
        sid: t.sid, turn: held.turn, side: held.side, cell: held.side === BLUE ? t.blue[held.turn] : t.red[held.turn],
        tapped: 'already', taken: already, escrow: escrowOf(round(t.sid).id),
      };
    }
    const tapped = await ev(([s, turn]) => window.__lt.tap(s, turn), [side, t.turn]);
    const taken = await until(() => {
      const mine = bets(round(t.sid).id, who);
      return mine.length > 0 ? mine : null;
    }, 8_000, 250);
    // 🔴 The escrow READ HERE, with the row just taken: the round it belongs to may be settled by the time the step below
    // judges it (a bet on the last turn is paid seconds later), and a paid round's escrow is empty - as step 5 demands of it.
    return taken ? { sid: t.sid, turn: t.turn, side, cell, tapped, taken, escrow: escrowOf(round(t.sid).id) } : null;
  }, 120_000, 500);
  await shot('bet');
  const betRow = placed && round(placed.sid);
  const mine = placed && placed.taken[0];
  // The purse on screen follows the ledger (the client asks for it again, isCanGetREFRESH_MONEY, LTC:803-809).
  const paid = placed && await until(async () => {
    const t = await ev(() => window.__lt.table());
    return t && t.gold === before - STAKE && purse(who) === before - STAKE ? t.gold : null;
  }, 30_000, 500);
  step('a bet on the cell the turn opened: one row at the quote on screen, the escrow holds it, the purse on screen is the ledger\'s',
    placed && placed.taken.length === 1 && mine.turn === placed.turn && mine.side === placed.side && mine.amount === STAKE
    && Math.round(placed.cell.odd * 100) === mine.odds && chip === STAKE
    && placed.escrow === STAKE && paid === before - STAKE,
    { chip, bet: mine, cell: placed?.cell, escrow: placed?.escrow, purse: purse(who), was: before });

  // 4. The result: the last card of each side, the scores, the side that won — and the string behind the hash.
  const ended = await until(async () => {
    const t = await ev(() => window.__lt.table()).catch(() => null);
    return t && t.result && t.sid === placed.sid && t.blue[3].card !== null && t.red[3].card !== null ? t : null;
  }, 120_000, 500);
  await shot('result');
  const settled = await until(() => { const r = round(placed.sid); return r.status === SETTLED ? r : null; }, 60_000, 500);
  const shown = ended && settled && [0, 1, 2, 3].every((turn) => ended.blue[turn].card === settled.blue[turn] && ended.red[turn].card === settled.red[turn]);
  // What the client was given once the round was over: '#<counter>{blue|red}<key>', whose SHA-256 is the hash it was shown at the open.
  const revealed = ended && ended.sha;
  const hashed = revealed ? crypto.createHash('sha256').update(revealed, 'utf8').digest('hex') : null;
  const named = Boolean(revealed) && revealed.startsWith(`#${placed.sid}{`) && hashed === betRow.md5;
  const scores = ended && settled && { blue: sum(settled.blue), red: sum(settled.red) };
  const onScreen = ended && { blue: Number(ended.blue[3].score), red: Number(ended.red[3].score) };
  step('the result: the four cards of each side and the two scores on screen are the round\'s, and the string revealed is behind the hash',
    shown && named && scores.blue === onScreen.blue && scores.red === onScreen.red
    && settled.result === (scores.blue > scores.red ? BLUE : scores.blue < scores.red ? RED : DRAW),
    { result: settled?.result, source: settled?.source, scores, onScreen, revealed: revealed?.slice(0, 24), hashed: hashed?.slice(0, 16), shown, named });

  // 5. The settlement, by the paytable on the quote the bet was taken at.
  const owed = returnOf(mine, settled.result);
  const held = position(settled.id, who);
  const back = await until(async () => {
    const t = await ev(() => window.__lt.table());
    return t && t.gold === before - STAKE + owed && purse(who) === before - STAKE + owed ? t.gold : null;
  }, 60_000, 500);
  await shot('settled');
  step('settled: the position\'s return is the paytable\'s and the purse on screen is the ledger\'s',
    held && held.stake === STAKE && held.returned === owed && back === before - STAKE + owed && escrowOf(settled.id) === 0,
    { bet: mine, result: settled.result, owed, held, purse: purse(who), was: before, gold: back });

  // 6. Out to the lobby and in again: the road holds the round just settled.
  const freed = await until(async () => { const t = await ev(() => window.__lt.table()).catch(() => null); return t && !t.hasBet && !t.result ? t : null; }, 60_000, 500);
  await ev(() => window.__lt.leave());
  const lobbyAgain = await until(() => ev(() => Boolean(window.__lt.lobby())).catch(() => false), 60_000);
  await shot('lobby-again');
  const again = await ev((tile) => { const l = window.__lt.lobby(); l.onClickIConGame(null, tile); return true; }, TILE);
  // The round after the one played, taking bets: the scene may open in the ten seconds of a result or the five of a wait, so this
  // waits for the next open rather than reading whatever phase the walk back in landed in.
  const back2 = await until(async () => {
    const t = await ev(() => window.__lt.table()).catch(() => null);
    if (!t || t.sid <= placed.sid || t.history.length === 0 || !t.betting) return null;
    const open = round(t.sid);
    return open && open.status === 1 ? { ...t, row: open } : null;
  }, 240_000, 500);
  await shot('walked-in-again');
  // The road's rows carry each card's score, newest last: the round just settled is one of them.
  const road = back2 && back2.history.find((line) =>
    line.side === settled.result && JSON.stringify(line.blue) === JSON.stringify(settled.blue.map(scoreOf)) && JSON.stringify(line.red) === JSON.stringify(settled.red.map(scoreOf)));
  step('out to the lobby and in again: the scene opens on the round after, with the one just settled on its road',
    Boolean(freed) && lobbyAgain && again && back2 && road,
    { left: Boolean(lobbyAgain), sid: back2?.sid, was: placed.sid, betting: back2?.betting, rows: back2?.history.length, road });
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
for (const [name, seen] of [['no uncaught error', rec.errors.filter((e) => !KNOWN.test(e))], ['no request to another origin', rec.foreign], ['no HTTP 5xx', rec.httpErrors]]) {
  console.log(`${seen.length === 0 ? 'PASS' : 'FAIL'} ${name}${seen.length === 0 ? '' : ` — ${JSON.stringify(seen.slice(0, 5))}`}`);
  ok = ok && seen.length === 0;
}
const { page: _page, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-longtu-flow.json`), JSON.stringify({ portal: cfg.portal, ok, ...kept }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-longtu-flow`);
process.exit(ok ? 0 : 1);
