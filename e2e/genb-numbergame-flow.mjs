#!/usr/bin/env node
// Number Game (the clients' gid 129874, the game 609 in the books; docs/cong/go88/HOP-DONG-NUMBER-GAME.md) through a gen B portal's
// client: the patched web build, on the site e2e/genb-local.mjs makes (phase numbergame-flow), in a phone's Chromium held landscape,
// driven through the client's own components (a button pressed by running its prefab clickEvents and emitting its click, as
// e2e/genb-tayduky-flow.mjs presses one). Every step reads what a PLAYER SEES — the labels' strings — and holds it against the books.
//   1. 609's switch opened on this run's database, and 2303's beside it (the worker's game-switch; Lô Đề Siêu Tốc shares this game's chat
//      plugin, step 12); logged in through the login popup (the captcha's answer read from the test database); the lobby's balance = the
//      ledger's
//   2. the lobby's tile vgnb_1002 (its row carries sceneName "NumberGame", so the lobby loads the scene and never the old web view —
//      LobbyGameLaunchHandler.ts:93-104): the bundle numbergame and its scene; POST /numbergame/user/authenticate answered with the six
//      tables, whose names the page's own chooser prints (NumberGameComboBoxItem.lbText): Turbo Game, Live Game, Supper Game 1, Supper
//      Game 2, Mini Game 1, Mini Game 2 — one wrong character and the client's getTableEnumIdByName (NGC:883-899) comes out undefined
//   3. the Turbo table on screen: its round's id label = the books' round, its countdown inside the window, its ball labels the balls
//      the books have published for it,
//      and segment 1's gate pair printed "Warrior" / "2nd" · "3nd" (Go88) or "3rd" (Hitclub — the two builds differ by that character
//      alone, contract §10)
//   4. an operator orders the round's three balls (game.number_game_result_override, as the admin's page will write it); the page is
//      shown the round it was bound to: a new id, three "?" again
//   5. the ball of segment 1 bet on through the page's own popup — the gate pressed, 10 K added, "Đặt cược" — and taken: the toast "Đặt
//      cược thành công!", the books' bet (its gate, its stake, its rate, the bet_desc the client wrote), the round's escrow holding the
//      stake, and the page's balance label = the ledger's balance
//   6. the bet's ticket on the page's own "Vé cược" board (1312 of numberGameChatPlugin, told to every page that listens): its money, its
//      table in brackets and its gate, read from the three labels of the prefab
//   7. segment 1 settled: the first ball label = the ball ordered, the books paid stake × rate ÷ 100, the balance label = the ledger
//   8. a bet in segment 2 that cannot win (a number that is none of the three balls), with the gate pair now printed "Next H/L" /
//      <the ball just out> · "L" (TNU:397-404): the books return nothing and the balance label = the ledger
//   9. the round settled: the three ball labels = the three balls ordered, and the page's two counters beside them (over/under,
//      odd/even) = what those balls make
//  10. the page's two popups: the bet history (POST /numbergame/bet) with the winning row read whole — table and gate, rate, stake,
//      "THẮNG" and +what it paid — and the losing row "THUA"; the round history (POST /numbergame/result) with "Turbo Game No. <id>"
//      and the three balls
//  11. a chat line said through the page's own box; the host kept it, and the page is shown it in the room's history when it listens
//      again (1305) — a line told while a page watches is dropped by this client, defect N7 of the contract. The chat box itself
//      has no tab header the player can press in this build (defect N10), so the step calls the page's own onClickChatTab and says so
//  12. Mini Game 1, a table of another board: on Go88 its own round on screen; on Hitclub what the page was told of it — that
//      client throws on every odds of the Mini and Supper tabs and leaves their boards blank (defect N11, excused by build)
//  12b. the guests (§6.1): their tickets on the page's own "Vé cược" board under names of the crowd, their lines told to the page,
//      and no line and no bet of theirs anywhere in the books
//  13. back in the lobby, the balance label = the ledger's
//  14. the player opens Lô Đề Siêu Tốc 2303 (the tile mn_1005) and says a line there: the same plugin, the same 1311, and that page
//      DOES print what it is told — proof the host's split by the page a login has open (ISharedChatPluginRoom) left Lô Đề's chat as it was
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
  console.error('genb-numbergame-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
// The build the site serves, as genb-local.mjs read it (build-info.json's commit, its table of sha256): LD1 is excused on it alone.
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';
// LD1 and JP1, the two defects of these builds that are not this game's: the same tables and the same narrow excuses as
// e2e/genb-tayduky-flow.mjs's (its header tells what each is). Kept in step with it; with the fixes built, both go.
const LOG_DEVICE_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['go88 6c6370ff743a35dac7c4a40afffb798a3c06b984', 'cab7c1177d72e13667e86792be807c147ff132b0dfe90cd9de70a218c4bc289e'],
]);
const LOBBY_JACKPOT_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['hitclub d92db989d23bd4e17460c962812fc1b98b264a9a', '241d60eefef3c916596352bd9ee6c8015ea740249a3d21aff90e5138962227e1'],
]);
// N11, this game's own, and HITCLUB'S ALONE (contract §8): that client's TableNumberGameUI declares l3rd / l3rdBtn, but the two
// subclasses in its bundle still write this.l3nd / this.l3ndBtn (TableMiniNumberGameUI:115-123, TableSupperNumberGameUI:83-85) — so
// loadData throws on every odds of the four Mini and Supper tabs and their boards never fill. Go88's build has l3nd throughout and
// never throws. Excused on the build and table reviewed alone, and only paired with the odds that caused it; with the patch built, it goes.
const MINI_SUPPER_LABEL_DEFECT = new Map([
  ['hitclub d92db989d23bd4e17460c962812fc1b98b264a9a', '241d60eefef3c916596352bd9ee6c8015ea740249a3d21aff90e5138962227e1'],
]);
const GAME = 609;
const LODE = 2303; // Lô Đề Siêu Tốc MD5: the game that declares 1311 of this chat plugin (step 12)
const TILE = 'vgnb_1002';
const LODE_TILE = 'mn_1005';
const TABLE = 1; // Turbo: three windows of 20 s, 15 s between rounds (NumberGameTable.All)
const MINI_TABLE = 5; // Mini Game 1, the second table this run looks at: 35 balls, a board of its own
const STAKE_K = 10; // what the popup's "+10" button adds, in thousands (PopupDanhNumberGame.onClickPlus10)
const STAKE = STAKE_K * 1_000;
// The three balls an operator orders for the round: ball 1 is the one bet on, and none of the three is LOSER.
const BALLS = [7, 40, 12];
const LOSER = 33;
// What the page's chooser prints for the six tables (NumberGameTable.ClientName; the client looks a tab up by this very string).
const TABLE_NAMES = ['Turbo Game', 'Live Game', 'Supper Game 1', 'Supper Game 2', 'Mini Game 1', 'Mini Game 2'];
// Segment 1's gate pair, printed by TNU:390-395. Go88's build says "3nd", Hitclub's "3rd" — the one character the two differ by
// (contract §10): a run that guessed would go green on the wrong client.
const THIRD_WORD = cfg.portal === 'hitclub' ? '3rd' : '3nd';
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

