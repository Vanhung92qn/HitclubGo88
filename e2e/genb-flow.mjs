#!/usr/bin/env node
// The gen B portal's client against the real server, end to end (Pha 2.1 + 2.2; docs/cong/go88/HOP-DONG-DANG-NHAP.md §1.5, §2, §3, §4): the
// patched Go88 or Hitclub web build, on the site e2e/genb-local.mjs makes (the door's routes, headers and CSP), in a phone's Chromium held
// landscape — the clients' 310 on a regained focus (GamePlayManager.onFocus) and their saved-password login (LoadingScene.onClickDangNhap)
// run on a phone only. Driven through the client's own components: the fields set on their cc.EditBox, a button pressed by running its
// prefab clickEvents and emitting its click, as cc.Button does for a tap. The captcha's answer is read from the test database by the
// SHA-256 of the token the client holds (identity.captcha, V575): the server has no other way in.
//
//   E2E_PHASE=closed  sign-up closed (production's switch):
//     1. boot: the profile, every URL on the site's origin; the login popup with a captcha image, 200 x 50, a data: URL
//     2. a wrong answer: code 203, the toast, a new image; the captcha spent
//     3. the right one: the lobby; card socket opened with ["jwt", handle]; LogIn accepted, cmd 100 and 104; the balance shown = the ledger's
//     4. a transfer in the ledger (worker e2e-transfer): cmd 317, the label follows
//     5. focus lost then regained: cmd 310 sent and answered with the ledger's balances
//     6. the page reloaded: back in the lobby through /api/user/verify, no login, no captcha
//     7. the login ended in the database (past its lifetime), found by the game host's sweep: [1,false,105,…] on BOTH sockets, then their
//        close (the portal lead's S1); the page's onTokenExpired, once: ONE popup, "Tài khoản đã bị đăng xuất" — the client's words for
//        it as for a kick (MiniGameNode.showPopupYouAreLogout: its t[2] is a string) — and MessageLogOut[2] its expiry words, which a kick
//        never leaves; its OK reloads the site (currDomain): the login popup with its image
//     8. condition 12: a stored session that ended, with a saved password and auto-login on: the session check 401, the session cleared,
//        the loading scene's login buttons (not stuck behind its loading); "Đăng nhập" ⇒ the login popup with a captcha image, any login
//        with the saved password answered 400 or 203
//     9. logged in again, then out from the user's popup: the socket's LogOut answered, /api/user/logout sent (the page's own navigation
//        drops its answer), the login revoked as signed out
//    10. sign-up while closed: the toast, no player made (COUNT unchanged)
//   E2E_PHASE=open    sign-up open: a new player through the sign-up popup's captcha reaches the lobby, its balance the sign-up grant
//   E2E_PHASE=cards   a round of Sâm (gid 2, 2002 in the books; card-table step B2, docs/cong/go88/THIET-KE-BAN-CHOI.md) played through the
//                     page's own buttons against a second seat on node's socket (genb-socket.mjs, E2E_USERNAME2): the lobby's Sâm tile, its
//                     300 of gid 2 (K8), quick play, the start button once the other seat is ready, "Không Sâm", cards picked and played or
//                     passed; halfway the page is reloaded and comes back to its seat by cmd 100's lr (202 re:true); the 701 on screen = the
//                     ledger, the round Settled, on the ledger only the two seats and the rake moved; no frame told the page a card of the
//                     other seat (K3)
// Every phase demands: no CSP violation (the page's securitypolicyviolation and the browser's own issues, CDP), no uncaught error, no request
// to another origin, no HTTP 5xx, every REST answer HTTP 200 (the client reads no body otherwise, §2.7). The first three excuse only the
// known defects of the one build KNOWN_DEFECTS names, by their exact signature, each only when it comes whole.
//   E2E_UNTIL=captcha  stop after step 1 (a build that cannot log in yet) · E2E_CHROME the browser (default the machine's Chrome) · E2E_HEADED=1
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { chromium, devices } from 'playwright';
import { cmd, genbSite, ledgerAccounts, movedAccounts, roundMoved, roundNet } from './genb-socket.mjs';

const env = process.env;
const cfg = {
  base: env.BASE_URL,
  phase: env.E2E_PHASE,
  portal: env.E2E_PORTAL,
  profilePath: env.E2E_PROFILE_PATH,
  pg: env.E2E_PG,
  psql: env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe',
  username: env.E2E_USERNAME,
  password: env.E2E_PASSWORD,
  artifacts: env.E2E_ARTIFACTS_DIR,
  workerDll: env.E2E_WORKER_DLL,
  appConnection: env.E2E_APP_CONNECTION,
};
// The second seat of the phase cards, on node's socket.
const second = { username: env.E2E_USERNAME2, password: env.E2E_PASSWORD2 };
if (Object.values(cfg).some((v) => !v) || !['closed', 'open', 'cards'].includes(cfg.phase) || (cfg.phase === 'cards' && (!second.username || !second.password))) {
  console.error('genb-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.origin = new URL(cfg.base).origin;
cfg.host = new URL(cfg.base).host;
// The build's commit (its build-info.json, read by genb-local.mjs): only a build named in KNOWN_DEFECTS has anything excused.
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
// The table of sha256 of the files the site serves (genb-local.mjs): an excuse that names a table holds on it alone.
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';
// The site's name is not on any DNS (genb-local.mjs): the browser maps it to where the site listens.
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);

// Known defects of ONE client build, excused by their exact signature only (the portal lead, 14/12): every other CSP violation, origin or
// uncaught error still fails, and a build of another commit has nothing excused. All are the client lane's to patch: REMOVE an entry when
// the next build carries the C1, C2 and C4 patches (C3 here is the client lane's C4; docs/NHAT-KY.md, B6).
const KNOWN_DEFECTS = {
  'hitclub a4589828e03ff884bc5aeede1fd1876cf9d5e499': {
    // C1: the trading app's default URL (T607/RMCTradingAppConfig.ts), fetched as the lobby opens; the door's CSP blocks it.
    blockedUrl: 'https://hit-exchange.sgame.us/exchange/api/v1/transaction?page=0&limit=2',
    // C2: LobbyViewController.sortTab sets y on a node cc.instantiate never made (its mapPrefabLobby has no "Icoline").
    error: "TypeError: Cannot set properties of null (setting 'y')",
    errorAt: 'sortTab',
    // C3 (the client lane's C4): PopupUserInfo.onLoad → layerSecurity.init → LayerUserSecurityEAuthen.getQRCode reads
    // GameConfigManager.eAuthenticator.info (T627/PopupUserInfo.ts:98, T627:126-128), null as no profile sends it (GCM:386).
    userPopupError: "TypeError: Cannot read properties of null (reading 'info')",
    userPopupErrorAt: 'getQRCode',
  },
};
// LD1, of the builds named here only (reported to the portal lead 14/12, for the login lane or the client lane to fix): after each USER_INFO,
// LoadingScene.onUserInfoRespone asks logDeviceURL + "?fg=…" when the key is not null (Go88 LS:642-645) — its default is "" (GCM:57), so
// a profile without the key has the page ask itself, and GameHTTPManager's onreadystatechange throws on JSON.parse of the release's
// index.html. Excused only whole: one page error of that signature per such answer (HTML under "/?fg="), at most one per cmd 100.
// And only on the build the portal lead reviewed (14/12): its commit AND its table of sha256 as the site serves it (genb-local.mjs
// hashes the files) — the same commit with another table is red; a later build that still has LD1 is red until reviewed again.
// The fix is the client's (Go88 VA-CLIENT, "Vá LD1"): with it built, this goes.
// The release candidate 6c6370ff7 (Go88) still has LD1 (git log 41bdc9a86..6c6370ff7: no LD1 patch; VA-CLIENT.md, "Vá LD1": not done):
// reviewed again by the portal lead (15/12) for e2e E4 of the card tables, on its own table of sha256 alone.
const LOG_DEVICE_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['go88 6c6370ff743a35dac7c4a40afffb798a3c06b984', 'cab7c1177d72e13667e86792be807c147ff132b0dfe90cd9de70a218c4bc289e'],
]);
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

// ------------------------------------------------------------------------------------------------ the test database
function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = (username) => {
  if (!NAME.test(username)) throw new Error('not a name');
  return query(`SELECT id FROM identity.player WHERE username = '${username}'`);
};
// The ledger's balances of a player (kind 1 main, 2 safe: AccountKind).
function ledger(username) {
  const id = playerId(username);
  const rows = Object.fromEntries(query(`SELECT kind, balance FROM ledger.account WHERE owner_id = ${id} AND kind IN (1, 2)`).split('\n').map((l) => l.split('|')));
  return { gold: Number(rows[1]), safe: Number(rows[2]) };
}
const players = () => Number(query('SELECT count(*) FROM identity.player'));
// The answer of the captcha whose token the client holds, as the server stored it (V575: SHA-256 of the token, the answer folded to lower
// case; never printed).
function answerOf(token) {
  if (typeof token !== 'string' || !token.startsWith('cp_')) throw new Error('the client holds no captcha token of the server\'s');
  const hash = crypto.createHash('sha256').update(token, 'utf8').digest('hex');
  return query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${hash}'::bytea AND used_at IS NULL`);
}
const spentCaptcha = (token) => query(`SELECT used_at IS NOT NULL FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea`) === 't';
// A wrong answer of the same alphabet (CaptchaAlphabet: 2-9 and a-z less i, l, o), in the case the image does not decide.
const SYMBOLS = '23456789abcdefghjkmnpqrstuvwxyz';
const wrongFor = (answer) => [...answer].map((c) => SYMBOLS[(SYMBOLS.indexOf(c) + 1) % SYMBOLS.length]).join('');
function transfer(username, amount, key) {
  const run = spawnSync('dotnet', [cfg.workerDll, 'e2e-transfer', username, 'to-safe', String(amount), key], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh' },
  });
  if (run.status !== 0) throw new Error(`e2e-transfer (${run.status}): ${run.stdout} ${run.stderr}`);
}
const digits = (label) => String(label ?? '').replace(/[^0-9]/g, '');

