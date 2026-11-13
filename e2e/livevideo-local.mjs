#!/usr/bin/env node
// Runs e2e/livevideo-flow.mjs on this machine (client patch #39, docs/VA-CLIENT.md; nothing leaves it) — e2e/taixiulive-local.mjs's harness
// (Tài Xỉu Live's lane; that file is left as it is) with what the video needs besides it: a SECOND https site on another origin
// (https://localhost:<port>, its own throwaway certificate) standing for the operator's player page, and a video ticket for Tài Xỉu Live (305)
// in the vault whose page is that stub — what the worker's broker stores on production (the operator's page, absolute). The stub page
// records what it is told (postMessage) and whether its document may autoplay (document.featurePolicy): the iframe's allow attribute, seen
// from inside the frame. Another origin, because a same-origin frame may autoplay without the attribute (the policy's default is 'self').
//
// Environment:
//   E2E_ADMIN_PG, E2E_APP_PASSWORD, E2E_BACKOFFICE_PASSWORD, E2E_ARTIFACTS_DIR, E2E_PSQL, E2E_PYTHON, E2E_OPENSSL, E2E_KEEP   as taixiulive-local.mjs
//   E2E_CLIENT_ROOT     the web build of client patch #39 (default H:/client-live-core-2/build/web-mobile; read only)
//   E2E_MUTATE          a mutation for the checks: JSON [{file, from, to}] — each file (a path under the build, e.g.
//                       assets/base/index.<hash>.js) is served with `from` replaced by `to`; `from` must be in it exactly once, or the run fails
//                       (no mutation that does not apply). The build itself is never written. "@<path>": the JSON is in that file
//                       (a shell may rewrite backslashes in an environment variable).
import { spawn, spawnSync } from 'node:child_process';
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
const clientRoot = process.env.E2E_CLIENT_ROOT ?? 'H:/client-live-core-2/build/web-mobile';
if (!adminUrl || !appPassword || !backofficePassword || !artifacts) {
  console.error('E2E_ADMIN_PG, E2E_APP_PASSWORD, E2E_BACKOFFICE_PASSWORD and E2E_ARTIFACTS_DIR are required');
  process.exit(2);
}

// The mutation, checked before anything starts: each `from` exactly once in its file.
const mutateSpec = process.env.E2E_MUTATE ?? '[]';
const mutations = JSON.parse(mutateSpec.startsWith('@') ? fs.readFileSync(mutateSpec.slice(1), 'utf8') : mutateSpec);
for (const m of mutations) {
  const body = fs.readFileSync(path.join(clientRoot, m.file), 'utf8');
  const count = body.split(m.from).length - 1;
  if (count !== 1) {
    console.error(`the mutation does not apply: ${JSON.stringify(m.from)} is ${count} times in ${m.file}`);
    process.exit(2);
  }
}

const DATABASE = 'livevideo_e2e';
const SITE_PORT = 18370;
const API_PORT = 18371;
const HOST_PORT = 18372;
const WORKER_PORT = 18373;
const STUB_PORT = 18374;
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
const STUB = `https://localhost:${STUB_PORT}`;
const common = {
  Platform__PublicOrigin: SITE,
  BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh',
  Identity__SignupGrant: '10000000',
  ASPNETCORE_ENVIRONMENT: 'Production',
  DOTNET_ENVIRONMENT: 'Production',
  TaiXiu__Bots__Enabled: 'false',
  TaiXiu__Bots__ChatEnabled: 'false',
  TaiXiuLive__Bots__Enabled: 'false',
  TaiXiuLive__Bots__ChatEnabled: 'false',
  NO_COLOR: '1',
};
const appEnv = { ...process.env, ...common, ConnectionStrings__Platform: connection('platform_app', appPassword) };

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

