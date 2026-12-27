#!/usr/bin/env node
// Cò Quay Nga (611, the client's vgmn_98 and its scene RussianRoulette, whose body is T666/RRController;
// docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md) through a gen B portal's own client, on the site e2e/genb-local.mjs makes (phase
// russianroulette-flow), in a phone's Chromium, driven through the client's own components — the lead's word of 2026-12-27, after the
// round without a browser (genb-russianroulette-wire.mjs) passed on both portals:
//   1. 611's switch opened on this run's database; logged in through the login popup (the captcha's answer read from the test database)
//   2. the lobby's tile vgmn_98 opens the scene: the countdown's lengths, all eight gates, the SHA-256 box holding
//      the hash the database holds, the player's gold and the pool as the server tells them
//   3. a round taken whole: two gates tapped where the player would tap them — a colour and a chamber, each by the table's own hit test —,
//      the stake off the ledger and on the gates' labels, the shooting show watched to its end, the result read off the client itself
//      (who fired first, who was left standing, which chamber) against the round's row, the win by the paytable, the SHA-256 box now
//      holding the round's string
//   4. the balance on screen against the ledger, to the coin, in the client's own wording
//   5. out to the lobby and back in: the scene again on the round running then
//   6. the bet history inside the game (the menu's button): the round's row — its number, stake, profit, WIN or LOSE, the chamber and
//      the gunman left standing
//   7. the rules page (the menu's "Luật chơi"): the client asks under its own key, the api serves the very image this repository holds
//      (its name carries the bytes' sha256) and the popup draws it whole and unscaled
// Two pictures are kept: the table while the bets stand, and the result. Every step demands no uncaught error (the client's own throws,
// through cc._throw, among them), no request to another origin, no HTTP 5xx.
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
  console.error('genb-russianroulette-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=russianroulette-flow)');
  process.exit(2);
}
const siteHost = new URL(cfg.base).host;
const siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
const GAME = 611;
const TILE = 'vgmn_98';
const MAIN = 1; // ledger.account_kind: a player's main purse
const GREEN = 10;
const RED = 11;
const CHAMBER = 3; // the chamber gate tapped beside the colour one
const SEED = 50_000_000;
const COLOUR_PERCENT = 200;
const CHAMBER_PERCENT = 600;
const SETTLED = 3;
// How long the client plays the show out, by chamber (RoundSchedule.ShowMilliseconds; T661/RRConfig.ts:27): the picture of the result is
// taken near its end, when the gunman is down and the win stands.
const SHOW_MS = [28_000, 32_000, 36_000, 40_000, 44_500, 48_500];
// The rules image the api embeds (tools/faq-images/russianroulette.json), and the name it is served under: <image>-<sha8 of its bytes>.png
// (SimmsJsonFaq). Read here from the repository, so the flow proves the client was handed these very bytes.
const RULES_PNG = fs.readFileSync(new URL('../backend/src/Platform.Api/Dialects/SimmsJson/Faq/russianroulette-rules-landscape.png', import.meta.url));
const RULES_IMAGE = `russianroulette-rules-landscape-${crypto.createHash('sha256').update(RULES_PNG).digest('hex').slice(0, 8)}.png`;
// What the game's own popup shows it in (_frompack/RRPopupFAQRemote.prefab): a content node 1130x510, the sprite in RAW size (2).
const RULES_SIZE = { width: 1120, height: 510, sizeMode: 2 };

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
    ui() { const c = this.cls('RRController'); const i = c && c.instance; return i && i.isValid && i.gui && i.gui.ctrl ? i.gui : null; },
    data() { const u = this.ui(); return u ? u.ctrl.gameData : null; },
    // The sum as the game itself would write it on a label (GameData.formatMoneyNumber): the e2e compares labels with this, never with
    // a format of its own.
    money(amount) { const d = this.data(); return d ? d.formatMoneyNumber(amount) : null; },
    // The table as the player sees it: the model the client keeps, and the labels actually on screen.
    table() {
      const u = this.ui();
      const d = u && u.ctrl.gameData;
      if (!d) return null;
      const gates = this.all('RRBetItem').filter((b) => b.isValid).map((b) => ({
        eid: b.betId,
        mine: b.lsBetMoneyMine[b.betId],
        mineLabel: b.moneyInfo && b.moneyInfo.lbMoneyOfMine ? b.moneyInfo.lbMoneyOfMine.string : null,
        tableLabel: b.moneyInfo && b.moneyInfo.lbMoneyOfOther ? b.moneyInfo.lbMoneyOfOther.string : null,
      }));
      return {
        sid: d.sessionId,
        state: d.gameState,
        allow: d.allowPlaceBet,
        ended: d.isEndGame,
        md5: d.md5,
        shown: u.md5 ? u.md5.contentValue : null,
        showingHash: u.md5 ? u.md5.isShowingMd5 : null,
        timeForBet: d.timeForBet,
        timeForDeny: d.timeForDeny,
        pool: d.totalJackpotValue,
        players: u.lbTotalPlayer ? u.lbTotalPlayer.string : null,
        chip: u.chipSelector ? u.chipSelector.CurrentBetValue : null,
        gold: this.gold(),
        moneyLabel: u.playerView && u.playerView.lbMoney ? u.playerView.lbMoney.string : null,
        winLabel: u.playerView && u.playerView.lbWinMoney ? u.playerView.lbWinMoney.string : null,
        starter: d.starterIndex,
        winner: d.winnerIndex,
        bullet: d.bulletIndex,
        resultText: d.md5Result,
        won: d.winMoneyAmount,
        jackpotWon: d.winMoneyJackpot,
        isJackpot: d.isJackpot,
        reels: d.jackpotReelResults ? Array.from(d.jackpotReelResults) : null,
        road: Array.isArray(d.historyResult) ? d.historyResult.length : null,
        gates: gates.sort((a, b) => a.eid - b.eid),
      };
    },
    // A tap on a gate where the player would tap it: the point is the middle of the gate's own polygon, the table's hit test says which
    // gate that point is in, and the touch then runs the client's own path (GbTableGameEntriesBet._touchStart / _touchEnd).
    tap(eid) {
      const entries = this.live('RREntriesBet');
      if (!entries) return { hit: null, pressed: false, why: 'no entries component' };
      const item = entries.listBetBoxes.find((b) => b.betId === eid);
      if (!item || !item.polygonCollider) return { hit: null, pressed: false, why: 'no gate ' + eid };
      const points = item.polygonCollider.points.map((p) => entries.node.convertToNodeSpaceAR(item.node.convertToWorldSpaceAR(cc.v2(p))));
      const middle = points.reduce((sum, p) => cc.v2(sum.x + p.x / points.length, sum.y + p.y / points.length), cc.v2(0, 0));
      const found = entries._getBetBoxByTouchLocation(middle);
      if (!found || found.betId !== eid) return { hit: found ? found.betId : null, pressed: false, why: 'the middle of the gate is not in it' };
      entries._touchStart(found);
      entries._touchEnd(found);
      return { hit: found.betId, pressed: true };
    },
    openTile(tile) { const l = this.lobby(); if (!l) return false; l.onClickIConGame(null, tile); return true; },
    // The win over the player's seat is written by RRPlayerView.showWin when the chips have flown (EVENT_PAYOUT_FOR_TOP_PLAYERS,
    // RRChipCoodinator:263) and wiped 2.5 s later by the same action, so the page watches for it itself.
    watchWin() {
      if (window.__rrWatching) return false;
      window.__rrWatching = true;
      window.__rrWinSeen = '';
      // Read in the page itself, ten times a second: the label stands for 2.5 s (RRConfig.TIME_SHOW_WIN_PLAYER) and a reader outside
      // the page can pass over it.
      window.__rrWinWatch = setInterval(() => {
        try {
          const u = window.__rr.ui();
          const said = u && u.playerView && u.playerView.lbWinMoney ? u.playerView.lbWinMoney.string : '';
          if (said) window.__rrWinSeen = said;
        } catch (e) { /* the scene is closing */ }
      }, 100);
      return true;
    },
    winSeen() { return window.__rrWinSeen ?? ''; },
    // The prefix the client puts on a localized sprite's frame name, by its own rule (LocalizeSpriteData.GetPrefixByID): "VN_" here.
    spritePrefix() {
      const c = this.cls('LocalizeSpriteData');
      const g = this.manager('GamePlayManager');
      return c && g ? c.GetPrefixByID(g.language) : null;
    },
    openMenu() { return this.pressHandler('onClickedShowMenuBtn'); },
    openHistory() { return this.pressHandler('onClickedBetHistoryBtn'); },
    openRules() { return this.pressHandler('onClickedFAQBtn'); },
    closePopup(name) { const p = this.live(name); if (!p || typeof p.onCloseClicked !== 'function') return false; p.onCloseClicked(); return true; },
    // The rules popup as the player sees it (RRPopupFAQRemote over T616/PopupFAQRemote): the key it asked under, the names it was given,
    // and the picture actually on the sprite.
    rules() {
      const p = this.live('RRPopupFAQRemote');
      if (!p || !p.node || !p.node.activeInHierarchy) return null;
      const frame = p.contentImage ? p.contentImage.spriteFrame : null;
      const texture = frame && typeof frame.getTexture === 'function' ? frame.getTexture() : null;
      return {
        id: p.id,
        urls: p.config ? Array.from(p.config.URLs) : null,
        shown: p.contentNode ? p.contentNode.active : null,
        failed: p.nodeLoadingFail ? p.nodeLoadingFail.active : null,
        loading: p.nodeLoading ? p.nodeLoading.active : null,
        // This prefab binds no node of page numbers, so the popup never shows any; the arrows are its own and must stay down on one page.
        pages: p.nodePages ? p.nodePages.active : null,
        arrows: [p.arrowLeft ? p.arrowLeft.active : null, p.arrowRight ? p.arrowRight.active : null],
        sizeMode: p.contentImage ? p.contentImage.sizeMode : null,
        width: texture ? texture.width : null,
        height: texture ? texture.height : null,
        nodeWidth: p.contentImage && p.contentImage.node ? Math.round(p.contentImage.node.width) : null,
        nodeHeight: p.contentImage && p.contentImage.node ? Math.round(p.contentImage.node.height) : null,
      };
    },
    leave() {
      if (this.pressHandler('onClickBackToLobbyBtn')) return 'straight';
      this.openMenu();
      return this.pressHandler('onClickBackToLobbyBtn') ? 'through the menu' : false;
    },
    // The rows of the in-game bet history, as the popup draws them.
    historyRows() {
      return this.all('RRBetHistoryItem').filter((r) => r.isValid && r.node.activeInHierarchy && r.lbRoundId.string).map((r) => ({
        round: r.lbRoundId.string,
        bet: r.lbBet.string,
        profit: r.lbProfit.node.active ? r.lbProfit.string : null,
        lost: r.lbProfitLose.node.active ? r.lbProfitLose.string : null,
        status: r.sprStatus.spriteFrame ? r.sprStatus.spriteFrame.name : null,
        winner: r.sprWinner.spriteFrame ? r.sprWinner.spriteFrame.name : null,
        bullet: r.lbBulletIndex.string,
        date: r.lbDate.string,
        time: r.lbTime.string,
      }));
    },
  };
  window.__rr = h;
  const hook = () => {
    if (!window.cc || typeof cc._throw !== 'function') { setTimeout(hook, 50); return; }
    const thrown = cc._throw;
    cc._throw = function rrThrown(error) {
      try { window.__rrThrown(String((error && error.stack) || error).split('\n').slice(0, 4).join(' | ')); } catch (e) { /* closing */ }
      return thrown.apply(this, arguments);
    };
  };
  hook();
}

