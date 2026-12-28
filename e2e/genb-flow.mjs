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
//     6. the page reloaded: back in the lobby through /api/user/verify, no login, no captcha; every socket it had logged in on before the
//        reload logged in again ([1, true]), the Live socket among them, before step 7 ends the login
//     7. the login ended in the database (past its lifetime), found by the game host's sweep: the page reads the sweep's [1,false,105,…]
//        (no LogIn sent since the end) and, within 1 s, closes every socket of it itself — the server tells every socket (the portal
//        lead's S1, proven in the game host's tests), the page closes them all at the first it reads; nothing else received; the page's
//        onTokenExpired, once: ONE popup, "Tài khoản đã bị đăng xuất" — the client's words for it as for a kick
//        (MiniGameNode.showPopupYouAreLogout: its t[2] is a string) — and MessageLogOut[2] its expiry words, which a kick never leaves;
//        its OK reloads the site (currDomain): the login popup with its image
//     8. condition 12: a stored session that ended, with a saved password and auto-login on: the session check 401, the session cleared,
//        the loading scene's login buttons (not stuck behind its loading); "Đăng nhập", pressed once the page holds the captcha check's
//        answer as a player who waits for it ⇒ the login popup with a captcha image, any login with the saved password answered 400 or 203
//     9. logged in again, then out from the user's popup: the socket's LogOut answered, /api/user/logout sent (the page's own navigation
//        drops its answer), the login revoked as signed out
//    10. sign-up while closed: the toast, no player made (COUNT unchanged)
//   E2E_PHASE=open    sign-up open: a new player through the sign-up popup's captcha reaches the lobby, its balance the sign-up grant
//   E2E_PHASE=cards   a round of Sâm (gid 2, 2002 in the books; card-table step B2, docs/cong/go88/THIET-KE-BAN-CHOI.md) played through the
//                     page's own buttons against a second seat on node's socket (genb-socket.mjs, E2E_USERNAME2): the lobby's Sâm tile, its
//                     300 of gid 2 (K8), quick play, the start button once the other seat is ready, "Không Sâm", cards picked and played or
//                     passed; halfway the page is reloaded and comes back to its seat by cmd 100's lr (202 re:true); the 701 on screen = the
//                     ledger, the round Settled, on the ledger only the two seats and the rake moved; no frame told the page a card of the
//                     other seat (K3). With E2E_CARD_GID 1 or 11, rounds of Tiến Lên instead (tienLenCardsPhase): the table's name and stake
//                     before the start, the free tricks the page leads shown as free (Miền Nam: told by nR, three demanded), the 252s on the ledger
//   E2E_PHASE=cards   at Poker (gid 6, Sunwin's 6): a round through the page's own buttons against two seats on node's sockets, the page
//                     reloaded on the flop (pokerCardsPhase); on a released build (E2E_CLIENT_ROLE served), whose lobby shows no tile, the
//                     page comes to a running round by cmd 100's lr instead (pokerServedPhase)
//   E2E_PHASE=cards4  Miền Nam (gid 11) at a table of four the page makes through its "create a table" popup, against three seats on node's
//                     sockets (E2E_USERNAME2..4), one of them knocked out: what the page shows when a seat goes out (tienLenFourPhase)
//   E2E_PHASE=fish    Bắn Cá 2400 (the bundle ktek_fish_1999; Bắn Cá step B5.2, docs/cong/go88/HOP-DONG-BAN-CA.md §1, §2.3, §7) on the site
//                     as production fronts it (genb-local.mjs: Sunwin's Caddy, then the portal's door, both real): the lobby's fish tile,
//                     the bundle's lobby socket at IPMaster1 on the site (1031 with gmId "1999", 1001); the jackpot history popup — its
//                     request as the bundle builds it, answered 200 with the dragon's rows (none on a new database: the popup's "no
//                     jackpot"); room 1 — 1006's url, as the game host wrote it from the Host the two tiers handed on, must be the site's
//                     own wss origin, and the desk opens there (2001); shots tapped on the screen (the touch listener given its camera:
//                     client defect D-CAM), 2005 sent, the session of 2400 holding them as bullets staked. With E2E_FISH_RELEASED=1 the
//                     listener is given nothing: the step D-CAM demands it aims a tap by itself (fishAim), then the shots are tapped
//   E2E_PHASE=fish4   room 4 of Bắn Cá 2400, "Đón Lộc Thần Tiền" (Bắn Cá step P4e; HOP-DONG-BAN-CA.md §2.1, §2.2, §5.1), on the site of the
//                     phase fish: the lobby's 1001 with jpifn, then 1012 golden and silver before 1007, its two gods' labels numbers; room 4
//                     at a desk the run opens as the host does, its seed pinned so its first god is the golden one (fish4Phase): 2034 twice,
//                     never 2033; 2044 then the god in 2006 within 60 s of the desk's opening; shots tapped where the page draws it, its
//                     items (2042) awards in the books; the admin's order of its pop placed from the admin's page (the admin host runs:
//                     E2E_ADMIN_*), then 2043 to this seat — the pop in the books carrying out the order — the page's win popup and the
//                     admin's page showing both
// Every phase demands: no CSP violation (the page's securitypolicyviolation and the browser's own issues, CDP), no uncaught error, no request
// to another origin, no HTTP 5xx, every REST answer HTTP 200 (the client reads no body otherwise, §2.7). The first three excuse only the
// known defects of the one build KNOWN_DEFECTS names, by their exact signature, each only when it comes whole.
//   E2E_UNTIL=captcha  stop after step 1 (a build that cannot log in yet) · E2E_CHROME the browser (default the machine's Chrome) · E2E_HEADED=1
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { chromium, devices } from 'playwright';
import { fishFrames } from './genb-fish-frames.mjs';
import { cmd, genbSite, ledgerAccounts, movedAccounts, roundMoved, roundNet } from './genb-socket.mjs';
import { DEAL, FINISH, MOVE, PLAY, TIEN_LEN, TO_ACT, chooseMove, sameCards } from './genb-tienlen.mjs';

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
// The card game of the phase cards, by the client's gid (genb-local.mjs, E2E_CARD_GID): 2 Sâm, 1 Đếm Lá, 11 Miền Nam, 6 Poker.
cfg.gid = Number(env.E2E_CARD_GID ?? '2');
// The second seat of the phase cards, on node's socket (Poker's: a third too); the phase cards4 seats a third and a fourth too.
const second = { username: env.E2E_USERNAME2, password: env.E2E_PASSWORD2 };
const third = { username: env.E2E_USERNAME3, password: env.E2E_PASSWORD3 };
const fourth = { username: env.E2E_USERNAME4, password: env.E2E_PASSWORD4 };
const seatsOf = { cards: cfg.gid === 6 ? [second, third] : [second], cards4: [second, third, fourth] };
// The admin of the phase fish4 (genb-local.mjs makes it for the run: its password and TOTP key in this environment alone, never written).
const admin = { url: env.E2E_ADMIN_URL, username: env.E2E_ADMIN_USER, password: env.E2E_ADMIN_PASSWORD, otpauth: env.E2E_ADMIN_OTPAUTH };
if (Object.values(cfg).some((v) => !v) || !['closed', 'open', 'cards', 'cards4', 'fish', 'fish4'].includes(cfg.phase)
  || (seatsOf[cfg.phase] ?? []).some((p) => !p.username || !p.password) || (cfg.phase === 'cards4' && cfg.gid !== 11)
  || (cfg.phase === 'fish4' && Object.values(admin).some((v) => !v))) {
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
    // The loading scene's "Đăng nhập", pressed as a player who waits for the page: only once the client holds the answer of
    // /api/user/auth asking for a captcha (CaptchaManager.data.auth > 0, its needAuth; -1 before it is asked, 0 after a reset). A popup
    // opened before decides once, at its start(), that it needs no captcha (PopupDangNhap.checkNeedShowCaptcha) and keeps no captcha box,
    // and the button can be pressed about as the answer comes in (docs/cong/hitclub/VA-CLIENT.md, package X e2e).
    pressLogin() {
      const m = this.manager('CaptchaManager');
      const auth = m && m.data ? m.data.auth : null;
      if (!(auth > 0)) return { auth, pressed: false };
      return { auth, pressed: this.pressAnywhere('onClickDangNhap') };
    },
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
      // The lobby itself, as its banners hold it (BannerController.lobbyController), when GamePlayManager was not told of it yet.
      const lobby = this.cls('LobbyViewController');
      const lvc = lobby && lobby.Instance;
      if (lvc && lvc.mapClickLobby && lvc.mapClickLobby.get(id) && typeof lvc.onClickIConGame === 'function') {
        lvc.onClickIConGame(null, id);
        return 'opened as a banner opens it (the lobby\'s own tile)';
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
          fish: read(() => Boolean(lvc.mapClickLobby.get('ktf_1999'))),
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
    // ---- The phase cards at Tiến Lên (E2E_CARD_GID 1: TLDLController, 11: TLMNRemakeController): the same reading of a table, and what a
    // player sees of a free trick — the pass button hidden, the table cleared (isNewRound, listCardOnTable: TLMN:745-751, 1023-1053) —, and
    // the table's own words: the game's name (CardGameTableController.init ← getNameGame, GC:147; CGTC:85-87) and the stake
    // (setGameConfig: StringUtil.formatMoneyNumber(b), CGTC:171-172).
    tl(name) {
      const c = this.live(name);
      const gp = this.manager('GamePlayManager');
      const table = c && c.cardGameTableController;
      const shown = (n) => Boolean(n && this.seen(n));
      const label = (l) => (l && l.node && this.seen(l.node) ? l.string : null);
      const me = c && c._thisPlayerView;
      const cards = c && c.myCardSet ? c.myCardSet.listCardNodes.filter((x) => x && x.isValid && x.node && x.node.activeInHierarchy) : [];
      return {
        scene: (this.scene() || {}).name || null,
        table: Boolean(c),
        quickPlay: Boolean(this.quickPlayButton()),
        roomId: gp ? gp.roomID : null,
        myTurn: Boolean(c && c.isMyTurn),
        newRound: Boolean(c && c.isNewRound),
        onTable: c && Array.isArray(c.listCardOnTable) ? c.listCardOnTable.length : null,
        play: shown(c && c.btnDanhBai),
        pass: shown(c && c.btnBoLuot),
        start: shown(table && table.startBtn),
        hand: cards.map((x) => x.serverCode),
        picked: cards.filter((x) => x.isSelected).map((x) => x.serverCode),
        money: me ? me._money : null,
        name: table ? label(table.lbNameGame) : null,
        nameImage: Boolean(table && table.imageNameGame && this.seen(table.imageNameGame.node) && table.imageNameGame.spriteFrame),
        stake: table ? label(table.lbMucCuoc) : null,
      };
    },
    // The "create a table" popup (TaoBanViewController, T631): its sizes (initUser: 2 and 4 at Tiến Lên), which is checked, whether its
    // password field shows (patch V2 hides it), its stakes (loadData: 311's b) and the one under the middle of its scroll, as btnOKPress
    // picks it (an item every 120 px).
    createPopup() {
      const p = this.live('TaoBanViewController');
      if (!p || !this.seen(p.node)) return { shown: false };
      const x = Math.abs(p.scrollView.getScrollOffset().x);
      let index = Math.floor(x / 120);
      if (x - 120 * index > 60) index++;
      const items = p.listBetItem.filter((i) => i.node.active);
      return {
        shown: true, sizes: [p.maxPlayer1, p.maxPlayer2, p.maxPlayer3], two: p.checkBoxPlayer1.isChecked, four: p.checkBoxPlayer2.isChecked,
        password: p.edtPassword.node.activeInHierarchy, stakes: items.map((i) => i.value), index, stake: items[index] ? items[index].value : null,
        moving: p.scrollView.isAutoScrolling(),
      };
    },
    // A tap in the popup: "four" its "4 Người" box (a cc.Toggle turns on its click; its container turns "2 Người" off), "previous" its "−"
    // arrow (onClickPrevius: one stake down, scrolled in 0.2 s).
    createPopupTap(what) {
      const p = this.live('TaoBanViewController');
      if (!p || !this.seen(p.node)) return 'no popup';
      if (what === 'four') return this.press(p.checkBoxPlayer2) ? 'pressed' : 'the box cannot be pressed';
      return this.pressIn(p.node, 'onClickPrevius') ? 'pressed' : 'the arrow cannot be pressed';
    },
    // The client's own formatting of an amount (StringUtil.formatMoneyNumber), as the table writes its stake.
    formatMoney(amount) {
      try {
        const m = window.__require('StringUtil');
        const util = (m && m.default) || m;
        return util && typeof util.formatMoneyNumber === 'function' ? util.formatMoneyNumber(amount) : null;
      } catch (e) {
        return null;
      }
    },
    tlPress(name, what) {
      const c = this.live(name);
      const table = c && c.cardGameTableController;
      const node = { play: c && c.btnDanhBai, pass: c && c.btnBoLuot, start: table && table.startBtn }[what];
      if (!node || !this.seen(node)) return `no ${what} button on screen`;
      const button = node.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable);
      return button && this.press(button) ? 'pressed' : `the ${what} button cannot be pressed`;
    },
    tlPick(name, code) {
      const c = this.live(name);
      const card = c && c.myCardSet && c.myCardSet.listCardNodes.find((x) => x && x.serverCode === code);
      if (!card) return 'no such card in the hand';
      return this.pressIn(card.node, 'onCardClicked') ? 'pressed' : 'the card cannot be pressed';
    },
    // ---- The phase cards at Poker (E2E_CARD_GID 6): the table as PokerController (subgames/poker T650/T651) shows it — its seats, the
    // page's own cards (its player view's cards, each GameCardSprite's serverCode), the board (_communityCards), its chips (_money) — and
    // the bar of its turn (btnToTheoUp, shown by nextTurn for its own seat: PKC:831-875) with "Theo" (theoBtn, onTheoClick), "Xem"
    // (xemBtn, onXemClick) and "Tố" (toBtn).
    poker() {
      const c = this.live('PokerController');
      const gp = this.manager('GamePlayManager');
      const table = c && c.cardGameTableController;
      const shown = (n) => Boolean(n && this.seen(n));
      const label = (l) => (l && l.node && this.seen(l.node) ? l.string : null);
      const me = c && c._thisPlayerView;
      const codes = (list) => (Array.isArray(list) ? list : [])
        .filter((x) => x && x.isValid && x.node && x.node.activeInHierarchy && x.serverCode >= 0).map((x) => x.serverCode);
      return {
        scene: (this.scene() || {}).name || null,
        table: Boolean(c),
        quickPlay: Boolean(this.pokerQuickPlay()),
        roomId: gp ? gp.roomID : null,
        seats: c && Array.isArray(c.players) ? c.players.length : null,
        actions: shown(c && c.btnToTheoUp),
        call: shown(c && c.theoBtn),
        check: shown(c && c.xemBtn),
        raise: Boolean(c && c.toBtn && this.seen(c.toBtn.node)),
        ready: shown(table && table.readyBtn),
        start: shown(table && table.startBtn),
        hand: me ? codes(me.cards) : [],
        board: c ? codes(c._communityCards) : [],
        money: me ? me._money : null,
        realMoney: me ? me._realMoney : null,
        stake: table ? label(table.lbMucCuoc) : null,
      };
    },
    // "CHƠI NHANH" of Poker's room list: the room prefab of its scene (game_chung RoomScenebinhThuong) leaves RoomController's btnQuickPlay
    // unset, so the button is found by its handler, RoomController.onClickChoiNhanh — which for Poker sends 307 with b
    // (requestquickPlayBet(gid, GameConfigManager.bet), RC:147-163).
    pokerQuickPlay() {
      return this.quickPlayButton() || this.buttonWith('onClickChoiNhanh');
    },
    pokerPress(what) {
      const c = this.live('PokerController');
      const table = c && c.cardGameTableController;
      const node = { call: c && c.theoBtn, check: c && c.xemBtn, ready: table && table.readyBtn, start: table && table.startBtn }[what];
      if (!node || !this.seen(node)) return `no ${what} button on screen`;
      const button = node.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable);
      return button && this.press(button) ? 'pressed' : `the ${what} button cannot be pressed`;
    },
    // "Tố" with an amount on its bar, as onToClick sends the bar's choice (PKC:393-407): its list open, the amount chosen, the press. The
    // list offers no amount above the cap (setBetsListView, PKC:435-470); the e2e chooses one to have the server refuse it (VP-1).
    pokerRaise(amount) {
      const c = this.live('PokerController');
      if (!c || !c.betListView || c.isClick) return 'no raise bar';
      c.betListView.node.active = true;
      c.currentBetMoneyOnSlider = amount;
      c.oldClickTime = 0;
      c.onToClick();
      return c.isClick ? 'sent' : 'not sent';
    },
    // Whether the page's buttons answer a press: every one of them reads isClick (PKC:395-433).
    pokerFree() {
      const c = this.live('PokerController');
      return Boolean(c) && !c.isClick;
    },
    // ---- The phase fish: the bundle's lobby (gfLobbyLayer), its jackpot history popup (PopupJackpotHistory1999 over gfJackpotHistory) and
    // a desk (gfGameLayer), as a player sees them.
    fish() {
      const popup = this.live('PopupJackpotHistory1999');
      const history = popup && popup.node.getComponent('gfJackpotHistory');
      const shown = (node) => Boolean(node && this.seen(node));
      return {
        scene: (this.scene() || {}).name || null,
        lobby: Boolean(this.buttonWith('onRoomNormalClick')),
        historyButton: Boolean(this.buttonWith('onBtnJPHistoryClick')),
        history: popup && this.seen(popup.node) ? {
          noJackpot: shown(history && history.noJackpotText),
          // What its table shows: every label under it, shown (a row's time, name, bet, amount).
          labels: history && history.table ? history.table.getComponentsInChildren(cc.Label).filter((l) => this.seen(l.node) && l.string).map((l) => l.string).slice(0, 40) : [],
        } : null,
        desk: Boolean(this.live('gfGameLayer')),
      };
    },
    // Every popup of the bundle shown over the desk (gfPopupBase: its tutorial on a first visit), closed by its own close button.
    fishPopupsClose() {
      const shown = this.all('gfPopupBase').filter((p) => this.seen(p.node) && p.btnClose && this.seen(p.btnClose));
      return shown.map((p) => (this.press(p.btnClose.getComponent(cc.Button)) ? p.node.name : `${p.node.name} (cannot be pressed)`));
    },
    // The desk's cameras as its touch listener (gfTouchListener: _camera = cc.Camera.main at its onEnable, T224/gfTouchListener.js:43-45)
    // sees them: the render type, the main camera, every camera and each listener's own.
    fishCamera() {
      const name = (c) => (c && c.node ? c.node.name : null);
      return {
        renderType: cc.game.renderType,
        main: name(cc.Camera.main),
        cameras: (cc.Camera.cameras || []).map(name),
        listeners: this.all('gfTouchListener').map((l) => ({ node: l.node.name, active: l.enabledInHierarchy, camera: name(l._camera) })),
      };
    },
    // Client defect D-CAM (HĐ-B §3.3): on engine 2.4.15 cc.Camera.main is set only by a camera's onEnable, and the desk's layer (with its
    // touch listener) is shown from gfGameScene.onLoad, before the scene's camera is enabled ⇒ the listener keeps a null camera and every
    // tap throws. What the fix will do, done by the page until the build carries it: each listener without a camera is given the main one.
    fishCameraGive() {
      const given = this.all('gfTouchListener').filter((l) => !l._camera && cc.Camera.main);
      given.forEach((l) => { l._camera = cc.Camera.main; });
      return given.length;
    },
    // D-CAM as a tap meets it, for a build judged as released: each listener's own _updateTouchPos (the one reader of its camera, called
    // by every touch with the touch's location; T224/gfTouchListener.js) handed the visible area's centre, the page giving it no camera.
    // An unpatched build throws there ("reading 'getScreenToWorldPoint'"); a patched one aims, whichever way its patch finds the camera
    // (the listener's own, or cc.Camera.main at use: client patch D-CAM). It only sets the aim point a tap would; it fires nothing.
    fishAim() {
      const name = (c) => (c && c.node ? c.node.name : null);
      const size = cc.view.getVisibleSize();
      const at = new cc.Vec2(size.width / 2, size.height / 2);
      return this.all('gfTouchListener').map((l) => {
        const seen = { node: l.node.name, active: l.enabledInHierarchy, cameraAtCall: name(l._camera), mainAtCall: name(cc.Camera.main) };
        try {
          l._updateTouchPos(at);
          return { ...seen, aimed: true };
        } catch (e) {
          return { ...seen, aimed: false, error: String((e && e.message) || e) };
        }
      });
    },
    fishHistoryClose() {
      const popup = this.live('PopupJackpotHistory1999');
      const button = popup && popup.btnClose && popup.btnClose.getComponent(cc.Button);
      return button && this.press(button) ? 'closed' : 'no close button on the history popup';
    },
    // ---- The phase fish4: room 4, "Đón Lộc Thần Tiền". The lobby's two gods' jackpots (LobbyJackpotHandler1999: each label runs to its
    // jackpot over 3 s, gfAnimateNumberLabel.onUpdateValueByCurrency, the value it holds its currentValue) and the room's button
    // (BtnGoldenRoom: onRoomClick "4").
    fishGodLobby() {
      const h = this.live('LobbyJackpotHandler1999');
      const label = (l) => {
        if (!l) return null;
        const animated = l.getComponent('gfAnimateNumberLabel');
        return { text: String(l.string), value: animated && typeof animated.currentValue === 'number' ? animated.currentValue : null, seen: this.seen(l.node) };
      };
      return { golden: label(h && h.txtGoldenGodJackpot), silver: label(h && h.txtSilverGodJackpot), room4: Boolean(this.buttonWith('onRoomClick', '4')) };
    },
    fishRoom(kind) {
      const button = this.buttonWith('onRoomClick', kind);
      return button ? this.press(button) : false;
    },
    // The god on the desk (GodManager1999 puts it in gfFishManager's listFish: GoldenGod1999 or SilverGod1999, FishGod1999's _FishID,
    // _FishKind) and where a tap lands on it: the centre of each of its box colliders, taken from the world to the page through the
    // touch listener's camera — the engine's own touch path run backwards (CCView.convertToLocationInView, then _convertPointWithScale,
    // then the camera's getScreenToWorldPoint as gfTouchListener._updateTouchPos does) — and each checked by running that path forward
    // from the point found: inside, the tap's world point lies in that collider (cc.Intersection.pointInPolygon, as getFishByPoint).
    fishGod() {
      const god = [...this.all('GoldenGod1999'), ...this.all('SilverGod1999')].find((g) => g.node.activeInHierarchy && !g._isDie && g._FishID);
      if (!god) return null;
      const listener = this.all('gfTouchListener').find((l) => l.enabledInHierarchy);
      const camera = (listener && listener._camera) || cc.Camera.main;
      const view = cc.view;
      const rect = cc.game.canvas.getBoundingClientRect();
      const dpr = view._devicePixelRatio || 1;
      const viewport = view._viewportRect;
      const targets = camera ? god.getComponents(cc.BoxCollider).filter((b) => b.world && b.world.points && b.world.points.length > 0).map((b) => {
        const points = b.world.points;
        const world = points.reduce((sum, p) => cc.v2(sum.x + p.x / points.length, sum.y + p.y / points.length), cc.v2(0, 0));
        const screen = camera.getWorldToScreenPoint(world, cc.v2());
        const x = rect.left + (screen.x * view._scaleX + viewport.x) / dpr;
        const y = rect.top + rect.height - (screen.y * view._scaleY + viewport.y) / dpr;
        const back = view.convertToLocationInView(x, y, { left: rect.left, top: rect.top, width: rect.width, height: rect.height }, cc.v2());
        view._convertPointWithScale(back);
        const landed = camera.getScreenToWorldPoint(back, cc.v2());
        return { x, y, inside: cc.Intersection.pointInPolygon(landed, points), onScreen: x > rect.left && x < rect.right && y > rect.top && y < rect.bottom };
      }) : [];
      return { fishId: god._FishID, kind: god._FishKind, camera: Boolean(camera), targets };
    },
    // The golden god's jackpot won by this seat, on screen (GoldenGod1999.onCompletedEffectDie ⇒ GodJackpotWinPopup1999.extendShow: its
    // winValue the 2043's wam).
    fishGodWon() {
      const popup = this.all('GodJackpotWinPopup1999').find((p) => this.seen(p.node));
      return popup ? { winValue: popup.winValue, text: popup.txtCoin ? String(popup.txtCoin.string) : null } : null;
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
// An empty value hides nothing and is kept: a check may need to see that a password went out empty (308's pwd, lr's).
function redact(value) {
  if (Array.isArray(value)) return value.map(redact);
  if (value && typeof value === 'object') return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, SECRET_KEYS.has(k) ? (v === '' ? '' : '…') : redact(v)]));
  if (typeof value === 'string' && /^[A-Za-z0-9._~+/=-]{24,}$/.test(value)) return '…';
  return value;
}
// Bắn Cá's frames (genb-fish-frames.mjs): its socket's path and its jackpot history's (BanCaWire.Path, BanCaHaiThanWire.JackpotHistoryPath).
const FISH = fishFrames();
const FISH_SOCKET = '/ws/banca';
const FISH_HISTORY = '/jackpothistory/fish';
// 1031 / 1001 the lobby's login, 1006 the room's address, 2001 the desk's, 1002 / 2029 / 2500 / 3000 what the server refuses with; the
// phase fish4's too: 1007 / 2033 the dragon's jackpot, 1012 / 2034 the gods', 2044 a god's warning, 2042 its items, 2043 its pop, 2057
// its leaving — and 2006 (a fish, the god among them) and 2007 (a hit sent, a catch told), there alone: the world's own elsewhere.
const FISH_KEPT = new Set([1031, 1001, 1006, 2001, 1002, 2029, 2500, 3000, 1007, 2033, 1012, 2034, 2044, 2042, 2043, 2057,
  ...(cfg.phase === 'fish4' ? [2006, 2007] : [])]);
