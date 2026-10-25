#!/usr/bin/env node
// P3 + P4 acceptance harness: a real browser drives the real web client against BASE_URL with the WebSocket codec CODEC,
// through sign-up -> logout -> a wrong password -> sign-in -> page reload (auto-login) -> a tab return after the login
// ended elsewhere -> logout on a dead socket -> logout while a tab-return re-login waits on a dead socket -> a tab return
// that reconnects -> a card game's table list and quick play (V1) -> two tabs of one browser (a ledger change pushed to
// both, V15; one logs out: the other is kicked; one takes over the other's new login;
// one re-logs an ended login in while the other holds a newer one) -> a logged-out tab that stays quiet -> a sign-in and
// a page load whose socket closes before the login is answered -> an empty 502 on getTime -> a locked account at page
// load -> two devices (docs/THIET-KE-P4.md §7: V3 a sign-in elsewhere kicks; V6 a device back online is told why, on the lobby and on a
// card game's table list; V7 a kick survives a bus outage; V5 an administrator's lock reaches the socket within one sweep). The client is driven through its own components (cc.js.getClassByName on the registered class
// names), never by screen coordinates: buttons get the 'click' event their listeners wait for. Every verdict comes from
// what the client itself shows or holds (lobby labels, popups, toast text, localStorage) and from the network (REST
// replies, WebSocket frames). Contract: docs/HOP-DONG-DANG-NHAP.md. How to run, what it proves, where the artifacts
// land: docs/VAN-HANH.md.
//
// Environment:
//   BASE_URL            page to open (default https://varder4.online/)
//   CODEC               msgpack (default: the client's default) | json (?useWSJson=true&useCardGameWSJson=true)
//   MUTATION            none (default) | one of MUTATIONS below — self-test: each MUST fail at the check it targets
//   E2E_ARTIFACTS_DIR   where to write the artifacts (default ./e2e-artifacts/<UTC stamp>)
// The run creates one player (username printed and in summary.json) with the sign-up grant, and LOCKS it at the end (V5).
// V5, V7 and V15 ask e2e/run.sh for what only the host can do — the database, the worker — through files in the artifacts
// directory (hostHook): run it through run.sh.
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { chromium } from 'playwright';
import fs from 'node:fs/promises';
import path from 'node:path';
import crypto from 'node:crypto';

const DEFAULT_BASE_URL = 'https://varder4.online/';
const SIGNUP_GRANT = '10000000';                  // Identity__SignupGrant in deploy/compose.yml
const BOOT_TIMEOUT_MS = 90_000;                   // until the lobby can open its popups
const STEP_TIMEOUT_MS = 20_000;                   // a popup to appear, a login to land
const TAP_HEARD_MS = 5_000;                       // a real tap's click to reach the button: a few frames
const MESSAGE_WITHIN_MS = 2_000;                  // a wrong password must be TOLD this fast (not a silent 10 s wait)
const RECONNECT_TIMEOUT_MS = 30_000;              // an unanswered ping is noticed after 5 s, then the client reconnects
// Reloading the lobby scene from a game's table list on staging's CPU renderer (SwiftShader), on top of a reconnect: step
// 17b only. Measured 2026-10-13: ~23 s for the whole wait in a run that passed, just over 30 s in two that failed with their
// final state right.
const LOBBY_RELOAD_MS = 30_000;
const PENDING_WITHIN_MS = 4_000;                 // the tab-return re-login, well before the 5 s ping timeout reconnects
const SECOND_RETURN_AFTER_MS = 2_500;             // a second tab return while the first re-login still waits
const QUIET_FOR_MS = 12_000;                      // two reconnect periods of 5 s: a logged-out tab must open nothing
const INTERRUPTED_WITHIN_MS = 5_000;              // the intro fades out (0.4 s) once the login is given up
const STILL_AFTER_MS = 1_000;                     // past start()'s delayed opening of the minigames (0.4 s after the load)
const WRONG_CREDENTIALS = 'Tên đăng nhập hoặc mật khẩu không đúng.';   // IdentityMessages.WrongCredentials
const LOGOUT_QUESTION = 'Bạn có chắc chắn muốn đăng xuất?';              // ProfilesPopup.ts:331
const STORED_PASSWORD_KEY = 'TE9HR0VEX1BBU1NXT1JE';                      // GameConfigManager.LOGGED_PASSWORD
const SESSION_ENDED = 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.';   // IdentityMessages.SessionEnded
const LOCKED = 'Tài khoản của bạn đã bị khoá. Vui lòng liên hệ CSKH.';         // IdentityMessages.Locked
// An event listener that throws is caught by the engine and only logged (cc input.ts): "no uncaught page error" cannot
// see it, and it leaves the touch dispatcher half-way (review round 2: a logout that threw killed buttons for good). Only
// REAL input goes that way — node.emit('click') does not: step 3 taps its OK for real (review P4.6 round 6: the check
// could never fail, no press of the harness reached the input path).
const SWALLOWED_LISTENER_ERROR = 'Error occurs in an event listener';
// game.off(show or hide) with no callback removes EVERY listener of the event (CallbacksInvoker.removeAll) — the reconnect
// handlers' tab return with them, for the life of the page. Done by the lobby (round 1), the card-game and XocDia rooms
// (round 2) and Sportbook through an alias (round 3); each was found by reading, not by a run. Watched on every page of
// every run, whatever scene does it, and checked at the end (review P4.6 round 3) — reported through a binding, never the
// console: the client's console policy (app_core/plugins/chinh-sach-console.js) empties console.warn and console.error
// before any game script runs, and no report ever reached the harness (review P4.6 round 5).
// The page's console, let through by the client's own switch (localStorage.debug = '1'), sings this once the game's
// scripts run: a console the policy silenced again goes blind no more without a failed check (review P4.6 round 5).
const CONSOLE_CANARY = 'e2e: the page console reaches the harness';
const LOGIN_ERROR = 'Có lỗi xảy ra trong quá trình đăng nhập' + String.fromCharCode(10) + 'Vui lòng thử lại';   // LoginPopup.ts:347
// Request type of a LogOut (Define.ts:1147-1153).
const LOG_OUT = 2;
// P4.2 (docs/THIET-KE-P4.md §4.5, §7).
const KICK_WITHIN_MS = 1_000;                     // V3/V4: an ended login reaches its other sockets this fast (the bus)
const SWEEP_WITHIN_MS = 31_000;                   // V5: one sweep (30 s) and its own time — a lock tells no event
const RESYNC_WITHIN_MS = 2_000;                   // V7: from the bus listener's return
const REOPENINGS_OVER_MS = 30_000;                // V6: lobby sockets counted over this long once the device is back
const BUS_OUTAGE_SECONDS = 3;                     // V7: how long the host hook keeps killing the bus listener
const OTHER_DEVICE = 'Bạn đã đăng nhập trên thiết bị khác!';                // GamePlayManager.ts, LogOut reason 4 (C1)
const REMOVED = 'Bạn bị mời ra khỏi hệ thống!';                             // GamePlayManager.ts, LogOut reasons 1 and 2 (C1)
const LOGGED_IN_ELSEWHERE = 'Tài khoản đã đăng nhập trên thiết bị khác.';    // IdentityMessages.LoggedInElsewhere (D3-a)
const SIGNED_OUT = 'Bạn đã đăng xuất. Vui lòng đăng nhập lại.';            // IdentityMessages.SignedOut (D3-b)
const ACCOUNT_LOCKED = 'Tài khoản đã bị khoá.';                            // IdentityMessages.AccountLocked (D3-d)
// P4.3 (docs/THIET-KE-P4.md §5.1, client patch #3).
const QUICK_RECONNECT_FROM_MS = 500;              // a socket that dropped is reconnected after the client's pause…
const QUICK_RECONNECT_WITHIN_MS = 3_500;          // …of at most 2.5 s, then its opening and its LogIn answered
const RECONNECT_TIMERS_SPENT_MS = 3_000;          // past every pause: a second reconnect would have opened by then
const OUTAGE_MS = 12_000;                         // openings refused this long (a gamehost down)…
const OUTAGE_MAX_LOBBY_OPENINGS = 3;              // …lobby openings meanwhile: the quick one, then the ping loop's (10 s)
const OUTAGE_MAX_MINIGAME_OPENINGS = 4;           // …minigame ones: its own two, and one per lobby attempt (MiniSocketLogin)
const PING_LOOP_BACK_WITHIN_MS = 15_000;          // its next reconnect once openings are served again
// P4.4 (docs/THIET-KE-P4.md §4.6, §7).
// V15 with Tài Xỉu running (from P5): the client's Tài Xỉu asks cmd 310 itself at every new round (TaiXiuGameView.ts:446, on
// its 1002) and when a result shows (TaiXiuGameView.ts:561, some 6 s after the 1003) — its window open or not. The push is
// measured inside a round's betting time, where a player who does not bet has nothing to ask: this long after the 1002 at
// the earliest and at the latest (of 50 s of bets; both transfers take a few seconds).
const QUIET_AFTER_NEW_ROUND_MS = [3_000, 35_000];
const NEW_ROUND_WITHIN_MS = 90_000;               // a round is 65 s: the next 1002 comes within this
const PUSH_WITHIN_MS = 1_000;                     // V15: a ledger change on every tab of the player, from its posting
const GOLD_IN_SAFE = '9999999';                   // V15: the sign-up grant with 1 coin moved to the safe
const TABLE_LIST_QUIET_MS = 12_000;               // V1: past two of the client's 5 s polls of an unanswered table list
// Define.ts GameID.POKER: a card game that opens on its table list in the LINE layout, whose bar holds the quick play
// button (scene_tableView: tableList/root/listLine/dock_btn_vaoban/btn_choingay = btn_choinhanh -> onPlayNow -> cmd 307).
// The CELL layout (Tiến Lên, Sâm, Binh, Phỏm) has none: its btn_vaoban opens the join-by-number popup.
const POKER = 6;
const NO_TABLE_YET = 'Chưa có bàn chơi cho game này.';                     // ZoneCommands.NoTableYetMessage (D3-f)
// P4.6 review round 1 (client patch #4).
const SLOW_LOGIN_CLOSE_AFTER_PONG_MS = 4_000;     // D4: the drop comes this long after a pong: a ping loop still counting
                                                  // from that pong reconnects 6 s after the drop…
const SLOW_LOGIN_WINDOW_MS = 9_500;               // …one restarted by the quick attempt (0.5-2.5 s) 10 s after that attempt
const HIDDEN_FOR_MS = 4_000;                      // D2: past every quick reconnect's pause: a hidden tab opens nothing meanwhile

// Each mutation breaks one thing the way a broken server or an earlier client did; the self-test (e2e/run.sh) proves
// the check it targets fails. The ones mapped to a step act only from that step on (sessionStorage __e2eArm, set by
// arm()): active from boot they would break an earlier step first.
const MUTATIONS = {
  'none': null,
  'silent-login': null,
  'bad-signature': null,
  'drop-binary': null,
  'wait-for-logout-reply': null,
  'keep-stale-logoutcb': null,
  'keep-logoutcb-on-close': null,
  'double-relogin': null,
  'logout-throws': 'tab-return-401',
  'no-reconnect': 'reconnect',
  'stale-ws-token': 'two-tabs',
  'logged-out-tab-reconnects': 'quiet-tab',
  'ignore-lost-socket': 'interrupted-sign-in',
  'interrupted-load-left': 'interrupted-load',
  'locked-load-left': 'locked-load',
  'popup-refade-lost': 'empty-502',
  'kick-reason-4': 'live-tabs',
  'kicked-tab-keeps-sockets': 'live-tabs',
  'shared-flag-overwritten': 'ping-relogin',
  'refused-login-stays': 'offline-device',
  'refused-reopening': 'offline-device',
  'no-quick-reconnect': 'quick-reconnect',
  'reconnect-storm': 'outage',
  'quick-reconnect-unguarded': 'tab-return-drop',
  'double-init-orphan': 'double-init',
  'drop-table-list': 'table-list',
  'drop-pushed-310': 'ledger-push',
  // P4.6 review round 1 (client patch #4).
  'lobby-removes-every-show-listener': 'show-after-table-list',
  'off-lobby-no-quick-reconnect': 'table-list-drop',
  'refused-login-stays-off-lobby': 'table-list-offline',
  'no-minigame-quick-reconnect': 'minigame-drop',
  'minigame-reconnect-storm': 'outage',
  'ping-loop-counts-from-pong': 'slow-quick-reconnect',
  'hidden-tab-reconnects': 'hidden-drop',
  // P4.6 review round 4.
  'kick-unheard': 'bus-outage',
  'sweep-via-targetoff': 'admin-lock',
  'sweep-via-removeall': 'admin-lock',
  // P4.6 review round 5: the channels of the last checks blinded, from boot.
  'console-silenced': null,
  'sweep-watch-unwired': null,
  // P4.6 review round 6: what the engine catches and only logs — a touch listener (at step 3's real tap) and a component's
  // update (from boot).
  'touch-listener-throws': 'real-tap',
  'update-throws': null,
  // P4.6 review rounds 8-9: the OK's click listener throws at step 3's real tap before it does anything — the logout steps
  // after the tap must name it, not the tap step.
  'click-listener-throws': 'real-tap',
};

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, Math.max(0, ms)));
const utcStamp = (d) => d.toISOString().replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z');
const firstLine = (e) => String(e?.message ?? e).split('\n')[0];

function readConfig() {
  const baseUrl = process.env.BASE_URL || DEFAULT_BASE_URL;
  const codec = process.env.CODEC || 'msgpack';
  const mutation = process.env.MUTATION || 'none';
  let url;
  try {
    url = new URL(baseUrl);
  } catch {
    return { error: `BASE_URL is not a URL: ${baseUrl}` };
  }
  if (url.username || url.password) return { error: 'BASE_URL must not carry credentials' };
  if (!['msgpack', 'json'].includes(codec)) return { error: `CODEC must be msgpack or json, not ${codec}` };
  // Staging (deploy/scripts/stage.sh): Chromium trusts the staging CA's keys and nothing else; verification stays on.
  const trustSpki = process.env.E2E_TRUST_SPKI || '';
  if (trustSpki && !/^[A-Za-z0-9+/]{43}=(,[A-Za-z0-9+/]{43}=)*$/.test(trustSpki)) {
    return { error: 'E2E_TRUST_SPKI must be base64 SHA-256 public key hashes, comma-separated' };
  }
  if (!Object.hasOwn(MUTATIONS, mutation)) return { error: `MUTATION must be one of ${Object.keys(MUTATIONS).join(', ')}, not ${mutation}` };
  const page = new URL(url);
  if (codec === 'json') {
    page.searchParams.set('useWSJson', 'true');
    page.searchParams.set('useCardGameWSJson', 'true');
  }
  const suffix = `${Date.now()}`.slice(-9);
  return {
    baseUrl: url.href,
    pageUrl: page.href,
    origin: url.origin,
    codec,
    mutation,
    launchArgs: trustSpki ? [`--ignore-certificate-errors-spki-list=${trustSpki}`] : [],
    lobbySocket: codec === 'json' ? '/ws/cardgame-json' : '/ws/cardgame',
    miniSocket: codec === 'json' ? '/ws/minigame-json' : '/ws/minigame',
    // [a-z0-9] only (IdentityRules): 12 and 13 characters.
    username: `e2e${suffix}`,
    displayName: `e2es${suffix}`,
    password: `Pw${crypto.randomBytes(5).toString('hex')}9`,
    artifactsDir: process.env.E2E_ARTIFACTS_DIR || path.join('e2e-artifacts', utcStamp(new Date())),
  };
}

