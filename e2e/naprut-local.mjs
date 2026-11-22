#!/usr/bin/env node
// Runs e2e/naprut-flow.mjs on this machine (docs/THIET-KE-NAP-RUT.md §4; nothing leaves it): a database of its own on the test cluster, migrated by the real migrator,
// the players' money requests opened in it alone, the real API, game host, worker and admin host, and in front of them what Caddy does on the VPS
// (deploy/caddy/Caddyfile): the client's static files with its bundles' alias, the cashier's bank icon (/rs/static, deploy/caddy/rs/static), the API's paths, the game
// host's paths and sockets, the admin's own origin. Once the flow is over, the worker's own reconciliation of the books (dotnet Platform.Worker.dll reconcile) must
// find them clean. Nothing here is the VPS's.
//
// Environment:
//   E2E_ADMIN_PG        libpq URL of the cluster's admin role (the test cluster's: it creates and drops one database)
//   E2E_APP_PASSWORD    the runtime role's password on that cluster (the migrator sets it: on the test cluster, the one the test fixture sets)
//   E2E_BACKOFFICE_PASSWORD  likewise the admin host's role
//   E2E_ARTIFACTS_DIR   the hosts' logs and the flow's artifacts (required: keep them out of the repo)
//   E2E_CLIENT_ROOT     a web build of the client (default C:/SourceCode/Client/build/web-mobile: no client patch is needed — the cashier is the client's own)
//   E2E_PSQL            psql (default C:/pg-test/pgsql/bin/psql.exe)
//   E2E_PYTHON          python (default on the PATH): the release tool makes the files of a release the server owns
//   E2E_OPENSSL         openssl (default on the PATH): the site's throwaway certificate; the API refuses anything but https, as on the VPS
//   E2E_KEEP            1: leave the hosts running at the end of the flow, for a person to look at it
//   E2E_SIGNUP_GRANT    what a new player is given (default 10,000,000); the flow reads the same variable
// The game host and the admin host run with their sign-up closed, the API's open for the flow to sign up; the admin host behind an https origin of its own (its
// cookies are __Host-), its SPA from backend/src/Platform.Admin/web/dist (npm run build first), an admin bootstrapped with a password and TOTP made for the run:
// the flow decides the requests on its page.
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
// The cashier's bank icon, as Caddy serves it (deploy/caddy/Caddyfile, handle /rs/static/lb_icon_bank_*): the rest of rs/static is the release's.
const rsStatic = path.join(here, '..', 'deploy', 'caddy', 'rs', 'static');
if (!adminUrl || !appPassword || !backofficePassword || !artifacts) {
  console.error('E2E_ADMIN_PG, E2E_APP_PASSWORD, E2E_BACKOFFICE_PASSWORD and E2E_ARTIFACTS_DIR are required');
  process.exit(2);
}

