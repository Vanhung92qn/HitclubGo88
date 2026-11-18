#!/usr/bin/env node
// Runs e2e/volta-flow.mjs (Volta, gid 313, the bundle volta_game) or e2e/volta-s-flow.mjs (Volta S, gid 325, the bundle volta_balance) on
// this machine (docs/THIET-KE-VOLTA.md §B.6 G4; nothing leaves it) — e2e/rongholive-local.mjs's harness: a database of its own on the test
// cluster, migrated by the real migrator, the game's switch opened in it alone, the real API, game host and worker, and in front of them what
// Caddy does on the VPS (the client's static files with its bundles' alias, the API's paths — /id, /gw/live/sport/ for get-token —, the game
// host's paths and sockets — /volta/* (313's REST and the family's video page), /volta-s/* (325's REST and video page), /ws/volta,
// /ws/volta-s, /ws/volta-s-bet, /ws/sport) and the player site's CSP of deploy/caddy/Caddyfile on every document it serves.
// No feed runs (Live:Enabled, Live:Volta:Classic:Enabled and Live:Volta:Balance:Enabled off): the flow lays the matches itself, as the feed
// writes them — the provider's match into game.volta_match and the Dealer round through the worker's own command (live-fake-round,
// Live:Fake:Allowed for that process alone).
//
// Environment:
//   E2E_ADMIN_PG        libpq URL of the cluster's admin role (the test cluster's: it creates and drops one database)
//   E2E_APP_PASSWORD    the runtime role's password on that cluster (the migrator sets it). On the shared local test cluster use the test
//                       fixture's (platform_app_test): every fixture sets it cluster-wide, and a new process of this run with another one
//                       is refused (28P01) once another session's tests migrate
//   E2E_BACKOFFICE_PASSWORD  likewise the admin host's role (backoffice_app_test there; no admin host runs here)
//   E2E_ARTIFACTS_DIR   the hosts' logs and the flow's artifacts (required: keep them out of the repo)
//   E2E_GAME            313 (default) or 325: the version the run plays
//   E2E_CLIENT_ROOT     the web build with patches #54 and #55 (default H:/client-volta/build/web-mobile; read only)
//   E2E_PSQL            psql (default C:/pg-test/pgsql/bin/psql.exe)
//   E2E_PYTHON          python (default on the PATH): the release tool makes the files of a release the server owns
//   E2E_OPENSSL         openssl (default on the PATH): the site's throwaway certificate
//   E2E_VIRTUAL         1: the game host runs the version's virtual table, its guests' chat and its virtual top (docs/THIET-KE-VOLTA.md §B.5.9):
//                       800 crowd names are made for it; the flow then reads our player's money from the database only (the page's totals
//                       hold guests)
//   E2E_KEEP            1: leave the hosts running at the end of the flow, for a person to look at it
//   E2E_FLOW            the flow to run (default volta-flow.mjs for 313, volta-s-flow.mjs for 325)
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
const clientRoot = process.env.E2E_CLIENT_ROOT ?? 'H:/client-volta/build/web-mobile';
if (!adminUrl || !appPassword || !backofficePassword || !artifacts) {
  console.error('E2E_ADMIN_PG, E2E_APP_PASSWORD, E2E_BACKOFFICE_PASSWORD and E2E_ARTIFACTS_DIR are required');
  process.exit(2);
}

const VOLTA = Number(process.env.E2E_GAME ?? 313);
if (VOLTA !== 313 && VOLTA !== 325) {
  console.error(`E2E_GAME is 313 or 325, not ${process.env.E2E_GAME}`);
  process.exit(2);
}
// The version's bot switches (VoltaClassicHosting / VoltaBalanceHosting .BotsSection) and its flow.
const VERSION = VOLTA === 313 ? { bots: 'Volta__Classic__Bots', flow: 'volta-flow.mjs' } : { bots: 'Volta__Balance__Bots', flow: 'volta-s-flow.mjs' };
const DATABASE = `volta_e2e_${VOLTA}`;
const SITE_PORT = 18610;
const API_PORT = 18611;
const HOST_PORT = 18612;
// The worker's own port: on Kestrel's default (5000) it dies at its start when something else holds it, and with it the outbox relay.
const WORKER_PORT = 18613;
// The provider's player page's stand-in: another https origin on this machine (the feed's video base; our /volta/player sends the
// page's iframe there with a 302).
const PLAYER_PORT = 18614;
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

const SITE_HOST = `127.0.0.1:${SITE_PORT}`;
const SITE = `https://${SITE_HOST}`;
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

sql(DATABASE, `UPDATE game.game_switch SET open = true, changed_by = 'e2e', changed_at = now(), note = 'e2e' WHERE game_id = ${VOLTA}`);
const open = sql(DATABASE, `SELECT open FROM game.game_switch WHERE game_id = ${VOLTA}`);
if (open !== 't') throw new Error(`the switch reads ${open}`);

// ---- The hosts.
start('Platform.Api', { ...appEnv, ASPNETCORE_URLS: `http://127.0.0.1:${API_PORT}` });
const VIRTUAL = process.env.E2E_VIRTUAL === '1';
if (VIRTUAL) {
  const made = spawnSync('dotnet', [dll('Platform.Worker'), 'create-crowd', '800'], { encoding: 'utf8', maxBuffer: HOST_OUTPUT_LIMIT, cwd: path.dirname(dll('Platform.Worker')), env: appEnv });
  if (made.status !== 0) throw new Error(`create-crowd: ${made.stdout.slice(-500)} ${made.stderr.slice(-500)}`);
}

