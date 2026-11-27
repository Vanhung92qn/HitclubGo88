#!/usr/bin/env node
// Runs e2e/player-detail-admin.mjs on this machine (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §2, part A; nothing leaves it): a database of its
// own on the test cluster, migrated by the real migrator (V540); a player made by the worker's own create-account (the sign-up's path: its
// grant, its login), then given — as the cluster's admin role — a verified number, an email, a mail, an admin's act on it; and the admin
// host behind an https origin of its own (its cookies are __Host-), its SPA from backend/src/Platform.Admin/web/dist (npm run build first),
// an admin bootstrapped with a password and a TOTP made for the run. The shape of e2e/maintenance-admin-local.mjs, without the worker host.
//
// Environment:
//   E2E_ADMIN_PG        libpq URL of the cluster's admin role (the test cluster's: it creates and drops one database)
//   E2E_APP_PASSWORD    the runtime role's password on that cluster (the migrator sets it: give the test fixture's, the role is the cluster's)
//   E2E_BACKOFFICE_PASSWORD  likewise the admin host's role
//   E2E_ARTIFACTS_DIR   the hosts' logs and the flow's artifacts (required: keep them out of the repo)
//   E2E_PSQL            psql (default C:/pg-test/pgsql/bin/psql.exe)
//   E2E_OPENSSL         openssl (default on the PATH): the admin origin's throwaway certificate
//   E2E_KEEP            1: leave the admin host running at the end of the flow, for a person to look at it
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

const DATABASE = 'player_detail_e2e';
const ADMIN_PORT = 18484;
const ADMIN_SITE_PORT = 18485;
const PLAYER = 'pdetail01';
const GRANT = 2_500_000;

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
  Platform__PublicOrigin: 'https://127.0.0.1:18470',
  BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh',
  ASPNETCORE_ENVIRONMENT: 'Production',
  DOTNET_ENVIRONMENT: 'Production',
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

const HOST_OUTPUT_LIMIT = 64 * 1024 * 1024;

async function ready(port, pathname) {
  for (let i = 0; i < 240; i++) {
    const answered = await new Promise((resolve) => {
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
    if (answered === 200) return true;
    await new Promise((resolve) => setTimeout(resolve, 500));
  }
  return false;
}

// Whatever happens from here, the hosts are stopped, the origin closed and the database dropped at the end — a failed step throws, it
// never exits on its own (a host left running on the port would answer the next run with another TOTP key). E2E_KEEP=1 keeps them only
// after a flow that passed.
let adminSite = null;
let code = 1;
try {
  // ---- The database, migrated by the real migrator.
  sql('postgres', `DROP DATABASE IF EXISTS ${DATABASE} WITH (FORCE)`);
  sql('postgres', `CREATE DATABASE ${DATABASE}`);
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
    throw new Error(`the migrator failed (${migrated.status}): ${(migrated.stdout ?? '').slice(-2000)} ${(migrated.stderr ?? '').slice(-2000)}`);
  }

  // ---- The player, made by the worker's own create-account: the sign-up's path (its grant, a login of the worker's address).
  const created = spawnSync('dotnet', [dll('Platform.Worker'), 'create-account', PLAYER, crypto.randomBytes(9).toString('base64url') + '1a', 'pdetailname1', String(GRANT)], {
    encoding: 'utf8', maxBuffer: HOST_OUTPUT_LIMIT, cwd: path.dirname(dll('Platform.Worker')), env: appEnv,
  });
  if (created.status !== 0) throw new Error(`the worker's create-account failed (${created.status}): ${(created.stderr ?? '').slice(-1500)} ${(created.stdout ?? '').slice(-500)}`);
  const id = sql(DATABASE, `SELECT id FROM identity.player WHERE username = '${PLAYER}'`);
  if (!/^[0-9]+$/.test(id)) throw new Error(`no player ${PLAYER}: ${id}`);
  // What the page shows that create-account does not make: a number, an email, a mail, an admin's act on it.
  sql(DATABASE, `INSERT INTO identity.phone_link (player_id, kind, phone, telegram_user_id, telegram_chat_id, linked_at) VALUES (${id}, 1, '84912345678', 5550001, 5550001, now())`);
  sql(DATABASE, `INSERT INTO identity.player_email (player_id, email, set_at) VALUES (${id}, 'nguyenvana@gmail.com', now())`);
  sql(DATABASE, `INSERT INTO lobby.mail (player_id, sender, title, content, sent_by) VALUES (${id}, 'He thong', 'Chao mung tan thu', 'Noi dung', 'e2e')`);
  sql(DATABASE, `INSERT INTO audit.event (action, target, detail, client_ip) VALUES ('player.label.set', 'player:${id}', '{"label":7}', '198.51.100.4')`);

  // ---- The admin host: its own role, a TOTP key and an admin made for this run alone, never written anywhere but this process.
  const adminUser = 'pdadmin';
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
  const bootstrapped = spawnSync('dotnet', [dll('Platform.Admin'), '--bootstrap-admin', adminUser, 'Player Detail Admin'], {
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
  adminSite = https.createServer({ key: fs.readFileSync(key), cert: fs.readFileSync(certificate) }, (request, response) => {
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
  await new Promise((resolve, reject) => {
    adminSite.once('error', reject);
    adminSite.listen(ADMIN_SITE_PORT, '127.0.0.1', resolve);
  });

  if (!await ready(ADMIN_PORT, '/health/live')) throw new Error(`the admin host did not come up: see ${artifacts}`);
  const flow = spawn('node', [path.join(here, 'player-detail-admin.mjs')], {
    stdio: 'inherit',
    cwd: here,
    env: {
      ...process.env,
      E2E_PG: adminAt(DATABASE),
      E2E_PSQL: psql,
      E2E_ADMIN_URL: `https://127.0.0.1:${ADMIN_SITE_PORT}/`,
      E2E_ADMIN_USER: adminUser,
      E2E_ADMIN_PASSWORD: adminPassword,
      E2E_ADMIN_OTPAUTH: otpauth,
      E2E_PLAYER: PLAYER,
      E2E_PLAYER_ID: id,
      E2E_GRANT: String(GRANT),
    },
  });
  code = await new Promise((resolve) => flow.on('exit', resolve));

  if (stoppedEarly.length > 0) {
    console.error(`FAIL a host stopped before the flow was over: ${stoppedEarly.join(', ')} — see ${artifacts}`);
    code = 1;
  }
} catch (error) {
  console.error(`FAIL the runner stopped: ${error?.message ?? error}`);
  code = 1;
}

if (process.env.E2E_KEEP === '1' && code === 0) {
  console.log(`the admin host is left running at https://127.0.0.1:${ADMIN_SITE_PORT}/ (its database: ${DATABASE})`);
} else {
  stopAll();
  adminSite?.close();
  try {
    sql('postgres', `DROP DATABASE IF EXISTS ${DATABASE} WITH (FORCE)`);
  } catch (error) {
    console.error(`could not drop ${DATABASE}: ${error?.message ?? error}`);
  }
  process.exit(code);
}