// The fish's frames redacted as every other: 1031's token, 1006's desk token (tok) never kept.
const FISH_SECRET_KEYS = new Set(['tok', 'tk', 'tkn']);
function redactFish(value) {
  if (Array.isArray(value)) return value.map(redactFish);
  if (value && typeof value === 'object' && !(value instanceof Uint8Array)) {
    return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, FISH_SECRET_KEYS.has(k) ? '…' : redactFish(v)]));
  }
  return redact(value);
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
    this.fish = [];        // Bắn Cá's frames (/ws/banca, MessagePack {requestId, content}), decoded: which socket, which way, redacted
    this.fishRest = [];    // its jackpot history's answers: the request as sent, the answer's shape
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
    // Bắn Cá's jackpot history (HĐ-B §7): the request as the bundle built it, and what it was answered.
    if (url.pathname.toLowerCase() === FISH_HISTORY) {
      let body;
      try {
        body = await response.json();
      } catch {
        body = undefined;
      }
      const rows = Array.isArray(body?.data) ? body.data : null;
      rec.fishRest.push({
        atMs: rec.now(),
        asked: `${url.pathname}${url.search}`,
        http: response.status(),
        total: body?.total ?? null,
        rows: rows ? rows.length : null,
        keys: rows && rows[0] ? Object.keys(rows[0]) : null,
        jpTypes: rows ? [...new Set(rows.map((r) => r.jpType))] : null,
        dnStrings: rows ? rows.every((r) => typeof r.dn === 'string') : null,
      });
      rec.rest.push({ atMs: rec.now(), path: url.pathname, method: response.request().method(), http: response.status(), status: null, code: null, auth: null, message: null, data: rows ? rows.length : null });
      return;
    }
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
      // Bắn Cá's sockets: the lobby's, then each desk's, numbered as they open.
      const fishSocket = socketPath === FISH_SOCKET ? rec.fish.filter((f) => f.direction === 'opened').length + 1 : null;
      if (fishSocket) rec.fish.push({ atMs: rec.now(), socket: fishSocket, direction: 'opened', url: ws.url() });
      const record = (direction) => (frame) => {
        rec.frames.push({ atMs: rec.now(), path: socketPath, host: new URL(ws.url()).host, direction, ...parseFrame(frame.payload) });
        if (!fishSocket) return;
        const decoded = typeof frame.payload === 'string' ? null : FISH.decode(frame.payload);
        const requestId = decoded?.requestId ?? null;
        // The content of the frames a step reads; the world's own (fish, shots of others) by their id alone.
        const content = !decoded ? '(not a gf frame)' : FISH_KEPT.has(requestId) ? redactFish(decoded.content) : undefined;
        rec.fish.push({ atMs: rec.now(), socket: fishSocket, direction, requestId, content });
      };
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
// The loading scene's button is pressed only once it is shown and the client holds the captcha check's answer (pressLogin: the page
// waited for), again every 5 s while no popup is, as a player taps again. Each press is logged with the client's auth at that moment.
async function loginPopupWithImage(page, timeoutMs, pressLogin) {
  const deadline = Date.now() + timeoutMs;
  const presses = [];
  let lastPress = 0;
  let auth = null;
  for (;;) {
    const s = await page.evaluate(() => (window.__genb ? window.__genb.state() : null)).catch(() => null);
    const l = s?.login;
    if (l?.seen && l.box && imageIsTheServers(l) && !l.loading) return { ok: true, pressed: presses.length, presses, authLastSeen: auth, state: s };
    if (pressLogin && s && !l?.seen && Date.now() - lastPress > 5_000) {
      const tried = await page.evaluate(() => window.__genb.pressLogin()).catch(() => null);
      if (tried) auth = tried.auth;
      if (tried?.pressed) {
        presses.push({ auth: tried.auth });
        lastPress = Date.now();
      }
    }
    if (Date.now() > deadline) return { ok: false, pressed: presses.length, presses, authLastSeen: auth, state: s };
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
  rec.step('boot: the login popup with a captcha image', booted.ok, { pressedLoginButton: booted.pressed, presses: booted.presses, authLastSeen: booted.authLastSeen ?? null, login: booted.state?.login ?? null, scene: booted.state?.scene ?? null });
  const profile = rec.profiles[0];
  const urls = [];
  const walk = (v) => (Array.isArray(v) ? v.forEach(walk) : v && typeof v === 'object' ? Object.values(v).forEach(walk) : typeof v === 'string' && /^(https?|wss?):\/\//.test(v) && urls.push(v));
  walk(profile?.body);
  // The security tab's download button: the store and help pages it opens for a player, never fetched by the page (SimmsJsonRest.Totp.cs).
  const playerLinks = ['https://play.google.com/store/apps/details?id=com.google.android.apps.authenticator2', 'https://apps.apple.com/app/google-authenticator/id388497605', 'https://support.google.com/accounts/answer/1066447'];
  const offSite = urls.filter((u) => new URL(u).host !== cfg.host && !playerLinks.includes(u));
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

  // 6. Reloaded: back in through the session check, no login. Then every socket the page had logged in on before the reload logged in
  // again, before step 7 ends the login — the Live socket among them, waited for before the reload too. It opens with the phishing
  // warning over the lobby (PopupWarningPhishing.show → WSLiveGamesHandle.connectWS; Go88 T630, Hitclub T631, :192), about 5 s after the
  // card socket: about when the lobby shows. Its LogIn, reaching the server after the login ended, would be refused with the same 105
  // (LogInRefused), and the page closes every socket at once on the first 105 it reads (onTokenExpired): the sweep never tried, which
  // step 7 refuses. The profile has the warning off since 17/12 (warningPhishing.active false): no popup, no Live socket, none waited for.
  const warned = profile.body?.warningPhishing?.active !== false;
  const loggedIn = (f) => f.direction === 'received' && f.type === 1 && f.frame?.[1] === true;
  const liveBefore = !warned || await frameAfter(rec, 0, (f) => f.path === '/ws/live' && loggedIn(f), 30_000);
  const socketsBefore = [...new Set(rec.frames.filter(loggedIn).map((f) => f.path))].sort();
  mark = rec.rest.length;
  frames = rec.frames.length;
  await page.reload();
  const back = await lobbyShowing(page, moved.gold, 120_000);
  const relogged = {};
  for (const socketPath of socketsBefore) {
    relogged[socketPath] = (await frameAfter(rec, frames, (f) => f.path === socketPath && loggedIn(f), 30_000))?.atMs ?? null;
  }
  const verified = rec.rest.slice(mark).find((r) => r.path === '/api/user/verify');
  rec.step('reloaded: back in the lobby through /api/user/verify, no login; every socket logged in again', back.ok && verified?.http === 200
    && verified.status === 'OK' && verified.data === 1 && !rec.rest.slice(mark).some((r) => r.path === '/api/user/login')
    && rec.frames.slice(frames).some((f) => f.direction === 'received' && f.cmd === 100)
    && Boolean(liveBefore) && socketsBefore.every((socketPath) => relogged[socketPath] !== null),
    { verify: verified ?? null, sockets: relogged });

  // 7. The login ends in the database, found by the sweep (2 s here): the page reads a 105 and leaves, one popup, its OK back to the login
  // popup.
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
  // Which sockets the page closes itself, and when: onTokenExpired calls closeSocket on all three handles (Go88 BS:150-152, Hitclub
  // BS:151-153), each its socket's close() (WHB:160). Watched on WebSocket.prototype.close, the client left as it is; a close from the
  // server is not one.
  await page.evaluate(() => {
    window.__genbPopup1Asked = 0;
    window.__genbClosedByPage = [];
    const close = WebSocket.prototype.close;
    WebSocket.prototype.close = function (...args) {
      window.__genbClosedByPage.push([new URL(this.url).pathname, Date.now()]);
      return close.apply(this, args);
    };
  });
  query(`UPDATE identity.login SET expires_at = now() - interval '1 second' WHERE player_id = ${id} AND revoked_at IS NULL`);
  // The server tells EVERY socket [1,false,105,…] then closes it (SimmsJsonSocketDialect.cs:190-197; proven, card, mini and Live, in
  // SocketGatewayTests.GenerationB.cs:153-160); the page's onTokenExpired runs at the first it reads and closes every socket at once,
  // so a 105 still in flight to another socket may never be read. What the player gets is what is checked: a 105 read, then
  // within 1 s every socket closed by the page itself (a page that heard nothing would be closed by the server alone); nothing else
  // received, pongs aside ([6,0,n], the client's ping every 5 s): no kick [2,…] (the other way out), no LogIn refused for another reason.
  const is105 = (f) => f.direction === 'received' && f.type === 1 && f.frame?.[1] === false && f.frame?.[2] === 105;
  const first105 = await frameAfter(rec, frames, (f) => socketsBefore.includes(f.path) && is105(f), 30_000);
  // The sweep's 105, not a LogIn's answer: no socket sent a LogIn [1,…] between the end and the first 105.
  const loggingIn = first105
    ? rec.frames.slice(frames).filter((f) => f.direction === 'sent' && f.type === 1 && socketsBefore.includes(f.path) && f.atMs <= first105.atMs)
    : [];
  const msAfter = (socketPath, test) => {
    const found = rec.frames.slice(frames).find((f) => f.path === socketPath && test(f));
    return found && first105 ? found.atMs - first105.atMs : null;
  };
  const isClosed = (f) => f.direction === 'closed';
  if (first105) await until(() => socketsBefore.every((socketPath) => msAfter(socketPath, isClosed) !== null), 1_500);
  const byPage = (await page.evaluate(() => window.__genbClosedByPage).catch(() => null)) ?? [];
  const closedByPage = (socketPath) => {
    const found = byPage.find(([closedPath]) => closedPath === socketPath);
    return found && first105 ? found[1] - rec.startedAt - first105.atMs : null;
  };
  const sockets = Object.fromEntries(socketsBefore.map((socketPath) => [socketPath, {
    told105: msAfter(socketPath, is105), closedByPage: closedByPage(socketPath), closed: msAfter(socketPath, isClosed),
  }]));
  const others = rec.frames.slice(frames).filter((f) => f.direction === 'received' && socketsBefore.includes(f.path) && f.type !== 6 && !is105(f));
  rec.step('the login past its lifetime: the sweep\'s [1,false,105,…] read; within 1 s every socket closed by the page; nothing else received',
    Boolean(first105) && loggingIn.length === 0
      && Object.values(sockets).every((socket) => socket.closedByPage !== null && socket.closedByPage <= 1_000 && socket.closed !== null)
      && others.length === 0,
    { first: first105 ? { socket: first105.path, frame: first105.frame } : null, logInSentSinceTheEnd: loggingIn.map((f) => f.path), sockets,
      others: others.map((f) => f.frame ?? f.text ?? null) });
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
    { ok: okPressed, presses: afterExpiry.presses, login: afterExpiry.state?.login ?? null, scene: afterExpiry.state?.scene ?? null });

  // 8. Condition 12: a stored session that ended, a saved password, auto-login on (what a build that saved passwords leaves —
  // RMCAutoSavePassword, PopupDangKy after a sign-up), reloaded on a phone. Hitclub's LoadingScene (patched source): the session check
  // answers 401 ⇒ resettoken clears the stored session and showLoginUi follows (LS:476-482); with no session left _showLoginUi goes to
  // loadPublicLobby, and with no public lobby to showUiLogin — the progress bar off, the login buttons on (LS:1069, :542-555). The player
  // presses "Đăng nhập": the captcha is always asked (needAuth), so onClickDangNhap turns auto-login off and shows the popup as it is (LS:584)
  // — a login with the saved password, hidden behind a popup of scale 0, would come only before the captcha's answer is in (the test presses
  // after it, as every press of that button: pressLogin), and the server asks for the captcha (code 400, auth 1). Either way the player must
  // end on the popup with an image, not behind the loading.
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
    { autoLogins, presses: condition12.presses, autoLogin: condition12.state?.autoLogin ?? null, login: condition12.state?.login ?? null, scene: condition12.state?.scene ?? null });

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
    { taps, logOut: logOutAnswered?.frame ?? null, logoutAsked: Boolean(logoutAsked), revoked: Boolean(revoked), presses: backToLogin.presses });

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
  rec.step('boot: the login popup with a captcha image', booted.ok, { presses: booted.presses, login: booted.state?.login ?? null });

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
  rec.step('boot: the login popup with a captcha image', booted.ok, { pressedLoginButton: booted.pressed, presses: booted.presses, authLastSeen: booted.authLastSeen ?? null, login: booted.state?.login ?? null, scene: booted.state?.scene ?? null });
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

// ---- E2E_PHASE=cards at Tiến Lên (E2E_CARD_GID 1: Đếm Lá 2001, 11: Miền Nam 3001; card-table steps B4, B5; e2e plan E4): the page plays
// rounds through its own buttons against a second seat on node's socket, as the Sâm round above. Before the first start the table must
// show the game's name and its stake (300 and 307 under the client's gid); every free trick the page leads is one it was told: the pass
// button hidden, the table cleared — on Miền Nam within the 251 that says nR true (the patched client V1 follows nR, TLMN:625-661, 685-711),
// and three of them are demanded (MIN_FREE_TO_PAGE); Đếm Lá's frames never say nR. Halfway through the first round the page is reloaded and
// comes back to its seat by cmd 100's lr. Each 252: every m the ledger's balance, the page's seat showing its own.
const TL_CONTROLLERS = { 1: 'TLDLController', 11: 'TLMNRemakeController' };
// The game's scene (its bundle's config: tldl/TLDL/TLDLScene.fire, tlmnremake/TLMNRemake/TLMNRemakeScene.fire): the room list shows in it
// while the table's controller still sleeps.
const TL_SCENES = { 1: 'TLDLScene', 11: 'TLMNRemakeScene' };
const TL_NAMES = { 1: 'TIẾN LÊN ĐẾM LÁ', 11: 'TIẾN LÊN MIỀN NAM' };   // getNameGame (TLDLController.ts:174-176; TLMNRemakeController.ts:183-185)
const MIN_FREE_TO_PAGE = 3;
const TL_MOST_ROUNDS = 4;
const TL_RESULT_MS = 8_000;

// The page's move on its turn, through its own buttons: the move's cards lifted, and no other (a tap toggles a card; the hand takes taps
// only once it is dealt, TLMN/TLDL callbackCardSetReady), then "Đánh"; or "Bỏ lượt".
async function pagePlays(page, ctl, move) {
  if (move.cmd !== 253) return { by: 'page', pass: await page.evaluate((name) => window.__genb.tlPress(name, 'pass'), ctl) };
  const now = await page.evaluate((name) => window.__genb.tl(name), ctl);
  const picks = [];
  for (const card of [...now.picked.filter((c) => !move.cs.includes(c)), ...move.cs.filter((c) => !now.picked.includes(c))]) {
    picks.push(await page.evaluate(([name, c]) => window.__genb.tlPick(name, c), [ctl, card]));
    await sleep(250);
  }
  const lifted = (await page.evaluate((name) => window.__genb.tl(name), ctl)).picked;
  return {
    by: 'page', cards: move.cs, picks, lifted,
    play: sameCards(lifted, move.cs) ? await page.evaluate((name) => window.__genb.tlPress(name, 'play'), ctl) : 'not pressed: other cards lifted',
  };
}
const taken = (action) => action.pass === 'pressed' || action.play === 'pressed';
// The moves a seat made in a round, as a socket was told them: its 251s, and the 252's fP when its play ended the round.
const madeBy = (frames, id) => frames.filter(cmd(MOVE)).filter((f) => f[1].fP?.uid === id).length
  + frames.filter(cmd(FINISH)).filter((f) => f[1].fP?.uid === id && f[1].fP.dCs?.length > 0).length;

