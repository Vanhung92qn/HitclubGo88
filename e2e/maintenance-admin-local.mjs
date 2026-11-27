#!/usr/bin/env node
// Runs e2e/maintenance-admin.mjs on this machine (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 15; nothing leaves it): a database of its own on
// the test cluster, migrated by the real migrator (V512, V513); two nights of host reports written by the worker's own host-report — the
// one JSON object deploy/scripts/maintenance.sh hands it, production's numbers of 26/11 — the older moved back a day; a compaction, a
// reconciliation and a pass of each retention table on time; two attempts of the compaction by the worker's own ledger-compact (V514, §14:
// a dry run, then a real one with nothing due); and the admin host behind an https origin of its own (its cookies are
// __Host-), its SPA from backend/src/Platform.Admin/web/dist (npm run build first), an admin bootstrapped with a password and a TOTP made
// for the run. The shape of e2e/bot-admin-local.mjs, without a game host. Once that flow has passed, the page "Máy chủ" (§15): the real
// worker started with HostSample:Directory on a directory of the artifacts, and e2e/server-admin.mjs leaving its samples there.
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

const DATABASE = 'maintenance_e2e';
const ADMIN_PORT = 18474;
const ADMIN_SITE_PORT = 18475;
// The worker host, for the page "Máy chủ": its samples' directory read by its HostSampleService.
const WORKER_PORT = 18476;
// What deploy/scripts/maintenance.sh hands the worker for production's disk of 2026-11-26 (tools/test_maintenance.py's numbers).
const NIGHT = {
  dry_run: false,
  disk: { bytes: 92487929856, used_bytes: 73748566016, free_bytes: 18722586624 },
  docker: { images_bytes: 10410000000, containers_bytes: 168600000, volumes_bytes: 6040000000, build_cache_bytes: 39970000000, build_cache_reclaimable_bytes: 32600000000 },
  removed: [],
  listed: true,
  revision: null,
};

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

// Two nights of host reports, by the worker's own command: the JSON on its stdin, as maintenance.sh hands it over (docker exec -i).
function report(night) {
  const ran = spawnSync('dotnet', [dll('Platform.Worker'), 'host-report'], {
    input: JSON.stringify(night), encoding: 'utf8', maxBuffer: HOST_OUTPUT_LIMIT, cwd: path.dirname(dll('Platform.Worker')), env: appEnv,
  });
  const line = (ran.stdout ?? '').trim();
  if (ran.status !== 0 || !line.startsWith('{"command":"host-report"')) {
    throw new Error(`the worker's host-report failed (${ran.status}): ${(ran.stderr ?? '').slice(-1500)} ${line.slice(0, 500)}`);
  }
  console.log(`host-report: ${line.slice(0, 300)}`);
  return JSON.parse(line);
}

// The compaction's attempts (V514, §14) by the worker's own command, as a person runs it on the VPS (docker exec): its one JSON line.
function compact(...args) {
  const ran = spawnSync('dotnet', [dll('Platform.Worker'), 'ledger-compact', ...args], {
    encoding: 'utf8', maxBuffer: HOST_OUTPUT_LIMIT, cwd: path.dirname(dll('Platform.Worker')), env: appEnv,
  });
  const line = (ran.stdout ?? '').trim();
  if (ran.status !== 0 || !line.startsWith('{"outcome"')) {
    throw new Error(`the worker's ledger-compact failed (${ran.status}): ${(ran.stderr ?? '').slice(-1500)} ${line.slice(0, 500)}`);
  }
  console.log(`ledger-compact: ${line.slice(0, 200)}`);
  return JSON.parse(line);
}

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

  const first = report(NIGHT);
  const second = report({ ...NIGHT, removed: ['sport-cap'] });
  if (first.alerts.length !== 0 || second.alerts.length !== 0) throw new Error('production\'s numbers of 26/11 warn of something');
  // The first night a day before, and the database 10 MB smaller then: growth well under the threshold.
  sql(DATABASE, `UPDATE report.host_check SET checked_at = clock_timestamp() - interval '25 hours', db_bytes = greatest(1, db_bytes - 10000000) WHERE id = ${first.id}`);

  // ---- Two attempts of the compaction, each one row: a dry run, then a real run with nothing due — done, and no run opened. Before the
  // run seeded below: one compacted past the statistics' horizon is a violation of the books, and refuses a real compaction (it did).
  const planned = compact('--by', 'e2e', '--dry-run');
  const nothing = compact('--by', 'e2e');
  if (planned.outcome !== 'planned' || nothing.outcome !== 'done') throw new Error(`ledger-compact said ${planned.outcome} then ${nothing.outcome}`);
  const attempts = sql(DATABASE, "SELECT string_agg(format('%s %s %s %s', asked_by, dry_run::text, verdict, coalesce(run_id::text, '-')), ', ' ORDER BY id) FROM report.compaction_attempt");
  if (attempts !== 'e2e true 5 -, e2e false 1 -') throw new Error(`the attempts written: ${attempts}`);

  // ---- The runs, on time: a compaction that finished last night, a clean reconciliation now, a pass of each retention table.
  sql(DATABASE, `INSERT INTO ledger.compaction_run (started_at, started_by, cutoff, finished_at, compacted_until)
    VALUES (clock_timestamp() - interval '16 hours', 'scheduled', clock_timestamp() - interval '30 days', clock_timestamp() - interval '15 hours 58 minutes', clock_timestamp() - interval '31 days')`);
  sql(DATABASE, "INSERT INTO report.reconcile_run (clean, accounts, transactions, entries, violations, notices) VALUES (true, 10, 10, 20, '[]', '[]')");
  sql(DATABASE, `INSERT INTO report.retention_run (family, dry_run, cutoff, rows, batches, started_at, finished_at, ran_by)
    SELECT f, false, clock_timestamp() - interval '30 days', 12, 1, clock_timestamp() - interval '15 hours', clock_timestamp() - interval '15 hours', 'scheduled'
      FROM unnest(ARRAY['chat_message', 'live_round', 'lode_sheet_fetch', 'host_sample']) AS f`);

  // ---- The admin host: its own role, a TOTP key and an admin made for this run alone, never written anywhere but this process.
  const adminUser = 'mtadmin';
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
  const bootstrapped = spawnSync('dotnet', [dll('Platform.Admin'), '--bootstrap-admin', adminUser, 'Maintenance Admin'], {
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
  const flow = spawn('node', [path.join(here, 'maintenance-admin.mjs')], {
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
    },
  });
  code = await new Promise((resolve) => flow.on('exit', resolve));

  // ---- The page "Máy chủ" (§15), after: the real worker, reading the directory the flow leaves its samples in, as on the VPS.
  if (code === 0) {
    const samples = path.join(artifacts, 'host-sample');
    fs.mkdirSync(samples, { recursive: true });
    start('Platform.Worker', {
      ...appEnv,
      ASPNETCORE_URLS: `http://127.0.0.1:${WORKER_PORT}`,
      HostSample__Directory: samples,
      HostSample__PollEvery: '00:00:02',
    });
    if (!await ready(WORKER_PORT, '/health/live')) throw new Error(`the worker did not come up: see ${artifacts}`);
    const serverFlow = spawn('node', [path.join(here, 'server-admin.mjs')], {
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
        E2E_SAMPLES: samples,
      },
    });
    code = await new Promise((resolve) => serverFlow.on('exit', resolve));
  }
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