// ------------------------------------------------------------------------------------------------ in the page
// The client's components by their class names (cc.js.getClassByName: Creator registers each script under its file's name), read and
// driven as a player's taps would: nothing here writes the client's state but its edit boxes and its auto-login toggle.
function installHelpers() {
  const g = {
    cls(name) {
      try {
        return window.cc && cc.js ? cc.js.getClassByName(name) || null : null;
      } catch (e) {
        return null;
      }
    },
    scene() { return window.cc && cc.director ? cc.director.getScene() : null; },
    all(name) {
      const s = this.scene();
      const c = this.cls(name);
      return s && c ? s.getComponentsInChildren(c) : [];
    },
    live(name) { return this.all(name).find((x) => x.enabledInHierarchy && x.node.activeInHierarchy) || null; },
    // Shown: active, and no ancestor scaled to nothing or fully transparent (LoadingScene hides a popup it logs in through: node.scale = 0).
    seen(node) {
      const s = this.scene();
      if (!node || !node.activeInHierarchy) return false;
      for (let n = node; n && n !== s; n = n.parent) {
        if (n.opacity === 0 || n.scaleX === 0 || n.scaleY === 0) return false;
      }
      return true;
    },
    // A singleton: a cc class by its name, or a plain class (GamePlayManager, GameConfigManager: no @ccclass) through the build's module
    // loader, window.__require(<script name>).
    manager(name) {
      let c = this.cls(name);
      if (!c && typeof window.__require === 'function') {
        try {
          const m = window.__require(name);
          c = (m && m.default) || m;
        } catch (e) {
          c = null;
        }
      }
      if (!c) return null;
      return typeof c.getInstance === 'function' ? c.getInstance() : c.instance || null;
    },
    // The texture a sprite shows: its size, where it came from — a data: URL (Captcha.showCaptcha: new Image() then initWithElement),
    // or an asset of the build (its uuid) —, and a serial of its own so a NEW image tells from the one before.
    // The engine's dynamic atlas may have copied the frame into a shared 2048 x 2048 texture: the frame's own texture is then
    // frame._original._texture (Creator 2.4, SpriteFrame._setDynamicAtlasFrame).
    image(sprite) {
      const frame = sprite && sprite.spriteFrame;
      if (!frame) return null;
      const texture = (frame._original && frame._original._texture) || frame.getTexture();
      if (!texture) return null;
      if (!frame.__genbSerial) frame.__genbSerial = ++this.serials;
      const src = (texture._image && texture._image.src) || '';
      const source = src.startsWith('data:image/') ? 'data-url' : texture._uuid || texture.nativeUrl ? 'asset' : 'made-in-code';
      return { width: texture.width, height: texture.height, source, mark: frame.__genbSerial };
    },
    serials: 0,
    captchaOf(popup) {
      const cap = popup && popup.captcha;
      return {
        box: Boolean(popup && popup.nodeVetifyCaptcha && popup.nodeVetifyCaptcha.activeInHierarchy),
        seen: Boolean(cap && cap.spriteCaptCha && this.seen(cap.spriteCaptCha.node)),
        image: cap ? this.image(cap.spriteCaptCha) : null,
        loading: Boolean(cap && cap.loading && cap.loading.activeInHierarchy),
      };
    },
    state() {
      const gp = this.manager('GamePlayManager');
      const login = this.live('PopupDangNhap');
      const signup = this.live('PopupDangKy');
      const headers = this.all('HeaderUi').filter((h) => h.enabledInHierarchy && h.moneyUserLb && this.seen(h.moneyUserLb.node));
      return {
        scene: (this.scene() || {}).name || null,
        loggedIn: Boolean(gp && gp.token),
        gold: gp ? gp.gold : null,
        safe: gp ? gp.goldSafe : null,
        labels: headers.map((h) => h.moneyUserLb.string),
        login: login ? { seen: this.seen(login.node), ...this.captchaOf(login) } : null,
        signup: signup ? { seen: this.seen(signup.node), ...this.captchaOf(signup) } : null,
        autoLogin: localStorage.getItem('isAutoLogin'),
      };
    },
    captchaToken() {
      const m = this.manager('CaptchaManager');
      return m ? m.getToken() : null;
    },
    // What cc.Button does when a tap ends on it: its prefab's clickEvents, then 'click' on its node.
    press(button) {
      if (!button || !this.seen(button.node) || !button.enabledInHierarchy || !button.interactable) return false;
      cc.Component.EventHandler.emitEvents(button.clickEvents, new cc.Event.EventCustom('touchend', true));
      button.node.emit('click', button);
      return true;
    },
    pressIn(node, handler) {
      const button = node && node.getComponentsInChildren(cc.Button)
        .find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable && b.clickEvents.some((e) => e.handler === handler));
      return button ? this.press(button) : false;
    },
    pressAnywhere(handler) { return this.pressIn(this.scene(), handler); },
    logIn(username, password, captcha, autoLogin) {
      const p = this.live('PopupDangNhap');
      if (!p || !this.seen(p.node)) return 'no login popup';
      p.username.string = username;
      p.password.string = password;
      if (p.textBoxcaptcha) p.textBoxcaptcha.string = captcha;
      if (p.tgAutoLogin) p.tgAutoLogin.isChecked = autoLogin;
      return this.press(p.btnDangNhap) ? 'pressed' : 'the login button cannot be pressed';
    },
    // The sign-up popup is the loading scene's (LoadingScene.onClickDangKy): over it, the login popup is closed first, by its close
    // button (onClickClose), as a player does.
    openSignUp() {
      const p = this.live('PopupDangNhap');
      if (p && this.seen(p.node)) {
        const close = p.node.getComponentsInChildren(cc.Button)
          .filter((b) => this.seen(b.node) && b.clickEvents.some((e) => e.handler === 'onClickClose'))
          .sort((a, b) => Number(/close/i.test(b.node.name)) - Number(/close/i.test(a.node.name)))[0];
        return close && this.press(close) ? 'closed the login popup' : 'no close button on the login popup';
      }
      return this.pressAnywhere('onClickDangKy') ? 'pressed sign-up' : 'no sign-up button';
    },
    signUp(username, password, captcha) {
      const p = this.live('PopupDangKy');
      if (!p || !this.seen(p.node)) return 'no sign-up popup';
      p.username.string = username;
      p.password.string = password;
      p.validatePassword.string = password;
      if (p.displayName) p.displayName.string = username;
      if (p.textBoxcaptcha) p.textBoxcaptcha.string = captcha;
      return this.pressIn(p.node, 'btnOK') ? 'pressed' : 'the sign-up button cannot be pressed';
    },
    // The loading scene: its progress bar still on, or its login buttons shown (LoadingScene.showUiLogin).
    loadingScreen() {
      const ls = this.live('LoadingScene');
      if (!ls) return null;
      return {
        loadingBar: Boolean(ls.loadingProgress && ls.loadingProgress.node && ls.loadingProgress.node.activeInHierarchy),
        loginButton: Boolean(ls.btnDangNhap && this.seen(ls.btnDangNhap)),
        session: Boolean(localStorage.getItem(`${this.manager('GameConfigManager').enviromentName}session_id`)),
      };
    },
    // Every Popup1Button the page shows: how many were asked for since the count was reset, and those on screen with their words.
    logoutPopups() {
      const gp = this.manager('GamePlayManager');
      const shown = this.all('Popup1Button').filter((p) => p.isValid && this.seen(p.node));
      return {
        asked: window.__genbPopup1Asked || 0,
        shown: shown.map((p) => (p.lbContent ? p.lbContent.string : null)),
        messageLogOut: gp && Array.isArray(gp.MessageLogOut) ? gp.MessageLogOut.slice(0, 3) : null,
      };
    },
    pressLogoutOk() {
      const popup = this.all('Popup1Button').find((p) => p.isValid && this.seen(p.node));
      return popup && this.pressIn(popup.node, 'onOKClicked') ? 'pressed' : 'no OK on the popup';
    },
    // The user's popup from the header's avatar, its logout, the confirmation's OK.
    logOutStep() {
      const confirm = this.live('Popup2Button');
      if (confirm && this.seen(confirm.node)) {
        const ok = confirm.node.getComponentsInChildren(cc.Button)
          .find((b) => b.node.activeInHierarchy && b.clickEvents.some((e) => /ok/i.test(e.handler)));
        return ok && this.press(ok) ? 'confirmed' : 'no OK on the confirmation';
      }
      const info = this.live('PopupUserInfo');
      if (info && this.seen(info.node)) return this.pressIn(info.node, 'onBtnLogoutClicked') ? 'logout pressed' : 'no logout button on the user popup';
      return this.pressAnywhere('onClickAvatar') ? 'avatar pressed' : 'no avatar button';
    },
    // ---- The phase cards: the Sâm scene (SamLocRemakeController, its CardGameTableController) as a player sees and taps it.
    // A button shown with this handler (and this customEventData, when given), or null.
    buttonWith(handler, data) {
      const s = this.scene();
      return (s && s.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable
        && b.clickEvents.some((e) => e.handler === handler && (data === undefined || e.customEventData === data)))) || null;
    },
    // A lobby tile (LobbyViewController builds each with clickEvents onClickIConGame and the game's id, LVC:404-410); one off screen (another
    // tab of the lobby) is opened as the lobby's own banners open a game (BannerController.ts:56: dataLobby.onClickIConGame(null, id)).
    openGame(id) {
      const tile = this.buttonWith('onClickIConGame', id);
      if (tile) return this.press(tile) ? 'tile pressed' : 'the tile cannot be pressed';
      const gp = this.manager('GamePlayManager');
      if (gp && gp.dataLobby && typeof gp.dataLobby.onClickIConGame === 'function') {
        gp.dataLobby.onClickIConGame(null, id);
        return 'opened as a banner opens it (no tile on screen)';
      }
      return 'no tile';
    },
    // Every lobby tile the scene holds (shown or not): its id, whether shown — what openGame found nothing in.
    tiles() {
      const s = this.scene();
      const lobby = this.cls('LobbyViewController');
      const lvc = lobby && lobby.Instance;
      const read = (f) => {
        try {
          return f();
        } catch (e) {
          return `(${String(e).slice(0, 80)})`;
        }
      };
      return {
        buttons: s ? s.getComponentsInChildren(cc.Button).flatMap((b) => b.clickEvents.filter((e) => e.handler === 'onClickIConGame')
          .map((e) => `${e.customEventData}${this.seen(b.node) ? '' : ' (hidden)'}`)) : [],
        lobby: lvc ? {
          tiles: read(() => lvc.mapClickLobby.size),
          sam: read(() => Boolean(lvc.mapClickLobby.get('vgcg_2'))),
          prefabs: read(() => lvc.prefabsLobby.map((x) => (x ? x.name : null))),
          kinds: read(() => [...new Set(lvc.configLobbyInfo.map((x) => x.nodeType))]),
          infos: read(() => lvc.configLobbyInfo.length),
          dataLobby: read(() => Boolean(this.manager('GamePlayManager').dataLobby)),
        } : 'no LobbyViewController.Instance',
      };
    },
    sam() {
      const c = this.live('SamLocRemakeController');
      const gp = this.manager('GamePlayManager');
      const table = c && c.cardGameTableController;
      const shown = (n) => Boolean(n && this.seen(n));
      const me = c && c._thisPlayerView;
      const cards = c && c.myCardSet ? c.myCardSet.listCardNodes.filter((x) => x && x.isValid && x.node && x.node.activeInHierarchy) : [];
      return {
        scene: (this.scene() || {}).name || null,
        table: Boolean(c),
        quickPlay: Boolean(this.quickPlayButton()),
        roomId: gp ? gp.roomID : null,
        myTurn: Boolean(c && c.isMyTurn),
        play: shown(c && c.btnDanhBai),
        pass: shown(c && c.btnBoLuot),
        noDeclare: shown(c && c.btnHuyBaoSam),
        start: shown(table && table.startBtn),
        hand: cards.map((x) => x.serverCode),
        picked: cards.filter((x) => x.isSelected).map((x) => x.serverCode),
        money: me ? me._money : null,
        moneyLabel: me && me.lbMoney ? me.lbMoney.string : null,
      };
    },
    // The room list's quick play (RoomController.btnQuickPlay, its prefab's click onClickChoiNhanh; RC:147-170), shown.
    quickPlayButton() {
      const list = this.all('RoomController').find((r) => r.btnQuickPlay && this.seen(r.btnQuickPlay));
      return list ? list.btnQuickPlay.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable) || null : null;
    },
    // The table's buttons: play (onBtnDanhBai), pass (onBtnBoLuot), "Không Sâm" (onBtnHuyBaoSam), the owner's start — each pressed as a tap.
    samPress(what) {
      const c = this.live('SamLocRemakeController');
      const table = c && c.cardGameTableController;
      const node = { play: c && c.btnDanhBai, pass: c && c.btnBoLuot, noDeclare: c && c.btnHuyBaoSam, start: table && table.startBtn }[what];
      if (!node || !this.seen(node)) return `no ${what} button on screen`;
      const button = node.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable);
      return button && this.press(button) ? 'pressed' : `the ${what} button cannot be pressed`;
    },
    // A card of the hand tapped (the card prefab's button: GameCardSprite.onCardClicked, which lifts it; GCS:433-441).
    pickCard(code) {
      const c = this.live('SamLocRemakeController');
      const card = c && c.myCardSet && c.myCardSet.listCardNodes.find((x) => x && x.serverCode === code);
      if (!card) return 'no such card in the hand';
      return this.pressIn(card.node, 'onCardClicked') ? 'pressed' : 'the card cannot be pressed';
    },
  };
  window.__genb = g;
  const hook = () => {
    const prefabs = g.cls('CommonPrefabsManager');
    if (!prefabs) {
      setTimeout(hook, 50);
      return;
    }
    const popup1 = prefabs.prototype.showPopup1Button;
    prefabs.prototype.showPopup1Button = function genbPopup1() {
      window.__genbPopup1Asked = (window.__genbPopup1Asked || 0) + 1;
      return popup1.apply(this, arguments);
    };
    const toast = prefabs.prototype.showPopupMessageUtil;
    prefabs.prototype.showPopupMessageUtil = function genbToast(message) {
      try {
        if (typeof window.__genbToast === 'function') window.__genbToast(String(message).slice(0, 200));
      } catch (e) {
        // the recorder is gone: the page is closing
      }
      return toast.apply(this, arguments);
    };
    // Each user popup made (KNOWN_DEFECTS: C3 is thrown at most once in each one's onLoad); not hooked, nothing of C3 is excused.
    const userPopup = g.cls('PopupUserInfo');
    if (userPopup && typeof userPopup.prototype.onLoad === 'function') {
      const onLoad = userPopup.prototype.onLoad;
      userPopup.prototype.onLoad = function genbUserPopupLoad() {
        try {
          if (typeof window.__genbUserPopup === 'function') window.__genbUserPopup();
        } catch (e) {
          // as below
        }
        return onLoad.apply(this, arguments);
      };
    }
    if (typeof cc._throw === 'function') {
      const thrown = cc._throw;
      cc._throw = function genbThrown(error) {
        try {
          if (typeof window.__genbThrown === 'function') window.__genbThrown(String((error && error.stack) || error).split('\n').slice(0, 3).join(' | '));
        } catch (e) {
          // as above
        }
        return thrown.apply(this, arguments);
      };
    }
  };
  hook();
  window.addEventListener('securitypolicyviolation', (e) => {
    if (typeof window.__genbCsp === 'function') window.__genbCsp({ directive: e.effectiveDirective, blockedURI: e.blockedURI, sourceFile: e.sourceFile });
  }, true);
}