// --------------------------------------------------------------------------------------------- page-side helpers
// Installed before any page script.
function installMutation(mutation) {
  const armed = () => {
    try {
      return sessionStorage.getItem('__e2eArm') === mutation;
    } catch {
      return false;
    }
  };
  // Classes register when their bundle loads, instances when their scene does: patch once there.
  const when = (ready, patch) => {
    const timer = setInterval(() => {
      const target = ready();
      if (target) {
        clearInterval(timer);
        patch(target);
      }
    }, 50);
  };
  const gamePlayManager = (member) => () => {
    const gpm = window.cc && cc.js.getClassByName('GamePlayManager');
    return gpm && gpm[member] ? gpm : null;
  };
  // The lobby patched on its class's PROTOTYPE, never on an instance: a lobby scene loaded again (a game left — step 9c)
  // is a new instance, and a patch on the first one acts no more — its mutation then survived its own step (staging, P4.4).
  const lobbyClass = () => {
    const lobby = window.cc && cc.js.getClassByName('LobbyViewController');
    return lobby && lobby.prototype ? lobby : null;
  };

  if (mutation === 'silent-login') {
    // A login whose reply never comes: the client must still TELL the player within MESSAGE_WITHIN_MS — it cannot.
    const realFetch = window.fetch.bind(window);
    window.fetch = (input, init) => (typeof init?.body === 'string' && init.body.includes('"command":"login"')
      ? new Promise(() => {})
      : realFetch(input, init));
  }
  if (mutation === 'bad-signature') {
    // Every LogIn frame carries a damaged signature (same length: "sg_" -> "sg-"), as if the server issued bad ones.
    const realSend = WebSocket.prototype.send;
    WebSocket.prototype.send = function send(data) {
      if (typeof data === 'string') return realSend.call(this, data.replace(/"sg_/g, '"sg-'));
      const bytes = new Uint8Array(data instanceof ArrayBuffer ? data : data.buffer.slice(data.byteOffset, data.byteOffset + data.byteLength));
      const copy = new Uint8Array(bytes);
      for (let i = 0; i + 2 < copy.length; i++) if (copy[i] === 0x73 && copy[i + 1] === 0x67 && copy[i + 2] === 0x5f) copy[i + 2] = 0x2d;
      return realSend.call(this, copy);
    };
  }
  // P4.4: frames of one cmd from the server never reach the client's handlers, once armed. The cmd as cmdOf() reads it
  // (repeated here: an init script carries nothing from the harness's scope).
  const dropReceived = (cmd) => {
    const cmdOfMessage = (data) => {
      if (typeof data === 'string') {
        const m = /"cmd":([0-9]+)/.exec(data);
        return m ? Number(m[1]) : null;
      }
      if (!(data instanceof ArrayBuffer)) return null;
      const b = new Uint8Array(data);
      for (let i = 0; i + 4 < b.length; i++) {
        if (b[i] === 0xa3 && b[i + 1] === 0x63 && b[i + 2] === 0x6d && b[i + 3] === 0x64) {
          const t = b[i + 4];
          return t < 0x80 ? t : t === 0xcc ? b[i + 5] : t === 0xcd ? (b[i + 5] << 8) | b[i + 6] : null;
        }
      }
      return null;
    };
    const descriptor = Object.getOwnPropertyDescriptor(WebSocket.prototype, 'onmessage');
    Object.defineProperty(WebSocket.prototype, 'onmessage', {
      configurable: true,
      get() { return descriptor.get.call(this); },
      set(handler) {
        descriptor.set.call(this, handler && ((e) => (armed() && cmdOfMessage(e.data) === cmd ? undefined : handler(e))));
      },
    });
  };
  if (mutation === 'drop-table-list') {
    // P3's server: the table list never answered — the client asks again every 5 s (C13).
    dropReceived(300);
  }
  if (mutation === 'drop-pushed-310') {
    // A server that never pushes balances: a tab shows a ledger change only when it asks.
    dropReceived(310);
  }
  if (mutation === 'drop-binary') {
    // As if the server could not speak MessagePack: binary frames never reach the client's handlers.
    const descriptor = Object.getOwnPropertyDescriptor(WebSocket.prototype, 'onmessage');
    Object.defineProperty(WebSocket.prototype, 'onmessage', {
      configurable: true,
      get() { return descriptor.get.call(this); },
      set(handler) {
        descriptor.set.call(this, handler && ((e) => (e.data instanceof ArrayBuffer || e.data instanceof Blob ? undefined : handler(e))));
      },
    });
  }
  if (mutation === 'wait-for-logout-reply') {
    // Round 1's logout: wait for the socket's [2,true,0] — which a dead socket never brings.
    when(gamePlayManager('logoutLocally'), (gpm) => {
      gpm.logoutLocally = function logoutLocally() {
        // logout() itself calls logoutLocally on a closed socket: no recursion through the mutation.
        if (gpm.__e2eInLogout) return;
        gpm.__e2eInLogout = true;
        try { gpm.logout(false); } finally { gpm.__e2eInLogout = false; }
      };
    });
  }
  if (mutation === 'click-listener-throws') {
    // Once armed, the confirmation's OK callback throws before it does anything — inside the engine's touch listener, which
    // swallows it: no REST logout, so no kick from the server, and the lobby stays logged in. Thrown later, inside
    // logoutLocally — after the REST logout — the server's kick ([2,true,0], §4.5.3) did logoutLocally's work and the target
    // passed on the real stack (review P4.6 round 9; the local stub of round 8 kicked nobody). Wrapped where
    // PopupController.showCommonPopup hands the OK callback over: CommonPopup.setPopup's third argument.
    when(() => {
      const popup = window.cc && cc.js.getClassByName('CommonPopup');
      return popup ? popup.prototype : null;
    }, (prototype) => {
      const real = prototype.setPopup;
      prototype.setPopup = function setPopup(message, title, onOK, onCancel) {
        const ok = typeof onOK === 'function'
          ? function injectedOK() {
            if (armed()) throw new Error('Injected: the OK click listener threw.');
            return onOK.apply(this, arguments);
          }
          : onOK;
        return real.call(this, message, title, ok, onCancel);
      };
    });
  }
  if (mutation === 'logout-throws') {
    // A logged-out path that throws, like round 1's handleMessage(array): from an HTTP callback it is swallowed.
    when(gamePlayManager('logoutLocally'), (gpm) => {
      const real = gpm.logoutLocally;
      gpm.logoutLocally = function logoutLocally() {
        if (armed()) throw new Error('Injected: logoutLocally threw.');
        return real.apply(this, arguments);
      };
    });
  }
  if (mutation === 'keep-stale-logoutcb' || mutation === 'keep-logoutcb-on-close') {
    // keep-stale-logoutcb: logoutLocally — and the close it calls — no longer clears GamePlayManager.logoutCb (round 1).
    // keep-logoutcb-on-close: closing the lobby socket anywhere else no longer clears it (round 4). A callback used up by
    // its LogOut answer (in handleMessage) is cleared as ever.
    when(gamePlayManager('handleMessage'), (gpm) => {
      let inLogoutLocally = 0;
      let inHandleMessage = 0;
      let current = gpm.logoutCb;
      Object.defineProperty(gpm, 'logoutCb', {
        configurable: true,
        get() { return current; },
        set(value) {
          const ignored = value === null && inHandleMessage === 0
            && (mutation === 'keep-stale-logoutcb' ? inLogoutLocally > 0 : inLogoutLocally === 0);
          if (!ignored) current = value;
        },
      });
      const realLogoutLocally = gpm.logoutLocally;
      gpm.logoutLocally = function logoutLocally() {
        inLogoutLocally += 1;
        try { return realLogoutLocally.apply(this, arguments); } finally { inLogoutLocally -= 1; }
      };
      const realHandleMessage = gpm.handleMessage;
      gpm.handleMessage = function handleMessage() {
        inHandleMessage += 1;
        try { return realHandleMessage.apply(this, arguments); } finally { inHandleMessage -= 1; }
      };
    });
  }
  if (mutation === 'double-relogin') {
    // GamePlayManager.login no longer leaves a re-login that waits alone (round 4): every call sends a LogOut of its own.
    when(gamePlayManager('login'), (gpm) => {
      const real = gpm.login;
      gpm.login = function login() {
        gpm.logoutCb = null;
        return real.apply(this, arguments);
      };
    });
  }
  if (mutation === 'stale-ws-token') {
    // reloginCompleted no longer puts the wsToken on the socket URLs (round 4): they keep the login the tab had before.
    when(lobbyClass, (lobby) => {
      const config = cc.js.getClassByName('GameConfigManager');
      const real = lobby.prototype.reloginCompleted;
      lobby.prototype.reloginCompleted = function reloginCompleted() {
        const kept = armed() ? { main: config.MainWSURL, mini: config.MiniWSURL } : null;
        const result = real.apply(this, arguments);
        if (kept) {
          config.MainWSURL = kept.main;
          config.MiniWSURL = kept.mini;
        }
        return result;
      };
    });
  }
  if (mutation === 'logged-out-tab-reconnects') {
    // Round 3's guard gone (GameNetworkReconnectHandler.onShowGame): a tab return on a logged-out page pings a socket
    // that is not there, and 5 s later reconnects whenever another tab's login has stored "true".
    when(() => {
      const handler = window.cc && cc.js.getClassByName('GameNetworkReconnectHandler');
      return handler && handler.instance ? handler : null;
    }, (handler) => {
      cc.game.on(cc.Game.EVENT_SHOW, () => {
        const instance = handler.instance;
        if (armed() && instance) instance.checkConnection(instance.pingID + 1, 0);
      });
    });
  }
  if (mutation === 'popup-refade-lost') {
    // PopupController.showCommonPopup no longer finishes a fade-out before showing (round 6): show() during it is ignored.
    when(() => {
      const popup = window.cc && cc.js.getClassByName('CommonPopup');
      return popup ? popup.prototype : null;
    }, (prototype) => {
      const real = prototype.hideImmediately;
      prototype.hideImmediately = function hideImmediately() {
        return armed() ? undefined : real.apply(this, arguments);
      };
    });
  }
  if (mutation === 'interrupted-load-left' || mutation === 'locked-load-left') {
    // A login that ends without [1,true] leaves the intro, the minigames and the jackpot up (round 4).
    when(lobbyClass, (lobby) => {
      const real = lobby.prototype.clearUnfinishedLogin;
      lobby.prototype.clearUnfinishedLogin = function clearUnfinishedLogin() {
        return armed() ? undefined : real.apply(this, arguments);
      };
    });
  }
  // Client patch #3 §5.1, in its reconnect handlers (socketDropped), changed one way per mutation.
  const onSocketDropped = (change) => {
    for (const name of ['GameNetworkReconnectHandler', 'MiniGameGameNetworkReconnectHandler']) {
      when(() => {
        const cls = window.cc && cc.js.getClassByName(name);
        return cls && cls.prototype.socketDropped ? cls : null;
      }, (cls) => {
        const real = cls.prototype.socketDropped;
        cls.prototype.socketDropped = function socketDropped() {
          return armed() ? change.call(this, real, name, arguments) : real.apply(this, arguments);
        };
      });
    }
  };
  if (mutation === 'no-quick-reconnect') {
    // Gone: a socket that drops waits for its ping loop (up to 10 s, its frames lost meanwhile).
    onSocketDropped(() => undefined);
  }
  if (mutation === 'reconnect-storm') {
    // Not once per login answered: every drop — a refused opening too — reconnects again, 0.5-2.5 s later.
    onSocketDropped(function storm(real, name, args) {
      this.reconnectOnDrop = true;
      return real.apply(this, args);
    });
  }
  if (mutation === 'quick-reconnect-unguarded') {
    // The lobby's timer no longer checks that its socket is still the one that dropped: it closes whatever socket the
    // lobby has by then (GamePlayManager.forceCardGameSocketReconnect: close, then init) and opens another.
    onSocketDropped(function unguarded(real, name, args) {
      if (name !== 'GameNetworkReconnectHandler' || !this.reconnectOnDrop) return real.apply(this, args);
      this.reconnectOnDrop = false;
      setTimeout(() => cc.js.getClassByName('GamePlayManager').forceCardGameSocketReconnect(false), 500 + Math.random() * 2000);
      return undefined;
    });
  }
  if (mutation === 'no-minigame-quick-reconnect') {
    // Gone in the minigame's handler alone: a minigame socket that drops waits for its ping loop (up to 10 s).
    onSocketDropped(function minigameWaits(real, name, args) {
      return name === 'MiniGameGameNetworkReconnectHandler' ? undefined : real.apply(this, args);
    });
  }
  if (mutation === 'minigame-reconnect-storm') {
    // In the minigame's handler alone: every drop — a refused opening too — reconnects again, 0.5-2.5 s later.
    onSocketDropped(function minigameStorm(real, name, args) {
      if (name === 'MiniGameGameNetworkReconnectHandler') this.reconnectOnDrop = true;
      return real.apply(this, args);
    });
  }
  if (mutation === 'ping-loop-counts-from-pong') {
    // Client patch #4's restart gone: the quick reconnect leaves the ping loop counting from the last pong — which closes
    // the attempt in the middle of its LogIn and opens another. The timer socketDropped sets runs with the restart skipped.
    onSocketDropped(function fromPong(real, name, args) {
      const handler = this;
      const realSetTimeout = window.setTimeout;
      window.setTimeout = function once(callback, ms) {
        window.setTimeout = realSetTimeout;
        return realSetTimeout(() => {
          handler.checkConnection = function restartSkipped() {};
          try { callback(); } finally { delete handler.checkConnection; }
        }, ms);
      };
      try { return real.apply(this, args); } finally { window.setTimeout = realSetTimeout; }
    });
  }
  if (mutation === 'hidden-tab-reconnects') {
    // Client patch #4 gone: a socket that drops while the page is hidden (the engine paused) is reconnected all the same.
    when(() => (window.cc && cc.game && cc.game.isPaused ? cc.game : null), (game) => {
      const real = game.isPaused;
      game.isPaused = function isPaused() { return armed() ? false : real.apply(this, arguments); };
    });
  }
  if (mutation === 'off-lobby-no-quick-reconnect') {
    // Client patch #4 gone: a dropped lobby socket is reconnected at once only while the lobby view says it is logged in —
    // on the table list, where there is none, it waits for the ping loop (up to 10 s).
    when(gamePlayManager('lobbySocketLost'), (gpm) => {
      const real = gpm.lobbySocketLost;
      gpm.lobbySocketLost = function lobbySocketLost() {
        const lobby = cc.js.getClassByName('LobbyViewController').instance;
        if (armed() && !gpm.loginInFlight && !(lobby && lobby.isLoggedIn())) return undefined;
        return real.apply(this, arguments);
      };
    });
  }
  if (mutation === 'lobby-removes-every-show-listener') {
    // Client patch #4 gone: leaving the lobby scene removes every show/hide listener of the page (off() without a callback)
    // — the reconnect handlers' tab return with them. Where the real defect removed them: inside
    // director.runSceneImmediate, once the lobby is destroyed (its onDestroy ran in _deferredDestroy) and before the next
    // scene launches — EVENT_BEFORE_SCENE_LAUNCH. Not in a patched onDestroy (EventManager captures each component's
    // onDestroy when it registers, which a patch made later never reaches), nor at EVENT_BEFORE_SCENE_LOADING: only
    // director.loadScene emits that, and the client changes scenes through bundle.loadScene + runSceneImmediate (review
    // P4.6 round 2: the mutation never fired). Whether the scene left held the lobby is sampled every frame: the lobby view
    // is instantiated in ReloadLobbyCmp.start(), after its scene's launch, and nulls its instance in its onDestroy, before
    // this event — read at EVENT_AFTER_SCENE_LAUNCH it was never up, and the mutation still never fired (review P4.6
    // round 3).
    when(() => (window.cc && cc.director && cc.Director ? cc.director : null), (director) => {
      let leavingLobby = false;
      director.on(cc.Director.EVENT_AFTER_UPDATE, () => {
        const lobby = cc.js.getClassByName('LobbyViewController');
        leavingLobby = Boolean(lobby && lobby.instance);
      });
      director.on(cc.Director.EVENT_BEFORE_SCENE_LAUNCH, () => {
        if (armed() && leavingLobby) {
          cc.game.off(cc.Game.EVENT_SHOW);
          cc.game.off(cc.Game.EVENT_HIDE);
        }
      });
    });
  }
  if (mutation === 'console-silenced') {
    // The client's console policy in force again (its switch taken back): console.warn and console.error emptied before
    // the game's scripts run — as they were in every run before review P4.6 round 5.
    try {
      localStorage.removeItem('debug');
    } catch {
      // Storage blocked: the policy applies anyway.
    }
  }
  if (mutation === 'touch-listener-throws') {
    // Once armed, a button's TOUCH_END listener throws after the button did its work: what the engine catches and only logs
    // (input.ts), leaving its touch dispatcher half-way. Patched on Button's prototype before any button registers it
    // (button.ts registers this._onTouchEnded at onEnable); only a real tap reaches it — the harness's one, at step 3.
    when(() => (window.cc && cc.Button && cc.Button.prototype._onTouchEnded ? cc.Button : null), (button) => {
      const real = button.prototype._onTouchEnded;
      button.prototype._onTouchEnded = function _onTouchEnded() {
        const result = real.apply(this, arguments);
        if (armed()) throw new Error('Injected: a touch listener threw');
        return result;
      };
    });
  }
  if (mutation === 'update-throws') {
    // The lobby's update throws once, from boot: what the engine catches and only logs through legacyCC._throw
    // (component-scheduler.ts) — no page error, no listener error.
    when(lobbyClass, (lobby) => {
      const real = lobby.prototype.update;
      let thrown = false;
      lobby.prototype.update = function update() {
        if (!thrown) {
          thrown = true;
          throw new Error('Injected: LobbyViewController.update threw');
        }
        return real ? real.apply(this, arguments) : undefined;
      };
    });
  }
  if (mutation === 'kick-unheard') {
    // A kick the page never hears: the server's LogOut frames ([2,true,reason]) never reach its handlers, once armed. The
    // frame went out, so the step that reads the frames passes; only the page's own state can tell (review P4.6 round 4:
    // step 18 waited for it and returned silently, and the run passed without its last step).
    const isLogOut = (data) => (typeof data === 'string'
      ? data.startsWith('[2,')
      : data instanceof ArrayBuffer && data.byteLength > 1 && new Uint8Array(data)[0] === 0x93 && new Uint8Array(data)[1] === 0x02);
    const descriptor = Object.getOwnPropertyDescriptor(WebSocket.prototype, 'onmessage');
    Object.defineProperty(WebSocket.prototype, 'onmessage', {
      configurable: true,
      get() { return descriptor.get.call(this); },
      set(handler) {
        descriptor.set.call(this, handler && ((e) => (armed() && isLogOut(e.data) ? undefined : handler(e))));
      },
    });
  }
  if (mutation === 'sweep-via-targetoff' || mutation === 'sweep-via-removeall') {
    // Code that drops every show/hide listener of the page by targetOff(type) or removeAll(type), not off(type): the sweep
    // watch must see every way there is (review P4.6 round 4: it watched off alone). Once armed — late, so that no step
    // before the last checks needs the listeners it drops.
    const timer = setInterval(() => {
      if (!armed() || !(window.cc && cc.game && cc.Game)) return;
      clearInterval(timer);
      if (mutation === 'sweep-via-targetoff') cc.game.targetOff(cc.Game.EVENT_SHOW);
      else cc.game.removeAll(cc.Game.EVENT_HIDE);
    }, 50);
  }
  if (mutation === 'shared-flag-overwritten') {
    // Client patch #2 §5.3 gone: a login of this tab that ended writes IS_LAST_LOGIN_SUCCEED "false" over the newer login
    // another tab stored.
    when(() => {
      const config = window.cc && cc.js.getClassByName('GameConfigManager');
      return config && config.ownsStoredLogin ? config : null;
    }, (config) => {
      const real = config.ownsStoredLogin;
      config.ownsStoredLogin = function ownsStoredLogin() {
        return armed() ? true : real.apply(this, arguments);
      };
    });
  }
  if (mutation === 'refused-login-stays' || mutation === 'refused-login-stays-off-lobby') {
    // Client patch #2 §5.2 gone: a LogIn refused on a lobby that looked logged in leaves it looking so (C7).
    // refused-login-stays-off-lobby: client patch #4 gone — only where no lobby view is loaded (the table list, a game),
    // as when the lobby view decided.
    when(gamePlayManager('logoutLocally'), (gpm) => {
      let refusals = 0;
      const realHandleMessage = gpm.handleMessage;
      gpm.handleMessage = function handleMessage(text) {
        let frame = null;
        try { frame = JSON.parse(text); } catch { frame = null; }
        const offLobby = mutation === 'refused-login-stays' || !cc.js.getClassByName('LobbyViewController').instance;
        const refusal = armed() && offLobby && Array.isArray(frame) && frame[0] === 1 && frame[1] === false;
        if (refusal) refusals += 1;
        try { return realHandleMessage.apply(this, arguments); } finally { if (refusal) refusals -= 1; }
      };
      const realLogoutLocally = gpm.logoutLocally;
      gpm.logoutLocally = function logoutLocally() {
        return refusals > 0 ? undefined : realLogoutLocally.apply(this, arguments);
      };
    });
  }
}

// A socket that went dead (a tab asleep behind NAT): nothing gets through either way — what the client sends on it is
// lost, and so is what the server sends (P4.2: a kick; P3's harness let received frames through, and no step had any).
// Per SOCKET, not per path: a socket the client opens later (its reconnect) is alive. Inert until the harness calls
// window.__e2eKillSockets(path, label), which kills the sockets of that path open at that moment — or until
// sessionStorage __e2eDeadOnOpen lists a path: sockets opened on it then are dead from the start (a gamehost that never
// answers the LogIn). Also what the socket mutations change.
function installDeadSocketSwitch(mutation) {
  const armed = () => {
    try {
      return sessionStorage.getItem('__e2eArm') === mutation;
    } catch {
      return false;
    }
  };
  const deadOnOpen = () => {
    try {
      return JSON.parse(sessionStorage.getItem('__e2eDeadOnOpen') || '[]');
    } catch {
      return [];
    }
  };
  // sessionStorage __e2eRefuseOpen lists paths whose openings are refused (an unserved path: 404), as while a gamehost is
  // down. Not a mutation: the outage of step 20.
  const refuseOnOpen = () => {
    try {
      return JSON.parse(sessionStorage.getItem('__e2eRefuseOpen') || '[]');
    } catch {
      return [];
    }
  };
  const pathOf = (url) => new URL(String(url), location.href).pathname;
  // The request type of a frame sent on a dead socket: [type, …] as JSON text, or a MessagePack array (a fixarray
  // header, then the type as a positive fixint).
  const typeOf = (data) => {
    if (typeof data === 'string') {
      try { return JSON.parse(data)[0]; } catch { return null; }
    }
    const bytes = data instanceof ArrayBuffer ? new Uint8Array(data) : new Uint8Array(data.buffer, data.byteOffset, data.byteLength);
    return (bytes[0] & 0xf0) === 0x90 && bytes[1] < 0x80 ? bytes[1] : null;
  };
  // [1,true…] received: the socket logged in — JSON text, or MessagePack (a fixarray, 0x01, true 0xc3).
  const isLoginAccepted = (data) => {
    if (typeof data === 'string') return /^\[1,true[,\]]/.test(data);
    if (!(data instanceof ArrayBuffer)) return false;
    const b = new Uint8Array(data);
    return b.length >= 3 && (b[0] & 0xf0) === 0x90 && b[1] === 0x01 && b[2] === 0xc3;
  };
  // kick-reason-4: the server's [2,true,0] read as [2,true,4] — JSON text, or MessagePack 93 02 c3 00.
  const asReason4 = (data) => {
    if (typeof data === 'string') return data === '[2,true,0]' ? '[2,true,4]' : null;
    if (!(data instanceof ArrayBuffer)) return null;
    const b = new Uint8Array(data);
    if (b.length !== 4 || b[0] !== 0x93 || b[1] !== 0x02 || b[2] !== 0xc3 || b[3] !== 0x00) return null;
    const copy = new Uint8Array(b);
    copy[3] = 0x04;
    return copy.buffer;
  };
  const sockets = [];
  const RealWebSocket = window.WebSocket;
  // LogOut frames from the server being handled now (kicked-tab-keeps-sockets).
  let inLogOut = 0;
  const realClose = RealWebSocket.prototype.close;
  RealWebSocket.prototype.close = function close() {
    // kicked-tab-keeps-sockets: the sockets a LogOut from the server closes stay open (client patch #2 gone).
    if (mutation === 'kicked-tab-keeps-sockets' && armed() && inLogOut > 0) return undefined;
    return realClose.apply(this, arguments);
  };
  const onmessage = Object.getOwnPropertyDescriptor(RealWebSocket.prototype, 'onmessage');
  function TrackedWebSocket(url, protocols) {
    const lobby = pathOf(url).startsWith('/ws/cardgame');
    // no-reconnect, refused-reopening: every lobby socket opened from that step on is refused (an unserved path: 404).
    const refused = ((mutation === 'no-reconnect' || mutation === 'refused-reopening') && armed() && lobby) || refuseOnOpen().includes(pathOf(url));
    const target = refused ? String(url).replace(pathOf(url), '/ws/e2e-refused') : url;
    const socket = protocols === undefined ? new RealWebSocket(target) : new RealWebSocket(target, protocols);
    socket.__e2eDropped = [];
    socket.__e2eDead = deadOnOpen().includes(pathOf(url));
    // The path the client asked for, whatever a mutation made of it.
    socket.__e2eAsked = pathOf(url);
    socket.__e2eCreatedAt = Date.now();
    if (mutation === 'ignore-lost-socket' && armed() && lobby) {
      // The client's close handler never runs: a lobby socket lost before its login is answered goes unnoticed.
      Object.defineProperty(socket, 'onclose', { configurable: true, get() { return null; }, set() {} });
    }
    // The client assigns onmessage (GameNetworkHandler.ts, MiniGameNetworkHandler.ts): its handler gets nothing while the
    // socket is dead.
    let handler = null;
    Object.defineProperty(socket, 'onmessage', {
      configurable: true,
      get() { return handler; },
      set(value) {
        handler = value;
        onmessage.set.call(socket, value && function deliver(e) {
          if (socket.__e2eDead) return undefined;
          let event = e;
          const swapped = mutation === 'kick-reason-4' && armed() && lobby ? asReason4(e.data) : null;
          if (swapped !== null) event = new MessageEvent('message', { data: swapped });
          if (isLoginAccepted(event.data)) {
            socket.__e2eLoggedIn = true;
            if (!socket.__e2eLoggedInAt) socket.__e2eLoggedInAt = Date.now();
          }
          const logOut = lobby && typeOf(event.data) === 2;
          if (logOut) inLogOut += 1;
          try {
            return value.call(socket, event);
          } finally {
            if (logOut) inLogOut -= 1;
          }
        });
      },
    });
    sockets.push(socket);
    return socket;
  }
  TrackedWebSocket.prototype = RealWebSocket.prototype;
  for (const name of ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED']) TrackedWebSocket[name] = RealWebSocket[name];
  if (mutation === 'double-init-orphan') {
    // Client patch #3 gone: init() no longer tells a socket still connecting (WebSocket.CONNECTING, read by it alone among
    // the client's handlers on this page) and replaces it — the orphan of the double init.
    Object.defineProperty(TrackedWebSocket, 'CONNECTING', { get() { return armed() ? -1 : RealWebSocket.CONNECTING; } });
  }
  window.WebSocket = TrackedWebSocket;
  const realSend = RealWebSocket.prototype.send;
  RealWebSocket.prototype.send = function send(data) {
    if (this.__e2eDead) {
      this.__e2eDropped.push(typeOf(data));
      return undefined;
    }
    return realSend.call(this, data);
  };
  const open = (socket) => socket.readyState === RealWebSocket.OPEN;
  window.__e2eKillSockets = (socketPath, label) => {
    let killed = 0;
    for (const socket of sockets) {
      if (pathOf(socket.url) === socketPath && open(socket) && !socket.__e2eDead) {
        socket.__e2eDead = true;
        socket.__e2eLabel = label;
        killed += 1;
      }
    }
    return killed;
  };
  // Request types the sockets killed under this label were asked to send after their death.
  window.__e2eDroppedTypes = (label) => sockets.filter((s) => s.__e2eLabel === label).flatMap((s) => s.__e2eDropped);
  window.__e2eOpenDead = (socketPath) => sockets.filter((s) => pathOf(s.url) === socketPath && open(s) && s.__e2eDead).length;
  // Sockets of a path not closed or closing, and the ?token= of each. A logged-out page holds none that logged in (client
  // patch #2); an orphan of the client's double init — a socket init() replaced while still connecting, which never logged
  // in and which the server closed at 60 s (fixed by client patch #3, step 21) — was never one it held.
  const live = (s) => s.readyState === RealWebSocket.OPEN || s.readyState === RealWebSocket.CONNECTING;
  window.__e2eLiveSockets = (socketPath) => sockets.filter((s) => pathOf(s.url) === socketPath && live(s) && s.__e2eLoggedIn).length;
  window.__e2eLiveDetail = (socketPath) => sockets.filter((s) => pathOf(s.url) === socketPath && live(s))
    .map((s) => ({ path: socketPath, loggedIn: Boolean(s.__e2eLoggedIn), dead: Boolean(s.__e2eDead), ageMs: Date.now() - s.__e2eCreatedAt }));
  window.__e2eLiveTokens = (socketPath) => sockets.filter((s) => pathOf(s.url) === socketPath && live(s))
    .map((s) => new URL(s.url).searchParams.get('token'));
  // Sockets the client asked to open on a path so far, refused ones included.
  window.__e2eOpenedOn = (socketPath) => sockets.filter((s) => s.__e2eAsked === socketPath).length;
  // The sockets of a path the client opened at or after sinceMs (page clock): when, and when their first [1,true] came.
  window.__e2eSocketsSince = (socketPath, sinceMs) => sockets.filter((s) => s.__e2eAsked === socketPath && s.__e2eCreatedAt >= sinceMs)
    .map((s) => ({ openedMs: s.__e2eCreatedAt - sinceMs, loggedInMs: s.__e2eLoggedInAt ? s.__e2eLoggedInAt - sinceMs : null, state: s.readyState }));
  // Sockets of a path not CLOSED yet: one CLOSING has not run its close event (its onclose) — __e2eLiveDetail counts it gone.
  window.__e2eUnclosed = (socketPath) => sockets.filter((s) => pathOf(s.url) === socketPath && s.readyState !== RealWebSocket.CLOSED).length;
  // The reconnect handlers' tab returns (onShowGame -> checkConnection(id, 0): delay 0 is its own), counted per handler.
  // Leaving the lobby scene once used to silence them for good (client patch #4, D6).
  window.__e2eTabReturnsHeard = { GameNetworkReconnectHandler: 0, MiniGameGameNetworkReconnectHandler: 0 };
  for (const name of Object.keys(window.__e2eTabReturnsHeard)) {
    const timer = setInterval(() => {
      const cls = window.cc && cc.js.getClassByName(name);
      if (!cls || !cls.prototype.checkConnection) return;
      clearInterval(timer);
      const real = cls.prototype.checkConnection;
      cls.prototype.checkConnection = function checkConnection(id, delay) {
        if (delay === 0) window.__e2eTabReturnsHeard[name] += 1;
        return real.apply(this, arguments);
      };
    }, 50);
  }
  // Closes the open sockets of a path — as a gamehost restart would — and says how many.
  window.__e2eCloseSockets = (socketPath) => {
    let closed = 0;
    for (const socket of sockets) {
      if (pathOf(socket.url) === socketPath && open(socket)) {
        socket.close(4000, 'e2e');
        closed += 1;
      }
    }
    return closed;
  };
}

// Runs in the page: the client's own objects, found by their registered class names.
const PAGE_HELPERS = `
  window.__e2e = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    gpm() { return this.cls('GamePlayManager'); },
    // EXACTLY this class: NoticePopup, EventPopup, RegisterPopup, ProfilesPopup… all extend CommonPopup, so a search by
    // class alone returns the first of them (the first run took a NoticePopup for the logout confirmation).
    components(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      if (!cls || !scene) return [];
      return scene.getComponentsInChildren(cls).filter((c) => cc.js.getClassName(c) === name && c.node && c.node.activeInHierarchy);
    },
    component(name) { return this.components(name)[0] || null; },
    // A CommonPopup SHOWING this message. The component sits on the prefab's root, which stays active, and hide() keeps
    // the label: only black_screen tells a popup that is up (IsOpening) from one closed earlier (review round 5: every
    // dismissed confirmation still matched, so "confirmation closed" could never hold and stale labels passed checks).
    confirmation(message) {
      return this.components('CommonPopup').find((c) => c.IsOpening() && c.lbl_message && c.lbl_message.string === message) || null;
    },
    // A point of the screen a real tap on this node lands on, in page pixels: the centre of the points of a coarse scan that
    // the node's own hit test takes (its camera, the canvas' scale and position). Null when none does.
    screenPoint(node) {
      const ui = node && node.activeInHierarchy && node.getComponent('cc.UITransform');
      const canvas = document.getElementById('GameCanvas');
      if (!ui || !canvas) return null;
      const r = canvas.getBoundingClientRect();
      const dpr = window.devicePixelRatio || 1;
      let hits = 0, sx = 0, sy = 0;
      for (let y = r.top + 2; y < r.bottom; y += 8) {
        for (let x = r.left + 2; x < r.right; x += 8) {
          if (ui.hitTest(new cc.Vec2((x - r.left) * dpr, (r.bottom - y) * dpr))) { hits += 1; sx += x; sy += y; }
        }
      }
      return hits === 0 ? null : { x: sx / hits, y: sy / hits };
    },
    // Only once the popup is open for good (IsOpened: its 0.35 s scale and fade over): a point taken while it still scales
    // up missed the button once the scale moved on (review P4.6 round 7).
    confirmationPoint(message) { const c = this.confirmation(message); return c && c.IsOpened() ? this.screenPoint(c.btn_ok.node) : null; },
    // The OK's own click, noted as the button emits it — the verdict of a real tap: a point inside the button is no proof
    // the press reached it. Noted BEFORE any of the client's node.on('click') listeners runs (the node's emit, wrapped
    // once): heard by a listener of the harness's own, after the client's, one of theirs that threw read as a tap that
    // missed and stopped the run at step 3 — a client defect blamed on the harness (review P4.6 round 8). Not before the
    // button's clickEvents (handlers bound in the prefab): Button runs them before it emits, so one that threw would still
    // read as a missed tap — this OK has none, its work is CommonPopup's node.on('click') (review P4.6 round 10). Button
    // emits click only for a press that started and ended on it.
    hearTap(message) {
      const c = this.confirmation(message);
      if (!c) return false;
      const node = c.btn_ok.node;
      const own = Object.prototype.hasOwnProperty.call(node, 'emit');
      const emit = node.emit;
      window.__e2eTapHeard = false;
      node.emit = function heardEmit(type) {
        if (type === 'click') {
          window.__e2eTapHeard = true;
          if (own) node.emit = emit; else delete node.emit;
        }
        return emit.apply(this, arguments);
      };
      return true;
    },
    lobby() { const c = this.cls('LobbyViewController'); return c ? c.instance : null; },
    popups() { const c = this.cls('PopupController'); return c && c.getInstance ? c.getInstance() : null; },
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
    // LoadingView's black screen: the overlay of a request waiting for its answer. Persistent, whatever the scene.
    overlayShown() { const c = this.cls('LoadingView'); const v = c && c.getInstance && c.getInstance(); return Boolean(v && v.black_screen && v.black_screen.active); },
    mask(v) { return v === null || v === undefined ? v : String(v).slice(0, 3) + '…(' + String(v).length + ')'; },
    shown(name, part) {
      const c = this.cls(name);
      const view = c && c.getInstance && c.getInstance();
      const node = view && (part ? view[part] && view[part].node : view.root);
      return Boolean(node && node.active);
    },
    state() {
      const lobby = this.lobby();
      return {
        lobbyReady: Boolean(lobby && this.popups()),
        loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active),
        loadingShown: this.overlayShown(),
        introUp: this.shown('BEConfigLoaderView'),
        minigamesOpen: this.shown('CCMiniGameRoot', 'mini_game_node_instance'),
        jackpotShown: this.shown('SlotTopJackpotView'),
        signatureInMemory: (() => { const c = this.cls('GameConfigManager'); return Boolean(c && c.signature); })(),
        name: lobby && lobby.lb_name ? lobby.lb_name.string : null,
        gold: lobby && lobby.lb_tien ? lobby.lb_tien.string : null,
        storage: {
          userToken: this.mask(localStorage.getItem('user_token')),
          refreshToken: this.mask(localStorage.getItem('refresh_token')),
          lastLoginSucceeded: localStorage.getItem('IS_LAST_LOGIN_SUCCEED'),
          storedPassword: this.mask(localStorage.getItem('${STORED_PASSWORD_KEY}')),
        },
      };
    },
  };`;

// ------------------------------------------------------------------------------------------------------- recorder
class Recorder {
  constructor(cfg) {
    this.cfg = cfg;
    this.startedAt = Date.now();
    this.idCalls = [];        // every request to /id: command, HTTP status, body status
    this.frames = [];         // every WebSocket frame: page, socket, path, direction, type
    this.sockets = [];        // every WebSocket opened: id, page, path
    this.pageIds = new Map(); // page -> 1, 2, … in the order they opened
    this.foreign = [];        // requests to another origin
    this.httpErrors = [];     // HTTP >= 500 anywhere
    this.pageErrors = [];
    this.injected = new Set(); // requests the harness answered itself
    this.cspEvents = [];
    this.watchReports = [];
    this.console = [];
    this.steps = [];
  }

  now() { return Date.now() - this.startedAt; }

  step(name, ok, detail) {
    this.steps.push({ name, ok, atMs: this.now(), detail: detail ?? null });
    console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail ? ` — ${typeof detail === 'string' ? detail : JSON.stringify(detail)}` : ''}`);
    return ok;
  }
}

async function attach(context, rec) {
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (['http:', 'https:', 'ws:', 'wss:'].includes(url.protocol) && url.origin !== rec.cfg.origin
        && url.origin.replace(/^ws/, 'http') !== rec.cfg.origin) {
      rec.foreign.push({ atMs: rec.now(), url: `${url.origin}${url.pathname}` });
    }
  });
  context.on('response', async (response) => {
    const url = new URL(response.url());
    // An error the harness injected itself (page.route) is not the server's.
    if (response.status() >= 500 && !rec.injected.has(response.request())) rec.httpErrors.push({ atMs: rec.now(), url: url.pathname, status: response.status() });
    if (url.pathname !== '/id') return;
    const request = response.request();
    let command = url.searchParams.get('command');
    if (!command && request.postData()) {
      try { command = JSON.parse(request.postData()).command ?? null; } catch { command = '(not json)'; }
    }
    let bodyStatus = null;
    try { bodyStatus = (await response.json())?.status ?? null; } catch { bodyStatus = '(not json)'; }
    rec.idCalls.push({ atMs: rec.now(), method: request.method(), command, http: response.status(), status: bodyStatus });
  });
  // Credentials masked as in the frames: the client logs its LogIn (MiniGameNetworkHandler.login: loginInfo and signature)
  // through cc.log — silent in a release build, printed in a debug one (review P4.6 round 4).
  context.on('console', (m) => rec.console.push({
    atMs: rec.now(),
    page: rec.pageIds.get(m.page()) ?? 0,
    type: m.type(),
    text: m.text().replace(/\b(at|rt|sg|ws)_[A-Za-z0-9_-]{8,}/g, '$1_…').slice(0, 500),
  }));
  context.on('weberror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.error().name}: ${e.error().message}`.slice(0, 500) }));
  await context.exposeBinding('__e2eCsp', (_, v) => rec.cspEvents.push({ atMs: rec.now(), ...v }));
  await context.addInitScript(() => {
    window.addEventListener('securitypolicyviolation', (e) => {
      if (typeof window.__e2eCsp === 'function') {
        window.__e2eCsp({ directive: e.effectiveDirective, blockedURI: e.blockedURI, sourceFile: e.sourceFile });
      }
    }, true);
  });
  await context.exposeBinding('__e2eWatch', (source, report) => rec.watchReports.push({ atMs: rec.now(), page: rec.pageIds.get(source.page) ?? 0, ...report }));
  // The client's own switch past its console policy (app_core/plugins/chinh-sach-console.js reads nothing else): the
  // engine's swallowed listener errors reach the console, and so the recorder. A deviation of the harness from the
  // released page — logs only; cc.log stays silent (DebugMode.ERROR), credentials are masked above.
  await context.addInitScript(() => {
    try {
      localStorage.setItem('debug', '1');
    } catch {
      // Storage blocked: the console's canary check fails.
    }
  });
  // The page watch, reporting through a binding. Every way of dropping all the listeners of a type ends in the game's
  // removeAll — off(type) with no callback and targetOff(type) call this.removeAll (engine callbacks-invoker.ts,
  // eventify.ts) — so removeAll is what is watched (review P4.6 round 4: off alone let targetOff and removeAll sweep
  // unseen), and clear(), which drops every listener of every type without it (round 5). Dropping a target's listeners (an
  // object) is a component's own cleanup. And legacyCC._throw, where the engine sends what a component's onLoad, start,
  // update… threw (component-scheduler.ts): caught and only logged, no page error (round 6).
  await context.addInitScript((canary) => {
    const report = (r) => {
      if (typeof window.__e2eWatch === 'function') window.__e2eWatch(r);
    };
    const where = () => String(new Error().stack).split('\n').slice(2, 6).join(' | ');
    const watch = () => {
      if (!(window.cc && cc.game && cc.Game && typeof cc.game.removeAll === 'function')) {
        setTimeout(watch, 50);
        return;
      }
      const removeAll = cc.game.removeAll;
      cc.game.removeAll = function sweepWatchedRemoveAll(typeOrTarget) {
        if (typeOrTarget === cc.Game.EVENT_SHOW || typeOrTarget === cc.Game.EVENT_HIDE) report({ sweep: String(typeOrTarget), where: where() });
        return removeAll.apply(this, arguments);
      };
      if (typeof cc.game.clear === 'function') {
        const clear = cc.game.clear;
        cc.game.clear = function sweepWatchedClear() {
          report({ sweep: 'clear', where: where() });
          return clear.apply(this, arguments);
        };
      }
      if (typeof cc._throw === 'function') {
        const thrown = cc._throw;
        cc._throw = function watchedThrow(error) {
          report({ thrown: String((error && error.stack) || error).split('\n').slice(0, 3).join(' | ') });
          return thrown.apply(this, arguments);
        };
      }
      report({ installed: true });
      // Once a game script has registered, the console policy has run (it loads before them): the canary now tells.
      const sing = () => (window.cc && cc.js.getClassByName('GamePlayManager') ? console.error(canary) : setTimeout(sing, 100));
      sing();
    };
    watch();
  }, CONSOLE_CANARY);
  await context.addInitScript(installMutation, rec.cfg.mutation);
  await context.addInitScript(installDeadSocketSwitch, rec.cfg.mutation);
  await context.addInitScript(PAGE_HELPERS);
  context.on('page', (page) => {
    const pageId = rec.pageIds.size + 1;
    rec.pageIds.set(page, pageId);
    page.on('websocket', (ws) => {
      const socketPath = new URL(ws.url()).pathname;
      const socketId = rec.sockets.length + 1;
      // The host too: Playwright emits no request for a WebSocket's handshake, so "one origin only" saw no socket (review
      // P4.6 round 6).
      rec.sockets.push({ id: socketId, page: pageId, atMs: rec.now(), path: socketPath, host: new URL(ws.url()).host });
      const record = (direction) => (frame) => rec.frames.push({
        socket: socketId,
        page: pageId,
        atMs: rec.now(),
        path: socketPath,
        direction,
        binary: typeof frame.payload !== 'string',
        // A JSON LogIn carries the socket signature, a live credential: masked like the tokens (review round 5).
        text: typeof frame.payload === 'string' ? frame.payload.replace(/("signature":")[^"]*"/g, '$1…"').slice(0, 300) : null,
        head: typeof frame.payload === 'string' ? null : [...frame.payload.subarray(0, 8)],
        cmd: cmdOf(frame.payload),
      });
      ws.on('framesent', record('sent'));
      ws.on('framereceived', record('received'));
    });
    page.on('dialog', (d) => d.dismiss().catch(() => {}));
  });
}

// The cmd of a zone frame — [6,zone,plugin,{cmd,…}] sent, [5,{cmd,…}] received — or null: in JSON the first "cmd":N, in
// MessagePack the first key "cmd" (fixstr: a3 63 6d 64) and the integer after it (positive fixint, uint 8 or uint 16).
function cmdOf(payload) {
  if (typeof payload === 'string') {
    const m = /"cmd":([0-9]+)/.exec(payload);
    return m ? Number(m[1]) : null;
  }
  const b = payload;
  for (let i = 0; i + 4 < b.length; i++) {
    if (b[i] === 0xa3 && b[i + 1] === 0x63 && b[i + 2] === 0x6d && b[i + 3] === 0x64) {
      const t = b[i + 4];
      return t < 0x80 ? t : t === 0xcc ? b[i + 5] : t === 0xcd ? (b[i + 5] << 8) | b[i + 6] : null;
    }
  }
  return null;
}

// [1,true,…]: the server accepted a LogIn (HOP-DONG-DANG-NHAP.md §3), as JSON text or as MessagePack (an array header,
// then 0x01, then true 0xc3).
function isLoginAccepted(frame) {
  if (frame.direction !== 'received') return false;
  if (!frame.binary) return /^\[1,true[,\]]/.test(frame.text ?? '');
  const b = frame.head;
  const at = (b[0] & 0xf0) === 0x90 ? 1 : b[0] === 0xdc ? 3 : b[0] === 0xdd ? 5 : -1;
  return at > 0 && b[at] === 0x01 && b[at + 1] === 0xc3;
}

// [2,true,R] received: the LogOut reason R (§4.5.2), from JSON text or from MessagePack (fixarray of 3, 0x02, true 0xc3, R
// a positive fixint); null for any other frame.
function logOutReason(frame) {
  if (frame.direction !== 'received') return null;
  if (!frame.binary) {
    const m = /^\[2,true,(\d+)\]$/.exec(frame.text ?? '');
    return m ? Number(m[1]) : null;
  }
  const b = frame.head;
  return b[0] === 0x93 && b[1] === 0x02 && b[2] === 0xc3 && b[3] < 0x80 ? b[3] : null;
}

// LogOuts received on this page's lobby sockets, among the frames recorded from index `from` on.
const logOutsSince = (rec, pageId, from) =>
  rec.frames.slice(from).filter((f) => f.page === pageId && f.path === rec.cfg.lobbySocket && logOutReason(f) !== null);

// LogIns accepted on sockets of this page and path opened after the socket numbered `after`: proof that a NEW socket
// logged in — the old one, dead, never gets an answer.
const acceptedSince = (rec, pageId, socketPath, after) =>
  rec.frames.filter((f) => f.page === pageId && f.path === socketPath && f.socket > after && isLoginAccepted(f));

// ---------------------------------------------------------------------------------------------------------- steps
async function waitFor(page, predicate, arg, timeoutMs) {
  try {
    await page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 100 });
    return true;
  } catch {
    return false;
  }
}

