// A game opened on the real client and looked at - the phase look-flow of e2e/genb-local.mjs, a build of either portal, in a browser. For the
// games that have no play test of their own in a browser: Xì Dách 2422 stood open for twelve days with a table no player could bet at, every
// server-side test green, because no real client had ever sat at it (2026-12-28). For each game, on a login of its own:
//   1. in from its lobby tile: the game's scene (or its window) up; a card game goes on from its room to a table by the client's own quick join;
//   2. Tam Hoa 602 and Keno 2415: one bet by the client's own buttons, in the books and off the wallet; its round settled, the wallet what the
//      books say, and the client's own label told the same;
//      A card game: every turn of his played by the client's own buttons, the cheapest that goes on (Xem, Theo, Xếp xong, a card tapped and
//      played), until a round he sat in is settled with a turn he took himself; the wallet and the chips at the table together what his
//      rounds gave and took; and the bots beside him talk (docs/THIET-KE-BOT-GAME-BAI.md §13): their lines in the bubbles at their own seats,
//      and, his page loaded again and back at the table he still sits at, the lines last said there given to it;
//      Keno's guests: tickets of theirs on its board and lines of theirs in its chat, and not one row of theirs in the books; Tam Hoa's: their
//      bets beside his in its count and its money, their names in its list of players, their lines in its chat, and no row either; and its
//      rules, the page the portal serves whole inside the game's own popup;
//   3. it stands there E2E_LOOK_SECONDS (default 60), a picture taken every third of it: no socket of the game closed, none opened again;
//   4. no uncaught error, no request refused, nothing the page's own policy blocked;
//   5. a table of people: one face a person. The lobby draws him by his login's `avatar`, a table by the `a` beside his uid: both the one he
//      picked, or the one his number gives when he picked none (every other game of a run signs in with a face picked);
//   6. a card game: out by the client's own back button, the seat left in the books (a kept seat is where his next sign-in lands).
// A picture is read by a person, and says whether the table lives. E2E_LOOK: the games to run, comma separated (default: all of
// GAMES). E2E_LOOK_SECONDS: how long it stands there.
//
// E2E_LOOK=boards runs none of the games: it opens every ranking the client has (BOARDS), the owner's rule being that each has its people
// (2026-12-26) and three of them having stood empty until someone looked (2026-12-28). On one login, from the lobby, by the number the game's own
// button opens the popup with: every tab it shows, and the day before where it has a date; then Tam Hoa's own popup, in its scene. Every
// answer is twenty people, none twice, the most first; the client draws them row by row as the server sent them; no two boards alike.
//
// E2E_LOOK=lobby runs none of them either: every switch of this run's database opened and every jackpot a portal runs
// (deploy/compose.portal.yml, turned on by e2e/genb-local.mjs), it reads the money of every tile that draws a jackpot
// (one label or three, T589/LobbyViewController.ts:596-627). Plinko's three stood at 0 and Nhịp Điệu Sân Cỏ had one of its three until the
// owner saw it (2026-12-29): a tile left out of the jackpots' table says nothing, in no log and in no test of the server.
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
  console.error('genb-look-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
const SECONDS = Number(env.E2E_LOOK_SECONDS ?? '60');
if (!Number.isInteger(SECONDS) || SECONDS < 10 || SECONDS > 600) {
  console.error(`E2E_LOOK_SECONDS is 10 to 600, got ${env.E2E_LOOK_SECONDS}`);
  process.exit(2);
}

// The game in the books and the client's id of its lobby tile (SimmsJsonRest.AllGamesHistory.cs). `room`: a card game opens on its room of tables,
// whose quick join seats him; `row`: Xóc Đĩa opens on a list of rooms, a row of it pressed. `people`: its table draws the people at it, each with a
// face. `hands: false`: a card game whose hands genb-flow.mjs plays by the client's own buttons; here he leaves his turns to their clocks, and it is
// the talk of its table, its faces and the way out that are looked at. `ended`: how many of its rounds have ended; the game is entered once one has.
// The client throws in a Bầu Cua room with no past round (HOP-DONG-BAU-CUA.md §16): a portal always has one, the database of a run has none yet.
const GAMES = [
  { game: 602, tile: 'vgmn_89' },
  { game: 2004, tile: 'vgcg_4', room: true, people: true },
  { game: 2005, tile: 'vgcg_5', room: true, people: true },
  { game: 2007, tile: 'vgcg_7', room: true, people: true },
  { game: 2008, tile: 'vgcg_8', room: true, people: true },
  { game: 603, tile: 'vgcg_18', room: true, people: true },
  { game: 604, tile: 'vgcg_15', room: true, people: true },
  { game: 3001, tile: 'vgcg_11', room: true, people: true, hands: false },
  { game: 2001, tile: 'vgcg_1', room: true, people: true, hands: false },
  { game: 2002, tile: 'vgcg_2', room: true, people: true, hands: false },
  { game: 6, tile: 'vgcg_6', room: true, people: true, hands: false },
  { game: 2009, tile: 'vgcg_9', row: true, people: true },
  { game: 2012, tile: 'vgcg_14', people: true, ended: 'SELECT count(*) FROM game.baucua_round WHERE game_id = 2012 AND status = 3' },
  { game: 2415, tile: 'vgkn_1003' },
];
// The rankings on the shared popup (T611/PopupXepHangGame.ts), each by what its game opens it with (GAME, T642/MessageCardGameHandler.ts; a C5
// table by its page id, C5GameAdapter.showRank). `jackpots`: the popup shows its jackpot tab. `dated`: it has a day picker. `wins: false`: a C5
// table's "Tổng thắng" is the game host's, which serves no such table without the Dealer's wire: here the popup says there is none.
const BOARDS = [
  { opens: 100, name: 'Tài Xỉu', tabs: true, jackpots: true },
  { opens: 101, name: 'Tài Xỉu MD5', tabs: true },
  { opens: 10110, name: 'Tài Xỉu Live', tabs: true, jackpots: true },
  { opens: 9, name: 'Xóc Đĩa', tabs: true, jackpots: true },
  { opens: 14, name: 'Bầu Cua', tabs: true, jackpots: true },
  { opens: 97, name: 'Bầu Cua Bonus', tabs: true },
  { opens: 'lctp_baccarat_77778', name: 'Baccarat Live', tabs: true, jackpots: true, wins: false },
  { opens: 'lctp_sicbo_77782', name: 'Tài Xỉu Jackpot Live', tabs: true, jackpots: true, wins: false },
  { opens: 199, name: 'Mini Poker' },
  { opens: 199, name: 'Mini Poker, portrait', orientation: 0, sameAs: 'Mini Poker' },
  { opens: 202, name: 'Kim Cương' },
  { opens: 206, name: 'Trên Dưới' },
  { opens: 1, name: 'Tiến Lên Đếm Lá' },
  { opens: 2, name: 'Sâm Lốc' },
  { opens: 4, name: 'Mậu Binh' },
  { opens: 5, name: 'Liêng' },
  { opens: 6, name: 'Poker' },
  { opens: 7, name: 'Xì Tố' },
  { opens: 8, name: 'Phỏm' },
  { opens: 11, name: 'Tiến Lên Miền Nam' },
  { opens: 15, name: 'Cào Rùa' },
  { opens: 18, name: 'Catte' },
  { opens: 221, name: 'Aviator', dated: true },
  { opens: 230, name: 'Đào Vàng', dated: true },
  { opens: 270, name: 'Plinko', dated: true },
];
// The tiles whose jackpot comes with a table's own wire (Live Tài Xỉu, Live Xóc Đĩa, Baccarat Big Win): a run has no Dealer to give it.
const NO_WIRE = ['qs_txgo-101', 'qs_xocdia-102', 'lctp_baccarat_77778'];

// A run that opens no game: what it looks at, and with what.
const PLACES = { boards: () => lookAtBoards(), lobby: () => lookAtLobby() };
const place = PLACES[env.E2E_LOOK] ? env.E2E_LOOK : null;
const asked = place ? [] : (env.E2E_LOOK ?? '').split(',').map((id) => Number(id.trim())).filter(Boolean);
const games = place ? [] : asked.length ? GAMES.filter((g) => asked.includes(g.game)) : GAMES;
if (!place && (games.length === 0 || games.length < asked.length)) {
  console.error(`E2E_LOOK is ${Object.keys(PLACES).join(' or ')}, or names games of ${GAMES.map((g) => g.game).join(', ')}`);
  process.exit(2);
}

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
function openSwitch(game) {
  const run = spawnSync('dotnet', [cfg.workerDll, 'game-switch', String(game), 'open', '--by', 'e2e-look', '--note', 'genb-look-flow'], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh' },
  });
  if (run.status !== 0) throw new Error(`game-switch ${game} (${run.status}): ${run.stdout} ${run.stderr}`);
}
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
const json = (statement) => { const text = query(statement); return text ? JSON.parse(text) : null; };
const digits = (text) => Number(String(text ?? '').replace(/\D/g, ''));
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
    // Every button on screen with what it calls: how a table's own quick join, a bet door or a way home is found.
    offers() { return this.buttons().map((b) => ({ at: this.pathOf(b.node), calls: b.clickEvents.map((e) => `${e.handler}(${e.customEventData ?? ''})`) })); },
    pressOffer(words) {
      const w = new RegExp(words, 'i');
      const b = this.buttons().find((x) => w.test(this.pathOf(x.node)) || x.clickEvents.some((e) => w.test(e.handler)));
      return b ? { at: this.pathOf(b.node), calls: b.clickEvents.map((e) => e.handler), pressed: this.press(b) } : null;
    },
    // One chip - the one the scene opens with - on Tam Hoa's first gate (TamHoa.fire, dw_bet_red); null while the round takes no bet.
    betTamHoa() {
      const c = this.all('DWController')[0];
      if (!c || !c.AllowPlaceBet) return null;
      const amount = c.CurrentBetSelected;
      return this.press(this.buttonWith('sendBetting')) ? { amount } : null;
    },
    // Tài of the Keno table on screen while it takes bets: its popup opens (TableKenoUI.onClickBet). The door is a bare hit area, drawn at
    // opacity 0 over the green of the table, so it is its parent that has to be seen.
    kenoDoor() {
      const t = this.all('TableKenoUI').find((x) => this.seen(x.uiNode) && x.blockTouchImg && !x.blockTouchImg.active);
      const door = t && t.node.getComponentsInChildren(cc.Button).find((b) => b.enabledInHierarchy && b.interactable && this.seen(b.node.parent)
        && b.clickEvents.some((e) => e.handler === 'onClickBet' && e.customEventData === '1'));
      if (!door) return null;
      cc.Component.EventHandler.emitEvents(door.clickEvents, new cc.Event.EventCustom('touchend', true));
      return { secondsLeft: Math.round(t.cooldownTime) };
    },
    pressCall(handler) { return this.press(this.buttonWith(handler)) || null; },
    // Whether a press on it reaches anything: a prefab copied from another game may still name that game's class, which its node does not have.
    answers(handler) {
      const button = this.buttonWith(handler);
      return Boolean(button) && button.clickEvents.some((e) => e.handler === handler && cc.isValid(e.target) && e.target.getComponent(cc.js._getClassById(e._componentId) || e.component));
    },
    // The page buttons of Tam Hoa's list as the patch V-TH-2 makes them: calling the popup's own class.
    mendPages() {
      const list = this.all('DWPopupPlayerList').find((l) => this.seen(l.node));
      const events = list ? list.node.getComponentsInChildren(cc.Button).flatMap((b) => b.clickEvents).filter((e) => /^onCLick(Next|Pre)Page$/.test(e.handler)) : [];
      for (const e of events) e._componentId = cc.js._getClassId(list.constructor);
      return events.length;
    },
    // Tam Hoa's table as the client draws it: who has bet and how much (DWController.updateBetInfo, 11007), the lines of its chat
    // (DWChatController: rows of a name and its words); and the names of its list of players while that is open (DWPopupPlayerList).
    tamHoaRoom() {
      const c = this.all('DWController')[0];
      const chat = this.all('DWChatController')[0];
      const list = this.all('DWPopupPlayerList').find((l) => this.seen(l.node));
      if (!c || !chat) return null;
      return {
        list: list ? { page: list.page, pages: list.totalPage } : null,
        bettors: Number.parseInt(c.totalPlayerBetted.string, 10) || 0,
        staked: c.totalBetMoney.node.parent.active ? c.totalBetMoney.string : '',
        lines: chat._listChatItem.filter((x) => x.active && x.userName.string).map((x) => `${x.userName.string}${x.chat.string.trim()}`),
        players: this.all('DWPopupPlayerListItem').filter((x) => this.seen(x.node) && x.lbName.string).map((x) => ({ name: x.lbName.string, money: x.lbMoney.string })),
      };
    },
    // Tam Hoa's rules in the popup the game holds itself (DWPopupFAQRemote): the pages it took in from the portal, and whether the one drawn is
    // whole inside the part the popup shows (the sprite keeps the picture's own size, a mask cuts what is outside).
    tamHoaRules() {
      const p = this.all('DWPopupFAQRemote').find((x) => this.seen(x.node));
      if (!p) return null;
      const image = p.contentImage.node;
      const [drawn, shown] = [image, image.parent].map((n) => n.getBoundingBoxToWorld());
      return {
        pages: (p.faqContents || []).length, drawn: Boolean(p.contentImage.spriteFrame) && this.seen(image), failed: p.nodeLoadingFail.active, arrows: p.arrowLeft.active || p.arrowRight.active,
        size: [image.width, image.height],
        whole: drawn.xMin >= shown.xMin - 0.5 && drawn.xMax <= shown.xMax + 0.5 && drawn.yMin >= shown.yMin - 0.5 && drawn.yMax <= shown.yMax + 0.5,
      };
    },
    // The first room open to the whole house in Xóc Đĩa's list (Mu >= 1000; the client lists them first), pressed as a tap presses its row.
    pressRow() {
      const cell = this.all('TableCellRoomXocDia').filter((c) => c.isValid && this.seen(c.node) && c.data && c.data.Mu >= 1000 && c.data.rid > 0).sort((a, b) => a.index - b.index)[0];
      const button = cell && cell.node.getComponent(cc.Button);
      return button ? { at: `row ${cell.index}, room ${cell.data.rid}`, pressed: this.press(button) } : null;
    },
    lobbyFace() { const gp = this.manager('GamePlayManager'); return gp ? gp.avaURL : null; },
    // The button of a card table's turn: the cheapest that goes on. What the client shows is what may be pressed: Xì Tố's two choices of the
    // card to turn up, its and Liêng's Xem and Theo (shown at his own turn only), Mậu Binh's "Xếp xong", Cào Rùa's "Lật tất cả".
    playTurn() {
      for (const handler of ['chonLaBaiTay', 'onXemClick', 'onBtnXemClicked', 'onTheoClick', 'onBtnTheoClicked', 'onClickedXepXongBtn', 'buttonFlipAllCardClick']) if (this.press(this.buttonWith(handler))) return handler;
      return this.playCard();
    },
    // Phỏm and Catte: a card of his tapped as a finger taps it (GameCardSprite.onCardClicked), then the button on it - one step a call. Phỏm: draw
    // from the pack; "Hạ" when the client offers it, with the cards it picked itself; then play any card (none was eaten, so any may go). Catte:
    // the first card the client lets him play, else one laid face down.
    playCard() {
      const phom = this.all('PhomController')[0];
      const catte = this.all('CatteController')[0];
      const draw = phom && this.buttons().find((b) => b.node.name === 'BtnRutBai');
      if (draw) return this.press(draw) ? 'onBtnRutBai' : null;
      if (phom && this.press(this.buttonWith('onBtnHaPhom'))) return 'onBtnHaPhom';
      const his = phom ? this.buttonWith('onBtnDanhBai') : catte && [catte.btnDanhBai, catte.btnTrungBai].some((b) => b && this.seen(b.node));
      if (!his) { this.tapped = []; return null; }
      const cards = (phom ? phom.myCardSet.listCardNodes : catte._thisPlayerView.cards).filter((c) => c.isAllowClick && c.node.activeInHierarchy);
      const up = phom ? phom.myCardSet.getCardSelected() : catte.getBaiDangDuocChon();
      const left = cards.filter((c) => !this.tapped.includes(c.serverCode));
      if (up !== null) {
        for (const handler of phom ? ['onBtnDanhBai'] : left.length > 0 ? ['onclickDanhBai', 'onclickTrungBai'] : ['onclickDanhBai', 'onclickTrungBai', 'onClickThiepBai']) {
          if (this.press(this.buttonWith(handler))) { this.tapped = []; return handler; }
        }
      }
      const next = left[0];
      if (next) { this.tapped.push(next.serverCode); next.onCardClicked(); }
      return null;
    },
    tapped: [],
    // What is said at a card table as the client draws it, gathered from now on: the bubble at a seat (PlayerView.showChat, five seconds of
    // it), by whose seat it is. `up`: the bubbles there now.
    listen() {
      this.heard = new Map();
      clearInterval(this.listening);
      this.listening = setInterval(() => {
        const table = this.all('GameController')[0];
        this.up = 0;
        for (const [uid, view] of Object.entries((table && table.AllPlayers) || {})) {
          const bubble = view && view.bubbleChat;
          if (!bubble || !cc.isValid(bubble.node) || !this.seen(bubble.node) || bubble.node.scale < 0.9 || !bubble.label.string) continue;
          this.up++;
          this.heard.set(`${uid} ${bubble.label.string}`, { uid, line: bubble.label.string });
        }
      }, 200);
    },
    talk() { return { up: this.up || 0, heard: [...(this.heard || new Map()).values()] }; },
    // The lines the last snapshot of his table gave the client (202 `cH`, GameController.listChatHistory). It draws none of them: the box
    // "Tán gẫu" of a card table carries no ChatController (ChatInGamePopup.prefab), its talk is read in the bubbles alone. Null off a table.
    tableLines() {
      const table = this.all('GameController')[0];
      return table && (table.players || []).length > 0 ? (table.listChatHistory || []).map((l) => l.mgs) : null;
    },
    // Keno's room as the client draws it: the tickets of its tab "Cược mới" (KenoController.addVecuocOnChat) and the lines of its tab "Chat"
    // (ChatKenoController.loadChat: thirty rows, the empty ones not told yet).
    kenoRoom() {
      const c = this.all('ChatKenoController')[0];
      if (!c) return null;
      const text = (row, name) => row.getChildByName('line1').getChildByName(name).getComponent(cc.Label).string;
      return {
        tickets: c.parentContentTong.children.filter((n) => n.active).map((row) => ({ who: text(row, 'User'), money: text(row, 'Money'), gate: text(row, 'Type') })),
        lines: c.chatArray.filter((x) => x.node.active && x.username.string).map((x) => x.content.string),
      };
    },
    // The shared ranking popup, opened as a game's own button opens it; Tam Hoa's own beside it (DWPopupBXH: rows of {fullname, total}).
    openBoard(opens, orientation) {
      const m = this.manager('CommonPrefabsManager');
      if (!m) return false;
      if (typeof opens === 'string') m.showPopupXepHangGameXDLiveV2(opens, null);
      else m.showPopupXepHangGame(opens, orientation);
      return true;
    },
    board() {
      const own = this.all('DWPopupBXH').find((x) => x.isValid && x.enabledInHierarchy);
      if (own) return { rows: own.lsItems.filter((r) => r.node.active && r.lbName.string).map((r) => ({ rank: r.lbIndex.string, name: r.lbName.string, won: r.lbMoney.string })) };
      const p = this.all('PopupXepHangGame').find((x) => x.isValid && x.enabledInHierarchy);
      if (!p) return null;
      const shown = (node) => Boolean(node && node.activeInHierarchy);
      return {
        gid: p.gameId,
        empty: shown(p.txtEmpty.node) ? p.txtEmpty.string : null,
        tabs: shown(p.nodeBoardInfo),
        jackpots: shown(p.nodeBoardLeft),
        date: shown(p.nodeSelectDateTime) ? p.lbTimeRequest.string : null,
        rows: p.listCachePoint.filter((r) => r.node.active).map((r) => ({ rank: r.txtRank.node.active ? r.txtRank.string : '', name: r.txtTenHienThi.string, won: r.txtTongPoint.string })),
      };
    },
    // The money every jackpot tile of the lobby was told, a tile of three labels all three; 0 where it was told nothing. `drawn`: its labels.
    // A key is the tile's id and the label's index: Tài Xỉu's two doors are labels of its tile too, its jackpot the one the jackpots' table
    // names. The client builds the tiles taken off the lobby as well, and shows them nowhere: left out.
    tileMoney() {
      const lobby = this.cls('LobbyViewController');
      const l = lobby && lobby.Instance;
      const config = this.manager('GameConfigManager');
      const own = window.__require('JackpotConfigManager').JackpotConfigManager;
      const table = own && own.jackpotConfig && own.jackpotConfig.jackpots;
      if (!l || !l.mapMiniGameJackPotLobby || !config || !table) return null;
      const threes = [...l.mapMiniGameJackPotLobby].map(([key, j]) => ({ key, told: [...j.listMoney], drawn: j.labels.map((x) => x.string) }));
      const ones = [...l.mapSingleJackPotLobby].map(([key, label]) => ({ key, told: [l.mapJackPotOldValue.get(key) || 0], drawn: [label.string] }));
      const tiles = [...threes, ...ones].map(({ key, ...money }) => ({ tile: key.slice(0, -1), index: key.slice(-1), ...money }));
      return tiles.filter((t) => !config.listremoveGames.includes(t.tile) && (!table[t.tile] || (table[t.tile].indexKey || '0') === t.index));
    },
    moneyOf(component, label) { const c = this.all(component)[0]; return c && c[label] ? c[label].string : null; },
    words() { const s = this.scene(); return s ? s.getComponentsInChildren(cc.Label).filter((l) => this.seen(l.node) && l.string && l.string.trim()).map((l) => l.string.trim()).slice(0, 80) : []; },
  };
  window.__look = h;
  const hook = () => {
    if (!window.cc || typeof cc._throw !== 'function') { setTimeout(hook, 50); return; }
    const thrown = cc._throw;
    cc._throw = function lookThrown(error) {
      try { window.__lookThrown(String((error && error.stack) || error).split('\n').slice(0, 4).join(' | ')); } catch (e) { /* closing */ }
      return thrown.apply(this, arguments);
    };
  };
  hook();
  document.addEventListener('securitypolicyviolation', (e) => { try { window.__lookThrown(`CSP ${e.violatedDirective} ${e.blockedURI}`); } catch (x) { /* closing */ } });
}

