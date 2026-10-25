#!/usr/bin/env node
// The Mậu Binh client probes (docs/HOP-DONG-MAU-BINH.md, docs/THIET-KE-MAU-BINH.md §6): what the REAL client does with the
// frames the contract says the server will send — asked before the server is built, so the contract is the client's and
// not a guess. Each probe drives the client build (C:/SourceCode/Client/build/web-mobile, or CLIENT_BUILD) in Playwright's
// Chromium against e2e/stub/maubinh-world.mjs — no backend, nothing but this machine.
//   node e2e/probes/binh-run.mjs [B1 B2 …] [--codec msgpack|json|both] [--verbose]
// One verdict line a probe and codec: AS RECORDED · CHANGED (the first behaviour that no longer holds is named) ·
// COULD NOT RUN. Artifacts (E2E_ARTIFACTS_DIR, default <tmp>/binh-probes/<UTC stamp>): wire log, calls, samples, shots.
// Exit code: 0 = all as recorded · 1 = a change, or a probe that could not run · 2 = misuse.
import fs from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { BinhSession } from './binh-lib.mjs';

const PROBES = ['B1', 'B2', 'B3'];
const firstLine = (error) => String(error?.message ?? error).split('\n')[0];

async function runOne(id, codec, root) {
  const { default: probe } = await import(`./${id.toLowerCase()}.mjs`);
  const dir = path.join(root, `${id}-${codec}`);
  const started = Date.now();
  const session = await BinhSession.open({ id, codec, dir });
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
    session.check('the client threw no error during the probe (none uncaught on a page, none caught by the engine)',
      session.pageErrors.length === 0 && (closed.thrown ?? []).length === 0, { uncaught: session.pageErrors.slice(0, 3), swallowed: (closed.thrown ?? []).slice(0, 3) });
  }
  const changed = session.checks.filter((c) => !c.ok);
  const verdict = changed.length > 0 ? 'CHANGED' : error !== null || session.checks.length === 0 ? 'COULD NOT RUN' : 'AS RECORDED';
  const summary = { probe: id, title: probe.title, codec, verdict, seconds: Math.round((Date.now() - started) / 1000), error: error === null ? null : firstLine(error),
    checks: session.checks, measured: session.measured, pageErrors: session.pageErrors, ...closed };
  await fs.writeFile(path.join(dir, 'summary.json'), `${JSON.stringify(summary, null, 1)}\n`);
  const tail = verdict === 'AS RECORDED' ? `${session.checks.length} recorded behaviours hold`
    : verdict === 'CHANGED' ? `${changed.length} of ${session.checks.length} no longer hold; first: "${changed[0].name}"${changed[0].detail === null ? '' : ` — ${JSON.stringify(changed[0].detail).slice(0, 300)}`}${error === null ? '' : `; the probe then stopped: ${firstLine(error)}`}`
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
    else if (/^B\d+$/i.test(args[i])) wanted.push(args[i].toUpperCase());
    else {
      console.error(`unknown argument ${args[i]}; usage: node e2e/probes/binh-run.mjs [B1 …] [--codec msgpack|json|both] [--verbose]`);
      return 2;
    }
  }
  const unknown = wanted.filter((id) => !PROBES.includes(id));
  if (unknown.length > 0) {
    console.error(`unknown probe ${unknown.join(' ')}; the probes are ${PROBES.join(' ')}`);
    return 2;
  }
  const chosen = wanted.length > 0 ? PROBES.filter((id) => wanted.includes(id)) : PROBES;
  const stamp = new Date().toISOString().replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z');
  const root = path.resolve(process.env.E2E_ARTIFACTS_DIR || path.join(os.tmpdir(), 'binh-probes', stamp));
  await fs.mkdir(root, { recursive: true });
  console.log(`Mậu Binh client probes: ${chosen.join(' ')} × ${codecs.join(', ')}; artifacts in ${root}`);
  const results = [];
  for (const id of chosen) for (const codec of codecs) results.push(await runOne(id, codec, root));
  await fs.writeFile(path.join(root, 'results.json'), `${JSON.stringify(results, null, 1)}\n`);
  const bad = results.filter((r) => r.verdict !== 'AS RECORDED');
  console.log(`MAU BINH PROBES: ${bad.length === 0 ? 'AS RECORDED' : 'NOT AS RECORDED'} (${results.length - bad.length} of ${results.length} runs)`);
  return bad.length === 0 ? 0 : 1;
}

process.exitCode = await main();