// ------------------------------------------------------------------------------------------------ the recorder
const SECRET_KEYS = new Set(['accessToken', 'token', 'token2', 'signature', 'session_id', 'sessionId', 'password', 'pwd', 'jwt', 'handle', 'captcha', 'fg', 'fg_id']);
function redact(value) {
  if (Array.isArray(value)) return value.map(redact);
  if (value && typeof value === 'object') return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, SECRET_KEYS.has(k) ? '…' : redact(v)]));
  if (typeof value === 'string' && /^[A-Za-z0-9._~+/=-]{24,}$/.test(value)) return '…';
  return value;
}
function parseFrame(payload) {
  if (typeof payload !== 'string') return { binary: true };
  try {
    const frame = JSON.parse(payload);
    if (!Array.isArray(frame)) return { text: '(not an array)' };
    const body = frame.find((part, i) => i > 0 && part && typeof part === 'object' && !Array.isArray(part));
    return { type: frame[0], cmd: body && typeof body.cmd === 'number' ? body.cmd : null, frame: redact(frame) };
  } catch {
    return { text: '(not JSON)' };
  }
}
// The PNG's width and height, from its IHDR (the server's captcha image: PngEncoder).
function pngSize(b64) {
  const png = Buffer.from(String(b64 ?? ''), 'base64');
  const signature = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);
  if (png.length < 24 || !png.subarray(0, 8).equals(signature) || png.toString('latin1', 12, 16) !== 'IHDR') return null;
  return { width: png.readUInt32BE(16), height: png.readUInt32BE(20), bytes: png.length };
}

class Recorder {
  constructor() {
    this.startedAt = Date.now();
    this.steps = [];
    this.asked = [];     // every request of the api's paths: path and method, sent (an answer the page's own navigation drops is not in rest)
    this.rest = [];      // every answer of the api's paths: path, method, HTTP status, the body's status/code/message, whether it had data
    this.profiles = [];
    this.captchas = [];  // every captcha image the api sent: its PNG size
    this.frames = [];
    this.handshakes = [];
    this.foreign = [];
    this.httpErrors = [];
    this.pageErrors = [];
    this.thrown = [];
    this.csp = [];
    this.cdpCsp = [];
    this.toasts = [];
    this.userPopups = []; // when each user popup was made (its onLoad)
    this.htmlAnswers = []; // HTML answered under another path than the page's
  }

  now() { return Date.now() - this.startedAt; }

  step(name, ok, detail) {
    this.steps.push({ name, ok, atMs: this.now(), detail: detail ?? null });
    console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${typeof detail === 'string' ? detail : JSON.stringify(detail)}`}`);
    if (!ok) throw new StepFailed(name);
    return true;
  }
}
class StepFailed extends Error {}

async function attach(context, rec) {
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (['http:', 'https:', 'ws:', 'wss:'].includes(url.protocol) && url.host !== cfg.host) rec.foreign.push({ atMs: rec.now(), url: `${url.origin}${url.pathname}` });
    else if (url.pathname.startsWith('/api/')) rec.asked.push({ atMs: rec.now(), path: url.pathname, method: request.method() });
  });
  context.on('response', async (response) => {
    const url = new URL(response.url());
    if (url.host !== cfg.host) return;
    // HTML answered to a request that is not the page's own navigation (a fetch or an XHR read as JSON gets index.html).
    if (/text\/html/.test(response.headers()['content-type'] ?? '') && response.request().resourceType() !== 'document') {
      rec.htmlAnswers.push({ atMs: rec.now(), path: url.pathname, query: url.search.slice(0, 80), type: response.request().resourceType(), status: response.status() });
    }
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), path: url.pathname, status: response.status() });
    const api = url.pathname.startsWith('/api/');
    if (!api && url.pathname !== cfg.profilePath) return;
    let body = null;
    try {
      body = await response.json();
    } catch {
      body = undefined;
    }
    if (url.pathname === cfg.profilePath) {
      rec.profiles.push({ atMs: rec.now(), http: response.status(), body });
      return;
    }
    if (url.pathname === '/api/user/auth' && body && body.c) rec.captchas.push({ atMs: rec.now(), auth: body.auth, png: pngSize(body.c.b64) });
    rec.rest.push({
      atMs: rec.now(),
      path: url.pathname,
      method: response.request().method(),
      http: response.status(),
      status: body?.status ?? (body === undefined ? '(not JSON)' : null),
      code: body?.code ?? null,
      auth: body?.auth ?? null,
      message: typeof body?.message === 'string' ? body.message.slice(0, 120) : null,
      data: Array.isArray(body?.data) ? body.data.length : null,
    });
  });
  // With the stack's first frames, as cc._throw's: an error is known by where it was thrown too (KNOWN_DEFECTS).
  context.on('weberror', (e) => {
    const stack = String(e.error().stack ?? `${e.error().name}: ${e.error().message}`);
    // text as the known defects are matched; where: the stack's own frames, past a message that may run over lines (a JSON.parse of HTML)
    rec.pageErrors.push({ atMs: rec.now(), text: stack.split('\n').slice(0, 3).join(' | ').slice(0, 400), where: stack.split('\n').filter((l) => /^\s+at /.test(l)).slice(0, 4).join(' | ').slice(0, 600) });
  });
  await context.exposeBinding('__genbCsp', (_, v) => rec.csp.push({ atMs: rec.now(), ...v }));
  await context.exposeBinding('__genbToast', (_, message) => rec.toasts.push({ atMs: rec.now(), message }));
  await context.exposeBinding('__genbThrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__genbUserPopup', () => rec.userPopups.push(rec.now()));
  await context.addInitScript(installHelpers);
  context.on('page', (page) => {
    page.on('websocket', (ws) => {
      const socketPath = new URL(ws.url()).pathname;
      const record = (direction) => (frame) => rec.frames.push({ atMs: rec.now(), path: socketPath, host: new URL(ws.url()).host, direction, ...parseFrame(frame.payload) });
      ws.on('framesent', record('sent'));
      ws.on('framereceived', record('received'));
      ws.on('close', () => rec.frames.push({ atMs: rec.now(), path: socketPath, direction: 'closed' }));
    });
    page.on('dialog', (d) => d.dismiss().catch(() => {}));
  });
}