const DATABASE = 'naprut_e2e';
const SITE_PORT = 18640;
const API_PORT = 18641;
const HOST_PORT = 18642;
// The worker serves its health too: on Kestrel's default port (5000) it dies at its start when something else holds it, and with it the outbox relay — no
// balance reaches a socket (wallet-updated) after a bet. Its own port, and the run fails when any host stops before the flow is over.
const WORKER_PORT = 18643;
// The admin host and the https origin in front of it.
const ADMIN_PORT = 18644;
const ADMIN_SITE_PORT = 18645;
const ADMIN = true;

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
const common = {
  Platform__PublicOrigin: SITE,
  BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh',
  Identity__SignupGrant: process.env.E2E_SIGNUP_GRANT ?? '10000000',
  ASPNETCORE_ENVIRONMENT: 'Production',
  DOTNET_ENVIRONMENT: 'Production',
  TaiXiu__Bots__Enabled: 'false',
  TaiXiu__Bots__ChatEnabled: 'false',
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
// The migrator logs every command, between 34 KB and over 1 MB a run: past spawnSync's default 1 MiB, node kills it halfway (ENOBUFS).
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

// The requests open, with a non-default bank configured so the client proves it reads the settings (V477), the owner's numbers otherwise.
// ASCII only here: psql is run with the statement as a Windows command-line argument, which is not UTF-8 safe. The Vietnamese path (the
// diacritics, the "no xu ảo" label) is proven through the admin settings-card UI step and the cashier contract test instead.
sql(DATABASE, "UPDATE game.money_request_settings SET open = true, changed_by = 'e2e', changed_at = now()");
// Configure Techcombank to take deposits (with an account + VietQR) and withdrawals — the bank the flow picks (V478).
sql(DATABASE, "SELECT game.admin_set_money_request_bank('techcombank', true, true, 'NGUYEN VAN A', '0123456789', 'Ha Noi', 'Nap tien vao tai khoan', 1::smallint, 'e2e')");
const open = sql(DATABASE, 'SELECT open FROM game.money_request_settings');
if (open !== 't') throw new Error(`the requests read ${open}`);

// ---- The hosts.
start('Platform.Api', { ...appEnv, ASPNETCORE_URLS: `http://127.0.0.1:${API_PORT}` });
start('Platform.GameHost', { ...appEnv, ASPNETCORE_URLS: `http://127.0.0.1:${HOST_PORT}`, Identity__RegistrationOpen: 'false' });
start('Platform.Worker', { ...appEnv, ASPNETCORE_URLS: `http://127.0.0.1:${WORKER_PORT}` });

// ---- The admin host: its own role, a TOTP key and an admin made for this run alone, never written anywhere but this process.
const adminUser = 'naprutadmin';
const adminPassword = crypto.randomBytes(18).toString('base64url');
let otpauth = '';
if (ADMIN) {
  const webroot = path.join(backend, 'src', 'Platform.Admin', 'web', 'dist');
  if (!fs.existsSync(path.join(webroot, 'index.html'))) throw new Error(`no admin SPA at ${webroot}: npm run build there first`);
  const adminEnv = {
    ...process.env,
    ...common,
    ConnectionStrings__Platform: connection('backoffice_app', backofficePassword),
    Admin__TotpKey: crypto.randomBytes(32).toString('hex'),
    Identity__RegistrationOpen: 'false',
    ASPNETCORE_WEBROOT: webroot,
  };
  const made = spawnSync('dotnet', [dll('Platform.Admin'), '--bootstrap-admin', adminUser, 'Nap Rut Admin'], {
    input: `${adminPassword}\n`, encoding: 'utf8', cwd: path.dirname(dll('Platform.Admin')), env: adminEnv, maxBuffer: HOST_OUTPUT_LIMIT,
  });
  otpauth = (made.stdout ?? '').split(/\r?\n/).find((line) => line.startsWith('otpauth://')) ?? '';
  if (made.status !== 0 || !otpauth) throw new Error(`the admin bootstrap failed (${made.status}): ${(made.stderr ?? '').slice(-800)}`);
  start('Platform.Admin', { ...adminEnv, ASPNETCORE_URLS: `http://127.0.0.1:${ADMIN_PORT}` });
}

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

  if (pathname.startsWith('/rs/static/lb_icon_bank_')) {
    const icon = path.join(rsStatic, pathname.slice('/rs/static/'.length));
    if (!path.resolve(icon).startsWith(path.resolve(rsStatic))) {
      response.writeHead(403);
      response.end();
      return;
    }

    fs.readFile(icon, (error, data) => {
      response.writeHead(error ? 404 : 200, error ? {} : { 'content-type': TYPES[path.extname(icon)] ?? 'application/octet-stream' });
      response.end(error ? undefined : data);
    });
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
if (ADMIN) await new Promise((resolve) => adminSite.listen(ADMIN_SITE_PORT, '127.0.0.1', resolve));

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
  const flowEnv = { ...process.env, BASE_URL: `${SITE}/`, E2E_PG: adminAt(DATABASE), E2E_PSQL: psql };
  if (await ready(ADMIN_PORT, '/health/live')) {
    const flow = spawn('node', [path.join(here, 'naprut-flow.mjs')], {
      stdio: 'inherit',
      cwd: here,
      env: { ...flowEnv, E2E_ADMIN_URL: `https://127.0.0.1:${ADMIN_SITE_PORT}/`, E2E_ADMIN_USER: adminUser, E2E_ADMIN_PASSWORD: adminPassword, E2E_ADMIN_OTPAUTH: otpauth },
    });
    code = await new Promise((resolve) => flow.on('exit', resolve));
  } else {
    console.error(`FAIL the admin host did not come up: see ${logs}`);
  }

  // The books, as the worker's job reads them: every check of the reconciler, the money requests' two with them (LedgerReconciler.AdminMoney.cs).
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
  console.log(`hosts left running at ${SITE}/`);
} else {
  stopAll();
  site.close();
  adminSite.close();
  process.exit(code);
}