// ------------------------------------------------------------------------------------------------ a game
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const state = (page) => ev(page, () => window.__look?.state() ?? null).catch(() => null);

async function logIn(page) {
  await page.goto(cfg.base);
  let pressedAt = 0;
  const popup = await until(async () => {
    const s = await state(page);
    if (s?.loginSeen && await ev(page, () => window.__look.captchaToken()).catch(() => null)) return s;
    if (s && Date.now() - pressedAt > 5_000 && await ev(page, () => window.__look.pressLogin()).catch(() => false)) pressedAt = Date.now();
    return null;
  }, 150_000);
  if (!popup) return false;
  await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const captcha = answerOf(await ev(page, () => window.__look.captchaToken()));
  await ev(page, ([u, p, c]) => window.__look.logIn(u, p, c), [cfg.username, cfg.password, captcha]);
  return Boolean(await until(async () => { const s = await state(page); return s?.loggedIn && s.lobby; }, 90_000));
}

// A bet by the client's own buttons (null when none could be laid), the books' positions, and the label the client shows its wallet on.
const BETS = {
  602: {
    lay: (page) => until(() => ev(page, () => window.__look.betTamHoa()), 60_000, 200),
    positions: 'game.tamhoa_round_player',
    label: ['DWController', 'lbMoneyUser'],
  },
  2415: {
    lay: async (page) => {
      if (!await until(() => ev(page, () => window.__look.kenoDoor()), 100_000, 300)) return null;
      await page.waitForTimeout(900);
      if (!await ev(page, () => window.__look.pressCall('onClickPlus10'))) return null;
      await page.waitForTimeout(400);
      return await until(() => ev(page, () => window.__look.pressCall('onClickDatCuoc')), 5_000) ? { amount: 10_000 } : null;
    },
    positions: 'game.keno_twenty_of_eighty_round_player',
    label: ['KenoController', 'balanceLb'],
  },
};

