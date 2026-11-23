#!/usr/bin/env node
// Runs e2e/newsmail-admin.mjs on this machine (News & Mail lane; nothing leaves it): a database of its own on the test cluster, migrated by the real
// migrator (V480–V483), a few ticker lines and news seeded, and the admin host behind an https origin of its own (its cookies are __Host-), its SPA from
// backend/src/Platform.Admin/web/dist (npm run build first), an admin bootstrapped with a password and a TOTP made for the run. No game host: the page, its
// reads and its writes are what the flow looks at (the game host's read of the lines is the lobby ticker pump's tests). The shape of e2e/bot-admin-local.mjs.
//
// Environment:
//   E2E_ADMIN_PG             libpq URL of the cluster's admin role (the test cluster's: it creates and drops one database)
//   E2E_APP_PASSWORD         the runtime role's password on that cluster (the migrator sets it)
//   E2E_BACKOFFICE_PASSWORD  likewise the admin host's role (the migrator sets it)
//   E2E_ARTIFACTS_DIR        the host's log and the flow's artifacts (required: keep them out of the repo)
//   E2E_PSQL                 psql (default C:/pg-test/pgsql/bin/psql.exe)
//   E2E_OPENSSL              openssl (default on the PATH): the admin origin's throwaway certificate
//   E2E_KEEP                 1: leave the host running at the end of the flow, for a person to look at it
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

const DATABASE = 'newsmail_e2e';
const ADMIN_PORT = 18474;
const ADMIN_SITE_PORT = 18475;
// The production origin's form: the ticker's DOMAIN.COM becomes VARDER4.ONLINE on the page's preview.
const PUBLIC_ORIGIN = 'https://varder4.online';

const admin = new URL(adminUrl);
const adminAt = (database) => {
  const url = new URL(adminUrl);
  url.pathname = `/${database}`;
  return url.toString();
};
// UTF-8 both ways: Windows passes a -c argument in its ANSI code page (Vietnamese text arrives broken), so a script goes on stdin.
const pgEnv = { ...process.env, PGCLIENTENCODING: 'UTF8' };
const sql = (database, statement) => {
  const run = spawnSync(psql, [adminAt(database), '-v', 'ON_ERROR_STOP=1', '-At'], { encoding: 'utf8', input: statement, env: pgEnv });
  if (run.status !== 0) throw new Error(`psql ${statement}: ${run.stderr}`);
  return run.stdout.trim();
};
const connection = (user, password) =>
  `Host=${admin.hostname};Port=${admin.port};Database=${DATABASE};Username=${user};Password=${password};GSS Encryption Mode=Disable`;

const common = {
  Platform__PublicOrigin: PUBLIC_ORIGIN,
  BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh',
  ASPNETCORE_ENVIRONMENT: 'Production',
  DOTNET_ENVIRONMENT: 'Production',
  NO_COLOR: '1',
};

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

// Two ticker lines on and one off; one admin news, one real and one virtual automatic news (each badge of the preview).
sql(DATABASE, `
  INSERT INTO game.lobby_notify_line (text, enabled, position, created_by) VALUES
    ('Xu ảo, bảo mật tối đa tại DOMAIN.COM', true, 1, 'seed'),
    ('Trải nghiệm và xem trực tiếp bóng đá tại DOMAIN.COM', true, 2, 'seed'),
    ('Câu đang tắt để dành sau', false, 3, 'seed');
  INSERT INTO lobby.news (title, content, published_by) VALUES ('GÓC CẢNH BÁO', 'Không chia sẻ mật khẩu cho bất kỳ ai.', 'admin:seed');
  INSERT INTO lobby.news (title, content, published_by, auto_retract_at, source) VALUES
    ('Nổ hũ lớn!', 'Rồng Hổ vừa nổ hũ 2 tỷ! Chúc mừng người chơi may mắn.', 'auto-jackpot', now() + interval '12 hours', 1),
    ('Nổ hũ lớn!', 'Chúc mừng khachvui vừa trúng hũ 120 triệu tại Thần Tài!', 'auto-jackpot', now() + interval '12 hours', 2);`);
console.log(`seeded: ${sql(DATABASE, 'SELECT count(*) FROM game.lobby_notify_line')} lines, ${sql(DATABASE, 'SELECT count(*) FROM lobby.news')} news`);

const adminUser = 'newsadmin';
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
const bootstrapped = spawnSync('dotnet', [dll('Platform.Admin'), '--bootstrap-admin', adminUser, 'News Admin'], {
  input: `${adminPassword}\n`, encoding: 'utf8', cwd: path.dirname(dll('Platform.Admin')), env: adminEnv, maxBuffer: HOST_OUTPUT_LIMIT,
});
const otpauth = (bootstrapped.stdout ?? '').split(/\r?\n/).find((line) => line.startsWith('otpauth://')) ?? '';
if (bootstrapped.status !== 0 || !otpauth) throw new Error(`the admin bootstrap failed (${bootstrapped.status}): ${(bootstrapped.stderr ?? '').slice(-800)}`);
start('Platform.Admin', { ...adminEnv, ASPNETCORE_URLS: `http://127.0.0.1:${ADMIN_PORT}` });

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
if (!await ready(ADMIN_PORT, '/health/live')) {
  console.error(`the admin host did not come up: see ${artifacts}`);
} else {
  const flow = spawn('node', [path.join(here, 'newsmail-admin.mjs')], {
    stdio: 'inherit',
    cwd: here,
    env: {
      ...pgEnv,
      E2E_PG: adminAt(DATABASE),
      E2E_PSQL: psql,
      E2E_DOMAIN: new URL(PUBLIC_ORIGIN).hostname.toUpperCase(),
      E2E_ADMIN_URL: `https://127.0.0.1:${ADMIN_SITE_PORT}/`,
      E2E_ADMIN_USER: adminUser,
      E2E_ADMIN_PASSWORD: adminPassword,
      E2E_ADMIN_OTPAUTH: otpauth,
    },
  });
  code = await new Promise((resolve) => flow.on('exit', resolve));
}

if (stoppedEarly.length > 0) {
  console.error(`stopped during the run: ${stoppedEarly.join(', ')}`);
  code = 1;
}

if (process.env.E2E_KEEP === '1') {
  console.log(`kept: https://127.0.0.1:${ADMIN_SITE_PORT}/ as ${adminUser} (the password and the TOTP are the run's own) — Ctrl+C to stop`);
} else {
  stopAll();
  adminSite.close();
  sql('postgres', `DROP DATABASE IF EXISTS ${DATABASE} WITH (FORCE)`);
  process.exit(code);
}