// ---- The database.
sql('postgres', `DROP DATABASE IF EXISTS ${DATABASE} WITH (FORCE)`);
sql('postgres', `CREATE DATABASE ${DATABASE}`);
const HOST_OUTPUT_LIMIT = 64 * 1024 * 1024;
const migrated = spawnSync('dotnet', [dll('Platform.Migrator')], {
  encoding: 'utf8',
  maxBuffer: HOST_OUTPUT_LIMIT,
  cwd: path.dirname(dll('Platform.Migrator')),
  env: {
    ...process.env,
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

sql(DATABASE, "UPDATE game.game_switch SET open = true, changed_by = 'e2e', changed_at = now(), note = 'e2e' WHERE game_id = 305");
if (sql(DATABASE, 'SELECT open FROM game.game_switch WHERE game_id = 305') !== 't') throw new Error('305\'s switch did not open');

// The road the client draws (taixiulive-local.mjs): a new database's empty road throws in the page.
sql(DATABASE, `INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, result_raw, result_at, result_recorded_at, dealer_name)
  SELECT 305, 1000 + i, 2, now() - make_interval(secs => (120 - i) * 60),
         ((i % 6) + 1)::text || (((i / 6) % 6) + 1)::text || (((i / 36) % 6) + 1)::text,
         now() - make_interval(secs => (120 - i) * 60 - 40), now() - make_interval(secs => (120 - i) * 60 - 40), 'Fake'
    FROM generate_series(0, 119) AS i`);

// The video ticket the broker would have stored: the stub's pages (the operator's, on production), a JWT-shaped ticket of no worth, live
// for two hours. auth-stream hands it out while 305 is open.
const fakeTicket = 'eyJhbGciOiJIUzI1NiJ9.eyJleHAiOjk5OTk5OTk5OTl9.c3R1Yg';
sql(DATABASE, `INSERT INTO game.live_video_token (game_id, provider, stream_name, token, obtained_at, renew_at, expires_at, player_page, player_page_nosound)
  VALUES (305, 'Nanocosmos', 'stream-305', '${fakeTicket}', now(), now() + interval '1 hour', now() + interval '2 hours',
          '${STUB}/internal/livestream_page/stub_tx.html', '${STUB}/internal/livestream_page/stub_tx_nosound.html')`);

// ---- The hosts.
start('Platform.Api', { ...appEnv, ASPNETCORE_URLS: `http://127.0.0.1:${API_PORT}` });
start('Platform.GameHost', { ...appEnv, ASPNETCORE_URLS: `http://127.0.0.1:${HOST_PORT}`, Identity__RegistrationOpen: 'false' });
start('Platform.Worker', { ...appEnv, ASPNETCORE_URLS: `http://127.0.0.1:${WORKER_PORT}` });

// ---- What Caddy does (taixiulive-local.mjs), with the mutation applied to the files it names.
const TYPES = {
  '.html': 'text/html', '.js': 'text/javascript', '.json': 'application/json', '.css': 'text/css', '.png': 'image/png', '.jpg': 'image/jpeg', '.webp': 'image/webp',
  '.wasm': 'application/wasm', '.bin': 'application/octet-stream', '.cconb': 'application/octet-stream', '.txt': 'text/plain', '.mp3': 'audio/mpeg', '.ttf': 'font/ttf',
};
const toApi = (pathname) => pathname === '/id' || pathname.startsWith('/id/') || pathname.startsWith('/gw/') || pathname.startsWith('/api100/') || pathname.startsWith('/health/');
const toHost = (pathname) => pathname.startsWith('/ws/') || pathname.startsWith('/socket.io/') || pathname.startsWith('/cc30/') || pathname.startsWith('/lode/') || pathname.startsWith('/lodesieutoc/');
const portOf = (pathname) => (toApi(pathname) ? API_PORT : HOST_PORT);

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

function certificateFor(name, san) {
  const key = path.join(logs, `${name}.key`);
  const crt = path.join(logs, `${name}.crt`);
  const made = spawnSync(process.env.E2E_OPENSSL ?? 'openssl', ['req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '2', '-subj', '/CN=e2e', '-addext', `subjectAltName=${san}`, '-keyout', key, '-out', crt], { encoding: 'utf8' });
  if (made.status !== 0) throw new Error(`openssl: ${made.stderr}`);
  return { key: fs.readFileSync(key), cert: fs.readFileSync(crt) };
}

const mutated = new Map(mutations.map((m) => [path.normalize(m.file), m]));
const site = https.createServer(certificateFor('site', 'IP:127.0.0.1'), (request, response) => {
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

    const mutation = mutated.get(path.normalize(relative));
    const served = mutation ? Buffer.from(body.toString('utf8').replace(mutation.from, mutation.to), 'utf8') : body;
    response.writeHead(200, { 'content-type': TYPES[path.extname(file)] ?? 'application/octet-stream', 'cache-control': 'no-store' });
    response.end(served);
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

// ---- The operator's player page, another origin: every path is the stub. It keeps what it is told and whether it may autoplay.
const STUB_PAGE = `<!doctype html><html><head><meta charset="utf-8"><title>player stub</title></head>
<body style="margin:0;background:#103040;color:#fff;font:14px sans-serif">player stub<script>
window.__got = [];
window.addEventListener('message', function (e) { if (typeof e.data === 'string') window.__got.push(e.data); });
window.__allowsAutoplay = document.featurePolicy ? document.featurePolicy.allowsFeature('autoplay') : null;
window.__query = location.search;
</script></body></html>`;
const stub = https.createServer(certificateFor('stub', 'DNS:localhost'), (request, response) => {
  response.writeHead(200, { 'content-type': 'text/html; charset=utf-8', 'cache-control': 'no-store' });
  response.end(STUB_PAGE);
});
await new Promise((resolve) => stub.listen(STUB_PORT, '127.0.0.1', resolve));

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

let code = 1;
if (!await ready(API_PORT, '/health/live') || !await ready(HOST_PORT, '/health/live') || !await ready(WORKER_PORT, '/health/live')) {
  console.error(`a host did not come up: see ${logs}`);
} else {
  const run = spawn('node', [path.join(here, 'livevideo-flow.mjs')], {
    stdio: 'inherit',
    cwd: here,
    env: { ...process.env, BASE_URL: `${SITE}/`, STUB_ORIGIN: STUB, E2E_FAKE_TICKET: fakeTicket },
  });
  code = await new Promise((resolve) => run.on('exit', resolve)) === 0 ? 0 : 1;
}

if (stoppedEarly.length > 0) {
  console.error(`FAIL a host stopped before the flow was over: ${stoppedEarly.join(', ')} — see ${logs}`);
  code = 1;
}

if (process.env.E2E_KEEP === '1') {
  console.log(`hosts left running at ${SITE}/`);
} else {
  stopAll();
  site.close();
  stub.close();
  process.exit(code);
}