class StepFailed extends Error {}
// Two defects of the client the flow does not hold the server to, neither of them on the money path:
//  - onUpdateJackPotMini: the lobby's jackpot frame read unguarded (patched in the client's source, T588/JackpotsNode.ts:88);
//  - _updateColorTransition on a cc.Button whose node is gone: measured at the scene's close, right after the menu's exit button runs
//    its own fade (RRMainMenu.hideNodeMainMenuPanel) while backToLobby loads the lobby — the engine's setter then throws. A player
//    tapping exit from the menu walks the same path; the Đào Vàng lane met the same shape (e2e/genb-daovang-flow.mjs) and it waits for
//    a client patch.
const KNOWN = /onUpdateJackPotMini|_updateColorTransition/;
const rec = { startedAt: Date.now(), steps: [], errors: [], foreign: [], httpErrors: [], frames: [], page: null };
function step(name, ok, detail) {
  rec.steps.push({ name, ok: Boolean(ok), atMs: Date.now() - rec.startedAt, detail: detail ?? null });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
  if (!ok) throw new StepFailed(name);
}
const shot = (name) => rec.page.screenshot({ path: path.join(cfg.artifacts, `russianroulette-${cfg.portal}-${name}.png`) });
const ev = (fn, arg) => rec.page.evaluate(fn, arg);