async function betOnce(page, { lay, positions, label }, shot, step) {
  const before = gold();
  const row = () => query(`SELECT round_id || ' ' || stake || ' ' || coalesce(returned::text, '-') FROM ${positions} WHERE player_id = ${playerId} ORDER BY round_id DESC LIMIT 1`).split(' ');
  // A press in a round's last second reaches the server after the close and is refused, as any player's is: the next round is bet then.
  let laid = null;
  let booked = null;
  let presses = 0;
  for (; booked === null && presses < 3 && gold() === before; presses++) {
    if ((laid = await lay(page)) === null) break;
    booked = await until(() => { const r = row(); return r.length === 3 ? r : null; }, 10_000, 500);
    if (booked === null) await page.waitForTimeout(5_000);
  }
  const after = gold();
  await shot('bet-laid');
  if (!step('a bet by the client\'s own buttons: in the books, off the wallet', laid !== null && booked !== null && Number(booked[1]) === laid.amount && after === before - laid.amount,
    { laid, booked, presses, before, after })) return false;
  const paid = await until(() => { const r = row(); return r[0] === booked[0] && r[2] !== '-' ? r : null; }, 120_000, 1_000);
  const shown = await until(async () => { const text = await ev(page, ([c, l]) => window.__look.moneyOf(c, l), label); return digits(text) === gold() ? text : null; }, 20_000, 500);
  await shot('bet-settled');
  return step('its round settled: the wallet what the books say, the client\'s own label the same', paid !== null && shown !== null && gold() === before - Number(paid[1]) + Number(paid[2]),
    { paid, ledger: gold(), label: await ev(page, ([c, l]) => window.__look.moneyOf(c, l), label) });
}