async function tienLenCardsPhase(browser, rec, shots) {
  const gid = cfg.gid;
  const game = TIEN_LEN[gid];
  const ctl = TL_CONTROLLERS[gid];
  const mienNam = gid === 11;
  const site = genbSite({ base: cfg.base, siteAddress: env.E2E_SITE_ADDRESS, query });
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  await attach(context, rec);
  const page = await context.newPage();
  rec.page = page;
  await watchPage(context, page, rec);
  const ownerId = playerId(cfg.username);
  const guestId = playerId(second.username);
  const ledgerBefore = { owner: ledger(cfg.username), guest: ledger(second.username) };
  const tl = () => page.evaluate((name) => window.__genb.tl(name), ctl);

  // 1. In, with auto-login on.
  await page.goto(cfg.base);
  const booted = await loginPopupWithImage(page, 150_000, true);
  rec.step('boot: the login popup with a captcha image', booted.ok, { pressedLoginButton: booted.pressed, presses: booted.presses, authLastSeen: booted.authLastSeen ?? null, login: booted.state?.login ?? null, scene: booted.state?.scene ?? null });
  const right = await logInThroughPopup(page, rec, cfg.username, cfg.password, true);
  const lobby = await lobbyShowing(page, ledgerBefore.owner.gold, 60_000);
  rec.step('logged in: the lobby, the label = the ledger', right.login?.code === 200 && lobby.ok, { labels: lobby.state?.labels ?? lobby.last?.state?.labels, ledger: ledgerBefore.owner });

  // 2. The game's tile (vgcg_1, vgcg_11: LobbyConstants.ts:9, 18): its scene, its room list, a 300 of its gid.
  const fromTile = rec.frames.length;
  const tile = await waitFor(page, (id) => {
    const opened = window.__genb.openGame(id);
    return { ok: opened !== 'no tile', opened, tiles: window.__genb.tiles() };
  }, `vgcg_${gid}`, 30_000, `the tile vgcg_${gid}`);
  const listed = await waitFor(page, ([name, scene]) => {
    const s = window.__genb.tl(name);
    return { ok: s.scene === scene && s.quickPlay, s };
  }, [ctl, TL_SCENES[gid]], 120_000, `the room list of ${game.name}`);
  const list300 = await frameAfter(rec, fromTile, onCard('sent', (f) => f.cmd === 300), 20_000);
  rec.step(`the ${game.name} tile: its scene, its room list, a 300 of gid ${gid} sent`, listed.ok && bodyOf(list300)?.gid === gid,
    { tapped: tile.ok ? tile.opened : tile.last, sent300: bodyOf(list300) ?? null, scene: listed.s?.scene ?? listed.last?.s?.scene });
  await page.screenshot({ path: path.join(cfg.artifacts, `rooms-${shots.tag}.png`) });

  // 3. Quick play: 307 of the gid, its ri, the join, the table — and on it the game's name and the stake of ri, before anything starts.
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
  const stakeWords = await page.evaluate((b) => window.__genb.formatMoney(b), ri?.b ?? 0);
  const seated = await waitFor(page, ([name, words]) => {
    const s = window.__genb.tl(name);
    return { ok: s.table && !s.quickPlay && s.money !== null && s.stake === words, s };
  }, [ctl, stakeWords], 20_000, 'the table on screen');
  rec.step(`quick play: 307 gid ${gid} inc false sent; ri a pool under gid ${gid}; [3,"Simms",rid,""]; [3,true,0,table,""]; 202 gS 1, each row As, pi and a; the table on screen`,
    pressed && bodyOf(asked)?.gid === gid && bodyOf(asked)?.inc === false && ri?.gid === gid && ri.rid >= 2_000_000_000
    && JSON.stringify(joinSent?.frame) === JSON.stringify([3, 'Simms', ri.rid, '']) && joined?.frame?.[1] === true && tableId > 0
    && bodyOf(snapshot)?.gS === 1 && bodyOf(snapshot).ps.every((row) => row.As && typeof row.pi === 'boolean' && row.a === '') && seated.ok,
    { ri: ri ?? null, joined: joined?.frame ?? null, money: seated.s?.money ?? seated.last?.s?.money });
  const onScreen = seated.s ?? seated.last?.s ?? {};
  await page.screenshot({ path: path.join(cfg.artifacts, `table-${shots.tag}.png`) });
  rec.step(`before the start, the table shows the game's name (${TL_NAMES[gid]}, or its image) and the stake of ri (${ri?.b}: "${stakeWords}")`,
    typeof stakeWords === 'string' && onScreen.stake === stakeWords && (onScreen.name === TL_NAMES[gid] || (onScreen.name === null && onScreen.nameImage)),
    { name: onScreen.name, nameImage: onScreen.nameImage, stake: onScreen.stake, stakeWords, b: ri?.b, scene: onScreen.scene, screenshot: `table-${shots.tag}.png` });

  // 4. The second seat, on node's socket: the same pool, the same table.
  const guestSession = await site.logIn(cfg.profilePath, second.username, second.password);
  const guest = await site.cardSocket(cfg.profilePath, guestSession);
  const lobbyFrame = (command, extra) => [6, 'Simms', 'channelPlugin', { cmd: command, aid: '1', gid, ...extra }];
  let at = guest.card.frames.length;
  guest.card.send(lobbyFrame(307, { aid: 1, inc: false }));
  const guestTicket = await guest.card.next(cmd(307), 15_000, at);
  at = guest.card.frames.length;
  guest.card.send([3, 'Simms', guestTicket?.[1]?.ri?.rid, '']);
  const guestJoined = await guest.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
  rec.step('the second seat (node) is sent to the same pool and lands at the same table', guestTicket?.[1]?.ri?.rid === ri.rid && guestJoined?.[1] === true && guestJoined[3] === tableId);
  await sleep(1_000);

  const freeToPage = [];
  const runs = [];
  let reload = null;
  let pageHand = [];
  // Kept as it grows: a run that fails still leaves every round's actions in the artifact.
  rec.cardsRun = { gid, book: game.book, tableId, runs, freeToPage };
  for (let number = 1; number <= TL_MOST_ROUNDS; number++) {
    const played = runs.filter((r) => !r.instant).length;
    if (reload && played >= 1 && freeToPage.filter((f) => f.ok).length >= (mienNam ? MIN_FREE_TO_PAGE : 1)) break;
    if (number > 1) await sleep(TL_RESULT_MS);
    const accountsBefore = ledgerAccounts(query);
    const roundFrom = rec.frames.length;
    const startGuest = guest.card.frames.length;
    // The other seat ready (once the table waits again: a ready during the result is dropped), then the page's start button.
    let startShown = { ok: false };
    for (let attempt = 0; attempt < 10 && !startShown.ok; attempt++) {
      guest.card.send([5, 'Simms', tableId, { cmd: 5 }]);
      startShown = await waitFor(page, (name) => ({ ok: window.__genb.tl(name).start }), ctl, 2_500, 'the start button').catch(() => ({ ok: false }));
    }
    from = rec.frames.length;
    const started = startShown.ok ? await page.evaluate((name) => window.__genb.tlPress(name, 'start'), ctl) : 'no start button';
    const startSent = await frameAfter(rec, from, onCard('sent', (f) => f.cmd === 5));
    const first = await frameAfter(rec, from, onCard('received', (f) => f.cmd === DEAL || f.cmd === FINISH));
    rec.step(`round ${number}: the start pressed, {cmd:5} sent, a 250 (or a win at the deal, a 252)`, started === 'pressed' && Boolean(startSent) && Boolean(first), { started });
    const round = query(`SELECT id FROM game.card_round WHERE table_id = ${tableId} ORDER BY id DESC LIMIT 1`);
    const run = { number, round, instant: first.cmd === FINISH, actions: [], untaken: [], free: [] };
    runs.push(run);
    let otherHand = [];
    if (!run.instant) {
      const guestDeal = await guest.card.next(cmd(DEAL), 20_000, startGuest);
      const shown = await waitFor(page, ([name, n]) => {
        const s = window.__genb.tl(name);
        return { ok: s.hand.length === n, s };
      }, [ctl, 13], 15_000, 'the hand on screen');
      pageHand = bodyOf(first)?.cs ?? [];
      otherHand = guestDeal?.[1]?.cs ?? [];
      rec.step(`round ${number}: 250 with lpi of both and thirteen cards, the thirteen on screen; the other seat's none of them`,
        [ownerId, guestId].every((id) => bodyOf(first)?.lpi?.includes(id)) && pageHand.length === 13 && otherHand.length === 13
        && pageHand.every((c) => !otherHand.includes(c)) && shown.ok && sameCards(shown.s.hand, pageHand), { onScreen: shown.s?.hand?.length ?? shown.last?.s?.hand?.length });
      if (number === 1) await page.screenshot({ path: path.join(cfg.artifacts, `dealt-${shots.tag}.png`) });
      run.dealt = { page: [...pageHand], other: [...otherHand] };

      // The play: the other seat's socket is the clock (every 251, in order).
      let pageActedOn = -1;
      let guestActedOn = -1;
      let hold = false;
      const finishAt = Date.now() + 240_000;
      const finished = () => guest.card.frames.slice(startGuest).find(cmd(FINISH));
      while (!finished() && Date.now() < finishAt) {
        const turns = guest.card.frames.slice(startGuest).filter(cmd(MOVE));
        const last = turns.at(-1)?.[1];
        const plays = turns.map((t) => t[1].fP).filter((fP) => fP?.dCs?.length);
        const lastPlay = plays.at(-1) ?? null;
        const down = plays.reduce((n, fP) => n + fP.dCs.length, 0);
        const toAct = last ? last.tP?.uid : bodyOf(first)?.tP?.uid;
        // A free trick as each client reads it: Miền Nam the 251's nR (V1), Đếm Lá its own last play or none (TLDL).
        const freeFor = (id) => (mienNam ? (last ? last.nR === true : true) : lastPlay === null || lastPlay.uid === id);
        if (toAct === guestId && guestActedOn !== turns.length && !hold) {
          if (!reload && number === 1 && down >= 8) {
            hold = true;
          } else {
            guestActedOn = turns.length;
            const hand = otherHand.filter((c) => !plays.some((fP) => fP.uid === guestId && fP.dCs.includes(c)));
            const free = freeFor(guestId);
            const move = chooseMove(hand, free ? null : lastPlay?.dCs, free);
            guest.card.send([5, 'Simms', tableId, move]);
            run.actions.push({ by: 'node', move });
          }
        }
        if (hold && !reload) {
          const before = await tl();
          from = rec.frames.length;
          await page.reload();
          const lobbyBack = await frameAfter(rec, from, onCard('received', (f) => f.cmd === 100), 90_000);
          const rejoin = await frameAfter(rec, from, onCard('sent', (f) => f.type === 3), 90_000);
          const answer = await frameAfter(rec, from, onCard('received', (f) => f.type === 3), 30_000);
          const resume = await frameAfter(rec, from, onCard('received', (f) => f.cmd === 202), 30_000);
          const back = await waitFor(page, ([name, n]) => {
            const s = window.__genb.tl(name);
            return { ok: s.table && s.hand.length === n, s };
          }, [ctl, before.hand.length], 60_000, 'the table back on screen');
          const lr = bodyOf(lobbyBack)?.lr;
          const ownRow = bodyOf(resume)?.ps?.find((row) => row.uid === ownerId);
          const otherRows = bodyOf(resume)?.ps?.filter((row) => row.uid !== ownerId) ?? [];
          reload = { cardsBefore: before.hand.length, lr: lr ? { gid: lr.gid, rid: lr.rid } : null, rejoin: rejoin?.frame ?? null, answer: answer?.frame ?? null, re: bodyOf(resume)?.re, gS: bodyOf(resume)?.gS };
          rec.step(`the page reloaded mid-round: cmd 100 lr under gid ${gid} names the table; [3,"Simms",rid,"",true]; [3,true,0,rid,""]; 202 re:true gS 4 with its own hand on its own row, no other's cs; the same hand on screen`,
            lr?.gid === gid && lr.rid === tableId && JSON.stringify(rejoin?.frame) === JSON.stringify([3, 'Simms', tableId, '', true]) && answer?.frame?.[1] === true
            && bodyOf(resume)?.re === true && bodyOf(resume)?.gS === 4 && sameCards(ownRow?.cs, before.hand) && otherRows.every((row) => !('cs' in row))
            && back.ok && sameCards(back.s.hand, before.hand), reload);
          await page.screenshot({ path: path.join(cfg.artifacts, `resumed-${shots.tag}.png`) });
          hold = false;
          continue;
        }
        if (toAct === ownerId && pageActedOn !== turns.length) {
          const free = freeFor(ownerId);
          // What the page shows on its turn; on a free trick, once the client has cleared the table (forceResetNewRound, 0.7 s after the play).
          // "Đánh" shows on a free trick; on a play to beat only when a card of the hand beats it (danhBai hides it otherwise).
          const ready = await waitFor(page, ([name, f]) => {
            const s = window.__genb.tl(name);
            return { ok: s.myTurn && (f ? s.play && !s.pass && s.onTable === 0 : s.play || s.pass), s };
          }, [ctl, free], 5_000, 'the page\'s turn').catch((e) => ({ ok: false, last: { s: String(e).slice(0, 200) } }));
          const s = ready.s ?? ready.last?.s;
          if (!ready.ok && !(s && s.myTurn)) {
            await sleep(300);
            continue;
          }
          const move = chooseMove(s.hand, free ? null : lastPlay?.dCs, free);
          const action = await pagePlays(page, ctl, move);
          if (!taken(action)) {
            // Not taken (the hand takes no tap while it is dealt): looked at again, the turn still the page's.
            run.untaken.push(action);
            await sleep(300);
            continue;
          }
          pageActedOn = turns.length;
          run.actions.push(action);
          if (free && last) {
            const entry = { round: number, turn: turns.length, nR: last.nR ?? null, passHidden: s ? !s.pass : null, tableCleared: s ? s.onTable === 0 : null };
            entry.ok = ready.ok && (mienNam ? last.nR === true : last.nR === undefined);
            freeToPage.push(entry);
            run.free.push(entry);
          }
        }
        await sleep(300);
      }
      const pageActions = run.actions.filter((x) => x.by === 'page');
      const pageTold = Boolean(await frameAfter(rec, roundFrom, onCard('received', (f) => f.cmd === FINISH), 15_000));
      // Every move of the page's seat on the wire came from a press of the page that took — none from the server's clock.
      const wire = guest.card.frames.slice(startGuest);
      const pageMoves = madeBy(wire, ownerId);
      rec.step(`round ${number}: it ends, a 252 to both seats; every move of the page's seat on the wire is a press of the page that took`,
        Boolean(finished()) && pageTold && pageMoves === pageActions.length && pageActions.some((x) => x.play === 'pressed'),
        { actions: run.actions.length, pageMoves, pagePresses: pageActions.length, untaken: run.untaken.length, finished: Boolean(finished()), pageTold, lastPresses: pageActions.slice(-3), lastUntaken: run.untaken.slice(-2) });
    }

    // Every 251 of the round, as the page was told it: its seat to act, pS 3; Miền Nam's nR on every one, true exactly after a pass (two
    // seats), Đếm Lá none.
    const pageFrames = rec.frames.slice(roundFrom).filter((f) => f.path === '/ws/card' && f.direction === 'received');
    const moves = pageFrames.filter((f) => f.cmd === MOVE).map((f) => bodyOf(f));
    const badMoves = moves.filter((m) => m.tP?.pS !== 3 || (mienNam ? typeof m.nR !== 'boolean' || m.nR !== !(m.fP?.dCs?.length > 0) : m.nR !== undefined));
    rec.step(`round ${number}: every 251 the page was told names the seat to act with pS 3, ${mienNam ? 'nR on every one, true exactly on the free tricks' : 'no nR'}`, badMoves.length === 0,
      { moves: moves.length, bad: badMoves.slice(0, 3) });

    // The books: the 252's m = the ledger, the page's seat shows its own; Settled under the game; only the two seats and the rake moved.
    await sleep(1_500);
    const finish = guest.card.frames.slice(startGuest).find(cmd(FINISH));
    const ledgerAfter = { owner: ledger(cfg.username), guest: ledger(second.username) };
    const told = [...(finish[1].fP ? [finish[1].fP] : []), ...finish[1].ps].map((p) => ({ uid: p.uid, m: p.m, mX: p.mX }));
    const gold = { [ownerId]: ledgerAfter.owner.gold, [guestId]: ledgerAfter.guest.gold };
    const money = await waitFor(page, ([name, g]) => {
      const s = window.__genb.tl(name);
      return { ok: s.money === g, s };
    }, [ctl, ledgerAfter.owner.gold], 15_000, 'the seat\'s money on screen');
    const moved = movedAccounts(accountsBefore, ledgerAccounts(query));
    const net = roundNet(query, round);
    rec.step(`round ${number}: 252 — every m the ledger's balance, the page's seat shows its own; Settled under ${game.book}; on the ledger only the two seats and one rake account moved`,
      told.length === 2 && told.every((p) => p.m === gold[p.uid]) && money.ok && query(`SELECT game_id || ':' || status FROM game.card_round WHERE id = ${round}`) === `${game.book}:2`
      && roundMoved(net, moved, [ownerId, guestId]), { told, ledgerAfter, round: net, onScreen: money.s?.money ?? money.last?.s?.money });
    await page.screenshot({ path: path.join(cfg.artifacts, `finished-${shots.tag}-${number}.png`) });

    // K3: before the 252, no frame told the page a card the other seat was dealt; it was told its own.
    if (!run.instant) {
      const end = pageFrames.findIndex((f) => f.cmd === FINISH);
      let ownTold = 0;
      const leaks = [];
      for (const f of pageFrames.slice(0, end < 0 ? undefined : end)) {
        for (const holder of holders(f.frame)) {
          if ((holder.cmd === DEAL || holder.uid === ownerId) && holder.cs.every((c) => !otherHand.includes(c))) ownTold++;
          else leaks.push({ cmd: f.cmd, uid: holder.uid ?? null });
        }
      }
      rec.step(`round ${number}: no frame before the 252 told the page a card of the other seat, and it was told its own hand`, leaks.length === 0 && ownTold >= 1, { ownTold, leaks: leaks.slice(0, 5) });
    }
  }
  const good = freeToPage.filter((f) => f.ok);
  rec.step(mienNam
    ? `the page led ${MIN_FREE_TO_PAGE} free tricks or more, each told by nR true and shown as one (no pass button, the table cleared)`
    : 'every free trick the page led was shown as one (no pass button, the table cleared), none told by nR',
  (mienNam ? good.length >= MIN_FREE_TO_PAGE : good.length >= 1) && good.length === freeToPage.length && Boolean(reload),
  { freeToPage, rounds: runs.length, reloaded: Boolean(reload) });

  // K8: every 300 the page sent from the tile on names the gid.
  const lists = rec.frames.slice(fromTile).filter(onCard('sent', (f) => f.cmd === 300)).map((f) => bodyOf(f)?.gid);
  rec.step(`K8: every 300 the page sent in the scene names gid ${gid}`, lists.length > 0 && lists.every((g) => g === gid), { gids: lists });
  rec.cardsRun = { gid, book: game.book, tableId, runs, freeToPage, reload, otherSeatFrames: guest.card.frames.filter((f) => !cmd(100)(f)) };
  guest.card.socket.close();
  await context.close();
}

// ---- E2E_PHASE=cards at Poker (E2E_CARD_GID 6, Sunwin's game 6; card games 2, step P2; docs/cong/go88/HOP-DONG-POKER.md): the page plays
// a round through its own buttons against two seats on node's sockets, the way genb-poker-wire.mjs plays one without a browser:
//   1. in, the lobby's Poker tile (vgcg_6, LobbyConstants.ts:14), its scene and room list, a 300 of gid 6
//   2. quick play as the client makes it for a game that buys in (BaseScene.onReceiveQuickPlay → bookRoom → onBookRoomResponse →
//      GamePlayManager.joinRoomAndBuyIn, GPM:378-386): 307, then 315 {rid: the pool} answered with the table, then
//      [3,"Simms",table,"",null,{m: mMBI}] — the page buys the least, 40 stakes —, 202 gS 1, 699, the table on screen with its chips
//   3. two seats on node's sockets join the same pool buying 50 and 45 stakes; their readies, the page's own (sent by the page, or its button
//      pressed), 754, 750: the page's two cards on screen
//   4. the play: the page presses "Theo" or "Xem" on each of its turns; the 50-stake seat calls or checks; the 45-stake seat calls before the
//      flop and goes all in on it — the page's call is then all of its chips, and the board runs out (753 tP {uid:""}, 752 fP {uid:""})
//   5. on the flop, at a node seat's turn, the page is reloaded: cmd 100 lr {gid:6, rid, pwd:""}, [3,"Simms",rid,"",true], 202 re 1 with its
//      own two cards on its own row and no other's, its two cards and the flop back on screen (the node seat waits for it, 15 s at the most)
//   6. the 752: every row's iw its mX above 0, m the table stack on the ledger, the page's chips on screen; the round Settled under 6, each
//      stack moved by its mX and the rake by what they lost together; no frame before it told the page a card it may not see (K3); every
//      move of the page's seat on the wire was a press of the page
const POKER = 6;
const POKER_TILE = 'vgcg_6';
const POKER_SCENE = 'MainPoker';            // subgames/poker/Poker/MainPoker.fire
const PK = { DEAL: 750, TURN: 751, FINISH: 752, STREET: 753, COUNTDOWN: 754, RAISE: 757, CALL: 758, CHECK: 760, BOOK: 315, BUY_IN: 699 };
const POKER_HOLD_MS = 15_000;
// A seat on node's socket stands for a person's page, which cannot move before its own bar shows: the page gives the turn when its deal or
// its street has been drawn (PokerController finishPhatBai / newTurnRound's callFunc: 0.8 + 0.18 x (2n - 1) s for a deal of n, ~0.5 s for
// a street — PokerClock.DealAnimation / StreetAnimation, as the server's bots wait). A move before that is answered while the page still
// draws, and the page's late nextTurn of the seat before then hides the bar the 751 just gave it.
const POKER_DEAL_SHOWN_MS = 2_500;
const POKER_STREET_SHOWN_MS = 1_000;
const POKER_BAD_RAISE = 'Mức tố không hợp lệ.';
const isNobody = (node) => Boolean(node) && typeof node === 'object' && node.uid === '';
const sameList = (a, b) => Array.isArray(a) && Array.isArray(b) && a.length === b.length && a.every((c, i) => c === b[i]);

