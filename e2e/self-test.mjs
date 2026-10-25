#!/usr/bin/env node
// Proves that every assertion of boot-to-login.mjs fires (CLAUDE.md section 4: a check never seen failing is decoration).
// Runs the harness, unchanged, against the local stub (stub/server.mjs) inside the same container: once clean — it must
// PASS — and once per mutation, each of which must FAIL with EXACTLY the expected assertion ids, so that a mutation
// proves the check it targets and nothing else trips by accident. No production traffic.
//   node self-test.mjs [case...]   (default: every case)
// Environment: E2E_ARTIFACTS_DIR (one sub-directory per case), SELFTEST_CONCURRENCY (default 4).
import { spawn } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { MUTATIONS, STUB_PASSWORD, STUB_USER, startStub } from './stub/server.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));

// Expected failing assertion ids per case: [] = the harness must PASS.
// A mutation that must open the CSP to let its fault through also trips csp-present, by design.
const CASES = {
  baseline: [],
  'csp-meta': [],                                        // the same policy delivered by <meta> instead of a header
  aborted: [],                                           // an XHR the page aborts itself: listed, not a failure
  foreign: ['origin', 'csp-present'],                    // another origin, which the stub's CSP allows on purpose
  'invalid-host': ['origin', 'csp'],                     // .invalid under the 'self' CSP: never sent, seen via the CSP event
  'invalid-host-open': ['origin', 'failed-requests', 'csp-present'], // .invalid with the CSP open: sent, DNS fails
  'data-url': ['data-blob', 'csp-present'],
  'blob-url': ['data-blob', 'csp-present'],
  'csp-inline': ['csp'],
  'no-csp': ['csp-present'],
  'csp-unsafe-inline': ['csp-present'],
  'http-404': ['http-errors'],
  'net-fail': ['failed-requests'],
  'ws-fail': ['failed-requests'],                        // a WebSocket handshake answered 404
  'page-error': ['page-errors'],
  'late-jackpot': ['jackpot-timing'],
  'no-jackpot': ['jackpot', 'order', 'jackpot-wait', 'jackpot-timing'],
  'jackpot-code': ['jackpot'],
  'regdis-status': ['regdis'],
  'no-livestream': ['get-bid'],
  order: ['order'],
  'config-chain': ['config-chain'],
  'service-worker': ['service-worker'],
  'shared-worker': ['blind-spot'],
  tracking: ['tracking'],
  'fast-poll': ['idle-bundle-config'],
  'rest-poll': ['idle-rest'],
  'few-requests': ['saw-data'],
  'no-settings': ['boot-files'],
};

// Cases that must PASS must also prove they took the path they exist for.
const assertion = (summary, id) => summary?.assertions?.find((a) => a.id === id);
const PROOF = {
  aborted: (s) => (assertion(s, 'failed-requests')?.aborted?.length ?? 0) >= 1,
  'csp-meta': (s) => assertion(s, 'csp-present')?.served?.meta?.length >= 1 && assertion(s, 'csp-present').served.header.length === 0,
};

const sameSet = (a, b) => a.length === b.length && [...a].sort().every((x, i) => x === [...b].sort()[i]);

