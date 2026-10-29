#!/usr/bin/env node
// The Poker client probes (docs/HOP-DONG-POKER.md §15): what the REAL client does in the situations the Poker contract
// rests on. Each probe drives the client build (C:/SourceCode/Client/build/web-mobile, or CLIENT_BUILD) in Playwright's
// Chromium against the stub of e2e/stub/poker-world.mjs — no backend — and checks every behaviour the contract RECORDS: a
// new client release must not change one silently.
//   node e2e/probes-poker/run.mjs [P1 P2 …] [--codec msgpack|json|both] [--verbose]
//   node e2e/probes-poker/run.mjs --mutation <name>      the probes' self-test: the client changed on purpose, from
//                                                         outside (page-probe.mjs MUTATIONS) — its probe must say CHANGED
// One verdict line a probe and codec: AS RECORDED · CHANGED (the first behaviour that no longer holds is named) ·
// COULD NOT RUN (the probe did not get to its end). Exit code: 0 all as recorded · 1 otherwise · 2 misuse.
// Environment: E2E_ARTIFACTS_DIR (default <tmp>/poker-probes/<UTC stamp>), CLIENT_BUILD, PROBE_VERBOSE=1.
import fs from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { Session } from './lib.mjs';
import { MUTATIONS } from './page-probe.mjs';

const PROBES = ['P1', 'P2', 'P3', 'P4', 'P5', 'P6', 'P7', 'P8'];
const firstLine = (error) => String(error?.message ?? error).split('\n')[0];

async function runOne(id, codec, root, mutation) {
  const { default: probe } = await import(`./${id.toLowerCase()}.mjs`);
  const dir = path.join(root, `${id}-${codec}`);
  const started = Date.now();
  const session = await Session.open({ id, codec, dir, mutation });
  let error = null;
  try {
    await probe.run(session);
  } catch (caught) {
    error = caught;
    session.note('the probe stopped', String(caught?.stack ?? caught).split('\n').slice(0, 6).join(' | '));
    for (const page of session.pages) if (!page.isClosed()) await session.shot(page, 'stopped');
  }
  const closed = await session.close().catch((caught) => ({ closeError: firstLine(caught) }));
  if (error === null) {
    session.check('the client threw no error during the probe', session.pageErrors.length === 0 && (closed.thrown ?? []).length === 0,
      { uncaught: session.pageErrors.slice(0, 3), swallowed: (closed.thrown ?? []).slice(0, 3) });
  }
  const changed = session.checks.filter((c) => !c.ok);
  const verdict = changed.length > 0 ? 'CHANGED' : error !== null || session.checks.length === 0 ? 'COULD NOT RUN' : 'AS RECORDED';
  const summary = { probe: id, title: probe.title, codec, verdict, seconds: Math.round((Date.now() - started) / 1000), error: error === null ? null : firstLine(error),
    checks: session.checks, measured: session.measured, pageErrors: session.pageErrors, ...closed };
  await fs.writeFile(path.join(dir, 'summary.json'), `${JSON.stringify(summary, null, 1)}\n`);
  const tail = verdict === 'AS RECORDED' ? `${session.checks.length} recorded behaviours hold`
    : verdict === 'CHANGED' ? `${changed.length} of ${session.checks.length} no longer hold; first: "${changed[0].name}" — ${JSON.stringify(changed[0].detail).slice(0, 300)}${error === null ? '' : `; then: ${firstLine(error)}`}`
      : `${summary.error ?? 'no behaviour was checked'} (after ${session.checks.length} checks)`;
  console.log(`${id.padEnd(4)}${codec.padEnd(8)} ${verdict.padEnd(14)} ${String(summary.seconds).padStart(4)} s  ${tail}`);
  return summary;
}

async function main() {
  const args = process.argv.slice(2);
  let codecs = ['msgpack', 'json'];
  let mutation = null;
  const wanted = [];
  for (let i = 0; i < args.length; i++) {
    if (args[i] === '--mutation') {
      mutation = args[++i];
      if (!Object.hasOwn(MUTATIONS, mutation ?? '')) {
        console.error(`--mutation takes one of ${Object.keys(MUTATIONS).join(', ')}`);
        return 2;
      }
    } else if (args[i] === '--codec') {
      const value = args[++i];
      if (!['msgpack', 'json', 'both'].includes(value)) {
        console.error('--codec takes msgpack, json or both');
        return 2;
      }
      if (value !== 'both') codecs = [value];
    } else if (args[i] === '--verbose') process.env.PROBE_VERBOSE = '1';
    else if (/^P\d+$/i.test(args[i]) && PROBES.includes(args[i].toUpperCase())) wanted.push(args[i].toUpperCase());
    else {
      console.error(`unknown argument ${args[i]}; usage: node e2e/probes-poker/run.mjs [${PROBES.join(' ')}] [--codec msgpack|json|both] [--verbose]`);
      return 2;
    }
  }
  const chosen = mutation !== null && wanted.length === 0 ? [MUTATIONS[mutation]] : wanted.length > 0 ? PROBES.filter((id) => wanted.includes(id)) : PROBES;
  const stamp = new Date().toISOString().replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z');
  const root = path.resolve(process.env.E2E_ARTIFACTS_DIR || path.join(os.tmpdir(), 'poker-probes', stamp));
  await fs.mkdir(root, { recursive: true });
  console.log(`Poker client probes: ${chosen.join(' ')} × ${codecs.join(', ')}${mutation === null ? '' : ` — SELF-TEST, the client mutated: ${mutation} (must say CHANGED)`}; artifacts in ${root}`);
  const results = [];
  for (const id of chosen) for (const codec of codecs) results.push(await runOne(id, codec, root, mutation));
  await fs.writeFile(path.join(root, 'results.json'), `${JSON.stringify(results, null, 1)}\n`);
  const bad = results.filter((r) => r.verdict !== 'AS RECORDED');
  console.log(`POKER CLIENT PROBES: ${bad.length === 0 ? 'AS RECORDED' : 'NOT AS RECORDED'} (${results.length - bad.length} of ${results.length} runs)`);
  return bad.length === 0 ? 0 : 1;
}

process.exitCode = await main();
