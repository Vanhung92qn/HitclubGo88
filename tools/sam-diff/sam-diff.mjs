#!/usr/bin/env node
// The Sâm Lốc differential machine: the client's own rule code against the server's rules (backend/src/Games.SamLoc).
//
// The client greys cards and hides its PLAY button from its own rules; a server rule one branch off means a player who
// cannot press, and no error anywhere. So the two are compared on a corpus far larger than anybody will read:
//
//   node tools/sam-diff/sam-diff.mjs run --client C:/SourceCode/Client
//       1. asks the client (its shipped `base` bundle, run headless — client-rules.mjs) for the shape of every set of one to
//          four cards and of tens of thousands of larger sets, and, in tens of thousands of (table, hand) trials, for every
//          subset of the hand it would let the player send: a corpus file;
//       2. has the C# rules judge every case of that corpus (Games.SamLoc.Tests.ClientCorpusTests, the same check that runs
//          offline on the frozen corpus) with the EXPECTED differences — the places where the client is not an oracle of
//          legality — written out as exact predicates; anything else is a failure;
//       3. prints the report. Exit code 0 only when no difference is unexpected.
//
//   node tools/sam-diff/sam-diff.mjs generate --bundle <base.js> --size frozen --out <file>
//       writes a corpus only. `--size frozen` is the one kept in backend/tests/Games.SamLoc.Tests/TestData for CI, which has
//       neither the client repository nor Node.
//
//   node tools/sam-diff/sam-diff.mjs check --bundle <base.js> --corpus <file>
//       regenerates a corpus from its own header and compares it with the file: same client rules ⇒ same verdicts. Run it
//       against a new client build before trusting the frozen corpus again.
//
// Options: --seed <n> (default 20261026), --size frozen|full (default full), --trials <n>, --workers <n>, --keep <dir>.
// --client <repository> takes the shipped bundle, build/web-mobile/assets/base/index.<hash>.js.

import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { Worker, isMainThread, parentPort, workerData } from 'node:worker_threads';

import { loadClientRules } from './client-rules.mjs';
import { HAND_ORDER_STREAM, SIZES, cardSets, generator, rankOf, subsetsOfDeck, trial } from './corpus.mjs';

const FORMAT = '# sam-diff corpus v1';
const DEFAULT_SEED = 20261026;
const TRIALS_PER_TASK = 25;
// One trial in this many is judged a second time with the hand in another order: the client's verdict must not depend
// on the order the server sent the cards in.
const HAND_ORDER_CHECK_EVERY = 8;

const cardMask = (codes) => codes.reduce((mask, c) => mask | (1n << BigInt(c)), 0n).toString(16).padStart(13, '0');
const byStrength = (a, b) => rankOf(a) - rankOf(b) || (a % 4) - (b % 4);

// The subsets of the hand the client lets the player send on this table, as bit masks over the hand's ascending codes,
// and whether its PLAY button is there at all. `shown` is the hand in the order the client holds it.
function clientVerdict(rules, table, hand, shown) {
  const { play, codes } = rules.selectable(shown, table);
  const sendable = [];
  if (play) {
    const position = new Map(hand.map((c, i) => [c, i]));
    const pickable = hand.reduce((mask, c, i) => (codes.has(c) ? mask | (1 << i) : mask), 0);
    for (let mask = 1; mask < 1 << hand.length; mask++) {
      if ((mask & ~pickable) === 0 && rules.canSend(shown.filter((c) => (mask >> position.get(c)) & 1), table)) {
        sendable.push(mask);
      }
    }
  }

  return { play, sendable };
}

function trialLine(rules, seed, index) {
  const { table, hand } = trial(seed, index);
  // The server sends a hand weakest card first, and the client never sorts it.
  const verdict = clientVerdict(rules, table, hand, hand.slice().sort(byStrength));
  let orderDependent = false;
  if (index % HAND_ORDER_CHECK_EVERY === 0) {
    const shuffled = generator(seed, HAND_ORDER_STREAM, index).shuffle(hand.slice());
    const again = clientVerdict(rules, table, hand, shuffled);
    orderDependent = again.play !== verdict.play || again.sendable.join() !== verdict.sendable.join();
  }

  const masks = verdict.sendable.length === 0 ? '-' : verdict.sendable.map((m) => m.toString(16)).join(',');
  return { line: `T ${cardMask(table)} ${cardMask(hand)} ${verdict.play ? 'P' : 'H'} ${masks}`, sendable: verdict.sendable.length, orderDependent };
}

if (!isMainThread) {
  const rules = loadClientRules(workerData.bundle);
  parentPort.on('message', ({ from, to }) => {
    const results = [];
    for (let index = from; index < to; index++) results.push(trialLine(rules, workerData.seed, index));
    parentPort.postMessage({ from, results });
  });
}