const state = (page) => page.evaluate(() => window.__e2e.state());

// What only the host can do for the harness — the database, out of the browser container's reach (V5, V7): e2e/run.sh
// answers <artifacts>/hooks/<id>.request (JSON) with <id>.done (JSON {ok, …}), both written whole.
async function hostHook(cfg, request, timeoutMs) {
  const dir = path.join(cfg.artifactsDir, 'hooks');
  await fs.mkdir(dir, { recursive: true });
  const file = path.join(dir, `${Date.now()}-${request.op}`);
  await fs.writeFile(`${file}.tmp`, JSON.stringify(request));
  await fs.rename(`${file}.tmp`, `${file}.request`);
  const until = Date.now() + timeoutMs;
  while (Date.now() < until) {
    try {
      return JSON.parse(await fs.readFile(`${file}.done`, 'utf8'));
    } catch {
      await sleep(100);
    }
  }
  return { ok: false, error: `no answer from the host within ${timeoutMs} ms (run the harness through e2e/run.sh)` };
}

// A LogIn on a minigame socket of the harness's own (Node's WebSocket, JSON codec), with a signature the client held: the
// first frame back. Never recorded, never logged: the signature is a live credential until refused.
function probeMiniGameLogIn(cfg, wsToken, signature) {
  const url = new URL(`/ws/minigame-json?token=${encodeURIComponent(wsToken)}`, cfg.origin.replace(/^http/, 'ws'));
  return new Promise((resolve) => {
    const socket = new WebSocket(url);
    const timer = setTimeout(() => {
      socket.close();
      resolve({ error: 'no answer within 10 s' });
    }, 10_000);
    socket.onopen = () => socket.send(JSON.stringify([1, 'MiniGame', '', '', { signature }]));
    socket.onmessage = (e) => {
      clearTimeout(timer);
      socket.close();
      resolve({ frame: String(e.data) });
    };
    socket.onerror = () => {
      clearTimeout(timer);
      resolve({ error: 'the socket did not open' });
    };
  });
}