// What a game's guests do on screen, on the tab that shows it: never a row of theirs in the books.
const GUESTS = {
  602: async (page, shot, step) => {
    const room = () => ev(page, () => window.__look.tamHoaRoom()).catch(() => null);
    const press = (handler) => ev(page, (h) => window.__look.pressCall(h), handler);
    const full = await until(async () => { const r = await room(); return r && r.bettors >= 5 && digits(r.staked) > 0 && r.lines.length >= 3 ? r : null; }, 150_000, 500);
    await shot('guests');
    const opened = await press('onClickedShowMenuBtn');
    await page.waitForTimeout(600);
    const asked = await press('onClickedPlayerListBtn');
    const listed = await until(async () => { const r = await room(); return r && r.players.length >= 5 ? r.players : null; }, 15_000, 500);
    await page.waitForTimeout(800);
    await shot('guests-players');
    // The list to its last page and one back: the client counts its pages by the rows it draws, and cannot leave an empty one. Up to the build
    // *-2812c its two page buttons call Hắc Hồng's class and do nothing (docs/cong/go88/HOP-DONG-TAM-HOA.md §12, TH6): there they are pressed as
    // the patch V-TH-2 makes them, and the step says so.
    const turned = [];
    const mended = await ev(page, () => window.__look.answers('onCLickNextPage')) ? 0 : await ev(page, () => window.__look.mendPages());
    const turn = async (handler, by) => {
      const from = await room();
      const pressed = await press(handler);
      const to = await until(async () => { const r = await room(); return r?.list?.page === from.list.page + by && r.players.length > 0 && r.players[0].name !== from.players[0].name ? r : null; }, 8_000, 250);
      const now = to ?? await room();
      turned.push(`${to ? '' : `stuck (pressed ${pressed}, was ${from.list.page}/${from.list.pages} ${from.players[0].name}) at `}${now?.list?.page}/${now?.list?.pages}: ${now?.players.length} from ${now?.players[0]?.name}`);
      return to;
    };
    let at = await room();
    while (at?.list && at.list.page < at.list.pages && turned.length < 20) at = await turn('onCLickNextPage', 1);
    const last = at;
    if (last?.list?.page > 1) at = await turn('onCLickPrePage', -1);
    const leafed = last?.list?.pages > 1 && last.list.page === last.list.pages && at !== null && at.players.length === 24;
    await press('onCloseClicked');
    await page.waitForTimeout(800);
    await press('onClickedShowMenuBtn');
    await page.waitForTimeout(600);
    const help = await press('onClickedFAQBtn');
    const rules = await until(async () => { const r = await ev(page, () => window.__look.tamHoaRules()).catch(() => null); return r?.drawn || r?.failed ? r : null; }, 15_000, 250);
    await page.waitForTimeout(600);
    await shot('rules');
    await press('onCloseClicked');
    const ruled = step('its rules: the one page the portal serves, whole inside the popup, no arrow to a page that is not there',
      Boolean(help) && rules !== null && !rules.failed && rules.pages === 1 && rules.whole && !rules.arrows, { help, ...rules });
    const strangers = Number(query(`SELECT count(*) FROM game.tamhoa_round_player WHERE player_id <> ${playerId}`));
    return ruled && step('its guests: bets beside his, names in the list of players, lines in the chat, no row of theirs in the books',
      full !== null && Boolean(opened) && Boolean(asked) && listed !== null && leafed && strangers === 0,
      { bettors: full?.bettors, staked: full?.staked, lines: full?.lines, players: listed?.length, some: listed?.slice(0, 5), turned, deadPageButtonsMended: mended, strangers, ...(full ? {} : { room: await room() }) });
  },
  2415: async (page, shot, step) => {
    const room = () => ev(page, () => window.__look.kenoRoom()).catch(() => null);
    const full = await until(async () => { const r = await room(); return r && r.tickets.length >= 5 && r.lines.length >= 2 ? r : null; }, 150_000, 1_000);
    for (const [handler, name] of [['onClickTongTab', 'tickets'], ['onClickChatTab', 'chat']]) {
      await ev(page, (h) => window.__look.pressCall(h), handler);
      await page.waitForTimeout(1_200);
      await shot(`guests-${name}`);
    }
    const strangers = Number(query(`SELECT count(*) FROM game.keno_twenty_of_eighty_round_player WHERE player_id <> ${playerId}`));
    return step('its guests: tickets on "Cược mới", lines in the chat, no row of theirs in the books', full !== null && strangers === 0,
      { ...(full ?? await room() ?? {}), strangers });
  },
};

