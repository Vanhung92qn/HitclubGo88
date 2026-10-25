#!/usr/bin/env node
// The Tài Xỉu harness's LOCAL self-test: taixiu-flow.mjs, unchanged, against a model of the client and a server that run
// in its own process (stub/taixiu-world.mjs) — no browser, no staging stack, no dependency: `node e2e/taixiu-self-test.mjs`
// on a workstation, minutes. It proves the HARNESS and nothing else:
//   - every scenario runs to its last step and PASSes (rounds and flows in both codecs, the upgrade, production's shared
//     mode — and both modes on a ranking ten other winners fill), and a host that cannot mark test accounts fails the
//     shared mode by name;
//   - every mutation of e2e/run.sh's list (taixiu_mutations: the page's, the hooks', the second scenario's) fails FIRST at
//     the step that list names — the very list staging runs (e2e/run.sh taixiu-self-test), read from the script;
//   - every server mutation of deploy/scripts/taixiu-server-self-test.sh, played by the stub's server, fails first at the
//     step that script names.
// What it cannot prove: that the model is the client. Where the two differ, staging tells — the same list, run there
// against the real one (deploy/scripts/stage.sh --taixiu-self-test, tools/vps.sh taixiu-server-self-test).
//   node taixiu-self-test.mjs [case...]     (default: every case; `--list` prints them)
// Environment: E2E_ARTIFACTS_DIR (one sub-directory a case; default under the system's temporary directory),
// SELFTEST_CONCURRENCY (default 6: a case is timers, not CPU).
// Exit code: 0 = every case as expected · 1 = a mismatch · 2 = misuse.
import { spawn } from 'node:child_process';
import fs from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const STUB_URL = 'http://taixiu.stub.invalid/';

// The lines of a script's quoted here-document: the lists the staging self-tests run, read where they are written.
async function listed(file, tag) {
  const text = await fs.readFile(file, 'utf8');
  const body = new RegExp(`<< '${tag}'\\n([\\s\\S]*?)\\n${tag}\\n`).exec(text);
  if (!body) throw new Error(`${file} has no list '${tag}'`);
  return body[1].split('\n').map((line) => line.split('|'));
}

async function cases() {
  const all = [
    // Each scenario, as stage.sh and tools/vps.sh run it. expect: null = PASS, else the start of the first failed step.
    { name: 'rounds-msgpack', env: { CODEC: 'msgpack', SCENARIO: 'rounds' }, expect: null },
    { name: 'rounds-json', env: { CODEC: 'json', SCENARIO: 'rounds' }, expect: null },
    { name: 'flows-msgpack', env: { CODEC: 'msgpack', SCENARIO: 'flows' }, expect: null },
    { name: 'flows-json', env: { CODEC: 'json', SCENARIO: 'flows' }, expect: null },
    { name: 'upgrade-msgpack', env: { CODEC: 'msgpack', SCENARIO: 'upgrade' }, expect: null },
    { name: 'shared-msgpack', env: { CODEC: 'msgpack', SCENARIO: 'rounds', E2E_ALONE: 'false' }, expect: null },
    // Production before the backend can mark test accounts: the run stops at its first sign-up, by name.
    { name: 'shared-marking-unsupported', env: { CODEC: 'msgpack', SCENARIO: 'rounds', E2E_ALONE: 'false', STUB_MARKING: 'unsupported' },
      expect: 'player A: marked as a test account by the host (mark-test-account)' },
    // A board ten winners of other runs fill, each out-earning this run's — staging's late in a self-test, production's
    // on any day: the run still passes (alone: its winner outranked on a full board).
    { name: 'rounds-full-board', env: { CODEC: 'msgpack', SCENARIO: 'rounds', STUB_BOARD: 'full' }, expect: null },
    { name: 'shared-full-board', env: { CODEC: 'msgpack', SCENARIO: 'rounds', E2E_ALONE: 'false', STUB_BOARD: 'full' }, expect: null },
  ];
  for (const [mutation, scenario, sharing, step] of await listed(path.join(here, 'run.sh'), 'SPECS')) {
    const one = { name: `mutation-${mutation}`, expect: step,
      env: { CODEC: 'msgpack', SCENARIO: scenario, E2E_ALONE: sharing === 'alone' ? 'true' : 'false', MUTATION: mutation } };
    all.push(one);
    // The two mutations of the ranking fail at their checks on that full board too: neither is left to whether this
    // run's winner makes the first ten.
    if (step.startsWith('ranking: ')) all.push({ ...one, name: `${one.name}-full-board`, env: { ...one.env, STUB_BOARD: 'full' } });
  }
  for (const [mutation, , , step] of await listed(path.join(here, '..', 'deploy', 'scripts', 'taixiu-server-self-test.sh'), 'MUTATIONS')) {
    all.push({ name: `server-${mutation}`, expect: step, env: { CODEC: 'msgpack', SCENARIO: 'rounds', STUB_SERVER_MUTATION: mutation } });
  }
  return all;
}