// /id replies and socket frames are recorded from Playwright's events, a moment after the client has acted on them.
async function recorded(select, timeoutMs = 2_000) {
  const until = Date.now() + timeoutMs;
  let found = select();
  while (found.length === 0 && Date.now() < until) {
    await sleep(50);
    found = select();
  }
  return found;
}

async function loggedInLobby(page, cfg, timeoutMs) {
  return waitFor(page, ({ name, grant }) => {
    const s = window.__e2e.state();
    return s.loggedIn && s.name === name && String(s.gold ?? '').replace(/\D/g, '') === grant;
  }, { name: cfg.displayName, grant: SIGNUP_GRANT }, timeoutMs);
}

const loggedOutLobby = (page, timeoutMs) => waitFor(page, () => {
  const s = window.__e2e.state();
  return !s.loggedIn && !s.loadingShown && s.storage.refreshToken === null;
}, null, timeoutMs);

// Clicks a button of the lobby itself (it passes its own arguments, e.g. LobbyViewController.ts:477-484) and waits for the
// popup it opens.
async function clickLobbyButton(page, button, componentName) {
  await page.evaluate((b) => {
    const lobby = window.__e2e.lobby();
    lobby[b].node.emit('click', lobby[b]);
  }, button);
  return waitFor(page, (n) => Boolean(window.__e2e.component(n)), componentName, STEP_TIMEOUT_MS);
}

