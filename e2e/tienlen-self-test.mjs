#!/usr/bin/env node
// The Tiến Lên harness's LOCAL self-test: tienlen-flow.mjs, unchanged, with REAL browsers (two, or five for the table of
// four) and the real client build, against the stub and a stand-in host that plays by the rules (stub/tienlen-host.mjs)
// — no stack, nothing but this machine. It proves the HARNESS:
//   - each scenario (rounds, four, flows) runs to its last step and PASSes, in both codecs, and with the host's books asked;
//   - each mutation of the HOST — a server wrong in exactly one way — makes the run FAIL, FIRST at the check that
//     mutation targets (a mutated run stops there: nothing after it is evidence).
// What it cannot prove: that the stand-in is the server. The same scenario against the real host is the thin slice's
// (P6.L: bash e2e/run.sh tienlen-flow), and mutations of the real server are staging's.
//   node tienlen-self-test.mjs [case...]     (default: every case; `--list` prints them)
// Environment: CLIENT_BUILD (the client build to serve; default C:/SourceCode/Client/build/web-mobile),
// E2E_ARTIFACTS_DIR (one sub-directory a case; default under the system's temporary directory), SELFTEST_CONCURRENCY
// (default 1: every case is two pages of a game engine on software GL — a second run beside it stretches the client's
// own timers).
// Needs Playwright's Chromium on this machine: (cd e2e && npm ci && npx playwright install chromium).
// Exit code: 0 = every case as expected · 1 = a mismatch · 2 = misuse.
import { spawn } from 'node:child_process';
import fs from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { HOST_MUTATIONS } from './stub/tienlen-host.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));

// expect: null = PASS, else the start of the step that must fail FIRST. books: the run also asks the host's books.
// scenario: the one the mutation's check is in (default rounds).
const CASES = [
  { name: 'baseline-msgpack', env: { CODEC: 'msgpack' }, expect: null },
  { name: 'baseline-json', env: { CODEC: 'json' }, expect: null },
  { name: 'books-msgpack', env: { CODEC: 'msgpack', E2E_TIENLEN_HOST_BOOKS: '1' }, expect: null },
  // A table whose first round is won at the deal: settled and shown like any round, and two rounds are played out after it.
  { name: 'instant-win-first-round', env: { CODEC: 'json', STUB_FIRST_ROUND: 'instant-win' }, expect: null },
  // Staging, 2026-10-11 (scenarios-json): the round after a hand won at the deal starts from the balances that result
  // left — its hold, its books in mid-round and its settlement are held against them.
  { name: 'books-instant-win-then-played', env: { CODEC: 'msgpack', E2E_TIENLEN_HOST_BOOKS: '1', STUB_FIRST_ROUND: 'instant-win' }, expect: null },
  { name: 'four-books-msgpack', env: { CODEC: 'msgpack', SCENARIO: 'four', E2E_TIENLEN_HOST_BOOKS: '1' }, expect: null },
  { name: 'four-json', env: { CODEC: 'json', SCENARIO: 'four' }, expect: null },
  { name: 'flows-books-msgpack', env: { CODEC: 'msgpack', SCENARIO: 'flows', E2E_TIENLEN_HOST_BOOKS: '1' }, expect: null },
  { name: 'flows-json', env: { CODEC: 'json', SCENARIO: 'flows' }, expect: null },
  // Staging, 2026-10-11: a page's own balance poll asked just before the start, answered beside the deal with the
  // balance before the hold — the host right, the harness's reading of "the 310 after the hold" must not be fooled.
  // Staging, 2026-10-11: the host's push of the balance reaches the page before the 250 / 252 in one run, after it in
  // another — two paths, no order. Both are the host right.
  { name: 'books-push-before-frames', env: { CODEC: 'msgpack', E2E_TIENLEN_HOST_BOOKS: '1', STUB_PUSH_AT: 'before' }, expect: null },
  { name: 'books-push-after-frames', env: { CODEC: 'json', E2E_TIENLEN_HOST_BOOKS: '1', STUB_PUSH_AT: 'after' }, expect: null },
  { name: 'books-poll-answer-before-deal', env: { CODEC: 'msgpack', E2E_TIENLEN_HOST_BOOKS: '1', STUB_POLL_ANSWER: 'before-deal' }, expect: null },
  // The same answer arriving after the host's push leaves the page on the balance before the hold: the check says so.
  { name: 'books-poll-answer-after-push', env: { CODEC: 'json', E2E_TIENLEN_HOST_BOOKS: '1', STUB_POLL_ANSWER: 'after-deal' },
    expect: "round 1: the hold — a 310 pushed on the table's socket since the start" },
  { mutation: 'no-ready-echo', expect: "round 1: player B's own page hears the echo of its cmd 5 and shows its ready mark" },
  { mutation: 'deal-12-cards', expect: 'round 1: dealt — each page its own thirteen cards' },
  { mutation: 'pass-as-empty-play', expect: 'round 1: every move is told to every page as the contract writes it' },
  { mutation: 'result-without-fp', expect: 'round 1: the result is a 252 the contract writes' },
  { mutation: 'pay-wrong-seat', expect: 'round 1: the 252 pays what the rules pay' },
  { mutation: 'rake-zero', expect: 'round 1: the 252 pays what the rules pay' },
  { mutation: 'no-310-after-hold', books: true, expect: "round 1: the hold — a 310 pushed on the table's socket since the start" },
  { mutation: 'stack-not-emptied', books: true, expect: 'round 1: to the coin' },
  { mutation: 'rake-not-booked', books: true, expect: 'round 1: the books stored what the rules give' },
  { mutation: 'no-lr', scenario: 'flows', expect: 'round 1: back in place after a hidden tab' },
  { mutation: 'rmT-from-join', scenario: 'flows', expect: 'round 1: back in place after a hidden tab' },
  { mutation: 'resume-pass-forgotten', scenario: 'four', expect: 'round 1: back in place after a hidden tab' },
  { mutation: 'leave-refusal-changed', scenario: 'flows', expect: "round 2: a LeaveRoom sent in mid-round through the page's own socket is refused" },
  { mutation: 'deal-during-result', expect: 'round 1: nothing is dealt while the result is shown' },
  { mutation: 'machine-early', expect: 'round 1: a turn left to run out' },
].map((one) => (one.mutation === undefined ? one : { ...one, name: `mutation-${one.mutation}`,
  env: { CODEC: 'msgpack', SCENARIO: one.scenario ?? 'rounds', STUB_SERVER_MUTATION: one.mutation, E2E_TIENLEN_HOST_BOOKS: one.books ? '1' : '0' } }));