// Every coin of his: the wallet, the safe and the chips he sits with (kinds 1 to 3) - an account of the house may carry the same owner's number.
const allHis = () => Number(query(`SELECT coalesce(sum(balance), 0) FROM ledger.account WHERE owner_id = ${playerId} AND kind IN (1, 2, 3)`));
async function playHands(page, game, shot, step, started) {
  const pressed = [];
  const rounds = () => json(`SELECT coalesce(jsonb_agg(jsonb_build_object('round', r.id, 'net', s.net, 'turns', s.turns, 'machine', s.machine_turns) ORDER BY r.id), '[]')
      FROM game.card_round_seat AS s JOIN game.card_round AS r ON r.id = s.round_id
     WHERE s.player_id = ${playerId} AND r.game_id = ${game} AND r.status = 2`);
  const own = (list) => list.some((r) => r.turns > r.machine);
  let pictures = 0;
  let list = [];
  const deadline = Date.now() + 240_000;
  while (Date.now() < deadline) {
    const how = await ev(page, () => window.__look.playTurn()).catch(() => null);
    if (how) {
      pressed.push(how);
      await page.waitForTimeout(700);
      if (pictures < 4) await shot(`turn-${++pictures}`);
    }
    await page.waitForTimeout(400);
    if (pressed.length > 0 && own(list = rounds())) break;
  }
  await shot('played');
  const net = list.reduce((sum, r) => sum + r.net, 0);
  // A round may be running again already: its hold is his money still, on another account of his own.
  const now = await until(() => (allHis() === started + rounds().reduce((sum, r) => sum + r.net, 0) ? allHis() : null), 30_000, 1_000);
  return step('his turns played by the client\'s own buttons, a round settled with them, his coins what his rounds gave and took', own(list) && now !== null,
    { pressed, rounds: list, net, started, his: allHis() });
}

const QUICK_JOIN = 'quick|choingay|choinhanh|playnow|btnChoi';
const seatsAt = (game) => Number(query(`SELECT count(*) FROM game.card_seat AS s JOIN game.card_table AS t ON t.id = s.table_id
     WHERE s.player_id = ${playerId} AND s.left_at IS NULL AND t.game_id = ${game}`));
