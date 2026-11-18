#!/usr/bin/env node
// Runs e2e/bot-admin.mjs on this machine (docs/THIET-KE-QUAN-LY-BOT.md §13; nothing leaves it): a database of its own on the test cluster, migrated by the real
// migrator (V440-V444 seed the bot settings' version 1), crowd names and wallet bots made by the worker's own commands, the real game host reading the bot
// settings from the database (BotSettings__Source=Database, no Crowd__ line, as deploy/compose.yml gives it), and the admin host behind an https origin of
// its own (its cookies are __Host-), its SPA from backend/src/Platform.Admin/web/dist (npm run build first), an admin bootstrapped with a password and a TOTP
// made for the run. No client, no API: the page and the host's report are what the flow looks at. The shape of e2e/coup-local.mjs.
//
// Environment:
//   E2E_ADMIN_PG        libpq URL of the cluster's admin role (the test cluster's: it creates and drops one database)
//   E2E_APP_PASSWORD    the runtime role's password on that cluster (the migrator sets it)
//   E2E_BACKOFFICE_PASSWORD  likewise the admin host's role (the migrator sets it)
//   E2E_ARTIFACTS_DIR   the hosts' logs and the flow's artifacts (required: keep them out of the repo)
//   E2E_PSQL            psql (default C:/pg-test/pgsql/bin/psql.exe)
//   E2E_OPENSSL         openssl (default on the PATH): the admin origin's throwaway certificate
//   E2E_KEEP            1: leave the hosts running at the end of the flow, for a person to look at it
//   E2E_EXTRA_VERSION   1: run a new game's migration template (e2e/bot-admin-new-game.sql) after the migrator: the flow starts from version 2
import { spawn, spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import https from 'node:https';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const backend = path.join(here, '..', 'backend');
const psql = process.env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe';
const adminUrl = process.env.E2E_ADMIN_PG;
const appPassword = process.env.E2E_APP_PASSWORD;
const backofficePassword = process.env.E2E_BACKOFFICE_PASSWORD;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!adminUrl || !appPassword || !backofficePassword || !artifacts) {
  console.error('E2E_ADMIN_PG, E2E_APP_PASSWORD, E2E_BACKOFFICE_PASSWORD and E2E_ARTIFACTS_DIR are required');
  process.exit(2);
}

const DATABASE = 'botadmin_e2e';
const HOST_PORT = 18462;
const ADMIN_PORT = 18464;
const ADMIN_SITE_PORT = 18465;
const CROWD = 2000;
const BOTS = 20;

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