async function pokerCardsPhase(browser, rec, shots) {
  const site = genbSite({ base: cfg.base, siteAddress: env.E2E_SITE_ADDRESS, query });
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  await attach(context, rec);
  const page = await context.newPage();
  rec.page = page;
  await watchPage(context, page, rec);
  const ownerId = playerId(cfg.username);
  const longId = playerId(second.username);
  const middleId = playerId(third.username);
  const stackOf = (id) => Number(query(`SELECT coalesce(sum(balance), 0) FROM ledger.account WHERE owner_id = ${id} AND kind = 3`));
  const mainOf = (id) => Number(query(`SELECT coalesce(sum(balance), 0) FROM ledger.account WHERE owner_id = ${id} AND kind = 1`));
  const before = ledger(cfg.username);
  const pk = () => page.evaluate(() => window.__genb.poker()).catch((e) => ({ evaluateError: String(e).slice(0, 200) }));
  const run = { pageActions: [], nodeActions: [], untaken: [], runOutStreets: 0 };
  rec.cardsRun = run;

  // 1. In, the tile, the room list.
  await page.goto(cfg.base);
  const booted = await loginPopupWithImage(page, 150_000, true);
  rec.step('boot: the login popup with a captcha image', booted.ok, { pressedLoginButton: booted.pressed, presses: booted.presses, authLastSeen: booted.authLastSeen ?? null, login: booted.state?.login ?? null, scene: booted.state?.scene ?? null });
  const right = await logInThroughPopup(page, rec, cfg.username, cfg.password, true);
  const lobby = await lobbyShowing(page, before.gold, 60_000);
  rec.step('logged in: the lobby, the label = the ledger', right.login?.code === 200 && lobby.ok, { labels: lobby.state?.labels ?? lobby.last?.state?.labels, ledger: before });
  const fromTile = rec.frames.length;
  const tile = await waitFor(page, (id) => {
    const opened = window.__genb.openGame(id);
    return { ok: opened !== 'no tile', opened, tiles: window.__genb.tiles() };
  }, POKER_TILE, 30_000, `the tile ${POKER_TILE}`);
  const listed = await waitFor(page, (scene) => {
    const s = window.__genb.poker();
    return { ok: s.scene === scene && s.quickPlay, s };
  }, POKER_SCENE, 120_000, 'the room list of Poker');
  const list300 = await frameAfter(rec, fromTile, onCard('sent', (f) => f.cmd === 300), 20_000);
  rec.step(`the Poker tile (${POKER_TILE}): its scene ${POKER_SCENE}, its room list, a 300 of gid 6 sent`, listed.ok && bodyOf(list300)?.gid === POKER,
    { tapped: tile.ok ? tile.opened : tile.last, sent300: bodyOf(list300) ?? null, scene: listed.s?.scene ?? listed.last?.s?.scene });
  await page.screenshot({ path: path.join(cfg.artifacts, `rooms-${shots.tag}.png`) });

  // 2. Quick play: 307, the booking (315), the join that buys the least.
  let from = rec.frames.length;
  const pressed = await page.evaluate(() => {
    const b = window.__genb.pokerQuickPlay();
    return b ? window.__genb.press(b) : false;
  });
  const asked = await frameAfter(rec, from, onCard('sent', (f) => f.cmd === 307));
  const ticket = await frameAfter(rec, from, onCard('received', (f) => f.cmd === 307));
  const book = await frameAfter(rec, from, onCard('sent', (f) => f.cmd === PK.BOOK));
  const booked = await frameAfter(rec, from, onCard('received', (f) => f.cmd === PK.BOOK));
  const joinSent = await frameAfter(rec, from, onCard('sent', (f) => f.type === 3));
  const joined = await frameAfter(rec, from, onCard('received', (f) => f.type === 3));
  const snapshot = await frameAfter(rec, from, onCard('received', (f) => f.cmd === 202));
  const bought = await frameAfter(rec, from, onCard('received', (f) => f.cmd === PK.BUY_IN && bodyOf(f)?.uid === ownerId));
  const ri = bodyOf(ticket)?.ri;
  const bk = bodyOf(booked);
  const tableId = joined?.frame?.[3];
  const least = ri?.mMBI;
  const seated = await waitFor(page, (m) => {
    const s = window.__genb.poker();
    return { ok: s.table && !s.quickPlay && s.money === m, s };
  }, least ?? -1, 30_000, 'the table on screen with its chips');
  rec.step('quick play: 307 gid 6 inc false; ri a pool under gid 6, mMBI 40 stakes, MMBI 200; 315 {rid: the pool} answered with the table, its stake and bounds; [3,"Simms",table,"",null,{m: mMBI}]; [3,true,0,table,""]; 202 gS 1, rows As, pi false, a ""; 699 its chips; the table on screen with them',
    pressed && bodyOf(asked)?.gid === POKER && bodyOf(asked)?.inc === false && ri?.gid === POKER && ri.rid >= 2_000_000_000 && least === 40 * ri.b
    && ri.MMBI === 200 * ri.b && bodyOf(book)?.rid === ri.rid && bk?.rid === tableId && bk.b === ri.b && bk.mMBI === least && bk.MMBI === ri.MMBI && bk.tfb > 0
    && JSON.stringify(joinSent?.frame) === JSON.stringify([3, 'Simms', tableId, '', null, { m: least }]) && joined?.frame?.[1] === true && tableId > 0
    && bodyOf(snapshot)?.gS === 1 && bodyOf(snapshot).ps.every((row) => row.As && row.pi === false && row.a === '') && bodyOf(bought)?.m === least && seated.ok,
    { asked: bodyOf(asked) ?? null, ri: ri ?? null, book: bodyOf(book) ?? null, booked: bk ?? null, join: joinSent?.frame ?? null, joined: joined?.frame ?? null, onScreen: seated.s ?? seated.last?.s ?? null });
  const stake = ri.b;
  rec.step('on the ledger: the page\'s chips on its table stack, its main balance less them', stackOf(ownerId) === least && mainOf(ownerId) === before.gold - least,
    { stack: stackOf(ownerId), main: mainOf(ownerId) });
  await page.screenshot({ path: path.join(cfg.artifacts, `table-${shots.tag}.png`) });

  // 3. Two seats on node's sockets, the same pool; the readies; the deal.
  const buys = { [longId]: 50 * stake, [middleId]: 45 * stake };
  const seats = {};
  for (const [id, who] of [[longId, second], [middleId, third]]) {
    const socket = await site.cardSocket(cfg.profilePath, await site.logIn(cfg.profilePath, who.username, who.password));
    const at = socket.card.frames.length;
    socket.card.send([3, 'Simms', ri.rid, '', null, { m: buys[id] }]);
    seats[id] = { socket, joined: await socket.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at) };
  }
  const three = await waitFor(page, () => ({ ok: window.__genb.poker().seats === 3, s: window.__genb.poker() }), null, 15_000, 'three seats on screen');
  rec.step('two seats on node\'s sockets join the same pool buying 50 and 45 stakes: the same table, three seats on screen',
    Object.values(seats).every((s) => s.joined?.[1] === true && s.joined[3] === tableId) && three.ok, { seats: three.s?.seats ?? three.last?.s?.seats });
  await sleep(1_000);
  const roundFrom = rec.frames.length;
  const starts = Object.fromEntries(Object.entries(seats).map(([id, s]) => [id, s.socket.card.frames.length]));
  for (const s of Object.values(seats)) s.socket.card.send([5, 'Simms', tableId, { cmd: 5 }]);
  let readyPress = null;
  let deal = null;
  for (const deadline = Date.now() + 45_000; !deal && Date.now() < deadline;) {
    deal = rec.frames.slice(roundFrom).find(onCard('received', (f) => f.cmd === PK.DEAL)) ?? null;
    if (deal) break;
    // The page readies itself once its chips are in (autoReady, PKC:68, GC:761; 204 then {cmd:5}); its "ready" button is pressed only if it did
    // not. "Start" (the table's owner, 698) is left alone: the round comes by the countdown.
    const s = await pk();
    if (!readyPress && s.ready && !rec.frames.slice(from).some(onCard('sent', (f) => f.cmd === 5))) readyPress = await page.evaluate(() => window.__genb.pokerPress('ready'));
    await page.waitForTimeout(500);
  }
  const readySent = rec.frames.slice(from).find(onCard('sent', (f) => f.cmd === 5));
  const countdown = rec.frames.slice(roundFrom).find(onCard('received', (f) => f.cmd === PK.COUNTDOWN));
  const dealt = bodyOf(deal);
  rec.step('the round: the page\'s {cmd:5} sent (by itself once its chips are in, or its button pressed), 754 T 15000, 750 with lpi of the three',
    Boolean(readySent) && bodyOf(countdown)?.T === 15_000 && dealt?.cs?.length === 2 && [ownerId, longId, middleId].every((id) => dealt.lpi.includes(id)),
    { readyPress, readySent: Boolean(readySent), T: bodyOf(countdown)?.T ?? null, lpi: dealt?.lpi ?? null });
  const holes = { [ownerId]: dealt.cs };
  for (const [id, s] of Object.entries(seats)) holes[id] = (await s.socket.card.next(cmd(PK.DEAL), 20_000, starts[id]))?.[1]?.cs ?? [];
  const cardsShown = await waitFor(page, (cs) => {
    const s = window.__genb.poker();
    return { ok: s.hand.length === 2 && cs.every((c) => s.hand.includes(c)), s };
  }, dealt.cs, 15_000, 'the two cards on screen');
  rec.step('750: the page\'s two cards on screen, no node seat\'s among them', cardsShown.ok && new Set(Object.values(holes).flat()).size === 6,
    { onScreen: cardsShown.s?.hand ?? cardsShown.last?.s?.hand });
  await page.screenshot({ path: path.join(cfg.artifacts, `dealt-${shots.tag}.png`) });
  const round = query(`SELECT max(id) FROM game.card_round WHERE table_id = ${tableId}`);
  run.round = round;
  run.holes = holes;

  // 4–5. The play, read from the 50-stake seat's socket (every 751, 753, the 752 in order).
  const clock = seats[longId].socket.card;
  const chips = { [ownerId]: least, [longId]: buys[longId], [middleId]: buys[middleId] };
  const bets = { [ownerId]: 0, [longId]: 0, [middleId]: 0 };
  chips[dealt.sb.uid] -= stake;
  bets[dealt.sb.uid] = stake;
  chips[dealt.bb.uid] -= 2 * stake;
  bets[dealt.bb.uid] = 2 * stake;
  let maxBet = 2 * stake;
  let board = [];
  let turn = dealt.tP.uid;
  let seen = clock.frames.indexOf(await clock.next(cmd(PK.DEAL), 5_000, starts[longId])) + 1;
  let turnFrame = seen - 1;
  let drawnAt = Date.now() + POKER_DEAL_SHOWN_MS;
  let acted = -1;
  let finish = null;
  let reloading = null;
  const apply = (move) => {
    if (!move || !(move.uid in chips)) return;
    chips[move.uid] = move.m;
    bets[move.uid] = move.cb;
  };
  for (const end = Date.now() + 300_000; !finish && Date.now() < end;) {
    const frame = clock.frames[seen];
    if (frame) {
      seen++;
      const body = frame[1];
      if (cmd(PK.TURN)(frame)) {
        apply(body.fP);
        maxBet = body.mb;
        turn = body.tP?.uid;
        turnFrame = seen - 1;
      } else if (cmd(PK.STREET)(frame)) {
        apply(body.fP);
        for (const id of Object.keys(bets)) bets[id] = 0;
        maxBet = 0;
        board = body.cmc;
        turn = body.tP?.uid;
        turnFrame = seen - 1;
        drawnAt = Date.now() + POKER_STREET_SHOWN_MS;
        if (isNobody(body.tP)) run.runOutStreets++;
      } else if (cmd(PK.FINISH)(frame)) {
        finish = body;
      }
      continue;
    }
    if (turn === ownerId && acted !== turnFrame) {
      // The page's turn: "Xem" when it shows, else "Theo" — as its player taps them.
      const ready = await waitFor(page, () => {
        const s = window.__genb.poker();
        return { ok: s.actions && (s.call || s.check), s };
      }, null, 4_000, 'the page\'s turn bar');
      if (!ready.ok) {
        run.untaken.push({ street: board.length, last: ready.last?.s ?? ready.last ?? null });
        continue;
      }
      if (!run.refused) {
        // VP-1 (the candidates' patch): a raise one over the cap, refused to the page alone; its buttons answer again at once.
        const over = chips[ownerId] - (maxBet - bets[ownerId]) + 1;
        const mark = rec.frames.length;
        const toastMark = rec.toasts.length;
        const sent = await page.evaluate((b) => window.__genb.pokerRaise(b), over);
        const raised = await frameAfter(rec, mark, onCard('sent', (f) => bodyOf(f)?.cmd === PK.RAISE), 5_000);
        const refusal = await frameAfter(rec, mark, onCard('received', (f) => bodyOf(f)?.cmd === 1), 5_000);
        const toast = await until(() => rec.toasts.find((t, i) => i >= toastMark && t.message.includes(POKER_BAD_RAISE)), 5_000);
        const free = await waitFor(page, () => ({ ok: window.__genb.pokerFree() }), null, 3_000, 'the buttons free again');
        const elsewhere = Object.entries(seats).reduce((n, [id, s]) => n + s.socket.card.frames.slice(starts[id]).filter(cmd(1)).length, 0);
        run.refused = { over, sent, raised: bodyOf(raised) ?? null, refusal: bodyOf(refusal) ?? null, toast: toast?.message ?? null, free: free.ok, elsewhere };
      }
      const what = ready.s.check ? 'check' : 'call';
      const result = await page.evaluate((w) => window.__genb.pokerPress(w), what);
      if (result === 'pressed') {
        acted = turnFrame;
        run.pageActions.push({ street: board.length, what, toCall: maxBet - bets[ownerId], chips: chips[ownerId], afterRefusal: run.pageActions.length === 0 });
      } else {
        run.untaken.push({ street: board.length, what, result });
      }
      continue;
    }
    if (turn in seats && acted !== turnFrame) {
      acted = turnFrame;
      if (!reloading && board.length === 3) {
        // 5. The page reloaded at a node seat's turn on the flop; the seat waits for it, 15 s at the most (its bar is 20 s).
        reloading = reloadPokerPage(page, rec, ownerId, tableId, holes[ownerId], board);
        await Promise.race([reloading, sleep(POKER_HOLD_MS)]);
      }
      await sleep(Math.max(0, drawnAt - Date.now()));
      const toCall = maxBet - bets[turn];
      const left = chips[turn];
      const move = turn === middleId && board.length >= 3 && left > toCall && chips[longId] > 0 ? { cmd: PK.RAISE, b: left - toCall }
        : { cmd: toCall > 0 ? PK.CALL : PK.CHECK };
      seats[turn].socket.card.send([5, 'Simms', tableId, move]);
      run.nodeActions.push({ by: turn === longId ? 'long' : 'middle', street: board.length, move });
      continue;
    }
    await sleep(100);
  }
  run.reload = reloading ? await reloading : null;
  rec.step('the page reloaded on the flop: cmd 100 lr {gid:6, rid, pwd:""}; [3,"Simms",rid,"",true]; [3,true,0,rid,""]; 202 re 1 gS 4, its own two cards on its own row and no other\'s; its two cards and the flop back on screen',
    Boolean(run.reload?.ok), run.reload);
  // VP-1: the page's sent moves of the round, in order — the refused raise, then its press of "Theo"/"Xem" on the same turn.
  const pageSent = rec.frames.slice(roundFrom).filter(onCard('sent', (f) => [PK.RAISE, PK.CALL, PK.CHECK].includes(bodyOf(f)?.cmd))).map((f) => bodyOf(f).cmd);
  rec.step(`VP-1: a raise one over the cap from the page's "Tố" (757 b = its chips after calling + 1) refused to it alone ([5,{cmd:1,mgs:"${POKER_BAD_RAISE}"}], its toast), its buttons free again: its press of "Theo"/"Xem" went on the wire on the same turn`,
    run.refused?.sent === 'sent' && run.refused.raised?.b === run.refused.over && run.refused.refusal?.mgs === POKER_BAD_RAISE && Boolean(run.refused.toast)
    && run.refused.free && run.refused.elsewhere === 0 && pageSent[0] === PK.RAISE && [PK.CALL, PK.CHECK].includes(pageSent[1]) && run.pageActions[0]?.afterRefusal === true,
    { ...run.refused, pageSent: pageSent.slice(0, 4) });
  rec.step('the round ended with a 752, the board run out (a 753 with tP {uid:""}), the page acting on each of its turns',
    Boolean(finish) && run.runOutStreets >= 1 && run.pageActions.length >= 2 && run.pageActions.some((a) => a.what === 'call' && a.toCall >= a.chips),
    { runOutStreets: run.runOutStreets, pageActions: run.pageActions, untaken: run.untaken.slice(-3), nodeActions: run.nodeActions });

  // 6. The 752 to the page, on screen and on the ledger.
  const pageFinish = await frameAfter(rec, roundFrom, onCard('received', (f) => f.cmd === PK.FINISH), 15_000);
  await until(() => query(`SELECT status FROM game.card_round WHERE id = ${round}`) === '2', 15_000);
  const told = bodyOf(pageFinish);
  const rows = [...(told?.ps ?? []), ...(told?.fP && !isNobody(told.fP) ? [told.fP] : [])];
  const net = roundNet(query, round);
  const moved = (id) => net.net.filter((a) => a.kind === 'player_table_stack' && a.owner === id).reduce((s, a) => s + a.delta, 0);
  const rake = net.net.filter((a) => a.kind === 'house_rake_pending').reduce((s, a) => s + a.delta, 0);
  const pageRow = rows.find((r) => r.uid === ownerId);
  const money = await waitFor(page, (m) => {
    const s = window.__genb.poker();
    return { ok: s.money === m, s };
  }, pageRow?.m ?? -1, 15_000, 'the page\'s chips on screen');
  rec.step('752 to the page (the same as to the node seats): fP {uid:""}, pots from 1, a row for each seat — iw its mX above 0, m its table stack on the ledger —, the page\'s chips on screen; Settled under 6; each stack moved by its mX, the rake by what they lost together',
    JSON.stringify(told) === JSON.stringify(finish) && isNobody(told.fP) && told.pots.every((p, i) => p.id === i + 1) && rows.length === 3
    && rows.every((r) => r.iw === (r.mX > 0) && r.m === stackOf(r.uid) && moved(r.uid) === r.mX) && rake >= 0 && rake === -rows.reduce((s, r) => s + r.mX, 0)
    && money.ok && query(`SELECT game_id || ':' || status FROM game.card_round WHERE id = ${round}`) === `${POKER}:2`,
    { rows: rows.map((r) => ({ uid: r.uid, mX: r.mX, iw: r.iw, m: r.m })), pots: told?.pots, rake, onScreen: money.s?.money ?? money.last?.s?.money });
  await page.screenshot({ path: path.join(cfg.artifacts, `finished-${shots.tag}.png`) });

  // Every move of the page's seat on the wire is a press of the page; K3: no frame before the 752 told the page a card it may not see.
  const wire = clock.frames.slice(starts[longId]);
  const pageMoves = wire.filter((f) => (cmd(PK.TURN)(f) || cmd(PK.STREET)(f)) && f[1].fP?.uid === ownerId).length;
  const pageFrames = rec.frames.slice(roundFrom).filter((f) => f.path === '/ws/card' && f.direction === 'received');
  const end = pageFrames.findIndex((f) => f.cmd === PK.FINISH);
  const leaks = [];
  let ownTold = 0;
  for (const f of pageFrames.slice(0, end < 0 ? undefined : end)) {
    const body = bodyOf(f);
    if (!body) continue;
    if (body.cmd === PK.DEAL) {
      if (sameList(body.cs, holes[ownerId])) ownTold++;
      else leaks.push({ cmd: body.cmd });
    } else if (body.cmd === 202) {
      for (const row of body.ps ?? []) {
        if (!('cs' in row)) continue;
        if (row.uid === ownerId && sameList(row.cs, holes[ownerId])) ownTold++;
        else leaks.push({ cmd: 202, row: row.uid });
      }
      if (Array.isArray(body.cmc) && !sameList(body.cmc, finish.cmc.slice(0, body.cmc.length))) leaks.push({ cmd: 202, board: body.cmc });
    } else if (body.cmd === PK.STREET) {
      if (!sameList(body.cmc, finish.cmc.slice(0, body.cmc.length))) leaks.push({ cmd: PK.STREET, board: body.cmc });
    } else if (JSON.stringify(body).includes('"cs"') || JSON.stringify(body).includes('"cmc"')) {
      leaks.push({ cmd: body.cmd });
    }
  }
  rec.step('every move of the page\'s seat on the wire was a press of the page; no frame before the 752 told the page a card it may not see, and it was told its own',
    pageMoves === run.pageActions.length && leaks.length === 0 && ownTold >= 2, { pageMoves, presses: run.pageActions.length, ownTold, leaks: leaks.slice(0, 5) });

  // K8: every 300 the page sent from the tile on names gid 6.
  const lists = rec.frames.slice(fromTile).filter(onCard('sent', (f) => f.cmd === 300)).map((f) => bodyOf(f)?.gid);
  rec.step('K8: every 300 the page sent in the scene names gid 6', lists.length > 0 && lists.every((g) => g === POKER), { gids: lists });
  for (const s of Object.values(seats)) s.socket.card.send([4, 'Simms', tableId]);
  await sleep(1_000);
  run.nodeFrames = Object.fromEntries(Object.entries(seats).map(([id, s]) => [id, s.socket.card.frames.filter((f) => !cmd(100)(f))]));
  for (const s of Object.values(seats)) s.socket.card.socket.close();
  await context.close();
}