function stepsOn(rec, cfg) {
  return {
    // Through LoginPopup, as the player does.
    async signIn(page, label) {
      if (!rec.step(`${label}: login popup opens`, await clickLobbyButton(page, 'btn_login', 'LoginPopup'))) return false;
      await page.evaluate((c) => {
        const l = window.__e2e.component('LoginPopup');
        l.is_logging = false;
        l.edtBox_username.string = c.username;
        l.edtBox_password.string = c.password;
        l.loginAcc();
      }, cfg);
      return rec.step(`${label}: signed in`, await loggedInLobby(page, cfg, STEP_TIMEOUT_MS), await state(page));
    },
    // ProfilesPopup -> Đăng xuất: up to the confirmation, which confirmLogout answers.
    async openLogoutConfirmation(page, label) {
      if (!rec.step(`${label}: profile popup opens`, await clickLobbyButton(page, 'btn_profiles', 'ProfilesPopup'))) return false;
      await page.evaluate(() => {
        const p = window.__e2e.component('ProfilesPopup');
        p.btn_logout.node.emit('click', p.btn_logout);
      });
      return rec.step(`${label}: confirmation asked`, await waitFor(page, (q) => Boolean(window.__e2e.confirmation(q)), LOGOUT_QUESTION, STEP_TIMEOUT_MS));
    },
    // A REAL tap on a confirmation's OK: the mouse at the button's own spot, through the engine's input path. Every other
    // press of the harness is node.emit('click'), which goes around that path (review P4.6 round 6). True only once the OK
    // emitted its click — the step passed on a tap that missed, and the logout after it failed, blaming the client (review
    // P4.6 round 7); what the client's click listeners then do is the next steps' to judge (round 8).
    async tapConfirmation(page, message) {
      if (!(await waitFor(page, (m) => Boolean(window.__e2e.confirmationPoint(m)), message, STEP_TIMEOUT_MS))) return false;
      const point = await page.evaluate((m) => window.__e2e.hearTap(m) && window.__e2e.confirmationPoint(m), message);
      if (!point) return false;
      await page.mouse.click(point.x, point.y);
      return waitFor(page, () => window.__e2eTapHeard === true, null, TAP_HEARD_MS);
    },
    confirmLogout(page) {
      return page.evaluate((q) => {
        const c = window.__e2e.confirmation(q);
        c.btn_ok.node.emit('click', c.btn_ok);
      }, LOGOUT_QUESTION);
    },
    // OK, then the popup's 0.3 s fade-out to its end, as a player's next tap would wait (review round 6: a step that went
    // on at once lost its own popup to that fade; empty-502 checks the client's side of it on purpose).
    async dismiss(page, message) {
      await page.evaluate((m) => {
        const c = window.__e2e.confirmation(m);
        if (c) c.btn_ok.node.emit('click', c.btn_ok);
      }, message);
      await waitFor(page, () => !window.__e2e.components('CommonPopup').some((c) => c.root && c.root.active), null, STEP_TIMEOUT_MS);
    },
    // Ends the login localStorage holds, the way another tab would: a later sign-in replaces it, and it would live on
    // for 7 idle days (review round 6: every run left two).
    async endStoredLogin(page, label) {
      const status = await page.evaluate(async () => {
        const refreshToken = localStorage.getItem('refresh_token');
        if (!refreshToken) return null;
        const response = await fetch('/id', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json; charset=utf-8' },
          body: JSON.stringify({ command: 'logout', refreshToken }),
          credentials: 'omit',
        });
        return (await response.json()).status;
      });
      return rec.step(`${label}: the login it leaves behind ended (logout answered status 0)`, status === 0, `status ${status}`);
    },
    // The lobby socket dies (as after a sleep), then the lobby's own tab-return detection runs (LobbyViewController.ts:
    // 539-552): away 5 s, then shown again. One evaluate: update() rewrites lobby.time every frame. How many died.
    killAndReturn(page, label) {
      return page.evaluate(({ socketPath, killLabel }) => {
        const killed = window.__e2eKillSockets(socketPath, killLabel);
        window.__e2e.lobby().time = Date.now() - 5000;
        cc.game.emit(cc.Game.EVENT_SHOW);
        return killed;
      }, { socketPath: cfg.lobbySocket, killLabel: label });
    },
    tabReturn(page) {
      return page.evaluate(() => {
        window.__e2e.lobby().time = Date.now() - 5000;
        cc.game.emit(cc.Game.EVENT_SHOW);
      });
    },
    // A tab hidden the way the browser hides it — the engine's own Game._onHide: EVENT_HIDE, then pause(), so every tween
    // stops, the lobby's ping loop with them (C8) — and shown again with Game._onShow: EVENT_SHOW, then resume(). A tab that
    // only had its socket killed runs on: its ping loop reconnects within 10 s of the last pong.
    hideTab(page) {
      return page.evaluate(() => cc.game._onHide());
    },
    showTab(page) {
      return page.evaluate(() => cc.game._onShow());
    },
    // The sockets of a path die (both ways), with no tab return: how many died.
    kill(page, label, socketPath = cfg.lobbySocket) {
      return page.evaluate(({ p, killLabel }) => window.__e2eKillSockets(p, killLabel), { p: socketPath, killLabel: label });
    },
    // A fresh page of the site: the lobby, logged out (no tokens in that context yet).
    async boot(page, label) {
      await page.goto(cfg.pageUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
      return rec.step(`${label}: lobby ready, logged out`, await waitFor(page, () => {
        const st = window.__e2e && window.__e2e.state();
        return st && st.lobbyReady && !st.loggedIn;
      }, null, BOOT_TIMEOUT_MS));
    },
    // A sign-in through /id alone, as another device's client makes it (AuthenHandler.doLogin): fast, no popup. Its status.
    restSignIn(page) {
      return page.evaluate(async (c) => {
        const response = await fetch('/id', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json; charset=utf-8' },
          body: JSON.stringify({ command: 'login', username: c.username, password: c.password }),
          credentials: 'omit',
        });
        return (await response.json()).status;
      }, { username: cfg.username, password: cfg.password });
    },
    // Lobby and minigame sockets of the page that logged in and are still open: a logged-out page has none.
    liveSockets(page) {
      return page.evaluate((paths) => paths.reduce((n, p) => n + window.__e2eLiveSockets(p), 0), [cfg.lobbySocket, cfg.miniSocket]);
    },
    // Every open lobby or minigame socket of the page, for a failing check's detail.
    liveDetail(page) {
      return page.evaluate((paths) => paths.flatMap((p) => window.__e2eLiveDetail(p)), [cfg.lobbySocket, cfg.miniSocket]);
    },
    // The mutation under self-test acts from its step on (MUTATIONS).
    async arm(page, step) {
      if (MUTATIONS[cfg.mutation] === step) await page.evaluate((m) => sessionStorage.setItem('__e2eArm', m), cfg.mutation);
    },
    disarm(page) {
      return page.evaluate(() => sessionStorage.removeItem('__e2eArm'));
    },
    deadOnOpen(page, paths) {
      return page.evaluate((p) => sessionStorage.setItem('__e2eDeadOnOpen', JSON.stringify(p)), paths);
    },
    // V15 (docs/THIET-KE-P4.md §4.6): 1 coin to the safe and back, each a ledger transaction the host makes through the real
    // ledger (the worker's e2e-transfer): every tab of the player shows it within PUSH_WITHIN_MS of the transaction's commit,
    // from the cmd 310 the server pushed — no tab asked. The host's clock and the harness's are the VPS's. Measured from the
    // commit, not from the command's start: a one-off process spends ~300 ms starting up before it even begins the posting
    // (staging, 2026-10-07) — its own cost, not the ledger change's. Measured up to Playwright's record of the frame: an upper
    // bound, CPU of the browser container included (one push reached the two tabs' records 130-270 ms apart).
    async ledgerPush(pages, label) {
      const ids = pages.map((p) => rec.pageIds.get(p));
      // Measured across a new round or a result, a tab asked through no fault of the push (staging, 2026-10-09: asked 1, that
      // tab's first 310 714 ms BEFORE the commit). Where no Tài Xỉu is served, no frame of it ever came: nothing to wait for.
      const taiXiu = (cmd) => rec.frames.filter((f) => ids.includes(f.page) && f.path === cfg.miniSocket && f.direction === 'received' && f.cmd === cmd);
      if (taiXiu(1005).length + taiXiu(1002).length + taiXiu(1003).length > 0) {
        const until = Date.now() + NEW_ROUND_WITHIN_MS;
        const sinceNewRound = () => (taiXiu(1002).length > 0 ? rec.now() - taiXiu(1002).at(-1).atMs : null);
        const quiet = () => sinceNewRound() !== null && sinceNewRound() >= QUIET_AFTER_NEW_ROUND_MS[0] && sinceNewRound() <= QUIET_AFTER_NEW_ROUND_MS[1];
        while (!quiet() && Date.now() < until) await sleep(200);
        if (!rec.step(`${label}: measured inside a Tài Xỉu round's betting time, where the client asks no cmd 310 itself`, quiet(),
          { msSinceNewRound: sinceNewRound() })) return false;
      }
      await this.arm(pages[0], 'ledger-push');
      for (const [to, gold] of [['to-safe', GOLD_IN_SAFE], ['to-main', SIGNUP_GRANT]]) {
        const from = rec.frames.length;
        const moved = await hostHook(cfg, { op: 'ledger-transfer', username: cfg.username, to, amount: 1, key: `${to}-${crypto.randomUUID()}` }, 60_000);
        if (!rec.step(`${label}: the host moved 1 coin ${to} through the ledger`, moved.ok === true && moved.applied === true, moved)) return false;
        const shown = await Promise.all(pages.map((p) => waitFor(p,
          (g) => String(window.__e2e.state().gold ?? '').replace(/[^0-9]/g, '') === g, gold, PUSH_WITHIN_MS + STEP_TIMEOUT_MS)));
        const since = rec.frames.slice(from);
        const pushed = ids.map((id) => since.find((f) => f.page === id && f.path === cfg.lobbySocket && f.direction === 'received' && f.cmd === 310));
        const asked = since.filter((f) => ids.includes(f.page) && f.direction === 'sent' && f.cmd === 310).length;
        const afterMs = pushed.map((f) => (f ? rec.startedAt + f.atMs - moved.committedAtMs : null));
        rec.step(`${label} (${to}): both tabs show ${gold} from the cmd 310 the server pushed — none asked — within ${PUSH_WITHIN_MS} ms of the commit`,
          shown.every(Boolean) && asked === 0 && afterMs.every((ms) => ms !== null && ms <= PUSH_WITHIN_MS),
          { afterMs, asked, gold: await Promise.all(pages.map(async (p) => (await state(p)).gold)) });
      }
      await this.disarm(pages[0]);
      return true;
    },
    // V1 (docs/THIET-KE-P4.md §4.6): the page opens a card game (Poker, see POKER) on its table list. The list is asked once and
    // answered — rs empty, and the client asks no more (unanswered, it asks every 5 s: C13). Quick play — its button clicked
    // (TableListView.btn_choinhanh -> onPlayNow; show() puts it up only once the list is answered) — is answered without a
    // table: D3-f shown, the overlay down (C14). Then back to the lobby by the list's own button (btn_trove), as the player
    // leaves it: the lobby as it was.
    async tableList(page, label) {
      if (!rec.step(`${label}: on the lobby, logged in`, await loggedInLobby(page, cfg, STEP_TIMEOUT_MS), await state(page))) return false;
      await this.arm(page, 'table-list');
      const id = rec.pageIds.get(page);
      const ofTab = (from, direction, cmd) =>
        rec.frames.slice(from).filter((f) => f.page === id && f.path === cfg.lobbySocket && f.direction === direction && f.cmd === cmd);
      const opened = rec.frames.length;
      await page.evaluate((gid) => window.__e2e.lobby().playGame(gid, false), POKER);
      const firstAsk = await recorded(() => ofTab(opened, 'sent', 300), BOOT_TIMEOUT_MS);
      if (!rec.step(`${label}: Poker opened on its table list, asked (cmd 300)`, firstAsk.length > 0)) return false;
      await sleep(TABLE_LIST_QUIET_MS);
      const asks = ofTab(opened, 'sent', 300).length;
      const answers = ofTab(opened, 'received', 300).length;
      rec.step(`${label}: answered, and asked once in ${TABLE_LIST_QUIET_MS / 1000} s — not every 5 s`, answers === 1 && asks === 1,
        { asks, answers });
      const quick = rec.frames.length;
      const clicked = await page.evaluate(() => {
        const view = window.__e2e.component('TableListView');
        if (!view || !view.btn_choinhanh || !view.btn_choinhanh.node.activeInHierarchy) return false;
        view.btn_choinhanh.node.emit('click', view.btn_choinhanh);
        return true;
      });
      if (!rec.step(`${label}: the quick play button is up`, clicked)) return false;
      // overlayShown, not state(): the lobby scene state() reads is gone meanwhile.
      const told = await waitFor(page, (m) => window.__e2e.toast() === m && !window.__e2e.overlayShown(), NO_TABLE_YET, STEP_TIMEOUT_MS);
      const quickPlays = ofTab(quick, 'sent', 307).length;
      rec.step(`${label}: quick play (cmd 307) answered without a table: "${NO_TABLE_YET}" shown, the overlay down`,
        told && quickPlays === 1,
        { quickPlays, toast: await page.evaluate(() => window.__e2e.toast()), overlay: await page.evaluate(() => window.__e2e.overlayShown()) });
      const back = await page.evaluate(() => {
        const view = window.__e2e.component('TableListView');
        if (!view || !view.btn_trove || !view.btn_trove.node.activeInHierarchy) return false;
        view.btn_trove.node.emit('click', view.btn_trove);
        return true;
      });
      if (!rec.step(`${label}: the back button is up`, back)) return false;
      await this.disarm(page);
      return rec.step(`${label}: back on the lobby as it was (logged in, the sign-up grant)`, await loggedInLobby(page, cfg, BOOT_TIMEOUT_MS),
        await state(page).catch((e) => firstLine(e)));
    },
  };
}

// The run's last login is ended on the server: its tokens die with the browser context, but the login itself would live on
// for 7 idle days.
async function endLastLogin(rec, page) {
  if (!page || page.isClosed()) return;
  const status = await page.evaluate(async () => {
    const refreshToken = localStorage.getItem('refresh_token');
    if (!refreshToken) return null;
    const response = await fetch('/id', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json; charset=utf-8' },
      body: JSON.stringify({ command: 'logout', refreshToken }),
      credentials: 'omit',
    });
    return (await response.json()).status;
  });
  if (status !== null) rec.step('cleanup: the last login ended (logout answered status 0)', status === 0, `status ${status}`);
}