async function runCase(one, root) {
  const dir = path.join(root, one.name);
  await fs.rm(dir, { recursive: true, force: true });
  await fs.mkdir(dir, { recursive: true });
  const started = Date.now();
  const env = { ...process.env, SCENARIO: 'rounds', STUB_SERVER_MUTATION: 'none', STUB_FIRST_ROUND: 'played', STUB_POLL_ANSWER: 'now', STUB_PUSH_AT: 'after', E2E_TIENLEN_HOST_BOOKS: '0', ...one.env, E2E_TIENLEN_STUB: '1', E2E_ARTIFACTS_DIR: dir };
  delete env.BASE_URL;
  const child = spawn(process.execPath, [path.join(here, 'tienlen-flow.mjs')], { env, cwd: here, stdio: ['ignore', 'pipe', 'pipe'] });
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
  // A scenario must PASS on the stub — and say it was the stub's; a mutated run must FAIL, FIRST at its step, and not
  // because the harness itself stopped.
  const ok = summary !== null && summary.stub === true && summary.harnessError === null && (one.expect === null
    ? exitCode === 0 && summary.verdict === 'PASS' && summary.steps.length > 0
    : exitCode === 1 && first !== null && first.startsWith(one.expect));
  return { ...one, ok, exitCode, first, checks: summary?.steps?.length ?? null, harnessError: summary?.harnessError ?? null, seconds: Math.round((Date.now() - started) / 1000), dir };
}

async function main() {
  // Every mutation the host knows is a case here, and every case's mutation one the host knows.
  const known = Object.keys(HOST_MUTATIONS).filter((name) => name !== 'none');
  const cased = CASES.filter((one) => one.mutation !== undefined).map((one) => one.mutation);
  const strays = [...known.filter((name) => !cased.includes(name)), ...cased.filter((name) => !known.includes(name))];
  if (strays.length > 0) {
    console.error(`tienlen-self-test: the host's mutations and the cases differ: ${strays.join(' ')}`);
    return 2;
  }
  const wanted = process.argv.slice(2);
  if (wanted.includes('--list')) {
    for (const one of CASES) console.log(`${one.name}${one.expect === null ? '' : `  -> ${one.expect}`}`);
    return 0;
  }
  const unknown = wanted.filter((name) => !CASES.some((one) => one.name === name));
  if (unknown.length > 0) {
    console.error(`unknown case ${unknown.join(' ')}; --list prints them`);
    return 2;
  }
  const chosen = wanted.length > 0 ? CASES.filter((one) => wanted.includes(one.name)) : CASES;
  const stamp = new Date().toISOString().replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z');
  const root = path.resolve(process.env.E2E_ARTIFACTS_DIR || path.join(os.tmpdir(), 'tienlen-self-test', stamp));
  const concurrency = Math.max(1, Number(process.env.SELFTEST_CONCURRENCY) || 1);
  console.log(`tienlen-self-test (the real client, the local stub and its stand-in host): ${chosen.length} case(s), ${concurrency} at a time, artifacts in ${root}`);
  const results = [];
  const queue = [...chosen];
  await Promise.all(Array.from({ length: concurrency }, async () => {
    while (queue.length > 0) {
      const one = queue.shift();
      const r = await runCase(one, root);
      results.push(r);
      const got = r.first === null ? (r.exitCode === 0 ? 'PASS' : `exit ${r.exitCode}, no failed step`) : `FAIL first at '${r.first}'`;
      console.log(`  ${r.ok ? 'ok      ' : 'MISMATCH'} ${r.name.padEnd(30)} ${String(r.seconds).padStart(4)} s  ${r.checks ?? '-'} checks  ${got}`);
    }
  }));
  results.sort((x, y) => chosen.findIndex((one) => one.name === x.name) - chosen.findIndex((one) => one.name === y.name));
  const bad = results.filter((r) => !r.ok);
  await fs.writeFile(path.join(root, 'self-test-summary.json'), `${JSON.stringify({ verdict: bad.length > 0 ? 'FAIL' : 'PASS', cases: results }, null, 2)}\n`);
  for (const r of bad) {
    console.log(`\nMISMATCH ${r.name}: expected ${r.expect === null ? 'PASS' : `the first failure at '${r.expect}…'`}, got exit ${r.exitCode}, first failed step ${r.first === null ? 'none' : `'${r.first}'`}${r.harnessError ? `, harness error: ${r.harnessError}` : ''}`);
    console.log(`  output: ${path.join(r.dir, 'harness-output.txt')}`);
  }
  console.log(`TIENLEN SELF-TEST (local stub): ${bad.length > 0 ? 'FAIL' : 'PASS'} (${results.length - bad.length} of ${results.length} cases as expected)`);
  return bad.length > 0 ? 1 : 0;
}

process.exitCode = await main();