// The page reloaded mid-round, and back at its seat by cmd 100's lr: what it sent and was told, and what it shows.
async function reloadPokerPage(page, rec, ownerId, tableId, hole, board) {
  const startedAt = Date.now();
  const from = rec.frames.length;
  await page.reload();
  const lobbyBack = await frameAfter(rec, from, onCard('received', (f) => f.cmd === 100), 90_000);
  const rejoin = await frameAfter(rec, from, onCard('sent', (f) => f.type === 3), 60_000);
  const answer = await frameAfter(rec, from, onCard('received', (f) => f.type === 3), 30_000);
  const resume = await frameAfter(rec, from, onCard('received', (f) => f.cmd === 202), 30_000);
  const back = await waitFor(page, ([cs, flop]) => {
    const s = window.__genb.poker();
    return { ok: s.table && s.hand.length === 2 && cs.every((c) => s.hand.includes(c)) && flop.every((c) => s.board.includes(c)), s };
  }, [hole, board], 60_000, 'the table back on screen');
  const body = bodyOf(resume);
  const lr = bodyOf(lobbyBack)?.lr;
  const own = body?.ps?.find((row) => row.uid === ownerId);
  const otherRows = body?.ps?.filter((row) => row.uid !== ownerId) ?? [];
  await page.screenshot({ path: path.join(cfg.artifacts, `resumed-poker-${cfg.portal}.png`) }).catch(() => {});
  return {
    ok: JSON.stringify(lr) === JSON.stringify({ gid: POKER, rid: tableId, pwd: '' }) && JSON.stringify(rejoin?.frame) === JSON.stringify([3, 'Simms', tableId, '', true])
      && answer?.frame?.[1] === true && answer.frame[3] === tableId && body?.re === 1 && body.gS === 4 && sameList(own?.cs, hole)
      && otherRows.every((row) => !('cs' in row)) && back.ok,
    ms: Date.now() - startedAt, lr: lr ?? null, rejoin: rejoin?.frame ?? null, answer: answer?.frame ?? null, re: body?.re ?? null, gS: body?.gS ?? null,
    ownCards: own?.cs ?? null, onScreen: back.s ?? back.last?.s ?? null,
  };
}

// ---- E2E_PHASE=cards at Poker on a RELEASED build (E2E_CLIENT_ROLE served: Go88 41bdc9a86, Hitclub a4589828e), whose lobby shows no
// tile (C2: LobbyViewController.sortTab throws as the lobby is built): the page cannot go to Poker through the lobby, so it comes to a seat
// the way a player's dropped device does — its account seated on node's socket in a running round of 6, the socket lost on the flop, the
// page logging in: cmd 100 lr {gid:6, rid, pwd:""}, the client's own [3,"Simms",rid,"",true], 202 re 1, the table on screen with its two
// cards and the flop; it then plays the round out through its buttons ("Theo" / "Xem") against two seats on node's sockets that call or
// check, to the 752 (its chips on screen, the ledger's). On its first turn back it measures what the missing VP-1 (HOP-DONG-POKER §11.3)
// costs: a raise one over the cap, refused; its buttons shut until the server moves for its seat at the end of its bar. The page is booted to its login popup first (a boot takes longer than a turn's
// bar); its login is pressed at a node seat's turn on the flop, the node seat waiting 15 s at the most. A build whose login fails stops
// there, with what was measured: the press, the REST login asked or not, the page's errors.
async function pokerServedPhase(browser, rec, shots) {
  const site = genbSite({ base: cfg.base, siteAddress: env.E2E_SITE_ADDRESS, query });
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  await attach(context, rec);
  const page = await context.newPage();
  rec.page = page;
  await watchPage(context, page, rec);
  const ownerId = playerId(cfg.username);
  const longId = playerId(second.username);
  const middleId = playerId(third.username);
  const stackOf = (id) => Number(query(`SELECT coalesce(sum(balance), 0) FROM ledger.account WHERE owner_id = ${id} AND kind = 3`));
  const run = { served: true, pageActions: [], nodeActions: [], untaken: [] };
  rec.cardsRun = run;

  // 1. The page booted to its login popup.
  await page.goto(cfg.base);
  const booted = await loginPopupWithImage(page, 150_000, true);
  rec.step('boot: the login popup with a captcha image', booted.ok, { pressedLoginButton: booted.pressed, presses: booted.presses, authLastSeen: booted.authLastSeen ?? null, login: booted.state?.login ?? null, scene: booted.state?.scene ?? null });

  // 2. The page's account and two others at a round of 6 on node's sockets.
  const sockets = {};
  for (const [id, who] of [[ownerId, cfg], [longId, second], [middleId, third]]) {
    sockets[id] = await site.cardSocket(cfg.profilePath, await site.logIn(cfg.profilePath, who.username, who.password));
  }
  const lobbyFrame = [6, 'Simms', 'channelPlugin', { cmd: 307, aid: 1, gid: POKER, inc: false }];
  let at = sockets[ownerId].card.frames.length;
  sockets[ownerId].card.send(lobbyFrame);
  const ri = (await sockets[ownerId].card.next(cmd(307), 15_000, at))?.[1]?.ri;
  const stake = ri?.b;
  const buys = { [ownerId]: 40 * stake, [longId]: 50 * stake, [middleId]: 45 * stake };
  let tableId = null;
  for (const id of [ownerId, longId, middleId]) {
    at = sockets[id].card.frames.length;
    sockets[id].card.send([3, 'Simms', ri.rid, '', null, { m: buys[id] }]);
    const answer = await sockets[id].card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at);
    tableId ??= answer?.[3];
    if (answer?.[1] !== true || answer[3] !== tableId) rec.step('the three seats on node\'s sockets join one table of 6', false, { answer });
  }
  await sleep(1_000);
  const starts = Object.fromEntries(Object.entries(sockets).map(([id, s]) => [id, s.card.frames.length]));
  for (const s of Object.values(sockets)) s.card.send([5, 'Simms', tableId, { cmd: 5 }]);
  const deals = {};
  for (const [id, s] of Object.entries(sockets)) deals[id] = (await s.card.next(cmd(PK.DEAL), 45_000, starts[id]))?.[1];
  rec.step('the page\'s account and two others seated on node\'s sockets at a table of 6, a round dealt to the three (750 to each)',
    tableId > 0 && Object.values(deals).every((d) => d?.cs?.length === 2), { table: tableId, stake, lpi: deals[ownerId]?.lpi ?? null });
  const hole = deals[ownerId].cs;
  const round = query(`SELECT max(id) FROM game.card_round WHERE table_id = ${tableId}`);
  run.round = round;

  // 3. The round on node's sockets until the flop; there, at a node seat's turn, the page's account loses its socket and the page logs in.
  const clock = sockets[longId].card;
  const chips = Object.fromEntries(Object.entries(buys));
  const bets = { [ownerId]: 0, [longId]: 0, [middleId]: 0 };
  const dealt = deals[longId];
  chips[dealt.sb.uid] -= stake;
  bets[dealt.sb.uid] = stake;
  chips[dealt.bb.uid] -= 2 * stake;
  bets[dealt.bb.uid] = 2 * stake;
  let maxBet = 2 * stake;
  let board = [];
  let turn = dealt.tP.uid;
  let seen = clock.frames.indexOf(await clock.next(cmd(PK.DEAL), 5_000, starts[longId])) + 1;
  let turnFrame = seen - 1;
  let drawnAt = Date.now() + POKER_DEAL_SHOWN_MS;
  let acted = -1;
  let finish = null;
  let back = null;
  let backChecked = false;
  let pageFrom = null;
  let login = null;
  const checkBack = async () => {
    backChecked = true;
    run.back = { ...back, right: { pressed: back.right?.pressed, login: back.right?.login ?? null } };
    if (!back.ok) {
      // What the page did with the press: the REST login asked or not, and the page's own errors since.
      const asked = rec.asked.filter((r) => r.path === '/api/user/login');
      rec.step('the released build logs in through its popup', false, {
        pressed: back.right?.pressed ?? null, loginAsked: asked.length, loginAnswer: back.right?.login ?? null,
        pageErrors: rec.pageErrors.slice(-3), thrown: rec.thrown.slice(-3), toasts: rec.toasts.slice(-3),
      });
    }
    await page.screenshot({ path: path.join(cfg.artifacts, `resumed-${shots.tag}.png`) }).catch(() => {});
    rec.step('the released build back at its Poker seat without the lobby: cmd 100 lr {gid:6, rid, pwd:""}; the client\'s [3,"Simms",rid,"",true]; [3,true,0,rid,""]; 202 re 1 gS 4 with its own two cards and no other\'s; the Poker table on screen with them and the flop',
      JSON.stringify(back.lr) === JSON.stringify({ gid: POKER, rid: tableId, pwd: '' }) && JSON.stringify(back.rejoin) === JSON.stringify([3, 'Simms', tableId, '', true])
      && back.answer?.[1] === true && back.re === 1 && back.gS === 4 && sameList(back.own, hole) && back.others === 0 && back.shown, run.back);
  };
  for (const end = Date.now() + 300_000; !finish && Date.now() < end;) {
    if (back && !backChecked) await checkBack();
    const frame = clock.frames[seen];
    if (frame) {
      seen++;
      const body = frame[1];
      if (cmd(PK.TURN)(frame) || cmd(PK.STREET)(frame)) {
        if (body.fP && body.fP.uid in chips) {
          chips[body.fP.uid] = body.fP.m;
          bets[body.fP.uid] = body.fP.cb;
        }
        if (cmd(PK.STREET)(frame)) {
          for (const id of Object.keys(bets)) bets[id] = 0;
          board = body.cmc;
          drawnAt = Date.now() + POKER_STREET_SHOWN_MS;
        }
        maxBet = body.mb;
        turn = body.tP?.uid;
        turnFrame = seen - 1;
      } else if (cmd(PK.FINISH)(frame)) {
        finish = body;
      }
      continue;
    }
    if (acted === turnFrame || !(turn in chips)) {
      await sleep(100);
      continue;
    }
    if (turn === ownerId && back) {
      // The page's turn, back at its seat: "Xem" when it shows, else "Theo".
      const ready = await waitFor(page, () => {
        const s = window.__genb.poker();
        return { ok: s.actions && (s.call || s.check), s };
      }, null, 4_000, 'the page\'s turn bar');
      if (!ready.ok) {
        run.untaken.push({ street: board.length, last: ready.last?.s ?? ready.last ?? null });
        continue;
      }
      if (!run.refused) {
        // What a build without VP-1 does with a refusal (HOP-DONG-POKER §11.3): a raise one over the cap from its "Tố", refused to it
        // alone; its isClick stays set, so a press of "Theo"/"Xem" sends nothing, until the server moves for it at the end of its 20 s bar.
        const over = chips[ownerId] - (maxBet - bets[ownerId]) + 1;
        const mark = rec.frames.length;
        const toastMark = rec.toasts.length;
        const sent = await page.evaluate((b) => window.__genb.pokerRaise(b), over);
        const raised = await frameAfter(rec, mark, onCard('sent', (f) => bodyOf(f)?.cmd === PK.RAISE), 5_000);
        const refusal = await frameAfter(rec, mark, onCard('received', (f) => bodyOf(f)?.cmd === 1), 5_000);
        const refusedAt = Date.now();
        const toast = await until(() => rec.toasts.find((t, i) => i >= toastMark && t.message.includes(POKER_BAD_RAISE)), 5_000);
        await sleep(2_000);
        const freeAfter2s = await page.evaluate(() => window.__genb.pokerFree());
        const pressMark = rec.frames.length;
        const pressed = await page.evaluate((w) => window.__genb.pokerPress(w), ready.s.check ? 'check' : 'call');
        await sleep(2_000);
        const sentAfterPress = rec.frames.slice(pressMark).filter(onCard('sent', (f) => [PK.RAISE, PK.CALL, PK.CHECK].includes(bodyOf(f)?.cmd))).length;
        // The server's move for the page's seat: the next 751 / 753 whose fP is that seat.
        const moved = await clock.next((f) => (cmd(PK.TURN)(f) || cmd(PK.STREET)(f)) && f[1]?.fP?.uid === ownerId, 30_000, seen);
        const elsewhere = [longId, middleId].reduce((n, id) => n + sockets[id].card.frames.slice(starts[id]).filter(cmd(1)).length, 0);
        run.refused = {
          over, toCall: maxBet - bets[ownerId], sent, raised: bodyOf(raised) ?? null, refusal: bodyOf(refusal) ?? null, toast: toast?.message ?? null,
          elsewhere, freeAfter2s, pressed, sentAfterPress, serverMovedAfterMs: moved ? Date.now() - refusedAt : null,
          serverMove: moved ? { cmd: moved[1].cmd, fP: moved[1].fP } : null,
        };
        acted = turnFrame;
        continue;
      }
      const what = ready.s.check ? 'check' : 'call';
      const result = await page.evaluate((w) => window.__genb.pokerPress(w), what);
      if (result === 'pressed') {
        acted = turnFrame;
        run.pageActions.push({ street: board.length, what });
      } else {
        run.untaken.push({ street: board.length, what, result });
      }
      continue;
    }
    if (turn === ownerId && !back && pageFrom === null) {
      // Before the flop the page's account plays on its node socket.
      acted = turnFrame;
      await sleep(Math.max(0, drawnAt - Date.now()));
      sockets[ownerId].card.send([5, 'Simms', tableId, { cmd: maxBet > bets[ownerId] ? PK.CALL : PK.CHECK }]);
      run.nodeActions.push({ by: 'page\'s account, node', street: board.length });
      continue;
    }
    if (turn !== ownerId) {
      acted = turnFrame;
      if (board.length === 3 && pageFrom === null) {
        // The flop, a node seat's turn: the page's account loses its socket; the page logs in; the seat waits 15 s at the most.
        sockets[ownerId].card.socket.close();
        pageFrom = rec.frames.length;
        login = logInThroughPopup(page, rec, cfg.username, cfg.password, true).then(async (right) => {
          if (right.login?.code !== 200) return { ok: false, right };
          const lobbyBack = await frameAfter(rec, pageFrom, onCard('received', (f) => f.cmd === 100), 60_000);
          const rejoin = await frameAfter(rec, pageFrom, onCard('sent', (f) => f.type === 3), 60_000);
          const answer = await frameAfter(rec, pageFrom, onCard('received', (f) => f.type === 3), 30_000);
          const resume = await frameAfter(rec, pageFrom, onCard('received', (f) => f.cmd === 202), 30_000);
          const shown = await waitFor(page, ([cs, flop]) => {
            const s = window.__genb.poker();
            return { ok: s.table && s.scene === 'MainPoker' && cs.every((c) => s.hand.includes(c)) && flop.every((c) => s.board.includes(c)), s };
          }, [hole, board], 60_000, 'the Poker table on screen');
          const body = bodyOf(resume);
          return {
            ok: true, right, lr: bodyOf(lobbyBack)?.lr ?? null, rejoin: rejoin?.frame ?? null, answer: answer?.frame ?? null, re: body?.re ?? null, gS: body?.gS ?? null,
            own: body?.ps?.find((r) => r.uid === ownerId)?.cs ?? null, others: (body?.ps ?? []).filter((r) => r.uid !== ownerId && 'cs' in r).length,
            shown: shown.ok, onScreen: shown.s ?? shown.last?.s ?? null,
          };
        });
        login.then((b) => { back = b; }, (e) => { back = { ok: false, right: { pressed: `the login threw: ${String(e).slice(0, 200)}` } }; });
        await Promise.race([login, sleep(POKER_HOLD_MS)]).catch(() => {});
      }
      await sleep(Math.max(0, drawnAt - Date.now()));
      const move = { cmd: maxBet > bets[turn] ? PK.CALL : PK.CHECK };
      sockets[turn].card.send([5, 'Simms', tableId, move]);
      run.nodeActions.push({ by: turn === longId ? 'long' : 'middle', street: board.length, move });
      continue;
    }
    await sleep(100);
  }
  if (login && !backChecked) {
    back ??= await login.catch((e) => ({ ok: false, right: { pressed: `the login threw: ${String(e).slice(0, 200)}` } }));
    await checkBack();
  }
  rec.step('the page logged in on the flop and came back to its seat', backChecked, { pageFrom });
  if (back?.ok) {
    rec.step(`without VP-1: a raise one over the cap from the page's "Tố" refused to it alone ([5,{cmd:1,mgs:"${POKER_BAD_RAISE}"}], its toast); its buttons stay shut — its press of "Theo"/"Xem" sends nothing — until the server moves for its seat at the end of its bar`,
      run.refused?.sent === 'sent' && run.refused.raised?.b === run.refused.over && run.refused.refusal?.mgs === POKER_BAD_RAISE && Boolean(run.refused.toast)
      && run.refused.elsewhere === 0 && run.refused.freeAfter2s === false && run.refused.sentAfterPress === 0 && run.refused.serverMove !== null,
      run.refused ?? null);
  }
  // 4. The 752 to the page, on screen and on the ledger.
  const pageFinish = await frameAfter(rec, pageFrom ?? 0, onCard('received', (f) => f.cmd === PK.FINISH), 15_000);
  await until(() => query(`SELECT status FROM game.card_round WHERE id = ${round}`) === '2', 15_000);
  const told = bodyOf(pageFinish);
  const rows = [...(told?.ps ?? []), ...(told?.fP && !isNobody(told.fP) ? [told.fP] : [])];
  const pageRow = rows.find((r) => r.uid === ownerId);
  const money = await waitFor(page, (m) => ({ ok: window.__genb.poker().money === m, s: window.__genb.poker() }), pageRow?.m ?? -1, 15_000, 'the page\'s chips on screen');
  rec.step('the round played out through the page\'s buttons to the 752: every row\'s iw its mX above 0 and m its table stack on the ledger, the page\'s chips on screen; Settled under 6',
    Boolean(finish) && run.pageActions.length >= 1 && JSON.stringify(told) === JSON.stringify(finish) && rows.length === 3
    && rows.every((r) => r.iw === (r.mX > 0) && r.m === stackOf(r.uid)) && money.ok && query(`SELECT game_id || ':' || status FROM game.card_round WHERE id = ${round}`) === `${POKER}:2`,
    { pageActions: run.pageActions, untaken: run.untaken.slice(-3), rows: rows.map((r) => ({ uid: r.uid, mX: r.mX, iw: r.iw, m: r.m })), onScreen: money.s?.money ?? money.last?.s?.money });
  for (const id of [longId, middleId]) sockets[id].card.send([4, 'Simms', tableId]);
  await sleep(1_000);
  for (const s of Object.values(sockets)) s.card.socket.close();
  await context.close();
}

// ------------------------------------------------------------------------------------------------ the phase fish
// The build judged as released (genb-local.mjs, E2E_FISH_RELEASED=1): the page stands in for no patch the release must carry.
const FISH_RELEASED = env.E2E_FISH_RELEASED === '1';
const fishAfter = (rec, mark, test, timeoutMs = 30_000) => until(() => rec.fish.find((f, i) => i >= mark && test(f)), timeoutMs);
const fishCount = (rec, mark, test) => rec.fish.filter((f, i) => i >= mark && test(f)).length;