// The browser's own view, by CDP: a socket's handshake (its Sec-WebSocket-Protocol: "jwt" then a handle — only that, never the handle)
// and every CSP issue, including the requests a CSP blocks before any request event.
async function watchPage(context, page, rec) {
  const cdp = await context.newCDPSession(page);
  await cdp.send('Network.enable');
  await cdp.send('Audits.enable');
  // The handshake event carries no URL: webSocketCreated names it, by the same requestId.
  const socketUrls = new Map();
  cdp.on('Network.webSocketCreated', (e) => socketUrls.set(e.requestId, e.url));
  cdp.on('Network.webSocketWillSendHandshakeRequest', (e) => {
    const headers = Object.fromEntries(Object.entries(e.request.headers ?? {}).map(([k, v]) => [k.toLowerCase(), String(v)]));
    const protocols = (headers['sec-websocket-protocol'] ?? '').split(',').map((p) => p.trim());
    const url = socketUrls.get(e.requestId);
    rec.handshakes.push({ atMs: rec.now(), path: url ? new URL(url).pathname : null, jwt: protocols[0] === 'jwt', handle: (protocols[1] ?? '').length > 0 });
  });
  cdp.on('Audits.issueAdded', (e) => {
    if (e.issue?.code === 'ContentSecurityPolicyIssue') {
      const d = e.issue.details?.contentSecurityPolicyIssueDetails ?? {};
      rec.cdpCsp.push({ atMs: rec.now(), directive: d.violatedDirective, blockedURL: d.blockedURL, kind: d.contentSecurityPolicyViolationType });
    }
  });
}

async function waitFor(page, predicate, arg, timeoutMs, what) {
  const deadline = Date.now() + timeoutMs;
  let last;
  while (Date.now() < deadline) {
    last = await page.evaluate(predicate, arg).catch((e) => ({ evaluateError: String(e).slice(0, 200) }));
    if (last && !last.evaluateError && last.ok) return last;
    await page.waitForTimeout(250);
  }
  return { ok: false, timedOut: what, last };
}
async function until(check, timeoutMs) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const found = check();
    if (found) return found;
    if (Date.now() > deadline) return null;
    await new Promise((resolve) => setTimeout(resolve, 200));
  }
}
const restAfter = (rec, mark, p, method = 'POST') => until(() => rec.rest.find((r, i) => i >= mark && r.path === p && r.method === method), 20_000);
const frameAfter = (rec, mark, test, timeoutMs = 20_000) => until(() => rec.frames.find((f, i) => i >= mark && test(f)), timeoutMs);
const toastAfter = (rec, mark, text) => until(() => rec.toasts.find((t, i) => i >= mark && t.message.includes(text)), 15_000);
const state = (page) => page.evaluate(() => window.__genb.state());

async function signUpPopupWithImage(page) {
  const taps = [];
  for (let i = 0; i < 20; i++) {
    const s = await state(page);
    const i2 = s.signup && s.signup.image;
    if (s.signup?.seen && i2 && i2.width === 200 && i2.height === 50 && i2.source !== 'asset' && !s.signup.loading) return { ok: true, taps, signup: s.signup };
    if (!s.signup?.seen) taps.push(await page.evaluate(() => window.__genb.openSignUp()));
    await page.waitForTimeout(1_000);
  }
  return { ok: false, taps, signup: (await state(page)).signup };
}

// The login popup shown with a captcha image: the server's 200 x 50 PNG, as a texture from a data: URL. Shown by the client itself after
// boot, or after a press of the loading scene's own login button when it waits for one.
// The loading scene's button is pressed only once it is shown, again every 5 s while no popup is, as a player taps again.
async function loginPopupWithImage(page, timeoutMs, pressLogin) {
  const deadline = Date.now() + timeoutMs;
  let pressed = 0;
  let lastPress = 0;
  for (;;) {
    const s = await page.evaluate(() => (window.__genb ? window.__genb.state() : null)).catch(() => null);
    const l = s?.login;
    if (l?.seen && l.box && imageIsTheServers(l) && !l.loading) return { ok: true, pressed, state: s };
    if (pressLogin && s && !l?.seen && Date.now() - lastPress > 5_000
        && await page.evaluate(() => window.__genb.pressAnywhere('onClickDangNhap')).catch(() => false)) {
      pressed += 1;
      lastPress = Date.now();
    }
    if (Date.now() > deadline) return { ok: false, pressed, state: s };
    await page.waitForTimeout(250);
  }
}
// The server's 200 x 50 PNG as the client shows it: a texture of that size made from the answer's b64, never an asset of the build.
// (The engine may drop the <img> once the texture is uploaded: then the texture has no source left, but no uuid either.)
const imageIsTheServers = (login) => Boolean(login?.image && login.image.width === 200 && login.image.height === 50 && login.image.source !== 'asset');

async function lobbyShowing(page, gold, timeoutMs) {
  return waitFor(page, (g) => {
    const s = window.__genb.state();
    return { ok: s.loggedIn && s.labels.some((l) => l.replace(/[^0-9]/g, '') === String(g)), state: s };
  }, gold, timeoutMs, 'the lobby showing the ledger\'s balance');
}

async function logInThroughPopup(page, rec, username, password, autoLogin) {
  // PopupDangNhap.checkTimeLogin: a press within 1 s of the one before is dropped without a word.
  await page.waitForTimeout(1_200);
  const token = await page.evaluate(() => window.__genb.captchaToken());
  const answer = answerOf(token);
  const mark = rec.rest.length;
  const pressed = await page.evaluate(([u, p, c, a]) => window.__genb.logIn(u, p, c, a), [username, password, answer, autoLogin]);
  if (pressed !== 'pressed') return { pressed };
  const login = await restAfter(rec, mark, '/api/user/login');
  return { pressed, login, token };
}