function runTrials(bundle, seed, trials, workers) {
  return new Promise((resolve, reject) => {
    const results = new Array(trials);
    let next = 0;
    let done = 0;
    let lastShown = 0;
    const pool = [];
    const finish = (error) => {
      pool.forEach((w) => w.terminate());
      if (error) reject(error);
      else resolve(results);
    };
    const feed = (worker) => {
      if (next < trials) {
        worker.postMessage({ from: next, to: Math.min(trials, next + TRIALS_PER_TASK) });
        next += TRIALS_PER_TASK;
      }
    };
    for (let i = 0; i < Math.min(workers, Math.ceil(trials / TRIALS_PER_TASK)); i++) {
      const worker = new Worker(fileURLToPath(import.meta.url), { workerData: { bundle, seed } });
      worker.on('error', finish);
      worker.on('message', ({ from, results: batch }) => {
        batch.forEach((result, k) => { results[from + k] = result; });
        done += batch.length;
        if (done - lastShown >= 2000 || done === trials) {
          lastShown = done;
          process.stderr.write(`  trials ${done}/${trials}\n`);
        }

        if (done === trials) finish();
        else feed(worker);
      });
      pool.push(worker);
      feed(worker);
    }

    if (trials === 0) finish();
  });
}

async function generate({ bundle, seed, size, trials, workers }) {
  const sizes = { ...SIZES[size], ...(trials === undefined ? {} : { trials }) };
  const rules = loadClientRules(bundle);
  const lines = [
    FORMAT,
    `# seed=${seed} size=${size} trials=${sizes.trials}`,
    `# bundle sha256=${crypto.createHash('sha256').update(fs.readFileSync(bundle)).digest('hex')}`,
    ...rules.modules.map((m) => `# module ${m.name} sha256=${m.sha256}`),
  ];
  const labels = {};
  const count = (label) => { labels[label] = (labels[label] ?? 0) + 1; return label; };

  // Every set of one to four cards there is.
  for (let k = 1; k <= 4; k++) {
    let row = '';
    for (const subset of subsetsOfDeck(k)) row += count(rules.classify(subset));
    lines.push(`E ${k} ${row}`);
  }

  let sets = 0;
  for (const cards of cardSets(seed, sizes)) {
    lines.push(`C ${cardMask(cards)} ${count(rules.classify(cards))}`);
    sets++;
  }

  process.stderr.write('  card sets classified\n');
  const results = await runTrials(bundle, seed, sizes.trials, workers);
  results.forEach((r) => lines.push(r.line));
  lines.push(`# end sets=${sets} trials=${sizes.trials}`);

  const orderDependent = results.map((r, index) => (r.orderDependent ? index : -1)).filter((index) => index >= 0);
  return {
    text: lines.join('\n') + '\n',
    summary: {
      modules: rules.modules,
      labels,
      sets,
      trials: sizes.trials,
      candidatePlays: results.reduce((sum, r) => sum + r.sendable, 0),
      handOrderChecks: Math.ceil(sizes.trials / HAND_ORDER_CHECK_EVERY),
      orderDependent,
    },
  };
}

function printSummary(summary) {
  for (const m of summary.modules) console.log(`client module ${m.name} sha256 ${m.sha256}`);
  console.log(`card sets classified by the client: ${Object.values(summary.labels).reduce((a, b) => a + b, 0)} (${Object.entries(summary.labels).sort().map(([k, v]) => `${k} ${v}`).join(', ')})`);
  console.log(`trials: ${summary.trials}; plays the client would send: ${summary.candidatePlays}`);
  console.log(`hand-order checks: ${summary.handOrderChecks}; verdicts that depend on the order of the hand: ${summary.orderDependent.length}`);
  if (summary.orderDependent.length > 0) {
    console.log(`  ORDER-DEPENDENT trials (seed order): ${summary.orderDependent.slice(0, 50).join(', ')}`);
  }
}

function shippedBundle(client) {
  const folder = path.join(client, 'build', 'web-mobile', 'assets', 'base');
  const found = fs.existsSync(folder) ? fs.readdirSync(folder).filter((name) => /^index\.[0-9a-f]+\.js$/.test(name)) : [];
  if (found.length !== 1) throw new Error(`${folder} holds ${found.length} shipped base bundles; give one with --bundle.`);
  return path.join(folder, found[0]);
}

function parseArguments(argv) {
  const [command, ...rest] = argv;
  const options = { seed: DEFAULT_SEED, size: 'full', workers: Math.max(1, os.availableParallelism() - 2) };
  for (let i = 0; i < rest.length; i += 2) {
    const name = rest[i].replace(/^--/, '');
    const value = rest[i + 1];
    if (value === undefined || !['client', 'bundle', 'seed', 'size', 'trials', 'workers', 'out', 'corpus', 'keep'].includes(name)) {
      throw new Error(`Unknown or incomplete option ${rest[i]}.`);
    }

    options[name] = ['seed', 'trials', 'workers'].includes(name) ? Number(value) : value;
  }

  if (!(options.size in SIZES)) throw new Error(`--size is frozen or full, not ${options.size}.`);
  if (options.client && !options.bundle) options.bundle = shippedBundle(options.client);
  if (!options.bundle) throw new Error('Give the client with --client <repository> or --bundle <its base bundle>.');
  options.bundle = path.resolve(options.bundle);
  return { command, options };
}