// The fish phases' way in (fish, fish4): the page logged in at the lobby, then the fish tile — the bundle's lobby, its socket at IPMaster1
// on the site, 1031 with gmId "1999", 1001 told. Its context, its page, the run's record and where in rec.fish the tile was pressed.
async function fishIn(browser, rec, shots) {
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  await attach(context, rec);
  const page = await context.newPage();
  rec.page = page;
  await watchPage(context, page, rec);
  const ledgerBefore = ledger(cfg.username);
  const run = { site: cfg.origin, ledgerBefore };
  rec.fishRun = run;

  // 1. In.
  await page.goto(cfg.base);
  const booted = await loginPopupWithImage(page, 150_000, true);
  rec.step('boot: the login popup with a captcha image', booted.ok, { pressedLoginButton: booted.pressed, presses: booted.presses, authLastSeen: booted.authLastSeen ?? null, login: booted.state?.login ?? null, scene: booted.state?.scene ?? null });
  const right = await logInThroughPopup(page, rec, cfg.username, cfg.password, false);
  const lobby = await lobbyShowing(page, ledgerBefore.gold, 60_000);
  rec.step('logged in: the lobby, the label = the ledger', right.login?.code === 200 && lobby.ok, { labels: lobby.state?.labels ?? lobby.last?.state?.labels, ledger: ledgerBefore });

  // 2. The fish tile: the bundle loads, opens its lobby socket at IPMaster1 on the site, logs in (1031, gmId "1999") and is told 1001.
  const fromTile = rec.fish.length;
  const tile = await waitFor(page, () => {
    const opened = window.__genb.openGame('ktf_1999');
    return { ok: opened !== 'no tile', opened, tiles: window.__genb.tiles() };
  }, null, 30_000, 'the fish tile');
  const fishLobby = await waitFor(page, () => {
    const f = window.__genb.fish();
    return { ok: f.lobby && f.historyButton, f };
  }, null, 180_000, 'the fish lobby');
  const opened = rec.fish.find((f, i) => i >= fromTile && f.direction === 'opened');
  const login = rec.fish.find((f, i) => i >= fromTile && f.direction === 'sent' && f.requestId === 1031);
  const told = rec.fish.find((f, i) => i >= fromTile && f.direction === 'received' && f.requestId === 1001);
  run.lobbySocket = opened?.url ?? null;
  rec.step('the fish tile: the bundle\'s lobby, its socket at IPMaster1 on the site, 1031 with gmId "1999", 1001 told',
    tile.ok && fishLobby.ok && opened?.url === `wss://${cfg.host}${FISH_SOCKET}` && login?.content?.gmId === '1999' && Boolean(told),
    { tapped: tile.opened ?? tile.last, lobby: fishLobby.f ?? fishLobby.last, socket: opened?.url ?? null, sent1031: login?.content ?? null, told1001: told ? Object.keys(told.content ?? {}) : null });
  await page.screenshot({ path: path.join(cfg.artifacts, `fish-lobby-${shots.tag}.png`) });
  return { context, page, run, fromTile };
}

// The desk on screen made ready as a player's is (fish, fish4): its popups (the tutorial on a first visit) closed by their own close
// buttons, then the touch listener's camera as the build leaves it, given where it has none (D-CAM) — the taps then reach the server as
// they will once the client is patched. A build judged as released (E2E_FISH_RELEASED=1) is given nothing: D-CAM is red unless each
// listener aims a tap by itself (fishAim). Not judged by its _camera: the patch takes cc.Camera.main at use and leaves _camera null, and
// at this point cc.Camera.main is set on a patched build and an unpatched one alike.
async function fishDeskReady(page, rec) {
  await waitFor(page, () => ({ ok: window.__genb.fish().desk }), null, 60_000, 'the desk\'s layer');
  await page.waitForTimeout(3_000);
  const popupsClosed = [];
  for (let i = 0; i < 10; i++) {
    const closedNow = await page.evaluate(() => window.__genb.fishPopupsClose());
    if (closedNow.length === 0) break;
    popupsClosed.push(...closedNow);
    await page.waitForTimeout(1_000);
  }
  const camera = await page.evaluate(() => window.__genb.fishCamera());
  if (FISH_RELEASED) {
    const aims = await page.evaluate(() => window.__genb.fishAim());
    rec.step('D-CAM: the desk\'s touch listener aims a tap by itself, the page giving it no camera',
      aims.length > 0 && aims.every((a) => a.active && a.aimed), { aims, camera });
  }
  const cameraGiven = FISH_RELEASED ? 0 : await page.evaluate(() => window.__genb.fishCameraGive());
  return { popupsClosed, camera, cameraGiven };
}

async function fishPhase(browser, rec, shots) {
  const { context, page, run } = await fishIn(browser, rec, shots);
  const { ledgerBefore } = run;

  // 3. The jackpot history: the bundle's request, as it builds it, answered 200 — the dragon's rows, typed GRAND, their names strings — and
  // shown by the popup (its rows, or "no jackpot yet" with none).
  const fromHistory = rec.fishRest.length;
  const pressedHistory = await page.evaluate(() => window.__genb.pressAnywhere('onBtnJPHistoryClick'));
  const answered = await until(() => rec.fishRest.find((r, i) => i >= fromHistory), 20_000);
  const shown = await waitFor(page, () => {
    const f = window.__genb.fish();
    return { ok: Boolean(f.history && (f.history.noJackpot || f.history.labels.length > 0)), f };
  }, null, 20_000, 'the history popup with its rows');
  run.history = answered ?? null;
  const asked = answered ? new URL(answered.asked, cfg.origin) : null;
  // A new database has no jackpot yet: then the popup must say so (the rows' shape is pinned by the host's tests).
  const none = answered?.rows === 0;
  rec.step(`the jackpot history: GET /jackpothistory/fish as the bundle builds it, 200, ${none ? 'no row yet and the popup says "no jackpot"' : 'the dragon\'s rows typed GRAND, shown'}`,
    pressedHistory && answered?.http === 200 && asked?.searchParams.get('serviceId') === 'ktf_1999' && asked?.searchParams.get('type') === 'GRAND-MAJOR-FORTUNE'
      && (asked?.searchParams.get('betIds') ?? '').length > 0 && typeof answered.total === 'number'
      && (none ? answered.total === 0 && shown.f?.history?.noJackpot === true
        : answered.jpTypes.length === 1 && answered.jpTypes[0] === 'GRAND' && answered.dnStrings && shown.f?.history?.labels.length > 0) && shown.ok,
    { pressed: pressedHistory, answered: answered ?? null, shown: shown.f?.history ?? shown.last });
  await page.screenshot({ path: path.join(cfg.artifacts, `fish-history-${shots.tag}.png`) });
  const closed = await page.evaluate(() => window.__genb.fishHistoryClose());
  await waitFor(page, () => ({ ok: !window.__genb.fish().history }), null, 10_000, 'the history popup closed');

  // 4. Room 1: 1006 asked, its url — written by the game host from the Host the two tiers handed on — the site's own wss origin, and the
  // desk opened at it (2001).
  const fromRoom = rec.fish.length;
  const pressedRoom = await page.evaluate(() => window.__genb.pressAnywhere('onRoomNormalClick'));
  const asked1006 = await fishAfter(rec, fromRoom, (f) => f.direction === 'sent' && f.requestId === 1006);
  const told1006 = await fishAfter(rec, fromRoom, (f) => f.direction === 'received' && f.requestId === 1006);
  const desk = await fishAfter(rec, fromRoom, (f) => f.direction === 'opened' && f.socket > 1, 30_000);
  const seated = await fishAfter(rec, fromRoom, (f) => f.direction === 'received' && f.socket > 1 && f.requestId === 2001, 60_000);
  run.url1006 = told1006?.content?.url ?? null;
  run.deskSocket = desk?.url ?? null;
  rec.step('room 1: 1006 {kind:"1"}, its url the site\'s own wss origin (not a container\'s name), the desk there, 2001 told',
    pressedRoom && closed === 'closed' && asked1006?.content?.kind === '1' && run.url1006 === `wss://${cfg.host}${FISH_SOCKET}` && desk?.url === run.url1006 && Boolean(seated),
    { closedHistory: closed, sent1006: asked1006?.content ?? null, told1006: told1006?.content ?? null, desk: desk?.url ?? null, seated: Boolean(seated) });

  // 5. Shots tapped on the water, as a player taps (the bundle's tutorial closed first, as a player closes it): 2005 sent, and the session
  // of 2400 holds them — the main balance its buy-in, every shot a bullet staked.
  const board = await fishAfter(rec, fromRoom, (f) => f.direction === 'received' && f.socket > 1 && f.requestId === 2002, 60_000);
  const { popupsClosed, camera, cameraGiven } = await fishDeskReady(page, rec);
  const fromShots = rec.fish.length;
  const view = page.viewportSize();
  for (let i = 0; i < 25; i++) {
    await page.touchscreen.tap(Math.round(view.width * (0.35 + 0.3 * ((i % 5) / 4))), Math.round(view.height * 0.4));
    await page.waitForTimeout(400);
  }
  await page.waitForTimeout(5_000);
  const fired = fishCount(rec, fromShots, (f) => f.direction === 'sent' && f.requestId === 2005);
  const hits = fishCount(rec, fromShots, (f) => f.direction === 'sent' && f.requestId === 2007);
  const caught = fishCount(rec, fromShots, (f) => f.direction === 'received' && f.requestId === 2007);
  await page.screenshot({ path: path.join(cfg.artifacts, `fish-desk-${shots.tag}.png`) });
  // The desk writes its bullets by lots: waited for, as many as the page fired.
  const sessionOf = () => {
    const [gameId, status, buyIn, staked, won, bullets] = query(`SELECT s.game_id, s.status, s.buy_in, s.staked, s.won, (SELECT count(*) FROM game.banca_bullet b WHERE b.session_id = s.id)
      FROM game.banca_session s WHERE s.player_id = ${playerId(cfg.username)} ORDER BY s.id DESC LIMIT 1`).split('|').map(Number);
    return { gameId, status, buyIn, staked, won, bullets };
  };
  const session = await until(() => {
    const s = sessionOf();
    return s.bullets >= fired && s.staked > 0 ? s : null;
  }, 20_000) ?? sessionOf();
  const ledgerAfter = ledger(cfg.username);
  Object.assign(run, { popupsClosed, camera, cameraGiven, fired, hits, caught, session, ledgerAfter });
  rec.step(`shots tapped${cameraGiven ? ' (the touch listener given its camera: client defect D-CAM)' : ''}: 2005 sent; the session of 2400 holds the main balance and every shot as a bullet staked`,
    Boolean(board) && fired >= 5 && session.gameId === 2400 && session.status === 1 && session.buyIn === ledgerBefore.gold && ledgerAfter.gold === 0
      && session.bullets >= fired && session.staked > 0,
    { board: Boolean(board), popupsClosed, camera, cameraGiven, fired, hits, caught, session, ledgerBefore, ledgerAfter });
  await context.close();
}

// ---- E2E_PHASE=fish4 (Bắn Cá step P4e; docs/cong/go88/HOP-DONG-BAN-CA.md §2.1, §2.2, §5.1; docs/THIET-KE-BAN-CA.md §2.9, §11.4): room 4
// of 2400, "Đón Lộc Thần Tiền", through the site of the phase fish. The desk the page sits at is opened by the run as the game host opens
// one (BanCaSessionStore.OpenDeskAsync: the same row, its world started GOD_PRE_ROLL_MS — BanCaOptions.PreRoll — before it opened), with
// its seed pinned: seed 7's first normal phase brings the golden god (BanCaHaiThanRules.Rules.WorldOf(7, RoomKind.Frog).Phase(0).God:
// kind 79, path 6, 60 000 to 126 333 ms into its world; computed 15/12), so its items are seen on every run. Which god comes stays the
// server's — the step of the god is red if the seed brings another — and so does every draw of every hit.
const GOD_SEED = 7;
const GOD_PRE_ROLL_MS = 30_000;
// Gods.ArrivesAtMs: a god comes this far into a normal phase.
const GOD_ARRIVES_MS = 60_000;
// The admin's order is placed at the first item (2042), or with this much of the god's visit left at the latest: the desk reads its
// levers every 10 s (BanCaDesk.LeversEvery), and the next hit on the god then pops it.
const GOD_ORDER_LEFT_MS = 30_000;
// The items' multipliers by ItemID (GoldenGod.Items).
const GOD_ITEM_MULTIPLIERS = [2, 4, 10, 20, 40, 60, 100];
// A god's jackpot held in the ledger: kind 40 (AccountKind.JackpotReal), its owner game·10^9 + pot·1000 + room (BanCaGame.JackpotOwnerOf).
const godJackpot = (pot) => Number(query(`SELECT balance FROM ledger.account WHERE kind = 40 AND owner_id = ${2400 * 1e9 + pot * 1000 + 4}`));
// The god in a 2006 (a bare array of fish, BanCaFrames.CreateFish): the one of kind 79 or 39.
const godIn = (content) => (Array.isArray(content) ? content.find((x) => x && (x.fkd === 79 || x.fkd === 39)) ?? null : null);

// RFC 6238 with the otpauth URI's own parameters (SHA1, 6 digits, 30 s unless it says otherwise): txmd5-admin.mjs's own, the same.
function totp(uri, at = Date.now()) {
  const q = new URL(uri).searchParams;
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const c of q.get('secret').replace(/=+$/, '').toUpperCase()) bits += alphabet.indexOf(c).toString(2).padStart(5, '0');
  const key = Buffer.from(bits.match(/.{8}/g).map((byte) => parseInt(byte, 2)));
  const period = Number(q.get('period') ?? 30);
  const digitCount = Number(q.get('digits') ?? 6);
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(at / 1000 / period)));
  const mac = crypto.createHmac((q.get('algorithm') ?? 'SHA1').toLowerCase(), key).update(counter).digest();
  const offset = mac[mac.length - 1] & 15;
  return String((mac.readUInt32BE(offset) & 0x7fffffff) % 10 ** digitCount).padStart(digitCount, '0');
}

// The admin's page "Bắn Cá › Hũ & cài đặt" (Platform.Admin's SPA, BanCa.tsx) in a context of its own — none of its requests is the site's:
// signed in with the run's admin and a TOTP code as txmd5-admin.mjs signs in, then version 2400.
async function adminBanCa(browser) {
  const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1440, height: 1000 } });
  const page = await context.newPage();
  await page.goto(admin.url, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await page.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: admin.username, password: admin.password, totp: totp(admin.otpauth) });
  await page.reload({ waitUntil: 'load' });
  await page.locator('.nav-item', { hasText: 'Hũ & cài đặt' }).first().click({ timeout: 20_000 });
  await page.locator('button.bca-version', { hasText: '2400' }).first().click({ timeout: 20_000 });
  return { context, page, signedIn, card: page.locator('.bca-card', { hasText: 'Lệnh nổ hũ' }) };
}

