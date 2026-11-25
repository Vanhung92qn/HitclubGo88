#!/usr/bin/env node
// Runs e2e/phone-flow.mjs on this machine (docs/THIET-KE-XAC-MINH-SDT.md §10; nothing leaves it): a database of its own on the test cluster, migrated by the
// real migrator, the real API, game host, worker and admin host, and in front of them what Caddy does on the VPS (deploy/caddy/Caddyfile): the client's
// static files with its bundles' alias, the API's paths, the game host's paths and sockets, the admin's own origin. In place of Telegram, a fake Bot API
// of its own on 127.0.0.1 (started before the hosts): the worker's bot polls it, the API sends the unlink code to it, and the flow reads the codes the bot
// "sent" from it and hands it the contact a player shares.
// Once the flow is over:
//   - every host's log is read: each must hold a line it surely writes (proof it was read), and none may hold the bot's token, its secret part alone, or
//     "bot<id>" (the token's place in a Bot API URL) — only counts are printed, never a line that matched;
//   - the worker's own reconciliation of the books (dotnet Platform.Worker.dll reconcile) must find them clean.
// Nothing here is the VPS's, and no real token is ever used: the one below is made up, and only the fake knows it.
//
// Environment:
//   E2E_ADMIN_PG        libpq URL of the cluster's admin role (the test cluster's: it creates and drops one database)
//   E2E_APP_PASSWORD    the runtime role's password on that cluster (the migrator sets it: on the test cluster, the one the test fixture sets)
//   E2E_BACKOFFICE_PASSWORD  likewise the admin host's role
//   E2E_ARTIFACTS_DIR   the hosts' logs and the flow's artifacts (required: keep them out of the repo)
//   E2E_CLIENT_ROOT     a web build of the client (default C:/SourceCode/Client/build/web-mobile: the phone popups are the client's own)
//   E2E_PSQL            psql (default C:/pg-test/pgsql/bin/psql.exe)
//   E2E_PYTHON          python (default on the PATH): the release tool makes the files of a release the server owns
//   E2E_OPENSSL         openssl (default on the PATH): the site's throwaway certificate; the API refuses anything but https, as on the VPS
//   E2E_KEEP            1: leave the hosts running at the end of the flow, for a person to look at it
// The game host and the admin host run with their sign-up closed, the API's open for the flow to sign up; the admin host behind an https origin of its own
// (its cookies are __Host-), its SPA from backend/src/Platform.Admin/web/dist (npm run build first), an admin bootstrapped with a password and TOTP made for
// the run: the flow sets the bot's token and turns it on on its page. The admin host, the API and the worker share one TELEGRAM_BOT_KEY made for the run
// (the admin seals the token with it, the other two open it); the game host never gets it.
import { spawn, spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import https from 'node:https';
import net from 'node:net';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const backend = path.join(here, '..', 'backend');
const psql = process.env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe';
const adminUrl = process.env.E2E_ADMIN_PG;
const appPassword = process.env.E2E_APP_PASSWORD;
const backofficePassword = process.env.E2E_BACKOFFICE_PASSWORD;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
const clientRoot = process.env.E2E_CLIENT_ROOT ?? 'C:/SourceCode/Client/build/web-mobile';
if (!adminUrl || !appPassword || !backofficePassword || !artifacts) {
  console.error('E2E_ADMIN_PG, E2E_APP_PASSWORD, E2E_BACKOFFICE_PASSWORD and E2E_ARTIFACTS_DIR are required');
  process.exit(2);
}

const DATABASE = 'phone_e2e';
const SITE_PORT = 18660;
const API_PORT = 18661;
const HOST_PORT = 18662;
// The worker serves its health too: on Kestrel's default port (5000) it dies at its start when something else holds it. Its own port, and the run fails
// when any host stops before the flow is over.
const WORKER_PORT = 18663;
// The admin host and the https origin in front of it.
const ADMIN_PORT = 18664;
const ADMIN_SITE_PORT = 18665;
// The fake Bot API.
const TELEGRAM_PORT = 18666;

// ---- The fake bot. Made up: 123456789 is the bot's id, the rest its secret part. The flow pastes it on the admin page; no host may ever write it down.
const BOT_TOKEN = '123456789:AAEe2etokene2etokene2etokene2etoken_';
const BOT = { id: 123456789, is_bot: true, username: 'phone_e2e_bot' };
// What the logs must never hold: the token, its secret part alone, and the token's place in a Bot API URL.
const SECRETS = [
  ['the token', BOT_TOKEN],
  ['its secret part', BOT_TOKEN.slice(BOT_TOKEN.indexOf(':') + 1)],
  ['"bot<id>"', `bot${BOT.id}`],
];

// The number the flow links (0912345678; 84912345678 in the database, +84912345678 in the contact): its nine last digits are in each form.
const PLAYER_NUMBER = '912345678';

const admin = new URL(adminUrl);
const adminAt = (database) => {
  const url = new URL(adminUrl);
  url.pathname = `/${database}`;
  return url.toString();
};
const sql = (database, statement) => {
  const run = spawnSync(psql, [adminAt(database), '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql ${statement}: ${run.stderr}`);
  return run.stdout.trim();
};

const connection = (user, password) =>
  `Host=${admin.hostname};Port=${admin.port};Database=${DATABASE};Username=${user};Password=${password};GSS Encryption Mode=Disable`;

const SITE = `https://127.0.0.1:${SITE_PORT}`;
const TELEGRAM = `http://127.0.0.1:${TELEGRAM_PORT}/`;
// One key for the run, never written anywhere but these processes' environment.
const botKey = crypto.randomBytes(32).toString('hex');
const telegramEnv = { Telegram__BotKey: botKey, Telegram__ApiBase: TELEGRAM };
const common = {
  Platform__PublicOrigin: SITE,
  BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh',
  Identity__SignupGrant: '10000000',
  ASPNETCORE_ENVIRONMENT: 'Production',
  DOTNET_ENVIRONMENT: 'Production',
  TaiXiu__Bots__Enabled: 'false',
  TaiXiu__Bots__ChatEnabled: 'false',
  NO_COLOR: '1',
};
// Whatever this shell holds of the bot is not the run's: the game host must not get a key, the others get the run's.
const inherited = Object.fromEntries(Object.entries(process.env).filter(([name]) => !/^Telegram__/i.test(name)));
const appEnv = { ...inherited, ...common, ConnectionStrings__Platform: connection('platform_app', appPassword) };

const dll = (project) => path.join(backend, 'src', project, 'bin', 'Debug', 'net10.0', `${project}.dll`);
const children = [];
const logs = artifacts;
fs.mkdirSync(logs, { recursive: true });
let stopping = false;
const stoppedEarly = [];
function start(project, env) {
  const out = fs.openSync(path.join(logs, `${project}.log`), 'w');
  const child = spawn('dotnet', [dll(project)], { env, cwd: path.dirname(dll(project)), stdio: ['ignore', out, out] });
  children.push(child);
  child.on('exit', (code) => {
    console.log(`${project} exited ${code}`);
    if (!stopping) stoppedEarly.push(`${project} (${code})`);
  });
  return child;
}
const stopAll = () => {
  stopping = true;
  children.forEach((child) => child.kill());
};

// ---- The fake Bot API (docs/THIET-KE-XAC-MINH-SDT.md §10), as backend/tests/Platform.Identity.Tests/FakeTelegram.cs: POST /bot<token>/<method> for
// getMe, getUpdates (a long poll over the updates the flow queues, honouring offset and timeout), sendMessage (recorded) and deleteWebhook. Any token but
// BOT_TOKEN is 401. The path is cut by hand, not matched on a "bot{token}" template. The flow's own doors, under /_control/, never show the token:
//   POST /_control/queue     an update (JSON) for the next getUpdates
//   GET  /_control/messages  what the bot sent: {seq, at, chat_id, text, parse_mode, reply_markup}
//   GET  /_control/calls     how many calls each method got, with the good token and with another
const telegram = (() => {
  const updates = [];
  const messages = [];
  const calls = {};
  let polling = 0;
  const reply = (response, status, body) => {
    response.writeHead(status, { 'content-type': 'application/json' });
    response.end(JSON.stringify(body));
  };
  const bodyOf = (request) => new Promise((resolve) => {
    const chunks = [];
    request.on('data', (chunk) => chunks.push(chunk));
    request.on('end', () => {
      const text = Buffer.concat(chunks).toString('utf8');
      try {
        resolve(text ? JSON.parse(text) : {});
      } catch {
        resolve(null);
      }
    });
    request.on('error', () => resolve(null));
  });
  const count = (method, good) => {
    const c = calls[method] ?? (calls[method] = { good: 0, other: 0, atMs: [] });
    if (good) {
      c.good += 1;
      c.atMs.push(Date.now());
    } else {
      c.other += 1;
    }
  };

  async function poll(request, body) {
    const offset = Number(body.offset ?? 0);
    const until = Date.now() + Math.max(0, Number(body.timeout ?? 0)) * 1000;
    // Updates before the offset are confirmed: Telegram forgets them.
    for (let i = updates.length - 1; i >= 0; i--) if (updates[i].update_id < offset) updates.splice(i, 1);
    let gone = false;
    request.on('close', () => { gone = true; });
    polling += 1;
    try {
      for (;;) {
        const ready = updates.filter((u) => u.update_id >= offset).sort((a, b) => a.update_id - b.update_id);
        if (ready.length > 0 || Date.now() >= until || gone) return ready;
        await new Promise((resolve) => setTimeout(resolve, 50));
      }
    } finally {
      polling -= 1;
    }
  }

  const server = http.createServer(async (request, response) => {
    const url = new URL(request.url, 'http://x');
    if (url.pathname.startsWith('/_control/')) {
      if (request.method === 'POST' && url.pathname === '/_control/queue') {
        const update = await bodyOf(request);
        if (!update || !Number.isInteger(update.update_id)) return reply(response, 400, { ok: false });
        updates.push(update);
        return reply(response, 200, { ok: true, queued: updates.length });
      }
      if (request.method === 'GET' && url.pathname === '/_control/messages') return reply(response, 200, messages);
      if (request.method === 'GET' && url.pathname === '/_control/calls') {
        return reply(response, 200, Object.fromEntries(Object.entries(calls).map(([m, c]) => [m, { good: c.good, other: c.other, firstAt: c.atMs[0] ?? null }])));
      }
      return reply(response, 404, { ok: false });
    }

    // "/bot<token>/<method>": two segments, the first one "bot" and the token.
    const segments = url.pathname.split('/');
    if (request.method !== 'POST' || segments.length !== 3 || segments[0] !== '' || !segments[1].startsWith('bot')) {
      return reply(response, 404, { ok: false, error_code: 404, description: 'Not Found' });
    }
    let token;
    try {
      token = decodeURIComponent(segments[1].slice('bot'.length));
    } catch {
      token = '';
    }
    const method = segments[2];
    const body = await bodyOf(request);
    const good = token === BOT_TOKEN;
    count(method, good);
    if (!good) return reply(response, 401, { ok: false, error_code: 401, description: 'Unauthorized' });
    if (body === null) return reply(response, 400, { ok: false, error_code: 400, description: 'Bad Request: the body is not JSON' });
    switch (method) {
      case 'getMe':
        return reply(response, 200, { ok: true, result: BOT });
      case 'getUpdates': {
        const ready = await poll(request, body);
        if (!response.destroyed) reply(response, 200, { ok: true, result: ready });
        return undefined;
      }
      case 'sendMessage': {
        const seq = messages.length + 1;
        messages.push({ seq, at: Date.now(), chat_id: body.chat_id, text: body.text, parse_mode: body.parse_mode ?? null, reply_markup: body.reply_markup ?? null });
        return reply(response, 200, { ok: true, result: { message_id: seq, chat: { id: body.chat_id, type: 'private' }, date: Math.floor(Date.now() / 1000), text: body.text } });
      }
      case 'deleteWebhook':
        return reply(response, 200, { ok: true, result: true });
      default:
        return reply(response, 404, { ok: false, error_code: 404, description: 'Not Found: method not found' });
    }
  });
  return { server, polling: () => polling };
})();
await new Promise((resolve, reject) => {
  telegram.server.once('error', reject);
  telegram.server.listen(TELEGRAM_PORT, '127.0.0.1', resolve);
});

// ---- The database.
sql('postgres', `DROP DATABASE IF EXISTS ${DATABASE} WITH (FORCE)`);
sql('postgres', `CREATE DATABASE ${DATABASE}`);
// The migrator logs every command, between 34 KB and over 1 MB a run: past spawnSync's default 1 MiB, node kills it halfway (ENOBUFS).
const HOST_OUTPUT_LIMIT = 64 * 1024 * 1024;
const migrated = spawnSync('dotnet', [dll('Platform.Migrator')], {
  encoding: 'utf8',
  maxBuffer: HOST_OUTPUT_LIMIT,
  cwd: path.dirname(dll('Platform.Migrator')),
  env: {
    ...inherited,
    ...common,
    ConnectionStrings__Platform: `Host=${admin.hostname};Port=${admin.port};Database=${DATABASE};Username=${decodeURIComponent(admin.username)};Password=${decodeURIComponent(admin.password)};GSS Encryption Mode=Disable`,
    Database__AppRolePassword: appPassword,
    Database__BackofficeRolePassword: backofficePassword,
  },
});
if (migrated.status !== 0) {
  console.error('the migrator failed', { status: migrated.status, signal: migrated.signal, error: migrated.error?.code }, migrated.stdout.slice(-2000), migrated.stderr.slice(-2000));
  process.exit(1);
}
// The bot's row as V490 leaves it: off, no token.
const row = sql(DATABASE, 'SELECT NOT enabled AND token_sealed IS NULL FROM identity.telegram_bot');
if (row !== 't') throw new Error(`identity.telegram_bot is not off and without a token (${row})`);

// ---- The hosts. The key goes to the API, the worker and the admin host; never to the game host.
start('Platform.Api', { ...appEnv, ...telegramEnv, ASPNETCORE_URLS: `http://127.0.0.1:${API_PORT}` });
start('Platform.GameHost', { ...appEnv, ASPNETCORE_URLS: `http://127.0.0.1:${HOST_PORT}`, Identity__RegistrationOpen: 'false' });
start('Platform.Worker', { ...appEnv, ...telegramEnv, ASPNETCORE_URLS: `http://127.0.0.1:${WORKER_PORT}` });

// ---- The admin host: its own role, a TOTP key and an admin made for this run alone, never written anywhere but this process.
const adminUser = 'phoneadmin';
const adminPassword = crypto.randomBytes(18).toString('base64url');
const webroot = path.join(backend, 'src', 'Platform.Admin', 'web', 'dist');
if (!fs.existsSync(path.join(webroot, 'index.html'))) throw new Error(`no admin SPA at ${webroot}: npm run build there first`);
const adminEnv = {
  ...inherited,
  ...common,
  ...telegramEnv,
  ConnectionStrings__Platform: connection('backoffice_app', backofficePassword),
  Admin__TotpKey: crypto.randomBytes(32).toString('hex'),
  Identity__RegistrationOpen: 'false',
  ASPNETCORE_WEBROOT: webroot,
};
const bootstrapped = spawnSync('dotnet', [dll('Platform.Admin'), '--bootstrap-admin', adminUser, 'Phone Admin'], {
  input: `${adminPassword}\n`, encoding: 'utf8', cwd: path.dirname(dll('Platform.Admin')), env: adminEnv, maxBuffer: HOST_OUTPUT_LIMIT,
});
const otpauth = (bootstrapped.stdout ?? '').split(/\r?\n/).find((line) => line.startsWith('otpauth://')) ?? '';
if (bootstrapped.status !== 0 || !otpauth) throw new Error(`the admin bootstrap failed (${bootstrapped.status}): ${(bootstrapped.stderr ?? '').slice(-800)}`);
start('Platform.Admin', { ...adminEnv, ASPNETCORE_URLS: `http://127.0.0.1:${ADMIN_PORT}` });

// ---- What Caddy does.
const TYPES = {
  '.html': 'text/html', '.js': 'text/javascript', '.json': 'application/json', '.css': 'text/css', '.png': 'image/png', '.jpg': 'image/jpeg', '.webp': 'image/webp',
  '.wasm': 'application/wasm', '.bin': 'application/octet-stream', '.cconb': 'application/octet-stream', '.txt': 'text/plain', '.mp3': 'audio/mpeg', '.ttf': 'font/ttf',
};
const toApi = (pathname) => pathname === '/id' || pathname.startsWith('/id/') || pathname.startsWith('/gw/') || pathname.startsWith('/api100/') || pathname.startsWith('/health/');
const toHost = (pathname) => pathname.startsWith('/ws/') || pathname.startsWith('/socket.io/') || pathname.startsWith('/cc30/') || pathname.startsWith('/lode/') || pathname.startsWith('/lodesieutoc/');
const portOf = (pathname) => (toApi(pathname) ? API_PORT : HOST_PORT);

// The files of a release the SERVER layout owns, by the release tool's own code (tools/client_release.py): the web config, the bundles' versions, the avatars.
const owned = path.join(logs, 'server-owned');
const generated = spawnSync(process.env.E2E_PYTHON ?? 'python', ['-B', '-c', `
import os, sys
sys.path.insert(0, sys.argv[1])
import client_release as c
build, client, out = sys.argv[2], sys.argv[3], sys.argv[4]
template = open(os.path.join(client, 'swebv363.template.json'), 'rb').read()
games = open(os.path.join(client, 'available-games.json'), 'rb').read()
files = {c.WEB_CONFIG_PATH: c.generate_web_config(template, games), c.BUNDLE_CONFIG_PATH: c.generate_bundle_config(build), c.DEFAULT_BANNER_PATH: c.placeholder_png()}
files.update(c.generate_avatars(build))
for name, data in files.items():
    target = os.path.join(out, *name.split('/'))
    os.makedirs(os.path.dirname(target), exist_ok=True)
    open(target, 'wb').write(data)
`, path.join(here, '..', 'tools'), clientRoot, path.join(here, '..', 'deploy', 'client'), owned], { encoding: 'utf8' });
if (generated.status !== 0) throw new Error(`the server's files of the release: ${generated.stderr}`);

const key = path.join(logs, 'site.key');
const certificate = path.join(logs, 'site.crt');
const made = spawnSync(process.env.E2E_OPENSSL ?? 'openssl', ['req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '2', '-subj', '/CN=127.0.0.1', '-addext', 'subjectAltName=IP:127.0.0.1', '-keyout', key, '-out', certificate], { encoding: 'utf8' });
if (made.status !== 0) throw new Error(`openssl: ${made.stderr}`);

const site = https.createServer({ key: fs.readFileSync(key), cert: fs.readFileSync(certificate) }, (request, response) => {
  const pathname = decodeURIComponent(new URL(request.url, 'http://x').pathname).replace(/\/{2,}/g, '/');
  if (toApi(pathname) || toHost(pathname)) {
    const proxied = http.request({ host: '127.0.0.1', port: portOf(pathname), path: request.url, method: request.method, headers: request.headers }, (answer) => {
      response.writeHead(answer.statusCode, answer.headers);
      answer.pipe(response);
    });
    proxied.on('error', () => {
      response.writeHead(502);
      response.end();
    });
    request.pipe(proxied);
    return;
  }

  const bundle = /^\/rs\/bundles\/([A-Za-z0-9_-]+)-[0-9a-f]{32}\/(.+)$/.exec(pathname);
  const relative = bundle ? `assets/${bundle[1]}/${bundle[2]}` : pathname === '/' ? 'index.html' : pathname.slice(1);
  const inOwned = path.join(owned, relative);
  const file = fs.existsSync(inOwned) && fs.statSync(inOwned).isFile() ? inOwned : path.join(clientRoot, relative);
  if (!path.resolve(file).startsWith(path.resolve(clientRoot)) && !path.resolve(file).startsWith(path.resolve(owned))) {
    response.writeHead(403);
    response.end();
    return;
  }

  fs.readFile(file, (error, body) => {
    if (error) {
      response.writeHead(404);
      response.end();
      return;
    }

    response.writeHead(200, { 'content-type': TYPES[path.extname(file)] ?? 'application/octet-stream' });
    response.end(body);
  });
});
site.on('upgrade', (request, socket, head) => {
  const pathname = new URL(request.url, 'http://x').pathname;
  const upstream = net.connect(portOf(pathname), '127.0.0.1', () => {
    upstream.write(`${request.method} ${request.url} HTTP/1.1\r\n${Object.entries(request.headers).map(([k, v]) => `${k}: ${v}`).join('\r\n')}\r\n\r\n`);
    upstream.write(head);
    socket.pipe(upstream);
    upstream.pipe(socket);
  });
  upstream.on('error', () => socket.destroy());
  socket.on('error', () => upstream.destroy());
});
await new Promise((resolve) => site.listen(SITE_PORT, '127.0.0.1', resolve));

// The admin's own origin, as Caddy gives it one on the VPS: every path to the admin host, told it came over https.
const adminSite = https.createServer({ key: fs.readFileSync(key), cert: fs.readFileSync(certificate) }, (request, response) => {
  const proxied = http.request(
    { host: '127.0.0.1', port: ADMIN_PORT, path: request.url, method: request.method, headers: { ...request.headers, 'x-forwarded-proto': 'https', 'x-forwarded-for': '127.0.0.1' } },
    (answer) => {
      response.writeHead(answer.statusCode, answer.headers);
      answer.pipe(response);
    });
  proxied.on('error', () => {
    response.writeHead(502);
    response.end();
  });
  request.pipe(proxied);
});
await new Promise((resolve) => adminSite.listen(ADMIN_SITE_PORT, '127.0.0.1', resolve));

async function ready(port, pathname) {
  for (let i = 0; i < 240; i++) {
    const code = await new Promise((resolve) => {
      const ask = http.get({ host: '127.0.0.1', port, path: pathname, timeout: 2_000 }, (answer) => {
        answer.resume();
        resolve(answer.statusCode);
      });
      ask.on('error', () => resolve(0));
      ask.on('timeout', () => {
        ask.destroy();
        resolve(0);
      });
    });
    if (code === 200) return true;
    await new Promise((resolve) => setTimeout(resolve, 500));
  }
  return false;
}

// ---- The logs: each host's must hold a line it surely writes (or "nothing found" proves nothing), and none may hold the token. Only counts are printed.
const KNOWN = {
  'Platform.Api.log': `Now listening on: http://127.0.0.1:${API_PORT}`,
  'Platform.GameHost.log': `Now listening on: http://127.0.0.1:${HOST_PORT}`,
  // The worker checked the token the admin set (TelegramPlayerBotService.Checked): the very call that carried it in its URL.
  'Platform.Worker.log': `checked: @${BOT.username}`,
  'Platform.Admin.log': `Now listening on: http://127.0.0.1:${ADMIN_PORT}`,
};
// What the flow saw that a host's log must not hold either (V492): each start code getOTPCode gave, and the part before the @ of each email
// registered. Read from the flow's own record (calls.json): at least one start code and one email, or the scan proves nothing about them.
function flowSecrets() {
  let calls = [];
  try {
    calls = JSON.parse(fs.readFileSync(path.join(logs, 'calls.json'), 'utf8'));
  } catch {
    calls = [];
  }
  const starts = [...new Set(calls.map((c) => c.body?.data?.telegramStart).filter((s) => typeof s === 'string' && s.length === 32))];
  const emails = [...new Set(calls.filter((c) => c.command === 'registerEmail').map((c) => String(c.query?.email ?? '').trim().split('@')[0]).filter((s) => s.length >= 6))];
  console.log(`${starts.length > 0 && emails.length > 0 ? 'ok  ' : 'FAIL'} the flow's record names ${starts.length} start code(s) and ${emails.length} email(s) to look for`);
  return { seen: starts.length > 0 && emails.length > 0, secrets: [...starts.map((s) => ['a start code', s]), ...emails.map((e) => ['an email', e])] };
}

function scanLogs() {
  const flow = flowSecrets();
  let clean = flow.seen;
  const names = fs.readdirSync(logs).filter((name) => /\.(log|txt|json)$/.test(name));
  for (const name of Object.keys(KNOWN)) if (!names.includes(name)) names.push(name);
  for (const name of names.sort()) {
    const file = path.join(logs, name);
    const text = fs.existsSync(file) ? fs.readFileSync(file, 'utf8') : '';
    const lines = text.split(/\r?\n/);
    // A host's log holds no number, no start code and no email either (docs/THIET-KE-XAC-MINH-SDT.md §10, §2.8, §2.9); the flow's own records
    // do, and may.
    const secrets = KNOWN[name] === undefined ? SECRETS : [...SECRETS, ['the number', PLAYER_NUMBER], ...flow.secrets];
    const hits = secrets.map(([what, secret]) => [what, lines.filter((line) => line.includes(secret)).length]);
    const known = KNOWN[name] === undefined ? null : lines.some((line) => line.includes(KNOWN[name]));
    const tokenFree = hits.every(([, n]) => n === 0);
    const ok = tokenFree && known !== false;
    if (!ok) clean = false;
    console.log(`${ok ? 'ok  ' : 'FAIL'} log ${name}: ${lines.length} lines${known === null ? '' : `, known line ${known ? 'found' : 'MISSING'}`}, ${hits.map(([what, n]) => `${what} ${n}`).join(', ')}`);
  }
  return clean;
}

let code = 1;
if (!await ready(API_PORT, '/health/live') || !await ready(HOST_PORT, '/health/live') || !await ready(WORKER_PORT, '/health/live')) {
  console.error(`a host did not come up: see ${logs}`);
} else {
  const flowEnv = { ...inherited, BASE_URL: `${SITE}/`, E2E_PG: adminAt(DATABASE), E2E_PSQL: psql, E2E_TELEGRAM_FAKE: TELEGRAM };
  if (await ready(ADMIN_PORT, '/health/live')) {
    const flow = spawn('node', [path.join(here, 'phone-flow.mjs')], {
      stdio: 'inherit',
      cwd: here,
      env: {
        ...flowEnv,
        E2E_ADMIN_URL: `https://127.0.0.1:${ADMIN_SITE_PORT}/`,
        E2E_ADMIN_USER: adminUser,
        E2E_ADMIN_PASSWORD: adminPassword,
        E2E_ADMIN_OTPAUTH: otpauth,
        // The fake token, for the flow to paste on the admin page as a person does.
        E2E_BOT_TOKEN: BOT_TOKEN,
      },
    });
    code = await new Promise((resolve) => flow.on('exit', resolve));
  } else {
    console.error(`FAIL the admin host did not come up: see ${logs}`);
  }

  // The books, as the worker's job reads them: nothing here moves money, so they must simply be as clean as they started.
  const reconciled = spawnSync('dotnet', [dll('Platform.Worker'), 'reconcile'], { encoding: 'utf8', maxBuffer: HOST_OUTPUT_LIMIT, cwd: path.dirname(dll('Platform.Worker')), env: appEnv });
  fs.writeFileSync(path.join(logs, 'reconcile.txt'), `${reconciled.stdout ?? ''}\n${reconciled.stderr ?? ''}`);
  console.log(`${reconciled.status === 0 ? 'ok  ' : 'FAIL'} the worker's reconciliation: ${(reconciled.stdout ?? '').trim().slice(0, 300)}`);
  if (reconciled.status !== 0) code = 1;
}

if (stoppedEarly.length > 0) {
  console.error(`FAIL a host stopped before the flow was over: ${stoppedEarly.join(', ')} — see ${logs}`);
  code = 1;
}

if (process.env.E2E_KEEP === '1') {
  if (!scanLogs()) code = 1;
  console.log(`hosts left running at ${SITE}/ (the flow's result: ${code === 0 ? 'PASS' : 'FAIL'})`);
} else {
  stopAll();
  // The hosts' last lines reach their files before they are read.
  await new Promise((resolve) => setTimeout(resolve, 1_000));
  if (!scanLogs()) code = 1;
  site.close();
  adminSite.close();
  telegram.server.closeAllConnections();
  telegram.server.close();
  console.log(`${code === 0 ? 'PASS' : 'FAIL'} phone e2e — ${logs}`);
  process.exit(code);
}