async function main() {
  const { command, options } = parseArguments(process.argv.slice(2));
  if (command === 'generate') {
    if (!options.out) throw new Error('generate needs --out <file>.');
    const { text, summary } = await generate(options);
    fs.writeFileSync(options.out, text);
    printSummary(summary);
    console.log(`wrote ${options.out} (${text.length} bytes)`);
    return summary.orderDependent.length === 0 ? 0 : 1;
  }

  if (command === 'check') {
    const kept = fs.readFileSync(options.corpus, 'utf8');
    const header = /^# seed=(\d+) size=(\w+) trials=(\d+)$/m.exec(kept);
    if (!kept.startsWith(FORMAT + '\n') || !header) throw new Error(`${options.corpus} is not a corpus of this format.`);
    const { text, summary } = await generate({ ...options, seed: Number(header[1]), size: header[2], trials: Number(header[3]) });
    printSummary(summary);
    // The verdicts must be the same; the hashes say whether the code that gave them is the same text too.
    const verdicts = (corpus) => corpus.split('\n').filter((line) => !line.startsWith('# bundle') && !line.startsWith('# module')).join('\n');
    const sameVerdicts = verdicts(text) === verdicts(kept);
    console.log(text === kept ? 'IDENTICAL: same client rule modules, same verdicts, byte for byte.'
      : sameVerdicts ? 'SAME VERDICTS from different module text (see the sha256 lines): the corpus still describes this client.'
        : 'DIFFERENT VERDICTS: this client does not judge like the corpus. Do not re-freeze without reading the differences.');
    return sameVerdicts && summary.orderDependent.length === 0 ? 0 : 1;
  }

  if (command === 'run') {
    // The check demands every expected difference and every kind of table: a small run cannot give them.
    if ((options.trials ?? SIZES[options.size].trials) < SIZES.frozen.trials) {
      throw new Error(`A run needs at least ${SIZES.frozen.trials} trials.`);
    }

    const directory = options.keep ? path.resolve(options.keep) : fs.mkdtempSync(path.join(os.tmpdir(), 'sam-diff-'));
    fs.mkdirSync(directory, { recursive: true });
    const corpus = path.join(directory, 'corpus.txt');
    const report = path.join(directory, 'report.txt');
    console.log(`1/3 the client's verdicts (${options.bundle})`);
    const { text, summary } = await generate(options);
    fs.writeFileSync(corpus, text);
    printSummary(summary);

    const backend = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..', 'backend');
    const tests = path.join('tests', 'Games.SamLoc.Tests');
    console.log('2/3 the C# rules on the same cases');
    const build = spawnSync('dotnet', ['build', tests, '-c', 'Release', '--nologo', '-v', 'quiet'], { cwd: backend, stdio: 'inherit' });
    if (build.status !== 0) return build.status ?? 1;
    fs.rmSync(report, { force: true });
    // The test runner's own output goes to a file: a failing run can write more than a pipe's buffer holds.
    const testOutput = path.join(directory, 'tests-output.txt');
    const sink = fs.openSync(testOutput, 'w');
    const judged = spawnSync(
      'dotnet',
      [path.join(tests, 'bin', 'Release', 'net10.0', 'Games.SamLoc.Tests.dll'), '-class', 'Games.SamLoc.Tests.ClientCorpusTests', '-noLogo'],
      { cwd: backend, env: { ...process.env, SAM_DIFF_CORPUS: corpus, SAM_DIFF_REPORT: report }, stdio: ['ignore', sink, sink] });
    fs.closeSync(sink);

    console.log('3/3 the report');
    // The report is the evidence that the check looked at this corpus: without it the run proves nothing.
    if (!fs.existsSync(report)) {
      console.log(fs.readFileSync(testOutput, 'utf8'));
      console.log('FAILED: the C# side wrote no report.');
      return 1;
    }

    console.log(fs.readFileSync(report, 'utf8'));
    const passed = judged.status === 0 && summary.orderDependent.length === 0;
    if (judged.status !== 0) {
      console.log(`the tests failed (their output: ${testOutput}):`);
      fs.readFileSync(testOutput, 'utf8').split('\n').filter((line) => line.includes('[FAIL]')).forEach((line) => console.log(line));
    }

    console.log(passed ? 'PASSED: no difference outside the expected ones.' : 'FAILED.');
    console.log(`corpus and report kept in ${directory}`);
    return passed ? 0 : 1;
  }

  throw new Error('Usage: sam-diff.mjs run|generate|check [options] — see the head of this file.');
}

if (isMainThread) {
  main().then((status) => { process.exitCode = status; }, (error) => { console.error(error.message); process.exitCode = 2; });
}
