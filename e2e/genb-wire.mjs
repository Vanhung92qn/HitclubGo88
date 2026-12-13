#!/usr/bin/env node
// The gen B portal's server path WITHOUT a browser (B6, for a client build that cannot log in yet — Go88's 41bdc9a8 lacks its patch 11,
// docs/cong/go88/VA-CLIENT.md): the requests the patched client makes, in its order, on the site e2e/genb-local.mjs makes, every one with the
// site's Origin as the browser sends it (docs/cong/go88/HOP-DONG-DANG-NHAP.md §1.5, §2.4–§2.7, §3, §4.2):
//   1. the profile (<profile path>?key=<now>), JSON, every URL on the site, both sockets with the subprotocol
//   2. POST /api/user/auth with no Content-Type, as GameHTTPManager sends it: a captcha, its PNG 200 x 50
//   3. POST /api/user/login (JSON) with that captcha's answer, read from the test database: session_id, token, token2
//   4. GET /api/user/verify?token=<session_id>&fg=…: the same session; POST /api/pay/safe-load with X-TOKEN: the safe in the ledger
//   5. /ws/card and /ws/mini opened with ["jwt", token2], LogIn with the token: accepted; cmd 100 (the ledger's balances), 104 and a 317
//      of cmd 100's balances on the card socket, none on the minigame's
//   6. a transfer in the ledger (the worker's e2e-transfer): cmd 317 with the ledger's balances; cmd 310 asked and answered alike
//   7. LogOut on the card socket, then POST /api/user/logout with X-TOKEN: the login revoked as signed out; the session check now 401
// Nothing prints a token, a password, a handle or an answer: they live in this process's variables alone.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';