async function runCase(name, root) {
  const dir = path.join(root, name);
  await fs.mkdir(dir, { recursive: true });
  const stubServer = await startStub({ mutation: name });
  const started = Date.now();
  try {
    const env = { ...process.env, BASE_URL: `http://127.0.0.1:${stubServer.port}/`, LAB_GATE_USER: STUB_USER,
      LAB_GATE_PASSWORD: STUB_PASSWORD, E2E_ARTIFACTS_DIR: dir };
    const child = spawn(process.execPath, [path.join(here, 'boot-to-login.mjs')], { env, stdio: ['ignore', 'pipe', 'pipe'] });
    const chunks = [];
    child.stdout.on('data', (d) => chunks.push(d));
    child.stderr.on('data', (d) => chunks.push(d));
    const exitCode = await new Promise((resolve) => child.on('close', (code) => resolve(code)));
    await fs.writeFile(path.join(dir, 'harness-output.txt'), Buffer.concat(chunks));
    let summary = null;
    try {
      summary = JSON.parse(await fs.readFile(path.join(dir, 'summary.json'), 'utf8'));
    } catch (e) {
      summary = null;
    }
    const expected = CASES[name];
    const failed = summary?.failed ?? null;
    const expectedExit = expected.length ? 1 : 0;
    const stub = stubServer.stats();
    // The gate must really have challenged the browser, or a green run proves nothing about the credentials path.
    const proof = PROOF[name] ? Boolean(PROOF[name](summary)) : null;
    const ok = failed !== null && sameSet(failed, expected) && exitCode === expectedExit
      && (expected.length > 0 || summary.verdict === 'PASS') && stub.challenged > 0 && proof !== false;
    return { case: name, ok, expected, failed, skipped: summary?.skipped ?? null, exitCode, expectedExit, stub, proof,
      seconds: Math.round((Date.now() - started) / 1000), requests: summary?.counts?.requests ?? null,
      jackpotRequestedAtMs: summary?.timings?.jackpot?.requestedAtMs ?? null,
      messages: (summary?.assertions ?? []).filter((a) => a.ok === false).map((a) => `${a.id}: ${a.failures.join(' | ')}`),
      dir };
  } finally {
    await stubServer.close();
  }
}

async function main() {
  const wanted = process.argv.slice(2);
  for (const w of wanted) {
    if (!CASES[w]) {
      console.error(`unknown case ${w}; known: ${Object.keys(CASES).join(' ')}`);
      return 2;
    }
  }
  const missing = MUTATIONS.filter((m) => !CASES[m]);
  if (missing.length) {
    console.error(`stub mutations without an expectation: ${missing.join(' ')}`);
    return 2;
  }
  const names = wanted.length ? wanted : Object.keys(CASES);
  const root = path.resolve(process.env.E2E_ARTIFACTS_DIR || path.join('e2e-artifacts', 'self-test'));
  const concurrency = Math.max(1, Number(process.env.SELFTEST_CONCURRENCY) || 4);
  console.log(`self-test: ${names.length} case(s), ${concurrency} at a time, artifacts in ${root}`);

  const results = [];
  const queue = [...names];
  await Promise.all(Array.from({ length: concurrency }, async () => {
    while (queue.length) {
      const name = queue.shift();
      const r = await runCase(name, root);
      results.push(r);
      const got = r.failed === null ? 'no summary' : r.failed.length ? `FAIL [${r.failed.join(', ')}]` : 'PASS';
      const want = r.expected.length ? `FAIL [${r.expected.join(', ')}]` : 'PASS';
      console.log(`  ${r.ok ? 'ok      ' : 'MISMATCH'} ${name.padEnd(17)} expected ${want.padEnd(46)} got ${got} (exit ${r.exitCode}, ${r.seconds} s, ${r.requests ?? '-'} requests, gate challenged ${r.stub.challenged}x)`);
    }
  }));
  results.sort((a, b) => names.indexOf(a.case) - names.indexOf(b.case));
  const bad = results.filter((r) => !r.ok);
  await fs.writeFile(path.join(root, 'self-test-summary.json'),
    `${JSON.stringify({ verdict: bad.length ? 'FAIL' : 'PASS', cases: results }, null, 2)}\n`);
  for (const r of bad) {
    console.log(`\nMISMATCH ${r.case}: expected [${r.expected.join(', ')}], got ${r.failed === null ? 'no summary' : `[${r.failed.join(', ')}]`}, exit ${r.exitCode}`);
    for (const m of r.messages) console.log(`  ${m.split('\n').join('\n  ')}`);
    console.log(`  output: ${path.join(r.dir, 'harness-output.txt')}`);
  }
  console.log(`SELF-TEST: ${bad.length ? 'FAIL' : 'PASS'} (${results.length - bad.length} of ${results.length} cases as expected); summary: ${path.join(root, 'self-test-summary.json')}`);
  return bad.length ? 1 : 0;
}

process.exitCode = await main();