async function runCase(one, root) {
  const dir = path.join(root, one.name);
  await fs.rm(dir, { recursive: true, force: true });
  await fs.mkdir(dir, { recursive: true });
  const started = Date.now();
  const env = { ...process.env, MUTATION: 'none', E2E_ALONE: 'true', STUB_SERVER_MUTATION: 'none', STUB_MARKING: 'supported', STUB_BOARD: 'usual', ...one.env,
    E2E_TAIXIU_STUB: '1', BASE_URL: STUB_URL, E2E_ARTIFACTS_DIR: dir };
  const child = spawn(process.execPath, [path.join(here, 'taixiu-flow.mjs')], { env, cwd: here, stdio: ['ignore', 'pipe', 'pipe'] });
  const chunks = [];
  child.stdout.on('data', (d) => chunks.push(d));
  child.stderr.on('data', (d) => chunks.push(d));
  const exitCode = await new Promise((resolve) => child.on('close', (code) => resolve(code)));
  await fs.writeFile(path.join(dir, 'harness-output.txt'), Buffer.concat(chunks));
  let summary = null;
  try {
    summary = JSON.parse(await fs.readFile(path.join(dir, 'summary.json'), 'utf8'));
  } catch {
    summary = null;
  }
  const first = summary?.failedSteps?.[0] ?? null;
  // A scenario must PASS on the stub — and say it was the stub's; a mutated run must FAIL, FIRST at its step.
  const ok = summary !== null && summary.stub === true && (one.expect === null
    ? exitCode === 0 && summary.verdict === 'PASS' && summary.steps.length > 0
    : exitCode === 1 && first !== null && first.startsWith(one.expect));
  return { ...one, ok, exitCode, first, checks: summary?.steps?.length ?? null, harnessError: summary?.harnessError ?? null,
    seconds: Math.round((Date.now() - started) / 1000), dir };
}

async function main() {
  const all = await cases();
  const wanted = process.argv.slice(2);
  if (wanted.includes('--list')) {
    for (const one of all) console.log(`${one.name}${one.expect === null ? '' : `  -> ${one.expect}`}`);
    return 0;
  }
  const unknown = wanted.filter((name) => !all.some((one) => one.name === name));
  if (unknown.length > 0) {
    console.error(`unknown case ${unknown.join(' ')}; --list prints them`);
    return 2;
  }
  const chosen = wanted.length > 0 ? all.filter((one) => wanted.includes(one.name)) : all;
  const root = path.resolve(process.env.E2E_ARTIFACTS_DIR || path.join(os.tmpdir(), 'taixiu-self-test'));
  const concurrency = Math.max(1, Number(process.env.SELFTEST_CONCURRENCY) || 6);
  console.log(`taixiu-self-test (local stub: the harness alone): ${chosen.length} case(s), ${concurrency} at a time, artifacts in ${root}`);
  const results = [];
  const queue = [...chosen];
  await Promise.all(Array.from({ length: concurrency }, async () => {
    while (queue.length > 0) {
      const one = queue.shift();
      const r = await runCase(one, root);
      results.push(r);
      const got = r.first === null ? (r.exitCode === 0 ? 'PASS' : `exit ${r.exitCode}, no failed step`) : `FAIL first at '${r.first}'`;
      console.log(`  ${r.ok ? 'ok      ' : 'MISMATCH'} ${r.name.padEnd(38)} ${String(r.seconds).padStart(4)} s  ${r.checks ?? '-'} checks  ${got}`);
    }
  }));
  results.sort((x, y) => chosen.indexOf(chosen.find((one) => one.name === x.name)) - chosen.indexOf(chosen.find((one) => one.name === y.name)));
  const bad = results.filter((r) => !r.ok);
  await fs.writeFile(path.join(root, 'self-test-summary.json'), `${JSON.stringify({ verdict: bad.length > 0 ? 'FAIL' : 'PASS', cases: results }, null, 2)}\n`);
  for (const r of bad) {
    console.log(`\nMISMATCH ${r.name}: expected ${r.expect === null ? 'PASS' : `the first failure at '${r.expect}…'`}, got exit ${r.exitCode}, first failed step ${r.first === null ? 'none' : `'${r.first}'`}${r.harnessError ? `, harness error: ${r.harnessError}` : ''}`);
    console.log(`  output: ${path.join(r.dir, 'harness-output.txt')}`);
  }
  console.log(`TAIXIU SELF-TEST (local stub): ${bad.length > 0 ? 'FAIL' : 'PASS'} (${results.length - bad.length} of ${results.length} cases as expected)`);
  return bad.length > 0 ? 1 : 0;
}

process.exitCode = await main();