// The quick join seats him at the highest stake his wallet reaches, so one lost round can leave him short of the next: the table asks him out,
// and he sits down again by the button he came by - at a table of its own talk, so `said` starts again.
async function seated(page, game, said) {
  if (seatsAt(game) > 0) return;
  said.length = 0;
  await ev(page, () => window.__look.listen()).catch(() => null);
  await ev(page, (words) => window.__look.pressOffer(words), QUICK_JOIN).catch(() => null);
  await page.waitForTimeout(8_000);
}
const byBots = (lines) => lines.filter((l) => l.uid !== playerId);
// The bots beside him talk (docs/THIET-KE-BOT-GAME-BAI.md §13): lines of theirs told to his page, each drawn in the bubble at its own seat; none
// of them the client hides (CheckContentChatInvalid.ts), none longer than a player's box takes.
async function hearsTheTable(page, game, said, shot, step) {
  const others = async () => byBots((await ev(page, () => window.__look.talk())).heard);
  await until(async () => {
    await seated(page, game, said);
    return (await others()).length >= 3 && (await ev(page, () => window.__look.talk())).up > 0;
  }, 90_000, 500);
  await shot('talk');
  await page.waitForTimeout(1_500);
  const heard = await others();
  const told = byBots(said);
  const strange = heard.filter((h) => !told.some((t) => t.uid === h.uid && t.line === h.line));
  return step('the bots beside him talk: their lines in the bubbles at their seats, as they were told', heard.length >= 3 && strange.length === 0 && told.every((t) => t.line.length <= 40),
    { drawn: heard.length, told: told.length, by: new Set(heard.map((h) => h.uid)).size, lines: heard.map((h) => h.line), strange });
}
// His page loaded again while he sits at the table: the client signs itself in again (it keeps the sign-in) and goes straight back to the table,
// whose snapshot holds the lines last said there.
async function backAtTheTable(page, game, said, shot, step) {
  await until(async () => {
    await seated(page, game, said);
    return byBots(said).length >= 3;
  }, 60_000, 500);
  const kept = byBots(said).slice(-3).map((t) => t.line);
  await page.goto(cfg.base);
  const given = await until(async () => {
    const lines = await ev(page, () => window.__look.tableLines()).catch(() => null);
    return lines?.length > 0 ? lines : null;
  }, 60_000, 250);
  await page.waitForTimeout(1_500);
  await shot('back');
  return step('his page loaded again: back at the table, the lines last said there given to it', given !== null && kept.length === 3 && kept.every((line) => given.includes(line)),
    { given: given?.slice(-5), of: given?.length, kept, seats: seatsAt(game) });
}
// A card table's chat lines as its frames told them (102).
function gatherTalk(told, payload) {
  if (typeof payload !== 'string' || !payload.includes('"cmd":102')) return;
  try {
    const body = JSON.parse(payload).at(-1);
    if (body?.cmd === 102 && typeof body.mgs === 'string') told.push({ uid: String(body.uid), line: body.mgs });
  } catch { /* another frame */ }
}

// The faces the frames of a table gave its people: whatever carries a person's `uid` with an `a` beside it (202, 200, 915), however deep.
function gatherFaces(faces, payload) {
  if (typeof payload !== 'string' || !payload.includes('"uid"')) return;
  let frame = null;
  try { frame = JSON.parse(payload); } catch { return; }
  const walk = (node) => {
    if (node === null || typeof node !== 'object') return;
    if (typeof node.uid === 'string' && typeof node.a === 'string') faces.set(node.uid, (faces.get(node.uid) ?? new Set()).add(node.a));
    Object.values(node).forEach(walk);
  };
  walk(frame);
}
const FACE = /^Avatar[1-5]?[0-9]$/;
// At a card table he is never alone (the run's bots); a house game's table may be his only.
async function facesAgree(page, faces, picked, seated, step) {
  const expected = `Avatar${picked === null ? Number(playerId) % 60 : picked - 1}`;
  const lobby = await ev(page, () => window.__look.lobbyFace());
  const his = [...(faces.get(playerId) ?? [])];
  const others = [...faces].filter(([uid]) => uid !== playerId).map(([uid, seen]) => [uid, [...seen]]);
  return step('one face a person: his at the table the lobby\'s, everyone else one of the atlas', his.length === 1 && his[0] === expected && lobby === expected
    && (others.length > 0 || !seated) && others.every(([, seen]) => seen.length === 1 && FACE.test(seen[0])), { picked, expected, lobby, his, others: Object.fromEntries(others) });
}

// Out by the client's own back button and its popup's exit, pressed once: in the middle of a round the client leaves when the round ends, and
// a second press takes that back. He plays his turns until it does: left to their clocks they make a round of Phỏm last minutes. A seat kept is
// where the next sign-in lands, not the lobby.
async function leaveTable(page, game, said, shot, step) {
  await seated(page, game, said);
  const had = seatsAt(game);
  const back = await until(() => ev(page, () => window.__look.pressCall('onBackClick')), 20_000, 500);
  await page.waitForTimeout(1_000);
  const exit = await until(() => ev(page, () => window.__look.pressCall('onClickExit')), 10_000, 500);
  const left = await until(async () => {
    if (seatsAt(game) === 0) return true;
    await ev(page, () => window.__look.playTurn()).catch(() => null);
    return false;
  }, 240_000, 1_000);
  await page.waitForTimeout(4_000);
  await shot('left');
  return step('out by the client\'s own back button: the seat left in the books', had === 1 && back === true && exit === true && Boolean(left),
    { had, back, exit, seats: seatsAt(game), state: await state(page) });
}

const launch = () => chromium.launch({
  headless: env.E2E_HEADED !== '1',
  executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
  args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
});
// The portal's page: what it threw, the sockets it opened and what was refused it kept in the lists given.
async function portalPage(browser, { errors, sockets, refused, started, onFrame }) {
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  context.on('weberror', (e) => errors.push(String(e.error().stack ?? e.error().message).split('\n').slice(0, 4).join(' | ').slice(0, 500)));
  await context.exposeBinding('__lookThrown', (_, text) => errors.push(text));
  await context.addInitScript(installHelpers);
  const page = await context.newPage();
  page.on('websocket', (ws) => {
    const socket = { path: new URL(ws.url()).pathname, atMs: Date.now() - started, closedAtMs: null, frames: 0 };
    sockets.push(socket);
    ws.on('framereceived', ({ payload }) => { socket.frames++; onFrame?.(payload); });
    ws.on('close', () => { socket.closedAtMs = Date.now() - started; });
  });
  page.on('response', (r) => { if (r.status() >= 400) refused.push(`${r.status()} ${new URL(r.url()).pathname}`); });
  return page;
}
const stepsOf = (told, label) => (name, ok, detail) => { told.steps.push({ name, ok, detail }); console.log(`${ok ? 'PASS' : 'FAIL'} ${label} ${name} — ${JSON.stringify(detail)}`); return ok; };