// ------------------------------------------------------------------------------------------------ the phases
async function closedPhase(browser, rec, shots) {
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  await attach(context, rec);
  const page = await context.newPage();
  rec.page = page;
  await watchPage(context, page, rec);

  // 1. Boot.
  await page.goto(cfg.base);
  const booted = await loginPopupWithImage(page, 150_000, true);
  rec.step('boot: the login popup with a captcha image', booted.ok, { pressedLoginButton: booted.pressed, login: booted.state?.login ?? null, scene: booted.state?.scene ?? null });
  const profile = rec.profiles[0];
  const urls = [];
  const walk = (v) => (Array.isArray(v) ? v.forEach(walk) : v && typeof v === 'object' ? Object.values(v).forEach(walk) : typeof v === 'string' && /^(https?|wss?):\/\//.test(v) && urls.push(v));
  walk(profile?.body);
  const offSite = urls.filter((u) => new URL(u).host !== cfg.host);
  rec.step('the profile: JSON, its URLs on the site, both sockets with the subprotocol', profile?.http === 200 && urls.length > 0 && offSite.length === 0
    && profile.body?.server_vg?.card_game?.isSubProtocol === true && profile.body?.server_vg?.mini_game?.isSubProtocol === true, { urls: urls.length, offSite });
  const images = rec.captchas.filter((c) => c.auth === 1);
  rec.step('the captcha image: the server\'s PNG, 200 x 50, shown as a data: URL texture of that size', images.length > 0 && images.every((c) => c.png?.width === 200 && c.png?.height === 50)
    && imageIsTheServers(booted.state.login), { images: images.map((c) => c.png), shown: booted.state.login.image });
  await page.screenshot({ path: path.join(cfg.artifacts, shots.captcha) });
  if (env.E2E_UNTIL === 'captcha') {
    console.log('STOP after the captcha steps (E2E_UNTIL=captcha): this build cannot log in yet');
    rec.steps.push({ name: 'stopped after the captcha (E2E_UNTIL=captcha)', ok: true, atMs: rec.now(), detail: null });
    await context.close();
    return;
  }

  // 2. A wrong answer.
  const firstToken = await page.evaluate(() => window.__genb.captchaToken());
  const firstMark = booted.state.login.image.mark;
  let mark = rec.rest.length;
  let toasts = rec.toasts.length;
  const wrongPressed = await page.evaluate(([u, p, c]) => window.__genb.logIn(u, p, c, true), [cfg.username, cfg.password, wrongFor(answerOf(firstToken))]);
  const refused = await restAfter(rec, mark, '/api/user/login');
  const refusedToast = await toastAfter(rec, toasts, 'Mã xác thực không đúng');
  const renewed = await waitFor(page, (m) => {
    const s = window.__genb.state();
    const i = s.login && s.login.image;
    return { ok: Boolean(s.login && s.login.seen && i && i.mark !== m && i.width === 200 && i.height === 50 && i.source !== 'asset' && !s.login.loading), login: s.login };
  }, firstMark, 15_000, 'a new captcha image');
  const secondToken = await page.evaluate(() => window.__genb.captchaToken());
  rec.step('a wrong answer: code 203, the toast, a new image; the captcha spent', wrongPressed === 'pressed' && refused?.http === 200 && refused.code === 203 && Boolean(refusedToast)
    && renewed.ok && secondToken !== firstToken && spentCaptcha(firstToken) && imageIsTheServers(renewed.login), { refused, toast: refusedToast?.message ?? null, renewed: renewed.ok });

  // 3. The right answer, auto-login on.
  const before = ledger(cfg.username);
  let frames = rec.frames.length;
  let handshakes = rec.handshakes.length;
  const right = await logInThroughPopup(page, rec, cfg.username, cfg.password, true);
  rec.step('the right answer: login answered OK with its data', right.login?.http === 200 && right.login.status === 'OK' && right.login.data === 1, right.login ?? right.pressed);
  const lobby = await lobbyShowing(page, before.gold, 60_000);
  const cardShake = rec.handshakes.slice(handshakes).find((h) => h.path === '/ws/card');
  const accepted = rec.frames.slice(frames).find((f) => f.path === '/ws/card' && f.direction === 'received' && f.type === 1);
  const userInfo = rec.frames.slice(frames).find((f) => f.path === '/ws/card' && f.direction === 'received' && f.cmd === 100);
  const news = rec.frames.slice(frames).find((f) => f.path === '/ws/card' && f.direction === 'received' && f.cmd === 104);
  const balances = userInfo?.frame?.[1]?.As;
  rec.step('the lobby: card socket with ["jwt", handle], LogIn accepted, cmd 100 and 104; the label = the ledger', lobby.ok && cardShake?.jwt === true && cardShake.handle
    && accepted?.frame?.[1] === true && balances?.gold === before.gold && balances?.safe === before.safe && Array.isArray(userInfo.frame[1].bcm) && Boolean(news),
  { labels: lobby.state?.labels ?? lobby.last?.state?.labels, ledger: before, cmd100: balances ?? null, handshake: cardShake ?? null, news: Boolean(news) });
  const mini = rec.handshakes.slice(handshakes).find((h) => h.path === '/ws/mini');
  const miniAccepted = await frameAfter(rec, frames, (f) => f.path === '/ws/mini' && f.direction === 'received' && f.type === 1, 20_000);
  rec.step('the minigame socket: ["jwt", handle], LogIn accepted, no cmd 100 on it', mini?.jwt === true && mini.handle && miniAccepted?.frame?.[1] === true
    && !rec.frames.slice(frames).some((f) => f.path === '/ws/mini' && f.direction === 'received' && f.cmd === 100), { handshake: mini ?? null });
  await page.screenshot({ path: path.join(cfg.artifacts, shots.lobby) });

  // 4. A transfer in the ledger: cmd 317, the label follows.
  frames = rec.frames.length;
  transfer(cfg.username, 1_000, `genb-e2e-${cfg.portal}-${Date.now()}`);
  const moved = ledger(cfg.username);
  const pushed = await frameAfter(rec, frames, (f) => f.path === '/ws/card' && f.direction === 'received' && f.cmd === 317);
  const followed = await lobbyShowing(page, moved.gold, 15_000);
  rec.step('a ledger transfer: cmd 317 with the ledger\'s balances, the label follows', moved.gold === before.gold - 1_000 && pushed?.frame?.[1]?.As?.gold === moved.gold
    && pushed.frame[1].As.safe === moved.safe && followed.ok, { ledger: moved, cmd317: pushed?.frame?.[1]?.As ?? null, labels: followed.state?.labels ?? followed.last?.state?.labels });

  // 5. Focus lost, then regained (Cocos reads document.hidden on visibilitychange): cmd 310 asked and answered.
  frames = rec.frames.length;
  await page.evaluate(() => {
    Object.defineProperty(document, 'hidden', { configurable: true, get: () => true });
    document.dispatchEvent(new Event('visibilitychange'));
  });
  await page.waitForTimeout(1_500);
  await page.evaluate(() => {
    Object.defineProperty(document, 'hidden', { configurable: true, get: () => false });
    document.dispatchEvent(new Event('visibilitychange'));
  });
  const asked = await frameAfter(rec, frames, (f) => f.path === '/ws/card' && f.direction === 'sent' && f.cmd === 310);
  const answered = await frameAfter(rec, frames, (f) => f.path === '/ws/card' && f.direction === 'received' && f.cmd === 310);
  rec.step('focus regained: cmd 310 asked, answered with the ledger\'s balances', Boolean(asked) && answered?.frame?.[1]?.As?.gold === moved.gold && answered.frame[1].As.safe === moved.safe,
    { cmd310: answered?.frame?.[1]?.As ?? null });

  // 6. Reloaded: back in through the session check, no login.
  mark = rec.rest.length;
  frames = rec.frames.length;
  await page.reload();
  const back = await lobbyShowing(page, moved.gold, 120_000);
  const verified = rec.rest.slice(mark).find((r) => r.path === '/api/user/verify');
  rec.step('reloaded: back in the lobby through /api/user/verify, no login', back.ok && verified?.http === 200 && verified.status === 'OK' && verified.data === 1
    && !rec.rest.slice(mark).some((r) => r.path === '/api/user/login') && rec.frames.slice(frames).some((f) => f.direction === 'received' && f.cmd === 100), { verify: verified ?? null });

  // 7. The login ends in the database, found by the sweep (2 s here): 105 on both sockets, one popup, its OK back to the login popup.
  const id = playerId(cfg.username);
  // The session the client stored (localStorage <env>session_id, LoadingScene), kept in the tab for step 8: never read out of the page.
  const kept = await page.evaluate(() => {
    const key = `${window.__genb.manager('GameConfigManager').enviromentName}session_id`;
    const value = localStorage.getItem(key);
    sessionStorage.setItem('__genbEndedSession', JSON.stringify([key, value]));
    return Boolean(value);
  });
  frames = rec.frames.length;
  mark = rec.rest.length;
  await page.evaluate(() => { window.__genbPopup1Asked = 0; });
  query(`UPDATE identity.login SET expires_at = now() - interval '1 second' WHERE player_id = ${id} AND revoked_at IS NULL`);
  const told105 = (socketPath) => (f) => f.path === socketPath && f.direction === 'received' && f.type === 1 && f.frame?.[1] === false && f.frame?.[2] === 105;
  const onCard = await frameAfter(rec, frames, told105('/ws/card'), 30_000);
  const onMini = await frameAfter(rec, frames, told105('/ws/mini'), 10_000);
  // Nothing but the 105 on either socket after the expiry, pongs aside ([6,0,n], the client's ping every 5 s): no kick [2,…] (the other way
  // out), nothing after it.
  const afterExpiryFrames = rec.frames.slice(frames).filter((f) => f.direction === 'received' && (f.path === '/ws/card' || f.path === '/ws/mini') && f.type !== 6);
  rec.step('the login past its lifetime: [1,false,105,…] on the card socket and on the minigame socket, nothing else',
    Boolean(onCard) && Boolean(onMini) && afterExpiryFrames.length === 2, { card: onCard?.frame ?? null, mini: onMini?.frame ?? null, received: afterExpiryFrames.map((f) => f.frame ?? f.text ?? null) });
  // MiniGameNode.onWSCardLogOut shows its popup 0.7 s on; then 3 s more, for a second one that must not come.
  const popupDeadline = Date.now() + 15_000;
  let popups = await page.evaluate(() => window.__genb.logoutPopups());
  while (popups.shown.length === 0 && Date.now() < popupDeadline) {
    await page.waitForTimeout(250);
    popups = await page.evaluate(() => window.__genb.logoutPopups());
  }
  await page.waitForTimeout(3_000);
  popups = await page.evaluate(() => window.__genb.logoutPopups());
  rec.step('after 105: one popup, "Tài khoản đã bị đăng xuất", and MessageLogOut[2] the expiry words (onTokenExpired, not a kick)',
    popups.asked === 1 && popups.shown.length === 1 && popups.shown[0] === 'Tài khoản đã bị đăng xuất'
      && popups.messageLogOut?.[2] === 'Phiên đăng nhập hết hạn, vui lòng đăng nhập lại!', popups);
  const okPressed = await page.evaluate(() => window.__genb.pressLogoutOk());
  const afterExpiry = await loginPopupWithImage(page, 60_000, true);
  rec.step('its OK: the site again, the login popup with a captcha image', okPressed === 'pressed' && afterExpiry.ok && imageIsTheServers(afterExpiry.state.login),
    { ok: okPressed, login: afterExpiry.state?.login ?? null, scene: afterExpiry.state?.scene ?? null });

  // 8. Condition 12: a stored session that ended, a saved password, auto-login on (what a build that saved passwords leaves —
  // RMCAutoSavePassword, PopupDangKy after a sign-up), reloaded on a phone. Hitclub's LoadingScene (patched source): the session check
  // answers 401 ⇒ resettoken clears the stored session and showLoginUi follows (LS:476-482); with no session left _showLoginUi goes to
  // loadPublicLobby, and with no public lobby to showUiLogin — the progress bar off, the login buttons on (LS:1069, :542-555). The player
  // presses "Đăng nhập": the captcha is always asked (needAuth), so onClickDangNhap turns auto-login off and shows the popup as it is (LS:584)
  // — a login with the saved password, hidden behind a popup of scale 0, would come only before the captcha's answer is in, and the server
  // asks for the captcha (code 400, auth 1). Either way the player must end on the popup with an image, not behind the loading.
  mark = rec.rest.length;
  await page.evaluate(([u, p]) => {
    const [key, value] = JSON.parse(sessionStorage.getItem('__genbEndedSession') || '[null, null]');
    if (key && value) localStorage.setItem(key, value);
    localStorage.setItem('isAutoLogin', 'true');
    localStorage.setItem('KEY_USER_NAME', u);
    localStorage.setItem('KEY_PASSWORD', p);
  }, [cfg.username, cfg.password]);
  await page.reload();
  const buttonsDeadline = Date.now() + 120_000;
  let screen = null;
  while (Date.now() < buttonsDeadline) {
    screen = await page.evaluate(() => window.__genb.loadingScreen()).catch(() => null);
    if (screen?.loginButton && !screen.loadingBar) break;
    await page.waitForTimeout(500);
  }
  const endedChecked = rec.rest.slice(mark).filter((r) => r.path === '/api/user/verify');
  rec.step('condition 12: the ended session checked (401), cleared, the login buttons shown — not behind the loading',
    kept && endedChecked.length > 0 && endedChecked.every((r) => r.http === 200 && r.code === 401 && r.data === 0)
      && screen?.loginButton === true && screen.loadingBar === false && screen.session === false,
    { storedSession: kept, verify: endedChecked, screen });
  const condition12 = await loginPopupWithImage(page, 60_000, true);
  const autoLogins = rec.rest.slice(mark).filter((r) => r.path === '/api/user/login');
  await page.screenshot({ path: path.join(cfg.artifacts, shots.condition12) });
  rec.step('condition 12: "Đăng nhập" ⇒ the login popup with a captcha image; a saved-password login, if any, asked for the captcha',
    condition12.ok && imageIsTheServers(condition12.state.login) && autoLogins.every((r) => r.http === 200 && (r.code === 400 || r.code === 203)),
    { autoLogins, autoLogin: condition12.state?.autoLogin ?? null, login: condition12.state?.login ?? null, scene: condition12.state?.scene ?? null });

  // 9. Logged in again, then out from the user's popup: its OK sends the socket's LogOut [2,"Simms"] (PopupUserInfo.onBtnLogoutClicked,
  // CGR:55-58); the answer [2,true,0] runs onWSCardLogOut, which POSTs logout_url and, logged out from the UI, sets location.href to
  // currDomain at once (MGN:475-520): the page's own navigation drops the POST's answer, so the request is checked sent and the server's
  // work in the database — the login revoked as signed out — not an answer the page never reads.
  const again = await logInThroughPopup(page, rec, cfg.username, cfg.password, false);
  const lobbyAgain = await lobbyShowing(page, moved.gold, 60_000);
  rec.step('logged in again through the captcha', again.login?.code === 200 && lobbyAgain.ok, again.login ?? again.pressed);
  mark = rec.asked.length;
  frames = rec.frames.length;
  const loginId = query(`SELECT id FROM identity.login WHERE player_id = ${id} AND revoked_at IS NULL`);
  const taps = [];
  for (let i = 0; i < 12 && !rec.asked.slice(mark).some((r) => r.path === '/api/user/logout'); i++) {
    taps.push(await page.evaluate(() => window.__genb.logOutStep()).catch((e) => `navigated (${String(e).slice(0, 40)})`));
    await page.waitForTimeout(800);
  }
  const logOutSent = rec.frames.slice(frames).find((f) => f.path === '/ws/card' && f.direction === 'sent' && f.type === 2);
  const logOutAnswered = rec.frames.slice(frames).find((f) => f.path === '/ws/card' && f.direction === 'received' && f.type === 2);
  const logoutAsked = rec.asked.slice(mark).find((r) => r.path === '/api/user/logout' && r.method === 'POST');
  const revoked = loginId ? await until(() => query(`SELECT revoke_reason FROM identity.login WHERE id = ${loginId}`) === '1', 10_000) : null;
  const backToLogin = await loginPopupWithImage(page, 60_000, true);
  rec.step('logged out from the user\'s popup: LogOut on the card socket answered, /api/user/logout sent, the login revoked as signed out, the login popup',
    Boolean(logOutSent) && logOutAnswered?.frame?.[1] === true && Boolean(logoutAsked) && Boolean(revoked) && backToLogin.ok,
    { taps, logOut: logOutAnswered?.frame ?? null, logoutAsked: Boolean(logoutAsked), revoked: Boolean(revoked) });

  // 10. Sign-up while closed.
  const count = players();
  const newName = `genbnew${crypto.randomInt(10000000, 99999999)}`;
  const signupShown = await signUpPopupWithImage(page);
  const opened = signupShown.taps;
  rec.step('the sign-up popup with a captcha image', signupShown.ok && imageIsTheServers(signupShown.signup), { opened, signup: signupShown.signup ?? null });
  mark = rec.rest.length;
  toasts = rec.toasts.length;
  const token = await page.evaluate(() => window.__genb.captchaToken());
  const submitted = await page.evaluate(([u, p, c]) => window.__genb.signUp(u, p, c), [newName, cfg.password, answerOf(token)]);
  const closed = await restAfter(rec, mark, '/api/user/register');
  const closedToast = await until(() => rec.toasts.slice(toasts).find((t) => t.message === closed?.message), 15_000);
  rec.step('sign-up closed: the server\'s words as the toast, no player made', submitted === 'pressed' && closed?.http === 200 && closed.code === 1 && closed.data === null
    && Boolean(closedToast) && players() === count && query(`SELECT count(*) FROM identity.player WHERE username = '${newName}'`) === '0', { register: closed ?? null, toast: closedToast?.message ?? null });

  await context.close();
}

async function openPhase(browser, rec, shots) {
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  await attach(context, rec);
  const page = await context.newPage();
  rec.page = page;
  await watchPage(context, page, rec);
  await page.goto(cfg.base);
  const booted = await loginPopupWithImage(page, 150_000, true);
  rec.step('boot: the login popup with a captcha image', booted.ok, { login: booted.state?.login ?? null });

  const signupShown = await signUpPopupWithImage(page);
  const opened = signupShown.taps;
  rec.step('the sign-up popup with a captcha image', signupShown.ok && imageIsTheServers(signupShown.signup), { opened });

  const count = players();
  const newName = `genbnew${crypto.randomInt(10000000, 99999999)}`;
  const newPassword = `${crypto.randomBytes(6).toString('hex')}k9`;
  const mark = rec.rest.length;
  const frames = rec.frames.length;
  const token = await page.evaluate(() => window.__genb.captchaToken());
  const submitted = await page.evaluate(([u, p, c]) => window.__genb.signUp(u, p, c), [newName, newPassword, answerOf(token)]);
  const registered = await restAfter(rec, mark, '/api/user/register');
  rec.step('sign-up open: answered OK with its data', submitted === 'pressed' && registered?.http === 200 && registered.status === 'OK' && registered.data === 1, registered ?? submitted);
  const made = await until(() => (query(`SELECT count(*) FROM identity.player WHERE username = '${newName}'`) === '1' ? true : null), 10_000);
  const grant = made ? ledger(newName) : null;
  const lobby = grant ? await lobbyShowing(page, grant.gold, 60_000) : { ok: false };
  const displayName = made ? query(`SELECT display_name FROM identity.player WHERE username = '${newName}'`) : null;
  rec.step('the new player: one row, the server\'s display name, the grant in the ledger and on the label, in the lobby', Boolean(made) && players() === count + 1
    && /^player[0-9]{8}$/.test(displayName ?? '') && grant.gold === 10_000_000 && lobby.ok
    && rec.frames.slice(frames).some((f) => f.path === '/ws/card' && f.direction === 'received' && f.cmd === 100), { displayName, ledger: grant, labels: lobby.state?.labels ?? lobby.last?.state?.labels });
  await page.screenshot({ path: path.join(cfg.artifacts, shots.lobby) });
  await context.close();
}

// ------------------------------------------------------------------------------------------------ the phase cards
const SAM = 2;              // the client's gid of Sâm (GameDefine.ts:25), its lobby tile vgcg_2 (LobbyConstants.ts:10)
const SAM_GAME_ID = 2002;   // its game in the books (V572; SocketDialects.SimmsJsonTables)
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const bodyOf = (f) => (Array.isArray(f?.frame) ? f.frame.find((part, i) => i > 0 && part && typeof part === 'object' && !Array.isArray(part)) : undefined);
const onCard = (direction, test) => (f) => f.path === '/ws/card' && f.direction === direction && test(f);
// Every object of a frame, at any depth, that holds cards in a cs.
function holders(node, out = []) {
  if (Array.isArray(node)) node.forEach((n) => holders(n, out));
  else if (node && typeof node === 'object') {
    if (Array.isArray(node.cs)) out.push(node);
    Object.values(node).forEach((n) => holders(n, out));
  }
  return out;
}
const sorted = (codes) => JSON.stringify([...(codes ?? [])].sort((a, b) => a - b));

async function cardsPhase(browser, rec, shots) {
  const site = genbSite({ base: cfg.base, siteAddress: env.E2E_SITE_ADDRESS, query });
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  await attach(context, rec);
  const page = await context.newPage();
  rec.page = page;
  await watchPage(context, page, rec);
  const ownerId = playerId(cfg.username);
  const guestId = playerId(second.username);
  const ledgerBefore = { owner: ledger(cfg.username), guest: ledger(second.username) };

  // 1. In, with auto-login on: the reload of step 5 comes back through the session check, as a player's page does.
  await page.goto(cfg.base);
  const booted = await loginPopupWithImage(page, 150_000, true);
  rec.step('boot: the login popup with a captcha image', booted.ok, { pressedLoginButton: booted.pressed, login: booted.state?.login ?? null, scene: booted.state?.scene ?? null });
  const right = await logInThroughPopup(page, rec, cfg.username, cfg.password, true);
  const lobby = await lobbyShowing(page, ledgerBefore.owner.gold, 60_000);
  rec.step('logged in: the lobby, the label = the ledger', right.login?.code === 200 && lobby.ok, { labels: lobby.state?.labels ?? lobby.last?.state?.labels, ledger: ledgerBefore.owner });

  // 2. The Sâm tile: the scene's room list and its 300 of gid 2.
  const fromTile = rec.frames.length;
  // The lobby builds its tiles after it shows the balance: the tile is waited for, as a player waits for it.
  const tile = await waitFor(page, () => {
    const opened = window.__genb.openGame('vgcg_2');
    return { ok: opened !== 'no tile', opened, tiles: window.__genb.tiles() };
  }, null, 30_000, 'the Sâm tile');
  const tapped = tile.ok ? tile.opened : { opened: 'no tile', last: tile.last };
  const listed = await waitFor(page, () => {
    const s = window.__genb.sam();
    return { ok: s.scene === 'SamLocRemake' && s.quickPlay, s };
  }, null, 120_000, 'the room list of Sâm');
  const list300 = await frameAfter(rec, fromTile, onCard('sent', (f) => f.cmd === 300), 20_000);
  rec.step('the Sâm tile: the scene, its room list, a 300 of gid 2 sent', listed.ok && bodyOf(list300)?.gid === SAM, { tapped, sent300: bodyOf(list300) ?? null, scene: listed.s?.scene ?? listed.last?.s?.scene });
  await page.screenshot({ path: path.join(cfg.artifacts, `rooms-${shots.tag}.png`) });

  // 3. Quick play (RoomController.onClickChoiNhanh, 0.5 s after the tap): 307, its ri, the join, the table.
  let from = rec.frames.length;
  const pressed = await page.evaluate(() => {
    const b = window.__genb.quickPlayButton();
    return b ? window.__genb.press(b) : false;
  });
  const asked = await frameAfter(rec, from, onCard('sent', (f) => f.cmd === 307));
  const ticket = await frameAfter(rec, from, onCard('received', (f) => f.cmd === 307));
  const joinSent = await frameAfter(rec, from, onCard('sent', (f) => f.type === 3));
  const joined = await frameAfter(rec, from, onCard('received', (f) => f.type === 3));
  const snapshot = await frameAfter(rec, from, onCard('received', (f) => f.cmd === 202));
  const ri = bodyOf(ticket)?.ri;
  const tableId = joined?.frame?.[3];
  const seated = await waitFor(page, () => {
    const s = window.__genb.sam();
    return { ok: s.table && !s.quickPlay && s.money !== null, s };
  }, null, 20_000, 'the table on screen');
  rec.step('quick play: 307 gid 2 inc false sent; ri a pool under gid 2; [3,"Simms",rid,""]; [3,true,0,table,""]; 202 gS 1, each row As, pi and a; the table on screen',
    pressed && bodyOf(asked)?.gid === SAM && bodyOf(asked)?.inc === false && ri?.gid === SAM && ri.rid >= 2_000_000_000
    && JSON.stringify(joinSent?.frame) === JSON.stringify([3, 'Simms', ri.rid, '']) && joined?.frame?.[1] === true && tableId > 0
    && bodyOf(snapshot)?.gS === 1 && bodyOf(snapshot).ps.every((row) => row.As && typeof row.pi === 'boolean' && row.a === '') && seated.ok,
    { ri: ri ?? null, joined: joined?.frame ?? null, money: seated.s?.money ?? seated.last?.s?.money });

  // 4. The second seat, on node's socket: the same pool, the same table; ready.
  const guestSession = await site.logIn(cfg.profilePath, second.username, second.password);
  const guest = await site.cardSocket(cfg.profilePath, guestSession);
  const lobbyFrame = (command, extra) => [6, 'Simms', 'channelPlugin', { cmd: command, aid: '1', gid: SAM, ...extra }];
  let at = guest.card.frames.length;
  guest.card.send(lobbyFrame(307, { aid: 1, inc: false }));
  const guestTicket = await guest.card.next(cmd(307), 15_000, at);
  at = guest.card.frames.length;
  guest.card.send([3, 'Simms', guestTicket?.[1]?.ri?.rid, '']);
  const guestJoined = await guest.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
  rec.step('the second seat (node) is sent to the same pool and lands at the same table', guestTicket?.[1]?.ri?.rid === ri.rid && guestJoined?.[1] === true && guestJoined[3] === tableId);
  await sleep(1_000);
  const accountsBefore = ledgerAccounts(query);
  guest.card.send([5, 'Simms', tableId, { cmd: 5 }]);

  // 5. The owner's start: its button once the other seat is ready (CardGameTableController.startBtn); pressed: {cmd:5}, the 700, ten cards on
  // screen — the page's own, no other.
  const startShown = await waitFor(page, () => ({ ok: window.__genb.sam().start }), null, 20_000, 'the start button');
  from = rec.frames.length;
  const startGuest = guest.card.frames.length;
  const started = startShown.ok ? await page.evaluate(() => window.__genb.samPress('start')) : 'no start button';
  const startSent = await frameAfter(rec, from, onCard('sent', (f) => f.cmd === 5));
  const deal = await frameAfter(rec, from, onCard('received', (f) => f.cmd === 700));
  const guestDeal = await guest.card.next(cmd(700), 20_000, startGuest);
  const shown = await waitFor(page, (n) => {
    const s = window.__genb.sam();
    return { ok: s.hand.length === n, s };
  }, 10, 15_000, 'the hand on screen');
  const ownHand = bodyOf(deal)?.cs ?? [];
  const otherHand = guestDeal?.[1]?.cs ?? [];
  rec.step('the start pressed: {cmd:5} sent, 700 with lpi of both and ten cards, the ten on screen; the other seat\'s ten none of them', started === 'pressed' && Boolean(startSent)
    && [ownerId, guestId].every((id) => bodyOf(deal)?.lpi?.includes(id)) && ownHand.length === 10 && otherHand.length === 10 && ownHand.every((c) => !otherHand.includes(c))
    && shown.ok && sorted(shown.s.hand) === sorted(ownHand), { started, onScreen: shown.s?.hand?.length ?? shown.last?.s?.hand?.length });
  await page.screenshot({ path: path.join(cfg.artifacts, `dealt-${shots.tag}.png`) });
  const round = query(`SELECT id FROM game.card_round WHERE table_id = ${tableId} ORDER BY id DESC LIMIT 1`);

  // 6. The play, both seats alike: leading, its lowest card; following a single, its lowest card of a higher rank, else a pass (a rank is
  // code >> 2: N = floor(code / 4) + 1, SamLocRemakeCardLib). The page acts through its buttons — "Không Sâm" when shown, on its turn a card
  // tapped then "Đánh", or "Bỏ lượt" —, the other seat on node's socket. Once 5 cards are down and the other seat is to act, the page is
  // reloaded; the other seat waits until the page is back.
  guest.card.send([5, 'Simms', tableId, { cmd: 704, ib: false }]);
  const rank = (code) => code >> 2;
  const choose = (hand, lastPlay, leading) => {
    if (leading) return Math.min(...hand);
    if (lastPlay?.length !== 1) return null;
    const higher = hand.filter((c) => rank(c) > rank(lastPlay[0]));
    return higher.length ? Math.min(...higher) : null;
  };
  let declared = false;
  let reload = null;
  let hold = false;
  const actions = [];
  const finishAt = Date.now() + 240_000;
  const finished = () => guest.card.frames.slice(startGuest).find(cmd(701));
  let pageActedOn = -1; // the 703 the page answered: one press a turn
  let guestActedOn = -1;
  while (!finished() && Date.now() < finishAt) {
    // The turns as the other seat is told them: who played what, who is to act.
    const turns = guest.card.frames.slice(startGuest).filter(cmd(703));
    const plays = turns.map((t) => t[1].fP).filter((fP) => fP?.dCs?.length);
    const lastPlay = plays.at(-1) ?? null;
    const played = plays.reduce((n, fP) => n + fP.dCs.length, 0);
    const toAct = turns.at(-1)?.[1]?.tP?.uid;
    const leading = (id) => lastPlay === null || lastPlay.uid === id;
    if (toAct === guestId && guestActedOn !== turns.length && !hold) {
      if (!reload && played >= 5) {
        hold = true;
      } else {
        guestActedOn = turns.length;
        const hand = otherHand.filter((c) => !plays.some((fP) => fP.uid === guestId && fP.dCs.includes(c)));
        const card = choose(hand, lastPlay?.dCs, leading(guestId));
        guest.card.send([5, 'Simms', tableId, card === null ? { cmd: 706 } : { cmd: 705, cs: [card] }]);
        actions.push({ by: 'node', card });
      }
    }
    if (hold && !reload) {
      // The page reloaded while the other seat is to act: back through the session check, to its seat by cmd 100's lr.
      const before = await page.evaluate(() => window.__genb.sam());
      from = rec.frames.length;
      await page.reload();
      const lobbyBack = await frameAfter(rec, from, onCard('received', (f) => f.cmd === 100), 90_000);
      const rejoin = await frameAfter(rec, from, onCard('sent', (f) => f.type === 3), 90_000);
      const answer = await frameAfter(rec, from, onCard('received', (f) => f.type === 3), 30_000);
      const resume = await frameAfter(rec, from, onCard('received', (f) => f.cmd === 202), 30_000);
      const back = await waitFor(page, (n) => {
        const s = window.__genb.sam();
        return { ok: s.table && s.hand.length === n, s };
      }, before.hand.length, 60_000, 'the table back on screen');
      const lr = bodyOf(lobbyBack)?.lr;
      const ownRow = bodyOf(resume)?.ps?.find((row) => row.uid === ownerId);
      reload = { cardsBefore: before.hand.length, lr: lr ? { gid: lr.gid, rid: lr.rid } : null, rejoin: rejoin?.frame ?? null, answer: answer?.frame ?? null, re: bodyOf(resume)?.re, gS: bodyOf(resume)?.gS };
      rec.step('the page reloaded mid-round: back through the session check, cmd 100 lr under gid 2 names the table; [3,"Simms",rid,"",true]; [3,true,0,rid,""]; 202 re:true gS 4 with its own hand on its own row; the same hand on screen',
        lr?.gid === SAM && lr.rid === tableId && JSON.stringify(rejoin?.frame) === JSON.stringify([3, 'Simms', tableId, '', true]) && answer?.frame?.[1] === true
        && bodyOf(resume)?.re === true && bodyOf(resume)?.gS === 4 && sorted(ownRow?.cs) === sorted(before.hand) && back.ok && sorted(back.s.hand) === sorted(before.hand), reload);
      await page.screenshot({ path: path.join(cfg.artifacts, `resumed-${shots.tag}.png`) });
      hold = false;
      continue;
    }
    const s = await page.evaluate(() => window.__genb.sam()).catch(() => null);
    if (s?.noDeclare && !declared) {
      declared = (await page.evaluate(() => window.__genb.samPress('noDeclare'))) === 'pressed';
      actions.push({ by: 'page', noDeclare: declared });
    } else if (s && toAct === ownerId && pageActedOn !== turns.length && s.myTurn && s.play) {
      pageActedOn = turns.length;
      const card = choose(s.hand, lastPlay?.dCs, leading(ownerId));
      if (card === null) {
        actions.push({ by: 'page', pass: await page.evaluate(() => window.__genb.samPress('pass')) });
      } else {
        // A tapped card lifts in 0.07 s (GCS:413-431); "Đánh" plays the lifted ones (y >= 5, GCS:430-432).
        const picked = await page.evaluate((c) => window.__genb.pickCard(c), card);
        await sleep(400);
        actions.push({ by: 'page', card, picked, play: await page.evaluate(() => window.__genb.samPress('play')) });
      }
    }
    await sleep(300);
  }
  const finish = finished();
  const pageActions = actions.filter((x) => x.by === 'page');
  rec.step('the round ends: 701 to both seats; every press of the page took, and it played cards of its own', Boolean(finish)
    && Boolean(await frameAfter(rec, from, onCard('received', (f) => f.cmd === 701), 15_000))
    && pageActions.every((x) => [x.noDeclare === true, x.pass === 'pressed', x.picked === 'pressed' && x.play === 'pressed'].some(Boolean))
    && pageActions.some((x) => x.play === 'pressed') && Boolean(reload),
    { actions, reloaded: Boolean(reload) });

  // 7. The books: the 701's m = the ledger, on the page's own seat too; the round Settled under 2002; every coin of the ledger where it was.
  await sleep(1_500);
  const ledgerAfter = { owner: ledger(cfg.username), guest: ledger(second.username) };
  const told = [finish[1].fP, ...finish[1].ps].map((p) => ({ uid: p.uid, m: p.m }));
  const gold = { [ownerId]: ledgerAfter.owner.gold, [guestId]: ledgerAfter.guest.gold };
  const money = await waitFor(page, (g) => {
    const s = window.__genb.sam();
    return { ok: s.money === g, s };
  }, ledgerAfter.owner.gold, 15_000, 'the seat\'s money on screen');
  const moved = movedAccounts(accountsBefore, ledgerAccounts(query));
  const net = roundNet(query, round);
  rec.step('701: every m the ledger\'s balance, the page\'s seat shows its own; the round Settled under 2002; on the ledger only the two seats and one rake account moved, the loser\'s loss the winner\'s gain plus the rake',
    told.length === 2 && told.every((p) => p.m === gold[p.uid]) && money.ok && query(`SELECT game_id || ':' || status FROM game.card_round WHERE id = ${round}`) === `${SAM_GAME_ID}:2`
    && roundMoved(net, moved, [ownerId, guestId]), { told, ledgerBefore, ledgerAfter, round: net, moved, onScreen: money.s?.money ?? money.last?.s?.money });
  await page.screenshot({ path: path.join(cfg.artifacts, `finished-${shots.tag}.png`) });

  // 8. K3: no frame before the 701 told the page a card the other seat was dealt — and it was told its own (its 700, its row of the resume).
  const end = rec.frames.findIndex((f, i) => i >= fromTile && onCard('received', (x) => x.cmd === 701)(f));
  let ownTold = 0;
  const leaks = [];
  for (const f of rec.frames.slice(fromTile, end < 0 ? undefined : end).filter((x) => x.path === '/ws/card' && x.direction === 'received')) {
    for (const holder of holders(f.frame)) {
      if ((holder.cmd === 700 || holder.uid === ownerId) && holder.cs.every((c) => !otherHand.includes(c))) ownTold++;
      else leaks.push({ cmd: f.cmd, uid: holder.uid ?? null });
    }
  }
  rec.step('no frame before the 701 told the page a card of the other seat, and it was told its own hand', leaks.length === 0 && ownTold >= 2, { ownTold, leaks: leaks.slice(0, 5) });

  // 9. K8: every 300 the page sent from the Sâm tile on names gid 2.
  const lists = rec.frames.slice(fromTile).filter(onCard('sent', (f) => f.cmd === 300)).map((f) => bodyOf(f)?.gid);
  rec.step('K8: every 300 the page sent in the Sâm scene names gid 2', lists.length > 0 && lists.every((g) => g === SAM), { gids: lists });
  rec.cardsRun = { tableId, round, ledgerBefore, ledgerAfter, moved, told, reload, actions, otherSeatFrames: guest.card.frames.filter((f) => !cmd(100)(f)) };
  guest.card.socket.close();
  await context.close();
}

// What the three common checks see once this build's known defects are taken out — only when each comes whole, as the defect makes it: C1
// one page violation (connect-src, that URL), one browser issue and one request to that origin for each, C2 one page error and one
// cc._throw, both at sortTab, for each, each at most once per lobby the page opened (cmd 100); C3 one page error and one cc._throw, both at
// getQRCode, for each, each at most once per user popup made (its onLoad). Anything else stays, and a defect that does not come whole is
// excused nothing.
function withoutKnownDefects(rec) {
  const known = KNOWN_DEFECTS[`${cfg.portal} ${cfg.clientCommit}`];
  const all = { csp: rec.csp, cdpCsp: rec.cdpCsp, foreign: rec.foreign, pageErrors: rec.pageErrors, thrown: rec.thrown, excused: null };
  if (!known) return all;
  const lobbies = rec.frames.filter((f) => f.path === '/ws/card' && f.direction === 'received' && f.cmd === 100).length;
  const c1 = new URL(known.blockedUrl);
  const isC1 = {
    csp: (v) => v.directive === 'connect-src' && v.blockedURI === known.blockedUrl,
    cdpCsp: (v) => v.directive === 'connect-src' && v.blockedURL === known.blockedUrl && v.kind === 'kURLViolation',
    foreign: (v) => v.url === `${c1.origin}${c1.pathname}`,
  };
  const thrownAt = (words, at) => (text) => {
    const [message, frame] = String(text).split(' | ');
    return message === words && new RegExp(`^\\s*at \\S*\\b${at} \\(`).test(frame ?? '');
  };
  const atSortTab = thrownAt(known.error, known.errorAt);
  const atGetQRCode = thrownAt(known.userPopupError, known.userPopupErrorAt);
  const userPopups = rec.userPopups.length;
  const c1Counts = Object.entries(isC1).map(([key, is]) => rec[key].filter(is).length);
  const c2Counts = [rec.pageErrors.filter((v) => atSortTab(v.text)).length, rec.thrown.filter((v) => atSortTab(v.text)).length];
  const c3Counts = [rec.pageErrors.filter((v) => atGetQRCode(v.text)).length, rec.thrown.filter((v) => atGetQRCode(v.text)).length];
  const whole = (counts, most) => counts.every((n) => n === counts[0]) && counts[0] <= most;
  const c1Excused = whole(c1Counts, lobbies) ? c1Counts[0] : 0;
  const c2Excused = whole(c2Counts, lobbies) ? c2Counts[0] : 0;
  const c3Excused = whole(c3Counts, userPopups) ? c3Counts[0] : 0;
  const errorExcused = (text) => (c2Excused && atSortTab(text)) || (c3Excused && atGetQRCode(text));
  return {
    csp: c1Excused ? rec.csp.filter((v) => !isC1.csp(v)) : rec.csp,
    cdpCsp: c1Excused ? rec.cdpCsp.filter((v) => !isC1.cdpCsp(v)) : rec.cdpCsp,
    foreign: c1Excused ? rec.foreign.filter((v) => !isC1.foreign(v)) : rec.foreign,
    pageErrors: rec.pageErrors.filter((v) => !errorExcused(v.text)),
    thrown: rec.thrown.filter((v) => !errorExcused(v.text)),
    excused: { build: cfg.clientCommit, lobbies, userPopups, c1: c1Counts, c2: c2Counts, c3: c3Counts, c1Excused, c2Excused, c3Excused },
  };
}

// LD1 taken out of the page errors (LOG_DEVICE_DEFECT), when it comes whole.
function withoutLogDevice(rec, seen) {
  const table = LOG_DEVICE_DEFECT.get(`${cfg.portal} ${cfg.clientCommit}`);
  if (table === undefined) return seen;
  const reviewed = { expected: table, served: cfg.clientTable || null, same: cfg.clientTable === table };
  if (!reviewed.same) {
    console.log(`NOTE LD1 not excused: build ${cfg.clientCommit.slice(0, 9)} serves table ${cfg.clientTable || 'none'}, not ${table}, the one reviewed`);
    return { ...seen, logDeviceTable: reviewed };
  }
  const isL1 = (v) => v.text.startsWith("SyntaxError: Unexpected token '<'") && /^\s*at JSON\.parse \(<anonymous>\) \| +at \S*onreadystatechange \(/.test(v.where ?? '');
  const asked = rec.htmlAnswers.filter((h) => h.path === '/' && h.query.startsWith('?fg=') && h.type === 'xhr').length;
  const errors = seen.pageErrors.filter(isL1).length;
  const lobbies = rec.frames.filter((f) => f.path === '/ws/card' && f.direction === 'received' && f.cmd === 100).length;
  const whole = errors === asked && errors <= lobbies;
  console.log(`NOTE LD1 of build ${cfg.clientCommit.slice(0, 9)} (logDeviceURL "" asks the page itself): ${errors} errors, ${asked} answers of HTML, ${lobbies} cmd 100 — ${whole ? 'excused' : 'NOT whole, kept'}`);
  rec.excusedL1 = { table, errors, asked, lobbies, whole };
  return { ...(whole ? { ...seen, pageErrors: seen.pageErrors.filter((v) => !isL1(v)) } : seen), logDeviceTable: reviewed };
}

function finalChecks(rec) {
  const restNot200 = rec.rest.filter((r) => r.http !== 200);
  const sockets = [...new Set(rec.frames.map((f) => f.host).filter(Boolean))];
  const seen = withoutLogDevice(rec, withoutKnownDefects(rec));
  if (seen.excused) {
    console.log(`NOTE known defects of build ${seen.excused.build.slice(0, 9)} excused (remove when the next build carries C1/C2 and C4 of the client lane): ${JSON.stringify(seen.excused)}`);
    rec.excused = seen.excused;
  }
  const checks = [
    ['no CSP violation (page)', seen.csp.length === 0, seen.csp.slice(0, 5)],
    ['no CSP issue (browser, CDP)', seen.cdpCsp.length === 0, seen.cdpCsp.slice(0, 5)],
    ['no uncaught error', seen.pageErrors.length === 0 && seen.thrown.length === 0, [...seen.pageErrors, ...seen.thrown].slice(0, 5)],
    ['no request to another origin', seen.foreign.length === 0, seen.foreign.slice(0, 5)],
    ['no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5)],
    ['every REST answer HTTP 200', rec.rest.length > 0 && restNot200.length === 0, { answers: rec.rest.length, not200: restNot200.slice(0, 5) }],
    ['every socket on the site', sockets.every((h) => h === cfg.host), sockets],
  ];
  if (seen.logDeviceTable) {
    // The build LD1 is excused on (LOG_DEVICE_DEFECT) serves the table that was reviewed: one file changed and it is another build.
    checks.push(['the build of the LD1 excuse serves the table reviewed', seen.logDeviceTable.same, seen.logDeviceTable]);
  }
  let ok = true;
  for (const [name, passed, detail] of checks) {
    console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
    rec.steps.push({ name, ok: passed, atMs: rec.now(), detail: passed ? null : detail });
    ok = ok && passed;
  }
  return ok;
}

async function main() {
  const rec = new Recorder();
  const tag = `${cfg.portal}-${cfg.phase}`;
  const shots = { tag, captcha: `captcha-${tag}.png`, lobby: `lobby-${tag}.png`, condition12: `condition12-${tag}.png` };
  const browser = await chromium.launch({
    headless: process.env.E2E_HEADED !== '1',
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
  });
  let ok = true;
  try {
    await ({ closed: closedPhase, open: openPhase, cards: cardsPhase }[cfg.phase])(browser, rec, shots);
  } catch (error) {
    ok = false;
    await rec.page?.screenshot({ path: path.join(cfg.artifacts, `failed-${tag}.png`) }).catch(() => {});
    if (!(error instanceof StepFailed)) {
      console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
      rec.steps.push({ name: 'the flow stopped', ok: false, atMs: rec.now(), detail: String(error).slice(0, 400) });
    }
  } finally {
    ok = finalChecks(rec) && ok;
    await browser.close();
    const { profiles, page: _page, ...kept } = rec;
    fs.writeFileSync(path.join(cfg.artifacts, `genb-${tag}.json`), JSON.stringify({ portal: cfg.portal, phase: cfg.phase, ok, profileAnswers: profiles.map((p) => p.http), ...kept }, null, 1));
  }
  console.log(`${ok ? 'PASS' : 'FAIL'} genb ${tag}`);
  process.exit(ok ? 0 : 1);
}

await main();