start('Platform.GameHost', {
  ...appEnv,
  ASPNETCORE_URLS: `http://127.0.0.1:${HOST_PORT}`,
  // The flow's undecided match is voided a minute after our close (the least void-after; the default waits longer).
  [`Live__Betting__Games__${VOLTA}__VoidAfter`]: '00:01:00',
  // No BotSettings__Source here: the host takes its bot settings from the configuration's Crowd:* lines (on the VPS compose sets Database
  // and V458's / V459's row gives 313 / 325 its numbers — tested on PostgreSQL by VoltaBotSettingsTests; a version saved by the migrator
  // takes effect 90 s later, and the day's racers are those of the version in force at the day's start).
  ...(VIRTUAL ? {
    [`${VERSION.bots}__Enabled`]: 'true',
    [`${VERSION.bots}__ChatEnabled`]: 'true',
    [`${VERSION.bots}__VirtualTopEnabled`]: 'true',
    Crowd__Reserve: '800',
    [`Crowd__Uses__${VOLTA}__Guests__Size`]: '60',
    [`Crowd__Uses__${VOLTA}__Guests__StayMinutes`]: '20',
    [`Crowd__Uses__${VOLTA}__Racers__Size`]: '20',
  } : {}),
});
start('Platform.Worker', { ...appEnv, ASPNETCORE_URLS: `http://127.0.0.1:${WORKER_PORT}` });

// ---- What Caddy does.
const TYPES = {
  '.html': 'text/html', '.js': 'text/javascript', '.json': 'application/json', '.css': 'text/css', '.png': 'image/png', '.jpg': 'image/jpeg', '.webp': 'image/webp',
  '.wasm': 'application/wasm', '.bin': 'application/octet-stream', '.cconb': 'application/octet-stream', '.txt': 'text/plain', '.mp3': 'audio/mpeg', '.ttf': 'font/ttf',
};
// The C5 pages' win ranking is the game host's (live-core-7, C5Ranking): Caddy routes this one path of /api100/* there.
const RANKING = '/api100/gameapi/public/ranking';
const toApi = (pathname) => pathname !== RANKING && (pathname === '/id' || pathname.startsWith('/id/') || pathname.startsWith('/gw/') || pathname.startsWith('/api100/') || pathname.startsWith('/health/'));
// Volta's REST and video pages are the game host's: Caddy's /volta/* and /volta-s/* (docs/THIET-KE-VOLTA.md §B.5.6, §B.5.7); its sockets
// ride /ws/*.
const toHost = (pathname) => pathname === RANKING || pathname.startsWith('/ws/') || pathname.startsWith('/volta/') || pathname.startsWith('/volta-s/')
  || pathname.startsWith('/socket.io/') || pathname.startsWith('/cc30/');
const portOf = (pathname) => (toApi(pathname) ? API_PORT : HOST_PORT);

// The player site's CSP, as Caddy sends it on the client's documents (the one header line that names the wss origin; e2e/live-video-csp.mjs).
const caddyfile = fs.readFileSync(path.join(here, '..', 'deploy', 'caddy', 'Caddyfile'), 'utf8').split('\n').map((line) => line.trim());
const cspLines = caddyfile.filter((line) => line.startsWith('Content-Security-Policy ') && line.includes("connect-src 'self' wss://"));
if (cspLines.length !== 1) throw new Error(`expected one player-site CSP in the Caddyfile, found ${cspLines.length}`);
const CSP = cspLines[0].slice('Content-Security-Policy '.length).trim().replace(/^"|"$/g, '').replaceAll('{$PLATFORM_SITE_HOST}', SITE_HOST);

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

    const type = TYPES[path.extname(file)] ?? 'application/octet-stream';
    response.writeHead(200, { 'content-type': type, ...(type === 'text/html' ? { 'content-security-policy': CSP } : {}) });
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

const PLAYER = `https://127.0.0.1:${PLAYER_PORT}`;
const player = https.createServer({ key: fs.readFileSync(key), cert: fs.readFileSync(certificate) }, (request, response) => {
  response.writeHead(200, { 'content-type': 'text/html' });
  response.end('<!doctype html><meta charset="utf-8"><title>player</title><p id="player">the player page stand-in</p>');
});
await new Promise((resolve) => player.listen(PLAYER_PORT, '127.0.0.1', resolve));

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
  // The flow lays fake Dealer rounds with the worker's own command: this process alone allows it (Live:Enabled stays off).
  const flowEnv = {
    ...process.env,
    BASE_URL: `${SITE}/`,
    E2E_PG: adminAt(DATABASE),
    E2E_PSQL: psql,
    E2E_WORKER_DLL: dll('Platform.Worker'),
    E2E_WORKER_ENV: JSON.stringify({ ...common, ConnectionStrings__Platform: connection('platform_app', appPassword), Live__Fake__Allowed: 'true' }),
    E2E_VIRTUAL: VIRTUAL ? '1' : '0',
    E2E_PLAYER_ORIGIN: PLAYER,
  };
  const run = spawn('node', [path.join(here, process.env.E2E_FLOW ?? VERSION.flow)], { stdio: 'inherit', cwd: here, env: flowEnv });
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
  player.close();
  process.exit(code);
}