// ------------------------------------------------------------------------------------------------ the rankings
const ROWS = 20;
async function lookAtBoards() {
  const errors = [];
  const sockets = [];
  const refused = [];
  const told = { game: 'boards', steps: [], sockets, errors, refused };
  const step = stepsOf(told, 'boards');
  const browser = await launch();
  try {
    const page = await portalPage(browser, { errors, sockets, refused, started: Date.now() });
    const shot = (name) => page.screenshot({ path: path.join(cfg.artifacts, `board-${cfg.portal}-${name}.png`) }).catch(() => {});
    const board = () => ev(page, () => window.__look.board()).catch(() => null);
    // The racers go by the bot settings the migrations wrote, in force a minute and a half after them.
    const inForce = await until(() => query('SELECT now() >= max(effective_at) FROM game.bot_settings_version') === 't', 150_000, 2_000);
    if (!step('the bot settings in force, logged in', Boolean(inForce) && await logIn(page), { state: await state(page) })) { await shot('not-in'); return false; }
    await page.waitForTimeout(2_000);
    const before = { errors: errors.length, refused: refused.length };

    // One ask of the popup: what the server answered, and what the client drew of it.
    const ask = async (press) => {
      const coming = page.waitForResponse((r) => /^\/api\/history\/(ranking\/)?top/.test(new URL(r.url()).pathname), { timeout: 20_000 }).catch(() => null);
      const pressed = await press();
      const response = pressed ? await coming : null;
      if (response === null) return { pressed: Boolean(pressed), ok: false };
      const url = new URL(response.url());
      const rows = ((await response.json().catch(() => null))?.data ?? []).map((r) => [r.fullname, r.game_winlost ?? r.total]);
      const drawn = await until(async () => {
        const b = await board();
        return b && b.rows.length === rows.length && b.rows.every((r, i) => r.name === rows[i][0] && digits(r.won) === rows[i][1] && (i < 3 || r.rank === String(i + 1))) ? b : null;
      }, 10_000, 200);
      const people = rows.length === ROWS && new Set(rows.map(([name]) => name)).size === ROWS
        && rows.every(([name, won], i) => name.trim() !== '' && Number.isSafeInteger(won) && won > 0 && (i === 0 || won <= rows[i - 1][1]));
      return { asked: `${url.pathname.replace('/api/history/', '')}${url.search}`, status: response.status(), rows, people, drawn: drawn !== null, now: drawn ?? await board(), ok: people && drawn !== null };
    };
    const press = (handler) => () => until(() => ev(page, (h) => window.__look.pressCall(h), handler), 5_000, 200);
    const told1 = ({ asked: what, status, rows, people, drawn, now, ok: good }) => ({ asked: what, status, rows: rows?.length, first: rows?.[0], last: rows?.at(-1), ...(good ? {} : { people, drawn, now }) });

    const seen = new Map();
    let all = true;
    for (const [i, { opens, name, tabs, jackpots, dated, wins, orientation, sameAs }] of BOARDS.entries()) {
      const asks = [await ask(() => ev(page, ([o, w]) => window.__look.openBoard(o, w), [opens, orientation]))];
      const shown = asks[0].now ?? {};
      await page.waitForTimeout(500);
      await shot(`${String(i + 1).padStart(2, '0')}-${opens}`);
      const dressed = shown.tabs === Boolean(tabs) && shown.jackpots === Boolean(jackpots) && Boolean(shown.date) === Boolean(dated);
      if (wins === false) asks[0].ok = asks[0].status === 200 && asks[0].rows.length === 0 && Boolean(shown.empty);
      if (tabs) {
        if (jackpots) {
          asks.push(await ask(press('onClickSanHu')), await ask(press('onClickNgay')));
          await page.waitForTimeout(500);
          await shot(`${String(i + 1).padStart(2, '0')}-${opens}-jackpots`);
        }
        if (wins !== false) asks.push(...(jackpots ? [await ask(press('onClickTongThang'))] : [await ask(press('onClickNgay'))]));
      }
      if (dated) asks.push(await ask(press('onShowRankNormalPrevClick')));
      // By rank: a game's two tabs may name the same people. On a Monday its day is its week: one row of the list a tab.
      for (const one of asks) if (!sameAs && one.rows?.length) seen.set(`${name}${one.asked.includes('top-jp') ? ', jackpots' : ''}`, one.rows.map(([who]) => who).join());
      const closed = await press('onClickClose')() && await until(async () => await board() === null, 5_000, 200);
      all = step(`${name}: its people on every tab, drawn as sent`, dressed && asks.every((one) => one.ok) && Boolean(closed),
        { asks: asks.map(told1), tabs: shown.tabs, jackpots: shown.jackpots, date: shown.date, closed: Boolean(closed) }) && all;
    }

    openSwitch(602);
    await until(() => ev(page, () => window.__look.openGame('vgmn_89')).catch(() => null), 30_000, 1_000);
    const menu = await until(() => ev(page, () => window.__look.pressCall('onClickedShowMenuBtn')).catch(() => null), 30_000, 500);
    await page.waitForTimeout(600);
    const tamHoa = await ask(press('onClickedBXHBtn'));
    await page.waitForTimeout(800);
    await shot('602');
    seen.set('Tam Hoa', tamHoa.rows?.map(([who]) => who).join());
    all = step('Tam Hoa: its people on its own popup, drawn as sent', Boolean(menu) && tamHoa.ok, told1(tamHoa)) && all;

    all = step('no two boards alike', new Set(seen.values()).size === seen.size, { boards: seen.size, kinds: new Set(seen.values()).size }) && all;
    return step('no uncaught error, nothing refused', errors.length === before.errors && refused.length === before.refused,
      { errors: errors.slice(before.errors, before.errors + 5), count: errors.length - before.errors, refused: refused.slice(before.refused, before.refused + 8) }) && all;
  } finally {
    results.push(told);
    await browser.close();
  }
}