const common = {
  Platform__PublicOrigin: 'https://127.0.0.1:18460',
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
fs.mkdirSync(artifacts, { recursive: true });
let stopping = false;
const stoppedEarly = [];
function start(project, env) {
  const out = fs.openSync(path.join(artifacts, `${project}.log`), 'w');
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

// ---- The database, and what the page reads in it: crowd names and wallet bots, made by the worker's own commands.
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
// E2E_EXTRA_VERSION=1: a new game's migration as a lane writes it (e2e/bot-admin-new-game.sql, docs/THIET-KE-QUAN-LY-BOT.md §16) — the flow
// then starts from version 2 and must go on from there as it does from the seed.
if (process.env.E2E_EXTRA_VERSION === '1') {
  // From the file (-f): psql reads it as the UTF-8 it is — an argument (-c) is re-encoded by Windows and breaks on a non-ASCII byte.
  const ran = spawnSync(psql, [adminAt(DATABASE), '-v', 'ON_ERROR_STOP=1', '-Atf', path.join(here, 'bot-admin-new-game.sql')], { encoding: 'utf8' });
  if (ran.status !== 0) throw new Error(`the new game's template: ${ran.stderr}`);
  console.log(`extra version: ${sql(DATABASE, 'SELECT max(version) || \' (\' || count(*) || \' games)\' FROM game.bot_game_settings WHERE version = (SELECT max(version) FROM game.bot_settings_version)')}`);
}
for (const args of [['create-crowd', String(CROWD)], ['create-bots', String(BOTS), '50000000']]) {
  const made = spawnSync('dotnet', [dll('Platform.Worker'), ...args], { encoding: 'utf8', maxBuffer: HOST_OUTPUT_LIMIT, cwd: path.dirname(dll('Platform.Worker')), env: appEnv });
  if (made.status !== 0) {
    console.error(`worker ${args.join(' ')} failed (${made.status})`, (made.stderr ?? '').slice(-1500));
    process.exit(1);
  }
}

// ---- The game host, reading the bot settings from the database as production's does, every game's bots mounted by the masters production's
// compose file switches on (<Game>__Bots__Enabled, XocDia__*Virtual__Enabled; only literal "true" lines): it starts as production's does.
const masters = Object.fromEntries(fs.readFileSync(path.join(here, '..', 'deploy', 'compose.yml'), 'utf8').split(/\r?\n/)
  .map((line) => /^\s+([A-Za-z0-9_]+__(?:Bots__Enabled|Virtual__Enabled)):\s+"true"\s*$/.exec(line))
  .filter((match) => match && !match[1].startsWith('TaiXiu__'))
  .map((match) => [match[1], 'true']));
if (Object.keys(masters).length < 20) throw new Error(`only ${Object.keys(masters).length} masters read from compose.yml`);
console.log(`masters on: ${Object.keys(masters).length}`);
start('Platform.GameHost', { ...appEnv, ...masters, ASPNETCORE_URLS: `http://127.0.0.1:${HOST_PORT}`, Identity__RegistrationOpen: 'false', BotSettings__Source: 'Database' });

// ---- The admin host: its own role, a TOTP key and an admin made for this run alone, never written anywhere but this process.
const adminUser = 'botadmin';
const adminPassword = crypto.randomBytes(18).toString('base64url');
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
const bootstrapped = spawnSync('dotnet', [dll('Platform.Admin'), '--bootstrap-admin', adminUser, 'Bot Admin'], {
  input: `${adminPassword}\n`, encoding: 'utf8', cwd: path.dirname(dll('Platform.Admin')), env: adminEnv, maxBuffer: HOST_OUTPUT_LIMIT,
});
const otpauth = (bootstrapped.stdout ?? '').split(/\r?\n/).find((line) => line.startsWith('otpauth://')) ?? '';
if (bootstrapped.status !== 0 || !otpauth) throw new Error(`the admin bootstrap failed (${bootstrapped.status}): ${(bootstrapped.stderr ?? '').slice(-800)}`);
start('Platform.Admin', { ...adminEnv, ASPNETCORE_URLS: `http://127.0.0.1:${ADMIN_PORT}` });

// ---- The admin's own origin, as Caddy gives it one on the VPS: every path to the admin host, told it came over https.
const key = path.join(artifacts, 'site.key');
const certificate = path.join(artifacts, 'site.crt');
const made = spawnSync(process.env.E2E_OPENSSL ?? 'openssl', ['req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '2', '-subj', '/CN=127.0.0.1', '-addext', 'subjectAltName=IP:127.0.0.1', '-keyout', key, '-out', certificate], { encoding: 'utf8' });
if (made.status !== 0) throw new Error(`openssl: ${made.stderr}`);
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

let code = 1;
if (!await ready(HOST_PORT, '/health/live') || !await ready(ADMIN_PORT, '/health/live')) {
  console.error(`a host did not come up: see ${artifacts}`);
} else {
  const flow = spawn('node', [path.join(here, 'bot-admin.mjs')], {
    stdio: 'inherit',
    cwd: here,
    env: {
      ...process.env,
      E2E_PG: adminAt(DATABASE),
      E2E_PSQL: psql,
      E2E_CROWD: String(CROWD),
      E2E_BOTS: String(BOTS),
      E2E_ADMIN_URL: `https://127.0.0.1:${ADMIN_SITE_PORT}/`,
      E2E_ADMIN_USER: adminUser,
      E2E_ADMIN_PASSWORD: adminPassword,
      E2E_ADMIN_OTPAUTH: otpauth,
    },
  });
  code = await new Promise((resolve) => flow.on('exit', resolve));

  // The game host started as production's does, every master on: it says nothing amiss — no warning, no error. A table made before the
  // settings' first read once logged three false "no names" errors at every start (fixed: such checks wait for the split to be known).
  let lines = 0;
  const amiss = [];
  for (const line of fs.readFileSync(path.join(artifacts, 'Platform.GameHost.log'), 'utf8').split(/\r?\n/)) {
    let entry;
    try {
      entry = JSON.parse(line);
    } catch {
      continue;
    }
    lines++;
    if (['Warning', 'Error', 'Critical'].includes(entry.LogLevel)) amiss.push(`${entry.LogLevel} ${entry.Category}: ${String(entry.Message).slice(0, 200)}`);
  }
  if (lines === 0 || amiss.length > 0) {
    console.error(`FAIL the game host's log (${lines} lines) says something amiss:\n  ${amiss.join('\n  ') || 'nothing at all was logged'}`);
    code = 1;
  } else {
    console.log(`ok   the game host's log: ${lines} lines, no warning or error`);
  }
}

if (stoppedEarly.length > 0) {
  console.error(`FAIL a host stopped before the flow was over: ${stoppedEarly.join(', ')} — see ${artifacts}`);
  code = 1;
}

if (process.env.E2E_KEEP === '1') {
  console.log(`hosts left running: the admin at https://127.0.0.1:${ADMIN_SITE_PORT}/`);
} else {
  stopAll();
  adminSite.close();
  process.exit(code);
}