// ------------------------------------------------------------------------------------------------ the books
// psql on Windows ends every line with CR: left in, a row's last field would read "t\r" and never equal "t" (CLAUDE.md §4, the checks
// that have lied before).
function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.replace(/\r/g, '').trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
// A round's escrow: the account of kind 81 the round owns (V900; nothing until the first bet of the round is taken).
const escrow = (roundId) => Number(query(`SELECT coalesce(sum(balance), 0) FROM ledger.account WHERE kind = 81 AND owner_id = ${roundId}`));
// The table's newest round, as the books hold it.
function roundOf(tableId = TABLE) {
  const row = query(`SELECT id, counter, status FROM game.number_game_round WHERE game_id = ${GAME} AND table_id = ${tableId} ORDER BY id DESC LIMIT 1`);
  if (!row) return null;
  const [id, counter, status] = row.split('|').map(Number);
  return { id, counter, status };
}
// Its three windows, by segment: what each is and what ball it holds (a ball reaches the wire only at 3, settled — contract §3.4).
function segmentsOf(roundId) {
  return query(`SELECT segment, id, status, coalesce(ball::text, ''), steered FROM game.number_game_segment WHERE round_id = ${roundId} ORDER BY segment`)
    .split('\n').filter(Boolean).map((line) => {
      const [segment, id, status, ball, steered] = line.split('|');
      return { segment: Number(segment), id: Number(id), status: Number(status), ball: ball === '' ? null : Number(ball), steered: steered === 't' };
    });
}
// A bet of this player in the round, by the gate's index: what the books took, and what its window gave back.
function betOf(roundId, betKind, betIndex) {
  const row = query(`SELECT b.id, b.amount, b.rate, b.bet_desc, b.segment, b.settle_segment, p.returned
                       FROM game.number_game_bet AS b
                       JOIN game.number_game_round_player AS p ON p.segment_id = b.settle_segment_id AND p.player_id = b.player_id
                      WHERE b.round_id = ${roundId} AND b.player_id = ${playerId} AND b.bet_kind = ${betKind} AND b.bet_index = ${betIndex}`);
  if (!row) return null;
  const [id, amount, rate, desc, segment, settleSegment, returned] = row.split('|');
  return {
    id: Number(id), amount: Number(amount), rate: Number(rate), desc, segment: Number(segment),
    settleSegment: Number(settleSegment), returned: returned === '' ? null : Number(returned),
  };
}
// An operator's order of a round's balls (game.number_game_result_override): pending until the table's next round takes it.
// psql prints the row RETURNING gave and then the command tag ("INSERT 0 1"), so the id is the first line and nothing else.
const order = (balls, tableId = TABLE) => Number(query(
  `INSERT INTO game.number_game_result_override (game_id, table_id, balls, created_by, note)
   VALUES (${GAME}, ${tableId}, ARRAY[${balls.join(',')}]::smallint[], 'admin:e2e_numbergame', 'genb-numbergame-flow') RETURNING id`)
  .split('\n')[0]);
// The round that order was bound to, once a round took it (status 2).
function boundRound(orderId) {
  const row = query(`SELECT status, coalesce(applied_round_id::text, '') FROM game.number_game_result_override WHERE id = ${orderId}`);
  const [status, round] = row.split('|');
  return Number(status) === 2 && round !== '' ? Number(round) : null;
}
// The room's chat as the host kept it (the line the page said, under this player's name).
const chatKept = (game, text) => Number(query(
  `SELECT count(*) FROM game.live_chat WHERE game_id = ${game} AND kind = 1 AND player_id = ${playerId} AND text = '${text}'`));