const env = process.env;
const cfg = {
  base: env.BASE_URL,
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
if (Object.values(cfg).some((v) => !v)) {
  console.error('genb-wire.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
const origin = new URL(cfg.base).origin;
const host = new URL(cfg.base).host;
// The site's name is the browser's (mapped to 127.0.0.1, genb-local.mjs): node connects to the address, the Origin still the site's.
const address = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
function ledger() {
  const rows = Object.fromEntries(query(`SELECT kind, balance FROM ledger.account WHERE owner_id = ${playerId} AND kind IN (1, 2)`).split('\n').map((l) => l.split('|')));
  return { gold: Number(rows[1]), safe: Number(rows[2]) };
}
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);

const steps = [];
class StepFailed extends Error {}
function step(name, ok, detail) {
  steps.push({ name, ok, detail: detail ?? null });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
  if (!ok) throw new StepFailed(name);
}

// The site's answers: HTTP status and the JSON body (or null). The site's certificate is trusted through NODE_EXTRA_CA_CERTS (genb-local).
async function call(method, pathAndQuery, { body, json = false, xToken } = {}) {
  const headers = { Origin: origin };
  if (json) headers['Content-Type'] = 'application/json';
  if (xToken) headers['X-TOKEN'] = xToken;
  const response = await fetch(`${address.origin}${pathAndQuery}`, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
  let parsed = null;
  try {
    parsed = await response.json();
  } catch {
    parsed = null;
  }
  return { http: response.status, body: parsed };
}
const summary = (r) => ({ http: r.http, status: r.body?.status ?? null, code: r.body?.code ?? null, data: Array.isArray(r.body?.data) ? r.body.data.length : null });

// A socket of the site as the web build opens it (WebSocketConnecter: subprotocol ["jwt", token2]), its text frames queued.
function open(pathname, handle) {
  return new Promise((resolve, reject) => {
    const socket = new WebSocket(`wss://${address.host}${pathname}`, { protocols: ['jwt', handle], headers: { Origin: origin } });
    const frames = [];
    const waiters = [];
    socket.addEventListener('message', (e) => {
      const frame = typeof e.data === 'string' ? JSON.parse(e.data) : { binary: true };
      frames.push(frame);
      waiters.splice(0).forEach((w) => w());
    });
    socket.addEventListener('close', (e) => {
      socket.closedWith = e.code;
      waiters.splice(0).forEach((w) => w());
    });
    socket.addEventListener('open', () => resolve({
      socket,
      protocol: socket.protocol,
      send: (frame) => socket.send(JSON.stringify(frame)),
      // The next frame after `from` that passes `test`, or null after the timeout.
      async next(test, timeoutMs = 15_000, from = 0) {
        const deadline = Date.now() + timeoutMs;
        for (;;) {
          const found = frames.slice(from).find(test);
          if (found) return found;
          if (Date.now() > deadline || socket.closedWith !== undefined) return null;
          await new Promise((r) => {
            waiters.push(r);
            setTimeout(r, 250);
          });
        }
      },
      frames,
    }));
    socket.addEventListener('error', () => reject(new Error(`the socket ${pathname} did not open`)));
  });
}
const cmd = (c) => (f) => Array.isArray(f) && f[0] === 5 && f[1]?.cmd === c;
const balancesOf = (f) => (f ? { gold: f[1].As?.gold, safe: f[1].As?.safe, vip: f[1].As?.vip, chip: f[1].As?.chip } : null);

async function main() {
  // 1. The profile.
  const profile = await call('GET', `${cfg.profilePath}?key=${Date.now()}`);
  const urls = [];
  const walk = (v) => (Array.isArray(v) ? v.forEach(walk) : v && typeof v === 'object' ? Object.values(v).forEach(walk) : typeof v === 'string' && /^(https?|wss?):\/\//.test(v) && urls.push(v));
  walk(profile.body);
  const user = profile.body?.user ?? {};
  step('the profile: JSON, every URL on the site, both sockets with the subprotocol', profile.http === 200 && urls.length > 0 && urls.every((u) => new URL(u).host === host)
    && profile.body.server_vg?.card_game?.isSubProtocol === true && profile.body.server_vg?.mini_game?.isSubProtocol === true, { urls: urls.length });
  const pathOf = (url) => new URL(url).pathname;

  // 2. The captcha, asked as GameHTTPManager asks it before a login: a body with no Content-Type.
  const auth = await call('POST', pathOf(user.auth_url), { body: { fg_id: crypto.randomBytes(16).toString('hex') } });
  const png = Buffer.from(String(auth.body?.c?.b64 ?? ''), 'base64');
  const size = png.length > 24 && png.toString('latin1', 12, 16) === 'IHDR' ? { width: png.readUInt32BE(16), height: png.readUInt32BE(20) } : null;
  const captchaToken = auth.body?.c?.token;
  step('a captcha: auth 1, a token, a PNG 200 x 50', auth.http === 200 && auth.body?.auth === 1 && typeof captchaToken === 'string' && size?.width === 200 && size.height === 50, { size });

  // 3. The login with its answer.
  const fg = crypto.randomBytes(16).toString('hex');
  const login = await call('POST', pathOf(user.login_url), {
    json: true,
    body: { username: cfg.username, password: cfg.password, app_id: profile.body.app_info?.app_id, os: 'Android', device: 'Phone', browser: 'Chrome', fg, version: '3.26.0', bunleid: '', token: captchaToken, captcha: answerOf(captchaToken) },
  });
  const session = login.body?.data?.[0] ?? {};
  step('login with the captcha: OK, session_id, token and token2', login.http === 200 && login.body?.status === 'OK' && login.body?.code === 200
    && [session.session_id, session.token, session.token2].every((v) => typeof v === 'string' && v.length > 0) && session.username === cfg.username, summary(login));

  // 4. The session check and the safe.
  const verify = await call('GET', `${pathOf(user.verify_token_url)}?token=${encodeURIComponent(session.session_id)}&fg=${fg}`);
  step('the session check: the same session, a new signature, the same handle', verify.http === 200 && verify.body?.status === 'OK'
    && verify.body.data?.[0]?.session_id === session.session_id && verify.body.data[0].token2 === session.token2 && typeof verify.body.data[0].token === 'string', summary(verify));
  const before = ledger();
  const safeLoad = await call('POST', pathOf(profile.body.pay.urls.postSafeLoad), { xToken: session.session_id });
  step('safe-load with X-TOKEN: the safe in the ledger', safeLoad.http === 200 && safeLoad.body?.status === 'OK' && safeLoad.body.data?.[0]?.extra_balance === before.safe,
    { ...summary(safeLoad), ledgerSafe: before.safe });

  // 5. The two sockets.
  const card = await open(pathOf(profile.body.server_vg.card_game.uri), session.token2);
  const mini = await open(pathOf(profile.body.server_vg.mini_game.uri), session.token2);
  step('both sockets open with the subprotocol jwt', card.protocol === 'jwt' && mini.protocol === 'jwt', { card: card.protocol, mini: mini.protocol });
  card.send([1, 'Simms', '', '', { agentId: '1', accessToken: session.token, reconnect: false }]);
  mini.send([1, 'MiniGame', '', '', { agentId: '1', accessToken: verify.body.data[0].token, reconnect: false }]);
  const cardIn = await card.next((f) => Array.isArray(f) && f[0] === 1);
  const userInfo = await card.next(cmd(100));
  const news = await card.next(cmd(104));
  // The LogIn's own 317, cmd 100's very balances: the one the client replays when a mini slot stops (WCH:364; GPM:1001-1006).
  const loginPush = await card.next(cmd(317));
  step('the card socket: LogIn accepted, cmd 100 with the ledger\'s balances, cmd 104, then cmd 317 of the same balances', cardIn?.[1] === true && JSON.stringify(balancesOf(userInfo)) === JSON.stringify({ ...before, vip: 0, chip: 0 })
    && String(userInfo[1].id) === playerId && userInfo[1].uid === playerId && Array.isArray(userInfo[1].bcm) && Boolean(news)
    && JSON.stringify(balancesOf(loginPush)) === JSON.stringify(balancesOf(userInfo)), { cmd100: balancesOf(userInfo), ledger: before, news: Boolean(news), cmd317: balancesOf(loginPush) });
  const miniIn = await mini.next((f) => Array.isArray(f) && f[0] === 1);
  await new Promise((r) => setTimeout(r, 1_000));
  step('the minigame socket: LogIn accepted, no cmd 100 or 104 on it', miniIn?.[1] === true && !mini.frames.some((f) => cmd(100)(f) || cmd(104)(f)));

  // 6. Money moved in the ledger: 317; then 310 asked.
  let from = card.frames.length;
  const moved = spawnSync('dotnet', [cfg.workerDll, 'e2e-transfer', cfg.username, 'to-safe', '1000', `genb-wire-${cfg.portal}-${Date.now()}`], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh' },
  });
  if (moved.status !== 0) throw new Error(`e2e-transfer (${moved.status}): ${moved.stdout} ${moved.stderr}`);
  const after = ledger();
  const pushed = await card.next(cmd(317), 15_000, from);
  step('a ledger transfer: cmd 317 with the ledger\'s balances', after.gold === before.gold - 1_000 && JSON.stringify(balancesOf(pushed)) === JSON.stringify({ ...after, vip: 0, chip: 0 }),
    { cmd317: balancesOf(pushed), ledger: after });
  from = card.frames.length;
  card.send([6, 'Simms', 'channelPlugin', { cmd: 310 }]);
  const answered = await card.next(cmd(310), 15_000, from);
  step('cmd 310: answered with the ledger\'s balances', JSON.stringify(balancesOf(answered)) === JSON.stringify({ ...after, vip: 0, chip: 0 }), { cmd310: balancesOf(answered) });

  // 7. Out: LogOut on the card socket (CardGameCommonRequest.sendLogout), then the REST logout (MiniGameNode).
  const loginId = query(`SELECT id FROM identity.login WHERE player_id = ${playerId} AND revoked_at IS NULL`);
  from = card.frames.length;
  card.send([2, 'Simms']);
  const loggedOutFrame = await card.next((f) => Array.isArray(f) && f[0] === 2, 10_000, from);
  const logout = await call('POST', pathOf(user.logout_url), { xToken: session.session_id });
  const reason = query(`SELECT revoke_reason FROM identity.login WHERE id = ${loginId}`);
  const verifyAfter = await call('GET', `${pathOf(user.verify_token_url)}?token=${encodeURIComponent(session.session_id)}&fg=${fg}`);
  step('logged out: LogOut answered, /api/user/logout OK, the login revoked as signed out, the session check 401', Boolean(loggedOutFrame) && logout.http === 200
    && logout.body?.code === 200 && reason === '1' && verifyAfter.http === 200 && verifyAfter.body?.code === 401 && verifyAfter.body.data?.length === 0,
  { logout: summary(logout), revokeReason: reason, verifyAfter: summary(verifyAfter) });
  card.socket.close();
  mini.socket.close();
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  if (!(error instanceof StepFailed)) console.log(`FAIL the script stopped: ${String(error?.message ?? error).slice(0, 400)}`);
}
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-wire.json`), JSON.stringify({ portal: cfg.portal, ok, steps }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-wire`);
process.exit(ok ? 0 : 1);