const playerId = () => query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const purse = (who) => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${who} AND kind = ${MAIN}`));
const pool = () => Number(query(`SELECT amount FROM game.jackpot_pool WHERE game_id = ${GAME}`));
const roundOf = (sid) => {
  const row = query(`SELECT coalesce(id::text, '') || '|' || coalesce(status::text, '') || '|' || coalesce(starter::text, '') || '|' || coalesce(winner::text, '')
      || '|' || coalesce(chamber::text, '') || '|' || coalesce(result_source::text, '') || '|' || md5 || '|' || result_key
    FROM game.russianroulette_round WHERE game_id = ${GAME} AND counter = ${sid}`);
  if (!row) return null;
  const [id, status, starter, winner, chamber, source, md5, key] = row.split('|');
  return { id: Number(id), status: Number(status), starter: Number(starter), winner: Number(winner), chamber: Number(chamber), source: Number(source), md5, key };
};
const percentOf = (eid) => (eid === GREEN || eid === RED ? COLOUR_PERCENT : CHAMBER_PERCENT);
const returnOf = (chip, eid, round) => (eid === round.winner || eid === round.chamber ? (chip * percentOf(eid)) / 100 : 0);
const resultTextOf = (sid, round) => `#${sid}:___[${round.winner === RED ? 'RED' : 'GREEN'} - Viên đạn ${round.chamber}]___[${round.key}]`;
// The date and the clock the history cell draws, from the row the database holds: the cell turns created_time's "yyyy-MM-dd HH:mm:ss" of
// the business zone into dd-MM-yyyy and HH:mm:ss (BHI:51-60).
const whenOf = (roundId, who) => query(
  `SELECT to_char(first_bet_at AT TIME ZONE 'Asia/Ho_Chi_Minh', 'DD-MM-YYYY|HH24:MI:SS')
     FROM game.russianroulette_round_player WHERE round_id = ${roundId} AND player_id = ${who}`).split('|');