// Lines of the room that are nobody's of this run: a guest's line is told and kept nowhere, so this stays 0 (contract §6.1).
const chatOfOthers = (game) => Number(query(
  `SELECT count(*) FROM game.live_chat WHERE game_id = ${game} AND player_id <> ${playerId}`));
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
// Money as the client prints it (StringUtil.formatMoneyNumberWithColom): whole coins with a comma between thousands.
const money = (coins) => coins.toLocaleString('en-US');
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
    text(label) { return label && label.isValid ? label.string : null; },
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
    // A lobby tile, pressed as e2e/genb-tayduky-flow.mjs presses one (a tile off screen opened as the lobby's banners open a game).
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
    // ---- Number Game: the scene's controller (T644/T645 NumberGameController.ts), never its getInstance() — that makes one when none is.
    ng() { return this.live('NumberGameController'); },
    // One table's board, read as the player sees it. Go88 calls the second Warrior label l3nd, Hitclub l3rd (contract §10).
    board(ui) {
      if (!ui || !ui.isValid) return null;
      const third = ui.l3nd !== undefined ? ui.l3nd : ui.l3rd;
      return {
        roundLabel: this.text(ui.soRutRaLb), countdown: this.text(ui.cooldownOnLb),
        balls: (ui.resultsLb || []).map((l) => this.text(l)),
        overUnder: this.text(ui.overUnder), oddEven: this.text(ui.leChan),
        gatePair: [this.text(ui.warriorHL), this.text(ui.h2nd), this.text(third)],
        gateRates: [this.text(ui.hRateLb), this.text(ui.lRateLb)], singleRate: this.text(ui.singleBallRateLb),
        shown: Boolean(ui.uiNode && ui.uiNode.active), cooldown: ui.cooldownTime,
        // What the page was last told of this table (BallDataNumberGame): never read for an assertion of the screen, only reported.
        told: ui.data && ui.data.round ? { round: ui.data.round.id, seg: ui.data.round.ball.seg, odds: ui.data.round.ball.odds.id, prev: ui.data.round.ball.odds.prev_number } : null,
      };
    },
    numberGame() {
      const t = this.ng();
      if (!t) return null;
      const chooser = this.cls('NumberGameComboBoxMain');
      const main = chooser && chooser.instance && chooser.instance.isValid ? chooser.instance : null;
      return {
        inGame: true, tab: Number(t.currentSelectTab), chosen: t.currComboBoxMainSelected,
        balance: this.text(t.balanceLb), session: Boolean(t.session_id), member: t.member_id,
        // The six tables as the page's own chooser prints them, and the label the chooser shows.
        tables: main ? main.listComboBoxItem.filter((i) => i.node.active).map((i) => this.text(i.lbText)) : null,
        chooserLabel: main ? this.text(main.labelText) : null,
        chooserOpen: Boolean(main && main.comboListNode && this.seen(main.comboListNode)),
        // 🔴 onItemClick and onClickComboBox both do NOTHING while the list is still running its open or close action
        // (NumberGameComboBoxMain.onClickComboBox:49, onItemClick:71): a pick sent too early is swallowed without a word.
        chooserBusy: Boolean(main && main.comboListNode && main.comboListNode.getNumberOfRunningActions() > 0),
        boards: (t.numberGameTables || []).map((ui) => this.board(ui)),
      };
    },
    // The table chooser: opened, then the table of that name picked (NumberGameComboBoxItem.onCLick → onItemClick; the controller's
    // update() then switches the tab, NGC:432-436).
    chooser() { return this.pressHandler('onClickComboBox'); },
    chooseTable(name) {
      const chooser = this.cls('NumberGameComboBoxMain');
      const main = chooser && chooser.instance;
      const item = main && main.listComboBoxItem.find((i) => i.node.active && i.lbText.string === name);
      if (!item) return 'no such table';
      return this.pressHandler('onCLick', undefined, item.node) ? 'pressed' : 'the table cannot be picked';
    },
    // ---- a bet: the gate pressed, the popup filled as a player fills it, "Đặt cược" pressed.
    betGate(gate) { return this.pressHandler('onClickBet', String(gate)) ? 'pressed' : 'no gate'; },
    betPopup() {
      const p = this.all('PopupDanhNumberGame').find((x) => x.isValid && this.seen(x.node));
      if (!p) return null;
      return {
        title: this.text(p.tittleLb), gate: this.text(p.betTypeLb), rate: this.text(p.betRateLb), prev: this.text(p.prevNumberLb),
        countdown: this.text(p.cooldownLb), pays: this.text(p.thanhToanLb), money: this.text(p.moneyFakeLb),
        amount: p.amount, betType: p.bet_type, canBet: Boolean(p.datCuocBtn && p.datCuocBtn.interactable), table: p.tableName,
      };
    },
    betPlus(which) { return this.pressHandler(`onClickPlus${which}`); },
    betConfirm() { return this.pressHandler('onClickDatCuoc'); },
    betPopupShown() { return Boolean(this.all('PopupDanhNumberGame').find((x) => x.isValid && this.seen(x.node))); },
    // ---- the chat and the ticket board (T644 ChatNumberGameController; the tickets are prefabs of TextVeCuocOnChat).
    // The one controller holds both boards (the chat's lines and the ticket board), and each sits under a tab of its own: with the
    // ticket tab open its own node may be off, so the class's instance stands in — the labels it points at are the shown ones.
    chat() {
      const live = this.live('ChatNumberGameController');
      if (live) return live;
      const c = this.cls('ChatNumberGameController');
      return c && c.instance && c.instance.isValid ? c.instance : null;
    },
    chatLines() {
      const c = this.chat();
      if (!c || !c.parentContent) return null;
      return c.parentContent.children.map((node) => {
        const item = node.getComponent(this.cls('ItemChatNumberGame'));
        return item ? { user: this.text(item.username), text: this.text(item.content) } : { user: null, text: null };
      });
    },
    tickets() {
      const c = this.chat();
      if (!c || !c.parentBetContent) return null;
      const label = (node, line, name) => {
        const row = node.getChildByName(line);
        const found = row && row.getChildByName(name);
        const l = found && found.getComponent(cc.Label);
        return l ? l.string : null;
      };
      return c.parentBetContent.children.map((node) => ({
        user: label(node, 'line1', 'User'), money: label(node, 'line1', 'Money'),
        table: label(node, 'line2', 'Dai'), gate: label(node, 'line2', 'Type'),
      }));
    },
    // The scene opens on the bets board with the chat panel off, and BOTH tab headers of that board are switched off in it
    // (CuocTab/TongOn and CuocTab/ChatOff carry "_active": false, subgames/numbergame/NumberGame/NumberGame.fire, the same in both
    // clients): no button on the page can open the chat box — defect N10. A tab header that IS shown is pressed; where the scene
    // shows none, the page's own handler is called, and the step says which of the two it was.
    showPanel(handler) {
      const b = this.buttonWith(handler);
      if (b) return this.press(b) ? 'pressed' : 'the tab cannot be pressed';
      const c = this.ng();
      if (!c || typeof c[handler] !== 'function') return null;
      c[handler]();
      return 'no tab header on the page (defect N10): its own handler called';
    },
    chatTab() { return this.showPanel('onClickChatTab'); },
    ticketTab() { return this.showPanel('onClickVeCuocTab'); },
    // Which of the two panels the player is looking at, and every tab header the scene holds with the one it is shown.
    panels() {
      const c = this.ng();
      const s = this.scene();
      if (!c || !s) return null;
      return {
        bets: Boolean(c.VeCuocTab && c.VeCuocTab.activeInHierarchy), chat: Boolean(c.ChatTab && c.ChatTab.activeInHierarchy),
        tabs: s.getComponentsInChildren(cc.Button)
          .filter((b) => b.clickEvents.some((e) => e.handler === 'onClickChatTab' || e.handler === 'onClickVeCuocTab'))
          .map((b) => ({ node: this.pathOf(b.node), shown: this.seen(b.node) && b.enabledInHierarchy })),
      };
    },
    say(text) {
      const c = this.chat();
      if (!c || !c.txtChat) return 'no chat box';
      c.txtChat.string = text;
      return this.pressHandler('sendChat') || this.pressHandler('sendChatNoSfx') ? 'pressed' : 'the send button cannot be pressed';
    },
    // The page asks for the room's history again (NumberGameChatHandler.SubscribeNumberGame(true), NCH:21-26): what a page that opens the
    // chat is told. This client drops a line told while it watches (defect N7), so this is how a player sees one at all.
    listenAgain() {
      const handler = this.manager('NumberGameChatHandler');
      if (!handler || typeof handler.SubscribeNumberGame !== 'function') return 'no chat handler';
      handler.SubscribeNumberGame(true);
      return 'asked';
    },
    // ---- the two popups and their cells.
    openRounds() { return this.pressHandler('onClickKetQuaNbg'); },
    openBets() { return this.pressHandler('onClickKetQuaCuoc'); },
    roundCells() {
      return this.all('TableCellKetQuaNumberGame').filter((c) => c.isValid && this.seen(c.node)).map((c) => ({
        round: this.text(c.lbTranDanh), at: this.text(c.lbThoiGian),
        balls: [c.lbSo1, c.lbSo2, c.lbSo3].map((l) => (l && l.node.active ? l.string : null)),
      }));
    },
    betCells() {
      return this.all('TableCellKetQuaCuocNumberGame').filter((c) => c.isValid && this.seen(c.node)).map((c) => ({
        index: this.text(c.lbSo), ids: this.text(c.lbThoiGianTren), at: this.text(c.lbThoiGianDuoi),
        where: this.text(c.lbLuaChonTren), gate: this.text(c.lbLuaChonGiua), rate: this.text(c.lbTiLe),
        stake: this.text(c.lbTienCuoc), won: this.text(c.lbThangThua), status: this.text(c.lbTrangThai),
      }));
    },
    closePopup(name) {
      const p = this.all(name).find((x) => x.isValid && this.seen(x.node));
      if (!p) return 'none';
      if (typeof p.onClickClose === 'function') { p.onClickClose(); return 'closed'; }
      return 'no close';
    },
    back() { return this.pressHandler('onclickBack'); },
    // ---- Lô Đề Siêu Tốc 2303 (T591/T592): the other page of this very chat plugin.
    lode() { return this.live('LodeSTController'); },
    lodeChat() {
      const live = this.live('ChatLodeSTController');
      if (live) return live;
      const c = this.cls('ChatLodeSTController');
      return c && c.instance && c.instance.isValid ? c.instance : null;
    },
    // Lô Đề Siêu Tốc's own chat tab, and its own send button: pressed where the page shows them, else its own handler is called and the
    // step says so — this step is here for the HOST's split of the shared plugin, not for that page's tab bar.
    lodeTab() {
      const b = this.buttonWith('onClickChatTab');
      if (b) return this.press(b) ? 'pressed' : 'the tab cannot be pressed';
      const c = this.lode();
      if (!c || typeof c.onClickChatTab !== 'function') return null;
      c.onClickChatTab();
      return 'no tab header shown: the page\'s own handler called';
    },
    lodePanels() {
      const s = this.scene();
      if (!s) return null;
      return s.getComponentsInChildren(cc.Button)
        .filter((b) => b.clickEvents.some((e) => e.handler === 'onClickChatTab' || e.handler === 'onClickVeCuocTab'))
        .map((b) => ({ node: this.pathOf(b.node), shown: this.seen(b.node) && b.enabledInHierarchy }));
    },
    lodeSay(text) {
      const c = this.lodeChat();
      if (!c || !c.txtChat) return 'no chat box';
      c.txtChat.string = text;
      if (this.pressHandler('onClickSendChat', undefined, c.node) || this.pressHandler('sendChat', undefined, c.node)) return 'pressed';
      if (typeof c.sendChat !== 'function') return 'the send button cannot be pressed';
      c.sendChat();
      return 'the send button is not shown: the page\'s own sendChat called';
    },
    lodeLines() {
      const c = this.lodeChat();
      if (!c || !c.parentContent) return null;
      const item = this.cls('ItemChatLodeST');
      return c.parentContent.children.map((node) => {
        const found = item && node.getComponent(item);
        return found ? { user: this.text(found.username), text: this.text(found.content) } : { user: null, text: null };
      });
    },
  };
  window.__ng = h;
  const hook = () => {
    // The client's own toasts (PopupMessageUtil.showMessage), and what it throws through cc._throw.
    const util = h.cls('PopupMessageUtil');
    if (!util || typeof util.prototype.showMessage !== 'function') {
      setTimeout(hook, 50);
      return;
    }
    const shown = util.prototype.showMessage;
    util.prototype.showMessage = function ngMessage(message) {
      try { if (typeof window.__ngToast === 'function') window.__ngToast(String(message).slice(0, 200)); } catch (e) { /* closing */ }
      return shown.apply(this, arguments);
    };
    if (typeof cc._throw === 'function') {
      const thrown = cc._throw;
      cc._throw = function ngThrown(error) {
        try { if (typeof window.__ngThrown === 'function') window.__ngThrown(String((error && error.stack) || error).split('\n').slice(0, 3).join(' | ')); } catch (e) { /* closing */ }
        return thrown.apply(this, arguments);
      };
    }
  };
  hook();
  window.addEventListener('securitypolicyviolation', (e) => {
    if (typeof window.__ngCsp === 'function') window.__ngCsp({ directive: e.effectiveDirective, blockedURI: e.blockedURI });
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
// Two kinds of frame on two sockets: this game's own socket speaks plain objects ({odds: …}, {responeBet: …} — contract §5), the mini
// socket the envelopes of the zone ([5, {cmd}] and ["6", zone, plugin, {cmd}]).
function parseFrame(payload) {
  if (typeof payload !== 'string') return { binary: true };
  try {
    const frame = JSON.parse(payload);
    if (Array.isArray(frame)) {
      const body = frame.find((part, i) => i > 0 && part && typeof part === 'object' && !Array.isArray(part));
      return { type: frame[0], plugin: typeof frame[2] === 'string' ? frame[2] : null, cmd: body && typeof body.cmd === 'number' ? body.cmd : null, body };
    }
    const kind = Object.keys(frame)[0] ?? null;
    return { kind, body: frame[kind] };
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
    if (/text\/html/.test(response.headers()['content-type'] ?? '') && response.request().resourceType() !== 'document') {
      rec.htmlAnswers.push({ atMs: rec.now(), path: url.pathname, query: url.search.slice(0, 80), type: response.request().resourceType(), status: response.status() });
    }
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), path: url.pathname, status: response.status() });
    if (url.pathname.startsWith('/api/') || url.pathname.startsWith('/numbergame/')) rec.rest.push({ atMs: rec.now(), path: url.pathname, query: url.search, http: response.status() });
  });
  context.on('weberror', (e) => {
    const stack = String(e.error().stack ?? `${e.error().name}: ${e.error().message}`);
    rec.pageErrors.push({ atMs: rec.now(), text: stack.split('\n').slice(0, 3).join(' | ').slice(0, 400), where: stack.split('\n').filter((l) => /^\s+at /.test(l)).slice(0, 4).join(' | ').slice(0, 600) });
  });
  await context.exposeBinding('__ngToast', (_, message) => rec.toasts.push({ atMs: rec.now(), at: Date.now(), message }));
  await context.exposeBinding('__ngThrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__ngCsp', (_, v) => rec.csp.push({ atMs: rec.now(), ...v }));
  await context.addInitScript(installHelpers);
  page.on('websocket', (ws) => {
    const socket = new URL(ws.url()).pathname;
    const host = new URL(ws.url()).host;
    ws.on('framesent', (f) => rec.frames.push({ at: Date.now(), socket, host, direction: 'sent', ...parseFrame(f.payload) }));
    ws.on('framereceived', (f) => rec.frames.push({ at: Date.now(), socket, host, direction: 'received', ...parseFrame(f.payload) }));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}
// This game's own socket, by the name of the object a frame carries; and the chat plugin's frames on the mini socket.
const gameFrames = (direction, kind, from = 0) => rec.frames.slice(from).filter((f) => f.socket === '/ws/numbergame' && f.direction === direction && f.kind === kind);
const chatFrames = (direction, cmd, from = 0) => rec.frames.slice(from).filter((f) => f.socket === '/ws/mini' && f.direction === direction && f.cmd === cmd
  && (direction !== 'sent' || f.plugin === 'numberGameChatPlugin'));
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const ng = (page) => ev(page, () => window.__ng.numberGame());
const shot = (page, name) => page.screenshot({ path: path.join(cfg.artifacts, `numbergame-${cfg.portal}-${name}.png`) }).catch(() => {});

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page) {
  await page.goto(cfg.base);
  let lastPress = 0;
  const presses = [];
  const popup = await until(async () => {
    const s = await ev(page, () => (window.__ng ? { ...window.__ng.state(), token: window.__ng.captchaToken() } : null)).catch(() => null);
    if (s?.loginSeen && s.token) return s;
    if (s && Date.now() - lastPress > 5_000) {
      const tried = await ev(page, () => window.__ng.pressLogin()).catch(() => null);
      if (tried?.pressed) {
        presses.push({ auth: tried.auth });
        lastPress = Date.now();
      }
    }
    return null;
  }, 150_000, 250);
  rec.step('boot: the login popup with a captcha', Boolean(popup), { presses });
  await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const token = await ev(page, () => window.__ng.captchaToken());
  const pressed = await ev(page, ([u, p, c]) => window.__ng.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  const before = gold();
  const lobby = await until(async () => {
    const s = await ev(page, () => window.__ng.state()).catch(() => null);
    return s?.loggedIn && s.labels.some((l) => digits(l) === before) ? s : null;
  }, 60_000);
  rec.step('logged in: the lobby, its label the ledger\'s balance', pressed === 'pressed' && Boolean(lobby), { labels: lobby?.labels ?? null, ledger: before });
  const closed = await until(() => ev(page, () => window.__ng.pressAt('MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
  console.log(`NOTE the phishing warning ${closed ? 'closed' : 'did not show'}`);
  await page.waitForTimeout(1_000);
}

// The tile pressed, the scene opened: its authenticate answered (the session and the six tables) and the Turbo table told its window.
async function openNumberGame(page) {
  const from = rec.frames.length;
  const tile = await until(() => ev(page, (id) => { const o = window.__ng.openGame(id); return o === 'no tile' ? null : o; }, TILE).catch(() => null), 30_000, 1_000);
  const shown = await until(async () => {
    const s = await ng(page).catch(() => null);
    return s?.session && s.boards.length === TABLE_NAMES.length && s.boards[0]?.told ? s : null;
  }, 180_000, 500);
  return { tile, shown, from, rest: rec.rest.find((r) => r.path === '/numbergame/user/authenticate') ?? null };
}

// The page's own table chooser, opened and left open: the six names are read off its items.
async function readTables(page) {
  const opened = await openChooser(page);
  return { opened: Boolean(opened), tables: opened?.tables ?? (await ng(page)).tables };
}
// Open the list and wait for it to settle: a press while it animates is dropped.
async function openChooser(page) {
  for (let attempt = 0; attempt < 3; attempt += 1) {
    const state = await ng(page);
    if (!state.chooserOpen && !state.chooserBusy) await ev(page, () => window.__ng.chooser());
    const settled = await until(async () => { const s = await ng(page); return s.chooserOpen && !s.chooserBusy ? s : null; }, 6_000, 200);
    if (settled) return settled;
  }
  return null;
}
// A table picked from the list: the label takes its name and the list closes (the controller's update() then switches the tab).
async function pickTable(page, name) {
  for (let attempt = 0; attempt < 3; attempt += 1) {
    if (!await openChooser(page)) continue;
    const pressed = await ev(page, (n) => window.__ng.chooseTable(n), name);
    if (pressed !== 'pressed') return { pressed, state: null };
    const done = await until(async () => {
      const s = await ng(page);
      return !s.chooserOpen && !s.chooserBusy && s.chooserLabel === name ? s : null;
    }, 6_000, 200);
    if (done) return { pressed, state: done };
  }
  return { pressed: 'dropped', state: null };
}

// A window the page may bet in: its own, open, with more than the three seconds the client shuts bets in (NumberGameController.time_stop_bet).
const bettable = (board, roundId, segment, least) => board?.told
  && String(board.told.round) === String(roundId) && String(board.told.seg) === String(segment) && board.cooldown >= least;

// least: how many seconds of the window must be left — enough for the popup, the bet and the balance frame that follows it, well before
// the close draws the ball (the client itself shuts bets at 3, NumberGameController.time_stop_bet).
async function waitForWindow(page, roundId, segment, timeoutMs, least = 8) {
  return until(async () => {
    const s = await ng(page).catch(() => null);
    return bettable(s?.boards[0], roundId, segment, least) ? s : null;
  }, timeoutMs, 250);
}

// A bet as a player places one: the gate pressed, the popup's "+10" pressed, then "Đặt cược".
async function placeBet(page, gate, label) {
  const from = rec.frames.length;
  const before = gold();
  const pressed = await ev(page, (g) => window.__ng.betGate(g), gate);
  const popup = await until(() => ev(page, () => window.__ng.betPopup()), 8_000, 200);
  const plus = await ev(page, (k) => window.__ng.betPlus(k), STAKE_K);
  const filled = await until(async () => {
    const p = await ev(page, () => window.__ng.betPopup());
    return p && p.canBet && p.amount === STAKE_K ? p : null;
  }, 6_000, 200);
  const confirmed = filled ? await ev(page, () => window.__ng.betConfirm()) : false;
  const told = await until(() => gameFrames('received', 'responeBet', from)[0], 15_000, 200);
  const gone = await until(async () => (await ev(page, () => window.__ng.betPopupShown())) === false, 8_000, 250);
  return { label, gate, pressed, popup, plus, filled, confirmed, told: told?.body ?? null, gone: Boolean(gone), before, from };
}

// The balance label of the page catching up with the ledger (the balance publisher's frame, then REFRESH_MONEY: NGC:438-448).
const balanceShown = (page, expected) => until(async () => {
  const s = await ng(page).catch(() => null);
  return s && digits(s.balance) === expected ? s : null;
}, 25_000, 250);

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-numbergame', '--note', 'genb-numbergame-flow']);
  const lodeSwitched = worker(['game-switch', String(LODE), 'open', '--by', 'e2e-numbergame', '--note', 'genb-numbergame-flow (the chat plugin it shares)']);
  rec.step('609\'s switch opened on this run\'s database, and 2303\'s beside it', switched.length > 0 && lodeSwitched.length > 0);
  const browser = await chromium.launch({
    headless: env.E2E_HEADED !== '1',
    executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
  });
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  const page = await context.newPage();
  rec.page = page;
  await attach(context, page);
  const displayName = query(`SELECT display_name FROM identity.player WHERE id = ${playerId}`);
  const shortName = displayName.length > 8 ? `${displayName.slice(0, 8)}...` : displayName; // NGC:673-675
  try {
    // 1, 2.
    await logIn(page);
    const open = await openNumberGame(page);
    await shot(page, 'open');
    const tables = await readTables(page);
    rec.step('the tile vgnb_1002: the scene, its authenticate answered, and the page\'s chooser printing the six tables',
      Boolean(open.tile) && Boolean(open.shown) && open.rest?.http === 200
      && JSON.stringify(tables.tables) === JSON.stringify(TABLE_NAMES),
      { tile: open.tile, rest: open.rest, chooser: tables.opened, tables: tables.tables, member: open.shown?.member });

    // The chooser's own pick of Turbo closes it again and writes the name on its label (NumberGameComboBoxMain.onItemClick).
    const turbo = await pickTable(page, TABLE_NAMES[0]);
    const picked = turbo.pressed;
    // The page may come to the table at any moment of a round, and a reading taken between two windows shows a countdown of 0: the
    // step waits for a reading inside a window and holds the three ball labels against the balls the BOOKS have published for that
    // round ("?" for a window not settled yet, contract §3.4) — not against a fixed three "?", which only holds before the first ball.
    const turboSeen = await until(async () => {
      const b = roundOf();
      if (!b) return null;
      const s = await ng(page).catch(() => null);
      const board = s?.boards[0];
      if (!s || s.tab !== 1 || !board?.shown) return null;
      const balls = segmentsOf(b.id).sort((left, right) => left.segment - right.segment)
        .map((segment) => (segment.status === 3 ? String(segment.ball) : '?'));
      return board.roundLabel === String(b.id) && Number(board.countdown) > 0 && Number(board.countdown) <= 20
        && JSON.stringify(board.balls) === JSON.stringify(balls) ? { page: s, books: b, balls } : null;
    }, 60_000, 250);
    const onTurbo = turboSeen?.page ?? turbo.state;
    rec.step(`the Turbo table on screen: its chooser says "${TABLE_NAMES[0]}", its round's id label = the books' round, its countdown inside the window, its ball labels the balls the books have published`,
      picked === 'pressed' && Boolean(turboSeen),
      {
        picked, chooser: onTurbo?.chooserLabel, tab: onTurbo?.tab, books: turboSeen?.books ?? roundOf(),
        published: turboSeen?.balls ?? null, board: onTurbo?.boards[0] ?? null,
      });

    // 3. An operator orders the three balls of the table's NEXT round. A pending order is taken by the first window that closes
    // (NumberGameRoundStore.PullLeversAsync), so it is laid while the table rests between rounds: then the round that takes it is the one
    // whose segment 1 closes first, and its three windows take the three balls in order.
    const resting = await until(() => { const r = roundOf(); return r && r.status === 3 ? r : null; }, 180_000, 500);
    const ordered = order(BALLS);
    const bound = await until(() => { const r = roundOf(); return r && r.id > resting.id ? r.id : null; }, 90_000, 500);
    const round = bound ? roundOf() : null;
    const fresh = bound ? await waitForWindow(page, bound, 1, 60_000) : null;
    await shot(page, 'round');
    const first = fresh?.boards[0];
    rec.step('the three balls ordered while the table rests, and the round after it opened; the page shows it: its id, three "?" and segment 1\'s gate pair',
      Boolean(resting) && Boolean(bound) && Boolean(fresh) && round?.id === bound && first.roundLabel === String(bound)
      && JSON.stringify(first.balls) === JSON.stringify(['?', '?', '?'])
      && JSON.stringify(first.gatePair) === JSON.stringify(['Warrior', '2nd', THIRD_WORD]),
      { order: ordered, balls: BALLS, resting, bound, books: round, board: first ?? null });

    // 4, 5. The ball of segment 1 bet on, taken, and told to the ticket board.
    const segments = segmentsOf(bound);
    const open1 = segments.find((s) => s.segment === 1);
    const bet = await placeBet(page, BALLS[0], 'the winning number');
    const kept = await until(() => betOf(bound, 1, BALLS[0]), 10_000, 250);
    // Read the moment the bet is in the books: the window closes on its own clock, and a settlement would move both of these.
    const escrowed = kept ? escrow(bound) : null;
    const ledgerAfterBet = kept ? gold() : null;
    const afterBet = bet.before - STAKE;
    const label = await balanceShown(page, afterBet);
    await shot(page, 'bet');
    rec.step(`the gate ${BALLS[0]} bet ${STAKE_K} K through the page's popup: taken, the books' bet, the round's escrow, and the balance label = the ledger`,
      bet.pressed === 'pressed' && Boolean(bet.popup) && bet.popup.title === 'Number Wheel' && bet.popup.gate === `Đã chọn: ${BALLS[0]}`
      && bet.popup.prev === '?' && bet.popup.table === TABLE_NAMES[0] && bet.confirmed === true && bet.gone
      && bet.told?.status === 0 && Boolean(kept) && kept.amount === STAKE && kept.segment === 1 && kept.settleSegment === 1
      && kept.desc === `[0] @ ${kept.rate / 100};${BALLS[0]};Number Wheel;${TABLE_NAMES[0]}`
      && escrowed === STAKE && ledgerAfterBet === afterBet && Boolean(label)
      && rec.toasts.some((t) => t.message === 'Đặt cược thành công!'),
      {
        popup: bet.popup, filled: bet.filled, told: bet.told, kept, escrow: escrowed, ledger: ledgerAfterBet,
        balanceLabel: label?.balance ?? (await ng(page)).balance, toasts: rec.toasts.slice(-3), segment: open1,
      });

    // The host's own 1312 after the COMMIT: every page that listens is told the ticket, and this one prints it on its "Vé cược" board.
    const onTicketTab = await ev(page, () => window.__ng.ticketTab());
    const betPanel = await ev(page, () => window.__ng.panels());
    // The row is looked for BY NAME, never as "one more than before": the guests are placing tickets on this board too (§6.1), and it
    // holds eight rows — a board already full gains no row when the player's own ticket lands on it.
    const isMine = (row) => row.user === shortName && row.money === `${STAKE_K}K`
      && row.table === `(${TABLE_NAMES[0]})` && row.gate === String(BALLS[0]);
    const tickets = await until(async () => {
      const t = await ev(page, () => window.__ng.tickets());
      return t && t.some(isMine) ? t : null;
    }, 20_000, 250);
    await shot(page, 'ticket');
    const mine = tickets?.find(isMine);
    rec.step('the bet\'s ticket on the page\'s own board: the player\'s name, "10K", the table in brackets and the gate',
      Boolean(onTicketTab) && betPanel?.bets === true && Boolean(mine),
      {
        tickets, mine, name: displayName, tab: onTicketTab, panels: betPanel,
        told: chatFrames('received', 1312, bet.from).map((f) => f.body).slice(-2),
      });

    // 6. Segment 1 settled: the ball ordered comes out, the books pay stake × rate ÷ 100, and the page's first ball label says it.
    const paid = Math.floor((kept.amount * kept.rate) / 100);
    const afterWin = afterBet + paid;
    const settled1 = await until(() => {
      const s = segmentsOf(bound).find((x) => x.segment === 1);
      return s && s.status === 3 ? s : null;
    }, 60_000, 500);
    const shownBall = await until(async () => {
      const s = await ng(page).catch(() => null);
      return s && s.boards[0].balls[0] === String(BALLS[0]) ? s : null;
    }, 30_000, 250);
    const wonLabel = await balanceShown(page, afterWin);
    await shot(page, 'ball1');
    rec.step(`segment 1 settled on the ball ${BALLS[0]} ordered: the page's first ball label says it, the books paid ${STAKE_K} K × the rate, the balance label = the ledger`,
      Boolean(settled1) && settled1.ball === BALLS[0] && settled1.steered && boundRound(ordered) === bound && Boolean(shownBall)
      && betOf(bound, 1, BALLS[0]).returned === paid && gold() === afterWin && Boolean(wonLabel),
      {
        segment: settled1, paid, ledger: gold(), expected: afterWin, balanceLabel: wonLabel?.balance ?? null, order: { id: ordered, round: boundRound(ordered) },
        board: shownBall?.boards[0] ?? (await ng(page)).boards[0],
      });

    // 7. A bet in segment 2 that cannot win, with the gate pair now reading "Next H/L" / <the ball just out> · "L".
    const second = await waitForWindow(page, bound, 2, 90_000);
    const pair = second?.boards[0].gatePair;
    const loseBet = await placeBet(page, LOSER, 'a number that is none of the three');
    const loseKept = await until(() => betOf(bound, 1, LOSER), 10_000, 250);
    const afterLose = afterWin - STAKE;
    const loseLabel = await balanceShown(page, afterLose);
    rec.step(`segment 2: its gate pair reads "Next H/L" / "${BALLS[0]}" · "L", and the ${LOSER} bet is taken (it cannot win)`,
      Boolean(second) && JSON.stringify(pair) === JSON.stringify(['Next H/L', String(BALLS[0]), 'L'])
      && loseBet.popup?.prev === String(BALLS[0]) && loseBet.confirmed === true && Boolean(loseKept)
      && loseKept.segment === 2 && loseKept.settleSegment === 2 && gold() === afterLose && Boolean(loseLabel),
      { gatePair: pair, popup: loseBet.popup, kept: loseKept, ledger: gold(), balanceLabel: loseLabel?.balance ?? null });

    // 8. The round over: the three balls ordered on the page's labels, and its two counters beside them.
    const done = await until(() => {
      const r = roundOf();
      return r && r.id === bound && r.status === 3 ? r : null;
    }, 120_000, 1_000);
    const over = BALLS.filter((b) => b > 37).length; // TNU:545-556: over the line, then under; odd, then even
    const odd = BALLS.filter((b) => b % 2 === 1).length;
    const threeBalls = await until(async () => {
      const s = await ng(page).catch(() => null);
      return s && JSON.stringify(s.boards[0].balls) === JSON.stringify(BALLS.map(String)) ? s : null;
    }, 60_000, 250);
    await shot(page, 'settled');
    rec.step(`the round settled: the page's three ball labels read ${BALLS.join(', ')}, its counters ${over}-${BALLS.length - over} and ${odd}-${BALLS.length - odd}`,
      Boolean(done) && Boolean(threeBalls) && threeBalls.boards[0].overUnder === `${over}-${BALLS.length - over}`
      && threeBalls.boards[0].oddEven === `${odd}-${BALLS.length - odd}`
      && segmentsOf(bound).every((s) => s.status === 3) && betOf(bound, 1, LOSER).returned === 0,
      { round: done, segments: segmentsOf(bound), board: threeBalls?.boards[0] ?? (await ng(page)).boards[0], lost: betOf(bound, 1, LOSER) });

    // 9. The bet history popup (POST /numbergame/bet): the two rows of this round, read whole.
    const openedBets = await ev(page, () => window.__ng.openBets());
    const betRows = await until(async () => {
      const rows = await ev(page, () => window.__ng.betCells());
      return rows && rows.length >= 2 ? rows : null;
    }, 25_000, 500);
    await shot(page, 'bets');
    const wonRow = betRows?.find((r) => r.ids === `${open1.id}-${kept.id}`);
    const lostRow = betRows?.find((r) => r.ids === `${segmentsOf(bound).find((s) => s.segment === 2).id}-${loseKept.id}`);
    const betRest = rec.rest.find((r) => r.path === '/numbergame/bet');
    rec.step('the bet history: the winning row — its table and gate, its rate, its stake, "THẮNG" and +what it paid — and the losing row "THUA"',
      Boolean(openedBets) && Boolean(betRows) && betRest?.http === 200
      && wonRow?.where === `${TABLE_NAMES[0]}/ Number Wheel` && wonRow.gate === `| ${BALLS[0]}`
      && wonRow.rate === (kept.rate / 100).toFixed(2) && wonRow.stake === money(STAKE)
      && wonRow.status === 'THẮNG' && wonRow.won === `+${money(paid)}`
      && lostRow?.gate === `| ${LOSER}` && lostRow.status === 'THUA' && lostRow.won === money(0),
      { rest: betRest ?? null, rows: betRows, wonRow, lostRow, paid });
    await ev(page, () => window.__ng.closePopup('PopupKetQuaCuocNumberGame'));
    await page.waitForTimeout(800);

    // 10. The round history popup (POST /numbergame/result): the round and its three balls.
    const openedRounds = await ev(page, () => window.__ng.openRounds());
    const roundRows = await until(async () => {
      const rows = await ev(page, () => window.__ng.roundCells());
      return rows && rows.some((r) => r.round === `${TABLE_NAMES[0]} No. ${bound}`) ? rows : null;
    }, 25_000, 500);
    await shot(page, 'rounds');
    const mineRound = roundRows?.find((r) => r.round === `${TABLE_NAMES[0]} No. ${bound}`);
    const roundRest = rec.rest.find((r) => r.path === '/numbergame/result');
    rec.step(`the round history: the row "${TABLE_NAMES[0]} No. ${bound}" with the three balls ${BALLS.join(', ')}`,
      Boolean(openedRounds) && Boolean(mineRound) && roundRest?.http === 200
      && JSON.stringify(mineRound.balls) === JSON.stringify(BALLS.map(String)),
      { rest: roundRest ?? null, row: mineRound, rows: roundRows?.slice(0, 3) ?? null });
    await ev(page, () => window.__ng.closePopup('PopupKetQuaNumberGame'));
    await page.waitForTimeout(800);

    // 11. A line said through the page's own chat box. This client drops a line told while it watches (defect N7), so what a player sees
    // is the room's history when the page listens again — which is what the step reads off the screen.
    const said = `ng ${Date.now().toString().slice(-6)}`;
    const onChatTab = await ev(page, () => window.__ng.chatTab());
    const chatPanel = await ev(page, () => window.__ng.panels());
    const sent = await ev(page, (text) => window.__ng.say(text), said);
    const told = await until(() => chatFrames('received', 1311, 0).find((f) => f.body?.mgs === said), 20_000, 250);
    const inBooks = await until(() => (chatKept(GAME, said) === 1 ? true : null), 10_000, 250);
    const askedAgain = await ev(page, () => window.__ng.listenAgain());
    const onScreen = await until(async () => {
      const lines = await ev(page, () => window.__ng.chatLines());
      return lines?.find((l) => l.text === `${displayName}: ${said}`) ? lines : null;
    }, 20_000, 250);
    await shot(page, 'chat');
    rec.step('a chat line said through the page\'s box: the host kept it, told it on 1311, and the page prints it in the room\'s history when it listens again',
      Boolean(onChatTab) && chatPanel?.chat === true && sent === 'pressed' && Boolean(told) && Boolean(inBooks)
      && askedAgain === 'asked' && Boolean(onScreen),
      {
        said, sent, told: told?.body ?? null, kept: chatKept(GAME, said), askedAgain, tab: onChatTab, panels: chatPanel,
        lines: (onScreen ?? await ev(page, () => window.__ng.chatLines()))?.slice(-3) ?? null,
      });

    // 12. The other table of the six, to show the one lease really drives them all: Mini Game 1, its own board and its own round.
    const picking = await pickTable(page, TABLE_NAMES[MINI_TABLE - 1]);
    const toMini = picking.pressed;
    // A table rests between rounds (status 3, the board's countdown 0), so the step waits for one of its rounds to be open and holds
    // the page against THAT round: a pick that landed in the rest is not the table failing.
    // 🔴 On Hitclub this board never fills: its client throws on every odds of the Mini and Supper tabs (defect N11, see the excuse
    // table above), so there the step reads what the page was TOLD for the table — the round and the window the host sent it — and
    // records the blank board the defect leaves. On Go88 it reads the board itself.
    const broken = MINI_SUPPER_LABEL_DEFECT.has(`${cfg.portal} ${cfg.clientCommit}`);
    const mini = await until(async () => {
      const books = roundOf(MINI_TABLE);
      if (books?.status !== 1) return null;
      const s = await ng(page).catch(() => null);
      if (!s || s.tab !== MINI_TABLE) return null;
      const board = s.boards[MINI_TABLE - 1];
      if (broken) {
        // 🔴 N11 again: loadData throws BEFORE the line that sets the next ask (NGC:831-834), and the old timer is already cleared
        // (NGC:760) — so the table stops asking after its first odds and freezes there. What can be read is that the host sent this
        // table its own round, once; the round it froze on and the books' are both recorded.
        const odds = gameFrames('received', 'odds').filter((f) => f.body?.data?.id === MINI_TABLE && f.body?.data?.round);
        return odds.length > 0 ? { page: s, books, told: odds[odds.length - 1].body.data.round } : null;
      }

      return board?.told && board.shown && board.roundLabel === String(books.id) && Number(board.countdown) > 0
        ? { page: s, books, told: null } : null;
    }, 90_000, 250);
    await shot(page, 'mini');
    rec.step(`the chooser's pick of "${TABLE_NAMES[MINI_TABLE - 1]}": that table's own round${broken ? ' told to the page (its board is N11\'s)' : ' on screen'}, its id = the books'`,
      toMini === 'pressed' && Boolean(mini),
      {
        picked: toMini, chooser: mini?.page.chooserLabel, tab: mini?.page.tab, defect: broken ? 'N11' : null,
        told: mini?.told ? { id: mini.told.id, name: mini.told.name, seg: mini.told.ball?.seg, time: mini.told.ball?.time } : null,
        books: mini?.books ?? roundOf(MINI_TABLE), board: (mini?.page ?? await ng(page).catch(() => null))?.boards[MINI_TABLE - 1] ?? null,
      });

    // 12b. The guests (contract §6.1, V901): while the page watched, the host drew tickets for names of the crowd and lines for them.
    // A guest's TICKET is the same 1312 frame a player's is, so the page prints it on the "Vé cược" board beside the player's own —
    // that board is what the step reads. A guest's LINE is a 1311 the page drops while it watches (defect N7), so for those the step
    // reads what the browser's own socket was told. Nothing of either is in the books: the guests' tickets are told and kept nowhere.
    // The board was emptied by the table just picked, and it keeps the last eight rows: the step waits for the guests to fill it
    // rather than reading it once, so a thin minute of the crowd's day cannot colour the run.
    await ev(page, () => window.__ng.ticketTab());
    const others = (rows) => (rows ?? []).filter((row) => row.user && row.user !== displayName);
    const board = await until(async () => {
      const rows = await ev(page, () => window.__ng.tickets()).catch(() => null);
      return new Set(others(rows).map((row) => row.user)).size > 1 ? rows : null;
    }, 60_000, 500) ?? await ev(page, () => window.__ng.tickets()).catch(() => null);
    const guestRows = others(board);
    const guestNames = new Set(guestRows.map((row) => row.user));
    const guestTicketsTold = chatFrames('received', 1312, 0).map((f) => f.body).filter((b) => b && b.fu !== displayName);
    const guestLinesTold = chatFrames('received', 1311, 0).map((f) => f.body).filter((b) => b && b.fu !== displayName);
    await shot(page, 'guests');
    rec.step('the guests: their tickets on the page\'s own board and their lines told to it, none of them in the books',
      guestRows.length > 0 && guestNames.size > 1 && guestLinesTold.length > 0 && chatOfOthers(GAME) === 0,
      {
        onBoard: guestRows.slice(0, 6), names: guestNames.size, ticketsTold: guestTicketsTold.length,
        linesTold: guestLinesTold.length, lines: guestLinesTold.slice(0, 4).map((b) => `${b.fu}: ${b.mgs}`),
        keptInBooks: chatOfOthers(GAME),
      });

    // 13. Out to the lobby, and the balance label there = the ledger's.
    const left = await ev(page, () => window.__ng.back());
    const lobby = await until(async () => {
      const s = await ev(page, () => window.__ng.state()).catch(() => null);
      return s?.lobby && s.labels.some((l) => digits(l) === gold()) ? s : null;
    }, 60_000, 500);
    rec.step('the player leaves: the lobby again, its label the ledger\'s balance', Boolean(left) && Boolean(lobby),
      { left, labels: lobby?.labels ?? null, ledger: gold() });

    // 14. Lô Đề Siêu Tốc 2303 says a line on the SAME plugin and the SAME 1311: its page prints what it is told (LodeSTController
    // onReceiveMessageMiniGame:1327-1336), so this is the host's split by the page a login has open, seen from the other side.
    const lodeOpened = await until(() => ev(page, (id) => { const o = window.__ng.openGame(id); return o === 'no tile' ? null : o; }, LODE_TILE).catch(() => null), 30_000, 1_000);
    const lodeShown = await until(() => ev(page, () => (window.__ng.lode() ? 'open' : null)).catch(() => null), 180_000, 500);
    await page.waitForTimeout(2_000);
    const lodeSaid = `lode ${Date.now().toString().slice(-6)}`;
    const lodeTab = await ev(page, () => window.__ng.lodeTab());
    const lodePanels = await ev(page, () => window.__ng.lodePanels());
    const lodeSent = await until(
      () => ev(page, (text) => { const r = window.__ng.lodeSay(text); return r === 'no chat box' ? null : r; }, lodeSaid).catch(() => null),
      20_000, 1_000);
    const lodeLine = await until(async () => {
      const lines = await ev(page, () => window.__ng.lodeLines());
      return lines?.find((l) => l.text === `${displayName}: ${lodeSaid}`) ? lines : null;
    }, 25_000, 250);
    await shot(page, 'lode');
    rec.step('Lô Đề Siêu Tốc 2303, the other page of this chat plugin: its line is taken by the host and printed on its own board',
      Boolean(lodeOpened) && Boolean(lodeShown) && Boolean(lodeSent) && chatKept(LODE, lodeSaid) === 1 && Boolean(lodeLine),
      {
        opened: lodeOpened, shown: lodeShown, tab: lodeTab, tabs: lodePanels, said: lodeSaid, sent: lodeSent,
        kept: chatKept(LODE, lodeSaid),
        lines: (lodeLine ?? await ev(page, () => window.__ng.lodeLines()))?.slice(-3) ?? null,
        told: chatFrames('received', 1311, 0).map((f) => f.body?.mgs).slice(-3),
      });
  } finally {
    await browser.close();
  }
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `numbergame-${cfg.portal}-failed.png`) }).catch(() => {});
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
  const lobbyJackpots = rec.frames.filter((f) => f.direction === 'received' && f.cmd === 10_000);
  const withThanTai = lobbyJackpots.filter((f) => (f.body?.Js ?? []).some((row) => row.gid === 204)).length;
  const errors = pageErrors.filter(isJ1).length;
  const whole = errors > 0 && withThanTai === 0 && errors <= lobbyJackpots.length;
  console.log(`NOTE JP1 of build ${cfg.clientCommit.slice(0, 9)} (JackpotsNode reads t[204].length unguarded): ${errors} errors, ${lobbyJackpots.length} jackpot frames, ${withThanTai} of them with a 204 row — ${whole ? 'excused' : 'NOT whole, kept'}`);
  rec.excusedJ1 = { table, errors, lobbyJackpots: lobbyJackpots.length, withThanTai, whole };
  return { pageErrors: whole ? pageErrors.filter((v) => !isJ1(v)) : pageErrors, lobbyJackpotTable: reviewed };
}
// N11 taken out of what JP1 left, on the build and table reviewed alone: every error of that shape, and no more of them than the odds
// frames of the four tables that throw.
function labelDefectSeen(pageErrors) {
  const table = MINI_SUPPER_LABEL_DEFECT.get(`${cfg.portal} ${cfg.clientCommit}`);
  if (table === undefined) return { pageErrors, labelTable: null };
  const reviewed = { expected: table, served: cfg.clientTable || null, same: cfg.clientTable === table };
  if (!reviewed.same) {
    console.log(`NOTE N11 not excused: build ${cfg.clientCommit.slice(0, 9)} serves table ${cfg.clientTable || 'none'}, not ${table}, the one reviewed`);
    return { pageErrors, labelTable: reviewed };
  }
  const isN11 = (v) => v.text.startsWith("TypeError: Cannot set properties of undefined (setting 'string')")
    && /^\s*at \S*loadData \(/.test(v.where ?? '') && (v.where ?? '').includes('numberGameTablesGetOdds');
  const odds = gameFrames('received', 'odds').filter((f) => [3, 4, 5, 6].includes(f.body?.data?.id)).length;
  const errors = pageErrors.filter(isN11).length;
  const whole = errors > 0 && odds > 0 && errors <= odds;
  console.log(`NOTE N11 of build ${cfg.clientCommit.slice(0, 9)} (Mini and Supper write l3nd on a class that declares l3rd): ${errors} errors, ${odds} odds of those four tables — ${whole ? 'excused' : 'NOT whole, kept'}`);
  rec.excusedN11 = { table, errors, odds, whole };
  return { pageErrors: whole ? pageErrors.filter((v) => !isN11(v)) : pageErrors, labelTable: reviewed };
}
const seen = pageErrorsSeen();
const lobbySeen = lobbyDefectSeen(seen.pageErrors);
const labelSeen = labelDefectSeen(lobbySeen.pageErrors);
const checks = [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  ['no uncaught error', labelSeen.pageErrors.length === 0 && rec.thrown.length === 0, [...labelSeen.pageErrors, ...rec.thrown].slice(0, 5)],
  ['no request to another origin', rec.foreign.length === 0, rec.foreign.slice(0, 5)],
  ['no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5)],
  ['every REST answer HTTP 200', rec.rest.every((r) => r.http === 200), rec.rest.filter((r) => r.http !== 200).slice(0, 5)],
  ['every socket on the site', sockets.every((h) => h === cfg.host), sockets],
];
if (seen.logDeviceTable) checks.push(['the build of the LD1 excuse serves the table reviewed', seen.logDeviceTable.same, seen.logDeviceTable]);
if (lobbySeen.lobbyJackpotTable) checks.push(['the build of the JP1 excuse serves the table reviewed', lobbySeen.lobbyJackpotTable.same, lobbySeen.lobbyJackpotTable]);
if (labelSeen.labelTable) checks.push(['the build of the N11 excuse serves the table reviewed', labelSeen.labelTable.same, labelSeen.labelTable]);
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-numbergame-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  // This game's own socket, by frame; the chat plugin's, by cmd. A bet's session_id is left out: it is the login's token (§2.3).
  gameFrames: frames.filter((f) => f.socket === '/ws/numbergame').map(({ body, ...f }) => ({
    ...f, body: f.direction === 'sent' && body && typeof body === 'object' ? { ...body, session_id: body.session_id ? '(the login\'s token)' : undefined } : body,
  })),
  chatFrames: frames.filter((f) => f.socket === '/ws/mini' && f.cmd >= 1305 && f.cmd <= 1312).map(({ body, ...f }) => ({ ...f, body })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-numbergame-flow`);
process.exit(ok ? 0 : 1);