async function fish4Phase(browser, rec, shots) {
  const { context, page, fromTile } = await fishIn(browser, rec, shots);
  const me = Number(playerId(cfg.username));

  // 2. The lobby (§2.1, §2.2): 1031 answered by 1001 with jpifn — the gods' ceilings, full_at of their rows —, then 1012 golden and 1012
  // silver, a frame each, an object each, their am the jackpots held, both before 1007; the lobby's two labels run to them: numbers.
  // The socket is the jackpots' listener from its opening (BanCaLobby.Jackpots, since B4.3, 400's too), so news of them — 1012 before
  // 1007 there too — may come before 1001 (seen on Hitclub's first run, 15/12): the bundle only keeps the amounts it reads
  // (MainController1999.onUpdateJackpotInfo ⇒ DataStore1999.updateJackpotInfo), and the answer to 1031 then tells them again. Kept
  // in the step's detail; nothing but jackpot news may come before 1001.
  const lobbySocket = rec.fish.find((f, i) => i >= fromTile && f.direction === 'opened')?.socket;
  await fishAfter(rec, fromTile, (f) => f.socket === lobbySocket && f.direction === 'received' && f.requestId === 1001);
  await until(() => {
    const at = rec.fish.findIndex((f, i) => i >= fromTile && f.socket === lobbySocket && f.direction === 'received' && f.requestId === 1001);
    return rec.fish.some((f, i) => i > at && f.socket === lobbySocket && f.direction === 'received' && f.requestId === 1007);
  }, 30_000);
  const lobbyTold = rec.fish.filter((f, i) => i >= fromTile && f.socket === lobbySocket && f.direction === 'received' && [1001, 1012, 1007].includes(f.requestId));
  const told = lobbyTold.map((f) => (f.requestId === 1012 ? `1012:${f.content?.kind}` : String(f.requestId)));
  const at1001 = told.indexOf('1001');
  const answer = lobbyTold.slice(at1001, at1001 + 4);
  const before1001 = told.slice(0, Math.max(at1001, 0));
  const otherBefore = rec.fish.filter((f, i) => i >= fromTile && f.socket === lobbySocket && f.direction === 'received'
    && f.atMs <= (lobbyTold[at1001]?.atMs ?? Infinity) && ![1001, 1012, 1007, 1008].includes(f.requestId)).map((f) => f.requestId);
  const jpifn = answer[0]?.content?.jpifn ?? null;
  const ceilings = Object.fromEntries(query('SELECT pot_kind, full_at FROM game.banca_jackpot WHERE game_id = 2400 AND room_kind = 4 ORDER BY pot_kind')
    .split('\n').map((l) => l.split('|').map(Number)));
  const held = { 79: godJackpot(79), 39: godJackpot(39) };
  const lobbyAm = (kind) => answer.find((f) => f.requestId === 1012 && f.content?.kind === kind)?.content?.am;
  rec.step('the lobby: 1031 answered by 1001 with jpifn the gods\' ceilings (full_at), then 1012 golden and 1012 silver — a frame each, their am the jackpots held — both before 1007; only jackpot news before 1001',
    at1001 >= 0 && told.slice(at1001, at1001 + 4).join(' ') === '1001 1012:79 1012:39 1007' && jpifn?.['79'] === ceilings[79] && jpifn?.['39'] === ceilings[39]
      && lobbyAm(79) === held[79] && lobbyAm(39) === held[39] && otherBefore.length === 0,
    { told, newsBefore1001: before1001, otherBefore, jpifn, ceilings, am: { 79: lobbyAm(79), 39: lobbyAm(39) }, held });
  const labels = await waitFor(page, (am) => {
    const l = window.__genb.fishGodLobby();
    const shows = (x, v) => Boolean(x && x.seen && x.value === v && /\d/.test(x.text) && !/NaN|undefined/.test(x.text));
    return { ok: l.room4 && shows(l.golden, am[0]) && shows(l.silver, am[1]), l };
  }, [held[79], held[39]], 15_000, 'the lobby\'s gods\' labels');
  const labelOf = labels.l ?? labels.last?.l;
  rec.step('the lobby\'s two gods\' labels are numbers: each runs to its 1012 (its value) and shows its digits; room 4\'s button',
    labels.ok && digits(labelOf.golden.text).startsWith(String(held[79])) && digits(labelOf.silver.text).startsWith(String(held[39])), labelOf ?? labels);
  await page.screenshot({ path: path.join(cfg.artifacts, `fish4-lobby-${shots.tag}.png`) });

  // 3. Room 4: the run's desk opened (the only open one of the room), then the room's button — 1006 {kind:"4"}, its url the site's own wss
  // origin, the desk there, 2001 told; the page seated at that desk; 2034 golden then silver as it opens, never 2033 (no dragon in room 4).
  const desksBefore = query('SELECT count(*) FROM game.banca_desk WHERE game_id = 2400 AND room_kind = 4 AND closed_at IS NULL');
  const deskId = Number(query(`WITH opened AS (INSERT INTO game.banca_desk (id, game_id, room_kind, seed, world_started_at, opened_at)
      SELECT nextval('game.banca_desk_id_seq'), 2400, 4, ${GOD_SEED}, clock.at - ${GOD_PRE_ROLL_MS} * interval '1 millisecond', clock.at
        FROM (SELECT clock_timestamp() AS at) AS clock RETURNING id) SELECT id FROM opened`));
  const deskOpenedAt = rec.now();
  const fromRoom = rec.fish.length;
  const pressedRoom = await page.evaluate(() => window.__genb.fishRoom('4'));
  const asked1006 = await fishAfter(rec, fromRoom, (f) => f.direction === 'sent' && f.requestId === 1006);
  const told1006 = await fishAfter(rec, fromRoom, (f) => f.direction === 'received' && f.requestId === 1006);
  const desk = await fishAfter(rec, fromRoom, (f) => f.direction === 'opened' && f.socket > lobbySocket, 30_000);
  const deskSocket = desk?.socket ?? -1;
  const onDesk = (requestId, direction = 'received') => (f) => f.socket === deskSocket && f.direction === direction && f.requestId === requestId;
  const seated = await fishAfter(rec, fromRoom, onDesk(2001), 60_000);
  const [sessionId, sessionDesk, seat] = (query(`SELECT id, desk_id, seat FROM game.banca_session WHERE player_id = ${me} AND status = 1 ORDER BY id DESC LIMIT 1`) || '0|0|-1').split('|').map(Number);
  rec.step('room 4: the run\'s desk the only open one; 1006 {kind:"4"}, its url the site\'s own wss origin, the desk there, 2001 told; the page seated at the run\'s desk',
    desksBefore === '0' && pressedRoom && asked1006?.content?.kind === '4' && told1006?.content?.url === `wss://${cfg.host}${FISH_SOCKET}` && desk?.url === told1006.content.url
      && Boolean(seated) && sessionDesk === deskId,
    { desksBefore, deskId, pressed: pressedRoom, sent1006: asked1006?.content ?? null, url1006: told1006?.content?.url ?? null, desk: desk?.url ?? null, seated: Boolean(seated), session: { sessionId, sessionDesk, seat } });
  const opened2034 = await until(() => {
    const l = rec.fish.filter((f, i) => i >= fromRoom && onDesk(2034)(f));
    return l.length >= 2 ? l : null;
  }, 20_000) ?? rec.fish.filter((f, i) => i >= fromRoom && onDesk(2034)(f));
  rec.step('room 4: 2034 golden then silver as the desk opens, a frame each, their am the jackpots held; no 2033',
    opened2034.slice(0, 2).map((f) => f.content?.kind).join(' ') === '79 39' && opened2034[0].content.am === held[79] && opened2034[1].content.am === held[39]
      && fishCount(rec, fromRoom, onDesk(2033)) === 0,
    { told: opened2034.slice(0, 4).map((f) => f.content), held, told2033: fishCount(rec, fromRoom, onDesk(2033)) });

  // 4. The desk ready as a player's (its popups, D-CAM), then the admin's page — signed in, its levers on, room 4's golden jackpot and
  // the page's player (a seat it lists) chosen for an order — made ready while the god is awaited.
  await fishAfter(rec, fromRoom, onDesk(2002), 60_000);
  const ready = await fishDeskReady(page, rec);
  const adminSide = await adminBanCa(browser);
  const leversOn = await adminSide.page.locator('.bca-chip', { hasText: 'Cần gạt BẬT' }).first().waitFor({ timeout: 20_000 }).then(() => true, () => false);
  const potChosen = await adminSide.card.locator('select').first().selectOption('4:79', { timeout: 20_000 }).then(() => true, () => false);
  const playerChosen = await adminSide.card.locator('select').nth(1).selectOption(String(me), { timeout: 30_000 }).then(() => true, () => false);
  rec.step('the admin\'s page "Bắn Cá › Hũ & cài đặt", version 2400: signed in, levers on, the order of "Hũ Thần Vàng · Phòng 4" for the page\'s player, listed seated',
    adminSide.signedIn === 200 && leversOn && potChosen && playerChosen,
    { signedIn: adminSide.signedIn, leversOn, potChosen, playerChosen, deskReady: ready });

  // 5. The god (§5.1): 2044 then the golden god in 2006 — kind 79, its path ip and its dur — at most 60 s from the desk's opening; the
  // page draws it, by its id.
  const warned = await fishAfter(rec, fromRoom, onDesk(2044), GOD_ARRIVES_MS + 10_000);
  const arrived = await fishAfter(rec, fromRoom, (f) => onDesk(2006)(f) && godIn(f.content) !== null, GOD_ARRIVES_MS + 10_000);
  const god = godIn(arrived?.content) ?? {};
  const drawn = await waitFor(page, (fid) => {
    const g = window.__genb.fishGod();
    return { ok: Boolean(g && g.fishId === fid), g };
  }, god.fid ?? -1, 15_000, 'the god on the desk');
  rec.step('the golden god: 2044, then 2006 with kind 79, its path (ip) and its time (dur), at most 60 s from the desk\'s opening; the page draws it (GoldenGod1999, its id)',
    Boolean(warned) && Boolean(arrived) && fishCount(rec, fromRoom, onDesk(2044)) >= 1 && rec.fish.indexOf(warned) < rec.fish.indexOf(arrived)
      && god.fkd === 79 && god.ip >= 1 && god.ip <= 12 && god.dur > 0 && arrived.atMs - deskOpenedAt <= GOD_ARRIVES_MS && drawn.ok && drawn.g.kind === 79,
    { god: { fid: god.fid, fkd: god.fkd, ip: god.ip, dur: god.dur }, afterOpeningMs: arrived ? arrived.atMs - deskOpenedAt : null, drawn: drawn.g ?? drawn.last });

  // 6. Shots at it, tapped where the page draws it — one of its colliders a tap, each checked to land inside it — until it pops or swims
  // out. At its first item (2042), or with GOD_ORDER_LEFT_MS of its visit left at the latest, the admin orders its pop from the page.
  const fromGod = rec.fish.indexOf(arrived);
  const visitEnds = arrived.atMs + god.dur;
  const itemFrames = () => rec.fish.filter((f, i) => i > fromGod && onDesk(2042)(f));
  const popFrame = () => rec.fish.find((f, i) => i > fromGod && onDesk(2043)(f));
  const aim = { loops: 0, taps: 0, notDrawn: 0, noTarget: 0, outside: 0 };
  let ordered = null;
  while (rec.now() < visitEnds && !popFrame()) {
    aim.loops += 1;
    const seen = await page.evaluate(() => window.__genb.fishGod());
    if (!seen || seen.fishId !== god.fid) {
      aim.notDrawn += 1;
    } else {
      const targets = seen.targets.filter((t) => t.inside && t.onScreen);
      aim.outside += seen.targets.length - targets.length;
      if (targets.length === 0) {
        aim.noTarget += 1;
      } else {
        const t = targets[aim.loops % targets.length];
        await page.touchscreen.tap(Math.round(t.x), Math.round(t.y));
        aim.taps += 1;
      }
    }
    if (!ordered && (itemFrames().length > 0 || rec.now() >= visitEnds - GOD_ORDER_LEFT_MS)) {
      const at = rec.now();
      await adminSide.card.locator('input[placeholder="ghi chú"]').fill('e2e fish4');
      await adminSide.card.locator('button', { hasText: 'Đặt lệnh' }).click();
      const notice = await adminSide.page.locator('[role=status]').first().textContent({ timeout: 10_000 }).catch(() => null);
      ordered = { at, itemsBefore: itemFrames().length, notice };
    }
    await page.waitForTimeout(150);
  }
  // The items told to this seat while it swam: 2042 a bare array [{iid, staId, grw}] (§5.1), each a kind 5 award of the session in the
  // books — its ordinal the item, its won the grw, the bullet's bet times the item's multiplier.
  const hitsSent = fishCount(rec, fromGod, (f) => onDesk(2007, 'sent')(f) && f.content?.fid === god.fid);
  const told2042 = itemFrames();
  const items = told2042.flatMap((f) => (Array.isArray(f.content) ? f.content : [{ notAnArray: true }]));
  const awards = query(`SELECT ordinal, bet, multiplier, won FROM game.banca_award WHERE session_id = ${sessionId} AND kind = 5 AND boss_fish_id = ${god.fid} ORDER BY ordinal, won`)
    .split('\n').filter(Boolean).map((l) => l.split('|').map(Number));
  const unmatched = [...awards];
  const itemsInBooks = items.every((item) => {
    const at = unmatched.findIndex(([ordinal, bet, multiplier, won]) => ordinal === item.iid && won === item.grw && multiplier === GOD_ITEM_MULTIPLIERS[item.iid - 1] && won === bet * multiplier);
    if (at < 0) return false;
    unmatched.splice(at, 1);
    return true;
  });
  rec.step('shots tapped on the golden god: hits sent on its id (2007), its items told by 2042 — a bare array [{iid, staId, grw}] of this seat — each a kind 5 award of the session in the books',
    hitsSent >= 1 && told2042.length >= 1 && (ordered?.itemsBefore ?? 0) >= 1 && items.every((item) => item.staId === seat && item.iid >= 1 && item.iid <= 7 && item.grw > 0) && itemsInBooks,
    { aim, hitsSent, items, awards, itemsBeforeOrder: ordered?.itemsBefore ?? null });

  // 7. The admin's order (V605, step P4d), pending in the books once placed — then the next hits pop the golden jackpot: 2043 {w:true,
  // r:[{staId, wam}]} to this desk, this seat the winner; in the books the order taken by the session, the pop of cause 4 on pot 79 —
  // the god's, carrying out the order — its amount the wam, the session's winnings holding it and the items.
  const orderRow = (query(`SELECT id, status, player_id, pot_kind, room_kind, created_by, coalesce(session_id, 0), note FROM game.banca_pop_order
                             WHERE game_id = 2400 ORDER BY id DESC LIMIT 1`) || '').split('|');
  const [orderId, orderStatus, orderPlayer, orderPot, orderRoom] = orderRow.slice(0, 5).map(Number);
  rec.step('the admin orders the golden jackpot\'s pop from its page: "Đã đặt lệnh nổ Hũ Thần Vàng.", the order in the books for room 4\'s pot 79 and the page\'s player, by this admin',
    ordered?.notice === 'Đã đặt lệnh nổ Hũ Thần Vàng.' && orderPlayer === me && orderPot === 79 && orderRoom === 4 && orderRow[5] === `admin:${admin.username}` && orderRow[7] === 'e2e fish4',
    { ordered, order: orderRow });
  const popped = popFrame();
  const popRow = await until(() => query(`SELECT id, cause, pot_kind, session_id, amount, boss_fish_id, coalesce(pop_order, 0), desk_id FROM game.banca_pop
                                            WHERE game_id = 2400 AND room_kind = 4 ORDER BY id DESC LIMIT 1`) || null, 10_000);
  const [popId, cause, popPot, popSession, amount, popFish, popOrder, popDesk] = (popRow ?? '0|0|0|0|0|0|0|0').split('|').map(Number);
  const orderAfter = query(`SELECT status, coalesce(session_id, 0) FROM game.banca_pop_order WHERE id = ${orderId}`);
  const won = Number(query(`SELECT won FROM game.banca_session WHERE id = ${sessionId}`));
  const winner = popped?.content?.r?.[0];
  rec.step('the order pops the golden god on its next hits: 2043 {w:true, r:[{staId, wam}]}, this seat the winner; the order taken by the session, the pop cause 4 on pot 79 of the god for it, its amount the wam',
    Boolean(popped) && popped.content.w === true && popped.content.r.length === 1 && winner.staId === seat && winner.wam === amount
      && orderAfter === `2|${sessionId}` && cause === 4 && popPot === 79 && popSession === sessionId && popFish === god.fid && popOrder === orderId && popDesk === deskId
      && amount >= held[79] && won >= amount + awards.reduce((sum, a) => sum + a[3], 0),
    { told2043: popped?.content ?? null, pop: { popId, cause, popPot, popSession, amount, popFish, popOrder, popDesk }, order: orderAfter, sessionWon: won, aim });
  const shown = await waitFor(page, (wam) => {
    const w = window.__genb.fishGodWon();
    return { ok: Boolean(w && w.winValue === wam), w };
  }, amount, 30_000, 'the golden jackpot\'s popup');
  await page.screenshot({ path: path.join(cfg.artifacts, `fish4-won-${shots.tag}.png`) });
  rec.step('the page shows the win: the golden jackpot\'s popup (GodJackpotWinPopup1999), its value the wam', shown.ok, shown.w ?? shown.last);

  // 8. The admin's page shows it: the order "Đã nổ", the pop "theo lệnh" of "Thần Vàng" on "Hũ Thần Vàng".
  const pageRows = await waitFor(adminSide.page, () => {
    const card = (title) => [...document.querySelectorAll('.bca-card')].find((c) => c.textContent.includes(title));
    const first = (title) => card(title)?.querySelector('tbody tr')?.textContent ?? '';
    const order = first('Lệnh nổ hũ');
    const pop = first('Lần nổ hũ thật');
    return { ok: order.includes('Hũ Thần Vàng') && order.includes('Đã nổ') && pop.includes('theo lệnh') && pop.includes('Hũ Thần Vàng') && pop.includes('Thần Vàng'), order, pop };
  }, null, 20_000, 'the admin page\'s order and pop');
  await adminSide.page.screenshot({ path: path.join(cfg.artifacts, `fish4-admin-${shots.tag}.png`), fullPage: true });
  rec.step('the admin\'s page shows the order "Đã nổ" and the pop "theo lệnh", "Thần Vàng" on "Hũ Thần Vàng"', pageRows.ok, { order: pageRows.order ?? pageRows.last?.order, pop: pageRows.pop ?? pageRows.last?.pop });
  rec.step('room 4\'s desk never told 2033 (no dragon there)', fishCount(rec, fromRoom, onDesk(2033)) === 0, { told2033: fishCount(rec, fromRoom, onDesk(2033)) });
  await adminSide.context.close();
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

// ---- E2E_PHASE=cards4 (e2e plan E4b; card-table step B5, client patch V1): a table of FOUR of Tiến Lên Miền Nam (gid 11, 3001 in the
// books), made by the page through its "create a table" popup (TaoBanViewController: "4 Người", the lowest stake; no password field —
// patch V2) and played through its buttons against three seats on node's sockets that join from the table list (300). The page, B and C
// play singles (genb-tienlen.mjs); D passes whenever it may and leads only when it must (the first lead of a round), so a round it does
// not lead knocks it out (cóng). What happens is counted, never arranged — the deal is the server's — and each case is demanded at least
// once (lead 15/12), every time it comes shown right:
//   (a) a free trick the page leads right after a seat went out — the trick the seat went out in is over, nR true told the page —: the page
//       shows a new trick (no pass button, the table cleared);
//   (b) the page answers the last play of a seat that went out: nR false, the pass button shown, the cards still on the table, no new trick;
//   (c) a round D is knocked out of without having led: its 252 row lT 1, its m the ledger's.
// Rounds until the three are met, at most FOUR_MOST_ROUNDS or FOUR_BUDGET_MS; a case not met is reported with the counts and the phase
// fails. Each round is checked as E3 checks it (places, lT, m and mX on the ledger, two transactions, the same 252 to every seat), the
// page's seat moved by its presses alone, and K3 on every socket. At the end the page leaves through its back button, the others leave,
// and the table closes: 3001's open tables as many as before.
const FOUR_MOST_ROUNDS = 12;
const FOUR_BUDGET_MS = 33 * 60_000;
const either = (...commands) => (f) => commands.some((c) => cmd(c)(f));

async function tienLenFourPhase(browser, rec, shots) {
  const gid = cfg.gid;
  const game = TIEN_LEN[gid];
  const ctl = TL_CONTROLLERS[gid];
  const site = genbSite({ base: cfg.base, siteAddress: env.E2E_SITE_ADDRESS, query });
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  await attach(context, rec);
  const page = await context.newPage();
  rec.page = page;
  await watchPage(context, page, rec);
  const ownerId = playerId(cfg.username);
  const players = [second, third, fourth];
  const nodeIds = players.map((p) => playerId(p.username));
  const ids = [ownerId, ...nodeIds];
  const labels = ['page', 'B', 'C', 'D'];
  const labelOf = Object.fromEntries(ids.map((id, i) => [id, labels[i]]));
  const D = nodeIds[2];
  const openTables = () => Number(query(`SELECT count(*) FROM game.card_table WHERE game_id = ${game.book} AND status = 1`));
  const openBefore = openTables();
  const counts = {
    rounds: 0, instantWins: 0, moves: 0, chops: 0, outs: 0, roundsDForced: 0, roundsDKnockedOut: 0,
    freeToPage: 0, freeToPageAfterAnOut: 0, freeToPageRightAfterAnOut: 0, pageAnswersAnOut: 0, untakenPresses: 0,
  };
  const runs = [];
  rec.cardsRun = { gid, book: game.book, seats: 4, counts, runs };

  // 1. In, the game's tile, its room list (as tienLenCardsPhase).
  await page.goto(cfg.base);
  const booted = await loginPopupWithImage(page, 150_000, true);
  rec.step('boot: the login popup with a captcha image', booted.ok, { pressedLoginButton: booted.pressed, presses: booted.presses, authLastSeen: booted.authLastSeen ?? null, login: booted.state?.login ?? null, scene: booted.state?.scene ?? null });
  const right = await logInThroughPopup(page, rec, cfg.username, cfg.password, true);
  const ledgerBefore = ledger(cfg.username);
  const lobby = await lobbyShowing(page, ledgerBefore.gold, 60_000);
  rec.step('logged in: the lobby, the label = the ledger', right.login?.code === 200 && lobby.ok, { labels: lobby.state?.labels ?? lobby.last?.state?.labels, ledger: ledgerBefore });
  const fromTile = rec.frames.length;
  const tile = await waitFor(page, (id) => {
    const opened = window.__genb.openGame(id);
    return { ok: opened !== 'no tile', opened, tiles: window.__genb.tiles() };
  }, `vgcg_${gid}`, 30_000, `the tile vgcg_${gid}`);
  const listed = await waitFor(page, ([name, scene]) => {
    const s = window.__genb.tl(name);
    return { ok: s.scene === scene && s.quickPlay, s };
  }, [ctl, TL_SCENES[gid]], 120_000, `the room list of ${game.name}`);
  const list300 = await frameAfter(rec, fromTile, onCard('sent', (f) => f.cmd === 300), 20_000);
  rec.step(`the ${game.name} tile: its scene, its room list, a 300 of gid ${gid} sent`, listed.ok && bodyOf(list300)?.gid === gid,
    { tapped: tile.ok ? tile.opened : tile.last, sent300: bodyOf(list300) ?? null, scene: listed.s?.scene ?? listed.last?.s?.scene });

  // 2. "Tạo bàn" (RoomController.onClickTaoBan, RC:181-190): 311, the popup; "4 Người" and the lowest stake; its OK (btnOKPress, T631:125-150).
  let from = rec.frames.length;
  const tapped = await page.evaluate(() => window.__genb.pressAnywhere('onClickTaoBan'));
  const asked311 = await frameAfter(rec, from, onCard('sent', (f) => f.cmd === 311));
  const told311 = await frameAfter(rec, from, onCard('received', (f) => f.cmd === 311));
  const shown = await waitFor(page, () => {
    const p = window.__genb.createPopup();
    return { ok: p.shown && p.stakes.length > 0, p };
  }, null, 20_000, 'the create-a-table popup');
  // The popup scrolls itself to its middle stake 0.1 s after it loads, for 0.5 s, and snaps back onto a stake each time a scroll ends
  // (its SCROLL_ENDED: never quite at rest): tapped once that first scroll is over — "4 Người", then "−" down to the lowest stake, the
  // stake read under the middle as btnOKPress reads it.
  await sleep(1_200);
  const taps = [await page.evaluate(() => window.__genb.createPopupTap('four'))];
  for (let i = 0; i < 15; i++) {
    const p = await page.evaluate(() => window.__genb.createPopup());
    if (!p.shown || p.index === 0) break;
    taps.push(await page.evaluate(() => window.__genb.createPopupTap('previous')));
    await sleep(500);
  }
  await sleep(600);
  const chosen = await waitFor(page, () => {
    const p = window.__genb.createPopup();
    return { ok: p.shown && p.four && !p.two && p.index === 0, p };
  }, null, 10_000, 'four seats and the lowest stake');
  const popup = chosen.p ?? chosen.last?.p ?? shown.p ?? shown.last?.p;
  await page.screenshot({ path: path.join(cfg.artifacts, `create-${shots.tag}.png`) });
  const offered = bodyOf(told311)?.b;
  rec.step('"Tạo bàn": 311 of gid 11 sent and answered; the popup offers 2 or 4 Người and the stakes of 311, no password field; set to 4 Người and the lowest stake',
    tapped === true && bodyOf(asked311)?.gid === gid && Array.isArray(offered) && shown.ok && taps.every((t) => t === 'pressed') && chosen.ok
    && JSON.stringify(popup.stakes) === JSON.stringify(offered) && popup.sizes[0] === 2 && popup.sizes[1] === 4 && !popup.password,
    { offered, popup, taps: taps.length, screenshot: `create-${shots.tag}.png` });
  const stake = popup.stake;
  from = rec.frames.length;
  const okPressed = await page.evaluate(() => {
    const p = window.__genb.live('TaoBanViewController');
    return Boolean(p) && window.__genb.pressIn(p.node, 'btnOKPress');
  });
  const sent308 = await frameAfter(rec, from, onCard('sent', (f) => f.cmd === 308));
  const told308 = await frameAfter(rec, from, onCard('received', (f) => f.cmd === 308));
  const asked = bodyOf(sent308);
  rec.step('OK: the page sends 308 {cmd:308, aid:1, gid:11, b:<the stake chosen>, Mu:4, iJ:true, inc:false, pwd:""}',
    okPressed === true && asked?.cmd === 308 && asked.aid === 1 && asked.gid === gid && asked.b === stake && asked.Mu === 4 && asked.iJ === true
    && asked.inc === false && asked.pwd === '' && Object.keys(asked).length === 8, { sent: sent308?.frame ?? null });
  const ri = bodyOf(told308)?.ri;
  // A 308 the server refuses stops the phase here (lead 15/12: reported, never turned into a join from the list).
  rec.step('308 answered with a ri: gid 11, four seats, the stake, a pool to make a table', ri?.gid === gid && ri.Mu === 4 && ri.b === stake && ri.rid >= 2_000_000_000,
    { answer: told308?.frame ?? null });
  const joinSent = await frameAfter(rec, from, onCard('sent', (f) => f.type === 3));
  const joined = await frameAfter(rec, from, onCard('received', (f) => f.type === 3));
  const snapshot = await frameAfter(rec, from, onCard('received', (f) => f.cmd === 202));
  const tableId = joined?.frame?.[3];
  rec.cardsRun.tableId = tableId;
  const stakeWords = await page.evaluate((b) => window.__genb.formatMoney(b), stake);
  const seated = await waitFor(page, ([name, words]) => {
    const s = window.__genb.tl(name);
    return { ok: s.table && !s.quickPlay && s.money !== null && s.stake === words, s };
  }, [ctl, stakeWords], 20_000, 'the table on screen');
  const onScreen = seated.s ?? seated.last?.s ?? {};
  await page.screenshot({ path: path.join(cfg.artifacts, `table-${shots.tag}.png`) });
  rec.step(`the page joins its table: [3,"Simms",rid,""]; [3,true,0,table,""]; 202 gS 1 Mu 4; ${game.book} with four seats in the books; on screen the game's name and the stake ("${stakeWords}")`,
    JSON.stringify(joinSent?.frame) === JSON.stringify([3, 'Simms', ri.rid, '']) && joined?.frame?.[1] === true && tableId > 0
    && bodyOf(snapshot)?.gS === 1 && bodyOf(snapshot)?.Mu === 4 && query(`SELECT game_id || ':' || seats FROM game.card_table WHERE id = ${tableId}`) === `${game.book}:4`
    && seated.ok && (onScreen.name === TL_NAMES[gid] || (onScreen.name === null && onScreen.nameImage)),
    { table: tableId, name: onScreen.name, stake: onScreen.stake, stakeWords, screenshot: `table-${shots.tag}.png` });

  // 3. B, C, D on node's sockets, from the table list: the row of gid 11 at that stake and four seats.
  const lobbyFrame = (command, extra) => [6, 'Simms', 'channelPlugin', { cmd: command, aid: '1', gid, ...extra }];
  const sockets = [];
  for (const [i, p] of players.entries()) {
    const session = await site.logIn(cfg.profilePath, p.username, p.password);
    const sock = await site.cardSocket(cfg.profilePath, session);
    sockets.push(sock);
    // The table list is read at most once every 2 s a game (LobbyTables.PoolsFor), and the page's own room list asked it moments ago:
    // asked again, as a player refreshes the list, until the new table shows.
    let rows = [];
    let row = null;
    let lists = 0;
    for (; lists < 8 && !row; lists++) {
      if (lists > 0) await sleep(1_500);
      const at = sock.card.frames.length;
      sock.card.send(lobbyFrame(300));
      rows = (await sock.card.next(cmd(300), 15_000, at))?.[1]?.rs ?? [];
      row = rows.find((r) => r.gid === gid && r.b === stake && r.Mu === 4) ?? null;
    }
    const at = sock.card.frames.length;
    if (row) sock.card.send([3, 'Simms', row.rid, '']);
    const answer = row ? await sock.card.next((f) => Array.isArray(f) && f[0] === 3, 15_000, at) : null;
    rec.step(`${labels[i + 1]} (node) joins from 300: the row of gid 11 at that stake and four seats lands at the page's table`,
      row?.uC >= 1 && answer?.[1] === true && answer[3] === tableId, { row, lists, answer: answer ?? null, rows: row ? undefined : rows.slice(0, 6) });
  }
  rec.step('four seated at the table in the books', query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND left_at IS NULL`) === '4');
  const socketOf = Object.fromEntries(nodeIds.map((id, i) => [id, sockets[i]]));
  const clock = sockets[0];
  await sleep(1_000);

  // 4. Rounds, until the three cases are met.
  const began = Date.now();
  const met = () => counts.freeToPageRightAfterAnOut >= 1 && counts.pageAnswersAnOut >= 1 && counts.roundsDKnockedOut >= 1;
  let lastWasInstant = false;
  for (let number = 1; number <= FOUR_MOST_ROUNDS && !met() && Date.now() - began < FOUR_BUDGET_MS; number++) {
    if (number > 1) await sleep(lastWasInstant ? 12_500 : 8_000);
    const accountsBefore = ledgerAccounts(query);
    const roundsBefore = Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`));
    const roundFrom = rec.frames.length;
    const starts = new Map(sockets.map((s) => [s, s.card.frames.length]));
    // B, C, D ready, each told to the page (a ready while the table still shows a result is dropped: asked again); then the page's start.
    for (const [i, sock] of sockets.entries()) {
      let told = null;
      for (let attempt = 0; attempt < 8 && !told; attempt++) {
        const at = rec.frames.length;
        sock.card.send([5, 'Simms', tableId, { cmd: 5 }]);
        told = await frameAfter(rec, at, onCard('received', (f) => f.cmd === 5 && bodyOf(f)?.uid === nodeIds[i]), 2_000);
      }
      if (!told) rec.step(`round ${number}: ${labels[i + 1]}'s ready is told to the page`, false);
    }
    const startShown = await waitFor(page, (name) => ({ ok: window.__genb.tl(name).start }), ctl, 10_000, 'the start button');
    from = rec.frames.length;
    const pressed = startShown.ok ? await page.evaluate((name) => window.__genb.tlPress(name, 'start'), ctl) : 'no start button';
    const startSent = await frameAfter(rec, from, onCard('sent', (f) => f.cmd === 5));
    const firstFrame = await frameAfter(rec, from, onCard('received', (f) => f.cmd === DEAL || f.cmd === FINISH));
    rec.step(`round ${number}: the start pressed, {cmd:5} sent, a 250 (or a win at the deal, a 252)`, pressed === 'pressed' && Boolean(startSent) && Boolean(firstFrame), { pressed });
    const first = bodyOf(firstFrame);
    const rowSeen = await until(() => Number(query(`SELECT count(*) FROM game.card_round WHERE table_id = ${tableId}`)) === roundsBefore + 1, 15_000);
    if (!rowSeen) rec.step(`round ${number}: the round's row`, false);
    const round = query(`SELECT max(id) FROM game.card_round WHERE table_id = ${tableId}`);
    const held = query(`SELECT game_id || ':' || dealt || ':' || hold FROM game.card_round WHERE id = ${round}`);
    if (held !== `${game.book}:4:${game.holdStakes * stake}`) rec.step(`round ${number}: held under ${game.book}, four dealt, ${game.holdStakes} stakes a seat`, false, { held });

    const record = { number, round, instant: first.cmd === FINISH, outs: [], knockedOut: [], dForced: false, free: [], answers: [], presses: [], untaken: [] };
    runs.push(record);
    let finish = null;
    const dealt = {};
    const hands = {};
    if (record.instant) {
      counts.instantWins++;
      finish = first;
    } else {
      dealt[ownerId] = [...first.cs];
      for (const [i, id] of nodeIds.entries()) {
        const deal = await sockets[i].card.next(cmd(DEAL), 15_000, starts.get(sockets[i]));
        if (deal?.[1]?.cs?.length !== 13) rec.step(`round ${number}: 250 to ${labels[i + 1]}, thirteen cards`, false);
        dealt[id] = [...deal[1].cs];
      }
      for (const id of ids) hands[id] = [...dealt[id]];
      const handShown = await waitFor(page, ([name, n]) => {
        const s = window.__genb.tl(name);
        return { ok: s.hand.length === n, s };
      }, [ctl, 13], 15_000, 'the hand on screen');
      const all = ids.flatMap((id) => dealt[id]);
      rec.step(`round ${number}: 250 to each seat, thirteen cards, no card in two hands; the page shows its thirteen`,
        first.cs.length === 13 && new Set(all).size === 52 && handShown.ok && sameCards(handShown.s.hand, dealt[ownerId]));

      // The play: the clock is B's socket (every 251, in order); each seat acts once on each 251 that names it.
      let cursor = starts.get(clock);
      let toAct = first.tP.uid;
      let onTable = null;
      let lastPlayBy = null;
      let freeNext = false;
      let outInTrick = false;
      let trickEndedWithOut = false;
      let last = null;
      let turn = 0;
      let acted = -1;
      const placed = [];
      let knocked = null;
      const absorb = () => {
        while (!finish && cursor < clock.card.frames.length) {
          const f = clock.card.frames[cursor++];
          if (!either(MOVE, FINISH)(f)) continue;
          const body = f[1];
          const { fP } = body;
          const played = Array.isArray(fP?.dCs) && fP.dCs.length > 0;
          let wentOut = false;
          if (played) {
            hands[fP.uid] = hands[fP.uid].filter((c) => !fP.dCs.includes(c));
            onTable = fP.dCs;
            lastPlayBy = fP.uid;
            if (fP.mX !== undefined) counts.chops++;
            if (hands[fP.uid].length === 0) {
              wentOut = true;
              if (placed.length === 0) knocked = ids.filter((id) => hands[id].length === 13);
              placed.push(fP.uid);
              outInTrick = true;
              counts.outs++;
              record.outs.push({ seat: labelOf[fP.uid], place: placed.length, roundGoesOn: cmd(MOVE)(f) });
            }
          }
          if (cmd(FINISH)(f)) {
            finish = body;
            return;
          }
          counts.moves++;
          turn++;
          const { tP, nR } = body;
          if (tP?.pS !== TO_ACT || !ids.includes(tP.uid) || typeof nR !== 'boolean') rec.step(`round ${number}: a 251 as the contract says`, false, { frame: body });
          trickEndedWithOut = nR === true ? outInTrick : false;
          if (nR === true) outInTrick = false;
          freeNext = nR === true;
          toAct = tP.uid;
          last = { body, wentOut };
        }
      };
      const deadline = Date.now() + 300_000;
      while (Date.now() < deadline) {
        absorb();
        if (finish) break;
        const free = freeNext || lastPlayBy === null;
        if (acted === turn) {
          await sleep(200);
          continue;
        }
        if (toAct !== ownerId) {
          // A seat of node's: D passes whenever it may; on a free trick it must lead.
          const move = toAct === D && !free ? { cmd: 254 } : chooseMove(hands[toAct], free ? null : onTable, free);
          if (toAct === D && move.cmd === PLAY) record.dForced = true;
          acted = turn;
          socketOf[toAct].card.send([5, 'Simms', tableId, move]);
          continue;
        }
        // The page's turn, as it shows it: a free trick after a 251 (nR true) a new trick; the last play of a seat that went out, to answer.
        const kind = free ? (turn > 0 ? 'free' : 'lead') : last?.wentOut ? 'answer' : 'beat';
        const ready = await waitFor(page, ([name, k]) => {
          const s = window.__genb.tl(name);
          // "Đánh" shows on a free trick; on a play to answer only when a card of the hand beats it (danhBai: no recommended cards ⇒
          // btnDanhBai hidden), "Bỏ lượt" alone otherwise.
          const shows = k === 'free' ? s.play && !s.pass && s.onTable === 0 : k === 'answer' ? s.pass && s.onTable > 0 && !s.newRound : s.play || s.pass;
          return { ok: s.myTurn && shows, s };
        }, [ctl, kind], 5_000, 'the page\'s turn');
        const s = ready.s ?? ready.last?.s;
        if (!ready.ok && !(s && s.myTurn)) {
          await sleep(300);
          continue;
        }
        const action = await pagePlays(page, ctl, chooseMove(s.hand, free ? null : onTable, free));
        if (!taken(action)) {
          record.untaken.push(action);
          counts.untakenPresses++;
          await sleep(300);
          continue;
        }
        acted = turn;
        record.presses.push(action);
        if (kind === 'free') {
          const entry = { turn, nR: last.body.nR ?? null, afterAnOut: placed.length > 0, rightAfterAnOut: trickEndedWithOut, passHidden: !s.pass, tableCleared: s.onTable === 0 };
          entry.ok = ready.ok && last.body.nR === true;
          record.free.push(entry);
          counts.freeToPage++;
          if (entry.ok && entry.afterAnOut) counts.freeToPageAfterAnOut++;
          if (entry.ok && entry.rightAfterAnOut) counts.freeToPageRightAfterAnOut++;
        }
        if (kind === 'answer') {
          const entry = { turn, to: labelOf[lastPlayBy], nR: last.body.nR ?? null, passShown: s.pass, onTable: s.onTable, newRound: s.newRound };
          entry.ok = ready.ok && last.body.nR === false;
          record.answers.push(entry);
          if (entry.ok) counts.pageAnswersAnOut++;
        }
      }
      if (!finish) rec.step(`round ${number}: the round ends`, false, { outs: record.outs, turn });
      record.knockedOut = (knocked ?? []).map((id) => labelOf[id]);
      if (record.dForced) counts.roundsDForced++;

      // The 252 against what the run saw (as E3): places in the order of the outs, the seat left playing next, the knocked out last.
      const rows = [finish.fP, ...finish.ps];
      const byUid = Object.fromEntries(rows.map((r) => [r.uid, r]));
      const stillPlaying = ids.filter((id) => !placed.includes(id) && !(knocked ?? []).includes(id));
      const placesOk = rows.length === 4 && placed.every((id, i) => byUid[id]?.wI === i + 1) && stillPlaying.length <= 1
        && stillPlaying.every((id) => byUid[id]?.wI === placed.length + 1)
        && (knocked ?? []).every((id) => byUid[id]?.wI > placed.length + stillPlaying.length && byUid[id]?.lT === 1)
        && ids.filter((id) => !(knocked ?? []).includes(id)).every((id) => byUid[id]?.lT !== 1);
      rec.step(`round ${number}: 252 — places in the order the seats went out, the seat left playing next, the knocked out last with lT 1, no other lT 1`,
        placesOk, { places: Object.fromEntries(ids.map((id) => [labelOf[id], byUid[id]?.wI])), lT: Object.fromEntries(ids.map((id) => [labelOf[id], byUid[id]?.lT])),
          outs: record.outs, knockedOut: record.knockedOut });
      const pageMoves = madeBy(clock.card.frames.slice(starts.get(clock)), ownerId);
      rec.step(`round ${number}: every move of the page's seat on the wire is a press of the page that took`, pageMoves === record.presses.length && record.presses.length > 0,
        { pageMoves, presses: record.presses.length, untaken: record.untaken.length, lastUntaken: record.untaken.slice(-2) });
      const shownWrong = [...record.free, ...record.answers].filter((e) => !e.ok);
      rec.step(`round ${number}: every free trick the page led was told by nR and shown as one; every last play of a seat out it answered was shown as one to answer`,
        shownWrong.length === 0, { free: record.free, answers: record.answers });
    }
    if (record.instant) {
      rec.step(`round ${number}: a win at the deal — one 252 without fP, four rows of thirteen cards, one whR`,
        !finish.fP && finish.ps?.length === 4 && finish.ps.every((p) => p.cs?.length === 13) && finish.ps.filter((p) => p.whR !== undefined).length === 1);
    }

    // The books (as E3), and the page's seat shows its own.
    await sleep(1_500);
    const settled = query(`SELECT game_id || ':' || status FROM game.card_round WHERE id = ${round}`);
    const net = roundNet(query, round);
    const moved = movedAccounts(accountsBefore, ledgerAccounts(query));
    const told = [...(finish.fP ? [finish.fP] : []), ...finish.ps].map((p) => ({ uid: p.uid, m: p.m, mX: p.mX }));
    const seatDelta = (id) => net.net.find((a) => a.kind === 'player_main' && a.owner === id)?.delta ?? 0;
    const rake = net.net.filter((a) => a.kind === 'house_rake_pending');
    const goldOf = (id) => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${id} AND kind = 1`));
    const money = await waitFor(page, ([name, g]) => {
      const s = window.__genb.tl(name);
      return { ok: s.money === g, s };
    }, [ctl, goldOf(ownerId)], 15_000, 'the seat\'s money on screen');
    const booksOk = settled === `${game.book}:2` && told.length === 4 && told.every((p) => p.m === goldOf(p.uid) && p.mX === seatDelta(p.uid))
      && net.transactions === 2 && net.net.every((a) => a.kind === 'player_main' || a.kind === 'house_rake_pending') && rake.length <= 1
      && ids.reduce((sum, id) => sum + seatDelta(id), 0) + (rake[0]?.delta ?? 0) === 0
      && moved.filter((a) => a.kind === 'player_main').every((a) => ids.includes(a.owner) && a.delta === seatDelta(a.owner));
    rec.step(`round ${number}: every m the ledger's balance, every mX the seat's move on the ledger, the page's seat shows its own; Settled under ${game.book}; only the four seats and the rake moved`,
      booksOk && money.ok, { told, settled, round: net, onScreen: money.s?.money ?? money.last?.s?.money });
    if (!record.instant && record.knockedOut.includes('D') && !record.dForced) counts.roundsDKnockedOut++;
    // The same 252 to every seat; K3 on every socket: before it, no frame told a seat a card of another.
    const pageFinish = rec.frames.slice(roundFrom).find(onCard('received', (f) => f.cmd === FINISH));
    const same = [bodyOf(pageFinish), ...await Promise.all(sockets.map((s) => s.card.next(cmd(FINISH), 15_000, starts.get(s)).then((f) => f?.[1])))]
      .every((b) => JSON.stringify(b) === JSON.stringify(finish));
    rec.step(`round ${number}: the page and the three seats were told the same 252`, same);
    if (!record.instant) {
      const leaks = [];
      const pageFrames = rec.frames.slice(roundFrom).filter((f) => f.path === '/ws/card' && f.direction === 'received');
      const views = [[ownerId, pageFrames.slice(0, pageFrames.findIndex((f) => f.cmd === FINISH)).map((f) => f.frame)]];
      for (const [i, s] of sockets.entries()) {
        const frames = s.card.frames.slice(starts.get(s));
        views.push([nodeIds[i], frames.slice(0, frames.findIndex(cmd(FINISH)))]);
      }
      let own = 0;
      for (const [id, frames] of views) {
        for (const frame of frames) {
          for (const holder of holders(frame)) {
            if ((holder.cmd === DEAL || holder.uid === id) && holder.cs.every((c) => dealt[id].includes(c))) own++;
            else leaks.push({ seat: labelOf[id], cmd: holder.cmd ?? null, uid: holder.uid ?? null });
          }
        }
      }
      rec.step(`round ${number}: K3 — no frame before the 252 told a seat a card of another, and each seat was told its own hand`, leaks.length === 0 && own >= 4, { own, leaks: leaks.slice(0, 5) });
    }
    const refused = [rec.frames.slice(roundFrom).filter(onCard('received', (f) => f.cmd === 1)).map((f) => bodyOf(f)),
      ...sockets.map((s) => s.card.frames.slice(starts.get(s)).filter(cmd(1)).map((f) => f[1]))].flat();
    rec.step(`round ${number}: the server refused no move of any seat`, refused.length === 0, { refused: refused.slice(0, 3) });
    await page.screenshot({ path: path.join(cfg.artifacts, `finished-${shots.tag}-${number}.png`) });
    counts.rounds++;
    lastWasInstant = record.instant;
  }
  rec.step(`the three cases met: (a) a free trick the page led right after a seat went out ${counts.freeToPageRightAfterAnOut}, (b) the last play of a seat out the page answered ${counts.pageAnswersAnOut}, (c) rounds D was knocked out of without leading ${counts.roundsDKnockedOut}`,
    met(), counts);

  // 5. Out: the page through its back button and the popup's exit (CardGameTableController.onBackClick, InGameBackPopup.onClickExit), the
  //    three seats by [4,"Simms",table]; the table closes, 3001's open tables as many as before.
  await sleep(lastWasInstant ? 12_500 : 8_000);
  from = rec.frames.length;
  const back = await page.evaluate(() => window.__genb.pressAnywhere('onBackClick'));
  const exitShown = await waitFor(page, () => {
    const p = window.__genb.live('InGameBackPopup');
    return { ok: Boolean(p) && window.__genb.pressIn(p.node, 'onClickExit') === true };
  }, null, 10_000, 'the exit of the back popup');
  const pageLeft = await until(() => query(`SELECT count(*) FROM game.card_seat WHERE table_id = ${tableId} AND player_id = ${ownerId} AND left_at IS NULL`) === '0', 20_000);
  const listBack = await waitFor(page, ([name, scene]) => {
    const s = window.__genb.tl(name);
    return { ok: s.scene === scene && s.quickPlay, s };
  }, [ctl, TL_SCENES[gid]], 30_000, 'the room list again');
  rec.step('the page leaves through its back button and the popup\'s exit: its seat left in the books, the room list on screen', back === true && exitShown.ok && Boolean(pageLeft) && listBack.ok,
    { sent: rec.frames.slice(from).filter(onCard('sent', () => true)).map((f) => f.frame).slice(0, 4) });
  for (const s of sockets) s.card.send([4, 'Simms', tableId]);
  const closed = await until(() => query(`SELECT status FROM game.card_table WHERE id = ${tableId}`) === '2', 30_000);
  const openAfter = openTables();
  rec.step(`the table the page made closes once every seat left: ${game.book}'s open tables ${openBefore} before, ${openAfter} after`, Boolean(closed) && openAfter === openBefore,
    { table: tableId, status: query(`SELECT status FROM game.card_table WHERE id = ${tableId}`) });
  const lists = rec.frames.slice(fromTile).filter(onCard('sent', (f) => f.cmd === 300)).map((f) => bodyOf(f)?.gid);
  rec.step(`K8: every 300 the page sent in the scene names gid ${gid}`, lists.length > 0 && lists.every((g) => g === gid), { gids: lists });
  for (const s of sockets) s.card.socket.close();
  await context.close();
}