async function main(browser) {
  worker(['game-switch', String(GAME), 'open', '--by', 'e2e-russianroulette', '--note', 'genb-russianroulette-flow']);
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
  // Every image of the remote FAQ the client asked the api for.
  const faq = [];
  context.on('response', (response) => {
    const url = new URL(response.url());
    if (url.pathname.startsWith('/faq/')) faq.push({ path: url.pathname, status: response.status() });
  });
  const login = { sent: null, got: null };
  context.on('response', async (response) => {
    if (new URL(response.url()).pathname !== '/api/user/login') return;
    const body = await response.json().catch(() => null);
    login.sent = Object.keys(JSON.parse(response.request().postData() ?? '{}'));
    login.got = { http: response.status(), status: body?.status, code: body?.code, message: body?.message };
  });
  const noted = (text) => rec.errors.push(`[${Date.now() - rec.startedAt} ms] ${text}`);
  context.on('weberror', (e) => noted(String(e.error().stack ?? e.error()).split('\n').slice(0, 4).join(' | ').slice(0, 500)));
  await context.exposeBinding('__rrThrown', (_, text) => noted(text));
  await context.addInitScript(installHelpers);
  // The game's own frames, to show what the server sent at each step.
  page.on('websocket', (ws) => ws.on('framereceived', (f) => {
    if (typeof f.payload !== 'string') return;
    try {
      const frame = JSON.parse(f.payload);
      const body = Array.isArray(frame) ? frame.find((part, i) => i > 0 && part && typeof part === 'object' && !Array.isArray(part)) : null;
      if (body && [8000, 8002, 8005, 8006, 8007, 1].includes(body.cmd)) {
        rec.frames.push({ atMs: Date.now() - rec.startedAt, cmd: body.cmd, sid: body.sid, gS: body.gS, mgs: body.mgs, rs: body.rs, wm: body.p?.wm });
      }
    } catch { /* not JSON: no frame of this game */ }
  }));

  // 1. Logged in.
  await page.goto(cfg.base);
  let lastPress = 0;
  const token = await until(async () => {
    const s = await ev(() => (window.__rr && window.__rr.login() ? window.__rr.manager('CaptchaManager')?.getToken() : null)).catch(() => null);
    if (s) return s;
    if (Date.now() - lastPress > 5_000 && await ev(() => window.__rr.pressHandler('onClickDangNhap')).catch(() => false)) lastPress = Date.now();
    return null;
  }, 150_000);
  step('the login popup with a captcha', token);
  let inLobby = false;
  for (let press = 0; press < 3 && !inLobby; press++) {
    await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
    login.got = null;
    const latest = await ev(() => window.__rr.manager('CaptchaManager').getToken());
    await ev(([u, p, c]) => window.__rr.logIn(u, p, c), [cfg.username, cfg.password, answerOf(latest)]);
    await until(() => Promise.resolve(login.got), 30_000);
    if (login.got?.status === 'OK') inLobby = await until(() => ev(() => Boolean(window.__rr.manager('GamePlayManager')?.token && window.__rr.lobby())).catch(() => false), 60_000);
  }
  step('logged in: the lobby', inLobby, login);
  const who = playerId();

  // 2. The tile opens the scene.
  const opened = await until(() => ev((tile) => window.__rr.openTile(tile), TILE).catch(() => false), 60_000, 500);
  const shown = await until(async () => {
    const t = await ev(() => window.__rr.table()).catch(() => null);
    return t && t.sid > 0 && t.gates.length === 8 ? t : null;
  }, 180_000);
  const first = shown && roundOf(shown.sid);
  const goldNow = purse(who);
  step('the tile vgmn_98 opens the scene: all eight gates, tFB 20 s and tFD 3 s, the SHA-256 box holding the hash of the round the database has, the gold and the pool the server told',
    opened && shown && shown.gates.map((g) => g.eid).join(',') === '1,2,3,4,5,6,10,11' && shown.timeForBet === 20 && shown.timeForDeny === 3
    && first && shown.md5 === first.md5 && shown.shown === first.md5 && shown.showingHash === true
    && shown.gold === goldNow && shown.pool === pool() && shown.pool >= SEED,
    shown && { sid: shown.sid, md5: shown.md5 === first?.md5, shown: shown.shown?.slice(0, 12), tFB: shown.timeForBet, tFD: shown.timeForDeny, gold: shown.gold, ledger: goldNow, pool: shown.pool, players: shown.players, chip: shown.chip });

  // 3. A round of its own, taken whole. The next 8005 gives the whole betting phase to tap in.
  const was = shown.sid;
  const fresh = await until(async () => {
    const t = await ev(() => window.__rr.table()).catch(() => null);
    return t && t.sid !== was && t.allow && !t.ended ? t : null;
  }, 120_000);
  const sid = fresh?.sid;
  const round = sid && roundOf(sid);
  step('a round of its own opens: its hash on screen is the one the database holds, the gates clean, bets allowed',
    fresh && round && fresh.md5 === round.md5 && fresh.shown === round.md5 && fresh.gates.every((g) => g.mine === 0),
    fresh && { sid, allow: fresh.allow, md5: fresh.md5 === round?.md5, status: round?.status });
  const chip = fresh.chip;
  await ev(() => window.__rr.watchWin());
  const before = purse(who);
  const taps = [];
  // The colour takes one chip, the chamber two: 2 chips back on a colour alone against 3 staked is a loss, 12 on the chamber a win -
  // the round can never come out even, which would be a "Draw" row of its own (SimmsJsonRest.TicketOf).
  const wanted = { [GREEN]: chip, [CHAMBER]: chip * 2 };
  for (const eid of [GREEN, CHAMBER, CHAMBER]) {
    taps.push({ eid, ...await ev((gate) => window.__rr.tap(gate), eid) });
    const standing = taps.filter((t) => t.eid === eid).length * chip;
    await until(async () => {
      const t = await ev(() => window.__rr.table()).catch(() => null);
      return t && t.gates.find((g) => g.eid === eid)?.mine === standing ? t : null;
    }, 15_000);
  }
  const bet = await ev(() => window.__rr.table());
  const staked = chip * 3;
  const afterBets = await until(() => Promise.resolve(purse(who) === before - staked ? purse(who) : null), 15_000);
  const labels = { [GREEN]: await ev((amount) => window.__rr.money(amount), wanted[GREEN]), [CHAMBER]: await ev((amount) => window.__rr.money(amount), wanted[CHAMBER]) };
  await shot('betting');
  step('a colour gate tapped once and a chamber gate twice, where the player taps them: the table\'s own hit test found each, both carry what they hold on their labels, the ledger is down by three chips',
    taps.every((t) => t.pressed && t.hit === t.eid) && bet.sid === sid
    && bet.gates.find((g) => g.eid === GREEN)?.mine === wanted[GREEN] && bet.gates.find((g) => g.eid === CHAMBER)?.mine === wanted[CHAMBER]
    && bet.gates.find((g) => g.eid === GREEN)?.mineLabel === labels[GREEN] && bet.gates.find((g) => g.eid === CHAMBER)?.mineLabel === labels[CHAMBER]
    && bet.gates.filter((g) => g.mine > 0).length === 2 && afterBets === before - staked,
    { chip, wanted, labels, taps, mine: bet.gates.filter((g) => g.mine > 0), ledger: purse(who), was: before });

  // The result, then the show watched to its end: the next round only opens once the client's animation has had its whole length.
  const paid = await until(async () => {
    const t = await ev(() => window.__rr.table()).catch(() => null);
    return t && t.ended && t.sid === sid && t.bullet > 0 ? t : null;
  }, 60_000);
  const settled = await until(() => Promise.resolve(roundOf(sid)?.status === SETTLED ? roundOf(sid) : null), 30_000);
  const back = settled ? returnOf(wanted[GREEN], GREEN, settled) + returnOf(wanted[CHAMBER], CHAMBER, settled) : null;
  let winLabel = paid?.winLabel || '';
  const paidAt = Date.now();
  const picture = settled ? SHOW_MS[settled.chamber - 1] - 5_000 : 20_000;
  let taken = false;
  const nextRound = await until(async () => {
    const t = await ev(() => window.__rr.table()).catch(() => null);
    if (t && t.winLabel) winLabel = t.winLabel;
    if (t && !taken && Date.now() - paidAt > picture) { taken = true; await shot('result'); }
    return t && t.sid !== sid && t.allow ? t : null;
  }, 90_000, 500);
  const rec_taken = taken;
  if (!rec_taken) await shot('result');
  // What the view wrote at the payout itself, which the polling above can pass over: the seat's win is wiped a couple of seconds on.
  winLabel = (await ev(() => window.__rr.winSeen()).catch(() => '')) || winLabel;
  step('the shooting show runs whole and the result is the round\'s: who fired first, who was left standing and the live chamber as the client holds them, the string in the SHA-256 box, the win by the paytable, and the next round only after the show',
    paid && settled && paid.starter === settled.starter && paid.winner === settled.winner && paid.bullet === settled.chamber
    && paid.resultText === resultTextOf(sid, settled) && paid.won === back && paid.isJackpot === false
    && Array.isArray(paid.reels) && paid.reels.length === 3 && Boolean(nextRound)
    && (back > 0 ? winLabel === `+${await ev((amount) => window.__rr.money(amount), back)}` : winLabel === ''),
    { client: { starter: paid?.starter, winner: paid?.winner, bullet: paid?.bullet, won: paid?.won, reels: paid?.reels }, row: settled, expected: back, winLabel, shownText: paid?.resultText === resultTextOf(sid, settled) });

  // 4. The balance on screen against the ledger.
  const ledger = purse(who);
  const onScreen = await until(async () => {
    const t = await ev(() => window.__rr.table()).catch(() => null);
    return t && t.gold === ledger && t.moneyLabel === await ev((amount) => window.__rr.money(amount), ledger) ? t : null;
  }, 30_000);
  step('the balance on screen is the ledger\'s, to the coin, in the client\'s own wording',
    onScreen && ledger === before - staked + back && pool() > SEED,
    { label: onScreen?.moneyLabel, gold: onScreen?.gold, ledger, expected: before - staked + back, pool: pool() });

  // 5. Out to the lobby and in again.
  const left = await until(() => ev(() => window.__rr.leave()).catch(() => false), 20_000, 1_000);
  const lobbyAgain = await until(() => ev(() => Boolean(window.__rr.lobby())).catch(() => false), 90_000);
  const back2 = await until(() => ev((tile) => window.__rr.openTile(tile), TILE).catch(() => false), 60_000, 500);
  // The round the scene comes back on is whichever is taking bets then: wait for that one, and hold what was last seen for the report.
  let seen = null;
  const again = await until(async () => {
    const t = await ev(() => window.__rr.table()).catch(() => null);
    if (!t || t.sid <= 0 || t.gates.length !== 8 || !t.allow) return null;
    const row = roundOf(t.sid);
    seen = { sid: t.sid, md5: t.md5, shown: t.shown, row: row && row.md5, state: t.state, allow: t.allow, gates: t.gates.filter((g) => g.mine > 0) };
    return row && t.md5 === row.md5 && t.shown === row.md5 ? t : null;
  }, 180_000);
  step('out to the lobby and in again: the scene on the round taking bets then, its own hash on screen and in the SHA-256 box, the gold still the ledger\'s',
    lobbyAgain && back2 && again && again.sid >= sid && again.gold === purse(who),
    { left, lobbyAgain, backIn: back2, sid: again?.sid, played: sid, gold: again?.gold, ledger: purse(who), seen });

  // 6. The bet history inside the game.
  await ev(() => window.__rr.openMenu());
  await until(() => ev(() => window.__rr.openHistory()).catch(() => false), 20_000);
  const rows = await until(async () => {
    const list = await ev(() => window.__rr.historyRows()).catch(() => []);
    return list.length > 0 ? list : null;
  }, 60_000);
  const mine = rows?.find((r) => r.round === `#${sid}`);
  const stakeLabel = await ev((amount) => window.__rr.money(amount), staked);
  const profitLabel = await ev((amount) => window.__rr.money(amount), back - staked);
  const [day, clock] = whenOf(settled.id, who);
  // The two sprites are localized: LocalizeSprite names a frame "VN_WIN", "VN_GREEN" by the client's own prefix (BHI:71-107).
  const lang = await ev(() => window.__rr.spritePrefix());
  step('the bet history in the game: the round\'s row — its number, when the bet was placed, the stake, the profit, WIN or LOSE, the chamber and the gunman left standing',
    mine && mine.bet === stakeLabel && mine.bullet === ['1st', '2nd', '3rd', '4th', '5th', '6th'][settled.chamber - 1]
    && mine.winner === `${lang}${settled.winner === GREEN ? 'GREEN' : 'RED'}` && mine.date === day && mine.time === clock
    && (back > staked
      ? mine.status === `${lang}WIN` && mine.profit === `+${profitLabel}`
      : mine.status === `${lang}LOSE` && mine.lost === profitLabel),
    { rows: rows?.length ?? 0, mine, expected: { bet: stakeLabel, profit: profitLabel, chamber: settled.chamber, winner: settled.winner, date: day, time: clock, prefix: lang } });

  // 7. The rules page the api draws (tools/faq-images/russianroulette.json): the menu's "Luật chơi".
  await ev(() => window.__rr.closePopup('RRPopupBetHistory'));
  await page.waitForTimeout(700);
  await ev(() => window.__rr.openMenu());
  const askedRules = await until(() => ev(() => window.__rr.openRules()).catch(() => false), 20_000);
  const seenRules = await until(async () => {
    const r = await ev(() => window.__rr.rules()).catch(() => null);
    return r && r.shown && r.width ? r : null;
  }, 30_000);
  await page.waitForTimeout(500);
  await shot('rules');
  const served = faq.filter((r) => r.path === `/faq/${RULES_IMAGE}`);
  step('the rules page: the client asks under its own key RussianRoulette, the api serves the image this repository holds — its name carries the sha256 of its bytes — and the popup draws it whole, unscaled, on one page',
    askedRules && seenRules && seenRules.id === 'RussianRoulette' && seenRules.urls?.length === 1 && seenRules.urls[0] === RULES_IMAGE
    && seenRules.failed === false && seenRules.loading === false && seenRules.pages === null
    && seenRules.arrows?.every((shown) => shown === false)
    && seenRules.sizeMode === RULES_SIZE.sizeMode
    && seenRules.width === RULES_SIZE.width && seenRules.height === RULES_SIZE.height
    && seenRules.nodeWidth === RULES_SIZE.width && seenRules.nodeHeight === RULES_SIZE.height
    && served.length > 0 && served.every((r) => r.status === 200) && faq.every((r) => r.status === 200),
    { askedRules, rules: seenRules, image: RULES_IMAGE, served: faq });
  await ev(() => window.__rr.closePopup('RRPopupFAQRemote'));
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
// 611's switch as it came in: closed, read back.
try {
  worker(['game-switch', String(GAME), 'close', '--by', 'e2e-russianroulette', '--note', 'genb-russianroulette-flow over']);
  const closed = query(`SELECT open FROM game.game_switch WHERE game_id = ${GAME}`) === 'f';
  console.log(`${closed ? 'PASS' : 'FAIL'} 611's switch closed again`);
  ok = ok && closed;
} catch (error) {
  ok = false;
  console.log(`FAIL 611's switch not closed again: ${String(error?.message ?? error).slice(0, 400)}`);
}
for (const [name, seen] of [['no uncaught error', rec.errors.filter((e) => !KNOWN.test(e))], ['no request to another origin', rec.foreign], ['no HTTP 5xx', rec.httpErrors]]) {
  console.log(`${seen.length === 0 ? 'PASS' : 'FAIL'} ${name}${seen.length === 0 ? '' : ` — ${JSON.stringify(seen.slice(0, 5))}`}`);
  ok = ok && seen.length === 0;
}
const { page: _page, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-russianroulette-flow.json`), JSON.stringify({ portal: cfg.portal, ok, ...kept }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-russianroulette-flow`);
process.exit(ok ? 0 : 1);
