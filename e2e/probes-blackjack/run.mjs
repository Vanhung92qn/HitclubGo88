#!/usr/bin/env node
// The Blackjack client probes (docs/HOP-DONG-BLACKJACK.md §10): what the REAL client does in the situations the contract rests on.
// Each probe drives the client build (C:/SourceCode/Client/build/web-mobile, or CLIENT_BUILD) in Playwright's Chromium against the
// stub of e2e/stub/blackjack-world.mjs — no backend — and checks every behaviour the contract RECORDS.
//   node e2e/probes-blackjack/run.mjs [B1 B2 …] [--codec msgpack|json|both] [--verbose]
// One verdict line a probe and codec: AS RECORDED · CHANGED (the first behaviour that no longer holds is named) · COULD NOT RUN.
// Exit code: 0 all as recorded · 1 otherwise · 2 misuse. Environment: E2E_ARTIFACTS_DIR, CLIENT_BUILD, PROBE_VERBOSE=1.
import fs from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { Session } from './lib.mjs';

const PROBES = ['B1', 'B2', 'B3', 'B4', 'B5', 'B6', 'B7', 'B8', 'B9', 'B10'];
const firstLine = (error) => String(error?.message ?? error).split('\n')[0];

async function runOne(id, codec, root) {
  const { default: probe } = await import(`./${id.toLowerCase()}.mjs`);
  const dir = path.join(root, `${id}-${codec}`);
  const started = Date.now();
  const session = await Session.open({ id, codec, dir });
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
    : verdict === 'CHANGED' ? `${changed.length} of ${session.checks.length} no longer hold: ${changed.map((c) => `"${c.name}" ${JSON.stringify(c.detail).slice(0, 260)}`).join(' | ')}${error === null ? '' : `; then: ${firstLine(error)}`}`
      : `${summary.error ?? 'no behaviour was checked'} (after ${session.checks.length} checks)`;
  console.log(`${id.padEnd(4)}${codec.padEnd(8)} ${verdict.padEnd(14)} ${String(summary.seconds).padStart(4)} s  ${tail}`);
  return summary;
}

async function main() {
  const args = process.argv.slice(2);
  let codecs = ['msgpack', 'json'];
  const wanted = [];
  for (let i = 0; i < args.length; i++) {
    if (args[i] === '--codec') {
      const value = args[++i];
      if (!['msgpack', 'json', 'both'].includes(value)) {
        console.error('--codec takes msgpack, json or both');
        return 2;
      }
      if (value !== 'both') codecs = [value];
    } else if (args[i] === '--verbose') process.env.PROBE_VERBOSE = '1';
    else if (PROBES.includes(args[i].toUpperCase())) wanted.push(args[i].toUpperCase());
    else {
      console.error(`unknown argument ${args[i]}; usage: node e2e/probes-blackjack/run.mjs [${PROBES.join(' ')}] [--codec msgpack|json|both] [--verbose]`);
      return 2;
    }
  }
  const chosen = wanted.length > 0 ? PROBES.filter((id) => wanted.includes(id)) : PROBES;
  const stamp = new Date().toISOString().replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z');
  const root = path.resolve(process.env.E2E_ARTIFACTS_DIR || path.join(os.tmpdir(), 'blackjack-probes', stamp));
  await fs.mkdir(root, { recursive: true });
  console.log(`Blackjack client probes: ${chosen.join(' ')} × ${codecs.join(', ')}; artifacts in ${root}`);
  const results = [];
  for (const id of chosen) for (const codec of codecs) results.push(await runOne(id, codec, root));
  await fs.writeFile(path.join(root, 'results.json'), `${JSON.stringify(results, null, 1)}\n`);
  const bad = results.filter((r) => r.verdict !== 'AS RECORDED');
  console.log(`BLACKJACK CLIENT PROBES: ${bad.length === 0 ? 'AS RECORDED' : 'NOT AS RECORDED'} (${results.length - bad.length} of ${results.length} runs)`);
  return bad.length === 0 ? 0 : 1;
}

process.exitCode = await main();