// ------------------------------------------------------------------------------------------------ the lobby's jackpots
async function lookAtLobby() {
  const errors = [];
  const sockets = [];
  const refused = [];
  const told = { game: 'lobby', steps: [], sockets, errors, refused };
  const step = stepsOf(told, 'lobby');
  // Every game this portal may ever open: the ones of Sunwin alone stay shut (docs/cong/README.md).
  query('UPDATE game.game_switch SET open = true WHERE game_id NOT IN (1, 2, 4, 5, 7, 8, 400, 407, 420)');
  const browser = await launch();
  try {
    const page = await portalPage(browser, { errors, sockets, refused, started: Date.now() });
    const signedIn = await logIn(page);
    if (!step('logged in', signedIn, signedIn ? {} : await state(page))) return false;
    const served = (tiles) => tiles.filter((t) => !NO_WIRE.includes(t.tile));
    const full = (t) => t.told.every((money) => money > 0) && t.drawn.every((label, i) => digits(label) === t.told[i]);
    const read = () => ev(page, () => window.__look.tileMoney()).catch(() => null);
    const all = await until(async () => { const tiles = await read(); return tiles?.length && served(tiles).every(full) ? tiles : null; }, 90_000, 1_000);
    const tiles = all ?? await read() ?? [];
    await page.screenshot({ path: path.join(cfg.artifacts, `lobby-${cfg.portal}.png`) }).catch(() => {});
    const three = served(tiles).filter((t) => t.told.length === 3).length;
    // Seen, not only not complained of: a dozen tiles of three labels at the least, and two known to draw one.
    return step('every jackpot tile of the lobby is told its money, and draws what it was told', Boolean(all) && three >= 12 && ['ktf_1999', 'vgmn_100'].every((id) => tiles.some((t) => t.tile === id)),
      { tiles: tiles.length, ofThree: three, empty: served(tiles).filter((t) => !full(t)), noWire: tiles.filter((t) => NO_WIRE.includes(t.tile)).map((t) => t.tile),
        money: Object.fromEntries(tiles.map((t) => [t.tile, t.told.join(' ')])) });
  } finally {
    results.push(told);
    await browser.close();
  }
}

async function look({ game, tile, room, row, people, hands = true }, picked) {
  const errors = [];
  const sockets = [];
  const refused = [];
  const faces = new Map();
  const said = [];
  const started = Date.now();
  const browser = await launch();
  const told = { game, tile, steps: [], sockets, errors, refused };
  const step = stepsOf(told, game);
  try {
    const page = await portalPage(browser, { errors, sockets, refused, started, onFrame: (payload) => { gatherFaces(faces, payload); gatherTalk(said, payload); } });
    const shot = (name) => page.screenshot({ path: path.join(cfg.artifacts, `look-${cfg.portal}-${game}-${name}.png`) }).catch(() => {});
    query(`UPDATE identity.player SET avatar_id = ${picked ?? 'NULL'} WHERE id = ${playerId}`);
    const signedIn = await logIn(page);
    if (!signedIn) await shot('not-in');
    if (!step('logged in', signedIn, signedIn ? {} : await state(page))) return false;
    await page.waitForTimeout(2_000);
    const before = { errors: errors.length, sockets: sockets.length, refused: refused.length };
    const hisBefore = allHis();
    const opened = await until(() => ev(page, (id) => window.__look.openGame(id), tile).catch(() => null), 30_000, 1_000);
    await page.waitForTimeout(12_000);
    const first = await state(page);
    await shot('opened');
    const offers = await ev(page, () => window.__look.offers()).catch(() => []);
    if (!step('in from its tile', Boolean(opened), { opened, scene: first?.scene, lobby: first?.lobby, offers: offers.slice(0, 40) })) return false;
    if (room || row) {
      const joined = row ? await until(() => ev(page, () => window.__look.pressRow()), 20_000, 1_000)
        : await ev(page, (words) => window.__look.pressOffer(words), QUICK_JOIN);
      await page.waitForTimeout(8_000);
      await shot('table');
      if (!step(row ? 'from the list to a room by its row' : 'from the room to a table by the client\'s own quick join', joined?.pressed === true, { joined, scene: (await state(page))?.scene, offers: (await ev(page, () => window.__look.offers())).slice(0, 40) })) return false;
    }
    if (room) await ev(page, () => window.__look.listen());
    const played = BETS[game] ? await betOnce(page, BETS[game], shot, step) : room && hands ? await playHands(page, game, shot, step, hisBefore) : true;
    const peopled = GUESTS[game] ? await GUESTS[game](page, shot, step) : room ? await hearsTheTable(page, game, said, shot, step) && await backAtTheTable(page, game, said, shot, step) : true;
    const standing = Date.now() - started;
    const live = () => sockets.filter((s) => s.closedAtMs === null).length;
    const had = live();
    const opens = sockets.length;
    for (let i = 1; i <= 3; i++) {
      await page.waitForTimeout(SECONDS * 1_000 / 3);
      await shot(`stands-${i}`);
    }
    const closed = sockets.filter((s) => s.closedAtMs !== null && s.closedAtMs >= standing);
    const words = await ev(page, () => window.__look.words()).catch(() => []);
    const faced = people ? await facesAgree(page, faces, picked, Boolean(room), step) : true;
    const quiet = step(`it stands ${SECONDS} s: no socket closed, none opened again`, closed.length === 0 && sockets.length === opens && had > 0,
      { sockets: sockets.map((s) => ({ ...s })), closed: closed.length, opened: sockets.length - opens, words });
    const clean = step('no uncaught error, nothing refused', errors.length === before.errors && refused.length === before.refused,
      { errors: errors.slice(before.errors, before.errors + 5), count: errors.length - before.errors, refused: refused.slice(before.refused, before.refused + 8) });
    return (room ? await leaveTable(page, game, said, shot, step) : true) && played && peopled && faced && quiet && clean;
  } finally {
    results.push(told);
    await browser.close();
  }
}

const results = [];
let ok = true;
if (place) {
  try {
    ok = await PLACES[place]();
  } catch (error) {
    ok = false;
    console.log(`FAIL ${place} the flow stopped: ${String(error?.stack ?? error).slice(0, 600)}`);
  }
}
for (const [i, entry] of games.entries()) {
  openSwitch(entry.game);
  try {
    if (entry.ended && !await until(() => query(entry.ended) !== '0', 120_000, 1_000)) throw new Error('no round of it ended in two minutes');
    ok = await look(entry, i % 2 === 1 ? 37 : null) && ok;
  } catch (error) {
    ok = false;
    console.log(`FAIL ${entry.game} the flow stopped: ${String(error?.stack ?? error).slice(0, 600)}`);
  }
}
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-look-flow.json`), JSON.stringify({ portal: cfg.portal, ok, results }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-look-flow: ${results.filter((r) => r.steps.length > 0 && r.steps.every((s) => s.ok)).length} of ${place ? 1 : games.length} ${place ? `run of the ${place}` : 'games'}`);
process.exit(ok ? 0 : 1);
