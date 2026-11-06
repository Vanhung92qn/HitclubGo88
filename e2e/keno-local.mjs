#!/usr/bin/env node
// Runs e2e/keno-flow.mjs on this machine (docs/THIET-KE-KENO.md §7, step F; nothing leaves it): a database of its own on the test cluster, migrated by the real migrator, Keno's
// switch opened in it alone, the real API, game host and worker, and in front of them what Caddy does on the VPS (deploy/caddy/Caddyfile): the client's static files with its
// bundles' alias, the API's paths, the game host's paths and sockets. Nothing here is the VPS's. The same shape as e2e/roulette-local.mjs.
//
// Environment:
//   E2E_ADMIN_PG        libpq URL of the cluster's admin role (the test cluster's: it creates and drops one database)
//   E2E_APP_PASSWORD    the runtime role's password on that cluster (the migrator sets it: on the test cluster, the one the test fixture sets)
//   E2E_BACKOFFICE_PASSWORD  likewise the admin host's role
//   E2E_ARTIFACTS_DIR   the hosts' logs and the flow's artifacts (required: keep them out of the repo)
//   E2E_CLIENT_ROOT     the web build (default C:/SourceCode/Client/build/web-mobile; only read)
//   E2E_PSQL            psql (default C:/pg-test/pgsql/bin/psql.exe)
//   E2E_PYTHON          python (default on the PATH): the release tool makes the files of a release the server owns
//   E2E_OPENSSL         openssl (default on the PATH): the site's throwaway certificate; the API and the cc30 config refuse anything but https, as on the VPS
//   E2E_VIRTUAL         1: the game host runs the virtual table, its chat and its virtual top (docs/THIET-KE-KENO.md §4.14): 800 crowd names are made for it
//   E2E_JACKPOT         1: the game host runs the jackpots JP6 / JP8 (docs/THIET-KE-KENO.md §4.15: its switch, and public sign-up closed — for the game host
//                       alone: the API keeps sign-up open, the flow signs up through the client); the flow asks a pop of two rounds of its own
//   E2E_KEEP            1: leave the hosts running at the end of the flow, for a person to look at it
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
const clientRoot = process.env.E2E_CLIENT_ROOT ?? 'C:/SourceCode/Client/build/web-mobile';
if (!adminUrl || !appPassword || !backofficePassword || !artifacts) {
  console.error('E2E_ADMIN_PG, E2E_APP_PASSWORD, E2E_BACKOFFICE_PASSWORD and E2E_ARTIFACTS_DIR are required');
  process.exit(2);
}

const DATABASE = 'keno_e2e';
const SITE_PORT = 18400;
const API_PORT = 18401;
const HOST_PORT = 18402;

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
  Identity__SignupGrant: '10000000',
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
function start(project, env) {
  const out = fs.openSync(path.join(logs, `${project}.log`), 'w');
  const child = spawn('dotnet', [dll(project)], { env, cwd: path.dirname(dll(project)), stdio: ['ignore', out, out] });
  children.push(child);
  child.on('exit', (code) => console.log(`${project} exited ${code}`));
  return child;
}
const stopAll = () => children.forEach((child) => child.kill());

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

sql(DATABASE, "UPDATE game.game_switch SET open = true, changed_by = 'e2e', changed_at = now(), note = 'e2e' WHERE game_id = 415");
const open = sql(DATABASE, 'SELECT open FROM game.game_switch WHERE game_id = 415');
if (open !== 't') throw new Error(`the switch reads ${open}`);

// ---- The hosts.
start('Platform.Api', { ...appEnv, ASPNETCORE_URLS: `http://127.0.0.1:${API_PORT}` });
const VIRTUAL = process.env.E2E_VIRTUAL === '1';
const JACKPOT = process.env.E2E_JACKPOT === '1';
if (VIRTUAL) {
  const made = spawnSync('dotnet', [dll('Platform.Worker'), 'create-crowd', '800'], { encoding: 'utf8', maxBuffer: HOST_OUTPUT_LIMIT, cwd: path.dirname(dll('Platform.Worker')), env: appEnv });
  if (made.status !== 0) throw new Error(`create-crowd: ${made.stdout.slice(-500)} ${made.stderr.slice(-500)}`);
}

start('Platform.GameHost', {
  ...appEnv,
  ASPNETCORE_URLS: `http://127.0.0.1:${HOST_PORT}`,
  ...(VIRTUAL ? {
    Keno__Bots__Enabled: 'true',
    Keno__Bots__ChatEnabled: 'true',
    Keno__Bots__VirtualTopEnabled: 'true',
    Crowd__Reserve: '800',
    Crowd__Uses__415__Seats__Size: '13',
    Crowd__Uses__415__Seats__StayMinutes: '5.5',
    Crowd__Uses__415__Guests__Size: '90',
    Crowd__Uses__415__Guests__StayMinutes: '5',
    Crowd__Uses__415__Racers__Size: '20',
  } : {}),
  ...(JACKPOT ? {
    Identity__RegistrationOpen: 'false',
    Jackpot__Games__415__Enabled: 'true',
  } : {}),
});
start('Platform.Worker', { ...appEnv });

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
if (!await ready(API_PORT, '/health/live') || !await ready(HOST_PORT, '/health/live')) {
  console.error(`a host did not come up: see ${logs}`);
} else {
  const flow = spawn('node', [path.join(here, 'keno-flow.mjs')], {
    stdio: 'inherit',
    cwd: here,
    env: { ...process.env, BASE_URL: `${SITE}/`, E2E_PG: adminAt(DATABASE), E2E_PSQL: psql },
  });
  code = await new Promise((resolve) => flow.on('exit', resolve));
}

if (process.env.E2E_KEEP === '1') {
  console.log(`hosts left running at ${SITE}/`);
} else {
  stopAll();
  site.close();
  process.exit(code);
}