async function main() {
  const rec = new Recorder();
  const tag = (cfg.phase === 'cards' && cfg.gid !== 2) || cfg.phase === 'cards4' ? `${cfg.portal}-${cfg.phase}-${cfg.gid}` : `${cfg.portal}-${cfg.phase}`;
  const shots = { tag, captcha: `captcha-${tag}.png`, lobby: `lobby-${tag}.png`, condition12: `condition12-${tag}.png` };
  const browser = await chromium.launch({
    headless: process.env.E2E_HEADED !== '1',
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
  });
  let ok = true;
  try {
    await ({ closed: closedPhase, open: openPhase, cards: { 2: cardsPhase, 6: env.E2E_CLIENT_ROLE === 'served' ? pokerServedPhase : pokerCardsPhase }[cfg.gid] ?? tienLenCardsPhase, cards4: tienLenFourPhase, fish: fishPhase, fish4: fish4Phase }[cfg.phase])(browser, rec, shots);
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
    const client = { commit: cfg.clientCommit, table: cfg.clientTable, role: env.E2E_CLIENT_ROLE ?? '' };
    fs.writeFileSync(path.join(cfg.artifacts, `genb-${tag}.json`), JSON.stringify({ portal: cfg.portal, phase: cfg.phase, gid: cfg.gid, client, ok, profileAnswers: profiles.map((p) => p.http), ...kept }, null, 1));
  }
  console.log(`${ok ? 'PASS' : 'FAIL'} genb ${tag}`);
  process.exit(ok ? 0 : 1);
}

await main();