async function run(cfg, rec, facts) {
  const browser = await chromium.launch({ headless: true, args: cfg.launchArgs });
  let page = null;
  // The other device of steps 16-19: a browser context of its own (its own localStorage).
  let device = null;
  try {
    const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block' });
    await attach(context, rec);
    page = await context.newPage();
    const pageA = rec.pageIds.get(page);
    const lobbySocket = cfg.lobbySocket;
    const s = stepsOn(rec, cfg);

    // 1. Boot to a lobby that can open its popups (not logged in: a fresh browser has no tokens).
    await page.goto(cfg.pageUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    if (!rec.step('boot: lobby ready, logged out', await waitFor(page, () => {
      const st = window.__e2e && window.__e2e.state();
      return st && st.lobbyReady && !st.loggedIn;
    }, null, BOOT_TIMEOUT_MS))) return;

    // 2. Sign up through RegisterPopup: the client logs in at once (RegisterPopup.ts:639-681).
    if (!rec.step('sign-up: register popup opens', await clickLobbyButton(page, 'btn_register', 'RegisterPopup'))) return;
    await page.evaluate((c) => {
      const r = window.__e2e.component('RegisterPopup');
      r.edtBox_username.string = c.username;
      r.edtBox_password.string = c.password;
      r.edtBox_retype_password.string = c.password;
      r.edtBox_displayname.string = c.displayName;
      r.registerAcc();
    }, cfg);
    const signedUp = await loggedInLobby(page, cfg, STEP_TIMEOUT_MS);
    rec.step('sign-up: lobby logged in, display name shown, balance = sign-up grant from the ledger', signedUp, await state(page));
    const afterSignUp = await state(page);
    rec.step('sign-up: tokens stored, password NOT stored', Boolean(afterSignUp.storage.userToken === 'at_…(46)'
      && afterSignUp.storage.refreshToken === 'rt_…(46)' && afterSignUp.storage.lastLoginSucceeded === 'true'
      && afterSignUp.storage.storedPassword === null), afterSignUp.storage);
    if (!signedUp) return;

    // 3. Log out through ProfilesPopup -> confirm: the login ends on the server, tokens are forgotten. The OK by a REAL tap:
    //    the run's one press through the engine's input path, where a listener that throws is swallowed (tapConfirmation).
    await s.arm(page, 'real-tap');
    if (!(await s.openLogoutConfirmation(page, 'logout'))) return;
    if (!rec.step('logout: the OK pressed by a real tap', await s.tapConfirmation(page, LOGOUT_QUESTION))) return;
    const loggedOut = await waitFor(page, () => {
      const st = window.__e2e.state();
      return !st.loggedIn && st.storage.userToken === null && st.storage.refreshToken === null && st.storage.lastLoginSucceeded === 'false';
    }, null, STEP_TIMEOUT_MS);
    rec.step('logout: lobby logged out, both tokens forgotten, no signature left in memory',
      loggedOut && !(await state(page)).signatureInMemory, await state(page));
    const firstLogout = await recorded(() => rec.idCalls.filter((c) => c.command === 'logout' && c.http === 200 && c.status === 0));
    rec.step('logout: the server was told (logout answered status 0)', firstLogout.length > 0);
    await s.disarm(page);

    // 4. A wrong password is TOLD at once — the old flow could wait 10 s in silence (LoginPopup.ts:297-300).
    if (!rec.step('wrong password: login popup opens', await clickLobbyButton(page, 'btn_login', 'LoginPopup'))) return;
    const wrongStartedMs = rec.now();
    await page.evaluate((c) => {
      const l = window.__e2e.component('LoginPopup');
      l.edtBox_username.string = c.username;
      l.edtBox_password.string = `${c.password}x`;
      l.loginAcc();
    }, cfg);
    const told = await waitFor(page, (m) => window.__e2e.toast() === m, WRONG_CREDENTIALS, MESSAGE_WITHIN_MS);
    rec.step(`wrong password: "${WRONG_CREDENTIALS}" shown within ${MESSAGE_WITHIN_MS} ms`, told,
      told ? `${rec.now() - wrongStartedMs} ms` : `toast: ${JSON.stringify(await page.evaluate(() => window.__e2e.toast()))}`);

    // 5. The right password: the lobby again, same balance.
    await page.evaluate((c) => {
      const l = window.__e2e.component('LoginPopup') || null;
      if (!l) return;
      l.is_logging = false;
      l.edtBox_username.string = c.username;
      l.edtBox_password.string = c.password;
      l.loginAcc();
    }, cfg);
    rec.step('sign-in: lobby logged in again with the ledger balance', await loggedInLobby(page, cfg, STEP_TIMEOUT_MS), await state(page));

    // 6. Reload: auto-login with the refresh token alone, no interaction.
    const loginTokenCallsBefore = rec.idCalls.filter((c) => c.command === 'loginToken').length;
    await page.reload({ waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    const resumed = await loggedInLobby(page, cfg, BOOT_TIMEOUT_MS);
    rec.step('reload: logged in again by itself', resumed, await state(page).catch((e) => firstLine(e)));
    rec.step('reload: through loginToken (status 0)', rec.idCalls.filter((c) => c.command === 'loginToken').length > loginTokenCallsBefore
      && rec.idCalls.filter((c) => c.command === 'loginToken').every((c) => c.status === 0));
    if (!resumed) return;

    // 7. The login ends elsewhere (another tab, another device) while this tab sleeps — its lobby socket dead both ways,
    //    as behind a NAT that forgot it, so the kick the server sends is lost (§4.5.2) — then the tab comes back. The
    //    client must take the logged-out lobby from loginToken's 401 alone (VA-CLIENT #5): it used to re-log the socket
    //    in with a dead login, and round 1's fix waited for a socket answer that never came. (P3 killed the socket at the
    //    return, after the end: a socket alive at the end is now logged out by the server before any return — step 10a.)
    await s.arm(page, 'tab-return-401');
    const killed7 = await s.kill(page, 'tab-return-401');
    rec.step('tab return: the lobby socket went dead', killed7 === 1, `${killed7} socket(s)`);
    const endedElsewhere = await page.evaluate(async () => {
      const response = await fetch('/id', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json; charset=utf-8' },
        body: JSON.stringify({ command: 'logout', refreshToken: localStorage.getItem('refresh_token') }),
        credentials: 'omit',
      });
      return (await response.json()).status;
    });
    if (!rec.step('tab return: the login ended elsewhere (logout answered status 0)', endedElsewhere === 0, `status ${endedElsewhere}`)) return;
    const loginTokenBefore = rec.idCalls.filter((c) => c.command === 'loginToken').length;
    const returnStartedMs = rec.now();
    await s.tabReturn(page);
    const returned = await waitFor(page, (m) => {
      const st = window.__e2e.state();
      return !st.loggedIn && !st.loadingShown && st.storage.userToken === null && st.storage.refreshToken === null
        && st.storage.lastLoginSucceeded === 'false' && window.__e2e.toast() === m;
    }, SESSION_ENDED, STEP_TIMEOUT_MS);
    rec.step('tab return: lobby logged out, tokens forgotten, the player told why', returned,
      returned ? `${rec.now() - returnStartedMs} ms` : { state: await state(page), toast: await page.evaluate(() => window.__e2e.toast()) });
    const tokenCalls = await recorded(() => rec.idCalls.filter((c) => c.command === 'loginToken').slice(loginTokenBefore));
    rec.step('tab return: through loginToken answered 401', tokenCalls.length > 0 && tokenCalls.every((c) => c.status === 401),
      tokenCalls);
    await s.disarm(page);
    if (!returned) return;

    // 8. Sign in again, then Đăng xuất with the lobby socket dead: the lobby must not wait for a socket answer
    //    (VA-CLIENT #6) — the REST logout has ended the login already.
    if (!(await s.signIn(page, 'dead socket'))) return;
    if (!(await s.openLogoutConfirmation(page, 'dead socket'))) return;
    const logoutCallsBefore = rec.idCalls.filter((c) => c.command === 'logout').length;
    const deadLogoutStartedMs = rec.now();
    const killed8 = await page.evaluate(({ q, deadPath }) => {
      const killed = window.__e2eKillSockets(deadPath, 'dead-socket');
      const c = window.__e2e.confirmation(q);
      c.btn_ok.node.emit('click', c.btn_ok);
      return killed;
    }, { q: LOGOUT_QUESTION, deadPath: lobbySocket });
    rec.step('dead socket: the lobby socket went dead', killed8 === 1, `${killed8} socket(s)`);
    const deadLoggedOut = await waitFor(page, (q) => {
      const st = window.__e2e.state();
      return !st.loggedIn && !st.loadingShown && !window.__e2e.confirmation(q) && st.storage.userToken === null
        && st.storage.refreshToken === null && st.storage.lastLoginSucceeded === 'false';
    }, LOGOUT_QUESTION, MESSAGE_WITHIN_MS);
    rec.step(`dead socket: logged out within ${MESSAGE_WITHIN_MS} ms, no loading screen, confirmation closed`, deadLoggedOut,
      deadLoggedOut ? `${rec.now() - deadLogoutStartedMs} ms` : await state(page));
    const logoutCalls = await recorded(() => rec.idCalls.filter((c) => c.command === 'logout').slice(logoutCallsBefore));
    rec.step('dead socket: the server was told (logout answered status 0)', logoutCalls.some((c) => c.status === 0), logoutCalls);
    if (!deadLoggedOut) return;

    // 9a. Đăng xuất while the tab-return re-login waits on a dead socket: its LogOut never comes back, so its callback
    //     (GamePlayManager.ts:284-287) is still set when the player logs out. Round 1's logout turned into a re-login
    //     there (VA-CLIENT #6). The confirmation is open BEFORE the tab return, so the click lands inside that window.
    if (!(await s.signIn(page, 'pending re-login'))) return;
    if (!(await s.openLogoutConfirmation(page, 'pending re-login'))) return;
    const killed9a = await s.killAndReturn(page, 'pending-re-login');
    rec.step('pending re-login: the lobby socket went dead', killed9a === 1, `${killed9a} socket(s)`);
    const pending = await waitFor(page, () => Boolean(window.__e2e.gpm().logoutCb), null, PENDING_WITHIN_MS);
    if (!rec.step('pending re-login: the tab-return re-login waits on the dead socket (logoutCb set)', pending, await state(page))) return;
    const pendingLogoutStartedMs = rec.now();
    await s.confirmLogout(page);
    const out9a = await loggedOutLobby(page, MESSAGE_WITHIN_MS);
    rec.step(`pending re-login: the logout logged out within ${MESSAGE_WITHIN_MS} ms, not back in`, out9a,
      out9a ? `${rec.now() - pendingLogoutStartedMs} ms` : await state(page));
    if (!out9a) return;

    // 9b. A tab return with the login alive but the lobby socket dead: the client re-logs in on the dead socket, its ping
    //     goes unanswered, and it reconnects on a new socket — whose LogIn must be accepted. A second tab return while
    //     the re-login waits must not send a LogOut of its own: answered after the first answer used up the callback,
    //     it logged the lobby out (round 4). The callback dies with its socket (round 4: a server kick would have been
    //     taken for its answer).
    if (!(await s.signIn(page, 'reconnect'))) return;
    await s.arm(page, 'reconnect');
    const socketsBefore9b = rec.sockets.length;
    const killed9b = await s.killAndReturn(page, 'reconnect');
    rec.step('reconnect: the lobby socket went dead', killed9b === 1, `${killed9b} socket(s)`);
    await sleep(SECOND_RETURN_AFTER_MS);
    await s.tabReturn(page);
    const accepted9b = await recorded(() => acceptedSince(rec, pageA, lobbySocket, socketsBefore9b), RECONNECT_TIMEOUT_MS);
    const back9b = accepted9b.length > 0 && await loggedInLobby(page, cfg, STEP_TIMEOUT_MS)
      && await waitFor(page, () => !window.__e2e.state().loadingShown, null, STEP_TIMEOUT_MS);
    rec.step('reconnect: a new lobby socket logged in ([1,true] on it) and the lobby shows the player', back9b,
      { accepted: accepted9b.length, sockets: rec.sockets.slice(socketsBefore9b), state: await state(page) });
    await s.disarm(page);
    if (!back9b) return;
    const logOuts9b = await page.evaluate((t) => window.__e2eDroppedTypes('reconnect').filter((x) => x === t).length, LOG_OUT);
    rec.step('reconnect: one LogOut on the dead socket for two tab returns', logOuts9b === 1, `${logOuts9b} LogOut(s)`);
    rec.step('reconnect: no re-login callback outlives its socket', await page.evaluate(() => !window.__e2e.gpm().logoutCb));

    // 9c. P4.4 V1 (docs/THIET-KE-P4.md §4.6, §7): a card game's table list and quick play, in tab A while it is the only
    //     page — a page of Cocos booting beside two others starves the browser container's CPU (a third tab never reached
    //     its lobby in 90 s on staging).
    // 9d (armed before 9c: the lobby scene is left there) — review P4.6 round 1, D6: leaving the lobby scene removed every
    //     show/hide listener of the page (off() without a callback), the reconnect handlers' with them. The lobby socket's
    //     (GameNetworkReconnectHandler, alive for the whole page) never heard a tab return again; the minigame's is built
    //     again with every scene, so it hears one anyway — its half of the check guards a change that would make it live
    //     on too (review P4.6 round 4). Back on the lobby, both must hear one (onShowGame pings at once: checkConnection(id, 0)).
    await s.arm(page, 'show-after-table-list');
    if (!(await s.tableList(page, 'table list'))) return;
    await s.arm(page, 'show-after-table-list');
    const heard9d = await page.evaluate(() => ({ ...window.__e2eTabReturnsHeard }));
    await s.hideTab(page);
    await sleep(300);
    await s.showTab(page);
    const heardBoth9d = await waitFor(page, (before) => Object.keys(before).every((k) => window.__e2eTabReturnsHeard[k] > before[k]),
      heard9d, STEP_TIMEOUT_MS);
    rec.step('table list: back on the lobby, the reconnect handlers of both sockets hear a tab return', heardBoth9d,
      { before: heard9d, after: await page.evaluate(() => window.__e2eTabReturnsHeard) });
    rec.step('table list: the lobby as it was after the tab return', await loggedInLobby(page, cfg, STEP_TIMEOUT_MS), await state(page));
    await s.disarm(page);

    // 10. Two tabs of one browser share localStorage, and so one login (D1).
    // 10a. V4: both play, and tab B logs out — ending the login of both. Tab A is told by the server ([2,true,0], §4.5.2)
    //      and is on the logged-out lobby within KICK_WITHIN_MS, silently: no popup, no "another device" notice — and
    //      with no socket left open (client patch #2: a logged-out page has none).
    const pageB = await context.newPage();
    if (cfg.mutation === 'sweep-watch-unwired') {
      // Tab B's page watch unwired — its channel gone, every report it makes lands nowhere — while it still sings: only
      // "every page that sang has a watch that reported" can tell (review P4.6 round 8; unwired everywhere, the round-5
      // half of the check failed first). A page's init script runs after the context's: the binding is gone before the
      // watch reports.
      await pageB.addInitScript(() => {
        try {
          delete window.__e2eWatch;
        } catch {
          // A binding that cannot be deleted: the mutation is inert, and the self-test says so.
        }
      });
    }
    try {
      await pageB.goto(cfg.pageUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
      if (!rec.step('live tabs: tab B logged in by itself on the same login', await loggedInLobby(pageB, cfg, BOOT_TIMEOUT_MS),
        await state(pageB).catch((e) => firstLine(e)))) return;
      // 10'. P4.4 V15 (docs/THIET-KE-P4.md §4.6, §7), both tabs on the lobby of one login: the player's coins move in the
      //      ledger and both tabs show it from the cmd 310 the server pushes; and back.
      if (!(await s.ledgerPush([page, pageB], 'ledger push'))) return;
      await s.arm(page, 'live-tabs');
      if (!(await s.openLogoutConfirmation(pageB, 'live tabs (tab B)'))) return;
      const frames10a = rec.frames.length;
      const logoutsBefore10a = rec.idCalls.filter((c) => c.command === 'logout').length;
      await s.confirmLogout(pageB);
      const out10a = await waitFor(page, () => {
        const st = window.__e2e.state();
        return !st.loggedIn && !st.loadingShown;
      }, null, STEP_TIMEOUT_MS);
      const logout10a = (await recorded(() => rec.idCalls.filter((c) => c.command === 'logout').slice(logoutsBefore10a)))[0];
      const kicks10a = logOutsSince(rec, pageA, frames10a);
      const kick10aMs = kicks10a.length > 0 && logout10a ? kicks10a[0].atMs - logout10a.atMs : null;
      rec.step(`live tabs: tab A told by the server ([2,true,0]) within ${KICK_WITHIN_MS} ms of tab B's logout, and logged out`,
        out10a && kicks10a.length === 1 && logOutReason(kicks10a[0]) === 0 && kick10aMs !== null && kick10aMs <= KICK_WITHIN_MS,
        { kicks: kicks10a.map(logOutReason), kickMs: kick10aMs, state: await state(page) });
      // The client's notices come 0.5 s after a LogOut (GamePlayManager.ts, reasons 1, 2 and 4).
      await sleep(STILL_AFTER_MS);
      rec.step('live tabs: tab A logged out silently — no popup, no "another device" notice',
        await page.evaluate((m) => window.__e2e.toast() !== m && !window.__e2e.components('CommonPopup').some((c) => c.IsOpening()),
          OTHER_DEVICE), await state(page));
      const live10a = await s.liveSockets(page);
      rec.step('live tabs: tab A closes the sockets it logged in with (a logged-out page holds none)', live10a === 0,
        { loggedInOpen: live10a, open: await s.liveDetail(page) });
      rec.step('live tabs: tab B logged out', await loggedOutLobby(pageB, STEP_TIMEOUT_MS), await state(pageB));
      await s.disarm(page);
      if (!out10a) return;

      // 10b. Tab A sleeps (its socket dead both ways) while tab B logs out and in again: a NEW login in localStorage, and
      //      the kick for the old one lost. Tab A comes back: it takes the new login over from localStorage, and its new
      //      socket carries the new login's wsToken — round 4: the URLs kept the dead one. (Since §4.5.6 an ended login's
      //      wsToken still opens a socket: the token is compared, not the opening.)
      if (!(await s.signIn(page, 'two tabs'))) return;
      await pageB.reload({ waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
      if (!rec.step('two tabs: tab B logged in by itself on the same login', await loggedInLobby(pageB, cfg, BOOT_TIMEOUT_MS),
        await state(pageB).catch((e) => firstLine(e)))) return;
      await s.arm(page, 'two-tabs');
      const killed10 = await s.kill(page, 'two-tabs');
      rec.step("two tabs: tab A's lobby socket went dead", killed10 === 1, `${killed10} socket(s)`);
      // Asleep, as the step says: with its engine running, tab A's ping loop reconnected on its own while tab B logged out
      // and in (staging json, P4.4: 14 s, the last pong 4.5 s before the kill) — with the ended login: refused, logged out,
      // and its return did nothing.
      await s.hideTab(page);
      if (!(await s.openLogoutConfirmation(pageB, 'two tabs (tab B)'))) return;
      await s.confirmLogout(pageB);
      if (!rec.step('two tabs: tab B logged out (the login of both tabs ended)', await loggedOutLobby(pageB, STEP_TIMEOUT_MS),
        await state(pageB))) return;
      if (!(await s.signIn(pageB, 'two tabs (tab B)'))) return;
      const socketsBefore10 = rec.sockets.length;
      await s.showTab(page);
      const accepted10 = await recorded(() => acceptedSince(rec, pageA, lobbySocket, socketsBefore10), RECONNECT_TIMEOUT_MS);
      rec.step('two tabs: tab A took over the new login: a new socket admitted and logged in',
        accepted10.length > 0 && await loggedInLobby(page, cfg, STEP_TIMEOUT_MS),
        { accepted: accepted10.length, sockets: rec.sockets.slice(socketsBefore10), state: await state(page) });
      // Compared in the pages, never logged.
      const newHandle = await pageB.evaluate(() => window.__e2e.cls('GameConfigManager').wsToken);
      rec.step("two tabs: tab A's new socket carries the new login's wsToken", await page.evaluate(({ p, t }) => {
        const tokens = window.__e2eLiveTokens(p);
        return tokens.length > 0 && tokens.every((token) => token === t);
      }, { p: lobbySocket, t: newHandle }));
      await s.disarm(page);
      if (accepted10.length === 0) return;

      // 10c. §5.3: tab A's socket drops — no tab return: its ping loop reconnects within 10 s — while tab B logs out and
      //      in again. Tab A re-logs its ended login in on the new socket: refused with the reason (D3-b), its lobby
      //      logged out (§5.2). IS_LAST_LOGIN_SUCCEED stays "true": the login stored is tab B's, whose reconnects and next
      //      page load need it. Tab A's sockets open dead until tab B has signed in: its reconnect must not come first.
      await s.arm(page, 'ping-relogin');
      await s.deadOnOpen(page, [lobbySocket, cfg.miniSocket]);
      const killed10c = await s.kill(page, 'ping-relogin');
      rec.step("ended re-login: tab A's lobby socket went dead", killed10c === 1, `${killed10c} socket(s)`);
      if (!(await s.openLogoutConfirmation(pageB, 'ended re-login (tab B)'))) return;
      await s.confirmLogout(pageB);
      if (!rec.step('ended re-login: tab B logged out (the login of both tabs ended)', await loggedOutLobby(pageB, STEP_TIMEOUT_MS),
        await state(pageB))) return;
      if (!(await s.signIn(pageB, 'ended re-login (tab B)'))) return;
      await s.deadOnOpen(page, []);
      const refused10c = await waitFor(page, (m) => {
        const st = window.__e2e.state();
        return Boolean(window.__e2e.confirmation(m)) && !st.loggedIn && !st.loadingShown;
      }, SIGNED_OUT, RECONNECT_TIMEOUT_MS);
      rec.step(`ended re-login: tab A's re-login refused with "${SIGNED_OUT}", its lobby logged out`, refused10c, await state(page));
      const flag10c = (await state(page)).storage.lastLoginSucceeded;
      rec.step("ended re-login: IS_LAST_LOGIN_SUCCEED still \"true\" — the login stored is tab B's", flag10c === 'true', `"${flag10c}"`);
      rec.step('ended re-login: tab B still logged in', await loggedInLobby(pageB, cfg, STEP_TIMEOUT_MS), await state(pageB));
      await s.disarm(page);
      if (!refused10c) return;
      await s.dismiss(page, SIGNED_OUT);
    } finally {
      await pageB.close().catch(() => {});
    }

    // 11. A logged-out tab stays quiet when another tab logs in (VA-CLIENT #10): IS_LAST_LOGIN_SUCCEED is shared, and its
    //     ping loop used to reconnect a socket it had closed on purpose, every 5 s.
    await page.reload({ waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    if (!rec.step('quiet tab: logged in again from the login tab B left stored', await loggedInLobby(page, cfg, BOOT_TIMEOUT_MS),
      await state(page).catch((e) => firstLine(e)))) return;
    if (!(await s.openLogoutConfirmation(page, 'quiet tab'))) return;
    await s.confirmLogout(page);
    if (!rec.step('quiet tab: logged out', await loggedOutLobby(page, STEP_TIMEOUT_MS), await state(page))) return;
    await s.arm(page, 'quiet-tab');
    const socketsBefore11 = rec.sockets.filter((x) => x.page === pageA).length;
    await page.evaluate(() => {
      // Another tab's login (one localStorage).
      localStorage.setItem('IS_LAST_LOGIN_SUCCEED', 'true');
      window.__e2e.lobby().time = Date.now() - 5000;
      cc.game.emit(cc.Game.EVENT_SHOW);
    });
    await sleep(QUIET_FOR_MS);
    const opened11 = rec.sockets.filter((x) => x.page === pageA).slice(socketsBefore11);
    rec.step(`quiet tab: a tab return on a logged-out page opened no socket in ${QUIET_FOR_MS / 1000} s although another tab logged in`,
      opened11.length === 0, opened11);
    await page.evaluate(() => localStorage.setItem('IS_LAST_LOGIN_SUCCEED', 'false'));
    await s.disarm(page);
    if (opened11.length !== 0) return;

    // 12. A sign-in whose lobby socket closes before the LogIn is answered — a gamehost restart, or a LogIn waiting out
    //     the database past the server's patience (1013). No ping loop runs before a login: the loading screen stayed up
    //     for good, the player never told (round 4). Both sockets go dead from their opening: neither LogIn gets out.
    await s.arm(page, 'interrupted-sign-in');
    await s.deadOnOpen(page, [lobbySocket, cfg.miniSocket]);
    if (!rec.step('interrupted sign-in: login popup opens', await clickLobbyButton(page, 'btn_login', 'LoginPopup'))) return;
    await page.evaluate((c) => {
      const l = window.__e2e.component('LoginPopup');
      l.is_logging = false;
      l.edtBox_username.string = c.username;
      l.edtBox_password.string = c.password;
      l.loginAcc();
    }, cfg);
    const opened12 = await waitFor(page, (p) => window.__e2eOpenDead(p) > 0, lobbySocket, STEP_TIMEOUT_MS);
    if (!rec.step('interrupted sign-in: the lobby socket opened (its frames lost)', opened12, await state(page))) return;
    const interruptedAtMs = rec.now();
    await page.evaluate((p) => window.__e2eCloseSockets(p), lobbySocket);
    const told12 = await waitFor(page, (m) => {
      const st = window.__e2e.state();
      return Boolean(window.__e2e.confirmation(m)) && !st.loadingShown && !st.loggedIn;
    }, LOGIN_ERROR, MESSAGE_WITHIN_MS);
    rec.step(`interrupted sign-in: closed before the login was answered: the player told within ${MESSAGE_WITHIN_MS} ms, no loading screen, lobby logged out`,
      told12, told12 ? `${rec.now() - interruptedAtMs} ms` : await state(page));
    await s.deadOnOpen(page, []);
    await s.disarm(page);
    if (!told12) return;
    await s.dismiss(page, LOGIN_ERROR);
    // The interrupted login's REST half succeeded and its tokens stay (the next page load tries again).
    if (!(await s.endStoredLogin(page, 'interrupted sign-in'))) return;
    // A full login again: IS_LAST_LOGIN_SUCCEED "true" for the page load of step 13.
    if (!(await s.signIn(page, 'interrupted sign-in, then'))) return;

    // 13. The same at page load: the auto-login's socket closes before the LogIn is answered. The intro — only [1,true] or
    //     an error completes it — the minigames and the jackpot opened for the login stayed up for good (round 4).
    await s.arm(page, 'interrupted-load');
    await s.deadOnOpen(page, [lobbySocket, cfg.miniSocket]);
    await page.reload({ waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    const opened13 = await waitFor(page, (p) => Boolean(window.__e2eOpenDead) && window.__e2eOpenDead(p) > 0, lobbySocket, BOOT_TIMEOUT_MS);
    if (!rec.step('interrupted page load: the lobby socket opened (its frames lost)', opened13, await state(page).catch((e) => firstLine(e)))) return;
    await page.evaluate((p) => window.__e2eCloseSockets(p), lobbySocket);
    const settled = (m) => {
      const st = window.__e2e.state();
      return Boolean(window.__e2e.confirmation(m)) && !st.loadingShown && !st.loggedIn && !st.introUp && !st.minigamesOpen && !st.jackpotShown;
    };
    // Still so once start()'s delayed opening of the minigames has passed (review round 5: it reopened them).
    const told13 = await waitFor(page, settled, LOGIN_ERROR, INTERRUPTED_WITHIN_MS)
      && await sleep(STILL_AFTER_MS).then(() => page.evaluate(settled, LOGIN_ERROR));
    rec.step('interrupted page load: closed before the login was answered: intro gone, no loading screen, no minigames or jackpot, the player told',
      told13, await state(page));
    await s.deadOnOpen(page, []);
    await s.disarm(page);
    if (!told13) return;
    await s.dismiss(page, LOGIN_ERROR);

    // 14. The API down behind Caddy answers an EMPTY 502: the login popup's getTime used to wait for good (VA-CLIENT #9).
    await page.route('**/id?command=getTime*', (route) => {
      rec.injected.add(route.request());
      return route.fulfill({ status: 502, body: '' });
    });
    if (!rec.step('empty 502: login popup opens', await clickLobbyButton(page, 'btn_login', 'LoginPopup'))) return;
    const emptyStartedMs = rec.now();
    await page.evaluate((c) => {
      const l = window.__e2e.component('LoginPopup');
      l.is_logging = false;
      l.edtBox_username.string = c.username;
      l.edtBox_password.string = c.password;
      l.loginAcc();
    }, cfg);
    const toldError = await waitFor(page, (m) => Boolean(window.__e2e.confirmation(m)) && !window.__e2e.state().loadingShown, LOGIN_ERROR, MESSAGE_WITHIN_MS);
    rec.step(`empty 502: the login error is shown within ${MESSAGE_WITHIN_MS} ms, no loading screen left`, toldError,
      toldError ? `${rec.now() - emptyStartedMs} ms` : await state(page));
    await page.unroute('**/id?command=getTime*');
    if (!toldError) return;
    // OK, and the same popup asked for again in the same instant — a player retrying at once while the API is down: the
    // popup's fade-out (0.3 s, root still active) swallowed the new message (review round 6, client patch #18).
    await s.arm(page, 'empty-502');
    await page.evaluate((m) => {
      const c = window.__e2e.confirmation(m);
      c.btn_ok.node.emit('click', c.btn_ok);
      const popups = window.__e2e.popups();
      popups.showCommonPopup(m, () => popups.hideCommonPopup());
    }, LOGIN_ERROR);
    await sleep(STILL_AFTER_MS);
    rec.step('empty 502: a message shown again right after OK is not lost to the fade-out',
      await page.evaluate((m) => Boolean(window.__e2e.confirmation(m)), LOGIN_ERROR));
    await s.disarm(page);
    await s.dismiss(page, LOGIN_ERROR);

    // 15. A locked account at page load: loginToken answers 404 (injected — the contract's answer for a locked account,
    //     HOP-DONG-DANG-NHAP.md §1). The client tells why on a usable logged-out lobby: the intro had stayed up for good
    //     behind the modal, with the minigames and the jackpot open (round 4).
    if (!(await s.endStoredLogin(page, 'interrupted page load'))) return;
    if (!(await s.signIn(page, 'locked page load'))) return;
    await s.arm(page, 'locked-load');
    const locked = (route) => {
      const request = route.request();
      if (request.method() === 'POST' && (request.postData() || '').includes('"command":"loginToken"')) {
        rec.injected.add(request);
        return route.fulfill({
          status: 200,
          contentType: 'application/json; charset=utf-8',
          body: JSON.stringify({ status: 404, data: { message: LOCKED } }),
        });
      }
      return route.fallback();
    };
    await page.route('**/id', locked);
    await page.reload({ waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    const lockedShown = LOCKED.split(/ - |\. /).join(String.fromCharCode(10));   // LobbyViewController loginCompleted 404
    const lockedOut = (m) => {
      const st = window.__e2e.state();
      return st.lobbyReady && Boolean(window.__e2e.confirmation(m)) && !st.loadingShown && !st.loggedIn && !st.introUp
        && !st.minigamesOpen && !st.jackpotShown;
    };
    const told15 = await waitFor(page, lockedOut, lockedShown, BOOT_TIMEOUT_MS)
      && await sleep(STILL_AFTER_MS).then(() => page.evaluate(lockedOut, lockedShown));
    rec.step('locked page load: loginToken answered 404 (injected)', rec.idCalls.some((c) => c.command === 'loginToken' && c.status === 404));
    rec.step('locked page load: the player told why, intro gone, no loading screen, no minigames or jackpot, lobby logged out',
      told15, await state(page).catch((e) => firstLine(e)));
    await page.unroute('**/id', locked);
    await s.disarm(page);
    if (!told15) return;
    await s.dismiss(page, lockedShown);

    // 20. §5.1 (client patch #3) and risk P4-R5. A gamehost restart closes both sockets of a logged-in page (1012; closed
    //     here from the page, as the restart closes them): each comes back logged in 0.5-2.5 s later — not up to 10 s
    //     later through the ping loop — one new socket per path, the lobby as it was, nothing shown (20a); and again at
    //     once, the new login having re-armed it (20b). An outage — every opening refused, as while a gamehost is down — is
    //     left to the ping loop: no storm of reconnects, and both sockets back once it ends (20c). A tab return right
    //     after a drop: one new socket per path, not one per thing that reconnects (20d). Before 16: from 16 the login ends.
    if (!(await s.signIn(page, 'quick reconnect'))) return;
    const both20 = [lobbySocket, cfg.miniSocket];
    if (!rec.step('quick reconnect: both sockets logged in', await waitFor(page, (paths) => paths.every((p) => window.__e2eLiveSockets(p) === 1),
      both20, STEP_TIMEOUT_MS), await s.liveDetail(page))) return;
    // Both sockets closed — with a tab return in the same instant if asked — then, once each path has a new socket logged
    // in (or waitMs passed) and every reconnect timer is spent: what each path opened since.
    const dropBoth20 = async (tabReturn, waitMs) => {
      const closed = await page.evaluate(({ paths, withTabReturn }) => {
        const at = Date.now();
        const opened = paths.map((p) => window.__e2eOpenedOn(p));
        const counts = paths.map((p) => window.__e2eCloseSockets(p));
        if (withTabReturn) {
          window.__e2e.lobby().time = Date.now() - 5000;
          cc.game.emit(cc.Game.EVENT_SHOW);
        }
        return { at, opened, counts };
      }, { paths: both20, withTabReturn: tabReturn });
      await waitFor(page, ({ paths, since }) => paths.every((p) => window.__e2eSocketsSince(p, since).some((x) => x.loggedInMs !== null)),
        { paths: both20, since: closed.at }, waitMs);
      await sleep(RECONNECT_TIMERS_SPENT_MS);
      const after = await page.evaluate(({ paths, since }) => paths.map((p) => ({ path: p, opened: window.__e2eOpenedOn(p),
        sockets: window.__e2eSocketsSince(p, since) })), { paths: both20, since: closed.at });
      return {
        closed: closed.counts,
        after,
        firstLogIns: after.map((p) => p.sockets.find((x) => x.loggedInMs !== null)?.loggedInMs ?? null),
        newSockets: after.map((p, i) => p.opened - closed.opened[i]),
      };
    };
    const asItWas20 = async () => await loggedInLobby(page, cfg, STEP_TIMEOUT_MS) && page.evaluate(() => !window.__e2e.state().loadingShown
      && !window.__e2e.components('CommonPopup').some((c) => c.IsOpening()));

    await s.arm(page, 'quick-reconnect');
    for (const round of ['', ' again']) {
      const r = await dropBoth20(false, QUICK_RECONNECT_WITHIN_MS + 2_000);
      rec.step(`quick reconnect${round}: both sockets of the page closed, as a gamehost restart closes them`, r.closed.every((n) => n === 1), r.closed);
      rec.step(`quick reconnect${round}: a new lobby socket and a new minigame socket logged in, ${QUICK_RECONNECT_FROM_MS}-${QUICK_RECONNECT_WITHIN_MS} ms after the close`,
        r.firstLogIns.every((ms) => ms !== null && ms >= QUICK_RECONNECT_FROM_MS && ms <= QUICK_RECONNECT_WITHIN_MS), r.after);
      rec.step(`quick reconnect${round}: one new socket per path (no orphan, no second reconnect)`, r.newSockets.every((n) => n === 1), r.after);
      rec.step(`quick reconnect${round}: the lobby as it was, nothing shown`, await asItWas20(), await state(page));
    }
    await s.disarm(page);

    await s.arm(page, 'outage');
    const outage20 = await page.evaluate((paths) => {
      sessionStorage.setItem('__e2eRefuseOpen', JSON.stringify(paths));
      return { opened: paths.map((p) => window.__e2eOpenedOn(p)), closed: paths.map((p) => window.__e2eCloseSockets(p)) };
    }, both20);
    await sleep(OUTAGE_MS);
    const during20 = await page.evaluate((paths) => {
      const opened = paths.map((p) => window.__e2eOpenedOn(p));
      sessionStorage.removeItem('__e2eRefuseOpen');
      return { opened, liftedAt: Date.now() };
    }, both20);
    const attempts20 = during20.opened.map((n, i) => n - outage20.opened[i]);
    // The minigame's too (review P4.6 round 1, D3: recorded, never bounded — a storm of its own passed).
    rec.step(`outage: while every opening is refused, the lobby reconnects at the ping loop's pace (1-${OUTAGE_MAX_LOBBY_OPENINGS} in ${OUTAGE_MS / 1000} s) and the minigame (1-${OUTAGE_MAX_MINIGAME_OPENINGS}), not in a storm`,
      outage20.closed.every((n) => n === 1) && attempts20[0] >= 1 && attempts20[0] <= OUTAGE_MAX_LOBBY_OPENINGS
        && attempts20[1] >= 1 && attempts20[1] <= OUTAGE_MAX_MINIGAME_OPENINGS,
      { closed: outage20.closed, lobbyOpenings: attempts20[0], minigameOpenings: attempts20[1] });
    const back20 = await waitFor(page, ({ paths, since }) => paths.every((p) => window.__e2eSocketsSince(p, since).some((x) => x.loggedInMs !== null)),
      { paths: both20, since: during20.liftedAt }, PING_LOOP_BACK_WITHIN_MS);
    rec.step(`outage: once openings are served again, both sockets back within ${PING_LOOP_BACK_WITHIN_MS / 1000} s, the lobby as it was`,
      back20 && await asItWas20(), await state(page));
    await s.disarm(page);

    await s.arm(page, 'tab-return-drop');
    const returned20 = await dropBoth20(true, STEP_TIMEOUT_MS);
    rec.step('tab return after a drop: both sockets closed', returned20.closed.every((n) => n === 1), returned20.closed);
    rec.step('tab return after a drop: one new socket per path, logged in',
      returned20.newSockets.every((n) => n === 1) && returned20.firstLogIns.every((ms) => ms !== null), returned20.after);
    rec.step('tab return after a drop: the lobby as it was, nothing shown', await asItWas20(), await state(page));
    await s.disarm(page);

    // 20e. The minigame's own quick reconnect (review P4.6 round 1, D3): its socket alone drops. In 20a-b both drop, and the
    //      lobby's reconnect re-logs the minigame too (MiniSocketLogin): a minigame half gone passed there.
    await s.arm(page, 'minigame-drop');
    const mini20 = await page.evaluate((paths) => ({ at: Date.now(), opened: paths.map((p) => window.__e2eOpenedOn(p)), closed: window.__e2eCloseSockets(paths[1]) }), both20);
    await waitFor(page, ({ p, since }) => window.__e2eSocketsSince(p, since).some((x) => x.loggedInMs !== null),
      { p: cfg.miniSocket, since: mini20.at }, QUICK_RECONNECT_WITHIN_MS + 2_000);
    await sleep(RECONNECT_TIMERS_SPENT_MS);
    const miniAfter20 = await page.evaluate(({ paths, since }) => paths.map((p) => ({ opened: window.__e2eOpenedOn(p), sockets: window.__e2eSocketsSince(p, since) })),
      { paths: both20, since: mini20.at });
    const miniFirst20 = miniAfter20[1].sockets.find((x) => x.loggedInMs !== null)?.loggedInMs ?? null;
    rec.step(`minigame drop: only the minigame socket closed; a new one logged in ${QUICK_RECONNECT_FROM_MS}-${QUICK_RECONNECT_WITHIN_MS} ms later, no new lobby socket`,
      mini20.closed === 1 && miniFirst20 !== null && miniFirst20 >= QUICK_RECONNECT_FROM_MS && miniFirst20 <= QUICK_RECONNECT_WITHIN_MS
        && miniAfter20[1].opened - mini20.opened[1] === 1 && miniAfter20[0].opened - mini20.opened[0] === 0, miniAfter20);
    rec.step('minigame drop: the lobby as it was, nothing shown', await asItWas20(), await state(page));
    await s.disarm(page);

    // 20f. The ping loop counts from the quick reconnect (review P4.6 round 1, D4): a LogIn that takes long — here a socket
    //      that opens dead, its LogIn never answered — is not closed by a loop still counting from the last pong, which
    //      opened a second attempt where one was meant. The loop is restarted on a pong first, so the drop comes
    //      SLOW_LOGIN_CLOSE_AFTER_PONG_MS after it: counted from it, the loop reconnects 6 s after the drop.
    await s.arm(page, 'slow-quick-reconnect');
    await page.evaluate(() => {
      const handler = window.__e2e.cls('GameNetworkReconnectHandler').getInstance();
      handler.checkConnection(handler.pingID + 1, 0);
    });
    await sleep(SLOW_LOGIN_CLOSE_AFTER_PONG_MS);
    await s.deadOnOpen(page, [lobbySocket]);
    const slow20 = await page.evaluate((p) => ({ at: Date.now(), opened: window.__e2eOpenedOn(p), closed: window.__e2eCloseSockets(p) }), lobbySocket);
    await sleep(SLOW_LOGIN_WINDOW_MS);
    const slowOpened20 = (await page.evaluate((p) => window.__e2eOpenedOn(p), lobbySocket)) - slow20.opened;
    await s.deadOnOpen(page, []);
    rec.step(`slow quick reconnect: its LogIn unanswered, one lobby socket opened in ${SLOW_LOGIN_WINDOW_MS / 1000} s — the ping loop counts from it, not from the last pong`,
      slow20.closed === 1 && slowOpened20 === 1, `${slowOpened20} socket(s)`);
    const slowBack20 = await waitFor(page, ({ p, since }) => window.__e2eSocketsSince(p, since).some((x) => x.loggedInMs !== null),
      { p: lobbySocket, since: slow20.at }, PING_LOOP_BACK_WITHIN_MS);
    rec.step('slow quick reconnect: the ping loop takes over, the lobby as it was', slowBack20 && await asItWas20(), await state(page));
    await s.disarm(page);

    // 20g. Not while the page is hidden (review P4.6 round 1, D2): the engine pauses with it, and a drop is left to the tab
    //      return. Reconnected in hidden tabs, the tabs of one login past the server's 16 sockets (places, the oldest closed
    //      logged in or not) evicted one another for good.
    await s.arm(page, 'hidden-drop');
    await s.hideTab(page);
    const hidden20 = await page.evaluate((paths) => ({ at: Date.now(), opened: paths.map((p) => window.__e2eOpenedOn(p)), closed: paths.map((p) => window.__e2eCloseSockets(p)) }), both20);
    await sleep(HIDDEN_FOR_MS);
    const hiddenOpened20 = await page.evaluate(({ paths, opened }) => paths.map((p, i) => window.__e2eOpenedOn(p) - opened[i]),
      { paths: both20, opened: hidden20.opened });
    rec.step(`hidden tab: both sockets closed while hidden, and none opened in ${HIDDEN_FOR_MS / 1000} s`,
      hidden20.closed.every((n) => n === 1) && hiddenOpened20.every((n) => n === 0), { closed: hidden20.closed, opened: hiddenOpened20 });
    await s.showTab(page);
    const shownBack20 = await waitFor(page, ({ paths, since }) => paths.every((p) => window.__e2eSocketsSince(p, since).some((x) => x.loggedInMs !== null)),
      { paths: both20, since: hidden20.at }, STEP_TIMEOUT_MS);
    rec.step('hidden tab: shown again, both sockets back, the lobby as it was', shownBack20 && await asItWas20(), await state(page));
    await s.disarm(page);

    // 21. §5.1 (client patch #3): init() never replaces a socket still connecting. Two logins in a row on a closed socket —
    //     the lobby's re-login and a reconnect, together — opened two, the first an orphan that never logged in (the
    //     server closed it at 60 s). Each path's own login entry is called twice in a row right after its socket closed —
    //     CLOSED, its close event run, so its own reconnect is armed (a socket still CLOSING passed for gone before, and the
    //     logins could run first: review P4.6 round 1, D5); that reconnect, due 0.5-2.5 s later, must find it replaced and
    //     add none.
    await s.arm(page, 'double-init');
    for (const [label, socketPath, entry] of [['minigame', cfg.miniSocket, 'minigame'], ['lobby', lobbySocket, 'lobby']]) {
      const before21 = await page.evaluate((p) => window.__e2eOpenedOn(p), socketPath);
      await page.evaluate((p) => window.__e2eCloseSockets(p), socketPath);
      await waitFor(page, (p) => window.__e2eUnclosed(p) === 0, socketPath, STEP_TIMEOUT_MS);
      const since21 = await page.evaluate(({ p, which }) => {
        const at = Date.now();
        if (which === 'minigame') {
          const root = window.__e2e.cls('CCMiniGameRoot').getInstance();
          root.login();
          root.login();
        } else {
          window.__e2e.gpm().login();
          window.__e2e.gpm().login();
        }
        return at;
      }, { p: socketPath, which: entry });
      await waitFor(page, ({ p, since }) => window.__e2eSocketsSince(p, since).some((x) => x.loggedInMs !== null),
        { p: socketPath, since: since21 }, STEP_TIMEOUT_MS);
      await sleep(RECONNECT_TIMERS_SPENT_MS);
      const after21 = await page.evaluate(({ p, since }) => ({ opened: window.__e2eOpenedOn(p), sockets: window.__e2eSocketsSince(p, since) }),
        { p: socketPath, since: since21 });
      rec.step(`double init: two logins in a row open one ${label} socket, which logs in`,
        after21.opened - before21 === 1 && after21.sockets.length === 1 && after21.sockets[0].loggedInMs !== null, after21);
    }
    rec.step('double init: the lobby as it was', await loggedInLobby(page, cfg, STEP_TIMEOUT_MS), await state(page));
    await s.disarm(page);

    // 16. V3: another device signs in to the same account. This one is told by the server within KICK_WITHIN_MS
    //     ([2,true,4]: its login was replaced, §4.5.1) and says so (C1); the server holds the login revoked (loginToken
    //     401); a reload shows the login screen; the other device is not disturbed.
    if (!(await s.signIn(page, 'two devices'))) return;
    device = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block' });
    await attach(device, rec);
    const pageD = await device.newPage();
    const pageDId = rec.pageIds.get(pageD);
    if (!(await s.boot(pageD, 'two devices (device 2)'))) return;
    const frames16 = rec.frames.length;
    const loginsBefore16 = rec.idCalls.filter((c) => c.command === 'login').length;
    if (!(await s.signIn(pageD, 'two devices (device 2)'))) return;
    const login16 = (await recorded(() => rec.idCalls.filter((c) => c.command === 'login').slice(loginsBefore16)))[0];
    const out16 = await waitFor(page, (m) => {
      const st = window.__e2e.state();
      return !st.loggedIn && !st.loadingShown && window.__e2e.toast() === m;
    }, OTHER_DEVICE, STEP_TIMEOUT_MS);
    const kicks16 = logOutsSince(rec, pageA, frames16);
    const kick16Ms = kicks16.length > 0 && login16 ? kicks16[0].atMs - login16.atMs : null;
    rec.step(`two devices: told by the server ([2,true,4]) within ${KICK_WITHIN_MS} ms of the other device's sign-in`,
      kicks16.length === 1 && logOutReason(kicks16[0]) === 4 && kick16Ms !== null && kick16Ms <= KICK_WITHIN_MS,
      { kicks: kicks16.map(logOutReason), kickMs: kick16Ms });
    const live16 = await s.liveSockets(page);
    rec.step(`two devices: logged out, "${OTHER_DEVICE}" shown, its sockets closed`, out16 && live16 === 0,
      { loggedInOpen: live16, open: await s.liveDetail(page), state: await state(page) });
    const replaced16 = await page.evaluate(async () => {
      const response = await fetch('/id', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json; charset=utf-8' },
        body: JSON.stringify({ command: 'loginToken', refreshToken: localStorage.getItem('refresh_token') }),
        credentials: 'omit',
      });
      return (await response.json()).status;
    });
    rec.step('two devices: the replaced login is revoked on the server (loginToken answered 401)', replaced16 === 401, `status ${replaced16}`);
    await sleep(STILL_AFTER_MS);
    rec.step('two devices: the other device not disturbed (still logged in, no LogOut on its sockets)',
      await loggedInLobby(pageD, cfg, STEP_TIMEOUT_MS) && logOutsSince(rec, pageDId, frames16).length === 0, await state(pageD));
    const loginTokensBefore16 = rec.idCalls.filter((c) => c.command === 'loginToken').length;
    await page.reload({ waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    const loginScreen16 = await waitFor(page, () => {
      const st = window.__e2e && window.__e2e.state();
      return st && st.lobbyReady && !st.loggedIn;
    }, null, BOOT_TIMEOUT_MS) && await sleep(STILL_AFTER_MS).then(() => page.evaluate(() => !window.__e2e.state().loggedIn));
    rec.step('two devices: a reload shows the login screen, no auto-login tried',
      loginScreen16 && rec.idCalls.filter((c) => c.command === 'loginToken').length === loginTokensBefore16,
      await state(page).catch((e) => firstLine(e)));
    if (!loginScreen16) return;

    // 17. V6: this device is offline — its sockets dead both ways — while the other signs in again. Back online, its ping
    //     loop reconnects: the socket opens (no 401, §4.5.6) and its LogIn is refused with the reason (D3-a); the lobby
    //     logged out (§5.2), the player told why — and one socket opened, not one every 10 s with the loading screen
    //     flickering (C10). Its sockets open dead until the other device has signed in: the reconnect must not come first.
    if (!(await s.signIn(page, 'offline device'))) return;
    await s.arm(page, 'offline-device');
    await s.deadOnOpen(page, [lobbySocket, cfg.miniSocket]);
    const killed17 = await s.kill(page, 'offline-device');
    rec.step('offline device: its lobby socket went dead', killed17 === 1, `${killed17} socket(s)`);
    await s.kill(page, 'offline-device', cfg.miniSocket);
    if (!(await s.signIn(pageD, 'offline device (device 2)'))) return;
    const openedBefore17 = await page.evaluate((p) => window.__e2eOpenedOn(p), lobbySocket);
    await s.deadOnOpen(page, []);
    const backAt17 = Date.now();
    const refused17 = await waitFor(page, (m) => {
      const st = window.__e2e.state();
      return Boolean(window.__e2e.confirmation(m)) && !st.loggedIn && !st.loadingShown;
    }, LOGGED_IN_ELSEWHERE, RECONNECT_TIMEOUT_MS);
    await sleep(REOPENINGS_OVER_MS - (Date.now() - backAt17));
    const opened17 = (await page.evaluate((p) => window.__e2eOpenedOn(p), lobbySocket)) - openedBefore17;
    rec.step(`offline device: back online, one lobby socket opened in ${REOPENINGS_OVER_MS / 1000} s — not one every 10 s`,
      opened17 === 1, `${opened17} socket(s)`);
    rec.step(`offline device: its LogIn refused with "${LOGGED_IN_ELSEWHERE}", the lobby logged out, no loading screen`,
      refused17, await state(page));
    await s.disarm(page);
    if (!refused17) return;
    await s.dismiss(page, LOGGED_IN_ELSEWHERE);

    // 17b. The same on a card game's table list, the lobby scene gone (review P4.6 round 1, D1): the lobby view's
    //      isLoggedIn() decided, and it is not there. A lobby socket that drops comes back at once (5.1); a device back
    //      online whose re-login is refused is logged out with the reason (5.2) — before, nothing told it, it looked logged
    //      in, and its next action (quick play) waited for good behind the loading screen.
    if (!(await s.signIn(page, 'table list offline'))) return;
    await page.evaluate((gid) => window.__e2e.lobby().playGame(gid, false), POKER);
    if (!rec.step('table list offline: Poker opened on its table list, the lobby scene gone',
      await waitFor(page, () => Boolean(window.__e2e.component('TableListView')) && !window.__e2e.lobby(), null, BOOT_TIMEOUT_MS))) return;
    await s.arm(page, 'table-list-drop');
    const drop17b = await page.evaluate((p) => ({ at: Date.now(), closed: window.__e2eCloseSockets(p) }), lobbySocket);
    await waitFor(page, ({ p, since }) => window.__e2eSocketsSince(p, since).some((x) => x.loggedInMs !== null),
      { p: lobbySocket, since: drop17b.at }, QUICK_RECONNECT_WITHIN_MS + 2_000);
    const after17b = await page.evaluate(({ p, since }) => window.__e2eSocketsSince(p, since), { p: lobbySocket, since: drop17b.at });
    const firstLogIn17b = after17b.find((x) => x.loggedInMs !== null)?.loggedInMs ?? null;
    rec.step(`table list offline: a dropped lobby socket is back logged in ${QUICK_RECONNECT_FROM_MS}-${QUICK_RECONNECT_WITHIN_MS} ms later, on the table list`,
      drop17b.closed === 1 && firstLogIn17b !== null && firstLogIn17b >= QUICK_RECONNECT_FROM_MS && firstLogIn17b <= QUICK_RECONNECT_WITHIN_MS
        && await page.evaluate(() => Boolean(window.__e2e.component('TableListView'))), after17b);
    await s.disarm(page);
    await s.arm(page, 'table-list-offline');
    await s.deadOnOpen(page, [lobbySocket, cfg.miniSocket]);
    const killed17b = await s.kill(page, 'table-list-offline');
    await s.kill(page, 'table-list-offline', cfg.miniSocket);
    if (!rec.step('table list offline: its lobby socket went dead', killed17b === 1, `${killed17b} socket(s)`)) return;
    if (!(await s.signIn(pageD, 'table list offline (device 2)'))) return;
    await s.deadOnOpen(page, []);
    const backAt17b = Date.now();
    const refused17b = await waitFor(page, (m) => {
      const st = window.__e2e.state();
      return Boolean(window.__e2e.lobby()) && !st.loggedIn && !st.loadingShown && window.__e2e.toast() === m;
    }, LOGGED_IN_ELSEWHERE, RECONNECT_TIMEOUT_MS + LOBBY_RELOAD_MS);
    const waitedMs17b = Date.now() - backAt17b;
    rec.step(`table list offline: back online, its LogIn refused: on the lobby logged out, "${LOGGED_IN_ELSEWHERE}" shown, no loading screen, no socket left`,
      refused17b && (await s.liveSockets(page)) === 0,
      { waitedMs: waitedMs17b, state: await state(page).catch((e) => firstLine(e)), toast: await page.evaluate(() => window.__e2e.toast()), open: await s.liveDetail(page) });
    await s.disarm(page);
    if (!refused17b) return;

    // 18. V7: the bus listener is killed — by its name, again each time it comes back, for BUS_OUTAGE_SECONDS — while the
    //     other device signs in: the event is lost. Every reconnection sweeps at once (resync), so this device is told
    //     within RESYNC_WITHIN_MS of the listener's return — often during the outage already, at one of its brief
    //     reconnections — not at the next periodic sweep (up to 30 s later). The outage must be real: the listener came
    //     back during it and was killed again.
    if (!(await s.signIn(page, 'bus outage'))) return;
    await s.arm(page, 'bus-outage');
    const frames18 = rec.frames.length;
    const outage18 = await hostHook(cfg, { op: 'bus-outage', seconds: BUS_OUTAGE_SECONDS }, 30_000);
    if (!rec.step('bus outage: the host killed the bus listener', outage18.ok === true, outage18)) return;
    await sleep(500);
    const status18 = await s.restSignIn(pageD);
    rec.step('bus outage: the other device signed in meanwhile (login answered status 0)', status18 === 0, `status ${status18}`);
    const back18 = await hostHook(cfg, { op: 'bus-back' }, 60_000);
    if (!rec.step('bus outage: the listener is back (LISTEN again), after coming back and being killed again during the outage',
      back18.ok === true && Number.isFinite(back18.listenedAtMs) && back18.killedDuringOutage >= 2, back18)) return;
    const kicks18 = await recorded(() => logOutsSince(rec, pageA, frames18), 40_000);
    const kick18AfterMs = kicks18.length > 0 ? rec.startedAt + kicks18[0].atMs - back18.listenedAtMs : null;
    rec.step(`bus outage: told ([2,true,4]) within ${RESYNC_WITHIN_MS} ms of the listener's return`,
      kicks18.length === 1 && logOutReason(kicks18[0]) === 4 && kick18AfterMs !== null && kick18AfterMs <= RESYNC_WITHIN_MS,
      { kicks: kicks18.map(logOutReason), afterReturnMs: kick18AfterMs });
    // A recorded step: it was a bare wait that returned silently, and the run passed without step 19 (review P4.6 round 4).
    const out18 = await waitFor(page, () => !window.__e2e.state().loggedIn, null, STEP_TIMEOUT_MS);
    if (!rec.step('bus outage: the page logged out after the kick', out18, out18 ? null : await state(page).catch((e) => firstLine(e)))) return;
    await s.disarm(page);

    // 19. V5: an administrator locks the account with SQL — no event at all. Within one sweep this device is told
    //     ([2,true,1]) and says so (C1). The login's signature, offered again on a minigame socket, is refused: locked
    //     (D3-d). Last step: the account stays locked.
    if (!(await s.signIn(page, 'admin lock'))) return;
    await s.arm(page, 'admin-lock');
    await device.close().catch(() => {});
    // Kept in the harness's memory only, never written: live credentials until the lock.
    const held19 = await page.evaluate(() => {
      const config = window.__e2e.cls('GameConfigManager');
      return { wsToken: config.wsToken, signature: config.signature };
    });
    const frames19 = rec.frames.length;
    const lockedAtMs = rec.now();
    const lock19 = await hostHook(cfg, { op: 'lock-player', username: cfg.username }, 30_000);
    if (!rec.step('admin lock: the account locked with SQL, no event', lock19.ok === true && lock19.locked === 1, lock19)) return;
    const kicks19 = await recorded(() => logOutsSince(rec, pageA, frames19), SWEEP_WITHIN_MS + 5_000);
    const kick19Ms = kicks19.length > 0 ? kicks19[0].atMs - lockedAtMs : null;
    rec.step(`admin lock: told by the server ([2,true,1]) within ${SWEEP_WITHIN_MS} ms — one sweep`,
      kicks19.length === 1 && logOutReason(kicks19[0]) === 1 && kick19Ms !== null && kick19Ms <= SWEEP_WITHIN_MS,
      { kicks: kicks19.map(logOutReason), kickMs: kick19Ms });
    const out19 = await waitFor(page, (m) => {
      const st = window.__e2e.state();
      return Boolean(window.__e2e.confirmation(m)) && !st.loggedIn;
    }, REMOVED, STEP_TIMEOUT_MS);
    const live19 = await s.liveSockets(page);
    rec.step(`admin lock: logged out, "${REMOVED}" shown, its sockets closed`, out19 && live19 === 0,
      { loggedInOpen: live19, open: await s.liveDetail(page), state: await state(page) });
    const probe19 = await probeMiniGameLogIn(cfg, held19.wsToken, held19.signature);
    let probed19 = null;
    try { probed19 = JSON.parse(probe19.frame); } catch { probed19 = null; }
    rec.step(`admin lock: the signature offered again on a minigame socket is refused with "${ACCOUNT_LOCKED}"`,
      JSON.stringify(probed19) === JSON.stringify([1, false, 0, '', '', ACCOUNT_LOCKED]), probe19.frame ?? probe19.error);
    if (out19) await s.dismiss(page, REMOVED);
    await s.disarm(page);

    facts.finalState = await state(page).catch((e) => firstLine(e));
    await page.screenshot({ path: path.join(cfg.artifactsDir, 'end.png') }).catch(() => {});
    facts.reachedEnd = true;
  } finally {
    await endLastLogin(rec, page).catch(() => {});
    if (device) await device.close().catch(() => {});
    await browser.close().catch(() => {});
  }
}

function finalChecks(cfg, rec) {
  const lobbyFrames = rec.frames.filter((f) => f.path === cfg.lobbySocket);
  const socketFrames = rec.frames.filter((f) => f.path.startsWith('/ws/'));
  rec.step(`codec: the lobby socket is ${cfg.lobbySocket} and carried frames`, lobbyFrames.length >= 6, `${lobbyFrames.length} frames`);
  rec.step(`codec: every socket frame is ${cfg.codec === 'json' ? 'text' : 'binary'}`,
    socketFrames.length > 0 && socketFrames.every((f) => f.binary === (cfg.codec === 'msgpack')),
    `${socketFrames.filter((f) => f.binary).length} binary / ${socketFrames.filter((f) => !f.binary).length} text`);
  rec.step('/id never answered a body status 500 (the client would loop refreshing)', rec.idCalls.length > 0
    && rec.idCalls.every((c) => c.status !== 500), `${rec.idCalls.length} /id calls`);
  const pageHost = new URL(cfg.baseUrl).host;
  const foreignSockets = rec.sockets.filter((socket) => socket.host !== pageHost);
  rec.step('one origin only', rec.foreign.length === 0 && foreignSockets.length === 0, [...rec.foreign, ...foreignSockets].slice(0, 5));
  rec.step('no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5));
  rec.step('no CSP violation', rec.cspEvents.length === 0, rec.cspEvents.slice(0, 5));
  rec.step('no uncaught page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 5));
  // Each channel proven alive before what it carries is trusted (review P4.6 round 5: both were dead in every run).
  // Every page's own: one page's canary vouched for every other page and the second device (review P4.6 round 6).
  const watched = new Set(rec.watchReports.filter((r) => r.installed).map((r) => r.page));
  const sang = new Set(rec.console.filter((m) => m.text.includes(CONSOLE_CANARY)).map((m) => m.page));
  rec.step("the page's console reaches the recorder (its canary heard)", sang.size > 0 && [...watched].every((page) => sang.has(page)),
    { pagesWatched: [...watched], pagesHeard: [...sang], messages: rec.console.length });
  // And the other way: a page that sang has a watch that reported — a page sings only after its watch tried to, so one
  // heard with no report has a dead binding, its sweeps and component errors unseen (review P4.6 round 7).
  rec.step('the page watch reports to the recorder (installed)', watched.size > 0 && [...sang].every((page) => watched.has(page)),
    { reports: rec.watchReports.length, pagesWatched: [...watched], pagesHeard: [...sang] });
  const swallowed = rec.console.filter((m) => m.text.includes(SWALLOWED_LISTENER_ERROR));
  rec.step('no event-listener error swallowed by the engine', swallowed.length === 0, swallowed.slice(0, 5));
  const thrown = rec.watchReports.filter((r) => r.thrown);
  rec.step('no component error caught by the engine', thrown.length === 0, thrown.slice(0, 5));
  const sweeps = rec.watchReports.filter((r) => r.sweep);
  rec.step('no code removed every show/hide listener of the page', sweeps.length === 0, sweeps.slice(0, 5));
}

async function main() {
  const cfg = readConfig();
  if (cfg.error) {
    console.error(`misconfiguration: ${cfg.error}`);
    process.exit(2);
  }
  await fs.mkdir(cfg.artifactsDir, { recursive: true });
  console.log(`login-flow ${cfg.pageUrl} codec=${cfg.codec} mutation=${cfg.mutation} user=${cfg.username}`);
  const rec = new Recorder(cfg);
  const facts = {};
  let harnessError = null;
  try {
    await run(cfg, rec, facts);
  } catch (e) {
    harnessError = firstLine(e);
    rec.step('harness ran to the end', false, harnessError);
  }
  // No return before the last step passes a run, however it returned: one without a failed step before it skipped every
  // later step unseen (review P4.6 round 4).
  rec.step('the run reached its last step', facts.reachedEnd === true, facts.reachedEnd ? null : 'returned before it');
  finalChecks(cfg, rec);
  const passed = rec.steps.length > 0 && rec.steps.every((st) => st.ok);
  const summary = {
    verdict: passed ? 'PASS' : 'FAIL', baseUrl: cfg.baseUrl, codec: cfg.codec, mutation: cfg.mutation,
    username: cfg.username, displayName: cfg.displayName, steps: rec.steps, idCalls: rec.idCalls, sockets: rec.sockets,
    failedSteps: rec.steps.filter((st) => !st.ok).map((st) => st.name), harnessError, facts,
  };
  const lines = (items) => items.map((x) => JSON.stringify(x)).join('\n') + '\n';
  await fs.writeFile(path.join(cfg.artifactsDir, 'summary.json'), `${JSON.stringify(summary, null, 2)}\n`);
  await fs.writeFile(path.join(cfg.artifactsDir, 'frames.jsonl'), lines(rec.frames));
  await fs.writeFile(path.join(cfg.artifactsDir, 'console.jsonl'), lines(rec.console));
  console.log(`${summary.verdict}: ${rec.steps.filter((st) => st.ok).length}/${rec.steps.length} checks · user ${cfg.username} · artifacts ${cfg.artifactsDir}`);
  process.exit(passed ? 0 : 1);
}

main();
